using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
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

    /// <summary>
    /// Zählt fehlende Antworten. Verloren ist die Verbindung nach zwei hintereinander – aber nur, wenn es vorher schon
    /// einmal eine Antwort gab: Kann eine G-Hub-Version die Frage gar nicht beantworten, würde die App sonst endlos neu verbinden.
    /// </summary>
    public sealed class AnswerCheck
    {
        private int _missed;
        public bool Answered { get; private set; }
        public long Yes { get; private set; }
        public long No { get; private set; }

        /// <summary>true = Verbindung gilt als verloren.</summary>
        public bool Add(bool answer)
        {
            if (answer) { Yes++; Answered = true; _missed = 0; return false; }
            No++;
            return Answered && ++_missed >= 2;
        }
    }

    /// <summary>Meldung von RGB.NET, wenn G Hub die Anmeldung ablehnt oder nicht läuft (die Geräte werden trotzdem aufgelistet).</summary>
    public static bool IsLogitechInitError(Exception? error) => error?.Message.Contains("Failed to initialize Logitech-SDK") == true;

    /// <summary>Welche Kopie von G Hub gerade läuft (Prozess-Nummern), "" = keine. Ändert sich das, ist unsere Anmeldung verloren.</summary>
    public static string LogitechProgramId()
    {
        foreach (string name in new[] { "lghub_agent", "LCore" })
        {
            var found = Process.GetProcessesByName(name);
            string id = string.Join(",", found.Select(p => p.Id).Order());
            foreach (var p in found) p.Dispose();
            if (id != "") return id;
        }
        return "";
    }

    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)]
    private delegate bool SdkVersionFn(ref int major, ref int minor, ref int build);

    /// <summary>
    /// Fragt die Logitech-Schnittstelle nach ihrer Version: ändert nichts am Licht. RGB.NET wirft ihre Antworten auf die Farben weg.
    /// „Ja“ heißt nicht sicher, dass die Farben auch auf der Tastatur ankommen. Nur aufrufen, solange die DLL geladen bleibt.
    /// </summary>
    public static bool LogitechAnswers()
    {
        IntPtr dll = GetModuleHandle("LogitechLedEnginesWrapper.dll");
        if (dll == IntPtr.Zero || !NativeLibrary.TryGetExport(dll, "LogiLedGetSdkVersion", out var address)) return false;
        int major = 0, minor = 0, build = 0;
        return Marshal.GetDelegateForFunctionPointer<SdkVersionFn>(address)(ref major, ref minor, ref build);
    }

    /// <summary>Wartezeit bis zum nächsten Versuch: 5, 10, 20, 40, dann immer 60 Sekunden.</summary>
    public static double RetryDelay(int failedTries) => failedTries >= 4 ? 60 : 5 * (1 << Math.Max(0, failedTries));
}
