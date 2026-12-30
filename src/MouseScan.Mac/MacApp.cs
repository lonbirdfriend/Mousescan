using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using MouseScan.Core;
using MouseScan.Core.Elements;
using MouseScan.Core.Input;
using MouseScan.Core.Keyboard;
using MouseScan.Core.Mouse;
using MouseScan.Core.Prediction;
using MouseScan.Core.Settings;
using MouseScan.Core.Setup;
using MouseScan.Mac.Native;
using MouseScan.Mac.Platform;
using MouseScan.Mac.Services;
using MouseScan.Mac.Views;

namespace MouseScan.Mac;

/// <summary>
/// Die Mac-App: verdrahtet Taster → Filter → Zustandsautomaten → Ausgabe und Oberfläche – wie App.cs unter Windows.
/// Koordinaten für Klicks und Bedienflächen sind Punkte, Ursprung oben links am Hauptbildschirm.
/// </summary>
internal sealed partial class MacApp : Application
{
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly SwitchFilter _filter = new();
    private readonly WordPredictor _predictor = new();
    private IClassicDesktopStyleApplicationLifetime? _life;
    private MacPrograms _programs = null!;
    private AppSettings _settings = null!;
    private List<KeyboardLayout> _layouts = new();
    private AppController _ctl = null!;
    private MacSwitchTap _tap = null!;
    private MacSwitchHub _hub = null!;
    private MacFeedbackHub _fb = null!;
    private PipeBridge? _pipe;
    private DockWindow _dock = null!;
    private ScanOverlayWindow _overlay = null!;
    private TrayIcon _tray = null!;
    private NativeMenuItem _pauseItem = null!;
    private NativeMenuItem _updateItem = null!;
    private DispatcherTimer _timer = null!;
    private DispatcherTimer _updateTimer = null!;
    private SettingsWindow? _settingsWin;
    private FirstRunWindow? _firstRunWin;
    private PermissionWindow? _permWin;
    private bool _userPaused;
    private DateTime _pausedAt;
    private bool _dirty = true;
    private DateTime _lastSecond = DateTime.MinValue;
    private DateTime _lastTapRefresh = DateTime.Now;
    private DateTime _lastWordsSave = DateTime.Now;
    private bool _uiHidden;
    private DateTime _hideUiAt = DateTime.MaxValue;
    private long _fullscreenSeen;
    private bool _autoHidden;
    private int _noFullscreenChecks;
    private bool _trusted, _listening;
    private string _notice = "";
    private DateTime _noticeUntil = DateTime.MinValue;
    private double _scaling = 1;          // Pixel pro Punkt (Retina: 2)
    private (double W, double H) _screen;   // Hauptbildschirm in Punkten
    private FocusSnapshot? _focus;
    private int _focusRequest;
    private bool _contextPending;
    private AppMode _dockedFor = (AppMode)(-1);

    private TimeSpan Now => _clock.Elapsed;
    private bool Paused => _userPaused || _settingsWin != null || _firstRunWin != null;

    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        // Die Fenster (Einstellungen, Einrichtung) sind hell gestaltet – die Leiste färbt sich selbst (Theme).
        RequestedThemeVariant = ThemeVariant.Light;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        base.OnFrameworkInitializationCompleted();
        _life = ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;
        if (_life != null) _life.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        try
        {
            Start();
        }
        catch (Exception ex)
        {
            Log.Error("Start", ex);
            throw;
        }
    }

    private void Start()
    {
        Dispatcher.UIThread.UnhandledException += (_, ev) => { Log.Error("Unbehandelte Ausnahme", ev.Exception); ev.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, ev) => Log.Error("Unbehandelte Ausnahme (AppDomain)", ev.ExceptionObject as Exception);
        Log.Info($"Start Version {UpdateService.CurrentVersion} (macOS)");

        // Texte und Kürzel des Mac
        SetupWizard.OnMac = true;
        DockWindow.PauseShortcut = "⌃⌥P";
        HelpText.SettingsShortcut = "⌃⌥S";
        MacSystem.BecomeAccessory();          // kein Dock-Symbol – Mouse Scan lebt in der Leiste und der Menüleiste
        KeyLayout.Build();                    // Tastaturbelegung (deutsch, Schweiz, US …) für Kürzel wie ⌘C

        _settings = AppSettings.Load(AppPaths.SettingsFile);
        _predictor.LoadBuiltIn();
        _predictor.LoadUserWords(AppPaths.UserWordsFile);
        _layouts = LayoutStore.LoadAll(AppPaths.LayoutsDir, out var problems);
        LayoutProblems = problems;
        foreach (var p in problems) Log.Info("Tastatur: " + p);
        _programs = new MacPrograms(Path.Combine(AppPaths.DataDir, "programme.json"));

        var kb = new KeyboardController(_settings, LayoutStore.For(_layouts, _settings.Keyboard), _predictor) { Layers = _layouts };
        var desk = new DesktopController(_settings);
        _ctl = new AppController(kb, desk, _settings);
        _fb = new MacFeedbackHub(() => _settings);
        ApplyFilterSettings();
        WireControllers(kb, desk);

        // Erlaubnisse: macOS fragt selbst nach; solange etwas fehlt, erklärt ein Fenster, wo man es einschaltet.
        _trusted = MacAccessibility.Trusted;
        _listening = MacSystem.InputMonitoring;
        if (!_trusted) MacAccessibility.RequestTrust();
        if (!_listening) MacSystem.RequestInputMonitoring();

        // Taster (in der Pause bewirkt er nichts)
        _filter.Edge += (edge, t) => _ctl.OnEdge(edge, t, Paused);
        _tap = new MacSwitchTap(a => Dispatcher.UIThread.Post(a), () => Now);
        _hub = new MacSwitchHub(_tap);
        _hub.RawSwitch += (down, at) => _filter.Raw(down, at);
        _tap.HotkeyPause += TogglePause;
        _tap.HotkeySettings += ShowSettings;
        _tap.Configure(_settings);
        _tap.Start();
        StartControllers();

        if (_settings.Switch.EnablePipe)
        {
            _pipe = new PipeBridge();
            _pipe.Command += line => Dispatcher.UIThread.Post(() => _ext.Handle("pipe", SignalProtocol.Parse(line), Now));
            _pipe.Start();
        }
        WatchLayouts();

        // Fenster
        _overlay = new ScanOverlayWindow { Scale = 1 };
        _dock = new DockWindow();
        _dock.ApplyTheme(Views.Theme.For(_settings));
        _dock.Show();
        _overlay.Show();
        ConfigureNative(_dock, MacSystem.BarLevel, clickThrough: false);
        ConfigureNative(_overlay, MacSystem.OverlayLevel, clickThrough: true);
        PlaceWindows();
        if (_dock.Screens is { } screens) screens.Changed += (_, _) => Dispatcher.UIThread.Post(PlaceWindows);
        CreateTray();

        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(15), DispatcherPriority.Render, (_, _) => OnTick());
        _timer.Start();

        if (!_trusted || !_listening) ShowPermissions();
        if (!_settings.General.FirstRunDone) ShowFirstRun();
        else MacAutostart.Sync(_settings.General.Autostart);
        if (_permWin == null && _firstRunWin == null) MacSystem.Deactivate();   // Fokus zurück an das Programm davor

        _ = CheckUpdatesAsync(interactive: false);
        _updateTimer = new DispatcherTimer(TimeSpan.FromHours(6), DispatcherPriority.Background, (_, _) => _ = CheckUpdatesAsync(interactive: false));
        _updateTimer.Start();
    }

    private static void ConfigureNative(Window w, nint level, bool clickThrough)
    {
        try
        {
            if (!OperatingSystem.IsMacOS()) return;
            var h = w.TryGetPlatformHandle();
            if (h == null) return;
            MacSystem.ConfigureWindow(MacSystem.WindowOf(h.Handle, h.HandleDescriptor), level, clickThrough);
        }
        catch (Exception ex)
        {
            Log.Error("Fenster einstellen", ex);
        }
    }

    private void WireControllers(KeyboardController kb, DesktopController desk)
    {
        kb.TypeText += t => { MacInput.TypeText(t); RequestFocusInfo(); };
        kb.Command += c =>
        {
            MacInput.Command(c);
            RequestFocusInfo();
            if (c == KeyCommand.Enter) _ = MaybeReturnToMouseAsync();
        };
        kb.Hotkey += chord =>
        {
            if (!MacInput.Hotkey(chord)) Log.Info($"Tastenkürzel auf dem Mac nicht möglich: {chord}");
            RequestFocusInfo();
        };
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
        desk.SetupRequested += () => Dispatcher.UIThread.Post(() => ShowFirstRun(switchKnown: true));
        desk.SettingsChanged += SaveSettings;
        desk.TargetsRequested += () => _ = CollectTargetsAsync();
        desk.ProgramsProvider = _programs.Items;
        desk.WindowsProvider = MacWindows.Items;
        desk.Click += (k, x, y, el) =>
        {
            MacInput.Click(k, x, y);
            Log.Info($"Klick {k} bei {x},{y}" + (el != null ? $" (Magnet: {el.Kind})" : ""));
            if (k is ClickKind.Left or ClickKind.Double) _ = MaybeOpenKeyboardAsync(x, y);
        };
        desk.PointerMove += (x, y) => MacInput.MoveTo(x, y);
        desk.Drag += (x1, y1, x2, y2) => _ = MacInput.DragAsync(x1, y1, x2, y2);
        desk.Scroll += (d, x, y) => _ = MacInput.ScrollAsync(d, x, y, _settings.Mouse.ScrollNotches);
        desk.ScrollPointProvider = DefaultScrollPoint;
        desk.System += MacInput.System;

        _ctl.Feedback += _fb.Play;
        _ctl.ModeChanged += m =>
        {
            _dirty = true;
            _focus = null;
            if (m == AppMode.Keyboard) { _contextPending = true; RequestFocusInfo(150); }
            if (m == AppMode.Sleep)
            {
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
        _filter.Configure(_settings.Timing, morse: _ctl.Mode == AppMode.Keyboard && _ctl.Keyboard.IsMorse);
        _filter.Tick(now);
        // Steckt ein Druck noch im Filter, laufen die Abläufe nur bis zu seinem Beginn – er kommt sonst zu spät.
        _ctl.Tick(_filter.ClockFor(now), Paused);
        TickControllers(now);

        if ((DateTime.Now - _lastSecond).TotalSeconds >= 1)
        {
            _lastSecond = DateTime.Now;
            CheckFullscreen();
            CheckPermissions();
        }
        if (!_uiHidden && _ctl.Mode == AppMode.Sleep && DateTime.Now >= _hideUiAt) HideUi();
        // Watchdog: Fehlt der Tap (z. B. Erlaubnis gerade erst erteilt), neu anmelden.
        if ((DateTime.Now - _lastTapRefresh).TotalSeconds >= (_tap.Active ? 30 : 2))
        {
            _lastTapRefresh = DateTime.Now;
            _tap.Refresh();
        }

        var st = new DockState
        {
            Mode = _ctl.Mode, Paused = Paused, SwitchDown = _hub.RawDown, Now = now,
            Preview = PreviewText(), AutoResumeMinutes = _settings.General.AutoResumeMinutes,
            HideProgress = Paused ? 0 : _ctl.HideProgress(now),
            Warning = Warning(),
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
        if ((DateTime.Now - _lastWordsSave).TotalMinutes > 2)
        {
            _lastWordsSave = DateTime.Now;
            SaveWords();
        }
    }

    private string Warning()
    {
        if (!_trusted || !_listening)
            return "⚠ Mouse Scan braucht noch " + (!_trusted && !_listening ? "„Bedienungshilfen“ und „Eingabeüberwachung“"
                : !_trusted ? "„Bedienungshilfen“" : "„Eingabeüberwachung“")
                + " (Systemeinstellungen → Datenschutz & Sicherheit)";
        return DateTime.Now < _noticeUntil ? _notice : "";
    }

    private void Notify(string text, int seconds = 8)
    {
        _notice = text;
        _noticeUntil = DateTime.Now.AddSeconds(seconds);
        _dirty = true;
    }

    private void CheckPermissions()
    {
        bool trusted = MacAccessibility.Trusted, listening = MacSystem.InputMonitoring;
        if (trusted == _trusted && listening == _listening) return;
        Log.Info($"Erlaubnisse: Bedienungshilfen {(trusted ? "ja" : "nein")}, Eingabeüberwachung {(listening ? "ja" : "nein")}");
        _trusted = trusted;
        _listening = listening;
        _tap.Refresh();
        _dirty = true;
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
        var screen = _dock.Screens.Primary ?? _dock.Screens.All.FirstOrDefault();
        if (screen == null) return;
        _scaling = screen.Scaling > 0 ? screen.Scaling : 1;
        var b = screen.Bounds;
        var dip = new Rect(b.X / _scaling, b.Y / _scaling, b.Width / _scaling, b.Height / _scaling);
        _overlay.PlaceOn(dip, _scaling);

        // Linien-Scan und Klicks in Punkten des Hauptbildschirms (CoreGraphics nimmt dieselben Koordinaten).
        if (OperatingSystem.IsMacOS())
        {
            var d = MacSystem.MainDisplay();
            _screen = (d.W, d.H);
        }
        else _screen = (dip.Width, dip.Height);
        _ctl.Desktop.SetBounds((int)_screen.W, (int)_screen.H);
        _dockedFor = (AppMode)(-1);
        Redock();
    }

    /// <summary>Leiste platzieren: schmal im Klick-Modus, Wortampel-Höhe im Schreib-Modus. Über dem Dock bzw. unter der Menüleiste.</summary>
    private void Redock()
    {
        if (_uiHidden) return;
        bool expanded = _ctl.Mode == AppMode.Keyboard && !Paused;
        var key = expanded ? AppMode.Keyboard : AppMode.Desktop;
        if (key == _dockedFor) return;
        _dockedFor = key;

        var screen = _dock.Screens.Primary ?? _dock.Screens.All.FirstOrDefault();
        if (screen == null) return;
        var wa = screen.WorkingArea;
        double screenH = screen.Bounds.Height / _scaling;
        double compact = Math.Clamp(Math.Round(screenH * 0.12), 96, 136);
        double height = expanded ? Math.Round(screenH * _settings.Keyboard.HeightPercent / 100.0) : compact;
        int heightPx = (int)Math.Round(height * _scaling);
        _dock.Width = wa.Width / _scaling;
        _dock.Height = height;
        _dock.Position = new PixelPoint(wa.X, _settings.Keyboard.DockTop ? wa.Y : wa.Bottom - heightPx);
        _dirty = true;
    }

    /// <summary>Lage der Leiste in Punkten (Hauptbildschirm).</summary>
    private RectD DockRect() => new(_dock.Position.X / _scaling, _dock.Position.Y / _scaling, _dock.Width, _dock.Height);

    // ================================================================== Ausblenden

    private void HideUi()
    {
        if (_uiHidden) return;
        _uiHidden = true;
        _dock.Hide();
        _overlay.Hide();
    }

    private void ShowUi()
    {
        if (!_uiHidden) return;
        _uiHidden = false;
        _dock.Show();
        _overlay.Show();
        ConfigureNative(_dock, MacSystem.BarLevel, clickThrough: false);
        ConfigureNative(_overlay, MacSystem.OverlayLevel, clickThrough: true);
        _dockedFor = (AppMode)(-1);
        Redock();
        _dirty = true;
    }

    /// <summary>Vollbild (Film, Präsentation, Spiel): einmal von selbst ausblenden – wie unter Windows.</summary>
    private void CheckFullscreen()
    {
        if (!_settings.General.HideOnFullscreen || Paused || !OperatingSystem.IsMacOS()) return;
        long fs = MacSystem.FullscreenWindow();
        if (fs != 0)
        {
            _noFullscreenChecks = 0;
            if (fs == _fullscreenSeen) return;
            if (_ctl.Mode == AppMode.Sleep) { _fullscreenSeen = fs; return; }
            bool idle = !_ctl.IsDown && (_ctl.Mode == AppMode.Keyboard ? _ctl.Keyboard.Idle : _ctl.Desktop.Phase == DesktopPhase.Idle);
            if (!idle) return;
            _fullscreenSeen = fs;
            _autoHidden = true;
            _ctl.SetMode(AppMode.Sleep);
        }
        else if (++_noFullscreenChecks >= 2)
        {
            _fullscreenSeen = 0;
            if (_autoHidden && _ctl.Mode == AppMode.Sleep && !_ctl.IsDown) _ctl.Wake();
            _autoHidden = false;
        }
    }

    // ================================================================== Bedienungshilfen

    private int _collectSeq;

    private async Task CollectTargetsAsync()
    {
        int seq = ++_collectSeq;
        var sw = Stopwatch.StartNew();
        var raw = await Task.Run(() => MacAccessibility.CollectTargets());
        if (seq != _collectSeq) return;
        List<ScreenElement>? targets = null;
        try
        {
            if (raw != null)
            {
                targets = TargetSnap.Clean(raw, new RectD(0, 0, _screen.W, _screen.H), DockRect());
                Log.Info($"Ziel-Magnet: {raw.Count} roh, {targets.Count} nutzbar, {sw.ElapsedMilliseconds} ms");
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

    /// <summary>Scroll-Modus: in der Mitte des aktiven Fensters, nie auf der eigenen Leiste.</summary>
    private (int X, int Y)? DefaultScrollPoint()
    {
        double x = _screen.W / 2, y = _screen.H / 2;
        if (MacAccessibility.FocusedWindowFrame() is { } r)
        {
            double l = Math.Max(r.X, 0), rt = Math.Min(r.X + r.W, _screen.W);
            double t = Math.Max(r.Y, 0), b = Math.Min(r.Y + r.H, _screen.H);
            if (rt - l >= 150 && b - t >= 150) { x = (l + rt) / 2; y = (t + b) / 2; }
        }
        var dock = DockRect();
        if (dock.Contains(x, y)) y = dock.Y < 60 ? (dock.Bottom + _screen.H) / 2 : Math.Max(40, dock.Y / 2);
        return ((int)x, (int)y);
    }

    private static async Task<FocusSnapshot?> ReadFocusAsync(int delayMs)
    {
        await Task.Delay(delayMs);
        return await Task.Run(MacAccessibility.ReadFocus);
    }

    private async Task MaybeReturnToMouseAsync()
    {
        if (!_settings.Keyboard.AutoReturnAfterEnter) return;
        var info = await ReadFocusAsync(700);
        if (info is { Editable: false } && _ctl.Mode == AppMode.Keyboard && _ctl.Keyboard.Idle && !_ctl.IsDown && !Paused)
            _ctl.SetMode(AppMode.Desktop);
    }

    private int _clickSeq;

    /// <summary>Nach einem Klick in ein Eingabefeld öffnet sich die Tastatur von selbst (wie unter Windows).</summary>
    private async Task MaybeOpenKeyboardAsync(int x, int y)
    {
        if (!_settings.Keyboard.AutoOpenOnTextField) return;
        int seq = ++_clickSeq;
        FocusSnapshot? info = null;
        bool open = false;
        foreach (int delay in new[] { 200, 400, 600 })
        {
            info = await ReadFocusAsync(delay);
            if (seq != _clickSeq || _ctl.Mode != AppMode.Desktop || _ctl.Desktop.Phase != DesktopPhase.Idle
                || _ctl.Desktop.ScrollMode || _ctl.IsDown) return;
            open = info is { Editable: true, Bounds: { } b } && new RectD(b.X - 6, b.Y - 6, b.W + 12, b.H + 12).Contains(x, y);
            if (open) break;
        }
        Log.Info($"Nach Klick: Fokus {info?.Kind ?? "unbekannt"}, {(open ? "Tastatur öffnet" : "kein angeklicktes Eingabefeld")}");
        if (!open) return;
        _ctl.SetMode(AppMode.Keyboard);
        _focus = info;
        _ctl.Keyboard.PrivateField = info?.Password == true;
        if (info is { Editable: true }) { _ctl.Keyboard.SetContext(info.Text); _contextPending = false; }
        _dirty = true;
    }

    private void RequestFocusInfo(int delayMs = 250)
    {
        int id = ++_focusRequest;
        _ = Task.Run(async () =>
        {
            var info = await ReadFocusAsync(delayMs);
            Dispatcher.UIThread.Post(() =>
            {
                if (id != _focusRequest) return;
                _focus = info;
                _ctl.Keyboard.PrivateField = info?.Password == true;
                if (_ctl.Mode == AppMode.Keyboard && info is { Editable: true } && _contextPending)
                {
                    _ctl.Keyboard.SetContext(info.Text);
                    _contextPending = false;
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
        _tap.Paused = _userPaused && _settingsWin == null && _firstRunWin == null;
        _ctl.SyncSwitch(_hub.RawDown, Now);
        if (Paused)
        {
            _ctl.Wake();
            _ctl.Keyboard.Abort();
            _ctl.Desktop.Reset();
        }
        _filter.Reset(_hub.RawDown);
        if (_pauseItem != null) _pauseItem.IsChecked = _userPaused;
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
        _hub.External(true, Now);
        int ms = Math.Max(80, _settings.Timing.DebounceMs + _settings.Timing.MinPressMs + 60);
        DispatcherTimer.RunOnce(() => _hub.External(false, Now), TimeSpan.FromMilliseconds(ms));
    }

    private void ShowPermissions()
    {
        if (_permWin != null) { _permWin.Activate(); return; }
        _permWin = new PermissionWindow(
            () => MacAccessibility.Trusted, () => { MacAccessibility.RequestTrust(); MacSystem.OpenAccessibilitySettings(); },
            () => MacSystem.InputMonitoring, () => { MacSystem.RequestInputMonitoring(); MacSystem.OpenInputMonitoringSettings(); });
        _permWin.Closed += (_, _) =>
        {
            _permWin = null;
            CheckPermissions();
            if (_firstRunWin == null && _settingsWin == null) MacSystem.Deactivate();
        };
        MacSystem.Activate();
        _permWin.Show();
        _permWin.Activate();
    }

    private void ShowSettings()
    {
        if (_settingsWin != null) { MacSystem.Activate(); _settingsWin.Activate(); return; }
        _settingsWin = new SettingsWindow(_settings.Clone(), _layouts, _hub, ApplySettings, _router, LayoutProblems);
        _settingsWin.Closed += (_, _) => { _settingsWin = null; _hub.ApplySettings(_settings); OnPauseChanged(); AfterDialog(); };
        OnPauseChanged();
        MacSystem.Activate();
        _settingsWin.Show();
        _settingsWin.Activate();
    }

    private void ShowFirstRun(bool switchKnown = false)
    {
        if (_firstRunWin != null) { MacSystem.Activate(); _firstRunWin.Activate(); return; }
        if (_settingsWin != null) return;
        _firstRunWin = new FirstRunWindow(_settings.Clone(), _hub, _fb, switchKnown, () => Now, s =>
        {
            ApplySettings(s);
            _ctl.SetMode(s.General.StartMode == StartMode.Keyboard ? AppMode.Keyboard : AppMode.Desktop);
        }, () => Dispatcher.UIThread.Post(ShowSettings));
        _firstRunWin.Closed += (_, _) => { _firstRunWin = null; _hub.ApplySettings(_settings); OnPauseChanged(); AfterDialog(); };
        OnPauseChanged();
        MacSystem.Activate();
        _firstRunWin.Show();
        _firstRunWin.Activate();
    }

    /// <summary>Nach Einstellungen/Einrichtung den Fokus zurückgeben – sonst landen Eingaben bei Mouse Scan.</summary>
    private void AfterDialog()
    {
        if (_settingsWin == null && _firstRunWin == null && _permWin == null) MacSystem.Deactivate();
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
        _hub.ApplySettings(_settings);
        ApplyControllerSettings();
        ApplyFilterSettings();
        _dock.ApplyTheme(Views.Theme.For(_settings));
        MacAutostart.Sync(_settings.General.Autostart);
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
        if (msg != null) Notify(msg);
    }

    private void ShowUpdateItem()
    {
        var ready = UpdateService.ReadyVersion;
        _updateItem.IsVisible = ready != null;
        if (ready != null) _updateItem.Header = $"Update {ready} jetzt installieren (Neustart)";
    }

    private void InstallUpdateNow()
    {
        SaveWords();
        if (UpdateService.ApplyNowAndRestart(_settings)) return;
        Notify("Das Update ließ sich nicht installieren (siehe Protokoll).");
    }

    private void SaveWords()
    {
        try { _predictor.SaveUserWords(AppPaths.UserWordsFile); }
        catch (Exception ex) { Log.Error("Wörter speichern", ex); }
    }

    // ================================================================== Menüleiste

    private void CreateTray()
    {
        NativeMenuItem Item(string text, Action action)
        {
            var i = new NativeMenuItem(text);
            i.Click += (_, _) => action();
            return i;
        }

        var menu = new NativeMenu();
        menu.Add(Item("Einstellungen …", ShowSettings));
        menu.Add(Item("Einrichtung (mit dem Taster) …", () => ShowFirstRun()));
        menu.Add(Item("Erlaubnisse prüfen …", ShowPermissions));
        menu.Add(new NativeMenuItemSeparator());
        menu.Add(Item("Klicken (Bildschirm)", () => _ctl.SetMode(AppMode.Desktop)));
        menu.Add(Item("Schreiben (Tastatur)", () => _ctl.SetMode(AppMode.Keyboard)));
        menu.Add(Item("Ausblenden", () => _ctl.SetMode(AppMode.Sleep)));
        _pauseItem = Item("Pause (⌃⌥P)", TogglePause);
        _pauseItem.ToggleType = NativeMenuItemToggleType.CheckBox;
        menu.Add(_pauseItem);
        menu.Add(new NativeMenuItemSeparator());
        menu.Add(Item("Nach Updates suchen", () => _ = CheckUpdatesAsync(interactive: true)));
        _updateItem = Item("Update jetzt installieren (Neustart)", InstallUpdateNow);
        _updateItem.IsVisible = false;
        menu.Add(_updateItem);
        menu.Add(Item("Mouse Scan beenden", Quit));

        WindowIcon? icon = null;
        try
        {
            using var s = AssetLoader.Open(new Uri("avares://MouseScan/Assets/tray.png"));
            icon = new WindowIcon(s);
        }
        catch (Exception ex)
        {
            Log.Error("Menüleisten-Symbol", ex);
        }
        _tray = new TrayIcon { ToolTipText = "Mouse Scan", Menu = menu, Icon = icon, IsVisible = true };
        TrayIcon.SetIcons(this, new TrayIcons { _tray });
    }

    private void Quit()
    {
        _timer.Stop();
        _updateTimer.Stop();
        UpdateService.ApplyOnExit(_settings);
        SaveWords();
        _tap.Dispose();
        _pipe?.Dispose();
        StopControllers();
        _fb.Dispose();
        _tray.IsVisible = false;
        Log.Info("Beendet");
        _life?.Shutdown();
    }
}
