using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RgbZentrale;

/// <summary>
/// Weihnachten, Pixel Art: unten links ein Baum mit glimmender Lichterkette und Geschenken; ab und zu kommt
/// ein Männchen vorbei, schiebt die Schneedecke nach rechts und baut daraus einen Schneemann.
/// </summary>
public sealed partial class Snow
{
    private const double TreeX = 14;        // Abstand des Baums vom linken Rand
    private const double SceneEnd = 90;     // bis hier stehen Baum und Geschenke, erst danach wird geschoben
    private const double Cleared = 0.8;     // dünner Rest, der nach dem Schieben liegen bleibt
    private const int ManWidth = 11, ShovelReach = 15, ManCanvas = 17;   // in Kunst-Pixeln

    private enum Walk { Waiting, Pushing, Building, Returning }

    private Walk _walk = Walk.Waiting;
    private double _wait = 25;   // Sekunden bis zum ersten Auftritt
    private double _rest, _untilRest = 260;   // Verschnaufpause: Sekunden seit dem Anhalten (0 = läuft), Weg bis zur nächsten
    private double _manX, _load;    // linke Kante des Männchens; geschobener Schnee in Quadratpixeln
    private double _build;          // Sekunden seit Baubeginn am Schneemann
    private double _p = 2, _dpi = 1;    // Größe eines Kunst-Pixels (immer ganze Bildschirm-Pixel) und Skalierung

    // ---------- Bilder ----------

    /// <summary>Eigene Klasse, damit die Farben sicher vor allen Bildern da sind – die Reihenfolge über mehrere Dateien ist nicht festgelegt.</summary>
    private static class Paint
    {
        internal static readonly Dictionary<char, uint> Colors = new()
        {
            ['Y'] = 0xFFFFD45E, ['l'] = 0xFF3FA35B, ['G'] = 0xFF2B7F47, ['d'] = 0xFF1D5C36, ['T'] = 0xFF7A4E2D,
            ['W'] = 0xFFF4F7FB, ['S'] = 0xFFF2C09A, ['s'] = 0xFFCF8F66, ['K'] = 0xFF23262E, ['C'] = 0xFF2F9E5B, ['R'] = 0xFFE23B3B, ['r'] = 0xFFA92530,
            ['N'] = 0xFF4A5E94, ['n'] = 0xFF34436E, ['B'] = 0xFF7D5233, ['e'] = 0xFF573822, ['H'] = 0xFFB9824F, ['M'] = 0xFFB9C4D2, ['z'] = 0xFFC3D5EA, ['h'] = 0xFF5B6785, ['o'] = 0xFFFF8A2A,
            ['b'] = 0xFF3E8BFF, ['v'] = 0xFF2A63C4, ['p'] = 0xFFB565F0, ['q'] = 0xFF8443B8,
        };
    }

    private static readonly string[] Tree =
    {
        "...........Y...........",
        "..........YYY..........",
        "...........Y...........",
        "...........l...........",
        "..........lGd..........",
        ".........lGGGd.........",
        "........lGGGGGd........",
        ".......lGGGGGGGd.......",
        "......llGGGGGGGdd......",
        ".........lGGGd.........",
        "........lGGGGGd........",
        ".......lGGGGGGGd.......",
        "......lGGGGGGGGGd......",
        ".....lGGGGGGGGGGGd.....",
        "....llGGGGGGGGGGGdd....",
        ".......lGGGGGGGd.......",
        "......lGGGGGGGGGd......",
        ".....lGGGGGGGGGGGd.....",
        "....lGGGGGGGGGGGGGd....",
        "...lGGGGGGGGGGGGGGGd...",
        "..lGGGGGGGGGGGGGGGGGd..",
        ".llGGGGGGGGGGGGGGGGGdd.",
        "..........TTT..........",
        "..........TTT..........",
        "..........TTT..........",
    };

    /// <summary>Birnen der Lichterkette, in Bögen über die drei Stufen.</summary>
    private static readonly (int X, int Y)[] Bulbs =
    {
        (8, 7), (11, 8), (14, 6),
        (6, 13), (9, 14), (12, 13), (15, 11),
        (4, 19), (7, 20), (10, 20), (13, 19), (16, 17),
    };

    private static readonly string[] BigGift = { "..YY.YY..", "...YYY...", "RRRRYRRRR", "RRRRYRRRR", "YYYYYYYYY", "RRRRYRRRR", "RRRRYRRRR", "rrrrYrrrr" };
    private static readonly string[] BlueGift = { ".W...W.", "..WWW..", "bbbWbbb", "WWWWWWW", "bbbWbbb", "vvvWvvv" };
    private static readonly string[] PurpleGift = { ".Y...Y.", "..YYY..", "pppYppp", "pppYppp", "YYYYYYY", "pppYppp", "qqqYqqq" };

    private static readonly string[] Head =
    {
        "....WW.....",
        "...CCCC....",
        "..CCCCCC...",
        "..WWWWWWW..",
        "..SSSSKS...",
        "..SSSSSSS..",
    };
    private static readonly string[] HeadUp =   // schaut nach oben
    {
        "...WW......",
        "..CCCC.....",
        ".CCCCCWW...",
        ".WWWWSSKS..",
        "..SSSSSSS..",
        "..SSSSSS...",
    };
    // Schal in zwei Stellungen (flattert)
    private static readonly string[][] Scarf =
    {
        new[] { "..CWCCWCC..", "CCCRRCWR...", "CW.RRCCR..." },
        new[] { ".CCWCCWCC..", "CWCRRCWR...", "...RRCCR..." },
    };
    private static readonly string[] Jacket = { "..RRRRRR...", "..RRRRRR...", "..RRRRRR...", "..RRRRRR...", "..rrrrrr..." };
    private static readonly string[] ArmsAhead = { "..RrRRRRRSS", "..RrrrrrrSS" };   // beide Hände am Stiel

    /// <summary>Ein Schritt in vier Bildern: auseinander, vorbei, andersherum auseinander, vorbei. Das hintere Bein ist dunkler.</summary>
    private static readonly string[][] Steps =
    {
        new[] { "..nnnNNN...", ".nnn..NNN..", ".eee..BBBB." },
        new[] { "...NNNn....", "...NNNne...", "...BBBB...." },
        new[] { "..NNNnnn...", ".NNN..nnn..", ".BBB..eeee." },
        new[] { "...nNNN....", "...nnNNB...", "...eeee...." },
    };
    private static readonly string[] Standing = { "..NNNnnn...", "..NNN.nnn..", "..BBBBeeee." };

    // Verschnaufen: eine Hand hält die Schaufel im Schnee, die andere wischt über die Stirn (0 = Arm hängt noch)
    private static readonly string[] HoldingArm = { ".........SS", "...rrrrrrSS" };
    private static readonly string[][] Wiping =
    {
        Array.Empty<string>(),
        new[] { "........SS.", "........ss.", ".........rr", ".........rr", "........rr.", "......rrr.." },
        new[] { "......SS...", "......ss...", "........rr.", ".........rr", "........rr.", "......rrr.." },
        new[] { "....SS.....", "....ss.....", "......rrr..", "........rr.", "........rr.", "......rrr.." },
    };
    private static readonly int[] WipeOrder = { 0, 0, 0, 1, 2, 3, 2, 1, 2, 3, 2, 1, 0, 0, 0 };
    private const double WipeFrame = 0.24;   // Sekunden je Bild
    private static readonly double RestTime = WipeOrder.Length * WipeFrame;

    private static readonly BitmapSource TreeImage = Draw(23, 25, (Tree, 0, 0));
    // Männchen in Teilen, damit der Körper wippen kann, während die Füße stehen; jeweils nach rechts und gespiegelt nach links
    private static readonly BitmapSource[][] StepImages = Steps.Append(Standing).Select(l => Both((l, 0, 14))).ToArray();
    private static readonly BitmapSource[][] WalkBody = Scarf.Select(c => Both((Head, 0, 0), (c, 0, 6), (Jacket, 0, 9), (ArmsAhead, 0, 10))).ToArray();
    private static readonly BitmapSource[] CheerBody = Both((HeadUp, 0, 0), (Scarf[0], 0, 6), (Jacket, 0, 9), (HoldingArm, 1, 9));
    private static readonly BitmapSource[] FullShovelImage = Both((CarriedShovel(), 0, 0), (new[] { "WWWW", "WWWz" }, 10, 0));
    private static readonly BitmapSource[][] RestBody = Wiping.Select(w => Both((Head, 0, 0), (Scarf[0], 0, 6), (Jacket, 0, 9), (HoldingArm, 1, 9), (w, 0, 3))).ToArray();
    private static readonly BitmapSource[] PushShovelImage = Both((PushShovel(), 0, 0)), CarriedShovelImage = Both((CarriedShovel(), 0, 0)), PlantedShovelImage = Both((PlantedShovel(), 0, 0));

    private static BitmapSource[] Both(params (string[] Rows, int X, int Y)[] parts)
    {
        var right = Draw(ManCanvas, ManCanvas, parts);
        return new[] { right, Mirror(right) };
    }

    private static readonly Brush BulbBrush = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0xE9, 0xB8)));
    private static readonly Brush HaloBrush = Frozen(new RadialGradientBrush(Color.FromArgb(0xB0, 0xFF, 0xCF, 0x7A), Color.FromArgb(0, 0xFF, 0xB8, 0x50)));
    private static readonly Brush HeapBrush = Frozen(new SolidColorBrush(Color.FromRgb(0xEE, 0xF5, 0xFE)));

    private static string[] PushShovel()
    {
        var a = Blank();
        for (int k = 0; k < 5; k++) a[10 + k][9 + k] = 'H';   // Stiel schräg nach unten
        for (int y = 12; y < 17; y++) a[y][14] = 'M';
        a[16][15] = a[16][16] = 'M';
        return a.Select(r => new string(r)).ToArray();
    }

    private static string[] CarriedShovel()
    {
        var a = Blank();
        for (int y = 4; y < 15; y++) a[y][11] = 'H';
        for (int y = 0; y < 4; y++) for (int x = 10; x < 13; x++) a[y][x] = 'M';
        a[10][11] = a[11][11] = 'S';
        return a.Select(r => new string(r)).ToArray();
    }

    private static string[] PlantedShovel()
    {
        var a = Blank();
        for (int y = 5; y < 14; y++) a[y][11] = 'H';
        for (int y = 13; y < 17; y++) for (int x = 10; x < 13; x++) a[y][x] = 'M';
        return a.Select(r => new string(r)).ToArray();
    }

    private static char[][] Blank() => Enumerable.Range(0, 17).Select(_ => new string('.', 17).ToCharArray()).ToArray();

    private static BitmapSource Draw(int width, int height, params (string[] Rows, int X, int Y)[] parts)
    {
        var px = new uint[width * height];
        foreach (var (rows, x0, y0) in parts)
            for (int y = 0; y < rows.Length; y++)
                for (int x = 0; x < rows[y].Length; x++)
                    if (rows[y][x] != '.') px[(y0 + y) * width + x0 + x] = Paint.Colors[rows[y][x]];
        return Frozen(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, px, width * 4));
    }

    private static BitmapSource Mirror(BitmapSource image) => Frozen(new TransformedBitmap(image, new ScaleTransform(-1, 1)));

    // ---------- Ablauf ----------

    private double Snap(double v) => Math.Round(v * _dpi) / _dpi;

    private double PileAt(double x) => _pile[Math.Clamp((int)Math.Round(x / Step), 0, _pile.Length - 1)];

    /// <summary>Ab und zu stehen bleiben – aber nicht hinter dem Baum oder halb über dem Rand.</summary>
    private void TryRest(double way)
    {
        _untilRest -= way;
        if (_untilRest <= 0 && _manX > SceneEnd + 10 && _manX < ActualWidth - 60) _rest = 1e-6;
    }

    /// <summary>An Silvester bleibt es stehen, wo es gut zu sehen ist, und schaut nach oben.</summary>
    private bool Watching => _newYear && (_walk is Walk.Pushing or Walk.Returning) && _manX > SceneEnd + 40;

    private void MoveMan(double dt)
    {
        double hidden = -19 * _p;   // ganz links draußen
        if (_newYear)
        {
            _rest = 0;
            if (_walk == Walk.Waiting) _wait = 0;
            if (Watching) return;
        }
        if (_rest > 0)
        {
            if ((_rest += dt) < RestTime) return;
            _rest = 0;
            _untilRest = 260 + 240 * _random.NextDouble();
        }
        switch (_walk)
        {
            case Walk.Waiting:
                if ((_wait -= dt) > 0) return;
                _manX = hidden;
                _load = 0;
                _walk = Walk.Pushing;
                break;

            case Walk.Pushing:
                _manX += 30 * dt;
                TryRest(30 * dt);
                double front = _manX + ShovelReach * _p;
                int last = Math.Min((int)(front / Step), _pile.Length - 1);
                for (int i = Math.Max((int)(SceneEnd / Step), last - 6); i <= last; i++)
                {
                    if (_pile[i] <= Cleared) continue;
                    _load += (_pile[i] - Cleared) * Step;
                    _pile[i] = Cleared;
                }
                if (_snowman < 3 && front >= BuildFront && _load > 0)
                {
                    _walk = Walk.Building;
                    _build = 0;
                    break;
                }
                // Schneemann fertig: weiter, bis der ganze Haufen über den Rand ist
                if (front > ActualWidth + 6) { _walk = Walk.Returning; _load = 0; }
                break;

            case Walk.Building:
                if ((_build += dt) < BuildTime) break;
                _snowman++;
                _load = 0;
                _walk = Walk.Returning;
                break;

            case Walk.Returning:
                _manX = Math.Min(_manX, ActualWidth) - 42 * dt;   // Fenster kann inzwischen schmaler sein
                TryRest(42 * dt);
                if (_manX < hidden) { _walk = Walk.Waiting; _wait = 60; }
                break;
        }
    }

#if UPDATETEST
    internal void RestartMan() { _walk = Walk.Waiting; _wait = 0; }

    /// <summary>Bildfolge des Männchens: Schieben, Verschnaufen, Zurücklaufen, Verschnaufen – Schneemann bauen, je zwölf Bilder vergrößert untereinander.</summary>
    internal void Filmstrip(string file)
    {
        const int cell = 104, high = 68, zoom = 2, rows = 5;
        MeasurePixels();
        var sheet = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(sheet, BitmapScalingMode.NearestNeighbor);
        using (var dc = sheet.RenderOpen())
        {
            dc.DrawRectangle(Frozen(new SolidColorBrush(Color.FromRgb(0x16, 0x1A, 0x22))), null, new Rect(0, 0, cell * 12 * zoom, high * rows * zoom));
            RestartMan();
            _untilRest = 260;
            for (int row = 0; row < rows; row++)
            {
                Func<bool> ready = row switch
                {
                    0 => () => _walk == Walk.Pushing && _manX > 150,
                    1 => () => _walk == Walk.Pushing && _rest > 0,
                    2 => () => _walk == Walk.Returning && _rest == 0 && _manX < ActualWidth - 60,
                    3 => () => _walk == Walk.Returning && _rest > 0,
                    _ => () => _walk == Walk.Building,
                };
                if (row == 4) _snowman = 0;
                for (int n = 0; n < 60000 && !ready(); n++) Advance(1 / 60.0);
                for (int k = 0; k < 12; k++)
                {
                    if (row == 4 && k % 4 == 0) for (int n = 0; n < 60000 && !ready(); n++) Advance(1 / 60.0);
                    dc.PushClip(new RectangleGeometry(new Rect(k * cell * zoom, row * high * zoom, cell * zoom, high * zoom)));
                    dc.PushTransform(new MatrixTransform(zoom, 0, 0, zoom, (k * cell - Snap(_manX) + 8) * zoom, ((row + 1) * high - ActualHeight - 2) * zoom));
                    OnRender(dc);
                    dc.Pop(); dc.Pop();
                    for (int n = 0; n < (row == 4 ? 55 : row % 2 == 0 ? 6 : 18); n++) Advance(1 / 60.0);
                }
            }
        }
        var image = new RenderTargetBitmap(cell * 12 * zoom, high * rows * zoom, 96, 96, PixelFormats.Pbgra32);
        image.Render(sheet);
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(image) } };
        using var f = System.IO.File.Create(file);
        png.Save(f);
    }
    internal int Snowman => _snowman;
    internal int Bits => _bits.Count;
    internal Point GiftMiddle(int i) { var r = GiftPlace(_gifts[i]); return new Point(r.X + r.Width / 2, r.Y + r.Height / 2); }
    internal void NewYear(bool on) => _newYear = on;
    internal string ManState => $"{_walk} bei {_manX:0}, Haufen {_load:0}{(_rest > 0 ? $", Pause seit {_rest:0.0} s" : "")}";
#endif

    // ---------- Zeichnen ----------

    private void MeasurePixels()
    {
        _dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        _p = Math.Max(1, Math.Round(2 * _dpi)) / _dpi;
    }

    private void DrawImage(DrawingContext dc, BitmapSource image, double x, double bottom) =>
        dc.DrawImage(image, new Rect(Snap(x), Snap(bottom) - image.PixelHeight * _p, image.PixelWidth * _p, image.PixelHeight * _p));

    /// <summary>Männchen hinter Baum und Geschenken; die Schneedecke kommt danach davor.</summary>
    private void DrawScene(DrawingContext dc)
    {
        if (_walk != Walk.Waiting) DrawMan(dc);

        double bottom = Snap(ActualHeight - 2), x0 = Snap(TreeX), top = bottom - TreeImage.PixelHeight * _p;
        DrawImage(dc, TreeImage, x0, bottom);
        DrawHalo(dc, x0 + 11.5 * _p, top + 1.5 * _p, 9 * _p, 0.55 + 0.15 * Math.Sin(_time * 0.8));
        for (int i = 0; i < Bulbs.Length; i++)
        {
            // jede Birne glimmt in ihrem eigenen Takt
            double glow = 0.68 + 0.32 * Math.Sin(_time * (1.1 + 0.13 * (i % 5)) + i * 2.4);
            double x = x0 + Bulbs[i].X * _p, y = top + Bulbs[i].Y * _p;
            DrawHalo(dc, x + _p / 2, y + _p / 2, 3.6 * _p, glow);
            dc.PushOpacity(0.45 + 0.55 * glow);
            dc.DrawRectangle(BulbBrush, null, new Rect(x, y, _p, _p));
            dc.Pop();
        }
        DrawGifts(dc);
        DrawSnowman(dc);
    }

    private void DrawMan(DrawingContext dc)
    {
        bool left = _walk == Walk.Returning;
        int side = left ? 1 : 0;
        double middle = _manX + (left ? ManCanvas - ManWidth / 2.0 : ManWidth / 2.0) * _p;
        // auf dem Schnee gehen, dabei etwas einsinken
        double ground = ActualHeight - PileAt(middle) * 0.6;

        if (Watching)
        {
            // hüpft ab und zu vor Freude
            double hop = Math.Max(0, Math.Sin(_time * 5.2)) * (Math.Sin(_time * 0.9) > 0 ? 3 : 0) * _p;
            DrawImage(dc, PlantedShovelImage[side], _manX, ground);
            if (!left) DrawHeap(dc);
            DrawImage(dc, StepImages[^1][side], _manX, ground - hop);
            DrawImage(dc, CheerBody[side], _manX, ground - hop);
            return;
        }

        if (_walk == Walk.Building)
        {
            // dreimal Schnee aufnehmen und hochheben
            double lift = _build / BuildTime * 3 % 1;
            bool up = lift > 0.45;
            DrawImage(dc, StepImages[^1][side], _manX, ground);
            DrawImage(dc, (up ? lift < 0.8 ? FullShovelImage : CarriedShovelImage : PushShovelImage)[side], _manX, ground);
            DrawImage(dc, WalkBody[up ? 1 : 0][side], _manX, ground + (up ? 0 : _p));
            DrawHeap(dc);
            return;
        }

        if (_rest > 0)
        {
            // außer Atem: Körper hebt und senkt sich weich, die Füße bleiben stehen
            double breath = (0.5 - 0.5 * Math.Cos(_rest * Math.Tau / 0.96)) * _p;
            DrawImage(dc, PlantedShovelImage[side], _manX, ground);
            if (!left) DrawHeap(dc);
            DrawImage(dc, StepImages[^1][side], _manX, ground);
            DrawImage(dc, RestBody[WipeOrder[Math.Min((int)(_rest / WipeFrame), WipeOrder.Length - 1)]][side], _manX, ground + breath);
            return;
        }

        const double stride = 24;   // Weg für einen vollen Schritt mit beiden Beinen
        double phase = _manX / stride - Math.Floor(_manX / stride);
        if (left) phase = 1 - phase;
        int step = Math.Min(3, (int)(phase * 4));
        // Beine auseinander = Körper tiefer, Beine zusammen = höher
        double bob = (0.5 + 0.5 * Math.Cos((phase - 0.125) * 2 * Math.Tau)) * _p;
        DrawImage(dc, StepImages[step][side], _manX, ground);
        // getragen wippt die Schaufel mit, geschoben bleibt sie am Boden
        DrawImage(dc, (left ? CarriedShovelImage : PushShovelImage)[side], _manX, left ? ground + bob : ground);
        DrawImage(dc, WalkBody[(int)(_time / 0.28) & 1][side], _manX, ground + bob);
        if (!left) DrawHeap(dc);
    }

    private static void DrawHalo(DrawingContext dc, double x, double y, double radius, double strength)
    {
        dc.PushOpacity(strength);
        dc.DrawEllipse(HaloBrush, null, new Point(x, y), radius, radius);
        dc.Pop();
    }

    /// <summary>Der Haufen vor der Schaufel, wächst mit dem geschobenen Schnee.</summary>
    private void DrawHeap(DrawingContext dc)
    {
        double load = _walk == Walk.Building ? _load * (1 - _build / BuildTime) : _load;   // der Haufen wandert in den Schneemann
        int high = (int)Math.Min(8, Math.Sqrt(load) * 0.11);   // in Kunst-Pixeln
        if (high < 1) return;
        double left = Snap(_manX) + ShovelReach * _p, ground = Snap(ActualHeight);
        int wide = high * 2 + 1;
        // eine einzige Treppenform – einzelne Rechtecke hätten sichtbare Nähte
        var shape = new StreamGeometry();
        using (var g = shape.Open())
        {
            g.BeginFigure(new Point(left, ground), isFilled: true, isClosed: true);
            for (int k = 0; k < wide; k++)
            {
                double f = (k + 0.5) / wide, y = ground - Math.Max(1, Math.Round(high * Math.Sqrt(1 - f * f))) * _p;
                g.LineTo(new Point(left + k * _p, y), false, false);
                g.LineTo(new Point(left + (k + 1) * _p, y), false, false);
            }
            g.LineTo(new Point(left + wide * _p, ground), false, false);
        }
        shape.Freeze();
        dc.DrawGeometry(HeapBrush, null, shape);
    }
}
