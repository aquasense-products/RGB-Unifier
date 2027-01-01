using System.Diagnostics;
using System.IO;
using System.Reflection;

namespace RgbZentrale;

/// <summary>
/// Treiber-DLL von Logitech (LED SDK). In der Freunde-Version steckt sie in der exe selbst
/// und wird beim Start in einen Ordner ausgepackt – so reicht eine einzige Datei. Corsair: siehe CorsairDriver.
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
    /// Die App liefert sie nicht mehr mit (dafür bräuchte man eine Visual-Studio-Lizenz), sondern verweist auf Microsofts Download.
    /// Ältere Versionen haben Kopien in den Treiber-Ordner gelegt; die werden weiter benutzt. Windows sucht dort nicht selbst,
    /// darum laden wir sie vorher.
    /// </summary>
    private static readonly string[] Runtimes = { "msvcr120.dll", "vcruntime140.dll", "vcruntime140_1.dll", "msvcp140.dll" };

    /// <summary>Für den Fehlerbericht: welche Laufzeit-DLLs aus der App kamen (statt aus Windows).</summary>
    public static string RuntimeStatus { get; private set; } = "nicht geprüft";

    /// <summary>Weder in Windows noch im Treiber-Ordner gefunden.</summary>
    public static IReadOnlyList<string> MissingRuntimes { get; private set; } = Array.Empty<string>();

    /// <summary>Fehlende Laufzeit-DLLs aus dem Treiber-Ordner laden. Vorhandene Windows-Versionen haben Vorrang.</summary>
    public static void PreloadRuntimes()
    {
        string system = Environment.SystemDirectory;
        var own = new List<string>();
        var missing = new List<string>();
        foreach (string name in Runtimes)
        {
            if (File.Exists(Path.Combine(system, name))) continue;
            string path = Path.Combine(Dir, name);
            try
            {
                if (File.Exists(path)) { System.Runtime.InteropServices.NativeLibrary.Load(path); own.Add(name); }
                else { own.Add(name + " (fehlt!)"); missing.Add(name); }
            }
            catch (Exception ex) { own.Add($"{name} (Fehler: {ex.Message})"); }
        }
        MissingRuntimes = missing;
        RuntimeStatus = own.Count == 0 ? "alle in Windows vorhanden" : "nicht in Windows, aus dem Treiber-Ordner: " + string.Join(", ", own);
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

    /// <summary>„1.11“, „1.11.2“ oder bei kleinen Zwischenversionen „1.11.0.1“.</summary>
    public static string Version
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v == null ? "?" : v.Revision > 0 ? v.ToString(4) : v.Build > 0 ? $"{v.Major}.{v.Minor}.{v.Build}" : $"{v.Major}.{v.Minor}";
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
        string logo = WriteLogo(InstallDir);
#if UPDATETEST
        return;   // Testversion: keine Verknüpfungen, kein Eintrag unter "Apps"
#endif

        CreateShortcut(StartMenuLink, logo);
        if (desktopShortcut || File.Exists(DesktopLink)) CreateShortcut(DesktopLink, logo);   // vorhandene auffrischen
        SHChangeNotify(0x08000000, 0, 0, 0);   // Symbole neu einlesen

        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(UninstallKey);
        key.SetValue("DisplayName", "RGB Unifier");
        key.SetValue("DisplayVersion", Version);
        key.SetValue("Publisher", "RGB Unifier");
        key.SetValue("DisplayIcon", InstalledExe);
        key.SetValue("InstallLocation", InstallDir);
        key.SetValue("UninstallString", $"\"{InstalledExe}\" {UninstallFlag}");
        key.SetValue("NoModify", 1, Microsoft.Win32.RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, Microsoft.Win32.RegistryValueKind.DWord);
        try { key.SetValue("EstimatedSize", (int)(new FileInfo(InstalledExe).Length / 1024), Microsoft.Win32.RegistryValueKind.DWord); } catch { }
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll")] private static extern void SHChangeNotify(int what, uint flags, nint item1, nint item2);

    /// <summary>
    /// Legt das Logo als eigene Datei ab und gibt den Ort für Verknüpfungen zurück. Windows merkt sich Symbole nach ihrem Ort:
    /// Nach dem Update auf 1.12.1 zeigte die Taskleiste weiter das alte Logo, obwohl in der exe das neue steckte.
    /// Der Name hängt am Inhalt, ein neues Logo hat also immer einen neuen Ort.
    /// </summary>
    public static string WriteLogo(string folder)
    {
        try
        {
            using var source = typeof(Installer).Assembly.GetManifestResourceStream("icon.ico")!;
            using var copy = new MemoryStream();
            source.CopyTo(copy);
            byte[] bytes = copy.ToArray();
            string path = Path.Combine(folder, $"Logo {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))[..8]}.ico");
            File.WriteAllBytes(path, bytes);
            foreach (string old in Directory.GetFiles(folder, "Logo ????????.ico"))
                if (!string.Equals(old, path, StringComparison.OrdinalIgnoreCase)) try { File.Delete(old); } catch { }
            return path;
        }
        catch (Exception ex)
        {
            DiagLog.Add("Logo", ex);
            return InstalledExe + ",0";
        }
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

    private static void CreateShortcut(string path, string logo)
    {
        // eine Desktop-Verknüpfung, die auf eine andere Kopie zeigt (z. B. eine selbst gebaute), nicht überschreiben
        if (File.Exists(path) && !PointsToInstalled(path)) return;
        var type = Type.GetTypeFromProgID("WScript.Shell");
        if (type == null) return;
        dynamic shell = Activator.CreateInstance(type)!;
        dynamic link = shell.CreateShortcut(path);
        link.TargetPath = InstalledExe;
        link.WorkingDirectory = InstallDir;
        link.IconLocation = logo.EndsWith(",0") ? logo : logo + ",0";
        link.Description = Loc.T("RGB-Beleuchtung aller Marken in einer App");
        link.Save();
    }
}
