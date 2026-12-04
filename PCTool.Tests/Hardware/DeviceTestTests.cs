using PCTool.Core.Hardware;

namespace PCTool.Tests.Hardware;

public class DeviceTestTests
{
    [Fact]
    public void KeyboardLayout_NamesAreUnique_AndRowsNotEmpty()
    {
        var names = KeyboardLayout.All.Select(k => k.KeyName).ToList();
        Assert.Equal(names.Count, names.Distinct().Count());
        Assert.Equal(6, KeyboardLayout.Rows.Count);
        Assert.All(KeyboardLayout.All, k => Assert.True(k.Width >= 1 && k.Label.Length > 0));
        Assert.Contains("Return", names);
        Assert.Contains("Snapshot", names);
    }

    [Theory]
    [MemberData(nameof(KeyNames))]
    public void KeyboardLayout_NamesExistInWpfKeyEnum(string name)
        => Assert.Contains(name, WpfKeyNames);

    public static IEnumerable<object[]> KeyNames() => KeyboardLayout.All.Select(k => new object[] { k.KeyName });

    // Tên trong System.Windows.Input.Key (Core không tham chiếu WPF nên ghi tay để bắt lỗi gõ sai tên).
    private static readonly HashSet<string> WpfKeyNames = new((
        "Escape F1 F2 F3 F4 F5 F6 F7 F8 F9 F10 F11 F12 Snapshot Scroll Pause Oem3 D0 D1 D2 D3 D4 D5 D6 D7 D8 D9 OemMinus OemPlus Back Insert Home PageUp " +
        "Tab Q W E R T Y U I O P OemOpenBrackets Oem6 Oem5 Delete End Next Capital A S D F G H J K L Oem1 OemQuotes Return " +
        "LeftShift Z X C V B N M OemComma OemPeriod OemQuestion RightShift Up LeftCtrl LWin LeftAlt Space RightAlt Apps RightCtrl Left Down Right")
        .Split(' '));

    [Fact]
    public void KeyTestState_TracksPressedAndOthers()
    {
        var s = new KeyTestState();
        Assert.Equal(0, s.Tested);
        Assert.True(s.Press("A"));
        Assert.True(s.Press("A"));
        Assert.False(s.Press("VolumeUp"));
        Assert.False(s.Press(""));
        Assert.Equal(1, s.Tested);
        Assert.Contains("VolumeUp", s.Others);
        Assert.True(s.WasPressed("A"));
        Assert.DoesNotContain(s.Untested, k => k.KeyName == "A");
        Assert.Contains($"1/{s.Total}", s.Summary());
        foreach (var k in KeyboardLayout.All) s.Press(k.KeyName);
        Assert.Contains("ổn", s.Summary());
        s.Reset();
        Assert.Equal(0, s.Tested);
        Assert.Empty(s.Others);
    }

    [Fact]
    public void MouseTestState_CountsButtonsWheelAndSummary()
    {
        var m = new MouseTestState();
        Assert.Contains("Chuột trái", m.Summary());
        m.Click("Left"); m.Click("Right"); m.Click("Bogus");
        Assert.Contains("con lăn", m.Summary());
        m.Wheel(120); m.Wheel(-120); m.Wheel(0);
        m.DoubleClick();
        Assert.Equal(1, m.Clicks("Left"));
        Assert.Equal(0, m.Clicks("Bogus"));
        Assert.Equal(1, m.WheelUp);
        Assert.Equal(1, m.WheelDown);
        Assert.DoesNotContain("Chưa thấy", m.Summary());
        m.Reset();
        Assert.Equal(0, m.Clicks("Right"));
        Assert.Equal(0, m.DoubleClicks);
    }

    [Theory]
    [InlineData(SpeakerChannel.Left, true, false)]
    [InlineData(SpeakerChannel.Right, false, true)]
    [InlineData(SpeakerChannel.Both, true, true)]
    public void ToneWav_ValidHeader_AndOnlyChosenChannelSounds(SpeakerChannel ch, bool left, bool right)
    {
        var wav = ToneWav.Create(440, 0.5, ch);
        int frames = (int)(ToneWav.SampleRate * 0.5);
        Assert.Equal(44 + frames * 4, wav.Length);
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal("WAVE", System.Text.Encoding.ASCII.GetString(wav, 8, 4));
        Assert.Equal(wav.Length - 8, BitConverter.ToInt32(wav, 4));
        Assert.Equal(2, BitConverter.ToInt16(wav, 22));
        Assert.Equal(ToneWav.SampleRate, BitConverter.ToInt32(wav, 24));
        Assert.Equal(frames * 4, BitConverter.ToInt32(wav, 40));

        int maxL = 0, maxR = 0;
        for (int i = 0; i < frames; i++)
        {
            maxL = Math.Max(maxL, Math.Abs((int)BitConverter.ToInt16(wav, 44 + i * 4)));
            maxR = Math.Max(maxR, Math.Abs((int)BitConverter.ToInt16(wav, 46 + i * 4)));
        }
        Assert.Equal(left, maxL > 1000);
        Assert.Equal(right, maxR > 1000);
        Assert.True(maxL <= short.MaxValue / 2 + 1 && maxR <= short.MaxValue / 2 + 1);   // âm lượng 50%, không chói
        Assert.Equal(0, BitConverter.ToInt16(wav, 44));   // bắt đầu từ im lặng (không có tiếng "bụp")
    }

    [Theory]
    [InlineData(10, 1)]
    [InlineData(440, 0)]
    [InlineData(440, 11)]
    public void ToneWav_RejectsBadInput(double hz, double sec)
        => Assert.Throws<ArgumentOutOfRangeException>(() => ToneWav.Create(hz, sec, SpeakerChannel.Both));
}
