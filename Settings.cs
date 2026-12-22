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
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
        }
        catch
        {
            // Datei unlesbar: nicht einfach überschreiben, sondern danebenlegen
            try { File.Copy(FilePath, FilePath + ".defekt", overwrite: true); } catch { }
        }
        return new Settings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            // erst daneben schreiben, dann tauschen – so geht bei einem Absturz nichts verloren
            string tmp = FilePath + ".neu";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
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
