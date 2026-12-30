using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using MouseScan.App.Interop;
using MouseScan.App.Services;
using MouseScan.App.Views;
using MouseScan.Core;
using MouseScan.Core.Elements;
using MouseScan.Core.Input;
using MouseScan.Core.Keyboard;
using MouseScan.Core.Mouse;
using MouseScan.Core.Prediction;
using MouseScan.Core.Settings;
using Forms = System.Windows.Forms;

namespace MouseScan.App;

/// <summary>Verdrahtet Taster → Filter → Zustandsautomaten → Ausgabe und Oberfläche.</summary>
internal sealed partial class App : Application
{

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly SwitchFilter _filter = new();
    private readonly WordPredictor _predictor = new();
    private readonly ProgramCatalog _programs = new();
    private readonly WindowGuard _guard = new();
    private DateTime _lastGuardCheck = DateTime.MinValue;
    private DateTime _lastHookRefresh = DateTime.Now;
    private bool _wasElevated;
    private bool _contextPending;
    private AppSettings _settings = null!;
    private List<KeyboardLayout> _layouts = new();
    private AppController _ctl = null!;
    private SwitchInputHub _hub = null!;
    private FeedbackService _fb = null!;
    private PipeBridge? _pipe;
    private DockWindow _dock = null!;
    private AppBar _appBar = null!;
    private ScanOverlayWindow _overlay = null!;
    private Forms.NotifyIcon _tray = null!;
    private Forms.ToolStripMenuItem _pauseItem = null!;
    private Forms.ToolStripMenuItem _updateItem = null!;
    private DispatcherTimer _updateTimer = null!;
    private DispatcherTimer _timer = null!;
    private SettingsWindow? _settingsWin;
    private FirstRunWindow? _firstRunWin;
    private bool _userPaused;
    private DateTime _pausedAt;
    private bool _dirty = true;
    private DateTime _lastTopmost = DateTime.MinValue;
    private DateTime _lastWordsSave = DateTime.Now;
    // Ausblenden: Leiste und Linien verschwinden, der nächste Tasterdruck holt sie zurück.
    private bool _uiHidden;
    private DateTime _hideUiAt = DateTime.MaxValue;
    private IntPtr _fullscreenSeen;
    private bool _autoHidden;
    private int _noFullscreenChecks;
    private System.Drawing.Rectangle _screenPx;
    private double _scale = 1;           // DIP pro physischem Pixel
    private FocusInfo? _focus;
    private int _focusRequest;
    private AppMode _dockedFor = (AppMode)(-1);

    private TimeSpan Now => _clock.Elapsed;
    private bool Paused => _userPaused || _settingsWin != null || _firstRunWin != null;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        DispatcherUnhandledException += (_, ev) => { Log.Error("Unbehandelte Ausnahme", ev.Exception); ev.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, ev) => Log.Error("Unbehandelte Ausnahme (AppDomain)", ev.ExceptionObject as Exception);
        Log.Info($"Start Version {UpdateService.CurrentVersion}");

        _settings = AppSettings.Load(AppPaths.SettingsFile);
        _predictor.LoadBuiltIn();
        _predictor.LoadUserWords(AppPaths.UserWordsFile);
        _layouts = LayoutStore.LoadAll(AppPaths.LayoutsDir, out var layoutProblems);
        LayoutProblems = layoutProblems;
        foreach (var p in layoutProblems) Log.Info("Tastatur: " + p);

        var kb = new KeyboardController(_settings, LayoutStore.For(_layouts, _settings.Keyboard), _predictor) { Layers = _layouts };
        var desk = new DesktopController(_settings);
        _ctl = new AppController(kb, desk, _settings);
        _fb = new FeedbackService(_settings);
        ApplyFilterSettings();
        WireControllers(kb, desk);

        // Taster (in der Pause bewirkt er nichts)
        _filter.Edge += (edge, t) => _ctl.OnEdge(edge, t, Paused);
        _hub = new SwitchInputHub(_settings, Dispatcher, () => Now);
        _hub.RawSwitch += (down, at) => _filter.Raw(down, at);
        _hub.HotkeyPause += TogglePause;
        _hub.HotkeySettings += ShowSettings;
        _hub.Start();
        StartControllers();

        if (_settings.Switch.EnablePipe)
        {
            _pipe = new PipeBridge();
            _pipe.Command += line => Dispatcher.BeginInvoke(() => _ext.Handle("pipe", SignalProtocol.Parse(line), Now));
            _pipe.Start();
        }
        WatchLayouts();

        // Fenster
        _overlay = new ScanOverlayWindow();
        _dock = new DockWindow();
        _dock.ApplyTheme(Theme.For(_settings));
        _appBar = new AppBar(_dock);
        _dock.Show();
        _overlay.Show();
        PlaceWindows();
        SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.BeginInvoke(PlaceWindows);
        CreateTray();

        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
        _timer.Tick += (_, _) => OnTick();
        _timer.Start();

        _programs.Preload();
        if (!_settings.General.FirstRunDone) ShowFirstRun();
        else Autostart.Sync(_settings.General.Autostart);

        // Updates: kurz nach dem Start und danach alle sechs Stunden (der PC läuft oft tagelang durch).
        _ = CheckUpdatesAsync(interactive: false);
        _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromHours(6) };
        _updateTimer.Tick += (_, _) => _ = CheckUpdatesAsync(interactive: false);
        _updateTimer.Start();
    }

    private void WireControllers(KeyboardController kb, DesktopController desk)
    {
        kb.TypeText += t => { InputInjector.TypeText(t); RequestFocusInfo(); };
        kb.Command += c =>
        {
            InputInjector.Command(c);
            RequestFocusInfo();
            if (c == KeyCommand.Enter) _ = MaybeReturnToMouseAsync();
        };
        kb.Hotkey += c => { InputInjector.Hotkey(c); RequestFocusInfo(); };
        kb.OpenUrl += OpenUrl;
        kb.Changed += () => _dirty = true;
        kb.Nav.Feedback += _fb.Play;
        kb.Morse.Feedback += _fb.Play;
        kb.Nav.Announce += _fb.Speak;
        kb.Nav.Fault += ex => Log.Error("Auswahl (Schreiben)", ex);

        desk.Changed += () => _dirty = true;
        desk.Feedback += _fb.Play;
        desk.Nav.Feedback += _fb.Play;
        desk.Nav.Announce += _fb.Speak;
        desk.Nav.Fault += ex => Log.Error("Auswahl (Menü)", ex);
        // Erst nach der laufenden Taster-Verarbeitung öffnen – das Fenster pausiert die Bedienung.
        desk.SetupRequested += () => Dispatcher.BeginInvoke(() => ShowFirstRun(switchKnown: true));
        desk.SettingsChanged += SaveSettings;
        desk.TargetsRequested += () => _ = CollectTargetsAsync();
        desk.ProgramsProvider = _programs.Items;
        desk.WindowsProvider = WindowSwitcher.Items;
        desk.Click += (k, x, y, el) =>
        {
            InputInjector.Click(k, x + _screenPx.X, y + _screenPx.Y);
            Log.Info($"Klick {k} bei {x},{y}" + (el != null ? $" (Magnet: {el.Kind})" : ""));
            if (k is ClickKind.Left or ClickKind.Double) _ = MaybeOpenKeyboardAsync(x + _screenPx.X, y + _screenPx.Y);
        };
        desk.PointerMove += (x, y) => InputInjector.MoveTo(x + _screenPx.X, y + _screenPx.Y);
        desk.Drag += (x1, y1, x2, y2) => _ = InputInjector.DragAsync(x1 + _screenPx.X, y1 + _screenPx.Y, x2 + _screenPx.X, y2 + _screenPx.Y);
        desk.Scroll += (d, x, y) => _ = InputInjector.ScrollAsync(d, x + _screenPx.X, y + _screenPx.Y, _settings.Mouse.ScrollNotches);
        desk.ScrollPointProvider = DefaultScrollPoint;
        desk.System += InputInjector.System;

        _ctl.Feedback += _fb.Play;
        _ctl.FallbackRequested += () => _ = SwitchToFallbackAsync();
        _ctl.ModeChanged += m =>
        {
            _dirty = true;
            _focus = null;
            if (m == AppMode.Keyboard) { _contextPending = true; RequestFocusInfo(150); }
            else _guard.Restore();
            if (m == AppMode.Sleep)
            {
                // Kurz zeigen, wie es zurückgeht – dann verschwindet alles.
                _hideUiAt = DateTime.Now.AddSeconds(2.5);
                Log.Info(_autoHidden ? "Ausgeblendet (Vollbild)" : "Ausgeblendet");
            }
            else
            {
                _hideUiAt = DateTime.MaxValue;
                _autoHidden = false;
                ShowUi();
            }
            Redock();
        };
    }

    // ================================================================== Takt & Darstellung

    private void OnTick()
    {
        var now = Now;
        _hub.PollGamepad();
        TickControllers(now);
        _filter.Configure(_settings.Timing, morse: _ctl.Mode == AppMode.Keyboard && _ctl.Keyboard.IsMorse);
        _filter.Tick(now);
        // Steckt ein Druck noch im Filter, laufen die Abläufe nur bis zu seinem Beginn – er kommt sonst zu spät.
        _ctl.Tick(_filter.ClockFor(now), Paused);

        if ((DateTime.Now - _lastGuardCheck).TotalSeconds >= 1)
        {
            _lastGuardCheck = DateTime.Now;
            _guard.Check(autoReturnSeconds: Paused ? 0 : 10);   // in der Pause arbeiten Assistierende evtl. bewusst im Admin-Fenster
            if (_guard.ElevatedForeground || _wasElevated) _dirty = true;
            _wasElevated = _guard.ElevatedForeground;
            CheckFullscreen();
        }
        if (!_uiHidden && _ctl.Mode == AppMode.Sleep && DateTime.Now >= _hideUiAt) HideUi();
        if ((DateTime.Now - _lastHookRefresh).TotalSeconds >= 30)
        {
            _lastHookRefresh = DateTime.Now;
            _hub.Refresh();   // Watchdog: Hooks frisch anmelden
        }

        var st = new DockState
        {
            Mode = _ctl.Mode, Paused = Paused, SwitchDown = _hub.RawDown, Now = now,
            Preview = PreviewText(), AutoResumeMinutes = _settings.General.AutoResumeMinutes,
            HideProgress = Paused ? 0 : _ctl.HideProgress(now),
            Warning = !_guard.ElevatedForeground ? ""
                : Paused ? "⚠ Admin-Fenster im Vordergrund – Mouse Scan kann es nicht bedienen (Pause: kein automatischer Wechsel)"
                : $"⚠ Admin-Fenster – Mouse Scan kann es nicht bedienen. Zurück in {_guard.SecondsUntilReturn} s",
        };
        if (_dirty)
        {
            _dirty = false;
            _dock.Render(_ctl, st, _settings);
            _overlay.RenderStatic(_ctl, _ctl.Mode == AppMode.Keyboard ? _focus?.Bounds : null);
        }
        _dock.Tick(_ctl, st);
        if (_ctl.Mode == AppMode.Desktop) _overlay.RenderLines(_ctl.Desktop, _settings);
        else _overlay.ClearLines();

        if (_userPaused && _settings.General.AutoResumeMinutes > 0
            && (DateTime.Now - _pausedAt).TotalMinutes >= _settings.General.AutoResumeMinutes)
        {
            _userPaused = false;
            OnPauseChanged();
            _fb.Play(Core.Scanning.FeedbackKind.Wake);
        }
        // Fensterreihenfolge prüfen – öfter, solange ein fremdes Menü über der Leiste liegt (geht es zu, kommt die
        // Leiste schnell wieder nach vorn).
        if ((DateTime.Now - _lastTopmost).TotalSeconds > (_steppedBackFor != IntPtr.Zero ? 0.5 : 3))
        {
            _lastTopmost = DateTime.Now;
            AssertOrder();
        }
        if ((DateTime.Now - _lastWordsSave).TotalMinutes > 2)
        {
            _lastWordsSave = DateTime.Now;
            SaveWords();
        }
    }

    private string PreviewText()
    {
        if (_ctl.Mode != AppMode.Keyboard) return "";
        if (_focus is { Password: true }) return "•••••• (Passwortfeld – nichts wird gespeichert)";
        if (_focus is { Editable: true } f && f.Text.Length > 0) return f.Text;
        var recent = _ctl.Keyboard.RecentText.Replace('\n', '↵');
        return recent.Length > 90 ? "…" + recent[^90..] : recent;
    }

    // ================================================================== Fenster & Platz

    private void PlaceWindows()
    {
        var screen = Forms.Screen.PrimaryScreen!;
        _screenPx = screen.Bounds;
        var dip = new Rect(0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);
        _scale = dip.Width / _screenPx.Width;
        _overlay.Scale = _scale;
        _overlay.PlaceOn(dip);
        _ctl.Desktop.SetBounds(_screenPx.Width, _screenPx.Height);
        _dockedFor = (AppMode)(-1);
        Redock();
    }

    /// <summary>Leiste andocken: schmal im Klick-Modus, Wortampel-Höhe im Schreib-Modus.</summary>
    private void Redock()
    {
        if (_uiHidden) return;
        var mode = _ctl.Mode;
        bool expanded = mode == AppMode.Keyboard && !Paused;
        var key = expanded ? AppMode.Keyboard : AppMode.Desktop;
        if (key == _dockedFor) return;
        _dockedFor = key;

        double screenDipH = SystemParameters.PrimaryScreenHeight;
        // Schmale Leiste: ca. 12 % der Höhe, aber 96–136 DIP (kleine Laptops verlieren nicht zu viel Platz).
        double compact = Math.Clamp(Math.Round(screenDipH * 0.12), 96, 136);
        double heightDip = expanded ? Math.Round(screenDipH * _settings.Keyboard.HeightPercent / 100.0) : compact;
        int heightPx = (int)Math.Round(heightDip / _scale);
        bool top = _settings.Keyboard.DockTop;

        if (_settings.Keyboard.ReserveScreenSpace)
        {
            _appBar.Dock(top, heightPx);
        }
        else
        {
            _appBar.Remove();
            var wa = SystemParameters.WorkArea;
            _dock.Left = wa.Left;
            _dock.Width = wa.Width;
            _dock.Height = heightDip;
            _dock.Top = top ? wa.Top : wa.Bottom - heightDip;
        }
        AssertOrder();
        _dirty = true;
    }

    /// <summary>
    /// Beide Fenster bleiben ganz oben – das Linien-Overlay über der Leiste: Die Linien sind so auch auf der Leiste
    /// zu sehen (man sieht sie über die ganze Bildschirmhöhe kommen und kann das Drücken besser abpassen).
    /// Ausnahme: Ein Menü oder Popup eines anderen Programms liegt über der Leiste (z. B. die ausgeblendeten Symbole
    /// der Taskleiste oder deren Kontextmenüs). Dann tritt die Leiste dahinter zurück, bis es wieder zu ist – sonst
    /// wäre es verdeckt und ließe sich nicht anklicken.
    /// </summary>
    private void AssertOrder()
    {
        var popups = _dock.IsVisible ? SystemPopups.Over(DockRectRaw(), ScreenRaw()) : new List<IntPtr>();
        if (popups.Count == 0)
        {
            _steppedBackFor = IntPtr.Zero;
            Ui.AssertTopmost(_dock);
        }
        else
        {
            // Direkt unter das unterste dieser Popups – die Leiste bleibt dabei über normalen Fenstern.
            var lowest = popups[^1];
            Ui.PlaceBelow(_dock, lowest);
            if (lowest != _steppedBackFor) Log.Info($"Leiste tritt hinter {SystemPopups.ClassName(lowest)} zurück");
            _steppedBackFor = lowest;
        }
        Ui.AssertTopmost(_overlay);
    }

    private IntPtr _steppedBackFor;

    private Native.RECT DockRectRaw()
    {
        Native.GetWindowRect(new WindowInteropHelper(_dock).Handle, out var r);
        return r;
    }

    private Native.RECT ScreenRaw() => new()
    {
        Left = _screenPx.Left, Top = _screenPx.Top, Right = _screenPx.Right, Bottom = _screenPx.Bottom,
    };

    // ================================================================== Ausblenden

    private void HideUi()
    {
        if (_uiHidden) return;
        _uiHidden = true;
        _appBar.Remove();       // den reservierten Platz freigeben – Vollbild und Fenster bekommen den ganzen Bildschirm
        _dock.Hide();
        _overlay.Hide();
    }

    private void ShowUi()
    {
        if (!_uiHidden) return;
        _uiHidden = false;
        _dock.Show();
        _overlay.Show();
        _dockedFor = (AppMode)(-1);
        _dirty = true;
    }

    /// <summary>
    /// Startet ein Programm im Vollbild (Film, Präsentation, Spiel), blendet sich Mouse Scan einmal aus – die Leiste
    /// würde sonst das Bild verdecken. Wer sie mit dem Taster zurückholt, behält sie, solange dieses Vollbild läuft.
    /// Endet das Vollbild, kommt eine von selbst ausgeblendete Leiste auch von selbst zurück.
    /// </summary>
    private void CheckFullscreen()
    {
        if (!_settings.General.HideOnFullscreen || Paused) return;
        var fs = FullscreenWindow();
        if (fs != IntPtr.Zero)
        {
            _noFullscreenChecks = 0;
            if (fs == _fullscreenSeen) return;
            if (_ctl.Mode == AppMode.Sleep) { _fullscreenSeen = fs; return; }
            // Nicht mitten in einer Auswahl ausblenden – beim nächsten Blick noch einmal versuchen.
            bool idle = !_ctl.IsDown && (_ctl.Mode == AppMode.Keyboard ? _ctl.Keyboard.Idle : _ctl.Desktop.Phase == DesktopPhase.Idle);
            if (!idle) return;
            _fullscreenSeen = fs;
            _autoHidden = true;
            _ctl.SetMode(AppMode.Sleep);
        }
        else if (++_noFullscreenChecks >= 2)
        {
            _fullscreenSeen = IntPtr.Zero;
            if (_autoHidden && _ctl.Mode == AppMode.Sleep && !_ctl.IsDown) _ctl.Wake();
            _autoHidden = false;
        }
    }

    private static readonly string[] ShellClasses =
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "XamlExplorerHostIslandWindow", "MultitaskingViewFrame",
        "ForegroundStaging", "Windows.UI.Core.CoreWindow",
    };

    /// <summary>Das Fenster im Vordergrund, wenn es den Hauptbildschirm vollständig bedeckt (echtes Vollbild) – sonst 0.</summary>
    private IntPtr FullscreenWindow()
    {
        var fg = Native.GetAncestor(Native.GetForegroundWindow(), Native.GA_ROOT);
        if (fg == IntPtr.Zero || !Native.IsWindowVisible(fg)) return IntPtr.Zero;
        Native.GetWindowThreadProcessId(fg, out uint pid);
        if (pid == Environment.ProcessId) return IntPtr.Zero;
        if (!Native.GetWindowRect(fg, out var r)) return IntPtr.Zero;
        // Genau die Bildschirmfläche: Maximierte Fenster ragen ein paar Pixel darüber hinaus bzw. lassen die Taskleiste frei.
        bool covers = Math.Abs(r.Left - _screenPx.Left) <= 1 && Math.Abs(r.Top - _screenPx.Top) <= 1
            && Math.Abs(r.Right - _screenPx.Right) <= 1 && Math.Abs(r.Bottom - _screenPx.Bottom) <= 1;
        if (!covers) return IntPtr.Zero;
        return ShellClasses.Contains(ElementCollector.ClassName(fg)) ? IntPtr.Zero : fg;
    }

    private RectD DockRectPx()
    {
        var h = new WindowInteropHelper(_dock).Handle;
        Native.GetWindowRect(h, out var r);
        return new RectD(r.Left - _screenPx.X, r.Top - _screenPx.Y, r.Right - r.Left, r.Bottom - r.Top);
    }

    // ================================================================== UI Automation

    private int _collectSeq;

    /// <summary>Bedienflächen für den Ziel-Magneten sammeln (im Hintergrund, während die Linie schon läuft).</summary>
    private async Task CollectTargetsAsync()
    {
        int seq = ++_collectSeq;
        var res = await ElementCollector.CollectAsync();
        if (seq != _collectSeq) return;   // inzwischen neue Anfrage – veraltetes Ergebnis verwerfen
        List<ScreenElement>? targets = null;
        try
        {
            if (res != null)
            {
                var screen = new RectD(0, 0, _screenPx.Width, _screenPx.Height);
                var shifted = res.Elements.Select(e => e with
                {
                    Bounds = new RectD(e.Bounds.X - _screenPx.X, e.Bounds.Y - _screenPx.Y, e.Bounds.W, e.Bounds.H),
                });
                targets = TargetSnap.Clean(shifted, screen, DockRectPx());
                Log.Info($"Ziel-Magnet: {res.Elements.Count} roh, {targets.Count} nutzbar, {res.Milliseconds} ms");
            }
        }
        catch (Exception ex)
        {
            Log.Error("Bedienflächen auswerten", ex);
            targets = null;
        }
        if (_ctl.Desktop.Phase is DesktopPhase.SweepX or DesktopPhase.FineX or DesktopPhase.SweepY or DesktopPhase.FineY)
            _ctl.Desktop.SetTargets(targets);
    }

    /// <summary>
    /// Wo beim Start des Scroll-Modus gescrollt wird: in der Mitte des aktiven Fensters – dort liegt fast immer
    /// der Inhalt (Webseite, Dokument, Liste). Koordinaten relativ zum Hauptbildschirm.
    /// </summary>
    private (int X, int Y)? DefaultScrollPoint()
    {
        int x = _screenPx.Width / 2, y = _screenPx.Height / 2;
        var fg = Native.GetAncestor(Native.GetForegroundWindow(), Native.GA_ROOT);
        if (fg != IntPtr.Zero && Native.GetWindowRect(fg, out var r))
        {
            int l = Math.Max(r.Left, _screenPx.Left), rt = Math.Min(r.Right, _screenPx.Right);
            int t = Math.Max(r.Top, _screenPx.Top), b = Math.Min(r.Bottom, _screenPx.Bottom);
            if (rt - l >= 150 && b - t >= 150)
            {
                x = (l + rt) / 2 - _screenPx.X;
                y = (t + b) / 2 - _screenPx.Y;
            }
        }
        // nie auf der eigenen Leiste
        var dock = DockRectPx();
        if (dock.Contains(x, y))
            y = dock.Y < 10 ? (int)((dock.Bottom + _screenPx.Height) / 2) : (int)Math.Max(40, dock.Y / 2);
        return (x, y);
    }

    /// <summary>Nach Enter zurück zum Klicken, wenn kein Eingabefeld mehr aktiv ist (z. B. nach dem Absenden einer Suche).</summary>
    private async Task MaybeReturnToMouseAsync()
    {
        if (!_settings.Keyboard.AutoReturnAfterEnter) return;
        var info = await FocusProbe.ReadAsync(700);
        Log.Info($"Nach Enter: Fokus {(info == null ? "unbekannt" : info.Kind)}, {(info is { Editable: false } ? "zurück zum Klicken" : "weiter schreiben")}");
        if (info is { Editable: false } && _ctl.Mode == AppMode.Keyboard && _ctl.Keyboard.Idle && !_ctl.IsDown && !Paused)
            _ctl.SetMode(AppMode.Desktop);
    }

    private int _clickSeq;

    /// <summary>
    /// Nach einem Klick: Wurde in ein Eingabefeld geklickt, öffnet sich die Tastatur von selbst – und nur dann.
    /// Dass irgendwo ein Eingabefeld den Fokus hat (z. B. die Adresszeile nach einem Klick auf einen Tab), reicht
    /// nicht: Der Klickpunkt muss im Feld liegen. Webseiten bauen Suchfelder oft erst beim Anklicken fertig
    /// (der Fokus springt kurz weg) – deshalb wird mehrmals nachgesehen, solange der Nutzer nichts Neues begonnen hat.
    /// </summary>
    private async Task MaybeOpenKeyboardAsync(int x, int y)
    {
        if (!_settings.Keyboard.AutoOpenOnTextField) return;
        int seq = ++_clickSeq;
        FocusInfo? info = null;
        bool editable = false, open = false;
        foreach (int delay in new[] { 200, 400, 600 })
        {
            info = await FocusProbe.ReadAsync(delay);
            if (seq != _clickSeq || _ctl.Mode != AppMode.Desktop || _ctl.Desktop.Phase != DesktopPhase.Idle
                || _ctl.Desktop.ScrollMode || _ctl.IsDown) return;
            editable = info?.Editable == true;
            open = editable && ClickedInto(info!, x, y);
            if (open) break;
        }
        Log.Info($"Nach Klick: Fokus {(info == null ? "unbekannt" : info.Kind)}, "
            + (open ? "Tastatur öffnet" : editable ? "Eingabefeld hat den Fokus, wurde aber nicht angeklickt" : "kein Eingabefeld"));
        if (!open) return;

        _ctl.SetMode(AppMode.Keyboard);
        _focus = info;
        _ctl.Keyboard.PrivateField = info?.Password == true;
        if (info is { Editable: true }) { _ctl.Keyboard.SetContext(info.Text); _contextPending = false; }
        if (info?.Bounds is { } b && _settings.Keyboard.ReserveScreenSpace) _guard.KeepVisible(b, DockRectPx(), _screenPx, _settings.Keyboard.DockTop);
        _dirty = true;
    }

    /// <summary>Liegt der Klickpunkt (Bildschirmpixel) im fokussierten Feld? Ohne bekannte Lage: nein.</summary>
    private static bool ClickedInto(FocusInfo info, int x, int y) =>
        info.Bounds is { } b && new RectD(b.X - 6, b.Y - 6, b.W + 12, b.H + 12).Contains(x, y);

    /// <summary>Mitschreibzeile und Fokusrahmen aktualisieren (entprellt, im Hintergrund).</summary>
    private void RequestFocusInfo(int delayMs = 250)
    {
        int id = ++_focusRequest;
        _ = Task.Run(async () =>
        {
            var info = await FocusProbe.ReadAsync(delayMs);
            await Dispatcher.InvokeAsync(() =>
            {
                if (id != _focusRequest) return;
                _focus = info;
                _ctl.Keyboard.PrivateField = info?.Password == true;
                if (_ctl.Mode == AppMode.Keyboard && info is { Editable: true })
                {
                    if (_contextPending) { _ctl.Keyboard.SetContext(info.Text); _contextPending = false; }
                    if (info.Bounds is { } b && _settings.Keyboard.ReserveScreenSpace)
                        _guard.KeepVisible(b, DockRectPx(), _screenPx, _settings.Keyboard.DockTop);
                }
                _dirty = true;
            });
        });
    }

    // ================================================================== Pause, Pipe, Fenster

    private void TogglePause()
    {
        _userPaused = !_userPaused;
        _pausedAt = DateTime.Now;
        OnPauseChanged();
    }

    private void OnPauseChanged()
    {
        // Nur die Pause durch Assistierende gibt die Taste frei. Bei offenen Dialogen bleibt sie unterdrückt,
        // damit ein Enter-/Leertasten-Taster dort keine Knöpfe auslöst.
        _hub.Paused = _userPaused && _settingsWin == null && _firstRunWin == null;
        _ctl.SyncSwitch(_hub.RawDown, Now);
        if (Paused)
        {
            _ctl.Wake();    // Pause, Einstellungen oder Einrichtung: Die Leiste muss zu sehen sein.
            _ctl.Keyboard.Abort();
            _ctl.Desktop.Reset();
        }
        _filter.Reset(_hub.RawDown);
        if (_pauseItem != null) _pauseItem.Checked = _userPaused;
        _dockedFor = (AppMode)(-1);
        Redock();
        _dirty = true;
    }

    /// <summary>Aufgabe von außen (Pipe, Netzwerk, seriell) oder von einem Controller.</summary>
    private void OnExternalAction(string cmd)
    {
        switch (cmd)
        {
            case "pause": TogglePause(); break;
            case "settings": ShowSettings(); break;
            case "mouse": _ctl.SetMode(AppMode.Desktop); break;
            case "keyboard": _ctl.SetMode(AppMode.Keyboard); break;
            case "sleep": _ctl.SetMode(AppMode.Sleep); break;
            case "wake": _ctl.Wake(); break;
            case "next": _ctl.Next(Now, Paused); break;
            case "setup": ShowFirstRun(switchKnown: true); break;
            case "quit": Quit(); break;
        }
    }

    /// <summary>Kurzer Tasterdruck von außen („tap“) – lang genug für die Prellunterdrückung.</summary>
    private void ExternalTap()
    {
        _hub.External(true);
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Max(80, _settings.Timing.DebounceMs + _settings.Timing.MinPressMs + 60)) };
        t.Tick += (_, _) => { t.Stop(); _hub.External(false); };
        t.Start();
    }

    private void ShowSettings()
    {
        if (_settingsWin != null) { _settingsWin.Activate(); return; }
        _settingsWin = new SettingsWindow(_settings.Clone(), _layouts, _hub, ApplySettings, _router, LayoutProblems);
        _settingsWin.Closed += (_, _) => { _settingsWin = null; _hub.ApplySettings(_settings); OnPauseChanged(); };
        OnPauseChanged();
        _settingsWin.Show();
        _settingsWin.Activate();
    }

    /// <param name="switchKnown">Mit dem Taster geöffnet: Er muss nicht neu eingelernt werden.</param>
    private void ShowFirstRun(bool switchKnown = false)
    {
        if (_firstRunWin != null) { _firstRunWin.Activate(); return; }
        if (_settingsWin != null) return;
        _firstRunWin = new FirstRunWindow(_settings.Clone(), _hub, _fb, switchKnown, () => Now, s =>
        {
            ApplySettings(s);
            _ctl.SetMode(s.General.StartMode == StartMode.Keyboard ? AppMode.Keyboard : AppMode.Desktop);
        }, () => Dispatcher.BeginInvoke(ShowSettings));
        _firstRunWin.Closed += (_, _) => { _firstRunWin = null; _hub.ApplySettings(_settings); OnPauseChanged(); };
        OnPauseChanged();
        _firstRunWin.Show();
        _firstRunWin.Activate();
    }

    /// <summary>Über das Menü geänderte Einstellung (z. B. Töne) sichern.</summary>
    private void SaveSettings()
    {
        try { _settings.Save(AppPaths.SettingsFile); }
        catch (Exception ex) { Log.Error("Einstellungen speichern", ex); }
    }

    private void ApplySettings(AppSettings s)
    {
        _settings = s.Normalize();
        try { _settings.Save(AppPaths.SettingsFile); }
        catch (Exception ex) { Log.Error("Einstellungen speichern", ex); }

        _ctl.Settings = _settings;
        _ctl.Keyboard.Settings = _settings;
        _ctl.Keyboard.Layout = LayoutStore.For(_layouts, _settings.Keyboard);
        _ctl.Keyboard.Abort();
        _ctl.Desktop.Settings = _settings;
        _ctl.Desktop.Reset();
        _fb.Settings = _settings;
        _hub.ApplySettings(_settings);
        ApplyControllerSettings();
        ApplyFilterSettings();
        _dock.ApplyTheme(Theme.For(_settings));
        Autostart.Sync(_settings.General.Autostart);
        PlaceWindows();
    }

    private void ApplyFilterSettings()
    {
        _filter.Configure(_settings.Timing, morse: _ctl.Mode == AppMode.Keyboard && _ctl.Keyboard.IsMorse);
    }

    private async Task CheckUpdatesAsync(bool interactive)
    {
        if (!interactive) await Task.Delay(TimeSpan.FromSeconds(20));
        var msg = await UpdateService.CheckAndDownloadAsync(_settings, interactive);
        ShowUpdateItem();
        if (msg != null) _tray.ShowBalloonTip(6000, "Mouse Scan", msg, Forms.ToolTipIcon.Info);
    }

    private void ShowUpdateItem()
    {
        var ready = UpdateService.ReadyVersion;
        _updateItem.Visible = ready != null;
        if (ready != null) _updateItem.Text = $"Update {ready} jetzt installieren (Neustart)";
    }

    /// <summary>Geladenes Update sofort einspielen – Mouse Scan ist dabei einige Sekunden weg.</summary>
    private void InstallUpdateNow()
    {
        SaveWords();
        _appBar.Remove();
        _tray.Visible = false;
        if (UpdateService.ApplyNowAndRestart(_settings)) return;   // kehrt bei Erfolg nicht zurück
        _tray.Visible = true;
        PlaceWindows();
        _tray.ShowBalloonTip(6000, "Mouse Scan", "Das Update ließ sich nicht installieren (siehe Protokoll).", Forms.ToolTipIcon.Warning);
    }

    private void SaveWords()
    {
        try { _predictor.SaveUserWords(AppPaths.UserWordsFile); }
        catch (Exception ex) { Log.Error("Wörter speichern", ex); }
    }

    // ================================================================== Infobereich

    private void CreateTray()
    {
        System.Drawing.Icon icon;
        try { icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? System.Drawing.SystemIcons.Application; }
        catch { icon = System.Drawing.SystemIcons.Application; }

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Einstellungen …", null, (_, _) => ShowSettings());
        menu.Items.Add("Einrichtung (mit dem Taster) …", null, (_, _) => ShowFirstRun());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Klicken (Bildschirm)", null, (_, _) => _ctl.SetMode(AppMode.Desktop));
        menu.Items.Add("Schreiben (Wortampel)", null, (_, _) => _ctl.SetMode(AppMode.Keyboard));
        menu.Items.Add("Ausblenden", null, (_, _) => _ctl.SetMode(AppMode.Sleep));
        _pauseItem = new Forms.ToolStripMenuItem("Pause (Strg+Alt+P)", null, (_, _) => TogglePause());
        menu.Items.Add(_pauseItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Nach Updates suchen", null, async (_, _) => await CheckUpdatesAsync(interactive: true));
        _updateItem = new Forms.ToolStripMenuItem("Update jetzt installieren (Neustart)", null, (_, _) => InstallUpdateNow()) { Visible = false };
        menu.Items.Add(_updateItem);
        menu.Items.Add("Beenden", null, (_, _) => Quit());

        _tray = new Forms.NotifyIcon { Icon = icon, Text = "Mouse Scan", Visible = true, ContextMenuStrip = menu };
        _tray.DoubleClick += (_, _) => ShowSettings();
    }

    private bool _switchingBack;

    /// <summary>
    /// Zum bisherigen Steuerprogramm wechseln. Mouse Scan beendet sich erst, wenn das Programm wirklich gestartet ist –
    /// sonst stünde die Person ganz ohne Steuerung da.
    /// </summary>
    private async Task SwitchToFallbackAsync()
    {
        if (_switchingBack || !_settings.General.HasFallback) return;
        _switchingBack = true;
        string path = _settings.General.FallbackProgram, name = _settings.General.FallbackName;
        Log.Info($"Wechsel zum bisherigen Programm: {path}");
        _fb.Speak($"Wechsel zu {name}");
        var error = await Task.Run(() => FallbackProgram.Start(path));
        _switchingBack = false;
        if (error == null) { Quit(); return; }
        Log.Error($"Wechsel zu {path} fehlgeschlagen – Mouse Scan läuft weiter", error);
        _tray.ShowBalloonTip(8000, "Mouse Scan", $"„{name}“ ließ sich nicht starten. Mouse Scan läuft weiter.", Forms.ToolTipIcon.Warning);
    }

    private void Quit()
    {
        _timer.Stop();
        _updateTimer.Stop();
        UpdateService.ApplyOnExit(_settings);
        SaveWords();
        _appBar.Remove();
        _hub.Dispose();
        _pipe?.Dispose();
        StopControllers();
        _fb.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        Log.Info("Beendet");
        Shutdown();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        SaveWords();
        _appBar.Remove();
        base.OnSessionEnding(e);
    }
}
