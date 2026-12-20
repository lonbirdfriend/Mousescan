namespace MouseScan.Core.Input;

public enum SwitchEdge { Down, Up }

/// <summary>
/// Bereitet das rohe Tastersignal auf:
/// <list type="bullet">
/// <item>Prellunterdrückung: ein Wechsel zählt erst, wenn er <see cref="DebounceMs"/> stabil war.</item>
/// <item>Mindestdruckdauer: kürzere Berührungen werden ignoriert (Tremor, Spastik).</item>
/// <item>Wiederholsperre: kurz nach einem Loslassen wird ein erneutes Drücken ignoriert (Klonus, Nachzucken).</item>
/// </list>
/// Gemeldet wird immer der <b>echte</b> Zeitpunkt des Wechsels, damit Verzögerungen durch die Filter
/// nicht dazu führen, dass ein späteres Element gewählt wird.
/// </summary>
public sealed class SwitchFilter
{
    private bool _raw;
    private bool _reported;
    private TimeSpan _rawSince;
    private TimeSpan _lastUp = TimeSpan.MinValue;
    private bool _ignoringPress;

    public int DebounceMs { get; set; }
    /// <summary>Loslassen zählt erst, wenn der Kontakt so lange offen bleibt – ein kurzer Wackler beim Halten ist kein Loslassen.</summary>
    public int ReleaseDebounceMs { get; set; }
    public int MinPressMs { get; set; }
    public int IgnoreRepeatMs { get; set; }

    /// <summary>Beim Morsen folgen Drücke schnell aufeinander: Die Wiederholsperre bleibt dort kurz (höchstens so lange).</summary>
    public const int MorseIgnoreRepeatMs = 60;

    /// <summary>Die Filterzeiten aus den Einstellungen übernehmen.</summary>
    /// <param name="morse">Gerade wird gemorst – die Wiederholsperre darf schnelle Punkte nicht schlucken.</param>
    public void Configure(Settings.TimingSettings t, bool morse = false)
    {
        DebounceMs = t.DebounceMs;
        ReleaseDebounceMs = t.ReleaseDebounceMs;
        MinPressMs = t.MinPressMs;
        IgnoreRepeatMs = morse ? Math.Min(t.IgnoreRepeatMs, MorseIgnoreRepeatMs) : t.IgnoreRepeatMs;
    }

    /// <summary>
    /// Ein Wechsel, der noch im Filter steckt (gleich gemeldet wird): sein echter Zeitpunkt – sonst null.
    /// Abläufe mit Zeitgrenze (Pause bis zum Buchstaben, Ende einer Liste) dürfen bis dahin nicht weiterlaufen,
    /// sonst ginge ein Druck kurz vor der Grenze verloren.
    /// </summary>
    public TimeSpan? PendingSince => _raw != _reported && !(_raw && _ignoringPress) ? _rawSince : null;

    /// <summary>Die Zeit für die Abläufe: jetzt – oder der Beginn eines Wechsels, der noch im Filter steckt.</summary>
    public TimeSpan ClockFor(TimeSpan now) => PendingSince is { } p && p < now ? p : now;

    public bool IsDown => _reported;
    public bool RawIsDown => _raw;

    /// <summary>Flanke mit dem echten Zeitpunkt des Wechsels.</summary>
    public event Action<SwitchEdge, TimeSpan>? Edge;

    public void Raw(bool down, TimeSpan now)
    {
        if (down == _raw) return;
        // Kommen Drücken und Loslassen gebündelt an (UI kurz blockiert), muss der offene Wechsel
        // zuerst zum Zeitpunkt des neuen Ereignisses gewertet werden – sonst ginge er verloren.
        Tick(now);
        _raw = down;
        _rawSince = now;
        if (down)
            _ignoringPress = _lastUp != TimeSpan.MinValue && (now - _lastUp).TotalMilliseconds < IgnoreRepeatMs;
        Tick(now);
    }

    public void Tick(TimeSpan now)
    {
        if (_raw == _reported) return;
        if (_raw && _ignoringPress) return;
        int needMs = _raw ? Math.Max(DebounceMs, MinPressMs) : Math.Max(DebounceMs, ReleaseDebounceMs);
        if ((now - _rawSince).TotalMilliseconds >= needMs)
        {
            _reported = _raw;
            if (!_raw) _lastUp = _rawSince;
            Edge?.Invoke(_raw ? SwitchEdge.Down : SwitchEdge.Up, _rawSince);
        }
    }

    /// <summary>Setzt den Filter zurück (z. B. nach Pause), ohne Flanken zu melden.</summary>
    public void Reset(bool down)
    {
        _raw = _reported = down;
        _ignoringPress = false;
    }
}

