using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace MouseScan.Mac.Views;

/// <summary>
/// Beim ersten Start (und solange etwas fehlt): Welche Erlaubnisse braucht Mouse Scan, und wo schaltet man sie ein?
/// Für Assistierende gedacht – mit dem Taster geht das noch nicht, macOS lässt diese Schalter nur selbst bedienen.
/// Schließt sich von selbst, sobald beides erlaubt ist.
/// </summary>
internal sealed class PermissionWindow : Window
{
    private readonly Func<bool> _accessibility, _input;
    private readonly (Border Lamp, TextBlock State)[] _rows = new (Border, TextBlock)[2];
    private readonly DispatcherTimer _timer;

    public PermissionWindow(Func<bool> accessibility, Action openAccessibility, Func<bool> input, Action openInput)
    {
        _accessibility = accessibility;
        _input = input;
        Title = "Mouse Scan – Erlaubnisse";
        Width = 620;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;

        var stack = new StackPanel { Margin = new Thickness(28, 24), Spacing = 14 };
        stack.Children.Add(new TextBlock { Text = "Mouse Scan braucht zwei Erlaubnisse", FontSize = 22, FontWeight = FontWeight.SemiBold });
        stack.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, FontSize = 14, Foreground = Brushes.DimGray,
            Text = "macOS fragt einmal danach. Bitte jeweils auf „Einstellungen öffnen“ klicken und Mouse Scan in der Liste " +
                   "einschalten (eventuell mit Passwort oder Touch ID bestätigen). Dieses Fenster schließt sich, sobald beides erlaubt ist.",
        });
        stack.Children.Add(Row(0, "Bedienungshilfen", "damit Mouse Scan klicken, schreiben und Knöpfe erkennen darf", openAccessibility));
        stack.Children.Add(Row(1, "Eingabeüberwachung", "damit der Taster in jedem Programm ankommt", openInput));
        stack.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = Brushes.Gray,
            Text = "Steht Mouse Scan schon in der Liste und ist eingeschaltet, wirkt es aber trotzdem nicht (z. B. nach einem Update): " +
                   "den Eintrag mit „–“ entfernen und Mouse Scan neu starten.",
        });
        var close = new Button { Content = "Später", HorizontalAlignment = HorizontalAlignment.Right, Padding = new Thickness(18, 6) };
        close.Click += (_, _) => Close();
        stack.Children.Add(close);
        Content = stack;

        _timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => Refresh());
        Opened += (_, _) => { Refresh(); _timer.Start(); };
        Closed += (_, _) => _timer.Stop();
    }

    private Control Row(int i, string title, string why, Action open)
    {
        var lamp = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), VerticalAlignment = VerticalAlignment.Center };
        var state = new TextBlock { FontSize = 13, Foreground = Brushes.Gray };
        _rows[i] = (lamp, state);
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeight.SemiBold });
        text.Children.Add(new TextBlock { Text = why, FontSize = 13, TextWrapping = TextWrapping.Wrap });
        text.Children.Add(state);
        var btn = new Button { Content = "Einstellungen öffnen", VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(14, 6) };
        btn.Click += (_, _) => open();
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 14 };
        grid.Children.Add(lamp);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        Grid.SetColumn(btn, 2);
        grid.Children.Add(btn);
        return new Border
        {
            Child = grid, Padding = new Thickness(14, 12), CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(Color.Parse("#FFF3F4F6")),
        };
    }

    private void Refresh()
    {
        bool a = _accessibility(), b = _input();
        Set(0, a);
        Set(1, b);
        if (a && b) Close();
    }

    private void Set(int i, bool ok)
    {
        _rows[i].Lamp.Background = new SolidColorBrush(Color.Parse(ok ? "#FF2E9E44" : "#FFD63A2F"));
        _rows[i].State.Text = ok ? "erlaubt ✓" : "noch nicht erlaubt";
    }
}
