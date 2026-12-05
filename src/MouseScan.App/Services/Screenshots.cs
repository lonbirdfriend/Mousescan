using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MouseScan.App.Views;
using MouseScan.Core;
using MouseScan.Core.Keyboard;
using MouseScan.Core.Mouse;
using MouseScan.Core.Prediction;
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
                var fr = new FirstRunWindow(s.Clone(), hub, null, switchKnown: false, () => TimeSpan.Zero, _ => { }, () => { });
                Save(fr, 960, 700, Path.Combine(dir, "einrichtung-taster.png"));
                // Mit dem Taster geöffnet: Übersicht · Tempo eines Bereichs (mit Vorschau) · ein Menü anpassen
                FirstRunWindow Setup(params string[] path)
                {
                    var w = new FirstRunWindow(s.Clone(), hub, null, switchKnown: true, () => TimeSpan.FromSeconds(5), _ => { }, () => { });
                    foreach (var id in path)
                        w.Wizard.Choose(w.Wizard.Options.ToList().FindIndex(o => o.Id == id), TimeSpan.Zero);
                    w.Wizard.Tick(TimeSpan.FromSeconds(5));
                    return w;
                }
                Save(Setup(), 960, 700, Path.Combine(dir, "einrichtung-uebersicht.png"));
                Save(Setup("tempo", "menu"), 960, 700, Path.Combine(dir, "einrichtung-tempo.png"));
                Save(Setup("menus", "main"), 960, 700, Path.Combine(dir, "einrichtung-menue.png"));
                var sw = new SettingsWindow(s.Clone(), LayoutStore.LoadAll(null), hub, _ => { });
                Save(sw, 820, 720, Path.Combine(dir, "einstellungen.png"));
                foreach (var (tab, name) in new[] { (1, "tempo"), (3, "klicken"), (4, "menues") })
                {
                    sw = new SettingsWindow(s.Clone(), LayoutStore.LoadAll(null), hub, _ => { });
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
        var kb = new KeyboardController(s, LayoutStore.Pick(LayoutStore.LoadAll(null), s.Keyboard.LayoutId), p);
        var app = new AppController(kb, new DesktopController(s), s);
        return (app, kb);
    }

    private static TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(ms);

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
