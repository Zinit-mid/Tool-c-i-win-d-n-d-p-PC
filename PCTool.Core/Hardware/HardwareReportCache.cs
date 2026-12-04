namespace PCTool.Core.Hardware;

/// <summary>
/// Nhớ lần đọc thông số phần cứng gần nhất trong phiên, để "Báo cáo máy" không phải chạy lại PowerShell đọc WMI
/// nếu vừa xem trang Thông số phần cứng. Phần cứng không đổi trong vài phút nên dùng lại an toàn.
/// </summary>
public static class HardwareReportCache
{
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(10);

    private static readonly object Gate = new();
    private static (HardwareReport Report, DateTimeOffset At)? _last;

    public static void Store(HardwareReport report, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(report);
        lock (Gate) _last = (report, now);
    }

    public static HardwareReport? TryGet(DateTimeOffset now, TimeSpan? maxAge = null)
    {
        lock (Gate)
        {
            if (_last is not { } l) return null;
            var age = now - l.At;
            return age >= TimeSpan.Zero && age <= (maxAge ?? MaxAge) ? l.Report : null;
        }
    }

    public static void Clear()
    {
        lock (Gate) _last = null;
    }

    /// <summary>Dùng bản đã nhớ nếu còn mới, không thì đọc lại và nhớ.</summary>
    public static async Task<HardwareReport> GetAsync(Func<CancellationToken, Task<HardwareReport>> read, CancellationToken ct, DateTimeOffset? now = null)
    {
        var t = now ?? DateTimeOffset.Now;
        if (TryGet(t) is { } cached) return cached;
        var r = await read(ct);
        Store(r, now ?? DateTimeOffset.Now);
        return r;
    }
}
