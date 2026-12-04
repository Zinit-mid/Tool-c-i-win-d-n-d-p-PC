using System.Text;
using System.Text.Json;
using PCTool.Core.Framework;
using PCTool.Core.Windows;

namespace PCTool.Core.Startup;

/// <summary>Nơi app được cài để tự chạy khi bật máy (giống các nhóm trong Autoruns, chỉ lấy những chỗ hay gặp).</summary>
public enum StartupLocation { HkcuRun, HklmRun, HklmRun32, UserFolder, CommonFolder, Task }

public sealed record StartupItem(StartupLocation Location, string Name, string Command, bool Enabled)
{
    public string Where => Location switch
    {
        StartupLocation.HkcuRun => "Tài khoản của bạn",
        StartupLocation.HklmRun => "Mọi tài khoản",
        StartupLocation.HklmRun32 => "Mọi tài khoản (32-bit)",
        StartupLocation.UserFolder => "Thư mục Startup của bạn",
        StartupLocation.CommonFolder => "Thư mục Startup chung",
        _ => "Tác vụ hẹn giờ (khi đăng nhập/bật máy)"
    };

    public bool IsFolder => Location is StartupLocation.UserFolder or StartupLocation.CommonFolder;
    public bool IsTask => Location == StartupLocation.Task;
}

public static class StartupKeys
{
    public static string RunKey(StartupLocation l) => l switch
    {
        StartupLocation.HkcuRun => @"HKCU:\Software\Microsoft\Windows\CurrentVersion\Run",
        StartupLocation.HklmRun => @"HKLM:\Software\Microsoft\Windows\CurrentVersion\Run",
        StartupLocation.HklmRun32 => @"HKLM:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run",
        _ => throw new ArgumentOutOfRangeException(nameof(l))
    };

    public static string ApprovedKey(StartupLocation l) => l switch
    {
        StartupLocation.HkcuRun => @"HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run",
        StartupLocation.HklmRun => @"HKLM:\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run",
        StartupLocation.HklmRun32 => @"HKLM:\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32",
        StartupLocation.UserFolder => @"HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder",
        StartupLocation.CommonFolder => @"HKLM:\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder",
        _ => throw new ArgumentOutOfRangeException(nameof(l))
    };

    /// <summary>Tên thư mục đặc biệt cho [Environment]::GetFolderPath.</summary>
    public static string FolderName(StartupLocation l) => l switch
    {
        StartupLocation.UserFolder => "Startup",
        StartupLocation.CommonFolder => "CommonStartup",
        _ => throw new ArgumentOutOfRangeException(nameof(l))
    };

    /// <summary>Tác vụ của chính Windows (Defender, Update...) nằm dưới \Microsoft\: không bao giờ liệt kê hay đụng tới.</summary>
    public static bool IsWindowsTask(string fullName) => fullName.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase);

    /// <summary>Tách "\Hãng\Tên" thành thư mục "\Hãng" và tên "Tên"; null nếu tên sai dạng.</summary>
    public static (string Folder, string Name)? SplitTask(string fullName)
    {
        if (!fullName.StartsWith('\\') || fullName.EndsWith('\\')) return null;
        int i = fullName.LastIndexOf('\\');
        var folder = i == 0 ? "\\" : fullName[..i];
        var name = fullName[(i + 1)..];
        return name.Length == 0 || fullName.Contains("\\\\") ? null : (folder, name);
    }
}

public static class StartupScanner
{
    /// <summary>Chỉ ĐỌC: 3 khóa Run, 2 thư mục Startup và tác vụ hẹn giờ chạy khi đăng nhập/bật máy (bỏ qua tác vụ của Windows dưới \Microsoft\). Mục bị tắt = byte đầu của giá trị StartupApproved là số lẻ (cách Task Manager lưu).</summary>
    public static string Script { get; } = $$"""
$ErrorActionPreference = 'SilentlyContinue'
$out = @()
foreach ($def in @(
  @{ loc = 'HkcuRun'; run = '{{StartupKeys.RunKey(StartupLocation.HkcuRun)}}'; ap = '{{StartupKeys.ApprovedKey(StartupLocation.HkcuRun)}}' },
  @{ loc = 'HklmRun'; run = '{{StartupKeys.RunKey(StartupLocation.HklmRun)}}'; ap = '{{StartupKeys.ApprovedKey(StartupLocation.HklmRun)}}' },
  @{ loc = 'HklmRun32'; run = '{{StartupKeys.RunKey(StartupLocation.HklmRun32)}}'; ap = '{{StartupKeys.ApprovedKey(StartupLocation.HklmRun32)}}' })) {
  $rk = Get-Item -Path $def.run
  if (-not $rk) { continue }
  $ak = Get-Item -Path $def.ap
  foreach ($n in $rk.GetValueNames()) {
    if ($n -eq '') { continue }
    $enabled = $true
    if ($ak) { $b = $ak.GetValue($n); if ($b -is [byte[]] -and $b.Length -gt 0 -and ($b[0] -band 1) -eq 1) { $enabled = $false } }
    $out += [ordered]@{ loc = $def.loc; name = [string]$n; cmd = [string]$rk.GetValue($n); enabled = $enabled }
  }
}
$sh = $null; try { $sh = New-Object -ComObject WScript.Shell } catch { }
foreach ($def in @(
  @{ loc = 'UserFolder'; dir = [Environment]::GetFolderPath('{{StartupKeys.FolderName(StartupLocation.UserFolder)}}'); ap = '{{StartupKeys.ApprovedKey(StartupLocation.UserFolder)}}' },
  @{ loc = 'CommonFolder'; dir = [Environment]::GetFolderPath('{{StartupKeys.FolderName(StartupLocation.CommonFolder)}}'); ap = '{{StartupKeys.ApprovedKey(StartupLocation.CommonFolder)}}' })) {
  if (-not $def.dir -or -not (Test-Path -LiteralPath $def.dir)) { continue }
  $ak = Get-Item -Path $def.ap
  foreach ($f in Get-ChildItem -LiteralPath $def.dir -File) {
    if ($f.Name -ieq 'desktop.ini') { continue }
    $enabled = $true
    if ($ak) { $b = $ak.GetValue($f.Name); if ($b -is [byte[]] -and $b.Length -gt 0 -and ($b[0] -band 1) -eq 1) { $enabled = $false } }
    $cmd = $f.FullName
    if ($sh -and $f.Extension -ieq '.lnk') { try { $lnk = $sh.CreateShortcut($f.FullName); if ($lnk.TargetPath) { $cmd = ([string]$lnk.TargetPath + ' ' + [string]$lnk.Arguments).Trim() } } catch { } }
    $out += [ordered]@{ loc = $def.loc; name = [string]$f.Name; cmd = [string]$cmd; enabled = $enabled }
  }
}
foreach ($t in @(Get-ScheduledTask)) {
  if ($t.TaskPath -like '\Microsoft\*') { continue }
  $start = @($t.Triggers | Where-Object { $_.CimClass.CimClassName -in @('MSFT_TaskLogonTrigger', 'MSFT_TaskBootTrigger') })
  if ($start.Count -eq 0) { continue }
  $cmd = (@($t.Actions | ForEach-Object { ([string]$_.Execute + ' ' + [string]$_.Arguments).Trim() }) -join ' ; ')
  $out += [ordered]@{ loc = 'Task'; name = [string]($t.TaskPath + $t.TaskName); cmd = $cmd; enabled = ([string]$t.State -ne 'Disabled') }
}
ConvertTo-Json -InputObject @($out) -Compress -Depth 3
""";

    public static IReadOnlyList<StartupItem> Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var res = new List<StartupItem>();
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return res;
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            if (!Enum.TryParse<StartupLocation>(e.TryGetProperty("loc", out var l) ? l.GetString() : "", out var loc)) continue;
            var name = Clean(e.TryGetProperty("name", out var n) ? n.GetString() : "");
            if (name.Length == 0) continue;
            var cmd = Clean(e.TryGetProperty("cmd", out var c) ? c.GetString() : "");
            bool enabled = !e.TryGetProperty("enabled", out var en) || en.ValueKind != JsonValueKind.False;
            if (loc == StartupLocation.Task && (StartupKeys.IsWindowsTask(name) || StartupKeys.SplitTask(name) == null)) continue;
            res.Add(new StartupItem(loc, name, cmd, enabled));
        }
        return res;
    }

    private static string Clean(string? s) => new string((s ?? "").Where(ch => !char.IsControl(ch)).ToArray()).Trim();

    public static async Task<IReadOnlyList<StartupItem>> ScanAsync(ScriptRunner? run, CancellationToken ct)
    {
        run ??= (s, c) => PowerShellRunner.RunAsync(s, c, 30);
        var r = await run(Script, ct);
        if (r.ExitCode != 0) throw new InvalidOperationException(string.IsNullOrWhiteSpace(r.Error) ? "Không đọc được danh sách khởi động." : r.Error.Trim());
        return Parse(string.IsNullOrWhiteSpace(r.Output) ? "[]" : r.Output);
    }
}

/// <summary>Tắt/bật một mục khởi động cùng Windows bằng đúng cách Task Manager làm (giá trị StartupApproved). Không xóa mục, không đụng chương trình; bật lại được.</summary>
public sealed class StartupToggleFix : IFix
{
    private readonly ScriptRunner _run;
    private readonly StartupItem _item;
    private readonly bool _enable;

    public StartupToggleFix(StartupItem item, bool enable, ScriptRunner? run = null)
    {
        if (!Enum.IsDefined(typeof(StartupLocation), item.Location)) throw new ArgumentException("Vị trí không hợp lệ.", nameof(item));
        if (string.IsNullOrWhiteSpace(item.Name) || item.Name.Length > 200 || item.Name.Any(char.IsControl))
            throw new ArgumentException("Tên mục khởi động không hợp lệ.", nameof(item));
        if (item.IsFolder && (item.Name.IndexOfAny(new[] { '\\', '/', ':' }) >= 0 || item.Name is "." or ".."))
            throw new ArgumentException("Tên file trong thư mục Startup không hợp lệ.", nameof(item));
        if (item.IsTask && (StartupKeys.SplitTask(item.Name) == null || StartupKeys.IsWindowsTask(item.Name)))
            throw new ArgumentException("Không đụng tới tác vụ hẹn giờ của Windows.", nameof(item));
        _item = item; _enable = enable;
        _run = run ?? ((s, ct) => PowerShellRunner.RunAsync(s, ct, 30));
    }

    public string Title => _enable ? $"Bật khởi động cùng Windows: {_item.Name}" : $"Tắt khởi động cùng Windows: {_item.Name}";
    public IReadOnlyList<string> Actions
    {
        get
        {
            var list = new List<string>
            {
                _enable ? $"Cho \"{_item.Name}\" tự chạy lại khi bật máy" : $"Ngăn \"{_item.Name}\" tự chạy khi bật máy",
                _item.IsTask
                    ? "Chỉ đổi tác vụ hẹn giờ sang Tắt/Bật (như trong Task Scheduler), không xóa tác vụ"
                    : "Không xóa chương trình, không xóa mục; chỉ đổi cờ bật/tắt như Task Manager làm",
                "Hoàn tác bằng nút ngược lại"
            };
            if (_item.IsTask && !_enable && _item.Name.Contains("update", StringComparison.OrdinalIgnoreCase))
                list.Add("Lưu ý: đây có vẻ là tác vụ tự cập nhật; tắt đi thì app đó không tự cập nhật nữa");
            return list;
        }
    }
    public bool RequiresRestorePoint => false;
    public bool IsUndoable => true;

    private string B64 => Convert.ToBase64String(Encoding.UTF8.GetBytes(_item.Name));

    public string BuildScript() => _item.IsTask ? TaskScript(verify: false) : $$"""
$ErrorActionPreference = 'Stop'
$name = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('{{B64}}'))
{{ExistsCheck}}
$k = '{{StartupKeys.ApprovedKey(_item.Location)}}'
if (-not (Test-Path -Path $k)) { New-Item -Path $k -Force | Out-Null }
$flag = {{(_enable ? 2 : 3)}}
$bytes = [byte[]]($flag,0,0,0,0,0,0,0,0,0,0,0)
Set-ItemProperty -Path $k -Name $name -Value $bytes -Type Binary
""";

    public string VerifyScript() => _item.IsTask ? TaskScript(verify: true) : $$"""
$ErrorActionPreference = 'Stop'
$name = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('{{B64}}'))
$ak = Get-Item -Path '{{StartupKeys.ApprovedKey(_item.Location)}}'
$b = $ak.GetValue($name)
if ($b -is [byte[]] -and $b.Length -gt 0 -and ($b[0] -band 1) -eq 1) { 'OFF' } else { 'ON' }
""";

    private string ExistsCheck => _item.IsFolder
        ? $$"""
$dir = [Environment]::GetFolderPath('{{StartupKeys.FolderName(_item.Location)}}')
if (-not (Test-Path -LiteralPath (Join-Path $dir $name) -PathType Leaf)) { throw 'File này không còn trong thư mục Startup.' }
"""
        : $$"""
$rk = Get-Item -Path '{{StartupKeys.RunKey(_item.Location)}}'
if ($null -eq $rk.GetValue($name)) { throw 'Mục này không còn trong danh sách khởi động.' }
""";

    /// <summary>Tác vụ hẹn giờ: mở đúng thư mục + tên qua COM Schedule.Service (không dùng ký tự đại diện), chỉ đổi Enabled.</summary>
    private string TaskScript(bool verify)
    {
        var (folder, name) = StartupKeys.SplitTask(_item.Name)!.Value;
        string F(string v) => Convert.ToBase64String(Encoding.UTF8.GetBytes(v));
        var action = verify
            ? "if ($t.Enabled) { 'ON' } else { 'OFF' }"
            : $"$t.Enabled = ${(_enable ? "true" : "false")}";
        return $$"""
$ErrorActionPreference = 'Stop'
$folder = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('{{F(folder)}}'))
$name = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('{{F(name)}}'))
if ($folder -like '\Microsoft*') { throw 'Không đụng tới tác vụ của Windows.' }
$svc = New-Object -ComObject Schedule.Service
$svc.Connect()
$t = $svc.GetFolder($folder).GetTask($name)
{{action}}
""";
    }

    public async Task<FixResult> ExecuteAsync(IProgress<string> progress, CancellationToken ct)
    {
        var r = await _run(BuildScript(), ct);
        return r.ExitCode == 0
            ? FixResult.Succeeded(_enable ? "Đã bật lại. Có hiệu lực từ lần bật máy sau." : "Đã tắt. Có hiệu lực từ lần bật máy sau.")
            : FixResult.Failed(string.IsNullOrWhiteSpace(r.Error) ? "Không đổi được." : r.Error.Trim());
    }

    public async Task<bool> VerifyAsync(CancellationToken ct)
    {
        var r = await _run(VerifyScript(), ct);
        if (r.ExitCode != 0) throw new InvalidOperationException("Không đọc lại được trạng thái.");
        return r.Output.Trim() == (_enable ? "ON" : "OFF");
    }
}
