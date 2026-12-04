using System.Text;
using System.Text.RegularExpressions;
using PCTool.Core.Framework;
using PCTool.Core.Windows;

namespace PCTool.Core.Privacy;

/// <summary>Một danh sách tên miền để chặn qua file hosts. Danh sách CỐ ĐỊNH trong code, chỉ tải từ raw.githubusercontent.com.</summary>
public sealed record HostsList(string Id, string Title, string Note, string Source, string Url, int MaxEntries);

public sealed record HostsStatus(IReadOnlyList<string> ActiveIds, int Entries, bool Broken);

/// <summary>
/// Chặn theo dõi/quảng cáo bằng file hosts: thêm MỘT khối có đánh dấu ở cuối file, dòng người dùng tự thêm được giữ nguyên.
/// Bỏ chặn = xóa đúng khối đó. Tên miền tải về được lọc chặt: chỉ nhận dòng "0.0.0.0 tên-miền" hoặc "127.0.0.1 tên-miền",
/// luôn ghi lại thành 0.0.0.0 (không bao giờ chuyển hướng sang địa chỉ khác).
/// </summary>
public static class HostsBlock
{
    public const string Begin = "# >>> PCTool: chan theo doi/quang cao - BAT DAU (PCTool tu quan ly khoi nay, dung sua tay)";
    public const string End = "# <<< PCTool: KET THUC";
    private const string ListTag = "# list: ";
    public const long MaxDownloadBytes = 5_000_000;

    public static readonly IReadOnlyList<HostsList> Lists = new[]
    {
        new HostsList("spy", "Chặn theo dõi (telemetry) và quảng cáo của Microsoft",
            "Khoảng 350 tên miền. Ít ảnh hưởng, nhưng Windows Defender có thể báo và tự trả lại file hosts.",
            "WindowsSpyBlocker (crazy-max, MIT)",
            "https://raw.githubusercontent.com/crazy-max/WindowsSpyBlocker/master/data/hosts/spy.txt", 5_000),
        new HostsList("ads", "Chặn quảng cáo và mã độc trên mọi trang web",
            "Khoảng 80.000 tên miền. Máy yếu có thể chậm mạng hơn một chút; vài trang (link rút gọn, quảng cáo có thưởng) có thể không vào được.",
            "StevenBlack/hosts (MIT)",
            "https://raw.githubusercontent.com/StevenBlack/hosts/master/hosts", 200_000),
    };

    public static HostsList? Find(string id) => Lists.FirstOrDefault(l => l.Id == id);

    public static string DefaultHostsPath() => Path.Combine(Environment.SystemDirectory, "drivers", "etc", "hosts");

    public static string DefaultBackupPath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "PCTool", "backup", "hosts.goc.bak");

    private static readonly Regex DomainRx = new(@"^(?=.{1,253}$)(?:[a-z0-9_](?:[a-z0-9_-]{0,61}[a-z0-9])?\.)+[a-z0-9-]{2,63}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly HashSet<string> NeverBlock = new(StringComparer.Ordinal)
    {
        "localhost", "localhost.localdomain", "local", "broadcasthost", "0.0.0.0",
        // Không bao giờ chặn: chặn nhầm sẽ hỏng đăng nhập Microsoft, Windows Update, kích hoạt bản quyền, cập nhật PCTool.
        "login.live.com", "login.microsoftonline.com", "windowsupdate.com", "update.microsoft.com", "download.windowsupdate.com",
        "activation.sls.microsoft.com", "validation.sls.microsoft.com", "github.com", "objects.githubusercontent.com",
        "raw.githubusercontent.com", "release-assets.githubusercontent.com"
    };

    public static bool IsValidDomain(string d) =>
        DomainRx.IsMatch(d) && !NeverBlock.Contains(d) && d.Split('.')[^1].Any(char.IsAsciiLetterLower);

    /// <summary>Đọc danh sách tải về. Dòng sai định dạng bị bỏ qua; quá <paramref name="max"/> mục hoặc không có mục nào thì báo lỗi.</summary>
    public static IReadOnlyList<string> ParseList(string text, int max)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var list = new List<string>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw;
            int hash = line.IndexOf('#');
            if (hash >= 0) line = line[..hash];
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2 || (parts[0] != "0.0.0.0" && parts[0] != "127.0.0.1")) continue;
            var d = parts[1].ToLowerInvariant();
            if (!IsValidDomain(d) || !seen.Add(d)) continue;
            list.Add(d);
            if (list.Count > max) throw new FormatException($"Danh sách có hơn {max:N0} mục, bất thường nên không dùng.");
        }
        if (list.Count == 0) throw new FormatException("Danh sách tải về không có tên miền hợp lệ nào.");
        return list;
    }

    private static List<string> Lines(string hosts) => hosts.Replace("\r\n", "\n").Split('\n').ToList();

    /// <summary>Bỏ khối của PCTool (nếu có), giữ nguyên mọi dòng khác. Khối thiếu dấu kết thúc thì báo lỗi, không đoán.</summary>
    public static string Strip(string hosts)
    {
        var lines = Lines(hosts);
        int b = lines.FindIndex(l => l.TrimEnd() == Begin);
        if (b < 0) return hosts;
        int e = lines.FindIndex(b + 1, l => l.TrimEnd() == End);
        if (e < 0) throw new InvalidOperationException("Khối chặn của PCTool trong file hosts bị hỏng (thiếu dòng kết thúc). Hãy khôi phục từ bản sao lưu.");
        lines.RemoveRange(b, e - b + 1);
        var text = string.Join("\r\n", lines).TrimEnd('\r', '\n');
        return text.Length == 0 ? "" : text + "\r\n";
    }

    /// <summary>Thay khối của PCTool bằng khối mới chứa các danh sách đã cho (theo thứ tự <see cref="Lists"/>).</summary>
    public static string Apply(string hosts, IReadOnlyDictionary<string, IReadOnlyList<string>> lists)
    {
        if (lists.Count == 0) throw new ArgumentException("Chưa chọn danh sách nào.");
        foreach (var id in lists.Keys) if (Find(id) is null) throw new ArgumentException("Danh sách không có trong danh mục: " + id);
        var sb = new StringBuilder(Strip(hosts));
        if (sb.Length > 0 && sb[^1] != '\n') sb.Append("\r\n");
        sb.Append(Begin).Append("\r\n");
        var written = new HashSet<string>(StringComparer.Ordinal);
        foreach (var l in Lists.Where(l => lists.ContainsKey(l.Id)))
        {
            sb.Append(ListTag).Append(l.Id).Append("\r\n");
            foreach (var d in lists[l.Id])
            {
                if (!IsValidDomain(d)) throw new ArgumentException("Tên miền không hợp lệ: " + d);
                if (written.Add(d)) sb.Append("0.0.0.0 ").Append(d).Append("\r\n");
            }
        }
        sb.Append(End).Append("\r\n");
        return sb.ToString();
    }

    public static HostsStatus Read(string hosts)
    {
        var lines = Lines(hosts);
        int b = lines.FindIndex(l => l.TrimEnd() == Begin);
        if (b < 0) return new HostsStatus(Array.Empty<string>(), 0, false);
        int e = lines.FindIndex(b + 1, l => l.TrimEnd() == End);
        if (e < 0) return new HostsStatus(Array.Empty<string>(), 0, true);
        var ids = new List<string>();
        int n = 0;
        for (int i = b + 1; i < e; i++)
        {
            var l = lines[i].TrimEnd();
            if (l.StartsWith(ListTag, StringComparison.Ordinal)) { var id = l[ListTag.Length..]; if (Find(id) != null) ids.Add(id); }
            else if (l.StartsWith("0.0.0.0 ", StringComparison.Ordinal)) n++;
        }
        return new HostsStatus(ids, n, false);
    }

    internal static string ReadFile(string path) => File.Exists(path) ? File.ReadAllText(path) : "";

    /// <summary>Ghi file hosts: chép bản mới ra file tạm cạnh đó rồi chép đè (giữ nguyên quyền truy cập của file hosts).</summary>
    internal static void WriteFile(string path, string content)
    {
        var tmp = path + ".pctool.tmp";
        File.WriteAllText(tmp, content, new UTF8Encoding(false));
        try { File.Copy(tmp, path, overwrite: true); }
        finally { try { File.Delete(tmp); } catch (IOException) { } }
    }

    internal static void BackupOnce(string hostsPath, string backupPath)
    {
        if (File.Exists(backupPath) || !File.Exists(hostsPath)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(backupPath)!);
        File.Copy(hostsPath, backupPath);
    }

    public static bool HostAllowed(Uri uri) => uri.Scheme == Uri.UriSchemeHttps &&
        (uri.Host == "raw.githubusercontent.com" || uri.Host == "github.com");

    public static async Task<string> DefaultDownloadAsync(string url, CancellationToken ct)
    {
        if (!HostAllowed(new Uri(url))) throw new InvalidOperationException("Địa chỉ tải không được phép.");
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();
        var final = resp.RequestMessage?.RequestUri;
        if (final == null || !HostAllowed(final)) throw new InvalidOperationException("Địa chỉ sau chuyển hướng không được phép.");
        if (resp.Content.Headers.ContentLength is > MaxDownloadBytes) throw new InvalidOperationException("Danh sách quá lớn.");
        await using var s = await resp.Content.ReadAsStreamAsync(ct);
        using var ms = new MemoryStream();
        var buf = new byte[81920];
        int n;
        while ((n = await s.ReadAsync(buf, ct)) > 0)
        {
            if (ms.Length + n > MaxDownloadBytes) throw new InvalidOperationException("Danh sách quá lớn.");
            ms.Write(buf, 0, n);
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    internal static async Task FlushDnsAsync(ScriptRunner run, CancellationToken ct)
    {
        try { await run("Clear-DnsClientCache -ErrorAction SilentlyContinue; ipconfig /flushdns | Out-Null", ct); }
        catch (Exception ex) when (ex is InvalidOperationException or IOException) { Logger.Warn("Xóa bộ nhớ DNS lỗi: " + ex.Message); }
    }
}

/// <summary>Bật chặn: tải các danh sách đã chọn, sao lưu file hosts gốc (lần đầu), thay khối của PCTool, xóa bộ nhớ DNS.</summary>
public sealed class HostsBlockFix : IFix
{
    private readonly IReadOnlyList<HostsList> _lists;
    private readonly string _hosts, _backup;
    private readonly Func<string, CancellationToken, Task<string>> _download;
    private readonly ScriptRunner _run;

    public HostsBlockFix(IReadOnlyList<string> listIds, string? hostsPath = null, string? backupPath = null,
        Func<string, CancellationToken, Task<string>>? download = null, ScriptRunner? run = null)
    {
        if (listIds.Count == 0) throw new ArgumentException("Hãy chọn ít nhất một danh sách.");
        _lists = listIds.Distinct().Select(id => HostsBlock.Find(id) ?? throw new ArgumentException("Danh sách không có trong danh mục: " + id)).ToList();
        _hosts = hostsPath ?? HostsBlock.DefaultHostsPath();
        _backup = backupPath ?? HostsBlock.DefaultBackupPath();
        _download = download ?? HostsBlock.DefaultDownloadAsync;
        _run = run ?? ((s, ct) => PowerShellRunner.RunAsync(s, ct, 30));
    }

    public string Title => "Chặn theo dõi/quảng cáo bằng file hosts";
    public IReadOnlyList<string> Actions
    {
        get
        {
            var a = _lists.Select(l => $"Tải danh sách \"{l.Title}\" từ {l.Source}: {l.Note}").ToList();
            a.Add($"Sao lưu file hosts gốc vào {_backup} (chỉ lần đầu)");
            a.Add("Chỉ thêm một khối có đánh dấu ở cuối file hosts; dòng bạn tự thêm được giữ nguyên. Tên miền bị chặn được trỏ về 0.0.0.0");
            a.Add("CẢNH BÁO: Windows Defender có thể báo \"HostsFileHijack\" và tự trả file hosts về như cũ; trang/dịch vụ nào bị chặn nhầm thì bấm \"Bỏ chặn\"");
            a.Add("Hoàn tác bằng nút \"Bỏ chặn\" (xóa đúng khối của PCTool)");
            return a;
        }
    }
    public bool RequiresRestorePoint => false;
    public bool IsUndoable => true;

    public async Task<FixResult> ExecuteAsync(IProgress<string> progress, CancellationToken ct)
    {
        var data = new Dictionary<string, IReadOnlyList<string>>();
        foreach (var l in _lists)
        {
            progress.Report($"Đang tải danh sách \"{l.Title}\"...");
            string text;
            try { text = await _download(l.Url, ct); }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException && !ct.IsCancellationRequested)
            { return FixResult.Failed($"Không tải được danh sách \"{l.Title}\": {ex.Message}"); }
            try { data[l.Id] = HostsBlock.ParseList(text, l.MaxEntries); }
            catch (FormatException ex) { return FixResult.Failed($"Danh sách \"{l.Title}\": {ex.Message}"); }
        }
        try
        {
            var old = HostsBlock.ReadFile(_hosts);
            var updated = HostsBlock.Apply(old, data);
            HostsBlock.BackupOnce(_hosts, _backup);
            progress.Report("Đang ghi file hosts...");
            HostsBlock.WriteFile(_hosts, updated);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        { return FixResult.Failed("Không ghi được file hosts (có thể Defender hoặc phần mềm diệt virus đang khóa): " + ex.Message); }
        await HostsBlock.FlushDnsAsync(_run, ct);
        return FixResult.Succeeded($"Đã chặn {data.Values.Sum(v => v.Count):N0} tên miền. Mở lại trình duyệt để có hiệu lực.");
    }

    public Task<bool> VerifyAsync(CancellationToken ct)
    {
        var st = HostsBlock.Read(HostsBlock.ReadFile(_hosts));
        return Task.FromResult(!st.Broken && _lists.All(l => st.ActiveIds.Contains(l.Id)) && st.Entries > 0);
    }
}

/// <summary>Bỏ chặn: xóa đúng khối của PCTool khỏi file hosts, giữ nguyên các dòng khác.</summary>
public sealed class HostsUnblockFix : IFix
{
    private readonly string _hosts;
    private readonly ScriptRunner _run;

    public HostsUnblockFix(string? hostsPath = null, ScriptRunner? run = null)
    {
        _hosts = hostsPath ?? HostsBlock.DefaultHostsPath();
        _run = run ?? ((s, ct) => PowerShellRunner.RunAsync(s, ct, 30));
    }

    public string Title => "Bỏ chặn trong file hosts";
    public IReadOnlyList<string> Actions => new[]
    {
        "Xóa khối chặn do PCTool thêm vào file hosts",
        "Giữ nguyên mọi dòng khác (kể cả dòng bạn tự thêm), rồi xóa bộ nhớ DNS"
    };
    public bool RequiresRestorePoint => false;
    public bool IsUndoable => true;

    public async Task<FixResult> ExecuteAsync(IProgress<string> progress, CancellationToken ct)
    {
        try
        {
            var old = HostsBlock.ReadFile(_hosts);
            if (HostsBlock.Read(old) is { Broken: false, ActiveIds.Count: 0, Entries: 0 })
                return FixResult.Succeeded("File hosts không có khối chặn của PCTool, không cần làm gì.");
            HostsBlock.WriteFile(_hosts, HostsBlock.Strip(old));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        { return FixResult.Failed("Không sửa được file hosts: " + ex.Message); }
        await HostsBlock.FlushDnsAsync(_run, ct);
        return FixResult.Succeeded("Đã bỏ chặn. Mở lại trình duyệt để có hiệu lực.");
    }

    public Task<bool> VerifyAsync(CancellationToken ct)
    {
        var st = HostsBlock.Read(HostsBlock.ReadFile(_hosts));
        return Task.FromResult(!st.Broken && st.ActiveIds.Count == 0 && st.Entries == 0);
    }
}
