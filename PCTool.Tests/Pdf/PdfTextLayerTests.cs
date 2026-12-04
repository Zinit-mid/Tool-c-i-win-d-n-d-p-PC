using System.Text;
using PCTool.Core.Ocr;

namespace PCTool.Tests.Pdf;

public class PdfTextLayerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pct-layer-" + Guid.NewGuid().ToString("N"));
    public PdfTextLayerTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    /// <summary>PDF tối giản viết tay: mỗi trang một dòng chữ Helvetica (null = trang trắng, không có chữ).</summary>
    private string MakeTextPdf(string name, params string?[] pages)
    {
        var objs = new List<string>();
        int n = pages.Length;
        // 1: catalog, 2: pages, 3: font, rồi mỗi trang 2 đối tượng (page, content)
        var kids = string.Join(" ", Enumerable.Range(0, n).Select(i => $"{4 + i * 2} 0 R"));
        objs.Add("<< /Type /Catalog /Pages 2 0 R >>");
        objs.Add($"<< /Type /Pages /Kids [{kids}] /Count {n} >>");
        objs.Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>");
        foreach (var t in pages)
        {
            int content = objs.Count + 2;
            objs.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 3 0 R >> >> /Contents {content} 0 R >>");
            var stream = t == null ? "" : $"BT /F1 12 Tf 50 700 Td ({t}) Tj ET";
            objs.Add($"<< /Length {Encoding.ASCII.GetByteCount(stream)} >>\nstream\n{stream}\nendstream");
        }

        var sb = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (int i = 0; i < objs.Count; i++)
        {
            offsets.Add(Encoding.ASCII.GetByteCount(sb.ToString()));
            sb.Append($"{i + 1} 0 obj\n{objs[i]}\nendobj\n");
        }
        int xref = Encoding.ASCII.GetByteCount(sb.ToString());
        sb.Append($"xref\n0 {objs.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) sb.Append($"{o:D10} 00000 n \n");
        sb.Append($"trailer\n<< /Size {objs.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");

        var p = Path.Combine(_dir, name);
        File.WriteAllBytes(p, Encoding.ASCII.GetBytes(sb.ToString()));
        return p;
    }

    private const string Sentence = "Hello world, this PDF already has a real text layer inside it.";

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   \n ", false)]
    [InlineData("Ngắn quá", false)]
    [InlineData("Hóa đơn bán hàng số 12345, ngày 04 tháng 12 năm 2026, cửa hàng Minh Lợi.", true)]
    public void IsUsable_DependsOnAmountOfText(string? text, bool expected)
        => Assert.Equal(expected, PdfTextLayer.IsUsable(text));

    [Fact]
    public void IsUsable_RejectsGarbledFontText()
    {
        var garbled = new string('a', 40) + new string('�', 10);
        Assert.False(PdfTextLayer.IsUsable(garbled));
        var privateUse = new string('b', 40) + new string('', 10);
        Assert.False(PdfTextLayer.IsUsable(privateUse));
    }

    [Fact]
    public void ReadPages_TextPage_ReturnsText_BlankPage_ReturnsNull()
    {
        var p = MakeTextPdf("mix.pdf", Sentence, null, Sentence);
        var pages = PdfTextLayer.ReadPages(p, 50);
        Assert.Equal(3, pages.Count);
        Assert.Contains("real text layer", pages[0]);
        Assert.Null(pages[1]);
        Assert.Contains("Hello world", pages[2]);
    }

    [Fact]
    public void ReadPages_ScannedLikePdfFromPdfSharp_AllNull()
    {
        var p = Path.Combine(_dir, "blank.pdf");
        using (var d = new PdfSharp.Pdf.PdfDocument()) { d.AddPage(); d.AddPage(); d.Save(p); }
        var pages = PdfTextLayer.ReadPages(p, 50);
        Assert.Equal(2, pages.Count);
        Assert.All(pages, Assert.Null);
    }

    [Fact]
    public void ReadPages_TooManyPages_Throws()
    {
        var p = MakeTextPdf("many.pdf", Sentence, Sentence, Sentence);
        var ex = Assert.Throws<InvalidOperationException>(() => PdfTextLayer.ReadPages(p, 2));
        Assert.Contains("3 trang", ex.Message);
    }

    [Fact]
    public void ReadPages_CorruptFile_ThrowsInvalidOperation()
    {
        var p = Path.Combine(_dir, "hong.pdf");
        File.WriteAllText(p, "day khong phai PDF");
        Assert.Throws<InvalidOperationException>(() => PdfTextLayer.ReadPages(p, 50));
    }

    [Fact]
    public void ReadPages_DoesNotModifyFile()
    {
        var p = MakeTextPdf("ro.pdf", Sentence);
        var before = File.ReadAllBytes(p);
        PdfTextLayer.ReadPages(p, 50);
        Assert.Equal(before, File.ReadAllBytes(p));
    }
}
