#if UPDATETEST
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using RGB.NET.Devices.Corsair;

namespace RgbZentrale;

/// <summary>Nur Testversion, „--akku-test ordner“: echte Akkustände lesen (nur lesen) und die Symbole als Bild. Ergebnis in akku.txt.</summary>
public static class BatteryTest
{
    [DllImport("user32")] private static extern int GetGuiResources(IntPtr process, int kind);

    public static void Run(string dir, Action done)
    {
        Directory.CreateDirectory(dir);
        var log = new List<string>();
        void Is(string what, bool ok) => log.Add($"{(ok ? "OK    " : "FEHLER")} {what}");

        // Auswertung ohne Geräte
        const string list = """{"msgId":"x","payload":{"deviceInfos":[{"id":"a","deviceType":"KEYBOARD","state":"ACTIVE"},{"id":"b","deviceType":"MOUSE","state":"ACTIVE","extendedDisplayName":"G502 X PLUS Wireless Gaming Mouse"},{"id":"c","deviceType":"HEADSET","state":"NOT_CONNECTED"}]}}""";
        var devices = GHubBattery.Devices(list);
        Is("nur eingeschaltete Maus/Headset aus der Liste", devices.Count == 1 && devices[0] == ("b", "G502 X PLUS", true));
        Is("leere Antwort: keine Geräte", GHubBattery.Devices("{}").Count == 0 && GHubBattery.Devices("""{"payload":null}""").Count == 0);
        Is("Akku 81 %, lädt", GHubBattery.Battery("""{"payload":{"percentage":81,"charging":true}}""") == (81, true));
        Is("Kabelmaus ohne Akku", GHubBattery.Battery("""{"result":{"code":"NO_SUCH_PATH"}}""") == null);
        Is("Farben: 21 grün, 20 orange, 11 orange, 10 rot", BatteryIcon.ColorFor(21) == BatteryIcon.Good && BatteryIcon.ColorFor(20) == BatteryIcon.Low
            && BatteryIcon.ColorFor(11) == BatteryIcon.Low && BatteryIcon.ColorFor(10) == BatteryIcon.Critical);

        Sheet(Path.Combine(dir, "symbole.png"));
        Finish();

        async void Finish()
        {
            try
            {
                Is("ohne iCUE-Verbindung: leer, kein Absturz", CorsairBattery.Read().Count == 0);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                foreach (var b in await GHubBattery.ReadAsync()) log.Add($"       G Hub: {b} ({clock.ElapsedMilliseconds} ms)");

                // iCUE nur verbinden, keine Beleuchtung übernehmen
                if (CorsairDriver.Find() is { } dll) CorsairDeviceProvider.PossibleX64NativePaths.Insert(0, dll);
                CorsairDeviceProvider.ExclusiveAccess = false;
                await Task.Run(() => CorsairDeviceProvider.Instance.Initialize());
                clock.Restart();
                var corsair = CorsairBattery.Read();
                foreach (var b in corsair) log.Add($"       iCUE: {b} ({clock.ElapsedMilliseconds} ms)");

                // Symbole mit wechselnden Werten: keine Handles verlieren
                var process = System.Diagnostics.Process.GetCurrentProcess().Handle;
                int n = 0;
                var values = new List<BatteryInfo>();
                using (var tray = new BatteryTray(null, () => { }, () => Task.FromResult(values.ToList())))
                {
                    tray.Show(true, true);
                    await Task.Delay(100);
                    Is("nichts verbunden: " + tray.MouseText + " / " + tray.HeadsetText, tray.MouseText == Loc.T("Maus: nicht verbunden"));
                    int Before() => GetGuiResources(process, 0) + GetGuiResources(process, 1);
                    void Step() { values.Clear(); values.Add(new(true, "Maus", n % 101, n % 2 == 0)); values.Add(new(false, "Headset", 100 - n % 101)); n++; tray.Refresh(); }
                    for (int i = 0; i < 20; i++) { Step(); await Task.Delay(5); }
                    int before = Before();
                    for (int i = 0; i < 300; i++) { Step(); await Task.Delay(5); }
                    int after = Before();
                    Is($"300 neue Bilder: Handles {before} → {after}", after - before < 20);
                }

                // Sperre: gleichzeitig lesen und trennen darf nicht abstürzen
                var reads = Task.Run(() => { for (int i = 0; i < 200; i++) CorsairBattery.Read(); });
                await Task.Delay(20);
                lock (CorsairBattery.Gate) CorsairDeviceProvider.Instance.Dispose();
                await reads;
                Is("Lesen während des Trennens", true);

                // so läuft es in der App
                using (var real = new BatteryTray(null, () => { }))
                {
                    real.Show(true, true);
                    await Task.Delay(3000);
                    log.Add($"       Symbole (iCUE getrennt): {real.MouseText} / {real.HeadsetText}");
                }
            }
            catch (Exception ex) { log.Add("FEHLER " + ex); }
            File.WriteAllLines(Path.Combine(dir, "akku.txt"), log);
            done();
        }
    }

    /// <summary>Alle Zustände: oben groß, darunter in echter Größe (16, 20, 24, 32), auf dunkler und heller Leiste.</summary>
    private static void Sheet(string path)
    {
        var cases = new (int? P, bool C)[] { (100, false), (81, true), (61, false), (40, false), (20, false), (10, false), (2, false), (null, false) };
        using var bmp = new Bitmap(cases.Length * 180, 4 * 110);
        using var g = Graphics.FromImage(bmp);
        using var font = new Font("Segoe UI", 9);
        for (int row = 0; row < 4; row++)
        {
            bool light = row >= 2, mouse = row % 2 == 0;
            using var back = new SolidBrush(light ? Color.FromArgb(0xEE, 0xF1, 0xF5) : Color.FromArgb(0x1F, 0x20, 0x24));
            g.FillRectangle(back, 0, row * 110, bmp.Width, 110);
            for (int i = 0; i < cases.Length; i++)
            {
                int x = i * 180 + 8, y = row * 110;
                using (var big = BatteryIcon.Draw(mouse, cases[i].P, cases[i].C, 64, light)) g.DrawImageUnscaled(big, x, y + 8);
                int dx = x + 70;
                foreach (int s in new[] { 16, 20, 24, 32 })
                {
                    using var small = BatteryIcon.Draw(mouse, cases[i].P, cases[i].C, s, light);
                    g.DrawImageUnscaled(small, dx, y + 30);
                    dx += s + 4;
                }
                g.DrawString(cases[i].P is int p ? p + " %" : "aus", font, light ? Brushes.Black : Brushes.White, x + 16, y + 82);
            }
        }
        bmp.Save(path, ImageFormat.Png);
    }
}
#endif
