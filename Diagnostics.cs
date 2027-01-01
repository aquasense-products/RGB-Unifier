using System.Diagnostics;
using System.IO;
using System.Text;

namespace RgbZentrale;

/// <summary>Sammelt Fehler, die sonst still geschluckt werden (gleiche Meldungen werden gezählt statt wiederholt).</summary>
public static class DiagLog
{
    private sealed class Entry { public DateTime First, Last; public int Count; public string Text = ""; }
    private static readonly List<Entry> Entries = new();

    public static void Add(string source, Exception ex) => Add(source + ": " + ex.GetType().Name + " – " + ex.Message);

    public static void Add(string text)
    {
        lock (Entries)
        {
            var e = Entries.FirstOrDefault(x => x.Text == text);
            if (e == null)
            {
                if (Entries.Count >= 60) Entries.RemoveAt(0);
                Entries.Add(e = new Entry { First = DateTime.Now, Text = text });
            }
            e.Count++;
            e.Last = DateTime.Now;
        }
    }

    public static IEnumerable<string> Lines()
    {
        lock (Entries)
            return Entries.Select(e => $"{e.First:HH:mm:ss}–{e.Last:HH:mm:ss}  {e.Count,5}×  {e.Text}").ToList();
    }
}

/// <summary>Messwerte des Zeichnens: wie lange ein Bild dauert und wie lange das Senden an die Geräte.</summary>
public sealed class RenderStats
{
    public long Frames;
    public double TotalMs, MaxMs, UpdateTotalMs, UpdateMaxMs;

    public void Add(double ms, double updateMs)
    {
        Frames++;
        TotalMs += ms; MaxMs = Math.Max(MaxMs, ms);
        UpdateTotalMs += updateMs; UpdateMaxMs = Math.Max(UpdateMaxMs, updateMs);
    }

    public override string ToString() => Frames == 0 ? "noch keine Bilder" :
        $"{Frames} Bilder, ein Bild im Schnitt {TotalMs / Frames:0.0} ms (max {MaxMs:0}), davon Senden an Geräte {UpdateTotalMs / Frames:0.0} ms (max {UpdateMaxMs:0})";
}

/// <summary>
/// Schreibt einen Fehlerbericht als Textdatei auf den Desktop – zum Verschicken, wenn etwas nicht klappt.
/// Enthält keine persönlichen Daten (keine Namen, Pfade mit Benutzernamen, Programm- oder App-Namen aus den Einstellungen).
/// </summary>
public static class DiagnosticReport
{
    private static readonly string[] RgbPrograms =
    {
        "iCUE", "lghub", "lghub_agent", "lghub_system_tray", "Razer Synapse 3", "RazerCentralService", "Razer Synapse Service",
        "SteelSeriesGG", "SteelSeriesEngine", "SteelSeriesGGClient", "SteelSeriesPrism", "OpenRGB", "SignalRgb", "SignalRgbLauncher",
        "ArmouryCrate", "LightingService", "MysticLight", "Wootility", "Swarm", "ROCCAT_Swarm", "Artemis.UI.Windows", "Aurora", "NZXT CAM", "GK6XPlus Driver", "GK6X", "GK6+",
    };

    public static string Write(LightingEngine engine, Settings settings, string? folder = null)
    {
        string path = Path.Combine(folder ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "RGB Unifier Fehlerbericht.txt");
        File.WriteAllText(path, Build(engine, settings), new UTF8Encoding(true));
        return path;
    }

    /// <summary>
    /// Text des Berichts, ohne Namen, Ordner und Adressen. forPublic = fürs öffentliche Feedback: zusätzlich ohne
    /// das Sitzungsprotokoll, denn das zeigt, wann der PC gesperrt war oder schlief.
    /// </summary>
    public static string Build(LightingEngine engine, Settings settings, bool forPublic = false)
    {
        var sb = new StringBuilder();
        void L(string s = "") => sb.AppendLine(s);

        L($"RGB Unifier Fehlerbericht – {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        L(new string('=', 60));
        L($"Version: {Installer.Version}   Paket: {(Installer.IsSingleFile ? "Freunde-Version (eine Datei)" : "Ordner-Version")}   installiert: {(Installer.RunningInstalled ? "ja" : "nein")}");
        L($"Windows: {WindowsName()} ({Environment.OSVersion.Version})   64-Bit: {Environment.Is64BitOperatingSystem}   .NET: {Environment.Version}");
        L($"Windows-Animationen: {(System.Windows.SystemParameters.ClientAreaAnimation ? "an" : "aus")}");
        L($"Läuft seit: {TimeSpan.FromSeconds(engine.RealTime):hh\\:mm\\:ss}");
        L($"Visual-C++-Laufzeit für Treiber: {NativeFiles.RuntimeStatus}");
        L();

        L("MARKEN");
        foreach (var s in engine.Statuses) L($"  {(s.Connected ? "[OK]   " : "[fehlt]")} {s.Brand}: {s.Text}");
        L();

        L("GERÄTE");
        var devices = engine.Devices;
        if (devices.Count == 0) L("  keine");
        foreach (var d in devices)
        {
            L($"  • {d.Name}  ({d.Manufacturer}, Typ {d.TypeName}{(d.IsKeyboard ? ", Tastatur" : "")}{(d.IsHeadset ? ", Headset" : "")})");
            L($"      an: {d.Enabled}   LEDs: {d.LedCount}   flach: {d.IsFlat}   Positionen: {d.PositionSource}");
            if (d.DirectInfo is { } directInfo) L($"      {directInfo}");
            if (d.LedCount > 0)
                L($"      X {d.LedX.Min():0.00}–{d.LedX.Max():0.00}, Y {d.LedY.Min():0.00}–{d.LedY.Max():0.00}");
            if (d.LedIds.Length > 0)
                L($"      LEDs: {string.Join(", ", d.LedIds.Take(24).Select(i => i.ToString().Replace("Keyboard_", "")))}{(d.LedIds.Length > 24 ? $" … (+{d.LedIds.Length - 24})" : "")}");
        }
        L();

        if (engine.Gk61 is { } gk61)
        {
            L("GK61");
            L($"  Modell: {gk61.Model}   eingeschaltet: {engine.Gk61On}   Echtzeit-Modus: {gk61.Live}   Problem: {gk61.Problem ?? "keins"}");
            L();
        }

        var gk61Usb = Gk61Oem.DescribeUsb().ToList();
        if (gk61Usb.Count > 0)
        {
            L("GK61 AM USB");
            foreach (var line in gk61Usb) L("  " + line);
            if (engine.Gk61Oem is { } oem) L($"  Ausführung: {oem.Signature}   unterstützt: {oem.Supported}   zuletzt übernommen: Effekt {settings.Gk61Light.Effect}");
            L();
        }

        var isyUsb = IsyMouse.DescribeUsb().ToList();
        if (isyUsb.Count > 0)
        {
            L("ISY-MAUS AM USB");
            foreach (var line in isyUsb) L("  " + line);
            L($"  {engine.IsyMouse?.Info ?? "Einstell-Kanal nicht gefunden"}   zuletzt übernommen: Effekt {settings.IsyLight.Effect}, Farbe {settings.IsyLight.Color}");
            L();
        }

        var nvidia = MsiGpu.Describe().ToList();
        if (nvidia.Count > 0)
        {
            L("NVIDIA-GRAFIKKARTEN");
            foreach (var line in nvidia) L("  " + line);
            L();
        }

        var nzxt = NzxtUsb.Plugged();
        if (nzxt.Count > 0)
        {
            L("NZXT AM USB");
            foreach (var (_, key, _) in nzxt) L("  1E71:" + key);
            L($"  NZXT CAM läuft: {(NzxtUsb.CamRuns() ? "ja" : "nein")}   gesperrt: {(engine.NzxtBlocked ? "ja" : "nein")}");
            L();
        }

        var asusUsb = AsusUsb.DescribeUsb().Concat(engine.AsusDirectInfo()).ToList();
        if (asusUsb.Count > 0)
        {
            L("ASUS AM USB");
            foreach (var line in asusUsb) L("  " + line);
            L($"  direkt ansteuern: angeboten {engine.AsusDirectOffered}, eingeschaltet {engine.AsusDirectOn}");
            L();
        }

        L("ZEICHNEN");
        L($"  {engine.Stats}");
        L($"  Effekt: {engine.EffectiveMode}{(engine.Idle != null ? " (Ruhemodus)" : engine.Override != null ? " (durch Programm-Profil)" : "")}   Helligkeit: {engine.Brightness:P0}   Licht aus: {engine.Off}   dunkel (Sperre/Bildschirm): {engine.Dark}   Nacht: {engine.IsNight}");
        L($"  Eigener Effekt auf {engine.OwnLooks?.Count ?? 0} Gerät(en): {string.Join(", ", engine.OwnLooks?.Values.Select(o => o.Mode) ?? Array.Empty<LightMode>())}   Tastatur auf Mauspad: {settings.PadLinks.Count}   Bündel: {(settings.Bundles.Count == 0 ? "keins" : string.Join(", ", settings.Bundles.Select(b => $"{b.Devices.Count} Geräte ({b.Look})")))}");
        L($"  Extras: Mikro {settings.MicIndicator}, Shortcut-Helfer {settings.ModifierHelp}, Auslastung {settings.LoadBar}, Blitz {settings.NotifyFlash}, Discord {settings.DiscordCalls}, 60% {settings.ShortcutKeys}, beim Tippen {settings.KeyLayer}, Feststelltaste {settings.CapsLight}, Akku-Warnung {settings.BatteryWarn}, Cover-Farben {settings.CoverColors}, Bildschirm „{settings.MirrorScreen}“, Farbabgleich bei {settings.DeviceTint.Count}");
        L();

        if (engine.LogitechInfo is { } logitech)
        {
            L("LOGITECH");
            L("  " + logitech);
            L();
        }

        L("LAUFENDE RGB-PROGRAMME (können sich gegenseitig stören)");
        var running = Process.GetProcesses().Select(p => { try { return p.ProcessName; } catch { return ""; } })
            .Where(n => RgbPrograms.Any(r => n.Equals(r, StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        L("  " + (running.Count == 0 ? "keins erkannt" : string.Join(", ", running)));
        L();

        L("STEELSERIES GG (GameSense)");
        try
        {
            string core = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SteelSeries", "SteelSeries Engine 3", "coreProps.json");
            L(File.Exists(core) ? "  coreProps.json gefunden" + (forPublic ? "" : ": " + File.ReadAllText(core).Replace("\r", "").Replace("\n", " ")) : "  coreProps.json nicht gefunden (SteelSeries GG nicht installiert oder nicht gestartet)");
        }
        catch (Exception ex) { L("  nicht lesbar: " + ex.Message); }
        L();

        L("ASUS ARMOURY CRATE (Aura)");
        L($"  Aura-Schnittstelle (aura.sdk.1) registriert: {(Type.GetTypeFromProgID("aura.sdk.1") != null ? "ja" : "nein")}");
        try
        {
            var svc = Process.GetProcesses().Select(p => { try { return p.ProcessName; } catch { return ""; } })
                .Where(n => n.Contains("Lighting", StringComparison.OrdinalIgnoreCase) || n.Contains("Armoury", StringComparison.OrdinalIgnoreCase) || n.Contains("Aura", StringComparison.OrdinalIgnoreCase))
                .Distinct().ToList();
            L("  laufende ASUS-Dienste: " + (svc.Count == 0 ? "keine" : string.Join(", ", svc)));
        }
        catch { }
        L();

        L("FEHLER UND MELDUNGEN");
        var errors = DiagLog.Lines().ToList();
        if (errors.Count == 0) L("  keine");
        foreach (var e in errors) L("  " + e);
        L();

        if (forPublic) return Privacy.Clean(sb.ToString().TrimEnd());

        L("SITZUNGSPROTOKOLL (Sperren, iCUE)");
        try
        {
            string log = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RGB Unifier", "sitzung.log");
            if (File.Exists(log)) foreach (var line in File.ReadAllLines(log).TakeLast(25)) L("  " + line);
            else L("  leer");
        }
        catch { L("  nicht lesbar"); }

        return Privacy.Clean(sb.ToString());
    }

    private static string WindowsName()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            string name = key?.GetValue("ProductName") as string ?? "Windows";
            if (Environment.OSVersion.Version.Build >= 22000) name = name.Replace("Windows 10", "Windows 11");
            return $"{name} {key?.GetValue("DisplayVersion")}";
        }
        catch { return "Windows"; }
    }
}
