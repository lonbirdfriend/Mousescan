using System.IO.Pipes;
using MouseScan.Core.Input;
using MouseScan.Core.Scanning;
using MouseScan.Core.Settings;
using MouseScan.Mac.Native;
using MouseScan.Mac.Services;

namespace MouseScan.Mac.Platform;

/// <summary>
/// Der Taster unter macOS: Event-Tap aus MouseScan.Mac.Native hinter der Schnittstelle der Fenster.
/// „Gedrückt“ ist der Taster, solange einer seiner Wege gedrückt ist: die eingestellte Taste, ein Controller-Eingang
/// mit der Aufgabe „Taster“ (Router) oder ein Gerät/Programm über die Schnittstelle.
/// </summary>
internal sealed class MacSwitchHub : ISwitchHub
{
    private readonly MacSwitchTap _tap;
    private bool _tapDown, _routedDown, _externalDown, _published;

    public MacSwitchHub(MacSwitchTap tap)
    {
        _tap = tap;
        _tap.Switch += (down, t) => { _tapDown = down; Publish(t); };
        _tap.Signal += (id, name, down, t) =>
        {
            Router?.Describe(new SignalInfo(id, name, SignalKind.Button));
            Signal?.Invoke(id, down ? 1 : 0, t);
        };
    }

    public bool RawDown => _published;
    public event Action<bool, TimeSpan>? RawSwitch;

    /// <summary>Signal eines zusätzlichen Eingangs (Taste, Maustaste) – für den <see cref="InputRouter"/>. UI-Thread.</summary>
    public event Action<string, double, TimeSpan>? Signal;

    /// <summary>Der Router entscheidet, welche zusätzlichen Eingänge gebraucht werden.</summary>
    public InputRouter? Router { get; set; }

    /// <summary>Zuordnungen geändert, Monitor/Einlernen an oder aus: dem Event-Tap sagen, was er melden soll.</summary>
    public void UpdateBindings()
    {
        var r = Router;
        var bound = r == null ? Enumerable.Empty<string>()
            : r.Bindings.Where(b => b.Enabled && b.Role != InputRole.None
                && (b.Signal.StartsWith("key:", StringComparison.Ordinal) || b.Signal.StartsWith("mouse:", StringComparison.Ordinal)))
                .Select(b => b.Signal).ToList();
        _tap.ConfigureExtras(bound, r != null && r.Monitoring, r != null && r.Learning);
    }

    /// <summary>Zusätzlicher Eingang mit der Aufgabe „Taster“ (vom Router).</summary>
    public void Routed(bool down, TimeSpan at) { _routedDown = down; Publish(at); }

    /// <summary>Taster von außen (Pipe, Netzwerk, seriell).</summary>
    public void External(bool down, TimeSpan at) { _externalDown = down; Publish(at); }

    private void Publish(TimeSpan at)
    {
        bool down = _tapDown || _routedDown || _externalDown;
        if (down == _published) return;
        _published = down;
        RawSwitch?.Invoke(down, at);
    }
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
/// <c>MouseScan --signal tap</c> oder ein Skript schreibt Zeilen des Signal-Protokolls: down | up | tap,
/// <c>&lt;gerät&gt; down|up|0.7</c>, <c>action pause|settings|mouse|keyboard|sleep|…</c> (siehe docs/ERWEITERN.md).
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
                    // Die Zeile geht unverändert an das Protokoll (SignalProtocol) – Namen eigener Geräte inklusive.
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
