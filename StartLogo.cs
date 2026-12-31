using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace RgbZentrale;

/// <summary>
/// Das Logo aus drei Ringstücken (Rot, Grün, Blau, die ineinandergreifen) als Form, die sich beim Öffnen der App kurz aufdreht –
/// dieselbe Bewegung wie am Ende des Trailers: klein und lose, dreht sich, wird größer, rastet ein und leuchtet kurz auf.
/// Maße im 512er Raster des Logos.
/// </summary>
public sealed class StartLogo : Canvas
{
    private static readonly Color[] Colors = { Color.FromRgb(0xFF, 0x28, 0x78), Color.FromRgb(0x52, 0xFF, 0x8C), Color.FromRgb(0x3D, 0xA9, 0xFF) };
    private const double Start = -205, Middle = 256;
    private readonly double Radius = 130, Band = 92, Gap = 14;
    /// <summary>Drehen, bis der Ring einrastet, und danach das Aufleuchten.</summary>
    public static readonly TimeSpan Spin = TimeSpan.FromMilliseconds(520), Flash = TimeSpan.FromMilliseconds(280);

    private readonly RotateTransform _turn = new(0, Middle, Middle);
    private readonly ScaleTransform _size = new(1, 1, Middle, Middle);
    private readonly TranslateTransform[] _apart = { new(), new(), new() };
    private readonly Path[] _shine = new Path[3];
    private readonly Ellipse _wave;

    /// <param name="small">Für kleine Größen: kräftigerer Ring mit breiteren Lücken, wie in den kleinen Symbolen.</param>
    public StartLogo(bool small = false)
    {
        if (small) (Radius, Band, Gap) = (138, 112, 28);
        Width = Height = 2 * Middle;
        var turning = new Canvas { RenderTransform = new TransformGroup { Children = { _turn, _size } } };
        for (int i = 0; i < 3; i++)
        {
            var piece = Piece(i);
            var group = new Canvas { RenderTransform = _apart[i] };
            group.Children.Add(new Path { Data = piece, Fill = Frozen(Colors[i]) });
            group.Children.Add(_shine[i] = new Path { Data = piece, Fill = Brushes.White, Opacity = 0 });
            turning.Children.Add(group);
        }
        // Lichtwelle, die beim Einrasten nach außen läuft
        _wave = new Ellipse
        {
            Width = 2 * (Radius + Band / 2), Height = 2 * (Radius + Band / 2), StrokeThickness = 7, Opacity = 0, RenderTransformOrigin = new Point(0.5, 0.5),
            Stroke = new LinearGradientBrush(new GradientStopCollection { new(Colors[0], 0), new(Colors[2], 0.5), new(Colors[1], 1) }, new Point(0, 0.3), new Point(1, 0.7)),
            RenderTransform = new ScaleTransform(1, 1),
        };
        SetLeft(_wave, Middle - _wave.Width / 2);
        SetTop(_wave, Middle - _wave.Height / 2);
        Children.Add(_wave);
        Children.Add(turning);
    }

    private static SolidColorBrush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    private static Point At(double degrees, double radius) =>
        new(Middle + Math.Cos(degrees * Math.PI / 180) * radius, Middle + Math.Sin(degrees * Math.PI / 180) * radius);

    /// <summary>Ein Drittel des Rings mit rundem Kopf; hinten ist Platz für den Kopf des vorigen Stücks ausgeschnitten.</summary>
    private Geometry Piece(int i)
    {
        double from = Start + i * 120, to = from + 120, outer = Radius + Band / 2, inner = Radius - Band / 2;
        var body = new StreamGeometry();
        using (var g = body.Open())
        {
            g.BeginFigure(At(from, outer), true, true);
            g.ArcTo(At(to, outer), new Size(outer, outer), 0, false, SweepDirection.Clockwise, true, false);
            g.LineTo(At(to, inner), true, false);
            g.ArcTo(At(from, inner), new Size(inner, inner), 0, false, SweepDirection.Counterclockwise, true, false);
        }
        var head = new EllipseGeometry(At(to, Radius), Band / 2, Band / 2);
        var room = new EllipseGeometry(At(from, Radius), Band / 2 + Gap, Band / 2 + Gap);
        var piece = Geometry.Combine(Geometry.Combine(body, head, GeometryCombineMode.Union, null), room, GeometryCombineMode.Exclude, null, 0.05, ToleranceType.Absolute);
        piece.Freeze();
        return piece;
    }

    /// <summary>Einmal aufdrehen. Dauert <see cref="Spin"/> + <see cref="Flash"/>.</summary>
    public void Play()
    {
        var slowDown = new QuadraticEase { EasingMode = EasingMode.EaseOut };
        _turn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(-600, 0, Spin) { EasingFunction = slowDown });
        for (int i = 0; i < 3; i++)
        {
            // Stücke fliegen etwas auseinander und rasten zum Schluss ein
            double way = (Start + i * 120 + 60) * Math.PI / 180;
            _apart[i].BeginAnimation(TranslateTransform.XProperty, Together(Math.Cos(way) * 46));
            _apart[i].BeginAnimation(TranslateTransform.YProperty, Together(Math.Sin(way) * 46));
            _shine[i].BeginAnimation(OpacityProperty, new DoubleAnimation(0.6, 0, Flash) { BeginTime = Spin, EasingFunction = slowDown });
        }
        var grow = new DoubleAnimationUsingKeyFrames { Duration = Spin + Flash };
        grow.KeyFrames.Add(new DiscreteDoubleKeyFrame(0.08, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        grow.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(Spin), slowDown));
        grow.KeyFrames.Add(new EasingDoubleKeyFrame(1.08, KeyTime.FromTimeSpan(Spin + Flash * 0.25), slowDown));
        grow.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(Spin + Flash), new SineEase { EasingMode = EasingMode.EaseInOut }));
        _size.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        _size.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        var spread = new DoubleAnimation(1.03, 1.4, Flash) { BeginTime = Spin, EasingFunction = slowDown };
        _wave.RenderTransform.BeginAnimation(ScaleTransform.ScaleXProperty, spread);
        _wave.RenderTransform.BeginAnimation(ScaleTransform.ScaleYProperty, spread);
        _wave.BeginAnimation(OpacityProperty, new DoubleAnimation(0.7, 0, Flash) { BeginTime = Spin });
    }

    private static DoubleAnimationUsingKeyFrames Together(double away)
    {
        var a = new DoubleAnimationUsingKeyFrames { Duration = Spin };
        a.KeyFrames.Add(new DiscreteDoubleKeyFrame(away, KeyTime.FromPercent(0)));
        a.KeyFrames.Add(new LinearDoubleKeyFrame(away, KeyTime.FromPercent(0.75)));
        a.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromPercent(1), new CubicEase { EasingMode = EasingMode.EaseIn }));
        return a;
    }
}

public partial class MainWindow
{
    private Grid? _startCover;
    private DispatcherTimer? _startTimer;

    /// <summary>Nur beim Öffnen von Hand: nicht beim Start mit Windows, nicht nach dem Umstellen der Sprache und nicht ohne Windows-Animationen.</summary>
    private bool WantsStartLogo => _settings.StartAnimation && !_calm && !_startedByAutostart && !Environment.GetCommandLineArgs().Contains(SettingsFlag);

    /// <summary>
    /// Logo über das ganze Fenster legen und aufdrehen, danach <paramref name="then"/>. Geräte und Licht starten derweil schon.
    /// Klick oder Taste überspringt es. Eine Uhr räumt es in jedem Fall weg, auch wenn das Fenster gerade nicht gezeichnet wird.
    /// </summary>
    private void PlayStartLogo(Action then)
    {
        var logo = new StartLogo();
        var cover = new Grid { Background = (Brush)FindResource("Bg") };
        cover.Children.Add(new Viewbox { Child = logo, Width = 250, Height = 250, ClipToBounds = false, Visibility = Visibility.Hidden });
        Panel.SetZIndex(cover, 1000);
        if (Root.RowDefinitions.Count > 0) Grid.SetRowSpan(cover, Root.RowDefinitions.Count);
        Root.Children.Add(cover);
        _startCover = cover;

        System.Windows.Input.KeyEventHandler? key = null;
        void Skip(object? sender, System.Windows.Input.InputEventArgs e) { e.Handled = true; End(); }

        key = Skip;
        cover.PreviewMouseDown += Skip;
        PreviewKeyDown += key;
        void End()
        {
            if (_startCover != cover) return;
            _startCover = null;
            _startTimer?.Stop();
            PreviewKeyDown -= key;
            cover.IsHitTestVisible = false;
            var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(180));
            fade.Completed += (_, _) => Root.Children.Remove(cover);
            cover.BeginAnimation(OpacityProperty, fade);
            then();
        }

        _startTimer = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromSeconds(2) };   // falls gar nichts gezeichnet wird
        _startTimer.Tick += (_, _) => End();
        _startTimer.Start();
        // erst loslegen, wenn das Fenster zum ersten Mal steht, sonst verschluckt der Aufbau den Anfang
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (_startCover != cover) return;
            cover.Children[0].Visibility = Visibility.Visible;
            logo.Play();
            _startTimer.Stop();
            _startTimer.Interval = StartLogo.Spin + StartLogo.Flash;
            _startTimer.Start();
        });
    }
}
