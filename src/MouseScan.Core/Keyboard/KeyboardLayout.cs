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
    public List<LayoutRow> Rows { get; set; } = new();
}

public sealed class LayoutRow
{
    /// <summary>Anzeigename, z. B. „Grün“. Wird auch vorgelesen.</summary>
    public string Name { get; set; } = "";
    /// <summary>Farbe als Hex, z. B. „#2E9E44“.</summary>
    public string Color { get; set; } = "#888888";
    public List<LayoutKey> Keys { get; set; } = new();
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

    public string DisplayLabel => !string.IsNullOrEmpty(Label) ? Label : string.Concat(Chars);
}

public static class LayoutStore
{
    public static readonly string[] BuiltInIds = { "wortampel-abc", "wortampel-haeufigkeit" };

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
}

