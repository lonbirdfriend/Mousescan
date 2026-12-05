using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using MouseScan.Core;
using MouseScan.Core.Keyboard;
using MouseScan.Core.Mouse;
using MouseScan.Core.Scanning;
using MouseScan.Core.Settings;

namespace MouseScan.App.Views;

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
/// Die Mouse-Scan-Leiste: am Bildschirmrand angedockt (Windows reserviert den Platz wie bei der Taskleiste).
/// Klick-Modus: schmale Leiste mit dem Menü bzw. der Anweisung für den Linien-Scan. Schreib-Modus: die Wortampel.
/// Bekommt nie den Fokus – Eingaben landen im Programm dahinter.
/// </summary>
internal sealed class DockWindow : Window
{
    private const double HeaderDip = 70;

    private Theme _t = Theme.Dark;
    private readonly Border _root = new();
    private readonly Border _neutral = new();
    private readonly TextBlock _neutralText = new();
    private readonly Ellipse _lamp = new() { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _title = new() { FontSize = 24, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _hint = new() { FontSize = 19, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Border _preview = new();
    private readonly TextBlock _previewText = new() { FontSize = 22, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Border _bar = new() { Height = 5, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
    private readonly Grid _body = new() { Margin = new Thickness(12, 2, 12, 10) };
    private Border? _stepBar;
    private FrameworkElement? _stepHost;
    private TextBlock? _stepText;
    private TextBlock? _stepSmall;
    private bool _fineCancelShown;
    private bool _holdStyle = true;

    public DockWindow()
    {
        Ui.Overlay(this, clickThrough: false);
        Title = "Mouse Scan";
        Content = BuildFrame();
    }

    private UIElement BuildFrame()
    {
        _neutral.CornerRadius = new CornerRadius(12);
        _neutral.Padding = new Thickness(16, 6, 16, 6);
        _neutral.Margin = new Thickness(0, 0, 16, 0);
        _neutral.Child = _neutralText;
        _neutralText.FontSize = 20;
        _neutralText.FontWeight = FontWeights.SemiBold;

        _preview.CornerRadius = new CornerRadius(12);
        _preview.Padding = new Thickness(16, 4, 16, 4);
        _preview.Margin = new Thickness(16, 0, 0, 0);
        _preview.MinWidth = 360;
        _preview.MaxWidth = 820;
        _preview.Child = _previewText;

        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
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
        _bar.Width = ActualWidth * st.HideProgress;
        _bar.Background = _t.Text;

        if (_stepBar != null && _stepHost != null)
            _stepBar.Width = Math.Max(0, _stepHost.ActualWidth - 12) * nav.StepProgress(st.Now);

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
            AppMode.Keyboard => "Schreiben",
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
        _preview.Visibility = kb ? Visibility.Visible : Visibility.Collapsed;
        _previewText.Text = string.IsNullOrEmpty(st.Preview) ? "…" : st.Preview + "▌";

        if (kb) RenderKeyboard(app.Keyboard, s);
        else if (app.Mode == AppMode.Desktop && !st.Paused) RenderDesktop(nav, app.Desktop);
    }

    /// <summary>Das Schlussfeld jeder Ebene (✕ schließen / ↩ zurück) steht immer an derselben Stelle: oben links.</summary>
    private void RenderNeutral(ScanNavigator nav, bool hidden, string? text = null)
    {
        var lvl = nav.Current;
        bool show = !hidden && nav.IsOpen && lvl != null;
        _neutral.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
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
        if (st.Paused) return st.AutoResumeMinutes > 0 ? $"Strg+Alt+P setzt fort  ·  automatisch nach {st.AutoResumeMinutes} min" : "Strg+Alt+P setzt fort";
        if (app.Mode == AppMode.Sleep) return "Taster drücken blendet Mouse Scan wieder ein";
        bool hold = s.Timing.Style == InteractionStyle.Wortampel;
        var nav = app.Mode == AppMode.Keyboard ? app.Keyboard.Nav : app.Desktop.Nav;

        bool choice = app.Mode == AppMode.Desktop && app.Desktop.Phase == DesktopPhase.Choice;
        if (app.Mode == AppMode.Desktop && app.Desktop.Phase is not (DesktopPhase.Idle or DesktopPhase.Menu or DesktopPhase.Choice))
            return "";   // steht groß in der Leiste
        if (!nav.IsOpen)
            return app.Mode == AppMode.Keyboard
                ? hold ? "Halten: die Zeilen laufen – loslassen nimmt  ·  kurz tippen: Befehle" : "Drücken startet – drücken nimmt, was leuchtet"
                : app.Desktop.ScrollMode
                    ? hold ? "Kurz tippen: runter  ·  Halten: Auswahl läuft – loslassen nimmt  ·  gescrollt wird am Zeichen ⇕"
                           : "Drücken startet – drücken nimmt, was leuchtet  ·  gescrollt wird am Zeichen ⇕"
                    : hold ? "Kurz tippen: klicken  ·  Halten: Menü läuft – loslassen nimmt" : "Drücken startet – drücken nimmt, was leuchtet";
        if (nav.State == NavState.Repeating) return "wird wiederholt, solange gehalten wird";
        if (nav.State == NavState.WaitRelease) return "loslassen";
        var l = nav.Current;
        if (l == null) return "";
        if (choice) return l.Parked ? "Ende – loslassen: es wird nicht geklickt"
            : l.Held ? "weiter halten … loslassen klickt so, wie es leuchtet" : "läuft von selbst … drücken klickt so, wie es leuchtet";
        if (l.Parked) return $"Ende – loslassen = {nav.NeutralMeaning}"
            + (nav.Levels.Count == 1 && s.Timing.HideHoldMs > 0 ? $"  ·  {s.Timing.HideHoldMs / 1000.0:0.#} s weiter halten blendet aus" : "");
        if (l.Waiting) return "loslassen – dann läuft die Auswahl von selbst, drücken nimmt";
        return l.Held ? "weiter halten … loslassen nimmt, was leuchtet" : "läuft von selbst … drücken nimmt, was leuchtet";
    }

    // ================================================================== Klick-Modus

    /// <summary>Große, einfache Anweisung für den Linien-Scan: was passiert gerade, was ist zu tun.</summary>
    private static (string big, string small) StepInstruction(DesktopController d)
    {
        string goal = d.PendingClick switch
        {
            ClickKind.Point => "über der Stelle ist, an der gescrollt werden soll",
            ClickKind.Drag when d.DragFrom == null => "über dem Startpunkt ist",
            _ => "über dem Ziel ist",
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
            DesktopPhase.FineX => ("Die Linie steht", "Loslassen: weiter  ·  zu weit? Gedrückt halten – sie läuft langsam zurück"),
            DesktopPhase.SweepY => ("② Die Linie läuft nach unten", "Drücken, wenn sie " + goal
                + (d.ChoiceAhead || d.PendingClick is ClickKind.Point or ClickKind.Drag or ClickKind.Hover ? "" : " – dann wird geklickt")),
            DesktopPhase.FineY => ("Die Linie steht", "Loslassen: " + done + "  ·  zu weit? Gedrückt halten – sie läuft langsam zurück"),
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
            _stepText = new TextBlock { Text = big, FontSize = 30, FontWeight = FontWeights.Bold, Foreground = _t.Text, VerticalAlignment = VerticalAlignment.Center };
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
            Text = text, FontSize = 21, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis,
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

    private void RenderKeyboard(KeyboardController kb, AppSettings s)
    {
        var nav = kb.Nav;
        var levels = nav.Levels;
        bool commands = levels.Count >= 2 && levels[1].Owner?.Tag is CommandsRowTag;
        if (commands) { RenderTiles(nav); return; }

        object? rowHi = levels.Count == 1 ? levels[0].Current?.Tag : null;
        object? selRow = levels.Count >= 2 ? levels[1].Owner?.Tag : null;
        object? keyHi = levels.Count == 2 ? levels[1].Current?.Tag : null;
        object? selKey = levels.Count >= 3 ? levels[2].Owner?.Tag : null;
        object? charHi = levels.Count == 3 ? levels[2].Current?.Tag : null;
        bool scanningRows = levels.Count == 1;
        bool inRow = levels.Count >= 2;
        bool wordsBand = s.Keyboard.WordPrediction;

        // Bänder in Scan-Reihenfolge von oben nach unten: Befehle (Feld 0) · Wörter · Farbzeilen.
        // In der Tasten-/Buchstabenebene wächst die gewählte Zeile, die anderen werden schmal.
        var bands = new List<(object Tag, double Weight)> { (CommandsRowTag.I, inRow ? 0.4 : 0.62) };
        if (wordsBand) bands.Add((SuggestionsRowTag.I, inRow ? (Equals(selRow, SuggestionsRowTag.I) ? 2.0 : 0.45) : 0.9));
        for (int r = 0; r < kb.Layout.Rows.Count; r++)
            bands.Add((new RowTag(r), inRow ? (Equals(selRow, new RowTag(r)) ? 2.4 : 0.5) : 1.0));

        double bodyH = Math.Max(120, ActualHeight - HeaderDip - 14);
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
                var lr = kb.Layout.Rows[t.Row];
                string color = Theme.RowColor(s, t.Row, lr.Color);
                band = Band(color, Theme.RowShape(t.Row), isHi || isSel, opacity, bandH);
                var content = (UniformGrid)band.Children[1];
                double keyFont = Math.Clamp(bandH * 0.5, 12, 72);
                double charFont = Math.Clamp(bandH * 0.62, 18, 110);
                for (int k = 0; k < lr.Keys.Count; k++)
                {
                    var keyTag = new KeyTag(t.Row, k);
                    UIElement card = Equals(selKey, keyTag)
                        ? CharsCard(kb, lr.Keys[k], t.Row, k, color, charHi, charFont)
                        : Card(KeyLabel(kb, lr.Keys[k]), lr.Keys[k].Number, color, Equals(keyHi, keyTag), keyFont);
                    if (selKey != null && !Equals(selKey, keyTag)) card.Opacity = 0.35;   // Buchstabenebene: Rest zurücknehmen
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

    private string KeyLabel(KeyboardController kb, LayoutKey key) =>
        !string.IsNullOrEmpty(key.Label) ? key.Label : string.Join("  ", key.Chars.Select(kb.LabelChar));

    /// <summary>Ein Band: links das Ampel-Licht (Farbe + Form), rechts die Tasten.</summary>
    private Grid Band(string color, string shape, bool active, double opacity, double height)
    {
        var band = new Grid { Opacity = opacity, Margin = new Thickness(0, 2, 0, 2) };
        double d = Math.Clamp(height - 10, 24, 84);
        band.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(d + 16) });
        band.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var light = new Grid { Width = d, Height = d, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        light.Children.Add(new Ellipse
        {
            Fill = Ui.Brush(color),
            Stroke = active ? _t.HiOuter : _t.Border, StrokeThickness = active ? 4 : 1,
        });
        light.Children.Add(new TextBlock
        {
            Text = shape, FontSize = d * 0.42, FontWeight = FontWeights.Bold, Foreground = Ui.ContrastText(color),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        });
        band.Children.Add(light);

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

    private UIElement CharsCard(KeyboardController kb, LayoutKey key, int row, int k, string color, object? charHi, double font)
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

    /// <summary>Befehle und ihre Untermenüs als große Kacheln.</summary>
    private void RenderTiles(ScanNavigator nav)
    {
        var lvl = nav.Current;
        if (lvl == null) return;
        var items = lvl.Items.Select((it, i) => (it, i)).Where(x => !x.it.IsNeutral).ToList();
        int cols = items.Count <= 8 ? Math.Max(1, items.Count) : items.Count <= 10 ? 5 : 7;
        int rowsN = (int)Math.Ceiling(items.Count / (double)cols);
        double h = Math.Max(120, ActualHeight - HeaderDip - 14) / Math.Max(1, rowsN);
        var grid = new UniformGrid { Columns = cols };
        foreach (var (it, i) in items)
            grid.Children.Add(Card(it.Label, null, null, lvl.Highlight == i, Math.Clamp(h * 0.3, 16, 34)));
        _body.Children.Add(grid);
    }

    // ================================================================== Bausteine

    /// <summary>
    /// Kachel. Normal: ruhige Fläche mit farbigem Akzentstreifen oben.
    /// Markiert: weiße Fläche, schwarze Schrift, schwarz-weißer Doppelrahmen, Ablaufbalken unten.
    /// </summary>
    private Border Card(string text, string? badge, string? accentColor, bool hi, double fontSize,
        bool dim = false, bool accentStripe = true, bool tight = false)
    {
        var grid = new Grid();
        grid.Children.Add(new Viewbox
        {
            Margin = tight ? new Thickness(4, 1, 4, 1) : new Thickness(12, 2, 12, 2),
            StretchDirection = StretchDirection.DownOnly,
            Child = new TextBlock
            {
                Text = text, FontSize = fontSize, FontWeight = FontWeights.SemiBold,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight, LineHeight = fontSize * 1.08,
                Foreground = hi ? _t.HiText : dim ? _t.TextDim : _t.Text,
            },
        });
        if (!string.IsNullOrEmpty(badge))
            grid.Children.Add(new TextBlock
            {
                Text = badge, FontSize = Math.Clamp(fontSize * 0.34, 11, 18), FontWeight = FontWeights.Bold, Margin = new Thickness(9, 6, 0, 0),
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
            Background = hi ? _t.HiFill : dim ? Brushes.Transparent : _t.Surface,
            BorderBrush = hi ? _t.HiInner : _t.Border,
            BorderThickness = new Thickness(hi ? (tight ? 3 : 4) : 1),
            CornerRadius = new CornerRadius(11),
            Child = grid,
        };
        var outer = new Border
        {
            Margin = new Thickness(3),
            CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(hi ? (tight ? 2 : 3) : 0),
            BorderBrush = hi ? _t.HiOuter : null,
            Child = inner,
        };
        if (hi) AttachStepBar(grid, outer, slim: tight);
        return outer;
    }

    /// <summary>Ablaufbalken: zeigt, wann die Markierung weiterspringt (hilft beim Timing).</summary>
    private void AttachStepBar(Panel host, FrameworkElement measure, bool slim)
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
