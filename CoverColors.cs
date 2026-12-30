using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using Windows.Media.Control;

namespace RgbZentrale;

/// <summary>Laufender Titel. Das Cover wird erst geholt, wenn es gebraucht wird.</summary>
public sealed record NowTrack(string Key, Func<Task<byte[]?>> Cover);

/// <summary>Fragt Windows, welcher Titel gerade läuft (dieselbe Angabe wie neben dem Lautstärkeregler). Liest nur.</summary>
public static class NowPlaying
{
    private static GlobalSystemMediaTransportControlsSessionManager? _manager;

    public static async Task<NowTrack?> ReadAsync()
    {
        try
        {
            var manager = _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            static bool Plays(GlobalSystemMediaTransportControlsSession s) =>
                s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            var session = manager.GetCurrentSession();
            if (session == null || !Plays(session)) session = manager.GetSessions().FirstOrDefault(Plays) ?? session;
            if (session == null) return null;
            var media = await session.TryGetMediaPropertiesAsync();
            if (media == null) return null;
            return new NowTrack($"{session.SourceAppUserModelId}\n{media.Artist}\n{media.AlbumTitle}\n{media.Title}", async () =>
            {
                if (media.Thumbnail == null) return null;
                using var source = await media.Thumbnail.OpenReadAsync();
                if (source.Size is 0 or > 20_000_000) return null;
                using var stream = source.AsStreamForRead();
                using var copy = new MemoryStream();
                await stream.CopyToAsync(copy).ConfigureAwait(false);
                return copy.ToArray();
            });
        }
        catch { _manager = null; throw; }   // Windows-Dienst neu gestartet: beim nächsten Mal neu verbinden
    }
}

/// <summary>
/// Zwei Farben aus dem Cover des laufenden Titels. Das Bild bleibt nur kurz im Speicher, nichts wird gespeichert.
/// </summary>
public sealed class CoverColors : IDisposable
{
    private const double FadeSeconds = 1.5;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);   // falls ein Player nie antwortet
    private const int Tries = 3;   // Player melden den neuen Titel oft vor dem neuen Bild

    private sealed record Look(Pair? From, Pair? To, double Since);
    private sealed record Pair((byte R, byte G, byte B) C1, (byte R, byte G, byte B) C2);

    private readonly Func<Task<NowTrack?>> _read;
    private readonly Func<double> _clock;
    private readonly Timer? _timer;
    private volatile Look _look = new(null, null, double.MinValue);
    private string? _key;
    private int _tries, _busy;
    private volatile bool _disposed;

    public CoverColors(Func<Task<NowTrack?>>? read = null, Func<double>? clock = null)
    {
        _read = read ?? NowPlaying.ReadAsync;
        var watch = Stopwatch.StartNew();
        _clock = clock ?? (() => watch.Elapsed.TotalSeconds);
        if (read == null) _timer = new Timer(_ => _ = Check(), null, 0, 2000);
    }

    public async Task Check()
    {
        if (_disposed || Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            var track = await _read().WaitAsync(Patience).ConfigureAwait(false);
            if (track == null) { _key = null; Show(null); return; }
            if (track.Key != _key) { _key = track.Key; _tries = 0; }
            if (_tries >= Tries) return;
            _tries++;
            Pair? colors = null;
            try { colors = Colors(await track.Cover().WaitAsync(Patience).ConfigureAwait(false)); }
            catch (Exception ex) { DiagLog.Add("Cover laden", ex); }
            if (colors != null || _tries == Tries) Show(colors);
        }
        catch (Exception ex) { DiagLog.Add("Titel lesen", ex); }
        finally { Volatile.Write(ref _busy, 0); }
    }

    private void Show(Pair? next)
    {
        var look = _look;
        if (!_disposed && next != look.To) _look = new Look(look.To, next, _clock());
    }

    private static Pair? Colors(byte[]? image)
    {
        if (image == null) return null;
        try
        {
            var found = ImagePalette.FromImage(image, 2).Select(h => Settings.FromHex(h, (255, 255, 255))).ToList();
            return new Pair(found[0], found[^1]);
        }
        catch (Exception ex) when (ex is ArgumentException or ExternalException or OutOfMemoryException) { return null; }   // kein lesbares Bild
    }

    /// <summary>Die Farben vom Cover, weich übergeblendet. Ohne Cover bleiben die eigenen.</summary>
    public ((byte R, byte G, byte B) C1, (byte R, byte G, byte B) C2) Apply((byte R, byte G, byte B) c1, (byte R, byte G, byte B) c2)
    {
        var look = _look;
        double f = Math.Clamp((_clock() - look.Since) / FadeSeconds, 0, 1);
        (byte, byte, byte) Mix((byte R, byte G, byte B) a, (byte R, byte G, byte B) b) =>
            ((byte)(a.R + (b.R - a.R) * f), (byte)(a.G + (b.G - a.G) * f), (byte)(a.B + (b.B - a.B) * f));
        return (Mix(look.From?.C1 ?? c1, look.To?.C1 ?? c1), Mix(look.From?.C2 ?? c2, look.To?.C2 ?? c2));
    }

    public void Dispose()
    {
        _disposed = true;
        _timer?.Dispose();
    }
}
