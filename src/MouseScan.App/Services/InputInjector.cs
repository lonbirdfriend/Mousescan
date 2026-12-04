using System.Runtime.InteropServices;
using MouseScan.App.Interop;
using MouseScan.Core.Keyboard;
using MouseScan.Core.Mouse;

namespace MouseScan.App.Services;

/// <summary>Simuliert Tastatur- und Mauseingaben über SendInput. Funktioniert mit jedem Programm.</summary>
internal static class InputInjector
{
    private static readonly int InputSize = Marshal.SizeOf<Native.INPUT>();

    public static void TypeText(string text)
    {
        var inputs = new List<Native.INPUT>();
        foreach (char c in text)
        {
            if (c == '\n') { AddVk(inputs, 0x0D); continue; }
            inputs.Add(Unicode(c, up: false));
            inputs.Add(Unicode(c, up: true));
        }
        Send(inputs);
    }

    public static void Command(KeyCommand cmd)
    {
        var inputs = new List<Native.INPUT>();
        switch (cmd)
        {
            case KeyCommand.Backspace: AddVk(inputs, 0x08); break;
            case KeyCommand.Enter: AddVk(inputs, 0x0D); break;
            case KeyCommand.Tab: AddVk(inputs, 0x09); break;
            case KeyCommand.Escape: AddVk(inputs, 0x1B); break;
            case KeyCommand.Left: AddVk(inputs, 0x25, ext: true); break;
            case KeyCommand.Up: AddVk(inputs, 0x26, ext: true); break;
            case KeyCommand.Right: AddVk(inputs, 0x27, ext: true); break;
            case KeyCommand.Down: AddVk(inputs, 0x28, ext: true); break;
            case KeyCommand.Home: AddVk(inputs, 0x24, ext: true); break;
            case KeyCommand.End: AddVk(inputs, 0x23, ext: true); break;
            case KeyCommand.DeleteWord: AddChord(inputs, 0x11, 0x08); break; // Strg+Rücktaste
            case KeyCommand.Undo: AddChord(inputs, 0x11, 0x5A); break;       // Strg+Z
            case KeyCommand.SelectAll: AddChord(inputs, 0x11, 0x41); break;  // Strg+A
            case KeyCommand.Copy: AddChord(inputs, 0x11, 0x43); break;       // Strg+C
            case KeyCommand.Paste: AddChord(inputs, 0x11, 0x56); break;      // Strg+V
        }
        Send(inputs);
    }

    public static void Click(ClickKind kind, int x, int y)
    {
        Native.SetCursorPos(x, y);
        var inputs = new List<Native.INPUT>();
        switch (kind)
        {
            case ClickKind.Right:
                inputs.Add(Mouse(Native.MOUSEEVENTF_RIGHTDOWN));
                inputs.Add(Mouse(Native.MOUSEEVENTF_RIGHTUP));
                break;
            case ClickKind.Middle:
                inputs.Add(Mouse(Native.MOUSEEVENTF_MIDDLEDOWN));
                inputs.Add(Mouse(Native.MOUSEEVENTF_MIDDLEUP));
                break;
            case ClickKind.Double:
                for (int i = 0; i < 2; i++)
                {
                    inputs.Add(Mouse(Native.MOUSEEVENTF_LEFTDOWN));
                    inputs.Add(Mouse(Native.MOUSEEVENTF_LEFTUP));
                }
                break;
            default:
                inputs.Add(Mouse(Native.MOUSEEVENTF_LEFTDOWN));
                inputs.Add(Mouse(Native.MOUSEEVENTF_LEFTUP));
                break;
        }
        Send(inputs);
    }

    public static async Task DragAsync(int x1, int y1, int x2, int y2)
    {
        Native.SetCursorPos(x1, y1);
        Send(new List<Native.INPUT> { Mouse(Native.MOUSEEVENTF_LEFTDOWN) });
        await Task.Delay(60);
        const int steps = 20;
        for (int i = 1; i <= steps; i++)
        {
            Native.SetCursorPos(x1 + (x2 - x1) * i / steps, y1 + (y2 - y1) * i / steps);
            Send(new List<Native.INPUT> { Mouse(Native.MOUSEEVENTF_MOVE) });
            await Task.Delay(12);
        }
        await Task.Delay(60);
        Send(new List<Native.INPUT> { Mouse(Native.MOUSEEVENTF_LEFTUP) });
    }

    /// <summary>Ein Scroll-Schritt an der Stelle (x, y): mehrere Rasten des Mausrads kurz hintereinander –
    /// die Seite gleitet, statt zu springen, und man verliert die Lesestelle nicht.</summary>
    public static async Task ScrollAsync(ScrollDir dir, int x, int y, int notches)
    {
        Native.SetCursorPos(x, y);
        await Task.Delay(30);   // das Fenster unter dem Zeiger muss die neue Position erst mitbekommen
        int delta = dir == ScrollDir.Up ? 120 : -120;
        for (int i = 0; i < Math.Max(1, notches); i++)
        {
            Send(new List<Native.INPUT> { Mouse(Native.MOUSEEVENTF_WHEEL, unchecked((uint)delta)) });
            await Task.Delay(35);
        }
    }

    /// <summary>Windows- und Programm-Befehle als Tastenkombination.</summary>
    public static void System(SystemAction a)
    {
        var l = new List<Native.INPUT>();
        switch (a)
        {
            case SystemAction.Back: AddChord(l, 0x12, 0x25, ext: true); break;          // Alt+←
            case SystemAction.Escape: AddVk(l, 0x1B); break;
            case SystemAction.CloseWindow: AddChord(l, 0x12, 0x73); break;              // Alt+F4
            case SystemAction.Forward: AddChord(l, 0x12, 0x27, ext: true); break;       // Alt+→
            case SystemAction.Reload: AddVk(l, 0x74); break;                            // F5
            case SystemAction.NewTab: AddChord(l, 0x11, 0x54); break;                   // Strg+T
            case SystemAction.NextTab: AddChord(l, 0x11, 0x09); break;                  // Strg+Tab
            case SystemAction.CloseTab: AddChord(l, 0x11, 0x57); break;                 // Strg+W
            case SystemAction.Fullscreen: AddVk(l, 0x7A); break;                        // F11
            case SystemAction.PlayPause: AddVk(l, 0xB3, ext: true); break;              // Medientaste
            case SystemAction.VolumeUp: AddVk(l, 0xAF, ext: true); break;
            case SystemAction.VolumeDown: AddVk(l, 0xAE, ext: true); break;
            case SystemAction.Mute: AddVk(l, 0xAD, ext: true); break;
            case SystemAction.ZoomIn: AddChord(l, 0x11, 0x6B); break;                   // Strg+Plus (Ziffernblock – unabhängig vom Tastaturlayout)
            case SystemAction.ZoomOut: AddChord(l, 0x11, 0x6D); break;                  // Strg+Minus
            case SystemAction.Enter: AddVk(l, 0x0D); break;
            case SystemAction.Tab: AddVk(l, 0x09); break;
            case SystemAction.Copy: AddChord(l, 0x11, 0x43); break;                     // Strg+C
            case SystemAction.Paste: AddChord(l, 0x11, 0x56); break;                    // Strg+V
            case SystemAction.ShowDesktop: AddChord(l, 0x5B, 0x44, modExt: true); break; // Win+D
        }
        Send(l);
    }

    /// <summary>Kurzer Alt-Druck: erlaubt es Windows, ein anderes Fenster nach vorn zu holen.</summary>
    public static void TapAlt()
    {
        var l = new List<Native.INPUT>();
        AddVk(l, 0x12);
        Send(l);
    }

    /// <summary>
    /// Den Mauszeiger setzen, ohne zu klicken (Hover). Die zusätzliche Null-Bewegung sorgt dafür, dass das Fenster
    /// darunter eine echte Mausbewegung sieht – erst dann zeigen Webseiten Vorschau, Menüs oder Bedienleisten.
    /// </summary>
    public static void MoveTo(int x, int y)
    {
        Native.SetCursorPos(x, y);
        Send(new List<Native.INPUT> { Mouse(Native.MOUSEEVENTF_MOVE) });
    }

    // ---------------------------------------------------------------- Hilfen

    private static void Send(List<Native.INPUT> inputs)
    {
        if (inputs.Count == 0) return;
        var arr = inputs.ToArray();
        if (Native.SendInput((uint)arr.Length, arr, InputSize) != arr.Length)
            Log.Error($"SendInput unvollständig ({Marshal.GetLastWin32Error()}) – evtl. blockiert ein Programm mit höheren Rechten.");
    }

    private static Native.INPUT Unicode(char c, bool up) => new()
    {
        type = Native.INPUT_KEYBOARD,
        U = new Native.InputUnion
        {
            ki = new Native.KEYBDINPUT
            {
                wScan = c,
                dwFlags = Native.KEYEVENTF_UNICODE | (up ? Native.KEYEVENTF_KEYUP : 0),
                dwExtraInfo = SwitchInputHub.InjectMagic,
            },
        },
    };

    private static Native.INPUT Key(ushort vk, bool up, bool ext = false) => new()
    {
        type = Native.INPUT_KEYBOARD,
        U = new Native.InputUnion
        {
            ki = new Native.KEYBDINPUT
            {
                wVk = vk,
                dwFlags = (up ? Native.KEYEVENTF_KEYUP : 0) | (ext ? Native.KEYEVENTF_EXTENDEDKEY : 0),
                dwExtraInfo = SwitchInputHub.InjectMagic,
            },
        },
    };

    private static void AddVk(List<Native.INPUT> l, ushort vk, bool ext = false)
    {
        l.Add(Key(vk, false, ext));
        l.Add(Key(vk, true, ext));
    }

    private static void AddChord(List<Native.INPUT> l, ushort modifier, ushort vk, bool ext = false, bool modExt = false)
    {
        l.Add(Key(modifier, false, modExt));
        AddVk(l, vk, ext);
        l.Add(Key(modifier, true, modExt));
    }

    private static Native.INPUT Mouse(uint flags, uint data = 0) => new()
    {
        type = Native.INPUT_MOUSE,
        U = new Native.InputUnion
        {
            mi = new Native.MOUSEINPUT { dwFlags = flags, mouseData = data, dwExtraInfo = SwitchInputHub.InjectMagic },
        },
    };
}
