using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using WinForms = System.Windows.Forms;

namespace RgbZentrale;

/// <summary>Akkustand eines Geräts. Charging nur bei Logitech bekannt – das iCUE SDK meldet kein Laden.</summary>
public sealed record BatteryInfo(bool IsMouse, string Name, int Percent, bool Charging = false);

/// <summary>Akkustände aus G Hub, über dessen lokale Schnittstelle. Liest nur.</summary>
public static class GHubBattery
{
    public static async Task<List<BatteryInfo>> ReadAsync()
    {
        var found = new List<BatteryInfo>();
        try
        {
            // ohne G Hub gar nicht erst anklopfen
            var agents = System.Diagnostics.Process.GetProcessesByName("lghub_agent");
            foreach (var p in agents) p.Dispose();
            if (agents.Length == 0) return found;

            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            using var ws = new ClientWebSocket();
            ws.Options.AddSubProtocol("json");
            ws.Options.SetRequestHeader("Origin", "file://");
            ws.Options.Proxy = null;
            await ws.ConnectAsync(new Uri("ws://127.0.0.1:9010"), stop.Token).ConfigureAwait(false);
            foreach (var (id, name, isMouse) in Devices(await Get(ws, "/devices/list", stop.Token).ConfigureAwait(false)))
                if (Battery(await Get(ws, $"/battery/{id}/state", stop.Token).ConfigureAwait(false)) is var (percent, charging))
                    found.Add(new BatteryInfo(isMouse, name, percent, charging));
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or IOException or JsonException or InvalidOperationException) { }
        return found;
    }

    private static async Task<string> Get(ClientWebSocket ws, string path, CancellationToken stop)
    {
        await ws.SendAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { msgId = path, verb = "GET", path })),
            WebSocketMessageType.Text, true, stop).ConfigureAwait(false);
        var buffer = new byte[16384];
        while (true)
        {
            using var message = new MemoryStream();
            WebSocketReceiveResult part;
            do
            {
                part = await ws.ReceiveAsync(buffer, stop).ConfigureAwait(false);
                if (part.MessageType == WebSocketMessageType.Close) throw new IOException("G Hub hat die Verbindung geschlossen");
                message.Write(buffer, 0, part.Count);
            } while (!part.EndOfMessage);
            string text = Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);
            // G Hub schickt auch ungefragt Meldungen – nur die Antwort auf unsere Frage nehmen
            using var doc = JsonDocument.Parse(text);
            if (Text(doc.RootElement, "msgId") == path) return text;
        }
    }

    /// <summary>Eingeschaltete Mäuse und Headsets aus der Geräteliste.</summary>
    public static List<(string Id, string Name, bool IsMouse)> Devices(string json)
    {
        var list = new List<(string, string, bool)>();
        using var doc = JsonDocument.Parse(json);
        if (!Payload(doc, out var payload) || !payload.TryGetProperty("deviceInfos", out var infos) || infos.ValueKind != JsonValueKind.Array) return list;
        foreach (var d in infos.EnumerateArray())
        {
            string type = Text(d, "deviceType"), id = Text(d, "id"), name = Text(d, "extendedDisplayName");
            if (id != "" && Text(d, "state") == "ACTIVE" && type is "MOUSE" or "HEADSET")
                list.Add((id, name == "" ? "Logitech" : name.Replace(" Wireless Gaming Mouse", ""), type == "MOUSE"));
        }
        return list;
    }

    /// <summary>null = kein Akku (z. B. Kabelmaus) oder keine brauchbare Antwort.</summary>
    public static (int Percent, bool Charging)? Battery(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!Payload(doc, out var p) || !p.TryGetProperty("percentage", out var value) || value.ValueKind != JsonValueKind.Number) return null;
        return (Math.Clamp((int)Math.Round(value.GetDouble()), 0, 100), p.TryGetProperty("charging", out var c) && c.ValueKind == JsonValueKind.True);
    }

    private static bool Payload(JsonDocument doc, out JsonElement payload)
    {
        payload = default;
        return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("payload", out payload)
            && payload.ValueKind == JsonValueKind.Object;
    }

    private static string Text(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
}

/// <summary>
/// Akkustände aus iCUE. Nutzt die Verbindung, die die Beleuchtung (RGB.NET) schon offen hat –
/// eine zweite im selben Programm würde sie stören.
/// </summary>
public static class CorsairBattery
{
    /// <summary>Beim Trennen und Neuverbinden halten: solange darf niemand die DLL benutzen, sie wird dabei entladen.</summary>
    public static readonly object Gate = new();

    private const int TypeMouse = 2, TypeHeadset = 8, BatteryLevel = 9, Int32Value = 1, MaxDevices = 64;
    // CorsairDeviceInfo: int Typ, char[128] Id, char[128] Seriennummer, char[128] Modell, int LEDs, int Kanäle
    private const int InfoSize = 396, IdAt = 4, ModelAt = 260;

    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int GetDevicesFn(ref int filter, int max, IntPtr devices, out int count);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ReadPropertyFn(IntPtr id, int property, uint index, IntPtr value);

    public static List<BatteryInfo> Read()
    {
        var found = new List<BatteryInfo>();
        lock (Gate)
        {
            // Nur nachsehen, nicht selbst laden: sonst bliebe die DLL beim Neuverbinden im Speicher
            IntPtr dll = GetModuleHandle(CorsairDriver.FileName);
            if (dll == IntPtr.Zero || !NativeLibrary.TryGetExport(dll, "CorsairGetDevices", out var a)
                || !NativeLibrary.TryGetExport(dll, "CorsairReadDeviceProperty", out var b)) return found;
            var getDevices = Marshal.GetDelegateForFunctionPointer<GetDevicesFn>(a);
            var readProperty = Marshal.GetDelegateForFunctionPointer<ReadPropertyFn>(b);

            IntPtr infos = Marshal.AllocHGlobal(InfoSize * MaxDevices), value = Marshal.AllocHGlobal(24);
            try
            {
                int all = -1;   // andere „alle“-Werte liefern eine leere Liste
                if (getDevices(ref all, MaxDevices, infos, out int count) != 0) return found;
                for (int i = 0; i < Math.Min(count, MaxDevices); i++)
                {
                    IntPtr info = infos + i * InfoSize;
                    int type = Marshal.ReadInt32(info);
                    if (type is not (TypeMouse or TypeHeadset)) continue;
                    if (readProperty(info + IdAt, BatteryLevel, 0, value) != 0 || Marshal.ReadInt32(value) != Int32Value) continue;
                    found.Add(new BatteryInfo(type == TypeMouse, Marshal.PtrToStringUTF8(info + ModelAt) ?? "Corsair",
                        Math.Clamp(Marshal.ReadInt32(value + 8), 0, 100)));
                }
            }
            finally { Marshal.FreeHGlobal(infos); Marshal.FreeHGlobal(value); }
        }
        return found;
    }
}

/// <summary>Wann vor einem fast leeren Akku gewarnt wird: einmal, und erst nach dem Aufladen wieder.</summary>
public sealed class BatteryAlarm
{
    /// <summary>Gewarnt wird ab 15 %. Erst ab 30 % gilt der Akku als aufgeladen – Corsair meldet das Laden selbst nicht.</summary>
    private const int Low = 15, Fresh = 30;
    private readonly HashSet<(bool, string)> _warned = new();

    /// <summary>Geräte, vor denen jetzt gewarnt wird. Von zwei gleichen zählt das leerere.</summary>
    public List<BatteryInfo> Pick(List<BatteryInfo> all) =>
        all.GroupBy(b => (b.IsMouse, b.Name)).Select(g => g.MinBy(b => b.Percent)!).Where(Due).ToList();

    public bool Due(BatteryInfo b)
    {
        var key = (b.IsMouse, b.Name);
        if (b.Charging || b.Percent >= Fresh) { _warned.Remove(key); return false; }
        return b.Percent is > 0 and <= Low && _warned.Add(key);   // 0 % melden Geräte, die gerade nicht antworten
    }
}

/// <summary>Zeichnet Maus oder Headset, von unten bis zum Akkustand gefüllt.</summary>
public static class BatteryIcon
{
    public static readonly Color Good = Color.FromArgb(0x3D, 0xD6, 0x6B), Low = Color.FromArgb(0xFF, 0x9F, 0x1A), Critical = Color.FromArgb(0xFF, 0x45, 0x45);

    public static Color ColorFor(int percent) => percent <= 10 ? Critical : percent <= 20 ? Low : Good;

    /// <param name="percent">null = nicht verbunden</param>
    /// <param name="light">helle Taskleiste</param>
    public static Bitmap Draw(bool mouse, int? percent, bool charging, int size, bool light)
    {
        var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.ScaleTransform(size / 16f, size / 16f);   // gezeichnet wird in 16 × 16
        using var shape = mouse ? Mouse() : Headset();
        var box = shape.GetBounds();
        var ink = light ? Color.Black : Color.White;

        using (var empty = new SolidBrush(Color.FromArgb(percent == null ? 90 : 105, ink))) g.FillPath(empty, shape);
        if (percent is int p)
        {
            var color = ColorFor(p);
            if (light) color = Color.FromArgb(color.R * 3 / 4, color.G * 3 / 4, color.B * 3 / 4);   // auf Hell sonst zu blass
            float height = Math.Max(box.Height * p / 100f, 1.5f);   // auch fast leer noch zu sehen
            var state = g.Save();
            g.SetClip(new RectangleF(0, box.Bottom - height, 16, height + 1), CombineMode.Intersect);
            using (var full = new SolidBrush(color)) g.FillPath(full, shape);
            g.Restore(state);
        }
        if (charging && percent != null)
        {
            using var bolt = new GraphicsPath();
            bolt.AddPolygon(new PointF[] { new(13.2f, 6.2f), new(9f, 11.8f), new(11.6f, 11.8f), new(10.6f, 16f), new(15.4f, 10.2f), new(12.7f, 10.2f) });
            g.CompositingMode = CompositingMode.SourceCopy;   // Lücke rundum, damit sich der Blitz abhebt
            using (var gap = new Pen(Color.Transparent, 2.2f) { LineJoin = LineJoin.Round }) g.DrawPath(gap, bolt);
            g.CompositingMode = CompositingMode.SourceOver;
            using var yellow = new SolidBrush(light ? Color.FromArgb(0xC7, 0x7F, 0) : Color.FromArgb(0xFF, 0xD8, 0x3D));
            g.FillPath(yellow, bolt);
        }
        return bmp;
    }

    private static GraphicsPath Mouse()
    {
        var path = new GraphicsPath(FillMode.Alternate);
        path.AddArc(3, 0.5f, 10, 10, 180, 180);
        path.AddArc(3, 5.5f, 10, 10, 0, 180);
        path.CloseFigure();
        path.AddRectangle(new RectangleF(7.25f, 2.6f, 1.5f, 3.6f));   // Mausrad als Lücke
        return path;
    }

    private static GraphicsPath Headset()
    {
        var path = new GraphicsPath(FillMode.Winding);
        // Bügel als Ring-Hälfte, darunter die beiden Muscheln
        path.AddArc(0.9f, 1, 14.2f, 14.2f, 180, 180);
        path.AddArc(3.1f, 3.2f, 9.8f, 9.8f, 0, -180);
        path.CloseFigure();
        path.AddRectangle(new RectangleF(0.6f, 8, 4.2f, 7));
        path.AddRectangle(new RectangleF(11.2f, 8, 4.2f, 7));
        return path;
    }
}

/// <summary>Die beiden Symbole im Infobereich. Alles im Oberflächen-Thread aufrufen; gelesen wird im Hintergrund.</summary>
public sealed class BatteryTray : IDisposable
{
    // Immer beide anlegen, in fester Reihenfolge: Windows merkt sich daran, welches Symbol der Nutzer herausgezogen hat
    private readonly Slot _mouse, _headset;
    private readonly System.Windows.Threading.DispatcherTimer _timer = new();
    private readonly Func<Task<List<BatteryInfo>>> _read;
    private bool _busy, _again, _disposed;

    [DllImport("user32")] private static extern bool DestroyIcon(IntPtr icon);

    public BatteryTray(WinForms.ContextMenuStrip? menu, Action open, Func<Task<List<BatteryInfo>>>? read = null)
    {
        _read = read ?? ReadAll;
        _mouse = new Slot(true, menu, open);
        _headset = new Slot(false, menu, open);
        _timer.Tick += (_, _) => Refresh();
    }

    /// <summary>Frisch gelesene Stände, auch wenn kein Symbol zu sehen ist.</summary>
    public event Action<List<BatteryInfo>>? Updated;
    private bool _watch;
    private bool Needed => _watch || _mouse.Visible || _headset.Visible;

    /// <param name="watch">Auch ohne Symbole lesen, für die Warnung bei fast leerem Akku.</param>
    public void Show(bool mouse, bool headset, bool watch = false)
    {
        _mouse.SetVisible(mouse);
        _headset.SetVisible(headset);
        _watch = watch;
        if (Needed) Refresh(); else _timer.Stop();
    }

    public static Task<List<BatteryInfo>> ReadAll() => Task.Run(async () =>
    {
        var list = await GHubBattery.ReadAsync().ConfigureAwait(false);
        list.AddRange(CorsairBattery.Read());
        return list;
    });

    public async void Refresh()
    {
        if (_disposed || !Needed) return;
        if (_busy) { _again = true; return; }
        _busy = true;
        _timer.Stop();
        try
        {
            do
            {
                _again = false;
                List<BatteryInfo> list;
                try { list = await _read(); }
                catch (Exception ex) { SessionLog.Write("Akkustand lesen: " + ex.Message); list = new(); }
                if (_disposed) return;
                _mouse.Set(list.FirstOrDefault(b => b.IsMouse));
                _headset.Set(list.FirstOrDefault(b => !b.IsMouse));
                Updated?.Invoke(list);
            } while (_again);
        }
        finally { _busy = false; }
        if (!Needed) return;
        _timer.Interval = TimeSpan.FromSeconds(_mouse.Missing || _headset.Missing ? 15 : 60);
        _timer.Start();
    }

    public string MouseText => _mouse.Text;
    public string HeadsetText => _headset.Text;

    public void Dispose()
    {
        _disposed = true;
        _timer.Stop();
        _mouse.Dispose();
        _headset.Dispose();
    }

    private static bool LightTaskbar()
    {
        try { return Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0) is 1; }
        catch { return false; }
    }

    private sealed class Slot : IDisposable
    {
        private readonly bool _isMouse;
        private readonly WinForms.NotifyIcon _icon = new();
        private BatteryInfo? _info;
        private (int? Percent, bool Charging, int Size, bool Light)? _drawn;
        private IntPtr _handle;

        public Slot(bool isMouse, WinForms.ContextMenuStrip? menu, Action open)
        {
            _isMouse = isMouse;
            _icon.ContextMenuStrip = menu;
            _icon.DoubleClick += (_, _) => open();
        }

        public bool Visible => _icon.Visible;
        public bool Missing => Visible && _info == null;
        public string Text => _icon.Text;

        public void SetVisible(bool on)
        {
            if (on) Update();   // erst das Bild, dann zeigen
            _icon.Visible = on;
        }

        public void Set(BatteryInfo? info) { _info = info; if (Visible) Update(); }

        private void Update()
        {
            string text = _info == null ? (_isMouse ? Loc.T("Maus: nicht verbunden") : Loc.T("Headset: nicht verbunden"))
                : _info.Charging ? Loc.F($"{_info.Name}: {_info.Percent} %, lädt") : Loc.F($"{_info.Name}: {_info.Percent} %");
            _icon.Text = text.Length > 127 ? text[..127] : text;

            var want = (_info?.Percent, _info?.Charging == true, Math.Max(16, WinForms.SystemInformation.SmallIconSize.Width), LightTaskbar());
            if (_drawn == want) return;
            _drawn = want;
            using var bmp = BatteryIcon.Draw(_isMouse, want.Item1, want.Item2, want.Item3, want.Item4);
            IntPtr old = _handle;
            _handle = bmp.GetHicon();
            _icon.Icon = Icon.FromHandle(_handle);
            if (old != IntPtr.Zero) DestroyIcon(old);
        }

        public void Dispose()
        {
            _icon.Visible = false;
            _icon.Dispose();
            if (_handle != IntPtr.Zero) DestroyIcon(_handle);
        }
    }
}
