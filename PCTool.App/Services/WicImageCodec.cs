using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PCTool.Core.Images;

namespace PCTool.Services;

/// <summary>
/// Đọc/ghi ảnh bằng WIC có sẵn trong Windows (qua WPF), không cần thư viện ngoài. Ý tưởng theo Image Resizer của PowerToys (MIT).
/// Mỗi lần chạy trên một luồng STA riêng vì đối tượng WPF đòi STA.
/// </summary>
internal sealed class WicImageCodec : IImageCodec
{
    private static T OnSta<T>(Func<T> work)
    {
        T result = default!;
        Exception? error = null;
        var t = new Thread(() =>
        {
            try { result = work(); }
            catch (Exception ex) { error = ex; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.IsBackground = true;
        t.Start();
        t.Join();
        if (error is null) return result;
        if (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) throw error;
        throw new InvalidOperationException("Không đọc/ghi được ảnh (định dạng máy chưa hỗ trợ hoặc file hỏng).", error);
    }

    private static BitmapFrame Open(string path, BitmapCacheOption cache)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var dec = BitmapDecoder.Create(fs, BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.PreservePixelFormat, cache);
        return dec.Frames[0];
    }

    private static int Orientation(BitmapFrame f)
    {
        try
        {
            if (f.Metadata is BitmapMetadata m && m.ContainsQuery("System.Photo.Orientation") && m.GetQuery("System.Photo.Orientation") is ushort o)
                return o is >= 1 and <= 8 ? o : 1;
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException) { }
        return 1;
    }

    public (int Width, int Height) Probe(string path) => OnSta(() =>
    {
        var f = Open(path, BitmapCacheOption.OnLoad);
        return Orientation(f) is 5 or 6 or 7 or 8 ? (f.PixelHeight, f.PixelWidth) : (f.PixelWidth, f.PixelHeight);
    });

    public void Write(string src, string dst, int width, int height, ImageOutFormat format, int jpegQuality) => OnSta(() =>
    {
        var frame = Open(src, BitmapCacheOption.OnLoad);
        int o = Orientation(frame);
        BitmapSource img = frame;
        // EXIF: 2 lật ngang, 3 xoay 180, 4 lật dọc, 5 lật + xoay 270, 6 xoay 90, 7 lật + xoay 90, 8 xoay 270 (theo chiều kim đồng hồ).
        var tg = new TransformGroup();
        if (o is 2 or 4 or 5 or 7) tg.Children.Add(new ScaleTransform(-1, 1));
        double angle = o switch { 3 or 4 => 180, 6 or 7 => 90, 5 or 8 => 270, _ => 0 };
        if (angle != 0) tg.Children.Add(new RotateTransform(angle));
        if (tg.Children.Count > 0) img = new TransformedBitmap(img, tg);

        var dv = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.HighQuality);
        using (var dc = dv.RenderOpen())
        {
            if (format == ImageOutFormat.Jpeg) dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height)); // JPG không có nền trong suốt
            dc.DrawImage(img, new Rect(0, 0, width, height));
        }
        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);

        BitmapEncoder enc = format == ImageOutFormat.Png
            ? new PngBitmapEncoder()
            : new JpegBitmapEncoder { QualityLevel = jpegQuality };
        BitmapSource outImg = format == ImageOutFormat.Png ? rtb : new FormatConvertedBitmap(rtb, PixelFormats.Bgr24, null, 0);
        enc.Frames.Add(BitmapFrame.Create(outImg)); // khung mới, không chép EXIF/GPS
        var fs = new FileStream(dst, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try { enc.Save(fs); fs.Dispose(); }
        catch
        {
            fs.Dispose();
            try { File.Delete(dst); } catch (IOException) { }
            throw;
        }
        return true;
    });
}
