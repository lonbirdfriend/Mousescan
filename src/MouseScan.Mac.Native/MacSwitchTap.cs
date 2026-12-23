using System.Runtime.InteropServices;
using MouseScan.Core.Input;
using MouseScan.Core.Settings;

namespace MouseScan.Mac.Native;

/// <summary>
/// Der Taster unter macOS: ein Event-Tap fängt die eingestellte Taste bzw. Maustaste ab, bevor ein Programm sie
/// sieht, und meldet Drücken/Loslassen. Braucht die Berechtigungen „Bedienungshilfen“ und „Eingabeüberwachung“ –
/// ohne sie lässt sich kein Tap anlegen; <see cref="Active"/> bleibt dann false, und <see cref="Refresh"/> versucht
/// es später erneut (sobald die Berechtigung erteilt ist).
///
/// Außerdem: ⌃⌥P schaltet Pause, ⌃⌥S öffnet die Einstellungen (für Assistierende, wie Strg+Alt+P/S unter Windows).
/// </summary>
public sealed unsafe class MacSwitchTap : IDisposable
{
    private readonly Action<Action> _post;
    private readonly Func<TimeSpan> _clock;
    private readonly object _gate = new();
    private GCHandle _self;
    private Thread? _thread;
    private IntPtr _tap, _runLoop;

    private SwitchSourceKind _kind = SwitchSourceKind.Keyboard;
    private int _keyCode = -1;
    private bool _suppress = true, _acceptInjected = true;
    private int _button = -1;
    private Action<SwitchSourceKind, int, string>? _learn;
    private bool _swallowLearnUp;
    private int _learnCode = -1;

    // Zusätzliche Eingänge (eigene Controller): zugeordnete Tasten/Maustasten werden gemeldet und abgefangen,
    // beim Einlernen und im Monitor alle.
    private HashSet<string> _bound = new();
    private volatile bool _reportAll, _learnAll;
    private readonly HashSet<string> _extraDown = new();

    /// <param name="post">Führt eine Aktion auf dem UI-Thread aus (Rückrufe kommen von einem eigenen Thread).</param>
    /// <param name="clock">Die Uhr der App – Zeitpunkte der Taster-Ereignisse.</param>
    public MacSwitchTap(Action<Action> post, Func<TimeSpan> clock)
    {
        _post = post;
        _clock = clock;
        _self = GCHandle.Alloc(this);
    }

    /// <summary>Gedrückt / losgelassen mit Zeitpunkt – auf dem UI-Thread.</summary>
    public event Action<bool, TimeSpan>? Switch;
    /// <summary>Zusätzlicher Eingang (Signal-Kennung, Anzeigename, gedrückt) mit Zeitpunkt – auf dem UI-Thread.</summary>
    public event Action<string, string, bool, TimeSpan>? Signal;
    public event Action? HotkeyPause;
    public event Action? HotkeySettings;

    /// <summary>Der Tap läuft (Berechtigung vorhanden).</summary>
    public bool Active => _tap != IntPtr.Zero;

    public bool RawDown { get; private set; }

    /// <summary>In der Pause durch Assistierende wird der Taster nicht abgefangen.</summary>
    public volatile bool Paused;

    public void Configure(AppSettings s)
    {
        lock (_gate)
        {
            _kind = s.Switch.Source;
            _keyCode = s.Switch.Source == SwitchSourceKind.Keyboard ? MacKeyCode(s.Switch) : -1;
            _suppress = s.Switch.SuppressSwitchInput;
            _acceptInjected = s.Switch.AcceptInjected;
            _button = s.Switch.Source == SwitchSourceKind.MouseButton ? ButtonNumber(s.Switch.MouseButton) : -1;
        }
    }

    /// <summary>
    /// Welche zusätzlichen Eingänge gemeldet werden: zugeordnete Signale (<c>key:0x..</c>, <c>mouse:right</c> …),
    /// beim Monitor alle (<paramref name="reportAll"/>), beim Einlernen alle und verschluckt (<paramref name="learnAll"/>).
    /// </summary>
    public void ConfigureExtras(IEnumerable<string> boundSignals, bool reportAll, bool learnAll)
    {
        var set = new HashSet<string>(boundSignals, StringComparer.Ordinal);
        lock (_gate) _bound = set;
        _reportAll = reportAll || learnAll;
        _learnAll = learnAll;
    }

    /// <summary>Auf einen beliebigen Taster lauschen. Rückruf (Art, Code, Name) auf dem UI-Thread.</summary>
    public void BeginLearn(Action<SwitchSourceKind, int, string> callback)
    {
        lock (_gate) _learn = callback;
    }

    public void CancelLearn()
    {
        lock (_gate) _learn = null;
    }

    public void Start()
    {
        if (_thread != null) return;
        _thread = new Thread(Run) { IsBackground = true, Name = "MouseScan Taster" };
        _thread.Start();
    }

    /// <summary>Ohne Tap (Berechtigung fehlte): neu versuchen.</summary>
    public void Refresh()
    {
        if (_tap == IntPtr.Zero && _thread is { IsAlive: false })
        {
            _thread = null;
            Start();
        }
    }

    private void Run()
    {
        ulong mask = 0;
        foreach (var t in new[] { CG.KeyDown, CG.KeyUp, CG.RightDown, CG.RightUp, CG.RightDragged, CG.OtherDown, CG.OtherUp, CG.OtherDragged })
            mask |= 1UL << (int)t;
        // kCGSessionEventTap = 1, kCGHeadInsertEventTap = 0, kCGEventTapOptionDefault = 0 (darf Ereignisse verwerfen)
        var tap = CG.CGEventTapCreate(1, 0, 0, mask, &OnEvent, GCHandle.ToIntPtr(_self));
        if (tap == IntPtr.Zero) return;   // keine Berechtigung
        _tap = tap;
        _runLoop = CF.CFRunLoopGetCurrent();
        var source = CF.CFMachPortCreateRunLoopSource(IntPtr.Zero, tap, 0);
        CF.CFRunLoopAddSource(_runLoop, source, CF.CommonModes);
        CG.CGEventTapEnable(tap, true);
        CF.CFRunLoopRun();
        CF.CFRelease(source);
    }

    [UnmanagedCallersOnly]
    private static IntPtr OnEvent(IntPtr proxy, uint type, IntPtr ev, IntPtr info)
    {
        try
        {
            var self = (MacSwitchTap)GCHandle.FromIntPtr(info).Target!;
            return self.Handle(type, ev);
        }
        catch
        {
            return ev;
        }
    }

    private IntPtr Handle(uint type, IntPtr ev)
    {
        // macOS schaltet einen Tap ab, wenn er zu lange braucht – sofort wieder einschalten.
        if (type is CG.TapDisabledByTimeout or CG.TapDisabledByUserInput)
        {
            if (_tap != IntPtr.Zero) CG.CGEventTapEnable(_tap, true);
            return ev;
        }
        if (CG.CGEventGetIntegerValueField(ev, CG.FieldUserData) == MacInput.Magic) return ev;   // eigene Eingaben

        bool isKey = type is CG.KeyDown or CG.KeyUp;
        bool down = type is CG.KeyDown or CG.RightDown or CG.OtherDown;
        bool drag = type is CG.RightDragged or CG.OtherDragged;
        int code = isKey ? (int)CG.CGEventGetIntegerValueField(ev, CG.FieldKeycode)
            : type is CG.RightDown or CG.RightUp or CG.RightDragged ? 1
            : (int)CG.CGEventGetIntegerValueField(ev, CG.FieldButtonNumber);
        bool repeat = isKey && CG.CGEventGetIntegerValueField(ev, CG.FieldAutorepeat) != 0;
        var t = _clock();

        if (isKey && down)
        {
            ulong flags = CG.CGEventGetFlags(ev);
            bool ctrlAlt = (flags & CG.FlagControl) != 0 && (flags & CG.FlagOption) != 0;
            if (ctrlAlt && KeyLayout.CharFor(code) is 'p' or 's')
            {
                bool pause = KeyLayout.CharFor(code) == 'p';
                if (!repeat) _post(() => (pause ? HotkeyPause : HotkeySettings)?.Invoke());
                return IntPtr.Zero;
            }
        }

        Action<SwitchSourceKind, int, string>? learn;
        SwitchSourceKind kind;
        int key, button;
        bool suppress, acceptInjected;
        lock (_gate) { learn = _learn; kind = _kind; key = _keyCode; button = _button; suppress = _suppress; acceptInjected = _acceptInjected; }

        if (learn != null)
        {
            if (down && !repeat && !drag)
            {
                var k = isKey ? SwitchSourceKind.Keyboard : SwitchSourceKind.MouseButton;
                int learnedCode = isKey ? code : (int)ButtonKind(code);
                string name = isKey ? KeyName(code) : MouseName(ButtonKind(code));
                _swallowLearnUp = true;
                _learnCode = code;
                _post(() => learn(k, learnedCode, name));
                return IntPtr.Zero;
            }
            if (!down && _swallowLearnUp && code == _learnCode) { _swallowLearnUp = false; return IntPtr.Zero; }
            return repeat || drag ? IntPtr.Zero : ev;
        }

        bool mine = isKey ? kind == SwitchSourceKind.Keyboard && code == key
            : kind == SwitchSourceKind.MouseButton && code == button;
        if (!mine) return Extra(ev, isKey, code, down, repeat, drag, t);
        if (Paused) return ev;
        // Von anderen Programmen erzeugte Tastendrücke (Software-Schalter) nur, wenn erlaubt.
        if (!acceptInjected && CG.CGEventGetIntegerValueField(ev, CG.FieldSourceStateId) != CG.SourceHardware) return ev;
        var pass = suppress ? IntPtr.Zero : ev;
        if (repeat || drag) return pass;
        if (down != RawDown)
        {
            _post(() =>
            {
                RawDown = down;
                Switch?.Invoke(down, t);
            });
            RawDown = down;
        }
        return pass;
    }

    /// <summary>Kein Taster: vielleicht ein zusätzlicher Eingang eines eigenen Controllers.</summary>
    private IntPtr Extra(IntPtr ev, bool isKey, int code, bool down, bool repeat, bool drag, TimeSpan t)
    {
        // Von Programmen erzeugte Eingaben zählen nicht (sonst meldet Mouse Scan seine eigenen Tasten).
        if (CG.CGEventGetIntegerValueField(ev, CG.FieldSourceStateId) != CG.SourceHardware) return ev;
        string id = isKey ? SignalIds.Key(VirtualKey(code)) : SignalIds.Mouse(MouseId(ButtonKind(code)));
        bool bound;
        lock (_gate) bound = _bound.Contains(id);
        if (!bound && !_reportAll) return ev;
        bool swallow = (bound && !Paused) || (_learnAll && !(isKey && IsNavigationKey(code)));
        if (repeat || drag) return swallow ? IntPtr.Zero : ev;
        bool changed;
        lock (_extraDown) changed = down ? _extraDown.Add(id) : _extraDown.Remove(id);
        if (changed)
        {
            string name = isKey ? KeyName(code) : MouseName(ButtonKind(code));
            _post(() => Signal?.Invoke(id, name, down, t));
        }
        // Beim Einlernen verschlucken – sonst löst z. B. Enter im Einstellungsfenster etwas aus.
        return swallow ? IntPtr.Zero : ev;
    }

    /// <summary>Tab und Esc bleiben beim Einlernen frei – damit kommt man im Fenster weiter.</summary>
    private static bool IsNavigationKey(int code) => code is 48 or 53;

    private static string MouseId(MouseButtonKind b) => b switch
    {
        MouseButtonKind.Right => "right",
        MouseButtonKind.Middle => "middle",
        MouseButtonKind.X1 => "x1",
        _ => "x2",
    };

    /// <summary>
    /// Mac-Tastencode in die gemeinsame Schreibweise (Windows-Tastencode), damit eine Zuordnung wie <c>key:0x20</c>
    /// (Leertaste) auf beiden Systemen dieselbe Taste meint. Tasten ohne Gegenstück: 0x1000 + Mac-Code.
    /// </summary>
    public static int VirtualKey(int code)
    {
        switch (code)
        {
            case 36 or 76: return 0x0D;
            case 48: return 0x09;
            case 49: return 0x20;
            case 51: return 0x08;
            case 53: return 0x1B;
            case 117: return 0x2E;
            case 114: return 0x2D;
            case 115: return 0x24;
            case 119: return 0x23;
            case 116: return 0x21;
            case 121: return 0x22;
            case 123: return 0x25;
            case 124: return 0x27;
            case 125: return 0x28;
            case 126: return 0x26;
        }
        if (Names.TryGetValue(code, out var n))
        {
            if (n.Length >= 2 && n[0] == 'F' && int.TryParse(n.AsSpan(1), out int f)) return 0x70 + f - 1;
            if (n.StartsWith("Ziffernblock ", StringComparison.Ordinal) && int.TryParse(n.AsSpan(13), out int d)) return 0x60 + d;
        }
        if (KeyLayout.CharFor(code) is { } c)
        {
            c = char.ToUpperInvariant(c);
            if (c is >= 'A' and <= 'Z' or >= '0' and <= '9') return c;
        }
        return 0x1000 + code;
    }

    /// <summary>
    /// Tastencode für macOS. Die Grundeinstellung „Leertaste“ ist mit dem Windows-Code 0x20 gespeichert – auf dem Mac
    /// wäre das die Taste U. Eingelernte Tasten tragen bereits den Mac-Code.
    /// </summary>
    public static int MacKeyCode(MouseScan.Core.Settings.SwitchSettings s) =>
        s.VirtualKey == 0x20 && s.DisplayName == "Leertaste" ? 49 : s.VirtualKey;

    /// <summary>Ein Ereignis von außen (z. B. aus einem anderen Programm über die Fernsteuerung).</summary>
    public void External(bool down)
    {
        if (down == RawDown) return;
        RawDown = down;
        Switch?.Invoke(down, _clock());
    }

    private static int ButtonNumber(MouseButtonKind b) => b switch
    {
        MouseButtonKind.Right => 1,
        MouseButtonKind.Middle => 2,
        MouseButtonKind.X1 => 3,
        MouseButtonKind.X2 => 4,
        _ => -1,   // die linke Maustaste bleibt frei
    };

    private static MouseButtonKind ButtonKind(int number) => number switch
    {
        1 => MouseButtonKind.Right,
        2 => MouseButtonKind.Middle,
        3 => MouseButtonKind.X1,
        _ => MouseButtonKind.X2,
    };

    public static string MouseName(MouseButtonKind b) => b switch
    {
        MouseButtonKind.Right => "Rechte Maustaste",
        MouseButtonKind.Middle => "Mittlere Maustaste",
        MouseButtonKind.X1 => "Maustaste 4 (Zurück)",
        MouseButtonKind.X2 => "Maustaste 5 (Vor)",
        _ => "Maustaste",
    };

    private static readonly Dictionary<int, string> Names = new()
    {
        [36] = "Eingabetaste", [48] = "Tab", [49] = "Leertaste", [51] = "Rückschritt", [53] = "Esc", [76] = "Enter (Ziffernblock)",
        [117] = "Entfernen", [115] = "Pos1", [119] = "Ende", [116] = "Bild auf", [121] = "Bild ab",
        [123] = "Pfeil links", [124] = "Pfeil rechts", [125] = "Pfeil runter", [126] = "Pfeil hoch",
        [122] = "F1", [120] = "F2", [99] = "F3", [118] = "F4", [96] = "F5", [97] = "F6", [98] = "F7", [100] = "F8",
        [101] = "F9", [109] = "F10", [103] = "F11", [111] = "F12", [105] = "F13", [107] = "F14", [113] = "F15",
        [106] = "F16", [64] = "F17", [79] = "F18", [80] = "F19", [90] = "F20",
        [82] = "Ziffernblock 0", [83] = "Ziffernblock 1", [84] = "Ziffernblock 2", [85] = "Ziffernblock 3",
        [86] = "Ziffernblock 4", [87] = "Ziffernblock 5", [88] = "Ziffernblock 6", [89] = "Ziffernblock 7",
        [91] = "Ziffernblock 8", [92] = "Ziffernblock 9",
    };

    public static string KeyName(int code) =>
        Names.TryGetValue(code, out var n) ? n
        : KeyLayout.CharFor(code) is { } c && !char.IsControl(c) ? $"Taste {char.ToUpperInvariant(c)}"
        : $"Taste {code}";

    /// <summary>Tasten, die beim Schreiben ständig gebraucht werden – als Taster nur mit Bedacht.</summary>
    public static bool IsCommonKey(int code) => code is 36 or 49 or 51 or 48;

    public void Dispose()
    {
        if (_runLoop != IntPtr.Zero) CF.CFRunLoopStop(_runLoop);
        if (_tap != IntPtr.Zero) CG.CGEventTapEnable(_tap, false);
        if (_self.IsAllocated) _self.Free();
    }
}
