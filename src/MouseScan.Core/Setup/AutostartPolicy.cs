namespace MouseScan.Core.Setup;

/// <summary>
/// Regeln für den Autostart-Eintrag (Windows: „Run“-Schlüssel des Benutzers). Hier steht nur die Entscheidung –
/// das Lesen und Schreiben der Registrierung macht die App.
/// </summary>
public static class AutostartPolicy
{
    /// <summary>Befehlszeile, die beim Anmelden ausgeführt wird.</summary>
    public static string Command(string exePath) => $"\"{exePath}\" --autostart";

    /// <summary>Pfad der Programmdatei aus einer eingetragenen Befehlszeile (null, wenn nichts Brauchbares dasteht).</summary>
    public static string? ExePath(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        command = command.Trim();
        if (command[0] == '"')
        {
            int end = command.IndexOf('"', 1);
            return end > 1 ? command[1..end] : null;
        }
        int space = command.IndexOf(' ');
        return space < 0 ? command : command[..space];
    }

    /// <summary>
    /// Soll der Eintrag (neu) geschrieben werden, wenn der Autostart eingeschaltet ist?
    /// </summary>
    /// <param name="registered">eingetragene Befehlszeile oder null</param>
    /// <param name="currentExe">Programmdatei der laufenden Kopie</param>
    /// <param name="registeredExists">gibt es die eingetragene Programmdatei noch?</param>
    /// <param name="currentIsInstalled">läuft gerade die installierte Version (nicht Entwicklungs-/USB-Kopie)?</param>
    public static bool ShouldRewrite(string? registered, string currentExe, bool registeredExists, bool currentIsInstalled)
    {
        if (string.IsNullOrWhiteSpace(currentExe)) return false;
        var target = ExePath(registered);
        if (target == null) return true;                                                    // nichts eingetragen
        if (string.Equals(target, currentExe, StringComparison.OrdinalIgnoreCase)) return false;  // stimmt schon
        if (!registeredExists) return true;                                                 // Ziel gibt es nicht mehr
        return currentIsInstalled;                                                          // Installation gewinnt
    }
}
