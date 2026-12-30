using MouseScan.Core.Elements;
using MouseScan.Core.Scanning;
using MouseScan.Core.Settings;

namespace MouseScan.Core.Mouse;

public enum DesktopPhase
{
    Idle,
    /// <summary>Das Menü läuft.</summary>
    Menu,
    /// <summary>Linien-Scan: senkrechte Linie läuft, steht (Halten = zurück), waagerechte Linie läuft, steht.</summary>
    SweepX, FineX, SweepY, FineY,
    /// <summary>Das Ziel steht: Beide Linien stehen, der Mauszeiger steht am Punkt, der Taster ist frei.
    /// Der nächste Druck entscheidet, wie geklickt wird.</summary>
    Aimed,
    /// <summary>Klick-Auswahl am Ziel: Linksklick · Rechtsklick · … laufen.</summary>
    Choice,
    /// <summary>Wartet aufs Loslassen, danach startet die vorgemerkte Folgeaktion.</summary>
    WaitRelease,
}

/// <summary><see cref="Point"/>: nur eine Stelle wählen (wo gescrollt wird) – es wird nicht geklickt.
/// <see cref="Hover"/>: nur den Mauszeiger hinsetzen.</summary>
public enum ClickKind { Left, Double, Right, Drag, Point, Middle, Hover }
public enum ScrollDir { Down, Up }

/// <summary>Befehle an Windows und das Programm im Vordergrund – jeweils eine Tastenkombination.</summary>
public enum SystemAction
{
    Back, Escape, CloseWindow,
    Forward, Reload, NewTab, NextTab, CloseTab, Fullscreen,
    PlayPause, VolumeUp, VolumeDown, Mute, ZoomIn, ZoomOut,
    Enter, Tab, Copy, Paste, ShowDesktop,
}

public sealed class DesktopRootTag { public static readonly DesktopRootTag I = new(); }
public sealed class ClickChoiceTag { public static readonly ClickChoiceTag I = new(); }
public sealed record DesktopItemTag(string Id);

/// <summary>
/// Klick-Modus und Scroll-Modus. In beiden gilt dasselbe: kurz tippen macht das Wichtigste, Halten lässt die
/// übrige Auswahl laufen – Loslassen nimmt, was leuchtet.
///
/// Klick-Modus:  kurz tippen = klicken (Linien-Scan) · Halten: Scrollen · Schreiben · Seite zurück · Doppelklick · Rechtsklick · Mehr
/// Scroll-Modus: kurz tippen = ein Stück runter · Halten: Hoch · Klicken (zurück zum Klick-Modus) · Andere Stelle
///
/// Nur diese oberste Auswahl läuft beim Halten. Alles darunter (Mehr, Fenster, Programme) läuft von selbst –
/// Drücken nimmt, was leuchtet. So bleibt bei Listen Zeit zum Lesen, ohne dass der Taster gehalten werden muss.
///
/// Linien-Scan: Eine senkrechte Linie läuft von links nach rechts – Drücken hält sie genau dort an, wo sie steht.
/// Wer gedrückt hält, lässt sie langsam zurücklaufen (falls sie schon zu weit war); Loslassen übernimmt.
/// Dann läuft eine waagerechte Linie von oben nach unten – Drücken (und Loslassen) klickt.
///
/// Halten lässt auch die zweite Linie zurücklaufen – das Zielen ist an beiden Linien gleich.
///
/// Wann die Klickart gewählt wird, steht in den Einstellungen (<see cref="MouseSettings.ClickChoice"/>):
/// • vorher – im Menü (Doppelklick, Rechtsklick …); nach der zweiten Linie wird sofort geklickt.
/// • nach dem Zielen – nach der zweiten Linie steht das Ziel, der Mauszeiger bleibt dort. Der nächste Druck
///   entscheidet: kurz = Linksklick, gedrückt halten lässt Rechtsklick · Doppelklick · Ziehen … laufen,
///   Loslassen nimmt, was leuchtet.
///
/// Welche Einträge die Menüs zeigen und in welcher Reihenfolge, steht in den Einstellungen
/// (<see cref="MenuSettings"/>, Auswahl: <see cref="MenuCatalog"/>).
/// </summary>
public sealed class DesktopController
{
    private bool _down;
    private TimeSpan _now;
    private TimeSpan _phaseStart;
    private TimeSpan _fineStart;
    private double _coarse;
    /// <summary>Eine der Linien wurde fein eingestellt: Dann zieht der Magnet nur noch ganz knapp – jede Stelle bleibt
    /// erreichbar, auch direkt neben einem Knopf.</summary>
    private bool _fineUsed;
    private int _fineDir = -1;
    private Action<TimeSpan>? _afterRelease;
    private bool _quiet;
    private (int X, int Y)? _pointer;
    private (int X, int Y) _choicePoint;
    private ScreenElement? _choiceTarget;
    private IReadOnlyList<ScreenElement>? _targets;
    private AppSettings _settings = null!;

    public DesktopController(AppSettings settings)
    {
        Nav = new ScanNavigator(settings);
        Settings = settings;
        Nav.Changed += () => Changed?.Invoke();
        // Schließt das Menü von sich aus (durchgelaufen, ✕) → Ruhezustand.
        Nav.Closed += _ =>
        {
            if (!_quiet && Phase is DesktopPhase.Menu or DesktopPhase.Choice) ToIdle();
        };
    }

    public AppSettings Settings
    {
        get => _settings;
        set { _settings = value; Nav.Settings = value; }
    }

    public ScanNavigator Nav { get; }
    public DesktopPhase Phase { get; private set; } = DesktopPhase.Idle;
    public ClickKind PendingClick { get; private set; } = ClickKind.Left;
    public (int X, int Y)? DragFrom { get; private set; }
    public TimeSpan PressStartedAt { get; private set; }
    public int Width { get; private set; } = 1920;
    public int Height { get; private set; } = 1080;
    public double LineX { get; private set; }
    public double LineY { get; private set; }
    public double? FixedX { get; private set; }

    /// <summary>Scroll-Modus: kurz tippen scrollt runter, bis „Klicken“ gewählt wird.</summary>
    public bool ScrollMode { get; private set; }
    /// <summary>Die Stelle, an der gescrollt wird (wird auf dem Bildschirm markiert).</summary>
    public (int X, int Y) ScrollPoint { get; private set; }

    /// <summary>Die Bedienfläche, die gerade getroffen würde (Ziel-Magnet) – wird auf dem Bildschirm umrahmt.</summary>
    public ScreenElement? HoverTarget { get; private set; }

    /// <summary>Die gehaltene oberste Auswahl ist durchgelaufen: Die Markierung steht auf ✕ (weiter halten blendet aus).</summary>
    public bool RootRunEnded => Phase == DesktopPhase.Menu && Nav.Levels.Count == 1 && Nav.Current?.Parked == true;

    private bool HoldStyle => Settings.Timing.Style == InteractionStyle.Wortampel;
    private double ListFactor => Settings.Tempo.ListPercent / 100.0;

    /// <summary>Nach dem Zielen folgt die Klick-Auswahl – nur beim einfachen „Klicken“; wer im Menü schon
    /// Doppelklick, Rechtsklick oder Ziehen gewählt hat, hat sich bereits entschieden.</summary>
    public bool ChoiceAhead => Settings.Mouse.ClickChoice && PendingClick == ClickKind.Left;

    /// <summary>Liefert die Programme als Scan-Felder – von der App gesetzt.</summary>
    public Func<IReadOnlyList<ScanItem>>? ProgramsProvider { get; set; }
    /// <summary>Liefert die offenen Fenster als Scan-Felder – von der App gesetzt.</summary>
    public Func<IReadOnlyList<ScanItem>>? WindowsProvider { get; set; }
    /// <summary>Sinnvolle Scroll-Stelle beim Start des Scroll-Modus (Mitte des aktiven Fensters) – von der App gesetzt.</summary>
    public Func<(int X, int Y)?>? ScrollPointProvider { get; set; }

    /// <summary>Der Linien-Scan beginnt: Die App sammelt im Hintergrund die Bedienflächen für den Ziel-Magneten.</summary>
    public event Action? TargetsRequested;
    public event Action<ClickKind, int, int, ScreenElement?>? Click;
    /// <summary>Den Mauszeiger an die Stelle (x, y) setzen, ohne zu klicken (Hover).</summary>
    public event Action<int, int>? PointerMove;
    public event Action<int, int, int, int>? Drag;
    /// <summary>Ein Scroll-Schritt an der Stelle (x, y).</summary>
    public event Action<ScrollDir, int, int>? Scroll;
    public event Action<SystemAction>? System;
    public event Action? SwitchToKeyboardRequested;
    /// <summary>Mouse Scan ausblenden.</summary>
    public event Action? SleepRequested;
    /// <summary>Die Einrichtung öffnen (läuft komplett über den Taster).</summary>
    public event Action? SetupRequested;
    /// <summary>Eine Einstellung wurde über das Menü geändert (z. B. Töne) – die App speichert sie.</summary>
    public event Action? SettingsChanged;
    public event Action<FeedbackKind>? Feedback;
    public event Action? Changed;

    public void SetBounds(int width, int height)
    {
        Width = Math.Max(1, width);
        Height = Math.Max(1, height);
    }

    /// <summary>Erkannte Bedienflächen für den Ziel-Magneten (null/leer = keiner).</summary>
    public void SetTargets(IReadOnlyList<ScreenElement>? targets)
    {
        _targets = targets;
        UpdateHover();
    }

    /// <summary>Zurück in den Klick-Modus, nichts läuft (Moduswechsel, Pause, neue Einstellungen).</summary>
    public void Reset()
    {
        ScrollMode = false;
        ToIdle();
    }

    // ------------------------------------------------------------------ Taster

    public void OnDown(TimeSpan now)
    {
        _now = now;
        _down = true;
        switch (Phase)
        {
            case DesktopPhase.Idle:
                Phase = DesktopPhase.Menu;
                PressStartedAt = now;
                // Halten & Loslassen: Das erste Feld bleibt nur kurz – wer kurz tippt, klickt (bzw. scrollt runter).
                Nav.Open(RootItems(), now, held: true, DesktopRootTag.I,
                    firstStepMs: HoldStyle ? Settings.Timing.TapMaxMs : null, holdRootOnly: true,
                    stepFactor: Settings.Tempo.MenuPercent / 100.0);
                break;
            case DesktopPhase.Menu:
            case DesktopPhase.Choice:
                Nav.OnDown(now);
                break;
            case DesktopPhase.SweepX:
            {
                // Die Linie bleibt genau dort stehen, wo sie beim Drücken zu sehen war – der Bildschirm zeigt sie um
                // die Anzeigeverzögerung später (kein Reaktionsausgleich, nur das).
                PressStartedAt = now;
                var (pos, dir) = SweepAt(Seen(now), Width) ?? (LineX, 1);
                _coarse = LineX = pos;
                _fineDir = -dir;
                Phase = DesktopPhase.FineX;
                _fineStart = now + TimeSpan.FromMilliseconds(Settings.Timing.TapMaxMs);
                Feedback?.Invoke(FeedbackKind.Select);
                Changed?.Invoke();
                break;
            }
            case DesktopPhase.SweepY:
            {
                PressStartedAt = now;
                var (pos, dir) = SweepAt(Seen(now), Height) ?? (LineY, 1);
                _coarse = LineY = pos;
                _fineDir = -dir;
                Feedback?.Invoke(FeedbackKind.Select);
                Phase = DesktopPhase.FineY;
                _fineStart = now + TimeSpan.FromMilliseconds(Settings.Timing.TapMaxMs);
                UpdateHover();
                MovePointer();
                Changed?.Invoke();
                break;
            }
            case DesktopPhase.Aimed:
                // Das Ziel steht schon – dieser Druck wählt nur noch, wie geklickt wird.
                PressStartedAt = now;
                OpenChoice(now, held: true);
                break;
        }
    }

    public void OnUp(TimeSpan now)
    {
        _now = now;
        _down = false;
        switch (Phase)
        {
            case DesktopPhase.Menu:
            case DesktopPhase.Choice:
                Nav.OnUp(now);
                break;
            case DesktopPhase.FineX:
                if (LongHold(now)) { Cancel(); break; }
                if (now > _fineStart) _fineUsed = true;
                FixedX = LineX;
                Phase = DesktopPhase.SweepY;
                _phaseStart = now;
                LineY = 0;
                UpdateHover();
                MovePointer();
                Changed?.Invoke();
                break;
            case DesktopPhase.FineY:
                if (LongHold(now)) { Cancel(); break; }
                if (now > _fineStart) _fineUsed = true;
                UpdateHover();
                if (ChoiceAhead) Aim(now);
                else ExecuteAt(FixedX ?? 0, LineY);
                break;
            case DesktopPhase.WaitRelease:
                var next = _afterRelease;
                _afterRelease = null;
                if (next != null) next(now); else ToIdle();
                break;
        }
    }

    public void Tick(TimeSpan now)
    {
        _now = now;
        switch (Phase)
        {
            case DesktopPhase.Menu:
            case DesktopPhase.Choice:
                Nav.Tick(now);
                break;
            case DesktopPhase.SweepX:
            {
                var x = SweepAt(now, Width);
                if (x == null) { Cancel(); return; }
                LineX = x.Value.Pos;
                break;
            }
            case DesktopPhase.SweepY:
            {
                var y = SweepAt(now, Height);
                if (y == null) { Cancel(); return; }
                LineY = y.Value.Pos;
                UpdateHover();
                MovePointer();
                break;
            }
            case DesktopPhase.FineX:
                LineX = FinePos(now, Width);
                break;
            case DesktopPhase.FineY:
                LineY = FinePos(now, Height);
                UpdateHover();
                MovePointer();
                break;
            case DesktopPhase.Aimed:
                // Niemand drückt mehr: Der Zeiger bleibt, wo er ist, es wird nicht geklickt.
                if ((now - _phaseStart).TotalSeconds >= Settings.Mouse.AimWaitSeconds) Cancel();
                break;
        }
    }

    // ------------------------------------------------------------------ Menüs

    /// <summary>Oberste Ebene des aktuellen Modus. Das erste Feld ist „Feld 0“ (= kurz tippen).</summary>
    public IReadOnlyList<ScanItem> RootItems() => ScrollMode ? ScrollItems() : ClickItems();

    /// <summary>Klick-Modus: „Klicken“ ist immer Feld 0 (= kurz tippen), „Mehr …“ steht immer am Ende. Dazwischen
    /// stehen die Einträge so, wie sie eingestellt sind (Standard: nach Häufigkeit beim Surfen geordnet).</summary>
    private IReadOnlyList<ScanItem> ClickItems()
    {
        var list = new List<ScanItem> { ClickType(ClickKind.Left, "Klicken", "klick") };
        foreach (var id in Settings.Menus.Main)
            if (Build(id, root: true) is { } item) list.Add(item);
        if (Settings.Menus.More.Count > 0)
            list.Add(new ScanItem { Label = "Mehr …", Speak = "mehr", Tag = new DesktopItemTag("more"), ChildStepFactor = ListFactor, Children = MoreItems });
        return list;
    }

    /// <summary>
    /// Scroll-Modus: Runter ist Feld 0 (kurz tippen), damit sich beim Lesen einfach weitertippen lässt.
    /// „Nur Tippen“: Die Markierung bleibt nach einem Schritt auf Runter/Hoch stehen – erneutes Drücken wiederholt.
    /// </summary>
    private IReadOnlyList<ScanItem> ScrollItems() => new List<ScanItem>
    {
        new() { Label = "▼ Runter", Speak = "runter", Tag = new DesktopItemTag("down"), Repeat = !HoldStyle, Execute = () => DoScroll(ScrollDir.Down) },
        new() { Label = "▲ Hoch", Speak = "hoch", Tag = new DesktopItemTag("up"), Repeat = !HoldStyle, Execute = () => DoScroll(ScrollDir.Up) },
        new() { Label = "🖱 Klicken", Speak = "zurück zum Klicken", Tag = new DesktopItemTag("click"), Execute = () => Then(_ => Reset()) },
        ClickType(ClickKind.Point, "✥ Andere Stelle", "point", "andere Stelle wählen"),
    };

    private IReadOnlyList<ScanItem> MoreItems()
    {
        var list = new List<ScanItem>();
        foreach (var id in Settings.Menus.More)
            if (Build(id, root: false) is { } item) list.Add(item);
        return list;
    }

    /// <summary>Ein Menüfeld aus dem Katalog bauen.</summary>
    /// <param name="root">Das Feld steht in der Hauptauswahl (läuft beim Halten) – sonst unter „Mehr …“.</param>
    private ScanItem? Build(string id, bool root)
    {
        if (MenuCatalog.Action(id) is not { } e) return null;
        var tag = new DesktopItemTag(e.Id);
        if (e.Click is { } kind) return ClickType(kind, e.Label, e.Id, e.Speak);
        if (e.System is { } action)
        {
            if (!e.Repeat) return Sys(action, e.Label, e.Speak, e.Id);
            // Lauter, Größer, nächster Tab …: Die Markierung bleibt danach auf dem Feld – noch einmal drücken wiederholt,
            // unter „Mehr …“ wiederholt auch Halten. In der gehaltenen Hauptauswahl gilt wie überall: Loslassen nimmt einmal.
            return new ScanItem
            {
                Label = e.Label, Speak = e.Speak, Tag = tag, Repeat = !root || !HoldStyle,
                Execute = () => System?.Invoke(action),
            };
        }
        return e.Id switch
        {
            "scroll" => new ScanItem { Label = e.Label, Speak = e.Speak, Tag = tag, Execute = () => Then(_ => EnterScrollMode()) },
            "keyboard" => new ScanItem { Label = e.Label, Speak = e.Speak, Tag = tag, Execute = () => Then(_ => { ToIdle(); SwitchToKeyboardRequested?.Invoke(); }) },
            "windows" => new ScanItem { Label = e.Label, Speak = e.Speak, Tag = tag, ChildStepFactor = ListFactor, Children = () => WindowsProvider?.Invoke() ?? Array.Empty<ScanItem>() },
            "programs" => new ScanItem { Label = e.Label, Speak = e.Speak, Tag = tag, ChildStepFactor = ListFactor, Children = () => ProgramsProvider?.Invoke() ?? Array.Empty<ScanItem>() },
            "sleep" => new ScanItem { Label = e.Label, Speak = e.Speak, Tag = tag, Execute = () => Then(_ => { ToIdle(); SleepRequested?.Invoke(); }) },
            MenuCatalog.Setup => new ScanItem { Label = e.Label, Speak = e.Speak, Tag = tag, Execute = () => Then(_ => { ToIdle(); SetupRequested?.Invoke(); }) },
            MenuCatalog.Sounds => new ScanItem
            {
                Label = Settings.Feedback.Sounds ? "♪ Töne ausschalten" : "♪ Töne einschalten",
                Speak = Settings.Feedback.Sounds ? "Töne ausschalten" : "Töne einschalten", Tag = tag,
                Execute = () => Then(_ =>
                {
                    ToIdle();
                    Settings.Feedback.Sounds = !Settings.Feedback.Sounds;
                    SettingsChanged?.Invoke();
                    if (Settings.Feedback.Sounds) Feedback?.Invoke(FeedbackKind.Select);   // gleich zu hören: so klingt es
                }),
            },
            _ => null,
        };
    }

    private ScanItem ClickType(ClickKind k, string label, string id, string? speak = null) => new()
    {
        Label = label, Speak = speak ?? label, Tag = new DesktopItemTag(id),
        Execute = () => { PendingClick = k; DragFrom = null; Then(StartLineScan); },
    };

    private ScanItem Sys(SystemAction a, string label, string speak, string id) => new()
    {
        Label = label, Speak = speak, Tag = new DesktopItemTag(id),
        Execute = () => Then(_ => { ToIdle(); System?.Invoke(a); }),
    };

    /// <summary>Folgeaktion – bei gedrücktem Taster erst nach dem Loslassen.</summary>
    private void Then(Action<TimeSpan> next)
    {
        CloseNavQuietly();
        if (_down)
        {
            _afterRelease = next;
            Phase = DesktopPhase.WaitRelease;
            Changed?.Invoke();
        }
        else next(_now);
    }

    // ------------------------------------------------------------------ Scrollen

    private void EnterScrollMode()
    {
        ToIdle();
        ScrollMode = true;
        ScrollPoint = ClampPoint(ScrollPointProvider?.Invoke() ?? (Width / 2, Height / 2));
        Changed?.Invoke();
    }

    private void DoScroll(ScrollDir dir) => Scroll?.Invoke(dir, ScrollPoint.X, ScrollPoint.Y);

    private (int X, int Y) ClampPoint((int X, int Y) p) =>
        (Math.Clamp(p.X, 0, Width - 1), Math.Clamp(p.Y, 0, Height - 1));

    // ------------------------------------------------------------------ Linien-Scan

    private void StartLineScan(TimeSpan now)
    {
        CloseNavQuietly();
        Phase = DesktopPhase.SweepX;
        _phaseStart = now;
        FixedX = null;
        LineX = LineY = 0;
        _fineUsed = false;
        HoverTarget = null;
        _pointer = null;
        _targets = null;
        if (UseMagnet) TargetsRequested?.Invoke();
        Changed?.Invoke();
    }

    /// <summary>Beim Wählen der Scroll-Stelle zieht nichts an – dort zählt der Punkt selbst.</summary>
    private bool UseMagnet => Settings.Mouse.TargetMagnet && PendingClick != ClickKind.Point;

    /// <summary>Umkreis des Magneten – nach der Feineinstellung (oder während sie läuft) nur noch ganz knapp.</summary>
    private double MagnetRadius
    {
        get
        {
            bool fine = _fineUsed || (Phase == DesktopPhase.FineY && _now > _fineStart);
            return fine ? Math.Min(Settings.Mouse.MagnetRadiusPx, TargetSnap.PreciseRadius) : Settings.Mouse.MagnetRadiusPx;
        }
    }

    // ------------------------------------------------------------------ Klick-Auswahl

    /// <summary>Die Stelle, an der die Klick-Auswahl wirkt.</summary>
    public (int X, int Y) ChoicePoint => _choicePoint;

    /// <summary>
    /// Die zweite Linie ist losgelassen: Das Ziel steht fest, der Mauszeiger bleibt dort (Hover).
    /// „Halten &amp; Loslassen“: Jetzt ist der Taster frei – der nächste Druck öffnet die Auswahl.
    /// „Nur Tippen“: Die Auswahl läuft sofort von selbst, Drücken nimmt.
    /// </summary>
    private void Aim(TimeSpan now)
    {
        UpdateHover();
        _choiceTarget = HoverTarget;
        _choicePoint = TargetSnap.ClickPoint(_choiceTarget, FixedX ?? 0, LineY);
        MovePointer();
        if (!HoldStyle) { OpenChoice(now, held: false); return; }
        Phase = DesktopPhase.Aimed;
        _phaseStart = now;
        Changed?.Invoke();
    }

    /// <summary>
    /// Die Auswahl am Ziel. Gehalten läuft sie, solange gedrückt wird; „Linksklick“ bleibt dabei eine volle
    /// Feldlänge stehen – kurz tippen und ruhiges Loslassen bedeuten beide dasselbe.
    /// </summary>
    private void OpenChoice(TimeSpan now, bool held)
    {
        Phase = DesktopPhase.Choice;
        double factor = Settings.Tempo.ChoicePercent / 100.0;
        int first = Math.Max(Settings.Timing.TapMaxMs, (int)((Settings.Timing.StepMs + Settings.Timing.FirstItemExtraMs) * factor));
        Nav.Open(ChoiceItems(), now, held, ClickChoiceTag.I, firstStepMs: first, stepFactor: factor);
    }

    /// <summary>„Linksklick“ ist immer das erste Feld; danach die eingestellten Einträge. Das Schlussfeld ✕ klickt nicht.</summary>
    public IReadOnlyList<ScanItem> ChoiceItems()
    {
        var list = new List<ScanItem> { ChoiceItem("left", "Linksklick", "Linksklick", () => FinishChoice(ClickKind.Left)) };
        foreach (var id in Settings.Menus.Choice)
        {
            if (MenuCatalog.Click(id) is not { } e) continue;
            list.Add(e.Click switch
            {
                ClickKind.Drag => ChoiceItem(e.Id, e.Label, e.Speak, () =>
                {
                    PendingClick = ClickKind.Drag;
                    DragFrom = _choicePoint;
                    Then(StartLineScan);
                }),
                { } kind => ChoiceItem(e.Id, e.Label, e.Speak, () => FinishChoice(kind)),
                // Neu zielen: Die senkrechte Linie bleibt, die waagerechte läuft noch einmal.
                _ => ChoiceItem(e.Id, e.Label, e.Speak, () => Then(t =>
                {
                    Phase = DesktopPhase.SweepY;
                    _phaseStart = t;
                    LineY = 0;
                    UpdateHover();
                    MovePointer();
                    Changed?.Invoke();
                })),
            });
        }
        return list;
    }

    private static ScanItem ChoiceItem(string id, string label, string speak, Action execute) =>
        new() { Label = label, Speak = speak, Tag = new DesktopItemTag(id), Execute = execute };

    /// <summary>Geklickt wird erst, wenn der Taster wieder frei ist („Nur Tippen“: Drücken nimmt, Loslassen klickt).</summary>
    private void FinishChoice(ClickKind kind) => Then(_ =>
    {
        var (x, y) = _choicePoint;
        var target = _choiceTarget;
        ToIdle();
        if (kind == ClickKind.Hover) PointerMove?.Invoke(x, y);
        else Click?.Invoke(kind, x, y, target);
    });

    /// <summary>
    /// Hover: Der Mauszeiger läuft mit der zweiten Linie mit. Webseiten und Programme reagieren darauf wie auf eine
    /// echte Maus (Vorschaubilder, aufklappende Menüs, Bedienleisten von Videos) – und man sieht, was getroffen wird.
    /// </summary>
    private void MovePointer()
    {
        if (!Settings.Mouse.HoverFollow || PendingClick == ClickKind.Point || FixedX is not { } fx) return;
        var p = TargetSnap.ClickPoint(HoverTarget, fx, LineY);
        if (p == _pointer) return;
        _pointer = p;
        PointerMove?.Invoke(p.X, p.Y);
    }

    private void ExecuteAt(double px, double py)
    {
        var target = UseMagnet ? TargetSnap.Find(_targets, px, py, MagnetRadius) : null;
        var (x, y) = TargetSnap.ClickPoint(target, px, py);

        if (PendingClick == ClickKind.Point)
        {
            ToIdle();
            ScrollPoint = ClampPoint((x, y));
            Feedback?.Invoke(FeedbackKind.Select);
            Changed?.Invoke();
            return;
        }
        if (PendingClick == ClickKind.Drag && DragFrom == null)
        {
            // Ziehen: erster Punkt = Start, dann läuft die Linie noch einmal für das Ziel.
            DragFrom = (x, y);
            Feedback?.Invoke(FeedbackKind.Select);
            StartLineScan(_now);
            return;
        }
        var kind = PendingClick;
        var from = DragFrom;
        ToIdle();
        Feedback?.Invoke(FeedbackKind.Select);
        if (kind == ClickKind.Drag && from is { } f) Drag?.Invoke(f.X, f.Y, x, y);
        else if (kind == ClickKind.Hover) PointerMove?.Invoke(x, y);
        else Click?.Invoke(kind, x, y, target);
    }

    private void UpdateHover()
    {
        ScreenElement? t = null;
        if (UseMagnet && FixedX is { } fx && Phase is DesktopPhase.SweepY or DesktopPhase.FineY or DesktopPhase.Aimed or DesktopPhase.Choice)
            t = TargetSnap.Find(_targets, fx, LineY, MagnetRadius);
        if (ReferenceEquals(t, HoverTarget)) return;
        HoverTarget = t;
        Changed?.Invoke();
    }

    /// <summary>Sehr langes Halten bei stehender Linie = abbrechen (statt zwangsläufig zu klicken).</summary>
    private bool LongHold(TimeSpan now) => (now - PressStartedAt).TotalMilliseconds >= Settings.Timing.CancelHoldMs;

    /// <summary>Für die Anzeige: Loslassen würde jetzt abbrechen.</summary>
    public bool FineCancels(TimeSpan now) => Phase is DesktopPhase.FineX or DesktopPhase.FineY && LongHold(now);

    /// <summary>Linienposition und Laufrichtung (+1 vorwärts, −1 rückwärts): hin und zurück (kein Sprung an den
    /// Anfang – man sieht die Linie kommen), null nach den Durchläufen.</summary>
    /// <summary>
    /// Was beim Drücken zu sehen war: der Stand von vor der Anzeigeverzögerung (nicht vor dem Start der Linie).
    /// Folgt dem Reaktionsausgleich, aber höchstens die Anzeigeverzögerung – die Linie springt nie weiter zurück.
    /// </summary>
    private TimeSpan Seen(TimeSpan now)
    {
        int lag = Math.Clamp(Settings.Timing.ReactionGraceMs, 0, TimingSettings.DisplayLagMs);
        var t = now - TimeSpan.FromMilliseconds(lag);
        return t < _phaseStart ? _phaseStart : t;
    }

    private (double Pos, int Dir)? SweepAt(TimeSpan t, double length)
    {
        double e = Math.Max(0, (t - _phaseStart).TotalMilliseconds - Settings.Timing.FirstItemExtraMs);
        double d = e * length / (Settings.Mouse.SweepSeconds * 1000.0);
        int loops = Math.Clamp(Settings.Timing.Loops, 1, 2);     // ein „Durchlauf“ = hin und zurück
        if (d >= 2 * length * loops) return null;
        double u = d % (2 * length);
        return u <= length ? (Math.Min(length - 1, u), 1) : (Math.Min(length - 1, 2 * length - u), -1);
    }

    /// <summary>
    /// Stehende Linie: Ein kurzer Druck lässt sie, wo sie ist. Wer länger hält, lässt sie langsam dorthin
    /// zurücklaufen, wo sie herkam – so lässt sich ein zu spätes Drücken ausgleichen.
    /// </summary>
    private double FinePos(TimeSpan now, double length)
    {
        double e = (now - _fineStart).TotalMilliseconds;
        if (e <= 0) return _coarse;
        double speed = length / (Settings.Mouse.SweepSeconds * 1000.0) * Settings.Mouse.FineSpeedFactor;
        return Math.Clamp(_coarse + _fineDir * e * speed, 0, length - 1);
    }

    private void Cancel()
    {
        Feedback?.Invoke(FeedbackKind.Cancel);
        if (_down)
        {
            CloseNavQuietly();
            _afterRelease = null;
            HoverTarget = null;
            FixedX = null;
            Phase = DesktopPhase.WaitRelease;
            Changed?.Invoke();
        }
        else ToIdle();
    }

    private void CloseNavQuietly()
    {
        _quiet = true;
        try { Nav.Close(); }
        finally { _quiet = false; }
    }

    /// <summary>Nichts läuft mehr; der Modus (Klicken/Scrollen) bleibt.</summary>
    private void ToIdle()
    {
        CloseNavQuietly();
        Phase = DesktopPhase.Idle;
        FixedX = null;
        HoverTarget = null;
        PendingClick = ClickKind.Left;
        DragFrom = null;
        _afterRelease = null;
        Changed?.Invoke();
    }
}
