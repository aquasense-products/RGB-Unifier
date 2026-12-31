using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfColor = System.Windows.Media.Color;

namespace RgbZentrale;

/// <summary>
/// Seit 1.11: ein Gerät anklicken und ihm einen eigenen Effekt geben, Tastatur aufs Mauspad legen,
/// Effekt-Kacheln, die ihren Effekt gleich zeigen.
/// </summary>
public partial class MainWindow
{
    private string? _target;   // angeklicktes Gerät; null = Effekte und Farben gelten für alle

    private DeviceUnit? TargetUnit => _target == null ? null : Units().FirstOrDefault(u => u.Id == _target);
    private DeviceLook? OwnLook(string? id) => id != null && ActiveProfile.DeviceLooks.TryGetValue(id, out var look) ? look : null;
    /// <summary>Kachel, die leuchten soll: beim angeklickten Gerät sein eigener Effekt (keiner = läuft wie alle).</summary>
    private string SelectedKey => _target == null ? CurrentKey : OwnLook(_target) is { } l ? LightLook.Key(l.Mode, l.CustomId) : "";
    private EffectInfo InfoOf(LightLook l) => Effects.Info(l.Mode, _settings.CustomEffects.FirstOrDefault(c => c.Id == l.CustomId));

    // ======================================================================
    // Gerät auswählen
    // ======================================================================

    private void SelectTarget(string? id)
    {
        if (id != null) id = UnitOf(id);   // ein gebündeltes Gerät steht für sein Bündel
        if (id != null && Units().All(u => u.Id != id)) id = null;
        if (id == _target && _draft == null) return;
        _draft = null;
        CloseEditor();
        if (_picking) SetPicking(false);
        _target = id;
        RefreshTarget();
        SettingsCardScroll.ScrollToTop();
    }

    /// <summary>Alles, was vom angeklickten Gerät abhängt: Kachel, rechte Karte, Rahmen in Liste und Vorschau.</summary>
    private void RefreshTarget()
    {
        if (_target != null && Units().All(u => u.Id != _target)) _target = null;
        bool was = _loading;
        _loading = true;
        string key = SelectedKey;
        foreach (var (k, tile) in _tiles) tile.IsChecked = k == key;
        _loading = was;
        UpdateEffectUi();
    }

    private void MarkTarget()
    {
        foreach (var (id, row) in _deviceRows) StyleRow(id, row, false);
        foreach (var b in _bubbles) if (!b.Demo && b.Shell == null) b.SetEdge(BubbleEdge(b, false));
    }

    private Brush BubbleEdge(Bubble b, bool hover) =>
        b.Id == _target ? (Brush)FindResource("Accent")
        : hover ? new SolidColorBrush(WpfColor.FromArgb(0x26, 255, 255, 255)) : b.Edge;

    /// <summary>Eigene Effekte des Profils ans Licht weitergeben.</summary>
    private void PushOwnLooks()
    {
        if (_settings.UsageProfiles.Count == 0) return;
        var looks = ActiveProfile.DeviceLooks.Where(x => x.Value.Mode != LightMode.Custom || _settings.CustomEffects.Any(c => c.Id == x.Value.CustomId))
            .Select(x => (x.Key, Look: EffectOverride.From(x.Key, x.Value, _settings.CustomEffects)))
            // der Effekt eines Bündels gilt für jedes seiner Geräte; ein altes eigenes eines gebündelten Geräts zählt nicht
            .SelectMany(x => BundleById(x.Key) is { } bundle ? bundle.Devices.Select(d => (Key: d, x.Look)) : BundleOf(x.Key) == null ? new[] { x } : Array.Empty<(string Key, EffectOverride Look)>())
            .ToDictionary(x => x.Key, x => x.Look);
        _engine.OwnLooks = looks.Count == 0 ? null : looks;
        UpdateKeyHook();
        UpdateProfileHint();
    }

    private void SelectOwnEffect(string device, LightMode mode, string customId)
    {
        var looks = ActiveProfile.DeviceLooks;
        if (!looks.TryGetValue(device, out var look))
        {
            // startet mit den Farben und dem Tempo, die gerade für alle gelten
            look = looks[device] = new DeviceLook
            {
                Color1 = Settings.ToHex(_engine.Color1), Color2 = Settings.ToHex(_engine.Color2), Speed = _engine.Speed, Reverse = _engine.Reverse,
            };
        }
        look.Mode = mode;
        look.CustomId = customId;
        OwnLooksChanged();
    }

    private void RemoveOwnLook(string device)
    {
        if (ActiveProfile.DeviceLooks.Remove(device)) OwnLooksChanged();
    }

    private void OwnLooksChanged()
    {
        PushOwnLooks();
        RefreshTarget();
        SaveSoon();
    }

    private string OwnLooksText()
    {
        var names = Units(active: true).Where(u => OwnLook(u.Id) != null).Select(u => u.Name).ToList();
        return names.Count == 0 ? "" : Loc.F($"Eigener Effekt: {string.Join(", ", names)}");
    }

    // ======================================================================
    // Rechte Karte für ein einzelnes Gerät
    // ======================================================================

    private void UpdateTargetPanel()
    {
        var unit = TargetUnit;
        bool any = unit != null || _draft != null;
        GlobalPanel.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        DevicePanel.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        DevicePanel.Children.Clear();
        MarkTarget();
        if (_tintFor != null && (_draft != null || unit == null || unit.Devices.All(d => d.Id != _tintFor))) CloseTint();
        if (_draft != null) { FillDraftPanel(_draft); return; }
        if (unit == null) return;

        var bundle = unit.Bundle;
        var look = OwnLook(unit.Id);
        EffectTitle.Text = look != null ? $"{unit.Name}: {InfoOf(look).Name}" : unit.Name;
        EffectDescription.Text = look != null
            ? bundle != null ? Loc.F($"Läuft auf allen Geräten in diesem Bündel. Die anderen zeigen „{CurrentInfo.Name}“ oder ihren eigenen Effekt.") : Loc.F($"Läuft nur auf diesem Gerät. Die anderen zeigen „{CurrentInfo.Name}“ oder ihren eigenen Effekt.")
            : bundle != null ? Loc.T("Klick einen Effekt an, dann läuft er auf allen Geräten in diesem Bündel.") : Loc.T("Klick einen Effekt an, dann läuft er nur auf diesem Gerät.");

        var head = new DockPanel();
        var done = new Button { Style = (Style)FindResource("KnopfKlein"), Content = Loc.T("Alle Geräte"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8, 0, 0, 0), ToolTip = Tip(Loc.T("Auswahl aufheben (Esc)")) };
        done.Click += (_, _) => SelectTarget(null);
        DockPanel.SetDock(done, Dock.Right);
        head.Children.Add(done);
        var names = new StackPanel();
        names.Children.Add(new TextBlock { Text = unit.Name, FontSize = 15, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        names.Children.Add(Note(UnitInfo(unit)));
        head.Children.Add(names);
        DevicePanel.Children.Add(head);

        var on = Check(Loc.T(bundle != null ? "Bündel an" : "Gerät an"), unit.Enabled, v => { SetUnitEnabled(unit, v); DeviceToggled(); RefreshDevices(); });
        on.Margin = new Thickness(0, 12, 0, 6);
        DevicePanel.Children.Add(on);
        DevicePanel.Children.Add(FullWidth(SliderRow(Loc.T("Helligkeit"), 5, 100, unit.Devices[0].Level * 100, v => $"{v:0} %", v => SetUnitLevel(unit, v))));
        if (bundle == null) AddTintSection(unit.Devices[0]);

        DevicePanel.Children.Add(Section(Loc.T("Effekt")));
        if (look == null)
        {
            DevicePanel.Children.Add(Note(Loc.F($"Läuft wie alle Geräte ({CurrentInfo.Name}). Klick links einen Effekt an, um ihn nur hier laufen zu lassen.")));
        }
        else
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var back = new Button { Style = (Style)FindResource("KnopfKlein"), Content = Loc.T("Wie alle"), ToolTip = Tip(Loc.T("Eigenen Effekt entfernen")), Margin = new Thickness(8, 0, 0, 0) };
            back.Click += (_, _) => { CloseEditor(); RemoveOwnLook(unit.Id); };
            DockPanel.SetDock(back, Dock.Right);
            row.Children.Add(back);
            row.Children.Add(new TextBlock { Text = InfoOf(look).Name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            DevicePanel.Children.Add(row);
            if (look.Mode == LightMode.Custom && _editing == null && _settings.CustomEffects.FirstOrDefault(c => c.Id == look.CustomId) is { } custom)
            {
                var edit = new Button { Style = (Style)FindResource("KnopfKlein"), Content = Loc.T("Effekt bearbeiten"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 10) };
                edit.Click += (_, _) => EditCustom(custom);
                DevicePanel.Children.Add(edit);
            }
            var details = new StackPanel();
            FillLookDetails(details, look, () => { PushOwnLooks(); SaveSoon(); }, unit.Id);
            DevicePanel.Children.Add(details);
        }
        if (_engine.Active != null) DevicePanel.Children.Add(Note(Loc.T("Gerade läuft ein Programm-Profil oder der Ruhemodus. Der gilt für alle Geräte.")));

        if (bundle != null) AddBundleSection(unit, bundle);
        else
        {
            AddPadSection(unit.Devices[0]);
            AddJoinSection(unit.Devices[0]);
        }
    }

    private TextBlock Note(string text) => new() { Text = text, FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("Muted"), Margin = new Thickness(0, 1, 0, 6) };
    private TextBlock Section(string text) => new() { Text = text, Style = (Style)FindResource("SectionTitle"), Margin = new Thickness(0, 14, 0, 8) };
    private static FrameworkElement FullWidth(FrameworkElement row) { row.Width = double.NaN; row.HorizontalAlignment = HorizontalAlignment.Stretch; return row; }

    private void SetDeviceLevel(DeviceEntry entry, double percent)
    {
        entry.Level = percent / 100;
        if (percent > 99.5) _settings.DeviceBrightness.Remove(entry.Id); else _settings.DeviceBrightness[entry.Id] = Math.Round(entry.Level, 2);
        SaveSoon();
    }

    // ======================================================================
    // Geräteliste links
    // ======================================================================

    private readonly Dictionary<string, Border> _deviceRows = new();

    private Border DeviceRow(DeviceEntry entry) => UnitRow(new(entry.Id, entry.Name, null, new() { entry }));

    /// <summary>Eine Zeile für ein Gerät oder ein Bündel; right und below nur beim Bündel (Aufklappen und seine Geräte).</summary>
    private Border UnitRow(DeviceUnit entry, FrameworkElement? right = null, FrameworkElement? below = null)
    {
        var row = new DockPanel();
        if (below != null) { DockPanel.SetDock(below, Dock.Bottom); row.Children.Add(below); }
        if (right != null) { DockPanel.SetDock(right, Dock.Right); row.Children.Add(right); }
        var toggle = new CheckBox { IsChecked = entry.Enabled, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = Tip(Loc.T(entry.Bundle != null ? "Bündel an/aus" : "Gerät an/aus")) };
        System.Windows.Automation.AutomationProperties.SetName(toggle, Loc.F($"{entry.Name} an/aus"));
        void Toggle(bool on)
        {
            SetUnitEnabled(entry, on);
            DeviceToggled();
            if (_target == entry.Id) UpdateTargetPanel();
        }
        toggle.Checked += (_, _) => Toggle(true);
        toggle.Unchecked += (_, _) => Toggle(false);
        row.Children.Add(toggle);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = entry.Name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(new TextBlock { FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis });
        // Knopf ohne eigenes Aussehen: so geht die Auswahl auch mit der Tastatur
        var pick = new Button { Content = text, Template = BareButton, Cursor = Cursors.Hand, HorizontalContentAlignment = HorizontalAlignment.Left };
        System.Windows.Automation.AutomationProperties.SetName(pick, Loc.F($"{entry.Name} auswählen"));
        pick.Click += (_, _) => SelectTarget(_target == entry.Id ? null : entry.Id);
        row.Children.Add(pick);

        var tile = new Border { Child = row, CornerRadius = new CornerRadius(11), Padding = new Thickness(10, 7, 9, 7), Margin = new Thickness(0, 0, 0, 6), BorderThickness = new Thickness(1), Tag = text.Children[1] };
        tile.MouseEnter += (_, _) => StyleRow(entry.Id, tile, true);
        tile.MouseLeave += (_, _) => StyleRow(entry.Id, tile, false);
        _deviceRows[entry.Id] = tile;
        StyleRow(entry.Id, tile, false);
        return tile;
    }

    private void StyleRow(string id, Border row, bool hover)
    {
        bool selected = id == _target;
        row.Background = selected ? (Brush)FindResource("Accent1F") : new SolidColorBrush(WpfColor.FromArgb((byte)(hover ? 0x14 : 0x0A), 255, 255, 255));
        row.BorderBrush = selected ? (Brush)FindResource("Accent99") : new LinearGradientBrush(WpfColor.FromArgb(0x22, 255, 255, 255), WpfColor.FromArgb(0x08, 255, 255, 255), 90);
        if (row.Tag is not TextBlock sub || Units().FirstOrDefault(u => u.Id == id) is not { } unit) return;
        var look = OwnLook(id);
        sub.Text = look != null ? Loc.F($"Eigen: {InfoOf(look).Name}") : unit.Bundle == null ? UnitInfo(unit) : unit.Devices.Count == 1 ? Loc.T("1 Gerät") : Loc.F($"{unit.Devices.Count} Geräte");
        sub.Foreground = (Brush)FindResource(look != null ? "Accent" : "Muted");
    }

    // ======================================================================
    // Tastatur auf dem Mauspad
    // ======================================================================

    private Dictionary<string, string> _docked = new();   // Tastatur → Pad, soweit gerade beide da sind

    private bool IsPad(DeviceEntry d) => KindOf(d.Id, d) == DeviceKind.Mousepad;
    private static bool IsKeyboardKind(DeviceKind k) => k is DeviceKind.Keyboard or >= DeviceKind.Keyboard100 and <= DeviceKind.Keyboard60;
    private bool IsKeyboard(DeviceEntry d) => IsKeyboardKind(KindOf(d.Id, d));

    /// <summary>Pads um ihre Tastaturen legen, Überdeckungen auflösen und die Anordnung ans Licht geben.</summary>
    private void ArrangeLayout()
    {
        PlaceBundles();
        var active = Units(active: true).Select(u => u.Id).ToList();
        _docked = DeviceLayout.ApplyPads(_layout, active, _settings.PadLinks);
        DeviceLayout.ResolveOverlaps(DeviceLayout.Roots(active, _docked), _layout);
        DeviceLayout.ApplyPads(_layout, active, _settings.PadLinks);   // ist ein Pad gewandert, kommt die Tastatur mit
        PushLayout();
    }

    private void PutOnPad(string keyboard, string pad)
    {
        // jedes Pad trägt nur eine Tastatur
        foreach (var other in _settings.PadLinks.Where(x => x.Value == pad).Select(x => x.Key).ToList()) TakeOff(other, null);
        if (_settings.PadLinks.ContainsKey(keyboard)) TakeOff(keyboard, null);
        _settings.PadLinks[keyboard] = pad;
        ArrangeLayout();
        PadsChanged();
    }

    /// <summary>Tastatur vom Pad nehmen und an den nächsten freien Platz setzen (wish = wo sie losgelassen wurde).</summary>
    private void TakeOff(string keyboard, DevicePlace? wish)
    {
        if (!_settings.PadLinks.Remove(keyboard, out var pad)) return;
        var active = Units(active: true).Select(u => u.Id).ToList();
        _docked = DeviceLayout.ApplyPads(_layout, active, _settings.PadLinks);
        if (_layout.TryGetValue(keyboard, out var now) && (wish != null || !DeviceLayout.IsPlainPad(pad)))
        {
            var others = DeviceLayout.Roots(active, _docked).Where(id => id != keyboard && _layout.ContainsKey(id)).Select(id => _layout[id]).ToList();
            _layout[keyboard] = DeviceLayout.Snap(wish ?? now, others);
        }
        ArrangeLayout();
    }

    private void PadsChanged()
    {
        DeviceLayout.Normalize(_layout);
        PushLayout();
        RebuildPreview();
        if (_target != null) UpdateTargetPanel();
        SaveSoon();
    }

    private void AddPadSection(DeviceEntry device)
    {
        bool keyboard = IsKeyboard(device), pad = !keyboard && IsPad(device);
        if (!keyboard && !pad || !device.Enabled) return;
        DevicePanel.Children.Add(Section(Loc.T(keyboard ? "Mauspad" : "Tastatur")));

        string? linked = keyboard ? _docked.ContainsKey(device.Id) ? device.Id : null : _docked.FirstOrDefault(x => x.Value == device.Id).Key;
        if (linked != null)
        {
            string other = keyboard ? _docked[linked] : linked;
            string name = _engine.Devices.FirstOrDefault(d => d.Id == other)?.Name ?? Loc.T("Mauspad ohne Licht");
            DevicePanel.Children.Add(Note(keyboard ? Loc.F($"Liegt auf: {name}") : Loc.F($"Darauf liegt: {name}")));
            PadButton(Loc.T(keyboard ? "Vom Mauspad nehmen" : "Tastatur herunternehmen"), () => { TakeOff(linked, null); PadsChanged(); });
            return;
        }
        var active = _engine.Devices.Where(d => d.Enabled && BundleOf(d.Id) == null).ToList();
        if (keyboard)
        {
            DevicePanel.Children.Add(Note(Loc.T("Liegt deine Tastatur auf einem großen Mauspad? Dann zeigt die Vorschau es auch so.")));
            foreach (var p in active.Where(d => IsPad(d) && !_docked.ContainsValue(d.Id)))
                PadButton(Loc.F($"Auf {p.Name} legen"), () => PutOnPad(device.Id, p.Id));
            PadButton(Loc.T("Auf ein Mauspad ohne Licht legen"), () => PutOnPad(device.Id, DeviceLayout.PlainPad(device.Id)));
            return;
        }
        var boards = active.Where(d => IsKeyboard(d) && !_docked.ContainsKey(d.Id)).ToList();
        if (boards.Count == 0) DevicePanel.Children.Add(Note(Loc.T("Keine freie Tastatur da.")));
        foreach (var k in boards) PadButton(Loc.F($"{k.Name} darauf legen"), () => PutOnPad(k.Id, device.Id));

        void PadButton(string text, Action click)
        {
            var b = new Button { Style = (Style)FindResource("KnopfKlein"), Content = text, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 6) };
            b.Click += (_, _) => click();
            DevicePanel.Children.Add(b);
        }
    }

    /// <summary>Beim Ziehen: Liegt die Mitte über einem Pad (bzw. das Pad über einer Tastatur), wird daraus ein Paar.</summary>
    private (string Keyboard, string Pad)? DockTarget(Bubble b, DevicePlace moved)
    {
        bool Over(DevicePlace p) => moved.CX > p.X && moved.CX < p.Right && moved.CY > p.Y && moved.CY < p.Bottom;
        if (b.Device is not { } device) return null;
        if (IsKeyboard(device))
        {
            if (_docked.TryGetValue(b.Id, out var own) && Over(_layout[own])) return (b.Id, own);
            foreach (var p in _bubbles)
                if (p.Shell == null && p.Device is { } d && IsPad(d) && !_docked.ContainsValue(p.Id) && Over(_layout[p.Id])) return (b.Id, p.Id);
        }
        else if (IsPad(device) && !_docked.ContainsValue(b.Id))
        {
            foreach (var k in _bubbles)
                if (k.Shell == null && k.Device is { } d && IsKeyboard(d) && !_docked.ContainsKey(k.Id) && Over(_layout[k.Id])) return (k.Id, b.Id);
        }
        return null;
    }

    // ======================================================================
    // Lebendige Kacheln: jede zeigt ihren Effekt im Kleinen
    // ======================================================================

    private sealed class LiveTile
    {
        public const int W = 24, H = 12;
        public required RadioButton Tile;
        public required WriteableBitmap Bitmap;
        public required LightMode Mode;
        public required string CustomId;
        public BakedEffect? Custom;
        public bool Drawn;
        public readonly int[] Pixels = new int[W * H];
    }

    private readonly List<LiveTile> _live = new();

    /// <summary>Lässt sich der Effekt ohne Bildschirm, Ton oder Tasten zeigen? Die anderen behalten ihr Symbol.</summary>
    private static bool CanShowLive(LightMode mode, EffectInfo info) => info.Category != EffectCategory.Reactive;

    private FrameworkElement LiveIcon(LightMode mode, string customId, RadioButton tile)
    {
        var bitmap = new WriteableBitmap(LiveTile.W, LiveTile.H, 96, 96, PixelFormats.Bgr32, null);
        var custom = _settings.CustomEffects.FirstOrDefault(c => c.Id == customId);
        _live.Add(new LiveTile { Tile = tile, Bitmap = bitmap, Mode = mode, CustomId = customId, Custom = custom == null ? null : new BakedEffect(custom) });
        var picture = new Border { Width = TileWidth - 12, Height = 46, CornerRadius = new CornerRadius(8), Background = new ImageBrush(bitmap) { Stretch = Stretch.Fill }, VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.Linear);
        return picture;
    }

    /// <summary>Alle sichtbaren Kacheln in jedem Bild neu malen, damit sie flüssig laufen.</summary>
    private void UpdateLiveTiles(double t)
    {
        if (_live.Count == 0 || LightView.Visibility != Visibility.Visible || EffectBrowser.Visibility != Visibility.Visible) return;
        double view = EffectScroll.ActualHeight;
        foreach (var live in _live)
        {
            if (live.Tile.Visibility != Visibility.Visible || !live.Tile.IsVisible || _calm && live.Drawn) continue;
            double y = live.Tile.TranslatePoint(new Point(0, 0), EffectScroll).Y;
            if (y > view || y + live.Tile.ActualHeight < 0) continue;
            DrawTile(live, _calm ? 3 : t);
        }
    }

    private void DrawTile(LiveTile live, double t)
    {
#if UPDATETEST
        var watch = System.Diagnostics.Stopwatch.StartNew();
#endif
        var look = OwnLook(_target);
        var ctx = new EffectContext
        {
            Mode = live.Mode, Custom = live.Custom, T = t, RealTime = t,
            C1 = look != null ? Settings.FromHex(look.Color1, _engine.Color1) : _engine.Color1,
            C2 = look != null ? Settings.FromHex(look.Color2, _engine.Color2) : _engine.Color2,
        };
        for (int i = 0; i < live.Pixels.Length; i++)
        {
            double x = (i % LiveTile.W + 0.5) / LiveTile.W, y = (i / LiveTile.W + 0.5) / LiveTile.H;
            var (r, g, b) = Effects.ColorAt(new LedPoint(x, y, x, y, i, false, 1, 99, RGB.NET.Core.LedId.Invalid, 0.45, false, "", 0.45), ctx);
            live.Pixels[i] = B(r) << 16 | B(g) << 8 | B(b);
        }
        live.Bitmap.WritePixels(new Int32Rect(0, 0, LiveTile.W, LiveTile.H), live.Pixels, LiveTile.W * 4, 0);
        live.Drawn = true;
#if UPDATETEST
        TileDraws++;
        TileMs.Add((live.Mode, watch.Elapsed.TotalMilliseconds));
#endif
    }
}
