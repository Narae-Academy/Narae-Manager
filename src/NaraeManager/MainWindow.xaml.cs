using Microsoft.Win32;
using System.Diagnostics;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows;
using System.Windows.Controls;

namespace NaraeManager;

public partial class MainWindow : Window
{
    private long _selectedCourseId;
    private List<Course> _courses = [];
    private static readonly HttpClient UpdateClient = new(new HttpClientHandler { AllowAutoRedirect = false })
    { MaxResponseContentBufferSize = 8 * 1024 * 1024 };
    private readonly CancellationTokenSource _windowClosing = new();
    private readonly DispatcherTimer _updateTimer = new() { Interval = TimeSpan.FromHours(1) };
    private bool _checkingUpdate;
    private string? _downloadPage;

    public MainWindow()
    {
        InitializeComponent();
        ReloadCourses();
        YearBox.Text = DateTime.Today.Year.ToString();
        ClosureDateBox.SelectedDate = DateTime.Today;
        StartDateBox.Text = DateTime.Today.ToString("yyyy-MM-dd");
        EndDateBox.Text = DateTime.Today.ToString("yyyy-MM-dd");
        BuildVersionText.Text = $"버전 {BuildIdentity.Version}  ·  현재 빌드: {BuildIdentity.Display}";
        Loaded += MainWindow_Loaded;
        _updateTimer.Tick += async (_, _) => await CheckUpdateAsync();
        Closed += (_, _) => { _updateTimer.Stop(); _windowClosing.Cancel(); _windowClosing.Dispose(); };
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        Loaded -= MainWindow_Loaded;
        _updateTimer.Start();
        await CheckUpdateAsync();
    }

    private async void CheckUpdate_Click(object sender, RoutedEventArgs e) => await CheckUpdateAsync();

    private async Task CheckUpdateAsync()
    {
        if (_checkingUpdate || _windowClosing.IsCancellationRequested) return;
        _checkingUpdate = true;
        CheckUpdateButton.IsEnabled = false;
        DownloadUpdateButton.Visibility = Visibility.Collapsed;
        _downloadPage = null;
        UpdateStatusText.Foreground = Brushes.DimGray;
        UpdateStatusText.Text = "정식 배포 확인 중…";
        try
        {
            var result = await new UpdateService(UpdateClient).CheckAsync(BuildIdentity.Commit, _windowClosing.Token);
            if (_windowClosing.IsCancellationRequested) return;
            _downloadPage = result.DownloadPage;
            UpdateStatusText.Text = result.Status switch
            {
                UpdateStatus.Available => $"새 버전 출시 · 빌드 #{result.RunNumber}",
                UpdateStatus.UpToDate => "최신 검증 빌드를 사용 중입니다.",
                UpdateStatus.NoPublishedBuild => "확인 가능한 정식 빌드가 없습니다.",
                UpdateStatus.NotDownloadable => "검증 빌드의 다운로드 파일이 없습니다.",
                UpdateStatus.CurrentBuildNewer => "현재 빌드가 최신 성공 배포보다 새롭습니다.",
                UpdateStatus.UnknownCurrentBuild => "로컬 빌드 · 정식 배포를 확인하세요.",
                UpdateStatus.UnrelatedBuild => "현재 빌드와 정식 배포의 이력을 비교할 수 없습니다.",
                _ => "업데이트 확인 불가 · 인터넷 연결 후 다시 시도해 주세요."
            };
            UpdateStatusText.Foreground = result.Status == UpdateStatus.Available ? Brushes.DarkGreen : Brushes.DimGray;
            DownloadUpdateButton.Content = result.Status == UpdateStatus.Available ? "새 버전 받기" : "정식 빌드 보기";
            DownloadUpdateButton.Visibility = _downloadPage is null ? Visibility.Collapsed : Visibility.Visible;
        }
        finally
        {
            _checkingUpdate = false;
            if (!_windowClosing.IsCancellationRequested) CheckUpdateButton.IsEnabled = true;
        }
    }

    private void DownloadUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_downloadPage is null) return;
        try { Process.Start(new ProcessStartInfo(_downloadPage) { UseShellExecute = true }); }
        catch (Exception) { MessageBox.Show(this, "브라우저를 열 수 없습니다. GitHub 정식 배포 페이지에서 파일을 내려받아 주세요.", "업데이트 안내"); }
    }

    private void ReloadCourses()
    {
        _courses = Database.GetCourses();
        CourseGrid.ItemsSource = null; CourseGrid.ItemsSource = _courses;
        CodeCourseBox.ItemsSource = _courses; ScheduleCourseBox.ItemsSource = _courses; DiaryCourseBox.ItemsSource = _courses;
        ReloadClosureInstitutions();
        SchedulePreview.Clear();
    }

    private Course ReadCourseForm() => new()
    {
        Id = _selectedCourseId,
        Year = int.Parse(YearBox.Text), Institution = InstitutionBox.Text.Trim(), Name = CourseNameBox.Text.Trim(), CourseCode = CourseCodeBox.Text.Trim(),
        Round = int.Parse(RoundBox.Text), StartDate = DateTime.Parse(StartDateBox.Text), EndDate = DateTime.Parse(EndDateBox.Text), Weekdays = WeekdaysBox.Text.Trim(),
        StartTime = StartTimeBox.Text.Trim(), EndTime = EndTimeBox.Text.Trim(), RemoteType = "14", TimeType = "1",
        Category = ((ComboBoxItem)CategoryBox.SelectedItem).Content.ToString() ?? "SNS"
    };

    private void FillCourse(Course c)
    {
        _selectedCourseId = c.Id; YearBox.Text = c.Year.ToString(); InstitutionBox.Text = c.Institution; CourseNameBox.Text = c.Name; CourseCodeBox.Text = c.CourseCode;
        RoundBox.Text = c.Round.ToString(); StartDateBox.Text = c.StartDate.ToString("yyyy-MM-dd"); EndDateBox.Text = c.EndDate.ToString("yyyy-MM-dd"); WeekdaysBox.Text = c.Weekdays;
        StartTimeBox.Text = c.StartTime; EndTimeBox.Text = c.EndTime;
        foreach (ComboBoxItem item in CategoryBox.Items) if ((item.Content?.ToString() ?? "") == c.Category) { CategoryBox.SelectedItem = item; break; }
    }

    private void CourseGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) { if (CourseGrid.SelectedItem is Course c) FillCourse(c); }
    private void NewCourse_Click(object sender, RoutedEventArgs e) { _selectedCourseId = 0; CourseNameBox.Clear(); CourseCodeBox.Clear(); RoundBox.Text = "1"; }
    private void SaveCourse_Click(object sender, RoutedEventArgs e)
    {
        try { Database.SaveCourse(ReadCourseForm()); ReloadCourses(); MessageBox.Show("저장했습니다."); }
        catch (Exception ex) { MessageBox.Show(ex.Message, "저장 오류"); }
    }
    private void DeleteCourse_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedCourseId == 0 || MessageBox.Show("과정과 모든 코드를 삭제합니까?", "삭제", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        Database.DeleteCourse(_selectedCourseId); _selectedCourseId = 0; ReloadCourses();
    }

    private Course? SelectedCodeCourse => CodeCourseBox.SelectedItem as Course;
    private void CodeCourseBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => ReloadCodes();
    private void ReloadCodes()
    {
        if (SelectedCodeCourse is not { } c) return;
        var teachers = Database.GetTeachers(c.Id); var rooms = Database.GetRooms(c.Id);
        TeacherGrid.ItemsSource = teachers; RoomGrid.ItemsSource = rooms; SubjectGrid.ItemsSource = Database.GetSubjects(c.Id);
        SubjectTeacherBox.ItemsSource = teachers; SubjectRoomBox.ItemsSource = rooms;
    }

    private void AddTeacher_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedCodeCourse is not { } c) return;
        try { Database.AddTeacher(new(){CourseId=c.Id,TeacherName=TeacherNameBox.Text.Trim(),TeacherCode=TeacherCodeBox.Text.Trim(),IsDefault=TeacherDefaultBox.IsChecked==true}); TeacherNameBox.Clear();TeacherCodeBox.Clear();ReloadCodes(); }
        catch(Exception ex){MessageBox.Show(ex.Message);}
    }
    private void DeleteTeacher_Click(object sender, RoutedEventArgs e){if(TeacherGrid.SelectedItem is CourseTeacherCode x){try{Database.DeleteCode("teacher_codes",x.Id);ReloadCodes();}catch(Exception ex){MessageBox.Show("교과목에서 사용 중인 코드는 삭제할 수 없습니다.\n"+ex.Message);}}}
    private void AddRoom_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedCodeCourse is not { } c) return;
        try { Database.AddRoom(new(){CourseId=c.Id,RoomName=RoomNameBox.Text.Trim(),RoomCode=RoomCodeBox.Text.Trim(),IsDefault=RoomDefaultBox.IsChecked==true});RoomNameBox.Clear();RoomCodeBox.Clear();ReloadCodes(); }
        catch(Exception ex){MessageBox.Show(ex.Message);}
    }
    private void DeleteRoom_Click(object sender, RoutedEventArgs e){if(RoomGrid.SelectedItem is CourseRoomCode x){try{Database.DeleteCode("room_codes",x.Id);ReloadCodes();}catch(Exception ex){MessageBox.Show("교과목에서 사용 중인 코드는 삭제할 수 없습니다.\n"+ex.Message);}}}
    private void AddSubject_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedCodeCourse is not { } c || SubjectTeacherBox.SelectedItem is not CourseTeacherCode t || SubjectRoomBox.SelectedItem is not CourseRoomCode r) return;
        try { Database.AddSubject(new(){CourseId=c.Id,SortOrder=int.Parse(SubjectOrderBox.Text),SubjectName=SubjectNameBox.Text.Trim(),SubjectCode=SubjectCodeBox.Text.Trim(),AllocatedHours=int.Parse(SubjectHoursBox.Text),TeacherCodeId=t.Id,RoomCodeId=r.Id});SubjectNameBox.Clear();SubjectCodeBox.Clear();ReloadCodes(); }
        catch(Exception ex){MessageBox.Show(ex.Message);}
    }
    private void DeleteSubject_Click(object sender, RoutedEventArgs e){if(SubjectGrid.SelectedItem is CourseSubjectCode x){Database.DeleteCode("subject_codes",x.Id);ReloadCodes();}}

    private void ScheduleCourseBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => SchedulePreview?.Clear();

    private void ValidateSchedule_Click(object sender, RoutedEventArgs e)
    {
        SchedulePreview.Clear();
        if(ScheduleCourseBox.SelectedItem is not Course c)return;
        try
        {
            var rows=ExportService.BuildSchedule(c,Database.GetSubjects(c.Id));
            SchedulePreview.Text=string.Join(Environment.NewLine,rows.Take(500).Select(x=>$"{x.TrainingDate}\t{x.SlotStart}\t{x.TeacherCode}\t{x.RoomCode}\t{x.SubjectCode}"));
            MessageBox.Show($"정상입니다. {rows.Count}시간, {rows.Select(x=>x.TrainingDate).Distinct().Count()}일");
        }
        catch(Exception ex){MessageBox.Show(ex.Message,"검사 실패");}
    }

    private void ExportSchedule_Click(object sender, RoutedEventArgs e)
    {
        if(ScheduleCourseBox.SelectedItem is not Course c)return;
        var path=SavePath($"{c.Year}_{Safe(c.Name)}_{c.Round}회_시간표.xlsx","Excel (*.xlsx)|*.xlsx");if(path is null)return;
        try{ExportService.ExportScheduleExcel(path,c,Database.GetSubjects(c.Id));MessageBox.Show("생성했습니다.\n"+path);}catch(Exception ex){MessageBox.Show(ex.Message);}
    }
    private void ExportDiaryExcel_Click(object sender, RoutedEventArgs e)
    {
        if(DiaryCourseBox.SelectedItem is not Course c)return;var teacher=DefaultTeacher(c.Id);var path=SavePath($"{c.Year}_{Safe(c.Name)}_{c.Round}회_훈련일지.xlsx","Excel (*.xlsx)|*.xlsx");if(path is null)return;
        try{ExportService.ExportDiaryExcel(path,c,teacher);MessageBox.Show("생성했습니다.\n"+path);}catch(Exception ex){MessageBox.Show(ex.Message);}
    }
    private void ExportDiaryPdf_Click(object sender, RoutedEventArgs e)
    {
        if(DiaryCourseBox.SelectedItem is not Course c)return;var teacher=DefaultTeacher(c.Id);var path=SavePath($"{c.Year}_{Safe(c.Name)}_{c.Round}회_훈련일지.pdf","PDF (*.pdf)|*.pdf");if(path is null)return;
        try{ExportService.ExportDiaryPdf(path,c,teacher);MessageBox.Show("생성했습니다.\n"+path);}catch(Exception ex){MessageBox.Show(ex.Message);}
    }

    private void ReloadClosureInstitutions()
    {
        var previous = ClosureInstitutionBox.SelectedItem as string;
        var institutions = Database.GetClosureInstitutions();
        ClosureInstitutionBox.ItemsSource = institutions;
        ClosureInstitutionBox.SelectedItem = previous is not null && institutions.Contains(previous)
            ? previous : institutions.FirstOrDefault();
        ReloadClosures();
    }

    private void ClosureInstitutionBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ClosureGrid is not null) ReloadClosures();
    }

    private void ReloadClosures()
    {
        ClosureGrid.ItemsSource = ClosureInstitutionBox.SelectedItem is string institution
            ? Database.GetInstitutionClosures(institution) : new List<InstitutionClosure>();
        ClosureReasonBox.Clear();
    }

    private void ClosureGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ClosureGrid.SelectedItem is InstitutionClosure closure)
        {
            ClosureDateBox.SelectedDate = closure.Date;
            ClosureReasonBox.Text = closure.Reason;
        }
    }

    private void SaveClosure_Click(object sender, RoutedEventArgs e)
    {
        if (ClosureInstitutionBox.SelectedItem is not string institution || ClosureDateBox.SelectedDate is not DateTime date)
        { MessageBox.Show("기관과 휴강일을 선택해 주세요. 기관이 없다면 과정 관리에서 먼저 등록해 주세요."); return; }
        try
        {
            Database.SaveInstitutionClosure(institution, date, ClosureReasonBox.Text);
            SchedulePreview.Clear();
            ReloadClosures();
            MessageBox.Show($"{institution}의 {date:yyyy-MM-dd} 휴강일을 저장했습니다. 시간표를 다시 검사해 주세요.");
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "휴강일 저장 오류"); }
    }

    private void DeleteClosure_Click(object sender, RoutedEventArgs e)
    {
        if (ClosureGrid.SelectedItem is not InstitutionClosure closure) { MessageBox.Show("삭제할 휴강일을 선택해 주세요."); return; }
        if (MessageBox.Show($"{closure.Institution}의 {closure.Date:yyyy-MM-dd} 휴강일을 삭제하시겠습니까?", "휴강일 삭제", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        try
        {
            Database.DeleteInstitutionClosure(closure.Institution, closure.Date);
            SchedulePreview.Clear();
            ReloadClosureInstitutions();
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "휴강일 삭제 오류"); }
    }

    private static string DefaultTeacher(long courseId)=>Database.GetTeachers(courseId).FirstOrDefault(x=>x.IsDefault)?.TeacherName??Database.GetTeachers(courseId).FirstOrDefault()?.TeacherName??"";
    private static string? SavePath(string name,string filter){var d=new SaveFileDialog{FileName=name,Filter=filter};return d.ShowDialog()==true?d.FileName:null;}
    private static string Safe(string value)=>string.Concat(value.Where(ch=>!System.IO.Path.GetInvalidFileNameChars().Contains(ch))).Replace(' ','_');
}