using MouseScan.Core.Input;
using MouseScan.Core.Keyboard;
using MouseScan.Core.Mouse;
using MouseScan.Core.Scanning;
using MouseScan.Core.Settings;

namespace MouseScan.Core;

/// <summary><see cref="Sleep"/>: Mouse Scan ist ausgeblendet – der nächste Tasterdruck blendet es wieder ein.</summary>
public enum AppMode { Desktop, Keyboard, Sleep }

/// <summary>
/// Verteilt die Taster-Flanken an den aktiven Modus und regelt Moduswechsel und das Ausblenden.
/// Wechselt der Modus, während der Taster gehalten wird, wird das folgende Loslassen verschluckt,
/// damit es im neuen Modus nicht versehentlich etwas auslöst.
///
/// Ausblenden: Taster halten, bis nichts mehr läuft (die Markierung steht auf ✕), und dann noch
/// <see cref="TimingSettings.HideHoldMs"/> weiter halten. „Nur Tippen“: aus dem Ruhezustand so lange halten.
/// Eingeblendet wird mit dem nächsten Drücken.
/// Ist ein bisheriges Steuerprogramm eingetragen (<see cref="GeneralSettings.FallbackProgram"/>), führt dieselbe Geste
/// dorthin zurück statt auszublenden – eine Geste, eine Bedeutung.
/// </summary>
public sealed class AppController
{
    private bool _down;
    private TimeSpan _downAt;
    private bool _swallowUp;
    private bool _pressFromIdle;
    private TimeSpan? _hideFrom;
    private AppMode _beforeSleep = AppMode.Desktop;

    public AppController(KeyboardController keyboard, DesktopController desktop, AppSettings settings)
    {
        Keyboard = keyboard;
        Desktop = desktop;
        Settings = settings;
        Mode = settings.General.StartMode == StartMode.Keyboard ? AppMode.Keyboard : AppMode.Desktop;

        Keyboard.SwitchToMouseRequested += () => SetMode(AppMode.Desktop);
        Keyboard.SleepRequested += () => SetMode(AppMode.Sleep);
        Desktop.SwitchToKeyboardRequested += () => SetMode(AppMode.Keyboard);
        Desktop.SleepRequested += () => SetMode(AppMode.Sleep);
    }

    public KeyboardController Keyboard { get; }
    public DesktopController Desktop { get; }
    public AppSettings Settings { get; set; }
    public AppMode Mode { get; private set; }
    public bool IsDown => _down;

    public event Action<AppMode>? ModeChanged;
    public event Action<FeedbackKind>? Feedback;
    /// <summary>Lange gehalten: zum bisherigen Steuerprogramm wechseln.</summary>
    public event Action? FallbackRequested;

    public void SetMode(AppMode mode)
    {
        if (mode == Mode) return;
        if (mode == AppMode.Sleep) _beforeSleep = Mode;
        Mode = mode;
        _hideFrom = null;
        _pressFromIdle = false;
        if (_down) _swallowUp = true;
        if (mode == AppMode.Keyboard) Keyboard.Reset(); else Keyboard.Abort();
        Desktop.Reset();
        ModeChanged?.Invoke(mode);
    }

    /// <summary>Wieder einblenden: zurück in den Modus, der vor dem Ausblenden aktiv war.</summary>
    public void Wake()
    {
        if (Mode != AppMode.Sleep) return;
        Feedback?.Invoke(FeedbackKind.Wake);
        SetMode(_beforeSleep == AppMode.Sleep ? AppMode.Desktop : _beforeSleep);
    }

    /// <summary>Tasterzustand abgleichen, ohne Flanke (z. B. nach einer Pause). Ist er gedrückt, wird das Loslassen verschluckt.</summary>
    public void SyncSwitch(bool down, TimeSpan now)
    {
        _down = down;
        _downAt = now;
        _swallowUp = down;
        _pressFromIdle = false;
        _hideFrom = null;
    }

    /// <param name="paused">In der Pause bewirkt der Taster nichts.</param>
    public void OnEdge(SwitchEdge edge, TimeSpan now, bool paused = false)
    {
        _down = edge == SwitchEdge.Down;
        if (_down)
        {
            _downAt = now;
            _hideFrom = null;
            // Die Halte-Geste „ausblenden“ gilt nur für einen Druck, der im Ruhezustand begonnen hat.
            _pressFromIdle = !paused && ActiveIdle;
            // Ein neuer Druck: ein noch offenes „Loslassen verschlucken“ ist veraltet (verlorene Flanke).
            _swallowUp = false;
        }
        else if (_swallowUp)
        {
            _swallowUp = false;
            return;
        }

        if (paused) return;

        if (Mode == AppMode.Sleep)
        {
            if (_down) Wake();      // das Loslassen danach wird verschluckt
            return;
        }

        if (Mode == AppMode.Keyboard)
        {
            if (_down) Keyboard.OnDown(now); else Keyboard.OnUp(now);
        }
        else
        {
            if (_down) Desktop.OnDown(now); else Desktop.OnUp(now);
        }
    }

    /// <summary>Zwei-Taster-Scan: Markierung ein Feld weiter (in der Liste, die gerade läuft).</summary>
    public bool Next(TimeSpan now, bool paused = false)
    {
        if (paused) return false;
        var nav = Mode switch { AppMode.Keyboard => Keyboard.Nav, AppMode.Desktop => Desktop.Nav, _ => null };
        return nav != null && nav.Advance(now);
    }

    public void Tick(TimeSpan now, bool paused = false)
    {
        if (paused) return;

        switch (Mode)
        {
            case AppMode.Keyboard:
                Keyboard.Tick(now);
                break;
            case AppMode.Desktop:
                Desktop.Tick(now);
                break;
        }

        if (HideCountsFrom(now) is { } from && (now - from).TotalMilliseconds >= LongHoldMs)
        {
            Feedback?.Invoke(FeedbackKind.Wake);
            if (!Settings.General.HasFallback) { SetMode(AppMode.Sleep); return; }
            // Zurück in den Ruhezustand: Lässt sich das Programm nicht starten, geht es hier normal weiter.
            _pressFromIdle = false;
            _hideFrom = null;
            _swallowUp = true;
            if (Mode == AppMode.Keyboard) Keyboard.Reset(); else Desktop.Reset();
            FallbackRequested?.Invoke();
        }
    }

    /// <summary>Haltezeit der Geste: Wechsel zum bisherigen Programm oder Ausblenden (0 = aus).</summary>
    private int LongHoldMs => Settings.General.HasFallback ? Settings.General.FallbackHoldMs : Settings.Timing.HideHoldMs;

    /// <summary>
    /// Ab wann die Haltezeit fürs Ausblenden zählt – null, solange die Geste nicht läuft.
    /// „Halten &amp; Loslassen“: Halten ist Teil der Bedienung, deshalb erst, wenn der Durchlauf zu Ende ist
    /// (die Markierung steht auf ✕). „Nur Tippen“: ab dem Drücken.
    /// </summary>
    private TimeSpan? HideCountsFrom(TimeSpan now)
    {
        if (!_down || !_pressFromIdle || LongHoldMs <= 0 || Mode == AppMode.Sleep) return null;
        if (!HoldLike) return _downAt;
        if (!ActiveRootRunEnded) return _hideFrom = null;
        return _hideFrom ??= now;
    }

    /// <summary>Halten gehört zur Bedienung: „Halten &amp; Loslassen“ – und immer beim Morsen (lang = Strich, Befehle).</summary>
    private bool HoldLike =>
        Settings.Timing.Style == InteractionStyle.Wortampel || (Mode == AppMode.Keyboard && Keyboard.IsMorse);

    private bool ActiveIdle => Mode switch
    {
        AppMode.Keyboard => Keyboard.Idle,
        AppMode.Desktop => Desktop.Phase == DesktopPhase.Idle,
        _ => false,
    };

    private bool ActiveRootRunEnded => Mode switch
    {
        AppMode.Keyboard => Keyboard.RootRunEnded,
        AppMode.Desktop => Desktop.RootRunEnded,
        _ => false,
    };

    /// <summary>Fortschritt der Geste „weiter halten = ausblenden“ für die Anzeige (0 = läuft nicht).</summary>
    public double HideProgress(TimeSpan now)
    {
        if (HideCountsFrom(now) is not { } from) return 0;
        double elapsed = (now - from).TotalMilliseconds;
        // „Nur Tippen“: den Balken erst nach einem Moment zeigen – ein normaler Druck soll ihn nicht aufblitzen lassen.
        double start = HoldLike ? 0 : Math.Min(600, LongHoldMs / 3.0);
        return elapsed <= start ? 0 : Math.Clamp((elapsed - start) / Math.Max(1, LongHoldMs - start), 0, 1);
    }
}
