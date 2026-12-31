namespace RgbZentrale;

// Neue Effekte immer hinten anhängen: die Nummern stehen in den gespeicherten Einstellungen.
public enum LightMode
{
    Solid, RainbowWave, ColorWave, Breathing,
    Gradient, Rainbow, SpiralRainbow, ColorShift, ColorPulse, Heartbeat, Visor, Ripple, Rain,
    Watercolor, Plasma, Fire, Aurora, Starfield, Keys, Screen, Music, CpuLoad, SixtyPercent,
    // seit 1.7
    Comet, Meteors, Matrix, Thunder, Lava, Ocean, Fireworks, Confetti, Radar, Snow, Candle, Neon, Police, Chase,
    Tunnel, Sunset, Bubbles, BassPulse, Spectrum, Heatmap, Custom,
    // seit 1.11.0.1
    Christmas,
}

public enum EffectCategory { Static, Animated, Reactive }

/// <summary>Name, Symbol und Beschreibung eines Effekts für die Kacheln in der App.</summary>
public sealed record EffectInfo(LightMode Mode, string Name, string Icon, EffectCategory Category, string Description,
                                bool UsesColor1 = false, bool UsesColor2 = false, bool UsesSpeed = true, bool UsesCenter = false);

/// <summary>Eine LED zum Berechnen: GX/GY = Position im gesamten Aufbau, LX/LY = Position im eigenen Gerät.</summary>
public readonly record struct LedPoint(double GX, double GY, double LX, double LY, int Seed, bool Flat, int DeviceCount, int LedsInDevice, RGB.NET.Core.LedId Key = RGB.NET.Core.LedId.Invalid, double Aspect = 0, bool Headset = false,
                                       string Device = "", double OwnAspect = 0, HeatKind Heat = HeatKind.Keys, string Group = "")
{
    /// <summary>Wofür der Punkt steht: das Bündel, in dem das Gerät steckt, sonst das Gerät selbst.</summary>
    public string Unit => Group == "" ? Device : Group;
}

/// <summary>Wärmebild: Tastatur = jede Taste einzeln, Maus = ihre eigenen Tasten, alles andere = wie viel insgesamt gedrückt wird.</summary>
public enum HeatKind { Keys, Clicks, Everything }

/// <summary>Musik-Effekte: ein großes Bild über alle Geräte, auf jedem Gerät das ganze Bild oder nur auf einem.</summary>
public enum MusicSpread { Across, Each, One }

/// <summary>Wo der Musik-Effekt läuft; Device zählt nur bei <see cref="MusicSpread.One"/>.</summary>
public sealed record MusicTarget(MusicSpread Spread, string Device)
{
    public static readonly MusicTarget All = new(MusicSpread.Across, "");
}

/// <summary>Alles, was ein Effekt außer der LED-Position wissen muss.</summary>
public sealed class EffectContext
{
    public LightMode Mode;
    public bool ForLeds;             // Farben gehen an echte LEDs, nicht auf den Bildschirm (siehe Effects.LedTone)
    public double T;                 // Animationszeit (läuft mit der eingestellten Geschwindigkeit)
    public double RealTime;          // echte Sekunden (für Tastendrücke)
    public (byte R, byte G, byte B) C1, C2;
    public ScreenSampler? Screen;
    public AudioMeter? Audio;
    public CpuMeter? Cpu;
    public IReadOnlyList<KeyPress> Keys = Array.Empty<KeyPress>();
    private double? _totalHeat;
    /// <summary>Wärmebild: 0…1, wie viel zuletzt getippt und geklickt wurde (einmal je Bild berechnet).</summary>
    public double TotalHeat => _totalHeat ??= 1 - Math.Exp(-0.03 * Keys.Sum(k => k.Demo ? 0 : Math.Clamp(1 - (RealTime - k.Time) / KeyPress.HeatSeconds, 0, 1)));
    public bool Ringing;             // Discord-Anruf kommt rein
    public double RingStart;         // RealTime, wann es angefangen hat zu klingeln
    public double CX = 0.5, CY = 0.5;           // Mittelpunkt des Effekts (0…1 im ganzen Aufbau)
    public Dictionary<string, EffectContext>? Own;   // Geräte mit eigenem Effekt (Id → dessen Zutaten)
    public MusicTarget MusicOn = MusicTarget.All;   // nur bei Musik-Effekten etwas anderes als All
    public BakedEffect? Custom;                 // eigener Effekt (Mode = Custom)
    public double RingX = 0.5, RingY = 0.5;   // hier starten die Wellen (0…1 im ganzen Aufbau)
    public KeyLayer KeyLayer;        // Zusatz beim Tippen, liegt über dem Effekt (siehe KeyLayer.cs)
    public (byte R, byte G, byte B) KeyColor;
    public double KeySpeed = 1;      // Tempo dieses Zusatzes
    public bool ShortcutKeys;        // 60%-Keyboard: Shortcut-Tasten über jedem Effekt hervorheben

    // Extras über jedem Effekt
    public bool MicMuted;                                  // Mikrofon stumm → Esc + Headset rot
    public HashSet<RGB.NET.Core.LedId>? Highlight;         // Strg / Alt Gr gehalten → diese Tasten leuchten
    public (double R, double G, double B) HighlightColor;
    public bool LoadBar, LoadSplit;                        // PC-Auslastung auf der Zahlenreihe
    public double CpuLoad, GpuLoad;
    public double TimerLeft = -1;                          // 1 → 0, -1 = kein Timer
    public (byte R, byte G, byte B) TimerColor;
    public bool TimerOnFRow;
    public double FlashStart = -99, FlashLength;           // kurzes Aufblitzen (Benachrichtigung)
    public (byte R, byte G, byte B) FlashColor;
    public bool White;                                     // zum Farbabgleich alles weiß
    public bool CapsOn;                                    // Großschreibung an → Feststelltaste leuchtet
    public (byte R, byte G, byte B) CapsColor;
    public double TestT = -1;                              // Testbild läuft seit … Sekunden, -1 = aus
}

public readonly record struct KeyPress(double GX, double GY, double Time, DeviceEntry? Device, int Led)
{
    /// <summary>Mausklick statt Taste: Stelle auf der Maus (0…1).</summary>
    public (double X, double Y)? Click { get; init; }
    /// <summary>Nur vorgeführt, nicht wirklich gedrückt – zählt im Wärmebild nicht.</summary>
    public bool Demo { get; init; }

    /// <summary>So lange wärmt ein Tastendruck im Wärmebild nach.</summary>
    public const double HeatSeconds = 18;
}

public static partial class Effects
{
    public static readonly EffectInfo[] All =
    {
        new(LightMode.Solid, Loc.T("Eine Farbe"), "\uEA3B", EffectCategory.Static, Loc.T("Alle Geräte in einer Farbe."), UsesColor1: true, UsesSpeed: false),
        new(LightMode.Gradient, Loc.T("Verlauf"), "\u25E7", EffectCategory.Static, Loc.T("Fester Verlauf von Farbe 1 zu Farbe 2 über alle Geräte."), true, true, false),

        new(LightMode.Rainbow, Loc.T("Regenbogen"), "\uE790", EffectCategory.Animated, Loc.T("Alle Geräte wechseln gemeinsam durch alle Farben.")),
        new(LightMode.RainbowWave, Loc.T("Regenbogen-Welle"), "\u223F", EffectCategory.Animated, Loc.T("Ein Regenbogen wandert über alle Geräte.")),
        new(LightMode.SpiralRainbow, Loc.T("Spiralregenbogen"), "\u21BB", EffectCategory.Animated, Loc.T("Ein Regenbogen dreht sich als Spirale um den Mittelpunkt."), UsesCenter: true),
        new(LightMode.ColorShift, Loc.T("Farbwechsel"), "\uE8AB", EffectCategory.Animated, Loc.T("Weicher Wechsel zwischen Farbe 1 und Farbe 2."), true, true),
        new(LightMode.ColorWave, Loc.T("Farbwelle"), "\u224B", EffectCategory.Animated, Loc.T("Zwei Farben wandern als Welle über alle Geräte."), true, true),
        new(LightMode.ColorPulse, Loc.T("Farbpulse"), "\uE945", EffectCategory.Animated, Loc.T("Farbige Pulse tauchen auf und breiten sich aus."), true, true),
        new(LightMode.Breathing, Loc.T("Atmen"), "\uE706", EffectCategory.Animated, Loc.T("Pulsiert langsam auf und ab."), UsesColor1: true),
        new(LightMode.Heartbeat, Loc.T("Herzschlag"), "\uE95E", EffectCategory.Animated, Loc.T("Doppelter Schlag wie ein Herz."), UsesColor1: true),
        new(LightMode.Visor, Loc.T("Visier"), "\u27F7", EffectCategory.Animated, Loc.T("Ein Lichtbalken fährt hin und her."), true, true),
        new(LightMode.Ripple, Loc.T("Kräuseln"), "\uECCB", EffectCategory.Animated, Loc.T("Ringe breiten sich vom Mittelpunkt aus."), true, true, UsesCenter: true),
        new(LightMode.Rain, Loc.T("Regen"), "\uEB42", EffectCategory.Animated, Loc.T("Tropfen fallen von oben nach unten."), true, true),
        new(LightMode.Watercolor, Loc.T("Wasserfarbe"), "\uE771", EffectCategory.Animated, Loc.T("Weiche, ineinanderlaufende Farben.")),
        new(LightMode.Plasma, "Plasma", "\u273A", EffectCategory.Animated, Loc.T("Wabernde Farbmuster rund um den Mittelpunkt."), UsesCenter: true),
        new(LightMode.Fire, Loc.T("Feuer"), "\uECAD", EffectCategory.Animated, Loc.T("Flackernde Flammen.")),
        new(LightMode.Aurora, Loc.T("Polarlicht"), "\uE708", EffectCategory.Animated, Loc.T("Leuchtende Vorhänge ziehen über den Nachthimmel: unten grün, oben violett.")),
        new(LightMode.Starfield, Loc.T("Sternenhimmel"), "\uE734", EffectCategory.Animated, Loc.T("Einzelne LEDs funkeln wie Sterne."), UsesColor1: true),
        new(LightMode.Comet, Loc.T("Komet"), "\u2604", EffectCategory.Animated, Loc.T("Ein Lichtpunkt zieht mit langem Schweif vorbei."), true, true),
        new(LightMode.Meteors, Loc.T("Sternschnuppen"), "\u2726", EffectCategory.Animated, Loc.T("Sternschnuppen fallen schräg über alle Geräte."), UsesColor1: true),
        new(LightMode.Radar, "Radar", "\uE701", EffectCategory.Animated, Loc.T("Ein Strahl dreht sich um den Mittelpunkt, Punkte blitzen auf."), true, true, UsesCenter: true),
        new(LightMode.Tunnel, "Tunnel", "\u25CE", EffectCategory.Animated, Loc.T("Ringe in zwei Farben ziehen dich in den Mittelpunkt."), true, true, UsesCenter: true),
        new(LightMode.Chase, Loc.T("Lauflicht"), "\u22EF", EffectCategory.Animated, Loc.T("Lichtpunkte laufen hintereinander her wie an einer Kinoreklame."), true, true),
        new(LightMode.Matrix, "Matrix", "\uE943", EffectCategory.Animated, Loc.T("Grüner Code rieselt von oben nach unten.")),
        new(LightMode.Ocean, Loc.T("Ozean"), "\u2248", EffectCategory.Animated, Loc.T("Ruhige Wellen in Blau und Türkis mit hellen Schaumkronen.")),
        new(LightMode.Lava, Loc.T("Lavalampe"), "\u25D5", EffectCategory.Animated, Loc.T("Große, träge Blasen steigen auf und verschmelzen."), true, true),
        new(LightMode.Bubbles, Loc.T("Seifenblasen"), "\u25CC", EffectCategory.Animated, Loc.T("Schillernde Ringe wachsen und zerplatzen.")),
        new(LightMode.Fireworks, Loc.T("Feuerwerk"), "\u2739", EffectCategory.Animated, Loc.T("Raketen platzen in bunten Farben.")),
        new(LightMode.Confetti, Loc.T("Konfetti"), "\u2059", EffectCategory.Animated, Loc.T("Bunte Punkte tauchen überall auf und verblassen.")),
        new(LightMode.Snow, Loc.T("Schneefall"), "\u2744", EffectCategory.Animated, Loc.T("Weiße Flocken sinken langsam herab.")),
        new(LightMode.Christmas, Loc.T("Weihnachten"), "\u2605", EffectCategory.Animated, Loc.T("Warmweiße Lichterkette: jede Taste glimmt für sich, ab und zu sinkt eine Schneeflocke vorbei.")),
        new(LightMode.Thunder, Loc.T("Gewitter"), "\u26A1", EffectCategory.Animated, Loc.T("Dunkle Wolken, aus denen einzelne gezackte Blitze einschlagen.")),
        new(LightMode.Candle, Loc.T("Kerzenlicht"), "\uE793", EffectCategory.Animated, Loc.T("Warmes, leises Flackern.")),
        new(LightMode.Sunset, Loc.T("Sonnenuntergang"), "\u2600", EffectCategory.Animated, Loc.T("Der Himmel wandert langsam von Gold über Pink zu Nachtblau.")),
        new(LightMode.Neon, Loc.T("Neonschild"), "\uE781", EffectCategory.Animated, Loc.T("Zwei Neonröhren, die manchmal flackern."), true, true),
        new(LightMode.Police, Loc.T("Blaulicht"), "\uE7BA", EffectCategory.Animated, Loc.T("Links und rechts blinken abwechselnd."), true, true),

        new(LightMode.Keys, Loc.T("Tastenbeleuchtung"), "\uE765", EffectCategory.Reactive, Loc.T("Gedrückte Tasten leuchten auf, Ringe laufen über die Geräte. Tasten werden nur für das Licht genutzt, nichts wird gespeichert."), true, true),
        new(LightMode.Screen, Loc.T("Bildschirm"), "\uE7F4", EffectCategory.Reactive, Loc.T("Spiegelt deinen Bildschirm: die Tastatur zeigt das Bild, kleine Geräte die Durchschnittsfarbe."), UsesSpeed: false),
        new(LightMode.Music, Loc.T("Musik"), "\uE8D6", EffectCategory.Reactive, Loc.T("Säulen für Bass, Mitten und Höhen. Rechts wählst du, welche Programme zählen."), true, true, UsesSpeed: false),
        new(LightMode.BassPulse, Loc.T("Bass-Welle"), "\uE93E", EffectCategory.Reactive, Loc.T("Der Bass drückt einen Lichtkreis vom Mittelpunkt nach außen."), true, true, UsesSpeed: false, UsesCenter: true),
        new(LightMode.Spectrum, Loc.T("Farborgel"), "\uE9E9", EffectCategory.Reactive, Loc.T("Jede Tonhöhe hat ihre eigene Farbe und leuchtet, wenn sie zu hören ist."), UsesSpeed: false),
        new(LightMode.Heatmap, Loc.T("Wärmebild"), "\uE9CA", EffectCategory.Reactive, Loc.T("Oft Gedrücktes wird heiß, auch an der Maus. Andere Geräte glühen mit. Nichts wird gespeichert."), UsesSpeed: false),
        new(LightMode.CpuLoad, Loc.T("CPU-Auslastung"), "\uE9D9", EffectCategory.Reactive, Loc.T("Zeigt, wie stark der Prozessor gerade arbeitet: grün = ruhig, rot = voll."), UsesSpeed: false),
    };

    private static readonly EffectInfo CustomInfo = new(LightMode.Custom, Loc.T("Eigener Effekt"), "\uE771", EffectCategory.Animated, Loc.T("Selbst gebaut."));

    public static bool Exists(LightMode mode) => mode == LightMode.Custom || All.Any(e => e.Mode == mode);
    public static EffectInfo Info(LightMode mode) => All.FirstOrDefault(e => e.Mode == mode) ?? CustomInfo;

    /// <summary>Info mit dem Namen und den Möglichkeiten eines eigenen Effekts.</summary>
    public static EffectInfo Info(LightMode mode, CustomEffect? custom) => mode != LightMode.Custom || custom == null ? Info(mode)
        : CustomInfo with { Name = custom.Name, Description = CustomEffect.Patterns.First(p => p.Pattern == custom.Pattern).Hint + Loc.T(" – selbst gebaut."), UsesCenter = custom.UsesCenter };

    public static bool NeedsKeys(LightMode mode) => mode is LightMode.Keys or LightMode.Heatmap;
    /// <summary>Musik-Effekte, die Farbe 1 und 2 benutzen; nur sie können die Farben vom Cover nehmen.</summary>
    public static bool UsesCover(LightMode mode) => NeedsAudio(mode, null) && Info(mode).UsesColor1;
    public static bool NeedsAudio(LightMode mode, BakedEffect? custom) =>
        mode is LightMode.Music or LightMode.BassPulse or LightMode.Spectrum || mode == LightMode.Custom && custom?.Music == true;

    // ======================================================================
    // Farbe einer LED
    // ======================================================================

    public static (double R, double G, double B) ColorAt(in LedPoint p, EffectContext c)
    {
        double t = c.T;
        var c1 = c.C1; var c2 = c.C2;
        switch (c.Mode)
        {
            case LightMode.Solid:
                return (c1.R, c1.G, c1.B);

            case LightMode.Gradient:
                return Mix(c1, c2, p.GX);

            case LightMode.Rainbow:
                return Hsv(Frac(t * 0.08) * 360, 1, 1);

            case LightMode.RainbowWave:
                return Hsv(Frac(p.GX - t * 0.35) * 360, 1, 1);

            case LightMode.SpiralRainbow:
            {
                double dx = (p.GX - c.CX) * 3, dy = p.GY - c.CY;
                double angle = Math.Atan2(dy, dx) / (2 * Math.PI);
                return Hsv(Frac(angle + Math.Sqrt(dx * dx + dy * dy) * 0.35 - t * 0.3) * 360, 1, 1);
            }

            case LightMode.ColorShift:
                return Mix(c1, c2, 0.5 + 0.5 * Math.Sin(t * 1.2));

            case LightMode.ColorWave:
                return Mix(c1, c2, 0.5 + 0.5 * Math.Sin(2 * Math.PI * (p.GX - t * 0.35)));

            case LightMode.ColorPulse:
            {
                // alle 0,9 s taucht an einer zufälligen Stelle ein Puls auf und breitet sich aus
                double period = 0.9, now = t / period, light = 0;
                for (int k = (int)Math.Floor(now) - 3; k <= (int)Math.Floor(now); k++)
                {
                    double age = (now - k) * period;
                    if (age < 0 || age > 2.6) continue;
                    double cx = Hash(k * 7 + 1), cy = Hash(k * 13 + 5);
                    double d = Dist(p, cx, cy);
                    double ring = Math.Exp(-Math.Pow((d - age * 0.35) / 0.09, 2)) * (1 - age / 2.6);
                    light = Math.Max(light, ring);
                }
                return Add(Scale(c2, 0.12), Scale(c1, light));
            }

            case LightMode.Breathing:
            {
                double v = 0.08 + 0.92 * (0.5 + 0.5 * Math.Sin(t * 2.2));
                return Scale(c1, v);
            }

            case LightMode.Heartbeat:
            {
                double beat = Frac(t * 0.6);
                double v = Math.Max(Math.Exp(-Math.Pow((beat - 0.08) / 0.04, 2)), 0.7 * Math.Exp(-Math.Pow((beat - 0.26) / 0.05, 2)));
                return Scale(c1, 0.06 + 0.94 * v);
            }

            case LightMode.Visor:
            {
                double pos = Math.Abs(Frac(t * 0.3) * 2 - 1);        // 0 → 1 → 0
                double d = p.GX - pos;
                double bar = Math.Exp(-Math.Pow(d / 0.05, 2));
                double trail = Math.Exp(-Math.Pow(d / 0.16, 2)) * 0.35;
                return Add(Scale(c2, 0.1), Scale(c1, Math.Max(bar, trail)));
            }

            case LightMode.Ripple:
            {
                double d = Dist(p, c.CX, c.CY);
                double f = Math.Pow(0.5 + 0.5 * Math.Sin(2 * Math.PI * (d * 2.5 - t * 0.6)), 2);
                return Mix(c2, c1, f);
            }

            case LightMode.Rain:
            {
                // 28 Spalten über den Aufbau, in jeder fällt ein Tropfen mit eigenem Tempo
                int col = (int)(p.GX * 28);
                double speed = 0.35 + Hash(col * 3 + 11) * 0.5;
                double head = Frac(t * speed + Hash(col * 5 + 2)) * 1.5 - 0.25;
                double y = p.Flat ? 0.5 : p.LY;
                double behind = head - y;
                double v = behind >= 0 && behind < 0.4 ? Math.Pow(1 - behind / 0.4, 2) : 0;
                return Add(Scale(c2, 0.06), Scale(c1, v));
            }

            case LightMode.Watercolor:
            {
                double n1 = Noise(p.GX * 3, p.GY * 1.6, t * 0.12);
                double n2 = Noise(p.GX * 2 + 40, p.GY * 1.6 + 10, t * 0.1);
                return Hsv(Frac(n1 * 1.3 + t * 0.015) * 360, 0.55 + 0.4 * n2, 0.85 + 0.15 * n2);
            }

            case LightMode.Plasma:
            {
                double x = (p.GX - c.CX) * 6 + 3, y = (p.GY - c.CY) * 3 + 1.5;   // verschiebt das Muster mit dem Mittelpunkt
                double v = Math.Sin(x + t) + Math.Sin((y + t) * 1.3) + Math.Sin((x + y + t) * 0.7) + Math.Sin(Math.Sqrt((x - 3) * (x - 3) + (y - 1.5) * (y - 1.5)) * 1.2 - t * 1.5);
                return Hsv(Frac(v / 8 + t * 0.05) * 360, 1, 1);
            }

            case LightMode.Fire:
            {
                double n = Noise(p.GX * 7, (p.Flat ? 0.5 : p.LY) * 3 + t * 1.6, t * 0.4);
                double heat = p.Flat ? 0.25 + 0.75 * n : n * 1.25 * (0.3 + 0.8 * p.LY);
                return FirePalette(Math.Clamp(heat, 0, 1));
            }

            case LightMode.Aurora:
            {
                return AuroraColor(p, t);
            }

            case LightMode.Starfield:
            {
                double rate = 0.4 + Hash(p.Seed) * 1.4;
                double v = Math.Pow(Math.Max(0, Math.Sin(t * rate * 2 + Hash(p.Seed + 77) * 6.28)), 14);
                var star = MixRaw((c1.R, c1.G, c1.B), (255, 255, 255), 0.5);
                return Add((3, 5, 18), (star.R * v, star.G * v, star.B * v));
            }

            case LightMode.Keys:
                return KeysColor(p, c);

            case LightMode.Custom:
                return c.Custom?.ColorAt(p, c) ?? Scale(c1, 1);

            case LightMode.Screen:
                return c.Screen?.Sample(p.Flat || p.LedsInDevice <= 4 ? -1 : p.LX, p.LY) ?? (0, 0, 0);

            case LightMode.Music:
                return MusicColor(p, c);

            case LightMode.CpuLoad:
            {
                double load = c.Cpu?.Load ?? 0;
                var col = Hsv(120 * (1 - load), 1, 1);   // grün → gelb → rot
                double fill = Math.Clamp((load - p.GX) / 0.04 + 0.5, 0, 1);
                return Scale(col, 0.1 + 0.9 * fill);
            }
        }
        return MoreEffects(p, c);
    }

    /// <summary>Effekt-Farbe; läuft er je Gerät, zählt die Lage im eigenen Gerät. Anzeigen und Anruf-Wellen betrifft das nicht.</summary>
    private static (double R, double G, double B) Placed(in LedPoint p, EffectContext c)
    {
        if (c.Own != null && c.Own.TryGetValue(p.Device, out var own))
        {
            var mine = ColorAt(p with { GX = p.LX, GY = p.LY, Aspect = p.OwnAspect }, own);
            return own.ForLeds && NeedsTone(own.Mode) ? LedTone(mine) : mine;
        }
        var everywhere = Shared(p, c);
        return c.ForLeds && NeedsTone(c.Mode) ? LedTone(everywhere) : everywhere;
    }

    private static bool NeedsTone(LightMode mode) => mode is LightMode.Aurora or LightMode.Thunder or LightMode.Christmas;

    /// <summary>Der Effekt, den alle Geräte gemeinsam zeigen.</summary>
    private static (double R, double G, double B) Shared(in LedPoint p, EffectContext c)
    {
        var on = c.MusicOn;
        // ohne Device: Zierlicht der App, kein echtes Gerät
        if (on.Spread == MusicSpread.Across || p.Device == "") return ColorAt(p, c);
        if (on.Spread == MusicSpread.One && p.Unit != on.Device) return (0, 0, 0);
        return ColorAt(p with { GX = p.LX, GY = p.LY, Aspect = p.OwnAspect }, c);
    }

    /// <summary>Endgültige Farbe einer LED: Effekt, bei einem Anruf mit den Anruf-Wellen darüber.</summary>
    public static (double R, double G, double B) Final(in LedPoint p, EffectContext c)
    {
        if (c.TestT >= 0) return TestPattern(p, c.TestT);
        if (c.White) return (255, 255, 255);
        var color = WithKeyLayer(p, c, Placed(p, c));
        if (c.ShortcutKeys && ShortcutColor(p.Key) is { } key) color = key;

        if (p.Key != RGB.NET.Core.LedId.Invalid)
        {
            int num = NumberIndex(p.Key), fkey = FIndex(p.Key);
            // Timer: oberste Reihe läuft leer (F-Tasten, bei 60 %-Tastaturen die Zahlenreihe)
            int timerIndex = c.TimerOnFRow ? fkey : num, timerKeys = c.TimerOnFRow ? 12 : 10;
            if (c.TimerLeft >= 0 && timerIndex >= 0)
                color = TimerColor(timerIndex, timerKeys, c);
            else if (c.LoadBar && num >= 0)
                color = LoadColor(num, c);

            if (c.Highlight != null && c.Highlight.Contains(p.Key)) color = c.HighlightColor;

            if (c.CapsOn && p.Key == RGB.NET.Core.LedId.Keyboard_CapsLock) color = (c.CapsColor.R, c.CapsColor.G, c.CapsColor.B);

            if (c.MicMuted && p.Key == RGB.NET.Core.LedId.Keyboard_Escape)
                color = Scale(((double)255, 0d, 0d), 0.75 + 0.25 * Math.Sin(c.RealTime * 4));
        }
        if (c.MicMuted && p.Headset) color = (255, 0, 0);

        double flashAge = c.RealTime - c.FlashStart;
        if (flashAge >= 0 && flashAge < c.FlashLength)
        {
            // weiche Pulse, je 0,55 s
            double v = Math.Pow(Math.Sin(Math.PI * Frac(flashAge / 0.55)), 2);
            var f = c.FlashColor;
            color = MixRaw(color, (f.R, f.G, f.B), v * 0.9);
        }
        return c.Ringing ? CallOverlay(p, c, color) : color;
    }

    /// <summary>
    /// Bildschirm → LED: Ein Bildschirm zeigt halbe Werte sehr dunkel (Gamma 2,2), eine LED leuchtet damit halb so hell wie voll.
    /// Ohne Umrechnung werden dunkle Stellen auf der Tastatur hell und Mischfarben blass – Violett sah aus wie Hellblau.
    /// </summary>
    private static (double R, double G, double B) LedTone((double R, double G, double B) c)
    {
        static double Tone(double v) => 255 * Math.Pow(Math.Clamp(v / 255, 0, 1), 2.0);
        return (Tone(c.R), Tone(c.G), Tone(c.B));
    }

    /// <summary>
    /// Testbild (16 s): je 2 s rot, grün, blau – zeigt, ob jede LED reagiert und die Farben stimmen.
    /// Dann 4 s ein weißer Balken von links nach rechts und 4 s von oben nach unten – zeigt, ob die Lage der LEDs stimmt.
    /// Zum Schluss 2 s alles weiß.
    /// </summary>
    private static (double, double, double) TestPattern(in LedPoint p, double t)
    {
        if (t < 2) return (255, 0, 0);
        if (t < 4) return (0, 255, 0);
        if (t < 6) return (0, 0, 255);
        if (t < 10)
        {
            double pos = (t - 6) / 4 * 1.2 - 0.1;
            double v = Math.Exp(-Math.Pow((p.GX - pos) / 0.05, 2));
            return (20 + 235 * v, 20 + 235 * v, 20 + 235 * v);
        }
        if (t < 14)
        {
            double pos = (t - 10) / 4 * 1.2 - 0.1;
            double v = Math.Exp(-Math.Pow((p.GY - pos) / 0.08, 2));
            return (20 + 235 * v, 20 + 235 * v, 20 + 235 * v);
        }
        return (255, 255, 255);
    }

    private static int NumberIndex(RGB.NET.Core.LedId k) => k switch
    {
        RGB.NET.Core.LedId.Keyboard_1 => 0, RGB.NET.Core.LedId.Keyboard_2 => 1, RGB.NET.Core.LedId.Keyboard_3 => 2,
        RGB.NET.Core.LedId.Keyboard_4 => 3, RGB.NET.Core.LedId.Keyboard_5 => 4, RGB.NET.Core.LedId.Keyboard_6 => 5,
        RGB.NET.Core.LedId.Keyboard_7 => 6, RGB.NET.Core.LedId.Keyboard_8 => 7, RGB.NET.Core.LedId.Keyboard_9 => 8,
        RGB.NET.Core.LedId.Keyboard_0 => 9, _ => -1,
    };

    private static int FIndex(RGB.NET.Core.LedId k) =>
        k >= RGB.NET.Core.LedId.Keyboard_F1 && k <= RGB.NET.Core.LedId.Keyboard_F12 ? k - RGB.NET.Core.LedId.Keyboard_F1 : -1;

    /// <summary>Auslastungs-Balken: Tasten füllen sich von links, grün → gelb → rot; geteilt = 1–5 CPU, 6–0 GPU.</summary>
    private static (double, double, double) LoadColor(int i, EffectContext c)
    {
        int keys = 10, pos = i;
        double load = Math.Max(c.CpuLoad, c.GpuLoad);
        if (c.LoadSplit)
        {
            keys = 5;
            pos = i % 5;
            load = i < 5 ? c.CpuLoad : c.GpuLoad;
        }
        double fill = Math.Clamp(load * keys - pos, 0, 1);
        var col = Hsv(120 * (1 - (pos + 0.5) / keys), 1, 1);
        return Add((10, 10, 14), Scale(col, fill));
    }

    /// <summary>Timer: Balken läuft von rechts nach links leer; im letzten Zehntel orange und pulsierend.</summary>
    private static (double, double, double) TimerColor(int i, int keys, EffectContext c)
    {
        double fill = Math.Clamp(c.TimerLeft * keys - i, 0, 1);
        (double R, double G, double B) col = (c.TimerColor.R, c.TimerColor.G, c.TimerColor.B);
        if (c.TimerLeft < 0.1) col = Scale(((double)255, 90d, 0d), 0.6 + 0.4 * Math.Sin(c.RealTime * 6));
        return Add((10, 10, 14), Scale(col, fill));
    }

    /// <summary>
    /// 60%-Keyboard: Farbe einer Shortcut-Taste, sonst null. Tasten sind nach ihrer Lage benannt (US-Namen):
    /// Komma/Punkt/Minus der deutschen Tastatur liegen auf CommaAndLessThan, PeriodAndBiggerThan und SlashAndQuestionMark.
    /// </summary>
    private static (double R, double G, double B)? ShortcutColor(RGB.NET.Core.LedId key) => key switch
    {
        RGB.NET.Core.LedId.Keyboard_H or RGB.NET.Core.LedId.Keyboard_J or
        RGB.NET.Core.LedId.Keyboard_U or RGB.NET.Core.LedId.Keyboard_K => (255, 255, 255),
        RGB.NET.Core.LedId.Keyboard_CommaAndLessThan or RGB.NET.Core.LedId.Keyboard_PeriodAndBiggerThan or
        RGB.NET.Core.LedId.Keyboard_SlashAndQuestionMark => (0, 255, 60),
        _ => null,
    };

    /// <summary>
    /// Discord-Anruf: Wellen laufen wie beim Radar vom Startpunkt (Standard: Mitte des Aufbaus) nach außen ((( ● ))),
    /// in der Mitte pulsiert ein Punkt. Farbe: Discord-Blurple. Der normale Effekt leuchtet schwach weiter.
    /// </summary>
    public static (double R, double G, double B) CallOverlay(in LedPoint p, EffectContext c, (double R, double G, double B) under)
    {
        double age = Math.Max(0, c.RealTime - c.RingStart);
        double fadeIn = Math.Min(1, age / 0.35);
        double d = Dist(p, c.RingX, c.RingY);

        // pulsierender Punkt am Startpunkt
        double center = Math.Exp(-Math.Pow(d / 0.06, 2)) * (0.65 + 0.35 * Math.Sin(age * 7));

        // so weit müssen die Wellen laufen, bis sie die entfernteste Ecke erreichen (aus der Mitte: 0,62)
        double reach = 0.62;
        foreach (var (cx, cy) in Corners)
            reach = Math.Max(reach, Span(p, c.RingX, c.RingY, cx, cy) + 0.07);
        double period = 1.1 * reach / 0.62;   // gleiches Tempo, egal wo sie starten

        // drei Wellen gleichzeitig unterwegs
        double waves = 0;
        for (int j = 0; j < 3; j++)
        {
            double r = Frac(age / period - j / 3.0) * reach;
            double ring = Math.Exp(-Math.Pow((d - r) / 0.035, 2)) * (1 - r / reach);
            waves = Math.Max(waves, ring);
        }

        double v = Math.Max(center, waves) * fadeIn;
        var dim = 1 - 0.85 * fadeIn;   // Effekt darunter tritt zurück
        (double R, double G, double B) blurple = (88, 101, 242);
        (double R, double G, double B) glow = (150, 160, 255);   // Wellenkamm etwas heller
        var wave = MixRaw(blurple, glow, Math.Pow(v, 3));
        return Add((under.R * dim, under.G * dim, under.B * dim), (wave.R * v, wave.G * v, wave.B * v));
    }

    private static (double, double, double) KeysColor(in LedPoint p, EffectContext c)
    {
        double light = 0, now = c.RealTime;
        foreach (var k in c.Keys)
        {
            if (k.Click != null) continue;
            double age = now - k.Time;
            if (age < 0 || age > 1.6) continue;
            double fade = 1 - age / 1.6;
            double d = Dist(p, k.GX, k.GY);
            double ring = Math.Exp(-Math.Pow((d - age * 0.45) / 0.025, 2)) * fade * 0.8;
            double spot = Math.Exp(-Math.Pow(d / 0.015, 2)) * Math.Exp(-age * 2.5);
            light = Math.Max(light, Math.Max(ring, spot));
        }
        return Add(Scale(c.C2, 0.12), Scale(c.C1, light));
    }

    private static (double, double, double) MusicColor(in LedPoint p, EffectContext c)
    {
        var audio = c.Audio;
        if (audio == null) return (0, 0, 0);
        var col = Mix(c.C1, c.C2, p.GX);
        if (p.Flat)
        {
            // kleine Geräte pumpen mit dem Bass
            return Scale(col, 0.05 + 0.95 * audio.Bass);
        }
        // Spektrum: links Bass, rechts Höhen, die Höhe der Säule ist die Lautstärke
        double level = audio.Band(p.GX);
        double height = 1 - p.LY;
        double v = Math.Clamp((level - height) / 0.12 + 0.5, 0, 1);
        return Scale(col, 0.04 + 0.96 * v);
    }

    // ======================================================================
    // Hilfsfunktionen
    // ======================================================================

    private static readonly (double X, double Y)[] Corners = { (0, 0), (1, 0), (0, 1), (1, 1) };

    /// <summary>Abstand zweier Punkte im Aufbau, mit demselben Seitenverhältnis wie <see cref="Dist"/>.</summary>
    private static double Span(in LedPoint p, double ax, double ay, double bx, double by)
    {
        double dx = bx - ax;
        double dy = (by - ay) * (p.Aspect > 0 ? p.Aspect : 1.0 / (3.0 * Math.Max(1, p.DeviceCount)));
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static double Dist(in LedPoint p, double x, double y)
    {
        // Aspect = Höhe/Breite des Aufbaus, damit Ringe rund bleiben (ohne Angabe: Geräte nebeneinander, je 3:1)
        double dx = p.GX - x;
        double dy = (p.GY - y) * (p.Aspect > 0 ? p.Aspect : 1.0 / (3.0 * Math.Max(1, p.DeviceCount)));
        return Math.Sqrt(dx * dx + dy * dy);
    }

    public static double Frac(double v) => v - Math.Floor(v);

    public static (double, double, double) Mix((byte R, byte G, byte B) a, (byte R, byte G, byte B) b, double f) =>
        (a.R + (b.R - a.R) * f, a.G + (b.G - a.G) * f, a.B + (b.B - a.B) * f);

    private static (double R, double G, double B) MixRaw((double R, double G, double B) a, (double R, double G, double B) b, double f) =>
        (a.R + (b.R - a.R) * f, a.G + (b.G - a.G) * f, a.B + (b.B - a.B) * f);

    private static (double, double, double) Scale((byte R, byte G, byte B) c, double f) => (c.R * f, c.G * f, c.B * f);
    private static (double, double, double) Scale((double R, double G, double B) c, double f) => (c.R * f, c.G * f, c.B * f);

    private static (double, double, double) Add((double R, double G, double B) a, (double R, double G, double B) b) =>
        (Math.Min(255, a.R + b.R), Math.Min(255, a.G + b.G), Math.Min(255, a.B + b.B));

    private static (double, double, double) FirePalette(double h)
    {
        if (h < 0.35) return MixRaw((0, 0, 0), (200, 20, 0), h / 0.35);
        if (h < 0.7) return MixRaw((200, 20, 0), (255, 120, 0), (h - 0.35) / 0.35);
        return MixRaw((255, 120, 0), (255, 220, 90), (h - 0.7) / 0.3);
    }

    public static (double R, double G, double B) Hsv(double h, double s, double v)
    {
        h = (h % 360 + 360) % 360;
        double c = v * s;
        double x = c * (1 - Math.Abs(h / 60 % 2 - 1));
        double m = v - c;
        (double r, double g, double b) = h switch
        {
            < 60 => (c, x, 0d),
            < 120 => (x, c, 0d),
            < 180 => (0d, c, x),
            < 240 => (0d, x, c),
            < 300 => (x, 0d, c),
            _ => (c, 0d, x),
        };
        return ((r + m) * 255, (g + m) * 255, (b + m) * 255);
    }

    /// <summary>Feste Zufallszahl 0…1 zu einer Zahl (gleiche Eingabe = gleiche Ausgabe).</summary>
    public static double Hash(int n)
    {
        unchecked
        {
            uint x = (uint)n * 747796405u + 2891336453u;
            x = ((x >> (int)((x >> 28) + 4)) ^ x) * 277803737u;
            x = (x >> 22) ^ x;
            return x / (double)uint.MaxValue;
        }
    }

    private static double Hash3(int x, int y, int z) => Hash(x * 73856093 ^ y * 19349663 ^ z * 83492791);

    /// <summary>Weiches Rauschen (Value Noise) 0…1 – Grundlage für Wasserfarbe, Feuer und Polarlicht.</summary>
    public static double Noise(double x, double y, double z)
    {
        int xi = (int)Math.Floor(x), yi = (int)Math.Floor(y), zi = (int)Math.Floor(z);
        double xf = x - xi, yf = y - yi, zf = z - zi;
        double u = xf * xf * (3 - 2 * xf), v = yf * yf * (3 - 2 * yf), w = zf * zf * (3 - 2 * zf);
        double L(double a, double b, double f) => a + (b - a) * f;
        double x00 = L(Hash3(xi, yi, zi), Hash3(xi + 1, yi, zi), u);
        double x10 = L(Hash3(xi, yi + 1, zi), Hash3(xi + 1, yi + 1, zi), u);
        double x01 = L(Hash3(xi, yi, zi + 1), Hash3(xi + 1, yi, zi + 1), u);
        double x11 = L(Hash3(xi, yi + 1, zi + 1), Hash3(xi + 1, yi + 1, zi + 1), u);
        return L(L(x00, x10, v), L(x01, x11, v), w);
    }
}
