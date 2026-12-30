using System.Windows;
using System.Windows.Media;

namespace RgbZentrale;

/// <summary>
/// Weihnachten (seit 1.11.0.1, nur in der Zeit von <see cref="Season"/>): kleine Schneeflocken fallen hinter den Geräten durch das Vorschaufeld
/// und bleiben unten als niedrige Schneedecke liegen. Nur Bildschirm – das Licht der Geräte bleibt unberührt.
/// </summary>
public sealed partial class Snow : FrameworkElement
{
    private const double Step = 4;          // Breite einer Säule der Schneedecke in Pixeln
    private const double AreaPerFlake = 5200;   // eine Flocke pro so viele Quadratpixel
    private const double Steepest = 0.9;    // höchster Unterschied zwischen zwei Säulen, darüber rutscht der Schnee nach

    private sealed class Flake { public double X, Y, Size, Speed, Sway, Phase; public int Shade; }

    private static readonly Brush[] Shades = new byte[] { 0x70, 0xA0, 0xD8 }.Select(a => Frozen(new SolidColorBrush(Color.FromArgb(a, 0xF2, 0xF8, 0xFF)))).ToArray();
    private static readonly Brush PileBrush = Frozen(new LinearGradientBrush(Color.FromArgb(0xE6, 0xF4, 0xF9, 0xFF), Color.FromArgb(0x8C, 0xB8, 0xD0, 0xEC), 90));

    private readonly Random _random = new();
    private readonly List<Flake> _flakes = new();
    private double[] _pile = Array.Empty<double>();
    private double _time, _last = -1;

    public Snow()
    {
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);   // Pixel Art scharf vergrößern
        Cursor = System.Windows.Input.Cursors.Hand;   // gilt nur über den Geschenken, siehe HitTestCore
    }

    /// <summary>An den runden Ecken der Karte abschneiden (innerhalb ihres 1 Pixel breiten Rahmens).</summary>
    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        Clip = Frozen(new RectangleGeometry(new Rect(info.NewSize), 13, 13));
    }

    private static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }

    /// <summary>Höchste Stelle der Schneedecke.</summary>
    internal double Depth => _pile.Length == 0 ? 0 : _pile.Max();

    /// <summary>Jedes Bild: weiterschneien. now = Sekunden der App-Uhr; calm = Windows zeigt keine Animationen, dann liegt der Schnee nur; Geschenke und Feuerwerk gehen trotzdem.</summary>
    internal void Tick(double now, bool calm)
    {
        double dt = _last < 0 ? 0 : Math.Clamp(now - _last, 0, 0.1);   // nach einer Pause (Infobereich) nicht springen
        _last = now;
        var date = Season.Clock();
        var wanted = Season.IsChristmas(date) ? Visibility.Visible : Visibility.Collapsed;
        if (Visibility != wanted) Visibility = wanted;
        _newYear = Season.IsNewYear(date);
        if (!IsVisible || ActualWidth < 1 || ActualHeight < 1) return;
        Fit();
        if (calm)
        {
            _flakes.Clear();
            // nur was man selbst anklickt und das Feuerwerk um Mitternacht bewegt sich, sonst bleibt das Bild stehen
            bool party = PartyRunning;
            if (Depth > 0 && !party) return;
            if (Depth == 0) for (int i = 0; i < _pile.Length; i++) _pile[i] = Limit(i) * 0.7;
            MeasurePixels();
            if (party) MoveParty(dt);
        }
        else Advance(dt);
        InvalidateVisual();
    }

    /// <summary>Säulen und Flocken an die Größe des Feldes anpassen; liegender Schnee bleibt liegen.</summary>
    private void Fit()
    {
        int columns = (int)Math.Ceiling(ActualWidth / Step) + 1;
        if (columns != _pile.Length)
        {
            // Decke mit dem Fenster dehnen oder stauchen, sonst bliebe rechts eine kahle Stelle
            var old = _pile;
            _pile = new double[columns];
            if (old.Length > 0)
                for (int i = 0; i < columns; i++) _pile[i] = old[(int)((long)i * old.Length / columns)];
        }

        int wanted = Math.Clamp((int)(ActualWidth * ActualHeight / AreaPerFlake), 12, 90);
        while (_flakes.Count < wanted) _flakes.Add(Fresh(new Flake(), _random.NextDouble() * ActualHeight));
        if (_flakes.Count > wanted) _flakes.RemoveRange(wanted, _flakes.Count - wanted);
    }

    private Flake Fresh(Flake f, double y)
    {
        double near = _random.NextDouble();   // 0 = weit weg (klein, langsam, blass), 1 = nah
        f.X = _random.NextDouble() * ActualWidth;
        f.Y = y;
        f.Size = 0.8 + 1.3 * near;
        f.Speed = 16 + 24 * near;
        f.Sway = 4 + 8 * _random.NextDouble();
        f.Phase = _random.NextDouble() * Math.Tau;
        f.Shade = Math.Min(2, (int)(near * 3));
        return f;
    }

    /// <summary>So hoch darf der Schnee an dieser Stelle werden – sanfte Wellen statt einer geraden Kante.</summary>
    private static double Limit(int column)
    {
        double x = column * Step;
        if (x < SceneEnd) return 4.5;   // Geschenke nicht zuschneien
        return 10 + 2.6 * Math.Sin(x * 0.013 + 0.8) + 1.6 * Math.Sin(x * 0.037);
    }

    internal void Advance(double dt)
    {
        _time += dt;
        foreach (var f in _flakes)
        {
            f.Y += f.Speed * dt;
            f.X += Math.Cos(_time * 0.9 + f.Phase) * f.Sway * dt;
            if (f.X < -4) f.X += ActualWidth + 8; else if (f.X > ActualWidth + 4) f.X -= ActualWidth + 8;

            int column = Math.Clamp((int)Math.Round(f.X / Step), 0, _pile.Length - 1);
            if (f.Y < ActualHeight - _pile[column]) continue;
            Land(column, f.Size);
            Fresh(f, -4);
        }

        MeasurePixels();
        MoveMan(dt);
        MoveParty(dt);

        // zu steile Stellen rutschen nach
        for (int i = 0; i + 1 < _pile.Length; i++)
        {
            double diff = _pile[i] - _pile[i + 1], extra = Math.Abs(diff) - Steepest;
            if (extra <= 0) continue;
            double move = Math.Sign(diff) * extra / 2;
            _pile[i] -= move;
            _pile[i + 1] += move;
        }
    }

    private void Land(int column, double size)
    {
        for (int k = -3; k <= 3; k++)
        {
            int i = column + k;
            if (i < 0 || i >= _pile.Length) continue;
            // je höher es schon liegt, desto weniger kommt dazu – die Decke bleibt niedrig
            _pile[i] += size * 0.55 * Math.Exp(-k * k / 4.0) * Math.Max(0, 1 - _pile[i] / Limit(i));
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        foreach (var f in _flakes) dc.DrawEllipse(Shades[f.Shade], null, new Point(f.X, f.Y), f.Size, f.Size);
        MeasurePixels();
        DrawScene(dc);
        if (Depth >= 0.05) DrawPile(dc);
        DrawParty(dc);   // Konfetti und Feuerwerk vor dem Schnee
    }

    private void DrawPile(DrawingContext dc)
    {
        var shape = new StreamGeometry();
        using (var g = shape.Open())
        {
            g.BeginFigure(new Point(0, ActualHeight), isFilled: true, isClosed: true);
            for (int i = 0; i < _pile.Length; i++) g.LineTo(new Point(i * Step, ActualHeight - _pile[i]), false, true);
            g.LineTo(new Point((_pile.Length - 1) * Step, ActualHeight), false, false);
        }
        shape.Freeze();
        dc.DrawGeometry(PileBrush, null, shape);
    }
}
