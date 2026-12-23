#if UPDATETEST
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace RgbZentrale;

public partial class MainWindow
{
    /// <summary>Corsair-Treiber wirklich laden (in den Testordner), Hinweise in der Geräteliste, Ergebnis in treiber.txt.</summary>
    private List<(string, Action)> DriverSteps(string dir)
    {
        var log = new List<string>();
        void Is(string what, bool ok) { log.Add((ok ? "ok      " : "FALSCH  ") + what); File.WriteAllLines(Path.Combine(dir, "treiber.txt"), log); }
        string target = Path.Combine(CorsairDriver.Folder, CorsairDriver.FileName);
        IEnumerable<string> Texts(DependencyObject o)
        {
            if (o is TextBlock t) yield return t.Text;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) foreach (string s in Texts(VisualTreeHelper.GetChild(o, i))) yield return s;
        }
        return new()
        {
            ("t1-hinweise", () =>
            {
                ShowSettings(false);
                Is("nur die Logitech-DLL steckt in der App", typeof(App).Assembly.GetManifestResourceNames().Where(n => n.StartsWith("native/")).SequenceEqual(new[] { "native/LogitechLedEnginesWrapper.dll" }));
                Is("ohne Corsair-Datei wird keine gefunden", CorsairDriver.Find() == null);
                _engine.CorsairNeedsDriver = true; _engine.LogitechNeedsRuntime = true;
                ShowStatuses(connecting: false); UpdateLayout();
                var texts = Texts(BrandList).ToList();
                Is("Zeile für Corsair", texts.Any(t => t.StartsWith(Loc.T("Corsair gefunden – hier Treiber laden"))));
                Is("Zeile für Logitech", texts.Any(t => t.StartsWith(Loc.T("Logitech: Windows-Baustein fehlt – hier klicken"))));
            }),
            ("t2-laden", () =>
            {
                bool refused = false;
                try { CorsairDriver.Save(new byte[] { 1, 2, 3 }); } catch (InvalidDataException) { refused = true; }
                Is("falsches Paket abgelehnt, nichts gespeichert", refused && !File.Exists(target));

                var win = new CorsairDriverWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = 0, ShowActivated = false };
                bool timeout = false;
                var limit = new DispatcherTimer { Interval = TimeSpan.FromSeconds(40) };
                limit.Tick += (_, _) => { timeout = true; win.Close(); };
                win.ContentRendered += (_, _) =>
                {
                    var c = (FrameworkElement)win.Content;
                    SavePng(c, (int)c.ActualWidth, (int)c.ActualHeight, Path.Combine(dir, "treiber-fenster.png"));
                    Is("vor dem Klick wird nichts geladen", !File.Exists(target));
                    win.Go.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                };
                limit.Start();
                bool? result = win.ShowDialog();
                limit.Stop();
                Is($"von Corsair geladen ({win.State.Text})", result == true && !timeout);
                Is("Datei liegt da und wird gefunden", CorsairDriver.Find() == target);
                Is("keine Reste", Directory.GetFiles(CorsairDriver.Folder).Length == 1);
                Is("Prüfsumme der DLL wie bisher", Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(target))) == "D72FD819B91FD1D3B0C3DB2EA17A47DCFE3B38E26269AA967ECFEE10D2E93884");
                // nur laden, nicht verbinden: Micks laufende App behält ihre Geräte
                bool loads = NativeLibrary.TryLoad(target, out nint handle);
                Is("Windows kann sie laden, Funktionen sind da", loads && NativeLibrary.TryGetExport(handle, "CorsairConnect", out _));
                if (loads) NativeLibrary.Free(handle);
            }),
        };
    }
}
#endif
