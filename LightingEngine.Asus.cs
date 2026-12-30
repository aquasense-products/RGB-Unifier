using System.Text.RegularExpressions;

namespace RgbZentrale;

/// <summary>
/// ASUS ROG direkt per USB (AsusDirect.cs), experimentell und ab Werk aus. Läuft nur, wenn Armoury Crate keine Geräte
/// liefert und auch sonst niemand (OpenRGB) ein ASUS-Gerät steuert, sonst würden sich zwei Programme um das Licht streiten.
/// </summary>
public sealed partial class LightingEngine
{
    public static Func<List<AsusPlugged>> AsusSearch = AsusUsb.Plugged;   // nur Tests ändern das

    private readonly object _asusLock = new();
    private List<AsusPlugged> _asusPlugged = new();
    private readonly List<AsusBoard> _asusBoards = new();
    private readonly List<AsusKeyboard> _asusKeyboards = new();
    private int _asusRun;   // zählt jedes Ein- und Ausschalten: Eine Suche von vorher zählt dann nicht mehr
    private bool _asusStarted, _asusClosed;

    /// <summary>Vor Start() aus den Einstellungen gesetzt, danach nur über <see cref="SetAsusDirect"/>.</summary>
    public bool AsusDirectOn;
    public int[] AsusHeaderLeds = Array.Empty<int>();
    /// <summary>Unterstütztes ASUS-Gerät steckt und wird von niemand anderem gesteuert.</summary>
    public bool AsusDirectOffered { get; private set; }

    /// <summary>ARGB-Anschlüsse des Mainboards; 0 = kein Mainboard oder noch nicht verbunden.</summary>
    public int AsusHeaders { get { lock (_asusLock) return _asusBoards.Sum(b => b.Info.Headers); } }
    public bool AsusBoardPlugged => _asusPlugged.Any(p => AsusUsb.BoardIds.Contains(p.ProductId));

    /// <summary>Aufrufen, sobald feststeht, dass Armoury Crate keine Geräte liefert.</summary>
    public void CheckAsusDirect()
    {
        bool taken = Devices.Any(d => d is not (AsusBoardPart or AsusKeyboard) && Regex.IsMatch($"{d.Manufacturer} {d.Name}", @"\b(ASUS|ROG)\b", RegexOptions.IgnoreCase));
        lock (_asusLock)
        {
            if (_asusClosed) return;   // App wird gerade beendet
            _asusPlugged = taken ? new() : AsusSearch();
            foreach (var second in _asusPlugged.Where(p => AsusUsb.BoardIds.Contains(p.ProductId)).Skip(1).ToList()) _asusPlugged.Remove(second);   // die LED-Zahlen gelten für ein Mainboard
            AsusDirectOffered = _asusPlugged.Count > 0;
        }
        if (AsusDirectOffered) SessionLog.Write($"ASUS direkt: {string.Join(", ", _asusPlugged.Select(p => $"{p.ProductId:X4}"))} steckt, eingeschaltet: {AsusDirectOn}");
        if (AsusDirectOffered && AsusDirectOn) StartAsusDirect();
    }

    /// <summary>Ein- oder ausschalten und LEDs je ARGB-Anschluss setzen.</summary>
    public void SetAsusDirect(bool on, IReadOnlyList<int> headerLeds)
    {
        AsusHeaderLeds = headerLeds.ToArray();
        AsusDirectOn = on;
        if (!AsusDirectOffered) return;
        if (!on) { StopAsusDirect(wait: false); return; }
        if (!_asusStarted) { StartAsusDirect(); return; }
        lock (_asusLock)
        {
            if (_asusBoards.Count == 0) return;
            var old = _asusBoards.SelectMany(b => b.Parts).ToList();
            ReplaceDevices(_asusBoards.SelectMany(b => b.SetHeaders(AsusHeaderLeds)).ToList<DeviceEntry>(), old);
        }
        ShowAsusStatus();
        DevicesReplaced?.Invoke();
    }

    /// <summary>Nach dem Energiesparen: Die Geräte haben den Direktmodus vergessen, also alles neu schicken.</summary>
    public void RefreshAsusDirect() => Task.Delay(3000).ContinueWith(_ =>
    {
        lock (_asusLock)
        {
            foreach (var b in _asusBoards) b.Refresh();
            foreach (var k in _asusKeyboards) k.Refresh();
        }
    });

    private void StartAsusDirect()
    {
        int run;
        List<AsusPlugged> open;
        lock (_asusLock)
        {
            if (_asusClosed) return;
            (run, _asusStarted, open) = (++_asusRun, true, _asusPlugged.ToList());
        }
        SetStatus(new BrandStatus("ASUS", false, Loc.T("verbinde direkt per USB …")));
        Task.Run(() =>
        {
            for (int round = 0; round < 3 && open.Count > 0; round++)
            {
                if (round > 0) Thread.Sleep(AsusConnection.RetryMs[0]);
                var boards = new List<AsusBoard>();
                var keyboards = new List<AsusKeyboard>();
                foreach (var p in open.ToList())
                {
                    if (Volatile.Read(ref _asusRun) != run) return;
                    try
                    {
                        if (AsusUsb.BoardIds.Contains(p.ProductId)) boards.Add(AsusBoard.Find(p.Connect, AsusHeaderLeds));
                        else keyboards.Add(AsusKeyboard.Find(p.ProductId, p.Connect));
                        open.Remove(p);
                    }
                    catch (Exception ex) { DiagLog.Add($"ASUS direkt {p.ProductId:X4}", ex); }
                }
                if (boards.Count + keyboards.Count == 0) continue;
                lock (_asusLock)
                {
                    if (_asusRun != run) return;   // inzwischen ausgeschaltet; gestartet ist noch nichts
                    foreach (var b in boards) { b.SetHeaders(AsusHeaderLeds); b.Failed += AsusFailed; b.Start(); }
                    foreach (var k in keyboards) { k.Failed += AsusFailed; k.Start(); }
                    _asusBoards.AddRange(boards);
                    _asusKeyboards.AddRange(keyboards);
                    ReplaceDevices(boards.SelectMany(b => b.Parts).Concat<DeviceEntry>(keyboards).ToList());
                }
                ShowAsusStatus();
                DevicesReplaced?.Invoke();
            }
            if (open.Count == 0 || Volatile.Read(ref _asusRun) != run) return;
            ShowAsusStatus();
            StatusesChanged?.Invoke();
        });
    }

    private void AsusFailed() { ShowAsusStatus(); StatusesChanged?.Invoke(); }

    private void ShowAsusStatus()
    {
        int count;
        lock (_asusLock)
        {
            if (!_asusStarted) return;
            count = _asusBoards.Where(b => b.Problem == null).Sum(b => b.Parts.Count) + _asusKeyboards.Count(k => k.Problem == null);
        }
        SetStatus(count > 0
            ? new BrandStatus("ASUS", true, Loc.F($"direkt verbunden ({count} {(count == 1 ? Loc.T("Gerät") : Loc.T("Geräte"))})"))
            : new BrandStatus("ASUS", false, Loc.T("gefunden, antwortet aber nicht wie erwartet – bitte einen Fehlerbericht schicken")));
    }

    /// <param name="wait">beim Beenden der App warten, bis alle Verbindungen zu sind</param>
    private void StopAsusDirect(bool wait)
    {
        List<IDisposable> gone;
        lock (_asusLock)
        {
            _asusRun++;
            _asusClosed |= wait;
            if (!_asusStarted) return;
            _asusStarted = false;
            gone = _asusBoards.Concat<IDisposable>(_asusKeyboards).ToList();
            ReplaceDevices(new(), _asusBoards.SelectMany(b => b.Parts).Concat<DeviceEntry>(_asusKeyboards).ToList());
            _asusBoards.Clear();
            _asusKeyboards.Clear();
        }
        var closing = Task.WhenAll(gone.Select(g => Task.Run(g.Dispose)));
        if (wait) { closing.Wait(4000); return; }
        SetStatus(new BrandStatus("ASUS", false, Loc.T("ASUS ROG gefunden, aber nicht eingeschaltet")));
        DevicesReplaced?.Invoke();
    }

    /// <summary>Für den Fehlerbericht: was die Geräte gemeldet haben (nur wenn eingeschaltet, sonst wurde nie gefragt).</summary>
    public IEnumerable<string> AsusDirectInfo()
    {
        lock (_asusLock)
        {
            var lines = new List<string>();
            foreach (var b in _asusBoards)
            {
                var i = b.Info;
                lines.Add($"Mainboard: Firmware {i.Firmware}, Onboard {i.Onboard} LEDs (Kanal {string.Join(" ", i.BoardChannels)}), Header {i.Headers} (Kanal {string.Join(" ", i.HeaderChannels)}), "
                    + $"eingetragen {string.Join("/", AsusHeaderLeds)}, läuft: {b.Live}, Problem: {b.Problem ?? "keins"}");
                foreach (var row in i.Table.Chunk(20)) lines.Add("  Konfiguration: " + string.Join(" ", row.Select(v => v.ToString("X2"))));
            }
            foreach (var k in _asusKeyboards) lines.Add($"{k.Name}: {k.LedCount} LEDs, läuft: {k.Live}, Problem: {k.Problem ?? "keins"}");
            return lines;
        }
    }
}
