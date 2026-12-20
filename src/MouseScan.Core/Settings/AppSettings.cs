using System.Text.Json;
using System.Text.Json.Serialization;
using MouseScan.Core.Mouse;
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
    public TempoSettings Tempo { get; set; } = new();
    public MenuSettings Menus { get; set; } = new();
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
        Tempo ??= new(); Menus ??= new();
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
        Mouse.AimWaitSeconds = Math.Clamp(Mouse.AimWaitSeconds, 5, 120);
        Keyboard.HeightPercent = Math.Clamp(Keyboard.HeightPercent, 20, 70);
        // Das Layout „nach Häufigkeit“ gibt es nicht mehr; QWERTZ ist eine eigene Tastaturart.
        if (Keyboard.LayoutId is "wortampel-haeufigkeit" or "qwertz" or null or "") Keyboard.LayoutId = "wortampel-abc";
        if (!Enum.IsDefined(Keyboard.Kind)) Keyboard.Kind = KeyboardKind.Wortampel;
        Keyboard.Morse ??= new();
        Keyboard.Morse.PauseMs = Math.Clamp(Keyboard.Morse.PauseMs, 400, 5000);
        // Erst muss ein Strich möglich sein, dann kommen die Befehle – mit deutlichem Abstand.
        Keyboard.Morse.CommandHoldMs = Math.Clamp(Keyboard.Morse.CommandHoldMs, Timing.TapMaxMs + 500, 8000);
        if (Keyboard.Morse.WordPauseMs > 0)
            Keyboard.Morse.WordPauseMs = Math.Clamp(Keyboard.Morse.WordPauseMs, Keyboard.Morse.PauseMs + 800, 15000);
        Keyboard.MaxSuggestions = Math.Clamp(Keyboard.MaxSuggestions, 1, 6);
        Keyboard.CharStepPercent = Math.Clamp(Keyboard.CharStepPercent, TempoSettings.Min, TempoSettings.Max);
        Tempo.MenuPercent = TempoSettings.Clamp(Tempo.MenuPercent);
        Tempo.ChoicePercent = TempoSettings.Clamp(Tempo.ChoicePercent);
        Tempo.ListPercent = TempoSettings.Clamp(Tempo.ListPercent);
        Tempo.RowPercent = TempoSettings.Clamp(Tempo.RowPercent);
        Tempo.KeyPercent = TempoSettings.Clamp(Tempo.KeyPercent);
        Menus.Normalize();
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

/// <summary>Die drei Arten zu schreiben.</summary>
public enum KeyboardKind
{
    /// <summary>Wortampel: Farbzeilen, Tasten mit mehreren Buchstaben (wie T9), Buchstaben laufen beim Halten.</summary>
    Wortampel,
    /// <summary>QWERTZ: die gewohnte Computertastatur – erst läuft die Reihe, dann die einzelnen Tasten.</summary>
    Qwertz,
    /// <summary>Morse: kurz drücken = Punkt, lang drücken = Strich, eine Pause schreibt den Buchstaben.</summary>
    Morse,
}

public sealed class KeyboardSettings
{
    public KeyboardKind Kind { get; set; } = KeyboardKind.Wortampel;
    /// <summary>Layout der Wortampel (eigene Layouts liegen als JSON im Ordner „layouts“).</summary>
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
    public MorseSettings Morse { get; set; } = new();
}

/// <summary>
/// Morse-Tastatur. Ob ein Druck Punkt oder Strich ist, entscheidet dieselbe Grenze wie überall
/// (<see cref="TimingSettings.TapMaxMs"/>: kürzer = kurz getippt = Punkt).
/// </summary>
public sealed class MorseSettings
{
    /// <summary>So lange Pause nach dem letzten Zeichen, dann wird der Buchstabe geschrieben.</summary>
    public int PauseMs { get; set; } = 1200;
    /// <summary>So lange gedrückt halten, dann laufen die Befehle (Leerzeichen, Löschen …).</summary>
    public int CommandHoldMs { get; set; } = 1600;
    /// <summary>Wortpause: so lange nach dem letzten Zeichen, dann folgt von selbst ein Leerzeichen. 0 = aus.</summary>
    public int WordPauseMs { get; set; } = 3500;
    /// <summary>Unbekannte Wörter am Wortende durch das wahrscheinlich gemeinte ersetzen („Löschen“ nimmt es zurück).</summary>
    public bool AutoCorrect { get; set; } = true;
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
    /// <summary>
    /// Wann die Klickart gewählt wird.
    /// true = nach dem Zielen: Nach der zweiten Linie steht das Ziel, der Mauszeiger bleibt dort. Der nächste Druck
    /// entscheidet – kurz: Linksklick, gedrückt halten: Rechtsklick · Doppelklick · Ziehen … laufen, Loslassen nimmt.
    /// false = vorher: Die Klickart kommt aus dem Menü, nach der zweiten Linie wird sofort geklickt (ein Druck weniger).
    /// </summary>
    public bool ClickChoice { get; set; } = true;
    /// <summary>„Ziel steht“: So lange wartet Mouse Scan auf den Druck für die Klick-Auswahl. Danach wird nicht
    /// geklickt; der Mauszeiger bleibt, wo er ist.</summary>
    public int AimWaitSeconds { get; set; } = 20;
    /// <summary>Der Mauszeiger folgt der zweiten Linie – Webseiten und Programme zeigen so, was unter dem Zeiger liegt
    /// (Hover: Vorschaubilder, Menüs, Bedienleisten von Videos).</summary>
    public bool HoverFollow { get; set; } = true;
}

/// <summary>
/// Tempo je Bereich: wie lange ein Feld markiert bleibt, in Prozent des Scan-Takts (100 = Grundtempo, kleiner = schneller).
/// Die Buchstaben einer Taste stehen aus älteren Versionen unter <see cref="KeyboardSettings.CharStepPercent"/>,
/// die Linien unter <see cref="MouseSettings.SweepSeconds"/>.
/// </summary>
public sealed class TempoSettings
{
    public const int Min = 30, Max = 200;
    public static int Clamp(int percent) => Math.Clamp(percent, Min, Max);

    /// <summary>Hauptauswahl: Klicken · Scrollen · Schreiben … und die Auswahl im Scroll-Modus.</summary>
    public int MenuPercent { get; set; } = 100;
    /// <summary>Klick-Auswahl am Ziel: Linksklick · Rechtsklick · Doppelklick …</summary>
    public int ChoicePercent { get; set; } = 100;
    /// <summary>Listen, die von selbst laufen: „Mehr …“, Fenster, Programme, Befehle und Wörter beim Schreiben.</summary>
    public int ListPercent { get; set; } = 100;
    /// <summary>Tastatur: die Farbzeilen.</summary>
    public int RowPercent { get; set; } = 100;
    /// <summary>Tastatur: die Tasten einer Zeile.</summary>
    public int KeyPercent { get; set; } = 100;
}

/// <summary>
/// Welche Einträge die Menüs zeigen und in welcher Reihenfolge (Kennungen aus <see cref="MenuCatalog"/>).
/// Fest sind nur: „Klicken“ als erstes Feld der Hauptauswahl, „Mehr …“ als letztes und „Linksklick“ als erstes
/// Feld der Klick-Auswahl – damit kurzes Tippen immer dasselbe bedeutet.
/// </summary>
public sealed class MenuSettings
{
    public const int MaxMain = 9, MaxMore = 14, MaxChoice = 6;

    /// <summary>Hauptauswahl im Klick-Modus (läuft beim Halten).</summary>
    public List<string> Main { get; set; } = MenuCatalog.DefaultMain.ToList();
    /// <summary>„Mehr …“ (läuft von selbst).</summary>
    public List<string> More { get; set; } = MenuCatalog.DefaultMore.ToList();
    /// <summary>Klick-Auswahl nach „Linksklick“.</summary>
    public List<string> Choice { get; set; } = MenuCatalog.DefaultChoice.ToList();

    /// <summary>Unbekannte und doppelte Einträge entfernen; die Einrichtung bleibt immer erreichbar.</summary>
    public void Normalize()
    {
        Main = Clean(Main, MenuCatalog.DefaultMain, MenuCatalog.IsAction, MaxMain);
        More = Clean(More, MenuCatalog.DefaultMore, MenuCatalog.IsAction, MaxMore).Where(id => !Main.Contains(id)).ToList();
        Choice = Clean(Choice, MenuCatalog.DefaultChoice, MenuCatalog.IsClick, MaxChoice);
        // Ohne „Einrichten“ ließe sich mit dem Taster nichts mehr zurückstellen.
        if (!Main.Contains(MenuCatalog.Setup) && !More.Contains(MenuCatalog.Setup))
        {
            if (More.Count >= MaxMore) More.RemoveAt(More.Count - 1);
            More.Add(MenuCatalog.Setup);
        }
    }

    private static List<string> Clean(List<string>? ids, IReadOnlyList<string> fallback, Func<string, bool> known, int max) =>
        (ids ?? fallback.ToList()).Where(id => id != null && known(id)).Distinct().Take(max).ToList();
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
