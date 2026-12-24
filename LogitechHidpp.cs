using System.Diagnostics;
using System.IO;
using System.Text;
using HidSharp;

namespace RgbZentrale;

/// <summary>Kanal, der ein Paket schickt und meldet, ob das Gerät es bestätigt hat (im Test nachgebaut).</summary>
public interface IAckLink
{
    bool Send(byte function, byte[] data);
}

/// <summary>
/// Verbindung zu einem Logitech-Gerät (HID++). Es ist immer nur ein Paket unterwegs: Logitech-Geräte nehmen Pakete
/// zwar schneller an, verschlucken dann aber mehr als die Hälfte (gemessen am 24.12.2026 an der PRO X2 RAPID).
/// </summary>
public sealed class HidppLink : IDisposable
{
    private const byte SoftwareId = 0x0B;      // Kennung unserer Pakete; G Hub benutzt eine andere
    private readonly HidStream _stream;
    private readonly byte _device;
    public int ProductId { get; }
    /// <summary>Pakete ohne Bestätigung, für den Fehlerbericht.</summary>
    public long Lost { get; private set; }

    private HidppLink(HidStream stream, int productId, byte device) { _stream = stream; ProductId = productId; _device = device; }

    /// <param name="device">0xFF = am Kabel, 1 = erstes Gerät am Funkempfänger.</param>
    public static HidppLink? TryOpen(int productId, byte device)
    {
        foreach (var d in DeviceList.Local.GetHidDevices(0x046D, productId))
        {
            try
            {
                if (d.GetMaxOutputReportLength() != 20 || !d.TryOpen(out HidStream s)) continue;
                s.WriteTimeout = 500;
                return new HidppLink(s, productId, device);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) { }
        }
        return null;
    }

    /// <summary>
    /// Schickt eine Anfrage und wartet auf die passende Antwort; null = keine Antwort oder abgelehnt.
    /// echoAt = Stelle im Inhalt, die das Gerät unverändert zurückgibt: So zählt keine verspätete Antwort auf ein altes Paket.
    /// </summary>
    public byte[]? Ask(byte feature, byte function, byte[] data, int timeoutMs = 250, int echoAt = -1)
    {
        var p = new byte[20];
        p[0] = 0x11; p[1] = _device; p[2] = feature; p[3] = (byte)(function << 4 | SoftwareId);
        data.CopyTo(p, 4);
        _stream.Write(p);
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < timeoutMs)
        {
            _stream.ReadTimeout = Math.Max(1, timeoutMs - (int)clock.ElapsedMilliseconds);
            byte[] r;
            try { r = _stream.Read(); } catch (TimeoutException) { break; }
            if (r.Length < 6 || r[1] != _device) continue;
            if (r[2] == feature && r[3] == p[3] && (echoAt < 0 || r[4 + echoAt] == data[echoAt])) return r[4..];
            // Fehlermeldung: FF, Feature, Funktion, Grund (0x8F = der Empfänger erreicht das Gerät nicht)
            if (r[2] is 0xFF or 0x8F && r[3] == feature && r[4] == p[3]) return null;
        }
        Lost++;
        return null;
    }

    /// <summary>Unter welcher Nummer das Gerät eine Funktion führt; 0 = hat es nicht oder antwortet nicht.</summary>
    public byte FindFeature(int id) => Ask(0, 0, new[] { (byte)(id >> 8), (byte)id })?[0] ?? 0;

    public string? ReadName()
    {
        byte f = FindFeature(0x0005);
        if (f == 0 || Ask(f, 0, Array.Empty<byte>()) is not { } first) return null;
        var name = new StringBuilder();
        while (name.Length < first[0])
        {
            if (Ask(f, 1, new[] { (byte)name.Length }) is not { } part) return null;
            name.Append(Encoding.ASCII.GetString(part, 0, Math.Min(part.Length, first[0] - name.Length)));
        }
        return name.ToString();
    }

    public void Dispose() { try { _stream.Dispose(); } catch { } }
}

/// <summary>
/// Logitech G502 X PLUS mit ihren 8 LEDs, direkt per Funkempfänger oder Kabel. RGB.NET kennt die Maus nicht.
/// Läuft in einem eigenen Thread, weil eine Antwort per Funk rund 9 ms braucht. Es wird nichts dauerhaft gespeichert,
/// und an Empfindlichkeit und Tasten ändert die App nichts.
/// </summary>
public sealed class LogitechG502 : DeviceEntry, IDisposable
{
    public const int Receiver = 0xC547, Cable = 0xC095;
    private const string Model = "G502 X PLUS";
    // Höchstens rund 15 Bilder/s: Licht und Mausbewegung teilen sich den Funk, und der Akku soll halten
    private static readonly TimeSpan FrameEvery = TimeSpan.FromMilliseconds(66), CheckEvery = TimeSpan.FromSeconds(3);

    // Leuchtband hinten auf dem Handrücken; Reihenfolge der 8 LEDs geschätzt
    private static readonly double[] LayoutX = { 0.15, 0.22, 0.31, 0.41, 0.52, 0.63, 0.74, 0.84 };
    private static readonly double[] LayoutY = { 0.52, 0.61, 0.69, 0.76, 0.81, 0.84, 0.85, 0.84 };

    private sealed record Session(HidppLink Link, byte Keys, byte Effects, byte[] Zones);

    private readonly object _lock = new();
    private readonly AutoResetEvent _hasFrame = new(false);
    private readonly (byte R, byte G, byte B)[] _colors, _next;
    private (byte R, byte G, byte B)[]? _shown;    // null = unbekannt, alles neu schicken
    private Session? _session;
    private byte[]? _before;                       // wem das Licht vorher gehörte, zum Zurückgeben
    private readonly Thread _thread;
    private volatile bool _stop;
    private long _frames;
    private readonly Stopwatch _since = Stopwatch.StartNew();

    public override string DirectInfo =>
        $"direkt per {(_session?.Link.ProductId == Cable ? "Kabel" : "Funk")}, {_frames / Math.Max(1, _since.Elapsed.TotalSeconds):0.0} Bilder/s, ohne Antwort: {_session?.Link.Lost ?? 0}{(_session == null ? " (gerade nicht erreichbar)" : "")}";
    public long Frames => _frames;

    private LogitechG502(Session session)
    {
        _session = session;
        _colors = new (byte, byte, byte)[session.Zones.Length];
        _next = new (byte, byte, byte)[session.Zones.Length];
        _thread = new Thread(Loop) { IsBackground = true, Name = "Logitech Maus" };
        _thread.Start();
    }

    /// <summary>Steckt ein passender Empfänger oder die Maus selbst am PC? (Die Maus kann dabei schlafen.)</summary>
    public static bool MaybePresent() => DeviceList.Local.GetHidDevices(0x046D).Any(d => d.ProductID is Receiver or Cable);

    /// <summary>null = keine G502 X PLUS da, oder sie schläft gerade.</summary>
    public static LogitechG502? TryOpen()
    {
        if (Connect() is not { } session) return null;
        int n = session.Zones.Length;
        bool known = n == LayoutX.Length;
        return new LogitechG502(session)
        {
            Id = $"Logitech|{Model}|1",
            Name = Model,
            Manufacturer = "Logitech",
            TypeName = "Mouse (direkt)",
            PositionSource = "geschätzt",
            LedX = known ? LayoutX : Enumerable.Range(0, n).Select(i => (i + 0.5) / n).ToArray(),
            LedY = known ? LayoutY : Enumerable.Repeat(0.7, n).ToArray(),
        };
    }

    private static Session? Connect()
    {
        foreach (var (product, device) in new[] { (Cable, (byte)0xFF), (Receiver, (byte)1) })
        {
            var link = HidppLink.TryOpen(product, device);
            if (link == null) continue;
            try
            {
                if (link.ReadName() == Model)
                {
                    byte keys = link.FindFeature(0x8081), effects = link.FindFeature(0x8071);
                    // Antwort: zwei Bytes Wiederholung, dann je LED-Nummer ein Bit; Nummer 0 wird nicht benutzt
                    if (keys != 0 && effects != 0 && link.Ask(keys, 0, new byte[] { 0, 0, 0 }) is { } map)
                    {
                        var zones = Enumerable.Range(1, 111).Where(z => (map[2 + z / 8] >> (z % 8) & 1) == 1).Select(z => (byte)z).ToArray();
                        if (zones.Length > 0) return new Session(link, keys, effects, zones);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or TimeoutException) { }
            link.Dispose();
        }
        return null;
    }

    public override void SetColor(int led, byte r, byte g, byte b) => _colors[led] = (r, g, b);

    public override void Flush()
    {
        lock (_lock) _colors.CopyTo(_next, 0);
        _hasFrame.Set();
    }

    private void Loop()
    {
        var frame = new (byte R, byte G, byte B)[_next.Length];
        var sinceFrame = Stopwatch.StartNew();
        var sinceCheck = Stopwatch.StartNew();
        bool claimed = false;
        int failures = 0;
        while (!_stop)
        {
            if (!_hasFrame.WaitOne(500) || _stop) continue;
            var wait = FrameEvery - sinceFrame.Elapsed;
            if (wait > TimeSpan.Zero) Thread.Sleep(wait);
            lock (_lock) _next.CopyTo(frame, 0);
            sinceFrame.Restart();
            try
            {
                if (_session is not { } s)
                {
                    if ((_session = Connect()) is not { } found) { Pause(); continue; }
                    if (found.Zones.Length != frame.Length) { found.Link.Dispose(); _session = null; Pause(); continue; }
                    s = found;
                    claimed = false;
                    failures = 0;
                }
                // Nach dem Aufwachen oder wenn G Hub sich das Licht geholt hat: neu übernehmen
                if (claimed && sinceCheck.Elapsed > CheckEvery)
                {
                    sinceCheck.Restart();
                    if (s.Link.Ask(s.Effects, 5, new byte[] { 0 }) is not { } owner) failures++;
                    else if (owner[1] != 3 || owner[2] != 5) claimed = false;
                }
                bool fresh = !claimed;
                if (fresh)
                {
                    _shown = null;
                    claimed = Claim(s);
                }
                if (claimed && Send(s, frame))
                {
                    failures = 0;
                    if (fresh) claimed = s.Link.Ask(s.Effects, 5, new byte[] { 1, 3, 5 }) != null;   // erst nach dem ersten Bild
                }
                else if (++failures >= 4)
                {
                    // Maus schläft, ist aus oder am Kabel statt am Funk
                    s.Link.Dispose();
                    _session = null;
                    Pause();
                }
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or ObjectDisposedException)
            {
                if (_stop) break;
                _session?.Link.Dispose();
                _session = null;
                Pause();
            }
        }
        Release();
    }

    private void Pause() { for (int i = 0; i < 20 && !_stop; i++) Thread.Sleep(100); }

    /// <summary>Licht übernehmen, in derselben Reihenfolge wie G Hub. Danach zeigt die Maus unsere Einzelfarben.</summary>
    private bool Claim(Session s)
    {
        if (s.Link.Ask(s.Effects, 5, new byte[] { 0 }) is not { } owner) return false;
        _before ??= new byte[] { 1, owner[1], owner[2] };
        return s.Link.Ask(s.Effects, 5, new byte[] { 1, 3, 6 }) != null
            && s.Link.Ask(s.Effects, 1, new byte[] { 0xFF, 2, 0, 0, 0, 0, 0, 0, 0x20, 0x64, 0, 0, 1, 0, 0, 0 }) != null
            && s.Link.Ask(s.Effects, 1, new byte[] { 0xFF, 4, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0 }) != null;
    }

    /// <summary>Nur geänderte LEDs schicken, je vier in einem Paket.</summary>
    private bool Send(Session s, (byte R, byte G, byte B)[] frame)
    {
        var changed = Enumerable.Range(0, frame.Length).Where(i => _shown == null || _shown[i] != frame[i]).ToArray();
        if (changed.Length == 0) return true;
        foreach (var four in changed.Chunk(4))
        {
            var data = new byte[16];
            // Freie Plätze mit der letzten LED füllen, statt die unbenutzte Nummer 0 zu schicken
            for (int k = 0; k < 4; k++)
            {
                int i = four[Math.Min(k, four.Length - 1)];
                data[k * 4] = s.Zones[i]; data[k * 4 + 1] = frame[i].R; data[k * 4 + 2] = frame[i].G; data[k * 4 + 3] = frame[i].B;
            }
            if (s.Link.Ask(s.Keys, 1, data, 60, echoAt: 0) == null) { _shown = null; return false; }
        }
        if (s.Link.Ask(s.Keys, 7, Array.Empty<byte>(), 60) == null) { _shown = null; return false; }   // Bild fertig: jetzt anzeigen
        _shown = ((byte, byte, byte)[])frame.Clone();
        _frames++;
        return true;
    }

    private void Release()
    {
        try { if (_session is { } s && _before != null) s.Link.Ask(s.Effects, 5, _before); }
        catch (Exception ex) when (ex is IOException or TimeoutException or ObjectDisposedException) { }
        _session?.Link.Dispose();
    }

    public void Dispose()
    {
        _stop = true;
        _hasFrame.Set();
        _thread.Join(1500);
    }
}
