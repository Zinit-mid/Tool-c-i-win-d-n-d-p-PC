using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using PCTool.Core.Framework;
using PCTool.Core.Images;
using PCTool.Services;

namespace PCTool.Views;

public partial class ImageResizeView : UserControl
{
    private readonly FixExecutor _executor = new(new RestorePointService());
    private readonly List<string> _files = new();
    private string? _outDir;
    private string? _lastOut;

    public ImageResizeView()
    {
        InitializeComponent();
        DryRunBox.IsChecked = SettingsService.Default.DryRunDefault;
        foreach (var (name, w, h) in ImageResize.Presets) SizeBox.Items.Add(new ComboBoxItem { Content = name, Tag = (w, h) });
        SizeBox.Items.Add(new ComboBoxItem { Content = "Theo phần trăm", Tag = null });
        SizeBox.SelectedIndex = 0;
    }

    private string Filter => "Ảnh|" + string.Join(";", ImageResize.InputExtensions.Select(e => "*" + e));

    private void AddFiles(IEnumerable<string> files)
    {
        foreach (var f in files.Where(ImageResize.IsSupported))
            if (!_files.Contains(f, StringComparer.OrdinalIgnoreCase) && _files.Count < ImageResize.MaxFiles) _files.Add(f);
        Refresh();
    }

    private void Refresh()
    {
        FilesText.Text = _files.Count == 0 ? "Chưa chọn ảnh nào."
            : $"Đã chọn {_files.Count} ảnh: {string.Join(", ", _files.Take(5).Select(Path.GetFileName))}{(_files.Count > 5 ? "..." : "")}";
        OutText.Text = OutDir ?? "(thư mục \"Ảnh đã thu nhỏ\" cạnh ảnh đầu tiên)";
    }

    private string? OutDir => _outDir ?? (_files.Count > 0 ? Path.Combine(Path.GetDirectoryName(_files[0])!, ImageResize.DefaultFolderName) : null);

    private void PickFiles_Click(object sender, RoutedEventArgs e)
    {
        var d = new OpenFileDialog { Filter = Filter, Multiselect = true, Title = "Chọn ảnh" };
        if (d.ShowDialog() == true) AddFiles(d.FileNames);
    }

    private void PickFolder_Click(object sender, RoutedEventArgs e)
    {
        var d = new OpenFolderDialog { Title = "Chọn thư mục ảnh (chỉ lấy ảnh nằm ngay trong thư mục, không lấy thư mục con)" };
        if (d.ShowDialog() != true) return;
        try { AddFiles(Directory.EnumerateFiles(d.FolderName).OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { StatusText.Text = "Không đọc được thư mục: " + ex.Message; }
    }

    private void Clear_Click(object sender, RoutedEventArgs e) { _files.Clear(); _outDir = null; Refresh(); }

    private void PickOut_Click(object sender, RoutedEventArgs e)
    {
        var d = new OpenFolderDialog { Title = "Chọn nơi lưu ảnh mới" };
        if (d.ShowDialog() == true) { _outDir = d.FolderName; Refresh(); }
    }

    private void SizeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        bool pct = SizeBox.SelectedItem is ComboBoxItem { Tag: null };
        PercentBox.Visibility = PercentLabel.Visibility = pct ? Visibility.Visible : Visibility.Collapsed;
    }

    private ImageResizeOptions BuildOptions()
    {
        var fmt = FormatBox.SelectedItem is ComboBoxItem { Tag: "Png" } ? ImageOutFormat.Png : ImageOutFormat.Jpeg;
        if (!int.TryParse(QualityBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var q)) throw new ArgumentException("Chất lượng JPG phải là số.");
        ImageResizeOptions o;
        if (SizeBox.SelectedItem is ComboBoxItem { Tag: ValueTuple<int, int> box }) o = new(box.Item1, box.Item2, 0, fmt, q);
        else
        {
            if (!int.TryParse(PercentBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var p)) throw new ArgumentException("Phần trăm phải là số.");
            o = new(0, 0, p, fmt, q);
        }
        ImageResize.Validate(o);
        return o;
    }

    private async void Run_Click(object sender, RoutedEventArgs e)
    {
        if (_files.Count == 0 || OutDir is null) { StatusText.Text = "Hãy chọn ảnh trước."; return; }
        ImageResizeFix fix;
        try { fix = new ImageResizeFix(_files.ToList(), OutDir, BuildOptions(), new WicImageCodec()); }
        catch (ArgumentException ex) { StatusText.Text = ex.Message; return; }

        RunButton.IsEnabled = false;
        Progress.IsIndeterminate = true;
        try
        {
            StatusText.Text = await FixUi.RunAsync(_executor, fix, DryRunBox.IsChecked == true, m => StatusText.Text = m);
            if (fix.Written.Count > 0) { _lastOut = OutDir; OpenButton.IsEnabled = true; }
        }
        finally { RunButton.IsEnabled = true; Progress.IsIndeterminate = false; }
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (_lastOut is null || !Directory.Exists(_lastOut)) return;
        try { Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { _lastOut }, UseShellExecute = false }); }
        catch (Exception ex) { StatusText.Text = "Không mở được thư mục: " + ex.Message; }
    }
}
