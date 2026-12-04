using System.ComponentModel;
using System.Windows;
using PCTool.Core.AppInstaller;
using PCTool.Core.Framework;

namespace PCTool.Views;

public partial class UpgradeAppsWindow : Window
{
    public sealed class Row : INotifyPropertyChanged
    {
        private bool _selected = true;
        public Row(UpgradeItem item) => Item = item;
        public UpgradeItem Item { get; }
        public bool Selected { get => _selected; set { _selected = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Selected))); } }
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private readonly FixExecutor _executor = new(new RestorePointService());
    private readonly ProcessRunner _runner = new();
    private List<Row> _rows = new();
    private CancellationTokenSource? _cts;

    public UpgradeAppsWindow()
    {
        InitializeComponent();
        DryRunBox.IsChecked = SettingsService.Default.DryRunDefault;
    }

    private void SetBusy(bool busy)
    {
        ScanButton.IsEnabled = !busy;
        UpgradeButton.IsEnabled = !busy && _rows.Count > 0;
        StopButton.IsEnabled = busy;
        Progress.IsIndeterminate = busy && Progress.Value == 0;
    }

    private async void ScanButton_Click(object sender, RoutedEventArgs e)
    {
        Progress.Value = 0;
        SetBusy(true);
        StatusText.Text = "Đang hỏi winget app nào có bản mới (có thể mất 10-30 giây)...";
        _cts = new CancellationTokenSource();
        try
        {
            IReadOnlyList<UpgradeItem> items;
            using (PCTool.Core.Perf.PerfTimer.Start("Tìm bản cập nhật app"))
                items = await AppUpgradeScanner.ScanAsync(_runner, _cts.Token);
            _rows = items.Select(i => new Row(i)).ToList();
            ItemsList.ItemsSource = _rows;
            AllBox.IsChecked = _rows.Count > 0;
            StatusText.Text = _rows.Count == 0 ? "Tất cả app đều đã mới nhất (theo winget)." : $"Có {_rows.Count} app có bản mới.";
        }
        catch (OperationCanceledException) { StatusText.Text = "Đã dừng."; }
        catch (InvalidOperationException ex) { StatusText.Text = ex.Message; }
        finally { SetBusy(false); }
    }

    private async void UpgradeButton_Click(object sender, RoutedEventArgs e)
    {
        if (SettingsService.Default.SafeMode) { StatusText.Text = "Đã khóa: " + SettingsService.SafeModeMessage; return; }
        var chosen = _rows.Where(r => r.Selected).Select(r => r.Item).ToList();
        if (chosen.Count == 0) { StatusText.Text = "Chưa chọn app nào."; return; }
        bool dry = DryRunBox.IsChecked == true;
        var text = $"Sẽ cập nhật {chosen.Count} app bằng winget, lần lượt từng app:\n• " +
                   string.Join("\n• ", chosen.Take(15).Select(i => i.Display)) + (chosen.Count > 15 ? "\n• ..." : "") +
                   "\n\nNên đóng các app đó trước. Không hoàn tác được (muốn về bản cũ phải tự cài lại)." +
                   (dry ? "\n\n(Chế độ chạy thử: chỉ mô phỏng.)" : "") + "\n\nĐồng ý?";
        if (MessageBox.Show(this, text, "Cập nhật app", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
        { StatusText.Text = "Đã hủy."; return; }

        _cts = new CancellationTokenSource();
        Progress.Value = 1;
        SetBusy(true);
        int ok = 0, done = 0;
        var failed = new List<string>();
        try
        {
            foreach (var item in chosen)
            {
                _cts.Token.ThrowIfCancellationRequested();
                StatusText.Text = $"({done + 1}/{chosen.Count}) Đang cập nhật {item.Name}...";
                var res = await _executor.RunAsync(new UpgradeAppFix(item, _runner), SettingsService.Default.BuildOptions(dry),
                    new Progress<string>(m => StatusText.Text = $"({done + 1}/{chosen.Count}) {m}"), _cts.Token);
                if (res.IsSuccess) ok++; else failed.Add($"{item.Name}: {FixUi.Describe(res)}");
                done++;
                Progress.Value = 100.0 * done / chosen.Count;
            }
            StatusText.Text = (dry ? $"Chạy thử xong {ok} app, chưa thay đổi gì." : $"Xong {ok}/{chosen.Count} app.") +
                              (failed.Count > 0 ? "\nChưa được:\n" + string.Join("\n", failed) : "");
        }
        catch (OperationCanceledException) { StatusText.Text = $"Đã dừng sau {done} app."; }
        finally
        {
            Progress.Value = 0;
            SetBusy(false);
        }
    }

    private void StopButton_Click(object sender, RoutedEventArgs e) => _cts?.Cancel();

    private void AllBox_Changed(object sender, RoutedEventArgs e)
    {
        foreach (var r in _rows) r.Selected = AllBox.IsChecked == true;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (StopButton.IsEnabled) { e.Cancel = true; StatusText.Text = "Đang chạy: bấm Dừng rồi đợi xong app hiện tại mới đóng được."; }
        base.OnClosing(e);
    }
}
