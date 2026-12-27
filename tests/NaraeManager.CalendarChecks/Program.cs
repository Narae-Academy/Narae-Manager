using System.Globalization;
using ClosedXML.Excel;
using Microsoft.Data.Sqlite;
using NaraeManager;
using QuestPDF.Infrastructure;

// 실행: dotnet run --project tests/NaraeManager.CalendarChecks -c Release -- [샘플 저장 폴더]
// 실제 사용자 DB를 열지 않으며, 기존 스키마와 가상 데이터만 사용한다.
QuestPDF.Settings.License = LicenseType.Community;
QuestPDF.Settings.CheckIfAllTextGlyphsAreAvailable = true;
var root = Path.Combine(Path.GetTempPath(), "NaraeManager-Checks-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
var output = args.Length == 0 ? root : Path.GetFullPath(args[0]);
Directory.CreateDirectory(output);
int passed = 0;
try
{
    var dbPath = Path.Combine(root, "legacy.db");
    using (var connection = new SqliteConnection($"Data Source={dbPath};Foreign Keys=True"))
    {
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "legacy-schema.sql"));
        command.ExecuteNonQuery();
    }
    Database.InitializeForTesting(dbPath);
    Check("Legacy DB migration preserves courses, teacher/room/subject codes and relationships", () =>
    {
        var c = Database.GetCourse(101)!;
        Require(c.Name == "기존과정" && c.CourseCode == "0001" && c.Institution == "기존기관", "course changed");
        Require(Database.GetTeachers(101).Single().TeacherCode == "0002", "teacher changed");
        Require(Database.GetRooms(101).Single().RoomCode == "0003", "room changed");
        var s = Database.GetSubjects(101).Single();
        Require(s.Id == 401 && s.SubjectCode == "0004" && s.AllocatedHours == 20 && s.TeacherCode == "0002" && s.RoomCode == "0003", "subject changed");
        Require(Database.GetInstitutionClosures("기존기관").Count == 0, "unexpected closures");
    });

    var year = CourseFor("기관 A", D("2027-01-01"), D("2027-12-31"), "0,1,2,3,4,5,6");
    Check("2027 official calendar: every one of 24 named dates excluded (including weekend dates)", () =>
    {
        var expected = new[] { "01-01", "02-06", "02-07", "02-08", "02-09", "03-01", "05-01", "05-03", "05-05", "05-13", "06-06", "07-17", "07-19", "08-15", "08-16", "09-14", "09-15", "09-16", "10-03", "10-04", "10-09", "10-11", "12-25", "12-27" };
        var included = ExportService.TrainingDates(year).ToHashSet();
        var excluded = Enumerable.Range(0,365).Select(i => year.StartDate.AddDays(i)).Where(x => !included.Contains(x)).Select(x => x.ToString("MM-dd", CultureInfo.InvariantCulture));
        Require(excluded.SequenceEqual(expected), "calendar mismatch");
        Require(included.Count == 341, "wrong number of dates");
    });
    Check("2025/2026 legacy exclusions and 2026-to-2027 boundary", () =>
    {
        ExpectDates(ExportService.TrainingDates(CourseFor("기관 A", D("2025-01-01"), D("2025-01-03"))), "2025-01-02", "2025-01-03");
        ExpectDates(ExportService.TrainingDates(CourseFor("기관 A", D("2026-12-24"), D("2026-12-31"))), "2026-12-24", "2026-12-28", "2026-12-29", "2026-12-30", "2026-12-31");
        ExpectDates(ExportService.TrainingDates(CourseFor("기관 A", D("2026-12-30"), D("2027-01-04"))), "2026-12-30", "2026-12-31", "2027-01-04");
    });
    var a = CourseFor("기관 A", D("2027-05-03"), D("2027-05-07"));
    var b = CourseFor("기관 B", a.StartDate, a.EndDate);
    a.Id = Database.SaveCourse(a); b.Id = Database.SaveCourse(b);
    Check("Institution-specific closure persists, upserts without duplicates, no effect on other institution", () =>
    {
        Database.SaveInstitutionClosure("기관 A", D("2027-05-06").AddHours(13), "시설 점검");
        Database.SaveInstitutionClosure(" 기관 A ", D("2027-05-06"), "시설 점검 변경");
        Database.SaveInstitutionClosure("기관 A", D("2027-05-05"), "공휴일과 중복");
        Database.Initialize(); // repeated startup is idempotent
        Require(Database.GetInstitutionClosures("기관 A").Count == 2, "duplicate date");
        Require(Database.GetInstitutionClosures("기관 A").Last().Reason == "시설 점검 변경", "reason not updated");
        Require(Database.GetClosureInstitutions().SequenceEqual(Database.GetClosureInstitutions().Distinct()), "duplicate institutions");
        ExpectDates(ExportService.TrainingDates(a), "2027-05-04", "2027-05-07");
        ExpectDates(ExportService.TrainingDates(b), "2027-05-04", "2027-05-06", "2027-05-07");
    });
    var subjects = new[] { new CourseSubjectCode { SubjectCode = "000012", TeacherCode = "000034", RoomCode = "000056", AllocatedHours = 4 } };
    Check("Schedule row counts, dates, hours and allocation mismatch", () =>
    {
        var rows = ExportService.BuildSchedule(a, subjects);
        Require(rows.Count == 4, "wrong hours");
        Require(rows.Select(r => r.TrainingDate).SequenceEqual(new[] {"20270504","20270504","20270507","20270507"}), "wrong schedule dates");
        Require(rows.Select(r => r.SlotStart).SequenceEqual(new[] {"0900","1000","0900","1000"}), "wrong slots");
        Require(rows.All(r => r.TeacherCode == "000034" && r.RoomCode == "000056" && r.SubjectCode == "000012"), "codes changed");
        Throws(() => ExportService.BuildSchedule(b, subjects), "배정시간");
    });
    Check("Work24 XLSX: exact sheet, headings, merged bands, row values and text codes", () =>
    {
        var path = Path.Combine(output,"work24-sample.xlsx");
        ExportService.ExportScheduleExcel(path, a, subjects);
        using var wb = new XLWorkbook(path);
        var ws = wb.Worksheet("sheet1");
        string[] headers = {"훈련일자","훈련시작시간","훈련종료시간","방학/원격여부","시작시간","시간구분","훈련강사코드","교육장소(강의실)코드","교과목(및 능력단위)코드"};
        Require(Enumerable.Range(1,9).Select(i => ws.Cell(2,i).GetString()).SequenceEqual(headers), "headers changed");
        Require(ws.Range("A1:D1").IsMerged() && ws.Range("E1:I1").IsMerged(), "merged bands changed");
        Require(ws.LastRowUsed()!.RowNumber() == 6 && ws.LastColumnUsed()!.ColumnNumber() == 9, "wrong rows/cols");
        var expected = new[] {"20270504","0900","1100","14","0900","1","000034","000056","000012"};
        Require(Enumerable.Range(1,9).Select(i => ws.Cell(3,i).GetString()).SequenceEqual(expected), "row data changed");
        Require(ws.Cell(3,7).DataType == XLDataType.Text && ws.Cell(3,9).Style.NumberFormat.Format == "@", "text code formatting lost");
        Require(ws.Cell(6,1).GetString() == "20270507", "wrong last training date");
    });
    Check("Diary XLSX: same training dates, 7 columns and day count", () =>
    {
        var path = Path.Combine(output,"diary-sample.xlsx");
        ExportService.ExportDiaryExcel(path, a, "테스트강사");
        using var wb = new XLWorkbook(path);
        var ws = wb.Worksheet("훈련일지");
        Require(ws.Cell("F4").GetString() == "2일", "wrong training count");
        Require(ws.Cell(7,1).GetDateTime() == D("2027-05-04") && ws.Cell(8,1).GetDateTime() == D("2027-05-07"), "wrong diary dates");
        Require(ws.LastRowUsed()!.RowNumber() == 8 && ws.LastColumnUsed()!.ColumnNumber() == 7, "wrong diary layout");
        Require(ws.Cell(7,5).GetString() == "테스트강사", "wrong teacher");
    });
    Check("Diary PDF: actual generation, nonempty valid PDF signature", () =>
    {
        var path = Path.Combine(output,"diary-sample.pdf");
        ExportService.ExportDiaryPdf(path, a, "테스트강사");
        var bytes = File.ReadAllBytes(path);
        Require(bytes.Length > 1000 && System.Text.Encoding.ASCII.GetString(bytes,0,5) == "%PDF-", "invalid PDF");
    });
    Check("Unknown years block both 2027-to-2028 and wholly unknown courses; no files written", () =>
    {
        var mixed = CourseFor("기관 A", D("2027-12-30"), D("2028-01-03"));
        var future = CourseFor("기관 A", D("2028-01-03"), D("2028-01-04"));
        Throws(() => ExportService.TrainingDates(mixed), "2028년 공식 공휴일");
        Throws(() => ExportService.TrainingDates(future), "2028년 공식 공휴일");
        var paths = new[] { Path.Combine(root,"blocked-schedule.xlsx"),Path.Combine(root,"blocked-diary.xlsx"),Path.Combine(root,"blocked-diary.pdf") };
        Throws(() => ExportService.ExportScheduleExcel(paths[0],mixed,subjects), "2028년 공식 공휴일");
        Throws(() => ExportService.ExportDiaryExcel(paths[1],mixed,""), "2028년 공식 공휴일");
        Throws(() => ExportService.ExportDiaryPdf(paths[2],mixed,""), "2028년 공식 공휴일");
        Require(paths.All(x => !File.Exists(x)), "partial invalid export created");
    });
    Check("Invalid date range, weekdays and zero training dates are blocked", () =>
    {
        Throws(() => ExportService.TrainingDates(CourseFor("기관 A", D("2027-05-07"), D("2027-05-04"))), "종료일");
        Throws(() => ExportService.TrainingDates(CourseFor("기관 A", D("2027-05-04"), D("2027-05-07"), "0,7")), "수업요일");
        Throws(() => ExportService.TrainingDates(CourseFor("기관 A", D("2027-05-04"), D("2027-05-07"), "")), "수업요일");
        Throws(() => ExportService.TrainingDates(CourseFor("기관 A", D("2027-05-05"), D("2027-05-05"))), "실제 훈련일");
    });
    Check("Deleting custom closure restores workday but never restores official holiday", () =>
    {
        Database.DeleteInstitutionClosure("기관 A",D("2027-05-05"));
        Database.DeleteInstitutionClosure("기관 A",D("2027-05-06"));
        ExpectDates(ExportService.TrainingDates(a), "2027-05-04", "2027-05-06", "2027-05-07");
        Require(Database.GetInstitutionClosures("기관 A").Count == 0, "deletion failed");
        Require(Database.GetCourse(101)!.CourseCode == "0001", "legacy record changed");
    });
    foreach (var test in UpdateChecks.All()) Check(test.Name, test.Run);
    Console.WriteLine($"SUCCESS: {passed} checks passed.");
}
finally { SqliteConnection.ClearAllPools(); Directory.Delete(root,true); }

void Check(string name, Action run) { run(); passed++; Console.WriteLine($"PASS {passed:00}: {name}"); }
static void Require(bool condition,string message) { if(!condition) throw new Exception(message); }
static void Throws(Action action,string expected) { try { action(); } catch (InvalidOperationException ex) { Require(ex.Message.Contains(expected), $"Unexpected error: {ex.Message}"); return; } throw new Exception("Expected validation exception: " + expected); }
static DateTime D(string text) => DateTime.ParseExact(text,"yyyy-MM-dd",CultureInfo.InvariantCulture);
static Course CourseFor(string institution,DateTime start,DateTime end,string weekdays="0,1,2,3,4") => new() { Institution=institution,Name="검증용 과정",CourseCode="TEST001",Year=start.Year,StartDate=start,EndDate=end,Weekdays=weekdays,StartTime="0900",EndTime="1100",Category="ITQ" };
static void ExpectDates(IEnumerable<DateTime> actual,params string[] expected) => Require(actual.SequenceEqual(expected.Select(D)), "Wrong training dates: " + string.Join(", ",actual.Select(x=>x.ToString("yyyy-MM-dd"))));
