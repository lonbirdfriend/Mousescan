using System.Diagnostics;

namespace MouseScan.App.Services;

/// <summary>Startet das bisherige Steuerprogramm (siehe <see cref="MouseScan.Core.Settings.GeneralSettings.FallbackProgram"/>).</summary>
internal static class FallbackProgram
{
    /// <returns><c>null</c> bei Erfolg, sonst der Grund (Datei fehlt, Start abgelehnt …).</returns>
    public static Exception? Start(string path)
    {
        try
        {
            if (!File.Exists(path)) return new FileNotFoundException("Programm nicht gefunden", path);
            var start = new ProcessStartInfo(path) { UseShellExecute = true };
            // Manche ältere Programme suchen ihre Dateien im Arbeitsordner; Verknüpfungen bringen ihren eigenen mit.
            if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) start.WorkingDirectory = Path.GetDirectoryName(path)!;
            using var p = Process.Start(start);
            return null;
        }
        catch (Exception ex) { return ex; }
    }
}
