using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace RgbZentrale;

/// <summary>
/// GK61: Der Echtzeit-Modus übernimmt auch das Tippen. Deshalb schaltet man die Tastatur einmal selbst ein und prüft
/// kurz, ob alle Tasten gehen – ohne Bestätigung per Maus geht die App von allein zurück.
/// </summary>
public partial class MainWindow
{
    private FrameworkElement Gk61Line()
    {
        var line = StatusLine(Loc.T("GK61 gefunden – hier einschalten"), false,
            Loc.T("Die Unterstützung für die GK61 ist neu.\nNach dem Einschalten prüfst du kurz, ob alle Tasten gehen."));
        line.Cursor = System.Windows.Input.Cursors.Hand;
        line.MouseLeftButtonUp += (_, _) => TryGk61();
        return line;
    }

    private void TryGk61()
    {
        if (_engine.Gk61 is { } kb) _settings.DisabledDevices.Remove(kb.Id);   // früher mal ausgeschaltet: für den Test wieder an
        if (!_engine.StartGk61()) return;
        bool keep = new Gk61TestWindow(_engine) { Owner = this }.ShowDialog() == true;
        if (!keep) _engine.StopGk61();
        _settings.Gk61On = keep;
        SaveSettings();
    }
}

public sealed class Gk61TestWindow : Window
{
    public static int Seconds = 40;   // nur Tests ändern das

    public Gk61TestWindow(LightingEngine engine)
    {
        Title = Loc.T("GK61 ausprobieren");
        TitleBar.Dark(this);
        Width = 470;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)Application.Current.FindResource("Bg");
        Foreground = (Brush)Application.Current.FindResource("Text");
        FontFamily = new FontFamily("Segoe UI");

        var panel = new StackPanel { Margin = new Thickness(26, 22, 26, 22) };
        panel.Children.Add(new TextBlock { Text = Loc.T("Geht noch alles?"), FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) });
        panel.Children.Add(Hint(Loc.T("Die Tastatur sollte jetzt den Effekt aus der App zeigen. Tippe hier ein paar Buchstaben und probiere auch Umschalt, Enter und die Fn-Taste (z. B. Pfeiltasten).")));
        var box = new TextBox { MinHeight = 34, FontSize = 14, Padding = new Thickness(8, 6, 8, 6), AcceptsReturn = true, MaxHeight = 90, Margin = new Thickness(0, 0, 0, 12) };
        panel.Children.Add(box);
        panel.Children.Add(Hint(Loc.T("Eigene Tastenbelegungen aus dem GK6X-Programm gelten nicht, solange die App die Tastatur steuert. Gespeichert wird in der Tastatur nichts.")));
        var state = Hint("");
        panel.Children.Add(state);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        // Nur per Maus: Leertaste und Enter sollen beim Tippen nichts bestätigen
        var back = new Button { Content = Loc.T("Zurückschalten"), Focusable = false, Style = (Style)Application.Current.FindResource("KnopfLeise"), Margin = new Thickness(0, 0, 10, 0) };
        back.Click += (_, _) => DialogResult = false;
        var keep = new Button { Content = Loc.T("Alles geht – behalten"), Focusable = false, IsEnabled = false, Style = (Style)Application.Current.FindResource("Knopf") };
        keep.Click += (_, _) => DialogResult = true;
        buttons.Children.Add(back);
        buttons.Children.Add(keep);
        panel.Children.Add(buttons);
        Content = panel;
        Loaded += (_, _) => box.Focus();

        int left = Seconds;
        void Show()
        {
            keep.IsEnabled = engine.Gk61?.Live == true;
            state.Text = engine.Gk61?.Problem is { } problem
                ? Loc.F($"Diese GK61 macht nicht mit ({problem}). Bitte unter „Einstellungen“ einen Fehlerbericht erstellen und verschicken.")
                : Loc.F($"Ohne Antwort schaltet die App in {left} Sekunden von selbst zurück.");
        }
        Show();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            if (engine.Gk61?.Problem == null && --left <= 0) { DialogResult = false; return; }
            Show();
        };
        timer.Start();
        Closed += (_, _) => timer.Stop();
    }

    private static TextBlock Hint(string text) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 13, Margin = new Thickness(0, 0, 0, 10),
        Foreground = (Brush)Application.Current.FindResource("Text2"),
    };
}
