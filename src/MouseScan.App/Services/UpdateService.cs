using System.Reflection;
using MouseScan.Core.Settings;
using Velopack;
using Velopack.Sources;

namespace MouseScan.App.Services;

/// <summary>
/// Automatische Updates über GitHub Releases (Velopack).
/// Updates werden im Hintergrund geladen und erst beim nächsten Beenden/Start installiert –
/// eine Person, die gerade mit dem Taster arbeitet, wird nie unterbrochen.
/// </summary>
internal static class UpdateService
{
    public static string CurrentVersion =>
        typeof(UpdateService).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            .Split('+')[0] ?? "0.0.0";

    /// <summary>Standard-Repository, das beim CI-Build eingebrannt wird.</summary>
    public static string BuiltInRepoUrl =>
        typeof(UpdateService).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "UpdateRepoUrl")?.Value ?? "";

    public static string EffectiveRepoUrl(AppSettings s) =>
        !string.IsNullOrWhiteSpace(s.Update.RepoUrl) ? s.Update.RepoUrl.Trim() : BuiltInRepoUrl;

    /// <returns>Meldung für die Oberfläche, oder null wenn es nichts zu melden gibt.</returns>
    public static async Task<string?> CheckAndDownloadAsync(AppSettings s, bool interactive)
    {
        var repo = EffectiveRepoUrl(s);
        if (!s.Update.Enabled && !interactive) return null;
        if (string.IsNullOrWhiteSpace(repo))
            return interactive ? "Keine Update-Quelle eingetragen (Einstellungen → Allgemein)." : null;

        try
        {
            var mgr = new UpdateManager(new GithubSource(repo, null, s.Update.Prerelease));
            if (!mgr.IsInstalled)
                return interactive ? "Entwicklungsversion – Updates gibt es nur in der installierten Version." : null;

            var info = await mgr.CheckForUpdatesAsync();
            if (info == null)
                return interactive ? $"Mouse Scan ist aktuell (Version {CurrentVersion})." : null;

            await mgr.DownloadUpdatesAsync(info);
            // Installation beim Beenden, danach automatisch neu starten.
            mgr.WaitExitThenApplyUpdates(info.TargetFullRelease, silent: true, restart: true);
            Log.Info($"Update {info.TargetFullRelease.Version} geladen, wird beim Beenden installiert.");
            return $"Update {info.TargetFullRelease.Version} ist bereit und wird beim nächsten Neustart von Mouse Scan installiert.";
        }
        catch (Exception ex)
        {
            Log.Error("Update-Prüfung", ex);
            return interactive ? "Update-Prüfung fehlgeschlagen: " + ex.Message : null;
        }
    }
}
