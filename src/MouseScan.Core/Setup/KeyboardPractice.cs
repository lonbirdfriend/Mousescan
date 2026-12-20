using MouseScan.Core.Input;
using MouseScan.Core.Keyboard;
using MouseScan.Core.Mouse;
using MouseScan.Core.Prediction;
using MouseScan.Core.Settings;

namespace MouseScan.Core.Setup;

/// <summary>
/// „Selbst ausprobieren“ in der Einführung: mit dem eigenen Taster „hallo“ schreiben – nacheinander mit jeder Tastatur.
/// Es ist die echte Tastatur mit den eigenen Einstellungen (Tempo, Bedienart), aber geschrieben wird nur in die
/// Vorschau – nichts landet in anderen Programmen.
/// Weiter geht es von selbst: nach „hallo“ (kurz feiern) – oder wenn eine Weile nichts gedrückt wird (übersprungen).
/// </summary>
public sealed class KeyboardPractice
{
    public const string Word = "hallo";
    public static readonly KeyboardKind[] Kinds = { KeyboardKind.Wortampel, KeyboardKind.Qwertz, KeyboardKind.Morse };
    /// <summary>So lange ohne Druck (und ohne laufende Markierung): weiter zur nächsten Tastatur.</summary>
    public const int IdleSkipMs = 20000;
    /// <summary>So lange steht „geschafft“ da, bevor die nächste Tastatur kommt.</summary>
    public const int CelebrateMs = 2500;

    private readonly AppSettings _base;
    private readonly SwitchFilter _filter = new();
    private readonly List<KeyboardKind> _done = new(), _skipped = new();
    private TimeSpan _lastActive, _now, _successAt = TimeSpan.MinValue;
    private bool _heldOver;

    public KeyboardPractice(AppSettings settings, TimeSpan now)
    {
        _base = settings;
        _filter.Edge += (e, at) =>
        {
            if (Finished || Succeeded) return;
            // Ein Druck, der schon vor dem Wechsel der Tastatur gehalten wurde, schreibt nichts – erst ein neuer zählt.
            if (_heldOver) { if (e == SwitchEdge.Up) _heldOver = false; return; }
            _lastActive = _now = at;
            App.OnEdge(e, at);
        };
        Start(0, now);
    }

    public int Index { get; private set; }
    public KeyboardKind Kind => Kinds[Index];
    public AppSettings Settings { get; private set; } = null!;
    public AppController App { get; private set; } = null!;
    /// <summary>Was mit dieser Tastatur geschrieben wurde.</summary>
    public string Typed { get; private set; } = "";
    /// <summary>„hallo“ steht da – gleich kommt die nächste Tastatur.</summary>
    public bool Succeeded => _successAt != TimeSpan.MinValue;
    public bool Finished { get; private set; }
    /// <summary>Der nächste Buchstabe von „hallo“ – null, wenn fertig oder gerade ein falscher Buchstabe dasteht.</summary>
    public string? NextLetter
    {
        get
        {
            string t = Clean(Typed);
            return Succeeded || OffTrack || t.Length >= Word.Length ? null : Word[t.Length].ToString();
        }
    }
    /// <summary>Ein falscher Buchstabe steht da – Löschen (in den Befehlen) nimmt ihn zurück.</summary>
    public bool OffTrack => !Succeeded && !Word.StartsWith(Clean(Typed), StringComparison.Ordinal);
    private static string Clean(string s) => s.Replace(" ", "").ToLowerInvariant();
    public bool SwitchDown => _filter.IsDown && !_heldOver;
    public IReadOnlyList<KeyboardKind> Done => _done;
    public IReadOnlyList<KeyboardKind> Skipped => _skipped;

    /// <summary>Etwas Sichtbares hat sich geändert (Tastatur gewechselt, geschafft, fertig).</summary>
    public event Action? Changed;

    /// <summary>Wie lange noch bis zum Überspringen (0..1, 1 = gerade erst etwas getan) – für einen ruhigen Hinweis.</summary>
    public double IdleLeft(TimeSpan now) => Math.Clamp(1 - (now - _lastActive).TotalMilliseconds / IdleSkipMs, 0, 1);

    public void OnRaw(bool down, TimeSpan at)
    {
        if (Finished) return;
        _filter.Raw(down, at);
    }

    public void Tick(TimeSpan now)
    {
        if (Finished) return;
        _now = now;
        _filter.Tick(now);
        if (Succeeded)
        {
            if ((now - _successAt).TotalMilliseconds >= CelebrateMs) Next(now);
            return;
        }
        App.Tick(_filter.ClockFor(now));
        if (App.Mode != AppMode.Keyboard) { Skip(now); return; }   // z. B. „Klicken“ in den Befehlen: weiter
        var kb = App.Keyboard;
        bool idle = !_filter.IsDown && !kb.Nav.IsOpen && (!kb.IsMorse || kb.Morse.Code.Length == 0);
        if (!idle) _lastActive = now;
        else if ((now - _lastActive).TotalMilliseconds >= IdleSkipMs) Skip(now);
    }

    /// <summary>Diese Tastatur überspringen (auch per Mausklick einer helfenden Person).</summary>
    public void Skip(TimeSpan now)
    {
        if (Finished) return;
        if (!Succeeded) _skipped.Add(Kind);
        Next(now);
    }

    /// <summary>Ganz aufhören.</summary>
    public void Stop()
    {
        Finished = true;
        Changed?.Invoke();
    }

    private void Next(TimeSpan now)
    {
        if (Index + 1 >= Kinds.Length) { Stop(); return; }
        Start(Index + 1, now);
    }

    private void Start(int index, TimeSpan now)
    {
        Index = index;
        Typed = "";
        _successAt = TimeSpan.MinValue;
        _lastActive = _now = now;
        var s = _base.Clone();
        s.Keyboard.Kind = Kinds[index];
        s.Keyboard.WordPrediction = false;     // Buchstabe für Buchstabe – darum geht es beim Ausprobieren
        s.Feedback.Sounds = false;
        s.Normalize();
        Settings = s;
        _filter.Configure(s.Timing, morse: s.Keyboard.Kind == KeyboardKind.Morse);
        _filter.Reset(_filter.RawIsDown);
        _heldOver = _filter.RawIsDown;

        var layouts = LayoutStore.LoadAll(null);
        var kb = new KeyboardController(s, LayoutStore.For(layouts, s.Keyboard), new WordPredictor()) { Layers = layouts };
        App = new AppController(kb, new DesktopController(s), s);
        App.SetMode(AppMode.Keyboard);
        kb.TypeText += t => { Typed += t; Check(); };
        kb.Command += c =>
        {
            if (c == KeyCommand.Backspace && Typed.Length > 0) Typed = Typed[..^1];
            else if (c == KeyCommand.DeleteWord) Typed = Typed.TrimEnd()[..(Typed.TrimEnd().LastIndexOf(' ') + 1)];
        };
        Changed?.Invoke();

        void Check()
        {
            if (Succeeded || !Typed.Replace(" ", "").ToLowerInvariant().Contains(Word)) return;
            _successAt = _now;
            _done.Add(Kind);
            Changed?.Invoke();
        }
    }
}
