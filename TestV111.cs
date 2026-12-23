#if UPDATETEST
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace RgbZentrale;

/// <summary>Nur Testversion: eigener Effekt pro Gerät, Tastatur auf dem Mauspad, weiche Übergänge.</summary>
public partial class MainWindow
{
    private static int TileDraws;
    private static readonly List<(LightMode Mode, double Ms)> TileMs = new();

    /// <summary>Misst je Ansicht ein paar Sekunden: Bilder/s, Bilder/s je sichtbarer Kachel, Zeit je Bild, Rechenzeit.</summary>
    private List<(string, Action)> FpsSteps(string dir)
    {
        var steps = new List<(string, Action)>();
        var watch = new System.Diagnostics.Stopwatch();
        var cpu = TimeSpan.Zero;
        void Measure(string name, Action setup)
        {
            steps.Add((name + "-start", setup));
            steps.Add((name + "-ruhe", () => { }));
            steps.Add((name + "-1", () => { FrameMs.Clear(); TileMs.Clear(); TileDraws = 0; cpu = System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime; watch.Restart(); }));
            for (int i = 2; i < 6; i++) steps.Add((name + "-" + i, () => { }));
            steps.Add((name + "-ende", () =>
            {
                double s = watch.Elapsed.TotalSeconds;
                double used = (System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalSeconds;
                int visible = _live.Count(l => l.Tile.IsVisible && l.Tile.TranslatePoint(new Point(0, 0), EffectScroll).Y is var y && y <= EffectScroll.ActualHeight && y + l.Tile.ActualHeight >= 0);
                var ms = FrameMs.OrderBy(x => x).ToList();
                File.AppendAllText(Path.Combine(dir, "fps.txt"), $"{name}: {ms.Count / s:0} Bilder/s, {visible} Kacheln mit je {(visible == 0 ? 0 : TileDraws / s / visible):0} Bildern/s, je Bild {ms[ms.Count / 2]:0.00} ms (95 %: {ms[(int)(ms.Count * .95)]:0.00}), Rechenzeit {used / s * 100:0} % eines Kerns\n");
                foreach (var g in TileMs.GroupBy(x => x.Mode).OrderByDescending(g => g.Average(x => x.Ms)).Take(4))
                    File.AppendAllText(Path.Combine(dir, "fps.txt"), $"    {g.Key}: im Schnitt {g.Average(x => x.Ms):0.000} ms, höchstens {g.Max(x => x.Ms):0.00}, über 2 ms: {g.Count(x => x.Ms > 2)} von {g.Count()}\n");
            }));
        }
        Measure("oben", () => { _tiles["Aurora"].IsChecked = true; });
        Measure("unten", () => EffectScroll.ScrollToEnd());
        Measure("einstellungen", () => ShowSettings(true));
        return steps;
    }

    private List<(string, Action)> V111Steps(string dir)
    {
        var log = new List<string>();
        void Is(string what, bool ok) { log.Add((ok ? "ok      " : "FALSCH  ") + what); File.WriteAllLines(Path.Combine(dir, "v111.txt"), log); }
        LightMode ModeOf(string id) => _engine.KeyOf(id, _engine.Context()).Mode;
        Bubble Bub(string id) => _bubbles.First(b => b.Id == id);
        bool Free() { var p = RootPlaces(); return !p.Where((a, i) => p.Where((b, j) => j > i && DeviceLayout.Overlaps(a, b)).Any()).Any(); }
        int Threads() => DeviceLayout.Threads(RootPlaces()).Count;
        bool Inside(string kb, string pad) { var k = _layout[kb]; var p = _layout[pad]; return k.X > p.X && k.Right < p.Right && k.Y > p.Y && k.Bottom < p.Bottom && Math.Abs(k.CX - p.CX) < 0.01; }
        // Ziehen wie mit der Maus: loslassen, wenn die Mitte bei (cx, cy) ist
        void DragTo(string id, double cx, double cy)
        {
            var b = Bub(id); var start = _layout[id];
            _dragging = b; _dragMoved = true; _dragFrom = start;
            _dragRider = _docked.FirstOrDefault(x => x.Value == id).Key is { } r ? Bub(r) : null;
            var moved = start with { X = cx - start.W / 2, Y = cy - start.H / 2 };
            _dragPlace = moved; _dragDock = DockTarget(b, moved);
            string leaving = _docked.TryGetValue(id, out var pad) && DeviceLayout.IsPlainPad(pad) ? pad : "";
            _dragSnap = _dragDock is { } d ? DockPlace(d) : DeviceLayout.Snap(moved, RootPlaces(id, leaving));
            EndDrag(apply: true);
        }

        return new()
        {
            ("a1-gewaehlt", () =>
            {
                _tiles["Aurora"].IsChecked = true;
                Checkpoint(); _undo.Clear();
                SelectTarget("ms");
                Is("ohne eigenen Effekt leuchtet keine Kachel", _tiles.Values.All(t => t.IsChecked != true) && _engine.OwnLooks == null);
            }),
            ("a2-eigener", () =>
            {
                _tiles["Ripple"].IsChecked = true;
                Is("nur die Maus hat den Effekt", ModeOf("ms") == LightMode.Ripple && ModeOf("kb") == LightMode.Aurora && _engine.Mode == LightMode.Aurora);
                Checkpoint();
                Undo(); Is("Rückgängig", ModeOf("ms") == LightMode.Aurora && ActiveProfile.DeviceLooks.Count == 0 && _target == "ms");
                Redo(); Is("Wiederholen", ModeOf("ms") == LightMode.Ripple && _tiles["Ripple"].IsChecked == true);
                OwnLook("ms")!.Color1 = "#FF0000"; OwnLook("ms")!.Color2 = "#000000"; PushOwnLooks();
                var c = _engine.Context();
                var (r, g, b) = Effects.Final(new LedPoint(0.5, 0.5, 0.5, 0.5, 1, false, 5, 99, Device: "ms", OwnAspect: 0.5), c);
                Is("eigene Farbe", g < 1 && b < 1);
            }),
            ("a3-headset-solid", () => { SelectTarget("hs"); _tiles["Solid"].IsChecked = true; OwnLook("hs")!.Color1 = "#FFB400"; OwnLooksChanged(); }),
            ("a4-tasten", () =>
            {
                SelectTarget("kb"); _tiles["Keys"].IsChecked = true;
                Is("Tasten-Erkennung läuft für ein Gerät", _keyHook != null);
                _engine.Devices.First(d => d.Id == "kb").Enabled = false; DeviceToggled();
                Is("aus: keine Tasten-Erkennung", _keyHook == null);
                _engine.Devices.First(d => d.Id == "kb").Enabled = true; DeviceToggled();
                RemoveOwnLook("kb");
                Is("wieder wie alle", ModeOf("kb") == LightMode.Aurora && _keyHook == null);
            }),
            ("a5-profile", () =>
            {
                SelectTarget(null);
                SaveSettings();
                string code = ShareCode.Create(ActiveProfile, _settings.CustomEffects);
                Is("Code ohne Geräte", ShareCode.Read(code)!.Profile!.DeviceLooks.Count == 0 && ActiveProfile.DeviceLooks.Count == 2);
                _settings.UsageProfiles.Add(new UsageProfile { Name = "Leer", Mode = LightMode.Fire }); BuildProfileTabs();
                SelectProfileTab(1); Is("anderes Profil: keine eigenen", _engine.OwnLooks == null && ModeOf("ms") == LightMode.Fire);
                SelectProfileTab(0); Is("zurück: wieder da", ModeOf("ms") == LightMode.Ripple && ModeOf("hs") == LightMode.Solid);
                var s = Settings.FromBackup(_settings.ToJson());
                Is("Sicherung", s != null && s.ToJson() == _settings.ToJson() && s.UsageProfiles[0].DeviceLooks.Count == 2);
                Is("alte Sicherung", Settings.FromBackup("{\"UsageProfiles\":[{\"Name\":\"Alt\",\"DeviceLooks\":null}],\"PadLinks\":null}") is { } o && o.PadLinks.Count == 0 && o.UsageProfiles[0].DeviceLooks.Count == 0);
                _engine.Override = EffectOverride.From("spiel", new AppProfile { Process = "spiel" }, _settings.CustomEffects);
                Is("Programm-Profil gilt für alle", ModeOf("ms") == LightMode.Solid && _engine.Context().Own == null);
                _engine.Override = null;
            }),
            ("a6-eigenbau", () =>
            {
                SelectTarget("mp");
                NewCustom(); string id = _editing!.Id;
                Is("Neubau läuft nur auf dem Pad", ModeOf("mp") == LightMode.Custom && _engine.Mode == LightMode.Aurora);
                CloseEditor(keep: false);
                Is("Abbrechen: wieder wie alle", OwnLook("mp") == null && _settings.CustomEffects.All(c => c.Id != id));
                NewCustom(); CloseEditor();
                var fx = _settings.CustomEffects[^1];
                RemoveCustom(fx, "RainbowWave");
                Is("gelöscht: Gerät läuft wie alle", OwnLook("mp") == null && _engine.Mode == LightMode.Aurora);
                OnHotkey(4); Is("Kürzel meint alle", _target == null && _engine.Mode != LightMode.Aurora);
                _tiles["Aurora"].IsChecked = true;
            }),
            ("a7-maus", () =>
            {
                ShowSettings(false); SelectTarget(null);
                // echte Mausereignisse statt direkter Aufrufe
                void Press(UIElement on, RoutedEvent ev) => on.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, System.Windows.Input.MouseButton.Left) { RoutedEvent = ev });
                void Click(UIElement on) { Press(on, MouseLeftButtonDownEvent); Press(on, MouseLeftButtonUpEvent); }
                // Beim ersten Festhalten springt WPF von (0,0) auf den echten Zeiger: vorher einmal festhalten und messen
                var before = System.Windows.Input.Mouse.GetPosition(PreviewCanvas);
                PreviewCanvas.CaptureMouse(); var held = System.Windows.Input.Mouse.GetPosition(PreviewCanvas);
                PreviewCanvas.ReleaseMouseCapture(); var after = System.Windows.Input.Mouse.GetPosition(PreviewCanvas);
                log.Add($"        Zeiger vorher {before:0}, festgehalten {held:0}, danach {after:0}");
                Click(Bub("hs").Body); Is("Klick wählt aus", _target == "hs" && _dragging == null);
                Click(Bub("ms").Body); Is("Klick auf anderes Gerät", _target == "ms");
                Click(Bub("ms").Body); Is("nochmal: Auswahl weg", _target == null);
                Click(Bub("ms").Body); Click(PreviewCanvas); Is("Klick ins Leere: Auswahl weg", _target == null);
                Click(Bub("ms").Body);
                RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(this), 0, System.Windows.Input.Key.Escape) { RoutedEvent = PreviewKeyDownEvent });
                Is("Esc: Auswahl weg", _target == null);
            }),
            ("b0-vorher", () => { ShowSettings(false); Is("Fäden vorher", Threads() == 4); }),
            ("b1-echtes-pad", () =>
            {
                DragTo("kb", _layout["mp"].CX, _layout["mp"].CY);
                Is("Tastatur liegt auf dem Pad", _docked.GetValueOrDefault("kb") == "mp" && Inside("kb", "mp"));
                Is("nichts überlappt, alles verbunden", Free() && Threads() == 3);
                SaveSettings();
                var saved = _settings.Layout["mp"]; Is("Größe gespeichert", saved.Length == 4);
            }),
            ("b2-neustart", () =>
            {
                var was = new Dictionary<string, DevicePlace>(_layout);
                ApplyDeviceSettings(); RefreshDevices();
                double off = was.Count != _layout.Count ? 99 : was.Max(x => Math.Abs(x.Value.X - _layout[x.Key].X) + Math.Abs(x.Value.Y - _layout[x.Key].Y) + Math.Abs(x.Value.W - _layout[x.Key].W));
                log.Add($"        Abweichung {off:0.0000000}");
                Is("nach Neustart gleich", off < 0.001);
                SelectTarget("kb");
            }),
            ("b3-pad-ziehen", () =>
            {
                DragTo("mp", _layout["st"].CX + 4, _layout["st"].CY);
                Is("Pad gezogen, Tastatur kommt mit", Inside("kb", "mp") && Free() && _layout["mp"].X > _layout["st"].X);
            }),
            ("b4-herunter", () =>
            {
                DragTo("kb", _layout["ms"].CX - 4, _layout["ms"].CY);
                Is("heruntergezogen", _docked.Count == 0 && _layout["mp"].H == 1 && _layout["mp"].W == 2 && Free() && Threads() == 4);
            }),
            ("b5-ohne-licht", () =>
            {
                PutOnPad("kb", DeviceLayout.PlainPad("kb"));
                Is("Pad ohne Licht", _docked.Count == 1 && Inside("kb", "pad:kb") && Free() && Threads() == 4 && _bubbles.Count == 6);
                SaveSettings();
                var was = new Dictionary<string, DevicePlace>(_layout);
                ApplyDeviceSettings(); RefreshDevices();
                double off = was.Count != _layout.Count ? 99 : was.Max(x => Math.Abs(x.Value.X - _layout[x.Key].X) + Math.Abs(x.Value.Y - _layout[x.Key].Y) + Math.Abs(x.Value.W - _layout[x.Key].W));
                log.Add($"        Abweichung {off:0.0000000}");
                Is("nach Neustart gleich", off < 0.001);
            }),
            ("b6-aus-an", () =>
            {
                var d = _engine.Devices.First(x => x.Id == "kb");
                d.Enabled = false; DeviceToggled();
                Is("Tastatur aus: Pad weg", _bubbles.Count == 4 && Free());
                d.Enabled = true; DeviceToggled(); RefreshDevices();
                Is("wieder an: liegt wieder drauf", Inside("kb", "pad:kb") && Free());
            }),
            ("b7-klassisch", () => { _settings.DeviceIcons = false; PutOnPad("kb", "mp"); Is("umgezogen aufs echte Pad", _docked["kb"] == "mp" && !_layout.ContainsKey("pad:kb") && Free()); }),
            ("b8-weg", () =>
            {
                _settings.DeviceIcons = true;
                TakeOff("kb", null); PadsChanged(); SaveSettings();
                Is("wieder einzeln", _docked.Count == 0 && _settings.PadLinks.Count == 0 && Free() && _settings.Layout.Keys.All(k => !DeviceLayout.IsPlainPad(k)));
                // Übergang: direkt nach dem Wechsel noch altes Bild, danach neues
                var f = new Fader(); var a = new LookKey(1, "", false, LightMode.Solid, ""); var b = a with { Mode = LightMode.Fire };
                f.Begin(a, 0, 1); f.Mix(0, 0, 0, 0); f.Begin(a, 1, 1); f.Mix(0, 100, 0, 0);
                f.Begin(b, 2, 1); bool start = f.Mix(0, 0, 100, 0).R > 99; f.Begin(b, 2.225, 1); var mid = f.Mix(0, 0, 100, 0); f.Begin(b, 3, 1); var end = f.Mix(0, 0, 100, 0);
                Is("weicher Übergang", start && Math.Abs(mid.R - 50) < 1 && Math.Abs(mid.G - 50) < 1 && end == (0, 100, 0));
            }),
        };
    }
}
#endif
