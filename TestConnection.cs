#if UPDATETEST
using System.IO;
using System.Net;
using System.Net.Sockets;

namespace RgbZentrale;

/// <summary>Nur Testversion, „--verbindung-test datei“: Erkennt die App, ob SteelSeries GG und G Hub wirklich antworten?</summary>
public static class ConnectionTest
{
    public static void Run(string file)
    {
        var lines = new List<string>();
        void Is(string what, bool ok) => lines.Add((ok ? "ok      " : "FALSCH  ") + what);

        string props = Path.GetTempFileName();
        IPEndPoint? Read(string text) { File.WriteAllText(props, text); return VendorLink.ReadAddress(props); }

        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var address = Read($$"""{"address":"127.0.0.1:{{port}}","encryptedAddress":"127.0.0.1:1"}""");
        Is("SteelSeries: Adresse gelesen", address?.Port == port);
        Is("SteelSeries: GG läuft", VendorLink.Answers(address));
        listener.Stop();
        Is("SteelSeries: GG beendet, Datei liegt noch da", !VendorLink.Answers(address));
        Is("SteelSeries: halb geschriebene Datei", Read("""{"addr""") == null);
        Is("SteelSeries: Datei ohne Adresse", Read("{}") == null && Read("""{"address":""}""") == null && Read("""{"address":5}""") == null);
        File.Delete(props);
        Is("SteelSeries: keine Datei", VendorLink.ReadAddress(props) == null && !VendorLink.Answers(null));

        Is("Logitech: abgelehnte Anmeldung erkannt", VendorLink.IsLogitechInitError(new Exception("Failed to initialize Logitech-SDK.")));
        Is("Logitech: andere Fehler nicht verwechselt", !VendorLink.IsLogitechInitError(null) && !VendorLink.IsLogitechInitError(new Exception("Logitech LoadLibrary failed with error code '126'")));
        var check = new VendorLink.AnswerCheck();
        Is("Logitech: nie eine Antwort = nicht neu verbinden", !Enumerable.Range(0, 5).Any(_ => check.Add(false)));
        Is("Logitech: eine fehlende Antwort reicht nicht", !check.Add(true) && !check.Add(false) && !check.Add(true) && !check.Add(false));
        Is("Logitech: zweite fehlende Antwort = verloren", check.Add(false) && check.Yes == 2 && check.No == 8);
        Is("Logitech: kein G Hub da", VendorLink.LogitechProgramId() == "" || VendorLink.ProgramRuns(VendorLink.Logitech));

        Is("Wartezeiten 5, 10, 20, 40, 60, 60", Enumerable.Range(0, 6).Select(VendorLink.RetryDelay).SequenceEqual(new double[] { 5, 10, 20, 40, 60, 60 }));

        File.WriteAllLines(file, lines);
    }
}
#endif
