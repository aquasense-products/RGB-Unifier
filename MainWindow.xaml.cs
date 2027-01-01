using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using WpfColor = System.Windows.Media.Color;

namespace RgbZentrale;

public partial class MainWindow : Window
{
    private readonly LightingEngine _engine = new();
    private readonly Settings _settings = Settings.Load();
    // Vorschau: jedes Gerät eine verschiebbare Blase, Nachbarn mit Fäden verbunden
    private readonly List<Bubble> _bubbles = new();
    private readonly List<UIElement> _threadLines = new();
    private Dictionary<string, DevicePlace> _layout = new();
    private double _scale = 50;
    private Point _origin;
    private Bubble? _dragging;
    private Point _dragMouse;
    private DevicePlace _dragFrom, _dragSnap;
    private bool _dragMoved;
    private Border? _ghost;
    private readonly RadialGradientBrush[] _orbBrushes = new RadialGradientBrush[3];
    private readonly Dictionary<string, RadioButton> _tiles = new();
    private GlassCard[] _cards = Array.Empty<GlassCard>();
    private KeyHook? _keyHook;
    private int _editingColor = 1;   // welche Farbe gerade bearbeitet wird
    private bool _loading = true;
    private bool _devicesShownOnce;

    // Infobereich, Autostart, Discord
    // auch ein Startbefehl soll nicht das Fenster in den Vordergrund holen
    private readonly bool _startedByAutostart = Environment.GetCommandLineArgs().Contains(Autostart.Flag) || StartCommands.Parse(Environment.GetCommandLineArgs().Skip(1).ToList()).Count > 0;
    private System.Windows.Forms.NotifyIcon? _tray;
    private DiscordCallWatcher? _discord;
    private System.Windows.Threading.DispatcherTimer? _ringTest;
    private bool _rendering;
    private bool _reallyExit;       // nur über "Beenden" im Infobereich oder beim Herunterfahren
    private bool _hintShown;

    // Bewegung
    private readonly bool _calm = !SystemParameters.ClientAreaAnimation   // Windows: "Animationen anzeigen" aus
#if UPDATETEST
        || Environment.GetEnvironmentVariable("UPDATETEST_RUHIG") == "1"
#endif
        ;
    private Point? _mouse;
    private Point _spot;
    private double _spotOpacity;
    private TimeSpan _lastFrame;
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private Rect? _dropletPos;

    private static readonly string[] Presets =
    {
        "#FF0000", "#FF5A00", "#FFB400", "#FFFF00", "#7CFF00", "#00FF40", "#00FFB4", "#00E5FF",
        "#00AAFF", "#0040FF", "#5A00FF", "#A000FF", "#FF00DC", "#FF008C", "#FFFFFF", "#FFC890",
    };

    public MainWindow()
    {
        InitializeComponent();
        Loc.Apply(this);
        HeaderLogo.Child = new StartLogo(small: true);
        Themes.Apply(_settings);
        Backdrop.Current = BackdropLayer;   // muss vor dem ersten Zeichnen der Glas-Karten stehen
        _cards = new[] { TopBar, PreviewCard, DevicesCard, EffectsCard, SettingsCard, SettingsViewCard };

        MigrateUsageProfiles();
        BuildEffectTiles();
        ApplySettingsToEngine();
        ApplySettingsToUi();
        BuildSwatches();
        SetupOrbs();
        SetupTray();
        InitExtras();
        InitProfilesUi();
        InitV17();
        InitV19();
        InitBattery();
        PreviewCanvas.SizeChanged += (_, _) => { if (_dragging == null) LayoutPreview(animate: false); };
        SizeChanged += (_, e) => { if (e.HeightChanged && _dragging == null) LayoutPreview(animate: false); };   // ein Bündel richtet sich auch nach der Fensterhöhe
        _loading = false;

        Root.MouseMove += (_, e) => _mouse = e.GetPosition(Root);
        Root.MouseLeave += (_, _) => _mouse = null;
        SourceInitialized += (_, _) => DarkTitleBar();

        StateChanged += (_, _) => { if (WindowState == WindowState.Minimized) HideToTray(); };

        Loaded += async (_, _) =>
        {
            bool logo = WantsStartLogo;
#if UPDATETEST
            logo &= !UiPreview;
#endif
            if (logo) PlayStartLogo(() => { Reveal(_cards); ShowNews(); });
            else Reveal(_cards);
            MoveDroplet(instant: true);
            // Einstellungen immer von oben zeigen (Schalter, die beim Laden umspringen, scrollen sonst mittendrin hin)
            _ = Dispatcher.BeginInvoke(() => SettingsScroll.ScrollToTop(), System.Windows.Threading.DispatcherPriority.ContextIdle);
            // am Inhalt abfangen – die ScrollViewer-Klasse selbst würde vor einem eigenen Handler scrollen
            ((FrameworkElement)SettingsScroll.Content).RequestBringIntoView += (_, e) => { if (!SettingsScroll.IsKeyboardFocusWithin) e.Handled = true; };
            StartRendering();
            if (_startedByAutostart) HideToTray();   // beim Windows-Start nur im Infobereich
            if (Environment.GetCommandLineArgs().Contains(SettingsFlag)) ShowSettings(true);   // nach dem Umstellen der Sprache
            ShowStatuses(connecting: true);
            if (!_startedByAutostart && !logo) ShowNews();

#if UPDATETEST
            if (UiPreview) return;   // Bilder der Oberfläche: kein Licht, keine Geräte
#endif
            _engine.Gk61On = _settings.Gk61On;
            _engine.AsusDirectOn = _settings.AsusDirectOn;
            _engine.AsusHeaderLeds = _settings.AsusHeaderLeds.ToArray();
            await Task.Run(_engine.Start);
            _battery?.Refresh();   // erst jetzt steht die Verbindung zu iCUE
            ApplyDeviceSettings();
            ShowStatuses(connecting: false);
            RefreshDevices();
            Rebase();
        };
        TabPanel.SizeChanged += (_, _) => MoveDroplet(instant: true);
        PreviewCanvas.MouseLeftButtonDown += (_, e) => { if (_picking) PickRingPoint(null, e); else SelectTarget(null); };
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape && _target != null && _editing == null && LightView.Visibility == Visibility.Visible) { SelectTarget(null); e.Handled = true; } };
        RebuildPreview();
    }

    // ---------- Info-Tafeln ----------

    /// <summary>Info-Tafel im dunklen Glas-Stil (WPF wendet den Stil bei reinem Text nicht von selbst an).</summary>
    private ToolTip Tip(string text) => new() { Style = (Style)FindResource("GlassToolTip"), Content = text };

    // ---------- Marken-Status ----------

    private void ShowStatuses(bool connecting)
    {
        BrandList.Children.Clear();
        if (connecting)
        {
            BrandList.Children.Add(StatusLine(Loc.T("Suche Geräte aller Marken …"), false, null));
            return;
        }
        foreach (var s in _engine.Statuses.Where(s => s.Connected))
            BrandList.Children.Add(StatusLine($"{s.Brand}: {s.Text}", true, null));

        bool gk61Waiting = _engine.Gk61 != null && !_engine.Gk61On;
        if (gk61Waiting) BrandList.Children.Add(Gk61Line());
        if (AsusLine() is { } asus) BrandList.Children.Add(asus);

        if (_engine.CorsairNeedsDriver) BrandList.Children.Add(ActionLine(Loc.T("Corsair gefunden – hier Treiber laden"),
            Loc.T("Für Corsair-Geräte fehlt noch eine kleine Datei von Corsair.\nDie App lädt sie auf Knopfdruck."), LoadCorsairDriver));
        if (_engine.LogitechNeedsRuntime) BrandList.Children.Add(ActionLine(Loc.T("Logitech: Windows-Baustein fehlt – hier klicken"),
            Loc.T("Für Logitech-Geräte braucht Windows „Microsoft Visual C++ 2013“.\nDie Anleitung führt dich zum Download bei Microsoft."), () => OpenHelp("Logitech")));

        if (_engine.NzxtBlocked) BrandList.Children.Add(ActionLine(Loc.T("NZXT CAM sperrt die Lüfter – hier klicken"),
            string.Join("\n", _engine.Statuses.Where(s => s.Brand == "NZXT").Select(s => s.Text)), () => OpenHelp("NZXT")));

        var waiting = _engine.Waiting.Where(w => !(_engine.LogitechNeedsRuntime && w.Brand == VendorLink.Logitech)).ToList();
        foreach (var (brand, app) in waiting)
            BrandList.Children.Add(ActionLine(Loc.F($"{brand}: {app} starten – hier klicken"),
                string.Join("\n", _engine.Statuses.Where(s => s.Brand == brand).Select(s => s.Text)), () => OpenHelp(brand)));

        var missing = _engine.Statuses.Where(s => !s.Connected && !waiting.Any(w => w.Brand == s.Brand) && !(gk61Waiting && s.Brand == "Skyloong")
            && !(_engine.AsusDirectOffered && s.Brand == "ASUS") && !(_engine.NzxtBlocked && s.Brand == "NZXT") && !(_engine.CorsairNeedsDriver && s.Brand == "Corsair") && !(_engine.LogitechNeedsRuntime && s.Brand == "Logitech")).ToList();
        if (missing.Count > 0)
        {
            string tip = string.Join("\n", missing.Select(s => $"{s.Brand}: {s.Text}")) + Loc.T("\n\nKlicken: Anleitungen öffnen");
            var line = StatusLine(Loc.T("Nicht gefunden: ") + string.Join(", ", missing.Select(s => s.Brand)), false, tip);
            line.Cursor = System.Windows.Input.Cursors.Hand;
            line.MouseLeftButtonUp += (_, _) => OpenHelp(null);
            BrandList.Children.Add(line);
            BrandList.Children.Add(HelpLink());
        }
    }

    private FrameworkElement ActionLine(string text, string tip, Action click)
    {
        var line = StatusLine(text, false, tip);
        line.Cursor = System.Windows.Input.Cursors.Hand;
        line.MouseLeftButtonUp += (_, _) => click();
        return line;
    }

    /// <summary>Treiber bei Corsair laden und neu starten, damit die Geräte gleich dabei sind.</summary>
    private void LoadCorsairDriver()
    {
        if (new CorsairDriverWindow { Owner = this }.ShowDialog() != true) return;
        _reallyExit = true;
        Close();   // speichert und gibt das Licht an die Hersteller-Programme zurück
        ((App)Application.Current).Restart(Environment.ProcessPath!, "");
    }

    /// <summary>Kleiner Link unter der Markenliste: „Wie verbinde ich meine Marke?“</summary>
    private FrameworkElement HelpLink()
    {
        var link = new TextBlock
        {
            Text = Loc.T("Wie verbinde ich meine Marke? › Anleitung"),
            FontSize = 11, Margin = new Thickness(15, 2, 0, 0), Cursor = System.Windows.Input.Cursors.Hand,
            Foreground = (Brush)FindResource("Accent"),
        };
        link.MouseEnter += (_, _) => link.TextDecorations = TextDecorations.Underline;
        link.MouseLeave += (_, _) => link.TextDecorations = null;
        link.MouseLeftButtonUp += (_, _) => OpenHelp(null);
        return link;
    }

    private FrameworkElement StatusLine(string text, bool ok, string? tooltip)
    {
        var dot = new Ellipse { Width = 7, Height = 7, Margin = new Thickness(0, 5, 8, 0), VerticalAlignment = VerticalAlignment.Top };
        var green = WpfColor.FromRgb(0x50, 0xE0, 0x8C);
        dot.Fill = new SolidColorBrush(ok ? green : WpfColor.FromRgb(0x8A, 0x90, 0xA0));
        if (ok) dot.Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = green, BlurRadius = 8, ShadowDepth = 0, Opacity = 0.9 };
        var line = new DockPanel { Margin = new Thickness(0, 0, 0, 4), ToolTip = tooltip == null ? null : Tip(tooltip), Background = Brushes.Transparent };
        line.Children.Add(dot);
        line.Children.Add(new TextBlock
        {
            Text = text + (tooltip != null ? "  ⓘ" : ""),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)FindResource(ok ? "Text2" : "Muted"),
        });
        return line;
    }

    // ---------- Fenster: dunkle Titelleiste (Windows 11) ----------

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    private void DarkTitleBar()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        int on = 1;
        DwmSetWindowAttribute(hwnd, 20, ref on, sizeof(int));        // dunkler Modus
        var bg = Themes.Background;
        int caption = bg.B << 16 | bg.G << 8 | bg.R;                  // Hintergrundfarbe als BGR
        DwmSetWindowAttribute(hwnd, 35, ref caption, sizeof(int));   // Farbe der Titelleiste
        int border = 0x00352A26;
        DwmSetWindowAttribute(hwnd, 34, ref border, sizeof(int));    // Fensterrand
    }

    // ---------- Einstellungen ----------

    private void ApplySettingsToEngine()
    {
        _customId = ActiveProfile.CustomId;
        var mode = _settings.Mode;
        if (!Effects.Exists(mode) || mode == LightMode.Custom && CurrentCustom == null) mode = LightMode.RainbowWave;
        BakeCustom();
        _engine.Mode = mode;
        _engine.MusicSource = _settings.MusicSource;
        _engine.MirrorScreen = _settings.MirrorScreen ?? "";
        _engine.CoverColors = _settings.CoverColors;
        _engine.MusicOn = new MusicTarget(_settings.MusicSpread, _settings.MusicDevice ?? "");
        _engine.ShortcutKeys = _settings.ShortcutKeys;
        _engine.KeyLayer = Enum.IsDefined(_settings.KeyLayer) ? _settings.KeyLayer : KeyLayer.Off;
        _engine.KeyColor = Settings.FromHex(_settings.KeyColor, (255, 255, 255));
        _engine.KeySpeed = Effects.KeySpeed(_settings.KeySpeed);
        if (_settings.Mode == LightMode.SixtyPercent)
        {
            // 60%-Keyboard war kurz ein eigener Effekt – jetzt ein Schalter über jedem Effekt
            _engine.Mode = LightMode.Solid;
            _engine.ShortcutKeys = true;
        }
        _engine.Color1 = Settings.FromHex(_settings.Color1, _engine.Color1);
        _engine.Color2 = Settings.FromHex(_settings.Color2, _engine.Color2);
        _engine.Speed = Math.Clamp(_settings.Speed, 0.1, 3);
        _engine.Brightness = Math.Clamp(_settings.Brightness, 0, 1);
        _engine.Reverse = _settings.Reverse;
        _engine.Center = ActiveProfile.CenterOf(_engine.Mode, _customId);
        _engine.LookStamp++;
        PushOwnLooks();
        _engine.RingDevice = _settings.RingDevice ?? "";
        _engine.RingX = Math.Clamp(_settings.RingX, 0, 1);
        _engine.RingY = Math.Clamp(_settings.RingY, 0, 1);
    }

    private void ApplySettingsToUi()
    {
        if (_tiles.TryGetValue(SelectedKey, out var tile)) tile.IsChecked = true;
        else foreach (var other in _tiles.Values) other.IsChecked = false;   // angeklicktes Gerät ohne eigenen Effekt
        SpeedSlider.Value = _engine.Speed;
        BrightnessSlider.Value = _engine.Brightness * 100;
        ReverseCheck.IsChecked = _engine.Reverse;
        DiscordCheck.IsChecked = _settings.DiscordCalls;
        ShortcutCheck.IsChecked = _engine.ShortcutKeys;
        AutostartCheck.IsChecked = Autostart.IsEnabled;
        // Eintrag zeigt evtl. noch auf eine alte/andere Kopie der App – immer auf diese hier setzen
#if !UPDATETEST
        if (Autostart.IsEnabled) { try { Autostart.Set(true); } catch { } }
        DiscordCallWatcher.ForgetOldTexts(DiscordLog);   // auch wenn die Erkennung aus ist
#endif
        UpdateDiscordWatcher();
        UpdateLabels();
        UpdateEffectUi();
    }

    private void ApplyDeviceSettings()
    {
        var devices = _engine.Devices.ToList();
        foreach (var d in devices)
        {
            d.Enabled = !_settings.DisabledDevices.Contains(d.Id);
            d.Level = _settings.DeviceBrightness.TryGetValue(d.Id, out double level) ? Math.Clamp(level, 0.05, 1) : 1;
            d.Tint = CleanTint(_settings.DeviceTint.TryGetValue(d.Id, out var tint) ? tint : null);
        }

        // gespeicherte Reihenfolge wiederherstellen, neue Geräte hinten anhängen
        var ordered = devices
            .OrderBy(d => { int i = _settings.DeviceOrder.IndexOf(d.Id); return i < 0 ? int.MaxValue : i; })
            .ToList();
        _engine.SetOrder(ordered);

        // gespeicherte 2D-Anordnung, neue Geräte rechts dazu
        DeviceBundle.Clean(_settings.Bundles);
        _layout = DeviceLayout.Build(ordered.Where(d => BundleOf(d.Id) == null), _settings.Layout, _settings.Bundles.Where(b => ordered.Any(d => b.Devices.Contains(d.Id))).Select(b => b.Id));
        ArrangeLayout();
    }

    private void SaveSettings()
    {
        Checkpoint();
        CollectSettings();
        _settings.Save();
    }

    /// <summary>Stand der Oberfläche in die Einstellungen übernehmen, ohne zu speichern.</summary>
    private void CollectSettings()
    {
        _settings.Mode = _engine.Mode;
        _settings.Color1 = Settings.ToHex(_engine.Color1);
        _settings.Color2 = Settings.ToHex(_engine.Color2);
        _settings.Speed = _engine.Speed;
        _settings.Brightness = _engine.Brightness;
        _settings.Reverse = _engine.Reverse;
        _settings.DiscordCalls = DiscordCheck.IsChecked == true;
        _settings.ShortcutKeys = _engine.ShortcutKeys;
        _settings.KeyLayer = _engine.KeyLayer;
        _settings.KeyColor = Settings.ToHex(_engine.KeyColor);
        _settings.KeySpeed = _engine.KeySpeed;
        var devices = _engine.Devices;
        if (devices.Count > 0)
        {
            // Geräte, die gerade nicht angeschlossen sind, nicht vergessen
            var known = devices.Select(d => d.Id).ToHashSet();
            _settings.DeviceOrder = devices.Select(d => d.Id)
                .Concat(_settings.DeviceOrder.Where(id => !known.Contains(id))).ToList();
            _settings.DisabledDevices = devices.Where(d => !d.Enabled).Select(d => d.Id)
                .Concat(_settings.DisabledDevices.Where(id => !known.Contains(id))).ToList();
        }
        foreach (var (id, p) in _layout)
            _settings.Layout[id] = DeviceLayout.Save(p);
        foreach (var id in _settings.Layout.Keys.Where(id => DeviceLayout.IsPlainPad(id) && !_settings.PadLinks.ContainsValue(id) || BundleOf(id) != null || DeviceBundle.Is(id) && BundleById(id) == null).ToList())
            _settings.Layout.Remove(id);
        WriteExtrasToSettings();
        StoreActiveProfile();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Das X schließt nicht, sondern legt die App in den Hintergrund – das Licht läuft weiter
        if (!_reallyExit)
        {
            e.Cancel = true;
            HideToTray();
            if (!_hintShown && _tray != null)
            {
                _tray.ShowBalloonTip(4000, Loc.T("RGB Unifier läuft weiter"),
                    Loc.T("Das Licht bleibt an. Öffnen oder Beenden über das Symbol unten rechts."), System.Windows.Forms.ToolTipIcon.Info);
                _hintShown = true;
            }
            return;
        }

        StopRendering();
        DisposeExtras();
        _discord?.Dispose();
        _battery?.Dispose();
        if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
        _keyHook?.Dispose();
        if (_replaceWith != null) _replaceWith.Save(); else SaveSettings();
        _engine.Dispose();   // gibt die Beleuchtung an die Hersteller-Programme zurück
        base.OnClosing(e);
    }

    // ---------- Effekt-Kacheln ----------

    /// <summary>Beschreibung, Farbfelder und Regler an den gewählten Effekt anpassen; Tasten-Erkennung nur bei Bedarf.</summary>
    private void UpdateEffectUi()
    {
        var info = CurrentInfo;
        EffectTitle.Text = info.Name;
        EffectDescription.Text = info.Description;
        UpdateProfileHint();
        UpdateContextPanels(info);

        UpdateColorBoxes();
        SpeedSlider.IsEnabled = info.UsesSpeed;
        SpeedLabel.Opacity = SpeedValue.Opacity = info.UsesSpeed ? 1 : 0.4;
        UpdateTargetPanel();
        UpdateKeyHook();
    }

    /// <summary>Tasten-Erkennung nur, solange ein Effekt oder der Zusatz beim Tippen sie braucht (auch über ein Programm-Profil).</summary>
    private void UpdateKeyHook()
    {
        bool needed = _engine.WantsKeys;
        if (needed && _keyHook == null)
        {
            _keyHook = new KeyHook();
            _keyHook.KeyDown += (scan, ext) => _engine.KeyDown(scan, ext);
        }
        else if (!needed && _keyHook != null)
        {
            _keyHook.Dispose();
            _keyHook = null;
        }
    }

    // ---------- Jedes Bild: Licht, Magnete, Glas, Vorschau ----------

    private void OnFrame(object? sender, EventArgs e)
    {
        // Rendering kann mehrmals pro Bild feuern – nur einmal rechnen
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _lastFrame) return;
        // Fenster wird gerade verschoben: nichts zeichnen, damit es flüssig mitgeht (das Licht läuft weiter)
        if (_moving) return;
        // Jedes Bild bis 75 Hz, auf schnelleren Bildschirmen jedes zweite (144 Hz → 72) – gleichmäßig und ohne doppelte Arbeit
        if ((now - _lastFrame).TotalMilliseconds < 11.5) return;
        _lastFrame = now;
        double t = _clock.Elapsed.TotalSeconds;

        Magnet.Tick(_mouse, Root, _calm);
        foreach (var card in _cards) card.Tick(_mouse, Root);

        // Tropfen folgt dem magnetischen Versatz des aktiven Reiters
        if (ActiveTab() is RadioButton tab)
        {
            var off = Magnet.OffsetOf(tab);
            DropletShift.X = off.X;
            DropletShift.Y = off.Y;
        }

#if UPDATETEST
        var frameWatch = System.Diagnostics.Stopwatch.StartNew();
#endif
        var ctx = _engine.Context();
        UpdateSpotlight();
        UpdateOrbs(t, ctx);
        UpdatePreview(ctx);
        PreviewSnow.Tick(t, _calm);
        UpdateRingMarker();
        UpdateLiveTiles(t);
#if UPDATETEST
        FrameMs.Add(frameWatch.Elapsed.TotalMilliseconds);
#endif
    }

    private void UpdateSpotlight()
    {
        if (_mouse is Point m)
        {
            _spot = _spotOpacity < 0.01 ? m : new Point(_spot.X + (m.X - _spot.X) * 0.25, _spot.Y + (m.Y - _spot.Y) * 0.25);
            Canvas.SetLeft(Spotlight, _spot.X - Spotlight.Width / 2);
            Canvas.SetTop(Spotlight, _spot.Y - Spotlight.Height / 2);
        }
        _spotOpacity += ((_mouse != null ? 1 : 0) - _spotOpacity) * 0.06;
        Spotlight.Opacity = _spotOpacity;
    }

    // ---------- Hintergrund-Lichtflecken in den Farben des Effekts ----------

    private void SetupOrbs()
    {
        var orbs = new[] { Orb1, Orb2, Orb3 };
        for (int i = 0; i < 3; i++)
        {
            _orbBrushes[i] = new RadialGradientBrush
            {
                GradientStops = { new GradientStop(Colors.Transparent, 0), new GradientStop(Colors.Transparent, 1) },
            };
            orbs[i].Fill = _orbBrushes[i];
        }
    }

    private void UpdateOrbs(double t, EffectContext ctx)
    {
        double w = Root.ActualWidth, h = Root.ActualHeight;
        if (w <= 0) return;
        double motion = _calm ? 0 : 1;
        var centers = new[]
        {
            new Point((0.16 + 0.07 * Math.Sin(t * 0.13) * motion) * w, (0.34 + 0.10 * Math.Cos(t * 0.11) * motion) * h),
            new Point((0.55 + 0.10 * Math.Sin(t * 0.09 + 1) * motion) * w, (0.80 + 0.07 * Math.Sin(t * 0.12) * motion) * h),
            new Point((0.88 + 0.06 * Math.Cos(t * 0.10) * motion) * w, (0.22 + 0.10 * Math.Sin(t * 0.08 + 2) * motion) * h),
        };
        var orbs = new[] { Orb1, Orb2, Orb3 };
        double[] pos = { 0.15, 0.5, 0.85 };
        double strength = _engine.Off ? 0.25 : 0.35 + 0.65 * _engine.EffectiveBrightness;

        for (int i = 0; i < 3; i++)
        {
            Canvas.SetLeft(orbs[i], centers[i].X - orbs[i].Width / 2);
            Canvas.SetTop(orbs[i], centers[i].Y - orbs[i].Height / 2);
            var (r, g, b) = Effects.Final(new LedPoint(pos[i], 0.5, pos[i], 0.5, i * 31, false, 3, 99), ctx);
            byte a = (byte)(0x70 * strength);
            _orbBrushes[i].GradientStops[0].Color = WpfColor.FromArgb(a, B(r), B(g), B(b));
            _orbBrushes[i].GradientStops[1].Color = WpfColor.FromArgb(0, B(r), B(g), B(b));
        }
    }

    private static byte B(double v) => (byte)Math.Clamp(v, 0, 255);

    // ---------- Einblenden beim Start ----------

    private void Reveal(IEnumerable<FrameworkElement> elements, int startIndex = 0)
    {
        if (_calm) return;
        int i = startIndex;
        foreach (var el in elements)
        {
            var delay = TimeSpan.FromMilliseconds(Math.Min(i, 7) * 60);
            var move = new TranslateTransform(0, 16);
            el.RenderTransform = move;
            el.Opacity = 0;
            el.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(550)) { BeginTime = delay });
            move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(16, 0, TimeSpan.FromMilliseconds(700))
            {
                BeginTime = delay,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            });
            i++;
        }
    }

    // ---------- Glastropfen unter der aktiven Kategorie ----------

    private RadioButton? ActiveTab() =>
        TabPanel.Children.OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true);

    private void MoveDroplet(bool instant)
    {
        if (ActiveTab() is not RadioButton tab || tab.ActualWidth <= 0) return;
        var p = tab.TranslatePoint(new Point(0, 0), TabPanel) - Magnet.OffsetOf(tab);
        var target = new Rect(p.X, p.Y, tab.ActualWidth, tab.ActualHeight);

        if (instant || _calm || _dropletPos is not Rect from)
        {
            SetDroplet(target, null);
        }
        else
        {
            // erst zum Ziel hin strecken, dann zusammenziehen – wie ein Tropfen
            double l = Math.Min(from.Left, target.Left), r = Math.Max(from.Right, target.Right);
            SetDroplet(new Rect(l, target.Top, r - l, target.Height), TimeSpan.FromMilliseconds(260));
            var wait = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(170) };
            wait.Tick += (_, _) => { wait.Stop(); SetDroplet(target, TimeSpan.FromMilliseconds(450)); };
            wait.Start();
        }
        _dropletPos = target;
    }

    private void SetDroplet(Rect r, TimeSpan? duration)
    {
        if (duration is not TimeSpan d)
        {
            Droplet.BeginAnimation(Canvas.LeftProperty, null);
            Droplet.BeginAnimation(WidthProperty, null);
            Canvas.SetLeft(Droplet, r.Left);
            Canvas.SetTop(Droplet, r.Top);
            Droplet.Width = r.Width;
            Droplet.Height = r.Height;
            return;
        }
        var spring = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 };
        Canvas.SetTop(Droplet, r.Top);
        Droplet.Height = r.Height;
        Droplet.BeginAnimation(Canvas.LeftProperty, new DoubleAnimation(r.Left, d) { EasingFunction = spring });
        Droplet.BeginAnimation(WidthProperty, new DoubleAnimation(r.Width, d) { EasingFunction = spring });
    }

    // ---------- Geräteliste ----------

    private void RefreshDevices()
    {
        DeviceList.Children.Clear();
        _deviceRows.Clear();
        var devices = _engine.Devices.ToList();

        if (devices.Count == 0 && _engine.Gk61Oem == null && _engine.IsyMouse == null)
        {
            DeviceList.Children.Add(new TextBlock
            {
                Text = Loc.T("Keine Geräte gefunden. Läuft die Software deiner Marke (z. B. iCUE, G Hub, Razer Synapse) oder OpenRGB?"),
                TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)FindResource("Muted"),
                FontSize = 12,
            });
        }

        var rows = new List<FrameworkElement>();
        foreach (var unit in Units())
        {
            var tile = unit.Bundle != null ? BundleRow(unit) : DeviceRow(unit.Devices[0]);
            DeviceList.Children.Add(tile);
            rows.Add(tile);
        }

        void OwnLight(string name, Action open)
        {
            var tile = OwnLightTile(name, open);
            DeviceList.Children.Add(tile);
            rows.Add(tile);
        }
        if (_engine.Gk61Oem != null) OwnLight("GK61", OpenGk61Light);
        if (_engine.IsyMouse != null) OwnLight("ISY IGM 5000", OpenIsyLight);
        if (devices.Count(d => BundleOf(d.Id) == null) >= 2) DeviceList.Children.Add(BundleButton());

        if (!_devicesShownOnce) { Reveal(rows, 1); _devicesShownOnce = true; }
        RebuildPreview();
        BuildRingOptions();
        UpdateMusicTarget();
        UpdateKeyHook();
        RefreshTarget();   // Gerät evtl. weg oder neu angelegt
    }

    /// <summary>Gerät an/aus: ein wieder eingeschaltetes Gerät darf keins überdecken.</summary>
    private void DeviceToggled()
    {
        ArrangeLayout();
        UpdateKeyHook();
        UpdateProfileHint();
        RebuildPreview();
        BuildRingOptions();
        UpdateMusicTarget();
        SaveSoon();
    }

    // ---------- Vorschau: verschiebbare Geräte-Blasen mit Fäden ----------

    private sealed class Bubble
    {
        public string Id = "";
        public bool Demo;
        public DeviceEntry? Device;
        public bool Pad;                 // Mauspad, auf dem gerade eine Tastatur liegt
        public Brush Edge = Brushes.Transparent;
        public readonly Fader Fade = new();
        public Border Body = null!;
        public Action<Brush> SetEdge = null!;        // färbt den Rand (Auswahl, Maus darüber)
        public Bubble? Shell;                        // Teil eines Bündels: dessen Hülle
        public DevicePlace Slot;                     // … und der Platz darin
        public readonly List<Bubble> Parts = new();  // Hülle eines Bündels: seine Teile
        public bool NoLabel;
        public TextBlock Label = null!;
        public Rectangle Glow = null!;
        public LinearGradientBrush GlowBrush = null!;
        public int Rows, Cols;
        public readonly List<Shape> Cells = new();
        public List<(double X, double Y)>? Spots;   // Symbol: Stelle jeder Leuchtfläche im Gerät; null = Raster
        public LedPoint[] Points = Array.Empty<LedPoint>();
        public int[] GlowOf = Array.Empty<int>();    // je Leuchtfläche: zu welchem Stück des Scheins sie gehört
    }

    private const int CellsPerUnit = 6;    // Leucht-Pixel pro Aufbau-Einheit in der Breite
    private const int GlowStops = 10;
    private const double MaxScale = 62;    // Höhe einer Blase in Pixeln, wenn genug Platz ist

    private void RebuildPreview()
    {
        EndDrag(apply: false);
        if (_picking) SetPicking(false);
        PreviewCanvas.Children.Clear();
        _bubbles.Clear();
        _threadLines.Clear();
        _ghost = null;
        _ringMarker = null;

        var active = _engine.Devices.Where(d => d.Enabled).ToList();
        foreach (var pad in _docked.Values.Where(DeviceLayout.IsPlainPad)) _bubbles.Add(CreateBubble(pad, Loc.T("Mauspad ohne Licht"), _layout[pad].W, demo: false));
        if (active.Count == 0)
        {
            _bubbles.Add(CreateBubble("demo", Loc.T("(Beispiel: noch keine Geräte verbunden)"), 6, demo: true));
        }
        else
        {
            foreach (var unit in Units(active: true))
            {
                if (unit.Bundle != null) { AddBundleBubbles(unit); continue; }
                var d = unit.Devices[0];
                if (!_layout.ContainsKey(d.Id))
                    _layout[d.Id] = DeviceLayout.AppendRight(_layout.Values, DeviceLayout.WidthOf(d));
                _bubbles.Add(CreateBubble(d.Id, d.Name, _layout[d.Id].W, demo: false, d));
            }
        }
        MarkTarget();
        LayoutPreview(animate: false);
    }

    private Bubble CreateBubble(string id, string name, double width, bool demo, DeviceEntry? device = null, BundlePart? part = null)
    {
        bool plain = !demo && device == null, pad = _docked.ContainsValue(id), onPad = _docked.ContainsKey(id);
        bool icons = _settings.DeviceIcons && !demo || plain;
        var b = new Bubble { Id = id, Demo = demo, Device = device, Pad = pad, Rows = pad ? 5 : 3, Cols = (int)Math.Round(width * CellsPerUnit), Shell = part?.Shell, Slot = part?.Slot ?? default, NoLabel = part is { Art: not null } };
        FrameworkElement cells;
        if (icons)
        {
            var icon = part?.Art ?? (pad ? DeviceIcons.DeskMat(lit: !plain) : DeviceIcons.Create(KindOf(id, device), device));
            cells = icon.View;
            b.Cells.AddRange(icon.Lights);
            b.Spots = icon.Spots;
        }
        else cells = new UniformGrid { Rows = b.Rows, Columns = b.Cols };
        for (int i = 0; cells is UniformGrid grid && i < b.Rows * b.Cols; i++)
        {
            var rect = new Rectangle { RadiusX = 2.5, RadiusY = 2.5, Margin = new Thickness(1), Fill = new SolidColorBrush(Colors.Black) };
            grid.Children.Add(rect);
            b.Cells.Add(rect);
        }
        var label = new TextBlock
        {
            Text = part?.Label ?? name, FontSize = 10, Foreground = (Brush)FindResource("Text2"),
            HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(4, 2, 4, 0),
        };
        b.Label = label;
        var content = new DockPanel();
        DockPanel.SetDock(label, Dock.Bottom);
        content.Children.Add(label);
        content.Children.Add(cells);

        b.Body = new Border
        {
            Child = content,
            CornerRadius = new CornerRadius(12),
            Padding = b.NoLabel ? new Thickness(0) : part != null ? new Thickness(3, 3, 3, 1) : new Thickness(7, 6, 7, 3),
            Background = icons ? Brushes.Transparent : new SolidColorBrush(WpfColor.FromArgb((byte)(onPad ? 0xE8 : 0x66), 0x0E, 0x10, 0x14)),
            BorderBrush = icons ? Brushes.Transparent : new LinearGradientBrush(WpfColor.FromArgb(0x48, 255, 255, 255), WpfColor.FromArgb(0x12, 255, 255, 255), 90),
            BorderThickness = new Thickness(b.NoLabel ? 0 : 1),
            Cursor = demo ? null : System.Windows.Input.Cursors.SizeAll,
            ToolTip = demo ? null : Tip(name),
        };
        b.Edge = b.Body.BorderBrush;
        b.SetEdge = edge => b.Body.BorderBrush = edge;
        FinishBubble(b, icons, icons && !plain ? () => ShowKindPicker(b.Body, id, device) : null);
        return b;
    }

    /// <summary>Schein, Ebene und Maus – für Geräte und für die Hülle eines Bündels gleich. Teile eines Bündels bewegen und wählen das ganze Bündel.</summary>
    private void FinishBubble(Bubble b, bool icons, Action? rightClick)
    {
        b.GlowBrush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        for (int s = 0; s < GlowStops; s++) b.GlowBrush.GradientStops.Add(new GradientStop(Colors.Transparent, s / (GlowStops - 1.0)));
        b.Glow = new Rectangle
        {
            Fill = b.GlowBrush, RadiusX = 12, RadiusY = 12, Opacity = icons ? 0.3 : 0.55, IsHitTestVisible = false,
            Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 20, RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance },
        };
        SetZ(b);
        PreviewCanvas.Children.Add(b.Glow);
        PreviewCanvas.Children.Add(b.Body);

        if (b.Demo) return;
        var whole = b.Shell ?? b;
        b.Body.MouseLeftButtonDown += (_, e) => { if (_picking) PickRingPoint(b, e); else BeginDrag(whole, e); };
        b.Body.MouseEnter += (_, _) => whole.SetEdge(BubbleEdge(whole, icons));
        b.Body.MouseLeave += (_, _) => whole.SetEdge(BubbleEdge(whole, false));
        if (rightClick != null) b.Body.MouseRightButtonUp += (_, e) => { rightClick(); e.Handled = true; };
        b.Body.MouseMove += (_, e) => Drag(e);
        b.Body.MouseLeftButtonUp += (_, _) => EndDrag(apply: true);
        b.Body.LostMouseCapture += (_, _) => EndDrag(apply: true);
    }

    /// <summary>Ebenen: Tastatur über ihrem Pad, Teile über der Hülle ihres Bündels; was gezogen wird, liegt über allem anderen.</summary>
    private void SetZ(Bubble b, int lift = 0)
    {
        Panel.SetZIndex(b.Glow, lift + (b.Shell != null ? 4 : 0));
        Panel.SetZIndex(b.Body, lift + (b.Shell != null ? 5 : _docked.ContainsKey(b.Id) ? 3 : 2));
        foreach (var part in b.Parts) SetZ(part, lift);
    }

    /// <summary>Plätze, die für sich allein liegen (Tastatur auf einem Pad: das Pad), ohne die gerade gezogenen.</summary>
    private List<DevicePlace> RootPlaces(params string[] without) => _bubbles.Where(b => b.Demo || b.Shell == null && !_docked.ContainsKey(b.Id) && !without.Contains(b.Id)).Select(PlaceOf).ToList();

    private DevicePlace PlaceOf(Bubble b) => b.Demo ? new DevicePlace(0, 0, 6, 1) : b.Shell is { } shell ? Inside(_layout[shell.Id], b.Slot) : _layout[b.Id];
    private static DevicePlace Inside(DevicePlace whole, DevicePlace slot) => slot with { X = whole.X + slot.X, Y = whole.Y + slot.Y };

    private Rect ToScreen(DevicePlace p) =>
        new(_origin.X + p.X * _scale, _origin.Y + p.Y * _scale, p.W * _scale, p.H * _scale);

    /// <summary>Maßstab berechnen, Blasen setzen, Fäden ziehen und die LED-Punkte für die Effekte neu bestimmen.</summary>
    private void LayoutPreview(bool animate)
    {
        if (_bubbles.Count == 0) return;
        double cw = PreviewCanvas.ActualWidth;
        if (cw <= 0) return;

        var places = _bubbles.Select(PlaceOf).ToList();
        var bounds = DeviceLayout.Bounds(places);
        // Vorschau wächst mit der Zahl der Reihen, damit die Blasen nicht winzig werden
        // Symbole dürfen größer sein als die Blasen – sonst erkennt man die Einzelheiten nicht
        double maxScale = _settings.DeviceIcons && !_bubbles[0].Demo ? 92 : MaxScale;
        double ch = Math.Clamp(bounds.H * Math.Min(maxScale, cw / bounds.W), 132, bounds.H > 2.2 && _bubbles.Any(b => b.Parts.Count > 0) ? Math.Clamp(ActualHeight * 0.3, 205, 262) : _settings.DeviceIcons ? 216 : 250);
        PreviewArea.Height = ch + 36;   // 36 = Rand oben/unten für die Richtungs-Beschriftung
        _scale = Math.Min(maxScale, Math.Min(cw / bounds.W, ch / bounds.H));
        _origin = new Point((cw - bounds.W * _scale) / 2 - bounds.X * _scale, (ch - bounds.H * _scale) / 2 - bounds.Y * _scale);

        // Ein Pad ohne Licht zählt für die Effekte nicht mit – genau wie bei den echten Geräten
        var lit = _bubbles.Any(b => b.Device != null) ? DeviceLayout.Bounds(_bubbles.Where(b => b.Device != null).Select(LitPlace)) : bounds;
        double aspect = DeviceLayout.Aspect(lit);
        int n = _bubbles.Count;
        var none = RGB.NET.Core.LedId.Invalid;
        for (int i = 0; i < n; i++)
        {
            var b = _bubbles[i];
            var p = places[i];
            PlaceBubble(b, p, animate);
            b.Label.Visibility = b.NoLabel || _scale < 44 || b.Device == null && !b.Demo ? Visibility.Collapsed : Visibility.Visible;   // zu klein: nur Pixel, Name als Info-Tafel

            var spots = b.Spots ?? Enumerable.Range(0, b.Rows * b.Cols)
                .Select(k => ((k % b.Cols + 0.5) / b.Cols, (k / b.Cols + 0.5) / b.Rows)).ToList();
            b.Points = new LedPoint[spots.Count];
            var at = b.Demo ? p : LitPlace(b);
            int seed = 1000 * (b.Shell is { } shell ? _bubbles.IndexOf(shell) : i);   // im Bündel würfeln alle dasselbe
            for (int k = 0; k < spots.Count; k++)
            {
                var (lx, ly) = spots[k];
                var g = DeviceLayout.Global(at, lit, lx, ly);
                b.Points[k] = new LedPoint(g.X, g.Y, lx, ly, seed + k, false, n, 99, none, aspect, false, b.Demo ? "" : b.Id, at.H / at.W, b.Device?.Heat ?? HeatKind.Keys, b.Shell?.Id ?? "");
            }
            b.GlowOf = spots.Select(s => (int)Math.Round(s.Item1 * (GlowStops - 1))).ToArray();
        }
        DrawThreads(RootPlaces());
        PlaceRingMarker();
    }

    private void PlaceBubble(Bubble b, DevicePlace p, bool animate)
    {
        var r = ToScreen(p);
        // unter einem echten Pad steht sein Name: Tastatur etwas höher, damit sie mitten auf dem Pad liegt
        if (_docked.TryGetValue(b.Id, out var pad) && !DeviceLayout.IsPlainPad(pad) && _dragging != b) r.Y -= _scale < 44 ? 0 : 7;
        MoveTo(b.Body, r, animate);
        MoveTo(b.Glow, new Rect(r.X + 6, r.Y + 6, Math.Max(0, r.Width - 12), Math.Max(0, r.Height - 12)), animate);
    }

    private void MoveTo(FrameworkElement el, Rect r, bool animate)
    {
        if (animate && !_calm && !double.IsNaN(el.Width) && !double.IsNaN(Canvas.GetLeft(el)))
        {
            var d = TimeSpan.FromMilliseconds(280);
            var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.3 };
            el.BeginAnimation(Canvas.LeftProperty, new DoubleAnimation(r.X, d) { EasingFunction = ease });
            el.BeginAnimation(Canvas.TopProperty, new DoubleAnimation(r.Y, d) { EasingFunction = ease });
            el.BeginAnimation(WidthProperty, new DoubleAnimation(r.Width, d) { EasingFunction = ease });
            el.BeginAnimation(HeightProperty, new DoubleAnimation(r.Height, d) { EasingFunction = ease });
            return;
        }
        el.BeginAnimation(Canvas.LeftProperty, null);
        el.BeginAnimation(Canvas.TopProperty, null);
        el.BeginAnimation(WidthProperty, null);
        el.BeginAnimation(HeightProperty, null);
        Canvas.SetLeft(el, r.X);
        Canvas.SetTop(el, r.Y);
        el.Width = r.Width;
        el.Height = r.Height;
    }

    /// <summary>Feine Fäden zwischen eingerasteten Nachbarn, mit kleinen Knoten an den Enden.</summary>
    private void DrawThreads(IList<DevicePlace> places)
    {
        foreach (var el in _threadLines) PreviewCanvas.Children.Remove(el);
        _threadLines.Clear();
        var stroke = new SolidColorBrush(WpfColor.FromArgb(0x90, 255, 255, 255));
        var knot = new SolidColorBrush(WpfColor.FromArgb(0xC0, 255, 255, 255));
        foreach (var (x1, y1, x2, y2) in DeviceLayout.Threads(places))
        {
            var a = new Point(_origin.X + x1 * _scale, _origin.Y + y1 * _scale);
            var b = new Point(_origin.X + x2 * _scale, _origin.Y + y2 * _scale);
            var line = new Line
            {
                X1 = a.X, Y1 = a.Y, X2 = b.X, Y2 = b.Y, Stroke = stroke, StrokeThickness = 1.6,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, IsHitTestVisible = false,
            };
            Panel.SetZIndex(line, 3);
            PreviewCanvas.Children.Add(line);
            _threadLines.Add(line);
            foreach (var pt in new[] { a, b })
            {
                var dot = new Ellipse { Width = 5, Height = 5, Fill = knot, IsHitTestVisible = false };
                Canvas.SetLeft(dot, pt.X - 2.5);
                Canvas.SetTop(dot, pt.Y - 2.5);
                Panel.SetZIndex(dot, 3);
                PreviewCanvas.Children.Add(dot);
                _threadLines.Add(dot);
            }
        }
    }

    private void BeginDrag(Bubble b, System.Windows.Input.MouseButtonEventArgs e)
    {
        _dragging = b;
        _dragMoved = false;
        _dragMouse = e.GetPosition(PreviewCanvas);
        _dragFrom = _dragSnap = _layout[b.Id];
        _dragDock = null;
        _dragRider = _docked.FirstOrDefault(x => x.Value == b.Id).Key is { } rider ? _bubbles.FirstOrDefault(x => x.Id == rider) : null;
        SetZ(b, 10);
        if (_dragRider != null) SetZ(_dragRider, 10);
        b.Body.CaptureMouse();
        e.Handled = true;
    }

    private void Drag(System.Windows.Input.MouseEventArgs e)
    {
        if (_dragging is not Bubble b) return;
        var delta = e.GetPosition(PreviewCanvas) - _dragMouse;
        if (!_dragMoved && delta.Length < 4) return;   // nur ein Klick, kein Ziehen
        _dragMoved = true;

        var moved = _dragFrom with { X = _dragFrom.X + delta.X / _scale, Y = _dragFrom.Y + delta.Y / _scale };
        _dragPlace = moved;
        PlaceBubble(b, moved, animate: false);
        foreach (var part in b.Parts) PlaceBubble(part, Inside(moved, part.Slot), animate: false);
        if (_dragRider is { } on)   // Tastatur fährt auf ihrem Pad mit
        {
            var k = _layout[on.Id];
            PlaceBubble(on, k with { X = k.X + moved.X - _dragFrom.X, Y = k.Y + moved.Y - _dragFrom.Y }, animate: false);
        }

        // zeigen, wo die Blase beim Loslassen einrastet – samt Faden
        _dragDock = DockTarget(b, moved);
        string leaving = _docked.TryGetValue(b.Id, out var from) && DeviceLayout.IsPlainPad(from) ? from : "";   // verschwindet beim Herunternehmen
        var others = _dragDock is { } pair ? RootPlaces(b.Id) : RootPlaces(b.Id, leaving);
        _dragSnap = _dragDock is { } dock ? DockPlace(dock) : DeviceLayout.Snap(moved, others);
        if (_ghost == null)
        {
            _ghost = new Border
            {
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(1.5),
                BorderBrush = (Brush)FindResource("Accent99"),
                Background = (Brush)FindResource("Accent1F"),
                IsHitTestVisible = false,
            };
            Panel.SetZIndex(_ghost, 1);
            PreviewCanvas.Children.Add(_ghost);
        }
        _ghost.Visibility = Visibility.Visible;
        MoveTo(_ghost, ToScreen(_dragSnap), animate: false);
        DrawThreads(_dragDock != null ? others : others.Append(_dragSnap).ToList());
    }

    private DevicePlace _dragPlace;
    private Bubble? _dragRider;                        // Tastatur auf dem gezogenen Pad
    private (string Keyboard, string Pad)? _dragDock;  // beim Loslassen kommt die Tastatur auf dieses Pad

    /// <summary>So groß wird das Pad, wenn die Tastatur darauf liegt.</summary>
    private DevicePlace DockPlace((string Keyboard, string Pad) dock)
    {
        if (_docked.TryGetValue(dock.Keyboard, out var pad) && pad == dock.Pad) return _layout[pad];
        var still = _layout[_dragging!.Id == dock.Pad ? dock.Keyboard : dock.Pad];
        double w = _layout[dock.Keyboard].W + 2 * DeviceLayout.PadRim, h = 1 + 2 * DeviceLayout.PadRim;
        return new DevicePlace(still.CX - w / 2, still.CY - h / 2, w, h);
    }

    private void EndDrag(bool apply)
    {
        if (_dragging is not Bubble b) return;
        _dragging = null;   // vor dem Loslassen der Maus, sonst kommt LostMouseCapture hier nochmal an
        if (b.Body.IsMouseCaptured) b.Body.ReleaseMouseCapture();
        SetZ(b);
        if (_dragRider != null) SetZ(_dragRider);
        _dragRider = null;
        if (_ghost != null) _ghost.Visibility = Visibility.Collapsed;
        if (!apply) return;

        if (!_dragMoved)
        {
            // nur angeklickt: dieses Gerät auswählen (das Pad ohne Licht steht für seine Tastatur)
            string id = b.Device == null ? _docked.FirstOrDefault(x => x.Value == b.Id).Key ?? b.Id : b.Id;
            if (LightView.Visibility == Visibility.Visible) SelectTarget(_target == id ? null : id);
        }
        else
        {
            bool stays = _dragDock is { } d && _docked.TryGetValue(d.Keyboard, out var now) && now == d.Pad;
            if (_dragDock is { } dock && !stays) { PutOnPad(dock.Keyboard, dock.Pad); SaveSettings(); return; }
            if (_dragDock == null && _docked.ContainsKey(b.Id)) { TakeOff(b.Id, _dragPlace); PadsChanged(); SaveSettings(); return; }
            if (!stays) _layout[b.Id] = _dragSnap;
            ArrangeLayout();   // Tastatur auf dem gezogenen Pad kommt mit
            DeviceLayout.Normalize(_layout);
            PushLayout();
            SaveSettings();
        }
        LayoutPreview(animate: true);
    }

    private void UpdatePreview(EffectContext ctx)
    {
        // Bildschirm-Vorschau nie ganz schwarz, damit man den Effekt sieht
        double all = _engine.Off || _engine.IdleDark ? 0.12 : 0.25 + 0.75 * _engine.EffectiveBrightness;
        foreach (var b in _bubbles)
        {
            double shown = all * (0.25 + 0.75 * (b.Device?.Level ?? 1));
            int count = Math.Min(b.Cells.Count, b.Points.Length);
            Array.Clear(_glow);
            b.Fade.Begin(_engine.KeyOf(b.Id, ctx), ctx.RealTime, count, instant: ctx.TestT >= 0);
            for (int i = 0; i < count; i++)
            {
                var (r, g, bl) = Effects.Final(b.Points[i], ctx);
                (r, g, bl) = b.Fade.Mix(i, r * shown, g * shown, bl * shown);
                ((SolidColorBrush)b.Cells[i].Fill).Color = WpfColor.FromRgb(B(r), B(g), B(bl));
                ref var sum = ref _glow[b.GlowOf[i]];
                sum = (sum.R + r, sum.G + g, sum.B + bl, sum.N + 1);
            }
            // Schein = Mittel der Leuchtflächen davor; Stellen ohne Leuchtfläche nehmen die nächste
            for (int s = 0; s < GlowStops; s++)
            {
                int near = -1;
                for (int d = 0; d < GlowStops && near < 0; d++)
                    near = s - d >= 0 && _glow[s - d].N > 0 ? s - d : s + d < GlowStops && _glow[s + d].N > 0 ? s + d : -1;
                if (near < 0) break;
                var (r, g, bl, n) = _glow[near];
                b.GlowBrush.GradientStops[s].Color = WpfColor.FromRgb(B(r / n), B(g / n), B(bl / n));
            }
            // hinter der Hülle eines Bündels derselbe Schein wie bei seinem ersten Teil
            if (b.Shell is { } shell && shell.Parts[0] == b)
                for (int s = 0; s < GlowStops; s++) shell.GlowBrush.GradientStops[s].Color = b.GlowBrush.GradientStops[s].Color;
        }
    }

    private readonly (double R, double G, double B, int N)[] _glow = new (double, double, double, int)[GlowStops];

    // ---------- Farben ----------

    private void BuildSwatches()
    {
        foreach (var hex in Presets)
        {
            var color = Settings.FromHex(hex, (0, 0, 0));
            var swatch = new Button
            {
                Style = (Style)FindResource("Swatch"),
                Background = new SolidColorBrush(WpfColor.FromRgb(color.R, color.G, color.B)),
                ToolTip = Tip(hex),
            };
            swatch.Click += (_, _) => SetEditingColor(color);
            Swatches.Children.Add(swatch);
        }
    }

    private void SetEditingColor((byte R, byte G, byte B) color)
    {
        if (_editingColor == 1) _engine.Color1 = color; else _engine.Color2 = color;
        UpdateColorBoxes();
        SaveSoon();
    }

    private void UpdateColorBoxes()
    {
        var info = CurrentInfo;
        var c1 = _engine.Color1; var c2 = _engine.Color2;
        Color1Box.Background = new SolidColorBrush(WpfColor.FromRgb(c1.R, c1.G, c1.B));
        Color2Box.Background = new SolidColorBrush(WpfColor.FromRgb(c2.R, c2.G, c2.B));
        Color1Box.BorderBrush = _editingColor == 1 ? Brushes.White : new SolidColorBrush(WpfColor.FromArgb(0x30, 255, 255, 255));
        Color2Box.BorderBrush = _editingColor == 2 ? Brushes.White : new SolidColorBrush(WpfColor.FromArgb(0x30, 255, 255, 255));
        ((TextBlock)Color1Box.Content).Foreground = ReadableOn(c1);
        ((TextBlock)Color2Box.Content).Foreground = ReadableOn(c2);

        var picker = info.UsesColor1 || info.UsesColor2 ? Visibility.Visible : Visibility.Collapsed;
        ColorPickerPanel.Visibility = ColorBoxes.Visibility = picker;
        Color1Box.Opacity = info.UsesColor1 ? 1 : 0.35;
        Color2Box.Opacity = info.UsesColor2 ? 1 : 0.35;
        ColorHint.Text = !info.UsesColor1 && !info.UsesColor2
            ? Loc.F($"„{info.Name}“ wählt die Farben selbst.")
            : info.UsesColor2 ? Loc.T("Klick auf Farbe 1 oder 2, dann unten aussuchen.") : Loc.T("Dieser Effekt nutzt Farbe 1.");
    }

    private static Brush ReadableOn((byte R, byte G, byte B) c) =>
        (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) > 150 ? Brushes.Black : Brushes.White;

    private void Color1Box_Click(object sender, RoutedEventArgs e) { _editingColor = 1; UpdateColorBoxes(); }
    private void Color2Box_Click(object sender, RoutedEventArgs e) { _editingColor = 2; UpdateColorBoxes(); }

    private void HueSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        var (r, g, b) = Effects.Hsv(e.NewValue, 1, 1);
        SetEditingColor((B(r), B(g), B(b)));
    }

    // ---------- Regler ----------

    private void PowerButton_Click(object sender, RoutedEventArgs e) => TogglePower();

    private void TogglePower()
    {
        _engine.Off = !_engine.Off;
        UpdateKeyHook();
        PowerButton.Content = _engine.Off ? Loc.T("Licht an") : Loc.T("Licht aus");
        PowerButton.Style = (Style)FindResource(_engine.Off ? "KnopfLeise" : "Knopf");
        if (_tray?.ContextMenuStrip?.Items["power"] is System.Windows.Forms.ToolStripItem item)
            item.Text = _engine.Off ? Loc.T("Licht an") : Loc.T("Licht aus");
    }

    // ---------- Infobereich (Symbol unten rechts) ----------

    private void SetupTray()
    {
        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add(Loc.T("RGB Unifier öffnen"), null, (_, _) => ShowFromTray());
        menu.Items.Add(new System.Windows.Forms.ToolStripMenuItem(Loc.T("Licht aus"), null, (_, _) => TogglePower()) { Name = "power" });
        menu.Items.Add(new System.Windows.Forms.ToolStripMenuItem(Loc.T("Helligkeit")) { Name = "brightness" });
        menu.Items.Add(new System.Windows.Forms.ToolStripMenuItem(Loc.T("Favoriten")) { Name = "favorites" });
        menu.Items.Add(new System.Windows.Forms.ToolStripMenuItem(Loc.T("Profile")) { Name = "profiles" });
        menu.Items.Add(new System.Windows.Forms.ToolStripMenuItem("Timer") { Name = "timer" });
        menu.Items.Add(Loc.T("Discord-Anruf testen"), null, (_, _) => TestRing());
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add(Loc.T("Beenden"), null, (_, _) => ExitApp());
        menu.Opening += (_, _) => RefreshTrayQuick();
        // Beim Herunterfahren von Windows wirklich beenden (und das Licht zurückgeben)
        Application.Current.SessionEnding += (_, _) => _reallyExit = true;

        _tray = new System.Windows.Forms.NotifyIcon
        {
            Text = "RGB Unifier",
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!),
            ContextMenuStrip = menu,
            Visible = true,
        };
        _tray.DoubleClick += (_, _) => ShowFromTray();
    }

    private void HideToTray()
    {
        Hide();
        StopRendering();   // unsichtbar: Oberfläche nicht mitzeichnen, spart Leistung (das Licht läuft weiter)
    }

    /// <summary>App wirklich beenden: Licht an die Hersteller-Programme zurückgeben, Symbol entfernen.</summary>
    public void ExitApp()
    {
        _reallyExit = true;
        Close();
        Application.Current.Shutdown();
    }

    /// <summary>Fenster aus dem Hintergrund holen (Doppelklick aufs Symbol oder erneuter Start über die Verknüpfung).</summary>
    public void ShowFromTray()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
        StartRendering();
        ShowNews();
    }

    private void StartRendering()
    {
        if (_rendering) return;
        CompositionTarget.Rendering += OnFrame;
        _rendering = true;
    }

    private void StopRendering()
    {
        if (!_rendering) return;
        CompositionTarget.Rendering -= OnFrame;
        _rendering = false;
    }

    // ---------- Autostart ----------

    private void AutostartCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
#if UPDATETEST
        return;   // Testversion fasst den echten Autostart-Eintrag nie an
#endif
        try { Autostart.Set(AutostartCheck.IsChecked == true); }
        catch { AutostartCheck.IsChecked = Autostart.IsEnabled; }
    }

    // ---------- 60%-Keyboard ----------

    private void ShortcutCheck_Changed(object sender, RoutedEventArgs e) { _engine.ShortcutKeys = ShortcutCheck.IsChecked == true; SaveSoon(); }

    // ---------- Discord-Anrufe ----------

    private void DiscordCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        UpdateDiscordWatcher();
        SaveSoon();
    }

    private static string DiscordLog => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RGB Unifier", "discord-anrufe.log");

    private void UpdateDiscordWatcher()
    {
        bool on = DiscordCheck.IsChecked == true;
        if (on && _discord == null)
        {
            _discord = new DiscordCallWatcher(DiscordLog);
            _discord.RingingChanged += ringing => _engine.SetRinging(ringing);
            UpdateDiscordStatusLater();
        }
        else if (!on && _discord != null)
        {
            _discord.Dispose();
            _discord = null;
            _engine.SetRinging(false);
        }
        DiscordStatus.Text = on ? Loc.T("startet …") : Loc.T("aus – keine Wellen bei Anrufen");
    }

    private async void UpdateDiscordStatusLater()
    {
        await Task.Delay(1500);
        if (_discord != null) DiscordStatus.Text = _discord.Status;
    }

    private void RingTestButton_Click(object sender, RoutedEventArgs e) => TestRing();

    /// <summary>Zeigt die Anruf-Wellen 6 Sekunden lang, ohne dass jemand anruft.</summary>
    private void TestRing()
    {
        _engine.SetRinging(true);
        _ringTest?.Stop();
        _ringTest = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        _ringTest.Tick += (_, _) => { _ringTest!.Stop(); _engine.SetRinging(false); };
        _ringTest.Start();
    }

    private void SpeedSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        _engine.Speed = e.NewValue;
        UpdateLabels();
        SaveSoon();
    }

    private void BrightnessSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        _engine.Brightness = e.NewValue / 100;
        UpdateLabels();
        SaveSoon();
    }

    private void ReverseCheck_Changed(object sender, RoutedEventArgs e) { _engine.Reverse = ReverseCheck.IsChecked == true; SaveSoon(); }

    private void UpdateLabels()
    {
        if (SpeedValue == null || BrightnessValue == null) return;
        SpeedValue.Text = $"{SpeedSlider.Value:0.0}×";
        BrightnessValue.Text = $"{BrightnessSlider.Value:0} %";
    }
}
