using PCTool.Core.Framework;
using PCTool.Core.Optimize;
using PCTool.Core.Windows;
using PCTool.Tests.Framework;

namespace PCTool.Tests.Perf;

public sealed class ScriptBatchTests
{
    private const string MemJson = """{"totalKb":100,"freeKb":5,"cpu":10,"top":[]}""";

    private static string Section(int i, string body) => $"{ScriptBatch.BeginMark}{i}###\r\n{body}\r\n{ScriptBatch.EndMark}{i}###\r\n";

    [Fact]
    public void Wrap_KeepsOrderIdsAndNonScriptChecks()
    {
        var other = new FakeCheck("khac", () => Array.Empty<Finding>());
        var list = ScriptBatch.Wrap(new ICheck[] { new MemoryCheck(), other, new StartupCheck() });
        Assert.Equal(new[] { "slow.memory", "khac", new StartupCheck().Id }, list.Select(c => c.Id));
        Assert.Same(other, list[1]);
        Assert.IsNotType<MemoryCheck>(list[0]);
    }

    [Fact]
    public void Wrap_SingleScriptCheck_IsUnchanged()
    {
        var checks = new ICheck[] { new MemoryCheck(), new FakeCheck("x", () => Array.Empty<Finding>()) };
        Assert.Same(checks, ScriptBatch.Wrap(checks));
    }

    [Fact]
    public async Task Batch_RunsPowerShellOnce_AndSplitsResults()
    {
        int calls = 0;
        string? script = null;
        ScriptRunner run = (s, ct) =>
        {
            Interlocked.Increment(ref calls);
            script = s;
            return Task.FromResult(new PowerShellResult(0, "rác trước\r\n" + Section(0, MemJson) + Section(1, """{"items":[]}"""), ""));
        };
        var checks = ScriptBatch.Wrap(new ICheck[] { new MemoryCheck(), new StartupCheck() }, run);

        var report = await ScanRunner.RunAsync(checks, null, CancellationToken.None);

        Assert.Equal(1, calls);
        Assert.Contains(MemoryCheck.ScriptText.Trim(), script);
        Assert.Contains(StartupCheck.ScriptText.Trim(), script);
        Assert.Contains(report.Findings, f => f.Id == "memory.critical");
        Assert.Empty(report.Failures);
    }

    [Fact]
    public async Task MissingSection_FailsOnlyThatCheck()
    {
        ScriptRunner run = (s, ct) => Task.FromResult(new PowerShellResult(0, Section(0, MemJson) + $"{ScriptBatch.BeginMark}1###\r\n{{\"items\":", ""));
        var checks = ScriptBatch.Wrap(new ICheck[] { new MemoryCheck(), new StartupCheck() }, run);

        var report = await ScanRunner.RunAsync(checks, null, CancellationToken.None, maxParallel: 2);

        Assert.Contains(report.Findings, f => f.Id == "memory.critical");
        Assert.Equal(new StartupCheck().Id, Assert.Single(report.Failures).CheckId);
    }

    [Fact]
    public void BuildScript_WrapsEachScriptWithMarkers_AndNoExit()
    {
        var s = ScriptBatch.BuildScript(new[] { "Get-Date", "Get-Host" });
        Assert.Contains(ScriptBatch.BeginMark + "0###", s);
        Assert.Contains(ScriptBatch.EndMark + "1###", s);
        Assert.True(s.IndexOf("Get-Date", StringComparison.Ordinal) < s.IndexOf(ScriptBatch.EndMark + "0###", StringComparison.Ordinal));
        Assert.DoesNotContain("exit", s, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BatchedScripts_DoNotUseExit()
    {
        // "exit" trong một script sẽ dừng cả lần chạy chung, làm các phép sau mất kết quả.
        foreach (var t in new[] { MemoryCheck.ScriptText, StartupCheck.ScriptText })
            Assert.DoesNotMatch(@"(?im)^\s*exit\b", t);
    }

    [Fact]
    public void Split_IgnoresMismatchedMarkers()
    {
        var parts = ScriptBatch.Split(Section(0, "a") + $"{ScriptBatch.BeginMark}1###\nb\n{ScriptBatch.EndMark}2###\n" + Section(3, "c"));
        Assert.Equal("a", parts[0]);
        Assert.False(parts.ContainsKey(1));
        Assert.False(parts.ContainsKey(2));
        Assert.Equal("c", parts[3]);
    }
}
