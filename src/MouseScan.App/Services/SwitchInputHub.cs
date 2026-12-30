using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Threading;
using MouseScan.App.Interop;
using MouseScan.Core.Input;
using MouseScan.Core.Settings;

namespace MouseScan.App.Services;

/// <summary>
/// Erfasst den Taster global – egal welches Programm im Vordergrund ist:
/// Tastatur und Maus über Low-Level-Hooks, Gamepad/Xbox Adaptive Controller über XInput, beliebige USB-/Bluetooth-Geräte
/// (Taster-Boxen, Joysticks, Herstellergeräte) über Raw Input, Taster an COM-Anschlüssen über die Steuerleitungen,
/// andere Programme über die Pipe.
///
/// Robustheit: Die Hooks laufen auf einem <b>eigenen Thread</b> mit eigener Nachrichtenschleife. Hängt die
/// Oberfläche, entfernt Windows die Hooks deshalb nicht (Hook-Timeout). Zusätzlich werden sie regelmäßig neu
/// angemeldet (Watchdog). Der Zeitstempel kommt aus dem Hook-Ereignis selbst, nicht aus der späteren Verarbeitung.
/// </summary>
internal sealed class SwitchInputHub : IDisposable
{
    public static readonly UIntPtr InjectMagic = new(0x4D53_4B43);
    private const uint WM_APP_UPDATE = 0x8001, WM_APP_REINSTALL = 0x8002, WM_APP_HID = 0x8003, WM_QUIT = 0x0012;

    private readonly Dispatcher _dispatcher;
    private readonly Func<TimeSpan> _clock;
    private readonly Native.LowLevelProc _kbProc;
    private readonly Native.LowLevelProc _mouseProc;
    private volatile AppSettings _settings;
    private Action<SwitchCapture>? _learn;
    private Thread? _thread;
    private uint _threadId;
    private IntPtr _kbHook, _mouseHook;
    // nur auf dem Hook-Thread
    private bool _hookDown;
    private int _learnSuppressVk = -1;
    private int _learnSuppressMouseUp = -1;
    // Zusätzliche Eingänge (Controller): welche Tasten/Maustasten zugeordnet sind – vom UI-Thread gesetzt
    private volatile HashSet<int> _boundKeys = new();
    private volatile HashSet<MouseButtonKind> _boundMouse = new();
    private volatile bool _reportAll;
    private volatile bool _learnAll;
    // nur auf dem Hook-Thread
    private readonly HashSet<int> _extraKeysDown = new();
    private readonly HashSet<MouseButtonKind> _extraMouseDown = new();
    // nur auf dem UI-Thread
    private bool _keyDown, _padDown, _pipeDown, _routedDown, _hidDown, _serialDown;
    // Beliebige Geräte: HID auf dem Hook-Thread, COM auf eigenem Thread
    private readonly RawHidInput _hid = new();
    private readonly DeviceSignalLearner _hidLearner = new();
    private bool _hidLearning, _hidHookDown;   // Hook-Thread
    private readonly System.Collections.Concurrent.ConcurrentQueue<(HidDirectReader.Item Item, TimeSpan At)> _directQueue = new();
    /// <summary>Letzter Bericht direkt gelesener Geräte (Hook-Thread) – der Ruhezustand für das nächste Einlernen.</summary>
    private readonly Dictionary<string, byte[]> _directState = new(StringComparer.OrdinalIgnoreCase);
    private volatile bool _hidReset;
    private readonly SerialLineInput _serial = new();
    private readonly DeviceSignalLearner _serialLearner = new();   // UI-Thread
    private DateTime _nextHidScan = DateTime.MinValue;
    private readonly Dictionary<string, double> _padValues = new();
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
        _hid.Report += (dev, report) => OnHidReport(dev, report, _clock());
        _hid.Direct.Received += item =>
        {
            _directQueue.Enqueue((item, _clock()));
            PostThreadMessage(_threadId, WM_APP_HID, IntPtr.Zero, IntPtr.Zero);
        };
        _serial.Lines += (port, lines) => _dispatcher.BeginInvoke(() => OnSerialLines(port, lines, _clock()), DispatcherPriority.Send);
    }

    /// <summary>Pausiert: Taster wird nicht unterdrückt (Assistierende können normal tippen).</summary>
    public volatile bool Paused;
    public bool RawDown { get; private set; }
    public DateTime LastHookInstall { get; private set; }

    /// <summary>Roher Tasterzustand mit echtem Zeitpunkt. Wird immer auf dem UI-Thread ausgelöst.</summary>
    public event Action<bool, TimeSpan>? RawSwitch;
    /// <summary>Signal eines zusätzlichen Eingangs (Taste, Maustaste, Gamepad) – für den <see cref="InputRouter"/>. UI-Thread.</summary>
    public event Action<string, double, TimeSpan>? Signal;

    /// <summary>Der Router entscheidet, welche zusätzlichen Eingänge gebraucht werden.</summary>
    public InputRouter? Router { get; set; }

    /// <summary>Zuordnungen geändert, Monitor/Einlernen an oder aus: Hooks wissen lassen, was sie melden sollen.</summary>
    public void UpdateBindings()
    {
        var r = Router;
        var keys = new HashSet<int>();
        var mouse = new HashSet<MouseButtonKind>();
        if (r != null)
            foreach (var b in r.Bindings.Where(b => b.Enabled && b.Role != InputRole.None))
            {
                if (SignalIds.TryKey(b.Signal, out int vk)) keys.Add(vk);
                else if (b.Signal.StartsWith("mouse:", StringComparison.Ordinal) && MouseFromId(b.Signal[6..]) is { } m) mouse.Add(m);
            }
        _boundKeys = keys;
        _boundMouse = mouse;
        _reportAll = r != null && (r.Monitoring || r.Learning);
        _learnAll = r != null && r.Learning;
        PostThreadMessage(_threadId, WM_APP_UPDATE, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>Zusätzlicher Eingang mit der Aufgabe „Taster“ (vom Router).</summary>
    public void Routed(bool down, TimeSpan at)
    {
        _routedDown = down;
        Publish(at);
    }

    private static MouseButtonKind? MouseFromId(string s) => s switch
    {
        "right" => MouseButtonKind.Right, "middle" => MouseButtonKind.Middle, "x1" => MouseButtonKind.X1, "x2" => MouseButtonKind.X2,
        _ => null,
    };

    private static string MouseId(MouseButtonKind b) => b switch
    {
        MouseButtonKind.Right => "right", MouseButtonKind.Middle => "middle", MouseButtonKind.X1 => "x1", MouseButtonKind.X2 => "x2", _ => "left",
    };
    public event Action? HotkeyPause;
    public event Action? HotkeySettings;

    public void Start()
    {
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            _threadId = GetCurrentThreadId();
            Install();
            _hid.Create();
            UpdateHid();
            ready.Set();
            while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                if (msg.message == WM_APP_UPDATE) { UpdateMouseHook(); UpdateHid(); continue; }
                if (msg.message == WM_APP_HID) { DrainDirect(); continue; }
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
        UpdateSerial();
    }

    /// <summary>Watchdog: Hooks neu anmelden (nur wenn der Taster gerade nicht gedrückt ist).</summary>
    public void Refresh()
    {
        if (!RawDown) PostThreadMessage(_threadId, WM_APP_REINSTALL, IntPtr.Zero, IntPtr.Zero);
    }

    public void ApplySettings(AppSettings s)
    {
        _settings = s;
        _keyDown = _padDown = _hidDown = _serialDown = false;
        _hidReset = true;
        Publish(_clock());
        PostThreadMessage(_threadId, WM_APP_UPDATE, IntPtr.Zero, IntPtr.Zero);
        UpdateSerial();
    }

    /// <summary>
    /// Den nächsten Tasterdruck einlernen. Ein Taster, der gerade noch gehalten wird, zählt nicht – erst ein neuer Druck
    /// (sonst würde die Tastenwiederholung sofort „einlernen“).
    /// </summary>
    public void BeginLearn(Action<SwitchCapture> callback)
    {
        _padLearnArmed = false;
        _serialLearner.Reset(_clock());
        Volatile.Write(ref _learn, callback);
        PostThreadMessage(_threadId, WM_APP_UPDATE, IntPtr.Zero, IntPtr.Zero);
        UpdateSerial();
    }

    public void CancelLearn()
    {
        Volatile.Write(ref _learn, null);
        PostThreadMessage(_threadId, WM_APP_UPDATE, IntPtr.Zero, IntPtr.Zero);
        UpdateSerial();
    }

    private bool Learning => Volatile.Read(ref _learn) != null;

    // ------------------------------------------------------------------ Beliebige Geräte (HID, COM)

    /// <summary>Hook-Thread: welche HID-Geräte gelesen werden – beim Einlernen alle, sonst nur das eingestellte.</summary>
    private void UpdateHid()
    {
        var sw = _settings.Switch;
        if (Learning)
        {
            if (!_hidLearning)
            {
                _hidLearner.Reset(_clock());
                foreach (var (key, state) in _directState) _hidLearner.Seed(key, state, true);
                _hidLearning = true;
            }
            _hid.Update(_ => true);
            return;
        }
        _hidLearning = false;
        if (sw.Source == SwitchSourceKind.HidDevice && sw.Device.IsSet)
        {
            string key = sw.Device.Device;
            _hid.Update(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
        }
        else _hid.Update(null);
    }

    /// <summary>Hook-Thread: Berichte der direkt gelesenen Geräte abholen.</summary>
    private void DrainDirect()
    {
        while (_directQueue.TryDequeue(out var q))
        {
            var dev = q.Item.Device;
            if (q.Item.Data is not { } data)
            {
                _directState.Remove(dev.Key);
                var sw = _settings.Switch;
                if (sw.Source == SwitchSourceKind.HidDevice && string.Equals(sw.Device.Device, dev.Key, StringComparison.OrdinalIgnoreCase))
                    ReleaseHid(q.At);
                continue;
            }
            _directState[dev.Key] = data;
            if (q.Item.State && _hidLearning) _hidLearner.Seed(dev.Key, data, true);
            // Direkt gelesene Berichte beginnen immer mit der Berichtsnummer (0 = keine).
            OnHidReport(dev with { Numbered = true }, data, q.At);
        }
    }

    private void ReleaseHid(TimeSpan at)
    {
        _hidHookDown = false;
        _dispatcher.BeginInvoke(() => { _hidDown = false; Publish(at); }, DispatcherPriority.Send);
    }

    /// <summary>Hook-Thread: ein HID-Bericht.</summary>
    private void OnHidReport(RawHidInput.DeviceInfo dev, ReadOnlyMemory<byte> report, TimeSpan now)
    {
        if (_hidLearning && Learning)
        {
            var found = _hidLearner.Feed(dev.Key, report.Span, dev.Numbered, now);
            if (found != null)
            {
                found.DeviceName = dev.Name;
                Log.Info($"Taster an HID-Gerät erkannt: {dev.Key} ({dev.Name}), Bericht {found.ReportLength} Bytes, Byte {found.ByteIndex}, Bit 0x{found.Mask:X2}{(found.ActiveLow ? ", gedrückt = 0" : "")}");
                FinishLearn(new SwitchCapture(SwitchSourceKind.HidDevice, 0, found.Describe()) { Device = found });
            }
        }
        var sw = _settings.Switch;
        if (sw.Source != SwitchSourceKind.HidDevice) return;
        if (_hidReset) { _hidReset = false; _hidHookDown = false; }
        if (sw.Device.Read(dev.Key, report.Span) is not { } down || down == _hidHookDown) return;
        _hidHookDown = down;
        _dispatcher.BeginInvoke(() => { _hidDown = down; Publish(now); }, DispatcherPriority.Send);
    }

    /// <summary>UI-Thread: COM-Anschlüsse nur öffnen, wenn sie gebraucht werden.</summary>
    private void UpdateSerial()
    {
        var sw = _settings.Switch;
        string? port = sw.Source == SwitchSourceKind.SerialPort && sw.Device.IsSet ? sw.Device.Device : null;
        _serial.Configure(Learning, port);
    }

    /// <summary>UI-Thread: Steuerleitungen eines COM-Anschlusses haben gewechselt.</summary>
    private void OnSerialLines(string port, byte lines, TimeSpan now)
    {
        ReadOnlySpan<byte> report = stackalloc byte[] { lines };
        if (Learning && _serialLearner.Feed(port, report, false, now) is { } found)
        {
            found.DeviceName = port;
            Log.Info($"Taster am COM-Anschluss erkannt: {found.Describe()}");
            var cb = Interlocked.Exchange(ref _learn, null);
            PostThreadMessage(_threadId, WM_APP_UPDATE, IntPtr.Zero, IntPtr.Zero);
            cb?.Invoke(new SwitchCapture(SwitchSourceKind.SerialPort, 0, found.Describe()) { Device = found });
            UpdateSerial();
        }
        var sw = _settings.Switch;
        if (sw.Source != SwitchSourceKind.SerialPort || sw.Device.Read(port, report) is not { } down) return;
        _serialDown = down;
        Publish(now);
    }

    /// <summary>Signal von außen (Named Pipe, Netzwerk, seriell).</summary>
    public void External(bool down, TimeSpan? at = null)
    {
        _pipeDown = down;
        Publish(at ?? _clock());
    }

    /// <summary>Gamepad/Xbox Adaptive Controller abfragen (~60×/s vom Haupttakt).</summary>
    public void PollGamepad()
    {
        bool wantSignals = Router?.Wants("xinput:") == true;
        // Neu eingesteckte HID-Geräte gelegentlich nachmelden (beim Einlernen und bei einem Geräte-Taster).
        if ((Learning || _settings.Switch.Source == SwitchSourceKind.HidDevice) && DateTime.UtcNow >= _nextHidScan)
        {
            _nextHidScan = DateTime.UtcNow.AddSeconds(3);
            PostThreadMessage(_threadId, WM_APP_UPDATE, IntPtr.Zero, IntPtr.Zero);
        }
        bool wantPad = _settings.Switch.Source == SwitchSourceKind.Gamepad || Learning || wantSignals;
        if (!wantPad || !_xinputAvailable) return;
        int buttons = 0;
        var now = _clock();
        try
        {
            for (uint i = 0; i < 4; i++)
                if (Native.XInputGetState(i, out var st) == 0)
                {
                    buttons |= st.Gamepad.wButtons;
                    if (wantSignals) ReportPad((int)i + 1, st.Gamepad, now);
                }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            _xinputAvailable = false;
            Log.Error("XInput nicht verfügbar", ex);
            return;
        }

        if (Learning)
        {
            // Erst wenn einmal nichts gedrückt war, gilt ein Druck als neu.
            if (!_padLearnArmed) { _padLearnArmed = buttons == 0; return; }
            if (buttons != 0)
            {
                int bit = buttons & -buttons;
                var learn = Interlocked.Exchange(ref _learn, null);
                PostThreadMessage(_threadId, WM_APP_UPDATE, IntPtr.Zero, IntPtr.Zero);
                UpdateSerial();
                learn?.Invoke(new SwitchCapture(SwitchSourceKind.Gamepad, bit, $"Gamepad-Taste {GamepadName(bit)}"));
            }
            return;
        }
        _padDown = (buttons & _settings.Switch.GamepadButtonMask) != 0;
        Publish(_clock());
    }

    private static readonly (int Bit, string Id)[] PadButtons =
    {
        (0x1000, "a"), (0x2000, "b"), (0x4000, "x"), (0x8000, "y"), (0x0100, "lb"), (0x0200, "rb"),
        (0x0010, "start"), (0x0020, "back"), (0x0040, "ls"), (0x0080, "rs"),
        (0x0001, "up"), (0x0002, "down"), (0x0004, "left"), (0x0008, "right"),
    };

    /// <summary>Alle Tasten, Trigger und Sticks eines Xbox-Controllers als Signale (nur Änderungen).</summary>
    private void ReportPad(int pad, Native.XINPUT_GAMEPAD g, TimeSpan now)
    {
        void Put(string part, double v)
        {
            string id = SignalIds.XInput(pad, part);
            if (_padValues.TryGetValue(id, out var old) && Math.Abs(old - v) < 0.004) return;
            _padValues[id] = v;
            Signal?.Invoke(id, v, now);
        }
        foreach (var (bit, id) in PadButtons) Put(id, (g.wButtons & bit) != 0 ? 1 : 0);
        Put("lt", g.bLeftTrigger / 255.0);
        Put("rt", g.bRightTrigger / 255.0);
        Put("lx", Math.Max(-1, g.sThumbLX / 32767.0));
        Put("ly", Math.Max(-1, g.sThumbLY / 32767.0));
        Put("rx", Math.Max(-1, g.sThumbRX / 32767.0));
        Put("ry", Math.Max(-1, g.sThumbRY / 32767.0));
    }

    private void Publish(TimeSpan at)
    {
        bool down = _keyDown || _padDown || _pipeDown || _routedDown || _hidDown || _serialDown;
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

    /// <summary>Vom Hook-Thread: zusätzlicher Eingang mit Ereigniszeit an den UI-Thread.</summary>
    private void PostSignal(string id, bool down, uint eventTime)
    {
        uint age = unchecked((uint)Environment.TickCount - eventTime);
        var at = _clock();
        if (age > 40) at -= TimeSpan.FromMilliseconds(Math.Min(age, 500));
        _dispatcher.BeginInvoke(() => Signal?.Invoke(id, down ? 1 : 0, at), DispatcherPriority.Send);
    }

    /// <summary>Hook-Thread: Einlernen abgeschlossen.</summary>
    private void FinishLearn(SwitchCapture l)
    {
        var cb = Interlocked.Exchange(ref _learn, null);
        if (cb == null) return;
        UpdateMouseHook();
        UpdateHid();
        _dispatcher.BeginInvoke(() => { UpdateSerial(); cb(l); });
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
        bool need = Learning || _settings.Switch.Source == SwitchSourceKind.MouseButton || _learnSuppressMouseUp >= 0
                    || _boundMouse.Count > 0 || _reportAll;
        if (need && _mouseHook == IntPtr.Zero)
            _mouseHook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, _mouseProc, Native.GetModuleHandle(null), 0);
        else if (!need && _mouseHook != IntPtr.Zero)
        {
            Native.UnhookWindowsHookEx(_mouseHook);
            _mouseHook = IntPtr.Zero;
        }
    }

    /// <summary>Von Touch oder Stift erzeugte Mausereignisse (Signatur 0xFF5157xx) sind kein Taster.</summary>
    private static bool FromTouch(UIntPtr extra) => ((ulong)extra & 0xFFFFFF00) == 0xFF515700;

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
                // Simulierte Tasten zählen beim Einlernen auch: So melden viele Taster-Boxen mit Hersteller-Software
                // (z. B. DIPAX) den Taster. Dann gilt später nur die simulierte Taste – die echte Tastatur bleibt frei.
                if (Learning && down && !stillHeld && !IsModifier(vk) && !IsNavigationKey(vk) && (!injected || sw.AcceptInjected))
                {
                    _learnSuppressVk = vk;
                    _hookDown = false;
                    FinishLearn(new SwitchCapture(SwitchSourceKind.Keyboard, vk, injected ? $"{KeyName(vk)} (von Taster-Software)" : KeyName(vk))
                        { Injected = injected });
                    return 1;
                }

                if (sw.Source == SwitchSourceKind.Keyboard && vk == sw.VirtualKey
                    && (!injected || sw.AcceptInjected) && (injected || !sw.OnlyInjected) && (down || up))
                {
                    if (down != _hookDown)
                    {
                        _hookDown = down;
                        PostKey(down, k.time);
                    }
                    if (!Paused && sw.SuppressSwitchInput) return 1;
                }
                else if ((down || up) && !injected && !IsModifier(vk))
                {
                    // Zusätzliche Eingänge: zugeordnete Tasten (werden wie der Taster abgefangen) – beim Einlernen/Monitor alle.
                    bool bound = _boundKeys.Contains(vk);
                    if (bound || _reportAll)
                    {
                        bool changed = down ? _extraKeysDown.Add(vk) : _extraKeysDown.Remove(vk);
                        if (changed) PostSignal(SignalIds.Key(vk), down, k.time);
                        // Beim Einlernen die Taste verschlucken – sonst löst z. B. Enter im Einstellungsfenster „Speichern“ aus.
                        if ((bound && !Paused) || (_learnAll && !IsNavigationKey(vk))) return 1;
                    }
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
                    var swl = _settings.Switch;
                    // Die echte linke Maustaste wird nicht eingelernt – sonst wäre die Maus für Assistierende blockiert.
                    // Simuliert (Taster-Software, z. B. DIPAX ClickBox) geht sie: Dann zählt später nur der simulierte Klick.
                    if (Learning && e.down && !injected && e.btn != MouseButtonKind.Left
                        || Learning && e.down && injected && swl.AcceptInjected && !FromTouch(m.dwExtraInfo))
                    {
                        _learnSuppressMouseUp = (int)e.btn;
                        _hookDown = false;
                        FinishLearn(new SwitchCapture(SwitchSourceKind.MouseButton, (int)e.btn,
                            injected ? $"{MouseName(e.btn)} (von Taster-Software)" : MouseName(e.btn)) { Injected = injected });
                        return 1;
                    }
                    if (!e.down && (int)e.btn == _learnSuppressMouseUp)
                    {
                        _learnSuppressMouseUp = -1;
                        UpdateMouseHook();
                        return 1;
                    }
                    var sw = _settings.Switch;
                    if (sw.Source == SwitchSourceKind.MouseButton && e.btn == sw.MouseButton && (!injected || sw.AcceptInjected)
                        && (injected || !sw.OnlyInjected))
                    {
                        if (e.down != _hookDown)
                        {
                            _hookDown = e.down;
                            PostKey(e.down, m.time);
                        }
                        if (!Paused && sw.SuppressSwitchInput) return 1;
                    }
                    else if (!injected && e.btn != MouseButtonKind.Left && (_boundMouse.Contains(e.btn) || _reportAll))
                    {
                        bool changed = e.down ? _extraMouseDown.Add(e.btn) : _extraMouseDown.Remove(e.btn);
                        if (changed) PostSignal(SignalIds.Mouse(MouseId(e.btn)), e.down, m.time);
                        if (_boundMouse.Contains(e.btn) && !Paused) return 1;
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
        _serial.Dispose();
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
