namespace PCTool.Core.Framework;

public sealed record ScanProgress(int Index, int Total, string CheckName);

/// <summary>Một phép kiểm tra bị lỗi khi chạy (không làm hỏng cả đợt quét).</summary>
public sealed record CheckFailure(string CheckId, string Message);

public sealed class ScanReport
{
    /// <summary>Các vấn đề tìm thấy, nặng nhất lên đầu.</summary>
    public required IReadOnlyList<Finding> Findings { get; init; }

    /// <summary>Các phép kiểm tra không chạy được. Giao diện nên báo để người dùng biết kết quả chưa đầy đủ.</summary>
    public required IReadOnlyList<CheckFailure> Failures { get; init; }
}

public static class ScanRunner
{
    /// <param name="maxParallel">Số phép kiểm tra chạy cùng lúc. 1 = lần lượt (máy yếu); 2–3 nhanh hơn trên máy khỏe
    /// vì mỗi phép thường phải chờ PowerShell khởi động.</param>
    public static async Task<ScanReport> RunAsync(
        IReadOnlyList<ICheck> checks, IProgress<ScanProgress>? progress, CancellationToken ct, int maxParallel = 1)
    {
        ArgumentNullException.ThrowIfNull(checks);
        if (maxParallel > 1 && checks.Count > 1) return await RunParallelAsync(checks, progress, ct, maxParallel);

        var findings = new List<Finding>();
        var failures = new List<CheckFailure>();

        for (int i = 0; i < checks.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var check = checks[i];
            progress?.Report(new ScanProgress(i, checks.Count, check.Name));
            Logger.Info($"Đang kiểm tra: {check.Name}");

            using var perf = new PCTool.Core.Perf.PerfTimer("Quét: " + check.Name);
            try
            {
                findings.AddRange(await check.RunAsync(ct));
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                perf.Fail();
                throw;
            }
            catch (Exception ex)
            {
                // Một phép kiểm tra lỗi không được làm hỏng cả đợt quét.
                perf.Fail();
                Logger.Error($"Kiểm tra '{check.Name}' bị lỗi: {ex}");
                failures.Add(new CheckFailure(check.Id, ex.Message));
            }
        }

        return Build(findings, failures);
    }

    private static ScanReport Build(List<Finding> findings, List<CheckFailure> failures) => new()
    {
        Findings = findings
            .OrderByDescending(f => f.Severity)
            .ThenBy(f => f.Title, StringComparer.CurrentCulture)
            .ToList(),
        Failures = failures
    };

    private static async Task<ScanReport> RunParallelAsync(
        IReadOnlyList<ICheck> checks, IProgress<ScanProgress>? progress, CancellationToken ct, int maxParallel)
    {
        ct.ThrowIfCancellationRequested();
        var results = new IReadOnlyList<Finding>?[checks.Count];
        var errors = new CheckFailure?[checks.Count];
        using var gate = new SemaphoreSlim(Math.Min(maxParallel, 8));
        int started = 0;

        async Task One(int i)
        {
            await gate.WaitAsync(ct);
            try
            {
                ct.ThrowIfCancellationRequested();
                var check = checks[i];
                progress?.Report(new ScanProgress(Interlocked.Increment(ref started) - 1, checks.Count, check.Name));
                Logger.Info($"Đang kiểm tra: {check.Name}");
                using var perf = new PCTool.Core.Perf.PerfTimer("Quét: " + check.Name);
                try { results[i] = (await Task.Run(() => check.RunAsync(ct), ct)).ToList(); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { perf.Fail(); throw; }
                catch (Exception ex)
                {
                    perf.Fail();
                    Logger.Error($"Kiểm tra '{check.Name}' bị lỗi: {ex}");
                    errors[i] = new CheckFailure(check.Id, ex.Message);
                }
            }
            finally { gate.Release(); }
        }

        await Task.WhenAll(Enumerable.Range(0, checks.Count).Select(One));
        return Build(results.Where(r => r != null).SelectMany(r => r!).ToList(), errors.Where(e => e != null).Select(e => e!).ToList());
    }
}
