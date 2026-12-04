using System.Diagnostics;
using System.Text;

namespace PCTool.Core.AppInstaller;

public sealed record ProcessResult(int ExitCode, string Output, string Error);

/// <summary>Chạy một chương trình với danh sách tham số RIÊNG TỪNG CÁI (không ghép chuỗi lệnh, không qua shell).</summary>
public interface IProcessRunner
{
    Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> args, int timeoutSeconds, CancellationToken ct);
}

/// <summary>Chạy chương trình và nhận từng dòng đầu ra chuẩn ngay khi có (để báo tiến độ, ví dụ FFmpeg -progress).</summary>
public interface ILineProcessRunner : IProcessRunner
{
    Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> args, int timeoutSeconds, Action<string> onOutputLine, CancellationToken ct);
}

public sealed class ProcessRunner : ILineProcessRunner
{
    private readonly IReadOnlyDictionary<string, string>? _env;

    /// <param name="environment">Biến môi trường thêm cho tiến trình con (ví dụ giới hạn số luồng của Tesseract).</param>
    public ProcessRunner(IReadOnlyDictionary<string, string>? environment = null) => _env = environment;

    public Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> args, int timeoutSeconds, CancellationToken ct) =>
        RunCoreAsync(fileName, args, timeoutSeconds, null, ct);

    public Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> args, int timeoutSeconds, Action<string> onOutputLine, CancellationToken ct) =>
        RunCoreAsync(fileName, args, timeoutSeconds, onOutputLine ?? throw new ArgumentNullException(nameof(onOutputLine)), ct);

    private async Task<ProcessResult> RunCoreAsync(string fileName, IReadOnlyList<string> args, int timeoutSeconds, Action<string>? onLine, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        if (_env != null) foreach (var (k, v) in _env) psi.Environment[k] = v;

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException($"Không khởi động được {fileName}.");
        PCTool.Core.Perf.ChildProcessPolicy.Apply(process);

        var outTask = onLine == null ? process.StandardOutput.ReadToEndAsync() : ReadLinesAsync(process.StandardOutput, onLine);
        var errTask = process.StandardError.ReadToEndAsync();

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        try
        {
            await process.WaitForExitAsync(linked.Token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            if (ct.IsCancellationRequested) throw;
            return new ProcessResult(-1, "", $"Quá thời gian chờ ({timeoutSeconds} giây).");
        }

        return new ProcessResult(process.ExitCode, await outTask, await errTask);
    }

    private static async Task<string> ReadLinesAsync(StreamReader reader, Action<string> onLine)
    {
        var sb = new StringBuilder();
        string? line;
        while ((line = await reader.ReadLineAsync()) != null)
        {
            if (sb.Length < 200_000) sb.AppendLine(line);   // giữ phần đầu cho thông báo lỗi, không phình RAM
            try { onLine(line); } catch (Exception) { /* lỗi khi báo tiến độ không được làm hỏng việc đang chạy */ }
        }
        return sb.ToString();
    }
}
