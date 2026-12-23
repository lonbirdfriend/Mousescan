namespace MouseScan.Core.Keyboard;

/// <summary>Ein Fehler oder Hinweis in einer Tastatur-Datei – so formuliert, dass man ihn ohne Programmierkenntnisse findet.</summary>
public sealed record LayoutProblem(bool Error, string File, string Where, string Message)
{
    public static LayoutProblem Err(string file, string where, string msg) => new(true, file, where, msg);
    public static LayoutProblem Warn(string file, string where, string msg) => new(false, file, where, msg);

    public override string ToString() =>
        $"{(Error ? "Fehler" : "Hinweis")} in {File}{(Where.Length > 0 ? ", " + Where : "")}: {Message}";
}

/// <summary>Prüft eigene Tastaturen, bevor sie benutzt werden. Fehler: Die Tastatur wird nicht geladen. Hinweise: Sie
/// funktioniert, ist aber vermutlich nicht so gemeint (z. B. sehr viele Tasten in einer Reihe = lange Wartezeit).</summary>
public static class LayoutValidator
{
    /// <summary>So viele Felder laufen höchstens bequem durch – mehr heißt lange warten.</summary>
    public const int ComfortableItems = 12;
    public const int MaxDepth = 6;
    private static readonly string[] ImageExt = { ".png", ".jpg", ".jpeg", ".bmp", ".gif" };

    public static List<LayoutProblem> Check(KeyboardLayout l, string file)
    {
        var p = new List<LayoutProblem>();
        void Err(string w, string m) => p.Add(LayoutProblem.Err(file, w, m));
        void Warn(string w, string m) => p.Add(LayoutProblem.Warn(file, w, m));

        if (l.Rows.Count == 0) { Err("", "Die Tastatur hat keine Reihen („rows“)."); return p; }
        if (l.SourceFile != null && LayoutStore.BuiltInIds.Contains(l.Id))
            Warn("", $"Die Kennung „{l.Id}“ gehört zu einer eingebauten Tastatur – sie wird durch diese Datei ersetzt.");
        if (l.Rows.Count > ComfortableItems)
            Warn("", $"{l.Rows.Count} Reihen – bis die letzte leuchtet, dauert es lange. Besser höchstens {ComfortableItems}.");
        if (l.Style is { } st)
        {
            CheckColor(st.Key, "Stil", "key", Err);
            CheckColor(st.Text, "Stil", "text", Err);
            if (st.Corner is < 0 or > 60) Err("Stil", "„corner“ muss zwischen 0 und 60 liegen.");
            if (st.Gap is < 0 or > 30) Err("Stil", "„gap“ muss zwischen 0 und 30 liegen.");
            if (st.TextScale is < 0.4 or > 3) Err("Stil", "„textScale“ muss zwischen 0,4 und 3 liegen.");
        }

        for (int r = 0; r < l.Rows.Count; r++)
        {
            var row = l.Rows[r];
            string rw = $"Reihe {r + 1}" + (row.Name.Length > 0 ? $" („{row.Name}“)" : "");
            if (row.Keys.Count == 0) Err(rw, "Die Reihe hat keine Tasten („keys“).");
            if (row.Keys.Count > ComfortableItems) Warn(rw, $"{row.Keys.Count} Tasten in einer Reihe – lange Wartezeit. Besser Gruppen („group“) bilden.");
            CheckColor(row.Color, rw, "color", Err);
            CheckColor(row.KeyColor, rw, "keyColor", Err);
            CheckColor(row.TextColor, rw, "textColor", Err);
            if (row.Height is <= 0 or > 10) Err(rw, "„height“ muss größer als 0 und höchstens 10 sein.");
            if (row.Indent is < 0 or > 10) Err(rw, "„indent“ muss zwischen 0 und 10 liegen.");
            for (int k = 0; k < row.Keys.Count; k++)
                CheckKey(l, row.Keys[k], $"{rw}, Taste {k + 1}", 1, Err, Warn);
        }
        return p;
    }

    /// <summary>Verweise auf andere Ebenen („layer“) – braucht die Liste aller Tastaturen.</summary>
    public static IEnumerable<LayoutProblem> CheckLayers(KeyboardLayout l, IReadOnlyList<KeyboardLayout> all)
    {
        string file = Path.GetFileName(l.SourceFile ?? l.Id);
        foreach (var (key, where) in AllKeys(l))
            if (key.Action == KeyAction.Layer && !string.IsNullOrEmpty(key.Layer) && all.All(x => x.Id != key.Layer))
                yield return LayoutProblem.Warn(file, where, $"Die Ebene „{key.Layer}“ gibt es nicht – die Taste bewirkt nichts.");
    }

    private static IEnumerable<(LayoutKey Key, string Where)> AllKeys(KeyboardLayout l)
    {
        IEnumerable<(LayoutKey, string)> Walk(LayoutKey k, string w)
        {
            yield return (k, w);
            if (k.Group != null)
                for (int i = 0; i < k.Group.Count; i++)
                    foreach (var x in Walk(k.Group[i], $"{w} › {i + 1}")) yield return x;
        }
        for (int r = 0; r < l.Rows.Count; r++)
            for (int k = 0; k < l.Rows[r].Keys.Count; k++)
                foreach (var x in Walk(l.Rows[r].Keys[k], $"Reihe {r + 1}, Taste {k + 1}")) yield return x;
    }

    private static void CheckKey(KeyboardLayout l, LayoutKey key, string w, int depth, Action<string, string> err, Action<string, string> warn)
    {
        if (!string.IsNullOrEmpty(key.Label)) w += $" („{key.Label}“)";
        else if (key.Text != null) w += $" („{Short(key.Text)}“)";

        int what = (key.Chars.Count > 0 ? 1 : 0) + (key.Text != null ? 1 : 0) + (key.Hotkey != null ? 1 : 0)
                   + (key.Command != null ? 1 : 0) + (key.Url != null ? 1 : 0) + (key.IsGroup ? 1 : 0)
                   + (key.Action != KeyAction.None ? 1 : 0);
        if (what == 0) err(w, "Die Taste tut nichts – es fehlt „chars“, „text“, „hotkey“, „command“, „url“, „group“ oder „action“.");
        if (what > 1) err(w, "Die Taste hat mehrere Aufgaben auf einmal – bitte nur eine von „chars“, „text“, „hotkey“, „command“, „url“, „group“, „action“.");
        if (key.Text != null && key.Text.Length == 0) err(w, "„text“ ist leer.");
        if (key.Hotkey != null && !KeyChord.TryParse(key.Hotkey, out _, out var he)) err(w, he);
        if (key.Url != null && !IsAllowedUrl(key.Url))
            err(w, $"„{key.Url}“ – nur Adressen mit http://, https:// oder mailto: sind erlaubt.");
        if (key.Width is <= 0 or > 20) err(w, "„width“ muss größer als 0 und höchstens 20 sein.");
        CheckColor(key.Color, w, "color", err);
        CheckColor(key.TextColor, w, "textColor", err);
        if (key.Action == KeyAction.Layer && key.Group != null) err(w, "Eine Ebenen-Taste kann keine Gruppe haben.");
        if (key.Image != null)
        {
            string ext = Path.GetExtension(key.Image).ToLowerInvariant();
            if (!ImageExt.Contains(ext)) err(w, $"Bild „{key.Image}“: nur PNG, JPG, BMP oder GIF.");
            else if (l.BaseDir != null && !File.Exists(ResolveImage(l, key.Image)))
                warn(w, $"Das Bild „{key.Image}“ wurde nicht gefunden (gesucht neben der Tastatur-Datei).");
        }
        if (key.Stay && !key.IsGroup) warn(w, "„stay“ wirkt nur bei Tasten mit „group“.");
        if (key.Group != null)
        {
            if (depth >= MaxDepth) { err(w, $"Gruppen sind höchstens {MaxDepth} Ebenen tief möglich."); return; }
            if (key.Group.Count == 0) err(w, "Die Gruppe ist leer.");
            if (key.Group.Count > ComfortableItems) warn(w, $"{key.Group.Count} Tasten in der Gruppe – lange Wartezeit.");
            for (int i = 0; i < key.Group.Count; i++)
                CheckKey(l, key.Group[i], $"{w} › {i + 1}", depth + 1, err, warn);
        }
    }

    public static bool IsAllowedUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" or "mailto";

    /// <summary>Bildpfad: relativ zur Tastatur-Datei oder absolut.</summary>
    public static string ResolveImage(KeyboardLayout l, string image) =>
        Path.IsPathRooted(image) || l.BaseDir == null ? image : Path.GetFullPath(Path.Combine(l.BaseDir, image));

    private static void CheckColor(string? c, string w, string field, Action<string, string> err)
    {
        if (c != null && !IsColor(c)) err(w, $"„{field}“: „{c}“ ist keine Farbe (Schreibweise #RRGGBB, z. B. #2E9E44).");
    }

    /// <summary>#RGB, #RRGGBB oder #AARRGGBB.</summary>
    public static bool IsColor(string c) =>
        c.Length is 4 or 7 or 9 && c[0] == '#'
        && c.Skip(1).All(ch => Uri.IsHexDigit(ch));

    private static string Short(string s) => s.Length > 20 ? s[..18] + "…" : s;
}
