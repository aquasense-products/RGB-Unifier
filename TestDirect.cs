#if UPDATETEST
using System.IO;

namespace RgbZentrale;

/// <summary>Nur Testversion, „--direkt-test datei“: MSI-Grafikkarte und NZXT-Lüfter mit erfundenen Geräten.</summary>
public static class DirectTest
{
    private sealed class FakeCard : IGpuLight
    {
        public readonly List<(byte Register, byte Value)> Log = new();
        public bool Fails;
        public (byte, byte, byte) Shown;
        public readonly Dictionary<byte, (byte R, byte G, byte B)> Blocks = new();
        public int Looks;   // wie oft ein eingebauter Effekt gestartet wurde
        public byte this[byte register] => _regs[register];
        private readonly byte[] _regs = new byte[256];
        public int Modes;
        public bool Write(byte register, byte value)
        {
            if (Fails) return false;
            Log.Add((register, value));
            _regs[register] = value;
            if (register == 0x22 && value == 0x13) { Shown = (_regs[0x30], _regs[0x31], _regs[0x32]); Modes++; }   // erst der Modus übernimmt die Farbe
            if (register == 0x22 && value is 0x04 or 0x07 or 0x08) Looks++;
            return true;
        }
        public bool WriteColor(byte register, (byte R, byte G, byte B) color)
        {
            if (Fails) return false;
            Blocks[register] = color;
            return MsiGpu.MayWriteColor(register);
        }
    }

    /// <summary>Wie das echte Gerät: Jede Frage lässt es von vorn suchen, die Antwort kommt erst nach der Suche.</summary>
    private sealed class SlowNzxt(int searchMs) : INzxtPort
    {
        public int Asked;
        private long _ready = long.MaxValue;
        public void Write(byte[] p) { if (p[0] == 0x20) { Asked++; _ready = Environment.TickCount64 + searchMs; } }
        public byte[]? Read(int timeoutMs)
        {
            long left = _ready == long.MaxValue ? timeoutMs : _ready - Environment.TickCount64;
            if (left >= timeoutMs) { Thread.Sleep(timeoutMs); return null; }
            if (left > 0) Thread.Sleep((int)left);
            _ready = long.MaxValue;
            var r = new byte[64];
            (r[0], r[1], r[14], r[15]) = (0x21, 0x03, 1, 0x0C);
            return r;
        }
        public void Dispose() { }
    }

    private sealed class FakeNzxt(byte[] lights) : INzxtPort
    {
        public readonly List<byte[]> Log = new();
        public bool Closed, Broken;
        private readonly Queue<byte[]> _replies = new();
        public void Write(byte[] p)
        {
            if (Broken) throw new IOException("weg");
            Log.Add(p);
            if (p[0] != 0x20) return;
            _replies.Enqueue(Reply(0x67, 0x02, Array.Empty<byte>()));   // Drehzahl-Meldung dazwischen
            _replies.Enqueue(Reply(0x21, 0x03, lights));
        }
        private static byte[] Reply(byte a, byte b, byte[] rest) { var r = new byte[64]; (r[0], r[1]) = (a, b); rest.CopyTo(r, 14); return r; }
        public byte[]? Read(int timeoutMs) => _replies.TryDequeue(out var r) ? r : null;
        public void Dispose() => Closed = true;
    }

    public static void Run(string file)
    {
        var lines = new List<string>();
        void Is(string what, bool ok) => lines.Add((ok ? "ok      " : "FALSCH  ") + what);

        // ----- MSI -----
        Is("MSI: Micks Karte erkannt", MsiGpu.ModelOf(0x270410DE, 0x51101462) == "RTX 4080 SUPRIM X");
        Is("MSI: andere Marke, andere Karte, AMD nicht", MsiGpu.ModelOf(0x270410DE, 0x51101043) == null && MsiGpu.ModelOf(0x270410DE, 0x00001462) == null && MsiGpu.ModelOf(0x27041002, 0x51101462) == null);
        Is("MSI: Speichern (3F) und alles Unbekannte gesperrt", Enumerable.Range(0, 256).Where(r => MsiGpu.MayWrite((byte)r)).SequenceEqual(new[] { 0x22, 0x2E, 0x30, 0x31, 0x32, 0x36, 0x38, 0x46 })
            && Enumerable.Range(0, 256).Where(r => MsiGpu.MayWriteColor((byte)r)).SequenceEqual(new[] { 0x27, 0x28, 0x29 }));

        var card = new FakeCard();
        var gpu = new MsiGpu(card, "RTX 4080 SUPRIM X", 1, run: false);
        double t = 0;
        void Play(double seconds, Func<double, (byte R, byte G, byte B)> color)
        {
            for (double end = t + seconds; t < end; t += 0.033) { var c = color(t); gpu.SetColor(0, c.R, c.G, c.B); gpu.Flush(t); gpu.Tick(t); }
        }
        gpu.Tick(0);
        Is("MSI: ohne Bild wird nichts gesendet", card.Log.Count == 0);
        Play(0.05, _ => (255, 0, 0));
        Is("MSI: erste Farbe sofort, mit Vorbereitung", card.Shown == (255, 0, 0) && card.Log.Take(2).SequenceEqual(new (byte, byte)[] { (0x2E, 0), (0x22, 0x1C) }));
        Play(8, _ => (255, 0, 0));
        Is("MSI: feste Farbe bleibt in Ruhe", card.Modes == 1);
        Play(4, _ => (255, 0, 0));
        Is("MSI: nach 10 s einmal wiederholt (MSI Center)", card.Modes == 2);
        Play(70, _ => (255, 0, 0));
        Is("MSI: nach 60 s ein letztes Mal", card.Modes == 3);
        int before = card.Modes;
        double start = t;
        Play(1.5, now => now - start < 0.4 ? ((byte)(255 - 600 * (now - start)), (byte)0, (byte)(600 * (now - start))) : ((byte)0, (byte)0, (byte)255));
        Is($"MSI: Überblenden gibt nur einen Wechsel ({card.Modes - before})", card.Modes - before == 1 && card.Shown == (0, 0, 255));
        before = card.Modes;
        Play(20, now => ((byte)(127 + 127 * Math.Sin(now * 2)), (byte)(127 + 127 * Math.Sin(now * 2 + 2)), (byte)(127 + 127 * Math.Sin(now * 2 + 4))));
        Is($"MSI: bewegter Effekt höchstens 1 Wechsel pro Sekunde ({card.Modes - before} in 20 s)", card.Modes - before is >= 14 and <= 21);
        Play(2, _ => (1, 2, 3));
        Is("MSI: am Ende steht die genaue Farbe", card.Shown == (1, 2, 3));
        card.Log.Clear();
        t += 60;
        Play(0.05, _ => (1, 2, 3));
        Is("MSI: nach Energiesparen neu gesendet", card.Shown == (1, 2, 3) && card.Log.Count == 7);
        card.Fails = true;
        Play(3, _ => (9, 9, 9));
        card.Fails = false;
        Play(3, _ => (9, 9, 9));
        Is("MSI: nach kurzem Fehler wieder da", card.Shown == (9, 9, 9));
        // eingebaute Effekte
        void PlayLook(double seconds, Func<double, CardLook?> look, Func<double, (byte R, byte G, byte B)>? color = null)
        {
            for (double end = t + seconds; t < end; t += 0.033) { var c = color?.Invoke(t) ?? ((byte)(127 + 127 * Math.Sin(t * 9)), (byte)7, (byte)7); gpu.SetColor(0, c.R, c.G, c.B); gpu.SetLook(look(t)); gpu.Flush(t); gpu.Tick(t); }
        }
        PlayLook(70, _ => null, _ => (9, 9, 9));   // Wiederholungen nach dem Aufwachen abwarten
        var tint = new double[] { 1, 1, 1 };
        CardLook? LookOf(LightMode mode, double speed = 1, bool reverse = false, double level = 1) => GpuEffects.For(new EffectContext { Mode = mode, C1 = (200, 100, 0), C2 = (0, 0, 100) }, speed, reverse, level, tint);
        var fire = LookOf(LightMode.Fire);
        int modes = card.Modes, looks = card.Looks;
        PlayLook(20, _ => fire);
        Is("MSI: bewegter Effekt wird einmal gestartet und dann in Ruhe gelassen", card.Looks - looks == 1 && card.Modes == modes && card[0x22] == 0x07);
        Is("MSI: Feuer in Rot, Orange, Gelb mit eigenen Farben", card[0x46] == 1 && card.Blocks[0x27] == (255, 0, 0) && card.Blocks[0x28] == (255, 70, 0) && card.Blocks[0x29] == (255, 160, 0) && card[0x36] == 100 && card[0x38] == 2);
        looks = card.Looks;
        start = t;
        PlayLook(4, now => LookOf(LightMode.Fire, level: Math.Max(0.3, 1 - (now - start) * 0.35)));
        Is($"MSI: Regler ziehen startet den Effekt nur am Ende neu ({card.Looks - looks})", card.Looks - looks == 1 && card.Blocks[0x27] == (76, 0, 0));
        modes = card.Modes;
        start = t;
        PlayLook(2, _ => null, now => ((byte)Math.Max(0, 255 - 600 * (now - start)), 0, 0));
        Is($"MSI: Licht aus nach dem Effekt direkt schwarz ({card.Modes - modes})", card.Modes - modes == 1 && card.Shown == (0, 0, 0) && card[0x22] == 0x13 && card[0x36] == 100);
        PlayLook(2, _ => LookOf(LightMode.RainbowWave, 2, true, 0.5));
        Is("MSI: Regenbogen nach links, schnell, gedimmt", card[0x22] == 0x08 && card[0x46] == 2 && card[0x38] == 1 && card[0x36] is 40 or 60);
        PlayLook(2, _ => LookOf(LightMode.Breathing, 0.3));
        Is("MSI: Atmen in Farbe 1, langsam", card[0x22] == 0x04 && card.Blocks[0x27] == (200, 100, 0) && card.Blocks[0x28] == (200, 100, 0) && card[0x38] == 4 && card[0x36] == 100);
        PlayLook(2, _ => LookOf(LightMode.ColorShift));
        Is("MSI: Farbwechsel zwischen beiden Farben", card[0x22] == 0x07 && card.Blocks[0x27] == (200, 100, 0) && card.Blocks[0x28] == (0, 0, 100) && card.Blocks[0x29] == (100, 50, 50));
        PlayLook(2, _ => LookOf(LightMode.Keys));
        Is("MSI: Tastenbeleuchtung bleibt ruhig", card[0x22] == 0x13 && card.Shown == (0, 0, 12));
        PlayLook(2, _ => fire);
        t += 60;
        looks = card.Looks;
        PlayLook(0.05, _ => fire);
        Is("MSI: Effekt nach Energiesparen sofort wieder da", card.Looks - looks == 1);
        var without = Effects.All.Where(e => e.Category == EffectCategory.Animated && LookOf(e.Mode) == null).Select(e => e.Mode).ToList();
        Is($"MSI: jeder bewegte Effekt hat einen passenden ({string.Join(" ", without)})", without.Count == 0);
        Is("MSI: feste Farben, Bildschirm und Auslastung ohne eingebauten Effekt", new[] { LightMode.Solid, LightMode.Gradient, LightMode.Screen, LightMode.CpuLoad, LightMode.Heatmap }.All(m => LookOf(m) == null));
        Is("MSI: Licht aus = kein Effekt", LookOf(LightMode.Fire, level: 0) == null);
        Is("MSI: nie gespeichert", card.Log.All(l => MsiGpu.MayWrite(l.Register)));
        Is("MSI: Symbol Grafikkarte", DeviceIcons.Detect(gpu) == DeviceKind.Gpu);

        // ----- NZXT -----
        var all = Enumerable.Range(0, 65536).Count(i => { var p = new byte[64]; (p[0], p[1]) = ((byte)(i >> 8), (byte)i); return NzxtProtocol.MaySend(p); });
        Is("NZXT: nur vier Lichtbefehle erlaubt, Pumpe und Drehzahl gesperrt", all == 4);
        var slow = new SlowNzxt(3300);   // so lange sucht Micks Controller
        Is("NZXT: einmal fragen und die lange Suche abwarten", NzxtHub.Create("2010", false, slow, () => null, run: false)?.Lights.Count == 1 && slow.Asked == 1);
        var mute = new SlowNzxt(60000);
        Is("NZXT: ohne Antwort nicht nachhaken", NzxtHub.Create("2010", false, mute, () => null, run: false, answerMs: 1500) == null && mute.Asked == 1);
        var wait = System.Diagnostics.Stopwatch.StartNew();
        Is("NZXT: Beenden wartet nicht auf die Antwort", NzxtHub.Create("2010", false, new SlowNzxt(60000), () => null, () => wait.ElapsedMilliseconds > 300, run: false) == null && wait.ElapsedMilliseconds < 1500);
        // zwei Anschlüsse: 1 Lüfter und 3 Lüfter, wie an Micks Controller
        var wire = new FakeNzxt(new byte[] { 2, 0x0C, 0, 0, 0, 0, 0, 0x0C, 0x0C, 0x0C, 0, 0, 0 });
        var spare = new FakeNzxt(new byte[] { 0 });
        var hub = NzxtHub.Create("2010", false, wire, () => spare, run: false)!;
        Is("NZXT: 8 und 24 LEDs", hub.Lights.Select(l => l.LedCount).SequenceEqual(new[] { 8, 24 }));
        Is("NZXT: Symbol Lüfter, auch an der Kraken", hub.Lights.All(l => DeviceIcons.Detect(l) == DeviceKind.Fan)
            && DeviceIcons.Detect(NzxtHub.Create("3008", true, new FakeNzxt(new byte[] { 1, 0x0C, 0x0C, 0, 0, 0, 0 }), () => null, run: false)!.Lights[0]) == DeviceKind.Fan);
        Is("NZXT: Positionen im Gerät", hub.Lights.All(l => l.LedX.Concat(l.LedY).All(v => v is >= 0 and <= 1) && !l.IsFlat));
        foreach (var l in hub.Lights) for (int i = 0; i < l.LedCount; i++) l.SetColor(i, (byte)(i + 1), 100, 200);
        wire.Log.Clear();
        hub.Send(1);
        var sent = wire.Log.ToList();
        Is("NZXT: Pakete je Anschluss", sent.Select(p => (p[0], p[1], p[2])).SequenceEqual(new (byte, byte, byte)[]
            { (0x22, 0x10, 1), (0x22, 0xA0, 1), (0x22, 0x10, 2), (0x22, 0x11, 2), (0x22, 0xA0, 2) }));
        Is("NZXT: Farben in Reihenfolge Grün, Rot, Blau", sent[0][4..10].SequenceEqual(new byte[] { 100, 1, 200, 100, 2, 200 }) && sent[3][4..7].SequenceEqual(new byte[] { 100, 21, 200 }) && sent[3][16..].All(b => b == 0));
        Is("NZXT: Anzeigen-Befehl", sent[1][..16].SequenceEqual(new byte[] { 0x22, 0xA0, 1, 0, 1, 0, 0, 0x28, 0, 0, 0x80, 0, 0x32, 0, 0, 1 }));
        hub.Send(1.1);
        Is("NZXT: gleiches Bild nicht doppelt", wire.Log.Count == sent.Count);
        hub.Send(1.6);
        Is("NZXT: nach einer halben Sekunde aufgefrischt", wire.Log.Count == 2 * sent.Count);
        hub.Lights[0].SetColor(0, 9, 9, 9);
        hub.Send(1.7);
        Is("NZXT: nur der geänderte Anschluss", wire.Log.Count == 2 * sent.Count + 2);
        Is("NZXT: unbekannte Antwort gibt kein Gerät", NzxtProtocol.ReadLights(new byte[64]) == null);

        // echter Faden: Kabel ab, dann wieder da
        var live = new FakeNzxt(new byte[] { 1, 0x0B, 0, 0, 0, 0, 0 });
        var second = new FakeNzxt(new byte[] { 0 });
        int opened = 0;
        var loop = NzxtHub.Create("2010", false, live, () => ++opened < 2 ? null : second)!;
        void Frames(int ms) { for (int i = 0; i < ms / 30; i++) { loop.Lights[0].SetColor(0, (byte)i, 0, 0); loop.Lights[0].Flush(); Thread.Sleep(30); } }
        Frames(300);
        bool ran = live.Log.Count > 6;
        live.Broken = true;
        Frames(200);
        bool lost = !loop.Connected && live.Closed;
        Frames(1500);
        Is("NZXT: läuft, merkt den Abbruch und verbindet neu", ran && lost && loop.Connected && second.Log.Count > 6);
        loop.Dispose();
        Is("NZXT: beim Beenden geschlossen", second.Closed);

        // ----- Logo für die Verknüpfungen -----
        string folder = Path.Combine(Path.GetTempPath(), "rgbu-logo-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "Logo 00000000.ico"), "alt");
        string first = Installer.WriteLogo(folder), again = Installer.WriteLogo(folder);
        using (var icon = new System.Drawing.Icon(first, 48, 48))
            Is("Logo: eigene Datei, gleicher Name bei gleichem Logo, altes entfernt", first == again && icon.Width == 48 && Directory.GetFiles(folder).SequenceEqual(new[] { first }));
        Directory.Delete(folder, true);

        File.WriteAllLines(file, lines);
    }

    /// <summary>„--direkt-echt datei“: 20 s an den echten Geräten, nur Licht. Lüfter laufend Rot–Blau, Karte erst Feuer, dann Farbwechsel.</summary>
    public static void RunReal(string file)
    {
        var lines = new List<string>();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var hubs = new List<NzxtHub>();
        foreach (var (path, key, kraken) in NzxtUsb.Plugged())
        {
            var port = NzxtUsb.Open(path);
            double before = clock.Elapsed.TotalSeconds;
            var hub = port == null ? null : NzxtHub.Create(key, kraken, port, () => NzxtUsb.Open(path));
            lines.Add($"{key}: {(port == null ? "gesperrt" : hub == null ? "keine Antwort" : string.Join(", ", hub.Lights.Select(l => $"{l.Name} {l.LedCount} LEDs")))} nach {clock.Elapsed.TotalSeconds - before:0.0} s");
            if (hub != null) hubs.Add(hub); else port?.Dispose();
        }
        var cards = MsiGpu.FindAll(out string status);
        lines.Add("MSI: " + status);
        foreach (var mode in new[] { LightMode.Fire, LightMode.ColorShift })
            for (double end = clock.Elapsed.TotalSeconds + 10; clock.Elapsed.TotalSeconds < end; Thread.Sleep(33))
            {
                double t = clock.Elapsed.TotalSeconds;
                foreach (var l in hubs.SelectMany(h => h.Lights))
                {
                    for (int i = 0; i < l.LedCount; i++) { double f = 0.5 + 0.5 * Math.Sin(t * 2 + l.LedX[i] * 4); l.SetColor(i, (byte)(255 * f), 0, (byte)(255 - 255 * f)); }
                    l.Flush();
                }
                foreach (var c in cards) { c.SetLook(GpuEffects.For(new EffectContext { Mode = mode, C1 = (255, 0, 0), C2 = (0, 0, 255) }, 1, false, 1, new double[] { 1, 1, 1 })); c.Flush(); }
            }
        lines.AddRange(hubs.SelectMany(h => h.Lights).Select(l => $"{l.Name}: {l.DirectInfo}"));
        lines.AddRange(cards.Select(c => $"{c.Name}: {c.DirectInfo}"));
        foreach (var h in hubs) h.Dispose();
        foreach (var c in cards) c.Dispose();
        lines.Add(NzxtUsb.CamRuns() ? "CAM läuft" : "CAM läuft nicht");
        File.WriteAllLines(file, lines);
    }
}
#endif
