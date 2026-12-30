using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RgbZentrale;

/// <summary>Wann die Weihnachtsszene zu sehen ist: Dezember bis zum 6. Januar, jedes Jahr von allein.</summary>
public static class Season
{
    /// <summary>Uhr der Szene; nur Tests stellen sie um.</summary>
    internal static Func<DateTime> Clock = () => DateTime.Now;

    public static bool IsChristmas(DateTime d) => d.Month == 12 || d.Month == 1 && d.Day <= 6;

    /// <summary>Silvester-Feuerwerk: die ersten zehn Minuten des neuen Jahres.</summary>
    public static bool IsNewYear(DateTime d) => d.Month == 1 && d.Day == 1 && d.Hour == 0 && d.Minute < 10;
}

/// <summary>Der lebendige Teil der Weihnachtsszene: Schneemann, Geschenke zum Anklicken und Silvester-Feuerwerk.</summary>
public sealed partial class Snow
{
    // ======================================================================
    // Schneemann
    // ======================================================================

    private const double SnowmanX = 32;     // Mitte des Schneemanns, vom rechten Rand gemessen
    private const double BuildTime = 3;     // Sekunden für einen Teil
    private int _snowman;                   // 0 = noch keiner, 1 = Bauch, 2 = dazu Brust, 3 = fertig
    private double _dressed;                // Sekunden seit dem Kopf: Arme, Gesicht, Hut und Schal kommen nacheinander

    private static readonly int[] BallSize = { 6, 4, 3 };      // Halbmesser in Kunst-Pixeln
    private static readonly int[] BallRow = { 23, 14, 8 };     // Zeile der Mitte im Bild unten
    private static readonly BitmapSource[] Balls = Enumerable.Range(0, 7).Select(Ball).ToArray();
    private static readonly BitmapSource[] Dress = new[]
    {
        Frame(30, (13, "..........K"), (15, "..........K"), (17, "..........K"), (9, "...H.............H"), (10, "..H.............H.H"), (11, "....H..........H"), (12, ".....H........H")),
        Frame(30, (7, "........K..K"), (8, "......oooo"), (10, "........KKK")),
        Frame(30, (1, "........hhhhh"), (2, "........hhhhh"), (3, "........RRRRR"), (4, "......hhhhhhhhh"), (11, "......RRRRRRRRR"), (12, "............RRr"), (13, "............Rr")),
    };

    private static BitmapSource Ball(int r)
    {
        var rows = new string[2 * r + 1];
        for (int y = -r; y <= r; y++)
        {
            var row = new char[2 * r + 1];
            for (int x = -r; x <= r; x++)
                row[x + r] = x * x + y * y > r * r + r * 0.8 ? '.' : x + y > r * 0.75 ? 'z' : 'W';   // Schatten unten rechts
            rows[y + r] = new string(row);
        }
        return Draw(2 * r + 1, 2 * r + 1, (rows, 0, 0));
    }

    private static BitmapSource Frame(int height, params (int Y, string Row)[] rows) => Draw(21, height, rows.Select(r => (new[] { r.Row }, 0, r.Y)).ToArray());

    /// <summary>Hier hält das Männchen an, um am Schneemann zu bauen (Vorderkante der Schaufel).</summary>
    private double BuildFront => ActualWidth - SnowmanX - 11 * _p;

    private void DrawSnowman(DrawingContext dc)
    {
        double middle = Snap(ActualWidth - SnowmanX), top = Snap(ActualHeight) - 30 * _p;
        for (int i = 0; i < 3; i++)
        {
            int r = i < _snowman ? BallSize[i] : i == _snowman && _walk == Walk.Building ? (int)(BallSize[i] * Math.Min(1, _build / BuildTime) + 0.3) : 0;
            if (r < 1) continue;
            // die Kugel wächst von unten nach oben
            double bottom = top + (BallRow[i] + BallSize[i] + 1) * _p;
            DrawImage(dc, Balls[r], middle - (r + 0.5) * _p, bottom);
        }
        for (int i = 0; i < Dress.Length; i++)
            if (_snowman == 3 && _dressed > 0.6 * (i + 1)) DrawImage(dc, Dress[i], middle - 10.5 * _p, top + 30 * _p);
    }

    // ======================================================================
    // Geschenke
    // ======================================================================

    private const double OpenTime = 1.4;   // so lange fliegt der Deckel

    private sealed class Gift
    {
        public required BitmapSource Lid, Box;
        public required int X, Width, Height;   // in Kunst-Pixeln, X vom Baum aus
        public double Open = -1;                // Sekunden seit dem Klick, -1 = zu
    }

    private readonly Gift[] _gifts = { MakeGift(PurpleGift, 1), MakeGift(BigGift, 16), MakeGift(BlueGift, 26) };

    private static Gift MakeGift(string[] rows, int x)
    {
        int w = rows[0].Length;
        var box = rows.Skip(2).ToArray();
        box[0] = new string('K', w);   // dunkle Öffnung, sonst vom Deckel verdeckt
        return new Gift { X = x, Width = w, Height = rows.Length, Lid = Draw(w, 3, (rows.Take(3).ToArray(), 0, 0)), Box = Draw(w, box.Length, (box, 0, 0)) };
    }

    private Rect GiftPlace(Gift g) => new(Snap(TreeX) + g.X * _p, Snap(ActualHeight - 2) - g.Height * _p, g.Width * _p, g.Height * _p);

    private Gift? GiftAt(Point p) => _gifts.LastOrDefault(g => Rect.Inflate(GiftPlace(g), 2, 2).Contains(p));

    /// <summary>Nur die Geschenke nehmen Klicks an, alles andere geht an die Fläche dahinter.</summary>
    protected override HitTestResult? HitTestCore(PointHitTestParameters hit) =>
        GiftAt(hit.HitPoint) != null ? new PointHitTestResult(this, hit.HitPoint) : null;

    protected override GeometryHitTestResult? HitTestCore(GeometryHitTestParameters hit) => null;

    protected override void OnMouseLeftButtonDown(System.Windows.Input.MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        e.Handled = OpenGift(e.GetPosition(this));
    }

    /// <summary>Geschenk an dieser Stelle öffnen. false = da ist keins, oder es ist gerade offen.</summary>
    internal bool OpenGift(Point p)
    {
        if (GiftAt(p) is not { Open: < 0 } gift) return false;
        gift.Open = 0;
        var place = GiftPlace(gift);
        for (int i = 0; i < 42; i++)
        {
            double angle = (_random.NextDouble() - 0.5) * 1.7, speed = 70 + 110 * _random.NextDouble();
            AddBit(place.X + place.Width * _random.NextDouble(), place.Top + 2 * _p, Math.Sin(angle) * speed + 8, -Math.Cos(angle) * speed,
                Party[_random.Next(Party.Length)], 1.8 + 1.2 * _random.NextDouble(), 150, 1.6);
        }
        return true;
    }

    private void DrawGifts(DrawingContext dc)
    {
        foreach (var g in _gifts)
        {
            var place = GiftPlace(g);
            DrawImage(dc, g.Box, place.X, place.Bottom);
            // der Deckel springt hoch und landet wieder
            double jump = g.Open < 0 ? 0 : Math.Sin(Math.PI * Math.Min(1, g.Open / OpenTime)) * 11 * _p;
            DrawImage(dc, g.Lid, place.X, place.Top + 3 * _p - jump);
        }
    }

    // ======================================================================
    // Konfetti und Feuerwerk: kleine Pixel, die fliegen und verblassen
    // ======================================================================

    private sealed class Bit { public double X, Y, Vx, Vy, Age, Life, Gravity, Drag; public Brush Color = Brushes.White; }
    private sealed class Rocket { public double X, Y, Goal, Trail; public Brush Color = Brushes.White; }

    private static readonly Brush[] Party = new uint[] { 0xFF5C5C, 0xFFD45E, 0x4ADE80, 0x4DA3FF, 0xC084FC, 0xFF8AD8, 0x5EEAD4 }
        .Select(c => (Brush)Frozen(new SolidColorBrush(Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c)))).ToArray();
    private const int MaxBits = 420;

    private readonly List<Bit> _bits = new();
    private readonly List<Rocket> _rockets = new();
    private double _nextRocket;
    private bool _newYear;

    private void AddBit(double x, double y, double vx, double vy, Brush color, double life, double gravity, double drag)
    {
        if (_bits.Count < MaxBits) _bits.Add(new Bit { X = x, Y = y, Vx = vx, Vy = vy, Color = color, Life = life, Gravity = gravity, Drag = drag });
    }

    /// <summary>Ein Geschenk ist offen, Konfetti fliegt, oder es ist Silvester.</summary>
    private bool PartyRunning => _newYear || _rockets.Count > 0 || _bits.Count > 0 || _gifts.Any(g => g.Open >= 0);

    private void MoveParty(double dt)
    {
        if (_snowman == 3) _dressed += dt;
        foreach (var g in _gifts)
            if (g.Open >= 0 && (g.Open += dt) > OpenTime) g.Open = -1;

        if (_newYear && (_nextRocket -= dt) <= 0)
        {
            _nextRocket = 0.35 + 0.75 * _random.NextDouble();
            _rockets.Add(new Rocket { X = ActualWidth * (0.06 + 0.88 * _random.NextDouble()), Y = ActualHeight, Goal = ActualHeight * (0.14 + 0.38 * _random.NextDouble()), Color = Party[_random.Next(Party.Length)] });
        }
        for (int i = _rockets.Count - 1; i >= 0; i--)
        {
            var r = _rockets[i];
            r.Y -= (70 + 1.1 * (r.Y - r.Goal)) * dt;   // wird nach oben langsamer
            if ((r.Trail += dt) > 0.05) { r.Trail = 0; AddBit(r.X, r.Y + 3, (_random.NextDouble() - 0.5) * 8, 14, Party[1], 0.4, 0, 0); }
            if (r.Y > r.Goal) continue;
            _rockets.RemoveAt(i);
            var second = _random.NextDouble() < 0.4 ? Party[_random.Next(Party.Length)] : r.Color;
            for (int k = 0; k < 40; k++)
            {
                double angle = k * Math.Tau / 40, speed = (k % 2 == 0 ? 85 : 50) * (0.9 + 0.2 * _random.NextDouble());
                AddBit(r.X, r.Y, Math.Cos(angle) * speed, Math.Sin(angle) * speed, k % 2 == 0 ? r.Color : second, 1.1 + 0.7 * _random.NextDouble(), 34, 1.9);
            }
        }

        for (int i = _bits.Count - 1; i >= 0; i--)
        {
            var b = _bits[i];
            if ((b.Age += dt) > b.Life || b.Y > ActualHeight) { _bits.RemoveAt(i); continue; }
            double slow = Math.Exp(-b.Drag * dt);
            b.Vx *= slow;
            b.Vy = b.Vy * slow + b.Gravity * dt;
            b.X += b.Vx * dt;
            b.Y += b.Vy * dt;
        }
    }

    private void DrawParty(DrawingContext dc)
    {
        foreach (var r in _rockets) dc.DrawRectangle(r.Color, null, new Rect(Snap(r.X), Snap(r.Y), _p, 2 * _p));
        foreach (var b in _bits)
        {
            double left = 1 - b.Age / b.Life;
            if (left < 0.5) dc.PushOpacity(left * 2);   // erst voll, dann verblassen
            dc.DrawRectangle(b.Color, null, new Rect(Snap(b.X), Snap(b.Y), _p, _p));
            if (left < 0.5) dc.Pop();
        }
    }
}
