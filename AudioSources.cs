using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;

namespace RgbZentrale;

/// <summary>Welche Programme die Musik-Effekte hören.</summary>
public enum MusicSource { NoCalls, MusicOnly, Everything }

/// <summary>Welches Programm ist ein Anruf-Programm, welches spielt Musik?</summary>
public static class AudioApps
{
    private static readonly string[] Calls =
    {
        "Discord", "Teams", "ms-teams", "Zoom", "Skype", "ts3client", "TeamSpeak", "mumble", "WhatsApp", "Signal", "Telegram",
        "slack", "Webex", "CiscoCollabHost", "FaceTime", "Viber", "Vesktop", "Guilded", "Element",
    };

    private static readonly string[] Music =
    {
        "Spotify", "AppleMusic", "iTunes", "TIDAL", "Deezer", "Amazon Music", "YouTube Music", "Qobuz", "SoundCloud", "Plexamp",
        "chrome", "msedge", "firefox", "opera", "brave", "vivaldi", "zen", "arc",                 // YouTube & Co. im Browser
        "vlc", "wmplayer", "Microsoft.Media.Player", "foobar2000", "MusicBee", "AIMP", "winamp", "mpv", "mpc-hc", "Cider",
    };

    private static bool Matches(string name, string[] list) => list.Any(a => name.StartsWith(a, StringComparison.OrdinalIgnoreCase));

    public static bool Allowed(string process, MusicSource source)
    {
        if (source == MusicSource.Everything) return true;
        // "msedgewebview2" gehört zu einem anderen Programm (Teams, WhatsApp …) – das prüft der Aufrufer über das Eltern-Programm
        if (process.StartsWith("msedgewebview2", StringComparison.OrdinalIgnoreCase)) return source == MusicSource.NoCalls;
        return source == MusicSource.MusicOnly ? Matches(process, Music) : !Matches(process, Calls);
    }

    /// <summary>Name des Programms; bei eingebetteten Browser-Fenstern der Name des Programms, dem sie gehören.</summary>
    public static string? NameOf(uint pid)
    {
        for (int depth = 0; depth < 5; depth++)
        {
            string name;
            try { using var p = Process.GetProcessById((int)pid); name = p.ProcessName; }
            catch { return null; }
            if (!name.StartsWith("msedgewebview2", StringComparison.OrdinalIgnoreCase)) return name;
            uint parent = ParentOf(pid);
            if (parent == 0) return name;
            pid = parent;
        }
        return null;
    }

    private static uint ParentOf(uint pid)
    {
        IntPtr h = OpenProcess(0x1000, false, pid);
        if (h == IntPtr.Zero) return 0;
        try
        {
            var info = new IntPtr[6];
            return NtQueryInformationProcess(h, 0, info, IntPtr.Size * 6, out _) == 0 ? (uint)info[5].ToInt64() : 0;
        }
        finally { CloseHandle(h); }
    }

    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(int access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("ntdll.dll")] private static extern int NtQueryInformationProcess(IntPtr h, int cls, [Out] IntPtr[] info, int size, out int written);
}

/// <summary>
/// Hört den Ton einzelner Programme (Windows "Process Loopback", ab Windows 10 2004). Alle zwei Sekunden wird geschaut,
/// welche Programme gerade Ton ausgeben; für jedes erlaubte läuft eine eigene Aufnahme. Anruf-Programme werden nie angefasst.
/// </summary>
public sealed class AppAudioCapture : IDisposable
{
    public static bool Supported => Environment.OSVersion.Version.Build >= 19041;

    private readonly MusicSource _source;
    private readonly Action<uint, float[], int> _onSamples;   // Prozess, Mono-Werte, Anzahl
    private readonly Action _onFailure;
    private readonly Dictionary<uint, ProcessLoopback> _captures = new();
    private readonly HashSet<uint> _failed = new();
    private readonly Thread _thread;
    private readonly ManualResetEvent _stop = new(false);

    public AppAudioCapture(MusicSource source, Action<uint, float[], int> onSamples, Action onFailure)
    {
        _source = source;
        _onSamples = onSamples;
        _onFailure = onFailure;
        _thread = new Thread(Loop) { IsBackground = true, Name = "Musik-Programme" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    private void Loop()
    {
        using var enumerator = new MMDeviceEnumerator();
        do
        {
            try { Refresh(enumerator); }
            catch (Exception ex) { DiagLog.Add("Musik", ex); }
        }
        while (!_stop.WaitOne(2000));
        foreach (var c in _captures.Values) c.Dispose();
        _captures.Clear();
    }

    private void Refresh(MMDeviceEnumerator enumerator)
    {
        var wanted = new HashSet<uint>();
        var present = new HashSet<uint>();
        foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            using (device)
            {
                var sessions = device.AudioSessionManager.Sessions;
                for (int i = 0; i < sessions.Count; i++)
                {
                    using var s = sessions[i];
                    uint pid = s.GetProcessID;
                    if (pid == 0 || pid == Environment.ProcessId || s.State == AudioSessionState.AudioSessionStateExpired) continue;
                    present.Add(pid);
                    if (s.State != AudioSessionState.AudioSessionStateActive && !_captures.ContainsKey(pid)) continue;
                    if (AudioApps.NameOf(pid) is string name && AudioApps.Allowed(name, _source)) wanted.Add(pid);
                }
            }
        }

        _failed.IntersectWith(present);
        foreach (var pid in _captures.Keys.Where(p => !wanted.Contains(p) || !_captures[p].Running).ToList())
        {
            _captures[pid].Dispose();
            _captures.Remove(pid);
        }
        foreach (var pid in wanted.Where(p => !_captures.ContainsKey(p) && !_failed.Contains(p)))
        {
            try
            {
                uint id = pid;
                _captures[pid] = new ProcessLoopback(pid, (data, count) => _onSamples(id, data, count));
            }
            catch (Exception ex)
            {
                DiagLog.Add("Musik (Programm-Ton)", ex);
                _failed.Add(pid);
                if (_captures.Count == 0) _onFailure();   // Windows kann es hier nicht – der Aufrufer hört dann wieder alles
            }
        }
    }

    public void Dispose()
    {
        _stop.Set();
        if (Thread.CurrentThread != _thread) _thread.Join(1500);
    }
}

/// <summary>Aufnahme des Tons eines Programms samt seiner Unterprozesse (kein Mikrofon).</summary>
public sealed class ProcessLoopback : IDisposable
{
    public const int SampleRate = 48000;
    private readonly IAudioClientNative _client;
    private readonly IAudioCaptureClientNative _capture;
    private readonly AutoResetEvent _ready = new(false);
    private readonly Thread _thread;
    private readonly Action<float[], int> _onSamples;
    private volatile bool _running = true;
    public bool Running => _running;

    public ProcessLoopback(uint pid, Action<float[], int> onSamples)
    {
        _onSamples = onSamples;
        _client = Activate(pid);
        IntPtr format = Marshal.AllocHGlobal(18);
        try
        {
            // 16 Bit, Stereo, 48 kHz
            Marshal.WriteInt16(format, 0, 1);
            Marshal.WriteInt16(format, 2, 2);
            Marshal.WriteInt32(format, 4, SampleRate);
            Marshal.WriteInt32(format, 8, SampleRate * 4);
            Marshal.WriteInt16(format, 12, 4);
            Marshal.WriteInt16(format, 14, 16);
            Marshal.WriteInt16(format, 16, 0);
            const uint loopback = 0x20000, eventCallback = 0x40000, convert = 0x80000000, quality = 0x08000000;
            Check(_client.Initialize(0, loopback | eventCallback | convert | quality, 200_000, 0, format, IntPtr.Zero));
        }
        finally { Marshal.FreeHGlobal(format); }
        Check(_client.SetEventHandle(_ready.SafeWaitHandle.DangerousGetHandle()));
        var iid = typeof(IAudioCaptureClientNative).GUID;
        Check(_client.GetService(ref iid, out var service));
        _capture = (IAudioCaptureClientNative)service;
        Check(_client.Start());
        _thread = new Thread(Loop) { IsBackground = true, Name = $"Ton von {pid}", Priority = ThreadPriority.AboveNormal };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    private static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }

    private void Loop()
    {
        var pcm = new short[0];
        var mono = new float[0];
        try
        {
            while (_running)
            {
                if (!_ready.WaitOne(300)) continue;
                while (_running && _capture.GetNextPacketSize(out uint size) >= 0 && size > 0)
                {
                    int hr = _capture.GetBuffer(out IntPtr data, out uint frames, out uint flags, out _, out _);
                    if (hr < 0) { _running = false; break; }
                    int n = (int)frames;
                    if (mono.Length < n) { mono = new float[n]; pcm = new short[n * 2]; }
                    if ((flags & 2) != 0) Array.Clear(mono, 0, n);   // Windows meldet "Stille"
                    else
                    {
                        Marshal.Copy(data, pcm, 0, n * 2);
                        for (int i = 0; i < n; i++) mono[i] = (pcm[i * 2] + pcm[i * 2 + 1]) / 65536f;
                    }
                    _capture.ReleaseBuffer(frames);
                    if (n > 0) _onSamples(mono, n);
                }
            }
        }
        catch (Exception ex) { DiagLog.Add("Musik (Aufnahme)", ex); }
        _running = false;
    }

    public void Dispose()
    {
        _running = false;
        _ready.Set();
        _thread.Join(1000);
        try { _client.Stop(); } catch { }
        try { Marshal.ReleaseComObject(_capture); Marshal.ReleaseComObject(_client); } catch { }
        _ready.Dispose();
    }

    // ----- Windows-Schnittstelle -----

    private static IAudioClientNative Activate(uint pid)
    {
        IntPtr args = Marshal.AllocHGlobal(12), variant = Marshal.AllocHGlobal(24);
        try
        {
            Marshal.WriteInt32(args, 0, 1);           // Process Loopback
            Marshal.WriteInt32(args, 4, (int)pid);
            Marshal.WriteInt32(args, 8, 0);           // dieses Programm samt Unterprozessen
            for (int i = 0; i < 24; i += 8) Marshal.WriteInt64(variant, i, 0);
            Marshal.WriteInt16(variant, 0, 65);       // VT_BLOB
            Marshal.WriteInt32(variant, 8, 12);
            Marshal.WriteIntPtr(variant, 16, args);

            var done = new Completion();
            var iid = typeof(IAudioClientNative).GUID;
            Check(ActivateAudioInterfaceAsync(@"VAD\Process_Loopback", ref iid, variant, done, out var operation));
            if (!done.Finished.WaitOne(4000)) throw new TimeoutException("Windows hat den Programm-Ton nicht freigegeben");
            Check(operation.GetActivateResult(out int result, out object client));
            Check(result);
            return (IAudioClientNative)client;
        }
        finally { Marshal.FreeHGlobal(variant); Marshal.FreeHGlobal(args); }
    }

    private sealed class Completion : IActivateCompletion, IAgileObject
    {
        public readonly ManualResetEvent Finished = new(false);
        public int ActivateCompleted(IActivateOperation operation) { Finished.Set(); return 0; }
    }

    [DllImport("Mmdevapi.dll", ExactSpelling = true)]
    private static extern int ActivateAudioInterfaceAsync([MarshalAs(UnmanagedType.LPWStr)] string device, ref Guid iid, IntPtr parameters,
        IActivateCompletion handler, out IActivateOperation operation);

    [ComImport, Guid("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAgileObject { }

    [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateCompletion { [PreserveSig] int ActivateCompleted(IActivateOperation operation); }

    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateOperation { [PreserveSig] int GetActivateResult(out int result, [MarshalAs(UnmanagedType.IUnknown)] out object client); }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClientNative
    {
        [PreserveSig] int Initialize(int shareMode, uint flags, long duration, long period, IntPtr format, IntPtr session);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint frames);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long normal, out long minimum);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClientNative
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong position, out ulong time);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }
}

/// <summary>
/// Zerlegt, was der PC abspielt (kein Mikrofon), in 16 Frequenzbänder. Je nach Einstellung zählt alles,
/// alles außer Anruf-Programmen oder nur Musik-Programme und Browser.
/// </summary>
public sealed class AudioMeter : IDisposable
{
    private const int FftSize = 1024, Bands = 16;
    // Unter Silent (etwa -80 dB) hört niemand etwas, das ist nur Grundrauschen; ab Audible zählt der Ton voll.
    private const double Silent = 3e-5, Audible = 1e-4;

    /// <summary>Eine Tonquelle: sammelt Werte und merkt sich ihre letzte Zerlegung.</summary>
    private sealed class Input
    {
        public readonly float[] Window = new float[FftSize];
        public int Filled;
        public double[] Raw = new double[Bands];
        public long LastData;
    }

    public MusicSource Source { get; }
    private WasapiLoopbackCapture? _all;
    private AppAudioCapture? _apps;
    private readonly Dictionary<uint, Input> _inputs = new();
    private readonly double[] _levels = new double[Bands];
    private double _peak = 1e-4;
    private long _lastData = Stopwatch.GetTimestamp();
    private readonly object _lock = new();
    private volatile bool _disposed;
    public string? Error { get; private set; }

    public AudioMeter(MusicSource source)
    {
        Source = source;
        if (source == MusicSource.Everything || !AppAudioCapture.Supported) StartAll();
        else _apps = new AppAudioCapture(source, (pid, data, count) => Feed(pid, data, count, ProcessLoopback.SampleRate), StartAll);
    }

    /// <summary>Alles hören, was aus den Lautsprechern kommt.</summary>
    private void StartAll()
    {
        if (_all != null || _disposed) return;
        try
        {
            var all = _all = new WasapiLoopbackCapture();
            var mono = Array.Empty<float>();
            all.DataAvailable += (_, e) =>
            {
                var format = all.WaveFormat;
                if (format.Encoding != WaveFormatEncoding.IeeeFloat || format.BitsPerSample != 32) return;
                int channels = format.Channels, frames = e.BytesRecorded / 4 / channels;
                if (mono.Length < frames) mono = new float[frames];
                for (int f = 0; f < frames; f++)
                {
                    float sum = 0;
                    for (int ch = 0; ch < channels; ch++) sum += BitConverter.ToSingle(e.Buffer, (f * channels + ch) * 4);
                    mono[f] = sum / channels;
                }
                Feed(0, mono, frames, format.SampleRate);
            };
            all.StartRecording();
        }
        catch (Exception ex) { Error = ex.Message; DiagLog.Add("Musik", ex); }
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

    private void Feed(uint source, float[] mono, int count, int sampleRate)
    {
        Input input;
        lock (_lock)
        {
            if (!_inputs.TryGetValue(source, out input!)) _inputs[source] = input = new Input();
        }
        // jede Quelle kommt aus genau einem Aufnahme-Thread – ihr Fenster braucht keine Sperre
        for (int i = 0; i < count; i++)
        {
            input.Window[input.Filled++] = mono[i];
            if (input.Filled < FftSize) continue;
            Analyse(input, sampleRate);
            Array.Copy(input.Window, FftSize / 2, input.Window, 0, FftSize / 2);   // halb überlappend weitermachen
            input.Filled = FftSize / 2;
        }
    }

    private void Analyse(Input input, int sampleRate)
    {
        var data = new NAudio.Dsp.Complex[FftSize];
        double mean = input.Window.Average();   // manche (virtuellen) Tongeräte liefern einen festen Versatz – der sähe wie Bass aus
        for (int i = 0; i < FftSize; i++)
        {
            double hann = 0.5 * (1 - Math.Cos(2 * Math.PI * i / (FftSize - 1)));
            data[i].X = (float)((input.Window[i] - mean) * hann);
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
            long now = Stopwatch.GetTimestamp();
            input.Raw = bands;
            input.LastData = now;
            // laufen mehrere Programme gleichzeitig, zählt ihre Summe
            var total = new double[Bands];
            foreach (var other in _inputs.Values)
            {
                if (Stopwatch.GetElapsedTime(other.LastData, now).TotalSeconds > 0.2) continue;
                for (int b = 0; b < Bands; b++) total[b] += other.Raw[b];
            }
            double max = total.Max();
            if (max > Silent) _lastData = now;
            // automatische Lautstärke-Anpassung – aber nicht so weit, dass sie Rauschen zu vollem Bass aufdreht
            _peak = Math.Max(Audible, Math.Max(max, _peak * 0.995));
            double gate = Math.Clamp((max - Silent) / (Audible - Silent), 0, 1);
            for (int b = 0; b < Bands; b++)
            {
                double v = gate * Math.Pow(Math.Clamp(total[b] / _peak, 0, 1), 0.7);
                _levels[b] = v > _levels[b] ? v : _levels[b] * 0.85 + v * 0.15;   // schnell hoch, langsam runter
            }
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _apps?.Dispose();
        try { _all?.StopRecording(); _all?.Dispose(); } catch { }
    }
}
