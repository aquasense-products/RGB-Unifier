using System.Windows;
using System.Windows.Controls;

namespace RgbZentrale;

/// <summary>Startbefehle ausführen und den gewählten Bildschirm merken (seit 1.12).</summary>
public partial class MainWindow
{
    /// <summary>Befehle aus einer Verknüpfung oder vom Stream Deck. Das Fenster bleibt dabei, wie es ist.</summary>
    public void RunCommands(List<StartCommand> commands)
    {
        if (_reallyExit) return;   // sonst würden beim Beenden noch einmal Einstellungen geschrieben
        var shown = new List<string>();
        foreach (var (kind, value) in commands)
        {
            switch (kind)
            {
                case "profil":
                    int index = _settings.UsageProfiles.FindIndex(p => string.Equals(p.Name.Trim(), value, StringComparison.CurrentCultureIgnoreCase));
                    if (index >= 0)
                    {
                        SelectProfileTab(index);
                        _scheduleDone = DueRule(ValidRules(), DateTime.Now)?.Key;   // gleich nach dem Start würde der Zeitplan es sonst ersetzen
                    }
                    shown.Add(index >= 0 ? _settings.UsageProfiles[index].Name : Loc.F($"Profil „{value}“ gibt es nicht"));
                    break;
                case "licht":
                    if (value == "um" || value == "aus" != _engine.Off) TogglePower();
                    shown.Add(_engine.Off ? Loc.T("Licht aus") : Loc.T("Licht an"));
                    break;
                case "helligkeit" when int.TryParse(value, out int percent):
                    BrightnessSlider.Value = percent;
                    shown.Add(Loc.F($"Helligkeit {percent} %"));
                    break;
            }
        }
        if (_settings.Osd && shown.Count > 0) ShowOsd(shown[0], string.Join(" · ", shown.Skip(1)));
    }

    private void CopyCommand(string profile)
    {
        try
        {
            Clipboard.SetText(StartCommands.For(Environment.ProcessPath ?? Installer.InstalledExe, profile));
            ShowOsd(Loc.T("Startbefehl kopiert"), Loc.T("Für eine Verknüpfung oder das Stream Deck"));
        }
        catch { ShowOsd(Loc.T("Kopieren ging gerade nicht, bitte nochmal versuchen.")); }
    }

    private void OnDisplaysChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        if (!_reallyExit && _engine.Mode == LightMode.Screen) FillScreenChoice(ScreenPanel, Monitors.All());
    });

    /// <summary>Welcher Bildschirm gespiegelt wird. Mit nur einem gibt es nichts zu wählen.</summary>
    private void FillScreenChoice(Panel root, List<MonitorArea> screens)
    {
        root.Children.Clear();
        if (screens.Count < 2) return;
        root.Children.Add(new TextBlock { Text = Loc.T("Welcher Bildschirm?"), Style = (Style)FindResource("SectionTitle"), Margin = new Thickness(0, 0, 0, 8) });
        var row = new WrapPanel();
        var chosen = Monitors.Pick(screens, _settings.MirrorScreen);
        string group = "Mirror" + Guid.NewGuid().ToString("N");
        int number = 1;
        foreach (var s in screens.OrderBy(s => !s.Primary).ThenBy(s => s.X))
        {
            string name = s.Primary ? "" : s.Name;   // der Hauptbildschirm bleibt es auch, wenn Windows die Namen neu vergibt
            var b = new RadioButton
            {
                Style = (Style)FindResource("SegButton"), GroupName = group, IsChecked = s == chosen, Margin = new Thickness(0, 0, 6, 6),
                Content = s.Primary ? Loc.T("Hauptbildschirm") : Loc.F($"Bildschirm {++number}"), ToolTip = Tip($"{s.W} × {s.H}"),
            };
            b.Checked += (_, _) =>
            {
                _settings.MirrorScreen = _engine.MirrorScreen = name;
                SaveSoon();
            };
            row.Children.Add(b);
        }
        root.Children.Add(row);
    }

    private void Cover_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _settings.CoverColors = _engine.CoverColors = CoverCheck.IsChecked == true;
        SaveSoon();
    }
}
