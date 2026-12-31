using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using WpfColor = System.Windows.Media.Color;

namespace RgbZentrale;

/// <summary>Programm-Profile, Ruhemodus, Aussehen (Farben, Geräte-Symbole), Updates und Feedback.</summary>
public partial class MainWindow
{
    private AppProfile? _watched;            // Programm, das gerade vorne ist
    private AppProfile? _editedProfile;      // in den Einstellungen ausgewählt
    private DispatcherTimer? _idleTimer, _updateTimer;
    private bool _idle;
    private double _idlePreviewUntil = -1;

    private void InitV17()
    {
        FeedbackButton.ToolTip = Tip(Loc.T("Feedback geben"));
        System.Windows.Automation.AutomationProperties.SetName(FeedbackButton, Loc.T("Feedback geben"));

        _editedProfile = _settings.Profiles.FirstOrDefault();
        BuildProfileList();
        InitIdle();
        BuildThemes();
        (_settings.DeviceIcons ? PreviewIcons : PreviewClassic).IsChecked = true;
        (Loc.English ? LanguageEnglish : LanguageGerman).IsChecked = true;

        Themes.Changed += () =>
        {
            foreach (var card in _cards) card.UpdateTheme();
            if (IsLoaded) DarkTitleBar();
        };
        foreach (var card in _cards) card.UpdateTheme();
        Activated += (_, _) => RefreshOverride();
        Deactivated += (_, _) => RefreshOverride();
        InitUpdates();
    }

    // ======================================================================
    // Welches Licht läuft gerade statt des eingestellten?
    // ======================================================================

    /// <summary>Ruhemodus vor Programm-Profil. Beim Bearbeiten eines Profils zeigt das Licht gleich, wie es aussieht.</summary>
    private void RefreshOverride()
    {
        if (_settings.UsageProfiles.Count == 0) return;
        bool active = IsActive;
#if UPDATETEST
        active |= UiPreview;
#endif
        bool settingsOpen = SettingsViewCard.Visibility == Visibility.Visible && IsVisible && active;
        var profile = settingsOpen && TabApps.IsChecked == true && _editedProfile != null ? _editedProfile : _watched;
        _engine.Override = profile == null ? null : EffectOverride.From(profile.Process, profile, _settings.CustomEffects);

        bool preview = settingsOpen && TabAuto.IsChecked == true && _clock.Elapsed.TotalSeconds < _idlePreviewUntil;
        _engine.IdleDark = _idle && _settings.IdleLightOff;
        _engine.Idle = (_idle || preview) && !_settings.IdleLightOff
            ? EffectOverride.From(Loc.T("Ruhemodus"), _settings.Idle, _settings.CustomEffects) : null;
        UpdateKeyHook();
        UpdateProfileHint();
    }

    private void UpdateProfileHint()
    {
        if (_engine.IdleDark) { ModeHint.Text = Loc.T("Ruhemodus: Licht aus, bis du Maus oder Tastatur benutzt"); return; }
        var over = _engine.Active;
        if (over == null) { ModeHint.Text = OwnLooksText(); return; }
        var name = Effects.Info(over.Mode, _settings.CustomEffects.FirstOrDefault(c => c.Id == over.Custom?.Id)).Name;
        ModeHint.Text = over == _engine.Idle ? Loc.F($"Ruhemodus → {name}") : Loc.F($"Programm-Profil: {over.Name} → {name}");
    }

    // ======================================================================
    // Programm-Profile
    // ======================================================================

    private void BuildProfileList()
    {
        ProfileList.Children.Clear();
        foreach (var p in _settings.Profiles)
        {
            var b = new RadioButton
            {
                Style = (Style)FindResource("SegButton"), GroupName = "AppProfile", Content = p.Process,
                Margin = new Thickness(0, 0, 6, 6), IsChecked = p == _editedProfile,
            };
            b.Checked += (_, _) => { _editedProfile = p; BuildProfileEditor(); RefreshOverride(); };
            ProfileList.Children.Add(b);
        }
        var add = new Button { Style = (Style)FindResource("KnopfKlein"), Content = Loc.T("+ Programm"), Margin = new Thickness(0, 0, 0, 6), ToolTip = Tip(Loc.T("Eines der offenen Programme auswählen")) };
        add.Click += ProfileAdd_Click;
        ProfileList.Children.Add(add);
        BuildProfileEditor();
    }

    private void BuildProfileEditor()
    {
        var p = _editedProfile;
        if (p == null)
        {
            ProfileEditor.Content = new TextBlock
            {
                Text = Loc.T("Noch kein Programm. Öffne zum Beispiel dein Spiel und füge es mit „+ Programm“ hinzu."),
                FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("Muted"),
            };
            return;
        }
        var panel = new StackPanel();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var remove = new Button { Style = (Style)FindResource("KnopfKlein"), Content = Loc.T("Entfernen") };
        remove.Click += (_, _) =>
        {
            _settings.Profiles.Remove(p);
            if (_watched == p) _watched = null;
            _editedProfile = _settings.Profiles.FirstOrDefault();
            BuildProfileList();
            ApplyExtras();
            SaveSettings();
            RefreshOverride();
            _profileWatcher?.Recheck();
        };
        DockPanel.SetDock(remove, Dock.Right);
        head.Children.Add(remove);
        head.Children.Add(new TextBlock { Text = p.Process, FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        panel.Children.Add(head);
        panel.Children.Add(BuildLookEditor(p, RefreshOverride));
        ProfileEditor.Content = panel;
    }

    private void AddProfile(string process)
    {
        SaveSettings();
        // startet als Kopie des Lichts, das gerade eingestellt ist – danach völlig unabhängig
        var p = new AppProfile { Process = process };
        p.CopyLookFrom(ActiveProfile);
        p.FillFrom(_settings);
        _settings.Profiles.Add(p);
        _editedProfile = p;
        SaveSettings();
        BuildProfileList();
        ApplyExtras();
        RefreshOverride();
        _profileWatcher?.Recheck();
    }

    /// <summary>Eigene Effekte haben sich geändert: Leisten neu aufbauen.</summary>
    private void RefreshLookEditors()
    {
        if (_idleTimer == null) return;   // noch beim Start
        BuildProfileEditor();
        BuildIdleEditor();
        RefreshOverride();
    }

    // ======================================================================
    // Ruhemodus
    // ======================================================================

    private void InitIdle()
    {
        _idleTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _idleTimer.Tick += (_, _) => IdleTick();
        _idleTimer.Start();
        IdleToUi();
    }

    private void IdleToUi()
    {
        IdleCheckBox.IsChecked = _settings.IdleOn;
        IdleSlider.Value = Math.Clamp(_settings.IdleMinutes, 1, 60);
        IdleFullscreenCheck.IsChecked = _settings.IdleSkipFullscreen;
        (_settings.IdleLightOff ? IdleOffOption : IdleEffectOption).IsChecked = true;
        UpdateIdleUi();
        BuildIdleEditor();
    }

    private void Idle_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _settings.IdleOn = IdleCheckBox.IsChecked == true;
        _settings.IdleSkipFullscreen = IdleFullscreenCheck.IsChecked == true;
        _settings.IdleLightOff = IdleOffOption.IsChecked == true;
        UpdateIdleUi();
        RefreshOverride();
        SaveSoon();
    }

    private void IdleMinutes_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (IdleMinutesValue == null) return;
        IdleMinutesValue.Text = $"{e.NewValue:0} min";
        if (_loading) return;
        _settings.IdleMinutes = (int)e.NewValue;
        SaveSoon();
    }

    private void UpdateIdleUi()
    {
        IdleMinutesValue.Text = $"{IdleSlider.Value:0} min";
        IdleOptions.Visibility = _settings.IdleOn ? Visibility.Visible : Visibility.Collapsed;
        IdleEditor.Visibility = _settings.IdleLightOff ? Visibility.Collapsed : Visibility.Visible;
    }

    private void BuildIdleEditor() => IdleEditor.Content = BuildLookEditor(_settings.Idle, () =>
    {
        _idlePreviewUntil = _clock.Elapsed.TotalSeconds + 5;   // kurz zeigen, wie es aussieht
        RefreshOverride();
    });

    private void IdleTick()
    {
        double seconds = IdleCheck.Seconds;
#if UPDATETEST
        if (UiPreview) seconds = 0;
#endif
        bool idle = _settings.IdleOn && seconds >= _settings.IdleMinutes * 60;
        // Vollbild zählt nur beim Einschlafen – sonst würde ein Bildschirmschoner das Licht wieder wecken
        if (idle && !_idle && _settings.IdleSkipFullscreen && IdleCheck.Fullscreen) idle = false;
        if (idle != _idle)
        {
            _idle = idle;
            _idleTimer!.Interval = TimeSpan.FromMilliseconds(idle ? 150 : 1000);   // beim Aufwachen schnell reagieren
            RefreshOverride();
        }
        else if (_engine.Idle != null && !_idle && _clock.Elapsed.TotalSeconds >= _idlePreviewUntil) RefreshOverride();
    }

    // ======================================================================
    // Aussehen
    // ======================================================================

    private void BuildThemes()
    {
        ThemePanel.Children.Clear();
        void Option(string id, string name, string primary, string secondary)
        {
            var brush = new LinearGradientBrush(WpfOf(primary), WpfOf(secondary), 45);
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(new System.Windows.Shapes.Ellipse { Width = 18, Height = 18, Fill = brush, Margin = new Thickness(0, 0, 8, 0) });
            content.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
            var b = new RadioButton
            {
                Style = (Style)FindResource("SegButton"), GroupName = "Theme", Content = content, Padding = new Thickness(9, 7, 13, 7),
                Margin = new Thickness(0, 0, 8, 8), IsChecked = _settings.Theme == id,
            };
            b.Checked += (_, _) => { _settings.Theme = id; ApplyTheme(); };
            ThemePanel.Children.Add(b);
        }
        foreach (var (name, p, q) in Themes.All) Option(name, Loc.T(name), p, q);
        Option(Themes.Custom, Loc.T("Eigene Farben"), _settings.ThemePrimary, _settings.ThemeSecondary);
        BuildOwnColors();
    }

    private void BuildOwnColors()
    {
        ThemeOwnPanel.Children.Clear();
        ThemeOwnPanel.Visibility = _settings.Theme == Themes.Custom ? Visibility.Visible : Visibility.Collapsed;
        void Color(string label, Func<string> get, Action<string> set)
        {
            var sw = new Button { Style = (Style)FindResource("Swatch"), Background = new SolidColorBrush(WpfOf(get())), Margin = new Thickness(0, 0, 8, 0), ToolTip = Tip(Loc.F($"{label} ändern")) };
            sw.Click += (_, _) => ShowColorPicker(sw, label, get(), hex =>
            {
                set(hex);
                sw.Background = new SolidColorBrush(WpfOf(hex));
                Themes.Apply(_settings);
                SaveSoon();
            }, done: BuildThemes);
            ThemeOwnPanel.Children.Add(sw);
            ThemeOwnPanel.Children.Add(new TextBlock { Text = label, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 20, 0), Foreground = (Brush)FindResource("Text2") });
        }
        Color(Loc.T("Hauptfarbe"), () => _settings.ThemePrimary, h => _settings.ThemePrimary = h);
        Color(Loc.T("Zweitfarbe"), () => _settings.ThemeSecondary, h => _settings.ThemeSecondary = h);
    }

    private void ApplyTheme()
    {
        Themes.Apply(_settings);
        BuildOwnColors();
        if (!_loading && IsLoaded && _engine.Statuses.Count > 0) ShowStatuses(connecting: false);
        SaveSoon();
    }

    private const string SettingsFlag = "--einstellungen";

    /// <summary>Sprache umgestellt: speichern und neu starten, danach sind die Einstellungen wieder offen.</summary>
    private void Language_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        string language = sender == LanguageEnglish ? "en" : "de";
        if (language == (Loc.English ? "en" : "de")) return;
        _settings.Language = language;
        _reallyExit = true;
        Close();   // speichert und gibt das Licht an die Hersteller-Programme zurück
        ((App)Application.Current).Restart(Environment.ProcessPath!, SettingsFlag);
    }

    private void PreviewStyle_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _settings.DeviceIcons = PreviewIcons.IsChecked == true;
        ArrangeLayout();   // ein Bündel ist in beiden Ansichten verschieden groß
        RebuildPreview();
        SaveSoon();
    }

    private DeviceKind KindOf(string id, DeviceEntry? device) =>
        _settings.DeviceKinds.TryGetValue(id, out var kind) ? kind : device == null ? DeviceKind.Other : DeviceIcons.Detect(device);

    private void ShowKindPicker(FrameworkElement anchor, string id, DeviceEntry? device)
    {
        void Set(DeviceKind? kind)
        {
            if (kind is { } k) _settings.DeviceKinds[id] = k; else _settings.DeviceKinds.Remove(id);
            ArrangeLayout();
            RebuildPreview();
            if (_target != null) UpdateTargetPanel();
            SaveSoon();
        }
        var items = new List<(string, Action)>();
        if (device != null)
        {
            string auto = DeviceIcons.Names.First(n => n.Kind == DeviceIcons.Detect(device)).Name;
            items.Add((Loc.F($"Automatisch ({auto})"), () => Set(null)));
        }
        items.AddRange(DeviceIcons.Names.Select(n => (n.Name, (Action)(() => Set(n.Kind)))));
        ShowPicker(anchor, items, "");
    }

    // ======================================================================
    // Updates
    // ======================================================================

    private UpdateInfo? _update;
    private string _announced = "";
    private bool _checking;
    private CancellationTokenSource? _download;

    private void InitUpdates()
    {
        UpdateStatus.Text = Loc.F($"Installiert: Version {Installer.Version}");
#if UPDATETEST
        if (UiPreview) return;
#endif
        _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };   // erst mal die Geräte verbinden lassen
        _updateTimer.Tick += async (_, _) =>
        {
            _updateTimer.Interval = TimeSpan.FromHours(6);
            if (_settings.AutoUpdateCheck && _download == null) await CheckForUpdate(manual: false);
        };
        _updateTimer.Start();
        Closed += (_, _) => _download?.Cancel();
    }

    private async void UpdateCheck_Click(object sender, RoutedEventArgs e) => await CheckForUpdate(manual: true);

    private async Task CheckForUpdate(bool manual)
    {
        if (_checking || _download != null) return;
        _checking = true;
        UpdateCheckButton.IsEnabled = false;
        if (manual) UpdateStatus.Text = Loc.T("Suche …");
        try
        {
            _update = await GitHubProject.CheckAsync(Installer.Version);
            ShowUpdate();
            if (_update != null && !manual && _announced != _update.Version)
            {
                _announced = _update.Version;
                _tray?.ShowBalloonTip(6000, Loc.F($"RGB Unifier {_update.Version} ist da"), Loc.T("Fenster öffnen und oben auf „Update“ klicken."), System.Windows.Forms.ToolTipIcon.Info);
            }
        }
        catch (Exception ex)
        {
            DiagLog.Add("Update-Suche", ex);
            if (manual) UpdateStatus.Text = Loc.T("Suche ging nicht: ") + (ex is IOException ? ex.Message : Loc.T("keine Verbindung zu GitHub."));
        }
        finally
        {
            _checking = false;
            UpdateCheckButton.IsEnabled = true;
        }
    }

    private void ShowUpdate()
    {
        UpdateButton.Visibility = _update == null ? Visibility.Collapsed : Visibility.Visible;
        if (_update == null)
        {
            UpdateStatus.Text = Loc.F($"Version {Installer.Version} ist die neueste (geprüft um {DateTime.Now:HH:mm} Uhr).");
            return;
        }
        UpdateButton.Content = Loc.F($"Update auf {_update.Version}");
        string notes = _update.Notes.Replace("#", "").Replace("*", "").Trim();
        UpdateButton.ToolTip = Tip(Loc.T("Lädt die neue Version und startet neu. Deine Einstellungen bleiben.") + (notes.Length > 0 ? "\n\n" + Shorten(notes, 500) : ""));
        UpdateStatus.Text = Loc.F($"Version {_update.Version} ist da (installiert: {Installer.Version}). Klick oben auf „Update“.");
    }

    private async void UpdateButton_Click(object sender, RoutedEventArgs e)
    {
        if (_update == null || _download != null) return;
        if (!Installer.IsSingleFile)
        {
            // selbst gebaute Version: die lässt sich nicht durch die fertige Datei ersetzen
            GitHubProject.Open(GitHubProject.Page + "/releases/latest");
            return;
        }
        _download = new CancellationTokenSource();
        UpdateButton.IsEnabled = false;
        try
        {
            UpdateButton.Content = Loc.T("Lädt … 0 %");
            int last = 0;
            string path = await GitHubProject.DownloadAsync(_update, p =>
            {
                int percent = (int)(p * 100);
                if (percent == last) return;
                last = percent;
                Dispatcher.BeginInvoke(() => { if (_download != null) UpdateButton.Content = Loc.F($"Lädt … {percent} %"); });
            }, _download.Token);
            UpdateButton.Content = Loc.T("Startet neu …");
            SaveSettings();
            // die neue Kopie bittet diese hier, sich zu beenden, ersetzt sie und startet sich dann selbst
            Process.Start(new ProcessStartInfo(path, Installer.UpdateFlag) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(path)! });
        }
        catch (Exception ex)
        {
            _download = null;
            if (!IsLoaded) return;
            DiagLog.Add("Update", ex);
            UpdateButton.Content = Loc.T("Nochmal versuchen");
            UpdateButton.IsEnabled = true;
            UpdateStatus.Text = Loc.T("Update hat nicht geklappt: ") + (ex is OperationCanceledException ? Loc.T("Verbindung unterbrochen.") : ex.Message);
        }
    }

    // ======================================================================
    // Feedback
    // ======================================================================

    private void FeedbackButton_Click(object sender, RoutedEventArgs e)
    {
        ShowSettings(true);
        if (TabFeedback.IsChecked == true) LoadFeedback(); else TabFeedback.IsChecked = true;
        FeedbackBox.Focus();
    }

    // Inhalt des Fehlercodes: bleibt bis zum Abschicken gleich, damit „Inhalt ansehen“ genau das zeigt, was mitgeht
    private string? _feedbackReport;
    private string FeedbackReport() => _feedbackReport ??= DiagnosticReport.Build(_engine, _settings, forPublic: true);

    private void FeedbackBug_Changed(object sender, RoutedEventArgs e)
    {
        if (FeedbackReportRow != null) FeedbackReportRow.Visibility = FeedbackBug.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void FeedbackReport_Click(object sender, RoutedEventArgs e) => _feedbackReport = null;   // frisch angehakt = frischer Stand

    private void FeedbackReportShow_Click(object sender, RoutedEventArgs e)
    {
        try { new ErrorCodeWindow(FeedbackReport()) { Owner = this }.ShowDialog(); }
        catch (Exception ex) { FeedbackStatus.Text = Loc.T("Fehlercode ging nicht: ") + ex.Message; }
    }

    private (string Title, string Body)? FeedbackText()
    {
        string text = FeedbackBox.Text.Trim();
        if (text.Length == 0) { FeedbackStatus.Text = Loc.T("Schreib erst etwas in das Feld."); return null; }
        string kind = FeedbackBug.IsChecked == true ? "Problem" : FeedbackPraise.IsChecked == true ? Loc.T("Lob") : Loc.T("Idee");
        string title = $"{kind}: {Shorten(text.Split('\n')[0].Trim(), 60)}";
        if (FeedbackInfoCheck.IsChecked == true)
        {
            var devices = _engine.Devices.Select(d => $"{d.Manufacturer} {d.Name}").Distinct().ToList();
            text += $"\n\n---\nRGB Unifier {Installer.Version}, Windows {Environment.OSVersion.Version.Build}"
                  + (devices.Count > 0 ? Loc.T("\nGeräte: ") + string.Join(", ", devices) : "");
        }
        if (FeedbackBug.IsChecked == true && FeedbackReportCheck.IsChecked == true)
        {
            try { text += $"\n\n{Loc.T("Fehlercode:")}\n```\n{ErrorCode.Create(FeedbackReport())}\n```"; }
            catch (Exception ex)
            {
                DiagLog.Add("Fehlercode", ex);
                FeedbackStatus.Text = Loc.T("Fehlercode ging nicht: ") + ex.Message;
                return null;
            }
        }
        return (title, text);
    }

    private void FeedbackSend_Click(object sender, RoutedEventArgs e)
    {
        if (FeedbackText() is not var (title, body)) return;
        try
        {
            string url = GitHubProject.FeedbackUrl(title, body);
            bool tooLong = url.Length > 7000;   // sehr lange Adressen lehnt GitHub ab
            if (tooLong)
            {
                Clipboard.SetText(body);
                url = GitHubProject.FeedbackUrl(title, Loc.T("(Text ist kopiert: hier mit Strg+V einfügen)"));
            }
            GitHubProject.Open(url);
            _feedbackReport = null;
            FeedbackStatus.Text = tooLong
                ? Loc.T("GitHub ist im Browser offen. Dein Text war zu lang für den Link und ist kopiert: dort mit Strg+V einfügen und auf „Create“ klicken.")
                : Loc.T("GitHub ist im Browser offen. Dort auf „Create“ klicken, dann ist dein Feedback da.");
        }
        catch (Exception ex) { FeedbackStatus.Text = Loc.T("Browser ließ sich nicht öffnen: ") + ex.Message; }
    }

    private void FeedbackCopy_Click(object sender, RoutedEventArgs e)
    {
        if (FeedbackText() is not var (title, body)) return;
        try { Clipboard.SetText(title + "\n\n" + body); FeedbackStatus.Text = Loc.T("Kopiert. Jetzt zum Beispiel in WhatsApp einfügen."); }
        catch { FeedbackStatus.Text = Loc.T("Kopieren ging gerade nicht, bitte nochmal versuchen."); }
    }

    private void FeedbackReload_Click(object sender, RoutedEventArgs e) => LoadFeedback();

    private async void LoadFeedback()
    {
        void Message(string text)
        {
            FeedbackList.Children.Clear();
            FeedbackList.Children.Add(new TextBlock { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("Muted") });
        }
#if UPDATETEST
        if (UiPreview) { Message("Noch kein Feedback."); return; }
#endif
        Message(Loc.T("Lädt …"));
        try
        {
            var items = await GitHubProject.FeedbackAsync();
            if (items.Count == 0) { Message(Loc.T("Noch kein Feedback.")); return; }
            FeedbackList.Children.Clear();
            foreach (var item in items.Take(20))
            {
                var text = new StackPanel();
                text.Children.Add(new TextBlock { Text = item.Title, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
                text.Children.Add(new TextBlock
                {
                    Text = $"{item.Date:dd.MM.yyyy} · {(item.Done ? Loc.T("erledigt") : Loc.T("offen"))}" + (item.Comments > 0 ? Loc.F($" · {item.Comments} Antworten") : ""),
                    FontSize = 11, Foreground = (Brush)FindResource("Muted"),
                });
                var b = new Button { Style = (Style)FindResource("MenuEintrag"), Content = text, HorizontalContentAlignment = HorizontalAlignment.Stretch, ToolTip = Tip(Shorten(item.Text, 400)) };
                b.Click += (_, _) => GitHubProject.Open(item.Url);
                FeedbackList.Children.Add(b);
            }
        }
        catch (Exception ex)
        {
            DiagLog.Add("Feedback", ex);
            Message(ex is IOException ? ex.Message : Loc.T("Feedback ließ sich nicht laden. Bist du online?"));
        }
    }

    /// <summary>Verwendete Software und ihre Lizenzen zeigen.</summary>
    private void Licenses_Click(object sender, RoutedEventArgs e) => new LicenseWindow { Owner = this }.ShowDialog();
}
