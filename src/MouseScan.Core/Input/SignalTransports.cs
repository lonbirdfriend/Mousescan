using System.IO.Ports;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace MouseScan.Core.Input;

/// <summary>
/// Lokale Netzwerk-Schnittstelle für eigene Geräte und Programme (Python, Node, Kamera-Software …).
/// <list type="bullet">
/// <item>Nur dieser Rechner: lauscht ausschließlich auf 127.0.0.1.</item>
/// <item>Jede Verbindung beginnt mit der Zeile „mousescan 1“. Das schließt Webseiten aus: Ein Browser kann nur
/// HTTP-Anfragen schicken, deren erste Zeile nie so aussieht – sonst könnte jede Webseite den Rechner steuern.</item>
/// <item>Danach eine Nachricht pro Zeile (<see cref="SignalProtocol"/>). Mouse Scan antwortet auf die Begrüßung mit
/// „ok mousescan 1“ und auf fehlerhafte Zeilen mit „fehler …“.</item>
/// </list>
/// </summary>
public sealed class SignalServer : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private TcpListener? _listener;
    private readonly Action<string, ProtocolCommand> _onCommand;
    private readonly Action<string>? _log;

    /// <param name="onCommand">(Quelle, Befehl) – kommt auf einem Hintergrund-Thread an.</param>
    public SignalServer(int port, Action<string, ProtocolCommand> onCommand, Action<string>? log = null)
    {
        Port = port;
        _onCommand = onCommand;
        _log = log;
    }

    public int Port { get; }
    public int Clients => _clients;
    private int _clients;

    public void Start()
    {
        _listener = new TcpListener(IPAddress.Loopback, Port);
        _listener.Start();
        _ = Task.Run(AcceptLoop);
    }

    private async Task AcceptLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                var client = await _listener!.AcceptTcpClientAsync(_cts.Token);
                _ = Task.Run(() => Serve(client));
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (Exception ex) { _log?.Invoke("Schnittstelle: " + ex.Message); await Task.Delay(500); }
        }
    }

    private async Task Serve(TcpClient client)
    {
        Interlocked.Increment(ref _clients);
        string source = "netz";
        try
        {
            using (client)
            {
                client.NoDelay = true;
                if (client.Client.RemoteEndPoint is IPEndPoint ep && !IPAddress.IsLoopback(ep.Address)) return;
                var stream = client.GetStream();
                using var reader = new StreamReader(stream, new UTF8Encoding(false));
                using var writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
                using var helloTimeout = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
                helloTimeout.CancelAfter(TimeSpan.FromSeconds(10));
                var first = await reader.ReadLineAsync(helloTimeout.Token);
                if (first == null || SignalProtocol.LooksLikeHttp(first) || !SignalProtocol.IsHello(first))
                {
                    if (first != null && !SignalProtocol.LooksLikeHttp(first))
                        await writer.WriteLineAsync("fehler erste Zeile muss \"mousescan 1\" sein");
                    return;
                }
                var parts = first.Trim().Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 3) source = parts[2];
                await writer.WriteLineAsync($"ok mousescan {SignalProtocol.Version}");
                _log?.Invoke($"Schnittstelle: Gerät verbunden ({source})");
                string? line;
                while ((line = await reader.ReadLineAsync(_cts.Token)) != null)
                {
                    if (line.Length > 200) { await writer.WriteLineAsync("fehler zeile zu lang"); continue; }
                    var cmd = SignalProtocol.Parse(line);
                    if (cmd.Kind == ProtocolKind.Invalid) await writer.WriteLineAsync("fehler " + cmd.Error);
                    else if (cmd.Kind != ProtocolKind.Ignore) _onCommand(source, cmd);
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException) { }
        catch (Exception ex) { _log?.Invoke("Schnittstelle: " + ex.Message); }
        finally
        {
            Interlocked.Decrement(ref _clients);
            // Ein Gerät, das die Verbindung verliert, darf keinen gedrückten Taster hinterlassen.
            _onCommand(source, new ProtocolCommand(ProtocolKind.Action, "disconnect"));
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _listener?.Stop(); } catch { /* egal */ }
    }
}

/// <summary>
/// Liest Signale von einem seriellen Anschluss (Arduino, ESP32 …) – dasselbe Textprotokoll, eine Nachricht pro Zeile
/// (ohne Begrüßung). Verbindet sich nach dem Abziehen des Geräts von selbst wieder.
/// </summary>
public sealed class SerialSignalSource : IDisposable
{
    private readonly SerialDevice _device;
    private readonly Action<string, ProtocolCommand> _onCommand;
    private readonly Action<string>? _log;
    private readonly CancellationTokenSource _cts = new();

    public SerialSignalSource(SerialDevice device, Action<string, ProtocolCommand> onCommand, Action<string>? log = null)
    {
        _device = device;
        _onCommand = onCommand;
        _log = log;
    }

    public bool Connected { get; private set; }

    public static string[] AvailablePorts()
    {
        try { return SerialPort.GetPortNames().OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray(); }
        catch { return Array.Empty<string>(); }
    }

    public void Start() => _ = Task.Run(Loop);

    private async Task Loop()
    {
        bool reported = false;
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                using var port = new SerialPort(_device.Port, _device.Baud) { NewLine = "\n", ReadTimeout = 500, DtrEnable = true, Encoding = Encoding.UTF8 };
                port.Open();
                Connected = true;
                reported = false;
                _log?.Invoke($"Serielles Gerät verbunden: {_device.Port}");
                while (!_cts.IsCancellationRequested)
                {
                    string line;
                    try { line = port.ReadLine(); }
                    catch (TimeoutException) { continue; }
                    var cmd = SignalProtocol.Parse(line.TrimEnd('\r'));
                    if (cmd.Kind is not (ProtocolKind.Invalid or ProtocolKind.Ignore)) _onCommand(_device.Port, cmd);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            {
                if (!reported) _log?.Invoke($"Serielles Gerät {_device.Port}: {ex.Message}");
                reported = true;
            }
            if (Connected)
            {
                Connected = false;
                _onCommand(_device.Port, new ProtocolCommand(ProtocolKind.Action, "disconnect"));
            }
            try { await Task.Delay(2000, _cts.Token); } catch (OperationCanceledException) { break; }
        }
    }

    public void Dispose() => _cts.Cancel();
}
