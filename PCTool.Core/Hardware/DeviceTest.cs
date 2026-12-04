using System.Text;

namespace PCTool.Core.Hardware;

/// <summary>Một phím trên bàn phím vẽ ở màn "Test phím, chuột, loa". KeyName là tên trong enum System.Windows.Input.Key; Width tính theo ô phím thường.</summary>
public sealed record KeyCap(string Label, string KeyName, double Width = 1);

/// <summary>Bố cục bàn phím (khu chính, kiểu laptop/desktop phổ biến). Chỉ là dữ liệu, không đụng hệ thống.</summary>
public static class KeyboardLayout
{
    private static KeyCap K(string label, string? name = null, double w = 1) => new(label, name ?? label, w);

    public static IReadOnlyList<IReadOnlyList<KeyCap>> Rows { get; } = new IReadOnlyList<KeyCap>[]
    {
        new[] { K("Esc", "Escape"), K("F1"), K("F2"), K("F3"), K("F4"), K("F5"), K("F6"), K("F7"), K("F8"), K("F9"), K("F10"), K("F11"), K("F12"),
                K("PrtSc", "Snapshot"), K("ScrLk", "Scroll"), K("Pause") },
        new[] { K("`", "Oem3"), K("1", "D1"), K("2", "D2"), K("3", "D3"), K("4", "D4"), K("5", "D5"), K("6", "D6"), K("7", "D7"), K("8", "D8"), K("9", "D9"), K("0", "D0"),
                K("-", "OemMinus"), K("=", "OemPlus"), K("Backspace", "Back", 2), K("Ins", "Insert"), K("Home"), K("PgUp", "PageUp") },
        new[] { K("Tab", null, 1.5), K("Q"), K("W"), K("E"), K("R"), K("T"), K("Y"), K("U"), K("I"), K("O"), K("P"), K("[", "OemOpenBrackets"), K("]", "Oem6"),
                K("\\", "Oem5", 1.5), K("Del", "Delete"), K("End"), K("PgDn", "Next") },
        new[] { K("Caps", "Capital", 1.75), K("A"), K("S"), K("D"), K("F"), K("G"), K("H"), K("J"), K("K"), K("L"), K(";", "Oem1"), K("'", "OemQuotes"),
                K("Enter", "Return", 2.25) },
        new[] { K("Shift", "LeftShift", 2.25), K("Z"), K("X"), K("C"), K("V"), K("B"), K("N"), K("M"), K(",", "OemComma"), K(".", "OemPeriod"), K("/", "OemQuestion"),
                K("Shift", "RightShift", 2.75), K("↑", "Up") },
        new[] { K("Ctrl", "LeftCtrl", 1.25), K("Win", "LWin", 1.25), K("Alt", "LeftAlt", 1.25), K("Space", "Space", 6.25), K("Alt", "RightAlt", 1.25),
                K("Menu", "Apps", 1.25), K("Ctrl", "RightCtrl", 1.25), K("←", "Left"), K("↓", "Down"), K("→", "Right") },
    };

    public static IEnumerable<KeyCap> All => Rows.SelectMany(r => r);
}

/// <summary>Ghi nhận phím nào đã bấm. Tên phím lạ (không có trên hình) vẫn đếm vào "phím khác".</summary>
public sealed class KeyTestState
{
    private readonly HashSet<string> _known = new(KeyboardLayout.All.Select(k => k.KeyName), StringComparer.Ordinal);
    private readonly HashSet<string> _pressed = new(StringComparer.Ordinal);
    private readonly HashSet<string> _other = new(StringComparer.Ordinal);

    public int Total => _known.Count;
    public int Tested => _pressed.Count;
    public IReadOnlyCollection<string> Others => _other;
    public bool WasPressed(string keyName) => _pressed.Contains(keyName);

    /// <summary>Trả true nếu là phím có trên hình (để tô màu).</summary>
    public bool Press(string keyName)
    {
        if (string.IsNullOrEmpty(keyName)) return false;
        if (_known.Contains(keyName)) { _pressed.Add(keyName); return true; }
        _other.Add(keyName);
        return false;
    }

    public IEnumerable<KeyCap> Untested => KeyboardLayout.All.Where(k => !_pressed.Contains(k.KeyName));

    public void Reset() { _pressed.Clear(); _other.Clear(); }

    public string Summary() => Tested == Total
        ? $"Đã bấm đủ {Total}/{Total} phím. Bàn phím ổn."
        : $"Đã bấm {Tested}/{Total} phím. Phím nào bấm mà không đổi màu là có thể bị liệt.";
}

/// <summary>Các nút chuột cần test và bộ đếm.</summary>
public sealed class MouseTestState
{
    public static readonly string[] Buttons = { "Left", "Right", "Middle", "XButton1", "XButton2" };
    private readonly Dictionary<string, int> _clicks = Buttons.ToDictionary(b => b, _ => 0, StringComparer.Ordinal);

    public int DoubleClicks { get; private set; }
    public int WheelUp { get; private set; }
    public int WheelDown { get; private set; }

    public int Clicks(string button) => _clicks.TryGetValue(button, out var n) ? n : 0;
    public void Click(string button) { if (_clicks.ContainsKey(button)) _clicks[button]++; }
    public void DoubleClick() => DoubleClicks++;
    public void Wheel(int delta) { if (delta > 0) WheelUp++; else if (delta < 0) WheelDown++; }
    public void Reset() { foreach (var b in Buttons) _clicks[b] = 0; DoubleClicks = WheelUp = WheelDown = 0; }

    public static string Label(string button) => button switch
    {
        "Left" => "Chuột trái",
        "Right" => "Chuột phải",
        "Middle" => "Nút giữa (bấm con lăn)",
        "XButton1" => "Nút bên (lùi)",
        "XButton2" => "Nút bên (tiến)",
        _ => button
    };

    public string Summary()
    {
        var missing = new[] { "Left", "Right" }.Where(b => Clicks(b) == 0).Select(Label).ToList();
        if (WheelUp + WheelDown == 0) missing.Add("con lăn");
        return missing.Count == 0
            ? "Chuột trái, phải và con lăn đều nhận. Nút giữa và nút bên chỉ cần nếu chuột có."
            : "Chưa thấy: " + string.Join(", ", missing) + ".";
    }
}

public enum SpeakerChannel { Left, Right, Both }

/// <summary>Tạo file WAV tiếng "bíp" (PCM 16-bit, stereo) trong bộ nhớ để thử loa trái/phải. Không ghi file, không cần thư viện.</summary>
public static class ToneWav
{
    public const int SampleRate = 44100;

    public static byte[] Create(double hz, double seconds, SpeakerChannel channel, double volume = 0.5)
    {
        if (hz is < 20 or > 20000) throw new ArgumentOutOfRangeException(nameof(hz));
        if (seconds is <= 0 or > 10) throw new ArgumentOutOfRangeException(nameof(seconds));
        volume = Math.Clamp(volume, 0, 1);
        int frames = (int)(SampleRate * seconds);
        int fade = Math.Min(frames / 2, SampleRate / 50);   // 20 ms vào/ra cho khỏi tiếng "bụp"
        int dataBytes = frames * 4;
        using var ms = new MemoryStream(44 + dataBytes);
        using var w = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true);
        w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + dataBytes); w.Write(Encoding.ASCII.GetBytes("WAVE"));
        w.Write(Encoding.ASCII.GetBytes("fmt ")); w.Write(16); w.Write((short)1); w.Write((short)2);
        w.Write(SampleRate); w.Write(SampleRate * 4); w.Write((short)4); w.Write((short)16);
        w.Write(Encoding.ASCII.GetBytes("data")); w.Write(dataBytes);
        for (int i = 0; i < frames; i++)
        {
            double env = i < fade ? (double)i / fade : i >= frames - fade ? (double)(frames - 1 - i) / fade : 1;
            var v = (short)(Math.Sin(2 * Math.PI * hz * i / SampleRate) * short.MaxValue * volume * env);
            w.Write(channel == SpeakerChannel.Right ? (short)0 : v);
            w.Write(channel == SpeakerChannel.Left ? (short)0 : v);
        }
        w.Flush();
        return ms.ToArray();
    }
}
