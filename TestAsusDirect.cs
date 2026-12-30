#if UPDATETEST
using System.IO;
using System.Windows;
using RGB.NET.Core;

namespace RgbZentrale;

/// <summary>Erfundenes ASUS-Gerät (Mainboard oder Tastatur): antwortet wie beschrieben und merkt sich jedes Paket.</summary>
public sealed class FakeAsus
{
    public string Firmware = "AULA3-6K75-0206";
    public byte[] Table = Config(argb: 2, onboard: 3, rgb: 2);
    public Dictionary<int, byte>? Channels;      // Effektkanal → Art; null = kennt die Abfrage nicht
    public (byte, byte) Layout = (2, 3);         // deutsch, ISO
    public volatile bool Unplugged, Silent, Garbage, Refuse, Noise;
    public int Opened, Closed;
    private readonly List<byte[]> _sent = new();
    private int _channel;
    /// <summary>Was die Tasten gerade zeigen (Nummer → Farbe); schläft die Tastatur, geht ein Paket verloren.</summary>
    public readonly System.Collections.Concurrent.ConcurrentDictionary<byte, (byte, byte, byte)> Shown = new();

    public static byte[] Config(int argb, int onboard, int rgb)
    {
        var t = new byte[60];
        t[0x02] = (byte)argb; t[0x1B] = (byte)onboard; t[0x1D] = (byte)rgb;
        return t;
    }

    public List<byte[]> Sent { get { lock (_sent) return _sent.ToList(); } }
    public void Forget() { lock (_sent) _sent.Clear(); }
    /// <summary>Pakete, die etwas am Licht ändern (alles außer den Abfragen).</summary>
    public List<byte[]> Changing => Sent.Where(p => !(p[0] == 0xEC && p[1] is 0x82 or 0xB0 or 0x31 or 0xB1) && !(p[0] == 0 && p[1] == 0x12)).ToList();

    /// <summary>Unabhängig von der App: Alles, was speichern, umschalten oder Tasten ändern könnte.</summary>
    public bool Forbidden => Sent.Any(p => p.Length != 65
        || p[0] == 0xEC && (p[1] is not (0x82 or 0xB0 or 0x31 or 0xB1 or 0x35 or 0x40) || p[1] == 0x35 && (p[3] != 0 || p[4] != 0 || p[5] != 0xFF))
        || p[0] == 0x00 && !(p[1] == 0x12 && p[2] is 0x00 or 0x12 || p[1] == 0xC0 && p[2] == 0x81)
        || p[0] is not (0xEC or 0x00));

    public IAsusLink? Open()
    {
        if (Unplugged) return null;
        Interlocked.Increment(ref Opened);
        return new Link(this);
    }

    private sealed class Link(FakeAsus device) : IAsusLink
    {
        private readonly Queue<byte[]> _replies = new(new[] { new byte[65] });   // alte Meldung, die noch im Puffer liegt
        public void Dispose() => Interlocked.Increment(ref device.Closed);

        public byte[]? Read(int timeoutMs)
        {
            if (device.Unplugged) throw new IOException("abgesteckt");
            if (_replies.TryDequeue(out var r)) return r;
            Thread.Sleep(Math.Min(timeoutMs, 5));
            return null;
        }

        public void Write(byte[] p)
        {
            if (device.Unplugged) throw new IOException("abgesteckt");
            lock (device._sent) device._sent.Add((byte[])p.Clone());
            if (device.Silent) return;
            if (p[0] == 0 && p[1] == 0xC0) for (int i = 0; i < p[3]; i++) device.Shown[p[5 + i * 4]] = (p[6 + i * 4], p[7 + i * 4], p[8 + i * 4]);
            var r = new byte[65];
            if (device.Garbage) { Array.Fill(r, (byte)0xFF); _replies.Enqueue(r); return; }
            if (device.Noise) _replies.Enqueue(new byte[65]);
            if (p[0] == 0xEC)
            {
                r[0] = 0xEC;
                switch (p[1])
                {
                    case 0x82: r[1] = 0x02; System.Text.Encoding.ASCII.GetBytes(device.Firmware).CopyTo(r, 2); break;
                    case 0xB0: r[1] = 0x30; device.Table.CopyTo(r, 4); break;
                    case 0x31: device._channel = p[2]; return;
                    case 0xB1:
                        if (device.Channels == null) return;
                        r[1] = 0x31; r[2] = (byte)device._channel; r[3] = device.Channels.GetValueOrDefault(device._channel); r[5] = 120;
                        break;
                    default: return;
                }
            }
            else if (device.Refuse && p[1] == 0xC0) { r[1] = 0xFF; r[2] = 0xAA; }
            else
            {
                r[1] = p[1]; r[2] = p[2];
                if (p[1] == 0x12 && p[2] == 0x12) (r[5], r[6]) = device.Layout;
            }
            _replies.Enqueue(r);
        }
    }
}

/// <summary>Nur Testversion, „--asus-test datei“: ASUS ROG direkt per USB, komplett mit erfundenen Geräten.</summary>
public static class AsusDirectTest
{
    public static void Run(string file)
    {
        var lines = new List<string>();
        void Is(string what, bool ok) => lines.Add((ok ? "ok      " : "FALSCH  ") + what);
        void Part(string what, Action test)
        {
            try { test(); }
            catch (Exception ex) { Is($"{what} (Abbruch: {ex.GetType().Name} – {ex.Message})", false); }
        }
        static string Hex(byte[] p, int count) => Convert.ToHexString(p, 0, count);
        static byte[] Packet(string hex) { var p = new byte[65]; Convert.FromHexString(hex.Replace(" ", "")).CopyTo(p, 0); return p; }
        static bool Same(byte[] p, string hex) => p.AsSpan().SequenceEqual(Packet(hex));
        static bool Until(Func<bool> done, int ms = 4000)
        {
            for (long end = Environment.TickCount64 + ms; Environment.TickCount64 < end; Thread.Sleep(5)) if (done()) return true;
            return done();
        }
        static void Paint(DeviceEntry d, byte r, byte g, byte b) { for (int i = 0; i < d.LedCount; i++) d.SetColor(i, r, g, b); d.Flush(); }
        var retry = AsusConnection.RetryMs;
        AsusConnection.RetryMs = new[] { 60, 60, 60 };

        Part("Paketaufbau", () =>
        {
            Is("Abfrage Firmware EC 82", Same(AsusProtocol.AskFirmware(), "EC82"));
            Is("Abfrage Konfiguration EC B0", Same(AsusProtocol.AskConfig(), "ECB0"));
            Is("Abfrage Kanal EC 31 05, EC B1", Same(AsusProtocol.SelectChannel(5), "EC3105") && Same(AsusProtocol.AskChannel(), "ECB1"));
            Is("Direktmodus EC 35 02 00 00 FF", Same(AsusProtocol.DirectMode(2), "EC35020000FF"));
            Is("Tastatur-Abfragen 12 00 und 12 12", Same(AsusProtocol.AskKeyboard(), "001200") && Same(AsusProtocol.AskLayout(), "001212"));

            var one = AsusProtocol.Colors(4, new byte[] { 1, 2, 3, 4, 5, 6 });
            Is("2 LEDs: ein Paket mit Anwenden-Bit", one.Count == 1 && Same(one[0], "EC 40 84 00 02 010203 040506"));
            var rgb = Enumerable.Range(0, 45 * 3).Select(i => (byte)i).ToArray();
            var three = AsusProtocol.Colors(1, rgb);
            Is("45 LEDs: 20 + 20 + 5", three.Count == 3 && Hex(three[0], 5) == "EC40010014" && Hex(three[1], 5) == "EC40011414" && Hex(three[2], 5) == "EC40812805");
            Is("nur das letzte Paket hat das Anwenden-Bit", three.Take(2).All(p => (p[2] & 0x80) == 0) && (three[2][2] & 0x80) != 0);
            Is("Farben lückenlos auf die Pakete verteilt", three[0][5..65].Concat(three[1][5..65]).Concat(three[2][5..20]).SequenceEqual(rgb) && three[2][20..].All(b => b == 0));
            Is("genau 20 LEDs: ein Paket", AsusProtocol.Colors(0, new byte[60]) is [var p20] && Hex(p20, 5) == "EC40800014");
            Is("120 LEDs: 6 Pakete, letztes ab 100", AsusProtocol.Colors(0, new byte[360]) is { Count: 6 } p120 && Hex(p120[5], 5) == "EC40806414");
            Is("keine LEDs: kein Paket", AsusProtocol.Colors(0, Array.Empty<byte>()).Count == 0);

            var keys = AsusProtocol.KeyColors(Enumerable.Range(1, 32).Select(i => ((byte)i, (byte)10, (byte)20, (byte)i)).ToList());
            Is("32 Tasten: 15 + 15 + 2", keys.Count == 3 && Hex(keys[0], 9) == "00C0810F00010A1401" && Hex(keys[2], 5) == "00C0810200" && keys[2][13..].All(b => b == 0));
            Is("alle Pakete 65 Byte", three.Concat(keys).All(p => p.Length == 65));
        });

        Part("Zulassungsliste", () =>
        {
            string[] board = { "EC82", "ECB0", "EC3100", "EC310F", "ECB1", "EC35000000FF", "EC350F0000FF", "EC4084000101", "EC40000014" };
            Is("Mainboard: erlaubte Pakete gehen durch", board.All(h => AsusGate.Allows(Packet(h), board: true)));
            string[] never =
            {
                "EC3F55", "EC3F", "EC52530001", "EC5253", "EC35000001FF", "EC35000100FF", "EC3500000001", "EC350000", "EC35100000FF", "EC35000000FF01",
                "EC36000001", "EC360001000000", "EC3B0000FF", "EC3110", "EC310001", "EC820001", "ECB001", "ECB10001",
                "EC40800015", "EC40800000", "EC40900001", "EC40C00001", "EC40080001", "EC40806514", "EC408000010102030405", "EC", "00", "0050", "EE82", "005055",
            };
            foreach (var h in never) Is($"Mainboard: {h} abgewiesen", !AsusGate.Allows(Packet(h), board: true));
            Is("Tastatur: erlaubte Pakete gehen durch", new[] { "001200", "001212", "00C08101000A010203", "00C0810F00" }.All(h => AsusGate.Allows(Packet(h), board: false)));
            string[] neverKeys =
            {
                "005055", "005003", "0050", "00512C", "005100", "005120", "005118", "005128", "005129", "0053", "004160", "0041", "00C081", "00C0811000", "00C0810101",
                "00C0820100", "00C08101000102030405", "001201", "00120001", "00", "EC82", "EC3F55", "EC4080000101",
            };
            foreach (var h in neverKeys) Is($"Tastatur: {h} abgewiesen", !AsusGate.Allows(Packet(h), board: false));
            Is("falsche Länge abgewiesen", !AsusGate.Allows(new byte[] { 0xEC, 0x82 }, true) && !AsusGate.Allows(Packet("EC82").Append((byte)0).ToArray(), true) && !AsusGate.Allows(new byte[64], false));

            // Zufällige Pakete: Was durchkommt, muss auch vor der unabhängigen Prüfung der Gegenstelle bestehen
            var random = new Random(1);
            int passed = 0;
            bool safe = true;
            for (int i = 0; i < 400_000; i++)
            {
                var p = new byte[65];
                bool forBoard = i % 2 == 0;
                p[0] = (byte)(forBoard ? 0xEC : 0);
                for (int n = 1; n <= random.Next(1, 7); n++) p[n] = random.Next(3) == 0 ? (byte)random.Next(256) : new byte[] { 0, 1, 0x12, 0x31, 0x35, 0x36, 0x3F, 0x40, 0x50, 0x51, 0x52, 0x55, 0x80, 0x81, 0x82, 0xB0, 0xB1, 0xC0, 0xFF }[random.Next(19)];
                if (!AsusGate.Allows(p, forBoard)) continue;
                passed++;
                var fake = new FakeAsus { Silent = true };
                fake.Open()!.Write(p);
                safe &= !fake.Forbidden;
            }
            Is($"400.000 Zufallspakete: nichts Verbotenes kommt durch ({passed} erlaubte)", safe && passed > 50);

            var device = new FakeAsus();
            using var port = new AsusPort(device.Open()!, board: true);
            bool threw = false;
            try { port.Send(Packet("EC3F55")); } catch (AsusException) { threw = true; }
            Is("verbotenes Paket wirft und erreicht das Gerät nicht", threw && device.Sent.Count == 0);
        });

        Part("Mainboard lesen", () =>
        {
            static AsusBoardInfo? Info(FakeAsus f) { try { using var port = new AsusPort(f.Open()!, true); return AsusBoardInfo.Read(port); } catch (AsusException) { return null; } }

            var b650 = Info(new FakeAsus());
            Is("Firmware und Zahlen gelesen (trotz alter Meldung im Puffer)", b650 is { Firmware: "AULA3-6K75-0206", Onboard: 3, Headers: 2 });
            Is("ohne Kanalabfrage: Onboard = Kanal 0, Header ab 1", b650!.BoardChannels.SequenceEqual(new byte[] { 0 }) && b650.HeaderChannels.SequenceEqual(new byte[] { 1, 2 }));
            var ar32 = Info(new FakeAsus { Firmware = "AULA3-AR32-0207", Table = FakeAsus.Config(3, 5, 1) });
            Is("AULA3-AR32 ohne Kanalabfrage: Header ab 0, Onboard danach", ar32!.HeaderChannels.SequenceEqual(new byte[] { 0, 1, 2 }) && ar32.BoardChannels.SequenceEqual(new byte[] { 3 }));
            var asked = Info(new FakeAsus { Firmware = "AULA3-AR32-0304", Table = FakeAsus.Config(3, 5, 1), Channels = new() { [0] = 0x10, [1] = 0x11, [2] = 0x12, [3] = 0x20, [4] = 0x21, [5] = 0x22 } });
            Is("AULA3-AR32 mit Kanalabfrage: 0–2 fest, 3–5 Header", asked!.BoardChannels.SequenceEqual(new byte[] { 0, 1, 2 }) && asked.HeaderChannels.SequenceEqual(new byte[] { 3, 4, 5 }));
            var half = Info(new FakeAsus { Firmware = "AULA3-AR32-0304", Table = FakeAsus.Config(2, 3, 0), Channels = new() { [0] = 0x10, [1] = 0x20 } });
            Is("unvollständige Kanalliste: feste Regel", half!.HeaderChannels.SequenceEqual(new byte[] { 0, 1 }) && half.BoardChannels.SequenceEqual(new byte[] { 2 }));
            var plain = new FakeAsus { Channels = new() { [0] = 0x10, [1] = 0x20, [2] = 0x21 } };
            Is("andere Firmware: nur die zwei Abfragen, kein EC 31", Info(plain) is { Headers: 2 } && plain.Sent.Count == 2 && !plain.Sent.Any(p => p[1] is 0x31 or 0xB1));
            var bare = Info(new FakeAsus { Table = FakeAsus.Config(2, 0, 2) });
            Is("ohne Onboard-LEDs: Header ab 0", bare is { Onboard: 0 } && bare.HeaderChannels.SequenceEqual(new byte[] { 0, 1 }));
            Is("fremde Meldungen dazwischen stören nicht", Info(new FakeAsus { Noise = true }) is { Headers: 2 });

            foreach (var (what, fake) in new (string, FakeAsus)[]
            {
                ("keine Antwort", new() { Silent = true }), ("Unsinn als Antwort", new() { Garbage = true }), ("9 Header", new() { Table = FakeAsus.Config(9, 3, 0) }),
                ("200 Onboard-LEDs", new() { Table = FakeAsus.Config(2, 200, 0) }), ("gar keine LEDs", new() { Table = FakeAsus.Config(0, 0, 0) }),
                ("leere Firmware", new() { Firmware = "" }), ("Firmware mit Steuerzeichen", new() { Firmware = "\u0001\u0002AB" }),
            })
                Is($"{what}: abgelehnt, nichts verändert", Info(fake) == null && fake.Changing.Count == 0);
        });

        Part("Mainboard steuern", () =>
        {
            var fake = new FakeAsus();
            var board = AsusBoard.Find(fake.Open, new[] { 0, 30 });
            Is("gefunden: Mainboard und ein Header", board.Parts.Select(p => p.LedCount).SequenceEqual(new[] { 3, 30 }) && board.Parts[0].TypeName.StartsWith("Mainboard") && board.Parts[1].TypeName.StartsWith("LedStripe"));
            Is("Header ist flach und läuft von links nach rechts", board.Parts[1].IsFlat && board.Parts[1].LedX.SequenceEqual(board.Parts[1].LedX.Order()) && board.Parts[1].LedX.All(x => x is >= 0 and < 1));
            Is("Suchen ändert nichts am Gerät", fake.Changing.Count == 0 && fake.Opened == fake.Closed);
            board.Start();
            Thread.Sleep(150);
            Is("ohne Bild kein Farbpaket", fake.Changing.Count == 0);
            fake.Forget();
            Paint(board.Parts[1], 9, 8, 7);
            Is("Header: Direktmodus nur für seinen Kanal, dann Farben", Until(() => fake.Changing.Count == 3) && Same(fake.Changing[0], "EC35020000FF") && Hex(fake.Changing[1], 8) == "EC40010014090807" && Hex(fake.Changing[2], 8) == "EC4081140A090807");
            Paint(board.Parts[0], 1, 2, 3);
            Is("Onboard: Kanal 0 und Direktkanal 04", Until(() => fake.Changing.Count == 5) && Same(fake.Changing[3], "EC35000000FF") && Same(fake.Changing[4], "EC40840003010203010203010203"));
            Thread.Sleep(120);
            Paint(board.Parts[0], 1, 2, 3); Paint(board.Parts[1], 9, 8, 7);
            Thread.Sleep(150);
            Is("gleiches Bild wird nicht nochmal geschickt", fake.Changing.Count == 5);
            Is("Header ohne LED-Zahl bekommt nichts", !fake.Changing.Any(p => p[1] == 0x35 && p[2] == 1 || p[1] == 0x40 && (p[2] & 0x0F) == 0));

            fake.Forget();
            long start = Environment.TickCount64;
            for (int i = 0; i < 100; i++) { Paint(board.Parts[0], (byte)i, 0, 0); Thread.Sleep(10); }
            Paint(board.Parts[0], 222, 0, 0);
            Until(() => fake.Changing.LastOrDefault() is { } p && p[5] == 222);
            double seconds = (Environment.TickCount64 - start) / 1000.0;
            Is($"höchstens 25 Bilder je Sekunde ({fake.Changing.Count} in {seconds:0.0} s)", fake.Changing.Count <= seconds * 25 + 2 && fake.Changing.Count > 10);
            Is("das neueste Bild kommt an", fake.Changing[^1][5] == 222);

            fake.Unplugged = true;
            Paint(board.Parts[0], 1, 1, 1);
            Is("abgezogen: Verbindung zu, kein Absturz", Until(() => !board.Live && fake.Opened == fake.Closed));
            fake.Forget();
            fake.Unplugged = false;
            Is("wieder da: Direktmodus und ganzes Bild neu", Until(() => fake.Changing.Count == 5) && Same(fake.Changing[0], "EC35000000FF") && Hex(fake.Changing[1], 8) == "EC40840003010101" && Same(fake.Changing[2], "EC35020000FF"));

            fake.Forget();
            board.Refresh();
            Is("nach dem Energiesparen: alles neu", Until(() => fake.Changing.Count == 5));

            fake.Forget();
            var fewer = board.SetHeaders(new[] { 0, 10 });
            Is("Header verkleinert: neue Teile", fewer.Select(p => p.LedCount).SequenceEqual(new[] { 3, 10 }) && ReferenceEquals(fewer[0], board.Parts[0]) && fewer[1].Id == "ASUS direkt|ARGB 2");
            Paint(board.Parts[1], 5, 5, 5);
            Is("übrige LEDs werden einmal dunkel", Until(() => fake.Changing.Count(p => p[1] == 0x40) == 2) && fake.Changing.Where(p => p[1] == 0x40).ToArray() is [var a, var b] && a[4] == 20 && a[5 + 9 * 3] == 5 && a[5 + 10 * 3] == 0 && b[4] == 10 && b[5] == 0);
            fake.Forget();
            Paint(board.Parts[1], 6, 6, 6);
            Is("danach nur noch die 10", Until(() => fake.Changing.Count == 1) && Hex(fake.Changing[0], 5) == "EC4081000A");
            fake.Forget();
            board.SetHeaders(new[] { 0, 0 });
            Is("Header auf 0: einmal dunkel", Until(() => fake.Changing.Count == 1) && Hex(fake.Changing[0], 5) == "EC4081000A" && fake.Changing[0][5..].All(x => x == 0));
            Thread.Sleep(120);
            Is("… und dann nichts mehr", fake.Changing.Count == 1 && board.Parts.Count == 1);
            Is("unsinnige LED-Zahlen werden begrenzt", board.SetHeaders(new[] { 999, -5, 7 }).Select(p => p.LedCount).SequenceEqual(new[] { 3, AsusBoard.MaxHeaderLeds }));

            board.Dispose();
            Is("beendet: Verbindung geschlossen", fake.Opened == fake.Closed);
            fake.Forget();
            Paint(board.Parts[0], 7, 7, 7);
            Thread.Sleep(120);
            Is("nach dem Beenden kein Paket mehr", fake.Sent.Count == 0);
            Is("im ganzen Ablauf nichts Verbotenes", !fake.Forbidden);
        });

        Part("Mainboard macht nicht mit", () =>
        {
            var fake = new FakeAsus();
            var board = AsusBoard.Find(fake.Open, new[] { 10, 10 });
            fake.Forget();
            fake.Table = FakeAsus.Config(4, 9, 0);
            board.Start();
            foreach (var part in board.Parts) Paint(part, 1, 1, 1);
            Is("andere Antwort als beim Suchen: aufgegeben, nichts gesendet", Until(() => board.Problem != null) && fake.Changing.Count == 0);
            int opened = fake.Opened;
            Thread.Sleep(300);
            Is("danach Ruhe", fake.Opened == opened && fake.Opened == fake.Closed);
            board.Dispose();
        });

        Part("Tastatur", () =>
        {
            foreach (var model in AsusKeyboard.Models)
            {
                foreach (bool? iso in new bool?[] { true, false, null })
                {
                    var layout = AsusKeyboard.LayoutOf(model, iso);
                    var codes = layout.Codes.SelectMany(c => c).ToList();
                    if (codes.Count != codes.Distinct().Count() || layout.Ids.Length != layout.Ids.Distinct().Count() || layout.X.Concat(layout.Y).Any(v => v is < 0 or >= 1) || KeyboardGeometry.LooksBroken(layout.X, layout.Y))
                        Is($"{model.Name}, ISO {iso}: Tastentabelle", false);
                }
            }
            Is($"{AsusKeyboard.Models.Length} Modelle: jede Taste einmal, alle im Bild", !lines.Any(l => l.StartsWith("FALSCH") && l.Contains("Tastentabelle")));
            Is("keine Kennung doppelt", AsusKeyboard.Models.Select(m => m.ProductId).Distinct().Count() == AsusKeyboard.Models.Length);

            byte Code(int pid, LedId id, bool? iso = true) { var l = AsusKeyboard.LayoutOf(AsusKeyboard.Models.First(m => m.ProductId == pid), iso); int i = Array.IndexOf(l.Ids, id); return i < 0 ? (byte)0xFF : l.Codes[i][0]; }
            Is("Flare: Win 0D, Alt 15", Code(0x1875, LedId.Keyboard_LeftGui) == 0x0D && Code(0x1875, LedId.Keyboard_LeftAlt) == 0x15);
            Is("Scope und Flare II: Win 15, Alt 1D", new[] { 0x18F8, 0x19FE, 0x190C }.All(p => Code(p, LedId.Keyboard_LeftGui) == 0x15 && Code(p, LedId.Keyboard_LeftAlt) == 0x1D));
            Is("Stichproben: Q 12, L 53, Num5 A3, Pfeil hoch 8C", Code(0x18F8, LedId.Keyboard_Q) == 0x12 && Code(0x18F8, LedId.Keyboard_L) == 0x53 && Code(0x18F8, LedId.Keyboard_Num5) == 0xA3 && Code(0x18F8, LedId.Keyboard_ArrowUp) == 0x8C);
            Is("Scope II 96: F1 08, Q 0A, Num5 83", Code(0x1AAE, LedId.Keyboard_F1) == 0x08 && Code(0x1AAE, LedId.Keyboard_Q) == 0x0A && Code(0x1AAE, LedId.Keyboard_Num5) == 0x83);
            Is("TKL ohne Ziffernblock", Code(0x190C, LedId.Keyboard_Num5) == 0xFF && Code(0x190C, LedId.Keyboard_PrintScreen) == 0xFF && Code(0x190C, LedId.Keyboard_I) == 0x4A);
            Is("ISO: <> und # da, \\ nicht", Code(0x18F8, LedId.Keyboard_NonUsBackslash) == 0x0C && Code(0x18F8, LedId.Keyboard_NonUsTilde) == 0x6B && Code(0x18F8, LedId.Keyboard_Backslash) == 0xFF);
            Is("ANSI: \\ da, <> und # nicht", Code(0x18F8, LedId.Keyboard_NonUsBackslash, false) == 0xFF && Code(0x18F8, LedId.Keyboard_NonUsTilde, false) == 0xFF && Code(0x18F8, LedId.Keyboard_Backslash, false) == 0x7A);
            Is("unbekannte Sprache: alle drei", Code(0x18F8, LedId.Keyboard_NonUsBackslash, null) == 0x0C && Code(0x18F8, LedId.Keyboard_Backslash, null) == 0x7A);
            Is("Sprache erkannt: DE 203 ISO, US 117 ANSI, 0 unbekannt", AsusKeyboard.IsIso(2, 3) == true && AsusKeyboard.IsIso(1, 17) == false && AsusKeyboard.IsIso(0, 0) == null);

            var fake = new FakeAsus();
            var kb = AsusKeyboard.Find(0x18F8, fake.Open);
            Is("Scope gefunden, ISO", kb.Name == "ROG Strix Scope" && kb.IsKeyboard && kb.FindKey(LedId.Keyboard_NonUsBackslash) >= 0 && kb.FindKey(LedId.Keyboard_Backslash) < 0);
            Is("A links von L, Esc über Leertaste", kb.LedX[kb.FindKey(LedId.Keyboard_A)] < kb.LedX[kb.FindKey(LedId.Keyboard_L)] && kb.LedY[kb.FindKey(LedId.Keyboard_Escape)] < kb.LedY[kb.FindKey(LedId.Keyboard_Space)]);
            Is("US-Tastatur ohne <>", AsusKeyboard.Find(0x18F8, new FakeAsus { Layout = (1, 17) }.Open).FindKey(LedId.Keyboard_NonUsBackslash) < 0);
            Is("Suchen ändert nichts", fake.Changing.Count == 0);
            kb.Start();
            Paint(kb, 1, 2, 3);
            int packets = (int)Math.Ceiling(kb.LedCount / 15.0);
            Is($"erstes Bild: alle {kb.LedCount} Tasten in {packets} Paketen", Until(() => fake.Changing.Count == packets) && fake.Changing.Sum(p => p[3]) == kb.LedCount && fake.Changing[0][3] == 15);
            Thread.Sleep(120);
            fake.Forget();
            kb.SetColor(kb.FindKey(LedId.Keyboard_Q), 200, 100, 50); kb.Flush();
            Is("eine Taste geändert: nur sie", Until(() => fake.Changing.Count == 1) && Same(fake.Changing[0], "00C0810100 12C86432"));
            fake.Unplugged = true;
            kb.SetColor(0, 9, 9, 9); kb.Flush();
            Until(() => !kb.Live);
            fake.Forget();
            fake.Unplugged = false;
            Is("abgezogen und wieder da: ganzes Bild neu", Until(() => fake.Changing.Sum(p => p[3]) == kb.LedCount));

            // Bild steht, Tastatur wird ab- und wieder angesteckt: die alte Verbindung meldet das erst bei der nächsten Frage
            AsusConnection.IdleMs = 80;
            fake.Forget();
            Is("stehendes Bild: nur eine Abfrage als Lebenszeichen", Until(() => fake.Sent.Count > 0) && fake.Changing.Count == 0 && Same(fake.Sent[0], "001200"));
            fake.Unplugged = true;
            Until(() => !kb.Live);
            fake.Forget();
            fake.Unplugged = false;
            Is("stehendes Bild kommt nach dem Anstecken zurück", Until(() => fake.Changing.Sum(p => p[3]) == kb.LedCount));
            // Funktastatur schläft: keine Antwort. Das ist kein Fehler, und nach dem Aufwachen ist das Bild wieder da
            Until(() => kb.Live);
            fake.Silent = true;
            fake.Forget();
            Thread.Sleep(800);
            Is("schläft: nicht aufgegeben, Verbindung bleibt", kb.Problem == null && kb.Live && fake.Changing.Count == 0);
            fake.Silent = false;
            Is("aufgewacht: ganzes Bild neu", Until(() => fake.Changing.Sum(p => p[3]) == kb.LedCount));
            AsusConnection.IdleMs = 5000;

            // Schläft bei bewegtem Effekt: Q bewegt sich weiter, L wechselt im Schlaf nur einmal die Farbe
            Paint(kb, 1, 1, 1);
            Until(() => fake.Shown.Values.All(c => c == (1, 1, 1)));
            int step = 0;
            void Move(int count) { for (int i = 0; i < count; i++) { kb.SetColor(kb.FindKey(LedId.Keyboard_Q), (byte)++step, 0, 0); kb.Flush(); Thread.Sleep(45); } }
            fake.Silent = true;
            kb.SetColor(kb.FindKey(LedId.Keyboard_L), 7, 7, 7);
            Move(25);
            Is("schläft: L kam nicht an", fake.Shown[0x53] == (1, 1, 1) && kb.Problem == null);
            fake.Silent = false;
            for (int i = 0; i < 10 && fake.Shown[0x53] != (7, 7, 7); i++) Move(5);
            Is("aufgewacht bei bewegtem Effekt: auch L stimmt", fake.Shown[0x53] == (7, 7, 7));
            Thread.Sleep(1300);
            fake.Forget();
            Move(10);
            Is("danach wieder nur die bewegte Taste", fake.Changing.Count > 0 && fake.Changing.All(p => p[3] == 1));

            // Nach dem Energiesparen: neu verbinden, während sie noch schläft
            fake.Silent = true;
            fake.Forget();
            kb.Refresh();
            Is("schläft beim Neuverbinden: mehr als drei Versuche, nicht aufgegeben", Until(() => fake.Sent.Count >= 5, 8000) && kb.Problem == null && fake.Changing.Count == 0);
            fake.Silent = false;
            Is("dann aufgewacht: ganzes Bild da", Until(() => fake.Changing.Sum(p => p[3]) == kb.LedCount));
            kb.Dispose();
            Is("beendet, Verbindung zu, nichts Verbotenes", fake.Opened == fake.Closed && !fake.Forbidden);

            var twice = AsusKeyboard.Find(0x1AAE, new FakeAsus().Open);
            Is("Leertaste mit drei LEDs zählt als eine Taste", twice.LedIds.Count(i => i == LedId.Keyboard_Space) == 1);

            var refusing = new FakeAsus { Refuse = true };
            var stubborn = AsusKeyboard.Find(0x1875, refusing.Open);
            stubborn.Start();
            Paint(stubborn, 1, 1, 1);
            Is("lehnt Farben ab: nach 3 Versuchen aufgegeben", Until(() => stubborn.Problem != null) && refusing.Changing.Count == 3 && !stubborn.Live);
            stubborn.Dispose();

            foreach (var (what, bad) in new (string, FakeAsus)[] { ("keine Antwort", new() { Silent = true }), ("Unsinn", new() { Garbage = true }) })
            {
                bool rejected = false;
                try { AsusKeyboard.Find(0x18F8, bad.Open); } catch (AsusException) { rejected = true; }
                Is($"Tastatur, {what}: abgelehnt, nichts verändert", rejected && bad.Changing.Count == 0 && bad.Opened == bad.Closed);
            }
        });

        Part("Einschalten in der App", () =>
        {
            Is("nur die belegten Kennungen", AsusUsb.BoardIds.Order().SequenceEqual(new[] { 0x18F3, 0x1939, 0x19AF, 0x1AA6, 0x1BED }) && AsusKeyboard.Models.All(m => !AsusUsb.BoardIds.Contains(m.ProductId)) && !AsusKeyboard.Models.Any(m => m.ProductId is 0x1ACE or 0x1A55 or 0x1A07));
            Is("Vorgabe aus", !new Settings().AsusDirectOn && new Settings().AsusHeaderLeds.Count == 0);

            (LightingEngine Engine, FakeAsus Board, FakeAsus Keyboard) Make(params DeviceEntry[] others)
            {
                var board = new FakeAsus(); var keyboard = new FakeAsus();
                LightingEngine.AsusSearch = () => new() { new(0x19AF, board.Open), new(0x1875, keyboard.Open) };
                var engine = new LightingEngine();
                engine.SetOrder(others);
                return (engine, board, keyboard);
            }

            static BrandStatus Status(LightingEngine e) => e.Statuses.FirstOrDefault(s => s.Brand == "ASUS") ?? new("ASUS", false, "");
            LightingEngine.AsusArmoury = () => false;

            var (off, b1, k1) = Make();
            off.CheckAsusDirect();
            Thread.Sleep(200);
            Is("aus: wird angeboten, aber kein einziges Paket und keine Verbindung", off.AsusDirectOffered && b1.Sent.Count + k1.Sent.Count + b1.Opened + k1.Opened == 0 && off.Devices.Count == 0);
            _ = DiagnosticReport.Build(off, new Settings());
            Is("aus: auch der Fehlerbericht sendet nichts", b1.Sent.Count + k1.Sent.Count == 0);

            foreach (var other in new[] { FakeDevice.Make("a", "ROG STRIX B650-A", "ASUS", "Mainboard"), FakeDevice.Make("b", "ROG Strix Scope", "OpenRGB", "Keyboard", true) })
            {
                var (busy, b2, k2) = Make(other);
                busy.SetAsusDirect(true, new[] { 10, 10 });
                busy.CheckAsusDirect();
                Thread.Sleep(200);
                Is($"„{other.Manufacturer} {other.Name}“ läuft schon: nicht angeboten, kein Paket", !busy.AsusDirectOffered && b2.Sent.Count + k2.Sent.Count == 0 && busy.Devices.Count == 1);
                busy.Dispose();
            }

            var (none, _, _) = Make();
            LightingEngine.AsusSearch = () => new();
            none.CheckAsusDirect();
            Is("kein ASUS-Gerät: nichts angeboten", !none.AsusDirectOffered);

            var (on, b3, k3) = Make(FakeDevice.Make("ms", "G502 X", "Logitech", "Mouse"));
            on.CheckAsusDirect();
            int replaced = 0;
            on.DevicesReplaced += () => Interlocked.Increment(ref replaced);
            on.SetAsusDirect(true, new[] { 0, 12 });
            Is("eingeschaltet: Mainboard, Header 2 und Tastatur kommen dazu", Until(() => on.Devices.Count == 4) && Until(() => replaced == 1) && Until(() => Status(on).Connected));
            foreach (var d in on.Devices) Paint(d, 1, 2, 3);
            Is("verbunden: drei Geräte gezählt", Until(() => Status(on).Text.Contains("(3 ")));
            Is("beide bekommen Farben", Until(() => b3.Changing.Count > 0 && k3.Changing.Count > 0));
            string report = DiagnosticReport.Build(on, new Settings());
            Is("Fehlerbericht: Firmware und Konfiguration", report.Contains("ASUS AM USB") && report.Contains("AULA3-6K75-0206") && report.Contains("Header 2"));
            on.SetAsusDirect(true, new[] { 8, 12 });
            Is("Header 1 eingetragen: kommt dazu", on.Devices.Any(d => d.Id == "ASUS direkt|ARGB 1" && d.LedCount == 8) && on.Devices.Count == 5);
            on.SetAsusDirect(false, new[] { 8, 12 });
            Is("ausgeschaltet: Geräte weg, Verbindungen zu", on.Devices.Count == 1 && Until(() => b3.Opened == b3.Closed && k3.Opened == k3.Closed) && on.Statuses.Any(s => s is { Brand: "ASUS", Connected: false }));
            b3.Forget(); k3.Forget();
            Thread.Sleep(200);
            Is("ausgeschaltet: Ruhe auf der Leitung", b3.Sent.Count + k3.Sent.Count == 0);
            on.SetAsusDirect(true, new[] { 0, 0 });
            on.SetAsusDirect(false, new[] { 0, 0 });
            Is("schnell an und aus: nichts bleibt offen", Until(() => b3.Opened == b3.Closed && k3.Opened == k3.Closed) && Until(() => on.Devices.Count == 1));
            on.SetAsusDirect(true, new[] { 0, 0 });
            Until(() => on.Devices.Count == 3);
            on.Dispose();
            Is("App beendet: alles geschlossen", b3.Opened == b3.Closed && k3.Opened == k3.Closed && !b3.Forbidden && !k3.Forbidden);

            on.CheckAsusDirect();
            Thread.Sleep(100);
            Is("App beendet: eine späte Meldung startet nichts mehr", b3.Opened == b3.Closed && k3.Opened == k3.Closed && on.Devices.Count == 1);

            var (two, _, _) = Make();
            var second = new FakeAsus();
            LightingEngine.AsusSearch = () => new() { new(0x18F3, new FakeAsus().Open), new(0x19AF, second.Open) };
            two.CheckAsusDirect();
            two.SetAsusDirect(true, Array.Empty<int>());
            Is("zwei Mainboard-Controller: nur der erste", Until(() => two.Devices.Count == 1) && second.Opened == 0);
            two.Dispose();

            // Tastatur schläft schon beim Start der App
            var (early, b5, k5) = Make();
            k5.Silent = true;
            early.AsusDirectOn = true;
            early.CheckAsusDirect();
            Is("Tastatur schläft beim Start: Hinweis im Status, Mainboard läuft schon", Until(() => Status(early) is { Connected: true } s && s.Text.Contains("eine Taste drücken")) && early.Devices.Count == 1);
            Is("… mehr als drei Versuche, nicht aufgegeben", Until(() => k5.Opened >= 5, 8000) && k5.Changing.Count == 0 && Status(early).Text.Contains("eine Taste drücken"));
            k5.Silent = false;
            Is("… aufgewacht: kommt dazu, Hinweis weg", Until(() => early.Devices.Count == 2) && Until(() => !Status(early).Text.Contains("eine Taste drücken")));

            // Abziehen und Wiederkommen im Status
            int told = 0;
            early.StatusesChanged += () => Interlocked.Increment(ref told);
            AsusConnection.IdleMs = 80;
            b5.Unplugged = k5.Unplugged = true;
            Is("abgezogen: Status nicht mehr verbunden, Oberfläche erfährt es", Until(() => !Status(early).Connected) && Until(() => told > 0));
            b5.Unplugged = k5.Unplugged = false;
            Is("wieder da: Status wieder verbunden", Until(() => Status(early).Connected && Status(early).Text.Contains("(2 ")));
            k5.Unplugged = true;
            Is("nur die Tastatur weg: Mainboard zählt weiter", Until(() => Status(early) is { Connected: true } s && s.Text.Contains("(1 ") && s.Text.Contains("nicht angesteckt")));
            k5.Unplugged = false;
            Until(() => Status(early).Text.Contains("(2 "));
            AsusConnection.IdleMs = 5000;

            // Aufgegeben, dann „Übernehmen“
            k5.Garbage = true;
            early.RefreshAsusDirect();
            Is("falsche Antworten: aufgegeben, steht im Status", Until(() => Status(early).Text.Contains("Fehlerbericht"), 8000));
            k5.Garbage = false;
            Thread.Sleep(300);
            Is("… und bleibt es von selbst", Status(early).Text.Contains("Fehlerbericht"));
            early.SetAsusDirect(true, Array.Empty<int>());
            Is("„Übernehmen“ versucht es neu", Until(() => Status(early) is { Connected: true } s && s.Text.Contains("(2 ") && !s.Text.Contains("Fehlerbericht")));
            early.Dispose();

            // Mainboard ohne eigene LEDs
            var (bare, b6, k6) = Make();
            LightingEngine.AsusSearch = () => new() { new(0x19AF, b6.Open) };
            b6.Table = FakeAsus.Config(2, 0, 0);
            bare.CheckAsusDirect();
            bare.SetAsusDirect(true, new[] { 0, 0 });
            Is("nur ARGB, noch keine Zahlen: verbunden, bitte eintragen", Until(() => Status(bare) is { Connected: true } s && s.Text.Contains("LED-Zahlen eintragen")) && bare.AsusHeaders == 2 && b6.Changing.Count == 0);
            bare.SetAsusDirect(true, new[] { 5, 0 });
            Is("… eingetragen: ein Gerät", Until(() => Status(bare).Text.Contains("(1 ")) && !Status(bare).Text.Contains("eintragen"));
            bare.Dispose();

            // Armoury Crate läuft
            var (paused, b7, k7) = Make();
            bool armoury = true;
            LightingEngine.AsusArmoury = () => armoury;
            paused.AsusDirectOn = true;
            paused.CheckAsusDirect();
            Thread.Sleep(200);
            Is("Armoury Crate läuft: startet nicht von selbst, kein Paket", b7.Opened + k7.Opened == 0 && paused.AsusDirectOffered && Status(paused) is { Connected: false } s1 && s1.Text.Contains("pausiert"));
            paused.SetAsusDirect(true, Array.Empty<int>());
            Thread.Sleep(200);
            Is("… auch „Übernehmen“ wartet", b7.Opened + k7.Opened == 0 && Status(paused).Text.Contains("pausiert"));
            armoury = false;
            paused.SetAsusDirect(true, Array.Empty<int>());
            Is("… beendet und „Übernehmen“: läuft", Until(() => paused.Devices.Count == 2 && Status(paused).Connected));
            armoury = true;
            paused.SetAsusDirect(true, Array.Empty<int>());
            Is("… wieder gestartet und „Übernehmen“: pausiert, Verbindungen zu", paused.Devices.Count == 0 && Status(paused).Text.Contains("pausiert") && Until(() => b7.Opened == b7.Closed && k7.Opened == k7.Closed));
            paused.SetAsusDirect(false, Array.Empty<int>());
            Is("… ausgeschaltet: nicht mehr „pausiert“", Status(paused).Text.Contains("nicht eingeschaltet"));
            paused.Dispose();
            LightingEngine.AsusArmoury = () => false;

            // Ausschalten, während noch Meldungen unterwegs sind
            var (race, b8, k8) = Make();
            race.CheckAsusDirect();
            AsusConnection.IdleMs = 1;
            bool clean = true;
            for (int i = 0; i < 25; i++)
            {
                race.SetAsusDirect(true, Array.Empty<int>());
                Thread.Sleep(i * 6);
                b8.Unplugged = i % 2 == 0;
                race.SetAsusDirect(false, Array.Empty<int>());
                clean &= Status(race).Text.Contains("nicht eingeschaltet");
                Thread.Sleep(40);
                clean &= Status(race).Text.Contains("nicht eingeschaltet") && race.Devices.Count == 0;
                b8.Unplugged = false;
            }
            AsusConnection.IdleMs = 5000;
            Is("25-mal schnell an und aus: Status bleibt „nicht eingeschaltet“", clean && Until(() => b8.Opened == b8.Closed && k8.Opened == k8.Closed));
            race.Dispose();
            Is("überall nichts Verbotenes", new[] { b5, k5, b6, b7, k7, b8, k8 }.All(d => !d.Forbidden));

            var (broken, b4, k4) = Make();
            b4.Garbage = true;
            broken.CheckAsusDirect();
            broken.SetAsusDirect(true, Array.Empty<int>());
            Is("Mainboard antwortet unpassend: Tastatur geht trotzdem", Until(() => broken.Devices.Count == 1) && broken.Devices[0].IsKeyboard && b4.Changing.Count == 0);
            broken.Dispose();
        });

        Part("USB-Liste im Fehlerbericht", () =>
        {
            const string path = @"\\?\hid#vid_0b05&pid_19af&mi_02&col01#7&2a1b3c4d&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}";
            string line = AsusUsb.Describe(0x19AF, "AURA LED Controller", path, new uint[] { 0xFF7200A1 }, 65, 65, 0);
            lines.Add("        " + line);
            Is("Kennung, Name, Schnittstelle, Usage und Längen", line == "USB 0B05:19AF „AURA LED Controller“ mi_02 col01, Usage FF72:00A1, Pakete ein/aus/Feature 65/65/0 (Mainboard)");
            Is("kein Gerätepfad, keine Seriennummer", !line.Contains('#') && !line.Contains("2a1b3c4d", StringComparison.OrdinalIgnoreCase));
            Is("fremdes ASUS-Gerät ohne Zusatz", AsusUsb.Describe(0x1ACE, "", @"\\?\hid#vid_0b05&pid_1ace#x", Array.Empty<uint>(), 0, 0, 0) == "USB 0B05:1ACE, Pakete ein/aus/Feature 0/0/0");
        });

        AsusConnection.RetryMs = retry;
        LightingEngine.AsusSearch = AsusUsb.Plugged;
        LightingEngine.AsusArmoury = AsusAuraDevice.ArmouryCrateRuns;
        File.WriteAllLines(file, lines.Append($"{lines.Count(l => l.StartsWith("ok "))} ok, {lines.Count(l => l.StartsWith("FALSCH"))} falsch"));
    }
}

public partial class MainWindow
{
    /// <summary>UPDATETEST_NUR=asus: Zeile und Fenster „ASUS ROG“ mit erfundenem Mainboard und erfundener Tastatur, Ergebnis in asus.txt.</summary>
    private List<(string, Action)> AsusSteps(string dir)
    {
        var board = new FakeAsus(); var keyboard = new FakeAsus();
        LightingEngine.AsusSearch = () => new() { new(0x19AF, board.Open), new(0x18F8, keyboard.Open) };
        LightingEngine.AsusArmoury = () => false;
        void Is(string what, bool ok) => File.AppendAllText(Path.Combine(dir, "asus.txt"), (ok ? "ok      " : "FALSCH  ") + what + "\n");
        AsusDirectWindow Win() => Application.Current.Windows.OfType<AsusDirectWindow>().First();
        void Shot(string name) => SavePng((System.Windows.Media.Visual)Win().Content, 524, (int)((FrameworkElement)Win().Content).ActualHeight, Path.Combine(dir, name + ".png"));
        void Press() => Win().ApplyButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        int Packets() => board.Sent.Count + keyboard.Sent.Count;
        return new()
        {
            ("asus1-liste", () => { _engine.SetOrder(_engine.Devices.Where(d => d.Manufacturer != "ASUS")); _engine.CheckAsusDirect(); ShowStatuses(connecting: false); Is("aus: Zeile da, kein Paket", AsusLine() != null && Packets() == 0); }),
            ("asus2-offen", () => Dispatcher.BeginInvoke(OpenAsusDirect)),
            ("asus3-an", () => { Shot("asus-fenster1"); Is("Haken aus, keine Felder, kein Paket", Win().On.IsChecked == false && Win().Headers.Count == 0 && Packets() == 0); Win().On.IsChecked = true; Press(); }),
            ("asus4-warten", () => { }), ("asus5-warten", () => { }),
            ("asus6-felder", () => { Shot("asus-fenster2"); Is("verbunden: zwei Felder mit 0, gemerkt", Win().Headers.Count == 2 && Win().Headers.All(h => h.Text == "0") && _settings.AsusDirectOn && _engine.Devices.Any(d => d.Name == "ROG Strix Scope")); Win().Headers[0].Text = "999"; Win().Headers[1].Text = "abc"; Press(); }),
            ("asus7-begrenzt", () => { Is("999 wird 120, Unsinn wird 0", Win().Headers[0].Text == "120" && Win().Headers[1].Text == "0" && _settings.AsusHeaderLeds.Take(2).SequenceEqual(new[] { 120, 0 }) && _engine.Devices.Any(d => d.LedCount == 120)); Win().Close(); }),
            ("asus8-geraete", () => { _engine.SetAsusDirect(false, _settings.AsusHeaderLeds); Is("wieder aus: Geräte weg", !_engine.Devices.Any(d => d.Manufacturer == "ASUS")); Is("nichts Verbotenes", !board.Forbidden && !keyboard.Forbidden); }),
        };
    }
}
#endif
