using System.Globalization;
using System.Text.Json;
using PCTool.Core.AppInstaller;

namespace PCTool.Core.Video;

/// <summary>Thông tin một file video đọc bằng ffprobe (đi kèm FFmpeg). Chỉ ĐỌC.</summary>
public sealed record VideoStreamInfo(double DurationSeconds, string Video, string Audio)
{
    /// <summary>Chữ ký để so: hai file ghép nhanh (-c copy) được khi chữ ký giống hệt.</summary>
    public string Signature => Video + " | " + Audio;
}

public static class VideoProbe
{
    /// <summary>ffprobe.exe nằm cùng thư mục với ffmpeg.exe (bản Gyan cài bằng winget có sẵn).</summary>
    public static string? FindFfprobe(string ffmpeg, Func<string, bool>? exists = null)
    {
        var dir = Path.GetDirectoryName(ffmpeg);
        if (string.IsNullOrEmpty(dir)) return null;
        var p = Path.Combine(dir, "ffprobe.exe");
        return (exists ?? File.Exists)(p) ? p : null;
    }

    public static IReadOnlyList<string> Args(string file) => new[]
    {
        "-v", "error", "-show_entries",
        "format=duration:stream=codec_type,codec_name,width,height,pix_fmt,r_frame_rate,sample_rate,channels",
        "-of", "json", Path.GetFullPath(file)
    };

    public static async Task<VideoStreamInfo?> ReadAsync(IProcessRunner runner, string ffprobe, string file, CancellationToken ct)
    {
        var r = await runner.RunAsync(ffprobe, Args(file), 60, ct);
        return r.ExitCode == 0 ? Parse(r.Output) : null;
    }

    /// <summary>Đọc JSON của ffprobe. Lấy luồng hình và luồng tiếng đầu tiên.</summary>
    public static VideoStreamInfo? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            double dur = 0;
            if (root.TryGetProperty("format", out var fmt) && fmt.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.String)
                double.TryParse(d.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out dur);
            string video = "không có hình", audio = "không có tiếng";
            bool gotV = false, gotA = false;
            if (root.TryGetProperty("streams", out var streams) && streams.ValueKind == JsonValueKind.Array)
                foreach (var s in streams.EnumerateArray())
                {
                    var type = S(s, "codec_type");
                    if (type == "video" && !gotV)
                    {
                        gotV = true;
                        video = $"{S(s, "codec_name")} {N(s, "width")}x{N(s, "height")} {S(s, "pix_fmt")} {S(s, "r_frame_rate")}";
                    }
                    else if (type == "audio" && !gotA)
                    {
                        gotA = true;
                        audio = $"{S(s, "codec_name")} {S(s, "sample_rate")}Hz {N(s, "channels")}kênh";
                    }
                }
            return new VideoStreamInfo(dur, video, audio);
        }
        catch (JsonException) { return null; }
    }

    /// <summary>
    /// Kiểm tra các file có ghép nhanh (không mã hóa lại) được không. Trả về null nếu được; nếu không thì trả câu giải thích
    /// file nào khác file đầu. File không đọc được thông tin (null) thì coi như chưa chắc chắn và báo.
    /// </summary>
    public static string? CopyMergeProblem(IReadOnlyList<(string File, VideoStreamInfo? Info)> items)
    {
        if (items.Count < 2) return null;
        var first = items[0];
        if (first.Info == null) return $"Không đọc được thông tin file \"{Path.GetFileName(first.File)}\".";
        foreach (var it in items.Skip(1))
        {
            if (it.Info == null) return $"Không đọc được thông tin file \"{Path.GetFileName(it.File)}\".";
            if (it.Info.Signature != first.Info.Signature)
                return $"\"{Path.GetFileName(it.File)}\" ({it.Info.Signature}) khác \"{Path.GetFileName(first.File)}\" ({first.Info.Signature}).";
        }
        return null;
    }

    private static string S(JsonElement e, string n) =>
        e.TryGetProperty(n, out var v) ? v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.ToString() : "";

    private static string N(JsonElement e, string n) => e.TryGetProperty(n, out var v) ? v.ToString() : "?";
}

/// <summary>Đọc dòng tiến độ của "ffmpeg -progress pipe:1" và đổi ra phần trăm.</summary>
public static class FfmpegProgress
{
    public static IReadOnlyList<string> Args { get; } = new[] { "-progress", "pipe:1", "-nostats" };

    /// <summary>Trả phần trăm (0–100) nếu dòng có thông tin thời gian; null nếu không. "progress=end" là 100.</summary>
    public static int? Percent(string? line, double totalSeconds)
    {
        if (string.IsNullOrEmpty(line) || totalSeconds <= 0) return null;
        if (line.Trim() == "progress=end") return 100;
        foreach (var key in new[] { "out_time_us=", "out_time_ms=" })   // cả hai đều là micro giây
            if (line.StartsWith(key, StringComparison.Ordinal) &&
                long.TryParse(line.AsSpan(key.Length).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var us))
                return (int)Math.Clamp(us / 1_000_000.0 / totalSeconds * 100, 0, 99);
        return null;
    }

    /// <summary>Chèn tham số tiến độ ngay sau "-hide_banner" (tham số chung phải đứng trước file kết quả).</summary>
    public static IReadOnlyList<string> WithProgress(IReadOnlyList<string> args)
    {
        var list = args.ToList();
        int at = list.Count > 0 && list[0] == "-hide_banner" ? 1 : 0;
        list.InsertRange(at, Args);
        return list;
    }

    /// <summary>Chạy FFmpeg; nếu runner hỗ trợ đọc từng dòng và biết tổng thời lượng thì báo "{label} 37%".</summary>
    public static Task<ProcessResult> RunAsync(IProcessRunner runner, string ffmpeg, IReadOnlyList<string> args, double totalSeconds,
        string label, IProgress<string> progress, CancellationToken ct)
    {
        if (runner is not ILineProcessRunner lr || totalSeconds <= 0) return runner.RunAsync(ffmpeg, args, 7200, ct);
        int last = -1;
        return lr.RunAsync(ffmpeg, WithProgress(args), 7200, line =>
        {
            if (Percent(line, totalSeconds) is { } p && p != last) { last = p; progress.Report($"{label} {p}%"); }
        }, ct);
    }
}
