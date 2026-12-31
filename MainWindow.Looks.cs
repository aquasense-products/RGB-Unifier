using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using WpfColor = System.Windows.Media.Color;

namespace RgbZentrale;

/// <summary>
/// Effekte auswählen und selbst bauen, Mittelpunkt und Musikquelle, dazu der Licht-Editor,
/// den Programm-Profile und Ruhemodus gemeinsam benutzen.
/// </summary>
public partial class MainWindow
{
    private string _customId = "";              // gewählter eigener Effekt (zählt nur bei Mode = Custom)
    private CustomEffect? _editing;             // wird gerade bearbeitet
    private string? _editBackup;                // Stand davor (null = neu angelegt)
    private string _editReturnKey = "";
    private FrameworkElement? _addTile;
    private EffectCenter? _markerCenter;        // Punkt in der Vorschau zeigt den Effekt-Mittelpunkt statt der Anruf-Stelle
    private double _markerUntil = -1;

    private CustomEffect? CurrentCustom => _settings.CustomEffects.FirstOrDefault(c => c.Id == _customId);
    private string CurrentKey => LightLook.Key(_engine.Mode, _customId);
    private EffectInfo CurrentInfo => Effects.Info(_engine.Mode, CurrentCustom);
    private bool DiscordPageOpen => SettingsViewCard.Visibility == Visibility.Visible && TabDiscord.IsChecked == true;

    private void BakeCustom() => _engine.Custom = CurrentCustom is { } c ? new BakedEffect(c) : null;

    /// <summary>Alle Effekte in Anzeige-Reihenfolge: Favoriten, die eingebauten, dann die eigenen.</summary>
    private IEnumerable<(LightMode Mode, string CustomId, EffectInfo Info)> AllEffects() =>
        Effects.All.Select(i => (i.Mode, "", i))
            .Concat(_settings.CustomEffects.Select(c => (LightMode.Custom, c.Id, Effects.Info(LightMode.Custom, c))))
            .OrderBy(e => IsFavorite(LightLook.Key(e.Item1, e.Item2)) ? 0 : 1);

    private IEnumerable<string> AllKeys() => AllEffects().Select(e => LightLook.Key(e.Mode, e.CustomId));

    // ======================================================================
    // Kacheln
    // ======================================================================

    // Zeichen aus dem Symbol-Bereich (E000–F8FF) kommen aus der Windows-Symbolschrift, andere aus Segoe UI Symbol
    private static TextBlock IconText(string icon, double size) => new()
    {
        Text = icon, FontSize = size, VerticalAlignment = VerticalAlignment.Center,
        FontFamily = new FontFamily(icon[0] >= '\uE000' && icon[0] <= '\uF8FF' ? "Segoe Fluent Icons, Segoe MDL2 Assets" : "Segoe UI Symbol"),
    };

    /// <summary>Symbol eines Effekts; eigene Effekte zeigen ihre Farben als kleinen Kreis.</summary>
    private FrameworkElement EffectIcon(LightMode mode, string customId, EffectInfo info, double size)
    {
        if (mode != LightMode.Custom || _settings.CustomEffects.FirstOrDefault(c => c.Id == customId) is not { } custom) return IconText(info.Icon, size);
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        for (int i = 0; i < custom.Colors.Count; i++)
            brush.GradientStops.Add(new GradientStop(WpfOf(custom.Colors[i]), custom.Colors.Count == 1 ? 0 : i / (custom.Colors.Count - 1.0)));
        return new Ellipse { Width = size * 1.1, Height = size * 1.1, Fill = brush, VerticalAlignment = VerticalAlignment.Center };
    }

    private static WpfColor WpfOf(string hex)
    {
        var c = Settings.FromHex(hex, (128, 128, 128));
        return WpfColor.FromRgb(c.R, c.G, c.B);
    }

    private const double TileWidth = 108;   // wie „EffectTile“ in App.xaml

    private static TextBlock TileText(string text) => new()
    {
        Text = text, FontSize = 11, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = TileWidth,
    };

    private void BuildEffectTiles()
    {
        EffectGrid.Children.Clear();
        _tiles.Clear();
        _live.Clear();
        foreach (var (mode, id, info) in AllEffects())
        {
            var tile = new RadioButton
            {
                Style = (Style)FindResource("EffectTile"),
                Content = TileText(info.Name),
                ToolTip = Tip(mode == LightMode.Custom ? info.Description + Loc.T("\nRechtsklick: bearbeiten, kopieren, teilen oder löschen") : info.Description),
                IsChecked = LightLook.Key(mode, id) == SelectedKey,
            };
            string key = LightLook.Key(mode, id);
            tile.Tag = TileIcon(CanShowLive(mode, info) ? LiveIcon(mode, id, tile) : EffectIcon(mode, id, info, 22), key, tile);
            tile.Checked += (_, _) => SelectEffect(mode, id);
            tile.MouseRightButtonUp += (_, e) =>
            {
                if (mode == LightMode.Custom) ShowCustomMenu(id, tile);
                else ShowPicker(tile, new List<(string, Action)> { (FavoriteText(key), () => ToggleFavorite(key)) }, "");
                e.Handled = true;
            };
            _tiles[LightLook.Key(mode, id)] = tile;
            EffectGrid.Children.Add(tile);
        }
        var add = new RadioButton
        {
            Style = (Style)FindResource("EffectTile"), GroupName = "EffectAdd", Tag = IconText("\uE710", 20),
            Content = TileText(Loc.T("Selbst bauen")), ToolTip = Tip(Loc.T("Eigenen Effekt aus Farben und Muster bauen")),
        };
        add.Click += (_, _) => { add.IsChecked = false; NewCustom(); };
        _addTile = add;
        EffectGrid.Children.Add(add);
        FilterTiles();
    }

    /// <summary>Effekt wählen: für das angeklickte Gerät oder, wenn keins ausgewählt ist, für alle.</summary>
    private void SelectEffect(LightMode mode, string customId)
    {
        if (_target == null) SelectForAll(mode, customId);
        else if (!_loading) SelectOwnEffect(_target, mode, customId);
    }

    private void SelectForAll(LightMode mode, string customId)
    {
        _customId = customId;
        BakeCustom();   // vor dem Umschalten, das Licht läuft in einem eigenen Thread
        _engine.Mode = mode;
        _engine.Center = ActiveProfile.CenterOf(mode, customId);
        _markerUntil = -1;
        if (_loading) return;
        UpdateEffectUi();
        SaveSoon();
    }

    private void Category_Checked(object sender, RoutedEventArgs e) => FilterTiles();
    private void EffectSearch_Changed(object sender, TextChangedEventArgs e) => FilterTiles();

    private static bool Matches(EffectInfo info, string search) =>
        search.Length == 0 || info.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase)
                           || info.Description.Contains(search, StringComparison.CurrentCultureIgnoreCase);

    private void FilterTiles()
    {
        if (_tiles.Count == 0 || EffectSearch == null) return;
        string search = EffectSearch.Text.Trim();
        bool own = CatOwn.IsChecked == true;
        EffectCategory? cat = CatStatic.IsChecked == true ? EffectCategory.Static
            : CatAnimated.IsChecked == true ? EffectCategory.Animated
            : CatReactive.IsChecked == true ? EffectCategory.Reactive : null;
        foreach (var (mode, id, info) in AllEffects())
        {
            if (!_tiles.TryGetValue(LightLook.Key(mode, id), out var tile)) continue;
            // wer sucht, sucht in allen Gruppen
            bool show = search.Length > 0 ? Matches(info, search) : own ? mode == LightMode.Custom : cat == null || mode != LightMode.Custom && info.Category == cat;
            tile.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        }
        if (_addTile != null) _addTile.Visibility = search.Length == 0 && cat == null ? Visibility.Visible : Visibility.Collapsed;
    }

    // ======================================================================
    // Mittelpunkt und Musikquelle (rechte Karte)
    // ======================================================================

    private void UpdateContextPanels(EffectInfo info)
    {
        bool custom = _engine.Mode == LightMode.Custom;
        CustomPanel.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
        CustomEditButton.Visibility = _editing == null ? Visibility.Visible : Visibility.Collapsed;
        ColorPanel.Visibility = custom ? Visibility.Collapsed : Visibility.Visible;
        CenterPanel.Visibility = info.UsesCenter ? Visibility.Visible : Visibility.Collapsed;
        MusicPanel.Visibility = Effects.NeedsAudio(_engine.Mode, _engine.Custom) ? Visibility.Visible : Visibility.Collapsed;
        bool mirror = _engine.Mode == LightMode.Screen;
        ScreenPanel.Visibility = mirror ? Visibility.Visible : Visibility.Collapsed;
        if (mirror) FillScreenChoice(ScreenPanel, Monitors.All());
        CoverPanel.Visibility = Effects.UsesCover(_engine.Mode) ? Visibility.Visible : Visibility.Collapsed;
        CenterStatus.Text = CenterText(_engine.Center);
        UpdateKeyLayer();

        bool was = _loading;
        _loading = true;
        (_settings.MusicSource switch { MusicSource.MusicOnly => MusicOnly, MusicSource.Everything => MusicAll, _ => MusicNoCalls }).IsChecked = true;
        CoverCheck.IsChecked = _settings.CoverColors;
        _loading = was;
        UpdateMusicHint();
        UpdateMusicTarget();
    }

    private string CenterText(EffectCenter c)
    {
        if (c.Device == "") return _engine.MusicOn.Spread != MusicSpread.Across && Effects.NeedsAudio(_engine.Mode, _engine.Custom) ? Loc.T("Jetzt: Mitte des Geräts") : Loc.T("Jetzt: Mitte aller Geräte");
        var dev = Units(active: true).FirstOrDefault(u => u.Id == c.Device);
        return dev == null ? Loc.T("Gerät gerade nicht verbunden, bis dahin gilt die Mitte.") : Loc.F($"Jetzt: eigener Punkt auf {dev.Name}");
    }

    private void CenterPick_Click(object sender, RoutedEventArgs e)
    {
        if (_picking) { SetPicking(false); return; }
        _markerCenter = _engine.Center;
        StartPicking(Loc.T("die der Mittelpunkt sein soll"), (id, x, y) => SetCenter(new EffectCenter(id, x, y)));
    }

    private void CenterReset_Click(object sender, RoutedEventArgs e) => SetCenter(EffectCenter.Middle);

    private void SetCenter(EffectCenter c)
    {
        StoreCenter(ActiveProfile, CurrentKey, c);
        _engine.Center = c;
        CenterStatus.Text = CenterText(c);
        ShowMarker(c);
        SaveSoon();
    }

    private static void StoreCenter(LightLook look, string key, EffectCenter c)
    {
        if (c.Device == "") look.Centers.Remove(key); else look.Centers[key] = c;
    }

    private void ShowMarker(EffectCenter c)
    {
        _markerCenter = c;
        _markerUntil = _clock.Elapsed.TotalSeconds + 4;
        PlaceRingMarker();
    }

    /// <summary>Welche Stelle der Punkt in der Vorschau gerade meint.</summary>
    private (string Device, double X, double Y) MarkerSpot() =>
        _markerCenter is { } c && !_engine.Ringing && (_picking || _clock.Elapsed.TotalSeconds < _markerUntil)
            ? (c.Device, c.X, c.Y) : (_settings.RingDevice ?? "", _settings.RingX, _settings.RingY);

    private void MusicSource_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _settings.MusicSource = sender == MusicOnly ? MusicSource.MusicOnly : sender == MusicAll ? MusicSource.Everything : MusicSource.NoCalls;
        _engine.MusicSource = _settings.MusicSource;
        UpdateMusicHint();
        SaveSoon();
    }

    // ---------- Musik-Effekt: über alle Geräte, auf jedem gleich oder nur auf einem ----------

    private void MusicSpread_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var spread = sender == MusicEach ? MusicSpread.Each : sender == MusicOne ? MusicSpread.One : MusicSpread.Across;
        string id = _settings.MusicDevice ?? "";
        if (spread == MusicSpread.One && id == "")
        {
            // noch nie gewählt: am besten sieht man den Effekt auf einer Tastatur
            var active = _engine.Devices.Where(d => d.Enabled).ToList();
            id = UnitOf((active.FirstOrDefault(d => d.IsKeyboard) ?? active.FirstOrDefault())?.Id ?? "");
        }
        SetMusicTarget(spread, id);
    }

    private void SetMusicTarget(MusicSpread spread, string id)
    {
        _settings.MusicSpread = spread;
        _settings.MusicDevice = id;
        _engine.MusicOn = new MusicTarget(spread, id);
        CenterStatus.Text = CenterText(_engine.Center);
        UpdateMusicTarget();
        SaveSoon();
    }

    /// <summary>Auswahl und Geräteliste zeigen; auch nötig, wenn Geräte dazukommen, wegfallen oder ausgeschaltet werden.</summary>
    private void UpdateMusicTarget()
    {
        bool was = _loading;
        _loading = true;
        var spread = _settings.MusicSpread;
        string id = _settings.MusicDevice ?? "";
        (spread switch { MusicSpread.Each => MusicEach, MusicSpread.One => MusicOne, _ => MusicAcross }).IsChecked = true;

        var active = Units(active: true);
        MusicDevices.Children.Clear();
        MusicDevices.Visibility = spread == MusicSpread.One ? Visibility.Visible : Visibility.Collapsed;
        foreach (var d in active)
        {
            string target = d.Id;
            var rb = new RadioButton
            {
                Style = (Style)FindResource("SegButton"), GroupName = "MusicDevice", IsChecked = target == id,
                Content = d.Name.Length > 28 ? d.Name[..28] + "…" : d.Name, Margin = new Thickness(0, 0, 6, 6),
            };
            rb.Checked += (_, _) => { if (!_loading) SetMusicTarget(MusicSpread.One, target); };
            MusicDevices.Children.Add(rb);
        }
        var dev = active.FirstOrDefault(d => d.Id == id);
        MusicSpreadHint.Text = spread switch
        {
            MusicSpread.Each => Loc.T("Jedes Gerät zeigt den ganzen Effekt, alle im selben Takt."),
            MusicSpread.One => dev != null ? Loc.F($"Nur {dev.Name} zeigt den Effekt, die anderen Geräte bleiben dunkel.")
                : Loc.T("Gerät gerade nicht verbunden oder aus, bis dahin läuft der Effekt über alle."),
            _ => Loc.T("Ein großes Bild über alle Geräte: links Bass, rechts Höhen."),
        };
        _loading = was;
    }

    private void UpdateMusicHint() => MusicHint.Text = _settings.MusicSource switch
    {
        MusicSource.MusicOnly => Loc.T("Nur Musik-Programme und Browser, zum Beispiel Spotify, Apple Music oder YouTube."),
        MusicSource.Everything => Loc.T("Alles, was aus den Lautsprechern kommt, auch Stimmen im Anruf."),
        _ => Loc.T("Alles außer Discord, Teams, WhatsApp und anderen Anruf-Programmen."),
    };

    // ======================================================================
    // Effekt selbst bauen
    // ======================================================================

    private void NewCustom()
    {
        CloseEditor();
        int n = _settings.CustomEffects.Count + 1;
        while (_settings.CustomEffects.Any(c => c.Name == Loc.F($"Mein Effekt {n}"))) n++;
        var effect = new CustomEffect { Name = Loc.F($"Mein Effekt {n}") };
        string back = SelectedKey;
        _settings.CustomEffects.Add(effect);
        OpenEditor(effect, null, back);
    }

    private void CustomEdit_Click(object sender, RoutedEventArgs e) { if (CurrentCustom is { } c) EditCustom(c); }

    private void EditCustom(CustomEffect c)
    {
        CloseEditor();
        OpenEditor(c, JsonSerializer.Serialize(c), SelectedKey);
    }

    private void ShowCustomMenu(string id, FrameworkElement anchor)
    {
        if (_settings.CustomEffects.FirstOrDefault(c => c.Id == id) is not { } effect) return;
        ShowPicker(anchor, new List<(string, Action)>
        {
            (Loc.T("Bearbeiten"), () => EditCustom(effect)),
            (FavoriteText(LightLook.Key(LightMode.Custom, id)), () => ToggleFavorite(LightLook.Key(LightMode.Custom, id))),
            (Loc.T("Teilen (Code kopieren)"), () => CopyCode(ShareCode.Create(effect), effect.Name)),
            (Loc.T("Kopieren"), () =>
            {
                CloseEditor();
                var copy = JsonSerializer.Deserialize<CustomEffect>(JsonSerializer.Serialize(effect))!;
                copy.Id = new CustomEffect().Id;
                copy.Name = Shorten(effect.Name, 16) + Loc.T(" Kopie");
                string back = SelectedKey;
                _settings.CustomEffects.Add(copy);
                OpenEditor(copy, null, back);
            }),
            (Loc.T("Löschen"), () => DeleteCustom(effect)),
        }, "");
    }

    private void DeleteCustom(CustomEffect c)
    {
        if (MessageBox.Show(this, Loc.F($"Effekt „{c.Name}“ löschen?"), "RGB Unifier", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        CloseEditor();
        RemoveCustom(c, LightMode.RainbowWave.ToString());
        SaveSettings();
    }

    /// <summary>Effekt entfernen; lief er gerade, auf einen anderen wechseln.</summary>
    private void RemoveCustom(CustomEffect c, string fallbackKey)
    {
        bool active = CurrentKey == LightLook.Key(LightMode.Custom, c.Id);
        _settings.CustomEffects.Remove(c);
        foreach (var p in _settings.UsageProfiles)   // Geräte mit diesem Effekt laufen wieder wie alle
            foreach (var id in p.DeviceLooks.Where(x => x.Value.Mode == LightMode.Custom && x.Value.CustomId == c.Id).Select(x => x.Key).ToList()) p.DeviceLooks.Remove(id);
        PushOwnLooks();
        if (active && AllEffects().FirstOrDefault(e => LightLook.Key(e.Mode, e.CustomId) == fallbackKey) is { Info: not null } hit) SelectForAll(hit.Mode, hit.CustomId);
        BuildEffectTiles();
        UpdateEffectUi();
        RefreshLookEditors();
    }

    private void SelectKey(string key)
    {
        if (key == "" && _target != null) { RemoveOwnLook(_target); return; }   // das Gerät lief vorher wie alle
        var hit = AllEffects().FirstOrDefault(e => LightLook.Key(e.Mode, e.CustomId) == key);
        if (hit.Info == null) hit = AllEffects().First(e => e.Mode == LightMode.RainbowWave);
        SelectEffect(hit.Mode, hit.CustomId);
    }

    private void OpenEditor(CustomEffect effect, string? backup, string returnKey)
    {
        _editing = effect;
        _editBackup = backup;
        _editReturnKey = returnKey;
        SelectEffect(LightMode.Custom, effect.Id);
        EffectBrowser.Visibility = Visibility.Collapsed;
        EffectEditor.Visibility = Visibility.Visible;
        BuildEditor(effect);
        if (!_loading) Reveal(new FrameworkElement[] { EffectEditor });
    }

    /// <summary>Bearbeiten beenden. keep = false: alles wie vorher.</summary>
    private void CloseEditor(bool keep = true)
    {
        if (_editing is not { } effect) return;
        _editing = null;
        EffectEditor.Visibility = Visibility.Collapsed;
        EffectEditor.Children.Clear();
        EffectBrowser.Visibility = Visibility.Visible;
        if (!keep)
        {
            int i = _settings.CustomEffects.IndexOf(effect);
            if (_editBackup == null) _settings.CustomEffects.Remove(effect);
            else if (i >= 0) _settings.CustomEffects[i] = JsonSerializer.Deserialize<CustomEffect>(_editBackup)!;
            SelectKey(_editReturnKey);
        }
        if (effect.Name.Trim().Length == 0) effect.Name = Loc.T("Mein Effekt");
        BuildEffectTiles();
        UpdateEffectUi();
        RefreshLookEditors();
        SaveSoon();
    }

    private void BuildEditor(CustomEffect effect)
    {
        EffectEditor.Children.Clear();

        // Kopf: Name, Fertig, Abbrechen
        var head = new DockPanel { Margin = new Thickness(0, -4, 0, 12) };
        var done = new Button { Style = (Style)FindResource("Knopf"), Content = Loc.T("Fertig"), Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(8, 0, 0, 0) };
        done.Click += (_, _) => CloseEditor();
        var cancel = new Button { Style = (Style)FindResource("KnopfLeise"), Content = Loc.T("Abbrechen"), Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(8, 0, 0, 0) };
        cancel.Click += (_, _) => CloseEditor(keep: false);
        DockPanel.SetDock(done, Dock.Right);
        DockPanel.SetDock(cancel, Dock.Right);
        head.Children.Add(done);
        head.Children.Add(cancel);
        var name = new TextBox { Text = effect.Name, MaxLength = 24, Tag = "Name", MaxWidth = 260, HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 160 };
        name.TextChanged += (_, _) => { effect.Name = name.Text.Trim(); EffectTitle.Text = effect.Name; };
        head.Children.Add(name);
        DockPanel.SetDock(head, Dock.Top);
        EffectEditor.Children.Add(head);

        var body = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = body };
        SmoothScroll.SetEnabled(scroll, true);
        EffectEditor.Children.Add(scroll);

        var angleRow = new ContentControl { Focusable = false };
        void Changed(bool save = true)
        {
            BakeCustom();
            PushOwnLooks();   // der Effekt kann auch nur auf einem Gerät laufen
            if (save) SaveSoon();
        }

        // Muster
        body.Children.Add(Small(Loc.T("Muster")));
        var patterns = new WrapPanel { Margin = new Thickness(0, 0, 0, 2) };
        var hint = new TextBlock { FontSize = 11, Foreground = (Brush)FindResource("Muted"), Margin = new Thickness(0, 0, 0, 12) };
        foreach (var (pattern, title, text) in CustomEffect.Patterns)
        {
            var b = new RadioButton { Style = (Style)FindResource("SegButton"), GroupName = "Pattern", Content = title, Margin = new Thickness(0, 0, 4, 4) };
            b.Checked += (_, _) =>
            {
                effect.Pattern = pattern;
                hint.Text = text;
                angleRow.Visibility = effect.UsesAngle ? Visibility.Visible : Visibility.Collapsed;
                Changed();
                UpdateEffectUi();
            };
            patterns.Children.Add(b);
        }
        body.Children.Add(patterns);
        body.Children.Add(hint);

        // Farben
        body.Children.Add(Small(Loc.T("Farben")));
        var colors = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        void BuildColors()
        {
            colors.Children.Clear();
            for (int i = 0; i < effect.Colors.Count; i++)
            {
                int index = i;
                var cell = new Grid();
                var sw = new Button { Style = (Style)FindResource("Swatch"), Width = 38, Height = 38, Background = new SolidColorBrush(WpfOf(effect.Colors[i])), ToolTip = Tip(Loc.T("Farbe ändern")) };
                sw.Click += (_, _) => ShowColorPicker(sw, Loc.F($"Farbe {index + 1}"), effect.Colors[index], hex =>
                {
                    if (index >= effect.Colors.Count) return;
                    effect.Colors[index] = hex;
                    sw.Background = new SolidColorBrush(WpfOf(hex));
                    Changed();
                });
                cell.Children.Add(sw);
                if (effect.Colors.Count > 1)
                {
                    var x = new Button
                    {
                        Template = BareButton, Cursor = Cursors.Hand, ToolTip = Tip(Loc.T("Farbe entfernen")), HorizontalAlignment = HorizontalAlignment.Right,
                        VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -7, 0, 0), Opacity = 0,
                        Content = new Border
                        {
                            Width = 17, Height = 17, CornerRadius = new CornerRadius(9), Background = new SolidColorBrush(WpfColor.FromRgb(0x2A, 0x2F, 0x3A)),
                            Child = new TextBlock { Text = "×", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, -1, 0, 0), Foreground = Brushes.White },
                        },
                    };
                    x.Click += (_, _) => { effect.Colors.RemoveAt(index); BuildColors(); Changed(); };
                    cell.MouseEnter += (_, _) => x.Opacity = 1;
                    cell.MouseLeave += (_, _) => x.Opacity = 0;
                    x.GotKeyboardFocus += (_, _) => x.Opacity = 1;
                    x.LostKeyboardFocus += (_, _) => x.Opacity = 0;
                    cell.Children.Add(x);
                }
                colors.Children.Add(cell);
            }
            var image = new Button { Style = (Style)FindResource("KnopfKlein"), Content = Loc.T("Aus Bild …"), Height = 38, Margin = new Thickness(0, 0, 0, 8), ToolTip = Tip(Loc.T("Farben aus einem Foto oder Hintergrundbild übernehmen. Ersetzt die Farben hier.")) };
            image.Click += (_, _) => { if (ColorsFromImage(effect)) { BuildColors(); Changed(); } };
            if (effect.Colors.Count >= CustomEffect.MaxColors) { colors.Children.Add(image); return; }
            var add = new Button { Style = (Style)FindResource("KnopfKlein"), Content = Loc.T("+ Farbe"), Height = 38, Margin = new Thickness(0, 0, 0, 8) };
            add.Click += (_, _) =>
            {
                effect.Colors.Add(Presets[(effect.Colors.Count * 5 + 2) % 14]);
                BuildColors();
                Changed();
            };
            add.Margin = new Thickness(0, 0, 8, 8);
            colors.Children.Add(add);
            colors.Children.Add(image);
        }
        BuildColors();
        body.Children.Add(colors);

        // Regler
        body.Children.Add(Small(Loc.T("Feinheiten")));
        body.Children.Add(SliderRow(Loc.T("Größe"), 0, 100, effect.Size * 100, v => $"{v:0} %", v => { effect.Size = v / 100; Changed(); }));
        body.Children.Add(SliderRow(Loc.T("Weichheit"), 0, 100, effect.Softness * 100, v => $"{v:0} %", v => { effect.Softness = v / 100; Changed(); }));
        angleRow.Content = SliderRow(Loc.T("Richtung"), 0, 345, effect.Angle, v => $"{v:0}°", v => { effect.Angle = v; Changed(); }, 15);
        body.Children.Add(angleRow);
        body.Children.Add(SliderRow(Loc.T("Funken"), 0, 100, effect.Sparkle * 100, v => v < 1 ? Loc.T("aus") : $"{v:0} %", v => { effect.Sparkle = v / 100; Changed(); }));
        body.Children.Add(Check(Loc.T("Im Takt der Musik"), effect.Music, on => { effect.Music = on; Changed(); UpdateEffectUi(); }));

        int current = Array.FindIndex(CustomEffect.Patterns, p => p.Pattern == effect.Pattern);
        ((RadioButton)patterns.Children[Math.Max(0, current)]).IsChecked = true;
    }

    // ======================================================================
    // Bausteine
    // ======================================================================

    private TextBlock Small(string text) => new()
    {
        Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("Text2"), Margin = new Thickness(0, 0, 0, 6),
    };

    private FrameworkElement SliderRow(string label, double min, double max, double value, Func<double, string> format, Action<double> changed, double tick = 0)
    {
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6), Width = 460, HorizontalAlignment = HorizontalAlignment.Left };
        var text = new TextBlock { Text = label, Width = 104, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("Text2") };
        var shown = new TextBlock { Text = format(value), Width = 48, FontSize = 12, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("Muted") };
        var slider = new Slider { Minimum = min, Maximum = max, Value = value, VerticalAlignment = VerticalAlignment.Center };
        if (tick > 0) { slider.TickFrequency = tick; slider.IsSnapToTickEnabled = true; }
        System.Windows.Automation.AutomationProperties.SetName(slider, label);
        slider.ValueChanged += (_, e) => { shown.Text = format(e.NewValue); changed(e.NewValue); };
        DockPanel.SetDock(shown, Dock.Right);
        row.Children.Add(text);
        row.Children.Add(shown);
        row.Children.Add(slider);
        return row;
    }

    private static CheckBox Check(string text, bool on, Action<bool> changed)
    {
        var c = new CheckBox { Content = text, IsChecked = on, FontSize = 12, Margin = new Thickness(0, 4, 18, 6), HorizontalAlignment = HorizontalAlignment.Left };
        c.Checked += (_, _) => changed(true);
        c.Unchecked += (_, _) => changed(false);
        return c;
    }

    /// <summary>
    /// Kompletter Licht-Editor: Effekt-Leiste mit Suche, Farben, Regler, Mittelpunkt und – bei Programm-Profilen – die Anzeigen.
    /// Ändert nur das übergebene Licht, nie das der Nutzungsprofile.
    /// </summary>
    private FrameworkElement BuildLookEditor(LightLook look, Action changed)
    {
        var root = new StackPanel();
        string group = "Strip" + Guid.NewGuid().ToString("N");

        // Leiste mit Suche
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var search = new TextBox { Tag = Loc.T("Effekt suchen"), Width = 170 };
        DockPanel.SetDock(search, Dock.Right);
        head.Children.Add(search);
        var title = Small(Loc.T("Effekt"));
        title.Margin = new Thickness(0);
        title.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(title);
        root.Children.Add(head);

        var strip = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        var stripScroll = new ScrollViewer
        {
            Content = strip, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Tag = SmoothScroll.Strip, Margin = new Thickness(0, 0, 0, 12), Focusable = false,
        };
        stripScroll.PreviewMouseWheel += (_, e) => { stripScroll.ScrollToHorizontalOffset(stripScroll.HorizontalOffset - e.Delta); e.Handled = true; };
        var none = new TextBlock { Text = Loc.T("Kein Effekt gefunden"), FontSize = 12, Foreground = (Brush)FindResource("Muted"), Visibility = Visibility.Collapsed, Margin = new Thickness(4, 6, 0, 6) };

        var details = new StackPanel();
        void Apply() { changed(); SaveSoon(); }

        void BuildDetails()
        {
            details.Children.Clear();
            FillLookDetails(details, look, Apply);

            if (look is AppProfile app)
            {
                var label = Small(Loc.T("Anzeigen in diesem Programm"));
                label.Margin = new Thickness(0, 12, 0, 4);
                details.Children.Add(label);
                var shows = new WrapPanel();
                CheckBox? split = null;
                // Wächter für Mikrofon und Benachrichtigungen laufen nur, wenn sie jemand braucht
                void Show(string text, bool? value, Action<bool> set) => shows.Children.Add(Check(text, value == true, on => { set(on); Apply(); ApplyExtras(); }));
                Show(Loc.T("Mikrofon stumm"), app.MicIndicator, on => app.MicIndicator = on);
                Show(Loc.T("Tastenkürzel-Helfer"), app.ModifierHelp, on => app.ModifierHelp = on);
                Show(Loc.T("Benachrichtigungen"), app.NotifyFlash, on => app.NotifyFlash = on);
                Show(Loc.T("PC-Auslastung"), app.LoadBar, on => { app.LoadBar = on; if (split != null) split.IsEnabled = on; });
                split = Check(Loc.T("CPU und Grafik getrennt"), app.LoadSplit == true, on => { app.LoadSplit = on; Apply(); });
                split.IsEnabled = app.LoadBar == true;
                shows.Children.Add(split);
                details.Children.Add(shows);
            }
        }

        string currentKey = LightLook.Key(look.Mode, look.CustomId);
        var entries = new List<(RadioButton Button, EffectInfo Info)>();
        foreach (var (mode, id, info) in AllEffects())
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            var icon = EffectIcon(mode, id, info, 13);
            icon.Margin = new Thickness(0, 0, 6, 0);
            content.Children.Add(icon);
            content.Children.Add(new TextBlock { Text = info.Name, VerticalAlignment = VerticalAlignment.Center });
            var b = new RadioButton
            {
                Style = (Style)FindResource("SegButton"), GroupName = group, Content = content, Margin = new Thickness(0, 0, 4, 0),
                IsChecked = LightLook.Key(mode, id) == currentKey, ToolTip = Tip(info.Description),
            };
            b.Checked += (_, _) => { look.Mode = mode; look.CustomId = id; BuildDetails(); Apply(); };
            strip.Children.Add(b);
            entries.Add((b, info));
        }
        search.TextChanged += (_, _) =>
        {
            string s = search.Text.Trim();
            int hits = 0;
            foreach (var (b, info) in entries)
            {
                bool show = Matches(info, s);
                b.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                if (show) hits++;
            }
            none.Visibility = hits == 0 ? Visibility.Visible : Visibility.Collapsed;
            stripScroll.ScrollToHorizontalOffset(0);
        };
        // gewählten Effekt in der Leiste zeigen
        stripScroll.Loaded += (_, _) =>
        {
            if (entries.FirstOrDefault(x => x.Button.IsChecked == true).Button is { } selected)
                stripScroll.ScrollToHorizontalOffset(Math.Max(0, selected.TranslatePoint(new Point(0, 0), strip).X - 40));
        };
        root.Children.Add(none);
        root.Children.Add(stripScroll);
        root.Children.Add(details);
        BuildDetails();
        return root;
    }

    /// <summary>Farben, Tempo, Richtung und Mittelpunkt eines Lichts. device = eigener Effekt genau dieses Geräts (Helligkeit steht dann woanders).</summary>
    private void FillLookDetails(StackPanel details, LightLook look, Action Apply, string? device = null)
    {
        FrameworkElement Row(string label, double min, double max, double value, Func<double, string> format, Action<double> changed)
        {
            var row = SliderRow(label, min, max, value, format, changed);
            return device == null ? row : FullWidth(row);
        }
        string Where(EffectCenter c) => device == null ? CenterText(c) : c.Device == device ? Loc.T("Jetzt: eigener Punkt") : Loc.T(DeviceBundle.Is(device) ? "Jetzt: Mitte des Bündels" : "Jetzt: Mitte des Geräts");
        var custom = _settings.CustomEffects.FirstOrDefault(c => c.Id == look.CustomId);
        var info = Effects.Info(look.Mode, custom);

        if (info.UsesColor1 || info.UsesColor2)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            row.Children.Add(new TextBlock { Text = Loc.T("Farben"), Width = 104, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("Text2"), Margin = new Thickness(0, 0, 0, 8) });
            void ColorButton(string label, Func<string> get, Action<string> set)
            {
                var sw = new Button { Style = (Style)FindResource("Swatch"), Background = new SolidColorBrush(WpfOf(get())), ToolTip = Tip(Loc.F($"{label} ändern")) };
                sw.Click += (_, _) => ShowColorPicker(sw, label, get(), hex => { set(hex); sw.Background = new SolidColorBrush(WpfOf(hex)); Apply(); });
                row.Children.Add(sw);
            }
            if (info.UsesColor1) ColorButton(Loc.T("Farbe 1"), () => look.Color1, h => look.Color1 = h);
            if (info.UsesColor2) ColorButton(Loc.T("Farbe 2"), () => look.Color2, h => look.Color2 = h);
            details.Children.Add(row);
        }
        if (Effects.UsesCover(look.Mode))   // gilt für alle Musik-Effekte zusammen
            details.Children.Add(Check(Loc.T("Farben vom Albumcover"), _settings.CoverColors, on => { _settings.CoverColors = _engine.CoverColors = on; SaveSoon(); }));
        if (look.Mode == LightMode.Screen)
        {
            var screens = new StackPanel { Margin = new Thickness(0, 4, 0, 4) };
            FillScreenChoice(screens, Monitors.All());
            details.Children.Add(screens);
        }
        if (info.UsesSpeed) details.Children.Add(Row(Loc.T("Tempo"), 0.1, 3, look.Speed, v => $"{v:0.0}×", v => { look.Speed = v; Apply(); }));
        if (device == null) details.Children.Add(SliderRow(Loc.T("Helligkeit"), 0, 100, look.Brightness * 100, v => $"{v:0} %", v => { look.Brightness = v / 100; Apply(); }));

        var switches = new WrapPanel();
        if (info.UsesSpeed) switches.Children.Add(Check(Loc.T("Richtung umkehren"), look.Reverse, on => { look.Reverse = on; Apply(); }));
        if (device == null) switches.Children.Add(Check(Loc.T("60%-Keyboard"), look.ShortcutKeys, on => { look.ShortcutKeys = on; Apply(); }));
        details.Children.Add(switches);

        if (look is AppProfile)
        {
            var label = new TextBlock { Text = Loc.T("Beim Tippen"), FontSize = 12, Foreground = (Brush)FindResource("Text2"), Margin = new Thickness(0, 6, 0, 4) };
            var keys = new StackPanel { Margin = new Thickness(0, 0, 0, 4) };
            FillKeyLayer(keys, "KeyLayer" + Guid.NewGuid().ToString("N"), look.Mode, Enum.IsDefined(look.KeyLayer) ? look.KeyLayer : KeyLayer.Off, look.KeyColor, look.KeySpeed,
                (layer, hex, speed) => { look.KeyLayer = layer ?? look.KeyLayer; look.KeyColor = hex ?? look.KeyColor; look.KeySpeed = speed ?? look.KeySpeed; Apply(); });
            details.Children.Add(label);
            details.Children.Add(keys);
        }

        if (info.UsesCenter)
        {
            string key = LightLook.Key(look.Mode, look.CustomId);
            var row = new WrapPanel { Margin = new Thickness(0, 4, 0, 4) };
            var status = new TextBlock { Text = Where(look.CenterOf(look.Mode, look.CustomId)), TextWrapping = TextWrapping.Wrap, FontSize = 11, Foreground = (Brush)FindResource("Muted"), VerticalAlignment = VerticalAlignment.Center };
            void Set(EffectCenter c) { StoreCenter(look, key, c); status.Text = Where(c); ShowMarker(c.Device == "" && device != null ? new EffectCenter(device, 0.5, 0.5) : c); Apply(); }
            var pick = new Button { Style = (Style)FindResource("KnopfKlein"), Content = Loc.T("Mittelpunkt wählen"), Margin = new Thickness(0, 0, 6, 0) };
            pick.Click += (_, _) =>
            {
                if (_picking) { SetPicking(false); return; }
                _markerCenter = look.CenterOf(look.Mode, look.CustomId);
                StartPicking(Loc.T("die der Mittelpunkt sein soll"), (id, x, y) =>
                {
                    if (device != null && id != device) status.Text = Loc.T(DeviceBundle.Is(device) ? "Bitte auf das Bündel selbst klicken." : "Bitte auf das Gerät selbst klicken.");
                    else Set(new EffectCenter(id, x, y));
                });
                if (!_picking) status.Text = CenterStatus.Text;   // keine Geräte da
            };
            var reset = new Button { Style = (Style)FindResource("KnopfKlein"), Content = Loc.T("Mitte"), Margin = new Thickness(0, 0, 10, 0) };
            reset.Click += (_, _) => Set(EffectCenter.Middle);
            row.Children.Add(pick);
            row.Children.Add(reset);
            row.Children.Add(status);
            details.Children.Add(row);
        }
    }
}
