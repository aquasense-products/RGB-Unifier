#if UPDATETEST
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RgbZentrale;

/// <summary>Nur Testversion: spielt die Funktionen aus 1.9 mit erfundenen Geräten durch.</summary>
public partial class MainWindow
{
    private List<(string, Action)> V19Steps(string dir)
    {
        var log = new List<string>();
        void Is(string what, bool ok) { log.Add((ok ? "ok      " : "FALSCH  ") + what); File.WriteAllLines(Path.Combine(dir, "v19.txt"), log); }
        void Page(RadioButton tab) { ShowSettings(true); tab.IsChecked = true; }
        void Osd(string name) => SavePng((Visual)_osd!.Content, (int)_osd.ActualWidth, (int)_osd.ActualHeight, Path.Combine(dir, name + ".png"));
        DeviceEntry Dev(string id) => _engine.Devices.First(d => d.Id == id);
        string code = "";

        return new()
        {
            ("v01-favoriten", () =>
            {
                Checkpoint(); _undo.Clear();
                _tiles["Aurora"].IsChecked = true;
                Checkpoint();
                ToggleFavorite("Matrix"); ToggleFavorite("Aurora");
            }),
            ("v02-stern", () =>
            {
                Is("Favoriten stehen vorn", AllKeys().Take(2).OrderBy(k => k).SequenceEqual(new[] { "Aurora", "Matrix" }));
                string first = CurrentKey; OnHotkey(4); string second = CurrentKey; OnHotkey(4);
                Is("Kürzel wechselt nur Favoriten", first == "Aurora" && second == "Matrix" && CurrentKey == "Aurora");
                Checkpoint();
            }),
            ("v03-geraete", () =>
            {
                Osd("osd-effekt");
                _settings.DeviceBrightness["ms"] = 0.4; _settings.DeviceBrightness["hs"] = 0.15; ApplyDeviceSettings(); RefreshDevices(); Checkpoint();
                Is("Gerätehelligkeit gesetzt", Dev("ms").Level == 0.4 && Dev("kb").Level == 1);
            }),
            ("v04-zurueck", () =>
            {
                Undo();
                Is("Rückgängig: Gerätehelligkeit", Dev("ms").Level == 1 && !_settings.DeviceBrightness.ContainsKey("ms"));
                Redo();
                Is("Wiederholen: Gerätehelligkeit", Dev("ms").Level == 0.4);
                BrightnessSlider.Value = 30; Undo();
                Is("Rückgängig direkt nach dem Regler", Math.Abs(BrightnessSlider.Value - 100) < 0.01 && Math.Abs(_engine.Brightness - 1) < 0.01);
                Dev("ms").Enabled = false; DeviceToggled(); Undo();
                Is("Rückgängig: Gerät aus", Dev("ms").Enabled);
                int steps = _undo.Count; Undo();
                Is("ein Schritt weniger", _undo.Count == steps - 1);
                Redo();
            }),
            ("v05-geteilt", () =>
            {
                var fx = new CustomEffect { Name = "Lava & Eis", Colors = new() { "#FF3000", "#00C8FF" }, Size = 0.7 };
                _settings.CustomEffects.Add(fx); BuildEffectTiles(); SelectKey("c:" + fx.Id); SaveSettings();
                string c1 = ShareCode.Create(fx), c2 = ShareCode.Create(ActiveProfile, _settings.CustomEffects);
                code = c1;
                log.Add($"        Länge Effekt {c1.Length}, Profil {c2.Length} Zeichen");
                var back = ShareCode.Read("Hier mein Effekt: " + c1 + " viel Spaß!")?.Effect;
                Is("Effekt-Code hin und zurück", back != null && back.Name == fx.Name && back.Colors.SequenceEqual(fx.Colors) && back.Size == 0.7 && back.Id != fx.Id);
                int profiles = _settings.UsageProfiles.Count, effects = _settings.CustomEffects.Count;
                Is("Profil-Code übernommen", ImportCode(c2) && _settings.UsageProfiles.Count == profiles + 1 && _settings.CustomEffects.Count == effects + 1 && _engine.Mode == LightMode.Custom);
                Undo();
                Is("Übernahme rückgängig", _settings.UsageProfiles.Count == profiles && _settings.CustomEffects.Count == effects && TabPanel.Children.Count == profiles);
                Is("Unsinn abgelehnt", !ImportCode("hallo") && !ImportCode("RGBU1-abc") && !ImportCode(c1[..^9]) && !ImportCode(""));
                static string Raw(string json)
                {
                    using var ms = new MemoryStream();
                    using (var z = new System.IO.Compression.DeflateStream(ms, System.IO.Compression.CompressionLevel.Optimal)) z.Write(System.Text.Encoding.UTF8.GetBytes(json));
                    return "RGBU1-" + Convert.ToBase64String(ms.ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
                }
                var bad = ShareCode.Read(Raw("{\"Effect\":{\"Name\":null,\"Pattern\":99,\"Colors\":[\"rot\",null,\"#112233\"],\"Size\":9e9,\"Angle\":-5}}"))?.Effect;
                Is("kaputte Werte geradegebogen", bad != null && bad.Size == 1 && bad.Angle == 0 && bad.Colors.SequenceEqual(new[] { "#112233" }) && bad.Name != "");
                var prof = ShareCode.Read(Raw("{\"Profile\":{\"Name\":\"x\",\"Mode\":12345,\"Speed\":500,\"Centers\":null}}"))?.Profile;
                Is("kaputtes Profil geradegebogen", prof != null && prof.Mode == LightMode.RainbowWave && prof.Speed == 3 && prof.Centers.Count == 0);
                Is("Riesen-Code abgelehnt", ShareCode.Read(Raw("{\"Effect\":{\"Name\":\"" + new string('a', 5_000_000) + "\"}}")) == null);
            }),
            ("v06-sicherung", () =>
            {
                SaveSettings();
                var s = Settings.FromBackup(_settings.ToJson());
                Is("Sicherung hin und zurück", s != null && s.ToJson() == _settings.ToJson());
                Is("fremde Dateien abgelehnt", Settings.FromBackup("{}") == null && Settings.FromBackup("[]") == null && Settings.FromBackup("Text") == null && Settings.FromBackup("{\"UsageProfiles\":[null]}") == null);
                var part = Settings.FromBackup("{\"UsageProfiles\":[{\"Name\":\"Alt\"}],\"Favorites\":null,\"Schedule\":[null]}");
                Is("alte Sicherung ergänzt", part != null && part.Favorites.Count == 0 && part.Schedule.Count == 0 && part.HotkeyKeys.Count == 0);
                Page(TabGeneral); SettingsScroll.ScrollToEnd();
                ShareBox.Text = code;
                ShareStatus.Text = Loc.T("Selbst teilen: Rechtsklick auf ein Profil oben oder auf einen eigenen Effekt › „Teilen“. Den Code kannst du überall hin schicken.");
            }),
            ("v07-kuerzel", () =>
            {
                ShareBox.Text = "";
                var a = HotkeyAction.All;
                Is("Vorgabe Heller", ComboOf(a[0]) == new HotkeyCombo(3, 0x26));
                AssignHotkey(a[5], new HotkeyCombo(6, 0x78));
                AssignHotkey(a[4], new HotkeyCombo(3, 0x26));
                Is("doppelte Kombination wandert", ComboOf(a[0]) == null && ComboOf(a[4]) == new HotkeyCombo(3, 0x26));
                Is("eine Zusatztaste reicht nicht", new HotkeyCombo(2, 0x41).Problem != null && new HotkeyCombo(6, 0x41).Problem == null);
                log.Add($"        Strg+Alt+Q (@): {new HotkeyCombo(3, 0x51).Problem ?? "erlaubt"}; Strg+Alt+P: {new HotkeyCombo(3, 0x50).Problem ?? "erlaubt"}");
                Is("Speichern/Lesen", HotkeyCombo.Parse("6:78") == new HotkeyCombo(6, 0x78) && HotkeyCombo.Parse("") == null && HotkeyCombo.Parse("9:1") == null && HotkeyCombo.Parse("x") == null);
                SettingsScroll.ScrollToVerticalOffset(330);
            }),
            ("v08-aufnahme", () => StartCapture(HotkeyAction.All[5])),
            ("v09-profile", () =>
            {
                StopCapture();
                ActiveProfile.Name = "Arbeit";
                _settings.UsageProfiles.Add(new UsageProfile { Name = "Zocken", Mode = LightMode.Fire, Brightness = 0.6 });
                BuildProfileTabs();
                Page(TabAuto); ScheduleCheck.IsChecked = true;
            }),
            ("v10-zeitplan", () =>
            {
                var d = new DateTime(2026, 12, 22);
                var r = _settings.Schedule;
                Is("zwei Zeilen als Anfang", r.Count == 2 && r[0].Minutes == 480 && r[1].Minutes == 1080);
                Is("10 Uhr: Arbeit", DueRule(r, d.AddHours(10)) is { } x && x.Rule == r[0]);
                Is("18 Uhr: Zocken", DueRule(r, d.AddHours(18)) is { } y && y.Rule == r[1]);
                Is("3 Uhr: noch Zocken von gestern", DueRule(r, d.AddHours(3)) is { } z && z.Rule == r[1] && z.Key.StartsWith("20261221"));
                _scheduleDone = null;
                ScheduleTick(d.AddHours(10)); Is("schaltet auf Arbeit", ActiveProfile.Name == "Arbeit");
                ScheduleTick(d.AddHours(18)); Is("schaltet auf Zocken", ActiveProfile.Name == "Zocken" && _engine.Mode == LightMode.Fire);
                SelectProfileTab(0); ScheduleTick(d.AddHours(19)); Is("Handwahl bleibt bis zur nächsten Uhrzeit", ActiveProfile.Name == "Arbeit");
                Is("Uhrzeiten lesen", ParseTime("8") == 480 && ParseTime("8:30") == 510 && ParseTime("08.30") == 510 && ParseTime("0830") == 510 && ParseTime("24:00") == null && ParseTime("abc") == null && ParseTime("") == null && ParseTime("-1:00") == null);
                OnHotkey(6); Is("Kürzel: nächstes Profil", ActiveProfile.Name == "Zocken");
            }),
            ("v11-symbol", () =>
            {
                Osd("osd-profil");
                RefreshTrayQuick();
                var items = _tray?.ContextMenuStrip?.Items;
                if (items == null) { log.Add("        kein Symbol in der Testversion"); }
                else
                {
                    var b = (System.Windows.Forms.ToolStripMenuItem)items["brightness"]!; var f = (System.Windows.Forms.ToolStripMenuItem)items["favorites"]!;
                    log.Add($"        Menü: {string.Join(" | ", items.Cast<System.Windows.Forms.ToolStripItem>().Select(t => t.Text))} – Favoriten: {string.Join(", ", f.DropDownItems.Cast<System.Windows.Forms.ToolStripItem>().Select(t => t.Text))}");
                    void Shot(System.Windows.Forms.ToolStripDropDown m, string name)
                    {
                        m.CreateControl(); m.PerformLayout();
                        using var bmp = new System.Drawing.Bitmap(m.Width, m.Height);
                        m.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, m.Width, m.Height));
                        bmp.Save(Path.Combine(dir, name + ".png"));
                    }
                    Shot(_tray!.ContextMenuStrip!, "menu"); Shot(f.DropDown, "menu-favoriten"); Shot(b.DropDown, "menu-helligkeit");
                    b.DropDownItems[2].PerformClick(); Is("Menü: 60 %", Math.Abs(_engine.Brightness - 0.6) < 0.001);
                    f.DropDownItems[0].PerformClick(); Is("Menü: Favorit", CurrentKey == AllKeys().First());
                }
                OnHotkey(1);
            }),
            ("v12-licht", () => { Osd("osd-helligkeit"); ShowSettings(false); }),
            ("v13-ersetzen", () =>
            {
                var other = Settings.FromBackup(_settings.ToJson())!;
                other.UsageProfiles[0].Name = "Aus der Sicherung"; other.Gk61On = true;
                PrepareReplace(other);
                Is("GK61 nie aus der Sicherung", !other.Gk61On);
            }),
        };
    }
}
#endif
