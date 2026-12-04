using System.Diagnostics;
using System.Security.Principal;
using System.Text;

namespace PCTool.Core.Framework;

/// <summary>
/// App tự xin quyền Admin khi mở (thay cho requireAdministrator trong manifest), để trình cài Velopack
/// chạy được app ở quyền thường lúc cài/cập nhật/gỡ.
/// </summary>
public static class Elevation
{
    /// <summary>Tham số đánh dấu "đây là lần mở lại sau khi xin quyền", để không xin lặp đi lặp lại.</summary>
    public const string Marker = "--pctool-elevated";

    public static bool IsAdmin()
    {
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    /// <summary>Mở lại chính exe này với quyền Admin (hộp UAC). False nếu người dùng bấm Không hoặc không mở được.</summary>
    public static bool RelaunchAsAdmin(string exe, IReadOnlyList<string> args)
    {
        try
        {
            Process.Start(new ProcessStartInfo(exe, JoinArgs(args)) { UseShellExecute = true, Verb = "runas", WorkingDirectory = Path.GetDirectoryName(exe) ?? "" });
            return true;
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            Logger.Warn("Không mở lại được với quyền Admin: " + ex.Message);
            return false;
        }
    }

    /// <summary>Ghép tham số theo đúng quy tắc của Windows (CommandLineToArgvW) để chương trình mới nhận lại y nguyên.</summary>
    public static string JoinArgs(IEnumerable<string> args) => string.Join(" ", args.Select(Quote));

    public static string Quote(string a)
    {
        if (a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '\n', '\v', '"' }) < 0) return a;
        var sb = new StringBuilder("\"");
        int slashes = 0;
        foreach (var c in a)
        {
            if (c == '\\') { slashes++; continue; }
            if (c == '"') sb.Append('\\', slashes * 2 + 1).Append('"');
            else sb.Append('\\', slashes).Append(c);
            slashes = 0;
        }
        sb.Append('\\', slashes * 2).Append('"');
        return sb.ToString();
    }
}
