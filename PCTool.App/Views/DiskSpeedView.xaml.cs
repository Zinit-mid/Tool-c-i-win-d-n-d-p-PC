using System.IO;
using System.Windows;
using System.Windows.Controls;
using PCTool.Core.Disk;
using PCTool.Core.Framework;

namespace PCTool.Views;

public partial class DiskSpeedView : UserControl
{
    private CancellationTokenSource? _cts;

    public DiskSpeedView()
    {
        InitializeComponent();
        LoadDrives();
    }

    private void LoadDrives()
    {
        DriveBox.Items.Clear();
        try
        {
            foreach (var d in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType is DriveType.Fixed or DriveType.Removable))
            {
                var label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? "" : $" {d.VolumeLabel}";
                DriveBox.Items.Add(new ComboBoxItem
                {
                    Content = $"{d.Name.TrimEnd('\\')}{label} (trống {PCTool.Core.Folders.SizeText.Of(d.AvailableFreeSpace)}){(d.DriveType == DriveType.Removable ? " · USB/thẻ nhớ" : "")}",
                    Tag = d.Name
                });
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { StatusText.Text = "Không đọc được danh sách ổ: " + ex.Message; }
        if (DriveBox.Items.Count > 0) DriveBox.SelectedIndex = 0;
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => LoadDrives();

    private static string Fmt(double mbs) => mbs >= 100 ? $"{mbs:N0} MB/s" : $"{mbs:N1} MB/s";

    private async void Run_Click(object sender, RoutedEventArgs e)
    {
        if (DriveBox.SelectedItem is not ComboBoxItem { Tag: string root }) { StatusText.Text = "Hãy chọn ổ."; return; }
        int mb = SizeBox.SelectedItem is ComboBoxItem { Tag: string s } && int.TryParse(s, out var v) ? v : 256;
        try { DiskSpeedTest.CheckFreeSpace(new DriveInfo(root).AvailableFreeSpace, mb); }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or ArgumentException) { StatusText.Text = ex.Message; return; }

        var folder = DiskSpeedTest.TestFolder(root);
        if (MessageBox.Show($"Sẽ ghi một file tạm {mb} MB vào {folder}, đo tốc độ rồi xóa ngay.\nMáy có thể hơi chậm trong lúc đo (30 giây đến 2 phút).\n\nĐồng ý?",
                "Đo tốc độ ổ", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;

        _cts = new CancellationTokenSource();
        RunButton.IsEnabled = false; CancelButton.IsEnabled = true; Progress.IsIndeterminate = true;
        ResultGrid.Visibility = Visibility.Collapsed; ExplainText.Text = "";
        var progress = new Progress<string>(m => StatusText.Text = m);
        try
        {
            var opts = new DiskSpeedOptions(mb);
            var r = await Task.Run(() => DiskSpeedTest.Run(folder, opts, progress, _cts.Token), _cts.Token);
            SeqRead.Text = Fmt(r.SeqReadMBs); SeqWrite.Text = Fmt(r.SeqWriteMBs);
            RndRead.Text = $"{Fmt(r.Rand4kReadMBs)} ({r.Rand4kReadIops:N0} IOPS)";
            RndWrite.Text = $"{Fmt(r.Rand4kWriteMBs)} ({r.Rand4kWriteIops:N0} IOPS)";
            ResultGrid.Visibility = Visibility.Visible;
            ExplainText.Text = string.Join("\n", DiskSpeedTest.Explain(r).Select(l => "• " + l));
            StatusText.Text = $"Đo xong ổ {root.TrimEnd('\\')}, đã xóa file tạm.";
            Logger.Info($"Đo tốc độ {root}: đọc {r.SeqReadMBs:N0}, ghi {r.SeqWriteMBs:N0}, 4K đọc {r.Rand4kReadMBs:N1}, 4K ghi {r.Rand4kWriteMBs:N1} MB/s.");
        }
        catch (OperationCanceledException) { StatusText.Text = "Đã dừng, đã xóa file tạm."; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            StatusText.Text = "Không đo được: " + ex.Message;
            Logger.Error($"Đo tốc độ ổ lỗi: {ex}");
        }
        finally { RunButton.IsEnabled = true; CancelButton.IsEnabled = false; Progress.IsIndeterminate = false; }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => _cts?.Cancel();
}
