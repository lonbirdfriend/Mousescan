using MouseScan.Core.Scanning;
using MouseScan.Core.Settings;

namespace MouseScan.Core.Keyboard;

/// <summary>
/// Schreiben mit Morsezeichen und einem Taster:
/// <list type="bullet">
/// <item>kurz drücken (kürzer als <see cref="TimingSettings.TapMaxMs"/>) = Punkt ·, länger = Strich −</item>
/// <item>eine Pause (<see cref="MorseSettings.PauseMs"/>) schreibt den Buchstaben, eine längere
///   (<see cref="MorseSettings.WordPauseMs"/>) das Leerzeichen – wie die Wortpause beim Funken</item>
/// <item>sechs Punkte („Irrung“) löschen das letzte Zeichen</item>
/// <item>lange halten (<see cref="MorseSettings.CommandHoldMs"/>): die Befehle laufen – Leerzeichen · Löschen ·
///   Wörter · Enter … –, Loslassen nimmt (dieselbe Regel wie überall). Ein angefangener Buchstabe wird vorher
///   geschrieben; „Löschen“ nimmt ihn also wieder zurück.</item>
/// </list>
/// Geschrieben wird über die Tastatur (<see cref="KeyboardController"/>): Großschreibung, Wortvorschläge und das
/// Mitschreiben gelten wie bei der Wortampel.
/// </summary>
public sealed class MorseInput
{
    private readonly KeyboardController _kb;
    private TimeSpan? _pressAt;
    private TimeSpan _releasedAt;
    private bool _dashShown;
    /// <summary>Ein Buchstabe wurde geschrieben – kommt nichts mehr, folgt nach der Wortpause das Leerzeichen.</summary>
    private bool _wordGapArmed;

    internal MorseInput(KeyboardController kb) => _kb = kb;

    private AppSettings S => _kb.Settings;
    private int DashMs => S.Timing.TapMaxMs;

    /// <summary>Die bisher eingegebenen Zeichen des angefangenen Buchstabens („.-“).</summary>
    public string Code { get; private set; } = "";
    public bool Pressing => _pressAt != null;
    /// <summary>Es ist etwas angefangen (Taster gedrückt oder Zeichen eingegeben).</summary>
    public bool Busy => Pressing || Code.Length > 0;
    /// <summary>Zuletzt geschriebenes Zeichen (für die Anzeige).</summary>
    public string LastWritten { get; private set; } = "";
    /// <summary>Zuletzt eingegebener Code ergab kein Zeichen.</summary>
    public bool LastWasUnknown { get; private set; }

    public event Action? Changed;
    public event Action<FeedbackKind>? Feedback;

    /// <summary>Was der gerade gehaltene Druck beim Loslassen wäre: Punkt oder Strich (null = nicht gedrückt).</summary>
    public char? PressSymbol(TimeSpan now) =>
        _pressAt is { } t ? (now - t).TotalMilliseconds < DashMs ? MorseCode.Dot : MorseCode.Dash : null;

    /// <summary>Code samt dem gerade gehaltenen Druck – so sieht man schon beim Drücken, wo man landet.</summary>
    public string CodeWithPress(TimeSpan now) => Code + (PressSymbol(now) is { } c ? c.ToString() : "");

    /// <summary>0..1: Ablauf der Pause, nach der der Buchstabe geschrieben wird.</summary>
    public double PauseProgress(TimeSpan now) =>
        Pressing || Code.Length == 0 ? 0 : Math.Clamp((now - _releasedAt).TotalMilliseconds / S.Keyboard.Morse.PauseMs, 0, 1);

    /// <summary>0..1: Ablauf der Wortpause (danach kommt das Leerzeichen); 0, wenn keine läuft.</summary>
    public double WordPauseProgress(TimeSpan now)
    {
        var m = S.Keyboard.Morse;
        if (!_wordGapArmed || Pressing || Code.Length > 0 || m.WordPauseMs <= 0) return 0;
        double span = Math.Max(1, m.WordPauseMs - m.PauseMs);
        return Math.Clamp(((now - _releasedAt).TotalMilliseconds - m.PauseMs) / span, 0, 1);
    }

    /// <summary>0..1: Ab dem Strich – wie weit es noch bis zu den Befehlen ist.</summary>
    public double CommandProgress(TimeSpan now)
    {
        if (_pressAt is not { } t) return 0;
        double held = (now - t).TotalMilliseconds;
        double span = Math.Max(1, S.Keyboard.Morse.CommandHoldMs - DashMs);
        return Math.Clamp((held - DashMs) / span, 0, 1);
    }

    internal void OnDown(TimeSpan now)
    {
        _pressAt = now;
        _dashShown = false;
        _wordGapArmed = false;
        LastWasUnknown = false;
        Changed?.Invoke();
    }

    internal void OnUp(TimeSpan now)
    {
        if (_pressAt is not { } t) return;
        _pressAt = null;
        char symbol = (now - t).TotalMilliseconds < DashMs ? MorseCode.Dot : MorseCode.Dash;
        Code += symbol;
        _releasedAt = now;
        // Kein Zeichen beginnt so: gleich abbrechen statt auf die Pause zu warten.
        if (!MorseCode.CanContinue(Code)) Commit();
        else Feedback?.Invoke(FeedbackKind.Step);
        Changed?.Invoke();
    }

    internal void Tick(TimeSpan now)
    {
        if (_pressAt is { } t)
        {
            double held = (now - t).TotalMilliseconds;
            if (!_dashShown && held >= DashMs)
            {
                _dashShown = true;          // ab hier wird es ein Strich – die Anzeige wechselt
                Feedback?.Invoke(FeedbackKind.Threshold);
                Changed?.Invoke();
            }
            if (held >= S.Keyboard.Morse.CommandHoldMs)
            {
                _pressAt = null;
                Commit();
                _wordGapArmed = false;
                _kb.OpenMorseCommands(now);
            }
            return;
        }
        if (Code.Length > 0 && (now - _releasedAt).TotalMilliseconds >= S.Keyboard.Morse.PauseMs) Commit();
        else if (_wordGapArmed && Code.Length == 0 && S.Keyboard.Morse.WordPauseMs > 0
                 && (now - _releasedAt).TotalMilliseconds >= S.Keyboard.Morse.WordPauseMs)
        {
            _wordGapArmed = false;
            _kb.MorseSpace();
            LastWritten = " ";
            Feedback?.Invoke(FeedbackKind.Select);
            Changed?.Invoke();
        }
    }

    /// <summary>Den angefangenen Buchstaben jetzt schreiben.</summary>
    public void Commit()
    {
        if (Code.Length == 0) return;
        if (MorseCode.IsError(Code))
        {
            Code = "";
            _wordGapArmed = false;
            _kb.MorseBackspace();
            LastWritten = "⌫";
            Feedback?.Invoke(FeedbackKind.Select);
            Changed?.Invoke();
            return;
        }
        var text = MorseCode.Lookup(Code);
        Code = "";
        if (text == null)
        {
            LastWasUnknown = true;
            Feedback?.Invoke(FeedbackKind.Cancel);
        }
        else
        {
            _kb.WriteMorse(text);
            LastWritten = text;
            // Nach Buchstaben und Ziffern kann ein Wort zu Ende sein; nach Satzzeichen nicht (dort folgt das Leerzeichen von Hand).
            _wordGapArmed = char.IsLetterOrDigit(text[0]);
            Feedback?.Invoke(FeedbackKind.Select);
        }
        Changed?.Invoke();
    }

    /// <summary>Alles Angefangene verwerfen (Moduswechsel, Pause).</summary>
    public void Reset()
    {
        bool had = Busy;
        _pressAt = null;
        Code = "";
        _wordGapArmed = false;
        LastWasUnknown = false;
        if (had) Changed?.Invoke();
    }
}
