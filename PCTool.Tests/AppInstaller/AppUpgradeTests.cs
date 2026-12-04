using PCTool.Core.AppInstaller;
using PCTool.Core.Framework;
using PCTool.Tests.Framework;

namespace PCTool.Tests.AppInstaller;

public sealed class AppUpgradeTests
{
    private static string Row(string name, string id, string ver, string avail, string src = "winget") =>
        name.PadRight(34) + id.PadRight(31) + ver.PadRight(15) + avail.PadRight(15) + src + "\r\n";

    private static readonly string Sample =
        "   - \r   \\ \r   | \r" +
        Row("Name", "Id", "Version", "Available", "Source") +
        new string('-', 101) + "\r\n" +
        Row("Google Chrome", "Google.Chrome", "130.0.6723.70", "131.0.6778.86") +
        Row("Microsoft Visual C++ 2015-2022 R…", "Microsoft.VCRedist.2015+.x64", "14.38", "14.42") +
        Row("7-Zip 23.01 (x64)", "7zip.7zip", "23.01", "24.08") +
        Row("Notepad++ (64-bit x64)", "Notepad++.Notepad++", "8.6", "< 8.7") +
        Row("Ứng dụng rất dài bị cắt…", "Some.VeryLongPackageIdent…", "1.0", "2.0") +
        "4 upgrades available.\r\n" +
        "\r\n" +
        "The following packages have an upgrade available, but require explicit targeting for upgrade:\r\n" +
        Row("Name", "Id", "Version", "Available", "Source") +
        new string('-', 101) + "\r\n" +
        Row("Discord", "Discord.Discord", "1.0", "2.0");

    [Fact]
    public void Parses_First_Table_Only_And_Skips_Bad_Rows()
    {
        var items = WingetUpgradeParser.Parse(Sample);
        Assert.Equal(new[] { "Google.Chrome", "Microsoft.VCRedist.2015+.x64", "7zip.7zip" }, items.Select(i => i.Id));
        var chrome = items[0];
        Assert.Equal("Google Chrome", chrome.Name);
        Assert.Equal("130.0.6723.70", chrome.Version);
        Assert.Equal("131.0.6778.86", chrome.Available);
        Assert.Equal("winget", chrome.Source);
        Assert.Contains("→", chrome.Display);
        Assert.DoesNotContain(items, i => i.Id.Contains('…'));            // ID bị cắt: bỏ
        Assert.DoesNotContain(items, i => i.Id == "Discord.Discord");     // bảng app bị ghim: bỏ
        Assert.DoesNotContain(items, i => i.Id.StartsWith("Notepad", StringComparison.Ordinal)); // "< 8.7" không rõ ràng: bỏ
    }

    [Fact]
    public void Id_With_Plus_Is_Allowed_But_Not_Leading_Dash()
    {
        Assert.Contains(WingetUpgradeParser.Parse(Sample), i => i.Id == "Microsoft.VCRedist.2015+.x64");
        _ = new UpgradeAppFix(new UpgradeItem("N++", "Notepad++.Notepad++", "8.6", "8.7", "winget"), new Runner());
        Assert.Throws<ArgumentException>(() => new UpgradeAppFix(new UpgradeItem("x", "+x", "1", "2", "winget"), new Runner()));
    }

    [Fact]
    public void Wide_Name_Falls_Back_To_Reading_From_Right()
    {
        var text = "Name      Id          Version Available Source\n" +
                   "-----------------------------------------------\n" +
                   "微信微信  Tencent.WeChat 3.9  4.0  winget\n";
        var item = Assert.Single(WingetUpgradeParser.Parse(text));
        Assert.Equal("Tencent.WeChat", item.Id);
        Assert.Equal("4.0", item.Available);
    }

    [Fact]
    public void Empty_Or_No_Table_Gives_Nothing()
    {
        Assert.Empty(WingetUpgradeParser.Parse(""));
        Assert.Empty(WingetUpgradeParser.Parse("No installed package found matching input criteria."));
        Assert.Empty(WingetUpgradeParser.Parse("Name Id Version Available Source\n-------------------------\n\n"));
    }

    [Fact]
    public void Injection_Like_Ids_Are_Dropped()
    {
        var text = "Name  Id                 Version Available Source\n" +
                   "--------------------------------------------------\n" +
                   "Bad   --source=evil      1.0     2.0       winget\n" +
                   "Bad2  a;calc             1.0     2.0       winget\n" +
                   "Good  Vendor.App         1.0     2.0       winget\n";
        Assert.Equal("Vendor.App", Assert.Single(WingetUpgradeParser.Parse(text)).Id);
    }

    private sealed class Runner : IProcessRunner
    {
        public readonly List<IReadOnlyList<string>> Calls = new();
        public Func<IReadOnlyList<string>, ProcessResult> On = _ => new ProcessResult(0, "", "");
        public Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> args, int timeoutSeconds, CancellationToken ct)
        {
            Assert.Equal("winget", fileName);
            Calls.Add(args);
            return Task.FromResult(On(args));
        }
    }

    private static readonly UpgradeItem Chrome = new("Google Chrome", "Google.Chrome", "130", "131", "winget");
    private static FixExecutor Exec() => new(new FakeRestorePoints());
    private static FixOptions Real() => new() { DryRun = false, SafeMode = false, CreateRestorePoint = false };

    [Fact]
    public async Task Upgrade_Passes_Id_As_Separate_Argument_And_Verifies()
    {
        var run = new Runner { On = a => a.Contains("--id") ? new ProcessResult(0, "ok", "") : new ProcessResult(0, "No available upgrade found.", "") };
        var fix = new UpgradeAppFix(Chrome, run);
        Assert.Equal(new[] { "upgrade", "--id", "Google.Chrome", "--exact", "--silent", "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity" }, fix.UpgradeArgs());
        var res = await Exec().RunAsync(fix, Real(), new Progress<string>(), default);
        Assert.Equal(FixOutcome.Succeeded, res.Outcome);
        Assert.Equal(2, run.Calls.Count);   // cập nhật + quét lại để kiểm tra
    }

    [Fact]
    public async Task Still_Listed_After_Upgrade_Is_Reported()
    {
        var table = "Name  Id             Version Available Source\n----------------------------------------------\nGoogle Chrome  Google.Chrome  130  131  winget\n";
        var run = new Runner { On = a => a.Contains("--id") ? new ProcessResult(0, "", "") : new ProcessResult(0, table, "") };
        var res = await Exec().RunAsync(new UpgradeAppFix(Chrome, run), Real(), new Progress<string>(), default);
        Assert.Equal(FixOutcome.StillPresent, res.Outcome);
    }

    [Theory]
    [InlineData(unchecked((int)0x8A150101), "đang mở", FixOutcome.Failed)]
    [InlineData(unchecked((int)0x8A15002B), "mới nhất", FixOutcome.Succeeded)]
    [InlineData(unchecked((int)0x8A150109), "khởi động lại", FixOutcome.Succeeded)]
    [InlineData(5, "0x00000005", FixOutcome.Failed)]
    public async Task Exit_Codes_Are_Explained(int code, string text, FixOutcome outcome)
    {
        var run = new Runner { On = a => a.Contains("--id") ? new ProcessResult(code, "", "") : new ProcessResult(0, "", "") };
        var res = await Exec().RunAsync(new UpgradeAppFix(Chrome, run), Real(), new Progress<string>(), default);
        Assert.Equal(outcome, res.Outcome);
        Assert.Contains(text, res.Message);
    }

    [Fact]
    public async Task DryRun_And_SafeMode_Run_Nothing()
    {
        var run = new Runner();
        await Exec().RunAsync(new UpgradeAppFix(Chrome, run), new FixOptions { DryRun = true, CreateRestorePoint = false }, new Progress<string>(), default);
        await Exec().RunAsync(new UpgradeAppFix(Chrome, run), new FixOptions { DryRun = false, SafeMode = true, CreateRestorePoint = false }, new Progress<string>(), default);
        Assert.Empty(run.Calls);
    }

    [Fact]
    public void Bad_Id_Is_Rejected()
    {
        Assert.Throws<ArgumentException>(() => new UpgradeAppFix(Chrome with { Id = "--source" }, new Runner()));
        Assert.Throws<ArgumentException>(() => new UpgradeAppFix(Chrome with { Id = "a b" }, new Runner()));
    }

    [Fact]
    public async Task Scanner_Reports_Missing_Winget_And_Errors()
    {
        var items = await AppUpgradeScanner.ScanAsync(new Runner { On = _ => new ProcessResult(0, Sample, "") }, default);
        Assert.Equal(3, items.Count);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            AppUpgradeScanner.ScanAsync(new Runner { On = _ => new ProcessResult(-1, "", "hỏng nguồn") }, default));
        Assert.Empty(await AppUpgradeScanner.ScanAsync(new Runner { On = _ => new ProcessResult(InstallAppFix.WingetNoApplicableUpgrade, "No available upgrade found.", "") }, default));
    }
}
