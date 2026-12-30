using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;

namespace RgbZentrale;

/// <summary>Kind: „profil“ (Name), „licht“ (an, aus, um) oder „helligkeit“ (0–100).</summary>
public sealed record StartCommand(string Kind, string Value);

/// <summary>
/// Befehle beim Starten der exe, für Verknüpfungen oder das Stream Deck: --profil "Zocken", --licht aus.
/// Läuft die App schon, reicht die zweite Kopie sie nur weiter und beendet sich. Nur diese festen Befehle, nichts anderes.
/// </summary>
public static class StartCommands
{
    private const int MaxBytes = 8192;

    /// <summary>Nur für diesen Nutzer und diese Anmeldung.</summary>
    public static string PipeName(string suffix) =>
        $"RGBUnifier.Befehle{suffix}.{Environment.UserName}.{System.Diagnostics.Process.GetCurrentProcess().SessionId}";

    /// <summary>Unbekanntes und Unvollständiges wird übergangen.</summary>
    public static List<StartCommand> Parse(IReadOnlyList<string> args)
    {
        var found = new List<StartCommand>();
        for (int i = 0; i < args.Count; i++)
        {
            string name = args[i] ?? "", value = "";
            if (!name.StartsWith("--")) continue;
            int equals = name.IndexOf('=');
            bool next = false;
            if (equals > 0) (name, value) = (name[..equals], name[(equals + 1)..]);
            else if (i + 1 < args.Count && args[i + 1] is { } following && !following.StartsWith("--")) { value = following; next = true; }

            value = value.Trim();
            string low = value.ToLowerInvariant();
            StartCommand? command = name.ToLowerInvariant() switch
            {
                "--profil" or "--profile" when value != "" => new("profil", value),
                "--licht" or "--light" => low switch
                {
                    "an" or "on" => new("licht", "an"),
                    "aus" or "off" => new("licht", "aus"),
                    "um" or "toggle" => new("licht", "um"),
                    _ => null,
                },
                "--helligkeit" or "--brightness" when int.TryParse(value, out int percent) && percent is >= 0 and <= 100 => new("helligkeit", percent.ToString()),
                _ => null,
            };
            if (command == null) continue;
            found.Add(command);
            if (next) i++;
        }
        return found;
    }

    /// <summary>Die Zeile, die in eine Verknüpfung oder ins Stream Deck gehört.</summary>
    public static string For(string exe, string profile) => $"\"{exe}\" --profil \"{profile.Replace("\"", "\\\"")}\"";

    /// <summary>An die laufende Kopie weitergeben. false = keine da (oder eine ältere Version, die das nicht kennt).</summary>
    public static bool Send(IReadOnlyList<string> args, string pipe, int timeoutMs)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", pipe, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect(timeoutMs);
            client.Write(JsonSerializer.SerializeToUtf8Bytes(args));
            client.Flush();
            return true;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Befehle anderer Kopien annehmen, bis das Ergebnis geschlossen wird. „run“ kommt aus einem Hintergrund-Thread.</summary>
    public static IDisposable Serve(string pipe, Action<List<StartCommand>> run)
    {
        var stop = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    using var server = new NamedPipeServerStream(pipe, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await server.WaitForConnectionAsync(stop.Token).ConfigureAwait(false);
                    using var patience = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                    patience.CancelAfter(2000);
                    var buffer = new byte[MaxBytes + 1];
                    int length = await server.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, patience.Token).ConfigureAwait(false);
                    if (length > MaxBytes) continue;
                    var commands = Parse(JsonSerializer.Deserialize<string[]>(Encoding.UTF8.GetString(buffer, 0, length)) ?? Array.Empty<string>());
                    if (commands.Count > 0) run(commands);
                }
                catch (JsonException) { }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    DiagLog.Add("Startbefehl", ex);
                    try { await Task.Delay(1000, stop.Token).ConfigureAwait(false); } catch (OperationCanceledException) { }
                }
            }
        });
        return new Stopper(stop);
    }

    private sealed class Stopper(CancellationTokenSource stop) : IDisposable
    {
        public void Dispose() => stop.Cancel();
    }
}
