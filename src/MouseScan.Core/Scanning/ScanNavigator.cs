using System.Text.Json;
using System.Text.Json.Serialization;
using MouseScan.Core.Settings;

namespace MouseScan.Core.Scanning;

/// <summary>Wie der eine Taster wählt. Es gibt bewusst nur zwei Arten.</summary>
[JsonConverter(typeof(InteractionStyleConverter))]
public enum InteractionStyle
{
    /// <summary>
    /// „Halten &amp; Loslassen“ (Standard, Prinzip der Wortampel): Solange gehalten wird, läuft die Markierung –
    /// Loslassen nimmt das Markierte. Danach läuft die nächste Ebene von selbst – Drücken nimmt das Markierte.
    /// Kurz gesagt: <b>jede Bewegung des Tasters nimmt, was gerade leuchtet.</b>
    /// </summary>
    Wortampel,
    /// <summary>„Nur Tippen“: Die Markierung läuft immer von selbst, jedes Drücken nimmt das Markierte. Kein Halten nötig.</summary>
    Tap,
}

/// <summary>Liest auch Werte älterer Versionen (Automatic/Step → Tippen, Inverse → Halten &amp; Loslassen).</summary>
public sealed class InteractionStyleConverter : JsonConverter<InteractionStyle>
{
    public override InteractionStyle Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number) return reader.GetInt32() == 1 ? InteractionStyle.Tap : InteractionStyle.Wortampel;
        var s = reader.GetString() ?? "";
        return s.Equals("Tap", StringComparison.OrdinalIgnoreCase) || s.Equals("Automatic", StringComparison.OrdinalIgnoreCase)
               || s.Equals("Step", StringComparison.OrdinalIgnoreCase)
            ? InteractionStyle.Tap
            : InteractionStyle.Wortampel;
    }

    public override void Write(Utf8JsonWriter writer, InteractionStyle value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}

public enum AfterAction
{
    /// <summary>Nach der Aktion zurück in den Ruhezustand.</summary>
    Close,
    /// <summary>Ebene bleibt offen und läuft erneut (z. B. mehrere Ziffern hintereinander).</summary>
    Stay,
    /// <summary>Weiterschreiben: „Nur Tippen“ startet die oberste Ebene sofort neu; „Halten &amp; Loslassen“ geht in den
    /// Ruhezustand (dort beginnt alles mit dem nächsten Halten).</summary>
    Root,
}

/// <summary>Ein Feld in einer Scan-Ebene: entweder Gruppe (öffnet weitere Ebene) oder Aktion.</summary>
public sealed class ScanItem
{
    public string Label { get; init; } = "";
    public string? Speak { get; init; }
    public string? Color { get; init; }
    public string? Badge { get; init; }
    public object? Tag { get; init; }
    public Func<IReadOnlyList<ScanItem>>? Children { get; init; }
    /// <summary>Tempo der Ebene, die dieses Feld öffnet: Anteil des Scan-Takts (0,65 = jedes Feld nur 65 % so lange).</summary>
    public double ChildStepFactor { get; init; } = 1;
    public Action? Execute { get; init; }
    /// <summary>Wiederholbar (Löschen, Pfeile): Halten wiederholt; danach bleibt die Markierung auf dem Feld.</summary>
    public bool Repeat { get; init; }
    /// <summary>Höchstzahl Wiederholungen pro Halten.</summary>
    public int RepeatLimit { get; init; } = ScanNavigator.MaxRepeats;
    public AfterAction After { get; init; } = AfterAction.Close;
    /// <summary>Das Schlussfeld jeder Ebene: zurück bzw. schließen. Wird automatisch angehängt.</summary>
    public bool IsNeutral { get; init; }
    public bool IsGroup => Children != null;
    public string SpeakText => Speak ?? Label;
}

public sealed class ScanLevel
{
    public required IReadOnlyList<ScanItem> Items { get; init; }
    public required Ring Ring { get; set; }
    public ScanItem? Owner { get; init; }
    /// <summary>Die Ebene läuft, solange der Taster gehalten wird; Loslassen wählt. Sonst läuft sie von selbst und Drücken wählt.</summary>
    public bool Held { get; set; }
    /// <summary>Gehaltene Ebene ist durchgelaufen: Die Markierung steht auf dem Schlussfeld, Loslassen geht zurück.</summary>
    public bool Parked { get; set; }
    /// <summary>Die Ebene wurde bei gedrücktem Taster geöffnet und läuft erst nach dem Loslassen von selbst los.</summary>
    public bool Waiting { get; set; }
    /// <summary>Tempo dieser Ebene als Anteil des Scan-Takts.</summary>
    public double StepFactor { get; init; } = 1;
    public int Highlight { get; set; } = -1;
    public TimeSpan StepStart { get; set; }
    public double StepDurationMs { get; set; } = 1;
    public ScanItem? Current => Highlight >= 0 && Highlight < Items.Count ? Items[Highlight] : null;
    public int NeutralIndex => Items.Count - 1;
}

public enum NavState
{
    Closed,
    Scanning,
    /// <summary>Eine Aktion wurde beim Drücken ausgelöst; es geht nach dem Loslassen weiter.</summary>
    WaitRelease,
    /// <summary>Löschen/Pfeile wiederholen sich, solange gehalten wird.</summary>
    Repeating,
}

/// <summary>
/// Der Scanner für Tastatur und alle Menüs. Überall dieselben zwei Regeln:
/// <list type="number">
/// <item>Eine Ebene, die bei gedrücktem Taster beginnt, läuft einmal durch, solange gehalten wird – Loslassen wählt.
/// Am Ende bleibt die Markierung auf „zurück“ stehen.</item>
/// <item>Eine Ebene, die bei losgelassenem Taster beginnt, läuft von selbst – Drücken wählt.
/// Ohne Auswahl schließt sie sich nach einigen Runden.</item>
/// </list>
/// Im Stil „Nur Tippen“ gilt immer Regel 2.
/// </summary>
public sealed class ScanNavigator
{
    private readonly List<ScanLevel> _levels = new();
    private Action? _repeat;
    private TimeSpan _nextRepeat;
    private AfterAction _afterRelease;
    private int _afterReleaseIndex = -1;
    private bool _cancelPending;
    private bool _down;
    private int _generation;
    private int _repeatCount;
    private int _repeatLimit = MaxRepeats;
    private TimeSpan _repeatStarted;
    private bool _repeatExhausted;
    private Func<IReadOnlyList<ScanItem>>? _rootProvider;
    private bool _holdRootOnly;
    private double _rootFactor = 1;

    /// <summary>Wiederholen endet spätestens nach dieser Zeit pro Halten.</summary>
    public const int MaxRepeatMs = 10000;
    /// <summary>Höchstens so viele Wiederholungen pro Halten (Schutz davor, versehentlich den ganzen Text zu löschen).</summary>
    public const int MaxRepeats = 25;

    public ScanNavigator(AppSettings settings) => Settings = settings;

    public AppSettings Settings { get; set; }
    public NavState State { get; private set; } = NavState.Closed;
    public IReadOnlyList<ScanLevel> Levels => _levels;
    public ScanLevel? Current => _levels.Count > 0 ? _levels[^1] : null;
    public bool IsOpen => State != NavState.Closed;
    public object? RootTag { get; private set; }

    public event Action? Changed;
    public event Action<FeedbackKind>? Feedback;
    public event Action<string>? Announce;
    /// <summary>Navigator wurde geschlossen (true = ohne Auswahl).</summary>
    public event Action<bool>? Closed;
    /// <summary>Ein Feld konnte nicht geöffnet oder ausgeführt werden – die Auswahl wurde abgebrochen.</summary>
    public event Action<Exception>? Fault;

    private TimingSettings Tm => Settings.Timing;
    private bool HoldStyle => Tm.Style == InteractionStyle.Wortampel;

    /// <summary>Was das Schlussfeld der aktuellen Ebene bewirkt: „schließen“ oder „zurück“.</summary>
    public string NeutralMeaning
    {
        get
        {
            var l = Current;
            if (l == null || _levels.Count <= 1) return "schließen";
            // Halten & Loslassen: Loslassen auf dem Schlussfeld geht eine Ebene zurück. Drücken darauf schließt alles –
            // außer die Ebene davor läuft ebenfalls von selbst (dann geht es dorthin zurück).
            return HoldStyle && !l.Held && !BackStaysAuto ? "schließen" : "zurück";
        }
    }

    /// <param name="held">Taster ist gerade gedrückt (die Ebene läuft dann beim Halten – außer im Stil „Nur Tippen“).</param>
    /// <param name="rootProvider">Baut die oberste Ebene neu auf (z. B. mit aktuellen Wortvorschlägen).</param>
    /// <param name="firstStepMs">Dauer des ersten Feldes („Feld 0“: so lange zählt ein Druck als kurzes Tippen).</param>
    /// <param name="holdRootOnly">Nur die oberste Ebene läuft beim Halten. Alle Ebenen darunter laufen von selbst –
    /// wird eine davon bei gedrücktem Taster geöffnet, startet sie erst nach dem Loslassen (Listen mit Fenstern
    /// und Programmen: in Ruhe lesen, Drücken nimmt).</param>
    /// <param name="stepFactor">Tempo der obersten Ebene als Anteil des Scan-Takts (Ebenen darunter:
    /// <see cref="ScanItem.ChildStepFactor"/>).</param>
    public void Open(IReadOnlyList<ScanItem> items, TimeSpan now, bool held, object? rootTag = null,
        Func<IReadOnlyList<ScanItem>>? rootProvider = null, int? firstStepMs = null, bool holdRootOnly = false,
        double stepFactor = 1)
    {
        _holdRootOnly = holdRootOnly;
        _rootFactor = stepFactor;
        _generation++;
        _levels.Clear();
        _repeat = null;
        _repeatExhausted = false;
        _cancelPending = false;
        RootTag = rootTag;
        _rootProvider = rootProvider;
        _down = held;
        Push(items, null, now, held && HoldStyle, firstStepMs);
    }

    public void Close(bool cancelled = false)
    {
        if (State == NavState.Closed) return;
        _generation++;
        _levels.Clear();
        _repeat = null;
        _repeatExhausted = false;
        _cancelPending = false;
        State = NavState.Closed;
        Changed?.Invoke();
        Closed?.Invoke(cancelled);
    }

    // ------------------------------------------------------------------ Taster

    public void OnDown(TimeSpan now)
    {
        _down = true;
        _repeatExhausted = false;
        if (State != NavState.Scanning) return;
        var l = Current!;
        if (l.Waiting)
        {
            // Das Loslassen ging verloren: Die Ebene läuft jetzt los (gewählt wird erst mit dem nächsten Drücken).
            Restart(now, held: false);
            return;
        }
        if (l.Held)
        {
            // Das Loslassen ging verloren: die Ebene einfach neu laufen lassen.
            Restart(now, held: true);
            return;
        }
        SelectAt(now, edgeDown: true);
    }

    public void OnUp(TimeSpan now)
    {
        _down = false;
        switch (State)
        {
            case NavState.Scanning:
                var l = Current!;
                if (l.Waiting) { Restart(now, held: false); break; }   // losgelassen: jetzt läuft die Ebene von selbst
                if (!l.Held) break;                     // läuft von selbst – Loslassen bedeutet hier nichts
                int idx = l.Ring.SelectIndex(now, Tm.ReactionGraceMs);
                if (idx < 0 || idx >= l.NeutralIndex)
                {
                    // durchgelaufen bzw. auf dem Schlussfeld: eine Ebene zurück – nicht alles verlieren
                    Feedback?.Invoke(FeedbackKind.Select);
                    GoBack(now);
                }
                else Choose(idx, now, edgeDown: false);
                break;

            case NavState.WaitRelease:
            case NavState.Repeating:
                _repeat = null;
                if (_cancelPending) { Close(cancelled: true); break; }
                FollowUp(_afterRelease, _afterReleaseIndex, now);
                break;
        }
    }

    public void Tick(TimeSpan now)
    {
        switch (State)
        {
            case NavState.Scanning:
                StepTo(now);
                break;

            case NavState.Repeating:
                bool timeUp = (now - _repeatStarted).TotalMilliseconds > MaxRepeatMs;
                if (_repeat != null && (timeUp || now >= _nextRepeat))
                {
                    if (timeUp || ++_repeatCount > _repeatLimit)
                    {
                        // genug: bis zum Loslassen nichts mehr tun
                        _repeat = null;
                        _repeatExhausted = true;
                        State = NavState.WaitRelease;
                        Feedback?.Invoke(FeedbackKind.Cancel);
                        Changed?.Invoke();
                        break;
                    }
                    _repeat();
                    _nextRepeat = now + TimeSpan.FromMilliseconds(Tm.RepeatIntervalMs);
                    Feedback?.Invoke(FeedbackKind.Step);
                    Changed?.Invoke();
                }
                break;
        }
    }

    /// <summary>
    /// Zwei-Taster-Scan: Die Markierung springt sofort ein Feld weiter und läuft von dort im gewohnten Takt weiter.
    /// Wirkt nur auf Ebenen, die von selbst laufen (beim Halten läuft ohnehin alles).
    /// </summary>
    public bool Advance(TimeSpan now)
    {
        var l = Current;
        if (State != NavState.Scanning || l == null || l.Held || l.Parked || l.Waiting || l.Items.Count < 2) return false;
        int next = (Math.Max(0, l.Highlight) + 1) % l.Items.Count;
        l.Ring = Ring.StartingAt(l.Items.Count, now, next, l.Ring.StepMs, l.Ring.FirstStepMs, l.Ring.Loops);
        l.Highlight = -1;
        StepTo(now);
        return true;
    }

    /// <summary>0..1: Ablauf des aktuellen Schritts (Fortschrittsbalken am markierten Feld).</summary>
    public double StepProgress(TimeSpan now)
    {
        var l = Current;
        if (State != NavState.Scanning || l == null || l.Parked || l.Waiting) return 0;
        return Math.Clamp((now - l.StepStart).TotalMilliseconds / Math.Max(1, l.StepDurationMs), 0, 1);
    }

    /// <summary>
    /// Ein gehaltener Durchlauf ist zu Ende (Markierung steht auf dem Schlussfeld) oder das Wiederholen hat seine
    /// Grenze erreicht – bis zum Loslassen passiert nichts mehr.
    /// </summary>
    public bool ScanEnded =>
        (State == NavState.WaitRelease && _repeatExhausted) || (State == NavState.Scanning && Current?.Parked == true);

    /// <summary>Die Ebene vor der aktuellen läuft ebenfalls von selbst – „zurück“ per Drücken führt dorthin.</summary>
    private bool BackStaysAuto => _holdRootOnly && _levels.Count >= 3;

    // ------------------------------------------------------------------ Auswahl

    private void SelectAt(TimeSpan now, bool edgeDown)
    {
        int idx = Current!.Ring.SelectIndex(now, Tm.ReactionGraceMs);
        if (idx < 0) { Cancel(); return; }
        Choose(idx, now, edgeDown);
    }

    private void Choose(int idx, TimeSpan now, bool edgeDown)
    {
        var level = Current!;
        if (idx < 0 || idx >= level.Items.Count) { Cancel(); return; }
        level.Highlight = idx;
        var item = level.Items[idx];
        Feedback?.Invoke(FeedbackKind.Select);

        if (item.IsNeutral)
        {
            // Halten & Loslassen: Auf das Schlussfeld gedrückt = alles schließen. (Zurück in die Ebene davor hieße
            // „weiter halten“, und ein kurzer Druck würde dort sofort wieder etwas auswählen.)
            if (edgeDown && HoldStyle && !BackStaysAuto) CloseAfterRelease();
            else GoBack(now);
            return;
        }

        if (item.IsGroup)
        {
            IReadOnlyList<ScanItem> children;
            try { children = item.Children!(); }
            catch (Exception ex) { Fault?.Invoke(ex); Cancel(); return; }
            if (children.Count == 0) { Cancel(); return; }
            bool pressed = edgeDown && HoldStyle;
            Push(children, item, now, held: pressed && !_holdRootOnly, waiting: pressed && _holdRootOnly);
            return;
        }

        int gen = _generation;
        try { item.Execute?.Invoke(); }
        catch (Exception ex) { Fault?.Invoke(ex); Cancel(); return; }
        // Die Aktion hat den Navigator selbst geschlossen oder neu geöffnet (Moduswechsel, Linien-Scan) → fertig.
        if (gen != _generation) return;

        // Wiederholbare Felder: Markierung bleibt danach auf dem Feld, erneutes Drücken wiederholt. Ausnahme: Felder,
        // nach denen es am Anfang weitergeht (Löschen beim Schreiben) – dort wie nach jedem Buchstaben.
        var after = item.Repeat && item.After != AfterAction.Root ? AfterAction.Stay : item.After;
        int stayAt = after == AfterAction.Stay && item.Repeat ? idx : -1;

        if (edgeDown)
        {
            _afterRelease = after;
            _afterReleaseIndex = stayAt;
            if (item.Repeat && HoldStyle)
            {
                _repeat = item.Execute;
                _repeatCount = 0;
                _repeatStarted = now;
                _repeatLimit = Math.Max(1, item.RepeatLimit);
                _nextRepeat = now + TimeSpan.FromMilliseconds(Tm.RepeatDelayMs);
                State = NavState.Repeating;
            }
            else State = NavState.WaitRelease;
            Changed?.Invoke();
        }
        else FollowUp(after, stayAt, now);
    }

    private void FollowUp(AfterAction after, int stayAt, TimeSpan now)
    {
        if (Current == null) { Close(); return; }
        switch (after)
        {
            case AfterAction.Stay:
                Restart(now, held: false, startAt: stayAt);
                break;
            case AfterAction.Root when !HoldStyle:
                _levels.Clear();
                if (_rootProvider != null) Push(_rootProvider(), null, now, held: false);
                else Close();
                break;
            default:
                Close();
                break;
        }
    }

    private void GoBack(TimeSpan now)
    {
        _levels.RemoveAt(_levels.Count - 1);
        if (_levels.Count == 0)
        {
            if (_down) CloseAfterRelease();
            else Close(cancelled: true);
            return;
        }
        if (_down && HoldStyle && _holdRootOnly && _levels.Count >= 2)
        {
            // Zurück in eine Ebene, die von selbst läuft: Sie startet nach dem Loslassen.
            var l = Current!;
            l.Held = false;
            l.Parked = false;
            l.Waiting = true;
            l.Highlight = -1;
            State = NavState.Scanning;
            Changed?.Invoke();
            return;
        }
        Restart(now, held: _down && HoldStyle);
    }

    private void CloseAfterRelease()
    {
        _levels.Clear();
        _cancelPending = true;
        State = NavState.WaitRelease;
        Changed?.Invoke();
    }

    private void Cancel()
    {
        Feedback?.Invoke(FeedbackKind.Cancel);
        if (_down) { CloseAfterRelease(); return; }
        _levels.Clear();
        State = NavState.Closed;
        _generation++;
        Changed?.Invoke();
        Closed?.Invoke(true);
    }

    // ------------------------------------------------------------------ Ebenen

    private Ring NewRing(int count, TimeSpan now, bool held, int? firstStepMs = null, double factor = 1) =>
        // Gehalten: genau ein Durchlauf – so endet jedes Halten in absehbarer Zeit.
        new(count, now, Scaled(Tm.StepMs, factor), firstStepMs ?? Scaled(Tm.StepMs + Tm.FirstItemExtraMs, factor), held ? 1 : Tm.Loops);

    private static int Scaled(int ms, double factor) =>
        factor == 1 ? ms : (int)Math.Max(50, Math.Round(ms * Math.Clamp(factor, 0.2, 3)));

    private void Push(IReadOnlyList<ScanItem> items, ScanItem? owner, TimeSpan now, bool held, int? firstStepMs = null,
        bool waiting = false)
    {
        var neutral = new ScanItem { Label = owner == null ? "✕" : "↩", Speak = owner == null ? "schließen" : "zurück", IsNeutral = true };
        var list = items.Concat(new[] { neutral }).ToList();
        var level = new ScanLevel
        {
            Items = list,
            Owner = owner,
            Held = held,
            Waiting = waiting,
            StepFactor = owner?.ChildStepFactor ?? _rootFactor,
            Ring = NewRing(list.Count, now, held, firstStepMs, owner?.ChildStepFactor ?? _rootFactor),
        };
        _levels.Add(level);
        State = NavState.Scanning;
        if (waiting) Changed?.Invoke();
        else StepTo(now);
    }

    private void Restart(TimeSpan now, bool held, int startAt = -1)
    {
        if (_levels.Count == 1 && _rootProvider != null && startAt < 0)
        {
            // Oberste Ebene immer frisch aufbauen – z. B. mit den aktuellen Wortvorschlägen.
            _levels.Clear();
            Push(_rootProvider(), null, now, held);
            return;
        }
        var l = Current!;
        l.Held = held;
        l.Parked = false;
        l.Waiting = false;
        l.Highlight = -1;
        var proto = NewRing(l.Items.Count, now, held, factor: l.StepFactor);
        l.Ring = startAt > 0 ? Ring.StartingAt(l.Items.Count, now, startAt, proto.StepMs, proto.FirstStepMs, Tm.Loops) : proto;
        State = NavState.Scanning;
        StepTo(now);
    }

    /// <summary>Oberste Ebene neu aufbauen, wenn sich die Wortvorschläge ändern, während sie offen ist.</summary>
    public void RefreshRoot(TimeSpan now)
    {
        if (_rootProvider == null || _levels.Count != 1 || State != NavState.Scanning) return;
        var old = Current!;
        if (old.Parked) return;
        var items = _rootProvider().Concat(new[] { old.Items[^1] }).ToList();
        // Position über das Feld (Tag) halten, nicht über die Nummer.
        int hi = old.Highlight;
        if (old.Current?.Tag is { } tag)
        {
            int found = items.FindIndex(i => Equals(i.Tag, tag));
            if (found >= 0) hi = found;
        }
        hi = Math.Clamp(hi, -1, items.Count - 1);
        var ring = items.Count == old.Items.Count
            ? old.Ring
            : Ring.StartingAt(items.Count, now, Math.Max(0, hi), old.Ring.StepMs, old.Ring.FirstStepMs, old.Held ? 1 : Tm.Loops);
        _levels[0] = new ScanLevel
        {
            Items = items, Owner = null, Held = old.Held, Highlight = hi, StepFactor = old.StepFactor,
            StepStart = old.StepStart, StepDurationMs = old.StepDurationMs, Ring = ring,
        };
        Changed?.Invoke();
    }

    private void StepTo(TimeSpan now)
    {
        var l = Current!;
        if (l.Parked || l.Waiting) return;
        int idx = l.Ring.IndexAt(now);
        if (l.Held && (idx < 0 || idx >= l.NeutralIndex))
        {
            // Gehaltener Durchlauf zu Ende: auf dem Schlussfeld stehen bleiben, bis losgelassen wird.
            l.Parked = true;
            l.Highlight = l.NeutralIndex;
            Feedback?.Invoke(FeedbackKind.Threshold);
            Announce?.Invoke(_levels.Count == 1 ? "loslassen schließt" : "loslassen geht zurück");
            Changed?.Invoke();
            return;
        }
        if (idx < 0) { Cancel(); return; }
        if (idx == l.Highlight) return;
        l.Highlight = idx;
        var (from, dur) = l.Ring.StepWindow(now);
        l.StepStart = from;
        l.StepDurationMs = dur;
        Feedback?.Invoke(FeedbackKind.Step);
        Announce?.Invoke(l.Items[idx].SpeakText);
        Changed?.Invoke();
    }
}
