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

    private static string AppData => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
#if UPDATETEST
    // Testversion: eigene Einstellungs-Datei, die echte bleibt unberührt
    private static string FilePath => Environment.GetEnvironmentVariable("UPDATETEST_SETTINGS") ?? Path.Combine(Path.GetTempPath(), "rgbu-test-settings.json");
#else
    private static string FilePath => Path.Combine(AppData, "RGB Unifier", "settings.json");
#endif
    private static string OldFilePath => Path.Combine(AppData, "RGB-Zentrale", "settings.json");   // Name bis Dezember 2026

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
        catch { }
        return new Settings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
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
