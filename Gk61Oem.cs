using HidSharp;

namespace RgbZentrale;

/// <summary>Eingestelltes Licht der GK61 (Hersteller-Ausführung, siehe <see cref="Gk61Oem"/>).</summary>
public sealed class Gk61Light
{
    /// <summary>Nummer des eingebauten Effekts oder eine der Farben aus der App.</summary>
    public int Effect { get; set; } = Gk61Oem.AppColor;
    /// <summary>0 = bunt, 1–7 = Rot, Grün, Blau, Gelb, Pink, Türkis, Weiß.</summary>
    public int Color { get; set; } = 1;
    public int Speed { get; set; } = 2;        // 0–4
    public int Brightness { get; set; } = 4;   // 0–4
}

/// <summary>
/// Andere Bauart der GK61 (USB 32E3:00F7, Hersteller-Programm „OemDrv“). Sie kennt keinen flüchtigen Farbbefehl:
/// Jede Änderung landet dauerhaft im Speicher der Tastatur. Deshalb KEINE laufenden Bilder senden, sondern nur auf Knopfdruck.
/// Protokoll-Beschreibung: github.com/ikabeee/gk61-macos (docs/protocol.md). Nie senden: 0xA5 (startet den Update-Modus).
/// Tastenbelegung (0xA0 02 03–05) und Makros (0xA7, 0xA8, 0xAA) fasst die App nicht an.
/// </summary>
public sealed class Gk61Oem
{
    public const int VendorId = 0x32E3, ProductId = 0x00F7;
    public const int AppColor = -1, AppGradient = -2;

    private const byte OpSignature = 0xA0, OpLight = 0xAE, ReportId = 4;
    private const byte OwnColorsMode = 0x1F;      // siebter Speicherplatz für eigene Farben, 1–6 bleiben unberührt
    private const int Slots = 126, Payload = 63;

    public enum ColorChoice { None, Fixed, FixedOrRainbow }
    public sealed record Effect(int Id, string Name, bool Speed, ColorChoice Colors);

    /// <summary>Auswahl im Fenster. Nummern ab 2 = eingebaute Effekte der Tastatur.</summary>
    public static readonly Effect[] AllEffects =
    {
        new(AppColor, Loc.T("Farbe der App"), false, ColorChoice.None),
        new(AppGradient, Loc.T("Verlauf der App"), false, ColorChoice.None),
        new(7, Loc.T("Feste Farbe"), false, ColorChoice.Fixed),
        new(5, Loc.T("Atmen"), true, ColorChoice.FixedOrRainbow),
        new(8, Loc.T("Welle"), true, ColorChoice.FixedOrRainbow),
        new(3, Loc.T("Regenbogen-Welle"), true, ColorChoice.None),
        new(9, Loc.T("Welle aus der Mitte"), true, ColorChoice.None),
        new(17, Loc.T("Kreuz-Welle"), true, ColorChoice.None),
        new(18, Loc.T("Farbwechsel"), true, ColorChoice.None),
        new(2, Loc.T("Wirbel"), true, ColorChoice.None),
        new(4, Loc.T("Leuchten beim Tippen"), true, ColorChoice.FixedOrRainbow),
        new(6, Loc.T("Kräuseln beim Tippen"), true, ColorChoice.FixedOrRainbow),
        new(10, Loc.T("Lauflicht"), true, ColorChoice.None),
        new(15, Loc.T("Schlange"), true, ColorChoice.None),
        new(12, Loc.T("Herz"), true, ColorChoice.None),
        new(13, Loc.T("Springbrunnen"), true, ColorChoice.None),
        new(16, Loc.T("Wilder Tanz"), true, ColorChoice.FixedOrRainbow),
        new(1, Loc.T("Aus"), false, ColorChoice.None),
    };

    private readonly Func<IGk61Link?> _connect;
    /// <summary>Kennzeichen der Ausführung (für den Fehlerbericht).</summary>
    public string Signature { get; private set; } = "?";
    /// <summary>Passt die Ausführung? Bei einer fremden wird nichts gesendet.</summary>
    public bool Supported { get; private set; }

    private Gk61Oem(Func<IGk61Link?> connect) => _connect = connect;

    /// <summary>Sucht die Tastatur und liest nur ihr Kennzeichen – ändert nichts an ihr.</summary>
    public static Gk61Oem? Find(out string status) => Find(OpenUsb, out status);

    public static Gk61Oem? Find(Func<IGk61Link?> connect, out string status)
    {
        var kb = new Gk61Oem(connect);
        try
        {
            using var link = connect();
            if (link == null) { status = Loc.T("keine GK61 gefunden"); return null; }
            kb.Check(link);
            status = kb.Supported ? Loc.T("GK61 (eigenes Licht)") : Loc.F($"GK61 gefunden, aber die Ausführung {kb.Signature} kennt die App noch nicht");
        }
        catch (Exception ex)
        {
            DiagLog.Add("GK61 (OEM) suchen", ex);
            status = Loc.T("GK61 gefunden, antwortet aber nicht – läuft das Hersteller-Programm noch?");
        }
        return kb;
    }

    private void Check(IGk61Link link)
    {
        var reply = Request(link, new byte[] { OpSignature, 2, 0, 1 });
        Signature = $"{reply[4]:X2} {reply[5]:X2}";
        Supported = reply[4] == 0x0F && reply[5] == 0x0B;
    }

    /// <summary>Licht einstellen. Schreibt dauerhaft in die Tastatur – nur auf ausdrücklichen Wunsch des Nutzers aufrufen.</summary>
    public void Apply(Gk61Light light, (byte R, byte G, byte B) color1, (byte R, byte G, byte B) color2)
    {
        var packets = Packets(light, color1, color2);
        using var link = _connect() ?? throw new Gk61Exception(Loc.T("Tastatur nicht gefunden – ist sie angesteckt?"));
        Check(link);
        if (!Supported) throw new Gk61Exception(Loc.F($"diese Ausführung ({Signature}) kennt die App noch nicht"));
        foreach (var p in packets)
        {
            Request(link, p);
            Thread.Sleep(30);   // gleiche Pause wie das Hersteller-Programm
        }
    }

    private static List<byte[]> Packets(Gk61Light light, (byte R, byte G, byte B) c1, (byte R, byte G, byte B) c2)
    {
        var effect = AllEffects.FirstOrDefault(e => e.Id == light.Effect) ?? AllEffects[0];
        byte speed = (byte)Math.Clamp(light.Speed, 0, 4), bright = (byte)Math.Clamp(light.Brightness, 0, 4);
        if (effect.Id > 0)
        {
            byte color = effect.Colors switch
            {
                ColorChoice.Fixed => (byte)(Math.Clamp(light.Color, 1, 7) - 1),
                ColorChoice.FixedOrRainbow => (byte)Math.Clamp(light.Color, 0, 7),
                _ => 0,
            };
            return new() { new byte[] { OpLight, 1, 0, 0, (byte)effect.Id, speed, bright, color } };
        }

        // Eigene Farben: für alle 126 Plätze [Platz | 0x80, R, G, B], am Ende FF; 52 Byte je Paket
        var data = new byte[Slots * 4 + 1];
        for (int i = 0; i < Slots; i++) data[i * 4] = (byte)(i | 0x80);
        data[^1] = 0xFF;
        foreach (var (slot, x) in Keys)
        {
            double t = effect.Id == AppGradient ? x : 0;
            data[slot * 4 + 1] = Mix(c1.R, c2.R, t);
            data[slot * 4 + 2] = Mix(c1.G, c2.G, t);
            data[slot * 4 + 3] = Mix(c1.B, c2.B, t);
        }
        return data.Chunk(52).Select(part => new byte[] { OpLight, 1, 0, 0, OwnColorsMode, speed, bright, 0xFF }.Concat(part).ToArray()).ToList();
    }

    private static byte Mix(byte a, byte b, double t) => (byte)Math.Round(a + (b - a) * t);

    /// <summary>Platz jeder Taste in der Tastatur (Reihe × 21 + Spalte) und ihre Lage 0 = links … 1 = rechts.</summary>
    private static readonly (int Slot, double X)[] Keys = BuildKeys();

    private static (int, double)[] BuildKeys()
    {
        var rows = new (int First, int[] Columns, double[] Widths)[]
        {
            (21, Enumerable.Range(0, 14).ToArray(), new[] { 1.0, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 2 }),
            (42, Enumerable.Range(0, 14).ToArray(), new[] { 1.5, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1.5 }),
            (63, Enumerable.Range(0, 12).Append(13).ToArray(), new[] { 1.75, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 2.25 }),
            (84, Enumerable.Range(2, 10).Prepend(0).Append(12).ToArray(), new[] { 2.25, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 2.75 }),
            (105, new[] { 0, 1, 2, 5, 9, 10, 12, 13 }, new[] { 1.25, 1.25, 1.25, 6.25, 1.25, 1.25, 1.25, 1.25 }),
        };
        var keys = new List<(int, double)>();
        foreach (var (first, columns, widths) in rows)
        {
            double x = 0;
            for (int i = 0; i < columns.Length; i++)
            {
                keys.Add((first + columns[i], (x + widths[i] / 2) / 15));
                x += widths[i];
            }
        }
        return keys.ToArray();
    }

    private static byte[] Request(IGk61Link link, byte[] command)
    {
        var packet = new byte[Payload];
        command.CopyTo(packet, 0);
        link.Write(packet);
        long end = Environment.TickCount64 + 2000;
        for (int left = 2000; left > 0; left = (int)(end - Environment.TickCount64))
            if (link.Read(left) is { } r && r[0] == command[0]) return r;
        throw new Gk61Exception(Loc.F($"keine Antwort auf {command[0]:X2}"));
    }

    // ---------- USB ----------

    private static HidDevice? FindUsb() => DeviceList.Local.GetHidDevices(VendorId, ProductId).FirstOrDefault(d =>
    {
        // Einstell-Schnittstelle: 64 Byte in beide Richtungen (Report-Nummer 4 mitgezählt)
        try { return d.GetMaxInputReportLength() >= 64 && d.GetMaxOutputReportLength() >= 64; } catch { return false; }
    });

    private static IGk61Link? OpenUsb()
    {
        var device = FindUsb();
        if (device == null) return null;
        if (!device.TryOpen(out HidStream stream)) throw new InvalidOperationException(Loc.T("Tastatur lässt sich nicht öffnen"));
        return new UsbLink(stream, device.GetMaxInputReportLength(), device.GetMaxOutputReportLength());
    }

    /// <summary>Für den Fehlerbericht: alle Schnittstellen beider GK61-Bauarten (Kennung und Paketlängen, keine Seriennummern).</summary>
    public static IEnumerable<string> DescribeUsb()
    {
        foreach (var d in DeviceList.Local.GetHidDevices().Where(d => d.VendorID is VendorId or Gk61Keyboard.VendorId))
        {
            string text = $"USB {d.VendorID:X4}:{d.ProductID:X4}";
            try { text += $" Firmware {d.ReleaseNumberBcd:X4}, Pakete ein/aus {d.GetMaxInputReportLength()}/{d.GetMaxOutputReportLength()}"; } catch { }
            yield return text;
        }
    }

    private sealed class UsbLink : IGk61Link
    {
        private readonly HidStream _stream;
        private readonly int _in, _out;
        public UsbLink(HidStream stream, int input, int output) { _stream = stream; _in = input; _out = output; _stream.WriteTimeout = 1000; }

        public void Write(byte[] packet)
        {
            var report = new byte[_out];
            report[0] = ReportId;
            packet.CopyTo(report, 1);
            _stream.Write(report);
        }

        public byte[]? Read(int timeoutMs)
        {
            _stream.ReadTimeout = Math.Max(1, timeoutMs);
            var report = new byte[_in];
            try { return _stream.Read(report, 0, _in) >= 8 && report[0] == ReportId ? report[1..] : null; }
            catch (TimeoutException) { return null; }
        }

        public void Dispose() { try { _stream.Dispose(); } catch { } }
    }
}
