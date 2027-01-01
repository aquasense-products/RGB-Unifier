namespace RgbZentrale;

/// <summary>Was die Karte von selbst kann. Diese Bewegungen rechnet sie allein, deshalb laufen sie weich.</summary>
public enum CardMotion { Still, Breathing, Cycle, Wave, Rainbow }

/// <summary>Eingebauter Effekt der Grafikkarte mit seinen Farben. Speed: 0 langsam, 1 mittel, 2 schnell. Brightness: 20 … 100.</summary>
public readonly record struct CardLook(CardMotion Motion, (byte R, byte G, byte B) A, (byte R, byte G, byte B) B, (byte R, byte G, byte B) C, int Speed = 1, bool Left = false, int Brightness = 100);

/// <summary>
/// Übersetzt die Effekte der App in eingebaute Effekte der Karte. Einzelne Bilder wie an andere Geräte kann man ihr nicht schicken:
/// Jede neue Farbe setzt ihren Modus neu, mehr als eine pro Sekunde flackert, und eine pro Sekunde ruckelt.
/// </summary>
public static class GpuEffects
{
    private static readonly (double R, double G, double B) Red = (255, 0, 0), Green = (0, 255, 0), Blue = (0, 0, 255);

    /// <summary>null = kein eingebauter Effekt passt: feste Farben und Anzeigen, die echte Werte zeigen (Bildschirm, Auslastung, Wärmebild).</summary>
    public static CardLook? For(EffectContext c, double speed, bool reverse, double level, double[] tint)
    {
        if (level <= 0) return null;
        (double R, double G, double B) c1 = (c.C1.R, c.C1.G, c.C1.B), c2 = (c.C2.R, c.C2.G, c.C2.B);

        CardLook Look(CardMotion motion, (double R, double G, double B) a, (double R, double G, double B) b, (double R, double G, double B) d) =>
            new(motion, Scaled(a), Scaled(b), Scaled(d), speed < 0.7 ? 0 : speed > 1.6 ? 2 : 1, reverse);
        (byte, byte, byte) Scaled((double R, double G, double B) x) => (Byte(x.R * level * tint[0]), Byte(x.G * level * tint[1]), Byte(x.B * level * tint[2]));
        CardLook Breathe((double, double, double) a) => Look(CardMotion.Breathing, a, a, a);
        CardLook Cycle((double, double, double) a, (double, double, double) b, (double, double, double) d) => Look(CardMotion.Cycle, a, b, d);
        CardLook Between((double, double, double) a, (double, double, double) b) => Cycle(a, b, Middle(a, b));   // hin und gleich schnell zurück
        // hat keine eigenen Farben, also dimmt das Helligkeits-Register (nur Zwanziger-Schritte)
        CardLook Rainbow() => Look(CardMotion.Rainbow, default, default, default) with { Brightness = Math.Clamp((int)Math.Round(level * 5) * 20, 20, 100) };

        switch (c.Mode)
        {
            case LightMode.Rainbow: return Cycle(Red, Green, Blue);
            case LightMode.RainbowWave or LightMode.SpiralRainbow or LightMode.Watercolor or LightMode.Plasma
                or LightMode.Confetti or LightMode.Fireworks or LightMode.Bubbles: return Rainbow();
            case LightMode.ColorWave or LightMode.Chase or LightMode.Tunnel or LightMode.Police: return Look(CardMotion.Wave, c1, c2, c1);
            case LightMode.ColorShift or LightMode.ColorPulse or LightMode.Visor or LightMode.Ripple or LightMode.Rain
                or LightMode.Comet or LightMode.Radar or LightMode.Lava or LightMode.Neon: return Between(c1, c2);
            case LightMode.Breathing or LightMode.Heartbeat or LightMode.Meteors: return Breathe(c1);
            case LightMode.Starfield: return Breathe(Middle(c1, (255, 255, 255)));
            case LightMode.Fire: return Cycle(Red, (255, 70, 0), (255, 160, 0));
            case LightMode.Candle: return Cycle((255, 110, 15), (190, 60, 5), (230, 90, 10));
            case LightMode.Christmas: return Cycle((255, 140, 40), (190, 90, 20), (230, 120, 30));
            case LightMode.Sunset: return Cycle((255, 120, 20), (255, 30, 80), (60, 20, 130));
            case LightMode.Aurora: return Cycle((0, 255, 60), (0, 120, 160), (110, 0, 255));
            case LightMode.Ocean: return Cycle((0, 20, 110), (0, 90, 200), (0, 210, 200));
            case LightMode.Matrix: return Breathe((0, 255, 40));
            case LightMode.Snow: return Breathe((200, 220, 255));
            case LightMode.Thunder: return Breathe((60, 70, 160));
            case LightMode.Keys: return Look(CardMotion.Still, (c2.R * 0.12, c2.G * 0.12, c2.B * 0.12), default, default);   // Ringe wären nur zufällig zu sehen
            case LightMode.Music or LightMode.BassPulse when c.Audio != null: return Between(c1, c2);   // im Takt geht nicht, also ruhig mitlaufen
            case LightMode.Spectrum when c.Audio != null: return Rainbow();
            case LightMode.Custom when c.Custom is { } own:
                var colors = own.Colors;
                return colors.Count == 1 ? Breathe(colors[0]) : colors.Count == 2 ? Between(colors[0], colors[1])
                    : Cycle(colors[0], colors[colors.Count / 3], colors[colors.Count * 2 / 3]);
            default: return null;
        }
    }

    private static (double R, double G, double B) Middle((double R, double G, double B) a, (double R, double G, double B) b) => ((a.R + b.R) / 2, (a.G + b.G) / 2, (a.B + b.B) / 2);
    private static byte Byte(double v) => (byte)Math.Clamp(Math.Round(v), 0, 255);
}
