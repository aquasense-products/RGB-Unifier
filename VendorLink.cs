using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace RgbZentrale;

/// <summary>
/// Prüft, ob ein Hersteller-Programm wirklich antwortet. RGB.NET findet Logitech- und SteelSeries-Geräte schon am
/// USB-Anschluss und meldet sie auch dann, wenn G Hub oder SteelSeries GG gar nicht läuft – die Farben gehen dann ins Leere.
/// </summary>
public static class VendorLink
{
    public const string Logitech = "Logitech", SteelSeries = "SteelSeries";

    private static readonly string[] LogitechPrograms = { "lghub", "lghub_agent", "LCore" };   // LCore = altes Logitech Gaming Software
    private static readonly string[] SteelSeriesPrograms = { "SteelSeriesGG", "SteelSeriesEngine", "SteelSeriesEngine3" };

    private static string CorePropsPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "SteelSeries", "SteelSeries Engine 3", "coreProps.json");

    /// <summary>Läuft das Programm der Marke? (Sagt noch nicht, dass es auch antwortet.)</summary>
    public static bool ProgramRuns(string brand) =>
        (brand == Logitech ? LogitechPrograms : SteelSeriesPrograms).Any(IsRunning);

    private static bool IsRunning(string name)
    {
        var found = Process.GetProcessesByName(name);
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
    }

    /// <summary>Lohnt sich ein Verbindungsversuch? Bei Logitech zeigt erst der Versuch selbst, ob G Hub antwortet.</summary>
    public static bool Ready(string brand) => brand == Logitech ? ProgramRuns(brand) : Answers(ReadAddress(CorePropsPath));

    /// <summary>
    /// Adresse, unter der SteelSeries GG Farben annimmt (steht in coreProps.json); null = Datei fehlt oder ist unbrauchbar.
    /// Die Datei kann nach dem Beenden von GG liegen bleiben, darum danach mit <see cref="Answers"/> prüfen.
    /// </summary>
    public static IPEndPoint? ReadAddress(string file)
    {
        try
        {
            if (!File.Exists(file)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            return doc.RootElement.TryGetProperty("address", out var a) && IPEndPoint.TryParse(a.GetString() ?? "", out var address) && address.Port > 0
                ? address : null;
        }
        catch { return null; }   // wird gerade geschrieben o. Ä. – beim nächsten Mal wieder
    }

    public static bool Answers(IPEndPoint? address)
    {
        if (address == null) return false;
        try
        {
            using var client = new TcpClient(address.AddressFamily);
            return client.ConnectAsync(address).Wait(500) && client.Connected;
        }
        catch { return false; }
    }

    /// <summary>Meldung von RGB.NET, wenn G Hub die Anmeldung ablehnt oder nicht läuft (die Geräte werden trotzdem aufgelistet).</summary>
    public static bool IsLogitechInitError(Exception? error) => error?.Message.Contains("Failed to initialize Logitech-SDK") == true;

    /// <summary>Wartezeit bis zum nächsten Versuch: 5, 10, 20, 40, dann immer 60 Sekunden.</summary>
    public static double RetryDelay(int failedTries) => failedTries >= 4 ? 60 : 5 * (1 << Math.Max(0, failedTries));
}
