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
    private static readonly string DefaultPreviewHint = Loc.T("  ·  Gerät anklicken: eigener Effekt · ziehen: verschieben");

    private void InitProfilesUi()
    {
        BuildProfileTabs();
        BuildRingOptions();
        AddProfileButton.ToolTip = Tip(Loc.T("Neues Profil – übernimmt das Licht, das gerade läuft"));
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
                Name = Loc.T("Standard"), Mode = _settings.Mode, Color1 = _settings.Color1, Color2 = _settings.Color2,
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
        CloseEditor();
        _settings.Mode = p.Mode;
        _settings.Color1 = p.Color1;
        _settings.Color2 = p.Color2;
        _settings.Speed = p.Speed;
        _settings.Brightness = p.Brightness;
        _settings.Reverse = p.Reverse;
        _settings.ShortcutKeys = p.ShortcutKeys;
        _settings.KeyLayer = p.KeyLayer;
        _settings.KeyColor = p.KeyColor;
        _settings.KeySpeed = p.KeySpeed;
    }

    /// <summary>Aktuelles Licht ins gewählte Profil schreiben (läuft bei jedem Speichern mit).</summary>
    private void StoreActiveProfile()
    {
        if (_settings.UsageProfiles.Count == 0) return;
        var p = ActiveProfile;
        p.Mode = _engine.Mode;
        p.CustomId = _customId;
        p.Color1 = Settings.ToHex(_engine.Color1);
        p.Color2 = Settings.ToHex(_engine.Color2);
        p.Speed = _engine.Speed;
        p.Brightness = _engine.Brightness;
        p.Reverse = _engine.Reverse;
        p.ShortcutKeys = _engine.ShortcutKeys;
        p.KeyLayer = _engine.KeyLayer;
        p.KeyColor = Settings.ToHex(_engine.KeyColor);
        p.KeySpeed = _engine.KeySpeed;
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
                ToolTip = Tip(Loc.T("Doppelklick: umbenennen · Rechtsklick: umbenennen, teilen oder löschen")),
            };
            tab.Checked += (_, _) => { if (!_buildingTabs) SwitchProfile(index); };
            tab.MouseDoubleClick += (_, e) => { RenameProfile(index, tab); e.Handled = true; };
            tab.MouseRightButtonUp += (_, e) => { ShowProfileMenu(index, tab); e.Handled = true; };
            TabPanel.Children.Add(tab);
        }
        _buildingTabs = false;
        UpdateProfileNote();
        RefreshTrayMenus();
        if (IsLoaded) ScheduleToUi();   // Namen im Zeitplan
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
        while (list.Any(p => p.Name.Equals(Loc.F($"Profil {n}"), StringComparison.OrdinalIgnoreCase))) n++;
        var copy = new UsageProfile { Name = Loc.F($"Profil {n}"), Centers = new Dictionary<string, EffectCenter>(ActiveProfile.Centers), DeviceLooks = UsageProfile.Copy(ActiveProfile.DeviceLooks) };
        list.Add(copy);
        _settings.ActiveUsageProfile = list.Count - 1;
        StoreActiveProfile();   // neues Profil startet mit dem Licht, das gerade läuft
        PushOwnLooks();
        RefreshTarget();
        SaveSettings();
        BuildProfileTabs();
        // gleich benennen lassen
        Dispatcher.BeginInvoke(() =>
        {
            if (TabPanel.Children[^1] is RadioButton tab) RenameProfile(list.Count - 1, tab);
        }, DispatcherPriority.Loaded);
    }

    private void ShowProfileMenu(int index, FrameworkElement anchor)
    {
        var items = new List<(string, Action)> { (Loc.T("Umbenennen …"), () => RenameProfile(index, anchor)) };
        items.Add((Loc.T("Teilen (Code kopieren)"), () =>
        {
            SaveSettings();   // damit der Code das zeigt, was gerade zu sehen ist
            var p = _settings.UsageProfiles[index];
            CopyCode(ShareCode.Create(p, _settings.CustomEffects), p.Name);
        }));
        items.Add((Loc.T("Startbefehl kopieren"), () => CopyCommand(_settings.UsageProfiles[index].Name)));
        if (_settings.UsageProfiles.Count > 1) items.Add((Loc.T("Löschen"), () => DeleteProfile(index)));
        ShowPicker(anchor, items, "");
    }

    private void RenameProfile(int index, FrameworkElement anchor)
    {
        if (index < 0 || index >= _settings.UsageProfiles.Count) return;
        var profile = _settings.UsageProfiles[index];
        var box = new TextBox { Text = profile.Name, Width = 190, MaxLength = 20, Tag = Loc.T("Name, z. B. Zocken") };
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
                    new TextBlock { Text = Loc.T("Profil umbenennen"), FontWeight = FontWeights.SemiBold, FontSize = 12, Margin = new Thickness(0, 0, 0, 8) },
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
        if (MessageBox.Show(this, Loc.F($"Profil „{list[index].Name}“ löschen?"), "RGB Unifier", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        SaveSettings();
        int active = _settings.ActiveUsageProfile;
        _settings.Schedule = _settings.Schedule.Where(r => r.ProfileId != list[index].Id).ToList();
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
        SaveSettings();
        BuildProfileTabs();
    }

    private void UpdateProfileNote()
    {
        if (ProfileNote == null || _settings.UsageProfiles.Count == 0) return;
        ProfileNote.Text = Loc.F($"Profil „{ActiveProfile.Name}“");
        ProfileNote.ToolTip = Tip(Loc.T("Farben, Effekt und Regler gehören zum gewählten Profil oben und werden darin automatisch gespeichert."));
    }

    // ======================================================================
    // Einstellungs-Ansicht
    // ======================================================================

    private void SettingsButton_Click(object sender, RoutedEventArgs e) => ShowSettings(SettingsViewCard.Visibility != Visibility.Visible);

    private void ShowSettings(bool on)
    {
        SettingsViewCard.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (on) SelectTarget(null);
        LightView.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        SettingsIcon.Text = on ? "\uE72B" : "\uE713";   // Zurück-Pfeil / Zahnrad
        SettingsLabel.Text = on ? Loc.T("Zurück zum Licht") : Loc.T("Einstellungen");
        if (on) { Reveal(new FrameworkElement[] { SettingsViewCard }); SettingsScroll.ScrollToTop(); }
        else { Reveal(new FrameworkElement[] { DevicesCard, EffectsCard, SettingsCard }); SetPicking(false); }
        if (on) SetPicking(false);   // Hinweis über der Vorschau passend zur Ansicht
        RefreshOverride();
    }

    private void SettingsTab_Checked(object sender, RoutedEventArgs e)
    {
        if (PageHelp == null) return;   // noch beim Aufbau des Fensters
        var tabs = new[] { TabGeneral, TabLook, TabDiscord, TabDisplay, TabApps, TabAuto, TabTimer, TabFeedback, TabHelp };
        var pages = new FrameworkElement[] { PageGeneral, PageLook, PageDiscord, PageDisplay, PageApps, PageAuto, PageTimer, PageFeedback, PageHelp };
        for (int i = 0; i < tabs.Length; i++)
        {
            bool show = tabs[i] == sender;
            pages[i].Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show && !_loading) Reveal(new[] { pages[i] });
        }
        SettingsScroll.ScrollToTop();
        SetPicking(false);
        RefreshOverride();
        if (sender == TabFeedback && !_loading) LoadFeedback();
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
        Option(Loc.T("Mitte aller Geräte"), "");
        foreach (var d in Units(active: true))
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
        var dev = Units(active: true).FirstOrDefault(u => u.Id == id);
        RingOriginStatus.Text = id == "" ? Loc.T("Start: Mitte aller Geräte")
            : dev == null ? Loc.T("Gerät gerade nicht verbunden – bis dahin starten die Wellen in der Mitte.")
            : RingAtCenter ? Loc.F($"Start: Mitte von {dev.Name}")
            : Loc.F($"Start: eigener Punkt auf {dev.Name}");
    }

    private void Pipette_Click(object sender, RoutedEventArgs e)
    {
        if (_picking) SetPicking(false);
        else
        {
            _markerCenter = null;
            StartPicking(Loc.T("an der die Anruf-Wellen starten sollen"), SetRingOrigin);
        }
    }

    private Action<string, double, double>? _pickTarget;

    /// <summary>Pipette: der nächste Klick in der Vorschau liefert Gerät und Stelle.</summary>
    private void StartPicking(string what, Action<string, double, double> target)
    {
        _pickTarget = target;
        SetPicking(true, what);
    }

    private void SetPicking(bool on, string what = "")
    {
        if (on && !_bubbles.Any(b => !b.Demo))
        {
            RingOriginStatus.Text = CenterStatus.Text = Loc.T("Noch keine Geräte verbunden – erst dann lässt sich ein Punkt wählen.");
            on = false;
        }
        _picking = on;
        PipetteLabel.Text = on ? Loc.T("Abbrechen") : Loc.T("Punkt selbst wählen");
        foreach (var b in _bubbles)
            if (!b.Demo) b.Body.Cursor = on ? Cursors.Cross : Cursors.SizeAll;
        PreviewCanvas.Cursor = on ? Cursors.Cross : null;
        PreviewHint.Text = on ? Loc.T("  ·  Pipette: auf die Stelle klicken, ") + what + Loc.T(" (Esc bricht ab)") : LightView.Visibility == Visibility.Visible ? DefaultPreviewHint : Loc.T("  ·  Geräte mit der Maus verschieben – sie rasten am nächsten Gerät ein");
        PreviewHint.Foreground = (Brush)FindResource(on ? "Accent" : "Muted");
    }

    /// <summary>Pipette: Klick auf ein Gerät (oder daneben – dann das nächste Gerät) setzt dort den Startpunkt.</summary>
    private void PickRingPoint(Bubble? hit, MouseButtonEventArgs e)
    {
        e.Handled = true;
        var pos = e.GetPosition(PreviewCanvas);
        var b = hit is { Parts.Count: > 0 } ? hit.Parts.MinBy(x => DistanceTo(ToScreen(PlaceOf(x)), pos))   // zwischen die Teile eines Bündels geklickt
            : hit is { Device: null } ? _bubbles.FirstOrDefault(x => _docked.TryGetValue(x.Id, out var pad) && pad == hit.Id)   // Pad ohne Licht: seine Tastatur
            : hit ?? _bubbles.Where(x => x.Device != null)
            .OrderBy(x => DistanceTo(ToScreen(PlaceOf(x)), pos)).FirstOrDefault();
        if (b == null || b.Demo) return;
        var r = ToScreen(PlaceOf(b));
        double lx = Math.Clamp((pos.X - r.X) / Math.Max(1, r.Width), 0, 1);
        double ly = Math.Clamp((pos.Y - r.Y) / Math.Max(1, r.Height), 0, 1);
        SetPicking(false);
        _pickedPart = b.Id;
        _pickTarget?.Invoke(b.Shell?.Id ?? b.Id, lx, ly);   // jedes Teil zeigt das ganze Bild, also ist es überall dieselbe Stelle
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
            Panel.SetZIndex(_ringMarker, 30);
            PreviewCanvas.Children.Add(_ringMarker);
        }
        Point pt;
        var (device, mx, my) = MarkerSpot();
        var target = _bubbles.FirstOrDefault(b => !b.Demo && b.Id == device);
        if (target is { Parts.Count: > 0 }) target = target.Parts.FirstOrDefault(p => p.Id == _pickedPart) ?? target.Parts[0];
        if (target != null)
        {
            var r = ToScreen(PlaceOf(target));
            pt = new Point(r.X + mx * r.Width, r.Y + my * r.Height);
        }
        else
        {
            var r = ToScreen(DeviceLayout.Bounds(_bubbles.Select(PlaceOf)));
            pt = new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
        }
        Canvas.SetLeft(_ringMarker, pt.X - _ringMarker.Width / 2);
        Canvas.SetTop(_ringMarker, pt.Y - _ringMarker.Height / 2);
    }

    /// <summary>Punkt nur zeigen, solange es um ihn geht (Discord-Seite offen, Pipette aktiv, Anruf läuft oder Mittelpunkt gerade gesetzt).</summary>
    private void UpdateRingMarker()
    {
        if (_ringMarker == null) return;
        bool show = _picking || _engine.Ringing || DiscordPageOpen || _clock.Elapsed.TotalSeconds < _markerUntil;
        if (show) PlaceRingMarker();
        double target = show ? 0.75 + 0.25 * Math.Sin(_clock.Elapsed.TotalSeconds * 4) : 0;
        _ringMarker.Opacity += (target - _ringMarker.Opacity) * 0.2;
    }
}
