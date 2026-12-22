using System.Runtime.InteropServices;
using System.Text;

namespace RgbZentrale;

/// <summary>Tastenkombination für ein globales Kürzel. Gespeichert als „Zusatztasten:Taste“ in Hex, leer = keins.</summary>
public readonly record struct HotkeyCombo(uint Mods, uint Vk)
{
    public const uint Alt = 1, Ctrl = 2, Shift = 4;

    public static HotkeyCombo? Parse(string? text)
    {
        var p = (text ?? "").Split(':');
        return p.Length == 2 && uint.TryParse(p[0], System.Globalization.NumberStyles.HexNumber, null, out uint m)
            && uint.TryParse(p[1], System.Globalization.NumberStyles.HexNumber, null, out uint vk) && m <= 7 && vk is > 0 and < 256
            ? new HotkeyCombo(m, vk) : null;
    }

    public string Save() => $"{Mods:X}:{Vk:X}";

    public string Display =>
        ((Mods & Ctrl) != 0 ? Loc.T("Strg+") : "") + ((Mods & Alt) != 0 ? "Alt+" : "") + ((Mods & Shift) != 0 ? Loc.T("Umschalt+") : "") + KeyName(Vk);

    /// <summary>Warum diese Kombination nicht geht – null = geht.</summary>
    public string? Problem
    {
        get
        {
            bool extra = Vk is >= 0x7C and <= 0x87;   // F13–F24 hat kaum eine Tastatur, sie sind auch allein frei
            if (!extra && System.Numerics.BitOperations.PopCount(Mods) < 2) return Loc.T("Bitte mindestens zwei von Strg, Alt und Umschalt dazu halten.");
            // Strg+Alt ist dasselbe wie Alt Gr: @, € und { ließen sich sonst nirgends mehr tippen
            if ((Mods & (Ctrl | Alt)) == (Ctrl | Alt) && TypesCharacter()) return Loc.T("Damit tippst du ein Sonderzeichen (Alt Gr). Bitte eine andere Taste nehmen.");
            return null;
        }
    }

    private bool TypesCharacter()
    {
        var state = new byte[256];
        state[0x11] = state[0x12] = 0x80;
        if ((Mods & Shift) != 0) state[0x10] = 0x80;
        var sb = new StringBuilder(8);
        int n = ToUnicodeEx(Vk, MapVirtualKey(Vk, 0), state, sb, sb.Capacity, 4, GetKeyboardLayout(0));
        return n < 0 || n > 0 && !char.IsControl(sb[0]);
    }

    private static string KeyName(uint vk)
    {
        switch (vk)
        {
            case 0x25: return "←";
            case 0x26: return "↑";
            case 0x27: return "→";
            case 0x28: return "↓";
            case 0x0D: return "Enter";
            case 0x09: return "Tab";
            case 0x20: return Loc.T("Leertaste");
            case 0x08: return Loc.T("Rücktaste");
            case 0x2E: return Loc.T("Entf");
            case 0x2D: return Loc.T("Einfg");
            case 0x24: return Loc.T("Pos1");
            case 0x23: return Loc.T("Ende");
            case 0x21: return Loc.T("Bild ↑");
            case 0x22: return Loc.T("Bild ↓");
            case >= 0x60 and <= 0x69: return $"Num {vk - 0x60}";
            case >= 0x70 and <= 0x87: return $"F{vk - 0x6F}";
        }
        uint c = MapVirtualKey(vk, 2) & 0x7FFF;   // Zeichen auf der Taste
        if (c > 32) return char.ToUpper((char)c).ToString();
        return System.Windows.Input.KeyInterop.KeyFromVirtualKey((int)vk).ToString();
    }

    [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint code, uint type);
    [DllImport("user32.dll")] private static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ToUnicodeEx(uint vk, uint scan, byte[] state, StringBuilder buffer, int size, uint flags, IntPtr layout);
}

/// <summary>Was sich per Kürzel steuern lässt. Id = Nummer bei Windows, Key = Name in den Einstellungen.</summary>
public sealed record HotkeyAction(int Id, string Key, string Name, string Default)
{
    public static readonly HotkeyAction[] All =
    {
        new(1, "Heller", Loc.T("Heller"), "3:26"),
        new(2, "Dunkler", Loc.T("Dunkler"), "3:28"),
        new(3, "EffektVor", Loc.T("Effekt davor"), "3:25"),
        new(4, "EffektNach", Loc.T("Nächster Effekt"), "3:27"),
        new(5, "Licht", Loc.T("Licht an/aus"), "3:D"),
        new(6, "Profil", Loc.T("Nächstes Profil"), "3:50"),
    };
}
