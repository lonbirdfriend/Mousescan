using System.Reflection;
using System.Text.Json;
using MouseScan.Core.Settings;

namespace MouseScan.Core.Keyboard;

public enum KeyCommand { Backspace, Enter, Left, Right, Up, Down, Tab, Escape, DeleteWord, Home, End, Undo, SelectAll, Copy, Paste }

/// <summary>
/// Eine Tastatur (z. B. die Wortampel). Wird aus JSON geladen und ist frei anpassbar – eigene Tastaturen liegen als
/// Datei im Ordner „layouts“ (Beschreibung des Formats: docs/ERWEITERN.md, Schema: docs/schema/tastatur.schema.json).
/// </summary>
public sealed class KeyboardLayout
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>Wer die Tastatur gemacht hat (wird in den Einstellungen gezeigt).</summary>
    public string? Author { get; set; }
    public string? Version { get; set; }
    /// <summary>Aussehen der ganzen Tastatur. Die Markierung sieht immer gleich aus – sie muss überall gut sichtbar sein.</summary>
    public KeyboardStyle? Style { get; set; }
    /// <summary>Band mit Wortvorschlägen zeigen (null = wie in den Einstellungen).</summary>
    public bool? Words { get; set; }
    /// <summary>Ordner der Datei – Bilder werden relativ dazu gesucht. Wird beim Laden gesetzt.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string? BaseDir { get; set; }
    /// <summary>Datei, aus der die Tastatur stammt (null = eingebaut).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string? SourceFile { get; set; }
    /// <summary>Zusatzebene (z. B. Sonderzeichen der QWERTZ-Tastatur): nicht einzeln wählbar, nur über eine Taste.</summary>
    public bool IsLayer { get; set; }
    /// <summary>Beschriftung folgt Groß-/Kleinschreibung (wie am Handy) statt der Einstellung „immer groß“.</summary>
    public bool CaseLabels { get; set; }
    /// <summary>Tasten mit eigener Breite und versetzte Reihen – wie eine Computertastatur.</summary>
    public bool KeyboardShape => Rows.Any(r => r.Indent > 0 || r.Keys.Any(k => Math.Abs(k.Width - 1) > 0.01));
    public List<LayoutRow> Rows { get; set; } = new();
}

/// <summary>Aussehen einer eigenen Tastatur. Alles ist freiwillig; was fehlt, kommt aus dem gewählten Farbschema.</summary>
public sealed class KeyboardStyle
{
    /// <summary>Hintergrund der Tasten (z. B. „#1E293B“).</summary>
    public string? Key { get; set; }
    /// <summary>Schriftfarbe der Tasten.</summary>
    public string? Text { get; set; }
    /// <summary>Schriftart (z. B. „Segoe UI“, „Comic Sans MS“). Fehlt sie auf dem Rechner, gilt die normale Schrift.</summary>
    public string? Font { get; set; }
    /// <summary>Rundung der Tastenecken in Pixeln (0 = eckig).</summary>
    public double? Corner { get; set; }
    /// <summary>Abstand zwischen den Tasten in Pixeln.</summary>
    public double? Gap { get; set; }
    /// <summary>Links vor jeder Reihe das farbige Licht mit Form (wie bei der Wortampel).</summary>
    public bool? Lights { get; set; }
    /// <summary>Farbstreifen oben auf jeder Taste in der Farbe der Reihe.</summary>
    public bool? Stripes { get; set; }
    /// <summary>Schriftgröße als Anteil der normalen (1 = normal, 1,3 = größer).</summary>
    public double? TextScale { get; set; }
}

public sealed class LayoutRow
{
    /// <summary>Anzeigename, z. B. „Grün“. Wird auch vorgelesen.</summary>
    public string Name { get; set; } = "";
    /// <summary>Farbe als Hex, z. B. „#2E9E44“.</summary>
    public string Color { get; set; } = "#888888";
    /// <summary>Zeichen im Licht vor der Reihe (z. B. „★“ oder „😊“); leer = Form nach Reihennummer.</summary>
    public string? Symbol { get; set; }
    /// <summary>Höhe der Reihe im Verhältnis zu den anderen (1 = normal).</summary>
    public double Height { get; set; } = 1;
    /// <summary>Hintergrund der Tasten dieser Reihe (sonst wie <see cref="KeyboardStyle.Key"/>).</summary>
    public string? KeyColor { get; set; }
    /// <summary>Schriftfarbe der Tasten dieser Reihe.</summary>
    public string? TextColor { get; set; }
    /// <summary>Einrückung links in Tastenbreiten (versetzte Reihen wie auf der Computertastatur).</summary>
    public double Indent { get; set; }
    public List<LayoutKey> Keys { get; set; } = new();
    public double Units => Indent + Keys.Sum(k => k.Width);
}

/// <summary>Besondere Tasten.</summary>
public enum KeyAction
{
    None,
    /// <summary>Umschalten: einmal groß → dauerhaft groß → klein.</summary>
    Shift,
    /// <summary>Auf eine andere Ebene wechseln (<see cref="LayoutKey.Layer"/>; leer = zurück).</summary>
    Layer,
    /// <summary>Zum Klicken wechseln.</summary>
    Mouse,
    /// <summary>Mouse Scan ausblenden (ein Druck blendet wieder ein).</summary>
    Hide,
}

public sealed class LayoutKey
{
    /// <summary>Nummer der Taste wie in der Wortampel („1“, „2“ …).</summary>
    public string Number { get; set; } = "";
    /// <summary>Beschriftung; leer = Zeichen werden angezeigt.</summary>
    public string Label { get; set; } = "";
    /// <summary>Zeichen dieser Taste in Scan-Reihenfolge.</summary>
    public List<string> Chars { get; set; } = new();
    /// <summary>Alternativ: ein Befehl statt Zeichen.</summary>
    public KeyCommand? Command { get; set; }
    /// <summary>Befehl wiederholen, solange der Taster gehalten wird.</summary>
    public bool Repeat { get; set; }
    public string? Speak { get; set; }
    /// <summary>Zeichen mit Umschalt (z. B. „!“ auf der „1“). Buchstaben brauchen das nicht.</summary>
    public string? Shift { get; set; }
    public KeyAction Action { get; set; }
    /// <summary>Ziel-Ebene einer <see cref="KeyAction.Layer"/>-Taste.</summary>
    public string? Layer { get; set; }
    /// <summary>Breite in Tastenbreiten (Leertaste, Enter …).</summary>
    public double Width { get; set; } = 1;

    // ---- Erweiterungen für eigene Tastaturen

    /// <summary>Text, der genau so geschrieben wird (Wörter, ganze Sätze, Emojis).</summary>
    public string? Text { get; set; }
    /// <summary>Tastenkürzel, z. B. „Strg+C“, „Alt+F4“, „Win+D“, „F5“ (Schreibweise: <see cref="KeyChord"/>).</summary>
    public string? Hotkey { get; set; }
    /// <summary>Webseite oder E-Mail öffnen (nur http, https, mailto).</summary>
    public string? Url { get; set; }
    /// <summary>Weitere Tasten, die nach der Wahl dieser Taste laufen – beliebig tief verschachtelt.</summary>
    public List<LayoutKey>? Group { get; set; }
    /// <summary>Nach einer Wahl in der Gruppe bleibt sie offen (z. B. mehrere Ziffern hintereinander).</summary>
    public bool Stay { get; set; }
    /// <summary>Großes Symbol über der Beschriftung (Emoji oder Zeichen, z. B. „☕“).</summary>
    public string? Icon { get; set; }
    /// <summary>Bild auf der Taste (PNG/JPG, Pfad relativ zur Tastatur-Datei).</summary>
    public string? Image { get; set; }
    /// <summary>Kleine zweite Zeile unter der Beschriftung.</summary>
    public string? Hint { get; set; }
    /// <summary>Hintergrund dieser Taste (Hex).</summary>
    public string? Color { get; set; }
    /// <summary>Schriftfarbe dieser Taste (Hex).</summary>
    public string? TextColor { get; set; }

    public bool IsGroup => Group is { Count: > 0 };

    public string DisplayLabel => !string.IsNullOrEmpty(Label) ? Label
        : Text != null ? Text
        : Hotkey != null ? Hotkey
        : string.Concat(Chars);
}

public static class LayoutStore
{
    public const string Wortampel = "wortampel-abc", Qwertz = "qwertz", QwertzSymbols = "qwertz-zeichen";
    public static readonly string[] BuiltInIds = { Wortampel, Qwertz, QwertzSymbols };

    public static List<KeyboardLayout> LoadAll(string? userDir) => LoadAll(userDir, out _);

    /// <summary>Eingebaute und eigene Tastaturen laden. Fehler in eigenen Dateien landen in <paramref name="problems"/>
    /// (die Datei wird dann übersprungen bzw. bei Warnungen trotzdem genommen).</summary>
    public static List<KeyboardLayout> LoadAll(string? userDir, out List<LayoutProblem> problems)
    {
        problems = new List<LayoutProblem>();
        var list = new List<KeyboardLayout>();
        var asm = typeof(LayoutStore).Assembly;
        foreach (var id in BuiltInIds)
        {
            using var s = asm.GetManifestResourceStream(id + ".json");
            if (s == null) continue;
            var l = JsonSerializer.Deserialize<KeyboardLayout>(s, AppSettings.JsonOptions);
            if (l != null && l.Rows.Count > 0) list.Add(l);
        }
        if (userDir != null && Directory.Exists(userDir))
        {
            foreach (var f in Directory.GetFiles(userDir, "*.json").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                var (l, found) = LoadFile(f);
                problems.AddRange(found);
                if (l == null || found.Any(p => p.Error)) continue;
                list.RemoveAll(x => x.Id == l.Id);
                list.Add(l);
            }
            // Ebenen-Verweise erst prüfen, wenn alle Tastaturen bekannt sind.
            foreach (var l in list.Where(x => x.SourceFile != null))
                problems.AddRange(LayoutValidator.CheckLayers(l, list));
        }
        return list;
    }

    /// <summary>Eine Tastatur-Datei lesen und prüfen.</summary>
    public static (KeyboardLayout? Layout, List<LayoutProblem> Problems) LoadFile(string file)
    {
        string name = Path.GetFileName(file);
        try
        {
            var l = JsonSerializer.Deserialize<KeyboardLayout>(File.ReadAllText(file), AppSettings.JsonOptions);
            if (l == null) return (null, new() { LayoutProblem.Err(name, "", "Die Datei ist leer.") });
            if (string.IsNullOrEmpty(l.Id)) l.Id = Path.GetFileNameWithoutExtension(file);
            if (string.IsNullOrWhiteSpace(l.Name)) l.Name = l.Id;
            l.BaseDir = Path.GetDirectoryName(Path.GetFullPath(file));
            l.SourceFile = file;
            return (l, LayoutValidator.Check(l, name));
        }
        catch (JsonException ex)
        {
            string where = ex.LineNumber is { } line ? $"Zeile {line + 1}" : "";
            return (null, new() { LayoutProblem.Err(name, where, "Kein gültiges JSON: " + FirstSentence(ex.Message)) });
        }
        catch (Exception ex)
        {
            return (null, new() { LayoutProblem.Err(name, "", "Konnte nicht gelesen werden: " + ex.Message) });
        }
    }

    private static string FirstSentence(string s)
    {
        int i = s.IndexOf(" Path:", StringComparison.Ordinal);
        return (i > 0 ? s[..i] : s).Trim();
    }

    public static KeyboardLayout Pick(IReadOnlyList<KeyboardLayout> all, string id) =>
        all.FirstOrDefault(l => l.Id == id) ?? all[0];

    /// <summary>Das Layout für die eingestellte Tastaturart. QWERTZ hat ein festes Layout; die Wortampel nimmt das
    /// gewählte (auch eigene Layouts). Die Morse-Tastatur braucht keins – sie bekommt das der Wortampel.</summary>
    public static KeyboardLayout For(IReadOnlyList<KeyboardLayout> all, KeyboardSettings k) =>
        k.Kind == KeyboardKind.Qwertz ? Pick(all, Qwertz)
        : Pick(WortampelLayouts(all), k.LayoutId == Qwertz ? Wortampel : k.LayoutId);

    /// <summary>Alle Layouts außer QWERTZ – zur Auswahl bei der Wortampel.</summary>
    public static IReadOnlyList<KeyboardLayout> WortampelLayouts(IReadOnlyList<KeyboardLayout> all)
    {
        var list = all.Where(l => l.Id != Qwertz && !l.IsLayer).ToList();
        return list.Count > 0 ? list : all;
    }
}

