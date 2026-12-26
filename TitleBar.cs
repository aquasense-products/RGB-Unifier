using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace RgbZentrale;

/// <summary>Dunkle Titelleiste wie im Hauptfenster (Windows 11). Im Konstruktor jedes weiteren Fensters aufrufen.</summary>
public static class TitleBar
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    public static void Dark(Window window) => window.SourceInitialized += (_, _) =>
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        int on = 1, caption = 0x0014100E;
        DwmSetWindowAttribute(hwnd, 20, ref on, sizeof(int));        // dunkler Modus
        DwmSetWindowAttribute(hwnd, 35, ref caption, sizeof(int));   // Farbe der Titelleiste (BGR)
    };
}
