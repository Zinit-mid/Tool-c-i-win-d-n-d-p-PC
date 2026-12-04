using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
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
        if (VideoInfo.CheckVideo(dlg.FileName) is { } err) { StatusText.Text = err; return; }
        _cutFile = dlg.FileName;
        CutPath.Text = _cutFile;
        StatusText.Text = "Đã chọn video. Nhập điểm bắt đầu và kết thúc rồi bấm Cắt.";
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
