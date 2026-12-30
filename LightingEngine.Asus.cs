using System.Text.RegularExpressions;

namespace RgbZentrale;

/// <summary>
/// ASUS ROG direkt per USB (AsusDirect.cs), experimentell und ab Werk aus. Läuft nur, wenn Armoury Crate keine Geräte
/// liefert und nicht läuft und auch sonst niemand (OpenRGB) ein ASUS-Gerät steuert, sonst würden sich zwei Programme um das Licht streiten.
/// </summary>
public sealed partial class LightingEngine
{
    public static Func<List<AsusPlugged>> AsusSearch = AsusUsb.Plugged;   // nur Tests ändern das
    public static Func<bool> AsusArmoury = AsusAuraDevice.ArmouryCrateRuns;

    /// <summary>Angestecktes Gerät, das noch nicht (oder nicht passend) geantwortet hat.</summary>
    private sealed class AsusPending(AsusPlugged plugged)
    {
        public readonly AsusPlugged Plugged = plugged;
        public AsusState State;
        public int Refused;
        public bool IsBoard => AsusUsb.BoardIds.Contains(Plugged.ProductId);
    }

    // Alles hier unter dieser Sperre, auch der Status: So kann eine späte Meldung keinen neueren Stand überschreiben
    private readonly object _asusLock = new();
    private List<AsusPlugged> _asusPlugged = new();
    private readonly List<AsusPending> _asusPending = new();
    private readonly List<AsusBoard> _asusBoards = new();
    private readonly List<AsusKeyboard> _asusKeyboards = new();
    private int _asusRun;   // zählt jede Suche: Eine ältere hört dann auf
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
        if (AsusDirectOffered && AsusDirectOn) SetAsusDirect(true, AsusHeaderLeds);
    }

    /// <summary>
    /// Ein- oder ausschalten und LEDs je ARGB-Anschluss setzen. Geräte, die gerade nicht laufen, werden dabei sofort neu versucht.
    /// Läuft Armoury Crate, bleibt die direkte Steuerung aus; geprüft wird das nur hier (beim Start und bei „Übernehmen“).
    /// </summary>
    public void SetAsusDirect(bool on, IReadOnlyList<int> headerLeds)
    {
        AsusHeaderLeds = headerLeds.ToArray();
        AsusDirectOn = on;
        if (!AsusDirectOffered) return;
        if (!on) { StopAsusDirect(Loc.T("ASUS ROG gefunden, aber nicht eingeschaltet")); return; }
        if (AsusArmoury()) { StopAsusDirect(Loc.T("Armoury Crate läuft, direkte Steuerung pausiert")); return; }
        bool replaced;
        lock (_asusLock)
        {
            if (_asusClosed) return;
            replaced = _asusStarted;
            if (!_asusStarted)
            {
                _asusStarted = true;
                _asusPending.AddRange(_asusPlugged.Select(p => new AsusPending(p)));
            }
            else
            {
                var old = _asusBoards.SelectMany(b => b.Parts).ToList();
                ReplaceDevices(_asusBoards.SelectMany(b => b.SetHeaders(AsusHeaderLeds)).ToList<DeviceEntry>(), old);
                foreach (var b in _asusBoards.Where(b => b.State != AsusState.Ready)) b.Refresh();
                foreach (var k in _asusKeyboards.Where(k => k.State != AsusState.Ready)) k.Refresh();
                foreach (var p in _asusPending) (p.State, p.Refused) = (AsusState.Connecting, 0);
            }
            ShowAsusStatus();
            if (_asusPending.Count > 0)
            {
                int run = ++_asusRun;
                Task.Run(() => FindAsus(run));
            }
        }
        if (replaced) DevicesReplaced?.Invoke(); else StatusesChanged?.Invoke();
    }

    /// <summary>Nach dem Energiesparen: Die Geräte haben den Direktmodus vergessen, also alles neu schicken.</summary>
    public void RefreshAsusDirect() => Task.Delay(AsusConnection.Delay(0)).ContinueWith(_ =>
    {
        lock (_asusLock)
        {
            foreach (var b in _asusBoards) b.Refresh();
            foreach (var k in _asusKeyboards) k.Refresh();
        }
    });

    /// <summary>Fragt die Geräte ab, mit wachsendem Abstand, bis alle da sind oder dreimal falsch geantwortet haben. Eine schlafende Funktastatur kann Stunden brauchen.</summary>
    private void FindAsus(int run)
    {
        for (int round = 0; ; round++)
        {
            for (long until = round == 0 ? 0 : Environment.TickCount64 + AsusConnection.Delay(round - 1); Environment.TickCount64 < until; Thread.Sleep(50))
                if (Volatile.Read(ref _asusRun) != run) return;
            List<AsusPending> open;
            lock (_asusLock) open = _asusRun != run ? new() : _asusPending.Where(p => p.State != AsusState.Failed).ToList();
            if (open.Count == 0) return;

            var boards = new List<AsusBoard>();
            var keyboards = new List<AsusKeyboard>();
            var result = new List<(AsusPending Device, AsusState State, int Refused)>();
            foreach (var p in open)
            {
                if (Volatile.Read(ref _asusRun) != run) return;
                int refused = p.Refused;
                try
                {
                    if (p.IsBoard) boards.Add(AsusBoard.Find(p.Plugged.Connect, AsusHeaderLeds));
                    else keyboards.Add(AsusKeyboard.Find(p.Plugged.ProductId, p.Plugged.Connect));
                    result.Add((p, AsusState.Ready, 0));
                }
                catch (Exception ex)
                {
                    DiagLog.Add($"ASUS direkt {p.Plugged.ProductId:X4}", ex);
                    result.Add((p, AsusConnection.Judge(ex, ref refused), refused));
                }
            }
            lock (_asusLock)
            {
                if (_asusRun != run) return;   // inzwischen ausgeschaltet oder neu gestartet; gesendet ist noch nichts
                foreach (var (p, state, refused) in result)
                    if (state == AsusState.Ready) _asusPending.Remove(p); else (p.State, p.Refused) = (state, refused);
                foreach (var b in boards) { b.SetHeaders(AsusHeaderLeds); b.Changed += AsusChanged; }
                foreach (var k in keyboards) k.Changed += AsusChanged;
                _asusBoards.AddRange(boards);
                _asusKeyboards.AddRange(keyboards);
                ReplaceDevices(boards.SelectMany(b => b.Parts).Concat<DeviceEntry>(keyboards).ToList());
                ShowAsusStatus();
                foreach (var b in boards) b.Start();
                foreach (var k in keyboards) k.Start();
            }
            if (boards.Count + keyboards.Count > 0) DevicesReplaced?.Invoke(); else StatusesChanged?.Invoke();
        }
    }

    private void AsusChanged()
    {
        lock (_asusLock) ShowAsusStatus();
        StatusesChanged?.Invoke();
    }

    /// <summary>Nur unter _asusLock aufrufen.</summary>
    private void ShowAsusStatus()
    {
        if (!_asusStarted) return;   // inzwischen ausgeschaltet
        var states = _asusBoards.Select(b => (Board: true, b.State)).Concat(_asusKeyboards.Select(k => (Board: false, k.State)))
            .Concat(_asusPending.Select(p => (Board: p.IsBoard, p.State))).ToList();
        int count = _asusBoards.Where(b => b.State == AsusState.Ready).Sum(b => b.Parts.Count) + _asusKeyboards.Count(k => k.State == AsusState.Ready);
        bool empty = _asusBoards.Any(b => b.State == AsusState.Ready && b.Parts.Count == 0);

        string? note = states.Any(s => s.State == AsusState.Failed) ? Loc.T("gefunden, antwortet aber nicht wie erwartet – bitte einen Fehlerbericht schicken")
            : states.Contains((false, AsusState.Silent)) ? Loc.T("Tastatur wartet auf Antwort – bitte eine Taste drücken")
            : states.Contains((true, AsusState.Silent)) ? Loc.T("Mainboard antwortet nicht, neuer Versuch folgt")
            : states.Any(s => s.State == AsusState.Gone) ? Loc.T("nicht angesteckt oder gerade belegt, neuer Versuch folgt")
            : states.Any(s => s.State == AsusState.Connecting) ? Loc.T("verbinde direkt per USB …")
            : empty ? Loc.T("verbunden, bitte LED-Zahlen eintragen") : null;
        string text = count == 0 ? note ?? "" : Loc.F($"direkt verbunden ({count} {(count == 1 ? Loc.T("Gerät") : Loc.T("Geräte"))})") + (note == null ? "" : "; " + note);
        SetStatus(new BrandStatus("ASUS", count > 0 || empty, text));
    }

    /// <param name="status">Text danach; null = App wird beendet: warten, bis alle Verbindungen zu sind</param>
    private void StopAsusDirect(string? status)
    {
        List<IDisposable> gone;
        lock (_asusLock)
        {
            _asusRun++;
            _asusStarted = false;
            _asusClosed |= status == null;
            gone = _asusBoards.Concat<IDisposable>(_asusKeyboards).ToList();
            if (gone.Count > 0) ReplaceDevices(new(), _asusBoards.SelectMany(b => b.Parts).Concat<DeviceEntry>(_asusKeyboards).ToList());
            _asusBoards.Clear();
            _asusKeyboards.Clear();
            _asusPending.Clear();
            if (status != null) SetStatus(new BrandStatus("ASUS", false, status));
        }
        var closing = Task.WhenAll(gone.Select(g => Task.Run(g.Dispose)));
        if (status == null) { closing.Wait(4000); return; }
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
                    + $"eingetragen {string.Join("/", AsusHeaderLeds)}, Zustand {b.State}, läuft: {b.Live}, Problem: {b.Problem ?? "keins"}");
                foreach (var row in i.Table.Chunk(20)) lines.Add("  Konfiguration: " + string.Join(" ", row.Select(v => v.ToString("X2"))));
            }
            foreach (var k in _asusKeyboards) lines.Add($"{k.Name}: {k.LedCount} LEDs, Zustand {k.State}, läuft: {k.Live}, Problem: {k.Problem ?? "keins"}");
            foreach (var p in _asusPending) lines.Add($"{p.Plugged.ProductId:X4}: noch nicht verbunden, Zustand {p.State}");
            return lines;
        }
    }
}
