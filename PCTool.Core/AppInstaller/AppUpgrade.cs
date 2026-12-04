using System.ComponentModel;
using System.Text.RegularExpressions;
using PCTool.Core.Framework;

namespace PCTool.Core.AppInstaller;

/// <summary>Một app đã cài có bản mới, theo "winget upgrade".</summary>
public sealed record UpgradeItem(string Name, string Id, string Version, string Available, string Source)
{
    public string Display => $"{Name}  ({Version} → {Available})";
}

/// <summary>
/// Đọc bảng của "winget upgrade". Cách đọc bảng học từ UniGetUI (Devolutions, MIT); code tự viết.
/// ID cho phép thêm dấu + (ví dụ Microsoft.VCRedist.2015+.x64, Notepad++.Notepad++); vẫn phải bắt đầu bằng chữ/số nên không thành tham số khác, và luôn truyền bằng ArgumentList.
/// Chỉ lấy bảng đầu tiên (bảng thứ hai là các app bị ghim, phải chọn riêng). Mục có ID bị cắt "…" thì bỏ qua.
/// </summary>
public static class WingetUpgradeParser
{
    private static readonly Regex IdRx = new(@"^[A-Za-z0-9][A-Za-z0-9._+-]{0,127}$", RegexOptions.Compiled);
    public const int MaxItems = 300;

    public static IReadOnlyList<UpgradeItem> Parse(string output)
    {
        // winget vẽ vòng xoay "-\|/" bằng \r: chỉ giữ phần sau \r cuối cùng của mỗi dòng.
        var lines = output.Replace("\r\n", "\n").Split('\n').Select(l => l[(l.LastIndexOf('\r') + 1)..].TrimEnd()).ToList();
        int header = -1;
        for (int i = 0; i + 1 < lines.Count; i++)
        {
            var sep = lines[i + 1].Trim();
            if (sep.Length >= 10 && sep.All(c => c == '-' || c == '─') && ColumnStarts(lines[i]).Count >= 4) { header = i; break; }
        }
        if (header < 0) return Array.Empty<UpgradeItem>();

        var cols = ColumnStarts(lines[header]);
        var list = new List<UpgradeItem>();
        for (int i = header + 2; i < lines.Count && list.Count < MaxItems; i++)
        {
            var row = lines[i];
            if (row.Trim().Length == 0) break;
            var item = Misaligned(row, cols) ? ByTokens(row, cols.Count) : BySlices(row, cols);
            if (item != null && !list.Any(x => x.Id.Equals(item.Id, StringComparison.OrdinalIgnoreCase))) list.Add(item);
        }
        return list;
    }

    /// <summary>Vị trí bắt đầu mỗi cột trong dòng tiêu đề (chữ đứng sau khoảng trắng).</summary>
    private static List<int> ColumnStarts(string header)
    {
        var starts = new List<int>();
        for (int i = 0; i < header.Length; i++)
            if (!char.IsWhiteSpace(header[i]) && (i == 0 || char.IsWhiteSpace(header[i - 1]))) starts.Add(i);
        return starts;
    }

    private static UpgradeItem? BySlices(string row, List<int> cols)
    {
        if (cols.Count < 4 || row.Length <= cols[3]) return null;
        string Cell(int k)
        {
            int a = cols[k], b = k + 1 < cols.Count ? cols[k + 1] : row.Length;
            if (a >= row.Length) return "";
            return row[a..Math.Min(b, row.Length)].Trim();
        }
        return Make(Cell(0), Cell(1), Cell(2), Cell(3), cols.Count > 4 ? Cell(4) : "");
    }

    /// <summary>Tên có chữ rộng (Trung, Nhật, Hàn) làm lệch vị trí cột so với tiêu đề.</summary>
    private static bool Misaligned(string row, List<int> cols) =>
        cols.Count >= 2 && row.Length > cols[1] && cols[1] > 0 && !char.IsWhiteSpace(row[cols[1] - 1]);

    /// <summary>Dự phòng: ID, phiên bản, bản mới, nguồn không có khoảng trắng, nên đọc từ bên phải.</summary>
    private static UpgradeItem? ByTokens(string row, int colCount)
    {
        var t = row.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        int tail = colCount >= 5 ? 4 : 3;
        if (t.Length < tail + 1) return null;
        var name = string.Join(' ', t[..^tail]);
        return colCount >= 5 ? Make(name, t[^4], t[^3], t[^2], t[^1]) : Make(name, t[^3], t[^2], t[^1], "");
    }

    private static UpgradeItem? Make(string name, string id, string version, string available, string source)
    {
        if (!IdRx.IsMatch(id) || version.Length == 0 || available.Length == 0) return null;
        if (available.Contains(' ') || version == available) return null;
        if ("<>".Contains(version[0]) || "<>".Contains(available[0])) return null;   // "< 8.7": không rõ bản nào
        return new UpgradeItem(name.Length == 0 ? id : name, id, version, available, source);
    }
}

public static class AppUpgradeScanner
{
    public static readonly IReadOnlyList<string> Args = new[] { "upgrade", "--accept-source-agreements", "--disable-interactivity" };

    public static async Task<IReadOnlyList<UpgradeItem>> ScanAsync(IProcessRunner runner, CancellationToken ct)
    {
        ProcessResult r;
        try { r = await runner.RunAsync("winget", Args, 180, ct); }
        catch (Win32Exception) { throw new InvalidOperationException("Máy chưa có winget. Hãy cài \"App Installer\" từ Microsoft Store rồi thử lại."); }
        var items = WingetUpgradeParser.Parse(r.Output);
        // winget trả mã lỗi khi không có gì để cập nhật ở vài phiên bản; chỉ coi là lỗi khi không đọc được gì VÀ có thông báo lỗi.
        if (items.Count == 0 && r.ExitCode != 0 && r.ExitCode != InstallAppFix.WingetNoApplicableUpgrade && !string.IsNullOrWhiteSpace(r.Error))
            throw new InvalidOperationException($"winget báo lỗi (mã 0x{unchecked((uint)r.ExitCode):X8}). {r.Error.Trim()}");
        return items;
    }
}

/// <summary>Cập nhật MỘT app lên bản mới bằng winget, đi qua FixExecutor. ID đã kiểm tra định dạng, truyền bằng ArgumentList.</summary>
public sealed class UpgradeAppFix : IFix
{
    public const int WingetAppRunning = unchecked((int)0x8A150101);
    public const int WingetRebootToFinish = unchecked((int)0x8A150109);
    private static readonly Regex IdRx = new(@"^[A-Za-z0-9][A-Za-z0-9._+-]{0,127}$", RegexOptions.Compiled);

    private readonly IProcessRunner _runner;
    private bool _needsReboot;

    public UpgradeAppFix(UpgradeItem item, IProcessRunner runner)
    {
        if (!IdRx.IsMatch(item.Id)) throw new ArgumentException("ID winget không hợp lệ.", nameof(item));
        Item = item;
        _runner = runner;
    }

    public UpgradeItem Item { get; }
    public string Title => "Cập nhật " + Item.Name;
    public IReadOnlyList<string> Actions => new[]
    {
        $"Cập nhật {Item.Name} từ {Item.Version} lên {Item.Available} bằng winget (ID {Item.Id}), chạy im lặng",
        "Nên đóng app đó trước. Vài app cập nhật xong cần khởi động lại máy"
    };
    public bool RequiresRestorePoint => false;
    public bool IsUndoable => false;

    public IReadOnlyList<string> UpgradeArgs() => new[]
    {
        "upgrade", "--id", Item.Id, "--exact", "--silent",
        "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity"
    };

    public async Task<FixResult> ExecuteAsync(IProgress<string> progress, CancellationToken ct)
    {
        progress.Report($"Đang cập nhật {Item.Name} (có thể mất vài phút)...");
        ProcessResult r;
        try { r = await _runner.RunAsync("winget", UpgradeArgs(), 15 * 60, ct); }
        catch (Win32Exception) { return FixResult.Failed("Máy chưa có winget. Hãy cài \"App Installer\" từ Microsoft Store rồi thử lại."); }

        if (r.ExitCode == 0) return FixResult.Succeeded($"Đã cập nhật {Item.Name} lên {Item.Available}.");
        if (r.ExitCode == InstallAppFix.WingetNoApplicableUpgrade) return FixResult.Succeeded($"{Item.Name} đã là bản mới nhất.");
        if (r.ExitCode == WingetRebootToFinish) { _needsReboot = true; return FixResult.Succeeded($"Đã cập nhật {Item.Name}; cần khởi động lại máy để hoàn tất."); }
        if (r.ExitCode == WingetAppRunning) return FixResult.Failed($"{Item.Name} đang mở. Hãy đóng nó rồi thử lại.");
        var text = (string.IsNullOrWhiteSpace(r.Error) ? r.Output : r.Error).Trim();
        if (text.Length > 300) text = text[^300..];
        return FixResult.Failed($"winget báo lỗi (mã 0x{unchecked((uint)r.ExitCode):X8}). {text}");
    }

    /// <summary>Kiểm tra lại: app không còn trong danh sách có bản mới.</summary>
    public async Task<bool> VerifyAsync(CancellationToken ct)
    {
        if (_needsReboot) return true;
        try
        {
            var left = await AppUpgradeScanner.ScanAsync(_runner, ct);
            return !left.Any(x => x.Id.Equals(Item.Id, StringComparison.OrdinalIgnoreCase));
        }
        catch (InvalidOperationException) { return false; }
    }
}
