namespace RgbZentrale;

/// <summary>MSI-Grafikkarten und NZXT-Lüfter, beide ohne das Programm des Herstellers.</summary>
public sealed partial class LightingEngine
{
    private readonly List<MsiGpu> _msi = new();
    private readonly Dictionary<string, NzxtHub> _nzxt = new();   // USB-Pfad → Gerät
    private readonly Dictionary<string, long> _nzxtAsked = new();   // USB-Pfad → wann zuletzt gefragt (ms)
    private const int AskAgainMs = 15000;   // jede Frage lässt das Gerät neu suchen, also nicht drängeln
    private Task? _nzxtTask;

    /// <summary>NZXT-Gerät steckt, aber NZXT CAM lässt kein anderes Programm heran.</summary>
    public bool NzxtBlocked { get; private set; }

    private static bool ThroughOpenRgb(IEnumerable<DeviceEntry> list, string maker, string type = "") =>
        list.Any(d => d is RgbNetDevice && (d.Manufacturer + " " + d.Name).Contains(maker, StringComparison.OrdinalIgnoreCase) && d.TypeName.Contains(type, StringComparison.OrdinalIgnoreCase));

    /// <summary>Eingebauter Effekt für die Karte; null, solange etwas über dem Effekt liegt (Anruf, Testbild, Benachrichtigung).</summary>
    private CardLook? CardLookFor(MsiGpu card, EffectContext ctx, double level, double[] tint)
    {
        if (ctx.TestT >= 0 || ctx.White || ctx.Ringing || ctx.RealTime - ctx.FlashStart < ctx.FlashLength) return null;
        if (ctx.Own != null && ctx.Own.TryGetValue(card.Id, out var own) && OwnLooks is { } looks && looks.TryGetValue(card.Id, out var look))
            return GpuEffects.For(own, look.Speed, look.Reverse, level, tint);
        if (ctx.MusicOn.Spread == MusicSpread.One && ctx.MusicOn.Device != UnitOf(card.Id)) return null;   // Musik läuft nur auf einem anderen Gerät
        return GpuEffects.For(ctx, Active?.Speed ?? Speed, Active?.Reverse ?? Reverse, level, tint);
    }

    private void LoadMsi(List<DeviceEntry> list)
    {
        if (ThroughOpenRgb(list, "MSI", "Graphics")) { SetStatus(new BrandStatus("MSI", true, Loc.T("verbunden über OpenRGB"))); return; }
        try
        {
            _msi.AddRange(MsiGpu.FindAll(out string status));
            list.AddRange(_msi);
            SetStatus(new BrandStatus("MSI", _msi.Count > 0, status));
        }
        catch (Exception ex)
        {
            DiagLog.Add("MSI", ex);
            SetStatus(new BrandStatus("MSI", false, Loc.T("Fehler: ") + Short(ex.Message)));
        }
    }

    /// <summary>
    /// Sucht im Hintergrund weiter: Beendet jemand CAM, öffnen wir die Geräte sofort. Startet CAM danach wieder, teilt es sie sich mit uns.
    /// </summary>
    private void LoadNzxt(List<DeviceEntry> list, CancellationToken token)
    {
        if (ThroughOpenRgb(list, "NZXT"))
        {
            NzxtUsb.Release();
            SetStatus(new BrandStatus("NZXT", true, Loc.T("verbunden über OpenRGB")));
            return;
        }
        SetStatus(new BrandStatus("NZXT", false, Loc.T("nicht gefunden")));
        _nzxtTask = Task.Run(async () =>
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    bool waiting = SearchNzxt(token);
                    await Task.Delay(waiting ? 500 : 5000, token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { DiagLog.Add("NZXT", ex); }
        });
    }

    /// <summary>true = es fehlt noch ein Gerät, bald wieder nachsehen.</summary>
    private bool SearchNzxt(CancellationToken token)
    {
        int missing = 0, locked = 0;
        bool added = false;
        foreach (var (path, key, kraken) in NzxtUsb.Plugged())
        {
            if (_nzxt.ContainsKey(path)) continue;
            if (_nzxtAsked.TryGetValue(path, out long asked) && Environment.TickCount64 - asked < AskAgainMs) { missing++; continue; }
            if (NzxtUsb.Open(path) is not { } port) { missing++; locked++; continue; }
            if (_nzxt.Count == 0)
            {
                SetStatus(new BrandStatus("NZXT", false, Loc.T("Gerät gefunden, wird gerade abgefragt …")));
                StatusesChanged?.Invoke();
            }
            NzxtHub? hub = null;
            bool usable = true;
            try { hub = NzxtHub.Create(key, kraken, port, () => NzxtUsb.Open(path), () => token.IsCancellationRequested); }
            catch (Exception ex) { DiagLog.Add("NZXT " + key, ex); usable = false; }
            _nzxtAsked[path] = Environment.TickCount64;
            if (hub == null)
            {
                if (usable) NzxtUsb.Keep(path, port);   // offen behalten, sonst sperrt CAM es für uns
                else port.Dispose();
                missing++;
                continue;
            }
            lock (_orderLock)
            {
                if (token.IsCancellationRequested) { hub.Dispose(); return false; }   // App wird gerade beendet
                _nzxt[path] = hub;
                _devices = _devices.Concat(hub.Lights).ToList();
            }
            added |= hub.Lights.Count > 0;
        }

        int lost = _nzxt.Values.Count(h => !h.Connected);
        missing += lost;
        bool blocked = locked + lost > 0 && NzxtUsb.CamRuns();
        int count = _nzxt.Values.Where(h => h.Connected).Sum(h => h.Lights.Count);
        string text = blocked ? Loc.T("NZXT CAM sperrt die Lüfter – CAM beenden (Symbol unten rechts), kurz warten und wieder starten")
            : missing > 0 ? Loc.T("Gerät gefunden, antwortet aber nicht – neuer Versuch läuft von selbst")
            : count > 0 ? Loc.F($"verbunden ({count} {(count == 1 ? Loc.T("Gerät") : Loc.T("Geräte"))})")
            : _nzxt.Count > 0 ? Loc.T("Gerät gefunden, es hängt aber kein bekanntes Licht daran") : Loc.T("nicht gefunden");
        var status = new BrandStatus("NZXT", count > 0 && !blocked, text);
        bool changed = Statuses.All(s => s != status);
        NzxtBlocked = blocked;
        if (changed) SetStatus(status);
        if (added) DevicesReplaced?.Invoke();
        else if (changed) StatusesChanged?.Invoke();
        return missing > 0;
    }

    private void CloseDirect()
    {
        foreach (var gpu in _msi) gpu.Dispose();
        try { _nzxtTask?.Wait(4000); } catch { }
        foreach (var hub in _nzxt.Values) hub.Dispose();
        NzxtUsb.Release();
    }
}
