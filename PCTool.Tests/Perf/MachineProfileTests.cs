using PCTool.Core.Perf;
using PCTool.Core.Windows;

namespace PCTool.Tests.Perf;

public sealed class MachineProfileTests
{
    private const long Gb = MachineClassifier.GiB;

    private static MachineProfile P(int cpus, double ramGb, DiskKind disk, int build = 19045) =>
        new(cpus, (long)(ramGb * Gb), (long)(ramGb * Gb / 3), disk, build);

    [Theory]
    // Máy yếu điển hình: 2 nhân/4 luồng, 4 GB, HDD, Win 10
    [InlineData(4, 3.9, DiskKind.Hdd, MachineTier.Weak)]
    // Chỉ một điều kiện yếu cũng đủ
    [InlineData(16, 32, DiskKind.Hdd, MachineTier.Weak)]
    [InlineData(16, 4, DiskKind.Ssd, MachineTier.Weak)]
    [InlineData(2, 16, DiskKind.Ssd, MachineTier.Weak)]
    [InlineData(4, 6, DiskKind.Ssd, MachineTier.Weak)]
    // Trung bình
    [InlineData(4, 8, DiskKind.Ssd, MachineTier.Medium)]
    [InlineData(8, 8, DiskKind.Ssd, MachineTier.Medium)]
    [InlineData(8, 16, DiskKind.Unknown, MachineTier.Medium)]
    [InlineData(6, 16, DiskKind.Ssd, MachineTier.Medium)]
    [InlineData(4, 6, DiskKind.Unknown, MachineTier.Weak)]
    // Mạnh
    [InlineData(8, 15.8, DiskKind.Ssd, MachineTier.Strong)]
    [InlineData(16, 32, DiskKind.Ssd, MachineTier.Strong)]
    public void Classify_UsesClearThresholds(int cpus, double ramGb, DiskKind disk, MachineTier expected) =>
        Assert.Equal(expected, P(cpus, ramGb, disk).Tier);

    [Fact]
    public void UnknownRamAndCpu_AreNotTreatedAsWeak()
    {
        var p = new MachineProfile(0, 0, 0, DiskKind.Ssd, 22631);
        Assert.Empty(p.WeakReasons);
        Assert.Equal(MachineTier.Medium, p.Tier);
    }

    [Fact]
    public void WeakReasons_ListEveryCause()
    {
        var r = P(2, 4, DiskKind.Hdd).WeakReasons;
        Assert.Equal(3, r.Count);
        Assert.Contains("RAM dưới 6 GB", r);
        Assert.Contains("ổ hệ thống là HDD", r);
    }

    [Theory]
    [InlineData(19045, false)]
    [InlineData(22000, true)]
    [InlineData(26100, true)]
    public void Windows11_IsDetectedByBuild(int build, bool win11) =>
        Assert.Equal(win11, P(8, 16, DiskKind.Ssd, build).IsWindows11);

    [Fact]
    public void Describe_IsReadableVietnamese()
    {
        var text = P(4, 4, DiskKind.Hdd).Describe();
        Assert.Contains("CPU 4 luồng", text);
        Assert.Contains("RAM 4,0 GB", text);
        Assert.Contains("HDD", text);
        Assert.Contains("Windows 10 (bản 19045)", text);
        Assert.Contains("máy Yếu", text);
        Assert.Contains("vì RAM dưới 6 GB", text);
    }

    [Theory]
    [InlineData("HDD|7200|SATA", DiskKind.Hdd)]
    [InlineData("SSD|0|SATA", DiskKind.Ssd)]
    [InlineData("Unspecified|0|NVMe", DiskKind.Ssd)]
    [InlineData("Unspecified|4294967295|NVMe", DiskKind.Ssd)]
    [InlineData("Unspecified|0|SATA", DiskKind.Ssd)]
    [InlineData("Unspecified|5400|SATA", DiskKind.Hdd)]
    [InlineData("Unspecified|4294967295|SATA", DiskKind.Unknown)]
    [InlineData("3||", DiskKind.Hdd)]
    [InlineData("4||", DiskKind.Ssd)]
    [InlineData("||", DiskKind.Unknown)]
    [InlineData("", DiskKind.Unknown)]
    [InlineData("WARNING: something\r\nSSD|0|SATA\r\n", DiskKind.Ssd)]
    public void ParseDisk_ReadsMediaTypeSpindleAndBus(string output, DiskKind expected) =>
        Assert.Equal(expected, MachineProfileReader.ParseDisk(output));

    [Fact]
    public async Task ReadAsync_UsesFakeScriptAndMemory()
    {
        string? seen = null;
        ScriptRunner run = (s, ct) => { seen = s; return Task.FromResult(new PowerShellResult(0, "HDD|7200|SATA", "")); };

        var p = await MachineProfileReader.ReadAsync(run, () => (4 * Gb, 1 * Gb), CancellationToken.None);

        Assert.Equal(MachineProfileReader.DiskScript, seen);
        Assert.Equal(DiskKind.Hdd, p.SystemDisk);
        Assert.Equal(4 * Gb, p.TotalRamBytes);
        Assert.Equal(Environment.ProcessorCount, p.LogicalCpus);
        Assert.Equal(MachineTier.Weak, p.Tier);
    }

    [Fact]
    public async Task ReadAsync_ScriptFails_DiskUnknownButStillReturns()
    {
        ScriptRunner run = (s, ct) => throw new InvalidOperationException("không có PowerShell");
        var p = await MachineProfileReader.ReadAsync(run, () => (16 * Gb, 8 * Gb), CancellationToken.None);
        Assert.Equal(DiskKind.Unknown, p.SystemDisk);
    }

    [Fact]
    public void DiskScript_IsReadOnly()
    {
        foreach (var verb in new[] { "Set-", "Remove-", "New-", "Format-", "Clear-", "Initialize-" })
            Assert.DoesNotContain(verb, MachineProfileReader.DiskScript);
    }
}
