using System.Diagnostics;
using System.Runtime.InteropServices;

namespace RgbZentrale;

/// <summary>Zugang zum Licht-Baustein einer Grafikkarte (Tests nehmen einen erfundenen).</summary>
public interface IGpuLight
{
    bool Write(byte register, byte value);
    /// <summary>Eine der drei Farben für eingebaute Effekte.</summary>
    bool WriteColor(byte register, (byte R, byte G, byte B) color);
}

/// <summary>
/// Spricht über den NVIDIA-Treiber mit dem Licht-Baustein der Karte (I2C, Anschluss 1, Adresse 0x68).
/// Braucht weder MSI Center noch Administratorrechte. Erlaubt sind nur die Register für Farbe, Modus, Helligkeit, Tempo und Richtung;
/// das Speicher-Register 0x3F bleibt gesperrt, damit nie etwas dauerhaft in die Karte geschrieben wird.
/// </summary>
public sealed unsafe class NvidiaLight : IGpuLight
{
    private const byte Address = 0x68;

    [StructLayout(LayoutKind.Sequential)]
    private struct I2cInfo
    {
        public uint Version, DisplayMask;
        public byte IsDdc, DeviceAddress;
        public byte* Register;
        public uint RegisterLength;
        public byte* Data;
        public uint Length, Speed, SpeedKhz;
        public byte Port;
        public uint PortSet;
    }

    [DllImport("nvapi64.dll", EntryPoint = "nvapi_QueryInterface", CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint Function(uint id);

    private readonly nint _gpu;
    private readonly delegate* unmanaged[Cdecl]<nint, I2cInfo*, uint*, int> _write;

    private NvidiaLight(nint gpu, nint write)
    {
        _gpu = gpu;
        _write = (delegate* unmanaged[Cdecl]<nint, I2cInfo*, uint*, int>)write;
    }

    /// <summary>Alle NVIDIA-Karten mit ihren Kennungen. Leer ohne NVIDIA-Treiber.</summary>
    public static List<(uint Device, uint Board, IGpuLight Light)> Cards()
    {
        var cards = new List<(uint, uint, IGpuLight)>();
        try
        {
            nint init = Function(0x0150E828), list = Function(0xE5AC921F), ids = Function(0x2DDFB66E), write = Function(0x283AC65A);
            if (init == 0 || list == 0 || ids == 0 || write == 0) return cards;
            if (((delegate* unmanaged[Cdecl]<int>)init)() != 0) return cards;
            nint* gpus = stackalloc nint[64];
            int count = 0;
            if (((delegate* unmanaged[Cdecl]<nint*, int*, int>)list)(gpus, &count) != 0) return cards;
            for (int i = 0; i < count; i++)
            {
                uint device = 0, board = 0, revision = 0, extended = 0;
                if (((delegate* unmanaged[Cdecl]<nint, uint*, uint*, uint*, uint*, int>)ids)(gpus[i], &device, &board, &revision, &extended) == 0)
                    cards.Add((device, board, new NvidiaLight(gpus[i], write)));
            }
        }
        catch (DllNotFoundException) { }          // keine NVIDIA-Karte
        catch (EntryPointNotFoundException) { }
        return cards;
    }

    public bool Write(byte register, byte value)
    {
        if (!MsiGpu.MayWrite(register)) throw new InvalidOperationException($"Register 0x{register:X2} ist gesperrt");
        return Send(register, &value, 1);
    }

    public bool WriteColor(byte register, (byte R, byte G, byte B) color)
    {
        if (!MsiGpu.MayWriteColor(register)) throw new InvalidOperationException($"Register 0x{register:X2} ist gesperrt");
        byte* data = stackalloc byte[] { color.B, color.G, color.R };
        return Send(register, data, 3);
    }

    private bool Send(byte register, byte* data, uint length)
    {
        uint unused = 0;
        var info = new I2cInfo
        {
            Version = (uint)sizeof(I2cInfo) | 3 << 16, DeviceAddress = Address << 1, Register = &register, RegisterLength = 1,
            Data = data, Length = length, Speed = 0xFFFF, Port = 1, PortSet = 1,
        };
        return _write(_gpu, &info, &unused) == 0;
    }
}

/// <summary>
/// Wann bekommt die Karte eine neue Farbe? Jede neue Farbe setzt ihren Modus neu. Mehrmals pro Sekunde flackert das,
/// einmal pro Sekunde sieht man nichts davon (an einer RTX 4080 SUPRIM X am 1.1.2027 ausprobiert).
/// </summary>
public sealed class ColorPacer
{
    public const double Gap = 1, Settle = 0.12, Longest = 0.5;
    private const int Visible = 12;   // kleinere Unterschiede lohnen sich nicht, solange sich die Farbe noch bewegt

    private (byte R, byte G, byte B)? _shown;
    private (byte R, byte G, byte B) _target;
    private double _sent = double.NegativeInfinity, _moved = double.NegativeInfinity, _differs = double.NaN;

    public bool Due(double now, (byte R, byte G, byte B) target)
    {
        if (target != _target) { _target = target; _moved = now; }
        if (_shown is not { } shown) return true;
        if (shown == target) { _differs = double.NaN; return false; }
        int diff = Math.Abs(shown.R - target.R) + Math.Abs(shown.G - target.G) + Math.Abs(shown.B - target.B);
        if (diff < Visible && now - _moved < Gap) return false;
        if (double.IsNaN(_differs)) _differs = now;
        if (now - _sent < Gap) return false;
        // beim Überblenden kurz warten, dann kommt gleich die fertige Farbe statt einer Zwischenstufe
        return now - _moved >= Settle || now - _differs >= Longest;
    }

    public void Sent(double now, (byte R, byte G, byte B) color) { _shown = color; _sent = now; _differs = double.NaN; }

    /// <summary>Unbekannt, was die Karte zeigt: beim nächsten Mal sofort neu senden.</summary>
    public void Forget() => _shown = null;
}

/// <summary>Grafikkarte von MSI (RTX 40 und 50 mit eigenem Licht): eine Farbe für die ganze Karte.</summary>
public sealed class MsiGpu : DeviceEntry, IDisposable
{
    private const byte Unknown = 0x2E, Mode = 0x22, Red = 0x30, Green = 0x31, Blue = 0x32, Brightness = 0x36;
    private const byte ColorA = 0x27, ColorB = 0x28, ColorC = 0x29, Speed = 0x38, Control = 0x46;
    private const byte Programming = 0x1C, Static = 0x13, BreathingMode = 0x04, CycleMode = 0x07, WaveMode = 0x08;
    private const byte Left = 0x02, OwnColors = 0x01;
    private const double LookSettle = 0.3;   // Regler noch in Bewegung: kurz abwarten, jeder Wechsel startet den Effekt neu
    private const uint Nvidia = 0x10DE, Msi = 0x1462;
    private static readonly double[] AgainAfter = { 10, 60 };   // Sekunden nach Start oder Aufwachen

    public static bool MayWrite(byte register) => register is Mode or Unknown or Red or Green or Blue or Brightness or Speed or Control;
    public static bool MayWriteColor(byte register) => register is ColorA or ColorB or ColorC;

    // Chip und Karten-Kennung. Nur diese Modelle haben den passenden Licht-Baustein.
    private static readonly Dictionary<(uint Chip, uint Board), string> Models = new()
    {
        [(0x2882, 0x5160)] = "RTX 4060 GAMING X", [(0x2882, 0x5164)] = "RTX 4060 GAMING X NV EDITION",
        [(0x2803, 0x5152)] = "RTX 4060 Ti GAMING X", [(0x2805, 0x5172)] = "RTX 4060 Ti GAMING X 16G",
        [(0x2805, 0x5170)] = "RTX 4060 Ti GAMING X SLIM", [(0x2805, 0x5171)] = "RTX 4060 Ti GAMING X SLIM WHITE",
        [(0x2786, 0x5136)] = "RTX 4070 GAMING X TRIO", [(0x2786, 0x513F)] = "RTX 4070 GAMING X SLIM", [(0x2786, 0xE131)] = "RTX 4070 GAMING X SLIM WHITE",
        [(0x2783, 0x513F)] = "RTX 4070 SUPER GAMING X SLIM", [(0x2783, 0xE131)] = "RTX 4070 SUPER GAMING X SLIM WHITE", [(0x2783, 0xE134)] = "RTX 4070 SUPER GAMING X SLIM MLG",
        [(0x2782, 0x5132)] = "RTX 4070 Ti GAMING X TRIO", [(0x2782, 0x5139)] = "RTX 4070 Ti GAMING X TRIO WHITE",
        [(0x2782, 0xE132)] = "RTX 4070 Ti GAMING X SLIM WHITE", [(0x2782, 0x5133)] = "RTX 4070 Ti SUPRIM X",
        [(0x2705, 0x5139)] = "RTX 4070 Ti SUPER GAMING X TRIO WHITE", [(0x2705, 0xE130)] = "RTX 4070 Ti SUPER GAMING SLIM",
        [(0x2705, 0xE13D)] = "RTX 4070 Ti SUPER GAMING X SLIM", [(0x2705, 0xE13E)] = "RTX 4070 Ti SUPER GAMING X SLIM WHITE", [(0x2705, 0xE132)] = "RTX 4070 Ti SUPER GAMING X SLIM WHITE",
        [(0x2704, 0x5110)] = "RTX 4080 SUPRIM X", [(0x2704, 0x5111)] = "RTX 4080 GAMING X TRIO",
        [(0x2704, 0x5115)] = "RTX 4080 GAMING X TRIO WHITE", [(0x2704, 0x511A)] = "RTX 4080 GAMING X SLIM WHITE",
        [(0x2702, 0x5110)] = "RTX 4080 SUPER SUPRIM X", [(0x2702, 0x5111)] = "RTX 4080 SUPER GAMING X TRIO",
        [(0x2702, 0x5117)] = "RTX 4080 SUPER GAMING X SLIM", [(0x2702, 0x511A)] = "RTX 4080 SUPER GAMING X SLIM WHITE",
        [(0x2684, 0x5102)] = "RTX 4090 SUPRIM X", [(0x2684, 0x5103)] = "RTX 4090 GAMING X TRIO", [(0x2684, 0x5104)] = "RTX 4090 SUPRIM LIQUID X",
        [(0x2684, 0x5105)] = "RTX 4090 SUPRIM X CLASSIC", [(0x2684, 0x510B)] = "RTX 4090 GAMING X SLIM",
        [(0x2D05, 0x5372)] = "RTX 5060 GAMING TRIO OC", [(0x2D04, 0x5354)] = "RTX 5060 Ti GAMING OC",
        [(0x2D04, 0x5360)] = "RTX 5060 Ti GAMING TRIO OC 8G", [(0x2D04, 0x5353)] = "RTX 5060 Ti GAMING TRIO OC 16G",
        [(0x2F04, 0x5322)] = "RTX 5070 GAMING TRIO", [(0x2C05, 0x5315)] = "RTX 5070 Ti GAMING TRIO OC PLUS",
    };

    /// <summary>Name der Karte aus den beiden Kennungen (Hersteller steht jeweils in der unteren Hälfte); null = kennt die App nicht.</summary>
    public static string? ModelOf(uint device, uint board) =>
        (device & 0xFFFF) == Nvidia && (board & 0xFFFF) == Msi ? Models.GetValueOrDefault((device >> 16, board >> 16)) : null;

    public static List<MsiGpu> FindAll(out string status)
    {
        var found = new List<MsiGpu>();
        var cards = NvidiaLight.Cards();
        foreach (var (device, board, light) in cards)
            if (ModelOf(device, board) is { } model) found.Add(new MsiGpu(light, model, found.Count + 1));
        status = found.Count > 0 ? Loc.F($"verbunden ({found.Count} {(found.Count == 1 ? Loc.T("Gerät") : Loc.T("Geräte"))})")
            : cards.Any(c => (c.Board & 0xFFFF) == Msi) ? Loc.T("Grafikkarte gefunden, dieses Modell kennt die App aber noch nicht – über OpenRGB steuern")
            : Loc.T("keine passende Grafikkarte gefunden – andere MSI-Geräte über OpenRGB steuern");
        return found;
    }

    /// <summary>Für den Fehlerbericht: Kennungen aller NVIDIA-Karten, damit sich neue Modelle ergänzen lassen.</summary>
    public static IEnumerable<string> Describe() =>
        NvidiaLight.Cards().Select(c => $"{c.Device & 0xFFFF:X4}:{c.Device >> 16:X4}, Karte {c.Board & 0xFFFF:X4}:{c.Board >> 16:X4} ({ModelOf(c.Device, c.Board) ?? "keine bekannte MSI-Karte"})");

    private readonly IGpuLight _light;
    private readonly ColorPacer _pacer = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Thread? _thread;
    private readonly ManualResetEventSlim _end = new();
    private readonly object _lock = new();
    private (byte R, byte G, byte B) _next;
    private CardLook? _look, _wanted, _shownLook;   // vom Bild verlangt, zuletzt verlangt, auf der Karte
    private double _lastFrame = double.NaN, _resumed, _pause, _lookChanged, _colorChanged, _lastSent = double.NegativeInfinity;
    private (byte R, byte G, byte B) _wantedColor;
    private bool _full = true;
    private int _failed, _repeats;
    private long _sent, _errors;

    [System.Diagnostics.CodeAnalysis.SetsRequiredMembers]
    public MsiGpu(IGpuLight light, string model, int number, bool run = true)
    {
        Id = $"MSI direkt|{model}|{number}";
        Name = "GeForce " + model;
        Manufacturer = "MSI";
        TypeName = "GraphicsCard (direkt)";
        PositionSource = "eine Farbe für die ganze Karte";
        LedX = new[] { 0.5 };
        LedY = new[] { 0.5 };
        _light = light;
        if (!run) return;   // Tests rufen Tick selbst auf
        _thread = new Thread(() => { while (!_end.Wait(40)) Tick(_clock.Elapsed.TotalSeconds); }) { IsBackground = true, Name = "MSI-Grafikkarte" };
        _thread.Start();
    }

    public override string? DirectInfo => $"direkt über den NVIDIA-Treiber, {_sent} Farben gesendet, {(_shownLook is { } l ? "eingebauter Effekt " + l.Motion : "feste Farbe")}, Fehler: {_errors}";

    public override void SetColor(int led, byte r, byte g, byte b) { lock (_lock) _next = (r, g, b); }

    /// <summary>Eingebauter Effekt statt der Farbe aus <see cref="SetColor"/>; null = feste Farbe.</summary>
    public void SetLook(CardLook? look) { lock (_lock) _look = look; }

    public override void Flush() => Flush(_clock.Elapsed.TotalSeconds);

    public void Flush(double now)
    {
        lock (_lock)
        {
            // Start oder Energiesparen: Karte und MSI Center haben das Licht evtl. umgestellt. Später noch zweimal, falls MSI Center langsamer war.
            if (double.IsNaN(_lastFrame) || now - _lastFrame > 3) { _full = true; _resumed = now; _repeats = 0; }
            _lastFrame = now;
        }
    }

    public void Tick(double now)
    {
        (byte R, byte G, byte B) color;
        CardLook? look;
        bool full;
        lock (_lock)
        {
            if (double.IsNaN(_lastFrame) || now < _pause) return;   // noch kein Bild
            if (_repeats < AgainAfter.Length && now >= _resumed + AgainAfter[_repeats]) { _repeats++; _full = true; }
            (color, look, full) = (_next, _look, _full || _shownLook != null);   // aus einem eingebauten Effekt heraus braucht die feste Farbe die ganze Vorbereitung
            if (look is { Motion: CardMotion.Still } still) (color, look) = (still.A, null);
            if (look != _wanted) (_wanted, _lookChanged) = (look, now);
            if (color != _wantedColor) (_wantedColor, _colorChanged) = (color, now);
            if (look != null)
            {
                if (!_full && (look == _shownLook || now - _lookChanged < LookSettle || now - _lastSent < ColorPacer.Gap)) return;
            }
            else
            {
                // aus dem Effekt heraus wird übergeblendet: kurz warten, dann kommt gleich die fertige Farbe
                if (!_full && _shownLook != null && now - _colorChanged < ColorPacer.Settle && now - _lookChanged < ColorPacer.Longest) return;
                if (full) _pacer.Forget();
                if (!_pacer.Due(now, color)) return;
            }
            _full = false;
        }
        bool ok;
        try { ok = look is { } l ? Send(l) : Send(color, full); }
        catch (Exception ex) { DiagLog.Add("MSI-Grafikkarte", ex); ok = false; }
        if (ok)
        {
            _shownLook = look;
            _lastSent = now;
            if (look == null) _pacer.Sent(now, color);
            _failed = 0;
            _sent++;
            return;
        }

        // Der Anschluss ist manchmal kurz belegt (MSI Center). Nach vielen Fehlern seltener versuchen.
        _errors++;
        lock (_lock) _full = true;
        _pause = now + (++_failed > 5 ? 10 : 1);
    }

    private bool Send((byte R, byte G, byte B) c, bool full)
    {
        bool Set(byte register, byte value)
        {
            bool done = _light.Write(register, value);
            if (full && _thread != null) Thread.Sleep(20);
            return done;
        }
        if (full && !(Set(Unknown, 0) && Set(Mode, Programming) && Set(Brightness, 100))) return false;
        return Set(Red, c.R) && Set(Green, c.G) && Set(Blue, c.B) && Set(Mode, Static);   // erst der Modus übernimmt die Farbe
    }

    private bool Send(CardLook l)
    {
        bool Done(bool done) { if (_thread != null) Thread.Sleep(20); return done; }
        bool Set(byte register, byte value) => Done(_light.Write(register, value));
        bool wave = l.Motion is CardMotion.Wave or CardMotion.Rainbow, own = l.Motion != CardMotion.Rainbow;
        byte control = (byte)((wave && l.Left ? Left : 0) | (own ? OwnColors : 0));
        if (wave && !Set(Control, control)) return false;
        if (!(Set(Unknown, 0) && Set(Mode, Programming))) return false;
        if (!wave && !Set(Control, control)) return false;
        if (own && !(Done(_light.WriteColor(ColorA, l.A)) && Done(_light.WriteColor(ColorB, l.B)) && Done(_light.WriteColor(ColorC, l.C)))) return false;
        return Set(Brightness, (byte)l.Brightness) && Set(Speed, l.Speed switch { 0 => 4, 1 => 2, _ => 1 })
            && Set(Mode, l.Motion switch { CardMotion.Breathing => BreathingMode, CardMotion.Cycle => CycleMode, _ => WaveMode });
    }

    public void Dispose()
    {
        _end.Set();
        _thread?.Join(1000);
    }
}
