using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using PCTool.Core.AppInstaller;
using PCTool.Core.Framework;
using PCTool.Core.Ocr;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;

namespace PCTool.Views;

public partial class OcrView : UserControl
{
    private CancellationTokenSource? _cts;
    private string? _path;

    public OcrView()
    {
        InitializeComponent();
        DryRunBox.IsChecked = SettingsService.Default.DryRunDefault;
        foreach (var m in TesseractInfo.Modes) ModeBox.Items.Add(new ComboBoxItem { Content = m.Title, Tag = m.Spec });
        ModeBox.SelectedIndex = 0;
        RefreshSetup();
    }

    private void RefreshSetup()
    {
        var exe = TesseractInfo.FindExe();
        if (exe == null)
        {
            SetupText.Text = "Tesseract: CHƯA cài. Bấm \"Cài Tesseract\" (cần Internet, cài bằng winget), rồi \"Tải dữ liệu Việt + Anh\".";
            InstallDataButton.IsEnabled = false;
            return;
        }

        bool vie = TesseractInfo.HasData(exe, "vie"), eng = TesseractInfo.HasData(exe, "eng");
        SetupText.Text = $"Tesseract: đã cài. Dữ liệu tiếng Việt: {(vie ? "có" : "CHƯA có")}, tiếng Anh: {(eng ? "có" : "CHƯA có")}." +
                         (vie && eng ? "" : " Bấm \"Tải dữ liệu Việt + Anh\".");
        InstallDataButton.IsEnabled = !(vie && eng);
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "Ảnh hoặc PDF|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff;*.pdf|Tất cả file|*.*" };
        if (dlg.ShowDialog() != true) return;
        if (OcrInfo.CheckInput(dlg.FileName) is { } err) { StatusText.Text = err; return; }
        _path = dlg.FileName;
        PathBox.Text = _path;
        StatusText.Text = "Đã chọn file. Chọn kiểu đọc rồi bấm \"Đọc chữ\".";
    }

    private async void InstallTess_Click(object sender, RoutedEventArgs e)
    {
        if (TesseractInfo.FindExe() != null) { StatusText.Text = "Tesseract đã được cài."; RefreshSetup(); return; }
        var executor = new FixExecutor(new RestorePointService());
        var fix = new InstallAppFix(TesseractInfo.InstallEntry, new ProcessRunner(), "", _ => { });
        StatusText.Text = "Đang xử lý...";
        StatusText.Text = await FixUi.RunAsync(executor, fix, DryRunBox.IsChecked == true, m => StatusText.Text = m);
        RefreshSetup();
        if (TesseractInfo.FindExe() == null && DryRunBox.IsChecked != true)
            StatusText.Text += "\nChưa thấy Tesseract ở thư mục Program Files. Thử đóng và mở lại PCTool; nếu vẫn vậy, mở \"Nhật ký thao tác\" ở dưới và gửi tôi dòng báo lỗi.";
    }

    private async void InstallData_Click(object sender, RoutedEventArgs e)
    {
        var exe = TesseractInfo.FindExe();
        if (exe == null) { StatusText.Text = "Cần cài Tesseract trước."; return; }
        var executor = new FixExecutor(new RestorePointService());
        StatusText.Text = "Đang xử lý...";
        StatusText.Text = await FixUi.RunAsync(executor, new TesseractDataFix(exe, TesseractInfo.LangCodes), DryRunBox.IsChecked == true, m => StatusText.Text = m);
        RefreshSetup();
    }

    private void SetBusy(bool busy)
    {
        StartButton.IsEnabled = !busy;
        StopButton.IsEnabled = busy;
        InstallTessButton.IsEnabled = !busy;
        Progress.IsIndeterminate = busy;
    }

    private static async Task<Windows.Data.Pdf.PdfDocument> OpenPdfAsync(string pdfPath)
    {
        var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(pdfPath));
        var doc = await Windows.Data.Pdf.PdfDocument.LoadFromFileAsync(file);
        if (doc.PageCount > OcrInfo.MaxPdfPages)
            throw new InvalidOperationException($"File có {doc.PageCount} trang, nhiều hơn {OcrInfo.MaxPdfPages}. Hãy tách PDF ra từng phần rồi đọc.");
        return doc;
    }

    /// <summary>Vẽ MỘT trang PDF ra ảnh PNG (rộng 2200 điểm ≈ 266 DPI với khổ A4, đủ nét cho OCR mà không quá nặng).</summary>
    private static async Task<string> RenderPageAsync(Windows.Data.Pdf.PdfDocument doc, uint index, string tempDir, CancellationToken ct)
    {
        using var page = doc.GetPage(index);
        var png = Path.Combine(tempDir, $"trang-{index + 1:000}.png");
        using var ms = new InMemoryRandomAccessStream();
        await page.RenderToStreamAsync(ms, new PdfPageRenderOptions { DestinationWidth = 2200 }).AsTask(ct);
        ms.Seek(0);
        using var src = ms.AsStreamForRead();
        using var fs = new FileStream(png, FileMode.CreateNew, FileAccess.Write);
        await src.CopyToAsync(fs, ct);
        return png;
    }

    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        if (OcrInfo.CheckInput(_path) is { } err) { StatusText.Text = err; return; }
        var spec = (ModeBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "vie+eng";
        bool useLayer = TextLayerBox.IsChecked == true;

        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        SetBusy(true);
        CopyButton.IsEnabled = SaveButton.IsEnabled = false;
        ResultBox.Clear();
        string? tempDir = null;
        using var perf = PCTool.Core.Perf.PerfTimer.Start("OCR");
        try
        {
            var full = Path.GetFullPath(_path!);

            // PDF có sẵn chữ (xuất từ Word, trình duyệt...): lấy luôn bằng PdfPig, nhanh hơn OCR rất nhiều.
            IReadOnlyList<string?>? layer = null;
            if (OcrInfo.IsPdf(full) && useLayer)
            {
                StatusText.Text = "Đang tìm chữ có sẵn trong PDF...";
                try { layer = await Task.Run(() => PdfTextLayer.ReadPages(full, OcrInfo.MaxPdfPages), ct); }
                catch (InvalidOperationException ex) { Logger.Info("Không lấy được chữ có sẵn, sẽ OCR: " + ex.Message); }
            }
            bool needOcr = layer == null || layer.Any(t => t == null);

            string? exe = null;
            if (needOcr)
            {
                exe = TesseractInfo.FindExe();
                if (exe == null) { StatusText.Text = "Chưa cài Tesseract. Bấm \"Cài Tesseract\" trước."; return; }
                var missing = spec.Split('+').Where(c => !TesseractInfo.HasData(exe, c)).ToList();
                if (missing.Count > 0)
                {
                    StatusText.Text = "Thiếu dữ liệu ngôn ngữ: " + string.Join(", ", missing) + ". Bấm \"Tải dữ liệu Việt + Anh\".";
                    return;
                }
            }

            Windows.Data.Pdf.PdfDocument? doc = null;
            int count = layer?.Count ?? 1;
            if (OcrInfo.IsPdf(full) && needOcr)
            {
                tempDir = Path.Combine(Path.GetTempPath(), "PCTool-ocr-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tempDir);
                doc = await OpenPdfAsync(full);
                count = (int)doc.PageCount;
            }
            int fromLayer = 0;

            // Máy yếu: Tesseract chỉ dùng 1 luồng để máy không đơ (Tesseract khuyên đặt OMP_THREAD_LIMIT=1 khi cần nhường CPU).
            var plan = await PCTool.Core.Perf.WorkPlan.CurrentAsync();
            var runner = new ProcessRunner(TesseractInfo.ThreadEnvironment(plan.LowEnd));
            var pages = new List<string>();
            for (int i = 0; i < count; i++)
            {
                ct.ThrowIfCancellationRequested();
                if (layer != null && i < layer.Count && layer[i] is { } ready)
                {
                    pages.Add(ready);
                    fromLayer++;
                    if (count > 1) ResultBox.Text = OcrInfo.JoinPages(pages);
                    continue;
                }
                // Vẽ – đọc – xóa từng trang: thấy kết quả sớm, không tốn chỗ chứa ảnh của cả file.
                string image = full;
                if (doc != null)
                {
                    StatusText.Text = $"Đang chuẩn bị trang {i + 1}/{count}...";
                    image = await RenderPageAsync(doc, (uint)i, tempDir!, ct);
                }
                StatusText.Text = $"Đang đọc {(count > 1 ? $"trang {i + 1}/{count}" : "ảnh")}...";
                var r = await TesseractInfo.RecognizeAsync(runner, exe!, image, spec, ct);
                if (doc != null) { try { File.Delete(image); } catch (IOException) { } }
                if (!r.Ok) { StatusText.Text = "Tesseract báo lỗi: " + r.Error; Logger.Warn("OCR lỗi: " + r.Error); return; }
                pages.Add(r.Text);
                if (count > 1) ResultBox.Text = OcrInfo.JoinPages(pages);
            }

            perf.Note($"{pages.Count} trang, {fromLayer} trang lấy chữ có sẵn");
            var text = OcrInfo.JoinPages(pages);
            ResultBox.Text = text;
            bool empty = string.IsNullOrWhiteSpace(text);
            CopyButton.IsEnabled = SaveButton.IsEnabled = !empty;
            StatusText.Text = empty
                ? "Không đọc ra chữ nào. Thử ảnh nét hơn, đúng chiều, hoặc đổi kiểu đọc."
                : fromLayer == pages.Count
                    ? $"Xong: {pages.Count} trang, lấy chữ có sẵn trong PDF (không cần OCR). Nếu thấy lỗi dấu, bỏ tick \"PDF có sẵn chữ thì lấy luôn\" rồi đọc lại."
                    : $"Xong: đọc {pages.Count} trang ({fromLayer} trang có sẵn chữ, {pages.Count - fromLayer} trang OCR). Hãy đọc lại, đặc biệt dấu tiếng Việt, số và tên riêng vì có thể sai.";
        }
        catch (OperationCanceledException) { StatusText.Text = "Đã dừng."; }
        catch (Exception ex)
        {
            StatusText.Text = "Không đọc được (file hỏng, có mật khẩu hoặc định dạng lạ): " + ex.Message;
            Logger.Warn("OCR lỗi: " + ex.Message);
        }
        finally
        {
            if (tempDir != null) { try { Directory.Delete(tempDir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
            SetBusy(false);
        }
    }

    private void Stop_Click(object sender, RoutedEventArgs e) => _cts?.Cancel();

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(ResultBox.Text); StatusText.Text = "Đã sao chép."; }
        catch (Exception ex) { StatusText.Text = "Không sao chép được: " + ex.Message; }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_path == null) return;
        try
        {
            var target = OcrInfo.OutputPath(_path);
            File.WriteAllText(target, ResultBox.Text, new UTF8Encoding(true));
            StatusText.Text = "Đã lưu: " + target;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusText.Text = "Không lưu được: " + ex.Message;
        }
    }
}
