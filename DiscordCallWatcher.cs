using System.IO;
using System.Text.RegularExpressions;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace RgbZentrale;

/// <summary>
/// Erkennt eingehende Discord-Anrufe an der Windows-Benachrichtigung, die Discord dafür zeigt.
/// Schaut jede Sekunde ins Info-Center: Kommt von Discord eine Meldung mit "Anruf", "ruft dich an",
/// "incoming call" o. Ä., klingelt es – bis die Meldung verschwindet, höchstens 30 Sekunden lang.
/// Es wird nur der Text von Discord-Meldungen geprüft; andere Apps werden übersprungen.
/// </summary>
public sealed class DiscordCallWatcher : IDisposable
{
    private static readonly Regex CallWords = new(
        @"anruf|ruft (dich )?an|klingelt|eingehend|incoming (voice |video |audio )?call|is calling|calling you|call from|ringing",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public const double MaxRingSeconds = 30;
    private readonly CancellationTokenSource _cts = new();
    private readonly string _logPath;
    public event Action<bool>? RingingChanged;   // true = klingelt, false = vorbei
    public string Status { get; private set; } = Loc.T("startet …");

    public DiscordCallWatcher(string logPath)
    {
        _logPath = logPath;
        _ = Task.Run(() => Loop(_cts.Token));
        _ = Task.Run(() => SoundLoop(_cts.Token));
    }

    // Zwei Wege können "es klingelt" melden; das Licht klingelt, solange einer davon klingelt
    private bool _toastRinging, _soundRinging, _reported;
    private readonly object _ringLock = new();

    private void SetSource(bool fromSound, bool ringing)
    {
        bool changed;
        bool now;
        lock (_ringLock)
        {
            if (fromSound) _soundRinging = ringing; else _toastRinging = ringing;
            now = _toastRinging || _soundRinging;
            changed = now != _reported;
            _reported = now;
        }
        if (changed) RingingChanged?.Invoke(now);
    }

    // ======================================================================
    // Weg 1: Klingelton. Discord zeigt Anrufe nur im eigenen Fenster, nicht als Windows-Meldung.
    // Beim eingehenden Anruf spielt Discord aber den Klingelton – und das Mikrofon ist noch zu.
    // Ist man schon in einem Gespräch, hält Discord das Mikrofon offen. Nachrichten-Töne sind kürzer als 1 s.
    // ======================================================================

    private const double TickSeconds = 0.25;
    private const double GapSeconds = 2.2;          // Pause im Klingelton, die noch dazugehört
    private const double MinRingSeconds = 2.5;      // so lange muss es tönen, bis es als Anruf zählt
    private const double MinSoundSeconds = 1.2;     // davon wirklich hörbar
    private const double StopAfterSilence = 2.6;    // Ton weg → Anruf vorbei (angenommen/abgelehnt/verpasst)
    private const double AfterCallSeconds = 3;      // nach dem Auflegen kurz weghören
    public const double MaxSoundRing = 60;

    private readonly Dictionary<uint, bool> _discordPids = new();

    /// <summary>Programm, dessen Ton zählt (Discord, DiscordPTB, DiscordCanary). Nur zum Testen änderbar.</summary>
    public static string ProcessPrefix { get; set; } = "Discord";

    private bool IsDiscordPid(uint pid)
    {
        if (pid == 0) return false;
        if (_discordPids.TryGetValue(pid, out bool known)) return known;
        bool yes;
        try { yes = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName.StartsWith(ProcessPrefix, StringComparison.OrdinalIgnoreCase); }
        catch { yes = false; }
        if (_discordPids.Count > 200) _discordPids.Clear();
        _discordPids[pid] = yes;
        return yes;
    }

    private async Task SoundLoop(CancellationToken token)
    {
        var enumerator = new NAudio.CoreAudioApi.MMDeviceEnumerator();
        var render = new List<NAudio.CoreAudioApi.MMDevice>();
        var capture = new List<NAudio.CoreAudioApi.MMDevice>();
        int tick = 0;
        double lastMic = -99;
        double burstStart = -1, lastSound = -1, soundTime = 0, ringStart = 0;
        bool ringing = false;
        var clock = System.Diagnostics.Stopwatch.StartNew();

        while (!token.IsCancellationRequested)
        {
            try
            {
                // Geräte alle 5 s neu holen (Headset an/aus), Sitzungen jede Sekunde
                if (tick % 20 == 0)
                {
                    foreach (var d in render.Concat(capture)) d.Dispose();
                    render = enumerator.EnumerateAudioEndPoints(NAudio.CoreAudioApi.DataFlow.Render, NAudio.CoreAudioApi.DeviceState.Active).ToList();
                    capture = enumerator.EnumerateAudioEndPoints(NAudio.CoreAudioApi.DataFlow.Capture, NAudio.CoreAudioApi.DeviceState.Active).ToList();
                }
                bool refresh = tick % 4 == 0;
                tick++;

                double peak = 0;
                foreach (var dev in render)
                {
                    var mgr = dev.AudioSessionManager;
                    if (refresh) mgr.RefreshSessions();
                    var sessions = mgr.Sessions;
                    for (int i = 0; i < sessions.Count; i++)
                    {
                        var s = sessions[i];
                        if (IsDiscordPid(s.GetProcessID)) peak = Math.Max(peak, s.AudioMeterInformation.MasterPeakValue);
                    }
                }
                bool mic = false;
                foreach (var dev in capture)
                {
                    var mgr = dev.AudioSessionManager;
                    if (refresh) mgr.RefreshSessions();
                    var sessions = mgr.Sessions;
                    for (int i = 0; i < sessions.Count && !mic; i++)
                    {
                        var s = sessions[i];
                        if (s.State == NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateActive && IsDiscordPid(s.GetProcessID)) mic = true;
                    }
                }

                double now = clock.Elapsed.TotalSeconds;
                bool sound = peak > 0.003;
                if (sound)
                {
                    if (burstStart < 0 || now - lastSound > GapSeconds) { burstStart = now; soundTime = 0; }
                    lastSound = now;
                    soundTime += TickSeconds;
                }
                else if (burstStart >= 0 && now - lastSound > GapSeconds)
                {
                    if (!ringing && lastSound - burstStart >= 0.5)
                        Log("Ton", $"Discord-Ton {lastSound - burstStart + TickSeconds:0.0} s, Mikrofon {(mic ? "an (Gespräch)" : "aus")} – kein Anruf");
                    burstStart = -1;
                }

                // Ton aus einem laufenden Gespräch zählt nie als Klingeln – auch nicht der Rest beim Auflegen
                if (mic) lastMic = now;
                bool afterCall = now - lastMic < AfterCallSeconds;
                if (afterCall && !ringing) burstStart = -1;

                if (!ringing && burstStart >= 0 && lastSound - burstStart >= MinRingSeconds && soundTime >= MinSoundSeconds)
                {
                    ringing = true;
                    ringStart = now;
                    Log("ANRUF", "Discord-Klingelton erkannt");
                    SetSource(fromSound: true, true);
                }
                else if (ringing)
                {
                    string? why = mic ? "angenommen (Mikrofon an)"
                        : now - lastSound > StopAfterSilence ? "Klingelton vorbei"
                        : now - ringStart > MaxSoundRing ? "nach 60 s beendet" : null;
                    if (why != null)
                    {
                        ringing = false;
                        burstStart = -1;
                        Log("Ende", "Anruf " + why);
                        SetSource(fromSound: true, false);
                    }
                }
            }
            catch
            {
                // Audiogerät gerade weg (z. B. Headset abgesteckt) – Geräte beim nächsten Mal neu holen
                tick = 0;
            }

            try { await Task.Delay(TimeSpan.FromSeconds(TickSeconds), token); } catch { break; }
        }
        foreach (var d in render.Concat(capture)) d.Dispose();
        enumerator.Dispose();
    }

    private async Task Loop(CancellationToken token)
    {
        UserNotificationListener listener;
        try
        {
            listener = UserNotificationListener.Current;
            var access = await listener.RequestAccessAsync();
            if (access != UserNotificationListenerAccessStatus.Allowed)
            {
                Status = Loc.T("aktiv – hört auf den Discord-Klingelton");
                return;
            }
        }
        catch (Exception ex)
        {
            Status = Loc.T("aktiv – hört auf den Discord-Klingelton"); _ = ex;
            return;
        }
        Status = Loc.T("aktiv – hört auf den Discord-Klingelton");

        HashSet<uint>? seen = null;
        var ringing = new HashSet<uint>();
        DateTime ringStart = DateTime.MinValue;

        while (!token.IsCancellationRequested)
        {
            try
            {
                var notes = await listener.GetNotificationsAsync(NotificationKinds.Toast);
                var ids = new HashSet<uint>();
                foreach (var n in notes)
                {
                    ids.Add(n.Id);
                    if (seen == null || seen.Contains(n.Id)) continue;   // beim Start vorhandene Meldungen ignorieren
                    if (!IsDiscord(n)) continue;

                    string text = Text(n);
                    bool call = CallWords.IsMatch(text);
                    Log(call ? "ANRUF" : "Meldung", call ? "Windows-Meldung erkannt" : "Windows-Meldung, kein Anruf");   // nie den Text: das kann eine private Nachricht sein
                    if (call)
                    {
                        if (ringing.Count == 0) { ringStart = DateTime.Now; SetSource(fromSound: false, true); }
                        ringing.Add(n.Id);
                    }
                }

                // Anruf vorbei: Meldung weg (angenommen/abgelehnt) oder zu lange
                if (ringing.Count > 0)
                {
                    ringing.IntersectWith(ids);
                    if (ringing.Count == 0 || (DateTime.Now - ringStart).TotalSeconds > MaxRingSeconds)
                    {
                        ringing.Clear();
                        SetSource(fromSound: false, false);
                    }
                }
                seen = ids;
            }
            catch { /* Info-Center kurz nicht erreichbar – gleich nochmal */ }

            try { await Task.Delay(1000, token); } catch { break; }
        }
    }

    private static bool IsDiscord(UserNotification n)
    {
        try { return n.AppInfo.DisplayInfo.DisplayName.Contains("Discord", StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }

    private static string Text(UserNotification n)
    {
        try
        {
            var binding = n.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric);
            return binding == null ? "" : string.Join(" ", binding.GetTextElements().Select(t => t.Text));
        }
        catch { return ""; }
    }

    /// <summary>
    /// Merkt sich, wann zuletzt etwas von Discord kam und ob es als Anruf zählte (nur auf diesem PC), falls ein Anruf mal nicht erkannt wird.
    /// Höchstens 40 Zeilen, nie Namen oder Texte aus den Meldungen.
    /// </summary>
    private readonly object _logLock = new();

    private void Log(string kind, string text)
    {
        lock (_logLock)
        try
        {
            string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} | {kind} | {(text.Length > 100 ? text[..100] + "…" : text)}";
            Directory.CreateDirectory(Path.GetDirectoryName(_logPath)!);
            var lines = File.Exists(_logPath) ? File.ReadAllLines(_logPath).TakeLast(39).ToList() : new List<string>();
            lines.Add(line);
            File.WriteAllLines(_logPath, lines);
        }
        catch { }
    }

    /// <summary>Bis 1.12.0 stand der Text der Meldungen im Protokoll, auch von privaten Nachrichten. So ein altes Protokoll wird einmal gelöscht.</summary>
    public static void ForgetOldTexts(string logPath)
    {
        try
        {
            if (File.Exists(logPath) && File.ReadAllText(logPath).Contains("| Windows-Meldung: ")) File.Delete(logPath);
        }
        catch { }   // gerade gesperrt: beim nächsten Start
    }

    public void Dispose() => _cts.Cancel();
}

/// <summary>Trägt die App in den Windows-Autostart ein (nur für den aktuellen Benutzer).</summary>
public static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "RGB Unifier";
    public const string Flag = "--autostart";

    public static bool IsEnabled
    {
        get
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(Name) is string;
        }
    }

    public static void Set(bool on)
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) key.SetValue(Name, $"\"{Environment.ProcessPath}\" {Flag}");
        else key.DeleteValue(Name, false);
    }
}
