using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WpfColor = System.Windows.Media.Color;
using WinForms = System.Windows.Forms;

namespace RgbZentrale;

/// <summary>
/// Kleine Helfer für den Alltag (seit 1.9): Favoriten, Rückgängig, Sichern und Teilen, eigene Tastenkürzel,
/// Einblendung, Profile nach Uhrzeit.
/// </summary>
public partial class MainWindow
{
    private void InitV19()
    {
        UndoButton.ToolTip = Tip(Loc.T("Letzte Änderung rückgängig machen (Strg+Z)"));
        System.Windows.Automation.AutomationProperties.SetName(UndoButton, Loc.T("Rückgängig"));
        OsdCheck.IsChecked = _settings.Osd;
        BuildHotkeyRows();
        ScheduleToUi();
        LoopToUi();
        PreviewKeyDown += V19KeyDown;
        PreviewMouseDown += (_, _) => StopCapture();
        Deactivated += (_, _) => StopCapture();
        _historyTimer.Tick += (_, _) =>
        {
            if (Mouse.LeftButton == MouseButtonState.Pressed) return;   // Regler wird noch gezogen: ein Schritt, nicht zwanzig
            Checkpoint();
        };
        Rebase();
    }

    private void V19KeyDown(object sender, KeyEventArgs e)
    {
        if (_capture != null) { CaptureKey(e); return; }
        // im Textfeld gehört Strg+Z dem Text
        if (Keyboard.Modifiers != ModifierKeys.Control || Keyboard.FocusedElement is TextBox { IsReadOnly: false }) return;
        if (e.Key == Key.Z) { Undo(); e.Handled = true; }
        else if (e.Key == Key.Y) { Redo(); e.Handled = true; }
    }

    // ======================================================================
    // Effekt-Favoriten
    // ======================================================================

    private bool IsFavorite(string key) => _settings.Favorites.Contains(key);

    private void ToggleFavorite(string key)
    {
        if (!_settings.Favorites.Remove(key)) _settings.Favorites.Add(key);
        SaveSoon();
        // erst nach dem Klick neu aufbauen – der Stern sitzt auf einer der Kacheln
        Dispatcher.BeginInvoke(() => { BuildEffectTiles(); RefreshLookEditors(); LoopToUi(); });
    }

    private string FavoriteText(string key) => IsFavorite(key) ? Loc.T("Aus Favoriten entfernen") : Loc.T("Zu Favoriten hinzufügen");

    /// <summary>Symbol der Kachel mit Stern oben rechts: bei Favoriten immer zu sehen, sonst beim Darüberfahren.</summary>
    private FrameworkElement TileIcon(FrameworkElement icon, string key, RadioButton tile)
    {
        bool on = IsFavorite(key);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        var glyph = IconText(on ? "\uE735" : "\uE734", 12);
        glyph.Foreground = new SolidColorBrush(on ? WpfColor.FromRgb(0xFF, 0xC8, 0x4A) : WpfColor.FromArgb(0xB0, 255, 255, 255));
        var star = new Button
        {
            Content = glyph, Template = BareButton, Cursor = Cursors.Hand, Focusable = false, Padding = new Thickness(0), Opacity = on ? 1 : 0,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 3, 3, 0),
            ToolTip = Tip(FavoriteText(key)),
        };
        System.Windows.Automation.AutomationProperties.SetName(star, FavoriteText(key));
        star.Click += (_, e) => { e.Handled = true; ToggleFavorite(key); };
        if (!on)
        {
            tile.MouseEnter += (_, _) => star.Opacity = 1;
            tile.MouseLeave += (_, _) => star.Opacity = 0;
        }
        return new Grid { Width = TileWidth - 2, Height = 56, Children = { icon, star } };
    }

    // ======================================================================
    // Rückgängig / Wiederholen
    // ======================================================================

    private const int MaxHistory = 50;
    private readonly List<string> _undo = new(), _redo = new();
    private string _baseline = "";
    private readonly DispatcherTimer _historyTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };

    // Bleibt beim Rückgängigmachen, wie es ist: nichts, was man als „Änderung am Licht“ versteht, oder es steckt schon im Gerät
    private static readonly string[] NotUndone =
    {
        nameof(Settings.Language), nameof(Settings.SkipInstallOffer), nameof(Settings.Gk61On), nameof(Settings.Gk61Light), nameof(Settings.IsyLight),
        nameof(Settings.DeviceOrder), nameof(Settings.AsusDirectOn), nameof(Settings.AsusHeaderLeds),
    };
    // Kein eigener Schritt: Profilwechsel und die Kopie des aktiven Profils
    private static readonly string[] NoStep =
    {
        nameof(Settings.ActiveUsageProfile), nameof(Settings.Mode), nameof(Settings.Color1), nameof(Settings.Color2), nameof(Settings.Speed),
        nameof(Settings.Brightness), nameof(Settings.Reverse), nameof(Settings.ShortcutKeys),
        nameof(Settings.KeyLayer), nameof(Settings.KeyColor), nameof(Settings.KeySpeed),
    };

    private static string Comparable(string json)
    {
        var node = JsonNode.Parse(json)!.AsObject();
        foreach (var key in NotUndone.Concat(NoStep)) node.Remove(key);
        return node.ToJsonString();
    }

    /// <summary>Hat sich seit dem letzten Mal etwas geändert, wird der Stand davor ein Schritt zum Zurückgehen.</summary>
    private void Checkpoint()
    {
        _historyTimer.Stop();
        if (_loading || _baseline == "") return;
        CollectSettings();
        string now = JsonSerializer.Serialize(_settings);
        if (now == _baseline) return;
        if (Comparable(now) != Comparable(_baseline))
        {
            _undo.Add(_baseline);
            if (_undo.Count > MaxHistory) _undo.RemoveAt(0);
            _redo.Clear();
        }
        _baseline = now;
        UpdateUndoButton();
    }

    /// <summary>Jetziger Stand gilt als Ausgangspunkt, ohne Schritt (z. B. neue Geräte haben ihren Platz bekommen).</summary>
    private void Rebase()
    {
        CollectSettings();
        _baseline = JsonSerializer.Serialize(_settings);
        UpdateUndoButton();
    }

    private void UpdateUndoButton()
    {
        UndoButton.IsEnabled = _undo.Count > 0;
        UndoButton.Opacity = _undo.Count > 0 ? 1 : 0.4;
    }

    private void Undo_Click(object sender, RoutedEventArgs e) => Undo();
    private void Undo() => Step(_undo, _redo, Loc.T("Rückgängig gemacht"), Loc.T("Nichts zum Rückgängigmachen"));
    private void Redo() => Step(_redo, _undo, Loc.T("Wiederhergestellt"), Loc.T("Nichts zum Wiederherstellen"));

    private void Step(List<string> from, List<string> to, string done, string nothing)
    {
        Checkpoint();   // gerade erst Geändertes zählt schon
        if (from.Count == 0) { ShowOsd(nothing); return; }
        string target = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add(_baseline);
        RestoreSettings(target);
        Rebase();
        SaveSettings();
        ShowOsd(done);
    }

    /// <summary>Früheren Stand übernehmen und die ganze Oberfläche danach richten.</summary>
    private void RestoreSettings(string json)
    {
        var old = JsonSerializer.Deserialize<Settings>(json)!;
        string? editId = _editing?.Id, backup = _editBackup;
        string back = _editReturnKey;
        _loading = true;
        try
        {
            if (_picking) SetPicking(false);
            _editing = null;
            EffectEditor.Visibility = Visibility.Collapsed;
            EffectEditor.Children.Clear();
            EffectBrowser.Visibility = Visibility.Visible;

            foreach (var p in typeof(Settings).GetProperties())
                if (p.CanWrite && p.GetMethod!.IsStatic == false && !NotUndone.Contains(p.Name)) p.SetValue(_settings, p.GetValue(old));

            MigrateUsageProfiles();
            ApplySettingsToEngine();
            BuildEffectTiles();
            ApplySettingsToUi();
            ExtrasToUi();
            ApplyExtras();
            UpdateNightLabels();
            BuildNotifyList();
            ApplyDeviceSettings();
            RefreshDevices();
            BuildProfileTabs();
            _editedProfile = _settings.Profiles.FirstOrDefault(p => p.Process == _editedProfile?.Process) ?? _settings.Profiles.FirstOrDefault();
            BuildProfileList();
            IdleToUi();
            Themes.Apply(_settings);
            BuildThemes();
            (_settings.DeviceIcons ? PreviewIcons : PreviewClassic).IsChecked = true;
            OsdCheck.IsChecked = _settings.Osd;
            BatteryToUi();
            BuildHotkeyRows();
            ScheduleToUi();
            LoopToUi();
            _scheduleDone = DueRule(ValidRules(), DateTime.Now)?.Key;   // Zurückgehen soll nicht gleich ein Profil umschalten
            if (editId != null && _settings.CustomEffects.FirstOrDefault(c => c.Id == editId) is { } effect) OpenEditor(effect, backup, back);
        }
        finally { _loading = false; }
        UpdateEffectUi();
        RefreshOverride();
        _profileWatcher?.Recheck();
    }

    // ======================================================================
    // Sichern und Teilen
    // ======================================================================

    private Settings? _replaceWith;   // geladene Sicherung: wird beim Schließen statt der jetzigen Einstellungen geschrieben

    private void BackupSave_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = Loc.F($"RGB Unifier Sicherung {DateTime.Now:yyyy-MM-dd}.json"), DefaultExt = ".json", Filter = Loc.T("Sicherung") + " (*.json)|*.json",
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            CollectSettings();
            File.WriteAllText(dialog.FileName, _settings.ToJson());
            ShareStatus.Text = Loc.F($"Gesichert: {Path.GetFileName(dialog.FileName)}");
        }
        catch (Exception ex) { ShareStatus.Text = Loc.T("Sichern ging nicht: ") + ex.Message; }
    }

    private void BackupLoad_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = Loc.T("Sicherung") + " (*.json)|*.json" };
        if (dialog.ShowDialog(this) != true) return;
        Settings? loaded = null;
        try { if (new FileInfo(dialog.FileName).Length < 5_000_000) loaded = Settings.FromBackup(File.ReadAllText(dialog.FileName)); }
        catch (Exception ex) { ShareStatus.Text = Loc.T("Datei ließ sich nicht lesen: ") + ex.Message; return; }
        if (loaded == null) { ShareStatus.Text = Loc.T("Das ist keine Sicherung von RGB Unifier."); return; }
        if (MessageBox.Show(this, Loc.T("Sicherung laden? Deine jetzigen Einstellungen werden ersetzt, die App startet dafür kurz neu."),
                "RGB Unifier", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        PrepareReplace(loaded);
        _reallyExit = true;
        Close();
        ((App)Application.Current).Restart(Environment.ProcessPath!, SettingsFlag);
    }

    private void PrepareReplace(Settings loaded)
    {
        // gehört zu diesem PC, nicht zur Sicherung: die GK61 darf nur nach dem Tipp-Test hier laufen
        loaded.Gk61On = _settings.Gk61On;
        (loaded.AsusDirectOn, loaded.AsusHeaderLeds) = (_settings.AsusDirectOn, _settings.AsusHeaderLeds);
        loaded.SkipInstallOffer = _settings.SkipInstallOffer;
        loaded.SeenVersion = _settings.SeenVersion;
        SaveSettings();
        Settings.KeepCopy();
        _replaceWith = loaded;
    }

    private void CopyCode(string code, string what)
    {
        try
        {
            Clipboard.SetText(code);
            ShowOsd(Loc.T("Code kopiert"), Loc.F($"„{what}“ kannst du jetzt verschicken"));
        }
        catch { ShowOsd(Loc.T("Kopieren ging gerade nicht, bitte nochmal versuchen.")); }
    }

    private void ShareApply_Click(object sender, RoutedEventArgs e)
    {
        if (ImportCode(ShareBox.Text)) ShareBox.Text = "";
    }

    private bool ImportCode(string text)
    {
        if (ShareCode.Read(text) is not { } package)
        {
            ShareStatus.Text = Loc.T("Das ist kein gültiger Code. Kopiere ihn am besten komplett, er beginnt mit „RGBU1-“.");
            return false;
        }
        CloseEditor();
        SelectTarget(null);
        SaveSettings();
        if (package.Effect != null) _settings.CustomEffects.Add(package.Effect);
        BuildEffectTiles();
        if (package.Profile is { } profile)
        {
            _settings.UsageProfiles.Add(profile);
            BuildProfileTabs();
            SelectProfileTab(_settings.UsageProfiles.Count - 1);
            ShareStatus.Text = Loc.F($"Profil „{profile.Name}“ ist da und läuft schon.");
        }
        else
        {
            SelectKey(LightLook.Key(LightMode.Custom, package.Effect!.Id));
            BuildEffectTiles();
            ShareStatus.Text = Loc.F($"Effekt „{package.Effect.Name}“ ist da und läuft schon.");
        }
        RefreshLookEditors();
        SaveSettings();
        return true;
    }

    // ======================================================================
    // Eigene Tastenkürzel
    // ======================================================================

    private HotkeyAction? _capture;      // für diese Aktion werden gerade Tasten gedrückt
    private HashSet<int> _hotkeyTaken = new();

    private HotkeyCombo? ComboOf(HotkeyAction a) =>
        HotkeyCombo.Parse(_settings.HotkeyKeys.TryGetValue(a.Key, out var saved) ? saved : a.Default);

    private void BuildHotkeyRows()
    {
        HotkeyRows.Children.Clear();
        bool on = HotkeyCheck.IsChecked == true;
        HotkeyRows.Opacity = on ? 1 : 0.45;
        HotkeyRows.IsEnabled = on;
        foreach (var action in HotkeyAction.All)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6), Width = 420, HorizontalAlignment = HorizontalAlignment.Left };
            row.Children.Add(new TextBlock { Text = action.Name, Width = 130, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("Text2") });
            bool capturing = _capture == action;
            var button = new Button
            {
                Style = (Style)FindResource("KnopfKlein"), MinWidth = 150, Content = capturing ? Loc.T("Tasten drücken …") : ComboOf(action)?.Display ?? Loc.T("keins"),
                ToolTip = Tip(Loc.T("Anklicken und die neue Kombination drücken. Entf löscht, Esc bricht ab.")),
            };
            System.Windows.Automation.AutomationProperties.SetName(button, $"{action.Name}: {button.Content}");
            button.Click += (_, _) => StartCapture(action);
            row.Children.Add(button);
            row.Children.Add(new TextBlock
            {
                Text = on && !capturing && _hotkeyTaken.Contains(action.Id) ? Loc.T("belegt") : "", Margin = new Thickness(10, 0, 0, 0), FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(WpfColor.FromRgb(0xFF, 0xB0, 0x5A)),
                ToolTip = Tip(Loc.T("Diese Kombination gehört gerade einem anderen Programm.")),
            });
            HotkeyRows.Children.Add(row);
        }
        var reset = new Button { Style = (Style)FindResource("KnopfKlein"), Content = Loc.T("Alle zurücksetzen"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
        reset.Visibility = _settings.HotkeyKeys.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        reset.Click += (_, _) => { _settings.HotkeyKeys.Clear(); UpdateHotkeys(); SaveSoon(); };
        HotkeyRows.Children.Add(reset);
    }

    private void StartCapture(HotkeyAction action)
    {
        SetHotkeys(false);   // sonst schluckt Windows die Kombination, statt sie hier ankommen zu lassen
        _capture = action;
        HotkeyStatus.Text = Loc.T("Neue Kombination drücken. Entf löscht, Esc bricht ab.");
        BuildHotkeyRows();
        Focus();
    }

    private void StopCapture()
    {
        if (_capture == null) return;
        _capture = null;
        UpdateHotkeys();
    }

    private void CaptureKey(KeyEventArgs e)
    {
        e.Handled = true;
        var key = e.Key switch { Key.System => e.SystemKey, Key.ImeProcessed => e.ImeProcessedKey, Key.DeadCharProcessed => e.DeadCharProcessedKey, _ => e.Key };
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.None) return;
        var held = Keyboard.Modifiers;
        uint mods = (held.HasFlag(ModifierKeys.Alt) ? HotkeyCombo.Alt : 0) | (held.HasFlag(ModifierKeys.Control) ? HotkeyCombo.Ctrl : 0)
                  | (held.HasFlag(ModifierKeys.Shift) ? HotkeyCombo.Shift : 0);
        if (key == Key.Escape) { StopCapture(); return; }
        if (mods == 0 && key is Key.Delete or Key.Back) { AssignHotkey(_capture!, null); return; }
        var combo = new HotkeyCombo(mods, (uint)KeyInterop.VirtualKeyFromKey(key));
        if (combo.Problem is { } problem) { HotkeyStatus.Text = $"{combo.Display}: {problem}"; return; }
        AssignHotkey(_capture!, combo);
    }

    private void AssignHotkey(HotkeyAction action, HotkeyCombo? combo)
    {
        // dieselbe Kombination nur einmal: wer sie vorher hatte, gibt sie ab
        if (combo != null)
            foreach (var other in HotkeyAction.All)
                if (other != action && ComboOf(other) == combo) _settings.HotkeyKeys[other.Key] = "";
        if (combo?.Save() == action.Default) _settings.HotkeyKeys.Remove(action.Key);
        else _settings.HotkeyKeys[action.Key] = combo?.Save() ?? "";
        _capture = null;
        UpdateHotkeys();
        SaveSoon();
    }

    // ======================================================================
    // Einblendung
    // ======================================================================

    private OsdWindow? _osd;

    private void ShowOsd(string title, string sub = "", double? level = null) => (_osd ??= new OsdWindow()).Display(title, sub, level);

    /// <summary>Nach einem Tastenkürzel zeigen, was jetzt gilt – die App selbst ist dabei meist nicht zu sehen.</summary>
    private void ShowHotkeyResult(int id)
    {
        if (!_settings.Osd) return;
        string percent = $"{_engine.Brightness * 100:0} %";
        string sub = _engine.Off ? Loc.T("Licht ist gerade aus") : _engine.Active is { } over ? Loc.F($"Gerade läuft das Licht für „{over.Name}“") : "";
        switch (id)
        {
            case 1 or 2: ShowOsd($"{CurrentInfo.Name} · {percent}", sub, _engine.Brightness); break;
            case 3 or 4: ShowOsd($"{CurrentInfo.Name} · {percent}", sub); break;
            case 5: ShowOsd(_engine.Off ? Loc.T("Licht aus") : Loc.T("Licht an")); break;
            case 6: ShowOsd(Loc.F($"Profil „{ActiveProfile.Name}“"), _settings.UsageProfiles.Count == 1 ? Loc.T("Es gibt nur dieses eine Profil") : CurrentInfo.Name); break;
        }
    }

    private void Osd_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _settings.Osd = OsdCheck.IsChecked == true;
        SaveSoon();
    }

    // ======================================================================
    // Symbol unten rechts: Helligkeit und Favoriten
    // ======================================================================

    private void RefreshTrayQuick()
    {
        var items = _tray?.ContextMenuStrip?.Items;
        if (items?["brightness"] is WinForms.ToolStripMenuItem brightness)
        {
            brightness.Text = Loc.F($"Helligkeit ({_engine.Brightness * 100:0} %)");
            brightness.DropDownItems.Clear();
            foreach (int p in new[] { 100, 80, 60, 40, 20, 10 })
            {
                int percent = p;
                brightness.DropDownItems.Add(new WinForms.ToolStripMenuItem($"{p} %", null, (_, _) => BrightnessSlider.Value = percent)
                    { Checked = Math.Abs(_engine.Brightness * 100 - p) < 0.5 });
            }
        }
        if (items?["favorites"] is WinForms.ToolStripMenuItem favorites)
        {
            favorites.DropDownItems.Clear();
            foreach (var (mode, id, info) in AllEffects())
            {
                string key = LightLook.Key(mode, id);
                if (!IsFavorite(key)) continue;
                favorites.DropDownItems.Add(new WinForms.ToolStripMenuItem(info.Name.Replace("&", "&&"), null, (_, _) => PickTile(key)) { Checked = key == CurrentKey });
            }
            if (favorites.DropDownItems.Count == 0)
                favorites.DropDownItems.Add(new WinForms.ToolStripMenuItem(Loc.T("Noch keine – Stern auf einer Effekt-Kachel anklicken")) { Enabled = false });
        }
    }

    private void PickTile(string key)
    {
        if (_editing != null) CloseEditor();
        SelectTarget(null);   // Infobereich meint immer alle Geräte
        if (_tiles.TryGetValue(key, out var tile)) tile.IsChecked = true;
    }

    // ======================================================================
    // Profile nach Uhrzeit
    // ======================================================================

    private string? _scheduleDone;   // Zeitpunkt, der schon umgeschaltet hat; null = noch keiner (z. B. gerade gestartet)

    /// <summary>Welche Zeile gilt gerade, und seit wann? Vor der ersten Uhrzeit des Tages noch die letzte von gestern.</summary>
    private static (ScheduleRule Rule, string Key)? DueRule(IEnumerable<ScheduleRule> rules, DateTime now)
    {
        var sorted = rules.OrderBy(r => r.Minutes).ToList();
        if (sorted.Count == 0) return null;
        int minute = now.Hour * 60 + now.Minute;
        var today = sorted.LastOrDefault(r => r.Minutes <= minute);
        var rule = today ?? sorted[^1];
        var day = today != null ? now.Date : now.Date.AddDays(-1);
        return (rule, $"{day:yyyyMMdd} {rule.Minutes}");
    }

    private IEnumerable<ScheduleRule> ValidRules() => _settings.Schedule.Where(r => _settings.UsageProfiles.Any(p => p.Id == r.ProfileId));

    /// <summary>Jede Sekunde: schaltet genau einmal je Uhrzeit um. Danach von Hand gewählte Profile bleiben bis zur nächsten.</summary>
    private void ScheduleTick(DateTime now)
    {
        if (!_settings.ScheduleOn || _editing != null || _picking || DueRule(ValidRules(), now) is not { } due || due.Key == _scheduleDone) return;
        _scheduleDone = due.Key;
        SelectProfileTab(_settings.UsageProfiles.FindIndex(p => p.Id == due.Rule.ProfileId));
        UpdateScheduleStatus();
    }

    private void Schedule_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _settings.ScheduleOn = ScheduleCheck.IsChecked == true;
        if (_settings.ScheduleOn && _settings.Schedule.Count == 0)
        {
            // zwei Zeilen als Anfang, damit man sieht, wie es gedacht ist
            var list = _settings.UsageProfiles;
            _settings.Schedule.Add(new ScheduleRule { Minutes = 8 * 60, ProfileId = list[0].Id });
            _settings.Schedule.Add(new ScheduleRule { Minutes = 18 * 60, ProfileId = list[Math.Min(1, list.Count - 1)].Id });
        }
        ScheduleEdited();
    }

    /// <summary>Beim Einstellen nicht gleich umschalten – sonst springt das Licht bei jeder Änderung.</summary>
    private void ScheduleEdited()
    {
        _settings.Schedule = _settings.Schedule.OrderBy(r => r.Minutes).ToList();
        _scheduleDone = DueRule(ValidRules(), DateTime.Now)?.Key;
        ScheduleToUi();
        SaveSoon();
    }

    private void ScheduleToUi()
    {
        ScheduleCheck.IsChecked = _settings.ScheduleOn;
        ScheduleOptions.Visibility = _settings.ScheduleOn ? Visibility.Visible : Visibility.Collapsed;
        ScheduleList.Children.Clear();
        foreach (var rule in _settings.Schedule)
        {
            var time = new TextBox { Text = TimeText(rule.Minutes), Width = 64, MaxLength = 5, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            System.Windows.Automation.AutomationProperties.SetName(time, Loc.T("Uhrzeit"));
            void Commit()
            {
                if (ParseTime(time.Text) is not { } minutes) { time.Text = TimeText(rule.Minutes); return; }
                time.Text = TimeText(minutes);
                if (minutes == rule.Minutes) return;
                rule.Minutes = minutes;
                Dispatcher.BeginInvoke(ScheduleEdited);   // baut die Zeilen neu auf, also nicht mitten im Fokuswechsel
            }
            time.LostKeyboardFocus += (_, _) => Commit();
            time.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Commit(); e.Handled = true; } };

            string name = _settings.UsageProfiles.FirstOrDefault(p => p.Id == rule.ProfileId)?.Name ?? Loc.T("Profil wählen");
            var pick = new Button { Style = (Style)FindResource("KnopfKlein"), Content = name, MinWidth = 150 };
            pick.Click += (_, _) => ShowPicker(pick, _settings.UsageProfiles
                .Select(p => (p.Name, (Action)(() => { rule.ProfileId = p.Id; ScheduleEdited(); }))).ToList(), "");
            var remove = new Button { Style = (Style)FindResource("KnopfKlein"), Content = "×", Padding = new Thickness(8, 1, 8, 2), Margin = new Thickness(8, 0, 0, 0), ToolTip = Tip(Loc.T("Entfernen")) };
            remove.Click += (_, _) => { _settings.Schedule.Remove(rule); ScheduleEdited(); };
            var from = new TextBlock { Text = Loc.T("ab"), Width = 34, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("Text2") };
            ScheduleList.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6), Children = { from, time, pick, remove } });
        }
        UpdateScheduleStatus();
    }

    private void ScheduleAdd_Click(object sender, RoutedEventArgs e)
    {
        int next = _settings.Schedule.Count == 0 ? 8 * 60 : (_settings.Schedule.Max(r => r.Minutes) + 60) % 1440;
        _settings.Schedule.Add(new ScheduleRule { Minutes = next, ProfileId = ActiveProfile.Id });
        ScheduleEdited();
    }

    private void UpdateScheduleStatus()
    {
        var due = DueRule(ValidRules(), DateTime.Now);
        ScheduleStatus.Text = _settings.UsageProfiles.Count < 2
            ? Loc.T("Dafür brauchst du mindestens zwei Profile. Lege oben mit „+“ ein weiteres an.")
            : due is { } d ? Loc.F($"Für jetzt eingeplant: „{_settings.UsageProfiles.First(p => p.Id == d.Rule.ProfileId).Name}“ (ab {TimeText(d.Rule.Minutes)}). Von Hand umschalten geht weiterhin, bis zur nächsten Uhrzeit.")
            : "";
    }

    private static string TimeText(int minutes) => $"{minutes / 60:00}:{minutes % 60:00}";

    /// <summary>„8“, „8:30“, „08.30“ oder „0830“ → Minuten seit Mitternacht.</summary>
    private static int? ParseTime(string text)
    {
        text = text.Trim().Replace('.', ':');
        if (!text.Contains(':')) text = text.Length <= 2 ? text + ":00" : text.Insert(text.Length - 2, ":");
        var p = text.Split(':');
        return p.Length == 2 && int.TryParse(p[0], out int h) && int.TryParse(p[1], out int m) && h is >= 0 and < 24 && m is >= 0 and < 60 ? h * 60 + m : null;
    }
}
