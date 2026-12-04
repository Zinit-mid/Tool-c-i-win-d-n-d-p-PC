using System.Text;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace PCTool.Core.Ocr;

/// <summary>
/// Lấy chữ CÓ SẴN trong PDF (PDF xuất từ Word, trình duyệt...) bằng thư viện PdfPig, để khỏi phải vẽ trang ra ảnh rồi OCR.
/// PDF quét/chụp không có chữ thì trang đó trả null và vẫn OCR như cũ. Chỉ ĐỌC file.
/// </summary>
public static class PdfTextLayer
{
    /// <summary>Trang có ít nhất chừng này chữ/số mới coi là "có chữ dùng được".</summary>
    public const int MinLetters = 30;

    /// <summary>Tỉ lệ ký tự lỗi (ô vuông, ký tự điều khiển) tối đa; nhiều hơn là font PDF mã hóa lạ, nên OCR thay.</summary>
    public const double MaxBadRatio = 0.05;

    public static bool IsUsable(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        int letters = 0, bad = 0, total = 0;
        foreach (var r in text.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(r)) continue;
            total++;
            if (Rune.IsLetterOrDigit(r)) letters++;
            if (r.Value == 0xFFFD || Rune.IsControl(r) || Rune.GetUnicodeCategory(r) is System.Globalization.UnicodeCategory.PrivateUse) bad++;
        }
        return letters >= MinLetters && total > 0 && bad <= total * MaxBadRatio;
    }

    /// <summary>Chữ của từng trang (null nếu trang đó không có chữ dùng được). Lỗi mở file (hỏng, có mật khẩu) thì ném InvalidOperationException.</summary>
    public static IReadOnlyList<string?> ReadPages(string path, int maxPages)
    {
        try
        {
            using var doc = UglyToad.PdfPig.PdfDocument.Open(path);
            if (doc.NumberOfPages > maxPages)
                throw new InvalidOperationException($"File có {doc.NumberOfPages} trang, nhiều hơn {maxPages}. Hãy tách PDF ra từng phần rồi đọc.");
            var list = new List<string?>(doc.NumberOfPages);
            for (int i = 1; i <= doc.NumberOfPages; i++)
            {
                string? text;
                try
                {
                    var page = doc.GetPage(i);
                    text = ContentOrderTextExtractor.GetText(page);
                    if (string.IsNullOrWhiteSpace(text)) text = page.Text;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException) { text = null; }   // trang lỗi: để OCR lo
                list.Add(IsUsable(text) ? Normalize(text!) : null);
            }
            return list;
        }
        catch (InvalidOperationException) { throw; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new InvalidOperationException("Không đọc được chữ có sẵn trong PDF: " + ex.Message, ex);
        }
    }

    private static string Normalize(string s) => s.Replace("\r\n", "\n").Replace('\r', '\n').Normalize(NormalizationForm.FormC).Trim();
}
