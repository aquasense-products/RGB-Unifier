using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RgbZentrale;

/// <summary>Zusatz beim Tippen, liegt über dem Haupteffekt. Neue immer hinten anhängen: die Nummern stehen in den Einstellungen.</summary>
public enum KeyLayer { Off, Glow, Wave, Sparks }

public static partial class Effects
{
    /// <summary>So lange dauert der Zusatz nach einem Tastendruck bei normalem Tempo.</summary>
    public const double KeyLayerSeconds = 1.6;
    public const double KeySpeedMin = 0.3, KeySpeedMax = 3;
    public static double KeySpeed(double v) => double.IsFinite(v) ? Math.Clamp(v, KeySpeedMin, KeySpeedMax) : 1;

    /// <summary>
    /// Zusatz beim Tippen über die Effekt-Farbe legen. Effekte, die selbst auf Tasten reagieren, bleiben unverändert –
    /// der für alle genauso wie der eigene eines Geräts.
    /// </summary>
    private static (double R, double G, double B) WithKeyLayer(in LedPoint p, EffectContext c, (double R, double G, double B) color)
    {
        if (c.KeyLayer == KeyLayer.Off || c.Keys.Count == 0 || NeedsKeys(c.Mode)) return color;
        if (c.Own != null && c.Own.TryGetValue(p.Device, out var own) && NeedsKeys(own.Mode)) return color;
        double light = 0;
        foreach (var k in c.Keys)
        {
            double age = (c.RealTime - k.Time) * c.KeySpeed;   // Tempo: die Zeit läuft schneller oder langsamer
            if (k.Click != null || age < 0 || age > KeyLayerSeconds) continue;
            light = Math.Max(light, c.KeyLayer switch
            {
                KeyLayer.Glow => KeySpot(p, k) * Math.Exp(-Math.Max(0, age - 0.1) * 4),
                KeyLayer.Wave => Math.Max(KeySpot(p, k) * Math.Exp(-age * 4),
                    Math.Exp(-Math.Pow((Dist(p, k.GX, k.GY) - age * 0.45) / 0.03, 2)) * (1 - age / 1.6)),
                KeyLayer.Sparks => KeySpark(p, k, age),
                _ => 0,
            });
        }
        return light < 0.004 ? color : MixRaw(color, (c.KeyColor.R, c.KeyColor.G, c.KeyColor.B), Math.Min(1, light));
    }

    /// <summary>1 = genau die gedrückte Taste. Kennt die Tastatur keine Einzeltasten, leuchtet ein breiterer Fleck.</summary>
    private static double KeySpot(in LedPoint p, in KeyPress k)
    {
        if (p.Key != RGB.NET.Core.LedId.Invalid && k.Device != null && k.Led >= 0 && k.Led < k.Device.LedIds.Length)
            return p.Device == k.Device.Id && p.Key == k.Device.LedIds[k.Led] ? 1 : 0;
        return Math.Exp(-Math.Pow(Dist(p, k.GX, k.GY) / (k.Device == null ? 0.08 : 0.018), 2));
    }

    /// <summary>Einzelne LEDs rund um die Taste blitzen nacheinander auf, außen seltener und später.</summary>
    private static double KeySpark(in LedPoint p, in KeyPress k, double age)
    {
        const double reach = 0.16;
        double d = Dist(p, k.GX, k.GY) / reach;
        if (d >= 1) return 0;
        int seed = p.Seed * 31 + (int)(k.Time * 1000 % 100000) * 7;
        if (d > 0.05 && Hash(seed) > 0.75 * (1 - d)) return 0;
        double since = age - d * 0.2 - Hash(seed + 5) * 0.08;
        return since < 0 ? 0 : Math.Exp(-since * 5);
    }
}

public partial class MainWindow
{
    private static string KeyLayerHint(KeyLayer layer) => layer switch
    {
        KeyLayer.Glow => Loc.T("Gedrückte Tasten leuchten kurz auf."),
        KeyLayer.Wave => Loc.T("Von jeder Taste läuft ein Ring über alle Geräte."),
        KeyLayer.Sparks => Loc.T("Rund um jede Taste sprühen Funken."),
        _ => Loc.T("Legt ein Licht über den Effekt, sobald du tippst."),
    } + (layer == KeyLayer.Off ? "" : " " + Loc.T("Tasten werden nur für das Licht genutzt, nichts wird gespeichert."));

    /// <param name="set">Nur was sich geändert hat, der Rest ist null.</param>
    /// <summary>Auswahl „Beim Tippen“ für das Licht hier vorne und für Programm-Profile.</summary>
    private void FillKeyLayer(Panel root, string group, LightMode mode, KeyLayer layer, string hex, double speed, Action<KeyLayer?, string?, double?> set)
    {
        root.Children.Clear();
        bool blocked = Effects.NeedsKeys(mode);
        var hint = new TextBlock { FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("Muted"), Margin = new Thickness(0, 6, 0, 0) };
        var row = new WrapPanel();
        var color = new Button { Style = (Style)FindResource("Swatch"), Background = new SolidColorBrush(WpfOf(hex)), ToolTip = Tip(Loc.T("Farbe ändern")), Margin = new Thickness(6, 0, 0, 0) };
        void Demo() => _engine.KeyDown(0x22, false, demo: true);   // einmal vorführen, als wäre G gedrückt
        var tempo = SliderRow(Loc.T("Tempo"), Effects.KeySpeedMin, Effects.KeySpeedMax, Effects.KeySpeed(speed), v => $"{v:0.0}×", v => set(null, null, v), 0.1);
        tempo.Margin = new Thickness(0, 8, 0, 0);
        tempo.Width = double.NaN;   // so breit wie Platz ist, höchstens wie die anderen Regler
        tempo.MaxWidth = 460;
        tempo.HorizontalAlignment = HorizontalAlignment.Stretch;
        tempo.PreviewMouseLeftButtonUp += (_, _) => Demo();
        void Show()
        {
            color.Visibility = tempo.Visibility = layer == KeyLayer.Off || blocked ? Visibility.Collapsed : Visibility.Visible;
            hint.Text = blocked ? Loc.F($"„{Effects.Info(mode).Name}“ reagiert schon selbst auf Tasten.") : KeyLayerHint(layer);
        }
        foreach (var (value, name) in new[] { (KeyLayer.Off, Loc.T("Aus")), (KeyLayer.Glow, Loc.T("Aufleuchten")), (KeyLayer.Wave, Loc.T("Welle")), (KeyLayer.Sparks, Loc.T("Funken")) })
        {
            var b = new RadioButton { Style = (Style)FindResource("SegButton"), GroupName = group, Content = name, IsChecked = value == layer, IsEnabled = !blocked, Opacity = blocked ? 0.4 : 1 };
            b.Checked += (_, _) =>
            {
                layer = value;
                Show();
                set(layer, null, null);
                if (layer != KeyLayer.Off) Demo();
            };
            row.Children.Add(b);
        }
        color.Click += (_, _) => ShowColorPicker(color, Loc.T("das Tippen"), hex, picked =>
        {
            hex = picked;
            color.Background = new SolidColorBrush(WpfOf(hex));
            set(null, hex, null);   // nur die Farbe: die Auswahl kann noch offen sein, wenn längst ein anderes Profil läuft
        });
        row.Children.Add(color);
        Show();
        root.Children.Add(row);
        root.Children.Add(tempo);
        root.Children.Add(hint);
    }

    private void UpdateKeyLayer() => FillKeyLayer(KeyLayerPanel, "KeyLayerMain", _engine.Mode, _engine.KeyLayer, Settings.ToHex(_engine.KeyColor), _engine.KeySpeed, (layer, hex, speed) =>
    {
        if (layer is { } l) _engine.KeyLayer = l;
        if (hex != null) _engine.KeyColor = Settings.FromHex(hex, (255, 255, 255));
        if (speed is { } v) _engine.KeySpeed = v;
        UpdateKeyHook();
        SaveSoon();
    });
}
