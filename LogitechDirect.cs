using System.Diagnostics;
using HidSharp;
using RGB.NET.Core;

namespace RgbZentrale;

/// <summary>
/// Entscheidet, welche Pakete ein neues Bild am besten auf die Tastatur bringen.
/// Die Tastatur nimmt höchstens rund 250 Pakete pro Sekunde an, ein volles Bild bräuchte über 20 davon.
/// Darum bekommen je Bild zuerst die Tasten neue Farben, bei denen man den Unterschied am meisten sieht.
/// </summary>
public sealed class KeyFrameEncoder
{
    public const byte SetFour = 1, SetSame = 6;   // Funktionen: 4 Tasten einzeln / bis zu 13 Tasten in einer Farbe
    public const int PerSame = 13;
    private const double Visible = 0.01;          // kleinere Unterschiede sieht niemand (Einheit: siehe Tone)

    private readonly byte[] _zones;
    private readonly (byte R, byte G, byte B)[] _shown;
    private readonly bool[] _known;               // false = Farbe auf der Tastatur unbekannt
    private int _refresh;

    public KeyFrameEncoder(byte[] zones)
    {
        _zones = zones;
        _shown = new (byte, byte, byte)[zones.Length];
        _known = new bool[zones.Length];
    }

    /// <summary>Was laut unserer Rechnung gerade auf der Tastatur leuchtet.</summary>
    public IReadOnlyList<(byte R, byte G, byte B)> Shown => _shown;

    /// <summary>Alles neu schicken, z. B. nach dem Wiederanstecken.</summary>
    public void Forget() => Array.Clear(_known);

    // Das Auge sieht Unterschiede im Dunkeln stärker: Wurzel statt der reinen Zahl. Der Versatz verhindert, dass
    // winzige Unterschiede nahe Schwarz mehr zählen als große bei hellen Farben (Wert durch Vergleich aller Effekte gefunden).
    private const double Offset = 64;
    private static readonly double[] Tone = Enumerable.Range(0, 256).Select(i => Math.Sqrt(i + Offset)).ToArray();

    private static double Diff((byte R, byte G, byte B) a, (byte R, byte G, byte B) b)
    {
        double r = Tone[a.R] - Tone[b.R], g = Tone[a.G] - Tone[b.G], bl = Tone[a.B] - Tone[b.B];
        return r * r + g * g + bl * bl;
    }

    /// <summary>Höchstens <paramref name="budget"/> Pakete (je Funktion + 16 Byte Inhalt). Leer = nichts zu tun.</summary>
    public List<(byte Function, byte[] Data)> Encode((byte R, byte G, byte B)[] target, int budget)
    {
        var packets = new List<(byte, byte[])>();
        int n = _zones.Length;
        var error = new double[n];
        for (int i = 0; i < n; i++) error[i] = _known[i] ? Diff(_shown[i], target[i]) : 1000;

        while (packets.Count < budget)
        {
            var worst = Enumerable.Range(0, n).Where(i => error[i] > Visible).OrderByDescending(i => error[i]).ToArray();
            if (worst.Length == 0) break;

            double bestGain = worst.Take(4).Sum(i => error[i]);
            int[]? same = null;
            (byte R, byte G, byte B) color = default;
            foreach (int seed in worst.Take(12))
            {
                var c = target[seed];
                for (int round = 0; round < 2; round++)
                {
                    var group = worst.Select(i => (I: i, Gain: error[i] - Diff(c, target[i]))).Where(x => x.Gain > 0)
                                     .OrderByDescending(x => x.Gain).Take(PerSame).ToArray();
                    if (group.Length == 0) break;
                    double gain = group.Sum(x => x.Gain);
                    if (gain > bestGain) { bestGain = gain; same = group.Select(x => x.I).ToArray(); color = c; }
                    // zweiter Versuch mit der mittleren Farbe der Gruppe
                    c = (Mean(group.Average(x => Tone[target[x.I].R])), Mean(group.Average(x => Tone[target[x.I].G])), Mean(group.Average(x => Tone[target[x.I].B])));
                }
            }

            var data = new byte[16];
            if (same != null)
            {
                data[0] = color.R; data[1] = color.G; data[2] = color.B;
                for (int k = 0; k < same.Length; k++)
                {
                    int i = same[k];
                    data[3 + k] = _zones[i];
                    Set(i, color);
                }
                packets.Add((SetSame, data));
            }
            else
            {
                PutFour(data, worst.Take(4));
                packets.Add((SetFour, data));
            }
        }
        return packets;

        static byte Mean(double tone) => (byte)Math.Clamp(Math.Round(tone * tone - Offset), 0, 255);

        void Set(int i, (byte R, byte G, byte B) c)
        {
            _shown[i] = c;
            _known[i] = true;
            error[i] = Diff(c, target[i]);
        }

        void PutFour(byte[] data, IEnumerable<int> keys)
        {
            int at = 0;
            foreach (int i in keys)
            {
                data[at++] = _zones[i]; data[at++] = target[i].R; data[at++] = target[i].G; data[at++] = target[i].B;
                Set(i, target[i]);
            }
        }
    }

    /// <summary>Vier Tasten der Reihe nach auffrischen – falls G Hub zwischendurch etwas anderes angezeigt hat.</summary>
    public (byte Function, byte[] Data) Refresh((byte R, byte G, byte B)[] target)
    {
        var data = new byte[16];
        for (int k = 0; k < Math.Min(4, _zones.Length); k++)
        {
            int i = _refresh++ % _zones.Length;
            data[k * 4] = _zones[i]; data[k * 4 + 1] = target[i].R; data[k * 4 + 2] = target[i].G; data[k * 4 + 3] = target[i].B;
            _shown[i] = target[i];
            _known[i] = true;
        }
        return (SetFour, data);
    }
}

/// <summary>
/// Logitech PRO X2 RAPID direkt per USB. G Hub schickt Pakete nur nacheinander und wartet jedes Mal auf die Antwort;
/// bei bewegten Effekten kommen so nur etwa 11 Bilder pro Sekunde an (gemessen am 22.12.2026). Über mehrere Kanäle
/// gleichzeitig und mit weniger Paketen je Bild läuft es flüssig. Es wird nichts in der Tastatur gespeichert.
/// </summary>
public sealed class LogitechDirect : IDisposable
{
    private const int VendorId = 0x046D, ProductId = 0xC364;
    private const byte SoftwareId = 0x0B;      // Kennung unserer Pakete; G Hub benutzt eine andere
    private const int Channels = 8, PacketsPerFrame = 7;
    private static readonly TimeSpan RefreshEvery = TimeSpan.FromMilliseconds(100);

    private readonly KeyFrameEncoder _encoder;
    private readonly int[] _leds;              // Nummer der LED im Gerät je Taste
    private readonly object _lock = new();
    private readonly AutoResetEvent _hasFrame = new(false);
    private (byte R, byte G, byte B)[] _next;
    private List<HidStream> _streams;
    private byte _feature;
    private readonly Thread _thread;
    private volatile bool _stop;
    private long _frames, _packets;
    private readonly Stopwatch _since = Stopwatch.StartNew();

    /// <summary>Für den Fehlerbericht.</summary>
    public string Info => $"direkt per USB, {_frames / Math.Max(1, _since.Elapsed.TotalSeconds):0.0} Bilder/s, {_packets / Math.Max(1, _since.Elapsed.TotalSeconds):0} Pakete/s";
    public long Frames => _frames;

    private LogitechDirect(List<HidStream> streams, byte feature, byte[] zones, int[] leds)
    {
        _streams = streams;
        _feature = feature;
        _leds = leds;
        _encoder = new KeyFrameEncoder(zones);
        _next = new (byte, byte, byte)[zones.Length];
        _thread = new Thread(Loop) { IsBackground = true, Name = "Logitech direkt", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    /// <summary>Kanal zur Tastatur öffnen; null = geht nicht, dann läuft das Licht weiter über G Hub.</summary>
    public static LogitechDirect? TryOpen(IReadOnlyList<LedId> ids)
    {
        try
        {
            var keys = Enumerable.Range(0, ids.Count).Select(i => (Led: i, Zone: Zone(ids[i]))).Where(k => k.Zone != 0).ToArray();
            if (keys.Length == 0 || Connect() is not { } link) return null;
            return new LogitechDirect(link.Streams, link.Feature, keys.Select(k => k.Zone).ToArray(), keys.Select(k => k.Led).ToArray());
        }
        catch (Exception ex) { DiagLog.Add("Logitech direkt", ex); return null; }
    }

    private static (List<HidStream> Streams, byte Feature)? Connect()
    {
        var device = DeviceList.Local.GetHidDevices(VendorId, ProductId).FirstOrDefault(d => d.GetMaxOutputReportLength() == 20);
        if (device == null) return null;
        var streams = new List<HidStream>();
        for (int i = 0; i < Channels; i++)
        {
            if (!device.TryOpen(out HidStream s)) break;
            s.ReadTimeout = 300;
            s.WriteTimeout = 500;
            streams.Add(s);
        }
        byte feature = streams.Count > 0 ? FindFeature(streams[0]) : (byte)0;
        if (feature != 0) return (streams, feature);
        foreach (var s in streams) s.Dispose();
        return null;
    }

    /// <summary>Unter welcher Nummer die Tastatur ihre Einzeltasten-Beleuchtung (0x8081) führt.</summary>
    private static byte FindFeature(HidStream s)
    {
        s.Write(Packet(0, 0, new byte[] { 0x80, 0x81 }));
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < 800)
        {
            byte[] r;
            try { r = s.Read(); } catch (TimeoutException) { continue; }
            if (r.Length >= 5 && r[2] == 0 && r[3] == SoftwareId) return r[4];
        }
        return 0;
    }

    private static byte[] Packet(byte feature, byte function, byte[] data)
    {
        var p = new byte[20];
        p[0] = 0x11; p[1] = 0xFF; p[2] = feature; p[3] = (byte)(function << 4 | SoftwareId);
        data.CopyTo(p, 4);
        return p;
    }

    /// <summary>Neues Bild übergeben. Kommt schneller eins nach, als die Tastatur mitkommt, zählt nur das neueste.</summary>
    public void Show((byte R, byte G, byte B)[] colors)
    {
        lock (_lock) for (int i = 0; i < _leds.Length; i++) _next[i] = colors[_leds[i]];
        _hasFrame.Set();
    }

    private void Loop()
    {
        var frame = new (byte, byte, byte)[_leds.Length];
        var lastRefresh = Stopwatch.StartNew();
        while (!_stop)
        {
            if (!_hasFrame.WaitOne(500) || _stop) continue;
            lock (_lock) _next.CopyTo(frame, 0);
            try
            {
                var packets = _encoder.Encode(frame, PacketsPerFrame);
                if (packets.Count < PacketsPerFrame && lastRefresh.Elapsed >= RefreshEvery)
                {
                    packets.Add(_encoder.Refresh(frame));
                    lastRefresh.Restart();
                }
                if (packets.Count == 0) continue;
                Send(packets);
                _streams[0].Write(Packet(_feature, 7, Array.Empty<byte>()));   // Bild fertig: jetzt anzeigen (nichts speichern)
                _frames++;
                _packets += packets.Count + 1;
            }
            catch (Exception ex)
            {
                if (_stop) return;
                DiagLog.Add("Logitech direkt", ex);
                Reopen();
            }
        }
    }

    private void Send(List<(byte Function, byte[] Data)> packets)
    {
        int next = -1;
        var jobs = _streams.Take(packets.Count).Select(s => Task.Factory.StartNew(() =>
        {
            int i;
            while ((i = Interlocked.Increment(ref next)) < packets.Count) s.Write(Packet(_feature, packets[i].Function, packets[i].Data));
        }, CancellationToken.None, TaskCreationOptions.None, TaskScheduler.Default)).ToArray();
        Task.WaitAll(jobs);
    }

    /// <summary>Tastatur abgesteckt oder PC im Energiesparen: alle zwei Sekunden neu versuchen.</summary>
    private void Reopen()
    {
        foreach (var s in _streams) try { s.Dispose(); } catch { }
        while (!_stop)
        {
            try
            {
                if (Connect() is { } link)
                {
                    (_streams, _feature) = link;
                    _encoder.Forget();
                    return;
                }
            }
            catch (Exception ex) { DiagLog.Add("Logitech direkt", ex); }
            for (int i = 0; i < 20 && !_stop; i++) Thread.Sleep(100);
        }
    }

    public void Dispose()
    {
        _stop = true;
        _hasFrame.Set();
        _thread.Join(1500);
        foreach (var s in _streams) try { s.Dispose(); } catch { }
    }

    /// <summary>Tastennummer der Tastatur (USB-Tastencode minus 3, Umschalttasten ab 104). 0 = gibt es nicht. Geprüft an dem, was G Hub sendet.</summary>
    public static byte Zone(LedId id) => Zones.GetValueOrDefault(id);

    private static readonly Dictionary<LedId, byte> Zones = BuildZones();

    private static Dictionary<LedId, byte> BuildZones()
    {
        var m = new Dictionary<LedId, byte>();
        void Row(byte first, string names)
        {
            foreach (var name in names.Split(' ')) m[Enum.Parse<LedId>("Keyboard_" + name)] = first++;
        }
        Row(1, "A B C D E F G H I J K L M N O P Q R S T U V W X Y Z 1 2 3 4 5 6 7 8 9 0");
        Row(37, "Enter Escape Backspace Tab Space MinusAndUnderscore EqualsAndPlus BracketLeft BracketRight Backslash NonUsTilde");
        Row(48, "SemicolonAndColon ApostropheAndDoubleQuote GraveAccentAndTilde CommaAndLessThan PeriodAndBiggerThan SlashAndQuestionMark CapsLock");
        Row(55, "F1 F2 F3 F4 F5 F6 F7 F8 F9 F10 F11 F12 PrintScreen ScrollLock PauseBreak Insert Home PageUp Delete End PageDown");
        Row(76, "ArrowRight ArrowLeft ArrowDown ArrowUp");
        Row(97, "NonUsBackslash Application");
        Row(104, "LeftCtrl LeftShift LeftAlt LeftGui RightCtrl RightShift RightAlt RightGui");
        return m;
    }
}
