using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using MouseScan.Core.Settings;
using MouseScan.Core.Setup;

namespace MouseScan.App.Views;

/// <summary>
/// Die bewegten Bilder der Einführung: kleine Vorführungen, wie Mouse Scan bedient wird. Reine WPF-Zeichnungen auf
/// einer festen Fläche (<see cref="W"/> × <see cref="H"/>), die sich nach der Zeit richten (<see cref="Update"/>) –
/// so laufen sie in der Einrichtung live und lassen sich für das Vorstellungsvideo Bild für Bild erzeugen.
/// </summary>
internal abstract class TourScene
{
    public const double W = 880, H = 270;

    protected static readonly SolidColorBrush Yellow = Ui.Highlight, White = Brushes.White,
        Ink = Ui.Brush("#FF0F172A"), Chip = Ui.Brush("#FF1E293B"), ChipLine = Ui.Brush("#FF334155"),
        Dim = Ui.Brush("#FF94A3B8"), Green = Ui.Brush("#FF16A34A"), Blue = Ui.Brush("#FF2563EB"),
        Paper = Ui.Brush("#FFF8FAFC"), PaperLine = Ui.Brush("#FFCBD5E1"), PaperDim = Ui.Brush("#FFE2E8F0");

    public Canvas Canvas { get; } = new() { Width = W, Height = H, ClipToBounds = true };

    /// <summary>Wofür das Bild gebaut wurde (Schritt + Variante) – gleich bleibend: weiterlaufen statt neu anfangen.</summary>
    public string Id { get; init; } = "";

    /// <param name="ms">Zeit seit Beginn der Vorführung; die Bilder laufen in Schleife.</param>
    public abstract void Update(double ms);

    /// <summary>Das Bild zu einem Schritt der Einführung – oder keines.</summary>
    /// <param name="variant">Was gerade markiert ist (Klickart, Tastatur), sonst die aktuelle Einstellung.</param>
    public static TourScene? For(SetupStep step, string variant, bool found) => step switch
    {
        SetupStep.Switch => new WelcomeScene(found) { Id = $"welcome:{found}" },
        SetupStep.TourRule => new RuleScene { Id = "rule" },
        SetupStep.TourClick => new ClickScene(variant == "before") { Id = $"click:{variant}" },
        SetupStep.TourScroll => new ScrollScene { Id = "scroll" },
        SetupStep.TourWrite => new WriteScene(Enum.TryParse<KeyboardKind>(variant, out var k) ? k : KeyboardKind.Wortampel) { Id = $"write:{variant}" },
        SetupStep.TourWords => new WordsScene(variant != "words-off") { Id = $"words:{variant != "words-off"}" },
        SetupStep.TourHide => new HideScene { Id = "hide" },
        _ => null,
    };

    /// <summary>Der Rahmen: dunkle Bühne mit sanftem Verlauf, das Bild passt sich der Breite an.</summary>
    public static Border Frame(TourScene scene, double height) => new()
    {
        Height = height,
        CornerRadius = new CornerRadius(22),
        ClipToBounds = true,
        Background = new LinearGradientBrush(Ui.Brush("#FF0B1220").Color, Ui.Brush("#FF1E3A8A").Color, new Point(0, 0), new Point(1, 1)),
        Child = new Viewbox { Stretch = Stretch.Uniform, Child = scene.Canvas, Margin = new Thickness(8) },
    };

    // ------------------------------------------------------------------ Bausteine

    protected T Add<T>(T e, double x, double y) where T : UIElement
    {
        Canvas.SetLeft(e, x);
        Canvas.SetTop(e, y);
        Canvas.Children.Add(e);
        return e;
    }

    protected static void Move(UIElement e, double x, double y)
    {
        Canvas.SetLeft(e, x);
        Canvas.SetTop(e, y);
    }

    protected static Border Box(double w, double h, Brush fill, double radius = 10, Brush? stroke = null, double thick = 0,
        UIElement? child = null) => new()
    {
        Width = w, Height = h, Background = fill, CornerRadius = new CornerRadius(radius),
        BorderBrush = stroke, BorderThickness = new Thickness(thick), Child = child,
    };

    protected static TextBlock Txt(string s, double size, Brush b, bool bold = false) => new()
    {
        Text = s, FontSize = size, Foreground = b, FontWeight = bold ? FontWeights.Bold : FontWeights.SemiBold,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        TextAlignment = TextAlignment.Center,
    };

    /// <summary>Eine Taste mit Beschriftung – markiert: weiß mit gelbem Rahmen (wie die Leiste).</summary>
    protected static Border Key(string label, double w, double h, double size = 22)
        => Box(w, h, Chip, 10, ChipLine, 1.5, Txt(label, size, White));

    protected static void Style(Border key, bool hi, bool chosen = false)
    {
        key.Background = chosen ? Green : hi ? White : Chip;
        key.BorderBrush = hi && !chosen ? Yellow : ChipLine;
        key.BorderThickness = new Thickness(hi && !chosen ? 4 : 1.5);
        if (key.Child is TextBlock t) t.Foreground = hi && !chosen ? Ink : White;
        else if (key.Child is Panel p)
            foreach (var c in p.Children.OfType<TextBlock>()) c.Foreground = hi && !chosen ? Ink : White;
    }

    protected static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;
    protected static double Seg(double t, double a, double b) => Clamp01((t - a) / (b - a));
    protected static double Ease(double u) { u = Clamp01(u); return u * u * (3 - 2 * u); }
    protected static double Lerp(double a, double b, double u) => a + (b - a) * u;

    /// <summary>Der Taster am Rand: leuchtet gelb, solange „gedrückt“ wird.</summary>
    protected sealed class Lamp
    {
        private readonly Ellipse _ring, _dot;
        private readonly TextBlock _label;

        public Lamp(TourScene s, double x, double y, string label = "Taster")
        {
            _ring = s.Add(new Ellipse { Width = 70, Height = 70, Stroke = ChipLine, StrokeThickness = 3 }, x, y);
            _dot = s.Add(new Ellipse { Width = 54, Height = 54, Fill = ChipLine }, x + 8, y + 8);
            _label = s.Add(new TextBlock { Text = label, FontSize = 15, Foreground = Dim, Width = 110, TextAlignment = TextAlignment.Center }, x - 20, y + 78);
        }

        public void Set(bool pressed, string? label = null)
        {
            _dot.Fill = pressed ? Yellow : ChipLine;
            _ring.Stroke = pressed ? Yellow : ChipLine;
            _dot.RenderTransformOrigin = new Point(0.5, 0.5);
            _dot.RenderTransform = new ScaleTransform(pressed ? 0.86 : 1, pressed ? 0.86 : 1);
            if (label != null) _label.Text = label;
            _label.Foreground = pressed ? Yellow : Dim;
        }
    }

    /// <summary>Gedrückt in einem der Zeitfenster [p, p + dauer)?</summary>
    protected static bool Pressed(double t, IEnumerable<double> presses, double duration = 260)
        => presses.Any(p => t >= p && t < p + duration);
}

/// <summary>Willkommen: „Ein Taster. Der ganze Computer.“ – und ein großer, pulsierender Taster.</summary>
internal sealed class WelcomeScene : TourScene
{
    private readonly Ellipse[] _ripples = new Ellipse[3];
    private const double Cx = 690, Cy = 135;

    public WelcomeScene(bool found)
    {
        Add(new TextBlock { Text = "Ein Taster.", FontSize = 50, FontWeight = FontWeights.Bold, Foreground = White }, 34, 48);
        Add(new TextBlock { Text = "Der ganze Computer.", FontSize = 50, FontWeight = FontWeights.Bold, Foreground = Yellow }, 34, 108);
        Add(new TextBlock { Text = "klicken  ·  scrollen  ·  schreiben  ·  Programme  ·  Fenster", FontSize = 18, Foreground = Dim }, 38, 186);
        var color = found ? Green : Yellow;
        for (int i = 0; i < 3; i++)
            _ripples[i] = Add(new Ellipse { Stroke = color, StrokeThickness = 3 }, Cx, Cy);
        Add(new Ellipse { Width = 150, Height = 150, Fill = found ? Green : Yellow }, Cx - 75, Cy - 75);
        var label = new TextBlock
        {
            Text = found ? "✓\nnoch einmal" : "Taster\ndrücken", FontSize = 22, FontWeight = FontWeights.Bold,
            Foreground = found ? White : Ink, TextAlignment = TextAlignment.Center, Width = 150,
        };
        Add(label, Cx - 75, Cy - (found ? 32 : 30));
    }

    public override void Update(double ms)
    {
        for (int i = 0; i < 3; i++)
        {
            double u = (ms / 2400.0 + i / 3.0) % 1;
            double d = 150 + u * 110;
            var r = _ripples[i];
            r.Width = r.Height = d;
            r.Opacity = 0.7 * (1 - u);
            Move(r, Cx - d / 2, Cy - d / 2);
        }
    }
}

/// <summary>Die eine Regel: Die Markierung läuft – drücken nimmt, was leuchtet.</summary>
internal sealed class RuleScene : TourScene
{
    private readonly Border[] _chips;
    private readonly Border _bar;
    private readonly TextBlock _caption;
    private readonly Lamp _lamp;
    private const double Step = 900, Press = 2450, Loop = 5200;

    public RuleScene()
    {
        string[] labels = { "◎  Klicken", "↕  Scrollen", "⌨  Schreiben", "⋯  Mehr" };
        _chips = new Border[labels.Length];
        for (int i = 0; i < labels.Length; i++)
            _chips[i] = Add(Key(labels[i], 168, 86, 24), 36 + i * 184, 64);
        _bar = Add(Box(0, 7, Blue, 3), 0, 158);
        _caption = Add(new TextBlock { FontSize = 21, Foreground = White, Width = 740, TextAlignment = TextAlignment.Center }, 36, 196);
        _lamp = new Lamp(this, 780, 72);
    }

    public override void Update(double ms)
    {
        double t = ms % Loop;
        int hi = (int)Math.Min(2, t / Step);
        bool chosen = t >= Press && t < Loop - 600;
        for (int i = 0; i < _chips.Length; i++)
            Style(_chips[i], i == hi && t < Loop - 600, chosen && i == 2);
        var chip = _chips[hi];
        _bar.Visibility = chosen || t >= Loop - 600 ? Visibility.Hidden : Visibility.Visible;
        _bar.Width = 168 * Clamp01((t - hi * Step) / Step);
        Move(_bar, Canvas.GetLeft(chip), 158);
        _lamp.Set(Pressed(t, new[] { Press }, 320), t >= Press && t < Press + 320 ? "drücken!" : "Taster");
        _caption.Text = chosen ? "Gedrückt – „Schreiben“ ist gewählt." : "Die Markierung läuft von selbst weiter …";
        _caption.Foreground = chosen ? Ui.Brush("#FF4ADE80") : White;
    }
}

/// <summary>Klicken: Linie nach rechts – drücken, Linie nach unten – drücken, Ziel grün, Klick.</summary>
internal sealed class ClickScene : TourScene
{
    private readonly bool _before;
    private readonly Border _vLine, _hLine, _target, _magnet, _bubble, _menu;
    private readonly Ellipse _ripple;
    private readonly TextBlock[] _steps;
    private readonly Border[] _menuChips;
    private readonly Lamp _lamp;
    private const double SX = 196, SY = 14, SW = 520, SH = 242;
    private const double TX = 512, TY = 212;   // Mitte von „Speichern“
    private readonly double _off, _loop;

    public ClickScene(bool before)
    {
        _before = before;
        _off = before ? 1500 : 0;
        _loop = 6600 + _off;

        // Ein Bildschirm mit einem Fenster
        Add(Box(SW, SH, Paper, 12), SX, SY);
        Add(Box(SW, 30, PaperDim, 12, child: new TextBlock
        {
            Text = "Brief an Oma – Textprogramm", FontSize = 14, Foreground = Ink, Margin = new Thickness(14, 6, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
        }), SX, SY);
        double[] widths = { 420, 460, 380, 440, 300 };
        for (int i = 0; i < widths.Length; i++) Add(Box(widths[i], 10, PaperLine, 5), SX + 28, SY + 56 + i * 24);
        _target = Add(Box(104, 34, Blue, 8, child: Txt("Speichern", 15, White)), TX - 52, TY - 17);
        Add(Box(104, 34, PaperDim, 8, child: Txt("Abbrechen", 15, Ink)), TX + 64, TY - 17);
        _magnet = Add(Box(116, 46, Brushes.Transparent, 11, Ui.Brush("#FF22C55E"), 4), TX - 58, TY - 23);
        _ripple = Add(new Ellipse { Stroke = Yellow, StrokeThickness = 4 }, TX, TY);
        _vLine = Add(Box(5, SH, Yellow, 2), SX, SY);
        _hLine = Add(Box(SW, 5, Yellow, 2), SX, SY);
        _bubble = Add(Box(150, 38, Ink, 19, Yellow, 2, Txt("✓ Linksklick", 17, Yellow)), TX - 75, TY - 78);

        // Links: die Schritte
        var names = before
            ? new[] { "1  Klickart wählen", "2  Linie →  drücken", "3  Linie ↓  drücken", "4  Klick!" }
            : new[] { "1  Linie →  drücken", "2  Linie ↓  drücken", "3  kurz drücken: Klick", "    halten: Auswahl" };
        _steps = names.Select((n, i) => Add(new TextBlock { Text = n, FontSize = 15, Foreground = Dim, Width = 180 }, 8, 34 + i * 34)).ToArray();

        // „Vorher“: das Klickmenü erscheint zuerst über dem Bildschirm
        var menuRow = new StackPanel { Orientation = Orientation.Horizontal };
        _menuChips = new[] { "Linksklick", "Rechtsklick", "Doppelklick" }.Select(l =>
        {
            var k = Key(l, 140, 46, 17);
            k.Margin = new Thickness(5);
            menuRow.Children.Add(k);
            return k;
        }).ToArray();
        _menu = Add(Box(470, 68, Ink, 14, ChipLine, 1.5, menuRow), SX + 25, SY + 80);
        _lamp = new Lamp(this, 760, 86);
    }

    public override void Update(double ms)
    {
        double t = ms % _loop;
        var presses = new List<double>();

        // Vorher: Klickart wählen
        _menu.Visibility = _before && t < _off ? Visibility.Visible : Visibility.Hidden;
        if (_before)
        {
            presses.Add(900);
            for (int i = 0; i < _menuChips.Length; i++) Style(_menuChips[i], i == 0, i == 0 && t >= 900);
        }

        double u = t - _off;
        double vx = u < 0 ? SX : Lerp(SX, TX, Ease(Seg(u, 0, 1900)));
        double hy = u < 1900 ? SY : Lerp(SY, TY, Ease(Seg(u, 1900, 3300)));
        presses.Add(_off + 1900);
        presses.Add(_off + 3300);
        _vLine.Visibility = u >= 0 && u < 4400 ? Visibility.Visible : Visibility.Hidden;
        _hLine.Visibility = u >= 1900 && u < 4400 ? Visibility.Visible : Visibility.Hidden;
        _vLine.Opacity = u >= 3300 ? 0.25 : u >= 1900 ? 0.45 : 1;
        _hLine.Opacity = u >= 3300 ? 0.25 : 1;
        Move(_vLine, vx - 2.5, SY);
        Move(_hLine, SX, hy - 2.5);

        bool aimed = u >= 3300;
        _magnet.Visibility = aimed && u < 5600 ? Visibility.Visible : Visibility.Hidden;
        double click = _before ? 3450 : 3900;
        if (!_before) presses.Add(_off + click);
        double r = Seg(u, click, click + 700);
        _ripple.Visibility = u >= click && r < 1 ? Visibility.Visible : Visibility.Hidden;
        double d = 20 + r * 90;
        _ripple.Width = _ripple.Height = d;
        _ripple.Opacity = 1 - r;
        Move(_ripple, TX - d / 2, TY - d / 2);
        _target.Background = u >= click && u < click + 250 ? Ui.Brush("#FF1E40AF") : Blue;
        _bubble.Visibility = u >= click && u < 5800 ? Visibility.Visible : Visibility.Hidden;

        int phase = _before
            ? t < _off ? 0 : u < 1900 ? 1 : u < 3300 ? 2 : 3
            : u < 1900 ? 0 : u < 3300 ? 1 : 2;
        for (int i = 0; i < _steps.Length; i++)
        {
            bool on = i == phase || (!_before && phase == 2 && i == 3);
            _steps[i].Foreground = on ? Yellow : i < phase ? White : Dim;
            _steps[i].FontWeight = on ? FontWeights.Bold : FontWeights.Normal;
        }
        _lamp.Set(Pressed(t, presses));
    }
}

/// <summary>Scrollen: jeder kurze Druck blättert ein Stück weiter.</summary>
internal sealed class ScrollScene : TourScene
{
    private readonly Canvas _page = new() { Width = 500, Height = 900 };
    private readonly Border[] _menu;
    private readonly Lamp _lamp;
    private readonly Polygon _arrow;
    private const double Step = 1000, Steps = 5, Loop = 6400;

    public ScrollScene()
    {
        string[] items = { "↕  Scrollen", "▣  Fenster", "▶  Programme", "←  Zurück" };
        _menu = items.Select((l, i) => Add(Key(l, 186, 50, 18), 14, 14 + i * 62)).ToArray();
        Style(_menu[0], true);

        var screen = Add(Box(520, 242, Paper, 12), 222, 14);
        var view = new Canvas { Width = 500, Height = 200, ClipToBounds = true };
        Canvas.SetTop(view, 0);
        view.Children.Add(_page);
        screen.Child = new Grid
        {
            Children =
            {
                new Border { Height = 30, VerticalAlignment = VerticalAlignment.Top, Background = PaperDim, CornerRadius = new CornerRadius(12, 12, 0, 0),
                    Child = new TextBlock { Text = "Nachrichten – Webseite", FontSize = 14, Foreground = Ink, Margin = new Thickness(14, 6, 0, 0) } },
                new Border { Margin = new Thickness(10, 38, 10, 4), Child = view },
            },
        };
        var rnd = new Random(7);
        double y = 6;
        for (int block = 0; block < 9; block++)
        {
            Place(_page, Box(260 + rnd.Next(120), 16, Ui.Brush("#FF475569"), 5), 8, y);
            y += 30;
            for (int line = 0; line < 3; line++)
            {
                Place(_page, Box(380 + rnd.Next(100), 9, PaperLine, 4), 8, y);
                y += 18;
            }
            y += 16;
        }
        _arrow = Add(new Polygon { Points = new PointCollection { new(0, 0), new(28, 0), new(14, 18) }, Fill = Yellow }, 801, 40);
        _lamp = new Lamp(this, 780, 86);
    }

    private static void Place(Canvas c, UIElement e, double x, double y)
    {
        Canvas.SetLeft(e, x);
        Canvas.SetTop(e, y);
        c.Children.Add(e);
    }

    public override void Update(double ms)
    {
        double t = ms % Loop;
        int k = (int)Math.Min(Steps, t / Step);
        double within = Ease(Seg(t - k * Step, 0, 320));
        double off = t >= Loop - 500 ? Lerp(Steps * 95, 0, Ease(Seg(t, Loop - 500, Loop))) : (k - 1 + within) * 95;
        Canvas.SetTop(_page, -Math.Max(0, off));
        var presses = Enumerable.Range(1, (int)Steps).Select(i => i * Step).ToList();
        bool p = Pressed(t, presses, 220);
        _arrow.Opacity = p ? 1 : 0.25;
        _lamp.Set(p, p ? "kurz drücken" : "Taster");
    }
}

/// <summary>Schreiben: „hallo“ – je nach Tastatur über Ampel, QWERTZ-Reihen oder Morsezeichen.</summary>
internal sealed class WriteScene : TourScene
{
    private const string Word = "hallo";
    private readonly KeyboardKind _kind;
    private readonly TextBlock _text;
    private readonly List<(Border Row, Dictionary<char, Border> Keys)> _rows = new();
    private readonly TextBlock? _code, _letter;
    private readonly Lamp _lamp;
    private readonly List<(double Start, double End, char Letter)> _plan = new();
    private readonly double _loop;

    public WriteScene(KeyboardKind kind)
    {
        _kind = kind;
        Add(Box(330, 58, Paper, 12, Blue, 3), 16, 26);
        _text = Add(new TextBlock { FontSize = 30, FontWeight = FontWeights.SemiBold, Foreground = Ink, Width = 300 }, 34, 34);
        string hint = kind switch
        {
            KeyboardKind.Qwertz => "Reihe wählen → Taste wählen",
            KeyboardKind.Morse => "kurz = ·   lang = −\nPause schreibt den Buchstaben",
            _ => "Farbe → Taste → Buchstabe\ndie wenigsten Schritte",
        };
        Add(new TextBlock { Text = hint, FontSize = 18, Foreground = Dim, Width = 330 }, 18, 104);
        _lamp = new Lamp(this, 60, 170);

        if (kind == KeyboardKind.Morse)
        {
            Add(Box(470, 224, Chip, 18, ChipLine, 1.5), 386, 22);
            _code = Add(new TextBlock { FontSize = 64, FontWeight = FontWeights.Bold, Foreground = Yellow, Width = 470, TextAlignment = TextAlignment.Center }, 386, 44);
            _letter = Add(new TextBlock { FontSize = 54, FontWeight = FontWeights.Bold, Foreground = White, Width = 470, TextAlignment = TextAlignment.Center }, 386, 140);
            double t = 400;
            foreach (char c in Word)
            {
                double len = Core.Keyboard.MorseCode.CodeOf(c.ToString())!.Length * 380 + 800;
                _plan.Add((t, t + len, c));
                t += len;
            }
            _loop = t + 1800;
            return;
        }

        string[][] rows = kind == KeyboardKind.Qwertz
            ? new[] { new[] { "qwertzuiopü" }, new[] { "asdfghjklöä" }, new[] { "yxcvbnm" } }
            : new[] { new[] { "abcdefgh" }, new[] { "ijklmnop" }, new[] { "qrstuvwxyz" } };
        string[] colors = kind == KeyboardKind.Qwertz
            ? new[] { "#FF16A34A", "#FFEAB308", "#FFDC2626" }
            : new[] { "#FF16A34A", "#FFEAB308", "#FFDC2626" };
        for (int r = 0; r < 3; r++)
        {
            string letters = rows[r][0];
            double indent = kind == KeyboardKind.Qwertz ? r * 18 : 0;
            double keyW = kind == KeyboardKind.Qwertz ? 38 : 44;
            var band = Add(Box(472, 66, Brushes.Transparent, 14, ChipLine, 1.5), 384, 18 + r * 78);
            Add(new Ellipse { Width = 30, Height = 30, Fill = Ui.Brush(colors[r]) }, 396, 36 + r * 78);
            var keys = new Dictionary<char, Border>();
            for (int i = 0; i < letters.Length; i++)
                keys[letters[i]] = Add(Key(letters[i].ToString(), keyW - 4, 46, 20), 438 + indent + i * keyW, 28 + r * 78);
            _rows.Add((band, keys));
        }
        double s = 400;
        foreach (char c in Word)
        {
            _plan.Add((s, s + 1500, c));
            s += 1500;
        }
        _loop = s + 1800;
    }

    public override void Update(double ms)
    {
        double t = ms % _loop;
        int done = _plan.Count(p => t >= p.End);
        _text.Text = Word[..done] + (t % 1000 < 550 ? "|" : "");
        var cur = done < _plan.Count && t >= _plan[done].Start ? _plan[done] : default;
        bool active = cur.Letter != default;

        if (_kind == KeyboardKind.Morse)
        {
            string code = active ? Core.Keyboard.MorseCode.CodeOf(cur.Letter.ToString())! : "";
            double into = t - cur.Start;
            int shown = active ? (int)Math.Min(code.Length, into / 380 + 1) : 0;
            _code!.Text = Core.Keyboard.MorseCode.Pretty(code[..Math.Max(0, Math.Min(shown, code.Length))]);
            bool commit = active && into >= code.Length * 380 + 500;
            _letter!.Text = commit ? "→ " + char.ToUpperInvariant(cur.Letter) : active ? "" : done > 0 ? "" : "";
            bool down = false;
            if (active && shown > 0 && into < code.Length * 380)
            {
                double inSym = into - (shown - 1) * 380;
                down = inSym < (code[shown - 1] == '.' ? 120 : 300);
            }
            _lamp.Set(down, down ? (code[shown - 1] == '.' ? "kurz" : "lang") : active && !commit ? "Pause …" : "Taster");
            return;
        }

        int row = -1;
        Border? key = null;
        bool keyPhase = false;
        if (active)
        {
            row = _rows.FindIndex(r => r.Keys.ContainsKey(cur.Letter));
            key = _rows[row].Keys[cur.Letter];
            keyPhase = t - cur.Start >= 700;
        }
        for (int r = 0; r < _rows.Count; r++)
        {
            bool hiRow = r == row;
            _rows[r].Row.BorderBrush = hiRow ? Yellow : ChipLine;
            _rows[r].Row.BorderThickness = new Thickness(hiRow ? 4 : 1.5);
            _rows[r].Row.Opacity = row < 0 || hiRow ? 1 : 0.45;
            foreach (var k in _rows[r].Keys.Values) Style(k, keyPhase && k == key);
        }
        var presses = _plan.SelectMany(p => new[] { p.Start + 550, p.End - 250 });
        _lamp.Set(Pressed(t, presses, 220));
    }
}

/// <summary>Wortvorschläge: ein Druck schreibt das ganze Wort – und das nächste wird schon vorgeschlagen.</summary>
internal sealed class WordsScene : TourScene
{
    private readonly bool _on;
    private readonly TextBlock _text, _caption;
    private readonly Border[] _chips;
    private readonly Lamp _lamp;
    private const double Loop = 6000;

    public WordsScene(bool on)
    {
        _on = on;
        Add(Box(700, 64, Paper, 14, Blue, 3), 30, 20);
        _text = Add(new TextBlock { FontSize = 32, FontWeight = FontWeights.SemiBold, Foreground = Ink, Width = 660 }, 52, 30);
        _chips = Enumerable.Range(0, 3).Select(i => Add(Key("", 214, 66, 26), 30 + i * 243, 112)).ToArray();
        _caption = Add(new TextBlock { FontSize = 19, Foreground = Dim, Width = 700, TextAlignment = TextAlignment.Center }, 30, 206);
        _lamp = new Lamp(this, 774, 80);
    }

    public override void Update(double ms)
    {
        double t = ms % Loop;
        if (!_on)
        {
            string[] seq = { "I", "Ic", "Ich", "Ich ", "Ich k", "Ich ko", "Ich kom", "Ich komm", "Ich komme" };
            int n = (int)Math.Min(seq.Length - 1, t / 600);
            _text.Text = seq[n] + (t % 1000 < 550 ? "|" : "");
            foreach (var c in _chips) c.Visibility = Visibility.Hidden;
            _caption.Text = "Ohne Vorschläge: jeder Buchstabe einzeln.";
            _lamp.Set(Pressed(t, Enumerable.Range(1, seq.Length - 1).Select(i => i * 600.0), 200));
            return;
        }
        string text;
        string[] words;
        int hi;
        bool chosen = false;
        if (t < 1500)
        {
            text = "Ich ko";
            words = new[] { "komme", "kommst", "konnte" };
            hi = t < 500 ? -1 : 0;
            chosen = t >= 1250;
        }
        else if (t < 4000)
        {
            text = "Ich komme ";
            words = new[] { "gleich", "morgen", "heute" };
            hi = t < 2000 ? -1 : t < 2800 ? 0 : 1;
            chosen = t >= 3550;
        }
        else
        {
            text = "Ich komme morgen ";
            words = new[] { "zu", "mit", "vorbei" };
            hi = -1;
        }
        _text.Text = text + (t % 1000 < 550 ? "|" : "");
        for (int i = 0; i < 3; i++)
        {
            _chips[i].Visibility = Visibility.Visible;
            ((TextBlock)_chips[i].Child).Text = "✎ " + words[i];
            Style(_chips[i], i == hi, chosen && i == hi);
        }
        _caption.Text = t < 4000 ? "Die Vorschläge laufen mit – ein Druck schreibt das ganze Wort." : "Zwei Drücke, zwei Wörter. Mouse Scan lernt mit – nur auf diesem Computer.";
        _caption.Foreground = t < 4000 ? Dim : Ui.Brush("#FF4ADE80");
        _lamp.Set(Pressed(t, new[] { 1250.0, 3550.0 }, 260));
    }
}

/// <summary>Ausblenden: lange halten – die Leiste geht, ein Druck holt sie zurück.</summary>
internal sealed class HideScene : TourScene
{
    private readonly Border _bar, _badge, _holdBar;
    private readonly Lamp _lamp;
    private const double Loop = 7200, HoldFrom = 900, HoldTo = 2700, Back = 5200;

    public HideScene()
    {
        var film = Add(Box(600, 246, Brushes.Black, 14), 150, 12);
        film.Background = new LinearGradientBrush(Ui.Brush("#FF7C2D12").Color, Ui.Brush("#FF1E1B4B").Color, 30);
        Add(new Polygon { Points = new PointCollection { new(0, 0), new(0, 70), new(60, 35) }, Fill = Ui.Brush("#CCFFFFFF") }, 424, 64);
        Add(new TextBlock { Text = "Film läuft", FontSize = 18, Foreground = Ui.Brush("#CCFFFFFF"), Width = 600, TextAlignment = TextAlignment.Center }, 150, 150);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 6, 8, 6) };
        foreach (var l in new[] { "Klicken", "Scrollen", "Schreiben", "Mehr …" })
        {
            var k = Key(l, 132, 40, 16);
            k.Margin = new Thickness(4, 0, 4, 0);
            row.Children.Add(k);
        }
        _bar = Add(Box(584, 54, Ink, 12, ChipLine, 1.5, row), 158, 196);
        _badge = Add(Box(330, 40, Ink, 20, Yellow, 2, Txt("ausgeblendet – ein Druck holt es zurück", 15, Yellow)), 285, 206);
        _holdBar = Add(Box(0, 8, Yellow, 4), 20, 200);
        Add(new TextBlock { Text = "lange halten", FontSize = 15, Foreground = Dim, Width = 120, TextAlignment = TextAlignment.Center }, 14, 214);
        _lamp = new Lamp(this, 790, 80);
    }

    public override void Update(double ms)
    {
        double t = ms % Loop;
        bool holding = t >= HoldFrom && t < HoldTo;
        _holdBar.Width = holding ? 110 * Seg(t, HoldFrom, HoldTo) : t >= HoldTo && t < HoldTo + 400 ? 110 : 0;
        double gone = t < HoldTo ? 0 : t < Back ? Ease(Seg(t, HoldTo, HoldTo + 450)) : 1 - Ease(Seg(t, Back, Back + 450));
        _bar.Opacity = 1 - gone;
        _bar.RenderTransform = new TranslateTransform(0, gone * 70);
        _badge.Visibility = t >= HoldTo + 500 && t < Back ? Visibility.Visible : Visibility.Hidden;
        bool tap = t >= Back && t < Back + 260;
        _lamp.Set(holding || tap, holding ? "halten …" : tap ? "drücken" : "Taster");
    }
}
