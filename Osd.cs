using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using WpfColor = System.Windows.Media.Color;

namespace RgbZentrale;

/// <summary>Kurze Einblendung unten in der Mitte, z. B. „Polarlicht · 60 %“. Nimmt weder Klicks noch den Fokus an.</summary>
public sealed class OsdWindow : Window
{
    private readonly TextBlock _title = new() { FontSize = 16, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _sub = new() { FontSize = 12, Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Border _track, _fill;
    private readonly DispatcherTimer _hide = new() { Interval = TimeSpan.FromSeconds(1.6) };
    private const double BarWidth = 200;

    public OsdWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        IsHitTestVisible = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        FontFamily = new FontFamily("Segoe UI");
        Left = Top = -4000;   // richtig gesetzt wird es, sobald die Größe feststeht

        _title.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        _sub.SetResourceReference(TextBlock.ForegroundProperty, "Text2");
        _fill = new Border { CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left };
        _fill.SetResourceReference(Border.BackgroundProperty, "Accent");
        _track = new Border
        {
            Width = BarWidth, Height = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 10, 0, 2),
            Background = new SolidColorBrush(WpfColor.FromArgb(0x30, 255, 255, 255)), Child = _fill,
        };
        Content = new Border
        {
            Background = new SolidColorBrush(WpfColor.FromArgb(0xF0, 0x17, 0x1A, 0x21)),
            BorderBrush = new SolidColorBrush(WpfColor.FromArgb(0x30, 255, 255, 255)),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(22, 13, 22, 13), MinWidth = 180,
            Child = new StackPanel { Children = { _title, _sub, _track } },
        };
        _hide.Tick += (_, _) => FadeOut();
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            const int ExStyle = -20, NoActivate = 0x08000000, Transparent = 0x20, ToolWindow = 0x80;
            SetWindowLong(hwnd, ExStyle, GetWindowLong(hwnd, ExStyle) | NoActivate | Transparent | ToolWindow);
        };
    }

    /// <param name="level">0…1 = Balken darunter, null = ohne.</param>
    public void Display(string title, string sub, double? level)
    {
        _title.Text = title;
        _sub.Text = sub;
        _sub.Visibility = sub == "" ? Visibility.Collapsed : Visibility.Visible;
        _track.Visibility = level == null ? Visibility.Collapsed : Visibility.Visible;
        _fill.Width = BarWidth * Math.Clamp(level ?? 0, 0, 1);
        BeginAnimation(OpacityProperty, null);
        Opacity = 1;
        Show();
        UpdateLayout();
        Place();
        _hide.Stop();
        _hide.Start();
    }

    private void FadeOut()
    {
        _hide.Stop();
        if (!SystemParameters.ClientAreaAnimation) { Hide(); return; }
        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(250));
        fade.Completed += (_, _) => { if (!_hide.IsEnabled) Hide(); };   // inzwischen neu gezeigt → stehen lassen
        BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>Auf den Bildschirm, auf dem gerade gearbeitet wird; in echten Pixeln, damit es bei jeder Skalierung stimmt.</summary>
    private void Place()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (!GetWindowRect(hwnd, out var r)) return;
        var area = System.Windows.Forms.Screen.FromHandle(GetForegroundWindow()).WorkingArea;
        int w = r.Right - r.Left, h = r.Bottom - r.Top;
        SetWindowPos(hwnd, new IntPtr(-1), area.Left + (area.Width - w) / 2, area.Bottom - h - area.Height / 14, 0, 0, 0x1 | 0x10);   // Größe lassen, nicht aktivieren
    }

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hwnd, int index, int value);
}
