using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using MouseScan.Core.Settings;
using MouseScan.Core.Setup;
using MouseScan.Mac.Platform;

namespace MouseScan.Mac.Views;

/// <summary>
/// Die Einrichtung – vollständig mit dem einen Taster bedienbar (Ablauf: <see cref="SetupWizard"/>):
/// Die Auswahl läuft langsam von selbst durch, Drücken nimmt, was gerade leuchtet.
/// Wer hilft, kann die Felder auch mit der Maus anklicken.
/// </summary>
internal sealed class FirstRunWindow : Window
{
    private static readonly SolidColorBrush Ink = Ui.Brush("#FF111827"), Dim = Ui.Brush("#FF4B5563"),
        Soft = Ui.Brush("#FFF3F6F9"), Line = Ui.Brush("#FFD1D5DB"), Blue = Ui.Brush("#FF2563EB"),
        Green = Ui.Brush("#FF16A34A"), Slate = Ui.Brush("#FF333A46");

    private readonly SetupWizard _wizard;
    private readonly ISwitchHub _hub;
    private readonly Func<TimeSpan> _clock;
    private readonly Action<AppSettings> _finish;
    private readonly Action _openSettings;
    private readonly TextBlock _stepLabel = new() { FontSize = 16, Foreground = Dim, VerticalAlignment = VerticalAlignment.Bottom };
    private readonly TextBlock _title = new() { FontSize = 34, FontWeight = FontWeight.Bold, Foreground = Ink, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _text = new() { FontSize = 19, Foreground = Dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 18) };
    private readonly Grid _body = new();
    private readonly TextBlock _foot = new() { FontSize = 16, Foreground = Dim, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(15) };   // wie die Leiste: Markierung ohne Verzögerung
    private Border? _stepBar;
    private Control? _stepHost;
    private readonly List<Border> _previewChips = new();
    private Border? _previewLine;
    private Control? _previewHost;
    private int _previewShown = -1;
    private readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
    private TourScene? _scene;
    private Border? _sceneFrame;
    private readonly System.Diagnostics.Stopwatch _sceneClock = new();
    private bool _learning;
    private bool _done;
    private DateTime _lastActivity = DateTime.Now;

    /// <param name="switchKnown">Die Einrichtung wurde mit dem Taster geöffnet – er muss nicht neu eingelernt werden.</param>
    public FirstRunWindow(AppSettings working, ISwitchHub hub, IFeedback? feedback, bool switchKnown,
        Func<TimeSpan> clock, Action<AppSettings> finish, Action openSettings)
    {
        _hub = hub;
        _clock = clock;
        _finish = finish;
        _openSettings = openSettings;
        Title = "Mouse Scan einrichten";
        Width = 960;
        var screen = Screens.Primary;
        double workH = screen != null ? screen.WorkingArea.Height / screen.Scaling : 824;
        Height = Math.Min(800, workH - 24);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        CanResize = false;
        Topmost = true;
        ShowActivated = true;
        Background = Brushes.White;
        Content = BuildFrame();

        _wizard = new SetupWizard(working, switchKnown, clock());
        _wizard.Changed += OnChanged;
        if (feedback != null)
        {
            _wizard.Feedback += feedback.Play;
            _wizard.Announce += feedback.Speak;
        }

        _hub.RawSwitch += OnSwitch;
        _timer.Tick += (_, _) => OnTimer();
        _timer.Start();
        AddHandler(PointerMovedEvent, (_, _) => _lastActivity = DateTime.Now, RoutingStrategies.Tunnel);
        Closed += (_, _) =>
        {
            _timer.Stop();
            _hub.RawSwitch -= OnSwitch;
            _hub.CancelLearn();
        };
        OnChanged();
    }

    public SetupWizard Wizard => _wizard;

    /// <summary>Für Bilder: das bewegte Bild auf einem festen Zeitpunkt anhalten.</summary>
    public void FreezeScene(double ms)
    {
        _frozenAt = ms;
        SyncScene();
        _scene?.Update(ms);
    }

    private double? _frozenAt;

    /// <summary>Beim Ausprobieren zeigt das Schreib-Bild die Übung (mit der Uhr des Tasters) statt der Vorführung.</summary>
    private void SyncScene()
    {
        if (_scene is not WriteScene write) return;
        write.Practice = _wizard.Practice;
        write.LiveNow = _clock();
    }

    private Control BuildFrame()
    {
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        DockPanel.SetDock(_stepLabel, Dock.Right);
        head.Children.Add(_stepLabel);
        DockPanel.SetDock(_dots, Dock.Right);
        head.Children.Add(_dots);
        var brand = new StackPanel { Orientation = Orientation.Horizontal };
        brand.Children.Add(new Border
        {
            Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Background = Ui.Highlight, Margin = new Thickness(0, 0, 10, 0),
            BorderBrush = Ink, BorderThickness = new Thickness(5),
        });
        brand.Children.Add(new TextBlock { Text = "Mouse Scan", FontSize = 19, FontWeight = FontWeight.Bold, Foreground = Ink, VerticalAlignment = VerticalAlignment.Center });
        brand.Children.Add(new TextBlock { Text = "  einrichten", FontSize = 19, Foreground = Dim, VerticalAlignment = VerticalAlignment.Center });
        head.Children.Add(brand);

        var more = new Button
        {
            Content = "Einstellungen für Assistierende …", Padding = new Thickness(14, 6, 14, 6), Background = Brushes.White, FontSize = 14, Focusable = false,
            BorderBrush = Ui.Brush("#FFADADAD"), BorderThickness = new Thickness(1), Foreground = Ink, VerticalAlignment = VerticalAlignment.Center,
        };
        more.Click += (_, _) => { Close(); _openSettings(); };
        var foot = new DockPanel { Margin = new Thickness(0, 16, 0, 0) };
        DockPanel.SetDock(more, Dock.Right);
        foot.Children.Add(more);
        foot.Children.Add(_foot);

        var root = new DockPanel { Margin = new Thickness(40, 26, 40, 24) };
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(_title, Dock.Top);
        DockPanel.SetDock(_text, Dock.Top);
        DockPanel.SetDock(foot, Dock.Bottom);
        root.Children.Add(head);
        root.Children.Add(_title);
        root.Children.Add(_text);
        root.Children.Add(foot);
        root.Children.Add(_body);
        return root;
    }

    // ------------------------------------------------------------------ Taster & Takt

    private void OnSwitch(bool down, TimeSpan at)
    {
        _lastActivity = DateTime.Now;
        if (_wizard.Practice is { } practice) practice.OnRaw(down, at);   // Ausprobieren: der Taster bedient die Tastatur oben
        else if (down) _wizard.OnPress(at);
    }

    private void OnTimer()
    {
        _wizard.Tick(_clock());
        if (_stepBar != null && _stepHost != null)
            _stepBar.Width = Math.Max(0, _stepHost.Bounds.Width - 28) * _wizard.StepProgress(_clock());
        UpdatePreview();
        SyncScene();
        _scene?.Update(_frozenAt ?? _sceneClock.Elapsed.TotalMilliseconds);

        // Bleibt die Einrichtung 15 Minuten unberührt, endet sie von selbst – niemand bleibt darin hängen.
        // Ein schon bestätigter Taster und die bisherige Auswahl werden übernommen.
        if (!_done && (DateTime.Now - _lastActivity).TotalMinutes >= 15)
        {
            _done = true;
            if (_wizard.Step != SetupStep.Switch)
            {
                _wizard.Settings.General.FirstRunDone = true;
                _finish(_wizard.Settings);
            }
            Close();
        }
    }

    private void OnChanged()
    {
        if (_done) return;
        if (_wizard.Result != SetupResult.Open)
        {
            _done = true;
            if (_wizard.Result == SetupResult.Finished) _finish(_wizard.Settings);
            Close();
            return;
        }
        EnsureLearning();
        Render();
    }

    /// <summary>Im ersten Schritt lauscht der Taster-Dienst auf einen beliebigen Taster – zweimal derselbe bestätigt.</summary>
    private void EnsureLearning()
    {
        bool want = _wizard.Step == SetupStep.Switch;
        if (want && !_learning)
        {
            _learning = true;
            _hub.BeginLearn(l =>
            {
                _learning = false;
                _lastActivity = DateTime.Now;
                _wizard.OnLearned(l.Kind, l.Code, l.DisplayName, _clock());
                // Sofort aktiv: Der Taster wird ab jetzt abgefangen und löst nichts anderes aus.
                _hub.ApplySettings(_wizard.Settings);
                if (!_done) EnsureLearning();
            });
        }
        else if (!want && _learning)
        {
            _learning = false;
            _hub.CancelLearn();
        }
    }

    // ------------------------------------------------------------------ Darstellung

    private const string SwitchFoot = "Die linke Maustaste, Tab und Esc werden nicht eingelernt – sie bleiben für Assistierende frei.";
    private const string ChooseFoot = "Die Markierung läuft von selbst. Taster drücken, wenn das Richtige leuchtet. (Anklicken mit der Maus geht auch.)";

    private void Render()
    {
        _stepBar = null;
        _stepHost = null;
        _previewChips.Clear();
        _previewLine = null;
        _previewHost = null;
        _previewShown = -1;
        var (n, of) = _wizard.Progress;
        _stepLabel.Text = of == 0 ? "" : $"{n} / {of}";
        _dots.Children.Clear();
        for (int i = 1; i <= of; i++)
            _dots.Children.Add(new Border
            {
                Width = i == n ? 26 : 10, Height = 10, CornerRadius = new CornerRadius(5), Margin = new Thickness(3, 0, 3, 0),
                Background = i == n ? Blue : i < n ? Ui.Brush("#FF93C5FD") : Line,
            });
        _title.Text = _wizard.Title;
        _text.Text = _wizard.Text;
        bool guided = of > 0;
        _text.FontSize = guided ? 18 : 19;
        _body.Children.Clear();

        // Einführung: oben das bewegte Bild, darunter die Wahl
        var scene = guided ? TourScene.For(_wizard.Step, SceneVariant(), _wizard.CandidateName != null, _wizard.Settings) : null;
        if (scene == null) { _scene = null; _sceneFrame = null; }
        else if (_scene?.Id != scene.Id)
        {
            _scene = scene;
            _sceneFrame = TourScene.Frame(scene, _wizard.Step == SetupStep.Switch ? 300 : 270);
            _sceneClock.Restart();
            scene.Update(_frozenAt ?? 0);
        }
        if (_sceneFrame != null)
        {
            (_sceneFrame.Parent as Panel)?.Children.Remove(_sceneFrame);
            var panel = new DockPanel();
            DockPanel.SetDock(_sceneFrame, Dock.Top);
            _sceneFrame.Margin = new Thickness(0, 0, 0, 14);
            _sceneFrame.VerticalAlignment = VerticalAlignment.Top;
            panel.Children.Add(_sceneFrame);
            if (_wizard.Practice is { } practice)
            {
                panel.Children.Add(PracticePanel(practice));
                _foot.Text = "Ihr Taster bedient jetzt die Tastatur oben. Geschrieben wird nur hier – nichts landet in anderen Programmen.";
            }
            else if (_wizard.Step == SetupStep.Switch)
            {
                if (_wizard.SwitchWarning.Length > 0)
                    panel.Children.Add(new TextBlock { Text = _wizard.SwitchWarning, FontSize = 16, Foreground = Brushes.DarkOrange, TextWrapping = TextWrapping.Wrap });
                else
                    panel.Children.Add(new Panel());   // füllt den Rest, damit das Bild oben stehen bleibt
                _foot.Text = SwitchFoot;
            }
            else
            {
                panel.Children.Add(OptionsPanel());
                _foot.Text = ChooseFoot;
            }
            _body.Children.Add(panel);
            return;
        }

        switch (_wizard.Step)
        {
            case SetupStep.Switch:
                _body.Children.Add(SwitchPanel());
                _foot.Text = SwitchFoot;
                break;
            case SetupStep.TempoTune when _wizard.TuneArea is { } area:
            {
                var panel = new DockPanel();
                var preview = PreviewPanel(area);
                DockPanel.SetDock(preview, Dock.Top);
                panel.Children.Add(preview);
                panel.Children.Add(OptionsPanel());
                _body.Children.Add(panel);
                _foot.Text = "Die Vorschau oben zeigt das Tempo. Unten läuft die Auswahl ruhig weiter – Taster drücken, wenn das Richtige leuchtet.";
                UpdatePreview();
                break;
            }
            default:
                _body.Children.Add(OptionsPanel());
                _foot.Text = ChooseFoot;
                break;
        }
    }

    /// <summary>Was das Bild zeigen soll: die gerade markierte Wahl – sonst die aktuelle Einstellung.</summary>
    private string SceneVariant()
    {
        var hi = _wizard.HighlightedId;
        var s = _wizard.Settings;
        return _wizard.Step switch
        {
            SetupStep.TourClick => hi is "before" or "after" ? hi : s.Mouse.ClickChoice ? "after" : "before",
            SetupStep.TourWrite when _wizard.Practice != null => "practice",
            SetupStep.TourWrite => Enum.TryParse<KeyboardKind>(hi, out _) ? hi! : s.Keyboard.Kind.ToString(),
            SetupStep.TourWords => hi is "words-on" or "words-off" ? hi : s.Keyboard.WordPrediction ? "words-on" : "words-off",
            _ => "",
        };
    }

    private Control SwitchPanel()
    {
        bool found = _wizard.CandidateName != null;
        var big = new TextBlock
        {
            Text = found ? "✓  Noch einmal drücken" : "●  Taster drücken",
            FontSize = 54, FontWeight = FontWeight.Bold, Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        var field = new Border { CornerRadius = new CornerRadius(24), Background = found ? Green : Slate, Child = big, MinHeight = 220 };
        var panel = new DockPanel();
        if (_wizard.SwitchWarning.Length > 0)
        {
            var warn = new TextBlock { Text = _wizard.SwitchWarning, FontSize = 16, Foreground = Brushes.DarkOrange, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) };
            DockPanel.SetDock(warn, Dock.Bottom);
            panel.Children.Add(warn);
        }
        panel.Children.Add(field);
        return panel;
    }

    /// <summary>Vorschau fürs Tempo eines Bereichs: Die Markierung (bzw. die Linie) läuft genau so schnell wie später.</summary>
    private Control PreviewPanel(TempoArea area)
    {
        var box = new Border
        {
            CornerRadius = new CornerRadius(16), Background = Slate, Height = 96, Margin = new Thickness(0, 0, 0, 10),
            Padding = new Thickness(12, 10, 12, 10), ClipToBounds = true,
        };
        if (area.IsLines)
        {
            var canvas = new Grid();
            _previewLine = new Border { Width = 8, Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(3) };
            canvas.Children.Add(_previewLine);
            _previewHost = canvas;
            box.Child = canvas;
            return box;
        }
        var row = new UniformGrid { Rows = 1 };
        foreach (var label in area.Sample)
        {
            var chip = new Border
            {
                Margin = new Thickness(4), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(3),
                Child = new TextBlock
                {
                    Text = label, FontSize = 22, FontWeight = FontWeight.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            };
            _previewChips.Add(chip);
            row.Children.Add(chip);
        }
        box.Child = row;
        return box;
    }

    private void UpdatePreview()
    {
        if (_wizard.TuneArea is not { } area) return;
        double e = Math.Max(0, (_clock() - _wizard.PreviewStart).TotalMilliseconds);
        if (_previewLine != null && _previewHost != null)
        {
            // Die Linie braucht für den Streifen so lange wie später für den ganzen Bildschirm – hin und zurück.
            // Direkt nach dem Neuaufbau ist die Breite noch nicht gemessen – dann zählt die des Fensterinhalts.
            double host = _previewHost.Bounds.Width > 0 ? _previewHost.Bounds.Width : _body.Bounds.Width - 24;
            double w = Math.Max(1, host - _previewLine.Width);
            double u = e / (_wizard.Settings.Mouse.SweepSeconds * 1000.0) % 2;
            _previewLine.Margin = new Thickness((u <= 1 ? u : 2 - u) * w, 0, 0, 0);
            return;
        }
        if (_previewChips.Count == 0) return;
        int idx = (int)(e / area.StepMs(_wizard.Settings)) % _previewChips.Count;
        if (idx == _previewShown) return;
        _previewShown = idx;
        for (int i = 0; i < _previewChips.Count; i++)
        {
            bool hi = i == idx;
            var chip = _previewChips[i];
            chip.Background = hi ? Brushes.White : Brushes.Transparent;
            chip.BorderBrush = hi ? Blue : Ui.Brush("#FF6B7280");
            ((TextBlock)chip.Child!).Foreground = hi ? Ink : Brushes.White;
        }
    }

    /// <summary>Beim Ausprobieren: welche Tastaturen schon dran waren, und zwei Knöpfe für Assistierende.</summary>
    private Control PracticePanel(KeyboardPractice p)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        for (int i = 0; i < KeyboardPractice.Kinds.Length; i++)
        {
            var k = KeyboardPractice.Kinds[i];
            string mark = p.Done.Contains(k) ? "✓ " : p.Skipped.Contains(k) ? "– " : i == p.Index ? "▸ " : "";
            row.Children.Add(new Border
            {
                Padding = new Thickness(16, 8, 16, 8), Margin = new Thickness(6, 0, 6, 0), CornerRadius = new CornerRadius(18),
                Background = i == p.Index ? Ui.Highlight : p.Done.Contains(k) ? Ui.Brush("#FFDCFCE7") : Soft,
                Child = new TextBlock { Text = mark + SetupWizard.KindName(k), FontSize = 17, FontWeight = i == p.Index ? FontWeight.Bold : FontWeight.Normal, Foreground = Ink },
            });
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 16, 0, 0) };
        Button Btn(string text, Action click)
        {
            var b = new Button
            {
                Content = text, Padding = new Thickness(16, 7, 16, 7), Margin = new Thickness(6, 0, 6, 0), FontSize = 15, Background = Brushes.White, Focusable = false,
                BorderBrush = Ui.Brush("#FFADADAD"), BorderThickness = new Thickness(1), Foreground = Ink,
            };
            b.Click += (_, _) => { _lastActivity = DateTime.Now; click(); };
            return b;
        }
        if (p.Index + 1 < KeyboardPractice.Kinds.Length)
            buttons.Children.Add(Btn("Nächste Tastatur ▸", () => p.Skip(_clock())));
        buttons.Children.Add(Btn("Ausprobieren beenden", () => _wizard.EndPractice(_clock())));
        var stack = new StackPanel();
        stack.Children.Add(row);
        stack.Children.Add(new TextBlock
        {
            Text = $"Nach „{KeyboardPractice.Word}“ kommt von selbst die nächste Tastatur. Ohne Druck geht es nach {KeyboardPractice.IdleSkipMs / 1000} Sekunden weiter.",
            FontSize = 15, Foreground = Dim, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 12, 0, 0),
        });
        stack.Children.Add(buttons);
        return stack;
    }

    private Control OptionsPanel()
    {
        // Geführt mit wenigen Feldern: als Kacheln nebeneinander – darüber hat das Bild Platz.
        bool tiles = _wizard.Progress.Of > 0 && _wizard.Options.Count <= 5;
        var list = new UniformGrid { Columns = tiles ? _wizard.Options.Count : 1, VerticalAlignment = tiles ? VerticalAlignment.Top : VerticalAlignment.Stretch };
        // Viele Felder (lange Listen): etwas kompakter, damit alle ohne Scrollen auf die Seite passen.
        bool compact = _wizard.Options.Count > 6;
        for (int i = 0; i < _wizard.Options.Count; i++)
            list.Children.Add(tiles ? OptionTile(_wizard.Options[i], i, i == _wizard.Highlight)
                : OptionCard(_wizard.Options[i], i, i == _wizard.Highlight, compact));
        return list;
    }

    private void Choose(PointerReleasedEventArgs e, int index)
    {
        if (e.InitialPressMouseButton != MouseButton.Left) return;
        _lastActivity = DateTime.Now;
        _wizard.Choose(index, _clock());
    }

    /// <summary>Kachel: Titel oben, Erklärung darunter. Markiert wie die Karten (dunkel, Rahmen, Ablaufbalken).</summary>
    private Control OptionTile(SetupOption o, int index, bool hi)
    {
        var stack = new StackPanel { Margin = _wizard.Options.Count >= 5 ? new Thickness(14, 12, 12, 16) : new Thickness(18, 14, 18, 18) };
        stack.Children.Add(new TextBlock
        {
            Text = o.Title, FontSize = _wizard.Options.Count >= 5 ? 19 : 23, FontWeight = FontWeight.Bold, Foreground = hi ? Brushes.White : Ink, TextWrapping = TextWrapping.Wrap,
        });
        stack.Children.Add(new TextBlock
        {
            Text = o.Text, FontSize = 15, Foreground = hi ? Ui.Brush("#FFE5E7EB") : Dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0),
        });
        if (o.Current)
            stack.Children.Add(new Border
            {
                Margin = new Thickness(0, 10, 0, 0), Padding = new Thickness(10, 2, 10, 3), CornerRadius = new CornerRadius(10),
                HorizontalAlignment = HorizontalAlignment.Left, Background = hi ? Blue : Ui.Brush("#FFDBEAFE"),
                Child = new TextBlock { Text = "✓ eingestellt", FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = hi ? Brushes.White : Blue },
            });
        var grid = new Grid();
        grid.Children.Add(stack);
        var card = new Border
        {
            Margin = new Thickness(5, 0, 5, 0), CornerRadius = new CornerRadius(18), MinHeight = 120,
            Background = hi ? Ink : Soft, BorderBrush = hi ? Blue : Line, BorderThickness = new Thickness(hi ? 4 : 1),
            Child = grid, Cursor = new Cursor(StandardCursorType.Hand),
        };
        card.PointerReleased += (_, e) => Choose(e, index);
        if (hi)
        {
            var bar = new Border
            {
                Height = 6, Width = 0, CornerRadius = new CornerRadius(3), Margin = new Thickness(14, 0, 14, 7), Background = Blue,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false,
            };
            grid.Children.Add(bar);
            _stepBar = bar;
            _stepHost = card;
        }
        return card;
    }

    /// <summary>Markiert: dunkle Fläche, weiße Schrift, Ablaufbalken – auch ohne Farbsehen eindeutig.</summary>
    private Control OptionCard(SetupOption o, int index, bool hi, bool compact)
    {
        var title = new TextBlock { Text = o.Title, FontSize = compact ? 22 : 26, FontWeight = FontWeight.Bold, Foreground = hi ? Brushes.White : Ink, VerticalAlignment = VerticalAlignment.Center, MinWidth = 250 };
        var text = new TextBlock
        {
            Text = o.Text + (o.Current ? "   ·   aktuell eingestellt" : ""), FontSize = compact ? 14 : 16, TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = hi ? Brushes.White : Dim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 0, 0),
        };
        var row = new DockPanel { Margin = new Thickness(22, compact ? 2 : 6, 22, compact ? 2 : 6) };
        DockPanel.SetDock(title, Dock.Left);
        row.Children.Add(title);
        row.Children.Add(text);

        var grid = new Grid();
        grid.Children.Add(row);
        var card = new Border
        {
            Margin = new Thickness(0, compact ? 3 : 4, 0, compact ? 3 : 4), CornerRadius = new CornerRadius(compact ? 12 : 16), MinHeight = compact ? 44 : 62,
            Background = hi ? Ink : Soft, BorderBrush = hi ? Blue : Line, BorderThickness = new Thickness(hi ? 4 : 1),
            Child = grid, Cursor = new Cursor(StandardCursorType.Hand),
        };
        card.PointerReleased += (_, e) => Choose(e, index);
        if (hi)
        {
            var bar = new Border
            {
                Height = compact ? 4 : 6, Width = 0, CornerRadius = new CornerRadius(3), Margin = new Thickness(14, 0, 14, compact ? 2 : 5), Background = Blue,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false,
            };
            grid.Children.Add(bar);
            _stepBar = bar;
            _stepHost = card;
        }
        return card;
    }
}
