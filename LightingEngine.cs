using System.Diagnostics;
using System.IO;
using RGB.NET.Core;
using RGB.NET.Devices.CoolerMaster;
using RGB.NET.Devices.Corsair;
using RGB.NET.Devices.Logitech;
using RGB.NET.Devices.Msi;
using RGB.NET.Devices.Novation;
using RGB.NET.Devices.OpenRGB;
using RGB.NET.Devices.Razer;
using RGB.NET.Devices.Wooting;

namespace RgbZentrale;

/// <summary>Verbindungsstand einer Marke für die Anzeige in der App.</summary>
public sealed record BrandStatus(string Brand, bool Connected, string Text);

/// <summary>
/// Verbindet sich mit allen Marken (über deren Hersteller-Software, OpenRGB oder direkt per USB)
/// und berechnet ca. 30-mal pro Sekunde die Farbe jeder einzelnen LED.
/// </summary>
public sealed partial class LightingEngine : IDisposable
{
    private RGBSurface? _surface;
    private readonly List<IRGBDeviceProvider> _providers = new();
    private RoccatKoneAimo? _roccat;
    private Gk61Keyboard? _gk61;
    /// <summary>Angeschlossene GK61 (auch wenn sie noch nicht eingeschaltet ist).</summary>
    public Gk61Keyboard? Gk61 => _gk61;
    /// <summary>Andere Bauart der GK61 ohne Live-Effekte (siehe Gk61Oem.cs).</summary>
    public Gk61Oem? Gk61Oem { get; private set; }
    /// <summary>Funkmaus ISY IGM 5000, ohne Live-Effekte (siehe IsyMouse.cs).</summary>
    public IsyMouse? IsyMouse { get; private set; }
    /// <summary>Vom Nutzer eingeschaltet und geprüft – vor Start() aus den Einstellungen gesetzt.</summary>
    public bool Gk61On;
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private readonly object _orderLock = new();
    private List<DeviceEntry> _devices = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    // Quellen für die reaktiven Effekte – laufen nur, solange der passende Effekt an ist
    private ScreenSampler? _screen;
    private AudioMeter? _audio;
    private CpuMeter? _cpu;
    private readonly List<KeyPress> _keys = new();

    private readonly List<BrandStatus> _statuses = new();

    /// <summary>Verbindungsstand aller Marken (Kopie – kann sich ändern, z. B. wenn ASUS erst später fertig ist).</summary>
    public IReadOnlyList<BrandStatus> Statuses
    {
        get { lock (_statuses) return _statuses.ToList(); }
    }

    /// <summary>Eintrag einer Marke setzen oder ersetzen.</summary>
    private void SetStatus(BrandStatus status)
    {
        lock (_statuses)
        {
            int i = _statuses.FindIndex(s => s.Brand == status.Brand);
            if (i >= 0) _statuses[i] = status; else _statuses.Add(status);
        }
    }

    // Einstellungen – werden von der Oberfläche gesetzt und im Hintergrund gelesen
    public volatile LightMode Mode = LightMode.RainbowWave;
    public (byte R, byte G, byte B) Color1 = (0, 170, 255);
    public (byte R, byte G, byte B) Color2 = (255, 0, 140);
    public double Speed = 1.0;        // 0.1 … 3
    public double Brightness = 1.0;   // 0 … 1
    public volatile bool Reverse;
    public volatile BakedEffect? Custom;                        // eigener Effekt (Mode = Custom)
    public volatile EffectCenter Center = EffectCenter.Middle;  // Mittelpunkt des Effekts
    public volatile string MirrorScreen = "";       // leer = Hauptbildschirm
    public volatile bool CoverColors;               // Musik-Effekte in den Farben des Covers
    internal volatile CoverColors? Cover;
    public volatile MusicSource MusicSource = MusicSource.NoCalls;
    public volatile MusicTarget MusicOn = MusicTarget.All;      // auf welchen Geräten die Musik-Effekte laufen
    public volatile bool Off;          // "Licht aus" in der Kopfleiste
    public volatile bool Ringing;      // Discord-Anruf kommt rein
    public volatile bool ShortcutKeys; // 60%-Keyboard: Shortcut-Tasten über jedem Effekt
    public volatile KeyLayer KeyLayer; // Zusatz beim Tippen über dem Effekt
    public (byte R, byte G, byte B) KeyColor = (255, 255, 255);
    public double KeySpeed = 1;       // Tempo dieses Zusatzes
    private double _ringStart;
    // Startpunkt der Anruf-Wellen: Gerät (Id) + Stelle darin (0…1); leer = Mitte aller Geräte
    public volatile string RingDevice = "";
    public double RingX = 0.5, RingY = 0.5;

    // ----- Extras über jedem Effekt -----
    public volatile bool MicIndicator;     // Mikrofon stumm → Esc und Headset rot
    public volatile bool MicMuted;
    public volatile bool ModifierHelp;     // Strg / Alt Gr halten → passende Tasten leuchten
    public volatile bool CapsLight;        // Großschreibung an → Feststelltaste leuchtet
    public (byte R, byte G, byte B) CapsColor = (255, 255, 255);
    internal Func<bool> CapsState = () => (GetKeyState(0x14) & 1) != 0;
    private double _whiteUntil = -1;
    /// <summary>Alles weiß, damit man beim Farbabgleich vergleichen kann. 0 = wieder der Effekt.</summary>
    public void ShowWhite(double seconds) => _whiteUntil = RealTime + seconds;
    public volatile bool LoadBar;          // PC-Auslastung auf der Zahlenreihe
    public volatile bool LoadSplit;        // links CPU, rechts GPU
    public volatile bool Dark;             // PC gesperrt oder Bildschirm aus
    public volatile bool NightDim;
    public int NightFrom = 23, NightTo = 7;
    public double NightBrightness = 0.3;
    public volatile EffectOverride? Override;   // Programm-Profil
    public volatile EffectOverride? Idle;       // Ruhemodus: läuft vor allem anderen
    public volatile bool IdleDark;              // Ruhemodus mit „Licht aus“
    /// <summary>Was gerade statt des eingestellten Lichts läuft (null = nichts).</summary>
    public EffectOverride? Active => Idle ?? Override;
    /// <summary>Geräte mit eigenem Effekt (Geräte-Id → Licht). Programm-Profil und Ruhemodus gelten weiter für alle.</summary>
    public volatile IReadOnlyDictionary<string, EffectOverride>? OwnLooks;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, double> _ownPhase = new();   // Gerät oder Bündel → Zeit seines Effekts
    /// <summary>Gebündelte Geräte (Geräte-Id → Id des Bündels): Sie liegen am selben Platz und zeigen im selben Moment dasselbe.</summary>
    public volatile IReadOnlyDictionary<string, string> Groups = new Dictionary<string, string>();
    private string UnitOf(string device) => Groups.TryGetValue(device, out var group) ? group : device;
    /// <summary>Zählt hoch, wenn auf einen Schlag ein anderes Licht gilt (Profilwechsel, Rückgängig) – dann wird übergeblendet.</summary>
    public volatile int LookStamp;
    private readonly Dictionary<string, Fader> _faders = new();
    private PcLoadMeter? _load;
    private HashSet<LedId>? _highlight;
    private (double R, double G, double B) _highlightColor;

    private double _timerStart = -1, _timerEnd = -1;
    private (byte R, byte G, byte B) _timerColor;
    private double _flashStart = -99, _flashLength;
    private (byte R, byte G, byte B) _flashColor;

    /// <summary>Countdown auf der obersten Tastenreihe (F-Tasten, sonst Zahlenreihe).</summary>
    public void SetTimer(double seconds, (byte R, byte G, byte B) color)
    {
        _timerColor = color;
        _timerStart = RealTime;
        _timerEnd = RealTime + seconds;
    }

    public void ClearTimer() => _timerStart = _timerEnd = -1;

    private double _testStart = -99;
    public const double TestLength = 16;

    /// <summary>Testbild: rot, grün, blau, dann ein Lichtbalken von links nach rechts und von oben nach unten.</summary>
    public void StartTestPattern() => _testStart = RealTime;

    /// <summary>Alle Geräte kurz in einer Farbe aufblitzen lassen (Benachrichtigung, Timer zu Ende).</summary>
    public void Flash((byte R, byte G, byte B) color, int pulses = 2)
    {
        _flashColor = color;
        _flashLength = pulses * 0.55;
        _flashStart = RealTime;
    }

    public LightMode EffectiveMode => Active?.Mode ?? Mode;
    public BakedEffect? EffectiveCustom => Active is { } a ? a.Custom : Custom;

    /// <summary>Alle Effekte, die gerade irgendwo laufen: der für alle und die eigenen der eingeschalteten Geräte.</summary>
    public IEnumerable<(LightMode Mode, BakedEffect? Custom)> Running()
    {
        yield return (EffectiveMode, EffectiveCustom);
        if (Active != null || OwnLooks is not { } own) yield break;
        foreach (var d in Devices)
            if (d.Enabled && own.TryGetValue(d.Id, out var look)) yield return (look.Mode, look.Custom);
    }

    /// <summary>Reagiert gerade irgendetwas auf Tasten? Nur dann werden sie überhaupt erkannt – bei dunklem Licht nie.</summary>
    public bool WantsKeys => !Off && !Dark && !IdleDark && Devices.Any(d => d.Enabled) && ((Active?.KeyLayer ?? KeyLayer) != KeyLayer.Off || Running().Any(r => Effects.NeedsKeys(r.Mode)));

    private bool Runs(LightMode mode) => Running().Any(r => r.Mode == mode);

    public double EffectiveBrightness => Active?.Brightness ?? Brightness;

    public bool IsNight
    {
        get
        {
            if (!NightDim || NightFrom == NightTo) return false;
            int h = DateTime.Now.Hour;
            return NightFrom < NightTo ? h >= NightFrom && h < NightTo : h >= NightFrom || h < NightTo;
        }
    }

    /// <summary>Anruf-Wellen an/aus (Discord-Erkennung oder Test-Knopf).</summary>
    public void SetRinging(bool on)
    {
        if (on && !Ringing) _ringStart = RealTime;
        Ringing = on;
    }

    /// <summary>Aktueller Fortschritt der Animation – die Vorschau in der App nutzt ihn.</summary>
    public double Phase { get; private set; }
    public double RealTime => _clock.Elapsed.TotalSeconds;

    public IReadOnlyList<DeviceEntry> Devices
    {
        get { lock (_orderLock) return _devices.ToList(); }
    }

    public void SetOrder(IEnumerable<DeviceEntry> order)
    {
        lock (_orderLock) _devices = order.ToList();
    }

    private Dictionary<string, DevicePlace> _layout = new();

    /// <summary>2D-Anordnung aus der Vorschau übernehmen (Geräte-Id → Platz).</summary>
    public void SetLayout(IDictionary<string, DevicePlace> layout)
    {
        lock (_orderLock) _layout = new Dictionary<string, DevicePlace>(layout);
    }

    /// <summary>Plätze der aktiven Geräte und der Rahmen um alle; Geräte ohne Platz kommen rechts dazu.</summary>
    private (Dictionary<DeviceEntry, DevicePlace> Places, DevicePlace Bounds) ActivePlaces(List<DeviceEntry> active)
    {
        Dictionary<string, DevicePlace> layout;
        lock (_orderLock) layout = _layout;
        var places = new Dictionary<DeviceEntry, DevicePlace>();
        foreach (var d in active)
            places[d] = layout.TryGetValue(d.Id, out var p) ? p : DeviceLayout.AppendRight(places.Values, DeviceLayout.WidthOf(d));
        return (places, DeviceLayout.Bounds(places.Values));
    }

    // ======================================================================
    // Verbinden
    // ======================================================================

    public void Start()
    {
        // Treiber-DLLs immer neben der exe suchen, egal aus welchem Ordner die App gestartet wurde
        string x64 = NativeFiles.Dir;   // neben der exe oder aus der exe ausgepackt
        NativeFiles.PreloadRuntimes();   // Logitech braucht VC++ 2013, iCUE VC++ 2015+ – fehlt das, kommt Fehler 126
        string? corsairDll = CorsairDriver.Find();
        if (corsairDll != null) CorsairDeviceProvider.PossibleX64NativePaths.Insert(0, corsairDll);
        LogitechDeviceProvider.PossibleX64NativePaths.Insert(0, Path.Combine(x64, "LogitechLedEnginesWrapper.dll"));
        MsiDeviceProvider.PossibleX64NativePaths.Insert(0, Path.Combine(x64, "MysticLight_SDK.dll"));
        WootingDeviceProvider.PossibleX64NativePathsWindows.Insert(0, Path.Combine(x64, "wooting-rgb-sdk64.dll"));
        CoolerMasterDeviceProvider.PossibleX64NativePaths.Insert(0, Path.Combine(x64, "CMSDK.dll"));

        _surface = new RGBSurface();

        // Exklusiv: iCUE soll die Geräte nicht zwischendurch (z. B. beim Sperren mit Win+L) wieder übernehmen
        CorsairDeviceProvider.ExclusiveAccess = true;
        CorsairDeviceProvider.ConnectionTimeout = TimeSpan.FromSeconds(10);   // iCUE braucht nach dem Entsperren etwas
        // Nur verbinden, wenn iCUE läuft – sonst sucht die Corsair-Schnittstelle endlos jede Sekunde weiter
        // (auch nach dem Schließen, bei einem Freund ohne iCUE gesehen)
        bool icue = Process.GetProcessesByName("iCUE").Length > 0;
        if (icue && corsairDll == null)
        {
            CorsairNeedsDriver = true;
            SetStatus(new BrandStatus("Corsair", false, Loc.T("iCUE läuft, es fehlt nur noch die Treiber-Datei von Corsair")));
        }
        else if (icue)
        {
            CorsairDeviceProvider.Instance.SessionStateChanged += (_, state) => OnCorsairState(state);
            Load("Corsair", "iCUE", () => CorsairDeviceProvider.Instance);
        }
        else SetStatus(new BrandStatus("Corsair", false, Loc.T("iCUE läuft nicht – für Corsair-Geräte iCUE starten (SDK aktivieren)")));
        LogitechModels.AddMissing();
        LoadLogitech();
        if (NativeFiles.MissingRuntimes.Contains("msvcr120.dll") && Process.GetProcessesByName("lghub").Length > 0
            && Statuses.Any(s => s.Brand == "Logitech" && !s.Connected))
        {
            LogitechNeedsRuntime = true;
            SetStatus(new BrandStatus("Logitech", false, Loc.T("„Microsoft Visual C++ 2013“ fehlt in Windows – kostenlos bei Microsoft laden")));
        }
        Load("Razer", "Razer Synapse", () => RazerDeviceProvider.Instance);
        LoadSteelSeries();
        Load("MSI", "MSI Center", () => MsiDeviceProvider.Instance, File.Exists(Path.Combine(x64, "MysticLight_SDK.dll")));
        Load("Wooting", "Wootility", () => WootingDeviceProvider.Instance, File.Exists(Path.Combine(x64, "wooting-rgb-sdk64.dll")));
        Load("Cooler Master", "MasterPlus", () => CoolerMasterDeviceProvider.Instance, File.Exists(Path.Combine(x64, "CMSDK.dll")));
        Load("Novation", "Launchpad", () => NovationDeviceProvider.Instance);

        var list = new List<DeviceEntry>();
        var seen = new Dictionary<string, int>();
        void AddRgbNet(IRGBDevice device)
        {
            var info = device.DeviceInfo;
            string baseId = $"{info.Manufacturer}|{info.Model}";
            seen[baseId] = seen.GetValueOrDefault(baseId) + 1;
            list.Add(RgbNetDevice.Create(device, $"{baseId}|{seen[baseId]}"));
        }
        foreach (IRGBDevice device in _surface.Devices) AddRgbNet(device);
        if (_withoutGHub != null) list.AddRange(_withoutGHub);

        // Roccat: direkt per USB, ohne Hersteller-Software
        _roccat = RoccatKoneAimo.TryOpen(out string roccatStatus);
        SetStatus(new BrandStatus("Roccat", _roccat != null, roccatStatus));
        if (_roccat != null) list.Add(_roccat);

        // GK61: auch direkt per USB, aber erst nach dem Einschalten in der App (siehe MainWindow.Gk61.cs)
        _gk61 = Gk61Keyboard.Find(out string gk61Status);
        if (_gk61 != null && Gk61On) { _gk61.Start(); list.Add(_gk61); gk61Status = Loc.T("verbunden (GK61)"); }
        bool gk61Ok = _gk61 != null && Gk61On;
        if (_gk61 == null)
        {
            Gk61Oem = RgbZentrale.Gk61Oem.Find(out string oemStatus);
            if (Gk61Oem != null) { gk61Ok = Gk61Oem.Supported; gk61Status = oemStatus; }
        }
        SetStatus(new BrandStatus("Skyloong", gk61Ok, gk61Status));

        IsyMouse = RgbZentrale.IsyMouse.Find(out string isyStatus);
        SetStatus(new BrandStatus("ISY", IsyMouse != null, isyStatus));

        // OpenRGB: alles, was die Hersteller-Programme nicht abdecken (HyperX, Turtle Beach, NZXT, Gigabyte …)
        LoadOpenRgb(list, AddRgbNet);

        lock (_orderLock) _devices = list;

        _cts = new CancellationTokenSource();
        _loop = Task.Run(() => RenderLoop(_cts.Token));

        // ASUS: eigene Anbindung an Armoury Crate (Aura SDK) – Mainboard, ARGB-Lüfter, RAM, Grafikkarte.
        // Läuft im Hintergrund weiter; die Geräte kommen dazu, sobald Armoury Crate geantwortet hat.
        LoadAsus();
        LoadG502(_cts.Token);
        WatchWaiting(_cts.Token);
    }

    private LogitechG502? _g502;

    /// <summary>
    /// G502 X PLUS im Hintergrund suchen. Eine schlafende Funkmaus antwortet nicht, darum immer wieder,
    /// solange ein passender Empfänger steckt; sie kommt dazu, sobald sie bewegt wird.
    /// </summary>
    private void LoadG502(CancellationToken token) => Task.Run(async () =>
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                var mouse = LogitechG502.MaybePresent() ? LogitechG502.TryOpen() : null;
                if (mouse != null)
                {
                    lock (_orderLock)
                    {
                        if (token.IsCancellationRequested) { mouse.Dispose(); return; }   // App wird gerade beendet
                        _g502 = mouse;
                        _devices = _devices.Append(mouse).ToList();
                    }
                    SetLogitechStatus(Devices.Count(d => d.Manufacturer == VendorLink.Logitech));
                    DevicesReplaced?.Invoke();
                    return;
                }
                await Task.Delay(5000, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { DiagLog.Add("Logitech Maus", ex); }
    });

    /// <summary>iCUE läuft, aber die Treiber-Datei muss noch bei Corsair geladen werden.</summary>
    public bool CorsairNeedsDriver { get; internal set; }

    /// <summary>G Hub läuft, aber Windows fehlt Visual C++ 2013.</summary>
    public bool LogitechNeedsRuntime { get; internal set; }

    public bool StartGk61()
    {
        if (_gk61 == null || Gk61On) return false;
        Gk61On = true;
        _gk61.Start();
        lock (_orderLock) _devices = _devices.Append(_gk61).ToList();
        SetStatus(new BrandStatus("Skyloong", true, Loc.T("verbunden (GK61)")));
        DevicesReplaced?.Invoke();
        return true;
    }

    public void StopGk61()
    {
        if (_gk61 == null || !Gk61On) return;
        Gk61On = false;
        lock (_orderLock) _devices = _devices.Where(d => d != _gk61).ToList();
        _gk61.Dispose();
        SetStatus(new BrandStatus("Skyloong", false, Loc.T("GK61 gefunden, aber nicht eingeschaltet")));
        DevicesReplaced?.Invoke();
    }

    private void Load(string brand, string app, Func<IRGBDeviceProvider> create, bool driverPresent = true)
    {
        if (!driverPresent)
        {
            // Diese Treiber-DLLs darf/kann die App nicht mitliefern (nur beim Hersteller-SDK erhältlich)
            SetStatus(new BrandStatus(brand, false, Loc.T("nicht eingebaut (Hersteller-Treiber nicht in der App) – Geräte dieser Marke über OpenRGB steuern")));
            return;
        }
        try
        {
            var provider = create();
            Exception? error = null;
            provider.Exception += (_, e) => { error ??= e.Exception; DiagLog.Add(brand, e.Exception); };
            _surface!.Load(provider);
            int count = provider.Devices.Count();
            if (count > 0 && brand == VendorLink.Logitech && VendorLink.IsLogitechInitError(error)) { WaitForLogitech(provider); return; }
            if (count > 0)
            {
                _providers.Add(provider);
                SetStatus(new BrandStatus(brand, true, Loc.F($"verbunden ({count} {(count == 1 ? Loc.T("Gerät") : Loc.T("Geräte"))})")));
                return;
            }

            // Nichts gefunden: Anbindung ganz schließen – sonst versucht es z. B. die Corsair-Schnittstelle
            // ohne iCUE endlos jede Sekunde neu (bei Freunden ohne iCUE gesehen)
            try { provider.Dispose(); } catch { }
            if (error?.Message.Contains("error code 126") == true)
            {
                SetStatus(new BrandStatus(brand, false, Loc.F($"Treiber ließ sich nicht laden (Fehler 126: Windows-Datei fehlt) – {app} installiert?")));
                return;
            }
            bool asusLibMissing = brand == "ASUS" && (error is FileNotFoundException || error?.Message.Contains("AuraServiceLib") == true);
            SetStatus(asusLibMissing
                ? new BrandStatus(brand, false, Loc.T("noch nicht direkt unterstützt – ASUS-Geräte über OpenRGB steuern"))
                : new BrandStatus(brand, false, Loc.F($"nicht gefunden – {app} installiert und gestartet?")));
        }
        catch (Exception ex)
        {
            SetStatus(new BrandStatus(brand, false, Loc.T("Fehler: ") + Short(ex.Message)));
        }
    }

    private object? _asusSdk;

    /// <summary>
    /// ASUS im Hintergrund verbinden: Armoury Crate braucht für "Kontrolle übernehmen" manchmal sehr lange
    /// (bei einem Freund mehr als 15 s). Die App startet sofort; die ASUS-Geräte kommen dazu, sobald sie da sind.
    /// </summary>
    private void LoadAsus()
    {
        if (Type.GetTypeFromProgID("aura.sdk.1") == null)
        {
            SetStatus(new BrandStatus("ASUS", false, AsusAuraDevice.ArmouryCrateRuns()
                ? Loc.T("Armoury Crate läuft, aber sein Aura-Dienst fehlt – im Update-Center von Armoury Crate „AURA Lighting Service“ installieren, dann PC neu starten")
                : Loc.T("nicht gefunden – Armoury Crate (mit Aura/LightingService) installiert?")));
            CheckAsusDirect();
            return;
        }
        SetStatus(new BrandStatus("ASUS", false, Loc.T("verbinde mit Armoury Crate … (kann beim ersten Mal etwas dauern)")));
        var started = Stopwatch.StartNew();
        var task = AsusAuraDevice.LoadAsync();

        // Zwischenstand nach einer Minute, damit man sieht, dass es noch läuft
        _ = Task.Delay(TimeSpan.FromSeconds(60)).ContinueWith(_ =>
        {
            if (!task.IsCompleted)
                SetStatus(new BrandStatus("ASUS", false, Loc.T("Armoury Crate antwortet seit über 1 Minute nicht – läuft Armoury Crate richtig?")));
            StatusesChanged?.Invoke();
        });

        task.ContinueWith(t =>
        {
            if (t.IsFaulted)
            {
                var ex = t.Exception!.InnerException ?? t.Exception;
                DiagLog.Add("ASUS", ex);
                SetStatus(new BrandStatus("ASUS", false, Loc.T("Fehler bei Armoury Crate: ") + Short(ex.Message)));
                CheckAsusDirect();
                StatusesChanged?.Invoke();
                return;
            }
            var (found, status, sdk) = t.Result;
            if (_cts?.IsCancellationRequested == true) { AsusAuraDevice.Release(sdk); return; }   // App wird gerade beendet
            _asusSdk = sdk;
            lock (_orderLock) _devices = _devices.Concat(found).ToList();
            SessionLog.Write($"ASUS fertig nach {started.Elapsed.TotalSeconds:0.0} s: {status}");
            SetStatus(new BrandStatus("ASUS", found.Count > 0, status));
            if (found.Count == 0) CheckAsusDirect();
            DevicesReplaced?.Invoke();
        });
    }

    /// <summary>Ein Markenstatus hat sich nachträglich geändert (ohne neue Geräte).</summary>
    public event Action? StatusesChanged;

    private void LoadOpenRgb(List<DeviceEntry> list, Action<IRGBDevice> add)
    {
        try
        {
            var provider = OpenRGBDeviceProvider.Instance;
            if (provider.DeviceDefinitions.Count == 0)
                provider.DeviceDefinitions.Add(new OpenRGBServerDefinition { ClientName = "RGB Unifier", Ip = "127.0.0.1", Port = 6742 });
            provider.Initialize();
            _providers.Add(provider);

            // Geräte, die schon über eine Hersteller-Software oder direkt laufen, nicht doppelt steuern
            // (auch nicht, wenn das Programm schon läuft und nur noch nicht antwortet)
            var direct = _withoutGHub ?? new List<DeviceEntry>();
            var covered = Statuses.Where(s => _waiting.ContainsKey(s.Brand) ? VendorLink.ProgramRuns(s.Brand) : s.Connected)
                .Select(s => s.Brand.ToLowerInvariant()).ToList();
            int added = 0;
            foreach (var device in provider.Devices.ToList())
            {
                string vendor = (device.DeviceInfo.Manufacturer + " " + device.DeviceInfo.Model).ToLowerInvariant();
                if (covered.Any(b => vendor.Contains(b)) || direct.Any(d => vendor.Contains(d.Name.ToLowerInvariant()))) continue;
                _surface!.Attach(device);
                add(device);
                added++;
                // OpenRGB steuert die Marke jetzt – später nicht noch einmal über das Hersteller-Programm verbinden
                foreach (string brand in _waiting.Keys.Where(b => vendor.Contains(b.ToLowerInvariant())))
                    if (_waiting.TryRemove(brand, out _)) SetStatus(new BrandStatus(brand, true, Loc.T("verbunden über OpenRGB")));
            }
            SetStatus(added > 0
                ? new BrandStatus("OpenRGB", true, Loc.F($"verbunden ({added} {(added == 1 ? Loc.T("Gerät") : Loc.T("Geräte"))})"))
                : new BrandStatus("OpenRGB", false, provider.Devices.Any() ? Loc.T("keine zusätzlichen Geräte") : Loc.T("nicht gefunden – OpenRGB mit SDK-Server starten")));
        }
        catch (Exception ex)
        {
            SetStatus(new BrandStatus("OpenRGB", false, Loc.T("nicht gefunden – OpenRGB mit SDK-Server starten")));
            Debug.WriteLine(ex);
        }
    }

    private static string Short(string s) => s.Length > 120 ? s[..120] + " …" : s;

    // ======================================================================
    // Tasten (für die Tastenbeleuchtung)
    // ======================================================================

    public void KeyDown(int scan, bool ext, bool demo = false)
    {
        // z. B. das künstliche Strg, das Windows bei Alt Gr mitschickt, oder Medientasten: gibt es auf keiner Tastatur als LED
        if (!KeyMap.Find(scan, ext).Any()) return;
        var devices = Devices;
        var active = devices.Where(d => d.Enabled).ToList();
        var (places, bounds) = ActivePlaces(active);
        double now = RealTime;
        bool found = false;

        foreach (var id in KeyMap.Find(scan, ext))
        {
            foreach (var d in active.Where(d => d.IsKeyboard))
            {
                int led = d.FindKey(id);
                if (led < 0) continue;
                var g = DeviceLayout.Global(places[d], bounds, d.LedX[led], d.LedY[led]);
                AddKey(new KeyPress(g.X, g.Y, now, d, led) { Demo = demo });
                found = true;
            }
            if (found) break;
        }
        if (!found)
        {
            // keine Tastatur mit dieser Einzeltaste: Ring aus der Mitte der Tastatur
            var kb = active.FirstOrDefault(d => d.IsKeyboard);
            var g = kb != null ? DeviceLayout.Global(places[kb], bounds, 0.5, 0.5) : (X: 0.5, Y: 0.5);
            AddKey(new KeyPress(g.X, g.Y, now, null, -1) { Demo = demo });
        }
    }

    private void AddKey(KeyPress k)
    {
        lock (_keys)
        {
            _keys.Add(k);
            bool heat = Runs(LightMode.Heatmap);   // das Wärmebild braucht die Tasten länger
            // langsames „Licht beim Tippen“ braucht sie auch länger
            double layer = (Active?.KeyLayer ?? KeyLayer) == KeyLayer.Off ? 0 : Effects.KeyLayerSeconds / (Active?.KeySpeed ?? KeySpeed);
            _keys.RemoveAll(x => k.Time - x.Time > (heat ? KeyPress.HeatSeconds : Math.Max(2, layer)));
            if (_keys.Count > (heat ? 240 : layer > 2 ? 90 : 40)) _keys.RemoveAt(0);
        }
    }

    // ======================================================================
    // iCUE neu verbinden (nach Sperren / Energiesparen)
    // ======================================================================

    private double _reconnectAt;
    private int _reconnectTries;
    private volatile bool _reconnecting, _corsairLost;
    /// <summary>Geräte wurden neu angelegt – die Geräteliste in der App muss neu aufgebaut werden.</summary>
    public event Action? DevicesReplaced;

    /// <summary>Nach ein paar Sekunden die Verbindung zu iCUE neu aufbauen (läuft im Zeichen-Takt, damit nichts gleichzeitig zeichnet).</summary>
    public void RequestReconnect(double delaySeconds = 2.5)
    {
        _reconnectTries = 0;
        _reconnectAt = RealTime + delaySeconds;
    }

    /// <summary>
    /// iCUE trennt beim Sperren (Win+L) alle Programme und verbindet sie nach dem Entsperren von selbst wieder –
    /// die Geräte gehören danach aber noch iCUE. Sobald die Verbindung wieder steht, holen wir sie uns zurück.
    /// </summary>
    private void OnCorsairState(CorsairSessionState state)
    {
        SessionLog.Write($"iCUE-Verbindung: {state}");
        if (_reconnecting) return;   // Meldungen unseres eigenen Neuverbindens
        if (state == CorsairSessionState.ConnectionLost) _corsairLost = true;
        else if (state == CorsairSessionState.Connected && _corsairLost)
        {
            _corsairLost = false;
            RequestReconnect(1.5);
        }
    }

    private void ReconnectCorsair()
    {
        var provider = _providers.OfType<CorsairDeviceProvider>().FirstOrDefault();
        if (provider == null || _surface == null) return;
        _reconnecting = true;
        try
        {
            SessionLog.Write($"Verbinde iCUE neu (vorher: {provider.SessionState}, Versuch {_reconnectTries + 1})");
            // Nur neu initialisieren liefert 0 Geräte – die Verbindung muss ganz zu und neu auf
            foreach (var dev in provider.Devices.ToList()) _surface.Detach(dev);
            lock (CorsairBattery.Gate) provider.Dispose();
            _providers.Remove(provider);
            provider = CorsairDeviceProvider.Instance;   // nach Dispose eine neue Instanz
            _surface.Load(provider);
            _providers.Add(provider);

            // neue Geräte-Einträge mit denselben Namen (Ids) – Ein/Aus und Anordnung bleiben so erhalten
            var fresh = CreateEntries(provider.Devices);
            if (fresh.Count == 0)
            {
                // iCUE war noch nicht so weit – gleich nochmal (höchstens 8-mal)
                SessionLog.Write($"iCUE noch nicht bereit ({provider.SessionState}), neuer Versuch in 3 s");
                if (++_reconnectTries < 8) _reconnectAt = RealTime + 3;
                return;
            }
            ReplaceDevices(fresh);
            SessionLog.Write($"iCUE neu verbunden: {provider.SessionState}, {fresh.Count} Geräte");
            DevicesReplaced?.Invoke();
        }
        catch (Exception ex)
        {
            SessionLog.Write("iCUE neu verbinden fehlgeschlagen: " + ex.Message);
            if (++_reconnectTries < 8) _reconnectAt = RealTime + 5;   // später nochmal
        }
        finally
        {
            // Zustandsmeldungen kommen etwas verzögert – erst danach wieder auf echte Abbrüche hören
            Task.Delay(3000).ContinueWith(_ => _reconnecting = false);
        }
    }

    // ======================================================================
    // Zeichnen
    // ======================================================================

    private async Task RenderLoop(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(33));
        double phase = 0, last = RealTime;

        while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
        {
            double now = RealTime, dt = now - last;
            last = now;
            // Phase läuft mit der eingestellten Geschwindigkeit weiter, so springt nichts beim Ändern des Reglers
            var look = Active;
            phase += dt * (look?.Speed ?? Speed) * ((look?.Reverse ?? Reverse) ? -1 : 1);
            Phase = phase;
            if (OwnLooks is { } own)
                foreach (var (unit, o) in own.GroupBy(x => UnitOf(x.Key), x => x.Value).Select(g => (g.Key, g.First())))   // ein Bündel zählt einmal
                    _ownPhase[unit] = _ownPhase.GetValueOrDefault(unit) + dt * o.Speed * (o.Reverse ? -1 : 1);

            if (_reconnectAt > 0 && now >= _reconnectAt)
            {
                _reconnectAt = 0;
                ReconnectCorsair();
            }
            ConnectReady();
            CheckLogitech(now);
            try
            {
                UpdateSources();
                UpdateHighlight();
                UpdateClicks();
                RenderFrame();
            }
            catch (Exception ex) { DiagLog.Add("Zeichnen", ex); /* Gerät kurz weg (z. B. abgesteckt) – nächster Durchlauf versucht es wieder */ }
        }
    }

    /// <summary>Bildschirm, Ton und CPU nur messen, solange der passende Effekt aktiv ist.</summary>
    private void UpdateSources()
    {
        var running = Running().ToList();
        bool On(LightMode m) => running.Any(r => r.Mode == m);
        bool loadBar = Active?.LoadBar ?? LoadBar;
        if (loadBar && _load == null) _load = new PcLoadMeter();
        if (!loadBar && _load != null) { _load.Dispose(); _load = null; }
        if (On(LightMode.Screen) && _screen == null) _screen = new ScreenSampler();
        if (_screen is { } mirror) mirror.Screen = MirrorScreen;
        if (!On(LightMode.Screen) && _screen != null) { _screen.Dispose(); _screen = null; }
        bool music = running.Any(r => Effects.NeedsAudio(r.Mode, r.Custom));
        if (_audio != null && (!music || _audio.Source != MusicSource)) { var old = _audio; _audio = null; Task.Run(old.Dispose); }
        if (music && _audio == null) _audio = new AudioMeter(MusicSource);
        bool cover = CoverColors && running.Any(r => Effects.UsesCover(r.Mode));   // eigene Effekte haben ihre eigenen Farben
        if (cover && Cover == null) Cover = new CoverColors();
        if (!cover && Cover is { } unused) { Cover = null; unused.Dispose(); }
        if (On(LightMode.CpuLoad) && _cpu == null) _cpu = new CpuMeter();
        if (!On(LightMode.CpuLoad) && _cpu != null) { _cpu.Dispose(); _cpu = null; }
    }

    /// <summary>Strg / Alt Gr gehalten? Dann die passenden Tasten merken (ca. 30-mal pro Sekunde geprüft).</summary>
    private void UpdateHighlight()
    {
        if (!(Active?.ModifierHelp ?? ModifierHelp)) { _highlight = null; return; }
        try
        {
            var held = ModifierHelper.Current();
            _highlight = held == ModifierHelper.Held.None ? null : ModifierHelper.Keys(held);
            _highlightColor = held == ModifierHelper.Held.Ctrl ? (60, 200, 255) : (255, 170, 40);
        }
        catch { _highlight = null; }
    }

    // Maustasten: Windows-Kennung und ungefähre Stelle auf der Maus (links, rechts, Mausrad, Daumentasten)
    private static readonly (int Key, double X, double Y)[] MouseButtons = { (1, 0.25, 0.2), (2, 0.75, 0.2), (4, 0.5, 0.25), (5, 0.05, 0.6), (6, 0.05, 0.4) };
    private bool _clicksReady;

    /// <summary>
    /// Mausklicks fürs Wärmebild. Nur abgefragt, solange der Effekt läuft, und ohne sich in die Maus einzuklinken –
    /// so kann der Zeiger nicht ruckeln. Es zählt nur, welche Maustaste es war, nicht wohin geklickt wurde.
    /// </summary>
    private void UpdateClicks()
    {
        if (!Runs(LightMode.Heatmap)) { _clicksReady = false; return; }
        foreach (var (key, x, y) in MouseButtons)
            if ((GetAsyncKeyState(key) & 1) != 0 && _clicksReady)   // seit dem letzten Bild gedrückt
                AddKey(new KeyPress(0, 0, RealTime, null, -1) { Click = (x, y) });
        _clicksReady = true;   // beim ersten Mal nur alte Klicks verwerfen
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern short GetKeyState(int key);

    /// <summary>Für die Vorschau in der App: dieselben Zutaten wie für die echten Geräte.</summary>
    public EffectContext Context(bool forLeds = false)
    {
        KeyPress[] keys;
        lock (_keys) keys = _keys.ToArray();
        var over = Active;
        double now = RealTime;
        double timerLeft = _timerEnd > _timerStart && _timerStart >= 0 ? Math.Clamp((_timerEnd - now) / (_timerEnd - _timerStart), 0, 1) : -1;
        var load = _load;
        var ring = Ringing ? Origin(RingDevice, RingX, RingY) : (0.5, 0.5);
        var center = over?.Center ?? Center;
        var musicOn = CurrentMusicTarget();
        var (c1, c2) = MusicColors(over?.Mode ?? Mode, over?.C1 ?? Color1, over?.C2 ?? Color2);
        // läuft der Effekt je Gerät, gilt der Mittelpunkt als dieselbe Stelle auf dem Gerät
        var (cx, cy) = musicOn.Spread == MusicSpread.Across ? Origin(center.Device, center.X, center.Y) : (center.X, center.Y);
        return new EffectContext
        {
            ForLeds = forLeds, Own = over == null ? OwnContexts(keys, now, forLeds) : null,
            Mode = over?.Mode ?? Mode, Custom = over != null ? over.Custom : Custom, CX = cx, CY = cy, T = Phase, RealTime = now, C1 = c1, C2 = c2,
            MusicOn = musicOn,
            Screen = _screen, Audio = _audio, Cpu = _cpu, Keys = keys, Ringing = Ringing, RingStart = _ringStart, RingX = ring.Item1, RingY = ring.Item2, ShortcutKeys = over?.ShortcutKeys ?? ShortcutKeys,
            KeyLayer = over?.KeyLayer ?? KeyLayer, KeyColor = over?.KeyColor ?? KeyColor, KeySpeed = over?.KeySpeed ?? KeySpeed,
            MicMuted = (over?.MicIndicator ?? MicIndicator) && MicMuted,
            Highlight = _highlight, HighlightColor = _highlightColor,
            LoadBar = load != null, LoadSplit = over?.LoadSplit ?? LoadSplit, CpuLoad = load?.Cpu ?? 0, GpuLoad = load?.Gpu ?? 0,
            TimerLeft = timerLeft, TimerColor = _timerColor, TimerOnFRow = HasFRow(),
            FlashStart = _flashStart, FlashLength = _flashLength, FlashColor = _flashColor,
            White = now < _whiteUntil && !Dark, CapsOn = CapsLight && CapsState(), CapsColor = CapsColor,
            TestT = now - _testStart is >= 0 and < TestLength ? now - _testStart : -1,
        };
    }

    /// <summary>Musik-Effekte nehmen auf Wunsch die Farben vom Cover.</summary>
    private ((byte R, byte G, byte B) C1, (byte R, byte G, byte B) C2) MusicColors(LightMode mode, (byte R, byte G, byte B) c1, (byte R, byte G, byte B) c2) =>
        Cover is { } cover && Effects.UsesCover(mode) ? cover.Apply(c1, c2) : (c1, c2);

    /// <summary>Zutaten für jedes Gerät mit eigenem Effekt: Es ist dann sein eigener kleiner Aufbau (0…1 im Gerät).</summary>
    private Dictionary<string, EffectContext>? OwnContexts(KeyPress[] keys, double now, bool forLeds)
    {
        if (OwnLooks is not { Count: > 0 } own) return null;
        var result = new Dictionary<string, EffectContext>();
        foreach (var d in Devices)
        {
            if (!d.Enabled || !own.TryGetValue(d.Id, out var look)) continue;
            string unit = UnitOf(d.Id);
            bool atCenter = look.Center.Device != unit;
            var (c1, c2) = MusicColors(look.Mode, look.C1, look.C2);
            result[d.Id] = new EffectContext
            {
                ForLeds = forLeds, Mode = look.Mode, Custom = look.Custom, C1 = c1, C2 = c2,
                CX = atCenter ? 0.5 : look.Center.X, CY = atCenter ? 0.5 : look.Center.Y,
                T = _ownPhase.GetValueOrDefault(unit), RealTime = now, Screen = _screen, Audio = _audio, Cpu = _cpu,
                Keys = Effects.NeedsKeys(look.Mode) ? OwnKeys(keys, d) : Array.Empty<KeyPress>(),
            };
        }
        return result;
    }

    /// <summary>Tastendrücke auf ein Gerät umgerechnet: auf der Tastatur an ihrer Taste, auf anderen Geräten aus der Mitte.</summary>
    private KeyPress[] OwnKeys(KeyPress[] keys, DeviceEntry d)
    {
        // im Bündel startet der Tastendruck überall an derselben Stelle, an der er auf dessen Tastatur ist
        string unit = UnitOf(d.Id);
        bool board = d.IsKeyboard || Devices.Any(x => x.Enabled && x.IsKeyboard && UnitOf(x.Id) == unit);
        return keys
            .Where(k => k.Device == null || !board || UnitOf(k.Device.Id) == unit)   // jede Tastatur meldet dieselbe Taste einmal
            .Select(k => k.Device is { } on && UnitOf(on.Id) == unit && k.Led >= 0 && k.Led < on.LedCount ? k with { GX = on.LedX[k.Led], GY = on.LedY[k.Led] } : k with { GX = 0.5, GY = 0.5 })
            .ToArray();
    }

    /// <summary>Welches Licht ein Gerät gerade zeigt – ändert sich das, wird übergeblendet.</summary>
    public LookKey KeyOf(string device, EffectContext ctx)
    {
        var c = ctx.Own != null && ctx.Own.TryGetValue(device, out var own) ? own : ctx;
        return new LookKey(LookStamp, (Active?.Name ?? "") + (c == ctx ? "" : "*"), Off || IdleDark, c.Mode, c.Mode == LightMode.Custom ? c.Custom?.Id ?? "" : "");
    }

    /// <summary>Andere Effekte laufen immer über alle Geräte. Ist das gewählte Gerät aus oder weg, der Musik-Effekt auch.</summary>
    private MusicTarget CurrentMusicTarget()
    {
        var on = MusicOn;
        if (!Effects.NeedsAudio(EffectiveMode, EffectiveCustom)) return MusicTarget.All;
        return on.Spread == MusicSpread.One && !Devices.Any(d => d.Enabled && UnitOf(d.Id) == on.Device) ? MusicTarget.All : on;
    }

    /// <summary>Stelle auf einem Gerät → Stelle im ganzen Aufbau (0…1). Kein Gerät, Gerät aus oder weg: Mitte.</summary>
    private (double X, double Y) Origin(string id, double x, double y)
    {
        if (string.IsNullOrEmpty(id)) return (0.5, 0.5);
        var active = Devices.Where(d => d.Enabled).ToList();
        var dev = active.FirstOrDefault(d => d.Id == id || UnitOf(d.Id) == id);
        if (dev == null) return (0.5, 0.5);
        var (places, bounds) = ActivePlaces(active);
        return DeviceLayout.Global(places[dev], bounds, Math.Clamp(x, 0, 1), Math.Clamp(y, 0, 1));
    }

    // Hat eine aktive Tastatur F-Tasten? Sonst (60 %-Tastatur) läuft der Timer über die Zahlenreihe.
    private bool HasFRow()
    {
        foreach (var d in Devices)
            if (d.Enabled && d.IsKeyboard && d.FindKey(LedId.Keyboard_F1) >= 0) return true;
        return false;
    }

    public RenderStats Stats { get; } = new();

    private static readonly double[] NoTint = { 1, 1, 1 };

    private void RenderFrame()
    {
        long start = Stopwatch.GetTimestamp();
        var devices = Devices;
        var active = devices.Where(d => d.Enabled).ToList();
        int n = Math.Max(1, active.Count);
        var (places, bounds) = ActivePlaces(active);
        double aspect = DeviceLayout.Aspect(bounds);
        var ctx = Context(forLeds: true);
        double brightness = Off || Dark || IdleDark ? 0 : Math.Clamp(EffectiveBrightness, 0, 1);
        if (IsNight) brightness = Math.Min(brightness, NightBrightness);
        if (ctx.Ringing || ctx.TestT >= 0 || ctx.White) brightness = Math.Max(brightness, 0.8);   // ein Anruf (und das Testbild) ist immer zu sehen, auch bei "Licht aus"
        else if (!Dark && ctx.RealTime - ctx.FlashStart < ctx.FlashLength) brightness = Math.Max(brightness, 0.6);   // Benachrichtigung auch

        foreach (var entry in devices)
        {
            int index = active.IndexOf(entry);
            string group = Groups.GetValueOrDefault(entry.Id, "");
            int seed = 1000 * (group == "" ? index : active.FindIndex(d => Groups.GetValueOrDefault(d.Id, "") == group));   // im Bündel würfeln alle dasselbe
            bool flat = entry.IsFlat;
            double level = ctx.TestT >= 0 ? brightness : brightness * entry.Level;   // Testbild immer voll
            var tint = ctx.TestT >= 0 ? NoTint : entry.Tint;
            if (!_faders.TryGetValue(entry.Id, out var fader)) _faders[entry.Id] = fader = new Fader();
            fader.Begin(index < 0 ? default : KeyOf(entry.Id, ctx), ctx.RealTime, entry.LedCount, instant: ctx.TestT >= 0 || ctx.White || Dark);
            for (int i = 0; i < entry.LedCount; i++)
            {
                if (index < 0) { var (r0, g0, b0) = fader.Mix(i, 0, 0, 0); entry.SetColor(i, ToByte(r0), ToByte(g0), ToByte(b0)); continue; }

                var pos = DeviceLayout.Global(places[entry], bounds, entry.LedX[i], entry.LedY[i]);
                var p = new LedPoint(pos.X, pos.Y, entry.LedX[i], entry.LedY[i],
                                     seed + i, flat, n, entry.LedCount,
                                     i < entry.LedIds.Length ? entry.LedIds[i] : LedId.Invalid, aspect, entry.IsHeadset,
                                     entry.Id, places[entry].H / places[entry].W, entry.Heat, group);
                var (r, g, b) = Effects.Final(p, ctx);
                (r, g, b) = fader.Mix(i, r * level * tint[0], g * level * tint[1], b * level * tint[2]);
                entry.SetColor(i, ToByte(r), ToByte(g), ToByte(b));
            }
        }

        long sent = Stopwatch.GetTimestamp();
        _surface?.Update();
        foreach (var entry in devices)
        {
            try { entry.Flush(); } catch (Exception ex) { DiagLog.Add(entry.Name, ex); }
        }
        Stats.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds, Stopwatch.GetElapsedTime(sent).TotalMilliseconds);
    }

    private static byte ToByte(double v) => (byte)Math.Clamp(v, 0, 255);

    public void Dispose()
    {
        try
        {
            _cts?.Cancel();
            _loop?.Wait(1000);
            _probe?.Wait(1000);   // sonst würde die Logitech-DLL mitten in der Frage entladen
        }
        catch { }

        _screen?.Dispose();
        _audio?.Dispose();
        _cpu?.Dispose();
        Cover?.Dispose();
        _load?.Dispose();

        lock (_orderLock) _g502?.Dispose();
        foreach (var d in Devices.OfType<RgbNetDevice>()) d.Close();   // vor G Hub, damit dessen Licht danach stehen bleibt
        // Reihenfolge wichtig: erst die Fläche, dann die Anbieter – so übernehmen die Hersteller-Programme wieder
        try { _surface?.Dispose(); } catch { }
        foreach (var p in _providers)
        {
            try { lock (CorsairBattery.Gate) p.Dispose(); } catch { }
        }
        try { _roccat?.Dispose(); } catch { }
        try { _gk61?.Dispose(); } catch { }   // zurück in den normalen Modus
        StopAsusDirect(null);
        AsusAuraDevice.Release(_asusSdk);   // Licht an Armoury Crate zurückgeben
    }
}
