using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RgbZentrale;

/// <summary>
/// Weiches Scrollen mit dem Mausrad: statt in 48-Pixel-Sprüngen gleitet die Liste zum Ziel.
/// In XAML per local:SmoothScroll.Enabled="True" an einen ScrollViewer gehängt.
/// </summary>
public static class SmoothScroll
{
    public static readonly DependencyProperty EnabledProperty =
        DependencyProperty.RegisterAttached("Enabled", typeof(bool), typeof(SmoothScroll), new PropertyMetadata(false, OnChanged));

    public static bool GetEnabled(DependencyObject d) => (bool)d.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject d, bool v) => d.SetValue(EnabledProperty, v);

    private sealed class State { public double Target; }

    private static readonly Dictionary<ScrollViewer, State> Moving = new();
    private static bool _hooked;

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ScrollViewer sv) return;
        if ((bool)e.NewValue) sv.PreviewMouseWheel += OnWheel;
        else sv.PreviewMouseWheel -= OnWheel;
    }

    private static void OnWheel(object sender, MouseWheelEventArgs e)
    {
        var sv = (ScrollViewer)sender;
        if (sv.ScrollableHeight <= 0) return;   // nichts zu scrollen: Rad an den Eltern weitergeben
        if (!Moving.TryGetValue(sv, out var st))
        {
            st = new State { Target = sv.VerticalOffset };
            Moving[sv] = st;
        }
        st.Target = Math.Clamp(st.Target - e.Delta * 0.85, 0, sv.ScrollableHeight);
        e.Handled = true;

        if (!SystemParameters.ClientAreaAnimation)   // Windows: Animationen aus → sofort springen
        {
            sv.ScrollToVerticalOffset(st.Target);
            Moving.Remove(sv);
            return;
        }
        if (!_hooked)
        {
            CompositionTarget.Rendering += Step;
            _hooked = true;
        }
    }

    private static void Step(object? sender, EventArgs e)
    {
        foreach (var (sv, st) in Moving.ToList())
        {
            double cur = sv.VerticalOffset, diff = st.Target - cur;
            if (Math.Abs(diff) < 0.6 || !sv.IsVisible)
            {
                sv.ScrollToVerticalOffset(st.Target);
                Moving.Remove(sv);
                continue;
            }
            sv.ScrollToVerticalOffset(cur + diff * 0.24);
        }
        if (Moving.Count == 0)
        {
            CompositionTarget.Rendering -= Step;
            _hooked = false;
        }
    }
}
