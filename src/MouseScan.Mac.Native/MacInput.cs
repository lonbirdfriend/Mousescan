using System.Diagnostics;
using MouseScan.Core.Keyboard;
using MouseScan.Core.Mouse;

namespace MouseScan.Mac.Native;

/// <summary>
/// Welche Taste welches Zeichen schreibt – nach der eingestellten Tastaturbelegung. Kurzbefehle wie ⌘Z oder ⌘+
/// liegen bei deutscher Belegung auf anderen Tasten als bei US (Z/Y vertauscht, „+“ eigene Taste).
/// Muss auf dem Haupt-Thread aufgebaut werden (Vorgabe von macOS).
/// </summary>
public static unsafe class KeyLayout
{
    private static readonly Dictionary<char, ushort> ByChar = new();
    private static readonly Dictionary<ushort, char> ByCode = new();

    /// <summary>US-Belegung als Rückfall, falls die Belegung nicht gelesen werden kann.</summary>
    private static readonly Dictionary<char, ushort> Ansi = new()
    {
        ['a'] = 0, ['s'] = 1, ['d'] = 2, ['f'] = 3, ['h'] = 4, ['g'] = 5, ['z'] = 6, ['x'] = 7, ['c'] = 8, ['v'] = 9,
        ['b'] = 11, ['q'] = 12, ['w'] = 13, ['e'] = 14, ['r'] = 15, ['y'] = 16, ['t'] = 17, ['o'] = 31, ['u'] = 32,
        ['i'] = 34, ['p'] = 35, ['l'] = 37, ['j'] = 38, ['k'] = 40, ['n'] = 45, ['m'] = 46, ['+'] = 24, ['-'] = 27,
        ['='] = 24, ['1'] = 18, ['2'] = 19, ['3'] = 20, ['4'] = 21, ['5'] = 23, ['6'] = 22, ['7'] = 26, ['8'] = 28,
        ['9'] = 25, ['0'] = 29,
    };

    public static void Build()
    {
        ByChar.Clear();
        ByCode.Clear();
        try
        {
            var source = TIS.TISCopyCurrentKeyboardLayoutInputSource();
            if (source == IntPtr.Zero) return;
            try
            {
                var data = TIS.TISGetInputSourceProperty(source, TIS.Constant("kTISPropertyUnicodeKeyLayoutData"));
                if (data == IntPtr.Zero) return;
                var layout = CF.CFDataGetBytePtr(data);
                uint kbd = TIS.LMGetKbdType();
                char* buf = stackalloc char[4];
                for (ushort code = 0; code < 128; code++)
                {
                    uint dead = 0;
                    nuint len = 0;
                    // kUCKeyActionDisplay = 3, kUCKeyTranslateNoDeadKeysMask = 1
                    if (TIS.UCKeyTranslate(layout, code, 3, 0, kbd, 1, &dead, 4, &len, buf) != 0 || len != 1) continue;
                    char c = char.ToLowerInvariant(buf[0]);
                    ByChar.TryAdd(c, code);
                    ByCode.TryAdd(code, c);
                }
            }
            finally { CF.CFRelease(source); }
        }
        catch
        {
            // Rückfall: US-Belegung
        }
    }

    public static ushort? CodeFor(char c)
    {
        c = char.ToLowerInvariant(c);
        if (ByChar.TryGetValue(c, out var code)) return code;
        return Ansi.TryGetValue(c, out code) ? code : null;
    }

    public static char? CharFor(int code) => ByCode.TryGetValue((ushort)code, out var c) ? c : null;
}

/// <summary>
/// Maus und Tastatur nachbilden (CGEvent). Koordinaten in Punkten, Ursprung oben links am Hauptbildschirm – so wie
/// macOS sie für alle Ereignisse verwendet. Eigene Ereignisse tragen eine Kennung, damit der Taster-Tap sie übergeht.
/// </summary>
public static class MacInput
{
    public const long Magic = 0x4D53_4B43;

    // Tastencodes (physische Tasten, unabhängig von der Belegung)
    private const ushort Return = 36, Tab = 48, Delete = 51, Escape = 53, Left = 123, Right = 124,
        Down = 125, Up = 126, F11 = 103;

    private static void Post(IntPtr ev)
    {
        if (ev == IntPtr.Zero) return;
        CG.CGEventSetIntegerValueField(ev, CG.FieldUserData, Magic);
        CG.CGEventPost(0, ev);   // kCGHIDEventTap
        CF.CFRelease(ev);
    }

    private static void Key(ushort code, ulong flags = 0)
    {
        var down = CG.CGEventCreateKeyboardEvent(IntPtr.Zero, code, true);
        CG.CGEventSetFlags(down, flags);
        Post(down);
        var up = CG.CGEventCreateKeyboardEvent(IntPtr.Zero, code, false);
        CG.CGEventSetFlags(up, flags);
        Post(up);
    }

    /// <summary>Kurzbefehl mit einem Zeichen (⌘C, ⌘+ …) – die Taste kommt aus der aktuellen Belegung.</summary>
    private static void Chord(char c, ulong flags)
    {
        if (KeyLayout.CodeFor(c) is { } code) Key(code, flags);
    }

    public static unsafe void TypeText(string text)
    {
        var chunk = new System.Text.StringBuilder();
        void Flush()
        {
            if (chunk.Length == 0) return;
            var s = chunk.ToString();
            chunk.Clear();
            fixed (char* p = s)
            {
                var down = CG.CGEventCreateKeyboardEvent(IntPtr.Zero, 0, true);
                CG.CGEventSetFlags(down, 0);
                CG.CGEventKeyboardSetUnicodeString(down, (nuint)s.Length, p);
                Post(down);
                var up = CG.CGEventCreateKeyboardEvent(IntPtr.Zero, 0, false);
                CG.CGEventSetFlags(up, 0);
                CG.CGEventKeyboardSetUnicodeString(up, (nuint)s.Length, p);
                Post(up);
            }
        }
        foreach (char c in text)
        {
            if (c is '\n' or '\r') { Flush(); if (c == '\n') Key(Return); continue; }
            if (c == '\t') { Flush(); Key(Tab); continue; }
            // Ein Ereignis trägt höchstens 20 Zeichen; Ersatzpaare (Emoji) nicht trennen.
            if (chunk.Length >= 18 && !char.IsLowSurrogate(c)) Flush();
            chunk.Append(c);
        }
        Flush();
    }

    public static void Command(KeyCommand cmd)
    {
        switch (cmd)
        {
            case KeyCommand.Backspace: Key(Delete); break;
            case KeyCommand.Enter: Key(Return); break;
            case KeyCommand.Tab: Key(Tab); break;
            case KeyCommand.Escape: Key(Escape); break;
            case KeyCommand.Left: Key(Left); break;
            case KeyCommand.Right: Key(Right); break;
            case KeyCommand.Up: Key(Up); break;
            case KeyCommand.Down: Key(Down); break;
            case KeyCommand.Home: Key(Left, CG.FlagCommand); break;       // ⌘← = Zeilenanfang
            case KeyCommand.End: Key(Right, CG.FlagCommand); break;       // ⌘→ = Zeilenende
            case KeyCommand.DeleteWord: Key(Delete, CG.FlagOption); break; // ⌥⌫
            case KeyCommand.Undo: Chord('z', CG.FlagCommand); break;
            case KeyCommand.SelectAll: Chord('a', CG.FlagCommand); break;
            case KeyCommand.Copy: Chord('c', CG.FlagCommand); break;
            case KeyCommand.Paste: Chord('v', CG.FlagCommand); break;
        }
    }

    public static void System(SystemAction a)
    {
        switch (a)
        {
            case SystemAction.Back: Key(Left, CG.FlagCommand); break;           // ⌘← (Safari, Chrome, Firefox, Finder: ⌘[ geht nicht auf jeder Belegung)
            case SystemAction.Forward: Key(Right, CG.FlagCommand); break;
            case SystemAction.Escape: Key(Escape); break;
            case SystemAction.CloseWindow: Chord('w', CG.FlagCommand); break;   // ⌘W
            case SystemAction.Reload: Chord('r', CG.FlagCommand); break;
            case SystemAction.NewTab: Chord('t', CG.FlagCommand); break;
            case SystemAction.NextTab: Key(Tab, CG.FlagControl); break;          // ⌃Tab
            case SystemAction.CloseTab: Chord('w', CG.FlagCommand); break;
            case SystemAction.Fullscreen: Chord('f', CG.FlagCommand | CG.FlagControl); break; // ⌃⌘F
            case SystemAction.PlayPause: MediaKey(16); break;                    // NX_KEYTYPE_PLAY
            case SystemAction.VolumeUp: MediaKey(0); break;                      // NX_KEYTYPE_SOUND_UP
            case SystemAction.VolumeDown: MediaKey(1); break;
            case SystemAction.Mute: MediaKey(7); break;
            case SystemAction.ZoomIn: Chord('+', CG.FlagCommand); break;
            case SystemAction.ZoomOut: Chord('-', CG.FlagCommand); break;
            case SystemAction.Enter: Key(Return); break;
            case SystemAction.Tab: Key(Tab); break;
            case SystemAction.Copy: Chord('c', CG.FlagCommand); break;
            case SystemAction.Paste: Chord('v', CG.FlagCommand); break;
            case SystemAction.ShowDesktop: Key(F11); break;                     // Standard-Kurzbefehl „Schreibtisch anzeigen“
        }
    }

    /// <summary>Medientaste (Lautstärke, Wiedergabe) – wie die Tasten der Mac-Tastatur, mit Anzeige von macOS.</summary>
    private static void MediaKey(int key)
    {
        foreach (bool down in new[] { true, false })
        {
            nint data1 = (key << 16) | ((down ? 0xA : 0xB) << 8);
            var ev = ObjC.SendOtherEvent(ObjC.Class("NSEvent"),
                ObjC.Sel("otherEventWithType:location:modifierFlags:timestamp:windowNumber:context:subtype:data1:data2:"),
                14, new CGPoint(0, 0), (nuint)(down ? 0xA00 : 0xB00), 0, 0, IntPtr.Zero, 8, data1, -1);
            if (ev == IntPtr.Zero) continue;
            var cg = ObjC.Send(ev, ObjC.Sel("CGEvent"));
            if (cg != IntPtr.Zero) CG.CGEventPost(0, cg);   // gehört dem NSEvent – nicht freigeben
        }
    }

    public static (double X, double Y) Cursor()
    {
        var ev = CG.CGEventCreate(IntPtr.Zero);
        var p = CG.CGEventGetLocation(ev);
        CF.CFRelease(ev);
        return (p.X, p.Y);
    }

    public static void MoveTo(double x, double y) =>
        Post(CG.CGEventCreateMouseEvent(IntPtr.Zero, CG.MouseMoved, new CGPoint(x, y), 0));

    private static void Mouse(uint type, double x, double y, uint button, int clickState = 1)
    {
        var ev = CG.CGEventCreateMouseEvent(IntPtr.Zero, type, new CGPoint(x, y), button);
        CG.CGEventSetIntegerValueField(ev, CG.FieldClickState, clickState);
        Post(ev);
    }

    public static void Click(ClickKind kind, double x, double y)
    {
        MoveTo(x, y);
        switch (kind)
        {
            case ClickKind.Left:
                Mouse(CG.LeftDown, x, y, 0);
                Mouse(CG.LeftUp, x, y, 0);
                break;
            case ClickKind.Double:
                Mouse(CG.LeftDown, x, y, 0, 1);
                Mouse(CG.LeftUp, x, y, 0, 1);
                Mouse(CG.LeftDown, x, y, 0, 2);
                Mouse(CG.LeftUp, x, y, 0, 2);
                break;
            case ClickKind.Right:
                Mouse(CG.RightDown, x, y, 1);
                Mouse(CG.RightUp, x, y, 1);
                break;
            case ClickKind.Middle:
                Mouse(CG.OtherDown, x, y, 2);
                Mouse(CG.OtherUp, x, y, 2);
                break;
            // Point / Hover: nur zeigen
        }
    }

    public static async Task DragAsync(double x1, double y1, double x2, double y2)
    {
        MoveTo(x1, y1);
        Mouse(CG.LeftDown, x1, y1, 0);
        await Task.Delay(120);
        const int steps = 24;
        for (int i = 1; i <= steps; i++)
        {
            double u = i / (double)steps;
            Mouse(CG.LeftDragged, x1 + (x2 - x1) * u, y1 + (y2 - y1) * u, 0);
            await Task.Delay(12);
        }
        await Task.Delay(80);
        Mouse(CG.LeftUp, x2, y2, 0);
    }

    public static async Task ScrollAsync(ScrollDir dir, double x, double y, int notches)
    {
        MoveTo(x, y);
        await Task.Delay(30);
        for (int i = 0; i < Math.Max(1, notches); i++)
        {
            // Zeilen-Einheit (1); positiv = nach oben. Drei Zeilen je Raste wie unter Windows.
            var ev = CG.CGEventCreateScrollWheelEvent2(IntPtr.Zero, 1, 1, dir == ScrollDir.Down ? -3 : 3, 0, 0);
            CG.CGEventSetLocation(ev, new CGPoint(x, y));
            Post(ev);
            await Task.Delay(16);
        }
    }

    // ------------------------------------------------------------------ eigene Tastaturen und Controller

    private static readonly Dictionary<string, ushort> NamedCodes = new()
    {
        ["Enter"] = Return, ["Tab"] = Tab, ["Escape"] = Escape, ["Space"] = 49, ["Backspace"] = Delete,
        ["Delete"] = 117, ["Insert"] = 114, ["Home"] = 115, ["End"] = 119, ["PageUp"] = 116, ["PageDown"] = 121,
        ["Left"] = Left, ["Right"] = Right, ["Up"] = Up, ["Down"] = Down,
        ["F1"] = 122, ["F2"] = 120, ["F3"] = 99, ["F4"] = 118, ["F5"] = 96, ["F6"] = 97, ["F7"] = 98, ["F8"] = 100,
        ["F9"] = 101, ["F10"] = 109, ["F11"] = 103, ["F12"] = 111, ["F13"] = 105, ["F14"] = 107, ["F15"] = 113,
        ["F16"] = 106, ["F17"] = 64, ["F18"] = 79, ["F19"] = 80, ["F20"] = 90,
    };

    /// <summary>
    /// Tastenkürzel einer eigenen Tastatur oder eines Controllers („Mod+T“ = ⌘T, „Strg+Tab“ = ⌃Tab, „PlayPause“).
    /// Gibt false zurück, wenn es die Taste auf dem Mac nicht gibt.
    /// </summary>
    public static bool Hotkey(KeyChord chord)
    {
        switch (chord.Key)
        {
            case "VolumeUp": MediaKey(0); return true;
            case "VolumeDown": MediaKey(1); return true;
            case "Mute": MediaKey(7); return true;
            case "PlayPause": MediaKey(16); return true;
            case "NextTrack": MediaKey(17); return true;
            case "PrevTrack": MediaKey(18); return true;
        }
        var mods = chord.ModifiersFor(mac: true);
        ulong flags = 0;
        if (mods.HasFlag(KeyModifiers.Ctrl)) flags |= CG.FlagControl;
        if (mods.HasFlag(KeyModifiers.Shift)) flags |= CG.FlagShift;
        if (mods.HasFlag(KeyModifiers.Alt)) flags |= CG.FlagOption;
        if (mods.HasFlag(KeyModifiers.Meta)) flags |= CG.FlagCommand;
        if (NamedCodes.TryGetValue(chord.Key, out var code)) { Key(code, flags); return true; }
        if (chord.Key.Length == 1 && KeyLayout.CodeFor(chord.Key[0]) is { } c) { Key(c, flags); return true; }
        return false;
    }

    /// <summary>Mauszeiger relativ bewegen (Joystick als Maus).</summary>
    public static void MoveBy(double dx, double dy)
    {
        if (dx == 0 && dy == 0) return;
        var (x, y) = Cursor();
        MoveTo(x + dx, y + dy);
    }

    /// <summary>Am Mauszeiger scrollen (positiv = nach oben), ohne ihn zu bewegen.</summary>
    public static void Wheel(int notches)
    {
        if (notches == 0) return;
        var ev = CG.CGEventCreateScrollWheelEvent2(IntPtr.Zero, 1, 1, notches * 3, 0, 0);
        Post(ev);
    }

    /// <summary>Klick dort, wo der Mauszeiger gerade steht.</summary>
    public static void ClickHere(ClickKind kind)
    {
        var (x, y) = Cursor();
        Click(kind, x, y);
    }

    /// <summary>Ein Programm oder eine Systemeinstellungs-Seite öffnen.</summary>
    public static void Open(params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo("/usr/bin/open") { UseShellExecute = false };
            foreach (var a in args) psi.ArgumentList.Add(a);
            Process.Start(psi)?.Dispose();
        }
        catch
        {
            // nichts zu tun
        }
    }
}
