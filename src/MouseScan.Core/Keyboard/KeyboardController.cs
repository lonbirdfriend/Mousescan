using System.Text;
using MouseScan.Core.Prediction;
using MouseScan.Core.Scanning;
using MouseScan.Core.Settings;

namespace MouseScan.Core.Keyboard;

// Tags, an denen die Oberfläche erkennt, was gerade markiert ist.
public sealed record RowTag(int Row);
public sealed record KeyTag(int Row, int Key);
public sealed record CharTag(int Row, int Key, int Char);
public sealed record SuggestionTag(int Index);
public sealed record CommandTag(MenuItem Item);
public sealed class SuggestionsRowTag { public static readonly SuggestionsRowTag I = new(); }
public sealed class CommandsRowTag { public static readonly CommandsRowTag I = new(); }
public sealed class RowsRootTag { public static readonly RowsRootTag I = new(); }

/// <summary>
/// Die Wortampel als Ein-Taster-Tastatur. Oberste Ebene in fester Reihenfolge:
///   Befehle (Feld 0) · Wörter · Grün · Gelb · Rot · Grün.
///
/// „Halten &amp; Loslassen“: Halten → die Farben laufen, Loslassen nimmt die Farbe · die Tasten laufen von selbst,
/// Drücken nimmt die Taste · gehalten laufen die Buchstaben, Loslassen schreibt. Kurz tippen = Feld 0 (Befehle).
/// „Nur Tippen“: alles läuft von selbst, jedes Drücken nimmt das Markierte.
/// </summary>
public sealed class KeyboardController
{
    private readonly WordPredictor _predictor;
    private readonly StringBuilder _word = new();
    private readonly StringBuilder _recent = new();
    private bool _shift;
    private bool _sentenceStart = true;
    /// <summary>Das Wort vor dem aktuellen (klein geschrieben): "" = Satzanfang, null = unbekannt.</summary>
    private string? _prev = WordPredictor.SentenceStart;
    /// <summary>Das letzte Leerzeichen kam von einem Wortvorschlag – ein Satzzeichen danach rückt an das Wort heran.</summary>
    private bool _autoSpace;
    private AppSettings _settings = null!;
    private TimeSpan _now;

    public KeyboardController(AppSettings settings, KeyboardLayout layout, WordPredictor predictor)
    {
        Nav = new ScanNavigator(settings);
        Settings = settings;
        Layout = layout;
        _predictor = predictor;
        Nav.Changed += () => Changed?.Invoke();
        UpdateSuggestions();
    }

    public AppSettings Settings
    {
        get => _settings;
        set { _settings = value; Nav.Settings = value; }
    }

    public KeyboardLayout Layout { get; set; }
    public ScanNavigator Nav { get; }
    /// <summary>Ein gehaltener Durchlauf ist zu Ende bzw. das Wiederholen hat seine Grenze erreicht.</summary>
    public bool ScanEnded => Nav.ScanEnded;
    /// <summary>Die gehaltenen Zeilen sind durchgelaufen: Die Markierung steht auf ✕ (weiter halten blendet aus).</summary>
    public bool RootRunEnded => Nav.Levels.Count == 1 && Nav.Current?.Parked == true;
    public IReadOnlyList<string> Suggestions { get; private set; } = Array.Empty<string>();
    public string CurrentWord => _word.ToString();
    /// <summary>Zuletzt selbst geschriebener Text (Vorschau, falls das Zielprogramm nichts verrät).</summary>
    public string RecentText => _recent.ToString();
    public bool ShiftActive => _shift;
    public bool UpperCase => _shift || (Settings.Keyboard.AutoCapitalize && _sentenceStart);
    /// <summary>In Passwortfeldern: nichts lernen, nichts vorschlagen, nichts anzeigen.</summary>
    public bool PrivateField
    {
        get => _privateField;
        set
        {
            if (_privateField == value) return;
            _privateField = value;
            UpdateSuggestions();
            if (Nav.RootTag is RowsRootTag) Nav.RefreshRoot(_now);
        }
    }
    private bool _privateField;
    private bool HoldStyle => Settings.Timing.Style == InteractionStyle.Wortampel;

    public event Action? Changed;
    public event Action<string>? TypeText;
    public event Action<KeyCommand>? Command;
    public event Action? SwitchToMouseRequested;
    public event Action? SleepRequested;

    // ------------------------------------------------------------------ Steuerung

    public void Reset()
    {
        Abort();
        _word.Clear();
        _recent.Clear();
        _shift = false;
        _sentenceStart = true;
        _prev = WordPredictor.SentenceStart;
        _autoSpace = false;
        UpdateSuggestions();
    }

    /// <summary>
    /// Schreibkontext aus dem vorhandenen Feldtext ableiten (Satzanfang? angefangenes Wort?) –
    /// so stimmt die Großschreibung auch nach einem Ausflug in den Klick-Modus.
    /// </summary>
    public void SetContext(string fieldText)
    {
        var t = (fieldText ?? "").Replace('↵', '\n').TrimStart('…');
        var trimmed = t.TrimEnd(' ', '\t');
        _sentenceStart = trimmed.Length == 0 || ".!?\n".Contains(trimmed[^1]);
        _word.Clear();
        _autoSpace = false;
        int i = t.Length;
        if (t.Length > 0 && !char.IsWhiteSpace(t[^1]))
        {
            while (i > 0 && char.IsLetterOrDigit(t[i - 1])) i--;
            _word.Append(t[i..]);
        }
        // Das Wort davor – für die Vorschläge zum nächsten Wort.
        int end = i;
        while (end > 0 && t[end - 1] == ' ') end--;
        int start = end;
        while (start > 0 && char.IsLetterOrDigit(t[start - 1])) start--;
        _prev = end == 0 || ".!?\n".Contains(t[end - 1]) ? WordPredictor.SentenceStart
            : start < end ? t[start..end].ToLowerInvariant() : null;
        UpdateSuggestions();
        // Kam der Kontext erst nach dem Öffnen: oberste Ebene neu aufbauen, damit Anzeige und Auswahl übereinstimmen.
        if (Nav.RootTag is RowsRootTag) Nav.RefreshRoot(_now);
    }

    public void Abort()
    {
        Nav.Close();
        Changed?.Invoke();
    }

    public void OnDown(TimeSpan now)
    {
        _now = now;
        if (Nav.IsOpen) { Nav.OnDown(now); return; }
        // Halten & Loslassen: Feld 0 („Befehle“) bleibt nur kurz markiert – wer kurz tippt, öffnet die Befehle.
        Nav.Open(RootItems(), now, held: true, RowsRootTag.I, RootItems,
            firstStepMs: HoldStyle ? Settings.Timing.TapMaxMs : null, stepFactor: Settings.Tempo.RowPercent / 100.0);
    }

    public void OnUp(TimeSpan now)
    {
        _now = now;
        if (Nav.IsOpen) Nav.OnUp(now);
    }

    public void Tick(TimeSpan now)
    {
        _now = now;
        Nav.Tick(now);
    }

    /// <summary>Zeichen, wie es geschrieben wird (Groß-/Kleinschreibung nach Regeln).</summary>
    public string OutputChar(string c)
    {
        if (UpperCase && c.Length == 1 && char.IsLetter(c[0]) && c != "ß")
            return c.ToUpperInvariant();
        return c;
    }

    /// <summary>Zeichen, wie es auf der Taste steht (fest, wechselt nicht mit der Großschreibung).</summary>
    public string LabelChar(string c) =>
        Settings.Keyboard.UpperCaseLabels && c != "ß" ? c.ToUpperInvariant() : c;

    // ------------------------------------------------------------------ Scan-Bäume

    /// <summary>Oberste Ebene: Befehle (Feld 0) · Wörter · die Farbzeilen. Die Wörter stehen vorn, weil ein Vorschlag
    /// viele Buchstaben spart – und immer an derselben Stelle (auch ohne Vorschläge), damit der Takt gleich bleibt.</summary>
    public IReadOnlyList<ScanItem> RootItems()
    {
        var items = new List<ScanItem>
        {
            new()
            {
                Label = "Befehle", Speak = "Befehle", Color = "#64748B", Tag = CommandsRowTag.I,
                ChildStepFactor = ListFactor,
                Children = () => CommandItems(CommandMenu.Items),
            },
        };
        var snapshot = Suggestions.ToList();
        if (Settings.Keyboard.WordPrediction)
            items.Add(new ScanItem
            {
                Label = "Wörter", Color = "#2563EB", Tag = SuggestionsRowTag.I, ChildStepFactor = ListFactor,
                Speak = snapshot.Count > 0 ? "Wörter: " + string.Join(", ", snapshot) : "keine Wörter",
                Children = () => snapshot.Select((w, i) => new ScanItem
                {
                    Label = w, Tag = new SuggestionTag(i), Color = "#2563EB",
                    After = AfterAction.Root,
                    Execute = () => CommitSuggestion(w),
                }).ToList(),
            });
        for (int r = 0; r < Layout.Rows.Count; r++)
        {
            int row = r;
            var lr = Layout.Rows[r];
            items.Add(new ScanItem
            {
                Label = lr.Name, Color = lr.Color, Tag = new RowTag(row),
                ChildStepFactor = Settings.Tempo.KeyPercent / 100.0,
                Speak = lr.Name + ": " + string.Join(" ", lr.Keys.SelectMany(k => k.Chars).Take(12)),
                Children = () => KeyItems(row),
            });
        }
        return items;
    }

    private double ListFactor => Settings.Tempo.ListPercent / 100.0;

    private IReadOnlyList<ScanItem> KeyItems(int row)
    {
        var lr = Layout.Rows[row];
        var list = new List<ScanItem>();
        for (int k = 0; k < lr.Keys.Count; k++)
        {
            int key = k;
            var def = lr.Keys[k];
            var tag = new KeyTag(row, key);
            if (def.Command is { } cmd)
                list.Add(new ScanItem { Label = def.DisplayLabel, Speak = def.Speak, Badge = def.Number, Color = lr.Color, Tag = tag, Repeat = def.Repeat, After = AfterAction.Root, Execute = () => ExecCommand(cmd) });
            else if (def.Chars.Count == 1)
                list.Add(new ScanItem { Label = def.Chars[0], Speak = def.Speak ?? SpeakChar(def.Chars[0]), Badge = def.Number, Color = lr.Color, Tag = tag, After = AfterAction.Root, Execute = () => TypeChar(def.Chars[0]) });
            else
                list.Add(new ScanItem
                {
                    Label = def.DisplayLabel, Speak = def.Speak ?? string.Join(" ", def.Chars), Badge = def.Number,
                    Color = lr.Color, Tag = tag,
                    // Die einzelnen Buchstaben laufen schneller als Zeilen und Tasten – es sind nur wenige, gut überschaubare Felder.
                    ChildStepFactor = Settings.Keyboard.CharStepPercent / 100.0,
                    Children = () => def.Chars.Select((c, i) => new ScanItem
                    {
                        Label = c, Speak = SpeakChar(c), Color = lr.Color, Tag = new CharTag(row, key, i),
                        After = AfterAction.Root,
                        Execute = () => TypeChar(c),
                    }).ToList(),
                });
        }
        return list;
    }

    private IReadOnlyList<ScanItem> CommandItems(IReadOnlyList<MenuItem> items, bool inSub = false) =>
        items.Select(m => CommandItem(m, inSub)).ToList();

    private ScanItem CommandItem(MenuItem m, bool inSub)
    {
        // In Untermenüs (Zahlen, Zeichen, Pfeile) bleibt die Ebene offen: mehrere hintereinander ohne neuen Anlauf.
        var after = inSub ? AfterAction.Stay : AfterAction.Root;
        var tag = new CommandTag(m);
        return m.Kind switch
        {
            MenuActionKind.Text => new ScanItem { Label = m.Label, Speak = m.Speak, Tag = tag, After = after, Execute = () => TypeString(m.Text!) },
            MenuActionKind.Command => new ScanItem { Label = m.Label, Speak = m.Speak, Tag = tag, After = after, Repeat = m.Repeat, RepeatLimit = m.RepeatLimit, Execute = () => ExecCommand(m.Command) },
            MenuActionKind.Shift => new ScanItem { Label = m.Label, Speak = m.Speak, Tag = tag, After = AfterAction.Root, Execute = () => { _shift = !_shift; UpdateSuggestions(); } },
            MenuActionKind.SubMenu => new ScanItem { Label = m.Label, Speak = m.Speak, Tag = tag, ChildStepFactor = ListFactor, Children = () => CommandItems(m.Children!, inSub: true) },
            MenuActionKind.SwitchToMouse => new ScanItem { Label = m.Label, Speak = m.Speak, Tag = tag, Execute = () => { Nav.Close(); SwitchToMouseRequested?.Invoke(); } },
            MenuActionKind.Sleep => new ScanItem { Label = m.Label, Speak = m.Speak, Tag = tag, Execute = () => { Nav.Close(); SleepRequested?.Invoke(); } },
            _ => new ScanItem { Label = m.Label, Speak = m.Speak, Tag = tag, Execute = () => Nav.Close() },
        };
    }

    private static string SpeakChar(string c) => c switch
    {
        "." => "Punkt", "," => "Komma", "?" => "Fragezeichen", "!" => "Ausrufezeichen", "-" => "Strich",
        _ => c,
    };

    // ------------------------------------------------------------------ Schreiben

    private void TypeChar(string c) => TypeString(OutputChar(c));

    private void TypeString(string s)
    {
        // Nach einem Wortvorschlag steht schon ein Leerzeichen: Ein Satzzeichen gehört direkt ans Wort.
        if (_autoSpace && s.Length == 1 && ".,!?:;".Contains(s[0]))
        {
            Command?.Invoke(KeyCommand.Backspace);
            if (_recent.Length > 0) _recent.Length--;
        }
        _autoSpace = false;
        TypeText?.Invoke(s);
        Remember(s);
        foreach (char ch in s)
        {
            if (char.IsLetterOrDigit(ch) || (ch == '-' && _word.Length > 0))
            {
                _word.Append(ch);
                _sentenceStart = false;
            }
            else
            {
                FinishWord();
                if (ch is '.' or '!' or '?' or '\n') { _sentenceStart = true; _prev = WordPredictor.SentenceStart; }
            }
        }
        _shift = false;
        UpdateSuggestions();
    }

    private void ExecCommand(KeyCommand cmd)
    {
        _autoSpace = false;
        Command?.Invoke(cmd);
        switch (cmd)
        {
            case KeyCommand.Backspace:
                if (_word.Length > 0) _word.Length--;
                else _prev = null;      // ins Wort davor gelöscht: der Zusammenhang ist nicht mehr sicher
                if (_recent.Length > 0) _recent.Length--;
                break;
            case KeyCommand.Enter:
                FinishWord();
                Remember("\n");
                _sentenceStart = true;
                _prev = WordPredictor.SentenceStart;
                break;
            case KeyCommand.DeleteWord:
                if (_word.Length == 0) _prev = null;
                _word.Clear();
                TrimRecentWord();
                break;
            case KeyCommand.Copy:
            case KeyCommand.SelectAll:
                break;
            default:
                _word.Clear();
                _prev = null;
                break;
        }
        UpdateSuggestions();
    }

    private void CommitSuggestion(string suggestion)
    {
        string typed = _word.ToString();
        string target = suggestion;
        if ((typed.Length > 0 && char.IsUpper(typed[0])) || (typed.Length == 0 && UpperCase))
            target = char.ToUpperInvariant(suggestion[0]) + suggestion[1..];

        if (target.StartsWith(typed, StringComparison.Ordinal))
        {
            TypeText?.Invoke(target[typed.Length..] + " ");
            Remember(target[typed.Length..] + " ");
        }
        else
        {
            for (int i = 0; i < typed.Length; i++) Command?.Invoke(KeyCommand.Backspace);
            if (_recent.Length >= typed.Length) _recent.Length -= typed.Length;
            TypeText?.Invoke(target + " ");
            Remember(target + " ");
        }
        if (!PrivateField) _predictor.Learn(target, _prev);
        _prev = target.ToLowerInvariant();
        _autoSpace = true;
        _word.Clear();
        _shift = false;
        _sentenceStart = false;
        UpdateSuggestions();
    }

    /// <summary>Vorschlag so zeigen, wie er geschrieben wird: groß am Satzanfang bzw. wenn groß begonnen wurde.</summary>
    private string Shape(string word)
    {
        bool upper = _word.Length > 0 ? char.IsUpper(_word[0]) : UpperCase;
        return upper && word.Length > 0 ? char.ToUpperInvariant(word[0]) + word[1..] : word;
    }

    private void Remember(string s)
    {
        _recent.Append(s);
        if (_recent.Length > 200) _recent.Remove(0, _recent.Length - 200);
    }

    private void TrimRecentWord()
    {
        int i = _recent.Length;
        while (i > 0 && char.IsWhiteSpace(_recent[i - 1])) i--;
        while (i > 0 && !char.IsWhiteSpace(_recent[i - 1])) i--;
        _recent.Length = i;
    }

    private void FinishWord()
    {
        if (_word.Length == 0) return;
        if (_word.Length >= 2 && !PrivateField) _predictor.Learn(_word.ToString(), _prev);
        _prev = _word.ToString().ToLowerInvariant();
        _word.Clear();
    }

    private void UpdateSuggestions()
    {
        int max = Settings.Keyboard.MaxSuggestions;
        if (!Settings.Keyboard.WordPrediction || PrivateField) Suggestions = Array.Empty<string>();
        else if (_word.Length >= 1) Suggestions = _predictor.Suggest(_word.ToString(), max, _prev).Select(Shape).ToList();
        else Suggestions = _predictor.Next(_prev, max).Select(Shape).ToList(); // am Wortanfang: was meist als Nächstes kommt
        Changed?.Invoke();
    }
}
