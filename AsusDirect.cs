using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using HidSharp;
using RGB.NET.Core;

namespace RgbZentrale;

// ASUS ROG direkt per USB, ohne Armoury Crate (experimentell, ab Werk aus): Mainboard mit ARGB-Anschlüssen und ROG-Strix-Tastaturen.
// Es wird nur das laufende Bild geschickt. Gespeichert, umgeschaltet oder umbelegt wird nichts, dafür sorgt AsusGate.
// Wann das überhaupt läuft, entscheidet LightingEngine.Asus.cs.

/// <summary>Verbindung zu einem ASUS-Gerät: 65 Byte je Paket, das erste ist die Report-Nummer (für Tests austauschbar).</summary>
public interface IAsusLink : IDisposable
{
    void Write(byte[] report);
    /// <summary>Nächste Meldung des Geräts oder null, wenn in der Zeit nichts kommt.</summary>
    byte[]? Read(int timeoutMs);
}

/// <summary>Das Gerät ist da, antwortet aber falsch oder ablehnend. Nach drei Mal ist Schluss.</summary>
public class AsusException(string message) : Exception(message);

/// <summary>Gar keine Antwort, etwa weil eine Funktastatur schläft: kein Fehler, später nochmal fragen.</summary>
public sealed class AsusSilentException() : AsusException(Loc.T("keine Antwort"));

/// <summary>Wie es um ein Gerät steht.</summary>
public enum AsusState { Connecting, Ready, Silent, Gone, Failed }

/// <summary>
/// Zulassungsliste: Nur diese Pakete dürfen zum Gerät, alles andere wird abgewiesen. Damit sind Speichern (EC 3F, 00 50),
/// der Effekt für „PC aus“ (EC 35 mit gesetztem Byte 4), das Umschalten der ARGB-Art (EC 52), Effekte, Profile und Tastenbelegung ausgeschlossen.
/// </summary>
public static class AsusGate
{
    public static bool Allows(byte[] p, bool board) => p.Length == AsusProtocol.Length && (board ? Board(p) : Keyboard(p));

    private static bool Board(byte[] p) => p[0] == AsusProtocol.BoardReport && p[1] switch
    {
        0x82 or 0xB0 or 0xB1 => Empty(p, 2),                                                              // Abfragen
        0x31 => p[2] < AsusProtocol.MaxChannels && Empty(p, 3),                                           // Kanal für die Abfrage B1 wählen
        0x35 => p[2] < AsusProtocol.MaxChannels && p[3] == 0 && p[4] == 0 && p[5] == 0xFF && Empty(p, 6), // Direktmodus
        0x40 => (p[2] & 0x7F) <= AsusProtocol.OnboardChannel && p[4] is >= 1 and <= AsusProtocol.LedsPerPacket
                && p[3] + p[4] <= AsusBoard.MaxHeaderLeds && Empty(p, 5 + p[4] * 3),                      // Farben
        _ => false,
    };

    private static bool Keyboard(byte[] p) => p[0] == 0 && (p[1], p[2]) switch
    {
        (0x12, 0x00) or (0x12, 0x12) => Empty(p, 3),
        (0xC0, 0x81) => p[3] is >= 1 and <= AsusProtocol.KeysPerPacket && p[4] == 0 && Empty(p, 5 + p[3] * 4),
        _ => false,
    };

    private static bool Empty(byte[] p, int from) => p.AsSpan(from).IndexOfAnyExcept((byte)0) < 0;
}

/// <summary>Baut die Pakete.</summary>
public static class AsusProtocol
{
    public const int Length = 65, LedsPerPacket = 20, KeysPerPacket = 15, MaxChannels = 16;
    public const byte BoardReport = 0xEC, OnboardChannel = 4;
    private const byte Apply = 0x80;

    private static byte[] Packet(params byte[] start)
    {
        var p = new byte[Length];
        start.CopyTo(p, 0);
        return p;
    }

    public static byte[] AskFirmware() => Packet(BoardReport, 0x82);
    public static byte[] AskConfig() => Packet(BoardReport, 0xB0);
    public static byte[] SelectChannel(int channel) => Packet(BoardReport, 0x31, (byte)channel);
    public static byte[] AskChannel() => Packet(BoardReport, 0xB1);
    public static byte[] DirectMode(int channel) => Packet(BoardReport, 0x35, (byte)channel, 0, 0, 0xFF);
    public static byte[] AskKeyboard() => Packet(0, 0x12, 0x00);
    public static byte[] AskLayout() => Packet(0, 0x12, 0x12);

    /// <summary>Farben (je LED R, G, B) für einen Anschluss; das letzte Paket sagt „jetzt anzeigen“.</summary>
    public static List<byte[]> Colors(int channel, byte[] rgb)
    {
        var packets = new List<byte[]>();
        int leds = rgb.Length / 3;
        for (int start = 0; start < leds; start += LedsPerPacket)
        {
            int count = Math.Min(LedsPerPacket, leds - start);
            bool last = start + count == leds;
            var p = Packet(BoardReport, 0x40, (byte)(channel | (last ? Apply : 0)), (byte)start, (byte)count);
            Array.Copy(rgb, start * 3, p, 5, count * 3);
            packets.Add(p);
        }
        return packets;
    }

    public static List<byte[]> KeyColors(IReadOnlyList<(byte Code, byte R, byte G, byte B)> keys)
    {
        var packets = new List<byte[]>();
        foreach (var part in keys.Chunk(KeysPerPacket))
        {
            var p = Packet(0, 0xC0, 0x81, (byte)part.Length);
            for (int i = 0; i < part.Length; i++)
                (p[5 + i * 4], p[6 + i * 4], p[7 + i * 4], p[8 + i * 4]) = part[i];
            packets.Add(p);
        }
        return packets;
    }
}

/// <summary>Der einzige Weg zum Gerät: Jedes Paket muss durch <see cref="AsusGate"/>.</summary>
public sealed class AsusPort(IAsusLink link, bool board) : IDisposable
{
    public const int AnswerMs = 500;

    public void Send(byte[] packet)
    {
        if (!AsusGate.Allows(packet, board)) throw new AsusException($"Paket nicht erlaubt: {Convert.ToHexString(packet, 0, Math.Min(6, packet.Length))}");
        link.Write(packet);
    }

    /// <summary>Fragt etwas ab; null = keine passende Antwort. Andere Meldungen werden übersprungen.</summary>
    public byte[]? Ask(byte[] question, Func<byte[], bool> fits)
    {
        for (int i = 0; i < 64 && link.Read(2) != null; i++) { }   // alte Meldungen weg, sonst passt die Antwort nicht zur Frage
        Send(question);
        return Wait(fits, AnswerMs);
    }

    /// <summary>Wie <see cref="Ask"/>, wirft aber: <see cref="AsusSilentException"/> bei Stille, <see cref="AsusException"/> bei falscher Antwort.</summary>
    public byte[] Require(byte[] question, Func<byte[], bool> fits, string wrong)
        => Ask(question, fits) ?? throw (_heardOther ? new AsusException(wrong) : new AsusSilentException());

    private bool _heardOther;

    public byte[]? Wait(Func<byte[], bool> fits, int timeoutMs)
    {
        _heardOther = false;
        long end = Environment.TickCount64 + timeoutMs;
        for (int left = timeoutMs; left > 0; left = (int)(end - Environment.TickCount64))
        {
            if (link.Read(left) is not { Length: AsusProtocol.Length } r) continue;
            if (fits(r)) return r;
            _heardOther |= r.AsSpan(1).IndexOfAnyExcept((byte)0) >= 0;   // leere Meldungen zählen nicht
        }
        return null;
    }

    public void Dispose() => link.Dispose();
}

/// <summary>
/// Hält die Verbindung in einem eigenen Thread, damit kein anderes Gerät warten muss: höchstens 25 Bilder je Sekunde,
/// nach einem Fehler neuer Versuch mit wachsendem Abstand. Nur wenn das Gerät dreimal falsch antwortet, ist Schluss,
/// bis <see cref="Refresh"/> es neu versucht. Stille oder Abziehen führt nie zum Aufgeben.
/// </summary>
public sealed class AsusConnection : IDisposable
{
    public static int[] RetryMs = { 3000, 10000, 30000 };   // nur Tests ändern das
    public static int IdleMs = 5000;
    public const int MaxRefused = 3;
    private const int FrameMs = 40;

    private readonly string _name;
    private readonly bool _board;
    private readonly Func<IAsusLink?> _connect;
    private readonly Action<AsusPort> _open, _ping;
    private readonly Func<AsusPort, bool> _send;
    private readonly AutoResetEvent _wake = new(false);
    private Thread? _thread;
    private volatile bool _stop, _reopen;
    private volatile AsusState _state;

    /// <summary>Farben kommen an (soweit die App das sehen kann).</summary>
    public volatile bool Live;
    /// <summary>Aufgegeben: Das Gerät versteht uns nicht.</summary>
    public volatile string? Problem;
    public AsusState State => _state;
    /// <summary>Der Zustand hat sich geändert (kommt aus dem Sende-Thread).</summary>
    public event Action? Changed;

    /// <param name="open">prüft das frisch verbundene Gerät, wirft bei unpassender Antwort</param>
    /// <param name="send">schickt, was sich geändert hat; false = nichts zu tun</param>
    /// <param name="ping">Abfrage, wenn das Bild steht – so fällt ein abgezogenes Gerät auf</param>
    public AsusConnection(string name, bool board, Func<IAsusLink?> connect, Action<AsusPort> open, Func<AsusPort, bool> send, Action<AsusPort> ping)
    {
        (_name, _board, _connect, _open, _send, _ping) = (name, board, connect, open, send, ping);
    }

    public void Start()
    {
        if (_thread != null || _stop) return;
        _thread = new Thread(Run) { IsBackground = true, Name = _name };
        _thread.Start();
    }

    /// <summary>Es gibt ein neues Bild.</summary>
    public void Wake() => _wake.Set();

    /// <summary>Sofort neu verbinden und alles neu schicken: nach dem Energiesparen (das Gerät hat den Direktmodus vergessen) oder wenn es aufgegeben war.</summary>
    public void Refresh() { _reopen = true; _wake.Set(); }

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        if (_thread != Thread.CurrentThread) _thread?.Join(3000);
    }

    /// <summary>Wartezeit nach dem wievielten vergeblichen Versuch (ab 0).</summary>
    public static int Delay(int tries) => RetryMs[Math.Min(tries, RetryMs.Length - 1)];

    /// <summary>Was ein Fehler bedeutet; refused zählt falsche Antworten.</summary>
    public static AsusState Judge(Exception ex, ref int refused) => ex switch
    {
        AsusSilentException => AsusState.Silent,
        AsusException => ++refused >= MaxRefused ? AsusState.Failed : AsusState.Connecting,
        _ => AsusState.Gone,
    };

    private void Set(AsusState state)
    {
        if (_state == state || _stop) return;
        _state = state;
        Changed?.Invoke();
    }

    private void Run()
    {
        AsusPort? port = null;
        long nextTry = 0, lastFrame = 0, lastTalk = 0;
        int tries = 0, refused = 0;
        void Close() { try { port?.Dispose(); } catch { } port = null; Live = false; }
        void Later() => nextTry = Environment.TickCount64 + Delay(tries++);

        while (!_stop)
        {
            _wake.WaitOne(_state == AsusState.Failed ? Timeout.Infinite : port == null ? 50 : Math.Min(100, IdleMs));
            if (_stop) break;
            try
            {
                if (_reopen)
                {
                    _reopen = false;
                    Close();
                    (nextTry, tries, refused, Problem) = (0, 0, 0, null);
                    if (_state == AsusState.Failed) Set(AsusState.Connecting);
                }
                if (_state == AsusState.Failed) continue;
                if (port == null)
                {
                    if (Environment.TickCount64 < nextTry) continue;
                    if (_connect() is not { } link) { Later(); Set(AsusState.Gone); continue; }   // abgesteckt: später nochmal schauen
                    port = new AsusPort(link, _board);
                    _open(port);
                    tries = 0;
                    lastTalk = Environment.TickCount64;
                    Set(AsusState.Ready);
                }
                int wait = (int)(lastFrame + FrameMs - Environment.TickCount64);
                if (wait > 0) Thread.Sleep(wait);
                if (_stop) break;
                long now = Environment.TickCount64;
                if (_send(port)) { lastFrame = lastTalk = now; Live = true; refused = 0; }
                else if (now - lastTalk >= IdleMs) { _ping(port); lastTalk = Environment.TickCount64; }
            }
            catch (Exception ex)
            {
                DiagLog.Add(_name, ex);
                Close();
                Later();
                var state = Judge(ex, ref refused);
                if (state == AsusState.Failed) Problem = ex.Message;
                Set(state);
            }
        }
        Close();
    }
}

// ======================================================================
// Mainboard
// ======================================================================

/// <summary>Was das Mainboard über sich sagt: Zahl der LEDs und welcher Effekt-Kanal wozu gehört.</summary>
public sealed record AsusBoardInfo(string Firmware, int Onboard, int Headers, byte[] BoardChannels, byte[] HeaderChannels, byte[] Table)
{
    private const int MaxOnboard = 64, MaxHeaders = 4;

    /// <summary>Nur Abfragen. Wirft, sobald etwas nicht plausibel ist – dann wird auch nichts gesendet.</summary>
    public static AsusBoardInfo Read(AsusPort port)
    {
        var reply = port.Require(AsusProtocol.AskFirmware(), r => r[0] == AsusProtocol.BoardReport && r[1] == 0x02, Loc.T("Firmware nicht lesbar"));
        string firmware = Encoding.Latin1.GetString(reply, 2, 16).TrimEnd('\0', ' ');
        if (firmware.Length < 4 || firmware.Any(c => c is < ' ' or > '~')) throw new AsusException(Loc.T("Firmware nicht lesbar"));

        reply = port.Require(AsusProtocol.AskConfig(), r => r[0] == AsusProtocol.BoardReport && r[1] == 0x30, Loc.T("Anschlüsse nicht lesbar"));
        var table = reply[4..64];
        int headers = table[0x02], onboard = table[0x1B];
        if (headers > MaxHeaders || onboard > MaxOnboard || headers + onboard == 0)
            throw new AsusException(Loc.F($"unerwartete Angaben ({onboard} LEDs, {headers} Anschlüsse)"));

        var (board, header) = Channels(port, firmware, onboard, headers);
        return new AsusBoardInfo(firmware, onboard, headers, board, header, table);
    }

    private static (byte[] Board, byte[] Header) Channels(AsusPort port, string firmware, int onboard, int headers)
    {
        // Der Direktmodus gilt je Effekt-Kanal. Üblich ist: erst Onboard, dann ARGB.
        if (!firmware.StartsWith("AULA3-AR32", StringComparison.Ordinal))
            return onboard == 0 ? (Array.Empty<byte>(), From(0, headers)) : (new byte[] { 0 }, From(1, headers));

        // Nur „AULA3-AR32“ zählt je nach Version anders (0304: 0–2 fest, 3–5 ARGB; ältere: ARGB ab 0). Deshalb wird dort gefragt (EC 31 wählt
        // den Kanal nur für die Abfrage B1). Oberes Halbbyte 1 = fest (Onboard, 12 V), 2 = ARGB mit Nummer im unteren.
        var board = new List<byte>();
        var header = new int[headers];
        Array.Fill(header, -1);
        for (int ch = 0; ch < AsusProtocol.MaxChannels; ch++)
        {
            port.Send(AsusProtocol.SelectChannel(ch));
            int kind = port.Ask(AsusProtocol.AskChannel(), r => r[0] == AsusProtocol.BoardReport && r[1] == 0x31 && r[2] == ch)?[3] ?? 0;
            if (kind == 0) break;
            if ((kind & 0xF0) == 0x10) board.Add((byte)ch);
            else if ((kind & 0xF0) == 0x20 && (kind & 0x0F) < headers) header[kind & 0x0F] = ch;
        }
        if ((onboard == 0 || board.Count > 0) && board.Count + headers > 0 && header.All(c => c >= 0)) return (board.ToArray(), header.Select(c => (byte)c).ToArray());
        return (onboard == 0 ? Array.Empty<byte>() : new[] { (byte)headers }, From(0, headers));

        static byte[] From(int first, int count) => Enumerable.Range(first, count).Select(c => (byte)c).ToArray();
    }

    public bool SameAs(AsusBoardInfo o) => Firmware == o.Firmware && Onboard == o.Onboard && Headers == o.Headers
        && BoardChannels.AsSpan().SequenceEqual(o.BoardChannels) && HeaderChannels.AsSpan().SequenceEqual(o.HeaderChannels);
}

/// <summary>Ein Teil des Mainboards: die festen LEDs oder ein ARGB-Anschluss mit Lüftern oder Leisten.</summary>
public sealed class AsusBoardPart : DeviceEntry
{
    public required AsusBoard Board { get; init; }
    public required byte Channel { get; init; }           // für die Farben
    public required byte[] EffectChannels { get; init; }   // für den Direktmodus
    // ab hier alles unter der Sperre des Mainboards
    internal byte[] Next = Array.Empty<byte>(), Colors = Array.Empty<byte>();
    internal bool Painted, Changed, Direct;
    internal int DarkUpTo;   // vorher waren mehr LEDs eingetragen: die übrigen einmal ausschalten

    public override string? DirectInfo => $"Direkt per USB: läuft {Board.Live}, Zustand {Board.State}, Problem: {Board.Problem ?? "keins"}";

    public override void SetColor(int led, byte r, byte g, byte b) => (Next[led * 3], Next[led * 3 + 1], Next[led * 3 + 2]) = (r, g, b);
    public override void Flush() => Board.Show(this);
}

/// <summary>ASUS-Mainboard mit Aura-Controller am USB (VID 0B05, Kennungen siehe <see cref="AsusUsb.BoardIds"/>).</summary>
public sealed class AsusBoard : IDisposable
{
    public const int MaxHeaderLeds = 120;

    private readonly object _lock = new();
    private readonly AsusConnection _usb;
    private List<AsusBoardPart> _parts = new();
    private readonly List<AsusBoardPart> _goingDark = new();   // auf 0 gesetzte Anschlüsse: noch einmal schwarz, dann nichts mehr

    public AsusBoardInfo Info { get; }
    public bool Live => _usb.Live;
    public string? Problem => _usb.Problem;
    public AsusState State => _usb.State;
    public event Action? Changed { add => _usb.Changed += value; remove => _usb.Changed -= value; }
    public IReadOnlyList<AsusBoardPart> Parts { get { lock (_lock) return _parts; } }

    /// <summary>Fragt das Mainboard ab, ohne etwas zu ändern. Wirft, wenn es nicht passend antwortet.</summary>
    public static AsusBoard Find(Func<IAsusLink?> connect, IReadOnlyList<int> headerLeds)
    {
        using var port = new AsusPort(connect() ?? throw new IOException(Loc.T("nicht mehr angesteckt")), board: true);
        return new AsusBoard(connect, AsusBoardInfo.Read(port), headerLeds);
    }

    private AsusBoard(Func<IAsusLink?> connect, AsusBoardInfo info, IReadOnlyList<int> headerLeds)
    {
        Info = info;
        _usb = new AsusConnection("ASUS Mainboard", board: true, connect, Open, SendChanges, port => _ = port.Ask(AsusProtocol.AskFirmware(), r => r[1] == 0x02));
        SetHeaders(headerLeds);
    }

    public void Start() => _usb.Start();
    public void Refresh() => _usb.Refresh();
    public void Dispose() => _usb.Dispose();

    /// <summary>LEDs je ARGB-Anschluss ändern (0 = Anschluss in Ruhe lassen). Gibt die neue Liste der Teile zurück.</summary>
    public IReadOnlyList<AsusBoardPart> SetHeaders(IReadOnlyList<int> leds)
    {
        lock (_lock)
        {
            var parts = new List<AsusBoardPart>();
            if (Info.Onboard > 0) parts.Add(_parts.FirstOrDefault(p => p.Channel == AsusProtocol.OnboardChannel)
                ?? Create("Mainboard", "ASUS Mainboard", "Mainboard", AsusProtocol.OnboardChannel, Info.BoardChannels, Info.Onboard));
            for (int i = 0; i < Info.Headers; i++)
            {
                int count = Math.Clamp(i < leds.Count ? leds[i] : 0, 0, MaxHeaderLeds);
                var old = _parts.FirstOrDefault(p => p.Channel == i);
                if (old?.LedCount == count) { parts.Add(old); continue; }
                int before = old is { Painted: true } ? Math.Max(old.LedCount, old.DarkUpTo) : 0;
                if (count > 0)
                {
                    var part = Create($"ARGB {i + 1}", Loc.F($"ARGB-Anschluss {i + 1}"), "LedStripe", (byte)i, new[] { Info.HeaderChannels[i] }, count);
                    (part.Direct, part.DarkUpTo) = (old?.Direct ?? false, before);
                    parts.Add(part);
                }
                else if (before > 0)
                {
                    var dark = Create("", "", "", (byte)i, new[] { Info.HeaderChannels[i] }, before);
                    (dark.Direct, dark.Painted, dark.Changed) = (old!.Direct, true, true);
                    _goingDark.Add(dark);
                }
                _goingDark.RemoveAll(d => count > 0 && d.Channel == i);
            }
            _parts = parts;
        }
        _usb.Wake();
        return Parts;
    }

    private AsusBoardPart Create(string id, string name, string type, byte channel, byte[] effects, int leds) => new()
    {
        Id = "ASUS direkt|" + id, Name = name, Manufacturer = "ASUS", TypeName = type + " (direkt per USB)", PositionSource = "Reihenfolge der LEDs",
        LedX = Enumerable.Range(0, leds).Select(i => (i + 0.5) / leds).ToArray(), LedY = Enumerable.Repeat(0.5, leds).ToArray(),
        Board = this, Channel = channel, EffectChannels = effects, Next = new byte[leds * 3], Colors = new byte[leds * 3],
    };

    /// <summary>Neues Bild bereitlegen, gesendet wird im eigenen Thread. Das neueste gewinnt.</summary>
    internal void Show(AsusBoardPart part)
    {
        lock (_lock)
        {
            if (part.Painted && part.Next.AsSpan().SequenceEqual(part.Colors)) return;
            part.Next.CopyTo(part.Colors, 0);
            part.Painted = part.Changed = true;
        }
        _usb.Wake();
    }

    private void Open(AsusPort port)
    {
        if (!AsusBoardInfo.Read(port).SameAs(Info)) throw new AsusException(Loc.T("antwortet anders als beim ersten Mal"));
        lock (_lock)
            foreach (var p in _parts.Concat(_goingDark)) (p.Direct, p.Changed) = (false, p.Painted);
    }

    private bool SendChanges(AsusPort port)
    {
        List<AsusBoardPart> parts;
        lock (_lock) parts = _parts.Concat(_goingDark).Where(p => p.Changed).ToList();
        foreach (var part in parts)
        {
            byte[] rgb;
            bool direct;
            lock (_lock)
            {
                rgb = new byte[Math.Max(part.LedCount, part.DarkUpTo) * 3];
                part.Colors.CopyTo(rgb, 0);
                (part.Changed, part.DarkUpTo, direct) = (false, 0, part.Direct);
            }
            if (!direct) foreach (byte channel in part.EffectChannels) port.Send(AsusProtocol.DirectMode(channel));
            foreach (var packet in AsusProtocol.Colors(part.Channel, rgb)) port.Send(packet);
            lock (_lock) { part.Direct = true; _goingDark.Remove(part); }
        }
        return parts.Count > 0;
    }
}

// ======================================================================
// Tastaturen
// ======================================================================

/// <summary>Ein Tastatur-Modell: welche Tastentabelle gilt, dazu Logos (Nummer und Taste, über der sie sitzen) und Leisten am Rand.</summary>
public sealed record AsusKeyboardModel(int ProductId, string Name, string Keys, (byte Code, string Above)[] Logos, byte[] Glow);

/// <summary>Tasten eines Modells: Name, Lage und Nummern in der Tastatur (die Leertaste hat manchmal mehrere LEDs).</summary>
public sealed record AsusKeyLayout(LedId[] Ids, double[] X, double[] Y, byte[][] Codes);

/// <summary>ASUS-ROG-Strix-Tastatur mit Licht je Taste, direkt per USB.</summary>
public sealed class AsusKeyboard : DeviceEntry, IDisposable
{
    // Tastennummern: Spalte mal 8 plus Zeile. Namen nach US-Lage. ISO = nur mit großer Enter-Taste, ANSI = nur ohne.
    private const string Common =
        "Escape=00 F1=18 F2=20 F3=28 F4=30 F5=40 F6=48 F7=50 F8=58 F9=60 F10=68 F11=70 F12=78 " +
        "GraveAccentAndTilde=01 1=11 2=19 3=21 4=29 5=31 6=39 7=41 8=49 9=51 0=59 MinusAndUnderscore=61 EqualsAndPlus=69 Backspace=79 Insert=81 Home=89 PageUp=91 " +
        "Tab=02 Q=12 W=1A E=22 R=2A T=32 Y=3A U=42 I=4A O=52 P=5A BracketLeft=62 BracketRight=6A ANSI:Backslash=7A Delete=82 End=8A PageDown=92 " +
        "CapsLock=03 A=13 S=1B D=23 F=2B G=33 H=3B J=43 K=4B L=53 SemicolonAndColon=5B ApostropheAndDoubleQuote=63 ISO:NonUsTilde=6B Enter=7B " +
        "LeftShift=04 ISO:NonUsBackslash=0C Z=14 X=1C C=24 V=2C B=34 N=3C M=44 CommaAndLessThan=4C PeriodAndBiggerThan=54 SlashAndQuestionMark=5C RightShift=7C ArrowUp=8C " +
        "LeftCtrl=05 RightAlt=4D Function=5D Application=65 RightCtrl=7D ArrowLeft=85 ArrowDown=8D ArrowRight=95 ";
    private const string Full =
        "PrintScreen=80 ScrollLock=88 PauseBreak=90 NumLock=99 NumSlash=A1 NumAsterisk=A9 NumMinus=B1 Num7=9A Num8=A2 Num9=AA NumPlus=B2 " +
        "Num4=9B Num5=A3 Num6=AB Num1=9C Num2=A4 Num3=AC NumEnter=B4 Num0=9D NumPeriodAndDelete=AD ";
    private const string WinA = "LeftGui=0D LeftAlt=15 ", WinB = "LeftGui=15 LeftAlt=1D ", OneSpace = "Space=35 ";
    private const string Compact96 =
        "Escape=00 F1=08 F2=10 F3=18 F4=20 F5=28 F6=30 F7=38 F8=40 F9=48 F10=50 F11=58 F12=60 Insert=68 Delete=70 PageUp=78 PageDown=80 " +
        "GraveAccentAndTilde=01 1=09 2=11 3=19 4=21 5=29 6=31 7=39 8=41 9=49 0=51 MinusAndUnderscore=59 EqualsAndPlus=61 Backspace=69 NumLock=79 NumSlash=81 NumAsterisk=89 NumMinus=91 " +
        "Tab=02 Q=0A W=12 E=1A R=22 T=2A Y=32 U=3A I=42 O=4A P=52 BracketLeft=5A BracketRight=62 ANSI:Backslash=6A Num7=7A Num8=82 Num9=8A NumPlus=92 " +
        "CapsLock=03 A=0B S=13 D=1B F=23 G=2B H=33 J=3B K=43 L=4B SemicolonAndColon=53 ApostropheAndDoubleQuote=5B ISO:NonUsTilde=63 Enter=6B Num4=7B Num5=83 Num6=8B " +
        "LeftShift=04 ISO:NonUsBackslash=0C Z=14 X=1C C=24 V=2C B=34 N=3C M=44 CommaAndLessThan=4C PeriodAndBiggerThan=54 SlashAndQuestionMark=5C RightShift=64 ArrowUp=74 " +
        "Num1=7C Num2=84 Num3=8C NumEnter=94 " +
        "LeftCtrl=05 LeftGui=0D LeftAlt=15 RightAlt=55 Function=5D RightCtrl=65 ArrowLeft=6D ArrowDown=75 ArrowRight=7D Num0=85 NumPeriodAndDelete=8D ";

    private static readonly (byte, string)[] NoLogo = Array.Empty<(byte, string)>(), LogoRight = { (0xA8, "NumAsterisk"), (0xB0, "NumMinus") },
        LogoTkl = { (0x80, "Insert"), (0x90, "PageUp") }, LogoScope2 = { (0xA0, "NumSlash") }, Logo96 = { (0x88, "NumAsterisk") };
    private static readonly byte[] NoGlow = Array.Empty<byte>(), GlowFlare = { 0xB9, 0xB8, 0xBA };   // links, Logo, rechts
    private static byte[] Strip(int count) => Enumerable.Range(0, count).Select(i => (byte)(6 + i * 8)).ToArray();

    /// <summary>Nur Modelle, deren Tastennummern belegt sind.</summary>
    public static readonly AsusKeyboardModel[] Models =
    {
        new(0x1875, "ROG Strix Flare", Common + Full + WinA + OneSpace, NoLogo, GlowFlare),
        new(0x18AF, "ROG Strix Flare CoD Black Ops 4", Common + Full + WinA + OneSpace, NoLogo, GlowFlare),
        new(0x18CF, "ROG Strix Flare PNK LTD", Common + Full + WinA + OneSpace, NoLogo, GlowFlare),
        new(0x19FE, "ROG Strix Flare II", Common + Full + WinB + OneSpace, LogoRight, NoGlow),
        new(0x19FC, "ROG Strix Flare II Animate", Common + Full + WinB + OneSpace, NoLogo, Strip(30)),
        new(0x18F8, "ROG Strix Scope", Common + Full + WinB + OneSpace, LogoRight, NoGlow),
        new(0x1951, "ROG Strix Scope RX", Common + Full + WinB + OneSpace, LogoRight, NoGlow),
        new(0x1B12, "ROG Strix Scope RX EVA-02", Common + Full + WinB + OneSpace, LogoRight, NoGlow),
        new(0x19F6, "ROG Strix Scope NX Wireless Deluxe", Common + Full + WinB + OneSpace, LogoRight, NoGlow),
        new(0x19F8, "ROG Strix Scope NX Wireless Deluxe (2,4 GHz)", Common + Full + WinB + OneSpace, LogoRight, NoGlow),
        new(0x190C, "ROG Strix Scope TKL", Common + WinB + OneSpace, LogoTkl, Strip(26)),
        new(0x1954, "ROG Strix Scope TKL PNK LTD", Common + WinB + OneSpace, LogoTkl, Strip(26)),
        new(0x19D0, "ROG Strix Scope NX TKL Moonlight White", Common + WinB + OneSpace, LogoTkl, Strip(26)),
        new(0x1A05, "ROG Strix Scope RX TKL Wireless Deluxe", Common + WinB + OneSpace, LogoTkl, Strip(26)),
        new(0x1AB3, "ROG Strix Scope II", Common + Full + WinA + "Space=2D+35+3D", LogoScope2, NoGlow),
        new(0x1AB5, "ROG Strix Scope II RX", Common + Full + WinA + "Space=2D+35+3D", LogoScope2, NoGlow),
        new(0x1AAE, "ROG Strix Scope II 96 Wireless", Compact96 + "Space=2D+35+3D", Logo96, NoGlow),
        new(0x1B78, "ROG Strix Scope II 96 RX Wireless", Compact96 + "Space=25+2D+35+3D+45", Logo96, NoGlow),
    };

    private readonly AsusConnection _usb;
    private readonly byte[][] _codes;
    private readonly object _lock = new();
    private readonly byte[] _next, _colors, _sent;
    private bool _painted;
    // nur im Sende-Thread
    private bool _all = true, _acks, _missed, _pingMissed, _answered;
    private int _unanswered;
    private long _lastAll;

    public bool Live => _usb.Live;
    public string? Problem => _usb.Problem;
    public AsusState State => _usb.State;
    public event Action? Changed { add => _usb.Changed += value; remove => _usb.Changed -= value; }
    public override string? DirectInfo => $"Direkt per USB: läuft {Live}, Zustand {State}, Problem: {Problem ?? "keins"}";

    /// <summary>Fragt die Tastatur ab, ohne etwas zu ändern. Wirft, wenn sie nicht passend antwortet.</summary>
    public static AsusKeyboard Find(int productId, Func<IAsusLink?> connect)
    {
        var model = Models.First(m => m.ProductId == productId);
        using var port = new AsusPort(connect() ?? throw new IOException(Loc.T("nicht mehr angesteckt")), board: false);
        Check(port);
        // Antwort: Bauart (1 = ANSI, 2 = ISO) und Sprache. Kommt nichts, gelten alle Tasten beider Bauarten.
        var reply = port.Ask(AsusProtocol.AskLayout(), r => r[1] == 0x12 && r[2] == 0x12);
        var layout = LayoutOf(model, reply == null ? null : IsIso(reply[5], reply[6]));
        return new AsusKeyboard(model.Name, connect, layout.Codes)
        {
            Id = "ASUS direkt|" + model.Name, Name = model.Name, Manufacturer = "ASUS", IsKeyboard = true, TypeName = "Keyboard (direkt per USB)",
            PositionSource = "aus der Tastenlage", LedX = layout.X, LedY = layout.Y, LedIds = layout.Ids,
        };
    }

    private AsusKeyboard(string name, Func<IAsusLink?> connect, byte[][] codes)
    {
        _codes = codes;
        _next = new byte[codes.Length * 3];
        _colors = new byte[codes.Length * 3];
        _sent = new byte[codes.Length * 3];
        _usb = new AsusConnection("ASUS " + name, board: false, connect, port => { Check(port); (_all, _missed, _pingMissed, _answered, _unanswered) = (true, false, false, false, 0); }, SendChanges, Ping);
    }

    public void Start() => _usb.Start();
    public void Refresh() => _usb.Refresh();
    public void Dispose() => _usb.Dispose();

    private static void Check(AsusPort port)
    {
        var reply = port.Require(AsusProtocol.AskKeyboard(), r => r[0] == 0 && r[1] == 0x12 && r[2] == 0x00, Loc.T("Tastatur antwortet nicht wie erwartet"));
        if (reply[5] == 0xFA) throw new AsusSilentException();   // keine Versionsnummer: gerade nicht bereit, nichts senden und später nochmal fragen
    }

    /// <summary>Eine Funktastatur antwortet nicht, solange sie schläft. Wacht sie auf, bekommt sie das ganze Bild neu.</summary>
    private void Ping(AsusPort port)
    {
        try { Check(port); }
        catch (AsusException) { _pingMissed = _missed = true; return; }
        // Manche Firmware bestätigt Farben nie: Dann sagt nur eine verpasste Abfrage etwas aus
        _answered |= _pingMissed || _acks;
        _pingMissed = false;
    }

    public static bool? IsIso(int shape, int language) => language is 3 or 4 or 5 or 7 or 8 or 11 or 12 or 15 or 18 or 19 or 20 or 23 or 25 || shape == 2 ? true
        : shape == 1 ? false : null;

    /// <summary>iso: true/false, null = unbekannt, dann alle Tasten beider Bauarten.</summary>
    public static AsusKeyLayout LayoutOf(AsusKeyboardModel model, bool? iso)
    {
        var ids = new List<LedId>();
        var place = new List<LedId>();   // Taste, deren Lage gilt
        var codes = new List<byte[]>();
        foreach (var entry in model.Keys.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (entry.StartsWith("ISO:") && iso == false || entry.StartsWith("ANSI:") && iso == true) continue;
            var parts = entry[(entry.IndexOf(':') + 1)..].Split('=');
            var id = Key(parts[0]);
            ids.Add(id);
            place.Add(id == LedId.Keyboard_Function ? LedId.Keyboard_RightGui : id);   // Fn sitzt, wo sonst die rechte Windows-Taste ist
            codes.Add(parts[1].Split('+').Select(c => Convert.ToByte(c, 16)).ToArray());
        }
        int extra = 0;
        void Extra(byte code) { ids.Add(LedId.Keyboard_Custom1 + extra++); codes.Add(new[] { code }); }
        foreach (byte code in model.Glow) { Extra(code); place.Add(ids[^1]); }   // ohne bekannte Lage: Leiste unter den Tasten

        var (x, y, _) = KeyboardGeometry.Estimate(place);
        int escape = ids.IndexOf(LedId.Keyboard_Escape);
        foreach (var (code, _) in model.Logos) Extra(code);
        return new AsusKeyLayout(ids.ToArray(),
            x.Concat(model.Logos.Select(l => x[ids.IndexOf(Key(l.Above))])).ToArray(),
            y.Concat(model.Logos.Select(_ => y[escape])).ToArray(), codes.ToArray());

        static LedId Key(string name) => Enum.Parse<LedId>("Keyboard_" + name);
    }

    public override void SetColor(int led, byte r, byte g, byte b) => (_next[led * 3], _next[led * 3 + 1], _next[led * 3 + 2]) = (r, g, b);
    public override int FindKey(LedId id) => Array.IndexOf(LedIds, id);

    public override void Flush()
    {
        lock (_lock)
        {
            if (_painted && _next.AsSpan().SequenceEqual(_colors)) return;
            _next.CopyTo(_colors, 0);
            _painted = true;
        }
        _usb.Wake();
    }

    private bool SendChanges(AsusPort port)
    {
        byte[] now;
        lock (_lock)
        {
            if (!_painted) return false;
            now = (byte[])_colors.Clone();
        }
        // Unbeantwortete Pakete können verloren sein. Antwortet die Tastatur wieder, bekommt sie alles neu (höchstens einmal je Sekunde)
        if (_missed && _answered && Environment.TickCount64 - _lastAll >= 1000) (_all, _missed) = (true, false);
        if (_all) _lastAll = Environment.TickCount64;
        var keys = new List<(byte, byte, byte, byte)>();
        for (int i = 0; i < _codes.Length; i++)
        {
            if (!_all && now.AsSpan(i * 3, 3).SequenceEqual(_sent.AsSpan(i * 3, 3))) continue;
            foreach (byte code in _codes[i]) keys.Add((code, now[i * 3], now[i * 3 + 1], now[i * 3 + 2]));
        }
        if (keys.Count == 0) return false;
        bool patient = _unanswered < 5;   // sonst schläft sie oder bestätigt nie: nur noch einmal je Bild kurz horchen
        bool first = true;
        foreach (var packet in AsusProtocol.KeyColors(keys))
        {
            port.Send(packet);
            if (!patient && !first) continue;
            first = false;
            var reply = port.Wait(r => r[1] == 0xC0 || r[1] == 0xFF && r[2] == 0xAA, patient ? 20 : 1);
            if (reply == null) { _unanswered++; _missed = true; _answered = false; }
            else if (reply[1] == 0xFF) throw new AsusException(Loc.T("Tastatur lehnt die Farben ab"));
            else { _unanswered = 0; _acks = _answered = true; }
        }
        now.CopyTo(_sent, 0);
        _all = false;
        return true;
    }
}

// ======================================================================
// USB
// ======================================================================

/// <summary>Angestecktes Gerät, das die App direkt steuern könnte.</summary>
public sealed record AsusPlugged(int ProductId, Func<IAsusLink?> Connect);

public static class AsusUsb
{
    public const int VendorId = 0x0B05;
    public static readonly int[] BoardIds = { 0x18F3, 0x1939, 0x19AF, 0x1AA6, 0x1BED };
    private static bool Known(int id) => BoardIds.Contains(id) || AsusKeyboard.Models.Any(m => m.ProductId == id);

    /// <summary>Schaut nur in die Windows-Geräteliste, an die Geräte geht dabei nichts.</summary>
    public static List<AsusPlugged> Plugged()
    {
        try
        {
            return DeviceList.Local.GetHidDevices(VendorId).Select(d => d.ProductID).Distinct().Where(id => Known(id) && Control(id) != null)
                .Select(id => new AsusPlugged(id, () => Open(id))).ToList();
        }
        catch (Exception ex) { DiagLog.Add("ASUS am USB suchen", ex); return new(); }
    }

    /// <summary>Die Schnittstelle für das Licht; ein Gerät meldet meist mehrere.</summary>
    private static HidDevice? Control(int id) => DeviceList.Local.GetHidDevices(VendorId, id).Where(d =>
    {
        try
        {
            if (d.GetMaxInputReportLength() != AsusProtocol.Length || d.GetMaxOutputReportLength() != AsusProtocol.Length) return false;
            if (!BoardIds.Contains(id)) return d.DevicePath.Contains("mi_01", StringComparison.OrdinalIgnoreCase) && Usages(d).Any(u => u >> 16 == 0xFF00);
            return id != 0x19AF || Usages(d).Contains(0xFF7200A1);
        }
        catch { return false; }
    }).OrderBy(d => Usages(d).Any(u => u >> 16 == 0xFF72) ? 0 : 1).FirstOrDefault();

    private static uint[] Usages(HidDevice d)
    {
        try { return d.GetReportDescriptor().DeviceItems.SelectMany(i => i.Usages.GetAllValues()).Distinct().ToArray(); }
        catch { return Array.Empty<uint>(); }
    }

    private static IAsusLink? Open(int id)
    {
        if (Control(id) is not { } device) return null;
        return device.TryOpen(out HidStream stream) ? new UsbLink(stream) : throw new IOException(Loc.T("lässt sich nicht öffnen"));
    }

    private sealed class UsbLink : IAsusLink
    {
        private readonly HidStream _stream;
        public UsbLink(HidStream stream) { _stream = stream; _stream.WriteTimeout = 1000; }
        public void Write(byte[] report) => _stream.Write(report);

        public byte[]? Read(int timeoutMs)
        {
            _stream.ReadTimeout = Math.Max(1, timeoutMs);
            var report = new byte[AsusProtocol.Length];
            try { return _stream.Read(report, 0, report.Length) > 0 ? report : null; }
            catch (TimeoutException) { return null; }
        }

        public void Dispose() { try { _stream.Dispose(); } catch { } }
    }

    /// <summary>Für den Fehlerbericht: alle ASUS-Geräte am USB, ohne Seriennummer und ohne Gerätepfad.</summary>
    public static IEnumerable<string> DescribeUsb()
    {
        var lines = new List<string>();
        try
        {
            foreach (var d in DeviceList.Local.GetHidDevices(VendorId))
            {
                string name = "";
                int input = 0, output = 0, feature = 0;
                try { name = d.GetProductName(); } catch { }
                try { (input, output, feature) = (d.GetMaxInputReportLength(), d.GetMaxOutputReportLength(), d.GetMaxFeatureReportLength()); } catch { }
                lines.Add(Describe(d.ProductID, name, d.DevicePath, Usages(d), input, output, feature));
            }
        }
        catch (Exception ex) { lines.Add("nicht lesbar: " + ex.Message); }
        return lines.Order().Distinct();
    }

    public static string Describe(int productId, string name, string path, uint[] usages, int input, int output, int feature)
    {
        string text = $"USB {VendorId:X4}:{productId:X4}";
        if (!string.IsNullOrWhiteSpace(name)) text += $" „{name.Trim()}“";
        // aus dem Pfad nur die Nummern der Schnittstelle, der Rest kann eine Seriennummer sein
        foreach (Match m in Regex.Matches(path, @"(?<=&)(mi_|col)[0-9a-f]{2}(?=[&#])", RegexOptions.IgnoreCase)) text += " " + m.Value.ToLowerInvariant();
        if (usages.Length > 0) text += ", Usage " + string.Join(" ", usages.Select(u => $"{u >> 16:X4}:{u & 0xFFFF:X4}"));
        text += $", Pakete ein/aus/Feature {input}/{output}/{feature}";
        return BoardIds.Contains(productId) ? text + " (Mainboard)" : AsusKeyboard.Models.FirstOrDefault(m => m.ProductId == productId) is { } k ? $"{text} ({k.Name})" : text;
    }
}
