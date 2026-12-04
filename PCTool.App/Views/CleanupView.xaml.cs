using System.Windows;
using System.Windows.Controls;
using PCTool.Core.Framework;
using PCTool.Core.Optimize;

namespace PCTool.Views;

public partial class CleanupView : UserControl
{
    private List<CleanupItem> _items = CleanupScanner.BuildItems();
    private CancellationTokenSource? _cts;

    public CleanupView()
    {
        InitializeComponent();
        DryRunBox.IsChecked = SettingsService.Default.DryRunDefault;
        ItemsGrid.ItemsSource = _items;
    }

    private void SetBusy(bool busy)
    {
        ScanButton.IsEnabled = !busy;
        CleanButton.IsEnabled = !busy && _items.Any(i => i.SizeBytes > 0 || i.IsRecycleBin);
        CancelButton.IsEnabled = busy;
        DryRunBox.IsEnabled = !busy;
        if (!busy) Progress.Value = 0;
    }

    /// <summary>
    /// Làm mới DataGrid. Nếu người dùng đang tick/sửa dở một ô (lúc quét lâu họ vẫn bấm được),
    /// Items.Refresh() sẽ ném InvalidOperationException ("Refresh is not allowed during an
    /// AddNew or EditItem transaction"), nên phải commit (hoặc hủy) giao dịch sửa trước.
    /// </summary>
    private void RefreshGrid()
    {
        if (!ItemsGrid.CommitEdit(DataGridEditingUnit.Row, true))
            ItemsGrid.CancelEdit(DataGridEditingUnit.Row);

        if (ItemsGrid.Items is System.ComponentModel.IEditableCollectionView ecv)
        {
            if (ecv.IsAddingNew) ecv.CancelNew();
            if (ecv.IsEditingItem) ecv.CancelEdit();
        }

        ItemsGrid.Items.Refresh();
    }

    private async void ScanButton_Click(object sender, RoutedEventArgs e)
    {
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        SetBusy(true);
        StatusText.Text = "Đang quét...";
        Logger.Info("Bắt đầu quét rác.");

        using var perf = PCTool.Core.Perf.PerfTimer.Start("Quét rác (tất cả mục)");
        try
        {
            var items = _items.ToList();
            var plan = await PCTool.Core.Perf.WorkPlan.CurrentAsync();
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                StatusText.Text = $"Đang quét: {item.Name}";
                await Task.Run(() =>
                {
                    using var bg = PCTool.Core.Perf.BackgroundIoScope.Enter(plan.LowEnd);
                    CleanupScanner.Scan(item, ct);
                }, ct);
                Progress.Value = (i + 1) * 100.0 / items.Count;
            }

            RefreshGrid();
            long total = _items.Sum(i => i.SizeBytes);
            StatusText.Text = $"Quét xong. Tổng có thể dọn: {CleanupItem.FormatSize(total)}";
            Logger.Info($"Quét xong, tổng {CleanupItem.FormatSize(total)}.");
            perf.Note($"{_items.Sum(i => i.FileCount)} file");
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "Đã dừng.";
            Logger.Warn("Đã dừng quét.");
        }
        catch (Exception ex)
        {
            StatusText.Text = "Quét lỗi, xem nhật ký.";
            Logger.Error($"Lỗi khi quét: {ex}");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void CleanButton_Click(object sender, RoutedEventArgs e)
    {
        if (SettingsService.Default.SafeMode)
        {
            StatusText.Text = "Đã khóa: " + SettingsService.SafeModeMessage;
            return;
        }

        var chosen = _items.Where(i => i.Selected).ToList();
        if (chosen.Count == 0)
        {
            MessageBox.Show("Chưa chọn mục nào để dọn.", "PCTool");
            return;
        }

        bool dry = DryRunBox.IsChecked == true;
        long expect = chosen.Sum(i => i.SizeBytes);

        if (!dry)
        {
            var names = string.Join("\n - ", chosen.Select(i => i.Name));
            var ask = MessageBox.Show(
                $"Sẽ xóa các mục sau (khoảng {CleanupItem.FormatSize(expect)}):\n - {names}\n\nTiếp tục?",
                "Xác nhận dọn dẹp", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (ask != MessageBoxResult.Yes) return;
        }

        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        SetBusy(true);
        Logger.Info(dry ? "Bắt đầu dọn (CHẠY THỬ)." : "Bắt đầu dọn thật.");

        // Mọi thao tác dọn đi qua khung chung: chạy thử / chế độ an toàn / nhật ký / kiểm tra lại.
        var executor = new FixExecutor(new RestorePointService());
        var options = SettingsService.Default.BuildOptions(dry);
        var progress = new Progress<string>(m => StatusText.Text = m);
        int ok = 0, failed = 0;
        string? lastProblem = null;

        try
        {
            for (int i = 0; i < chosen.Count; i++)
            {
                var result = await executor.RunAsync(new CleanupFix(chosen[i]), options, progress, ct);
                if (result.IsSuccess) ok++;
                else { failed++; lastProblem = result.Message; }
                Progress.Value = (i + 1) * 100.0 / chosen.Count;
            }

            RefreshGrid();
            StatusText.Text = dry
                ? $"[Chạy thử] Đã mô phỏng {ok} mục, máy chưa bị thay đổi. Xem chi tiết trong nhật ký."
                : $"Xong: dọn {ok} mục" + (failed > 0 ? $", {failed} mục chưa xong ({lastProblem})" : "") + ". Bấm Quét để xem còn lại bao nhiêu.";
            Logger.Info(StatusText.Text);
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "Đã dừng.";
            Logger.Warn("Đã dừng dọn.");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e) => _cts?.Cancel();
}
