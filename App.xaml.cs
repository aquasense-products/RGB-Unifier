using System.Diagnostics;
using System.IO;
using System.Windows;

namespace RgbZentrale;

/// <summary>
/// Startet die App genau einmal. Läuft sie schon (z. B. unsichtbar im Infobereich), holt ein weiterer Start
/// über die Verknüpfung nur das vorhandene Fenster nach vorne, statt eine zweite Kopie zu öffnen –
/// zwei Kopien würden sich um die Beleuchtung streiten.
/// Die Freunde-Version (eine einzelne exe) bietet beim ersten Start an, sich zu installieren.
/// </summary>
public partial class App : Application
{
#if UPDATETEST
    // Testversion für den Update-Ablauf: eigene Namen, damit eine echte laufende Kopie unberührt bleibt
    private const string Suffix = ".UpdateTest";
#else
    private const string Suffix = "";
#endif
    private const string MutexName = "RGBUnifier.EineKopie" + Suffix;
    private const string ShowEventName = "RGBUnifier.Zeigen" + Suffix;
    private static string CommandPipe => StartCommands.PipeName(Suffix);
    private const string QuitEventName = "RGBUnifier.Beenden" + Suffix;
    private Mutex? _mutex;
    private EventWaitHandle? _showEvent, _quitEvent;
    private IDisposable? _commands;

    protected override void OnStartup(StartupEventArgs e)
    {
        // Fenster (Einrichtung, Hauptfenster) sollen die App nicht von selbst beenden – das macht nur "Beenden"
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        Loc.Init();
        Themes.Apply(new Settings());   // Grundfarben; das Hauptfenster setzt danach die gewählten
#if UPDATETEST
        if (e.Args.Length == 2 && e.Args[0] == "--hilfe-png") { HelpWindow.RenderPreview(e.Args[1]); Shutdown(); return; }
        if (e.Args.Length >= 2 && e.Args[0] == "--effekte-png") { RgbZentrale.MainWindow.RenderEffects(e.Args[1], e.Args.Length > 2 ? e.Args[2] : null); Shutdown(); return; }
        if (e.Args.Length >= 3 && e.Args[0] == "--tastatur-png") { RgbZentrale.MainWindow.RenderKeyboard(e.Args[1], Enum.Parse<LightMode>(e.Args[2])); Shutdown(); return; }
        if (e.Args.Length >= 2 && e.Args[0] == "--update-test") { Task.Run(() => RgbZentrale.MainWindow.UpdateTest(e.Args[1], e.Args.Length > 2)).Wait(); Shutdown(); return; }
        if (e.Args.Length == 2 && e.Args[0] == "--waerme-test") { HeatTest.Run(e.Args[1]); Shutdown(); return; }
        if (e.Args.Length == 2 && e.Args[0] == "--verbindung-test") { ConnectionTest.Run(e.Args[1]); Shutdown(); return; }
        if (e.Args.Length == 2 && e.Args[0] == "--pegel-test") { AudioLevelTest.Run(e.Args[1]); Shutdown(); return; }
        if (e.Args.Length == 2 && e.Args[0] == "--ton-test") { Task.Run(() => RgbZentrale.MainWindow.AudioTest(e.Args[1])).Wait(); Shutdown(); return; }
        if (e.Args.Length == 2 && e.Args[0] == "--cover-test") { Task.Run(() => CoverTest.Run(e.Args[1])).Wait(); Shutdown(); return; }
        if (e.Args.Length == 2 && e.Args[0] == "--signatur-test") { Task.Run(() => SignatureTest.Run(e.Args[1])).Wait(); Shutdown(); return; }
        if (e.Args.Length == 2 && e.Args[0] == "--akku-test") { BatteryTest.Run(e.Args[1], Shutdown); return; }
        if (e.Args.Length == 2 && e.Args[0] == "--direkt-test") { DirectTest.Run(e.Args[1]); Shutdown(); return; }
        if (e.Args.Length == 2 && e.Args[0] == "--direkt-echt") { DirectTest.RunReal(e.Args[1]); Shutdown(); return; }
        if (e.Args.Length == 2 && e.Args[0] == "--asus-test") { AsusDirectTest.Run(e.Args[1]); Shutdown(); return; }
        if (e.Args.Length >= 2 && e.Args[0] == "--ui-png") { RgbZentrale.MainWindow.RenderUiPreview(e.Args[1]); return; }
#endif
        _mutex = new Mutex(true, MutexName, out bool first);

        if (e.Args.Contains(Installer.UninstallFlag))
        {
            RunUninstall(first);
            return;
        }

        // Startbefehl: an die laufende Kopie weitergeben, egal welche Datei gestartet wurde. Beim Warten die Sperre
        // loslassen, sonst hält sich eine Kopie, die gerade nach einem Update neu startet, für die zweite.
        var commands = StartCommands.Parse(e.Args);
        if (!first && commands.Count > 0)
        {
            _mutex.Dispose();
            _mutex = null;
            if (StartCommands.Send(e.Args, CommandPipe, 5000)) { Shutdown(); return; }
            _mutex = new Mutex(true, MutexName, out first);
        }

        _ownsMutex = first;
        // Neue Freunde-Version (heruntergeladene exe) gestartet, während eine alte Kopie läuft – z. B. unsichtbar
        // im Infobereich: weitermachen; die alte wird beendet, sobald feststeht, dass die neue sie ersetzt
        bool replacing = !first && commands.Count == 0 && Installer.IsSingleFile && !Installer.RunningInstalled;

        if (!first && !replacing)
        {
            // Die laufende Kopie bitten, ihr Fenster zu zeigen – dann leise beenden
            try { using var show = EventWaitHandle.OpenExisting(ShowEventName); show.Set(); } catch { }
            Shutdown();
            return;
        }

        base.OnStartup(e);
        if (OfferInstall()) return;
        if (!EnsureOnlyCopy())
        {
            MessageBox.Show(Loc.T("Die alte Version von RGB Unifier ließ sich nicht beenden. Bitte über das Symbol unten rechts › „Beenden“ schließen und diese Datei nochmal starten."),
                "RGB Unifier", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown();
            return;
        }

#if UPDATETEST
        UpdateTestRun();
        return;
#endif
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        _quitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, QuitEventName);

        // schon vor dem Fenster annehmen, ausgeführt wird danach
        MainWindow? window = null;
        _commands = StartCommands.Serve(CommandPipe, list => Dispatcher.BeginInvoke(() => window?.RunCommands(list)));

        NzxtUsb.Reserve();   // möglichst vor NZXT CAM, sonst sperrt CAM die Geräte
        window = new MainWindow();
        MainWindow = window;
        window.Show();   // beim Windows-Start versteckt sich das Fenster gleich wieder im Infobereich

        var listener = new Thread(() =>
        {
            while (_showEvent.WaitOne())
                Dispatcher.Invoke(window.ShowFromTray);
        }) { IsBackground = true, Name = "Fenster zeigen" };
        listener.Start();

        if (commands.Count > 0) window.RunCommands(commands);

        // Eine neuere Version bittet um Platz: sauber beenden (Licht an die Hersteller-Programme zurückgeben)
        var quitListener = new Thread(() =>
        {
            if (_quitEvent.WaitOne())
                Dispatcher.Invoke(window.ExitApp);
        }) { IsBackground = true, Name = "Beenden für Update" };
        quitListener.Start();
    }

    /// <summary>
    /// Beendet alle anderen laufenden RGB-Unifier-Kopien: erst freundlich (sie geben das Licht zurück),
    /// nach ein paar Sekunden hart (alte Versionen kennen die freundliche Bitte noch nicht).
    /// true = jetzt läuft keine andere Kopie mehr und diese hier hält die Sperre.
    /// </summary>
    private bool _ownsMutex;

#if UPDATETEST
    /// <summary>Testversion: kein Licht, kein Fenster – nur protokollieren und auf "Beenden" warten.</summary>
    private void UpdateTestRun()
    {
        string log = Path.Combine(Environment.GetEnvironmentVariable("UPDATETEST_LOG") ?? Path.GetTempPath(), "updatetest.log");
        void W(string m) => File.AppendAllText(log, $"{DateTime.Now:HH:mm:ss.fff} pid {Environment.ProcessId} v{Installer.Version} {Environment.ProcessPath}: {m}\n");
        W("läuft");
        _commands = StartCommands.Serve(CommandPipe, list => W("Befehl: " + string.Join(", ", list.Select(c => c.Kind + "=" + c.Value))));
        if (Environment.GetEnvironmentVariable("UPDATETEST_OLD") == "1") { W("alte Version (ohne Beenden-Signal)"); return; }
        _quitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, QuitEventName);
        new Thread(() => { if (_quitEvent.WaitOne()) { W("Beenden-Signal erhalten"); Dispatcher.Invoke(Shutdown); } }) { IsBackground = true }.Start();
    }
#endif

    /// <summary>Sorgt dafür, dass nur diese Kopie läuft (beendet ggf. die alte). false = ging nicht.</summary>
    private bool EnsureOnlyCopy()
    {
        if (!_ownsMutex) _ownsMutex = StopOtherCopies();
        return _ownsMutex;
    }

    private bool StopOtherCopies()
    {
        try { using var quit = EventWaitHandle.OpenExisting(QuitEventName); quit.Set(); } catch { }
        if (WaitForMutex(TimeSpan.FromSeconds(6))) return true;

        int self = Environment.ProcessId;
        using var me = Process.GetCurrentProcess();
        foreach (var p in Process.GetProcessesByName(me.ProcessName))   // "RGB Unifier"
        {
            try
            {
                if (p.Id == self) continue;
                p.Kill();
                p.WaitForExit(5000);
            }
            catch { }
            finally { p.Dispose(); }
        }
        return WaitForMutex(TimeSpan.FromSeconds(5));
    }

    /// <summary>Wartet, bis die andere Kopie die Sperre freigibt (auch wenn sie abgeschossen wurde).</summary>
    private bool WaitForMutex(TimeSpan timeout)
    {
        try { return _mutex!.WaitOne(timeout); }
        catch (AbandonedMutexException) { return true; }   // andere Kopie wurde beendet, ohne freizugeben – Sperre gehört jetzt uns
    }

    /// <summary>Freunde-Version, nicht aus dem Programme-Ordner gestartet: Installieren anbieten. true = diese Kopie ist fertig.</summary>
    private bool OfferInstall()
    {
        if (!Installer.IsSingleFile || Installer.RunningInstalled) return false;
        var settings = Settings.Load();
        bool update = Installer.IsInstalled;
        bool fromApp = Environment.GetCommandLineArgs().Contains(Installer.UpdateFlag);
        if (!update && settings.SkipInstallOffer && !fromApp) return false;

#if UPDATETEST
        return InstallAndRestart(false);
#endif
        // vom Update-Knopf in der App gestartet: der Nutzer hat schon zugestimmt, ohne Rückfrage ersetzen
        if (update && fromApp) return InstallAndRestart(false);
        Themes.Apply(settings);
        var setup = new SetupWindow(update);
        if (setup.ShowDialog() != true) { Shutdown(); return true; }   // Fenster mit X geschlossen
        if (!setup.Install)
        {
            settings.SkipInstallOffer = true;
            settings.Save();
            return false;
        }
        return InstallAndRestart(setup.DesktopShortcut);
    }

    /// <summary>Installiert, startet die installierte Kopie und beendet diese hier.</summary>
    public bool InstallAndRestart(bool desktopShortcut)
    {
        try
        {
            // Eine alte Kopie (z. B. im Infobereich) hält die installierte exe offen – erst beenden
            if (!EnsureOnlyCopy()) throw new IOException(Loc.T("Die alte Version läuft noch und ließ sich nicht beenden."));
            Installer.Install(desktopShortcut);
        }
        catch (Exception ex)
        {
            MessageBox.Show(Loc.T("Installieren hat nicht geklappt:\n") + ex.Message + Loc.T("\n\nRGB Unifier startet jetzt ohne Installation."),
                "RGB Unifier", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        RestartInstalled();
        return true;
    }

    /// <summary>Die installierte Kopie starten und diese hier beenden.</summary>
    public void RestartInstalled() => Restart(Installer.InstalledExe, "");

    /// <summary>Eine Kopie starten und diese hier beenden; das Hauptfenster muss vorher zu sein (Licht zurückgegeben).</summary>
    public void Restart(string exe, string arguments)
    {
        // erst die Sperre freigeben, sonst hält sich die neue Kopie für die zweite
        try { if (_ownsMutex) _mutex?.ReleaseMutex(); _mutex?.Dispose(); _mutex = null; _ownsMutex = false; } catch { }
        Process.Start(new ProcessStartInfo(exe, arguments) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)! });
        Shutdown();
    }

    private void RunUninstall(bool noOtherCopy)
    {
        if (!noOtherCopy)
        {
            MessageBox.Show(Loc.T("RGB Unifier läuft noch. Bitte zuerst über das Symbol unten rechts › „Beenden“ schließen und dann nochmal deinstallieren."),
                Loc.T("RGB Unifier deinstallieren"), MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }
        var answer = MessageBox.Show(Loc.T("RGB Unifier deinstallieren?\n\n„Ja“ entfernt auch deine Einstellungen, „Nein“ behält sie (z. B. für eine spätere Neuinstallation)."),
            Loc.T("RGB Unifier deinstallieren"), MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Cancel)
        {
            Installer.Uninstall(removeSettings: answer == MessageBoxResult.Yes);
            MessageBox.Show(Loc.T("RGB Unifier wurde entfernt."), "RGB Unifier", MessageBoxButton.OK, MessageBoxImage.Information);
            Installer.DeleteFilesAfterExit();   // erst nach dem OK – sonst ist die exe beim Löschen noch offen
        }
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _commands?.Dispose();
        try { if (_ownsMutex) _mutex?.ReleaseMutex(); } catch { }
        base.OnExit(e);
    }
}
