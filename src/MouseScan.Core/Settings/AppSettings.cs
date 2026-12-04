using System.Text.Json;
using System.Text.Json.Serialization;
using MouseScan.Core.Scanning;

namespace MouseScan.Core.Settings;

/// <summary>
/// Alle Einstellungen von Mouse Scan. Wird als JSON unter %APPDATA%\MouseScan\settings.json gespeichert.
/// Neue Felder immer mit sinnvollem Standardwert anlegen – alte Dateien bleiben so lesbar.
/// </summary>
public sealed class AppSettings
{
    /// <summary>2 = vereinfachtes Bedienkonzept (zwei Bedienarten, Linien-Scan als Hauptweg).</summary>
    public const int CurrentSchema = 2;
    public int SchemaVersion { get; set; } = CurrentSchema;
    public SwitchSettings Switch { get; set; } = new();
    public TimingSettings Timing { get; set; } = new();
    public KeyboardSettings Keyboard { get; set; } = new();
    public MouseSettings Mouse { get; set; } = new();
    public FeedbackSettings Feedback { get; set; } = new();
    public GeneralSettings General { get; set; } = new();
    public UpdateSettings Update { get; set; } = new();

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        // Reihenfolge wichtig: Der Stil-Konverter muss vor dem allgemeinen Enum-Konverter stehen, sonst scheitern alte Dateien.
        Converters = { new MouseScan.Core.Scanning.InteractionStyleConverter(), new JsonStringEnumConverter() },
    };

    public static AppSettings Load(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var text = File.ReadAllText(path);
                var s = JsonSerializer.Deserialize<AppSettings>(text, JsonOptions);
                if (s != null)
                {
                    // Dateien älterer Versionen tragen keine oder eine kleinere Schema-Nummer.
                    using var doc = JsonDocument.Parse(text, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                    int schema = doc.RootElement.TryGetProperty("SchemaVersion", out var v) && v.TryGetInt32(out int n) ? n : 1;
                    s.SchemaVersion = schema;
                    return s.Normalize();
                }
            }
        }
        catch (Exception)
        {
            // Defekte Datei sichern statt den Nutzer auszusperren.
            try { File.Copy(path, path + ".defekt", overwrite: true); } catch { /* egal */ }
        }
        return new AppSettings();
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonOptions));
        File.Move(tmp, path, overwrite: true);
    }

    public AppSettings Clone() =>
        JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(this, JsonOptions), JsonOptions)!;

    /// <summary>Hält Werte in sicheren Grenzen, damit eine Fehleingabe die Bedienung nicht unmöglich macht.</summary>
    public AppSettings Normalize()
    {
        Switch ??= new(); Timing ??= new(); Keyboard ??= new(); Mouse ??= new();
        Feedback ??= new(); General ??= new(); Update ??= new();
        if (SchemaVersion < CurrentSchema)
        {
            // Ältere Datei: Bedienart und Durchläufe auf die neuen Vorgaben – Taster und Tempo bleiben.
            var d = new TimingSettings();
            Timing.Style = d.Style;
            Timing.Loops = d.Loops;
            Timing.TapMaxMs = Math.Max(Timing.TapMaxMs, d.TapMaxMs);
            SchemaVersion = CurrentSchema;
        }
        Timing.StepMs = Math.Clamp(Timing.StepMs, 250, 10000);
        Timing.TapMaxMs = Math.Clamp(Timing.TapMaxMs, 150, 3000);
        Timing.Loops = Math.Clamp(Timing.Loops, 1, 10);
        Timing.DebounceMs = Math.Clamp(Timing.DebounceMs, 0, 500);
        // Der Mindestdruck muss kürzer bleiben als ein „kurzes Tippen“, sonst wäre Feld 0 nicht erreichbar.
        int pressLimit = Timing.Style == InteractionStyle.Wortampel ? Timing.TapMaxMs - 50 : 1200;
        Timing.MinPressMs = Math.Clamp(Timing.MinPressMs, 0, pressLimit);
        // 0 = die Halte-Geste zum Ausblenden ist aus. Sonst nie so kurz, dass sie beim normalen Bedienen auslöst.
        if (Timing.HideHoldMs > 0) Timing.HideHoldMs = Math.Clamp(Timing.HideHoldMs, 1500, 15000);
        Timing.CancelHoldMs = Math.Clamp(Timing.CancelHoldMs, 2000, 15000);
        Timing.IgnoreRepeatMs = Math.Clamp(Timing.IgnoreRepeatMs, 0, 1500);
        Timing.FirstItemExtraMs = Math.Clamp(Timing.FirstItemExtraMs, 0, 3000);
        Timing.RepeatDelayMs = Math.Clamp(Timing.RepeatDelayMs, 200, 3000);
        Timing.RepeatIntervalMs = Math.Clamp(Timing.RepeatIntervalMs, 80, 2000);
        // Mehr als ein halber Takt Ausgleich würde fast immer das vorige Feld treffen.
        Timing.ReactionGraceMs = Math.Clamp(Timing.ReactionGraceMs, 0, Timing.StepMs / 2);
        Mouse.SweepSeconds = Math.Clamp(Mouse.SweepSeconds, 1.5, 60);
        Mouse.FineSpeedFactor = Math.Clamp(Mouse.FineSpeedFactor, 0.05, 1);
        Mouse.MagnetRadiusPx = Math.Clamp(Mouse.MagnetRadiusPx, 0, 60);
        Mouse.ScrollNotches = Math.Clamp(Mouse.ScrollNotches, 1, 12);
        Keyboard.HeightPercent = Math.Clamp(Keyboard.HeightPercent, 20, 70);
        Keyboard.MaxSuggestions = Math.Clamp(Keyboard.MaxSuggestions, 1, 6);
        Keyboard.CharStepPercent = Math.Clamp(Keyboard.CharStepPercent, 30, 100);
        return this;
    }
}

public enum SwitchSourceKind { Keyboard, MouseButton, Gamepad }
public enum MouseButtonKind { Left, Right, Middle, X1, X2 }
public enum StartMode { Mouse, Keyboard }

public sealed class SwitchSettings
{
    public SwitchSourceKind Source { get; set; } = SwitchSourceKind.Keyboard;
    /// <summary>Windows Virtual-Key-Code. Standard: Leertaste (0x20) – die meisten USB-Tasterinterfaces senden Leertaste oder Enter.</summary>
    public int VirtualKey { get; set; } = 0x20;
    public string DisplayName { get; set; } = "Leertaste";
    public MouseButtonKind MouseButton { get; set; } = MouseButtonKind.Middle;
    /// <summary>XInput-Bitmaske, Standard: A-Taste (0x1000). Passt z. B. zum Xbox Adaptive Controller.</summary>
    public int GamepadButtonMask { get; set; } = 0x1000;
    /// <summary>Tastersignal nicht an andere Programme weitergeben (sonst tippt der Taster z. B. Leerzeichen).</summary>
    public bool SuppressSwitchInput { get; set; } = true;
    /// <summary>Simulierte Tastendrücke anderer Programme (z. B. EyeCommander, Kamera-Schalter) als Taster akzeptieren.</summary>
    public bool AcceptInjected { get; set; } = true;
    /// <summary>Lokale Schnittstelle (Named Pipe) für andere Programme aktivieren.</summary>
    public bool EnablePipe { get; set; } = true;
}

public sealed class TimingSettings
{
    /// <summary>Bedienart – siehe <see cref="InteractionStyle"/>.</summary>
    public InteractionStyle Style { get; set; } = InteractionStyle.Wortampel;

    /// <summary>Scan-Takt: so lange bleibt jedes Feld markiert.</summary>
    public int StepMs { get; set; } = 1000;
    /// <summary>Zusatzzeit für das erste Feld einer Ebene – Zeit zum Orientieren.</summary>
    public int FirstItemExtraMs { get; set; } = 400;
    /// <summary>„Kurz tippen“: So lange bleibt nach dem Drücken das erste Feld (Feld 0) markiert. Wer in dieser Zeit
    /// wieder loslässt, wählt es – Klicken im Klick-Modus, Befehle beim Schreiben.</summary>
    public int TapMaxMs { get; set; } = 500;
    /// <summary>Linien-Scan: so lange bei stehender Linie halten bricht ab (statt zu klicken).</summary>
    public int CancelHoldMs { get; set; } = 4000;
    /// <summary>Prellunterdrückung: Signalwechsel müssen so lange stabil sein.</summary>
    public int DebounceMs { get; set; } = 25;
    /// <summary>Mindestdruckdauer: kürzere Berührungen werden ignoriert (Tremor, Spastik).</summary>
    public int MinPressMs { get; set; } = 0;
    /// <summary>Wiederholsperre: erneutes Drücken kurz nach dem Loslassen wird ignoriert (Nachzucken).</summary>
    public int IgnoreRepeatMs { get; set; } = 150;
    /// <summary>Wie oft eine von selbst laufende Ebene durchläuft, bevor sie sich ohne Auswahl schließt.</summary>
    public int Loops { get; set; } = 2;
    /// <summary>Reaktionsausgleich: Auswahl kurz nach einem Weiterschalten zählt noch für das vorige Feld.</summary>
    public int ReactionGraceMs { get; set; } = 120;
    public int RepeatDelayMs { get; set; } = 700;
    public int RepeatIntervalMs { get; set; } = 350;
    /// <summary>
    /// Ausblenden per Taster: so lange weiter halten, nachdem beim Halten alles durchgelaufen ist (0 = aus).
    /// „Nur Tippen“: so lange aus dem Ruhezustand halten. Eingeblendet wird mit dem nächsten Drücken.
    /// </summary>
    public int HideHoldMs { get; set; } = 3000;
}

public enum ColorPalette { Classic, ColorBlindSafe }
public enum ThemeKind { Dark, Light }

public sealed class KeyboardSettings
{
    public string LayoutId { get; set; } = "wortampel-abc";
    /// <summary>Klassisch = Grün/Gelb/Rot/Grün (wie die Papier-Wortampel), sonst farbenblind-sichere Palette.</summary>
    public ColorPalette Palette { get; set; } = ColorPalette.Classic;
    /// <summary>Tastenbeschriftung immer in Großbuchstaben (ändert sich nicht mit der Groß-/Kleinschreibung).</summary>
    public bool UpperCaseLabels { get; set; } = true;
    public bool WordPrediction { get; set; } = true;
    public int MaxSuggestions { get; set; } = 4;
    public bool AutoCapitalize { get; set; } = true;
    /// <summary>Tempo der einzelnen Buchstaben einer Taste: Prozent des Scan-Takts (65 = jeder Buchstabe nur 65 % so lange).</summary>
    public int CharStepPercent { get; set; } = 65;
    public bool DockTop { get; set; } = false;
    public int HeightPercent { get; set; } = 34;
    /// <summary>Bildschirmplatz reservieren (wie die Taskleiste), damit Fenster und Eingabefelder sichtbar bleiben.</summary>
    public bool ReserveScreenSpace { get; set; } = true;
    /// <summary>Nach einem Klick in ein Textfeld automatisch zur Tastatur wechseln.</summary>
    public bool AutoOpenOnTextField { get; set; } = true;
    /// <summary>Nach Enter zurück zum Klicken, wenn danach kein Eingabefeld mehr aktiv ist (z. B. nach einer Suche).</summary>
    public bool AutoReturnAfterEnter { get; set; } = true;
}

public sealed class MouseSettings
{
    /// <summary>Sekunden, die eine Scanlinie für einmal über den ganzen Bildschirm braucht.</summary>
    public double SweepSeconds { get; set; } = 7;
    /// <summary>Steht die Linie und der Taster bleibt gedrückt, läuft sie langsam zurück: Tempo relativ zum normalen Lauf.</summary>
    public double FineSpeedFactor { get; set; } = 0.25;
    public int LineThickness { get; set; } = 6;
    /// <summary>Ziel-Magnet: Knöpfe, Links und Felder knapp neben dem gewählten Punkt werden sicher getroffen.</summary>
    public bool TargetMagnet { get; set; } = true;
    /// <summary>Umkreis des Ziel-Magneten in Pixeln.</summary>
    public int MagnetRadiusPx { get; set; } = 16;
    /// <summary>Scroll-Modus: So weit bewegt ein Schritt die Seite (Rasten des Mausrads, 4 ≈ eine halbe Bildschirmseite).</summary>
    public int ScrollNotches { get; set; } = 4;
}

public sealed class FeedbackSettings
{
    public bool Sounds { get; set; } = true;
    public bool Speech { get; set; } = false;
    public bool ShowHints { get; set; } = true;
}

public sealed class GeneralSettings
{
    public StartMode StartMode { get; set; } = StartMode.Mouse;
    public ThemeKind Theme { get; set; } = ThemeKind.Dark;
    /// <summary>Pause (Strg+Alt+P) endet automatisch nach so vielen Minuten – niemand bleibt ausgesperrt.</summary>
    public int AutoResumeMinutes { get; set; } = 15;
    public bool Autostart { get; set; } = false;
    /// <summary>Startet ein Programm im Vollbild (Film, Präsentation, Spiel), blendet sich Mouse Scan einmal von selbst aus.</summary>
    public bool HideOnFullscreen { get; set; } = true;
    public bool FirstRunDone { get; set; } = false;
}

public sealed class UpdateSettings
{
    public bool Enabled { get; set; } = true;
    /// <summary>GitHub-Repository für Updates. Leer = Standard aus dem Build (CI setzt das).</summary>
    public string RepoUrl { get; set; } = "";
    public bool Prerelease { get; set; } = false;
}
