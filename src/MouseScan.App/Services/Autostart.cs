using Microsoft.Win32;
using MouseScan.Core.Setup;

namespace MouseScan.App.Services;

/// <summary>Autostart pro Benutzer über HKCU\...\Run (keine Adminrechte nötig).</summary>
internal static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "MouseScan";

    public static bool IsEnabled() => Registered() != null;

    private static string? Registered()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue(ValueName) as string;
        }
        catch { return null; }
    }

    /// <summary>
    /// Bringt den Eintrag mit der Einstellung in Einklang. Zeigt er auf eine andere Kopie von Mouse Scan, wird er
    /// nur umgestellt, wenn diese nicht mehr existiert oder wenn hier die installierte Version läuft – eine
    /// Entwicklungs- oder USB-Stick-Kopie nimmt der Installation den Autostart nicht weg.
    /// </summary>
    public static void Sync(bool enabled)
    {
        var registered = Registered();
        if (!enabled)
        {
            if (registered != null) Set(false);
            return;
        }
        var exe = Environment.ProcessPath ?? "";
        var target = AutostartPolicy.ExePath(registered);
        bool targetExists = target != null && File.Exists(target);
        if (!AutostartPolicy.ShouldRewrite(registered, exe, targetExists, IsInstalledCopy(exe))) return;
        Set(true);
        Log.Info($"Autostart eingetragen: {exe}");
    }

    /// <summary>Der Installer legt Mouse Scan unter %LOCALAPPDATA%\MouseScan ab.</summary>
    private static bool IsInstalledCopy(string exe)
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MouseScan") + Path.DirectorySeparatorChar;
        return exe.StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }

    public static void Set(bool enabled)
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled)
            {
                // Bei Velopack-Installation zeigt ProcessPath auf ...\MouseScan\current\MouseScan.exe –
                // dieser Pfad bleibt über Updates hinweg gleich.
                k.SetValue(ValueName, AutostartPolicy.Command(Environment.ProcessPath ?? ""));
            }
            else if (k.GetValue(ValueName) != null)
            {
                k.DeleteValue(ValueName);
            }
        }
        catch (Exception ex)
        {
            Log.Error("Autostart setzen", ex);
        }
    }
}
