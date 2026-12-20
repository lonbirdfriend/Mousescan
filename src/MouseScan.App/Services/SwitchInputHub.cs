using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Threading;
using MouseScan.App.Interop;
using MouseScan.Core.Settings;

namespace MouseScan.App.Services;

internal sealed record LearnedSwitch(SwitchSourceKind Kind, int Code, string DisplayName);

/// <summary>
/// Erfasst den Taster global – egal welches Programm im Vordergrund ist:
/// Tastatur und Maus über Low-Level-Hooks, Gamepad/Xbox Adaptive Controller über XInput, andere Programme über die Pipe.
///
/// Robustheit: Die Hooks laufen auf einem <b>eigenen Thread</b> mit eigener Nachrichtenschleife. Hängt die
/// Oberfläche, entfernt Windows die Hooks deshalb nicht (Hook-Timeout). Zusätzlich werden sie regelmäßig neu
/// angemeldet (Watchdog). Der Zeitstempel kommt aus dem Hook-Ereignis selbst, nicht aus der späteren Verarbeitung.
/// </summary>
internal sealed class SwitchInputHub : IDisposable
{
    public static readonly UIntPtr InjectMagic = new(0x4D53_4B43);
    private const uint WM_APP_UPDATE = 0x8001, WM_APP_REINSTALL = 0x8002, WM_QUIT = 0x0012;

    private readonly Dispatcher _dispatcher;
    private readonly Func<TimeSpan> _clock;
    private readonly Native.LowLevelProc _kbProc;
    private readonly Native.LowLevelProc _mouseProc;
    private volatile AppSettings _settings;
    private volatile Action<LearnedSwitch>? _learn;
    private Thread? _thread;
    private uint _threadId;
    private IntPtr _kbHook, _mouseHook;
    // nur auf dem Hook-Thread
    private bool _hookDown;
    private int _learnSuppressVk = -1;
    private int _learnSuppressMouseUp = -1;
    // nur auf dem UI-Thread
    private bool _keyDown, _padDown, _pipeDown;
    private bool _xinputAvailable = true;
    private bool _padLearnArmed;

    public SwitchInputHub(AppSettings settings, Dispatcher dispatcher, Func<TimeSpan>? clock = null)
    {
        _settings = settings;
        _dispatcher = dispatcher;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        _clock = clock ?? (() => sw.Elapsed);
        _kbProc = KeyboardProc;
        _mouseProc = MouseProc;
    }

    /// <summary>Pausiert: Taster wird nicht unterdrückt (Assistierende können normal tippen).</summary>
    public volatile bool Paused;
    public bool RawDown { get; private set; }
    public DateTime LastHookInstall { get; private set; }

    /// <summary>Roher Tasterzustand mit echtem Zeitpunkt. Wird immer auf dem UI-Thread ausgelöst.</summary>
    public event Action<bool, TimeSpan>? RawSwitch;
    public event Action? HotkeyPause;
    public event Action? HotkeySettings;

    public void Start()
    {
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            _threadId = GetCurrentThreadId();
            Install();
            ready.Set();
            while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                if (msg.message == WM_APP_UPDATE) { UpdateMouseHook(); continue; }
                if (msg.message == WM_APP_REINSTALL) { Install(); continue; }
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
            Uninstall();
        })
        { IsBackground = true, Name = "MouseScan-Hooks", Priority = ThreadPriority.Highest };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        ready.Wait(3000);
    }

    /// <summary>Watchdog: Hooks neu anmelden (nur wenn der Taster gerade nicht gedrückt ist).</summary>
    public void Refresh()
    {
        if (!RawDown) PostThreadMessage(_threadId, WM_APP_REINSTALL, IntPtr.Zero, IntPtr.Zero);
    }

    public void ApplySettings(AppSettings s)
    {
        _settings = s;
        _keyDown = _padDown = false;
        Publish(_clock());
        PostThreadMessage(_threadId, WM_APP_UPDATE, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>
    /// Den nächsten Tasterdruck einlernen. Ein Taster, der gerade noch gehalten wird, zählt nicht – erst ein neuer Druck
    /// (sonst würde die Tastenwiederholung sofort „einlernen“).
    /// </summary>
    public void BeginLearn(Action<LearnedSwitch> callback)
    {
        _padLearnArmed = false;
        _learn = callback;
        PostThreadMessage(_threadId, WM_APP_UPDATE, IntPtr.Zero, IntPtr.Zero);
    }

    public void CancelLearn()
    {
        _learn = null;
        PostThreadMessage(_threadId, WM_APP_UPDATE, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>Signal von außen (Named Pipe, Kommandozeile).</summary>
    public void External(bool down)
    {
        _pipeDown = down;
        Publish(_clock());
    }

    /// <summary>Gamepad/Xbox Adaptive Controller abfragen (~60×/s vom Haupttakt).</summary>
    public void PollGamepad()
    {
        if (!_xinputAvailable) return;
        bool wantPad = _settings.Switch.Source == SwitchSourceKind.Gamepad || _learn != null;
        if (!wantPad) return;
        int buttons = 0;
        try
        {
            for (uint i = 0; i < 4; i++)
                if (Native.XInputGetState(i, out var st) == 0) buttons |= st.Gamepad.wButtons;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            _xinputAvailable = false;
            Log.Error("XInput nicht verfügbar", ex);
            return;
        }

        var learn = _learn;
        if (learn != null)
        {
            // Erst wenn einmal nichts gedrückt war, gilt ein Druck als neu.
            if (!_padLearnArmed) { _padLearnArmed = buttons == 0; return; }
            if (buttons != 0)
            {
                int bit = buttons & -buttons;
                _learn = null;
                learn(new LearnedSwitch(SwitchSourceKind.Gamepad, bit, $"Gamepad-Taste {GamepadName(bit)}"));
            }
            return;
        }
        _padDown = (buttons & _settings.Switch.GamepadButtonMask) != 0;
        Publish(_clock());
    }

    private void Publish(TimeSpan at)
    {
        bool down = _keyDown || _padDown || _pipeDown;
        if (down == RawDown) return;
        RawDown = down;
        RawSwitch?.Invoke(down, at);
    }

    /// <summary>Vom Hook-Thread an den UI-Thread: neuer Tastenzustand mit Ereigniszeit.</summary>
    private void PostKey(bool down, uint eventTime)
    {
        // Der Hook läuft sofort beim Ereignis – seine eigene Uhr ist genauer als die Ereigniszeit (die nur in
        // ~16-ms-Schritten zählt und einen Druck sonst zu früh datiert). Nur wenn das System spürbar hängt,
        // wird auf die Ereigniszeit zurückgerechnet.
        uint age = unchecked((uint)Environment.TickCount - eventTime);
        var at = _clock();
        if (age > 40) at -= TimeSpan.FromMilliseconds(Math.Min(age, 500));
        _dispatcher.BeginInvoke(() => { _keyDown = down; Publish(at); }, DispatcherPriority.Send);
    }

    private void FinishLearn(LearnedSwitch l)
    {
        var cb = _learn;
        _learn = null;
        UpdateMouseHook();
        _dispatcher.BeginInvoke(() => cb?.Invoke(l));
    }

    // ------------------------------------------------------------------ Hooks (Hook-Thread)

    private void Install()
    {
        var oldKb = _kbHook;
        _kbHook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, _kbProc, Native.GetModuleHandle(null), 0);
        if (_kbHook == IntPtr.Zero) { Log.Error($"Tastatur-Hook fehlgeschlagen ({Marshal.GetLastWin32Error()})"); _kbHook = oldKb; }
        else if (oldKb != IntPtr.Zero) Native.UnhookWindowsHookEx(oldKb);
        if (_mouseHook != IntPtr.Zero) { Native.UnhookWindowsHookEx(_mouseHook); _mouseHook = IntPtr.Zero; }
        UpdateMouseHook();
        LastHookInstall = DateTime.Now;
    }

    private void Uninstall()
    {
        if (_kbHook != IntPtr.Zero) Native.UnhookWindowsHookEx(_kbHook);
        if (_mouseHook != IntPtr.Zero) Native.UnhookWindowsHookEx(_mouseHook);
        _kbHook = _mouseHook = IntPtr.Zero;
    }

    private void UpdateMouseHook()
    {
        bool need = _learn != null || _settings.Switch.Source == SwitchSourceKind.MouseButton || _learnSuppressMouseUp >= 0;
        if (need && _mouseHook == IntPtr.Zero)
            _mouseHook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, _mouseProc, Native.GetModuleHandle(null), 0);
        else if (!need && _mouseHook != IntPtr.Zero)
        {
            Native.UnhookWindowsHookEx(_mouseHook);
            _mouseHook = IntPtr.Zero;
        }
    }

    private static bool IsModifier(int vk) => vk is 0x10 or 0x11 or 0x12 or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5 or 0x5B or 0x5C;
    /// <summary>Navigationstasten werden nicht als Taster eingelernt – sonst wäre die Einrichtung per Tastatur unmöglich.</summary>
    private static bool IsNavigationKey(int vk) => vk is 0x09 or 0x1B;   // Tab, Esc

    private IntPtr KeyboardProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var k = Marshal.PtrToStructure<Native.KBDLLHOOKSTRUCT>(lParam);
            if (k.dwExtraInfo != InjectMagic)
            {
                int msg = (int)wParam;
                bool down = msg is Native.WM_KEYDOWN or Native.WM_SYSKEYDOWN;
                bool up = msg is Native.WM_KEYUP or Native.WM_SYSKEYUP;
                int vk = (int)k.vkCode;
                bool injected = (k.flags & Native.LLKHF_INJECTED) != 0;

                // Kürzel für Assistierende: Strg + LINKE Alt-Taste + P/E. AltGr (= rechte Alt + Strg) zählt nicht,
                // sonst würde AltGr+E („€“) die Einstellungen öffnen.
                if (down && (Native.GetAsyncKeyState(0x11) & 0x8000) != 0 && (Native.GetAsyncKeyState(0xA4) & 0x8000) != 0
                    && (Native.GetAsyncKeyState(0xA5) & 0x8000) == 0)
                {
                    if (vk == 'P') { _dispatcher.BeginInvoke(() => HotkeyPause?.Invoke()); return 1; }
                    if (vk == 'E') { _dispatcher.BeginInvoke(() => HotkeySettings?.Invoke()); return 1; }
                }

                if (vk == _learnSuppressVk && (down || up))
                {
                    // Der eben eingelernte Taster ist noch gedrückt: Tastenwiederholung und Loslassen verschlucken.
                    if (up) _learnSuppressVk = -1;
                    return 1;
                }
                var sw = _settings.Switch;
                // Wird der bisherige Taster noch gehalten, ist das seine Tastenwiederholung – kein neuer Druck.
                bool stillHeld = _hookDown && sw.Source == SwitchSourceKind.Keyboard && vk == sw.VirtualKey;
                if (_learn != null && down && !stillHeld && !IsModifier(vk) && !IsNavigationKey(vk) && !injected)
                {
                    _learnSuppressVk = vk;
                    _hookDown = false;
                    FinishLearn(new LearnedSwitch(SwitchSourceKind.Keyboard, vk, KeyName(vk)));
                    return 1;
                }

                if (sw.Source == SwitchSourceKind.Keyboard && vk == sw.VirtualKey
                    && (!injected || sw.AcceptInjected) && (down || up))
                {
                    if (down != _hookDown)
                    {
                        _hookDown = down;
                        PostKey(down, k.time);
                    }
                    if (!Paused && sw.SuppressSwitchInput) return 1;
                }
            }
        }
        return Native.CallNextHookEx(_kbHook, nCode, wParam, lParam);
    }

    private IntPtr MouseProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var m = Marshal.PtrToStructure<Native.MSLLHOOKSTRUCT>(lParam);
            if (m.dwExtraInfo != InjectMagic)
            {
                int msg = (int)wParam;
                (MouseButtonKind btn, bool down)? ev = msg switch
                {
                    Native.WM_LBUTTONDOWN => (MouseButtonKind.Left, true),
                    Native.WM_LBUTTONUP => (MouseButtonKind.Left, false),
                    Native.WM_RBUTTONDOWN => (MouseButtonKind.Right, true),
                    Native.WM_RBUTTONUP => (MouseButtonKind.Right, false),
                    Native.WM_MBUTTONDOWN => (MouseButtonKind.Middle, true),
                    Native.WM_MBUTTONUP => (MouseButtonKind.Middle, false),
                    Native.WM_XBUTTONDOWN => ((m.mouseData >> 16) == 1 ? MouseButtonKind.X1 : MouseButtonKind.X2, true),
                    Native.WM_XBUTTONUP => ((m.mouseData >> 16) == 1 ? MouseButtonKind.X1 : MouseButtonKind.X2, false),
                    _ => null,
                };
                if (ev is { } e)
                {
                    bool injected = (m.flags & Native.LLMHF_INJECTED) != 0;
                    // Linke Maustaste wird nicht eingelernt – sonst wäre die Maus für Assistierende blockiert.
                    if (_learn != null && e.down && e.btn != MouseButtonKind.Left && !injected)
                    {
                        _learnSuppressMouseUp = (int)e.btn;
                        _hookDown = false;
                        FinishLearn(new LearnedSwitch(SwitchSourceKind.MouseButton, (int)e.btn, MouseName(e.btn)));
                        return 1;
                    }
                    if (!e.down && (int)e.btn == _learnSuppressMouseUp)
                    {
                        _learnSuppressMouseUp = -1;
                        UpdateMouseHook();
                        return 1;
                    }
                    var sw = _settings.Switch;
                    if (sw.Source == SwitchSourceKind.MouseButton && e.btn == sw.MouseButton && (!injected || sw.AcceptInjected))
                    {
                        if (e.down != _hookDown)
                        {
                            _hookDown = e.down;
                            PostKey(e.down, m.time);
                        }
                        if (!Paused && sw.SuppressSwitchInput) return 1;
                    }
                }
            }
        }
        return Native.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    // ------------------------------------------------------------------ Namen

    public static string KeyName(int vk)
    {
        var key = KeyInterop.KeyFromVirtualKey(vk);
        return key switch
        {
            Key.Space => "Leertaste",
            Key.Enter => "Eingabetaste",
            Key.Back => "Rücktaste",
            Key.Scroll => "Rollen",
            Key.Pause => "Pause",
            Key.Insert => "Einfg",
            Key.Delete => "Entf",
            Key.Left => "Pfeil links",
            Key.Right => "Pfeil rechts",
            Key.Up => "Pfeil hoch",
            Key.Down => "Pfeil runter",
            Key.None => $"Taste 0x{vk:X2}",
            _ => key.ToString(),
        };
    }

    public static string MouseName(MouseButtonKind b) => b switch
    {
        MouseButtonKind.Left => "Linke Maustaste",
        MouseButtonKind.Right => "Rechte Maustaste",
        MouseButtonKind.Middle => "Mittlere Maustaste",
        MouseButtonKind.X1 => "Maustaste 4 (zurück)",
        _ => "Maustaste 5 (vor)",
    };

    private static string GamepadName(int bit) => bit switch
    {
        0x1000 => "A", 0x2000 => "B", 0x4000 => "X", 0x8000 => "Y",
        0x0100 => "LB", 0x0200 => "RB", 0x0010 => "Start", 0x0020 => "Back",
        0x0040 => "linker Stick", 0x0080 => "rechter Stick",
        0x0001 => "Steuerkreuz hoch", 0x0002 => "Steuerkreuz runter", 0x0004 => "Steuerkreuz links", 0x0008 => "Steuerkreuz rechts",
        _ => $"0x{bit:X4}",
    };

    public void Dispose()
    {
        if (_threadId != 0) PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _thread?.Join(1000);
    }

    // ------------------------------------------------------------------ Win32 (Nachrichtenschleife)

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam, lParam;
        public uint time;
        public Native.POINT pt;
        public uint lPrivate;
    }

    [DllImport("user32.dll")] private static extern int GetMessage(out MSG msg, IntPtr hWnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG msg);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref MSG msg);
    [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint threadId, uint msg, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
}
