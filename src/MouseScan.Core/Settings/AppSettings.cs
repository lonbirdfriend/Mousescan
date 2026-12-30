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
    public const int CurrentSchema = 3;
    public int SchemaVersion { get; set; } = CurrentSchema;
    public SwitchSettings Switch { get; set; } = new();
    /// <summary>Zusätzliche Eingänge: weitere Taster, Joysticks, Stufen, eigene Geräte.</summary>
    public MouseScan.Core.Input.ControllerSettings Controllers { get; set; } = new();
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
        Switch ??= new(); Switch.Device ??= new(); Timing ??= new(); Keyboard ??= new(); Mouse ??= new();
        Tempo ??= new(); Menus ??= new();
        Feedback ??= new(); General ??= new(); Update ??= new();
        if (SchemaVersion < 2)
        {
            // Ältere Datei: Bedienart und Durchläufe auf die neuen Vorgaben – Taster und Tempo bleiben.
            var d = new TimingSettings();
            Timing.Style = d.Style;
            Timing.Loops = d.Loops;
            Timing.TapMaxMs = Math.Max(Timing.TapMaxMs, d.TapMaxMs);
        }
        if (SchemaVersion < 3)
        {
            // Neue Vorgaben: Töne erst auf Wunsch, kein Leerzeichen von selbst beim Morsen.
            Feedback.Sounds = false;
            Keyboard.Morse ??= new();
            if (Keyboard.Morse.WordPauseMs == 3500) Keyboard.Morse.WordPauseMs = 0;
            Mouse ??= new();
            if (Mouse.MagnetRadiusPx == 16) Mouse.MagnetRadiusPx = 28;
            // Alter Reaktionsausgleich (120 ms): Ein Druck kurz nach dem Weiterspringen nahm noch das vorige Feld –
            // obwohl schon das nächste leuchtete. Jetzt gilt: genommen wird, was zu sehen ist.
            if (Timing.ReactionGraceMs == 120) Timing.ReactionGraceMs = TimingSettings.DisplayLagMs;   // alte Vorgabe: kleine Symbole wurden oft knapp verfehlt   // alte Vorgabe – eine eigene Wahl bleibt
            // Wer die Morse-Zeiten schon angepasst hat, behält sie (Tempo „eigenes“).
            if (Keyboard.Morse.PauseMs != 1200 || Keyboard.Morse.CommandHoldMs != 1600) Keyboard.Morse.Tempo = MorseTempo.Eigen;
            // Den neuen Schalter „Töne an/aus“ unter „Mehr …“ anbieten (vor „Einrichten“), wenn noch Platz ist.
            if (Menus is { More: { } more, Main: var main } && !more.Contains(MenuCatalog.Sounds)
                && main?.Contains(MenuCatalog.Sounds) != true && more.Count < MenuSettings.MaxMore)
            {
                int at = more.IndexOf(MenuCatalog.Setup);
                more.Insert(at < 0 ? more.Count : at, MenuCatalog.Sounds);
            }
        }
        SchemaVersion = CurrentSchema;
        Timing.StepMs = Math.Clamp(Timing.StepMs, 250, 10000);
        Timing.TapMaxMs = Math.Clamp(Timing.TapMaxMs, 150, 3000);
        Timing.Loops = Math.Clamp(Timing.Loops, 1, 10);
        Timing.DebounceMs = Math.Clamp(Timing.DebounceMs, 0, 500);
        Timing.ReleaseDebounceMs = Math.Clamp(Timing.ReleaseDebounceMs, 0, 300);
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
        if (!Enum.IsDefined(Keyboard.Morse.Tempo)) Keyboard.Morse.Tempo = MorseTempo.Normal;
        if (Keyboard.Morse.DashMs > 0) Keyboard.Morse.DashMs = Math.Clamp(Keyboard.Morse.DashMs, 120, 1500);
        Keyboard.Morse.PauseMs = Math.Clamp(Keyboard.Morse.PauseMs, 300, 5000);
        // Erst muss ein Strich möglich sein, dann kommen die Befehle – mit deutlichem Abstand.
        int dashLimit = Keyboard.Morse.DashMs > 0 ? Keyboard.Morse.DashMs : Timing.TapMaxMs;
        Keyboard.Morse.CommandHoldMs = Math.Clamp(Keyboard.Morse.CommandHoldMs, dashLimit + 400, 8000);
        if (Keyboard.Morse.WordPauseMs > 0)
            Keyboard.Morse.WordPauseMs = Math.Clamp(Keyboard.Morse.WordPauseMs, Keyboard.Morse.PauseMs + 800, 15000);
        Keyboard.MaxSuggestions = Math.Clamp(Keyboard.MaxSuggestions, 1, 6);
        Keyboard.CharStepPercent = Math.Clamp(Keyboard.CharStepPercent, TempoSettings.Min, TempoSettings.Max);
        Tempo.MenuPercent = TempoSettings.Clamp(Tempo.MenuPercent);
        Tempo.ChoicePercent = TempoSettings.Clamp(Tempo.ChoicePercent);
        Tempo.ListPercent = TempoSettings.Clamp(Tempo.ListPercent);
        Tempo.RowPercent = TempoSettings.Clamp(Tempo.RowPercent);
        Tempo.KeyPercent = TempoSettings.Clamp(Tempo.KeyPercent);
        General.FallbackProgram = (General.FallbackProgram ?? "").Trim();
        General.FallbackHoldMs = Math.Clamp(General.FallbackHoldMs, 2000, 20000);
        Menus.Normalize();
        Controllers ??= new();
        Controllers.Normalize();
        return this;
    }
}

/// <summary>Woher der Taster kommt. <see cref="HidDevice"/> = beliebiges USB-/Bluetooth-Eingabegerät (Taster-Box, Joystick,
/// Herstellergerät), <see cref="SerialPort"/> = Taster an den Steuerleitungen eines COM-Anschlusses.</summary>
public enum SwitchSourceKind { Keyboard, MouseButton, Gamepad, HidDevice, SerialPort }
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
    /// <summary>
    /// Nur simulierte Tastendrücke/Maustasten zählen – so senden Taster-Boxen mit Hersteller-Software (z. B. DIPAX).
    /// Dieselbe Taste auf der echten Tastatur bzw. die echte Maus bleibt dann normal benutzbar.
    /// </summary>
    public bool OnlyInjected { get; set; }
    /// <summary>Taster an einem USB-Gerät oder COM-Anschluss (Quelle <see cref="SwitchSourceKind.HidDevice"/> bzw. <see cref="SwitchSourceKind.SerialPort"/>).</summary>
    public DeviceSignal Device { get; set; } = new();

    /// <summary>Einen eingelernten Taster übernehmen.</summary>
    public void Apply(SwitchCapture c)
    {
        Source = c.Kind;
        if (c.Kind == SwitchSourceKind.Keyboard) VirtualKey = c.Code;
        if (c.Kind == SwitchSourceKind.MouseButton) MouseButton = (MouseButtonKind)c.Code;
        if (c.Kind == SwitchSourceKind.Gamepad) GamepadButtonMask = c.Code;
        if (c.Device != null) Device = c.Device.Copy();
        OnlyInjected = c.Injected && c.Kind is SwitchSourceKind.Keyboard or SwitchSourceKind.MouseButton;
        DisplayName = c.DisplayName;
    }

    /// <summary>Hinweis zum eingelernten Taster (leer = alles gut).</summary>
    public static string WarningFor(SwitchCapture c)
    {
        if (c.Injected) return "";
        if (c.Kind == SwitchSourceKind.Keyboard && c.Code is 0x20 or 0x0D or 0x08)
            return "Hinweis: Diese Taste wird dann auch auf der normalen Tastatur abgefangen. Wenn möglich das Taster-Interface auf F13–F24 umstellen.";
        if (c.Kind == SwitchSourceKind.MouseButton && c.Code == (int)MouseButtonKind.Right)
            return "Hinweis: Die rechte Maustaste wird dann überall abgefangen (kein Kontextmenü mit der Maus).";
        return "";
    }
}

/// <summary>Ein eingelernter Taster – egal von welchem Gerät.</summary>
/// <param name="Code">Tastencode, Maustaste oder Gamepad-Bit; bei Geräten ohne Bedeutung.</param>
public sealed record SwitchCapture(SwitchSourceKind Kind, int Code, string DisplayName)
{
    /// <summary>Kam von einem anderen Programm (z. B. Hersteller-Software einer Taster-Box).</summary>
    public bool Injected { get; init; }
    /// <summary>Gerät und Bit bei <see cref="SwitchSourceKind.HidDevice"/> und <see cref="SwitchSourceKind.SerialPort"/>.</summary>
    public DeviceSignal? Device { get; init; }

    /// <summary>Derselbe Taster (für „zum Bestätigen noch einmal drücken“)?</summary>
    public bool SameAs(SwitchCapture o) => Kind == o.Kind && Code == o.Code && Injected == o.Injected
        && (Device == null ? o.Device == null : o.Device != null && Device.SameAs(o.Device));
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
    public int TapMaxMs { get; set; } = 600;
    /// <summary>Linien-Scan: so lange bei stehender Linie halten bricht ab (statt zu klicken).</summary>
    public int CancelHoldMs { get; set; } = 4000;
    /// <summary>Prellunterdrückung: Signalwechsel müssen so lange stabil sein.</summary>
    public int DebounceMs { get; set; } = 25;
    /// <summary>Loslassen zählt erst nach so langer Öffnung des Kontakts – ein Wackler beim Halten (Tremor, alter Taster) ist kein Loslassen.</summary>
    public int ReleaseDebounceMs { get; set; } = 60;
    /// <summary>Mindestdruckdauer: kürzere Berührungen werden ignoriert (Tremor, Spastik).</summary>
    public int MinPressMs { get; set; } = 0;
    /// <summary>Wiederholsperre: erneutes Drücken kurz nach dem Loslassen wird ignoriert (Nachzucken).</summary>
    public int IgnoreRepeatMs { get; set; } = 150;
    /// <summary>Wie oft eine von selbst laufende Ebene durchläuft, bevor sie sich ohne Auswahl schließt.</summary>
    public int Loops { get; set; } = 2;
    /// <summary>Reaktionsausgleich: Auswahl kurz nach einem Weiterschalten zählt noch für das vorige Feld.</summary>
    public int ReactionGraceMs { get; set; } = DisplayLagMs;

    /// <summary>
    /// So lange braucht ein Wechsel der Markierung ungefähr, bis er auf dem Bildschirm zu sehen ist (Takt, Bild, Monitor).
    /// Der Standard-Reaktionsausgleich gleicht nur das aus: Genommen wird, was beim Drücken zu sehen war.
    /// </summary>
    public const int DisplayLagMs = 30;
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
/// <summary>Tempo der Morse-Tastatur. „Normal“ nimmt für kurz/lang die allgemeine Grenze „kurz tippen“.</summary>
public enum MorseTempo { Gemuetlich, Normal, Zuegig, Schnell, SehrSchnell, Eigen }

public sealed class MorseSettings
{
    /// <summary>Tempo-Vorgabe; nur bei <see cref="MorseTempo.Eigen"/> gelten die einzelnen Zeiten unten.</summary>
    public MorseTempo Tempo { get; set; } = MorseTempo.Normal;
    /// <summary>Eigene Grenze zwischen Punkt und Strich (nur bei Tempo „eigenes“; 0 = wie „kurz tippen“).</summary>
    public int DashMs { get; set; } = 0;

    /// <summary>Die wirksamen Zeiten: Grenze Punkt/Strich, Pause bis zum Buchstaben, Halten bis zu den Befehlen.</summary>
    /// Ein Punkt muss immer möglich bleiben: Die Grenze liegt deutlich über der kürzesten Druckzeit, die der Taster-Filter
    /// durchlässt (Mindest-Druckdauer + 100 ms, Entprellen + 50 ms) – und die Befehle mindestens 400 ms hinter dem Strich.
    public (int Dash, int Pause, int Command) Timings(TimingSettings t)
    {
        var (dash, pause, command) = Tempo switch
        {
            MorseTempo.Gemuetlich => (Math.Max(t.TapMaxMs, 650), 1800, Math.Max(t.TapMaxMs, 650) + 1500),
            MorseTempo.Zuegig => (320, 750, 1200),
            MorseTempo.Schnell => (230, 500, 950),
            MorseTempo.SehrSchnell => (170, 350, 800),
            MorseTempo.Eigen => (DashMs > 0 ? DashMs : t.TapMaxMs, PauseMs, CommandHoldMs),
            _ => (t.TapMaxMs, 1200, Math.Max(1600, t.TapMaxMs + 500)),
        };
        int minDash = Math.Max(t.MinPressMs > 0 ? t.MinPressMs + 100 : 0, t.DebounceMs + 50);
        if (dash < minDash) { command += minDash - dash; dash = minDash; }
        return (dash, pause, command);   // „eigenes“: Normalize hält die Befehle mindestens 400 ms hinter dem Strich
    }

    /// <summary>Die wirksame Wortpause (0 = aus): immer deutlich länger als die Pause bis zum Buchstaben.</summary>
    public int WordPause(TimingSettings t) => WordPauseMs <= 0 ? 0 : Math.Max(WordPauseMs, Timings(t).Pause + 800);

    public static readonly (MorseTempo Value, string Text)[] TempoNames =
    {
        (MorseTempo.Gemuetlich, "gemütlich – ab 0,65 s gedrückt = Strich, Buchstabe nach 1,8 s Pause"),
        (MorseTempo.Normal, "normal – ab der Zeit „kurz tippen“ gedrückt = Strich, Buchstabe nach 1,2 s Pause"),
        (MorseTempo.Zuegig, "zügig – ab 0,32 s gedrückt = Strich, Buchstabe nach 0,75 s Pause"),
        (MorseTempo.Schnell, "schnell – ab 0,23 s gedrückt = Strich, Buchstabe nach 0,5 s Pause"),
        (MorseTempo.SehrSchnell, "sehr schnell – ab 0,17 s gedrückt = Strich, Buchstabe nach 0,35 s Pause"),
        (MorseTempo.Eigen, "eigenes – die Zeiten unten einzeln einstellen"),
    };

    /// <summary>So lange Pause nach dem letzten Zeichen, dann wird der Buchstabe geschrieben.</summary>
    public int PauseMs { get; set; } = 1200;
    /// <summary>So lange gedrückt halten, dann laufen die Befehle (Leerzeichen, Löschen …).</summary>
    public int CommandHoldMs { get; set; } = 1600;
    /// <summary>
    /// Wortpause: so lange nach dem letzten Zeichen, dann folgt von selbst ein Leerzeichen. 0 = aus (Vorgabe –
    /// wer nachdenkt, soll kein Leerzeichen bekommen; Leerzeichen gibt es über die Befehle oder ein Wort).
    /// </summary>
    public int WordPauseMs { get; set; } = 0;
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
    public int MagnetRadiusPx { get; set; } = 28;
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
    /// <summary>Töne beim Weiterschalten und Auswählen – aus, bis man sie einschaltet (Einstellungen oder Menü).</summary>
    public bool Sounds { get; set; } = false;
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
    /// <summary>
    /// Bisheriges Steuerprogramm (Pfad zu Programm oder Verknüpfung), leer = keins. Ist eins eingetragen, wechselt langes
    /// Halten dorthin statt auszublenden: Es wird gestartet und Mouse Scan beendet – so kommt jede Person selbst zurück,
    /// wenn mit Mouse Scan etwas noch nicht klappt.
    /// </summary>
    public string FallbackProgram { get; set; } = "";
    /// <summary>So lange weiter halten, bis gewechselt wird – länger als beim Ausblenden, damit es nicht aus Versehen passiert.</summary>
    public int FallbackHoldMs { get; set; } = 5000;

    [JsonIgnore] public bool HasFallback => !string.IsNullOrWhiteSpace(FallbackProgram);
    /// <summary>Anzeigename: Dateiname ohne Endung.</summary>
    [JsonIgnore] public string FallbackName => HasFallback ? Path.GetFileNameWithoutExtension(FallbackProgram.Trim()) : "";
    public bool FirstRunDone { get; set; } = false;
}

public sealed class UpdateSettings
{
    public bool Enabled { get; set; } = true;
    /// <summary>GitHub-Repository für Updates. Leer = Standard aus dem Build (CI setzt das).</summary>
    public string RepoUrl { get; set; } = "";
    public bool Prerelease { get; set; } = false;
}
