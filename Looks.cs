namespace RgbZentrale;

/// <summary>Mittelpunkt eines Effekts: Gerät + Stelle darin (0…1). Leeres Gerät = Mitte aller Geräte.</summary>
public sealed record EffectCenter(string Device, double X, double Y)
{
    public static readonly EffectCenter Middle = new("", 0.5, 0.5);
}

/// <summary>Alles, was zu einem Licht gehört: Effekt, Farben, Regler, Mittelpunkte. Grundlage aller Profile.</summary>
public abstract class LightLook
{
    public LightMode Mode { get; set; } = LightMode.RainbowWave;
    /// <summary>Bei Mode = Custom: welcher eigene Effekt.</summary>
    public string CustomId { get; set; } = "";
    public string Color1 { get; set; } = "#00AAFF";
    public string Color2 { get; set; } = "#FF008C";
    public double Speed { get; set; } = 1;
    public double Brightness { get; set; } = 1;
    public bool Reverse { get; set; }
    public bool ShortcutKeys { get; set; }
    /// <summary>Zusatz beim Tippen über dem Effekt (seit 1.12).</summary>
    public KeyLayer KeyLayer { get; set; }
    public string KeyColor { get; set; } = "#FFFFFF";
    /// <summary>Tempo dieses Zusatzes (seit 1.12.1).</summary>
    public double KeySpeed { get; set; } = 1;
    /// <summary>Mittelpunkt je Effekt (Schlüssel: <see cref="Key"/>). Fehlt einer, ist es die Mitte aller Geräte.</summary>
    public Dictionary<string, EffectCenter> Centers { get; set; } = new();

    public static string Key(LightMode mode, string customId) => mode == LightMode.Custom ? "c:" + customId : mode.ToString();

    public EffectCenter CenterOf(LightMode mode, string customId) =>
        Centers.TryGetValue(Key(mode, customId), out var c) && c != null ? c : EffectCenter.Middle;

    public void CopyLookFrom(LightLook o)
    {
        Mode = o.Mode; CustomId = o.CustomId; Color1 = o.Color1; Color2 = o.Color2;
        Speed = o.Speed; Brightness = o.Brightness; Reverse = o.Reverse; ShortcutKeys = o.ShortcutKeys;
        KeyLayer = o.KeyLayer; KeyColor = o.KeyColor; KeySpeed = o.KeySpeed;
        Centers = new Dictionary<string, EffectCenter>(o.Centers);
    }
}

/// <summary>Nutzungsprofil: kompletter Licht-Zustand mit eigenem Namen (z. B. „Zocken“, „Arbeit“).</summary>
public sealed class UsageProfile : LightLook
{
    public string Name { get; set; } = Loc.T("Standard");
    /// <summary>Bleibt beim Umbenennen gleich – darauf zeigt der Zeitplan (seit 1.9).</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    /// <summary>Geräte, die in diesem Profil einen eigenen Effekt zeigen (Geräte-Id → Licht, seit 1.11).</summary>
    public Dictionary<string, DeviceLook> DeviceLooks { get; set; } = new();

    public static Dictionary<string, DeviceLook> Copy(Dictionary<string, DeviceLook> looks) => looks.ToDictionary(x => x.Key, x =>
    {
        var copy = new DeviceLook();
        copy.CopyLookFrom(x.Value);
        return copy;
    });
}

/// <summary>Eigener Effekt eines einzelnen Geräts. Die Helligkeit kommt weiter vom Gerät selbst.</summary>
public sealed class DeviceLook : LightLook { }

/// <summary>
/// Programm-Profil: gilt, solange das Programm vorne ist. Alles ist eigenständig – auch die Anzeigen über dem Effekt.
/// null bei den Anzeigen = Profil aus der Zeit vor 1.7, wird beim Laden aus den allgemeinen Einstellungen gefüllt.
/// </summary>
public sealed class AppProfile : LightLook
{
    public string Process { get; set; } = "";
    public bool? MicIndicator { get; set; }
    public bool? ModifierHelp { get; set; }
    public bool? LoadBar { get; set; }
    public bool? LoadSplit { get; set; }
    public bool? NotifyFlash { get; set; }

    public AppProfile() { Mode = LightMode.Solid; Color1 = "#FF0000"; Color2 = "#000000"; }

    public void FillFrom(Settings s)
    {
        // vor 1.7 galten Tempo und Helligkeit des gewählten Nutzungsprofils mit – übernehmen, damit es gleich aussieht
        if (MicIndicator == null) { Speed = s.Speed; Brightness = s.Brightness; Reverse = s.Reverse; ShortcutKeys = s.ShortcutKeys; }
        MicIndicator ??= s.MicIndicator;
        ModifierHelp ??= s.ModifierHelp;
        LoadBar ??= s.LoadBar;
        LoadSplit ??= s.LoadSplit;
        NotifyFlash ??= s.NotifyFlash;
    }
}

/// <summary>Zeitplan: ab dieser Uhrzeit (Minuten seit Mitternacht) dieses Nutzungsprofil.</summary>
public sealed class ScheduleRule
{
    public int Minutes { get; set; }
    public string ProfileId { get; set; } = "";
}

/// <summary>Licht im Ruhemodus.</summary>
public sealed class IdleLook : LightLook
{
    public IdleLook() { Mode = LightMode.Aurora; Speed = 0.6; Brightness = 0.4; }
}

/// <summary>Bis 1.5: gespeicherte Szene. Wird beim ersten Start von 1.6 in ein Nutzungsprofil umgewandelt.</summary>
public sealed class Scene
{
    public string Name { get; set; } = "";
    public LightMode Mode { get; set; } = LightMode.RainbowWave;
    public string Color1 { get; set; } = "#00AAFF";
    public string Color2 { get; set; } = "#FF008C";
    public double Speed { get; set; } = 1;
    public double Brightness { get; set; } = 1;
    public bool Reverse { get; set; }
}

/// <summary>
/// Licht, das gerade statt des eingestellten läuft (Programm-Profil oder Ruhemodus) – fertig umgerechnet und unveränderlich.
/// Anzeigen = null: die allgemeinen gelten weiter.
/// </summary>
public sealed record EffectOverride(
    string Name, LightMode Mode, BakedEffect? Custom, (byte R, byte G, byte B) C1, (byte R, byte G, byte B) C2,
    double Speed, double Brightness, bool Reverse, bool ShortcutKeys, EffectCenter Center,
    bool? MicIndicator = null, bool? ModifierHelp = null, bool? LoadBar = null, bool? LoadSplit = null, bool? NotifyFlash = null,
    KeyLayer KeyLayer = KeyLayer.Off, (byte R, byte G, byte B) KeyColor = default, double KeySpeed = 1)
{
    public static EffectOverride From(string name, LightLook l, IEnumerable<CustomEffect> customs)
    {
        var custom = l.Mode == LightMode.Custom ? customs.FirstOrDefault(c => c.Id == l.CustomId) : null;
        // eigener Effekt inzwischen gelöscht oder aus einer neueren Version unbekannt → ruhiger Ersatz
        var mode = l.Mode == LightMode.Custom && custom == null || !Effects.Exists(l.Mode) ? LightMode.Solid : l.Mode;
        var a = l as AppProfile;
        return new EffectOverride(name, mode, custom == null ? null : new BakedEffect(custom),
            Settings.FromHex(l.Color1, (0, 170, 255)), Settings.FromHex(l.Color2, (0, 0, 0)),
            Math.Clamp(l.Speed, 0.1, 3), Math.Clamp(l.Brightness, 0, 1), l.Reverse, l.ShortcutKeys, l.CenterOf(l.Mode, l.CustomId),
            a?.MicIndicator, a?.ModifierHelp, a?.LoadBar, a?.LoadSplit, a?.NotifyFlash,
            Enum.IsDefined(l.KeyLayer) ? l.KeyLayer : KeyLayer.Off, Settings.FromHex(l.KeyColor, (255, 255, 255)), Effects.KeySpeed(l.KeySpeed));
    }
}
