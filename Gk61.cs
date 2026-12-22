using System.Buffers.Binary;
using HidSharp;
using RGB.NET.Core;

namespace RgbZentrale;

/// <summary>Verbindung zur Tastatur: 64-Byte-Pakete hin und zurück (für Tests austauschbar).</summary>
public interface IGk61Link : IDisposable
{
    void Write(byte[] packet);
    /// <summary>Nächstes Paket der Tastatur oder null, wenn in der Zeit nichts kommt.</summary>
    byte[]? Read(int timeoutMs);
}

/// <summary>
/// Skyloong GK61 / SK61 mit Kabel (USB 1EA7:0907, „GK6X“-Firmware) – direkt per USB, ohne Hersteller-Programm.
/// Die Tastatur hat dafür einen Echtzeit-Modus: Der PC schickt Tastenbelegung und Farben, nichts davon wird in der
/// Tastatur gespeichert. Beim Beenden schaltet sie zurück in ihren normalen Modus.
/// Protokoll nach github.com/pixeltris/GK6X (MIT). Nie senden: 0x03 (Neustart in den Update-Modus) und 0x41 (ändert die USB-Kennung).
/// </summary>
public sealed class Gk61Keyboard : DeviceEntry, IDisposable
{
    public const int VendorId = 0x1EA7, ProductId = 0x0907;

    private const byte OpInfo = 0x01, OpMode = 0x0B, OpPing = 0x0C, OpKeys = 0x16, OpLightConfig = 0x17, OpLive = 0x1A;
    private const byte ModeNormal = 1, ModeLive = 5;
    private const int LiveLeds = 132, Chunk = 56;

    private readonly Func<IGk61Link?> _connect;
    private readonly byte[][] _codes;            // je LED die Nummern in der Tastatur (Leertaste und Leisten haben mehrere)
    private readonly byte[] _colors, _next;
    private readonly object _lock = new();
    private readonly AutoResetEvent _wake = new(false);
    private Thread? _thread;
    private volatile bool _stop;
    private bool _changed;
    private bool _noReplies;                     // manche Firmware bestätigt die Farb-Pakete nicht
    private int _missing;

    public uint Model { get; }
    /// <summary>Im Echtzeit-Modus, Farben kommen an (soweit die App das sehen kann).</summary>
    public volatile bool Live;
    /// <summary>Aufgegeben: Die Tastatur versteht den Echtzeit-Modus nicht.</summary>
    public volatile string? Problem;

    // ======================================================================
    // Suchen
    // ======================================================================

    /// <summary>Sucht die Tastatur und fragt nur ab, welches Modell es ist – ändert nichts an ihr.</summary>
    public static Gk61Keyboard? Find(out string status) => Find(OpenUsb, out status);

    public static Gk61Keyboard? Find(Func<IGk61Link?> connect, out string status)
    {
        try
        {
            using var link = connect();
            if (link == null) { status = Loc.T("keine GK61 gefunden"); return null; }
            uint model = ReadModel(link);
            var layout = LayoutOf(model);
            DiagLog.Add($"GK61: Modell {model}{(layout == null ? " (unbekannt)" : "")}");
            if (layout == null) { status = Loc.F($"Tastatur gefunden, aber Modell {model} kennt die App noch nicht"); return null; }
            status = Loc.T("GK61 gefunden");
            return new Gk61Keyboard(connect, model, layout) { Id = "Skyloong|GK61|1", Name = "GK61", Manufacturer = "Skyloong",
                IsKeyboard = true, TypeName = "Keyboard (direkt per USB)", PositionSource = "aus der Tastenlage",
                LedX = layout.X, LedY = layout.Y, LedIds = layout.Ids };
        }
        catch (Exception ex)
        {
            DiagLog.Add("GK61 suchen", ex);
            status = Loc.T("Tastatur gefunden, antwortet aber nicht – läuft das GK6X-Programm noch?");
            return null;
        }
    }

    private Gk61Keyboard(Func<IGk61Link?> connect, uint model, KeyLayout layout)
    {
        _connect = connect;
        Model = model;
        _codes = layout.Codes;
        _colors = new byte[_codes.Length * 3];
        _next = new byte[_codes.Length * 3];
    }

    private static uint ReadModel(IGk61Link link)
    {
        var reply = Request(link, Packet(OpInfo, 8), 1000);
        if (reply[2] != 1) throw new Gk61Exception(Loc.T("Modell-Abfrage abgelehnt"));
        return BinaryPrimitives.ReadUInt32LittleEndian(reply.AsSpan(8));
    }

    // ======================================================================
    // Farben
    // ======================================================================

    public override void SetColor(int led, byte r, byte g, byte b)
    {
        _next[led * 3] = r;
        _next[led * 3 + 1] = g;
        _next[led * 3 + 2] = b;
    }

    public override int FindKey(LedId id) => Array.IndexOf(LedIds, id);

    /// <summary>Neues Bild bereitlegen – gesendet wird im eigenen Thread, damit die anderen Geräte nicht warten.</summary>
    public override void Flush()
    {
        lock (_lock)
        {
            if (_next.AsSpan().SequenceEqual(_colors)) return;
            _next.CopyTo(_colors, 0);
            _changed = true;
        }
        _wake.Set();
    }

    public void Start()
    {
        if (_thread != null) return;
        _stop = false;
        Problem = null;
        _thread = new Thread(Run) { IsBackground = true, Name = "GK61" };
        _thread.Start();
        AppDomain.CurrentDomain.ProcessExit += OnExit;
        AppDomain.CurrentDomain.UnhandledException += OnExit;   // auch bei einem Absturz zurück in den normalen Modus
    }

    private void OnExit(object? sender, EventArgs e) => Dispose();

    /// <summary>Beendet den Echtzeit-Modus; die Tastatur läuft danach wieder wie ohne die App.</summary>
    public void Dispose()
    {
        AppDomain.CurrentDomain.ProcessExit -= OnExit;
        AppDomain.CurrentDomain.UnhandledException -= OnExit;
        _stop = true;
        _wake.Set();
        if (_thread != null && _thread != Thread.CurrentThread) _thread.Join(3000);
        _thread = null;
    }

    private void Run()
    {
        IGk61Link? link = null;
        long nextTry = 0, lastSent = 0;
        int failures = 0;
        while (!_stop)
        {
            _wake.WaitOne(100);
            if (_stop) break;
            try
            {
                if (!Enabled)
                {
                    // In der App ausgeschaltet: der Tastatur ihr eigenes Licht zurückgeben
                    if (link != null) { Leave(link); link.Dispose(); link = null; }
                    continue;
                }
                if (link == null)
                {
                    if (Problem != null || Environment.TickCount64 < nextTry) continue;
                    link = _connect();
                    if (link == null) { nextTry = Environment.TickCount64 + 3000; continue; }   // abgesteckt: später nochmal schauen
                    if (ReadModel(link) != Model) throw new Gk61Exception(Loc.T("anderes Modell angesteckt"));
                    Enter(link);
                    lock (_lock) _changed = true;
                }

                byte[]? frame = null;
                lock (_lock)
                    if (_changed) { frame = BuildFrame(); _changed = false; }
                if (frame != null)
                {
                    SendFrame(link, frame);
                    Live = true;
                    failures = 0;
                    lastSent = Environment.TickCount64;
                }
                else if (Environment.TickCount64 - lastSent > 1500)
                {
                    // Lebenszeichen, sonst könnte die Tastatur den Echtzeit-Modus verlassen
                    Request(link, Packet(OpPing, 0), 1000);
                    lastSent = Environment.TickCount64;
                }
            }
            catch (Exception ex)
            {
                DiagLog.Add("GK61", ex);
                if (link != null) { Leave(link); link.Dispose(); link = null; }
                Live = false;
                nextTry = Environment.TickCount64 + 3000;
                // Die Tastatur ist da, versteht uns aber nicht: nicht endlos weiter versuchen
                if (ex is Gk61Exception && ++failures >= 3) Problem = ex.Message;
            }
        }
        if (link != null) { Leave(link); link.Dispose(); }
        Live = false;
    }

    // ======================================================================
    // Protokoll
    // ======================================================================

    /// <summary>Echtzeit-Modus an – gleiche Reihenfolge wie das Hersteller-Programm.</summary>
    private void Enter(IGk61Link link)
    {
        _noReplies = false;
        _missing = 0;
        Request(link, Packet(OpPing, 0), 1000);
        Request(link, Packet(OpMode, ModeLive), 1000);
        Request(link, Packet(OpPing, 0), 1000);
        foreach (var p in Split(OpKeys, 1, KeyTable())) Request(link, p, 1000);          // was jede Taste tippt
        foreach (var p in Split(OpKeys, 3, Enumerable.Repeat((byte)0xFF, 128).ToArray())) Request(link, p, 1000);   // kein Licht beim Tippen
        Request(link, Packet(OpLightConfig, 1, 0, new byte[] { 240, 1, 18, 3, 0, 0, 0, 0, 15 }), 1000);
    }

    /// <summary>Zurück in den normalen Modus. Fehler sind hier egal (z. B. schon abgesteckt).</summary>
    private void Leave(IGk61Link link)
    {
        Live = false;
        for (int i = 0; i < 2; i++)
        {
            try { Request(link, Packet(OpMode, ModeNormal), 500); return; }
            catch (Exception ex) { DiagLog.Add("GK61 zurückschalten", ex); }
        }
    }

    private byte[] BuildFrame()
    {
        var data = new byte[LiveLeds * 4];
        for (int i = 0; i < _codes.Length; i++)
            foreach (byte code in _codes[i])
            {
                data[code * 4] = _colors[i * 3];
                data[code * 4 + 1] = _colors[i * 3 + 1];
                data[code * 4 + 2] = _colors[i * 3 + 2];
                data[code * 4 + 3] = 100;   // Helligkeit in Prozent
            }
        return data;
    }

    private void SendFrame(IGk61Link link, byte[] data)
    {
        foreach (var p in Split(OpLive, 1, data).Append(Packet(OpLive, 2)))
        {
            link.Write(p);
            if (_noReplies) continue;   // das Schreiben selbst wartet schon auf den USB-Takt
            if (WaitFor(link, OpLive, 100) != null) _missing = 0;
            else if (++_missing >= 3)
            {
                _noReplies = true;
                DiagLog.Add("GK61: Farb-Pakete werden nicht bestätigt, sende ohne zu warten");
            }
        }
    }

    private static byte[] Request(IGk61Link link, byte[] packet, int timeoutMs)
    {
        link.Write(packet);
        return WaitFor(link, packet[0], timeoutMs, packet[0] == OpInfo ? packet[1] : -1)
            ?? throw new Gk61Exception(Loc.F($"keine Antwort auf {packet[0]:X2} {packet[1]:X2}"));
    }

    /// <summary>Wartet auf die Antwort; andere Meldungen (z. B. Profil an der Tastatur gewechselt) werden übersprungen.</summary>
    private static byte[]? WaitFor(IGk61Link link, byte op, int timeoutMs, int sub = -1)
    {
        long end = Environment.TickCount64 + timeoutMs;
        for (int left = timeoutMs; left > 0; left = (int)(end - Environment.TickCount64))
        {
            var r = link.Read(left);
            if (r != null && r[0] == op && (sub < 0 || r[1] == sub) && Crc(r) == (r[6] | r[7] << 8)) return r;
        }
        return null;
    }

    private static byte[] Packet(byte op, byte sub, uint header = 0, ReadOnlySpan<byte> data = default)
    {
        var p = new byte[64];
        p[0] = op;
        p[1] = sub;
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(2), header);
        data.CopyTo(p.AsSpan(8));
        BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(6), (ushort)Crc(p));
        return p;
    }

    /// <summary>Lange Daten in Stücke zu 56 Byte teilen; jedes trägt seine Stelle und Länge.</summary>
    private static IEnumerable<byte[]> Split(byte op, byte sub, byte[] data)
    {
        for (int at = 0; at < data.Length; at += Chunk)
        {
            int n = Math.Min(Chunk, data.Length - at);
            yield return Packet(op, sub, (uint)(n << 24 | at), data.AsSpan(at, n));
        }
    }

    /// <summary>CRC-16/CCITT-FALSE über das ganze Paket, die Prüfsumme selbst (Byte 6 und 7) zählt als 0.</summary>
    private static int Crc(byte[] packet)
    {
        int crc = 0xFFFF;
        for (int i = 0; i < 64; i++)
        {
            crc ^= (i is 6 or 7 ? 0 : packet[i]) << 8;
            for (int bit = 0; bit < 8; bit++) crc = (crc & 0x8000) != 0 ? crc << 1 ^ 0x1021 : crc << 1;
            crc &= 0xFFFF;
        }
        return crc;
    }

    /// <summary>Normale Belegung für den Echtzeit-Modus: Tasten-Nummer in der Tastatur → USB-Tastencode.</summary>
    private static byte[] KeyTable()
    {
        var table = new byte[128 * 4];
        void Set(int index, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(table.AsSpan(index * 4), value);
        void Key(int index, int usage) => Set(index, 0x02000000u | (uint)usage << 8);
        Key(1, 0x65);                                                          // Menü
        for (int i = 0; i < 8; i++) Set(2 + i, 0x02000000u | 1u << i);         // Strg, Umschalt, Alt, Win (links, dann rechts)
        // links: 2 Strg, 3 Umschalt, 4 Alt, 5 Win – rechts: 6 Strg, 7 Umschalt, 8 Alt, 9 Win
        for (int i = 10; i <= 55; i++) Key(i, i - 6);                          // A–Z, 1–0, Enter … Backslash
        for (int i = 56; i <= 62; i++) Key(i, i - 5);                          // ; ' ` , . / Feststell
        Key(105, 0x64);                                                        // < > (europäische Bauform)
        for (int i = 109; i <= 111; i++) Key(i, 0x2C);                         // geteilte Leertaste
        return table;
    }

    // ======================================================================
    // Tastenlage
    // ======================================================================

    private sealed record KeyLayout(LedId[] Ids, double[] X, double[] Y, byte[][] Codes);

    private static readonly double[][] Widths =
    {
        new[] { 1.0, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 2 },
        new[] { 1.5, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1.5 },
        new[] { 1.75, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 2.25 },
        new[] { 2.25, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 2.75 },
        new[] { 1.25, 1.25, 1.25, 6.25, 1.25, 1.25, 1.25, 1.25 },
    };

    private static readonly string[] Names =
    {
        "Escape 1 2 3 4 5 6 7 8 9 0 MinusAndUnderscore EqualsAndPlus Backspace",
        "Tab Q W E R T Y U I O P BracketLeft BracketRight Backslash",
        "CapsLock A S D F G H J K L SemicolonAndColon ApostropheAndDoubleQuote Enter",
        "LeftShift Z X C V B N M CommaAndLessThan PeriodAndBiggerThan SlashAndQuestionMark RightShift",
        "LeftCtrl LeftGui LeftAlt Space RightAlt Application RightCtrl Function",
    };

    // LED-Nummern je Bauart, Reihe für Reihe. Mehrere Nummern mit „+“: Leertaste aus mehreren Teilen, Lichtleisten am Rand.
    private const string Wide =
        "0+15+17+110 2 3+111 4 5+112 6 7+113 8 9+114 10 11+115 12 13+116 14+16+18+117 | 22 24 25 26 27 28 29 30 31 32 33 34 35 36 | " +
        "44+37+39 46 47 48 49 50 51 52 53 54 55 56 58+38+40 | 66 68 69 70 71 72 73 74 75 76 77 80 | " +
        "88+59+61+118 89+119 90+120 92+94+95+97+121+122 98+123 99+124 100+101 102+60+62+125";
    private const string Older =
        "22 23 24 25 26 27 28 29 30 31 32 33 34 36 | 44 45 46 47 48 49 50 51 52 53 54 55 56 58 | " +
        "66 67 68 69 70 71 72 73 74 75 76 77 79 | 88 90 91 92 93 94 95 96 97 98 99 102 | 110 111 112 116 120 121 122 124";
    private const string Counted =
        "0 1 2 3 4 5 6 7 8 9 10 11 12 13 | 14 15 16 17 18 19 20 21 22 23 24 25 26 27 | 28 29 30 31 32 33 34 35 36 37 38 39 40 | " +
        "41 42 43 44 45 46 47 48 49 50 51 52 | ";
    private const string Counted61 = Counted + "53 54 55 56 57 58 59 60";
    private const string Counted63 = Counted + "53 54 55 56+57+58 59 60 61 62";
    private const string European =
        "0 1 2 3 4 5 6 7 8 9 10 11 12 13 | 14 15 16 17 18 19 20 21 22 23 24 25 26 40 | 28 29 30 31 32 33 34 35 36 37 38 39 27 | " +
        "41+42 43 44 45 46 47 48 49 50 51 52 53 | 54 55 56 57+58+59 60 61 62 63";

    private static readonly Dictionary<uint, string> Models = new (string Codes, uint[] Ids)[]
    {
        (Wide, new uint[] { 655491238, 655491246, 656801798, 656801835, 656801837, 656801878, 656801921, 656801922, 656801923,
            656801967, 656801968, 656801971, 656801972, 656801978, 656801979, 656802012, 656802022 }),
        (Older, new uint[] { 655491085, 655491117, 656801811 }),
        (Counted61, new uint[] { 656801820, 656801821, 656801822, 656801823 }),
        (Counted63, new uint[] { 656801872, 656801873, 656801884, 656801885, 656801895, 656801896, 900000001, 900000002 }),
        (European, new uint[] { 656801961, 656801962, 656801969, 656801970 }),
    }.SelectMany(g => g.Ids.Select(id => (id, g.Codes))).ToDictionary(x => x.id, x => x.Codes);

    private static KeyLayout? LayoutOf(uint model)
    {
        if (!Models.TryGetValue(model, out var text)) return null;
        var ids = new List<LedId>();
        var xs = new List<double>();
        var ys = new List<double>();
        var codes = new List<byte[]>();
        var rows = text.Split('|');
        for (int row = 0; row < rows.Length; row++)
        {
            var names = Names[row].Split(' ');
            var numbers = rows[row].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            double x = 0;
            for (int i = 0; i < names.Length; i++)
            {
                double w = Widths[row][i];
                ids.Add(Enum.Parse<LedId>("Keyboard_" + names[i]));
                xs.Add((x + w / 2) / 15);
                ys.Add((row + 0.5) / 5);
                codes.Add(numbers[i].Split('+').Select(byte.Parse).ToArray());
                x += w;
            }
        }
        return new KeyLayout(ids.ToArray(), xs.ToArray(), ys.ToArray(), codes.ToArray());
    }

    // ======================================================================
    // USB
    // ======================================================================

    private static IGk61Link? OpenUsb()
    {
        // Nur die Einstell-Schnittstelle hat 64-Byte-Pakete in beide Richtungen (HidSharp zählt die Report-Nummer mit)
        var device = DeviceList.Local.GetHidDevices(VendorId, ProductId).FirstOrDefault(d =>
        {
            try { return d.GetMaxInputReportLength() == 65 && d.GetMaxOutputReportLength() == 65; } catch { return false; }
        });
        if (device == null) return null;
        if (!device.TryOpen(out HidStream stream)) throw new InvalidOperationException(Loc.T("Tastatur lässt sich nicht öffnen"));
        return new UsbLink(stream);
    }

    private sealed class UsbLink : IGk61Link
    {
        private readonly HidStream _stream;
        public UsbLink(HidStream stream) { _stream = stream; _stream.WriteTimeout = 1000; }

        public void Write(byte[] packet)
        {
            var report = new byte[65];
            packet.CopyTo(report, 1);
            _stream.Write(report);
        }

        public byte[]? Read(int timeoutMs)
        {
            _stream.ReadTimeout = Math.Max(1, timeoutMs);
            var report = new byte[65];
            try { return _stream.Read(report, 0, 65) == 65 ? report[1..] : null; }
            catch (TimeoutException) { return null; }
        }

        public void Dispose() { try { _stream.Dispose(); } catch { } }
    }
}

/// <summary>Die Tastatur ist da, antwortet aber nicht wie erwartet.</summary>
public sealed class Gk61Exception : Exception
{
    public Gk61Exception(string message) : base(message) { }
}
