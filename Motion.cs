using System.Windows;
using System.Windows.Media;

namespace RgbZentrale;

/// <summary>
/// Magnetische Buttons: In XAML per Magnet.Strength / Magnet.Max an ein Element gehängt.
/// Kommt der Mauszeiger nahe, wird das Element zu ihm hingezogen; danach federt es zurück
/// (mit leichtem Überschwingen, wie beim Aktien-Radar).
/// </summary>
public static class Magnet
{
    public static readonly DependencyProperty StrengthProperty =
        DependencyProperty.RegisterAttached("Strength", typeof(double), typeof(Magnet), new PropertyMetadata(0.0, OnChanged));

    public static readonly DependencyProperty MaxProperty =
        DependencyProperty.RegisterAttached("Max", typeof(double), typeof(Magnet), new PropertyMetadata(8.0));

    public static double GetStrength(DependencyObject d) => (double)d.GetValue(StrengthProperty);
    public static void SetStrength(DependencyObject d, double v) => d.SetValue(StrengthProperty, v);
    public static double GetMax(DependencyObject d) => (double)d.GetValue(MaxProperty);
    public static void SetMax(DependencyObject d, double v) => d.SetValue(MaxProperty, v);

    private sealed class State
    {
        public readonly TranslateTransform T = new();
        public double Vx, Vy;
    }

    private static readonly Dictionary<FrameworkElement, State> Elements = new();

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe || (double)e.NewValue <= 0) return;
        fe.Loaded += (_, _) => Add(fe);
        fe.Unloaded += (_, _) => Elements.Remove(fe);
        if (fe.IsLoaded) Add(fe);
    }

    private static void Add(FrameworkElement fe)
    {
        if (Elements.ContainsKey(fe)) return;
        var state = new State();
        fe.RenderTransform = state.T;
        Elements[fe] = state;
    }

    /// <summary>Versatz eines Elements (für den Tropfen, der dem aktiven Reiter folgt).</summary>
    public static Vector OffsetOf(FrameworkElement fe) =>
        Elements.TryGetValue(fe, out var s) ? new Vector(s.T.X, s.T.Y) : default;

    /// <summary>Ein Bild weiterrechnen. mouse = Zeigerposition in root, null wenn der Zeiger außerhalb ist.</summary>
    public static void Tick(Point? mouse, UIElement root, bool calm)
    {
        foreach (var (el, s) in Elements)
        {
            double tx = 0, ty = 0;
            if (!calm && mouse is Point m && el.IsVisible && el.IsEnabled)
            {
                // Position ohne den eigenen Magnet-Versatz messen, sonst jagt das Element sich selbst
                var topLeft = el.TranslatePoint(new Point(0, 0), root) - new Vector(s.T.X, s.T.Y);
                double w = el.ActualWidth, h = el.ActualHeight;
                double dx = m.X - (topLeft.X + w / 2), dy = m.Y - (topLeft.Y + h / 2);
                if (Math.Abs(dx) < w / 2 + 22 && Math.Abs(dy) < h / 2 + 22)
                {
                    double k = GetStrength(el), max = GetMax(el);
                    tx = Math.Clamp(dx * k, -max, max);
                    ty = Math.Clamp(dy * k, -max * 0.6, max * 0.6);
                }
            }

            bool pulling = tx != 0 || ty != 0;
            if (pulling)
            {
                // schnell hinterher, solange der Zeiger in der Nähe ist
                s.T.X += (tx - s.T.X) * 0.4;
                s.T.Y += (ty - s.T.Y) * 0.4;
                s.Vx = s.Vy = 0;
            }
            else
            {
                // Feder zurück in die Ruhelage, mit kleinem Überschwingen
                s.Vx = (s.Vx + (0 - s.T.X) * 0.12) * 0.78;
                s.Vy = (s.Vy + (0 - s.T.Y) * 0.12) * 0.78;
                s.T.X += s.Vx;
                s.T.Y += s.Vy;
                if (Math.Abs(s.T.X) < 0.02 && Math.Abs(s.Vx) < 0.02) s.T.X = s.Vx = 0;
                if (Math.Abs(s.T.Y) < 0.02 && Math.Abs(s.Vy) < 0.02) s.T.Y = s.Vy = 0;
            }
        }
    }
}
