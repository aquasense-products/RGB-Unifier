using System.Windows;

namespace RgbZentrale;

/// <summary>Akkustand von Maus und Headset als Symbole im Infobereich (seit 1.11.0.5).</summary>
public partial class MainWindow
{
    private BatteryTray? _battery;

    private void InitBattery()
    {
        _battery = new BatteryTray(_tray?.ContextMenuStrip, ShowFromTray);
        BatteryToUi();
    }

    /// <summary>Schalter und Symbole an die Einstellungen anpassen (Start, Rückgängig, geladene Sicherung).</summary>
    private void BatteryToUi()
    {
        BatteryMouseCheck.IsChecked = _settings.BatteryMouse;
        BatteryHeadsetCheck.IsChecked = _settings.BatteryHeadset;
        _battery?.Show(_settings.BatteryMouse, _settings.BatteryHeadset);
    }

    private void Battery_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _settings.BatteryMouse = BatteryMouseCheck.IsChecked == true;
        _settings.BatteryHeadset = BatteryHeadsetCheck.IsChecked == true;
        _battery?.Show(_settings.BatteryMouse, _settings.BatteryHeadset);
        SaveSoon();
    }
}
