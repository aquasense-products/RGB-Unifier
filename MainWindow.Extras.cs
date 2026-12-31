using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using WpfColor = System.Windows.Media.Color;

namespace RgbZentrale;

/// <summary>
/// Extras: Mikrofon-Anzeige, Shortcut-Helfer, PC-Auslastung, Benachrichtigungen, Licht aus bei Sperre,
/// Nachtmodus, Programm-Profile, Szenen, Timer und globale Tastenkürzel.
/// </summary>
public partial class MainWindow
{
    private MicMuteWatcher? _mic;
    private NotificationWatcher? _notify;
    private ProfileWatcher? _profileWatcher;
    private DispatcherTimer? _statusTimer;
    private IntPtr _hwnd;
    private bool _locked, _displayOff, _suspended;
    private IntPtr _powerNotify;

    // ======================================================================
    // Start / Ende
    // ======================================================================

    private void InitExtras()
    {
        Tagline.Text = $"v{Installer.Version}";
        InstallButton.Visibility = Installer.IsSingleFile && !Installer.RunningInstalled ? Visibility.Visible : Visibility.Collapsed;
        Closed += (_, _) => Application.Current.Shutdown();   // Fenster wirklich zu (z. B. Abmelden) → App ganz beenden

        ExtrasToUi();
        NotifyPickButton.ToolTip = Tip(Loc.T("Apps, die gerade Benachrichtigungen im Info-Center haben"));

        foreach (var p in _settings.Profiles) p.FillFrom(_settings);

        ApplyExtras();
        UpdateNightLabels();
        BuildNotifyList();

        _profileWatcher = new ProfileWatcher(() => _settings.Profiles.ToList());
        _profileWatcher.Changed += p => Dispatcher.BeginInvoke(() => { _watched = p; RefreshOverride(); });

        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _statusTimer.Tick += (_, _) =>
        {
            UpdateExtraStatus();
#if UPDATETEST
            if (UiPreview) return;
#endif
            ScheduleTick(DateTime.Now);
            LoopTick(DateTime.Now);
        };
        _statusTimer.Start();

        Microsoft.Win32.SystemEvents.SessionSwitch += OnSessionSwitch;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaysChanged;
        // Geräte kamen dazu oder wurden neu verbunden (ASUS braucht oft länger, iCUE nach dem Entsperren)
        _engine.DevicesReplaced += () => Dispatcher.BeginInvoke(() =>
        {
            ApplyDeviceSettings();   // gespeicherte An/Aus-Schalter und Anordnung auch für die neuen Geräte
            ShowStatuses(connecting: false);
            RefreshDevices();
            Rebase();
        });
        _engine.StatusesChanged += () => Dispatcher.BeginInvoke(() => ShowStatuses(connecting: false));
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
            var guid = ConsoleDisplayState;
            _powerNotify = RegisterPowerSettingNotification(_hwnd, ref guid, 0);
            UpdateHotkeys();
        };
    }

    private void ExtrasToUi()
    {
        MicCheck.IsChecked = _settings.MicIndicator;
        HelperCheck.IsChecked = _settings.ModifierHelp;
        CapsCheck.IsChecked = _settings.CapsLight;
        LoadCheck.IsChecked = _settings.LoadBar;
        LoadSplitCheck.IsChecked = _settings.LoadSplit;
        NotifyCheck.IsChecked = _settings.NotifyFlash;
        DarkCheck.IsChecked = _settings.DarkWhenLocked;
        NightCheck.IsChecked = _settings.NightDim;
        NightFromSlider.Value = Math.Clamp(_settings.NightFrom, 0, 23);
        NightToSlider.Value = Math.Clamp(_settings.NightTo, 0, 23);
        NightLevelSlider.Value = Math.Clamp(_settings.NightBrightness, 0, 1) * 100;
        HotkeyCheck.IsChecked = _settings.Hotkeys;
        AutoUpdateCheck.IsChecked = _settings.AutoUpdateCheck;
        StartLogoCheck.IsChecked = _settings.StartAnimation;
    }

    private void DisposeExtras()
    {
        Microsoft.Win32.SystemEvents.SessionSwitch -= OnSessionSwitch;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaysChanged;
        _statusTimer?.Stop();
        _idleTimer?.Stop();
        _updateTimer?.Stop();
        _timerTick?.Stop();
        _profileWatcher?.Dispose();
        _mic?.Dispose();
        _notify?.Dispose();
        SetHotkeys(false);
        if (_powerNotify != IntPtr.Zero) UnregisterPowerSettingNotification(_powerNotify);
    }

    private DispatcherTimer? _saveTimer;

    /// <summary>Änderung kurz danach speichern (gebündelt, damit ein Schieberegler nicht hundertmal schreibt).</summary>
    private void SaveSoon()
    {
        if (_loading) return;
        if (_saveTimer == null)
        {
            _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveSettings(); };
        }
        _saveTimer.Stop();
        _saveTimer.Start();
        _historyTimer.Stop();
        _historyTimer.Start();
    }

    // ======================================================================
    // Hilfe: Testbild, Fehlerbericht und Logitech neu verbinden
    // ======================================================================

    private void TestPattern_Click(object sender, RoutedEventArgs e)
    {
        _engine.StartTestPattern();
        HelpStatus.Text = Loc.T("Testbild läuft: 0–2 s rot, 2–4 s grün, 4–6 s blau, 6–10 s Balken links → rechts, 10–14 s Balken oben → unten, dann weiß.");
    }

    private void Help_Click(object sender, RoutedEventArgs e) => OpenHelp(null);

    /// <summary>Hilfe-Fenster mit Anleitungen öffnen, optional gleich bei einer Marke.</summary>
    public void OpenHelp(string? brand)
    {
        var help = new HelpWindow(_engine.Statuses, brand);
        if (IsVisible) help.Owner = this;
        else help.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        help.Show();
    }

    private void LogitechAgain_Click(object sender, RoutedEventArgs e)
    {
        bool connected = _engine.LogitechConnected;
        _engine.RequestLogitechReconnect("Knopf gedrückt");
        HelpStatus.Text = connected
            ? Loc.T("Logitech wird neu verbunden, das Licht kann kurz flackern. Bleibt es stehen: G Hub beenden und neu starten.")
            : Loc.T("Gerade läuft kein Logitech-Gerät über G Hub. Bitte G Hub starten, die Geräte kommen dann von selbst dazu.");
    }

    private void Report_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            SaveSettings();
            string path = DiagnosticReport.Write(_engine, _settings);
            HelpStatus.Text = Loc.T("Gespeichert auf dem Desktop: „RGB Unifier Fehlerbericht.txt“ – diese Datei verschicken.");
            Process.Start("explorer.exe", $"/select,\"{path}\"");
        }
        catch (Exception ex)
        {
            HelpStatus.Text = Loc.T("Fehlerbericht ging nicht: ") + ex.Message;
        }
    }

    /// <summary>Freunde-Version ohne Installation gestartet: jetzt doch installieren.</summary>
    private void InstallButton_Click(object sender, RoutedEventArgs e)
    {
        try { Installer.Install(desktopShortcut: true); }
        catch (Exception ex)
        {
            MessageBox.Show(Loc.T("Installieren hat nicht geklappt:\n") + ex.Message, "RGB Unifier", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        _reallyExit = true;
        Close();   // Licht an die Hersteller-Programme zurückgeben, Einstellungen speichern
        ((App)Application.Current).RestartInstalled();
    }

    /// <summary>Haken in der Oberfläche → Lichtsteuerung, Wächter an/aus, speichern.</summary>
    private void Extras_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        ApplyExtras();
        SaveSettings();
    }

    private void ApplyExtras()
    {
        _engine.MicIndicator = MicCheck.IsChecked == true;
        _engine.ModifierHelp = HelperCheck.IsChecked == true;
        _engine.CapsLight = CapsCheck.IsChecked == true;
        ShowCapsColor();
        _engine.LoadBar = LoadCheck.IsChecked == true;
        _engine.LoadSplit = LoadSplitCheck.IsChecked == true;
        LoadSplitCheck.IsEnabled = _engine.LoadBar;
        LoadSplitCheck.Opacity = _engine.LoadBar ? 1 : 0.45;
        _engine.NightDim = NightCheck.IsChecked == true;
        UpdateDark();

        // Wächter laufen, sobald die allgemeine Einstellung oder ein Programm-Profil sie braucht
        bool mic = _engine.MicIndicator || _settings.Profiles.Any(p => p.MicIndicator == true);
        if (mic && _mic == null)
        {
            _mic = new MicMuteWatcher();
            _mic.Changed += muted => _engine.MicMuted = muted;
        }
        else if (!mic && _mic != null)
        {
            _mic.Dispose();
            _mic = null;
            _engine.MicMuted = false;
        }

        bool notify = NotifyCheck.IsChecked == true || _settings.Profiles.Any(p => p.NotifyFlash == true);
        if (notify && _notify == null)
        {
            _notify = new NotificationWatcher(() => _settings.NotifyRules.ToList());
            _notify.Flash += color => { if (_engine.Active?.NotifyFlash ?? _settings.NotifyFlash) _engine.Flash(color); };
        }
        else if (!notify && _notify != null)
        {
            _notify.Dispose();
            _notify = null;
        }

        if (_hwnd != IntPtr.Zero) UpdateHotkeys();
        UpdateExtraStatus();
    }

    private void WriteExtrasToSettings()
    {
        _settings.MicIndicator = MicCheck.IsChecked == true;
        _settings.ModifierHelp = HelperCheck.IsChecked == true;
        _settings.CapsLight = CapsCheck.IsChecked == true;
        _settings.LoadBar = LoadCheck.IsChecked == true;
        _settings.LoadSplit = LoadSplitCheck.IsChecked == true;
        _settings.NotifyFlash = NotifyCheck.IsChecked == true;
        _settings.DarkWhenLocked = DarkCheck.IsChecked == true;
        _settings.NightDim = NightCheck.IsChecked == true;
        _settings.NightFrom = (int)NightFromSlider.Value;
        _settings.NightTo = (int)NightToSlider.Value;
        _settings.NightBrightness = NightLevelSlider.Value / 100;
        _settings.Hotkeys = HotkeyCheck.IsChecked == true;
        _settings.AutoUpdateCheck = AutoUpdateCheck.IsChecked == true;
        _settings.StartAnimation = StartLogoCheck.IsChecked == true;
    }

    private void UpdateExtraStatus()
    {
        if (_mic != null) MicStatus.Text = Loc.T("Esc und Headset leuchten rot, wenn du stummgeschaltet bist. Jetzt: ") + _mic.Status;
        else MicStatus.Text = Loc.T("Esc und Headset leuchten rot, wenn du in Discord, Windows oder am Headset stummgeschaltet bist.");
        NotifyStatus.Text = _notify == null ? Loc.T("aus") : _notify.Status == Loc.T("aktiv") ? Loc.T("aktiv – Farbpunkt anklicken öffnet die Farbauswahl.") : _notify.Status;
    }

    // ======================================================================
    // Nachtmodus
    // ======================================================================

    private void Night_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (NightFromValue == null || NightToValue == null || NightLevelValue == null) return;
        _engine.NightFrom = (int)NightFromSlider.Value;
        _engine.NightTo = (int)NightToSlider.Value;
        _engine.NightBrightness = NightLevelSlider.Value / 100;
        UpdateNightLabels();
        if (!_loading) SaveSettings();
    }

    private void UpdateNightLabels()
    {
        NightFromValue.Text = Loc.F($"{NightFromSlider.Value:0} Uhr");
        NightToValue.Text = Loc.F($"{NightToSlider.Value:0} Uhr");
        NightLevelValue.Text = $"{NightLevelSlider.Value:0} %";
    }

    // ======================================================================
    // Licht aus bei Sperre / Bildschirm aus / Energiesparen
    // ======================================================================

    private void OnSessionSwitch(object? sender, Microsoft.Win32.SessionSwitchEventArgs e)
    {
        if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionLock) _locked = true;
        else if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionUnlock)
        {
            _locked = false;
        }
        SessionLog.Write("Windows: " + e.Reason);
        Dispatcher.BeginInvoke(UpdateDark);
    }

    private void UpdateDark()
    {
        _engine.Dark = DarkCheck.IsChecked == true && (_locked || _displayOff || _suspended);
        UpdateKeyHook();
    }

    private static Guid ConsoleDisplayState = new("6FE69556-704A-47A0-8F24-C28D936FDA47");

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_POWERBROADCAST = 0x218, WM_HOTKEY = 0x312, WM_ENTERSIZEMOVE = 0x231, WM_EXITSIZEMOVE = 0x232;
        if (msg == WM_ENTERSIZEMOVE) _moving = true;          // Fenster wird gezogen: Oberfläche pausieren
        else if (msg == WM_EXITSIZEMOVE) _moving = false;
        else if (msg == WM_POWERBROADCAST)
        {
            int ev = wParam.ToInt32();
            if (ev == 0x4) { _suspended = true; SessionLog.Write("Energiesparen"); }
            else if (ev is 0x7 or 0x12)
            {
                if (_suspended)
                {
                    SessionLog.Write("aufgewacht");
                    _engine.RequestLogitechReconnect("nach dem Energiesparen", 5);   // G Hub und Empfänger brauchen einen Moment
                    _engine.RefreshAsusDirect();
                }
                _suspended = false;
            }
            else if (ev == 0x8013 && lParam != IntPtr.Zero)            // Einstellung geändert: Bildschirm an/aus
            {
                int state = Marshal.ReadInt32(lParam, 20);   // Guid (16 Byte) + Länge (4 Byte), dann: 0 = aus, 1 = an, 2 = gedimmt
                bool off = state == 0;
                if (off != _displayOff)
                {
                    SessionLog.Write(off ? "Bildschirm aus" : "Bildschirm an");
                }
                _displayOff = off;
            }
            UpdateDark();
        }
        else if (msg == WM_HOTKEY)
        {
            OnHotkey(wParam.ToInt32());
            handled = true;
        }
        return IntPtr.Zero;
    }

    [DllImport("user32.dll")] private static extern IntPtr RegisterPowerSettingNotification(IntPtr hwnd, ref Guid setting, int flags);
    [DllImport("user32.dll")] private static extern bool UnregisterPowerSettingNotification(IntPtr handle);

    // ======================================================================
    // Globale Tastenkürzel
    // ======================================================================

    private void UpdateHotkeys()
    {
        if (_capture != null) return;   // gerade wird eine neue Kombination gedrückt
        SetHotkeys(HotkeyCheck.IsChecked == true);
        BuildHotkeyRows();
    }

    private void SetHotkeys(bool on)
    {
        HotkeyStatus.Text = Loc.T("Zum Ändern eine Kombination anklicken. Ab zwei Favoriten wechseln die Effekt-Kürzel nur zwischen diesen.");
#if UPDATETEST
        if (UiPreview) return;   // die echte App hat diese Kürzel gerade
#endif
        if (_hwnd == IntPtr.Zero) return;
        foreach (var a in HotkeyAction.All) UnregisterHotKey(_hwnd, a.Id);
        _hotkeyTaken = new();
        if (!on) return;
        foreach (var a in HotkeyAction.All)
            if (ComboOf(a) is { } c && !RegisterHotKey(_hwnd, a.Id, c.Mods, c.Vk)) _hotkeyTaken.Add(a.Id);
    }

    private void OnHotkey(int id)
    {
        switch (id)
        {
            case 1: BrightnessSlider.Value = Math.Min(100, BrightnessSlider.Value + 10); break;
            case 2: BrightnessSlider.Value = Math.Max(0, BrightnessSlider.Value - 10); break;
            case 3: StepEffect(-1); break;
            case 4: StepEffect(+1); break;
            case 5: TogglePower(); break;
            case 6: SelectProfileTab((_settings.ActiveUsageProfile + 1) % _settings.UsageProfiles.Count); break;
        }
        ShowHotkeyResult(id);
        SaveSoon();
    }

    private void StepEffect(int dir)
    {
        SelectTarget(null);   // Tastenkürzel meinen immer alle Geräte
        var keys = AllKeys().ToList();
        // ab zwei Favoriten nur noch zwischen diesen wechseln
        var favorites = keys.Where(IsFavorite).ToList();
        if (favorites.Count >= 2) keys = favorites;
        int i = keys.IndexOf(CurrentKey);
        string next = i < 0 ? keys[dir > 0 ? 0 : ^1] : keys[(i + dir + keys.Count) % keys.Count];
        if (_tiles.TryGetValue(next, out var tile)) tile.IsChecked = true;
    }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hwnd, int id);

    // ======================================================================
    // Kleine Bausteine: Auswahl-Liste, Listenzeile, Farbpunkt
    // ======================================================================

    private void ShowPicker(FrameworkElement anchor, IList<(string Text, Action Pick)> items, string empty)
    {
        var panel = new StackPanel();
        var popup = new Popup
        {
            PlacementTarget = anchor, Placement = PlacementMode.Bottom, StaysOpen = false,
            AllowsTransparency = true, PopupAnimation = PopupAnimation.Fade, VerticalOffset = 4,
        };
        foreach (var (text, pick) in items)
        {
            var b = new Button
            {
                Style = (Style)FindResource("MenuEintrag"),
                Content = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis },
            };
            b.Click += (_, _) => { popup.IsOpen = false; pick(); };
            panel.Children.Add(b);
        }
        if (items.Count == 0)
            panel.Children.Add(new TextBlock { Text = empty, Foreground = (Brush)FindResource("Muted"), FontSize = 12, Margin = new Thickness(10, 6, 10, 6), TextWrapping = TextWrapping.Wrap });

        popup.Child = new Border
        {
            Background = new SolidColorBrush(WpfColor.FromArgb(0xF4, 0x17, 0x1A, 0x21)),
            BorderBrush = new SolidColorBrush(WpfColor.FromArgb(0x30, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(4),
            MinWidth = 220, MaxWidth = 340,
            Child = new ScrollViewer { MaxHeight = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = panel },
        };
        popup.IsOpen = true;
    }

    private FrameworkElement ListRow(UIElement? left, UIElement middle, Action remove)
    {
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4), LastChildFill = true };
        var x = new Button { Style = (Style)FindResource("KnopfKlein"), Content = "×", Padding = new Thickness(8, 1, 8, 2), ToolTip = Tip(Loc.T("Entfernen")) };
        x.Click += (_, _) => remove();
        DockPanel.SetDock(x, Dock.Right);
        row.Children.Add(x);
        if (left != null)
        {
            DockPanel.SetDock(left, Dock.Left);
            row.Children.Add(left);
        }
        row.Children.Add(middle);
        return row;
    }

    private static Border Dot(string hex, double size = 12)
    {
        var c = Settings.FromHex(hex, (128, 128, 128));
        return new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(WpfColor.FromRgb(c.R, c.G, c.B)),
            BorderBrush = new SolidColorBrush(WpfColor.FromArgb(0x50, 255, 255, 255)), BorderThickness = new Thickness(1),
        };
    }

    private TextBlock RowText(string text) => new()
    {
        Text = text, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
        Foreground = (Brush)FindResource("Text2"),
    };

    // ======================================================================
    // Benachrichtigungen
    // ======================================================================

    private void BuildNotifyList()
    {
        NotifyList.Children.Clear();
        foreach (var rule in _settings.NotifyRules.ToList())
        {
            var dot = Dot(rule.Color, 14);
            dot.Margin = new Thickness(0);
            var dotButton = new Button
            {
                Content = dot, Template = BareButton, Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = Tip(Loc.T("Farbe ändern")), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center,
            };
            System.Windows.Automation.AutomationProperties.SetName(dotButton, Loc.F($"Farbe für {rule.App} ändern"));
            dotButton.Click += (_, _) => ShowColorPicker(dotButton, rule.App, rule.Color, hex =>
            {
                rule.Color = hex;
                dot.Background = new SolidColorBrush((WpfColor)ColorConverter.ConvertFromString(hex));
                SaveSoon();
            }, done: () => _engine.Flash(Settings.FromHex(rule.Color, (255, 255, 255)), 1));   // beim Schließen zeigen, wie es aussieht
            NotifyList.Children.Add(ListRow(dotButton, RowText(rule.App), () =>
            {
                _settings.NotifyRules.Remove(rule);
                SaveSettings();
                BuildNotifyList();
            }));
        }
    }

    /// <summary>Knopf ohne eigenes Aussehen – zeigt nur seinen Inhalt (z. B. einen Farbpunkt).</summary>
    private static readonly ControlTemplate BareButton = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(
        "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'>" +
        "<Border Background='Transparent' Padding='2'><ContentPresenter/></Border></ControlTemplate>");

    /// <summary>
    /// Kleines Farbmenü: Vorlagen zum Anklicken, darunter eine eigene Farbe über Farbton + Sättigung
    /// oder als Code (#RRGGBB). Änderungen gelten sofort; beim Schließen wird done aufgerufen.
    /// </summary>
    private void ShowColorPicker(FrameworkElement anchor, string title, string currentHex, Action<string> pick, Action? done = null)
    {
        var popup = new Popup
        {
            PlacementTarget = anchor, Placement = PlacementMode.Bottom, StaysOpen = false,
            AllowsTransparency = true, PopupAnimation = PopupAnimation.Fade, VerticalOffset = 6, HorizontalOffset = -8,
        };
        var cur = Settings.FromHex(currentHex, (37, 211, 102));
        bool updating = false;

        var preview = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(9), Margin = new Thickness(0, 0, 10, 0),
            BorderBrush = new SolidColorBrush(WpfColor.FromArgb(0x50, 255, 255, 255)), BorderThickness = new Thickness(1) };
        var hexBox = new TextBox { Width = 92, Tag = "#RRGGBB", VerticalAlignment = VerticalAlignment.Center };
        var hue = new Slider { Minimum = 0, Maximum = 359, Margin = new Thickness(0, 4, 0, 0), Foreground = Brushes.Transparent };
        var sat = new Slider { Minimum = 0, Maximum = 100, Value = 100, Margin = new Thickness(0, 2, 0, 0), Foreground = Brushes.Transparent };
        var light = new Slider { Minimum = 10, Maximum = 100, Value = 100, Margin = new Thickness(0, 2, 0, 0), Foreground = Brushes.Transparent };
        var hueBrush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        foreach (var (c, o) in new[] { ("#FF0000", 0.0), ("#FFFF00", 1 / 6.0), ("#00FF00", 2 / 6.0), ("#00FFFF", 0.5), ("#0000FF", 4 / 6.0), ("#FF00FF", 5 / 6.0), ("#FF0000", 1.0) })
            hueBrush.GradientStops.Add(new GradientStop((WpfColor)ColorConverter.ConvertFromString(c), o));
        hue.Background = hueBrush;
        var satBrush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        satBrush.GradientStops.Add(new GradientStop(Colors.White, 0));
        satBrush.GradientStops.Add(new GradientStop(Colors.Red, 1));
        sat.Background = satBrush;
        var lightBrush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        lightBrush.GradientStops.Add(new GradientStop(WpfColor.FromRgb(25, 25, 25), 0));
        lightBrush.GradientStops.Add(new GradientStop(Colors.Red, 1));
        light.Background = lightBrush;

        void Show((byte R, byte G, byte B) c, bool fromSliders)
        {
            updating = true;
            var wc = WpfColor.FromRgb(c.R, c.G, c.B);
            preview.Background = new SolidColorBrush(wc);
            string hex = Settings.ToHex(c);
            if (!hexBox.IsKeyboardFocused) hexBox.Text = hex;
            if (!fromSliders)
            {
                var (h, s, v) = ToHsv(c);
                hue.Value = h; sat.Value = s * 100; light.Value = Math.Max(10, v * 100);
            }
            var pure = Effects.Hsv(hue.Value, 1, 1);
            satBrush.GradientStops[1].Color = WpfColor.FromRgb(B(pure.R), B(pure.G), B(pure.B));
            var full = Effects.Hsv(hue.Value, sat.Value / 100, 1);
            lightBrush.GradientStops[1].Color = WpfColor.FromRgb(B(full.R), B(full.G), B(full.B));
            updating = false;
            pick(hex);
        }

        void FromSliders(object? s, RoutedPropertyChangedEventArgs<double> e)
        {
            if (updating) return;
            var (r, g, b) = Effects.Hsv(hue.Value, sat.Value / 100, light.Value / 100);
            Show((B(r), B(g), B(b)), fromSliders: true);
        }
        hue.ValueChanged += FromSliders;
        sat.ValueChanged += FromSliders;
        light.ValueChanged += FromSliders;
        hexBox.TextChanged += (_, _) =>
        {
            if (updating) return;
            string t = hexBox.Text.Trim();
            if (!t.StartsWith('#')) t = "#" + t;
            if (t.Length == 7 && int.TryParse(t[1..], System.Globalization.NumberStyles.HexNumber, null, out _))
                Show(Settings.FromHex(t, cur), fromSliders: false);
        };

        // Vorlagen
        var swatches = new WrapPanel { Width = 8 * 28 };
        foreach (var hex in Presets.Append("#25D366").Append("#5865F2").Distinct())
        {
            var c = Settings.FromHex(hex, (0, 0, 0));
            var sw = new Border
            {
                Width = 22, Height = 22, Margin = new Thickness(0, 0, 6, 6), CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(WpfColor.FromRgb(c.R, c.G, c.B)), Cursor = System.Windows.Input.Cursors.Hand,
                BorderBrush = new SolidColorBrush(WpfColor.FromArgb(0x40, 255, 255, 255)), BorderThickness = new Thickness(1),
                ToolTip = Tip(hex),
            };
            sw.MouseEnter += (_, _) => sw.BorderBrush = Brushes.White;
            sw.MouseLeave += (_, _) => sw.BorderBrush = new SolidColorBrush(WpfColor.FromArgb(0x40, 255, 255, 255));
            sw.MouseLeftButtonUp += (_, _) => Show(c, fromSliders: false);
            swatches.Children.Add(sw);
        }

        TextBlock Label(string t, double top = 8) => new() { Text = t, FontSize = 11, Foreground = (Brush)FindResource("Muted"), Margin = new Thickness(0, top, 0, 0) };
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(preview, Dock.Left);
        head.Children.Add(preview);
        head.Children.Add(new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = Loc.F($"Farbe für {title}"), FontWeight = FontWeights.SemiBold, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis },
                new TextBlock { Text = Loc.T("Vorlage anklicken oder eigene Farbe mischen"), FontSize = 11, Foreground = (Brush)FindResource("Muted"), TextWrapping = TextWrapping.Wrap },
            },
        });

        var codeRow = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var ok = new Button { Style = (Style)FindResource("KnopfKlein"), Content = Loc.T("Fertig"), Margin = new Thickness(8, 0, 0, 0) };
        ok.Click += (_, _) => popup.IsOpen = false;
        DockPanel.SetDock(ok, Dock.Right);
        codeRow.Children.Add(ok);
        codeRow.Children.Add(new TextBlock { Text = "Code", FontSize = 11, Foreground = (Brush)FindResource("Muted"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        codeRow.Children.Add(hexBox);

        var panel = new StackPanel { Width = 8 * 28 };
        panel.Children.Add(head);
        panel.Children.Add(swatches);
        panel.Children.Add(Label(Loc.T("Eigene Farbe: Farbton"), 4));
        panel.Children.Add(hue);
        panel.Children.Add(Label(Loc.T("Sättigung")));
        panel.Children.Add(sat);
        panel.Children.Add(Label(Loc.T("Helligkeit")));
        panel.Children.Add(light);
        panel.Children.Add(codeRow);

        popup.Child = new Border
        {
            Background = new SolidColorBrush(WpfColor.FromArgb(0xF6, 0x17, 0x1A, 0x21)),
            BorderBrush = new SolidColorBrush(WpfColor.FromArgb(0x30, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 12, 14, 12),
            Child = panel,
        };
        popup.Closed += (_, _) => done?.Invoke();

        updating = true;
        var (h0, s0, v0) = ToHsv(cur);
        hue.Value = h0; sat.Value = s0 * 100; light.Value = Math.Max(10, v0 * 100);
        hexBox.Text = Settings.ToHex(cur);
        preview.Background = new SolidColorBrush(WpfColor.FromRgb(cur.R, cur.G, cur.B));
        var p0 = Effects.Hsv(h0, 1, 1);
        satBrush.GradientStops[1].Color = WpfColor.FromRgb(B(p0.R), B(p0.G), B(p0.B));
        var f0 = Effects.Hsv(h0, s0, 1);
        lightBrush.GradientStops[1].Color = WpfColor.FromRgb(B(f0.R), B(f0.G), B(f0.B));
        updating = false;
        popup.IsOpen = true;
    }

    private static (double H, double S, double V) ToHsv((byte R, byte G, byte B) c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        double h = d == 0 ? 0 : max == r ? 60 * (((g - b) / d) % 6) : max == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4);
        if (h < 0) h += 360;
        return (h, max == 0 ? 0 : d / max, max);
    }

    private void AddNotifyApp(string app)
    {
        app = app.Trim();
        if (app.Length == 0 || _settings.NotifyRules.Any(r => r.App.Equals(app, StringComparison.OrdinalIgnoreCase))) return;
        string color = Presets[(_settings.NotifyRules.Count * 5 + 7) % Presets.Length];
        _settings.NotifyRules.Add(new NotifyRule { App = app, Color = color });
        SaveSettings();
        BuildNotifyList();
    }

    private void NotifyAdd_Click(object sender, RoutedEventArgs e)
    {
        AddNotifyApp(NotifyAppBox.Text);
        NotifyAppBox.Text = "";
    }

    private void NotifyPick_Click(object sender, RoutedEventArgs e)
    {
        var apps = (_notify?.KnownApps ?? Array.Empty<string>())
            .Where(a => !_settings.NotifyRules.Any(r => r.App.Equals(a, StringComparison.OrdinalIgnoreCase)))
            .Select(a => (a, (Action)(() => AddNotifyApp(a)))).ToList();
        ShowPicker((FrameworkElement)sender, apps,
            _notify == null ? Loc.T("Erst „Aufblitzen bei Benachrichtigungen“ einschalten.")
                            : Loc.T("Gerade liegen keine Benachrichtigungen im Info-Center. Namen einfach links eintippen."));
    }

    // ======================================================================
    // Programm-Profile
    // ======================================================================

    private async void ProfileAdd_Click(object sender, RoutedEventArgs e)
    {
        var anchor = (FrameworkElement)sender;
        var skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "explorer", "ApplicationFrameHost", "TextInputHost", "SystemSettings", "ShellExperienceHost", "SearchHost",
            "StartMenuExperienceHost", "LockApp", "RGB Unifier",
        };
        var running = await Task.Run(() => Process.GetProcesses()
            .Select(p =>
            {
                try { return p.MainWindowHandle != IntPtr.Zero && p.MainWindowTitle.Length > 0 ? (p.ProcessName, p.MainWindowTitle) : (null, null); }
                catch { return (null, null); }
            })
            .Where(x => x.ProcessName != null && !skip.Contains(x.ProcessName))
            .GroupBy(x => x.ProcessName!, StringComparer.OrdinalIgnoreCase)
            .Select(g => (Name: g.Key, Title: g.First().MainWindowTitle!))
            .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ToList());

        var items = running
            .Where(r => !_settings.Profiles.Any(p => p.Process.Equals(r.Name, StringComparison.OrdinalIgnoreCase)))
            .Select(r => ($"{r.Name}  ·  {Shorten(r.Title, 40)}", (Action)(() => AddProfile(r.Name)))).ToList();
        ShowPicker(anchor, items, Loc.T("Kein passendes Programm offen. Starte das Programm (z. B. dein Spiel) und versuch es nochmal."));
    }

    private static string Shorten(string s, int max) => s.Length > max ? s[..max] + "…" : s;

    // ======================================================================
    // Timer
    // ======================================================================

    private readonly Queue<(double Minutes, (byte R, byte G, byte B) Color, string Label)> _timerSteps = new();
    private DispatcherTimer? _timerTick;
    private DateTime _timerEnd;
    private string _timerLabel = "";
    private (byte R, byte G, byte B) _timerColor;

    private void TimerPomodoro_Click(object sender, RoutedEventArgs e) => StartPomodoro();
    private void TimerMinutes_Click(object sender, RoutedEventArgs e) => StartMinutes(double.Parse((string)((Button)sender).Tag));
    private void TimerStop_Click(object sender, RoutedEventArgs e) => StopTimer(finished: false);

    private void StartPomodoro() =>
        StartTimers((25, (255, 70, 60), Loc.T("Arbeitszeit")), (5, (0, 220, 110), Loc.T("Pause")));

    private void StartMinutes(double minutes) => StartTimers((minutes, (60, 170, 255), $"Timer {minutes:0} min"));

    private void StartTimers(params (double Minutes, (byte R, byte G, byte B) Color, string Label)[] steps)
    {
        _timerSteps.Clear();
        foreach (var s in steps) _timerSteps.Enqueue(s);
        if (_timerTick == null)
        {
            _timerTick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _timerTick.Tick += (_, _) => TimerTick();
        }
        NextTimerStep();
        _timerTick.Start();
    }

    private void NextTimerStep()
    {
        if (_timerSteps.Count == 0) { StopTimer(finished: true); return; }
        var (minutes, color, label) = _timerSteps.Dequeue();
        _timerEnd = DateTime.Now.AddMinutes(minutes);
        _timerLabel = label;
        _timerColor = color;
        _engine.SetTimer(minutes * 60, color);
        UpdateTimerStatus();
    }

    private void TimerTick()
    {
        if (DateTime.Now >= _timerEnd)
        {
            _engine.Flash(_timerColor, 4);
            _tray?.ShowBalloonTip(4000, "RGB Unifier · Timer", Loc.F($"{_timerLabel} ist vorbei."), System.Windows.Forms.ToolTipIcon.Info);
            NextTimerStep();
            return;
        }
        UpdateTimerStatus();
    }

    private void UpdateTimerStatus()
    {
        var left = _timerEnd - DateTime.Now;
        if (left < TimeSpan.Zero) left = TimeSpan.Zero;
        string next = _timerSteps.Count > 0 ? Loc.F($", danach {_timerSteps.Peek().Label}") : "";
        TimerStatus.Text = Loc.F($"{_timerLabel}: noch {(int)left.TotalMinutes}:{left.Seconds:00}{next}");
        if (_tray?.ContextMenuStrip?.Items["timer"] is System.Windows.Forms.ToolStripMenuItem menu)
            menu.Text = $"Timer ({(int)left.TotalMinutes}:{left.Seconds:00})";
    }

    private void StopTimer(bool finished)
    {
        _timerSteps.Clear();
        _timerTick?.Stop();
        _engine.ClearTimer();
        TimerStatus.Text = finished ? Loc.T("Fertig! Nächster Timer?") : Loc.T("Kein Timer aktiv.");
        if (_tray?.ContextMenuStrip?.Items["timer"] is System.Windows.Forms.ToolStripMenuItem menu) menu.Text = "Timer";
    }

    // ======================================================================
    // Infobereich: Szenen- und Timer-Menü
    // ======================================================================

    private void RefreshTrayMenus()
    {
        var items = _tray?.ContextMenuStrip?.Items;
        if (items == null) return;

        if (items["profiles"] is System.Windows.Forms.ToolStripMenuItem profiles)
        {
            profiles.DropDownItems.Clear();
            for (int i = 0; i < _settings.UsageProfiles.Count; i++)
            {
                int index = i;
                var item = new System.Windows.Forms.ToolStripMenuItem(_settings.UsageProfiles[i].Name, null,
                    (_, _) => Dispatcher.Invoke(() => SelectProfileTab(index))) { Checked = i == _settings.ActiveUsageProfile };
                profiles.DropDownItems.Add(item);
            }
        }

        if (items["timer"] is System.Windows.Forms.ToolStripMenuItem timer && timer.DropDownItems.Count == 0)
        {
            timer.DropDownItems.Add("Pomodoro 25 / 5 min", null, (_, _) => Dispatcher.Invoke(StartPomodoro));
            foreach (int m in new[] { 5, 10, 15, 30, 60 })
            {
                int minutes = m;
                timer.DropDownItems.Add($"{m} min", null, (_, _) => Dispatcher.Invoke(() => StartMinutes(minutes)));
            }
            timer.DropDownItems.Add(new System.Windows.Forms.ToolStripSeparator());
            timer.DropDownItems.Add(Loc.T("Timer stoppen"), null, (_, _) => Dispatcher.Invoke(() => StopTimer(false)));
        }
    }
}
