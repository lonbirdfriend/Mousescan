using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using MouseScan.App.Views;
using MouseScan.Core;
using MouseScan.Core.Elements;
using MouseScan.Core.Input;
using MouseScan.Core.Keyboard;
using MouseScan.Core.Mouse;
using MouseScan.Core.Prediction;
using MouseScan.Core.Scanning;
using MouseScan.Core.Settings;
using MouseScan.Core.Setup;

namespace MouseScan.App.Services;

/// <summary>
/// Der Trailer (knapp eine Minute, 1080p, 60 Bilder/s): <c>MouseScan.exe --trailer &lt;video.mp4&gt;</c>.
///
/// Vor allem eine Vorführung: Das Bild ist ein Bildschirm (150 % Skalierung) mit einem Nachrichtenfenster, unten die
/// echte Leiste (<see cref="DockView"/>). Bedient wird das echte Mouse Scan – dieselben Steuerungen und derselbe
/// Taster-Filter wie im Programm, Tempo „Schnell“, in Echtzeit. Ein „Mensch“ (<see cref="Demo.Human"/>) drückt nur den
/// einen Taster; alles andere folgt daraus. Nur zwei Dinge macht der Film von außen, jeweils an einem Schnitt: Er
/// stellt die Tastaturart um (das ist eine Einstellung) und wechselt nach dem Schreiben zurück zum Klicken.
///
/// Leitidee ist der Takt der Bedienung: Bei „Schnell“ springt die Markierung alle 0,65 s – das ist der Schlag
/// (92,3 Schläge pro Minute). Die Drücke sind so gesetzt, dass die Schritte der Markierung auf den Schlägen liegen;
/// auch die Schnitte liegen auf Schlägen. Daraus ergibt sich von selbst ein wiegender Dreier: Schlag – drücken
/// (0,2 s danach) – loslassen (0,4 s danach). Unter dem Bildschirm läuft die Spur des Tasters mit.
///
/// Neben das Video kommt <c>&lt;video&gt;.taps.txt</c> – jede Bewegung des Tasters, jeder Schritt der Markierung, jede
/// Linienposition mit Zeit. Daraus entsteht der Ton (build/trailer-musik.py, zusammengefügt von build/trailer.ps1).
/// Mit <c>--trailer-stills &lt;ordner&gt; 1.5,9,…</c> entstehen nur einzelne Bilder und die Ereignisliste (zum Prüfen).
/// </summary>
internal static class Trailer
{
    private const int Wd = 1920, Ht = 1080, Fps = 60;
    /// <summary>Ein Schlag = ein Schritt der Markierung bei Tempo „Schnell“ (ms).</summary>
    private const double Beat = 650;
    /// <summary>Der gezeigte Bildschirm ist auf 150 % gestellt: 1 DIP = 1,5 Bildpunkte.</summary>
    private const double Zoom = 1.5;
    private const double LaneH = 60, ScreenH = Ht - LaneH;
    private const double DockClickDip = 130, DockKeysDip = 300;

    private static double G(double beat) => beat * Beat;

    /// <summary>Der Ablauf in Schlägen (je 0,65 s).</summary>
    private static class T
    {
        public static readonly double
            Line2 = G(2), Chips = G(4),
            Demo = G(10),          // Bildschirm an: „einfach“
            Write = G(16),         // drei Tastaturen, ein Text
            Qwertz = G(28), Morse = G(42),
            Precise = G(48),       // „präzise“: die Linien
            Robust = G(64),        // „robust“: der Filter
            Shaky = G(67) - 719,   // der unruhige Druck – so gelegt, dass der Klick genau auf einen Schlag fällt
            Scope = G(68),
            End = G(74), Reply = G(78), Final = G(82),
            Total = G(84);
    }

    public static double Total => T.Total / 1000;

    // ------------------------------------------------------------------ Farben und Schriften

    private static SolidColorBrush B(string hex) => Ui.Brush(hex);

    private static readonly SolidColorBrush
        DeskBg = B("#FFD5DBE3"), LaneBg = B("#FFC3CBD6"), LaneLine = B("#FFA9B3C0"),
        Ink = B("#FF0E1116"), InkDim = B("#FF46515F"), InkFaint = B("#FF8791A0"),
        Paper = B("#FFFFFFFF"), PaperLine = B("#FFBAC4D0"), PaperDim = B("#FFEEF1F5"),
        Yellow = B("#FFFFD400"), YellowDeep = B("#FFE0B800"),
        AppBg = B("#FF0E1116"), AppSurface = B("#FF1A1F27"), AppBorder = B("#FF323A46"), AppText = B("#FFF5F7FA"),
        Green = B("#FF16A34A"), Blue = B("#FF2563EB"), Fine = B("#FF22D3EE"), White = B("#FFFFFFFF"), Black = B("#FF000000");

    private static readonly FontFamily Head = new("Bahnschrift"),
        Body = new("Segoe UI Variable Text, Segoe UI"),
        UiFont = new("Segoe UI Variable Display, Segoe UI"),
        Mono = new("Cascadia Mono, Consolas");

    // ------------------------------------------------------------------ Der Bildschirm (Bildpunkte)

    /// <summary>
    /// Wo Fenster, Eingabefeld und „Senden“ liegen. Die Leiste hält sich ihren Platz frei wie die Taskleiste –
    /// das Fenster füllt, was darüber bleibt, und wird kleiner, sobald die Tastatur aufgeht.
    /// </summary>
    private sealed record Layout(double DockTop, Rect Win, Rect Field, Rect Send);

    private static readonly Layout ClickLayout = MakeLayout(DockClickDip), KeysLayout = MakeLayout(DockKeysDip);

    private static Layout MakeLayout(double dockDip)
    {
        double dockTop = ScreenH - dockDip * Zoom;
        var win = new Rect(70, 46, 1040, dockTop - 46 - 34);
        double y = win.Bottom - 84;
        return new(dockTop, win, new Rect(win.X + 30, y, 800, 62), new Rect(win.X + 854, y, 156, 62));
    }

    private const double ColX = 1190, ColW = 670;

    private sealed record Msg(bool Mine, string Text, string Time);

    // ------------------------------------------------------------------ Ablauf

    public static void Render(string outFile) => Run(outFile, null);

    public static void Stills(string dir, IEnumerable<double> times) => Run(dir, times.OrderBy(x => x).ToArray());

    private static void Run(string target, double[]? stills)
    {
        target = System.IO.Path.GetFullPath(target);
        var demo = new Demo();
        var rtb = new RenderTargetBitmap(Wd, Ht, 96, 96, PixelFormats.Pbgra32);
        var sw = Stopwatch.StartNew();

        void FrameAt(double t)
        {
            double ms = t * 1000;
            demo.AdvanceTo(ms);
            var root = new Canvas { Width = Wd, Height = Ht, ClipToBounds = true, Background = DeskBg };
            DockView? view = null;
            if (ms < T.Demo) DrawIntro(root, ms);
            else view = DrawScreen(root, ms, demo);
            DrawLane(root, ms, demo);
            root.Measure(new Size(Wd, Ht));
            root.Arrange(new Rect(0, 0, Wd, Ht));
            root.UpdateLayout();
            if (view != null)
            {
                // Ablaufbalken und Lampe brauchen die fertigen Maße der Leiste.
                view.Tick(demo.App, demo.State());
                root.UpdateLayout();
            }
            rtb.Clear();
            rtb.Render(root);
            Release(root);
        }

        if (stills != null)
        {
            Directory.CreateDirectory(target);
            foreach (double t in stills)
            {
                FrameAt(t);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(rtb));
                using var fs = File.Create(System.IO.Path.Combine(target, $"still-{t.ToString("00.00", CultureInfo.InvariantCulture)}.png"));
                enc.Save(fs);
            }
            demo.AdvanceTo(T.Total);
            demo.WriteEvents(System.IO.Path.Combine(target, "taps.txt"));
            return;
        }

        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
        var psi = new ProcessStartInfo("ffmpeg",
            $"-y -loglevel error -f rawvideo -pix_fmt bgra -s {Wd}x{Ht} -r {Fps} -i - " +
            $"-c:v libx264 -preset slow -crf 18 -pix_fmt yuv420p -movflags +faststart \"{target}\"")
        {
            RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true,
        };
        using var ff = Process.Start(psi) ?? throw new InvalidOperationException("ffmpeg nicht gefunden");
        ff.ErrorDataReceived += (_, e) => { if (e.Data != null) Log.Info("ffmpeg: " + e.Data); };
        ff.BeginErrorReadLine();
        var stdin = ff.StandardInput.BaseStream;
        var buf = new byte[Wd * Ht * 4];
        int frames = (int)Math.Round(Total * Fps);
        for (int f = 0; f < frames; f++)
        {
            FrameAt(f / (double)Fps);
            rtb.CopyPixels(buf, Wd * 4, 0);
            stdin.Write(buf, 0, buf.Length);
            if (f % 120 == 0) Log.Info($"Trailer: Bild {f}/{frames} ({sw.Elapsed.TotalSeconds:0} s)");
            if (f % 60 == 0) GC.Collect();
        }
        stdin.Close();
        ff.WaitForExit();
        demo.AdvanceTo(T.Total);
        demo.WriteEvents(target + ".taps.txt");
        Log.Info($"Trailer fertig: {target} ({sw.Elapsed.TotalSeconds:0} s)");
    }

    /// <summary>Wiederverwendete Flächen (die Leiste) aus dem Bild lösen.</summary>
    private static void Release(Panel p)
    {
        foreach (var child in p.Children.OfType<FrameworkElement>().ToList())
        {
            if (child is Panel inner) Release(inner);
            else if (child is Viewbox v) v.Child = null;
            else if (child is Decorator { Child: Panel panel }) Release(panel);
        }
        p.Children.Clear();
    }

    // ================================================================== Die Vorführung: echtes Mouse Scan, ein Taster

    /// <summary>
    /// Mouse Scan, wie es im Programm verdrahtet ist (Taster → Filter → Steuerung), auf einem gedachten Bildschirm.
    /// Die Zeit läuft in Schritten von 1 ms mit dem Film mit – nichts ist gerafft.
    /// </summary>
    private sealed class Demo
    {
        public readonly AppSettings S = new();
        public readonly AppController App;
        public readonly KeyboardController Kb;
        public readonly DesktopController Desk;
        private readonly SwitchFilter _filter = new();
        private readonly List<KeyboardLayout> _layouts = LayoutStore.LoadAll(null);
        private readonly DockView _clickView = new() { Width = Wd / Zoom, Height = DockClickDip };
        private readonly DockView _keysView = new() { Width = Wd / Zoom, Height = DockKeysDip };
        private readonly IEnumerator<Func<bool>> _human;
        private Func<bool>? _wait;
        private bool _live, _dirty = true;
        private DockView? _shown;
        private DesktopPhase _phase = DesktopPhase.Idle;
        private readonly List<string> _events = new();

        /// <summary>Filmzeit in ms.</summary>
        public double Ms { get; private set; }
        public bool RawDown { get; private set; }
        /// <summary>Jede Bewegung des Kontakts (auch Prellen) – für die Spur.</summary>
        public List<(double At, bool Down)> Raw { get; } = new();
        /// <summary>Was der Filter daraus gemacht hat (mit dem echten Zeitpunkt).</summary>
        public List<(double At, bool Down)> Counted { get; } = new();
        /// <summary>Wann die Markierung gesprungen ist.</summary>
        public List<double> Steps { get; } = new();
        /// <summary>Der Text im Nachrichtenfeld.</summary>
        public string Field { get; private set; } = "";
        public double TypedAt { get; private set; } = -1e9;
        public int TypedLength { get; private set; }
        public (int X, int Y) Pointer { get; private set; } = (590, 300);
        public double SentAt { get; private set; } = double.MaxValue;
        public string SentText { get; private set; } = "";
        public Dictionary<string, double> Marks { get; } = new();

        private static RectD Px(Rect r) => new(r.X, r.Y, r.Width, r.Height);
        /// <summary>Was die Bedienflächen-Suche auf diesem Bildschirm fände (im Klick-Modus).</summary>
        private static readonly ScreenElement[] Targets =
        {
            new("Senden", "Button", Px(ClickLayout.Send)),
            new("Nachricht", "Edit", Px(ClickLayout.Field), ElementRole.Text),
        };

        public Demo()
        {
            SpeedPresets.Apply(S, SpeedPresets.Fast);          // Tempo „Schnell“: 650 ms je Feld, Linie in 4,5 s quer
            S.Keyboard.Morse.Tempo = MorseTempo.Schnell;
            S.Feedback.Sounds = false;
            S.Normalize();

            var predictor = new WordPredictor();
            predictor.LoadBuiltIn();
            Kb = new KeyboardController(S, LayoutStore.For(_layouts, S.Keyboard), predictor) { Layers = _layouts };
            Desk = new DesktopController(S);
            Desk.SetBounds(Wd, (int)ScreenH);
            App = new AppController(Kb, Desk, S);

            var theme = Theme.For(S);
            foreach (var v in new[] { _clickView, _keysView })
            {
                v.ApplyTheme(theme);
                v.FontFamily = theme.Font;
            }

            // Verdrahtung wie in App.cs – nur schreibt und klickt Mouse Scan hier auf den gedachten Bildschirm.
            _filter.Edge += (edge, at) =>
            {
                Counted.Add((at.TotalMilliseconds, edge == SwitchEdge.Down));
                App.OnEdge(edge, at);
            };
            Kb.Changed += () => _dirty = true;
            Desk.Changed += () => _dirty = true;
            Kb.TypeText += text =>
            {
                Field += text;
                TypedAt = Ms;
                TypedLength = text.Length;
                Event("type", text.Replace(' ', '_'));
            };
            Kb.Command += c => { if (c == KeyCommand.Backspace && Field.Length > 0) Field = Field[..^1]; };
            Kb.Nav.Feedback += k => OnFeedback(Kb.Nav, k);
            Desk.Nav.Feedback += k => OnFeedback(Desk.Nav, k);
            Kb.Morse.Feedback += k => { if (k == FeedbackKind.Select) Event("letter", ""); };
            Desk.TargetsRequested += () => Desk.SetTargets(Targets);
            Desk.PointerMove += (x, y) => Pointer = (x, y);
            Desk.Click += (kind, x, y, _) =>
            {
                Pointer = (x, y);
                Event("click", kind.ToString());
                if (kind == ClickKind.Left && ClickLayout.Send.Contains(x, y) && Field.Trim().Length > 0)
                {
                    SentText = Field.Trim();
                    Field = "";
                    SentAt = Ms;
                    Event("sent", "");
                }
            };
            App.ModeChanged += m =>
            {
                _dirty = true;
                if (m == AppMode.Keyboard) Kb.SetContext(Field);
                Event("mode", m.ToString());
            };

            Event("tempo", (Beat / 1000).ToString("0.000", CultureInfo.InvariantCulture));
            Event("total", (T.Total / 1000).ToString("0.000", CultureInfo.InvariantCulture));
            _human = Human().GetEnumerator();
        }

        public DockState State() => new()
        {
            Mode = App.Mode, Paused = false, SwitchDown = RawDown, Now = TimeSpan.FromMilliseconds(Ms),
            Preview = App.Mode == AppMode.Keyboard ? Field : "", HideProgress = App.HideProgress(TimeSpan.FromMilliseconds(Ms)),
        };

        /// <summary>Die Leiste für den aktuellen Modus – neu aufgebaut nur, wenn sich etwas geändert hat.</summary>
        public DockView View()
        {
            var view = App.Mode == AppMode.Keyboard ? _keysView : _clickView;
            if (_dirty || !ReferenceEquals(view, _shown))
            {
                _dirty = false;
                _shown = view;
                view.Render(App, State(), S);
            }
            return view;
        }

        public void AdvanceTo(double ms)
        {
            while (Ms + 1 <= ms)
            {
                Ms += 1;
                Act();
                var now = TimeSpan.FromMilliseconds(Ms);
                // wie App.OnTick
                _filter.Configure(S.Timing, morse: App.Mode == AppMode.Keyboard && Kb.IsMorse);
                _filter.Tick(now);
                App.Tick(_filter.ClockFor(now));
                Observe();
            }
        }

        // -------------------------------------------------------------- Ereignisse für Ton und Spur

        private void Event(string kind, string args) =>
            _events.Add((Ms / 1000).ToString("0.000", CultureInfo.InvariantCulture) + " " + kind + (args.Length > 0 ? " " + args : ""));

        public void WriteEvents(string file) => File.WriteAllLines(file, _events);

        /// <summary>Eine Zeit merken (für Texte und Schnitte), einmal.</summary>
        private void Mark(string name)
        {
            if (!Marks.ContainsKey(name)) Marks[name] = Ms;
            Event("mark", name);
        }

        public double At(string mark) => Marks.TryGetValue(mark, out double t) ? t : double.MaxValue;

        private void OnFeedback(ScanNavigator nav, FeedbackKind kind)
        {
            var l = nav.Current;
            string where = ReferenceEquals(nav, Desk.Nav)
                ? Desk.Phase == DesktopPhase.Choice ? "choice" : "menu"
                : nav.Levels.Count switch
                {
                    <= 1 => "rows",
                    2 => nav.Levels[1].Owner?.Tag is SuggestionsRowTag ? "words" : "keys",
                    _ => "chars",
                };
            switch (kind)
            {
                case FeedbackKind.Step when l != null:
                    Steps.Add(Ms);
                    Event("step", $"{l.Highlight} {l.Items.Count} {where}");
                    break;
                case FeedbackKind.Select:
                    Event("select", where);
                    break;
                case FeedbackKind.Threshold:
                    Event("park", where);
                    break;
                case FeedbackKind.Cancel:
                    Event("cancel", where);
                    break;
            }
        }

        /// <summary>Nach jedem Takt: Phasenwechsel und Linienposition festhalten (alle 10 ms).</summary>
        private void Observe()
        {
            var p = Desk.Phase;
            if (p != _phase)
            {
                _phase = p;
                Event("phase", p.ToString());
                if (p == DesktopPhase.Aimed) Mark("aimed");
            }
            if (Math.Round(Ms) % 10 != 0) return;
            if (p is DesktopPhase.SweepX or DesktopPhase.FineX) Event("lx", (Desk.LineX / Wd).ToString("0.0000", CultureInfo.InvariantCulture));
            else if (p is DesktopPhase.SweepY or DesktopPhase.FineY) Event("ly", (Desk.LineY / ScreenH).ToString("0.0000", CultureInfo.InvariantCulture));
        }

        // -------------------------------------------------------------- Der Taster

        private void SetRaw(bool down, string kind)
        {
            if (down == RawDown) return;
            RawDown = down;
            Raw.Add((Ms, down));
            Event(kind, "");
            if (_live) _filter.Raw(down, TimeSpan.FromMilliseconds(Ms));
        }

        private bool Morsing => _live && App.Mode == AppMode.Keyboard && Kb.IsMorse;
        private void Press() => SetRaw(true, Morsing ? "mdown" : "down");
        private void Let() => SetRaw(false, Morsing ? "mup" : "up");
        /// <summary>Unruhe am Kontakt: Prellen, Wackler, Nachdrücken.</summary>
        private void Jitter(bool down) => SetRaw(down, down ? "cdown" : "cup");

        private void Act()
        {
            while (true)
            {
                if (_wait != null && !_wait()) return;
                if (!_human.MoveNext()) { _wait = () => false; return; }
                _wait = _human.Current;
            }
        }

        private Func<bool> Until(double ms) => () => Ms >= ms;

        private Func<bool> After(double ms)
        {
            double at = Ms + ms;
            return () => Ms >= at;
        }

        /// <summary>Das Feld leuchtet seit mindestens <paramref name="into"/> ms.</summary>
        private Func<bool> Lit(ScanNavigator nav, Func<ScanItem, bool> match, double into) => () =>
            nav.State == NavState.Scanning && nav.Current is { Parked: false, Waiting: false, Current: { } item } l
            && match(item) && Ms - l.StepStart.TotalMilliseconds >= into;

        private void SetKeyboard(KeyboardKind kind)
        {
            // wie App.ApplySettings nach einem Wechsel der Tastaturart
            S.Keyboard.Kind = kind;
            Kb.Layout = LayoutStore.For(_layouts, S.Keyboard);
            Kb.Abort();
            _dirty = true;
            Event("keyboard", kind.ToString());
        }

        /// <summary>
        /// Der Mensch am Taster. Er sieht nur, was leuchtet, und drückt oder lässt los. Seine Zeiten sind so gewählt,
        /// dass die Schritte der Markierung auf den Schlägen liegen: gedrückt wird 200 ms nach einem Schlag (das erste
        /// Feld bleibt 450 ms), losgelassen 400 ms nach einem Schlag (das erste Feld der nächsten Ebene bleibt 900 ms).
        /// Auch wer nur kurz tippt, tut es hier 400 ms nach dem Schlag – so bleibt alles in einem Dreier-Raster
        /// (0 · 200 · 400 ms), nach dem sich der Ton richtet.
        /// </summary>
        private IEnumerable<Func<bool>> Human()
        {
            // Vorspann: ein Druck holt die zweite Zeile. Mouse Scan hängt noch nicht am Taster.
            yield return Until(T.Line2);
            Press();
            yield return After(140);
            Let();
            for (double at = T.Chips; at < T.Demo; at += Beat)
            {
                yield return Until(at);
                Event("chip", ChipAt(at, T.Chips).ToString());
            }
            yield return Until(T.Demo);
            _live = true;
            Event("cut", "demo");

            // einfach: halten – Klicken · Scrollen · Schreiben – loslassen nimmt
            yield return Until(T.Demo + G(3) + 200);
            Press();
            yield return Lit(Desk.Nav, i => i.Tag is DesktopItemTag { Id: "keyboard" }, 400);
            Let();
            yield return Until(T.Write);
            Event("cut", "write");

            // Wortampel: B = Grün → „A B C“ → B
            yield return Until(T.Write + G(1) + 200);
            Press();
            yield return Lit(Kb.Nav, i => i.Tag is RowTag { Row: 0 }, 400);
            Let();
            yield return Lit(Kb.Nav, i => i.Tag is KeyTag { Row: 0, Key: 0 }, 450);
            Press();
            yield return Lit(Kb.Nav, i => i.Tag is CharTag { Char: 1 }, 265);
            Let();
            Mark("letter-b");
            // … und der Wortvorschlag „Bin“
            yield return Until(T.Write + G(6) + 200);
            Press();
            yield return Lit(Kb.Nav, i => i.Tag is SuggestionsRowTag, 400);
            Let();
            yield return Lit(Kb.Nav, i => i.Label == "Bin", 400);
            Press();
            yield return After(150);
            Let();

            // QWERTZ: g = Reihe „a s d f g“ → g, dann der Vorschlag „gleich“
            yield return Until(T.Qwertz);
            SetKeyboard(KeyboardKind.Qwertz);
            Event("cut", "qwertz");
            yield return Until(T.Qwertz + G(1) + 200);
            Press();
            yield return Lit(Kb.Nav, i => i.Tag is RowTag { Row: 2 }, 400);
            Let();
            yield return Lit(Kb.Nav, i => i.Tag is KeyTag { Row: 2, Key: 4 }, 400);
            Press();
            yield return After(150);
            Let();
            Mark("letter-g");
            yield return Until(T.Qwertz + G(11) + 200);
            Press();
            yield return Lit(Kb.Nav, i => i.Tag is SuggestionsRowTag, 400);
            Let();
            yield return Lit(Kb.Nav, i => i.Label == "gleich", 650);
            Press();
            yield return After(150);
            Let();

            // Morse: d = − · ·   a = · −   Punkt 0,1 s, Strich 0,3 s – im selben Raster (0 · 200 · 400 ms nach dem Schlag)
            yield return Until(T.Morse);
            SetKeyboard(KeyboardKind.Morse);
            Event("cut", "morse");
            foreach (var (at, hold) in new[]
                     {
                         (T.Morse + G(1), 300.0), (T.Morse + G(1) + 400, 100), (T.Morse + G(2), 100),     // d
                         (T.Morse + G(3), 100), (T.Morse + G(3) + 200, 300),                              // a
                     })
            {
                yield return Until(at);
                Press();
                yield return Until(at + hold);
                Let();
            }

            // präzise: zurück zum Klicken (ein Schnitt), kurz tippen – die Linie läuft
            yield return Until(T.Precise);
            App.SetMode(AppMode.Desktop);
            Event("cut", "precise");
            yield return Until(T.Precise + G(2));
            Press();
            yield return After(150);
            Let();
            // zu spät gedrückt: Die Linie ist schon am Knopf vorbei …
            var send = ClickLayout.Send;
            double sendX = send.X + send.Width / 2, sendY = send.Y + send.Height / 2;
            yield return () => Desk.Phase == DesktopPhase.SweepX && Desk.LineX >= sendX + 118;
            Press();
            Mark("late");
            // … weiter halten: sie läuft langsam zurück. Loslassen, wenn sie auf dem Knopf steht.
            yield return () => Desk.Phase == DesktopPhase.FineX && Desk.LineX <= sendX;
            Let();
            Mark("second");
            // zweite Linie: diesmal rechtzeitig
            yield return () => Desk.Phase == DesktopPhase.SweepY && Desk.LineY >= sendY + 6;
            Press();
            yield return After(150);
            Let();

            // robust: ein unruhiger Druck – der Kontakt prellt, wackelt beim Halten, und hinterher zuckt die Hand nach
            yield return Until(T.Robust);
            Event("cut", "robust");
            yield return Until(T.Shaky);
            double s = Ms;
            Mark("shaky");
            Press();
            foreach (var (at, down) in new[]
                     {
                         (11.0, false), (21, true), (30, false), (42, true),          // Prellen beim Drücken
                         (330, false), (375, true),                                    // Wackler beim Halten (45 ms)
                         (640, false), (650, true), (659, false),                      // Prellen beim Loslassen
                         (742, true), (838, false),                                    // Nachdrücken 83 ms später
                     })
            {
                yield return Until(s + at);
                if (at == 640) Let(); else Jitter(down);
            }
            yield return Until(T.Scope);
            Event("cut", "scope");
            for (int i = 0; i < 3; i++)
            {
                yield return Until(T.Scope + (i + 1) * Beat);
                Event("label", i.ToString());
            }
            yield return Until(T.End);
            Event("cut", "end");
            for (double at = T.End + 2 * Beat; at < T.Total - 1; at += Beat)
            {
                yield return Until(at);
                if (Math.Abs(at - T.Reply) < 1) Event("reply", "");
                if (Math.Abs(at - T.Final) < 1) Event("final", "");
                Event("chip", ChipAt(at, T.End + 2 * Beat).ToString());
            }
        }
    }

    /// <summary>Welches der drei Wörter die Markierung trägt (ein Schritt je Schlag).</summary>
    private static int ChipAt(double ms, double from) => (int)Math.Floor((ms - from) / Beat + 1e-6) % 3;

    // ================================================================== Vorspann: die Aufgabe

    private static void DrawIntro(Canvas c, double ms)
    {
        Put(c, Spaced("MOUSE SCAN  ·  DIE AUFGABE", Mono, 22, InkDim, 4), 142, 132);
        Put(c, Txt("Ein ganzer Computer.", Head, 138, Ink, FontWeights.SemiBold), 132, 186);
        if (ms >= T.Line2) Put(c, Txt("Ein einziger Taster.", Head, 138, Ink, FontWeights.SemiBold), 132, 346);
        if (ms < T.Chips) return;
        Put(c, Txt("Dann muss die Bedienung dreierlei sein:", Body, 40, InkDim, FontWeights.Normal), 142, 610);
        double step = (ms - T.Chips) / Beat;
        Put(c, ChipStrip(1240, 150, 54, ChipAt(ms, T.Chips), step - Math.Floor(step)), 136, 690);
    }

    /// <summary>
    /// einfach · präzise · robust im Aussehen der Leiste; eines trägt die Markierung von Mouse Scan
    /// (weiße Fläche, Doppelrahmen, Ablaufbalken).
    /// </summary>
    private static Border ChipStrip(double w, double h, double font, int marked, double progress)
    {
        double k = font / 21;
        var grid = new UniformGrid { Rows = 1 };
        string[] words = { "einfach", "präzise", "robust" };
        for (int i = 0; i < words.Length; i++)
        {
            bool hi = i == marked;
            var cell = new Grid();
            cell.Children.Add(new TextBlock
            {
                Text = words[i], FontFamily = UiFont, FontSize = font, FontWeight = FontWeights.SemiBold, Foreground = hi ? Black : AppText,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            });
            if (hi && progress >= 0)
            {
                var bar = new Grid { VerticalAlignment = VerticalAlignment.Bottom, Height = 4 * k, Margin = new Thickness(6 * k, 0, 6 * k, 1.5 * k) };
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.0001, progress), GridUnitType.Star) });
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.0001, 1 - progress), GridUnitType.Star) });
                bar.Children.Add(new Border { Background = Blue, CornerRadius = new CornerRadius(2 * k) });
                cell.Children.Add(bar);
            }
            grid.Children.Add(new Border
            {
                Margin = new Thickness(3 * k), CornerRadius = new CornerRadius(14 * k), BorderThickness = new Thickness(hi ? 2 * k : 0), BorderBrush = hi ? White : null,
                Child = new Border
                {
                    Background = hi ? White : AppSurface, BorderBrush = hi ? Black : AppBorder, BorderThickness = new Thickness(hi ? 3 * k : 1 * k),
                    CornerRadius = new CornerRadius(11 * k), Child = cell,
                },
            });
        }
        return new Border { Width = w, Height = h, Background = AppBg, CornerRadius = new CornerRadius(18 * k), Padding = new Thickness(7 * k), Child = grid };
    }

    // ================================================================== Der Bildschirm

    private static DockView DrawScreen(Canvas c, double ms, Demo d)
    {
        var view = d.View();
        var lay = d.App.Mode == AppMode.Keyboard ? KeysLayout : ClickLayout;

        DrawWindow(c, ms, d, lay);
        DrawCaptions(c, ms, d, lay);
        if (view.Parent is Viewbox old) old.Child = null;
        Put(c, new Viewbox { Width = Wd, Height = ScreenH - lay.DockTop, Stretch = Stretch.Fill, Child = view }, 0, lay.DockTop);
        DrawOverlay(c, d, lay);
        DrawPointer(c, d);
        return view;
    }

    // ------------------------------------------------------------------ Nachrichtenfenster

    private static List<Msg> Chat(double ms, Demo d)
    {
        var list = new List<Msg>
        {
            new(false, "Das Essen ist gleich fertig.", "17:38"),
            new(true, "Super", "17:39"),
            new(false, "Wann kommst du?", "17:42"),
        };
        if (ms >= d.SentAt) list.Add(new(true, d.SentText, "17:43"));
        if (ms >= T.Reply) list.Add(new(false, "Schön, bis gleich!", "17:44"));
        return list;
    }

    private static void DrawWindow(Canvas c, double ms, Demo d, Layout lay)
    {
        var w = lay.Win;
        // flacher Schatten, dann das Fenster
        Put(c, new Border { Width = w.Width, Height = w.Height, CornerRadius = new CornerRadius(18), Background = B("#22101828") }, w.X + 6, w.Y + 10);
        var win = new Canvas { Width = w.Width, Height = w.Height, ClipToBounds = true };
        Put(c, new Border { Width = w.Width, Height = w.Height, CornerRadius = new CornerRadius(18), Background = Paper, BorderBrush = PaperLine, BorderThickness = new Thickness(1.5) }, w.X, w.Y);
        Put(c, win, w.X, w.Y);

        // Titelzeile
        Put(win, new Border { Width = w.Width - 3, Height = 62, CornerRadius = new CornerRadius(17, 17, 0, 0), Background = PaperDim }, 1.5, 1.5);
        Put(win, new Rectangle { Width = w.Width, Height = 1.5, Fill = PaperLine }, 0, 63);
        var avatar = new Grid { Width = 40, Height = 40 };
        avatar.Children.Add(new Ellipse { Fill = InkDim });
        avatar.Children.Add(new TextBlock { Text = "M", FontFamily = Body, FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        Put(win, avatar, 24, 12);
        Put(win, Txt("Mara", Body, 27, Ink, FontWeights.SemiBold), 78, 13);
        // Fensterknöpfe: nur angedeutet
        Put(win, new Rectangle { Width = 18, Height = 2.5, Fill = InkFaint }, w.Width - 150, 32);
        Put(win, new Rectangle { Width = 16, Height = 16, Stroke = InkFaint, StrokeThickness = 2.5 }, w.Width - 98, 24);
        Put(win, new Line { X1 = 0, Y1 = 0, X2 = 17, Y2 = 17, Stroke = InkFaint, StrokeThickness = 2.5 }, w.Width - 48, 24);
        Put(win, new Line { X1 = 17, Y1 = 0, X2 = 0, Y2 = 17, Stroke = InkFaint, StrokeThickness = 2.5 }, w.Width - 48, 24);

        // Nachrichten: die neueste unten, ältere rutschen nach oben aus dem Bild
        double fieldTop = lay.Field.Y - w.Y, chatTop = 64.5, chatH = fieldTop - 22 - chatTop;
        var chat = new Canvas { Width = w.Width, Height = chatH, ClipToBounds = true };
        Put(win, chat, 0, chatTop);
        var list = Chat(ms, d);
        double y = chatH;
        for (int i = list.Count - 1; i >= 0 && y > 0; i--)
        {
            var m = list[i];
            var bubble = Bubble(m.Text, m.Mine ? Yellow : PaperDim, Ink, left: !m.Mine);
            bubble.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double bw = bubble.DesiredSize.Width, bh = bubble.DesiredSize.Height;
            y -= bh;
            double x = m.Mine ? w.Width - 30 - bw : 30;
            Put(chat, bubble, x, y);
            var time = Txt(m.Mine ? m.Time + "  ✓" : m.Time, Body, 19, InkFaint, FontWeights.Normal);
            time.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Put(chat, time, m.Mine ? x - 16 - time.DesiredSize.Width : x + bw + 16, y + bh - 34);
            y -= 16;
        }

        // Eingabefeld: der neue Text leuchtet kurz gelb – so sieht man, was der letzte Druck geschrieben hat
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        string text = d.Field;
        double since = ms - d.TypedAt;
        if (since < 700 && d.TypedLength > 0 && d.TypedLength <= text.Length)
        {
            row.Children.Add(Txt(Visible(text[..^d.TypedLength]), Body, 31, Ink, FontWeights.Normal));
            byte alpha = (byte)(255 * (1 - Clamp01((since - 350) / 350)));
            row.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(alpha, 0xFF, 0xD4, 0x00)), CornerRadius = new CornerRadius(5),
                Child = Txt(Visible(text[^d.TypedLength..]), Body, 31, Ink, FontWeights.Normal),
            });
        }
        else row.Children.Add(Txt(Visible(text), Body, 31, Ink, FontWeights.Normal));
        if (ms % 1060 < 560) row.Children.Add(new Rectangle { Width = 2.5, Height = 36, Fill = Ink, Margin = new Thickness(2, 0, 0, 0) });
        Put(win, new Border
        {
            Width = lay.Field.Width, Height = lay.Field.Height, CornerRadius = new CornerRadius(14), Background = Paper, BorderBrush = PaperLine,
            BorderThickness = new Thickness(2), Padding = new Thickness(22, 0, 22, 0), Child = row,
        }, lay.Field.X - w.X, fieldTop);

        // Senden – kurz blau, wenn geklickt wurde
        bool flash = ms >= d.SentAt && ms - d.SentAt < 220;
        Put(win, new Border
        {
            Width = lay.Send.Width, Height = lay.Send.Height, CornerRadius = new CornerRadius(14), Background = flash ? Blue : Ink,
            Child = Txt("Senden", Body, 27, White, FontWeights.SemiBold, center: true),
        }, lay.Send.X - w.X, fieldTop);
    }

    /// <summary>Leerzeichen am Ende sichtbar halten (WPF schneidet sie beim Messen ab).</summary>
    private static string Visible(string s) => s.Replace(' ', '\u00A0');

    private static Border Bubble(string text, Brush fill, Brush fg, bool left) => new()
    {
        Background = fill, CornerRadius = left ? new CornerRadius(6, 22, 22, 22) : new CornerRadius(22, 6, 22, 22),
        Padding = new Thickness(24, 12, 24, 14), Child = Txt(text, Body, 31, fg, FontWeights.Normal),
    };

    // ------------------------------------------------------------------ Was Mouse Scan über den Bildschirm legt

    /// <summary>
    /// Linien, Zielkreis, Rahmen des Ziel-Magneten und die Schilder am Ziel – gezeichnet wie in
    /// <see cref="ScanOverlayWindow"/> (gleiche Farben und Maße, mal 1,5), Positionen aus der echten Steuerung.
    /// </summary>
    private static void DrawOverlay(Canvas c, Demo d, Layout lay)
    {
        var m = d.Desk;
        var p = m.Phase;
        if (d.App.Mode == AppMode.Keyboard)
        {
            // Rahmen ums aktive Eingabefeld
            DoubleFrame(c, Inflate(lay.Field, 6 * Zoom), Blue, White, 4 * Zoom, 2 * Zoom);
            return;
        }
        if (d.App.Mode != AppMode.Desktop) return;

        bool choice = p == DesktopPhase.Choice, aimed = p == DesktopPhase.Aimed;
        if (m.HoverTarget is { } target)
        {
            var frame = Inflate(new Rect(target.Bounds.X, target.Bounds.Y, target.Bounds.W, target.Bounds.H), 6 * Zoom);
            DoubleFrame(c, frame, Green, White, 5 * Zoom, 3 * Zoom);
            if (!choice && !aimed) Label(c, target.Name, frame, 20 * Zoom);
        }
        if (choice || aimed)
        {
            var (px, py) = m.ChoicePoint;
            var spot = new Rect(px - 34 * Zoom, py - 34 * Zoom, 68 * Zoom, 68 * Zoom);
            if (aimed) Label(c, "Drücken: Linksklick  ·  Halten: Auswahl", spot, 22 * Zoom);
            else if (m.Nav.Current?.Current is { } item) Label(c, item.IsNeutral ? "✕ nicht klicken" : item.Label, spot, 28 * Zoom);
        }

        double t = Math.Max(3, d.S.Mouse.LineThickness) * Zoom, edge = 2 * Zoom;
        bool xActive = p is DesktopPhase.SweepX or DesktopPhase.FineX;
        bool yActive = p is DesktopPhase.SweepY or DesktopPhase.FineY or DesktopPhase.Aimed or DesktopPhase.Choice;
        Rectangle Bar(Brush fill, double w, double h) => new() { Width = w, Height = h, Fill = fill, Stroke = Black, StrokeThickness = edge };
        if (xActive) Put(c, Bar(p == DesktopPhase.FineX ? Fine : White, t, ScreenH), m.LineX - t / 2, 0);
        if (yActive && m.FixedX is { } fx)
        {
            Put(c, Bar(B("#99FFFFFF"), t, ScreenH), fx - t / 2, 0);
            Put(c, Bar(p == DesktopPhase.SweepY ? White : Fine, Wd, t), 0, m.LineY - t / 2);
            double outer = 56 * Zoom, inner = 46 * Zoom;
            Put(c, new Ellipse { Width = outer, Height = outer, Stroke = White, StrokeThickness = 5 * Zoom }, fx - outer / 2, m.LineY - outer / 2);
            Put(c, new Ellipse { Width = inner, Height = inner, Stroke = Black, StrokeThickness = 3 * Zoom }, fx - inner / 2, m.LineY - inner / 2);
        }
    }

    private static Rect Inflate(Rect r, double by) => new(r.X - by, r.Y - by, r.Width + 2 * by, r.Height + 2 * by);

    private static void DoubleFrame(Canvas c, Rect r, Brush inner, Brush outer, double innerW, double outerW)
    {
        Put(c, new Rectangle { Width = r.Width + 2 * outerW, Height = r.Height + 2 * outerW, RadiusX = 10 * Zoom, RadiusY = 10 * Zoom, Stroke = outer, StrokeThickness = outerW }, r.X - outerW, r.Y - outerW);
        Put(c, new Rectangle { Width = r.Width, Height = r.Height, RadiusX = 8 * Zoom, RadiusY = 8 * Zoom, Stroke = inner, StrokeThickness = innerW }, r.X, r.Y);
    }

    private static void Label(Canvas c, string text, Rect frame, double fontSize)
    {
        var tb = new Border
        {
            Background = White, BorderBrush = Black, BorderThickness = new Thickness(2 * Zoom), CornerRadius = new CornerRadius(8 * Zoom),
            Padding = new Thickness(10 * Zoom, 4 * Zoom, 10 * Zoom, 4 * Zoom),
            Child = new TextBlock { Text = text, FontFamily = UiFont, FontSize = fontSize, FontWeight = FontWeights.SemiBold, Foreground = Black },
        };
        tb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double y = frame.Top - tb.DesiredSize.Height - 8 * Zoom;
        if (y < 6) y = frame.Bottom + 8 * Zoom;
        double x = Math.Clamp(frame.Left, 6, Math.Max(6, Wd - tb.DesiredSize.Width - 6));
        Put(c, tb, x, y);
    }

    /// <summary>Der Mauszeiger: folgt der zweiten Linie (Hover) und bleibt am Ziel stehen.</summary>
    private static void DrawPointer(Canvas c, Demo d)
    {
        var arrow = new Polygon
        {
            Points = new PointCollection { new(0, 0), new(0, 25), new(6.5, 19.5), new(11, 29), new(15, 27.3), new(10.6, 18), new(18.5, 18) },
            Fill = White, Stroke = Black, StrokeThickness = 1.6, StrokeLineJoin = PenLineJoin.Round,
            RenderTransform = new ScaleTransform(Zoom, Zoom),
        };
        Put(c, arrow, d.Pointer.X, d.Pointer.Y);
    }

    // ------------------------------------------------------------------ Texte rechts neben dem Fenster

    /// <summary>Was rechts steht: Kapitel (einfach/präzise/robust), Überschrift, ein Satz, eine Angabe zum Tempo.</summary>
    private sealed record Caption(int Chapter, string Head, string Text, string Note);

    private static Caption CaptionAt(double ms, Demo d)
    {
        const string speed = "ECHTZEIT  ·  TEMPO „SCHNELL“  ·  0,65 s JE FELD";
        if (ms < T.Write)
            return new(0, "Eine Regel:\nDer Taster nimmt,\nwas leuchtet.", "Halten – die Auswahl läuft im Takt.\nLoslassen nimmt.", speed);
        if (ms < T.Morse)
            return new(0, "Drei Tastaturen.\nEin Text.", "", speed);
        if (ms < T.Precise)
            return new(0, "Drei Tastaturen.\nEin Text.", "", "ECHTZEIT  ·  MORSE-TEMPO „SCHNELL“");
        if (ms < d.At("late"))
            return new(1, "Klicken:\nEine Linie läuft.\nDrücken hält sie an.", "Erst von links nach rechts,\ndann von oben nach unten.", "ECHTZEIT  ·  EINMAL QUER IN 4,5 s");
        if (ms < d.At("second"))
            return new(1, "Zu spät gedrückt?\nWeiter halten.", "Feineinstellung: Die Linie läuft langsam zurück. Loslassen – sie steht.", "ECHTZEIT  ·  ZURÜCK MIT EINEM VIERTEL DES TEMPOS");
        if (ms < T.Robust)
            return new(1, "Die zweite Linie –\nund das Ziel steht.", "Der Ziel-Magnet rahmt ein,\nwas getroffen wird.", "ECHTZEIT  ·  EINMAL QUER IN 4,5 s");
        return new(2, "Ein unruhiger Druck\nzählt genau einmal.", "Prellen, Wackler, Nachdrücken –\nMouse Scan filtert das heraus.", "ECHTZEIT  ·  ALLE FILTERZEITEN EINSTELLBAR");
    }

    private static void DrawCaptions(Canvas c, double ms, Demo d, Layout lay)
    {
        if (ms >= T.End) { DrawEnd(c, ms); return; }
        var cap = CaptionAt(ms, d);
        Put(c, ChipStrip(ColW, 66, 23, cap.Chapter, -1), ColX, 52);
        var head = new TextBlock
        {
            Text = cap.Head, FontFamily = Head, FontSize = 61, FontWeight = FontWeights.SemiBold, Foreground = Ink, Width = ColW,
            TextWrapping = TextWrapping.Wrap, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, LineHeight = 66,
        };
        head.Measure(new Size(ColW, double.PositiveInfinity));
        Put(c, head, ColX, 146);
        double y = 146 + head.DesiredSize.Height + 20;
        if (cap.Text.Length > 0)
        {
            var text = new TextBlock
            {
                Text = cap.Text, FontFamily = Body, FontSize = 30, Foreground = InkDim, Width = ColW,
                TextWrapping = TextWrapping.Wrap, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, LineHeight = 40,
            };
            text.Measure(new Size(ColW, double.PositiveInfinity));
            Put(c, text, ColX, y);
            y += text.DesiredSize.Height;
        }
        else
        {
            DrawKeyboardList(c, ms, d, y);
            Put(c, Spaced("TASTATUR: IN DEN EINSTELLUNGEN GEWÄHLT", Mono, 17, InkFaint, 1.2), ColX, lay.DockTop - 72);
        }
        if (ms >= T.Scope) DrawScope(c, ms, d, y + 26);
        Put(c, Spaced(cap.Note, Mono, 17, InkDim, 1.2), ColX, lay.DockTop - 44);
    }

    /// <summary>Die drei Tastaturen als Liste – die gerade benutzte mit einem Satz dazu.</summary>
    private static void DrawKeyboardList(Canvas c, double ms, Demo d, double y)
    {
        int active = ms < T.Qwertz ? 0 : ms < T.Morse ? 1 : 2;
        string[] names = { "Wortampel", "QWERTZ", "Morse" };
        string detail = active switch
        {
            0 => ms < d.At("letter-b") + Beat ? "Farbe, dann Taste, dann Buchstabe." : "Wortvorschlag: ein Druck, ein ganzes Wort.",
            1 => ms < d.At("letter-g") + Beat ? "Reihe, dann Taste – wie gewohnt." : "Auch hier spart der Vorschlag das Tippen.",
            _ => "Kurz ist ein Punkt, lang ein Strich.",
        };
        for (int i = 0; i < names.Length; i++)
        {
            bool on = i == active;
            var badge = new Grid { Width = 32, Height = 32 };
            badge.Children.Add(new Ellipse { Fill = on ? Ink : null, Stroke = on ? Ink : InkFaint, StrokeThickness = 2 });
            badge.Children.Add(new TextBlock { Text = (i + 1).ToString(), FontFamily = Mono, FontSize = 19, FontWeight = FontWeights.Bold, Foreground = on ? White : InkFaint, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            Put(c, badge, ColX, y + 5);
            Put(c, Txt(names[i], Head, 37, on ? Ink : InkFaint, on ? FontWeights.SemiBold : FontWeights.Normal), ColX + 48, y);
            y += 46;
            if (!on) continue;
            Put(c, Txt(detail, Body, 27, InkDim, FontWeights.Normal), ColX + 48, y - 2);
            y += 42;
        }
    }

    // ------------------------------------------------------------------ robust: die Aufzeichnung des unruhigen Drucks

    /// <summary>
    /// Die Sekunde des unruhigen Drucks, vergrößert: oben, was der Kontakt geliefert hat, unten, was der echte
    /// <see cref="SwitchFilter"/> daraus gezählt hat. Die Grenzen daneben sind die eingestellten Filterzeiten.
    /// </summary>
    private static void DrawScope(Canvas c, double ms, Demo d, double top)
    {
        double s = d.At("shaky");
        if (s == double.MaxValue) return;
        const double from = -70, span = 1000, padX = 26;
        double w = ColW, h = 322, plotW = w - 2 * padX, scale = plotW / span;
        var card = new Canvas { Width = w, Height = h };
        Put(c, new Border { Width = w, Height = h, CornerRadius = new CornerRadius(16), Background = Paper, BorderBrush = PaperLine, BorderThickness = new Thickness(1.5) }, ColX, top);
        Put(c, card, ColX, top);

        double X(double at) => padX + (at - from) * scale;
        Polyline Trace(IEnumerable<(double At, bool Down)> edges, double baseY, double amp)
        {
            var line = new Polyline { Stroke = Ink, StrokeThickness = 3, StrokeLineJoin = PenLineJoin.Miter };
            bool level = false;
            line.Points.Add(new Point(X(from), baseY));
            foreach (var (at, down) in edges)
            {
                double rel = at - s;
                if (rel < from || rel > from + span) continue;
                line.Points.Add(new Point(X(rel), baseY - (level ? amp : 0)));
                level = down;
                line.Points.Add(new Point(X(rel), baseY - (level ? amp : 0)));
            }
            line.Points.Add(new Point(X(from + span), baseY - (level ? amp : 0)));
            return line;
        }

        // Kopf: was das ist, und der Maßstab
        Put(card, Spaced("DER DRUCK VON EBEN, VERGRÖSSERT", Mono, 15, InkDim, 1), padX, 15);
        double unit = 100 * scale, ux = w - padX - unit;
        Put(card, new Rectangle { Width = unit, Height = 2, Fill = InkDim }, ux, 30);
        Put(card, new Rectangle { Width = 2, Height = 10, Fill = InkDim }, ux, 22);
        Put(card, new Rectangle { Width = 2, Height = 10, Fill = InkDim }, ux + unit - 2, 22);
        var unitText = Txt("0,1 s", Mono, 15, InkDim, FontWeights.SemiBold);
        unitText.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Put(card, unitText, ux - unitText.DesiredSize.Width - 10, 15);

        Put(card, Txt("Der Kontakt", Body, 20, InkDim, FontWeights.SemiBold), padX, 44);
        Put(card, Trace(d.Raw, 116, 40), 0, 0);
        Put(card, Txt("Mouse Scan zählt", Body, 20, InkDim, FontWeights.SemiBold), padX, 150);
        var counted = d.Counted.Where(e => e.At >= s - 5 && e.At <= s + span).ToList();
        if (counted.Count >= 2)
        {
            double a = X(counted[0].At - s), b = X(counted[^1].At - s);
            Put(card, new Border { Width = b - a, Height = 40, Background = Yellow, BorderBrush = Ink, BorderThickness = new Thickness(3), CornerRadius = new CornerRadius(8),
                Child = Txt("ein Druck", Body, 23, Ink, FontWeights.SemiBold, center: true) }, a, 178);
        }

        // Drei Stellen, im Takt nacheinander benannt
        var timing = d.S.Timing;
        (double At, string Name, int Limit)[] notes =
        {
            (21, "Prellen", timing.DebounceMs),
            (352, "Wackler beim Halten", timing.ReleaseDebounceMs),
            (790, "Nachdrücken", timing.IgnoreRepeatMs),
        };
        int shown = (int)Math.Floor((ms - T.Scope) / Beat);
        for (int i = 0; i < notes.Length && i < shown; i++)
        {
            Put(card, Badge((i + 1).ToString(), 24), X(notes[i].At) - 12, 122);
            double ly = 234 + i * 28;
            Put(card, Badge((i + 1).ToString(), 22), padX, ly + 2);
            Put(card, Txt(notes[i].Name, Body, 21, Ink, FontWeights.SemiBold), padX + 34, ly - 2);
            var limit = Txt($"gefiltert bis {notes[i].Limit} ms", Mono, 17, InkDim, FontWeights.Normal);
            limit.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Put(card, limit, w - padX - limit.DesiredSize.Width, ly + 2);
        }
    }

    private static Grid Badge(string text, double size)
    {
        var g = new Grid { Width = size, Height = size };
        g.Children.Add(new Ellipse { Fill = Ink });
        g.Children.Add(new TextBlock { Text = text, FontFamily = Mono, FontSize = size * 0.62, FontWeight = FontWeights.Bold, Foreground = White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        return g;
    }

    // ------------------------------------------------------------------ Schluss

    private static void DrawEnd(Canvas c, double ms)
    {
        Put(c, AppIcon(112), ColX, 66);
        Put(c, Txt("Mouse Scan", Head, 112, Ink, FontWeights.SemiBold), ColX - 5, 200);
        var claim = new TextBlock
        {
            Text = "Ein Taster.\nDer ganze Computer.", FontFamily = Head, FontSize = 54, FontWeight = FontWeights.Normal, Foreground = Ink,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight, LineHeight = 62,
        };
        Put(c, claim, ColX, 344);
        double from = T.End + 2 * Beat;
        if (ms < from) return;
        double step = (ms - from) / Beat;
        Put(c, ChipStrip(ColW, 80, 23, ChipAt(ms, from), step - Math.Floor(step)), ColX, 504);
        Put(c, Txt("Für Windows und macOS.", Body, 30, InkDim, FontWeights.Normal), ColX, 614);
        Put(c, Txt("github.com/lonbirdfriend/Mousescan", Mono, 27, Ink, FontWeights.SemiBold), ColX, 666);
    }

    /// <summary>Das Programmsymbol (wie build/make-icon.ps1): Ampel und Scanlinien.</summary>
    private static Canvas AppIcon(double s)
    {
        var icon = new Canvas { Width = s, Height = s };
        icon.Children.Add(new Border { Width = s, Height = s, CornerRadius = new CornerRadius(s * 0.2), Background = B("#FF16181C") });
        string[] colors = { "#FF2E9E44", "#FFF2C200", "#FFD63A2F" };
        for (int i = 0; i < 3; i++)
            Put(icon, new Ellipse { Width = s * 0.22, Height = s * 0.22, Fill = B(colors[i]) }, s * 0.12, s * 0.12 + i * s * 0.27);
        double lx = s * 0.68, ly = s * 0.58;
        icon.Children.Add(new Line { X1 = lx, Y1 = s * 0.1, X2 = lx, Y2 = s * 0.9, Stroke = Yellow, StrokeThickness = s * 0.06 });
        icon.Children.Add(new Line { X1 = s * 0.42, Y1 = ly, X2 = s * 0.92, Y2 = ly, Stroke = Yellow, StrokeThickness = s * 0.06 });
        Put(icon, new Ellipse { Width = s * 0.26, Height = s * 0.26, Stroke = White, StrokeThickness = s * 0.035 }, lx - s * 0.13, ly - s * 0.13);
        return icon;
    }

    // ================================================================== Die Spur des Tasters (unter dem Bildschirm)

    /// <summary>
    /// Wie ein Papierstreifen: rechts steht „jetzt“, alles Ältere wandert nach links. Balken = der Taster ist gedrückt,
    /// kleine Punkte darüber = die Markierung ist gesprungen, Striche unten = die Schläge (alle 0,65 s).
    /// </summary>
    private static void DrawLane(Canvas c, double ms, Demo d)
    {
        const double x0 = 178, now = 1716, speed = 0.235;       // Bildpunkte je ms
        double top = ScreenH;
        Put(c, new Rectangle { Width = Wd, Height = LaneH, Fill = LaneBg }, 0, top);
        Put(c, new Rectangle { Width = Wd, Height = 2, Fill = LaneLine }, 0, top);
        Put(c, Spaced("TASTER", Mono, 19, InkDim, 3), 40, top + 19);

        var tape = new Canvas { Width = now - x0, Height = LaneH, ClipToBounds = true };
        Put(c, tape, x0, top);
        double X(double at) => now - x0 - (ms - at) * speed;
        double oldest = ms - (now - x0) / speed;

        // Schläge
        for (double beat = Math.Ceiling(Math.Max(0, oldest) / Beat); beat * Beat <= ms; beat++)
        {
            bool bar = (int)beat % 4 == 0;
            Put(tape, new Rectangle { Width = 2, Height = bar ? 14 : 7, Fill = bar ? InkDim : InkFaint }, X(beat * Beat) - 1, LaneH - (bar ? 14 : 7));
        }
        // Schritte der Markierung
        foreach (double at in d.Steps)
            if (at >= oldest && at <= ms) Put(tape, new Ellipse { Width = 7, Height = 7, Fill = InkDim }, X(at) - 3.5, 9);
        // Drücke
        for (int i = 0; i < d.Raw.Count; i++)
        {
            var (at, down) = d.Raw[i];
            if (!down || at > ms) continue;
            double end = i + 1 < d.Raw.Count && d.Raw[i + 1].At <= ms ? d.Raw[i + 1].At : ms;
            if (end < oldest) continue;
            double a = X(at), b = X(end);
            Put(tape, new Rectangle { Width = Math.Max(2.5, b - a), Height = 18, RadiusX = Math.Min(4, (b - a) / 2), RadiusY = 4, Fill = Ink }, a, 23);
        }

        Put(c, new Rectangle { Width = 2, Height = LaneH - 12, Fill = Ink }, now, top + 6);
        // Der Taster selbst
        bool pressed = d.RawDown;
        double size = pressed ? 34 : 40;
        Put(c, new Ellipse { Width = 46, Height = 46, Fill = Ink }, now + 40, top + 7);
        Put(c, new Ellipse { Width = size, Height = size, Fill = pressed ? Yellow : YellowDeep, Opacity = pressed ? 1 : 0.55 }, now + 63 - size / 2, top + 30 - size / 2);
    }

    // ================================================================== Bausteine

    private static TextBlock Txt(string s, FontFamily font, double size, Brush fg, FontWeight weight, bool center = false) => new()
    {
        Text = s, FontFamily = font, FontSize = size, Foreground = fg, FontWeight = weight,
        HorizontalAlignment = center ? HorizontalAlignment.Center : HorizontalAlignment.Left,
        VerticalAlignment = center ? VerticalAlignment.Center : VerticalAlignment.Top,
    };

    /// <summary>Gesperrte Schrift (WPF kennt keinen Buchstabenabstand): jedes Zeichen einzeln.</summary>
    private static StackPanel Spaced(string s, FontFamily font, double size, Brush fg, double tracking)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (char ch in s)
            row.Children.Add(new TextBlock
            {
                Text = ch == ' ' ? "\u00A0" : ch.ToString(), FontFamily = font, FontSize = size, Foreground = fg,
                FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, tracking, 0),
            });
        return row;
    }

    private static void Put(Canvas c, UIElement e, double x, double y)
    {
        Canvas.SetLeft(e, x);
        Canvas.SetTop(e, y);
        c.Children.Add(e);
    }

    private static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;
}
