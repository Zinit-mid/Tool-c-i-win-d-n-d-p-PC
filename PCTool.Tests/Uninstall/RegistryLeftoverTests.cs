using PCTool.Core.AppInstaller;
using PCTool.Core.Framework;
using PCTool.Core.Uninstall;
using PCTool.Tests.Framework;

namespace PCTool.Tests.Uninstall;

public sealed class RegistryLeftoverTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pctool-regleft-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private sealed class FakeReg : IRegistryProbe
    {
        public readonly Dictionary<string, List<string>> Keys = new(StringComparer.OrdinalIgnoreCase);
        public FakeReg(params string[] paths)
        {
            foreach (var p in paths) Add(p);
        }
        public void Add(string p)
        {
            Keys.TryAdd(p, new List<string>());
            int i = p.LastIndexOf('\\');
            if (i > 0) { var parent = p[..i]; Keys.TryAdd(parent, new List<string>()); if (!Keys[parent].Contains(p[(i + 1)..])) Keys[parent].Add(p[(i + 1)..]); }
        }
        public bool KeyExists(string path) => Keys.ContainsKey(path);
        public IReadOnlyList<string> SubKeys(string path) => Keys.TryGetValue(path, out var l) ? l : new List<string>();
    }

    private sealed class FakeProc : IProcessRunner
    {
        private readonly FakeReg _reg;
        public bool FailExport;
        public List<IReadOnlyList<string>> Calls { get; } = new();
        public FakeProc(FakeReg reg) => _reg = reg;
        public Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> args, int timeoutSeconds, CancellationToken ct)
        {
            Calls.Add(args);
            if (args[0] == "export")
            {
                if (FailExport) return Task.FromResult(new ProcessResult(1, "", "lỗi"));
                File.WriteAllText(args[2], "Windows Registry Editor Version 5.00");
            }
            else if (args[0] == "delete")
                foreach (var k in _reg.Keys.Keys.Where(k => k.Equals(args[1], StringComparison.OrdinalIgnoreCase) || k.StartsWith(args[1] + "\\", StringComparison.OrdinalIgnoreCase)).ToList())
                    _reg.Keys.Remove(k);
            return Task.FromResult(new ProcessResult(0, "", ""));
        }
    }

    private static InstalledProgram P(string name, string publisher = "", string key = "k1", string hive = "HKLM", bool wow = false,
        string uninstall = "", string location = "", bool msi = false) =>
        new(hive, wow, key, name, "1.0", publisher, uninstall, "", location, 0, false, "", msi);

    [Theory]
    [InlineData(@"HKCU\Software\Foxit", true)]
    [InlineData(@"HKCU\Software\Foxit Software\Foxit Reader", true)]
    [InlineData(@"HKLM\SOFTWARE\WOW6432Node\Zalo", true)]
    [InlineData(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{ABC}", true)]
    [InlineData(@"HKLM\SOFTWARE\Microsoft", false)]
    [InlineData(@"HKLM\SOFTWARE\Microsoft\Office", false)]
    [InlineData(@"HKCU\Software\Classes\exefile", false)]
    [InlineData(@"HKLM\SOFTWARE\Policies\X", false)]
    [InlineData(@"HKLM\SOFTWARE\WOW6432Node", false)]
    [InlineData(@"HKLM\SOFTWARE", false)]
    [InlineData(@"HKLM\SYSTEM\CurrentControlSet\Services\x", false)]
    [InlineData(@"HKCU\Software\A\B\C", false)]
    [InlineData(@"HKCU\Software\..", false)]
    [InlineData(@"HKCU\Software\A\\B", false)]
    [InlineData(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\a\b", false)]
    [InlineData(@"HKCR\Foo", false)]
    public void Guard(string path, bool ok) => Assert.Equal(ok, RegistryLeftoverGuard.Check(path, out _));

    [Theory]
    [InlineData("Foxit Reader 12.1.2", "Foxit Reader")]
    [InlineData("7-Zip 23.01 (x64)", "7-Zip")]
    [InlineData("UltraViewer version 6.6", "UltraViewer version")]
    public void CleanName(string raw, string clean) => Assert.Equal(clean, RegistryLeftoverScanner.CleanName(raw));

    [Fact]
    public void CleanPublisher_Strips_Company_Suffix() =>
        Assert.Equal("Foxit", RegistryLeftoverScanner.CleanPublisher("Foxit Software Inc."));

    [Fact]
    public void Scan_Finds_Name_And_Publisher_Keys_But_Skips_Shared()
    {
        var reg = new FakeReg(@"HKCU\Software\Foxit Reader", @"HKLM\SOFTWARE\WOW6432Node\Foxit Software\Foxit Reader",
            @"HKCU\Software\Foxit Software\Foxit Reader", @"HKCU\Software\Google\Chrome", @"HKCU\Software\Microsoft\Foxit Reader",
            @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\k1");
        var gone = P("Foxit Reader 12.1", "Foxit Software");
        var found = RegistryLeftoverScanner.Scan(gone, new[] { P("Google Chrome", "Google LLC", key: "chrome") }, reg);
        var paths = found.Select(f => f.Path).ToList();
        Assert.Contains(@"HKCU\Software\Foxit Reader", paths);
        Assert.Contains(@"HKLM\SOFTWARE\WOW6432Node\Foxit Software\Foxit Reader", paths);
        Assert.Contains(@"HKCU\Software\Foxit Software", paths); // khóa hãng chỉ còn app này → trung bình
        Assert.Equal(LeftoverConfidence.Medium, found.Single(f => f.Path == @"HKCU\Software\Foxit Software").Confidence);
        Assert.Contains(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\k1", paths);
        Assert.DoesNotContain(paths, p => p.Contains("Google") || p.Contains(@"\Microsoft\Foxit"));
    }

    [Fact]
    public void Scan_Skips_Publisher_With_Other_Installed_Apps_And_Reinstalled_Name()
    {
        var reg = new FakeReg(@"HKCU\Software\Adobe\Acrobat Reader", @"HKCU\Software\Adobe\Photoshop", @"HKCU\Software\Zalo");
        var found = RegistryLeftoverScanner.Scan(P("Acrobat Reader", "Adobe"), new[] { P("Photoshop 2024", "Adobe Inc.", key: "ps") }, reg);
        Assert.Equal(new[] { @"HKCU\Software\Adobe\Acrobat Reader" }, found.Select(f => f.Path));

        // Cài lại cùng tên (khóa khác): không coi là tàn dư.
        var again = RegistryLeftoverScanner.Scan(P("Zalo", "VNG"), new[] { P("Zalo", "VNG", key: "zalo-new") }, reg);
        Assert.Empty(again);
        Assert.Throws<InvalidOperationException>(() => RegistryLeftoverScanner.Scan(P("Zalo"), new[] { P("Zalo") }, reg));
    }

    [Fact]
    public void FindOrphans_Only_When_Uninstaller_And_Folder_Are_Gone()
    {
        var progs = new[]
        {
            P("Mất trình gỡ", key: "a", uninstall: @"""C:\Program Files\A\unins000.exe"""),
            P("Còn thư mục", key: "b", uninstall: @"C:\Program Files\B\uninst.exe /S", location: @"C:\Program Files\B"),
            P("Còn trình gỡ", key: "c", uninstall: @"C:\Program Files\C\u.exe"),
            P("MSI", key: "{D}", uninstall: "MsiExec.exe /X{D}", msi: true),
            P("Của MS", "Microsoft Corporation", key: "e", uninstall: @"C:\X\u.exe"),
            P("HKCU 32", key: "f", hive: "HKLM", wow: true, uninstall: @"C:\F\u.exe"),
        };
        var files = new HashSet<string> { @"C:\Program Files\C\u.exe" };
        var dirs = new HashSet<string> { @"C:\Program Files\B" };
        var o = RegistryLeftoverScanner.FindOrphans(progs, files.Contains, dirs.Contains);
        Assert.Equal(new[] { "a", "f" }, o.Select(x => x.Program.Key));
        Assert.Equal(@"HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\f", o[1].Entry.Path);
        Assert.True(o[0].Entry.Orphan);
    }

    [Fact]
    public void Fix_Rejects_Paths_Outside_Allowed_Area()
    {
        Assert.Throws<ArgumentException>(() => new RegistryLeftoverFix(new[] { new RegistryLeftover(@"HKLM\SOFTWARE\Microsoft", "x", LeftoverConfidence.High) }));
        Assert.Throws<ArgumentException>(() => new RegistryLeftoverFix(Array.Empty<RegistryLeftover>()));
    }

    [Fact]
    public async Task Fix_Backs_Up_Before_Delete_And_Keeps_Key_When_Backup_Fails()
    {
        var reg = new FakeReg(@"HKCU\Software\Foxit Reader", @"HKCU\Software\Zalo");
        var proc = new FakeProc(reg);
        var items = new[] { new RegistryLeftover(@"HKCU\Software\Foxit Reader", "x", LeftoverConfidence.High) };
        var fix = new RegistryLeftoverFix(items, proc, reg, _dir, regExe: "reg.exe");
        var exec = new FixExecutor(new FakeRestorePoints());
        var res = await exec.RunAsync(fix, new FixOptions { DryRun = false, SafeMode = false, CreateRestorePoint = false }, new Progress<string>(), CancellationToken.None);
        Assert.Equal(FixOutcome.Succeeded, res.Outcome);
        Assert.False(reg.KeyExists(@"HKCU\Software\Foxit Reader"));
        Assert.True(reg.KeyExists(@"HKCU\Software\Zalo"));
        Assert.Equal("export", proc.Calls[0][0]);
        Assert.Equal("delete", proc.Calls[1][0]);
        Assert.Single(Directory.GetFiles(_dir, "*.reg"));

        var reg2 = new FakeReg(@"HKCU\Software\Zalo");
        var proc2 = new FakeProc(reg2) { FailExport = true };
        var fix2 = new RegistryLeftoverFix(new[] { new RegistryLeftover(@"HKCU\Software\Zalo", "x", LeftoverConfidence.High) }, proc2, reg2, Path.Combine(_dir, "2"), regExe: "reg.exe");
        var res2 = await exec.RunAsync(fix2, new FixOptions { DryRun = false, SafeMode = false, CreateRestorePoint = false }, new Progress<string>(), CancellationToken.None);
        Assert.Equal(FixOutcome.Failed, res2.Outcome);
        Assert.True(reg2.KeyExists(@"HKCU\Software\Zalo"));
        Assert.DoesNotContain(proc2.Calls, c => c[0] == "delete");
    }
}
