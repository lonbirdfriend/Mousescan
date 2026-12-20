using System.IO.Pipes;
using MouseScan.Core.Scanning;
using MouseScan.Core.Settings;
using MouseScan.Mac.Native;
using MouseScan.Mac.Services;

namespace MouseScan.Mac.Platform;

/// <summary>Der Taster unter macOS: Event-Tap aus MouseScan.Mac.Native hinter der Schnittstelle der Fenster.</summary>
internal sealed class MacSwitchHub : ISwitchHub
{
    private readonly MacSwitchTap _tap;

    public MacSwitchHub(MacSwitchTap tap)
    {
        _tap = tap;
        _tap.Switch += (down, t) => RawSwitch?.Invoke(down, t);
    }

    public bool RawDown => _tap.RawDown;
    public event Action<bool, TimeSpan>? RawSwitch;
    public void BeginLearn(Action<LearnedSwitch> callback) => _tap.BeginLearn((k, c, n) => callback(new LearnedSwitch(k, c, n)));
    public void CancelLearn() => _tap.CancelLearn();
    public void ApplySettings(AppSettings s) => _tap.Configure(s);
}

/// <summary>Töne und Ansage – nur, wenn sie in den Einstellungen eingeschaltet sind.</summary>
internal sealed class MacFeedbackHub : IFeedback, IDisposable
{
    private readonly MacFeedback _impl;
    private readonly Func<AppSettings> _settings;

    public MacFeedbackHub(Func<AppSettings> settings)
    {
        _settings = settings;
        _impl = new MacFeedback(Path.Combine(AppPaths.DataDir, "sounds"));
    }

    public void Play(FeedbackKind kind)
    {
        if (_settings().Feedback.Sounds) _impl.Play(kind);
    }

    public void Speak(string text)
    {
        if (_settings().Feedback.Speech && !string.IsNullOrWhiteSpace(text)) _impl.Speak(text);
    }

    /// <summary>Ansage auch bei ausgeschalteter Sprachausgabe (z. B. „Mouse Scan bereit“ nach Rückfrage).</summary>
    public void SpeakAlways(string text) => _impl.Speak(text);

    public void Dispose() => _impl.Dispose();
}

/// <summary>
/// Lokale Schnittstelle für andere Programme (nur aktueller Benutzer) – wie unter Windows:
/// <c>MouseScan --signal tap</c> oder ein Skript schreibt down | up | tap | pause | settings | mouse | keyboard | sleep.
/// Unter macOS ist die „Named Pipe“ von .NET ein Unix-Socket im temporären Ordner.
/// </summary>
internal sealed class PipeBridge : IDisposable
{
    public const string PipeName = "MouseScan.Switch";
    private readonly CancellationTokenSource _cts = new();
    public event Action<string>? Command;

    public void Start() => _ = Task.Run(LoopAsync);

    private async Task LoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 4,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(_cts.Token);
                using var reader = new StreamReader(server);
                string? line;
                while ((line = await reader.ReadLineAsync(_cts.Token)) != null)
                {
                    var cmd = line.Trim().ToLowerInvariant();
                    if (cmd.Length > 0 && cmd.Length < 32) Command?.Invoke(cmd);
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
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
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
