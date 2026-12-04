using System.Reflection;
using MouseScan.Core.Settings;
using Velopack;
using Velopack.Sources;

namespace MouseScan.App.Services;

/// <summary>
/// Automatische Updates (Velopack). Quelle ist ein GitHub-Repository (Releases) oder – für Einrichtungen ohne
/// GitHub-Zugang und zum Testen – ein Ordner bzw. eine Web-Adresse mit dem Update-Feed.
///
/// Ablauf: Updates werden im Hintergrund geladen und nie mitten in der Bedienung installiert.
/// Installiert wird beim nächsten Start (das erledigt Velopack in <c>Program.Main</c>), beim Beenden über das
/// Menü oder sofort über „Update jetzt installieren“.
/// </summary>
internal static class UpdateService
{
    public static string CurrentVersion =>
        typeof(UpdateService).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            .Split('+')[0] ?? "0.0.0";

    /// <summary>Standard-Quelle, die beim Release-Build eingebrannt wird.</summary>
    public static string BuiltInRepoUrl =>
        typeof(UpdateService).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "UpdateRepoUrl")?.Value ?? "";

    public static string EffectiveRepoUrl(AppSettings s) =>
        !string.IsNullOrWhiteSpace(s.Update.RepoUrl) ? s.Update.RepoUrl.Trim() : BuiltInRepoUrl;

    /// <summary>Version eines geladenen Updates, das auf die Installation wartet (sonst null).</summary>
    public static string? ReadyVersion { get; private set; }

    private static string? _announced;

    internal static bool IsGitHub(string source) =>
        Uri.TryCreate(source, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp)
        && u.Host.EndsWith("github.com", StringComparison.OrdinalIgnoreCase);

    private static UpdateManager? Manager(AppSettings s)
    {
        var source = EffectiveRepoUrl(s);
        if (string.IsNullOrWhiteSpace(source)) return null;
        return IsGitHub(source)
            ? new UpdateManager(new GithubSource(source, null, s.Update.Prerelease))
            : new UpdateManager(source);   // Ordner/Netzlaufwerk oder eigener Webserver
    }

    /// <returns>Meldung für die Oberfläche, oder null wenn es nichts zu melden gibt.</returns>
    public static async Task<string?> CheckAndDownloadAsync(AppSettings s, bool interactive)
    {
        if (!s.Update.Enabled && !interactive) return null;
        try
        {
            var mgr = Manager(s);
            if (mgr == null)
                return interactive ? "Keine Update-Quelle eingetragen (Einstellungen → Allgemein)." : null;
            if (!mgr.IsInstalled)
                return interactive ? "Entwicklungsversion – Updates gibt es nur in der installierten Version." : null;

            var info = await mgr.CheckForUpdatesAsync();
            if (info == null)
            {
                ReadyVersion = mgr.UpdatePendingRestart?.Version.ToString();
                if (ReadyVersion != null)
                    return interactive ? ReadyText(ReadyVersion) : null;
                return interactive ? $"Mouse Scan ist aktuell (Version {CurrentVersion})." : null;
            }

            await mgr.DownloadUpdatesAsync(info);
            string version = info.TargetFullRelease.Version.ToString();
            ReadyVersion = version;
            bool first = _announced != version;
            _announced = version;
            if (first) Log.Info($"Update {version} geladen, wird beim nächsten Start installiert.");
            return interactive || first ? ReadyText(version) : null;
        }
        catch (Exception ex)
        {
            Log.Error("Update-Prüfung", ex);
            return interactive ? "Update-Prüfung fehlgeschlagen: " + ex.Message : null;
        }
    }

    private static string ReadyText(string version) =>
        $"Update {version} ist bereit und wird beim nächsten Start von Mouse Scan installiert.";

    /// <summary>
    /// Beim Beenden über das Menü: ein geladenes Update still installieren, ohne Mouse Scan wieder zu starten.
    /// (Beim Herunterfahren des PCs passiert nichts – dann installiert der nächste Start.)
    /// </summary>
    public static void ApplyOnExit(AppSettings s)
    {
        try
        {
            var mgr = Manager(s);
            if (mgr is not { IsInstalled: true }) return;
            var pending = mgr.UpdatePendingRestart;
            if (pending == null) return;
            mgr.WaitExitThenApplyUpdates(pending, silent: true, restart: false);
            Log.Info($"Update {pending.Version} wird nach dem Beenden installiert.");
        }
        catch (Exception ex)
        {
            Log.Error("Update beim Beenden", ex);
        }
    }

    /// <summary>
    /// Geladenes Update sofort installieren und Mouse Scan neu starten. Kehrt bei Erfolg nicht zurück –
    /// vorher muss alles gespeichert und aufgeräumt sein.
    /// </summary>
    public static bool ApplyNowAndRestart(AppSettings s)
    {
        try
        {
            var mgr = Manager(s);
            if (mgr is not { IsInstalled: true }) return false;
            var pending = mgr.UpdatePendingRestart;
            if (pending == null) return false;
            Log.Info($"Update {pending.Version} wird jetzt installiert.");
            mgr.ApplyUpdatesAndRestart(pending);
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Update installieren", ex);
            return false;
        }
    }
}
