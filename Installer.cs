using System.Diagnostics;
using System.IO;
using System.Reflection;

namespace RgbZentrale;

/// <summary>
/// Treiber-DLLs (iCUE SDK, Logitech LED SDK …). In der Freunde-Version stecken sie in der exe selbst
/// und werden beim Start in einen Ordner ausgepackt – so reicht eine einzige Datei.
/// </summary>
public static class NativeFiles
{
    private const string Prefix = "native/";
    private static string? _dir;

    /// <summary>Ordner mit den Treiber-DLLs: neben der exe, sonst ausgepackt nach %LOCALAPPDATA%\RGB Unifier\x64.</summary>
    public static string Dir => _dir ??= Ensure();

    private static string Ensure()
    {
        string local = Path.Combine(AppContext.BaseDirectory, "x64");
        var names = Embedded().ToList();
        if (names.Count == 0 || names.All(n => File.Exists(Path.Combine(local, n)))) return local;

        string target = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RGB Unifier", "x64");
        try { ExtractTo(target); } catch { }
        return target;
    }

    /// <summary>
    /// Microsoft-Laufzeit-DLLs, die die Hersteller-Treiber brauchen (Logitech: Visual C++ 2013, iCUE: Visual C++ 2015+).
    /// Fehlen sie in Windows, schlägt das Laden des Treibers mit Fehler 126 fehl (bei einem Freund ohne VC++ 2013 gesehen).
    /// Windows sucht abhängige DLLs nicht im Ordner des Treibers – darum laden wir unsere Kopie vorher selbst;
    /// danach verwendet Windows für den Treiber automatisch die schon geladene Datei.
    /// </summary>
    private static readonly string[] Runtimes = { "msvcr120.dll", "vcruntime140.dll", "vcruntime140_1.dll", "msvcp140.dll" };

    /// <summary>Für den Fehlerbericht: welche Laufzeit-DLLs aus der App kamen (statt aus Windows).</summary>
    public static string RuntimeStatus { get; private set; } = "nicht geprüft";

    /// <summary>Fehlende Laufzeit-DLLs aus dem Treiber-Ordner laden. Vorhandene Windows-Versionen haben Vorrang.</summary>
    public static void PreloadRuntimes()
    {
        string system = Environment.SystemDirectory;
        var own = new List<string>();
        foreach (string name in Runtimes)
        {
            if (File.Exists(Path.Combine(system, name))) continue;
            string path = Path.Combine(Dir, name);
            try
            {
                if (File.Exists(path)) { System.Runtime.InteropServices.NativeLibrary.Load(path); own.Add(name); }
                else own.Add(name + " (fehlt!)");
            }
            catch (Exception ex) { own.Add($"{name} (Fehler: {ex.Message})"); }
        }
        RuntimeStatus = own.Count == 0 ? "alle in Windows vorhanden" : "aus der App geladen: " + string.Join(", ", own);
    }

    private static IEnumerable<string> Embedded() =>
        Assembly.GetExecutingAssembly().GetManifestResourceNames()
            .Where(n => n.StartsWith(Prefix)).Select(n => n[Prefix.Length..]);

    /// <summary>Alle eingebetteten DLLs in einen Ordner schreiben (nur fehlende oder geänderte).</summary>
    public static void ExtractTo(string dir)
    {
        Directory.CreateDirectory(dir);
        var asm = Assembly.GetExecutingAssembly();
        foreach (var name in Embedded())
        {
            using var src = asm.GetManifestResourceStream(Prefix + name)!;
            string path = Path.Combine(dir, name);
            var data = new byte[src.Length];
            src.ReadExactly(data);
            // Inhalt vergleichen, nicht nur die Größe – eine neue Treiber-Version kann gleich groß sein
            try { if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(data)) continue; } catch { }
            try
            {
                File.WriteAllBytes(path, data);
            }
            catch (IOException) { /* gerade in Benutzung – die vorhandene Datei reicht */ }
        }
    }
}

/// <summary>
/// Installiert die Freunde-Version für den aktuellen Benutzer (ohne Adminrechte):
/// %LOCALAPPDATA%\Programs\RGB Unifier, Startmenü, optional Desktop, Eintrag unter "Apps" zum Deinstallieren.
/// </summary>
public static class Installer
{
    public const string UninstallFlag = "--uninstall";
    public const string UpdateFlag = "--update";
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\RGBUnifier";

#if UPDATETEST
    public static string InstallDir => Environment.GetEnvironmentVariable("UPDATETEST_DIR")!;
#else
    public static string InstallDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "RGB Unifier");
#endif
#if UPDATETEST
    public static string InstalledExe => Path.Combine(InstallDir, "RGBU Updatetest.exe");
#else
    public static string InstalledExe => Path.Combine(InstallDir, "RGB Unifier.exe");
#endif
    private static string StartMenuLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "RGB Unifier.lnk");
    private static string DesktopLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "RGB Unifier.lnk");

    /// <summary>Name für die Anzeige: die Versionsnummer oder der Name einer Sonderausgabe wie „1.11.c“.</summary>
    public static string DisplayVersion { get; } =
        Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "Edition")?.Value ?? Version;

    /// <summary>Reine Versionsnummer, damit die Update-Suche vergleichen kann.</summary>
    public static string Version
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v == null ? "?" : v.Build > 0 ? $"{v.Major}.{v.Minor}.{v.Build}" : $"{v.Major}.{v.Minor}";
        }
    }

    /// <summary>Nur die Freunde-Version (eine einzelne exe) bietet das Installieren an – die eigene Entwickler-Version nicht.</summary>
    public static bool IsSingleFile => string.IsNullOrEmpty(typeof(Installer).Assembly.Location);

    public static bool IsInstalled => File.Exists(InstalledExe);

    public static bool RunningInstalled =>
        string.Equals(Path.GetFullPath(Environment.ProcessPath ?? ""), Path.GetFullPath(InstalledExe), StringComparison.OrdinalIgnoreCase);

    /// <summary>Kopiert sich selbst in den Programme-Ordner, legt Verknüpfungen an und trägt sich unter "Apps" ein.</summary>
    public static void Install(bool desktopShortcut)
    {
        Directory.CreateDirectory(InstallDir);
        // Die alte exe kann nach dem Beenden noch kurz gesperrt sein – ein paar Mal versuchen
        for (int attempt = 1; ; attempt++)
        {
            try { File.Copy(Environment.ProcessPath!, InstalledExe, overwrite: true); break; }
            catch (IOException) when (attempt < 10) { Thread.Sleep(500); }
            catch (UnauthorizedAccessException) when (attempt < 10) { Thread.Sleep(500); }
        }
        NativeFiles.ExtractTo(Path.Combine(InstallDir, "x64"));
#if UPDATETEST
        return;   // Testversion: keine Verknüpfungen, kein Eintrag unter "Apps"
#endif

        CreateShortcut(StartMenuLink);
        if (desktopShortcut) CreateShortcut(DesktopLink);

        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(UninstallKey);
        key.SetValue("DisplayName", "RGB Unifier");
        key.SetValue("DisplayVersion", DisplayVersion);
        key.SetValue("Publisher", "RGB Unifier");
        key.SetValue("DisplayIcon", InstalledExe);
        key.SetValue("InstallLocation", InstallDir);
        key.SetValue("UninstallString", $"\"{InstalledExe}\" {UninstallFlag}");
        key.SetValue("NoModify", 1, Microsoft.Win32.RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, Microsoft.Win32.RegistryValueKind.DWord);
        try { key.SetValue("EstimatedSize", (int)(new FileInfo(InstalledExe).Length / 1024), Microsoft.Win32.RegistryValueKind.DWord); } catch { }
    }

    private static string? _pendingDelete;

    /// <summary>Entfernt Autostart, Verknüpfungen und den Eintrag unter "Apps". Die Ordner löscht danach <see cref="DeleteFilesAfterExit"/>.</summary>
    public static void Uninstall(bool removeSettings)
    {
        try { Autostart.Set(false); } catch { }
        // nur Verknüpfungen löschen, die wirklich auf die installierte Kopie zeigen
        foreach (var link in new[] { StartMenuLink, DesktopLink })
            try { if (File.Exists(link) && PointsToInstalled(link)) File.Delete(link); } catch { }
        try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch { }

        var folders = new List<string> { InstallDir };
        string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RGB Unifier");
        string local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RGB Unifier");
        if (removeSettings) { folders.Add(data); folders.Add(local); }

        // Die laufende exe kann sich nicht selbst löschen – das erledigt ein kurzer Befehl nach dem Beenden
        _pendingDelete = string.Join(" & ", folders.Select(f => $"rmdir /s /q \"{f}\""));
    }

    /// <summary>Ganz am Schluss aufrufen: die laufende exe kann sich nicht selbst löschen – ein kurzer Befehl tut es nach dem Beenden.</summary>
    public static void DeleteFilesAfterExit()
    {
        if (_pendingDelete == null) return;
        // "timeout" geht ohne Konsolenfenster nicht – ping wartet zuverlässig ca. 3 Sekunden
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping 127.0.0.1 -n 4 >nul & {_pendingDelete}")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            WorkingDirectory = Path.GetTempPath(),
        });
    }

    private static bool PointsToInstalled(string path)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell");
        if (type == null) return false;
        dynamic shell = Activator.CreateInstance(type)!;
        dynamic link = shell.CreateShortcut(path);
        string target = link.TargetPath;
        if (string.IsNullOrWhiteSpace(target)) return false;
        return string.Equals(Path.GetFullPath(target), Path.GetFullPath(InstalledExe), StringComparison.OrdinalIgnoreCase);
    }

    private static void CreateShortcut(string path)
    {
        // eine Desktop-Verknüpfung, die auf eine andere Kopie zeigt (z. B. eine selbst gebaute), nicht überschreiben
        if (File.Exists(path) && !PointsToInstalled(path)) return;
        var type = Type.GetTypeFromProgID("WScript.Shell");
        if (type == null) return;
        dynamic shell = Activator.CreateInstance(type)!;
        dynamic link = shell.CreateShortcut(path);
        link.TargetPath = InstalledExe;
        link.WorkingDirectory = InstallDir;
        link.IconLocation = InstalledExe + ",0";
        link.Description = Loc.T("RGB-Beleuchtung aller Marken in einer App");
        link.Save();
    }
}
