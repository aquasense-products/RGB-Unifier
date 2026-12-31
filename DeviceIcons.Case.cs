using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace RgbZentrale;

/// <summary>Das PC-Gehäuse für gebündelte Geräte (seit 1.12.1): die Hülle und die Teile, wie sie darin sitzen.</summary>
public static partial class DeviceIcons
{
    /// <summary>Ein Teil im Gehäuse, genau so groß wie sein Platz. pieces = Lüfter untereinander bzw. Riegel nebeneinander.</summary>
    public static Icon CasePart(DeviceKind kind, double w, double h, int pieces)
    {
        var a = new Artist { W = w, H = h };
        switch (kind)
        {
            case DeviceKind.Mainboard: CaseBoard(a); break;
            case DeviceKind.Ram: CaseSticks(a, pieces); break;
            case DeviceKind.Gpu: CaseGpu(a); break;
            case DeviceKind.Fan: CaseFans(a, pieces); break;
            case DeviceKind.Cooler: CasePump(a); break;
            default: a.LightPath(new LineGeometry(new Point(3, h / 2), new Point(w - 3, h / 2)), 3.4, (int)Math.Max(4, w / 11), 0.16); break;
        }
        return a.Finish();
    }

    private static void CaseBoard(Artist a)
    {
        a.Body(Box(0.6, 0.6, a.W - 1.2, a.H - 1.2, 5));
        a.Part(Box(7, 9, 24, 60, 3));
        a.Part(Box(46, 6, 56, 7, 2));
        a.Part(Box(50, 20, 50, 50, 4));
        a.Deep(Box(60, 30, 30, 30, 2));
        a.EdgeLine(Draw("M66,36 L84,36 L84,54 L66,54 Z"));
        a.Part(Box(42, 82, 62, 11, 2.5));
        for (int i = 0; i < 4; i++) a.EdgeLine(Draw(FormattableString.Invariant($"M{38 + i * 5},{158 + i * 2.6} L{70 + i * 9},{158 + i * 2.6}")), 0.6);
        for (int i = 0; i < 6; i++) a.Light(Box(35, 11 + i * 9.6, 4.2, 7.6, 1.6));
        a.LightPath(new LineGeometry(new Point(9, a.H - 8), new Point(a.W - 9, a.H - 8)), 3.6, 14, 0.16);
    }

    private static void CaseSticks(Artist a, int pieces)
    {
        double step = a.W / pieces, w = Math.Min(10.5, step - 1.6), part = (a.H - 6) / 7;
        for (int i = 0; i < pieces; i++)
        {
            double x = i * step + (step - w) / 2;
            a.Body(Box(x, 0.6, w, a.H - 1.2, 2));
            for (int k = 0; k < 7; k++) a.Light(Box(x + w * 0.24, 3 + k * part + 0.4, w * 0.52, part - 0.8, 1));
        }
    }

    private static void CaseGpu(Artist a)
    {
        a.Body(Box(0.6, 0.6, a.W - 1.2, a.H - 1.2, Math.Min(7, a.H / 5)));
        double r = a.H * 0.31;
        foreach (double f in new[] { 0.19, 0.5, 0.81 })
        {
            a.Deep(Round(a.W * f, a.H * 0.6, r));
            Blades(a, a.W * f, a.H * 0.6, r * 0.84, 7, Math.Max(1, r * 0.1));
            a.Part(Round(a.W * f, a.H * 0.6, r * 0.28));
        }
        a.LightPath(new LineGeometry(new Point(8, a.H * 0.14), new Point(a.W - 8, a.H * 0.14)), Math.Min(4.4, a.H * 0.12), 16, 0.16);
    }

    private static void CaseFans(Artist a, int pieces)
    {
        for (int i = 0; i < pieces; i++)
        {
            double s = a.H / pieces, cx = a.W / 2, cy = (i + 0.5) * s, r = s / 2 - 1.2;
            a.Body(Box(cx - r, cy - r, 2 * r, 2 * r, r * 0.2));
            a.Deep(Round(cx, cy, r * 0.88));
            Blades(a, cx, cy, r * 0.7, 7, Math.Max(1, r * 0.1));
            a.Part(Round(cx, cy, r * 0.22));
            a.LightPath(new EllipseGeometry(new Point(cx, cy), r * 0.83, r * 0.83), Math.Max(1.6, r * 0.13), 16, 0.14);
        }
    }

    private static void CasePump(Artist a)
    {
        double c = a.W / 2;
        a.Body(Round(c, c, c - 1));
        a.LightPath(new EllipseGeometry(new Point(c, c), c * 0.76, c * 0.76), c * 0.15, 16, 0.16);
        a.Deep(Round(c, c, c * 0.56));
        a.Light(Round(c, c, c * 0.18));
    }

    private static void Blades(Artist a, double cx, double cy, double r, int count, double thickness)
    {
        for (int i = 0; i < count; i++)
        {
            double t = i * Math.Tau / count;
            Point At(double f, double turn) => new(cx + r * f * Math.Cos(t + turn), cy + r * f * Math.Sin(t + turn));
            Point p0 = At(0.3, 0), p1 = At(0.7, 0.2), p2 = At(1, 0.65);
            a.Line(Draw(FormattableString.Invariant($"M{p0.X:0.00},{p0.Y:0.00} Q{p1.X:0.00},{p1.Y:0.00} {p2.X:0.00},{p2.Y:0.00}")), thickness);
        }
    }

    private static readonly Brush CaseFill = Freeze(new LinearGradientBrush(Color.FromRgb(0x1D, 0x21, 0x2A), Color.FromRgb(0x10, 0x13, 0x18), 90));
    private static readonly Brush CaseInside = Freeze(new SolidColorBrush(Color.FromRgb(0x09, 0x0B, 0x0F)));
    private static readonly Brush DarkLight = Freeze(new SolidColorBrush(Color.FromRgb(0x1B, 0x20, 0x28)));

    /// <summary>
    /// Die Hülle samt Beschriftung. Was im Bündel fehlt (Mainboard, RAM, Lüfter), steht dunkel darin, damit es wie ein PC aussieht.
    /// Rim ist der Rand, der bei der Auswahl seine Farbe wechselt.
    /// </summary>
    public static (FrameworkElement View, Shape Rim) CaseShell(IReadOnlyCollection<DeviceKind> kinds, string name, string sub, Brush text, Brush muted)
    {
        var canvas = new Canvas { Width = BundleShape.CaseW, Height = BundleShape.CaseH };
        Rectangle Rect(double x, double y, double w, double h, double r, Brush fill, Brush? stroke = null, double thickness = 1)
        {
            var rect = new Rectangle { Width = w, Height = h, RadiusX = r, RadiusY = r, Fill = fill, Stroke = stroke, StrokeThickness = thickness };
            Canvas.SetLeft(rect, x);
            Canvas.SetTop(rect, y);
            canvas.Children.Add(rect);
            return rect;
        }
        Rect(26, 254, 38, 11, 4, PartFill);
        Rect(236, 254, 38, 11, 4, PartFill);
        var rim = Rect(1, 1, 298, 257, 13, CaseFill, Edge, 2);
        Rect(10, 10, 280, 239, 7, CaseInside, Edge, 0.8);

        void Dark(DeviceKind kind, DevicePlace at, int pieces)
        {
            if (kinds.Contains(kind)) return;
            var icon = CasePart(kind, at.W, at.H, pieces);
            foreach (var light in icon.Lights) light.Fill = DarkLight;
            icon.View.Width = at.W;
            icon.View.Height = at.H;
            icon.View.Opacity = 0.6;
            Canvas.SetLeft(icon.View, at.X);
            Canvas.SetTop(icon.View, at.Y);
            canvas.Children.Add(icon.View);
        }
        Dark(DeviceKind.Mainboard, BundleShape.Board, 1);
        if (!kinds.Contains(DeviceKind.Mainboard)) Dark(DeviceKind.Ram, BundleShape.Sticks, 4);   // sonst läge er unter dem Mainboard
        var f = BundleShape.Fans;
        double size = f.H / 3;
        Dark(DeviceKind.Fan, new(f.CX - size / 2, f.Y, size, f.H), 3);

        var s = BundleShape.Shroud;
        Rect(s.X, s.Y, s.W, s.H, 6, CaseFill, Edge, 0.8);
        TextBlock Line(string t, double y, double height, Brush color, FontWeight weight)
        {
            var line = new TextBlock { Text = t, FontSize = height, Width = s.W - 20, Foreground = color, FontWeight = weight, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            Canvas.SetLeft(line, s.X + 10);
            Canvas.SetTop(line, y);
            canvas.Children.Add(line);
            return line;
        }
        Line(name, s.Y + 2.5, 13, text, FontWeights.SemiBold);
        Line(sub, s.Y + 20, 10, muted, FontWeights.Normal);
        return (new Viewbox { Child = canvas, Stretch = Stretch.Fill, IsHitTestVisible = false }, rim);
    }
}
