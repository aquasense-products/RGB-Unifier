using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using RGB.NET.Core;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;
using Rect = System.Windows.Rect;
using Shape = System.Windows.Shapes.Shape;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;
using Size = System.Windows.Size;

namespace RgbZentrale;

/// <summary>Geräteart für das Symbol in der Vorschau. Neue immer hinten anhängen (Nummern stehen in den Einstellungen).</summary>
public enum DeviceKind { Keyboard, Mouse, Mousepad, Headset, HeadsetStand, Fan, Ram, Gpu, Mainboard, Strip, Cooler, Speaker, Monitor, Gamepad, Other,
    Keyboard100, Keyboard96, Keyboard80, Keyboard75, Keyboard65, Keyboard60 }

/// <summary>
/// Gezeichnete Geräte für die Vorschau. Jedes Symbol besteht aus einem dunklen Gehäuse und Leuchtflächen;
/// die Leuchtflächen bekommen ihre Farbe jedes Bild vom laufenden Effekt.
/// </summary>
public static partial class DeviceIcons
{
    public static readonly (DeviceKind Kind, string Name)[] Names =
    {
        (DeviceKind.Keyboard100, Loc.T("Tastatur 100 %")), (DeviceKind.Keyboard96, Loc.T("Tastatur 96 %")), (DeviceKind.Keyboard80, Loc.T("Tastatur 80 % (TKL)")),
        (DeviceKind.Keyboard75, Loc.T("Tastatur 75 %")), (DeviceKind.Keyboard65, Loc.T("Tastatur 65 %")), (DeviceKind.Keyboard60, Loc.T("Tastatur 60 %")),
        (DeviceKind.Mouse, Loc.T("Maus")), (DeviceKind.Mousepad, Loc.T("Mauspad")), (DeviceKind.Headset, "Headset"),
        (DeviceKind.HeadsetStand, Loc.T("Headset-Ständer")), (DeviceKind.Fan, Loc.T("Lüfter")), (DeviceKind.Cooler, Loc.T("Wasserkühlung")), (DeviceKind.Ram, Loc.T("Arbeitsspeicher")),
        (DeviceKind.Gpu, Loc.T("Grafikkarte")), (DeviceKind.Mainboard, "Mainboard"), (DeviceKind.Strip, Loc.T("LED-Streifen")), (DeviceKind.Speaker, Loc.T("Lautsprecher")),
        (DeviceKind.Monitor, "Monitor"), (DeviceKind.Gamepad, "Controller"), (DeviceKind.Other, Loc.T("Sonstiges")),
    };

    /// <summary>Art eines Geräts erkennen: erst der Name (genauer), dann der Typ, den der Hersteller meldet.</summary>
    public static DeviceKind Detect(DeviceEntry d)
    {
        if (d.IsKeyboard) return KeyboardSize(d);
        string n = (d.Name + " ").ToLowerInvariant(), t = d.TypeName.ToLowerInvariant();
        bool Has(params string[] words) => words.Any(n.Contains);
        if (Has("st100", "headset stand", "headset-stand", "headsetstand") || t.Contains("headsetstand")) return DeviceKind.HeadsetStand;
        if (Has("mousepad", "mousemat", "mouse mat", "mouse pad", "powerplay", "polaris", "firefly", "goliathus", "qck", "mm700", "mm800") || t.Contains("mousepad")) return DeviceKind.Mousepad;
        if (d.IsHeadset || Has("headset")) return DeviceKind.Headset;
        if (t.StartsWith("mouse")) return DeviceKind.Mouse;
        if (t.Contains("keypad")) return DeviceKind.Keyboard60;
        if (t.Contains("dram") || Has("dimm", "vengeance", "trident", "dominator", " ram ")) return DeviceKind.Ram;
        if (t.Contains("graphics") || Has("geforce", "radeon", "rtx", "gtx ")) return DeviceKind.Gpu;
        if (t.StartsWith("fan (")) return DeviceKind.Fan;   // Lüfter an einer Kraken heißen auch nach ihr
        if (Has("aio", "kraken", "capellix", "ryujin", "ryuo", "pump", "liquid") || t.Contains("cooler")) return DeviceKind.Cooler;
        if (t.Contains("fan") || Has(" fan", "lüfter")) return DeviceKind.Fan;
        if (t.Contains("mainboard")) return DeviceKind.Mainboard;
        if (t.Contains("strip") || t.Contains("matrix") || Has("strip")) return DeviceKind.Strip;
        if (t.Contains("speaker")) return DeviceKind.Speaker;
        if (t.Contains("monitor")) return DeviceKind.Monitor;
        if (t.Contains("gamecontroller")) return DeviceKind.Gamepad;
        return DeviceKind.Other;
    }

    /// <summary>Bauform nach den Tasten, die das Gerät meldet. Ohne einzelne Tasten (nur Zonen): volle Größe.</summary>
    private static DeviceKind KeyboardSize(DeviceEntry d)
    {
        bool Has(LedId key) => d.FindKey(key) >= 0;
        bool wide = Has(LedId.Keyboard_ScrollLock) || Has(LedId.Keyboard_PauseBreak);
        if (Has(LedId.Keyboard_Num5)) return wide || Has(LedId.Keyboard_Insert) ? DeviceKind.Keyboard100 : DeviceKind.Keyboard96;
        if (Has(LedId.Keyboard_F1)) return wide ? DeviceKind.Keyboard80 : DeviceKind.Keyboard75;
        if (Has(LedId.Keyboard_ArrowUp)) return DeviceKind.Keyboard65;
        return Has(LedId.Keyboard_A) ? DeviceKind.Keyboard60 : DeviceKind.Keyboard100;
    }

    /// <summary>Ein fertiges Symbol: Bild, Leuchtflächen und ihre Stelle im Gerät (0…1).</summary>
    public sealed record Icon(FrameworkElement View, List<Shape> Lights, List<(double X, double Y)> Spots);

    public static Icon Create(DeviceKind kind, DeviceEntry? device)
    {
        var a = new Artist();
        switch (kind)
        {
            case DeviceKind.Keyboard: Keyboard(a, device == null ? DeviceKind.Keyboard100 : KeyboardSize(device)); break;
            case DeviceKind.Keyboard100 or DeviceKind.Keyboard96 or DeviceKind.Keyboard80 or DeviceKind.Keyboard75 or DeviceKind.Keyboard65 or DeviceKind.Keyboard60:
                Keyboard(a, kind); break;
            case DeviceKind.Mouse: Mouse(a); break;
            case DeviceKind.Mousepad: Mousepad(a); break;
            case DeviceKind.Headset: Headset(a); break;
            case DeviceKind.HeadsetStand: HeadsetStand(a); break;
            case DeviceKind.Fan: Fan(a); break;
            case DeviceKind.Cooler: Cooler(a); break;
            case DeviceKind.Ram: Ram(a); break;
            case DeviceKind.Gpu: Gpu(a); break;
            case DeviceKind.Mainboard: Mainboard(a); break;
            case DeviceKind.Strip: Strip(a); break;
            case DeviceKind.Speaker: Speaker(a); break;
            case DeviceKind.Monitor: Monitor(a); break;
            case DeviceKind.Gamepad: Gamepad(a); break;
            default: Other(a); break;
        }
        return a.Finish();
    }

    // ======================================================================
    // Zeichenhilfe
    // ======================================================================

    private static readonly Brush BodyFill = Freeze(new LinearGradientBrush(Color.FromRgb(0x2A, 0x2F, 0x3A), Color.FromRgb(0x14, 0x17, 0x1D), 90));
    private static readonly Brush DeepFill = Freeze(new SolidColorBrush(Color.FromRgb(0x0C, 0x0E, 0x12)));
    private static readonly Brush PartFill = Freeze(new LinearGradientBrush(Color.FromRgb(0x3A, 0x40, 0x4D), Color.FromRgb(0x22, 0x26, 0x2F), 90));
    private static readonly Brush Edge = Freeze(new LinearGradientBrush(Color.FromArgb(0x70, 255, 255, 255), Color.FromArgb(0x24, 255, 255, 255), 90));
    private static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }

    private sealed class Artist
    {
        private readonly Canvas _canvas = new();
        private readonly List<Shape> _lights = new();
        private readonly List<Rect> _areas = new();
        public double W = 100, H = 100;

        private Path Add(Geometry g, Brush? fill, Brush? stroke, double thickness)
        {
            var path = new Path { Data = Freeze(g), Fill = fill, Stroke = stroke, StrokeThickness = thickness, IsHitTestVisible = false,
                StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            _canvas.Children.Add(path);
            return path;
        }

        public void Body(Geometry g) => Add(g, BodyFill, Edge, 1.2);
        public void Deep(Geometry g) => Add(g, DeepFill, Edge, 0.8);
        public void Part(Geometry g) => Add(g, PartFill, null, 0);
        public void Line(Geometry g, double thickness) => Add(g, null, PartFill, thickness);
        public void EdgeLine(Geometry g, double thickness = 0.9) => Add(g, null, Edge, thickness);

        public void Light(Geometry g)
        {
            _areas.Add(g.Bounds);
            _lights.Add(Add(g, new SolidColorBrush(Colors.Black), null, 0));
        }

        /// <summary>Leuchtende Linie, in Stücke geteilt, damit ein Effekt daran entlanglaufen kann.</summary>
        public void LightPath(Geometry line, double thickness, int parts, double gap = 0.25, bool round = true)
        {
            var path = PathGeometry.CreateFromGeometry(line);
            var pen = new Pen(Brushes.White, thickness) { StartLineCap = round ? PenLineCap.Round : PenLineCap.Flat, EndLineCap = round ? PenLineCap.Round : PenLineCap.Flat, LineJoin = PenLineJoin.Round };
            for (int i = 0; i < parts; i++)
            {
                var piece = new StreamGeometry();
                using (var ctx = piece.Open())
                {
                    const int steps = 8;
                    for (int s = 0; s <= steps; s++)
                    {
                        double f = (i + gap / 2 + (1 - gap) * s / steps) / parts;
                        path.GetPointAtFractionLength(f, out var pt, out _);
                        if (s == 0) ctx.BeginFigure(pt, false, false); else ctx.LineTo(pt, true, true);
                    }
                }
                Light(piece.GetWidenedPathGeometry(pen));
            }
        }

        public Icon Finish()
        {
            _canvas.Width = W;
            _canvas.Height = H;
            var spots = _areas.Select(r => (Math.Clamp((r.X + r.Width / 2) / W, 0, 1), Math.Clamp((r.Y + r.Height / 2) / H, 0, 1))).ToList();
            return new Icon(new Viewbox { Child = _canvas, Stretch = Stretch.Uniform, IsHitTestVisible = false }, _lights, spots);
        }
    }

    private static Geometry Box(double x, double y, double w, double h, double r) => new RectangleGeometry(new Rect(x, y, w, h), r, r);
    private static Geometry Round(double cx, double cy, double r) => new EllipseGeometry(new Point(cx, cy), r, r);
    private static Geometry Draw(string data) => Geometry.Parse(data);

    // ======================================================================
    // Geräte
    // ======================================================================

    private static void Keyboard(Artist a, DeviceKind size)
    {
        bool full = size == DeviceKind.Keyboard100, tkl = size == DeviceKind.Keyboard80, k96 = size == DeviceKind.Keyboard96;
        bool fRow = size is not (DeviceKind.Keyboard65 or DeviceKind.Keyboard60);
        bool compact = size is DeviceKind.Keyboard96 or DeviceKind.Keyboard75 or DeviceKind.Keyboard65;   // Pfeiltasten direkt am Hauptblock
        double units = full ? 22.5 : tkl ? 18.25 : k96 ? 19 : compact ? 16 : 15, u = 288 / units, top = fRow ? 1.25 : 0;
        a.W = 300;
        a.H = (top + 5) * u + 12;
        a.Body(Box(0.8, 0.8, a.W - 1.6, a.H - 1.6, 9));

        void Key(double x, double y, double w, double h = 1) =>
            a.Light(Box(6 + x * u + u * 0.07, 6 + y * u + u * 0.07, w * u - u * 0.14, h * u - u * 0.14, u * 0.18));
        void Row(double x, double y, params double[] widths) { foreach (double w in widths) { Key(x, y, w); x += w; } }
        static double[] Keys(double first, int count, double last) => Enumerable.Repeat(1.0, count).Prepend(first).Append(last).ToArray();

        if (fRow)
        {
            Key(0, 0, 1);
            for (int i = 0; i < 12; i++) Key(compact ? 1.25 + i + i / 4 * 0.25 : 2 + i + i / 4 * 0.5, 0, 1);
            if (compact) Row(14, 0, Enumerable.Repeat(1.0, k96 ? 5 : 2).ToArray()); else Row(15.25, 0, 1, 1, 1);
        }
        // Hauptblock
        Row(0, top, Keys(1, 12, 2));
        Row(0, top + 1, Keys(1.5, 12, 1.5));
        Row(0, top + 2, Keys(1.75, 11, 2.25));
        Row(0, top + 3, Keys(2.25, 10, compact ? 1.75 : 2.75));
        if (compact)
        {
            Row(0, top + 4, 1.25, 1.25, 1.25, 6.25, 1, 1, 1);
            Key(14, top + 3, 1);
            Row(13, top + 4, 1, 1, 1);
            if (!k96) for (int i = 0; i < 4; i++) Key(15, top + i, 1);
        }
        else Row(0, top + 4, 1.25, 1.25, 1.25, 6.25, 1.25, 1.25, 1.25, 1.25);
        if (full || tkl)
        {
            Row(15.25, top, 1, 1, 1);
            Row(15.25, top + 1, 1, 1, 1);
            Key(16.25, top + 3, 1);
            Row(15.25, top + 4, 1, 1, 1);
        }
        if (full || k96)
        {
            double n = full ? 18.5 : 15;
            Row(n, top, 1, 1, 1, 1);
            Row(n, top + 1, 1, 1, 1);
            Key(n + 3, top + 1, 1, 2);
            Row(n, top + 2, 1, 1, 1);
            Row(n, top + 3, 1, 1, 1);
            Key(n + 3, top + 3, 1, 2);
            if (full) Row(n, top + 4, 2, 1); else Row(n + 1, top + 4, 1, 1);   // bei 96 % sitzt dort der Pfeil nach rechts
        }
    }

    private static void Mouse(Artist a)
    {
        a.W = 64;
        a.Body(Draw("M32,1.5 C49,1.5 57,12 58,30 C59,42 55,48 57,62 C60,84 50,98.5 32,98.5 C14,98.5 4,84 7,62 C9,48 5,42 6,30 C7,12 15,1.5 32,1.5 Z"));
        a.EdgeLine(Draw("M32,2 L32,12 M32,31 L32,42 M8,44 C18,40 46,40 56,44"));
        a.Deep(Box(27, 11, 10, 21, 5));
        a.Light(Box(29, 13.5, 6, 16, 3));
        a.LightPath(Draw("M10.5,24 C9.5,42 13,48 11,62 C9.5,74 12,82 17,88"), 3.4, 4);
        a.LightPath(Draw("M53.5,24 C54.5,42 51,48 53,62 C54.5,74 52,82 47,88"), 3.4, 4);
        a.Light(Draw("M32,62 C37,66 39,70 37,75 C36,79 28,79 27,75 C25,70 27,66 32,62 Z"));
    }

    /// <summary>Großes Mauspad, auf dem die Tastatur liegt; lit = mit leuchtendem Rand.</summary>
    public static Icon DeskMat(bool lit)
    {
        var a = new Artist { W = 238 };
        a.Body(Box(1, 1, 236, 98, 9));
        a.Deep(Box(6, 6, 226, 88, 6));
        if (lit) a.LightPath(Draw("M10,3.6 L228,3.6 Q234.4,3.6 234.4,10 L234.4,90 Q234.4,96.4 228,96.4 L10,96.4 Q3.6,96.4 3.6,90 L3.6,10 Q3.6,3.6 10,3.6"), 2.8, 40, 0.14);
        return a.Finish();
    }

    private static void Mousepad(Artist a)
    {
        a.W = 168;
        a.Body(Box(1, 1, 166, 98, 12));
        a.Deep(Box(9, 9, 150, 82, 7));
        a.LightPath(Draw("M12,5 L156,5 Q163,5 163,12 L163,88 Q163,95 156,95 L12,95 Q5,95 5,88 L5,12 Q5,5 12,5"), 3.6, 26, 0.18);
        // angedeutete Maus auf dem Pad
        a.EdgeLine(Draw("M118,34 C126,34 129,40 129,48 L129,58 C129,68 124,73 118,73 C112,73 107,68 107,58 L107,48 C107,40 110,34 118,34 Z M118,40 L118,48"), 1.3);
    }

    private static void Headset(Artist a)
    {
        a.W = 112;
        a.Line(Draw("M17,56 C13,-6 99,-6 95,56"), 8);
        a.EdgeLine(Draw("M13,56 C9,-11 103,-11 99,56 M21,54 C19,3 93,3 91,54"));
        a.Part(Box(21, 47, 9, 40, 4.5));     // Ohrpolster innen
        a.Part(Box(82, 47, 9, 40, 4.5));
        a.Body(Draw("M22,42 L22,92 C8,93 2,82 2,67 C2,52 8,41 22,42 Z"));
        a.Body(Draw("M90,42 L90,92 C104,93 110,82 110,67 C110,52 104,41 90,42 Z"));
        a.LightPath(Draw("M18,48 C9,49 7,58 7,67 C7,76 9,85 18,86"), 3.2, 5);
        a.LightPath(Draw("M94,48 C103,49 105,58 105,67 C105,76 103,85 94,86"), 3.2, 5);
        a.Light(Round(15.5, 67, 4));
        a.Light(Round(96.5, 67, 4));
        a.Line(Draw("M12,90 C16,99 28,98 42,96"), 2.6);   // Mikrofon
        a.Light(Round(44, 95.6, 2.8));
    }

    /// <summary>Headset-Ständer nach dem Vorbild des Corsair ST100: kantiger Fuß mit umlaufender Lichtleiste, schlanke Säule, Bügel oben.</summary>
    private static void HeadsetStand(Artist a)
    {
        a.W = 108;
        // Säule: leicht verjüngt, vorne eine Kante
        a.Body(Draw("M46,13 L62,13 L65,76 L43,76 Z"));
        a.EdgeLine(Draw("M50.5,16 L49,74 M57.5,16 L59,74"), 0.8);
        // Bügel, auf dem das Headset liegt: gerade Flächen mit abgeschrägten Enden
        a.Body(Draw("M34,2 L74,2 L88,10 L88,19 L82,19 L71,13 L37,13 L26,19 L20,19 L20,10 Z"));
        a.EdgeLine(Draw("M22,11 L35,5.5 L73,5.5 L86,11"), 0.8);
        // Fuß: flache Platte in leichter Perspektive, Ecken abgeschrägt
        a.Body(Draw("M23,71 L85,71 L106,90 L106,95 L102,98.8 L6,98.8 L2,95 L2,90 Z"));
        a.EdgeLine(Draw("M26,75 L82,75 L95,87.5 L13,87.5 Z"), 0.7);
        // Lichtleiste rund um den Fuß und Logo vorne
        a.LightPath(Draw("M21.5,75 L6,89.5"), 3.2, 2, 0.12, round: false);
        a.LightPath(Draw("M6.5,94.4 L101.5,94.4"), 3.2, 7, 0.12, round: false);
        a.LightPath(Draw("M102,89.5 L86.5,75"), 3.2, 2, 0.12, round: false);
        a.Light(Draw("M48,85.5 L54,78 L60,85.5 L54,83.5 Z"));
    }

    private static void Fan(Artist a)
    {
        a.Body(Box(1, 1, 98, 98, 13));
        a.Deep(Round(50, 50, 45));
        a.LightPath(new EllipseGeometry(new Point(50, 50), 41, 41), 4.4, 16, 0.2);
        for (int i = 0; i < 7; i++)
        {
            var blade = Draw("M46,40 C40,28 42,18 52,14 C62,13 68,17 70,21 C62,24 56,30 56,41 Z").Clone();
            blade.Transform = new RotateTransform(i * 360.0 / 7, 50, 50);
            a.Light(blade.GetFlattenedPathGeometry());
        }
        a.Body(Round(50, 50, 12));
        foreach (var (x, y) in new[] { (9, 9), (91, 9), (9, 91), (91, 91) }) a.Deep(Round(x, y, 2.8));
    }

    private static void Cooler(Artist a)
    {
        a.W = 128;
        a.Line(Draw("M84,34 C104,30 112,18 126,16"), 8);
        a.Line(Draw("M84,64 C106,64 112,48 126,46"), 8);
        a.EdgeLine(Draw("M84,30 C102,27 110,15 126,12 M84,68 C108,68 114,52 126,50"), 0.8);
        a.Body(Round(49, 50, 47));
        a.LightPath(new EllipseGeometry(new Point(49, 50), 40, 40), 5, 16, 0.18);
        a.Deep(Round(49, 50, 31));
        a.LightPath(new EllipseGeometry(new Point(49, 50), 18, 18), 3.4, 6, 0.4);
        a.Light(Round(49, 50, 6));
    }

    private static void Ram(Artist a)
    {
        a.W = 176;
        for (int k = 0; k < 2; k++)
        {
            double y = 3 + k * 50;
            a.Body(Draw(FormattableString.Invariant($"M4,{y + 10} L172,{y + 10} L172,{y + 38} L4,{y + 38} Z")));
            for (int i = 0; i < 11; i++) a.Light(Draw(FormattableString.Invariant($"M{5 + i * 15.2},{y + 9} L{8 + i * 15.2},{y} L{19.4 + i * 15.2},{y} L{18.4 + i * 15.2},{y + 9} Z")));   // Lichtleiste oben
            for (int i = 0; i < 4; i++) a.EdgeLine(Draw(FormattableString.Invariant($"M{18 + i * 38},{y + 32} L{30 + i * 38},{y + 16} M{26 + i * 38},{y + 32} L{38 + i * 38},{y + 16}")));   // Kühlkörper
            for (int i = 0; i < 24; i++) if (i != 13) a.Part(Box(8 + i * 6.8, y + 38.6, 4, 5, 0.6));   // Kontakte
        }
    }

    private static void Gpu(Artist a)
    {
        a.W = 196;
        a.H = 92;
        a.Part(Box(1, 2, 6, 88, 1.5));                 // Slotblech
        a.Body(Draw("M8,10 Q8,6 12,6 L182,6 Q194,8 194,20 L194,64 Q194,74 184,74 L12,74 Q8,74 8,70 Z"));
        a.Part(Box(34, 75, 74, 9, 1.5));               // Steckleiste
        foreach (double cx in new[] { 56.0, 140.0 })
        {
            a.Deep(Round(cx, 42, 28));
            a.LightPath(new EllipseGeometry(new Point(cx, 42), 25.5, 25.5), 2.8, 12, 0.22);
            for (int i = 0; i < 9; i++)
            {
                double t = i * 40 * Math.PI / 180;
                a.Line(Draw(FormattableString.Invariant($"M{cx + 8 * Math.Cos(t):0.0},{42 + 8 * Math.Sin(t):0.0} Q{cx + 16 * Math.Cos(t + .25):0.0},{42 + 16 * Math.Sin(t + .25):0.0} {cx + 21 * Math.Cos(t + .7):0.0},{42 + 21 * Math.Sin(t + .7):0.0}")), 3);
            }
            a.Body(Round(cx, 42, 7));
        }
        a.LightPath(Draw("M88,14 L108,34 M88,70 L108,50"), 4, 4);
        a.Light(Box(172, 24, 5, 36, 2.5));
    }

    private static void Mainboard(Artist a)
    {
        a.W = 92;
        a.Body(Box(1, 1, 90, 98, 5));
        a.Part(Box(5, 6, 15, 44, 2.5));
        a.Part(Box(24, 5, 34, 11, 2.5));
        a.Deep(Box(28, 21, 26, 26, 2.5));
        a.EdgeLine(Draw("M33,26 L49,26 L49,42 L33,42 Z"));
        for (int i = 0; i < 4; i++) a.Light(Box(63 + i * 6.4, 8, 3.6, 42, 1.4));     // RAM-Plätze
        for (int i = 0; i < 5; i++) a.Light(Box(9, 9 + i * 8, 7, 5.4, 1.6));           // Kühler an der Seite
        a.Deep(Box(8, 56, 48, 5, 1.5));
        a.Deep(Box(8, 76, 48, 5, 1.5));
        a.Part(Box(62, 58, 23, 24, 4));                                              // Chipsatz
        a.Light(Draw("M67,76 L73.5,63 L80,76 L73.5,72.5 Z"));
        a.LightPath(Draw("M8,92.5 L84,92.5"), 3.2, 8);
    }

    private static void Strip(Artist a)
    {
        a.W = 200;
        a.H = 60;
        // geschwungenes Band mit einzelnen Leuchten
        var band = Draw("M8,40 C50,4 76,4 104,30 C132,56 158,52 192,18");
        a.Line(band, 15);
        a.EdgeLine(Draw("M3,34 C48,-5 80,-3 109,24 C134,48 156,43 186,12 M13,46 C52,13 72,12 99,36 C130,64 162,60 197,24"), 0.9);
        a.LightPath(band, 7, 14, 0.42, round: false);
    }

    private static void Speaker(Artist a)
    {
        a.W = 128;
        foreach (double x in new[] { 2.0, 74.0 })
        {
            a.Body(Box(x, 2, 52, 96, 9));
            a.Deep(Round(x + 26, 26, 11));
            a.Light(Round(x + 26, 26, 4.5));
            a.Deep(Round(x + 26, 65, 20));
            a.LightPath(new EllipseGeometry(new Point(x + 26, 65), 17, 17), 3.4, 10, 0.22);
            a.Body(Round(x + 26, 65, 7));
        }
    }

    private static void Monitor(Artist a)
    {
        a.W = 160;
        a.Part(Draw("M70,78 L90,78 L93,94 L67,94 Z"));
        a.Body(Box(48, 92, 64, 7, 3.5));
        a.Body(Box(1, 1, 158, 80, 7));
        a.Deep(Box(9, 9, 142, 64, 3));
        a.LightPath(Draw("M8,5 L152,5 Q155,5 155,8 L155,74 Q155,77 152,77 L8,77 Q5,77 5,74 L5,8 Q5,5 8,5"), 3, 24, 0.18);
    }

    private static void Gamepad(Artist a)
    {
        a.W = 146;
        a.Body(Draw("M36,12 C48,8 56,14 73,14 C90,14 98,8 110,12 C128,17 140,56 143,78 C144,96 128,100 119,88 C111,77 106,70 96,70 L50,70 C40,70 35,77 27,88 C18,100 2,96 3,78 C6,56 18,17 36,12 Z"));
        a.LightPath(Draw("M54,19 C62,22 84,22 92,19"), 3.6, 5);
        a.Part(Draw("M34,28 L41,28 L41,34 L47,34 L47,41 L41,41 L41,47 L34,47 L34,41 L28,41 L28,34 L34,34 Z"));
        foreach (var (x, y) in new[] { (108.5, 27.0), (108.5, 48.0), (98.0, 37.5), (119.0, 37.5) }) a.Light(Round(x, y, 4.4));
        foreach (double x in new[] { 55.0, 91.0 }) { a.Deep(Round(x, 56, 10)); a.Body(Round(x, 56, 6.5)); }
        a.LightPath(Draw("M12,62 C9,72 8,80 11,86"), 3.2, 3);
        a.LightPath(Draw("M134,62 C137,72 138,80 135,86"), 3.2, 3);
    }

    private static void Other(Artist a)
    {
        a.W = 130;
        a.H = 90;
        a.Body(Box(1, 1, 128, 88, 13));
        for (int y = 0; y < 3; y++)
            for (int x = 0; x < 5; x++) a.Light(Round(21 + x * 22, 21 + y * 24, 6.5));
    }
}
