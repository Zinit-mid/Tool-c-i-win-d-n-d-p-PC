using System.Diagnostics;
using System.Runtime.InteropServices;
using PCTool.Core.Framework;

namespace PCTool.Core.Stubborn;

/// <summary>Loại chương trình đang giữ file, theo Restart Manager của Windows (RM_APP_TYPE).</summary>
public enum LockerKind
{
    Unknown = 0,
    MainWindow = 1,
    OtherWindow = 2,
    Service = 3,
    Explorer = 4,
    Console = 5,
    Critical = 1000
}

/// <summary>Một chương trình đang giữ (mở) file. StartTimeUtc dùng để chắc chắn đúng tiến trình, tránh số PID bị dùng lại.</summary>
public sealed record FileLocker(int ProcessId, string AppName, string ServiceName, LockerKind Kind, DateTime StartTimeUtc)
{
    public string KindText => Kind switch
    {
        LockerKind.MainWindow or LockerKind.OtherWindow => "Ứng dụng có cửa sổ",
        LockerKind.Console => "Cửa sổ dòng lệnh",
        LockerKind.Service => "Dịch vụ Windows",
        LockerKind.Explorer => "File Explorer",
        LockerKind.Critical => "Thành phần hệ thống",
        _ => "Không rõ"
    };

    public string Display => $"{AppName} (PID {ProcessId}) – {KindText}";
}

public sealed record FileLockScan(IReadOnlyList<FileLocker> Lockers, int FilesChecked, bool Truncated);

/// <summary>
/// Tìm chương trình đang giữ file/thư mục bằng Restart Manager (rstrtmgr.dll, có sẵn trong Windows).
/// Ý tưởng học từ File Locksmith của Microsoft PowerToys (MIT); code tự viết, không chép.
/// Chỉ ĐỌC, không đóng hay đổi gì.
/// </summary>
public static class FileLockers
{
    /// <summary>Thư mục lớn chỉ kiểm tra tối đa chừng này file để không treo máy yếu.</summary>
    public const int MaxFiles = 5000;
    private const int Chunk = 500;

    public static FileLockScan Find(string path, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
            throw new ArgumentException("Hãy chọn đường dẫn đầy đủ.", nameof(path));
        path = path.TrimEnd('\\');

        var files = new List<string>();
        bool truncated = false;
        if (File.Exists(path)) files.Add(path);
        else if (Directory.Exists(path))
        {
            var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var f in Directory.EnumerateFiles(path, "*", opts))
            {
                ct.ThrowIfCancellationRequested();
                if (files.Count >= MaxFiles) { truncated = true; break; }
                files.Add(f);
            }
        }
        else throw new ArgumentException("Không thấy file/thư mục này.", nameof(path));

        return new FileLockScan(files.Count == 0 ? Array.Empty<FileLocker>() : Query(files, ct), files.Count, truncated);
    }

    private static IReadOnlyList<FileLocker> Query(List<string> files, CancellationToken ct)
    {
        var key = new char[SessionKeyLength + 1];
        int err = RmStartSession(out uint session, 0, key);
        if (err != 0) throw new InvalidOperationException($"Không mở được Restart Manager (mã {err}).");
        try
        {
            for (int i = 0; i < files.Count; i += Chunk)
            {
                ct.ThrowIfCancellationRequested();
                var part = files.GetRange(i, Math.Min(Chunk, files.Count - i)).ToArray();
                err = RmRegisterResources(session, (uint)part.Length, part, 0, null, 0, null);
                if (err != 0) throw new InvalidOperationException($"Restart Manager không nhận danh sách file (mã {err}).");
            }

            uint needed = 0, count = 0, reasons = 0;
            RmProcessInfo[] buf = Array.Empty<RmProcessInfo>();
            for (int attempt = 0; attempt < 5; attempt++)
            {
                err = RmGetList(session, out needed, ref count, buf, ref reasons);
                if (err == 0) break;
                if (err != ErrorMoreData) throw new InvalidOperationException($"Restart Manager báo lỗi (mã {err}).");
                buf = new RmProcessInfo[needed + 4];
                count = (uint)buf.Length;
            }
            if (err != 0) throw new InvalidOperationException("Danh sách chương trình thay đổi liên tục, hãy thử lại.");

            var list = new List<FileLocker>();
            for (int i = 0; i < count; i++)
            {
                var p = buf[i];
                long ft = ((long)p.Process.StartTime.High << 32) | p.Process.StartTime.Low;
                var start = ft > 0 ? DateTime.FromFileTimeUtc(ft) : DateTime.MinValue;
                var kind = Enum.IsDefined(typeof(LockerKind), p.ApplicationType) ? (LockerKind)p.ApplicationType : LockerKind.Unknown;
                list.Add(new FileLocker(p.Process.ProcessId, p.AppName ?? "", p.ServiceShortName ?? "", kind, start));
            }
            return list.GroupBy(l => l.ProcessId).Select(g => g.First()).OrderBy(l => l.AppName, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        finally { RmEndSession(session); }
    }

    private const int SessionKeyLength = 32;
    private const int ErrorMoreData = 234;

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime { public uint Low; public uint High; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RmUniqueProcess { public int ProcessId; public FileTime StartTime; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RmProcessInfo
    {
        public RmUniqueProcess Process;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string AppName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string ServiceShortName;
        public int ApplicationType;
        public uint AppStatus;
        public uint TsSessionId;
        [MarshalAs(UnmanagedType.Bool)] public bool Restartable;
    }

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmStartSession(out uint pSessionHandle, int dwSessionFlags, char[] strSessionKey);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmEndSession(uint pSessionHandle);

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmRegisterResources(uint pSessionHandle, uint nFiles, string[] rgsFilenames,
        uint nApplications, RmUniqueProcess[]? rgApplications, uint nServices, string[]? rgsServiceNames);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmGetList(uint dwSessionHandle, out uint pnProcInfoNeeded, ref uint pnProcInfo,
        [In, Out] RmProcessInfo[] rgAffectedApps, ref uint lpdwRebootReasons);
}

/// <summary>Luật: chương trình nào PCTool được phép đề nghị đóng. Không đụng dịch vụ, hệ thống, Explorer, chính PCTool.</summary>
public static class LockerPolicy
{
    private static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Registry", "Idle", "smss", "csrss", "wininit", "winlogon", "services", "lsass", "lsaiso", "svchost",
        "dwm", "fontdrvhost", "sihost", "ctfmon", "audiodg", "MsMpEng", "NisSrv", "SecurityHealthService", "explorer",
        "spoolsv", "SearchIndexer", "TrustedInstaller", "TiWorker", "conhost", "RuntimeBroker", "StartMenuExperienceHost"
    };

    public static bool CanClose(FileLocker l, string? processName, int selfPid, out string reason)
    {
        reason = "";
        if (l.ProcessId <= 4) { reason = "Đây là tiến trình của hệ thống."; return false; }
        if (l.ProcessId == selfPid) { reason = "Đây chính là PCTool. Hãy đóng màn hình đang mở file đó trong PCTool."; return false; }
        switch (l.Kind)
        {
            case LockerKind.Critical: reason = "Thành phần quan trọng của Windows, không được đóng. Hãy khởi động lại máy rồi thử lại."; return false;
            case LockerKind.Service: reason = $"Dịch vụ Windows ({l.ServiceName}). PCTool không tắt dịch vụ. Hãy khởi động lại máy rồi thử lại."; return false;
            case LockerKind.Explorer: reason = "File Explorer đang giữ file (thường do cửa sổ thư mục hoặc ảnh xem trước). Đóng các cửa sổ thư mục rồi thử lại."; return false;
        }
        if (processName != null && Protected.Contains(processName)) { reason = $"{processName} là thành phần của Windows, không được đóng."; return false; }
        return true;
    }
}

/// <summary>Cách thao tác với tiến trình. Bản thật dùng System.Diagnostics.Process; bài test dùng bản giả.</summary>
public interface IProcessOps
{
    /// <summary>Tên tiến trình (không có .exe) nếu PID còn chạy VÀ đúng thời điểm khởi động; null nếu đã thoát hoặc PID đã bị chương trình khác dùng lại.</summary>
    string? NameIfSame(int pid, DateTime startTimeUtc);
    /// <summary>Đề nghị đóng như bấm nút X. Trả false nếu chương trình không có cửa sổ để nhận yêu cầu.</summary>
    bool RequestClose(int pid);
    void Kill(int pid);
    Task<bool> WaitExitAsync(int pid, TimeSpan timeout, CancellationToken ct);
}

public sealed class SystemProcessOps : IProcessOps
{
    public string? NameIfSame(int pid, DateTime startTimeUtc)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            if (p.HasExited) return null;
            if (startTimeUtc != DateTime.MinValue && Math.Abs((p.StartTime.ToUniversalTime() - startTimeUtc).TotalSeconds) > 2) return null;
            return p.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return null; }
    }

    public bool RequestClose(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return p.CloseMainWindow(); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return false; }
    }

    public void Kill(int pid)
    {
        using var p = Process.GetProcessById(pid);
        p.Kill(entireProcessTree: false);
    }

    public async Task<bool> WaitExitAsync(int pid, TimeSpan timeout, CancellationToken ct)
    {
        Process p;
        try { p = Process.GetProcessById(pid); }
        catch (ArgumentException) { return true; }
        using (p)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout);
            try { await p.WaitForExitAsync(cts.Token); return true; }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return p.HasExited; }
        }
    }
}

/// <summary>
/// Đóng chương trình đang giữ file. Mặc định đề nghị đóng như bấm nút X (chương trình có thể hỏi lưu).
/// Buộc tắt (force) chỉ dùng khi đóng bình thường không được: phần chưa lưu trong chương trình đó sẽ MẤT.
/// </summary>
public sealed class CloseLockerFix : IFix
{
    private readonly FileLocker _locker;
    private readonly bool _force;
    private readonly IProcessOps _ops;
    private readonly TimeSpan _wait;

    public CloseLockerFix(FileLocker locker, bool force, IProcessOps? ops = null, TimeSpan? wait = null)
    {
        _ops = ops ?? new SystemProcessOps();
        var name = _ops.NameIfSame(locker.ProcessId, locker.StartTimeUtc);
        if (name == null) throw new ArgumentException($"{locker.AppName} đã đóng rồi. Bấm Tìm lại để xem.", nameof(locker));
        if (!LockerPolicy.CanClose(locker, name, Environment.ProcessId, out var why)) throw new ArgumentException(why, nameof(locker));
        _locker = locker;
        _force = force;
        _wait = wait ?? TimeSpan.FromSeconds(10);
    }

    public string Title => (_force ? "Buộc tắt " : "Đóng ") + _locker.AppName;
    public IReadOnlyList<string> Actions => _force
        ? new[]
        {
            $"BUỘC TẮT {_locker.AppName} (PID {_locker.ProcessId}) ngay lập tức",
            "Những gì chưa lưu trong chương trình đó sẽ MẤT. Chỉ dùng khi bấm Đóng app không được",
            "Không đụng dịch vụ hay thành phần của Windows"
        }
        : new[]
        {
            $"Đề nghị {_locker.AppName} (PID {_locker.ProcessId}) tự đóng, giống như bấm nút X",
            "Chương trình có thể hỏi bạn lưu file; hãy trả lời trong cửa sổ của nó",
            "Không buộc tắt, không mất dữ liệu"
        };
    public bool RequiresRestorePoint => false;
    public bool IsUndoable => false;

    public async Task<FixResult> ExecuteAsync(IProgress<string> progress, CancellationToken ct)
    {
        if (_ops.NameIfSame(_locker.ProcessId, _locker.StartTimeUtc) == null)
            return FixResult.Succeeded($"{_locker.AppName} đã đóng từ trước.");
        if (_force)
        {
            progress.Report($"Đang buộc tắt {_locker.AppName}...");
            try { _ops.Kill(_locker.ProcessId); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException)
            { return FixResult.Failed($"Không tắt được {_locker.AppName}: {ex.Message}"); }
        }
        else
        {
            progress.Report($"Đang đề nghị {_locker.AppName} tự đóng...");
            if (!_ops.RequestClose(_locker.ProcessId))
                return FixResult.Failed($"{_locker.AppName} không có cửa sổ để nhận yêu cầu đóng. Hãy tự đóng nó, hoặc bấm Buộc tắt nếu chắc chắn không cần lưu gì.");
        }
        if (await _ops.WaitExitAsync(_locker.ProcessId, _wait, ct))
            return FixResult.Succeeded($"Đã đóng {_locker.AppName}. Bây giờ thử xóa/di chuyển lại file.");
        return FixResult.Failed(_force
            ? $"{_locker.AppName} vẫn chưa tắt."
            : $"{_locker.AppName} chưa đóng (có thể đang hỏi lưu file). Hãy mở cửa sổ của nó để trả lời, hoặc bấm Buộc tắt.");
    }

    public Task<bool> VerifyAsync(CancellationToken ct) =>
        Task.FromResult(_ops.NameIfSame(_locker.ProcessId, _locker.StartTimeUtc) == null);
}
