using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using static RgbZentrale.Gk61LightWindow;

namespace RgbZentrale;

/// <summary>ASUS ROG direkt per USB: Zeile bei den Marken und Fenster zum Einschalten (siehe LightingEngine.Asus.cs).</summary>
public partial class MainWindow
{
    /// <summary>Nur wenn ein unterstütztes Gerät steckt, das niemand sonst steuert.</summary>
    private FrameworkElement? AsusLine() => !_engine.AsusDirectOffered ? null
        : ActionLine(_engine.AsusDirectOn ? _engine.Statuses.FirstOrDefault(s => s is { Brand: "ASUS", Connected: false }) is { } waiting ? $"ASUS: {waiting.Text}" : Loc.T("ASUS ROG direkt ansteuern: einstellen") : Loc.T("ASUS ROG gefunden – hier direkt ansteuern (experimentell)"),
            string.Join("\n", _engine.Statuses.Where(s => s.Brand == "ASUS").Select(s => $"{s.Brand}: {s.Text}")), OpenAsusDirect);

    private void OpenAsusDirect() => new AsusDirectWindow(_engine, (on, leds) =>
    {
        _settings.AsusDirectOn = on;
        _settings.AsusHeaderLeds = leds.ToList();
        _engine.SetAsusDirect(on, leds);
        SaveSettings();
    }) { Owner = this }.ShowDialog();
}

public sealed class AsusDirectWindow : Window
{
    public readonly CheckBox On;
    public readonly List<TextBox> Headers = new();
    public readonly Button ApplyButton;
    public readonly TextBlock State = Hint("");

    private readonly LightingEngine _engine;
    private readonly StackPanel _rows = new() { Margin = new Thickness(0, 4, 0, 10) };
    private readonly Action<bool, int[]> _apply;

    public AsusDirectWindow(LightingEngine engine, Action<bool, int[]> apply)
    {
        (_engine, _apply) = (engine, apply);
        Title = Loc.T("ASUS ROG");
        Width = 540;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)Application.Current.FindResource("Bg");
        Foreground = (Brush)Application.Current.FindResource("Text");
        FontFamily = new FontFamily("Segoe UI");

        var panel = new StackPanel { Margin = new Thickness(26, 22, 26, 22) };
        panel.Children.Add(new TextBlock { Text = Loc.T("ASUS ROG direkt ansteuern"), FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) });
        panel.Children.Add(Hint(Loc.T("Steuert ROG-Mainboards und ROG-Strix-Tastaturen ohne Armoury Crate, direkt per USB. Das ist neu und noch nicht mit echten Geräten getestet.")));
        panel.Children.Add(Hint(Loc.T("Die App schickt nur das laufende Licht und keinen Befehl zum Speichern. Nach dem Ausschalten kann das letzte Bild stehen bleiben, bis das Gerät kurz keinen Strom hat.")));
        panel.Children.Add(Hint(Loc.T("Armoury Crate, OpenRGB und die dynamische Beleuchtung von Windows sollten das Gerät nicht gleichzeitig steuern. Läuft Armoury Crate, pausiert die direkte Steuerung, bis du es beendest und „Übernehmen“ drückst.")));
        On = new CheckBox { Content = Loc.T("ASUS ROG direkt ansteuern (experimentell)"), IsChecked = engine.AsusDirectOn, Margin = new Thickness(0, 4, 0, 10) };
        panel.Children.Add(On);
        panel.Children.Add(_rows);
        panel.Children.Add(State);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var close = new Button { Content = Loc.T("Schließen"), IsCancel = true, Style = (Style)Application.Current.FindResource("KnopfLeise"), Margin = new Thickness(0, 0, 10, 0) };
        ApplyButton = new Button { Content = Loc.T("Übernehmen"), IsDefault = true, Style = (Style)Application.Current.FindResource("Knopf") };
        ApplyButton.Click += (_, _) => { _apply(On.IsChecked == true, Leds()); Refresh(); };
        buttons.Children.Add(close);
        buttons.Children.Add(ApplyButton);
        panel.Children.Add(buttons);
        Content = new Border { Background = Background, Child = panel };
        TitleBar.Dark(this);

        Refresh();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };   // die Anschlüsse stehen erst nach dem Verbinden fest
        timer.Tick += (_, _) => Refresh();
        timer.Start();
        Closed += (_, _) => timer.Stop();
    }

    /// <summary>Eingetragene Zahlen; Anschlüsse ohne Feld behalten ihren Wert.</summary>
    private int[] Leds()
    {
        var leds = _engine.AsusHeaderLeds.Concat(Enumerable.Repeat(0, 4)).Take(Math.Max(Headers.Count, _engine.AsusHeaderLeds.Length)).ToArray();
        for (int i = 0; i < Headers.Count; i++)
        {
            leds[i] = int.TryParse(Headers[i].Text.Trim(), out int n) ? Math.Clamp(n, 0, AsusBoard.MaxHeaderLeds) : 0;
            Headers[i].Text = leds[i].ToString();
        }
        return leds;
    }

    private void Refresh()
    {
        State.Text = _engine.AsusDirectOn ? string.Join("\n", _engine.Statuses.Where(s => s.Brand == "ASUS").Select(s => $"ASUS: {s.Text}")) : "";
        int count = _engine.AsusDirectOn ? _engine.AsusHeaders : 0;
        if (count == Headers.Count && _rows.Children.Count > 0) return;
        _rows.Children.Clear();
        Headers.Clear();
        if (!_engine.AsusBoardPlugged) { _rows.Children.Add(new Border()); return; }
        _rows.Children.Add(Label(Loc.T("LEDs an den ARGB-Anschlüssen")));
        if (count == 0) { _rows.Children.Add(Hint(Loc.T("Die Anschlüsse erscheinen hier, sobald das Mainboard verbunden ist."))); return; }
        _rows.Children.Add(Hint(Loc.T("Das Mainboard weiß nicht, wie viele LEDs angeschlossen sind. Zähle sie zusammen (0 bis 120), bei 0 bleibt der Anschluss unberührt.")));
        for (int i = 0; i < count; i++)
        {
            var box = new TextBox { Text = (i < _engine.AsusHeaderLeds.Length ? _engine.AsusHeaderLeds[i] : 0).ToString(), Width = 70, MaxLength = 3 };
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6), LastChildFill = false };
            row.Children.Add(new TextBlock { Text = Loc.F($"ARGB-Anschluss {i + 1}"), FontSize = 13, Width = 150, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(box);
            Headers.Add(box);
            _rows.Children.Add(row);
        }
    }
}
