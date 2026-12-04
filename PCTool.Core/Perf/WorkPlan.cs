using PCTool.Core.Framework;

namespace PCTool.Core.Perf;

/// <summary>
/// Chế độ máy yếu và số luồng nên dùng cho từng loại việc, tính từ <see cref="MachineProfile"/>.
/// Chỉ là con số gợi ý, không đổi gì trên máy.
/// </summary>
public sealed record WorkPlan(bool LowEnd, int IoWorkers, int CpuWorkers, int FfmpegThreads, int RobocopyThreads, bool LowPriorityChildren)
{
    /// <summary>Bật chế độ máy yếu? "on"/"off" theo người dùng chọn; "auto" (mặc định) thì bật khi máy xếp hạng Yếu.</summary>
    public static bool IsLowEnd(MachineProfile p, string? setting) => setting switch
    {
        "on" => true,
        "off" => false,
        _ => p.Tier == MachineTier.Weak
    };

    public static WorkPlan For(MachineProfile p, string? setting)
    {
        bool low = IsLowEnd(p, setting);
        int cpus = Math.Max(1, p.LogicalCpus);
        int half = Math.Clamp(cpus / 2, 1, 8);

        // Đọc nhiều file: HDD chỉ 1 luồng (nhiều luồng làm đầu đọc nhảy qua lại, chậm hơn); SSD thì song song có giới hạn.
        int io = p.SystemDisk == DiskKind.Ssd && !low ? half : 1;
        int cpu = low ? 1 : half;
        // FFmpeg: máy yếu chừa lại ít nhất 1 luồng cho Windows và giao diện; 0 = để FFmpeg tự chọn.
        int ffmpeg = low ? Math.Max(1, cpus - 1) : 0;
        int robo = p.SystemDisk == DiskKind.Hdd ? 2 : low ? 4 : 8;
        return new WorkPlan(low, io, cpu, ffmpeg, robo, LowPriorityChildren: low);
    }

    /// <summary>Kế hoạch an toàn khi chưa đọc được cấu hình máy: coi như máy yếu về số luồng nhưng không hạ ưu tiên.</summary>
    public static WorkPlan Fallback { get; } = new(false, 1, 1, 0, 2, false);

    private static Task<WorkPlan>? _current;
    private static readonly object Gate = new();

    /// <summary>Kế hoạch cho phiên này, theo cấu hình máy + cài đặt "Chế độ máy yếu". Tính lại khi đổi cài đặt.</summary>
    public static Task<WorkPlan> CurrentAsync()
    {
        lock (Gate) return _current ??= Build();
    }

    public static void Reset()
    {
        lock (Gate) _current = null;
    }

    private static async Task<WorkPlan> Build()
    {
        try
        {
            var p = await MachineProfileReader.Current;
            return For(p, SettingsService.Default.LowEndMode);
        }
        catch (Exception ex)
        {
            Logger.Warn("Không tính được chế độ máy yếu, dùng mặc định an toàn: " + ex.Message);
            return Fallback;
        }
    }

    public string Describe() => LowEnd
        ? $"Chế độ máy yếu: BẬT (đọc đĩa {IoWorkers} luồng, xử lý {CpuWorkers} luồng, chương trình phụ chạy ưu tiên thấp)"
        : $"Chế độ máy yếu: tắt (đọc đĩa {IoWorkers} luồng, xử lý {CpuWorkers} luồng)";
}
