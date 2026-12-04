using System.Globalization;
using System.Text;
using System.Text.Json;
using PCTool.Core.Framework;
using PCTool.Core.Windows;

namespace PCTool.Core.Hardware;

/// <summary>
/// Số liệu sức khỏe chi tiết của một ổ (S.M.A.R.T. qua Get-StorageReliabilityCounter có sẵn trong Windows, không cần driver).
/// null = ổ không cho đọc số liệu đó (thường gặp với ổ USB, RAID, máy ảo).
/// Ý tưởng các mục cần xem học từ CrystalDiskInfo (MIT); code và ngưỡng tự viết.
/// </summary>
public sealed record DiskHealth(
    string Name, string MediaType, string BusType, string HealthStatus,
    int? TemperatureC, int? TemperatureMaxC, int? WearPercent,
    long? ReadErrorsUncorrected, long? WriteErrorsUncorrected, long? PowerOnHours, long? StartStopCycles)
{
    public bool IsHdd => MediaType.Equals("HDD", StringComparison.OrdinalIgnoreCase);
    public bool HasDetail => TemperatureC != null || WearPercent != null || ReadErrorsUncorrected != null || PowerOnHours != null;
}

public static class DiskHealthReader
{
    public const string Script = """
$ErrorActionPreference = 'SilentlyContinue'
$out = @(foreach ($d in Get-PhysicalDisk) {
  $c = $d | Get-StorageReliabilityCounter
  [ordered]@{
    name = "$($d.FriendlyName)"; media = "$($d.MediaType)"; bus = "$($d.BusType)"; health = "$($d.HealthStatus)"
    temp = $c.Temperature; tempMax = $c.TemperatureMax; wear = $c.Wear
    readErr = $c.ReadErrorsUncorrected; writeErr = $c.WriteErrorsUncorrected
    hours = $c.PowerOnHours; cycles = $c.StartStopCycleCount
  }
})
ConvertTo-Json -InputObject $out -Depth 3 -Compress
""";

    public static async Task<IReadOnlyList<DiskHealth>> ReadAsync(CancellationToken ct, ScriptRunner? run = null)
    {
        run ??= (s, c) => PowerShellRunner.RunAsync(s, c, 60);
        var r = await run(Script, ct);
        if (r.ExitCode != 0) throw new InvalidOperationException(string.IsNullOrWhiteSpace(r.Error) ? "Không đọc được sức khỏe ổ." : r.Error.Trim());
        return Parse(r.Output);
    }

    public static IReadOnlyList<DiskHealth> Parse(string json)
    {
        var text = json.Trim();
        if (text.Length == 0) return Array.Empty<DiskHealth>();
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            IEnumerable<JsonElement> items = root.ValueKind switch
            {
                JsonValueKind.Array => root.EnumerateArray(),
                JsonValueKind.Object => new[] { root },
                _ => Array.Empty<JsonElement>()
            };
            return items.Where(e => e.ValueKind == JsonValueKind.Object).Select(e => new DiskHealth(
                Str(e, "name"), Str(e, "media"), Str(e, "bus"), Str(e, "health"),
                Int(e, "temp"), Int(e, "tempMax"), Int(e, "wear"),
                Long(e, "readErr"), Long(e, "writeErr"), Long(e, "hours"), Long(e, "cycles"))).Take(64).ToList();
        }
        catch (JsonException) { return Array.Empty<DiskHealth>(); }
    }

    private static string Str(JsonElement e, string n) =>
        e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "").Trim() : "";

    private static long? Long(JsonElement e, string n) =>
        e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var x) && x >= 0 ? x : null;

    private static int? Int(JsonElement e, string n) => Long(e, n) is { } x && x <= int.MaxValue ? (int)x : null;
}

public static class DiskHealthAnalyzer
{
    // Ngưỡng thận trọng: chỉ báo khi khá chắc. SSD/NVMe chịu nóng hơn HDD.
    public const int SsdTempWarn = 65, SsdTempCritical = 75, HddTempWarn = 50, HddTempCritical = 60;
    public const int WearWarn = 70, WearCritical = 90;
    public const long OldHddHours = 35_000;

    public static IReadOnlyList<Finding> Analyze(IEnumerable<DiskHealth> disks)
    {
        var list = new List<Finding>();
        foreach (var d in disks)
        {
            var name = d.Name.Length == 0 ? "(không tên)" : d.Name;
            var tech = Detail(d);

            // Nhiệt độ 0 hoặc quá cao vô lý = ổ báo sai, bỏ qua.
            if (d.TemperatureC is int t and > 0 and < 120)
            {
                int warn = d.IsHdd ? HddTempWarn : SsdTempWarn, crit = d.IsHdd ? HddTempCritical : SsdTempCritical;
                if (t >= crit) list.Add(F("disk.hot", Severity.Critical, $"Ổ {name} quá nóng ({t}°C)",
                    "Ổ nóng quá mức có thể hỏng sớm hoặc tự giảm tốc. Kiểm tra quạt, vệ sinh bụi, không để máy trên chăn/nệm.", tech));
                else if (t >= warn) list.Add(F("disk.warm", Severity.Warning, $"Ổ {name} khá nóng ({t}°C)",
                    "Nhiệt độ cao hơn mức nên có. Nếu máy đang chép file nặng thì có thể bình thường; nếu lúc rảnh vẫn nóng thì nên vệ sinh máy.", tech));
            }

            if (d.WearPercent is int w and >= 0 and <= 100)
            {
                if (w >= WearCritical) list.Add(F("disk.worn-out", Severity.Critical, $"SSD {name} gần hết tuổi thọ (đã dùng {w}%)",
                    "SSD sắp chạm giới hạn ghi của nhà sản xuất. Hãy sao lưu dữ liệu ngay và chuẩn bị thay ổ.", tech));
                else if (w >= WearWarn) list.Add(F("disk.worn", Severity.Warning, $"SSD {name} đã dùng {w}% tuổi thọ",
                    "Ổ vẫn chạy được nhưng đã mòn nhiều. Nên sao lưu định kỳ.", tech));
            }

            long errs = (d.ReadErrorsUncorrected ?? 0) + (d.WriteErrorsUncorrected ?? 0);
            if (errs > 0) list.Add(F("disk.errors", Severity.Warning, $"Ổ {name} có {errs} lỗi đọc/ghi không sửa được",
                "Ổ đã từng không đọc/ghi được dữ liệu. Có thể là dấu hiệu sắp hỏng: nên sao lưu dữ liệu quan trọng sớm.", tech));

            if (d.IsHdd && d.PowerOnHours is long h && h >= OldHddHours) list.Add(F("disk.old", Severity.Info,
                $"Ổ HDD {name} đã chạy {h:N0} giờ",
                "Ổ cơ đã dùng lâu (khoảng 4 năm chạy liên tục trở lên). Chưa chắc hỏng, nhưng nên sao lưu và cân nhắc lên SSD cho nhanh.", tech));
        }
        return list;
    }

    private static Finding F(string id, Severity s, string title, string cause, string tech) =>
        new() { Id = id, Severity = s, Title = title, Cause = cause, TechnicalDetail = tech };

    public static string Detail(DiskHealth d) => string.Create(CultureInfo.InvariantCulture,
        $"Media={d.MediaType}; Bus={d.BusType}; Health={d.HealthStatus}; Temp={d.TemperatureC}; TempMax={d.TemperatureMaxC}; Wear={d.WearPercent}; ReadErr={d.ReadErrorsUncorrected}; WriteErr={d.WriteErrorsUncorrected}; Hours={d.PowerOnHours}; Cycles={d.StartStopCycles}");

    public static string ToText(IReadOnlyList<DiskHealth> disks)
    {
        var sb = new StringBuilder("SỨC KHỎE Ổ CHI TIẾT\n");
        if (disks.Count == 0) return sb.AppendLine("  Không đọc được ổ nào.").ToString();
        foreach (var d in disks)
        {
            sb.AppendLine($"  {d.Name} ({d.MediaType}, {d.BusType}) – Windows báo: {d.HealthStatus}");
            if (!d.HasDetail) { sb.AppendLine("    Ổ này không cho đọc số liệu chi tiết (thường gặp với ổ USB, RAID, máy ảo)."); continue; }
            var parts = new List<string>();
            if (d.TemperatureC is int t and > 0) parts.Add($"nhiệt độ {t}°C" + (d.TemperatureMaxC is int m and > 0 ? $" (tối đa cho phép {m}°C)" : ""));
            if (d.WearPercent is int w) parts.Add($"đã dùng {w}% tuổi thọ");
            if (d.ReadErrorsUncorrected != null || d.WriteErrorsUncorrected != null)
                parts.Add($"lỗi không sửa được: đọc {d.ReadErrorsUncorrected ?? 0}, ghi {d.WriteErrorsUncorrected ?? 0}");
            if (d.PowerOnHours is long h) parts.Add($"đã chạy {h:N0} giờ");
            if (d.StartStopCycles is long c) parts.Add($"bật/tắt {c:N0} lần");
            sb.AppendLine("    " + string.Join("; ", parts));
        }
        return sb.ToString();
    }
}
