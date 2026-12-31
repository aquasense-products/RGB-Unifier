#if UPDATETEST
using System.IO;
using System.Windows;
using System.Windows.Controls;
using RGB.NET.Core;

namespace RgbZentrale;

/// <summary>Nur Testversion: Zusatz beim Tippen über dem Haupteffekt.</summary>
public partial class MainWindow
{
    private List<(string, Action)> KeyLayerSteps(string dir)
    {
        var log = new List<string>();
        void Is(string what, bool ok) { log.Add((ok ? "ok      " : "FALSCH  ") + what); File.WriteAllLines(Path.Combine(dir, "taste.txt"), log); }
        const int A = 0x1E;   // Scancode der Taste A
        List<RadioButton> Choices(Panel p) => p.Children.OfType<Panel>().SelectMany(x => x.Children.OfType<RadioButton>()).ToList();
        void Pick(KeyLayer layer) { var c = Choices(KeyLayerPanel); if (c.Count > (int)layer) c[(int)layer].IsChecked = true; }
        string Hint() => KeyLayerPanel.Children.OfType<TextBlock>().LastOrDefault()?.Text ?? "";

        // Farbe an einer Stelle, blauer Grund und weißer Zusatz: R zeigt nur den Zusatz
        var kb = new FakeDevice { Id = "kb", Name = "K70 RGB", Manufacturer = "Corsair", IsKeyboard = true, LedX = new[] { 0.2, 0.21 }, LedY = new[] { 0.5, 0.5 }, LedIds = new[] { LedId.Keyboard_A, LedId.Keyboard_S } };
        var press = new KeyPress(0.2, 0.5, 100, kb, 0);
        // Taste, die erst kurz vor der Aufnahme (1,1 s später) gedrückt wird
        void PressForPicture(double ago)
        {
            var d = _engine.Devices.First(x => x.Id == "kb");
            var (places, bounds) = ((Dictionary<DeviceEntry, DevicePlace>, DevicePlace))typeof(LightingEngine).GetMethod("ActivePlaces", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(_engine, new object[] { _engine.Devices.Where(x => x.Enabled).ToList() })!;
            var g = DeviceLayout.Global(places[d], bounds, 0.4, 0.5);
            typeof(LightingEngine).GetMethod("AddKey", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(_engine, new object[] { new KeyPress(g.X, g.Y, _engine.RealTime + 1.1 - ago, d, 0) });
        }
        double At(KeyLayer layer, double x, double age, LightMode mode = LightMode.Solid, KeyPress? key = null, LedId id = LedId.Invalid, string device = "", int seed = 1,
                  Dictionary<string, EffectContext>? own = null, double speed = 1) =>
            Effects.Final(new LedPoint(x, 0.5, x, 0.5, seed, false, 3, 99, id, 0.33, Device: device),
                new EffectContext { Mode = mode, C1 = (0, 0, 200), C2 = (0, 0, 200), RealTime = 100 + age, Keys = new[] { key ?? press }, KeyLayer = layer, KeyColor = (255, 255, 255), KeySpeed = speed, Own = own }).R;
        int Lit(double from, double to, double age) => Enumerable.Range(0, 200).Count(i => At(KeyLayer.Sparks, from + (to - from) * i / 200, age, seed: i * 7 + 3) > 60);

        return new()
        {
            ("k01-rechnen", () =>
            {
                Is("aus: Effekt bleibt, wie er ist", At(KeyLayer.Off, 0.2, 0.05) == 0);
                Is("Aufleuchten: Taste hell", At(KeyLayer.Glow, 0.2, 0.05) > 200);
                Is("Aufleuchten: verblasst wieder", At(KeyLayer.Glow, 0.2, 1.5) < 5);
                Is("Aufleuchten: weiter weg passiert nichts", At(KeyLayer.Glow, 0.5, 0.3) < 1);
                Is("Aufleuchten: genau diese Taste, nicht die Nachbartaste", At(KeyLayer.Glow, 0.2, 0.05, id: LedId.Keyboard_A, device: "kb") > 200 && At(KeyLayer.Glow, 0.202, 0.05, id: LedId.Keyboard_S, device: "kb") < 1);
                Is("Aufleuchten: Tastatur ohne Einzeltasten leuchtet breiter", At(KeyLayer.Glow, 0.24, 0.05, key: press with { Device = null, Led = -1 }) > 100);
                Is("Welle: läuft nach außen", At(KeyLayer.Wave, 0.38, 0.4) > 100 && At(KeyLayer.Wave, 0.38, 0.05) < 5 && At(KeyLayer.Wave, 0.2, 0.9) < 60);
                Is("Funken: nah viele, aber nicht alle", Lit(0.16, 0.24, 0.12) is > 20 and < 180);
                Is("Funken: weit weg keine", Lit(0.5, 0.9, 0.12) == 0);
                Is("alles nach 2 s vorbei", new[] { KeyLayer.Glow, KeyLayer.Wave, KeyLayer.Sparks }.All(l => Enumerable.Range(0, 50).All(i => At(l, i / 50.0, 2, seed: i) < 1)));
                Is("Tempo 2×: Aufleuchten ist nach 0,4 s so weit wie sonst nach 0,8 s", Math.Abs(At(KeyLayer.Glow, 0.2, 0.4, speed: 2) - At(KeyLayer.Glow, 0.2, 0.8)) < 0.5);
                Is("Tempo 0,3×: Welle ist nach 4 s noch unterwegs, nach 6 s vorbei", Enumerable.Range(0, 100).Any(i => At(KeyLayer.Wave, i / 100.0, 4, speed: 0.3) > 20) && Enumerable.Range(0, 100).All(i => At(KeyLayer.Wave, i / 100.0, 6, speed: 0.3) < 1));
                Is("Tempo 3×: nach 0,6 s alles vorbei", new[] { KeyLayer.Glow, KeyLayer.Wave, KeyLayer.Sparks }.All(l => Enumerable.Range(0, 50).All(i => At(l, i / 50.0, 0.6, seed: i, speed: 3) < 6)));
                Is("Mausklick löst nichts aus", At(KeyLayer.Glow, 0.2, 0.05, key: press with { Click = (0.2, 0.5) }) == 0);
                Is("Wärmebild und Tastenbeleuchtung bleiben unverändert", new[] { LightMode.Heatmap, LightMode.Keys }.All(m =>
                    Enumerable.Range(0, 20).All(i => At(KeyLayer.Wave, i / 20.0, 0.3, m) == At(KeyLayer.Off, i / 20.0, 0.3, m))));
                Dictionary<string, EffectContext> Own(LightMode m) => new() { ["ms"] = new EffectContext { Mode = m, C1 = (0, 0, 200), C2 = (0, 0, 200), RealTime = 100.05 } };
                Is("Gerät mit eigenem Effekt macht mit", At(KeyLayer.Glow, 0.2, 0.05, device: "ms", own: Own(LightMode.Solid)) > 200);
                Is("Gerät mit eigenem Wärmebild nicht", At(KeyLayer.Glow, 0.2, 0.05, device: "ms", own: Own(LightMode.Heatmap)) < 60);
            }),
            ("k02-aus", () =>
            {
                _tiles["Solid"].IsChecked = true;
                Is("Vorgabe ist aus", _engine.KeyLayer == KeyLayer.Off && _settings.KeyLayer == KeyLayer.Off);
                Is("vier Möglichkeiten, Aus gewählt", Choices(KeyLayerPanel) is { Count: 4 } c && c[0].IsChecked == true);
                Is("aus: Tasten werden nicht mitgelesen", _keyHook == null);
            }),
            ("k03-welle", () =>
            {
                Pick(KeyLayer.Wave);
                Is("gewählt und in der Engine", _engine.KeyLayer == KeyLayer.Wave);
                Is("an: Tasten werden erkannt", _keyHook != null);
                Is("Hinweis: nichts wird gespeichert", Hint().Contains(Loc.T("Tasten werden nur für das Licht genutzt, nichts wird gespeichert.")));
                SaveSettings();
                Is("gespeichert", _settings.KeyLayer == KeyLayer.Wave && ActiveProfile.KeyLayer == KeyLayer.Wave && Settings.Load().UsageProfiles[_settings.ActiveUsageProfile].KeyLayer == KeyLayer.Wave);
                _engine.KeyDown(A, false);
                var ctx = _engine.Context();
                Is("Zutaten für die Geräte stimmen", ctx.KeyLayer == KeyLayer.Wave && ctx.KeyColor == (255, 255, 255) && ctx.Keys.Count > 0);
            }),
            ("k04-waermebild", () =>
            {
                _tiles["Heatmap"].IsChecked = true;
                Is("Wärmebild: Auswahl gesperrt mit Erklärung", Choices(KeyLayerPanel) is { Count: 4 } c && c.All(b => !b.IsEnabled) && Hint().Contains(Effects.Info(LightMode.Heatmap).Name));
                Is("Wahl bleibt gemerkt", _engine.KeyLayer == KeyLayer.Wave);
            }),
            ("k05-zurueck", () =>
            {
                _tiles["Aurora"].IsChecked = true;
                Is("anderer Effekt: wieder da", Choices(KeyLayerPanel) is { Count: 4 } c && c[2] is { IsEnabled: true, IsChecked: true });
                Pick(KeyLayer.Sparks);
                _engine.KeyColor = (255, 90, 0);
                var slider = KeyLayerPanel.Children.OfType<DockPanel>().Single().Children.OfType<Slider>().Single();
                Is("Tempo-Regler ist da und steht auf 1", slider.Value == 1 && ((FrameworkElement)slider.Parent).Visibility == Visibility.Visible);
                slider.Value = 0.5;
                Is("Regler stellt das Tempo", _engine.KeySpeed == 0.5 && _engine.Context().KeySpeed == 0.5);
                SaveSettings();
                Is("Tempo gespeichert", ActiveProfile.KeySpeed == 0.5 && Settings.Load().KeySpeed == 0.5);
                Is("Farbe gespeichert", ActiveProfile.KeyColor == "#FF5A00");
            }),
            ("k06-funken", () => { _tiles["Aurora"].IsChecked = true; UpdateKeyLayer(); PressForPicture(0.15); }),
            ("k06b-welle", () => { _engine.KeyLayer = KeyLayer.Wave; PressForPicture(0.7); }),
            ("k06c-aufleuchten", () => { _engine.KeyLayer = KeyLayer.Glow; PressForPicture(0.05); }),
            ("k06d-fertig", () => { _engine.KeyLayer = KeyLayer.Sparks; UpdateKeyLayer(); }),
            ("k07-profil", () =>
            {
                _settings.UsageProfiles.Add(new UsageProfile { Name = "Zwei", Mode = LightMode.Solid });
                BuildProfileTabs();
                SelectProfileTab(_settings.UsageProfiles.Count - 1);
                Is("anderes Profil: aus", _engine.KeyLayer == KeyLayer.Off && Choices(KeyLayerPanel).FirstOrDefault()?.IsChecked == true && _keyHook == null);
                SelectProfileTab(0);
                Is("zurück: Funken in Orange", _engine.KeyLayer == KeyLayer.Sparks && _engine.KeyColor == (255, 90, 0) && _keyHook != null);
                Is("Tempo gehört zum Profil", _engine.KeySpeed == 0.5);
                var copy = new DeviceLook(); copy.CopyLookFrom(ActiveProfile);
                Is("Kopie nimmt es mit", copy.KeyLayer == KeyLayer.Sparks && copy.KeyColor == "#FF5A00" && copy.KeySpeed == 0.5);
            }),
            ("k08-rueckgaengig", () =>
            {
                SaveSettings();
                int before = _undo.Count;
                Pick(KeyLayer.Glow); SaveSettings();
                Is("ein Schritt zum Zurückgehen", _undo.Count == before + 1);
                Undo_Click(this, new RoutedEventArgs());
                Is("Rückgängig holt Funken zurück", _engine.KeyLayer == KeyLayer.Sparks && Choices(KeyLayerPanel) is { Count: 4 } c && c[3].IsChecked == true);
            }),
            ("k09-programm", () =>
            {
                var app = new AppProfile { Process = "spiel" };
                app.FillFrom(_settings);
                _engine.Override = EffectOverride.From("spiel", app, _settings.CustomEffects);
                UpdateKeyHook();
                Is("Programm-Profil ist eigenständig: aus", _engine.Context().KeyLayer == KeyLayer.Off && _keyHook == null);
                app.KeyLayer = KeyLayer.Glow; app.KeyColor = "#00FF00";
                _engine.Override = EffectOverride.From("spiel", app, _settings.CustomEffects);
                UpdateKeyHook();
                Is("Programm-Profil mit eigenem Zusatz", _engine.Context() is { KeyLayer: KeyLayer.Glow, KeyColor: (0, 255, 0) } && _keyHook != null);
                var details = new StackPanel();
                FillLookDetails(details, app, () => { });
                Is("im Programm-Profil einstellbar", details.Children.OfType<Panel>().Any(p => Choices(p).Count == 4));
                details = new StackPanel();
                FillLookDetails(details, _settings.Idle, () => { });
                Is("im Ruhemodus nicht (da tippt niemand)", !details.Children.OfType<Panel>().Any(p => Choices(p).Count == 4));
                _engine.Override = null;
                UpdateKeyHook();
            }),
            ("k09b-licht-aus", () =>
            {
                Is("Tasten werden erkannt", _keyHook != null);
                TogglePower();
                Is("Licht aus: Tasten werden nicht mitgelesen", _keyHook == null);
                TogglePower();
                Is("Licht an: wieder da", _keyHook != null);
                _engine.IdleDark = true; UpdateKeyHook();
                Is("Ruhemodus dunkel: Tasten werden nicht mitgelesen", _keyHook == null);
                _engine.IdleDark = false; UpdateKeyHook();
            }),
            ("k09c-besondere-tasten", () =>
            {
                Is("Lauter-Taste ist nicht B", !KeyMap.Find(0x30, true).Any() && KeyMap.Find(0x30, false).Any());
                Is("Num und Umschalt rechts gehen weiter", KeyMap.Find(0x45, true).Contains(LedId.Keyboard_NumLock) && KeyMap.Find(0x36, true).Contains(LedId.Keyboard_RightShift));
                var before = _engine.Devices.ToList();
                _engine.SetOrder(new DeviceEntry[] { kb });
                int Count() => _engine.Context().Keys.Count(k => _engine.RealTime - k.Time < 0.2);
                System.Threading.Thread.Sleep(250);
                _engine.KeyDown(0x21D, false); _engine.KeyDown(0x30, true);
                Is("AltGr (Zusatz-Strg) und Lauter lösen nichts aus", Count() == 0);
                _engine.KeyDown(A, false);
                Is("Taste A schon", Count() == 1);
                double heat = _engine.Context().TotalHeat;
                _engine.KeyDown(A, false, demo: true);
                Is("Vorführung zählt nicht im Wärmebild", Math.Abs(_engine.Context().TotalHeat - heat) < 0.002);
                _engine.KeyDown(A, false);
                Is("echter Druck schon", _engine.Context().TotalHeat - heat > 0.01);
                _engine.SetOrder(before);
                _engine.KeyColor = (1, 2, 3);
                Pick(KeyLayer.Glow);
                Is("andere Art ändert die Farbe nicht", _engine.KeyColor == (1, 2, 3));
                _engine.KeyColor = (255, 90, 0); Pick(KeyLayer.Sparks); SaveSettings();
            }),
            ("k10-teilen", () =>
            {
                var back = ShareCode.Read(ShareCode.Create(ActiveProfile, _settings.CustomEffects))!.Profile!;
                Is("Teilen-Code nimmt es mit", back.KeyLayer == KeyLayer.Sparks && back.KeyColor == "#FF5A00" && back.KeySpeed == 0.5);
                var odd = new UsageProfile { KeyLayer = (KeyLayer)77, KeyColor = "rot", KeySpeed = 900 };
                var clean = ShareCode.Read(ShareCode.Create(odd, _settings.CustomEffects))!.Profile!;
                Is("Unsinn im Code wird ersetzt", clean.KeyLayer == KeyLayer.Off && clean.KeyColor == "#FFFFFF" && clean.KeySpeed == 3);
                var old = Settings.FromBackup("{\"UsageProfiles\":[{\"Name\":\"Alt\",\"KeyColor\":null}]}")!;
                Is("alte Sicherung: aus", old.UsageProfiles[0].KeyLayer == KeyLayer.Off && old.UsageProfiles[0].KeySpeed == 1 && EffectOverride.From("x", old.UsageProfiles[0], old.CustomEffects).KeyLayer == KeyLayer.Off);
                var texts = new[] { "Beim Tippen", "Aufleuchten", "Welle", "Funken" };
                Is("Texte übersetzt", !Loc.English || texts.All(t => Loc.T(t) != t));
            }),
        };
    }
}
#endif
