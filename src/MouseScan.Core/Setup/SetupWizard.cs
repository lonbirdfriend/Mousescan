using MouseScan.Core.Keyboard;
using MouseScan.Core.Mouse;
using MouseScan.Core.Scanning;
using MouseScan.Core.Settings;

namespace MouseScan.Core.Setup;

/// <summary>Tempo-Vorgaben: Scan-Takt, Zusatzzeit erstes Feld, „kurz tippen“ und Linien-Durchlaufzeit gehören zusammen.</summary>
public static class SpeedPresets
{
    public sealed record Preset(string Id, string Name, int StepMs, int FirstExtraMs, int TapMaxMs, double SweepSeconds);

    public static readonly Preset Slow = new("slow", "Langsam", 1600, 600, 700, 11);
    public static readonly Preset Medium = new("medium", "Mittel", 1000, 400, 600, 7);
    public static readonly Preset Fast = new("fast", "Schnell", 650, 250, 450, 4.5);
    public static readonly IReadOnlyList<Preset> All = new[] { Slow, Medium, Fast };

    public static void Apply(AppSettings s, Preset p)
    {
        s.Timing.StepMs = p.StepMs;
        s.Timing.FirstItemExtraMs = p.FirstExtraMs;
        s.Timing.TapMaxMs = p.TapMaxMs;
        s.Mouse.SweepSeconds = p.SweepSeconds;
    }
}

/// <summary>
/// Ein Bereich mit eigenem Tempo. Das Grundtempo gilt für alles; jeder Bereich lässt sich davon ausgehend
/// einzeln schneller oder langsamer stellen – was man oft benutzt und gut kennt, darf schneller laufen.
/// </summary>
/// <param name="Sample">Felder für die Vorschau (leer: die Linie).</param>
public sealed record TempoArea(string Id, string Title, string About, IReadOnlyList<string> Sample)
{
    public const string Lines = "lines";

    public static readonly IReadOnlyList<TempoArea> All = new TempoArea[]
    {
        new("menu", "Hauptauswahl", "Klicken · Scrollen · Schreiben …", new[] { "Klicken", "Scrollen", "Schreiben", "Seite zurück", "Mehr …" }),
        new("choice", "Klick-Auswahl", "Linksklick · Rechtsklick · Doppelklick …", new[] { "Linksklick", "Rechtsklick", "Doppelklick", "Ziehen" }),
        new("list", "Listen", "„Mehr …“, Fenster, Programme, Befehle, Wörter", new[] { "Ziehen", "Fenster wechseln", "Programme", "Esc", "Fenster schließen" }),
        new(Lines, "Linien", "die beiden Linien beim Klicken", Array.Empty<string>()),
        new("row", "Tastatur: Zeilen", "die Farbzeilen der Wortampel", new[] { "Befehle", "Wörter", "Grün ●", "Gelb ▲", "Rot ■", "Grün ◆" }),
        new("key", "Tastatur: Tasten", "die Tasten einer Zeile", new[] { "A B C", "D E F", "G H I", "J K L", "M N O" }),
        new("char", "Tastatur: Buchstaben", "die Buchstaben einer Taste", new[] { "A", "B", "C" }),
    };

    public bool IsLines => Id == Lines;

    /// <summary>Dauer je Feld in Prozent des Scan-Takts (nicht für die Linien).</summary>
    public int Percent(AppSettings s) => Id switch
    {
        "menu" => s.Tempo.MenuPercent,
        "choice" => s.Tempo.ChoicePercent,
        "list" => s.Tempo.ListPercent,
        "row" => s.Tempo.RowPercent,
        "key" => s.Tempo.KeyPercent,
        "char" => s.Keyboard.CharStepPercent,
        _ => 100,
    };

    public void SetPercent(AppSettings s, int value)
    {
        value = TempoSettings.Clamp(value);
        switch (Id)
        {
            case "menu": s.Tempo.MenuPercent = value; break;
            case "choice": s.Tempo.ChoicePercent = value; break;
            case "list": s.Tempo.ListPercent = value; break;
            case "row": s.Tempo.RowPercent = value; break;
            case "key": s.Tempo.KeyPercent = value; break;
            case "char": s.Keyboard.CharStepPercent = value; break;
        }
    }

    /// <summary>So lange bleibt ein Feld dieses Bereichs markiert.</summary>
    public int StepMs(AppSettings s) => Math.Max(50, (int)Math.Round(s.Timing.StepMs * Percent(s) / 100.0));

    /// <summary>Eine Stufe schneller (+1) oder langsamer (−1). False: Die Grenze ist erreicht.</summary>
    public bool Change(AppSettings s, int direction)
    {
        if (IsLines)
        {
            double old = s.Mouse.SweepSeconds;
            double step = old > 10 ? 2 : old > 5 ? 1 : 0.5;
            s.Mouse.SweepSeconds = Math.Clamp(old - direction * step, 1.5, 60);
            return s.Mouse.SweepSeconds != old;
        }
        int before = Percent(s);
        SetPercent(s, before - direction * 10);
        return Percent(s) != before;
    }

    public string Value(AppSettings s) => IsLines
        ? SetupWizard.Seconds(s.Mouse.SweepSeconds * 1000) + " über den Bildschirm"
        : SetupWizard.Seconds(StepMs(s)) + " je Feld";
}

public enum SetupStep
{
    /// <summary>Taster einlernen: einmal drücken, zum Bestätigen noch einmal.</summary>
    Switch,
    /// <summary>Grundtempo: Langsam · Mittel · Schnell.</summary>
    Speed,
    Style,
    Autostart,
    Done,
    /// <summary>Übersicht: Tempo · Menüs · Bedienung · Klicken · Autostart · Taster.</summary>
    Hub,
    /// <summary>Liste der Bereiche mit eigenem Tempo.</summary>
    Tempo,
    /// <summary>Ein Bereich: Die Vorschau läuft – Passt so · Schneller · Langsamer.</summary>
    TempoTune,
    /// <summary>Welches Menü: Hauptauswahl · Mehr · Klick-Auswahl.</summary>
    Menus,
    /// <summary>Die Einträge eines Menüs.</summary>
    MenuEdit,
    /// <summary>Ein Eintrag: nach vorn · nach hinten · herausnehmen.</summary>
    MenuItem,
    /// <summary>Einen Eintrag aus dem Katalog aufnehmen.</summary>
    MenuAdd,
    /// <summary>Schalter rund ums Klicken: Klick-Auswahl, Zeiger folgt der Linie, Ziel-Magnet.</summary>
    Extras,
    /// <summary>Tastaturart: Wortampel · QWERTZ · Morse.</summary>
    KeyboardKind,
    /// <summary>Einführung: die eine Regel (Markierung läuft, Drücken nimmt).</summary>
    TourRule,
    /// <summary>Einführung: Klicken mit den Linien – und wann die Klickart gewählt wird.</summary>
    TourClick,
    /// <summary>Einführung: Scrollen und Fenster.</summary>
    TourScroll,
    /// <summary>Einführung: Schreiben – Wahl der Tastatur.</summary>
    TourWrite,
    /// <summary>Einführung: Wortvorschläge an/aus.</summary>
    TourWords,
    /// <summary>Einführung: Ausblenden und Hilfe.</summary>
    TourHide,
}

public enum SetupResult { Open, Finished, Cancelled }

/// <param name="Current">Entspricht dem, was gerade eingestellt ist.</param>
public sealed record SetupOption(string Id, string Title, string Text, bool Current = false);

/// <summary>
/// Die Einrichtung – vollständig mit <b>einem</b> Taster bedienbar, damit sie niemand anderes übernehmen muss.
/// Es gilt nur eine Regel: Die Auswahl läuft langsam von selbst durch, Drücken nimmt, was gerade leuchtet.
/// (Kein Halten nötig – wer hier beginnt, kennt die Bedienung noch nicht.)
///
/// Beim ersten Start führt sie mit einer bebilderten Einführung zum Ziel: Taster → die eine Regel → Grundtempo →
/// Bedienung → Klicken → Scrollen → Schreiben → Wortvorschläge → Ausblenden → Autostart. Auf jeder Seite gibt es die
/// passende Wahl (Klickart, Tastatur, Vorschläge …), damit am Ende alles Wichtige eingestellt und verstanden ist.
/// Wer sie später mit dem Taster öffnet, landet in der Übersicht und stellt sich sein Mouse Scan selbst zusammen:
/// das Tempo für jeden Bereich einzeln (mit Vorschau), die Reihenfolge der Menüeinträge, welche Einträge es gibt.
///
/// Reine Zustandsmaschine ohne eigene Uhr; die Oberfläche ruft <see cref="Tick"/>, <see cref="OnPress"/> und
/// <see cref="OnLearned"/> auf.
/// </summary>
public sealed class SetupWizard
{
    /// <summary>Texte für den Mac („beim Anmelden“ statt „mit Windows“). Setzt die Mac-App beim Start.</summary>
    public static bool OnMac { get; set; }

    private static string SwitchKinds => OnMac
        ? "Jede Taste oder Maustaste (außer der linken)"
        : "Jede Taste, Maustaste (außer der linken) oder Gamepad-Taste";

    /// <summary>So viele Felder passen auf eine Seite; längere Listen bekommen „Weitere …“.</summary>
    public const int PageSize = 8;

    private readonly bool _allowCancel;
    private List<SetupOption> _options = new();
    private List<SetupOption> _content = new(), _tail = new();
    private (SwitchSourceKind Kind, int Code)? _candidate;
    private TimeSpan _scanStart;
    private TimeSpan _enteredAt;
    /// <summary>Nach dem Ausprobieren zählt der Taster kurz nicht – wer noch übt, landet nicht gleich auf der nächsten Seite.</summary>
    private TimeSpan _quietUntil = TimeSpan.MinValue;
    private TimeSpan _lastPress = TimeSpan.MinValue;
    private int _page;
    private int _startIndex;
    private bool _guided;
    private string _menu = "main";
    private string _entry = "";

    /// <param name="working">Arbeitskopie der Einstellungen – wird erst mit „Los geht's“ bzw. „Fertig“ übernommen.</param>
    /// <param name="switchKnown">Der Taster funktioniert bereits (Einrichtung wurde mit ihm geöffnet): Es geht gleich
    /// in die Übersicht, und es gibt „Abbrechen“.</param>
    public SetupWizard(AppSettings working, bool switchKnown, TimeSpan now)
    {
        Settings = working;
        _allowCancel = switchKnown;
        _guided = !switchKnown;
        Enter(switchKnown ? SetupStep.Hub : SetupStep.Switch, now);
    }

    public AppSettings Settings { get; }
    public SetupStep Step { get; private set; }
    public SetupResult Result { get; private set; } = SetupResult.Open;
    public IReadOnlyList<SetupOption> Options => _options;

    /// <summary>„Selbst ausprobieren“ läuft (Schreiben): der Taster bedient dann die Tastatur in der Vorschau.</summary>
    public KeyboardPractice? Practice { get; private set; }
    /// <summary>Das gerade markierte Feld (−1: keines, z. B. beim Einlernen).</summary>
    public int Highlight { get; private set; } = -1;

    /// <summary>Eingelernter, noch nicht bestätigter Taster.</summary>
    public string? CandidateName { get; private set; }
    public string SwitchWarning { get; private set; } = "";

    /// <summary>Der Bereich, dessen Tempo gerade eingestellt wird – die Oberfläche zeigt dazu eine laufende Vorschau.</summary>
    public TempoArea? TuneArea { get; private set; }
    /// <summary>Seit wann die Vorschau im aktuellen Tempo läuft.</summary>
    public TimeSpan PreviewStart { get; private set; }

    public event Action? Changed;
    public event Action<FeedbackKind>? Feedback;
    public event Action<string>? Announce;

    /// <summary>So lange bleibt jedes Feld markiert: bewusst ruhig, damit Zeit zum Lesen bleibt.</summary>
    public int ScanMs => Math.Max(2000, (int)(Settings.Timing.StepMs * 1.5));
    /// <summary>Das erste Feld bleibt länger – erst die Frage lesen.</summary>
    public int FirstMs => ScanMs + 1500;

    /// <summary>Die Anzeige „Schritt x von y“ – nur beim geführten ersten Durchgang (sonst 0 von 0).</summary>
    public (int Number, int Of) Progress
    {
        get
        {
            int i = Array.IndexOf(Guided, Step);
            return !_guided || i < 0 ? (0, 0) : (Math.Min(i + 1, Guided.Length - 1), Guided.Length - 1);
        }
    }

    /// <summary>Der geführte Ablauf beim ersten Start (die Einführung).</summary>
    public static readonly SetupStep[] Guided =
    {
        SetupStep.Switch, SetupStep.TourRule, SetupStep.Speed, SetupStep.Style, SetupStep.TourClick, SetupStep.TourScroll,
        SetupStep.TourWrite, SetupStep.TourWords, SetupStep.TourHide, SetupStep.Autostart, SetupStep.Done,
    };

    private static SetupStep NextOf(SetupStep s) => Guided[Math.Min(Guided.Length - 1, Array.IndexOf(Guided, s) + 1)];
    private static SetupStep PrevOf(SetupStep s) => Guided[Math.Max(0, Array.IndexOf(Guided, s) - 1)];

    /// <summary>Eine Seite der Einführung (mit bewegtem Bild).</summary>
    public bool IsTour => Step is SetupStep.TourRule or SetupStep.TourClick or SetupStep.TourScroll or SetupStep.TourWrite
        or SetupStep.TourWords or SetupStep.TourHide;

    /// <summary>Die Option, die gerade markiert ist (für Bilder, die sich danach richten).</summary>
    public string? HighlightedId => Highlight >= 0 && Highlight < _options.Count ? _options[Highlight].Id : null;

    public string Title => Step switch
    {
        SetupStep.Switch => CandidateName != null ? $"Erkannt: {CandidateName}"
            : _guided ? "Willkommen bei Mouse Scan" : "Bitte jetzt den Taster drücken",
        SetupStep.TourRule => "Eine Regel für alles",
        SetupStep.TourClick => "Klicken: erst zielen, dann klicken",
        SetupStep.TourScroll => "Scrollen, Fenster, Programme",
        SetupStep.TourWrite => "Schreiben – welche Tastatur?",
        SetupStep.TourWords => "Wortvorschläge",
        SetupStep.TourHide => "Ausblenden und Hilfe",
        SetupStep.Speed => "Wie schnell soll die Markierung laufen?",
        SetupStep.Style => "Wie möchten Sie bedienen?",
        SetupStep.Autostart => OnMac ? "Soll Mouse Scan beim Anmelden starten?" : "Soll Mouse Scan mit Windows starten?",
        SetupStep.Hub => "Was möchten Sie einstellen?",
        SetupStep.Tempo => "Tempo – für jeden Bereich einzeln",
        SetupStep.TempoTune => $"{TuneArea?.Title}: {TuneArea?.Value(Settings)}",
        SetupStep.Menus => "Welches Menü möchten Sie anpassen?",
        SetupStep.MenuEdit => MenuName(_menu) + " anpassen",
        SetupStep.MenuItem => $"„{EntryOf(_menu, _entry)?.Label}“",
        SetupStep.MenuAdd => "Was soll dazukommen?",
        SetupStep.Extras => "Klicken",
        SetupStep.KeyboardKind => "Wie möchten Sie schreiben?",
        _ => "Fertig eingerichtet",
    };

    public string Text => Step switch
    {
        SetupStep.Switch => CandidateName != null
            ? "Zum Bestätigen denselben Taster noch einmal drücken. Ein anderer Taster? Einfach den richtigen drücken."
            : _guided
            ? "Mit Mouse Scan bedienen Sie den ganzen Computer mit einem einzigen Taster: klicken, scrollen, schreiben. " +
              "Zuerst lernt Mouse Scan Ihren Taster kennen – bitte jetzt drücken. " + SwitchKinds + " ist möglich."
            : SwitchKinds + " ist möglich. Ab dann läuft alles über diesen einen Taster.",
        SetupStep.TourRule => "Eine Markierung läuft über die Felder. Drücken Sie, wenn das Richtige leuchtet. " +
                              "Der blaue Balken zeigt, wann sie weiterspringt. Genau so geht es auch hier weiter:",
        SetupStep.TourClick => "Eine Linie läuft nach rechts – drücken hält sie an. Dann läuft eine Linie nach unten – drücken, und das Ziel steht. " +
                               "Knöpfe und Links daneben werden grün umrahmt und sicher getroffen. Wann soll die Klickart gewählt werden?",
        SetupStep.TourScroll => "Im Menü steht „Scrollen“: Jeder kurze Druck blättert ein Stück weiter – zum Lesen einfach weitertippen. " +
                                "Fenster wechseln, Programme starten und „Zurück“ im Internet stehen ebenfalls im Menü.",
        SetupStep.TourWrite => Practice != null
            ? "Jetzt Sie: Ihr Taster bedient die Tastatur oben. Schreiben Sie „hallo“ – danach kommt die nächste. Am Ende wählen Sie eine aus."
            : "Nach einem Klick in ein Textfeld öffnet sich die Tastatur von selbst. Oben schreibt die markierte Tastatur „hallo“ vor. " +
              "Mit „Ausprobieren“ schreiben Sie selbst – mit allen drei.",
        SetupStep.TourWords => "Mouse Scan ergänzt angefangene Wörter und schlägt das nächste Wort vor – ein Druck schreibt das ganze Wort. " +
                               "Es lernt mit, was Sie oft schreiben. Das bleibt auf diesem Computer.",
        SetupStep.TourHide => Settings.Timing.HideHoldMs > 0
            ? "Für Filme oder Spiele: den Taster sehr lange halten blendet Mouse Scan aus – ein Druck holt es zurück. " +
              "Bei Vollbild geschieht das von selbst. Die ganze Anleitung steht in den Einstellungen unter „Hilfe“."
            : "Für Filme oder Spiele: „Mehr …“ → „Ausblenden“, ein Druck holt Mouse Scan zurück. Bei Vollbild geschieht das von selbst. " +
              "Die ganze Anleitung steht in den Einstellungen unter „Hilfe“.",
        SetupStep.Speed => _guided
            ? "Lieber langsam beginnen – das Tempo lässt sich jederzeit ändern, später auch für jeden Bereich einzeln."
            : "Das Grundtempo gilt für alles. Die einzelnen Bereiche lassen sich danach schneller oder langsamer stellen.",
        SetupStep.Style => "Beides lässt sich jederzeit wechseln.",
        SetupStep.Autostart => "Dann ist der Computer gleich nach dem Einschalten mit dem Taster bedienbar.",
        SetupStep.Hub => "Alles lässt sich mit dem Taster einstellen. Gespeichert wird erst mit „Fertig“.",
        SetupStep.Tempo => "Was Sie oft benutzen und gut kennen, darf schneller laufen. Einen Bereich wählen – dort läuft eine Vorschau.",
        SetupStep.TempoTune => TuneArea?.IsLines == true
            ? "Oben läuft die Linie: So lange braucht sie später einmal über den ganzen Bildschirm. Passt es so?"
            : "Oben läuft die Markierung im eingestellten Tempo. Passt es so?",
        SetupStep.Menus => "Reihenfolge ändern, Einträge herausnehmen oder neue aufnehmen.",
        SetupStep.MenuEdit => MenuHint(_menu) + " Einen Eintrag wählen, um ihn zu verschieben oder herauszunehmen.",
        SetupStep.MenuItem => "Reihenfolge:  " + OrderLine(_menu, _entry),
        SetupStep.MenuAdd => $"Der Eintrag kommt ans Ende von „{MenuName(_menu)}“ und lässt sich danach verschieben.",
        SetupStep.Extras => "Drücken schaltet um.",
        SetupStep.KeyboardKind => "Alle drei lassen sich jederzeit wechseln.",
        _ => $"Taster: {Settings.Switch.DisplayName}  ·  Tempo: {Seconds(Settings.Timing.StepMs)} je Feld  ·  " +
             (Settings.Timing.Style == InteractionStyle.Wortampel ? "Halten & Loslassen" : "Nur Tippen") +
             (Step == SetupStep.Done && _guided
                 ? Settings.Timing.Style == InteractionStyle.Wortampel
                     ? "\nDanach erscheint unten die Leiste – kurz tippen startet das Klicken, halten öffnet das Menü."
                     : "\nDanach erscheint unten die Leiste – drücken startet."
                 : ""),
    };

    /// <summary>Die Einführung aus der Übersicht heraus: läuft bis „Fertig“ wie beim ersten Start (ohne Taster einlernen).</summary>
    private SetupStep StartTour()
    {
        _guided = true;
        return NextOf(SetupStep.Switch);
    }

    public static string KindName(KeyboardKind k) => k switch
    {
        KeyboardKind.Qwertz => "QWERTZ",
        KeyboardKind.Morse => "Morse",
        _ => "Wortampel",
    };

    internal static string Seconds(double ms) =>
        (ms / 1000.0).ToString("0.0#", System.Globalization.CultureInfo.GetCultureInfo("de-DE")) + " s";

    // ------------------------------------------------------------------ Menüs

    public static string MenuName(string menu) => menu switch
    {
        "main" => "Hauptauswahl",
        "more" => "Mehr …",
        _ => "Klick-Auswahl",
    };

    private static string MenuHint(string menu) => menu switch
    {
        "main" => "Diese Auswahl läuft, sobald der Taster gedrückt wird. Fest sind „Klicken“ vorn und „Mehr …“ am Ende.",
        "more" => "Diese Liste läuft von selbst – hier ist Platz für alles, was seltener gebraucht wird.",
        _ => "Diese Auswahl läuft am Ziel, nach den beiden Linien. Fest ist „Linksklick“ vorn.",
    };

    private List<string> MenuList(string menu) => menu switch
    {
        "main" => Settings.Menus.Main,
        "more" => Settings.Menus.More,
        _ => Settings.Menus.Choice,
    };

    private static int MenuMax(string menu) => menu switch
    {
        "main" => MenuSettings.MaxMain,
        "more" => MenuSettings.MaxMore,
        _ => MenuSettings.MaxChoice,
    };

    private static IReadOnlyList<MenuEntry> Catalog(string menu) => menu == "choice" ? MenuCatalog.Clicks : MenuCatalog.Actions;
    private static MenuEntry? EntryOf(string menu, string id) => Catalog(menu).FirstOrDefault(e => e.Id == id);

    private string Labels(string menu)
    {
        var fixedFirst = menu == "main" ? "Klicken" : menu == "choice" ? "Linksklick" : null;
        var labels = MenuList(menu).Select(id => EntryOf(menu, id)?.Label).Where(l => l != null).Select(l => l!);
        if (fixedFirst != null) labels = labels.Prepend(fixedFirst);
        if (menu == "main" && Settings.Menus.More.Count > 0) labels = labels.Append("Mehr …");
        return string.Join(" · ", labels);
    }

    private string OrderLine(string menu, string current)
    {
        var parts = new List<string>();
        if (menu == "main") parts.Add("Klicken");
        if (menu == "choice") parts.Add("Linksklick");
        foreach (var id in MenuList(menu))
            if (EntryOf(menu, id) is { } e) parts.Add(id == current ? $"【{e.Label}】" : e.Label);
        if (menu == "main" && Settings.Menus.More.Count > 0) parts.Add("Mehr …");
        return string.Join(" · ", parts);
    }

    // ------------------------------------------------------------------ Eingaben

    /// <summary>Die Oberfläche hat einen Taster erkannt (nur im Schritt <see cref="SetupStep.Switch"/>).</summary>
    public void OnLearned(SwitchSourceKind kind, int code, string displayName, TimeSpan now)
    {
        if (Step != SetupStep.Switch || Result != SetupResult.Open) return;
        bool confirmed = _candidate is { } c && c.Kind == kind && c.Code == code;
        if (!confirmed)
        {
            _candidate = (kind, code);
            CandidateName = displayName;
            Settings.Switch.Source = kind;
            if (kind == SwitchSourceKind.Keyboard) Settings.Switch.VirtualKey = code;
            if (kind == SwitchSourceKind.MouseButton) Settings.Switch.MouseButton = (MouseButtonKind)code;
            if (kind == SwitchSourceKind.Gamepad) Settings.Switch.GamepadButtonMask = code;
            Settings.Switch.DisplayName = displayName;
            bool common = kind == SwitchSourceKind.Keyboard && code is 0x20 or 0x0D or 0x08;
            bool rightMouse = kind == SwitchSourceKind.MouseButton && code == (int)MouseButtonKind.Right;
            SwitchWarning = common
                ? "Hinweis: Diese Taste wird dann auch auf der normalen Tastatur abgefangen. Wenn möglich das Taster-Interface auf F13–F24 umstellen."
                : rightMouse ? "Hinweis: Die rechte Maustaste wird dann überall abgefangen (kein Kontextmenü mit der Maus)."
                : "";
            Feedback?.Invoke(FeedbackKind.Step);
            Announce?.Invoke("Erkannt. Zum Bestätigen noch einmal drücken.");
            Changed?.Invoke();
            return;
        }
        Feedback?.Invoke(FeedbackKind.Select);
        Enter(_guided ? NextOf(SetupStep.Switch) : SetupStep.Hub, now);
    }

    /// <summary>Der Taster wurde gedrückt.</summary>
    public void OnPress(TimeSpan now)
    {
        if (Result != SetupResult.Open || Step == SetupStep.Switch || Practice != null) return;
        // Nachzucken und ein noch gehaltener Taster vom Schritt davor zählen nicht.
        if (_lastPress != TimeSpan.MinValue && (now - _lastPress).TotalMilliseconds < 300) return;
        if ((now - _enteredAt).TotalMilliseconds < 500 || now < _quietUntil) return;
        _lastPress = now;
        int idx = IndexAt(now - TimeSpan.FromMilliseconds(Math.Max(0, Settings.Timing.ReactionGraceMs)));
        Choose(idx, now);
    }

    /// <summary>Ein Feld wählen – vom Taster oder per Mausklick einer helfenden Person.</summary>
    public void Choose(int index, TimeSpan now)
    {
        if (Result != SetupResult.Open || index < 0 || index >= _options.Count) return;
        var id = _options[index].Id;
        Feedback?.Invoke(FeedbackKind.Select);
        switch (id)
        {
            case "cancel": Result = SetupResult.Cancelled; Changed?.Invoke(); return;
            case "page":
                // Weitere …: nächste Seite derselben Liste (nach der letzten wieder die erste).
                Enter(Step, now, page: _page + 1);
                return;
            case "go":
                Settings.Menus.Normalize();
                Settings.General.FirstRunDone = true;
                Result = SetupResult.Finished;
                Changed?.Invoke();
                return;
        }
        switch (Step)
        {
            case SetupStep.Speed:
                if (id == "switch") { Enter(SetupStep.Switch, now); return; }
                if (id == "back") { Enter(SetupStep.Tempo, now); return; }
                if (SpeedPresets.All.FirstOrDefault(p => p.Id == id) is { } preset) SpeedPresets.Apply(Settings, preset);
                Enter(_guided ? NextOf(SetupStep.Speed) : SetupStep.Tempo, now);
                break;

            case SetupStep.Style:
                if (id == "back") { Enter(_guided ? PrevOf(SetupStep.Style) : SetupStep.Hub, now); return; }
                Settings.Timing.Style = id == "tap" ? InteractionStyle.Tap : InteractionStyle.Wortampel;
                Enter(_guided ? NextOf(SetupStep.Style) : SetupStep.Hub, now);
                break;

            case SetupStep.TourRule or SetupStep.TourClick or SetupStep.TourScroll or SetupStep.TourWrite
                or SetupStep.TourWords or SetupStep.TourHide:
                if (id == "back") { Enter(PrevOf(Step), now); return; }
                if (id == "again") { Enter(Step, now); return; }
                if (id == "try") { StartPractice(now); return; }
                switch (id)
                {
                    case "after": Settings.Mouse.ClickChoice = true; break;
                    case "before": Settings.Mouse.ClickChoice = false; break;
                    case "words-on": Settings.Keyboard.WordPrediction = true; break;
                    case "words-off": Settings.Keyboard.WordPrediction = false; break;
                    default:
                        if (Enum.TryParse<KeyboardKind>(id, out var k)) Settings.Keyboard.Kind = k;
                        break;
                }
                Enter(NextOf(Step), now);
                break;

            case SetupStep.Autostart:
                if (id == "back") { Enter(_guided ? PrevOf(SetupStep.Autostart) : SetupStep.Hub, now); return; }
                Settings.General.Autostart = id == "yes";
                Enter(_guided ? SetupStep.Done : SetupStep.Hub, now);
                break;

            case SetupStep.Done:
                if (id == "restart") { Enter(NextOf(SetupStep.Switch), now); return; }
                if (id == "customize") { _guided = false; Enter(SetupStep.Hub, now); }
                break;

            case SetupStep.Hub:
                Enter(id switch
                {
                    "tempo" => SetupStep.Tempo,
                    "menus" => SetupStep.Menus,
                    "style" => SetupStep.Style,
                    "extras" => SetupStep.Extras,
                    "keyboard" => SetupStep.KeyboardKind,
                    "tour" => StartTour(),
                    "autostart" => SetupStep.Autostart,
                    _ => SetupStep.Switch,
                }, now);
                break;

            case SetupStep.KeyboardKind:
                if (id != "back" && Enum.TryParse<KeyboardKind>(id, out var kind)) Settings.Keyboard.Kind = kind;
                Enter(SetupStep.Hub, now);
                break;

            case SetupStep.Tempo:
                if (id == "back") { Enter(SetupStep.Hub, now); return; }
                if (id == "base") { Enter(SetupStep.Speed, now); return; }
                TuneArea = TempoArea.All.FirstOrDefault(a => a.Id == id);
                if (TuneArea != null) Enter(SetupStep.TempoTune, now);
                break;

            case SetupStep.TempoTune:
                if (id == "ok" || TuneArea == null) { Enter(SetupStep.Tempo, now); return; }
                if (!TuneArea.Change(Settings, id == "faster" ? 1 : -1)) Feedback?.Invoke(FeedbackKind.Cancel);
                // Die Markierung bleibt auf „Schneller“ bzw. „Langsamer“ – noch einmal drücken stellt weiter.
                Enter(SetupStep.TempoTune, now, stayOn: id);
                break;

            case SetupStep.Menus:
                if (id == "back") { Enter(SetupStep.Hub, now); return; }
                if (id == "reset")
                {
                    Settings.Menus = new MenuSettings();
                    Enter(SetupStep.Menus, now);
                    return;
                }
                _menu = id;
                Enter(SetupStep.MenuEdit, now);
                break;

            case SetupStep.MenuEdit:
                if (id == "back") { Enter(SetupStep.Menus, now); return; }
                if (id == "add") { Enter(SetupStep.MenuAdd, now); return; }
                _entry = id[2..];
                Enter(SetupStep.MenuItem, now);
                break;

            case SetupStep.MenuItem:
                ChooseForEntry(id, now);
                break;

            case SetupStep.MenuAdd:
                if (id != "back")
                {
                    var add = id[2..];
                    // Ein Eintrag steht nur an einer Stelle: aus dem anderen Menü zieht er um.
                    if (_menu == "main") Settings.Menus.More.Remove(add);
                    if (_menu == "more") Settings.Menus.Main.Remove(add);
                    var list = MenuList(_menu);
                    if (!list.Contains(add) && list.Count < MenuMax(_menu)) list.Add(add);
                    Settings.Menus.Normalize();
                }
                Enter(SetupStep.MenuEdit, now);
                break;

            case SetupStep.Extras:
                if (id == "back") { Enter(SetupStep.Hub, now); return; }
                if (id == "choice") Settings.Mouse.ClickChoice = !Settings.Mouse.ClickChoice;
                if (id == "hover") Settings.Mouse.HoverFollow = !Settings.Mouse.HoverFollow;
                if (id == "magnet") Settings.Mouse.TargetMagnet = !Settings.Mouse.TargetMagnet;
                Enter(SetupStep.Extras, now, stayOn: id);
                break;
        }
    }

    private void ChooseForEntry(string id, TimeSpan now)
    {
        var list = MenuList(_menu);
        int at = list.IndexOf(_entry);
        if (id == "back" || at < 0) { Enter(SetupStep.MenuEdit, now); return; }
        switch (id)
        {
            case "up" when at > 0:
                (list[at - 1], list[at]) = (list[at], list[at - 1]);
                break;
            case "down" when at < list.Count - 1:
                (list[at + 1], list[at]) = (list[at], list[at + 1]);
                break;
            case "remove":
                list.RemoveAt(at);
                Settings.Menus.Normalize();
                Enter(SetupStep.MenuEdit, now);
                return;
            case "move":
                // Hauptauswahl ↔ Mehr …
                var other = _menu == "main" ? "more" : "main";
                var target = MenuList(other);
                if (target.Count >= MenuMax(other)) { Feedback?.Invoke(FeedbackKind.Cancel); break; }
                list.RemoveAt(at);
                target.Add(_entry);
                Enter(SetupStep.MenuEdit, now);
                return;
        }
        Enter(SetupStep.MenuItem, now, stayOn: id);
    }

    public void Tick(TimeSpan now)
    {
        if (Practice != null)
        {
            Practice.Tick(now);
            if (Practice.Finished) EndPractice(now);
            return;
        }
        if (Result != SetupResult.Open || _options.Count == 0) return;
        int idx = IndexAt(now);
        if (idx == Highlight) return;
        Highlight = idx;
        Feedback?.Invoke(FeedbackKind.Step);
        Announce?.Invoke(_options[idx].Title);
        Changed?.Invoke();
    }

    private void StartPractice(TimeSpan now)
    {
        Practice = new KeyboardPractice(Settings, now);
        Practice.Changed += () =>
        {
            if (Practice is { Finished: false } p)
                Announce?.Invoke(p.Succeeded ? "geschafft" : $"Jetzt mit {KindName(p.Kind)}: hallo schreiben");
            Changed?.Invoke();
        };
        Announce?.Invoke($"Ausprobieren. Jetzt mit {KindName(Practice.Kind)}: hallo schreiben");
        Changed?.Invoke();
    }

    /// <summary>Ausprobieren beenden – zurück zur Wahl der Tastatur.</summary>
    public void EndPractice(TimeSpan now)
    {
        if (Practice == null) return;
        Practice = null;
        _quietUntil = now + TimeSpan.FromMilliseconds(1500);
        Enter(SetupStep.TourWrite, now, stayOn: Settings.Keyboard.Kind.ToString());
    }

    /// <summary>0..1: Ablauf des aktuellen Feldes (Balken am markierten Feld).</summary>
    public double StepProgress(TimeSpan now)
    {
        if (_options.Count == 0) return 0;
        var (t, _) = Position(now);
        int k = t < FirstMs ? 0 : 1 + (int)((t - FirstMs) / ScanMs);
        double from = k == 0 ? 0 : FirstMs + (k - 1) * (double)ScanMs;
        double dur = k == 0 ? FirstMs : ScanMs;
        return Math.Clamp((t - from) / dur, 0, 1);
    }

    // ------------------------------------------------------------------ Ablauf

    private (double InLoop, double Loop) Position(TimeSpan now)
    {
        double loop = FirstMs + (_options.Count - 1) * (double)ScanMs;
        double e = Math.Max(0, (now - _scanStart).TotalMilliseconds);
        return (e % loop, loop);
    }

    /// <summary>Die Markierung beginnt beim Startfeld (bleibt dort länger) und läuft von da aus reihum.</summary>
    private int IndexAt(TimeSpan now)
    {
        int n = _options.Count;
        if (n == 0) return -1;
        if (now < _scanStart) now = _scanStart;
        var (t, _) = Position(now);
        int k = t < FirstMs ? 0 : Math.Min(n - 1, 1 + (int)((t - FirstMs) / ScanMs));
        return (_startIndex + k) % n;
    }

    /// <param name="page">Seite einer langen Liste.</param>
    /// <param name="stayOn">Die Markierung beginnt auf diesem Feld (nach „Schneller“, „nach vorn“ …: gleich noch einmal drücken).</param>
    private void Enter(SetupStep step, TimeSpan now, int page = 0, string? stayOn = null)
    {
        bool sameStep = step == Step && stayOn != null;
        Step = step;
        _enteredAt = now;
        _scanStart = now;
        Highlight = -1;
        if (step != SetupStep.TempoTune) TuneArea = null;
        PreviewStart = now;
        BuildOptions(step);
        _options = Paged(sameStep ? _page : page);
        _startIndex = stayOn == null ? 0 : Math.Max(0, _options.FindIndex(o => o.Id == stayOn));
        if (step == SetupStep.Switch)
        {
            _candidate = null;
            CandidateName = null;
            SwitchWarning = "";
        }
        if (!sameStep) Announce?.Invoke(Title);
        Changed?.Invoke();
        Tick(now);
    }

    /// <summary>Lange Listen in Seiten teilen. Die Schlussfelder (Zurück, Fertig …) stehen auf jeder Seite.</summary>
    private List<SetupOption> Paged(int page)
    {
        int room = PageSize - _tail.Count;
        // Die Übersicht bleibt immer auf einer Seite – „Weitere …“ wäre dort ein Umweg zu jedem Bereich.
        if (_content.Count <= room || Step == SetupStep.Hub)
        {
            _page = 0;
            return _content.Concat(_tail).ToList();
        }
        int per = Math.Max(1, room - 1);
        int pages = (_content.Count + per - 1) / per;
        _page = ((page % pages) + pages) % pages;
        var list = _content.Skip(_page * per).Take(per).ToList();
        list.Add(new SetupOption("page", "▸ Weitere …", $"Seite {_page + 1} von {pages} – die nächsten Einträge zeigen"));
        list.AddRange(_tail);
        return list;
    }

    private void BuildOptions(SetupStep step)
    {
        var list = _content = new List<SetupOption>();
        var tail = _tail = new List<SetupOption>();
        var back = new SetupOption("back", "↩ Zurück", "einen Schritt zurück");
        string onOff(bool v) => v ? "an" : "aus";
        switch (step)
        {
            case SetupStep.Speed:
                foreach (var p in SpeedPresets.All)
                    list.Add(new SetupOption(p.Id, p.Name, p == SpeedPresets.Slow ? "für den Anfang – jedes Feld bleibt 1,6 s markiert"
                        : p == SpeedPresets.Medium ? "guter Standard – 1,0 s je Feld" : "für Geübte – 0,65 s je Feld",
                        Settings.Timing.StepMs == p.StepMs));
                tail.Add(_guided ? new SetupOption("switch", "↩ Anderer Taster", "einen anderen Taster einlernen") : back);
                break;

            case SetupStep.Style:
                list.Add(new SetupOption("hold", "Halten & Loslassen", "empfohlen: Solange der Taster gehalten wird, läuft die Markierung – loslassen nimmt, was leuchtet. Kurz tippen startet das Klicken.",
                    Settings.Timing.Style == InteractionStyle.Wortampel));
                list.Add(new SetupOption("tap", "Nur Tippen", "wenn Halten schwerfällt: Die Markierung läuft von selbst – jedes Drücken nimmt, was leuchtet.",
                    Settings.Timing.Style == InteractionStyle.Tap));
                tail.Add(back);
                break;

            case SetupStep.TourRule:
                list.Add(new SetupOption("next", "Verstanden – weiter ▸", "jetzt drücken, solange dieses Feld leuchtet"));
                list.Add(new SetupOption("again", "Noch einmal zeigen", "die Markierung läuft dann noch eine Runde"));
                break;

            case SetupStep.TourClick:
                list.Add(new SetupOption("after", "Nach dem Zielen", Settings.Timing.Style == InteractionStyle.Wortampel
                        ? "empfohlen: am Ziel kurz drücken = Linksklick – halten: Rechtsklick, Doppelklick, Ziehen …"
                        : "empfohlen: am Ziel laufen Linksklick, Rechtsklick, Doppelklick … – drücken nimmt",
                    Settings.Mouse.ClickChoice));
                list.Add(new SetupOption("before", "Vorher im Menü", "Klickart zuerst wählen, dann wird am Ziel sofort geklickt – ein Druck weniger",
                    !Settings.Mouse.ClickChoice));
                tail.Add(back);
                break;

            case SetupStep.TourScroll:
            case SetupStep.TourHide:
                list.Add(new SetupOption("next", "Weiter ▸", Step == SetupStep.TourHide ? "zum letzten Schritt" : "zum Schreiben"));
                tail.Add(back);
                break;

            case SetupStep.TourWrite:
                list.Add(new SetupOption(nameof(KeyboardKind.Wortampel), "Wortampel", "empfohlen: Farbe, Taste, Buchstabe – die wenigsten Schritte",
                    Settings.Keyboard.Kind == KeyboardKind.Wortampel));
                list.Add(new SetupOption(nameof(KeyboardKind.Qwertz), "QWERTZ", "die gewohnte Computertastatur – Reihe für Reihe",
                    Settings.Keyboard.Kind == KeyboardKind.Qwertz));
                list.Add(new SetupOption(nameof(KeyboardKind.Morse), "Morse", "kurz = Punkt, lang = Strich – ohne auf die Markierung zu warten",
                    Settings.Keyboard.Kind == KeyboardKind.Morse));
                list.Add(new SetupOption("try", "Ausprobieren", "selbst „hallo“ schreiben – mit jeder der drei Tastaturen"));
                tail.Add(back);
                break;

            case SetupStep.TourWords:
                list.Add(new SetupOption("words-on", "Wortvorschläge an", "empfohlen – spart viele Buchstaben", Settings.Keyboard.WordPrediction));
                list.Add(new SetupOption("words-off", "Aus", "nur Buchstaben", !Settings.Keyboard.WordPrediction));
                tail.Add(back);
                break;

            case SetupStep.KeyboardKind:
                list.Add(new SetupOption(nameof(KeyboardKind.Wortampel), "Wortampel", "Farbe, Taste, Buchstabe – die wenigsten Schritte",
                    Settings.Keyboard.Kind == KeyboardKind.Wortampel));
                list.Add(new SetupOption(nameof(KeyboardKind.Qwertz), "QWERTZ", "die gewohnte Computertastatur – erst die Reihe, dann die Taste",
                    Settings.Keyboard.Kind == KeyboardKind.Qwertz));
                list.Add(new SetupOption(nameof(KeyboardKind.Morse), "Morse", "kurz drücken = Punkt, lang = Strich, Pause schreibt",
                    Settings.Keyboard.Kind == KeyboardKind.Morse));
                tail.Add(back);
                break;

            case SetupStep.Autostart:
                list.Add(new SetupOption("yes", "Ja", "empfohlen", Settings.General.Autostart));
                list.Add(new SetupOption("no", "Nein", "Mouse Scan wird von Hand gestartet", !Settings.General.Autostart));
                tail.Add(back);
                break;

            case SetupStep.Done:
                list.Add(new SetupOption("go", "✓ Los geht's", "die Einstellungen speichern und anfangen"));
                list.Add(new SetupOption("customize", "Anpassen …", "Tempo für jeden Bereich, Reihenfolge und Auswahl der Menüeinträge"));
                list.Add(new SetupOption("restart", "↺ Nochmal von vorn", "die Auswahl noch einmal durchgehen"));
                break;

            case SetupStep.Hub:
                list.Add(new SetupOption("tempo", "Tempo", "wie schnell die Markierung läuft – für jeden Bereich einzeln, mit Vorschau"));
                list.Add(new SetupOption("menus", "Menüs", "Reihenfolge ändern, Einträge herausnehmen oder neue aufnehmen"));
                list.Add(new SetupOption("style", "Bedienung", Settings.Timing.Style == InteractionStyle.Wortampel
                    ? "jetzt: Halten & Loslassen" : "jetzt: Nur Tippen"));
                list.Add(new SetupOption("extras", "Klicken", "Klick-Auswahl, Mauszeiger folgt der Linie, Ziel-Magnet"));
                list.Add(new SetupOption("keyboard", "Schreiben", "jetzt: " + KindName(Settings.Keyboard.Kind)));
                list.Add(new SetupOption("tour", "Einführung", "alles noch einmal Schritt für Schritt – mit bewegten Bildern"));
                list.Add(new SetupOption("autostart", OnMac ? "Start beim Anmelden" : "Start mit Windows", "jetzt: " + (Settings.General.Autostart ? "ja" : "nein")));
                list.Add(new SetupOption("switch", "Anderer Taster", "jetzt: " + Settings.Switch.DisplayName));
                tail.Add(new SetupOption("go", "✓ Fertig", "die Einstellungen speichern"));
                if (_allowCancel) tail.Add(new SetupOption("cancel", "✕ Abbrechen", "nichts ändern und zurück"));
                break;

            case SetupStep.Tempo:
                var preset = SpeedPresets.All.FirstOrDefault(p => p.StepMs == Settings.Timing.StepMs);
                list.Add(new SetupOption("base", "Grundtempo", $"{preset?.Name ?? "eigener Wert"} – {Seconds(Settings.Timing.StepMs)} je Feld. Gilt für alles."));
                foreach (var a in TempoArea.All)
                {
                    // Die Klick-Auswahl gibt es nur, wenn die Klickart nach dem Zielen gewählt wird.
                    if (a.Id == "choice" && !Settings.Mouse.ClickChoice) continue;
                    list.Add(new SetupOption(a.Id, a.Title, $"{a.Value(Settings)}  ·  {a.About}"));
                }
                tail.Add(back);
                break;

            case SetupStep.TempoTune:
                list.Add(new SetupOption("ok", "✓ Passt so", "zurück zu den Bereichen"));
                list.Add(new SetupOption("faster", "▲ Schneller", "eine Stufe schneller – noch einmal drücken stellt weiter"));
                list.Add(new SetupOption("slower", "▼ Langsamer", "eine Stufe langsamer"));
                break;

            case SetupStep.Menus:
                list.Add(new SetupOption("main", MenuName("main"), Labels("main")));
                list.Add(new SetupOption("more", MenuName("more"), Labels("more")));
                if (Settings.Mouse.ClickChoice)
                    list.Add(new SetupOption("choice", MenuName("choice"), Labels("choice")));
                list.Add(new SetupOption("reset", "↺ Standard", "alle Menüs wieder so wie am Anfang"));
                tail.Add(back);
                break;

            case SetupStep.MenuEdit:
                foreach (var id in MenuList(_menu))
                    if (EntryOf(_menu, id) is { } e) list.Add(new SetupOption("e:" + id, e.Label, e.Description));
                if (MenuList(_menu).Count < MenuMax(_menu) && Catalog(_menu).Any(e => !MenuList(_menu).Contains(e.Id)))
                    tail.Add(new SetupOption("add", "＋ Hinzufügen", "einen weiteren Eintrag aus der Auswahl aufnehmen"));
                tail.Add(new SetupOption("back", "✓ Fertig", "zurück zu den Menüs"));
                break;

            case SetupStep.MenuItem:
            {
                var entries = MenuList(_menu);
                int at = entries.IndexOf(_entry);
                if (at > 0) list.Add(new SetupOption("up", "◀ Nach vorn", "eine Stelle früher – noch einmal drücken schiebt weiter"));
                if (at >= 0 && at < entries.Count - 1) list.Add(new SetupOption("down", "▶ Nach hinten", "eine Stelle später"));
                if (_menu == "main") list.Add(new SetupOption("move", "→ Nach „Mehr …“", "in die Liste „Mehr …“ verschieben"));
                if (_menu == "more") list.Add(new SetupOption("move", "→ In die Hauptauswahl", "in die Auswahl verschieben, die zuerst läuft"));
                // „Einrichten“ muss erreichbar bleiben – sonst ließe sich nichts mehr zurückstellen.
                if (_entry != MenuCatalog.Setup || _menu == "choice")
                    list.Add(new SetupOption("remove", "✕ Herausnehmen", "aus dem Menü entfernen – lässt sich jederzeit wieder aufnehmen"));
                tail.Add(new SetupOption("back", "✓ Fertig", "zurück zum Menü"));
                break;
            }

            case SetupStep.MenuAdd:
                foreach (var e in Catalog(_menu))
                {
                    if (MenuList(_menu).Contains(e.Id)) continue;
                    bool elsewhere = _menu != "choice" && MenuList(_menu == "main" ? "more" : "main").Contains(e.Id);
                    list.Add(new SetupOption("a:" + e.Id, e.Label, e.Description
                        + (elsewhere ? $"  (steht jetzt unter „{MenuName(_menu == "main" ? "more" : "main")}“ und zieht um)" : "")));
                }
                tail.Add(back);
                break;

            case SetupStep.Extras:
                list.Add(new SetupOption("choice", "Klickart wählen: " + (Settings.Mouse.ClickChoice ? "nach dem Zielen" : "vorher"),
                    Settings.Mouse.ClickChoice
                        ? Settings.Timing.Style == InteractionStyle.Wortampel
                            ? "Jetzt: Erst zielen – der Mauszeiger bleibt am Ziel. Dann noch einmal drücken: kurz klickt links, gedrückt halten zeigt Rechtsklick · Doppelklick … Drücken stellt um auf „vorher“."
                            : "Jetzt: Erst zielen – am Ziel laufen Linksklick · Rechtsklick · Doppelklick …, Drücken nimmt. Drücken stellt um auf „vorher“."
                        : "Jetzt: Die Klickart steht im Menü (Doppelklick, Rechtsklick …), nach der zweiten Linie wird sofort geklickt. Drücken stellt um auf „nach dem Zielen“."));
                list.Add(new SetupOption("hover", "Zeiger folgt der Linie: " + onOff(Settings.Mouse.HoverFollow),
                    "Der Mauszeiger läuft mit – Webseiten zeigen, was unter ihm liegt (Vorschau, Menüs, Bedienleiste von Videos)."));
                list.Add(new SetupOption("magnet", "Ziel-Magnet: " + onOff(Settings.Mouse.TargetMagnet),
                    "Knöpfe, Links und Felder knapp neben dem gewählten Punkt werden sicher getroffen."));
                tail.Add(back);
                break;
        }
    }
}
