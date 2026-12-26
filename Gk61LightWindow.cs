using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using WpfColor = System.Windows.Media.Color;

namespace RgbZentrale;

public partial class MainWindow
{
    /// <summary>Zeile unter den Geräten für GK61 und ISY-Maus: laufen nicht mit den Live-Effekten mit, sondern haben ein eigenes Fenster.</summary>
    private FrameworkElement OwnLightTile(string name, Action open)
    {
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold });
        text.Children.Add(new TextBlock { Text = Loc.T("Eigenes Licht · hier klicken zum Einstellen"), Foreground = (Brush)FindResource("Muted"), FontSize = 11 });
        var tile = new Border
        {
            Child = text, CornerRadius = new CornerRadius(11), Padding = new Thickness(12, 9, 9, 9), Margin = new Thickness(0, 0, 0, 8),
            Background = new SolidColorBrush(WpfColor.FromArgb(0x0A, 255, 255, 255)), BorderBrush = (Brush)FindResource("GlassLine"), BorderThickness = new Thickness(1),
            Cursor = System.Windows.Input.Cursors.Hand,
        };
        tile.MouseEnter += (_, _) => tile.Background = new SolidColorBrush(WpfColor.FromArgb(0x14, 255, 255, 255));
        tile.MouseLeave += (_, _) => tile.Background = new SolidColorBrush(WpfColor.FromArgb(0x0A, 255, 255, 255));
        tile.MouseLeftButtonUp += (_, _) => open();
        return tile;
    }

    private void OpenGk61Light()
    {
        if (_engine.Gk61Oem is not { } keyboard) return;
        new Gk61LightWindow(keyboard, _settings.Gk61Light, () => (_engine.Color1, _engine.Color2), light => { _settings.Gk61Light = light; SaveSettings(); }) { Owner = this }.ShowDialog();
    }
}

/// <summary>Licht der GK61 einstellen. Gesendet wird nur bei „Übernehmen“ – die Tastatur speichert jede Änderung.</summary>
public sealed class Gk61LightWindow : Window
{
    internal static readonly (string Name, WpfColor Color)[] Colors =
    {
        (Loc.T("Bunt"), WpfColor.FromRgb(200, 200, 200)), (Loc.T("Rot"), WpfColor.FromRgb(255, 40, 40)), (Loc.T("Grün"), WpfColor.FromRgb(40, 220, 80)), (Loc.T("Blau"), WpfColor.FromRgb(50, 90, 255)),
        (Loc.T("Gelb"), WpfColor.FromRgb(255, 220, 40)), ("Pink", WpfColor.FromRgb(255, 50, 220)), (Loc.T("Türkis"), WpfColor.FromRgb(40, 230, 240)), (Loc.T("Weiß"), WpfColor.FromRgb(255, 255, 255)),
    };

    public readonly Button ApplyButton;
    public readonly TextBlock State;
    public readonly Dictionary<int, RadioButton> EffectButtons = new();

    public Gk61LightWindow(Gk61Oem keyboard, Gk61Light saved, Func<((byte, byte, byte), (byte, byte, byte))> appColors, Action<Gk61Light> applied)
    {
        var light = new Gk61Light { Effect = saved.Effect, Color = saved.Color, Speed = saved.Speed, Brightness = saved.Brightness };
        if (Gk61Oem.AllEffects.All(e => e.Id != light.Effect)) light.Effect = Gk61Oem.AppColor;

        Title = Loc.T("Licht der GK61");
        Width = 540;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)Application.Current.FindResource("Bg");
        Foreground = (Brush)Application.Current.FindResource("Text");
        FontFamily = new FontFamily("Segoe UI");

        var panel = new StackPanel { Margin = new Thickness(26, 22, 26, 22) };
        panel.Children.Add(new TextBlock { Text = Loc.T("Licht der GK61"), FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) });
        panel.Children.Add(Hint(Loc.T("Diese GK61 speichert jede Änderung dauerhaft. Darum läuft sie nicht mit den Live-Effekten mit, sondern bekommt hier ihr eigenes Licht. „Übernehmen“ ersetzt das bisherige Licht der Tastatur.")));

        var effects = new WrapPanel { Margin = new Thickness(0, 4, 0, 10) };
        var colors = new WrapPanel();
        var colorRow = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        colorRow.Children.Add(Label(Loc.T("Farbe")));
        colorRow.Children.Add(colors);
        var speedRow = Level(Loc.T("Tempo"), "Gk61", 5, light.Speed, v => light.Speed = v);
        var brightRow = Level(Loc.T("Helligkeit"), "Gk61", 5, light.Brightness, v => light.Brightness = v);
        var colorButtons = new List<RadioButton>();
        var appHint = Hint(Loc.T("Nimmt die Farben, die im Hauptfenster rechts unter „Farben“ stehen (z. B. beim Effekt „Eine Farbe“ oder „Verlauf“). Änderst du sie dort, hier nochmal „Übernehmen“ drücken."));

        void ShowOptions()
        {
            var e = Gk61Oem.AllEffects.First(x => x.Id == light.Effect);
            colorRow.Visibility = e.Colors == Gk61Oem.ColorChoice.None ? Visibility.Collapsed : Visibility.Visible;
            appHint.Visibility = e.Id < 0 ? Visibility.Visible : Visibility.Collapsed;
            speedRow.Visibility = e.Speed ? Visibility.Visible : Visibility.Collapsed;
            brightRow.Visibility = e.Id == 1 ? Visibility.Collapsed : Visibility.Visible;
            bool rainbow = e.Colors == Gk61Oem.ColorChoice.FixedOrRainbow;
            colorButtons[0].Visibility = rainbow ? Visibility.Visible : Visibility.Collapsed;
            if (!rainbow && light.Color == 0) colorButtons[1].IsChecked = true;
        }

        for (int i = 0; i < Colors.Length; i++)
        {
            int index = i;
            var b = Choice(ColorLabel(i), "Gk61Color", i == Math.Clamp(light.Color, 0, 7));
            b.Checked += (_, _) => light.Color = index;
            colorButtons.Add(b);
            colors.Children.Add(b);
        }
        foreach (var e in Gk61Oem.AllEffects)
        {
            var b = Choice(e.Name, "Gk61Effect", e.Id == light.Effect);
            b.Checked += (_, _) => { light.Effect = e.Id; ShowOptions(); };
            EffectButtons[e.Id] = b;
            effects.Children.Add(b);
        }
        panel.Children.Add(Label(Loc.T("Effekt")));
        panel.Children.Add(effects);
        panel.Children.Add(appHint);
        panel.Children.Add(colorRow);
        panel.Children.Add(speedRow);
        panel.Children.Add(brightRow);
        State = Hint(keyboard.Supported ? "" : Loc.F($"Die Tastatur wurde gefunden, aber ihre Ausführung ({keyboard.Signature}) ist der App noch nicht bekannt. Bitte einen Fehlerbericht schicken."));
        panel.Children.Add(State);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var close = new Button { Content = Loc.T("Schließen"), IsCancel = true, Style = (Style)Application.Current.FindResource("KnopfLeise"), Margin = new Thickness(0, 0, 10, 0) };
        ApplyButton = new Button { Content = Loc.T("Übernehmen"), IsEnabled = keyboard.Supported, Style = (Style)Application.Current.FindResource("Knopf") };
        ApplyButton.Click += async (_, _) =>
        {
            ApplyButton.IsEnabled = false;
            State.Text = Loc.T("Wird übertragen …");
            var send = new Gk61Light { Effect = light.Effect, Color = light.Color, Speed = light.Speed, Brightness = light.Brightness };
            var (c1, c2) = appColors();
            try
            {
                await Task.Run(() => keyboard.Apply(send, c1, c2));
                applied(send);
                State.Text = Loc.T("Übernommen und in der Tastatur gespeichert.");
            }
            catch (Exception ex)
            {
                DiagLog.Add("GK61 (OEM) Licht", ex);
                State.Text = Loc.T("Hat nicht geklappt: ") + ex.Message;
            }
            ApplyButton.IsEnabled = true;
        };
        buttons.Children.Add(close);
        buttons.Children.Add(ApplyButton);
        panel.Children.Add(buttons);
        Content = new Border { Background = Background, Child = panel };
        TitleBar.Dark(this);
        ShowOptions();
    }

    /// <summary>Farbpunkt mit Namen, 0 = bunt.</summary>
    internal static StackPanel ColorLabel(int i)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        Brush fill = i > 0 ? new SolidColorBrush(Colors[i].Color)
            : new LinearGradientBrush(new GradientStopCollection { new(WpfColor.FromRgb(255, 60, 60), 0), new(WpfColor.FromRgb(60, 220, 90), 0.5), new(WpfColor.FromRgb(70, 100, 255), 1) }, 0);
        content.Children.Add(new Ellipse { Width = 11, Height = 11, Fill = fill, Margin = new Thickness(0, 1, 6, 0), VerticalAlignment = VerticalAlignment.Center });
        content.Children.Add(new TextBlock { Text = Colors[i].Name });
        return content;
    }

    internal static RadioButton Choice(object content, string group, bool on) => new()
    {
        Content = content, GroupName = group, IsChecked = on, Margin = new Thickness(0, 0, 6, 6), Style = (Style)Application.Current.FindResource("SegButton"),
    };

    internal static StackPanel Level(string name, string group, int count, int value, Action<int> changed)
    {
        var row = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        row.Children.Add(Label(name));
        var choices = new WrapPanel();
        for (int i = 0; i < count; i++)
        {
            int level = i;
            var b = Choice((i + 1).ToString(), group + name, i == Math.Clamp(value, 0, count - 1));
            b.Checked += (_, _) => changed(level);
            choices.Children.Add(b);
        }
        row.Children.Add(choices);
        return row;
    }

    internal static TextBlock Label(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, FontSize = 13, Margin = new Thickness(0, 0, 0, 6) };

    internal static TextBlock Hint(string text) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 13, Margin = new Thickness(0, 0, 0, 10),
        Foreground = (Brush)Application.Current.FindResource("Text2"),
    };
}
