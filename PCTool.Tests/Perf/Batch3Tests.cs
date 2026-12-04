using System.Diagnostics;
using PCTool.Core.AppInstaller;
using PCTool.Core.Ocr;
using PCTool.Core.Pdf;
using PCTool.Core.Perf;
using PCTool.Core.Video;

namespace PCTool.Tests.Perf;

public sealed class ChildProcessPolicyTests
{
    [Theory]
    [InlineData(17763, false)]
    [InlineData(19041, true)]
    [InlineData(22631, true)]
    public void EcoQoS_OnlyOnWindows10_2004OrNewer(int build, bool expected) =>
        Assert.Equal(expected, ChildProcessPolicy.EcoQoSSupported(build));

    [Fact]
    public void Apply_WhenOff_LeavesPriorityAlone_WhenOn_SetsBelowNormal()
    {
        var psi = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true };
        using var p = Process.Start(psi)!;
        try
        {
            ChildProcessPolicy.Apply(p);   // mặc định tắt
            Assert.NotEqual(ProcessPriorityClass.BelowNormal, p.PriorityClass);

            ChildProcessPolicy.LowPriority = true;
            ChildProcessPolicy.Apply(p);
            Assert.Equal(ProcessPriorityClass.BelowNormal, p.PriorityClass);
        }
        finally
        {
            ChildProcessPolicy.LowPriority = false;
            try { p.Kill(); } catch (InvalidOperationException) { }
        }
    }

    [Fact]
    public void Apply_OnExitedProcess_DoesNotThrow()
    {
        var psi = new ProcessStartInfo("cmd.exe", "/c exit 0") { UseShellExecute = false, CreateNoWindow = true };
        using var p = Process.Start(psi)!;
        p.WaitForExit();
        ChildProcessPolicy.LowPriority = true;
        try { ChildProcessPolicy.Apply(p); }
        finally { ChildProcessPolicy.LowPriority = false; }
    }

    [Fact]
    public void BackgroundIoScope_EnterAndLeave_DoesNotThrow()
    {
        using (BackgroundIoScope.Enter(true)) { }
        using (BackgroundIoScope.Enter(false)) { }
    }

    [Fact]
    public async Task ProcessRunner_PassesExtraEnvironment()
    {
        var r = await new ProcessRunner(new Dictionary<string, string> { ["PCTOOL_THU"] = "xin-chao" })
            .RunAsync("cmd.exe", new[] { "/c", "echo %PCTOOL_THU%" }, 30, CancellationToken.None);
        Assert.Equal(0, r.ExitCode);
        Assert.Contains("xin-chao", r.Output);
    }
}

public sealed class VideoEncoderTests
{
    private sealed class Runner : IProcessRunner
    {
        public Func<IReadOnlyList<string>, int> Exit { get; set; } = _ => 0;
        public List<IReadOnlyList<string>> Calls { get; } = new();
        public Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> args, int timeoutSeconds, CancellationToken ct)
        {
            lock (Calls) Calls.Add(args);
            int code = Exit(args);
            return Task.FromResult(new ProcessResult(code, "", code == 0 ? "" : "boom"));
        }
    }

    [Fact]
    public void Software_DefaultMatchesOldArgs_AndAddsThreads()
    {
        Assert.Equal(new[] { "-c:v", "libx264", "-crf", "20", "-preset", "veryfast" }, VideoEncoder.Software().VideoArgs);
        Assert.Equal(new[] { "-c:v", "libx264", "-crf", "20", "-preset", "veryfast", "-threads", "3" }, VideoEncoder.Software(3).VideoArgs);
        Assert.False(VideoEncoder.Software().Hardware);
    }

    [Fact]
    public async Task Probe_PicksFirstWorkingHardware_AndCaches()
    {
        VideoEncoderProbe.ClearCache();
        var exe = @"C:\thu\" + Guid.NewGuid().ToString("N") + @"\ffmpeg.exe";
        var run = new Runner { Exit = a => a.Contains("h264_qsv") ? 0 : 1 };
        var e = await VideoEncoderProbe.FindHardwareAsync(run, exe, CancellationToken.None);
        Assert.Equal("h264_qsv", e!.Name);
        Assert.Equal(2, run.Calls.Count);   // thử nvenc (lỗi) rồi qsv (được)
        Assert.All(run.Calls, a => Assert.Contains("null", a));   // không ghi file nào
        await VideoEncoderProbe.FindHardwareAsync(run, exe, CancellationToken.None);
        Assert.Equal(2, run.Calls.Count);   // lần sau dùng kết quả nhớ
    }

    [Fact]
    public async Task Pick_NoHardware_FallsBackToCpuThreads()
    {
        var exe = @"C:\thu\" + Guid.NewGuid().ToString("N") + @"\ffmpeg.exe";
        var e = await VideoEncoderProbe.PickAsync(new Runner { Exit = _ => 1 }, exe, 3, CancellationToken.None);
        Assert.Equal("libx264", e.Name);
        Assert.Contains("3", e.VideoArgs);
    }

    private static string TempVideo(out string dir)
    {
        dir = Path.Combine(Path.GetTempPath(), "pct-v-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var f = Path.Combine(dir, "a.mp4");
        File.WriteAllBytes(f, new byte[100]);
        return f;
    }

    [Fact]
    public async Task Cut_HardwareFails_RetriesWithCpu()
    {
        var f = TempVideo(out var dir);
        try
        {
            var hw = VideoEncoder.HardwareCandidates[0];
            var run = new Runner { Exit = a => a.Contains(hw.Name) ? 1 : 0 };
            var fix = new VideoCutFix(@"C:\f\ffmpeg.exe", f, "0", "5", false, run, hw, 2);
            Assert.Contains(hw.Name, fix.BuildArgs());
            var res = await fix.ExecuteAsync(new Progress<string>(), CancellationToken.None);
            Assert.True(res.IsSuccess);
            Assert.Equal(2, run.Calls.Count);
            Assert.Contains("libx264", run.Calls[1]);
            Assert.Contains("-threads", run.Calls[1]);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task Merge_Reencode_UsesEncoder_AndLosslessIgnoresIt()
    {
        var f = TempVideo(out var dir);
        var g = Path.Combine(dir, "b.mp4");
        File.WriteAllBytes(g, new byte[100]);
        try
        {
            var hw = VideoEncoder.HardwareCandidates[1];
            var fix = new VideoMergeFix("ffmpeg.exe", new[] { f, g }, false, new Runner(), hw);
            Assert.Contains(hw.Name, fix.BuildReencodeArgs());
            Assert.Contains("aac", fix.BuildReencodeArgs());

            var run = new Runner();
            var copy = new VideoMergeFix("ffmpeg.exe", new[] { f, g }, true, run, hw);
            await copy.ExecuteAsync(new Progress<string>(), CancellationToken.None);
            Assert.DoesNotContain(hw.Name, run.Calls[0]);
            Assert.Contains("copy", run.Calls[0]);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Cut_Lossless_NeverReencodes()
    {
        var f = TempVideo(out var dir);
        try
        {
            var fix = new VideoCutFix(@"C:\f\ffmpeg.exe", f, "0", "5", true, new Runner(), VideoEncoder.HardwareCandidates[0]);
            Assert.DoesNotContain("h264_nvenc", fix.BuildArgs());
        }
        finally { Directory.Delete(dir, true); }
    }
}

public sealed class OcrAndPdfLowEndTests
{
    [Fact]
    public void Tesseract_LowEnd_LimitsThreads()
    {
        Assert.Equal("1", TesseractInfo.ThreadEnvironment(true)!["OMP_THREAD_LIMIT"]);
        Assert.Null(TesseractInfo.ThreadEnvironment(false));
    }

    [Fact]
    public void Pdf_IsLarge_FalseForSmallOrMissing()
    {
        var f = Path.GetTempFileName();
        try
        {
            Assert.False(PdfOps.IsLarge(f));
            Assert.False(PdfOps.IsLarge(f + ".khong-co"));
        }
        finally { File.Delete(f); }
    }
}
