namespace MouseScan.Core.Input;

/// <summary>
/// Nimmt die Nachrichten aller eigenen Geräte entgegen (Pipe, Netzwerk, seriell) und merkt sich, was jedes Gerät
/// gerade gedrückt hält. Verliert ein Gerät die Verbindung, wird alles losgelassen – ein abgezogenes Kabel darf keinen
/// dauerhaft gedrückten Taster hinterlassen. Muss auf dem UI-Thread benutzt werden.
/// </summary>
public sealed class ExternalInputs
{
    private readonly InputRouter _router;
    private readonly HashSet<string> _switchSources = new();
    private readonly Dictionary<string, HashSet<string>> _signals = new();

    public ExternalInputs(InputRouter router) => _router = router;

    /// <summary>Haupttaster von außen (down/up/tap): gedrückt, solange irgendein Gerät ihn hält.</summary>
    public event Action<bool, TimeSpan>? Switch;
    /// <summary>Kurzer Druck des Haupttasters.</summary>
    public event Action<TimeSpan>? Tap;
    /// <summary>Direkt ausgelöste Aufgabe (pause, settings, mouse, keyboard, sleep, setup, quit, next, wake).</summary>
    public event Action<string, TimeSpan>? Action;

    public bool SwitchDown => _switchSources.Count > 0;

    public void Handle(string source, ProtocolCommand cmd, TimeSpan now)
    {
        switch (cmd.Kind)
        {
            case ProtocolKind.Switch:
                bool was = SwitchDown;
                if (cmd.Value > 0.5) _switchSources.Add(source); else _switchSources.Remove(source);
                if (was != SwitchDown) Switch?.Invoke(SwitchDown, now);
                break;
            case ProtocolKind.Tap:
                Tap?.Invoke(now);
                break;
            case ProtocolKind.Signal:
                if (!_signals.TryGetValue(source, out var set)) _signals[source] = set = new();
                if (Math.Abs(cmd.Value) > 1e-6) set.Add(cmd.Name); else set.Remove(cmd.Name);
                _router.Report(cmd.Name, cmd.Value, now);
                break;
            case ProtocolKind.Action when cmd.Name == "disconnect":
                Disconnect(source, now);
                break;
            case ProtocolKind.Action:
                Action?.Invoke(cmd.Name, now);
                break;
        }
    }

    private void Disconnect(string source, TimeSpan now)
    {
        if (_signals.Remove(source, out var held))
            foreach (var s in held) _router.Report(s, 0, now);
        if (_switchSources.Remove(source) && !SwitchDown) Switch?.Invoke(false, now);
    }
}
