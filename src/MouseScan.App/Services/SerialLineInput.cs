using System.IO.Ports;
using MouseScan.Core.Settings;

namespace MouseScan.App.Services;

/// <summary>
/// Taster an einem COM-Anschluss (auch USB-Seriell-Adapter): Viele ältere Taster-Interfaces und Eigenbauten schließen
/// einfach eine Steuerleitung kurz (DTR/RTS → CTS, DSR oder DCD). DTR und RTS werden deshalb eingeschaltet, die
/// Eingangsleitungen laufend gelesen. Beim Einlernen werden alle freien Anschlüsse geöffnet, sonst nur der eingestellte.
/// Läuft auf einem eigenen Thread – das Öffnen mancher Anschlüsse (Bluetooth) dauert.
/// </summary>
internal sealed class SerialLineInput : IDisposable
{
    private readonly object _gate = new();
    private readonly Dictionary<string, SerialPort> _open = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, byte> _last = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _retry = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _opening = new(StringComparer.OrdinalIgnoreCase);
    private volatile bool _all;
    private volatile string? _port;
    private volatile bool _stop;
    private Thread? _thread;
    private DateTime _nextNames = DateTime.MinValue;
    private string[] _names = Array.Empty<string>();

    /// <summary>Zustand der Eingangsleitungen (<see cref="DeviceSignal.LineCts"/> …) hat sich geändert. Eigener Thread.</summary>
    public event Action<string, byte>? Lines;

    /// <summary>Was gelesen wird: alle Anschlüsse (Einlernen), ein bestimmter oder keiner.</summary>
    public void Configure(bool all, string? port)
    {
        _all = all;
        _port = string.IsNullOrWhiteSpace(port) ? null : port;
        if ((all || _port != null) && _thread == null)
        {
            _thread = new Thread(Run) { IsBackground = true, Name = "MouseScan-COM" };
            _thread.Start();
        }
    }

    private void Run()
    {
        while (!_stop)
        {
            try { Step(); }
            catch (Exception ex) { Log.Error("COM-Taster", ex); }
            Thread.Sleep(8);
        }
        lock (_gate) foreach (var p in _open.Values) Close(p);
    }

    private void Step()
    {
        var want = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (_all)
        {
            if (DateTime.UtcNow >= _nextNames)
            {
                _nextNames = DateTime.UtcNow.AddSeconds(3);
                try { _names = SerialPort.GetPortNames(); } catch { _names = Array.Empty<string>(); }
            }
            want.UnionWith(_names);
        }
        if (_port is { } one) want.Add(one);

        List<(string, SerialPort)> read;
        lock (_gate)
        {
            foreach (var name in _open.Keys.Where(n => !want.Contains(n)).ToList())
            {
                Close(_open[name]);
                _open.Remove(name);
                _last.Remove(name);
            }
            foreach (var name in want)
            {
                if (_open.ContainsKey(name) || _opening.Contains(name)) continue;
                if (_retry.TryGetValue(name, out var at) && DateTime.UtcNow < at) continue;
                _opening.Add(name);
                string n = name;
                Task.Run(() => OpenPort(n));
            }
            read = _open.Select(kv => (kv.Key, kv.Value)).ToList();
        }

        foreach (var (name, port) in read)
        {
            byte lines;
            try
            {
                lines = (byte)((port.CtsHolding ? DeviceSignal.LineCts : 0) | (port.DsrHolding ? DeviceSignal.LineDsr : 0)
                               | (port.CDHolding ? DeviceSignal.LineDcd : 0));
            }
            catch
            {
                lock (_gate) { Close(port); _open.Remove(name); _last.Remove(name); _retry[name] = DateTime.UtcNow.AddSeconds(3); }
                continue;
            }
            bool changed;
            lock (_gate) { changed = !_last.TryGetValue(name, out var old) || old != lines; _last[name] = lines; }
            if (changed) Lines?.Invoke(name, lines);
        }
    }

    private void OpenPort(string name)
    {
        SerialPort? p = null;
        try
        {
            p = new SerialPort(name) { DtrEnable = true, RtsEnable = true, ReadTimeout = 100, WriteTimeout = 100 };
            p.Open();
            lock (_gate)
            {
                _opening.Remove(name);
                if (_stop) { Close(p); return; }
                _open[name] = p;
            }
        }
        catch
        {
            if (p != null) Close(p);
            lock (_gate) { _opening.Remove(name); _retry[name] = DateTime.UtcNow.AddSeconds(_all ? 3 : 2); }
        }
    }

    private static void Close(SerialPort p)
    {
        try { p.Close(); p.Dispose(); } catch { /* egal */ }
    }

    public void Dispose()
    {
        _stop = true;
        _thread?.Join(500);
    }
}
