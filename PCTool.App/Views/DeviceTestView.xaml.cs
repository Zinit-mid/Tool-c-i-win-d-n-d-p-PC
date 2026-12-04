using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PCTool.Core.Framework;
using PCTool.Core.Hardware;

namespace PCTool.Views;

public partial class DeviceTestView : UserControl
{
    private const double Unit = 40;
    private static readonly Brush Idle = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF));
    private static readonly Brush Done = new SolidColorBrush(Color.FromRgb(0x2E, 0xA0, 0x43));
    private static readonly Brush Edge = new SolidColorBrush(Color.FromRgb(0xB0, 0xB8, 0xC4));

    private readonly KeyTestState _keys = new();
    private readonly MouseTestState _mouse = new();
    private readonly Dictionary<string, List<Border>> _caps = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TextBlock> _mouseLabels = new(StringComparer.Ordinal);
    private SoundPlayer? _player;
    private MemoryStream? _sound;

    public DeviceTestView()
    {
        InitializeComponent();
        BuildKeyboard();
        BuildMouse();
        PreviewKeyDown += OnKey;
        PreviewKeyUp += OnKey;   // PrtSc chỉ báo lúc nhả phím
        Unloaded += (_, _) => StopSound();
    }

    // ---------- Bàn phím ----------
    private void BuildKeyboard()
    {
        foreach (var row in KeyboardLayout.Rows)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            foreach (var k in row)
            {
                var cap = new Border
                {
                    Width = Unit * k.Width - 4, Height = Unit - 4, Margin = new Thickness(2),
                    Background = Idle, BorderBrush = Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4),
                    Child = new TextBlock { Text = k.Label, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontSize = 12 }
                };
                if (!_caps.TryGetValue(k.KeyName, out var list)) _caps[k.KeyName] = list = new List<Border>();
                list.Add(cap);
                panel.Children.Add(cap);
            }
            KeyRows.Children.Add(panel);
        }
    }

    private void KeyArea_MouseDown(object sender, MouseButtonEventArgs e) => KeyArea.Focus();

    private void KeyArea_FocusChanged(object sender, KeyboardFocusChangedEventArgs e)
    {
        KeyArea.BorderBrush = KeyArea.IsKeyboardFocusWithin ? Done : new SolidColorBrush(Color.FromRgb(0x00, 0x78, 0xD4));
        if (KeyArea.IsKeyboardFocusWithin) KeyStatus.Text = "Đang nghe phím... " + _keys.Summary();
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (!KeyArea.IsKeyboardFocusWithin) return;
        var key = e.Key switch
        {
            Key.System => e.SystemKey,
            Key.ImeProcessed => e.ImeProcessedKey,
            Key.DeadCharProcessed => e.DeadCharProcessedKey,
            _ => e.Key
        };
        e.Handled = true;   // để Tab, Alt, Alt+F4... không làm việc khác trong lúc test
        var name = key.ToString();
        if (_keys.Press(name) && _caps.TryGetValue(name, out var caps))
            foreach (var c in caps) { c.Background = Done; ((TextBlock)c.Child).Foreground = Brushes.White; }
        var others = _keys.Others.Count > 0 ? " Phím khác đã nhận: " + string.Join(", ", _keys.Others.Take(8)) + "." : "";
        KeyStatus.Text = $"Vừa bấm: {name}. " + _keys.Summary() + others;
    }

    private void ResetKeys_Click(object sender, RoutedEventArgs e)
    {
        _keys.Reset();
        foreach (var c in _caps.Values.SelectMany(l => l)) { c.Background = Idle; ((TextBlock)c.Child).Foreground = Brushes.Black; }
        KeyStatus.Text = "Đã làm lại. Bấm vào khung trên rồi gõ từng phím.";
        KeyArea.Focus();
    }

    // ---------- Chuột ----------
    private void BuildMouse()
    {
        foreach (var b in MouseTestState.Buttons)
        {
            var t = new TextBlock { Margin = new Thickness(0, 0, 16, 2) };
            _mouseLabels[b] = t;
            MouseButtons.Children.Add(t);
        }
        var extra = new TextBlock { Margin = new Thickness(0, 0, 16, 2) };
        _mouseLabels["_extra"] = extra;
        MouseButtons.Children.Add(extra);
        ShowMouse();
    }

    private void ShowMouse()
    {
        foreach (var b in MouseTestState.Buttons)
        {
            int n = _mouse.Clicks(b);
            _mouseLabels[b].Text = $"{(n > 0 ? "✔" : "○")} {MouseTestState.Label(b)}: {n}";
            _mouseLabels[b].Foreground = n > 0 ? Done : Brushes.Gray;
        }
        _mouseLabels["_extra"].Text = $"Nhấp đúp: {_mouse.DoubleClicks}   Lăn lên: {_mouse.WheelUp}   Lăn xuống: {_mouse.WheelDown}";
        MouseStatus.Text = _mouse.Summary();
    }

    private void MouseArea_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _mouse.Click(e.ChangedButton.ToString());
        if (e.ClickCount == 2) _mouse.DoubleClick();
        e.Handled = true;
        ShowMouse();
    }

    private void MouseArea_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        _mouse.Wheel(e.Delta);
        e.Handled = true;
        ShowMouse();
    }

    private void MouseArea_ContextMenuOpening(object sender, ContextMenuEventArgs e) => e.Handled = true;

    private void ResetMouse_Click(object sender, RoutedEventArgs e) { _mouse.Reset(); ShowMouse(); }

    // ---------- Loa ----------
    private void Play(double hz, SpeakerChannel ch, string what)
    {
        try
        {
            StopSound();
            _sound = new MemoryStream(ToneWav.Create(hz, 1.5, ch));
            _player = new SoundPlayer(_sound);
            _player.Play();   // phát nền, không chặn giao diện
            SpeakerStatus.Text = $"Đang phát: {what}.";
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or ArgumentException)
        {
            SpeakerStatus.Text = "Không phát được âm thanh: " + ex.Message + ". Kiểm tra máy có loa/tai nghe và driver âm thanh.";
            Logger.Warn("Test loa lỗi: " + ex.Message);
        }
    }

    private void StopSound()
    {
        try { _player?.Stop(); } catch (InvalidOperationException) { }
        _player?.Dispose(); _player = null;
        _sound?.Dispose(); _sound = null;
    }

    private void SpeakerLeft_Click(object sender, RoutedEventArgs e) => Play(660, SpeakerChannel.Left, "loa TRÁI");
    private void SpeakerRight_Click(object sender, RoutedEventArgs e) => Play(660, SpeakerChannel.Right, "loa PHẢI");
    private void SpeakerBoth_Click(object sender, RoutedEventArgs e) => Play(440, SpeakerChannel.Both, "cả hai loa");
    private void SpeakerLow_Click(object sender, RoutedEventArgs e) => Play(80, SpeakerChannel.Both, "tiếng trầm 80 Hz (loa rè sẽ nghe lạo xạo)");
    private void SpeakerStop_Click(object sender, RoutedEventArgs e) { StopSound(); SpeakerStatus.Text = "Đã dừng."; }
}
