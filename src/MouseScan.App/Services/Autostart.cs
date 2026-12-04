using Microsoft.Win32;

namespace MouseScan.App.Services;

/// <summary>Autostart pro Benutzer über HKCU\...\Run (keine Adminrechte nötig).</summary>
internal static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "MouseScan";

    public static bool IsEnabled()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return k?.GetValue(ValueName) != null;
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
                k.SetValue(ValueName, $"\"{Environment.ProcessPath}\" --autostart");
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
