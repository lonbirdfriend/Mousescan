using System.Text;
using MouseScan.App.Interop;

namespace MouseScan.App.Services;

/// <summary>
/// Findet Menüs und Popups anderer Programme, die gerade über allem liegen – z. B. die ausgeblendeten Symbole der
/// Taskleiste (^), deren Kontextmenüs oder das Menü eines Programms im Infobereich. Solche Fenster öffnen sich direkt
/// über der Taskleiste, also genau dort, wo die Mouse-Scan-Leiste angedockt ist. Damit sie bedienbar bleiben, tritt
/// die Leiste hinter sie zurück, solange sie offen sind.
/// </summary>
internal static class SystemPopups
{
    /// <summary>Die Taskleiste selbst und der Desktop zählen nicht – sie überlappen die Leiste nie.</summary>
    private static readonly HashSet<string> Ignored = new(StringComparer.Ordinal)
    {
        "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Progman", "WorkerW",
    };

    /// <summary>
    /// Sichtbare, immer-oben-liegende Popups fremder Programme, die <paramref name="area"/> überlappen – in
    /// Z-Reihenfolge, das oberste zuerst. Leer, wenn nichts die Fläche verdeckt.
    /// </summary>
    public static List<IntPtr> Over(Native.RECT area, Native.RECT screen)
    {
        var result = new List<IntPtr>();
        uint own = (uint)Environment.ProcessId;
        Native.EnumWindows((h, _) =>
        {
            if (!IsCandidate(h, own, screen, out var r)) return true;
            if (r.Left < area.Right && r.Right > area.Left && r.Top < area.Bottom && r.Bottom > area.Top) result.Add(h);
            return true;
        }, IntPtr.Zero);
        return result;
    }

    /// <summary>Alle sichtbaren Popups fremder Programme (für den Ziel-Magneten), höchstens <paramref name="max"/>.</summary>
    public static List<IntPtr> All(Native.RECT screen, int max = 4)
    {
        var result = new List<IntPtr>();
        uint own = (uint)Environment.ProcessId;
        Native.EnumWindows((h, _) =>
        {
            if (IsCandidate(h, own, screen, out Native.RECT _)) result.Add(h);
            return result.Count < max;
        }, IntPtr.Zero);
        return result;
    }

    private static bool IsCandidate(IntPtr h, uint ownPid, Native.RECT screen, out Native.RECT r)
    {
        r = default;
        if (!Native.IsWindowVisible(h)) return false;
        long ex = Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE).ToInt64();
        if ((ex & Native.WS_EX_TOPMOST) == 0) return false;
        // Durchklickbare Overlays (Bildschirmlupe, Aufnahme-Rahmen …) verdecken nichts.
        if ((ex & Native.WS_EX_TRANSPARENT) != 0) return false;
        Native.GetWindowThreadProcessId(h, out uint pid);
        if (pid == ownPid) return false;
        // Unsichtbar geschaltete Fenster (Startmenü, Suche, wenn sie zu sind) zählen nicht.
        if (Native.DwmGetWindowAttribute(h, Native.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return false;
        if (Ignored.Contains(ClassName(h))) return false;
        Native.GetWindowRect(h, out r);
        int w = r.Right - r.Left, ht = r.Bottom - r.Top;
        if (w < 20 || ht < 20) return false;
        // Fast bildschirmfüllende Fenster sind keine Menüs (Vollbild, Overlays von Aufnahmeprogrammen).
        long screenArea = (long)(screen.Right - screen.Left) * (screen.Bottom - screen.Top);
        if ((long)w * ht >= screenArea * 0.8) return false;
        return true;
    }

    public static string ClassName(IntPtr h)
    {
        var sb = new StringBuilder(256);
        Native.GetClassName(h, sb, sb.Capacity);
        return sb.ToString();
    }
}
