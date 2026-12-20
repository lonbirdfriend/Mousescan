using MouseScan.Core.Keyboard;

namespace MouseScan.Core.Prediction;

/// <summary>
/// Autokorrektur für die Morse-Tastatur. Verglichen wird nicht Buchstabe für Buchstabe, sondern das, was tatsächlich
/// gedrückt wurde: die Punkte und Striche samt Buchstabenpausen. So passen typische Morsefehler gut ins Raster –
/// ein Punkt zu viel („i“ statt „e“), Punkt statt Strich („r“ statt „k“) oder eine Pause zu lang bzw. zu kurz
/// („et“ statt „a“). Ein Wort, das die Vorhersage kennt, bleibt immer, wie es ist.
/// </summary>
public static class AutoCorrect
{
    private const double SymbolCost = 1.0, GapCost = 0.6;

    /// <summary>Das gemeinte Wort – oder null, wenn das Geschriebene bleiben soll.</summary>
    public static string? Morse(WordPredictor predictor, string word)
    {
        if (word.Length < 2 || !word.All(char.IsLetter) || predictor.Knows(word)) return null;
        var code = Encode(word.ToLowerInvariant());
        if (code == null) return null;
        int symbols = code.Count(c => c != ' ');
        // Kurze Wörter nur bei einem einzigen Fehler – sonst würden Namen und Abkürzungen „verbessert“.
        double limit = symbols <= 10 ? 1.0 : symbols <= 18 ? 1.6 : 2.2;

        string? best = null;
        double bestCost = double.MaxValue, maxScore = 1;
        var candidates = predictor.Words().ToList();
        foreach (var (_, score) in candidates) maxScore = Math.Max(maxScore, score);
        foreach (var (w, score) in candidates)
        {
            if (Math.Abs(w.Length - word.Length) > 2) continue;
            var c = Encode(w.ToLowerInvariant());
            if (c == null || Math.Abs(c.Length - code.Length) > 4) continue;
            double d = Distance(code, c, limit);
            if (d > limit) continue;
            // Bei gleichem Abstand gewinnt das häufigere Wort.
            double cost = d - 0.2 * score / maxScore;
            if (cost < bestCost) { bestCost = cost; best = w; }
        }
        if (best == null) return null;
        // Groß-/Kleinschreibung des Geschriebenen übernehmen
        if (char.IsUpper(word[0])) best = char.ToUpperInvariant(best[0]) + best[1..];
        return best;
    }

    /// <summary>„hallo“ → „.... .- .-.. .-.. ---“; null, wenn ein Zeichen keinen Morsecode hat.</summary>
    internal static string? Encode(string word)
    {
        var parts = new List<string>(word.Length);
        foreach (char ch in word)
        {
            var c = MorseCode.CodeOf(ch.ToString());
            if (c == null) return null;
            parts.Add(c);
        }
        return string.Join(" ", parts);
    }

    /// <summary>Gewichteter Editierabstand zweier Morsefolgen (Pausen sind billiger als Punkte und Striche).</summary>
    internal static double Distance(string a, string b, double stopAbove = double.MaxValue)
    {
        var prev = new double[b.Length + 1];
        var cur = new double[b.Length + 1];
        for (int j = 1; j <= b.Length; j++) prev[j] = prev[j - 1] + Cost(b[j - 1]);
        for (int i = 1; i <= a.Length; i++)
        {
            cur[0] = prev[0] + Cost(a[i - 1]);
            double rowMin = cur[0];
            for (int j = 1; j <= b.Length; j++)
            {
                char x = a[i - 1], y = b[j - 1];
                double sub = x == y ? 0 : x == ' ' || y == ' ' ? Cost(x) + Cost(y) : SymbolCost;
                cur[j] = Math.Min(prev[j - 1] + sub, Math.Min(prev[j] + Cost(x), cur[j - 1] + Cost(y)));
                rowMin = Math.Min(rowMin, cur[j]);
            }
            if (rowMin > stopAbove) return rowMin;   // wird nur noch teurer
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }

    private static double Cost(char c) => c == ' ' ? GapCost : SymbolCost;
}
