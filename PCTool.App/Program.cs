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
        VelopackApp.Build().SetArgs(args).Run();
        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
