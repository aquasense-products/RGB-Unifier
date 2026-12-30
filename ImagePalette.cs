using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RgbZentrale;

/// <summary>Sucht die prägenden Farben eines Bildes heraus und macht sie LED-tauglich (seit 1.12).</summary>
public static class ImagePalette
{
    public const string Filter = "*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp;*.tif;*.tiff";
    private const int Side = 96;             // so klein reicht für Farben, auch ein 50-Megapixel-Foto geht dann schnell
    private const double Similar = 0.16;     // näher beieinander gelten zwei Farben auf LEDs als gleich

    /// <summary>Farben aus einer Bilddatei; wirft, wenn sie kein lesbares Bild ist.</summary>
    public static List<string> FromFile(string file, int max)
    {
        using var stream = File.OpenRead(file);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = Side;
        image.StreamSource = stream;
        image.EndInit();
        // sehr hohe, schmale Bilder auch in der Höhe begrenzen
        BitmapSource small = image.PixelHeight <= Side * 4 ? image : new TransformedBitmap(image, new ScaleTransform(1, Side * 4.0 / image.PixelHeight));
        var bgra = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
        var pixels = new byte[bgra.PixelWidth * bgra.PixelHeight * 4];
        bgra.CopyPixels(new Int32Rect(0, 0, bgra.PixelWidth, bgra.PixelHeight), pixels, bgra.PixelWidth * 4, 0);
        return FromPixels(pixels, max);
    }

    /// <summary>Farben aus einem Bild im Speicher, auch aus einem Hintergrund-Thread; wirft, wenn es kein lesbares Bild ist.</summary>
    public static List<string> FromImage(byte[] file, int max)
    {
        using var stream = new MemoryStream(file);
        using var image = new System.Drawing.Bitmap(stream);
        using var small = new System.Drawing.Bitmap(Side, Side, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = System.Drawing.Graphics.FromImage(small))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
            g.DrawImage(image, 0, 0, Side, Side);
        }
        var pixels = new byte[Side * Side * 4];
        var data = small.LockBits(new System.Drawing.Rectangle(0, 0, Side, Side), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try { System.Runtime.InteropServices.Marshal.Copy(data.Scan0, pixels, 0, pixels.Length); }
        finally { small.UnlockBits(data); }
        return FromPixels(pixels, max);
    }

    /// <summary>Farben aus Bildpunkten (B, G, R, A). Gleiches Bild ergibt immer gleiche Farben; mindestens eine kommt heraus.</summary>
    public static List<string> FromPixels(byte[] bgra, int max)
    {
        // ähnliche Bildpunkte zusammenfassen: 16 Stufen je Farbkanal
        var cells = new Dictionary<int, double[]>();
        for (int i = 0; i + 3 < bgra.Length; i += 4)
        {
            if (bgra[i + 3] < 128) continue;   // durchsichtig
            double b = bgra[i] / 255.0, g = bgra[i + 1] / 255.0, r = bgra[i + 2] / 255.0;
            int key = bgra[i + 2] >> 4 << 8 | bgra[i + 1] >> 4 << 4 | bgra[i] >> 4;
            if (!cells.TryGetValue(key, out var c)) cells[key] = c = new double[4];
            c[0] += r; c[1] += g; c[2] += b; c[3]++;
        }
        // Kräftige Farben zählen mehr als Grau, fast Schwarzes gar nicht: eine LED kann kein Dunkelgrau
        var points = new List<(double R, double G, double B, double W)>();
        foreach (var c in cells.OrderBy(x => x.Key).Select(x => x.Value))
        {
            double r = c[0] / c[3], g = c[1] / c[3], b = c[2] / c[3], light = Math.Max(r, Math.Max(g, b)), chroma = light - Math.Min(r, Math.Min(g, b));
            if (light < 0.12) continue;
            points.Add((r, g, b, c[3] * (0.08 + chroma * chroma * 4)));
        }
        if (points.Count == 0) return new() { "#FFFFFF" };

        double total = points.Sum(p => p.W);
        var found = new List<((double R, double G, double B) Color, double Weight)>();
        foreach (var group in Cluster(points, Math.Max(max * 2, 8)).OrderByDescending(x => x.Weight))
        {
            if (found.Count > 0 && group.Weight < total * 0.015) break;   // nur ein paar Bildpunkte
            var led = ForLed(group.Color);
            if (found.Any(f => Distance(f.Color, led) < Similar)) continue;
            found.Add((led, group.Weight));
            if (found.Count == max) break;
        }
        // nach Farbton sortiert laufen die Übergänge weich; Weiß und Grau ans Ende
        return found.Select(f => f.Color).OrderBy(c => Hue(c) is { } h ? h : 999)
            .Select(c => Settings.ToHex(((byte)Math.Round(c.R * 255), (byte)Math.Round(c.G * 255), (byte)Math.Round(c.B * 255)))).ToList();
    }

    private static List<((double R, double G, double B) Color, double Weight)> Cluster(List<(double R, double G, double B, double W)> points, int count)
    {
        var first = points.MaxBy(p => p.W);
        var centers = new List<(double R, double G, double B)> { (first.R, first.G, first.B) };
        while (centers.Count < Math.Min(count, points.Count))
        {
            var next = points.MaxBy(p => p.W * centers.Min(c => Square(c, (p.R, p.G, p.B))));
            centers.Add((next.R, next.G, next.B));
        }
        var sums = new double[centers.Count][];
        for (int round = 0; round < 12; round++)
        {
            for (int i = 0; i < sums.Length; i++) sums[i] = new double[4];
            foreach (var p in points)
            {
                int best = 0;
                double least = double.MaxValue;
                for (int i = 0; i < centers.Count; i++)
                    if (Square(centers[i], (p.R, p.G, p.B)) is var d && d < least) { least = d; best = i; }
                sums[best][0] += p.R * p.W; sums[best][1] += p.G * p.W; sums[best][2] += p.B * p.W; sums[best][3] += p.W;
            }
            for (int i = 0; i < sums.Length; i++)
                if (sums[i][3] > 0) centers[i] = (sums[i][0] / sums[i][3], sums[i][1] / sums[i][3], sums[i][2] / sums[i][3]);
        }
        return centers.Select((c, i) => (c, sums[i][3])).Where(x => x.Item2 > 0).ToList();
    }

    /// <summary>Hell genug für LEDs, und Farbiges etwas kräftiger; fast Graues wird Weiß.</summary>
    private static (double R, double G, double B) ForLed((double R, double G, double B) c)
    {
        double max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B)), sat = (max - min) / max;
        if (sat < 0.12) return (1, 1, 1);
        double light = Math.Max(max, 0.85), wanted = Math.Min(1, sat * 1.25);
        double Scale(double v) => light * (1 - (max - v) / (max - min) * wanted);
        return (Scale(c.R), Scale(c.G), Scale(c.B));
    }

    private static double? Hue((double R, double G, double B) c)
    {
        double max = Math.Max(c.R, Math.Max(c.G, c.B)), d = max - Math.Min(c.R, Math.Min(c.G, c.B));
        if (d < 0.05) return null;
        double h = max == c.R ? (c.G - c.B) / d : max == c.G ? 2 + (c.B - c.R) / d : 4 + (c.R - c.G) / d;
        return (h * 60 + 360) % 360;
    }

    private static double Square((double R, double G, double B) a, (double R, double G, double B) b) =>
        (a.R - b.R) * (a.R - b.R) + (a.G - b.G) * (a.G - b.G) + (a.B - b.B) * (a.B - b.B);
    private static double Distance((double R, double G, double B) a, (double R, double G, double B) b) => Math.Sqrt(Square(a, b) / 3);
}
