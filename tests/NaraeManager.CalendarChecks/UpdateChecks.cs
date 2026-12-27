using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using NaraeManager;

// 네트워크 연결이나 실사용 DB 없이 GitHub 응답을 모의해 판정과 안전한 URL 생성을 검증한다.
internal static class UpdateChecks
{
    private const string Current = "1111111111111111111111111111111111111111";
    private const string Newer = "2222222222222222222222222222222222222222";
    private const string Older = "3333333333333333333333333333333333333333";
    private const string RunsPath = "/actions/workflows/windows-exe.yml/runs?branch=main&status=success&per_page=10";
    private const string ArtifactPath = "/actions/runs/42/artifacts?per_page=100";
    private const string GoodArtifact = """{"artifacts":[{"name":"NaraeManager-win-x64","expired":false,"size_in_bytes":80000000}]}""";
    private static string Run(string sha, long id = 42, int number = 12, string branch = "main",
        string conclusion = "success", string evt = "push", string repo = "Narae-Academy/Narae-Manager")
        => JsonSerializer.Serialize(new {id, run_number=number, head_sha=sha, head_branch=branch,
            status="completed", conclusion, @event=evt, head_repository=new {full_name=repo},
            html_url="https://untrusted.invalid/never-open"});
    private static string Runs(params string[] runs) => "{\"workflow_runs\":[" + string.Join(",",runs) + "]}";
    private static string Compare(string sha) => $"/compare/{Current}...{sha}?per_page=1";

    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("Updater: identical commit, no download or comparison request", () =>
            Verify(Current, UpdateStatus.UpToDate, null, (RunsPath, Runs(Run(Current)))));
        yield return ("Updater: newer successful main build with live artifact, official URL only", () =>
            Verify(Current, UpdateStatus.Available, 42, (RunsPath, Runs(Run(Newer))),
                (Compare(Newer), """{"status":"ahead"}"""), (ArtifactPath, GoodArtifact)));
        yield return ("Updater: older successful build never prompts downgrade", () =>
            Verify(Current, UpdateStatus.CurrentBuildNewer, null, (RunsPath, Runs(Run(Older))),
                (Compare(Older), """{"status":"behind"}""")));
        yield return ("Updater: divergent history never offers unsafe update", () =>
            Verify(Current, UpdateStatus.UnrelatedBuild, null, (RunsPath, Runs(Run(Newer))),
                (Compare(Newer), """{"status":"diverged"}""")));
        yield return ("Updater: failed, PR, non-main and fork builds are ignored", () =>
            Verify(Current, UpdateStatus.UpToDate, null,
                (RunsPath, Runs(Run(Newer, 90, 50, conclusion:"failure"), Run(Newer,91,51,evt:"pull_request"),
                    Run(Newer,92,52,branch:"feature/dev"), Run(Newer,93,53,repo:"Other/Fork"), Run(Current)))));
        yield return ("Updater: newest run number chosen regardless of array order", () =>
            Verify(Current, UpdateStatus.Available, 42, (RunsPath, Runs(Run(Older,41,11), Run(Newer))),
                (Compare(Newer), """{"status":"ahead"}"""), (ArtifactPath, GoodArtifact)));
        yield return ("Updater: no successful release returns neutral state", () =>
            Verify(Current, UpdateStatus.NoPublishedBuild, null, (RunsPath, Runs())));
        yield return ("Updater: expired artifact not offered", () =>
            Verify(Current, UpdateStatus.NotDownloadable, null, (RunsPath, Runs(Run(Newer))),
                (Compare(Newer), """{"status":"ahead"}"""),
                (ArtifactPath, """{"artifacts":[{"name":"NaraeManager-win-x64","expired":true,"size_in_bytes":999}]}""")));
        yield return ("Updater: wrong artifact or empty zip not offered", () =>
            Verify(Current, UpdateStatus.NotDownloadable, null, (RunsPath, Runs(Run(Newer))),
                (Compare(Newer), """{"status":"ahead"}"""),
                (ArtifactPath, """{"artifacts":[{"name":"NaraeManager-export-checks","expired":false,"size_in_bytes":999},{"name":"NaraeManager-win-x64","expired":false,"size_in_bytes":0}]}""")));
        yield return ("Updater: local build is not falsely called outdated", () =>
            Verify("local", UpdateStatus.UnknownCurrentBuild, 42, (RunsPath, Runs(Run(Newer))), (ArtifactPath,GoodArtifact)));
        yield return ("Updater: invalid or missing API response fails safely", () =>
            Verify(Current, UpdateStatus.CheckFailed, null, (RunsPath,"""{"workflow_runs":"invalid"}""")));
        yield return ("Updater: invalid commit data rejected", () =>
            Verify(Current, UpdateStatus.CheckFailed, null, (RunsPath,Runs(Run("arbitrary-url")))));
        yield return ("Updater: network and rate-limit failures remain nonfatal", () =>
        {
            using var denied = new HttpClient(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden)));
            using var offline = new HttpClient(new FakeHandler(_ => throw new HttpRequestException("offline")));
            Assert(new UpdateService(denied).CheckAsync(Current).GetAwaiter().GetResult().Status == UpdateStatus.CheckFailed, "rate limit");
            Assert(new UpdateService(offline).CheckAsync(Current).GetAwaiter().GetResult().Status == UpdateStatus.CheckFailed, "offline");
        });
        yield return ("Updater: cancellation remains nonfatal", () =>
        {
            using var token = new CancellationTokenSource();
            token.Cancel();
            using var client = new HttpClient(new FakeHandler(_ => throw new OperationCanceledException()));
            Assert(new UpdateService(client).CheckAsync(Current,token.Token).GetAwaiter().GetResult().Status == UpdateStatus.CheckFailed,"cancellation");
        });
    }

    private static void Verify(string current, UpdateStatus expected, long? runId, params (string Path,string Json)[] responses)
    {
        var queue = new Queue<(string Path,string Json)>(responses);
        using var client = new HttpClient(new FakeHandler(request =>
        {
            Assert(queue.Count > 0,"unexpected request");
            var expectedResponse = queue.Dequeue();
            Assert(request.Method == HttpMethod.Get && request.RequestUri?.Scheme == "https" &&
                request.RequestUri.Host == "api.github.com" &&
                request.RequestUri.PathAndQuery == "/repos/Narae-Academy/Narae-Manager" + expectedResponse.Path, "unexpected endpoint");
            Assert(request.Headers.Authorization is null, "unexpected auth");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content=new StringContent(expectedResponse.Json,Encoding.UTF8,"application/json") };
        }));
        var result = new UpdateService(client).CheckAsync(current).GetAwaiter().GetResult();
        Assert(result.Status == expected, $"expected {expected}, got {result.Status}");
        Assert(queue.Count == 0, "missing request");
        string? url = runId is long id ? $"https://github.com/Narae-Academy/Narae-Manager/actions/runs/{id}#artifacts" : null;
        Assert(result.DownloadPage == url, "unsafe or unexpected download page");
    }

    private static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
    private sealed class FakeHandler(Func<HttpRequestMessage,HttpResponseMessage> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(send(request));
        }
    }
}
