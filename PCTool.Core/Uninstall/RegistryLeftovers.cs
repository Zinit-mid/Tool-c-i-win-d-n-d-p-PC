using System.Text.RegularExpressions;
using PCTool.Core.AppInstaller;
using PCTool.Core.Framework;

namespace PCTool.Core.Uninstall;

public enum LeftoverConfidence { High, Medium }

/// <summary>Một khóa Registry còn sót. Path dạng "HKCU\Software\Hãng\App". Orphan = mục gỡ hỏng trong danh sách chương trình.</summary>
public sealed record RegistryLeftover(string Path, string Reason, LeftoverConfidence Confidence, bool Orphan = false);

/// <summary>Đọc Registry (CHỈ ĐỌC). Bản thật ở <see cref="WindowsRegistryProbe"/>; test dùng bản giả.</summary>
public interface IRegistryProbe
{
    bool KeyExists(string path);
    IReadOnlyList<string> SubKeys(string path);
}

/// <summary>
/// Chặn mọi đường dẫn Registry không nằm trong vùng cho phép xóa. Ý tưởng học từ Bulk Crap Uninstaller (Apache-2.0):
/// chỉ khóa phần mềm cấp 1–2 dưới Software (Hãng hoặc Hãng\App) và mục gỡ trong Uninstall; cấm Microsoft, Classes, Policies...
/// </summary>
public static class RegistryLeftoverGuard
{
    public static readonly IReadOnlyList<string> SoftwareRoots = new[] { @"HKCU\Software", @"HKLM\SOFTWARE", @"HKLM\SOFTWARE\WOW6432Node" };

    public static readonly IReadOnlyList<string> UninstallRoots = new[]
    {
        @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
        @"HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall",
        @"HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall",
    };

    private static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft", "Classes", "Policies", "Clients", "WOW6432Node", "RegisteredApplications", "ODBC", "Windows", "Windows NT",
        "Intel", "NVIDIA Corporation", "AMD", "ATI Technologies", "Realtek", "Khronos", "OEM", "Partner", "Setup", "System", "Default",
        "AppDataLow", "Wow6432Node", "Google", "Mozilla", "Apple Inc.", "Apple Computer, Inc.", "Oracle", "JavaSoft", "Python",
        "dotnet", "Dell", "HP", "Hewlett-Packard", "Lenovo", "ASUS", "Acer", "MSI", "Synaptics", "Elantech", "Dolby", "Waves",
        "Conexant", "IDT", "VMware, Inc.", "Citrix", "CBSTEST", "DefaultUserEnvironment", "Description", "Hardware", "SECURITY", "SAM"
    };

    private static readonly Regex Segment = new(@"^[^\\/\x00-\x1F""*?<>|]{1,120}$", RegexOptions.Compiled);

    public static bool IsSafeSegment(string s) =>
        Segment.IsMatch(s) && s.Trim().Length == s.Length && s != "." && s != ".." && !Protected.Contains(s);

    /// <summary>true nếu được phép xóa khóa này (kèm lý do khi không được).</summary>
    public static bool Check(string path, out string error)
    {
        error = "";
        if (string.IsNullOrWhiteSpace(path) || path.Length > 400 || path.Contains("\\\\") || path.EndsWith('\\'))
        { error = "Đường dẫn Registry không hợp lệ."; return false; }

        foreach (var root in UninstallRoots)
            if (path.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase))
            {
                var rest = path[(root.Length + 1)..];
                if (rest.Contains('\\') || !Segment.IsMatch(rest)) { error = "Chỉ xóa đúng một mục gỡ trong danh sách."; return false; }
                return true;
            }

        // Root dài nhất trước để "HKLM\SOFTWARE\WOW6432Node\X" không bị coi là "HKLM\SOFTWARE" + "WOW6432Node\X".
        foreach (var root in SoftwareRoots.OrderByDescending(r => r.Length))
            if (path.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase))
            {
                var parts = path[(root.Length + 1)..].Split('\\');
                if (parts.Length is < 1 or > 2 || !parts.All(IsSafeSegment)) { error = "Khóa Registry nằm ngoài vùng được phép dọn."; return false; }
                return true;
            }

        error = "Khóa Registry nằm ngoài vùng được phép dọn.";
        return false;
    }
}

/// <summary>
/// Tìm khóa Registry còn sót sau khi gỡ và mục gỡ hỏng (CHỈ ĐỌC). Cách chấm độ tin cậy học từ Bulk Crap Uninstaller:
/// trùng đúng tên app = cao; khóa của hãng chỉ khi máy không còn app nào của hãng đó = trung bình.
/// </summary>
public static class RegistryLeftoverScanner
{
    private static readonly Regex VersionTail = new(@"[\s\-_]*(\(?(x64|x86|64-bit|32-bit|64 bit|32 bit)\)?|v?\d+(\.\d+)+[a-z]?|\d{4})\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex CompanyTail = new(@"[,\s]+(inc\.?|ltd\.?|llc|corp\.?|corporation|co\.,? ?ltd\.?|co\.?|gmbh|s\.r\.o\.|limited|software|technologies)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static string CleanName(string name)
    {
        var s = name.Trim();
        for (int i = 0; i < 3; i++) s = VersionTail.Replace(s, "").Trim();
        return s;
    }

    public static string CleanPublisher(string publisher)
    {
        var s = publisher.Trim().TrimEnd('.');
        for (int i = 0; i < 3; i++) s = CompanyTail.Replace(s, "").Trim().TrimEnd(',', '.').Trim();
        return s;
    }

    private static IEnumerable<string> NameForms(InstalledProgram p) =>
        new[] { p.Name.Trim(), CleanName(p.Name) }.Where(n => n.Length >= 3).Distinct(StringComparer.OrdinalIgnoreCase);

    private static IEnumerable<string> PublisherForms(InstalledProgram p) =>
        new[] { p.Publisher.Trim(), CleanPublisher(p.Publisher) }.Where(n => n.Length >= 3).Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>Khóa còn sót của một chương trình ĐÃ GỠ.</summary>
    public static IReadOnlyList<RegistryLeftover> Scan(InstalledProgram program, IReadOnlyList<InstalledProgram> installedNow, IRegistryProbe reg)
    {
        ArgumentNullException.ThrowIfNull(program);
        if (installedNow.Any(p => p.SameEntry(program)))
            throw new InvalidOperationException("Chương trình vẫn còn trong danh sách đã cài. Hãy gỡ xong rồi mới quét tàn dư.");

        // Tên/hãng còn được app khác đang cài dùng: không đụng.
        var usedNames = new HashSet<string>(installedNow.SelectMany(NameForms), StringComparer.OrdinalIgnoreCase);
        var usedPubs = new HashSet<string>(installedNow.SelectMany(PublisherForms), StringComparer.OrdinalIgnoreCase);
        var names = NameForms(program).Where(n => !usedNames.Contains(n) && RegistryLeftoverGuard.IsSafeSegment(n)).ToList();
        var pubs = PublisherForms(program).Where(RegistryLeftoverGuard.IsSafeSegment).ToList();

        var found = new List<RegistryLeftover>();
        void Add(string path, string reason, LeftoverConfidence c)
        {
            if (found.Any(f => f.Path.Equals(path, StringComparison.OrdinalIgnoreCase))) return;
            if (!RegistryLeftoverGuard.Check(path, out _) || !reg.KeyExists(path)) return;
            found.Add(new RegistryLeftover(path, reason, c));
        }

        foreach (var root in RegistryLeftoverGuard.SoftwareRoots)
        {
            foreach (var n in names) Add($@"{root}\{n}", "Trùng đúng tên chương trình", LeftoverConfidence.High);
            foreach (var pub in pubs)
            {
                foreach (var n in names) Add($@"{root}\{pub}\{n}", "Trùng hãng và tên chương trình", LeftoverConfidence.High);
                if (usedPubs.Contains(pub) || usedNames.Contains(pub)) continue;
                var pubPath = $@"{root}\{pub}";
                // Khóa hãng có nhiều khóa con không phải của app này thì có thể là app khác của hãng: bỏ qua cho chắc.
                var subs = reg.KeyExists(pubPath) ? reg.SubKeys(pubPath) : Array.Empty<string>();
                if (subs.Count <= 3 && subs.All(s => names.Contains(s, StringComparer.OrdinalIgnoreCase) || s.Equals("Settings", StringComparison.OrdinalIgnoreCase)))
                    Add(pubPath, "Khóa của hãng, máy không còn app nào của hãng này", LeftoverConfidence.Medium);
            }
        }

        // Chính mục gỡ (nếu trình gỡ quên xóa).
        foreach (var root in RegistryLeftoverGuard.UninstallRoots)
            if (root.StartsWith(program.Hive, StringComparison.OrdinalIgnoreCase) && root.Contains("WOW6432Node") == program.Wow64)
                Add($@"{root}\{program.Key}", "Mục gỡ còn sót trong danh sách", LeftoverConfidence.High);
        return found;
    }

    public static string UninstallKeyPath(InstalledProgram p) => p.Hive.Equals("HKCU", StringComparison.OrdinalIgnoreCase)
        ? $@"{RegistryLeftoverGuard.UninstallRoots[2]}\{p.Key}"
        : $@"{RegistryLeftoverGuard.UninstallRoots[p.Wow64 ? 1 : 0]}\{p.Key}";

    /// <summary>Lấy đường dẫn file trình gỡ từ UninstallString (không kiểm tra tồn tại). null nếu không đọc được.</summary>
    public static string? UninstallerExe(string uninstallString)
    {
        var s = uninstallString.Trim();
        if (s.Length == 0) return null;
        string exe;
        if (s[0] == '"') { int c = s.IndexOf('"', 1); if (c < 2) return null; exe = s[1..c]; }
        else { int i = s.IndexOf(".exe", StringComparison.OrdinalIgnoreCase); if (i < 0) return null; exe = s[..(i + 4)]; }
        return Regex.IsMatch(exe, @"^[A-Za-z]:\\[^\x00-\x1F""]+$") ? exe : null; // chỉ ổ cục bộ, không đường dẫn mạng
    }

    /// <summary>
    /// Mục gỡ hỏng: trình gỡ không còn trên đĩa VÀ thư mục cài cũng không còn (học từ "Invalid entries" của BCU).
    /// Bỏ qua mục MSI, thành phần hệ thống, bản cập nhật và của Microsoft.
    /// </summary>
    public static IReadOnlyList<(InstalledProgram Program, RegistryLeftover Entry)> FindOrphans(
        IReadOnlyList<InstalledProgram> installed, Func<string, bool> fileExists, Func<string, bool> dirExists)
    {
        var list = new List<(InstalledProgram, RegistryLeftover)>();
        foreach (var p in installed)
        {
            if (p.IsMsi || p.IsSystemComponent || p.ParentKey.Length > 0) continue;
            if (p.Publisher.Contains("Microsoft", StringComparison.OrdinalIgnoreCase)) continue;
            if (!Regex.IsMatch(p.Key, @"^[^\\/\x00-\x1F]{1,120}$")) continue;
            var exe = UninstallerExe(p.UninstallString);
            if (exe is null || fileExists(exe)) continue;
            if (p.InstallLocation.Length > 0 && dirExists(p.InstallLocation)) continue;
            var path = UninstallKeyPath(p);
            if (!RegistryLeftoverGuard.Check(path, out _)) continue;
            list.Add((p, new RegistryLeftover(path, $"Mục \"{p.Name}\" hỏng: không còn trình gỡ ({exe})", LeftoverConfidence.High, Orphan: true)));
        }
        return list;
    }
}

/// <summary>Đọc Registry thật bằng Microsoft.Win32 (64-bit view, CHỈ ĐỌC).</summary>
public sealed class WindowsRegistryProbe : IRegistryProbe
{
    private static Microsoft.Win32.RegistryKey? Open(string path)
    {
        int i = path.IndexOf('\\');
        if (i < 0) return null;
        var hive = path[..i].ToUpperInvariant() switch
        {
            "HKCU" => Microsoft.Win32.RegistryHive.CurrentUser,
            "HKLM" => Microsoft.Win32.RegistryHive.LocalMachine,
            _ => (Microsoft.Win32.RegistryHive?)null
        };
        if (hive is null) return null;
        try
        {
            using var b = Microsoft.Win32.RegistryKey.OpenBaseKey(hive.Value, Microsoft.Win32.RegistryView.Registry64);
            return b.OpenSubKey(path[(i + 1)..], writable: false);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return null; }
    }

    public bool KeyExists(string path) { using var k = Open(path); return k != null; }

    public IReadOnlyList<string> SubKeys(string path)
    {
        using var k = Open(path);
        try { return k?.GetSubKeyNames() ?? Array.Empty<string>(); }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return Array.Empty<string>(); }
    }
}

/// <summary>
/// Xóa các khóa Registry đã chọn: sao lưu TỪNG khóa ra file .reg (reg export) trước, khóa nào sao lưu lỗi thì KHÔNG xóa.
/// Khôi phục bằng cách bấm đúp file .reg trong thư mục sao lưu.
/// </summary>
public sealed class RegistryLeftoverFix : IFix
{
    private readonly IReadOnlyList<RegistryLeftover> _items;
    private readonly IProcessRunner _proc;
    private readonly IRegistryProbe _reg;
    private readonly string _backupDir;
    private readonly string _regExe;

    public RegistryLeftoverFix(IReadOnlyList<RegistryLeftover> items, IProcessRunner? proc = null, IRegistryProbe? reg = null,
        string? backupDir = null, DateTime? now = null, string? regExe = null)
    {
        if (items.Count == 0) throw new ArgumentException("Chưa chọn khóa nào.");
        if (items.Count > 200) throw new ArgumentException("Quá nhiều khóa một lần (tối đa 200).");
        foreach (var it in items)
            if (!RegistryLeftoverGuard.Check(it.Path, out var err)) throw new ArgumentException($"{it.Path}: {err}");
        _items = items.DistinctBy(i => i.Path, StringComparer.OrdinalIgnoreCase).ToList();
        _proc = proc ?? new ProcessRunner();
        _reg = reg ?? new WindowsRegistryProbe();
        _backupDir = backupDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "PCTool", "leftovers", "registry-" + (now ?? DateTime.Now).ToString("yyyyMMdd-HHmmss"));
        _regExe = regExe ?? Path.Combine(Environment.SystemDirectory, "reg.exe");
    }

    public string BackupFolder => _backupDir;
    public string Title => $"Dọn {_items.Count} khóa Registry còn sót";
    public IReadOnlyList<string> Actions => _items.Select(i => $"Xóa {i.Path} ({i.Reason})")
        .Append($"Trước khi xóa, sao lưu từng khóa ra file .reg trong {_backupDir}; khóa nào sao lưu lỗi thì giữ nguyên")
        .Append("Muốn lấy lại: bấm đúp file .reg tương ứng").ToList();
    public bool RequiresRestorePoint => true;
    public bool IsUndoable => true;

    public static string BackupName(int index, string path)
    {
        var safe = new string(path.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '_').ToArray());
        if (safe.Length > 80) safe = safe[..80];
        return $"{index + 1:D3}-{safe}.reg";
    }

    public async Task<FixResult> ExecuteAsync(IProgress<string> progress, CancellationToken ct)
    {
        try { Directory.CreateDirectory(_backupDir); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return FixResult.Failed("Không tạo được thư mục sao lưu: " + ex.Message); }

        int done = 0;
        var errors = new List<string>();
        for (int i = 0; i < _items.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var it = _items[i];
            if (!_reg.KeyExists(it.Path)) continue;
            progress.Report($"Đang sao lưu rồi xóa {it.Path}...");
            var file = Path.Combine(_backupDir, BackupName(i, it.Path));
            var exp = await _proc.RunAsync(_regExe, new[] { "export", it.Path, file, "/y", "/reg:64" }, 60, ct);
            if (exp.ExitCode != 0 || !File.Exists(file)) { errors.Add($"{it.Path}: không sao lưu được nên giữ nguyên"); continue; }
            var del = await _proc.RunAsync(_regExe, new[] { "delete", it.Path, "/f", "/reg:64" }, 60, ct);
            if (del.ExitCode != 0) { errors.Add($"{it.Path}: không xóa được ({del.Error.Trim()})"); continue; }
            done++;
        }
        Logger.Info($"Dọn Registry sót: xóa {done}/{_items.Count}, sao lưu ở {_backupDir}.");
        if (done == 0 && errors.Count > 0) return FixResult.Failed(string.Join("; ", errors.Take(3)));
        return FixResult.Succeeded($"Đã xóa {done} khóa. Bản sao lưu .reg ở {_backupDir}." + (errors.Count > 0 ? " Lỗi: " + string.Join("; ", errors.Take(3)) : ""));
    }

    public Task<bool> VerifyAsync(CancellationToken ct) => Task.FromResult(_items.All(i => !_reg.KeyExists(i.Path)));
}
