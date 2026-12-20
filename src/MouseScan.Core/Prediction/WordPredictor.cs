using System.Text.Json;

namespace MouseScan.Core.Prediction;

/// <summary>
/// Lokale Wortvorhersage: Grundwortschatz + häufige Wendungen + alles, was der Nutzer selbst schreibt.
/// Sie ergänzt angefangene Wörter und schlägt nach einem Wort das wahrscheinlich nächste vor
/// („guten“ → „Morgen“). Gelerntes steigt mit jeder Verwendung nach oben. Nichts verlässt den Rechner.
/// </summary>
public sealed class WordPredictor
{
    private sealed class Entry
    {
        public string Word = "";
        public double BaseScore;
        public int Uses;
        /// <summary>Neue Wörter zählen erst ab der 2. Verwendung – ein einmaliger Tippfehler wird so nicht vorgeschlagen.</summary>
        public bool Visible => BaseScore > 0 || Uses >= 2;
        /// <summary>Eigene Verwendung zählt stark, wächst aber gebremst – drei, vier Verwendungen schlagen jedes Listenwort.</summary>
        public double Score => BaseScore + (Visible ? UseBonus * Math.Log2(1 + Uses) : 0);
    }

    /// <summary>Ein Wort, das auf ein anderes folgt (mit der Schreibweise an dieser Stelle, z. B. „Morgen“ nach „guten“).</summary>
    private sealed class Follower
    {
        public string Word = "";
        public double BaseScore;
        public int Uses;
        public double Score => BaseScore + Math.Min(Uses, 10) * PairUse;
    }

    private const double MaxBase = 1000, UseBonus = 500, PairBase = 1500, PairUse = 600, PhraseBonus = 120;
    /// <summary>Schlüssel für „am Satzanfang“.</summary>
    public const string SentenceStart = "";

    private readonly Dictionary<string, Entry> _byLower = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, Follower>> _pairs = new(StringComparer.Ordinal);
    private int _phraseCount;

    public int Count => _byLower.Count;

    private static IEnumerable<string> Lines(IEnumerable<string> lines) =>
        lines.Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#'));

    /// <summary>Wörter, häufigste zuerst. Eine Zeile darf mehrere Wörter enthalten.</summary>
    public void AddBaseWords(IEnumerable<string> wordsMostFrequentFirst)
    {
        var list = Lines(wordsMostFrequentFirst)
            .SelectMany(l => l.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .ToList();
        for (int i = 0; i < list.Count; i++)
        {
            var key = list[i].ToLowerInvariant();
            if (_byLower.TryGetValue(key, out var e))
            {
                if (e.BaseScore <= 0) e.BaseScore = MaxBase * (list.Count - i) / list.Count;
                continue;
            }
            _byLower[key] = new Entry { Word = list[i], BaseScore = MaxBase * (list.Count - i) / list.Count };
        }
    }

    /// <summary>Häufige Wendungen, eine pro Zeile („guten Morgen“, „wie geht es dir“). Daraus entstehen die
    /// Vorschläge für das nächste Wort und für den Satzanfang.</summary>
    public void AddPhrases(IEnumerable<string> phrases)
    {
        foreach (var line in Lines(phrases))
        {
            string prev = SentenceStart;
            foreach (var w in line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                var word = w.Trim('.', ',', '?', '!');
                if (word.Length == 0) continue;
                var key = word.ToLowerInvariant();
                // Wörter aus echten Wendungen sind im Alltag gefragt: Sie rücken unter den Ergänzungen nach vorn
                // („trin“ → „trinken“ vor „trinke“).
                if (_byLower.TryGetValue(key, out var known)) known.BaseScore += PhraseBonus;
                else _byLower[key] = new Entry { Word = word, BaseScore = 1 + PhraseBonus };
                // Frühere Zeilen der Liste zählen etwas mehr – so bestimmt ihre Reihenfolge die Vorschläge am Satzanfang.
                var f = Pair(prev, word);
                f.BaseScore = Math.Max(f.BaseScore, PairBase - Math.Min(_phraseCount, 1000) * 0.5);
                prev = key;
            }
            _phraseCount++;
        }
    }

    public void LoadBuiltIn()
    {
        AddBaseWords(Resource("woerter-de.txt"));
        AddPhrases(Resource("wendungen-de.txt"));
    }

    private static string[] Resource(string name)
    {
        using var s = typeof(WordPredictor).Assembly.GetManifestResourceStream(name);
        if (s == null) return Array.Empty<string>();
        using var r = new StreamReader(s);
        return r.ReadToEnd().Split('\n');
    }

    private Follower Pair(string prevLower, string word)
    {
        if (!_pairs.TryGetValue(prevLower, out var d)) _pairs[prevLower] = d = new(StringComparer.Ordinal);
        var key = word.ToLowerInvariant();
        if (!d.TryGetValue(key, out var f)) d[key] = f = new Follower { Word = word };
        return f;
    }

    private static bool Learnable(string word) =>
        word.Length is >= 2 and <= 40 && word.Any(char.IsLetter);

    /// <param name="previous">Das Wort davor (null = unbekannt, <see cref="SentenceStart"/> = Satzanfang).</param>
    public void Learn(string word, string? previous = null)
    {
        word = word.Trim();
        if (!Learnable(word)) return;
        var key = word.ToLowerInvariant();
        if (!_byLower.TryGetValue(key, out var e))
            _byLower[key] = e = new Entry { Word = word };
        e.Uses++;
        // Satzanfänge nicht lernen: dort ist fast jedes Wort möglich, und die Großschreibung würde verfälscht.
        if (!string.IsNullOrEmpty(previous)) Pair(previous.ToLowerInvariant(), word).Uses++;
    }

    /// <summary>Ergänzungen für ein angefangenes Wort; was auf <paramref name="previous"/> oft folgt, steht vorn.</summary>
    public IReadOnlyList<string> Suggest(string prefix, int max, string? previous = null)
    {
        if (string.IsNullOrEmpty(prefix) || max <= 0) return Array.Empty<string>();
        var p = prefix.ToLowerInvariant();
        var found = new Dictionary<string, (string Word, double Score)>(StringComparer.Ordinal);
        foreach (var (key, e) in _byLower)
            if (e.Visible && key.Length > p.Length && key.StartsWith(p, StringComparison.Ordinal))
                found[key] = (e.Word, e.Score);
        if (previous != null && _pairs.TryGetValue(previous.ToLowerInvariant(), out var followers))
            foreach (var (key, f) in followers)
                if (f.Score > 0 && key.Length > p.Length && key.StartsWith(p, StringComparison.Ordinal))
                    found[key] = (f.Word, (found.TryGetValue(key, out var old) ? old.Score : 0) + f.Score);
        var result = found.Values
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Word.Length)
            .Take(max)
            .Select(x => x.Word)
            .ToList();
        // Passt gar nichts, war es wohl ein Vertipper: dann Wörter, die nur ein Zeichen daneben liegen.
        if (result.Count == 0 && p.Length >= 3) result.AddRange(Fuzzy(p, max, result));
        return result;
    }

    /// <summary>
    /// Vertipper-tolerant: Wörter, deren Anfang sich vom Getippten in genau einem Zeichen unterscheidet (ersetzt,
    /// fehlt, zu viel, vertauscht). Nur, wenn es keine echte Ergänzung gibt.
    /// </summary>
    private IEnumerable<string> Fuzzy(string p, int max, List<string> already)
    {
        var have = new HashSet<string>(already.Select(w => w.ToLowerInvariant()), StringComparer.Ordinal);
        return _byLower
            .Where(kv => kv.Value.Visible && !have.Contains(kv.Key) && kv.Key.Length >= p.Length
                         && kv.Key[0] == p[0] && kv.Key != p && PrefixWithinOne(p, kv.Key))
            .OrderByDescending(kv => kv.Value.Score)
            .ThenBy(kv => kv.Key.Length)
            .Take(max)
            .Select(kv => kv.Value.Word);
    }

    /// <summary>Lässt sich <paramref name="typed"/> mit höchstens einer Änderung zu einem Anfang von <paramref name="word"/> machen?</summary>
    internal static bool PrefixWithinOne(string typed, string word)
    {
        // gleiche Länge: ein Zeichen ersetzt oder zwei vertauscht
        if (word.Length >= typed.Length)
        {
            var w = word[..typed.Length];
            int diff = 0, first = -1;
            for (int i = 0; i < typed.Length; i++)
                if (typed[i] != w[i]) { if (diff++ == 0) first = i; }
            if (diff == 1) return true;
            if (diff == 2 && first + 1 < typed.Length && typed[first] == w[first + 1] && typed[first + 1] == w[first]) return true;
        }
        // ein Zeichen fehlt im Getippten
        if (word.Length >= typed.Length + 1)
            for (int i = 0; i <= typed.Length; i++)
                if (string.CompareOrdinal(typed, 0, word, 0, i) == 0 && string.CompareOrdinal(typed, i, word, i + 1, typed.Length - i) == 0)
                    return true;
        // ein Zeichen zu viel getippt
        for (int i = 0; i < typed.Length; i++)
        {
            var shorter = typed.Remove(i, 1);
            if (shorter.Length > 0 && word.StartsWith(shorter, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    /// <summary>Kennt die Vorhersage dieses Wort (Grundwortschatz, Wendungen oder schon einmal selbst geschrieben)?</summary>
    public bool Knows(string word) => _byLower.ContainsKey(word.ToLowerInvariant());

    /// <summary>Alle vorschlagbaren Wörter mit ihrer Bewertung (für die Autokorrektur).</summary>
    internal IEnumerable<(string Word, double Score)> Words() =>
        _byLower.Values.Where(e => e.Visible).Select(e => (e.Word, e.Score));

    /// <summary>Vorschläge für das nächste Wort: was auf <paramref name="previous"/> oft folgt, aufgefüllt mit den häufigsten Wörtern.</summary>
    public IReadOnlyList<string> Next(string? previous, int max)
    {
        var result = new List<string>();
        if (max <= 0) return result;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (previous != null && _pairs.TryGetValue(previous.ToLowerInvariant(), out var followers))
            foreach (var f in followers.Values.Where(f => f.Score > 0).OrderByDescending(f => f.Score).ThenBy(f => f.Word.Length))
            {
                if (result.Count >= max) break;
                if (seen.Add(f.Word.ToLowerInvariant())) result.Add(f.Word);
            }
        foreach (var w in Top(max + result.Count))
        {
            if (result.Count >= max) break;
            if (seen.Add(w.ToLowerInvariant())) result.Add(w);
        }
        return result;
    }

    /// <summary>Häufigste Wörter.</summary>
    public IReadOnlyList<string> Top(int max) =>
        _byLower.Values.Where(e => e.Visible && e.Word.Length >= 2).OrderByDescending(e => e.Score).Take(max).Select(e => e.Word).ToList();

    // ------------------------------------------------------------------ Gelerntes speichern

    /// <summary>Liest gelernte Wörter und Wortfolgen. Folgen stehen als „davor danach“ in derselben Datei.</summary>
    public void LoadUserWords(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            var d = JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(path));
            if (d == null) return;
            foreach (var (text, uses) in d)
            {
                int space = text.IndexOf(' ');
                if (space > 0)
                {
                    var f = Pair(text[..space].ToLowerInvariant(), text[(space + 1)..]);
                    f.Uses = Math.Max(f.Uses, uses);
                    continue;
                }
                var key = text.ToLowerInvariant();
                if (!_byLower.TryGetValue(key, out var e))
                    _byLower[key] = e = new Entry { Word = text };
                e.Uses = Math.Max(e.Uses, uses);
            }
        }
        catch { /* beschädigte Datei ignorieren */ }
    }

    public void SaveUserWords(string path)
    {
        var d = _byLower.Values.Where(e => e.Uses > 0).ToDictionary(e => e.Word, e => e.Uses);
        foreach (var (prev, followers) in _pairs)
            foreach (var f in followers.Values.Where(f => f.Uses > 0))
                d[prev + " " + f.Word] = f.Uses;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(d, new JsonSerializerOptions { WriteIndented = true }));
    }
}
