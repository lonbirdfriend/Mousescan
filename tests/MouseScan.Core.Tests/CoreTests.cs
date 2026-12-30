using MouseScan.Core;
using MouseScan.Core.Elements;
using MouseScan.Core.Input;
using MouseScan.Core.Keyboard;
using MouseScan.Core.Mouse;
using MouseScan.Core.Prediction;
using MouseScan.Core.Scanning;
using MouseScan.Core.Settings;
using MouseScan.Core.Setup;

namespace MouseScan.Core.Tests;

internal static class T
{
    public static TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(ms);

    /// <summary>
    /// Schnelle, einfache Timings: 100 ms Takt, „kurz tippen“ = 50 ms, keine Zusatzzeit, kein Reaktionsausgleich.
    /// Oberste Ebene beim Halten damit: Feld 0 von 0–50 ms, danach je 100 ms pro Feld.
    /// </summary>
    public static AppSettings Fast(InteractionStyle style = InteractionStyle.Wortampel)
    {
        var s = new AppSettings();
        s.Timing.Style = style;
        s.Timing.StepMs = 100;
        s.Timing.FirstItemExtraMs = 0;
        s.Timing.TapMaxMs = 50;
        s.Timing.Loops = 2;
        s.Timing.ReactionGraceMs = 0;
        s.Timing.IgnoreRepeatMs = 0;
        s.Timing.RepeatDelayMs = 200;
        s.Timing.RepeatIntervalMs = 100;
        s.Keyboard.WordPrediction = false;
        s.Keyboard.AutoCapitalize = false;
        s.Keyboard.CharStepPercent = 100;      // Buchstaben im selben Takt – einfache Zeiten in den Tests
        s.Mouse.SweepSeconds = 1;
        return s;
    }
}

/// <summary>Zeit-Simulator in 10-ms-Schritten.</summary>
internal sealed class Sim
{
    private readonly Action<TimeSpan> _tick;
    public double Now;
    public Sim(Action<TimeSpan> tick) => _tick = tick;
    public TimeSpan At => T.Ms(Now);

    public void Wait(double ms) => Until(Now + ms);

    /// <summary>Läuft bis zum absoluten Zeitpunkt <paramref name="t"/> (ms).</summary>
    public void Until(double t)
    {
        for (; Now < t; Now += 10) _tick(T.Ms(Now));
        Now = t;
        _tick(T.Ms(Now));
    }
}

public class RingTests
{
    [Fact]
    public void Ring_steps_and_expires()
    {
        var r = new Ring(3, TimeSpan.Zero, stepMs: 100, firstStepMs: 150, loops: 2);
        Assert.Equal(0, r.IndexAt(T.Ms(0)));
        Assert.Equal(0, r.IndexAt(T.Ms(149)));
        Assert.Equal(1, r.IndexAt(T.Ms(150)));
        Assert.Equal(2, r.IndexAt(T.Ms(250)));
        Assert.Equal(0, r.IndexAt(T.Ms(350)));   // 2. Durchlauf: erstes Feld wieder 150 ms
        Assert.Equal(1, r.IndexAt(T.Ms(500)));
        Assert.Equal(-1, r.IndexAt(T.Ms(700)));
    }

    [Fact]
    public void Reaction_grace_selects_previous_item()
    {
        var r = new Ring(3, TimeSpan.Zero, 100, 100, 3);
        Assert.Equal(1, r.IndexAt(T.Ms(110)));
        Assert.Equal(0, r.SelectIndex(T.Ms(110), graceMs: 50));
        Assert.Equal(1, r.SelectIndex(T.Ms(160), graceMs: 50));
    }

    [Fact]
    public void Ring_starting_at_an_item_never_selects_the_one_before()
    {
        var r = Ring.StartingAt(4, T.Ms(1000), index: 2, stepMs: 100, firstStepMs: 150, loops: 2);
        Assert.Equal(2, r.IndexAt(T.Ms(1000)));
        Assert.Equal(3, r.IndexAt(T.Ms(1100)));
        Assert.Equal(2, r.SelectIndex(T.Ms(1010), graceMs: 80));   // Ausgleich reicht nicht vor den Neustart zurück
    }
}

public class SwitchFilterTests
{
    private static (SwitchFilter f, List<(SwitchEdge e, double t)> edges) Create(int debounce = 0, int minPress = 0, int ignoreRepeat = 0)
    {
        var f = new SwitchFilter { DebounceMs = debounce, MinPressMs = minPress, IgnoreRepeatMs = ignoreRepeat };
        var edges = new List<(SwitchEdge, double)>();
        f.Edge += (e, t) => edges.Add((e, t.TotalMilliseconds));
        return (f, edges);
    }

    [Fact]
    public void Bounce_shorter_than_debounce_is_ignored()
    {
        var (f, edges) = Create(debounce: 30);
        f.Raw(true, T.Ms(0));
        f.Raw(false, T.Ms(10));
        f.Tick(T.Ms(100));
        Assert.Empty(edges);
        f.Raw(true, T.Ms(200)); f.Tick(T.Ms(240));
        f.Raw(false, T.Ms(400)); f.Tick(T.Ms(440));
        Assert.Equal(new[] { SwitchEdge.Down, SwitchEdge.Up }, edges.Select(e => e.e));
    }

    [Fact]
    public void Min_press_duration_filters_short_touches_and_reports_real_press_time()
    {
        var (f, edges) = Create(minPress: 200);
        f.Raw(true, T.Ms(0)); f.Tick(T.Ms(100)); f.Raw(false, T.Ms(150));
        Assert.Empty(edges);

        f.Raw(true, T.Ms(1000)); f.Tick(T.Ms(1250));
        // Gemeldet wird der echte Druckzeitpunkt, nicht das Ende der Mindestdruckdauer.
        Assert.Equal((SwitchEdge.Down, 1000.0), edges.Single());
    }

    [Fact]
    public void Repeat_lockout_ignores_twitch_after_release()
    {
        var (f, edges) = Create(ignoreRepeat: 300);
        f.Raw(true, T.Ms(0)); f.Raw(false, T.Ms(100));
        f.Raw(true, T.Ms(200)); f.Tick(T.Ms(250)); f.Raw(false, T.Ms(260));   // Nachzucken
        f.Raw(true, T.Ms(700)); f.Tick(T.Ms(710));
        Assert.Equal(new[] { SwitchEdge.Down, SwitchEdge.Up, SwitchEdge.Down }, edges.Select(e => e.e));
    }
}

/// <summary>
/// Schreiben mit „Halten &amp; Loslassen“. Zeiten der obersten Ebene (siehe <see cref="T.Fast"/>):
/// Befehle 0–50 · Grün 50–150 · Gelb 150–250 · Rot 250–350 · Grün unten 350–450 · danach ✕.
/// </summary>
public class KeyboardHoldTests
{
    internal static (KeyboardController kb, List<string> typed, List<KeyCommand> cmds, Sim sim) Create(AppSettings s, WordPredictor? p = null)
    {
        var kb = new KeyboardController(s, LayoutStore.Pick(LayoutStore.LoadAll(null), "wortampel-abc"), p ?? new WordPredictor());
        var typed = new List<string>();
        var cmds = new List<KeyCommand>();
        kb.TypeText += typed.Add;
        kb.Command += cmds.Add;
        return (kb, typed, cmds, new Sim(kb.Tick));
    }

    private static object? Tag(KeyboardController kb) => kb.Nav.Current?.Current?.Tag;

    [Fact]
    public void Builtin_layouts_load()
    {
        var layouts = LayoutStore.LoadAll(null);
        Assert.Equal(new[] { "wortampel-abc", "qwertz", "qwertz-zeichen" }, layouts.Select(l => l.Id));
        Assert.Equal(4, layouts[0].Rows.Count);
        // QWERTZ: Zahlen, drei Buchstabenreihen, Leertaste – jede Zeichentaste genau ein Zeichen
        var q = layouts[1];
        Assert.Equal(5, q.Rows.Count);
        Assert.All(q.Rows.SelectMany(r => r.Keys).Where(k => k.Command == null && k.Action == KeyAction.None), k => Assert.Single(k.Chars));
        Assert.Equal("qwertzuiopü", string.Concat(q.Rows[1].Keys.Take(11).Select(k => k.Chars[0])));
        Assert.Contains(q.Rows.SelectMany(r => r.Keys), k => k.Command == KeyCommand.Enter);
        Assert.Contains(q.Rows.SelectMany(r => r.Keys), k => k.Command == KeyCommand.Backspace);
        Assert.True(layouts[2].IsLayer);
    }

    [Fact]
    public void Qwertz_has_shift_caps_and_a_symbol_layer()
    {
        var s = T.Fast(InteractionStyle.Tap);
        s.Keyboard.Kind = KeyboardKind.Qwertz;
        var all = LayoutStore.LoadAll(null);
        var kb = new KeyboardController(s, LayoutStore.For(all, s.Keyboard), new WordPredictor()) { Layers = all };
        var typed = new List<string>();
        kb.TypeText += typed.Add;
        ScanItem Key(int row, string caption) => kb.RootItems().First(i => i.Tag is RowTag t && t.Row == row).Children!().First(i => i.Label == caption);

        Assert.Equal("q", Key(1, "q").Label);                     // klein beschriftet wie am Handy …
        Key(3, "⇧").Execute!();                                   // ⇧: einmal groß
        Assert.Equal("Q", Key(1, "Q").Label);                     // … und groß, wenn groß geschrieben wird
        Assert.Equal("!", Key(0, "!").Label);                     // Ziffern zeigen ihr Umschalt-Zeichen
        Key(0, "!").Execute!();
        Key(1, "q").Execute!();                                   // danach wieder klein
        Key(3, "⇧").Execute!(); Key(3, "⇧ groß").Execute!();      // zweimal: fest
        Assert.True(kb.CapsLock);
        Key(1, "Q").Execute!(); Key(1, "W").Execute!();
        Key(3, "⇪ fest").Execute!();                              // dritter Druck: wieder klein
        Assert.False(kb.ShiftActive);
        Assert.Equal(new[] { "!", "q", "Q", "W" }, typed);

        Key(4, "#+=").Execute!();                                 // Sonderzeichen
        Assert.Equal("qwertz-zeichen", kb.ActiveLayout.Id);
        Key(1, "@").Execute!();
        Assert.Equal("@", typed.Last());
        Assert.Equal("qwertz", kb.ActiveLayout.Id);               // ein Zeichen, dann wieder die Buchstaben
    }

    [Fact]
    public void Suggestions_tolerate_one_typo()
    {
        var p = new WordPredictor();
        p.AddBaseWords(new[] { "morgen", "möchte", "machen" });
        Assert.Contains("morgen", p.Suggest("mrog", 4));          // vertauscht
        Assert.Contains("möchte", p.Suggest("mpch", 4));          // ein Zeichen daneben
        Assert.Equal("morgen", p.Suggest("mor", 4)[0]);           // echte Ergänzungen zuerst
    }

    [Fact]
    public void Keyboard_kind_picks_the_layout()
    {
        var all = LayoutStore.LoadAll(null);
        var k = new KeyboardSettings { Kind = KeyboardKind.Qwertz, LayoutId = "wortampel-abc" };
        Assert.Equal("qwertz", LayoutStore.For(all, k).Id);
        k.Kind = KeyboardKind.Wortampel;
        Assert.Equal("wortampel-abc", LayoutStore.For(all, k).Id);
        k.LayoutId = "qwertz";                       // QWERTZ ist keine Wortampel
        Assert.Equal("wortampel-abc", LayoutStore.For(all, k).Id);
        Assert.DoesNotContain(LayoutStore.WortampelLayouts(all), l => l.Id.StartsWith("qwertz"));
    }

    [Fact]
    public void Qwertz_scans_row_then_key_inside_the_keyboard()
    {
        var s = T.Fast();
        s.Keyboard.Kind = KeyboardKind.Qwertz;
        var kb = new KeyboardController(s, LayoutStore.For(LayoutStore.LoadAll(null), s.Keyboard), new WordPredictor());
        var typed = new List<string>();
        kb.TypeText += typed.Add;
        var sim = new Sim(kb.Tick);
        kb.OnDown(sim.At);                                        // Befehle 0–50 · Zahlen 50–150 · Reihe Q 150–250
        sim.Until(200); kb.OnUp(sim.At);                          // Reihe Q: q 200–300 · w 300–400
        Assert.Equal(new KeyTag(1, 0), Tag(kb));
        sim.Until(350); kb.OnDown(sim.At);
        Assert.Equal(new[] { "w" }, typed);
        sim.Wait(20); kb.OnUp(sim.At);
        Assert.False(kb.Nav.IsOpen);                              // zurück zum Anfang
    }

    [Fact]
    public void Hold_release_press_release_types_a_letter()
    {
        var (kb, typed, _, sim) = Create(T.Fast());
        kb.OnDown(sim.At);                               // halten: die Farben laufen
        Assert.Equal(CommandsRowTag.I, Tag(kb));         // Feld 0 leuchtet sofort
        sim.Until(100);
        Assert.Equal(new RowTag(0), Tag(kb));            // Grün
        kb.OnUp(sim.At);                                 // loslassen nimmt Grün → Tasten laufen von selbst
        Assert.False(kb.Nav.Current!.Held);
        Assert.Equal(new KeyTag(0, 0), Tag(kb));
        sim.Until(250);
        Assert.Equal(new KeyTag(0, 1), Tag(kb));         // „def“
        kb.OnDown(sim.At);                               // drücken nimmt die Taste → Buchstaben laufen beim Halten
        Assert.True(kb.Nav.Current!.Held);
        sim.Until(400);
        Assert.Equal(new CharTag(0, 1, 1), Tag(kb));     // „e“
        kb.OnUp(sim.At);                                 // loslassen schreibt
        Assert.Equal(new[] { "e" }, typed);
        Assert.False(kb.Nav.IsOpen);                     // zurück im Ruhezustand
    }

    [Fact]
    public void Letters_of_a_key_run_faster_than_rows_and_keys()
    {
        var s = T.Fast();
        s.Keyboard.CharStepPercent = 50;                 // Buchstaben: 50 ms statt 100 ms
        var (kb, typed, _, sim) = Create(s);
        kb.OnDown(sim.At); sim.Until(100); kb.OnUp(sim.At);      // Grün – die Tasten laufen im normalen Takt
        sim.Until(250);
        Assert.Equal(new KeyTag(0, 1), Tag(kb));         // „def“ (200–300): unverändert
        kb.OnDown(sim.At);                               // Buchstaben: d 250–300 · e 300–350 · f 350–400
        sim.Until(320);
        Assert.Equal(new CharTag(0, 1, 1), Tag(kb));
        sim.Until(370);
        Assert.Equal(new CharTag(0, 1, 2), Tag(kb));
        kb.OnUp(sim.At);
        Assert.Equal(new[] { "f" }, typed);
    }

    [Fact]
    public void Short_tap_on_a_key_types_its_first_letter()
    {
        var (kb, typed, _, sim) = Create(T.Fast());
        kb.OnDown(sim.At); sim.Until(100); kb.OnUp(sim.At);      // Grün
        sim.Until(120); kb.OnDown(sim.At); sim.Until(150); kb.OnUp(sim.At);   // „abc“ kurz getippt
        Assert.Equal(new[] { "a" }, typed);
    }

    [Fact]
    public void Quick_tap_opens_commands_and_second_tap_types_space()
    {
        var (kb, typed, _, sim) = Create(T.Fast());
        kb.OnDown(sim.At); sim.Until(20); kb.OnUp(sim.At);       // kurz tippen = Feld 0
        Assert.Equal(2, kb.Nav.Levels.Count);
        Assert.False(kb.Nav.Current!.Held);                       // Befehle laufen von selbst
        Assert.Equal("␣ Leerzeichen", kb.Nav.Current.Current!.Label);
        sim.Until(50); kb.OnDown(sim.At);                         // drücken nimmt Leerzeichen
        Assert.Equal(new[] { " " }, typed);
        sim.Until(80); kb.OnUp(sim.At);
        Assert.False(kb.Nav.IsOpen);
    }

    [Fact]
    public void Backspace_repeats_while_held_and_then_starts_over()
    {
        var (kb, _, cmds, sim) = Create(T.Fast());
        kb.OnDown(sim.At); sim.Until(20); kb.OnUp(sim.At);       // Befehle: ␣ 20–120 · ⌫ 120–220
        sim.Until(150); kb.OnDown(sim.At);                        // ⌫: sofort einmal
        Assert.Single(cmds);
        sim.Until(150 + 450);                                     // nach 200 ms wiederholt es sich alle 100 ms
        Assert.Equal(4, cmds.Count);
        kb.OnUp(sim.At);
        Assert.All(cmds, c => Assert.Equal(KeyCommand.Backspace, c));
        // Wie nach Leerzeichen und jedem Buchstaben: wieder am Anfang
        Assert.False(kb.Nav.IsOpen);
    }

    [Fact]
    public void Backspace_in_a_submenu_stays_marked()
    {
        // „Mehr“ → „Wort löschen“ bleibt in der Untermenü-Ebene (dort bleibt alles offen, wie bei Zahlen und Zeichen).
        var (kb, _, cmds, sim) = Create(T.Fast(InteractionStyle.Tap));
        var more = kb.RootItems()[0].Children!().First(i => i.Label.Contains("Mehr"));
        var del = more.Children!().First(i => i.Tag is CommandTag { Item.Command: KeyCommand.DeleteWord });
        Assert.Equal(AfterAction.Stay, del.After);
    }

    [Fact]
    public void Repeat_is_limited_per_hold()
    {
        var (kb, _, cmds, sim) = Create(T.Fast());
        kb.OnDown(sim.At); sim.Until(20); kb.OnUp(sim.At);
        sim.Until(150); kb.OnDown(sim.At);
        sim.Wait(20000);                                          // sehr lange gehalten
        Assert.True(cmds.Count <= ScanNavigator.MaxRepeats + 1);
        Assert.True(kb.ScanEnded);                                // bis zum Loslassen passiert nichts mehr
        kb.OnUp(sim.At);
    }

    [Fact]
    public void Holding_to_the_end_parks_on_close_and_release_does_nothing()
    {
        var (kb, typed, _, sim) = Create(T.Fast());
        kb.OnDown(sim.At);
        sim.Until(1000);
        Assert.True(kb.Nav.Current!.Parked);
        Assert.True(kb.Nav.Current.Current!.IsNeutral);
        Assert.True(kb.ScanEnded);
        Assert.True(kb.RootRunEnded);
        kb.OnUp(sim.At);
        Assert.False(kb.Nav.IsOpen);
        Assert.Empty(typed);
    }

    [Fact]
    public void Missed_letter_goes_back_to_the_keys_not_to_the_start()
    {
        var (kb, typed, _, sim) = Create(T.Fast());
        kb.OnDown(sim.At); sim.Until(100); kb.OnUp(sim.At);      // Grün
        sim.Until(120); kb.OnDown(sim.At);                        // „abc“ gehalten: a, b, c je 100 ms
        sim.Until(600);                                           // zu lange gehalten
        Assert.True(kb.Nav.Current!.Parked);
        Assert.Equal("zurück", kb.Nav.NeutralMeaning);
        kb.OnUp(sim.At);
        Assert.Equal(2, kb.Nav.Levels.Count);                     // wieder bei den Tasten der Zeile
        Assert.False(kb.Nav.Current!.Held);
        Assert.Empty(typed);
        sim.Wait(30); kb.OnDown(sim.At); sim.Wait(30); kb.OnUp(sim.At);   // „abc“ kurz → „a“
        Assert.Equal(new[] { "a" }, typed);
    }

    [Fact]
    public void Pressing_the_end_field_of_a_running_level_closes_everything()
    {
        var (kb, typed, _, sim) = Create(T.Fast());
        kb.OnDown(sim.At); sim.Until(100); kb.OnUp(sim.At);      // Grün: abc 100–200 · def 200–300 · ✕ 300–400
        sim.Until(330);
        Assert.True(kb.Nav.Current!.Current!.IsNeutral);
        Assert.Equal("schließen", kb.Nav.NeutralMeaning);
        kb.OnDown(sim.At); sim.Wait(30); kb.OnUp(sim.At);
        Assert.False(kb.Nav.IsOpen);
        Assert.Empty(typed);
    }

    [Fact]
    public void Running_level_closes_by_itself_after_the_loops()
    {
        var (kb, typed, _, sim) = Create(T.Fast());
        kb.OnDown(sim.At); sim.Until(100); kb.OnUp(sim.At);      // Tasten: 3 Felder × 100 ms × 2 Runden
        sim.Until(100 + 590);
        Assert.True(kb.Nav.IsOpen);
        sim.Until(100 + 620);
        Assert.False(kb.Nav.IsOpen);
        Assert.Empty(typed);
    }

    [Fact]
    public void Shift_capitalizes_the_next_letter_only()
    {
        var (kb, typed, _, sim) = Create(T.Fast());
        kb.OnDown(sim.At); sim.Until(20); kb.OnUp(sim.At);       // Befehle: ␣ · ⌫ · ⏎ · ⇧ (320–420)
        sim.Until(350); kb.OnDown(sim.At); sim.Wait(20); kb.OnUp(sim.At);
        Assert.True(kb.ShiftActive);
        TypeA(kb, sim);
        TypeA(kb, sim);
        Assert.Equal(new[] { "A", "a" }, typed);
    }

    private static void TypeA(KeyboardController kb, Sim sim)
    {
        double t0 = sim.Now + 50;
        sim.Until(t0);
        kb.OnDown(sim.At); sim.Until(t0 + 100); kb.OnUp(sim.At);            // Grün
        sim.Until(t0 + 120); kb.OnDown(sim.At); sim.Until(t0 + 150); kb.OnUp(sim.At);   // „abc“ kurz
    }

    [Fact]
    public void Digits_stay_open_for_several_digits()
    {
        var (kb, typed, _, sim) = Create(T.Fast());
        kb.OnDown(sim.At); sim.Until(20); kb.OnUp(sim.At);       // Befehle: … 123 (420–520)
        sim.Until(450); kb.OnDown(sim.At);                        // drücken nimmt „Zahlen“ → Ziffern laufen beim Halten
        Assert.True(kb.Nav.Current!.Held);
        sim.Until(600); kb.OnUp(sim.At);                          // 1: 450–550 · 2: 550–650
        Assert.Equal(new[] { "2" }, typed);
        Assert.Equal(3, kb.Nav.Levels.Count);                     // bleibt offen, läuft jetzt von selbst
        Assert.False(kb.Nav.Current!.Held);
        sim.Until(720); kb.OnDown(sim.At); sim.Wait(20); kb.OnUp(sim.At);   // 1: 600–700 · 2: 700–800
        Assert.Equal(new[] { "2", "2" }, typed);
    }

    [Fact]
    public void Words_row_comes_right_after_the_commands_and_completes_the_word()
    {
        var p = new WordPredictor();
        p.AddBaseWords(new[] { "hallo", "haben", "ich" });
        var s = T.Fast();
        s.Keyboard.WordPrediction = true;
        var (kb, typed, _, sim) = Create(s, p);

        // Mit Wörtern: Befehle 0–50 · Wörter 50–150 · Grün 150–250 · Gelb 250–350
        kb.OnDown(sim.At); sim.Until(300); kb.OnUp(sim.At);      // Gelb
        sim.Until(320); kb.OnDown(sim.At);                        // „ghi“: g 320–420 · h 420–520
        sim.Until(450); kb.OnUp(sim.At);
        Assert.Equal("h", kb.CurrentWord);
        Assert.Equal("hallo", kb.Suggestions[0]);

        double t0 = 500;
        sim.Until(t0); kb.OnDown(sim.At);
        sim.Until(t0 + 100);
        Assert.Equal(SuggestionsRowTag.I, Tag(kb));
        kb.OnUp(sim.At);
        sim.Wait(20); kb.OnDown(sim.At); sim.Wait(20); kb.OnUp(sim.At);     // erstes Wort
        Assert.Equal("allo ", typed.Last());
    }

    [Fact]
    public void Punctuation_after_a_suggested_word_moves_up_to_the_word()
    {
        var p = new WordPredictor();
        p.AddBaseWords(new[] { "hallo" });
        var s = T.Fast();
        s.Keyboard.WordPrediction = true;
        var (kb, typed, cmds, sim) = Create(s, p);
        kb.SetContext("ha");
        kb.OnDown(sim.At); sim.Until(100); kb.OnUp(sim.At);      // Wörter
        sim.Wait(20); kb.OnDown(sim.At); sim.Wait(20); kb.OnUp(sim.At);
        Assert.Equal("llo ", typed.Last());
        Assert.Empty(cmds);

        // Satzzeichen-Taste (Grün unten, 2. Taste „.,?!“): das Leerzeichen des Vorschlags wird zurückgenommen
        var dot = kb.RootItems().Last().Children!().Last().Children!().First();
        dot.Execute!();
        Assert.Equal(new[] { KeyCommand.Backspace }, cmds);
        Assert.Equal(".", typed.Last());
    }

    [Fact]
    public void Context_from_the_field_gives_next_word_suggestions()
    {
        var p = new WordPredictor();
        p.AddBaseWords(new[] { "und", "morgen", "mit" });
        p.AddPhrases(new[] { "guten Morgen" });
        var s = T.Fast();
        s.Keyboard.WordPrediction = true;
        var (kb, _, _, _) = Create(s, p);
        kb.SetContext("Hallo, guten ");
        Assert.Equal("Morgen", kb.Suggestions[0]);               // nächstes Wort
        kb.SetContext("Hallo, guten m");
        Assert.Equal("Morgen", kb.Suggestions[0]);               // und beim Weiterschreiben vorn
        kb.SetContext("Das war gut. ");
        Assert.Equal("guten", kb.Suggestions[0]);                // Satzanfang: wie die Wendungen beginnen
    }

    [Fact]
    public void Words_row_keeps_its_place_even_without_suggestions()
    {
        var s = T.Fast();
        s.Keyboard.WordPrediction = true;
        var p = new WordPredictor();
        p.AddBaseWords(new[] { "hallo" });
        var (kb, _, _, _) = Create(s, p);
        var withWords = kb.RootItems();
        Assert.Equal(SuggestionsRowTag.I, withWords[1].Tag);     // gleich nach den Befehlen
        kb.PrivateField = true;                                   // Passwortfeld: keine Vorschläge
        Assert.Empty(kb.Suggestions);
        var without = kb.RootItems();
        Assert.Equal(withWords.Select(i => i.Tag), without.Select(i => i.Tag));   // der Takt bleibt gleich
    }

    [Fact]
    public void Lost_release_restarts_the_held_level_instead_of_selecting()
    {
        var (kb, typed, _, sim) = Create(T.Fast());
        kb.OnDown(sim.At);
        sim.Until(200);
        kb.OnDown(sim.At);                                        // zweites „Drücken“ ohne Loslassen dazwischen
        Assert.Single(kb.Nav.Levels);
        Assert.Equal(CommandsRowTag.I, Tag(kb));
        Assert.Empty(typed);
    }
}

/// <summary>Schreiben mit „Nur Tippen“: alles läuft von selbst, jedes Drücken nimmt das Markierte.</summary>
public class KeyboardTapTests
{
    [Fact]
    public void Every_press_selects_and_typing_continues_at_the_rows()
    {
        var (kb, typed, _, sim) = KeyboardHoldTests.Create(T.Fast(InteractionStyle.Tap));
        kb.OnDown(sim.At); sim.Until(20); kb.OnUp(sim.At);       // startet: Befehle 0–100 · Grün 100–200
        Assert.False(kb.Nav.Current!.Held);
        sim.Until(150); kb.OnDown(sim.At); sim.Wait(20); kb.OnUp(sim.At);   // Grün → Tasten ab 150
        sim.Until(180); kb.OnDown(sim.At); sim.Wait(20); kb.OnUp(sim.At);   // „abc“ → Buchstaben ab 180
        sim.Until(300); kb.OnDown(sim.At);                                   // a 180–280 · b 280–380
        Assert.Equal(new[] { "b" }, typed);
        sim.Wait(20); kb.OnUp(sim.At);
        Assert.True(kb.Nav.IsOpen);                               // gleich weiter mit den Zeilen
        Assert.Single(kb.Nav.Levels);
    }

    [Fact]
    public void Holding_the_switch_changes_nothing()
    {
        var (kb, typed, _, sim) = KeyboardHoldTests.Create(T.Fast(InteractionStyle.Tap));
        kb.OnDown(sim.At);
        sim.Until(150);                                           // gehalten – läuft trotzdem von selbst weiter
        Assert.Equal(new RowTag(0), kb.Nav.Current!.Current!.Tag);
        kb.OnUp(sim.At);                                          // Loslassen wählt nichts
        Assert.Single(kb.Nav.Levels);
        Assert.Empty(typed);
    }

    [Fact]
    public void Backspace_goes_back_to_the_rows()
    {
        var (kb, _, cmds, sim) = KeyboardHoldTests.Create(T.Fast(InteractionStyle.Tap));
        kb.OnDown(sim.At); sim.Until(20); kb.OnUp(sim.At);       // Befehle 0–100
        sim.Until(50); kb.OnDown(sim.At); sim.Wait(20); kb.OnUp(sim.At);    // Befehle: ␣ 50–150 · ⌫ 150–250
        sim.Until(200); kb.OnDown(sim.At); sim.Wait(20); kb.OnUp(sim.At);
        Assert.Equal(new[] { KeyCommand.Backspace }, cmds);
        Assert.Single(kb.Nav.Levels);                             // wieder ganz oben, wie nach einem Buchstaben
        Assert.Equal(RowsRootTag.I, kb.Nav.RootTag);
    }

    [Fact]
    public void End_field_goes_back_one_level()
    {
        var (kb, _, _, sim) = KeyboardHoldTests.Create(T.Fast(InteractionStyle.Tap));
        kb.OnDown(sim.At); sim.Until(20); kb.OnUp(sim.At);
        sim.Until(150); kb.OnDown(sim.At); sim.Wait(20); kb.OnUp(sim.At);   // Grün: abc 150–250 · def 250–350 · ↩ 350–450
        sim.Until(380);
        Assert.Equal("zurück", kb.Nav.NeutralMeaning);
        kb.OnDown(sim.At); sim.Wait(20); kb.OnUp(sim.At);
        Assert.Single(kb.Nav.Levels);
        Assert.True(kb.Nav.IsOpen);
    }
}

/// <summary>Morse-Tastatur: kurz = Punkt, lang = Strich, Pause schreibt, sehr lang = Befehle.</summary>
public class MorseTests
{
    private static (KeyboardController kb, List<string> typed, List<KeyCommand> cmds, Sim sim) Create(
        InteractionStyle style = InteractionStyle.Wortampel)
    {
        var s = T.Fast(style);
        s.Keyboard.Kind = KeyboardKind.Morse;
        s.Keyboard.Morse.Tempo = MorseTempo.Eigen;
        s.Timing.DebounceMs = 0;                                  // Kurzzeiten im Test: Punkt unter 50 ms
        s.Keyboard.Morse.PauseMs = 300;
        s.Keyboard.Morse.CommandHoldMs = 400;
        return KeyboardHoldTests.Create(s);
    }

    private static void Press(KeyboardController kb, Sim sim, double ms)
    {
        kb.OnDown(sim.At); sim.Wait(ms); kb.OnUp(sim.At); sim.Wait(20);
    }

    [Fact]
    public void Code_table_is_consistent()
    {
        Assert.Equal("a", MorseCode.Lookup(".-"));
        Assert.Equal("ö", MorseCode.Lookup("---."));
        Assert.Equal("ß", MorseCode.Lookup("...--.."));
        Assert.Equal(".-", MorseCode.CodeOf("a"));
        Assert.True(MorseCode.IsPrefix("...--"));
        Assert.False(MorseCode.IsPrefix("......"));
        var tree = MorseCode.Tree(4);
        Assert.Equal(2 + 4 + 8 + 16, tree.Count);
        Assert.Equal(26, tree.Count(n => n.Text is { Length: 1 } t && t[0] is >= 'a' and <= 'z'));
        Assert.Equal("· −", MorseCode.Pretty(".-"));
    }

    [Fact]
    public void Short_and_long_presses_and_a_pause_type_a_letter()
    {
        var (kb, typed, _, sim) = Create();
        Press(kb, sim, 20);                                       // ·
        Assert.Equal(".", kb.Morse.Code);
        kb.OnDown(sim.At); sim.Wait(60);
        Assert.Equal(".-", kb.Morse.CodeWithPress(sim.At));      // schon beim Halten: wird ein Strich
        kb.OnUp(sim.At);
        Assert.Empty(typed);                                      // erst nach der Pause
        sim.Wait(310);
        Assert.Equal(new[] { "a" }, typed);
        Assert.True(kb.Idle);
        Assert.False(kb.Nav.IsOpen);
    }

    [Fact]
    public void Unknown_code_types_nothing()
    {
        var (kb, typed, _, sim) = Create();
        Code(kb, sim, "--.--");                                   // −−·−− gibt es nicht – sofort verworfen
        Assert.Empty(typed);
        Assert.Equal("", kb.Morse.Code);
        Assert.True(kb.Morse.LastWasUnknown);
    }

    /// <summary>Gibt einen Code ein (· = 20 ms, − = 60 ms) – ohne die Pause danach.</summary>
    private static void Code(KeyboardController kb, Sim sim, string code)
    {
        foreach (char c in code) Press(kb, sim, c == '.' ? 20 : 60);
    }

    private static void Letter(KeyboardController kb, Sim sim, string code)
    {
        Code(kb, sim, code);
        sim.Wait(310);
    }

    [Fact]
    public void Six_dots_delete_the_last_character()
    {
        var (kb, typed, cmds, sim) = Create();
        Letter(kb, sim, ".-");                                    // a
        Letter(kb, sim, "......");                                // Irrung
        Assert.Equal(new[] { "a" }, typed);
        Assert.Equal(new[] { KeyCommand.Backspace }, cmds);
        Assert.Equal("", kb.CurrentWord);
    }

    [Fact]
    public void A_long_pause_after_a_letter_writes_a_space()
    {
        var (kb, typed, _, sim) = Create();
        kb.Settings.Keyboard.Morse.WordPauseMs = 1100;            // mindestens Pause (300) + 800
        Letter(kb, sim, "....");                                  // h
        Assert.Equal(new[] { "h" }, typed);
        Assert.True(kb.Morse.WordPauseProgress(sim.At) > 0);
        sim.Wait(900);
        Assert.Equal(new[] { "h", " " }, typed);
        sim.Wait(3000);                                           // nur einmal
        Assert.Equal(2, typed.Count);
    }

    [Fact]
    public void Suggestions_come_first_when_holding_long()
    {
        var p = new WordPredictor();
        p.AddBaseWords(new[] { "hallo", "haus" });
        var s = T.Fast();
        s.Keyboard.Kind = KeyboardKind.Morse;
        s.Keyboard.WordPrediction = true;
        s.Keyboard.Morse.Tempo = MorseTempo.Eigen;
        s.Timing.DebounceMs = 0;
        s.Keyboard.Morse.PauseMs = 300;
        s.Keyboard.Morse.CommandHoldMs = 400;
        var (kb, typed, _, sim) = KeyboardHoldTests.Create(s, p);
        Letter(kb, sim, "....");                                  // h
        kb.OnDown(sim.At);
        sim.Wait(420);                                            // Befehle: der erste Vorschlag leuchtet sofort
        Assert.Equal("✎ hallo", kb.Nav.Current!.Current!.Label);
        kb.OnUp(sim.At);
        Assert.Equal(new[] { "h", "allo " }, typed);
    }

    [Fact]
    public void Unknown_words_are_corrected_and_backspace_undoes_it()
    {
        var p = new WordPredictor();
        p.AddBaseWords(new[] { "hallo", "haus", "heute" });
        var s = T.Fast();
        s.Keyboard.Kind = KeyboardKind.Morse;
        var (kb, typed, cmds, _) = KeyboardHoldTests.Create(s, p);
        foreach (var c in "hetllo") kb.WriteMorse(c.ToString());  // „a“ (·−) zerfiel in „e t“ (· −)
        kb.MorseSpace();
        Assert.Equal("hetllo".Length, cmds.Count(c => c == KeyCommand.Backspace));
        Assert.Equal(new[] { "hallo", " " }, typed.TakeLast(2));
        Assert.Equal("hetllo → hallo", kb.CorrectionNote);

        cmds.Clear();
        kb.MorseBackspace();                                      // zurücknehmen
        Assert.Equal("hallo ".Length, cmds.Count);
        Assert.Equal("hetllo", typed.Last());
        Assert.Null(kb.CorrectionNote);
        Assert.Equal("hetllo", kb.CurrentWord);
    }

    [Fact]
    public void Morse_distance_prefers_typical_errors()
    {
        var p = new WordPredictor();
        p.AddBaseWords(new[] { "hallo", "haus", "heute", "tag" });
        Assert.Equal("hallo", AutoCorrect.Morse(p, "hetllo"));    // Pause zu lang
        Assert.Equal("haus", AutoCorrect.Morse(p, "hius"));       // Punkt statt Strich
        Assert.Equal("Tag", AutoCorrect.Morse(p, "Tig"));         // · · statt · −; Großschreibung bleibt
        Assert.Null(AutoCorrect.Morse(p, "heute"));               // bekannt
        Assert.Null(AutoCorrect.Morse(p, "xyzzy"));               // nichts Passendes
    }

    [Fact]
    public void Holding_long_in_the_middle_of_a_letter_discards_it()
    {
        var (kb, typed, cmds, sim) = Create();
        Press(kb, sim, 20);                                       // · – noch offen
        Assert.True(kb.Morse.HoldDiscards);
        kb.OnDown(sim.At);
        sim.Wait(420);                                            // lange gehalten: verworfen, keine Befehle
        Assert.Equal("", kb.Morse.Code);
        Assert.True(kb.Morse.LastDiscarded);
        Assert.False(kb.Nav.IsOpen);
        kb.OnUp(sim.At);
        sim.Wait(400);
        Assert.Empty(typed);
        Assert.Empty(cmds);
        Letter(kb, sim, "-");                                     // neu anfangen: t
        Assert.Equal(new[] { "t" }, typed);
    }

    [Fact]
    public void No_space_comes_by_itself_by_default()
    {
        var s = new AppSettings();
        Assert.Equal(0, s.Keyboard.Morse.WordPauseMs);
        Assert.False(s.Feedback.Sounds);
        var (kb, typed, _, sim) = Create();
        kb.Settings.Keyboard.Morse.WordPauseMs = 0;
        Letter(kb, sim, "....");                                  // h
        sim.Wait(10000);
        Assert.Equal(new[] { "h" }, typed);
    }

    [Fact]
    public void Fast_morse_tempo_types_quickly()
    {
        var s = T.Fast();
        s.Keyboard.Kind = KeyboardKind.Morse;
        s.Keyboard.Morse.Tempo = MorseTempo.SehrSchnell;
        var (kb, typed, _, sim) = KeyboardHoldTests.Create(s);
        var tm = s.Keyboard.Morse.Timings(s.Timing);
        Assert.Equal(170, tm.Dash);
        foreach (char c in "...")                                 // s: drei schnelle Punkte
            Press(kb, sim, 80);
        sim.Wait(tm.Pause + 20);
        Press(kb, sim, 250); Press(kb, sim, 250); Press(kb, sim, 250);   // o: drei Striche
        sim.Wait(tm.Pause + 20);
        Assert.Equal(new[] { "s", "o" }, typed);
    }

    [Fact]
    public void Holding_long_without_an_open_letter_runs_the_commands()
    {
        var (kb, typed, cmds, sim) = Create();
        Letter(kb, sim, ".");                                     // e – geschrieben
        kb.OnDown(sim.At);
        sim.Wait(400);                                            // nichts offen: die Befehle laufen
        Assert.Equal(new[] { "e" }, typed);
        Assert.True(kb.Nav.IsOpen);
        Assert.Equal(MorseCommandsTag.I, kb.Nav.RootTag);
        Assert.Equal("␣ Leerzeichen", kb.Nav.Current!.Current!.Label);
        sim.Wait(150);                                            // ␣ 0–100 · ⌫ 100–200
        kb.OnUp(sim.At);                                          // Loslassen nimmt ⌫
        Assert.Equal(new[] { KeyCommand.Backspace }, cmds);
        Assert.False(kb.Nav.IsOpen);                              // weiter morsen
        Assert.Equal("", kb.Morse.Code);
        Press(kb, sim, 60);                                       // − (t)
        sim.Wait(310);
        Assert.Equal(new[] { "e", "t" }, typed);
    }

    [Fact]
    public void Morse_works_the_same_with_tap_only()
    {
        var (kb, typed, _, sim) = Create(InteractionStyle.Tap);
        Press(kb, sim, 60); Press(kb, sim, 20);                   // − · = n
        sim.Wait(310);
        Assert.Equal(new[] { "n" }, typed);
    }

    [Fact]
    public void Abort_drops_the_open_code()
    {
        var (kb, typed, _, sim) = Create();
        Press(kb, sim, 20);
        kb.Abort();
        sim.Wait(400);
        Assert.Empty(typed);
    }
}

public class PredictorTests
{
    [Fact]
    public void Learned_words_need_two_uses_and_then_rank_first()
    {
        var p = new WordPredictor();
        p.AddBaseWords(new[] { "haben", "hallo" });
        p.Learn("hand");
        Assert.DoesNotContain("hand", p.Suggest("ha", 3));     // ein Tippfehler wird nicht sofort vorgeschlagen
        p.Learn("hand");
        p.Learn("hand");
        p.Learn("hand");
        Assert.Equal("hand", p.Suggest("ha", 3)[0]);
    }

    [Fact]
    public void Builtin_list_loads()
    {
        var p = new WordPredictor();
        p.LoadBuiltIn();
        Assert.True(p.Count > 1500);
        Assert.Contains("ich", p.Suggest("i", 5));
        Assert.Equal(4, p.Top(4).Count);
        Assert.Equal("Morgen", p.Next("guten", 4)[0]);
        Assert.Contains("ich", p.Next(WordPredictor.SentenceStart, 4));
        Assert.Contains("möchte", p.Next("ich", 4));
        Assert.Equal(4, p.Next(null, 4).Count);                  // ohne Zusammenhang: die häufigsten Wörter
    }

    [Fact]
    public void Word_pairs_are_learned_and_survive_saving()
    {
        var p = new WordPredictor();
        p.AddBaseWords(new[] { "und", "ist", "das" });
        p.Learn("Anna", "liebe");
        p.Learn("Anna", "liebe");
        Assert.Equal("Anna", p.Next("liebe", 3)[0]);
        Assert.Equal("Anna", p.Suggest("a", 3, "liebe")[0]);

        var file = Path.Combine(Path.GetTempPath(), "mousescan-test-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            p.SaveUserWords(file);
            var q = new WordPredictor();
            q.AddBaseWords(new[] { "und", "ist", "das" });
            q.LoadUserWords(file);
            Assert.Equal("Anna", q.Next("liebe", 3)[0]);
            Assert.Contains("Anna", q.Suggest("an", 3));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void Nothing_is_learned_in_password_fields()
    {
        var p = new WordPredictor();
        var (kb, _, _, sim) = KeyboardHoldTests.Create(T.Fast(), p);
        kb.PrivateField = true;
        for (int i = 0; i < 3; i++)
        {
            double t0 = sim.Now + 50;
            sim.Until(t0);
            kb.OnDown(sim.At); sim.Until(t0 + 100); kb.OnUp(sim.At);
            sim.Until(t0 + 120); kb.OnDown(sim.At); sim.Until(t0 + 150); kb.OnUp(sim.At);
        }
        Assert.Equal("aaa", kb.CurrentWord);
        kb.SetContext("");
        Assert.Equal(0, p.Count);
    }
}

/// <summary>
/// Klick-Modus. Bildschirm 1000 × 500, Linie 1 s pro Durchlauf: senkrechte Linie 1 px/ms, waagerechte 0,5 px/ms.
/// Menü beim Halten: Klicken 0–50 · Scrollen 50–150 · Schreiben 150–250 · Seite zurück 250–350 ·
/// Doppelklick 350–450 · Rechtsklick 450–550 · Mehr 550–650.
/// Scroll-Modus beim Halten: Runter 0–50 · Hoch 50–150 · Klicken 150–250 · Andere Stelle 250–350.
/// </summary>
public class DesktopTests
{
    private sealed class Rig
    {
        public required DesktopController D;
        public required Sim Sim;
        public List<(ClickKind k, int x, int y, ScreenElement? el)> Clicks = new();
        public List<(int x1, int y1, int x2, int y2)> Drags = new();
        public List<ScrollDir> Scrolls = new();
        public (int x, int y) ScrollAt;
        public List<SystemAction> Sys = new();
        public List<(int x, int y)> Moves = new();
        public int Keyboard, Sleep, Setup, TargetRequests;

        public void Press(double ms = 20) { D.OnDown(Sim.At); Sim.Wait(ms); D.OnUp(Sim.At); }
        /// <summary>Taster halten bis zum absoluten Zeitpunkt (ab Beginn des Haltens gerechnet) und loslassen.</summary>
        public void HoldFor(double ms) { D.OnDown(Sim.At); Sim.Wait(ms); D.OnUp(Sim.At); }
    }

    private static Rig Create(AppSettings? settings = null)
    {
        var s = settings ?? T.Fast();
        var d = new DesktopController(s);
        d.SetBounds(1000, 500);
        var rig = new Rig { D = d, Sim = new Sim(d.Tick) };
        d.Click += (k, x, y, el) => rig.Clicks.Add((k, x, y, el));
        d.Drag += (a, b, c, e) => rig.Drags.Add((a, b, c, e));
        d.PointerMove += (x, y) => rig.Moves.Add((x, y));
        d.Scroll += (dir, x, y) => { rig.Scrolls.Add(dir); rig.ScrollAt = (x, y); };
        d.System += rig.Sys.Add;
        d.SwitchToKeyboardRequested += () => rig.Keyboard++;
        d.SleepRequested += () => rig.Sleep++;
        d.SetupRequested += () => rig.Setup++;
        d.TargetsRequested += () => rig.TargetRequests++;
        return rig;
    }

    /// <summary>Punkt mit dem Linien-Scan wählen (Linie läuft bereits ab <paramref name="lineStart"/>).</summary>
    private static void Pick(Rig r, double lineStart, double x, double y)
    {
        r.Sim.Until(lineStart + x);          // 1 px/ms
        r.Press();
        double yStart = r.Sim.Now;
        r.Sim.Until(yStart + y * 2);         // 0,5 px/ms
        r.Press();
    }

    [Fact]
    public void Short_tap_starts_the_line_scan_then_aim_and_press_to_click()
    {
        var r = Create();
        r.Press();                                               // kurz tippen = Klicken
        Assert.Equal(DesktopPhase.SweepX, r.D.Phase);
        Assert.Equal(1, r.TargetRequests);
        Pick(r, 20, 400, 200);
        Assert.Equal(DesktopPhase.Aimed, r.D.Phase);             // das Ziel steht
        Assert.Empty(r.Clicks);
        Confirm(r);                                              // noch einmal kurz drücken = Linksklick
        var c = Assert.Single(r.Clicks);
        Assert.Equal(ClickKind.Left, c.k);
        Assert.InRange(c.x, 395, 405);
        Assert.InRange(c.y, 195, 205);
        Assert.Equal(DesktopPhase.Idle, r.D.Phase);
    }

    [Fact]
    public void Line_runs_back_and_forth_and_then_gives_up_quietly()
    {
        var r = Create();
        r.Press();
        r.Sim.Until(20 + 1500);                                   // hin (1000 ms) und halb zurück
        Assert.InRange(r.D.LineX, 480, 520);
        r.Sim.Until(20 + 4100);                                   // zwei Durchläufe (hin und zurück) vorbei
        Assert.Equal(DesktopPhase.Idle, r.D.Phase);
        Assert.Empty(r.Clicks);
    }

    [Fact]
    public void Line_stops_exactly_where_it_is_when_pressed()
    {
        var s = T.Fast();
        s.Timing.ReactionGraceMs = 120;                           // gilt für Menüfelder – die Linie nimmt nur die Anzeigeverzögerung zurück
        var r = Create(s);
        r.Press();
        r.Sim.Until(20 + 400);
        r.D.OnDown(r.Sim.At);
        double seen = 400 - TimingSettings.DisplayLagMs;          // 1000 px/s: so weit war sie auf dem Bildschirm
        Assert.InRange(r.D.LineX, seen - 2, seen + 2);            // kein weiterer Sprung zurück
        r.Sim.Wait(40);                                           // kurzer Druck: die Linie bleibt stehen
        r.D.OnUp(r.Sim.At);
        Assert.InRange(r.D.FixedX!.Value, seen - 2, seen + 2);
    }

    [Fact]
    public void Holding_after_the_stop_lets_the_line_run_back_slowly()
    {
        var r = Create();
        r.Press();
        r.Sim.Until(20 + 400);
        r.D.OnDown(r.Sim.At);                                     // Linie hält bei 400
        r.Sim.Wait(50 + 200);                                     // nach der Tipp-Zeit: 0,25 px/ms zurück
        Assert.Equal(DesktopPhase.FineX, r.D.Phase);
        Assert.InRange(r.D.LineX, 345, 355);
        r.Sim.Wait(600);                                          // weiter halten: weiter zurück, kein Pendeln
        Assert.InRange(r.D.LineX, 195, 205);
        r.D.OnUp(r.Sim.At);
        Assert.Equal(DesktopPhase.SweepY, r.D.Phase);
        Assert.InRange(r.D.FixedX!.Value, 195, 205);
    }

    [Fact]
    public void Back_means_where_the_line_came_from()
    {
        var r = Create();
        r.Press();
        r.Sim.Until(20 + 1500);                                   // Rückweg: die Linie läuft nach links, steht bei 500
        r.D.OnDown(r.Sim.At);
        r.Sim.Wait(50 + 200);
        Assert.InRange(r.D.LineX, 545, 555);                      // zurück heißt hier: nach rechts
        r.D.OnUp(r.Sim.At);
    }

    [Fact]
    public void Very_long_hold_in_fine_adjust_cancels_instead_of_clicking()
    {
        var s = T.Fast();
        s.Timing.CancelHoldMs = 500;
        var r = Create(s);
        r.Press();
        r.Sim.Until(420);
        r.D.OnDown(r.Sim.At);
        r.Sim.Wait(600);
        Assert.True(r.D.FineCancels(r.Sim.At));
        r.D.OnUp(r.Sim.At);
        Assert.Equal(DesktopPhase.Idle, r.D.Phase);
        Assert.Empty(r.Clicks);
    }

    [Fact]
    public void Scroll_mode_tap_goes_down_hold_reaches_up_and_clicking_leaves()
    {
        var r = Create();
        r.HoldFor(100);                                           // ⇕ Scrollen
        Assert.True(r.D.ScrollMode);
        Assert.Equal(DesktopPhase.Idle, r.D.Phase);
        Assert.Equal((500, 250), r.D.ScrollPoint);                // ohne Auskunft der App: Bildschirmmitte
        Assert.Empty(r.Scrolls);

        r.Sim.Wait(50); r.Press();                                // kurz tippen = runter
        r.Sim.Wait(50); r.Press();
        Assert.Equal(new[] { ScrollDir.Down, ScrollDir.Down }, r.Scrolls);
        Assert.Equal((500, 250), r.ScrollAt);
        Assert.Equal(DesktopPhase.Idle, r.D.Phase);
        Assert.Empty(r.Clicks);

        r.Sim.Wait(50); r.HoldFor(100);                           // ▲ Hoch
        Assert.Equal(ScrollDir.Up, r.Scrolls.Last());
        Assert.True(r.D.ScrollMode);

        r.Sim.Wait(50); r.HoldFor(200);                           // 🖱 Klicken: zurück in den Klick-Modus
        Assert.False(r.D.ScrollMode);
        Assert.Equal(DesktopPhase.Idle, r.D.Phase);
        r.Sim.Wait(50); r.Press();
        Assert.Equal(DesktopPhase.SweepX, r.D.Phase);             // kurz tippen klickt wieder
        Assert.Equal(3, r.Scrolls.Count);
    }

    [Fact]
    public void Scroll_point_comes_from_the_app_and_can_be_moved_with_the_lines()
    {
        var r = Create();
        r.D.ScrollPointProvider = () => (300, 200);               // Mitte des aktiven Fensters
        r.HoldFor(100);
        Assert.Equal((300, 200), r.D.ScrollPoint);

        r.Sim.Wait(50); r.HoldFor(300);                           // ✥ Andere Stelle
        Assert.Equal(DesktopPhase.SweepX, r.D.Phase);
        Assert.Equal(ClickKind.Point, r.D.PendingClick);
        Assert.Equal(0, r.TargetRequests);                        // kein Ziel-Magnet: der Punkt selbst zählt
        Pick(r, r.Sim.Now, 700, 100);
        Assert.Empty(r.Clicks);                                   // es wird nicht geklickt
        Assert.True(r.D.ScrollMode);
        Assert.InRange(r.D.ScrollPoint.X, 694, 706);
        Assert.InRange(r.D.ScrollPoint.Y, 94, 106);

        r.Sim.Wait(50); r.Press();
        Assert.Equal(r.D.ScrollPoint, r.ScrollAt);
    }

    [Fact]
    public void Scroll_mode_ends_with_a_mode_change()
    {
        var r = Create();
        r.HoldFor(100);
        Assert.True(r.D.ScrollMode);
        r.D.Reset();
        Assert.False(r.D.ScrollMode);
        Assert.Equal("Klicken", r.D.RootItems()[0].Label);
    }

    [Fact]
    public void Tap_style_scrolling_repeats_with_every_press()
    {
        var r = Create(T.Fast(InteractionStyle.Tap));
        r.Press();                                                // Menü läuft: Klicken 0–100 · Scrollen 100–200
        r.Sim.Until(150);
        r.Press();
        Assert.True(r.D.ScrollMode);

        r.Sim.Wait(50); r.Press();                                // Auswahl läuft: Runter zuerst
        r.Sim.Wait(30); r.Press();                                // nimmt Runter – die Markierung bleibt darauf stehen
        r.Sim.Wait(30); r.Press();
        r.Sim.Wait(30); r.Press();
        Assert.Equal(new[] { ScrollDir.Down, ScrollDir.Down, ScrollDir.Down }, r.Scrolls);
        r.Sim.Wait(120); r.Press();                               // einen Takt später leuchtet Hoch
        Assert.Equal(ScrollDir.Up, r.Scrolls.Last());
    }

    [Fact]
    public void Menu_entries_keyboard_and_back()
    {
        var r = Create();
        r.HoldFor(200);
        Assert.Equal(1, r.Keyboard);
        Assert.Equal(DesktopPhase.Idle, r.D.Phase);
        r.Sim.Wait(50);
        r.HoldFor(300);
        Assert.Equal(new[] { SystemAction.Back }, r.Sys);
    }

    [Fact]
    public void Double_and_right_click_apply_to_the_next_click_only()
    {
        var r = Create();
        r.HoldFor(500);                                           // Rechtsklick
        Assert.Equal(ClickKind.Right, r.D.PendingClick);
        Assert.Equal(DesktopPhase.SweepX, r.D.Phase);
        Pick(r, r.Sim.Now, 300, 100);
        Assert.Equal(ClickKind.Right, r.Clicks.Single().k);
        Assert.Equal(ClickKind.Left, r.D.PendingClick);

        r.Sim.Wait(50);
        r.Press();
        Pick(r, r.Sim.Now, 300, 100);
        Confirm(r);
        Assert.Equal(2, r.Clicks.Count);
        Assert.Equal(ClickKind.Left, r.Clicks.Last().k);
    }

    [Fact]
    public void Holding_to_the_end_of_the_menu_does_nothing()
    {
        var r = Create();
        r.D.OnDown(r.Sim.At);
        r.Sim.Until(1500);
        Assert.True(r.D.RootRunEnded);
        r.D.OnUp(r.Sim.At);
        Assert.Equal(DesktopPhase.Idle, r.D.Phase);
        Assert.Empty(r.Clicks);
        Assert.Empty(r.Scrolls);
    }

    // ------------------------------------------------------------------ Klickart nach dem Zielen, Hover
    // Nach der zweiten Linie steht das Ziel. Der nächste Druck öffnet die Auswahl, solange er gehalten wird:
    // Linksklick 0–100 · Rechtsklick 100–200 · Doppelklick 200–300 · Ziehen 300–400 · Zeigen 400–500 · danach ✕.

    /// <summary>Kurz tippen, erste Linie bei x anhalten, zweite Linie bis y laufen lassen (noch nicht gedrückt).</summary>
    private static void ToSecondLine(Rig r, double x, double y)
    {
        r.Press();
        r.Sim.Until(r.Sim.Now + x);
        r.Press();
        r.Sim.Wait(y * 2);
    }

    /// <summary>Beide Linien anhalten: Das Ziel steht bei (x, y), der Taster ist wieder frei.</summary>
    private static void ToTarget(Rig r, double x, double y)
    {
        ToSecondLine(r, x, y);
        r.Press();
        r.Sim.Wait(30);
    }

    /// <summary>Am Ziel kurz drücken = Linksklick.</summary>
    private static void Confirm(Rig r)
    {
        r.Sim.Wait(30);
        r.Press();
    }

    [Fact]
    public void Holding_at_the_second_line_runs_it_back_and_then_the_target_stands()
    {
        var r = Create();
        ToSecondLine(r, 400, 200);
        r.D.OnDown(r.Sim.At);
        Assert.Equal(DesktopPhase.FineY, r.D.Phase);              // Halten ist an beiden Linien die Feineinstellung
        r.Sim.Wait(50 + 200);
        Assert.InRange(r.D.LineY, 170, 180);
        r.D.OnUp(r.Sim.At);
        Assert.Equal(DesktopPhase.Aimed, r.D.Phase);              // es wird noch nicht geklickt
        Assert.Empty(r.Clicks);
        Assert.InRange(r.D.ChoicePoint.Y, 170, 180);
        Assert.InRange(r.Moves.Last().y, 170, 180);               // der Mauszeiger steht am Ziel
        Assert.False(r.D.Nav.IsOpen);
    }

    [Fact]
    public void Pressing_again_at_the_target_offers_the_click_choice()
    {
        var r = Create();
        ToTarget(r, 400, 200);
        r.D.OnDown(r.Sim.At);
        Assert.Equal(DesktopPhase.Choice, r.D.Phase);
        Assert.Equal("Linksklick", Lit(r));
        r.Sim.Wait(150);
        Assert.Equal("Rechtsklick", Lit(r));
        Assert.InRange(r.D.LineY, 195, 205);                      // die Linie bewegt sich dabei nicht mehr
        Assert.Empty(r.Clicks);                                   // entschieden wird erst beim Loslassen
        r.D.OnUp(r.Sim.At);
        var c = Assert.Single(r.Clicks);
        Assert.Equal(ClickKind.Right, c.k);
        Assert.InRange(c.x, 395, 405);
        Assert.InRange(c.y, 195, 205);
        Assert.Equal(DesktopPhase.Idle, r.D.Phase);
    }

    [Fact]
    public void A_short_press_at_the_target_is_a_plain_left_click()
    {
        var r = Create();
        ToTarget(r, 400, 200);
        r.Press();
        Assert.Equal(ClickKind.Left, Assert.Single(r.Clicks).k);

        r.Sim.Wait(50);
        ToTarget(r, 400, 200);
        r.HoldFor(80);                                            // länger als „kurz tippen“ (50 ms), aber noch Linksklick
        Assert.Equal(2, r.Clicks.Count);
        Assert.Equal(ClickKind.Left, r.Clicks.Last().k);
    }

    [Fact]
    public void Releasing_at_the_end_of_the_click_choice_does_not_click()
    {
        var r = Create();
        ToTarget(r, 400, 200);
        r.D.OnDown(r.Sim.At);
        r.Sim.Wait(700);
        Assert.True(r.D.Nav.Current!.Parked);
        Assert.False(r.D.RootRunEnded);                           // hier blendet weiteres Halten nichts aus
        r.D.OnUp(r.Sim.At);
        Assert.Empty(r.Clicks);
        Assert.Equal(DesktopPhase.Idle, r.D.Phase);
    }

    [Fact]
    public void The_target_waits_only_for_a_while()
    {
        var s = T.Fast();
        s.Mouse.AimWaitSeconds = 1;
        var r = Create(s);
        ToTarget(r, 400, 200);
        r.Sim.Wait(800);
        Assert.Equal(DesktopPhase.Aimed, r.D.Phase);
        r.Sim.Wait(300);
        Assert.Equal(DesktopPhase.Idle, r.D.Phase);               // niemand drückt: kein Klick, der Zeiger bleibt
        Assert.Empty(r.Clicks);
        Assert.InRange(r.Moves.Last().y, 195, 205);
    }

    [Fact]
    public void Click_choice_starts_a_drag_from_the_chosen_point()
    {
        var r = Create();
        ToTarget(r, 200, 100);
        r.HoldFor(350);                                           // Ziehen
        Assert.Equal(DesktopPhase.SweepX, r.D.Phase);
        Assert.Equal((200, 100), (Near(r.D.DragFrom!.Value.X, 200), Near(r.D.DragFrom!.Value.Y, 100)));
        Pick(r, r.Sim.Now, 600, 300);                             // am Ziel gibt es keine Auswahl mehr
        var d = Assert.Single(r.Drags);
        Assert.InRange(d.x2, 590, 610);
        Assert.InRange(d.y2, 290, 310);
        Assert.Empty(r.Clicks);
    }

    [Fact]
    public void Pointer_follows_the_second_line_and_can_stay_without_a_click()
    {
        var r = Create();
        r.Press();
        r.Sim.Until(r.Sim.Now + 400);
        Assert.Empty(r.Moves);                                    // an der ersten Linie steht die Stelle noch nicht fest
        r.Press();
        r.Sim.Wait(400);
        Assert.True(r.Moves.Count > 10);
        Assert.InRange(r.Moves.Last().x, 395, 405);
        Assert.InRange(r.Moves.Last().y, 195, 205);

        r.Press();                                                // Ziel steht
        r.Sim.Wait(30);
        r.HoldFor(450);                                           // Zeigen: Zeiger bleibt, kein Klick
        Assert.Empty(r.Clicks);
        Assert.InRange(r.Moves.Last().y, 195, 205);
        Assert.Equal(DesktopPhase.Idle, r.D.Phase);
    }

    [Fact]
    public void Click_kind_can_be_chosen_beforehand_and_hover_switched_off()
    {
        var s = T.Fast();
        s.Mouse.HoverFollow = false;
        s.Mouse.ClickChoice = false;                              // Klickart „vorher“: aus dem Menü
        var r = Create(s);
        Assert.False(r.D.ChoiceAhead);
        ToSecondLine(r, 400, 200);
        Assert.Empty(r.Moves);
        r.D.OnDown(r.Sim.At);
        Assert.Equal(DesktopPhase.FineY, r.D.Phase);
        r.Sim.Wait(50 + 200);
        Assert.InRange(r.D.LineY, 170, 180);
        r.D.OnUp(r.Sim.At);
        Assert.Equal(ClickKind.Left, Assert.Single(r.Clicks).k);  // nach der zweiten Linie wird sofort geklickt
        Assert.Equal(DesktopPhase.Idle, r.D.Phase);
    }

    [Fact]
    public void A_click_kind_from_the_menu_skips_the_choice()
    {
        var r = Create();
        r.HoldFor(500);                                           // Rechtsklick aus dem Menü
        Assert.False(r.D.ChoiceAhead);
        Pick(r, r.Sim.Now, 300, 100);
        Assert.Equal(ClickKind.Right, Assert.Single(r.Clicks).k);
        Assert.Equal(DesktopPhase.Idle, r.D.Phase);
    }

    [Fact]
    public void Tap_style_runs_the_click_choice_by_itself_after_aiming()
    {
        var r = Create(T.Fast(InteractionStyle.Tap));
        r.Press();                                                // Menü läuft von selbst: Klicken zuerst
        r.Sim.Until(50);
        r.Press();
        Pick(r, r.Sim.Now, 250, 100);
        Assert.Equal(DesktopPhase.Choice, r.D.Phase);             // kein Halten nötig
        Assert.Equal("Linksklick", Lit(r));
        Assert.Empty(r.Clicks);
        r.Sim.Wait(130);
        Assert.Equal("Rechtsklick", Lit(r));
        r.D.OnDown(r.Sim.At);                                     // Drücken nimmt …
        Assert.Empty(r.Clicks);
        r.Sim.Wait(20);
        r.D.OnUp(r.Sim.At);                                       // … geklickt wird, wenn der Taster wieder frei ist
        var c = Assert.Single(r.Clicks);
        Assert.Equal(ClickKind.Right, c.k);
        Assert.InRange(c.x, 245, 255);
        Assert.Equal(DesktopPhase.Idle, r.D.Phase);
    }

    [Fact]
    public void Tap_style_click_choice_closes_by_itself_without_a_click()
    {
        var r = Create(T.Fast(InteractionStyle.Tap));
        r.Press();
        r.Sim.Until(50);
        r.Press();
        Pick(r, r.Sim.Now, 250, 100);
        r.Sim.Wait(2 * 600 + 100);                                // 5 Felder + ✕, zwei Runden
        Assert.Equal(DesktopPhase.Idle, r.D.Phase);
        Assert.Empty(r.Clicks);
    }

    [Fact]
    public void Click_choice_can_aim_again()
    {
        var s = T.Fast();
        s.Menus.Choice = new() { "again" };
        var r = Create(s);
        ToTarget(r, 400, 200);
        r.HoldFor(150);                                           // Neu zielen
        Assert.Equal(DesktopPhase.SweepY, r.D.Phase);
        Assert.InRange(r.D.FixedX!.Value, 395, 405);              // die senkrechte Linie bleibt
        r.Sim.Wait(100);
        r.Press();
        Assert.Equal(DesktopPhase.Aimed, r.D.Phase);
        Confirm(r);
        var c = Assert.Single(r.Clicks);
        Assert.InRange(c.y, 45, 55);
    }

    // ------------------------------------------------------------------ Eigene Menüs, Tempo je Bereich

    [Fact]
    public void Menus_follow_the_settings()
    {
        var s = T.Fast();
        s.Menus.Main = new() { "keyboard", "volup", "gibt-es-nicht", "keyboard" };
        s.Menus.More = new() { "scroll", "volup" };
        s.Menus.Normalize();
        Assert.Equal(new[] { "keyboard", "volup" }, s.Menus.Main);
        Assert.Equal(new[] { "scroll", "setup" }, s.Menus.More);  // jeder Eintrag nur einmal; „Einrichten“ bleibt erreichbar

        var r = Create(s);
        Assert.Equal(new[] { "Klicken", "Schreiben", "🔊 Lauter", "Mehr …" }, r.D.RootItems().Select(i => i.Label));
        r.HoldFor(100);                                           // Schreiben 50–150
        Assert.Equal(1, r.Keyboard);
        r.Sim.Wait(50);
        r.HoldFor(200);                                           // Lauter 150–250: Loslassen nimmt einmal
        Assert.Equal(new[] { SystemAction.VolumeUp }, r.Sys);
        Assert.Equal(DesktopPhase.Idle, r.D.Phase);
    }

    [Fact]
    public void Without_entries_under_more_the_main_menu_ends_earlier()
    {
        var s = T.Fast();
        s.Menus.Main = new() { "scroll", "setup" };
        s.Menus.More = new();
        s.Menus.Normalize();
        var r = Create(s);
        Assert.Equal(new[] { "Klicken", "⇕ Scrollen", "⚙ Einrichten" }, r.D.RootItems().Select(i => i.Label));
    }

    [Fact]
    public void Repeatable_entries_under_more_repeat_while_held_and_stay_marked()
    {
        var s = T.Fast();
        s.Menus.More = new() { "volup", "setup" };
        var r = Create(s);
        r.HoldFor(600);                                           // Mehr …
        Assert.Equal("🔊 Lauter", Lit(r));
        r.Sim.Wait(30);
        r.D.OnDown(r.Sim.At);
        r.Sim.Wait(450);                                          // sofort, dann nach 200, 300, 400 ms
        r.D.OnUp(r.Sim.At);
        Assert.Equal(4, r.Sys.Count);
        Assert.All(r.Sys, a => Assert.Equal(SystemAction.VolumeUp, a));
        Assert.Equal("🔊 Lauter", Lit(r));                         // bleibt markiert: noch einmal drücken stellt weiter
        r.Sim.Wait(30);
        r.Press();
        Assert.Equal(5, r.Sys.Count);
    }

    [Fact]
    public void Each_area_has_its_own_tempo()
    {
        var s = T.Fast();
        s.Tempo.MenuPercent = 50;                                 // Hauptauswahl: 50 ms je Feld (Feld 0 bleibt 50 ms)
        s.Tempo.ListPercent = 200;                                // Listen: 200 ms je Feld
        s.Tempo.ChoicePercent = 200;
        var r = Create(s);
        r.HoldFor(120);                                           // Scrollen 50–100 · Schreiben 100–150
        Assert.Equal(1, r.Keyboard);

        r.Sim.Wait(50);
        r.HoldFor(320);                                           // … Doppelklick 200–250 · Rechtsklick 250–300 · Mehr 300–350
        Assert.Equal("Ziehen", Lit(r));
        r.Sim.Wait(150);
        Assert.Equal("Ziehen", Lit(r));                           // bleibt 200 ms
        r.Sim.Wait(100);
        Assert.Equal("Fenster wechseln", Lit(r));
        r.D.Reset();

        ToTarget(r, 400, 200);
        r.HoldFor(150);                                           // Linksklick bleibt 200 ms
        Assert.Equal(ClickKind.Left, Assert.Single(r.Clicks).k);
    }

    [Fact]
    public void More_menu_offers_drag_with_two_points()
    {
        var r = Create();
        r.HoldFor(600);                                           // Mehr … → läuft von selbst: Ziehen zuerst
        Assert.Equal(DesktopPhase.Menu, r.D.Phase);
        Assert.Equal("Ziehen", r.D.Nav.Current!.Current!.Label);
        r.Sim.Wait(30);
        r.Press();                                                // drücken nimmt „Ziehen“, Linie startet nach dem Loslassen
        Assert.Equal(DesktopPhase.SweepX, r.D.Phase);
        Pick(r, r.Sim.Now, 200, 100);
        Assert.Equal((200, 100), (Near(r.D.DragFrom!.Value.X, 200), Near(r.D.DragFrom!.Value.Y, 100)));
        Assert.Equal(DesktopPhase.SweepX, r.D.Phase);             // Linie läuft noch einmal für das Ziel
        Pick(r, r.Sim.Now, 600, 300);
        var d = Assert.Single(r.Drags);
        Assert.InRange(d.x2, 590, 610);
        Assert.InRange(d.y2, 290, 310);
        Assert.Empty(r.Clicks);
        Assert.Null(r.D.DragFrom);
    }

    private static int Near(int value, int expected) => Math.Abs(value - expected) <= 6 ? expected : value;

    [Fact]
    public void More_menu_reaches_hide_and_setup()
    {
        var r = Create();
        r.HoldFor(600);                                           // Mehr: Ziehen · Fenster · Programme · Esc · Schließen · Ausblenden · Töne · Einrichten
        r.Sim.Wait(530);                                          // Ausblenden (500–600 nach dem Öffnen)
        Assert.Equal("Ausblenden", r.D.Nav.Current!.Current!.Label);
        r.Press();
        Assert.Equal(1, r.Sleep);
        Assert.Equal(DesktopPhase.Idle, r.D.Phase);

        r.Sim.Wait(100);
        r.HoldFor(600);
        r.Sim.Wait(730);                                          // Einrichten (700–800, davor „Töne an“)
        Assert.Equal("⚙ Einrichten", r.D.Nav.Current!.Current!.Label);
        r.D.OnDown(r.Sim.At);
        Assert.Equal(0, r.Setup);                                 // erst nach dem Loslassen – der Taster ist dann frei
        r.D.OnUp(r.Sim.At);
        Assert.Equal(1, r.Setup);
        Assert.Equal(DesktopPhase.Idle, r.D.Phase);
    }

    private static List<string> WindowList(Rig r)
    {
        var picked = new List<string>();
        r.D.WindowsProvider = () => new[] { "Browser", "Mail", "Texte" }
            .Select(n => new ScanItem { Label = n, Execute = () => picked.Add(n) }).ToList();
        return picked;
    }

    private static string? Lit(Rig r) => r.D.Nav.Current?.Current?.Label;

    [Fact]
    public void Lists_under_more_run_by_themselves_and_need_no_holding()
    {
        var r = Create();
        var picked = WindowList(r);
        r.HoldFor(600);                                           // Mehr … läuft von selbst
        r.Sim.Wait(130);
        Assert.Equal("Fenster wechseln", Lit(r));
        r.D.OnDown(r.Sim.At);                                     // drücken öffnet die Liste …
        Assert.True(r.D.Nav.Current!.Waiting);
        Assert.False(r.D.Nav.Current.Held);
        r.Sim.Wait(1000);                                         // … sie läuft aber nicht, solange noch gehalten wird
        Assert.True(r.D.Nav.Current!.Waiting);
        Assert.Equal(-1, r.D.Nav.Current.Highlight);
        Assert.Equal(DesktopPhase.Menu, r.D.Phase);
        r.D.OnUp(r.Sim.At);                                       // loslassen: jetzt läuft sie von selbst
        Assert.False(r.D.Nav.Current!.Waiting);
        Assert.Equal("Browser", Lit(r));
        r.Sim.Wait(130);
        Assert.Equal("Mail", Lit(r));
        r.Press();                                                // drücken nimmt
        Assert.Equal(new[] { "Mail" }, picked);
        Assert.Equal(DesktopPhase.Idle, r.D.Phase);
    }

    [Fact]
    public void Back_in_a_list_returns_to_more_which_starts_after_the_release()
    {
        var r = Create();
        var picked = WindowList(r);
        r.HoldFor(600);
        r.Sim.Wait(130);
        r.Press();                                                // Fenster wechseln → Liste läuft
        r.Sim.Wait(330);                                          // Browser · Mail · Texte · ↩ (300–400)
        Assert.True(r.D.Nav.Current!.Current!.IsNeutral);
        Assert.Equal("zurück", r.D.Nav.NeutralMeaning);
        r.D.OnDown(r.Sim.At);
        Assert.Equal(2, r.D.Nav.Levels.Count);                    // wieder in „Mehr“
        Assert.True(r.D.Nav.Current!.Waiting);
        r.Sim.Wait(50);
        r.D.OnUp(r.Sim.At);
        Assert.Equal("Ziehen", Lit(r));
        Assert.Empty(picked);
    }

    [Fact]
    public void A_failing_list_closes_the_menu_instead_of_getting_stuck()
    {
        var r = Create();
        Exception? fault = null;
        r.D.Nav.Fault += e => fault = e;
        r.D.ProgramsProvider = () => throw new UnauthorizedAccessException("gesperrt");
        r.HoldFor(600);
        r.Sim.Wait(230);
        Assert.Equal("Programme", Lit(r));
        r.D.OnDown(r.Sim.At);                                     // darf nicht mit einer Ausnahme abbrechen
        Assert.IsType<UnauthorizedAccessException>(fault);
        r.Sim.Wait(30);
        r.D.OnUp(r.Sim.At);
        Assert.Equal(DesktopPhase.Idle, r.D.Phase);
        r.Press();                                                // und die Bedienung geht normal weiter
        Assert.Equal(DesktopPhase.SweepX, r.D.Phase);
    }

    [Fact]
    public void Tap_style_lists_start_right_away()
    {
        var r = Create(T.Fast(InteractionStyle.Tap));
        WindowList(r);
        r.Press();                                                // Menü läuft: … Mehr 600–700
        r.Sim.Until(630);
        r.Press();
        r.Sim.Wait(130);
        Assert.Equal("Fenster wechseln", Lit(r));
        r.D.OnDown(r.Sim.At);
        Assert.False(r.D.Nav.Current!.Waiting);
        Assert.Equal("Browser", Lit(r));
        r.D.OnUp(r.Sim.At);
    }

    [Fact]
    public void Magnet_frames_and_hits_a_button_next_to_the_point()
    {
        var button = new ScreenElement("Suchen", "Button", new RectD(500, 180, 80, 30));
        var page = new ScreenElement("Seite", "Document", new RectD(0, 0, 1000, 500));
        var r = Create();
        r.Press();
        r.D.SetTargets(new[] { page, button });
        r.Sim.Until(20 + 492);                                    // 8 px links neben dem Knopf
        r.Press();
        double y0 = r.Sim.Now;
        r.Sim.Until(y0 + 100);                                    // y = 50: weit weg
        Assert.Null(r.D.HoverTarget);
        r.Sim.Until(y0 + 400);                                    // y = 200: auf Höhe des Knopfs
        Assert.Same(button, r.D.HoverTarget);
        r.Press();
        Assert.Same(button, r.D.HoverTarget);                     // Ziel steht: der Knopf bleibt umrahmt
        Confirm(r);
        var c = Assert.Single(r.Clicks);
        Assert.Same(button, c.el);
        Assert.InRange(c.x, 504, 576);                            // sicher im Knopf
        Assert.InRange(c.y, 184, 206);
    }

    [Fact]
    public void After_fine_adjusting_the_magnet_only_pulls_very_close()
    {
        var button = new ScreenElement("Suchen", "Button", new RectD(500, 180, 80, 30));
        var r = Create();
        r.Press();
        r.D.SetTargets(new[] { button });
        r.Sim.Until(20 + 484);                                    // 16 px links neben dem Knopf
        r.Press();
        r.Sim.Wait(220 * 2);                                      // zweite Linie bei y = 220 …
        Assert.Same(button, r.D.HoverTarget);                     // … ohne Feineinstellung zöge der Magnet noch
        r.D.OnDown(r.Sim.At);
        r.Sim.Wait(50 + 200);                                     // fein zurück auf y ≈ 195 (auf Höhe des Knopfs)
        Assert.Null(r.D.HoverTarget);                             // fein eingestellt: genau diese Stelle ist gemeint
        r.D.OnUp(r.Sim.At);
        Assert.Null(r.D.HoverTarget);
        Confirm(r);
        var c = Assert.Single(r.Clicks);
        Assert.Null(c.el);
        Assert.InRange(c.x, 480, 488);                            // daneben – nicht in den Knopf gezogen
    }

    [Fact]
    public void Without_magnet_the_exact_point_is_clicked()
    {
        var s = T.Fast();
        s.Mouse.TargetMagnet = false;
        var r = Create(s);
        r.Press();
        Assert.Equal(0, r.TargetRequests);
        r.D.SetTargets(new[] { new ScreenElement("Suchen", "Button", new RectD(500, 180, 80, 30)) });
        Pick(r, 20, 492, 200);
        Confirm(r);
        var c = Assert.Single(r.Clicks);
        Assert.Null(c.el);
        Assert.InRange(c.x, 488, 496);
    }

    [Fact]
    public void Tap_style_opens_the_menu_and_second_press_starts_the_line()
    {
        var r = Create(T.Fast(InteractionStyle.Tap));
        r.Press();                                                // Menü läuft von selbst: Klicken 0–100
        Assert.Equal(DesktopPhase.Menu, r.D.Phase);
        r.Sim.Until(50);
        r.Press();
        Assert.Equal(DesktopPhase.SweepX, r.D.Phase);
        Pick(r, r.Sim.Now, 250, 100);
        Confirm(r);                                               // „Linksklick“ leuchtet zuerst
        Assert.Equal(ClickKind.Left, Assert.Single(r.Clicks).k);
    }

    [Fact]
    public void Tap_style_menu_closes_by_itself()
    {
        var r = Create(T.Fast(InteractionStyle.Tap));
        r.Press();
        r.Sim.Until(2 * 800 + 100);                               // 8 Felder × 100 ms × 2 Runden
        Assert.Equal(DesktopPhase.Idle, r.D.Phase);
    }
}

public class TargetSnapTests
{
    private static readonly ScreenElement Link = new("Wetter", "Hyperlink", new RectD(100, 100, 60, 20));
    private static readonly ScreenElement Big = new("Seite", "Document", new RectD(0, 0, 1900, 1000));
    private static readonly ScreenElement Inner = new("x", "Button", new RectD(120, 104, 12, 12));

    [Fact]
    public void Point_inside_wins_and_stays_where_it_is()
    {
        var t = TargetSnap.Find(new[] { Big, Link }, 130, 110, 16);
        Assert.Same(Link, t);
        Assert.Equal((130, 110), TargetSnap.ClickPoint(t, 130, 110));
    }

    [Fact]
    public void Point_nearby_snaps_into_the_element_but_not_from_far_away()
    {
        var t = TargetSnap.Find(new[] { Big, Link }, 92, 110, 16);
        Assert.Same(Link, t);
        var (x, y) = TargetSnap.ClickPoint(t, 92, 110);
        Assert.Equal((104, 110), (x, y));
        Assert.Null(TargetSnap.Find(new[] { Big, Link }, 60, 110, 16));
    }

    [Fact]
    public void Smaller_element_wins_when_both_contain_the_point()
    {
        Assert.Same(Inner, TargetSnap.Find(new[] { Link, Inner }, 125, 110, 16));
    }

    [Fact]
    public void Wide_address_bar_keeps_the_click_even_right_next_to_tabs_and_buttons()
    {
        // Firefox: Die Adressleiste ist breiter als 700 px, darüber liegen Tabs, daneben Knöpfe.
        var tab = new ScreenElement("Neuer Tab", "TabItem", new RectD(100, 10, 220, 34));
        var back = new ScreenElement("Zurück", "Button", new RectD(10, 52, 32, 32));
        var url = new ScreenElement("Adresse", "Edit", new RectD(90, 50, 1300, 36), ElementRole.Text);
        var star = new ScreenElement("Lesezeichen", "Button", new RectD(1350, 54, 28, 28));
        var all = new[] { tab, back, url, star };
        Assert.Same(url, TargetSnap.Find(all, 200, 53, 28));      // 9 px unter dem Tab – trotzdem die Adressleiste
        Assert.Same(url, TargetSnap.Find(all, 95, 68, 28));       // 53 px … direkt neben „Zurück“
        Assert.Same(url, TargetSnap.Find(all, 1340, 68, 28));     // knapp vor dem Stern
        Assert.Same(star, TargetSnap.Find(all, 1360, 68, 28));    // im Stern: der Stern
        Assert.Same(tab, TargetSnap.Find(all, 200, 47, 28));      // zwischen Tab und Leiste: der nähere Tab
        Assert.Equal((200, 54), TargetSnap.ClickPoint(TargetSnap.Find(all, 200, 53, 28), 200, 53));   // 4 px vom Rand: sicher im Feld
    }

    [Fact]
    public void Any_element_containing_the_point_wins_no_matter_its_size()
    {
        var button = new ScreenElement("Senden", "Button", new RectD(100, 460, 80, 30));
        var textArea = new ScreenElement("Nachricht", "Edit", new RectD(100, 100, 900, 350), ElementRole.Text);
        var row = new ScreenElement("Datei.txt", "DataItem", new RectD(0, 500, 1600, 24));
        var below = new ScreenElement("Größe", "Button", new RectD(10, 530, 40, 20));
        Assert.Same(textArea, TargetSnap.Find(new[] { button, textArea }, 140, 445, 28));   // großes Textfeld
        Assert.Same(row, TargetSnap.Find(new[] { row, below }, 30, 520, 28));              // breite Zeile
        Assert.True(TargetSnap.ShowsFrame(row));
        Assert.False(TargetSnap.ShowsFrame(textArea with { Bounds = new RectD(0, 0, 1200, 900) }));
    }

    [Fact]
    public void Precise_radius_pulls_only_from_very_close()
    {
        Assert.Null(TargetSnap.Find(new[] { Link }, 92, 110, TargetSnap.PreciseRadius));
        Assert.Same(Link, TargetSnap.Find(new[] { Link }, 96, 110, TargetSnap.PreciseRadius));
    }

    [Fact]
    public void Whole_pages_never_attract_and_no_target_means_raw_point()
    {
        Assert.Null(TargetSnap.Find(new[] { Big }, 500, 500, 16));
        Assert.Equal((500, 501), TargetSnap.ClickPoint(null, 500.2, 500.6));
        Assert.Null(TargetSnap.Find(null, 1, 1, 16));
    }

    [Fact]
    public void Clean_removes_duplicates_tiny_and_excluded_elements()
    {
        var screen = new RectD(0, 0, 1000, 500);
        var dock = new RectD(0, 400, 1000, 100);
        var raw = new[]
        {
            Link,
            Link with { Name = "Wetter (doppelt)", Bounds = new RectD(101, 100, 60, 20) },
            new ScreenElement("winzig", "Button", new RectD(10, 10, 3, 3)),
            new ScreenElement("in der Leiste", "Button", new RectD(10, 420, 50, 30)),
        };
        var clean = TargetSnap.Clean(raw, screen, dock);
        Assert.Single(clean);
    }
}

public class AppControllerTests
{
    private static (AppController app, Sim sim, List<string> typed) Create(AppSettings s)
    {
        var kb = new KeyboardController(s, LayoutStore.Pick(LayoutStore.LoadAll(null), "wortampel-abc"), new WordPredictor());
        var desk = new DesktopController(s);
        desk.SetBounds(1000, 500);
        var app = new AppController(kb, desk, s);
        var typed = new List<string>();
        kb.TypeText += typed.Add;
        return (app, new Sim(t => app.Tick(t)), typed);
    }

    [Fact]
    public void Hidden_returns_with_one_press_and_swallows_the_release()
    {
        var (app, sim, _) = Create(T.Fast());
        app.SetMode(AppMode.Sleep);
        sim.Wait(500);
        app.OnEdge(SwitchEdge.Down, sim.At);                      // ein Druck blendet wieder ein
        Assert.Equal(AppMode.Desktop, app.Mode);
        sim.Wait(30);
        app.OnEdge(SwitchEdge.Up, sim.At);                        // dieses Loslassen löst nichts aus
        Assert.Equal(DesktopPhase.Idle, app.Desktop.Phase);
    }

    [Fact]
    public void Hidden_returns_to_writing_when_it_was_hidden_there()
    {
        var (app, sim, typed) = Create(T.Fast());
        app.SetMode(AppMode.Keyboard);
        app.SetMode(AppMode.Sleep);
        app.OnEdge(SwitchEdge.Down, sim.At); sim.Wait(30); app.OnEdge(SwitchEdge.Up, sim.At);
        Assert.Equal(AppMode.Keyboard, app.Mode);
        Assert.False(app.Keyboard.Nav.IsOpen);
        Assert.Empty(typed);
    }

    [Fact]
    public void Keyboard_command_switches_to_clicking_without_side_effects()
    {
        var (app, sim, typed) = Create(T.Fast());
        app.SetMode(AppMode.Keyboard);
        app.OnEdge(SwitchEdge.Down, sim.At); sim.Until(20); app.OnEdge(SwitchEdge.Up, sim.At);   // Befehle
        sim.Until(650);                                           // … 🖱 Klicken (620–720)
        Assert.Equal("🖱 Klicken", app.Keyboard.Nav.Current!.Current!.Label);
        app.OnEdge(SwitchEdge.Down, sim.At);
        Assert.Equal(AppMode.Desktop, app.Mode);
        sim.Wait(30);
        app.OnEdge(SwitchEdge.Up, sim.At);                        // verschluckt: kein Linien-Scan
        Assert.Equal(DesktopPhase.Idle, app.Desktop.Phase);
        Assert.Empty(typed);
    }

    [Fact]
    public void Holding_on_after_the_menu_has_run_through_hides()
    {
        var s = T.Fast();
        s.Timing.HideHoldMs = 2000;
        var (app, sim, _) = Create(s);
        app.OnEdge(SwitchEdge.Down, sim.At);                      // Menü läuft bis 650 ms, dann steht es auf ✕
        sim.Until(600);
        Assert.Equal(0, app.HideProgress(sim.At));                // solange etwas läuft, zählt nichts
        sim.Until(2500);
        Assert.Equal(AppMode.Desktop, app.Mode);                  // 2 s ab Tastendruck wären schon vorbei
        Assert.InRange(app.HideProgress(sim.At), 0.8, 1.0);
        sim.Until(650 + 2000 + 100);
        Assert.Equal(AppMode.Sleep, app.Mode);
        app.OnEdge(SwitchEdge.Up, sim.At);                        // verschluckt
        Assert.Equal(AppMode.Sleep, app.Mode);
        sim.Wait(200);
        app.OnEdge(SwitchEdge.Down, sim.At);
        Assert.Equal(AppMode.Desktop, app.Mode);
    }

    [Fact]
    public void Releasing_at_the_end_does_not_hide_and_the_gesture_can_be_switched_off()
    {
        var s = T.Fast();
        s.Timing.HideHoldMs = 2000;
        var (app, sim, _) = Create(s);
        app.OnEdge(SwitchEdge.Down, sim.At);
        sim.Until(2000);                                          // steht seit 650 ms auf ✕
        app.OnEdge(SwitchEdge.Up, sim.At);
        sim.Wait(3000);
        Assert.Equal(AppMode.Desktop, app.Mode);

        s.Timing.HideHoldMs = 0;
        app.OnEdge(SwitchEdge.Down, sim.At);
        sim.Wait(20000);
        Assert.Equal(AppMode.Desktop, app.Mode);
        app.OnEdge(SwitchEdge.Up, sim.At);
    }

    [Theory]
    [InlineData(InteractionStyle.Wortampel, 650)]                 // Menü läuft bis 650 ms, dann steht es auf ✕
    [InlineData(InteractionStyle.Tap, 0)]
    public void With_a_previous_program_the_long_hold_goes_back_to_it_once_instead_of_hiding(InteractionStyle style, int runs)
    {
        var s = T.Fast(style);
        s.Timing.HideHoldMs = 0;                                  // unabhängig von der Ausblende-Geste
        s.General.FallbackProgram = @"C:\Programme\Alt\Maus.exe";
        s.General.FallbackHoldMs = 4000;
        var (app, sim, _) = Create(s);
        int back = 0;
        app.FallbackRequested += () => back++;

        app.OnEdge(SwitchEdge.Down, sim.At);
        sim.Until(runs + 3800);
        Assert.Equal(0, back);
        Assert.InRange(app.HideProgress(sim.At), 0.8, 1.0);
        app.OnEdge(SwitchEdge.Up, sim.At);                        // vorher losgelassen: nichts passiert
        sim.Wait(10000);
        Assert.Equal(0, back);
        Assert.Equal(DesktopPhase.Idle, app.Desktop.Phase);

        app.OnEdge(SwitchEdge.Down, sim.At);
        sim.Wait(runs + 4200);
        Assert.Equal(1, back);
        sim.Wait(10000);                                          // weiter gehalten: kein zweiter Start
        Assert.Equal(1, back);
        app.OnEdge(SwitchEdge.Up, sim.At);
        // Startet das Programm nicht, bleibt Mouse Scan bedienbar.
        Assert.Equal(AppMode.Desktop, app.Mode);
        Assert.Equal(DesktopPhase.Idle, app.Desktop.Phase);
    }

    [Fact]
    public void Tap_style_hides_after_a_plain_long_hold_from_idle_only()
    {
        var s = T.Fast(InteractionStyle.Tap);
        s.Timing.HideHoldMs = 2000;
        var (app, sim, _) = Create(s);
        app.OnEdge(SwitchEdge.Down, sim.At);
        sim.Until(1900);
        Assert.Equal(AppMode.Desktop, app.Mode);
        sim.Until(2100);
        Assert.Equal(AppMode.Sleep, app.Mode);

        // Ein Druck, der in einer laufenden Auswahl beginnt, wählt nur aus – auch wenn er lange dauert.
        (app, sim, _) = Create(s);
        app.OnEdge(SwitchEdge.Down, sim.At); sim.Wait(20); app.OnEdge(SwitchEdge.Up, sim.At);
        sim.Wait(30);
        app.OnEdge(SwitchEdge.Down, sim.At);                      // „Klicken“
        sim.Wait(5000);
        Assert.Equal(AppMode.Desktop, app.Mode);
        app.OnEdge(SwitchEdge.Up, sim.At);
        Assert.Equal(DesktopPhase.SweepX, app.Desktop.Phase);
    }

    [Fact]
    public void Normal_typing_never_hides()
    {
        var s = T.Fast();
        s.Timing.StepMs = 1000;                                   // langsames Tempo: Rot liegt bei 2,05–3,05 s
        s.Timing.TapMaxMs = 50;
        s.Timing.HideHoldMs = 2000;
        var (app, sim, _) = Create(s);
        app.SetMode(AppMode.Keyboard);
        app.OnEdge(SwitchEdge.Down, sim.At);
        sim.Until(2500);
        app.OnEdge(SwitchEdge.Up, sim.At);
        Assert.Equal(AppMode.Keyboard, app.Mode);
        Assert.Equal(new RowTag(2), app.Keyboard.Nav.Levels[1].Owner!.Tag);
    }
}

/// <summary>
/// Die Einrichtung mit einem Taster. Standardwerte: jedes Feld 2 s, das erste 3,5 s (Zeit für die Frage).
/// </summary>
public class SetupWizardTests
{
    private static (SetupWizard w, Sim sim) Create(bool switchKnown, AppSettings? s = null)
    {
        var w = new SetupWizard(s ?? new AppSettings(), switchKnown, TimeSpan.Zero);
        return (w, new Sim(w.Tick));
    }

    private static string Id(SetupWizard w) => w.Options[w.Highlight].Id;

    private static void Pick(SetupWizard w, Sim sim, string id)
    {
        int i = w.Options.ToList().FindIndex(o => o.Id == id);
        Assert.True(i >= 0, $"Feld „{id}“ fehlt in: {string.Join(", ", w.Options.Select(o => o.Id))}");
        w.Choose(i, sim.At);
    }

    /// <summary>In einer langen Liste blättern, bis das Feld zu sehen ist.</summary>
    private static void PickPaged(SetupWizard w, Sim sim, string id)
    {
        for (int n = 0; n < 10 && w.Options.All(o => o.Id != id); n++) Pick(w, sim, "page");
        Pick(w, sim, id);
    }

    [Fact]
    public void Switch_is_learned_with_two_presses_of_the_same_switch()
    {
        var (w, sim) = Create(switchKnown: false);
        Assert.Equal(SetupStep.Switch, w.Step);
        w.OnPress(sim.At);                                        // noch kein Taster bekannt: nichts
        w.OnLearned(SwitchSourceKind.Keyboard, 0x41, "A", sim.At);
        Assert.Equal(SetupStep.Switch, w.Step);
        Assert.Equal("A", w.CandidateName);
        sim.Wait(400);
        w.OnLearned(SwitchSourceKind.Keyboard, 0x42, "B", sim.At);     // eine andere Taste: neuer Kandidat
        Assert.Equal(SetupStep.Switch, w.Step);
        Assert.Equal("B", w.CandidateName);
        sim.Wait(400);
        w.OnLearned(SwitchSourceKind.Keyboard, 0x42, "B", sim.At);     // dieselbe noch einmal: bestätigt
        Assert.Equal(SetupStep.TourRule, w.Step);                 // die Einführung beginnt mit der einen Regel
        Assert.Equal((2, 10), w.Progress);
        Assert.Equal(0x42, w.Settings.Switch.VirtualKey);
        Assert.Equal("B", w.Settings.Switch.DisplayName);
        Assert.DoesNotContain(w.Options, o => o.Id == "cancel");  // Ersteinrichtung: kein Abbrechen
    }

    [Fact]
    public void First_setup_runs_with_presses_only()
    {
        var (w, sim) = Create(switchKnown: false);
        w.OnLearned(SwitchSourceKind.Keyboard, 0x41, "A", sim.At);
        sim.Wait(400);
        w.OnLearned(SwitchSourceKind.Keyboard, 0x41, "A", sim.At);     // Einführung ab 0,4 s
        Assert.Equal(SetupStep.TourRule, w.Step);
        sim.Until(1400);
        Assert.Equal("next", Id(w));                              // „Verstanden – weiter“ steht vorn
        w.OnPress(sim.At);
        Assert.Equal(SetupStep.Speed, w.Step);                    // Grundtempo ab 1,4 s
        sim.Until(2400);
        Assert.Equal("slow", Id(w));                              // Langsam 1,4–4,9 s
        sim.Until(5400);
        Assert.Equal("medium", Id(w));                            // Mittel 4,9–6,9 s
        w.OnPress(sim.At);
        Assert.Equal(SetupStep.Style, w.Step);
        Assert.Equal(1000, w.Settings.Timing.StepMs);
        sim.Until(9400);                                          // Halten 5,4–8,9 s · Nur Tippen 8,9–10,9 s
        Assert.Equal("tap", Id(w));
        w.OnPress(sim.At);
        Assert.Equal(SetupStep.TourClick, w.Step);
        // Jede Seite der Einführung: das erste Feld leuchtet zuerst – ein Druck nimmt die Empfehlung.
        foreach (var (step, first) in new[]
        {
            (SetupStep.TourClick, "after"), (SetupStep.TourScroll, "next"), (SetupStep.TourWrite, "Wortampel"),
            (SetupStep.TourWords, "words-on"), (SetupStep.TourHide, "next"),
        })
        {
            Assert.Equal(step, w.Step);
            Assert.True(w.IsTour);
            sim.Wait(1000);
            Assert.Equal(first, Id(w));
            w.OnPress(sim.At);
        }
        Assert.Equal(SetupStep.Autostart, w.Step);
        sim.Wait(1000);
        Assert.Equal("yes", Id(w));
        w.OnPress(sim.At);
        Assert.Equal(SetupStep.Done, w.Step);
        Assert.Equal(SetupResult.Open, w.Result);
        sim.Wait(1000);
        Assert.Equal("go", Id(w));
        w.OnPress(sim.At);
        Assert.Equal(SetupResult.Finished, w.Result);
        Assert.Equal(InteractionStyle.Tap, w.Settings.Timing.Style);
        Assert.True(w.Settings.Mouse.ClickChoice);
        Assert.Equal(KeyboardKind.Wortampel, w.Settings.Keyboard.Kind);
        Assert.True(w.Settings.Keyboard.WordPrediction);
        Assert.True(w.Settings.General.Autostart);
        Assert.True(w.Settings.General.FirstRunDone);
    }

    [Fact]
    public void Tour_pages_set_the_important_options_and_go_back()
    {
        var (w, sim) = Create(switchKnown: false);
        w.OnLearned(SwitchSourceKind.Keyboard, 0x41, "A", sim.At);
        w.OnLearned(SwitchSourceKind.Keyboard, 0x41, "A", sim.At);
        Pick(w, sim, "again");                                    // die Regel noch einmal zeigen
        Assert.Equal(SetupStep.TourRule, w.Step);
        Pick(w, sim, "next");
        Pick(w, sim, "slow");
        Pick(w, sim, "hold");
        Pick(w, sim, "before");                                   // Klickart vorher wählen
        Assert.False(w.Settings.Mouse.ClickChoice);
        Pick(w, sim, "next");
        Pick(w, sim, "Morse");
        Assert.Equal(KeyboardKind.Morse, w.Settings.Keyboard.Kind);
        Pick(w, sim, "back");                                     // zurück zur Tastaturwahl
        Assert.Equal(SetupStep.TourWrite, w.Step);
        Assert.Contains(w.Options, o => o.Id == "Morse" && o.Current);
        Pick(w, sim, "Qwertz");
        Pick(w, sim, "words-off");
        Assert.False(w.Settings.Keyboard.WordPrediction);
        Assert.Equal(SetupStep.TourHide, w.Step);
        Assert.Equal((9, 10), w.Progress);
    }

    [Fact]
    public void Tour_can_be_started_again_from_the_overview()
    {
        var (w, sim) = Create(switchKnown: true);
        Pick(w, sim, "tour");
        Assert.Equal(SetupStep.TourRule, w.Step);
        Assert.NotEqual((0, 0), w.Progress);
        for (int i = 0; i < 9 && w.Step != SetupStep.Done; i++) w.Choose(0, sim.At);
        Assert.Equal(SetupStep.Done, w.Step);
    }

    [Fact]
    public void First_setup_can_go_on_to_customizing()
    {
        var (w, sim) = Create(switchKnown: false);
        w.OnLearned(SwitchSourceKind.Keyboard, 0x41, "A", sim.At);
        w.OnLearned(SwitchSourceKind.Keyboard, 0x41, "A", sim.At);
        Pick(w, sim, "next");
        Pick(w, sim, "slow");
        Pick(w, sim, "back");                                     // Bedienung → zurück zum Grundtempo
        Assert.Equal(SetupStep.Speed, w.Step);
        Pick(w, sim, "switch");                                   // anderer Taster: neu einlernen
        Assert.Equal(SetupStep.Switch, w.Step);
        Assert.Null(w.CandidateName);
        w.OnLearned(SwitchSourceKind.Keyboard, 0x20, "Leertaste", sim.At);
        Assert.NotEqual("", w.SwitchWarning);                     // Leertaste wird überall abgefangen
        w.OnLearned(SwitchSourceKind.Keyboard, 0x20, "Leertaste", sim.At);
        Pick(w, sim, "next");
        Pick(w, sim, "fast");
        Pick(w, sim, "hold");
        foreach (var id in new[] { "after", "next", "Wortampel", "words-on", "next" }) Pick(w, sim, id);
        Pick(w, sim, "no");
        Assert.Equal(SetupStep.Done, w.Step);
        Pick(w, sim, "customize");
        Assert.Equal(SetupStep.Hub, w.Step);
        Assert.Equal((0, 0), w.Progress);
        Assert.DoesNotContain(w.Options, o => o.Id == "cancel");
        Pick(w, sim, "go");
        Assert.Equal(SetupResult.Finished, w.Result);
        Assert.Equal(650, w.Settings.Timing.StepMs);
    }

    [Fact]
    public void Opened_with_the_switch_it_starts_in_the_overview()
    {
        var (w, sim) = Create(switchKnown: true);
        Assert.Equal(SetupStep.Hub, w.Step);
        int n = w.Options.Count;                                  // Tempo · Menüs · Bedienung · Klicken · Schreiben · Einführung · Autostart · Taster · Fertig · Abbrechen
        Assert.Equal(10, n);
        sim.Until(3500 + (n - 1) * 2000 + 500);                   // eine ganze Runde später: wieder vorn
        Assert.Equal("tempo", Id(w));

        w.OnPress(sim.At);
        Assert.Equal(SetupStep.Tempo, w.Step);
        sim.Wait(100);
        w.OnPress(sim.At);                                        // Nachzucken direkt danach zählt nicht
        Assert.Equal(SetupStep.Tempo, w.Step);

        Pick(w, sim, "back");
        Pick(w, sim, "style");
        Pick(w, sim, "tap");
        Assert.Equal(SetupStep.Hub, w.Step);                      // zurück in die Übersicht
        Assert.Equal(InteractionStyle.Tap, w.Settings.Timing.Style);
        Pick(w, sim, "autostart");
        Pick(w, sim, "yes");
        Assert.Equal(SetupStep.Hub, w.Step);
        Pick(w, sim, "cancel");
        Assert.Equal(SetupResult.Cancelled, w.Result);
    }

    [Fact]
    public void Tempo_is_set_per_area_with_faster_and_slower()
    {
        var (w, sim) = Create(switchKnown: true);
        Pick(w, sim, "tempo");
        Assert.Contains(w.Options, o => o.Id == "page");          // mehr Bereiche als auf eine Seite passen
        Assert.Contains(w.Options, o => o.Id == "back");          // „Zurück“ steht auf jeder Seite
        Pick(w, sim, "menu");
        Assert.Equal(SetupStep.TempoTune, w.Step);
        Assert.Equal("menu", w.TuneArea!.Id);
        Assert.Contains("1,0 s", w.Title);

        sim.Wait(4000);                                           // Passt so 0–3,5 s · Schneller 3,5–5,5 s
        Assert.Equal("faster", Id(w));
        w.OnPress(sim.At);
        Assert.Equal(90, w.Settings.Tempo.MenuPercent);
        Assert.Equal("faster", Id(w));                            // die Markierung bleibt: gleich noch einmal drücken
        sim.Wait(1000);
        w.OnPress(sim.At);
        Assert.Equal(80, w.Settings.Tempo.MenuPercent);
        Assert.Contains("0,8 s", w.Title);
        Assert.Equal(800, w.TuneArea!.StepMs(w.Settings));
        Pick(w, sim, "ok");
        Assert.Equal(SetupStep.Tempo, w.Step);

        PickPaged(w, sim, "char");
        Pick(w, sim, "slower");
        Assert.Equal(75, w.Settings.Keyboard.CharStepPercent);
        Pick(w, sim, "ok");
        PickPaged(w, sim, "lines");
        Pick(w, sim, "faster");
        Assert.Equal(6, w.Settings.Mouse.SweepSeconds);
        Pick(w, sim, "ok");

        PickPaged(w, sim, "base");                                // das Grundtempo gilt für alles – die Bereiche bleiben
        Pick(w, sim, "slow");
        Assert.Equal(SetupStep.Tempo, w.Step);
        Assert.Equal(1600, w.Settings.Timing.StepMs);
        Assert.Equal(80, w.Settings.Tempo.MenuPercent);
    }

    [Fact]
    public void Tempo_stops_at_its_limits()
    {
        var s = new AppSettings();
        s.Tempo.ListPercent = TempoSettings.Min;
        var (w, sim) = Create(switchKnown: true, s);
        Pick(w, sim, "tempo");
        Pick(w, sim, "list");
        Pick(w, sim, "faster");
        Assert.Equal(TempoSettings.Min, w.Settings.Tempo.ListPercent);
        Assert.Equal(SetupStep.TempoTune, w.Step);
    }

    [Fact]
    public void Menu_entries_can_be_moved_removed_and_added()
    {
        var (w, sim) = Create(switchKnown: true);
        Pick(w, sim, "menus");
        Pick(w, sim, "main");
        Assert.Equal(SetupStep.MenuEdit, w.Step);
        Pick(w, sim, "e:back");
        Assert.Equal(SetupStep.MenuItem, w.Step);
        Assert.Contains("【← Seite zurück】", w.Text);
        Pick(w, sim, "up");
        Assert.Equal(new[] { "scroll", "back", "keyboard", "double", "right" }, w.Settings.Menus.Main);
        Assert.Equal("up", Id(w));                                // bleibt auf „Nach vorn“
        Pick(w, sim, "up");
        Assert.Equal("back", w.Settings.Menus.Main[0]);
        Assert.DoesNotContain(w.Options, o => o.Id == "up");      // ganz vorn (nach dem festen „Klicken“)
        Pick(w, sim, "back");

        Pick(w, sim, "e:double");
        Pick(w, sim, "remove");
        Assert.Equal(SetupStep.MenuEdit, w.Step);
        Assert.DoesNotContain("double", w.Settings.Menus.Main);

        Pick(w, sim, "add");
        Assert.Equal(SetupStep.MenuAdd, w.Step);
        Assert.Contains(w.Options, o => o.Id == "page");
        PickPaged(w, sim, "a:volup");
        Assert.Equal("volup", w.Settings.Menus.Main[^1]);
        Pick(w, sim, "add");
        PickPaged(w, sim, "a:drag");                              // steht unter „Mehr …“ – zieht um
        Assert.Contains("drag", w.Settings.Menus.Main);
        Assert.DoesNotContain("drag", w.Settings.Menus.More);
    }

    [Fact]
    public void Setup_entry_can_move_but_never_disappears()
    {
        var (w, sim) = Create(switchKnown: true);
        Pick(w, sim, "menus");
        Pick(w, sim, "more");
        PickPaged(w, sim, "e:setup");
        Assert.DoesNotContain(w.Options, o => o.Id == "remove");
        Pick(w, sim, "move");
        Assert.Contains("setup", w.Settings.Menus.Main);
        Assert.DoesNotContain("setup", w.Settings.Menus.More);

        Pick(w, sim, "back");
        Pick(w, sim, "choice");                                   // Klick-Auswahl: eigene Einträge
        Pick(w, sim, "e:hover");
        Pick(w, sim, "remove");
        Pick(w, sim, "add");
        Pick(w, sim, "a:middle");
        Assert.Equal(new[] { "right", "double", "drag", "middle" }, w.Settings.Menus.Choice);

        Pick(w, sim, "back");
        Pick(w, sim, "reset");
        Assert.Equal(MenuCatalog.DefaultMain, w.Settings.Menus.Main);
        Assert.Equal(MenuCatalog.DefaultChoice, w.Settings.Menus.Choice);
    }

    [Fact]
    public void Click_extras_toggle_with_one_press()
    {
        var (w, sim) = Create(switchKnown: true);
        Pick(w, sim, "extras");
        Pick(w, sim, "hover");
        Assert.False(w.Settings.Mouse.HoverFollow);
        Assert.Equal("hover", Id(w));
        Assert.Contains("aus", w.Options[w.Highlight].Title);
        Pick(w, sim, "hover");
        Assert.True(w.Settings.Mouse.HoverFollow);
        Pick(w, sim, "choice");
        Assert.False(w.Settings.Mouse.ClickChoice);
    }

    [Fact]
    public void Keyboard_kind_is_chosen_with_the_switch()
    {
        var (w, sim) = Create(switchKnown: true);
        Pick(w, sim, "keyboard");
        Assert.Equal(SetupStep.KeyboardKind, w.Step);
        Pick(w, sim, "Morse");
        Assert.Equal(KeyboardKind.Morse, w.Settings.Keyboard.Kind);
        Assert.Equal(SetupStep.Hub, w.Step);
        Assert.Contains(w.Options, o => o.Id == "keyboard" && o.Text.Contains("Morse"));
    }
}

public class SettingsTests
{
    [Fact]
    public void Older_files_get_default_menus_and_tempo()
    {
        var s = LoadJson("""{ "SchemaVersion": 2, "Timing": { "StepMs": 800 } }""");
        Assert.Equal(MenuCatalog.DefaultMain, s.Menus.Main);
        Assert.Equal(MenuCatalog.DefaultMore, s.Menus.More);
        Assert.Equal(MenuCatalog.DefaultChoice, s.Menus.Choice);
        Assert.Equal(100, s.Tempo.MenuPercent);
        Assert.True(s.Mouse.ClickChoice);
        Assert.True(s.Mouse.HoverFollow);
    }

    [Fact]
    public void Menus_and_tempo_survive_saving_and_stay_within_limits()
    {
        var s = LoadJson("""
            { "SchemaVersion": 2,
              "Tempo": { "MenuPercent": 5, "ListPercent": 900 },
              "Menus": { "Main": ["volup", "scroll", "quatsch"], "More": [], "Choice": ["hover", "hover", "left"] } }
            """);
        Assert.Equal(TempoSettings.Min, s.Tempo.MenuPercent);
        Assert.Equal(TempoSettings.Max, s.Tempo.ListPercent);
        Assert.Equal(new[] { "volup", "scroll" }, s.Menus.Main);
        Assert.Equal(new[] { "sounds", "setup" }, s.Menus.More); // neu: Töne an/aus; ohne „Einrichten“ ginge nichts mehr zurück
        Assert.Equal(new[] { "hover" }, s.Menus.Choice);
        var copy = s.Clone();
        Assert.Equal(s.Menus.Main, copy.Menus.Main);
        Assert.Equal(s.Menus.Choice, copy.Menus.Choice);
    }

    [Fact]
    public void Every_catalog_entry_builds_a_menu_field()
    {
        var s = new AppSettings();
        s.Menus.Main = MenuCatalog.Actions.Take(MenuSettings.MaxMain).Select(e => e.Id).ToList();
        s.Menus.More = MenuCatalog.Actions.Skip(MenuSettings.MaxMain).Take(MenuSettings.MaxMore).Select(e => e.Id).ToList();
        s.Menus.Choice = MenuCatalog.Clicks.Select(e => e.Id).ToList();
        s.Normalize();
        var d = new DesktopController(s);
        Assert.Equal(1 + s.Menus.Main.Count + 1, d.RootItems().Count);
        Assert.Equal(1 + s.Menus.Choice.Count, d.ChoiceItems().Count);
        Assert.Equal(MenuCatalog.Actions.Count, MenuCatalog.Actions.Select(e => e.Id).Distinct().Count());
        Assert.All(MenuCatalog.Actions.Concat(MenuCatalog.Clicks), e => Assert.False(string.IsNullOrWhiteSpace(e.Description)));
    }

    [Fact]
    public void Schema_2_files_get_sounds_off_no_word_pause_and_the_sounds_entry()
    {
        var s = LoadJson("""
            { "SchemaVersion": 2,
              "Feedback": { "Sounds": true },
              "Keyboard": { "Morse": { "WordPauseMs": 3500, "PauseMs": 900 } },
              "Menus": { "More": ["drag", "close", "setup"] } }
            """);
        Assert.False(s.Feedback.Sounds);
        Assert.Equal(0, s.Keyboard.Morse.WordPauseMs);
        Assert.Equal(MorseTempo.Eigen, s.Keyboard.Morse.Tempo);   // eigene Pause bleibt wirksam
        Assert.Equal(900, s.Keyboard.Morse.Timings(s.Timing).Pause);
        Assert.Equal(new[] { "drag", "close", "sounds", "setup" }, s.Menus.More);
        Assert.Equal(AppSettings.CurrentSchema, s.SchemaVersion);

        var again = LoadJson("""{ "SchemaVersion": 3, "Feedback": { "Sounds": true } }""");
        Assert.True(again.Feedback.Sounds);                       // neue Dateien: die eigene Wahl bleibt
    }

    [Fact]
    public void Sounds_can_be_switched_on_and_off_in_the_menu()
    {
        var s = new AppSettings();
        var d = new DesktopController(s);
        int saved = 0;
        d.SettingsChanged += () => saved++;
        ScanItem Entry() => d.RootItems().Single(i => i.Tag is DesktopItemTag { Id: "more" }).Children!()
            .Single(i => i.Tag is DesktopItemTag { Id: MenuCatalog.Sounds });
        Assert.Equal("♪ Töne einschalten", Entry().Label);
        Entry().Execute!();
        Assert.True(s.Feedback.Sounds);
        Assert.Equal("♪ Töne ausschalten", Entry().Label);
        Entry().Execute!();
        Assert.False(s.Feedback.Sounds);
        Assert.Equal(2, saved);
    }

    private static AppSettings LoadJson(string json)
    {
        var path = Path.Combine(Path.GetTempPath(), "mousescan-test-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, json);
        try { return AppSettings.Load(path); }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Defaults_are_hold_and_release_with_two_loops()
    {
        var s = new AppSettings();
        Assert.Equal(InteractionStyle.Wortampel, s.Timing.Style);
        Assert.Equal(2, s.Timing.Loops);
        Assert.True(s.Mouse.TargetMagnet);
    }

    [Fact]
    public void Old_settings_file_keeps_switch_and_tempo_but_gets_the_new_style()
    {
        var s = LoadJson("""
            { "SchemaVersion": 1,
              "Switch": { "VirtualKey": 40, "DisplayName": "Pfeil runter" },
              "Timing": { "Style": "Automatic", "StepMs": 1300, "TapMaxMs": 350, "Loops": 3, "BackHoldMs": 1500,
                          "WakeHoldMs": 2500, "HelpHoldMs": 8000, "HelpEndHoldMs": 2000 },
              "Mouse": { "ElementScan": true, "SweepSeconds": 9 },
              "General": { "FirstRunDone": true } }
            """);
        Assert.Equal(40, s.Switch.VirtualKey);
        Assert.Equal(1300, s.Timing.StepMs);
        Assert.Equal(9, s.Mouse.SweepSeconds);
        Assert.True(s.General.FirstRunDone);
        Assert.Equal(InteractionStyle.Wortampel, s.Timing.Style);
        Assert.Equal(2, s.Timing.Loops);
        Assert.Equal(new TimingSettings().TapMaxMs, s.Timing.TapMaxMs);   // angehoben auf die aktuelle Vorgabe
        Assert.Equal(AppSettings.CurrentSchema, s.SchemaVersion);
        Assert.Equal(3000, s.Timing.HideHoldMs);                  // Felder früherer Versionen (Hilferuf) stören nicht
    }

    [Theory]
    [InlineData("Tap", InteractionStyle.Tap)]
    [InlineData("Wortampel", InteractionStyle.Wortampel)]
    [InlineData("Automatic", InteractionStyle.Tap)]
    [InlineData("Step", InteractionStyle.Tap)]
    [InlineData("Inverse", InteractionStyle.Wortampel)]
    public void Style_names_of_all_versions_are_readable(string name, InteractionStyle expected)
    {
        var s = LoadJson("{ \"SchemaVersion\": 2, \"Timing\": { \"Style\": \"" + name + "\" } }");
        Assert.Equal(expected, s.Timing.Style);
    }

    [Fact]
    public void Settings_survive_a_round_trip()
    {
        var s = new AppSettings();
        s.Timing.Style = InteractionStyle.Tap;
        s.Mouse.ScrollNotches = 7;
        var c = s.Clone();
        Assert.Equal(InteractionStyle.Tap, c.Timing.Style);
        Assert.Equal(7, c.Mouse.ScrollNotches);
    }

    [Fact]
    public void Old_frequency_layout_becomes_the_abc_layout()
    {
        var s = new AppSettings();
        s.Keyboard.LayoutId = "wortampel-haeufigkeit";
        s.Normalize();
        Assert.Equal("wortampel-abc", s.Keyboard.LayoutId);
        Assert.Equal(KeyboardKind.Wortampel, s.Keyboard.Kind);
        Assert.True(s.Keyboard.Morse.CommandHoldMs >= s.Timing.TapMaxMs + 500);
    }

    [Fact]
    public void Normalize_keeps_min_press_below_a_tap_and_other_values_usable()
    {
        var s = new AppSettings();
        s.Timing.MinPressMs = 2000;
        s.Timing.HideHoldMs = 200;
        s.Keyboard.CharStepPercent = 5;
        s.Normalize();
        Assert.True(s.Timing.MinPressMs < s.Timing.TapMaxMs);
        Assert.Equal(1500, s.Timing.HideHoldMs);                  // nie so kurz, dass es beim Bedienen auslöst
        Assert.Equal(30, s.Keyboard.CharStepPercent);
        s.Timing.HideHoldMs = 0;                                  // aus bleibt aus
        s.Normalize();
        Assert.Equal(0, s.Timing.HideHoldMs);
    }

    [Fact]
    public void Broken_file_falls_back_to_defaults()
    {
        var s = LoadJson("{ das ist kein JSON");
        Assert.Equal(new AppSettings().Timing.StepMs, s.Timing.StepMs);
    }
}

public class AutostartPolicyTests
{
    private const string Installed = @"C:\Users\x\AppData\Local\MouseScan\current\MouseScan.exe";
    private const string Dev = @"D:\src\bin\Release\MouseScan.exe";

    [Fact]
    public void Command_and_path_round_trip_even_with_spaces()
    {
        var exe = @"C:\Program Files\Mouse Scan\MouseScan.exe";
        Assert.Equal(exe, AutostartPolicy.ExePath(AutostartPolicy.Command(exe)));
        Assert.Equal(@"C:\a\b.exe", AutostartPolicy.ExePath(@"C:\a\b.exe --autostart"));
        Assert.Null(AutostartPolicy.ExePath(null));
        Assert.Null(AutostartPolicy.ExePath("   "));
    }

    [Fact]
    public void Missing_entry_is_written_and_a_matching_one_is_left_alone()
    {
        Assert.True(AutostartPolicy.ShouldRewrite(null, Dev, registeredExists: false, currentIsInstalled: false));
        Assert.False(AutostartPolicy.ShouldRewrite(AutostartPolicy.Command(Installed), Installed.ToUpperInvariant(), true, true));
    }

    [Fact]
    public void Installed_version_takes_over_from_another_copy_but_not_the_other_way_round()
    {
        // Eintrag zeigt auf die Entwicklungskopie, jetzt läuft die installierte Version → umstellen
        Assert.True(AutostartPolicy.ShouldRewrite(AutostartPolicy.Command(Dev), Installed, registeredExists: true, currentIsInstalled: true));
        // Eintrag zeigt auf die Installation, jetzt läuft eine andere Kopie → Finger weg
        Assert.False(AutostartPolicy.ShouldRewrite(AutostartPolicy.Command(Installed), Dev, registeredExists: true, currentIsInstalled: false));
    }

    [Fact]
    public void Entry_pointing_to_a_deleted_copy_is_repaired()
    {
        Assert.True(AutostartPolicy.ShouldRewrite(AutostartPolicy.Command(@"E:\weg\MouseScan.exe"), Dev, registeredExists: false, currentIsInstalled: false));
    }
}

public class TypingPilotTests
{
    /// <summary>Echte Vorgaben (wie in der Einführung), nur die Tastaturart und Bedienart wechseln.</summary>
    [Theory]
    [InlineData(KeyboardKind.Wortampel, InteractionStyle.Wortampel)]
    [InlineData(KeyboardKind.Wortampel, InteractionStyle.Tap)]
    [InlineData(KeyboardKind.Qwertz, InteractionStyle.Wortampel)]
    [InlineData(KeyboardKind.Qwertz, InteractionStyle.Tap)]
    [InlineData(KeyboardKind.Morse, InteractionStyle.Wortampel)]
    public void The_pilot_types_hallo_on_the_real_keyboard(KeyboardKind kind, InteractionStyle style)
    {
        var s = new AppSettings();
        s.Timing.Style = style;
        s.Keyboard.Kind = kind;
        s.Keyboard.WordPrediction = false;
        s.Normalize();
        var layouts = LayoutStore.LoadAll(null);
        var kb = new KeyboardController(s, LayoutStore.For(layouts, s.Keyboard), new WordPredictor()) { Layers = layouts };
        var app = new AppController(kb, new DesktopController(s), s);
        app.SetMode(AppMode.Keyboard);
        var pilot = new TypingPilot(app, "hallo");
        double t = 0;
        while (!pilot.Done && t < 120_000)
        {
            pilot.Tick(T.Ms(t));
            t += 15;
        }
        Assert.True(pilot.Done, $"geschrieben: „{pilot.Typed}“ nach {t / 1000:0} s");
        Assert.Equal("hallo", pilot.Typed.Trim().ToLowerInvariant());
        Assert.True(t < 60_000, $"zu langsam: {t / 1000:0} s");
    }
}

public class KeyboardPracticeTests
{
    [Fact]
    public void Trying_out_runs_all_three_keyboards_and_returns_to_the_choice()
    {
        var s = new AppSettings();
        var w = new SetupWizard(s, switchKnown: false, TimeSpan.Zero);
        var sim = new Sim(w.Tick);
        w.OnLearned(SwitchSourceKind.Keyboard, 0x41, "A", sim.At);
        sim.Wait(400);
        w.OnLearned(SwitchSourceKind.Keyboard, 0x41, "A", sim.At);     // geführte Einführung
        for (int n = 0; n < 20 && w.Step != SetupStep.TourWrite; n++)   // geführt bis zum Schreiben: jeweils die Empfehlung
        {
            var ids = w.Options.Select(o => o.Id).ToList();
            int pick = w.Step == SetupStep.Speed ? ids.IndexOf(SpeedPresets.Medium.Id) : 0;
            w.Choose(pick, sim.At);
            sim.Wait(600);
        }
        Assert.Equal(SetupStep.TourWrite, w.Step);
        int at = w.Options.ToList().FindIndex(o => o.Id == "try");
        Assert.True(at > 0, "„Selbst ausprobieren“ fehlt");
        w.Choose(at, sim.At);
        var p = w.Practice!;
        Assert.NotNull(p);
        Assert.Equal(KeyboardKind.Wortampel, p.Kind);
        Assert.True(p.App.Keyboard.Nav.IsOpen == false);

        // Wortampel: mit dem echten Ablauf „hallo“ schreiben – der Pilot drückt, die Übung zählt mit.
        var pilot = new TypingPilot(p.App, KeyboardPractice.Word);
        while (!p.Succeeded && sim.Now < 120_000) { pilot.Tick(sim.At); sim.Wait(15); }
        Assert.True(p.Succeeded, $"geschrieben: „{p.Typed}“");
        Assert.Contains(KeyboardKind.Wortampel, p.Done);
        sim.Wait(KeyboardPractice.CelebrateMs + 50);
        Assert.Equal(KeyboardKind.Qwertz, p.Kind);                // nach „hallo“ von selbst weiter
        Assert.Equal("", p.Typed);

        sim.Wait(KeyboardPractice.IdleSkipMs + 100);              // nichts gedrückt: übersprungen
        Assert.Equal(KeyboardKind.Morse, p.Kind);
        Assert.Contains(KeyboardKind.Qwertz, p.Skipped);

        w.OnPress(sim.At);                                        // der Taster geht an die Übung, nicht an die Auswahl
        Assert.Equal(SetupStep.TourWrite, w.Step);
        p.Skip(sim.At);                                           // letzte Tastatur übersprungen: zurück zur Wahl
        sim.Wait(20);
        Assert.Null(w.Practice);
        Assert.Equal(SetupStep.TourWrite, w.Step);
        Assert.Equal(KeyboardKind.Wortampel, w.Settings.Keyboard.Kind);   // die Wahl selbst bleibt offen
    }

    [Fact]
    public void A_switch_still_held_from_choosing_writes_nothing_and_raw_presses_work()
    {
        var s = T.Fast();
        var p = new KeyboardPractice(s, TimeSpan.Zero);
        p.OnRaw(false, T.Ms(50));                                 // Loslassen vom Wählen: zählt nicht
        p.Tick(T.Ms(100));
        Assert.False(p.App.Keyboard.Nav.IsOpen);
        p.OnRaw(true, T.Ms(600));                                 // echter Druck: Wortampel öffnet beim Halten
        p.Tick(T.Ms(700));
        Assert.True(p.App.Keyboard.Nav.IsOpen);
        Assert.True(p.SwitchDown);
        p.Stop();
        Assert.True(p.Finished);
    }
}

public class ReviewFixTests
{
    [Fact]
    public void Word_pause_always_stays_well_behind_the_letter_pause_of_the_tempo()
    {
        var s = new AppSettings();
        s.Keyboard.Morse.Tempo = MorseTempo.Gemuetlich;          // Buchstabe nach 1,8 s
        s.Keyboard.Morse.PauseMs = 400;                           // Rest aus „eigenes“
        s.Keyboard.Morse.WordPauseMs = 2000;
        s.Normalize();
        Assert.True(s.Keyboard.Morse.WordPause(s.Timing) >= 1800 + 800);
        s.Keyboard.Morse.WordPauseMs = 0;
        Assert.Equal(0, s.Keyboard.Morse.WordPause(s.Timing));
    }

    [Theory]
    [InlineData(MorseTempo.Zuegig)]
    [InlineData(MorseTempo.Schnell)]
    [InlineData(MorseTempo.SehrSchnell)]
    [InlineData(MorseTempo.Eigen)]
    public void A_dot_stays_possible_with_a_long_minimum_press(MorseTempo tempo)
    {
        var s = new AppSettings();
        s.Timing.Style = InteractionStyle.Tap;
        s.Timing.MinPressMs = 300;
        s.Keyboard.Morse.Tempo = tempo;
        s.Keyboard.Morse.DashMs = 150;
        s.Normalize();
        var (dash, _, command) = s.Keyboard.Morse.Timings(s.Timing);
        Assert.True(dash >= s.Timing.MinPressMs + 100, $"Strich ab {dash} ms, Mindestdruck {s.Timing.MinPressMs} ms");
        Assert.True(command >= dash + 400);
    }

    [Fact]
    public void A_press_held_over_a_keyboard_change_is_ignored_but_a_quick_new_one_counts()
    {
        var s = T.Fast();
        var p = new KeyboardPractice(s, TimeSpan.Zero);
        p.OnRaw(true, T.Ms(1000));                                // gehalten …
        p.Tick(T.Ms(1100));
        p.Skip(T.Ms(1200));                                       // … während die Tastatur wechselt
        Assert.Equal(KeyboardKind.Qwertz, p.Kind);
        Assert.False(p.SwitchDown);
        p.OnRaw(false, T.Ms(1300));                               // Loslassen des alten Drucks: nichts
        p.Tick(T.Ms(1350));
        Assert.False(p.App.Keyboard.Nav.IsOpen);
        p.OnRaw(true, T.Ms(1400));                                // neuer Druck kurz nach dem Wechsel zählt
        p.Tick(T.Ms(1600));
        Assert.True(p.SwitchDown);
        Assert.True(p.App.Keyboard.Nav.IsOpen);
    }

    [Fact]
    public void After_trying_out_the_switch_rests_briefly_before_choosing()
    {
        var w = new SetupWizard(new AppSettings(), switchKnown: false, TimeSpan.Zero);
        var sim = new Sim(w.Tick);
        w.OnLearned(SwitchSourceKind.Keyboard, 0x41, "A", sim.At);
        sim.Wait(400);
        w.OnLearned(SwitchSourceKind.Keyboard, 0x41, "A", sim.At);
        for (int n = 0; n < 20 && w.Step != SetupStep.TourWrite; n++)
        {
            var ids = w.Options.Select(o => o.Id).ToList();
            w.Choose(w.Step == SetupStep.Speed ? ids.IndexOf(SpeedPresets.Medium.Id) : 0, sim.At);
            sim.Wait(600);
        }
        w.Choose(w.Options.ToList().FindIndex(o => o.Id == "try"), sim.At);
        sim.Wait(100);
        w.EndPractice(sim.At);
        sim.Wait(800);
        w.OnPress(sim.At);                                        // noch in der Ruhezeit: nichts
        Assert.Equal(SetupStep.TourWrite, w.Step);
        sim.Wait(1000);
        w.OnPress(sim.At);                                        // danach wählt der Taster wieder
        Assert.NotEqual(SetupStep.TourWrite, w.Step);
    }
}

public class PrecisionTests
{
    [Fact]
    public void A_short_contact_dropout_while_holding_is_not_a_release()
    {
        var f = new SwitchFilter();
        f.Configure(new TimingSettings());                       // Vorgaben: Loslassen erst nach 60 ms
        var edges = new List<(SwitchEdge, double)>();
        f.Edge += (e, at) => edges.Add((e, at.TotalMilliseconds));
        f.Raw(true, T.Ms(0)); f.Tick(T.Ms(30));
        f.Raw(false, T.Ms(1200)); f.Tick(T.Ms(1230));            // 40 ms Wackler
        f.Raw(true, T.Ms(1240)); f.Tick(T.Ms(1300));
        f.Raw(false, T.Ms(2000)); f.Tick(T.Ms(2100));            // echtes Loslassen
        Assert.Equal(new[] { (SwitchEdge.Down, 0.0), (SwitchEdge.Up, 2000.0) }, edges);
    }

    [Fact]
    public void Fast_morse_presses_are_not_swallowed_by_the_repeat_lock()
    {
        var f = new SwitchFilter();
        f.Configure(new TimingSettings(), morse: true);
        Assert.Equal(SwitchFilter.MorseIgnoreRepeatMs, f.IgnoreRepeatMs);
        f.Configure(new TimingSettings(), morse: false);
        Assert.Equal(new TimingSettings().IgnoreRepeatMs, f.IgnoreRepeatMs);
    }

    [Fact]
    public void The_clock_waits_for_a_press_still_in_the_filter()
    {
        var f = new SwitchFilter { DebounceMs = 25, MinPressMs = 150 };
        Assert.Equal(T.Ms(500), f.ClockFor(T.Ms(500)));
        f.Raw(true, T.Ms(1000));
        Assert.Equal(T.Ms(1000), f.ClockFor(T.Ms(1100)));          // noch nicht gemeldet: Abläufe halten bei 1000
        f.Tick(T.Ms(1160));
        Assert.Equal(T.Ms(1200), f.ClockFor(T.Ms(1200)));          // gemeldet: wieder die echte Zeit
    }

    [Fact]
    public void A_deliberately_long_dash_is_not_discarded()
    {
        var s = new AppSettings();
        s.Keyboard.Kind = KeyboardKind.Morse;
        s.Normalize();
        var tm = s.Keyboard.Morse.Timings(s.Timing);
        var (kb, typed, _, sim) = KeyboardHoldTests.Create(s);
        kb.OnDown(sim.At); sim.Wait(200); kb.OnUp(sim.At);       // · (Buchstabe offen)
        sim.Wait(300);
        kb.OnDown(sim.At);
        sim.Wait(tm.Command + 100);                               // länger als die Befehlszeit – aber noch ein Strich
        Assert.Equal(".", kb.Morse.Code);
        Assert.False(kb.Morse.LastDiscarded);
        kb.OnUp(sim.At);
        sim.Wait(tm.Pause + 50);
        Assert.Equal("a", typed.Single().ToLowerInvariant());      // · − = a (am Satzanfang groß)
        Assert.True(kb.Morse.DiscardMs >= 4 * tm.Dash);
    }

    [Fact]
    public void Reaction_grace_never_takes_more_than_part_of_a_very_short_step()
    {
        var ring = new MouseScan.Core.Scanning.Ring(5, TimeSpan.Zero, 200, 200, 2);
        Assert.Equal(80, ring.GraceFor(120));
        Assert.Equal(120, new MouseScan.Core.Scanning.Ring(5, TimeSpan.Zero, 1000, 1000, 2).GraceFor(120));
    }
}

/// <summary>Grundregel: Genommen wird, was beim Drücken zu sehen ist – auch kurz nach dem Weiterspringen.</summary>
public class WhatYouSeeTests
{
    [Theory]
    [InlineData(InteractionStyle.Wortampel)]
    [InlineData(InteractionStyle.Tap)]
    public void Pressing_just_after_the_highlight_moved_takes_the_new_row(InteractionStyle style)
    {
        var s = new AppSettings();
        s.Timing.Style = style;
        s.Keyboard.WordPrediction = false;
        s.Normalize();
        var layouts = LayoutStore.LoadAll(null);
        var kb = new KeyboardController(s, LayoutStore.For(layouts, s.Keyboard), new WordPredictor()) { Layers = layouts };
        var app = new AppController(kb, new DesktopController(s), s);
        app.SetMode(AppMode.Keyboard);
        double t = 1000;
        void Run(double until) { while (t < until) { t += 5; app.Tick(T.Ms(t)); } }
        app.OnEdge(SwitchEdge.Down, T.Ms(t));
        Run(t + 40);
        if (style == InteractionStyle.Tap) { app.OnEdge(SwitchEdge.Up, T.Ms(t)); Run(t + 40); }
        // bis die Markierung zum dritten Mal weiterspringt
        string? prev = kb.Nav.Current!.Current!.Label;
        int changes = 0;
        while (changes < 3) { t += 1; app.Tick(T.Ms(t)); var cur = kb.Nav.Current!.Current!.Label; if (cur != prev) { changes++; prev = cur; } }
        int shown = kb.Nav.Current!.Highlight;
        double at = t + 60;                                       // 60 ms danach: sichtbar ist schon die neue Zeile
        Run(at);
        app.OnEdge(style == InteractionStyle.Wortampel ? SwitchEdge.Up : SwitchEdge.Down, T.Ms(at));
        Assert.Equal(shown, kb.Nav.Levels[0].Highlight);
    }

    [Fact]
    public void Old_reaction_grace_of_120_ms_becomes_the_display_lag()
    {
        var path = Path.Combine(Path.GetTempPath(), "mousescan-test-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, """{ "SchemaVersion": 2, "Timing": { "ReactionGraceMs": 120 } }""");
        try { Assert.Equal(TimingSettings.DisplayLagMs, AppSettings.Load(path).Timing.ReactionGraceMs); }
        finally { File.Delete(path); }
        Assert.Equal(TimingSettings.DisplayLagMs, new AppSettings().Timing.ReactionGraceMs);
    }
}
