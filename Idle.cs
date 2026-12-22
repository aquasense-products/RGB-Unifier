using System.Runtime.InteropServices;

namespace RgbZentrale;

/// <summary>Wie lange hat niemand Maus oder Tastatur benutzt? Läuft gerade etwas im Vollbild (Film, Spiel)?</summary>
public static class IdleCheck
{
    public static double Seconds
    {
        get
        {
            var info = new LastInput { Size = 8 };
            return GetLastInputInfo(ref info) ? unchecked((uint)Environment.TickCount - info.Time) / 1000.0 : 0;
        }
    }

    public static bool Fullscreen
    {
        get
        {
            // 2 = Vollbild-Programm, 3 = Spiel (Direct3D), 4 = Präsentation
            if (SHQueryUserNotificationState(out int state) == 0 && state is 2 or 3 or 4) return true;
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct LastInput { public uint Size, Time; }
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInput info);
    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
}
