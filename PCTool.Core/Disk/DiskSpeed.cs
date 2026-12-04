using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PCTool.Core.Disk;

public sealed record DiskSpeedResult(double SeqReadMBs, double SeqWriteMBs, double Rand4kReadMBs, double Rand4kWriteMBs,
    double Rand4kReadIops, double Rand4kWriteIops, long TestedBytes);

/// <param name="FileSizeMb">Dung lượng file thử (MB).</param>
/// <param name="SeqSecondsMax">Mỗi bước tuần tự dừng sớm sau chừng này giây (ổ quá chậm).</param>
/// <param name="RandomSeconds">Thời gian mỗi bước 4K ngẫu nhiên.</param>
/// <param name="Unbuffered">Bỏ qua bộ nhớ đệm của Windows (đo đúng tốc độ ổ). Test trên Linux đặt false.</param>
public sealed record DiskSpeedOptions(int FileSizeMb = 256, double SeqSecondsMax = 30, double RandomSeconds = 5, bool Unbuffered = true);

/// <summary>
/// Đo tốc độ ổ kiểu CrystalDiskMark: ghi/đọc tuần tự khối 1 MiB và đọc/ghi ngẫu nhiên khối 4 KiB (1 luồng, hàng đợi 1),
/// bỏ qua bộ nhớ đệm. Tự viết bằng .NET, không tải chương trình ngoài (DiskSpd của Microsoft chỉ là ý tưởng tham khảo,
/// bản chạy sẵn của nó kèm điều khoản riêng). Chỉ ghi vào MỘT file tạm trong thư mục riêng và luôn xóa đi sau khi đo.
/// </summary>
public static class DiskSpeedTest
{
    public const string FolderName = "PCTool-DoTocDo";
    public const string FileName = "pctool-speedtest.tmp";
    private const int Block = 1 << 20, Small = 4096, Align = 4096;
    private const FileOptions NoBuffering = (FileOptions)0x20000000;
    public const long ExtraFreeBytes = 1L << 30;

    public static string TestFolder(string driveRoot) => Path.Combine(driveRoot, FolderName);

    /// <summary>Vùng nhớ đã căn lề 4 KiB (bắt buộc khi bỏ qua bộ nhớ đệm), không cần unsafe.</summary>
    private sealed class AlignedBuffer
    {
        private readonly byte[] _arr;
        private readonly int _off;
        public AlignedBuffer(int size)
        {
            _arr = GC.AllocateArray<byte>(size + Align, pinned: true);
            long addr = Marshal.UnsafeAddrOfPinnedArrayElement(_arr, 0).ToInt64();
            _off = (int)((Align - addr % Align) % Align);
            Random.Shared.NextBytes(_arr); // dữ liệu ngẫu nhiên: ổ có nén (SandForce...) không "ăn gian" được
        }
        public Span<byte> Span(int len) => _arr.AsSpan(_off, len);
    }

    private static SafeFileHandle Open(string file, FileMode mode, bool unbuffered) =>
        File.OpenHandle(file, mode, FileAccess.ReadWrite, FileShare.None,
            unbuffered ? FileOptions.WriteThrough | NoBuffering : FileOptions.WriteThrough);

    public static void CheckFreeSpace(long available, int fileSizeMb)
    {
        long need = (long)fileSizeMb * 1024 * 1024 + ExtraFreeBytes;
        if (available < need)
            throw new InvalidOperationException($"Ổ còn trống quá ít để đo (cần ít nhất {need / (1024 * 1024):N0} MB).");
    }

    public static DiskSpeedResult Run(string folder, DiskSpeedOptions o, IProgress<string>? progress, CancellationToken ct)
    {
        if (o.FileSizeMb is < 16 or > 4096) throw new ArgumentException("Dung lượng file thử phải từ 16 MB đến 4 GB.");
        if (!Path.IsPathFullyQualified(folder)) throw new ArgumentException("Thư mục đo không hợp lệ.");
        bool created = !Directory.Exists(folder);
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, FileName);
        var buf = new AlignedBuffer(Block);
        long size = (long)o.FileSizeMb * 1024 * 1024;
        try
        {
            double seqWrite, seqRead;
            long written = 0;
            using (var h = Open(file, FileMode.Create, o.Unbuffered))
            {
                progress?.Report("Đang đo ghi tuần tự...");
                var sw = Stopwatch.StartNew();
                while (written < size && sw.Elapsed.TotalSeconds < o.SeqSecondsMax)
                {
                    ct.ThrowIfCancellationRequested();
                    RandomAccess.Write(h, buf.Span(Block), written);
                    written += Block;
                }
                if (!o.Unbuffered) RandomAccess.FlushToDisk(h);
                seqWrite = Mb(written, sw.Elapsed);
            }

            using (var h = Open(file, FileMode.Open, o.Unbuffered))
            {
                progress?.Report("Đang đo đọc tuần tự...");
                long read = 0;
                var sw = Stopwatch.StartNew();
                while (read < written && sw.Elapsed.TotalSeconds < o.SeqSecondsMax)
                {
                    ct.ThrowIfCancellationRequested();
                    int n = RandomAccess.Read(h, buf.Span(Block), read);
                    if (n <= 0) break;
                    read += n;
                }
                seqRead = Mb(read, sw.Elapsed);

                long slots = written / Small;
                progress?.Report("Đang đo đọc ngẫu nhiên 4K...");
                var (rr, rIops) = RandomPhase(h, buf, slots, o.RandomSeconds, write: false, ct);
                progress?.Report("Đang đo ghi ngẫu nhiên 4K...");
                var (rw, wIops) = RandomPhase(h, buf, slots, o.RandomSeconds, write: true, ct);
                return new DiskSpeedResult(seqRead, seqWrite, rr, rw, rIops, wIops, written);
            }
        }
        finally
        {
            try { File.Delete(file); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            if (created) try { Directory.Delete(folder); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static (double MBs, double Iops) RandomPhase(SafeFileHandle h, AlignedBuffer buf, long slots, double seconds, bool write, CancellationToken ct)
    {
        if (slots <= 0) return (0, 0);
        var rnd = new Random();
        long ops = 0;
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed.TotalSeconds < seconds)
        {
            if ((ops & 63) == 0) ct.ThrowIfCancellationRequested();
            long off = rnd.NextInt64(slots) * Small;
            if (write) RandomAccess.Write(h, buf.Span(Small), off);
            else RandomAccess.Read(h, buf.Span(Small), off);
            ops++;
        }
        var t = sw.Elapsed;
        return (Mb(ops * Small, t), t.TotalSeconds > 0 ? ops / t.TotalSeconds : 0);
    }

    private static double Mb(long bytes, TimeSpan t) => t.TotalSeconds <= 0 ? 0 : bytes / 1_000_000.0 / t.TotalSeconds;

    /// <summary>Nhận xét dễ hiểu từ số đo (ngưỡng ước lượng, không phải chuẩn tuyệt đối).</summary>
    public static IReadOnlyList<string> Explain(DiskSpeedResult r)
    {
        var list = new List<string>();
        list.Add(r.SeqReadMBs switch
        {
            >= 1500 => "Tốc độ của SSD NVMe: rất nhanh.",
            >= 300 => "Tốc độ của SSD SATA: nhanh, đủ cho mọi việc thường ngày.",
            >= 60 => "Tốc độ của ổ cơ HDD (hoặc SSD/USB chậm).",
            _ => "Rất chậm: ổ có thể đang lỗi, quá đầy, hoặc là USB/thẻ nhớ chậm."
        });
        if (r.Rand4kReadMBs < 2)
            list.Add("Đọc file nhỏ (4K) rất chậm: Windows khởi động và mở app sẽ lâu. Thay sang SSD sẽ nhanh hơn rõ rệt.");
        else if (r.Rand4kReadMBs < 15)
            list.Add("Đọc file nhỏ (4K) ở mức trung bình.");
        else
            list.Add("Đọc file nhỏ (4K) tốt.");
        if (r.SeqWriteMBs > 0 && r.SeqWriteMBs < r.SeqReadMBs / 5)
            list.Add("Ghi chậm hơn đọc nhiều: ổ có thể sắp đầy, hoặc là SSD giá rẻ đã hết bộ nhớ đệm.");
        return list;
    }
}
