using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RgbZentrale;

/// <summary>Kleines Fenster beim ersten Start der Freunde-Version: installieren oder nur so starten.</summary>
public sealed class SetupWindow : Window
{
    public bool Install { get; private set; }
    public bool DesktopShortcut => _desktop.IsChecked == true;
    private readonly CheckBox _desktop;

    public SetupWindow(bool update)
    {
        Title = Loc.T("RGB Unifier einrichten");
        Width = 470;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = (Brush)Application.Current.FindResource("Bg");
        Foreground = (Brush)Application.Current.FindResource("Text");
        FontFamily = new FontFamily("Segoe UI");

        var panel = new StackPanel { Margin = new Thickness(26, 22, 26, 22) };
        panel.Children.Add(new TextBlock
        {
            Text = update ? Loc.F($"RGB Unifier {Installer.DisplayVersion} aktualisieren") : Loc.T("Willkommen bei RGB Unifier"),
            FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10),
        });
        panel.Children.Add(Hint(update
            ? Loc.T("RGB Unifier ist auf diesem PC schon installiert. „Aktualisieren“ ersetzt die installierte Version durch diese – deine Einstellungen bleiben erhalten.")
            : Loc.T("Eine App für die RGB-Beleuchtung aller Marken. Beim Installieren landet RGB Unifier im Startmenü und kann mit Windows starten. Adminrechte braucht es nicht.")));
        panel.Children.Add(Hint(Loc.T("Damit deine Geräte gefunden werden, muss die Software deiner Marke laufen – z. B. iCUE (dort „SDK aktivieren“), G Hub oder Razer Synapse.")));

        _desktop = new CheckBox { Content = Loc.T("Verknüpfung auf dem Desktop"), IsChecked = true, Margin = new Thickness(0, 6, 0, 18) };
        if (!update) panel.Children.Add(_desktop);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, update ? 12 : 0, 0, 0) };
        var later = new Button { Content = Loc.T("Ohne Installation starten"), Style = (Style)Application.Current.FindResource("KnopfLeise"), Margin = new Thickness(0, 0, 10, 0) };
        later.Click += (_, _) => { Install = false; DialogResult = true; };
        var install = new Button { Content = update ? Loc.T("Aktualisieren") : Loc.T("Installieren"), Style = (Style)Application.Current.FindResource("Knopf"), IsDefault = true };
        install.Click += (_, _) => { Install = true; DialogResult = true; };
        buttons.Children.Add(later);
        buttons.Children.Add(install);
        panel.Children.Add(buttons);
        Content = panel;

        // dunkle Titelleiste wie im Hauptfenster
        SourceInitialized += (_, _) =>
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            int on = 1, caption = 0x0014100E;
            DwmSetWindowAttribute(hwnd, 20, ref on, sizeof(int));
            DwmSetWindowAttribute(hwnd, 35, ref caption, sizeof(int));
        };
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    private static TextBlock Hint(string text) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 13, Margin = new Thickness(0, 0, 0, 10),
        Foreground = (Brush)Application.Current.FindResource("Text2"),
    };
}
