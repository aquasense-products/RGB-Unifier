using System.Windows;

namespace RgbZentrale;

/// <summary>Akkustand von Maus und Headset als Symbole im Infobereich (seit 1.11.0.5).</summary>
public partial class MainWindow
{
    private BatteryTray? _battery;

    private void InitBattery()
    {
        _battery = new BatteryTray(_tray?.ContextMenuStrip, ShowFromTray);
        _battery.Updated += BatteryLow;
        BatteryToUi();
    }

    /// <summary>Schalter und Symbole an die Einstellungen anpassen (Start, Rückgängig, geladene Sicherung).</summary>
    private void BatteryToUi()
    {
        BatteryMouseCheck.IsChecked = _settings.BatteryMouse;
        BatteryHeadsetCheck.IsChecked = _settings.BatteryHeadset;
        BatteryWarnCheck.IsChecked = _settings.BatteryWarn;
        _battery?.Show(_settings.BatteryMouse, _settings.BatteryHeadset, _settings.BatteryWarn);
    }

    private readonly BatteryAlarm _batteryAlarm = new();

    /// <summary>Fast leer? Dann einmal rot aufblitzen. Ist gerade nichts zu sehen, wartet die Warnung bis zum nächsten Lesen.</summary>
    private void BatteryLow(List<BatteryInfo> list)
    {
        if (!_settings.BatteryWarn || _engine.Dark || !_engine.Devices.Any(d => d.Enabled)) return;
        var low = list.Where(_batteryAlarm.Due).ToList();   // alle fragen, sonst blitzt es beim zweiten Gerät noch einmal
        if (low.Count == 0) return;
        _engine.Flash((255, 0, 0), 3);
        if (_settings.Osd) ShowOsd(Loc.T("Akku fast leer"), string.Join(", ", low.Select(b => $"{b.Name}: {b.Percent} %")));
    }

    private void Battery_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _settings.BatteryMouse = BatteryMouseCheck.IsChecked == true;
        _settings.BatteryHeadset = BatteryHeadsetCheck.IsChecked == true;
        _settings.BatteryWarn = BatteryWarnCheck.IsChecked == true;
        _battery?.Show(_settings.BatteryMouse, _settings.BatteryHeadset, _settings.BatteryWarn);
        SaveSoon();
    }
}
