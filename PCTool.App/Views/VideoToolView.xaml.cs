using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using PCTool.Core.AppInstaller;
using PCTool.Core.Framework;
using PCTool.Core.Video;

namespace PCTool.Views;

public partial class VideoToolView : UserControl
{
    private string? _cutFile;
    private string? _lastOutput;
    private bool _busy;

    public VideoToolView()
    {
        InitializeComponent();
        DryRunBox.IsChecked = SettingsService.Default.DryRunDefault;
        RefreshSetup();
        Player.Volume = VolumeSlider.Value;
        _tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _tick.Tick += (_, _) => SyncTimeline();
    }

    private const string VideoFilter = "Video|*.mp4;*.mkv;*.mov;*.avi;*.webm;*.flv;*.wmv;*.m4v;*.ts;*.mpg;*.mpeg|Tất cả file|*.*";

    private void RefreshSetup()
    {
        var exe = VideoInfo.FindFfmpeg();
        SetupText.Text = exe == null
            ? "FFmpeg: CHƯA cài. Bấm \"Cài FFmpeg\" (cần Internet, cài bằng winget). Nếu đã cài mà vẫn báo chưa có, đóng và mở lại PCTool."
            : "FFmpeg: đã cài (" + exe + ").";
        InstallButton.IsEnabled = exe == null && !_busy;
    }

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        if (VideoInfo.FindFfmpeg() != null) { RefreshSetup(); return; }
        var executor = new FixExecutor(new RestorePointService());
        var fix = new InstallAppFix(VideoInfo.InstallEntry, new ProcessRunner(), "", _ => { });
        StatusText.Text = "Đang xử lý...";
        await RunBusy(async () =>
        {
            StatusText.Text = await FixUi.RunAsync(executor, fix, DryRunBox.IsChecked == true, m => StatusText.Text = m);
        });
        RefreshSetup();
        if (VideoInfo.FindFfmpeg() == null && DryRunBox.IsChecked != true)
            StatusText.Text += "\nChưa thấy FFmpeg. Đóng và mở lại PCTool rồi thử lại; nếu vẫn vậy, mở \"Nhật ký thao tác\" và gửi tôi dòng báo lỗi.";
    }

    private async Task RunBusy(Func<Task> work)
    {
        _busy = true;
        Progress.IsIndeterminate = true;
        try { await work(); }
        finally { _busy = false; Progress.IsIndeterminate = false; }
    }

    private void CutBrowse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = VideoFilter };
        if (dlg.ShowDialog() != true) return;
        LoadCutFile(dlg.FileName);
    }

    private void LoadCutFile(string path)
    {
        if (VideoInfo.CheckVideo(path) is { } err) { StatusText.Text = err; return; }
        _cutFile = Path.GetFullPath(path);
        CutPath.Text = _cutFile;
        StatusText.Text = "Đã chọn video. Xem và tua trong khung, bấm \"Đặt điểm đầu/cuối tại đây\" (hoặc nhập tay) rồi bấm Cắt.";
        OpenInPlayer(_cutFile, resetRange: true);
    }

    // ---------- Trình xem video ----------
    private readonly DispatcherTimer _tick;
    private bool _syncing, _dragging, _playing, _resetRangeOnOpen;
    private double _duration;
    private double? _stopAt;

    private void OpenInPlayer(string file, bool resetRange)
    {
        StopPlayer();
        _duration = 0;
        _resetRangeOnOpen = resetRange;
        PlayerControls.IsEnabled = Timeline.IsEnabled = false;
        PreviewButton.Visibility = Visibility.Collapsed;
        PlayerHintText.Text = "Đang mở video...";
        PlayerHint.Visibility = Visibility.Visible;
        try
        {
            Player.Source = new Uri(file);
            Player.Pause();   // Manual: gọi Pause để mở file và hiện khung đầu mà chưa phát
        }
        catch (Exception ex) when (ex is UriFormatException or InvalidOperationException)
        {
            ShowPlayError(ex.Message);
        }
    }

    private void StopPlayer()
    {
        _tick.Stop();
        _playing = false;
        _stopAt = null;
        PlayButton.Content = "Phát";
        try { Player.Stop(); Player.Close(); } catch (InvalidOperationException) { }
        Player.Source = null;
    }

    private void Player_MediaOpened(object sender, RoutedEventArgs e)
    {
        _duration = Player.NaturalDuration.HasTimeSpan ? Player.NaturalDuration.TimeSpan.TotalSeconds : 0;
        PlayerHint.Visibility = Visibility.Collapsed;
        PlayerControls.IsEnabled = true;
        Timeline.IsEnabled = _duration > 0;
        _syncing = true;
        Timeline.Maximum = Math.Max(_duration, 1);
        Timeline.Value = 0;
        Timeline.SmallChange = 1;
        Timeline.LargeChange = Math.Max(1, _duration / 20);
        _syncing = false;
        if (_resetRangeOnOpen && _duration > 0)
        {
            StartBox.Text = VideoPreview.FormatClock(0);
            EndBox.Text = VideoPreview.FormatClock(_duration);
        }
        _resetRangeOnOpen = false;
        UpdateSelection();
        SyncTimeline();
        if (_duration <= 0) StatusText.Text = "Video mở được nhưng Windows không báo độ dài; tua bằng thanh thời gian có thể không chính xác.";
        PlayerBox.Focus();
    }

    private void Player_MediaFailed(object? sender, ExceptionRoutedEventArgs e)
    {
        Logger.Info("Trình xem không mở được video: " + e.ErrorException?.Message);
        ShowPlayError(e.ErrorException?.Message);
    }

    private void ShowPlayError(string? detail)
    {
        StopPlayer();
        PlayerControls.IsEnabled = Timeline.IsEnabled = false;
        bool canPreview = VideoInfo.FindFfmpeg() != null && _cutFile != null;
        PlayerHintText.Text = "Windows không tự phát được video này (thường do định dạng như .avi, .flv, .mkv lạ)." +
            (canPreview ? " Bấm nút dưới để tạo bản xem trước nhẹ bằng FFmpeg (file tạm, file gốc giữ nguyên; điểm cắt chọn trên bản xem trước dùng đúng cho file gốc)."
                        : " Cài FFmpeg để tạo bản xem trước. Bạn vẫn cắt được bằng cách nhập tay thời gian.");
        PreviewButton.Visibility = canPreview ? Visibility.Visible : Visibility.Collapsed;
        PlayerHint.Visibility = Visibility.Visible;
    }

    private async void MakePreview_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _cutFile == null) return;
        var exe = VideoInfo.FindFfmpeg();
        if (exe == null) { StatusText.Text = "Chưa cài FFmpeg. Bấm \"Cài FFmpeg\" trước."; return; }
        var file = _cutFile;
        string? preview = null;
        PreviewButton.IsEnabled = false;
        await RunBusy(async () =>
        {
            var runner = new ProcessRunner();
            double total = 0;
            if (VideoProbe.FindFfprobe(exe) is { } probe)
            {
                try { total = (await VideoProbe.ReadAsync(runner, probe, file, CancellationToken.None))?.DurationSeconds ?? 0; }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or IOException) { }
            }
            var plan = await PCTool.Core.Perf.WorkPlan.CurrentAsync();
            var progress = new Progress<string>(m => { StatusText.Text = m; PlayerHintText.Text = m; });
            try { preview = await VideoPreview.CreateAsync(runner, exe, file, total, plan.FfmpegThreads, progress, CancellationToken.None); }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            {
                StatusText.Text = ex.Message;
            }
        });
        PreviewButton.IsEnabled = true;
        if (preview == null || _cutFile != file) return;
        StatusText.Text = "Đang xem bằng bản xem trước. Lệnh cắt vẫn dùng file gốc.";
        OpenInPlayer(preview, resetRange: true);
    }

    private void SyncTimeline()
    {
        if (Player.Source == null) return;
        var pos = Player.Position.TotalSeconds;
        if (_stopAt is { } stop && pos >= stop) { PausePlayer(); _stopAt = null; }
        if (!_dragging)
        {
            _syncing = true;
            Timeline.Value = Math.Min(pos, Timeline.Maximum);
            _syncing = false;
        }
        TimeText.Text = VideoPreview.FormatClock(Math.Round(pos, 2)) + " / " + VideoPreview.FormatClock(Math.Round(_duration));
    }

    private void SeekTo(double seconds)
    {
        if (!PlayerControls.IsEnabled) return;
        Player.Position = TimeSpan.FromSeconds(VideoPreview.Seek(seconds, 0, _duration));
        SyncTimeline();
    }

    private void Timeline_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncing || !Timeline.IsEnabled) return;
        Player.Position = TimeSpan.FromSeconds(e.NewValue);
        TimeText.Text = VideoPreview.FormatClock(Math.Round(e.NewValue, 2)) + " / " + VideoPreview.FormatClock(Math.Round(_duration));
    }

    private void Timeline_DragStarted(object sender, DragStartedEventArgs e) => _dragging = true;
    private void Timeline_DragCompleted(object sender, DragCompletedEventArgs e) { _dragging = false; SeekTo(Timeline.Value); }

    private void PlayPlayer()
    {
        if (!PlayerControls.IsEnabled) return;
        if (_duration > 0 && Player.Position.TotalSeconds >= _duration - 0.05) Player.Position = TimeSpan.Zero;
        Player.Play();
        _playing = true;
        PlayButton.Content = "Dừng";
        _tick.Start();
    }

    private void PausePlayer()
    {
        if (Player.Source == null) return;
        Player.Pause();
        _playing = false;
        PlayButton.Content = "Phát";
        _tick.Stop();
        SyncTimeline();
    }

    private void TogglePlay()
    {
        _stopAt = null;
        if (_playing) PausePlayer(); else PlayPlayer();
    }

    private void Player_MediaEnded(object sender, RoutedEventArgs e) { PausePlayer(); _stopAt = null; }

    private void Play_Click(object sender, RoutedEventArgs e) => TogglePlay();
    private void Back5_Click(object sender, RoutedEventArgs e) => Step(-5);
    private void Fwd5_Click(object sender, RoutedEventArgs e) => Step(5);
    private void BackFrame_Click(object sender, RoutedEventArgs e) => FrameStep(-1);
    private void FwdFrame_Click(object sender, RoutedEventArgs e) => FrameStep(1);

    private void Step(double delta) => SeekTo(VideoPreview.Seek(Player.Position.TotalSeconds, delta, _duration));

    private void FrameStep(int dir)
    {
        if (_playing) PausePlayer();
        Step(dir * VideoPreview.FrameStep);
    }

    private void MarkStart_Click(object sender, RoutedEventArgs e) => Mark(true);
    private void MarkEnd_Click(object sender, RoutedEventArgs e) => Mark(false);

    private void Mark(bool isStart)
    {
        if (!PlayerControls.IsEnabled) return;
        VideoInfo.TryParseTime(StartBox.Text, out var s0);
        if (VideoInfo.TryParseTime(EndBox.Text, out var e0) != null) e0 = _duration;
        var (s, en) = VideoPreview.Mark(isStart, Player.Position.TotalSeconds, s0, e0, _duration);
        StartBox.Text = VideoPreview.FormatClock(s);
        EndBox.Text = VideoPreview.FormatClock(en);
        StatusText.Text = $"Đoạn cắt: {StartBox.Text} → {EndBox.Text} (dài {VideoPreview.FormatClock(Math.Max(0, en - s))}).";
    }

    private void PlayRange_Click(object sender, RoutedEventArgs e)
    {
        if (VideoInfo.TryParseTime(StartBox.Text, out var s) is { } e1) { StatusText.Text = "Điểm bắt đầu: " + e1; return; }
        if (VideoInfo.TryParseTime(EndBox.Text, out var en) is { } e2) { StatusText.Text = "Điểm kết thúc: " + e2; return; }
        if (en <= s) { StatusText.Text = "Điểm kết thúc phải sau điểm bắt đầu."; return; }
        SeekTo(s);
        PlayPlayer();
        _stopAt = en;
    }

    private void Range_TextChanged(object sender, TextChangedEventArgs e) => UpdateSelection();

    private void UpdateSelection()
    {
        if (Timeline == null || StartBox == null || EndBox == null) return;   // lúc InitializeComponent chưa xong
        if (VideoInfo.TryParseTime(StartBox.Text, out var s) == null && VideoInfo.TryParseTime(EndBox.Text, out var en) == null && en > s)
        {
            Timeline.SelectionStart = Math.Min(s, Timeline.Maximum);
            Timeline.SelectionEnd = Math.Min(en, Timeline.Maximum);
        }
        else Timeline.SelectionStart = Timeline.SelectionEnd = 0;
    }

    private void Volume_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (Player != null) Player.Volume = e.NewValue;
    }

    private void PlayerBox_MouseDown(object sender, MouseButtonEventArgs e)
    {
        PlayerBox.Focus();
        if (e.OriginalSource is not Button && PlayerControls.IsEnabled) TogglePlay();
    }

    private void Player_KeyDown(object sender, KeyEventArgs e)
    {
        if (!PlayerControls.IsEnabled) return;
        switch (e.Key)
        {
            case Key.Space: TogglePlay(); break;
            case Key.Left: Step(-5); break;
            case Key.Right: Step(5); break;
            case Key.OemComma: FrameStep(-1); break;
            case Key.OemPeriod: FrameStep(1); break;
            case Key.I: Mark(true); break;
            case Key.O: Mark(false); break;
            default: return;
        }
        e.Handled = true;
    }

    private void View_Unloaded(object sender, RoutedEventArgs e)
    {
        if (_playing) PausePlayer();
    }

    /// <summary>Chọn bộ mã hóa khi phải mã hóa lại: card đồ họa nếu dùng được, không thì CPU với số luồng theo Chế độ máy yếu.</summary>
    private async Task<(VideoEncoder? Encoder, int Threads)> PickEncoderAsync(string ffmpeg)
    {
        var plan = await PCTool.Core.Perf.WorkPlan.CurrentAsync();
        StatusText.Text = "Đang dò tăng tốc phần cứng (chỉ lần đầu)...";
        try
        {
            var enc = await VideoEncoderProbe.PickAsync(new ProcessRunner(), ffmpeg, plan.FfmpegThreads, CancellationToken.None);
            Logger.Info("Mã hóa video sẽ dùng: " + enc.Title);
            return (enc, plan.FfmpegThreads);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Logger.Warn("Không dò được tăng tốc phần cứng, dùng CPU: " + ex.Message);
            return (null, plan.FfmpegThreads);
        }
    }

    private async Task RunFixAsync(IFix fix, string outputPath)
    {
        var executor = new FixExecutor(new RestorePointService());
        await RunBusy(async () =>
        {
            var msg = await FixUi.RunAsync(executor, fix, DryRunBox.IsChecked == true, m => StatusText.Text = m);
            StatusText.Text = msg;
            if (msg.StartsWith("Xong:", StringComparison.Ordinal)) { _lastOutput = outputPath; RevealButton.IsEnabled = true; }
        });
    }

    private async void Cut_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var exe = VideoInfo.FindFfmpeg();
        if (exe == null) { StatusText.Text = "Chưa cài FFmpeg. Bấm \"Cài FFmpeg\" trước."; return; }
        bool fast = CutFastBox.IsChecked == true;
        var (enc, threads) = fast ? (null, 0) : await PickEncoderAsync(exe);
        VideoCutFix fix;
        try { fix = new VideoCutFix(exe, _cutFile ?? "", StartBox.Text, EndBox.Text, fast, null, enc, threads); }
        catch (ArgumentException ex) { StatusText.Text = ex.Message; return; }
        await RunFixAsync(fix, fix.OutputPath);
    }

    // Mỗi dòng là một ListBoxItem: chữ hiển thị "1. tên file", đường dẫn đầy đủ nằm trong Tag (và gợi ý khi rê chuột).
    private List<string> MergePaths() => MergeList.Items.Cast<ListBoxItem>().Select(i => (string)i.Tag).ToList();

    private void SetMergePaths(IEnumerable<string> paths, string? keepSelected = null)
    {
        MergeList.Items.Clear();
        int n = 0;
        foreach (var p in paths)
        {
            n++;
            MergeList.Items.Add(new ListBoxItem { Content = $"{n}. {Path.GetFileName(p)}", Tag = p, ToolTip = p });
        }

        if (keepSelected != null)
            for (int i = 0; i < MergeList.Items.Count; i++)
                if ((string)((ListBoxItem)MergeList.Items[i]).Tag == keepSelected) { MergeList.SelectedIndex = i; break; }
    }

    private void MergeAdd_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = VideoFilter, Multiselect = true };
        if (dlg.ShowDialog() != true) return;
        var current = MergePaths();
        var added = new List<string>();
        foreach (var f in dlg.FileNames)
        {
            if (VideoInfo.CheckVideo(f) is { } err) { StatusText.Text = err; continue; }
            if (current.Count + added.Count >= VideoInfo.MaxMergeFiles) { StatusText.Text = $"Tối đa {VideoInfo.MaxMergeFiles} file."; break; }
            if (current.Contains(f, StringComparer.OrdinalIgnoreCase) || added.Contains(f, StringComparer.OrdinalIgnoreCase)) continue;
            added.Add(f);
        }

        // Các file vừa chọn xếp theo tên (số theo giá trị), rồi nối vào cuối danh sách đang có.
        current.AddRange(VideoInfo.SortByName(added));
        SetMergePaths(current);
        StatusText.Text = $"Danh sách có {current.Count} video. Kiểm tra số thứ tự trước khi ghép.";
    }

    private void MergeRemove_Click(object sender, RoutedEventArgs e)
    {
        if (MergeList.SelectedIndex < 0) return;
        var paths = MergePaths();
        paths.RemoveAt(MergeList.SelectedIndex);
        SetMergePaths(paths);
    }

    private void Move(int delta)
    {
        int i = MergeList.SelectedIndex, j = i + delta;
        var paths = MergePaths();
        if (i < 0 || j < 0 || j >= paths.Count) return;
        var item = paths[i];
        paths.RemoveAt(i);
        paths.Insert(j, item);
        SetMergePaths(paths, item);
    }

    private void MergeUp_Click(object sender, RoutedEventArgs e) => Move(-1);
    private void MergeDown_Click(object sender, RoutedEventArgs e) => Move(1);
    private void MergeSortName_Click(object sender, RoutedEventArgs e) => SetMergePaths(VideoInfo.SortByName(MergePaths()));
    private void MergeSortDate_Click(object sender, RoutedEventArgs e) => SetMergePaths(VideoInfo.SortByDate(MergePaths()));

    private async void Merge_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var exe = VideoInfo.FindFfmpeg();
        if (exe == null) { StatusText.Text = "Chưa cài FFmpeg. Bấm \"Cài FFmpeg\" trước."; return; }
        bool fast = MergeFastBox.IsChecked == true;
        var paths = MergePaths();
        if (paths.Count < 2) { StatusText.Text = "Cần ít nhất 2 file để ghép."; return; }

        // Đọc thông tin từng file bằng ffprobe (chỉ đọc): để báo % và để biết ghép nhanh có an toàn không.
        double total = 0;
        var probe = VideoProbe.FindFfprobe(exe);
        if (probe != null)
        {
            StatusText.Text = "Đang đọc thông tin các video...";
            var runner = new ProcessRunner();
            var infos = new List<(string File, VideoStreamInfo? Info)>();
            foreach (var p in paths)
            {
                VideoStreamInfo? info = null;
                try { info = await VideoProbe.ReadAsync(runner, probe, p, CancellationToken.None); }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or IOException) { }
                infos.Add((p, info));
            }
            total = infos.Sum(i => i.Info?.DurationSeconds ?? 0);
            if (fast && VideoProbe.CopyMergeProblem(infos) is { } why)
            {
                var ask = MessageBox.Show(
                    "Các video không cùng định dạng nên ghép nhanh (không mã hóa lại) có thể bị lỗi hình/tiếng:\n\n" + why +
                    "\n\nChuyển sang ghép có mã hóa lại? (chậm hơn nhưng chắc chắn xem được)\n\nYes: mã hóa lại   No: vẫn ghép nhanh   Cancel: hủy",
                    "Ghép video", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning, MessageBoxResult.Yes);
                if (ask == MessageBoxResult.Cancel) { StatusText.Text = "Đã hủy."; return; }
                if (ask == MessageBoxResult.Yes) { fast = false; MergeFastBox.IsChecked = false; }
                Logger.Info("Ghép video: định dạng khác nhau (" + why + "), người dùng chọn " + (fast ? "vẫn ghép nhanh." : "mã hóa lại."));
            }
        }
        else Logger.Info("Không thấy ffprobe.exe cạnh ffmpeg.exe: bỏ qua kiểm tra định dạng và % tiến độ khi ghép.");

        var (enc, threads) = fast ? (null, 0) : await PickEncoderAsync(exe);
        VideoMergeFix fix;
        try { fix = new VideoMergeFix(exe, paths, fast, null, enc, threads, total); }
        catch (ArgumentException ex) { StatusText.Text = ex.Message; return; }
        await RunFixAsync(fix, fix.OutputPath);
    }

    private void Reveal_Click(object sender, RoutedEventArgs e)
    {
        if (_lastOutput == null || !File.Exists(_lastOutput)) { StatusText.Text = "Chưa có file kết quả để mở."; return; }
        try { Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + _lastOutput + "\"") { UseShellExecute = true }); }
        catch (Exception ex) { StatusText.Text = "Không mở được thư mục: " + ex.Message; }
    }
}
