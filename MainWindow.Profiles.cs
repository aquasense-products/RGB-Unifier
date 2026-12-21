using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using WpfColor = System.Windows.Media.Color;

namespace RgbZentrale;

/// <summary>
/// Nutzungsprofile oben in der Leiste, die Einstellungs-Ansicht mit Reitern und der Startpunkt der Discord-Wellen
/// (Gerät wählen oder mit der Pipette eine Stelle in der Vorschau anklicken).
/// </summary>
public partial class MainWindow
{
    private bool _moving;          // Fenster wird gerade gezogen
    private bool _buildingTabs, _buildingRing;
    private bool _picking;         // Pipette aktiv
    private Ellipse? _ringMarker;
    private const string DefaultPreviewHint = "  ·  Geräte mit der Maus verschieben – sie rasten am nächsten Gerät ein";

    private void InitProfilesUi()
    {
        BuildProfileTabs();
        BuildRingOptions();
        AddProfileButton.ToolTip = Tip("Neues Profil – übernimmt das Licht, das gerade läuft");
        PreviewKeyDown += (_, e) => { if (_picking && e.Key == Key.Escape) { SetPicking(false); e.Handled = true; } };
    }

    // ======================================================================
    // Nutzungsprofile
    // ======================================================================

    private UsageProfile ActiveProfile => _settings.UsageProfiles[_settings.ActiveUsageProfile];

    /// <summary>Erster Start mit 1.6: das bisherige Licht wird zum Profil „Standard“, alte Szenen werden eigene Profile.</summary>
    private void MigrateUsageProfiles()
    {
        var list = _settings.UsageProfiles;
        if (list.Count == 0)
        {
            list.Add(new UsageProfile
            {
                Name = "Standard", Mode = _settings.Mode, Color1 = _settings.Color1, Color2 = _settings.Color2,
                Speed = _settings.Speed, Brightness = _settings.Brightness, Reverse = _settings.Reverse, ShortcutKeys = _settings.ShortcutKeys,
            });
            foreach (var sc in _settings.Scenes)
                list.Add(new UsageProfile
                {
                    Name = ClipName(sc.Name), Mode = sc.Mode, Color1 = sc.Color1, Color2 = sc.Color2,
                    Speed = sc.Speed, Brightness = sc.Brightness, Reverse = sc.Reverse, ShortcutKeys = _settings.ShortcutKeys,
                });
            _settings.Scenes = new();
            _settings.ActiveUsageProfile = 0;
        }
        _settings.ActiveUsageProfile = Math.Clamp(_settings.ActiveUsageProfile, 0, list.Count - 1);
        LoadProfileIntoSettings(ActiveProfile);
    }

    private void LoadProfileIntoSettings(UsageProfile p)
    {
        _settings.Mode = p.Mode;
        _settings.Color1 = p.Color1;
        _settings.Color2 = p.Color2;
        _settings.Speed = p.Speed;
        _settings.Brightness = p.Brightness;
        _settings.Reverse = p.Reverse;
        _settings.ShortcutKeys = p.ShortcutKeys;
    }

    /// <summary>Aktuelles Licht ins gewählte Profil schreiben (läuft bei jedem Speichern mit).</summary>
    private void StoreActiveProfile()
    {
        if (_settings.UsageProfiles.Count == 0) return;
        var p = ActiveProfile;
        p.Mode = _engine.Mode;
        p.Color1 = Settings.ToHex(_engine.Color1);
        p.Color2 = Settings.ToHex(_engine.Color2);
        p.Speed = _engine.Speed;
        p.Brightness = _engine.Brightness;
        p.Reverse = _engine.Reverse;
        p.ShortcutKeys = _engine.ShortcutKeys;
    }

    private static string ClipName(string name)
    {
        name = name.Trim();
        return name.Length > 20 ? name[..20] : name;
    }

    private void BuildProfileTabs()
    {
        _buildingTabs = true;
        TabPanel.Children.Clear();
        var list = _settings.UsageProfiles;
        for (int i = 0; i < list.Count; i++)
        {
            int index = i;
            var tab = new RadioButton
            {
                Style = (Style)FindResource("TabButton"),
                GroupName = "UsageProfile",
                Content = list[i].Name,
                Margin = new Thickness(i == 0 ? 0 : 4, 0, 0, 0),
                IsChecked = i == _settings.ActiveUsageProfile,
                ToolTip = Tip("Doppelklick: umbenennen · Rechtsklick: umbenennen oder löschen"),
            };
            tab.Checked += (_, _) => { if (!_buildingTabs) SwitchProfile(index); };
            tab.MouseDoubleClick += (_, e) => { RenameProfile(index, tab); e.Handled = true; };
            tab.MouseRightButtonUp += (_, e) => { ShowProfileMenu(index, tab); e.Handled = true; };
            TabPanel.Children.Add(tab);
        }
        _buildingTabs = false;
        UpdateProfileNote();
        RefreshTrayMenus();
        Dispatcher.BeginInvoke(() => MoveDroplet(instant: true), DispatcherPriority.Loaded);
    }

    /// <summary>Von außen (Infobereich): Profil wählen, als hätte man den Reiter angeklickt.</summary>
    private void SelectProfileTab(int index)
    {
        if (index >= 0 && index < TabPanel.Children.Count && TabPanel.Children[index] is RadioButton tab)
            tab.IsChecked = true;
    }

    private void SwitchProfile(int index)
    {
        if (index == _settings.ActiveUsageProfile || index < 0 || index >= _settings.UsageProfiles.Count) return;
        SaveSettings();                       // bisheriges Profil mit dem aktuellen Licht sichern
        _settings.ActiveUsageProfile = index;
        LoadProfileIntoSettings(ActiveProfile);
        ApplySettingsToEngine();
        _loading = true;
        ApplySettingsToUi();
        _loading = false;
        SaveSettings();
        MoveDroplet(instant: false);
        UpdateProfileNote();
        RefreshTrayMenus();
    }

    private void AddProfile_Click(object sender, RoutedEventArgs e)
    {
        SaveSettings();
        var list = _settings.UsageProfiles;
        int n = list.Count + 1;
        while (list.Any(p => p.Name.Equals($"Profil {n}", StringComparison.OrdinalIgnoreCase))) n++;
        var copy = new UsageProfile { Name = $"Profil {n}" };
        list.Add(copy);
        _settings.ActiveUsageProfile = list.Count - 1;
        StoreActiveProfile();   // neues Profil startet mit dem Licht, das gerade läuft
        _settings.Save();
        BuildProfileTabs();
        // gleich benennen lassen
        Dispatcher.BeginInvoke(() =>
        {
            if (TabPanel.Children[^1] is RadioButton tab) RenameProfile(list.Count - 1, tab);
        }, DispatcherPriority.Loaded);
    }

    private void ShowProfileMenu(int index, FrameworkElement anchor)
    {
        var items = new List<(string, Action)> { ("Umbenennen …", () => RenameProfile(index, anchor)) };
        if (_settings.UsageProfiles.Count > 1) items.Add(("Löschen", () => DeleteProfile(index)));
        ShowPicker(anchor, items, "");
    }

    private void RenameProfile(int index, FrameworkElement anchor)
    {
        if (index < 0 || index >= _settings.UsageProfiles.Count) return;
        var profile = _settings.UsageProfiles[index];
        var box = new TextBox { Text = profile.Name, Width = 190, MaxLength = 20, Tag = "Name, z. B. Zocken" };
        var ok = new Button { Style = (Style)FindResource("KnopfKlein"), Content = "OK", Margin = new Thickness(8, 0, 0, 0) };
        var popup = new Popup
        {
            PlacementTarget = anchor, Placement = PlacementMode.Bottom, StaysOpen = false,
            AllowsTransparency = true, PopupAnimation = PopupAnimation.Fade, VerticalOffset = 6,
        };
        void Commit()
        {
            string name = ClipName(box.Text);
            popup.IsOpen = false;
            if (name.Length == 0 || name == profile.Name) return;
            profile.Name = name;
            SaveSettings();
            BuildProfileTabs();
        }
        ok.Click += (_, _) => Commit();
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Commit(); e.Handled = true; }
            else if (e.Key == Key.Escape) { popup.IsOpen = false; e.Handled = true; }
        };
        var row = new DockPanel();
        DockPanel.SetDock(ok, Dock.Right);
        row.Children.Add(ok);
        row.Children.Add(box);
        popup.Child = new Border
        {
            Background = new SolidColorBrush(WpfColor.FromArgb(0xF6, 0x17, 0x1A, 0x21)),
            BorderBrush = new SolidColorBrush(WpfColor.FromArgb(0x30, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12, 10, 12, 12),
            Child = new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = "Profil umbenennen", FontWeight = FontWeights.SemiBold, FontSize = 12, Margin = new Thickness(0, 0, 0, 8) },
                    row,
                },
            },
        };
        popup.Opened += (_, _) => Dispatcher.BeginInvoke(() => { box.Focus(); Keyboard.Focus(box); box.SelectAll(); }, DispatcherPriority.Input);
        popup.IsOpen = true;
    }

    private void DeleteProfile(int index)
    {
        var list = _settings.UsageProfiles;
        if (list.Count <= 1 || index < 0 || index >= list.Count) return;
        if (MessageBox.Show(this, $"Profil „{list[index].Name}“ löschen?", "RGB Unifier", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        SaveSettings();
        int active = _settings.ActiveUsageProfile;
        list.RemoveAt(index);
        if (index == active)
        {
            // gelöschtes Profil lief gerade: auf das davor wechseln
            _settings.ActiveUsageProfile = Math.Max(0, index - 1);
            LoadProfileIntoSettings(ActiveProfile);
            ApplySettingsToEngine();
            _loading = true;
            ApplySettingsToUi();
            _loading = false;
        }
        else if (index < active) _settings.ActiveUsageProfile = active - 1;
        _settings.Save();
        BuildProfileTabs();
    }

    private void UpdateProfileNote()
    {
        if (ProfileNote == null || _settings.UsageProfiles.Count == 0) return;
        ProfileNote.Text = $"Profil „{ActiveProfile.Name}“";
        ProfileNote.ToolTip = Tip("Farben, Effekt und Regler gehören zum gewählten Profil oben und werden darin automatisch gespeichert.");
    }

    // ======================================================================
    // Einstellungs-Ansicht
    // ======================================================================

    private void SettingsButton_Click(object sender, RoutedEventArgs e) => ShowSettings(SettingsViewCard.Visibility != Visibility.Visible);

    private void ShowSettings(bool on)
    {
        SettingsViewCard.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        LightView.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        SettingsIcon.Text = on ? "\uE72B" : "\uE713";   // Zurück-Pfeil / Zahnrad
        SettingsLabel.Text = on ? "Zurück zum Licht" : "Einstellungen";
        if (on) { Reveal(new FrameworkElement[] { SettingsViewCard }); SettingsScroll.ScrollToTop(); }
        else { Reveal(new FrameworkElement[] { DevicesCard, EffectsCard, SettingsCard }); SetPicking(false); }
    }

    private void SettingsTab_Checked(object sender, RoutedEventArgs e)
    {
        if (PageHelp == null) return;   // noch beim Aufbau des Fensters
        var tabs = new[] { TabGeneral, TabDiscord, TabDisplay, TabApps, TabAuto, TabTimer, TabHelp };
        var pages = new FrameworkElement[] { PageGeneral, PageDiscord, PageDisplay, PageApps, PageAuto, PageTimer, PageHelp };
        for (int i = 0; i < tabs.Length; i++)
        {
            bool show = tabs[i] == sender;
            pages[i].Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show && !_loading) Reveal(new[] { pages[i] });
        }
        SettingsScroll.ScrollToTop();
        if (sender != TabDiscord) SetPicking(false);
    }

    // ======================================================================
    // Discord: Startpunkt der Wellen
    // ======================================================================

    private bool RingAtCenter => Math.Abs(_settings.RingX - 0.5) < 0.01 && Math.Abs(_settings.RingY - 0.5) < 0.01;

    private void BuildRingOptions()
    {
        _buildingRing = true;
        RingOriginPanel.Children.Clear();
        void Option(string text, string id)
        {
            var rb = new RadioButton
            {
                Style = (Style)FindResource("SegButton"), GroupName = "RingOrigin", Content = text,
                Margin = new Thickness(0, 0, 6, 6),
                IsChecked = id == (_settings.RingDevice ?? "") && (id == "" || RingAtCenter),
            };
            rb.Checked += (_, _) => { if (!_buildingRing) SetRingOrigin(id, 0.5, 0.5); };
            RingOriginPanel.Children.Add(rb);
        }
        Option("Mitte aller Geräte", "");
        foreach (var d in _engine.Devices.Where(d => d.Enabled))
            Option(d.Name.Length > 28 ? d.Name[..28] + "…" : d.Name, d.Id);
        _buildingRing = false;
        UpdateRingStatus();
    }

    private void SetRingOrigin(string id, double x, double y)
    {
        _settings.RingDevice = id;
        _settings.RingX = x;
        _settings.RingY = y;
        _engine.RingDevice = id;
        _engine.RingX = x;
        _engine.RingY = y;
        SaveSoon();
        BuildRingOptions();
        PlaceRingMarker();
        TestRing();   // gleich zeigen, wie es aussieht
    }

    private void UpdateRingStatus()
    {
        string id = _settings.RingDevice ?? "";
        var dev = _engine.Devices.FirstOrDefault(d => d.Id == id && d.Enabled);
        RingOriginStatus.Text = id == "" ? "Start: Mitte aller Geräte"
            : dev == null ? "Gerät gerade nicht verbunden – bis dahin starten die Wellen in der Mitte."
            : RingAtCenter ? $"Start: Mitte von {dev.Name}"
            : $"Start: eigener Punkt auf {dev.Name}";
    }

    private void Pipette_Click(object sender, RoutedEventArgs e) => SetPicking(!_picking);

    private void SetPicking(bool on)
    {
        if (on && !_bubbles.Any(b => !b.Demo))
        {
            RingOriginStatus.Text = "Noch keine Geräte verbunden – erst dann lässt sich ein Punkt wählen.";
            on = false;
        }
        _picking = on;
        PipetteLabel.Text = on ? "Abbrechen" : "Punkt selbst wählen";
        foreach (var b in _bubbles)
            if (!b.Demo) b.Body.Cursor = on ? Cursors.Cross : Cursors.SizeAll;
        PreviewCanvas.Cursor = on ? Cursors.Cross : null;
        PreviewHint.Text = on ? "  ·  Pipette: oben auf die Stelle klicken, an der die Anruf-Wellen starten sollen (Esc bricht ab)" : DefaultPreviewHint;
        PreviewHint.Foreground = (Brush)FindResource(on ? "Accent" : "Muted");
    }

    /// <summary>Pipette: Klick auf ein Gerät (oder daneben – dann das nächste Gerät) setzt dort den Startpunkt.</summary>
    private void PickRingPoint(Bubble? hit, MouseButtonEventArgs e)
    {
        e.Handled = true;
        var pos = e.GetPosition(PreviewCanvas);
        var b = hit ?? _bubbles.Where(x => !x.Demo)
            .OrderBy(x => DistanceTo(ToScreen(PlaceOf(x)), pos)).FirstOrDefault();
        if (b == null || b.Demo) return;
        var r = ToScreen(PlaceOf(b));
        double lx = Math.Clamp((pos.X - r.X) / Math.Max(1, r.Width), 0, 1);
        double ly = Math.Clamp((pos.Y - r.Y) / Math.Max(1, r.Height), 0, 1);
        SetPicking(false);
        SetRingOrigin(b.Id, lx, ly);
    }

    private static double DistanceTo(Rect r, Point p)
    {
        double dx = Math.Max(Math.Max(r.Left - p.X, 0), p.X - r.Right);
        double dy = Math.Max(Math.Max(r.Top - p.Y, 0), p.Y - r.Bottom);
        return Math.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>Kleiner Discord-blauer Punkt in der Vorschau: hier starten die Wellen.</summary>
    private void PlaceRingMarker()
    {
        if (_bubbles.Count == 0 || PreviewCanvas.ActualWidth <= 0) return;
        if (_ringMarker == null)
        {
            _ringMarker = new Ellipse
            {
                Width = 18, Height = 18, StrokeThickness = 2.5, IsHitTestVisible = false, Opacity = 0,
                Stroke = new SolidColorBrush(WpfColor.FromRgb(0xA8, 0xB0, 0xFF)),
                Fill = new SolidColorBrush(WpfColor.FromArgb(0x90, 0x58, 0x65, 0xF2)),
            };
            Panel.SetZIndex(_ringMarker, 6);
            PreviewCanvas.Children.Add(_ringMarker);
        }
        Point pt;
        var target = _bubbles.FirstOrDefault(b => !b.Demo && b.Id == _settings.RingDevice);
        if (target != null)
        {
            var r = ToScreen(PlaceOf(target));
            pt = new Point(r.X + _settings.RingX * r.Width, r.Y + _settings.RingY * r.Height);
        }
        else
        {
            var r = ToScreen(DeviceLayout.Bounds(_bubbles.Select(PlaceOf)));
            pt = new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
        }
        Canvas.SetLeft(_ringMarker, pt.X - _ringMarker.Width / 2);
        Canvas.SetTop(_ringMarker, pt.Y - _ringMarker.Height / 2);
    }

    /// <summary>Punkt nur zeigen, solange es um Discord geht (Seite offen, Pipette aktiv oder Anruf läuft).</summary>
    private void UpdateRingMarker()
    {
        if (_ringMarker == null) return;
        bool show = _picking || _engine.Ringing || (SettingsViewCard.Visibility == Visibility.Visible && TabDiscord.IsChecked == true);
        double target = show ? 0.75 + 0.25 * Math.Sin(_clock.Elapsed.TotalSeconds * 4) : 0;
        _ringMarker.Opacity += (target - _ringMarker.Opacity) * 0.2;
    }

#if UPDATETEST
    public static bool UiPreview;
    private static readonly List<double> FrameMs = new();

    /// <summary>Testversion: Hauptfenster außerhalb des Bildschirms öffnen und jede Ansicht als PNG speichern.</summary>
    public static void RenderUiPreview(string dir)
    {
        UiPreview = true;
        var w = new MainWindow { ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = 0 };
        w.Show();
        var steps = new List<(string Name, Action Do)>
        {
            ("1-licht", () => { }),
            ("2-allgemein", () => w.ShowSettings(true)),
            ("3-discord", () => w.TabDiscord.IsChecked = true),
            ("4-anzeigen", () => w.TabDisplay.IsChecked = true),
            ("5-programme", () => w.TabApps.IsChecked = true),
            ("6-automatik", () => w.TabAuto.IsChecked = true),
            ("7-timer", () => w.TabTimer.IsChecked = true),
            ("8-hilfe", () => w.TabHelp.IsChecked = true),
            ("9-neues-profil", () => { w.ShowSettings(false); w.AddProfile_Click(w, new RoutedEventArgs()); }),
        };
        int i = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        timer.Tick += (_, _) =>
        {
            if (i > 0) Snap(w, System.IO.Path.Combine(dir, steps[i - 1].Name + ".png"));
            if (i == 0) FrameMs.Clear();
            if (i >= steps.Count)
            {
                timer.Stop();
                var ms = FrameMs.OrderBy(x => x).ToList();
                System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "frames.txt"),
                    ms.Count == 0 ? "keine Bilder" :
                    $"Bilder: {ms.Count}, Mittel {ms.Average():0.00} ms, Median {ms[ms.Count / 2]:0.00} ms, 95% {ms[(int)(ms.Count * 0.95)]:0.00} ms, max {ms[^1]:0.00} ms, " +
                    $"Grafik-Stufe {RenderCapability.Tier >> 16}");
                w._reallyExit = true;
                w.Close();
                Application.Current.Shutdown();
                return;
            }
            steps[i].Do();
            i++;
        };
        timer.Start();
    }

    private static void Snap(MainWindow w, string file)
    {
        var root = w.Root;
        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(root);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        using var f = System.IO.File.Create(file);
        enc.Save(f);
    }
#endif
}
