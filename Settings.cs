using System.IO;
using System.Text.Json;

namespace RgbZentrale;

/// <summary>Merkt sich die Einstellungen zwischen zwei Starts in %APPDATA%\RGB Unifier\settings.json.</summary>
public sealed class Settings
{
    public LightMode Mode { get; set; } = LightMode.RainbowWave;
    public string Color1 { get; set; } = "#00AAFF";
    public string Color2 { get; set; } = "#FF008C";
    public double Speed { get; set; } = 1.0;
    public double Brightness { get; set; } = 1.0;
    public bool Reverse { get; set; }
    public bool DiscordCalls { get; set; } = true;
    public bool ShortcutKeys { get; set; }
    public KeyLayer KeyLayer { get; set; }
    public string KeyColor { get; set; } = "#FFFFFF";
    public double KeySpeed { get; set; } = 1;
    public List<string> DeviceOrder { get; set; } = new();
    public List<string> DisabledDevices { get; set; } = new();
    /// <summary>Platz jedes Geräts in der Vorschau-Anordnung: Id → [x, y].</summary>
    public Dictionary<string, double[]> Layout { get; set; } = new();

    // Extras (seit 21.12.2026)
    public bool MicIndicator { get; set; } = true;
    public bool ModifierHelp { get; set; } = true;
    public bool LoadBar { get; set; }
    public bool LoadSplit { get; set; } = true;
    public bool NotifyFlash { get; set; } = true;
    public List<NotifyRule> NotifyRules { get; set; } = new() { new NotifyRule { App = "WhatsApp", Color = "#25D366" } };
    public bool DarkWhenLocked { get; set; } = true;
    public bool NightDim { get; set; } = true;
    public int NightFrom { get; set; } = 23;
    public int NightTo { get; set; } = 7;
    public double NightBrightness { get; set; } = 0.3;
    public List<AppProfile> Profiles { get; set; } = new();
    public List<Scene> Scenes { get; set; } = new();
    public bool Hotkeys { get; set; } = true;

    // Nutzungsprofile (seit 1.6): oben in der Leiste umschaltbar. Mode/Color1/… oben sind immer das aktive Profil.
    public List<UsageProfile> UsageProfiles { get; set; } = new();
    public int ActiveUsageProfile { get; set; }

    // Discord-Anruf: hier starten die Wellen. Leer = Mitte aller Geräte, sonst Gerät + Stelle darin (0…1).
    public string RingDevice { get; set; } = "";
    public double RingX { get; set; } = 0.5;
    public double RingY { get; set; } = 0.5;
    /// <summary>Freunde-Version: "Ohne Installation starten" gewählt – nicht jedes Mal wieder fragen.</summary>
    public bool SkipInstallOffer { get; set; }

    // Seit 1.7
    public List<CustomEffect> CustomEffects { get; set; } = new();
    /// <summary>Farben der App: Name einer Vorlage aus <see cref="Themes"/> oder "eigen".</summary>
    public string Theme { get; set; } = Themes.Default;
    public string ThemePrimary { get; set; } = "#3DA9FC";
    public string ThemeSecondary { get; set; } = "#8B5CF6";
    /// <summary>Vorschau: true = Geräte als Symbole, false = klassische Blasen.</summary>
    public bool DeviceIcons { get; set; } = true;
    /// <summary>Selbst gewähltes Symbol je Gerät (sonst automatisch erkannt).</summary>
    public Dictionary<string, DeviceKind> DeviceKinds { get; set; } = new();
    public MusicSource MusicSource { get; set; } = MusicSource.NoCalls;
    /// <summary>Wo die Musik-Effekte laufen (seit 1.7.6).</summary>
    public MusicSpread MusicSpread { get; set; } = MusicSpread.Across;
    public string MusicDevice { get; set; } = "";
    public bool AutoUpdateCheck { get; set; } = true;
    /// <summary>"de", "en" oder leer = wie Windows (seit 1.8).</summary>
    public string Language { get; set; } = "";

    /// <summary>GK61: eingeschaltet und mit dem Tipp-Test bestätigt (seit 1.7.1).</summary>
    public bool Gk61On { get; set; }
    /// <summary>GK61 mit eigenem Licht: zuletzt übernommene Einstellung (seit 1.7.2).</summary>
    public Gk61Light Gk61Light { get; set; } = new();
    public IsyLight IsyLight { get; set; } = new();

    // Ruhemodus
    public bool IdleOn { get; set; }
    public int IdleMinutes { get; set; } = 5;
    public bool IdleLightOff { get; set; } = true;
    public bool IdleSkipFullscreen { get; set; } = true;
    public IdleLook Idle { get; set; } = new();

    // Seit 1.9
    /// <summary>Helligkeit je Gerät (0…1), nur wenn nicht voll.</summary>
    public Dictionary<string, double> DeviceBrightness { get; set; } = new();
    /// <summary>Lieblings-Effekte (Schlüssel wie <see cref="LightLook.Key"/>).</summary>
    public List<string> Favorites { get; set; } = new();
    /// <summary>Selbst gewählte Tastenkürzel (siehe <see cref="HotkeyAction"/>); fehlt eins, gilt die Vorgabe, leer = keins.</summary>
    public Dictionary<string, string> HotkeyKeys { get; set; } = new();
    public bool Osd { get; set; } = true;
    public bool ScheduleOn { get; set; }
    public List<ScheduleRule> Schedule { get; set; } = new();

    // Seit 1.11
    /// <summary>Tastatur liegt auf einem Mauspad: Tastatur-Id → Pad-Id (oder <see cref="DeviceLayout.PlainPad"/> für ein Pad ohne Licht).</summary>
    public Dictionary<string, string> PadLinks { get; set; } = new();

    // Seit 1.11.0.5
    /// <summary>Akkustand als Symbol im Infobereich.</summary>
    public bool BatteryMouse { get; set; }
    public bool BatteryHeadset { get; set; }

    // Seit 1.12
    /// <summary>Favoriten wechseln sich nach dieser Zeit ab.</summary>
    public bool FavoritesLoop { get; set; }
    public int FavoritesLoopMinutes { get; set; } = 10;
    public bool FavoritesLoopShuffle { get; set; }
    /// <summary>Farbabgleich je Gerät: Anteil Rot, Grün, Blau (0,2…1). Fehlt eins, bleibt alles, wie es ist.</summary>
    public Dictionary<string, double[]> DeviceTint { get; set; } = new();
    /// <summary>Feststelltaste leuchtet, solange Großschreibung an ist.</summary>
    public bool CapsLight { get; set; }
    public string CapsColor { get; set; } = "#FFFFFF";
    /// <summary>Kurz rot aufblitzen, wenn Maus oder Headset fast leer ist.</summary>
    public bool BatteryWarn { get; set; }
    /// <summary>Bildschirm-Spiegelung: Windows-Name des Bildschirms, leer = Hauptbildschirm.</summary>
    public string MirrorScreen { get; set; } = "";
    /// <summary>Musik-Effekte nehmen die Farben vom Cover des laufenden Titels.</summary>
    public bool CoverColors { get; set; }
    /// <summary>Bis zu dieser Version hat der Nutzer die Neuigkeiten gesehen; leer = von 1.11 oder älter aktualisiert.</summary>
    public string SeenVersion { get; set; } = "";
    /// <summary>ASUS ROG direkt per USB steuern (experimentell, siehe AsusDirect.cs) und LEDs je ARGB-Anschluss (0 = nichts senden).</summary>
    public bool AsusDirectOn { get; set; }
    public List<int> AsusHeaderLeds { get; set; } = new();

    // Seit 1.12.1
    /// <summary>Beim Öffnen dreht sich kurz das Logo auf (StartLogo.cs).</summary>
    public bool StartAnimation { get; set; } = true;
    /// <summary>Geräte, die sich zusammen wie eins verhalten (siehe Bundles.cs).</summary>
    public List<DeviceBundle> Bundles { get; set; } = new();

    private static string AppData => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
#if UPDATETEST
    // Testversion: eigene Einstellungs-Datei, die echte bleibt unberührt
    private static string FilePath => Environment.GetEnvironmentVariable("UPDATETEST_SETTINGS") ?? Path.Combine(Path.GetTempPath(), "rgbu-test-settings.json");
#else
    private static string FilePath => Path.Combine(AppData, "RGB Unifier", "settings.json");
#endif
    private static string OldFilePath => Path.Combine(AppData, "RGB-Zentrale", "settings.json");   // Name bis Dezember 2026

    /// <summary>Nur die Sprache lesen – sie muss feststehen, bevor irgendein Text entsteht (auch vor <see cref="Load"/>).</summary>
    public static string ReadLanguage()
    {
        try
        {
            if (!File.Exists(FilePath)) return "";
            using var doc = JsonDocument.Parse(File.ReadAllText(FilePath));
            return doc.RootElement.TryGetProperty(nameof(Language), out var l) ? l.GetString() ?? "" : "";
        }
        catch { return ""; }
    }

    public static Settings Load()
    {
        try
        {
            // Einstellungen aus der Zeit als "RGB-Zentrale" einmalig übernehmen
            if (!File.Exists(FilePath) && File.Exists(OldFilePath))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.Copy(OldFilePath, FilePath);
            }
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? Fresh();
        }
        catch
        {
            // Datei unlesbar: nicht einfach überschreiben, sondern danebenlegen
            try { File.Copy(FilePath, FilePath + ".defekt", overwrite: true); } catch { }
        }
        return Fresh();
    }

    /// <summary>Allererster Start: da ist nichts „neu“, das Fenster mit den Neuigkeiten kommt erst nach einem Update.</summary>
    private static Settings Fresh() => new() { SeenVersion = News.Current };

    public string ToJson() => JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });

    /// <summary>Sicherung lesen; null = keine Einstellungen dieser App. Leere oder kaputte Listen werden ersetzt.</summary>
    public static Settings? FromBackup(string json)
    {
        try
        {
            using (var doc = JsonDocument.Parse(json))
                if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty(nameof(UsageProfiles), out var list)
                    || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() == 0) return null;
            var s = JsonSerializer.Deserialize<Settings>(json);
            if (s == null) return null;
            var fresh = new Settings();
            foreach (var p in typeof(Settings).GetProperties())
            {
                if (p.CanWrite && p.GetValue(s) == null) p.SetValue(s, p.GetValue(fresh));
                if (p.GetValue(s) is System.Collections.IList l) for (int i = l.Count - 1; i >= 0; i--) if (l[i] == null) l.RemoveAt(i);
            }
            foreach (var p in s.UsageProfiles)
            {
                p.DeviceLooks ??= new();
                foreach (var id in p.DeviceLooks.Where(x => x.Value == null).Select(x => x.Key).ToList()) p.DeviceLooks.Remove(id);
                foreach (var look in p.DeviceLooks.Values) look.Centers ??= new();
            }
            foreach (var look in s.UsageProfiles.Cast<LightLook>().Concat(s.Profiles).Append(s.Idle)) look.Centers ??= new();
            foreach (var c in s.CustomEffects) c.Colors ??= new();
            DeviceBundle.Clean(s.Bundles);
            return s.UsageProfiles.Count == 0 ? null : s;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>Jetzige Einstellungen daneben aufheben, bevor eine Sicherung sie ersetzt.</summary>
    public static void KeepCopy()
    {
        try { File.Copy(FilePath, FilePath + ".vorher", overwrite: true); } catch { }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            // erst daneben schreiben, dann tauschen – so geht bei einem Absturz nichts verloren
            string tmp = FilePath + ".neu";
            File.WriteAllText(tmp, ToJson());
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch { }
    }

    public static string ToHex((byte R, byte G, byte B) c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    public static (byte R, byte G, byte B) FromHex(string hex, (byte, byte, byte) fallback)
    {
        try
        {
            hex = hex.TrimStart('#');
            return (Convert.ToByte(hex[..2], 16), Convert.ToByte(hex[2..4], 16), Convert.ToByte(hex[4..6], 16));
        }
        catch { return fallback; }
    }
}
