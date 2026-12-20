namespace MouseScan.Core.Keyboard;

/// <summary>
/// Morsezeichen (international, dazu die deutschen Umlaute). Intern steht „.“ für einen Punkt und „-“ für einen Strich;
/// angezeigt werden „·“ und „−“.
/// </summary>
public static class MorseCode
{
    public const char Dot = '.', Dash = '-';

    private static readonly (string Code, string Text)[] Entries =
    {
        (".-", "a"), ("-...", "b"), ("-.-.", "c"), ("-..", "d"), (".", "e"), ("..-.", "f"), ("--.", "g"),
        ("....", "h"), ("..", "i"), (".---", "j"), ("-.-", "k"), (".-..", "l"), ("--", "m"), ("-.", "n"),
        ("---", "o"), (".--.", "p"), ("--.-", "q"), (".-.", "r"), ("...", "s"), ("-", "t"), ("..-", "u"),
        ("...-", "v"), (".--", "w"), ("-..-", "x"), ("-.--", "y"), ("--..", "z"),
        (".-.-", "ä"), ("---.", "ö"), ("..--", "ü"), ("----", "ch"), ("...--..", "ß"),
        (".----", "1"), ("..---", "2"), ("...--", "3"), ("....-", "4"), (".....", "5"),
        ("-....", "6"), ("--...", "7"), ("---..", "8"), ("----.", "9"), ("-----", "0"),
        (".-.-.-", "."), ("--..--", ","), ("..--..", "?"), ("-.-.--", "!"), ("-....-", "-"), ("---...", ":"),
        ("-.-.-.", ";"), ("-..-.", "/"), (".--.-.", "@"), ("-.--.", "("), ("-.--.-", ")"), (".-.-.", "+"),
        ("-...-", "="), (".-..-.", "\""), (".----.", "'"),
    };

    private static readonly Dictionary<string, string> ByCode = Entries.ToDictionary(e => e.Code, e => e.Text);
    private static readonly Dictionary<string, string> ByText = Entries.ToDictionary(e => e.Text, e => e.Code);

    /// <summary>Längster Code (ß).</summary>
    public static readonly int MaxLength = Entries.Max(e => e.Code.Length);

    /// <summary>Das Zeichen zu einem Code – null, wenn es keins gibt.</summary>
    public static string? Lookup(string code) => ByCode.GetValueOrDefault(code);

    /// <summary>Der Code eines Zeichens („a“ → „.-“) – null, wenn es keins gibt.</summary>
    public static string? CodeOf(string text) => ByText.GetValueOrDefault(text);

    /// <summary>„Irrung“: sechs oder mehr Punkte löschen das letzte Zeichen (im Funkverkehr sind es acht).</summary>
    public const int ErrorDots = 6;
    public static bool IsError(string code) => code.Length >= ErrorDots && code.All(c => c == Dot);
    /// <summary>Kann aus diesem Code noch etwas werden (ein Zeichen oder die Irrung)?</summary>
    public static bool CanContinue(string code) => IsPrefix(code) || (code.All(c => c == Dot) && code.Length < 12);

    /// <summary>Beginnt irgendein Zeichen mit diesem Code? (Sonst lohnt es nicht weiterzumorsen.)</summary>
    public static bool IsPrefix(string code) => Entries.Any(e => e.Code.StartsWith(code, StringComparison.Ordinal));

    /// <summary>„.-“ → „· −“ für die Anzeige.</summary>
    public static string Pretty(string code) =>
        string.Join(" ", code.Select(c => c == Dot ? "·" : "−"));

    /// <summary>
    /// Der Morsebaum bis zur Tiefe <paramref name="depth"/>: jeder Knoten mit Code und Zeichen (oder leer).
    /// Reihenfolge: Ebene für Ebene, in jeder Ebene von links (nur Punkte) nach rechts (nur Striche).
    /// </summary>
    public static IReadOnlyList<(string Code, string? Text)> Tree(int depth)
    {
        var list = new List<(string, string?)>();
        for (int d = 1; d <= depth; d++)
            for (int i = 0; i < 1 << d; i++)
            {
                var chars = new char[d];
                for (int b = 0; b < d; b++) chars[b] = ((i >> (d - 1 - b)) & 1) == 0 ? Dot : Dash;
                var code = new string(chars);
                list.Add((code, Lookup(code)));
            }
        return list;
    }
}
