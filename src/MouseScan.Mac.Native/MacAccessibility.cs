using System.Diagnostics;
using MouseScan.Core.Elements;

namespace MouseScan.Mac.Native;

/// <summary>Das fokussierte Element: Eingabefeld? Passwortfeld? Wo liegt es, was steht darin?</summary>
public sealed record FocusSnapshot(bool Editable, bool Password, RectD? Bounds, string Text, string Kind);

/// <summary>
/// Bedienungshilfen (AXUIElement): das fokussierte Eingabefeld für die Tastatur und die Bedienflächen des
/// Programms im Vordergrund für den Ziel-Magneten. Koordinaten in Punkten, Ursprung oben links am Hauptbildschirm.
/// Darf außerhalb des UI-Threads laufen.
/// </summary>
public static unsafe class MacAccessibility
{
    private static readonly HashSet<string> TextRoles = new() { "AXTextField", "AXTextArea", "AXComboBox", "AXSearchField" };

    private static readonly HashSet<string> Clickable = new()
    {
        "AXButton", "AXLink", "AXCheckBox", "AXRadioButton", "AXPopUpButton", "AXMenuButton", "AXMenuBarItem",
        "AXMenuItem", "AXTextField", "AXTextArea", "AXComboBox", "AXSearchField", "AXDisclosureTriangle", "AXSlider",
        "AXIncrementor", "AXTab", "AXCell", "AXDockItem", "AXImage",
    };

    /// <summary>Darin lohnt sich die Suche nicht weiter (Knöpfe haben selten bedienbare Kinder).</summary>
    private static readonly HashSet<string> Leaves = new()
    {
        "AXButton", "AXLink", "AXCheckBox", "AXRadioButton", "AXPopUpButton", "AXMenuButton", "AXTextField",
        "AXTextArea", "AXComboBox", "AXSearchField", "AXSlider", "AXIncrementor", "AXImage", "AXStaticText",
    };

    private static readonly Dictionary<string, IntPtr> Attrs = new();
    private static readonly HashSet<int> Enhanced = new();

    private static IntPtr Attr(string name)
    {
        lock (Attrs)
        {
            if (!Attrs.TryGetValue(name, out var a)) Attrs[name] = a = CF.Str(name);   // bleibt für die Laufzeit
            return a;
        }
    }

    // ------------------------------------------------------------------ Berechtigung

    /// <summary>„Bedienungshilfen“ erlaubt?</summary>
    public static bool Trusted => AX.AXIsProcessTrusted();

    /// <summary>Fragt nach „Bedienungshilfen“ – macOS zeigt dazu seinen eigenen Hinweis mit Knopf zu den Einstellungen.</summary>
    public static bool RequestTrust()
    {
        var key = CF.Str("AXTrustedCheckOptionPrompt");
        var dict = CF.Dict(key, CF.True);
        try { return AX.AXIsProcessTrustedWithOptions(dict); }
        finally { CF.CFRelease(dict); CF.CFRelease(key); }
    }

    // ------------------------------------------------------------------ Lesen

    /// <summary>Attributwert (+1) – mit CFRelease freigeben; 0, wenn es ihn nicht gibt.</summary>
    private static IntPtr Copy(IntPtr element, string attribute) =>
        AX.AXUIElementCopyAttributeValue(element, Attr(attribute), out var v) == AX.Success ? v : IntPtr.Zero;

    private static string? String(IntPtr element, string attribute)
    {
        var v = Copy(element, attribute);
        if (v == IntPtr.Zero) return null;
        try { return CF.ToStr(v); }
        finally { CF.CFRelease(v); }
    }

    private static RectD? Frame(IntPtr element)
    {
        var pos = Copy(element, "AXPosition");
        var size = Copy(element, "AXSize");
        try
        {
            if (pos == IntPtr.Zero || size == IntPtr.Zero) return null;
            CGPoint p;
            CGSize s;
            if (!AX.AXValueGetValue(pos, AX.ValueCGPoint, &p) || !AX.AXValueGetValue(size, AX.ValueCGSize, &s)) return null;
            return new RectD(p.X, p.Y, s.W, s.H);
        }
        finally
        {
            if (pos != IntPtr.Zero) CF.CFRelease(pos);
            if (size != IntPtr.Zero) CF.CFRelease(size);
        }
    }

    /// <summary>Das Programm im Vordergrund als AX-Element (+1).</summary>
    private static IntPtr FocusedApp()
    {
        var sys = AX.AXUIElementCreateSystemWide();
        try
        {
            AX.AXUIElementSetMessagingTimeout(sys, 0.3f);
            var app = Copy(sys, "AXFocusedApplication");
            if (app != IntPtr.Zero && AX.AXUIElementGetPid(app, out int pid) == AX.Success) EnableWebAccessibility(app, pid);
            return app;
        }
        finally { CF.CFRelease(sys); }
    }

    /// <summary>
    /// Chrome, Edge, Brave und Electron-Programme (Teams, Slack …) zeigen ihre Webinhalte den Bedienungshilfen erst,
    /// wenn man sie darum bittet. Einmal je Programm.
    /// </summary>
    private static void EnableWebAccessibility(IntPtr app, int pid)
    {
        lock (Enhanced)
            if (!Enhanced.Add(pid)) return;
        AX.AXUIElementSetAttributeValue(app, Attr("AXManualAccessibility"), CF.True);
    }

    public static FocusSnapshot? ReadFocus()
    {
        try
        {
            if (!Trusted) return null;
            var app = FocusedApp();
            if (app == IntPtr.Zero) return null;
            try
            {
                AX.AXUIElementSetMessagingTimeout(app, 0.3f);
                var el = Copy(app, "AXFocusedUIElement");
                if (el == IntPtr.Zero) return new FocusSnapshot(false, false, null, "", "");
                try
                {
                    string role = String(el, "AXRole") ?? "";
                    string sub = String(el, "AXSubrole") ?? "";
                    bool password = sub == "AXSecureTextField";
                    bool editable = TextRoles.Contains(role) || password;
                    string text = "";
                    if (editable && !password)
                    {
                        text = String(el, "AXValue") ?? "";
                        if (text.Length > 4000) text = text[^4000..];
                    }
                    return new FocusSnapshot(editable, password, Frame(el), text, sub.Length > 0 ? $"{role}/{sub}" : role);
                }
                finally { CF.CFRelease(el); }
            }
            finally { CF.CFRelease(app); }
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Rahmen des aktiven Fensters (für die Scroll-Stelle) – oder null.</summary>
    public static RectD? FocusedWindowFrame()
    {
        try
        {
            if (!Trusted) return null;
            var app = FocusedApp();
            if (app == IntPtr.Zero) return null;
            try
            {
                var win = Copy(app, "AXFocusedWindow");
                if (win == IntPtr.Zero) return null;
                try { return Frame(win); }
                finally { CF.CFRelease(win); }
            }
            finally { CF.CFRelease(app); }
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Bedienflächen des Programms im Vordergrund (aktives Fenster und Menüleiste) für den Ziel-Magneten.
    /// Begrenzt auf <paramref name="maxNodes"/> Knoten und <paramref name="maxMs"/> Millisekunden.
    /// </summary>
    public static List<ScreenElement>? CollectTargets(int maxNodes = 2500, int maxMs = 450)
    {
        if (!Trusted) return null;
        var sw = Stopwatch.StartNew();
        var result = new List<ScreenElement>();
        var owned = new List<IntPtr>();
        try
        {
            var app = FocusedApp();
            if (app == IntPtr.Zero) return result;
            owned.Add(app);
            AX.AXUIElementSetMessagingTimeout(app, 0.2f);

            var roots = new List<IntPtr>();
            foreach (var attr in new[] { "AXFocusedWindow", "AXMenuBar" })
            {
                var r = Copy(app, attr);
                if (r == IntPtr.Zero) continue;
                owned.Add(r);
                roots.Add(r);
            }

            var stack = new Stack<(IntPtr El, int Depth)>();
            foreach (var r in roots) stack.Push((r, 0));
            int visited = 0;
            while (stack.Count > 0 && visited < maxNodes && sw.ElapsedMilliseconds < maxMs)
            {
                var (el, depth) = stack.Pop();
                visited++;
                string role = String(el, "AXRole") ?? "";
                if (Clickable.Contains(role) && Frame(el) is { W: > 2, H: > 2 } f)
                {
                    string sub = String(el, "AXSubrole") ?? "";
                    var kind = TextRoles.Contains(role) ? ElementRole.Text
                        : sub is "AXCloseButton" or "AXMinimizeButton" or "AXZoomButton" or "AXFullScreenButton" ? ElementRole.WindowChrome
                        : ElementRole.Normal;
                    string name = String(el, "AXTitle") ?? String(el, "AXDescription") ?? "";
                    result.Add(new ScreenElement(name, role, f, kind));
                }
                if (Leaves.Contains(role) || depth > 40) continue;
                var kids = Copy(el, "AXChildren");
                if (!CF.IsArray(kids)) { if (kids != IntPtr.Zero) CF.CFRelease(kids); continue; }
                owned.Add(kids);
                nint n = CF.CFArrayGetCount(kids);
                for (nint i = n - 1; i >= 0; i--) stack.Push((CF.CFArrayGetValueAtIndex(kids, i), depth + 1));
            }
            return result;
        }
        catch
        {
            return result;
        }
        finally
        {
            foreach (var o in owned) CF.CFRelease(o);
        }
    }
}
