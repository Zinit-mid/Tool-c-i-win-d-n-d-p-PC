using PCTool.Core.AppInstaller;
using PCTool.Core.Video;

namespace PCTool.Tests.Perf;

public sealed class VideoProgressTests
{
    [Theory]
    [InlineData("out_time_us=5000000", 10, 50)]
    [InlineData("out_time_ms=2500000", 10, 25)]
    [InlineData("out_time_us=99000000", 10, 99)]
    [InlineData("out_time_us=-100", 10, 0)]
    [InlineData("progress=end", 10, 100)]
    public void Percent_ReadsMicroseconds(string line, double total, int expected) =>
        Assert.Equal(expected, FfmpegProgress.Percent(line, total));

    [Theory]
    [InlineData("out_time_us=N/A", 10)]
    [InlineData("frame=12", 10)]
    [InlineData("out_time_us=5000000", 0)]
    [InlineData("", 10)]
    public void Percent_IgnoresOtherLines(string line, double total) =>
        Assert.Null(FfmpegProgress.Percent(line, total));

    [Fact]
    public void WithProgress_InsertsAfterHideBanner()
    {
        var a = FfmpegProgress.WithProgress(new[] { "-hide_banner", "-n", "-i", "a.mp4", "b.mp4" });
        Assert.Equal(new[] { "-hide_banner", "-progress", "pipe:1", "-nostats", "-n", "-i", "a.mp4", "b.mp4" }, a);
    }

    private const string Json = """
{"streams":[{"codec_name":"h264","codec_type":"video","width":1920,"height":1080,"pix_fmt":"yuv420p","r_frame_rate":"30/1"},
{"codec_name":"aac","codec_type":"audio","sample_rate":"48000","channels":2}],"format":{"duration":"12.500000"}}
""";

    [Fact]
    public void Parse_ReadsDurationAndSignature()
    {
        var i = VideoProbe.Parse(Json)!;
        Assert.Equal(12.5, i.DurationSeconds, 3);
        Assert.Equal("h264 1920x1080 yuv420p 30/1 | aac 48000Hz 2kênh", i.Signature);
    }

    [Theory]
    [InlineData("")]
    [InlineData("không phải json")]
    public void Parse_Bad_IsNull(string s) => Assert.Null(VideoProbe.Parse(s));

    [Fact]
    public void Parse_NoAudio_IsMarked()
    {
        var i = VideoProbe.Parse("""{"streams":[{"codec_type":"video","codec_name":"hevc","width":1,"height":1}],"format":{}}""")!;
        Assert.Contains("không có tiếng", i.Signature);
        Assert.Equal(0, i.DurationSeconds);
    }

    [Fact]
    public void CopyMergeProblem_SameOk_DifferentExplained()
    {
        var a = VideoProbe.Parse(Json);
        var b = VideoProbe.Parse(Json.Replace("1080", "720"));
        Assert.Null(VideoProbe.CopyMergeProblem(new[] { ("1.mp4", a), ("2.mp4", a) }));
        var why = VideoProbe.CopyMergeProblem(new[] { ("1.mp4", a), ("2.mp4", b) });
        Assert.Contains("2.mp4", why);
        Assert.Contains("1920x720", why);
        Assert.Contains("Không đọc được", VideoProbe.CopyMergeProblem(new[] { ("1.mp4", a), ("2.mp4", (VideoStreamInfo?)null) }));
    }

    [Fact]
    public void FindFfprobe_LooksNextToFfmpeg()
    {
        Assert.Equal(Path.Combine(@"C:\ff\bin", "ffprobe.exe"), VideoProbe.FindFfprobe(@"C:\ff\bin\ffmpeg.exe", _ => true));
        Assert.Null(VideoProbe.FindFfprobe(@"C:\ff\bin\ffmpeg.exe", _ => false));
    }

    [Fact]
    public async Task ProcessRunner_StreamsLines()
    {
        var lines = new List<string>();
        var r = await new ProcessRunner().RunAsync("cmd.exe", new[] { "/c", "echo mot&& echo hai" }, 30, l => lines.Add(l.Trim()), CancellationToken.None);
        Assert.Equal(0, r.ExitCode);
        Assert.Contains("mot", lines);
        Assert.Contains("hai", lines);
        Assert.Contains("hai", r.Output);
    }

    private sealed class LineRunner : ILineProcessRunner
    {
        public List<IReadOnlyList<string>> Calls { get; } = new();
        public Task<ProcessResult> RunAsync(string f, IReadOnlyList<string> a, int t, CancellationToken ct)
        { Calls.Add(a); return Task.FromResult(new ProcessResult(0, "", "")); }
        public Task<ProcessResult> RunAsync(string f, IReadOnlyList<string> a, int t, Action<string> on, CancellationToken ct)
        {
            Calls.Add(a);
            foreach (var l in new[] { "frame=1", "out_time_us=1000000", "out_time_us=1000000", "out_time_us=3000000", "progress=end" }) on(l);
            return Task.FromResult(new ProcessResult(0, "", ""));
        }
    }

    private sealed class ListProgress : IProgress<string>
    {
        public List<string> Items { get; } = new();
        public void Report(string value) => Items.Add(value);
    }

    [Fact]
    public async Task Cut_WithLineRunner_ReportsPercentOnce()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pct-vp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var f = Path.Combine(dir, "a.mp4");
            File.WriteAllBytes(f, new byte[10]);
            var run = new LineRunner();
            var prog = new ListProgress();
            await new VideoCutFix(@"C:\f\ffmpeg.exe", f, "0", "4", true, run).ExecuteAsync(prog, CancellationToken.None);
            Assert.Contains("-progress", run.Calls[0]);
            Assert.Equal(new[] { "Đang cắt video...", "Đang cắt video... 25%", "Đang cắt video... 75%", "Đang cắt video... 100%" }, prog.Items);
        }
        finally { Directory.Delete(dir, true); }
    }
}
