using System.Reflection;
using System.Text.Json;
using MouseScan.Core.Settings;

namespace MouseScan.Core.Keyboard;

public enum KeyCommand { Backspace, Enter, Left, Right, Up, Down, Tab, Escape, DeleteWord, Home, End, Undo, SelectAll, Copy, Paste }

/// <summary>Ein Tastatur-Layout (z. B. die Wortampel). Wird aus JSON geladen und ist frei anpassbar.</summary>
public sealed class KeyboardLayout
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>Zusatzebene (z. B. Sonderzeichen der QWERTZ-Tastatur): nicht einzeln wählbar, nur über eine Taste.</summary>
    public bool IsLayer { get; set; }
    /// <summary>Beschriftung folgt Groß-/Kleinschreibung (wie am Handy) statt der Einstellung „immer groß“.</summary>
    public bool CaseLabels { get; set; }
    /// <summary>Tasten mit eigener Breite und versetzte Reihen – wie eine Computertastatur.</summary>
    public bool KeyboardShape => Rows.Any(r => r.Indent > 0 || r.Keys.Any(k => Math.Abs(k.Width - 1) > 0.01));
    public List<LayoutRow> Rows { get; set; } = new();
}

public sealed class LayoutRow
{
    /// <summary>Anzeigename, z. B. „Grün“. Wird auch vorgelesen.</summary>
    public string Name { get; set; } = "";
    /// <summary>Farbe als Hex, z. B. „#2E9E44“.</summary>
    public string Color { get; set; } = "#888888";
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

    public string DisplayLabel => !string.IsNullOrEmpty(Label) ? Label : string.Concat(Chars);
}

public static class LayoutStore
{
    public const string Wortampel = "wortampel-abc", Qwertz = "qwertz", QwertzSymbols = "qwertz-zeichen";
    public static readonly string[] BuiltInIds = { Wortampel, Qwertz, QwertzSymbols };

    public static List<KeyboardLayout> LoadAll(string? userDir)
    {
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
            foreach (var f in Directory.GetFiles(userDir, "*.json"))
            {
                try
                {
                    var l = JsonSerializer.Deserialize<KeyboardLayout>(File.ReadAllText(f), AppSettings.JsonOptions);
                    if (l == null || l.Rows.Count == 0) continue;
                    if (string.IsNullOrEmpty(l.Id)) l.Id = Path.GetFileNameWithoutExtension(f);
                    list.RemoveAll(x => x.Id == l.Id);
                    list.Add(l);
                }
                catch { /* fehlerhafte Nutzer-Layouts überspringen */ }
            }
        }
        return list;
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

