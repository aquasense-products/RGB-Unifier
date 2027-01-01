using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace RgbZentrale;

public sealed record NewsItem(string Title, string Text);
public sealed record NewsEntry(string Version, NewsItem[] Items);

/// <summary>
/// Was in welcher Version neu ist, für das Fenster nach einem Update. Bei jeder Version mit Neuigkeiten oben einen Eintrag ergänzen,
/// deutsch hier und englisch in English.cs. Ohne Eintrag erscheint kein Fenster.
/// </summary>
public static class News
{
    /// <summary>Letzte Version ohne dieses Fenster: gilt, wenn in den Einstellungen noch keine steht.</summary>
    private const string Before = "1.11.0.6";

    public static readonly NewsEntry[] All =
    {
        new("1.12.2", new NewsItem[]
        {
            new("MSI-Grafikkarten", "Karten ab RTX 40 mit eigenem Licht (GAMING X, GAMING TRIO, SUPRIM) leuchten jetzt mit, ohne MSI Center."),
            new("NZXT-Lüfter", "Lüfter und Leisten von NZXT laufen direkt mit, auch neben NZXT CAM. Pumpe, Drehzahl und Display bleiben bei CAM."),
        }),
        new("1.12.1", new NewsItem[]
        {
            new("Geräte bündeln", "Fasse Lüfter, RAM, Grafikkarte und Mainboard zusammen, dann leuchten sie wie ein Gerät. Die Vorschau zeigt sie als PC-Gehäuse oder im Rahmen."),
            new("Neues Logo", "Rot, Grün und Blau greifen ineinander. Beim Öffnen dreht es sich kurz auf, abschalten kannst du das unter „Einstellungen“ › „Anzeigen“."),
            new("Tempo beim Tippen", "Aufleuchten, Wellen und Funken laufen jetzt so schnell oder langsam, wie du willst."),
            new("Sicherere Updates", "Jede neue Version ist unterschrieben. Passt die Unterschrift nicht, installiert die App sie nicht."),
            new("Weniger im Protokoll", "Für die Discord-Wellen merkt sich die App nur noch, dass eine Meldung kam, nie den Text. Alte Protokolle mit Text sind gelöscht."),
        }),
        new("1.12", new NewsItem[]
        {
            new("Licht beim Tippen", "Tasten leuchten auf, schlagen Wellen oder sprühen Funken, bei jedem Effekt. Idee von RedPanda2507."),
            new("Favoriten abwechseln", "Deine Lieblings-Effekte laufen der Reihe nach, du bestimmst die Zeit. Zu finden unter „Einstellungen“ › „Automatik“."),
            new("Farben aus Covern und Bildern", "Musik-Effekte nehmen auf Wunsch die Farben vom Albumcover, eigene Effekte über „Aus Bild …“ die Farben eines Fotos."),
            new("Zweiter Bildschirm", "Der Effekt „Bildschirm“ spiegelt jetzt jeden Monitor."),
            new("Farbabgleich", "Damit Weiß überall gleich aussieht: Gerät anklicken."),
            new("Feststelltaste und Akku-Warnung", "Zwei neue Schalter unter „Einstellungen“ › „Anzeigen“."),
            new("Startbefehle", "Profil wechseln per Verknüpfung oder Stream Deck, siehe Hilfe."),
            new("ASUS ROG ohne Armoury Crate", "Mainboards und Strix-Tastaturen direkt per USB. Noch ein Versuch, Tester gesucht."),
            new("Logitech und SteelSeries verbinden sich selbst", "Startest du G Hub oder SteelSeries GG erst später, kommen die Geräte ohne Neustart dazu."),
        }),
    };

    /// <summary>Bis zu dieser Version werden Neuigkeiten gezeigt. Eine Probierversion (1.12.0.1) zeigt schon die der kommenden.</summary>
#if PROBE
    public static string Current => All[0].Version;
#else
    public static string Current => Installer.Version;
#endif

    /// <summary>Neues in dieser Version, zum Nachlesen in den Einstellungen. Eine reine Korrektur ohne Eintrag zeigt die Version davor.</summary>
    public static List<NewsEntry> Latest(string current, IEnumerable<NewsEntry>? all = null) =>
        (all ?? All).Where(n => !GitHubProject.IsNewer(n.Version, current)).Take(1).ToList();

    /// <summary>Neues seit der zuletzt gesehenen Version, das Neueste zuerst.</summary>
    public static List<NewsEntry> Since(string seen, string current, IEnumerable<NewsEntry>? all = null) =>
        (all ?? All).Where(n => GitHubProject.IsNewer(n.Version, seen == "" ? Before : seen) && !GitHubProject.IsNewer(n.Version, current)).ToList();
}

/// <summary>Kleines Fenster nach einem Update: was ist neu? Zum Wegklicken.</summary>
public sealed class NewsWindow : Window
{
    public NewsWindow(IReadOnlyList<NewsEntry> news)
    {
        Title = Loc.T("Neu in RGB Unifier");
        TitleBar.Dark(this);
        Width = 480;
        SizeToContent = SizeToContent.Height;
        MaxHeight = Math.Min(720, SystemParameters.WorkArea.Height - 20);   // auch auf kleinen Laptops ganz zu sehen
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Look("Bg");
        Foreground = Look("Text");
        FontFamily = new FontFamily("Segoe UI");

        var list = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
        foreach (var entry in news)
        {
            list.Children.Add(new TextBlock
            {
                Text = Loc.F($"Neu in Version {entry.Version}"), FontSize = 20, FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, list.Children.Count == 0 ? 0 : 12, 0, 14),
            });
            foreach (var item in entry.Items) list.Children.Add(Row(item));
        }

        var close = new Button { Content = Loc.T("Alles klar"), IsDefault = true, IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0), Style = (Style)Application.Current.FindResource("Knopf") };
        close.Click += (_, _) => Close();
        var panel = new DockPanel { Margin = new Thickness(26, 22, 26, 22) };
        DockPanel.SetDock(close, Dock.Bottom);
        panel.Children.Add(close);
        panel.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list });
        Content = new Border { Background = Background, Child = panel };
    }

    private static Brush Look(string key) => (Brush)Application.Current.FindResource(key);

    private static DockPanel Row(NewsItem item)
    {
        var dot = new Ellipse { Width = 7, Height = 7, Fill = Look("Accent"), Margin = new Thickness(0, 6, 12, 0), VerticalAlignment = VerticalAlignment.Top };
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = Loc.T(item.Title), FontSize = 14, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        text.Children.Add(new TextBlock { Text = Loc.T(item.Text), FontSize = 13, TextWrapping = TextWrapping.Wrap, Foreground = Look("Text2"), Margin = new Thickness(0, 2, 0, 0) });
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        row.Children.Add(dot);
        row.Children.Add(text);
        return row;
    }
}

public partial class MainWindow
{
    /// <summary>Nach einem Update einmal zeigen, was neu ist. Erst wenn das Hauptfenster zu sehen ist, also nicht beim stillen Start mit Windows.</summary>
    private void ShowNews()
    {
#if UPDATETEST
        if (Environment.GetEnvironmentVariable("UPDATETEST_NEU") != "1") return;   // die anderen Bilder der Oberfläche bleiben ungestört
#endif
        // erst das Hauptfenster fertig zeichnen; Geräte und Licht starten derweil weiter
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (!IsVisible) return;
            var news = News.Since(_settings.SeenVersion, News.Current);
            if (_settings.SeenVersion == "" || GitHubProject.IsNewer(News.Current, _settings.SeenVersion))
            {
                _settings.SeenVersion = News.Current;   // vor dem Zeigen merken: kommt wirklich nur einmal
                _settings.Save();
            }
            OpenNews(news);
        });
    }

    /// <summary>Einstellungen › Allgemein: dieselbe Nachricht noch einmal.</summary>
    private void News_Click(object sender, RoutedEventArgs e) => OpenNews(News.Latest(News.Current));

    private void OpenNews(List<NewsEntry> news)
    {
        if (news.Count == 0) return;
        var window = new NewsWindow(news) { Owner = this };
#if UPDATETEST
        window.ShowActivated = false;
#endif
        window.ShowDialog();
    }
}
