using System.Runtime.InteropServices;
using MouseScan.App.Interop;
using MouseScan.Core.Elements;

namespace MouseScan.App.Services;

/// <summary>
/// Zwei Schutzfunktionen rund um fremde Fenster:
/// <list type="bullet">
/// <item><b>Admin-Fenster:</b> Läuft ein Programm mit Administratorrechten im Vordergrund, stellt Windows
/// (UIPI) Mouse Scan dessen Eingaben nicht zu – der Taster wirkt dort nicht. Wir erkennen das, warnen und
/// holen nach einer Frist das zuletzt bedienbare Fenster zurück, damit niemand ausgesperrt bleibt.</item>
/// <item><b>Eingabefeld sichtbar halten:</b> Liegt das Feld eines nicht maximierten Fensters hinter der
/// Tastatur, wird das Fenster nach oben geschoben (und beim Verlassen wieder zurückgesetzt).</item>
/// </list>
/// </summary>
internal sealed class WindowGuard
{
    private readonly bool _selfElevated = IsElevated(Environment.ProcessId);
    private IntPtr _lastNormal;
    private IntPtr _elevatedSince;
    private DateTime _elevatedAt;
    private (IntPtr Hwnd, Native.RECT Rect)? _moved;

    /// <summary>Vordergrund ist ein Admin-Fenster, das Mouse Scan nicht bedienen kann.</summary>
    public bool ElevatedForeground { get; private set; }
    public int SecondsUntilReturn { get; private set; }

    /// <summary>Etwa 1×/s aufrufen.</summary>
    public void Check(int autoReturnSeconds)
    {
        var fg = Native.GetAncestor(Native.GetForegroundWindow(), Native.GA_ROOT);
        if (fg == IntPtr.Zero) return;
        Native.GetWindowThreadProcessId(fg, out uint pid);
        if (pid == Environment.ProcessId) return;

        bool elevated = !_selfElevated && IsElevated((int)pid);
        if (!elevated)
        {
            ElevatedForeground = false;
            _elevatedSince = IntPtr.Zero;
            _lastNormal = fg;
            return;
        }
        if (_elevatedSince != fg)
        {
            _elevatedSince = fg;
            _elevatedAt = DateTime.Now;
            Log.Info($"Admin-Fenster im Vordergrund: {ElementCollector.ClassName(fg)}");
        }
        ElevatedForeground = true;
        int left = autoReturnSeconds - (int)(DateTime.Now - _elevatedAt).TotalSeconds;
        SecondsUntilReturn = Math.Max(0, left);
        if (autoReturnSeconds > 0 && left <= 0 && _lastNormal != IntPtr.Zero && Native.IsWindowVisible(_lastNormal))
        {
            WindowSwitcher.Activate(_lastNormal);
            _elevatedAt = DateTime.Now; // nicht im Sekundentakt erneut versuchen
        }
    }

    /// <summary>Schiebt das Fenster mit dem Eingabefeld über die Leiste, falls es verdeckt ist.</summary>
    public void KeepVisible(RectD focus, RectD dockPx, System.Drawing.Rectangle screenPx, bool dockTop)
    {
        if (focus.IsEmpty || dockPx.IsEmpty) return;
        double dockTopY = dockPx.Y + screenPx.Y, dockBottomY = dockPx.Bottom + screenPx.Y;
        // Verdeckt? Leiste unten: Feld reicht unter die Oberkante. Leiste oben: Feld beginnt über der Unterkante.
        int delta = dockTop
            ? (focus.Y < dockBottomY + 4 ? (int)(dockBottomY - focus.Y) + 24 : 0)      // nach unten schieben
            : (focus.Bottom > dockTopY - 4 ? -((int)(focus.Bottom - dockTopY) + 24) : 0); // nach oben schieben
        if (delta == 0) return;
        var hwnd = Native.GetAncestor(Native.GetForegroundWindow(), Native.GA_ROOT);
        if (hwnd == IntPtr.Zero || Native.IsZoomed(hwnd)) return;
        Native.GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == Environment.ProcessId) return;
        Native.GetWindowRect(hwnd, out var r);
        int newTop = Math.Clamp(r.Top + delta, screenPx.Top, Math.Max(screenPx.Top, screenPx.Bottom - 80));
        if (newTop == r.Top) return;
        if (_moved == null || _moved.Value.Hwnd != hwnd) _moved = (hwnd, r);
        Native.SetWindowPos(hwnd, IntPtr.Zero, r.Left, newTop, 0, 0, SWP_NOSIZE | SWP_NOZORDER | Native.SWP_NOACTIVATE);
    }

    /// <summary>Verschobenes Fenster beim Verlassen der Tastatur zurücksetzen.</summary>
    public void Restore()
    {
        if (_moved is not { } m) return;
        _moved = null;
        if (!Native.IsWindowVisible(m.Hwnd)) return;
        Native.SetWindowPos(m.Hwnd, IntPtr.Zero, m.Rect.Left, m.Rect.Top, 0, 0, SWP_NOSIZE | SWP_NOZORDER | Native.SWP_NOACTIVATE);
    }

    private const uint SWP_NOSIZE = 0x0001, SWP_NOZORDER = 0x0004;

    // ------------------------------------------------------------------ Rechte prüfen

    public static bool IsElevated(int pid)
    {
        IntPtr proc = OpenProcess(0x1000 /* QUERY_LIMITED_INFORMATION */, false, pid);
        if (proc == IntPtr.Zero) return Marshal.GetLastWin32Error() == 5; // Zugriff verweigert ⇒ höhere Rechte
        try
        {
            if (!OpenProcessToken(proc, 0x0008 /* TOKEN_QUERY */, out var token))
                return Marshal.GetLastWin32Error() == 5;
            try
            {
                int size = sizeof(int);
                return GetTokenInformation(token, 20 /* TokenElevation */, out int elevated, size, out _) && elevated != 0;
            }
            finally { CloseHandle(token); }
        }
        finally { CloseHandle(proc); }
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(IntPtr proc, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool GetTokenInformation(IntPtr token, int cls, out int info, int len, out int retLen);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
}

