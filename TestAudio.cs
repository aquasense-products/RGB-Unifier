#if UPDATETEST
using System.IO;
using System.Reflection;

namespace RgbZentrale;

/// <summary>Nur Testversion: Wärmebild auf Tastatur, Maus und anderen Geräten.</summary>
public static class HeatTest
{
    public static void Run(string file)
    {
        var lines = new List<string>();
        void Is(string what, bool ok) => lines.Add((ok ? "ok      " : "FALSCH  ") + what);
        KeyPress Key(double t) => new(0.3, 0.5, t, null, -1);
        KeyPress Click(double t) => new(0, 0, t, null, -1) { Click = (0.25, 0.2) };
        // Rot-Anteil: 0 = kalt, ab etwa 90 warm, 255 = heiß
        double Red(HeatKind kind, double x, double y, double now, IEnumerable<KeyPress> keys) =>
            Effects.Final(new LedPoint(kind == HeatKind.Keys ? x : 0.3, y, x, y, 1, false, 3, 99, Aspect: 0.33, Heat: kind),
                new EffectContext { Mode = LightMode.Heatmap, T = now, RealTime = now, Keys = keys.ToList() }).R;
        var typing = Enumerable.Range(0, 80).Select(i => Key(i * 0.2)).ToList();
        var clicking = Enumerable.Range(0, 20).Select(i => Click(i * 0.5)).ToList();
        void Say(string what, double v, Func<double, bool> good) => Is($"{what}: {v:0}", good(v));

        Say("Taste heiß nach Tippen", Red(HeatKind.Keys, 0.3, 0.5, 16, typing), v => v > 200);
        Say("Maus bleibt beim Tippen kalt", Red(HeatKind.Clicks, 0.25, 0.2, 16, typing), v => v < 5);
        Say("Headset wird beim Tippen warm", Red(HeatKind.Everything, 0.5, 0.5, 16, typing), v => v > 90);
        Say("ein Klick: Maustaste etwas warm", Red(HeatKind.Clicks, 0.25, 0.2, 0.1, clicking.Take(1)), v => v is > 20 and < 120);
        Say("viele Klicks: Maustaste heiß", Red(HeatKind.Clicks, 0.25, 0.2, 10, clicking), v => v > 200);
        Is("andere Seite der Maus kühler", Red(HeatKind.Clicks, 0.9, 0.9, 10, clicking) < Red(HeatKind.Clicks, 0.25, 0.2, 10, clicking));
        Say("Tastatur bleibt beim Klicken kalt", Red(HeatKind.Keys, 0.02, 0.02, 10, clicking), v => v < 5);
        Say("nach 40 s Pause alles kalt", new[] { HeatKind.Keys, HeatKind.Clicks, HeatKind.Everything }.Max(k => Red(k, 0.25, 0.2, 60, typing.Concat(clicking))), v => v < 5);
        Is("Gerätearten erkannt", FakeDevice.Make("a", "a", "a", "Mouse").Heat == HeatKind.Clicks && FakeDevice.Make("a", "a", "a", "Mousepad").Heat == HeatKind.Everything
            && FakeDevice.Make("a", "a", "a", "Keyboard", true).Heat == HeatKind.Keys && FakeDevice.Make("a", "a", "a", "Headset").Heat == HeatKind.Everything);
        File.WriteAllLines(file, lines);
    }
}

/// <summary>Nur Testversion: erfundener Ton durch die Tonmessung. Stille und Rauschen dürfen nichts anzeigen, leise Musik schon.</summary>
public static class AudioLevelTest
{
    private const int Rate = 48000, Block = 480;

    public static void Run(string file)
    {
        var lines = new List<string>();
        var random = new Random(1);
        double Noise(double a) => (random.NextDouble() * 2 - 1) * a;
        double Kick(int i, double a) => a * Math.Sin(2 * Math.PI * 60 * i / Rate) * Math.Exp(-(i % (Rate / 2)) / 6000.0);

        void Case(string name, Func<int, double> after, Func<double, bool> good, bool music = true)
        {
            var meter = new AudioMeter(MusicSource.NoCalls);
            meter.Dispose();   // keine echte Aufnahme, nur die Berechnung
            var feed = typeof(AudioMeter).GetMethod("Feed", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var data = new float[Block];
            double bass = 0;
            void Play(double seconds, Func<int, double> sound, bool measure)
            {
                int blocks = (int)(seconds * Rate / Block);
                for (int b = 0; b < blocks; b++)
                {
                    for (int i = 0; i < Block; i++) data[i] = (float)sound(b * Block + i);
                    feed.Invoke(meter, new object[] { 1u, data, Block, Rate });
                    if (measure && b > blocks - 200) bass = Math.Max(bass, meter.Bass);   // höchster Bass der letzten 2 s
                }
            }
            if (music) Play(5, i => Kick(i, 0.3), false);
            Play(25, after, true);
            lines.Add($"{(good(bass) ? "ok      " : "FALSCH  ")}{name}: Bass {bass:P0}");
        }

        Case("Musik, danach völlige Stille", _ => 0, b => b < 0.02);
        Case("Musik, danach Rauschen -90 dB", _ => Noise(3e-5), b => b < 0.05);
        Case("Musik, danach Rauschen -80 dB", _ => Noise(1e-4), b => b < 0.05);
        Case("Rauschen -80 dB von Anfang an", _ => Noise(1e-4), b => b < 0.05, false);
        Case("konstanter Versatz 0,01", _ => 0.01, b => b < 0.05);
        Case("Brummen 50 Hz bei -86 dB", i => 5e-5 * Math.Sin(2 * Math.PI * 50 * i / Rate), b => b < 0.05);
        Case("Musik in normaler Lautstärke", i => Kick(i, 0.3), b => b > 0.7);
        Case("Musik sehr leise, 5 % Lautstärke", i => Kick(i, 0.015), b => b > 0.7);
        Case("Musik extrem leise, -54 dB", i => Kick(i, 0.002), b => b > 0.7);
        File.WriteAllLines(file, lines);
    }
}
#endif
