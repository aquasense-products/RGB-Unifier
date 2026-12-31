using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace RgbZentrale;

/// <summary>Eine neuere Version auf GitHub.</summary>
public sealed record UpdateInfo(string Version, string Notes, string DownloadUrl, long Size, string Sha256, string SignatureUrl = "");

/// <summary>Ein Eintrag der öffentlichen Feedback-Liste.</summary>
public sealed record FeedbackItem(string Title, string Text, string Url, DateTime Date, bool Done, int Comments);

/// <summary>
/// Spricht mit dem öffentlichen GitHub-Projekt: neue Versionen suchen und laden, Feedback anzeigen.
/// Es werden keine Daten über den Nutzer oder den PC geschickt.
/// </summary>
public static class GitHubProject
{
    public const string Repo = "aquasense-products/RGB-Unifier";
    /// <summary>Dorthin zieht das Projekt um. GitHub leitet Anfragen von der alten Adresse weiter, die Antworten nennen dann die neue.</summary>
    public const string NextRepo = "rgbunifierapp/RGB-Unifier";
#if UPDATETEST
    // Testversion: kleiner eigener Server statt GitHub
    private static readonly string? TestServer = Environment.GetEnvironmentVariable("UPDATETEST_SERVER");
    private static readonly string Host = TestServer ?? "https://github.com";
    public static readonly string Page = Host + "/" + Repo;
    /// <summary>Test: eigener Schlüssel statt des echten.</summary>
    public static string PublicKey = Environment.GetEnvironmentVariable("UPDATETEST_KEY") ?? "";
    private static readonly string Api = (TestServer ?? "https://api.github.com") + "/repos/" + Repo;
#else
    private const string Host = "https://github.com";
    public const string Page = Host + "/" + Repo;
    private static readonly string PublicKey = ReadPublicKey();
    private const string Api = "https://api.github.com/repos/" + Repo;
#endif
    public const string FeedbackPrefix = "[Feedback]";

    /// <summary>Öffentlicher Schlüssel aus update-schluessel.pem, beim Bauen eingebettet. Leer = Probierversion ohne Schlüssel, die lädt keine Updates.</summary>
    private static string ReadPublicKey()
    {
        using var s = typeof(GitHubProject).Assembly.GetManifestResourceStream("update-schluessel.pem");
        if (s == null) return "";
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }

    /// <summary>Gehört die Adresse zu unserem Projekt, am alten oder am neuen Ort?</summary>
    private static bool IsOurs(string url, string path) =>
        new[] { Repo, NextRepo }.Any(r => url.StartsWith($"{Host}/{r}/{path}/", StringComparison.OrdinalIgnoreCase)) && !url.Contains("..") && !url.Contains('\\') && !url.Contains('%');

    private static readonly HttpClient Http = Create();

    private static HttpClient Create()
    {
        var c = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("RGB-Unifier");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return c;
    }

    private static async Task<JsonDocument> Get(string path)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var answer = await Http.GetAsync($"{Api}/{path}", stop.Token);
        if (answer.StatusCode is System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.TooManyRequests)
            throw new IOException(Loc.T("GitHub lässt gerade keine weiteren Anfragen zu – in einer Stunde nochmal versuchen."));
        answer.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await answer.Content.ReadAsStringAsync(stop.Token));
    }

    /// <summary>Neuere Version suchen. null = du hast schon die neueste.</summary>
    public static async Task<UpdateInfo?> CheckAsync(string current)
    {
        using var doc = await Get("releases/latest");
        var root = doc.RootElement;
        string version = root.GetProperty("tag_name").GetString()!.TrimStart('v', 'V');
        if (!IsNewer(version, current)) return null;
        var assets = root.GetProperty("assets").EnumerateArray().ToList();
        string signature = assets.Where(a => a.GetProperty("name").GetString()!.EndsWith(UpdateSignature.Extension, StringComparison.OrdinalIgnoreCase))
            .Select(a => a.GetProperty("browser_download_url").GetString()!).FirstOrDefault() ?? "";
        foreach (var a in assets)
        {
            if (!a.GetProperty("name").GetString()!.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
            string digest = a.TryGetProperty("digest", out var d) ? d.GetString() ?? "" : "";
            return new UpdateInfo(version, root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "",
                a.GetProperty("browser_download_url").GetString()!, a.GetProperty("size").GetInt64(),
                digest.StartsWith("sha256:") ? digest[7..] : "", signature);
        }
        return null;   // Version ohne exe (z. B. noch beim Hochladen) – beim nächsten Mal
    }

    public static bool IsNewer(string candidate, string current) =>
        Version.TryParse(Pad(candidate), out var a) && Version.TryParse(Pad(current), out var b) && a > b;

    // "1.7" und "1.7.0" sind dieselbe Version
    private static string Pad(string v)
    {
        var parts = v.Trim().Split('.').ToList();
        while (parts.Count < 3) parts.Add("0");
        return string.Join('.', parts);
    }

    /// <summary>Lädt die neue exe und prüft Unterschrift, Größe und Prüfsumme. Ergebnis: Pfad der fertigen Datei.</summary>
    public static async Task<string> DownloadAsync(UpdateInfo update, Action<double> progress, CancellationToken stop)
    {
        // nur vom eigenen Projekt laden, und nur, wenn GitHub eine Prüfsumme dazu nennt
        if (!IsOurs(update.DownloadUrl, "releases/download"))
            throw new InvalidDataException(Loc.T("Unerwartete Download-Adresse."));
        if (update.Sha256.Length != 64) throw new InvalidDataException(Loc.T("GitHub nennt keine Prüfsumme für diese Datei."));
        await CheckSignature(update, stop);   // vor dem großen Download: ohne gültige Unterschrift gar nicht erst laden

        string dir = Path.Combine(Path.GetTempPath(), "RGB Unifier Update");
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "RGB Unifier.exe"), part = path + ".teil";
        using (var answer = await Http.GetAsync(update.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, stop))
        {
            answer.EnsureSuccessStatusCode();
            await using var from = await answer.Content.ReadAsStreamAsync(stop);
            await using var to = File.Create(part);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[1 << 17];
            long done = 0;
            while (true)
            {
                // hängt die Leitung länger als 30 s, abbrechen statt ewig warten
                using var stall = CancellationTokenSource.CreateLinkedTokenSource(stop);
                stall.CancelAfter(TimeSpan.FromSeconds(30));
                int n = await from.ReadAsync(buffer, stall.Token);
                if (n == 0) break;
                hash.AppendData(buffer, 0, n);
                await to.WriteAsync(buffer.AsMemory(0, n), stop);
                done += n;
                progress(update.Size > 0 ? Math.Min(1, done / (double)update.Size) : 0);
            }
            if (done != update.Size || !Convert.ToHexString(hash.GetHashAndReset()).Equals(update.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(Loc.T("Die Datei kam nicht vollständig an."));
        }
        File.Move(part, path, overwrite: true);
        return path;
    }

    private static async Task CheckSignature(UpdateInfo update, CancellationToken stop)
    {
        if (PublicKey == "") throw new InvalidDataException(Loc.T("Diese Probierversion lädt keine Updates. Bitte die neue Version von der Projektseite laden."));
        if (update.SignatureUrl == "") throw new InvalidDataException(Loc.T("Bei dieser Version fehlt die Unterschrift. Sie wird deshalb nicht installiert."));
        if (!IsOurs(update.SignatureUrl, "releases/download")) throw new InvalidDataException(Loc.T("Unerwartete Download-Adresse."));
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        using var answer = await Http.GetAsync(update.SignatureUrl, HttpCompletionOption.ResponseHeadersRead, limit.Token);
        answer.EnsureSuccessStatusCode();
        await using var from = await answer.Content.ReadAsStreamAsync(limit.Token);
        var buffer = new byte[UpdateSignature.MaxLength + 1];
        int n = await from.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, limit.Token);
        if (!UpdateSignature.Check(PublicKey, System.Text.Encoding.ASCII.GetString(buffer, 0, n), update.Version, update.Size, update.Sha256))
            throw new InvalidDataException(Loc.T("Die Unterschrift dieser Version stimmt nicht. Sie wird deshalb nicht installiert."));
    }

    /// <summary>Alle Rückmeldungen (öffentlich lesbar, neueste zuerst).</summary>
    public static async Task<List<FeedbackItem>> FeedbackAsync()
    {
        using var doc = await Get("issues?state=all&per_page=50");
        var list = new List<FeedbackItem>();
        foreach (var i in doc.RootElement.EnumerateArray())
        {
            string title = i.GetProperty("title").GetString() ?? "";
            if (i.TryGetProperty("pull_request", out _) || !title.StartsWith(FeedbackPrefix, StringComparison.OrdinalIgnoreCase)) continue;
            string url = i.GetProperty("html_url").GetString() ?? "";
            if (!IsOurs(url, "issues")) continue;
            list.Add(new FeedbackItem(title[FeedbackPrefix.Length..].Trim(), i.GetProperty("body").GetString() ?? "", url,
                i.GetProperty("created_at").GetDateTime().ToLocalTime(), i.GetProperty("state").GetString() == "closed", i.GetProperty("comments").GetInt32()));
        }
        return list;
    }

    /// <summary>Adresse, unter der GitHub das fertig ausgefüllte Formular zeigt. Abschicken tut es der Nutzer dort selbst.</summary>
    public static string FeedbackUrl(string title, string body) =>
        $"{Page}/issues/new?title={Uri.EscapeDataString($"{FeedbackPrefix} {title}")}&body={Uri.EscapeDataString(body)}";

    public static void Open(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
}
