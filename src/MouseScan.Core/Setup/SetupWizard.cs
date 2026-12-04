using MouseScan.Core.Scanning;
using MouseScan.Core.Settings;

namespace MouseScan.Core.Setup;

/// <summary>Tempo-Vorgaben: Scan-Takt, Zusatzzeit erstes Feld, „kurz tippen“ und Linien-Durchlaufzeit gehören zusammen.</summary>
public static class SpeedPresets
{
    public sealed record Preset(string Id, string Name, int StepMs, int FirstExtraMs, int TapMaxMs, double SweepSeconds);

    public static readonly Preset Slow = new("slow", "Langsam", 1600, 600, 700, 11);
    public static readonly Preset Medium = new("medium", "Mittel", 1000, 400, 500, 7);
    public static readonly Preset Fast = new("fast", "Schnell", 650, 250, 350, 4.5);
    public static readonly IReadOnlyList<Preset> All = new[] { Slow, Medium, Fast };

    public static void Apply(AppSettings s, Preset p)
    {
        s.Timing.StepMs = p.StepMs;
        s.Timing.FirstItemExtraMs = p.FirstExtraMs;
        s.Timing.TapMaxMs = p.TapMaxMs;
        s.Mouse.SweepSeconds = p.SweepSeconds;
    }
}

/// <summary>Reaktionstest: aus gemessenen Reaktionszeiten passende Zeiten vorschlagen.</summary>
public static class Calibration
{
    public const int Trials = 6;

    public sealed record Result(AppSettings Settings, double MedianMs, double FastestMs, double SlowestMs);

    public static Result Suggest(AppSettings current, IReadOnlyList<double> timesMs, int falseStarts)
    {
        var sorted = timesMs.OrderBy(t => t).ToList();
        int n = sorted.Count;
        double median = n == 0 ? 500 : n % 2 == 1 ? sorted[n / 2] : (sorted[n / 2 - 1] + sorted[n / 2]) / 2;
        double fastest = n == 0 ? median : sorted[0], slowest = n == 0 ? median : sorted[^1];
        double spread = slowest - fastest;

        var r = current.Clone();
        r.Timing.StepMs = Round(Math.Clamp(median * 2.2 + 350, 600, 4000), 50);
        r.Timing.FirstItemExtraMs = Round(Math.Clamp(median * 0.8, 200, 1500), 50);
        r.Timing.TapMaxMs = Round(Math.Clamp(median * 1.1 + 150, 350, 1200), 50);
        r.Timing.ReactionGraceMs = Round(Math.Clamp(spread * 0.6, 60, Math.Min(400, r.Timing.StepMs / 2)), 10);
        r.Timing.IgnoreRepeatMs = Math.Max(r.Timing.IgnoreRepeatMs, falseStarts >= 2 ? 300 : 150);
        r.Mouse.SweepSeconds = Math.Round(Math.Clamp(median / 100.0 + 4, 4, 16) * 2) / 2;
        return new Result(r, median, fastest, slowest);
    }

    private static int Round(double v, int step) => (int)(Math.Round(v / step) * step);
}

public enum SetupStep
{
    /// <summary>Taster einlernen: einmal drücken, zum Bestätigen noch einmal.</summary>
    Switch,
    Speed,
    /// <summary>Reaktionstest: Das Feld wird grün – drücken.</summary>
    Measure,
    MeasureResult,
    Style,
    Autostart,
    Done,
}

public enum SetupResult { Open, Finished, Cancelled }

/// <param name="Current">Entspricht dem, was gerade eingestellt ist.</param>
public sealed record SetupOption(string Id, string Title, string Text, bool Current = false);

/// <summary>
/// Die Einrichtung – vollständig mit <b>einem</b> Taster bedienbar, damit sie niemand anderes übernehmen muss.
/// Es gilt nur eine Regel: Die Auswahl läuft langsam von selbst durch, Drücken nimmt, was gerade leuchtet.
/// (Kein Halten nötig – wer hier beginnt, kennt die Bedienung noch nicht.)
///
/// Ablauf: Taster drücken (und bestätigen) → Tempo → Bedienung → Autostart → Los geht's.
/// Reine Zustandsmaschine ohne eigene Uhr; die Oberfläche ruft <see cref="Tick"/>, <see cref="OnPress"/> und
/// <see cref="OnLearned"/> auf.
/// </summary>
public sealed class SetupWizard
{
    private readonly Func<int, int, int> _random;
    private readonly bool _allowCancel;
    private readonly List<double> _times = new();
    private List<SetupOption> _options = new();
    private (SwitchSourceKind Kind, int Code)? _candidate;
    private TimeSpan _scanStart;
    private TimeSpan _enteredAt;
    private TimeSpan _lastPress = TimeSpan.MinValue;
    private TimeSpan _greenAt;
    private int _falseStarts;
    private Calibration.Result? _measured;

    /// <param name="working">Arbeitskopie der Einstellungen – wird erst mit „Los geht's“ übernommen.</param>
    /// <param name="switchKnown">Der Taster funktioniert bereits (Einrichtung wurde mit ihm geöffnet): Das Einlernen
    /// wird übersprungen, und es gibt „Abbrechen“.</param>
    /// <param name="random">Zufallszahl im Bereich [min, max) – für die Wartezeit im Reaktionstest.</param>
    public SetupWizard(AppSettings working, bool switchKnown, TimeSpan now, Func<int, int, int>? random = null)
    {
        Settings = working;
        _allowCancel = switchKnown;
        var rnd = new Random();
        _random = random ?? rnd.Next;
        Enter(switchKnown ? SetupStep.Speed : SetupStep.Switch, now);
    }

    public AppSettings Settings { get; }
    public SetupStep Step { get; private set; }
    public SetupResult Result { get; private set; } = SetupResult.Open;
    public IReadOnlyList<SetupOption> Options => _options;
    /// <summary>Das gerade markierte Feld (−1: keines, z. B. beim Einlernen).</summary>
    public int Highlight { get; private set; } = -1;

    /// <summary>Eingelernter, noch nicht bestätigter Taster.</summary>
    public string? CandidateName { get; private set; }
    public string SwitchWarning { get; private set; } = "";

    /// <summary>Reaktionstest: Das Feld ist grün – jetzt drücken.</summary>
    public bool Green { get; private set; }
    public int TrialsDone => _times.Count;
    public bool TooEarly { get; private set; }

    public event Action? Changed;
    public event Action<FeedbackKind>? Feedback;
    public event Action<string>? Announce;

    /// <summary>So lange bleibt jedes Feld markiert: bewusst ruhig, damit Zeit zum Lesen bleibt.</summary>
    public int ScanMs => Math.Max(2000, (int)(Settings.Timing.StepMs * 1.5));
    /// <summary>Das erste Feld bleibt länger – erst die Frage lesen.</summary>
    public int FirstMs => ScanMs + 1500;

    /// <summary>Wie viele Schritte es für die Anzeige „Schritt x von y“ gibt und welcher gerade läuft.</summary>
    public (int Number, int Of) Progress => Step switch
    {
        SetupStep.Switch => (1, 4),
        SetupStep.Speed or SetupStep.Measure or SetupStep.MeasureResult => (2, 4),
        SetupStep.Style => (3, 4),
        SetupStep.Autostart => (4, 4),
        _ => (4, 4),
    };

    public string Title => Step switch
    {
        SetupStep.Switch => CandidateName == null ? "Bitte jetzt den Taster drücken" : $"Erkannt: {CandidateName}",
        SetupStep.Speed => "Wie schnell soll die Markierung laufen?",
        SetupStep.Measure => "Tempo messen",
        SetupStep.MeasureResult => $"Gemessen: {_measured?.MedianMs:0} ms Reaktionszeit",
        SetupStep.Style => "Wie möchten Sie bedienen?",
        SetupStep.Autostart => "Soll Mouse Scan mit Windows starten?",
        _ => "Fertig eingerichtet",
    };

    public string Text => Step switch
    {
        SetupStep.Switch => CandidateName == null
            ? "Jede Taste, Maustaste (außer der linken) oder Gamepad-Taste ist möglich. Ab dann läuft alles über diesen einen Taster."
            : "Zum Bestätigen denselben Taster noch einmal drücken. Ein anderer Taster? Einfach den richtigen drücken.",
        SetupStep.Speed => "Lieber langsam beginnen – das Tempo lässt sich jederzeit ändern.",
        SetupStep.Measure => TooEarly
            ? "Das war zu früh – bitte warten, bis das Feld grün wird."
            : $"Das Feld wird {Calibration.Trials}-mal grün. Dann den Taster drücken – so schnell, wie es bequem geht.",
        SetupStep.MeasureResult => _measured == null ? "" :
            $"Vorschlag: Jedes Feld bleibt {Seconds(_measured.Settings.Timing.StepMs)} markiert, die Linie braucht {_measured.Settings.Mouse.SweepSeconds:0.#} s über den Bildschirm.",
        SetupStep.Style => "Beides lässt sich später in den Einstellungen wechseln.",
        SetupStep.Autostart => "Dann ist der Computer gleich nach dem Einschalten mit dem Taster bedienbar.",
        _ => $"Taster: {Settings.Switch.DisplayName}  ·  Tempo: {Seconds(Settings.Timing.StepMs)} je Feld  ·  " +
             (Settings.Timing.Style == InteractionStyle.Wortampel ? "Halten & Loslassen" : "Nur Tippen"),
    };

    private static string Seconds(int ms) =>
        (ms / 1000.0).ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("de-DE")) + " s";

    // ------------------------------------------------------------------ Eingaben

    /// <summary>Die Oberfläche hat einen Taster erkannt (nur im Schritt <see cref="SetupStep.Switch"/>).</summary>
    public void OnLearned(SwitchSourceKind kind, int code, string displayName, TimeSpan now)
    {
        if (Step != SetupStep.Switch || Result != SetupResult.Open) return;
        bool confirmed = _candidate is { } c && c.Kind == kind && c.Code == code;
        if (!confirmed)
        {
            _candidate = (kind, code);
            CandidateName = displayName;
            Settings.Switch.Source = kind;
            if (kind == SwitchSourceKind.Keyboard) Settings.Switch.VirtualKey = code;
            if (kind == SwitchSourceKind.MouseButton) Settings.Switch.MouseButton = (MouseButtonKind)code;
            if (kind == SwitchSourceKind.Gamepad) Settings.Switch.GamepadButtonMask = code;
            Settings.Switch.DisplayName = displayName;
            bool common = kind == SwitchSourceKind.Keyboard && code is 0x20 or 0x0D or 0x08;
            bool rightMouse = kind == SwitchSourceKind.MouseButton && code == (int)MouseButtonKind.Right;
            SwitchWarning = common
                ? "Hinweis: Diese Taste wird dann auch auf der normalen Tastatur abgefangen. Wenn möglich das Taster-Interface auf F13–F24 umstellen."
                : rightMouse ? "Hinweis: Die rechte Maustaste wird dann überall abgefangen (kein Kontextmenü mit der Maus)."
                : "";
            Feedback?.Invoke(FeedbackKind.Step);
            Announce?.Invoke("Erkannt. Zum Bestätigen noch einmal drücken.");
            Changed?.Invoke();
            return;
        }
        Feedback?.Invoke(FeedbackKind.Select);
        Enter(SetupStep.Speed, now);
    }

    /// <summary>Der Taster wurde gedrückt.</summary>
    public void OnPress(TimeSpan now)
    {
        if (Result != SetupResult.Open || Step == SetupStep.Switch) return;
        // Nachzucken und ein noch gehaltener Taster vom Schritt davor zählen nicht.
        if (_lastPress != TimeSpan.MinValue && (now - _lastPress).TotalMilliseconds < 300) return;
        if ((now - _enteredAt).TotalMilliseconds < 500) return;
        _lastPress = now;

        if (Step == SetupStep.Measure)
        {
            if (!Green)
            {
                _falseStarts++;
                TooEarly = true;
                Feedback?.Invoke(FeedbackKind.Cancel);
                ScheduleGreen(now);
                Changed?.Invoke();
                return;
            }
            _times.Add((now - _greenAt).TotalMilliseconds);
            Feedback?.Invoke(FeedbackKind.Select);
            if (_times.Count < Calibration.Trials) { ScheduleGreen(now); Changed?.Invoke(); return; }
            _measured = Calibration.Suggest(Settings, _times, _falseStarts);
            Enter(SetupStep.MeasureResult, now);
            return;
        }

        int idx = IndexAt(now - TimeSpan.FromMilliseconds(Math.Max(0, Settings.Timing.ReactionGraceMs)));
        Choose(idx, now);
    }

    /// <summary>Ein Feld wählen – vom Taster oder per Mausklick einer helfenden Person.</summary>
    public void Choose(int index, TimeSpan now)
    {
        if (Result != SetupResult.Open || index < 0 || index >= _options.Count) return;
        var id = _options[index].Id;
        Feedback?.Invoke(FeedbackKind.Select);
        switch (id)
        {
            case "cancel": Result = SetupResult.Cancelled; Changed?.Invoke(); return;
            case "switch": Enter(SetupStep.Switch, now); return;
            case "restart": Enter(SetupStep.Speed, now); return;
            case "go":
                Settings.General.FirstRunDone = true;
                Result = SetupResult.Finished;
                Changed?.Invoke();
                return;
        }
        switch (Step)
        {
            case SetupStep.Speed:
                if (id == "measure") { Enter(SetupStep.Measure, now); return; }
                if (SpeedPresets.All.FirstOrDefault(p => p.Id == id) is { } preset) SpeedPresets.Apply(Settings, preset);
                Enter(SetupStep.Style, now);
                break;
            case SetupStep.MeasureResult:
                if (id == "again") { Enter(SetupStep.Measure, now); return; }
                if (id == "back") { Enter(SetupStep.Speed, now); return; }
                if (_measured != null) { Settings.Timing = _measured.Settings.Timing; Settings.Mouse = _measured.Settings.Mouse; }
                Enter(SetupStep.Style, now);
                break;
            case SetupStep.Style:
                if (id == "back") { Enter(SetupStep.Speed, now); return; }
                Settings.Timing.Style = id == "tap" ? InteractionStyle.Tap : InteractionStyle.Wortampel;
                Enter(SetupStep.Autostart, now);
                break;
            case SetupStep.Autostart:
                if (id == "back") { Enter(SetupStep.Style, now); return; }
                Settings.General.Autostart = id == "yes";
                Enter(SetupStep.Done, now);
                break;
        }
    }

    public void Tick(TimeSpan now)
    {
        if (Result != SetupResult.Open) return;
        if (Step == SetupStep.Measure)
        {
            if (!Green && now >= _greenAt)
            {
                Green = true;
                TooEarly = false;
                Changed?.Invoke();
            }
            return;
        }
        if (_options.Count == 0) return;
        int idx = IndexAt(now);
        if (idx == Highlight) return;
        Highlight = idx;
        Feedback?.Invoke(FeedbackKind.Step);
        Announce?.Invoke(_options[idx].Title);
        Changed?.Invoke();
    }

    /// <summary>0..1: Ablauf des aktuellen Feldes (Balken am markierten Feld).</summary>
    public double StepProgress(TimeSpan now)
    {
        if (_options.Count == 0 || Step == SetupStep.Measure) return 0;
        var (t, _) = Position(now);
        int idx = t < FirstMs ? 0 : 1 + (int)((t - FirstMs) / ScanMs);
        double from = idx == 0 ? 0 : FirstMs + (idx - 1) * (double)ScanMs;
        double dur = idx == 0 ? FirstMs : ScanMs;
        return Math.Clamp((t - from) / dur, 0, 1);
    }

    // ------------------------------------------------------------------ Ablauf

    private (double InLoop, double Loop) Position(TimeSpan now)
    {
        double loop = FirstMs + (_options.Count - 1) * (double)ScanMs;
        double e = Math.Max(0, (now - _scanStart).TotalMilliseconds);
        return (e % loop, loop);
    }

    private int IndexAt(TimeSpan now)
    {
        if (_options.Count == 0) return -1;
        if (now < _scanStart) now = _scanStart;
        var (t, _) = Position(now);
        return t < FirstMs ? 0 : Math.Min(_options.Count - 1, 1 + (int)((t - FirstMs) / ScanMs));
    }

    private void ScheduleGreen(TimeSpan now)
    {
        Green = false;
        _greenAt = now + TimeSpan.FromMilliseconds(_random(1500, 4000));
    }

    private void Enter(SetupStep step, TimeSpan now)
    {
        Step = step;
        _enteredAt = now;
        _scanStart = now;
        Highlight = -1;
        Green = false;
        TooEarly = false;
        _options = BuildOptions(step);
        if (step == SetupStep.Switch)
        {
            _candidate = null;
            CandidateName = null;
            SwitchWarning = "";
        }
        if (step == SetupStep.Measure)
        {
            _times.Clear();
            _falseStarts = 0;
            _measured = null;
            ScheduleGreen(now);
        }
        Announce?.Invoke(Title);
        Changed?.Invoke();
        Tick(now);
    }

    private List<SetupOption> BuildOptions(SetupStep step)
    {
        var list = new List<SetupOption>();
        var back = new SetupOption("back", "↩ Zurück", "einen Schritt zurück");
        switch (step)
        {
            case SetupStep.Speed:
                foreach (var p in SpeedPresets.All)
                    list.Add(new SetupOption(p.Id, p.Name, p == SpeedPresets.Slow ? "für den Anfang – jedes Feld bleibt 1,6 s markiert"
                        : p == SpeedPresets.Medium ? "guter Standard – 1,0 s je Feld" : "für Geübte – 0,65 s je Feld",
                        Settings.Timing.StepMs == p.StepMs));
                list.Add(new SetupOption("measure", "⏱ Messen", "ein kurzer Test (etwa 30 Sekunden) findet das passende Tempo"));
                list.Add(new SetupOption("switch", "↩ Anderer Taster", "einen anderen Taster einlernen"));
                break;
            case SetupStep.MeasureResult:
                list.Add(new SetupOption("apply", "✓ Übernehmen", "mit dem gemessenen Tempo weiter"));
                list.Add(new SetupOption("again", "↺ Nochmal messen", "den Test wiederholen"));
                list.Add(back);
                break;
            case SetupStep.Style:
                list.Add(new SetupOption("hold", "Halten & Loslassen", "empfohlen: Solange der Taster gehalten wird, läuft die Markierung – loslassen nimmt, was leuchtet. Kurz tippen klickt.",
                    Settings.Timing.Style == InteractionStyle.Wortampel));
                list.Add(new SetupOption("tap", "Nur Tippen", "wenn Halten schwerfällt: Die Markierung läuft von selbst – jedes Drücken nimmt, was leuchtet.",
                    Settings.Timing.Style == InteractionStyle.Tap));
                list.Add(back);
                break;
            case SetupStep.Autostart:
                list.Add(new SetupOption("yes", "Ja", "empfohlen", Settings.General.Autostart));
                list.Add(new SetupOption("no", "Nein", "Mouse Scan wird von Hand gestartet", !Settings.General.Autostart));
                list.Add(back);
                break;
            case SetupStep.Done:
                list.Add(new SetupOption("go", "✓ Los geht's", "die Einstellungen speichern und anfangen"));
                list.Add(new SetupOption("restart", "↺ Nochmal von vorn", "die Auswahl noch einmal durchgehen"));
                break;
        }
        if (_allowCancel && step is SetupStep.Speed or SetupStep.Done)
            list.Add(new SetupOption("cancel", "✕ Abbrechen", "nichts ändern und zurück"));
        return list;
    }
}
