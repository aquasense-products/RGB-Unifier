namespace RgbZentrale;

/// <summary>Bewegung eines selbst gebauten Effekts. Neue Muster immer hinten anhängen (Nummern stehen in den Einstellungen).</summary>
public enum CustomPattern { Wave, Rings, Spiral, Flow, Comet, Sparkle, Breathe }

/// <summary>Selbst gebauter Effekt: Farben + Muster + ein paar Regler. So steht er in den Einstellungen.</summary>
public sealed class CustomEffect
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = Loc.T("Mein Effekt");
    public CustomPattern Pattern { get; set; }
    public List<string> Colors { get; set; } = new() { "#00AAFF", "#A000FF", "#FF008C" };
    public double Size { get; set; } = 0.5;       // 0 = fein, 1 = groß
    public double Softness { get; set; } = 1;     // 0 = harte Kanten, 1 = weicher Übergang
    public double Angle { get; set; }             // Grad, nur Welle und Komet
    public double Sparkle { get; set; }           // 0 … 1: weiße Funken darüber
    public bool Music { get; set; }               // Helligkeit folgt der Musik

    public const int MaxColors = 6;

    public static readonly (CustomPattern Pattern, string Name, string Hint)[] Patterns =
    {
        (CustomPattern.Wave, Loc.T("Welle"), Loc.T("Farben ziehen in eine Richtung")),
        (CustomPattern.Rings, Loc.T("Ringe"), Loc.T("Kreise laufen vom Mittelpunkt nach außen")),
        (CustomPattern.Spiral, Loc.T("Spirale"), Loc.T("Farben drehen sich um den Mittelpunkt")),
        (CustomPattern.Flow, Loc.T("Fließend"), Loc.T("Farben laufen weich ineinander")),
        (CustomPattern.Comet, Loc.T("Komet"), Loc.T("Lichtpunkte mit Schweif")),
        (CustomPattern.Sparkle, Loc.T("Funkeln"), Loc.T("Jede LED blinkt für sich")),
        (CustomPattern.Breathe, Loc.T("Atmen"), Loc.T("Alles wechselt gemeinsam die Farbe")),
    };

    public bool UsesCenter => Pattern is CustomPattern.Rings or CustomPattern.Spiral;
    public bool UsesAngle => Pattern is CustomPattern.Wave or CustomPattern.Comet;
}

/// <summary>Fertig zum Zeichnen: Farben schon umgerechnet, ändert sich nicht mehr (wird im Hintergrund gelesen).</summary>
public sealed class BakedEffect
{
    public readonly string Id;
    public readonly bool Music;
    private readonly CustomPattern _pattern;
    private readonly (double R, double G, double B)[] _colors;
    private readonly double _freq, _soft, _cos, _sin, _sparkle;

    public IReadOnlyList<(double R, double G, double B)> Colors => _colors;

    public BakedEffect(CustomEffect e)
    {
        Id = e.Id;
        Music = e.Music;
        _pattern = e.Pattern;
        _colors = e.Colors.Take(CustomEffect.MaxColors)
            .Select(h => Settings.FromHex(h, (255, 255, 255)))
            .Select(c => ((double)c.R, (double)c.G, (double)c.B)).ToArray();
        if (_colors.Length == 0) _colors = new[] { (255d, 255d, 255d) };
        _freq = 3.2 * Math.Pow(0.12, Math.Clamp(e.Size, 0, 1));   // 3,2 (fein) … 0,38 (groß) Durchläufe über den Aufbau
        _soft = Math.Clamp(e.Softness, 0, 1);
        double a = e.Angle * Math.PI / 180;
        _cos = Math.Cos(a);
        _sin = Math.Sin(a);
        _sparkle = Math.Clamp(e.Sparkle, 0, 1);
    }

    /// <summary>Farbe an einer Stelle der Farbfolge; 0…1 ist ein Durchlauf, danach geht es nahtlos von vorne los.</summary>
    private (double R, double G, double B) Palette(double u)
    {
        double x = Effects.Frac(u) * _colors.Length;
        int i = (int)x % _colors.Length;
        double f = x - Math.Floor(x);
        f = Math.Clamp((f - 0.5) / Math.Max(0.02, _soft) + 0.5, 0, 1);
        var a = _colors[i];
        var b = _colors[(i + 1) % _colors.Length];
        return (a.R + (b.R - a.R) * f, a.G + (b.G - a.G) * f, a.B + (b.B - a.B) * f);
    }

    public (double R, double G, double B) ColorAt(in LedPoint p, EffectContext c)
    {
        double t = c.T, aspect = p.Aspect > 0 ? p.Aspect : 0.33;
        double dx = p.GX - c.CX, dy = (p.GY - c.CY) * aspect;
        double light = 1;
        (double R, double G, double B) col;
        switch (_pattern)
        {
            case CustomPattern.Rings:
                col = Palette(Math.Sqrt(dx * dx + dy * dy) * _freq * 1.6 - t * 0.35);
                break;
            case CustomPattern.Spiral:
                col = Palette(Math.Atan2(dy, dx) / (2 * Math.PI) + Math.Sqrt(dx * dx + dy * dy) * _freq - t * 0.25);
                break;
            case CustomPattern.Flow:
                col = Palette(Effects.Noise(p.GX * _freq * 2.2, p.GY * aspect * _freq * 2.2 + 7, t * 0.22) * 1.6 + t * 0.03);
                break;
            case CustomPattern.Comet:
            {
                double u = (dx * _cos + dy * _sin) * _freq - t * 0.35;
                double tail = Effects.Frac(u);                       // 1 = Kopf, darunter der Schweif
                light = Math.Pow(tail, 1 + 5 * (1 - _soft * 0.7));
                int n = (int)Math.Floor(u);
                col = _colors[((n % _colors.Length) + _colors.Length) % _colors.Length];
                break;
            }
            case CustomPattern.Sparkle:
            {
                double rate = 0.5 + Effects.Hash(p.Seed) * 0.9, phase = t * rate * 0.7 + Effects.Hash(p.Seed + 91);
                int n = (int)Math.Floor(phase);
                light = Math.Pow(Math.Sin(Math.PI * (phase - n)), 1.5 + 6 * (1 - Math.Clamp(_freq / 3.2, 0, 1)));
                col = _colors[(int)(Effects.Hash(p.Seed * 7 + n * 131) * 0.9999 * _colors.Length)];
                break;
            }
            case CustomPattern.Breathe:
                col = Palette(t * 0.12);
                light = 0.35 + 0.65 * (0.5 + 0.5 * Math.Sin(t * 1.6));
                break;
            default:
                col = Palette((dx * _cos + dy * _sin) * _freq - t * 0.3);
                break;
        }

        if (Music && c.Audio is { } audio) light *= 0.08 + 0.92 * (p.Flat ? audio.Bass : Math.Max(audio.Bass * 0.8, audio.Band(p.GX)));
        double r = col.R * light, g = col.G * light, b = col.B * light;
        if (_sparkle > 0)
        {
            double phase = t * 1.3 + Effects.Hash(p.Seed + 5) * 9;
            int n = (int)Math.Floor(phase);
            if (Effects.Hash(p.Seed * 31 + n * 17) < _sparkle * 0.45)
            {
                double s = Math.Pow(Math.Sin(Math.PI * (phase - n)), 4);
                r += (255 - r) * s; g += (255 - g) * s; b += (255 - b) * s;
            }
        }
        return (r, g, b);
    }
}
