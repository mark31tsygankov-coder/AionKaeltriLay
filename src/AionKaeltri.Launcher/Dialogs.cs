using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace AionKaeltri.Launcher;

/// <summary>Окна сообщений в фирменном стиле (вместо стандартного MessageBox).</summary>
public static class Dialogs
{
    public static void Info(Window? owner, string title, string text) => Show(owner, title, text, Loc.T("ok"), null);
    public static bool Confirm(Window? owner, string title, string text) => Show(owner, title, text, Loc.T("yes"), Loc.T("no"));

    private static bool Show(Window? owner, string title, string text, string yes, string? no)
    {
        Brush B(string k) => (Brush)Application.Current.FindResource(k);
        var w = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.Height,
            Width = 480, ShowInTaskbar = false, Background = B("BlackBrush"),
            BorderBrush = B("GoldBorderBrush"), BorderThickness = new Thickness(1),
            Owner = owner != null && owner.IsVisible ? owner : null,
            WindowStartupLocation = owner != null && owner.IsVisible ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
        };
        var root = new StackPanel { Margin = new Thickness(28, 22, 28, 22) };
        root.Children.Add(new TextBlock { Text = title.ToUpperInvariant(), Foreground = B("GoldBrush"), FontFamily = (FontFamily)Application.Current.FindResource("TitleFont"), FontSize = 18, FontWeight = FontWeights.Bold });
        root.Children.Add(new Border { Height = 1, Background = B("GoldBorderBrush"), Margin = new Thickness(0, 10, 0, 14) });
        root.Children.Add(new TextBlock { Text = text, Foreground = B("WhiteBrush"), FontSize = 14, TextWrapping = TextWrapping.Wrap });
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
        var result = false;
        if (no != null)
        {
            var nb = new Button { Content = no, Style = (Style)Application.Current.FindResource("GhostButton"), Height = 36, MinWidth = 100, Margin = new Thickness(0, 0, 12, 0) };
            nb.Click += (_, _) => { result = false; w.Close(); };
            row.Children.Add(nb);
        }
        var yb = new Button { Content = yes, Style = (Style)Application.Current.FindResource("GoldButton"), Height = 36, MinWidth = 100 };
        yb.Click += (_, _) => { result = true; w.Close(); };
        row.Children.Add(yb);
        root.Children.Add(row);
        w.Content = root;
        w.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) w.DragMove(); };
        w.KeyDown += (_, e) => { if (e.Key == Key.Escape) { result = false; w.Close(); } };
        w.ShowDialog();
        return result;
    }

}
