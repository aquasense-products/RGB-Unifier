using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Automation;
using RGB.NET.Core;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace RgbZentrale;

// ==========================================================================
// PC-Auslastung: CPU (wie beim Effekt) + Grafikkarte über die Windows-Leistungsindikatoren
// ==========================================================================

/// <summary>
/// Misst jede Sekunde CPU- und GPU-Auslastung (0…1). Die GPU-Auslastung wird wie im Task-Manager
/// berechnet: pro Grafik-Einheit (3D, Video, Kopieren …) alle Programme zusammengezählt, davon die höchste.
/// </summary>
public sealed class PcLoadMeter : IDisposable
{
    private readonly CpuMeter _cpu = new();
    private readonly Timer _timer;
    private readonly object _lock = new();
    private IntPtr _query, _counter;
    private bool _gpuOk;

    public double Cpu => _cpu.Load;
    public double Gpu { get; private set; }

    public PcLoadMeter()
    {
        try
        {
            if (PdhOpenQuery(null, IntPtr.Zero, out _query) == 0 &&
                PdhAddEnglishCounter(_query, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out _counter) == 0)
            {
                PdhCollectQueryData(_query);
                _gpuOk = true;
            }
        }
        catch { _gpuOk = false; }
        _timer = new Timer(_ => Tick(), null, 1000, 1000);
    }

    private void Tick()
    {
        if (!_gpuOk || !Monitor.TryEnter(_lock)) return;
        try
        {
            if (PdhCollectQueryData(_query) != 0) return;
            uint size = 0;
            int status = PdhGetFormattedCounterArray(_counter, FmtDouble | FmtNoCap100, ref size, out uint count, IntPtr.Zero);
            if (status != PdhMoreData || size == 0) return;
            IntPtr buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                if (PdhGetFormattedCounterArray(_counter, FmtDouble | FmtNoCap100, ref size, out count, buffer) != 0) return;
                var perEngine = new Dictionary<string, double>();
                int itemSize = IntPtr.Size == 8 ? 24 : 16;
                for (int i = 0; i < count; i++)
                {
                    IntPtr item = buffer + i * itemSize;
                    string name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(item)) ?? "";
                    int cstatus = Marshal.ReadInt32(item, IntPtr.Size);
                    if (cstatus != 0 && cstatus != 1) continue;
                    double value = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item, IntPtr.Size + 8));
                    int at = name.IndexOf("engtype_", StringComparison.OrdinalIgnoreCase);
                    string engine = at >= 0 ? name[(at + 8)..] : "?";
                    perEngine[engine] = perEngine.GetValueOrDefault(engine) + value;
                }
                double load = perEngine.Count == 0 ? 0 : Math.Clamp(perEngine.Values.Max() / 100, 0, 1);
                Gpu += (load - Gpu) * 0.5;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        catch { }
        finally { Monitor.Exit(_lock); }
    }

    public void Dispose()
    {
        _timer.Dispose();
        _cpu.Dispose();
        lock (_lock)
        {
            if (_query != IntPtr.Zero) PdhCloseQuery(_query);
            _query = IntPtr.Zero;
            _gpuOk = false;
        }
    }

    private const uint FmtDouble = 0x200, FmtNoCap100 = 0x8000;
    private const int PdhMoreData = unchecked((int)0x800007D2);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern int PdhOpenQuery(string? source, IntPtr user, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern int PdhAddEnglishCounter(IntPtr query, string path, IntPtr user, out IntPtr counter);
    [DllImport("pdh.dll")] private static extern int PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhGetFormattedCounterArrayW")]
    private static extern int PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint size, out uint count, IntPtr buffer);
    [DllImport("pdh.dll")] private static extern int PdhCloseQuery(IntPtr query);
}

// ==========================================================================
// Mikrofon stumm: Windows/Headset + Discord-Knopf
// ==========================================================================

/// <summary>
/// Prüft, ob das Mikrofon stumm ist: in Windows (bzw. am Headset, wenn es das an Windows meldet)
/// oder über den Stumm-Knopf in Discord. Discord wird über die Windows-Bedienungshilfe gelesen –
/// dasselbe, was Bildschirmleser nutzen; es wird nur der Zustand des Knopfs abgefragt.
/// </summary>
public sealed class MicMuteWatcher : IDisposable
{
    private static readonly Regex MuteName = new(@"^(mute|unmute|stummschalten|stummschaltung aufheben)$", RegexOptions.IgnoreCase);
    private static readonly Regex DeafenName = new(@"^(deafen|undeafen)$|taub|ausgabe", RegexOptions.IgnoreCase);

    private readonly CancellationTokenSource _cts = new();
    public volatile bool Muted;
    public string Status { get; private set; } = "startet …";
    public event Action<bool>? Changed;

    public MicMuteWatcher() => _ = Task.Run(() => Loop(_cts.Token));

    private async Task Loop(CancellationToken token)
    {
        var enumerator = new NAudio.CoreAudioApi.MMDeviceEnumerator();
        NAudio.CoreAudioApi.MMDevice? comm = null, console = null;
        AutomationElement? mute = null, deafen = null;
        int tick = 0;

        while (!token.IsCancellationRequested)
        {
            bool windows = false, discord = false, discordSeen = false;

            // 1) Windows / Headset
            try
            {
                if (tick % 15 == 0)
                {
                    comm?.Dispose(); console?.Dispose();
                    comm = TryDefault(enumerator, NAudio.CoreAudioApi.Role.Communications);
                    console = TryDefault(enumerator, NAudio.CoreAudioApi.Role.Console);
                }
                windows = (comm?.AudioEndpointVolume.Mute ?? false) || (console?.AudioEndpointVolume.Mute ?? false);
            }
            catch { tick = -1; }

            // 2) Discord-Knopf
            try
            {
                if (mute == null && tick % 6 == 0) (mute, deafen) = FindDiscordButtons();
                if (mute != null)
                {
                    discordSeen = true;
                    discord = IsOn(mute) || (deafen != null && IsOn(deafen));
                }
            }
            catch { mute = deafen = null; }   // Fenster zu oder neu aufgebaut – später neu suchen

            bool now = windows || discord;
            Status = (windows, discord, discordSeen) switch
            {
                (true, _, _) => "stumm (Windows/Headset)",
                (_, true, _) => "stumm (Discord)",
                (_, _, true) => "aktiv – Windows und Discord",
                _ => "aktiv – Windows (Discord-Fenster nicht offen)",
            };
            if (now != Muted) { Muted = now; Changed?.Invoke(now); }

            tick++;
            try { await Task.Delay(700, token); } catch { break; }
        }
        comm?.Dispose(); console?.Dispose();
        enumerator.Dispose();
    }

    private static NAudio.CoreAudioApi.MMDevice? TryDefault(NAudio.CoreAudioApi.MMDeviceEnumerator e, NAudio.CoreAudioApi.Role role)
    {
        try { return e.GetDefaultAudioEndpoint(NAudio.CoreAudioApi.DataFlow.Capture, role); }
        catch { return null; }
    }

    private static bool IsOn(AutomationElement button)
    {
        var toggle = (TogglePattern)button.GetCurrentPattern(TogglePattern.Pattern);
        return toggle.Current.ToggleState == ToggleState.On;
    }

    /// <summary>Sucht in allen Discord-Fenstern die Knöpfe "Mute" und "Deafen" (bzw. deutsch).</summary>
    private static (AutomationElement? Mute, AutomationElement? Deafen) FindDiscordButtons()
    {
        foreach (var hwnd in DiscordWindows())
        {
            var root = AutomationElement.FromHandle(hwnd);
            var buttons = root.FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
            AutomationElement? mute = null, deafen = null;
            foreach (AutomationElement b in buttons)
            {
                string name = b.Current.Name ?? "";
                if (!b.TryGetCurrentPattern(TogglePattern.Pattern, out _)) continue;
                if (mute == null && MuteName.IsMatch(name)) mute = b;
                else if (deafen == null && DeafenName.IsMatch(name)) deafen = b;
            }
            if (mute != null) return (mute, deafen);
        }
        return (null, null);
    }

    private static List<IntPtr> DiscordWindows()
    {
        var pids = Process.GetProcesses()
            .Where(p => p.ProcessName.StartsWith("Discord", StringComparison.OrdinalIgnoreCase))
            .Select(p => (uint)p.Id).ToHashSet();
        var result = new List<IntPtr>();
        if (pids.Count == 0) return result;
        EnumWindows((hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pids.Contains(pid) && GetWindowTextLength(hwnd) > 0) result.Add(hwnd);
            return true;
        }, IntPtr.Zero);
        return result;
    }

    public void Dispose() => _cts.Cancel();

    private delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern int GetWindowTextLength(IntPtr hwnd);
}

// ==========================================================================
// Benachrichtigungen anderer Apps (WhatsApp …)
// ==========================================================================

public sealed class NotifyRule
{
    public string App { get; set; } = "";
    public string Color { get; set; } = "#25D366";
}

/// <summary>Schaut jede Sekunde ins Info-Center; neue Meldungen von eingetragenen Apps lassen alles kurz aufblitzen.</summary>
public sealed class NotificationWatcher : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly Func<IReadOnlyList<NotifyRule>> _rules;
    public event Action<(byte R, byte G, byte B)>? Flash;
    public string Status { get; private set; } = "startet …";
    /// <summary>Apps, von denen gerade Meldungen im Info-Center liegen – zur Auswahl in der App.</summary>
    public IReadOnlyList<string> KnownApps { get; private set; } = Array.Empty<string>();

    public NotificationWatcher(Func<IReadOnlyList<NotifyRule>> rules)
    {
        _rules = rules;
        _ = Task.Run(() => Loop(_cts.Token));
    }

    private async Task Loop(CancellationToken token)
    {
        UserNotificationListener listener;
        try
        {
            listener = UserNotificationListener.Current;
            if (await listener.RequestAccessAsync() != UserNotificationListenerAccessStatus.Allowed)
            {
                Status = "kein Zugriff – Windows-Einstellungen › Datenschutz › Benachrichtigungen erlauben";
                return;
            }
        }
        catch { Status = "Windows-Benachrichtigungen nicht verfügbar"; return; }
        Status = "aktiv";

        HashSet<uint>? seen = null;
        while (!token.IsCancellationRequested)
        {
            try
            {
                var notes = await listener.GetNotificationsAsync(NotificationKinds.Toast);
                var ids = new HashSet<uint>();
                var apps = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
                var rules = _rules();
                foreach (var n in notes)
                {
                    ids.Add(n.Id);
                    string app = "";
                    try { app = n.AppInfo.DisplayInfo.DisplayName ?? ""; } catch { }
                    if (app.Length > 0) apps.Add(app);
                    if (seen == null || seen.Contains(n.Id)) continue;   // nur neue Meldungen
                    var rule = rules.FirstOrDefault(r => r.App.Length > 0 && app.Contains(r.App, StringComparison.OrdinalIgnoreCase));
                    if (rule != null) Flash?.Invoke(Settings.FromHex(rule.Color, (37, 211, 102)));
                }
                KnownApps = apps.ToList();
                seen = ids;
            }
            catch { }
            try { await Task.Delay(1000, token); } catch { break; }
        }
    }

    public void Dispose() => _cts.Cancel();
}

// ==========================================================================
// Shortcut-Helfer: welche Tasten leuchten, solange Strg bzw. Alt Gr gehalten wird
// ==========================================================================

public static class ModifierHelper
{
    public enum Held { None, Ctrl, AltGr }

    private static readonly Dictionary<(IntPtr, Held), HashSet<LedId>> Cache = new();

    public static Held Current()
    {
        bool lctrl = Down(0xA2), rctrl = Down(0xA3), lalt = Down(0xA4), ralt = Down(0xA5);
        if (ralt) return Held.AltGr;                    // Alt Gr meldet Windows als Strg links + Alt rechts
        if ((lctrl || rctrl) && !lalt) return Held.Ctrl;
        return Held.None;
    }

    /// <summary>Tasten (als LED-Namen) für die gehaltene Taste im Tastaturlayout des aktiven Fensters.</summary>
    public static HashSet<LedId> Keys(Held held)
    {
        IntPtr hkl = GetKeyboardLayout(GetWindowThreadProcessId(GetForegroundWindow(), out _));
        lock (Cache)
        {
            if (Cache.TryGetValue((hkl, held), out var set)) return set;
            set = held == Held.Ctrl ? CtrlKeys(hkl) : AltGrKeys(hkl);
            Cache[(hkl, held)] = set;
            return set;
        }
    }

    // Strg+A/C/V/X/Z/S: Buchstaben über die Windows-Tastencodes, so stimmt es auch bei QWERTZ (Z liegt dort anders)
    private static HashSet<LedId> CtrlKeys(IntPtr hkl)
    {
        var set = new HashSet<LedId>();
        foreach (char c in "ACVXZS")
        {
            uint scan = MapVirtualKeyEx(c, 0, hkl);
            foreach (var id in KeyMap.Find((int)scan, false)) { set.Add(id); break; }
        }
        return set;
    }

    // Alt Gr: jede Taste, die mit Alt Gr ein Zeichen schreibt (@ € { [ ] } \ ~ | µ ² ³ …)
    private static HashSet<LedId> AltGrKeys(IntPtr hkl)
    {
        var set = new HashSet<LedId>();
        var state = new byte[256];
        state[0x11] = state[0x12] = state[0xA2] = state[0xA5] = 0x80;   // Strg + Alt (= Alt Gr)
        var buffer = new System.Text.StringBuilder(8);
        var scans = Enumerable.Range(0x02, 0x35 - 0x02 + 1).Append(0x56);
        foreach (int scan in scans)
        {
            if (scan is 0x0E or 0x0F or 0x1C or 0x1D or 0x2A) continue;   // Rücktaste, Tab, Enter, Strg, Shift
            uint vk = MapVirtualKeyEx((uint)scan, 3, hkl);
            if (vk == 0) continue;
            buffer.Clear();
            // Flag 4: Tastaturzustand nicht verändern (sonst gehen Tottasten wie ^ kaputt)
            int n = ToUnicodeEx(vk, (uint)scan, state, buffer, buffer.Capacity, 4, hkl);
            if (n > 0 && !char.IsControl(buffer[0]))
                foreach (var id in KeyMap.Find(scan, false)) { set.Add(id); break; }
        }
        return set;
    }

    private static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll")] private static extern uint MapVirtualKeyEx(uint code, uint mapType, IntPtr hkl);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ToUnicodeEx(uint vk, uint scan, byte[] state, System.Text.StringBuilder buffer, int size, uint flags, IntPtr hkl);
}

// ==========================================================================
// Kleines Protokoll: Sperren/Entsperren und iCUE-Verbindung (zum Fehlersuchen)
// ==========================================================================

public static class SessionLog
{
    private static readonly object Lock = new();
    private static string FilePath => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RGB Unifier", "sitzung.log");

    public static void Write(string text)
    {
        lock (Lock)
        {
            try
            {
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(FilePath)!);
                var lines = System.IO.File.Exists(FilePath) ? System.IO.File.ReadAllLines(FilePath).TakeLast(79).ToList() : new List<string>();
                lines.Add($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} | {text}");
                System.IO.File.WriteAllLines(FilePath, lines);
            }
            catch { }
        }
    }
}

// ==========================================================================
// Programm-Profile und Szenen
// ==========================================================================

public sealed class AppProfile
{
    public string Process { get; set; } = "";
    public LightMode Mode { get; set; } = LightMode.Solid;
    public string Color1 { get; set; } = "#FF0000";
    public string Color2 { get; set; } = "#000000";
}

/// <summary>Nutzungsprofil: kompletter Licht-Zustand mit eigenem Namen (z. B. „Zocken“, „Arbeit“).</summary>
public sealed class UsageProfile
{
    public string Name { get; set; } = "Standard";
    public LightMode Mode { get; set; } = LightMode.RainbowWave;
    public string Color1 { get; set; } = "#00AAFF";
    public string Color2 { get; set; } = "#FF008C";
    public double Speed { get; set; } = 1;
    public double Brightness { get; set; } = 1;
    public bool Reverse { get; set; }
    public bool ShortcutKeys { get; set; }
}

/// <summary>Bis 1.5: gespeicherte Szene. Wird beim ersten Start von 1.6 in ein Nutzungsprofil umgewandelt.</summary>
public sealed class Scene
{
    public string Name { get; set; } = "";
    public LightMode Mode { get; set; } = LightMode.RainbowWave;
    public string Color1 { get; set; } = "#00AAFF";
    public string Color2 { get; set; } = "#FF008C";
    public double Speed { get; set; } = 1;
    public double Brightness { get; set; } = 1;
    public bool Reverse { get; set; }
}

/// <summary>Effekt, der wegen eines Programm-Profils gerade statt des eingestellten läuft.</summary>
public sealed record EffectOverride(string Name, LightMode Mode, (byte R, byte G, byte B) C1, (byte R, byte G, byte B) C2);

/// <summary>
/// Programm-Profile: schaut zweimal pro Sekunde, welches Fenster gerade vorne ist. Hat dessen Programm ein Profil,
/// läuft dessen Effekt – sonst wieder das normale Licht. So konkurrieren mehrere Profile nie miteinander:
/// es zählt nur das Programm, das du gerade benutzt.
/// </summary>
public sealed class ProfileWatcher : IDisposable
{
    private readonly Timer _timer;
    private readonly Func<IReadOnlyList<AppProfile>> _profiles;
    private string? _current;
    public event Action<AppProfile?>? Changed;

    public ProfileWatcher(Func<IReadOnlyList<AppProfile>> profiles)
    {
        _profiles = profiles;
        _timer = new Timer(_ => Tick(), null, 300, 500);
    }

    public void Recheck() { _current = "\0"; Tick(); }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    /// <summary>Name des Programms, dessen Fenster gerade vorne ist (ohne .exe), sonst null.</summary>
    public static string? ForegroundProcess()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return null;
        GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0) return null;
        try { using var p = Process.GetProcessById((int)pid); return p.ProcessName; }
        catch { return null; }
    }

    private int _busy;
    private void Tick()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            var profiles = _profiles();
            AppProfile? hit = null;
            if (profiles.Count > 0 && ForegroundProcess() is string fg)
                hit = profiles.FirstOrDefault(p => p.Process.Equals(fg, StringComparison.OrdinalIgnoreCase));
            string? key = hit == null ? null : $"{hit.Process}|{hit.Mode}|{hit.Color1}|{hit.Color2}";
            if (key != _current)
            {
                _current = key;
                Changed?.Invoke(hit);
            }
        }
        catch { }
        finally { Interlocked.Exchange(ref _busy, 0); }
    }

    public void Dispose() => _timer.Dispose();
}
