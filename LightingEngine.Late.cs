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

    private void LoadLogitech() => Load(VendorLink.Logitech, "G Hub", () => LogitechDeviceProvider.Instance);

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
        SetLogitechStatus(Devices.Concat(_withoutGHub).Where(d => d.Manufacturer == VendorLink.Logitech).Distinct().Count());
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
            while (!_waiting.IsEmpty)
            {
                await Task.Delay(TimeSpan.FromSeconds(VendorLink.RetryDelay(0)), token).ConfigureAwait(false);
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
        try
        {
            _waiting.TryRemove(brand, out _);
            int before = _providers.Count;
            if (brand == VendorLink.Logitech) LoadLogitech(); else LoadSteelSeries();
            if (_providers.Count > before)
            {
                if (brand == VendorLink.Logitech)
                {
                    foreach (var d in _withoutGHub?.OfType<RgbNetDevice>() ?? []) d.Close();   // gleich neu geöffnet, dann mit G Hub im Rücken
                    _withoutGHub = null;
                }
                ReplaceDevices(CreateEntries(_providers[^1].Devices));
                if (brand == VendorLink.Logitech) SetLogitechStatus(Devices.Count(d => d.Manufacturer == VendorLink.Logitech));
                SessionLog.Write($"{brand} nachträglich verbunden");
                DevicesReplaced?.Invoke();
            }
            else StatusesChanged?.Invoke();
        }
        catch (Exception ex) { DiagLog.Add(brand, ex); }
        finally { _readyBrand = null; }
    }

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
    private void ReplaceDevices(List<DeviceEntry> fresh)
    {
        lock (_orderLock)
        {
            var byId = fresh.ToDictionary(d => d.Id);
            var list = new List<DeviceEntry>();
            foreach (var old in _devices)
            {
                if (byId.Remove(old.Id, out var replacement)) { replacement.Enabled = old.Enabled; list.Add(replacement); }
                else list.Add(old);
            }
            list.AddRange(byId.Values);
            _devices = list;
        }
    }
}
