using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using MouseScan.App.Interop;

namespace MouseScan.App.Views;

internal static class Ui
{
    public static SolidColorBrush Brush(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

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
        var c = (Color)ColorConverter.ConvertFromString(hex);
        double lum = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255;
        return lum > 0.6 ? Brush("#FF111111") : White;
    }

    /// <summary>Macht ein Fenster „fokuslos“: es bleibt oben, stiehlt aber nie den Eingabefokus.</summary>
    public static void MakeNoActivate(Window w, bool clickThrough)
    {
        var h = new WindowInteropHelper(w).Handle;
        long ex = Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE).ToInt64();
        ex |= Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TOPMOST;
        if (clickThrough) ex |= Native.WS_EX_TRANSPARENT | Native.WS_EX_LAYERED;
        Native.SetWindowLongPtr(h, Native.GWL_EXSTYLE, new IntPtr(ex));
        HwndSource.FromHwnd(h)?.AddHook((IntPtr hwnd, int msg, IntPtr wp, IntPtr lp, ref bool handled) =>
        {
            if (msg == Native.WM_MOUSEACTIVATE)
            {
                handled = true;
                return new IntPtr(Native.MA_NOACTIVATE);
            }
            return IntPtr.Zero;
        });
    }

    public static void AssertTopmost(Window w)
    {
        if (!w.IsVisible) return;
        var h = new WindowInteropHelper(w).Handle;
        if (h != IntPtr.Zero)
            Native.SetWindowPos(h, Native.HWND_TOPMOST, 0, 0, 0, 0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    /// <summary>Fenster direkt unter <paramref name="above"/> einreihen (bleibt dabei „immer oben“).</summary>
    public static void PlaceBelow(Window w, IntPtr above)
    {
        if (!w.IsVisible) return;
        var h = new WindowInteropHelper(w).Handle;
        if (h != IntPtr.Zero)
            Native.SetWindowPos(h, above, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    public static Window Overlay(Window w, bool clickThrough)
    {
        w.WindowStyle = WindowStyle.None;
        w.AllowsTransparency = true;
        w.Background = Brushes.Transparent;
        w.Topmost = true;
        w.ShowInTaskbar = false;
        w.ShowActivated = false;
        w.ResizeMode = ResizeMode.NoResize;
        w.Focusable = false;
        w.SourceInitialized += (_, _) => MakeNoActivate(w, clickThrough);
        return w;
    }
}
