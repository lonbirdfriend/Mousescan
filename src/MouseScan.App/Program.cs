using MouseScan.App.Services;
using Velopack;

namespace MouseScan.App;

internal static class Program
{
    private const string SingleInstanceName = @"Local\MouseScan.SingleInstance";

    [STAThread]
    public static int Main(string[] args)
    {
        // Signal an eine laufende Instanz senden:
        // MouseScan.exe --signal tap|down|up|pause|settings|setup|mouse|keyboard|sleep|quit
        // Steht bewusst vor Velopack: Ein Signal darf nie ein wartendes Update anstoßen – das würde das laufende
        // Mouse Scan mitten in der Bedienung beenden (ein Taster kann über genau diesen Weg angebunden sein).
        if (args.Length >= 2 && args[0] == "--signal")
            return PipeBridge.Send(args[1]) ? 0 : 1;

        bool screenshots = args.Length >= 2 && args[0] is "--screenshots" or "--keyboard-preview" or "--trailer" or "--trailer-stills";
        // Aufrufe des Installers/Updaters (--veloapp-install, --veloapp-updated, …) sind kein Programmstart.
        bool hook = args.Any(a => a.StartsWith("--veloapp-", StringComparison.OrdinalIgnoreCase));

        Mutex? mutex = null;
        bool first = false;
        if (!hook && !screenshots) mutex = new Mutex(true, SingleInstanceName, out first);
        try
        {
            // Velopack behandelt hier Installation, Updates und Deinstallation. Ein bereits geladenes Update wird
            // an dieser Stelle installiert (danach startet Mouse Scan neu) – aber nur beim echten Programmstart,
            // nicht wenn Mouse Scan schon läuft.
            VelopackApp.Build()
                .SetAutoApplyOnStartup(first)
                .OnBeforeUninstallFastCallback(_ => Autostart.Set(false))
                .Run();
            if (hook) return 0;   // Velopack beendet solche Aufrufe selbst; falls nicht, hier nichts starten

            // Bilder aller Ansichten erzeugen (Doku, visuelle Prüfung): MouseScan.exe --screenshots <Ordner>
            if (screenshots)
            {
                var shotApp = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
                shotApp.Startup += (_, _) =>
                {
                    // Trailer: MouseScan.exe --trailer <datei.mp4> (braucht ffmpeg im PATH; den Ton legt build/trailer.ps1 darüber)
                    // Einzelbilder daraus zum Prüfen: MouseScan.exe --trailer-stills <Ordner> 1.5,9,…
                    // Eigene Tastatur prüfen und als Bild zeigen: MouseScan.exe --keyboard-preview datei.json ordner
                    try
                    {
                        if (args[0] == "--trailer") Trailer.Render(args[1]);
                        else if (args[0] == "--trailer-stills")
                            Trailer.Stills(args[1], args[2].Split(',').Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)));
                        else if (args[0] == "--keyboard-preview") Screenshots.KeyboardPreview(args[1], args.Length > 2 ? args[2] : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[1]))!, "vorschau"));
                        else Screenshots.Generate(args[1]);
                    }
                    catch (Exception ex) { Log.Error("Screenshots", ex); }
                    shotApp.Shutdown();
                };
                return shotApp.Run();
            }

            if (!first)
            {
                // Läuft schon → Einstellungen der laufenden Instanz öffnen.
                PipeBridge.Send("settings");
                return 0;
            }

            var app = new App();
            return app.Run();
        }
        finally
        {
            mutex?.Dispose();
        }
    }
}
