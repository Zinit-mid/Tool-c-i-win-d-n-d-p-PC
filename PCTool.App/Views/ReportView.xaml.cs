using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using PCTool.Core.Drivers;
using PCTool.Core.Framework;
using PCTool.Core.Hardware;
using PCTool.Core.License;
using PCTool.Core.Report;
using PCTool.Core.Startup;

namespace PCTool.Views;

public partial class ReportView : UserControl
{
    public ReportView() => InitializeComponent();

    private void Busy(bool on) { ReportButton.IsEnabled = LicenseButton.IsEnabled = !on; Progress.IsIndeterminate = on; }

    private static async Task<T?> Try<T>(Func<Task<T>> f) where T : class
    {
        try { return await f(); } catch (Exception ex) { Logger.Warn("Báo cáo: một phần không đọc được: " + ex.Message); return null; }
    }

    private async void License_Click(object s, RoutedEventArgs e)
    {
        Busy(true);
        try
        {
            var l = await LicenseChecker.ReadAsync(null, CancellationToken.None);
            OutBox.Text = l.Count == 0 ? "Không đọc được sản phẩm nào có khóa." : string.Join(Environment.NewLine, l.Select(x => $"{x.Name}: {x.StatusText}"));
            StatusText.Text = "Chỉ xem. PCTool không kích hoạt, không đổi khóa.";
        }
        catch (Exception ex) { StatusText.Text = "Không đọc được: " + ex.Message; }
        finally { Busy(false); }
    }

    private async void Report_Click(object s, RoutedEventArgs e)
    {
        Busy(true);
        StatusText.Text = "Đang thu thập thông tin (có thể mất 1 phút)...";
        try
        {
            // 4 phần độc lập: chạy cùng lúc (máy yếu: 2 phần một lúc). Thông số phần cứng dùng lại nếu vừa đọc trong 10 phút.
            var plan = await PCTool.Core.Perf.WorkPlan.CurrentAsync();
            using var gate = new SemaphoreSlim(plan.LowEnd ? 2 : 4);
            async Task<T?> Part<T>(Func<Task<T>> f) where T : class
            {
                await gate.WaitAsync();
                try { return await Try(() => Task.Run(f)); } finally { gate.Release(); }
            }
            using var perf = PCTool.Core.Perf.PerfTimer.Start($"Báo cáo máy (4 phần, {(plan.LowEnd ? 2 : 4)} phần cùng lúc)");
            var hwT = Part(() => HardwareReportCache.GetAsync(c => new WmiHardwareReader().ReadAsync(c), CancellationToken.None));
            var drvT = Part(() => DriverScanner.ScanAsync(null, CancellationToken.None));
            var licT = Part(() => LicenseChecker.ReadAsync(null, CancellationToken.None));
            var stT = Part(() => StartupScanner.ScanAsync(null, CancellationToken.None));
            await Task.WhenAll(hwT, drvT, licT, stT);
            var hw = hwT.Result; var drv = drvT.Result; var lic = licT.Result; var st = stT.Result;
            List<string>? tail = null;
            try { tail = Logger.Tail(30).ToList(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            OutBox.Text = MachineReport.Build(DateTimeOffset.Now, hw?.ToText() ?? "", drv, lic, st, tail);
            StatusText.Text = "Xong. Bấm Sao chép hoặc Lưu ra file để gửi.";
        }
        catch (Exception ex) { StatusText.Text = "Không tạo được: " + ex.Message; }
        finally { Busy(false); }
    }

    private void Copy_Click(object s, RoutedEventArgs e)
    {
        if (OutBox.Text.Length == 0) { StatusText.Text = "Chưa có nội dung."; return; }
        Clipboard.SetText(OutBox.Text);
        StatusText.Text = "Đã sao chép.";
    }

    private void Save_Click(object s, RoutedEventArgs e)
    {
        if (OutBox.Text.Length == 0) { StatusText.Text = "Chưa có nội dung."; return; }
        var dlg = new SaveFileDialog { FileName = $"bao-cao-may-{DateTime.Now:yyyyMMdd-HHmm}.txt", Filter = "Văn bản (*.txt)|*.txt" };
        if (dlg.ShowDialog() != true) return;
        try { File.WriteAllText(dlg.FileName, OutBox.Text); StatusText.Text = "Đã lưu: " + dlg.FileName; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { StatusText.Text = "Không lưu được: " + ex.Message; }
    }
}
