using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using MouseScan.App.Interop;

namespace MouseScan.App.Services;

/// <summary>
/// Meldet die Tastatur bei Windows als „AppBar“ an (wie die Taskleiste): Windows verkleinert dann
/// den Arbeitsbereich, maximierte Fenster rücken nach oben und Eingabefelder bleiben sichtbar.
/// </summary>
internal sealed class AppBar
{
    private const int ABM_NEW = 0, ABM_REMOVE = 1, ABM_QUERYPOS = 2, ABM_SETPOS = 3;
    private const int ABE_TOP = 1, ABE_BOTTOM = 3;
    private const int ABN_POSCHANGED = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct APPBARDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public Native.RECT rc;
        public IntPtr lParam;
    }

    [DllImport("shell32.dll")]
    private static extern UIntPtr SHAppBarMessage(uint dwMessage, ref APPBARDATA pData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string lpString);

    private readonly Window _window;
    private readonly uint _callbackMsg = RegisterWindowMessage("MouseScan.AppBar");
    private bool _registered;
    private bool _top;
    private int _heightPx;
    private bool _hooked;

    public AppBar(Window window) => _window = window;

    public bool IsDocked => _registered;

    /// <summary>Dockt das Fenster an den oberen/unteren Rand des primären Bildschirms (physische Pixel).</summary>
    public void Dock(bool top, int heightPx)
    {
        var h = new WindowInteropHelper(_window).Handle;
        if (h == IntPtr.Zero) return;
        if (!_hooked)
        {
            HwndSource.FromHwnd(h)?.AddHook(WndProc);
            _hooked = true;
        }
        _top = top;
        _heightPx = heightPx;

        var abd = new APPBARDATA { cbSize = Marshal.SizeOf<APPBARDATA>(), hWnd = h, uCallbackMessage = _callbackMsg };
        if (!_registered)
        {
            SHAppBarMessage(ABM_NEW, ref abd);
            _registered = true;
        }

        var screen = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
        abd.uEdge = (uint)(top ? ABE_TOP : ABE_BOTTOM);
        abd.rc = new Native.RECT { Left = screen.Left, Right = screen.Right, Top = screen.Top, Bottom = screen.Bottom };
        if (top) abd.rc.Bottom = abd.rc.Top + heightPx; else abd.rc.Top = abd.rc.Bottom - heightPx;
        SHAppBarMessage(ABM_QUERYPOS, ref abd);
        if (top) abd.rc.Bottom = abd.rc.Top + heightPx; else abd.rc.Top = abd.rc.Bottom - heightPx;
        SHAppBarMessage(ABM_SETPOS, ref abd);

        Native.SetWindowPos(h, Native.HWND_TOPMOST, abd.rc.Left, abd.rc.Top,
            abd.rc.Right - abd.rc.Left, abd.rc.Bottom - abd.rc.Top, Native.SWP_NOACTIVATE);
    }

    public void Remove()
    {
        if (!_registered) return;
        var abd = new APPBARDATA { cbSize = Marshal.SizeOf<APPBARDATA>(), hWnd = new WindowInteropHelper(_window).Handle };
        SHAppBarMessage(ABM_REMOVE, ref abd);
        _registered = false;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_registered && msg == (int)_callbackMsg && wParam.ToInt32() == ABN_POSCHANGED)
            Dock(_top, _heightPx);
        return IntPtr.Zero;
    }
}
