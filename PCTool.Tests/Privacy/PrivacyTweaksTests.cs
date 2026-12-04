using System.Text.Json;
using PCTool.Core.Framework;
using PCTool.Core.Privacy;
using PCTool.Core.Windows;
using PCTool.Tests.Framework;

namespace PCTool.Tests.Privacy;

public sealed class PrivacyTweaksTests
{
    [Fact]
    public void Catalog_Is_Consistent_And_Never_Touches_Security()
    {
        Assert.Equal(PrivacyCatalog.All.Count, PrivacyCatalog.All.Select(t => t.Id).Distinct().Count());
        foreach (var t in PrivacyCatalog.All)
        {
            Assert.NotEmpty(t.Settings);
            Assert.Matches("^[a-z]+$", t.Id);
            foreach (var s in t.Settings)
            {
                Assert.True(s.Key.StartsWith(@"HKCU:\Software\", StringComparison.Ordinal) || s.Key.StartsWith(@"HKLM:\SOFTWARE\Policies\Microsoft\", StringComparison.Ordinal), s.Key);
                Assert.DoesNotContain("'", s.Key + s.Name + s.Value);
                foreach (var bad in new[] { "Defender", "SmartScreen", "Firewall", "WindowsUpdate", "EnableLUA", "Security", "\\Notifications", "Spynet", "Tamper" })
                    Assert.DoesNotContain(bad, s.Key + s.Name, StringComparison.OrdinalIgnoreCase);
            }
        }
        Assert.Throws<ArgumentException>(() => new PrivacyTweaksFix(new[] { "defender" }, true));
        Assert.Throws<ArgumentException>(() => new PrivacyTweaksFix(Array.Empty<string>(), true));
    }

    [Fact]
    public void ApplyScript_On_Sets_Values_Off_Removes_Them()
    {
        var t = PrivacyCatalog.Find("adid")!;
        var on = PrivacyCatalog.ApplyScript(t, true);
        Assert.Contains("New-ItemProperty -LiteralPath 'HKCU:\\Software\\Microsoft\\Windows\\CurrentVersion\\AdvertisingInfo' -Name 'Enabled' -Value 0 -PropertyType DWord -Force", on);
        var off = PrivacyCatalog.ApplyScript(t, false);
        Assert.Contains("Remove-ItemProperty", off);
        Assert.DoesNotContain("Remove-Item -LiteralPath", off);

        var menu = PrivacyCatalog.Find("classicmenu")!;
        Assert.Contains("Set-Item -LiteralPath 'HKCU:\\Software\\Classes\\CLSID\\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\\InprocServer32' -Value ''", PrivacyCatalog.ApplyScript(menu, true));
        Assert.Contains("Remove-Item -LiteralPath 'HKCU:\\Software\\Classes\\CLSID\\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}' -Recurse", PrivacyCatalog.ApplyScript(menu, false));
    }

    private static string Json(params (string Id, int I, string? V)[] rows) =>
        JsonSerializer.Serialize(rows.Select(r => new Dictionary<string, object?> { ["id"] = r.Id, ["i"] = r.I, ["v"] = r.V }));

    [Fact]
    public void ParseStates_On_Off_Partial()
    {
        var st = PrivacyCatalog.ParseStates(Json(("adid", 0, "0"), ("bing", 0, "1"), ("bing", 1, null), ("classicmenu", 0, ""), ("classicmenu", 1, ""), ("zzz", 0, "1"), ("adid", 9, "1")));
        Assert.Equal(PrivacyCatalog.State.On, st["adid"]);
        Assert.Equal(PrivacyCatalog.State.Partial, st["bing"]);
        Assert.Equal(PrivacyCatalog.State.On, st["classicmenu"]);
        Assert.Equal(PrivacyCatalog.State.Off, st["telemetry"]);
        Assert.Throws<FormatException>(() => PrivacyCatalog.ParseStates("không phải json"));
    }

    [Fact]
    public void ReadScript_Reads_Every_Setting()
    {
        var s = PrivacyCatalog.ReadScript();
        Assert.Equal(PrivacyCatalog.All.Sum(t => t.Settings.Count), s.Split("$r += ").Length - 1);
        Assert.Contains("'(default)'", s);
    }

    /// <summary>Registry giả: hiểu đúng các lệnh trong script áp dụng/đọc.</summary>
    private sealed class FakeRegistry
    {
        public readonly Dictionary<(string, string), string> Values = new();
        public int Applies;
        public ScriptRunner Runner => (script, _) =>
        {
            if (script.Contains("ConvertTo-Json"))
            {
                var rows = new List<Dictionary<string, object?>>();
                foreach (var t in PrivacyCatalog.All)
                    for (int i = 0; i < t.Settings.Count; i++)
                        if (script.Contains($"id = '{t.Id}'; i = {i};"))
                            rows.Add(new() { ["id"] = t.Id, ["i"] = i, ["v"] = Values.TryGetValue((t.Settings[i].Key, t.Settings[i].Name), out var v) ? v : null });
                return Task.FromResult(new PowerShellResult(0, JsonSerializer.Serialize(rows), ""));
            }
            Applies++;
            foreach (var t in PrivacyCatalog.All)
                if (script == PrivacyCatalog.ApplyScript(t, true)) foreach (var s in t.Settings) Values[(s.Key, s.Name)] = s.Value;
                else if (script == PrivacyCatalog.ApplyScript(t, false)) foreach (var s in t.Settings) Values.Remove((s.Key, s.Name));
            return Task.FromResult(new PowerShellResult(0, "", ""));
        };
    }

    [Fact]
    public async Task Fix_Applies_Then_Reverts_And_Verifies()
    {
        var reg = new FakeRegistry();
        var exec = new FixExecutor(new FakeRestorePoints());
        var opts = new FixOptions { DryRun = false, SafeMode = false, CreateRestorePoint = false };
        var on = new PrivacyTweaksFix(new[] { "adid", "startads", "classicmenu" }, true, reg.Runner);
        Assert.False(on.RequiresRestorePoint);
        Assert.Equal(FixOutcome.Succeeded, (await exec.RunAsync(on, opts, new Progress<string>(), CancellationToken.None)).Outcome);
        Assert.Equal(3, reg.Applies);
        var off = new PrivacyTweaksFix(new[] { "adid", "startads", "classicmenu" }, false, reg.Runner);
        Assert.Equal(FixOutcome.Succeeded, (await exec.RunAsync(off, opts, new Progress<string>(), CancellationToken.None)).Outcome);
        Assert.Empty(reg.Values);
        Assert.True(new PrivacyTweaksFix(new[] { "telemetry" }, true).RequiresRestorePoint);
    }

    [Fact]
    public async Task DryRun_Runs_No_Script()
    {
        var reg = new FakeRegistry();
        var res = await new FixExecutor(new FakeRestorePoints()).RunAsync(new PrivacyTweaksFix(new[] { "adid" }, true, reg.Runner),
            new FixOptions { DryRun = true, SafeMode = false }, new Progress<string>(), CancellationToken.None);
        Assert.Equal(FixOutcome.Simulated, res.Outcome);
        Assert.Equal(0, reg.Applies);
    }
}
