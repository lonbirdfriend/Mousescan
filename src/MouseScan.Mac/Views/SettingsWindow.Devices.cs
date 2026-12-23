using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using MouseScan.Core.Input;
using MouseScan.Core.Keyboard;
using MouseScan.Mac.Native;
using MouseScan.Mac.Services;

namespace MouseScan.Mac.Views;

/// <summary>Einstellungen: zusätzliche Eingänge (Controller) und eigene Tastaturen – wie unter Windows.</summary>
internal sealed partial class SettingsWindow
{
    private readonly InputRouter _router;
    private readonly IReadOnlyList<LayoutProblem> _layoutProblems;
    private StackPanel _bindingList = null!;
    private DispatcherTimer? _monitorTimer;
    private Action<string, double>? _seen;
    private const string GuideUrl = "https://github.com/lonbirdfriend/Mousescan/blob/main/docs/ERWEITERN.md";

    private static readonly (InputRole Role, string Text)[] Roles =
    {
        (InputRole.Switch, "Taster (wie der Haupttaster)"),
        (InputRole.Next, "Weiter – Markierung ein Feld vor (Zwei-Taster-Scan)"),
        (InputRole.Pause, "Pause an/aus"),
        (InputRole.Mouse, "Zum Klicken wechseln"),
        (InputRole.Keyboard, "Zum Schreiben wechseln"),
        (InputRole.Hide, "Ausblenden / einblenden"),
        (InputRole.Click, "Klick, wo der Mauszeiger steht"),
        (InputRole.Hotkey, "Tastenkürzel"),
        (InputRole.Text, "Text schreiben"),
        (InputRole.PointerX, "Achse: Mauszeiger links/rechts"),
        (InputRole.PointerY, "Achse: Mauszeiger hoch/runter"),
        (InputRole.Scroll, "Achse: Scrollen"),
        (InputRole.Settings, "Einstellungen öffnen"),
        (InputRole.None, "nichts (nur anzeigen)"),
    };

    private Control BuildDevices()
    {
        var p = Page("Weitere Taster und eigene Geräte",
            "Der Haupttaster steht unter „Taster“. Hier kommen weitere Eingänge dazu, jeder mit eigener Aufgabe – ein zweiter " +
            "Taster für „Weiter“, ein Fußschalter für Pause, ein Drucksensor mit zwei Stufen. Erkannt werden Tasten, Maustasten " +
            "und eigene Geräte über die Schnittstelle (Arduino, Kamera, Geräusch …). Joysticks und Gamepads liest Mouse Scan " +
            "auf dem Mac noch nicht selbst – sie lassen sich über die Schnittstelle anbinden.");

        _monitorTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        _router.Monitoring = true;
        _hub.UpdateBindings();

        var status = new TextBlock { Foreground = Brushes.DarkGreen, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        var learn = Btn("Neuen Eingang einlernen …", () =>
        {
            status.Text = "Jetzt das Gerät bedienen: Taste drücken, Fußschalter treten, ins Rohr blasen …";
            _router.BeginLearn((signal, value) =>
            {
                _hub.UpdateBindings();
                bool axis = Math.Abs(value) is > 0.02 and < 0.98 || signal.EndsWith(":x") || signal.EndsWith(":y") || signal.EndsWith("lx") || signal.EndsWith("ly");
                var b = new InputBinding
                {
                    Signal = signal, Name = _router.NameOf(signal), Role = InputRole.Switch,
                    Threshold = axis ? Math.Round(0.5 * Math.Sign(value == 0 ? 1 : value), 2) : 0.5,
                };
                _s.Controllers.Bindings.Add(b);
                status.Text = $"Erkannt: {b.Name}. Jetzt unten die Aufgabe wählen – mit „Speichern“ übernehmen.";
                RebuildBindings();
            });
            _hub.UpdateBindings();
        });
        learn.HorizontalAlignment = HorizontalAlignment.Left;
        p.Children.Add(learn);
        p.Children.Add(status);

        p.Children.Add(Header("Zuordnungen"));
        _bindingList = new StackPanel();
        p.Children.Add(_bindingList);
        RebuildBindings();
        _refresh.Add(RebuildBindings);
        p.Children.Add(Small("Stufen: Mehrere Zuordnungen auf demselben Eingang in derselben Richtung (z. B. Schwelle 0,3 = Weiter und 0,8 = Taster) " +
                             "bilden Stufen. Weil man auf dem Weg zur festen Stufe die leichte durchläuft, gilt eine Stufe erst, wenn sie eine Weile " +
                             "gehalten wird, die oberste erreicht ist – oder beim Loslassen (dann die höchste erreichte). Achsen liefern −1 bis 1; " +
                             "eine negative Schwelle meint die Gegenrichtung (z. B. Saugen statt Blasen)."));
        Slider(p, "Stufen: so lange halten, bis eine Stufe gilt", null, 100, 1500, 50,
            () => _s.Controllers.LevelSettleMs, v => _s.Controllers.LevelSettleMs = (int)v, Ms);

        p.Children.Add(Header("Live-Anzeige"));
        p.Children.Add(Small("Zeigt alles, was gerade an Mouse Scan ankommt – zum Prüfen von Geräten und zum Finden passender Schwellen."));
        var monitor = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        p.Children.Add(monitor);
        var recent = new List<string>();
        _seen = (signal, _) =>
        {
            recent.Remove(signal);
            recent.Insert(0, signal);
            if (recent.Count > 8) recent.RemoveAt(recent.Count - 1);
        };
        _router.Seen += _seen;
        _monitorTimer.Tick += (_, _) => UpdateMonitor(monitor, recent);
        _monitorTimer.Start();
        UpdateMonitor(monitor, recent);

        p.Children.Add(Header("Eigene Geräte und Programme"));
        p.Children.Add(Small("Arduino, Kamera-Erkennung, Geräuschschalter, EMG- oder BCI-Software … schicken einfache Textzeilen, z. B. " +
                             "„fuss down“, „fuss up“ oder „druck 0.7“. In Mouse Scan heißen sie dann ext:fuss bzw. ext:druck und werden " +
                             "oben wie jedes Gerät eingelernt und zugeordnet."));
        Check(p, "Netzwerk-Schnittstelle (nur dieser Rechner)",
            "Programme verbinden sich mit 127.0.0.1 (Port unten) und senden zuerst „mousescan 1“. Webseiten können sich nicht verbinden.",
            () => _s.Controllers.ApiEnabled, v => _s.Controllers.ApiEnabled = v);
        Slider(p, "Port", null, 1024, 65535, 1, () => _s.Controllers.ApiPort, v => _s.Controllers.ApiPort = (int)v, v => $"{v:0}");
        string[] ports;
        try { ports = SerialSignalSource.AvailablePorts(); }
        catch { ports = Array.Empty<string>(); }
        p.Children.Add(new TextBlock { Text = "Serielle Geräte (Arduino, Mikrocontroller)", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 12, 0, 2) });
        var serial = new TextBox { Margin = new Thickness(0, 2, 0, 2) };
        void SyncSerial() => serial.Text = string.Join(", ", _s.Controllers.Serial.Select(d => d.Baud == 115200 ? d.Port : $"{d.Port}:{d.Baud}"));
        SyncSerial();
        _refresh.Add(SyncSerial);
        serial.LostFocus += (_, _) => _s.Controllers.Serial = ParseSerial(serial.Text ?? "");
        p.Children.Add(serial);
        p.Children.Add(Small("Anschlüsse durch Komma getrennt, z. B. „/dev/cu.usbmodem1101“ oder „/dev/cu.usbserial-10:9600“ (Standard 115200 Baud). " +
                             (ports.Length > 0 ? "Gerade vorhanden: " + string.Join(", ", ports) + "." : "Gerade ist kein serieller Anschluss vorhanden.")));
        var guide = Btn("Anleitung und Beispiele öffnen (Tastaturen und Geräte)", () => MacInput.Open(GuideUrl));
        guide.HorizontalAlignment = HorizontalAlignment.Left;
        guide.Margin = new Thickness(0, 10, 0, 0);
        p.Children.Add(guide);
        return Scroll(p);
    }

    private void StopDevices()
    {
        _monitorTimer?.Stop();
        if (_seen != null) _router.Seen -= _seen;
        _router.Monitoring = false;
        _router.CancelLearn();
        _hub.UpdateBindings();
    }

    /// <summary>„/dev/cu.usbmodem1101, /dev/cu.usbserial-10:9600“ – der Doppelpunkt vor einer Zahl trennt die Baudrate ab.</summary>
    private static List<SerialDevice> ParseSerial(string text) =>
        text.Split(',', ';')
            .Select(x => x.Trim())
            .Where(x => x.Length > 0)
            .Select(x =>
            {
                int i = x.LastIndexOf(':');
                return i > 0 && int.TryParse(x[(i + 1)..], out int baud)
                    ? new SerialDevice { Port = x[..i], Baud = baud }
                    : new SerialDevice { Port = x };
            }).ToList();

    private void UpdateMonitor(StackPanel monitor, List<string> recent)
    {
        monitor.Children.Clear();
        if (recent.Count == 0)
        {
            monitor.Children.Add(Small("Noch nichts – drücke eine Taste am Gerät oder schicke ein Signal über die Schnittstelle."));
            return;
        }
        foreach (var signal in recent)
        {
            double v = _router.Values.TryGetValue(signal, out var x) ? x : 0;
            var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
            var name = new TextBlock { Text = _router.NameOf(signal) + (_router.IsBound(signal) ? "  ✓" : ""), FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis };
            ToolTip.SetTip(name, signal);
            row.Children.Add(name);
            // −1 … 1: die Mitte ist 0
            var track = new Grid { Height = 14, Margin = new Thickness(8, 0, 8, 0), Background = new SolidColorBrush(Color.FromRgb(0xE5, 0xE7, 0xEB)) };
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            double w = Math.Clamp(Math.Abs(v), 0, 1);
            var half = new Grid();
            half.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(v >= 0 ? w : 1 - w, GridUnitType.Star) });
            half.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(v >= 0 ? 1 - w : w, GridUnitType.Star) });
            var bar = new Rectangle { Fill = v >= 0 ? Brushes.SeaGreen : Brushes.SteelBlue };
            Grid.SetColumn(bar, v >= 0 ? 0 : 1);
            half.Children.Add(bar);
            Grid.SetColumn(half, v >= 0 ? 1 : 0);
            track.Children.Add(half);
            var mid = new Rectangle { Width = 1, Fill = Brushes.Gray, HorizontalAlignment = HorizontalAlignment.Center };
            Grid.SetColumnSpan(mid, 2);
            track.Children.Add(mid);
            Grid.SetColumn(track, 1);
            row.Children.Add(track);
            var val = new TextBlock { Text = v.ToString("0.00"), FontSize = 13, TextAlignment = TextAlignment.Right };
            Grid.SetColumn(val, 2);
            row.Children.Add(val);
            monitor.Children.Add(row);
        }
    }

    private void RebuildBindings()
    {
        _bindingList.Children.Clear();
        if (_s.Controllers.Bindings.Count == 0)
        {
            _bindingList.Children.Add(Small("Noch keine – mit „Neuen Eingang einlernen …“ kommt der erste dazu."));
            return;
        }
        foreach (var b in _s.Controllers.Bindings.ToList()) _bindingList.Children.Add(BindingRow(b));
    }

    private Control BindingRow(InputBinding b)
    {
        var box = new Border
        {
            BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 4, 0, 4),
        };
        var p = new StackPanel();
        box.Child = p;

        var head = new DockPanel();
        var remove = new Button { Content = "Entfernen", Padding = new Thickness(10, 2, 10, 2) };
        remove.Click += (_, _) => { _s.Controllers.Bindings.Remove(b); RebuildBindings(); };
        DockPanel.SetDock(remove, Dock.Right);
        head.Children.Add(remove);
        var enabled = new CheckBox { IsChecked = b.Enabled, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        ToolTip.SetTip(enabled, "aktiv");
        enabled.IsCheckedChanged += (_, _) => b.Enabled = enabled.IsChecked == true;
        DockPanel.SetDock(enabled, Dock.Left);
        head.Children.Add(enabled);
        var title = new TextBox { Text = b.Name ?? _router.NameOf(b.Signal), FontWeight = FontWeight.SemiBold, MinWidth = 220, VerticalAlignment = VerticalAlignment.Center };
        title.TextChanged += (_, _) => b.Name = title.Text;
        head.Children.Add(title);
        p.Children.Add(head);
        p.Children.Add(new TextBlock { Text = b.Signal, FontSize = 12, Foreground = Brushes.Gray, Margin = new Thickness(34, 2, 0, 4) });

        var role = new ComboBox { MinWidth = 320, Margin = new Thickness(34, 2, 0, 2), HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var r in Roles) role.Items.Add(new ComboEntry<InputRole>(r.Role, r.Text));
        role.SelectedItem = role.Items.OfType<ComboEntry<InputRole>>().FirstOrDefault(e => e.Value == b.Role);
        p.Children.Add(role);

        var details = new StackPanel { Margin = new Thickness(34, 2, 0, 0) };
        p.Children.Add(details);
        void Details()
        {
            details.Children.Clear();
            if (b.Role is InputRole.Hotkey or InputRole.Text or InputRole.Click)
            {
                string label = b.Role switch
                {
                    InputRole.Hotkey => "Tastenkürzel (z. B. Enter, Mod+C = ⌘C, Strg+Tab, F5):",
                    InputRole.Text => "Text:",
                    _ => "Klickart (Left, Right, Double, Middle):",
                };
                details.Children.Add(new TextBlock { Text = label, FontSize = 13 });
                var arg = new TextBox { Text = b.Argument ?? (b.Role == InputRole.Click ? "Left" : ""), MinWidth = 260, HorizontalAlignment = HorizontalAlignment.Left };
                var err = new TextBlock { FontSize = 12, Foreground = Brushes.Firebrick };
                void Validate()
                {
                    b.Argument = arg.Text;
                    err.Text = b.Role == InputRole.Hotkey && !KeyChord.TryParse(arg.Text, out _, out var e) ? e : "";
                }
                arg.TextChanged += (_, _) => Validate();
                Validate();
                details.Children.Add(arg);
                details.Children.Add(err);
            }
            if (b.IsPointer)
            {
                details.Children.Add(NumberRow("Geschwindigkeit bei Vollausschlag" + (b.Role == InputRole.Scroll ? " (Rasten/s, negativ = umgekehrt)" : " (Pixel/s, negativ = umgekehrt)"),
                    () => b.Speed, v => b.Speed = v));
                details.Children.Add(NumberRow("Totzone in der Mitte (0 … 0,9)", () => b.DeadZone, v => b.DeadZone = Math.Clamp(v, 0, 0.9)));
            }
            else if (b.Role != InputRole.None)
            {
                details.Children.Add(NumberRow("Schwelle (gedrückt ab; Achsen: −1 … 1, negativ = Gegenrichtung)", () => b.Threshold, v => b.Threshold = v));
            }
        }
        role.SelectionChanged += (_, _) =>
        {
            if (role.SelectedItem is ComboEntry<InputRole> e && e.Value != b.Role)
            {
                b.Role = e.Value;
                if (b.IsPointer && Math.Abs(b.Speed) < 1) b.Speed = b.Role == InputRole.Scroll ? 8 : 900;
                if (b.Role == InputRole.Scroll && Math.Abs(b.Speed) > 100) b.Speed = 8;
                Details();
            }
        };
        Details();
        return box;
    }

    private static Control NumberRow(string label, Func<double> get, Action<double> set)
    {
        var de = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
        var box = new TextBox { Text = get().ToString("0.##", de), Width = 80 };
        box.LostFocus += (_, _) =>
        {
            var t = (box.Text ?? "").Replace(',', '.');
            if (double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)) set(v);
            box.Text = get().ToString("0.##", de);
        };
        row.Children.Add(box);
        row.Children.Add(new TextBlock { Text = "  " + label, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        return row;
    }

    // ------------------------------------------------------------------ eigene Tastaturen

    private void CustomKeyboards(Panel p)
    {
        int own = _layouts.Count(l => l.SourceFile != null);
        p.Children.Add(Small(own > 0
            ? $"{own} eigene Tastatur{(own == 1 ? "" : "en")} geladen. Änderungen an den Dateien wirken sofort – speichern genügt."
            : "Eigene Tastaturen sind Dateien im Ordner „layouts“: mit Farben, Symbolen, Bildern, ganzen Sätzen, Tastenkürzeln und " +
              "beliebig tiefen Gruppen. Beispiele und Anleitung über den Knopf unten."));
        foreach (var prob in _layoutProblems)
            p.Children.Add(new TextBlock
            {
                Text = (prob.Error ? "✗ " : "⚠ ") + prob, TextWrapping = TextWrapping.Wrap, FontSize = 13,
                Foreground = prob.Error ? Brushes.Firebrick : Brushes.DarkGoldenrod, Margin = new Thickness(0, 2, 0, 2),
            });
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 8) };
        row.Children.Add(Btn("Ordner der eigenen Tastaturen öffnen", () =>
        {
            try { Directory.CreateDirectory(AppPaths.LayoutsDir); }
            catch (Exception ex) { Log.Error("Tastatur-Ordner anlegen", ex); }
            MacInput.Open(AppPaths.LayoutsDir);
        }));
        row.Children.Add(Btn("Anleitung und Beispiele", () => MacInput.Open(GuideUrl)));
        p.Children.Add(row);
    }
}
