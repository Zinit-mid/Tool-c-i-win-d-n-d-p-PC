using PCTool.Core.Disk;
using PCTool.Core.Folders;
using PCTool.Core.Framework;
using PCTool.Core.Hardware;
using PCTool.Core.Perf;
using PCTool.Core.Uninstall;
using PCTool.Tests.Framework;

namespace PCTool.Tests.Perf;

public sealed class WorkPlanTests
{
    private const long Gb = MachineClassifier.GiB;
    private static MachineProfile Weak => new(4, 4 * Gb, Gb, DiskKind.Hdd, 19045);
    private static MachineProfile Strong => new(16, 32 * Gb, 16 * Gb, DiskKind.Ssd, 22631);
    private static MachineProfile MediumHdd => new(8, 16 * Gb, 8 * Gb, DiskKind.Unknown, 19045);

    [Theory]
    [InlineData("auto", true, false)]
    [InlineData(null, true, false)]
    [InlineData("on", true, true)]
    [InlineData("off", false, false)]
    public void IsLowEnd_FollowsSetting(string? setting, bool weakExpected, bool strongExpected)
    {
        Assert.Equal(weakExpected, WorkPlan.IsLowEnd(Weak, setting));
        Assert.Equal(strongExpected, WorkPlan.IsLowEnd(Strong, setting));
    }

    [Fact]
    public void WeakMachine_UsesOneWorker_LowPriority_FewRobocopyThreads()
    {
        var p = WorkPlan.For(Weak, "auto");
        Assert.True(p.LowEnd);
        Assert.Equal(1, p.IoWorkers);
        Assert.Equal(1, p.CpuWorkers);
        Assert.Equal(3, p.FfmpegThreads);
        Assert.Equal(2, p.RobocopyThreads);
        Assert.True(p.LowPriorityChildren);
    }

    [Fact]
    public void StrongMachine_UsesParallelism_NormalPriority()
    {
        var p = WorkPlan.For(Strong, "auto");
        Assert.False(p.LowEnd);
        Assert.Equal(8, p.IoWorkers);
        Assert.Equal(8, p.CpuWorkers);
        Assert.Equal(0, p.FfmpegThreads);
        Assert.Equal(8, p.RobocopyThreads);
        Assert.False(p.LowPriorityChildren);
    }

    [Fact]
    public void UnknownDisk_ReadsWithOneWorker()
    {
        var p = WorkPlan.For(MediumHdd, "auto");
        Assert.False(p.LowEnd);
        Assert.Equal(1, p.IoWorkers);
        Assert.Equal(4, p.CpuWorkers);
    }

    [Fact]
    public void Describe_MentionsState() =>
        Assert.Contains("BẬT", WorkPlan.For(Weak, "auto").Describe());

    [Fact]
    public void Settings_LowEndMode_DefaultsToAuto_AndRejectsGarbage()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pctool-set-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "settings.json");
            var s = new SettingsService(path);
            Assert.Equal("auto", s.LowEndMode);
            Assert.True(s.SetLowEndMode("on"));
            Assert.Equal("on", new SettingsService(path).LowEndMode);
            s.SetLowEndMode("tang-toc-het-co");
            Assert.Equal("auto", s.LowEndMode);
        }
        finally { Directory.Delete(dir, true); }
    }
}

public sealed class DuplicateTierTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pctool-dup-" + Guid.NewGuid().ToString("N"));
    public DuplicateTierTests() => Directory.CreateDirectory(_root);
    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    private string Big(string name, byte head, byte middle, byte tail, int size = 300_000)
    {
        var b = new byte[size];
        Array.Fill(b, middle);
        Array.Fill(b, head, 0, DuplicateScanner.QuickChunk);
        Array.Fill(b, tail, size - DuplicateScanner.QuickChunk, DuplicateScanner.QuickChunk);
        var p = Path.Combine(_root, name);
        File.WriteAllBytes(p, b);
        return p;
    }

    [Fact]
    public void SameHeadTail_DifferentMiddle_IsNotDuplicate()
    {
        Big("a.bin", 1, 2, 3);
        Big("b.bin", 1, 9, 3);
        Assert.Empty(DuplicateScanner.Scan(_root, CancellationToken.None));
    }

    [Fact]
    public void SameContent_IsDuplicate()
    {
        Big("a.bin", 1, 2, 3);
        Big("b.bin", 1, 2, 3);
        var g = Assert.Single(DuplicateScanner.Scan(_root, CancellationToken.None));
        Assert.Equal(2, g.Files.Count);
    }

    [Fact]
    public void DifferentHead_SkipsFullHash()
    {
        Big("a.bin", 1, 2, 3);
        Big("b.bin", 7, 2, 3);
        int full = 0;
        var groups = DuplicateScanner.Scan(_root, CancellationToken.None,
            hash: p => { Interlocked.Increment(ref full); return DuplicateScanner.Sha256(p); },
            quick: DuplicateScanner.QuickHash);
        Assert.Empty(groups);
        Assert.Equal(0, full);
    }

    [Fact]
    public void SmallFiles_SkipQuickTier()
    {
        File.WriteAllBytes(Path.Combine(_root, "x.bin"), new byte[5000]);
        File.WriteAllBytes(Path.Combine(_root, "y.bin"), new byte[5000]);
        int quick = 0;
        var groups = DuplicateScanner.Scan(_root, CancellationToken.None, DuplicateScanner.Sha256,
            p => { Interlocked.Increment(ref quick); return "q"; });
        Assert.Single(groups);
        Assert.Equal(0, quick);
    }

    [Fact]
    public void QuickHash_SmallAndLargeFiles_DoNotThrow()
    {
        var small = Path.Combine(_root, "s.bin");
        File.WriteAllBytes(small, new byte[100]);
        Assert.Equal(64, DuplicateScanner.QuickHash(small).Length);
        Assert.NotEqual(DuplicateScanner.QuickHash(Big("l1.bin", 1, 1, 1)), DuplicateScanner.QuickHash(Big("l2.bin", 1, 1, 2)));
    }
}

public sealed class DiskUsageParallelTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pctool-du-" + Guid.NewGuid().ToString("N"));
    public DiskUsageParallelTests() => Directory.CreateDirectory(_root);
    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [Fact]
    public void ParallelAndSequential_GiveSameResult_AndReportProgress()
    {
        for (int i = 0; i < 6; i++)
        {
            var d = Directory.CreateDirectory(Path.Combine(_root, "d" + i));
            File.WriteAllBytes(Path.Combine(d.FullName, "f.bin"), new byte[(i + 1) * 1000]);
        }
        var seq = DiskUsage.Scan(_root, CancellationToken.None, workers: 1);
        var msgs = new List<string>();
        var par = DiskUsage.Scan(_root, CancellationToken.None, workers: 4, progress: new SyncProgress(msgs));
        Assert.Equal(seq.Select(x => (x.Name, x.Bytes)), par.Select(x => (x.Name, x.Bytes)));
        Assert.Equal("d5", par[0].Name);
        Assert.Equal(6, msgs.Count);
    }

    private sealed class SyncProgress(List<string> sink) : IProgress<string>
    {
        public void Report(string value) { lock (sink) sink.Add(value); }
    }
}

public sealed class RegistryProgramTests
{
    private static Func<string, object?> Values(Dictionary<string, object?> d) => n => d.TryGetValue(n, out var v) ? v : null;

    [Fact]
    public void FromValues_MapsLikeScript()
    {
        var p = InstalledProgramsScanner.FromValues("HKLM", true, "{ABC}", Values(new()
        {
            ["DisplayName"] = "  Zalo ", ["DisplayVersion"] = "24.1", ["Publisher"] = "VNG",
            ["UninstallString"] = " \"C:\\Zalo\\unins.exe\" ", ["InstallLocation"] = "\"C:\\Zalo\"",
            ["EstimatedSize"] = 2048, ["SystemComponent"] = 1, ["WindowsInstaller"] = 0,
            ["DisplayIcon"] = "C:\\Zalo\\zalo.exe,0", ["InstallDate"] = "20261101"
        }))!;
        Assert.Equal("Zalo", p.Name);
        Assert.Equal("HKLM", p.Hive);
        Assert.True(p.Wow64);
        Assert.Equal("{ABC}", p.Key);
        Assert.Equal("C:\\Zalo", p.InstallLocation);
        Assert.Equal("\"C:\\Zalo\\unins.exe\"", p.UninstallString);
        Assert.Equal(2048, p.SizeKb);
        Assert.True(p.IsSystemComponent);
        Assert.False(p.IsMsi);
        Assert.Equal("20261101", p.InstallDate);
    }

    [Fact]
    public void FromValues_NoDisplayName_IsSkipped() =>
        Assert.Null(InstalledProgramsScanner.FromValues("HKCU", false, "k", Values(new() { ["Publisher"] = "x" })));

    [Fact]
    public void FromValues_NegativeDword_IsReadUnsigned()
    {
        var p = InstalledProgramsScanner.FromValues("HKLM", false, "k", Values(new() { ["DisplayName"] = "A", ["EstimatedSize"] = -1 }))!;
        Assert.Equal((long)uint.MaxValue, p.SizeKb);
    }

    [Fact]
    public void ReadRegistry_OnThisMachine_DoesNotThrow()
    {
        var list = InstalledProgramsScanner.ReadRegistry(CancellationToken.None);
        Assert.All(list, p => Assert.False(string.IsNullOrWhiteSpace(p.Name)));
    }
}

public sealed class ScanRunnerParallelTests
{
    [Fact]
    public async Task Parallel_GivesSameFindingsAndFailures()
    {
        var checks = new ICheck[]
        {
            new FakeCheck("a", () => new[] { Make.Finding("A", Severity.Info) }),
            new FakeCheck("hong", () => throw new InvalidOperationException("lỗi")),
            new FakeCheck("c", () => new[] { Make.Finding("C", Severity.Critical) }),
        };
        var seq = await ScanRunner.RunAsync(checks, null, CancellationToken.None);
        var par = await ScanRunner.RunAsync(checks, null, CancellationToken.None, maxParallel: 3);
        Assert.Equal(seq.Findings.Select(f => f.Title), par.Findings.Select(f => f.Title));
        Assert.Equal("hong", Assert.Single(par.Failures).CheckId);
    }

    [Fact]
    public async Task Parallel_Cancellation_Propagates()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var checks = new ICheck[] { new FakeCheck("a", () => Array.Empty<Finding>()), new FakeCheck("b", () => Array.Empty<Finding>()) };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ScanRunner.RunAsync(checks, null, cts.Token, 2));
    }
}

public sealed class HardwareReportCacheTests
{
    [Fact]
    public async Task Cache_ReusesFreshReport_AndRereadsWhenOld()
    {
        HardwareReportCache.Clear();
        var t0 = new DateTimeOffset(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);
        int reads = 0;
        Task<HardwareReport> Read(CancellationToken _) { reads++; return Task.FromResult(new HardwareReport()); }

        var a = await HardwareReportCache.GetAsync(Read, CancellationToken.None, t0);
        var b = await HardwareReportCache.GetAsync(Read, CancellationToken.None, t0.AddMinutes(5));
        Assert.Same(a, b);
        Assert.Equal(1, reads);

        await HardwareReportCache.GetAsync(Read, CancellationToken.None, t0.AddMinutes(30));
        Assert.Equal(2, reads);
        Assert.Null(HardwareReportCache.TryGet(t0.AddDays(-1)));   // giờ máy lùi: không dùng lại
        HardwareReportCache.Clear();
    }
}
