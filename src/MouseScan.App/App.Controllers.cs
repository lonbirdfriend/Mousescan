using System.Diagnostics;
using System.IO;
using MouseScan.App.Services;
using MouseScan.App.Views;
using MouseScan.Core;
using MouseScan.Core.Input;
using MouseScan.Core.Keyboard;
using MouseScan.Core.Mouse;

namespace MouseScan.App;

/// <summary>
/// Zusätzliche Eingänge (Controller) und eigene Tastaturen: Treiber starten, Signale an den <see cref="InputRouter"/>,
/// Aufgaben ausführen, Tastatur-Dateien bei Änderungen neu laden.
/// </summary>
internal sealed partial class App
{
    private InputRouter _router = null!;
    private ExternalInputs _ext = null!;
    private readonly JoystickDriver _joy = new();
    private SignalServer? _server;
    private readonly List<SerialSignalSource> _serial = new();
    private string _transportKey = "";
    private double _moveX, _moveY, _scrollAcc;
    private TimeSpan _lastPointerTick;
    private FileSystemWatcher? _layoutWatcher;
    private System.Windows.Threading.DispatcherTimer? _layoutReload;

    /// <summary>Für die Einstellungen: Monitor und Einlernen.</summary>
    internal InputRouter Router => _router;
    internal IReadOnlyCollection<string> JoystickNames => _joy.DeviceNames;
    internal List<LayoutProblem> LayoutProblems { get; private set; } = new();

    private void StartControllers()
    {
        _router = new InputRouter(_settings.Controllers);
        _hub.Router = _router;
        _hub.Signal += (id, v, at) => _router.Report(id, v, at);
        _router.SwitchChanged += (d, at) => _hub.Routed(d, at);
        _router.Triggered += OnRole;
        _ext = new ExternalInputs(_router);
        _ext.Switch += (d, at) => _hub.External(d, at);
        _ext.Tap += _ => ExternalTap();
        _ext.Action += (name, _) => OnExternalAction(name);
        _hub.UpdateBindings();
        RestartTransports();
    }

    private void ApplyControllerSettings()
    {
        _router.Configure(_settings.Controllers);
        _hub.UpdateBindings();
        RestartTransports();
    }

    /// <summary>Netzwerk-Schnittstelle und serielle Geräte nur neu starten, wenn sich daran etwas geändert hat.</summary>
    private void RestartTransports()
    {
        var c = _settings.Controllers;
        string key = $"{c.ApiEnabled}:{c.ApiPort}:" + string.Join(",", c.Serial.Where(s => s.Enabled).Select(s => s.Port + "@" + s.Baud));
        if (key == _transportKey) return;
        _transportKey = key;
        StopTransports();
        void Deliver(string source, ProtocolCommand cmd) => Dispatcher.BeginInvoke(() => _ext.Handle(source, cmd, Now));
        if (c.ApiEnabled)
        {
            try
            {
                _server = new SignalServer(c.ApiPort, Deliver, Log.Info);
                _server.Start();
                Log.Info($"Schnittstelle offen: 127.0.0.1:{c.ApiPort}");
            }
            catch (Exception ex)
            {
                _server = null;
                Log.Error($"Schnittstelle auf Port {c.ApiPort} nicht möglich", ex);
            }
        }
        foreach (var dev in c.Serial.Where(s => s.Enabled && !string.IsNullOrWhiteSpace(s.Port)))
        {
            var src = new SerialSignalSource(dev, Deliver, Log.Info);
            src.Start();
            _serial.Add(src);
        }
    }

    private void StopTransports()
    {
        _server?.Dispose();
        _server = null;
        foreach (var s in _serial) s.Dispose();
        _serial.Clear();
    }

    private void StopControllers()
    {
        StopTransports();
        _layoutWatcher?.Dispose();
    }

    private void TickControllers(TimeSpan now)
    {
        _joy.Poll(_router, now);
        _router.Tick(now);

        // Achsen als Maus: Geschwindigkeit in Bewegung umsetzen (Bruchteile sammeln, damit langsames Bewegen möglich ist).
        double dt = Math.Clamp((now - _lastPointerTick).TotalSeconds, 0, 0.1);
        _lastPointerTick = now;
        if (!_router.HasPointer || Paused || _ctl.Mode == AppMode.Sleep) { _moveX = _moveY = _scrollAcc = 0; return; }
        var (vx, vy, vs) = _router.PointerVelocity();
        _moveX += vx * dt;
        _moveY += vy * dt;
        _scrollAcc += vs * dt;
        int dx = (int)_moveX, dy = (int)_moveY, ds = (int)_scrollAcc;
        _moveX -= dx; _moveY -= dy; _scrollAcc -= ds;
        // Achse „nach oben“ (positiv) bewegt den Zeiger nach oben – Bildschirmkoordinaten zählen nach unten.
        if (dx != 0 || dy != 0) InputInjector.MoveBy(dx, -dy);
        if (ds != 0) InputInjector.Wheel(ds);
    }

    /// <summary>Aufgabe eines zusätzlichen Eingangs. In der Pause wirkt nur „Pause“ (damit man wieder herauskommt).</summary>
    private void OnRole(InputRole role, string? arg, TimeSpan at)
    {
        if (Paused && role != InputRole.Pause) return;
        Log.Info($"Controller: {role}{(arg != null ? " " + arg : "")}");
        switch (role)
        {
            case InputRole.Next: _ctl.Next(Now, Paused); break;
            case InputRole.Pause: TogglePause(); break;
            case InputRole.Settings: ShowSettings(); break;
            case InputRole.Mouse: _ctl.SetMode(AppMode.Desktop); break;
            case InputRole.Keyboard: _ctl.SetMode(AppMode.Keyboard); break;
            case InputRole.Hide:
                if (_ctl.Mode == AppMode.Sleep) _ctl.Wake(); else _ctl.SetMode(AppMode.Sleep);
                break;
            case InputRole.Click:
                var kind = Enum.TryParse<ClickKind>(arg, true, out var k) && k is ClickKind.Left or ClickKind.Right or ClickKind.Double or ClickKind.Middle ? k : ClickKind.Left;
                if (Interop.Native.GetCursorPos(out var p)) InputInjector.Click(kind, p.X, p.Y);
                break;
            case InputRole.Hotkey:
                if (KeyChord.Parse(arg) is { } chord) InputInjector.Hotkey(chord);
                break;
            case InputRole.Text:
                if (!string.IsNullOrEmpty(arg)) InputInjector.TypeText(arg);
                break;
        }
    }

    /// <summary>Webseite einer eigenen Tastatur öffnen – nur http, https und mailto.</summary>
    private static void OpenUrl(string url)
    {
        if (!LayoutValidator.IsAllowedUrl(url)) return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Error("Adresse öffnen: " + url, ex); }
    }

    // ------------------------------------------------------------------ eigene Tastaturen

    /// <summary>Tastatur-Dateien beobachten: Wer eine Tastatur baut, sieht jede gespeicherte Änderung sofort.</summary>
    private void WatchLayouts()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.LayoutsDir);
            _layoutWatcher = new FileSystemWatcher(AppPaths.LayoutsDir)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
            };
            FileSystemEventHandler h = (_, _) => Dispatcher.BeginInvoke(ScheduleLayoutReload);
            _layoutWatcher.Changed += h;
            _layoutWatcher.Created += h;
            _layoutWatcher.Deleted += h;
            _layoutWatcher.Renamed += (_, _) => Dispatcher.BeginInvoke(ScheduleLayoutReload);
            _layoutWatcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) { Log.Error("Tastatur-Ordner beobachten", ex); }
    }

    private void ScheduleLayoutReload()
    {
        // Editoren speichern oft in mehreren Schritten – kurz warten, dann einmal laden.
        _layoutReload ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _layoutReload.Stop();
        _layoutReload.Tick -= OnLayoutReload;
        _layoutReload.Tick += OnLayoutReload;
        _layoutReload.Start();
    }

    private void OnLayoutReload(object? sender, EventArgs e)
    {
        _layoutReload!.Stop();
        ReloadLayouts();
    }

    internal void ReloadLayouts()
    {
        _layouts = LayoutStore.LoadAll(AppPaths.LayoutsDir, out var problems);
        LayoutProblems = problems;
        foreach (var p in problems) Log.Info("Tastatur: " + p);
        DockView.ForgetImages();
        _ctl.Keyboard.Layers = _layouts;
        bool idle = _ctl.Keyboard.Idle;
        _ctl.Keyboard.Layout = LayoutStore.For(_layouts, _settings.Keyboard);
        if (!idle) _ctl.Keyboard.Abort();
        _dirty = true;
        Log.Info($"Tastaturen neu geladen ({_layouts.Count(l => l.SourceFile != null)} eigene)");
    }
}
