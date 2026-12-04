using System.IO;
using System.Windows;
using System.Windows.Controls;
using PCTool.Core.Framework;
using PCTool.Core.Privacy;
using PCTool.Core.Windows;

namespace PCTool.Views;

public partial class PrivacyView : UserControl
{
    private readonly FixExecutor _executor = new(new RestorePointService());
    private readonly Dictionary<string, (CheckBox Box, TextBlock State)> _tweaks = new();
    private readonly Dictionary<string, CheckBox> _lists = new();

    public PrivacyView()
    {
        InitializeComponent();
        DryRunBox.IsChecked = SettingsService.Default.DryRunDefault;
        foreach (var g in PrivacyCatalog.All.GroupBy(t => t.Group))
        {
            TweakRows.Children.Add(new TextBlock { Text = g.Key, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 6, 0, 4) });
            foreach (var t in g)
            {
                var panel = new StackPanel();
                panel.Children.Add(new TextBlock { Text = t.Title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
                panel.Children.Add(new TextBlock { Text = t.Note, Foreground = System.Windows.Media.Brushes.Gray, TextWrapping = TextWrapping.Wrap });
                var st = new TextBlock { Text = "(chưa đọc)", Foreground = System.Windows.Media.Brushes.SteelBlue };
                panel.Children.Add(st);
                var cb = new CheckBox { Content = panel, Margin = new Thickness(0, 0, 0, 8) };
                _tweaks[t.Id] = (cb, st);
                TweakRows.Children.Add(cb);
            }
        }
        foreach (var l in HostsBlock.Lists)
        {
            var panel = new StackPanel();
            panel.Children.Add(new TextBlock { Text = $"{l.Title} ({l.Source})", FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            panel.Children.Add(new TextBlock { Text = l.Note, Foreground = System.Windows.Media.Brushes.Gray, TextWrapping = TextWrapping.Wrap });
            var cb = new CheckBox { Content = panel, Margin = new Thickness(0, 0, 0, 6), IsChecked = false };
            _lists[l.Id] = cb;
            HostsRows.Children.Add(cb);
        }
        Loaded += (_, _) => ShowHostsState();
    }

    private bool Dry => DryRunBox.IsChecked == true;
    private List<string> TickedTweaks => _tweaks.Where(kv => kv.Value.Box.IsChecked == true).Select(kv => kv.Key).ToList();

    private void SelectAll_Click(object sender, RoutedEventArgs e) { foreach (var v in _tweaks.Values) v.Box.IsChecked = true; }
    private void SelectNone_Click(object sender, RoutedEventArgs e) { foreach (var v in _tweaks.Values) v.Box.IsChecked = false; }

    private async Task Run(IFix fix)
    {
        Progress.IsIndeterminate = true;
        try { StatusText.Text = await FixUi.RunAsync(_executor, fix, Dry, m => StatusText.Text = m); }
        finally { Progress.IsIndeterminate = false; }
    }

    private async void ReadTweaks_Click(object sender, RoutedEventArgs e)
    {
        Progress.IsIndeterminate = true;
        try
        {
            var states = await PrivacyCatalog.ReadAsync(null, CancellationToken.None);
            foreach (var (id, st) in states)
                _tweaks[id].State.Text = st switch
                {
                    PrivacyCatalog.State.On => "Đang áp dụng",
                    PrivacyCatalog.State.Off => "Mặc định của Windows",
                    _ => "Áp dụng một phần (có thể do chính sách công ty hoặc app khác đặt)"
                };
            StatusText.Text = "Đã đọc (chưa đổi gì).";
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException) { StatusText.Text = "Chưa đọc được: " + ex.Message; }
        finally { Progress.IsIndeterminate = false; }
    }

    private async void ApplyTweaks_Click(object sender, RoutedEventArgs e)
    {
        if (TickedTweaks.Count == 0) { StatusText.Text = "Hãy tick ít nhất một mục."; return; }
        await Run(new PrivacyTweaksFix(TickedTweaks, true));
    }

    private async void RevertTweaks_Click(object sender, RoutedEventArgs e)
    {
        if (TickedTweaks.Count == 0) { StatusText.Text = "Hãy tick mục muốn trả về mặc định."; return; }
        await Run(new PrivacyTweaksFix(TickedTweaks, false));
    }

    private async void RestartExplorer_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show("Thanh taskbar và các cửa sổ thư mục đang mở sẽ tắt rồi hiện lại sau vài giây. File đang mở trong app khác không bị ảnh hưởng.\n\nTiếp tục?",
                "Khởi động lại Explorer", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        var r = await PowerShellRunner.RunAsync(PrivacyCatalog.RestartExplorerScript, CancellationToken.None, 30);
        StatusText.Text = r.ExitCode == 0 ? "Đã khởi động lại Explorer." : "Không khởi động lại được Explorer: " + r.Error.Trim();
    }

    private void ShowHostsState()
    {
        try
        {
            var st = HostsBlock.Read(File.Exists(HostsBlock.DefaultHostsPath()) ? File.ReadAllText(HostsBlock.DefaultHostsPath()) : "");
            HostsState.Text = st.Broken ? "Khối chặn của PCTool trong file hosts bị hỏng. Hãy khôi phục bản sao lưu: " + HostsBlock.DefaultBackupPath()
                : st.ActiveIds.Count == 0 ? "Đang KHÔNG chặn gì qua file hosts."
                : $"Đang chặn {st.Entries:N0} tên miền ({string.Join(", ", st.ActiveIds.Select(id => HostsBlock.Find(id)!.Title))}).";
            foreach (var (id, cb) in _lists) cb.IsChecked = st.ActiveIds.Contains(id);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { HostsState.Text = "Không đọc được file hosts: " + ex.Message; }
    }

    private void ReadHosts_Click(object sender, RoutedEventArgs e) => ShowHostsState();

    private async void Block_Click(object sender, RoutedEventArgs e)
    {
        var ids = _lists.Where(kv => kv.Value.IsChecked == true).Select(kv => kv.Key).ToList();
        if (ids.Count == 0) { StatusText.Text = "Hãy tick ít nhất một danh sách."; return; }
        await Run(new HostsBlockFix(ids));
        ShowHostsState();
    }

    private async void Unblock_Click(object sender, RoutedEventArgs e)
    {
        await Run(new HostsUnblockFix());
        ShowHostsState();
    }
}
