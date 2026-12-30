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
                CloseTint(); UpdateTargetPanel();
                Is("Werte stehen da, in der richtigen Sprache", Find<TextBlock>(DevicePanel).Any(t => t.Text == (Loc.English ? "Balanced: red 70%, green 100%, blue 100%" : "Abgeglichen: Rot 70 %, Grün 100 %, Blau 100 %")));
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
                Is("Info-Tafel am Farbknopf in der richtigen Sprache", (CapsColorButton.ToolTip as ToolTip)?.Content as string == Loc.T("Farbe ändern"));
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
                var twins = new List<BatteryInfo> { new(true, "Zwilling", 5), new(true, "Zwilling", 90) };
                Is("zwei gleiche Mäuse: trotzdem nur einmal", alarm.Pick(twins).Count == 1 && alarm.Pick(twins).Count == 0);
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
            ("i07-bildschirme", () =>
            {
                var main = new MonitorArea("A", 0, 0, 3440, 1440, true);
                var side = new MonitorArea("B", -1920, 200, 1920, 1080, false);
                var both = new[] { side, main };
                Is("gewählter Bildschirm", Monitors.Pick(both, "B") == side);
                Is("nichts gewählt oder abgesteckt: Hauptbildschirm", Monitors.Pick(both, "") == main && Monitors.Pick(both, "weg") == main);
                Is("gar kein Bildschirm", Monitors.Pick(Array.Empty<MonitorArea>(), "B") == null);
                var real = Monitors.All();
                Is($"echte Bildschirme: {string.Join(", ", real.Select(m => $"{m.X}/{m.Y} {m.W}×{m.H}"))}", real.Count == System.Windows.Forms.Screen.AllScreens.Length && real.Count(m => m.Primary) == 1 && real.All(m => m.W > 100 && m.H > 100));
                using var sampler = new ScreenSampler();
                foreach (var m in real)
                {
                    sampler.Screen = m.Name;
                    System.Threading.Thread.Sleep(700);
                    var c = sampler.Sample(-1, 0);
                    Is($"fotografiert Bildschirm {m.X}/{m.Y} (Durchschnitt {c.R:0} {c.G:0} {c.B:0})", sampler.Area == m && c.R + c.G + c.B > 1);
                }
                var panel = new StackPanel();
                FillScreenChoice(panel, new() { main });
                Is("ein Bildschirm: keine Auswahl", !Find<RadioButton>(panel).Any());
                FillScreenChoice(panel, both.ToList());
                var choices = Find<RadioButton>(panel).ToList();
                Is("zwei Bildschirme: Auswahl, Hauptbildschirm vorne", choices.Count == 2 && choices[0].IsChecked == true && choices[0].Content as string == Loc.T("Hauptbildschirm"));
                if (choices.Count == 2) choices[1].IsChecked = true;
                Is("Wahl wirkt und wird gemerkt", _engine.MirrorScreen == "B" && _settings.MirrorScreen == "B");
                _settings.MirrorScreen = _engine.MirrorScreen = "";
                _tiles["Screen"].IsChecked = true;
            }),
            ("i08-cover", () =>
            {
                static byte[] Picture(System.Drawing.Color left, System.Drawing.Color right)
                {
                    using var bmp = new System.Drawing.Bitmap(300, 300);
                    using (var g = System.Drawing.Graphics.FromImage(bmp)) { g.Clear(left); using var b = new System.Drawing.SolidBrush(right); g.FillRectangle(b, 150, 0, 150, 300); }
                    using var file = new MemoryStream();
                    bmp.Save(file, System.Drawing.Imaging.ImageFormat.Png);
                    return file.ToArray();
                }
                double now = 0;
                int loaded = 0;
                string title = "eins";
                byte[]? cover = Picture(System.Drawing.Color.Red, System.Drawing.Color.Blue);
                bool playing = true;
                var own = ((byte)1, (byte)2, (byte)3);
                using var colors = new CoverColors(() => Task.FromResult(playing ? new NowTrack(title, () => { loaded++; return Task.FromResult(cover); }) : null), () => now);
                bool Shows((byte, byte, byte) a, (byte, byte, byte) b) { var (x, y) = colors.Apply(own, own); return x == a && y == b || x == b && y == a; }
                void Check(int times = 1) { for (int i = 0; i < times; i++) colors.Check().Wait(); now += 10; }
                Is("vor dem ersten Titel: eigene Farben", Shows(own, own));
                Check();
                Is("Farben vom Cover", Shows((255, 0, 0), (0, 0, 255)));
                Check(10);
                Is("Cover wird nicht ständig neu geladen", loaded <= 3);
                // Titel wechselt, das Bild kommt erst danach
                title = "zwei";
                colors.Check().Wait();
                cover = Picture(System.Drawing.Color.Lime, System.Drawing.Color.Lime);
                Check();
                Is("neuer Titel, Bild kommt verspätet", Shows((0, 255, 0), (0, 255, 0)));
                title = "drei"; cover = Picture(System.Drawing.Color.Red, System.Drawing.Color.Red);
                colors.Check().Wait();
                now += 0.5;
                var (half, _) = colors.Apply(own, own);
                Is($"weicher Übergang ({half})", half.R is > 20 and < 235 && half.G is > 20 and < 235);
                now += 10;
                title = "vier"; cover = null;
                Check(4);
                Is("Titel ohne Cover: eigene Farben", Shows(own, own));
                title = "fünf"; cover = new byte[] { 1, 2, 3 };
                Check(4);
                Is("kaputtes Bild: eigene Farben", Shows(own, own));
                title = "sechs"; cover = Picture(System.Drawing.Color.Red, System.Drawing.Color.Red);
                Check();
                playing = false;
                Check();
                Is("Musik aus: eigene Farben", Shows(own, own));

                playing = true; title = "acht"; int fails = 0;
                using (var broken = new CoverColors(() => Task.FromResult<NowTrack?>(new NowTrack(title, () => title == "acht" ? Task.FromResult(cover) : throw new IOException("Player weg"))), () => now))
                {
                    broken.Check().Wait(); now += 10; title = "neun";
                    for (; fails < 4; fails++) broken.Check().Wait();
                    now += 10;
                    Is("Cover lässt sich nie laden: nicht die Farben vom vorigen Titel", broken.Apply(own, own).C1 == own);
                }
                Is("Farborgel hat eigene Farben: kein Cover", !Effects.UsesCover(LightMode.Spectrum) && Effects.UsesCover(LightMode.Music) && Effects.UsesCover(LightMode.BassPulse) && !Effects.UsesCover(LightMode.Custom));
                title = "sieben";
                Check();
                _engine.Cover = colors;
                _tiles["Music"].IsChecked = true;
                Is("Musik-Effekt nimmt die Cover-Farben", _engine.Context().C1 == (255, 0, 0));
                _tiles["Solid"].IsChecked = true;
                Is("andere Effekte nicht", _engine.Context().C1 != (255, 0, 0));
                _engine.Cover = null;
                _tiles["Music"].IsChecked = true;
                Is("Vorgabe aus", !_settings.CoverColors);
                var check = FindName("CoverCheck") as CheckBox;
                Is("Haken beim Musik-Effekt", check?.IsVisible == true);
                if (check != null) check.IsChecked = true;
                Is("Haken wirkt und wird gemerkt", _engine.CoverColors && _settings.CoverColors);
            }),
            ("i09-startbefehle", () =>
            {
                static string Read(params string[] args) => string.Join(" ", StartCommands.Parse(args).Select(c => $"{c.Kind}={c.Value}"));
                Is("Profil", Read("--profil", "Zocken") == "profil=Zocken" && Read("--profil=Mein Spiel") == "profil=Mein Spiel");
                Is("Licht", Read("--licht", "aus") == "licht=aus" && Read("--licht", "AN") == "licht=an" && Read("--licht", "um") == "licht=um");
                Is("Helligkeit", Read("--helligkeit", "40") == "helligkeit=40" && Read("--helligkeit", "900") == "" && Read("--helligkeit", "x") == "");
                Is("englisch", Read("--profile", "A", "--light", "off", "--brightness", "5") == "profil=A licht=aus helligkeit=5" && Read("--light", "toggle", "--light", "on") == "licht=um licht=an");
                Is("Unbekanntes und Halbes bleibt liegen", Read("--autostart") == "" && Read("--profil") == "" && Read("--licht", "blau") == "" && Read("--profil", "--licht", "aus") == "licht=aus");
                Is("Zeile zum Kopieren", StartCommands.For(@"C:\A B\RGB Unifier.exe", "Zocken") == "\"C:\\A B\\RGB Unifier.exe\" --profil \"Zocken\"");

                string pipe = "RGBU-Test-" + Guid.NewGuid().ToString("N");
                var got = new List<string>();
                Is("keine Kopie läuft: Senden meldet das", !StartCommands.Send(new[] { "--licht", "aus" }, pipe, 200));
                using (StartCommands.Serve(pipe, l => { lock (got) got.AddRange(l.Select(c => c.Kind + "=" + c.Value)); }))
                {
                    Is("Senden klappt", StartCommands.Send(new[] { "--profil", "Zöcken ü „1“" }, pipe, 2000));
                    using (var junk = new System.IO.Pipes.NamedPipeClientStream(".", pipe, System.IO.Pipes.PipeDirection.Out))
                    {
                        junk.Connect(2000);
                        try { junk.Write(new byte[100_000]); } catch (IOException) { }
                    }
                    Is("nach Müll geht es weiter", StartCommands.Send(new[] { "--licht", "um" }, pipe, 2000));
                    System.Threading.Thread.Sleep(300);
                    lock (got) Is("beides kommt an: " + string.Join(", ", got), got.SequenceEqual(new[] { "profil=Zöcken ü „1“", "licht=um" }));
                }

                _settings.UsageProfiles.Add(new UsageProfile { Name = "Zocken" }); BuildProfileTabs();
                void Run(params string[] args) => RunCommands(StartCommands.Parse(args));
                Run("--profil", "zocken ");
                Is("Profil gewechselt", ActiveProfile.Name == "Zocken" && _settings.ActiveUsageProfile == 1);
                Run("--profil", "gibt es nicht");
                Is("unbekanntes Profil ändert nichts", _settings.ActiveUsageProfile == 1);
                Run("--licht", "aus"); Run("--licht", "aus");
                Is("Licht aus bleibt aus", _engine.Off);
                Run("--licht", "an");
                Is("Licht an", !_engine.Off);
                Run("--licht", "um");
                Is("umschalten", _engine.Off);
                Run("--licht", "an", "--helligkeit", "40", "--profil", _settings.UsageProfiles[0].Name);
                Is("mehrere auf einmal", !_engine.Off && _settings.ActiveUsageProfile == 0);
                Run("--helligkeit", "40");
                Is("Helligkeit", Math.Abs(_engine.Brightness - 0.4) < 0.001);
                // Kaltstart: der Zeitplan darf das gerade gewählte Profil nicht gleich wieder ablösen
                var plan = _settings.Schedule.ToList();
                _settings.Schedule.Clear(); _settings.Schedule.Add(new ScheduleRule { Minutes = 0, ProfileId = _settings.UsageProfiles[0].Id });
                _settings.ScheduleOn = true; _scheduleDone = null;
                Run("--profil", "Zocken"); ScheduleTick(DateTime.Now);
                Is("Zeitplan überschreibt den Startbefehl nicht", ActiveProfile.Name == "Zocken");
                _settings.ScheduleOn = false; _settings.Schedule.Clear(); _settings.Schedule.AddRange(plan);
                _reallyExit = true;
                Run("--licht", "aus");
                Is("beim Beenden wird nichts mehr geändert", !_engine.Off);
                _reallyExit = false;
                Run("--licht", "an", "--profil", _settings.UsageProfiles[0].Name);
            }),
            ("i06-anzeigen", () => { ShowSettings(true); TabDisplay.IsChecked = true; }),
            ("i06b-anzeigen-unten", () => SettingsScroll.ScrollToEnd()),
        };
    }
}
#endif
