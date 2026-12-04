using PCTool.Core.Framework;
using PCTool.Core.Hardware;
using PCTool.Core.Windows;

namespace PCTool.Tests.Hardware;

public sealed class DiskHealthTests
{
    private static DiskHealth D(string media = "SSD", int? temp = null, int? wear = null, long? rErr = null, long? wErr = null, long? hours = null) =>
        new("Ổ A", media, "NVMe", "Healthy", temp, null, wear, rErr, wErr, hours, null);

    [Fact]
    public void Parse_Array_Single_Object_Nulls_And_Garbage()
    {
        var two = DiskHealthReader.Parse("""[{"name":"Samsung 980","media":"SSD","bus":"NVMe","health":"Healthy","temp":41,"tempMax":82,"wear":3,"readErr":0,"writeErr":0,"hours":1200,"cycles":800},{"name":"USB","media":"Unspecified","bus":"USB","health":"Healthy","temp":null,"wear":null}]""");
        Assert.Equal(2, two.Count);
        Assert.Equal(41, two[0].TemperatureC);
        Assert.Equal(82, two[0].TemperatureMaxC);
        Assert.Equal(3, two[0].WearPercent);
        Assert.Equal(1200, two[0].PowerOnHours);
        Assert.True(two[0].HasDetail);
        Assert.False(two[1].HasDetail);

        var one = DiskHealthReader.Parse("""{"name":"WD","media":"HDD","bus":"SATA","health":"Warning","temp":38}""");
        Assert.Single(one);
        Assert.True(one[0].IsHdd);

        Assert.Empty(DiskHealthReader.Parse(""));
        Assert.Empty(DiskHealthReader.Parse("không phải json"));
        Assert.Null(DiskHealthReader.Parse("""[{"name":"x","temp":-5,"wear":"abc"}]""")[0].TemperatureC);
    }

    [Fact]
    public void Healthy_Disk_Gives_No_Findings()
    {
        Assert.Empty(DiskHealthAnalyzer.Analyze(new[] { D(temp: 45, wear: 10, rErr: 0, wErr: 0, hours: 5000), D(media: "HDD", temp: 40, hours: 20000) }));
        Assert.Empty(DiskHealthAnalyzer.Analyze(new[] { D() }));               // không có số liệu: không đoán bừa
        Assert.Empty(DiskHealthAnalyzer.Analyze(new[] { D(temp: 0), D(temp: 200) }));   // số vô lý: bỏ qua
    }

    [Theory]
    [InlineData("SSD", 64, null)]
    [InlineData("SSD", 65, Severity.Warning)]
    [InlineData("SSD", 75, Severity.Critical)]
    [InlineData("HDD", 49, null)]
    [InlineData("HDD", 50, Severity.Warning)]
    [InlineData("HDD", 60, Severity.Critical)]
    public void Temperature_Thresholds_Depend_On_Disk_Type(string media, int temp, Severity? expected)
    {
        var f = DiskHealthAnalyzer.Analyze(new[] { D(media, temp) });
        if (expected == null) Assert.Empty(f);
        else Assert.Equal(expected.Value, Assert.Single(f).Severity);
    }

    [Fact]
    public void Wear_Errors_And_Old_Hdd()
    {
        Assert.Empty(DiskHealthAnalyzer.Analyze(new[] { D(wear: 69) }));
        Assert.Equal(Severity.Warning, Assert.Single(DiskHealthAnalyzer.Analyze(new[] { D(wear: 70) })).Severity);
        Assert.Equal(Severity.Critical, Assert.Single(DiskHealthAnalyzer.Analyze(new[] { D(wear: 95) })).Severity);

        var err = Assert.Single(DiskHealthAnalyzer.Analyze(new[] { D(rErr: 2, wErr: 1) }));
        Assert.Equal("disk.errors", err.Id);
        Assert.Contains("3", err.Title);

        Assert.Equal("disk.old", Assert.Single(DiskHealthAnalyzer.Analyze(new[] { D("HDD", hours: 40_000) })).Id);
        Assert.Empty(DiskHealthAnalyzer.Analyze(new[] { D("SSD", hours: 40_000) }));
    }

    [Fact]
    public void Text_Explains_Missing_Data()
    {
        var text = DiskHealthAnalyzer.ToText(new[] { D(temp: 41, wear: 3, rErr: 0, wErr: 0, hours: 1200), D() });
        Assert.Contains("41°C", text);
        Assert.Contains("3% tuổi thọ", text);
        Assert.Contains("không cho đọc số liệu", text);
        Assert.Contains("Không đọc được", DiskHealthAnalyzer.ToText(Array.Empty<DiskHealth>()));
    }

    [Fact]
    public async Task Reader_Uses_Read_Only_Script_And_Reports_Errors()
    {
        string? seen = null;
        ScriptRunner ok = (s, _) => { seen = s; return Task.FromResult(new PowerShellResult(0, """[{"name":"A","media":"SSD","temp":40}]""", "")); };
        var r = await DiskHealthReader.ReadAsync(default, ok);
        Assert.Single(r);
        Assert.Contains("Get-StorageReliabilityCounter", seen);
        foreach (var w in new[] { "Set-", "Remove-", "Reset-", "Repair-", "Format-" }) Assert.DoesNotContain(w, seen);

        ScriptRunner bad = (_, _) => Task.FromResult(new PowerShellResult(1, "", "lỗi"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => DiskHealthReader.ReadAsync(default, bad));
    }
}
