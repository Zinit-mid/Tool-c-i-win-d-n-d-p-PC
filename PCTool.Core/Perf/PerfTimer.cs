using System.Diagnostics;
using System.Globalization;
using PCTool.Core.Framework;

namespace PCTool.Core.Perf;

/// <summary>Một lần đo: tên tác vụ, thời gian chạy, RAM của app lúc xong và RAM đỉnh từ lúc mở app.</summary>
public sealed record PerfSample(string Task, TimeSpan Elapsed, long WorkingSetBytes, long PeakWorkingSetBytes, bool NewPeak, bool Failed, string Note);

/// <summary>
/// Đo thời gian một tác vụ và ghi một dòng "[ĐO] ..." vào nhật ký hiện có. Chỉ ghi trên máy, KHÔNG gửi đi đâu.
/// Dùng: <c>using var perf = PerfTimer.Start("Quét file trùng");</c>. RAM là của chính PCTool (không tính FFmpeg/Tesseract chạy riêng).
/// </summary>
public sealed class PerfTimer : IDisposable
{
    public const string Tag = "[ĐO]";

    private static readonly Stopwatch Clock = Stopwatch.StartNew();

    private readonly string _task;
    private readonly Func<TimeSpan> _now;
    private readonly Func<(long WorkingSet, long Peak)> _memory;
    private readonly Action<string> _log;
    private readonly TimeSpan _start;
    private readonly long _peakAtStart;
    private PerfSample? _result;
    private string _note = "";
    private bool _failed;

    public PerfTimer(string task, Func<TimeSpan>? now = null, Func<(long WorkingSet, long Peak)>? memory = null, Action<string>? log = null)
    {
        _task = string.IsNullOrWhiteSpace(task) ? "(không tên)" : task.Trim();
        _now = now ?? (() => Clock.Elapsed);
        _memory = memory ?? ReadMemory;
        _log = log ?? Logger.Info;
        _start = _now();
        _peakAtStart = SafeMemory().Peak;
    }

    public static PerfTimer Start(string task) => new(task);

    /// <summary>Ghi một mốc đã đo sẵn (ví dụ thời gian mở app tính từ lúc tiến trình khởi động).</summary>
    public static PerfSample Record(string task, TimeSpan elapsed, Func<(long WorkingSet, long Peak)>? memory = null, Action<string>? log = null)
    {
        var (ws, peak) = Try(memory ?? ReadMemory);
        var s = new PerfSample(task, elapsed < TimeSpan.Zero ? TimeSpan.Zero : elapsed, ws, peak, false, false, "");
        (log ?? Logger.Info)(Format(s));
        return s;
    }

    /// <summary>Thêm ghi chú ngắn vào dòng đo (ví dụ số file đã quét).</summary>
    public void Note(string note) => _note = note?.Trim() ?? "";

    /// <summary>Đánh dấu tác vụ lỗi/bị dừng để dòng đo không bị hiểu là chạy trọn vẹn.</summary>
    public void Fail() => _failed = true;

    public PerfSample Stop()
    {
        if (_result != null) return _result;
        var elapsed = _now() - _start;
        var (ws, peak) = SafeMemory();
        _result = new PerfSample(_task, elapsed < TimeSpan.Zero ? TimeSpan.Zero : elapsed, ws, peak, peak > _peakAtStart && _peakAtStart > 0, _failed, _note);
        try { _log(Format(_result)); } catch { /* không để việc đo làm hỏng tác vụ */ }
        return _result;
    }

    public void Dispose() => Stop();

    public static string Format(PerfSample s)
    {
        var line = $"{Tag} {s.Task}: {FormatElapsed(s.Elapsed)}";
        if (s.WorkingSetBytes > 0 || s.PeakWorkingSetBytes > 0)
            line += $", RAM app {Mb(s.WorkingSetBytes)} MB (đỉnh {Mb(s.PeakWorkingSetBytes)} MB{(s.NewPeak ? ", đỉnh mới" : "")})";
        if (s.Note.Length > 0) line += $", {s.Note}";
        if (s.Failed) line += " [LỖI/DỪNG]";
        return line;
    }

    /// <summary>Dưới 1 giây ghi mili giây; từ 1 giây ghi giây có 1 chữ số thập phân, dấu phẩy kiểu Việt.</summary>
    public static string FormatElapsed(TimeSpan t) =>
        t.TotalMilliseconds < 1000
            ? $"{(long)t.TotalMilliseconds} ms"
            : (t.TotalMilliseconds / 1000.0).ToString("0.0", CultureInfo.InvariantCulture).Replace('.', ',') + " giây";

    private static long Mb(long bytes) => bytes <= 0 ? 0 : (bytes + 524_288) / 1_048_576;

    private (long WorkingSet, long Peak) SafeMemory() => Try(_memory);

    private static (long, long) Try(Func<(long, long)> f)
    {
        try { return f(); } catch { return (0, 0); }
    }

    private static (long WorkingSet, long Peak) ReadMemory()
    {
        using var p = Process.GetCurrentProcess();
        return (p.WorkingSet64, p.PeakWorkingSet64);
    }
}
