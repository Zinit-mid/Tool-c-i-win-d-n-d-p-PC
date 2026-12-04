using PCTool.Core.Framework;

namespace PCTool.Core.Images;

public enum ImageOutFormat { Jpeg, Png }

/// <summary>Thu nhỏ theo khung tối đa (giữ tỉ lệ, không bao giờ phóng to). Percent khác 0 thì thu theo phần trăm thay cho khung.</summary>
public sealed record ImageResizeOptions(int MaxWidth, int MaxHeight, int Percent, ImageOutFormat Format, int JpegQuality = 85);

/// <summary>Bộ đọc/ghi ảnh. Bản thật dùng WIC có sẵn trong Windows (nằm ở PCTool.App); test dùng bản giả.</summary>
public interface IImageCodec
{
    /// <summary>Kích thước ảnh khi HIỂN THỊ (đã tính xoay theo EXIF).</summary>
    (int Width, int Height) Probe(string path);
    /// <summary>Ghi ảnh mới đã thu nhỏ (đã xoay đúng chiều, bỏ thông tin EXIF/GPS). Không bao giờ ghi đè <paramref name="dst"/> đã có.</summary>
    void Write(string src, string dst, int width, int height, ImageOutFormat format, int jpegQuality);
}

public static class ImageResize
{
    public const int MaxFiles = 2000;
    public const string DefaultFolderName = "Ảnh đã thu nhỏ";

    public static readonly IReadOnlyList<string> InputExtensions = new[] { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff", ".heic", ".webp", ".jfif" };

    /// <summary>Các cỡ có sẵn: tên → khung tối đa.</summary>
    public static readonly IReadOnlyList<(string Name, int W, int H)> Presets = new[]
    {
        ("Nhỏ (gửi Zalo/Messenger) 1280×1280", 1280, 1280),
        ("Vừa (Full HD) 1920×1920", 1920, 1920),
        ("Rất nhỏ (ảnh đại diện) 640×640", 640, 640),
    };

    public static bool IsSupported(string path) =>
        InputExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    public static void Validate(ImageResizeOptions o)
    {
        if (o.Percent != 0 && (o.Percent < 5 || o.Percent > 99)) throw new ArgumentException("Phần trăm phải từ 5 đến 99.");
        if (o.Percent == 0 && (o.MaxWidth < 16 || o.MaxHeight < 16 || o.MaxWidth > 20000 || o.MaxHeight > 20000))
            throw new ArgumentException("Khung ảnh phải từ 16 đến 20.000 điểm ảnh.");
        if (o.JpegQuality < 30 || o.JpegQuality > 100) throw new ArgumentException("Chất lượng JPG phải từ 30 đến 100.");
    }

    /// <summary>Cỡ mới, giữ tỉ lệ, không phóng to, tối thiểu 1×1.</summary>
    public static (int W, int H) TargetSize(int w, int h, ImageResizeOptions o)
    {
        if (w <= 0 || h <= 0) throw new ArgumentException("Ảnh không có kích thước.");
        double scale = o.Percent != 0 ? o.Percent / 100.0 : Math.Min(1.0, Math.Min((double)o.MaxWidth / w, (double)o.MaxHeight / h));
        return (Math.Max(1, (int)Math.Round(w * scale)), Math.Max(1, (int)Math.Round(h * scale)));
    }

    public static string Extension(ImageOutFormat f) => f == ImageOutFormat.Png ? ".png" : ".jpg";

    /// <summary>Tên file ra: "tên.jpg", nếu đã có (trên đĩa hoặc trong lượt này) thì "tên (1).jpg", "tên (2).jpg"...</summary>
    public static string OutputPath(string src, string outDir, ImageOutFormat f, Func<string, bool> exists, ISet<string> taken)
    {
        var name = Path.GetFileNameWithoutExtension(src);
        var ext = Extension(f);
        for (int i = 0; i < 10_000; i++)
        {
            var p = Path.Combine(outDir, i == 0 ? name + ext : $"{name} ({i}){ext}");
            if (!exists(p) && taken.Add(p)) return p;
        }
        throw new IOException("Không tìm được tên file trống trong thư mục đích.");
    }
}

/// <summary>
/// Thu nhỏ/đổi định dạng ảnh hàng loạt sang thư mục riêng. KHÔNG sửa hay xóa ảnh gốc, không ghi đè file đã có.
/// </summary>
public sealed class ImageResizeFix : IFix
{
    private readonly IReadOnlyList<string> _files;
    private readonly string _outDir;
    private readonly ImageResizeOptions _o;
    private readonly IImageCodec _codec;
    private readonly Func<string, bool> _exists;
    private readonly List<string> _written = new();

    public ImageResizeFix(IReadOnlyList<string> files, string outDir, ImageResizeOptions options, IImageCodec codec, Func<string, bool>? exists = null)
    {
        if (files.Count == 0) throw new ArgumentException("Chưa chọn ảnh nào.");
        if (files.Count > ImageResize.MaxFiles) throw new ArgumentException($"Tối đa {ImageResize.MaxFiles} ảnh một lần.");
        foreach (var f in files)
        {
            if (!Path.IsPathFullyQualified(f)) throw new ArgumentException("Đường dẫn ảnh không đầy đủ: " + f);
            if (!ImageResize.IsSupported(f)) throw new ArgumentException("Không phải file ảnh được hỗ trợ: " + Path.GetFileName(f));
        }
        if (!Path.IsPathFullyQualified(outDir)) throw new ArgumentException("Thư mục lưu không hợp lệ.");
        ImageResize.Validate(options);
        _files = files.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        _outDir = outDir;
        _o = options;
        _codec = codec;
        _exists = exists ?? File.Exists;
    }

    public IReadOnlyList<string> Written => _written;
    public string Title => $"Thu nhỏ {_files.Count} ảnh";
    public IReadOnlyList<string> Actions => new[]
    {
        _o.Percent != 0 ? $"Thu nhỏ còn {_o.Percent}% kích thước" : $"Thu nhỏ vừa khung {_o.MaxWidth}×{_o.MaxHeight} (giữ tỉ lệ, ảnh đã nhỏ hơn thì giữ cỡ cũ)",
        _o.Format == ImageOutFormat.Png ? "Lưu dạng PNG" : $"Lưu dạng JPG, chất lượng {_o.JpegQuality}",
        $"Lưu ảnh mới vào {_outDir}. Ảnh gốc giữ nguyên, không ghi đè file nào đã có",
        "Ảnh mới được xoay đúng chiều và bỏ thông tin máy ảnh/vị trí GPS"
    };
    public bool RequiresRestorePoint => false;
    public bool IsUndoable => true;

    public Task<FixResult> ExecuteAsync(IProgress<string> progress, CancellationToken ct) => Task.Run(() =>
    {
        try { Directory.CreateDirectory(_outDir); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return FixResult.Failed("Không tạo được thư mục lưu: " + ex.Message); }

        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var errors = new List<string>();
        long before = 0, after = 0;
        for (int i = 0; i < _files.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var src = _files[i];
            progress.Report($"Đang xử lý {i + 1}/{_files.Count}: {Path.GetFileName(src)}");
            try
            {
                var (w, h) = _codec.Probe(src);
                var (nw, nh) = ImageResize.TargetSize(w, h, _o);
                var dst = ImageResize.OutputPath(src, _outDir, _o.Format, _exists, taken);
                _codec.Write(src, dst, nw, nh, _o.Format, _o.JpegQuality);
                _written.Add(dst);
                before += new FileInfo(src).Length;
                after += new FileInfo(dst).Length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidOperationException or FormatException)
            {
                errors.Add($"{Path.GetFileName(src)}: {ex.Message}");
                Logger.Warn($"Thu nhỏ ảnh lỗi {src}: {ex.Message}");
            }
        }
        if (_written.Count == 0) return FixResult.Failed("Không xử lý được ảnh nào. " + string.Join("; ", errors.Take(3)));
        var msg = $"Đã lưu {_written.Count} ảnh vào {_outDir}" +
                  (before > 0 ? $" ({Folders.SizeText.Of(before)} → {Folders.SizeText.Of(after)})" : "") + ".";
        if (errors.Count > 0) msg += $" {errors.Count} ảnh lỗi (ví dụ {errors[0]}).";
        return FixResult.Succeeded(msg);
    }, ct);

    public Task<bool> VerifyAsync(CancellationToken ct) => Task.FromResult(_written.Count > 0 && _written.All(_exists));
}
