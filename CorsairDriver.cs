using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RgbZentrale;

/// <summary>
/// Die Treiber-DLL von Corsair (iCUE SDK). Corsairs Lizenz erlaubt die Nutzung, aber nicht das Weitergeben –
/// darum steckt sie nicht in der App. Wer Corsair-Geräte hat, lädt sie auf Knopfdruck direkt bei Corsair.
/// </summary>
public static class CorsairDriver
{
    public const string FileName = "iCUESDK.x64_2019.dll";
    public const string Url = "https://github.com/CorsairOfficial/cue-sdk/releases/download/v4.0.84/iCUESDK_4.0.84.zip";
    public const string LicenseUrl = "https://corsairofficial.github.io/cue-sdk/";
    private const string Entry = "iCUESDK/redist/x64/" + FileName;
    private const string ZipSha256 = "eb4414cf505145f3e507dc839ad587bf7ca684d64be3d9a834f416a136736d5d";
    private const int MaxSize = 5_000_000;

    /// <summary>Eigener Ordner für Geladenes; beim Deinstallieren mit „Einstellungen entfernen“ verschwindet er mit.</summary>
    public static string Folder =>
#if UPDATETEST
        Path.Combine(Environment.GetEnvironmentVariable("UPDATETEST_DIR") ?? Path.GetTempPath(), "geladen");
#else
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RGB Unifier", "x64");
#endif

    /// <summary>Pfad der DLL oder null. Ältere Versionen haben sie neben die exe gelegt – die gilt weiter.</summary>
    public static string? Find() =>
        new[] { Path.Combine(NativeFiles.Dir, FileName), Path.Combine(Folder, FileName) }.FirstOrDefault(File.Exists);

    /// <summary>Lädt das Paket von Corsair, prüft es und legt nur die DLL ab.</summary>
    public static async Task DownloadAsync(CancellationToken stop)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60), MaxResponseContentBufferSize = MaxSize };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("RGB-Unifier");
        byte[] zip = await http.GetByteArrayAsync(Url, stop);
        Save(zip);
    }

    /// <summary>Nur genau das bekannte Paket annehmen – alles andere wird abgelehnt.</summary>
    public static void Save(byte[] zip)
    {
        if (!Convert.ToHexString(SHA256.HashData(zip)).Equals(ZipSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(Loc.T("Die Datei kam nicht vollständig an."));
        using var archive = new ZipArchive(new MemoryStream(zip));
        var entry = archive.GetEntry(Entry) ?? throw new InvalidDataException(Loc.T("Die Datei kam nicht vollständig an."));
        Directory.CreateDirectory(Folder);
        string path = Path.Combine(Folder, FileName), part = path + ".teil";
        entry.ExtractToFile(part, overwrite: true);
        File.Move(part, path, overwrite: true);
    }
}

/// <summary>Erklärt den Corsair-Treiber und lädt ihn. DialogResult true = geladen, die App soll neu starten.</summary>
public sealed class CorsairDriverWindow : Window
{
    internal readonly Button Go;
    internal readonly TextBlock State;
    private readonly CancellationTokenSource _stop = new();

    public CorsairDriverWindow()
    {
        Title = Loc.T("Corsair-Treiber laden");
        TitleBar.Dark(this);
        Width = 480;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)Application.Current.FindResource("Bg");
        Foreground = (Brush)Application.Current.FindResource("Text");
        FontFamily = new FontFamily("Segoe UI");

        var panel = new StackPanel { Margin = new Thickness(26, 22, 26, 22) };
        panel.Children.Add(new TextBlock { Text = Title, FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) });
        panel.Children.Add(Gk61LightWindow.Hint(Loc.T("Für Corsair-Geräte braucht RGB Unifier eine kleine Datei von Corsair (350 KB). Sie wird direkt von Corsairs GitHub-Seite geladen und geprüft. Das ist nur einmal nötig.")));
        panel.Children.Add(Gk61LightWindow.Hint(Loc.T("Für die Datei gilt die Lizenz von Corsair. Mit „Laden“ stimmst du ihr zu. Danach startet die App kurz neu.")));
        var license = new Button { Content = Loc.T("Lizenz von Corsair") + "  ↗", ToolTip = CorsairDriver.LicenseUrl, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 10), Style = (Style)Application.Current.FindResource("KnopfKlein") };
        license.Click += (_, _) => { try { GitHubProject.Open(CorsairDriver.LicenseUrl); } catch { } };
        panel.Children.Add(license);
        State = Gk61LightWindow.Hint("");
        panel.Children.Add(State);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 4, 0, 0) };
        var cancel = new Button { Content = Loc.T("Abbrechen"), IsCancel = true, Style = (Style)Application.Current.FindResource("KnopfLeise"), Margin = new Thickness(0, 0, 10, 0) };
        Go = new Button { Content = Loc.T("Laden"), Style = (Style)Application.Current.FindResource("Knopf") };
        Go.Click += async (_, _) => await Load();
        buttons.Children.Add(cancel);
        buttons.Children.Add(Go);
        panel.Children.Add(buttons);
        Content = new Border { Background = Background, Child = panel };
        Closed += (_, _) => _stop.Cancel();
    }

    private async Task Load()
    {
        Go.IsEnabled = false;
        State.Text = Loc.T("Lädt …");
        try
        {
            await CorsairDriver.DownloadAsync(_stop.Token);
            DialogResult = true;
        }
        catch (Exception) when (_stop.IsCancellationRequested) { }   // Fenster ist schon zu
        catch (Exception ex)
        {
            DiagLog.Add("Corsair-Treiber", ex);
            State.Text = Loc.T("Laden ging nicht: ") + (ex is InvalidDataException or UnauthorizedAccessException ? ex.Message : Loc.T("keine Verbindung zu GitHub."));
            Go.IsEnabled = true;
        }
    }
}
