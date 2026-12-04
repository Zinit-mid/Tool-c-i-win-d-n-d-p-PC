using System.Windows;
using PCTool.Core.Framework;
using Velopack;

namespace PCTool;

/// <summary>
/// Điểm khởi động. VelopackApp phải chạy ĐẦU TIÊN: khi app được cài bằng Setup.exe/Portable.zip của Velopack,
/// Velopack gọi lại exe với tham số riêng (sau cài, trước gỡ...) và thoát ngay. Chạy file PCTool.exe như cũ thì không làm gì.
/// </summary>
public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        VelopackApp.Build().SetArgs(args).Run();   // các bước cài/gỡ của Velopack chạy ở quyền thường rồi thoát tại đây

        // Manifest để asInvoker: app tự xin quyền Admin (trước đây manifest bắt buộc Admin làm trình cài Velopack báo lỗi).
        if (!Elevation.IsAdmin())
        {
            var exe = Environment.ProcessPath;
            bool already = args.Contains(Elevation.Marker);   // đã xin một lần mà vẫn không có quyền: không lặp vô hạn
            if (already || exe == null || !Elevation.RelaunchAsAdmin(exe, args.Append(Elevation.Marker).ToList()))
                MessageBox.Show("PCTool cần quyền Administrator để sửa máy. Hãy mở lại và bấm \"Có\" (Yes) ở hộp hỏi quyền.",
                    "PCTool", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
