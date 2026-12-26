using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RgbZentrale;

/// <summary>
/// Fehlerbericht als kurzer Text fürs Feedback: „RGBF1-“ + gepackter Bericht. Das Feedback ist öffentlich, deshalb kommt
/// nur die bereinigte Fassung hinein. Lesen: tools\Fehlercode-lesen.ps1
/// </summary>
public static class ErrorCode
{
    public const string Prefix = "RGBF1-";
    private const int MaxText = 200_000;

    public static string Create(string report)
    {
        using var ms = new MemoryStream();
        using (var z = new DeflateStream(ms, CompressionLevel.SmallestSize)) z.Write(Encoding.UTF8.GetBytes(report));
        return Prefix + Convert.ToBase64String(ms.ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    /// <summary>null = kein gültiger Code. Davor und danach darf anderer Text stehen.</summary>
    public static string? Read(string text)
    {
        try
        {
            var m = Regex.Match(text, Prefix + "([A-Za-z0-9_-]+)");
            if (!m.Success) return null;
            string b64 = m.Groups[1].Value.Replace('-', '+').Replace('_', '/');
            b64 += new string('=', (4 - b64.Length % 4) % 4);
            using var z = new DeflateStream(new MemoryStream(Convert.FromBase64String(b64)), CompressionMode.Decompress);
            var buffer = new byte[MaxText + 1];
            int n = z.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            return n is 0 or > MaxText ? null : Encoding.UTF8.GetString(buffer, 0, n);
        }
        catch { return null; }
    }
}

/// <summary>Nimmt alles heraus, was auf eine Person oder einen PC schließen lässt. Fehlermeldungen von Windows enthalten z. B. gern Ordnerpfade.</summary>
public static class Privacy
{
    public static string Clean(string text) => Clean(text, Environment.UserName, Environment.MachineName, Environment.UserDomainName);

    public static string Clean(string text, params string[] names)
    {
        // Reihenfolge: erst ganze Pfade und Adressen, dann einzelne Namen
        text = Regex.Replace(text, @"\\\\[?.]\\[^\s'""]+", "<Gerätepfad>");                                        // enthält oft Seriennummern
        text = Regex.Replace(text, @"(?<![A-Za-z])[A-Za-z]:[\\/][^\r\n'""<>|*?:]*[\\/]([^\\/\r\n'""<>|*?:]*)", "<Ordner>\\$1");   // nur der Dateiname bleibt
        text = Regex.Replace(text, @"\\\\[^\s\\]+\\[^\s'""]+", "<Netzwerkpfad>");
        text = Regex.Replace(text, @"[\w.+-]+@[\w-]+(\.[\w-]+)+", "<E-Mail>");
        text = Regex.Replace(text, @"\bS-1-\d+(-\d+)+\b", "<Konto>");
        text = Regex.Replace(text, @"\b[0-9A-Fa-f]{2}([:-][0-9A-Fa-f]{2}){5}\b", "<Adresse>");
        text = Regex.Replace(text, @"(?<![\d.])((25[0-5]|2[0-4]\d|1?\d?\d)\.){3}(25[0-5]|2[0-4]\d|1?\d?\d)(?![\d.])", m => m.Value == Installer.Version ? m.Value : "<IP>");   // „1.11.0.1“ ist die App selbst
        foreach (var name in names.Where(n => n.Length >= 3).Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(n => n.Length))
            text = Regex.Replace(text, $@"(?<!\w){Regex.Escape(name)}(?!\w)", "<Name>", RegexOptions.IgnoreCase);
        return text;
    }
}

/// <summary>Zeigt vor dem Abschicken Wort für Wort, was im Fehlercode steckt.</summary>
public sealed class ErrorCodeWindow(string report)
    : TextWindow(Loc.T("Inhalt des Fehlercodes"), Loc.T("Genau dieser Text steckt im Code, mehr nicht. Namen, Ordner und Adressen sind entfernt."), report);

/// <summary>Verwendete Software und ihre Lizenzen (Lizenzen.txt, in der exe eingebettet).</summary>
public sealed class LicenseWindow()
    : TextWindow(Loc.T("Verwendete Software"), Loc.T("Diese Bausteine stecken in RGB Unifier. Darunter stehen ihre Lizenzen im Original."), Load())
{
    private static string Load()
    {
        using var stream = typeof(LicenseWindow).Assembly.GetManifestResourceStream("Lizenzen.txt")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}

/// <summary>Fenster mit Überschrift, kurzem Hinweis und einem langen Text zum Lesen und Kopieren.</summary>
public abstract class TextWindow : Window
{
    protected TextWindow(string title, string hint, string text)
    {
        Title = title;
        TitleBar.Dark(this);
        Width = 720; Height = 560; MinWidth = 420; MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = (Brush)Application.Current.FindResource("Bg");
        Foreground = (Brush)Application.Current.FindResource("Text");
        FontFamily = new FontFamily("Segoe UI");

        var panel = new DockPanel { Margin = new Thickness(26, 22, 26, 22) };
        void Top(UIElement e) { DockPanel.SetDock(e, Dock.Top); panel.Children.Add(e); }
        Top(new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) });
        Top(Gk61LightWindow.Hint(hint));
        var close = new Button { Content = Loc.T("Schließen"), IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0), Style = (Style)Application.Current.FindResource("KnopfLeise") };
        close.Click += (_, _) => Close();
        DockPanel.SetDock(close, Dock.Bottom);
        panel.Children.Add(close);
        panel.Children.Add(new TextBox
        {
            Text = text, IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas"), FontSize = 12,
            VerticalContentAlignment = VerticalAlignment.Top, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        });
        Content = new Border { Background = Background, Child = panel };
    }
}
