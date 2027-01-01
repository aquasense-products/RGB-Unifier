#if UPDATETEST
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace RgbZentrale;

/// <summary>Nur Testversion: Fenster „Neu in …“ nach einem Update. Braucht UPDATETEST_NEU=1 und eine settings.json ohne SeenVersion.</summary>
public partial class MainWindow
{
    private List<(string, Action)> NewsSteps(string dir)
    {
        void Is(string what, bool ok) => File.AppendAllText(Path.Combine(dir, "neu.txt"), (ok ? "ok      " : "FALSCH  ") + what + "\n");
        NewsWindow? Open() => OwnedWindows.OfType<NewsWindow>().SingleOrDefault();
        static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
        {
            foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            {
                if (child is T hit) yield return hit;
                foreach (var deeper in Find<T>(child)) yield return deeper;
            }
        }
        static NewsEntry Entry(string v) => new(v, new[] { new NewsItem("Titel " + v, "Text") });
        var three = new[] { Entry("1.13"), Entry("1.12.1"), Entry("1.12") };
        string Which(string seen, string current) => string.Join(" ", News.Since(seen, current, three).Select(n => n.Version));

        return new()
        {
            ("neu1-auswahl", () =>
            {
                Is("von 1.11.0.6 (kennt das Fenster nicht) auf 1.12.0", Which("", "1.12.0") == "1.12");
                Is("Zwischenversion mit Korrektur zeigt trotzdem 1.12", Which("", "1.12.0.1") == "1.12");
                Is("schon gesehen: nichts", Which("1.12.0", "1.12.0") == "");
                Is("nur das Neue", Which("1.12.0", "1.12.1") == "1.12.1");
                Is("übersprungene Versionen kommen mit", Which("1.12.0", "1.13") == "1.13 1.12.1");
                Is("ältere Version gestartet: nichts", Which("1.13", "1.12.0") == "");
                Is("Texte für diese Version sind da", News.All.Any(n => !GitHubProject.IsNewer(n.Version, News.Current) && !GitHubProject.IsNewer(News.Current, n.Version)));
                var texts = News.All.SelectMany(n => n.Items).SelectMany(i => new[] { i.Title, i.Text }).ToList();
                Is("alle Texte übersetzt", texts.Count > 0 && (!Loc.English || texts.All(t => Loc.T(t) != t)));
            }),
            ("neu2-von-selbst", () =>
            {
                Is("Fenster geht nach dem Update von selbst auf", Open() != null);
                Is("Oberfläche läuft dahinter weiter", IsLoaded && _rendering);
                Is("gemerkt und gespeichert", _settings.SeenVersion == News.Current && Settings.Load().SeenVersion == News.Current);
                if (Open() is not { } w) return;
                w.UpdateLayout();
                var content = (FrameworkElement)w.Content;
                SavePng(content, (int)Math.Ceiling(content.ActualWidth), (int)Math.Ceiling(content.ActualHeight), Path.Combine(dir, "fenster.png"));
                Is("eine oder zwei Versionen passen ohne Scrollen", News.Since("", News.Current).Count > 2 || Find<ScrollViewer>(content).All(s => s.ScrollableHeight == 0));
                var button = Find<Button>(content).SingleOrDefault();
                Is("Enter und Esc schließen", button is { IsDefault: true, IsCancel: true });
                button?.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            }),
            ("neu3-weg", () => { Is("weggeklickt", Open() == null); ShowNews(); }),
            ("neu4-nicht-nochmal", () =>
            {
                Is("kommt nicht nochmal", Open() == null);
                var old = Settings.FromBackup("{\"UsageProfiles\":[{\"Name\":\"Alt\"}]}")!;
                PrepareReplace(old);
                _replaceWith = null;
                Is("alte Sicherung laden zeigt es nicht erneut", old.SeenVersion == News.Current);
                string? file = Environment.GetEnvironmentVariable("UPDATETEST_SETTINGS");
                Environment.SetEnvironmentVariable("UPDATETEST_SETTINGS", Path.Combine(dir, "gibt-es-nicht.json"));
                Is("Neuinstallation: kein Fenster", Settings.Load().SeenVersion == News.Current);
                Environment.SetEnvironmentVariable("UPDATETEST_SETTINGS", file);
            }),
            ("neu6-einstellungen", () =>
            {
                Is("Nachlesen: die Meldung dieser Version", string.Join(" ", News.Latest("1.12.1", three).Select(n => n.Version)) == "1.12.1");
                Is("Nachlesen: Korrektur ohne Eintrag zeigt die davor", string.Join(" ", News.Latest("1.12.2", three).Select(n => n.Version)) == "1.12.1");
                ShowSettings(true); TabGeneral.IsChecked = true;
                Is("Knopf unter Allgemein", Find<Button>(PageGeneral).Contains(NewsButton) && PageGeneral.Visibility == Visibility.Visible);
                Is("Startanimation unter Anzeigen", Find<CheckBox>(PageDisplay).Contains(StartLogoCheck) && !Find<CheckBox>(PageGeneral).Contains(StartLogoCheck));
                Dispatcher.BeginInvoke(() => NewsButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)));
            }),
            ("neu7-nochmal-offen", () =>
            {
                Is("Knopf öffnet die Meldung, obwohl schon gesehen", Open() != null && _settings.SeenVersion == News.Current);
                if (Open() is not { } w) return;
                w.UpdateLayout();
                var content = (FrameworkElement)w.Content;
                SavePng(content, (int)Math.Ceiling(content.ActualWidth), (int)Math.Ceiling(content.ActualHeight), Path.Combine(dir, "fenster-nochmal.png"));
                Is("dieselbe Meldung wie nach dem Update", Find<TextBlock>(content).Any(t => t.Text == Loc.F($"Neu in Version {News.All[0].Version}")) && Find<TextBlock>(content).Any(t => t.Text == Loc.T(News.All[0].Items[0].Title)));
                Find<Button>(content).Single().RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            }),
            ("neu8-anzeigen", () => { Is("wieder zu", Open() == null); TabDisplay.IsChecked = true; }),
            ("neu9-anzeigen-unten", () => SettingsScroll.ScrollToEnd()),
            ("neu5-lange-liste", () =>
            {
                var many = Enumerable.Range(0, 9).Select(n => new NewsEntry($"1.{n}", News.All.Length > 0 ? News.All[0].Items : Array.Empty<NewsItem>())).ToList();
                var w = new NewsWindow(many) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = 0, ShowActivated = false };
                w.Show(); w.UpdateLayout();
                Is($"viele Versionen: Fenster bleibt klein ({w.ActualHeight:0}) und scrollt", w.ActualHeight is > 200 and <= 720 && w.Content is DependencyObject c && Find<ScrollViewer>(c).Any(s => s.ScrollableHeight > 0));
                w.Close();
            }),
        };
    }
}
#endif
