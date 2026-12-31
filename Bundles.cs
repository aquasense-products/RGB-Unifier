namespace RgbZentrale;

/// <summary>Aussehen eines Bündels in der Vorschau. Neue immer hinten anhängen (Nummern stehen in den Einstellungen).</summary>
public enum BundleLook { Case, Frame }

/// <summary>Mehrere Geräte, die sich wie eins verhalten: ein Effekt, eine Helligkeit, ein Platz im Aufbau (seit 1.12.1).</summary>
public sealed class DeviceBundle
{
    private const string Prefix = "bundle:";

    /// <summary>Steht überall dort, wo sonst eine Geräte-Id steht: Platz, eigener Effekt, Mittelpunkt, Anruf-Wellen, Musik.</summary>
    public string Id { get; set; } = Prefix + Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "";
    public BundleLook Look { get; set; }
    public List<string> Devices { get; set; } = new();

    public static bool Is(string id) => id.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>Unbrauchbares aus fremden oder von Hand geänderten Einstellungen weglassen: jedes Gerät steckt in höchstens einem Bündel.</summary>
    public static void Clean(List<DeviceBundle> bundles)
    {
        var seen = new HashSet<string>();
        foreach (var b in bundles.ToList())
        {
            bool known = b != null && b.Id != null && Is(b.Id) && seen.Add(b.Id);
            if (known) b!.Devices = (b.Devices ?? new()).Where(d => !string.IsNullOrEmpty(d) && !Is(d) && seen.Add(d)).ToList();
            if (!known || b!.Devices.Count < 2) { bundles.Remove(b!); continue; }
            if (string.IsNullOrWhiteSpace(b.Name)) b.Name = Loc.T("Bündel");
            if (!Enum.IsDefined(b.Look)) b.Look = BundleLook.Frame;
        }
    }
}

/// <summary>Wie groß ein Bündel in der Vorschau ist und wo darin seine Geräte sitzen. Einheit wie im Aufbau: Höhe eines Geräts = 1.</summary>
public sealed record BundleShape(bool Case, double W, double H, List<BundleShape.Slot> Slots)
{
    /// <summary>Pieces: wie viele Lüfter oder Riegel dieses Gerät im Gehäuse zeigt; 0 = sein gewöhnliches Symbol.</summary>
    public sealed record Slot(DevicePlace Place, int Pieces);

    public static bool IsPcPart(DeviceKind k) => k is DeviceKind.Fan or DeviceKind.Ram or DeviceKind.Gpu or DeviceKind.Mainboard or DeviceKind.Strip or DeviceKind.Cooler or DeviceKind.Other;

    public static BundleShape Of(BundleLook look, IReadOnlyList<DeviceKind> kinds) =>
        look == BundleLook.Case && kinds.All(IsPcPart) ? InCase(kinds) : InFrame(kinds);

    // ---------- Einfacher Rahmen: Geräte nebeneinander, bei vielen in mehreren Reihen ----------

    private const double Side = 0.16, Top = 0.36, Bottom = 0.1, Between = 0.06, RowMax = 6.2;

    private static double Width(DeviceKind k) => k switch
    {
        DeviceKind.Keyboard or >= DeviceKind.Keyboard100 => 2.6,
        DeviceKind.Gpu or DeviceKind.Strip => 1.85,
        DeviceKind.Ram or DeviceKind.Mousepad or DeviceKind.Monitor or DeviceKind.Speaker or DeviceKind.Gamepad => 1.6,
        DeviceKind.Cooler => 1.25,   // Platz für das Wort darunter
        _ => 1.05,
    };

    private static BundleShape InFrame(IReadOnlyList<DeviceKind> kinds)
    {
        double total = kinds.Sum(k => Width(k) + Between) - Between;
        int rows = Math.Max(1, (int)Math.Ceiling(total / RowMax));
        double goal = total / rows;
        var lines = new List<List<int>> { new() };
        double filled = 0;
        for (int i = 0; i < kinds.Count; i++)
        {
            double w = Width(kinds[i]);
            // neue Reihe, sobald die Mitte des Geräts über das Ziel hinausragt – so werden die Reihen etwa gleich lang
            if (lines[^1].Count > 0 && lines.Count < rows && filled + w / 2 > goal) { lines.Add(new()); filled = 0; }
            lines[^1].Add(i);
            filled += w + Between;
        }
        double Length(List<int> line) => line.Sum(i => Width(kinds[i]) + Between) - Between;
        double inner = lines.Max(Length);
        var slots = new Slot[kinds.Count];
        for (int r = 0; r < lines.Count; r++)
        {
            double x = Side + (inner - Length(lines[r])) / 2;
            foreach (int i in lines[r])
            {
                slots[i] = new(new DevicePlace(x, Top + r, Width(kinds[i]), 1), 0);
                x += Width(kinds[i]) + Between;
            }
        }
        return new(false, inner + 2 * Side, Top + lines.Count + Bottom, slots.ToList());
    }

    // ---------- PC-Gehäuse: jedes Teil an seinem Platz (Maße hier in Hundertsteln) ----------

    public const double CaseW = 300, CaseH = 268;
    public static readonly DevicePlace Board = new(22, 24, 176, 182), Sticks = new(138, 36, 52, 78), Fans = new(214, 23, 66, 183), Shroud = new(10, 211, 280, 38);

    private static BundleShape InCase(IReadOnlyList<DeviceKind> kinds)
    {
        int fans = kinds.Count(k => k == DeviceKind.Fan), rams = kinds.Count(k => k == DeviceKind.Ram), gpus = kinds.Count(k => k == DeviceKind.Gpu), strips = kinds.Count(k => k == DeviceKind.Strip);
        var next = new Dictionary<DeviceKind, int>();
        var slots = new Slot?[kinds.Count];
        for (int i = 0; i < kinds.Count; i++)
        {
            var kind = kinds[i];
            int n = next.GetValueOrDefault(kind);
            next[kind] = n + 1;
            switch (kind)
            {
                case DeviceKind.Mainboard when n == 0: slots[i] = new(Board, 1); break;
                case DeviceKind.Cooler when n == 0: slots[i] = new(new(69, 41, 56, 56), 1); break;
                case DeviceKind.Ram:
                    slots[i] = new(Sticks with { X = Sticks.X + Sticks.W * n / rams, W = Sticks.W / rams }, Math.Max(1, 4 / rams));
                    break;
                case DeviceKind.Gpu:
                    double h = gpus == 1 ? 52 : 60.0 / gpus;
                    slots[i] = new(new(27, 126 + n * h, 183, h - (gpus == 1 ? 0 : 2)), 1);
                    break;
                case DeviceKind.Fan:
                    int cols = fans > 4 ? 2 : 1, rows = fans == 1 ? 3 : (fans + cols - 1) / cols;   // meldet sich nur ein Gerät, steht es für alle Lüfter
                    double size = Math.Min(Fans.W / cols, Fans.H / rows);
                    slots[i] = new(new(Fans.CX - size * cols / 2 + n % cols * size, Fans.CY - size * rows / 2 + n / cols * size, size, fans == 1 ? size * 3 : size), fans == 1 ? 3 : 1);
                    break;
                case DeviceKind.Strip:
                    int above = (strips + 1) / 2, side = n < above ? above : strips - above;   // abwechselnd oben und über der Abdeckung
                    slots[i] = new(new(16 + 268.0 / side * (n < above ? n : n - above), n < above ? 14 : 205, 268.0 / side, 6), 1);
                    break;
            }
        }
        // alles ohne festen Platz (zweite Wasserkühlung, Lichtsteuerung …) steht klein unten auf der Abdeckung
        int rest = slots.Count(s => s == null), at = 0;
        double step = rest == 0 ? 0 : Math.Min(32, 130.0 / rest);
        for (int i = 0; i < slots.Length; i++)
            slots[i] ??= new(new(Shroud.X + 6 + at++ * step, Shroud.CY - Math.Min(28, step) / 2, step, Math.Min(28, step)), 0);
        return new(true, CaseW / 100, CaseH / 100, slots.Select(s => s! with { Place = new(s.Place.X / 100, s.Place.Y / 100, s.Place.W / 100, s.Place.H / 100) }).ToList());
    }
}
