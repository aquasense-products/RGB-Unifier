#if UPDATETEST
using System.IO;
using System.Windows;
using System.Windows.Controls;
using RGB.NET.Core;

namespace RgbZentrale;

/// <summary>Nur Testversion: die Ideen vom 30.12.2026 für 1.12.</summary>
public partial class MainWindow
{
    /// <summary>Merkt sich, welche Farben das Gerät bekommen würde.</summary>
    private sealed class SeenDevice : DeviceEntry
    {
        public readonly (byte R, byte G, byte B)[] Seen = new (byte, byte, byte)[2];
        public override void SetColor(int led, byte r, byte g, byte b) => Seen[led] = (r, g, b);
    }

    private List<(string, Action)> IdeaSteps(string dir)
    {
        var log = new List<string>();
        void Is(string what, bool ok) { log.Add((ok ? "ok      " : "FALSCH  ") + what); File.WriteAllLines(Path.Combine(dir, "ideen.txt"), log); }
        const System.Reflection.BindingFlags hidden = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        void Frame() => typeof(LightingEngine).GetMethod("RenderFrame", hidden)!.Invoke(_engine, null);
        var seen = new SeenDevice { Id = "seen", Name = "Probe", Manufacturer = "Test", LedX = new[] { 0.2, 0.8 }, LedY = new[] { 0.1, 0.9 }, LedIds = new[] { LedId.Keyboard_CapsLock, LedId.Keyboard_A }, IsKeyboard = true };
        List<DeviceEntry> before = new();
        // Farbe ohne Überblenden: zwei Bilder mit etwas Abstand
        (byte R, byte G, byte B) Shown(int led = 1) { Frame(); System.Threading.Thread.Sleep(700); Frame(); return seen.Seen[led]; }
        static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
        {
            foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            {
                if (child is T hit) yield return hit;
                foreach (var deeper in Find<T>(child)) yield return deeper;
            }
        }

        return new()
        {
            ("i01-abgleich", () =>
            {
                before = _engine.Devices.ToList();
                _tiles["Solid"].IsChecked = true;
                _engine.Color1 = (200, 100, 50); _engine.Brightness = 1; _engine.NightDim = false;
                _engine.SetOrder(before.Append(seen));
                Is("ohne Abgleich unverändert", Shown() == (200, 100, 50));
                _settings.DeviceTint["seen"] = new[] { 0.5, 1, 0.8 };
                ApplyDeviceSettings();
                Is("Abgleich dämpft Rot und Blau", Shown() == (100, 100, 40));
                _engine.StartTestPattern();
                Is("Testbild ohne Abgleich", Shown() == (255, 0, 0));
                typeof(LightingEngine).GetField("_testStart", hidden)!.SetValue(_engine, -99.0);
                _engine.ShowWhite(5);
                Is("alles weiß, mit Abgleich", Shown() == (127, 255, 204));
                _engine.ShowWhite(0);
                Is("danach wieder der Effekt", Shown() == (100, 100, 40));
                foreach (var bad in new double[]?[] { null, Array.Empty<double>(), new[] { 9.0, -4, double.NaN } })
                {
                    _settings.DeviceTint["seen"] = bad!;
                    ApplyDeviceSettings();
                    Is("kaputter Wert stürzt nicht ab", seen.Tint.Length == 3 && seen.Tint.All(v => v is >= 0.2 and <= 1));
                }
                _settings.DeviceTint.Remove("seen");
                ApplyDeviceSettings();
                Is("entfernt: wieder voll", seen.Tint.SequenceEqual(new double[] { 1, 1, 1 }));
            }),
            ("i02-abgleich-ansicht", () =>
            {
                _engine.SetOrder(before); ApplyDeviceSettings(); RefreshDevices();
                SelectTarget("kb");
                var open = Find<Button>(DevicePanel).FirstOrDefault(b => b.Content as string == Loc.T("Farbabgleich …"));
                Is("Knopf „Farbabgleich“ beim Gerät", open != null);
                open?.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                var sliders = Find<Slider>(DevicePanel).ToList();
                Is("Regler für Rot, Grün, Blau", sliders.Count == 4);
                if (sliders.Count == 4) sliders[1].Value = 70;
                Is("Regler wirkt sofort und wird gemerkt", Math.Abs(_engine.Devices.First(d => d.Id == "kb").Tint[0] - 0.7) < 0.001 && _settings.DeviceTint.ContainsKey("kb"));
                Is("andere Geräte unverändert", _engine.Devices.First(d => d.Id == "ms").Tint[0] == 1);
            }),
            ("i03-abgleich-zurueck", () =>
            {
                SaveSettings();
                Is("gespeichert", Settings.Load().DeviceTint.TryGetValue("kb", out var t) && Math.Abs(t[0] - 0.7) < 0.001);
                Undo_Click(this, new RoutedEventArgs());
                Is("Rückgängig nimmt ihn zurück", _engine.Devices.First(d => d.Id == "kb").Tint[0] == 1 && !_settings.DeviceTint.ContainsKey("kb"));
                SelectTarget(null);
            }),
            ("i04-feststelltaste", () =>
            {
                _engine.SetOrder(before.Append(seen)); ApplyDeviceSettings();
                bool caps = true;
                _engine.CapsState = () => caps;
                _settings.CapsColor = "#00FF00";
                _engine.Color1 = (200, 100, 50);
                Is("Vorgabe aus", !_settings.CapsLight && !_engine.CapsLight && Shown(0) == (200, 100, 50));
                var check = FindName("CapsCheck") as CheckBox;
                Is("Haken unter Anzeigen", check != null);
                if (check != null) check.IsChecked = true;
                Is("Großschreibung an: Taste in ihrer Farbe", Shown(0) == (0, 255, 0) && Shown(1) == (200, 100, 50));
                caps = false;
                Is("Großschreibung aus: Effekt", Shown(0) == (200, 100, 50));
                Is("gespeichert", Settings.Load().CapsLight);
                if (check != null) check.IsChecked = false;
                _engine.SetOrder(before); ApplyDeviceSettings();
            }),
            ("i05-akku", () =>
            {
                var alarm = new BatteryAlarm();
                bool At(int percent, bool charging = false, string name = "Maus") => alarm.Due(new BatteryInfo(true, name, percent, charging));
                Is("genug Akku: keine Warnung", !At(60) && !At(16));
                Is("15 %: Warnung", At(15));
                Is("nur einmal", !At(14) && !At(5) && !At(17) && !At(15));
                Is("anderes Gerät warnt selbst", At(10, name: "Headset"));
                Is("nach dem Laden wieder", !At(12, charging: true) && At(12));
                Is("nach vollerem Akku wieder (Corsair meldet kein Laden)", !At(80) && At(15));
                Is("0 % = unbekannt, keine Warnung", !At(80) && !At(0));
                var list = new List<BatteryInfo> { new(true, "G502 X", 12) };
                var got = new List<BatteryInfo>();
                using var tray = new BatteryTray(null, () => { }, () => Task.FromResult(list.ToList()));
                tray.Updated += l => got.AddRange(l);
                tray.Show(false, false);
                Is("ohne Symbole und Warnung wird nichts gelesen", got.Count == 0);
                tray.Show(false, false, watch: true);
                Is("Warnung liest auch ohne Symbole", got.Count == 1);
                Is("Vorgabe aus", !_settings.BatteryWarn);
                BatteryLow(list);
                Is("aus: kein Aufblitzen", !Flashing());
                _settings.BatteryWarn = true; _engine.Dark = true;
                BatteryLow(list);
                Is("PC gesperrt: noch nicht warnen", !Flashing());
                _engine.Dark = false;
                BatteryLow(list);
                Is("rotes Aufblitzen", Flashing() && _engine.Context().FlashColor == (255, 0, 0));
                _settings.BatteryWarn = false;
                bool Flashing() { var c = _engine.Context(); return c.RealTime - c.FlashStart < c.FlashLength; }
            }),
            ("i06-anzeigen", () => { ShowSettings(true); TabDisplay.IsChecked = true; }),
            ("i06b-anzeigen-unten", () => SettingsScroll.ScrollToEnd()),
        };
    }
}
#endif
