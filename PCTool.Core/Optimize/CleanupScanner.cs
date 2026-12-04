using System.IO;
using System.Runtime.InteropServices;
using PCTool.Core.Framework;

namespace PCTool.Core.Optimize;

/// <summary>Một loại rác có thể dọn (thư mục tạm, cache...).</summary>
public sealed class CleanupItem
{
    /// <summary>Mã ổn định cho nhật ký/báo cáo. Rỗng thì dùng tên.</summary>
    public string Id { get; init; } = "";
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required string[] Paths { get; init; }
    public bool IsRecycleBin { get; init; }
    public bool Selected { get; set; } = true;
    public long SizeBytes { get; set; }
    public int FileCount { get; set; }

    public string SizeText => FormatSize(SizeBytes);

    public static string FormatSize(long bytes)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double v = bytes;
        int i = 0;
        while (v >= 1024 && i < units.Length - 1) { v /= 1024; i++; }
        return $"{v:0.#} {units[i]}";
    }
}

public sealed class CleanupResult
{
    public long FreedBytes { get; set; }
    public int DeletedFiles { get; set; }
    public int SkippedFiles { get; set; }
}

public static class CleanupScanner
{
    private static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static string Win => Environment.GetFolderPath(Environment.SpecialFolder.Windows);

    /// <summary>Danh sách loại rác an toàn. Chỉ gồm thư mục tạm/cache, không đụng dữ liệu người dùng.</summary>
    public static List<CleanupItem> BuildItems() => new()
    {
        new CleanupItem
        {
            Id = "temp-user",
            Name = "File tạm của người dùng",
            Description = "%TEMP% của tài khoản hiện tại",
            Paths = new[] { Path.GetTempPath() }
        },
        new CleanupItem
        {
            Id = "temp-windows",
            Name = "File tạm của Windows",
            Description = @"C:\Windows\Temp",
            Paths = new[] { Path.Combine(Win, "Temp") }
        },
        new CleanupItem
        {
            Id = "windows-update-cache",
            Name = "Cache Windows Update đã tải",
            Description = @"SoftwareDistribution\Download (Windows tự tải lại khi cần)",
            Paths = new[] { Path.Combine(Win, "SoftwareDistribution", "Download") }
        },
        new CleanupItem
        {
            Id = "crash-dumps",
            Name = "Báo cáo lỗi / crash dump",
            Description = "WER, Minidump, CrashDumps",
            Paths = new[]
            {
                Path.Combine(Local, "CrashDumps"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Microsoft", "Windows", "WER", "ReportQueue"),
                Path.Combine(Win, "Minidump")
            }
        },
        new CleanupItem
        {
            Id = "thumbnails",
            Name = "Ảnh thu nhỏ (thumbnail cache)",
            Description = "Explorer tự tạo lại",
            Paths = new[] { Path.Combine(Local, "Microsoft", "Windows", "Explorer") },
            // chỉ xóa các file thumbcache_*.db / iconcache_*.db, xử lý trong Clean()
        },
        new CleanupItem
        {
            Id = "chrome-cache",
            Name = "Cache Google Chrome",
            Description = "Không xóa mật khẩu, lịch sử hay cookie",
            Paths = new[]
            {
                Path.Combine(Local, "Google", "Chrome", "User Data", "Default", "Cache"),
                Path.Combine(Local, "Google", "Chrome", "User Data", "Default", "Code Cache"),
                Path.Combine(Local, "Google", "Chrome", "User Data", "Default", "GPUCache")
            }
        },
        new CleanupItem
        {
            Id = "edge-cache",
            Name = "Cache Microsoft Edge",
            Description = "Không xóa mật khẩu, lịch sử hay cookie",
            Paths = new[]
            {
                Path.Combine(Local, "Microsoft", "Edge", "User Data", "Default", "Cache"),
                Path.Combine(Local, "Microsoft", "Edge", "User Data", "Default", "Code Cache"),
                Path.Combine(Local, "Microsoft", "Edge", "User Data", "Default", "GPUCache")
            }
        },
        new CleanupItem
        {
            Id = "recycle-bin",
            Name = "Thùng rác",
            Description = "Toàn bộ thùng rác trên mọi ổ (không thể khôi phục sau khi dọn)",
            Paths = Array.Empty<string>(),
            IsRecycleBin = true,
            Selected = false
        }
    };

    /// <summary>Số file tối đa được liệt kê từng dòng trong nhật ký khi chạy thử một mục.</summary>
    public const int DryRunLogLimit = 20;

    public static void Scan(CleanupItem item, CancellationToken ct)
    {
        long size = 0;
        int count = 0;

        if (item.IsRecycleBin)
        {
            var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
            if (SHQueryRecycleBin(null, ref info) == 0)
            {
                size = info.i64Size;
                count = (int)Math.Min(info.i64NumItems, int.MaxValue);
            }
        }
        else
        {
            // Dung lượng lấy ngay lúc duyệt thư mục, không đọc lại thông tin từng file (đỡ một lần đụng đĩa mỗi file).
            foreach (var file in EnumerateFiles(item, ct))
            {
                try { size += file.Length; count++; }
                catch { /* bỏ qua file không đọc được */ }
            }
        }

        item.SizeBytes = size;
        item.FileCount = count;
    }

    /// <param name="dryRun">true = chỉ ghi log, không xóa gì cả.</param>
    public static CleanupResult Clean(CleanupItem item, bool dryRun, CancellationToken ct)
    {
        var result = new CleanupResult();

        if (item.IsRecycleBin)
        {
            Logger.Info($"{(dryRun ? "[CHẠY THỬ] " : "")}Dọn thùng rác ({item.SizeText})");
            if (!dryRun)
            {
                // NOCONFIRMATION | NOPROGRESSUI | NOSOUND
                var hr = SHEmptyRecycleBin(IntPtr.Zero, null, 0x1 | 0x2 | 0x4);
                if (hr == 0) { result.FreedBytes += item.SizeBytes; result.DeletedFiles += item.FileCount; }
                else Logger.Warn($"Không dọn được thùng rác (mã {hr:X})");
            }
            else
            {
                result.FreedBytes += item.SizeBytes;
                result.DeletedFiles += item.FileCount;
            }
            return result;
        }

        foreach (var info in EnumerateFiles(item, ct))
        {
            ct.ThrowIfCancellationRequested();
            var file = info.FullName;
            try
            {
                long len = info.Length;
                if (dryRun)
                {
                    // Chỉ ghi vài file đầu: ghi từng file (có khi hàng vạn) làm đơ app trên máy yếu.
                    if (result.DeletedFiles < DryRunLogLimit) Logger.Info($"[CHẠY THỬ] Sẽ xóa: {file}");
                }
                else
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                    File.Delete(file);
                }
                result.FreedBytes += len;
                result.DeletedFiles++;
            }
            catch
            {
                // File đang được dùng hoặc không đủ quyền: bỏ qua, không làm gián đoạn.
                result.SkippedFiles++;
            }
        }

        if (dryRun && result.DeletedFiles > DryRunLogLimit)
            Logger.Info($"[CHẠY THỬ] ... và {result.DeletedFiles - DryRunLogLimit} file nữa (không liệt kê hết cho đỡ chậm).");

        if (!dryRun)
        {
            // Dọn thư mục rỗng còn lại (không đụng vào thư mục gốc đã khai báo)
            foreach (var root in item.Paths)
                RemoveEmptyDirs(root, isRoot: true);
        }

        Logger.Info($"{(dryRun ? "[CHẠY THỬ] " : "")}{item.Name}: {result.DeletedFiles} file, {CleanupItem.FormatSize(result.FreedBytes)}, bỏ qua {result.SkippedFiles}");
        return result;
    }

    private static IEnumerable<FileInfo> EnumerateFiles(CleanupItem item, CancellationToken ct)
    {
        bool thumbOnly = item.Name.StartsWith("Ảnh thu nhỏ", StringComparison.Ordinal);

        foreach (var root in item.Paths)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;

            var options = new EnumerationOptions
            {
                RecurseSubdirectories = !thumbOnly,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint // không đi theo symlink/junction
            };

            IEnumerable<FileInfo> files;
            try
            {
                files = new DirectoryInfo(root).EnumerateFiles(thumbOnly ? "*cache_*.db" : "*", options);
            }
            catch { continue; }

            foreach (var f in files)
            {
                ct.ThrowIfCancellationRequested();
                yield return f;
            }
        }
    }

    private static void RemoveEmptyDirs(string dir, bool isRoot)
    {
        try
        {
            if (!Directory.Exists(dir)) return;
            foreach (var sub in Directory.EnumerateDirectories(dir))
            {
                if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0) continue;
                RemoveEmptyDirs(sub, false);
            }
            if (!isRoot && !Directory.EnumerateFileSystemEntries(dir).Any())
                Directory.Delete(dir);
        }
        catch { /* bỏ qua */ }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct SHQUERYRBINFO
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? pszRootPath, uint dwFlags);
}
