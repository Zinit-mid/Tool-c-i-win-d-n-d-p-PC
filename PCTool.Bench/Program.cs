using System.Diagnostics;
using System.Text;
using PCTool.Core.Folders;
using PCTool.Core.Framework;
using PCTool.Core.Optimize;
using PCTool.Core.Uninstall;
using PCTool.Core.Windows;

// Đo cách CŨ và cách MỚI trên cùng một máy (máy Windows của GitHub Actions: nhanh hơn máy yếu nhiều,
// nên chỉ xem TỈ LỆ cũ/mới, không xem số tuyệt đối). Kết quả in ra dạng bảng Markdown.
var rows = new List<(string Name, double Old, double New, string Note)>();
var root = Path.Combine(Path.GetTempPath(), "pctool-bench-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);

static double Ms(Action a)
{
    a();                       // chạy làm nóng (đĩa, JIT)
    var sw = Stopwatch.StartNew();
    a();
    return sw.Elapsed.TotalMilliseconds;
}

static async Task<double> MsAsync(Func<Task> a)
{
    await a();
    var sw = Stopwatch.StartNew();
    await a();
    return sw.Elapsed.TotalMilliseconds;
}

void Add(string name, double o, double n, string note = "")
{
    rows.Add((name, o, n, note));
    Console.Error.WriteLine($"{name}: cũ {o:0} ms, mới {n:0} ms");
}

try
{
    // 1. Nhật ký: mở/đóng file mỗi dòng (cũ) và giữ file mở (mới).
    const int lines = 3000;
    var oldLog = Path.Combine(root, "old.log");
    Add($"Ghi {lines} dòng nhật ký",
        Ms(() => { for (int i = 0; i < lines; i++) File.AppendAllText(oldLog, $"12:00:00 [INFO] dòng thử {i}" + Environment.NewLine); }),
        Ms(() => { for (int i = 0; i < lines; i++) Logger.Info($"[BENCH] dòng thử {i}"); }));

    // 2. Quét rác: lấy tên file rồi đọc lại thông tin (cũ) và lấy dung lượng ngay khi duyệt (mới).
    var junk = Directory.CreateDirectory(Path.Combine(root, "junk"));
    for (int d = 0; d < 40; d++)
    {
        var sub = Directory.CreateDirectory(Path.Combine(junk.FullName, "d" + d));
        for (int f = 0; f < 250; f++) File.WriteAllBytes(Path.Combine(sub.FullName, $"f{f}.tmp"), new byte[64]);
    }
    var opt = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
    var item = new CleanupItem { Name = "Bench", Description = "", Paths = new[] { junk.FullName } };
    Add("Quét rác 10.000 file",
        Ms(() => { long s = 0; foreach (var f in Directory.EnumerateFiles(junk.FullName, "*", opt)) s += new FileInfo(f).Length; }),
        Ms(() => CleanupScanner.Scan(item, CancellationToken.None)));

    // 3. File trùng: 3 cặp file 40 MB cùng dung lượng, khác phần đầu. Cũ: băm toàn bộ. Mới: so 64 KB đầu/cuối trước.
    var dup = Directory.CreateDirectory(Path.Combine(root, "dup"));
    var rnd = new Random(1);
    for (int i = 0; i < 6; i++)
    {
        var b = new byte[40 * 1024 * 1024];
        rnd.NextBytes(b);
        File.WriteAllBytes(Path.Combine(dup.FullName, $"video{i}.bin"), b);
    }
    Add("Tìm file trùng (6 file 40 MB cùng dung lượng)",
        Ms(() => DuplicateScanner.Scan(dup.FullName, CancellationToken.None, DuplicateScanner.Sha256)),
        Ms(() => DuplicateScanner.Scan(dup.FullName, CancellationToken.None)));

    // 4. Danh sách phần mềm đã cài: PowerShell (cũ) và đọc Registry trực tiếp (mới).
    int nOld = 0, nNew = 0;
    var oldMs = await MsAsync(async () => nOld = (await InstalledProgramsScanner.RunAsync((s, c) => PowerShellRunner.RunAsync(s, c), CancellationToken.None)).Count);
    var newMs = await MsAsync(async () => nNew = (await InstalledProgramsScanner.RunAsync(null, CancellationToken.None)).Count);
    Add("Đọc danh sách phần mềm đã cài", oldMs, newMs, $"cũ {nOld} mục, mới {nNew} mục");

    // 5. Quét lỗi máy: 4 phép PowerShell chạy riêng lần lượt (cũ) và gộp một lần (mới, dùng khi máy yếu).
    ICheck[] Checks() => new ICheck[] { new MemoryCheck(), new StartupCheck(), new NetworkCheck(), new WindowsUpdateCheck() };
    int fOld = 0, fNew = 0, eOld = 0, eNew = 0;
    var sOld = await MsAsync(async () => { var r = await ScanRunner.RunAsync(Checks(), null, CancellationToken.None); fOld = r.Findings.Count; eOld = r.Failures.Count; });
    var sNew = await MsAsync(async () => { var r = await ScanRunner.RunAsync(ScriptBatch.Wrap(Checks()), null, CancellationToken.None); fNew = r.Findings.Count; eNew = r.Failures.Count; });
    var sPar = await MsAsync(async () => await ScanRunner.RunAsync(Checks(), null, CancellationToken.None, 3));
    Add("Quét lỗi máy, 4 phép PowerShell (gộp script)", sOld, sNew, $"phát hiện cũ {fOld}/mới {fNew}, lỗi cũ {eOld}/mới {eNew}");
    Add("Quét lỗi máy, 4 phép PowerShell (3 phép cùng lúc)", sOld, sPar);
}
finally
{
    try { Directory.Delete(root, true); } catch { }
}

var md = new StringBuilder();
md.AppendLine("## Đo trước/sau (máy Windows của GitHub Actions)");
md.AppendLine();
md.AppendLine($"CPU {Environment.ProcessorCount} luồng. Mỗi phép chạy 2 lần, lấy lần 2. Chỉ nên xem tỉ lệ, máy yếu thật sẽ chậm hơn nhiều.");
md.AppendLine();
md.AppendLine("| Tác vụ | Cách cũ | Cách mới | Nhanh hơn | Ghi chú |");
md.AppendLine("|---|---:|---:|---:|---|");
foreach (var (n, o, nw, note) in rows)
    md.AppendLine($"| {n} | {o:0} ms | {nw:0} ms | {(nw > 0 ? o / nw : 0):0.0} lần | {note} |");
Console.WriteLine(md.ToString());
var summary = Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY");
if (!string.IsNullOrEmpty(summary)) File.AppendAllText(summary, md.ToString());
return 0;
