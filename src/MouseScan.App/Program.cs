using MouseScan.App.Services;
using Velopack;

namespace MouseScan.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Muss als Erstes laufen: Velopack behandelt hier Installation, Updates und Deinstallation.
        VelopackApp.Build()
            .OnBeforeUninstallFastCallback(_ => Autostart.Set(false))
            .Run();

        // Signal an eine laufende Instanz senden: MouseScan.exe --signal tap|down|up|pause|settings|mouse|keyboard|sleep
        if (args.Length >= 2 && args[0] == "--signal")
            return PipeBridge.Send(args[1]) ? 0 : 1;

        // Bilder aller Ansichten erzeugen (Doku, visuelle Prüfung): MouseScan.exe --screenshots <Ordner>
        if (args.Length >= 2 && args[0] == "--screenshots")
        {
            var shotApp = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
            shotApp.Startup += (_, _) =>
            {
                try { Screenshots.Generate(args[1]); }
                catch (Exception ex) { Log.Error("Screenshots", ex); }
                shotApp.Shutdown();
            };
            return shotApp.Run();
        }

        using var mutex = new Mutex(true, @"Local\MouseScan.SingleInstance", out bool first);
        if (!first)
        {
            // Läuft schon → Einstellungen der laufenden Instanz öffnen.
            PipeBridge.Send("settings");
            return 0;
        }

        var app = new App();
        return app.Run();
    }
}
