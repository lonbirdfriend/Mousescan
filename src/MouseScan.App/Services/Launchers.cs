using System.Diagnostics;
using System.Text;
using System.Text.Json;
using MouseScan.App.Interop;
using MouseScan.Core.Scanning;

namespace MouseScan.App.Services;

/// <summary>Hilfen zum Aufteilen langer Listen in scanbare Gruppen (max. 7 Einträge je Ebene).</summary>
internal static class ScanLists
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
            string label = $"{Initial(part[0].Label)} – {Initial(part[^1].Label)}";
            result.Add(new ScanItem
            {
                Label = label, Speak = $"{part[0].Label} bis {part[^1].Label}",
                Children = () => Chunked(part, maxLeaf, maxBranch),
            });
        }
        return result;
    }

    private static string Initial(string s) => s.Length == 0 ? "?" : s.Length <= 3 ? s : s[..3];
}

/// <summary>
/// Programme starten ohne Windows-Startmenü (das Startmenü würde die Mouse-Scan-Overlays verdecken).
/// Liest die Verknüpfungen aus den Startmenü-Ordnern; oft benutzte Programme kommen zuerst.
/// </summary>
internal sealed class ProgramCatalog
{
    private static readonly string[] Skip = { "deinstall", "uninstall", "readme", "liesmich", "hilfe", "help", "handbuch", "manual", "license", "lizenz", "website", "release notes", "documentation" };
    private readonly string _usageFile = Path.Combine(AppPaths.DataDir, "programme.json");
    private Dictionary<string, int> _usage = new();
    private volatile List<(string Name, string Path)>? _cache;
    private DateTime _cacheTime;
    private int _loading;

    public ProgramCatalog()
    {
        try
        {
            if (File.Exists(_usageFile))
                _usage = JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(_usageFile)) ?? new();
        }
        catch { _usage = new(); }
    }

    /// <summary>Liste schon beim Start im Hintergrund einlesen – so öffnet sich „Programme“ später ohne Wartezeit.</summary>
    public void Preload() => RefreshInBackground();

    public IReadOnlyList<ScanItem> Items()
    {
        // Eine ältere Liste wird sofort gezeigt und nebenbei aufgefrischt – die Bedienung wartet nie auf die Festplatte.
        var all = _cache ?? Load();
        if ((DateTime.Now - _cacheTime).TotalMinutes >= 5) RefreshInBackground();
        var items = new List<ScanItem>();
        var frequent = all.Where(p => _usage.ContainsKey(p.Name)).OrderByDescending(p => _usage[p.Name]).Take(6).ToList();
        if (frequent.Count > 0)
            items.Add(new ScanItem { Label = "★ Häufig", Speak = "häufig benutzt", Children = () => frequent.Select(Item).ToList() });
        items.AddRange(ScanLists.Chunked(all.Select(Item).ToList()));
        return items;
    }

    private ScanItem Item((string Name, string Path) p) => new()
    {
        Label = p.Name, Speak = p.Name,
        Execute = () => Launch(p.Name, p.Path),
    };

    private void Launch(string name, string path)
    {
        Log.Info($"Programm starten: {name}");
        _usage[name] = _usage.GetValueOrDefault(name) + 1;
        var usage = JsonSerializer.Serialize(_usage);
        // Starten kann dauern (Virenscanner, Netzlaufwerk) – die Bedienung läuft derweil weiter.
        _ = Task.Run(() =>
        {
            try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
            catch (Exception ex) { Log.Error($"Programm starten: {name}", ex); }
            try
            {
                Directory.CreateDirectory(AppPaths.DataDir);
                File.WriteAllText(_usageFile, usage);
            }
            catch (Exception ex) { Log.Error("Programm-Häufigkeit speichern", ex); }
        });
    }

    private void RefreshInBackground()
    {
        if (Interlocked.Exchange(ref _loading, 1) == 1) return;
        _ = Task.Run(() =>
        {
            try { Load(); }
            catch (Exception ex) { Log.Error("Programme einlesen", ex); }
            finally { Interlocked.Exchange(ref _loading, 0); }
        });
    }

    private List<(string Name, string Path)> Load()
    {
        // Unterordner ohne Zugriff überspringen: Im Startmenü liegen versteckte Verweise („Programme“), die Windows sperrt –
        // ein einziger davon ließ früher das ganze Einlesen scheitern.
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        var dirs = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
        };
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in dirs.Where(Directory.Exists))
        {
            try
            {
                foreach (var f in Directory.EnumerateFiles(d, "*.*", options))
                {
                    var ext = Path.GetExtension(f).ToLowerInvariant();
                    if (ext is not (".lnk" or ".url" or ".appref-ms")) continue;
                    var name = Path.GetFileNameWithoutExtension(f);
                    if (Skip.Any(s => name.Contains(s, StringComparison.OrdinalIgnoreCase))) continue;
                    found.TryAdd(name, f);
                }
            }
            catch (Exception ex) { Log.Error($"Startmenü lesen: {d}", ex); }
        }
        var list = found.OrderBy(kv => kv.Key, StringComparer.CurrentCultureIgnoreCase).Select(kv => (kv.Key, kv.Value)).ToList();
        _cache = list;
        _cacheTime = DateTime.Now;
        return list;
    }
}

/// <summary>Fenster wechseln ohne Alt+Tab: Liste der offenen Fenster, Auswahl holt es nach vorn.</summary>
internal static class WindowSwitcher
{
    public static IReadOnlyList<ScanItem> Items()
    {
        var list = new List<ScanItem>();
        Native.EnumWindows((h, _) =>
        {
            if (!Native.IsWindowVisible(h) || Native.GetWindow(h, Native.GW_OWNER) != IntPtr.Zero) return true;
            long ex = Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE).ToInt64();
            if ((ex & Native.WS_EX_TOOLWINDOW) != 0) return true;
            if (Native.DwmGetWindowAttribute(h, Native.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return true;
            Native.GetWindowThreadProcessId(h, out uint pid);
            if (pid == Environment.ProcessId) return true;
            var sb = new StringBuilder(256);
            Native.GetWindowText(h, sb, sb.Capacity);
            string title = sb.ToString();
            if (string.IsNullOrWhiteSpace(title) || title == "Program Manager") return true;
            var hwnd = h;
            string label = title.Length > 40 ? title[..40] + "…" : title;
            list.Add(new ScanItem { Label = label, Speak = title, Execute = () => Activate(hwnd) });
            return true;
        }, IntPtr.Zero);
        return ScanLists.Chunked(list);
    }

    public static void Activate(IntPtr hwnd)
    {
        if (Native.IsIconic(hwnd)) Native.ShowWindow(hwnd, 9); // SW_RESTORE
        InputInjector.TapAlt();  // hebt die Vordergrund-Sperre von Windows auf
        Native.SetForegroundWindow(hwnd);
        // Fällt das (z. B. bei einem Admin-Fenster im Vordergrund) aus, hilft SwitchToThisWindow meist trotzdem.
        if (Native.GetAncestor(Native.GetForegroundWindow(), Native.GA_ROOT) != hwnd) Native.SwitchToThisWindow(hwnd, true);
    }
}
