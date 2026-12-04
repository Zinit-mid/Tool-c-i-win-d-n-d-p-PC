using PCTool.Core.Framework;
using Velopack;
using Velopack.Sources;

namespace PCTool.Services;

/// <summary>
/// BẢN THỬ: cập nhật bằng Velopack (MIT, github.com/velopack/velopack) — chỉ tải phần thay đổi (delta).
/// Chỉ dùng khi app được cài bằng Setup.exe hoặc Portable.zip của Velopack; chạy file PCTool.exe đơn lẻ thì vẫn dùng UpdateService cũ.
/// Velopack tự kiểm tra mã băm của gói tải về trước khi cài.
/// </summary>
public static class VelopackUpdater
{
    private const string RepoUrl = "https://github.com/Zinit-mid/Tool-c-i-win-d-n-d-p-PC";

    private static readonly Lazy<UpdateManager?> Manager = new(() =>
    {
        try
        {
            var m = new UpdateManager(new GithubSource(RepoUrl, null, false));
            return m.IsInstalled ? m : null;
        }
        catch (Exception ex)
        {
            Logger.Warn("Velopack không khởi tạo được, dùng cách cập nhật cũ: " + ex.Message);
            return null;
        }
    });

    /// <summary>True nếu đang chạy bản cài bằng Velopack.</summary>
    public static bool IsActive => Manager.Value != null;

    public static string Mode => Manager.Value is { IsPortable: true } ? "Velopack (portable)" : "Velopack (đã cài)";

    public static async Task<Velopack.UpdateInfo?> CheckAsync()
    {
        var m = Manager.Value ?? throw new InvalidOperationException("Không chạy bằng Velopack.");
        return await m.CheckForUpdatesAsync();
    }

    public static async Task DownloadAndRestartAsync(Velopack.UpdateInfo info, IProgress<double> progress, CancellationToken ct)
    {
        var m = Manager.Value ?? throw new InvalidOperationException("Không chạy bằng Velopack.");
        bool delta = info.DeltasToTarget is { Length: > 0 };
        Logger.Info($"Velopack: tải bản {info.TargetFullRelease.Version} ({(delta ? $"{info.DeltasToTarget.Length} gói thay đổi" : "gói đầy đủ")})...");
        await m.DownloadUpdatesAsync(info, p => progress.Report(p), ct);
        Logger.Info("Velopack: đã tải xong, khởi động lại để cài.");
        m.ApplyUpdatesAndRestart(info.TargetFullRelease);
    }
}
