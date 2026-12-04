using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PCTool.Core.Perf;

/// <summary>
/// Khi Chế độ máy yếu bật: chương trình phụ (FFmpeg, Tesseract, PowerShell và DISM/robocopy do nó gọi) chạy ưu tiên
/// "dưới bình thường" để Windows và giao diện PCTool vẫn mượt. Trên Windows 10 2004 trở lên còn bật EcoQoS
/// (Windows ưu tiên tiết kiệm điện cho tiến trình đó). Không đổi gì vĩnh viễn: chỉ tác động lên tiến trình đang chạy.
/// </summary>
public static class ChildProcessPolicy
{
    /// <summary>Windows 10 2004 (bản 19041).</summary>
    public const int EcoQoSMinBuild = 19041;

    private static volatile bool _lowPriority;

    public static bool LowPriority
    {
        get => _lowPriority;
        set => _lowPriority = value;
    }

    /// <summary>Có nên bật EcoQoS cho bản Windows này không.</summary>
    public static bool EcoQoSSupported(int windowsBuild) => windowsBuild >= EcoQoSMinBuild;

    /// <summary>Gọi ngay sau Process.Start. Lỗi (tiến trình đã thoát, thiếu quyền) thì bỏ qua.</summary>
    public static void Apply(Process process)
    {
        if (!_lowPriority) return;
        try { process.PriorityClass = ProcessPriorityClass.BelowNormal; }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
        if (!EcoQoSSupported(Environment.OSVersion.Version.Build)) return;
        try
        {
            var state = new PowerThrottlingState { Version = 1, ControlMask = ExecutionSpeed, StateMask = ExecutionSpeed };
            SetProcessInformation(process.Handle, ProcessPowerThrottling, ref state, (uint)Marshal.SizeOf<PowerThrottlingState>());
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException or EntryPointNotFoundException) { }
    }

    private const int ProcessPowerThrottling = 4;
    private const uint ExecutionSpeed = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerThrottlingState
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessInformation(IntPtr hProcess, int processInformationClass, ref PowerThrottlingState info, uint size);
}

/// <summary>
/// Cho luồng hiện tại vào "chế độ nền" của Windows (ưu tiên CPU, đọc đĩa và bộ nhớ thấp) khi quét ổ trên máy yếu,
/// để máy không bị đơ. Ra khỏi chế độ khi Dispose. Không làm gì nếu <c>enabled</c> = false.
/// </summary>
public sealed class BackgroundIoScope : IDisposable
{
    private readonly bool _on;

    private BackgroundIoScope(bool on) => _on = on;

    public static BackgroundIoScope Enter(bool enabled)
    {
        if (!enabled) return new BackgroundIoScope(false);
        try { return new BackgroundIoScope(SetThreadPriority(GetCurrentThread(), ThreadModeBackgroundBegin)); }
        catch (EntryPointNotFoundException) { return new BackgroundIoScope(false); }
    }

    public void Dispose()
    {
        if (_on) { try { SetThreadPriority(GetCurrentThread(), ThreadModeBackgroundEnd); } catch (EntryPointNotFoundException) { } }
    }

    private const int ThreadModeBackgroundBegin = 0x00010000;
    private const int ThreadModeBackgroundEnd = 0x00020000;

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentThread();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetThreadPriority(IntPtr hThread, int priority);
}
