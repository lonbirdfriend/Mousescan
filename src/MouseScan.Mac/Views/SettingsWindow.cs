using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using MouseScan.Core.Keyboard;
using MouseScan.Core.Mouse;
using MouseScan.Core.Scanning;
using MouseScan.Core.Settings;
using MouseScan.Core.Setup;
using MouseScan.Mac.Platform;
using MouseScan.Mac.Services;

namespace MouseScan.Mac.Views;

/// <summary>Einstellungen für Assistierende. Arbeitet auf einer Kopie, gespeichert wird erst mit „Speichern“.</summary>
internal sealed partial class SettingsWindow : Window
{
    private readonly AppSettings _s;
    private readonly ISwitchHub _hub;
    private readonly IReadOnlyList<KeyboardLayout> _layouts;
    private readonly Action<AppSettings> _apply;
    private readonly List<Action> _refresh = new();
    private readonly List<Action> _tempoRefresh = new();
    private readonly Ellipse _lamp = new() { Width = 26, Height = 26, Fill = Ui.LampOff, Stroke = Brushes.Gray, StrokeThickness = 1 };
    private readonly DispatcherTimer _lampTimer;
    private readonly TabControl _tabs;
    private TextBlock _switchName = null!;

    public SettingsWindow(AppSettings working, IReadOnlyList<KeyboardLayout> layouts, ISwitchHub hub, Action<AppSettings> apply,
        MouseScan.Core.Input.InputRouter? router = null, IReadOnlyList<LayoutProblem>? layoutProblems = null)
    {
        _s = working;
        _hub = hub;
        _layouts = layouts;
        _apply = apply;
        _router = router ?? new MouseScan.Core.Input.InputRouter(working.Controllers);
        _layoutProblems = layoutProblems ?? Array.Empty<LayoutProblem>();

        Title = "Mouse Scan – Einstellungen";
        Width = 820;
        Height = 720;
        MinWidth = 600;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontSize = 15;
        Topmost = true;

        _tabs = new TabControl { Margin = new Thickness(10) };
        _tabs.Items.Add(Tab("Taster", BuildSwitch()));
        _tabs.Items.Add(Tab("Bedienung & Tempo", BuildTiming()));
        _tabs.Items.Add(Tab("Tastatur", BuildKeyboard()));
        _tabs.Items.Add(Tab("Geräte", BuildDevices()));
        _tabs.Items.Add(Tab("Klicken", BuildMouse()));
        _tabs.Items.Add(Tab("Menüs", BuildMenus()));
        _tabs.Items.Add(Tab("Rückmeldung", BuildFeedback()));
        _tabs.Items.Add(Tab("Allgemein & Updates", BuildGeneral()));
        _tabs.Items.Add(Tab("Hilfe", BuildHelp()));

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(10, 0, 10, 12) };
        var reset = Btn("Standardwerte", async () =>
        {
            if (!await Confirm("Alle Einstellungen außer dem Taster auf Standard zurücksetzen?")) return;
            var d = new AppSettings();
            _s.Timing = d.Timing; _s.Keyboard = d.Keyboard; _s.Mouse = d.Mouse; _s.Feedback = d.Feedback;
            _s.Tempo = d.Tempo; _s.Menus = d.Menus;
            Refresh();
        });
        reset.Margin = new Thickness(0, 0, 40, 0);
        buttons.Children.Add(reset);
        buttons.Children.Add(Btn("Abbrechen", Close));
        var save = Btn("Speichern", () => { _apply(_s); Close(); });
        save.IsDefault = true;
        save.FontWeight = FontWeight.Bold;
        buttons.Children.Add(save);

        var root = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(_tabs);
        Content = root;

        Refresh();

        _lampTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        _lampTimer.Tick += (_, _) => _lamp.Fill = _hub.RawDown ? Ui.LampOn : Ui.LampOff;
        _lampTimer.Start();
        // Offene Einstellungen pausieren den Taster. Damit niemand ausgesperrt bleibt,
        // schließt sich das Fenster nach 10 Minuten ohne Maus/Tastatur von selbst (ohne zu speichern).
        var lastActivity = DateTime.Now;
        AddHandler(PointerMovedEvent, (_, _) => lastActivity = DateTime.Now, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, (_, _) => lastActivity = DateTime.Now, RoutingStrategies.Tunnel);
        var idle = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        idle.Tick += (_, _) => { if ((DateTime.Now - lastActivity).TotalMinutes >= 10) Close(); };
        idle.Start();
        Closed += (_, _) => { _lampTimer.Stop(); idle.Stop(); _hub.CancelLearn(); StopDevices(); };
    }

    /// <summary>Gewählter Reiter (0 = Taster, 2 = Tastatur, 3 = Geräte … 8 = Hilfe).</summary>
    public int SelectedTab
    {
        get => _tabs.SelectedIndex;
        set => _tabs.SelectedIndex = value;
    }

    private void Refresh() { foreach (var r in _refresh) r(); }
    /// <summary>Das Grundtempo hat sich geändert: Die Millisekunden an den Bereichen neu anzeigen.</summary>
    private void RefreshTempo() { foreach (var r in _tempoRefresh) r(); }

    // ---------------------------------------------------------------- Tabs

    private Control BuildSwitch()
    {
        var p = Page("Welcher Taster bedient Mouse Scan?",
            "Die meisten Taster-Interfaces (USB) senden eine Taste wie Leertaste oder Enter. Ebenso möglich: eine Maustaste.");

        _switchName = new TextBlock { FontSize = 20, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center };
        _refresh.Add(() => _switchName.Text = _s.Switch.DisplayName);
        var learnStatus = new TextBlock { Foreground = Brushes.DarkGreen, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
        var learn = Btn("Taster einlernen …", () =>
        {
            learnStatus.Text = "Jetzt den Taster einmal drücken …";
            _hub.BeginLearn(l =>
            {
                _s.Switch.Source = l.Kind;
                if (l.Kind == SwitchSourceKind.Keyboard) _s.Switch.VirtualKey = l.Code;
                if (l.Kind == SwitchSourceKind.MouseButton) _s.Switch.MouseButton = (MouseButtonKind)l.Code;
                _s.Switch.DisplayName = l.DisplayName;
                _hub.ApplySettings(_s);   // sofort aktiv: wird unterdrückt und löst im Dialog keine Knöpfe aus
                bool common = l.Kind == SwitchSourceKind.Keyboard && IsCommonKey(l.Code);
                bool rightMouse = l.Kind == SwitchSourceKind.MouseButton && l.Code == (int)MouseButtonKind.Right;
                learnStatus.Text = $"Erkannt: {l.DisplayName}. Mit „Speichern“ übernehmen."
                    + (common ? "\nHinweis: Diese Taste wird dann auch auf der normalen Tastatur abgefangen – besser F13–F19 am Interface einstellen." : "")
                    + (rightMouse ? "\nHinweis: Die rechte Maustaste wird dann überall abgefangen – besser Maustaste 4/5 oder Mitte." : "");
                Refresh();
            });
        });

        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        row.Children.Add(new TextBlock { Text = "Aktuell: ", VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(_switchName);
        learn.Margin = new Thickness(24, 0, 0, 0);
        row.Children.Add(learn);
        p.Children.Add(row);
        p.Children.Add(learnStatus);

        var test = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 8) };
        test.Children.Add(_lamp);
        test.Children.Add(new TextBlock
        {
            Text = "  Test: leuchtet grün, solange der Taster gedrückt ist.",
            VerticalAlignment = VerticalAlignment.Center,
        });
        p.Children.Add(test);

        // macOS: Taste oder Maustaste (Gamepads gibt es in der Mac-Version nicht).
        Combo(p, "Quelle", new[]
        {
            (SwitchSourceKind.Keyboard, "Tastatur-Taste"),
            (SwitchSourceKind.MouseButton, "Maustaste"),
        }, () => _s.Switch.Source, v => _s.Switch.Source = v);
        Combo(p, "Maustaste (falls Quelle = Maustaste)", new[]
        {
            (MouseButtonKind.Middle, "Mitte"), (MouseButtonKind.Right, "Rechts"),
            (MouseButtonKind.X1, "Taste 4 (zurück)"), (MouseButtonKind.X2, "Taste 5 (vor)"), (MouseButtonKind.Left, "Links (nicht empfohlen)"),
        }, () => _s.Switch.MouseButton, v => _s.Switch.MouseButton = v);
        Check(p, "Tastersignal vor anderen Programmen verbergen", "Empfohlen. Sonst tippt z. B. ein Leertasten-Taster nebenbei Leerzeichen.",
            () => _s.Switch.SuppressSwitchInput, v => _s.Switch.SuppressSwitchInput = v);
        Check(p, "Simulierte Tastendrücke anderer Programme akzeptieren",
            "Nötig für Software-Schalter, z. B. Blinzeln, Kamera- oder Sprachschalter.",
            () => _s.Switch.AcceptInjected, v => _s.Switch.AcceptInjected = v);
        // TODO Mac: Nur behalten, wenn MacApp die Schnittstelle („--signal“) auch unter macOS anbietet.
        Check(p, "Schnittstelle für andere Programme („MouseScan.Switch“)",
            "Erlaubt z. B. „MouseScan --signal tap“, Kurzbefehle, Stream Deck oder Arduino-Brücken. Nur lokal für diesen Benutzer. Änderung wirkt nach Neustart.",
            () => _s.Switch.EnablePipe, v => _s.Switch.EnablePipe = v);
        return Scroll(p);
    }

    /// <summary>Taste, die man auf der normalen Tastatur braucht (Leertaste, Zeilenschalter, Löschen)?</summary>
    // TODO Mac: setzt voraus, dass der Taster-Dienst macOS-Tastencodes liefert (kVK_Space, kVK_Return, kVK_Delete).
    private static bool IsCommonKey(int code) => code is 0x31 or 0x24 or 0x33;

    private Control BuildTiming()
    {
        var p = Page("Bedienung & Tempo", "Lieber zu langsam beginnen und schrittweise schneller werden. Ein guter Startwert ist „Mittel“. "
            + "Mit dem Taster geht das auch: „Mehr …“ → „Einrichten“ → „Tempo“ – dort läuft zu jedem Bereich eine Vorschau.");
        var presets = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        presets.Children.Add(Btn("Langsam", () => { SpeedPresets.Apply(_s, SpeedPresets.Slow); Refresh(); }));
        presets.Children.Add(Btn("Mittel", () => { SpeedPresets.Apply(_s, SpeedPresets.Medium); Refresh(); }));
        presets.Children.Add(Btn("Schnell", () => { SpeedPresets.Apply(_s, SpeedPresets.Fast); Refresh(); }));
        p.Children.Add(presets);

        Combo(p, "Bedienung", new[]
        {
            (InteractionStyle.Wortampel, "Halten & Loslassen – halten lässt laufen, loslassen nimmt (empfohlen)"),
            (InteractionStyle.Tap, "Nur Tippen – läuft von selbst, drücken nimmt"),
        }, () => _s.Timing.Style, v => _s.Timing.Style = v);
        Slider(p, "Grundtempo (Scan-Takt)", "So lange bleibt jedes Feld markiert. Gilt für alles – die Bereiche unten lassen sich davon ausgehend einzeln stellen.", 300, 4000, 50, () => _s.Timing.StepMs, v => { _s.Timing.StepMs = (int)v; RefreshTempo(); }, Ms);
        Slider(p, "Kurz tippen", "Halten & Loslassen: Wer den Taster innerhalb dieser Zeit wieder loslässt, wählt das erste Feld (Klicken bzw. Befehle).", 200, 1500, 25, () => _s.Timing.TapMaxMs, v => _s.Timing.TapMaxMs = (int)v, Ms);
        Slider(p, "Ausblenden: so lange weiter halten", "Halten & Loslassen: Taster halten, bis die Markierung auf ✕ steht, und dann noch so lange weiter – Mouse Scan blendet sich aus. Nur Tippen: aus dem Ruhezustand so lange halten. Der nächste Druck blendet wieder ein. 0 = aus (dann nur über „Mehr …“).", 0, 10000, 500, () => _s.Timing.HideHoldMs, v => _s.Timing.HideHoldMs = (int)v, v => v == 0 ? "aus" : $"{v / 1000:0.#} s");

        p.Children.Add(Header("Tempo je Bereich"));
        p.Children.Add(Small("Wie lange ein Feld markiert bleibt, in Prozent des Grundtempos: 100 % = Grundtempo, kleiner = schneller. Was oft benutzt wird und vertraut ist, darf schneller laufen."));
        foreach (var area in TempoArea.All)
        {
            if (area.IsLines) continue;
            var a = area;
            int at = _refresh.Count;
            Slider(p, a.Title, a.About, TempoSettings.Min, TempoSettings.Max, 5, () => a.Percent(_s), v => a.SetPercent(_s, (int)v),
                v => $"{v:0} %  ({_s.Timing.StepMs * v / 100:0} ms)");
            _tempoRefresh.Add(_refresh[at]);
        }
        Slider(p, "Linien", "Sekunden für einmal über den ganzen Bildschirm (Linien-Scan beim Klicken).", 2, 30, 0.5, () => _s.Mouse.SweepSeconds, v => _s.Mouse.SweepSeconds = v, v => $"{v:0.0} s");

        var adv = new StackPanel { Margin = new Thickness(4, 4, 0, 0) };
        p.Children.Add(Advanced(adv));
        Slider(adv, "Zusatzzeit erstes Feld", "Das erste Feld einer Ebene bleibt um diese Zeit länger markiert – Zeit zum Orientieren.", 0, 2500, 50, () => _s.Timing.FirstItemExtraMs, v => _s.Timing.FirstItemExtraMs = (int)v, Ms);
        Slider(adv, "Durchläufe bis zum Schließen", "Wie oft ein Menü ohne Auswahl durchläuft, bevor es sich schließt.", 1, 6, 1, () => _s.Timing.Loops, v => _s.Timing.Loops = (int)v, v => $"{v:0}×");
        Slider(adv, "Reaktionsausgleich", "Standard 30 ms: genommen wird, was beim Drücken zu sehen ist. Wer oft knapp zu spät drückt, kann ihn erhöhen – dann zählt ein Druck kurz nach dem Weiterspringen noch für das vorige Feld.", 0, 600, 10, () => _s.Timing.ReactionGraceMs, v => _s.Timing.ReactionGraceMs = (int)v, Ms);
        Slider(adv, "Mindestdruckdauer", "Kürzere Berührungen werden ignoriert (hilft bei Tremor oder Spastik).", 0, 800, 25, () => _s.Timing.MinPressMs, v => _s.Timing.MinPressMs = (int)v, Ms);
        Slider(adv, "Wiederholsperre", "Erneutes Drücken kurz nach dem Loslassen wird ignoriert (Nachzucken).", 0, 1500, 25, () => _s.Timing.IgnoreRepeatMs, v => _s.Timing.IgnoreRepeatMs = (int)v, Ms);
        Slider(adv, "Entprellung", "Filtert Kontaktprellen einfacher Taster.", 0, 150, 5, () => _s.Timing.DebounceMs, v => _s.Timing.DebounceMs = (int)v, Ms);
        Slider(adv, "Wackler beim Halten überbrücken", "Öffnet der Kontakt beim Halten kurz (Zittern, alter Taster), zählt das erst nach dieser Zeit als Loslassen. Bei starkem Zittern höher stellen.",
            0, 300, 10, () => _s.Timing.ReleaseDebounceMs, v => _s.Timing.ReleaseDebounceMs = (int)v, Ms);
        Slider(adv, "Wiederholung: Verzögerung", "Löschen und Pfeile wiederholen sich beim Halten nach dieser Zeit …", 200, 2000, 50, () => _s.Timing.RepeatDelayMs, v => _s.Timing.RepeatDelayMs = (int)v, Ms);
        Slider(adv, "Wiederholung: Abstand", "… und dann in diesem Abstand.", 100, 1500, 50, () => _s.Timing.RepeatIntervalMs, v => _s.Timing.RepeatIntervalMs = (int)v, Ms);
        Slider(adv, "Linien-Scan abbrechen", "So lange in der Feinjustierung halten bricht ab, statt zu klicken.", 2000, 12000, 250, () => _s.Timing.CancelHoldMs, v => _s.Timing.CancelHoldMs = (int)v, Ms);
        return Scroll(p);
    }

    private Control BuildKeyboard()
    {
        var p = Page("Tastatur", null);
        Combo(p, "Tastaturart", new[]
        {
            (KeyboardKind.Wortampel, "Wortampel – Farbzeilen, wenige Tasten mit mehreren Buchstaben"),
            (KeyboardKind.Qwertz, "QWERTZ – die gewohnte Computertastatur, Reihe für Reihe"),
            (KeyboardKind.Morse, "Morse – kurz drücken = Punkt, lang drücken = Strich"),
        }, () => _s.Keyboard.Kind, v => _s.Keyboard.Kind = v);
        p.Children.Add(Small("Wortampel: Farbe wählen, dann die Taste, dann den Buchstaben – die wenigsten Schritte bis zu jedem Buchstaben."));
        p.Children.Add(Small("QWERTZ: Erst läuft die Reihe, dann jede Taste einzeln. Gewohnt, aber mehr Schritte."));
        p.Children.Add(Small("Morse: Ohne Warten auf eine Markierung – ein Baum zeigt, wohin Punkt und Strich führen. Kurze Pause schreibt den Buchstaben. Lange halten: Leerzeichen, Löschen, Wörter und alle anderen Befehle laufen, Loslassen nimmt."));

        Combo(p, "Layout (Wortampel und eigene Tastaturen)", LayoutStore.WortampelLayouts(_layouts)
            .Select(l => (l.Id, l.Name + (l.SourceFile != null ? "  (eigene" + (l.Author != null ? ", von " + l.Author : "") + ")" : ""))).ToArray(),
            () => _s.Keyboard.LayoutId, v => _s.Keyboard.LayoutId = v);
        CustomKeyboards(p);
        p.Children.Add(Small("Das Tempo von Zeilen, Tasten und Buchstaben steht unter „Bedienung & Tempo“."));

        Combo(p, "Morse-Tempo", MorseSettings.TempoNames, () => _s.Keyboard.Morse.Tempo, v => _s.Keyboard.Morse.Tempo = v);
        p.Children.Add(Small("Wer sicher morst, wird mit „schnell“ deutlich flotter: kürzere Striche, kürzere Pause bis zum Buchstaben. Die drei Zeiten darunter gelten nur bei „eigenes“."));
        Slider(p, "Morse (eigenes): Grenze Punkt/Strich", "Kürzer gedrückt = Punkt, länger = Strich. Ganz links = wie „kurz tippen“ unter „Bedienung & Tempo“.",
            0, 1500, 10, () => _s.Keyboard.Morse.DashMs, v => _s.Keyboard.Morse.DashMs = (int)v, v => v < 1 ? "wie kurz tippen" : Ms(v));
        Slider(p, "Morse (eigenes): Pause bis zum Buchstaben", "So lange nach dem letzten Punkt oder Strich warten, dann wird der Buchstabe geschrieben.",
            300, 5000, 50, () => _s.Keyboard.Morse.PauseMs, v => _s.Keyboard.Morse.PauseMs = (int)v, Ms);
        Slider(p, "Morse (eigenes): Halten für Befehle", "So lange gedrückt halten, dann laufen die Wortvorschläge und Befehle – sofort loslassen nimmt den ersten Vorschlag. Mitten in einem Buchstaben verwirft langes Halten stattdessen den Buchstaben.",
            500, 8000, 50, () => _s.Keyboard.Morse.CommandHoldMs, v => _s.Keyboard.Morse.CommandHoldMs = (int)v, Ms);
        Slider(p, "Morse: Wortpause", "Wer möchte: so lange nach einem Buchstaben nichts drücken, dann folgt von selbst ein Leerzeichen (wie die Wortpause beim Funken). Ganz links = aus (Vorgabe).",
            0, 10000, 250, () => _s.Keyboard.Morse.WordPauseMs, v => _s.Keyboard.Morse.WordPauseMs = (int)v, v => v < 1 ? "aus" : Ms(v));
        Check(p, "Morse: Autokorrektur", "Ein unbekanntes Wort wird am Wortende durch das wahrscheinlich gemeinte ersetzt – passend zu typischen Morsefehlern (ein Punkt zu viel, Pause zu lang). „Löschen“ direkt danach nimmt es zurück.",
            () => _s.Keyboard.Morse.AutoCorrect, v => _s.Keyboard.Morse.AutoCorrect = v);
        Check(p, "Wortvorschläge", "Zeigt passende Wörter als blaue Zeile über den Farbzeilen. Lernt die eigenen Wörter mit (nur auf diesem Computer).",
            () => _s.Keyboard.WordPrediction, v => _s.Keyboard.WordPrediction = v);
        Slider(p, "Anzahl Vorschläge", null, 1, 6, 1, () => _s.Keyboard.MaxSuggestions, v => _s.Keyboard.MaxSuggestions = (int)v, v => $"{v:0}");
        Check(p, "Satzanfang automatisch groß", null, () => _s.Keyboard.AutoCapitalize, v => _s.Keyboard.AutoCapitalize = v);
        Combo(p, "Farben", new[]
        {
            (ColorPalette.Classic, "Klassisch: Grün · Gelb · Rot · Grün"),
            (ColorPalette.ColorBlindSafe, "Farbenblind-sicher: Blaugrün · Gelb · Orange · Blau"),
        }, () => _s.Keyboard.Palette, v => _s.Keyboard.Palette = v);
        p.Children.Add(Small("Jede Zeile hat zusätzlich eine eigene Form (● ▲ ■ ◆), damit Farbe nie das einzige Merkmal ist."));
        Check(p, "Tasten immer in Großbuchstaben beschriften", null, () => _s.Keyboard.UpperCaseLabels, v => _s.Keyboard.UpperCaseLabels = v);
        // „Bildschirmplatz reservieren“ gibt es unter macOS nicht: Die Leiste schwebt über den Fenstern.
        Check(p, "Nach Klick in ein Textfeld automatisch Tastatur öffnen", null, () => _s.Keyboard.AutoOpenOnTextField, v => _s.Keyboard.AutoOpenOnTextField = v);
        Check(p, "Nach Enter zurück zum Klicken", "Wenn danach kein Eingabefeld mehr aktiv ist – z. B. nach dem Absenden einer Suche im Internet.", () => _s.Keyboard.AutoReturnAfterEnter, v => _s.Keyboard.AutoReturnAfterEnter = v);
        Check(p, "Tastatur oben statt unten anzeigen", null, () => _s.Keyboard.DockTop, v => _s.Keyboard.DockTop = v);
        Slider(p, "Höhe der Tastatur", null, 20, 70, 1, () => _s.Keyboard.HeightPercent, v => _s.Keyboard.HeightPercent = (int)v, v => $"{v:0} % des Bildschirms");
        return Scroll(p);
    }

    private Control BuildMouse()
    {
        var p = Page("Klicken & Scrollen", "Eine senkrechte Linie läuft über den Bildschirm – Drücken hält sie genau dort an. Dann läuft eine waagerechte Linie – Drücken hält auch sie an. War eine Linie schon zu weit: gedrückt halten, dann läuft sie langsam zurück. (Das Tempo der Linien steht unter „Bedienung & Tempo“.)");
        Combo(p, "Klickart wählen", new[]
        {
            (true, "Nach dem Zielen – am Ziel noch einmal drücken"),
            (false, "Vorher – im Menü, dann wird sofort geklickt"),
        }, () => _s.Mouse.ClickChoice, v => _s.Mouse.ClickChoice = v);
        p.Children.Add(Small("Nach dem Zielen: Der Mauszeiger bleibt am Ziel stehen. Noch einmal kurz drücken klickt links; gedrückt halten lässt Linksklick · Rechtsklick · Doppelklick · Ziehen … laufen, Loslassen nimmt, was leuchtet (Einträge: Reiter „Menüs“)."));
        p.Children.Add(Small("Vorher: Doppelklick, Rechtsklick und Ziehen werden im Menü gewählt; nach der zweiten Linie wird sofort geklickt – ein Druck weniger je Klick."));
        Check(p, "Mauszeiger folgt der Linie (Hover)", "Der Mauszeiger läuft mit der zweiten Linie mit. Webseiten und Programme zeigen dann, was unter ihm liegt – Vorschaubilder, aufklappende Menüs, die Bedienleiste eines Videos.",
            () => _s.Mouse.HoverFollow, v => _s.Mouse.HoverFollow = v);
        Check(p, "Ziel-Magnet", "Knöpfe, Links und Eingabefelder knapp neben dem gewählten Punkt werden umrahmt und sicher getroffen. Liegt der Punkt schon in einem Feld, bleibt er dort. Nach dem Feinstellen einer Linie zieht der Magnet nur noch ganz knapp – so ist jede Stelle erreichbar.", () => _s.Mouse.TargetMagnet, v => _s.Mouse.TargetMagnet = v);
        Slider(p, "Scroll-Schritt", "So weit bewegt ein Schritt im Scroll-Modus die Seite (4 ≈ eine halbe Bildschirmseite).", 1, 12, 1, () => _s.Mouse.ScrollNotches, v => _s.Mouse.ScrollNotches = (int)v, v => $"{v:0}");
        Slider(p, "Linienstärke", null, 2, 16, 1, () => _s.Mouse.LineThickness, v => _s.Mouse.LineThickness = (int)v, v => $"{v:0} px");

        var adv = new StackPanel { Margin = new Thickness(4, 4, 0, 0) };
        p.Children.Add(Advanced(adv));
        Slider(adv, "Umkreis des Ziel-Magneten", null, 0, 60, 2, () => _s.Mouse.MagnetRadiusPx, v => _s.Mouse.MagnetRadiusPx = (int)v, v => $"{v:0} px");
        Slider(adv, "Tempo beim Zurücklaufen", "Wie schnell die stehende Linie zurückläuft, solange gehalten wird – relativ zur normalen Geschwindigkeit.", 0.05, 1, 0.05, () => _s.Mouse.FineSpeedFactor, v => _s.Mouse.FineSpeedFactor = v, v => $"{v * 100:0} %");
        return Scroll(p);
    }

    // ---------------------------------------------------------------- Menüs

    private Control BuildMenus()
    {
        var p = Page("Menüs anpassen", "Reihenfolge ändern, Einträge herausnehmen oder neue aufnehmen – so wird Mouse Scan zum eigenen Werkzeug. "
            + "Mit dem Taster geht das auch: „Mehr …“ → „Einrichten“ → „Menüs“.");
        MenuEditor(p, "Hauptauswahl", "Läuft, sobald der Taster gedrückt wird. Fest: „Klicken“ vorn (kurz tippen), „Mehr …“ am Ende. Was oft gebraucht wird, gehört nach vorn.",
            () => _s.Menus.Main, () => _s.Menus.More, MenuCatalog.Actions, MenuSettings.MaxMain);
        MenuEditor(p, "Mehr …", "Läuft von selbst – Platz für alles, was seltener gebraucht wird.",
            () => _s.Menus.More, () => _s.Menus.Main, MenuCatalog.Actions, MenuSettings.MaxMore);
        MenuEditor(p, "Klick-Auswahl", "Läuft am Ziel, nach den beiden Linien (Klickart „nach dem Zielen“). Fest: „Linksklick“ vorn.",
            () => _s.Menus.Choice, null, MenuCatalog.Clicks, MenuSettings.MaxChoice);
        var reset = Btn("Menüs auf Standard zurücksetzen", () => { _s.Menus = new MenuSettings(); Refresh(); });
        reset.HorizontalAlignment = HorizontalAlignment.Left;
        reset.Margin = new Thickness(0, 18, 0, 0);
        p.Children.Add(reset);
        return Scroll(p);
    }

    /// <summary>Ein Menü: Liste der Einträge mit ▲ ▼ Herausnehmen, darunter die Auswahl zum Hinzufügen (mit Beschreibung).</summary>
    /// <param name="other">Das Menü, aus dem ein Eintrag beim Hinzufügen umzieht (jeder Eintrag steht nur an einer Stelle).</param>
    private void MenuEditor(Panel p, string title, string hint, Func<List<string>> list, Func<List<string>>? other,
        IReadOnlyList<MenuEntry> catalog, int max)
    {
        p.Children.Add(Header(title));
        p.Children.Add(Small(hint));
        var box = new ListBox { Height = 150, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), Background = Brushes.White };
        // Fluent-Zeilen sind hoch – kompakt wie eine Liste im Dialog, damit mehr Einträge zu sehen sind.
        box.Styles.Add(new Style(x => x.OfType<ListBoxItem>())
        {
            Setters = { new Setter(TemplatedControl.PaddingProperty, new Thickness(8, 3, 8, 3)), new Setter(Layoutable.MinHeightProperty, 0d) },
        });
        var add = new ComboBox { MinWidth = 420 };

        void Sync(string? select = null)
        {
            box.Items.Clear();
            foreach (var id in list())
                if (catalog.FirstOrDefault(e => e.Id == id) is { } e)
                    box.Items.Add(new ComboEntry<string>(id, $"{e.Label}  –  {e.Description}"));
            foreach (var it in box.Items.OfType<ComboEntry<string>>())
                if (it.Value == select) box.SelectedItem = it;
            add.Items.Clear();
            foreach (var e in catalog)
                if (!list().Contains(e.Id))
                    add.Items.Add(new ComboEntry<string>(e.Id, $"{e.Label}  –  {e.Description}"));
            if (add.Items.Count > 0) add.SelectedIndex = 0;
        }
        void Changed(string? select)
        {
            _s.Menus.Normalize();
            Refresh();                       // die anderen Menüs zeigen den Umzug sofort
            Sync(select);
        }
        void Move(int by)
        {
            if (box.SelectedItem is not ComboEntry<string> sel) return;
            var l = list();
            int at = l.IndexOf(sel.Value), to = at + by;
            if (at < 0 || to < 0 || to >= l.Count) return;
            (l[at], l[to]) = (l[to], l[at]);
            Changed(sel.Value);
        }
        _refresh.Add(() => Sync((box.SelectedItem as ComboEntry<string>)?.Value));

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        buttons.Children.Add(Btn("▲ Nach vorn", () => Move(-1)));
        buttons.Children.Add(Btn("▼ Nach hinten", () => Move(1)));
        buttons.Children.Add(Btn("Herausnehmen", () =>
        {
            if (box.SelectedItem is not ComboEntry<string> sel) return;
            list().Remove(sel.Value);
            Changed(null);
        }));
        var addRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        addRow.Children.Add(add);
        var addBtn = Btn("＋ Hinzufügen", () =>
        {
            if (add.SelectedItem is not ComboEntry<string> sel || list().Count >= max) return;
            other?.Invoke().Remove(sel.Value);
            list().Add(sel.Value);
            Changed(sel.Value);
        });
        addBtn.Margin = new Thickness(8, 0, 0, 0);
        addRow.Children.Add(addBtn);

        p.Children.Add(box);
        p.Children.Add(buttons);
        p.Children.Add(addRow);
    }

    private Control BuildFeedback()
    {
        var p = Page("Rückmeldung", null);
        Check(p, "Töne", "Kurzer Ton bei jedem Schritt, Doppelton bei Auswahl.", () => _s.Feedback.Sounds, v => _s.Feedback.Sounds = v);
        Check(p, "Sprachausgabe (auditives Scannen)", "Liest jedes markierte Element vor. Für Menschen mit Sehbeeinträchtigung. Nutzt die Stimmen von macOS.",
            () => _s.Feedback.Speech, v => _s.Feedback.Speech = v);
        Check(p, "Bedienhinweise anzeigen", "z. B. „weiter halten … loslassen nimmt, was leuchtet“.", () => _s.Feedback.ShowHints, v => _s.Feedback.ShowHints = v);
        return Scroll(p);
    }

    private Control BuildGeneral()
    {
        var p = Page("Allgemein", null);
        Combo(p, "Beim Start", new[] { (StartMode.Mouse, "Klicken"), (StartMode.Keyboard, "Schreiben") },
            () => _s.General.StartMode, v => _s.General.StartMode = v);
        Check(p, "Beim Anmelden starten", null, () => _s.General.Autostart, v => _s.General.Autostart = v);
        Check(p, "Bei Vollbild automatisch ausblenden", "Startet ein Programm im Vollbild (Film, Präsentation, Spiel), blendet sich Mouse Scan einmal aus. Ein Tasterdruck holt es zurück.",
            () => _s.General.HideOnFullscreen, v => _s.General.HideOnFullscreen = v);
        Combo(p, "Darstellung", new[] { (ThemeKind.Dark, "Dunkel"), (ThemeKind.Light, "Hell") }, () => _s.General.Theme, v => _s.General.Theme = v);
        Slider(p, "Pause endet automatisch nach", "Damit niemand ausgesperrt bleibt, wenn die Pause vergessen wird. 0 = nie.", 0, 60, 1, () => _s.General.AutoResumeMinutes, v => _s.General.AutoResumeMinutes = (int)v, v => v == 0 ? "nie" : $"{v:0} min");

        p.Children.Add(Header("Updates"));
        Check(p, "Automatisch nach Updates suchen", "Updates werden im Hintergrund geladen und beim nächsten Start von Mouse Scan installiert – nie mitten in der Bedienung.",
            () => _s.Update.Enabled, v => _s.Update.Enabled = v);
        Check(p, "Vorabversionen (Beta) erhalten", null, () => _s.Update.Prerelease, v => _s.Update.Prerelease = v);
        p.Children.Add(Small("Update-Quelle (leer = Standard; sonst GitHub-Repository, Ordner oder Web-Adresse mit dem Update-Feed):"));
        var repo = new TextBox { Margin = new Thickness(0, 4, 0, 4) };
        _refresh.Add(() => repo.Text = _s.Update.RepoUrl);
        repo.TextChanged += (_, _) => _s.Update.RepoUrl = repo.Text ?? "";
        p.Children.Add(repo);
        p.Children.Add(Small($"Standard dieser Version: {(string.IsNullOrEmpty(UpdateService.BuiltInRepoUrl) ? "(keiner)" : UpdateService.BuiltInRepoUrl)}"));
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        p.Children.Add(BtnLeft("Jetzt nach Updates suchen", async () =>
        {
            status.Text = "Suche …";
            status.Text = await UpdateService.CheckAndDownloadAsync(_s, interactive: true) ?? "";
        }));
        p.Children.Add(status);

        p.Children.Add(Header("Info"));
        p.Children.Add(Small($"Version {UpdateService.CurrentVersion}"));
        var open = Btn("Datenordner öffnen (Einstellungen, Wörter, Layouts, Logs)", OpenDataDir);
        open.HorizontalAlignment = HorizontalAlignment.Left;
        open.Margin = new Thickness(0, 4, 8, 0);
        p.Children.Add(open);
        return Scroll(p);
    }

    /// <summary>Datenordner im Finder (bzw. beim Ausprobieren unter Windows im Explorer) zeigen.</summary>
    private static void OpenDataDir()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataDir);
            var psi = new ProcessStartInfo(OperatingSystem.IsMacOS() ? "open" : "explorer.exe") { UseShellExecute = false };
            psi.ArgumentList.Add(AppPaths.DataDir);
            Process.Start(psi);
        }
        catch (Exception ex)
        {
            Log.Error("Datenordner öffnen", ex);
        }
    }

    private Control BuildHelp()
    {
        var p = Page("Kurzanleitung", "Gilt für die gespeicherten Einstellungen.");
        p.Children.Add(new TextBlock { Text = HelpText.Gestures(_s), TextWrapping = TextWrapping.Wrap, FontSize = 15, LineHeight = 22 });
        return Scroll(p);
    }

    // ---------------------------------------------------------------- Bausteine

    private static TabItem Tab(string title, Control content) => new()
    {
        Header = title, Content = content, Padding = new Thickness(10, 4, 10, 4), FontSize = 15, MinHeight = 34,
    };

    private static ScrollViewer Scroll(Control e) => new()
    {
        Content = e, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
    };

    private static string Ms(double v) => $"{v:0} ms";

    private static StackPanel Page(string title, string? intro)
    {
        var p = new StackPanel { Margin = new Thickness(18) };
        p.Children.Add(new TextBlock { Text = title, FontSize = 22, FontWeight = FontWeight.Bold, Margin = new Thickness(0, 0, 0, 6) });
        if (intro != null) p.Children.Add(new TextBlock { Text = intro, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, Margin = new Thickness(0, 0, 0, 12) });
        return p;
    }

    private static Expander Advanced(Control content) => new()
    {
        Header = new TextBlock { Text = "Feineinstellungen (selten nötig)", FontWeight = FontWeight.SemiBold },
        Content = content, Margin = new Thickness(0, 18, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch,
    };

    private static TextBlock Header(string t) => new() { Text = t, FontSize = 18, FontWeight = FontWeight.Bold, Margin = new Thickness(0, 18, 0, 6) };
    private static TextBlock Small(string t) => new() { Text = t, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, FontSize = 13, Margin = new Thickness(0, 2, 0, 6) };

    private static Button Btn(string text, Action onClick)
    {
        var b = new Button { Content = text, Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 8, 0), MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        b.Click += (_, _) => onClick();
        return b;
    }

    private static Button Btn(string text, Func<Task> onClick)
    {
        var b = Btn(text, () => { });
        b.Click += async (_, _) => await onClick();
        return b;
    }

    /// <summary>Knopf für längere Vorgänge: gesperrt, solange er läuft.</summary>
    private static Button BtnLeft(string text, Func<Task> onClick)
    {
        var b = new Button { Content = text, Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 4, 8, 0), HorizontalAlignment = HorizontalAlignment.Left };
        b.Click += async (_, _) => { b.IsEnabled = false; try { await onClick(); } finally { b.IsEnabled = true; } };
        return b;
    }

    /// <summary>Ja/Nein-Rückfrage (Avalonia hat kein eingebautes Meldungsfenster).</summary>
    private async Task<bool> Confirm(string question)
    {
        bool result = false;
        var dlg = new Window
        {
            Title = "Mouse Scan", SizeToContent = SizeToContent.WidthAndHeight, CanResize = false, Topmost = true,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, FontSize = 15,
        };
        var yes = new Button { Content = "Ja", IsDefault = true, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0), HorizontalContentAlignment = HorizontalAlignment.Center };
        var no = new Button { Content = "Nein", IsCancel = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        yes.Click += (_, _) => { result = true; dlg.Close(); };
        no.Click += (_, _) => dlg.Close();
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        row.Children.Add(yes);
        row.Children.Add(no);
        var stack = new StackPanel { Margin = new Thickness(22), MaxWidth = 460 };
        stack.Children.Add(new TextBlock { Text = question, TextWrapping = TextWrapping.Wrap });
        stack.Children.Add(row);
        dlg.Content = stack;
        await dlg.ShowDialog(this);
        return result;
    }

    private void Check(Panel p, string label, string? help, Func<bool> get, Action<bool> set)
    {
        var cb = new CheckBox { Content = label, Margin = new Thickness(0, 8, 0, 0), FontWeight = FontWeight.SemiBold };
        _refresh.Add(() => cb.IsChecked = get());
        cb.IsChecked = get();
        cb.IsCheckedChanged += (_, _) => set(cb.IsChecked == true);
        p.Children.Add(cb);
        if (help != null) p.Children.Add(new TextBlock { Text = help, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, FontSize = 13, Margin = new Thickness(28, 0, 0, 0) });
    }

    private void Slider(Panel p, string label, string? help, double min, double max, double step,
        Func<double> get, Action<double> set, Func<double, string> fmt)
    {
        var head = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var value = new TextBlock { FontWeight = FontWeight.Bold, MinWidth = 120, TextAlignment = TextAlignment.Right };
        DockPanel.SetDock(value, Dock.Right);
        head.Children.Add(value);
        head.Children.Add(new TextBlock { Text = label, FontWeight = FontWeight.SemiBold });
        var s = new Slider { Minimum = min, Maximum = max, TickFrequency = step, IsSnapToTickEnabled = true, SmallChange = step, LargeChange = step * 5, Margin = new Thickness(0, -6, 0, -6) };
        _refresh.Add(() => { s.Value = get(); value.Text = fmt(get()); });
        s.Value = get();
        value.Text = fmt(get());
        s.PropertyChanged += (_, e) =>
        {
            if (e.Property != RangeBase.ValueProperty) return;
            set(s.Value);
            value.Text = fmt(s.Value);
        };
        p.Children.Add(head);
        p.Children.Add(s);
        if (help != null) p.Children.Add(new TextBlock { Text = help, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, FontSize = 13 });
    }

    private void Combo<T>(Panel p, string label, (T Value, string Text)[] items, Func<T> get, Action<T> set)
    {
        var row = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var cb = new ComboBox { MinWidth = 280 };
        foreach (var it in items) cb.Items.Add(new ComboEntry<T>(it.Value, it.Text));
        void Sync()
        {
            foreach (var e in cb.Items.OfType<ComboEntry<T>>())
                if (EqualityComparer<T>.Default.Equals(e.Value, get())) cb.SelectedItem = e;
        }
        _refresh.Add(Sync);
        Sync();
        cb.SelectionChanged += (_, _) => { if (cb.SelectedItem is ComboEntry<T> e) set(e.Value); };
        DockPanel.SetDock(cb, Dock.Right);
        row.Children.Add(cb);
        row.Children.Add(new TextBlock { Text = label, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        p.Children.Add(row);
    }

    /// <summary>Eintrag für Listen und Auswahlfelder; angezeigt wird der Text.</summary>
    private sealed record ComboEntry<T>(T Value, string Text)
    {
        public override string ToString() => Text;
    }
}

internal static class HelpText
{
    /// <summary>Tastenkürzel für die Einstellungen, wie es die App registriert (steht in der Kurzanleitung).</summary>
    // TODO Mac: an das Kürzel anpassen, das MacApp tatsächlich registriert.
    public static string SettingsShortcut { get; set; } = "⌃⌥E";

    private static string S(int ms) => (ms / 1000.0).ToString("0.#", System.Globalization.CultureInfo.GetCultureInfo("de-DE")) + " s";

    /// <summary>Kurzanleitung mit den tatsächlich eingestellten Zeiten und der gewählten Bedienung.</summary>
    public static string Gestures(AppSettings s)
    {
        var t = s.Timing;
        bool hold = t.Style == InteractionStyle.Wortampel;
        string rule = hold
            ? "HALTEN & LOSLASSEN (eingestellt)\n" +
              "Jede Bewegung des Tasters nimmt, was gerade leuchtet:\n" +
              "• Taster halten → die Markierung läuft. Loslassen → nimmt das Markierte.\n" +
              "• Danach läuft die nächste Auswahl von selbst. Drücken → nimmt das Markierte.\n" +
              $"• Kurz tippen (unter {S(t.TapMaxMs)}) nimmt das erste Feld: Klicken bzw. Befehle.\n" +
              "• Läuft die Markierung beim Halten bis ans Ende, bleibt sie auf ↩ stehen – loslassen geht zurück, nichts passiert."
            : "NUR TIPPEN (eingestellt)\n" +
              "• Drücken startet. Die Markierung läuft von selbst, jedes Drücken nimmt das Markierte.\n" +
              "• Am Ende jeder Runde steht ↩ zurück bzw. ✕ schließen. Ohne Auswahl schließt sich alles nach " + t.Loops + " Runden.";
        string click = hold
            ? "• Kurz tippen: eine senkrechte Linie läuft nach rechts. Drücken hält sie an.\n"
            : "• Drücken – „Klicken“ leuchtet zuerst – noch einmal drücken: eine senkrechte Linie läuft nach rechts. Drücken hält sie an.\n";
        static string Join(IEnumerable<string> ids, IReadOnlyList<MenuEntry> catalog) =>
            string.Join(" · ", ids.Select(id => catalog.FirstOrDefault(e => e.Id == id)?.Label).Where(l => l != null));
        string main = Join(s.Menus.Main, MenuCatalog.Actions), more = Join(s.Menus.More, MenuCatalog.Actions);
        string second = s.Mouse.ClickChoice ? "Drücken hält sie an – an der Kreuzung steht das Ziel." : "Drücken klickt an der Kreuzung.";
        string choice = !s.Mouse.ClickChoice ? ""
            : hold
            ? "• Das Ziel steht, der Mauszeiger bleibt dort. Noch einmal kurz drücken = Linksklick. Gedrückt halten: Linksklick · " + Join(s.Menus.Choice, MenuCatalog.Clicks) + "\n" +
              "  laufen – Loslassen nimmt, was leuchtet (es steht auch direkt am Ziel). Auf ✕ loslassen: es wird nicht geklickt.\n" +
              $"  Ohne Druck passiert nichts; nach {s.Mouse.AimWaitSeconds} s geht es zurück in den Ruhezustand.\n"
            : "• Das Ziel steht, der Mauszeiger bleibt dort. Linksklick · " + Join(s.Menus.Choice, MenuCatalog.Clicks) + " laufen von selbst –\n" +
              "  Drücken nimmt, was leuchtet. ✕ klickt nicht.\n";
        string back = "• Die Linie bleibt genau dort stehen, wo sie beim Drücken ist. Schon zu weit? Gedrückt halten – sie läuft langsam\n" +
              $"  zurück, Loslassen übernimmt. Sehr lange halten ({S(t.CancelHoldMs)}) bricht ab.";
        string hover = s.Mouse.HoverFollow
            ? "• Der Mauszeiger läuft mit der zweiten Linie mit: Webseiten zeigen, was unter ihm liegt (Vorschau, Menüs, Bedienleiste von Videos).\n"
            : "";
        string write = hold
            ? "• Halten: Befehle (kurz) · Wörter ✎ · Grün ● · Gelb ▲ · Rot ■ · Grün ◆ laufen. Loslassen nimmt die Zeile.\n" +
              "• Die Tasten der Zeile laufen von selbst. Drücken nimmt die Taste – gedrückt halten: die Buchstaben laufen (etwas schneller). Loslassen schreibt.\n" +
              "• Kurz tippen öffnet die Befehle: Leerzeichen · Löschen · Enter · Groß · Zahlen · Zeichen · Klicken · Mehr.\n" +
              "  Leerzeichen = zweimal kurz tippen. Löschen wiederholt sich, solange gehalten wird – danach geht es wieder vorn los."
            : "• Drücken startet: Befehle · Wörter ✎ · Grün ● · Gelb ▲ · Rot ■ · Grün ◆. Drücken nimmt die Zeile, dann die Taste, dann den Buchstaben.\n" +
              "• Nach einem Buchstaben, Leerzeichen oder Löschen geht es gleich mit den Zeilen weiter.\n" +
              "• Befehle: Leerzeichen · Löschen · Enter · Groß · Zahlen · Zeichen · Klicken · Mehr.";
        if (s.Keyboard.Kind == KeyboardKind.Qwertz)
            write = hold
                ? "• Halten: Befehle (kurz) · Wörter ✎ · Zahlen · Reihe Q · Reihe A · Reihe Y · Leertaste laufen. Loslassen nimmt die Reihe.\n" +
                  "• Die Tasten der Reihe laufen von selbst. Drücken schreibt – dann geht es wieder vorn los.\n" +
                  "• ⇧ schaltet um: einmal groß → dauerhaft groß (⇪) → klein. Mit ⇧ schreiben die Zahlen ihr Zeichen (1 → !).\n" +
                  "• #+= zeigt Sonderzeichen (@ € ( ) …) – nach einem Zeichen geht es zurück zu den Buchstaben.\n" +
                  "• Kurz tippen öffnet die Befehle: Leerzeichen · Löschen · Enter · Groß · Zahlen · Zeichen · Klicken · Mehr."
                : "• Drücken startet: Befehle · Wörter ✎ · Zahlen · Reihe Q · Reihe A · Reihe Y · Leertaste. Drücken nimmt die Reihe, dann die Taste.\n" +
                  "• ⇧ schaltet um: einmal groß → dauerhaft groß (⇪) → klein. #+= zeigt Sonderzeichen.\n" +
                  "• Befehle: Leerzeichen · Löschen · Enter · Groß · Zahlen · Zeichen · Klicken · Mehr.";
        else if (s.Keyboard.Kind == KeyboardKind.Morse)
            write =
                $"• Kurz drücken (unter {S(s.Keyboard.Morse.Timings(t).Dash)}) = Punkt ·, länger = Strich −. Der Baum zeigt, wohin Punkt und Strich führen.\n" +
                $"• Nach {S(s.Keyboard.Morse.Timings(t).Pause)} Pause wird der Buchstabe geschrieben. Ein Code, den es nicht gibt, schreibt nichts.\n" +
                (s.Keyboard.Morse.WordPause(t) > 0 ? $"• Nach {S(s.Keyboard.Morse.WordPause(t))} Pause folgt von selbst ein Leerzeichen.\n" : "") +
                $"• {S(s.Keyboard.Morse.Timings(t).Command)} halten: zuerst laufen die Wortvorschläge, dann Leerzeichen · Löschen · Enter · Groß · Zahlen · Zeichen · Klicken · Mehr. Loslassen nimmt – sofort loslassen nimmt den ersten Vorschlag. Mitten in einem Buchstaben verwirft langes Halten den Buchstaben.\n" +
                "• Sechs Punkte (······) löschen das letzte Zeichen." +
                (s.Keyboard.Morse.AutoCorrect ? " Unbekannte Wörter werden korrigiert; Löschen direkt danach nimmt die Korrektur zurück.\n" : "\n") +
                "• Umlaute: ä ·−·−  ö −−−·  ü ··−−  ß ···−−··  ch −−−−. Ziffern und Satzzeichen nach dem internationalen Morsealphabet; weitere Zeichen über „Zeichen“.";
        string scroll = hold
            ? "Kurz tippen: ein Stück runter – zum Lesen einfach weitertippen. Halten: Hoch · Klicken · Andere Stelle laufen, Loslassen nimmt."
            : "Drücken startet: Runter · Hoch · Klicken · Andere Stelle. Drücken nimmt; bei Runter/Hoch bleibt die Markierung stehen – weiterdrücken scrollt weiter.";
        string hide = t.HideHoldMs == 0
            ? "über „Mehr …“ → „Ausblenden“ (die Halte-Geste ist ausgeschaltet)"
            : (hold ? $"Taster halten, bis die Markierung auf ✕ steht, und dann noch {S(t.HideHoldMs)} weiter halten (ein Balken zeigt den Fortschritt)"
                    : $"Taster aus dem Ruhezustand {S(t.HideHoldMs)} halten (ein Balken zeigt den Fortschritt)")
              + ". Oder über „Mehr …“ → „Ausblenden“";
        var text =
$"""
{rule}
Der blaue Balken am markierten Feld zeigt, wann es weiterspringt. Die Lampe leuchtet, solange der Taster gedrückt ist.

KLICKEN
{click}  Dann läuft eine waagerechte Linie nach unten. {second}
{back}
{choice}{hover}• Liegt der Punkt auf oder knapp neben einem Knopf, Link oder Feld, wird es grün umrahmt und sicher getroffen.
• Menü: Klicken · {main} · Mehr …
  (Mehr: {more}).
• Alles unter „Mehr …“ läuft von selbst – auch die Listen der Fenster und Programme: in Ruhe lesen, Drücken nimmt.
• Nach einem Klick in ein Textfeld öffnet sich die Tastatur von selbst; nach Enter geht es zurück zum Klicken.
• Die Menüleiste oben und das Dock lassen sich ganz normal anklicken – die Leiste von Mouse Scan schwebt über den Fenstern.

SCROLLEN
• „Scrollen“ im Menü öffnet den Scroll-Modus. Das Zeichen ⇕ zeigt, wo gescrollt wird (Mitte des aktiven Fensters).
• {scroll}
• „Klicken“ führt zurück zum Klick-Modus. „Andere Stelle“ wählt mit den Linien, wo gescrollt wird (z. B. eine Liste am Rand).

SCHREIBEN ({SetupWizard.KindName(s.Keyboard.Kind).ToUpperInvariant()})
{write}
• Wörter ✎: Vorschläge zum angefangenen bzw. nächsten Wort – ein Vorschlag schreibt das ganze Wort samt Leerzeichen.
  Die Vorschläge lernen mit, was oft geschrieben wird (bleibt auf diesem Computer).
• Die Mitschreibzeile oben rechts zeigt, was im Eingabefeld steht. In Passwortfeldern wird nichts angezeigt oder gelernt.

AUSBLENDEN (z. B. beim Film)
• Ausblenden: {hide}.
• Einblenden: Taster einmal drücken.
• Startet ein Programm im Vollbild, blendet sich Mouse Scan einmal von selbst aus{(s.General.HideOnFullscreen ? "" : " (zurzeit ausgeschaltet)")}.

EINRICHTEN
• „Einrichten“ (unter „Mehr …“) öffnet die Einrichtung. Sie läuft komplett über den Taster: Die Auswahl läuft langsam
  von selbst durch, Drücken nimmt, was leuchtet.
• Tempo: für jeden Bereich einzeln (Hauptauswahl, Klick-Auswahl, Listen, Linien, Zeilen, Tasten, Buchstaben) – eine
  Vorschau läuft, „Schneller“ und „Langsamer“ stellen es ein.
• Menüs: Reihenfolge ändern, Einträge herausnehmen, neue aus einer Auswahl mit Beschreibung aufnehmen.
• Außerdem: Bedienung, Klickart (vorher oder nach dem Zielen), Start beim Anmelden, anderer Taster.

FÜR ASSISTIERENDE
• {DockWindow.PauseShortcut}: Pause ein/aus (endet automatisch nach {s.General.AutoResumeMinutes} min). {SettingsShortcut}: Einstellungen.
• Symbol in der Menüleiste (oben rechts): Einstellungen, Einrichtung, Modus, Updates, Beenden.
• Taster-Interface möglichst auf F13–F19 stellen – dann bleibt die normale Tastatur frei.
• Mouse Scan braucht in Systemeinstellungen → Datenschutz & Sicherheit die Freigaben „Bedienungshilfen“ und
  „Eingabeüberwachung“ – ohne sie kann es weder den Taster lesen noch klicken oder schreiben.
• Grenzen von macOS: Anmeldefenster und Sperrbildschirm sind für keine App bedienbar.
""";
        return text;
    }
}
