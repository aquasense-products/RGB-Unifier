using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RgbZentrale;

/// <summary>
/// Glas-Karte: zeigt den Hintergrund dahinter unscharf (Milchglas), hat oben eine Lichtkante
/// und leuchtet unter dem Mauszeiger – innen ein weicher Schein, am Rand eine helle Kante.
/// Das Aussehen steht in App.xaml (Style für GlassCard); hier werden nur die Teile bewegt.
/// </summary>
public class GlassCard : ContentControl
{
    public const double FrostBleed = 40;   // so weit ragt die unscharfe Fläche über die Karte hinaus (gegen dunkle Ränder)

    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.Register(nameof(CornerRadius), typeof(CornerRadius), typeof(GlassCard), new PropertyMetadata(new CornerRadius(14)));

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    private FrameworkElement? _clip;
    private VisualBrush? _frostBrush;
    private readonly RadialGradientBrush _glowBrush = MakeLight(380, 0x18, 0.65);
    private readonly RadialGradientBrush _edgeBrush = MakeLight(240, 0x99, 0.7);
    private FrameworkElement? _glow, _edge;
    private double _light;   // 0 = kein Licht, 1 = volles Licht (weich ein- und ausgeblendet)

    private static RadialGradientBrush MakeLight(double radius, byte alpha, double end)
    {
        var accent = Themes.Primary;
        return new RadialGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            RadiusX = radius,
            RadiusY = radius,
            GradientStops =
            {
                new GradientStop(Color.FromArgb(alpha, accent.R, accent.G, accent.B), 0),
                new GradientStop(Color.FromArgb(0, accent.R, accent.G, accent.B), end),
            },
        };
    }

    /// <summary>Anderes Theme: Licht unter dem Zeiger in der neuen Farbe.</summary>
    internal void UpdateTheme()
    {
        foreach (var brush in new[] { _glowBrush, _edgeBrush })
            foreach (var stop in brush.GradientStops)
                stop.Color = Color.FromArgb(stop.Color.A, Themes.Primary.R, Themes.Primary.G, Themes.Primary.B);
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _clip = GetTemplateChild("PART_Clip") as FrameworkElement;
        _glow = GetTemplateChild("PART_Glow") as FrameworkElement;
        _edge = GetTemplateChild("PART_Edge") as FrameworkElement;

        if (GetTemplateChild("PART_Frost") is System.Windows.Shapes.Rectangle frost && Backdrop.Current != null)
        {
            _frostBrush = new VisualBrush(Backdrop.Current)
            {
                ViewboxUnits = BrushMappingMode.Absolute,
                Stretch = Stretch.Fill,
                AlignmentX = AlignmentX.Left,
                AlignmentY = AlignmentY.Top,
            };
            frost.Fill = _frostBrush;
        }
        if (_glow is Border g) g.Background = _glowBrush;
        if (_edge is Border e) e.BorderBrush = _edgeBrush;
        if (_clip != null) _clip.SizeChanged += (_, _) => UpdateClip();
        UpdateClip();
    }

    private void UpdateClip()
    {
        if (_clip == null) return;
        double r = CornerRadius.TopLeft;
        _clip.Clip = new RectangleGeometry(new Rect(_clip.RenderSize), r, r);
    }

    /// <summary>Wird jedes Bild aufgerufen: Milchglas nachführen und Licht unter dem Zeiger setzen.</summary>
    internal void Tick(Point? mouseInRoot, UIElement root)
    {
        if (!IsVisible || ActualWidth <= 0) return;

        // Milchglas: genau den Ausschnitt des Hintergrunds zeigen, der hinter der Karte liegt
        if (_frostBrush != null && Backdrop.Current != null)
        {
            var p = TranslatePoint(new Point(-FrostBleed, -FrostBleed), Backdrop.Current);
            var box = new Rect(p.X, p.Y, ActualWidth + 2 * FrostBleed, ActualHeight + 2 * FrostBleed);
            if (_frostBrush.Viewbox != box) _frostBrush.Viewbox = box;
        }

        // Licht unter dem Zeiger
        bool inside = false;
        if (mouseInRoot is Point m)
        {
            var local = root.TranslatePoint(m, this);
            inside = local.X >= 0 && local.Y >= 0 && local.X <= ActualWidth && local.Y <= ActualHeight;
            if (inside)
            {
                _glowBrush.Center = _glowBrush.GradientOrigin = local;
                _edgeBrush.Center = _edgeBrush.GradientOrigin = local;
            }
        }
        _light += ((inside ? 1 : 0) - _light) * 0.14;
        if (_glow != null) _glow.Opacity = _light;
        if (_edge != null) _edge.Opacity = _light;
    }
}

/// <summary>Merkt sich die Hintergrund-Ebene, die alle Glas-Karten unscharf durchscheinen lassen.</summary>
public static class Backdrop
{
    public static FrameworkElement? Current { get; set; }
}
