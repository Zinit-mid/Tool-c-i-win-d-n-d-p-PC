using PCTool.Core.Framework;
using PCTool.Core.Startup;
using PCTool.Core.Windows;

namespace PCTool.Tests.Utilities;

/// <summary>Trang Khởi động: thư mục Startup và tác vụ hẹn giờ.</summary>
public class StartupMoreTests
{
    [Fact]
    public void Parse_FoldersAndTasks_SkipsWindowsTasks()
    {
        var items = StartupScanner.Parse("""[{"loc":"UserFolder","name":"OneNote.lnk","cmd":"C:\\o.exe /tray","enabled":false},{"loc":"Task","name":"\\GoogleUpdateTaskMachineUA","cmd":"g.exe","enabled":true},{"loc":"Task","name":"\\Microsoft\\Windows\\Defender\\Scan","cmd":"x","enabled":true},{"loc":"Task","name":"khong-gach","cmd":"x","enabled":true}]""");
        Assert.Equal(2, items.Count);
        Assert.True(items[0].IsFolder);
        Assert.False(items[0].Enabled);
        Assert.True(items[1].IsTask);
        Assert.Equal(@"\GoogleUpdateTaskMachineUA", items[1].Name);
        Assert.Contains("Get-ScheduledTask", StartupScanner.Script);
        Assert.Contains(@"\Microsoft\*", StartupScanner.Script);
        Assert.DoesNotContain("Disable-", StartupScanner.Script);
        Assert.DoesNotContain("Set-", StartupScanner.Script);
    }

    [Theory]
    [InlineData(@"\Google\Update", @"\Google", "Update")]
    [InlineData(@"\Adobe Acrobat Update", @"\", "Adobe Acrobat Update")]
    [InlineData(@"\A\B\C", @"\A\B", "C")]
    public void SplitTask_Valid(string full, string folder, string name)
        => Assert.Equal((folder, name), StartupKeys.SplitTask(full));

    [Theory]
    [InlineData("")]
    [InlineData("NoSlash")]
    [InlineData(@"\Folder\")]
    [InlineData(@"\A\\B")]
    public void SplitTask_Invalid(string full) => Assert.Null(StartupKeys.SplitTask(full));

    [Fact]
    public async Task Toggle_Task_UsesComByExactName_NeverWindowsTasks()
    {
        var item = new StartupItem(StartupLocation.Task, @"\Hãng'x\Cập nhật$(calc)", "u.exe", true);
        string? script = null;
        ScriptRunner run = (s, ct) => { script = s; return Task.FromResult(new PowerShellResult(0, "OFF", "")); };
        var fix = new StartupToggleFix(item, enable: false, run);
        Assert.Equal(FixOutcome.Succeeded, (await fix.ExecuteAsync(new Progress<string>(), CancellationToken.None)).Outcome);
        Assert.Contains("Schedule.Service", script);
        Assert.Contains("$t.Enabled = $false", script);
        Assert.DoesNotContain("calc", script);
        Assert.DoesNotContain("Hãng'x", script);
        Assert.DoesNotContain("Remove-", script);
        Assert.DoesNotContain("Unregister", script);
        Assert.True(await fix.VerifyAsync(CancellationToken.None));
        Assert.Contains("$t.Enabled = $true", new StartupToggleFix(item, true, run).BuildScript());
        Assert.True(fix.IsUndoable);

        Assert.Throws<ArgumentException>(() => new StartupToggleFix(new StartupItem(StartupLocation.Task, @"\Microsoft\Windows\Defender\Scan", "", true), false));
        Assert.Throws<ArgumentException>(() => new StartupToggleFix(new StartupItem(StartupLocation.Task, "khong-gach", "", true), false));
        var upd = new StartupToggleFix(new StartupItem(StartupLocation.Task, @"\GoogleUpdateTaskMachineUA", "", true), false);
        Assert.Contains(upd.Actions, a => a.Contains("tự cập nhật"));
    }

    [Fact]
    public void Toggle_Folder_UsesStartupFolderFlag()
    {
        var fix = new StartupToggleFix(new StartupItem(StartupLocation.UserFolder, "Zalo.lnk", "z.exe", true), false);
        var s = fix.BuildScript();
        Assert.Contains(@"StartupApproved\StartupFolder", s);
        Assert.Contains("GetFolderPath('Startup')", s);
        Assert.Contains("$flag = 3", s);
        Assert.Contains("CommonStartup", new StartupToggleFix(new StartupItem(StartupLocation.CommonFolder, "a.lnk", "", true), true).BuildScript());
        Assert.Throws<ArgumentException>(() => new StartupToggleFix(new StartupItem(StartupLocation.UserFolder, @"..\x.lnk", "", true), false));
        Assert.Throws<ArgumentException>(() => new StartupToggleFix(new StartupItem(StartupLocation.UserFolder, "..", "", true), false));
    }
}
