using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MouseScan.App.Views;
using MouseScan.Core;
using MouseScan.Core.Keyboard;
using MouseScan.Core.Mouse;
using MouseScan.Core.Prediction;
using MouseScan.Core.Scanning;
using MouseScan.Core.Settings;

namespace MouseScan.App.Services;

/// <summary>
/// Erzeugt Bilder aller wichtigen Ansichten mit Beispieldaten: <c>MouseScan.exe --screenshots &lt;Ordner&gt;</c>.
/// Für Dokumentation und visuelle Prüfung – ohne echten Bildschirm, ohne private Fensterinhalte.
/// </summary>
internal static class Screenshots
{
    public static void Generate(string dir)
    {
        Directory.CreateDirectory(dir);
        foreach (var theme in new[] { ThemeKind.Dark, ThemeKind.Light })
        {
            string suffix = theme == ThemeKind.Dark ? "" : "-hell";
            var s = Demo(theme);

            // Wortampel: gehalten – die Farbzeilen laufen (Gelb markiert)
            var (app, kb) = Controllers(s);
            app.SetMode(AppMode.Keyboard);
            kb.SetContext("Hallo, wie ge");
            kb.OnDown(Ms(0));
            for (int t = 0; t <= 3000; t += 20) app.Tick(Ms(t));
            Dock(app, s, Ms(3000), $"wortampel-zeilen{suffix}.png", "Hallo, wie ge", keyboard: true, dir);

            // Wortvorschläge: gehalten bis „Wörter“, losgelassen – die Vorschläge laufen von selbst
            (app, kb) = Controllers(s);
            app.SetMode(AppMode.Keyboard);
            kb.SetContext("Hallo, wie ge");
            kb.OnDown(Ms(0));
            for (int t = 0; t <= 1000; t += 20) app.Tick(Ms(t));
            kb.OnUp(Ms(1000));
            for (int t = 1000; t <= 1600; t += 20) app.Tick(Ms(t));
            Dock(app, s, Ms(1600), $"wortampel-woerter{suffix}.png", "Hallo, wie ge", keyboard: true, dir);

            // Buchstabenebene: Rot → „tuv“ gedrückt → „u“
            (app, kb) = Controllers(s);
            app.SetMode(AppMode.Keyboard);
            kb.OnDown(Ms(0));
            double t2 = 0;
            for (; t2 <= 4000; t2 += 20) app.Tick(Ms(t2));            // Rot
            kb.OnUp(Ms(t2));
            for (double e = t2 + 1900; t2 <= e; t2 += 20) app.Tick(Ms(t2));   // „tuv“
            kb.OnDown(Ms(t2));
            for (double e = t2 + 1900; t2 <= e; t2 += 20) app.Tick(Ms(t2));   // „u“
            Dock(app, s, Ms(t2), $"wortampel-buchstaben{suffix}.png", "Hallo, wie geht", keyboard: true, dir);

            // Feld 0 (Befehle): kurz getippt
            (app, kb) = Controllers(s);
            app.SetMode(AppMode.Keyboard);
            kb.OnDown(Ms(0)); kb.OnUp(Ms(200));
            for (int t = 200; t <= 2100; t += 20) app.Tick(Ms(t));
            Dock(app, s, Ms(2100), $"wortampel-befehle{suffix}.png", "Hallo, wie geht", keyboard: true, dir);

            // QWERTZ: gehalten – die Reihen laufen; dann eine Reihe gewählt, die Tasten laufen
            var sq = Demo(theme);
            sq.Keyboard.Kind = KeyboardKind.Qwertz;
            (app, kb) = Controllers(sq);
            app.SetMode(AppMode.Keyboard);
            kb.SetContext("Hallo, wie ge");
            kb.OnDown(Ms(0));
            for (int t = 0; t <= 3000; t += 20) app.Tick(Ms(t));
            Dock(app, sq, Ms(3000), $"qwertz-reihen{suffix}.png", "Hallo, wie ge", keyboard: true, dir);
            kb.OnUp(Ms(3000));
            for (int t = 3000; t <= 6500; t += 20) app.Tick(Ms(t));
            Dock(app, sq, Ms(6500), $"qwertz-tasten{suffix}.png", "Hallo, wie ge", keyboard: true, dir);

            // QWERTZ: Sonderzeichen-Ebene, die Reihen laufen
            (app, kb) = Controllers(sq);
            app.SetMode(AppMode.Keyboard);
            kb.SetContext("Hallo, wie ge");
            kb.RootItems().First(i => i.Tag is RowTag { Row: 4 }).Children!().First(i => i.Label == "#+=").Execute!();
            kb.OnDown(Ms(0));
            for (int t = 0; t <= 4000; t += 20) app.Tick(Ms(t));
            Dock(app, sq, Ms(4000), $"qwertz-zeichen{suffix}.png", "Hallo, wie ge", keyboard: true, dir);

            // Morse: „·−“ eingegeben, gerade wird noch ein Punkt gedrückt (→ L wäre ·−··, hier ·−· = R)
            var sm = Demo(theme);
            sm.Keyboard.Kind = KeyboardKind.Morse;
            (app, kb) = Controllers(sm);
            app.SetMode(AppMode.Keyboard);
            kb.SetContext("Hallo, wie ge");
            double tm = 0;
            void Press(double ms) { kb.OnDown(Ms(tm)); for (double e = tm + ms; tm <= e; tm += 20) app.Tick(Ms(tm)); kb.OnUp(Ms(tm)); tm += 100; app.Tick(Ms(tm)); }
            Press(150); Press(700);
            Dock(app, sm, Ms(tm), $"morse{suffix}.png", "Hallo, wie ge", keyboard: true, dir);
            Press(150);
            for (double e = tm + 600; tm <= e; tm += 20) app.Tick(Ms(tm));    // Pause: „r“ wird geschrieben
            Dock(app, sm, Ms(tm), $"morse-geschrieben{suffix}.png", "Hallo, wie ger", keyboard: true, dir);
            // lange gehalten: die Befehle laufen
            kb.OnDown(Ms(tm));
            for (double e = tm + 2600; tm <= e; tm += 20) app.Tick(Ms(tm));
            Dock(app, sm, Ms(tm), $"morse-befehle{suffix}.png", "Hallo, wie ger", keyboard: true, dir);

            // Morse: „hetllo“ – das „a“ (·−) ist in „e t“ zerfallen; nach der Wortpause wird korrigiert
            (app, kb) = Controllers(sm);
            app.SetMode(AppMode.Keyboard);
            kb.SetContext("");
            tm = 0;
            foreach (var code in new[] { "....", ".", "-", ".-..", ".-..", "---" })
            {
                foreach (char c in code) Press(c == '.' ? 150 : 700);
                for (double e = tm + 1300; tm <= e; tm += 20) app.Tick(Ms(tm));
            }
            for (double e = tm + 2600; tm <= e; tm += 20) app.Tick(Ms(tm));
            Dock(app, sm, Ms(tm), $"morse-korrektur{suffix}.png", "Hallo ", keyboard: true, dir);

            // Klick-Modus: Ruhezustand und gehaltenes Menü
            (app, _) = Controllers(s);
            Dock(app, s, Ms(0), $"klicken-ruhe{suffix}.png", "", keyboard: false, dir);
            app.Desktop.OnDown(Ms(0));
            for (int t = 0; t <= 2000; t += 20) app.Tick(Ms(t));
            Dock(app, s, Ms(2000), $"klicken-menue{suffix}.png", "", keyboard: false, dir);

            // Scroll-Modus: Ruhezustand
            (app, _) = Controllers(s);
            app.Desktop.OnDown(Ms(0));
            for (int t = 0; t <= 1000; t += 20) app.Tick(Ms(t));
            app.Desktop.OnUp(Ms(1000));
            Dock(app, s, Ms(1100), $"scrollen{suffix}.png", "", keyboard: false, dir);

            // Linien-Scan
            (app, _) = Controllers(s);
            app.Desktop.OnDown(Ms(0)); app.Desktop.OnUp(Ms(200));
            for (int t = 200; t <= 2000; t += 20) app.Tick(Ms(t));
            Dock(app, s, Ms(2000), $"klicken-linie{suffix}.png", "", keyboard: false, dir);

            // Beide Linien angehalten: das Ziel steht, der Taster ist frei
            app.Desktop.OnDown(Ms(2000)); app.Desktop.OnUp(Ms(2100));
            for (int t = 2100; t <= 4000; t += 20) app.Tick(Ms(t));
            app.Desktop.OnDown(Ms(4000)); app.Desktop.OnUp(Ms(4100));
            for (int t = 4100; t <= 5000; t += 20) app.Tick(Ms(t));
            Dock(app, s, Ms(5000), $"klick-ziel{suffix}.png", "", keyboard: false, dir);

            // Klick-Auswahl: am Ziel gedrückt gehalten – „Rechtsklick“ leuchtet
            app.Desktop.OnDown(Ms(5000));
            for (int t = 5000; t <= 7000; t += 20) app.Tick(Ms(t));
            Dock(app, s, Ms(7000), $"klick-auswahl{suffix}.png", "", keyboard: false, dir);

            if (theme == ThemeKind.Dark)
            {
                var hub = new SwitchInputHub(s, Application.Current.Dispatcher);
                // Mit dem Taster geöffnet: Übersicht · Tempo eines Bereichs (mit Vorschau) · ein Menü anpassen
                FirstRunWindow Setup(params string[] path)
                {
                    var w = new FirstRunWindow(s.Clone(), hub, null, switchKnown: true, () => TimeSpan.FromSeconds(5), _ => { }, () => { });
                    foreach (var id in path)
                        w.Wizard.Choose(w.Wizard.Options.ToList().FindIndex(o => o.Id == id), TimeSpan.Zero);
                    w.Wizard.Tick(TimeSpan.FromSeconds(5));
                    return w;
                }
                // Die Einführung beim ersten Start: jede Seite mit ihrem bewegten Bild (fester Zeitpunkt)
                FirstRunWindow Tour(double sceneMs, params string[] path)
                {
                    var w = new FirstRunWindow(s.Clone(), hub, null, switchKnown: false, () => TimeSpan.FromSeconds(1), _ => { }, () => { });
                    w.Wizard.OnLearned(SwitchSourceKind.Keyboard, 0x7C, "F13", TimeSpan.Zero);
                    w.Wizard.OnLearned(SwitchSourceKind.Keyboard, 0x7C, "F13", TimeSpan.Zero);
                    foreach (var id in path)
                        w.Wizard.Choose(w.Wizard.Options.ToList().FindIndex(o => o.Id == id), TimeSpan.Zero);
                    w.Wizard.Tick(TimeSpan.FromSeconds(1));
                    w.FreezeScene(sceneMs);
                    return w;
                }
                var welcome = new FirstRunWindow(s.Clone(), hub, null, switchKnown: false, () => TimeSpan.Zero, _ => { }, () => { });
                welcome.FreezeScene(700);
                Save(welcome, 960, 800, Path.Combine(dir, "einfuehrung-1-willkommen.png"));
                Save(Tour(2600), 960, 800, Path.Combine(dir, "einfuehrung-2-regel.png"));
                Save(Tour(3500, "next", "slow", "hold"), 960, 800, Path.Combine(dir, "einfuehrung-3-klicken.png"));
                Save(Tour(2300, "next", "slow", "hold", "after"), 960, 800, Path.Combine(dir, "einfuehrung-4-scrollen.png"));
                Save(Tour(9000, "next", "slow", "hold", "after", "next"), 960, 800, Path.Combine(dir, "einfuehrung-5-schreiben.png"));
                Save(Tour(0, "next", "slow", "hold", "after", "next", "try"), 960, 800, Path.Combine(dir, "einfuehrung-5b-ausprobieren.png"));
                Save(Tour(3300, "next", "slow", "hold", "after", "next", "Wortampel"), 960, 800, Path.Combine(dir, "einfuehrung-6-woerter.png"));
                Save(Tour(4000, "next", "slow", "hold", "after", "next", "Wortampel", "words-on"), 960, 800, Path.Combine(dir, "einfuehrung-7-ausblenden.png"));

                Save(Setup(), 960, 800, Path.Combine(dir, "einrichtung-uebersicht.png"));
                Save(Setup("tempo", "menu"), 960, 800, Path.Combine(dir, "einrichtung-tempo.png"));
                Save(Setup("menus", "main"), 960, 800, Path.Combine(dir, "einrichtung-menue.png"));
                var sw = new SettingsWindow(s.Clone(), LayoutStore.LoadAll(null), hub, _ => { });
                Save(sw, 820, 720, Path.Combine(dir, "einstellungen.png"));
                var withDevices = s.Clone();
                withDevices.Controllers.Bindings.AddRange(new[]
                {
                    new MouseScan.Core.Input.InputBinding { Signal = "joy:1:b2", Name = "Fußschalter", Role = MouseScan.Core.Input.InputRole.Pause },
                    new MouseScan.Core.Input.InputBinding { Signal = "ext:druck", Name = "Leicht blasen", Role = MouseScan.Core.Input.InputRole.Next, Threshold = 0.3 },
                    new MouseScan.Core.Input.InputBinding { Signal = "ext:druck", Name = "Fest blasen", Role = MouseScan.Core.Input.InputRole.Switch, Threshold = 0.8 },
                });
                foreach (var (tab, name) in new[] { (1, "tempo"), (3, "geraete"), (4, "klicken"), (5, "menues") })
                {
                    sw = new SettingsWindow((tab == 3 ? withDevices : s).Clone(), LayoutStore.LoadAll(null), hub, _ => { });
                    ((System.Windows.Controls.DockPanel)sw.Content).Children.OfType<System.Windows.Controls.TabControl>().First().SelectedIndex = tab;
                    Save(sw, 820, 900, Path.Combine(dir, $"einstellungen-{name}.png"));
                }
            }
        }
    }

    private static AppSettings Demo(ThemeKind theme)
    {
        var s = new AppSettings();
        s.General.Theme = theme;
        s.Feedback.Sounds = false;
        s.Timing.ReactionGraceMs = 0;
        return s;
    }

    private static (AppController app, KeyboardController kb) Controllers(AppSettings s)
    {
        var p = new WordPredictor();
        p.LoadBuiltIn();
        var all = LayoutStore.LoadAll(null);
        var kb = new KeyboardController(s, LayoutStore.For(all, s.Keyboard), p) { Layers = all };
        var app = new AppController(kb, new DesktopController(s), s);
        return (app, kb);
    }

    private static TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(ms);

    /// <summary>
    /// Vorschau einer eigenen Tastatur: <c>MouseScan.exe --keyboard-preview datei.json ordner</c>. Schreibt die Prüfung
    /// (pruefung.txt) und Bilder der Leiste: Ruhe, Reihen laufen, Tasten einer Reihe, eine geöffnete Gruppe.
    /// </summary>
    public static void KeyboardPreview(string file, string dir)
    {
        Directory.CreateDirectory(dir);
        var (layout, problems) = LayoutStore.LoadFile(Path.GetFullPath(file));
        File.WriteAllLines(Path.Combine(dir, "pruefung.txt"),
            problems.Count == 0 ? new[] { "Keine Fehler gefunden." } : problems.Select(p => p.ToString()));
        if (layout == null || problems.Any(p => p.Error)) return;

        var s = Demo(ThemeKind.Dark);
        s.Timing.Style = InteractionStyle.Tap;
        var p = new WordPredictor();
        p.LoadBuiltIn();
        var all = LayoutStore.LoadAll(null);
        all.Add(layout);
        var kb = new KeyboardController(s, layout, p) { Layers = all };
        var app = new AppController(kb, new DesktopController(s), s);
        app.SetMode(AppMode.Keyboard);
        var t = Ms(1000);
        Dock(app, s, t, "1-ruhe.png", "", keyboard: true, dir);

        int rowsFrom = kb.WordsShown ? 2 : 1;
        int groupRow = layout.Rows.FindIndex(r => r.Keys.Any(k => k.IsGroup));
        int row = Math.Max(0, groupRow);
        void Goto(int index)
        {
            kb.Tick(t);
            for (int i = 0; i < 40 && kb.Nav.Current?.Highlight != index; i++) { t += Ms(5); kb.Nav.Advance(t); }
        }
        void Press() { kb.OnDown(t); t += Ms(60); kb.OnUp(t); t += Ms(5); kb.Tick(t); }

        kb.OnDown(t); t += Ms(60); kb.OnUp(t);
        Goto(rowsFrom + row);
        Dock(app, s, t, "2-reihen.png", "", keyboard: true, dir);
        Press();
        int key = groupRow >= 0 ? layout.Rows[row].Keys.FindIndex(k => k.IsGroup) : Math.Min(1, layout.Rows[row].Keys.Count - 1);
        Goto(key);
        Dock(app, s, t, "3-tasten.png", "", keyboard: true, dir);
        if (groupRow >= 0)
        {
            Press();
            Goto(Math.Min(1, (kb.Nav.Current?.Items.Count ?? 2) - 2));
            Dock(app, s, t, "4-gruppe.png", "", keyboard: true, dir);
        }
    }

    private static void Dock(AppController app, AppSettings s, TimeSpan now, string file, string preview, bool keyboard, string dir)
    {
        var w = new DockWindow { Left = -10000, Top = -10000, Width = 1600, Height = keyboard ? 430 : 136, ShowActivated = false };
        w.ApplyTheme(Theme.For(s));
        w.Show();
        var st = new DockState { Mode = app.Mode, Paused = false, SwitchDown = false, Now = now, Preview = preview, AutoResumeMinutes = 15 };
        w.UpdateLayout();
        w.Render(app, st, s);
        w.Tick(app, st);
        Save(w, 1600, keyboard ? 430 : 136, Path.Combine(dir, file), alreadyShown: true);
    }

    private static void Save(Window w, double width, double height, string file, bool alreadyShown = false)
    {
        if (!alreadyShown)
        {
            w.Left = -10000; w.Top = -10000; w.ShowActivated = false;
            w.Width = width;
            if (height > 0) w.Height = height;
            w.Show();
        }
        w.UpdateLayout();
        var el = (FrameworkElement)w.Content;
        el.UpdateLayout();
        double h = el.ActualHeight > 0 ? el.ActualHeight : height;
        var rtb = new RenderTargetBitmap((int)Math.Ceiling(el.ActualWidth), (int)Math.Ceiling(h), 96, 96, PixelFormats.Pbgra32);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(w.Background ?? Brushes.White, null, new Rect(0, 0, el.ActualWidth, h));
            dc.DrawRectangle(new VisualBrush(el), null, new Rect(0, 0, el.ActualWidth, h));
        }
        rtb.Render(dv);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(file);
        enc.Save(fs);
        w.Close();
    }
}
