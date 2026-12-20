namespace MouseScan.Mac.Services;

internal static class AppPaths
{
    /// <summary>~/Library/Application Support/MouseScan – Einstellungen, gelernte Wörter, eigene Layouts, Logs.
    /// Getrennt vom Programm (/Applications bzw. ~/Applications), damit Updates nichts löschen.</summary>
    public static string DataDir { get; } = OperatingSystem.IsMacOS()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "MouseScan")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MouseScan-Mac");

    public static string SettingsFile => Path.Combine(DataDir, "settings.json");
    public static string UserWordsFile => Path.Combine(DataDir, "woerter.json");
    public static string LayoutsDir => Path.Combine(DataDir, "layouts");
    public static string LogDir => Path.Combine(DataDir, "logs");
}

internal static class Log
{
    private static readonly object Gate = new();

    public static void Info(string msg) => Write("INFO", msg);
    public static void Error(string msg, Exception? ex = null) => Write("FEHLER", ex == null ? msg : $"{msg}: {ex}");

    private static void Write(string level, string msg)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(AppPaths.LogDir);
                var file = Path.Combine(AppPaths.LogDir, $"mousescan-{DateTime.Now:yyyy-MM-dd}.log");
                File.AppendAllText(file, $"{DateTime.Now:HH:mm:ss.fff} [{level}] {msg}{Environment.NewLine}");
            }
        }
        catch
        {
            // Protokoll ist Hilfe, nie Ursache eines Fehlers.
        }
    }
}
