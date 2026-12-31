namespace RgbZentrale;

/// <summary>Platz eines Geräts im Aufbau. Einheit: Höhe eines Geräts (= 1).</summary>
public readonly record struct DevicePlace(double X, double Y, double W, double H)
{
    public double Right => X + W;
    public double Bottom => Y + H;
    public double CX => X + W / 2;
    public double CY => Y + H / 2;
}

/// <summary>
/// Anordnung der Geräte in 2D: links/rechts und oben/unten. Geräte rasten an der nächsten Nachbar-Blase ein,
/// Nachbarn werden in der Vorschau mit einem Faden verbunden. Die Effekte nutzen dieselbe Anordnung.
/// </summary>
public static class DeviceLayout
{
    /// <summary>Abstand zwischen zwei eingerasteten Blasen (Platz für den Faden).</summary>
    public const double Gap = 0.45;

    public static double WidthOf(DeviceEntry d) => d.IsKeyboard ? 3 : 2;

    // ---------- Tastatur auf dem Mauspad ----------

    /// <summary>So weit schaut das Mauspad rund um die Tastatur heraus.</summary>
    public const double PadRim = 0.3;
    private const string PlainPrefix = "pad:";

    /// <summary>Mauspad ohne Licht: kein Gerät, nur in der Vorschau. Jede Tastatur hat höchstens ihr eigenes.</summary>
    public static string PlainPad(string keyboard) => PlainPrefix + keyboard;
    public static bool IsPlainPad(string id) => id.StartsWith(PlainPrefix, StringComparison.Ordinal);

    private static bool Carries(DevicePlace p) => p.H > 1.01;

    /// <summary>
    /// Verbundene Pads um ihre Tastatur herum legen, gelöste wieder klein machen; Nachbarn rücken mit.
    /// Liegt schon alles richtig, ändert sich nichts. Rückgabe: Tastatur → Pad, soweit gerade beide da sind.
    /// </summary>
    public static Dictionary<string, string> ApplyPads(Dictionary<string, DevicePlace> layout, ICollection<string> active, IDictionary<string, string> links)
    {
        var docked = new Dictionary<string, string>();
        foreach (var (kb, pad) in links)
            if (active.Contains(kb) && layout.ContainsKey(kb) && !docked.ContainsValue(pad) && (IsPlainPad(pad) || active.Contains(pad) && layout.ContainsKey(pad)))
                docked[kb] = pad;

        bool changed = false;
        foreach (var id in layout.Keys.Where(id => Carries(layout[id]) && !DeviceBundle.Is(id) && !docked.ContainsValue(id)).ToList())
        {
            changed = true;
            if (!IsPlainPad(id)) { Resize(layout, id, 2, 1); continue; }
            string kb = id[PlainPrefix.Length..];
            Resize(layout, id, 3, 1);
            if (layout.ContainsKey(kb) && !docked.ContainsKey(kb)) layout[kb] = layout[id];
            layout.Remove(id);
        }
        foreach (var (kb, pad) in docked)
        {
            var k = layout[kb];
            if (!layout.TryGetValue(pad, out var p)) p = layout[pad] = k;   // Pad ohne Licht entsteht unter der Tastatur
            if (!Carries(p)) { Resize(layout, pad, k.W + 2 * PadRim, 1 + 2 * PadRim); changed = true; }
            p = layout[pad];
            layout[kb] = k with { X = p.CX - k.W / 2, Y = p.CY - k.H / 2 };
        }
        if (changed) CloseGaps(layout, Roots(active, docked));
        return docked;
    }

    /// <summary>Was für sich allein liegt: alles außer Tastaturen auf einem Pad (für sie zählt das Pad).</summary>
    public static List<string> Roots(IEnumerable<string> active, Dictionary<string, string> docked)
    {
        var result = new List<string>();
        foreach (var id in active)
            if (!docked.TryGetValue(id, out var pad)) result.Add(id);
            else if (IsPlainPad(pad)) result.Add(pad);
        return result;
    }

    /// <summary>Größe ändern: Geräte rechts davon, darüber und darunter rücken mit, damit die Fäden halten.</summary>
    internal static void Resize(Dictionary<string, DevicePlace> layout, string id, double w, double h)
    {
        var old = layout[id];
        double dw = w - old.W, dh = h - old.H;
        foreach (var other in layout.Keys.Where(k => k != id).ToList())
        {
            var o = layout[other];
            if (o.X >= old.Right - 0.01) o = o with { X = o.X + dw };
            if (o.Bottom <= old.Y + 0.01) o = o with { Y = o.Y - dh / 2 };
            else if (o.Y >= old.Bottom - 0.01) o = o with { Y = o.Y + dh / 2 };
            layout[other] = o;
        }
        layout[id] = old with { W = w, H = h, Y = old.Y - dh / 2 };
    }

    /// <summary>Lücke schließen, die eine aufs Pad gelegte Tastatur oder ein gebündeltes Gerät hinterlässt.</summary>
    internal static void CloseGaps(Dictionary<string, DevicePlace> layout, List<string> ids)
    {
        void Close(Func<DevicePlace, double> from, Func<DevicePlace, double> to, Func<DevicePlace, double, DevicePlace> shift)
        {
            double end = double.NaN;
            foreach (var id in ids.Where(layout.ContainsKey).OrderBy(i => from(layout[i])).ToList())
            {
                double start = from(layout[id]), gap = start - end;
                if (gap > Gap + 0.01)   // beim ersten ist end NaN: nie wahr
                    foreach (var other in layout.Keys.Where(k => from(layout[k]) >= start - 0.01).ToList())
                        layout[other] = shift(layout[other], Gap - gap);
                end = double.IsNaN(end) ? to(layout[id]) : Math.Max(end, to(layout[id]));
            }
        }
        Close(p => p.X, p => p.Right, (p, d) => p with { X = p.X + d });
        Close(p => p.Y, p => p.Bottom, (p, d) => p with { Y = p.Y + d });
    }

    /// <summary>So steht ein Platz in den Einstellungen: x, y – bei einem Pad mit Tastatur und einem Bündel auch die Größe.</summary>
    public static double[] Save(DevicePlace p) => Carries(p) ? new[] { p.X, p.Y, p.W, p.H } : new[] { p.X, p.Y };

    /// <summary>Gespeicherte Plätze übernehmen, neue Geräte rechts anhängen.</summary>
    public static Dictionary<string, DevicePlace> Build(IEnumerable<DeviceEntry> devices, IDictionary<string, double[]> saved, IEnumerable<string>? bundles = null)
    {
        var result = new Dictionary<string, DevicePlace>();
        var list = devices.ToList();
        foreach (var d in list)
            if (saved.TryGetValue(d.Id, out var s) && s is { Length: >= 2 } && double.IsFinite(s[0]) && double.IsFinite(s[1]))
                result[d.Id] = Read(s, WidthOf(d));
        foreach (var d in list)   // Pads ohne Licht
            if (saved.TryGetValue(PlainPad(d.Id), out var s) && s is { Length: >= 4 } && s.All(double.IsFinite)) result[PlainPad(d.Id)] = Read(s, 3);
        foreach (var id in bundles ?? Array.Empty<string>())
            if (saved.TryGetValue(id, out var s) && s is { Length: >= 4 } && s.All(double.IsFinite)) result[id] = Read(s, 2);
        foreach (var d in list.Where(d => !result.ContainsKey(d.Id)))
            result[d.Id] = AppendRight(result.Values, WidthOf(d));
        return result;
    }

    private static DevicePlace Read(double[] s, double width) =>
        s.Length >= 4 && s[2] is > 1 and < 30 && s[3] is > 1 and < 30 ? new DevicePlace(s[0], s[1], s[2], s[3]) : new DevicePlace(s[0], s[1], width, 1);

    public static DevicePlace AppendRight(IEnumerable<DevicePlace> existing, double width)
    {
        var all = existing.ToList();
        if (all.Count == 0) return new DevicePlace(0, 0, width, 1);
        var last = all.MaxBy(p => p.Right);
        return new DevicePlace(last.Right + Gap, last.CY - 0.5, width, 1);
    }

    public static bool Overlaps(DevicePlace a, DevicePlace b)
    {
        double pad = Gap * 0.5;
        return a.X < b.Right + pad && b.X < a.Right + pad && a.Y < b.Bottom + pad && b.Y < a.Bottom + pad;
    }

    /// <summary>Losgelassene Blase an den nächsten freien Platz neben einer anderen Blase setzen (rechts, links, oben, unten).</summary>
    public static DevicePlace Snap(DevicePlace moving, IEnumerable<DevicePlace> others)
    {
        var list = others.ToList();
        if (list.Count == 0) return moving with { X = 0, Y = 0 };

        DevicePlace? best = null;
        double bestDist = double.MaxValue;
        foreach (var o in list)
        {
            var candidates = new[]
            {
                moving with { X = o.Right + Gap, Y = o.CY - moving.H / 2 },        // rechts daneben
                moving with { X = o.X - Gap - moving.W, Y = o.CY - moving.H / 2 }, // links daneben
                moving with { X = o.CX - moving.W / 2, Y = o.Bottom + Gap },       // darunter
                moving with { X = o.CX - moving.W / 2, Y = o.Y - Gap - moving.H }, // darüber
            };
            foreach (var c in candidates)
            {
                if (list.Any(x => Overlaps(c, x))) continue;
                double dx = c.CX - moving.CX, dy = c.CY - moving.CY;
                double dist = dx * dx + dy * dy;
                if (dist < bestDist) { bestDist = dist; best = c; }
            }
        }
        return best ?? AppendRight(list, moving.W);
    }

    /// <summary>Überlappende Geräte (z. B. nach dem Wieder-Einschalten) an einen freien Platz setzen.</summary>
    public static void ResolveOverlaps(IList<string> ids, Dictionary<string, DevicePlace> layout)
    {
        var placed = new List<DevicePlace>();
        foreach (var id in ids)
        {
            if (!layout.TryGetValue(id, out var p)) continue;
            if (placed.Any(x => Overlaps(p, x))) layout[id] = p = Snap(p, placed);
            placed.Add(p);
        }
    }

    /// <summary>Alles so verschieben, dass der Aufbau bei (0, 0) beginnt.</summary>
    public static void Normalize(Dictionary<string, DevicePlace> layout)
    {
        if (layout.Count == 0) return;
        double minX = layout.Values.Min(p => p.X), minY = layout.Values.Min(p => p.Y);
        foreach (var id in layout.Keys.ToList())
            layout[id] = layout[id] with { X = Math.Round(layout[id].X - minX, 4), Y = Math.Round(layout[id].Y - minY, 4) };
    }

    public static DevicePlace Bounds(IEnumerable<DevicePlace> places)
    {
        var list = places.ToList();
        if (list.Count == 0) return new DevicePlace(0, 0, 1, 1);
        double x = list.Min(p => p.X), y = list.Min(p => p.Y);
        return new DevicePlace(x, y, Math.Max(0.01, list.Max(p => p.Right) - x), Math.Max(0.01, list.Max(p => p.Bottom) - y));
    }

    /// <summary>Position einer LED (lx/ly im Gerät) im ganzen Aufbau, 0…1 in beide Richtungen.</summary>
    public static (double X, double Y) Global(DevicePlace p, DevicePlace bounds, double lx, double ly) =>
        ((p.X + lx * p.W - bounds.X) / bounds.W, (p.Y + ly * p.H - bounds.Y) / bounds.H);

    /// <summary>Verhältnis Höhe zu Breite des Aufbaus – damit Kreise (Wellen, Ringe) rund bleiben.</summary>
    public static double Aspect(DevicePlace bounds) => bounds.H / bounds.W;

    /// <summary>Fäden zwischen eingerasteten Nachbarn: (x1, y1, x2, y2) in Aufbau-Einheiten.</summary>
    public static List<(double X1, double Y1, double X2, double Y2)> Threads(IList<DevicePlace> places)
    {
        var result = new List<(double, double, double, double)>();
        const double tol = 0.06;
        for (int i = 0; i < places.Count; i++)
        for (int j = 0; j < places.Count; j++)
        {
            if (i == j) continue;
            var a = places[i]; var b = places[j];
            // b rechts neben a
            if (Math.Abs(b.X - (a.Right + Gap)) < tol)
            {
                double top = Math.Max(a.Y, b.Y), bottom = Math.Min(a.Bottom, b.Bottom);
                if (bottom - top > 0.15) result.Add((a.Right, (top + bottom) / 2, b.X, (top + bottom) / 2));
            }
            // b unter a
            if (Math.Abs(b.Y - (a.Bottom + Gap)) < tol)
            {
                double left = Math.Max(a.X, b.X), right = Math.Min(a.Right, b.Right);
                if (right - left > 0.15) result.Add(((left + right) / 2, a.Bottom, (left + right) / 2, b.Y));
            }
        }
        return result;
    }
}
