using HidSharp;

namespace RgbZentrale;

/// <summary>Eingestelltes Licht der ISY IGM 5000 (siehe <see cref="IsyMouse"/>).</summary>
public sealed class IsyLight
{
    /// <summary>Nummer des Effekts in der Maus, 0 = aus.</summary>
    public int Effect { get; set; } = 2;
    /// <summary>0 = bunt, 1–7 = Rot, Grün, Blau, Gelb, Pink, Türkis, Weiß, 8 = Farbe der App.</summary>
    public int Color { get; set; } = 1;
    public int Speed { get; set; } = 2;        // 1–3
    public int Brightness { get; set; } = 4;   // 1–4
}

/// <summary>Verbindung zur Maus: zwei USB-Kanäle, Befehle (Report 5, 8 Byte) und Einstellungen (Report 4, 520 Byte).</summary>
public interface IIsyLink : IDisposable
{
    /// <summary>1 oder 2: Speicherplatz, den das Hersteller-Programm bei dieser Verbindung benutzt.</summary>
    int Profile { get; }
    void Command(byte[] report);
    byte[] ReadSettings();
    void WriteSettings(byte[] report);
}

public sealed class IsyException : Exception
{
    public IsyException(string message) : base(message) { }
}

/// <summary>
/// Funkmaus ISY IGM 5000 (USB 258A:002E / 002F) – direkt per USB, ohne Hersteller-Programm.
/// Die Maus merkt sich jede Änderung. Deshalb KEINE laufenden Bilder senden, sondern nur auf Knopfdruck.
/// Im selben Block wie das Licht stehen DPI und Abtastrate: immer erst lesen, prüfen und nur die Licht-Bytes ändern.
/// Achtung: Die Bytes liegen anders als bei den ähnlichen Glorious-Mäusen in OpenRGB.
/// </summary>
public sealed class IsyMouse
{
    public const int VendorId = 0x258A;
    public static readonly int[] ProductIds = { 0x002E, 0x002F };
    public const int AppColor = 8;

    public const int SettingsLength = 520, CommandLength = 8;
    private const int Start = 8, Used = 0x94;         // Einstellungen beginnen nach 8 Byte Kopf
    private const int EffectAt = Start + 0x3D;

    public enum ColorChoice { None, Fixed, FixedOrRainbow }
    /// <param name="LevelAt">Stelle des Bytes mit Helligkeit (oben) und Tempo (unten), 0 = keins.</param>
    public sealed record Effect(int Id, string Name, int LevelAt, bool Speed, bool Brightness, ColorChoice Colors);

    public static readonly Effect[] AllEffects =
    {
        new(2, Loc.T("Feste Farbe"), 0x40, false, true, ColorChoice.Fixed),
        new(3, Loc.T("Atmen"), 0x44, true, false, ColorChoice.FixedOrRainbow),
        new(7, Loc.T("Flimmern"), 0x7C, false, false, ColorChoice.Fixed),
        new(1, Loc.T("Farbstrom"), 0x3E, true, false, ColorChoice.None),
        new(5, Loc.T("Farbwechsel"), 0x5C, true, false, ColorChoice.None),
        new(9, Loc.T("Welle"), 0x84, true, false, ColorChoice.None),
        new(4, Loc.T("Rücklicht"), 0x5B, true, false, ColorChoice.None),
        new(8, Loc.T("Sterne"), 0x83, true, false, ColorChoice.None),
        new(0, Loc.T("Aus"), 0, false, false, ColorChoice.None),
    };

    private static readonly (byte R, byte G, byte B)[] Palette =
    {
        (255, 0, 0), (255, 0, 0), (0, 255, 0), (0, 0, 255), (255, 255, 0), (255, 0, 255), (0, 255, 255), (255, 255, 255),
    };
    private static readonly (byte R, byte G, byte B)[] Rainbow = { (255, 0, 0), (255, 128, 0), (255, 255, 0), (0, 255, 0), (0, 255, 255), (0, 0, 255), (255, 0, 255) };

    private readonly Func<IIsyLink?> _connect;
    /// <summary>Kennzeichen und Eckdaten der Maus (für den Fehlerbericht).</summary>
    public string Info { get; private set; } = "?";

    private IsyMouse(Func<IIsyLink?> connect) => _connect = connect;

    /// <summary>Sucht die Maus und liest nur – ändert nichts an ihr.</summary>
    public static IsyMouse? Find(out string status) => Find(OpenUsb, out status);

    public static IsyMouse? Find(Func<IIsyLink?> connect, out string status)
    {
        var mouse = new IsyMouse(connect);
        try
        {
            using var link = connect();
            if (link == null) { status = Loc.T("keine ISY IGM 5000 gefunden"); return null; }
            mouse.Read(link);
            status = Loc.T("IGM 5000 (eigenes Licht)");
        }
        catch (Exception ex)
        {
            // Funkmaus schläft vielleicht nur: trotzdem anzeigen, „Übernehmen“ prüft noch einmal
            DiagLog.Add("ISY-Maus suchen", ex);
            mouse.Info = "nicht lesbar: " + ex.Message;
            status = Loc.T("IGM 5000 gefunden, antwortet aber noch nicht – Maus kurz bewegen");
        }
        return mouse;
    }

    /// <summary>Alle Einstellungen lesen und prüfen. Ohne glaubwürdige Antwort Fehler, damit nie Müll zurückgeschrieben wird.</summary>
    private byte[] Read(IIsyLink link)
    {
        string problem = "";
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (attempt > 0) Thread.Sleep(200);
            var command = new byte[CommandLength];
            command[0] = 5;
            command[1] = (byte)(link.Profile == 2 ? 0x21 : 0x11);
            link.Command(command);
            Thread.Sleep(100);
            var r = link.ReadSettings();
            Info = r.Length >= SettingsLength ? $"Platz {link.Profile}, Kopf {Convert.ToHexString(r, 0, Start)}, Sensor {r[Start + 1]:X2}, Rate {r[Start + 2]:X2}, DPI {r[Start + 3]:X2}, Effekt {r[EffectAt]:X2}" : $"nur {r.Length} Byte";
            // dieselben Prüfungen wie das Hersteller-Programm, dazu ein bekannter Effekt und mindestens eine DPI-Stufe
            if (r.Length < SettingsLength || r[0] != 4) problem = Loc.T("unerwartete Antwort");
            else if ((r[Start + 1] & 0x3F) is 0 or > 0x17 || r[Start + 3] == 0) problem = Loc.T("leere Antwort – Maus kurz bewegen und nochmal versuchen");
            else if ((r[Start + 2] & 0x0F) is < 1 or > 4 || r[EffectAt] > 0x0B || r.AsSpan(Start + 5, 16).IndexOfAnyExcept((byte)0) < 0) problem = Loc.T("unbekannte Einstellungen in der Maus");
            else return r;
        }
        throw new IsyException(problem);
    }

    /// <summary>Licht einstellen. Schreibt dauerhaft in die Maus – nur auf ausdrücklichen Wunsch des Nutzers aufrufen.</summary>
    public void Apply(IsyLight light, (byte R, byte G, byte B) appColor)
    {
        using var link = _connect() ?? throw new IsyException(Loc.T("Maus nicht gefunden – steckt der USB-Empfänger?"));
        var before = Read(link);
        // Zweimal gleich gelesen? Über Funk kann eine Antwort unvollständig sein.
        if (!Read(link).AsSpan(Start, Used).SequenceEqual(before.AsSpan(Start, Used))) throw new IsyException(Loc.T("Verbindung unsicher – nichts geändert, bitte nochmal versuchen"));

        var report = Change(before, light, appColor, link.Profile);
        link.WriteSettings(report);
        Thread.Sleep(300);   // direkt nach dem Schreiben liefern diese Chips noch Nullen

        var after = Read(link);
        if (!after.AsSpan(Start, Used).SequenceEqual(report.AsSpan(Start, Used)))
        {
            for (int i = 0; i < Used; i++)
                if (after[Start + i] != report[Start + i]) DiagLog.Add("ISY-Maus Licht", new IsyException($"Byte {i:X2}: gesendet {report[Start + i]:X2}, gelesen {after[Start + i]:X2}"));
            if (after[EffectAt] != report[EffectAt]) throw new IsyException(Loc.T("die Maus hat das Licht nicht übernommen"));
        }
    }

    /// <summary>Neuer Einstellungs-Block: Kopie des gelesenen, nur Licht-Bytes geändert.</summary>
    private static byte[] Change(byte[] before, IsyLight light, (byte R, byte G, byte B) appColor, int profile)
    {
        var effect = AllEffects.FirstOrDefault(e => e.Id == light.Effect) ?? AllEffects[0];
        var report = new byte[SettingsLength];
        report[0] = 4;
        report[1] = (byte)(profile == 2 ? 0x21 : 0x11);
        report[3] = 0x7B;   // „schreiben“
        Array.Copy(before, Start, report, Start, Used);
        // Diese drei setzt das Hersteller-Programm bei jedem Schreiben
        report[Start] = 0x64;
        report[Start + 0x90] = 0xA5;
        report[Start + 0x91] &= 0xFC;

        report[EffectAt] = (byte)effect.Id;
        if (effect.LevelAt > 0)
        {
            ref byte level = ref report[Start + effect.LevelAt];
            if (effect.Speed) level = (byte)(level & 0xF0 | Math.Clamp(light.Speed, 1, 3));
            if (effect.Brightness) level = (byte)(level & 0x0F | Math.Clamp(light.Brightness, 1, 4) << 4);
            else if (level >> 4 == 0 && effect.Id != 4) level |= 0x40;   // sonst bliebe es dunkel; „Rücklicht“ hat keine Helligkeit
        }

        var color = light.Color == AppColor ? appColor : Palette[Math.Clamp(light.Color, 0, 7)];
        void Put(int at, (byte R, byte G, byte B) c) { report[Start + at] = c.R; report[Start + at + 1] = c.G; report[Start + at + 2] = c.B; }
        switch (effect.Id)
        {
            case 2: Put(0x41, color); break;
            case 3:
                report[Start + 0x45] = 7;
                for (int i = 0; i < 7; i++) Put(0x46 + i * 3, light.Color == 0 ? Rainbow[i] : color);
                break;
            case 7: Put(0x7D, color); Put(0x80, (0, 0, 0)); break;
        }
        return report;
    }

    // ---------- USB ----------

    private static IIsyLink? OpenUsb()
    {
        for (int i = 0; i < ProductIds.Length; i++)
        {
            var devices = DeviceList.Local.GetHidDevices(VendorId, ProductIds[i]).ToList();
            HidDevice? With(int length) => devices.FirstOrDefault(d => { try { return d.GetMaxFeatureReportLength() == length; } catch { return false; } });
            if (With(CommandLength) is not { } commands || With(SettingsLength) is not { } settings) continue;
            if (!commands.TryOpen(out HidStream c)) throw new IsyException(Loc.T("Maus lässt sich nicht öffnen – läuft das Hersteller-Programm noch?"));
            if (!settings.TryOpen(out HidStream s)) { c.Dispose(); throw new IsyException(Loc.T("Maus lässt sich nicht öffnen – läuft das Hersteller-Programm noch?")); }
            return new UsbLink(c, s, i + 1);
        }
        return null;
    }

    /// <summary>Für den Fehlerbericht: Schnittstellen der Maus (Kennung und Paketlängen, keine Seriennummern).</summary>
    public static IEnumerable<string> DescribeUsb()
    {
        foreach (var d in DeviceList.Local.GetHidDevices(VendorId).Where(d => ProductIds.Contains(d.ProductID)))
        {
            string text = $"USB {d.VendorID:X4}:{d.ProductID:X4}";
            try { text += $" Firmware {d.ReleaseNumberBcd:X4}, Pakete ein/aus/Einstellung {d.GetMaxInputReportLength()}/{d.GetMaxOutputReportLength()}/{d.GetMaxFeatureReportLength()}"; } catch { }
            yield return text;
        }
    }

    private sealed class UsbLink : IIsyLink
    {
        private readonly HidStream _commands, _settings;
        public int Profile { get; }
        public UsbLink(HidStream commands, HidStream settings, int profile) { _commands = commands; _settings = settings; Profile = profile; }
        public void Command(byte[] report) => _commands.SetFeature(report);
        public byte[] ReadSettings() { var r = new byte[SettingsLength]; r[0] = 4; _settings.GetFeature(r); return r; }
        public void WriteSettings(byte[] report) => _settings.SetFeature(report);
        public void Dispose() { try { _commands.Dispose(); } catch { } try { _settings.Dispose(); } catch { } }
    }
}
