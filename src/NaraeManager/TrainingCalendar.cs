using System.Globalization;

namespace NaraeManager;

/// <summary>공식 공휴일과 기관별 휴강일을 적용하는 공통 훈련일 계산기.</summary>
public static class TrainingCalendar
{
    // 2025~2026 목록은 기존 버전으로 생성된 과거 일정과의 호환성을 위해 유지한다.
    // 2027: 우주항공청 2027년 월력요항(2026-06-29), 한국천문연구원 국경일과 공휴일.
    // https://astro.kasi.re.kr/kor/life/post/calendarData?search_year=2027
    private static readonly Dictionary<int, HashSet<DateTime>> Holidays = new()
    {
        [2025] = Parse("2025-01-01,2025-01-27,2025-01-28,2025-01-29,2025-01-30,2025-03-03,2025-05-05,2025-05-06,2025-06-06,2025-08-15,2025-10-03,2025-10-06,2025-10-07,2025-10-08,2025-10-09,2025-12-25"),
        [2026] = Parse("2026-01-01,2026-02-16,2026-02-17,2026-02-18,2026-03-02,2026-05-05,2026-05-25,2026-06-03,2026-08-17,2026-09-24,2026-09-25,2026-10-05,2026-10-09,2026-12-25"),
        [2027] = Parse("2027-01-01,2027-02-06,2027-02-07,2027-02-08,2027-02-09,2027-03-01,2027-05-01,2027-05-03,2027-05-05,2027-05-13,2027-06-06,2027-07-17,2027-07-19,2027-08-15,2027-08-16,2027-09-14,2027-09-15,2027-09-16,2027-10-03,2027-10-04,2027-10-09,2027-10-11,2027-12-25,2027-12-27")
    };

    private static HashSet<DateTime> Parse(string values) => values.Split(',')
        .Select(x => DateTime.ParseExact(x, "yyyy-MM-dd", CultureInfo.InvariantCulture)).ToHashSet();

    public static List<DateTime> TrainingDates(Course course, IEnumerable<DateTime> institutionClosures)
    {
        var start = course.StartDate.Date;
        var end = course.EndDate.Date;
        if (end < start) throw new InvalidOperationException("종료일이 시작일보다 빠릅니다.");

        // 미등록 연도를 공휴일 없음으로 취급하지 않는다. 연도를 넘는 과정도 모두 검사한다.
        var missing = Enumerable.Range(start.Year, end.Year - start.Year + 1)
            .Where(year => !Holidays.ContainsKey(year)).ToArray();
        if (missing.Length > 0)
            throw new InvalidOperationException($"{string.Join(", ", missing)}년 공식 공휴일 자료가 등록되지 않았습니다. 잘못된 시간표·훈련일지 생성을 방지하기 위해 출력을 중단합니다. 공휴일 자료가 반영된 최신 버전을 사용해 주세요.");

        var allowed = new HashSet<int>();
        foreach (var value in course.Weekdays.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!int.TryParse(value, out int day) || day < 0 || day > 6)
                throw new InvalidOperationException("수업요일은 월=0부터 일=6까지 쉼표로 구분해 입력해 주세요.");
            allowed.Add(day);
        }
        if (allowed.Count == 0) throw new InvalidOperationException("수업요일을 한 개 이상 지정해 주세요.");

        var closures = institutionClosures.Select(x => x.Date).ToHashSet();
        var result = new List<DateTime>();
        for (var d = start; ; d = d.AddDays(1))
        {
            if (allowed.Contains(((int)d.DayOfWeek + 6) % 7) && !Holidays[d.Year].Contains(d) && !closures.Contains(d))
                result.Add(d);
            if (d == end) break;
        }
        if (result.Count == 0) throw new InvalidOperationException("지정한 기간에 실제 훈련일이 없습니다. 수업요일, 공휴일 및 기관별 휴강일을 확인해 주세요.");
        return result;
    }
}
