using PCTool.Core.Framework;
using PCTool.Core.Privacy;
using PCTool.Core.Windows;
using PCTool.Tests.Framework;

namespace PCTool.Tests.Privacy;

public sealed class HostsBlockTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pctool-hosts-" + Guid.NewGuid().ToString("N"));
    private string HostsFile => Path.Combine(_dir, "hosts");
    private string Backup => Path.Combine(_dir, "bak", "hosts.goc.bak");

    public HostsBlockTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static FixExecutor Exec() => new(new FakeRestorePoints());
    private static FixOptions Real() => new() { DryRun = false, SafeMode = false, CreateRestorePoint = false };
    private static readonly ScriptRunner NoDns = (_, _) => Task.FromResult(new PowerShellResult(0, "", ""));

    private const string Spy = "### WindowsSpyBlocker\n0.0.0.0 a.ads1.msn.com\n0.0.0.0 Telemetry.Microsoft.com # chú thích\n127.0.0.1 x.example.org\n";

    [Fact]
    public void ParseList_Keeps_Only_Safe_Block_Lines()
    {
        var text = "127.0.0.1 localhost\n::1 localhost\n0.0.0.0 0.0.0.0\n0.0.0.0 ads.example.com\n0.0.0.0 ads.example.com\n" +
                   "1.2.3.4 evil.example.com\n0.0.0.0 bad..domain\n0.0.0.0 a.b.c extra\n0.0.0.0 1.2.3.4\n0.0.0.0 login.live.com\n" +
                   "0.0.0.0 github.com\n0.0.0.0 x';calc;.com\r\n0.0.0.0 Track.Example.NET\r\n";
        var list = HostsBlock.ParseList(text, 100);
        Assert.Equal(new[] { "ads.example.com", "track.example.net" }, list);
    }

    [Fact]
    public void ParseList_Rejects_Empty_And_Oversized()
    {
        Assert.Throws<FormatException>(() => HostsBlock.ParseList("# chỉ chú thích\n<html>", 10));
        var many = string.Concat(Enumerable.Range(0, 20).Select(i => $"0.0.0.0 a{i}.example.com\n"));
        Assert.Throws<FormatException>(() => HostsBlock.ParseList(many, 10));
    }

    [Fact]
    public void Apply_Then_Strip_Keeps_User_Lines_And_Is_Idempotent()
    {
        var user = "# hosts gốc\r\n127.0.0.1 mysite.local\r\n";
        var once = HostsBlock.Apply(user, new Dictionary<string, IReadOnlyList<string>> { ["spy"] = new[] { "a.example.com", "b.example.com" } });
        var twice = HostsBlock.Apply(once, new Dictionary<string, IReadOnlyList<string>> { ["spy"] = new[] { "a.example.com" }, ["ads"] = new[] { "a.example.com", "c.example.com" } });
        Assert.StartsWith(user, twice);
        Assert.Equal(1, twice.Split(HostsBlock.Begin).Length - 1);
        var st = HostsBlock.Read(twice);
        Assert.Equal(new[] { "spy", "ads" }, st.ActiveIds);
        Assert.Equal(2, st.Entries); // trùng giữa hai danh sách chỉ ghi một lần
        Assert.Equal(user, HostsBlock.Strip(twice));
        Assert.Equal(user, HostsBlock.Strip(user));
    }

    [Fact]
    public void Apply_Rejects_Unknown_List_And_Bad_Domain()
    {
        Assert.Throws<ArgumentException>(() => HostsBlock.Apply("", new Dictionary<string, IReadOnlyList<string>> { ["zzz"] = new[] { "a.example.com" } }));
        Assert.Throws<ArgumentException>(() => HostsBlock.Apply("", new Dictionary<string, IReadOnlyList<string>> { ["spy"] = new[] { "a.com\r\n1.2.3.4 bank.com" } }));
        Assert.Throws<ArgumentException>(() => HostsBlock.Apply("", new Dictionary<string, IReadOnlyList<string>>()));
    }

    [Fact]
    public void Broken_Block_Is_Not_Guessed()
    {
        var broken = "127.0.0.1 a.local\r\n" + HostsBlock.Begin + "\r\n0.0.0.0 x.example.com\r\n";
        Assert.True(HostsBlock.Read(broken).Broken);
        Assert.Throws<InvalidOperationException>(() => HostsBlock.Strip(broken));
    }

    [Fact]
    public void Catalog_Downloads_Only_From_GitHub_Raw()
    {
        foreach (var l in HostsBlock.Lists)
            Assert.True(HostsBlock.HostAllowed(new Uri(l.Url)), l.Url);
        Assert.False(HostsBlock.HostAllowed(new Uri("http://raw.githubusercontent.com/x")));
        Assert.False(HostsBlock.HostAllowed(new Uri("https://raw.githubusercontent.com.evil.io/x")));
        Assert.Throws<ArgumentException>(() => new HostsBlockFix(new[] { "spy", "../x" }));
        Assert.Throws<ArgumentException>(() => new HostsBlockFix(Array.Empty<string>()));
    }

    [Fact]
    public async Task Block_DryRun_Touches_Nothing()
    {
        File.WriteAllText(HostsFile, "127.0.0.1 a.local\r\n");
        int downloads = 0;
        var fix = new HostsBlockFix(new[] { "spy" }, HostsFile, Backup, (_, _) => { downloads++; return Task.FromResult(Spy); }, NoDns);
        var res = await Exec().RunAsync(fix, new FixOptions { DryRun = true, SafeMode = false }, new Progress<string>(), CancellationToken.None);
        Assert.Equal(FixOutcome.Simulated, res.Outcome);
        Assert.Equal(0, downloads);
        Assert.Equal("127.0.0.1 a.local\r\n", File.ReadAllText(HostsFile));
        Assert.False(File.Exists(Backup));
    }

    [Fact]
    public async Task Block_Then_Unblock_Restores_Original_And_Backs_Up_Once()
    {
        var original = "# gốc\r\n127.0.0.1 a.local\r\n";
        File.WriteAllText(HostsFile, original);
        var fix = new HostsBlockFix(new[] { "spy" }, HostsFile, Backup, (_, _) => Task.FromResult(Spy), NoDns);
        var res = await Exec().RunAsync(fix, Real(), new Progress<string>(), CancellationToken.None);
        Assert.Equal(FixOutcome.Succeeded, res.Outcome);
        var now = File.ReadAllText(HostsFile);
        Assert.Contains("0.0.0.0 telemetry.microsoft.com", now);
        Assert.Contains("0.0.0.0 x.example.org", now);
        Assert.Equal(original, File.ReadAllText(Backup));

        // Chạy lại không ghi đè bản sao lưu gốc.
        await Exec().RunAsync(fix, Real(), new Progress<string>(), CancellationToken.None);
        Assert.Equal(original, File.ReadAllText(Backup));

        var un = await Exec().RunAsync(new HostsUnblockFix(HostsFile, NoDns), Real(), new Progress<string>(), CancellationToken.None);
        Assert.Equal(FixOutcome.Succeeded, un.Outcome);
        Assert.Equal(original, File.ReadAllText(HostsFile));
        Assert.False(File.Exists(HostsFile + ".pctool.tmp"));
    }

    [Fact]
    public async Task Bad_Download_Fails_Without_Writing()
    {
        File.WriteAllText(HostsFile, "127.0.0.1 a.local\r\n");
        var fix = new HostsBlockFix(new[] { "spy" }, HostsFile, Backup, (_, _) => Task.FromResult("<html>404</html>"), NoDns);
        var res = await Exec().RunAsync(fix, Real(), new Progress<string>(), CancellationToken.None);
        Assert.Equal(FixOutcome.Failed, res.Outcome);
        Assert.Equal("127.0.0.1 a.local\r\n", File.ReadAllText(HostsFile));

        var fix2 = new HostsBlockFix(new[] { "spy" }, HostsFile, Backup, (_, _) => throw new HttpRequestException("mất mạng"), NoDns);
        Assert.Equal(FixOutcome.Failed, (await Exec().RunAsync(fix2, Real(), new Progress<string>(), CancellationToken.None)).Outcome);
    }
}
