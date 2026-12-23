using MouseScan.Core.Settings;

namespace MouseScan.Mac.Platform;

/// <summary>Ein eingelernter Taster (Art, Code, Anzeigename).</summary>
public sealed record LearnedSwitch(SwitchSourceKind Kind, int Code, string DisplayName);

/// <summary>
/// Was die Fenster (Einrichtung, Einstellungen) vom Taster wissen müssen. Unter macOS liefert das ein Event-Tap
/// (MouseScan.Mac.Native); für Bilder und Tests reicht eine leere Umsetzung.
/// </summary>
public interface ISwitchHub
{
    /// <summary>Ist der Taster gerade gedrückt (ungefiltert)?</summary>
    bool RawDown { get; }

    /// <summary>Taster gedrückt (true) / losgelassen (false), mit Zeitpunkt der App-Uhr. Kommt auf dem UI-Thread an.</summary>
    event Action<bool, TimeSpan>? RawSwitch;

    /// <summary>Auf einen beliebigen Taster lauschen; der Rückruf kommt auf dem UI-Thread.</summary>
    void BeginLearn(Action<LearnedSwitch> callback);
    void CancelLearn();

    /// <summary>Einstellungen übernehmen (welcher Taster abgefangen wird).</summary>
    void ApplySettings(AppSettings s);

    /// <summary>Controller-Zuordnungen, Monitor oder Einlernen geändert: zusätzliche Eingänge neu einstellen.</summary>
    void UpdateBindings() { }
}

/// <summary>Taster-Ersatz ohne Funktion – für Bilder und das Ausprobieren der Fenster unter Windows.</summary>
public sealed class NullSwitchHub : ISwitchHub
{
    public bool RawDown => false;
    public event Action<bool, TimeSpan>? RawSwitch { add { } remove { } }
    public void BeginLearn(Action<LearnedSwitch> callback) { }
    public void CancelLearn() { }
    public void ApplySettings(AppSettings s) { }
}

/// <summary>Töne und Ansage (unter macOS: Systemklänge und die Sprachausgabe).</summary>
public interface IFeedback
{
    void Play(MouseScan.Core.Scanning.FeedbackKind kind);
    void Speak(string text);
}
