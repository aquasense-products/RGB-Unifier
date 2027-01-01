using System.Diagnostics;
using HidSharp;

namespace RgbZentrale;

// NZXT-Lüfter und -Leisten direkt per USB, auch während NZXT CAM läuft. CAM sperrt die Geräte für andere Programme,
// wenn es sie zuerst öffnet. Ist RGB Unifier zuerst da, teilt CAM sie sich. Pumpe, Drehzahl und Display bleiben bei CAM.

/// <summary>Verbindung zu einem NZXT-Gerät (Tests nehmen eine erfundene).</summary>
public interface INzxtPort : IDisposable
{
    void Write(byte[] packet);
    byte[]? Read(int timeoutMs);
}

public static class NzxtProtocol
{
    public const int PacketLength = 64, LedsPerPacket = 20, MaxLeds = 40;

    /// <summary>Nur Licht: abfragen, was angeschlossen ist (20 03), und Farben (22 10, 22 11, 22 A0). Alles andere gehört CAM.</summary>
    public static bool MaySend(byte[] p) => p.Length == PacketLength && (p[0], p[1]) is (0x20, 0x03) or (0x22, 0x10) or (0x22, 0x11) or (0x22, 0xA0);

    public static byte[] AskLights() => Packet(0x20, 0x03);

    private static byte[] Packet(params byte[] start)
    {
        var p = new byte[PacketLength];
        start.CopyTo(p, 0);
        return p;
    }

    /// <summary>Was an welchem Lichtanschluss steckt (Kennzahlen, ohne leere Plätze); null = andere Antwort.</summary>
    public static List<byte[]>? ReadLights(byte[] r)
    {
        if (r.Length < 15 || r[0] != 0x21 || r[1] != 0x03) return null;
        var result = new List<byte[]>();
        for (int c = 0; c < r[14] && 15 + c * 6 + 6 <= r.Length; c++) result.Add(r[(15 + c * 6)..(21 + c * 6)].Where(x => x != 0).ToArray());
        return result;
    }

    public static (int Leds, bool Fan) Accessory(byte id) => id switch
    {
        0x01 or 0x04 => (10, false), 0x05 => (8, false), 0x06 => (6, false),        // HUE-Leisten
        0x08 => (14, false), 0x09 => (15, false), 0x0A => (10, false),              // Kabelkamm, Unterbodenlicht
        0x02 or 0x0B or 0x0C => (8, true),                                          // Aer RGB, Aer RGB 2 (120/140 mm)
        0x13 or 0x14 => (18, true), 0x15 or 0x16 => (20, true),                     // F120/F140 RGB, RGB Duo
        0x17 or 0x18 or 0x19 => (8, true),                                          // F120/F140 RGB Core
        0x1C => (16, true), 0x1D => (24, true),                                     // F280/F360 RGB Core am Stück
        0x10 => (8, false), 0x11 => (1, false),                                     // Kraken X3: Ring, Logo
        _ => (0, false),
    };

    /// <summary>Ein Bild für einen Anschluss. Farben in der Reihenfolge Grün, Rot, Blau; erst das letzte Paket zeigt sie an.</summary>
    public static IEnumerable<byte[]> Frame(int channel, (byte R, byte G, byte B)[] colors)
    {
        byte mask = (byte)(1 << channel);
        int count = Math.Min(colors.Length, MaxLeds);
        for (int part = 0; part * LedsPerPacket < count; part++)
        {
            var p = Packet(0x22, (byte)(0x10 | part), mask);
            for (int i = 0; i < LedsPerPacket && part * LedsPerPacket + i < count; i++)
            {
                var c = colors[part * LedsPerPacket + i];
                (p[4 + i * 3], p[5 + i * 3], p[6 + i * 3]) = (c.G, c.R, c.B);
            }
            yield return p;
        }
        yield return Packet(0x22, 0xA0, mask, 0, 1, 0, 0, 0x28, 0, 0, 0x80, 0, 0x32, 0, 0, 1);
    }

    /// <summary>Lüfter nebeneinander als Ringe, Leisten der Länge nach.</summary>
    public static (double[] X, double[] Y) Positions(byte[] accessories)
    {
        List<double> xs = new(), ys = new();
        var parts = accessories.Select(Accessory).Where(a => a.Leds > 0).ToList();
        for (int n = 0; n < parts.Count; n++)
            for (int i = 0; i < parts[n].Leds && xs.Count < MaxLeds; i++)
            {
                double angle = 2 * Math.PI * i / parts[n].Leds;
                xs.Add((n + (parts[n].Fan ? 0.5 + 0.44 * Math.Sin(angle) : (i + 0.5) / parts[n].Leds)) / parts.Count);
                ys.Add(parts[n].Fan ? 0.5 - 0.44 * Math.Cos(angle) : 0.5);
            }
        return (xs.ToArray(), ys.ToArray());
    }
}

/// <summary>Ein Lichtanschluss mit allem, was daran hängt.</summary>
public sealed class NzxtLights : DeviceEntry
{
    private readonly object _lock = new();
    private readonly (byte R, byte G, byte B)[] _colors;
    public readonly int Channel;
    public byte[] Accessories { get; }
    private readonly NzxtHub _hub;

    [System.Diagnostics.CodeAnalysis.SetsRequiredMembers]
    public NzxtLights(NzxtHub hub, int channel, int channels, byte[] accessories)
    {
        bool fans = accessories.Any(a => NzxtProtocol.Accessory(a).Fan);
        string kind = fans ? Loc.T("Lüfter") : Loc.T("Licht");
        (_hub, Channel, Accessories) = (hub, channel, accessories);
        Id = $"NZXT direkt|{hub.Key}|{channel + 1}";
        Name = "NZXT " + kind + (hub.IsKraken ? " (Kraken)" : channels > 1 ? Loc.F($" (Anschluss {channel + 1})") : "");
        Manufacturer = "NZXT";
        TypeName = (fans ? "Fan" : "LedStripe") + " (direkt per USB)";
        PositionSource = "Reihenfolge der LEDs";
        (LedX, LedY) = NzxtProtocol.Positions(accessories);
        _colors = new (byte, byte, byte)[LedX.Length];
    }

    public override string? DirectInfo => $"{_hub.Info}, angeschlossen: {string.Join(" ", Accessories.Select(a => a.ToString("X2")))}";
    public override void SetColor(int led, byte r, byte g, byte b) { lock (_lock) _colors[led] = (r, g, b); }
    public override void Flush() => _hub.NewFrame();
    public (byte R, byte G, byte B)[] Colors() { lock (_lock) return _colors.ToArray(); }
}

/// <summary>Ein NZXT-Gerät am USB. Sendet in einem eigenen Faden, höchstens rund 30 Bilder pro Sekunde.</summary>
public sealed class NzxtHub : IDisposable
{
    public const double RepeatEvery = 0.5;   // CAM schickt zwischendurch eigene Farben: Bild regelmäßig wiederholen
    private const int FrameMs = 33;
    public const int AnswerMs = 8000;        // ein Controller mit vier Lüftern braucht 3,5 s, eine Kraken 1,5 s

    public readonly string Key;
    public readonly bool IsKraken;
    public List<NzxtLights> Lights { get; }
    public bool Connected { get; private set; } = true;
    public string Info => $"{_frames / Math.Max(1, _since.Elapsed.TotalSeconds):0.0} Bilder/s, neu verbunden: {_reopened}×";

    private INzxtPort _port;
    private readonly Func<INzxtPort?> _open;
    private readonly AutoResetEvent _frame = new(false);
    private readonly Stopwatch _since = Stopwatch.StartNew();
    private readonly Dictionary<NzxtLights, ((byte, byte, byte)[] Colors, double At)> _shown = new();
    private readonly Thread? _thread;
    private volatile bool _stop;
    private long _frames;
    private int _reopened;

    private NzxtHub(string key, bool kraken, INzxtPort port, Func<INzxtPort?> open, List<byte[]> lights, bool run)
    {
        (Key, IsKraken, _port, _open) = (key, kraken, port, open);
        Lights = lights.Select((a, c) => new NzxtLights(this, c, lights.Count(l => l.Length > 0), a)).Where(l => l.LedCount > 0).ToList();
        foreach (byte id in lights.SelectMany(l => l).Where(a => NzxtProtocol.Accessory(a).Leds == 0).Distinct())
            DiagLog.Add($"NZXT: unbekanntes Zubehör {id:X2} an {key}");
        if (!run || Lights.Count == 0) return;
        _thread = new Thread(Loop) { IsBackground = true, Name = "NZXT" };
        _thread.Start();
    }

    /// <summary>
    /// Fragt ab, was angeschlossen ist. null = keine passende Antwort (später neu versuchen).
    /// Nur einmal fragen: Jede Frage lässt das Gerät von vorn suchen. Wer jede Sekunde fragt, bekommt nie eine Antwort,
    /// die Lüfter flackern weiß und auch NZXT CAM wartet vergeblich (am 1.1.2027 an Controller und Kraken Z gemessen).
    /// </summary>
    public static NzxtHub? Create(string key, bool kraken, INzxtPort port, Func<INzxtPort?> open, Func<bool>? cancelled = null, bool run = true, int answerMs = AnswerMs)
    {
        port.Write(NzxtProtocol.AskLights());
        var wait = Stopwatch.StartNew();
        while (wait.ElapsedMilliseconds < answerMs && cancelled?.Invoke() != true)   // dazwischen kommen laufend Meldungen zu Drehzahl und Temperatur
            if (port.Read(200) is { } reply && NzxtProtocol.ReadLights(reply) is { } lights)
            {
                DiagLog.Add($"NZXT {key}: Antwort nach {wait.ElapsedMilliseconds} ms");
                return new NzxtHub(key, kraken, port, open, lights, run);
            }
        if (cancelled?.Invoke() != true) DiagLog.Add($"NZXT {key}: keine Antwort in {answerMs} ms");
        return null;
    }

    public void NewFrame() => _frame.Set();

    /// <summary>Schickt, was sich geändert hat oder aufgefrischt werden muss.</summary>
    public void Send(double now)
    {
        bool any = false;
        foreach (var l in Lights)
        {
            var colors = l.Colors();
            if (_shown.TryGetValue(l, out var last) && now - last.At < RepeatEvery && colors.AsSpan().SequenceEqual(last.Colors)) continue;
            foreach (var packet in NzxtProtocol.Frame(l.Channel, colors)) Write(packet);
            _shown[l] = (colors, now);
            any = true;
        }
        if (any) _frames++;
    }

    private void Write(byte[] packet)
    {
        if (!NzxtProtocol.MaySend(packet)) throw new InvalidOperationException("NZXT: Befehl ist gesperrt");
        _port.Write(packet);
    }

    private void Loop()
    {
        while (!_stop)
        {
            if (!_frame.WaitOne(500) || _stop) continue;
            var took = Stopwatch.StartNew();
            try { Send(_since.Elapsed.TotalSeconds); }
            catch (Exception ex)
            {
                if (_stop) return;
                DiagLog.Add("NZXT", ex);
                Reopen();
            }
            int rest = FrameMs - 3 - (int)took.ElapsedMilliseconds;
            if (rest > 0) Thread.Sleep(rest);
        }
    }

    /// <summary>Abgesteckt oder PC im Energiesparen: jede halbe Sekunde neu versuchen, damit CAM nicht zuerst da ist.</summary>
    private void Reopen()
    {
        Connected = false;
        try { _port.Dispose(); } catch { }
        while (!_stop)
        {
            try { if (_open() is { } port) { _port = port; _shown.Clear(); _reopened++; Connected = true; return; } }
            catch (Exception ex) { DiagLog.Add("NZXT", ex); }
            Thread.Sleep(500);
        }
    }

    public void Dispose()
    {
        _stop = true;
        _frame.Set();
        _thread?.Join(1500);
        try { _port.Dispose(); } catch { }
    }
}

/// <summary>NZXT-Geräte am USB suchen und öffnen.</summary>
public static class NzxtUsb
{
    public const int VendorId = 0x1E71, KrakenZ = 0x3008;

    // Geräte, die alle dieselben Lichtbefehle verstehen. Am echten Gerät bestätigt: 2010 und 3008.
    private static readonly int[] ProductIds =
    {
        0x2001, 0x2002, 0x2012, 0x2021,                                                  // HUE 2, RGB Controller
        0x2005, 0x200B, 0x201B, 0x2006, 0x200D, 0x200F,                                  // NZXT-Mainboards, Smart Device V2
        0x2009, 0x200E, 0x2010, 0x2011, 0x2019, 0x201F, 0x2020, 0x2022,                  // RGB & Fan Controller
        0x2007, 0x2014, KrakenZ,
    };

    private sealed class Port(HidStream stream) : INzxtPort
    {
        public void Write(byte[] packet) => stream.Write(packet);
        public byte[]? Read(int timeoutMs)
        {
            stream.ReadTimeout = timeoutMs;
            try { return stream.Read(); } catch (TimeoutException) { return null; }
        }
        public void Dispose() => stream.Dispose();
    }

    private static readonly object Lock = new();
    private static readonly Dictionary<string, INzxtPort> Reserved = new();

    /// <summary>Angesteckte Geräte: Pfad, Kennung für die App, Kraken ja/nein.</summary>
    public static List<(string Path, string Key, bool Kraken)> Plugged()
    {
        var seen = new Dictionary<int, int>();
        var result = new List<(string, string, bool)>();
        try
        {
            foreach (var d in DeviceList.Local.GetHidDevices(VendorId).Where(d => ProductIds.Contains(d.ProductID)).OrderBy(d => d.DevicePath, StringComparer.Ordinal))
            {
                if (d.GetMaxOutputReportLength() != NzxtProtocol.PacketLength) continue;
                int n = seen[d.ProductID] = seen.GetValueOrDefault(d.ProductID) + 1;
                result.Add((d.DevicePath, $"{d.ProductID:X4}{(n > 1 ? "#" + n : "")}", d.ProductID is KrakenZ or 0x2007 or 0x2014));
            }
        }
        catch (Exception ex) { DiagLog.Add("NZXT suchen", ex); }
        return result;
    }

    /// <summary>Ganz am Anfang aufrufen: Wer zuerst öffnet, bestimmt, ob sich CAM das Gerät mit uns teilt.</summary>
    public static void Reserve()
    {
        foreach (var (path, _, _) in Plugged())
            if (Open(path) is { } port) lock (Lock) Reserved[path] = port;
    }

    /// <summary>null = nicht da oder von CAM gesperrt.</summary>
    public static INzxtPort? Open(string path)
    {
        lock (Lock) if (Reserved.Remove(path, out var kept)) return kept;
        var device = DeviceList.Local.GetHidDevices(VendorId).FirstOrDefault(d => d.DevicePath == path);
        if (device == null || !device.TryOpen(out HidStream stream)) return null;
        stream.WriteTimeout = 1000;
        return new Port(stream);
    }

    /// <summary>Gerät offen halten, bis es später noch einmal gefragt wird.</summary>
    public static void Keep(string path, INzxtPort port)
    {
        lock (Lock) { if (Reserved.Remove(path, out var old)) old.Dispose(); Reserved[path] = port; }
    }

    public static void Release()
    {
        lock (Lock) { foreach (var p in Reserved.Values) p.Dispose(); Reserved.Clear(); }
    }

    public static bool CamRuns()
    {
        var found = Process.GetProcessesByName("NZXT CAM");
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
    }
}
