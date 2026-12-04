using PCTool.Core.Framework;
using PCTool.Core.Optimize;

namespace PCTool.Tests.Framework;

public sealed class LoggerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pctool-log-" + Guid.NewGuid().ToString("N"));

    public LoggerTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public void Write_ThenReadToday_SeesLineWhileFileStaysOpen()
    {
        var marker = "kiem-tra-log-" + Guid.NewGuid().ToString("N");
        Logger.Info(marker);
        Logger.Warn(marker + "-2");

        var text = Logger.ReadToday();

        Assert.Contains("[INFO] " + marker, text);
        Assert.Contains("[WARN] " + marker + "-2", text);
        Assert.Contains(Logger.Tail(50), l => l.EndsWith(marker + "-2", StringComparison.Ordinal));
    }

    [Fact]
    public void LogFile_CanBeOpenedByOthersForReading()
    {
        Logger.Info("mở file từ chỗ khác");
        using var fs = new FileStream(Logger.LogFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        Assert.True(fs.Length > 0);
    }

    [Fact]
    public void Tail_ZeroLines_IsEmpty() => Assert.Empty(Logger.Tail(0));

    [Fact]
    public void CleanDryRun_ListsOnlyFirstFiles_ThenSummary()
    {
        for (int i = 0; i < CleanupScanner.DryRunLogLimit + 10; i++)
            File.WriteAllBytes(Path.Combine(_root, $"f{i:00}.tmp"), new byte[10]);
        var item = new CleanupItem { Name = "Thử log " + Guid.NewGuid().ToString("N"), Description = "", Paths = new[] { _root } };

        var lines = new List<string>();
        void On(string l) { lock (lines) lines.Add(l); }
        Logger.LineWritten += On;
        try { CleanupScanner.Clean(item, dryRun: true, CancellationToken.None); }
        finally { Logger.LineWritten -= On; }

        List<string> mine;
        lock (lines) mine = lines.ToList();
        Assert.Equal(CleanupScanner.DryRunLogLimit, mine.Count(l => l.Contains("Sẽ xóa: " + _root, StringComparison.OrdinalIgnoreCase)));
        Assert.Contains(mine, l => l.Contains("... và 10 file nữa", StringComparison.Ordinal));
        Assert.Equal(CleanupScanner.DryRunLogLimit + 10, Directory.GetFiles(_root).Length);   // chạy thử không xóa gì
    }
}
