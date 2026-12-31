#if UPDATETEST
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace RgbZentrale;

/// <summary>Nur Testversion: Unterschrift und beide Adressen der Updates, mit einem kleinen eigenen Server statt GitHub.</summary>
public static class SignatureTest
{
    public static async Task Run(string file)
    {
        var lines = new List<string>();
        void Is(string what, bool ok) => lines.Add((ok ? "ok      " : "FALSCH  ") + what);
        const string server = "http://localhost:47811";
        Environment.SetEnvironmentVariable("UPDATETEST_SERVER", server);   // vor dem ersten Zugriff auf GitHubProject
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var stranger = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        byte[] exe = RandomNumberGenerator.GetBytes(300_000);
        string hash = Convert.ToHexString(SHA256.HashData(exe)).ToLowerInvariant();
        string repo = GitHubProject.Repo, tag = "v1.12.2";
        string? signature = null;
        int exeLoads = 0;
        byte[] served = exe;

        using var http = new HttpListener();
        http.Prefixes.Add(server + "/");
        http.Start();
        _ = Task.Run(async () =>
        {
            while (http.IsListening)
            {
                HttpListenerContext c;
                try { c = await http.GetContextAsync(); } catch { return; }
                string path = c.Request.Url!.AbsolutePath;
                byte[] body = Array.Empty<byte>();
                string at = $"{server}/{repo}/releases/download/{tag}/";
                if (path == $"/repos/{GitHubProject.Repo}/releases/latest" && repo != GitHubProject.Repo) c.Response.Redirect(server + "/repositories/1/releases/latest");   // wie GitHub nach einem Umzug
                else if (path.EndsWith("/releases/latest"))
                    body = Encoding.UTF8.GetBytes("{\"tag_name\":\"" + tag + "\",\"body\":\"\",\"assets\":[" +
                        (signature == null ? "" : "{\"name\":\"" + UpdateSignature.FileName + "\",\"size\":88,\"browser_download_url\":\"" + at + UpdateSignature.FileName + "\"},") +
                        "{\"name\":\"RGB.Unifier.exe\",\"size\":" + exe.Length + ",\"digest\":\"sha256:" + hash + "\",\"browser_download_url\":\"" + at + "RGB.Unifier.exe\"}]}");
                else if (path.EndsWith(".sig")) body = Encoding.ASCII.GetBytes(signature ?? "");
                else if (path.EndsWith(".exe")) { exeLoads++; body = served; }
                else c.Response.StatusCode = 404;
                try { c.Response.ContentLength64 = body.Length; await c.Response.OutputStream.WriteAsync(body); c.Response.Close(); } catch { }
            }
        });

        async Task<string> Try()
        {
            exeLoads = 0;
            try
            {
                var u = await GitHubProject.CheckAsync("1.12.1");
                if (u == null) return "nichts Neues";
                string path = await GitHubProject.DownloadAsync(u, _ => { }, default);
                return File.ReadAllBytes(path).AsSpan().SequenceEqual(exe) ? "geladen" : "andere Datei";
            }
            catch (Exception ex) { return ex is InvalidDataException ? "abgelehnt" : ex.ToString(); }
        }

        GitHubProject.PublicKey = key.ExportSubjectPublicKeyInfoPem();
        string good = UpdateSignature.Sign(key, "1.12.2", exe.Length, hash);
        signature = good + "\n"; string got = await Try();
        Is("gültige Unterschrift: geladen (" + got + ")", got == "geladen");
        repo = GitHubProject.NextRepo; got = await Try();
        Is("nach dem Umzug zu rgbunifierapp: geladen (" + got + ")", got == "geladen");
        repo = "fremd/RGB-Unifier"; got = await Try();
        Is("fremdes Projekt: abgelehnt, nichts geladen (" + got + ")", got == "abgelehnt" && exeLoads == 0);
        repo = GitHubProject.Repo;
        signature = null; got = await Try();
        Is("ohne Unterschrift: abgelehnt, nichts geladen (" + got + ")", got == "abgelehnt" && exeLoads == 0);
        foreach (var (what, sig) in new[]
        {
            ("Unterschrift mit fremdem Schlüssel", UpdateSignature.Sign(stranger, "1.12.2", exe.Length, hash)),
            ("Unterschrift einer anderen Version", UpdateSignature.Sign(key, "1.12.1", exe.Length, hash)),
            ("Unterschrift einer anderen Datei", UpdateSignature.Sign(key, "1.12.2", exe.Length, new string('0', 64))),
            ("Unterschrift einer anderen Größe", UpdateSignature.Sign(key, "1.12.2", exe.Length + 1, hash)),
            ("leere Datei", ""), ("Unsinn", "das ist keine Unterschrift"), ("viel zu lang", good + new string('A', 5000)),
        })
        {
            signature = sig; got = await Try();
            Is($"{what}: abgelehnt, nichts geladen ({got})", got == "abgelehnt" && exeLoads == 0);
        }
        signature = good; served = RandomNumberGenerator.GetBytes(exe.Length); got = await Try();
        Is("Datei unterwegs vertauscht: abgelehnt (" + got + ")", got == "abgelehnt");
        served = exe;
        GitHubProject.PublicKey = ""; got = await Try();
        Is("Probierversion ohne Schlüssel: abgelehnt, nichts geladen (" + got + ")", got == "abgelehnt" && exeLoads == 0);
        http.Stop();
        File.WriteAllLines(file, lines);
    }
}

/// <summary>Nur Testversion: Startanimation, neues Logo, Discord-Protokoll.</summary>
public partial class MainWindow
{
    private List<(string, Action)> V1121Steps(string dir)
    {
        void Is(string what, bool ok) => File.AppendAllText(Path.Combine(dir, "v1121.txt"), (ok ? "ok      " : "FALSCH  ") + what + "\n");
        int done = 0;
        var watch = new System.Diagnostics.Stopwatch();
        double took = 0;
        void Play() { done = 0; watch.Restart(); PlayStartLogo(() => { done++; took = watch.Elapsed.TotalSeconds; }); }
        Grid? Cover() => Root.Children.OfType<Grid>().FirstOrDefault(g => Panel.GetZIndex(g) == 1000);
        void Shots()
        {
            // eine zweite Uhr macht Bilder von der laufenden Bewegung
            int n = 0;
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
            t.Tick += (_, _) => { if (Cover() == null || n > 14) { t.Stop(); return; } SavePng(Root, (int)Root.ActualWidth, (int)Root.ActualHeight, Path.Combine(dir, $"start{n++:00}_{watch.ElapsedMilliseconds}.png"), 0.4); };
            t.Start();
        }
        return new()
        {
            ("s01-kopf", () =>
            {
                Is("beim Bildertest keine Startanimation", Cover() == null);
                Is("Vorgabe ist an", _settings.StartAnimation && StartLogoCheck.IsChecked == true);
                SavePng(new StartLogo { Background = null }.Also(l => { l.Measure(new Size(512, 512)); l.Arrange(new Rect(0, 0, 512, 512)); }), 512, 512, Path.Combine(dir, "logo-form.png"), 1);
            }),
            ("s02-dreht", () => { Play(); Is("Logo liegt über allem", Cover() != null); }),
            ("s03-fertig", () => { Is($"weg nach {took:0.00} s, genau einmal gemeldet", done == 1 && took < 1.1 && Cover() == null); }),
            ("s04-klick", () =>
            {
                Play();
                Cover()!.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = PreviewMouseDownEvent });
                Is($"Klick überspringt sofort ({took:0.00} s)", done == 1 && took < 0.2 && !Cover()!.IsHitTestVisible);
            }),
            ("s05-nach-klick", () => { Is("danach alles frei, nicht doppelt", done == 1 && Cover() == null); Play(); Shots(); }),
            ("s06-bilder", () => { ShowSettings(true); TabDisplay.IsChecked = true; }),
            ("s07-schalter", () =>
            {
                StartLogoCheck.IsChecked = false;
                SaveSettings();
                Is("aus: gespeichert und keine Animation", !Settings.Load().StartAnimation && !WantsStartLogo);
                StartLogoCheck.IsChecked = true; SaveSettings();
                Is("an: Animation beim Öffnen", Settings.Load().StartAnimation && WantsStartLogo == !_calm);
            }),
            ("s08-discord", () =>
            {
                string log = Path.Combine(dir, "discord-alt.log");
                File.WriteAllText(log, "2026-12-30 20:00:00 | Meldung | Windows-Meldung: Lena Bis gleich!\n");
                DiscordCallWatcher.ForgetOldTexts(log);
                Is("altes Protokoll mit Text ist weg", !File.Exists(log));
                File.WriteAllText(log, "2026-12-31 20:00:00 | Meldung | Windows-Meldung, kein Anruf\n");
                DiscordCallWatcher.ForgetOldTexts(log);
                Is("neues Protokoll bleibt", File.Exists(log));
            }),
        };
    }
}

internal static class TestTools { public static T Also<T>(this T x, Action<T> what) { what(x); return x; } }
#endif
