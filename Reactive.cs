using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.Wave;
using RGB.NET.Core;

namespace RgbZentrale;

/// <summary>
/// Fotografiert den Hauptbildschirm ca. 25-mal pro Sekunde in ganz klein (64 × 36 Punkte).
/// Daraus holt sich jede LED die Farbe an ihrer Stelle – wie Ambilight.
/// Hinweis: Spiele im exklusiven Vollbild liefern unter Windows manchmal nur Schwarz; randloses Fenster geht immer.
/// </summary>
public sealed class ScreenSampler : IDisposable
{
    private const int W = 64, H = 36;
    private readonly float[] _r = new float[W * H], _g = new float[W * H], _b = new float[W * H];
    private (double R, double G, double B) _avg;
    private volatile bool _running = true;
    private readonly Thread _thread;

    public ScreenSampler()
    {
        _thread = new Thread(Loop) { IsBackground = true, Name = "Bildschirm", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    /// <summary>x, y = 0…1 auf dem Bildschirm. x &lt; 0 = Durchschnittsfarbe des ganzen Bildes.</summary>
    public (double R, double G, double B) Sample(double x, double y)
    {
        if (x < 0) return _avg;
        int px = Math.Clamp((int)(x * W), 0, W - 1), py = Math.Clamp((int)(y * H), 0, H - 1);
        int i = py * W + px;
        return (_r[i], _g[i], _b[i]);
    }

    private void Loop()
    {
        IntPtr screen = GetDC(IntPtr.Zero);
        IntPtr mem = CreateCompatibleDC(screen);
        var bmi = new BITMAPINFO { biSize = 40, biWidth = W, biHeight = -H, biPlanes = 1, biBitCount = 32 };
        IntPtr dib = CreateDIBSection(mem, ref bmi, 0, out IntPtr bits, IntPtr.Zero, 0);
        IntPtr old = SelectObject(mem, dib);
        SetStretchBltMode(mem, 4);   // HALFTONE: mittelt sauber statt Punkte wegzulassen
        SetBrushOrgEx(mem, 0, 0, IntPtr.Zero);
        var pixels = new int[W * H];

        try
        {
            while (_running)
            {
                var start = Stopwatch.GetTimestamp();
                int sw = GetSystemMetrics(0), sh = GetSystemMetrics(1);
                if (StretchBlt(mem, 0, 0, W, H, screen, 0, 0, sw, sh, 0x00CC0020))
                {
                    Marshal.Copy(bits, pixels, 0, pixels.Length);
                    double ar = 0, ag = 0, ab = 0;
                    for (int i = 0; i < pixels.Length; i++)
                    {
                        int p = pixels[i];
                        float b = p & 0xFF, g = (p >> 8) & 0xFF, r = (p >> 16) & 0xFF;
                        Boost(ref r, ref g, ref b, 1.3f);
                        // weich nachziehen, damit es nicht flackert
                        _r[i] += (r - _r[i]) * 0.45f; _g[i] += (g - _g[i]) * 0.45f; _b[i] += (b - _b[i]) * 0.45f;
                        ar += _r[i]; ag += _g[i]; ab += _b[i];
                    }
                    float mr = (float)(ar / pixels.Length), mg = (float)(ag / pixels.Length), mb = (float)(ab / pixels.Length);
                    Boost(ref mr, ref mg, ref mb, 1.6f);   // Durchschnitt wird sonst schnell grau
                    _avg = (mr, mg, mb);
                }
                int waited = (int)Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                Thread.Sleep(Math.Max(5, 40 - waited));
            }
        }
        finally
        {
            SelectObject(mem, old);
            DeleteObject(dib);
            DeleteDC(mem);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    /// <summary>Farben etwas kräftiger machen – LEDs wirken sonst blass.</summary>
    private static void Boost(ref float r, ref float g, ref float b, float amount)
    {
        float gray = (r + g + b) / 3;
        r = Math.Clamp(gray + (r - gray) * amount, 0, 255);
        g = Math.Clamp(gray + (g - gray) * amount, 0, 255);
        b = Math.Clamp(gray + (b - gray) * amount, 0, 255);
    }

    public void Dispose()
    {
        _running = false;
        _thread.Join(500);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public int biSize, biWidth, biHeight;
        public short biPlanes, biBitCount;
        public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
        public int bmiColors;
    }

    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFO bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern int SetStretchBltMode(IntPtr dc, int mode);
    [DllImport("gdi32.dll")] private static extern bool SetBrushOrgEx(IntPtr dc, int x, int y, IntPtr old);
    [DllImport("gdi32.dll")] private static extern bool StretchBlt(IntPtr dest, int dx, int dy, int dw, int dh, IntPtr src, int sx, int sy, int sw, int sh, uint rop);
}

/// <summary>
/// Hört mit, was der PC abspielt (Windows-Loopback, kein Mikrofon), und zerlegt den Klang in 16 Frequenzbänder.
/// </summary>
public sealed class AudioMeter : IDisposable
{
    private const int FftSize = 1024, Bands = 16;
    private readonly WasapiLoopbackCapture? _capture;
    private readonly float[] _window = new float[FftSize];
    private int _filled;
    private readonly double[] _levels = new double[Bands];
    private double _peak = 1e-4;
    private long _lastData = Stopwatch.GetTimestamp();
    private readonly object _lock = new();
    public string? Error { get; }

    public AudioMeter()
    {
        try
        {
            _capture = new WasapiLoopbackCapture();
            _capture.DataAvailable += OnData;
            _capture.StartRecording();
        }
        catch (Exception ex) { Error = ex.Message; }
    }

    /// <summary>Lautstärke eines Bereichs: x = 0 (Bass) … 1 (Höhen), Ergebnis 0…1.</summary>
    public double Band(double x)
    {
        double f = Math.Clamp(x, 0, 0.999) * (Bands - 1);
        int i = (int)f;
        lock (_lock) return Fade() * (_levels[i] + (_levels[Math.Min(i + 1, Bands - 1)] - _levels[i]) * (f - i));
    }

    public double Bass
    {
        get { lock (_lock) return Fade() * Math.Min(1, (_levels[0] + _levels[1] + _levels[2]) / 2.4); }
    }

    // Kommt nichts mehr an (Stille), langsam ausblenden
    private double Fade()
    {
        double idle = Stopwatch.GetElapsedTime(_lastData).TotalSeconds;
        return idle < 0.15 ? 1 : Math.Exp(-(idle - 0.15) * 4);
    }

    private void OnData(object? sender, WaveInEventArgs e)
    {
        var format = _capture!.WaveFormat;
        if (format.Encoding != WaveFormatEncoding.IeeeFloat || format.BitsPerSample != 32) return;
        int channels = format.Channels;
        int frames = e.BytesRecorded / 4 / channels;
        for (int f = 0; f < frames; f++)
        {
            float sum = 0;
            for (int ch = 0; ch < channels; ch++) sum += BitConverter.ToSingle(e.Buffer, (f * channels + ch) * 4);
            _window[_filled++] = sum / channels;
            if (_filled == FftSize)
            {
                Analyse(format.SampleRate);
                // halb überlappend weitermachen
                Array.Copy(_window, FftSize / 2, _window, 0, FftSize / 2);
                _filled = FftSize / 2;
            }
        }
        _lastData = Stopwatch.GetTimestamp();
    }

    private void Analyse(int sampleRate)
    {
        var data = new NAudio.Dsp.Complex[FftSize];
        for (int i = 0; i < FftSize; i++)
        {
            double hann = 0.5 * (1 - Math.Cos(2 * Math.PI * i / (FftSize - 1)));
            data[i].X = (float)(_window[i] * hann);
        }
        NAudio.Dsp.FastFourierTransform.FFT(true, 10, data);   // 2^10 = 1024

        var bands = new double[Bands];
        double lo = 40, hi = 16000;
        for (int b = 0; b < Bands; b++)
        {
            double f0 = lo * Math.Pow(hi / lo, b / (double)Bands), f1 = lo * Math.Pow(hi / lo, (b + 1) / (double)Bands);
            int i0 = Math.Max(1, (int)(f0 * FftSize / sampleRate)), i1 = Math.Max(i0 + 1, (int)(f1 * FftSize / sampleRate));
            double sum = 0;
            for (int i = i0; i < i1 && i < FftSize / 2; i++) sum += Math.Sqrt(data[i].X * data[i].X + data[i].Y * data[i].Y);
            bands[b] = sum / (i1 - i0) * (1 + b * 0.25);   // Höhen sind von Natur aus leiser – etwas anheben
        }

        lock (_lock)
        {
            double max = bands.Max();
            _peak = Math.Max(max, _peak * 0.995);   // automatische Lautstärke-Anpassung
            for (int b = 0; b < Bands; b++)
            {
                double v = Math.Clamp(bands[b] / _peak, 0, 1);
                v = Math.Pow(v, 0.7);
                _levels[b] = v > _levels[b] ? v : _levels[b] * 0.85 + v * 0.15;   // schnell hoch, langsam runter
            }
        }
    }

    public void Dispose()
    {
        try { _capture?.StopRecording(); _capture?.Dispose(); } catch { }
    }
}

/// <summary>Misst alle halbe Sekunde die Prozessor-Auslastung (0…1).</summary>
public sealed class CpuMeter : IDisposable
{
    private readonly Timer _timer;
    private long _idle, _total;
    public double Load { get; private set; }

    public CpuMeter()
    {
        Read(out _idle, out _total);
        _timer = new Timer(_ => Tick(), null, 500, 500);
    }

    private void Tick()
    {
        Read(out long idle, out long total);
        long di = idle - _idle, dt = total - _total;
        _idle = idle; _total = total;
        if (dt > 0) Load += ((1 - di / (double)dt) - Load) * 0.5;
    }

    private static void Read(out long idle, out long total)
    {
        GetSystemTimes(out long i, out long k, out long u);
        idle = i;
        total = k + u;   // Kernel-Zeit enthält die Leerlaufzeit schon
    }

    [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    public void Dispose() => _timer.Dispose();
}

/// <summary>
/// Meldet Tastendrücke an die Tastenbeleuchtung. Läuft nur, solange dieser Effekt aktiv ist.
/// Es wird nur die Position der Taste genutzt, nichts wird gespeichert oder weitergegeben.
/// </summary>
public sealed class KeyHook : IDisposable
{
    private readonly HookProc _proc;   // Verweis halten, sonst räumt .NET den Rückruf weg
    private IntPtr _hook;
    private readonly HashSet<int> _down = new();
    public event Action<int, bool>? KeyDown;   // Scancode, erweiterte Taste

    public KeyHook()
    {
        _proc = Callback;
        _hook = SetWindowsHookEx(13, _proc, GetModuleHandle(null), 0);
    }

    private IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            int msg = wParam.ToInt32();
            int scan = Marshal.ReadInt32(lParam, 4);
            int flags = Marshal.ReadInt32(lParam, 8);
            bool ext = (flags & 1) != 0;
            int key = scan | (ext ? 0x100 : 0);
            if (msg is 0x100 or 0x104)
            {
                if (_down.Add(key)) KeyDown?.Invoke(scan, ext);   // gehaltene Taste nicht wiederholen
            }
            else if (msg is 0x101 or 0x105) _down.Remove(key);
        }
        return CallNextHookEx(_hook, code, wParam, lParam);
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
    }

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll")] private static extern IntPtr GetModuleHandle(string? name);
}

/// <summary>Übersetzt Tasten-Scancodes (Lage auf der Tastatur) in die LED-Namen von RGB.NET.</summary>
public static class KeyMap
{
    private static readonly Dictionary<int, string[]> Map = Build();

    public static IEnumerable<LedId> Find(int scan, bool ext)
    {
        if (!Map.TryGetValue(scan | (ext ? 0x100 : 0), out var names) && !Map.TryGetValue(scan, out names)) yield break;
        foreach (var n in names)
            if (Enum.TryParse<LedId>("Keyboard_" + n, out var id)) yield return id;
    }

    private static Dictionary<int, string[]> Build()
    {
        var m = new Dictionary<int, string[]>();
        void A(int code, params string[] names) => m[code] = names;
        const int E = 0x100;   // erweiterte Taste

        A(0x01, "Escape");
        string[] f = { "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10" };
        for (int i = 0; i < 10; i++) A(0x3B + i, f[i]);
        A(0x57, "F11"); A(0x58, "F12");
        A(0x29, "GraveAccentAndTilde");
        for (int i = 0; i < 9; i++) A(0x02 + i, (i + 1).ToString());
        A(0x0B, "0"); A(0x0C, "MinusAndUnderscore"); A(0x0D, "EqualsAndPlus"); A(0x0E, "Backspace");
        A(0x0F, "Tab");
        string row1 = "QWERTYUIOP";
        for (int i = 0; i < row1.Length; i++) A(0x10 + i, row1[i].ToString());
        A(0x1A, "BracketLeft"); A(0x1B, "BracketRight"); A(0x1C, "Enter"); A(0x1C | E, "NumEnter");
        A(0x2B, "NonUsTilde", "Backslash");
        A(0x3A, "CapsLock");
        string row2 = "ASDFGHJKL";
        for (int i = 0; i < row2.Length; i++) A(0x1E + i, row2[i].ToString());
        A(0x27, "SemicolonAndColon"); A(0x28, "ApostropheAndDoubleQuote");
        A(0x2A, "LeftShift"); A(0x56, "NonUsBackslash");
        string row3 = "ZXCVBNM";
        for (int i = 0; i < row3.Length; i++) A(0x2C + i, row3[i].ToString());
        A(0x33, "CommaAndLessThan"); A(0x34, "PeriodAndBiggerThan"); A(0x35, "SlashAndQuestionMark"); A(0x35 | E, "NumSlash");
        A(0x36, "RightShift");
        A(0x1D, "LeftCtrl"); A(0x1D | E, "RightCtrl");
        A(0x5B | E, "LeftGui"); A(0x5C | E, "RightGui"); A(0x5D | E, "Application");
        A(0x38, "LeftAlt"); A(0x38 | E, "RightAlt");
        A(0x39, "Space");
        A(0x48 | E, "ArrowUp"); A(0x4B | E, "ArrowLeft"); A(0x50 | E, "ArrowDown"); A(0x4D | E, "ArrowRight");
        A(0x52 | E, "Insert"); A(0x47 | E, "Home"); A(0x49 | E, "PageUp"); A(0x53 | E, "Delete"); A(0x4F | E, "End"); A(0x51 | E, "PageDown");
        A(0x37 | E, "PrintScreen"); A(0x46, "ScrollLock"); A(0x45, "NumLock");
        A(0x47, "Num7"); A(0x48, "Num8"); A(0x49, "Num9"); A(0x4B, "Num4"); A(0x4C, "Num5"); A(0x4D, "Num6");
        A(0x4F, "Num1"); A(0x50, "Num2"); A(0x51, "Num3"); A(0x52, "Num0"); A(0x53, "NumPeriodAndDelete");
        A(0x4A, "NumMinus"); A(0x4E, "NumPlus"); A(0x37, "NumAsterisk");
        return m;
    }
}
