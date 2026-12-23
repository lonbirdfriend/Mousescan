using Avalonia;
using MouseScan.Mac.Platform;
using MouseScan.Mac.Services;
using Velopack;

namespace MouseScan.Mac;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Bilder aller Ansichten erzeugen (Doku, visuelle Prüfung – geht auch unter Windows): MouseScan --screenshots <Ordner>
        // Eigene Tastatur prüfen und als Bilder zeigen: MouseScan --keyboard-preview datei.json <Ordner>
        bool preview = args.Length >= 3 && args[0] == "--keyboard-preview";
        if (preview || (args.Length >= 2 && args[0] == "--screenshots"))
        {
            try
            {
                return AppBuilder.Configure(() => preview ? new ScreenshotApp(args[2], args[1]) : new ScreenshotApp(args[1]))
                    .UsePlatformDetect()
                    .LogToTrace()
                    .StartWithClassicDesktopLifetime(args, Avalonia.Controls.ShutdownMode.OnExplicitShutdown);
            }
            catch (Exception ex)
            {
                Log.Error("Screenshots", ex);
                Console.Error.WriteLine(ex);
                return 1;
            }
        }

        // Velopack behandelt hier Installation, Updates und Deinstallation. Ein bereits geladenes Update wird
        // an dieser Stelle installiert (danach startet Mouse Scan neu).
        VelopackApp.Build().Run();

        // Andere Programme: MouseScan --signal tap | down | up | pause | settings | setup | mouse | keyboard | sleep | quit
        if (args.Length >= 2 && args[0] == "--signal")
            return PipeBridge.Send(args[1].Trim().ToLowerInvariant()) ? 0 : 2;

        // Nur einmal: Die Sperre gibt macOS beim Beenden (auch nach einem Absturz) von selbst frei.
        FileStream? instance;
        try
        {
            Directory.CreateDirectory(AppPaths.DataDir);
            instance = new FileStream(Path.Combine(AppPaths.DataDir, "laeuft.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            // Läuft schon → Einstellungen der laufenden Instanz öffnen.
            PipeBridge.Send("settings");
            return 0;
        }

        using (instance)
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>Wird auch vom Avalonia-Designer benutzt.</summary>
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<MacApp>()
        .UsePlatformDetect()
        .With(new MacOSPlatformOptions { ShowInDock = false })
        .LogToTrace();
}
