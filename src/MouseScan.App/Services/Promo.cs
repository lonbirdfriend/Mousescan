using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using MouseScan.App.Views;
using MouseScan.Core.Settings;

namespace MouseScan.App.Services;

/// <summary>
/// Das 30-Sekunden-Vorstellungsvideo für die GitHub-Seite: <c>MouseScan.exe --promo &lt;datei.mp4&gt;</c>.
/// Jedes Bild wird mit WPF gezeichnet – aus den echten Ansichten (Leiste, Tastaturen, Einrichtung) und den bewegten
/// Bildern der Einführung – und direkt an ffmpeg (muss im PATH liegen) übergeben.
/// </summary>
internal static class Promo
{
    private const int Wd = 1280, Ht = 720, Fps = 30;
    private const double Total = 30;

    private static readonly SolidColorBrush Yellow = Ui.Highlight, White = Brushes.White, Dim = Ui.Brush("#FFB6C2D9");

    /// <summary>Ein Abschnitt: Zeitraum, Überschrift und was darunter gezeigt wird.</summary>
    private sealed record Part(double From, double To, string Kicker, string Title, Func<double, UIElement?> Body);

    public static void Render(string outFile)
    {
        string imgDir = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(outFile))!, "promo-bilder");
        Screenshots.Generate(imgDir);
        BitmapImage Img(string name)
        {
            var b = new BitmapImage();
            b.BeginInit();
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.UriSource = new Uri(System.IO.Path.Combine(imgDir, name));
            b.EndInit();
            b.Freeze();
            return b;
        }

        var rule = new RuleScene();
        var click = new ClickScene(before: false);
        var scroll = new ScrollScene();
        var words = new WordsScene(on: true);
        var keyboards = new[]
        {
            ("Wortampel", "Farbe → Taste → Buchstabe", Img("wortampel-buchstaben.png")),
            ("QWERTZ", "die gewohnte Tastatur – mit ⇧, ⏎ und Sonderzeichen", Img("qwertz-reihen.png")),
            ("Morse", "kurz = Punkt, lang = Strich – mit Autokorrektur", Img("morse-korrektur.png")),
        };
        var setup = new[] { Img("einfuehrung-1-willkommen.png"), Img("einfuehrung-3-klicken.png"), Img("einfuehrung-5-schreiben.png") };

        var parts = new List<Part>
        {
            new(0, 3.2, "", "", t => Title(t)),
            new(3.2, 7.2, "Die eine Regel", "Markierung läuft – drücken nimmt.", t => Stage(rule, t * 1000 + 600)),
            new(7.2, 12.6, "Klicken", "Zwei Linien – punktgenau ans Ziel.", t => Stage(click, t * 1000)),
            new(12.6, 15.8, "Scrollen · Fenster · Programme", "Alles im Menü – ein Druck genügt.", t => Stage(scroll, t * 1000 + 700)),
            new(15.8, 21.8, "Schreiben", "Drei Tastaturen zur Wahl.", t => Keyboards(keyboards, t)),
            new(21.8, 25.0, "Wortvorschläge", "Ein Druck – ein ganzes Wort.", t => Stage(words, t * 1000 + 300)),
            new(25.0, 27.6, "Einrichten", "Mit Einführung – Schritt für Schritt.", t => Setup(setup, t)),
            new(27.6, Total, "", "", t => Outro(t)),
        };

        var psi = new ProcessStartInfo("ffmpeg",
            $"-y -loglevel error -f rawvideo -pix_fmt bgra -s {Wd}x{Ht} -r {Fps} -i - " +
            $"-c:v libx264 -preset slow -crf 18 -pix_fmt yuv420p -movflags +faststart \"{outFile}\"")
        {
            RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true,
        };
        using var ff = Process.Start(psi) ?? throw new InvalidOperationException("ffmpeg nicht gefunden");
        ff.ErrorDataReceived += (_, e) => { if (e.Data != null) Log.Info("ffmpeg: " + e.Data); };
        ff.BeginErrorReadLine();
        var stdin = ff.StandardInput.BaseStream;
        var buf = new byte[Wd * Ht * 4];
        int frames = (int)(Total * Fps);
        for (int f = 0; f < frames; f++)
        {
            double t = f / (double)Fps;
            var root = Frame(t, parts);
            root.Measure(new Size(Wd, Ht));
            root.Arrange(new Rect(0, 0, Wd, Ht));
            root.UpdateLayout();
            var rtb = new RenderTargetBitmap(Wd, Ht, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(root);
            rtb.CopyPixels(buf, Wd * 4, 0);
            stdin.Write(buf, 0, buf.Length);
            if (f % 60 == 0) Log.Info($"Promo: Bild {f}/{frames}");
            // Die Szenen-Flächen werden wiederverwendet – aus diesem Bild lösen.
            root.Children.Clear();
        }
        stdin.Close();
        ff.WaitForExit();
    }

    // ------------------------------------------------------------------ Bild

    private static Canvas Frame(double t, List<Part> parts)
    {
        var root = new Canvas { Width = Wd, Height = Ht, ClipToBounds = true };
        Background(root, t);
        var part = parts.First(p => t < p.To || p == parts[^1]);
        double local = t - part.From, len = part.To - part.From;
        // Ein- und Ausblenden je Abschnitt: rein von rechts, raus nach links
        double inU = Ease(Clamp01(local / 0.45)), outU = Ease(Clamp01((local - (len - 0.3)) / 0.3));
        if (part.Kicker.Length > 0)
        {
            var kicker = Text(part.Kicker.ToUpperInvariant(), 22, Yellow, FontWeights.Bold);
            kicker.FontFamily = new FontFamily("Segoe UI");
            Place(root, kicker, 80 + (1 - inU) * 60, 54, Math.Min(inU, 1 - outU));
            var title = Text(part.Title, 50, White, FontWeights.Bold);
            Place(root, title, 80 + (1 - Ease(Clamp01((local - 0.08) / 0.45))) * 90, 86, Math.Min(inU, 1 - outU));
            var bar = new Rectangle { Height = 6, Width = 140 * Ease(Clamp01((local - 0.2) / 0.5)), Fill = Yellow, RadiusX = 3, RadiusY = 3 };
            Place(root, bar, 82, 158, 1 - outU);
        }
        if (part.Body(local) is { } body)
        {
            var host = new Border { Child = body, RenderTransform = new TranslateTransform((1 - inU) * 140 - outU * 140, 0) };
            Place(root, host, 0, 0, Math.Min(inU, 1 - outU));
        }
        // Fortschritt über das ganze Video
        Place(root, new Rectangle { Width = Wd * t / Total, Height = 5, Fill = Yellow }, 0, Ht - 5, 1);
        return root;
    }

    private static void Background(Canvas root, double t)
    {
        double a = t / Total * Math.PI;
        root.Background = new LinearGradientBrush(
            new GradientStopCollection
            {
                new(Ui.Brush("#FF070B16").Color, 0),
                new(Ui.Brush("#FF0F1E46").Color, 0.55),
                new(Ui.Brush("#FF1D3A8F").Color, 1),
            },
            new Point(0, 0), new Point(1 + 0.3 * Math.Sin(a), 1));
        // Weiche Lichtflecken, die langsam wandern
        (string c, double x, double y, double r, double sp)[] blobs =
        {
            ("#55FFD400", 1050, 120, 260, 0.35), ("#442563EB", 180, 600, 320, 0.25), ("#3316A34A", 700, 680, 220, 0.45),
        };
        foreach (var (c, x, y, r, sp) in blobs)
        {
            var col = Ui.Brush(c).Color;
            var e = new Ellipse
            {
                Width = r * 2, Height = r * 2,
                Fill = new RadialGradientBrush(col, Color.FromArgb(0, col.R, col.G, col.B)),
            };
            Place(root, e, x - r + 60 * Math.Sin(t * sp), y - r + 40 * Math.Cos(t * sp * 1.3), 1);
        }
    }

    // ------------------------------------------------------------------ Abschnitte

    private static UIElement Title(double t)
    {
        var c = new Canvas { Width = Wd, Height = Ht };
        double cx = Wd / 2.0, cy = 270;
        for (int i = 0; i < 3; i++)
        {
            double u = (t / 1.6 + i / 3.0) % 1;
            double d = 120 + u * 170;
            Place(c, new Ellipse { Width = d, Height = d, Stroke = Yellow, StrokeThickness = 3 }, cx - d / 2, cy - d / 2, 0.7 * (1 - u) * Clamp01(t / 0.4));
        }
        double pop = EaseBack(Clamp01(t / 0.6));
        var logo = new Ellipse { Width = 120, Height = 120, Fill = Yellow, Stroke = Ui.Brush("#FF0B1220"), StrokeThickness = 22, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(pop, pop) };
        Place(c, logo, cx - 60, cy - 60, 1);
        var name = Text("Mouse Scan", 96, White, FontWeights.Black);
        Center(c, name, 380 + (1 - Ease(Clamp01((t - 0.3) / 0.5))) * 40, Clamp01((t - 0.3) / 0.4));
        var sub = Text("Den ganzen Computer mit einem einzigen Taster bedienen.", 32, Dim, FontWeights.SemiBold);
        Center(c, sub, 505 + (1 - Ease(Clamp01((t - 0.9) / 0.5))) * 30, Clamp01((t - 0.9) / 0.4));
        var tags = Text("klicken  ·  scrollen  ·  schreiben", 26, Yellow, FontWeights.Bold);
        Center(c, tags, 565, Clamp01((t - 1.6) / 0.4));
        return c;
    }

    /// <summary>Eine Szene der Einführung groß in der Mitte, als dunkle Bühne mit Schatten.</summary>
    private static UIElement Stage(TourScene scene, double ms)
    {
        scene.Update(ms);
        if (scene.Canvas.Parent is Viewbox old) old.Child = null;
        var frame = new Border
        {
            Width = 1120, Height = 400, CornerRadius = new CornerRadius(28), ClipToBounds = true,
            Background = new SolidColorBrush(Color.FromArgb(0xCC, 0x0B, 0x12, 0x20)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1.5),
            Child = new Viewbox { Child = scene.Canvas, Margin = new Thickness(24) },
            Effect = new DropShadowEffect { BlurRadius = 40, ShadowDepth = 10, Opacity = 0.5 },
        };
        var c = new Canvas { Width = Wd, Height = Ht };
        Place(c, frame, (Wd - 1120) / 2.0, 220, 1);
        return c;
    }

    private static UIElement Keyboards((string Name, string Hint, BitmapImage Img)[] kbs, double t)
    {
        var c = new Canvas { Width = Wd, Height = Ht };
        double each = 6.0 / kbs.Length;
        int i = Math.Min(kbs.Length - 1, (int)(t / each));
        double local = t - i * each;
        double slide = i == 0 ? 0 : 1 - Ease(Clamp01(local / 0.4));
        var (name, hint, img) = kbs[i];
        var pic = Picture(img, 1180);
        Place(c, pic, (Wd - 1180) / 2.0 + slide * 200, 240, 1 - slide);
        // Reiter: welche Tastatur gerade gezeigt wird
        for (int k = 0; k < kbs.Length; k++)
        {
            bool on = k == i;
            var chip = new Border
            {
                CornerRadius = new CornerRadius(22), Padding = new Thickness(22, 8, 22, 10),
                Background = on ? Yellow : new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)),
                Child = Text(kbs[k].Name, 24, on ? Ui.Brush("#FF0B1220") : White, FontWeights.Bold),
            };
            Place(c, chip, 80 + k * 210, 600, 1);
        }
        Place(c, Text(hint, 24, Dim, FontWeights.SemiBold), 730, 608, Ease(Clamp01(local / 0.4)));
        return c;
    }

    private static UIElement Setup(BitmapImage[] shots, double t)
    {
        var c = new Canvas { Width = Wd, Height = Ht };
        for (int i = 0; i < shots.Length; i++)
        {
            double appear = Ease(Clamp01((t - i * 0.35) / 0.5));
            var pic = Picture(shots[i], 400);
            pic.RenderTransformOrigin = new Point(0.5, 0.5);
            pic.RenderTransform = new TransformGroup
            {
                Children = { new RotateTransform((i - 1) * 6 * appear), new ScaleTransform(0.9 + 0.1 * appear, 0.9 + 0.1 * appear) },
            };
            Place(c, pic, (Wd - 400) / 2.0 + (i - 1) * 395, 215 + (i == 1 ? -10 : 20) + (1 - appear) * 120, appear);
        }
        return c;
    }

    private static UIElement Outro(double t)
    {
        var c = new Canvas { Width = Wd, Height = Ht };
        double pop = EaseBack(Clamp01(t / 0.5));
        var logo = new Ellipse { Width = 96, Height = 96, Fill = Yellow, Stroke = Ui.Brush("#FF0B1220"), StrokeThickness = 18, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(pop, pop) };
        Place(c, logo, Wd / 2.0 - 48, 150, 1);
        Center(c, Text("Mouse Scan", 84, White, FontWeights.Black), 270, Clamp01((t - 0.15) / 0.4));
        Center(c, Text("Ein Taster. Der ganze Computer.", 36, Yellow, FontWeights.Bold), 385, Clamp01((t - 0.4) / 0.4));
        var url = new Border
        {
            CornerRadius = new CornerRadius(28), Padding = new Thickness(30, 12, 30, 14),
            Background = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)),
            Child = Text("Für Windows  ·  github.com/lonbirdfriend/Mousescan", 28, White, FontWeights.SemiBold),
        };
        Center(c, url, 470, Clamp01((t - 0.7) / 0.4));
        return c;
    }

    // ------------------------------------------------------------------ Bausteine

    private static Border Picture(BitmapImage img, double width) => new()
    {
        Width = width, CornerRadius = new CornerRadius(18), ClipToBounds = true,
        BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(2),
        Effect = new DropShadowEffect { BlurRadius = 40, ShadowDepth = 12, Opacity = 0.55 },
        Child = new Image { Source = img, Width = width - 4, Stretch = Stretch.Uniform },
    };

    private static TextBlock Text(string s, double size, Brush b, FontWeight w) => new()
    {
        Text = s, FontSize = size, Foreground = b, FontWeight = w, FontFamily = new FontFamily("Segoe UI"),
    };

    private static void Place(Canvas c, UIElement e, double x, double y, double opacity)
    {
        Canvas.SetLeft(e, x);
        Canvas.SetTop(e, y);
        e.Opacity = Clamp01(opacity);
        c.Children.Add(e);
    }

    /// <summary>Waagerecht mittig (Breite wird vorab gemessen).</summary>
    private static void Center(Canvas c, FrameworkElement e, double y, double opacity)
    {
        e.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Place(c, e, (Wd - e.DesiredSize.Width) / 2, y, opacity);
    }

    private static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;
    private static double Ease(double u) => 1 - Math.Pow(1 - Clamp01(u), 3);
    private static double EaseBack(double u)
    {
        const double c1 = 1.70158, c3 = c1 + 1;
        return 1 + c3 * Math.Pow(u - 1, 3) + c1 * Math.Pow(u - 1, 2);
    }
}
