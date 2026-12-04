using PCTool.Core.Disk;

namespace PCTool.Tests.Disk;

public sealed class DiskSpeedTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pctool-speed-" + Guid.NewGuid().ToString("N"));
    public DiskSpeedTests() => Directory.CreateDirectory(_root);
    public void Dispose() { try { Directory.Delete(_root, true); } catch (IOException) { } }

    [Fact]
    public void Run_Measures_And_Cleans_Up()
    {
        var folder = DiskSpeedTest.TestFolder(_root);
        var r = DiskSpeedTest.Run(folder, new DiskSpeedOptions(16, 10, 0.2, Unbuffered: false), null, CancellationToken.None);
        Assert.Equal(16L * 1024 * 1024, r.TestedBytes);
        Assert.True(r.SeqWriteMBs > 0 && r.SeqReadMBs > 0 && r.Rand4kReadIops > 0 && r.Rand4kWriteIops > 0);
        Assert.False(Directory.Exists(folder)); // thư mục do PCTool tạo thì xóa luôn
    }

    [Fact]
    public void Run_Keeps_Existing_Folder_And_Deletes_Only_Its_File()
    {
        var keep = Path.Combine(_root, "file-cua-ban.txt");
        File.WriteAllText(keep, "x");
        DiskSpeedTest.Run(_root, new DiskSpeedOptions(16, 10, 0.1, Unbuffered: false), null, CancellationToken.None);
        Assert.True(File.Exists(keep));
        Assert.False(File.Exists(Path.Combine(_root, DiskSpeedTest.FileName)));
    }

    [Fact]
    public void Cancel_Still_Deletes_Temp_File()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var folder = DiskSpeedTest.TestFolder(_root);
        Assert.ThrowsAny<OperationCanceledException>(() => DiskSpeedTest.Run(folder, new DiskSpeedOptions(16, 10, 0.1, Unbuffered: false), null, cts.Token));
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public void Rejects_Bad_Options_And_Low_Space()
    {
        Assert.Throws<ArgumentException>(() => DiskSpeedTest.Run(_root, new DiskSpeedOptions(1), null, CancellationToken.None));
        Assert.Throws<ArgumentException>(() => DiskSpeedTest.Run("tuong-doi", new DiskSpeedOptions(16), null, CancellationToken.None));
        Assert.Throws<InvalidOperationException>(() => DiskSpeedTest.CheckFreeSpace(500L * 1024 * 1024, 256));
        DiskSpeedTest.CheckFreeSpace(2L * 1024 * 1024 * 1024, 256);
    }

    [Fact]
    public void Explain_Classifies_Drives()
    {
        Assert.Contains("NVMe", DiskSpeedTest.Explain(new(3000, 2500, 50, 120, 12000, 30000, 1))[0]);
        Assert.Contains("SATA", DiskSpeedTest.Explain(new(540, 500, 30, 80, 7000, 20000, 1))[0]);
        var hdd = DiskSpeedTest.Explain(new(120, 110, 0.6, 1.2, 150, 300, 1));
        Assert.Contains("HDD", hdd[0]);
        Assert.Contains(hdd, l => l.Contains("SSD sẽ nhanh hơn"));
        Assert.Contains(DiskSpeedTest.Explain(new(500, 40, 30, 1, 1, 1, 1)), l => l.Contains("Ghi chậm hơn đọc"));
    }
}
