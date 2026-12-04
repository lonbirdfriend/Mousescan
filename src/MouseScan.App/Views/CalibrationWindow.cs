using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using MouseScan.App.Services;
using MouseScan.Core.Settings;
using MouseScan.Core.Setup;

namespace MouseScan.App.Views;

/// <summary>
/// Reaktionstest: Das Feld wird 6× zu zufälligen Zeitpunkten grün, die Person drückt den Taster.
/// Aus den Reaktionszeiten werden Scan-Takt, Startfeld-Dauer und Reaktionsausgleich vorgeschlagen.
/// </summary>
internal sealed class CalibrationWindow : Window
{
    private const int Trials = Calibration.Trials;
    private readonly AppSettings _s;
    private readonly SwitchInputHub _hub;
    private readonly Action<AppSettings> _apply;
    private readonly Border _field = new() { CornerRadius = new CornerRadius(24), Height = 260, Margin = new Thickness(0, 16, 0, 16) };
    private readonly TextBlock _fieldText = new() { FontSize = 40, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _status = new() { FontSize = 18, TextWrapping = TextWrapping.Wrap };
    private readonly Button _accept = new() { Content = "Werte übernehmen", FontSize = 20, Padding = new Thickness(24, 10, 24, 10), IsEnabled = false, Margin = new Thickness(12, 0, 0, 0) };
    private readonly List<double> _times = new();
    private readonly Stopwatch _sw = new();
    private readonly DispatcherTimer _timer = new();
    private readonly Random _rnd = new();
    private bool _green;
    private int _falseStarts;
    private AppSettings? _result;

    public CalibrationWindow(AppSettings working, SwitchInputHub hub, Action<AppSettings> apply)
    {
        _s = working;
        _hub = hub;
        _apply = apply;
        Title = "Mouse Scan – Tempo messen";
        Width = 760;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;
        FontSize = 17;

        _field.Child = _fieldText;
        var p = new StackPanel { Margin = new Thickness(28) };
        p.Children.Add(new TextBlock { Text = "Tempo messen", FontSize = 30, FontWeight = FontWeights.Bold });
        p.Children.Add(new TextBlock
        {
            Text = "Das Feld wird gleich grün. Dann so schnell wie bequem möglich den Taster drücken. Das passiert 6-mal. " +
                   "Bitte nicht vorher drücken. Aus den Zeiten schlägt Mouse Scan passende Einstellungen vor.",
            TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, Margin = new Thickness(0, 6, 0, 0),
        });
        p.Children.Add(_field);
        p.Children.Add(_status);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var cancel = new Button { Content = "Schließen", FontSize = 18, Padding = new Thickness(18, 8, 18, 8) };
        cancel.Click += (_, _) => Close();
        _accept.Click += (_, _) => { if (_result != null) _apply(_result); Close(); };
        buttons.Children.Add(cancel);
        buttons.Children.Add(_accept);
        p.Children.Add(buttons);
        Content = p;

        _timer.Tick += (_, _) => GoGreen();
        _hub.RawSwitch += OnSwitch;
        Closed += (_, _) => { _hub.RawSwitch -= OnSwitch; _timer.Stop(); };
        Loaded += (_, _) => NextTrial();
    }

    private void NextTrial()
    {
        _green = false;
        _field.Background = new SolidColorBrush(Color.FromRgb(0x33, 0x3A, 0x46));
        _fieldText.Text = $"warten …  ({_times.Count + 1}/{Trials})";
        _timer.Interval = TimeSpan.FromMilliseconds(_rnd.Next(1500, 4000));
        _timer.Start();
    }

    private void GoGreen()
    {
        _timer.Stop();
        _green = true;
        _field.Background = new SolidColorBrush(Color.FromRgb(0x16, 0xA3, 0x4A));
        _fieldText.Text = "JETZT!";
        _sw.Restart();
    }

    private void OnSwitch(bool down, TimeSpan _)
    {
        if (!down || _times.Count >= Trials) return;
        if (!_green)
        {
            _falseStarts++;
            _timer.Stop();
            _fieldText.Text = "zu früh – nochmal";
            Dispatcher.BeginInvoke(NextTrial, DispatcherPriority.Background);
            return;
        }
        _times.Add(_sw.Elapsed.TotalMilliseconds);
        _green = false;
        if (_times.Count < Trials) { NextTrial(); return; }
        Finish();
    }

    private void Finish()
    {
        _field.Background = new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB));
        var res = Calibration.Suggest(_s, _times, _falseStarts);
        var r = res.Settings;
        _result = r;

        _fieldText.Text = $"Reaktionszeit: {res.MedianMs:0} ms";
        _status.Text =
            $"Gemessen: schnellste {res.FastestMs:0} ms, langsamste {res.SlowestMs:0} ms, zu früh: {_falseStarts}×.\n" +
            $"Vorschlag: Scan-Takt {r.Timing.StepMs} ms · Startfeld {r.Timing.FirstItemExtraMs} ms · kurz tippen {r.Timing.TapMaxMs} ms · " +
            $"Reaktionsausgleich {r.Timing.ReactionGraceMs} ms · Linie {r.Mouse.SweepSeconds:0.0} s." +
            (_falseStarts >= 2 ? "\nWegen mehrerer Frühstarts wird die Wiederholsperre erhöht." : "");
        _accept.IsEnabled = true;
        Log.Info($"Reaktionstest: Median {res.MedianMs:0} ms, Streuung {res.SlowestMs - res.FastestMs:0} ms, Frühstarts {_falseStarts}");
    }
}
