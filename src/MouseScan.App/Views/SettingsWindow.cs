using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using MouseScan.App.Services;
using MouseScan.Core.Keyboard;
using MouseScan.Core.Scanning;
using MouseScan.Core.Settings;
using MouseScan.Core.Setup;

namespace MouseScan.App.Views;

/// <summary>Einstellungen für Betreuungspersonen. Arbeitet auf einer Kopie, gespeichert wird erst mit „Speichern“.</summary>
internal sealed class SettingsWindow : Window
{
    private readonly AppSettings _s;
    private readonly SwitchInputHub _hub;
    private readonly IReadOnlyList<KeyboardLayout> _layouts;
    private readonly Action<AppSettings> _apply;
    private readonly List<Action> _refresh = new();
    private readonly Ellipse _lamp = new() { Width = 26, Height = 26, Fill = Ui.LampOff, Stroke = Brushes.Gray };
    private readonly DispatcherTimer _lampTimer;
    private TextBlock _switchName = null!;

    public SettingsWindow(AppSettings working, IReadOnlyList<KeyboardLayout> layouts, SwitchInputHub hub, Action<AppSettings> apply)
    {
        _s = working;
        _hub = hub;
        _layouts = layouts;
        _apply = apply;

        Title = "Mouse Scan – Einstellungen";
        Width = 820;
        Height = 720;
        MinWidth = 600;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontSize = 15;
        Topmost = true;

        var tabs = new TabControl { Margin = new Thickness(10) };
        tabs.Items.Add(Tab("Taster", BuildSwitch()));
        tabs.Items.Add(Tab("Bedienung & Tempo", BuildTiming()));
        tabs.Items.Add(Tab("Tastatur", BuildKeyboard()));
        tabs.Items.Add(Tab("Klicken", BuildMouse()));
        tabs.Items.Add(Tab("Rückmeldung", BuildFeedback()));
        tabs.Items.Add(Tab("Allgemein & Updates", BuildGeneral()));
        tabs.Items.Add(Tab("Hilfe", BuildHelp()));

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(10, 0, 10, 12) };
        var reset = Btn("Standardwerte", () =>
        {
            if (MessageBox.Show(this, "Alle Einstellungen außer dem Taster auf Standard zurücksetzen?", "Mouse Scan", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            var d = new AppSettings();
            _s.Timing = d.Timing; _s.Keyboard = d.Keyboard; _s.Mouse = d.Mouse; _s.Feedback = d.Feedback;
            Refresh();
        });
        reset.Margin = new Thickness(0, 0, 40, 0);
        buttons.Children.Add(reset);
        buttons.Children.Add(Btn("Abbrechen", Close));
        var save = Btn("Speichern", () => { _apply(_s); Close(); });
        save.IsDefault = true;
        save.FontWeight = FontWeights.Bold;
        buttons.Children.Add(save);

        var root = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(tabs);
        Content = root;

        Refresh();

        _lampTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        _lampTimer.Tick += (_, _) => _lamp.Fill = _hub.RawDown ? Ui.LampOn : Ui.LampOff;
        _lampTimer.Start();
        // Offene Einstellungen pausieren den Taster. Damit niemand ausgesperrt bleibt,
        // schließt sich das Fenster nach 10 Minuten ohne Maus/Tastatur von selbst (ohne zu speichern).
        var lastActivity = DateTime.Now;
        PreviewMouseMove += (_, _) => lastActivity = DateTime.Now;
        PreviewKeyDown += (_, _) => lastActivity = DateTime.Now;
        var idle = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        idle.Tick += (_, _) => { if ((DateTime.Now - lastActivity).TotalMinutes >= 10) Close(); };
        idle.Start();
        Closed += (_, _) => { _lampTimer.Stop(); idle.Stop(); _hub.CancelLearn(); };
    }

    private void Refresh() { foreach (var r in _refresh) r(); }

    // ---------------------------------------------------------------- Tabs

    private UIElement BuildSwitch()
    {
        var p = Page("Welcher Taster bedient Mouse Scan?",
            "Die meisten Taster-Interfaces (USB) senden eine Taste wie Leertaste oder Enter. Ebenso möglich: eine Maustaste, ein Gamepad oder der Xbox Adaptive Controller.");

        _switchName = new TextBlock { FontSize = 20, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
        _refresh.Add(() => _switchName.Text = _s.Switch.DisplayName);
        var learnStatus = new TextBlock { Foreground = Brushes.DarkGreen, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
        var learn = Btn("Taster einlernen …", () => { });
        learn.Click += (_, _) =>
        {
            learnStatus.Text = "Jetzt den Taster einmal drücken …";
            _hub.BeginLearn(l =>
            {
                _s.Switch.Source = l.Kind;
                if (l.Kind == SwitchSourceKind.Keyboard) _s.Switch.VirtualKey = l.Code;
                if (l.Kind == SwitchSourceKind.MouseButton) _s.Switch.MouseButton = (MouseButtonKind)l.Code;
                if (l.Kind == SwitchSourceKind.Gamepad) _s.Switch.GamepadButtonMask = l.Code;
                _s.Switch.DisplayName = l.DisplayName;
                _hub.ApplySettings(_s);   // sofort aktiv: wird unterdrückt und löst im Dialog keine Knöpfe aus
                bool common = l.Kind == SwitchSourceKind.Keyboard && l.Code is 0x20 or 0x0D or 0x08;
                bool rightMouse = l.Kind == SwitchSourceKind.MouseButton && l.Code == (int)MouseButtonKind.Right;
                learnStatus.Text = $"Erkannt: {l.DisplayName}. Mit „Speichern“ übernehmen."
                    + (common ? "\nHinweis: Diese Taste wird dann auch auf der normalen Tastatur abgefangen – besser F13–F24 am Interface einstellen." : "")
                    + (rightMouse ? "\nHinweis: Die rechte Maustaste wird dann überall abgefangen – besser Maustaste 4/5 oder Mitte." : "");
                Refresh();
            });
        };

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

        Combo(p, "Quelle", new[]
        {
            (SwitchSourceKind.Keyboard, "Tastatur-Taste"),
            (SwitchSourceKind.MouseButton, "Maustaste"),
            (SwitchSourceKind.Gamepad, "Gamepad / Xbox Adaptive Controller"),
        }, () => _s.Switch.Source, v => _s.Switch.Source = v);
        Combo(p, "Maustaste (falls Quelle = Maustaste)", new[]
        {
            (MouseButtonKind.Middle, "Mitte"), (MouseButtonKind.Right, "Rechts"),
            (MouseButtonKind.X1, "Taste 4 (zurück)"), (MouseButtonKind.X2, "Taste 5 (vor)"), (MouseButtonKind.Left, "Links (nicht empfohlen)"),
        }, () => _s.Switch.MouseButton, v => _s.Switch.MouseButton = v);
        Check(p, "Tastersignal vor anderen Programmen verbergen", "Empfohlen. Sonst tippt z. B. ein Leertasten-Taster nebenbei Leerzeichen.",
            () => _s.Switch.SuppressSwitchInput, v => _s.Switch.SuppressSwitchInput = v);
        Check(p, "Simulierte Tastendrücke anderer Programme akzeptieren",
            "Nötig für Software-Schalter wie EyeCommander (Blinzeln), Kamera- oder Sprachschalter.",
            () => _s.Switch.AcceptInjected, v => _s.Switch.AcceptInjected = v);
        Check(p, "Schnittstelle für andere Programme (Named Pipe „MouseScan.Switch“)",
            "Erlaubt z. B. „MouseScan.exe --signal tap“, AutoHotkey, Stream Deck oder Arduino-Brücken. Nur lokal für diesen Benutzer. Änderung wirkt nach Neustart.",
            () => _s.Switch.EnablePipe, v => _s.Switch.EnablePipe = v);
        return Scroll(p);
    }

    private UIElement BuildTiming()
    {
        var p = Page("Bedienung & Tempo", "Lieber zu langsam beginnen und schrittweise schneller werden. Ein guter Startwert ist „Mittel“.");
        var presets = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        presets.Children.Add(Btn("Langsam", () => { SpeedPresets.Apply(_s, SpeedPresets.Slow); Refresh(); }));
        presets.Children.Add(Btn("Mittel", () => { SpeedPresets.Apply(_s, SpeedPresets.Medium); Refresh(); }));
        presets.Children.Add(Btn("Schnell", () => { SpeedPresets.Apply(_s, SpeedPresets.Fast); Refresh(); }));
        var measure = Btn("⏱ Tempo messen (Reaktionstest) …", () =>
        {
            _hub.ApplySettings(_s);   // eben eingelernten Taster für den Test aktivieren
            var cw = new CalibrationWindow(_s, _hub, r => { _s.Timing = r.Timing; _s.Mouse = r.Mouse; Refresh(); }) { Owner = this };
            cw.ShowDialog();
        });
        measure.Margin = new Thickness(24, 0, 0, 0);
        presets.Children.Add(measure);
        p.Children.Add(presets);

        Combo(p, "Bedienung", new[]
        {
            (InteractionStyle.Wortampel, "Halten & Loslassen – halten lässt laufen, loslassen nimmt (empfohlen)"),
            (InteractionStyle.Tap, "Nur Tippen – läuft von selbst, drücken nimmt"),
        }, () => _s.Timing.Style, v => _s.Timing.Style = v);
        Slider(p, "Scan-Takt", "So lange bleibt jedes Feld markiert.", 300, 4000, 50, () => _s.Timing.StepMs, v => _s.Timing.StepMs = (int)v, Ms);
        Slider(p, "Kurz tippen", "Halten & Loslassen: Wer den Taster innerhalb dieser Zeit wieder loslässt, wählt das erste Feld (Klicken bzw. Befehle).", 200, 1500, 25, () => _s.Timing.TapMaxMs, v => _s.Timing.TapMaxMs = (int)v, Ms);
        Slider(p, "Ausblenden: so lange weiter halten", "Halten & Loslassen: Taster halten, bis die Markierung auf ✕ steht, und dann noch so lange weiter – Mouse Scan blendet sich aus. Nur Tippen: aus dem Ruhezustand so lange halten. Der nächste Druck blendet wieder ein. 0 = aus (dann nur über „Mehr …“).", 0, 10000, 500, () => _s.Timing.HideHoldMs, v => _s.Timing.HideHoldMs = (int)v, v => v == 0 ? "aus" : $"{v / 1000:0.#} s");

        var adv = new StackPanel { Margin = new Thickness(4, 4, 0, 0) };
        p.Children.Add(new Expander { Header = "Feineinstellungen (selten nötig)", Content = adv, Margin = new Thickness(0, 18, 0, 0), FontWeight = FontWeights.SemiBold });
        Slider(adv, "Zusatzzeit erstes Feld", "Das erste Feld einer Ebene bleibt um diese Zeit länger markiert – Zeit zum Orientieren.", 0, 2500, 50, () => _s.Timing.FirstItemExtraMs, v => _s.Timing.FirstItemExtraMs = (int)v, Ms);
        Slider(adv, "Durchläufe bis zum Schließen", "Wie oft ein Menü ohne Auswahl durchläuft, bevor es sich schließt.", 1, 6, 1, () => _s.Timing.Loops, v => _s.Timing.Loops = (int)v, v => $"{v:0}×");
        Slider(adv, "Reaktionsausgleich", "Wählt man kurz nach dem Weiterspringen, zählt noch das vorige Feld. 0 = aus.", 0, 600, 25, () => _s.Timing.ReactionGraceMs, v => _s.Timing.ReactionGraceMs = (int)v, Ms);
        Slider(adv, "Mindestdruckdauer", "Kürzere Berührungen werden ignoriert (hilft bei Tremor oder Spastik).", 0, 800, 25, () => _s.Timing.MinPressMs, v => _s.Timing.MinPressMs = (int)v, Ms);
        Slider(adv, "Wiederholsperre", "Erneutes Drücken kurz nach dem Loslassen wird ignoriert (Nachzucken).", 0, 1500, 25, () => _s.Timing.IgnoreRepeatMs, v => _s.Timing.IgnoreRepeatMs = (int)v, Ms);
        Slider(adv, "Entprellung", "Filtert Kontaktprellen einfacher Taster.", 0, 150, 5, () => _s.Timing.DebounceMs, v => _s.Timing.DebounceMs = (int)v, Ms);
        Slider(adv, "Wiederholung: Verzögerung", "Löschen und Pfeile wiederholen sich beim Halten nach dieser Zeit …", 200, 2000, 50, () => _s.Timing.RepeatDelayMs, v => _s.Timing.RepeatDelayMs = (int)v, Ms);
        Slider(adv, "Wiederholung: Abstand", "… und dann in diesem Abstand.", 100, 1500, 50, () => _s.Timing.RepeatIntervalMs, v => _s.Timing.RepeatIntervalMs = (int)v, Ms);
        Slider(adv, "Linien-Scan abbrechen", "So lange in der Feinjustierung halten bricht ab, statt zu klicken.", 2000, 12000, 250, () => _s.Timing.CancelHoldMs, v => _s.Timing.CancelHoldMs = (int)v, Ms);
        return Scroll(p);
    }

    private UIElement BuildKeyboard()
    {
        var p = Page("Wortampel-Tastatur", null);
        Combo(p, "Layout", _layouts.Select(l => (l.Id, l.Name)).ToArray(), () => _s.Keyboard.LayoutId, v => _s.Keyboard.LayoutId = v);
        p.Children.Add(Small($"Eigene Layouts als JSON in {AppPaths.LayoutsDir} ablegen (Vorlage: README)."));
        Slider(p, "Tempo der Buchstaben", "So lange bleibt ein einzelner Buchstabe einer Taste markiert – in Prozent des Scan-Takts. Kleiner = schneller. Zeilen und Tasten laufen weiter im normalen Takt.",
            30, 100, 5, () => _s.Keyboard.CharStepPercent, v => _s.Keyboard.CharStepPercent = (int)v, v => $"{v:0} %  ({_s.Timing.StepMs * v / 100:0} ms)");
        Check(p, "Wortvorhersage", "Zeigt passende Wörter als blaue Zeile unter den Farben. Lernt die eigenen Wörter mit (nur lokal).",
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
        Check(p, "Bildschirmplatz reservieren (empfohlen)", "Fenster rücken über die Leiste – Eingabefelder bleiben sichtbar.", () => _s.Keyboard.ReserveScreenSpace, v => _s.Keyboard.ReserveScreenSpace = v);
        Check(p, "Nach Klick in ein Textfeld automatisch Tastatur öffnen", null, () => _s.Keyboard.AutoOpenOnTextField, v => _s.Keyboard.AutoOpenOnTextField = v);
        Check(p, "Nach Enter zurück zum Klicken", "Wenn danach kein Eingabefeld mehr aktiv ist – z. B. nach dem Absenden einer Suche im Internet.", () => _s.Keyboard.AutoReturnAfterEnter, v => _s.Keyboard.AutoReturnAfterEnter = v);
        Check(p, "Tastatur oben statt unten anzeigen", null, () => _s.Keyboard.DockTop, v => _s.Keyboard.DockTop = v);
        Slider(p, "Höhe der Tastatur", null, 20, 70, 1, () => _s.Keyboard.HeightPercent, v => _s.Keyboard.HeightPercent = (int)v, v => $"{v:0} % des Bildschirms");
        return Scroll(p);
    }

    private UIElement BuildMouse()
    {
        var p = Page("Klicken & Scrollen", "Eine senkrechte Linie läuft über den Bildschirm – Drücken hält sie genau dort an. Dann läuft eine waagerechte Linie – Drücken klickt. War die Linie schon zu weit: gedrückt halten, dann läuft sie langsam zurück.");
        Slider(p, "Durchlaufzeit", "Sekunden für einmal über den ganzen Bildschirm.", 2, 30, 0.5, () => _s.Mouse.SweepSeconds, v => _s.Mouse.SweepSeconds = v, v => $"{v:0.0} s");
        Check(p, "Ziel-Magnet", "Knöpfe, Links und Eingabefelder knapp neben dem gewählten Punkt werden umrahmt und sicher getroffen.", () => _s.Mouse.TargetMagnet, v => _s.Mouse.TargetMagnet = v);
        Slider(p, "Scroll-Schritt", "So weit bewegt ein Schritt im Scroll-Modus die Seite (4 ≈ eine halbe Bildschirmseite).", 1, 12, 1, () => _s.Mouse.ScrollNotches, v => _s.Mouse.ScrollNotches = (int)v, v => $"{v:0}");
        Slider(p, "Linienstärke", null, 2, 16, 1, () => _s.Mouse.LineThickness, v => _s.Mouse.LineThickness = (int)v, v => $"{v:0} px");

        var adv = new StackPanel { Margin = new Thickness(4, 4, 0, 0) };
        p.Children.Add(new Expander { Header = "Feineinstellungen (selten nötig)", Content = adv, Margin = new Thickness(0, 18, 0, 0), FontWeight = FontWeights.SemiBold });
        Slider(adv, "Umkreis des Ziel-Magneten", null, 0, 60, 2, () => _s.Mouse.MagnetRadiusPx, v => _s.Mouse.MagnetRadiusPx = (int)v, v => $"{v:0} px");
        Slider(adv, "Tempo beim Zurücklaufen", "Wie schnell die stehende Linie zurückläuft, solange gehalten wird – relativ zur normalen Geschwindigkeit.", 0.05, 1, 0.05, () => _s.Mouse.FineSpeedFactor, v => _s.Mouse.FineSpeedFactor = v, v => $"{v * 100:0} %");
        return Scroll(p);
    }

    private UIElement BuildFeedback()
    {
        var p = Page("Rückmeldung", null);
        Check(p, "Töne", "Kurzer Ton bei jedem Schritt, Doppelton bei Auswahl.", () => _s.Feedback.Sounds, v => _s.Feedback.Sounds = v);
        Check(p, "Sprachausgabe (auditives Scannen)", "Liest jedes markierte Element vor. Für Menschen mit Sehbeeinträchtigung. Nutzt die Windows-Stimmen.",
            () => _s.Feedback.Speech, v => _s.Feedback.Speech = v);
        Check(p, "Bedienhinweise anzeigen", "z. B. „weiter halten … loslassen nimmt, was leuchtet“.", () => _s.Feedback.ShowHints, v => _s.Feedback.ShowHints = v);
        return Scroll(p);
    }

    private UIElement BuildGeneral()
    {
        var p = Page("Allgemein", null);
        Combo(p, "Beim Start", new[] { (StartMode.Mouse, "Klicken"), (StartMode.Keyboard, "Schreiben (Wortampel)") },
            () => _s.General.StartMode, v => _s.General.StartMode = v);
        Check(p, "Mit Windows starten", null, () => _s.General.Autostart, v => _s.General.Autostart = v);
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
        repo.TextChanged += (_, _) => _s.Update.RepoUrl = repo.Text;
        p.Children.Add(repo);
        p.Children.Add(Small($"Standard dieser Version: {(string.IsNullOrEmpty(UpdateService.BuiltInRepoUrl) ? "(keiner)" : UpdateService.BuiltInRepoUrl)}"));
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        p.Children.Add(Btn("Jetzt nach Updates suchen", async () =>
        {
            status.Text = "Suche …";
            status.Text = await UpdateService.CheckAndDownloadAsync(_s, interactive: true) ?? "";
        }));
        p.Children.Add(status);

        p.Children.Add(Header("Info"));
        p.Children.Add(Small($"Version {UpdateService.CurrentVersion}"));
        p.Children.Add(Btn("Datenordner öffnen (Einstellungen, Wörter, Layouts, Logs)", () =>
        {
            Directory.CreateDirectory(AppPaths.DataDir);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppPaths.DataDir}\"") { UseShellExecute = true });
        }));
        return Scroll(p);
    }

    private UIElement BuildHelp()
    {
        var p = Page("Kurzanleitung", "Gilt für die gespeicherten Einstellungen.");
        p.Children.Add(new TextBlock { Text = HelpText.Gestures(_s), TextWrapping = TextWrapping.Wrap, FontSize = 15, LineHeight = 22 });
        return Scroll(p);
    }

    // ---------------------------------------------------------------- Bausteine

    private static TabItem Tab(string title, UIElement content) => new() { Header = title, Content = content, Padding = new Thickness(10, 4, 10, 4) };
    private static ScrollViewer Scroll(UIElement e) => new() { Content = e, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private static string Ms(double v) => $"{v:0} ms";

    private static StackPanel Page(string title, string? intro)
    {
        var p = new StackPanel { Margin = new Thickness(18) };
        p.Children.Add(new TextBlock { Text = title, FontSize = 22, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 6) });
        if (intro != null) p.Children.Add(new TextBlock { Text = intro, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, Margin = new Thickness(0, 0, 0, 12) });
        return p;
    }

    private static TextBlock Header(string t) => new() { Text = t, FontSize = 18, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 18, 0, 6) };
    private static TextBlock Small(string t) => new() { Text = t, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, FontSize = 13, Margin = new Thickness(0, 2, 0, 6) };

    private static Button Btn(string text, Action onClick)
    {
        var b = new Button { Content = text, Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 8, 0), MinWidth = 90 };
        b.Click += (_, _) => onClick();
        return b;
    }

    private static Button Btn(string text, Func<Task> onClick)
    {
        var b = new Button { Content = text, Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 4, 8, 0), HorizontalAlignment = HorizontalAlignment.Left };
        b.Click += async (_, _) => { b.IsEnabled = false; try { await onClick(); } finally { b.IsEnabled = true; } };
        return b;
    }

    private void Check(Panel p, string label, string? help, Func<bool> get, Action<bool> set)
    {
        var cb = new CheckBox { Content = label, Margin = new Thickness(0, 8, 0, 0), FontWeight = FontWeights.SemiBold };
        _refresh.Add(() => cb.IsChecked = get());
        cb.IsChecked = get();
        cb.Checked += (_, _) => set(true);
        cb.Unchecked += (_, _) => set(false);
        p.Children.Add(cb);
        if (help != null) p.Children.Add(new TextBlock { Text = help, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, FontSize = 13, Margin = new Thickness(22, 0, 0, 0) });
    }

    private void Slider(Panel p, string label, string? help, double min, double max, double step,
        Func<double> get, Action<double> set, Func<double, string> fmt)
    {
        var head = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var value = new TextBlock { FontWeight = FontWeights.Bold, MinWidth = 120, TextAlignment = TextAlignment.Right };
        DockPanel.SetDock(value, Dock.Right);
        head.Children.Add(value);
        head.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold });
        var s = new Slider { Minimum = min, Maximum = max, TickFrequency = step, IsSnapToTickEnabled = true, SmallChange = step, LargeChange = step * 5 };
        _refresh.Add(() => { s.Value = get(); value.Text = fmt(get()); });
        s.Value = get();
        value.Text = fmt(get());
        s.ValueChanged += (_, e) => { set(e.NewValue); value.Text = fmt(e.NewValue); };
        p.Children.Add(head);
        p.Children.Add(s);
        if (help != null) p.Children.Add(new TextBlock { Text = help, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, FontSize = 13 });
    }

    private void Combo<T>(Panel p, string label, (T Value, string Text)[] items, Func<T> get, Action<T> set)
    {
        var row = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var cb = new ComboBox { MinWidth = 280, DisplayMemberPath = "Text" };
        foreach (var it in items) cb.Items.Add(new ComboEntry<T>(it.Value, it.Text));
        void Sync()
        {
            foreach (ComboEntry<T> e in cb.Items)
                if (EqualityComparer<T>.Default.Equals(e.Value, get())) cb.SelectedItem = e;
        }
        _refresh.Add(Sync);
        Sync();
        cb.SelectionChanged += (_, _) => { if (cb.SelectedItem is ComboEntry<T> e) set(e.Value); };
        DockPanel.SetDock(cb, Dock.Right);
        row.Children.Add(cb);
        row.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        p.Children.Add(row);
    }

    private sealed record ComboEntry<T>(T Value, string Text);
}

internal static class HelpText
{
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
        string write = hold
            ? "• Halten: Befehle (kurz) · Wörter ✎ · Grün ● · Gelb ▲ · Rot ■ · Grün ◆ laufen. Loslassen nimmt die Zeile.\n" +
              "• Die Tasten der Zeile laufen von selbst. Drücken nimmt die Taste – gedrückt halten: die Buchstaben laufen (etwas schneller). Loslassen schreibt.\n" +
              "• Kurz tippen öffnet die Befehle: Leerzeichen · Löschen · Enter · Groß · Zahlen · Zeichen · Klicken · Mehr.\n" +
              "  Leerzeichen = zweimal kurz tippen. Löschen wiederholt sich, solange gehalten wird."
            : "• Drücken startet: Befehle · Wörter ✎ · Grün ● · Gelb ▲ · Rot ■ · Grün ◆. Drücken nimmt die Zeile, dann die Taste, dann den Buchstaben.\n" +
              "• Nach einem Buchstaben geht es gleich mit den Zeilen weiter.\n" +
              "• Befehle: Leerzeichen · Löschen · Enter · Groß · Zahlen · Zeichen · Klicken · Mehr.";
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
{click}  Dann läuft eine waagerechte Linie nach unten. Drücken klickt an der Kreuzung.
• Die Linie bleibt genau dort stehen, wo sie beim Drücken ist. Schon zu weit? Gedrückt halten – sie läuft langsam
  zurück, Loslassen übernimmt. Sehr lange halten ({S(t.CancelHoldMs)}) bricht ab.
• Liegt der Punkt auf oder knapp neben einem Knopf, Link oder Feld, wird es grün umrahmt und sicher getroffen.
• Menü: Klicken · Scrollen · Schreiben · Seite zurück · Doppelklick · Rechtsklick · Mehr …
  (Mehr: Ziehen, Fenster wechseln, Programme, Esc, Fenster schließen, Ausblenden, Einrichten).
• Alles unter „Mehr …“ läuft von selbst – auch die Listen der Fenster und Programme: in Ruhe lesen, Drücken nimmt.
• Nach einem Klick in ein Textfeld öffnet sich die Wortampel von selbst; nach Enter geht es zurück zum Klicken.

SCROLLEN
• „Scrollen“ im Menü öffnet den Scroll-Modus. Das Zeichen ⇕ zeigt, wo gescrollt wird (Mitte des aktiven Fensters).
• {scroll}
• „Klicken“ führt zurück zum Klick-Modus. „Andere Stelle“ wählt mit den Linien, wo gescrollt wird (z. B. eine Liste am Rand).

SCHREIBEN (WORTAMPEL)
{write}
• Wörter ✎: Vorschläge zum angefangenen bzw. nächsten Wort – ein Vorschlag schreibt das ganze Wort samt Leerzeichen.
  Die Vorschläge lernen mit, was oft geschrieben wird (bleibt auf diesem Computer).
• Die Mitschreibzeile oben rechts zeigt, was im Eingabefeld steht. In Passwortfeldern wird nichts angezeigt oder gelernt.

AUSBLENDEN (z. B. beim Film)
• Ausblenden: {hide}.
• Einblenden: Taster einmal drücken.
• Startet ein Programm im Vollbild, blendet sich Mouse Scan einmal von selbst aus{(s.General.HideOnFullscreen ? "" : " (zurzeit ausgeschaltet)")}.

EINRICHTEN
• „Mehr …“ → „Einrichten“ öffnet die Einrichtung. Sie läuft komplett über den Taster: Die Auswahl läuft langsam von
  selbst durch, Drücken nimmt, was leuchtet (Tempo, Bedienung, Start mit Windows, anderer Taster).

FÜR BETREUUNGSPERSONEN
• Strg + linke Alt + P: Pause ein/aus (endet automatisch nach {s.General.AutoResumeMinutes} min). Strg + linke Alt + E: Einstellungen.
• Symbol im Infobereich (unten rechts): Einstellungen, Einrichtung, Modus, Updates, Beenden.
• Taster-Interface möglichst auf F13–F24 stellen – dann bleibt die normale Tastatur frei.
• Admin-Fenster (z. B. Task-Manager) kann Windows-bedingt keine App ohne Sonderrechte bedienen – Mouse Scan warnt
  und wechselt nach 10 s zum vorherigen Fenster zurück (nicht während der Pause).
• Grenzen von Windows: Sperrbildschirm und Strg+Alt+Entf sind für keine App bedienbar.
""";
        return text;
    }
}
