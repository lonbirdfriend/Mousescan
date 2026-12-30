namespace MouseScan.Core.Elements;

/// <summary>Rechteck in physischen Bildschirmpixeln.</summary>
public readonly record struct RectD(double X, double Y, double W, double H)
{
    public double Right => X + W;
    public double Bottom => Y + H;
    public double CenterX => X + W / 2;
    public double CenterY => Y + H / 2;
    public double Area => Math.Max(0, W) * Math.Max(0, H);
    public bool IsEmpty => W <= 0 || H <= 0;

    public RectD Intersect(RectD o)
    {
        double x = Math.Max(X, o.X), y = Math.Max(Y, o.Y);
        double r = Math.Min(Right, o.Right), b = Math.Min(Bottom, o.Bottom);
        return r <= x || b <= y ? default : new RectD(x, y, r - x, b - y);
    }

    public bool Contains(double px, double py) => px >= X && px <= Right && py >= Y && py <= Bottom;

    /// <summary>Abstand eines Punktes zum Rechteck (0 = liegt darin).</summary>
    public double DistanceTo(double px, double py)
    {
        double dx = Math.Max(Math.Max(X - px, 0), px - Right);
        double dy = Math.Max(Math.Max(Y - py, 0), py - Bottom);
        return Math.Sqrt(dx * dx + dy * dy);
    }
}

public enum ElementRole { Normal, Text, WindowChrome, Taskbar, Popup }

/// <summary>Eine erkannte Bedienfläche (Knopf, Link, Eingabefeld …).</summary>
public sealed record ScreenElement(string Name, string Kind, RectD Bounds, ElementRole Role = ElementRole.Normal);

/// <summary>
/// „Ziel-Magnet“ für den Linien-Scan: Die Linien bestimmen den Punkt – liegt er auf oder knapp neben einem Knopf,
/// Link oder Eingabefeld, wird diese Bedienfläche hervorgehoben und sicher getroffen. So verzeiht der Linien-Scan
/// kleine Ungenauigkeiten, ohne dass sich an der Bedienung etwas ändert.
/// </summary>
public static class TargetSnap
{
    /// <summary>Nur überschaubare Bedienflächen ziehen von außen an – keine ganzen Seiten oder Textbereiche.</summary>
    public const double MaxWidth = 700, MaxHeight = 160;

    /// <summary>Umkreis nach der Feineinstellung: Wer die Linie genau gestellt hat, meint genau diese Stelle.</summary>
    public const double PreciseRadius = 6;

    /// <summary>Eine ganze Fläche (Seite, Liste, großes Dokument) – breit UND hoch.</summary>
    public static bool IsArea(ScreenElement e) => e.Bounds.W > MaxWidth && e.Bounds.H > MaxHeight;

    /// <summary>Den Rahmen nur um überschaubare Ziele zeichnen – ein Rahmen um den halben Bildschirm hilft niemandem.</summary>
    public static bool ShowsFrame(ScreenElement e) => !IsArea(e);

    /// <summary>Filtert unbrauchbare und doppelte Elemente.</summary>
    public static List<ScreenElement> Clean(IEnumerable<ScreenElement> raw, RectD screen, RectD? exclude = null)
    {
        var candidates = raw
            .Select(e => e with { Bounds = e.Bounds.Intersect(screen) })
            .Where(e => e.Bounds.W >= 6 && e.Bounds.H >= 6)
            // Was auf der eigenen Leiste liegt, ist nicht zu sehen – außer Menüs, vor denen die Leiste zurücktritt.
            .Where(e => e.Role == ElementRole.Popup || exclude is not { } ex || !ex.Contains(e.Bounds.CenterX, e.Bounds.CenterY))
            .OrderBy(e => e.Bounds.Area)
            .ToList();

        var kept = new List<ScreenElement>();
        foreach (var e in candidates)
        {
            bool dup = kept.Any(k =>
            {
                var inter = k.Bounds.Intersect(e.Bounds).Area;
                double iou = inter / (k.Bounds.Area + e.Bounds.Area - inter);
                return iou > 0.6;
            });
            if (!dup) kept.Add(e);
        }
        return kept;
    }

    /// <summary>
    /// Die Bedienfläche, die am Punkt gemeint ist.
    /// <list type="number">
    /// <item>Liegt der Punkt in einer Bedienfläche, gilt die kleinste davon – egal wie breit oder hoch. Der Magnet zieht
    /// nie aus einer Bedienfläche heraus: Sonst wären z. B. breite Adressleisten oder große Textfelder neben Knöpfen
    /// und Tabs gar nicht zu treffen. Nur ganze Flächen (Seiten, große Listen) zählen hier nicht – außer es sind
    /// Textfelder.</item>
    /// <item>Sonst die nächste überschaubare Bedienfläche im Umkreis.</item>
    /// </list>
    /// </summary>
    public static ScreenElement? Find(IReadOnlyList<ScreenElement>? elements, double x, double y, double radius)
    {
        if (elements == null || elements.Count == 0) return null;

        ScreenElement? inside = null;
        foreach (var e in elements)
        {
            if (!e.Bounds.Contains(x, y)) continue;
            if (IsArea(e) && e.Role != ElementRole.Text) continue;
            if (inside == null || e.Bounds.Area < inside.Bounds.Area) inside = e;
        }
        if (inside != null) return inside;

        ScreenElement? best = null;
        double bestDist = double.MaxValue, bestArea = double.MaxValue;
        foreach (var e in elements)
        {
            if (e.Bounds.W > MaxWidth || e.Bounds.H > MaxHeight) continue;
            double d = e.Bounds.DistanceTo(x, y);
            if (d > radius) continue;
            // zuerst der Abstand, bei Gleichstand die kleinere Fläche (das genauere Ziel)
            if (d < bestDist - 0.5 || (Math.Abs(d - bestDist) <= 0.5 && e.Bounds.Area < bestArea))
            {
                best = e;
                bestDist = d;
                bestArea = e.Bounds.Area;
            }
        }
        return best;
    }

    /// <summary>Klickpunkt: unverändert, wenn er in der Bedienfläche liegt – sonst der nächste Punkt darin.</summary>
    public static (int X, int Y) ClickPoint(ScreenElement? target, double x, double y)
    {
        if (target == null) return ((int)Math.Round(x), (int)Math.Round(y));
        var b = target.Bounds;
        double ix = Math.Min(4, b.W / 2), iy = Math.Min(4, b.H / 2);
        double cx = Math.Clamp(x, b.X + ix, b.Right - ix);
        double cy = Math.Clamp(y, b.Y + iy, b.Bottom - iy);
        return ((int)Math.Round(cx), (int)Math.Round(cy));
    }
}
