#if UPDATETEST
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RgbZentrale;

/// <summary>Nur Testversion: Favoriten abwechseln und Farben aus einem Bild.</summary>
public partial class MainWindow
{
    private List<(string, Action)> V112Steps(string dir)
    {
        var log = new List<string>();
        void Is(string what, bool ok) { log.Add((ok ? "ok      " : "FALSCH  ") + what); File.WriteAllLines(Path.Combine(dir, "v112.txt"), log); }
        static byte[] Pixels(params (int Count, byte R, byte G, byte B, byte A)[] parts) =>
            parts.SelectMany(p => Enumerable.Repeat(new[] { p.B, p.G, p.R, p.A }, p.Count).SelectMany(x => x)).ToArray();
        static (byte R, byte G, byte B) Rgb(string hex) => Settings.FromHex(hex, (0, 0, 0));
        string photo = Path.Combine(dir, "sonnenuntergang.png");
        var t = new DateTime(2026, 12, 26, 20, 0, 0);
        CustomEffect fx = new() { Name = "Aus Bild" };

        return new()
        {
            ("w01-palette", () =>
            {
                var three = ImagePalette.FromPixels(Pixels((500, 200, 20, 20, 255), (300, 20, 180, 40, 255), (200, 30, 60, 210, 255)), 6);
                log.Add("        Rot/Grün/Blau: " + string.Join(" ", three));
                Is("drei Farben, nach Farbton sortiert", three.Count == 3 && Rgb(three[0]).R > 200 && Rgb(three[1]).G > 200 && Rgb(three[2]).B > 200);
                Is("höchstens so viele wie erlaubt", ImagePalette.FromPixels(Pixels((500, 200, 20, 20, 255), (300, 20, 180, 40, 255), (200, 30, 60, 210, 255)), 2).Count == 2);
                var small = ImagePalette.FromPixels(Pixels((9000, 128, 128, 128, 255), (700, 255, 90, 0, 255)), 6);
                Is("kleiner bunter Teil geht neben viel Grau nicht unter", small.Any(c => Rgb(c) is { R: > 200, B: < 60 }));
                Is("dunkles Blau wird hell genug", ImagePalette.FromPixels(Pixels((100, 10, 15, 60, 255)), 6) is [var navy] && Rgb(navy).B >= 215);
                Is("Schwarz und Durchsichtiges ergeben Weiß", ImagePalette.FromPixels(Pixels((50, 0, 0, 0, 255), (50, 255, 0, 0, 0)), 6).SequenceEqual(new[] { "#FFFFFF" }));
                Is("leeres Bild stürzt nicht ab", ImagePalette.FromPixels(Array.Empty<byte>(), 6).Count == 1);

                var v = new DrawingVisual();
                using (var dc = v.RenderOpen())
                {
                    dc.DrawRectangle(new LinearGradientBrush(new GradientStopCollection
                    {
                        new(System.Windows.Media.Color.FromRgb(0x2A, 0x1A, 0x5E), 0), new(System.Windows.Media.Color.FromRgb(0xC2, 0x3B, 0x7A), 0.45),
                        new(System.Windows.Media.Color.FromRgb(0xFF, 0x8A, 0x2B), 0.7), new(System.Windows.Media.Color.FromRgb(0x10, 0x4A, 0x6B), 0.72), new(System.Windows.Media.Color.FromRgb(0x08, 0x20, 0x38), 1),
                    }, 90), null, new Rect(0, 0, 1200, 800));
                    dc.DrawEllipse(Brushes.Gold, null, new Point(600, 520), 60, 60);
                }
                SavePng(v, 1200, 800, photo, 1);
                Is("Bilddatei übernommen", UseImage(fx, photo) && fx.Colors.Count is >= 3 and <= CustomEffect.MaxColors);
                log.Add("        Sonnenuntergang: " + string.Join(" ", fx.Colors));
                var before = fx.Colors.ToList();
                string broken = Path.Combine(dir, "kaputt.png");
                File.WriteAllText(broken, "kein Bild");
                Is("kaputte Datei ändert nichts", !UseImage(fx, broken) && fx.Colors.SequenceEqual(before));
                using (File.Open(photo, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }   // wirft, wenn die Datei noch gesperrt wäre
                _settings.CustomEffects.Add(fx); BuildEffectTiles();
                OpenEditor(fx, null, "RainbowWave");
            }),
            ("w02-editor", () => { }),
            ("w03-abwechseln", () =>
            {
                CloseEditor();
                SelectKey("Aurora"); Checkpoint(); _undo.Clear();
                _settings.FavoritesLoop = true; _settings.FavoritesLoopMinutes = 10;
                LoopTick(t); LoopTick(t.AddMinutes(20));
                Is("ohne Favoriten passiert nichts", CurrentKey == "Aurora");
                _settings.Favorites = new() { "Aurora", "Matrix", "Fire" }; BuildEffectTiles();
                var keys = LoopKeys();
                Is("drei Favoriten", keys.Count == 3);
                _loopKey = ""; LoopTick(t);
                LoopTick(t.AddMinutes(9.9)); Is("vorher kein Wechsel", CurrentKey == "Aurora");
                Checkpoint(); int steps = _undo.Count;
                string Next(string key) => keys[(keys.IndexOf(key) + 1) % 3];
                LoopTick(t.AddMinutes(10)); Is("nach zehn Minuten der nächste", CurrentKey == Next("Aurora"));
                LoopTick(t.AddMinutes(20)); LoopTick(t.AddMinutes(30)); Is("nach drei Wechseln wieder am Anfang", CurrentKey == "Aurora");
                Checkpoint(); Is("kein Schritt bei Rückgängig", _undo.Count == steps);
                SelectKey("RainbowWave"); LoopTick(t.AddMinutes(39)); LoopTick(t.AddMinutes(45)); Is("selbst gewählt: volle Zeit", CurrentKey == "RainbowWave");
                LoopTick(t.AddMinutes(49)); Is("danach geht es mit Favoriten weiter", IsFavorite(CurrentKey));
                string now = CurrentKey;
                _engine.Off = true; LoopTick(t.AddMinutes(80)); _engine.Off = false; LoopTick(t.AddMinutes(81)); Is("Licht aus: Pause", CurrentKey == now);
                _settings.FavoritesLoopShuffle = true;
                bool always = true;
                for (int i = 1; i <= 30; i++) { string was = CurrentKey; LoopTick(t.AddMinutes(81 + i * 10)); always &= CurrentKey != was && IsFavorite(CurrentKey); }
                Is("gemischt: immer ein anderer Favorit", always);
                Is("Sicherung enthält die Einstellungen", Settings.FromBackup(_settings.ToJson()) is { FavoritesLoop: true, FavoritesLoopShuffle: true, FavoritesLoopMinutes: 10 });
                LoopToUi(); ShowSettings(true); TabAuto.IsChecked = true;
                SettingsScroll.ScrollToVerticalOffset(0);
            }),
            ("w04-automatik", () => { }),
        };
    }
}
#endif
