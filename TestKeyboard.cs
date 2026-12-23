#if UPDATETEST
using System.IO;
using System.Windows;
using System.Windows.Media;
using RGB.NET.Core;
using Point = System.Windows.Point;
using Rect = System.Windows.Rect;
using WpfColor = System.Windows.Media.Color;

namespace RgbZentrale;

/// <summary>
/// Nur Testversion: Effekt auf einer nachgebildeten PRO X2 RAPID. Links, was die Vorschau zeigt; rechts, was nach der
/// Paket-Auswahl auf den LEDs landet, umgerechnet auf den Bildschirm (LEDs leuchten linear, Bildschirme mit Gamma 2,2).
/// </summary>
public partial class MainWindow
{
    private List<(string, Action)> ErrorCodeSteps(string dir)
    {
        var log = new List<string>();
        void Is(string what, bool ok) { log.Add((ok ? "ok      " : "FALSCH  ") + what); File.WriteAllLines(Path.Combine(dir, "fehlercode.txt"), log); }
        string user = Environment.UserName, pc = Environment.MachineName;
        return new()
        {
            ("f1-idee", () => { ShowSettings(true); TabFeedback.IsChecked = true; Is("bei Idee kein Fehlercode", FeedbackReportRow.Visibility != Visibility.Visible); }),
            ("f2-problem", () => { FeedbackBug.IsChecked = true; FeedbackBox.Text = "Meine Maus bleibt dunkel."; Is("bei Problem sichtbar, nicht angehakt", FeedbackReportRow.Visibility == Visibility.Visible && FeedbackReportCheck.IsChecked != true); }),
            ("f3-code", () =>
            {
                Is("ohne Haken kein Code", !FeedbackText()!.Value.Body.Contains(ErrorCode.Prefix));
                DiagLog.Add("Test", new IOException($@"Zugriff auf C:\Users\{user}\AppData\Local\geheim.txt verweigert, {user} auf {pc}, 192.168.178.20, max.muster@web.de, \\?\hid#vid_046d&pid_c364#8&1a2b3c#x"));
                FeedbackReportCheck.IsChecked = true;
                var (title, body) = FeedbackText()!.Value;
                string back = ErrorCode.Read(body) ?? "";
                File.WriteAllText(Path.Combine(dir, "code.txt"), body);
                File.WriteAllText(Path.Combine(dir, "inhalt.txt"), back);
                Is("Code liest sich wieder genau so", back == FeedbackReport());
                Is("Geräte und Meldung stehen drin", back.Contains("G502 X") && back.Contains("geheim.txt"));
                foreach (var secret in new[] { user, pc, "192.168", "muster", "1a2b3c", "Users", "SITZUNGSPROTOKOLL" })
                    Is($"nicht enthalten: {(secret == user ? "Benutzername" : secret == pc ? "PC-Name" : secret)}", !back.Contains(secret, StringComparison.OrdinalIgnoreCase));
                string file = File.ReadAllText(DiagnosticReport.Write(_engine, _settings, dir));
                Is("Bericht als Datei ebenfalls ohne Namen", !file.Contains(user, StringComparison.OrdinalIgnoreCase) && file.Contains("SITZUNGSPROTOKOLL"));
                int url = GitHubProject.FeedbackUrl(title, body).Length;
                Is($"passt in den GitHub-Link ({url} von 7000 Zeichen)", url <= 7000);
                Is("Versionen bleiben lesbar", Privacy.Clean("Windows 10.0.26100.0, App 1.10.0").Contains("10.0.26100.0"));
                Is("kaputter Code = nichts", ErrorCode.Read("RGBF1-kaputt!!") == null && ErrorCode.Read("Hallo") == null);
                FeedbackIdea.IsChecked = true;
                Is("bei Idee geht kein Code mit", !FeedbackText()!.Value.Body.Contains(ErrorCode.Prefix));
                FeedbackBug.IsChecked = true;
                var win = new ErrorCodeWindow(FeedbackReport()) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = 0, ShowActivated = false };
                win.Show(); win.UpdateLayout();
                SavePng((Visual)win.Content, (int)((FrameworkElement)win.Content).ActualWidth, (int)((FrameworkElement)win.Content).ActualHeight, Path.Combine(dir, "f4-inhalt.png"));
                win.Close();
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var licenses = new LicenseWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = 0, ShowActivated = false };
                licenses.Show(); licenses.UpdateLayout();
                Is($"Lizenzfenster öffnet flott ({watch.ElapsedMilliseconds} ms)", watch.ElapsedMilliseconds < 1000);
                SavePng((Visual)licenses.Content, (int)((FrameworkElement)licenses.Content).ActualWidth, (int)((FrameworkElement)licenses.Content).ActualHeight, Path.Combine(dir, "lizenzen.png"));
                string text = ((System.Windows.Controls.DockPanel)((System.Windows.Controls.Border)licenses.Content).Child).Children.OfType<System.Windows.Controls.TextBox>().Single().Text;
                licenses.Close();
                foreach (string part in new[] { "RGB.NET", "OpenRGB.NET", "HidSharp", "NAudio", "Grpc.Net.Client", "Google.Protobuf", "Sanford.Multimedia.Midi", "Microsoft.Extensions.Logging.Abstractions", "WinRT.Runtime", "Microsoft.Windows.SDK.NET", "LESSER GENERAL PUBLIC LICENSE", "Apache License" })
                    Is("Lizenzen nennen " + part, text.Contains(part));
            }),
            ("lizenzpunkt", () =>
            {
                TabGeneral.IsChecked = true;
                UpdateLayout();
                SettingsScroll.ScrollToEnd();
                // Knopf wirklich drücken; das Fenster ist modal, deshalb schließt es sich hier selbst
                bool opened = false;
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () =>
                {
                    foreach (var w in OwnedWindows.OfType<LicenseWindow>().ToList()) { opened = true; w.Close(); }
                });
                var group = (System.Windows.Controls.Border)PageGeneral.Children[^1];
                ((System.Windows.Controls.DockPanel)group.Child).Children.OfType<System.Windows.Controls.Button>().Single()
                    .RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Is("Knopf öffnet das Lizenzfenster", opened);
            }),
        };
    }

    public static void RenderKeyboard(string file, LightMode mode)
    {
        var ids = Enum.GetValues<LedId>().Where(i => LogitechDirect.Zone(i) != 0 && i != LedId.Keyboard_NonUsTilde).Distinct().ToArray();
        var (xs, ys, _) = KeyboardGeometry.Estimate(ids);
        var encoder = new KeyFrameEncoder(ids.Select(LogitechDirect.Zone).ToArray());
        const int cols = 3, rows = 10, kw = 300, kh = 105, gap = 10;
        const double step = 1 / 30.0, every = 0.4;
        int cellW = kw * 2 + gap * 3;
        var dv = new DrawingVisual();
        int shots = cols * rows, taken = 0, frames = 0;
        double violetScreen = 0, violetLed = 0, lit = 0, maxLit = 0, sumLit = 0;
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, cellW * cols, rows * (kh + gap)));
            for (double t = 0; taken < shots; t += step)
            {
                var ctx = new EffectContext { Mode = mode, T = t, RealTime = t, C1 = (0, 170, 255), C2 = (255, 0, 140) };
                var screen = new (double R, double G, double B)[ids.Length];
                var send = new (byte, byte, byte)[ids.Length];
                for (int i = 0; i < ids.Length; i++)
                {
                    var p = new LedPoint(xs[i], ys[i], xs[i], ys[i], i, false, 1, ids.Length, ids[i], 0.33, false, "", 0.33);
                    ctx.ForLeds = false;
                    screen[i] = Effects.Final(p, ctx);
                    ctx.ForLeds = true;
                    var led = Effects.Final(p, ctx);
                    send[i] = (B(led.R), B(led.G), B(led.B));
                }
                encoder.Encode(send, 7);
                var seen = encoder.Shown.Select(c => (R: Eye(c.R), G: Eye(c.G), B: Eye(c.B))).ToArray();
                frames++;
                violetScreen += screen.Count(Violet) / (double)ids.Length;
                violetLed += seen.Count(Violet) / (double)ids.Length;
                lit = seen.Count(c => c.R + c.G + c.B > 380) / (double)ids.Length;
                sumLit += lit; maxLit = Math.Max(maxLit, lit);
                if (t < 0.5 + taken * every) continue;
                double x0 = taken % cols * cellW + gap, y0 = taken / cols * (kh + gap);
                for (int i = 0; i < ids.Length; i++)
                {
                    void Key((double R, double G, double B) c, double left) => dc.DrawRectangle(new System.Windows.Media.SolidColorBrush(WpfColor.FromRgb(B(c.R), B(c.G), B(c.B))), null,
                        new Rect(left + xs[i] * kw - 7, y0 + ys[i] * kh - 6, 14, 13));
                    Key(screen[i], x0); Key(seen[i], x0 + kw + gap);
                }
                taken++;
            }
        }
        SavePng(dv, cellW * cols, rows * (kh + gap), file, 1);
        File.WriteAllText(Path.ChangeExtension(file, ".txt"),
            $"{mode}: violette Tasten Vorschau {violetScreen / frames:P0}, LEDs {violetLed / frames:P0}; helle Tasten im Schnitt {sumLit / frames:P1}, höchstens {maxLit:P0}");

        // Gewitter auf kleinen Geräten: Blitze müssen zu sehen sein, ohne dass jedes Mal alles leuchtet
        if (mode == LightMode.Thunder)
            foreach (var (name, x, y, asp) in new[]
            {
                ("Maus 11 LEDs", Enumerable.Range(0, 11).Select(i => i == 0 ? 0.5 : i < 6 ? 0.12 : 0.88).ToArray(), Enumerable.Range(0, 11).Select(i => i == 0 ? 0.2 : 0.1 + (i - 1) % 5 * 0.2).ToArray(), 1.6),
                ("Leiste 9 LEDs", Enumerable.Range(0, 9).Select(i => (i + 0.5) / 9).ToArray(), Enumerable.Repeat(0.5, 9).ToArray(), 0.2),
                ("Headset 2 LEDs", new[] { 0.2, 0.8 }, new[] { 0.5, 0.5 }, 1.0),
                ("Maus 1 LED", new[] { 0.5 }, new[] { 0.5 }, 1.6),
            })
            {
                bool flat = y.Max() - y.Min() < 0.2;
                int all = 0, some = 0, steps = 3000;
                for (int f = 0; f < steps; f++)
                {
                    var ctx = new EffectContext { Mode = mode, T = f * step, RealTime = f * step, ForLeds = true };
                    int on = Enumerable.Range(0, x.Length).Count(i => Effects.Final(new LedPoint(x[i], y[i], x[i], y[i], i, flat, 1, x.Length, LedId.Invalid, asp, false, "", asp), ctx).G > 80);
                    if (on > 0) some++;
                    if (on == x.Length) all++;
                }
                File.AppendAllText(Path.ChangeExtension(file, ".txt"), $"\n{name}: Blitz sichtbar {some / (double)steps:P0} der Zeit, alle LEDs zugleich {all / (double)steps:P0}");
            }

        static double Eye(byte v) => 255 * Math.Pow(v / 255.0, 1 / 2.2);
        static bool Violet((double R, double G, double B) c)
        {
            double max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B));
            return max > 50 && c.B == max && c.R > c.G && (max - min) / max > 0.4 && (c.R - c.G) / (max - min) > 0.4;
        }
    }
}
#endif
