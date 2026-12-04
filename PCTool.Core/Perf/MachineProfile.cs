using System.Globalization;
using System.Runtime.InteropServices;
using PCTool.Core.Windows;

namespace PCTool.Core.Perf;

public enum MachineTier { Weak, Medium, Strong }

public enum DiskKind { Unknown, Hdd, Ssd }

/// <summary>Cấu hình máy (chỉ ĐỌC): số luồng CPU, RAM, ổ hệ thống HDD hay SSD, bản Windows. Dùng để xếp máy Yếu / Trung bình / Mạnh.</summary>
public sealed record MachineProfile(int LogicalCpus, long TotalRamBytes, long FreeRamBytes, DiskKind SystemDisk, int WindowsBuild)
{
    public bool IsWindows11 => WindowsBuild >= MachineClassifier.Windows11Build;

    public MachineTier Tier => MachineClassifier.Classify(this);

    public IReadOnlyList<string> WeakReasons => MachineClassifier.WeakReasons(this);

    public static string TierText(MachineTier t) => t switch
    {
        MachineTier.Weak => "Yếu",
        MachineTier.Strong => "Mạnh",
        _ => "Trung bình"
    };

    public static string DiskText(DiskKind d) => d switch
    {
        DiskKind.Hdd => "HDD (ổ cơ)",
        DiskKind.Ssd => "SSD",
        _ => "không rõ loại"
    };

    public string Describe()
    {
        var os = WindowsBuild <= 0 ? "Windows (không rõ bản)" : $"Windows {(IsWindows11 ? "11" : "10")} (bản {WindowsBuild})";
        var text = $"CPU {LogicalCpus} luồng, RAM {Gb(TotalRamBytes)} GB (trống {Gb(FreeRamBytes)} GB), ổ hệ thống {DiskText(SystemDisk)}, {os} → máy {TierText(Tier)}";
        var why = WeakReasons;
        return why.Count == 0 ? text : text + " (vì " + string.Join("; ", why) + ")";
    }

    public static string Gb(long bytes) =>
        (Math.Max(0, bytes) / 1073741824.0).ToString("0.0", CultureInfo.InvariantCulture).Replace('.', ',');
}

/// <summary>
/// Ngưỡng xếp hạng máy (rõ ràng, có test):
/// - YẾU nếu có ít nhất một: RAM dưới 6 GB; ổ hệ thống là HDD; CPU từ 2 luồng trở xuống; CPU từ 4 luồng trở xuống VÀ RAM dưới 8 GB.
/// - MẠNH nếu đủ cả: CPU từ 8 luồng, RAM từ 15 GB (máy 16 GB thường báo 15,x GB), ổ hệ thống là SSD.
/// - Còn lại là TRUNG BÌNH. Không rõ loại ổ thì không xếp Mạnh (cho chắc).
/// </summary>
public static class MachineClassifier
{
    public const long GiB = 1073741824L;
    public const long WeakRamBytes = 6 * GiB;
    public const long MediumRamBytes = 8 * GiB;
    public const long StrongRamBytes = 15 * GiB;
    public const int WeakCpuThreads = 2;
    public const int LowCpuThreads = 4;
    public const int StrongCpuThreads = 8;
    public const int Windows11Build = 22000;

    public static MachineTier Classify(MachineProfile p)
    {
        if (WeakReasons(p).Count > 0) return MachineTier.Weak;
        if (p.LogicalCpus >= StrongCpuThreads && p.TotalRamBytes >= StrongRamBytes && p.SystemDisk == DiskKind.Ssd) return MachineTier.Strong;
        return MachineTier.Medium;
    }

    public static IReadOnlyList<string> WeakReasons(MachineProfile p)
    {
        var r = new List<string>();
        if (p.TotalRamBytes > 0 && p.TotalRamBytes < WeakRamBytes) r.Add("RAM dưới 6 GB");
        if (p.SystemDisk == DiskKind.Hdd) r.Add("ổ hệ thống là HDD");
        if (p.LogicalCpus > 0 && p.LogicalCpus <= WeakCpuThreads) r.Add("CPU chỉ có 2 luồng trở xuống");
        else if (p.LogicalCpus > 0 && p.LogicalCpus <= LowCpuThreads && p.TotalRamBytes > 0 && p.TotalRamBytes < MediumRamBytes)
            r.Add("CPU 4 luồng trở xuống và RAM dưới 8 GB");
        return r;
    }
}

/// <summary>Đọc cấu hình máy. RAM đọc bằng API Windows (GlobalMemoryStatusEx), loại ổ đọc bằng Get-PhysicalDisk như màn hình Thông số phần cứng.</summary>
public static class MachineProfileReader
{
    /// <summary>Tìm ổ vật lý chứa ổ hệ thống (thường là C:) rồi lấy loại ổ. Chỉ ĐỌC.</summary>
    public const string DiskScript = """
$ErrorActionPreference = 'SilentlyContinue'
$letter = $env:SystemDrive.Substring(0, 1)
$n = (Get-Partition -DriveLetter $letter | Get-Disk).Number
$p = Get-PhysicalDisk | Where-Object { "$($_.DeviceId)" -eq "$n" } | Select-Object -First 1
"$($p.MediaType)|$($p.SpindleSpeed)|$($p.BusType)"
""";

    private static Task<MachineProfile>? _current;
    private static readonly object Gate = new();

    /// <summary>Đọc một lần mỗi phiên rồi dùng lại (cấu hình máy không đổi khi app đang chạy).</summary>
    public static Task<MachineProfile> Current
    {
        get { lock (Gate) return _current ??= ReadAsync(null, null, CancellationToken.None); }
    }

    public static async Task<MachineProfile> ReadAsync(ScriptRunner? run, Func<(long Total, long Free)>? memory, CancellationToken ct)
    {
        run ??= (s, c) => PowerShellRunner.RunAsync(s, c, 30);
        var (total, free) = SafeMemory(memory ?? ReadMemory);
        var disk = DiskKind.Unknown;
        try
        {
            var r = await run(DiskScript, ct);
            disk = ParseDisk(r.Output);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { /* không rõ loại ổ: để Unknown */ }
        return new MachineProfile(Environment.ProcessorCount, total, free, disk, Environment.OSVersion.Version.Build);
    }

    /// <summary>Đọc dòng "MediaType|SpindleSpeed|BusType". NVMe luôn là SSD; MediaType không rõ thì xem tốc độ quay (0 = SSD).</summary>
    public static DiskKind ParseDisk(string? output)
    {
        var line = (output ?? "").Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Contains('|')) ?? "";
        var parts = line.Split('|');
        string media = parts.Length > 0 ? parts[0].Trim() : "";
        string spin = parts.Length > 1 ? parts[1].Trim() : "";
        string bus = parts.Length > 2 ? parts[2].Trim() : "";

        if (media.Equals("HDD", StringComparison.OrdinalIgnoreCase) || media == "3") return DiskKind.Hdd;
        if (media.Equals("SSD", StringComparison.OrdinalIgnoreCase) || media == "4") return DiskKind.Ssd;
        if (bus.Equals("NVMe", StringComparison.OrdinalIgnoreCase) || bus == "17") return DiskKind.Ssd;
        if (ulong.TryParse(spin, out var rpm))
        {
            if (rpm == 0) return DiskKind.Ssd;
            if (rpm < uint.MaxValue) return DiskKind.Hdd;   // 4294967295 nghĩa là "không rõ"
        }
        return DiskKind.Unknown;
    }

    private static (long, long) SafeMemory(Func<(long, long)> f)
    {
        try { return f(); } catch { return (0, 0); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    private static (long Total, long Free) ReadMemory()
    {
        var m = new MemoryStatusEx { dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        return GlobalMemoryStatusEx(ref m) ? ((long)m.ullTotalPhys, (long)m.ullAvailPhys) : (0, 0);
    }
}
