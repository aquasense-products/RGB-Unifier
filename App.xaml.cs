using System.Diagnostics;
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
    private const string MutexName = "RGBUnifier.EineKopie";
    private const string ShowEventName = "RGBUnifier.Zeigen";
    private Mutex? _mutex;
    private EventWaitHandle? _showEvent;

    protected override void OnStartup(StartupEventArgs e)
    {
        // Fenster (Einrichtung, Hauptfenster) sollen die App nicht von selbst beenden – das macht nur "Beenden"
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        _mutex = new Mutex(true, MutexName, out bool first);

        if (e.Args.Contains(Installer.UninstallFlag))
        {
            RunUninstall(first);
            return;
        }

        if (!first)
        {
            // Die laufende Kopie bitten, ihr Fenster zu zeigen – dann leise beenden
            try { using var show = EventWaitHandle.OpenExisting(ShowEventName); show.Set(); } catch { }
            Shutdown();
            return;
        }

        base.OnStartup(e);
        if (OfferInstall()) return;

        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);

        var window = new MainWindow();
        MainWindow = window;
        window.Show();   // beim Windows-Start versteckt sich das Fenster gleich wieder im Infobereich

        var listener = new Thread(() =>
        {
            while (_showEvent.WaitOne())
                Dispatcher.Invoke(window.ShowFromTray);
        }) { IsBackground = true, Name = "Fenster zeigen" };
        listener.Start();
    }

    /// <summary>Freunde-Version, nicht aus dem Programme-Ordner gestartet: Installieren anbieten. true = diese Kopie ist fertig.</summary>
    private bool OfferInstall()
    {
        if (!Installer.IsSingleFile || Installer.RunningInstalled) return false;
        var settings = Settings.Load();
        bool update = Installer.IsInstalled;
        if (!update && settings.SkipInstallOffer) return false;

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
            Installer.Install(desktopShortcut);
        }
        catch (Exception ex)
        {
            MessageBox.Show("Installieren hat nicht geklappt:\n" + ex.Message + "\n\nRGB Unifier startet jetzt ohne Installation.",
                "RGB Unifier", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        RestartInstalled();
        return true;
    }

    /// <summary>Die installierte Kopie starten und diese hier beenden.</summary>
    public void RestartInstalled()
    {
        // erst die Sperre freigeben, sonst hält sich die neue Kopie für die zweite
        try { _mutex?.ReleaseMutex(); _mutex?.Dispose(); _mutex = null; } catch { }
        Process.Start(new ProcessStartInfo(Installer.InstalledExe) { UseShellExecute = true, WorkingDirectory = Installer.InstallDir });
        Shutdown();
    }

    private void RunUninstall(bool noOtherCopy)
    {
        if (!noOtherCopy)
        {
            MessageBox.Show("RGB Unifier läuft noch. Bitte zuerst über das Symbol unten rechts › „Beenden“ schließen und dann nochmal deinstallieren.",
                "RGB Unifier deinstallieren", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }
        var answer = MessageBox.Show("RGB Unifier deinstallieren?\n\n„Ja“ entfernt auch deine Einstellungen, „Nein“ behält sie (z. B. für eine spätere Neuinstallation).",
            "RGB Unifier deinstallieren", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Cancel)
        {
            Installer.Uninstall(removeSettings: answer == MessageBoxResult.Yes);
            MessageBox.Show("RGB Unifier wurde entfernt.", "RGB Unifier", MessageBoxButton.OK, MessageBoxImage.Information);
            Installer.DeleteFilesAfterExit();   // erst nach dem OK – sonst ist die exe beim Löschen noch offen
        }
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _mutex?.ReleaseMutex(); } catch { }
        base.OnExit(e);
    }
}
