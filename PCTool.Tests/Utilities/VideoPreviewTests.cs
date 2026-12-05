using PCTool.Core.AppInstaller;
using PCTool.Core.Video;
using Xunit;

namespace PCTool.Tests.Utilities;

public class VideoPreviewTests
{
    private sealed class PreviewRunner : IProcessRunner
    {
        public List<IReadOnlyList<string>> Calls { get; } = new();
        public int Exit { get; set; }
        public Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> args, int timeoutSeconds, CancellationToken ct)
        {
            Calls.Add(args);
            if (Exit == 0) File.WriteAllBytes(args[^1], new byte[10]);
            return Task.FromResult(new ProcessResult(Exit, "", Exit == 0 ? "" : "boom"));
        }
    }

    private static string TempDir()
    {
        var d = Path.Combine(Path.GetTempPath(), "pctp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        return d;
    }

    [Theory]
    [InlineData(0, "00:00:00")]
    [InlineData(90, "00:01:30")]
    [InlineData(3723.5, "01:02:03.500")]
    [InlineData(59.9996, "00:01:00")]
    [InlineData(-3, "00:00:00")]
    [InlineData(12.04, "00:00:12.040")]
    public void FormatClock_Dung(double sec, string expected) => Assert.Equal(expected, VideoPreview.FormatClock(sec));

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(3723.5)]
    [InlineData(12.04)]
    [InlineData(4000.123)]
    public void FormatClock_DocLaiDuoc(double sec)
    {
        Assert.Null(VideoInfo.TryParseTime(VideoPreview.FormatClock(sec), out var back));
        Assert.Equal(sec, back, 3);
    }

    [Theory]
    [InlineData(10, -5, 100, 5)]
    [InlineData(2, -5, 100, 0)]
    [InlineData(98, 5, 100, 100)]
    [InlineData(98, 5, 0, 103)]   // chưa biết độ dài: không chặn trên
    public void Seek_TrongKhoang(double pos, double delta, double dur, double expected) =>
        Assert.Equal(expected, VideoPreview.Seek(pos, delta, dur), 6);

    [Fact]
    public void Mark_DatDau_GiuCuoi()
    {
        var (s, e) = VideoPreview.Mark(true, 10, 0, 60, 120);
        Assert.Equal(10, s); Assert.Equal(60, e);
    }

    [Fact]
    public void Mark_DatDauSauCuoi_DayCuoiRaHetVideo()
    {
        var (s, e) = VideoPreview.Mark(true, 80, 0, 60, 120);
        Assert.Equal(80, s); Assert.Equal(120, e);
    }

    [Fact]
    public void Mark_DatCuoiTruocDau_DauVe0()
    {
        var (s, e) = VideoPreview.Mark(false, 20, 30, 60, 120);
        Assert.Equal(0, s); Assert.Equal(20, e);
    }

    [Fact]
    public void Mark_ViTriVuotDoDai_BiChan()
    {
        var (s, e) = VideoPreview.Mark(false, 500, 10, 60, 120);
        Assert.Equal(10, s); Assert.Equal(120, e);
    }

    [Fact]
    public void PreviewPath_TrongThuMucTam_DoiKhiFileDoi()
    {
        var root = TempDir();
        var t = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var a = VideoPreview.PreviewPath(@"C:\v\a.mkv", 100, t, root);
        Assert.StartsWith(Path.Combine(root, "PCTool", "preview"), a);
        Assert.EndsWith(".mp4", a);
        Assert.Equal(a, VideoPreview.PreviewPath(@"C:\v\a.mkv", 100, t, root));
        Assert.NotEqual(a, VideoPreview.PreviewPath(@"C:\v\a.mkv", 101, t, root));
        Assert.NotEqual(a, VideoPreview.PreviewPath(@"C:\v\a.mkv", 100, t.AddSeconds(1), root));
        Assert.NotEqual(a, VideoPreview.PreviewPath(@"C:\v\b.mkv", 100, t, root));
    }

    [Fact]
    public void BuildPreviewArgs_FileGocChiLaDauVao_KetQuaCuoi()
    {
        var args = VideoPreview.BuildPreviewArgs("in.avi", "out.mp4", 2);
        Assert.Equal("-i", args[args.ToList().IndexOf(Path.GetFullPath("in.avi")) - 1]);
        Assert.Equal("out.mp4", args[^1]);
        Assert.Contains("libx264", args);
        Assert.Contains("0:a:0?", args);   // video không có tiếng vẫn tạo được
        Assert.Equal("2", args[args.ToList().IndexOf("-threads") + 1]);
        Assert.DoesNotContain("-threads", VideoPreview.BuildPreviewArgs("in.avi", "out.mp4"));
    }

    [Fact]
    public async Task CreateAsync_TaoMoi_RoiDungLai()
    {
        var root = TempDir();
        var src = Path.Combine(root, "phim.avi");
        File.WriteAllText(src, "x");
        var old = Path.Combine(VideoPreview.PreviewDir(root), "xem-truoc-cu.mp4");
        Directory.CreateDirectory(Path.GetDirectoryName(old)!);
        File.WriteAllText(old, "cu");
        var r = new PreviewRunner();

        var p1 = await VideoPreview.CreateAsync(r, "ffmpeg.exe", src, 0, 0, new Progress<string>(), CancellationToken.None, root);
        Assert.True(File.Exists(p1));
        Assert.False(File.Exists(old));   // bản xem trước cũ được dọn
        Assert.Single(r.Calls);
        Assert.Equal("x", File.ReadAllText(src));   // file gốc không đổi

        var p2 = await VideoPreview.CreateAsync(r, "ffmpeg.exe", src, 0, 0, new Progress<string>(), CancellationToken.None, root);
        Assert.Equal(p1, p2);
        Assert.Single(r.Calls);   // dùng lại, không chạy FFmpeg lần nữa
    }

    [Fact]
    public async Task CreateAsync_FfmpegLoi_NemLoi_KhongDeFileDo()
    {
        var root = TempDir();
        var src = Path.Combine(root, "phim.flv");
        File.WriteAllText(src, "x");
        var r = new PreviewRunner { Exit = 1 };
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            VideoPreview.CreateAsync(r, "ffmpeg.exe", src, 0, 0, new Progress<string>(), CancellationToken.None, root));
        Assert.Contains("bản xem trước", ex.Message);
        Assert.Empty(Directory.GetFiles(VideoPreview.PreviewDir(root)));
    }

    [Fact]
    public async Task CreateAsync_KhongPhaiVideo_NemLoi()
    {
        var root = TempDir();
        var src = Path.Combine(root, "a.txt");
        File.WriteAllText(src, "x");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            VideoPreview.CreateAsync(new PreviewRunner(), "ffmpeg.exe", src, 0, 0, new Progress<string>(), CancellationToken.None, root));
    }
}
