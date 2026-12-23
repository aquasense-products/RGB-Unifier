namespace RgbZentrale;

/// <summary>Woran man erkennt, dass ein anderes Licht läuft. Farbe und Tempo gehören nicht dazu – die sollen beim Ziehen sofort folgen.</summary>
public readonly record struct LookKey(int Stamp, string Name, bool Off, LightMode Mode, string CustomId);

/// <summary>Weicher Übergang eines Geräts: Beim Wechsel wird vom letzten Bild ins neue übergeblendet.</summary>
public sealed class Fader
{
    public const double Seconds = 0.45;

    private LookKey _key;
    private double _start = -99, _f = 1;
    private (double R, double G, double B)[] _from = Array.Empty<(double, double, double)>(), _last = Array.Empty<(double, double, double)>();

    /// <summary>Vor jedem Bild aufrufen. instant = ohne Übergang (Testbild, Sperre).</summary>
    public void Begin(LookKey key, double now, int count, bool instant = false)
    {
        if (_last.Length != count) { _last = new (double, double, double)[count]; _from = new (double, double, double)[count]; }
        if (key != _key)
        {
            _key = key;
            _start = now;
            (_from, _last) = (_last, _from);   // _last wird in diesem Bild komplett neu geschrieben
        }
        if (instant) _start = -99;
        double x = Math.Clamp((now - _start) / Seconds, 0, 1);
        _f = x * x * (3 - 2 * x);
    }

    public (double R, double G, double B) Mix(int i, double r, double g, double b)
    {
        if (_f < 1)
        {
            var a = _from[i];
            r = a.R + (r - a.R) * _f; g = a.G + (g - a.G) * _f; b = a.B + (b - a.B) * _f;
        }
        return _last[i] = (r, g, b);
    }
}
