using System.IO;
using System.Text;

namespace PCTool.Core.Framework;

/// <summary>
/// Nhật ký thao tác: hiển thị trong app và ghi ra file để xem lại.
/// Giữ file log mở suốt phiên (ghi xong từng dòng là đẩy xuống đĩa ngay) thay vì mở/đóng file cho mỗi dòng,
/// vì mỗi lần mở file trên máy yếu + HDD (và có diệt virus quét) rất tốn thời gian.
/// </summary>
public static class Logger
{
    private static readonly object Gate = new();
    private static StreamWriter? _writer;
    private static string? _writerPath;

    public static string LogDir => AppPaths.LogDir;

    public static string LogFile => Path.Combine(LogDir, $"pctool-{DateTime.Now:yyyyMMdd}.log");

    /// <summary>UI đăng ký để nhận dòng log mới.</summary>
    public static event Action<string>? LineWritten;

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("WARN", message);
    public static void Error(string message) => Write("ERROR", message);

    /// <summary>Đọc toàn bộ file log hôm nay (kể cả khi đang ghi). Trả về chuỗi rỗng nếu chưa có.</summary>
    public static string ReadToday()
    {
        var path = LogFile;
        lock (Gate)
        {
            try { _writer?.Flush(); } catch (IOException) { }
            if (!File.Exists(path)) return "";
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var sr = new StreamReader(fs, Encoding.UTF8);
            return sr.ReadToEnd();
        }
    }

    /// <summary>N dòng cuối của file log hôm nay.</summary>
    public static IReadOnlyList<string> Tail(int lines)
    {
        var text = ReadToday();
        if (text.Length == 0) return Array.Empty<string>();
        return text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).TakeLast(Math.Max(0, lines)).ToList();
    }

    private static void Write(string level, string message)
    {
        var line = $"{DateTime.Now:HH:mm:ss} [{level}] {message}";
        try
        {
            lock (Gate)
            {
                var path = LogFile;
                if (_writer == null || _writerPath != path)
                {
                    _writer?.Dispose();
                    _writer = null;
                    Directory.CreateDirectory(LogDir);
                    var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                    _writer = new StreamWriter(fs, new UTF8Encoding(false)) { AutoFlush = true };
                    _writerPath = path;
                }
                _writer.WriteLine(line);
            }
        }
        catch
        {
            // Không để lỗi ghi log làm hỏng app. Lần sau thử mở lại file.
            lock (Gate)
            {
                try { _writer?.Dispose(); } catch { }
                _writer = null;
                _writerPath = null;
            }
        }
        LineWritten?.Invoke(line);
    }
}
