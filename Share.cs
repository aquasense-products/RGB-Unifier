using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace RgbZentrale;

/// <summary>
/// Eigener Effekt oder Profil als Text zum Verschicken: „RGBU1-“ + gepacktes JSON.
/// Ein Code kommt von fremden Leuten – beim Einlesen wird deshalb jeder Wert geprüft.
/// </summary>
public static class ShareCode
{
    private const string Prefix = "RGBU1-";
    private const int MaxCode = 20_000, MaxJson = 60_000;

    public sealed class Package
    {
        public UsageProfile? Profile { get; set; }
        /// <summary>Der geteilte Effekt bzw. der, den das Profil benutzt.</summary>
        public CustomEffect? Effect { get; set; }
    }

    private static readonly JsonSerializerOptions Options = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public static string Create(CustomEffect effect) => Pack(new Package { Effect = effect });

    public static string Create(UsageProfile profile, IEnumerable<CustomEffect> customs)
    {
        var p = JsonSerializer.Deserialize<UsageProfile>(JsonSerializer.Serialize(profile))!;
        p.Id = "";
        p.Centers = new();   // Mittelpunkte und Geräte-Effekte hängen an den eigenen Geräten
        p.DeviceLooks = new();
        return Pack(new Package { Profile = p, Effect = p.Mode == LightMode.Custom ? customs.FirstOrDefault(c => c.Id == p.CustomId) : null });
    }

    private static string Pack(Package package)
    {
        using var ms = new MemoryStream();
        using (var z = new DeflateStream(ms, CompressionLevel.SmallestSize)) z.Write(JsonSerializer.SerializeToUtf8Bytes(package, Options));
        return Prefix + Convert.ToBase64String(ms.ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    /// <summary>null = kein gültiger Code. Darf in einer Nachricht stehen, also auch Text davor und danach.</summary>
    public static Package? Read(string text)
    {
        try
        {
            if (text.Length > MaxCode * 2) return null;
            var m = Regex.Match(text, Prefix + "([A-Za-z0-9_-]+)");
            if (!m.Success || m.Length > MaxCode) return null;
            string b64 = m.Groups[1].Value.Replace('-', '+').Replace('_', '/');
            b64 += new string('=', (4 - b64.Length % 4) % 4);
            using var z = new DeflateStream(new MemoryStream(Convert.FromBase64String(b64)), CompressionMode.Decompress);
            var buffer = new byte[MaxJson + 1];
            int n = z.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            if (n > MaxJson) return null;
            var p = JsonSerializer.Deserialize<Package>(buffer.AsSpan(0, n), Options);
            if (p == null || p.Profile == null && p.Effect == null) return null;
            if (p.Effect != null) Clean(p.Effect);
            if (p.Profile != null) Clean(p.Profile, p.Effect);
            return p;
        }
        catch { return null; }
    }

    private static void Clean(CustomEffect e)
    {
        e.Id = new CustomEffect().Id;
        e.Name = Name(e.Name, 24, Loc.T("Mein Effekt"));
        if (!Enum.IsDefined(e.Pattern)) e.Pattern = CustomPattern.Wave;
        e.Colors = (e.Colors ?? new()).Where(IsColor).Take(CustomEffect.MaxColors).ToList();
        if (e.Colors.Count == 0) e.Colors.Add("#00AAFF");
        e.Size = Math.Clamp(e.Size, 0, 1);
        e.Softness = Math.Clamp(e.Softness, 0, 1);
        e.Sparkle = Math.Clamp(e.Sparkle, 0, 1);
        e.Angle = Math.Clamp(e.Angle, 0, 345);
    }

    private static void Clean(UsageProfile p, CustomEffect? effect)
    {
        p.Id = new UsageProfile().Id;
        p.Name = Name(p.Name, 20, Loc.T("Profil"));
        if (p.Mode == LightMode.Custom && effect == null || !Effects.Exists(p.Mode)) p.Mode = LightMode.RainbowWave;
        p.CustomId = p.Mode == LightMode.Custom ? effect!.Id : "";
        if (!IsColor(p.Color1)) p.Color1 = "#00AAFF";
        if (!IsColor(p.Color2)) p.Color2 = "#FF008C";
        if (!Enum.IsDefined(p.KeyLayer)) p.KeyLayer = KeyLayer.Off;
        if (!IsColor(p.KeyColor)) p.KeyColor = "#FFFFFF";
        p.KeySpeed = Effects.KeySpeed(p.KeySpeed);
        p.Speed = Math.Clamp(p.Speed, 0.1, 3);
        p.Brightness = Math.Clamp(p.Brightness, 0, 1);
        p.Centers = new();
        p.DeviceLooks = new();
    }

    private static bool IsColor(string? s) => s != null && Regex.IsMatch(s, @"\A#[0-9A-Fa-f]{6}\z");

    private static string Name(string? s, int max, string fallback)
    {
        s = new string((s ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        return s.Length == 0 ? fallback : s.Length > max ? s[..max] : s;
    }
}
