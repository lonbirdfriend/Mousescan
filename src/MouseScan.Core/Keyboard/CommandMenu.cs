namespace MouseScan.Core.Keyboard;

public enum MenuActionKind { Text, Command, Shift, SubMenu, SwitchToMouse, Sleep }

public sealed record MenuItem(
    string Label,
    string Speak,
    MenuActionKind Kind,
    string? Text = null,
    KeyCommand Command = KeyCommand.Backspace,
    bool Repeat = false,
    IReadOnlyList<MenuItem>? Children = null,
    int RepeatLimit = MouseScan.Core.Scanning.ScanNavigator.MaxRepeats);

/// <summary>
/// „Feld 0“: die Befehle der Wortampel – bewusst kurz gehalten und nach Häufigkeit geordnet:
/// Leerzeichen (nach jedem Wort) · Löschen · Enter · Groß · Zahlen · Zeichen · Klicken · Mehr.
/// Satzzeichen stehen als eigene Taste in der Wortampel.
/// </summary>
public static class CommandMenu
{
    private static MenuItem T(string s, string? speak = null) => new(s, speak ?? s, MenuActionKind.Text, s);

    public static readonly IReadOnlyList<MenuItem> Digits = new List<MenuItem>
    {
        T("1"), T("2"), T("3"), T("4"), T("5"), T("6"), T("7"), T("8"), T("9"), T("0"),
    };

    public static readonly IReadOnlyList<MenuItem> Symbols = new List<MenuItem>
    {
        T("?", "Fragezeichen"), T("!", "Ausrufezeichen"), T("@", "at"), T(":", "Doppelpunkt"), T("/", "Schrägstrich"), T("_", "Unterstrich"), T("€", "Euro"),
        T("(", "Klammer auf"), T(")", "Klammer zu"), T("\"", "Anführungszeichen"), T("+", "plus"), T("=", "gleich"),
        T("%", "Prozent"), T("&", "und-Zeichen"), T("#", "Raute"), T("*", "Stern"),
    };

    public static readonly IReadOnlyList<MenuItem> More = new List<MenuItem>
    {
        new("◀ links", "links", MenuActionKind.Command, Command: KeyCommand.Left, Repeat: true),
        new("▶ rechts", "rechts", MenuActionKind.Command, Command: KeyCommand.Right, Repeat: true),
        new("⌫ Wort", "Wort löschen", MenuActionKind.Command, Command: KeyCommand.DeleteWord, Repeat: true, RepeatLimit: 5),
        new("↶ Rückgängig", "rückgängig", MenuActionKind.Command, Command: KeyCommand.Undo),
        new("⇥ Nächstes Feld", "nächstes Feld", MenuActionKind.Command, Command: KeyCommand.Tab),
        new("Ausblenden", "ausblenden", MenuActionKind.Sleep),
    };

    public static readonly IReadOnlyList<MenuItem> Items = new List<MenuItem>
    {
        new("␣ Leerzeichen", "Leerzeichen", MenuActionKind.Text, " "),
        new("⌫ Löschen", "löschen", MenuActionKind.Command, Command: KeyCommand.Backspace, Repeat: true),
        new("⏎ Enter", "Enter", MenuActionKind.Command, Command: KeyCommand.Enter),
        new("⇧ Groß", "groß", MenuActionKind.Shift),
        new("123 Zahlen", "Zahlen", MenuActionKind.SubMenu, Children: Digits),
        new("@ Zeichen", "Sonderzeichen", MenuActionKind.SubMenu, Children: Symbols),
        new("🖱 Klicken", "Klicken", MenuActionKind.SwitchToMouse),
        new("Mehr …", "mehr", MenuActionKind.SubMenu, Children: More),
    };
}
