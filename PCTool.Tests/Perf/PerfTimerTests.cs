using PCTool.Core.Perf;

namespace PCTool.Tests.Perf;

public sealed class PerfTimerTests
{
    private const long Mb = 1_048_576L;

    [Fact]
    public void Stop_LogsOneLineWithTaskTimeAndRam()
    {
        var t = TimeSpan.Zero;
        var lines = new List<string>();
        var perf = new PerfTimer("Quét file trùng", () => t, () => (200 * Mb, 300 * Mb), lines.Add);
        t = TimeSpan.FromMilliseconds(2340);

        var s = perf.Stop();

        Assert.Equal(TimeSpan.FromMilliseconds(2340), s.Elapsed);
        var line = Assert.Single(lines);
        Assert.Equal("[ĐO] Quét file trùng: 2,3 giây, RAM app 200 MB (đỉnh 300 MB)", line);
    }

    [Fact]
    public void Dispose_AfterStop_DoesNotLogTwice()
    {
        var lines = new List<string>();
        var perf = new PerfTimer("A", () => TimeSpan.Zero, () => (0, 0), lines.Add);
        perf.Stop();
        perf.Dispose();
        Assert.Single(lines);
    }

    [Fact]
    public void Using_LogsOnDispose_WithNoteAndFailure()
    {
        var lines = new List<string>();
        using (var perf = new PerfTimer("OCR", () => TimeSpan.FromMilliseconds(5), () => (0, 0), lines.Add))
        {
            perf.Note("12 trang");
            perf.Fail();
        }
        Assert.Equal("[ĐO] OCR: 0 ms, 12 trang [LỖI/DỪNG]", Assert.Single(lines));
    }

    [Fact]
    public void NewPeak_IsMarked_WhenPeakGrewDuringTask()
    {
        long peak = 100 * Mb;
        var lines = new List<string>();
        var perf = new PerfTimer("Ghép video", () => TimeSpan.Zero, () => (50 * Mb, peak), lines.Add);
        peak = 400 * Mb;
        var s = perf.Stop();
        Assert.True(s.NewPeak);
        Assert.Contains("đỉnh 400 MB, đỉnh mới", lines[0]);
    }

    [Fact]
    public void MemoryReaderThatThrows_DoesNotBreakTask()
    {
        var lines = new List<string>();
        var perf = new PerfTimer("X", () => TimeSpan.Zero, () => throw new InvalidOperationException(), lines.Add);
        var s = perf.Stop();
        Assert.Equal(0, s.PeakWorkingSetBytes);
        Assert.Equal("[ĐO] X: 0 ms", lines[0]);
    }

    [Fact]
    public void LoggerThatThrows_DoesNotBreakTask()
    {
        var perf = new PerfTimer("X", () => TimeSpan.Zero, () => (0, 0), _ => throw new IOException());
        var s = perf.Stop();
        Assert.Equal("X", s.Task);
    }

    [Theory]
    [InlineData(0, "0 ms")]
    [InlineData(999, "999 ms")]
    [InlineData(1000, "1,0 giây")]
    [InlineData(61_240, "61,2 giây")]
    public void FormatElapsed_UsesMsOrSeconds(int ms, string expected) =>
        Assert.Equal(expected, PerfTimer.FormatElapsed(TimeSpan.FromMilliseconds(ms)));

    [Fact]
    public void Record_LogsGivenElapsed_AndClampsNegative()
    {
        var lines = new List<string>();
        PerfTimer.Record("Mở app", TimeSpan.FromSeconds(-1), () => (0, 0), lines.Add);
        Assert.Equal("[ĐO] Mở app: 0 ms", lines[0]);
    }

    [Fact]
    public void EmptyTaskName_GetsPlaceholder()
    {
        var lines = new List<string>();
        new PerfTimer("  ", () => TimeSpan.Zero, () => (0, 0), lines.Add).Stop();
        Assert.StartsWith("[ĐO] (không tên):", lines[0]);
    }
}
