namespace MouseScan.Core.Input;

/// <summary>
/// Was ein Eingang bewirkt. Die meisten Menschen brauchen nur <see cref="Switch"/> – den einen Taster. Alles andere
/// ist für zusätzliche Taster, Joysticks und Sensoren gedacht.
/// </summary>
public enum InputRole
{
    /// <summary>Nichts tun (nur im Monitor anzeigen).</summary>
    None,
    /// <summary>Der Taster – genau wie der eingerichtete Haupttaster (Halten, Loslassen, alles).</summary>
    Switch,
    /// <summary>Zwei-Taster-Scan: Markierung sofort ein Feld weiter (der Taster wählt).</summary>
    Next,
    /// <summary>Pause an/aus.</summary>
    Pause,
    /// <summary>Einstellungen öffnen.</summary>
    Settings,
    /// <summary>Zum Klicken wechseln.</summary>
    Mouse,
    /// <summary>Zum Schreiben wechseln.</summary>
    Keyboard,
    /// <summary>Ausblenden bzw. wieder einblenden.</summary>
    Hide,
    /// <summary>Klick dort, wo der Mauszeiger steht (Argument: Left, Right, Double, Middle).</summary>
    Click,
    /// <summary>Tastenkürzel (Argument, z. B. „Enter“, „Strg+C“).</summary>
    Hotkey,
    /// <summary>Text schreiben (Argument).</summary>
    Text,
    /// <summary>Achse bewegt den Mauszeiger waagerecht (Joystick, Kopfmaus-Achse …).</summary>
    PointerX,
    /// <summary>Achse bewegt den Mauszeiger senkrecht.</summary>
    PointerY,
    /// <summary>Achse scrollt (nach oben/unten).</summary>
    Scroll,
}

/// <summary>Eine Zuordnung: Eingang (Signal) → Aufgabe.</summary>
public sealed class InputBinding
{
    /// <summary>Kennung des Eingangs, z. B. „key:0x20“, „mouse:right“, „xinput:1:rt“, „joy:2:b3“, „ext:fuss“
    /// (Schreibweise: <see cref="SignalIds"/>).</summary>
    public string Signal { get; set; } = "";
    /// <summary>Anzeigename (z. B. „Fußschalter links“).</summary>
    public string? Name { get; set; }
    public InputRole Role { get; set; } = InputRole.Switch;
    /// <summary>Zusatz zur Aufgabe: Klickart, Tastenkürzel oder Text.</summary>
    public string? Argument { get; set; }
    /// <summary>
    /// Ab diesem Wert gilt der Eingang als gedrückt (Tasten: 0,5). Achsen liefern −1 … 1: Eine negative Schwelle
    /// meint die Gegenrichtung (z. B. −0,5 = Saugen, 0,5 = Blasen). Mehrere Zuordnungen auf demselben Eingang und in
    /// derselben Richtung bilden <b>Stufen</b> – siehe <see cref="InputRouter"/>.
    /// </summary>
    public double Threshold { get; set; } = 0.5;
    /// <summary>Losgelassen erst, wenn der Wert so weit unter die Schwelle fällt (gegen Flattern).</summary>
    public double Hysteresis { get; set; } = 0.08;
    /// <summary>Zeiger/Scrollen: Bereich um die Mitte, der nichts bewirkt.</summary>
    public double DeadZone { get; set; } = 0.15;
    /// <summary>Zeiger: Pixel pro Sekunde bei Vollausschlag (negativ = umgekehrt). Scrollen: Rasten pro Sekunde.</summary>
    public double Speed { get; set; } = 900;
    public bool Enabled { get; set; } = true;

    public bool IsPointer => Role is InputRole.PointerX or InputRole.PointerY or InputRole.Scroll;

    public InputBinding Clone() => (InputBinding)MemberwiseClone();
}

/// <summary>Ein Gerät, das seine Signale über einen seriellen Anschluss schickt (Arduino, Mikrocontroller).</summary>
public sealed class SerialDevice
{
    /// <summary>z. B. „COM3“ (Windows) oder „/dev/cu.usbmodem1101“ (Mac).</summary>
    public string Port { get; set; } = "";
    public int Baud { get; set; } = 115200;
    public bool Enabled { get; set; } = true;
}

/// <summary>Zusätzliche Eingänge (Controller). Der Haupttaster bleibt in <see cref="Settings.SwitchSettings"/>.</summary>
public sealed class ControllerSettings
{
    public List<InputBinding> Bindings { get; set; } = new();
    /// <summary>Lokale Netzwerk-Schnittstelle (nur dieser Rechner, 127.0.0.1) für eigene Geräte und Programme.</summary>
    public bool ApiEnabled { get; set; }
    public int ApiPort { get; set; } = SignalProtocol.DefaultPort;
    public List<SerialDevice> Serial { get; set; } = new();
    /// <summary>Stufen: So lange muss eine Stufe gehalten werden, bis sie gilt (dann ist auch Halten möglich).</summary>
    public int LevelSettleMs { get; set; } = 300;

    public ControllerSettings Normalize()
    {
        Bindings.RemoveAll(b => string.IsNullOrWhiteSpace(b.Signal));
        foreach (var b in Bindings)
        {
            b.Signal = b.Signal.Trim().ToLowerInvariant();
            b.Hysteresis = Math.Clamp(b.Hysteresis, 0, 0.5);
            b.DeadZone = Math.Clamp(b.DeadZone, 0, 0.9);
            if (Math.Abs(b.Threshold) < 0.05) b.Threshold = 0.5;
            b.Threshold = Math.Clamp(b.Threshold, -1, 1);
        }
        ApiPort = ApiPort is >= 1024 and <= 65535 ? ApiPort : SignalProtocol.DefaultPort;
        LevelSettleMs = Math.Clamp(LevelSettleMs, 50, 2000);
        return this;
    }
}

/// <summary>Art eines Eingangs.</summary>
public enum SignalKind
{
    /// <summary>Taste: 0 oder 1.</summary>
    Button,
    /// <summary>Achse: −1 … 1 (Stick) bzw. 0 … 1 (Trigger, Druck).</summary>
    Axis,
}

/// <summary>Ein bekannter Eingang (für Anzeige und Einlernen).</summary>
public sealed record SignalInfo(string Id, string Name, SignalKind Kind);

/// <summary>
/// Schreibweise der Eingänge – gleich auf Windows und Mac:
/// <list type="bullet">
/// <item><c>key:0x20</c> – Taste der Tastatur (Windows-Tastencode, hexadezimal)</item>
/// <item><c>mouse:right</c>, <c>mouse:middle</c>, <c>mouse:x1</c>, <c>mouse:x2</c> – Maustasten</item>
/// <item><c>xinput:1:a</c> … – Xbox-Controller 1–4: a b x y lb rb back start ls rs up down left right (Tasten),
/// lt rt (Trigger 0…1), lx ly rx ry (Sticks −1…1)</item>
/// <item><c>joy:1:b3</c>, <c>joy:1:x</c>, <c>joy:1:pov-up</c> – jeder andere Joystick/Gamepad (HID): Tasten b1–b32,
/// Achsen x y z r u v (−1…1), Steuerkreuz pov-up/-down/-left/-right</item>
/// <item><c>ext:name</c> – eigene Geräte und Programme über die Schnittstelle (Pipe, Netzwerk, seriell)</item>
/// </list>
/// </summary>
public static class SignalIds
{
    public static string Key(int vk) => $"key:0x{vk:x2}";
    public static string Mouse(string button) => "mouse:" + button.ToLowerInvariant();
    public static string XInput(int pad, string part) => $"xinput:{pad}:{part}";
    public static string Joy(int id, string part) => $"joy:{id}:{part}";
    public static string Ext(string name) => "ext:" + name.ToLowerInvariant();

    public static bool TryKey(string signal, out int vk)
    {
        vk = 0;
        return signal.StartsWith("key:0x", StringComparison.Ordinal)
               && int.TryParse(signal.AsSpan(6), System.Globalization.NumberStyles.HexNumber, null, out vk);
    }

    /// <summary>Lesbarer Name, falls kein Anzeigename bekannt ist.</summary>
    public static string Describe(string signal)
    {
        var p = signal.Split(':');
        return p[0] switch
        {
            "key" => "Taste " + p.ElementAtOrDefault(1),
            "mouse" => p.ElementAtOrDefault(1) switch
            {
                "right" => "Rechte Maustaste", "middle" => "Mittlere Maustaste",
                "x1" => "Maustaste 4", "x2" => "Maustaste 5", var b => "Maustaste " + b,
            },
            "xinput" => $"Xbox-Controller {p.ElementAtOrDefault(1)}: {XInputPart(p.ElementAtOrDefault(2) ?? "")}",
            "joy" => $"Joystick {p.ElementAtOrDefault(1)}: {JoyPart(p.ElementAtOrDefault(2) ?? "")}",
            "ext" => "Eigenes Gerät „" + p.ElementAtOrDefault(1) + "“",
            _ => signal,
        };
    }

    private static string XInputPart(string s) => s switch
    {
        "a" or "b" or "x" or "y" => "Taste " + s.ToUpperInvariant(),
        "lb" => "linke Schultertaste", "rb" => "rechte Schultertaste",
        "lt" => "linker Trigger", "rt" => "rechter Trigger",
        "lx" => "linker Stick ↔", "ly" => "linker Stick ↕", "rx" => "rechter Stick ↔", "ry" => "rechter Stick ↕",
        "ls" => "linker Stick gedrückt", "rs" => "rechter Stick gedrückt",
        "up" => "Steuerkreuz hoch", "down" => "Steuerkreuz runter", "left" => "Steuerkreuz links", "right" => "Steuerkreuz rechts",
        "start" => "Start", "back" => "Back", _ => s,
    };

    private static string JoyPart(string s) =>
        s.StartsWith('b') && int.TryParse(s.AsSpan(1), out int n) ? "Taste " + n
        : s.StartsWith("pov-", StringComparison.Ordinal) ? "Steuerkreuz " + s[4..] switch { "up" => "hoch", "down" => "runter", "left" => "links", _ => "rechts" }
        : "Achse " + s.ToUpperInvariant();
}
