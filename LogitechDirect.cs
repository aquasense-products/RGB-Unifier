using System.Diagnostics;
using RGB.NET.Core;

namespace RgbZentrale;

/// <summary>
/// Entscheidet, welche Pakete ein neues Bild am besten auf die Tastatur bringen.
/// Die Tastatur nimmt höchstens rund 250 Pakete pro Sekunde an, ein volles Bild bräuchte über 20 davon.
/// Darum bekommen je Bild zuerst die Tasten neue Farben, bei denen man den Unterschied am meisten sieht.
/// </summary>
public sealed class KeyFrameEncoder
{
    public const byte SetFour = 1, SetSame = 6, Commit = 7;   // Funktionen: 4 Tasten einzeln / bis zu 13 Tasten in einer Farbe / Bild fertig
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

    /// <summary>Diese Tasten beim nächsten Bild neu schicken: Die Tastatur hat das Paket nicht bestätigt.</summary>
    public void Forget((byte Function, byte[] Data) packet)
    {
        var sent = packet.Function == SetSame ? packet.Data.Skip(3) : packet.Data.Where((_, i) => i % 4 == 0);
        foreach (byte zone in sent.Where(z => z != 0))
        {
            int i = Array.IndexOf(_zones, zone);
            if (i >= 0) _known[i] = false;
        }
    }

    /// <summary>
    /// Ein Bild Paket für Paket schicken und jedes Mal auf die Bestätigung warten. Dauert das länger als maxMs, kommt der Rest
    /// mit dem nächsten Bild. Ergebnis: Anzahl der Pakete, und ob das Bild auf der Tastatur sichtbar geworden ist.
    /// </summary>
    public (int Packets, bool Shown) SendFrame(IAckLink link, (byte R, byte G, byte B)[] target, int budget, bool refresh, double maxMs = 25)
    {
        var clock = Stopwatch.StartNew();
        int sent = 0;
        while (sent < budget && (sent == 0 || clock.Elapsed.TotalMilliseconds < maxMs))
        {
            var next = Encode(target, 1);
            if (next.Count == 0)
            {
                if (!refresh) break;
                next.Add(Refresh(target));
                refresh = false;
            }
            sent++;
            if (!link.Send(next[0].Function, next[0].Data)) Forget(next[0]);
        }
        if (sent == 0) return (0, true);
        for (int t = 0; t < 3; t++)
            if (link.Send(Commit, new byte[16])) return (sent + t + 1, true);   // Bild fertig: jetzt anzeigen (nichts speichern)
        return (sent + 3, false);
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
/// Logitech PRO X2 RAPID direkt per USB. Über G Hub kommen bei bewegten Effekten nur etwa 11 Bilder pro Sekunde an
/// (gemessen am 22.12.2026), mit weniger Paketen je Bild läuft es flüssig. Wichtig: immer auf die Bestätigung warten.
/// Mehrere Pakete auf einmal nimmt die Tastatur zwar an, bestätigt aber nicht einmal die Hälfte (gemessen am 24.12.2026).
/// Es wird nichts in der Tastatur gespeichert.
/// </summary>
public sealed class LogitechDirect : IDisposable, IAckLink
{
    private const int ProductId = 0xC364;
    private const int PacketsPerFrame = 7;
    private const int AckMs = 12;              // üblich sind rund 2 ms
    private static readonly TimeSpan RefreshEvery = TimeSpan.FromMilliseconds(100);

    private readonly KeyFrameEncoder _encoder;
    private readonly int[] _leds;              // Nummer der LED im Gerät je Taste
    private readonly object _lock = new();
    private readonly AutoResetEvent _hasFrame = new(false);
    private (byte R, byte G, byte B)[] _next;
    private HidppLink _link;
    private byte _feature;
    private readonly Thread _thread;
    private volatile bool _stop;
    private long _frames, _packets, _lost, _notShown;
    private readonly Stopwatch _since = Stopwatch.StartNew();

    /// <summary>Für den Fehlerbericht.</summary>
    public string Info => $"direkt per USB, {_frames / Math.Max(1, _since.Elapsed.TotalSeconds):0.0} Bilder/s, {_packets / Math.Max(1, _since.Elapsed.TotalSeconds):0} Pakete/s, ohne Bestätigung: {100.0 * _lost / Math.Max(1, _packets):0.0} %, nicht angezeigte Bilder: {_notShown}";
    public long Frames => _frames;

    private LogitechDirect(HidppLink link, byte feature, byte[] zones, int[] leds)
    {
        _link = link;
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
            return new LogitechDirect(link.Link, link.Feature, keys.Select(k => k.Zone).ToArray(), keys.Select(k => k.Led).ToArray());
        }
        catch (Exception ex) { DiagLog.Add("Logitech direkt", ex); return null; }
    }

    private static (HidppLink Link, byte Feature)? Connect()
    {
        var link = HidppLink.TryOpen(ProductId, 0xFF);
        if (link == null) return null;
        byte feature = link.FindFeature(0x8081);   // Einzeltasten-Beleuchtung
        if (feature != 0) return (link, feature);
        link.Dispose();
        return null;
    }

    bool IAckLink.Send(byte function, byte[] data)
    {
        // Diese Stelle wiederholt die Tastatur in der Antwort: bei 4 Tasten die erste Taste, bei gleicher Farbe die erste nach der Farbe
        int echoAt = function switch { KeyFrameEncoder.SetFour => 0, KeyFrameEncoder.SetSame => 3, _ => -1 };
        if (_link.Ask(_feature, function, data, AckMs, echoAt) != null) return true;
        _lost++;
        return false;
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
                bool refresh = lastRefresh.Elapsed >= RefreshEvery;
                if (refresh) lastRefresh.Restart();
                var (packets, shown) = _encoder.SendFrame(this, frame, PacketsPerFrame, refresh);
                _packets += packets;
                if (packets == 0) continue;
                if (shown) _frames++; else _notShown++;
            }
            catch (Exception ex)
            {
                if (_stop) return;
                DiagLog.Add("Logitech direkt", ex);
                Reopen();
            }
        }
    }

    /// <summary>Tastatur abgesteckt oder PC im Energiesparen: alle zwei Sekunden neu versuchen.</summary>
    private void Reopen()
    {
        _link.Dispose();
        while (!_stop)
        {
            try
            {
                if (Connect() is { } link)
                {
                    (_link, _feature) = link;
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
        _link.Dispose();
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
