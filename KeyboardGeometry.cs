using RGB.NET.Core;

namespace RgbZentrale;

/// <summary>
/// Manche Hersteller-Schnittstellen (z. B. SteelSeries GameSense) sagen nur, WELCHE Tasten es gibt, aber nicht,
/// WO sie liegen – RGB.NET legt die Tasten dann einfach in eine lange Reihe. Dann rechnen wir die Lage
/// aus dem Tastennamen und einer normalen Tastatur (Einheit = eine Taste) selbst aus.
/// </summary>
public static class KeyboardGeometry
{
    private static readonly Dictionary<LedId, (double X, double Y)> Keys = Build();

    /// <summary>true, wenn eine Tastatur keine brauchbaren Positionen geliefert hat (alles in einer Zeile oder auf einem Punkt).</summary>
    public static bool LooksBroken(IReadOnlyList<double> x, IReadOnlyList<double> y)
    {
        if (x.Count < 8) return false;
        double yRange = y.Max() - y.Min();
        double xRange = x.Max() - x.Min();
        return yRange < 0.05 || xRange < 0.05;
    }

    /// <summary>Positionen 0…1 aus dem Tastennamen. Unbekannte LEDs (Logo, Leisten) kommen als Reihe unter die Tastatur.</summary>
    public static (double[] X, double[] Y, int Known) Estimate(IReadOnlyList<LedId> ids)
    {
        var raw = new (double X, double Y)?[ids.Count];
        int known = 0;
        for (int i = 0; i < ids.Count; i++)
            if (Keys.TryGetValue(ids[i], out var p)) { raw[i] = (p.X + 0.5, p.Y + 0.5); known++; }

        double minX = 0, maxX = 22, minY = 0, maxY = 6.5;
        if (known > 0)
        {
            var k = raw.Where(r => r.HasValue).Select(r => r!.Value).ToList();
            minX = k.Min(p => p.X) - 0.5; maxX = k.Max(p => p.X) + 0.5;
            minY = k.Min(p => p.Y) - 0.5; maxY = k.Max(p => p.Y) + 0.5;
        }

        // unbekannte LEDs gleichmäßig in eine Leiste ganz unten
        var unknown = Enumerable.Range(0, ids.Count).Where(i => !raw[i].HasValue).ToList();
        for (int j = 0; j < unknown.Count; j++)
            raw[unknown[j]] = (minX + (maxX - minX) * (j + 0.5) / unknown.Count, maxY + (unknown.Count > 0 ? 0.4 : 0));
        if (unknown.Count > 0) maxY += 0.8;

        var xs = new double[ids.Count];
        var ys = new double[ids.Count];
        for (int i = 0; i < ids.Count; i++)
        {
            xs[i] = Math.Clamp((raw[i]!.Value.X - minX) / Math.Max(1, maxX - minX), 0, 0.999);
            ys[i] = Math.Clamp((raw[i]!.Value.Y - minY) / Math.Max(1, maxY - minY), 0, 0.999);
        }
        return (xs, ys, known);
    }

    private static Dictionary<LedId, (double, double)> Build()
    {
        var m = new Dictionary<LedId, (double, double)>();
        void K(string name, double x, double y)
        {
            if (Enum.TryParse<LedId>("Keyboard_" + name, out var id)) m[id] = (x, y);
        }
        void Row(string names, double startX, double y, double step = 1)
        {
            double x = startX;
            foreach (var n in names.Split(' ', StringSplitOptions.RemoveEmptyEntries)) { K(n, x, y); x += step; }
        }

        // Zeile 0: Esc, F-Tasten, Druck/Rollen/Pause
        K("Escape", 0, 0);
        Row("F1 F2 F3 F4", 2, 0); Row("F5 F6 F7 F8", 6.5, 0); Row("F9 F10 F11 F12", 11, 0);
        Row("PrintScreen ScrollLock PauseBreak", 15.25, 0);

        // Zeile 1: Zahlen
        Row("GraveAccentAndTilde 1 2 3 4 5 6 7 8 9 0 MinusAndUnderscore EqualsAndPlus", 0, 1.5);
        K("Backspace", 13.5, 1.5);
        Row("Insert Home PageUp", 15.25, 1.5);
        Row("NumLock NumSlash NumAsterisk NumMinus", 18.5, 1.5);

        // Zeile 2: Q
        K("Tab", 0.25, 2.5);
        Row("Q W E R T Y U I O P BracketLeft BracketRight", 1.5, 2.5);
        K("Backslash", 13.75, 2.5);
        Row("Delete End PageDown", 15.25, 2.5);
        Row("Num7 Num8 Num9", 18.5, 2.5); K("NumPlus", 21.5, 3);

        // Zeile 3: A
        K("CapsLock", 0.4, 3.5);
        Row("A S D F G H J K L SemicolonAndColon ApostropheAndDoubleQuote NonUsTilde", 1.75, 3.5);
        K("Enter", 13.6, 3.2);
        Row("Num4 Num5 Num6", 18.5, 3.5);

        // Zeile 4: Z
        K("LeftShift", 0.3, 4.5); K("NonUsBackslash", 1.25, 4.5);
        Row("Z X C V B N M CommaAndLessThan PeriodAndBiggerThan SlashAndQuestionMark", 2.25, 4.5);
        K("RightShift", 13.3, 4.5);
        K("ArrowUp", 16.25, 4.5);
        Row("Num1 Num2 Num3", 18.5, 4.5); K("NumEnter", 21.5, 5);

        // Zeile 5: Leertaste
        K("LeftCtrl", 0.5, 5.5); K("LeftGui", 1.75, 5.5); K("LeftAlt", 3, 5.5);
        K("Space", 6.75, 5.5);
        K("RightAlt", 10.5, 5.5); K("RightGui", 11.75, 5.5); K("Application", 12.6, 5.5); K("RightCtrl", 13.75, 5.5);
        Row("ArrowLeft ArrowDown ArrowRight", 15.25, 5.5);
        K("Num0", 19, 5.5); K("NumPeriodAndDelete", 20.5, 5.5);
        return m;
    }
}
