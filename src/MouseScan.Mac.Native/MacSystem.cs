using System.Diagnostics;
using System.Text.Json;
using MouseScan.Core.Scanning;

namespace MouseScan.Mac.Native;

/// <summary>
/// AppKit-Hilfen: Fensterebene und Durchklicken für Leiste und Linien, Mouse Scan ohne Dock-Symbol,
/// Bildschirmgröße, Vollbild-Erkennung, Berechtigungen.
/// </summary>
public static class MacSystem
{
    /// <summary>Über normalen Fenstern und dem Dock, unter Menüs und Popups (die bleiben bedienbar).</summary>
    public const nint BarLevel = 25;        // NSStatusWindowLevel
    /// <summary>Die Linien liegen über allem – sie lassen jeden Klick durch.</summary>
    public const nint OverlayLevel = 1000;  // NSScreenSaverWindowLevel

    /// <summary>NSWindow aus dem Fenster-Handle von Avalonia (NSWindow oder NSView).</summary>
    public static IntPtr WindowOf(IntPtr handle, string? descriptor)
    {
        if (handle == IntPtr.Zero) return IntPtr.Zero;
        return descriptor == "NSView" ? ObjC.Send(handle, ObjC.Sel("window")) : handle;
    }

    /// <summary>
    /// Fenster für Mouse Scan einstellen: Ebene, auf allen Spaces und über Vollbild-Programmen sichtbar,
    /// nicht im Fensterwechsel, bleibt beim Wechsel des Programms stehen; auf Wunsch klickt man hindurch.
    /// </summary>
    public static void ConfigureWindow(IntPtr nsWindow, nint level, bool clickThrough)
    {
        if (nsWindow == IntPtr.Zero) return;
        ObjC.SendN(nsWindow, ObjC.Sel("setLevel:"), level);
        // canJoinAllSpaces (1) | stationary (16) | ignoresCycle (64) | fullScreenAuxiliary (256)
        ObjC.SendU(nsWindow, ObjC.Sel("setCollectionBehavior:"), 1 | 16 | 64 | 256);
        ObjC.SendB(nsWindow, ObjC.Sel("setHidesOnDeactivate:"), 0);
        ObjC.SendB(nsWindow, ObjC.Sel("setCanHide:"), 0);
        ObjC.SendB(nsWindow, ObjC.Sel("setIgnoresMouseEvents:"), clickThrough ? (byte)1 : (byte)0);
    }

    private static IntPtr NSApp => ObjC.Send(ObjC.Class("NSApplication"), ObjC.Sel("sharedApplication"));

    /// <summary>Kein Symbol im Dock, kein Menü – Mouse Scan lebt in der Leiste und im Menüleisten-Symbol.</summary>
    public static void BecomeAccessory() => ObjC.SendN(NSApp, ObjC.Sel("setActivationPolicy:"), 1);

    /// <summary>
    /// Den Fokus an das vorige Programm zurückgeben (nach Einstellungen oder Einrichtung). Sonst landen Klicks und
    /// Buchstaben bei Mouse Scan statt im Programm, das bedient werden soll.
    /// </summary>
    public static void Deactivate() => ObjC.Send(NSApp, ObjC.Sel("deactivate"));

    /// <summary>Mouse Scan nach vorn (für Einstellungen und Einrichtung, die Tastatureingaben brauchen).</summary>
    public static void Activate() => ObjC.SendB(NSApp, ObjC.Sel("activateIgnoringOtherApps:"), 1);

    /// <summary>Hauptbildschirm in Punkten (Ursprung oben links).</summary>
    public static (double X, double Y, double W, double H) MainDisplay()
    {
        var r = CG.CGDisplayBounds(CG.CGMainDisplayID());
        return (r.Origin.X, r.Origin.Y, r.Size.W, r.Size.H);
    }

    /// <summary>
    /// Die Fensternummer, wenn das vorderste Fenster eines anderen Programms den ganzen Hauptbildschirm bedeckt
    /// (Film, Präsentation, Spiel) – sonst 0.
    /// </summary>
    public static long FullscreenWindow()
    {
        // kCGWindowListOptionOnScreenOnly (1) | kCGWindowListExcludeDesktopElements (16)
        var list = CG.CGWindowListCopyWindowInfo(1 | 16, 0);
        if (list == IntPtr.Zero) return 0;
        try
        {
            var screen = MainDisplay();
            int me = Environment.ProcessId;
            nint n = CF.CFArrayGetCount(list);
            for (nint i = 0; i < n; i++)
            {
                var w = CF.CFArrayGetValueAtIndex(list, i);
                if (CF.ToLong(CF.Get(w, "kCGWindowLayer")) != 0) continue;
                if (CF.ToLong(CF.Get(w, "kCGWindowOwnerPID")) == me) continue;
                var b = CF.Get(w, "kCGWindowBounds");
                if (b == IntPtr.Zero) continue;
                double x = CF.ToDouble(CF.Get(b, "X")) ?? -1, y = CF.ToDouble(CF.Get(b, "Y")) ?? -1;
                double ww = CF.ToDouble(CF.Get(b, "Width")) ?? 0, hh = CF.ToDouble(CF.Get(b, "Height")) ?? 0;
                // Das vorderste normale Fenster entscheidet.
                bool covers = Math.Abs(x - screen.X) <= 1 && Math.Abs(y - screen.Y) <= 1
                    && Math.Abs(ww - screen.W) <= 1 && Math.Abs(hh - screen.H) <= 1;
                return covers ? CF.ToLong(CF.Get(w, "kCGWindowNumber")) ?? 0 : 0;
            }
            return 0;
        }
        finally { CF.CFRelease(list); }
    }

    // ------------------------------------------------------------------ Berechtigungen

    /// <summary>„Eingabeüberwachung“ erlaubt (für den Taster)?</summary>
    public static bool InputMonitoring => CG.CGPreflightListenEventAccess();

    /// <summary>Fragt nach „Eingabeüberwachung“ (macOS zeigt seinen Hinweis nur beim ersten Mal).</summary>
    public static void RequestInputMonitoring() => CG.CGRequestListenEventAccess();

    public static void OpenAccessibilitySettings() =>
        MacInput.Open("x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility");

    public static void OpenInputMonitoringSettings() =>
        MacInput.Open("x-apple.systempreferences:com.apple.preference.security?Privacy_ListenEvent");
}

/// <summary>Programme im Vordergrund wechseln (laufende Programme mit Fenstern).</summary>
public static class MacWindows
{
    public static IReadOnlyList<ScanItem> Items()
    {
        var list = new List<ScanItem>();
        try
        {
            var ws = ObjC.Send(ObjC.Class("NSWorkspace"), ObjC.Sel("sharedWorkspace"));
            var apps = ObjC.Send(ws, ObjC.Sel("runningApplications"));
            nint n = ObjC.SendRetN(apps, ObjC.Sel("count"));
            int me = Environment.ProcessId;
            for (nint i = 0; i < n; i++)
            {
                var app = ObjC.SendN(apps, ObjC.Sel("objectAtIndex:"), i);
                if (ObjC.SendRetN(app, ObjC.Sel("activationPolicy")) != 0) continue;   // nur normale Programme
                if (ObjC.SendRetInt(app, ObjC.Sel("processIdentifier")) == me) continue;
                string name = ObjC.Str(ObjC.Send(app, ObjC.Sel("localizedName"))) ?? "";
                if (name.Length == 0) continue;
                var retained = ObjC.Send(app, ObjC.Sel("retain"));
                list.Add(new ScanItem
                {
                    Label = name.Length > 40 ? name[..40] + "…" : name, Speak = name,
                    Execute = () =>
                    {
                        // NSApplicationActivateAllWindows (1) | IgnoringOtherApps (2)
                        ObjC.SendRetBU(retained, ObjC.Sel("activateWithOptions:"), 3);
                    },
                });
            }
        }
        catch
        {
            // keine Liste
        }
        return ScanLists.Chunked(list.OrderBy(i => i.Label, StringComparer.CurrentCultureIgnoreCase).ToList());
    }
}

/// <summary>
/// Programme starten: alles aus /Applications, /System/Applications und ~/Applications – mit den deutschen Namen,
/// die auch der Finder zeigt. Oft benutzte Programme kommen zuerst.
/// </summary>
public sealed class MacPrograms
{
    private readonly string _usageFile;
    private Dictionary<string, int> _usage = new();
    private List<(string Name, string Path)>? _cache;
    private DateTime _cacheTime;

    public MacPrograms(string usageFile)
    {
        _usageFile = usageFile;
        try { _usage = JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(usageFile)) ?? new(); }
        catch { _usage = new(); }
    }

    /// <summary>Muss auf dem UI-Thread laufen (deutsche Namen kommen von AppKit).</summary>
    public IReadOnlyList<ScanItem> Items()
    {
        if (_cache == null || (DateTime.Now - _cacheTime).TotalMinutes >= 5)
        {
            _cache = Load();
            _cacheTime = DateTime.Now;
        }
        var items = new List<ScanItem>();
        var frequent = _cache.Where(p => _usage.ContainsKey(p.Path)).OrderByDescending(p => _usage[p.Path]).Take(6).ToList();
        if (frequent.Count > 0)
            items.Add(new ScanItem { Label = "★ Häufig", Speak = "häufig benutzt", Children = () => frequent.Select(Item).ToList() });
        items.AddRange(ScanLists.Chunked(_cache.Select(Item).ToList()));
        return items;
    }

    private ScanItem Item((string Name, string Path) p) => new()
    {
        Label = p.Name, Speak = p.Name,
        Execute = () =>
        {
            MacInput.Open("-a", p.Path);
            _usage[p.Path] = _usage.GetValueOrDefault(p.Path) + 1;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_usageFile)!);
                File.WriteAllText(_usageFile, JsonSerializer.Serialize(_usage));
            }
            catch
            {
                // nicht wichtig
            }
        },
    };

    private static List<(string Name, string Path)> Load()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var dirs = new[] { "/Applications", "/Applications/Utilities", "/System/Applications", "/System/Applications/Utilities", Path.Combine(home, "Applications") };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<(string, string)>();
        IntPtr fm = IntPtr.Zero;
        try { fm = ObjC.Send(ObjC.Class("NSFileManager"), ObjC.Sel("defaultManager")); } catch { }
        foreach (var dir in dirs)
        {
            if (!Directory.Exists(dir)) continue;
            foreach (var app in Directory.EnumerateDirectories(dir, "*.app"))
            {
                string name = Path.GetFileNameWithoutExtension(app);
                try
                {
                    if (fm != IntPtr.Zero && ObjC.Str(ObjC.Send(fm, ObjC.Sel("displayNameAtPath:"), ObjC.NSString(app))) is { Length: > 0 } dn)
                        name = dn.EndsWith(".app", StringComparison.OrdinalIgnoreCase) ? dn[..^4] : dn;
                }
                catch
                {
                    // Dateiname genügt
                }
                if (seen.Add(name)) list.Add((name, app));
            }
        }
        return list.OrderBy(p => p.Item1, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
}

/// <summary>Lange Listen in scanbare Gruppen teilen (höchstens 7 je Ebene) – wie unter Windows.</summary>
public static class ScanLists
{
    public static IReadOnlyList<ScanItem> Chunked(IReadOnlyList<ScanItem> items, int maxLeaf = 7, int maxBranch = 7)
    {
        if (items.Count <= maxLeaf) return items;
        int groups = Math.Min(maxBranch, (int)Math.Ceiling(items.Count / (double)maxLeaf));
        var result = new List<ScanItem>();
        for (int g = 0; g < groups; g++)
        {
            int from = g * items.Count / groups, to = (g + 1) * items.Count / groups;
            var part = items.Skip(from).Take(to - from).ToList();
            if (part.Count == 0) continue;
            result.Add(new ScanItem
            {
                Label = $"{Initial(part[0].Label)} – {Initial(part[^1].Label)}", Speak = $"{part[0].Label} bis {part[^1].Label}",
                Children = () => Chunked(part, maxLeaf, maxBranch),
            });
        }
        return result;
    }

    private static string Initial(string s) => s.Length == 0 ? "?" : s.Length <= 3 ? s : s[..3];
}

/// <summary>Start beim Anmelden: ein LaunchAgent im Benutzerordner (keine Adminrechte).</summary>
public static class MacAutostart
{
    private const string Label = "app.mousescan";
    private static string PlistPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "Library", "LaunchAgents", Label + ".plist");

    public static void Sync(bool enabled)
    {
        try
        {
            if (!enabled)
            {
                if (File.Exists(PlistPath)) File.Delete(PlistPath);
                return;
            }
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return;
            string xml = $"""
                <?xml version="1.0" encoding="UTF-8"?>
                <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
                <plist version="1.0">
                <dict>
                  <key>Label</key><string>{Label}</string>
                  <key>ProgramArguments</key><array><string>{System.Security.SecurityElement.Escape(exe)}</string></array>
                  <key>RunAtLoad</key><true/>
                  <key>ProcessType</key><string>Interactive</string>
                </dict>
                </plist>
                """;
            Directory.CreateDirectory(Path.GetDirectoryName(PlistPath)!);
            if (!File.Exists(PlistPath) || File.ReadAllText(PlistPath) != xml) File.WriteAllText(PlistPath, xml);
        }
        catch
        {
            // Autostart ist Komfort – kein Grund für einen Fehler
        }
    }
}

/// <summary>Töne (wie unter Windows erzeugt) und Sprachausgabe mit den Stimmen von macOS.</summary>
public sealed class MacFeedback : IDisposable
{
    private readonly Dictionary<MouseScan.Core.Scanning.FeedbackKind, string> _files = new();
    private Process? _say;

    public MacFeedback(string soundDir)
    {
        try
        {
            Directory.CreateDirectory(soundDir);
            void Make(MouseScan.Core.Scanning.FeedbackKind k, params (double Freq, int Ms)[] parts)
            {
                var file = Path.Combine(soundDir, $"{k}.wav");
                if (!File.Exists(file)) File.WriteAllBytes(file, Wav(parts));
                _files[k] = file;
            }
            Make(FeedbackKind.Step, (1250, 22));
            Make(FeedbackKind.Select, (880, 40), (1320, 50));
            Make(FeedbackKind.Cancel, (520, 90), (390, 120));
            Make(FeedbackKind.Wake, (660, 70), (880, 70), (1100, 90));
            Make(FeedbackKind.Threshold, (440, 60), (0, 40), (440, 60));
        }
        catch
        {
            // ohne Töne
        }
    }

    public void Play(FeedbackKind kind)
    {
        if (!_files.TryGetValue(kind, out var file)) return;
        try
        {
            var psi = new ProcessStartInfo("/usr/bin/afplay") { UseShellExecute = false };
            psi.ArgumentList.Add(file);
            Process.Start(psi)?.Dispose();
        }
        catch
        {
            // kein Ton
        }
    }

    public void Speak(string text)
    {
        try
        {
            if (_say is { HasExited: false }) _say.Kill();
            _say?.Dispose();
            var psi = new ProcessStartInfo("/usr/bin/say") { UseShellExecute = false };
            psi.ArgumentList.Add(text);
            _say = Process.Start(psi);
        }
        catch
        {
            // keine Ansage
        }
    }

    private static byte[] Wav((double Freq, int Ms)[] parts)
    {
        const int rate = 22050;
        var samples = new List<short>();
        foreach (var (freq, ms) in parts)
        {
            int n = rate * ms / 1000;
            int fade = Math.Min(n / 4, rate * 5 / 1000);
            for (int i = 0; i < n; i++)
            {
                double env = Math.Min(1.0, Math.Min(i, n - 1 - i) / (double)Math.Max(1, fade));
                double amp = freq <= 0 ? 0 : 0.22;
                samples.Add((short)(Math.Sin(2 * Math.PI * freq * i / rate) * env * amp * short.MaxValue));
            }
        }
        var ms2 = new MemoryStream();
        using (var w = new BinaryWriter(ms2, System.Text.Encoding.ASCII, leaveOpen: true))
        {
            int dataLen = samples.Count * 2;
            w.Write("RIFF"u8); w.Write(36 + dataLen); w.Write("WAVE"u8);
            w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
            w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write("data"u8); w.Write(dataLen);
            foreach (var s in samples) w.Write(s);
        }
        return ms2.ToArray();
    }

    public void Dispose()
    {
        try { if (_say is { HasExited: false }) _say.Kill(); } catch { }
        _say?.Dispose();
    }
}
