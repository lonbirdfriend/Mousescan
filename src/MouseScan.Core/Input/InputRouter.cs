namespace MouseScan.Core.Input;

/// <summary>
/// Verteilt die Signale aller Geräte auf ihre Aufgaben – unabhängig davon, woher sie kommen (Tastatur, Maus, Gamepad,
/// Joystick, eigenes Gerät). Geräte-Treiber melden nur Werte (<see cref="Report"/>); was daraus wird, steht in den
/// Zuordnungen (<see cref="InputBinding"/>).
/// <para><b>Tasten</b> (Wert 0/1) und <b>Achsen mit Schwelle</b> werden zu „gedrückt/losgelassen“ – mit Hysterese, damit
/// ein Wert an der Schwelle nicht flattert.</para>
/// <para><b>Stufen</b>: Mehrere Zuordnungen auf demselben Eingang in derselben Richtung (z. B. leicht blasen = Weiter,
/// fest blasen = Taster). Weil man auf dem Weg zur festen Stufe die leichte durchläuft, gilt eine Stufe erst, wenn
/// (a) die höchste Stufe erreicht ist, (b) eine Stufe <see cref="ControllerSettings.LevelSettleMs"/> lang gehalten wird
/// – dann ist sie gedrückt, solange weiter gehalten wird – oder (c) losgelassen wird, bevor eine Stufe gilt: dann
/// zählt die höchste erreichte Stufe als kurzer Druck.</para>
/// <para><b>Zeiger-Achsen</b> liefern eine Geschwindigkeit (<see cref="PointerVelocity"/>), die die App in Bewegung umsetzt.</para>
/// </summary>
public sealed class InputRouter
{
    /// <summary>So lange dauert ein kurzer Druck, den eine Stufe beim Loslassen auslöst (länger als die Prellunterdrückung).</summary>
    public const int TapMs = 90;
    /// <summary>Einlernen: so weit muss sich ein Eingang aus der Ruhe bewegen.</summary>
    public const double LearnDelta = 0.6;

    private sealed class Group
    {
        public required string Signal { get; init; }
        public required int Direction { get; init; }
        /// <summary>Nach Betrag der Schwelle aufsteigend.</summary>
        public required List<InputBinding> Levels { get; init; }
        public bool Down;
        public int Peak = -1;
        public TimeSpan PeakSince;
        public int Committed = -1;
    }

    private readonly Dictionary<string, List<Group>> _groups = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<InputBinding>> _pointers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> _values = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> _baseline = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SignalInfo> _known = new(StringComparer.Ordinal);
    private readonly HashSet<InputBinding> _switchDown = new();
    private readonly List<(TimeSpan At, InputBinding Binding)> _pendingUps = new();
    private Action<string, double>? _learn;
    private ControllerSettings _settings = new();

    public InputRouter(ControllerSettings? settings = null) => Configure(settings ?? new ControllerSettings());

    /// <summary>Ein Taster-Eingang (Aufgabe <see cref="InputRole.Switch"/>) ist gedrückt.</summary>
    public bool SwitchDown => _switchDown.Count > 0;
    /// <summary>Monitor offen: Treiber sollen alles melden, auch Eingänge ohne Zuordnung.</summary>
    public bool Monitoring { get; set; }
    public bool Learning => _learn != null;
    public IReadOnlyDictionary<string, double> Values => _values;
    public IReadOnlyDictionary<string, SignalInfo> Known => _known;
    public IReadOnlyList<InputBinding> Bindings => _settings.Bindings;

    /// <summary>Der Taster (alle Eingänge mit Aufgabe „Taster“ zusammen) wurde gedrückt/losgelassen.</summary>
    public event Action<bool, TimeSpan>? SwitchChanged;
    /// <summary>Eine andere Aufgabe wurde ausgelöst (beim Drücken).</summary>
    public event Action<InputRole, string?, TimeSpan>? Triggered;
    /// <summary>Ein Wert hat sich geändert (für den Monitor).</summary>
    public event Action<string, double>? Seen;

    public void Configure(ControllerSettings settings)
    {
        // Gedrückte Taster sauber loslassen, bevor die Zuordnungen wechseln.
        if (_switchDown.Count > 0) { _switchDown.Clear(); SwitchChanged?.Invoke(false, _lastAt); }
        _pendingUps.Clear();
        _settings = settings;
        _groups.Clear();
        _pointers.Clear();
        foreach (var b in settings.Bindings.Where(b => b.Enabled && b.Role != InputRole.None))
        {
            if (b.IsPointer)
            {
                if (!_pointers.TryGetValue(b.Signal, out var pl)) _pointers[b.Signal] = pl = new();
                pl.Add(b);
                continue;
            }
            int dir = b.Threshold < 0 ? -1 : 1;
            if (!_groups.TryGetValue(b.Signal, out var gl)) _groups[b.Signal] = gl = new();
            var g = gl.FirstOrDefault(x => x.Direction == dir);
            if (g == null) gl.Add(g = new Group { Signal = b.Signal, Direction = dir, Levels = new() });
            g.Levels.Add(b);
        }
        foreach (var g in _groups.Values.SelectMany(x => x))
        {
            g.Levels.Sort((a, c) => Math.Abs(a.Threshold).CompareTo(Math.Abs(c.Threshold)));
            // aktuellen Wert übernehmen, ohne auszulösen
            g.Down = _values.TryGetValue(g.Signal, out var v) && v * g.Direction >= Math.Abs(g.Levels[0].Threshold);
            g.Committed = g.Down ? -2 : -1;   // −2: war schon gedrückt – erst nach dem Loslassen zählt es
        }
    }

    /// <summary>Soll ein Treiber Signale mit diesem Anfang melden? (Spart Arbeit, wenn das Gerät gar nicht gebraucht wird.)</summary>
    public bool Wants(string prefix) =>
        Monitoring || Learning || _settings.Bindings.Any(b => b.Enabled && b.Signal.StartsWith(prefix, StringComparison.Ordinal));

    /// <summary>Ist genau dieser Eingang zugeordnet?</summary>
    public bool IsBound(string signal) => _groups.ContainsKey(signal) || _pointers.ContainsKey(signal);

    /// <summary>Treiber melden, welche Eingänge es gibt (für Namen im Monitor).</summary>
    public void Describe(SignalInfo info) => _known[info.Id] = info;

    public string NameOf(string signal) => _known.TryGetValue(signal, out var i) ? i.Name : SignalIds.Describe(signal);

    /// <summary>Den nächsten deutlich bewegten Eingang einlernen.</summary>
    public void BeginLearn(Action<string, double> callback)
    {
        _baseline.Clear();
        foreach (var (k, v) in _values) _baseline[k] = v;
        _learn = callback;
    }

    public void CancelLearn() => _learn = null;

    private TimeSpan _lastAt;

    /// <summary>Ein Gerät meldet einen Wert (Tasten 0/1, Achsen −1…1). Muss auf dem UI-Thread aufgerufen werden.</summary>
    public void Report(string signal, double value, TimeSpan at)
    {
        _lastAt = at;
        FlushUps(at);
        value = Math.Clamp(double.IsFinite(value) ? value : 0, -1, 1);
        bool changed = !_values.TryGetValue(signal, out var old) || Math.Abs(old - value) > 1e-4;
        _values[signal] = value;
        if (!changed) return;
        Seen?.Invoke(signal, value);

        if (_learn is { } learn)
        {
            // Ruhewert: der erste bekannte Wert (Trigger mancher Joysticks ruhen bei −1).
            if (!_baseline.TryGetValue(signal, out var rest)) _baseline[signal] = rest = Math.Abs(value) >= LearnDelta ? 0 : value;
            if (Math.Abs(value - rest) >= LearnDelta)
            {
                _learn = null;
                learn(signal, value);
            }
            return;   // beim Einlernen nichts auslösen
        }

        if (_groups.TryGetValue(signal, out var groups))
            foreach (var g in groups) Evaluate(g, value, at);
    }

    /// <summary>Zeitabhängiges: Stufen, die lange genug gehalten wurden, und das Loslassen kurzer Drücke.</summary>
    public void Tick(TimeSpan now)
    {
        FlushUps(now);
        foreach (var g in _groups.Values.SelectMany(x => x))
            if (g.Down && g.Committed == -1 && g.Peak >= 0 && (now - g.PeakSince).TotalMilliseconds >= _settings.LevelSettleMs)
                Commit(g, g.Peak, g.PeakSince + TimeSpan.FromMilliseconds(_settings.LevelSettleMs));
    }

    /// <summary>Zeiger- und Scroll-Geschwindigkeit aus allen Zeiger-Achsen (Pixel/s bzw. Rasten/s).</summary>
    public (double X, double Y, double Scroll) PointerVelocity()
    {
        double x = 0, y = 0, s = 0;
        foreach (var (signal, list) in _pointers)
        {
            if (!_values.TryGetValue(signal, out var v)) continue;
            foreach (var b in list)
            {
                double a = Math.Abs(v);
                if (a <= b.DeadZone) continue;
                // sanfter Anfang, volle Geschwindigkeit am Anschlag – kleine Bewegungen bleiben genau
                double n = Math.Pow((a - b.DeadZone) / (1 - b.DeadZone), 1.7) * Math.Sign(v) * b.Speed;
                if (b.Role == InputRole.PointerX) x += n;
                else if (b.Role == InputRole.PointerY) y += n;
                else s += n;
            }
        }
        return (x, y, s);
    }

    public bool HasPointer => _pointers.Count > 0;

    // ------------------------------------------------------------------ Auswertung

    private void Evaluate(Group g, double value, TimeSpan at)
    {
        double m = value * g.Direction;
        double first = Math.Abs(g.Levels[0].Threshold);
        if (!g.Down)
        {
            if (m < first) return;
            g.Down = true;
            g.Committed = -1;
            g.Peak = LevelAt(g, m);
            g.PeakSince = at;
            if (g.Levels.Count == 1 || g.Peak == g.Levels.Count - 1) Commit(g, g.Peak, at);
            return;
        }

        if (m < first - g.Levels[0].Hysteresis)
        {
            g.Down = false;
            if (g.Committed >= 0) Release(g.Levels[g.Committed], at);
            else if (g.Committed == -1 && g.Peak >= 0)
            {
                // Losgelassen, bevor eine Stufe galt: die höchste erreichte zählt als kurzer Druck.
                var b = g.Levels[g.Peak];
                Press(b, at);
                _pendingUps.Add((at + TimeSpan.FromMilliseconds(TapMs), b));
            }
            g.Committed = -1;
            g.Peak = -1;
            return;
        }

        if (g.Committed != -1) return;   // Stufe gilt schon (oder war schon vorher gedrückt)
        int lvl = LevelAt(g, m);
        if (lvl > g.Peak)
        {
            g.Peak = lvl;
            g.PeakSince = at;
            if (lvl == g.Levels.Count - 1) Commit(g, lvl, at);
        }
    }

    private static int LevelAt(Group g, double m)
    {
        int lvl = 0;
        for (int i = 0; i < g.Levels.Count; i++)
            if (m >= Math.Abs(g.Levels[i].Threshold)) lvl = i;
        return lvl;
    }

    private void Commit(Group g, int level, TimeSpan at)
    {
        g.Committed = level;
        Press(g.Levels[level], at);
    }

    private void Press(InputBinding b, TimeSpan at)
    {
        if (b.Role == InputRole.Switch)
        {
            bool was = _switchDown.Count > 0;
            _switchDown.Add(b);
            if (!was) SwitchChanged?.Invoke(true, at);
        }
        else Triggered?.Invoke(b.Role, b.Argument, at);
    }

    private void Release(InputBinding b, TimeSpan at)
    {
        if (b.Role != InputRole.Switch) return;
        if (_switchDown.Remove(b) && _switchDown.Count == 0) SwitchChanged?.Invoke(false, at);
    }

    private void FlushUps(TimeSpan now)
    {
        for (int i = 0; i < _pendingUps.Count; i++)
        {
            if (_pendingUps[i].At > now) continue;
            var (at, b) = _pendingUps[i];
            _pendingUps.RemoveAt(i--);
            Release(b, at);
        }
    }
}
