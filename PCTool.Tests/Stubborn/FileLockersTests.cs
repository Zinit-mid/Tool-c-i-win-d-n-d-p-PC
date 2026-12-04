using PCTool.Core.Framework;
using PCTool.Core.Stubborn;
using PCTool.Tests.Folders;
using PCTool.Tests.Framework;

namespace PCTool.Tests.Stubborn;

public sealed class FileLockersTests
{
    [Fact]
    public void Finds_Own_Process_Holding_A_File()
    {
        using var t = new TempDir();
        var f = t.File("giu.txt");
        using (new FileStream(f, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var scan = FileLockers.Find(f);
            Assert.Equal(1, scan.FilesChecked);
            Assert.False(scan.Truncated);
            Assert.Contains(scan.Lockers, l => l.ProcessId == Environment.ProcessId);
        }
        Assert.DoesNotContain(FileLockers.Find(f).Lockers, l => l.ProcessId == Environment.ProcessId);
    }

    [Fact]
    public void Finds_Locker_Inside_Folder()
    {
        using var t = new TempDir();
        t.File(@"a\1.txt");
        var f = t.File(@"a\b\2.txt");
        using var _ = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.None);
        var scan = FileLockers.Find(t.Path);
        Assert.Equal(2, scan.FilesChecked);
        Assert.Contains(scan.Lockers, l => l.ProcessId == Environment.ProcessId);
    }

    [Fact]
    public void Rejects_Bad_Paths()
    {
        Assert.Throws<ArgumentException>(() => FileLockers.Find(""));
        Assert.Throws<ArgumentException>(() => FileLockers.Find("tuong-doi.txt"));
        Assert.Throws<ArgumentException>(() => FileLockers.Find(Path.Combine(AppContext.BaseDirectory, "khong-co-" + Guid.NewGuid())));
    }

    private static FileLocker L(int pid = 1234, LockerKind k = LockerKind.MainWindow) => new(pid, "Word", "", k, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));

    [Fact]
    public void Policy_Blocks_System_Service_Explorer_Self()
    {
        Assert.True(LockerPolicy.CanClose(L(), "WINWORD", 99, out _));
        Assert.True(LockerPolicy.CanClose(L(k: LockerKind.Unknown), "notepad", 99, out _));
        Assert.False(LockerPolicy.CanClose(L(4), "System", 99, out _));
        Assert.False(LockerPolicy.CanClose(L(99), "PCTool", 99, out var self));
        Assert.Contains("PCTool", self);
        Assert.False(LockerPolicy.CanClose(L(k: LockerKind.Critical), "x", 99, out _));
        Assert.False(LockerPolicy.CanClose(L(k: LockerKind.Service) with { ServiceName = "Spooler" }, "spoolsv", 99, out var svc));
        Assert.Contains("Spooler", svc);
        Assert.False(LockerPolicy.CanClose(L(k: LockerKind.Explorer), "explorer", 99, out _));
        foreach (var n in new[] { "csrss", "LSASS", "svchost", "explorer", "MsMpEng", "winlogon" })
            Assert.False(LockerPolicy.CanClose(L(), n, 99, out _), n);
    }

    private sealed class FakeOps : IProcessOps
    {
        public string? Name = "WINWORD";
        public bool CloseAccepted = true, ExitsAfterClose = true, ExitsAfterKill = true;
        public int CloseCalls, KillCalls;
        private bool _exited;
        public string? NameIfSame(int pid, DateTime start) => _exited ? null : Name;
        public bool RequestClose(int pid) { CloseCalls++; if (CloseAccepted && ExitsAfterClose) _exited = true; return CloseAccepted; }
        public void Kill(int pid) { KillCalls++; if (ExitsAfterKill) _exited = true; }
        public Task<bool> WaitExitAsync(int pid, TimeSpan timeout, CancellationToken ct) => Task.FromResult(_exited);
    }

    private static FixExecutor Exec() => new(new FakeRestorePoints());
    private static FixOptions Real() => new() { DryRun = false, SafeMode = false, CreateRestorePoint = false };

    [Fact]
    public async Task Close_Gracefully_Succeeds_Without_Kill()
    {
        var ops = new FakeOps();
        var res = await Exec().RunAsync(new CloseLockerFix(L(), false, ops), Real(), new Progress<string>(), default);
        Assert.Equal(FixOutcome.Succeeded, res.Outcome);
        Assert.Equal(1, ops.CloseCalls);
        Assert.Equal(0, ops.KillCalls);
    }

    [Fact]
    public async Task Close_That_Is_Ignored_Fails_And_Never_Kills()
    {
        var ops = new FakeOps { ExitsAfterClose = false };
        var res = await Exec().RunAsync(new CloseLockerFix(L(), false, ops), Real(), new Progress<string>(), default);
        Assert.NotEqual(FixOutcome.Succeeded, res.Outcome);
        Assert.Contains("Buộc tắt", res.Message);
        Assert.Equal(0, ops.KillCalls);

        var noWindow = new FakeOps { CloseAccepted = false };
        var r2 = await Exec().RunAsync(new CloseLockerFix(L(), false, noWindow), Real(), new Progress<string>(), default);
        Assert.Equal(FixOutcome.Failed, r2.Outcome);
        Assert.Equal(0, noWindow.KillCalls);
    }

    [Fact]
    public async Task Force_Kills_And_Warns_About_Data_Loss()
    {
        var ops = new FakeOps();
        var fix = new CloseLockerFix(L(), true, ops);
        Assert.Contains(fix.Actions, a => a.Contains("MẤT"));
        Assert.False(fix.IsUndoable);
        var res = await Exec().RunAsync(fix, Real(), new Progress<string>(), default);
        Assert.Equal(FixOutcome.Succeeded, res.Outcome);
        Assert.Equal(1, ops.KillCalls);
        Assert.Equal(0, ops.CloseCalls);
    }

    [Fact]
    public async Task DryRun_And_SafeMode_Touch_Nothing()
    {
        var ops = new FakeOps();
        var dry = await Exec().RunAsync(new CloseLockerFix(L(), true, ops), new FixOptions { DryRun = true, SafeMode = false, CreateRestorePoint = false }, new Progress<string>(), default);
        Assert.Equal(FixOutcome.Simulated, dry.Outcome);
        var safe = await Exec().RunAsync(new CloseLockerFix(L(), true, ops), new FixOptions { DryRun = false, SafeMode = true, CreateRestorePoint = false }, new Progress<string>(), default);
        Assert.Equal(FixOutcome.Blocked, safe.Outcome);
        Assert.Equal(0, ops.KillCalls + ops.CloseCalls);
    }

    [Fact]
    public void Constructor_Rejects_Gone_Reused_Or_Protected_Process()
    {
        Assert.Throws<ArgumentException>(() => new CloseLockerFix(L(), true, new FakeOps { Name = null }));
        Assert.Throws<ArgumentException>(() => new CloseLockerFix(L(), true, new FakeOps { Name = "csrss" }));
        Assert.Throws<ArgumentException>(() => new CloseLockerFix(L(k: LockerKind.Service), true, new FakeOps()));
        Assert.Throws<ArgumentException>(() => new CloseLockerFix(L(Environment.ProcessId), true, new FakeOps()));
    }

    [Fact]
    public void Real_Ops_Detect_Reused_Pid_By_Start_Time()
    {
        var ops = new SystemProcessOps();
        using var me = System.Diagnostics.Process.GetCurrentProcess();
        Assert.NotNull(ops.NameIfSame(me.Id, me.StartTime.ToUniversalTime()));
        Assert.Null(ops.NameIfSame(me.Id, me.StartTime.ToUniversalTime().AddHours(-5)));
    }
}
