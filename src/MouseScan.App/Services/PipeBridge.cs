using System.IO.Pipes;

namespace MouseScan.App.Services;

/// <summary>
/// Lokale Schnittstelle für andere Programme (nur aktueller Benutzer, nicht übers Netz).
/// Zeilenbasiertes Protokoll (siehe <see cref="MouseScan.Core.Input.SignalProtocol"/>): down | up | tap | pause |
/// settings | mouse | keyboard | sleep | next | &lt;name&gt; down|up|wert (eigene Geräte)
///
/// Beispiele:
///   MouseScan.exe --signal tap
///   PowerShell / AutoHotkey / Stream Deck / Arduino-Brücke → Named Pipe „MouseScan.Switch“
/// </summary>
internal sealed class PipeBridge : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    public event Action<string>? Command;

    public void Start() => _ = Task.Run(LoopAsync);

    private async Task LoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(AppPaths.PipeName, PipeDirection.In, 4,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(_cts.Token);
                using var reader = new StreamReader(server);
                string? line;
                while ((line = await reader.ReadLineAsync(_cts.Token)) != null)
                {
                    var cmd = line.Trim();
                    if (cmd.Length > 0 && cmd.Length <= 200) Command?.Invoke(cmd);
                }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                Log.Error("Pipe", ex);
                await Task.Delay(1000);
            }
        }
    }

    public static bool Send(string command)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", AppPaths.PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect(1500);
            using var w = new StreamWriter(client) { AutoFlush = true };
            w.WriteLine(command);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose() => _cts.Cancel();
}
