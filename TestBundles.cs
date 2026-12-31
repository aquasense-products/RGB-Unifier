#if UPDATETEST
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace RgbZentrale;

/// <summary>Nur Testversion: gebündelte Geräte. Merkt sich die Farben, die an die LEDs gehen würden.</summary>
public partial class MainWindow
{
    private sealed class ColorDevice : DeviceEntry
    {
        public (byte R, byte G, byte B)[] Shown = Array.Empty<(byte, byte, byte)>();
        public override void SetColor(int led, byte r, byte g, byte b) => Shown[led] = (r, g, b);
        public override int FindKey(RGB.NET.Core.LedId id) => IsKeyboard && id == RGB.NET.Core.LedId.Keyboard_A ? 2 : -1;
        public static ColorDevice Make(string id, string name, string type, bool keyboard = false) => new()
        {
            Id = id, Name = name, Manufacturer = "Test", TypeName = type, IsKeyboard = keyboard, Shown = new (byte, byte, byte)[12],
            LedX = Enumerable.Range(0, 12).Select(i => (i + 0.5) / 12).ToArray(), LedY = Enumerable.Range(0, 12).Select(i => i % 3 / 3.0).ToArray(),
        };
    }

    private List<(string, Action)> BundleSteps(string dir)
    {
        var log = new List<string>();
        void Is(string what, bool ok) { log.Add((ok ? "ok      " : "FALSCH  ") + what); File.WriteAllLines(Path.Combine(dir, "buendel.txt"), log); }
        ColorDevice D(string id) => (ColorDevice)_engine.Devices.First(d => d.Id == id);
        Bubble Bub(string id) => _bubbles.First(b => b.Id == id);
        string[] pc = { "fan", "ram", "gpu", "mb" };
        DeviceBundle B() => _settings.Bundles[0];
        var frame = typeof(LightingEngine).GetMethod("RenderFrame", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var faders = (System.Collections.IDictionary)typeof(LightingEngine).GetField("_faders", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(_engine)!;
        // ohne das Überblenden vom Licht davor, das je Gerät verschieden war und nach einer halben Sekunde vorbei ist
        void Paint() { faders.Clear(); foreach (var d in _engine.Devices) { var f = new Fader(); f.Begin(_engine.KeyOf(d.Id, _engine.Context()), 0, d.LedCount, instant: true); faders[d.Id] = f; } frame.Invoke(_engine, null); }
        bool Same(params string[] ids) => ids.All(id => D(id).Shown.SequenceEqual(D(ids[0]).Shown));
        bool Lit(string id) => D(id).Shown.Any(c => c != (0, 0, 0));
        bool Free() { var p = RootPlaces(); return !p.Where((a, i) => p.Where((b, j) => j > i && DeviceLayout.Overlaps(a, b)).Any()).Any(); }
        bool PartsInside() => _bubbles.Where(b => b.Shell != null).All(b => { var p = PlaceOf(b); var s = _layout[b.Shell!.Id]; return p.X >= s.X - .001 && p.Y >= s.Y - .001 && p.Right <= s.Right + .001 && p.Bottom <= s.Bottom + .001; });
        IEnumerable<T> All<T>(DependencyObject o) where T : DependencyObject => LogicalTreeHelper.GetChildren(o).OfType<DependencyObject>().SelectMany(c => (c is T t ? new[] { t } : Array.Empty<T>()).Concat(All<T>(c)));
        ButtonBase Btn(DependencyObject at, string text) => All<ButtonBase>(at).First(b => b.Content is string s && s == text);
        void Click(ButtonBase b) { if (b is RadioButton r) r.IsChecked = true; else b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
        void Press(UIElement on, RoutedEvent ev) => on.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = ev });
        void Tap(Bubble b) { Press(b.Body, MouseLeftButtonDownEvent); Press((b.Shell ?? b).Body, MouseLeftButtonUpEvent); }
        void Use(params ColorDevice[] devices)
        {
            _settings.Layout.Clear(); _settings.Bundles.Clear(); ActiveProfile.DeviceLooks.Clear(); _settings.DeviceKinds.Clear();
            _engine.SetOrder(devices); ApplyDeviceSettings(); PushOwnLooks(); RefreshDevices(); Rebase(); _undo.Clear();
        }
        ColorDevice[] Usual() => new[]
        {
            ColorDevice.Make("kb", "K70 RGB", "Keyboard", true), ColorDevice.Make("ms", "G502 X", "Mouse"),
            ColorDevice.Make("fan", "iCUE LINK QX120 RGB", "Fan"), ColorDevice.Make("ram", "Vengeance RGB DDR5", "DRAM"), ColorDevice.Make("gpu", "Radeon RX 9070 XT", "GraphicsCard"), ColorDevice.Make("mb", "B760 Gaming", "Mainboard"),
        };
        double before = 0;
        string single = "";

        return new()
        {
            ("a0-einzeln", () => { Use(Usual()); _tiles["RainbowWave"].IsChecked = true; Paint(); Is("vorher leuchten sie verschieden", !Same(pc) && Lit("ram")); Is("Knopf in der Liste", All<Button>(DeviceList).Any(b => b.Content as string == Loc.T("Geräte bündeln …"))); }),
            ("a1-auswahl", () =>
            {
                ActiveProfile.DeviceLooks["ram"] = new DeviceLook { Mode = LightMode.Solid, Color1 = "#FF0000" }; PushOwnLooks();
                SetRingOrigin("gpu", 0.25, 0.5); Rebase(); _undo.Clear();
                single = _settings.ToJson();
                Click(Btn(DeviceList, Loc.T("Geräte bündeln …")));
                Is("PC-Teile sind schon angehakt", _draft != null && _draft.Devices.SetEquals(pc) && _draft.Name == Loc.T("Mein PC"));
                Is("noch kein Bündel", _settings.Bundles.Count == 0);
            }),
            ("a2-gehaeuse", () =>
            {
                Click(Btn(DevicePanel, Loc.T("Bündeln")));
                Is("ein Bündel aus vier Geräten, ausgewählt", _settings.Bundles.Count == 1 && B().Devices.SequenceEqual(pc) && _target == B().Id && _draft == null);
                Is("zuerst als Gehäuse", B().Look == BundleLook.Case && _layout[B().Id].H > 2 && Bub(B().Id).Parts.Count == 4);
                Is("Teile haben keinen eigenen Platz mehr", pc.All(id => !_layout.ContainsKey(id)) && Free() && PartsInside() && DeviceLayout.Threads(RootPlaces()).Count == 2);
                Is("alter Effekt des RAM zählt nicht mehr", _engine.OwnLooks == null && !ActiveProfile.DeviceLooks.ContainsKey("ram"));
                Is("Anruf-Wellen starten jetzt am Bündel", _settings.RingDevice == B().Id && _engine.RingDevice == B().Id);
                Paint(); Is("alle vier leuchten genau gleich", Same(pc) && Lit("ram"));
                Is("die Tastatur leuchtet anders", !Same("kb", "ram"));
            }),
            ("a3-alle-effekte", () =>
            {
                var add = typeof(LightingEngine).GetMethod("AddKey", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
                var wrong = new List<LightMode>(); int bright = 0;
                foreach (var e in Effects.All)
                {
                    if (e.Mode == LightMode.Custom) continue;
                    _engine.Mode = e.Mode;
                    for (int n = 0; n < 5; n++) { add.Invoke(_engine, new object[] { new KeyPress(0.2, 0.5, _engine.RealTime, null, -1) }); typeof(LightingEngine).GetProperty("Phase")!.SetValue(_engine, _engine.Phase + 0.7); Paint(); if (!Same(pc)) { wrong.Add(e.Mode); break; } if (Lit("ram")) bright++; }
                }
                _engine.Mode = LightMode.RainbowWave;
                Is($"jeder Effekt überall gleich ({bright} helle Bilder) {string.Join(", ", wrong)}", wrong.Count == 0 && bright > 60);
                _engine.SetRinging(true); Paint(); Is("Anruf-Wellen überall gleich", Same(pc)); _engine.SetRinging(false);
            }),
            ("a4-vorschau", () =>
            {
                var ctx = _engine.Context();
                (double, double, double) At(string id, double x) { var p = Bub(id).Points.OrderBy(q => Math.Abs(q.LX - x)).First(); return Effects.Final(p with { LX = x, LY = 0.5, GX = p.GX + (x - p.LX) * _layout[B().Id].W / DeviceLayout.Bounds(_bubbles.Where(b => b.Device != null).Select(LitPlace)).W }, ctx); }
                var one = At("ram", 0.3); Is("Vorschau: dieselbe Stelle, dieselbe Farbe", pc.All(id => At(id, 0.3) is var c && Math.Abs(c.Item1 - one.Item1) + Math.Abs(c.Item2 - one.Item2) + Math.Abs(c.Item3 - one.Item3) < 1));
            }),
            ("a5-rahmen", () =>
            {
                Paint(); var was = D("kb").LedY.ToArray();
                Click(Btn(DevicePanel, Loc.T("Rahmen")));
                Is("umgeschaltet auf Rahmen", B().Look == BundleLook.Frame && _layout[B().Id].H < 1.7 && Free() && PartsInside() && DeviceLayout.Threads(RootPlaces()).Count == 2);
                Is("Bündel bleibt ausgewählt", _target == B().Id); Paint(); Is("leuchtet weiter gleich", Same(pc));
            }),
            ("a6-zurueck", () => { Click(Btn(DevicePanel, Loc.T("PC-Gehäuse"))); Is("wieder Gehäuse", B().Look == BundleLook.Case && _layout[B().Id].H > 2 && Free() && PartsInside()); }),
            ("b1-eigener-effekt", () =>
            {
                _tiles["Ripple"].IsChecked = true;
                Is("ein eigener Effekt für alle vier", ActiveProfile.DeviceLooks.Keys.SequenceEqual(new[] { B().Id }) && _engine.OwnLooks!.Count == 4 && pc.All(id => _engine.KeyOf(id, _engine.Context()).Mode == LightMode.Ripple));
                Is("die anderen nicht", _engine.KeyOf("kb", _engine.Context()).Mode == LightMode.RainbowWave && _engine.Mode == LightMode.RainbowWave);
                StoreCenter(OwnLook(B().Id)!, "Ripple", new EffectCenter(B().Id, 0.1, 0.5)); PushOwnLooks();
                Paint(); Is("gleich, auch mit eigenem Mittelpunkt", Same(pc) && _engine.Context().Own!["gpu"].CX is > 0.09 and < 0.11);
            }),
            ("b2-helligkeit", () =>
            {
                SetUnitLevel(TargetUnit!, 40); Is("Helligkeit für alle vier", pc.All(id => D(id).Level == 0.4 && _settings.DeviceBrightness[id] == 0.4) && D("kb").Level == 1);
                Paint(); Is("weiter gleich", Same(pc)); SetUnitLevel(TargetUnit!, 100);
            }),
            ("b3-aus", () =>
            {
                var toggle = All<CheckBox>(_deviceRows[B().Id]).First(); toggle.IsChecked = false;
                Is("ein Schalter, alle aus", pc.All(id => !D(id).Enabled) && _bubbles.All(b => b.Shell == null && b.Id != B().Id));
                SaveSettings(); Is("gemerkt", pc.All(_settings.DisabledDevices.Contains));
            }),
            ("b4-an", () => { All<CheckBox>(_deviceRows[B().Id]).First().IsChecked = true; Is("wieder an, gleicher Platz", pc.All(id => D(id).Enabled) && Free() && Bub(B().Id).Parts.Count == 4); }),
            ("b5-klicks", () =>
            {
                SelectTarget(null); PreviewCanvas.CaptureMouse(); PreviewCanvas.ReleaseMouseCapture();
                Tap(Bub("ram")); Is("Klick auf den RAM wählt das Bündel", _target == B().Id);
                Tap(Bub("fan")); Is("nochmal: Auswahl weg", _target == null);
                Tap(Bub(B().Id)); Is("Klick aufs Gehäuse", _target == B().Id);
            }),
            ("b6-ziehen", () =>
            {
                var b = Bub(B().Id); before = _layout["kb"].X;
                _dragging = b; _dragMoved = true; _dragFrom = _layout[b.Id];
                var moved = _dragFrom with { X = _layout["kb"].X - 9 };
                _dragPlace = moved; _dragDock = null; _dragSnap = DeviceLayout.Snap(moved, RootPlaces(b.Id)); EndDrag(apply: true);
                Is("ganzes Bündel nach links gezogen", _layout[b.Id].X < _layout["kb"].X && Free() && PartsInside() && DeviceLayout.Threads(RootPlaces()).Count == 2);
                Paint(); Is("weiter gleich", Same(pc));
            }),
            ("c1-neustart", () =>
            {
                SaveSettings(); var was = new Dictionary<string, DevicePlace>(_layout);
                Is("Plätze der Teile nicht mehr gespeichert", pc.All(id => !_settings.Layout.ContainsKey(id)) && _settings.Layout[B().Id].Length == 4);
                ApplyDeviceSettings(); RefreshDevices();
                Is("nach Neustart gleich", was.Count == _layout.Count && was.All(x => Math.Abs(x.Value.X - _layout[x.Key].X) + Math.Abs(x.Value.Y - _layout[x.Key].Y) + Math.Abs(x.Value.W - _layout[x.Key].W) < 0.001));
                var s = Settings.FromBackup(_settings.ToJson()); Is("Sicherung", s != null && s.ToJson() == _settings.ToJson() && s.Bundles.Count == 1);
                var bad = Settings.FromBackup("{\"UsageProfiles\":[{\"Name\":\"Alt\"}],\"Bundles\":[null,{\"Id\":\"bundle:a\",\"Devices\":[\"x\",null,\"y\"]},{\"Id\":\"bundle:b\",\"Devices\":[\"x\",\"z\"]},{\"Id\":\"kb\",\"Devices\":[\"q\",\"r\"]},{\"Id\":\"bundle:c\",\"Devices\":null}]}");
                Is("kaputte Bündel aus einer Sicherung fallen weg", bad is { Bundles.Count: 1 } && bad.Bundles[0].Devices.SequenceEqual(new[] { "x", "y" }) && bad.Bundles[0].Name != "");
                Is("alte Sicherung ohne Bündel", Settings.FromBackup("{\"UsageProfiles\":[{\"Name\":\"Alt\"}],\"Bundles\":null}") is { Bundles.Count: 0 });
                Is("Bündel stehen nicht im geteilten Code", ShareCode.Read(ShareCode.Create(ActiveProfile, _settings.CustomEffects))!.Profile!.DeviceLooks.Count == 0);
                Is("Fehlerbericht nennt sie", DiagnosticReport.Build(_engine, _settings).Contains("4 Geräte (Case)"));
            }),
            ("c2-gpu-fehlt", () =>
            {
                var all = _engine.Devices.ToList();
                _engine.SetOrder(all.Where(d => d.Id != "gpu")); ApplyDeviceSettings(); RefreshDevices();
                Is("Grafikkarte weg: drei Teile, Bündel bleibt", Bub(B().Id).Parts.Count == 3 && B().Devices.Count == 4 && Free());
                SetUnitLevel(Units().First(u => u.Bundle != null), 60);
                _engine.SetOrder(all); ApplyDeviceSettings(); RefreshDevices();
                Is("wieder da: gehört dazu, gleiche Helligkeit", Bub(B().Id).Parts.Count == 4 && D("gpu").Level == 0.6);
                SetUnitLevel(Units().First(u => u.Bundle != null), 100);
            }),
            ("c3-aendern", () =>
            {
                SelectTarget(B().Id); Click(Btn(DevicePanel, Loc.T("Bündel ändern …")));
                Is("Auswahl zum Ändern offen", _draft?.Id == B().Id && _draft.Devices.SetEquals(pc));
                _draft!.Name = "Kiste"; _draft.Devices.Remove("fan"); _draft.Devices.Add("ms"); SaveDraft(_draft);
                Is("Maus dabei, Lüfter raus", B().Devices.ToHashSet().SetEquals(new[] { "ram", "gpu", "mb", "ms" }) && B().Name == "Kiste" && _layout.ContainsKey("fan") && Free());
                Is("Lüfter behält den Effekt als eigenen", OwnLook("fan") is { Mode: LightMode.Ripple } f && f.CenterOf(LightMode.Ripple, "").Device == "fan");
                Is("mit einer Maus nur als Rahmen", _layout[B().Id].H < 1.7 && !All<RadioButton>(DevicePanel).First(r => r.Content as string == Loc.T("PC-Gehäuse")).IsEnabled);
                Paint(); Is("weiter gleich", Same("ram", "gpu", "mb", "ms"));
            }),
            ("c4-aufloesen", () =>
            {
                string id = B().Id; Click(Btn(DevicePanel, Loc.T("Bündel auflösen")));
                Is("aufgelöst, alle wieder einzeln", _settings.Bundles.Count == 0 && _target == null && !_layout.ContainsKey(id) && _bubbles.Count == 6 && Free() && DeviceLayout.Threads(RootPlaces()).Count == 5);
                Is("jedes behält den Effekt als eigenen", !ActiveProfile.DeviceLooks.ContainsKey(id) && new[] { "ram", "gpu", "mb", "ms", "fan" }.All(d => OwnLook(d)?.Mode == LightMode.Ripple));
                SaveSettings(); Is("kein Rest in den Einstellungen", _settings.Layout.Keys.All(k => !DeviceBundle.Is(k)) && !DeviceBundle.Is(_settings.RingDevice));
            }),
            ("c5-rueckgaengig", () =>
            {
                Undo(); Is("Rückgängig: Bündel wieder da", _settings.Bundles.Count == 1 && B().Name == "Kiste" && _bubbles.Count(b => b.Shell != null) == 4 && Free());
                Paint(); Is("und leuchtet gleich", Same("ram", "gpu", "mb", "ms"));
                Redo(); Is("Wiederholen: wieder einzeln", _settings.Bundles.Count == 0 && _bubbles.Count == 6);
            }),
            ("d1-tippen", () =>
            {
                Use(Usual()); OpenDraft(null, "kb"); Is("von der Tastatur aus: nur sie angehakt", _draft!.Devices.SetEquals(new[] { "kb" }));
                _draft.Devices.Add("ms"); SaveDraft(_draft); _tiles["Keys"].IsChecked = true;
                Is("Tasten-Erkennung läuft", _keyHook != null);
                _engine.KeyDown(0x1E, false); Paint();
                Is("Taste leuchtet auch auf der Maus an derselben Stelle", Same("kb", "ms") && Lit("ms") && D("ms").Shown[2] != D("ms").Shown[11]);
                _target = null; _tiles["RainbowWave"].IsChecked = true;
            }),
            ("d2-viele", () =>
            {
                Use(Usual().Concat(new[] { ColorDevice.Make("fan2", "QX120 2", "Fan"), ColorDevice.Make("fan3", "QX120 3", "Fan"), ColorDevice.Make("ram2", "Vengeance 2", "DRAM"), ColorDevice.Make("aio", "H150i Capellix", "Cooler"), ColorDevice.Make("ls", "LS100", "LedStripe"), ColorDevice.Make("hub", "Lighting Node", "LedController") }).ToArray());
                OpenDraft(null); _draft!.Devices.Add("hub"); SaveDraft(_draft);
                Is("zehn Teile im Gehäuse", B().Look == BundleLook.Case && Bub(B().Id).Parts.Count == 10 && PartsInside() && Free());
            }),
            ("d3-viele-rahmen", () => { SetBundleLook(B(), BundleLook.Frame); Is("im Rahmen in drei Reihen", _layout[B().Id].H is > 3.2 and < 3.6 && PartsInside() && Free()); }),
            ("d4-klassisch", () => { SetBundleLook(B(), BundleLook.Case); _settings.DeviceIcons = false; ArrangeLayout(); RebuildPreview(); UpdateTargetPanel(); Is("klassische Vorschau: Rahmen, Wahl bleibt gemerkt", _layout[B().Id].H > 3.2 && B().Look == BundleLook.Case && PartsInside() && Free()); }),
            ("d5-ohne-mainboard", () =>
            {
                _settings.DeviceIcons = true; Use(Usual().Where(d => d.Id is "kb" or "ms" or "ram" or "gpu").ToArray()); OpenDraft(null); SaveDraft(_draft!);
                Is("Gehäuse aus nur zwei Teilen", Bub(B().Id).Parts.Count == 2 && PartsInside() && Free());
            }),
            ("d6-schmal", () => { Use(Usual()); OpenDraft(null); SaveDraft(_draft!); Width = MinWidth; Height = MinHeight; }),
            ("d7-schmal-rahmen", () => { SetBundleLook(B(), BundleLook.Frame); Is("im kleinsten Fenster passt alles", _bubbles.All(b => { var r = ToScreen(PlaceOf(b)); return r.X >= -1 && r.Right <= PreviewCanvas.ActualWidth + 1 && r.Bottom <= PreviewArea.Height - 34; })); }),
            ("d8-musik", () => { Width = 1300; Height = 860; SelectTarget(null); _tiles["Music"].IsChecked = true; MusicOne.IsChecked = true; Is("Musik: Bündel steht als eins zur Wahl", MusicDevices.Children.Count == 3); SetMusicTarget(MusicSpread.One, B().Id); }),
            ("d9-ende", () => { Is("Hinweis nennt das Bündel", MusicSpreadHint.Text.Contains(B().Name)); MusicAcross.IsChecked = true; _tiles["RainbowWave"].IsChecked = true; }),
        };
    }
}
#endif
