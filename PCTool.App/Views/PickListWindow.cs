using System.Windows;
using System.Windows.Controls;

namespace PCTool.Views;

/// <summary>Cửa sổ nhỏ cho người dùng tự tick các mục trước khi làm (dùng cho dọn Registry sót, mục gỡ hỏng).</summary>
internal sealed class PickListWindow : Window
{
    private readonly List<(CheckBox Box, object Item)> _rows = new();

    private PickListWindow(string title, string note, IEnumerable<(string Text, bool Checked, object Item)> items)
    {
        Title = title;
        Width = 760; Height = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var root = new DockPanel { Margin = new Thickness(12) };

        var top = new TextBlock { Text = note, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        var ok = new Button { Content = "Tiếp tục với mục đã tick", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
        var cancel = new Button { Content = "Hủy", Width = 80, IsCancel = true };
        ok.Click += (_, _) => DialogResult = true;
        buttons.Children.Add(ok); buttons.Children.Add(cancel);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);

        var list = new StackPanel();
        foreach (var (text, isChecked, item) in items)
        {
            var cb = new CheckBox { IsChecked = isChecked, Margin = new Thickness(0, 0, 0, 6), Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap } };
            _rows.Add((cb, item));
            list.Children.Add(cb);
        }
        root.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
    }

    public static List<T>? Pick<T>(Window? owner, string title, string note, IEnumerable<(string Text, bool Checked, T Item)> items) where T : notnull
    {
        var w = new PickListWindow(title, note, items.Select(i => (i.Text, i.Checked, (object)i.Item))) { Owner = owner };
        if (w.ShowDialog() != true) return null;
        return w._rows.Where(r => r.Box.IsChecked == true).Select(r => (T)r.Item).ToList();
    }
}
