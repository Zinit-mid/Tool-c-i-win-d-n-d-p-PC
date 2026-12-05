using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using PCTool.Core.AppInstaller;
using PCTool.Core.Framework;

namespace PCTool.Core.Video;

/// <summary>
/// Phần logic của trình xem video trong mục Cắt ghép (giao diện dùng MediaElement có sẵn của Windows, không thêm thư viện).
/// Định dạng Windows không tự phát được thì tạo "bản xem trước" nhẹ bằng FFmpeg vào thư mục tạm (không đụng file gốc).
/// </summary>
public static class VideoPreview
{
    /// <summary>Bước nhảy một khung hình (giả định ~25 khung/giây khi chưa biết).</summary>
    public const double FrameStep = 0.04;

    /// <summary>Giờ:phút:giây.mili (bỏ phần mili nếu tròn giây), khớp với cách VideoInfo.TryParseTime đọc lại.</summary>
    public static string FormatClock(double seconds)
    {
        if (double.IsNaN(seconds) || seconds < 0) seconds = 0;
        long ms = (long)Math.Round(seconds * 1000, MidpointRounding.AwayFromZero);
        long h = ms / 3_600_000, m = ms / 60_000 % 60, s = ms / 1000 % 60, f = ms % 1000;
        var text = string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00}", h, m, s);
        return f == 0 ? text : text + "." + f.ToString("000", CultureInfo.InvariantCulture);
    }

    /// <summary>Vị trí mới sau khi tua <paramref name="delta"/> giây, luôn nằm trong [0, duration].</summary>
    public static double Seek(double position, double delta, double duration)
    {
        var p = position + delta;
        if (duration > 0 && p > duration) p = duration;
        return p < 0 ? 0 : p;
    }

    /// <summary>
    /// Đặt điểm đầu/cuối từ vị trí đang xem. Nếu điểm mới làm đoạn bị ngược (đầu sau cuối) thì đẩy điểm còn lại
    /// ra cuối video (khi đặt đầu) hoặc về 0 (khi đặt cuối), để đoạn luôn hợp lệ.
    /// </summary>
    public static (double Start, double End) Mark(bool isStart, double position, double start, double end, double duration)
    {
        position = Seek(position, 0, duration);
        if (isStart)
        {
            start = position;
            if (end <= start) end = duration > start ? duration : start;
        }
        else
        {
            end = position;
            if (start >= end) start = 0;
        }
        return (start, end);
    }

    /// <summary>Thư mục tạm chứa bản xem trước: %TEMP%\PCTool\preview.</summary>
    public static string PreviewDir(string? tempRoot = null) =>
        Path.Combine(tempRoot ?? Path.GetTempPath(), "PCTool", "preview");

    /// <summary>Tên file bản xem trước theo đường dẫn + kích thước + ngày sửa của file gốc, để file đổi thì tạo lại.</summary>
    public static string PreviewPath(string input, long length, DateTime lastWriteUtc, string? tempRoot = null)
    {
        var key = Path.GetFullPath(input).ToUpperInvariant() + "|" + length.ToString(CultureInfo.InvariantCulture) + "|" +
                  lastWriteUtc.Ticks.ToString(CultureInfo.InvariantCulture);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..16].ToLowerInvariant();
        return Path.Combine(PreviewDir(tempRoot), "xem-truoc-" + hash + ".mp4");
    }

    /// <summary>
    /// Bản xem trước: H.264 nhẹ, rộng tối đa 854, tiếng AAC, chỉ để xem trong PCTool. Giữ đúng mốc thời gian
    /// để điểm cắt chọn trên bản xem trước dùng được cho file gốc.
    /// </summary>
    public static IReadOnlyList<string> BuildPreviewArgs(string input, string output, int threads = 0)
    {
        var a = new List<string>
        {
            "-hide_banner", "-y", "-i", Path.GetFullPath(input),
            "-map", "0:v:0", "-map", "0:a:0?",
            "-vf", "scale='min(854,iw)':-2",
            "-c:v", "libx264", "-preset", "ultrafast", "-crf", "28", "-pix_fmt", "yuv420p",
            "-c:a", "aac", "-b:a", "128k", "-ac", "2",
            "-movflags", "+faststart",
        };
        if (threads > 0) { a.Add("-threads"); a.Add(threads.ToString(CultureInfo.InvariantCulture)); }
        a.Add(output);
        return a;
    }

    /// <summary>Xóa các bản xem trước cũ (trừ <paramref name="keep"/>). Lỗi xóa thì bỏ qua: chỉ là file tạm.</summary>
    public static void CleanOld(string dir, string? keep = null)
    {
        if (!Directory.Exists(dir)) return;
        foreach (var f in Directory.EnumerateFiles(dir, "xem-truoc-*.mp4"))
        {
            if (keep != null && string.Equals(Path.GetFullPath(f), Path.GetFullPath(keep), StringComparison.OrdinalIgnoreCase)) continue;
            try { File.Delete(f); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// Tạo bản xem trước (hoặc dùng lại nếu đã có). Chỉ ghi vào thư mục tạm, không sửa file gốc nên không cần qua FixExecutor.
    /// Trả đường dẫn bản xem trước; lỗi thì ném InvalidOperationException với lời nhắn tiếng Việt.
    /// </summary>
    public static async Task<string> CreateAsync(IProcessRunner runner, string ffmpeg, string input, double durationSeconds,
        int threads, IProgress<string> progress, CancellationToken ct, string? tempRoot = null)
    {
        if (VideoInfo.CheckVideo(input) is { } err) throw new InvalidOperationException(err);
        var fi = new FileInfo(input);
        var output = PreviewPath(input, fi.Length, fi.LastWriteTimeUtc, tempRoot);
        if (File.Exists(output) && new FileInfo(output).Length > 0) return output;

        var dir = Path.GetDirectoryName(output)!;
        Directory.CreateDirectory(dir);
        CleanOld(dir);
        progress.Report("Đang tạo bản xem trước...");
        var r = await FfmpegProgress.RunAsync(runner, ffmpeg, BuildPreviewArgs(input, output, threads), durationSeconds,
            "Đang tạo bản xem trước...", progress, ct);
        if (r.ExitCode != 0 || !File.Exists(output) || new FileInfo(output).Length == 0)
        {
            FfmpegTail.DeletePartial(output);
            Logger.Warn("Tạo bản xem trước lỗi: " + FfmpegTail.Of(r));
            throw new InvalidOperationException("Không tạo được bản xem trước: " + FfmpegTail.Of(r));
        }
        return output;
    }
}
