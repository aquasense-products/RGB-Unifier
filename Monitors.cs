using System.Runtime.InteropServices;

namespace RgbZentrale;

/// <summary>Ein Bildschirm in echten Bildpunkten.</summary>
public sealed record MonitorArea(string Name, int X, int Y, int W, int H, bool Primary);

/// <summary>Angeschlossene Bildschirme, für die Bildschirm-Spiegelung.</summary>
public static class Monitors
{
    public static List<MonitorArea> All()
    {
        var found = new List<MonitorArea>();
        // Bei unterschiedlicher Skalierung nennt Windows sonst umgerechnete Größen, und es würde der falsche Ausschnitt fotografiert
        IntPtr before = SetThreadDpiAwarenessContext(PerMonitorV2);
        try
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, _, _, _) =>
            {
                var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>(), Device = "" };
                if (GetMonitorInfo(monitor, ref info))
                    found.Add(new MonitorArea(info.Device, info.Left, info.Top, info.Right - info.Left, info.Bottom - info.Top, (info.Flags & 1) != 0));
                return true;
            }, IntPtr.Zero);
        }
        finally { if (before != IntPtr.Zero) SetThreadDpiAwarenessContext(before); }
        return found;
    }

    /// <summary>Der gewählte Bildschirm; ist keiner gewählt oder er abgesteckt, der Hauptbildschirm.</summary>
    public static MonitorArea? Pick(IReadOnlyList<MonitorArea> all, string name) =>
        all.FirstOrDefault(m => m.Name == name) ?? all.FirstOrDefault(m => m.Primary) ?? all.FirstOrDefault();

    /// <summary>Ab jetzt rechnet dieser Thread in echten Bildpunkten.</summary>
    public static void UseRealPixels() => SetThreadDpiAwarenessContext(PerMonitorV2);

    private static readonly IntPtr PerMonitorV2 = -4;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo
    {
        public int Size, Left, Top, Right, Bottom, WorkLeft, WorkTop, WorkRight, WorkBottom, Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }

    private delegate bool MonitorProc(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorProc proc, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
}
