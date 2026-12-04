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
        var (n, of) = _wizard.Progress;
        _stepLabel.Text = _wizard.Step == SetupStep.Done ? "" : $"Schritt {n} von {of}";
        _title.Text = _wizard.Title;
        _text.Text = _wizard.Text;
        _body.Children.Clear();

        switch (_wizard.Step)
        {
            case SetupStep.Switch:
                _body.Children.Add(SwitchPanel());
                _foot.Text = "Die linke Maustaste, Tab und Esc werden nicht eingelernt – sie bleiben für helfende Personen frei.";
                break;
            case SetupStep.Measure:
                _body.Children.Add(MeasurePanel());
                _foot.Text = "Bitte erst drücken, wenn das Feld grün ist.";
                break;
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

    private UIElement MeasurePanel()
    {
        var big = new TextBlock
        {
            Text = _wizard.Green ? "JETZT!" : _wizard.TooEarly ? "zu früh – warten …" : "warten …",
            FontSize = 60, FontWeight = FontWeights.Bold, Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        var count = new TextBlock
        {
            Text = $"{Math.Min(_wizard.TrialsDone + 1, Calibration.Trials)} von {Calibration.Trials}",
            FontSize = 22, Foreground = Brushes.White, Opacity = 0.85, Margin = new Thickness(0, 0, 24, 16),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
        };
        var grid = new Grid();
        grid.Children.Add(big);
        grid.Children.Add(count);
        return new Border { CornerRadius = new CornerRadius(24), Background = _wizard.Green ? Green : Slate, Child = grid, MinHeight = 220 };
    }

    private UIElement OptionsPanel()
    {
        var list = new UniformGrid { Columns = 1 };
        for (int i = 0; i < _wizard.Options.Count; i++)
            list.Children.Add(OptionCard(_wizard.Options[i], i, i == _wizard.Highlight));
        return list;
    }

    /// <summary>Markiert: dunkle Fläche, weiße Schrift, Ablaufbalken – auch ohne Farbsehen eindeutig.</summary>
    private UIElement OptionCard(SetupOption o, int index, bool hi)
    {
        var title = new TextBlock { Text = o.Title, FontSize = 26, FontWeight = FontWeights.Bold, Foreground = hi ? Brushes.White : Ink, VerticalAlignment = VerticalAlignment.Center, MinWidth = 250 };
        var text = new TextBlock
        {
            Text = o.Text + (o.Current ? "   ·   aktuell eingestellt" : ""), FontSize = 16, TextWrapping = TextWrapping.Wrap,
            Foreground = hi ? Brushes.White : Dim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 0, 0),
        };
        var row = new DockPanel { Margin = new Thickness(22, 6, 22, 6) };
        DockPanel.SetDock(title, Dock.Left);
        row.Children.Add(title);
        row.Children.Add(text);

        var grid = new Grid();
        grid.Children.Add(row);
        var card = new Border
        {
            Margin = new Thickness(0, 4, 0, 4), CornerRadius = new CornerRadius(16), MinHeight = 62,
            Background = hi ? Ink : Soft, BorderBrush = hi ? Blue : Line, BorderThickness = new Thickness(hi ? 4 : 1),
            Child = grid, Cursor = Cursors.Hand,
        };
        card.MouseLeftButtonUp += (_, _) => { _lastActivity = DateTime.Now; _wizard.Choose(index, _clock()); };
        if (hi)
        {
            var bar = new Border
            {
                Height = 6, Width = 0, CornerRadius = new CornerRadius(3), Margin = new Thickness(14, 0, 14, 5), Background = Blue,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false,
            };
            grid.Children.Add(bar);
            _stepBar = bar;
            _stepHost = card;
        }
        return card;
    }
}
