using HidSharp;
using RGB.NET.Core;
using RGB.NET.Devices.Logitech;
using RgbColor = RGB.NET.Core.Color;

namespace RgbZentrale;

/// <summary>
/// Ein Gerät, wie es in der App angezeigt wird. Jede LED hat eine Position im Gerät
/// (LedX: 0 = links, 1 = rechts; LedY: 0 = oben, 1 = unten), daraus berechnen die Effekte die Farbe.
/// </summary>
public abstract class DeviceEntry
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Manufacturer { get; init; }
    public required double[] LedX { get; init; }
    public required double[] LedY { get; init; }
    public bool IsKeyboard { get; init; }
    public bool IsHeadset { get; init; }
    /// <summary>Für den Fehlerbericht: Gerätetyp laut Hersteller und woher die LED-Positionen kommen.</summary>
    public string TypeName { get; init; } = "";
    public string PositionSource { get; init; } = "vom Hersteller";
    /// <summary>Womit sich das Gerät im Wärmebild aufheizt.</summary>
    public HeatKind Heat => IsKeyboard ? HeatKind.Keys
        : TypeName.StartsWith("Mouse") && !TypeName.StartsWith("Mousepad") ? HeatKind.Clicks : HeatKind.Everything;
    /// <summary>Welche Taste jede LED ist (nur bei Geräten über RGB.NET bekannt, sonst leer).</summary>
    public LedId[] LedIds { get; init; } = Array.Empty<LedId>();
    public int LedCount => LedX.Length;
    public volatile bool Enabled = true;
    /// <summary>Eigene Helligkeit dieses Geräts (0…1), zusätzlich zur allgemeinen.</summary>
    public double Level = 1;
    /// <summary>Farbabgleich: Anteil von Rot, Grün und Blau (0…1), damit Weiß bei allen Marken gleich aussieht.</summary>
    public volatile double[] Tint = { 1, 1, 1 };

    /// <summary>Flach = kaum Höhe (Leiste, Headset, Mausrad …): Effekte, die von oben nach unten laufen, wirken hier anders.</summary>
    public bool IsFlat => LedY.Length == 0 || LedY.Max() - LedY.Min() < 0.2;

    /// <summary>Für den Fehlerbericht: wie gut die direkte Verbindung läuft.</summary>
    public virtual string? DirectInfo => null;

    public abstract void SetColor(int led, byte r, byte g, byte b);

    /// <summary>Nach einem Bild aufrufen: schickt die Farben an Geräte, die nicht über RGB.NET laufen.</summary>
    public virtual void Flush() { }

    /// <summary>LED-Nummer zu einer Taste (nur Tastaturen über RGB.NET), sonst -1.</summary>
    public virtual int FindKey(LedId id) => -1;
}

/// <summary>
/// Logitech-Modelle, die RGB.NET noch nicht kennt. RGB.NET geht nach einer festen Liste von USB-Kennungen;
/// was darin fehlt, wird übergangen, obwohl G Hub das Gerät steuern kann.
/// </summary>
public static class LogitechModels
{
    public const string ProX2Rapid = "PRO X2 RAPID";
    private static bool _added;

    /// <summary>Vor dem Laden der Logitech-Anbindung aufrufen.</summary>
    public static void AddMissing()
    {
        if (_added) return;
        _added = true;
        var known = LogitechDeviceProvider.PerKeyDeviceDefinitions;
        if (known.All(d => d.ProductId != 0xC364))   // falls RGB.NET sie später selbst mitbringt
            known.Add(0xC364, RGBDeviceType.Keyboard, ProX2Rapid, LedMappings.PerKey, 0);
    }

    /// <summary>Die Logitech-Schnittstelle meldet immer eine volle Tastatur. Bei kompakten Modellen Ziffernblock, G-Tasten und Logo weglassen.</summary>
    public static bool HasKey(string model, LedId id)
    {
        if (model != ProX2Rapid) return true;
        string key = id.ToString().Replace("Keyboard_", "");
        return !(key.StartsWith("Num") || key.StartsWith("Programmable") || key is "Logo" || key.StartsWith("Custom"));
    }
}

/// <summary>Gerät über eine Hersteller-Schnittstelle (RGB.NET: iCUE, G Hub, Razer Synapse, OpenRGB …).</summary>
public sealed class RgbNetDevice : DeviceEntry
{
    private Led[] _leds = Array.Empty<Led>();
    private Dictionary<LedId, int> _keys = new();
    private LogitechDirect? _direct;                                  // nur PRO X2 RAPID: an G Hub vorbei, sonst ruckelt es
    private (byte R, byte G, byte B)[] _colors = Array.Empty<(byte, byte, byte)>();
    public override string? DirectInfo => _direct?.Info;

    public static RgbNetDevice Create(IRGBDevice device, string id)
    {
        var info = device.DeviceInfo;
        var leds = device.Where(l => LogitechModels.HasKey(info.Model, l.Id)).ToArray();
        double w = device.Size.Width, h = device.Size.Height;
        var keys = new Dictionary<LedId, int>();
        for (int i = 0; i < leds.Length; i++) keys.TryAdd(leds[i].Id, i);

        var ledX = leds.Select(l => w > 0 ? Math.Clamp((l.Location.X + l.Size.Width / 2) / w, 0, 0.999) : 0.5).ToArray();
        var ledY = leds.Select(l => h > 0 ? Math.Clamp((l.Location.Y + l.Size.Height / 2) / h, 0, 0.999) : 0.5).ToArray();
        var ids = leds.Select(l => l.Id).ToArray();
        bool keyboard = info.DeviceType == RGBDeviceType.Keyboard;
        string source = "vom Hersteller";

        // Tastatur ohne echte Tastenlage (z. B. SteelSeries über GameSense: alle Tasten in einer Reihe) → selbst ausrechnen
        if (keyboard && KeyboardGeometry.LooksBroken(ledX, ledY))
        {
            var est = KeyboardGeometry.Estimate(ids);
            if (est.Known >= 8)
            {
                ledX = est.X;
                ledY = est.Y;
                source = $"geschätzt aus Tastennamen ({est.Known} von {ids.Length} Tasten erkannt)";
            }
            else source = $"Hersteller liefert keine Lage, nur {est.Known} Tasten erkannt";
        }

        // Direkt per USB. G Hub bekommt nur einmal Schwarz: Es behält so die Steuerung, schickt aber selbst nichts mehr dazwischen.
        var direct = info.Model == LogitechModels.ProX2Rapid ? LogitechDirect.TryOpen(ids) : null;
        if (direct != null)
            foreach (var led in device) led.Color = new RgbColor((byte)0, (byte)0, (byte)0);

        return new RgbNetDevice
        {
            Id = id,
            Name = string.IsNullOrWhiteSpace(info.Model) ? info.DeviceName : info.Model,
            Manufacturer = info.Manufacturer,
            IsKeyboard = keyboard,
            IsHeadset = info.DeviceType == RGBDeviceType.Headset,
            TypeName = info.DeviceType.ToString(),
            PositionSource = source,
            LedX = ledX,
            LedY = ledY,
            LedIds = ids,
            _leds = leds,
            _keys = keys,
            _direct = direct,
            _colors = new (byte, byte, byte)[leds.Length],
        };
    }

    public override void SetColor(int led, byte r, byte g, byte b)
    {
        if (_direct != null) _colors[led] = (r, g, b);
        else _leds[led].Color = new RgbColor(r, g, b);
    }

    public override void Flush() => _direct?.Show(_colors);
    public void Close() { _direct?.Dispose(); }
    public override int FindKey(LedId id) => _keys.TryGetValue(id, out int i) ? i : -1;
}

/// <summary>
/// Roccat Kone Aimo 16K (USB 1E7D:2E2C) – direkt per USB angesteuert, ohne Roccat-Software.
/// Ablauf wie bei OpenRGB: einmal ein Start-Paket (Feature-Report 0x0E), danach bei jeder Änderung
/// alle 11 Farben in einem 46-Byte-Paket (Feature-Report 0x0D, Befehl 0x2E).
/// </summary>
public sealed class RoccatKoneAimo : DeviceEntry, IDisposable
{
    public const int VendorId = 0x1E7D;
    public static readonly int[] ProductIds = { 0x2E2C };   // Kone Aimo 16K

    private const int ColorPacketLength = 46;
    private HidStream? _stream;
    private byte[] _buffer = Array.Empty<byte>();   // so lang, wie Windows es für Feature-Reports verlangt
    private readonly byte[] _colors = new byte[11 * 3];
    private readonly byte[] _sent = new byte[11 * 3];
    private bool _first = true;
    private int _failures;

    // LED-Reihenfolge im Paket: 0 = Mausrad, 1–4 = Leiste links, 5–8 = Leiste rechts, 9 = unten links, 10 = unten rechts.
    // Positionen von oben gesehen (Mausrad vorne/oben, Leisten von vorne nach hinten).
    private static readonly double[] LayoutX = { 0.5, 0.02, 0.05, 0.08, 0.11, 0.98, 0.95, 0.92, 0.89, 0.25, 0.75 };
    private static readonly double[] LayoutY = { 0.15, 0.3, 0.45, 0.6, 0.75, 0.3, 0.45, 0.6, 0.75, 0.95, 0.95 };

    /// <summary>Sucht die Maus. Gibt null zurück, wenn sie nicht angeschlossen ist oder sich nicht öffnen lässt.</summary>
    public static RoccatKoneAimo? TryOpen(out string status)
    {
        try
        {
            // Die Farben gehen an die Konfigurations-Schnittstelle: die mit großen Feature-Reports
            var device = DeviceList.Local.GetHidDevices(VendorId)
                .Where(d => ProductIds.Contains(d.ProductID))
                .Where(d => d.GetMaxFeatureReportLength() >= ColorPacketLength)
                .OrderBy(d => d.GetMaxFeatureReportLength())
                .FirstOrDefault();
            if (device == null) { status = Loc.T("keine Maus gefunden"); return null; }

            if (!device.TryOpen(out HidStream stream)) { status = Loc.T("Maus gefunden, lässt sich aber nicht öffnen – läuft Roccat Swarm?"); return null; }
            stream.ReadTimeout = 500;
            stream.WriteTimeout = 500;

            var mouse = new RoccatKoneAimo
            {
                Id = "Roccat|Kone Aimo 16K|1",
                Name = "Kone Aimo 16K",
                Manufacturer = "Roccat",
                TypeName = "Mouse (direkt per USB)",
                LedX = LayoutX,
                LedY = LayoutY,
                _stream = stream,
                _buffer = new byte[device.GetMaxFeatureReportLength()],
            };
            mouse.SendInit();
            status = Loc.T("verbunden (1 Gerät)");
            return mouse;
        }
        catch (Exception ex)
        {
            status = Loc.T("Fehler: ") + ex.Message;
            return null;
        }
    }

    private void SendInit()
    {
        // Swarm liest vorher einen kurzen Report – wir machen es genauso, Fehler sind hier egal
        TryRead(0x0E);
        Array.Clear(_buffer);
        _buffer[0] = 0x0E; _buffer[1] = 0x06; _buffer[2] = 0x01; _buffer[3] = 0x01; _buffer[4] = 0x00; _buffer[5] = 0xFF;
        _stream!.SetFeature(_buffer);
    }

    private void TryRead(byte reportId)
    {
        try
        {
            var read = new byte[_buffer.Length];
            read[0] = reportId;
            _stream?.GetFeature(read);
        }
        catch { }
    }

    public override void SetColor(int led, byte r, byte g, byte b)
    {
        _colors[led * 3] = r;
        _colors[led * 3 + 1] = g;
        _colors[led * 3 + 2] = b;
    }

    public override void Flush()
    {
        if (_stream == null || _failures > 20) return;
        if (!_first && _colors.AsSpan().SequenceEqual(_sent)) return;   // nichts geändert – Maus in Ruhe lassen

        Array.Clear(_buffer);
        _buffer[0] = 0x0D;
        _buffer[1] = 0x2E;
        for (int i = 0; i < 11; i++)
        {
            _buffer[2 + i * 4] = _colors[i * 3];
            _buffer[3 + i * 4] = _colors[i * 3 + 1];
            _buffer[4 + i * 4] = _colors[i * 3 + 2];
        }
        try
        {
            _stream.SetFeature(_buffer);
            TryRead(0x0D);
            _colors.CopyTo(_sent, 0);
            _first = false;
            _failures = 0;
        }
        catch
        {
            // Maus kurz abgesteckt o. Ä. – nach vielen Fehlern hören wir auf, es zu versuchen
            _failures++;
        }
    }

    public void Dispose()
    {
        try { _stream?.Dispose(); } catch { }
        _stream = null;
    }
}
