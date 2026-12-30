namespace MouseScan.Core.Keyboard;

[Flags]
public enum KeyModifiers
{
    None = 0,
    Ctrl = 1,
    Shift = 2,
    Alt = 4,
    /// <summary>Windows-Taste bzw. ⌘ (Command) auf dem Mac.</summary>
    Meta = 8,
}

/// <summary>
/// Ein Tastenkürzel wie „Strg+C“, „Alt+F4“, „Win+D“ oder „F5“ – für Tasten eigener Tastaturen und für Controller.
/// <para>Zusatztasten (deutsch oder englisch): Strg/Ctrl, Umschalt/Shift, Alt/Option, Win/Cmd/Meta – und „Mod“:
/// unter Windows Strg, auf dem Mac ⌘. So funktioniert „Mod+C“ (Kopieren) auf beiden Systemen.</para>
/// <para>Haupttaste: ein Buchstabe oder eine Ziffer, F1–F24 oder ein Name aus <see cref="KeyNames"/>.</para>
/// </summary>
public sealed record KeyChord(KeyModifiers Modifiers, string Key, bool PrimaryModifier = false)
{
    /// <summary>Benannte Tasten (Schreibweise im Kürzel → einheitlicher Name).</summary>
    private static readonly Dictionary<string, string> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Enter"] = "Enter", ["Eingabe"] = "Enter", ["Return"] = "Enter",
        ["Tab"] = "Tab", ["Tabulator"] = "Tab",
        ["Esc"] = "Escape", ["Escape"] = "Escape",
        ["Space"] = "Space", ["Leertaste"] = "Space", ["Leer"] = "Space",
        ["Backspace"] = "Backspace", ["Rücktaste"] = "Backspace",
        ["Delete"] = "Delete", ["Del"] = "Delete", ["Entf"] = "Delete",
        ["Insert"] = "Insert", ["Einfg"] = "Insert",
        ["Home"] = "Home", ["Pos1"] = "Home",
        ["End"] = "End", ["Ende"] = "End",
        ["PageUp"] = "PageUp", ["BildAuf"] = "PageUp",
        ["PageDown"] = "PageDown", ["BildAb"] = "PageDown",
        ["Left"] = "Left", ["Links"] = "Left",
        ["Right"] = "Right", ["Rechts"] = "Right",
        ["Up"] = "Up", ["Hoch"] = "Up",
        ["Down"] = "Down", ["Runter"] = "Down",
        ["PrintScreen"] = "PrintScreen", ["Druck"] = "PrintScreen",
        ["VolumeUp"] = "VolumeUp", ["Lauter"] = "VolumeUp",
        ["VolumeDown"] = "VolumeDown", ["Leiser"] = "VolumeDown",
        ["Mute"] = "Mute", ["Stumm"] = "Mute",
        ["PlayPause"] = "PlayPause", ["Wiedergabe"] = "PlayPause",
        ["NextTrack"] = "NextTrack", ["Weiter"] = "NextTrack",
        ["PrevTrack"] = "PrevTrack", ["Zurück"] = "PrevTrack",
    };

    /// <summary>Alle einheitlichen Namen benannter Tasten.</summary>
    public static IReadOnlyCollection<string> KeyNames => Named.Values.Distinct().ToList();

    public static bool TryParse(string? text, out KeyChord chord, out string error)
    {
        chord = new KeyChord(KeyModifiers.None, "");
        error = "";
        if (string.IsNullOrWhiteSpace(text)) { error = "Das Tastenkürzel ist leer."; return false; }
        var parts = text.Split('+').Select(p => p.Trim()).ToList();
        // „Strg++“ = Strg und Plus
        if (text.EndsWith("++", StringComparison.Ordinal)) { parts.RemoveAll(p => p.Length == 0); parts.Add("+"); }
        var mods = KeyModifiers.None;
        bool primary = false;
        for (int i = 0; i < parts.Count - 1; i++)
        {
            switch (parts[i].ToLowerInvariant())
            {
                case "strg": case "ctrl": case "control": mods |= KeyModifiers.Ctrl; break;
                case "umschalt": case "shift": case "⇧": mods |= KeyModifiers.Shift; break;
                case "alt": case "option": case "opt": case "⌥": mods |= KeyModifiers.Alt; break;
                case "win": case "windows": case "cmd": case "command": case "meta": case "⌘": mods |= KeyModifiers.Meta; break;
                case "mod": primary = true; break;
                default: error = $"„{parts[i]}“ ist keine Zusatztaste (Strg, Umschalt, Alt, Win, Mod)."; return false;
            }
        }
        string key = parts[^1];
        if (key.Length == 0) { error = "Nach dem „+“ fehlt die Taste."; return false; }
        string? canon = null;
        if (Named.TryGetValue(key, out var n)) canon = n;
        else if (key.Length == 1 && !char.IsWhiteSpace(key[0])) canon = char.IsLetter(key[0]) ? key.ToUpperInvariant() : key;
        else if (key.Length is 2 or 3 && (key[0] is 'F' or 'f') && int.TryParse(key[1..], out int f) && f is >= 1 and <= 24) canon = "F" + f;
        if (canon == null) { error = $"„{key}“ ist keine bekannte Taste."; return false; }
        chord = new KeyChord(mods, canon, primary);
        return true;
    }

    public static KeyChord? Parse(string? text) => TryParse(text, out var c, out _) ? c : null;

    /// <summary>Die Zusatztasten für dieses System (löst „Mod“ auf: Mac ⌘, sonst Strg).</summary>
    public KeyModifiers ModifiersFor(bool mac) =>
        Modifiers | (PrimaryModifier ? (mac ? KeyModifiers.Meta : KeyModifiers.Ctrl) : KeyModifiers.None);

    public override string ToString()
    {
        var p = new List<string>();
        if (PrimaryModifier) p.Add("Mod");
        if (Modifiers.HasFlag(KeyModifiers.Ctrl)) p.Add("Strg");
        if (Modifiers.HasFlag(KeyModifiers.Shift)) p.Add("Umschalt");
        if (Modifiers.HasFlag(KeyModifiers.Alt)) p.Add("Alt");
        if (Modifiers.HasFlag(KeyModifiers.Meta)) p.Add("Win");
        p.Add(Key);
        return string.Join("+", p);
    }
}
