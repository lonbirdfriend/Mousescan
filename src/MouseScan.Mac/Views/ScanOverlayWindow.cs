using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using MouseScan.Core;
using MouseScan.Core.Elements;
using MouseScan.Core.Mouse;
using MouseScan.Core.Settings;

namespace MouseScan.Mac.Views;

/// <summary>
/// Durchsichtiges Vollbild-Overlay: die Linien des Linien-Scans, der Rahmen um die Bedienfläche,
/// die gleich getroffen wird (Ziel-Magnet), und der Rahmen ums aktive Eingabefeld beim Schreiben.
/// Durchklickbar und über allen Fenstern macht es die App über das native Fenster (Fensterebene,
/// ignoresMouseEvents); der Inhalt selbst nimmt schon hier keine Maus an.
/// </summary>
internal sealed class ScanOverlayWindow : Window
{
    private readonly Canvas _static = new() { IsHitTestVisible = false };
    private readonly Canvas _dynamic = new() { IsHitTestVisible = false };
    private readonly Rectangle _v = Line();
    private readonly Rectangle _h = Line();
    private readonly Rectangle _vFixed = Line();
    private readonly Ellipse _target = new() { Width = 56, Height = 56, StrokeThickness = 5, Stroke = Brushes.White, Fill = Brushes.Transparent };
    private readonly Ellipse _targetInner = new() { Width = 46, Height = 46, StrokeThickness = 3, Stroke = Brushes.Black, Fill = Brushes.Transparent };
    private readonly Ellipse _dragFrom = new() { Width = 30, Height = 30, StrokeThickness = 4, Stroke = Brushes.Black, Fill = Ui.Brush("#FFFF5FA2") };

    /// <summary>DIP (Punkte) pro Einheit der Kern-Koordinaten. Unter macOS rechnet der Kern meist schon in Punkten (1).</summary>
    public double Scale { get; set; } = 1;

    public ScanOverlayWindow()
    {
        Ui.Overlay(this, transparent: true);
        Title = "Mouse Scan Overlay";
        var root = new Grid { IsHitTestVisible = false };
        root.Children.Add(_static);
        root.Children.Add(_dynamic);
        Content = root;
        IsHitTestVisible = false;
        foreach (var e in new Control[] { _vFixed, _v, _h, _target, _targetInner, _dragFrom })
        {
            e.IsVisible = false;
            _dynamic.Children.Add(e);
        }
    }

    private static Rectangle Line() => new() { Fill = Brushes.White, Stroke = Brushes.Black, StrokeThickness = 2 };

    /// <summary>Fenster auf einen Bildschirm legen.</summary>
    /// <param name="dipBounds">Bildschirm in DIP/Punkten.</param>
    /// <param name="scaling">Pixel pro DIP – Avalonia setzt die Fensterposition in Pixeln.</param>
    public void PlaceOn(Rect dipBounds, double scaling = 1)
    {
        Position = new PixelPoint((int)Math.Round(dipBounds.X * scaling), (int)Math.Round(dipBounds.Y * scaling));
        Width = dipBounds.Width;
        Height = dipBounds.Height;
    }

    private double ViewW => Bounds.Width > 0 ? Bounds.Width : double.IsNaN(Width) ? 0 : Width;
    private double ViewH => Bounds.Height > 0 ? Bounds.Height : double.IsNaN(Height) ? 0 : Height;

    private Rect ToDip(RectD r) => new(r.X * Scale, r.Y * Scale, Math.Max(1, r.W * Scale), Math.Max(1, r.H * Scale));

    // ------------------------------------------------------------------ Rahmen (bei Änderungen)

    public void RenderStatic(AppController app, RectD? focusBounds)
    {
        _static.Children.Clear();

        if (app.Mode == AppMode.Keyboard && focusBounds is { } fb)
        {
            DoubleFrame(ToDip(fb).Inflate(6), Ui.Brush("#FF2563EB"), Brushes.White, 4, 2);
            return;
        }
        if (app.Mode != AppMode.Desktop) return;

        // Scroll-Modus: Zeichen an der Stelle, an der gescrollt wird.
        if (app.Desktop.ScrollMode && app.Desktop.Phase is DesktopPhase.Idle or DesktopPhase.Menu or DesktopPhase.WaitRelease)
            ScrollMarker(app.Desktop.ScrollPoint.X * Scale, app.Desktop.ScrollPoint.Y * Scale);

        // Ziel-Magnet: Diese Bedienfläche wird getroffen, wenn jetzt gedrückt wird.
        bool choice = app.Desktop.Phase == DesktopPhase.Choice;
        bool aimed = app.Desktop.Phase == DesktopPhase.Aimed;
        if (app.Desktop.HoverTarget is { } target && TargetSnap.ShowsFrame(target))
        {
            var frame = ToDip(target.Bounds).Inflate(6);
            DoubleFrame(frame, Ui.Brush("#FF16A34A"), Brushes.White, 5, 3);
            if (!choice && !aimed) Label(target.Name, frame);
        }

        // Ziel steht / Klick-Auswahl: Was der Taster jetzt bewirkt, steht direkt am Ziel – der Blick muss nicht
        // zur Leiste wandern.
        if (choice || aimed)
        {
            var (px, py) = app.Desktop.ChoicePoint;
            var spot = new Rect(px * Scale - 34, py * Scale - 34, 68, 68);
            if (aimed) Label("Drücken: Linksklick  ·  Halten: Auswahl", spot, fontSize: 22);
            else if (app.Desktop.Nav.Current?.Current is { } item)
                Label(item.IsNeutral ? "✕ nicht klicken" : item.Label, spot, fontSize: 28);
        }
    }

    private void ScrollMarker(double cx, double cy)
    {
        const double d = 54;
        var badge = new Grid { Width = d, Height = d, Opacity = 0.9 };
        badge.Children.Add(new Ellipse { Fill = Brushes.White, Stroke = Brushes.Black, StrokeThickness = 3 });
        badge.Children.Add(new TextBlock
        {
            Text = "⇕", FontSize = 30, FontWeight = FontWeight.Bold, Foreground = Brushes.Black,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -4, 0, 0),
        });
        _static.Children.Add(Positioned(badge, cx - d / 2, cy - d / 2));
    }

    private void DoubleFrame(Rect r, IBrush inner, IBrush outer, double innerW, double outerW)
    {
        _static.Children.Add(Positioned(new Rectangle
        {
            Width = r.Width + 2 * outerW, Height = r.Height + 2 * outerW, RadiusX = 10, RadiusY = 10,
            Stroke = outer, StrokeThickness = outerW,
        }, r.X - outerW, r.Y - outerW));
        _static.Children.Add(Positioned(new Rectangle
        {
            Width = r.Width, Height = r.Height, RadiusX = 8, RadiusY = 8,
            Stroke = inner, StrokeThickness = innerW,
        }, r.X, r.Y));
    }

    private void Label(string text, Rect frame, double fontSize = 20)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        if (text.Length > 40) text = text[..40] + "…";
        var tb = new Border
        {
            Background = Brushes.White, BorderBrush = Brushes.Black, BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 4, 10, 4),
            Child = new TextBlock { Text = text, FontSize = fontSize, FontWeight = FontWeight.SemiBold, Foreground = Brushes.Black },
        };
        tb.Measure(Size.Infinity);
        double y = frame.Top - tb.DesiredSize.Height - 8;
        if (y < 4) y = frame.Bottom + 8;
        double x = Math.Clamp(frame.Left, 4, Math.Max(4, ViewW - tb.DesiredSize.Width - 4));
        _static.Children.Add(Positioned(tb, x, y));
    }

    private static Control Positioned(Control e, double x, double y)
    {
        Canvas.SetLeft(e, x);
        Canvas.SetTop(e, y);
        return e;
    }

    // ------------------------------------------------------------------ Linien-Scan (jeden Takt)

    public void RenderLines(DesktopController m, AppSettings s)
    {
        double t = Math.Max(3, s.Mouse.LineThickness);
        double w = ViewW, h = ViewH;
        var p = m.Phase;
        bool xActive = p is DesktopPhase.SweepX or DesktopPhase.FineX;
        bool yActive = p is DesktopPhase.SweepY or DesktopPhase.FineY or DesktopPhase.Aimed or DesktopPhase.Choice;

        if (xActive)
        {
            Show(_v);
            _v.Fill = p == DesktopPhase.FineX ? FineBrush : Brushes.White;
            _v.Width = t; _v.Height = h;
            Canvas.SetLeft(_v, m.LineX * Scale - t / 2);
            Canvas.SetTop(_v, 0);
        }
        else Hide(_v);

        if (yActive && m.FixedX is { } fx)
        {
            Show(_vFixed);
            _vFixed.Fill = FixedBrush;
            _vFixed.Width = t; _vFixed.Height = h;
            Canvas.SetLeft(_vFixed, fx * Scale - t / 2);
            Canvas.SetTop(_vFixed, 0);
        }
        else Hide(_vFixed);

        if (yActive)
        {
            Show(_h);
            _h.Fill = p is DesktopPhase.FineY or DesktopPhase.Aimed or DesktopPhase.Choice ? FineBrush : Brushes.White;
            _h.Width = w; _h.Height = t;
            Canvas.SetLeft(_h, 0);
            Canvas.SetTop(_h, m.LineY * Scale - t / 2);
            Show(_target); Show(_targetInner);
            double cx = (m.FixedX ?? 0) * Scale, cy = m.LineY * Scale;
            Canvas.SetLeft(_target, cx - _target.Width / 2); Canvas.SetTop(_target, cy - _target.Height / 2);
            Canvas.SetLeft(_targetInner, cx - _targetInner.Width / 2); Canvas.SetTop(_targetInner, cy - _targetInner.Height / 2);
        }
        else { Hide(_h); Hide(_target); Hide(_targetInner); }

        if (m.DragFrom is { } d && (xActive || yActive))
        {
            Show(_dragFrom);
            Canvas.SetLeft(_dragFrom, d.X * Scale - _dragFrom.Width / 2);
            Canvas.SetTop(_dragFrom, d.Y * Scale - _dragFrom.Height / 2);
        }
        else Hide(_dragFrom);
    }

    private static readonly SolidColorBrush FineBrush = Ui.Brush("#FF22D3EE");
    private static readonly SolidColorBrush FixedBrush = Ui.Brush("#99FFFFFF");

    public void ClearLines()
    {
        foreach (var e in _dynamic.Children) Hide(e);
    }

    private static void Show(Control e) { if (!e.IsVisible) e.IsVisible = true; }
    private static void Hide(Control e) { if (e.IsVisible) e.IsVisible = false; }
}
