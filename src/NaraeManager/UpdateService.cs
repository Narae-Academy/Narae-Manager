using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;

namespace NaraeManager;

public enum UpdateStatus
{
    UpToDate, Available, NoPublishedBuild, NotDownloadable, CurrentBuildNewer,
    UnknownCurrentBuild, UnrelatedBuild, CheckFailed
}

public sealed record UpdateResult(UpdateStatus Status, long RunId = 0, int RunNumber = 0, string BuildCommit = "")
{
    // 원격 JSON의 URL을 신뢰하거나 실행하지 않는다. 고정 공식 저장소의 확인된 실행 ID만 사용한다.
    public string? DownloadPage => (Status is UpdateStatus.Available or UpdateStatus.UnknownCurrentBuild) && RunId > 0
        ? $"https://github.com/Narae-Academy/Narae-Manager/actions/runs/{RunId.ToString(CultureInfo.InvariantCulture)}#artifacts"
        : null;
}

public static class BuildIdentity
{
    public static string Commit => Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(x => x.Key == "NaraeBuildCommit")?.Value ?? "";
    public static string Display => UpdateService.IsCommit(Commit) ? Commit[..7] : "로컬 빌드";
    public static string Version => Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "확인 불가";
}

/// <summary>공식 main의 성공한 Windows 빌드만 확인한다. DB/설치 파일에는 접근하지 않는다.</summary>
public sealed class UpdateService(HttpClient client)
{
    public const string WorkflowRunsPage = "https://github.com/Narae-Academy/Narae-Manager/actions/workflows/windows-exe.yml?query=branch%3Amain";
    private const string Api = "https://api.github.com/repos/Narae-Academy/Narae-Manager";
    private const string ArtifactName = "NaraeManager-win-x64";

    // 앱 종료나 네트워크 오류 시에도 업무 기능과 분리된 상태로 종료된다.
    public async Task<UpdateResult> CheckAsync(string currentCommit, CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            using var runs = await GetJsonAsync(
                $"{Api}/actions/workflows/windows-exe.yml/runs?branch=main&status=success&per_page=10", timeout.Token);
            var candidates = new List<(long Id, int Number, string Commit)>();
            foreach (var run in RequiredArray(runs.RootElement, "workflow_runs").EnumerateArray())
            {
                if (StringValue(run, "head_branch") != "main" ||
                    StringValue(run, "status") != "completed" ||
                    StringValue(run, "conclusion") != "success" ||
                    StringValue(run, "event") is not ("push" or "workflow_dispatch"))
                    continue;
                if (run.TryGetProperty("head_repository", out var headRepo) &&
                    (headRepo.ValueKind != JsonValueKind.Object ||
                     !string.Equals(StringValue(headRepo, "full_name"), "Narae-Academy/Narae-Manager", StringComparison.OrdinalIgnoreCase)))
                    continue;
                var commit = StringValue(run, "head_sha");
                if (!IsCommit(commit) || !TryPositiveInt64(run, "id", out var id) ||
                    !TryPositiveInt64(run, "run_number", out var number) || number > int.MaxValue)
                    throw new JsonException("Invalid release metadata");
                candidates.Add((id, (int)number, commit));
            }

            if (candidates.Count == 0)
                return new(UpdateStatus.NoPublishedBuild);

            var latest = candidates.OrderByDescending(x => x.Number).ThenByDescending(x => x.Id).First();
            UpdateResult Result(UpdateStatus status) => new(status, latest.Id, latest.Number, latest.Commit);
            if (string.Equals(currentCommit, latest.Commit, StringComparison.OrdinalIgnoreCase))
                return Result(UpdateStatus.UpToDate);

            bool knownCurrent = IsCommit(currentCommit);
            if (knownCurrent)
            {
                // SHA 차이만으로 업데이트를 알리지 않는다. 최신 성공 빌드가 현재 커밋의 후손일 때만 업데이트.
                using var comparison = await GetJsonAsync(
                    $"{Api}/compare/{currentCommit}...{latest.Commit}?per_page=1", timeout.Token);
                switch (StringValue(comparison.RootElement, "status"))
                {
                    case "identical": return Result(UpdateStatus.UpToDate);
                    case "behind": return Result(UpdateStatus.CurrentBuildNewer);
                    case "diverged": return Result(UpdateStatus.UnrelatedBuild);
                    case "ahead": break;
                    default: throw new JsonException("Invalid commit comparison");
                }
            }

            using var artifacts = await GetJsonAsync($"{Api}/actions/runs/{latest.Id.ToString(CultureInfo.InvariantCulture)}/artifacts?per_page=100", timeout.Token);
            bool available = RequiredArray(artifacts.RootElement, "artifacts").EnumerateArray().Any(artifact =>
                StringValue(artifact, "name") == ArtifactName &&
                artifact.TryGetProperty("expired", out var expired) && expired.ValueKind == JsonValueKind.False &&
                TryPositiveInt64(artifact, "size_in_bytes", out _));
            if (!available)
                return Result(UpdateStatus.NotDownloadable);

            return Result(knownCurrent ? UpdateStatus.Available : UpdateStatus.UnknownCurrentBuild);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException or IOException or InvalidOperationException)
        {
            return new(UpdateStatus.CheckFailed);
        }
    }

    private async Task<JsonDocument> GetJsonAsync(string url, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("NaraeManager-UpdateCheck/1.0");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        using var response = await client.SendAsync(request, token);
        response.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token));
    }

    private static JsonElement RequiredArray(JsonElement element, string key)
    {
        if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out var property) && property.ValueKind == JsonValueKind.Array)
            return property;
        throw new JsonException("Invalid API response");
    }

    private static string StringValue(JsonElement element, string key) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString() ?? "" : "";

    private static bool TryPositiveInt64(JsonElement element, string key, out long value)
    {
        value = 0;
        return element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out var property) &&
            property.ValueKind == JsonValueKind.Number && property.TryGetInt64(out value) && value > 0;
    }

    public static bool IsCommit(string? value) => value is { Length: 40 } && value.All(Uri.IsHexDigit);
}
