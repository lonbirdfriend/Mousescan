using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using MouseScan.Core;
using MouseScan.Core.Keyboard;
using MouseScan.Core.Mouse;
using MouseScan.Core.Scanning;
using MouseScan.Core.Settings;

namespace MouseScan.Mac.Views;

/// <summary>Was die Leiste gerade anzeigen soll (wird von der App je Takt gefüllt).</summary>
internal sealed class DockState
{
    public required AppMode Mode { get; init; }
    public required bool Paused { get; init; }
    public required bool SwitchDown { get; init; }
    public required TimeSpan Now { get; init; }
    public string Preview { get; init; } = "";
    public int AutoResumeMinutes { get; init; }
    /// <summary>Fortschritt der Geste „weiter halten = ausblenden“.</summary>
    public double HideProgress { get; init; }
    public string Warning { get; init; } = "";
}

/// <summary>
/// Die Mouse-Scan-Leiste am Bildschirmrand. Sie schwebt über den Fenstern (macOS kann – anders als Windows – keinen
/// Bildschirmplatz reservieren). Klick-Modus: schmale Leiste mit dem Menü bzw. der Anweisung für den Linien-Scan.
/// Schreib-Modus: die Wortampel. Bekommt nie den Fokus – Eingaben landen im Programm dahinter.
/// </summary>
internal sealed class DockView : UserControl
{
    private const double HeaderDip = 70;

    private Theme _t = Views.Theme.Dark;
    private readonly Border _root = new();
    private readonly Border _neutral = new();
    private readonly TextBlock _neutralText = new();
    private readonly Ellipse _lamp = new() { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _title = new() { FontSize = 24, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _hint = new() { FontSize = 19, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Border _preview = new();
    private readonly TextBlock _previewText = new() { FontSize = 22, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Border _bar = new() { Height = 5, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
    private readonly Grid _body = new() { Margin = new Thickness(12, 2, 12, 10) };
    private Border? _stepBar;
    private Control? _stepHost;
    private TextBlock? _stepText;
    private TextBlock? _stepSmall;
    private bool _fineCancelShown;
    private bool _holdStyle = true;

    public DockView()
    {
        Content = BuildFrame();
    }

    /// <summary>Aktuelle Größe des Inhalts (vor dem ersten Layout: die gesetzte Größe – eigene oder die des Fensters).</summary>
    private double ViewW => Bounds.Width > 0 ? Bounds.Width : !double.IsNaN(Width) ? Width
        : Parent is Window w ? w.ClientSize.Width > 0 ? w.ClientSize.Width : double.IsNaN(w.Width) ? 0 : w.Width : 0;
    private double ViewH => Bounds.Height > 0 ? Bounds.Height : !double.IsNaN(Height) ? Height
        : Parent is Window w ? w.ClientSize.Height > 0 ? w.ClientSize.Height : double.IsNaN(w.Height) ? 0 : w.Height : 0;

    private Control BuildFrame()
    {
        _neutral.CornerRadius = new CornerRadius(12);
        _neutral.Padding = new Thickness(16, 6, 16, 6);
        _neutral.Margin = new Thickness(0, 0, 16, 0);
        _neutral.Child = _neutralText;
        _neutral.VerticalAlignment = VerticalAlignment.Center;
        _neutralText.FontSize = 20;
        _neutralText.FontWeight = FontWeight.SemiBold;

        _preview.CornerRadius = new CornerRadius(12);
        _preview.Padding = new Thickness(16, 4, 16, 4);
        _preview.Margin = new Thickness(16, 0, 0, 0);
        _preview.MinWidth = 360;
        _preview.MaxWidth = 820;
        _preview.Child = _previewText;

        // Zu langer Hinweis wird abgeschnitten (wie unter Windows) statt über die Vorschau zu laufen.
        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, ClipToBounds = true };
        left.Children.Add(_neutral);
        left.Children.Add(_lamp);
        _title.Margin = new Thickness(10, 0, 0, 0);
        left.Children.Add(_title);
        left.Children.Add(_hint);

        var header = new DockPanel { Margin = new Thickness(12, 10, 12, 6), LastChildFill = true, Height = 48 };
        DockPanel.SetDock(_preview, Dock.Right);
        header.Children.Add(_preview);
        header.Children.Add(left);

        var stack = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(_bar, Dock.Top);
        stack.Children.Add(header);
        stack.Children.Add(_bar);
        stack.Children.Add(_body);

        _root.BorderThickness = new Thickness(0, 1, 0, 1);
        _root.Child = stack;
        return _root;
    }

    public void ApplyTheme(Theme t)
    {
        _t = t;
        _root.Background = t.Background;
        _root.BorderBrush = t.Border;
        _title.Foreground = t.Text;
        _hint.Foreground = t.TextDim;
        _preview.Background = t.Surface;
        _preview.BorderBrush = t.Border;
        _preview.BorderThickness = new Thickness(1);
        _previewText.Foreground = t.Text;
        FontFamily = t.Font;
    }

    // ================================================================== Takt

    /// <summary>Leichte Aktualisierung jeden Takt: Lampe und Fortschrittsbalken.</summary>
    public void Tick(AppController app, DockState st)
    {
        _lamp.Fill = st.Paused ? _t.LampPaused : st.SwitchDown ? _t.LampOn : _t.LampOff;

        var nav = app.Mode == AppMode.Keyboard ? app.Keyboard.Nav : app.Desktop.Nav;
        // „Weiter halten = ausblenden“: Der Balken füllt sich, bis die Leiste verschwindet.
        _bar.Width = ViewW * st.HideProgress;
        _bar.Background = _t.Text;

        if (_stepBar != null && _stepHost != null)
            _stepBar.Width = Math.Max(0, _stepHost.Bounds.Width - 12) * nav.StepProgress(st.Now);

        // Morse: Pause bis zum Schreiben bzw. Halten bis zu den Befehlen
        if (_morseBar != null && _morseBarHost != null && _morseBarText != null)
        {
            var m = app.Keyboard.Morse;
            double cmd = m.CommandProgress(st.Now), pause = m.PauseProgress(st.Now), word = m.WordPauseProgress(st.Now);
            _morseBar.Width = Math.Max(0, _morseBarHost.Bounds.Width - 4) * (m.Pressing ? cmd : m.Code.Length > 0 ? pause : word);
            _morseBar.Background = m.Pressing ? _t.Back : m.Code.Length > 0 ? Ui.Brush(MorseDot) : Ui.Brush(WordColor);
            _morseBarText.Text = m.Pressing
                ? cmd > 0 ? m.HoldDiscards ? "weiter halten: Buchstaben verwerfen" : "weiter halten: Wörter und Befehle" : ""
                : m.Code.Length > 0 ? "Pause schreibt den Buchstaben"
                : word > 0 ? "noch warten: Leerzeichen folgt" : "";
        }

        // Linien-Scan: Wechsel „loslassen = abbrechen“ sofort zeigen
        bool cancels = app.Mode == AppMode.Desktop && app.Desktop.FineCancels(st.Now);
        if (cancels != _fineCancelShown && _stepText != null)
        {
            _fineCancelShown = cancels;
            var (big, small) = StepInstruction(app.Desktop);
            _stepText.Text = cancels ? "Loslassen bricht jetzt ab" : big;
            if (_stepSmall != null) _stepSmall.Text = cancels ? "" : small;
        }
    }

    // ================================================================== Aufbau

    public void Render(AppController app, DockState st, AppSettings s)
    {
        _stepBar = null;
        _stepHost = null;
        _stepText = null;
        _stepSmall = null;
        _morseBar = null;
        _morseBarHost = null;
        _morseBarText = null;
        _fineCancelShown = false;
        _holdStyle = s.Timing.Style == InteractionStyle.Wortampel;
        _body.Children.Clear();
        _body.RowDefinitions.Clear();
        _body.ColumnDefinitions.Clear();

        var nav = app.Mode == AppMode.Keyboard ? app.Keyboard.Nav : app.Desktop.Nav;
        bool choice = app.Mode == AppMode.Desktop && app.Desktop.Phase == DesktopPhase.Choice;
        RenderNeutral(nav, st.Paused || app.Mode == AppMode.Sleep, choice ? "✕ nicht klicken" : null);
        _title.Text = st.Paused ? "Pausiert" : app.Mode switch
        {
            AppMode.Keyboard => app.Keyboard.IsMorse ? "Morsen" : "Schreiben",
            AppMode.Sleep => "Ausgeblendet",
            _ when choice => "Wie klicken?",
            _ => app.Desktop.PendingClick switch
            {
                ClickKind.Point => "Scroll-Stelle wählen",
                ClickKind.Middle => "Mittelklick",
                ClickKind.Hover => "Zeigen",
                _ when app.Desktop.ScrollMode => "⇕ Scrollen",
                ClickKind.Double => "Doppelklick",
                ClickKind.Right => "Rechtsklick",
                ClickKind.Drag => app.Desktop.DragFrom == null ? "Ziehen: Start" : "Ziehen: Ziel",
                _ => "Klicken",
            },
        };
        _hint.Text = st.Warning.Length > 0 ? st.Warning
            : s.Feedback.ShowHints || st.Paused || app.Mode == AppMode.Sleep ? Hint(app, st, s) : "";
        _hint.Foreground = st.Warning.Length > 0 ? _t.Back : _t.TextDim;

        bool kb = app.Mode == AppMode.Keyboard && !st.Paused;
        _preview.IsVisible = kb;
        _previewText.Text = string.IsNullOrEmpty(st.Preview) ? "…" : st.Preview + "▌";

        if (kb) RenderKeyboard(app.Keyboard, s, st.Now);
        else if (app.Mode == AppMode.Desktop && !st.Paused) RenderDesktop(nav, app.Desktop);
    }

    /// <summary>Das Schlussfeld jeder Ebene (✕ schließen / ↩ zurück) steht immer an derselben Stelle: oben links.</summary>
    private void RenderNeutral(ScanNavigator nav, bool hidden, string? text = null)
    {
        var lvl = nav.Current;
        bool show = !hidden && nav.IsOpen && lvl != null;
        _neutral.IsVisible = show;
        if (!show) return;
        bool hi = lvl!.Current?.IsNeutral == true;
        string meaning = nav.NeutralMeaning;
        _neutralText.Text = text ?? (meaning == "zurück" ? "↩ " : "✕ ") + meaning;
        _neutral.Background = hi ? _t.HiFill : _t.SurfaceAlt;
        _neutral.BorderBrush = hi ? _t.HiInner : _t.Border;
        _neutral.BorderThickness = new Thickness(hi ? 3 : 1);
        _neutralText.Foreground = hi ? _t.HiText : _t.TextDim;
    }

    private static string Hint(AppController app, DockState st, AppSettings s)
    {
        if (st.Paused) return st.AutoResumeMinutes > 0 ? $"{DockWindow.PauseShortcut} setzt fort  ·  automatisch nach {st.AutoResumeMinutes} min" : $"{DockWindow.PauseShortcut} setzt fort";
        if (app.Mode == AppMode.Sleep) return "Taster drücken blendet Mouse Scan wieder ein";
        bool hold = s.Timing.Style == InteractionStyle.Wortampel;
        var nav = app.Mode == AppMode.Keyboard ? app.Keyboard.Nav : app.Desktop.Nav;

        bool choice = app.Mode == AppMode.Desktop && app.Desktop.Phase == DesktopPhase.Choice;
        if (app.Mode == AppMode.Desktop && app.Desktop.Phase is not (DesktopPhase.Idle or DesktopPhase.Menu or DesktopPhase.Choice))
            return "";   // steht groß in der Leiste
        if (!nav.IsOpen && app.Mode == AppMode.Keyboard && app.Keyboard.IsMorse)
            return $"Kurz = Punkt   ·   lang = Strich   ·   Pause schreibt   ·   {s.Keyboard.Morse.Timings(s.Timing).Command / 1000.0:0.#} s halten: Wörter und Befehle";
        if (!nav.IsOpen)
            return app.Mode == AppMode.Keyboard
                ? hold ? "Kurz tippen: Befehle  ·  Halten: Zeilen laufen – loslassen nimmt" : "Drücken startet – drücken nimmt, was leuchtet"
                : app.Desktop.ScrollMode
                    ? hold ? "Kurz tippen: runter  ·  Halten: Auswahl läuft – loslassen nimmt  ·  gescrollt wird am Zeichen ⇕"
                           : "Drücken startet – drücken nimmt, was leuchtet  ·  gescrollt wird am Zeichen ⇕"
                    : hold ? "Kurz tippen: Linie startet  ·  Halten: Menü läuft – loslassen nimmt" : "Drücken startet – drücken nimmt, was leuchtet";
        if (nav.State == NavState.Repeating) return "wird wiederholt, solange gehalten wird";
        if (nav.State == NavState.WaitRelease) return "loslassen";
        var l = nav.Current;
        if (l == null) return "";
        if (choice) return l.Parked ? "Ende – loslassen: es wird nicht geklickt"
            : l.Held ? "weiter halten … loslassen klickt so, wie es leuchtet" : "läuft von selbst … drücken klickt so, wie es leuchtet";
        if (l.Parked) return $"Ende – loslassen = {nav.NeutralMeaning}"
            + (nav.Levels.Count == 1 && s.Timing.HideHoldMs > 0 ? $"  ·  {s.Timing.HideHoldMs / 1000.0:0.#} s weiter halten blendet aus" : "");
        if (l.Waiting) return "loslassen – dann läuft die Auswahl von selbst, drücken nimmt";
        return l.Held ? "weiter halten … loslassen nimmt" : "läuft von selbst … drücken nimmt, was leuchtet";
    }

    // ================================================================== Klick-Modus

    /// <summary>Große, einfache Anweisung für den Linien-Scan: was passiert gerade, was ist zu tun.</summary>
    private static (string big, string small) StepInstruction(DesktopController d)
    {
        string goal = d.PendingClick switch
        {
            ClickKind.Point => "auf der Stelle ist, an der gescrollt werden soll",
            ClickKind.Drag when d.DragFrom == null => "auf dem Startpunkt ist",
            _ => "auf dem Ziel ist",
        };
        string done = d.PendingClick switch
        {
            ClickKind.Point => "Stelle übernehmen",
            ClickKind.Drag => "übernehmen",
            ClickKind.Hover => "Zeiger hinsetzen",
            _ when d.ChoiceAhead => "das Ziel steht",
            _ => "klicken",
        };
        // Klickart „nach dem Zielen“: die ersten Einträge der Auswahl nennen, damit klar ist, was Halten bringt.
        var more = d.Settings.Menus.Choice.Select(id => MenuCatalog.Click(id)?.Label).Where(l => l != null).ToList();
        string held = more.Count == 0 ? "nicht klicken"
            : string.Join(", ", more.Take(2)) + (more.Count > 2 ? " …" : "") + " zur Auswahl";
        return d.Phase switch
        {
            DesktopPhase.SweepX => ("① Die Linie läuft nach rechts", "Drücken, wenn sie " + goal),
            DesktopPhase.FineX => ("Die Linie steht", "Loslassen: weiter  ·  zu weit? Weiter halten – sie läuft langsam zurück"),
            DesktopPhase.SweepY => ("② Die Linie läuft nach unten", "Drücken, wenn sie " + goal
                + (d.ChoiceAhead || d.PendingClick is ClickKind.Point or ClickKind.Drag or ClickKind.Hover ? "" : " – dann wird geklickt")),
            DesktopPhase.FineY => ("Die Linie steht", "Loslassen: " + done + "  ·  zu weit? Weiter halten – sie läuft langsam zurück"),
            DesktopPhase.Aimed => ("③ Das Ziel steht", "Kurz drücken: Linksklick  ·  Gedrückt halten: " + held),
            DesktopPhase.WaitRelease => ("Loslassen", ""),
            _ => ("", ""),
        };
    }

    private void RenderDesktop(ScanNavigator nav, DesktopController d)
    {
        if (d.Phase is not (DesktopPhase.Idle or DesktopPhase.Menu or DesktopPhase.Choice))
        {
            var (big, small) = StepInstruction(d);
            _stepText = new TextBlock { Text = big, FontSize = 30, FontWeight = FontWeight.Bold, Foreground = _t.Text, VerticalAlignment = VerticalAlignment.Center };
            var panel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            panel.Children.Add(_stepText);
            _stepSmall = new TextBlock { Text = small, FontSize = 24, Foreground = _t.TextDim, Margin = new Thickness(28, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            panel.Children.Add(_stepSmall);
            _body.Children.Add(new Viewbox { StretchDirection = StretchDirection.DownOnly, Child = panel });
            return;
        }

        var chips = new UniformGrid { Rows = 1, VerticalAlignment = VerticalAlignment.Stretch };
        var lvl = nav.Current;
        if (!nav.IsOpen || lvl == null)
        {
            // Ruhezustand: das Menü ist schon zu sehen – so weiß man vorher, was beim Halten kommt.
            foreach (var it in d.RootItems()) chips.Children.Add(Chip(it.Label, false, dim: true));
            _body.Children.Add(chips);
            return;
        }
        for (int i = 0; i < lvl.Items.Count; i++)
        {
            var it = lvl.Items[i];
            if (it.IsNeutral) continue;
            string text = it.Label.Length > 26 ? it.Label[..26] + "…" : it.Label;
            chips.Children.Add(Chip(text, lvl.Highlight == i));
        }
        _body.Children.Add(chips);
    }

    /// <summary>Chip mit fester Schriftgröße (einheitlich lesbar); zu lange Texte werden mit „…“ gekürzt.</summary>
    private Border Chip(string text, bool hi, bool dim = false)
    {
        var tb = new TextBlock
        {
            Text = text, FontSize = 21, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Foreground = hi ? _t.HiText : dim ? _t.TextDim : _t.Text, Margin = new Thickness(8, 0, 8, 0),
        };
        var grid = new Grid();
        grid.Children.Add(tb);
        var inner = new Border
        {
            Background = hi ? _t.HiFill : dim ? Brushes.Transparent : _t.Surface,
            BorderBrush = hi ? _t.HiInner : _t.Border,
            BorderThickness = new Thickness(hi ? 3 : 1), CornerRadius = new CornerRadius(11), Child = grid,
        };
        var outer = new Border
        {
            Margin = new Thickness(3), CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(hi ? 2 : 0), BorderBrush = hi ? _t.HiOuter : null, Child = inner,
        };
        if (hi) AttachStepBar(grid, outer, slim: true);
        return outer;
    }

    // ================================================================== Schreib-Modus: Wortampel

    private const string CommandColor = "#64748B", WordColor = "#2563EB";

    private void RenderKeyboard(KeyboardController kb, AppSettings s, TimeSpan now)
    {
        var nav = kb.Nav;
        var levels = nav.Levels;
        if (kb.IsMorse)
        {
            if (nav.IsOpen) RenderTiles(nav);
            else RenderMorse(kb, s, now);
            return;
        }
        bool commands = levels.Count >= 2 && levels[1].Owner?.Tag is CommandsRowTag;
        if (commands) { RenderTiles(nav); return; }

        object? rowHi = levels.Count == 1 ? levels[0].Current?.Tag : null;
        object? selRow = levels.Count >= 2 ? levels[1].Owner?.Tag : null;
        object? keyHi = levels.Count == 2 ? levels[1].Current?.Tag : null;
        object? selKey = levels.Count >= 3 ? levels[2].Owner?.Tag : null;
        object? charHi = levels.Count == 3 ? levels[2].Current?.Tag : null;
        bool scanningRows = levels.Count == 1;
        bool inRow = levels.Count >= 2;
        bool wordsBand = kb.WordsShown;

        // Bänder in Scan-Reihenfolge von oben nach unten: Befehle (Feld 0) · Wörter · Farbzeilen.
        // In der Tasten-/Buchstabenebene wächst die gewählte Zeile, die anderen werden schmal.
        var bands = new List<(object Tag, double Weight)> { (CommandsRowTag.I, inRow ? 0.4 : 0.62) };
        if (wordsBand) bands.Add((SuggestionsRowTag.I, inRow ? (Equals(selRow, SuggestionsRowTag.I) ? 2.0 : 0.45) : 0.9));
        var layout = kb.ActiveLayout;
        bool shaped = layout.KeyboardShape;
        // Ampelfarben nur bei der Wortampel; QWERTZ hat eigene Reihenfarben (farbenblind-sicher auf Wunsch).
        bool ampel = s.Keyboard.Kind == KeyboardKind.Wortampel && !shaped && layout.SourceFile == null;   // eigene Tastaturen behalten ihre Farben
        double maxUnits = shaped ? layout.Rows.Max(r => r.Units) : 0;
        for (int r = 0; r < layout.Rows.Count; r++)
            bands.Add((new RowTag(r), inRow ? (Equals(selRow, new RowTag(r)) ? 2.4 : 0.5) : layout.Rows[r].Height));
        var style = layout.Style;
        bool lights = style?.Lights ?? true;

        double bodyH = Math.Max(120, ViewH - HeaderDip - 14);
        double unit = bodyH / bands.Sum(b => b.Weight);
        foreach (var b in bands) _body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(b.Weight, GridUnitType.Star) });

        for (int i = 0; i < bands.Count; i++)
        {
            var (tag, weight) = bands[i];
            bool isHi = Equals(tag, rowHi);
            bool isSel = Equals(tag, selRow);
            double opacity = scanningRows ? (isHi ? 1 : 0.65) : inRow ? (isSel ? 1 : 0.45) : 1;
            double bandH = unit * weight;
            Grid band;

            if (tag is RowTag t)
            {
                var lr = layout.Rows[t.Row];
                string color = Views.Theme.RowColor(s, t.Row, lr.Color, ampel);
                band = Band(color, lr.Symbol ?? Views.Theme.RowShape(t.Row), isHi || isSel, opacity, bandH, !lights ? 0 : shaped ? 100 : null);
                Panel content = (UniformGrid)band.Children[^1];
                if (shaped) content = KeyGrid(band, lr, maxUnits);
                double scale = style?.TextScale ?? 1;
                double keyFont = Math.Clamp(bandH * 0.5, 12, 72) * scale;
                double charFont = Math.Clamp(bandH * 0.62, 18, 110) * scale;
                // Geöffnete Gruppe: Sie bekommt die ganze Reihe – Gruppen haben oft mehr Tasten als ein Buchstabenfeld.
                if (selKey is KeyTag open && open.Row == t.Row && lr.Keys[open.Key].IsGroup)
                {
                    var gc = GroupCard(kb, layout, lr, lr.Keys[open.Key].Color ?? color, charFont);
                    if (content is Grid g) Grid.SetColumnSpan(gc, Math.Max(1, g.ColumnDefinitions.Count - 1));
                    content.Children.Add(gc);
                }
                else
                for (int k = 0; k < lr.Keys.Count; k++)
                {
                    var keyTag = new KeyTag(t.Row, k);
                    var def = lr.Keys[k];
                    Control card = Equals(selKey, keyTag)
                        ? CharsCard(kb, def, t.Row, k, color, charHi, charFont)
                        : Card(kb.KeyCaption(def), def.Number, def.Color ?? color, Equals(keyHi, keyTag), keyFont,
                            active: def.Action == KeyAction.Shift && kb.ShiftActive, look: Look(layout, lr, def));
                    if (selKey != null && !Equals(selKey, keyTag)) card.Opacity = 0.35;   // Buchstabenebene: Rest zurücknehmen
                    if (shaped) Grid.SetColumn(card, k + (lr.Indent > 0 ? 1 : 0));
                    content.Children.Add(card);
                }
            }
            else if (tag is CommandsRowTag)
            {
                band = Band(CommandColor, "0", isHi, opacity, bandH);
                var content = (UniformGrid)band.Children[1];
                string label = _holdStyle
                    ? "Befehle  –  kurz tippen:   ␣ Leerzeichen  ·  ⌫ Löschen  ·  ⏎ Enter  ·  ⇧ Groß  ·  123  ·  🖱 Klicken"
                    : "Befehle:   ␣ Leerzeichen  ·  ⌫ Löschen  ·  ⏎ Enter  ·  ⇧ Groß  ·  123  ·  🖱 Klicken";
                content.Children.Add(Card(label, null, CommandColor, isHi, Math.Clamp(bandH * 0.42, 12, 26), accentStripe: false));
            }
            else
            {
                band = Band(WordColor, "✎", isHi || isSel, opacity, bandH);
                var content = (UniformGrid)band.Children[1];
                double font = Math.Clamp(bandH * 0.5, 12, 56);
                var words = isSel && levels.Count >= 2
                    ? levels[1].Items.Where(x => !x.IsNeutral).Select(x => x.Label).ToList()
                    : (IReadOnlyList<string>)kb.Suggestions;
                if (words.Count == 0)
                    content.Children.Add(Card(kb.PrivateField ? "Im Passwortfeld gibt es keine Wortvorschläge" : "Kein passendes Wort – einfach weiterschreiben",
                        null, WordColor, false, font * 0.7, dim: true));
                for (int w = 0; w < words.Count; w++)
                    content.Children.Add(Card(words[w], null, WordColor, isSel && Equals(keyHi, new SuggestionTag(w)), font));
            }

            if (isHi) AddRowFrame(band);
            Grid.SetRow(band, i);
            _body.Children.Add(band);
        }
    }

    /// <summary>
    /// Tasten wie auf der Computertastatur: jede so breit wie angegeben (⌫, Enter, Leertaste), Reihen eingerückt.
    /// Alle Reihen teilen dieselbe Einheit, damit die Tasten bündig übereinander stehen.
    /// </summary>
    private static Grid KeyGrid(Grid band, LayoutRow row, double maxUnits)
    {
        var grid = new Grid();
        if (row.Indent > 0) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(row.Indent, GridUnitType.Star) });
        foreach (var k in row.Keys) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(k.Width, GridUnitType.Star) });
        double rest = maxUnits - row.Units;
        if (rest > 0.01) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(rest, GridUnitType.Star) });
        Grid.SetColumn(grid, 1);
        int i = band.Children.Count - 1;   // der Tastenbereich ist immer das letzte Kind (ohne Licht: das einzige)
        band.Children.RemoveAt(i);
        band.Children.Insert(i, grid);
        return grid;
    }

    /// <summary>Ein Band: links das Ampel-Licht (Farbe + Form), rechts die Tasten.</summary>
    private Grid Band(string color, string shape, bool active, double opacity, double height, double? lightColumn = null)
    {
        var band = new Grid { Opacity = opacity, Margin = new Thickness(0, 2, 0, 2) };
        double d = Math.Clamp(height - 10, 24, 84);
        band.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(lightColumn ?? d + 16) });
        band.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var light = new Grid { Width = d, Height = d, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        light.Children.Add(new Ellipse
        {
            Fill = Ui.Brush(color),
            Stroke = active ? _t.HiOuter : _t.Border, StrokeThickness = active ? 4 : 1,
        });
        light.Children.Add(new TextBlock
        {
            Text = shape, FontSize = d * 0.42, FontWeight = FontWeight.Bold, Foreground = Ui.ContrastText(color),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        });
        if (lightColumn != 0) band.Children.Add(light);   // 0 = Tastatur ohne Lichter

        var content = new UniformGrid { Rows = 1 };
        Grid.SetColumn(content, 1);
        band.Children.Add(content);
        return band;
    }

    private void AddRowFrame(Grid band)
    {
        var inner = new Border { BorderBrush = _t.HiInner, BorderThickness = new Thickness(3), CornerRadius = new CornerRadius(13) };
        var frame = new Border
        {
            BorderBrush = _t.HiOuter, BorderThickness = new Thickness(4), CornerRadius = new CornerRadius(16),
            Margin = new Thickness(-4, -3, -4, -3), IsHitTestVisible = false, Child = inner,
        };
        Grid.SetColumnSpan(frame, 2);
        band.Children.Add(frame);
        var host = new Grid { IsHitTestVisible = false };
        Grid.SetColumnSpan(host, 2);
        band.Children.Add(host);
        AttachStepBar(host, frame, slim: false);
    }

    private Control CharsCard(KeyboardController kb, LayoutKey key, int row, int k, string color, object? charHi, double font)
    {
        var grid = new UniformGrid { Rows = 1, Margin = new Thickness(2) };
        for (int c = 0; c < key.Chars.Count; c++)
            grid.Children.Add(Card(kb.LabelChar(key.Chars[c]), null, color, Equals(charHi, new CharTag(row, k, c)), font, accentStripe: false, tight: true));
        return new Border
        {
            Margin = new Thickness(3), CornerRadius = new CornerRadius(14),
            Background = _t.SurfaceAlt, BorderBrush = Ui.Brush(color), BorderThickness = new Thickness(3),
            Child = grid,
        };
    }

    /// <summary>Eine geöffnete Gruppe einer eigenen Tastatur: die Tasten der gerade laufenden Ebene (beliebig tief).</summary>
    private Control GroupCard(KeyboardController kb, KeyboardLayout layout, LayoutRow row, string color, double font)
    {
        var lvl = kb.Nav.Current;
        var grid = new UniformGrid { Rows = 1, Margin = new Thickness(2) };
        if (lvl != null)
        {
            var items = lvl.Items.Select((it, i) => (it, i)).Where(x => !x.it.IsNeutral).ToList();
            double f = font * (items.Count > 6 ? 0.6 : items.Count > 4 ? 0.75 : 1);
            foreach (var (it, i) in items)
            {
                var def = (it.Tag as GroupKeyTag)?.Def;
                string caption = def != null && def.Chars.Count == 1 && def.Label.Length == 0 ? kb.LabelChar(def.Chars[0]) : it.Label;
                grid.Children.Add(Card(caption, null, it.Color ?? color, lvl.Highlight == i, f, accentStripe: false, tight: true,
                    look: def != null ? Look(layout, row, def) : null));
            }
        }
        return new Border
        {
            Margin = new Thickness(3), CornerRadius = new CornerRadius(14),
            Background = _t.SurfaceAlt, BorderBrush = Ui.Brush(color), BorderThickness = new Thickness(3),
            Child = grid,
        };
    }

    /// <summary>Aussehen einer Taste aus der Tastatur-Datei (Taste vor Reihe vor Tastatur). Null = gewohnte Darstellung.</summary>
    private static KeyLook? Look(KeyboardLayout layout, LayoutRow row, LayoutKey key)
    {
        var st = layout.Style;
        if (st == null && row.KeyColor == null && row.TextColor == null && key.Color == null && key.TextColor == null
            && key.Icon == null && key.Image == null && key.Hint == null) return null;
        return new KeyLook(
            Fill: key.Color ?? row.KeyColor ?? st?.Key,
            Fore: key.TextColor ?? row.TextColor ?? st?.Text,
            Icon: key.Icon,
            Image: key.Image != null ? LayoutValidator.ResolveImage(layout, key.Image) : null,
            Hint: key.Hint,
            Font: st?.Font,
            Corner: st?.Corner,
            Gap: st?.Gap,
            Stripe: st?.Stripes ?? true);
    }

    /// <summary>Befehle und ihre Untermenüs als große Kacheln.</summary>
    private void RenderTiles(ScanNavigator nav)
    {
        var lvl = nav.Current;
        if (lvl == null) return;
        var items = lvl.Items.Select((it, i) => (it, i)).Where(x => !x.it.IsNeutral).ToList();
        int cols = items.Count <= 8 ? Math.Max(1, items.Count) : items.Count <= 10 ? 5 : 7;
        int rowsN = (int)Math.Ceiling(items.Count / (double)cols);
        double h = Math.Max(120, ViewH - HeaderDip - 14) / Math.Max(1, rowsN);
        var grid = new UniformGrid { Columns = cols };
        foreach (var (it, i) in items)
            grid.Children.Add(Card(it.Label, null, null, lvl.Highlight == i, Math.Clamp(h * 0.3, 16, 34)));
        _body.Children.Add(grid);
    }

    // ================================================================== Schreib-Modus: Morse

    // Wie die Lämpchen des Spielzeugs: Punkte leuchten grün, Striche rot.
    private const string MorseDot = "#16A34A", MorseDash = "#DC2626";
    private const int MorseDepth = 4;
    private Border? _morseBar;
    private Control? _morseBarHost;
    private TextBlock? _morseBarText;

    /// <summary>
    /// Morse-Tastatur: links der große Kasten „was wird es“, in der Mitte der Morsebaum (Kreis = Punkt, Kasten = Strich,
    /// der eingegebene Weg leuchtet), rechts die Wortvorschläge.
    /// </summary>
    private void RenderMorse(KeyboardController kb, AppSettings s, TimeSpan now)
    {
        var m = kb.Morse;
        string code = m.CodeWithPress(now);
        double bodyH = Math.Max(120, ViewH - HeaderDip - 14);
        double width = Math.Max(600, ViewW - 24);

        _body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2.1, GridUnitType.Star) });
        _body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6.4, GridUnitType.Star) });
        _body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2.1, GridUnitType.Star) });
        double treeW = width * 6.4 / 10.6;

        // ---- links: was gerade entsteht
        var cur = new Grid { Margin = new Thickness(3) };
        cur.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        cur.RowDefinitions.Add(new RowDefinition { Height = new GridLength(0.42, GridUnitType.Star) });
        cur.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        string? letter = code.Length == 0 ? null : MorseCode.Lookup(code);
        string last = m.LastWritten == " " ? "␣" : m.LastWritten;
        string big = code.Length == 0 ? (last.Length > 0 ? kb.LabelChar(last) : "·−")
            : letter != null ? kb.LabelChar(letter) : MorseCode.IsPrefix(code) ? "…" : "?";
        var bigText = new TextBlock
        {
            Text = big, FontSize = Math.Clamp(bodyH * 0.42, 24, 140), FontWeight = FontWeight.Bold,
            Foreground = code.Length == 0 ? _t.TextDim : _t.HiText,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        var bigBox = new Border
        {
            CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(code.Length == 0 ? 1 : 4),
            Background = code.Length == 0 ? _t.Surface : _t.HiFill, BorderBrush = code.Length == 0 ? _t.Border : _t.HiInner,
            Child = new Viewbox { StretchDirection = StretchDirection.DownOnly, Child = bigText, Margin = new Thickness(6) },
        };
        cur.Children.Add(bigBox);
        var codeText = new TextBlock
        {
            Text = code.Length == 0
                ? kb.CorrectionNote is { } fix ? $"korrigiert: {fix}  ·  Löschen = zurück"
                : m.LastWasUnknown ? "unbekannt – nichts geschrieben"
                : m.LastDiscarded ? "verworfen – neu anfangen"
                : last == "⌫" ? "gelöscht" : last.Length > 0 ? "zuletzt geschrieben" : "noch nichts"
                : MorseCode.IsError(code) ? MorseCode.Pretty(code) + "  = löschen" : MorseCode.Pretty(code),
            FontSize = Math.Clamp(bodyH * 0.14, 12, 44), FontWeight = FontWeight.Bold,
            Foreground = code.Length == 0 ? _t.TextDim : _t.Text, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var codeBox = new Viewbox { StretchDirection = StretchDirection.DownOnly, Child = codeText, Margin = new Thickness(2, 4, 2, 0) };
        Grid.SetRow(codeBox, 1);
        cur.Children.Add(codeBox);
        var barHost = new Grid { Height = 26, Margin = new Thickness(0, 2, 0, 0) };
        var bar = new Border { Height = 8, Width = 0, CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        var barText = new TextBlock { FontSize = 13, Foreground = _t.TextDim, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center };
        barHost.Children.Add(new Border { Height = 8, CornerRadius = new CornerRadius(4), Background = _t.SurfaceAlt, VerticalAlignment = VerticalAlignment.Top });
        barHost.Children.Add(bar);
        barHost.Children.Add(barText);
        Grid.SetRow(barHost, 2);
        cur.Children.Add(barHost);
        _morseBar = bar;
        _morseBarHost = barHost;
        _morseBarText = barText;
        _body.Children.Add(cur);

        // ---- Mitte: der Baum
        var tree = MorseTree(kb, code, treeW, bodyH);
        Grid.SetColumn(tree, 1);
        _body.Children.Add(tree);

        // ---- rechts: Wörter und was über den Baum hinausgeht
        var right = new Grid { Margin = new Thickness(3) };
        var deeper = code.Length >= MorseDepth - 1
            ? MorseCode.Tree(MorseCode.MaxLength).Where(n => n.Text != null && n.Code.Length > MorseDepth && n.Code.StartsWith(code, StringComparison.Ordinal)).Take(6).ToList()
            : new List<(string Code, string? Text)>();
        var lines = new List<(string Text, bool Strong)>();
        if (deeper.Count > 0)
        {
            lines.Add(("noch möglich:", false));
            lines.AddRange(deeper.Select(d => ($"{kb.LabelChar(d.Text!)}   {MorseCode.Pretty(d.Code)}", true)));
        }
        else if (s.Keyboard.WordPrediction && !kb.PrivateField)
        {
            var words = kb.Suggestions.Take(KeyboardController.MorseSuggestionCount).ToList();
            lines.Add((words.Count > 0 ? "Lange halten: Wörter laufen – loslassen nimmt:" : "Wörter: noch keine", false));
            lines.AddRange(words.Select((w, i) => ($"{"①②③"[i]}  {w}", true)));
        }
        lines.Add(("dann  ␣ Leerzeichen · ⌫ · ⏎ · Zeichen …", false));
        lines.Add(("· · · · · ·  löscht das letzte Zeichen", false));
        var stack = new UniformGrid { Columns = 1, Rows = lines.Count };
        foreach (var (text, strong) in lines)
            stack.Children.Add(new Viewbox
            {
                StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left,
                Child = new TextBlock
                {
                    Text = text, FontSize = strong ? Math.Clamp(bodyH / lines.Count * 0.6, 12, 34) : Math.Clamp(bodyH / lines.Count * 0.45, 11, 20),
                    FontWeight = strong ? FontWeight.SemiBold : FontWeight.Normal, Foreground = strong ? _t.Text : _t.TextDim,
                },
            });
        right.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(14), Background = _t.Surface, BorderBrush = _t.Border, BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 6, 12, 6), Child = stack,
        });
        Grid.SetColumn(right, 2);
        _body.Children.Add(right);
    }

    /// <summary>Der Morsebaum: oben die Wurzel, jede Ebene ein Zeichen mehr – links Punkt, rechts Strich.</summary>
    private Control MorseTree(KeyboardController kb, string code, double w, double h)
    {
        var canvas = new Canvas { Width = w, Height = h, ClipToBounds = false };
        double top = Math.Min(30, h * 0.12);
        double gap = (h - top - 6) / (MorseDepth + 0.15);
        double Y(int d) => top + (d - 0.5) * gap + gap * 0.5;
        double X(int d, int i) => (i + 0.5) / (1 << d) * w;
        double NodeH(int d) => Math.Min(gap * 0.74, Math.Min(64, w / (1 << d) * 0.62));

        // Wurzel mit „Antenne“ wie beim Spielzeug
        double rootY = top * 0.5 + 2;
        bool started = code.Length > 0;
        canvas.Children.Add(new Line { StartPoint = new Point(w / 2, 0), EndPoint = new Point(w / 2, rootY), Stroke = _t.TextDim, StrokeThickness = 3 });
        var root = new Ellipse { Width = 14, Height = 14, Fill = started ? _t.HiFill : _t.TextDim, Stroke = _t.HiInner, StrokeThickness = started ? 2 : 0 };
        Canvas.SetLeft(root, w / 2 - 7); Canvas.SetTop(root, rootY - 7);

        var nodes = MorseCode.Tree(MorseDepth);
        // erst alle Äste, dann die Knoten darüber
        foreach (var (c, _) in nodes)
        {
            int d = c.Length, i = Index(c);
            double px = d == 1 ? w / 2 : X(d - 1, i >> 1), py = d == 1 ? rootY : Y(d - 1);
            bool onPath = code.StartsWith(c, StringComparison.Ordinal);
            canvas.Children.Add(new Line
            {
                StartPoint = new Point(px, py), EndPoint = new Point(X(d, i), Y(d)),
                Stroke = onPath ? Ui.Brush(c[^1] == MorseCode.Dot ? MorseDot : MorseDash) : _t.Border,
                StrokeThickness = onPath ? 5 : 2,
            });
        }
        canvas.Children.Add(root);

        foreach (var (c, text) in nodes)
        {
            int d = c.Length, i = Index(c);
            bool dot = c[^1] == MorseCode.Dot;
            bool onPath = code.StartsWith(c, StringComparison.Ordinal);
            bool current = c == code;
            // Was als Nächstes erreichbar ist, bleibt deutlich – der Rest tritt zurück.
            bool next = c.Length == code.Length + 1 && c.StartsWith(code, StringComparison.Ordinal);
            double nh = NodeH(d) * (text == null ? 0.55 : 1);
            double nw = dot ? nh : nh * 1.55;
            string led = dot ? MorseDot : MorseDash;

            Shape shape = dot ? new Ellipse() : new Rectangle { RadiusX = nh * 0.18, RadiusY = nh * 0.18 };
            shape.Width = nw;
            shape.Height = nh;
            shape.Fill = current ? _t.HiFill : onPath ? Ui.Brush(led) : _t.Surface;
            shape.Stroke = current ? _t.HiInner : onPath || next ? Ui.Brush(led) : _t.Border;
            shape.StrokeThickness = current ? 5 : onPath || next ? 3 : 1.5;
            var host = new Grid { Width = nw, Height = nh, Opacity = started && !onPath && !next ? 0.4 : 1 };
            host.Children.Add(shape);
            if (text != null)
                host.Children.Add(new Viewbox
                {
                    Margin = new Thickness(nh * 0.14), StretchDirection = StretchDirection.DownOnly,
                    Child = new TextBlock
                    {
                        Text = kb.LabelChar(text), FontSize = nh * 0.62, FontWeight = FontWeight.Bold,
                        Foreground = current ? _t.HiText : onPath ? Ui.ContrastText(led) : _t.Text,
                    },
                });
            if (current)
            {
                // Doppelrahmen wie bei jeder Markierung
                var ring = new Border
                {
                    BorderBrush = _t.HiOuter, BorderThickness = new Thickness(3),
                    CornerRadius = new CornerRadius(dot ? nh : nh * 0.3), Margin = new Thickness(-5),
                };
                host.Children.Insert(0, ring);
            }
            Canvas.SetLeft(host, X(d, i) - nw / 2);
            Canvas.SetTop(host, Y(d) - nh / 2);
            canvas.Children.Add(host);
        }
        return new Viewbox { Child = canvas, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(4, 0, 4, 0) };
    }

    /// <summary>Position eines Codes in seiner Ebene: Punkt = 0, Strich = 1, von links gelesen.</summary>
    private static int Index(string code)
    {
        int i = 0;
        foreach (char ch in code) i = (i << 1) | (ch == MorseCode.Dash ? 1 : 0);
        return i;
    }

    // ================================================================== Bausteine

    /// <summary>
    /// Kachel. Normal: ruhige Fläche mit farbigem Akzentstreifen oben.
    /// Markiert: weiße Fläche, schwarze Schrift, schwarz-weißer Doppelrahmen, Ablaufbalken unten.
    /// </summary>
    private Border Card(string text, string? badge, string? accentColor, bool hi, double fontSize,
        bool dim = false, bool accentStripe = true, bool tight = false, bool active = false, KeyLook? look = null)
    {
        var grid = new Grid();
        if (look != null && !look.Stripe) accentStripe = false;
        // Eigene Schriftfarbe gilt nur ohne Markierung – die Markierung sieht überall gleich aus.
        IBrush fore = hi ? _t.HiText : dim ? _t.TextDim : look?.Fore != null ? Ui.Brush(look.Fore) : _t.Text;
        var label = new TextBlock
        {
            Text = text, FontSize = fontSize, FontWeight = FontWeight.SemiBold,
            Foreground = fore, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
        };
        if (look?.Font is { } font) label.FontFamily = new FontFamily(font + ", " + FontFamily.Name);
        Control content = label;
        if (look != null && (look.Icon != null || look.Image != null || look.Hint != null))
        {
            // Flache Reihen: Symbol neben dem Text, sonst darüber.
            bool flat = fontSize < 50;
            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Orientation = flat ? Orientation.Horizontal : Orientation.Vertical };
            if (look.Image != null && LoadImage(look.Image) is { } img)
                stack.Children.Add(new Image { Source = img, Height = fontSize * (flat ? 1.1 : 1.6), Margin = flat ? new Thickness(0, 0, 8, 0) : new Thickness(0, 2, 0, 2) });
            else if (look.Icon != null && look.Icon != text)
                stack.Children.Add(new TextBlock
                {
                    Text = look.Icon, FontSize = fontSize * (flat ? 0.95 : 1.3), Foreground = fore, HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center, Margin = flat ? new Thickness(0, 0, 8, 0) : new Thickness(0),
                });
            if (text.Length > 0)
            {
                if (stack.Children.Count > 0 && !flat) label.FontSize = fontSize * 0.62;
                label.VerticalAlignment = VerticalAlignment.Center;
                stack.Children.Add(label);
            }
            if (look.Hint != null && !flat)
                stack.Children.Add(new TextBlock
                {
                    Text = look.Hint, FontSize = fontSize * 0.34, Foreground = fore, Opacity = 0.75,
                    HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center,
                });
            content = stack;
        }
        grid.Children.Add(new Viewbox
        {
            // Oben Platz für den Farbstreifen – sonst verdeckt er in niedrigen Zeilen die Umlaut-Punkte (Ä Ö Ü).
            Margin = tight ? new Thickness(4, accentStripe && accentColor != null ? 5 : 1, 4, 1) : new Thickness(12, accentStripe && accentColor != null ? 6 : 2, 12, 2),
            StretchDirection = StretchDirection.DownOnly,
            Child = content,
        });
        if (!string.IsNullOrEmpty(badge))
            grid.Children.Add(new TextBlock
            {
                Text = badge, FontSize = Math.Clamp(fontSize * 0.34, 11, 18), FontWeight = FontWeight.Bold, Margin = new Thickness(9, 6, 0, 0),
                Foreground = hi ? _t.HiText : _t.TextDim,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            });
        if (accentStripe && accentColor != null && !hi)
            grid.Children.Add(new Border
            {
                Height = 5, VerticalAlignment = VerticalAlignment.Top, Background = Ui.Brush(accentColor),
                CornerRadius = new CornerRadius(10, 10, 0, 0),
            });

        var inner = new Border
        {
            // „Eingerastet“ (⇧ an): Fläche in der Akzentfarbe – so sieht man, dass groß geschrieben wird.
            Background = hi ? _t.HiFill : active && accentColor != null ? Ui.Brush(accentColor) : dim ? Brushes.Transparent
                : look?.Fill != null ? Ui.Brush(look.Fill) : _t.Surface,
            BorderBrush = hi ? _t.HiInner : _t.Border,
            BorderThickness = new Thickness(hi ? (tight ? 3 : 4) : 1),
            CornerRadius = new CornerRadius(look?.Corner is { } c ? Math.Max(0, c - 3) : 11),
            Child = grid,
        };
        var outer = new Border
        {
            Margin = new Thickness(look?.Gap is { } g ? g / 2 : 3),
            CornerRadius = new CornerRadius(look?.Corner ?? 14),
            BorderThickness = new Thickness(hi ? (tight ? 2 : 3) : 0),
            BorderBrush = hi ? _t.HiOuter : null,
            Child = inner,
        };
        if (hi) AttachStepBar(grid, outer, slim: tight);
        return outer;
    }

    private static readonly Dictionary<string, IImage?> Images = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Bild einer Taste laden (einmal, dann aus dem Zwischenspeicher). Fehlt es, bleibt die Taste ohne Bild.</summary>
    private static IImage? LoadImage(string path)
    {
        if (Images.TryGetValue(path, out var cached)) return cached;
        IImage? img = null;
        try
        {
            if (File.Exists(path))
            {
                using var fs = File.OpenRead(path);
                img = Avalonia.Media.Imaging.Bitmap.DecodeToHeight(fs, 256);
            }
        }
        catch (Exception ex) { MouseScan.Mac.Services.Log.Error("Tastenbild " + path, ex); }
        Images[path] = img;
        return img;
    }

    /// <summary>Tastenbilder neu laden (nach Änderungen an den Tastatur-Dateien).</summary>
    public static void ForgetImages() => Images.Clear();

    /// <summary>Ablaufbalken: zeigt, wann die Markierung weiterspringt (hilft beim Timing).</summary>
    private void AttachStepBar(Panel host, Control measure, bool slim)
    {
        var bar = new Border
        {
            Height = slim ? 4 : 6, Width = 0, CornerRadius = new CornerRadius(3), Margin = new Thickness(6, 0, 6, slim ? 1 : 4),
            Background = Ui.Brush("#FF2563EB"),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom,
            IsHitTestVisible = false,
        };
        host.Children.Add(bar);
        _stepBar = bar;
        _stepHost = measure;
    }
}

/// <summary>
/// Das Fenster der Leiste – der Inhalt ist <see cref="DockView"/> (dieselbe Ansicht zeigt die Einführung).
/// Fensterebene und „nie aktivieren“ setzt die App über das native Fenster.
/// </summary>
internal sealed class DockWindow : Window
{
    /// <summary>Tastenkürzel für die Pause, wie es die App registriert (steht im Hinweis der Leiste).</summary>
    // TODO Mac: an das Kürzel anpassen, das MacApp tatsächlich registriert.
    public static string PauseShortcut { get; set; } = "⌃⌥P";

    private readonly DockView _view = new();

    public DockWindow()
    {
        Ui.Overlay(this, transparent: false);
        Title = "Mouse Scan";
        Content = _view;
    }

    public void ApplyTheme(Theme t)
    {
        FontFamily = t.Font;
        _view.ApplyTheme(t);
    }

    public void Tick(AppController app, DockState st) => _view.Tick(app, st);
    public void Render(AppController app, DockState st, AppSettings s) => _view.Render(app, st, s);
}

/// <summary>Aussehen einer Taste aus einer eigenen Tastatur-Datei.</summary>
internal sealed record KeyLook(string? Fill, string? Fore, string? Icon, string? Image, string? Hint, string? Font,
    double? Corner, double? Gap, bool Stripe);
