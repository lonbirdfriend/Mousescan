namespace MouseScan.Core.Scanning;

public enum FeedbackKind { Step, Select, Cancel, Wake, Threshold }

/// <summary>
/// Ein Scan-Ring: markiert nacheinander <see cref="Count"/> Felder.
/// Das erste Feld jedes Durchlaufs hat eine eigene Dauer (Zeit zum Orientieren bzw. „kurzes Tippen“).
/// Rein zeitbasiert (kein interner Timer) und damit deterministisch testbar.
/// </summary>
public sealed class Ring
{
    public int Count { get; }
    public TimeSpan Start { get; }
    public int StepMs { get; }
    public int FirstStepMs { get; }
    private readonly int _loops;
    public int Loops => _loops;
    private TimeSpan? _notBefore;

    /// <summary>Frühester Zeitpunkt, für den eine Auswahl gewertet wird (Standard: Start).</summary>
    public TimeSpan NotBefore { get => _notBefore ?? Start; init => _notBefore = value; }

    public Ring(int count, TimeSpan start, int stepMs, int firstStepMs, int loops)
    {
        Count = count;
        Start = start;
        StepMs = Math.Max(1, stepMs);
        FirstStepMs = Math.Max(1, firstStepMs);
        _loops = loops;
    }

    /// <summary>Ring, bei dem zum Zeitpunkt <paramref name="now"/> gerade Feld <paramref name="index"/> beginnt.</summary>
    public static Ring StartingAt(int count, TimeSpan now, int index, int stepMs, int firstStepMs, int loops)
    {
        double offset = index <= 0 ? 0 : firstStepMs + (index - 1) * (double)stepMs;
        // Auswahl darf nie vor den Neustart zurückreichen (sonst träfe der Reaktionsausgleich das vorige Feld).
        return new Ring(count, now - TimeSpan.FromMilliseconds(offset), stepMs, firstStepMs, loops) { NotBefore = now };
    }

    private double LoopMs => FirstStepMs + (Count - 1) * (double)StepMs;

    /// <summary>Aktuell markiertes Feld, oder -1 wenn alle Durchläufe vorbei sind.</summary>
    public int IndexAt(TimeSpan now)
    {
        if (Count <= 0) return -1;
        double e = Math.Max(0, (now - Start).TotalMilliseconds);
        long loop = (long)(e / LoopMs);
        if (_loops > 0 && loop >= _loops) return -1;
        double t = e - loop * LoopMs;
        if (t < FirstStepMs) return 0;
        return Math.Min(Count - 1, 1 + (int)((t - FirstStepMs) / StepMs));
    }

    /// <summary>Beginn und Dauer des aktuellen Schritts (für den Ablaufbalken).</summary>
    public (TimeSpan from, double durationMs) StepWindow(TimeSpan now)
    {
        double e = Math.Max(0, (now - Start).TotalMilliseconds);
        long loop = (long)(e / LoopMs);
        double loopStart = loop * LoopMs;
        double t = e - loopStart;
        if (t < FirstStepMs) return (Start + TimeSpan.FromMilliseconds(loopStart), FirstStepMs);
        int i = (int)((t - FirstStepMs) / StepMs);
        return (Start + TimeSpan.FromMilliseconds(loopStart + FirstStepMs + i * (double)StepMs), StepMs);
    }

    /// <summary>
    /// Feld, das bei einer Auswahl zum Zeitpunkt <paramref name="now"/> gemeint ist.
    /// Reaktionsausgleich: eine Auswahl kurz nach dem Weiterschalten zählt noch für das vorige Feld.
    /// </summary>
    /// <summary>Der wirksame Reaktionsausgleich für diese Liste.</summary>
    public double GraceFor(int graceMs) => Math.Clamp(graceMs, 0, StepMs * 0.4);

    public int SelectIndex(TimeSpan now, int graceMs)
    {
        // Bei sehr kurzen Schritten (Tempo weit erhöht) höchstens 40 % des Schritts – sonst nähme jeder Druck das Feld davor.
        var t = now - TimeSpan.FromMilliseconds(GraceFor(graceMs));
        if (t < NotBefore) t = NotBefore;
        return IndexAt(t);
    }
}
