using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PackWhisper.Installer.UI;

/// <summary>Tiny helpers so the wizard pages stay readable; pages are built in code.</summary>
internal static class Ui
{
    public static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(0x2F, 0x6F, 0xEB));
    public static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(0x5B, 0x64, 0x76));
    public static readonly Brush Error = new SolidColorBrush(Color.FromRgb(0xC6, 0x28, 0x28));
    public static readonly Brush Ok = new SolidColorBrush(Color.FromRgb(0x2E, 0x7D, 0x32));
    public static readonly Brush Sidebar = new SolidColorBrush(Color.FromRgb(0x0B, 0x10, 0x20));
    public static readonly Brush SidebarText = new SolidColorBrush(Color.FromRgb(0xC9, 0xD1, 0xE0));

    public static StackPanel Stack(params UIElement[] children)
    {
        var panel = new StackPanel();
        foreach (var child in children) panel.Children.Add(child);
        return panel;
    }

    public static TextBlock Heading(string text) => new()
    {
        Text = text, FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12), TextWrapping = TextWrapping.Wrap,
    };

    public static TextBlock Text(string text, Brush? color = null, double size = 13, double bottom = 8) => new()
    {
        Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, bottom),
        Foreground = color ?? Brushes.Black,
    };

    public static CheckBox Check(string text, bool value, Action<bool> changed, bool enabled = true)
    {
        var box = new CheckBox
        {
            Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, IsChecked = value, IsEnabled = enabled,
            Margin = new Thickness(0, 4, 0, 4),
        };
        box.Checked += (_, _) => changed(true);
        box.Unchecked += (_, _) => changed(false);
        return box;
    }

    public static RadioButton Radio(string group, string title, string? description, bool value, Action selected, bool enabled = true)
    {
        var content = Stack(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold });
        if (description is not null) content.Children.Add(Text(description, Muted, 12, 0));
        var radio = new RadioButton { GroupName = group, Content = content, IsChecked = value, IsEnabled = enabled, Margin = new Thickness(0, 6, 0, 6) };
        radio.Checked += (_, _) => selected();
        return radio;
    }

    public static Button Button(string text, Action click, bool primary = false)
    {
        var button = new Button { Content = text, MinWidth = 96, Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 4, 8, 4) };
        if (primary)
        {
            button.Background = Accent;
            button.Foreground = Brushes.White;
            button.BorderBrush = Accent;
        }

        button.Click += (_, _) => click();
        return button;
    }

    public static WrapPanel Row(params UIElement[] children)
    {
        var panel = new WrapPanel { Margin = new Thickness(0, 4, 0, 4) };
        foreach (var child in children) panel.Children.Add(child);
        return panel;
    }

    public static TextBox Document(string text, double height) => new()
    {
        Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Height = height, FontFamily = new FontFamily("Consolas"),
        FontSize = 12, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 0, 0, 10),
    };
}
