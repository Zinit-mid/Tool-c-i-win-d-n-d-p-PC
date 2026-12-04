using PCTool.Core.AppInstaller;

namespace PCTool.Core.Video;

/// <summary>Bộ mã hóa video dùng khi PHẢI mã hóa lại. Tăng tốc phần cứng (card NVIDIA/Intel/AMD) nhanh và nhẹ CPU hơn nhiều.</summary>
public sealed record VideoEncoder(string Name, string Title, IReadOnlyList<string> VideoArgs, bool Hardware)
{
    /// <summary>Mã hóa bằng CPU (libx264, nhanh vừa phải). <paramref name="threads"/> = 0 để FFmpeg tự chọn.</summary>
    public static VideoEncoder Software(int threads = 0)
    {
        var a = new List<string> { "-c:v", "libx264", "-crf", "20", "-preset", "veryfast" };
        if (threads > 0) { a.Add("-threads"); a.Add(threads.ToString(System.Globalization.CultureInfo.InvariantCulture)); }
        return new VideoEncoder("libx264", threads > 0 ? $"CPU ({threads} luồng)" : "CPU", a, false);
    }

    /// <summary>Thứ tự thử: NVIDIA, Intel, AMD. Chất lượng đặt gần tương đương CRF 20 của libx264.</summary>
    public static IReadOnlyList<VideoEncoder> HardwareCandidates { get; } = new[]
    {
        new VideoEncoder("h264_nvenc", "card NVIDIA (NVENC)", new[] { "-c:v", "h264_nvenc", "-preset", "p4", "-rc", "vbr", "-cq", "23", "-b:v", "0" }, true),
        new VideoEncoder("h264_qsv", "Intel Quick Sync", new[] { "-c:v", "h264_qsv", "-global_quality", "23" }, true),
        new VideoEncoder("h264_amf", "card AMD (AMF)", new[] { "-c:v", "h264_amf", "-quality", "balanced", "-rc", "cqp", "-qp_i", "22", "-qp_p", "24" }, true),
    };

    public static IReadOnlyList<string> AudioArgs { get; } = new[] { "-c:a", "aac", "-b:a", "160k" };
}

/// <summary>
/// Dò bộ mã hóa phần cứng dùng được THẬT trên máy: FFmpeg bản Gyan có sẵn cả 3 bộ, nhưng chỉ chạy được khi có đúng card.
/// Cách dò: mã hóa thử 0,2 giây hình đen ra "null" (không ghi file nào). Kết quả nhớ trong phiên.
/// </summary>
public static class VideoEncoderProbe
{
    private static readonly Dictionary<string, VideoEncoder?> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public static IReadOnlyList<string> ProbeArgs(VideoEncoder e)
    {
        var a = new List<string> { "-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "color=c=black:s=256x256:d=0.2" };
        a.AddRange(e.VideoArgs);
        a.AddRange(new[] { "-frames:v", "5", "-f", "null", "-" });
        return a;
    }

    /// <summary>Trả về bộ mã hóa phần cứng đầu tiên chạy được, hoặc null (dùng CPU).</summary>
    public static async Task<VideoEncoder?> FindHardwareAsync(IProcessRunner runner, string ffmpeg, CancellationToken ct)
    {
        await Gate.WaitAsync(ct);
        try
        {
            if (Cache.TryGetValue(ffmpeg, out var known)) return known;
            VideoEncoder? found = null;
            foreach (var e in VideoEncoder.HardwareCandidates)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var r = await runner.RunAsync(ffmpeg, ProbeArgs(e), 20, ct);
                    if (r.ExitCode == 0) { found = e; break; }
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { break; }
            }
            Cache[ffmpeg] = found;
            return found;
        }
        finally { Gate.Release(); }
    }

    public static void ClearCache()
    {
        Gate.Wait();
        try { Cache.Clear(); } finally { Gate.Release(); }
    }

    /// <summary>Chọn bộ mã hóa: phần cứng nếu có, không thì CPU với số luồng theo Chế độ máy yếu.</summary>
    public static async Task<VideoEncoder> PickAsync(IProcessRunner runner, string ffmpeg, int cpuThreads, CancellationToken ct) =>
        await FindHardwareAsync(runner, ffmpeg, ct) ?? VideoEncoder.Software(cpuThreads);
}
