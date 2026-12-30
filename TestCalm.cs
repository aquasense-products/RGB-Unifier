#if UPDATETEST
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Point = System.Windows.Point;
using Rect = System.Windows.Rect;

namespace RgbZentrale;

public partial class MainWindow
{
    /// <summary>
    /// Weihnachtsszene, wenn Windows keine Animationen zeigt (Meldung 7): Dauerschnee bleibt aus, Geschenke und Silvester-Feuerwerk gehen trotzdem.
    /// Dazu UPDATETEST_RUHIG=1 setzen, Ergebnis in ruhig.txt.
    /// </summary>
    private List<(string, Action)> CalmSteps(string dir)
    {
        void Is(string what, bool ok) => File.AppendAllText(Path.Combine(dir, "ruhig.txt"), (ok ? "ok      " : "FALSCH  ") + what + "\n");
        void Date(int year, int month, int day, int minute = 0) => Season.Clock = () => new DateTime(year, month, day, 0, minute, 0);
        var snow = PreviewSnow;
        byte[] still = Array.Empty<byte>();
        // nur die Szene, ohne Geräte: erst danach vergleichen, was sich bewegt hat
        byte[] Picture()
        {
            int width = (int)snow.ActualWidth, height = (int)snow.ActualHeight;
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen()) dc.DrawRectangle(new VisualBrush(snow) { Stretch = Stretch.None, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, width, height) }, null, new Rect(0, 0, width, height));
            var image = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            image.Render(visual);
            var pixels = new byte[width * height * 4];
            image.CopyPixels(pixels, width * 4, 0);
            return pixels;
        }
        // neben Baum und Konfetti: da ist nur etwas, wenn Schnee fällt oder Raketen fliegen
        bool SkyIsEmpty()
        {
            var pixels = Picture();
            int width = (int)snow.ActualWidth, height = (int)snow.ActualHeight;
            for (int y = 0; y < height - 40; y++)
                for (int x = 250; x < width; x++)
                    if (pixels[(y * width + x) * 4 + 3] != 0) return false;
            return true;
        }
        return new()
        {
            ("ruhig0-start", () => { Is("Test läuft ohne Animationen", _calm); Date(2026, 12, 30); }),
            ("ruhig1-still", () => { still = Picture(); Is("Szene ist zu sehen", snow.IsVisible && still.Any(b => b != 0)); }),
            ("ruhig2-geschenk", () =>
            {
                Is("Szene steht still", Picture().SequenceEqual(still));
                Is("es schneit nicht", SkyIsEmpty());
                Is("Geschenk nimmt Klicks an", Root.InputHitTest(snow.TranslatePoint(snow.GiftMiddle(1), Root)) == snow);
                Is("daneben gehen Klicks durch", Root.InputHitTest(snow.TranslatePoint(new Point(400, 60), Root)) != snow);
                Is("Klick öffnet", snow.OpenGift(snow.GiftMiddle(1)));
            }),
            ("ruhig3-konfetti", () => { Is("Konfetti fliegt", snow.Bits > 0 && !Picture().SequenceEqual(still)); Is("es schneit beim Konfetti nicht", SkyIsEmpty()); }),
            ("ruhig4", () => { }),
            ("ruhig5", () => { }),
            ("ruhig6-wieder-still", () =>
            {
                Is("Konfetti ist weg", snow.Bits == 0);
                Is("danach wieder dasselbe Bild", Picture().SequenceEqual(still));
                Is("Geschenk geht nochmal auf", snow.OpenGift(snow.GiftMiddle(1)));
                Date(2027, 1, 1, 2);
            }),
            ("ruhig7", () => { }),
            ("ruhig8", () => { }),
            ("ruhig9-silvester", () => { Is("Feuerwerk ist zu sehen", snow.Bits > 0 && !SkyIsEmpty()); Date(2027, 1, 1, 10); }),
            ("ruhig10", () => { }),
            ("ruhig11", () => { }),
            ("ruhig12", () => { }),
            ("ruhig13", () => { }),
            ("ruhig14-vorbei", () =>
            {
                Is("Feuerwerk ist aus", snow.Bits == 0);
                Is("danach wieder dasselbe Bild wie vorher", Picture().SequenceEqual(still));
                Date(2027, 1, 7);
            }),
            ("ruhig15-januar", () =>
            {
                Is("ab 7. Januar keine Szene", !snow.IsVisible);
                string want = "Windows-Animationen: " + (SystemParameters.ClientAreaAnimation ? "an" : "aus");
                Is("Fehlerbericht nennt die Windows-Animationen", DiagnosticReport.Build(_engine, _settings, forPublic: true).Contains(want));
            }),
        };
    }
}
#endif
