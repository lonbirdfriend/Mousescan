using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MouseScan.App.Services;
using MouseScan.Core.Scanning;
using MouseScan.Core.Settings;
using MouseScan.Core.Setup;

namespace MouseScan.App.Views;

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
    private readonly SwitchInputHub _hub;
    private readonly Func<TimeSpan> _clock;
    private readonly Action<AppSettings> _finish;
    private readonly Action _openSettings;
    private readonly TextBlock _stepLabel = new() { FontSize = 16, Foreground = Dim, VerticalAlignment = VerticalAlignment.Bottom };
    private readonly TextBlock _title = new() { FontSize = 34, FontWeight = FontWeights.Bold, Foreground = Ink, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _text = new() { FontSize = 19, Foreground = Dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 18) };
    private readonly Grid _body = new();
    private readonly TextBlock _foot = new() { FontSize = 16, Foreground = Dim, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(30) };
    private Border? _stepBar;
    private FrameworkElement? _stepHost;
    private readonly List<Border> _previewChips = new();
    private Border? _previewLine;
    private FrameworkElement? _previewHost;
    private int _previewShown = -1;
    private bool _learning;
    private bool _done;
    private DateTime _lastActivity = DateTime.Now;

    /// <param name="switchKnown">Die Einrichtung wurde mit dem Taster geöffnet – er muss nicht neu eingelernt werden.</param>
    public FirstRunWindow(AppSettings working, SwitchInputHub hub, FeedbackService? feedback, bool switchKnown,
        Func<TimeSpan> clock, Action<AppSettings> finish, Action openSettings)
    {
        _hub = hub;
        _clock = clock;
        _finish = finish;
        _openSettings = openSettings;
        Title = "Mouse Scan einrichten";
        Width = 960;
        Height = Math.Min(760, SystemParameters.WorkArea.Height - 24);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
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
        PreviewMouseMove += (_, _) => _lastActivity = DateTime.Now;
        Closed += (_, _) =>
        {
            _timer.Stop();
            _hub.RawSwitch -= OnSwitch;
            _hub.CancelLearn();
        };
        OnChanged();
    }

    public SetupWizard Wizard => _wizard;

    private UIElement BuildFrame()
    {
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        DockPanel.SetDock(_stepLabel, Dock.Right);
        head.Children.Add(_stepLabel);
        head.Children.Add(new TextBlock { Text = "Mouse Scan einrichten", FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Blue });

        var more = new Button { Content = "Einstellungen für Betreuende …", Padding = new Thickness(14, 6, 14, 6), Background = Brushes.White, FontSize = 14, Focusable = false };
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
        if (down) _wizard.OnPress(at);
    }

    private void OnTimer()
    {
        _wizard.Tick(_clock());
        if (_stepBar != null && _stepHost != null)
            _stepBar.Width = Math.Max(0, _stepHost.ActualWidth - 28) * _wizard.StepProgress(_clock());
        UpdatePreview();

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

    private void Render()
    {
        _stepBar = null;
        _stepHost = null;
        _previewChips.Clear();
        _previewLine = null;
        _previewHost = null;
        _previewShown = -1;
        var (n, of) = _wizard.Progress;
        _stepLabel.Text = of == 0 ? "" : $"Schritt {n} von {of}";
        _title.Text = _wizard.Title;
        _text.Text = _wizard.Text;
        _body.Children.Clear();

        switch (_wizard.Step)
        {
            case SetupStep.Switch:
                _body.Children.Add(SwitchPanel());
                _foot.Text = "Die linke Maustaste, Tab und Esc werden nicht eingelernt – sie bleiben für helfende Personen frei.";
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
                _foot.Text = "Die Markierung läuft von selbst. Taster drücken, wenn das Richtige leuchtet. (Anklicken mit der Maus geht auch.)";
                break;
        }
    }

    private UIElement SwitchPanel()
    {
        bool found = _wizard.CandidateName != null;
        var big = new TextBlock
        {
            Text = found ? "✓  Noch einmal drücken" : "●  Taster drücken",
            FontSize = 54, FontWeight = FontWeights.Bold, Foreground = Brushes.White,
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
    private UIElement PreviewPanel(TempoArea area)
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
                    Text = label, FontSize = 22, FontWeight = FontWeights.SemiBold,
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
            double host = _previewHost.ActualWidth > 0 ? _previewHost.ActualWidth : _body.ActualWidth - 24;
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
            ((TextBlock)chip.Child).Foreground = hi ? Ink : Brushes.White;
        }
    }

    private UIElement OptionsPanel()
    {
        var list = new UniformGrid { Columns = 1 };
        // Viele Felder (lange Listen): etwas kompakter, damit alle ohne Scrollen auf die Seite passen.
        bool compact = _wizard.Options.Count > 6;
        for (int i = 0; i < _wizard.Options.Count; i++)
            list.Children.Add(OptionCard(_wizard.Options[i], i, i == _wizard.Highlight, compact));
        return list;
    }

    /// <summary>Markiert: dunkle Fläche, weiße Schrift, Ablaufbalken – auch ohne Farbsehen eindeutig.</summary>
    private UIElement OptionCard(SetupOption o, int index, bool hi, bool compact)
    {
        var title = new TextBlock { Text = o.Title, FontSize = compact ? 22 : 26, FontWeight = FontWeights.Bold, Foreground = hi ? Brushes.White : Ink, VerticalAlignment = VerticalAlignment.Center, MinWidth = 250 };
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
            Child = grid, Cursor = Cursors.Hand,
        };
        card.MouseLeftButtonUp += (_, _) => { _lastActivity = DateTime.Now; _wizard.Choose(index, _clock()); };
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
