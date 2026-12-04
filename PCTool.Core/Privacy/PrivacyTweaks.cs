using System.Text;
using System.Text.Json;
using PCTool.Core.Framework;
using PCTool.Core.Windows;

namespace PCTool.Core.Privacy;

public enum RegKind { DWord, DefaultString }

/// <summary>Một giá trị Registry. Key dạng PowerShell ("HKCU:\..."). DefaultString = giá trị (Default) của khóa.</summary>
public sealed record RegSetting(string Key, string Name, RegKind Kind, string Value);

/// <summary>
/// Một thiết lập quyền riêng tư/quảng cáo. Bật = đặt các giá trị; Tắt = XÓA các giá trị đó (Windows tự về mặc định),
/// hoặc xóa các khóa <see cref="RemoveKeysOnOff"/> nếu có.
/// </summary>
public sealed record PrivacyTweak(string Id, string Group, string Title, string Note, IReadOnlyList<RegSetting> Settings,
    IReadOnlyList<string>? RemoveKeysOnOff = null, bool NeedsExplorerRestart = false)
{
    public bool Machine => Settings.Any(s => s.Key.StartsWith("HKLM:", StringComparison.Ordinal));
}

/// <summary>
/// Danh sách CỐ ĐỊNH, lấy từ các file .reg của Win11Debloat (Raphire, MIT) và Sophia Script for Windows (farag2, MIT).
/// KHÔNG có mục nào tắt Defender, SmartScreen, UAC, tường lửa, Windows Update hay thông báo bảo mật.
/// </summary>
public static class PrivacyCatalog
{
    private const string Cdm = @"HKCU:\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
    private const string Adv = @"HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    public const string ClassicMenuKey = @"HKCU:\Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}";
    public const string ClassicMenuKey2 = @"HKCU:\Software\Classes\CLSID\{51668040-5e31-4023-bbe3-149163bd80f1}";

    private static RegSetting D(string key, string name, int v) => new(key, name, RegKind.DWord, v.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public static readonly IReadOnlyList<PrivacyTweak> All = new[]
    {
        new PrivacyTweak("telemetry", "Quyền riêng tư", "Giảm dữ liệu chẩn đoán gửi về Microsoft",
            "Đặt mức thấp nhất Windows cho phép (bản Home/Pro: \"Bắt buộc\"), tắt trải nghiệm dựa trên dữ liệu chẩn đoán và hộp hỏi ý kiến phản hồi",
            new[]
            {
                D(@"HKLM:\SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 0),
                D(@"HKCU:\Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0),
                D(@"HKCU:\Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", 0),
            }),
        new PrivacyTweak("adid", "Quyền riêng tư", "Tắt mã quảng cáo cá nhân hóa",
            "App không dùng mã quảng cáo của bạn để hiện quảng cáo theo sở thích",
            new[] { D(@"HKCU:\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0) }),
        new PrivacyTweak("activity", "Quyền riêng tư", "Tắt lịch sử hoạt động (Activity History)",
            "Windows không ghi lại và gửi danh sách app/file bạn đã mở",
            new[]
            {
                D(@"HKLM:\SOFTWARE\Policies\Microsoft\Windows\System", "PublishUserActivities", 0),
                D(@"HKLM:\SOFTWARE\Policies\Microsoft\Windows\System", "UploadUserActivities", 0),
                D(@"HKLM:\SOFTWARE\Policies\Microsoft\Windows\System", "EnableActivityFeed", 0),
            }),
        new PrivacyTweak("recall", "Quyền riêng tư", "Tắt Recall (AI tự chụp màn hình, chỉ có trên máy Copilot+ PC)",
            "Máy không có Recall thì mục này không ảnh hưởng gì",
            new[]
            {
                D(@"HKLM:\SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", 1),
                D(@"HKCU:\Software\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", 1),
            }),
        new PrivacyTweak("startads", "Quảng cáo", "Tắt quảng cáo, gợi ý app và mẹo ở Start, màn hình khóa, Settings, Explorer",
            "Cũng chặn Windows tự cài app quảng cáo (Candy Crush, TikTok...) và màn hình \"hoàn tất thiết lập thiết bị\"",
            new[]
            {
                D(Cdm, "SubscribedContent-338388Enabled", 0), D(Cdm, "SubscribedContent-338389Enabled", 0),
                D(Cdm, "SubscribedContent-338393Enabled", 0), D(Cdm, "SubscribedContent-353694Enabled", 0),
                D(Cdm, "SubscribedContent-353696Enabled", 0), D(Cdm, "SubscribedContent-310093Enabled", 0),
                D(Cdm, "SystemPaneSuggestionsEnabled", 0), D(Cdm, "SilentInstalledAppsEnabled", 0),
                D(Cdm, "SubscribedContent-353698Enabled", 0), D(Cdm, "SubscribedContent-338387Enabled", 0),
                D(Cdm, "SoftLandingEnabled", 0), D(Cdm, "RotatingLockScreenOverlayEnabled", 0),
                D(Adv, "Start_IrisRecommendations", 0), D(Adv, "ShowSyncProviderNotifications", 0),
                D(@"HKCU:\Software\Microsoft\Windows\CurrentVersion\UserProfileEngagement", "ScoobeSystemSettingEnabled", 0),
            }),
        new PrivacyTweak("bing", "Quảng cáo", "Bỏ kết quả Bing/web khỏi ô tìm kiếm của Windows",
            "Ô tìm kiếm chỉ tìm app và file trong máy, nhanh hơn trên máy yếu",
            new[]
            {
                D(@"HKCU:\Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1),
                D(@"HKCU:\Software\Microsoft\Windows\CurrentVersion\Search", "BingSearchEnabled", 0),
            }, NeedsExplorerRestart: true),
        new PrivacyTweak("widgets", "Quảng cáo", "Tắt Widgets / tin tức và thời tiết trên taskbar",
            "Bớt một tiến trình chạy ngầm tải tin tức, hợp với máy yếu",
            new[]
            {
                D(@"HKLM:\SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 0),
                D(@"HKLM:\SOFTWARE\Policies\Microsoft\Windows\Windows Feeds", "EnableFeeds", 0),
            }, NeedsExplorerRestart: true),
        new PrivacyTweak("copilot", "Quảng cáo", "Tắt Copilot cũ trên taskbar",
            "Copilot dạng app mới (2024 trở đi) không tắt bằng cách này: gỡ ở trang Gỡ phần mềm nếu không dùng",
            new[]
            {
                D(@"HKCU:\Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1),
                D(@"HKLM:\SOFTWARE\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1),
                D(Adv, "ShowCopilotButton", 0),
            }, NeedsExplorerRestart: true),
        new PrivacyTweak("classicmenu", "Giao diện", "Windows 11: menu chuột phải kiểu cũ (đủ mục ngay, không phải bấm \"Show more options\")",
            "Chỉ có tác dụng trên Windows 11; cần khởi động lại Explorer",
            new[]
            {
                new RegSetting(ClassicMenuKey + @"\InprocServer32", "", RegKind.DefaultString, ""),
                new RegSetting(ClassicMenuKey2 + @"\InprocServer32", "", RegKind.DefaultString, ""),
            },
            RemoveKeysOnOff: new[] { ClassicMenuKey, ClassicMenuKey2 }, NeedsExplorerRestart: true),
    };

    public static PrivacyTweak? Find(string id) => All.FirstOrDefault(t => t.Id == id);

    private static string Q(string s) => "'" + s.Replace("'", "''") + "'";

    /// <summary>Script đọc: mỗi giá trị một dòng {id, i, v}. v = null nếu chưa đặt.</summary>
    public static string ReadScript(IEnumerable<PrivacyTweak>? only = null)
    {
        var sb = new StringBuilder("$ErrorActionPreference = 'SilentlyContinue'\n$r = @()\n");
        foreach (var t in only ?? All)
            for (int i = 0; i < t.Settings.Count; i++)
            {
                var s = t.Settings[i];
                var name = s.Kind == RegKind.DefaultString ? "(default)" : s.Name;
                sb.Append($"$v = $null; if (Test-Path -LiteralPath {Q(s.Key)}) {{ $p = Get-ItemProperty -LiteralPath {Q(s.Key)} -Name {Q(name)}; if ($p -ne $null) {{ $v = [string]$p.{Q(name)} }} }}\n");
                sb.Append($"$r += [ordered]@{{ id = {Q(t.Id)}; i = {i}; v = $v }}\n");
            }
        sb.Append("@($r) | ConvertTo-Json -Compress -Depth 3\n");
        return sb.ToString();
    }

    public enum State { On, Off, Partial }

    public static IReadOnlyDictionary<string, State> ParseStates(string json, IEnumerable<PrivacyTweak>? only = null)
    {
        var tweaks = (only ?? All).ToList();
        var values = tweaks.ToDictionary(t => t.Id, t => new string?[t.Settings.Count]);
        try
        {
            using var doc = JsonDocument.Parse(json.Trim());
            var items = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.EnumerateArray().ToList()
                : doc.RootElement.ValueKind == JsonValueKind.Object ? new List<JsonElement> { doc.RootElement } : throw new FormatException();
            foreach (var e in items)
            {
                if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty("id", out var idp) || idp.ValueKind != JsonValueKind.String) continue;
                if (!values.TryGetValue(idp.GetString() ?? "", out var arr)) continue;
                if (!e.TryGetProperty("i", out var ip) || !ip.TryGetInt32(out var i) || i < 0 || i >= arr.Length) continue;
                arr[i] = e.TryGetProperty("v", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            }
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException) { throw new FormatException("Không đọc được trạng thái thiết lập."); }

        var res = new Dictionary<string, State>();
        foreach (var t in tweaks)
        {
            var arr = values[t.Id];
            bool allOn = t.Settings.Select((s, i) => arr[i] == s.Value).All(x => x);
            bool noneSet = arr.All(v => v is null);
            res[t.Id] = allOn ? State.On : noneSet ? State.Off : State.Partial;
        }
        return res;
    }

    public static async Task<IReadOnlyDictionary<string, State>> ReadAsync(ScriptRunner? run, CancellationToken ct, IEnumerable<PrivacyTweak>? only = null)
    {
        run ??= (s, c) => PowerShellRunner.RunAsync(s, c, 60);
        var list = (only ?? All).ToList();
        var r = await run(ReadScript(list), ct);
        if (r.ExitCode != 0) throw new InvalidOperationException(string.IsNullOrWhiteSpace(r.Error) ? "Không đọc được thiết lập." : r.Error.Trim());
        return ParseStates(r.Output, list);
    }

    public static string ApplyScript(PrivacyTweak t, bool on)
    {
        var sb = new StringBuilder("$ErrorActionPreference = 'Stop'\n");
        if (on)
            foreach (var s in t.Settings)
            {
                sb.Append($"if (-not (Test-Path -LiteralPath {Q(s.Key)})) {{ New-Item -Path {Q(s.Key)} -Force | Out-Null }}\n");
                sb.Append(s.Kind == RegKind.DefaultString
                    ? $"Set-Item -LiteralPath {Q(s.Key)} -Value {Q(s.Value)}\n"
                    : $"New-ItemProperty -LiteralPath {Q(s.Key)} -Name {Q(s.Name)} -Value {s.Value} -PropertyType DWord -Force | Out-Null\n");
            }
        else if (t.RemoveKeysOnOff is { Count: > 0 } keys)
            foreach (var rk in keys)
                sb.Append($"if (Test-Path -LiteralPath {Q(rk)}) {{ Remove-Item -LiteralPath {Q(rk)} -Recurse -Force }}\n");
        else
            foreach (var s in t.Settings)
                sb.Append($"if (Test-Path -LiteralPath {Q(s.Key)}) {{ Remove-ItemProperty -LiteralPath {Q(s.Key)} -Name {Q(s.Name)} -ErrorAction SilentlyContinue }}\n");
        return sb.ToString();
    }

    public const string RestartExplorerScript = """
$ErrorActionPreference = 'SilentlyContinue'
Stop-Process -Name explorer -Force
Start-Sleep -Seconds 2
if (-not (Get-Process -Name explorer)) { Start-Process explorer.exe }
""";
}

/// <summary>Bật hoặc tắt (trả về mặc định Windows) nhiều thiết lập trong danh sách cố định.</summary>
public sealed class PrivacyTweaksFix : IFix
{
    private readonly IReadOnlyList<PrivacyTweak> _tweaks;
    private readonly bool _on;
    private readonly ScriptRunner _run;

    public PrivacyTweaksFix(IReadOnlyList<string> ids, bool on, ScriptRunner? run = null)
    {
        if (ids.Count == 0) throw new ArgumentException("Chưa chọn thiết lập nào.");
        _tweaks = ids.Distinct().Select(id => PrivacyCatalog.Find(id) ?? throw new ArgumentException("Thiết lập không có trong danh sách: " + id)).ToList();
        _on = on;
        _run = run ?? ((s, ct) => PowerShellRunner.RunAsync(s, ct, 60));
    }

    public string Title => (_on ? "Áp dụng " : "Trả về mặc định ") + $"{_tweaks.Count} thiết lập quyền riêng tư/quảng cáo";
    public IReadOnlyList<string> Actions
    {
        get
        {
            var a = _tweaks.Select(t => (_on ? "Bật: " : "Về mặc định: ") + t.Title).ToList();
            a.Add(_on ? "Chỉ đặt giá trị Registry trong danh sách cố định; không đụng Defender, tường lửa, UAC, SmartScreen, Windows Update"
                      : "Xóa đúng các giá trị PCTool đã đặt để Windows tự dùng lại mặc định");
            if (_tweaks.Any(t => t.NeedsExplorerRestart)) a.Add("Một số mục cần khởi động lại Explorer (nút bên dưới) hoặc đăng xuất để thấy");
            if (_tweaks.Any(t => t.Machine)) a.Add("Có mục áp dụng cho cả máy (mọi tài khoản)");
            return a;
        }
    }
    public bool RequiresRestorePoint => _tweaks.Any(t => t.Machine);
    public bool IsUndoable => true;

    public async Task<FixResult> ExecuteAsync(IProgress<string> progress, CancellationToken ct)
    {
        var failed = new List<string>();
        foreach (var t in _tweaks)
        {
            ct.ThrowIfCancellationRequested();
            progress.Report((_on ? "Đang áp dụng: " : "Đang trả về mặc định: ") + t.Title);
            var r = await _run(PrivacyCatalog.ApplyScript(t, _on), ct);
            if (r.ExitCode != 0) { failed.Add(t.Title); Logger.Warn($"Thiết lập {t.Id} lỗi: {r.Error.Trim()}"); }
        }
        if (failed.Count == _tweaks.Count) return FixResult.Failed("Không đổi được thiết lập nào (Windows có thể khóa các mục này).");
        var msg = $"Đã {(_on ? "áp dụng" : "trả về mặc định")} {_tweaks.Count - failed.Count} mục.";
        if (failed.Count > 0) msg += " Lỗi: " + string.Join("; ", failed);
        if (_tweaks.Any(t => t.NeedsExplorerRestart)) msg += " Bấm \"Khởi động lại Explorer\" để thấy thay đổi.";
        return FixResult.Succeeded(msg);
    }

    public async Task<bool> VerifyAsync(CancellationToken ct)
    {
        var st = await PrivacyCatalog.ReadAsync(_run, ct, _tweaks);
        return _tweaks.All(t => st[t.Id] == (_on ? PrivacyCatalog.State.On : PrivacyCatalog.State.Off));
    }
}
