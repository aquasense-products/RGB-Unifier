#if UPDATETEST
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using RGB.NET.Core;
using Point = System.Windows.Point;
using Rect = System.Windows.Rect;
using WpfColor = System.Windows.Media.Color;

namespace RgbZentrale;

/// <summary>Nur Testversion: erfundene Geräte und Bilder der Oberfläche, ohne echte Hardware anzufassen.</summary>
public sealed class FakeDevice : DeviceEntry
{
    public override void SetColor(int led, byte r, byte g, byte b) { }
    public HashSet<LedId> Keys = new();
    public override int FindKey(LedId id) => Keys.Contains(id) ? 0 : -1;

    public static FakeDevice Make(string id, string name, string maker, string type, bool keyboard = false, bool full = false) => new()
    {
        Id = id, Name = name, Manufacturer = maker, TypeName = type, IsKeyboard = keyboard, IsHeadset = type == "Headset",
        LedX = Enumerable.Range(0, 12).Select(i => i / 12.0).ToArray(), LedY = Enumerable.Range(0, 12).Select(i => i % 3 / 3.0).ToArray(),
        Keys = !keyboard ? new() : full ? new() { LedId.Keyboard_A, LedId.Keyboard_F1, LedId.Keyboard_Num5, LedId.Keyboard_PauseBreak } : new() { LedId.Keyboard_A },
    };
}

/// <summary>Erfundene GK61, die alles bestätigt.</summary>
public sealed class FakeGk61 : IGk61Link
{
    public int Mode = 1, Shown;
    private readonly Queue<byte[]> _replies = new();
    public void Dispose() { }
    public byte[]? Read(int timeoutMs) => _replies.TryDequeue(out var r) ? r : null;
    public void Write(byte[] p)
    {
        if (p[0] == 0x0B) Mode = p[1];
        if (p[0] == 0x1A && p[1] == 2) Shown++;
        var r = new byte[64];
        r[0] = p[0]; r[1] = p[1]; r[2] = 1;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(8), 656801968);
        int crc = (int)typeof(Gk61Keyboard).GetMethod("Crc", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.Invoke(null, new object[] { r })!;
        r[6] = (byte)crc; r[7] = (byte)(crc >> 8);
        _replies.Enqueue(r);
    }
}

/// <summary>Erfundene GK61 der anderen Bauart: bestätigt Kennzeichen und Licht, merkt sich alle Licht-Pakete.</summary>
public sealed class FakeGk61Oem
{
    public List<byte[]> Sent = new();
    public bool Unplugged, Silent;
    public byte[] Signature = { 0x0F, 0x0B };
    public IGk61Link? Open() => Unplugged ? null : new Link(this);
    private sealed class Link : IGk61Link
    {
        private readonly FakeGk61Oem _kb;
        private readonly Queue<byte[]> _replies = new();
        public Link(FakeGk61Oem kb) => _kb = kb;
        public void Dispose() { }
        public byte[]? Read(int timeoutMs) { if (_replies.TryDequeue(out var r)) return r; Thread.Sleep(Math.Min(timeoutMs, 50)); return null; }
        public void Write(byte[] p)
        {
            _kb.Sent.Add(p);
            _replies.Enqueue(new byte[63]);   // fremde Meldung dazwischen
            if (p[0] == 0xA0) { _kb.Sent.RemoveAt(_kb.Sent.Count - 1); if (p[1] != 2 || p[2] != 0 || p[3] != 1) throw new Exception("verbotener Befehl"); }
            if (p[0] == 0xAE && _kb.Silent) return;
            var r = (byte[])p.Clone();
            if (p[0] == 0xA0) _kb.Signature.CopyTo(r, 4);
            _replies.Enqueue(r);
        }
    }
}

/// <summary>Erfundene ISY IGM 5000: liefert einen Einstellungs-Block und nimmt geänderte an.</summary>
public sealed class FakeIsyMouse
{
    public byte[] Memory = Default();
    public List<byte[]> Written = new(), Commands = new();
    public bool Unplugged, Asleep, Flaky, Ignore;
    public int Profile = 1;
    private int _reads;
    public static byte[] Default()
    {
        var m = new byte[520];
        for (int i = 8; i < 520; i++) m[i] = (byte)(i * 7 + 3);   // überall auffällige Werte, damit jede Änderung auffällt
        m[0] = 4; m[1] = 0x11; m[8 + 1] = 0x0B; m[8 + 2] = 0x03; m[8 + 3] = 0x26; m[8 + 0x3D] = 1;
        return m;
    }
    public IIsyLink? Open() => Unplugged ? null : new Link(this);
    private sealed class Link : IIsyLink
    {
        private readonly FakeIsyMouse _m;
        public Link(FakeIsyMouse m) => _m = m;
        public int Profile => _m.Profile;
        public void Command(byte[] r) => _m.Commands.Add((byte[])r.Clone());
        public byte[] ReadSettings() { if (_m.Asleep) { var e = new byte[520]; e[0] = 4; return e; } var c = (byte[])_m.Memory.Clone(); if (_m.Flaky) c[8 + 0x30] = (byte)_m._reads++; return c; }
        public void WriteSettings(byte[] r) { _m.Written.Add((byte[])r.Clone()); if (!_m.Ignore) Array.Copy(r, 8, _m.Memory, 8, 512); }
        public void Dispose() { }
    }
}

public partial class MainWindow
{
    public static bool UiPreview;
    private static readonly List<double> FrameMs = new();

    /// <summary>Hauptfenster außerhalb des Bildschirms öffnen und jede Ansicht als PNG speichern.</summary>
    public static void RenderUiPreview(string dir)
    {
        UiPreview = true;
        Directory.CreateDirectory(dir);
        var w = new MainWindow { ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = 0 };
        w.Show();
        w._engine.SetOrder(new DeviceEntry[]
        {
            FakeDevice.Make("kb", "K70 RGB", "Corsair", "Keyboard", true, true),
            FakeDevice.Make("ms", "G502 X", "Logitech", "Mouse"),
            FakeDevice.Make("mp", "POWERPLAY", "Logitech", "Mousepad"),
            FakeDevice.Make("hs", "Virtuoso", "Corsair", "Headset"),
            FakeDevice.Make("st", "ST100", "Corsair", "HeadsetStand"),
        });
        w.ApplyDeviceSettings();
        w.RefreshDevices();
        FakeDevice[] Rest() => new[]
        {
            FakeDevice.Make("kb2", "K65 Mini", "Corsair", "Keyboard", true), FakeDevice.Make("fan", "LL120", "Corsair", "Fan"),
            FakeDevice.Make("aio", "H100i Capellix", "Corsair", "Cooler"), FakeDevice.Make("ram", "Vengeance", "Corsair", "DRAM"),
            FakeDevice.Make("gpu", "RTX 4070", "MSI", "GraphicsCard"), FakeDevice.Make("mb", "B650", "ASUS", "Mainboard"),
            FakeDevice.Make("ls", "LS100", "Corsair", "LedStripe"), FakeDevice.Make("sp", "G560", "Logitech", "Speaker"),
            FakeDevice.Make("mo", "Monitor", "LG", "Monitor"), FakeDevice.Make("gc", "Controller", "Sony", "GameController"),
            FakeDevice.Make("ot", "Irgendwas", "XY", "Unknown"),
        };
        void Page(System.Windows.Controls.RadioButton tab) { w.ShowSettings(true); tab.IsChecked = true; }
        void Theme(string name) { w._settings.Theme = name; w.ApplyTheme(); w.BuildThemes(); }
        // feste Musik (Bass laut, Höhen leise), damit die Bilder vergleichbar sind
        void FakeMusic()
        {
            const System.Reflection.BindingFlags hidden = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var audio = new AudioMeter(MusicSource.NoCalls);
            audio.Dispose();
            var levels = (double[])typeof(AudioMeter).GetField("_levels", hidden)!.GetValue(audio)!;
            for (int b = 0; b < levels.Length; b++) levels[b] = 1 - 0.8 * b / levels.Length;
            typeof(AudioMeter).GetField("_lastData", hidden)!.SetValue(audio, long.MaxValue / 2);
            typeof(LightingEngine).GetField("_audio", hidden)!.SetValue(w._engine, audio);
        }
        bool snap = true;
        var steps = new List<(string Name, Action Do)>
        {
            ("01-licht", () => w._tiles["Aurora"].IsChecked = true),
            ("01b-unten", () => ((System.Windows.Controls.ScrollViewer)w.EffectGrid.Parent).ScrollToEnd()),
            ("02-suche", () => { w.EffectSearch.Text = "stern"; w._tiles["Ripple"].IsChecked = true; w.SetCenter(new EffectCenter("hs", 0.5, 0.5)); }),
            ("03-musik", () => { w.EffectSearch.Text = ""; w._tiles["Music"].IsChecked = true; }),
            ("03a-musik-alle", FakeMusic),
            ("03b-musik-jedes", () => w.MusicEach.IsChecked = true),
            ("03c-musik-eins", () => w.MusicOne.IsChecked = true),
            ("03d-musik-headset", () => ((System.Windows.Controls.RadioButton)w.MusicDevices.Children[3]).IsChecked = true),
            ("03e-musik-aus", () => { w._engine.Devices.First(d => d.Id == "hs").Enabled = false; w.DeviceToggled(); }),
            ("03f-musik-wieder", () => { w._engine.Devices.First(d => d.Id == "hs").Enabled = true; w.DeviceToggled(); }),
            ("03g-basspuls-jedes", () => { w._tiles["BassPulse"].IsChecked = true; w.MusicEach.IsChecked = true; }),
            ("03h-anderer-effekt", () => { w.MusicOne.IsChecked = true; w._tiles["RainbowWave"].IsChecked = true; }),
            ("03i-waerme", () =>
            {
                w._tiles["Heatmap"].IsChecked = true;
                var add = typeof(LightingEngine).GetMethod("AddKey", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
                double now = w._engine.RealTime;
                for (int n = 0; n < 60; n++) add.Invoke(w._engine, new object[] { new KeyPress(0.08 + 0.02 * (n % 4), 0.5, now, null, -1) });
                for (int n = 0; n < 15; n++) add.Invoke(w._engine, new object[] { new KeyPress(0, 0, now, null, -1) { Click = (0.25, 0.2) } });
            }),
            ("04-editor", () => w.NewCustom()),
            ("05-eigene", () => { w.CloseEditor(); w.CatOwn.IsChecked = true; }),
            ("06-klassisch", () => { w.CatAll.IsChecked = true; w._settings.DeviceIcons = false; w.RebuildPreview(); }),
            ("07-allgemein", () => { w._settings.DeviceIcons = true; w.RebuildPreview(); Page(w.TabGeneral); }),
            ("08-aussehen", () => Page(w.TabLook)),
            ("09-discord", () => Page(w.TabDiscord)),
            ("09b-anzeigen", () => Page(w.TabDisplay)),
            ("09c-anzeigen-unten", () => w.SettingsScroll.ScrollToEnd()),
            ("10-programme-leer", () => Page(w.TabApps)),
            ("11-programme", () => { w.AddProfile("cs2"); w.AddProfile("Spotify"); w._editedProfile!.Mode = LightMode.Radar; w.BuildProfileEditor(); }),
            ("11b-programme-unten", () => w.SettingsScroll.ScrollToEnd()),
            ("12-automatik", () => { Page(w.TabAuto); w.IdleCheckBox.IsChecked = true; w.IdleEffectOption.IsChecked = true; }),
            ("13-feedback", () => Page(w.TabFeedback)),
            ("14-update", () => { w._update = new UpdateInfo("1.8", "Neu: Testnotiz", "", 1, ""); w.ShowUpdate(); Page(w.TabGeneral); }),
            ("15-theme-abendrot", () => { Theme("Abendrot"); w.ShowSettings(false); }),
            ("16-theme-smaragd", () => { Theme("Smaragd"); Page(w.TabLook); }),
            ("17-theme-eigen", () => { w._settings.ThemePrimary = "#FF4FD8"; w._settings.ThemeSecondary = "#3D5AFE"; Theme(Themes.Custom); }),
            ("18-alle-symbole", () =>
            {
                Theme(Themes.Default);
                w.ShowSettings(false);
                w._engine.SetOrder(Rest());
                w._settings.Layout.Clear();
                w.ApplyDeviceSettings();
                w.RefreshDevices();
                w._tiles["RainbowWave"].IsChecked = true;
            }),
        };
        // UPDATETEST_NUR=start: nur öffnen und schließen (z. B. alte Einstellungen einlesen)
        if (Environment.GetEnvironmentVariable("UPDATETEST_NUR") == "start") steps = new() { ("start", () => { }) };
        // UPDATETEST_NUR=sprache: auf Deutsch umstellen – die App schließt sich und startet sich neu (Eintrag „läuft“ in updatetest.log)
        if (Environment.GetEnvironmentVariable("UPDATETEST_NUR") == "sprache") steps = new() { ("sprache", () => w.LanguageGerman.IsChecked = true) };
        // UPDATETEST_NUR=gk61: Einschalten mit erfundener GK61 – einmal ablaufen lassen, einmal bestätigen (ca. 20 s)
        if (Environment.GetEnvironmentVariable("UPDATETEST_NUR") == "gk61")
        {
            Environment.SetEnvironmentVariable("UPDATETEST_NUR", "");
            var kb = new FakeGk61();
            Gk61TestWindow.Seconds = 8;
            var log = new List<string>();
            Gk61TestWindow? Test() => Application.Current.Windows.OfType<Gk61TestWindow>().FirstOrDefault();
            void Log(string what) { log.Add($"{what}: an {w._engine.Gk61On}, gemerkt {w._settings.Gk61On}, Modus {kb.Mode}, Bilder {kb.Shown > 0}, in Liste {w._engine.Devices.Contains(w._engine.Gk61!)}, Fenster {Test() != null}"); File.WriteAllLines(Path.Combine(dir, "gk61.txt"), log); }
            void Paint() { foreach (var d in w._engine.Devices) { for (int n = 0; n < d.LedCount; n++) d.SetColor(n, 0, 120, 255); d.Flush(); } }
            typeof(LightingEngine).GetField("_gk61", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(w._engine, Gk61Keyboard.Find(() => kb, out _));
            steps = new()
            {
                ("gk1-zeile", () => { w.ShowStatuses(false); Log("vorher"); }),
                ("gk2-an", () => w.Dispatcher.BeginInvoke(w.TryGk61)),
                ("gk3-farben", Paint),
                ("gk4-fenster", () => { Log("Tipp-Test offen"); SavePng((Visual)Test()!.Content, 454, (int)((FrameworkElement)Test()!.Content).ActualHeight + 40, Path.Combine(dir, "gk-fenster.png")); }),
            };
            for (int s = 0; s < 6; s++) steps.Add(("warten", () => { }));
            steps.Add(("gk5-abgelaufen", () => Log("nach Ablauf")));
            steps.Add(("gk6-nochmal", () => { kb.Shown = 0; w.Dispatcher.BeginInvoke(w.TryGk61); }));
            steps.Add(("gk7-farben", Paint));
            steps.Add(("warten", () => { }));
            steps.Add(("gk8-behalten", () => ((System.Windows.Controls.StackPanel)((System.Windows.Controls.StackPanel)Test()!.Content).Children[^1]).Children[1].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent))));
            steps.Add(("gk9-an", () => Log("bestätigt")));
            steps.Add(("gk10-ende", () => { w._engine.Dispose(); Log("App beendet"); }));
        }
        // UPDATETEST_NUR=oem: Fenster „Licht der GK61“ mit erfundener Tastatur
        if (Environment.GetEnvironmentVariable("UPDATETEST_NUR") == "oem")
        {
            Environment.SetEnvironmentVariable("UPDATETEST_NUR", "");
            var kb = new FakeGk61Oem();
            var log = new List<string>();
            Gk61LightWindow Win() => Application.Current.Windows.OfType<Gk61LightWindow>().First();
            void Shot(string name) => SavePng((Visual)Win().Content, 524, (int)((FrameworkElement)Win().Content).ActualHeight, Path.Combine(dir, name + ".png"));
            void Press() => Win().ApplyButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            void Log(string what) { log.Add($"{what}: Pakete {kb.Sent.Count}, letztes {(kb.Sent.Count > 0 ? Convert.ToHexString(kb.Sent[^1], 0, 8) : "-")}, gemerkt {w._settings.Gk61Light.Effect}, Text: {Win().State.Text}"); File.WriteAllLines(Path.Combine(dir, "oem.txt"), log); }
            typeof(LightingEngine).GetProperty("Gk61Oem")!.SetValue(w._engine, Gk61Oem.Find(() => kb.Open(), out _));
            steps = new()
            {
                ("oem1-liste", () => { w._engine.SetOrder(Array.Empty<DeviceEntry>()); w.RefreshDevices(); }),
                ("oem2-offen", () => w.Dispatcher.BeginInvoke(w.OpenGk61Light)),
                ("oem3-farbe", () => { Shot("fenster1"); Log("offen"); Press(); }),
                ("oem4-atmen", () => { Log("Farbe der App"); kb.Sent.Clear(); Win().EffectButtons[5].IsChecked = true; }),
                ("oem5-atmen", () => { Shot("fenster2"); Press(); }),
                ("oem6-weg", () => { Log("Atmen"); kb.Sent.Clear(); kb.Unplugged = true; Press(); }),
                ("oem7-ende", () => { Log("abgesteckt"); Shot("fenster3"); Win().Close(); }),
            };
        }
        // UPDATETEST_NUR=isy: Fenster „Licht der ISY-Maus“ mit erfundener Maus
        if (Environment.GetEnvironmentVariable("UPDATETEST_NUR") == "isy")
        {
            Environment.SetEnvironmentVariable("UPDATETEST_NUR", "");
            var mouse = new FakeIsyMouse();
            var log = new List<string>();
            IsyLightWindow Win() => Application.Current.Windows.OfType<IsyLightWindow>().First();
            void Shot(string name) => SavePng((Visual)Win().Content, 524, (int)((FrameworkElement)Win().Content).ActualHeight, Path.Combine(dir, name + ".png"));
            void Press() => Win().ApplyButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            void Log(string what) { log.Add($"{what}: geschrieben {mouse.Written.Count}, Effekt {mouse.Memory[8 + 0x3D]}, gemerkt {w._settings.IsyLight.Effect}, Text: {Win().State.Text}"); File.WriteAllLines(Path.Combine(dir, "isy.txt"), log); }
            typeof(LightingEngine).GetProperty("IsyMouse")!.SetValue(w._engine, IsyMouse.Find(() => mouse.Open(), out _));
            steps = new()
            {
                ("isy1-liste", () => { w._engine.SetOrder(Array.Empty<DeviceEntry>()); w.RefreshDevices(); }),
                ("isy2-offen", () => w.Dispatcher.BeginInvoke(w.OpenIsyLight)),
                ("isy3-fest", () => { Shot("fenster1"); Log("offen"); Press(); }),
                ("warten", () => { }),
                ("isy4-atmen", () => { Log("Feste Farbe"); Win().EffectButtons[3].IsChecked = true; }),
                ("isy5-atmen", () => { Shot("fenster2"); Press(); }),
                ("warten", () => { }),
                ("isy6-schlaf", () => { Log("Atmen"); mouse.Asleep = true; Press(); }),
                ("warten", () => { }),
                ("isy7-ende", () => { Log("schläft"); Shot("fenster3"); Win().Close(); }),
            };
        }
        // UPDATETEST_NUR=v19: neue Funktionen aus 1.9 durchspielen, Ergebnis in v19.txt
        if (Environment.GetEnvironmentVariable("UPDATETEST_NUR") == "v19")
        {
            Environment.SetEnvironmentVariable("UPDATETEST_NUR", "");
            steps = w.V19Steps(dir);
        }
        // UPDATETEST_NUR=v112: Favoriten abwechseln und Farben aus einem Bild, Ergebnis in v112.txt
        if (Environment.GetEnvironmentVariable("UPDATETEST_NUR") == "v112")
        {
            Environment.SetEnvironmentVariable("UPDATETEST_NUR", "");
            steps = w.V112Steps(dir);
        }
        // UPDATETEST_NUR=asus: ASUS ROG direkt per USB mit erfundenen Geräten
        if (Environment.GetEnvironmentVariable("UPDATETEST_NUR") == "asus")
        {
            Environment.SetEnvironmentVariable("UPDATETEST_NUR", "");
            steps = w.AsusSteps(dir);
        }
        // UPDATETEST_NUR=schnee: Schnee im Vorschaufeld, am Anfang und nach einer, drei und zehn Minuten; Höhe in schnee.txt
        if (Environment.GetEnvironmentVariable("UPDATETEST_NUR") == "schnee")
        {
            Environment.SetEnvironmentVariable("UPDATETEST_NUR", "");
            void Is(string what, bool ok) => File.AppendAllText(Path.Combine(dir, "schnee.txt"), (ok ? "ok      " : "FALSCH  ") + what + "\n");
            void Snowing(int seconds)
            {
                for (int n = 0; n < seconds * 60; n++) w.PreviewSnow.Advance(1 / 60.0);
                File.AppendAllText(Path.Combine(dir, "schnee.txt"), $"+{seconds} s: höchste Stelle {w.PreviewSnow.Depth:0.0} px, Männchen {w.PreviewSnow.ManState}, angezeigt {w.Tagline.Text}, Nummer {Installer.Version}\n");
            }
            steps = new()
            {
                ("schnee0-start", () => w._tiles["Aurora"].IsChecked = true),
                ("schnee1", () => Snowing(60)),
                ("schnee3", () => Snowing(120)),
                ("schnee10", () => Snowing(420)),
                ("schnee-schieben1", () => { w.PreviewSnow.RestartMan(); Snowing(12); }),
                ("schnee-schieben2", () => Snowing(18)),
                ("schnee-rand", () => Snowing(9)),
                ("schnee-zurueck", () => Snowing(10)),
                ("schnee-fertig", () => Snowing(45)),
                ("schnee-maennchen", () => w.PreviewSnow.Filmstrip(Path.Combine(dir, "maennchen.png"))),
                ("party1-schneemann", () =>
                {
                    File.AppendAllText(Path.Combine(dir, "schnee.txt"), $"Schneemann vor dem Weiterbauen: Teil {w.PreviewSnow.Snowman}\n");
                    for (int n = 0; n < 60 * 1200 && w.PreviewSnow.Snowman < 3; n++) w.PreviewSnow.Advance(1 / 60.0);
                    Snowing(4);
                    File.AppendAllText(Path.Combine(dir, "schnee.txt"), $"Schneemann: Teil {w.PreviewSnow.Snowman}\n");
                }),
                ("party2-geschenk", () =>
                {
                    var snow = w.PreviewSnow;
                    var inWindow = snow.TranslatePoint(snow.GiftMiddle(1), w.Root);
                    bool Hits(Point p) => w.Root.InputHitTest(p) == snow;
                    Is("Geschenk nimmt Klicks an", Hits(inWindow));
                    Is("daneben gehen Klicks durch", !Hits(snow.TranslatePoint(new Point(400, snow.ActualHeight - 12), w.Root)) && !Hits(snow.TranslatePoint(new Point(400, 60), w.Root)));
                    Is("Klick öffnet", snow.OpenGift(snow.GiftMiddle(1)) && snow.Bits > 30);
                    Is("offenes Geschenk zählt nicht nochmal", !snow.OpenGift(snow.GiftMiddle(1)));
                    Is("Klick daneben öffnet nichts", !snow.OpenGift(new Point(400, 60)));
                    for (int n = 0; n < 20; n++) snow.Advance(1 / 60.0);
                    w._clock.Stop();
                }),
                ("party3-wieder-zu", () => { w._clock.Start(); Snowing(4); Is("Konfetti ist weg", w.PreviewSnow.Bits == 0); Is("Geschenk geht wieder auf", w.PreviewSnow.OpenGift(w.PreviewSnow.GiftMiddle(0))); }),
                ("party4-silvester", () => { Season.Clock = () => new DateTime(2027, 1, 1, 0, 2, 0); w.PreviewSnow.NewYear(true); Snowing(12); }),
                ("party5-silvester", () => Is("Männchen steht und schaut", w.PreviewSnow.ManState.Contains("bei"))),
                ("party6-vorbei", () => { Season.Clock = () => new DateTime(2027, 1, 1, 0, 10, 0); w.PreviewSnow.NewYear(false); Snowing(8); Is("Feuerwerk ist aus", w.PreviewSnow.Bits == 0); }),
                ("party7-januar", () => Season.Clock = () => new DateTime(2027, 1, 7)),
                ("party8-dezember", () => { Is("ab 7. Januar keine Szene", !w.PreviewSnow.IsVisible); Season.Clock = () => new DateTime(2027, 12, 1); }),
                ("party9-ende", () => { Is("im Dezember wieder da", w.PreviewSnow.IsVisible); Season.Clock = () => DateTime.Now; w._tiles["Christmas"].IsChecked = true; }),
                ("schnee-breiter", () => w.Width += 200),
                ("schnee-einstellungen", () => w.ShowSettings(true)),
            };
        }
        // UPDATETEST_NUR=ruhig mit UPDATETEST_RUHIG=1: Weihnachtsszene ohne Windows-Animationen, Ergebnis in ruhig.txt
        if (Environment.GetEnvironmentVariable("UPDATETEST_NUR") == "ruhig")
        {
            Environment.SetEnvironmentVariable("UPDATETEST_NUR", "");
            steps = w.CalmSteps(dir);
        }
        // UPDATETEST_NUR=neu mit UPDATETEST_NEU=1: Fenster „Neu in …“ nach einem Update, Ergebnis in neu.txt
        if (Environment.GetEnvironmentVariable("UPDATETEST_NUR") == "neu")
        {
            Environment.SetEnvironmentVariable("UPDATETEST_NUR", "");
            steps = w.NewsSteps(dir);
        }
        // UPDATETEST_NUR=taste: Zusatz beim Tippen über dem Effekt, Ergebnis in taste.txt
        if (Environment.GetEnvironmentVariable("UPDATETEST_NUR") == "taste")
        {
            Environment.SetEnvironmentVariable("UPDATETEST_NUR", "");
            steps = w.KeyLayerSteps(dir);
        }
        // UPDATETEST_NUR=v1121: Startanimation und Discord-Protokoll, Ergebnis in v1121.txt
        if (Environment.GetEnvironmentVariable("UPDATETEST_NUR") == "v1121")
        {
            Environment.SetEnvironmentVariable("UPDATETEST_NUR", "");
            steps = w.V1121Steps(dir);
        }
        // UPDATETEST_NUR=ideen: Farbabgleich, Feststelltaste, Akku-Warnung, Bildschirmwahl, Cover-Farben, Startbefehle; Ergebnis in ideen.txt
        if (Environment.GetEnvironmentVariable("UPDATETEST_NUR") == "ideen")
        {
            Environment.SetEnvironmentVariable("UPDATETEST_NUR", "");
            steps = w.IdeaSteps(dir);
        }
        // UPDATETEST_NUR=buendel: gebündelte Geräte, Ergebnis in buendel.txt
        if (Environment.GetEnvironmentVariable("UPDATETEST_NUR") == "buendel")
        {
            Environment.SetEnvironmentVariable("UPDATETEST_NUR", "");
            steps = w.BundleSteps(dir);
        }
        // UPDATETEST_NUR=v111: eigener Effekt pro Gerät und Tastatur auf dem Mauspad, Ergebnis in v111.txt
        if (Environment.GetEnvironmentVariable("UPDATETEST_NUR") == "v111")
        {
            Environment.SetEnvironmentVariable("UPDATETEST_NUR", "");
            steps = w.V111Steps(dir);
        }
        // UPDATETEST_NUR=fps: Bildrate der Vorschauen und Rechenzeit, Ergebnis in fps.txt
        if (Environment.GetEnvironmentVariable("UPDATETEST_NUR") == "fps")
        {
            Environment.SetEnvironmentVariable("UPDATETEST_NUR", "");
            steps = w.FpsSteps(dir); snap = false;
        }
        // UPDATETEST_NUR=fehlercode: Fehlercode im Feedback, Ergebnis in fehlercode.txt
        if (Environment.GetEnvironmentVariable("UPDATETEST_NUR") == "fehlercode")
        {
            Environment.SetEnvironmentVariable("UPDATETEST_NUR", "");
            steps = w.ErrorCodeSteps(dir);
        }
        // UPDATETEST_NUR=treiber: Corsair-Treiber wirklich bei Corsair laden, Ergebnis in treiber.txt
        if (Environment.GetEnvironmentVariable("UPDATETEST_NUR") == "treiber")
        {
            Environment.SetEnvironmentVariable("UPDATETEST_NUR", "");
            steps = w.DriverSteps(dir);
        }
        int i = 0;
        // UPDATETEST_NUR="04,11": nur diese Bilder, der Rest läuft schnell durch
        var only = (Environment.GetEnvironmentVariable("UPDATETEST_NUR") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
        DispatcherTimer? timer = null;
        timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.1) };
        timer.Tick += (_, _) =>
        {
            try
            {
                if (snap && i > 0 && (only.Length == 0 || only.Any(steps[i - 1].Name.StartsWith))) Snap(w, Path.Combine(dir, steps[i - 1].Name + ".png"));
                if (i == 0) FrameMs.Clear();
                if (i < steps.Count)
                {
                    bool wait = only.Length == 0 || only.Any(steps[i].Name.StartsWith);
                    timer!.Interval = TimeSpan.FromSeconds(wait ? 1.1 : 0.05);
                    steps[i++].Do();
                    return;
                }
            }
            catch (Exception ex) { File.AppendAllText(Path.Combine(dir, "fehler.txt"), $"Schritt {i}: {ex}\n"); if (i < steps.Count) return; }
            timer!.Stop();
            var ms = FrameMs.OrderBy(x => x).ToList();
            File.WriteAllText(Path.Combine(dir, "frames.txt"), ms.Count == 0 ? "keine Bilder" :
                $"Bilder: {ms.Count}, Median {ms[ms.Count / 2]:0.00} ms, 95% {ms[(int)(ms.Count * 0.95)]:0.00} ms, max {ms[^1]:0.00} ms, Grafik-Stufe {RenderCapability.Tier >> 16}");
            w._reallyExit = true;
            w.Close();
            Application.Current.Shutdown();
        };
        timer.Start();
    }

    private static void Snap(MainWindow w, string file) => SavePng(w.Root, (int)w.Root.ActualWidth, (int)w.Root.ActualHeight, file);

    private static void SavePng(Visual v, int width, int height, string file, double scale = 1.5)
    {
        var bmp = new RenderTargetBitmap((int)(width * scale), (int)(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bmp.Render(v);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var f = File.Create(file);
        enc.Save(f);
    }

    /// <summary>Übersicht: jeder Effekt zu vier Zeitpunkten. only = nur dieser Effekt, dafür mit vielen Zeitpunkten.</summary>
    public static void RenderEffects(string file, string? only)
    {
        var list = Effects.All.Where(e => only == null || e.Mode.ToString() == only).ToArray();
        int frames = only == null ? 4 : 5, rows = only == null ? 1 : 6;
        const int cw = 190, ch = 62, gap = 8, label = 130;
        int cols = only == null ? 1 : 1;
        int width = (label + frames * (cw + gap)) * cols, height = list.Length * rows * (ch + gap) + gap;
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(new System.Windows.Media.SolidColorBrush(WpfColor.FromRgb(14, 16, 20)), null, new Rect(0, 0, width, height));
            for (int e = 0; e < list.Length; e++)
                for (int row = 0; row < rows; row++)
                {
                    double y = gap + (e * rows + row) * (ch + gap);
                    if (row == 0)
                        dc.DrawText(new FormattedText(list[e].Name, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                            new Typeface("Segoe UI"), 13, Brushes.White, 1), new Point(8, y + 20));
                    for (int f = 0; f < frames; f++)
                    {
                        double t = only == null ? 3 + f * 1.3 : (row * frames + f) * 0.7;
                        var ctx = new EffectContext { Mode = list[e].Mode, T = t, RealTime = t, C1 = (0, 170, 255), C2 = (255, 0, 140), CX = 0.5, CY = 0.5 };
                        const int nx = 48, ny = 14;
                        for (int ix = 0; ix < nx; ix++)
                            for (int iy = 0; iy < ny; iy++)
                            {
                                double gx = (ix + 0.5) / nx, gy = (iy + 0.5) / ny;
                                var (r, g, b) = Effects.Final(new LedPoint(gx, gy, gx, gy, iy * nx + ix, false, 1, 99, LedId.Invalid, 0.33), ctx);
                                dc.DrawRectangle(new System.Windows.Media.SolidColorBrush(WpfColor.FromRgb(B(r), B(g), B(b))), null,
                                    new Rect(label + f * (cw + gap) + ix * (cw / (double)nx), y + iy * (ch / (double)ny), cw / (double)nx - 0.4, ch / (double)ny - 0.4));
                            }
                    }
                }
        }
        SavePng(dv, width, height, file, 1);
    }

    /// <summary>Update-Suche und Download prüfen.</summary>
    public static async Task UpdateTest(string file, bool download)
    {
        var lines = new List<string>();
        foreach (var (a, b, want) in new[] { ("1.7.0", "1.7", false), ("1.7.1", "1.7", true), ("1.10", "1.9.5", true), ("1.6.0", "1.7", false), ("kaputt", "1.7", false),
            ("1.11.0.1", "1.11", true), ("1.11.0.1", "1.10.1", true), ("1.11.0.1", "1.11.0.1", false), ("1.11.0", "1.11.0.1", false), ("1.12", "1.11.0.1", true) })
            lines.Add($"{a} neuer als {b}: {GitHubProject.IsNewer(a, b)} {(GitHubProject.IsNewer(a, b) == want ? "ok" : "FALSCH")}");
        try
        {
            lines.Add("mit 99.0: " + (await GitHubProject.CheckAsync("99.0") == null ? "nichts Neues" : "FALSCH"));
            var u = await GitHubProject.CheckAsync("1.0");
            lines.Add($"mit 1.0: {u}");
            lines.Add($"Feedback-Einträge: {string.Join(" | ", (await GitHubProject.FeedbackAsync()).Select(f => f.Title))}");
            if (download && u != null)
            {
                double last = 0;
                lines.Add("geladen: " + await GitHubProject.DownloadAsync(u, p => last = p, default) + $" ({last:P0})");
                try { await GitHubProject.DownloadAsync(u with { Sha256 = new string('0', 64) }, _ => { }, default); lines.Add("falsche Prüfsumme: FALSCH angenommen"); }
                catch (Exception ex) { lines.Add("falsche Prüfsumme abgelehnt: " + ex.Message); }
                try { await GitHubProject.DownloadAsync(u with { DownloadUrl = "https://example.com/x.exe" }, _ => { }, default); lines.Add("fremde Adresse: FALSCH angenommen"); }
                catch (Exception ex) { lines.Add("fremde Adresse abgelehnt: " + ex.Message); }
            }
        }
        catch (Exception ex) { lines.Add("FEHLER " + ex); }
        File.WriteAllLines(file, lines);
    }

    /// <summary>Programm-Ton prüfen: hört 6 Sekunden mit und schreibt, was je Quelle ankam.</summary>
    public static void AudioTest(string file)
    {
        var lines = new List<string>();
        foreach (var source in Enum.GetValues<MusicSource>())
        {
            using var meter = new AudioMeter(source);
            double max = 0;
            for (int i = 0; i < 60; i++) { Thread.Sleep(50); max = Math.Max(max, Enumerable.Range(0, 16).Max(b => meter.Band(b / 15.0))); }
            double peak = (double)typeof(AudioMeter).GetField("_peak", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(meter)!;
            lines.Add($"{source}: Spitze {max:0.00}, Pegel {20 * Math.Log10(peak * 4):0} dB, Fehler: {meter.Error ?? "keiner"}");
        }
        lines.AddRange(DiagLog.Lines());
        File.WriteAllLines(file, lines);
    }
}
#endif
