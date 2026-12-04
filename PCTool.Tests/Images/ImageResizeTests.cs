using PCTool.Core.Framework;
using PCTool.Core.Images;
using PCTool.Tests.Framework;

namespace PCTool.Tests.Images;

public sealed class ImageResizeTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pctool-img-" + Guid.NewGuid().ToString("N"));
    public ImageResizeTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private sealed class FakeCodec : IImageCodec
    {
        public List<(string Src, string Dst, int W, int H)> Calls { get; } = new();
        public (int Width, int Height) Probe(string path) =>
            path.Contains("hong") ? throw new NotSupportedException("ảnh hỏng") : (4000, 3000);
        public void Write(string src, string dst, int width, int height, ImageOutFormat format, int jpegQuality)
        {
            if (File.Exists(dst)) throw new IOException("đã có");
            File.WriteAllBytes(dst, new byte[10]);
            Calls.Add((src, dst, width, height));
        }
    }

    private static ImageResizeOptions Box(int w, int h) => new(w, h, 0, ImageOutFormat.Jpeg);

    [Theory]
    [InlineData(4000, 3000, 1920, 1920, 1920, 1440)]
    [InlineData(3000, 4000, 1920, 1920, 1440, 1920)]
    [InlineData(800, 600, 1920, 1920, 800, 600)]     // không phóng to
    [InlineData(10000, 10, 1280, 1280, 1280, 1)]     // tối thiểu 1 điểm ảnh
    public void TargetSize_Keeps_Ratio_And_Never_Upscales(int w, int h, int mw, int mh, int ew, int eh) =>
        Assert.Equal((ew, eh), ImageResize.TargetSize(w, h, Box(mw, mh)));

    [Fact]
    public void TargetSize_Percent()
    {
        Assert.Equal((2000, 1500), ImageResize.TargetSize(4000, 3000, new ImageResizeOptions(0, 0, 50, ImageOutFormat.Png)));
        Assert.Throws<ArgumentException>(() => ImageResize.Validate(new ImageResizeOptions(0, 0, 150, ImageOutFormat.Png)));
        Assert.Throws<ArgumentException>(() => ImageResize.Validate(new ImageResizeOptions(5, 5, 0, ImageOutFormat.Png)));
        Assert.Throws<ArgumentException>(() => ImageResize.Validate(new ImageResizeOptions(100, 100, 0, ImageOutFormat.Jpeg, 5)));
    }

    [Fact]
    public void OutputPath_Never_Reuses_A_Name()
    {
        var outDir = Path.Combine(_dir, "out");
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.Combine(outDir, "a.jpg") };
        Assert.Equal(Path.Combine(outDir, "a (1).jpg"), ImageResize.OutputPath(Path.Combine(_dir, "a.png"), outDir, ImageOutFormat.Jpeg, existing.Contains, taken));
        Assert.Equal(Path.Combine(outDir, "a (2).jpg"), ImageResize.OutputPath(Path.Combine(_dir, "sub", "a.jpg"), outDir, ImageOutFormat.Jpeg, existing.Contains, taken));
        Assert.Equal(Path.Combine(outDir, "a.png"), ImageResize.OutputPath(Path.Combine(_dir, "a.bmp"), outDir, ImageOutFormat.Png, existing.Contains, taken));
    }

    [Fact]
    public void Rejects_Bad_Input()
    {
        var codec = new FakeCodec();
        var outDir = Path.Combine(_dir, "out");
        Assert.Throws<ArgumentException>(() => new ImageResizeFix(Array.Empty<string>(), outDir, Box(100, 100), codec));
        Assert.Throws<ArgumentException>(() => new ImageResizeFix(new[] { Path.Combine(_dir, "a.exe") }, outDir, Box(100, 100), codec));
        Assert.Throws<ArgumentException>(() => new ImageResizeFix(new[] { "a.jpg" }, outDir, Box(100, 100), codec));
        Assert.Throws<ArgumentException>(() => new ImageResizeFix(new[] { Path.Combine(_dir, "a.jpg") }, "out", Box(100, 100), codec));
    }

    [Fact]
    public async Task Resizes_Into_New_Folder_Keeps_Originals_And_Skips_Broken()
    {
        var a = Path.Combine(_dir, "a.jpg"); File.WriteAllBytes(a, new byte[100]);
        var b = Path.Combine(_dir, "hong.png"); File.WriteAllBytes(b, new byte[100]);
        var outDir = Path.Combine(_dir, ImageResize.DefaultFolderName);
        var codec = new FakeCodec();
        var fix = new ImageResizeFix(new[] { a, b }, outDir, Box(1920, 1920), codec);
        var res = await new FixExecutor(new FakeRestorePoints()).RunAsync(fix, new FixOptions { DryRun = false, SafeMode = false, CreateRestorePoint = false }, new Progress<string>(), CancellationToken.None);
        Assert.Equal(FixOutcome.Succeeded, res.Outcome);
        Assert.Contains("1 ảnh lỗi", res.Message);
        Assert.Single(codec.Calls);
        Assert.Equal((1920, 1440), (codec.Calls[0].W, codec.Calls[0].H));
        Assert.Equal(Path.Combine(outDir, "a.jpg"), codec.Calls[0].Dst);
        Assert.Equal(100, new FileInfo(a).Length);
    }

    [Fact]
    public async Task DryRun_Writes_Nothing()
    {
        var a = Path.Combine(_dir, "a.jpg"); File.WriteAllBytes(a, new byte[100]);
        var outDir = Path.Combine(_dir, "out");
        var codec = new FakeCodec();
        var res = await new FixExecutor(new FakeRestorePoints()).RunAsync(new ImageResizeFix(new[] { a }, outDir, Box(100, 100), codec),
            new FixOptions { DryRun = true, SafeMode = false }, new Progress<string>(), CancellationToken.None);
        Assert.Equal(FixOutcome.Simulated, res.Outcome);
        Assert.Empty(codec.Calls);
        Assert.False(Directory.Exists(outDir));
    }
}
