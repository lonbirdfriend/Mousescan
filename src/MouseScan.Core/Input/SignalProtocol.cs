using System.Globalization;
using System.Text.RegularExpressions;

namespace MouseScan.Core.Input;

public enum ProtocolKind
{
    /// <summary>Unbekannt oder fehlerhaft – wird ignoriert.</summary>
    Invalid,
    /// <summary>Leerzeile, Kommentar oder Begrüßung.</summary>
    Ignore,
    /// <summary>Der Haupttaster: <see cref="ProtocolCommand.Value"/> 1 = gedrückt, 0 = los; „tap“ = kurz.</summary>
    Switch,
    Tap,
    /// <summary>Ein Signal eines eigenen Geräts („ext:name“) mit Wert.</summary>
    Signal,
    /// <summary>Eine Aufgabe direkt auslösen (pause, settings, mouse, keyboard, sleep, setup, next …).</summary>
    Action,
}

public readonly record struct ProtocolCommand(ProtocolKind Kind, string Name = "", double Value = 0, string? Error = null);

/// <summary>
/// Das Textprotokoll für eigene Geräte und Programme – gleich über alle Wege (Named Pipe unter Windows,
/// lokale Netzwerkverbindung, serieller Anschluss). Eine Zeile = eine Nachricht, UTF-8, Groß-/Kleinschreibung egal.
/// <code>
/// mousescan 1          Begrüßung (bei der Netzwerkverbindung Pflicht als erste Zeile)
/// down | up | tap      der Haupttaster
/// fuss down            Signal „ext:fuss“ gedrückt (auch: fuss 1, fuss up, fuss 0)
/// druck 0.73           Signal „ext:druck“ mit Wert (−1 … 1) – für Stufen und Achsen
/// signal fuss down     ausführliche Form
/// action pause         Aufgabe direkt auslösen (auch kurz: pause, settings, mouse, keyboard, sleep, setup, next)
/// # Kommentar
/// </code>
/// </summary>
public static class SignalProtocol
{
    public const int DefaultPort = 47811;
    public const string Hello = "mousescan";
    public const int Version = 1;

    /// <summary>Aufgaben, die direkt ausgelöst werden können.</summary>
    public static readonly string[] Actions = { "pause", "settings", "mouse", "keyboard", "sleep", "setup", "quit", "next", "wake" };

    private static readonly Regex NameRx = new("^[a-z0-9][a-z0-9_.-]{0,31}$", RegexOptions.CultureInvariant);

    public static bool IsValidName(string name) => NameRx.IsMatch(name);

    /// <summary>Ist die Zeile die Begrüßung „mousescan 1“?</summary>
    public static bool IsHello(string line)
    {
        var p = Split(line);
        return p.Length >= 1 && p[0] == Hello && (p.Length == 1 || p[1] == Version.ToString(CultureInfo.InvariantCulture));
    }

    public static ProtocolCommand Parse(string? line)
    {
        if (line == null) return new(ProtocolKind.Invalid, Error: "leer");
        var p = Split(line);
        if (p.Length == 0 || p[0].StartsWith('#')) return new(ProtocolKind.Ignore);
        if (p[0] == Hello) return new(ProtocolKind.Ignore);
        if (p.Length == 1)
        {
            return p[0] switch
            {
                "down" => new(ProtocolKind.Switch, Value: 1),
                "up" => new(ProtocolKind.Switch, Value: 0),
                "tap" => new(ProtocolKind.Tap),
                var a when Actions.Contains(a) => new(ProtocolKind.Action, a),
                _ => new(ProtocolKind.Invalid, Error: $"unbekannter Befehl „{p[0]}“"),
            };
        }
        if (p[0] == "action")
            return Actions.Contains(p[1]) ? new(ProtocolKind.Action, p[1]) : new(ProtocolKind.Invalid, Error: $"unbekannte Aufgabe „{p[1]}“");
        if (p[0] == "signal") p = p[1..];
        if (p.Length != 2) return new(ProtocolKind.Invalid, Error: "erwartet: <name> <down|up|wert>");
        if (!IsValidName(p[0])) return new(ProtocolKind.Invalid, Error: $"ungültiger Name „{p[0]}“ (a–z, 0–9, _ . -, höchstens 32 Zeichen)");
        double? v = p[1] switch
        {
            "down" or "on" or "an" => 1,
            "up" or "off" or "aus" => 0,
            _ => double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d) ? Math.Clamp(d, -1, 1) : null,
        };
        return v is { } val
            ? new(ProtocolKind.Signal, SignalIds.Ext(p[0]), val)
            : new(ProtocolKind.Invalid, Error: $"„{p[1]}“ ist kein Wert (down, up oder eine Zahl von −1 bis 1)");
    }

    /// <summary>Sieht die Zeile nach einer HTTP-Anfrage aus? (Schutz: Webseiten dürfen Mouse Scan nicht steuern.)</summary>
    public static bool LooksLikeHttp(string line) =>
        line.Contains("HTTP/", StringComparison.OrdinalIgnoreCase)
        || Regex.IsMatch(line, "^(GET|POST|PUT|HEAD|OPTIONS|DELETE|PATCH|CONNECT) ", RegexOptions.IgnoreCase);

    private static string[] Split(string line) =>
        line.Trim().ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
}
