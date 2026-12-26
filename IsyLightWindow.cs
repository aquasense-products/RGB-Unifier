using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using WpfColor = System.Windows.Media.Color;
using static RgbZentrale.Gk61LightWindow;

namespace RgbZentrale;

public partial class MainWindow
{
    private void OpenIsyLight()
    {
        if (_engine.IsyMouse is not { } mouse) return;
        new IsyLightWindow(mouse, _settings.IsyLight, () => _engine.Color1, light => { _settings.IsyLight = light; SaveSettings(); }) { Owner = this }.ShowDialog();
    }
}

/// <summary>Licht der ISY IGM 5000 einstellen. Gesendet wird nur bei „Übernehmen“ – die Maus speichert jede Änderung.</summary>
public sealed class IsyLightWindow : Window
{
    public readonly Button ApplyButton;
    public readonly TextBlock State;
    public readonly Dictionary<int, RadioButton> EffectButtons = new();

    public IsyLightWindow(IsyMouse mouse, IsyLight saved, Func<(byte, byte, byte)> appColor, Action<IsyLight> applied)
    {
        var light = new IsyLight { Effect = saved.Effect, Color = Math.Clamp(saved.Color, 0, IsyMouse.AppColor), Speed = saved.Speed, Brightness = saved.Brightness };
        if (IsyMouse.AllEffects.All(e => e.Id != light.Effect)) light.Effect = 2;

        Title = Loc.T("Licht der ISY-Maus");
        Width = 540;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)Application.Current.FindResource("Bg");
        Foreground = (Brush)Application.Current.FindResource("Text");
        FontFamily = new FontFamily("Segoe UI");

        var panel = new StackPanel { Margin = new Thickness(26, 22, 26, 22) };
        panel.Children.Add(new TextBlock { Text = Loc.T("Licht der ISY IGM 5000"), FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) });
        panel.Children.Add(Hint(Loc.T("Diese Maus speichert jede Änderung. Darum läuft sie nicht mit den Live-Effekten mit, sondern bekommt hier ihr eigenes Licht. „Übernehmen“ ersetzt das bisherige Licht, DPI und Tasten bleiben gleich.")));

        var effects = new WrapPanel { Margin = new Thickness(0, 4, 0, 10) };
        var colors = new WrapPanel();
        var colorRow = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        colorRow.Children.Add(Label(Loc.T("Farbe")));
        colorRow.Children.Add(colors);
        var speedRow = Level(Loc.T("Tempo"), "Isy", 3, light.Speed - 1, v => light.Speed = v + 1);
        var brightRow = Level(Loc.T("Helligkeit"), "Isy", 4, light.Brightness - 1, v => light.Brightness = v + 1);
        var colorButtons = new List<RadioButton>();

        void ShowOptions()
        {
            var e = IsyMouse.AllEffects.First(x => x.Id == light.Effect);
            colorRow.Visibility = e.Colors == IsyMouse.ColorChoice.None ? Visibility.Collapsed : Visibility.Visible;
            speedRow.Visibility = e.Speed ? Visibility.Visible : Visibility.Collapsed;
            brightRow.Visibility = e.Brightness ? Visibility.Visible : Visibility.Collapsed;
            bool rainbow = e.Colors == IsyMouse.ColorChoice.FixedOrRainbow;
            colorButtons[0].Visibility = rainbow ? Visibility.Visible : Visibility.Collapsed;
            if (e.Colors == IsyMouse.ColorChoice.Fixed && light.Color == 0) colorButtons[1].IsChecked = true;
        }

        for (int i = 0; i <= Gk61LightWindow.Colors.Length; i++)
        {
            int index = i;
            object content = i < Gk61LightWindow.Colors.Length ? ColorLabel(i) : Loc.T("Farbe der App");
            var b = Choice(content, "IsyColor", i == light.Color);
            b.Checked += (_, _) => light.Color = index;
            colorButtons.Add(b);
            colors.Children.Add(b);
        }
        foreach (var e in IsyMouse.AllEffects)
        {
            var b = Choice(e.Name, "IsyEffect", e.Id == light.Effect);
            b.Checked += (_, _) => { light.Effect = e.Id; ShowOptions(); };
            EffectButtons[e.Id] = b;
            effects.Children.Add(b);
        }
        panel.Children.Add(Label(Loc.T("Effekt")));
        panel.Children.Add(effects);
        panel.Children.Add(colorRow);
        panel.Children.Add(speedRow);
        panel.Children.Add(brightRow);
        State = Hint("");
        panel.Children.Add(State);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var close = new Button { Content = Loc.T("Schließen"), IsCancel = true, Style = (Style)Application.Current.FindResource("KnopfLeise"), Margin = new Thickness(0, 0, 10, 0) };
        ApplyButton = new Button { Content = Loc.T("Übernehmen"), Style = (Style)Application.Current.FindResource("Knopf") };
        ApplyButton.Click += async (_, _) =>
        {
            ApplyButton.IsEnabled = false;
            State.Text = Loc.T("Wird übertragen …");
            var send = new IsyLight { Effect = light.Effect, Color = light.Color, Speed = light.Speed, Brightness = light.Brightness };
            var color = appColor();
            try
            {
                await Task.Run(() => mouse.Apply(send, color));
                applied(send);
                State.Text = Loc.T("Übernommen und in der Maus gespeichert.");
            }
            catch (Exception ex)
            {
                DiagLog.Add("ISY-Maus Licht", ex);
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
}
