namespace RgbZentrale;

/// <summary>Effekte seit 1.7 und das überarbeitete Polarlicht.</summary>
public static partial class Effects
{
    private static double Y(in LedPoint p) => p.Flat ? 0.5 : p.LY;
    private static double Bell(double x, double width) => Math.Exp(-(x / width) * (x / width));
    private static double Smooth(double a, double b, double x)
    {
        double f = Math.Clamp((x - a) / (b - a), 0, 1);
        return f * f * (3 - 2 * f);
    }

    /// <summary>
    /// Polarlicht: zwei Vorhänge mit gewelltem, scharfem Saum. Über dem Saum strahlt es hellgrün, nach oben läuft es
    /// über Türkis in kräftiges Violett und Magenta aus. Feine senkrechte Strahlen wandern im Vorhang, dazwischen bleibt Nachthimmel.
    /// </summary>
    private static (double R, double G, double B) AuroraColor(in LedPoint p, double t)
    {
        double y = Y(p);
        (double R, double G, double B) sum = MixRaw((5, 4, 26), (2, 10, 22), y);
        for (int k = 0; k < 2; k++)
        {
            double x = p.GX * (k == 0 ? 2.6 : 3.7) + k * 17;
            double drift = t * (k == 0 ? 0.10 : -0.07);
            // Faltenwurf: der Vorhang schwingt seitlich, dadurch ballen sich die Strahlen
            double fold = x + 0.55 * Math.Sin(x * 1.3 + t * 0.35) + 0.25 * Math.Sin(x * 3.1 - t * 0.5);
            double edge = 0.80 - 0.18 * k + 0.16 * Math.Sin(fold * 1.1 + t * 0.22);          // Höhe des Saums (1 = unten)
            double above = edge - y;                                                        // > 0: über dem Saum
            double body = above < 0 ? Bell(above, 0.10) : Math.Exp(-above * (k == 0 ? 0.75 : 1.3));

            double rays = 0.45 + 0.55 * Noise(fold * 5.5, t * 0.55, 20 + k * 7);
            double patches = Smooth(0.28, 0.72, Noise(x * 0.75 + drift, t * 0.09, 4 + k * 9)); // helle und dunkle Abschnitte
            double shimmer = 0.88 + 0.12 * Math.Sin(t * 2.1 + fold * 4);
            double light = body * rays * (0.12 + 0.88 * patches) * shimmer * (k == 0 ? 1.25 : 0.85);

            // Farbe nach Höhe über dem Saum; auf flachen Geräten übernimmt das langsames Rauschen
            double h = p.Flat ? Noise(x * 0.9, t * 0.12, 31) : Math.Clamp(above / 0.62, 0, 1);
            h = Math.Clamp(h + 0.22 * (Noise(x * 0.8, t * 0.07, 50 + k) - 0.5), 0, 1);
            // Rot liegt im Violett früh und hoch an: LEDs zeigen sonst nur Blau
            var col = h < 0.30 ? MixRaw((60, 255, 90), (0, 225, 150), h / 0.30)
                    : h < 0.48 ? MixRaw((0, 225, 150), (70, 80, 255), (h - 0.30) / 0.18)
                    : h < 0.68 ? MixRaw((70, 80, 255), (175, 25, 255), (h - 0.48) / 0.20)
                    : MixRaw((175, 25, 255), (235, 20, 215), (h - 0.68) / 0.32);
            sum = Add(sum, Scale(col, light));
        }
        return sum;
    }

    /// <summary>
    /// Gewitter: dunkle Wolken, aus denen einzelne gezackte Blitze einschlagen. Jeder Blitz ist nur etwa eine Taste breit und
    /// schießt von oben nach unten; der Rest bleibt dunkel. Jedes Gerät hat eigene Blitze, damit man sie überall erkennt.
    /// </summary>
    private static (double R, double G, double B) ThunderColor(in LedPoint p, double t)
    {
        double y = Y(p), cloud = Noise(p.GX * 3 + t * 0.12, y * 1.5, t * 0.15);
        (double R, double G, double B) color = MixRaw((2, 3, 14), (20, 22, 62), cloud * cloud);
        int device = p.Device == "" ? 0 : p.Device.GetHashCode() & 0xFFFF;
        // je weniger LEDs ein Gerät hat, desto breiter der Blitz – sonst schlüge er zwischen den LEDs ein
        double width = p.Flat ? Math.Max(0.05, 0.6 / Math.Max(1, p.LedsInDevice)) : Math.Max(0.030, 0.27 / Math.Sqrt(Math.Max(1, p.LedsInDevice)));

        for (int lane = 0; lane < 2; lane++)   // zwei Folgen mit eigenem Takt, dadurch ab und zu zwei Blitze zugleich
        {
            double period = lane == 0 ? 2.3 : 3.7, slot = t / period + Hash(device * 3 + lane * 17);
            int n = (int)Math.Floor(slot), seed = device * 131 + n * 977 + lane * 50021;
            double age = (slot - n) * period - Hash(seed) * (period - 1.3);
            if (age < 0 || age > 1.2) continue;

            double power = StrikePower(age), x0 = 0.12 + 0.76 * Hash(seed + 1);
            double main, branch = 0;
            if (p.Flat) main = Math.Abs(p.LX - x0);
            else
            {
                main = BoltDistance(p, seed, x0, 0, BoltNodes, age / 0.10);
                // ein bis zwei kurze Äste, die schräg nach außen abzweigen
                int branches = 1 + (Hash(seed + 2) > 0.5 ? 1 : 0);
                double near = 9;
                for (int b = 0; b < branches; b++)
                {
                    int from = 1 + b * 2;
                    double side = (Hash(seed + 3) > 0.5 ? 1 : -1) * (b == 0 ? 1 : -1);
                    near = Math.Min(near, BranchDistance(p, seed, x0, from, side, age / 0.10));
                }
                branch = Smooth(width * 1.25, width * 0.6, near) * power * Math.Exp(-age * 2.5) * 0.55;
            }
            double bolt = Smooth(width * 1.25, width * 0.6, main) * power;
            double glow = Bell(main, width * 2.4) * power * 0.25;   // schwacher Schein direkt am Blitz
            color = Add(color, Scale((70d, 80d, 255d), glow));
            color = MixRaw(color, (120, 130, 255), branch);
            color = MixRaw(color, (235, 240, 255), bolt);
        }
        return color;
    }

    /// <summary>Helligkeit eines Blitzes: Einschlag, kurzes Absacken, zweiter Stoß, Nachglühen (höchstens zwei Stöße – kein Stroboskop).</summary>
    private static double StrikePower(double age) =>
        age < 0.20 ? 1 : age < 0.30 ? 0.35 : age < 0.38 ? 1 : Math.Exp(-(age - 0.38) * 5);

    private const int BoltNodes = 6;

    /// <summary>Knickpunkt eines Blitzes: Höhe gleichmäßig von oben nach unten, seitlich im Zickzack.</summary>
    private static (double X, double Y) BoltNode(int seed, double x0, int i)
    {
        double zig = (i % 2 == 0 ? 1 : -1) * (0.025 + 0.05 * Hash(seed + 20 + i)), lean = (Hash(seed + 4) - 0.5) * 0.3;
        double f = i / (double)BoltNodes;
        return (x0 + zig + lean * f, -0.05 + 1.1 * f);
    }

    /// <summary>Abstand zum Hauptblitz (Einheit: Gerätebreite), soweit er schon herabgeschossen ist (front: 0 = oben, 1 = unten).</summary>
    private static double BoltDistance(in LedPoint p, int seed, double x0, int from, int to, double front)
    {
        double best = 9;
        var a = BoltNode(seed, x0, from);
        for (int i = from + 1; i <= to; i++)
        {
            var b = BoltNode(seed, x0, i);
            if (a.Y <= front) best = Math.Min(best, SegmentDistance(p, a, b));
            a = b;
        }
        return best;
    }

    private static double BranchDistance(in LedPoint p, int seed, double x0, int from, double side, double front)
    {
        var a = BoltNode(seed, x0, from);
        var b = (X: a.X + side * (0.07 + 0.04 * Hash(seed + 40 + from)), Y: a.Y + 0.17);
        var c = (X: b.X + side * (0.03 + 0.06 * Hash(seed + 50 + from)), Y: b.Y + 0.20);
        return a.Y > front ? 9 : b.Y > front ? SegmentDistance(p, a, b) : Math.Min(SegmentDistance(p, a, b), SegmentDistance(p, b, c));
    }

    private static double SegmentDistance(in LedPoint p, (double X, double Y) a, (double X, double Y) b)
    {
        double asp = p.OwnAspect > 0 ? p.OwnAspect : 0.33;
        double dx = b.X - a.X, dy = (b.Y - a.Y) * asp, px = p.LX - a.X, py = (p.LY - a.Y) * asp;
        double f = Math.Clamp((px * dx + py * dy) / Math.Max(1e-9, dx * dx + dy * dy), 0, 1);
        px -= dx * f; py -= dy * f;
        return Math.Sqrt(px * px + py * py);
    }

    /// <summary>
    /// Weihnachten: jede LED ist ein Lämpchen einer warmweißen Lichterkette und glimmt in ihrem eigenen Takt, etwa jedes
    /// dritte heller. Auf jedem Gerät sinkt ab und zu eine kühlweiße Schneeflocke vorbei und lässt die Lämpchen kurz zurücktreten.
    /// </summary>
    private static (double R, double G, double B) ChristmasColor(in LedPoint p, double t)
    {
        double y = Y(p);
        bool bright = Hash(p.Seed * 7 + 5) > 0.62;
        double glow = 0.5 + 0.5 * Math.Sin(t * (0.9 + 0.9 * Hash(p.Seed * 3 + 1)) + Hash(p.Seed * 11 + 2) * Math.Tau);
        double v = bright ? 0.70 + 0.30 * glow : 0.40 + 0.22 * glow;

        int device = p.Seed / 1000;
        double flake = 0;
        for (int k = 0; k < 2; k++)
        {
            double period = 4.2 + 1.7 * k, slot = t / period + Hash(device * 37 + k * 5);
            int n = (int)Math.Floor(slot), seed = device * 131 + n * 977 + k * 50021;
            double fall = (slot - n) * period / 2.4;                       // 0 → 1 in 2,4 s, danach Pause
            if (fall > 1) continue;
            double x = 0.08 + 0.84 * Hash(seed) + 0.03 * Math.Sin(fall * 7 + seed % 7);
            double height = p.Flat ? Bell(fall - 0.5, 0.3) : Bell(y - (fall * 1.5 - 0.25), 0.17);
            flake = Math.Max(flake, Bell(p.LX - x, 0.05) * height);
        }
        flake = Math.Min(1, flake * 1.25);
        return MixRaw((255 * v, 205 * v, 138 * v), (225, 240, 255), flake);
    }

    private static (double R, double G, double B) MoreEffects(in LedPoint p, EffectContext c)
    {
        double t = c.T, y = Y(p);
        var c1 = c.C1; var c2 = c.C2;
        switch (c.Mode)
        {
            case LightMode.Comet:
            {
                double head = Frac(t * 0.28) * 1.7 - 0.1, behind = head - p.GX;
                double tail = behind >= 0 ? Math.Exp(-behind * 5) : Bell(behind, 0.025);
                double core = Bell(behind, 0.03);
                var col = Mix(c1, c2, Math.Clamp(behind * 1.8, 0, 1));   // Schweif läuft in Farbe 2 aus
                return Add(Scale(c2, 0.04), Add(Scale(col, tail), (90 * core, 90 * core, 90 * core)));
            }

            case LightMode.Meteors:
            {
                double light = 0;
                for (int k = 0; k < 7; k++)
                {
                    double period = 1.6 + Hash(k * 11) * 2.2, pos = t / period + Hash(k * 5 + 3);
                    int n = (int)Math.Floor(pos);
                    double f = pos - n;
                    double x0 = Hash(k * 101 + n * 13) * 1.1 - 0.2;            // hier tritt sie oben ein
                    double head = f * 1.6 - 0.15, x = p.GX - x0;               // Weg des Kopfes; Bahn: 0,3 nach rechts je Gerätehöhe
                    double behind = head * 0.3 - x;
                    double streak = behind >= 0 ? Math.Exp(-behind * 11) : Bell(behind, 0.015);
                    double onPath = p.Flat ? 1 : Bell(y - x / 0.3, 0.2);
                    light = Math.Max(light, streak * onPath * Math.Clamp((1 - f) * 4, 0, 1));
                }
                var col = MixRaw((c1.R, c1.G, c1.B), (255, 255, 255), light * light * 0.7);
                return Add((2, 4, 16), Scale(col, light));
            }

            case LightMode.Radar:
            {
                double asp = p.Aspect > 0 ? p.Aspect : 0.33, dx = p.GX - c.CX, dy = (p.GY - c.CY) * asp;
                double angle = Math.Atan2(dy, dx) / (2 * Math.PI), sweep = t * 0.22;
                double behind = Frac(sweep - angle);                          // 0 = Strahl, dann nachleuchtend
                double beam = Math.Exp(-behind * 7);
                // Punkte: einzelne LEDs, die pro Umdrehung neu ausgewürfelt werden
                int turn = (int)Math.Floor(sweep - angle);
                double blip = Hash(p.Seed * 13 + turn * 71) > 0.93 ? Math.Exp(-behind * 2.2) : 0;
                double rings = 0.05 + 0.10 * Math.Pow(0.5 + 0.5 * Math.Cos(Math.Sqrt(dx * dx + dy * dy) * 40), 6);
                return Add(Scale(c1, Math.Min(1, beam + rings)), Scale(c2, blip));
            }

            case LightMode.Tunnel:
            {
                double d = Dist(p, c.CX, c.CY);
                double u = Math.Log(d + 0.04) * 1.5 + t * 0.55;                 // Ringe werden zur Mitte hin enger
                double f = Smooth(0.35, 0.65, 0.5 + 0.5 * Math.Sin(2 * Math.PI * u));
                double depth = 0.15 + 0.85 * Smooth(0, 0.25, d);
                var (r, g, b) = Mix(c2, c1, f);
                return (r * depth, g * depth, b * depth);
            }

            case LightMode.Chase:
            {
                double u = p.GX * 9 - t * 1.4;
                double v = Math.Pow(0.5 + 0.5 * Math.Cos(2 * Math.PI * u), 5);
                bool odd = ((int)Math.Floor(u + 0.5) & 1) != 0;
                return Add(Scale(odd ? c2 : c1, v), Scale(c1, 0.04));
            }

            case LightMode.Matrix:
            {
                int col = (int)(p.GX * 34);
                double light = 0, core = 0;
                for (int k = 0; k < 2; k++)
                {
                    double speed = 0.28 + Hash(col * 3 + 11 + k * 50) * 0.5;
                    double head = Frac(t * speed + Hash(col * 5 + 2 + k * 90)) * 2.6 - 0.2, behind = head - y;
                    if (behind >= 0) light = Math.Max(light, Math.Exp(-behind * 3.2));
                    core = Math.Max(core, Bell(behind, 0.09));
                }
                double flicker = 0.65 + 0.35 * Hash(p.Seed * 17 + (int)Math.Floor(t * 5 + Hash(p.Seed) * 3));   // Zeichen wechseln
                return Add((0, 9, 3), (150 * core, 255 * Math.Max(light * flicker, core), 30 * light + 130 * core));
            }

            case LightMode.Ocean:
            {
                double w1 = Math.Sin(p.GX * 9 - t * 0.8 + 1.6 * Math.Sin(t * 0.21)), w2 = Math.Sin(p.GX * 15 + t * 0.55 + y * 1.5);
                double w3 = Noise(p.GX * 4 - t * 0.25, y * 1.2, t * 0.2) * 2 - 1;
                double h = 0.5 + 0.22 * w1 + 0.14 * w2 + 0.3 * w3;              // Wellenhöhe 0…1
                var water = h < 0.5 ? MixRaw((0, 12, 70), (0, 80, 170), Math.Clamp(h, 0, 1) * 2) : MixRaw((0, 80, 170), (0, 210, 200), Math.Clamp((h - 0.5) * 2, 0, 1));
                double foam = Smooth(0.86, 1.05, h + 0.12 * Noise(p.GX * 20, y * 5, t * 1.2)) * (1 - 0.4 * y);
                return Add(water, (190 * foam, 210 * foam, 190 * foam));
            }

            case LightMode.Lava:
            {
                double asp = p.Aspect > 0 ? p.Aspect : 0.33, field = 0;
                for (int k = 0; k < 7; k++)
                {
                    double bx = Hash(k * 7 + 3) + 0.06 * Math.Sin(t * 0.2 + k * 2);
                    double by = 0.5 + 0.62 * Math.Sin(t * (0.13 + Hash(k * 3) * 0.14) + k * 1.9);
                    double size = 0.055 + Hash(k * 19) * 0.05;
                    double dx = p.GX - bx, dy = (y - by) * Math.Min(asp, 0.4);
                    field += size * size / (dx * dx + dy * dy + 0.0008);
                }
                double blob = Smooth(0.55, 1.25, field);
                var glow = MixRaw((c1.R, c1.G, c1.B), (255, 255, 255), 0.25 * Smooth(1.5, 5, field));
                return Add(Scale(c2, 0.22 * (1 - blob)), Scale(glow, blob));
            }

            case LightMode.Bubbles:
            {
                (double, double, double) sum = (4, 6, 16);
                for (int k = 0; k < 6; k++)
                {
                    double period = 2.6 + Hash(k * 23) * 2, pos = t / period + Hash(k * 41);
                    int n = (int)Math.Floor(pos);
                    double f = pos - n, d = Dist(p, Hash(k * 7 + n * 3), Hash(k * 13 + n * 5)), r = 0.02 + f * 0.13;
                    double ring = Bell(d - r, 0.016) * (f < 0.9 ? 0.4 + 0.6 * f : (1 - f) * 10);
                    double inside = d < r ? 0.10 * (1 - f) : 0;
                    sum = Add(sum, Scale(Hsv(Frac(Hash(k + n * 9) + d * 2.5 + t * 0.05) * 360, 0.55, 1), ring + inside));
                }
                return sum;
            }

            case LightMode.Fireworks:
            {
                (double, double, double) sum = (2, 2, 10);
                for (int k = 0; k < 5; k++)
                {
                    double period = 1.9 + Hash(k * 29) * 1.5, pos = t / period + Hash(k * 3 + 8);
                    int n = (int)Math.Floor(pos);
                    double age = (pos - n) * period;
                    double cx = 0.05 + 0.9 * Hash(k * 7 + n * 17), cy = 0.15 + 0.7 * Hash(k * 5 + n * 23);
                    double d = Dist(p, cx, cy), r = 0.17 * (1 - Math.Exp(-age * 2.6)), fade = Math.Exp(-age * 1.7);
                    double flash = Bell(d, 0.03) * Math.Exp(-age * 9);
                    double ring = Bell(d - r, 0.022 + 0.02 * age) * fade;
                    double sparks = d < r ? fade * 0.8 * (Hash(p.Seed * 3 + (int)(t * 9)) > 0.72 ? 1 : 0) : 0;
                    sum = Add(sum, Add(Scale(Hsv(Hash(k * 31 + n * 7) * 360, 0.9, 1), Math.Max(ring, sparks)), (255 * flash, 240 * flash, 210 * flash)));
                }
                return sum;
            }

            case LightMode.Confetti:
            {
                double pos = t * 0.55 + Hash(p.Seed * 3) * 7;
                int n = (int)Math.Floor(pos);
                double f = pos - n;
                if (Hash(p.Seed * 11 + n * 37) < 0.45) return (3, 3, 6);
                double v = f < 0.08 ? f / 0.08 : Math.Pow(1 - (f - 0.08) / 0.92, 2);
                return Scale(Hsv(Hash(p.Seed * 5 + n * 53) * 360, 0.95, 1), v);
            }

            case LightMode.Snow:
            {
                double light = 0;
                for (int k = 0; k < 2; k++)
                {
                    double sway = 0.012 * Math.Sin(t * 0.7 + y * 3 + k);
                    int col = (int)Math.Floor((p.GX + sway) * (26 + k * 9));
                    double speed = 0.10 + Hash(col * 9 + k * 31) * 0.12, head = Frac(t * speed + Hash(col * 5 + 7 + k * 77)) * 1.8 - 0.2;
                    light = Math.Max(light, Bell(head - y, 0.12) * (k == 0 ? 1 : 0.55));
                }
                double ground = p.Flat ? 0 : 0.16 * Smooth(0.75, 1, y);
                return Add((8, 16, 40), Scale((235d, 243d, 255d), Math.Max(light, ground)));
            }

            case LightMode.Christmas:
                return ChristmasColor(p, t);

            case LightMode.Thunder:
                return ThunderColor(p, t);

            case LightMode.Candle:
            {
                double flame = 0.62 + 0.38 * Noise(p.GX * 2.5, t * 1.5, 3), jitter = 0.9 + 0.1 * Noise(t * 6, p.GX * 5, 8);
                double v = flame * jitter * (p.Flat ? 1 : 0.65 + 0.35 * y);
                return (255 * v, 128 * v * (0.75 + 0.25 * flame), 26 * v * flame);
            }

            case LightMode.Sunset:
            {
                double u = Frac(t * 0.02 + 0.12 * (p.GX - 0.5) + (p.Flat ? 0 : (1 - y) * 0.22));
                (double R, double G, double B)[] sky = { (255, 170, 40), (255, 90, 30), (255, 40, 90), (150, 30, 150), (40, 25, 120), (10, 20, 70), (70, 30, 120), (255, 80, 70) };
                double x = u * sky.Length;
                int i = (int)x % sky.Length;
                return MixRaw(sky[i], sky[(i + 1) % sky.Length], x - Math.Floor(x));
            }

            case LightMode.Neon:
            {
                bool lower = p.Flat ? Frac(p.GX * 2) > 0.5 : y > 0.5;
                double hum = 0.93 + 0.07 * Math.Sin(t * 9);
                double slot = t / 5 + (lower ? 0.5 : 0);
                int n = (int)Math.Floor(slot);
                double f = (slot - n) * 5;
                // alle paar Sekunden ein kurzes Stottern der Röhre
                double stutter = f < 0.9 && Hash(n * 7 + (lower ? 1 : 0)) > 0.4 ? (Noise(f * 7, n, 2) > 0.45 ? 1 : 0.25) : 1;
                double tube = p.Flat ? 1 : 0.35 + 0.65 * Bell(y - (lower ? 0.76 : 0.24), 0.2);
                return Scale(lower ? c2 : c1, hum * stutter * tube);
            }

            case LightMode.Police:
            {
                // 1,3 Wechsel pro Sekunde und weiche Flanken: bei jedem Tempo unter 3 Blitzen je Sekunde
                double f = Frac(t * 0.65);
                bool left = p.GX < 0.5;
                double g = left ? f : Frac(f + 0.5);
                double v = g < 0.5 ? Math.Pow(Math.Sin(Math.PI * g * 2), 0.6) : 0;
                return Add(Scale(left ? c1 : c2, v), Scale(left ? c1 : c2, 0.04));
            }

            case LightMode.BassPulse:
            {
                if (c.Audio == null) return Scale(c2, 0.06);
                double bass = c.Audio.Bass, mid = c.Audio.Band(0.5), d = Dist(p, c.CX, c.CY);
                double r = 0.05 + 0.6 * bass;
                double disc = 1 - Smooth(r - 0.10, r + 0.02, d), rim = Bell(d - r, 0.03) * bass;
                var (cr, cg, cb) = Mix(c1, c2, Math.Clamp(d / 0.6, 0, 1));
                double v = disc * (0.25 + 0.75 * bass);
                return Add(Add(Scale(c2, 0.05 + 0.2 * mid), (cr * v, cg * v, cb * v)), (150 * rim, 150 * rim, 150 * rim));
            }

            case LightMode.Spectrum:
            {
                if (c.Audio == null) return (0, 0, 0);
                double level = c.Audio.Band(p.GX);
                return Scale(Hsv(p.GX * 300, 1, 1), 0.05 + 0.95 * Math.Pow(level, 1.4));
            }

            case LightMode.Heatmap:
            {
                double heat = 0;
                foreach (var k in c.Keys)
                {
                    double age = c.RealTime - k.Time;
                    if (k.Demo || age < 0 || age > KeyPress.HeatSeconds) continue;
                    double cooled = 1 - age / KeyPress.HeatSeconds;
                    if (k.Click is { } spot)
                    {
                        // Klick: heizt nur die Maus, um die gedrückte Taste herum am meisten
                        if (p.Heat != HeatKind.Clicks) continue;
                        double dx = p.LX - spot.X, dy = p.LY - spot.Y;
                        heat += (0.12 + 0.88 * Bell(Math.Sqrt(dx * dx + dy * dy), 0.4)) * cooled * 0.16;
                        continue;
                    }
                    if (p.Heat != HeatKind.Keys) continue;
                    double d = Dist(p, k.GX, k.GY);
                    if (d > 0.12) continue;
                    heat += Bell(d, 0.03) * cooled * 0.42;
                }
                heat = 1 - Math.Exp(-heat * 1.3);
                // Headset, Mauspad, Leisten …: glühen mit, je mehr insgesamt getippt und geklickt wird
                if (p.Heat == HeatKind.Everything) heat = Math.Clamp(c.TotalHeat * (0.85 + 0.3 * Noise(p.LX * 3, p.LY * 3, c.RealTime * 0.3)), 0, 1);
                // Wärmebild-Farben: Nachtblau → Violett → Rot → Gelb
                return heat < 0.3 ? MixRaw((0, 6, 40), (90, 0, 150), heat / 0.3)
                     : heat < 0.6 ? MixRaw((90, 0, 150), (255, 40, 0), (heat - 0.3) / 0.3)
                     : MixRaw((255, 40, 0), (255, 230, 90), (heat - 0.6) / 0.4);
            }
        }
        return (0, 0, 0);
    }
}
