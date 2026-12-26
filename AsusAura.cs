using System.Diagnostics;
using System.Runtime.InteropServices;

namespace RgbZentrale;

/// <summary>
/// ASUS-Geräte über die Aura-Schnittstelle von Armoury Crate (COM "aura.sdk.1", Aura SDK 3.1):
/// Mainboard, angeschlossene ARGB-Lüfter und -Leisten, RAM, Grafikkarte, ASUS-Peripherie.
/// Eigene Anbindung, weil die RGB.NET-ASUS-Bibliothek eine Zusatzdatei braucht, die nicht mitgeliefert wird.
/// Farben werden als 0x00BBGGRR gesetzt; ASUS empfiehlt höchstens ca. alle 60 ms ein Update.
/// </summary>
public sealed class AsusAuraDevice : DeviceEntry
{
    private const double MinApplySeconds = 0.06;

    // Alle Aufrufe an Armoury Crate laufen auf EINEM eigenen STA-Thread (so wie in den ASUS-Beispielen).
    // Vorher kamen sie von wechselnden Hintergrund-Threads und mussten von Windows umgeleitet werden.
    private static System.Windows.Threading.Dispatcher? _sta;
    private static readonly object StaLock = new();
    private int _flushPending;

    private static System.Windows.Threading.Dispatcher Sta
    {
        get
        {
            lock (StaLock)
            {
                if (_sta != null) return _sta;
                var ready = new ManualResetEventSlim();
                var thread = new Thread(() =>
                {
                    _sta = System.Windows.Threading.Dispatcher.CurrentDispatcher;
                    ready.Set();
                    System.Windows.Threading.Dispatcher.Run();
                }) { IsBackground = true, Name = "ASUS Aura" };
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
                ready.Wait();
                return _sta!;
            }
        }
    }

    /// <summary>Verbindet im Hintergrund (auf dem ASUS-Thread). Ergebnis: Geräte, Status und Griff zum Zurückgeben.</summary>
    public static Task<(List<AsusAuraDevice> Found, string Status, object? Sdk)> LoadAsync() =>
        Sta.InvokeAsync(() =>
        {
            var found = TryLoad(out string status, out object? sdk);
            return (found, status, sdk);
        }).Task;

    /// <summary>Läuft Armoury Crate selbst? (Die Beleuchtung braucht zusätzlich seinen Aura-Dienst.)</summary>
    public static bool ArmouryCrateRuns() => Process.GetProcesses().Any(p =>
    {
        using (p) { try { return p.ProcessName.StartsWith("ArmouryCrate", StringComparison.OrdinalIgnoreCase); } catch { return false; } }
    });

    private dynamic _device = null!;
    private dynamic[] _lights = Array.Empty<object>();
    private uint[] _colors = Array.Empty<uint>(), _sent = Array.Empty<uint>();
    private readonly Stopwatch _sinceApply = Stopwatch.StartNew();
    private bool _first = true;
    private int _failures;

    /// <summary>Holt sich die Kontrolle von Armoury Crate und liest alle Aura-Geräte aus.</summary>
    private static List<AsusAuraDevice> TryLoad(out string status, out object? sdkHandle)
    {
        var result = new List<AsusAuraDevice>();
        sdkHandle = null;
        var type = Type.GetTypeFromProgID("aura.sdk.1");
        if (type == null)
        {
            status = Loc.T("nicht gefunden – Armoury Crate (mit Aura/LightingService) installiert?");
            return result;
        }

        // Jeden Schritt messen und protokollieren – Armoury Crate ist je nach Version sehr langsam
        var watch = Stopwatch.StartNew();
        void Step(string what) { SessionLog.Write($"ASUS: {what} nach {watch.Elapsed.TotalSeconds:0.0} s"); }

        Step("Verbindung zu Armoury Crate wird aufgebaut");
        dynamic sdk = Activator.CreateInstance(type)!;
        sdkHandle = sdk;
        Step("Schnittstelle erstellt");
        sdk.SwitchMode();   // Kontrolle übernehmen – Armoury Crate zeigt solange seine eigenen Effekte nicht
        Step("Kontrolle übernommen (SwitchMode)");
        var enumWatch = Stopwatch.StartNew();
        var devList = Items(sdk.Enumerate(0));   // 0 = alle Gerätearten
        Step($"Geräteliste geholt (Enumerate): {devList.Count} Einträge");
        // Manche Armoury-Crate-Versionen melden direkt nach SwitchMode noch nichts – einmal nachfragen
        if (devList.Count == 0)
        {
            Thread.Sleep(5000);
            devList = Items(sdk.Enumerate(0));
            Step($"Geräteliste zweiter Versuch: {devList.Count} Einträge");
        }

        var seen = new Dictionary<string, int>();
        int totalLeds = 0;
        foreach (dynamic dev in devList)
        {
            try
            {
                string name = (string)dev.Name;
                uint devType = (uint)dev.Type;
                int width = 0, height = 0;
                try { width = (int)dev.Width; height = (int)dev.Height; } catch { }

                var lights = new List<dynamic>();
                foreach (dynamic light in Items(dev.Lights)) lights.Add(light);
                Step($"Gerät \"{name}\" (Typ 0x{devType:X8}): {lights.Count} LEDs");
                if (lights.Count == 0) continue;

                // Lage der LEDs: als Raster, wenn das Gerät eins meldet (z. B. Tastatur), sonst als Reihe (Lüfter, Leisten)
                var x = new double[lights.Count];
                var y = new double[lights.Count];
                bool grid = width > 1 && height > 1 && width * height >= lights.Count;
                for (int i = 0; i < lights.Count; i++)
                {
                    if (grid)
                    {
                        x[i] = Math.Clamp((i % width + 0.5) / width, 0, 0.999);
                        y[i] = Math.Clamp((i / width + 0.5) / height, 0, 0.999);
                    }
                    else
                    {
                        x[i] = Math.Clamp((i + 0.5) / lights.Count, 0, 0.999);
                        y[i] = 0.5;
                    }
                }

                string baseId = $"ASUS|{name}";
                seen[baseId] = seen.GetValueOrDefault(baseId) + 1;
                result.Add(new AsusAuraDevice
                {
                    Id = $"{baseId}|{seen[baseId]}",
                    Name = string.IsNullOrWhiteSpace(name) ? "ASUS Aura" : name,
                    Manufacturer = "ASUS",
                    TypeName = $"Aura 0x{devType:X8}{(width > 0 ? $", Raster {width}×{height}" : "")}",
                    PositionSource = grid ? "Raster vom Hersteller" : "Reihenfolge der LEDs (Lüfter/Leiste)",
                    IsKeyboard = (devType & 0xFFFF0000) == 0x00080000,
                    LedX = x,
                    LedY = y,
                    _device = dev,
                    _lights = lights.ToArray(),
                    _colors = new uint[lights.Count],
                    _sent = new uint[lights.Count],
                });
                totalLeds += lights.Count;
            }
            catch (Exception ex) { DiagLog.Add("ASUS-Gerät", ex); }
        }

        Step($"{result.Count} Geräte mit {totalLeds} LEDs ausgelesen");
        status = result.Count > 0
            ? Loc.F($"verbunden ({result.Count} {(result.Count == 1 ? Loc.T("Gerät") : Loc.T("Geräte"))}, {totalLeds} LEDs)")
            : devList.Count == 0
                ? Loc.T("Armoury Crate meldet keine Aura-Geräte – sind sie in Armoury Crate unter „Aura Sync“ zu sehen? Sonst Armoury Crate neu starten oder OpenRGB nutzen")
                : Loc.F($"Armoury Crate meldet {devList.Count} Geräte, aber ohne steuerbare LEDs");
        return result;
    }

    /// <summary>Einträge einer Aura-Liste: erst per Aufzählung, sonst über Count und Index (je nach Armoury-Crate-Version).</summary>
    private static List<dynamic> Items(dynamic collection)
    {
        var list = new List<dynamic>();
        try
        {
            foreach (dynamic item in collection) list.Add(item);
            return list;
        }
        catch (Exception ex) { DiagLog.Add("ASUS-Liste (Aufzählung)", ex); list.Clear(); }

        int count = (int)collection.Count;
        for (int i = 0; i < count; i++)
        {
            try { list.Add(collection[i]); }
            catch { list.Add(collection.Item(i)); }
        }
        return list;
    }

    public override void SetColor(int led, byte r, byte g, byte b) =>
        _colors[led] = (uint)(b << 16 | g << 8 | r);

    public override void Flush()
    {
        if (_failures > 30) return;
        if (_sinceApply.Elapsed.TotalSeconds < MinApplySeconds) return;
        if (Interlocked.Exchange(ref _flushPending, 1) == 1) return;   // letztes Update läuft noch – dieses Bild auslassen
        var colors = (uint[])_colors.Clone();
        Sta.BeginInvoke(() =>
        {
            try { Apply(colors); }
            finally { Volatile.Write(ref _flushPending, 0); }
        });
    }

    private void Apply(uint[] colors)
    {
        if (_sinceApply.Elapsed.TotalSeconds < MinApplySeconds) return;   // ASUS mag nicht öfter als ca. alle 60 ms
        if (!_first && colors.AsSpan().SequenceEqual(_sent)) return;
        try
        {
            for (int i = 0; i < _lights.Length; i++)
            {
                if (!_first && colors[i] == _sent[i]) continue;
                _lights[i].Color = colors[i];
            }
            _device.Apply();
            colors.CopyTo(_sent, 0);
            _first = false;
            _failures = 0;
        }
        catch (Exception ex)
        {
            _failures++;
            DiagLog.Add(Name, ex);
        }
        _sinceApply.Restart();
    }

    /// <summary>Kontrolle an Armoury Crate zurückgeben.</summary>
    public static void Release(object? sdkHandle)
    {
        if (sdkHandle == null || _sta == null) return;
        var op = _sta.InvokeAsync(() =>
        {
            try { ((dynamic)sdkHandle).ReleaseControl(0); } catch { }
            try { Marshal.FinalReleaseComObject(sdkHandle); } catch { }
        });
        op.Wait(TimeSpan.FromSeconds(3));   // beim Beenden nicht ewig auf Armoury Crate warten
    }
}
