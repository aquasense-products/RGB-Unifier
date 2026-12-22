using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace RgbZentrale;

/// <summary>
/// Farben der App. Jedes Theme hat eine Haupt- und eine Zweitfarbe; alle Abstufungen (Knöpfe, Regler, Rahmen, Schein,
/// leicht getönter Hintergrund) werden daraus berechnet und als Ressourcen gesetzt – die Oberfläche übernimmt sie sofort.
/// </summary>
public static class Themes
{
    public const string Default = "Eisblau";
    public const string Custom = "eigen";

    public static readonly (string Name, string Primary, string Secondary)[] All =
    {
        (Default, "#3DA9FC", "#2B8FE0"),
        ("Lavendel", "#A78BFA", "#EC4899"),
        ("Abendrot", "#FF8A4C", "#F43F5E"),
        ("Smaragd", "#34D399", "#0EA5A4"),
        ("Kirsche", "#FB7185", "#BE123C"),
        ("Honig", "#FBBF24", "#F97316"),
        ("Neon", "#22D3EE", "#D946EF"),
        ("Graphit", "#C3CAD6", "#7B8496"),
    };

    public static Color Primary { get; private set; } = Color.FromRgb(0x3D, 0xA9, 0xFC);
    public static Color Background { get; private set; } = Color.FromRgb(0x0E, 0x10, 0x14);
    /// <summary>Theme gewechselt – für Teile, die ihre Farben selbst zeichnen.</summary>
    public static event Action? Changed;

    public static (string Primary, string Secondary) ColorsOf(Settings s)
    {
        if (s.Theme == Custom) return (s.ThemePrimary, s.ThemeSecondary);
        var t = All.FirstOrDefault(x => x.Name == s.Theme);
        return t.Name == null ? (All[0].Primary, All[0].Secondary) : (t.Primary, t.Secondary);
    }

    public static void Apply(Settings s)
    {
        var (p, q) = ColorsOf(s);
        Apply(Parse(p, "#3DA9FC"), Parse(q, "#2B8FE0"));
    }

    private static Color Parse(string hex, string fallback)
    {
        var c = Settings.FromHex(hex, Settings.FromHex(fallback, (0, 0, 0)));
        return Color.FromRgb(c.R, c.G, c.B);
    }

    private static Color Mix(Color a, Color b, double f) => Color.FromRgb(
        (byte)Math.Round(a.R + (b.R - a.R) * f), (byte)Math.Round(a.G + (b.G - a.G) * f), (byte)Math.Round(a.B + (b.B - a.B) * f));

    private static double Luma(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255;
    private static Color Alpha(byte a, Color c) => Color.FromArgb(a, c.R, c.G, c.B);

    private static void Apply(Color primary, Color secondary)
    {
        // sehr dunkle Wunschfarben aufhellen, sonst sind Schrift und Rahmen auf dem dunklen Grund nicht zu erkennen
        for (int i = 0; i < 20 && Luma(primary) < 0.30; i++) primary = Mix(primary, Colors.White, 0.08);
        for (int i = 0; i < 20 && Luma(secondary) < 0.14; i++) secondary = Mix(secondary, Colors.White, 0.08);

        Primary = primary;
        var light = Mix(primary, Colors.White, 0.25);
        var text = Mix(primary, Colors.White, 0.35);
        Background = Mix(Color.FromRgb(0x0E, 0x10, 0x14), primary, 0.018);

        var r = Application.Current.Resources;
        void Brush(string key, Color c) => r[key] = Frozen(new SolidColorBrush(c));
        void Gradient(string key, bool horizontal, params (Color C, double O)[] stops)
        {
            var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = horizontal ? new Point(1, 0) : new Point(0, 1) };
            foreach (var (c, o) in stops) g.GradientStops.Add(new GradientStop(c, o));
            r[key] = Frozen(g);
        }

        Brush("Accent", primary);
        Brush("AccentText", text);
        // Schrift auf dem Haupt-Knopf: dunkel auf hellen, weiß auf dunklen Farben
        Brush("AccentOn", (Luma(primary) + Luma(secondary)) / 2 > 0.36 ? Mix(Color.FromRgb(4, 8, 14), primary, 0.06) : Colors.White);
        foreach (byte a in new byte[] { 0x1F, 0x20, 0x26, 0x55, 0x66, 0x99, 0xB3 }) Brush($"Accent{a:X2}", Alpha(a, primary));
        Brush("Bg", Background);
        Brush("CardTint", Alpha(0xA6, Mix(Color.FromRgb(0x15, 0x18, 0x20), primary, 0.02)));

        Gradient("AccentButton", false, (light, 0), (primary, 0.55), (secondary, 1));
        Gradient("AccentToggle", false, (light, 0), (secondary, 1));
        Gradient("AccentSlider", true, (secondary, 0), (light, 1));
        Gradient("DropletFill", false, (Alpha(0x3D, primary), 0), (Alpha(0x17, secondary), 1));
        Gradient("DropletEdge", false, (Alpha(0x99, primary), 0), (Alpha(0x44, secondary), 1));
        r["SpotlightFill"] = Frozen(new RadialGradientBrush { GradientStops = { new GradientStop(Alpha(0x1C, primary), 0), new GradientStop(Alpha(0, primary), 0.62) } });

        void Glow(string key, double radius, double opacity) =>
            r[key] = Frozen(new DropShadowEffect { Color = primary, BlurRadius = radius, ShadowDepth = 0, Opacity = opacity });
        Glow("GlowButton", 22, 0.45);
        Glow("GlowTile", 22, 0.6);
        Glow("GlowToggle", 14, 0.5);
        Glow("GlowThumb", 12, 0.55);
        Glow("GlowThumbHover", 20, 0.85);
        Changed?.Invoke();
    }

    private static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }
}
