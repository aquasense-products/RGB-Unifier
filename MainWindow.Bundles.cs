using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using WpfColor = System.Windows.Media.Color;

namespace RgbZentrale;

/// <summary>Geräte bündeln (seit 1.12.1): Lüfter, RAM, Mainboard … verhalten sich wie ein Gerät und stehen als eins in Vorschau und Liste.</summary>
public partial class MainWindow
{
    /// <summary>Was sich einzeln auswählen lässt: ein Gerät oder ein Bündel mit den Geräten, die davon gerade da sind.</summary>
    private sealed record DeviceUnit(string Id, string Name, DeviceBundle? Bundle, List<DeviceEntry> Devices)
    {
        public bool Enabled => Devices.Any(d => d.Enabled);
    }

    private sealed record BundlePart(Bubble Shell, DevicePlace Slot, DeviceIcons.Icon? Art, string Label);

    /// <summary>Auswahl im Fenster rechts, bevor daraus ein Bündel wird. Id = null: neues Bündel.</summary>
    private sealed class BundleDraft
    {
        public string? Id;
        public string Name = "";
        public readonly HashSet<string> Devices = new();
    }

    private BundleDraft? _draft;
    private string _pickedPart = "";                       // Teil, auf das zuletzt mit der Pipette geklickt wurde
    private readonly HashSet<string> _foldedBundles = new();   // in der Liste zugeklappt

    private DeviceBundle? BundleOf(string device) => _settings.Bundles.FirstOrDefault(b => b.Devices.Contains(device));
    private DeviceBundle? BundleById(string? id) => id == null ? null : _settings.Bundles.FirstOrDefault(b => b.Id == id);
    private string UnitOf(string device) => BundleOf(device)?.Id ?? device;

    /// <summary>Geräte in ihrer Reihenfolge; ein Bündel steht dort, wo sein erstes Gerät steht.</summary>
    private List<DeviceUnit> Units(bool active = false)
    {
        var result = new List<DeviceUnit>();
        foreach (var d in _engine.Devices)
        {
            if (active && !d.Enabled) continue;
            var bundle = BundleOf(d.Id);
            if (bundle == null) { result.Add(new(d.Id, d.Name, null, new() { d })); continue; }
            var unit = result.FirstOrDefault(u => u.Id == bundle.Id);
            if (unit == null) result.Add(unit = new(bundle.Id, bundle.Name, bundle, new()));
            unit.Devices.Add(d);
        }
        return result;
    }

    private static string UnitInfo(DeviceUnit unit) => unit.Bundle == null ? $"{unit.Devices[0].Manufacturer} · {unit.Devices[0].LedCount} LEDs" : BundledText(unit.Devices.Count);
    private static string BundledText(int count) => count == 1 ? Loc.T("1 Gerät im Bündel") : Loc.F($"{count} Geräte gebündelt");
    private string KindName(DeviceEntry d)
    {
        var kind = KindOf(d.Id, d);
        return kind == DeviceKind.Other ? d.Name : IsKeyboardKind(kind) ? Loc.T("Tastatur") : DeviceIcons.Names.First(n => n.Kind == kind).Name;
    }

    // ======================================================================
    // Platz im Aufbau
    // ======================================================================

    private BundleShape ShapeOf(DeviceBundle bundle, List<DeviceEntry> devices) =>
        BundleShape.Of(_settings.DeviceIcons ? bundle.Look : BundleLook.Frame, devices.Select(d => KindOf(d.Id, d)).ToList());

    /// <summary>Jedem Bündel einen Platz in der Größe geben, die es gerade braucht. Seine Geräte haben dann keinen eigenen mehr.</summary>
    private void PlaceBundles()
    {
        bool closed = false;
        foreach (var unit in Units().Where(u => u.Bundle != null))
        {
            var here = unit.Enabled ? unit.Devices.Where(d => d.Enabled).ToList() : unit.Devices;
            var shape = ShapeOf(unit.Bundle!, here);
            var old = unit.Devices.Where(d => _layout.ContainsKey(d.Id)).ToList();
            if (!_layout.ContainsKey(unit.Id))   // entsteht dort, wo das erste seiner Geräte stand
                _layout[unit.Id] = old.Count > 0 ? _layout[old.MinBy(d => _layout[d.Id].X)!.Id] : DeviceLayout.AppendRight(_layout.Values, shape.W);
            foreach (var d in old) { _layout.Remove(d.Id); closed = true; }
            var p = _layout[unit.Id];
            if (Math.Abs(p.W - shape.W) + Math.Abs(p.H - shape.H) > 0.001) DeviceLayout.Resize(_layout, unit.Id, shape.W, shape.H);
        }
        if (closed) DeviceLayout.CloseGaps(_layout, Units(active: true).Select(u => u.Id).ToList());
    }

    /// <summary>
    /// Wo das Bündel für die Effekte liegt: über die volle Breite, aber nur so hoch wie jedes andere Gerät.
    /// So ändert der Wechsel zwischen Gehäuse und Rahmen am Licht der anderen Geräte nichts in der Höhe.
    /// </summary>
    private static DevicePlace LitBundle(DevicePlace p) => p with { Y = p.CY - 0.5, H = 1 };
    private DevicePlace LitPlace(Bubble b) => b.Shell is { } shell ? LitBundle(_layout[shell.Id]) : PlaceOf(b);

    /// <summary>Anordnung ans Licht geben. Alle Geräte eines Bündels liegen auf demselben Platz, deshalb zeigen sie im selben Moment dasselbe.</summary>
    private void PushLayout()
    {
        var lit = new Dictionary<string, DevicePlace>(_layout);
        var groups = new Dictionary<string, string>();
        foreach (var bundle in _settings.Bundles)
            foreach (var id in bundle.Devices)
            {
                groups[id] = bundle.Id;
                if (_layout.TryGetValue(bundle.Id, out var p)) lit[id] = LitBundle(p);
            }
        _engine.Groups = groups;
        _engine.SetLayout(lit);
    }

    // ======================================================================
    // Vorschau
    // ======================================================================

    private void AddBundleBubbles(DeviceUnit unit)
    {
        var bundle = unit.Bundle!;
        var shape = ShapeOf(bundle, unit.Devices);
        var kinds = unit.Devices.Select(d => KindOf(d.Id, d)).ToList();
        var shell = new Bubble { Id = unit.Id, NoLabel = true, Spots = new(), Label = new TextBlock() };
        FrameworkElement view;
        if (shape.Case)
        {
            var (hull, rim) = DeviceIcons.CaseShell(kinds, unit.Name, BundledText(unit.Devices.Count), (Brush)FindResource("Text"), (Brush)FindResource("Muted"));
            view = hull;
            shell.Edge = rim.Stroke;
            shell.SetEdge = edge => rim.Stroke = edge;
        }
        else
        {
            var frame = new Border
            {
                Margin = new Thickness(0, 9, 0, 0), CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1.5),
                Background = new SolidColorBrush(WpfColor.FromArgb(0x96, 0x14, 0x18, 0x20)), BorderBrush = (Brush)FindResource("Accent66"),
            };
            var title = new TextBlock { FontSize = 11, Foreground = (Brush)FindResource("Text"), TextTrimming = TextTrimming.CharacterEllipsis };
            title.Inlines.Add(new System.Windows.Documents.Run(unit.Name) { FontWeight = FontWeights.SemiBold });
            title.Inlines.Add(new System.Windows.Documents.Run("  ·  " + BundledText(unit.Devices.Count)) { Foreground = (Brush)FindResource("Muted") });
            var pill = new Border
            {
                Child = title, CornerRadius = new CornerRadius(9), Padding = new Thickness(9, 1, 9, 2), Margin = new Thickness(14, 0, 14, 0), BorderThickness = new Thickness(1.5),
                Background = new SolidColorBrush(WpfColor.FromRgb(0x14, 0x18, 0x20)), BorderBrush = frame.BorderBrush, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            };
            view = new Grid { Children = { frame, pill } };
            shell.Edge = frame.BorderBrush;
            shell.SetEdge = edge => frame.BorderBrush = pill.BorderBrush = edge;
        }
        shell.Body = new Border { Child = view, Background = Brushes.Transparent, Cursor = Cursors.SizeAll, ToolTip = Tip(Loc.F($"{unit.Name}: {string.Join(", ", unit.Devices.Select(d => d.Name))}")) };
        FinishBubble(shell, icons: true, rightClick: null);
        _bubbles.Add(shell);

        // von hinten nach vorne: Mainboard, dann was darauf steckt, zuletzt die Grafikkarte
        int Depth(int i) => !shape.Case ? 0 : kinds[i] switch { DeviceKind.Mainboard => 0, DeviceKind.Gpu => 2, _ => 1 };
        foreach (int i in Enumerable.Range(0, unit.Devices.Count).OrderBy(Depth))
        {
            var d = unit.Devices[i];
            var (slot, pieces) = shape.Slots[i];
            var art = !shape.Case ? null : pieces == 0 ? DeviceIcons.Create(kinds[i], d) : DeviceIcons.CasePart(kinds[i], slot.W * 100, slot.H * 100, pieces);
            var part = CreateBubble(d.Id, d.Name, slot.W, demo: false, d, new BundlePart(shell, slot, art, KindName(d)));
            shell.Parts.Add(part);
            _bubbles.Add(part);
        }
    }

    // ======================================================================
    // Bündeln, ändern, auflösen
    // ======================================================================

    private void OpenDraft(DeviceBundle? bundle, string? with = null)
    {
        CloseEditor();
        if (_picking) SetPicking(false);
        var free = _engine.Devices.Where(d => BundleOf(d.Id) == null).ToList();
        var draft = new BundleDraft { Id = bundle?.Id, Name = bundle?.Name ?? (_settings.Bundles.Any(b => b.Name == Loc.T("Mein PC")) ? Loc.T("Bündel") : Loc.T("Mein PC")) };
        if (bundle != null) draft.Devices.UnionWith(bundle.Devices);
        else
        {
            // Teile, die in einem PC stecken, sind schon angehakt
            bool pc = with == null || BundleShape.IsPcPart(KindOf(with, free.FirstOrDefault(d => d.Id == with)));
            if (pc) draft.Devices.UnionWith(free.Where(d => KindOf(d.Id, d) is var k && k != DeviceKind.Other && BundleShape.IsPcPart(k)).Select(d => d.Id));
            if (with != null) draft.Devices.Add(with);
        }
        _target = bundle?.Id;
        _draft = draft;
        RefreshTarget();
        SettingsCardScroll.ScrollToTop();
    }

    private void FillDraftPanel(BundleDraft draft)
    {
        EffectTitle.Text = Loc.T(draft.Id == null ? "Geräte bündeln" : "Bündel ändern");
        EffectDescription.Text = Loc.T("Rechts auswählen, welche Geräte zusammengehören.");
        DevicePanel.Children.Add(new TextBlock { Text = EffectTitle.Text, FontSize = 15, FontWeight = FontWeights.SemiBold });
        DevicePanel.Children.Add(Note(Loc.T("Gebündelte Geräte verhalten sich wie eins: ein Effekt, eine Helligkeit, und alle leuchten gleichzeitig gleich.")));

        DevicePanel.Children.Add(Section(Loc.T("Name")));
        var name = new TextBox { Text = draft.Name, MaxLength = 24, Tag = "Name" };
        System.Windows.Automation.AutomationProperties.SetName(name, Loc.T("Name des Bündels"));
        name.TextChanged += (_, _) => draft.Name = name.Text;
        DevicePanel.Children.Add(name);

        var save = new Button { Style = (Style)FindResource("Knopf"), Content = Loc.T(draft.Id == null ? "Bündeln" : "Fertig"), Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 8, 0) };
        var hint = Note(Loc.T("Wähle mindestens zwei Geräte."));
        void Check2() { save.IsEnabled = draft.Devices.Count >= 2; hint.Visibility = save.IsEnabled ? Visibility.Collapsed : Visibility.Visible; }

        DevicePanel.Children.Add(Section(Loc.T("Geräte")));
        var devices = _engine.Devices.Where(d => BundleOf(d.Id) is var b && (b == null || b.Id == draft.Id)).ToList();
        foreach (var d in devices)
        {
            var box = Check(d.Name, draft.Devices.Contains(d.Id), on => { if (on) draft.Devices.Add(d.Id); else draft.Devices.Remove(d.Id); Check2(); });
            box.Content = new TextBlock { Text = KindName(d) == d.Name ? d.Name : $"{d.Name} ({KindName(d)})", TextTrimming = TextTrimming.CharacterEllipsis };
            DevicePanel.Children.Add(box);
        }
        int away = draft.Devices.Count(id => devices.All(d => d.Id != id));
        if (away > 0) DevicePanel.Children.Add(Note(away == 1 ? Loc.T("Ein weiteres Gerät ist gerade nicht verbunden und bleibt dabei.") : Loc.F($"{away} weitere Geräte sind gerade nicht verbunden und bleiben dabei.")));
        DevicePanel.Children.Add(hint);

        var row = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        save.Click += (_, _) => SaveDraft(draft);
        var cancel = new Button { Style = (Style)FindResource("KnopfLeise"), Content = Loc.T("Abbrechen"), Padding = new Thickness(12, 6, 12, 6) };
        cancel.Click += (_, _) => { _draft = null; RefreshTarget(); };
        row.Children.Add(save);
        row.Children.Add(cancel);
        DevicePanel.Children.Add(row);
        Check2();
    }

    private void SaveDraft(BundleDraft draft)
    {
        if (draft.Devices.Count < 2) return;
        _draft = null;
        var present = _engine.Devices.Where(d => draft.Devices.Contains(d.Id)).ToList();
        var ids = present.Select(d => d.Id).Concat(draft.Devices.Where(id => present.All(d => d.Id != id))).ToList();
        var bundle = BundleById(draft.Id);
        bool on = present.Any(d => d.Enabled);
        double level = present.Count == 0 ? 1 : present.Max(d => d.Level);
        if (bundle == null)
        {
            bool pc = present.Count > 0 && present.All(d => BundleShape.IsPcPart(KindOf(d.Id, d)));
            _settings.Bundles.Add(bundle = new DeviceBundle { Look = pc ? BundleLook.Case : BundleLook.Frame });
        }
        else
        {
            if (Units().FirstOrDefault(u => u.Id == bundle.Id) is { } was) { on = was.Enabled; level = was.Devices[0].Level; }
            var leaving = bundle.Devices.Except(ids).ToList();
            Release(bundle, leaving);
            foreach (var d in _engine.Devices.Where(d => leaving.Contains(d.Id))) _layout[d.Id] = DeviceLayout.AppendRight(_layout.Values, DeviceLayout.WidthOf(d));
        }
        var joining = ids.Except(bundle.Devices).ToList();
        bundle.Name = string.IsNullOrWhiteSpace(draft.Name) ? Loc.T("Bündel") : draft.Name.Trim();
        bundle.Devices = ids;
        foreach (var profile in _settings.UsageProfiles)
            foreach (var id in joining) profile.DeviceLooks.Remove(id);
        MoveOrigins(id => joining.Contains(id) ? bundle.Id : id);
        var unit = Units().FirstOrDefault(u => u.Id == bundle.Id);
        if (unit != null)
        {
            SetUnitEnabled(unit, on);
            SetUnitLevel(unit, level * 100);
        }
        _target = unit?.Id;
        BundlesChanged();
    }

    private void DissolveBundle(DeviceBundle bundle)
    {
        var here = _engine.Devices.Where(d => bundle.Devices.Contains(d.Id)).ToList();
        Release(bundle, bundle.Devices);
        foreach (var profile in _settings.UsageProfiles) profile.DeviceLooks.Remove(bundle.Id);
        MoveOrigins(id => id == bundle.Id ? here.FirstOrDefault()?.Id ?? "" : id);
        _settings.Bundles.Remove(bundle);
        if (_layout.ContainsKey(bundle.Id))
        {
            // die Geräte stehen danach nebeneinander, wo das Bündel war
            DeviceLayout.Resize(_layout, bundle.Id, here.Sum(d => DeviceLayout.WidthOf(d) + DeviceLayout.Gap) - DeviceLayout.Gap, 1);
            _layout.Remove(bundle.Id, out var place);
            double x = place.X;
            foreach (var d in here)
            {
                _layout[d.Id] = new DevicePlace(x, place.Y, DeviceLayout.WidthOf(d), 1);
                x += DeviceLayout.WidthOf(d) + DeviceLayout.Gap;
            }
        }
        _target = null;
        _draft = null;
        BundlesChanged();
    }

    /// <summary>Geräte verlassen das Bündel und leuchten so weiter wie vorher: Sie nehmen den Effekt des Bündels als eigenen mit.</summary>
    private void Release(DeviceBundle bundle, List<string> devices)
    {
        foreach (var profile in _settings.UsageProfiles)
        {
            if (!profile.DeviceLooks.TryGetValue(bundle.Id, out var look)) continue;
            foreach (var id in devices)
            {
                var copy = new DeviceLook();
                copy.CopyLookFrom(look);
                foreach (var (key, c) in copy.Centers.ToList()) if (c?.Device == bundle.Id) copy.Centers[key] = c with { Device = id };
                profile.DeviceLooks[id] = copy;
            }
        }
    }

    /// <summary>Gemerkte Stellen (Mittelpunkte, Anruf-Wellen, Musik auf einem Gerät) ziehen mit um. „“ = wieder die Mitte.</summary>
    private void MoveOrigins(Func<string, string> move)
    {
        foreach (var look in _settings.UsageProfiles.SelectMany(p => p.DeviceLooks.Values.Cast<LightLook>().Append(p)).Concat(_settings.Profiles).Append(_settings.Idle))
            foreach (var (key, c) in look.Centers.ToList())
            {
                if (c == null || c.Device == "" || move(c.Device) is var to && to == c.Device) continue;
                if (to == "") look.Centers.Remove(key); else look.Centers[key] = c with { Device = to };
            }
        _engine.RingDevice = _settings.RingDevice = move(_settings.RingDevice ?? "");
        _settings.MusicDevice = move(_settings.MusicDevice ?? "");
        _engine.MusicOn = new MusicTarget(_settings.MusicSpread, _settings.MusicDevice);
        _engine.Center = ActiveProfile.CenterOf(_engine.Mode, _customId);
        RefreshOverride();
    }

    private void BundlesChanged()
    {
        ArrangeLayout();
        DeviceLayout.Normalize(_layout);
        PushLayout();
        PushOwnLooks();
        RefreshDevices();
        SaveSoon();
    }

    // Auch gerade nicht verbundene Geräte des Bündels mitnehmen, damit sie später genauso leuchten
    private void SetUnitEnabled(DeviceUnit unit, bool on)
    {
        foreach (var d in unit.Devices) d.Enabled = on;
        foreach (var id in unit.Bundle?.Devices ?? new())
        {
            _settings.DisabledDevices.Remove(id);
            if (!on) _settings.DisabledDevices.Add(id);
        }
    }

    private void SetUnitLevel(DeviceUnit unit, double percent)
    {
        foreach (var d in unit.Devices) SetDeviceLevel(d, percent);
        foreach (var id in (unit.Bundle?.Devices ?? new()).Where(id => unit.Devices.All(d => d.Id != id)))
            if (percent > 99.5) _settings.DeviceBrightness.Remove(id); else _settings.DeviceBrightness[id] = Math.Round(percent / 100, 2);
    }

    // ======================================================================
    // Rechte Karte und Geräteliste
    // ======================================================================

    private Button SmallButton(string text, Action click)
    {
        var b = new Button { Style = (Style)FindResource("KnopfKlein"), Content = text, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 8, 6) };
        b.Click += (_, _) => click();
        return b;
    }

    private void SetBundleLook(DeviceBundle bundle, BundleLook look)
    {
        if (bundle.Look == look) return;
        bundle.Look = look;
        ArrangeLayout();
        DeviceLayout.Normalize(_layout);
        PushLayout();
        RebuildPreview();
        SaveSoon();
    }

    private void AddBundleSection(DeviceUnit unit, DeviceBundle bundle)
    {
        DevicePanel.Children.Add(Section(Loc.T("Aussehen in der Vorschau")));
        bool parts = unit.Devices.All(d => BundleShape.IsPcPart(KindOf(d.Id, d))), possible = parts && _settings.DeviceIcons;
        var looks = new WrapPanel();
        foreach (var (look, text) in new[] { (BundleLook.Case, Loc.T("PC-Gehäuse")), (BundleLook.Frame, Loc.T("Rahmen")) })
        {
            var choice = new RadioButton
            {
                Style = (Style)FindResource("SegButton"), GroupName = "BundleLook", Content = text, Margin = new Thickness(0, 0, 6, 6),
                IsChecked = look == (possible ? bundle.Look : BundleLook.Frame), IsEnabled = possible || look == BundleLook.Frame,
            };
            choice.Checked += (_, _) => { if (possible) SetBundleLook(bundle, look); };
            looks.Children.Add(choice);
        }
        DevicePanel.Children.Add(looks);
        if (!parts) DevicePanel.Children.Add(Note(Loc.T("Das Gehäuse gibt es nur, wenn alle Geräte im Bündel in einen PC gehören. Falsch erkannt? Rechtsklick auf das Gerät in der Vorschau.")));
        else if (!possible) DevicePanel.Children.Add(Note(Loc.T("Das Gehäuse gibt es nur, wenn die Vorschau Symbole zeigt (Einstellungen › Aussehen).")));

        DevicePanel.Children.Add(Section(Loc.T("Geräte im Bündel")));
        foreach (var d in unit.Devices)
        {
            DevicePanel.Children.Add(new TextBlock { Text = d.Name, FontSize = 12, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) });
            AddTintSection(d);
        }
        int away = bundle.Devices.Count - unit.Devices.Count;
        if (away > 0) DevicePanel.Children.Add(Note(away == 1 ? Loc.T("Ein weiteres Gerät ist gerade nicht verbunden.") : Loc.F($"{away} weitere Geräte sind gerade nicht verbunden.")));
        var row = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        row.Children.Add(SmallButton(Loc.T("Bündel ändern …"), () => OpenDraft(bundle)));
        row.Children.Add(SmallButton(Loc.T("Bündel auflösen"), () => DissolveBundle(bundle)));
        DevicePanel.Children.Add(row);
    }

    /// <summary>Beim einzelnen Gerät: der Weg zum Bündel.</summary>
    private void AddJoinSection(DeviceEntry device)
    {
        if (_engine.Devices.Count(d => BundleOf(d.Id) == null) < 2) return;
        DevicePanel.Children.Add(Section(Loc.T("Bündel")));
        DevicePanel.Children.Add(Note(Loc.T("Gehört es mit anderen Geräten zusammen, zum Beispiel im PC? Dann leuchten sie zusammen wie eins.")));
        DevicePanel.Children.Add(SmallButton(Loc.T("Mit anderen bündeln …"), () => OpenDraft(null, device.Id)));
    }

    private Button BundleButton()
    {
        var b = SmallButton(Loc.T("Geräte bündeln …"), () => OpenDraft(null));
        b.Margin = new Thickness(0, 4, 0, 4);
        b.ToolTip = Tip(Loc.T("Mehrere Geräte wie eins steuern, zum Beispiel alles im PC"));
        return b;
    }

    private Border BundleRow(DeviceUnit unit)
    {
        var bundle = unit.Bundle!;
        var list = new StackPanel { Margin = new Thickness(46, 7, 0, 1), Visibility = _foldedBundles.Contains(bundle.Id) ? Visibility.Collapsed : Visibility.Visible };
        foreach (var d in unit.Devices)
            list.Children.Add(new TextBlock { Text = d.Name, FontSize = 12, Foreground = (Brush)FindResource("Text2"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 2), ToolTip = Tip($"{d.Name} · {UnitInfo(new(d.Id, d.Name, null, new() { d }))}") });

        var arrow = new System.Windows.Shapes.Path { Data = Geometry.Parse("M0,0 L4,4 L8,0"), Stroke = (Brush)FindResource("Muted"), StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, RenderTransformOrigin = new Point(0.5, 0.5) };
        var fold = new Button { Content = new Border { Child = arrow, Background = Brushes.Transparent, Padding = new Thickness(6, 9, 4, 9) }, Template = BareButton, Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center };
        void ShowFold()
        {
            bool open = !_foldedBundles.Contains(bundle.Id);
            list.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            arrow.RenderTransform = new RotateTransform(open ? 180 : 0);
            fold.ToolTip = Tip(Loc.T(open ? "Geräte ausblenden" : "Geräte zeigen"));
            System.Windows.Automation.AutomationProperties.SetName(fold, Loc.T(open ? "Geräte ausblenden" : "Geräte zeigen"));
        }
        fold.Click += (_, _) => { if (!_foldedBundles.Remove(bundle.Id)) _foldedBundles.Add(bundle.Id); ShowFold(); };
        ShowFold();

        return UnitRow(unit, fold, list);
    }
}
