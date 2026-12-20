using Avalonia.Controls;
using Avalonia.Media;

namespace MouseScan.Mac.Views;

internal static class Ui
{
    public static SolidColorBrush Brush(string hex) => new(Color.Parse(hex));

    public static Color ColorOf(string hex) => Color.Parse(hex);

    public static readonly SolidColorBrush Panel = Brush("#F0181A1F");
    public static readonly SolidColorBrush PanelSolid = Brush("#FF16181C");
    public static readonly SolidColorBrush Text = Brush("#FFF4F4F4");
    public static readonly SolidColorBrush TextDim = Brush("#FFB4B8C0");
    public static readonly SolidColorBrush Highlight = Brush("#FFFFD400");
    public static readonly SolidColorBrush Fine = Brush("#FF00E5FF");
    public static readonly SolidColorBrush Black = Brush("#FF000000");
    public static readonly SolidColorBrush White = Brush("#FFFFFFFF");
    public static readonly SolidColorBrush LampOn = Brush("#FF4CFF6A");
    public static readonly SolidColorBrush LampOff = Brush("#FF3A3D44");
    public static readonly SolidColorBrush LampPaused = Brush("#FFFF9F1C");

    /// <summary>Schwarz oder Weiß – je nachdem, was auf der Hintergrundfarbe besser lesbar ist.</summary>
    public static SolidColorBrush ContrastText(string hex)
    {
        var c = Color.Parse(hex);
        double lum = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255;
        return lum > 0.6 ? Brush("#FF111111") : White;
    }

    /// <summary>Verlauf wie WPFs <c>LinearGradientBrush(von, bis, winkel)</c>: Winkel in Grad, 0 = waagerecht.</summary>
    public static LinearGradientBrush Gradient(string from, string to, double angle)
    {
        double a = angle * Math.PI / 180;
        return Gradient(from, to, new Avalonia.RelativePoint(0, 0, Avalonia.RelativeUnit.Relative),
            new Avalonia.RelativePoint(Math.Cos(a), Math.Sin(a), Avalonia.RelativeUnit.Relative));
    }

    public static LinearGradientBrush Gradient(string from, string to, Avalonia.RelativePoint start, Avalonia.RelativePoint end) => new()
    {
        StartPoint = start,
        EndPoint = end,
        GradientStops = { new GradientStop(ColorOf(from), 0), new GradientStop(ColorOf(to), 1) },
    };

    /// <summary>
    /// Leiste und Overlay: ohne Rahmen, immer oben, ohne Fokus beim Öffnen, nicht in der Fensterliste.
    /// Was nur das System kann (Fensterebene über allem, durchklickbar, nie aktivieren), setzt die App
    /// über das native Fenster-Handle (MouseScan.Mac.Native).
    /// </summary>
    public static Window Overlay(Window w, bool transparent)
    {
        w.SystemDecorations = SystemDecorations.None;
        w.Background = Brushes.Transparent;
        if (transparent) w.TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        w.Topmost = true;
        w.ShowInTaskbar = false;
        w.ShowActivated = false;
        w.CanResize = false;
        w.Focusable = false;
        return w;
    }
}
