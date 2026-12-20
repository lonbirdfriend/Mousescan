namespace MouseScan.Core.Mouse;

/// <summary>
/// Ein Eintrag, den man in ein Menü aufnehmen kann – mit einer Beschreibung in einfachen Worten, damit bei der
/// Auswahl klar ist, was er tut.
/// </summary>
/// <param name="Click">Der Eintrag startet den Linien-Scan und klickt dann auf diese Art.</param>
/// <param name="System">Der Eintrag löst eine Tastenkombination aus.</param>
/// <param name="Repeat">Lässt sich direkt mehrmals hintereinander auslösen (Lauter, Größer …).</param>
public sealed record MenuEntry(string Id, string Label, string Speak, string Description,
    ClickKind? Click = null, SystemAction? System = null, bool Repeat = false);

/// <summary>
/// Alles, was sich in die Menüs des Klick-Modus aufnehmen lässt. Die Menüs selbst (welche Einträge, welche
/// Reihenfolge) stehen in den Einstellungen – so stellt sich jede Person ihr eigenes Mouse Scan zusammen.
/// </summary>
public static class MenuCatalog
{
    public const string Setup = "setup";
    public const string Sounds = "sounds";

    /// <summary>Für die Hauptauswahl und „Mehr …“.</summary>
    public static readonly IReadOnlyList<MenuEntry> Actions = new MenuEntry[]
    {
        new("scroll", "⇕ Scrollen", "scrollen", "Seite hoch und runter bewegen – zum Lesen"),
        new("keyboard", "Schreiben", "schreiben", "die Bildschirmtastatur öffnen"),
        new("back", "← Seite zurück", "eine Seite zurück", "im Internet eine Seite zurück", System: SystemAction.Back),
        new("double", "Doppelklick", "Doppelklick", "mit den Linien zielen, dann doppelt klicken – öffnet Dateien und Ordner", Click: ClickKind.Double),
        new("right", "Rechtsklick", "Rechtsklick", "mit den Linien zielen, dann rechts klicken – öffnet das Kontextmenü", Click: ClickKind.Right),
        new("drag", "Ziehen", "ziehen", "etwas verschieben: erst den Start wählen, dann das Ziel", Click: ClickKind.Drag),
        new("hover", "Zeigen", "zeigen", "den Mauszeiger an eine Stelle setzen, ohne zu klicken", Click: ClickKind.Hover),
        new("middle", "Mittelklick", "Mittelklick", "mit der mittleren Maustaste klicken – öffnet einen Link in einem neuen Tab", Click: ClickKind.Middle),
        new("windows", "Fenster wechseln", "Fenster wechseln", "ein anderes offenes Fenster nach vorn holen"),
        new("programs", "Programme", "Programm starten", "ein Programm starten"),
        new("esc", "Esc", "Escape", "schließt Menüs und Hinweise, beendet das Vollbild", System: SystemAction.Escape),
        new("close", "Fenster schließen", "Fenster schließen", "das Fenster im Vordergrund schließen", System: SystemAction.CloseWindow),
        new("sleep", "Ausblenden", "ausblenden", "Mouse Scan ausblenden, z. B. beim Film – der nächste Druck blendet wieder ein"),
        new(Setup, "⚙ Einrichten", "einrichten", "Tempo, Menüs und Bedienung mit dem Taster einstellen"),

        new("forward", "→ Seite vor", "eine Seite vor", "im Internet eine Seite vor", System: SystemAction.Forward),
        new("reload", "↻ Neu laden", "neu laden", "die Seite neu laden", System: SystemAction.Reload),
        new("newtab", "Neuer Tab", "neuer Tab", "im Browser einen neuen Tab öffnen", System: SystemAction.NewTab),
        new("nexttab", "Nächster Tab", "nächster Tab", "im Browser zum nächsten Tab wechseln", System: SystemAction.NextTab, Repeat: true),
        new("closetab", "Tab schließen", "Tab schließen", "den Tab im Browser schließen", System: SystemAction.CloseTab),
        new("fullscreen", "⛶ Vollbild", "Vollbild", "das Fenster im Vollbild zeigen und wieder zurück", System: SystemAction.Fullscreen),
        new("playpause", "⏯ Wiedergabe", "Wiedergabe oder Pause", "Musik oder Video anhalten und fortsetzen", System: SystemAction.PlayPause),
        new("volup", "🔊 Lauter", "lauter", "den Ton lauter stellen", System: SystemAction.VolumeUp, Repeat: true),
        new("voldown", "🔉 Leiser", "leiser", "den Ton leiser stellen", System: SystemAction.VolumeDown, Repeat: true),
        new("mute", "🔇 Lautsprecher aus/an", "Lautsprecher aus oder an", "den Computer stumm schalten und wieder laut", System: SystemAction.Mute),
        new(Sounds, "♪ Töne an/aus", "Töne ein oder aus", "die kurzen Töne von Mouse Scan bei jedem Schritt und jeder Auswahl ein- oder ausschalten"),
        new("zoomin", "Größer", "größer", "Seite und Schrift vergrößern", System: SystemAction.ZoomIn, Repeat: true),
        new("zoomout", "Kleiner", "kleiner", "Seite und Schrift verkleinern", System: SystemAction.ZoomOut, Repeat: true),
        new("enter", "↵ Enter", "Enter", "bestätigen, z. B. eine Eingabe oder einen Knopf", System: SystemAction.Enter),
        new("tab", "⇥ Nächstes Feld", "nächstes Feld", "in Formularen zum nächsten Feld springen", System: SystemAction.Tab, Repeat: true),
        new("copy", "Kopieren", "kopieren", "das Markierte kopieren", System: SystemAction.Copy),
        new("paste", "Einfügen", "einfügen", "das Kopierte einfügen", System: SystemAction.Paste),
        new("desktop", "Desktop zeigen", "Desktop zeigen", "alle Fenster verkleinern und wieder herstellen", System: SystemAction.ShowDesktop),
    };

    /// <summary>Für die Klick-Auswahl am Ziel (nach dem festen „Linksklick“).</summary>
    public static readonly IReadOnlyList<MenuEntry> Clicks = new MenuEntry[]
    {
        new("right", "Rechtsklick", "Rechtsklick", "rechts klicken – öffnet das Kontextmenü", Click: ClickKind.Right),
        new("double", "Doppelklick", "Doppelklick", "doppelt klicken – öffnet Dateien und Ordner", Click: ClickKind.Double),
        new("drag", "Ziehen", "ziehen", "von hier aus ziehen – danach das Ziel mit den Linien wählen", Click: ClickKind.Drag),
        new("hover", "Zeigen", "nur zeigen", "den Mauszeiger hier stehen lassen, ohne zu klicken", Click: ClickKind.Hover),
        new("middle", "Mittelklick", "Mittelklick", "öffnet einen Link in einem neuen Tab", Click: ClickKind.Middle),
        new("again", "↺ Neu zielen", "neu zielen", "die waagerechte Linie läuft noch einmal"),
    };

    public static readonly IReadOnlyList<string> DefaultMain = new[] { "scroll", "keyboard", "back", "double", "right" };
    public static readonly IReadOnlyList<string> DefaultMore = new[] { "drag", "windows", "programs", "esc", "close", "sleep", Sounds, Setup };
    public static readonly IReadOnlyList<string> DefaultChoice = new[] { "right", "double", "drag", "hover" };

    public static MenuEntry? Action(string id) => Actions.FirstOrDefault(e => e.Id == id);
    public static MenuEntry? Click(string id) => Clicks.FirstOrDefault(e => e.Id == id);
    public static bool IsAction(string id) => Action(id) != null;
    public static bool IsClick(string id) => Click(id) != null;
}
