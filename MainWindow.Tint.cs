using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RgbZentrale;

/// <summary>Farbabgleich je Gerät und die Farbe der Feststelltaste (seit 1.12).</summary>
public partial class MainWindow
{
    /// <summary>Id des Geräts, das gerade abgeglichen wird – solange leuchtet alles weiß.</summary>
    private string? _tintFor;

    private static double[] CleanTint(double[]? saved)
    {
        var tint = new double[] { 1, 1, 1 };
        for (int i = 0; i < 3 && i < (saved?.Length ?? 0); i++)
            if (double.IsFinite(saved![i])) tint[i] = Math.Clamp(saved[i], 0.2, 1);
        return tint;
    }

    private void CloseTint()
    {
        _tintFor = null;
        _engine.ShowWhite(0);
    }

    private void AddTintSection(DeviceEntry device)
    {
        if (_tintFor != device.Id)
        {
            var open = new Button { Style = (Style)FindResource("KnopfKlein"), Content = Loc.T("Farbabgleich …"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 4) };
            open.Click += (_, _) => { _tintFor = device.Id; _engine.ShowWhite(60); UpdateTargetPanel(); };
            DevicePanel.Children.Add(open);
            var t = device.Tint;
            if (t.Any(v => v < 1)) DevicePanel.Children.Add(Note(Loc.F($"Abgeglichen: Rot {t[0] * 100:0} %, Grün {t[1] * 100:0} %, Blau {t[2] * 100:0} %")));
            return;
        }

        DevicePanel.Children.Add(Note(Loc.T("Alles leuchtet weiß. Zieh die Farben zurück, von denen dieses Gerät zu viel hat, bis es zu den anderen passt.")));
        string[] names = { Loc.T("Rot"), Loc.T("Grün"), Loc.T("Blau") };
        for (int i = 0; i < 3; i++)
        {
            int channel = i;
            DevicePanel.Children.Add(FullWidth(SliderRow(names[i], 20, 100, device.Tint[i] * 100, v => $"{v:0} %", v => SetTint(device, channel, v))));
        }
        var row = new WrapPanel { Margin = new Thickness(0, 2, 0, 4) };
        var done = new Button { Style = (Style)FindResource("KnopfKlein"), Content = Loc.T("Fertig"), Margin = new Thickness(0, 0, 8, 0) };
        done.Click += (_, _) => { CloseTint(); UpdateTargetPanel(); };
        var reset = new Button { Style = (Style)FindResource("KnopfKlein"), Content = Loc.T("Zurücksetzen") };
        reset.Click += (_, _) => { _settings.DeviceTint.Remove(device.Id); device.Tint = CleanTint(null); SaveSoon(); _engine.ShowWhite(60); UpdateTargetPanel(); };
        row.Children.Add(done);
        row.Children.Add(reset);
        DevicePanel.Children.Add(row);
    }

    private void SetTint(DeviceEntry device, int channel, double percent)
    {
        var tint = (double[])device.Tint.Clone();   // nicht im Feld ändern, das Licht liest es gleichzeitig
        tint[channel] = Math.Round(percent / 100, 2);
        device.Tint = tint;
        if (tint.All(v => v > 0.995)) _settings.DeviceTint.Remove(device.Id); else _settings.DeviceTint[device.Id] = tint;
        _engine.ShowWhite(60);
        SaveSoon();
    }

    private void ShowCapsColor()
    {
        _engine.CapsColor = Settings.FromHex(_settings.CapsColor, (255, 255, 255));
        CapsColorButton.Background = new SolidColorBrush(WpfOf(Settings.ToHex(_engine.CapsColor)));
        CapsColorButton.ToolTip ??= Tip(Loc.T("Farbe ändern"));
        CapsColorButton.Visibility = CapsCheck.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CapsColor_Click(object sender, RoutedEventArgs e) =>
        ShowColorPicker(CapsColorButton, Loc.T("die Feststelltaste"), _settings.CapsColor, hex =>
        {
            _settings.CapsColor = hex;
            ShowCapsColor();
            SaveSoon();
        });
}
