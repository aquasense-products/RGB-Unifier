using System.Collections.Concurrent;
using HidSharp;
using RGB.NET.Core;
using RGB.NET.Devices.Logitech;
using RGB.NET.Devices.SteelSeries;

namespace RgbZentrale;

/// <summary>Logitech und SteelSeries später verbinden: sobald G Hub oder SteelSeries GG läuft, ohne Neustart der App.</summary>
public sealed partial class LightingEngine
{
    private const int SteelSeriesVendorId = 0x1038;

    private readonly ConcurrentDictionary<string, string> _waiting = new();   // Marke → Programm, auf das wir warten
    private volatile string? _readyBrand;                                     // im nächsten Bild verbinden
    private List<DeviceEntry>? _withoutGHub;                                  // Logitech-Geräte, die auch ohne G Hub gehen (direkt per USB)

    /// <summary>Marken, deren Gerät angesteckt ist, deren Programm aber fehlt oder nicht antwortet.</summary>
    public IReadOnlyList<(string Brand, string App)> Waiting =>
        _waiting.Where(w => w.Key != VendorLink.SteelSeries || SteelSeriesPlugged()).Select(w => (w.Key, w.Value)).OrderBy(w => w.Key).ToList();

    private static bool SteelSeriesPlugged()
    {
        try { return DeviceList.Local.GetHidDevices(SteelSeriesVendorId).Any(); }
        catch { return false; }
    }

    private void LoadLogitech()
    {
        _logitechProgram = VendorLink.LogitechProgramId();
        Load(VendorLink.Logitech, "G Hub", () => LogitechDeviceProvider.Instance);
        _logitechUp = LogitechProvider != null;
        if (_logitechUp || _waiting.ContainsKey(VendorLink.Logitech)) _logitechSeen = true;
        _check = new VendorLink.AnswerCheck();
        _nextProbe = RealTime + ProbeEvery;
    }

    private void LoadSteelSeries()
    {
        // Erst anlegen, wenn GG antwortet: Die Anbindung liest die Adresse nur einmal und lässt sich nach dem Schließen nicht neu öffnen
        if (VendorLink.Ready(VendorLink.SteelSeries)) Load(VendorLink.SteelSeries, "SteelSeries GG", () => SteelSeriesDeviceProvider.Instance);
        else
        {
            _waiting[VendorLink.SteelSeries] = "SteelSeries GG";
            SetStatus(new BrandStatus(VendorLink.SteelSeries, false, SteelSeriesPlugged()
                ? WaitText(VendorLink.SteelSeries, "SteelSeries GG")
                : Loc.F($"nicht gefunden – {"SteelSeries GG"} installiert und gestartet?")));
        }
    }

    /// <summary>G Hub hat die Anmeldung abgelehnt: Anbindung schließen und nur behalten, was ohne G Hub leuchtet.</summary>
    private void WaitForLogitech(IRGBDeviceProvider provider)
    {
        _withoutGHub ??= CreateEntries(provider.Devices.Where(d => d.DeviceInfo.Model == LogitechModels.ProX2Rapid))
            .Where(d => d.DirectInfo != null).ToList();
        foreach (var dev in provider.Devices.ToList()) _surface!.Detach(dev);
        try { provider.Dispose(); } catch { }
        _waiting[VendorLink.Logitech] = "G Hub";
        SetLogitechStatus(CountWithoutGHub());
    }

    private void SetLogitechStatus(int count)
    {
        bool waiting = _waiting.ContainsKey(VendorLink.Logitech);
        string connected = Loc.F($"verbunden ({count} {(count == 1 ? Loc.T("Gerät") : Loc.T("Geräte"))})");
        SetStatus(new BrandStatus(VendorLink.Logitech, count > 0,
            !waiting ? connected : count > 0 ? connected + Loc.T(" – für weitere Geräte fehlt G Hub") : WaitText(VendorLink.Logitech, "G Hub")));
    }

    private static string WaitText(string brand, string app) => VendorLink.ProgramRuns(brand)
        ? Loc.F($"{app} antwortet nicht – neuer Versuch läuft von selbst, sonst {app} neu starten")
        : Loc.F($"{app} läuft nicht – bitte starten, die Geräte kommen dann von selbst dazu");

    /// <summary>Schaut im Hintergrund nach den fehlenden Programmen. Verbunden wird im Zeichen-Takt, damit nichts gleichzeitig zeichnet.</summary>
    private void WatchWaiting(CancellationToken token) => Task.Run(async () =>
    {
        var tries = new Dictionary<string, int>();
        var next = new Dictionary<string, double>();
        try
        {
            while (true)
            {
                await Task.Delay(TimeSpan.FromSeconds(VendorLink.RetryDelay(0)), token).ConfigureAwait(false);
                if (_logitechUp && VendorLink.LogitechProgramId() != _logitechProgram && _logitechAgainAt == 0)
                    RequestLogitechReconnect("G Hub wurde beendet oder neu gestartet", 3);
                foreach (string brand in _waiting.Keys)
                {
                    if (!VendorLink.Ready(brand)) { tries[brand] = 0; next[brand] = 0; continue; }   // nach einem Neustart des Programms gleich wieder versuchen
                    if (RealTime < next.GetValueOrDefault(brand)) continue;
                    _readyBrand = brand;
                    while (_readyBrand != null) await Task.Delay(100, token).ConfigureAwait(false);
                    tries[brand] = tries.GetValueOrDefault(brand) + 1;
                    next[brand] = RealTime + VendorLink.RetryDelay(tries[brand]);
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { DiagLog.Add("Warten auf Hersteller-Programme", ex); }
    });

    private void ConnectReady()
    {
        if (_readyBrand is not { } brand) return;
        if (brand == VendorLink.Logitech && _probe is { IsCompleted: false }) return;   // die DLL wird gleich neu geladen
        try
        {
            _waiting.TryRemove(brand, out _);
            int before = _providers.Count;
            if (brand == VendorLink.Logitech) LoadLogitech(); else LoadSteelSeries();
            if (_providers.Count > before)
            {
                if (brand == VendorLink.Logitech) TakeLogitechDevices();
                else ReplaceDevices(CreateEntries(_providers[^1].Devices));
                SessionLog.Write($"{brand} nachträglich verbunden");
                DevicesReplaced?.Invoke();
            }
            else
            {
                if (brand == VendorLink.Logitech) KeepWaitingForLogitech();
                StatusesChanged?.Invoke();
            }
        }
        catch (Exception ex) { DiagLog.Add(brand, ex); }
        finally { _readyBrand = null; }
    }

    // ----- Logitech im laufenden Betrieb neu verbinden -----

    private const double ProbeEvery = 5;
    private volatile bool _logitechUp, _logitechSeen;
    private volatile string _logitechProgram = "";
    private double _logitechAgainAt, _nextProbe, _probeStart;
    private volatile string _logitechReason = "";
    private Task<bool>? _probe;
    private bool _probeStuck;
    private VendorLink.AnswerCheck _check = new();
    private int _logitechReconnects;

    private LogitechDeviceProvider? LogitechProvider => _providers.OfType<LogitechDeviceProvider>().FirstOrDefault();

    /// <summary>Laufen gerade Geräte über G Hub? (Nur dann hilft „neu verbinden“.)</summary>
    public bool LogitechConnected => _logitechUp;

    /// <summary>Für den Fehlerbericht: Antwortet G Hub noch? Ob die Farben auf der Tastatur ankommen, sagt G Hub nicht.</summary>
    public string? LogitechInfo => !_logitechSeen ? null
        : $"G Hub: {(_logitechUp ? "angemeldet" : "nicht angemeldet")}, Antworten ja/nein: {_check.Yes}/{_check.No}{(_probeStuck ? ", hängt" : "")}, neu verbunden: {_logitechReconnects}×";

    /// <summary>Verbindung zu G Hub ganz schließen und neu aufbauen (läuft im Zeichen-Takt, damit nichts gleichzeitig zeichnet).</summary>
    public void RequestLogitechReconnect(string reason, double delaySeconds = 0)
    {
        if (!_logitechUp) return;   // darum kümmert sich schon WatchWaiting
        _logitechReason = reason;
        _logitechAgainAt = RealTime + delaySeconds;
    }

    private void CheckLogitech(double now)
    {
        // Die Frage an G Hub läuft daneben: Hängt G Hub, sollen die anderen Geräte weiterlaufen
        if (_probe is { IsCompleted: true } done)
        {
            _probe = null;
            bool lost = _check.Add(done.IsCompletedSuccessfully && done.Result);
            if (_probeStuck) { _probeStuck = false; lost = true; }   // hing und ist wieder da: neu anmelden
            if (lost && _logitechAgainAt == 0) RequestLogitechReconnect("G Hub antwortet nicht mehr");
        }
        else if (_probe != null)
        {
            if (!_probeStuck && now - _probeStart > 10)
            {
                _probeStuck = true;
                DiagLog.Add("Logitech: G Hub hängt (seit 10 Sekunden keine Antwort)");
                SetStatus(new BrandStatus(VendorLink.Logitech, false, Loc.T("G Hub hängt – bitte G Hub beenden und neu starten")));
                StatusesChanged?.Invoke();
            }
            return;   // solange die DLL benutzt wird, darf sie nicht entladen werden
        }

        if (_logitechAgainAt > 0 && now >= _logitechAgainAt)
        {
            _logitechAgainAt = 0;
            ReconnectLogitech();
        }
        else if (_logitechUp && now >= _nextProbe)
        {
            _nextProbe = now + ProbeEvery;
            _probeStart = now;
            _probe = Task.Run(VendorLink.LogitechAnswers);
        }
    }

    private void ReconnectLogitech()
    {
        if (LogitechProvider is not { } provider || _surface == null) return;
        SessionLog.Write($"Verbinde Logitech neu: {_logitechReason}");
        try
        {
            foreach (var d in LogitechEntries()) d.Close();
            foreach (var dev in provider.Devices.ToList()) _surface.Detach(dev);
            _providers.Remove(provider);
            try { provider.Dispose(); } catch { }
            _logitechUp = false;
            _logitechReconnects++;
            LoadLogitech();
        }
        catch (Exception ex) { DiagLog.Add(VendorLink.Logitech, ex); }

        if (_logitechUp) TakeLogitechDevices();
        else
        {
            KeepWaitingForLogitech();
            ReplaceDevices(_withoutGHub ?? new(), LogitechEntries());
        }
        SessionLog.Write($"Logitech {(_logitechUp ? "neu verbunden" : "noch nicht bereit, neuer Versuch folgt")}");
        DevicesReplaced?.Invoke();
    }

    /// <summary>Logitech-Geräte über G Hub (oder mit G Hub im Rücken), ohne die G502 X PLUS.</summary>
    private List<RgbNetDevice> LogitechEntries() => Devices.OfType<RgbNetDevice>().Where(d => d.Manufacturer == VendorLink.Logitech).ToList();

    private void TakeLogitechDevices()
    {
        foreach (var d in _withoutGHub?.OfType<RgbNetDevice>() ?? []) d.Close();   // gleich neu geöffnet, dann mit G Hub im Rücken
        _withoutGHub = null;
        ReplaceDevices(CreateEntries(LogitechProvider!.Devices), LogitechEntries());
        SetLogitechStatus(Devices.Count(d => d.Manufacturer == VendorLink.Logitech));
    }

    /// <summary>Nach dem Aufwachen fehlt der Empfänger manchmal kurz am USB-Anschluss: trotzdem weiter versuchen.</summary>
    private void KeepWaitingForLogitech()
    {
        if (!_logitechSeen || !_waiting.TryAdd(VendorLink.Logitech, "G Hub")) return;
        SetLogitechStatus(CountWithoutGHub());
    }

    private int CountWithoutGHub() =>
        Devices.Except(LogitechEntries()).Concat(_withoutGHub ?? new()).Count(d => d.Manufacturer == VendorLink.Logitech);

    private static List<DeviceEntry> CreateEntries(IEnumerable<IRGBDevice> devices)
    {
        var list = new List<DeviceEntry>();
        var seen = new Dictionary<string, int>();
        foreach (var dev in devices)
        {
            string baseId = $"{dev.DeviceInfo.Manufacturer}|{dev.DeviceInfo.Model}";
            seen[baseId] = seen.GetValueOrDefault(baseId) + 1;
            list.Add(RgbNetDevice.Create(dev, $"{baseId}|{seen[baseId]}"));
        }
        return list;
    }

    /// <summary>Neue Einträge mit denselben Namen (Ids) treten an die Stelle der alten – Ein/Aus und Anordnung bleiben so erhalten.</summary>
    private void ReplaceDevices(List<DeviceEntry> fresh, IEnumerable<DeviceEntry>? remove = null)
    {
        var gone = remove?.ToHashSet() ?? new();   // was davon nicht neu dabei ist, fällt weg
        lock (_orderLock)
        {
            var byId = fresh.ToDictionary(d => d.Id);
            var list = new List<DeviceEntry>();
            foreach (var old in _devices)
            {
                if (byId.Remove(old.Id, out var replacement)) { replacement.Enabled = old.Enabled; list.Add(replacement); }
                else if (!gone.Contains(old)) list.Add(old);
            }
            list.AddRange(byId.Values);
            _devices = list;
        }
    }
}
