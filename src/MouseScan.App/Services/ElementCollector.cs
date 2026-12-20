using System.Diagnostics;
using System.Text;
using System.Windows.Automation;
using MouseScan.App.Interop;
using MouseScan.Core.Elements;

namespace MouseScan.App.Services;

/// <summary>
/// Sammelt per Windows UI Automation die Bedienflächen:
/// 1. offene Menüs/Popups des Vordergrundprogramms (kommen zuerst dran),
/// 2. das Vordergrundfenster (verdeckte Elemente werden aussortiert),
/// 3. die Taskleiste.
/// Läuft im Hintergrund-Thread mit Zeitlimit; bei Fehlschlag übernimmt der Linien-Scan.
/// </summary>
internal static class ElementCollector
{
    private static readonly ControlType[] Clickable =
    {
        ControlType.Button, ControlType.Hyperlink, ControlType.MenuItem, ControlType.TabItem, ControlType.ListItem,
        ControlType.TreeItem, ControlType.CheckBox, ControlType.RadioButton, ControlType.ComboBox, ControlType.Edit,
        ControlType.SplitButton, ControlType.DataItem, ControlType.Document,
    };

    private static readonly HashSet<string> ChromeNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Minimieren", "Maximieren", "Wiederherstellen", "Schließen", "Minimize", "Maximize", "Restore", "Close", "System",
    };

    private static readonly Condition Cond = new AndCondition(
        new OrCondition(Clickable.Select(t => (Condition)new PropertyCondition(AutomationElement.ControlTypeProperty, t)).ToArray()),
        new PropertyCondition(AutomationElement.IsOffscreenProperty, false),
        new PropertyCondition(AutomationElement.IsEnabledProperty, true));

    public sealed record Result(List<ScreenElement> Elements, IntPtr Window, RectD WindowRect, long Milliseconds);

    public static async Task<Result?> CollectAsync(int timeoutMs = 2500)
    {
        var task = Task.Run(Collect);
        var done = await Task.WhenAny(task, Task.Delay(timeoutMs));
        if (done != task)
        {
            Log.Info("Element-Erkennung: Zeitlimit überschritten");
            return null;
        }
        try { return await task; }
        catch (Exception ex) { Log.Error("Element-Erkennung", ex); return null; }
    }

    private static Result Collect()
    {
        var sw = Stopwatch.StartNew();
        var list = new List<ScreenElement>();
        var target = TargetWindow();
        var winRect = default(RectD);
        var queried = new HashSet<IntPtr>();

        if (target != IntPtr.Zero)
        {
            Native.GetWindowRect(target, out var wr);
            winRect = new RectD(wr.Left, wr.Top, wr.Right - wr.Left, wr.Bottom - wr.Top);
            Native.GetWindowThreadProcessId(target, out uint pid);

            // Offene Popups/Menüs desselben Programms liegen in der Z-Reihenfolge über dem Hauptfenster.
            var popups = PopupsAbove(target, pid);
            foreach (var p in popups)
            {
                Native.GetWindowRect(p, out var pr);
                Log.Info($"Popup erkannt: {ClassName(p)} {pr.Right - pr.Left}x{pr.Bottom - pr.Top} ex=0x{Native.GetWindowLongPtr(p, Native.GWL_EXSTYLE).ToInt64():X}");
            }
            foreach (var p in popups)
                list.AddRange(Query(p).Select(e => e with { Role = e.Role == ElementRole.Text ? ElementRole.Text : ElementRole.Popup }));
            queried.UnionWith(popups);

            var allowedRoots = new HashSet<IntPtr>(popups) { target };
            foreach (var e in Query(target))
            {
                if (!Visible(e, allowedRoots)) continue;
                var role = e.Role;
                if (e.Bounds.Y - winRect.Y < 60 && ChromeNames.Contains(e.Name)) role = ElementRole.WindowChrome;
                list.Add(e with { Role = role });
            }
        }

        var tray = Native.FindWindow("Shell_TrayWnd", null);
        if (tray != IntPtr.Zero)
            list.AddRange(Query(tray).Select(e => e with { Role = ElementRole.Taskbar }));

        // Menüs anderer Programme, die gerade offen sind – z. B. die ausgeblendeten Symbole der Taskleiste und deren
        // Kontextmenüs. Sie gehören nicht zum Vordergrundfenster, sollen aber genauso sicher getroffen werden.
        var screen = new Native.RECT
        {
            Left = 0, Top = 0,
            Right = System.Windows.Forms.Screen.PrimaryScreen!.Bounds.Right, Bottom = System.Windows.Forms.Screen.PrimaryScreen!.Bounds.Bottom,
        };
        foreach (var p in SystemPopups.All(screen))
        {
            if (p == target || p == tray || !queried.Add(p)) continue;
            Log.Info($"Menü eines anderen Programms erkannt: {SystemPopups.ClassName(p)}");
            list.AddRange(Query(p).Select(e => e with { Role = e.Role == ElementRole.Text ? ElementRole.Text : ElementRole.Popup }));
        }

        return new Result(list, target, winRect, sw.ElapsedMilliseconds);
    }

    /// <summary>Liegt der Mittelpunkt wirklich auf diesem Fenster (nicht von einem anderen verdeckt)?</summary>
    private static bool Visible(ScreenElement e, HashSet<IntPtr> allowedRoots)
    {
        var hit = Native.WindowFromPoint(new Native.POINT { X = (int)e.Bounds.CenterX, Y = (int)e.Bounds.CenterY });
        if (hit == IntPtr.Zero) return false;
        var root = Native.GetAncestor(hit, Native.GA_ROOT);
        if (allowedRoots.Contains(root)) return true;
        Native.GetWindowThreadProcessId(root, out uint pid);
        return pid == Environment.ProcessId; // eigene Overlays verdecken nichts
    }

    private static List<IntPtr> PopupsAbove(IntPtr main, uint pid)
    {
        var result = new List<IntPtr>();
        bool reachedMain = false;
        Native.EnumWindows((h, _) =>
        {
            if (h == main) { reachedMain = true; return false; }
            if (!Native.IsWindowVisible(h)) return true;
            Native.GetWindowThreadProcessId(h, out uint p);
            if (p != pid) return true;
            Native.GetWindowRect(h, out var r);
            if (r.Right - r.Left < 20 || r.Bottom - r.Top < 20) return true;
            string cls = ClassName(h);
            if (cls.Contains("tooltip", StringComparison.OrdinalIgnoreCase)) return true;
            // Nur echte Popups: Win32-Menü (#32768) oder vom Hauptfenster besessene Fenster, die es überlappen.
            bool owned = Native.GetWindow(h, Native.GW_OWNER) == main;
            Native.GetWindowRect(main, out var m);
            bool overlaps = r.Left < m.Right && r.Right > m.Left && r.Top < m.Bottom && r.Bottom > m.Top;
            if (!(cls == "#32768" || (owned && overlaps))) return true;
            result.Add(h);
            return true;
        }, IntPtr.Zero);
        return reachedMain ? result : new List<IntPtr>();
    }

    private static IEnumerable<ScreenElement> Query(IntPtr hwnd)
    {
        var cache = new CacheRequest { AutomationElementMode = AutomationElementMode.None, TreeFilter = Automation.ControlViewCondition };
        cache.Add(AutomationElement.BoundingRectangleProperty);
        cache.Add(AutomationElement.NameProperty);
        cache.Add(AutomationElement.ControlTypeProperty);
        cache.Add(AutomationElement.IsValuePatternAvailableProperty);
        cache.Add(ValuePattern.IsReadOnlyProperty);
        cache.Add(AutomationElement.IsTextPatternAvailableProperty);
        cache.Add(AutomationElement.IsKeyboardFocusableProperty);
        cache.Add(AutomationElement.FrameworkIdProperty);
        cache.Add(AutomationElement.ClassNameProperty);

        AutomationElementCollection all;
        try
        {
            var root = AutomationElement.FromHandle(hwnd);
            using (cache.Activate()) all = root.FindAll(TreeScope.Descendants, Cond);
        }
        catch (Exception ex)
        {
            Log.Error("UIA-Abfrage", ex);
            yield break;
        }

        int n = 0;
        foreach (AutomationElement el in all)
        {
            var r = el.Cached.BoundingRectangle;
            if (r.IsEmpty || double.IsInfinity(r.Width)) continue;
            var kind = el.Cached.ControlType.ProgrammaticName.Replace("ControlType.", "");
            bool hasValue = el.GetCachedPropertyValue(AutomationElement.IsValuePatternAvailableProperty) is true;
            bool readOnly = hasValue && el.GetCachedPropertyValue(ValuePattern.IsReadOnlyProperty) is true;
            bool writable = hasValue && !readOnly;
            // Dokumente nur, wenn beschreibbar (Editor, Word, Rich-Text) – nicht ganze Webseiten.
            if (kind == "Document" && !hasValue && FocusProbe.IsEditorDocument(
                    el.GetCachedPropertyValue(AutomationElement.IsTextPatternAvailableProperty) is true,
                    el.GetCachedPropertyValue(AutomationElement.IsKeyboardFocusableProperty) is true,
                    el.GetCachedPropertyValue(AutomationElement.FrameworkIdProperty) as string,
                    el.GetCachedPropertyValue(AutomationElement.ClassNameProperty) as string ?? ""))
                writable = true;
            if (kind == "Document" && !writable) continue;
            var role = (kind is "Edit" or "ComboBox" or "Document") && (writable || (kind == "Edit" && !hasValue))
                ? ElementRole.Text : ElementRole.Normal;
            yield return new ScreenElement(el.Cached.Name ?? "", kind, new RectD(r.X, r.Y, r.Width, r.Height), role);
            if (++n >= 800) yield break;
        }
    }

    /// <summary>Vordergrundfenster – oder der Desktop, wenn kein anderes Fenster aktiv ist.</summary>
    private static IntPtr TargetWindow()
    {
        var fg = Native.GetAncestor(Native.GetForegroundWindow(), Native.GA_ROOT);
        if (fg != IntPtr.Zero)
        {
            Native.GetWindowThreadProcessId(fg, out uint pid);
            string cls = ClassName(fg);
            bool own = pid == Environment.ProcessId;
            bool desktop = cls is "Progman" or "WorkerW" or "Shell_TrayWnd";
            if (!own && !desktop) return fg;
        }
        return Native.FindWindow("Progman", null);
    }

    public static string ClassName(IntPtr h)
    {
        var sb = new StringBuilder(256);
        Native.GetClassName(h, sb, sb.Capacity);
        return sb.ToString();
    }
}






