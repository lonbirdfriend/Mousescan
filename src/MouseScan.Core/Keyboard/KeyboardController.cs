using System.Text;
using MouseScan.Core.Prediction;
using MouseScan.Core.Scanning;
using MouseScan.Core.Settings;

namespace MouseScan.Core.Keyboard;

// Tags, an denen die Oberfläche erkennt, was gerade markiert ist.
public sealed record RowTag(int Row);
public sealed record KeyTag(int Row, int Key);
public sealed record CharTag(int Row, int Key, int Char);
/// <summary>Taste in einer Gruppe einer eigenen Tastatur (beliebig tief): Reihe und Taste der obersten Gruppe, dazu der Weg.</summary>
public sealed record GroupKeyTag(int Row, int Key, string Path, LayoutKey Def);
public sealed record SuggestionTag(int Index);
public sealed record CommandTag(MenuItem Item);
public sealed class SuggestionsRowTag { public static readonly SuggestionsRowTag I = new(); }
public sealed class CommandsRowTag { public static readonly CommandsRowTag I = new(); }
public sealed class RowsRootTag { public static readonly RowsRootTag I = new(); }
/// <summary>Oberste Ebene der Befehle bei der Morse-Tastatur (lange gehalten).</summary>
public sealed class MorseCommandsTag { public static readonly MorseCommandsTag I = new(); }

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
    /// <summary>Feststelltaste: dauerhaft groß, bis ⇧ noch einmal gewählt wird.</summary>
    private bool _capsLock;
    /// <summary>Gerade gezeigte Zusatzebene (Sonderzeichen) – gilt für ein Zeichen, dann wieder die Buchstaben.</summary>
    private KeyboardLayout? _layer;
    private KeyboardLayout _layout = null!;
    /// <summary>Zuletzt automatisch korrigiertes Wort – „Löschen“ direkt danach nimmt die Korrektur zurück.</summary>
    private sealed record Correction(string Original, string Fixed, int SeparatorLength, string? PrevBefore);
    private Correction? _lastCorrection;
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
        Morse = new MorseInput(this);
        Morse.Changed += () => Changed?.Invoke();
        UpdateSuggestions();
    }

    /// <summary>Morse-Eingabe (nur aktiv bei der Tastaturart <see cref="KeyboardKind.Morse"/>).</summary>
    public MorseInput Morse { get; }
    public bool IsMorse => Settings.Keyboard.Kind == KeyboardKind.Morse;
    /// <summary>Nichts angefangen: keine Ebene offen, kein Morsezeichen in Arbeit.</summary>
    public bool Idle => !Nav.IsOpen && !(IsMorse && Morse.Busy);

    public AppSettings Settings
    {
        get => _settings;
        set { _settings = value; Nav.Settings = value; }
    }

    public KeyboardLayout Layout
    {
        get => _layout;
        set { _layout = value; _layer = null; }
    }

    /// <summary>Was gerade zu sehen ist: das Layout oder eine seiner Ebenen (Sonderzeichen).</summary>
    public KeyboardLayout ActiveLayout => _layer ?? _layout;
    /// <summary>Alle Layouts – daraus kommen die Ebenen (z. B. „qwertz-zeichen“).</summary>
    public IReadOnlyList<KeyboardLayout>? Layers { get; set; }
    /// <summary>„hallp → hallo“, solange „Löschen“ die letzte Autokorrektur zurücknehmen kann.</summary>
    public string? CorrectionNote => _lastCorrection is { } c ? $"{c.Original} → {c.Fixed}" : null;
    public ScanNavigator Nav { get; }
    /// <summary>Ein gehaltener Durchlauf ist zu Ende bzw. das Wiederholen hat seine Grenze erreicht.</summary>
    public bool ScanEnded => Nav.ScanEnded;
    /// <summary>Die gehaltenen Zeilen sind durchgelaufen: Die Markierung steht auf ✕ (weiter halten blendet aus).</summary>
    public bool RootRunEnded => Nav.Levels.Count == 1 && Nav.Current?.Parked == true;
    public IReadOnlyList<string> Suggestions { get; private set; } = Array.Empty<string>();
    public string CurrentWord => _word.ToString();
    /// <summary>Zuletzt selbst geschriebener Text (Vorschau, falls das Zielprogramm nichts verrät).</summary>
    public string RecentText => _recent.ToString();
    public bool ShiftActive => _shift || _capsLock;
    public bool CapsLock => _capsLock;
    public bool UpperCase => _shift || _capsLock || (Settings.Keyboard.AutoCapitalize && _sentenceStart);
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
    /// <summary>Tastenkürzel einer eigenen Tastatur (z. B. Strg+C).</summary>
    public event Action<KeyChord>? Hotkey;
    /// <summary>Webseite/E-Mail öffnen (nur http, https, mailto – geprüft).</summary>
    public event Action<string>? OpenUrl;
    public event Action? SwitchToMouseRequested;
    public event Action? SleepRequested;

    // ------------------------------------------------------------------ Steuerung

    public void Reset()
    {
        Abort();
        _word.Clear();
        _recent.Clear();
        _shift = false;
        _capsLock = false;
        _layer = null;
        _lastCorrection = null;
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
        Morse.Reset();
        Nav.Close();
        Changed?.Invoke();
    }

    public void OnDown(TimeSpan now)
    {
        _now = now;
        if (Nav.IsOpen) { Nav.OnDown(now); return; }
        if (IsMorse) { Morse.OnDown(now); return; }
        // Halten & Loslassen: Feld 0 („Befehle“) bleibt nur kurz markiert – wer kurz tippt, öffnet die Befehle.
        Nav.Open(RootItems(), now, held: true, RowsRootTag.I, RootItems,
            firstStepMs: HoldStyle ? Settings.Timing.TapMaxMs : null, stepFactor: Settings.Tempo.RowPercent / 100.0);
    }

    public void OnUp(TimeSpan now)
    {
        _now = now;
        if (Nav.IsOpen) Nav.OnUp(now);
        else if (IsMorse) Morse.OnUp(now);
    }

    public void Tick(TimeSpan now)
    {
        _now = now;
        Nav.Tick(now);
        if (IsMorse && !Nav.IsOpen) Morse.Tick(now);
    }

    // ------------------------------------------------------------------ Morse

    /// <summary>Ein gemorstes Zeichen schreiben (Großschreibung und Vorschläge wie bei jeder Taste).</summary>
    internal void WriteMorse(string text)
    {
        if (text.Length == 1) TypeChar(text);
        else TypeString(UpperCase ? char.ToUpperInvariant(text[0]) + text[1..] : text);
    }

    /// <summary>Wortpause beim Morsen: Leerzeichen (mit Autokorrektur des Wortes davor).</summary>
    internal void MorseSpace() => TypeString(" ");

    /// <summary>„Irrung“ beim Morsen: das letzte Zeichen löschen (bzw. die letzte Autokorrektur zurücknehmen).</summary>
    internal void MorseBackspace() => ExecCommand(KeyCommand.Backspace);

    /// <summary>Lange gehalten: die Befehle laufen, solange gehalten wird – Loslassen nimmt.</summary>
    internal void OpenMorseCommands(TimeSpan now)
    {
        Nav.Open(MorseCommandItems(), now, held: true, MorseCommandsTag.I, stepFactor: ListFactor);
    }

    /// <summary>Höchstens so viele Vorschläge stehen beim Morsen vorn in den Befehlen.</summary>
    public const int MorseSuggestionCount = 3;

    /// <summary>
    /// Befehle der Morse-Tastatur. Vorn stehen die Wortvorschläge – direkt, ohne Untermenü: Lange halten und sofort
    /// loslassen übernimmt den ersten. Danach Leerzeichen · Löschen · Enter … wie in Feld 0.
    /// </summary>
    public IReadOnlyList<ScanItem> MorseCommandItems()
    {
        var items = new List<ScanItem>();
        if (Settings.Keyboard.WordPrediction && !PrivateField)
            items.AddRange(Suggestions.Take(MorseSuggestionCount).Select((w, i) => new ScanItem
            {
                Label = "✎ " + w, Speak = w, Color = "#2563EB", Tag = new SuggestionTag(i),
                After = AfterAction.Root,
                Execute = () => CommitSuggestion(w),
            }));
        items.AddRange(CommandItems(CommandMenu.Items));
        return items;
    }

    // ------------------------------------------------------------------ Tasten mit Sonderaufgaben

    /// <summary>Beschriftung einer Taste, so wie sie gerade wirkt (Umschalt, Groß-/Kleinschreibung).</summary>
    public string KeyCaption(LayoutKey key)
    {
        if (key.Action == KeyAction.Shift) return _capsLock ? "⇪ fest" : _shift ? "⇧ groß" : "⇧";
        if (!string.IsNullOrEmpty(key.Label)) return key.Label;
        if (key.Chars.Count == 0) return key.DisplayLabel;
        if (key.Chars.Count == 1)
        {
            if (_shift && key.Shift != null) return key.Shift;
            return ActiveLayout.CaseLabels ? OutputChar(key.Chars[0]) : LabelChar(key.Chars[0]);
        }
        return string.Join("  ", key.Chars.Select(LabelChar));
    }

    /// <summary>Umschalten: klein → einmal groß → dauerhaft groß → klein.</summary>
    private void CycleShift()
    {
        if (_capsLock) { _capsLock = false; _shift = false; }
        else if (_shift) { _shift = false; _capsLock = true; }
        else _shift = true;
        UpdateSuggestions();
    }

    private void SetLayer(string? id)
    {
        if (string.IsNullOrEmpty(id)) _layer = null;
        else
        {
            Layers ??= LayoutStore.LoadAll(null);
            _layer = Layers.FirstOrDefault(l => l.Id == id);
        }
        Changed?.Invoke();
    }

    private void TypeKey(LayoutKey def)
    {
        bool fromLayer = _layer != null;
        if (_shift && def.Shift != null) TypeString(def.Shift);
        else TypeChar(def.Chars[0]);
        // Sonderzeichen-Ebene gilt für ein Zeichen – dann wieder die Buchstaben.
        if (fromLayer) _layer = null;
    }

    /// <summary>Zeichen, wie es geschrieben wird (Groß-/Kleinschreibung nach Regeln).</summary>
    public string OutputChar(string c)
    {
        if (UpperCase && HasCapital(c))
            return c.ToUpperInvariant();
        return c;
    }

    /// <summary>Zeichen, wie es auf der Taste steht (fest, wechselt nicht mit der Großschreibung).</summary>
    public string LabelChar(string c) =>
        Settings.Keyboard.UpperCaseLabels && HasCapital(c) ? c.ToUpperInvariant() : c;

    /// <summary>Buchstaben mit eigenem Großbuchstaben – nicht ß und µ (dessen „Großbuchstabe“ wäre griechisch).</summary>
    private static bool HasCapital(string c) => c.Length == 1 && char.IsLetter(c[0]) && c != "ß" && c != "µ";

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
        if (WordsShown)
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
        var layout = ActiveLayout;
        for (int r = 0; r < layout.Rows.Count; r++)
        {
            int row = r;
            var lr = layout.Rows[r];
            items.Add(new ScanItem
            {
                Label = lr.Name, Color = lr.Color, Tag = new RowTag(row),
                ChildStepFactor = Settings.Tempo.KeyPercent / 100.0,
                Speak = lr.Name + ": " + string.Join(" ", lr.Keys.SelectMany(k => k.Chars).Take(12)),
                Children = () => KeyItems(layout, row),
            });
        }
        return items;
    }

    private double ListFactor => Settings.Tempo.ListPercent / 100.0;

    /// <summary>Band mit Wortvorschlägen: wie eingestellt – außer die Tastatur legt es selbst fest.</summary>
    public bool WordsShown => _layout.Words ?? Settings.Keyboard.WordPrediction;

    private IReadOnlyList<ScanItem> KeyItems(KeyboardLayout layout, int row)
    {
        var lr = layout.Rows[row];
        var list = new List<ScanItem>();
        for (int k = 0; k < lr.Keys.Count; k++)
        {
            int key = k;
            var def = lr.Keys[k];
            var tag = new KeyTag(row, key);
            if (CustomItem(def, lr.Color, tag, row, key, k.ToString()) is { } custom)
                list.Add(custom);
            else if (def.Action == KeyAction.Shift)
                list.Add(new ScanItem { Label = KeyCaption(def), Speak = def.Speak ?? "Umschalten", Color = lr.Color, Tag = tag, After = AfterAction.Root, Execute = CycleShift });
            else if (def.Action == KeyAction.Layer)
                list.Add(new ScanItem { Label = KeyCaption(def), Speak = def.Speak, Color = lr.Color, Tag = tag, After = AfterAction.Root, Execute = () => SetLayer(def.Layer) });
            else if (def.Command is { } cmd)
                list.Add(new ScanItem { Label = def.DisplayLabel, Speak = def.Speak, Badge = def.Number, Color = lr.Color, Tag = tag, Repeat = def.Repeat, After = AfterAction.Root, Execute = () => ExecCommand(cmd) });
            else if (def.Chars.Count == 1)
                list.Add(new ScanItem { Label = KeyCaption(def), Speak = _shift && def.Shift != null ? SpeakChar(def.Shift) : def.Speak ?? SpeakChar(def.Chars[0]), Badge = def.Number, Color = lr.Color, Tag = tag, After = AfterAction.Root, Execute = () => TypeKey(def) });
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

    /// <summary>Tasten eigener Tastaturen: Text, Tastenkürzel, Webseite, Gruppe, Klicken, Ausblenden.
    /// null = keine solche Taste (dann gelten die gewohnten Arten: Zeichen, Befehl, Umschalt, Ebene).</summary>
    private ScanItem? CustomItem(LayoutKey def, string rowColor, object tag, int row, int key, string path, bool stay = false)
    {
        string color = def.Color ?? rowColor;
        var after = stay ? AfterAction.Stay : AfterAction.Root;
        string label = def.Icon != null && string.IsNullOrEmpty(def.Label) && def.Text == null ? def.Icon : KeyCaption(def);
        if (def.IsGroup)
            return new ScanItem
            {
                Label = label, Speak = def.Speak ?? def.DisplayLabel, Badge = def.Number, Color = color, Tag = tag,
                ChildStepFactor = Settings.Tempo.KeyPercent / 100.0,
                Children = () => def.Group!.Select((g, i) =>
                {
                    var gt = new GroupKeyTag(row, key, path + "." + i, g);
                    return CustomItem(g, color, gt, row, key, gt.Path, stay: def.Stay) ?? PlainGroupItem(g, color, gt, def.Stay);
                }).ToList(),
            };
        if (def.Text != null)
            return new ScanItem { Label = label, Speak = def.Speak ?? def.Text, Badge = def.Number, Color = color, Tag = tag, After = after, Execute = () => TypeString(def.Text) };
        if (def.Hotkey != null && KeyChord.Parse(def.Hotkey) is { } chord)
            return new ScanItem { Label = label, Speak = def.Speak ?? def.DisplayLabel, Badge = def.Number, Color = color, Tag = tag, Repeat = def.Repeat, After = after, Execute = () => { _autoSpace = false; Hotkey?.Invoke(chord); } };
        if (def.Url != null)
            return new ScanItem { Label = label, Speak = def.Speak ?? def.DisplayLabel, Badge = def.Number, Color = color, Tag = tag, After = AfterAction.Close, Execute = () => { if (LayoutValidator.IsAllowedUrl(def.Url)) OpenUrl?.Invoke(def.Url); } };
        if (def.Action == KeyAction.Mouse)
            return new ScanItem { Label = label, Speak = def.Speak ?? "Klicken", Color = color, Tag = tag, Execute = () => { Nav.Close(); SwitchToMouseRequested?.Invoke(); } };
        if (def.Action == KeyAction.Hide)
            return new ScanItem { Label = label, Speak = def.Speak ?? "Ausblenden", Color = color, Tag = tag, Execute = () => { Nav.Close(); SleepRequested?.Invoke(); } };
        // Gewohnte Tastenarten in einer Gruppe
        return null;
    }

    /// <summary>Zeichen, Befehle, Umschalten und Ebenen innerhalb einer Gruppe.</summary>
    private ScanItem PlainGroupItem(LayoutKey g, string color, GroupKeyTag tag, bool stay)
    {
        var after = stay ? AfterAction.Stay : AfterAction.Root;
        string c = g.Color ?? color;
        if (g.Action == KeyAction.Shift) return new ScanItem { Label = KeyCaption(g), Speak = g.Speak ?? "Umschalten", Color = c, Tag = tag, After = AfterAction.Root, Execute = CycleShift };
        if (g.Action == KeyAction.Layer) return new ScanItem { Label = KeyCaption(g), Speak = g.Speak, Color = c, Tag = tag, After = AfterAction.Root, Execute = () => SetLayer(g.Layer) };
        if (g.Command is { } cmd) return new ScanItem { Label = g.DisplayLabel, Speak = g.Speak, Color = c, Tag = tag, Repeat = g.Repeat, After = after, Execute = () => ExecCommand(cmd) };
        if (g.Chars.Count == 1) return new ScanItem { Label = KeyCaption(g), Speak = g.Speak ?? SpeakChar(g.Chars[0]), Color = c, Tag = tag, After = after, Execute = () => TypeKey(g) };
        // mehrere Zeichen: jedes einzeln wählbar
        return new ScanItem
        {
            Label = g.DisplayLabel, Speak = g.Speak ?? string.Join(" ", g.Chars), Color = c, Tag = tag,
            ChildStepFactor = Settings.Keyboard.CharStepPercent / 100.0,
            Children = () => g.Chars.Select((ch, i) => new ScanItem
            {
                Label = ch, Speak = SpeakChar(ch), Color = c,
                Tag = new GroupKeyTag(tag.Row, tag.Key, tag.Path + "." + i, new LayoutKey { Chars = { ch } }),
                After = after, Execute = () => TypeChar(ch),
            }).ToList(),
        };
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
            MenuActionKind.Shift => new ScanItem { Label = m.Label, Speak = m.Speak, Tag = tag, After = AfterAction.Root, Execute = () => { _shift = !_shift && !_capsLock; _capsLock = false; UpdateSuggestions(); } },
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
        var correction = MaybeCorrect(s);
        _lastCorrection = null;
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
        _lastCorrection = correction;
        UpdateSuggestions();
    }

    /// <summary>
    /// Morse: Endet ein Wort (Leerzeichen, Satzzeichen, Enter) und ist es unbekannt, wird es durch das wahrscheinlich
    /// gemeinte ersetzt – bevor das Trennzeichen geschrieben wird.
    /// </summary>
    private Correction? MaybeCorrect(string separator)
    {
        if (!IsMorse || !Settings.Keyboard.Morse.AutoCorrect || PrivateField || _word.Length < 2 || separator.Length == 0
            || !(separator[0] == ' ' || ".,!?:;\n".Contains(separator[0])))
            return null;
        var original = _word.ToString();
        var fix = AutoCorrect.Morse(_predictor, original);
        if (fix == null || fix == original) return null;
        for (int i = 0; i < original.Length; i++) Command?.Invoke(KeyCommand.Backspace);
        _recent.Length = Math.Max(0, _recent.Length - original.Length);
        TypeText?.Invoke(fix);
        Remember(fix);
        _word.Clear().Append(fix);
        return new Correction(original, fix, separator.Length, _prev);
    }

    /// <summary>„Löschen“ direkt nach einer Autokorrektur: das ursprüngliche Wort zurück – und künftig nicht mehr ändern.</summary>
    private void RevertCorrection(Correction c)
    {
        _lastCorrection = null;
        _autoSpace = false;
        int n = c.Fixed.Length + c.SeparatorLength;
        for (int i = 0; i < n; i++) Command?.Invoke(KeyCommand.Backspace);
        _recent.Length = Math.Max(0, _recent.Length - n);
        TypeText?.Invoke(c.Original);
        Remember(c.Original);
        _word.Clear().Append(c.Original);
        _prev = c.PrevBefore;
        _sentenceStart = false;
        if (!PrivateField) _predictor.Learn(c.Original, c.PrevBefore);
        UpdateSuggestions();
    }

    private void ExecCommand(KeyCommand cmd)
    {
        if (cmd == KeyCommand.Backspace && _lastCorrection is { } last) { RevertCorrection(last); return; }
        var correction = cmd == KeyCommand.Enter ? MaybeCorrect("\n") : null;
        _lastCorrection = null;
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
                _lastCorrection = correction;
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
        _lastCorrection = null;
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
