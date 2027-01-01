using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace RgbZentrale;

/// <summary>
/// Hilfe-Fenster: kurze Schritt-für-Schritt-Anleitungen je Marke (Corsair, ASUS, OpenRGB …) mit Download-Links.
/// Links stehen die Themen – ein grüner Punkt heißt: diese Marke ist gerade verbunden.
/// </summary>
public sealed class HelpWindow : Window
{
    private sealed record Topic(string Id, string Title, string[] Brands, string Intro, string[] Steps, (string Text, string Url)[] Links, string? Note = null);

    private static readonly Topic[] Topics =
    {
        new("start", Loc.T("Erste Schritte"), Array.Empty<string>(),
            Loc.T("RGB Unifier steuert die Beleuchtung über die Programme der Hersteller. Die müssen installiert sein und laufen – RGB Unifier übernimmt dann die Farben."),
            new[]
            {
                Loc.T("Für jede Marke, die du hast, das passende Hersteller-Programm installieren (links das Thema deiner Marke anklicken)."),
                Loc.T("Das Hersteller-Programm einmal starten und warten, bis es deine Geräte anzeigt."),
                Loc.T("RGB Unifier neu starten: Rechtsklick auf das Symbol unten rechts › „Beenden“, dann wieder öffnen."),
                Loc.T("Links unter „Geräte“ siehst du, welche Marken verbunden sind. Fährst du über „Nicht gefunden“, steht dort der Grund."),
                Loc.T("Geräte in der Vorschau oben so hinziehen, wie sie auf deinem Schreibtisch stehen – die Effekte laufen dann genauso darüber."),
                Loc.T("Teile, die zusammengehören (zum Beispiel alles im PC), links unter „Geräte“ bündeln: Dann leuchten sie wie ein Gerät."),
            },
            new[] { (Loc.T("Neueste Version von RGB Unifier"), "https://github.com/aquasense-products/RGB-Unifier/releases/latest") },
            Loc.T("Marken ohne eigenes Programm (Gigabyte, HyperX, Wooting, Cooler Master …) laufen über OpenRGB – siehe „OpenRGB“.")),

        new("corsair", "Corsair", new[] { "Corsair" },
            Loc.T("Corsair-Geräte (Tastaturen, Mäuse, Headsets, Lüfter) laufen über iCUE."),
            new[]
            {
                Loc.T("iCUE installieren und starten."),
                Loc.T("In iCUE oben auf das Zahnrad (Einstellungen) › „Allgemein“ und „SDK aktivieren“ (bzw. „Steuerung durch Software“) einschalten."),
                Loc.T("iCUE geöffnet lassen (darf im Hintergrund laufen)."),
                Loc.T("RGB Unifier beenden und neu starten."),
                Loc.T("Steht links unter „Geräte“ dann „Corsair gefunden – hier Treiber laden“: einmal anklicken und „Laden“ drücken."),
            },
            new[] { (Loc.T("iCUE herunterladen"), "https://www.corsair.com/icue") },
            Loc.T("Beim Sperren mit Win+L zeigt iCUE kurz seine eigene Beleuchtung – nach dem Entsperren holt sich RGB Unifier die Geräte von selbst zurück.")),

        new("logitech", "Logitech", new[] { "Logitech" },
            Loc.T("Logitech-G-Geräte laufen über G Hub."),
            new[]
            {
                Loc.T("Logitech G Hub installieren und starten."),
                Loc.T("Warten, bis G Hub deine Geräte anzeigt (beim ersten Start lädt G Hub Updates)."),
                Loc.T("In G Hub in den Einstellungen „Programmen die Steuerung der Beleuchtung erlauben“ (LIGHTSYNC / SDK) eingeschaltet lassen."),
                Loc.T("RGB Unifier beenden und neu starten."),
            },
            new[] { (Loc.T("G Hub herunterladen"), Loc.T("https://www.logitechg.com/de-de/innovation/g-hub.html")), (Loc.T("Visual C++ 2013 (Microsoft)"), "https://aka.ms/highdpimfc2013x64enu") },
            Loc.T("Nicht jedes Logitech-Gerät hat RGB – z. B. das PowerPlay-Mauspad nicht. Meldet die App, dass „Microsoft Visual C++ 2013“ fehlt: oben laden, installieren und RGB Unifier neu starten.")),

        new("razer", "Razer", new[] { "Razer" },
            Loc.T("Razer-Geräte laufen über Razer Synapse (Razer Chroma)."),
            new[]
            {
                Loc.T("Razer Synapse installieren und starten."),
                Loc.T("In Synapse das Modul „Chroma“ (Chroma Studio / Chroma App) installieren, falls es fehlt."),
                Loc.T("In Synapse „Chroma Connect“ einschalten, damit andere Programme die Beleuchtung steuern dürfen."),
                Loc.T("RGB Unifier beenden und neu starten."),
            },
            new[] { (Loc.T("Razer Synapse herunterladen"), "https://www.razer.com/synapse-4") }),

        new("steelseries", "SteelSeries", new[] { "SteelSeries" },
            Loc.T("SteelSeries-Geräte laufen über SteelSeries GG (Engine)."),
            new[]
            {
                Loc.T("SteelSeries GG installieren und starten."),
                Loc.T("Warten, bis GG unter „Engine“ deine Geräte anzeigt."),
                Loc.T("GG im Hintergrund laufen lassen."),
                Loc.T("RGB Unifier beenden und neu starten."),
            },
            new[] { (Loc.T("SteelSeries GG herunterladen"), "https://steelseries.com/gg") },
            Loc.T("Manche SteelSeries-Tastaturen melden keine echte Tastenlage – RGB Unifier rechnet sie dann aus den Tastennamen aus.")),

        new("asus", "ASUS (Armoury Crate)", new[] { "ASUS" },
            Loc.T("ASUS-Mainboards, angeschlossene ARGB-Lüfter und -Leisten, RAM und Grafikkarten laufen über Armoury Crate (Aura)."),
            new[]
            {
                Loc.T("Armoury Crate installieren und starten. Im Update-Center von Armoury Crate alle Updates installieren, besonders „AURA Lighting Service“."),
                Loc.T("PC neu starten."),
                Loc.T("In Armoury Crate unter „Aura Sync“ prüfen: Werden dort deine Geräte (z. B. Mainboard, „ARGB-Header“, Lüfter) angezeigt? Nur was dort steht, kann RGB Unifier steuern."),
                Loc.T("RGB Unifier starten und bis zu 1–2 Minuten warten – Armoury Crate antwortet oft sehr langsam. Die ASUS-Geräte erscheinen dann von selbst."),
                Loc.T("Steht danach „Armoury Crate meldet keine Aura-Geräte“: Armoury Crate neu installieren oder auf OpenRGB umsteigen (nächster Schritt)."),
                Loc.T("Umstieg auf OpenRGB: auf asus.com nach „Armoury Crate Uninstall Tool“ suchen, damit Armoury Crate komplett entfernen, PC neu starten und OpenRGB einrichten (siehe Thema „OpenRGB“)."),
            },
            new[] { (Loc.T("Armoury Crate herunterladen"), "https://rog.asus.com/armoury-crate/"), (Loc.T("OpenRGB herunterladen"), "https://openrgb.org/releases.html") },
            Loc.T("ASUS-Lüfter an einem Mainboard einer anderen Marke (z. B. MSI oder Gigabyte) erkennt Armoury Crate nicht – dann über OpenRGB. Solange RGB Unifier läuft, zeigt Armoury Crate seine eigenen Effekte nicht.")),

        new("msi", "MSI", new[] { "MSI" },
            Loc.T("MSI-Grafikkarten mit eigenem Licht (GAMING X, GAMING TRIO und SUPRIM ab RTX 40) steuert RGB Unifier direkt, ohne MSI Center."),
            new[]
            {
                Loc.T("Den aktuellen NVIDIA-Treiber installieren."),
                Loc.T("RGB Unifier beenden und neu starten, die Karte erscheint dann von selbst."),
                Loc.T("Springt das Licht ständig um: in MSI Center die Funktion „Mystic Light“ ausschalten."),
            },
            Array.Empty<(string, string)>(),
            Loc.T("Bei bewegten Effekten nimmt die Karte ihren eigenen, passenden Effekt in deinen Farben. Ganz im Gleichtakt mit den anderen Geräten läuft er nicht. Andere MSI-Geräte laufen über OpenRGB.")),

        new("nzxt", "NZXT", new[] { "NZXT" },
            Loc.T("NZXT-Lüfter und LED-Leisten steuert RGB Unifier direkt per USB. NZXT CAM darf weiterlaufen und kümmert sich um Pumpe, Drehzahl und Display."),
            new[]
            {
                Loc.T("Steht links „NZXT CAM sperrt die Lüfter“: unten rechts neben der Uhr das CAM-Symbol mit der rechten Maustaste anklicken und CAM beenden."),
                Loc.T("Warten, bis links „NZXT: verbunden“ steht. Das dauert nur ein paar Sekunden."),
                Loc.T("NZXT CAM wieder starten. Beide Programme teilen sich die Geräte jetzt."),
                Loc.T("Damit das nach jedem Start klappt: RGB Unifier mit Windows starten lassen (Einstellungen › „Allgemein“)."),
            },
            Array.Empty<(string, string)>(),
            Loc.T("Flackern die Lüfter, schickt CAM eigene Farben dazwischen: dann in CAM unter „Beleuchtung“ alles ausschalten.")),

        new("openrgb", "OpenRGB (Gigabyte, HyperX …)", new[] { "OpenRGB" },
            Loc.T("OpenRGB ist ein kostenloses Programm, das sehr viele Marken direkt ansteuert: MSI, Gigabyte/AORUS, HyperX, Turtle Beach, NZXT, Wooting, Cooler Master, ASRock, viele RAM-Riegel und Grafikkarten. RGB Unifier verbindet sich mit OpenRGB und steuert so auch diese Geräte."),
            new[]
            {
                Loc.T("OpenRGB herunterladen (Windows, 64-Bit) und die ZIP-Datei in einen Ordner entpacken, z. B. „Dokumente\\OpenRGB“."),
                Loc.T("„OpenRGB.exe“ starten – beim ersten Mal am besten per Rechtsklick › „Als Administrator ausführen“, damit Mainboard und RAM gefunden werden."),
                Loc.T("Warten, bis OpenRGB deine Geräte links in der Liste zeigt."),
                Loc.T("Oben den Reiter „SDK Server“ öffnen und auf „Start Server“ klicken (Port 6742 so lassen)."),
                Loc.T("Damit das jedes Mal klappt: unter „Settings“ › „General“ „Start at Login“ und „Start Server“ (sowie „Start Minimized“) anhaken."),
                Loc.T("RGB Unifier beenden und neu starten – die Geräte aus OpenRGB erscheinen in der Geräteliste."),
            },
            new[] { (Loc.T("OpenRGB herunterladen"), "https://openrgb.org/releases.html"), (Loc.T("OpenRGB-Webseite (unterstützte Geräte)"), "https://openrgb.org") },
            Loc.T("Die Hersteller-Programme der Marken, die OpenRGB steuert (z. B. MSI Center, Gigabyte Control Center/RGB Fusion), sollten nicht gleichzeitig laufen – sonst streiten sich die Programme um die Lichter.")),

        new("roccat", "Roccat", new[] { "Roccat" },
            Loc.T("Die Roccat Kone Aimo 16K steuert RGB Unifier direkt per USB – ganz ohne Roccat-Software."),
            new[]
            {
                Loc.T("Maus per USB anschließen."),
                Loc.T("Roccat Swarm schließen (auch im Infobereich unten rechts) – Swarm blockiert sonst die Maus."),
                Loc.T("RGB Unifier beenden und neu starten."),
            },
            Array.Empty<(string, string)>(),
            Loc.T("Andere Roccat-Modelle gehen evtl. über OpenRGB.")),

        new("gk61", "Skyloong GK61", new[] { "Skyloong" },
            Loc.T("Die GK61 (und SK61) mit Kabel steuert RGB Unifier direkt per USB – ohne Hersteller-Programm. Es gibt zwei Bauarten, die App erkennt sie selbst. Die Unterstützung ist neu."),
            new[]
            {
                Loc.T("Tastatur per USB-Kabel anschließen."),
                Loc.T("Das Hersteller-Programm (GK6X oder „GK61 Driver“) schließen, auch im Infobereich unten rechts – sonst streiten sich beide um die Tastatur."),
                Loc.T("RGB Unifier beenden und neu starten."),
                Loc.T("Steht links „GK61 · Eigenes Licht“: darauf klicken, Effekt wählen und „Übernehmen“. Diese Bauart speichert jede Änderung dauerhaft und läuft deshalb nicht mit den Live-Effekten mit."),
                Loc.T("Steht links „GK61 gefunden – hier einschalten“: darauf klicken, kurz tippen und mit der Maus bestätigen. Diese Bauart macht bei allen Effekten mit."),
                Loc.T("Tippt diese zweite Bauart danach nicht mehr richtig: GK61 in der Geräteliste ausschalten oder das Kabel kurz abziehen."),
            },
            Array.Empty<(string, string)>(),
            Loc.T("Bei der Bauart mit Live-Effekten gelten eigene Tastenbelegungen nicht, solange RGB Unifier sie steuert. Bei der Bauart mit eigenem Licht bleiben Tasten und Makros unberührt. GK61 Pro und GK61 HE gehen nicht. Klappt es nicht: bitte einen Fehlerbericht schicken.")),

        new("isy", "ISY IGM 5000", new[] { "ISY" },
            Loc.T("Die Funkmaus ISY IGM 5000 steuert RGB Unifier direkt per USB – ohne Hersteller-Programm. Die Unterstützung ist neu."),
            new[]
            {
                Loc.T("USB-Empfänger der Maus einstecken und die Maus einschalten."),
                Loc.T("Das ISY-Programm schließen, auch im Infobereich unten rechts – sonst streiten sich beide um die Maus."),
                Loc.T("RGB Unifier beenden und neu starten."),
                Loc.T("Links auf „ISY IGM 5000 · Eigenes Licht“ klicken, Effekt und Farbe wählen und „Übernehmen“."),
                Loc.T("Antwortet die Maus nicht: kurz bewegen, damit sie aufwacht, und nochmal „Übernehmen“."),
            },
            Array.Empty<(string, string)>(),
            Loc.T("Die Maus speichert jede Änderung und läuft deshalb nicht mit den Live-Effekten mit. DPI und Tasten bleiben unberührt. Klappt es nicht: bitte einen Fehlerbericht schicken.")),

        new("befehle", Loc.T("Startbefehle"), Array.Empty<string>(),
            Loc.T("Profil und Licht per Verknüpfung oder Stream Deck umschalten. Läuft RGB Unifier schon, öffnet sich dabei kein Fenster."),
            new[]
            {
                Loc.T("Rechtsklick auf ein Profil › „Startbefehl kopieren“. In der Zwischenablage liegt dann zum Beispiel: \"C:\\…\\RGB Unifier.exe\" --profil \"Zocken\""),
                Loc.T("Verknüpfung: Rechtsklick auf den Desktop › „Neu“ › „Verknüpfung“ und die Zeile einfügen."),
                Loc.T("Stream Deck: Aktion „System: Öffnen“ wählen und die Zeile bei „App/Datei“ einfügen."),
                Loc.T("Statt --profil geht auch --licht an, --licht aus, --licht um (umschalten) und --helligkeit 40. Mehrere hintereinander sind erlaubt."),
            },
            Array.Empty<(string, string)>()),

        new("probleme", Loc.T("Wenn etwas nicht geht"), Array.Empty<string>(),
            Loc.T("So findest du schnell heraus, woran es liegt."),
            new[]
            {
                Loc.T("Links unter „Geräte“ mit der Maus über „Nicht gefunden“ fahren – dort steht für jede Marke der Grund."),
                Loc.T("Mehrere RGB-Programme gleichzeitig (z. B. SignalRGB, Aurora, Artemis) stören sich gegenseitig – die anderen schließen."),
                Loc.T("„Testbild (16 s)“ zeigt, ob jede LED reagiert und an der richtigen Stelle sitzt."),
                Loc.T("Hilft alles nichts: „Fehlerbericht erstellen“ – die Datei landet auf dem Desktop (ohne persönliche Daten) und kann verschickt werden."),
                Loc.T("Neue Version installieren: neue exe von GitHub laden und starten › „Aktualisieren“. Die alte Version wird automatisch beendet und ersetzt."),
            },
            new[] { (Loc.T("Neueste Version von RGB Unifier"), "https://github.com/aquasense-products/RGB-Unifier/releases/latest") }),
    };

    private readonly IReadOnlyList<BrandStatus> _statuses;
    private readonly StackPanel _page = new();
    private readonly ScrollViewer _scroll;

    public HelpWindow(IReadOnlyList<BrandStatus> statuses, string? brand = null)
    {
        _statuses = statuses;
        Title = Loc.T("RGB Unifier · Hilfe & Anleitungen");
        Width = 820;
        Height = 600;
        MinWidth = 640;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)Application.Current.FindResource("Bg");
        Foreground = (Brush)Application.Current.FindResource("Text");
        FontFamily = new FontFamily("Segoe UI");

        var grid = new Grid { Margin = new Thickness(18) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());

        // Themenliste
        var list = new StackPanel();
        list.Children.Add(new TextBlock { Text = Loc.T("Themen"), Style = (Style)Application.Current.FindResource("SectionTitle") });
        Topic first = brand == null ? Topics[0] : Topics.FirstOrDefault(t => t.Brands.Contains(brand)) ?? Topics[0];
        foreach (var topic in Topics)
        {
            var row = new DockPanel();
            bool? ok = topic.Brands.Length == 0 ? null : topic.Brands.Any(b => statuses.Any(s => s.Brand == b && s.Connected));
            if (ok != null)
            {
                var green = Color.FromRgb(0x50, 0xE0, 0x8C);
                row.Children.Add(new Ellipse
                {
                    Width = 7, Height = 7, Margin = new Thickness(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center,
                    Fill = new SolidColorBrush(ok == true ? green : Color.FromRgb(0x8A, 0x90, 0xA0)),
                    ToolTip = ok == true ? Loc.T("verbunden") : Loc.T("nicht verbunden"),
                });
            }
            else row.Children.Add(new Border { Width = 16 });
            row.Children.Add(new TextBlock { Text = topic.Title, FontSize = 13, TextWrapping = TextWrapping.Wrap });

            var tab = new RadioButton
            {
                Style = (Style)Application.Current.FindResource("TabButton"),
                Content = row,
                GroupName = "HilfeThemen",
                Margin = new Thickness(0, 0, 0, 2),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                IsChecked = topic == first,
            };
            tab.Checked += (_, _) => Show(topic);
            list.Children.Add(tab);
        }
        var listCard = new GlassCard { Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list } };
        grid.Children.Add(listCard);

        // Anleitung
        _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _page };
        SmoothScroll.SetEnabled(_scroll, true);
        var pageCard = new GlassCard { Content = _scroll };
        Grid.SetColumn(pageCard, 2);
        grid.Children.Add(pageCard);
        Content = grid;

        Show(first);
        TitleBar.Dark(this);
    }

    private void Show(Topic topic)
    {
        _page.Children.Clear();
        _page.Children.Add(new TextBlock { Text = topic.Title, FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) });

        // aktueller Stand dieser Marke(n) in der App
        foreach (var s in _statuses.Where(s => topic.Brands.Contains(s.Brand)))
        {
            _page.Children.Add(new TextBlock
            {
                Text = $"{(s.Connected ? "✓" : "•")} {s.Brand}: {s.Text}",
                FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4),
                Foreground = s.Connected ? new SolidColorBrush(Color.FromRgb(0x50, 0xE0, 0x8C)) : (Brush)FindResource("Muted"),
            });
        }

        _page.Children.Add(Text(topic.Intro, "Text2", new Thickness(0, 6, 0, 14)));

        _page.Children.Add(new TextBlock { Text = Loc.T("Schritt für Schritt"), Style = (Style)FindResource("SectionTitle") });
        for (int i = 0; i < topic.Steps.Length; i++)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            var number = new Border
            {
                Width = 24, Height = 24, CornerRadius = new CornerRadius(12), VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Left, Background = (Brush)FindResource("Accent"),
                Child = new TextBlock { Text = (i + 1).ToString(), FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            row.Children.Add(number);
            var step = Text(topic.Steps[i], "Text", new Thickness(0, 2, 0, 0));
            Grid.SetColumn(step, 1);
            row.Children.Add(step);
            _page.Children.Add(row);
        }

        if (topic.Links.Length > 0)
        {
            var links = new WrapPanel { Margin = new Thickness(0, 6, 0, 6) };
            foreach (var (text, url) in topic.Links)
            {
                var button = new Button { Style = (Style)FindResource("KnopfKlein"), Content = text + "  ↗", Margin = new Thickness(0, 0, 8, 8), ToolTip = url };
                button.Click += (_, _) => Open(url);
                links.Children.Add(button);
            }
            _page.Children.Add(links);
        }

        if (topic.Note != null)
        {
            _page.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF)),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 6, 0, 0),
                Child = Text(Loc.T("Gut zu wissen: ") + topic.Note, "Text2", new Thickness(0)),
            });
        }
        _scroll.ScrollToTop();
    }

    private TextBlock Text(string text, string brush, Thickness margin) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 13, LineHeight = 19, Margin = margin,
        Foreground = (Brush)FindResource(brush),
    };

    private static void Open(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show(Loc.T("Link ließ sich nicht öffnen:\n") + url + "\n\n" + ex.Message, "RGB Unifier"); }
    }

#if UPDATETEST
    /// <summary>Nur Testversion: jedes Thema als Bild speichern (Sichtprüfung ohne Bildschirm).</summary>
    public static void RenderPreview(string dir)
    {
        var demo = new List<BrandStatus>
        {
            new("SteelSeries", true, "verbunden (1 Gerät)"), new("Razer", true, "verbunden (1 Gerät)"),
            new("ASUS", false, "Armoury Crate meldet keine Aura-Geräte"), new("OpenRGB", false, "nicht gefunden – OpenRGB mit SDK-Server starten"),
            new("Corsair", false, "iCUE läuft nicht"),
        };
        var windows = new List<(string Name, Window Window)> { ("einrichten", new SetupWindow(false)), ("aktualisieren", new SetupWindow(true)) };
        foreach (var topic in Topics)
        {
            var help = new HelpWindow(demo, topic.Brands.FirstOrDefault());
            if (topic.Brands.Length == 0) help.Show(topic);
            windows.Add((topic.Id, help));
        }
        foreach (var (name, w) in windows)
        {
            w.ShowInTaskbar = false; w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = -4000; w.Top = 0;
            w.Show();
            w.UpdateLayout();
            var root = (FrameworkElement)w.Content;
            var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)root.ActualWidth + 36, (int)root.ActualHeight + 36, 96, 96, PixelFormats.Pbgra32);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(w.Background, null, new Rect(0, 0, bmp.Width, bmp.Height));
                dc.DrawRectangle(new VisualBrush(root), null, new Rect(18, 18, root.ActualWidth, root.ActualHeight));
            }
            bmp.Render(visual);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
            using var f = System.IO.File.Create(System.IO.Path.Combine(dir, name + ".png"));
            enc.Save(f);
            w.Close();
        }
    }
#endif
}
