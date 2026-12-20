using MouseScan.Core.Input;
using MouseScan.Core.Scanning;

namespace MouseScan.Core.Keyboard;

/// <summary>
/// Bedient die echte Tastatur wie ein Mensch mit einem Taster – für die bewegte Vorschau in der Einführung.
/// Er sieht nur, was auch der Mensch sieht (was gerade leuchtet), und drückt bzw. lässt los, sobald das Richtige
/// leuchtet. So zeigt die Vorschau genau die Tastatur und genau den Ablauf, den man später selbst erlebt.
/// Schreibt nur Buchstaben (keine Wortvorschläge – die zeigt die Seite danach).
/// </summary>
public sealed class TypingPilot
{
    private readonly AppController _app;
    private readonly string _text;
    private string _typed = "";
    private TimeSpan _downAt, _upAt;
    private readonly Queue<(TimeSpan At, bool Down)> _morse = new();

    /// <summary>So lange wartet der Pilot im Ruhezustand, bevor er (wieder) anfängt.</summary>
    public double StartDelayMs { get; init; } = 900;
    /// <summary>Wann im Schritt gehandelt wird (Anteil): man sieht das Feld erst leuchten, dann kommt der Druck.</summary>
    public double ReactAt { get; init; } = 0.5;

    public TypingPilot(AppController app, string text)
    {
        _app = app;
        _text = text;
        _app.Keyboard.TypeText += t => _typed += t;
    }

    public bool Down { get; private set; }
    public string Typed => _typed;
    public bool Done => _typed.Trim().Length >= _text.Length;

    private KeyboardController Kb => _app.Keyboard;

    /// <summary>Der nächste Buchstabe – null, wenn alles geschrieben ist.</summary>
    public string? Next => Done ? null : _text[Math.Min(_typed.Trim().Length, _text.Length - 1)].ToString();

    /// <summary>Einen Takt weiter: erst entscheiden (drücken/loslassen), dann die Tastatur laufen lassen.</summary>
    public void Tick(TimeSpan now)
    {
        if (Kb.IsMorse) MorseTick(now);
        else ScanTick(now);
        _app.Tick(now);
    }

    private void ScanTick(TimeSpan now)
    {
        var nav = Kb.Nav;
        var l = nav.Current;
        var target = Next;
        if (!Down)
        {
            if (target == null) return;
            if (!nav.IsOpen)
            {
                if ((now - _upAt).TotalMilliseconds >= StartDelayMs) Press(now);
                return;
            }
            if (nav.State == NavState.Scanning && l is { Held: false, Waiting: false } && OnTarget(l, now, target)) Press(now);
            return;
        }

        double held = (now - _downAt).TotalMilliseconds;
        if (held < 140) return;
        if (nav.State == NavState.Scanning && l is { Held: true })
        {
            // Gehaltene Ebene: loslassen, wenn das Richtige leuchtet.
            if (target != null && OnTarget(l, now, target)) Release(now);
            else if (target == null || l.Parked) Release(now);
            return;
        }
        Release(now);   // Druck hat schon gewählt (Ebene läuft von selbst bzw. Aktion ausgelöst)
    }

    private bool OnTarget(ScanLevel l, TimeSpan now, string target)
    {
        if (l.Current is not { } item || !Leads(item, target, 0)) return false;
        double into = (now - l.StepStart).TotalMilliseconds;
        double grace = l.Ring.GraceFor(_app.Settings.Timing.ReactionGraceMs) + 60;
        return into >= Math.Max(grace, l.StepDurationMs * ReactAt);
    }

    /// <summary>Führt dieses Feld (direkt oder über seine Unterfelder) zum Buchstaben?</summary>
    private static bool Leads(ScanItem item, string target, int depth)
    {
        if (item.IsNeutral) return false;
        if (!item.IsGroup) return item.Execute != null && string.Equals(item.Label, target, StringComparison.OrdinalIgnoreCase);
        if (depth >= 3) return false;
        try { return item.Children!().Any(c => Leads(c, target, depth + 1)); }
        catch { return false; }
    }

    // ------------------------------------------------------------------ Morse

    private void MorseTick(TimeSpan now)
    {
        if (_morse.Count == 0 && !Down && !Kb.Morse.Busy && Next is { } target
            && (now - _upAt).TotalMilliseconds >= StartDelayMs * 0.6 && MorseCode.CodeOf(target) is { } code)
        {
            var tm = _app.Settings.Keyboard.Morse.Timings(_app.Settings.Timing);
            // Punkt deutlich unter, Strich deutlich über der Grenze; Lücke deutlich kürzer als die Pause.
            int dot = Math.Max(60, Math.Min(170, tm.Dash / 2));
            int dash = tm.Dash + Math.Min(260, (tm.Command - tm.Dash) / 3);
            int gap = Math.Min(300, tm.Pause / 3);
            var t = now;
            foreach (char sym in code)
            {
                _morse.Enqueue((t, true));
                t += TimeSpan.FromMilliseconds(sym == MorseCode.Dot ? dot : dash);
                _morse.Enqueue((t, false));
                t += TimeSpan.FromMilliseconds(gap);
            }
        }
        while (_morse.Count > 0 && now >= _morse.Peek().At)
        {
            var (_, down) = _morse.Dequeue();
            if (down) Press(now); else Release(now);
        }
    }

    private void Press(TimeSpan now)
    {
        Down = true;
        _downAt = now;
        _app.OnEdge(SwitchEdge.Down, now);
    }

    private void Release(TimeSpan now)
    {
        Down = false;
        _upAt = now;
        _app.OnEdge(SwitchEdge.Up, now);
    }
}
