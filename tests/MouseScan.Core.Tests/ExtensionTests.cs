using System.Text.Json;
using MouseScan.Core.Input;
using MouseScan.Core.Keyboard;
using MouseScan.Core.Prediction;
using MouseScan.Core.Scanning;
using MouseScan.Core.Settings;

namespace MouseScan.Core.Tests;

// ====================================================================== Eigene Tastaturen

public sealed class KeyChordTests
{
    [Theory]
    [InlineData("Strg+C", KeyModifiers.Ctrl, "C")]
    [InlineData("ctrl+shift+t", KeyModifiers.Ctrl | KeyModifiers.Shift, "T")]
    [InlineData("Alt+F4", KeyModifiers.Alt, "F4")]
    [InlineData("Win+D", KeyModifiers.Meta, "D")]
    [InlineData("Eingabe", KeyModifiers.None, "Enter")]
    [InlineData("Strg++", KeyModifiers.Ctrl, "+")]
    [InlineData("Umschalt+Pos1", KeyModifiers.Shift, "Home")]
    public void Parses_german_and_english_names(string text, KeyModifiers mods, string key)
    {
        Assert.True(KeyChord.TryParse(text, out var c, out var err), err);
        Assert.Equal(mods, c.Modifiers);
        Assert.Equal(key, c.Key);
    }

    [Fact]
    public void Mod_means_ctrl_on_windows_and_cmd_on_mac()
    {
        var c = KeyChord.Parse("Mod+V")!;
        Assert.Equal(KeyModifiers.Ctrl, c.ModifiersFor(mac: false));
        Assert.Equal(KeyModifiers.Meta, c.ModifiersFor(mac: true));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Strg+")]
    [InlineData("Hyper+C")]
    [InlineData("F25")]
    [InlineData("Taste")]
    public void Rejects_nonsense(string text) => Assert.False(KeyChord.TryParse(text, out _, out _));
}

public sealed class LayoutFileTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ms-layout-" + Guid.NewGuid().ToString("N"));

    public LayoutFileTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private string Write(string name, string json)
    {
        var f = Path.Combine(_dir, name);
        File.WriteAllText(f, json);
        return f;
    }

    private const string Good = """
    {
      "id": "test-satz", "name": "Sätze", "author": "Test",
      "style": { "key": "#1E293B", "text": "#FFFFFF", "corner": 20 },
      "rows": [
        { "name": "Grüße", "color": "#2E9E44", "symbol": "☺", "keys": [
          { "label": "Hallo", "text": "Hallo! ", "icon": "👋" },
          { "label": "Kopieren", "hotkey": "Strg+C" },
          { "label": "Mehr", "group": [
             { "text": "Danke " },
             { "label": "Noch tiefer", "group": [ { "text": "Tschüss " }, { "chars": ["!"] } ] }
          ] }
        ] },
        { "name": "Web", "color": "#2563EB", "keys": [ { "label": "Wetter", "url": "https://wetter.de" }, { "label": "Klicken", "action": "mouse" } ] }
      ]
    }
    """;

    [Fact]
    public void Loads_valid_file_with_new_features()
    {
        var all = LayoutStore.LoadAll(_dir, out var problems);
        Write("satz.json", Good);
        all = LayoutStore.LoadAll(_dir, out problems);
        Assert.DoesNotContain(problems, p => p.Error);
        var l = all.Single(x => x.Id == "test-satz");
        Assert.Equal(20, l.Style!.Corner);
        Assert.Equal("☺", l.Rows[0].Symbol);
        Assert.True(l.Rows[0].Keys[2].IsGroup);
        Assert.Equal(_dir, l.BaseDir);
    }

    [Fact]
    public void Broken_json_is_reported_with_line_and_skipped()
    {
        Write("kaputt.json", "{\n \"id\": \"x\",\n \"rows\": [ { \"keys\": [ } ]\n}");
        var all = LayoutStore.LoadAll(_dir, out var problems);
        var p = Assert.Single(problems);
        Assert.True(p.Error);
        Assert.Contains("Zeile", p.Where);
        Assert.DoesNotContain(all, l => l.Id == "x");
    }

    [Fact]
    public void Mistakes_are_explained_per_key()
    {
        Write("fehler.json", """
        { "id": "f", "rows": [ { "name": "A", "color": "grün", "keys": [
            { "label": "nichts" },
            { "text": "a", "hotkey": "Strg+C" },
            { "hotkey": "Hyper+X" },
            { "url": "file:///C:/Windows/system32/cmd.exe" },
            { "label": "Bild", "text": "x", "image": "fehlt.png" },
            { "label": "Ebene", "action": "layer", "layer": "gibt-es-nicht" }
        ] } ] }
        """);
        LayoutStore.LoadAll(_dir, out var problems);
        string all = string.Join("\n", problems);
        Assert.Contains("keine Farbe", all);
        Assert.Contains("tut nichts", all);
        Assert.Contains("mehrere Aufgaben", all);
        Assert.Contains("Zusatztaste", all);
        Assert.Contains("http", all);
        Assert.Contains("nicht gefunden", all);
        Assert.Contains("Reihe 1 („A“), Taste 2", all);
    }

    [Fact]
    public void Unknown_layer_is_only_a_warning()
    {
        Write("ebene.json", """{ "id": "e", "rows": [ { "keys": [ { "label": "x", "action": "layer", "layer": "nix" } ] } ] }""");
        var all = LayoutStore.LoadAll(_dir, out var problems);
        Assert.Contains(all, l => l.Id == "e");
        Assert.Contains(problems, p => !p.Error && p.Message.Contains("nix"));
    }

    [Fact]
    public void Custom_keys_type_text_send_hotkeys_and_open_nested_groups()
    {
        var f = Write("satz.json", Good);
        var (layout, _) = LayoutStore.LoadFile(f);
        var kb = new KeyboardController(T.Fast(), layout!, new WordPredictor());
        var typed = new List<string>();
        var chords = new List<KeyChord>();
        var urls = new List<string>();
        bool mouse = false;
        kb.TypeText += typed.Add;
        kb.Hotkey += chords.Add;
        kb.OpenUrl += urls.Add;
        kb.SwitchToMouseRequested += () => mouse = true;

        var rows = kb.RootItems().Where(i => i.Tag is RowTag).ToList();
        var greet = rows[0].Children!();
        Assert.Equal("Hallo", greet[0].Label);
        greet[0].Execute!();
        greet[1].Execute!();
        var more = greet[2].Children!();
        Assert.IsType<GroupKeyTag>(more[0].Tag);
        more[0].Execute!();
        var deeper = more[1].Children!();
        deeper[0].Execute!();
        deeper[1].Execute!();
        var web = rows[1].Children!();
        web[0].Execute!();
        web[1].Execute!();

        Assert.Equal(new[] { "Hallo! ", "Danke ", "Tschüss ", "!" }, typed);
        Assert.Equal("C", Assert.Single(chords).Key);
        Assert.Equal("https://wetter.de", Assert.Single(urls));
        Assert.True(mouse);
    }

    [Fact]
    public void Old_layout_files_still_load_unchanged()
    {
        var all = LayoutStore.LoadAll(null);
        var w = LayoutStore.Pick(all, LayoutStore.Wortampel);
        Assert.Null(w.Style);
        Assert.All(w.Rows.SelectMany(r => r.Keys), k => Assert.False(k.IsGroup));
        Assert.Empty(LayoutValidator.Check(w, "wortampel"));
    }

    [Fact]
    public void Example_keyboards_in_docs_are_valid()
    {
        var dir = Path.Combine(RepoRoot(), "docs", "beispiele", "tastaturen");
        if (!Directory.Exists(dir)) return;
        var all = LayoutStore.LoadAll(dir, out var problems);
        Assert.Empty(problems);
        Assert.True(all.Count(l => l.SourceFile != null) >= 2);
    }

    internal static string RepoRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "MouseScan.slnx"))) d = d.Parent;
        return d?.FullName ?? ".";
    }
}

// ====================================================================== Controller

public sealed class InputRouterTests
{
    private static (InputRouter r, List<(bool down, double t)> sw, List<(InputRole role, string? arg)> acts) Create(params InputBinding[] bindings)
    {
        var s = new ControllerSettings { Bindings = bindings.ToList(), LevelSettleMs = 300 }.Normalize();
        var r = new InputRouter(s);
        var sw = new List<(bool, double)>();
        var acts = new List<(InputRole, string?)>();
        r.SwitchChanged += (d, t) => sw.Add((d, t.TotalMilliseconds));
        r.Triggered += (role, arg, _) => acts.Add((role, arg));
        return (r, sw, acts);
    }

    [Fact]
    public void Button_bound_as_switch_presses_and_releases()
    {
        var (r, sw, _) = Create(new InputBinding { Signal = "joy:1:b3", Role = InputRole.Switch });
        r.Report("joy:1:b3", 1, T.Ms(100));
        r.Report("joy:1:b3", 0, T.Ms(400));
        Assert.Equal(new[] { (true, 100.0), (false, 400.0) }, sw);
    }

    [Fact]
    public void Two_devices_as_switch_count_as_one_switch()
    {
        var (r, sw, _) = Create(
            new InputBinding { Signal = "key:0x20", Role = InputRole.Switch },
            new InputBinding { Signal = "ext:fuss", Role = InputRole.Switch });
        r.Report("key:0x20", 1, T.Ms(0));
        r.Report("ext:fuss", 1, T.Ms(50));
        r.Report("key:0x20", 0, T.Ms(100));
        Assert.True(r.SwitchDown);
        r.Report("ext:fuss", 0, T.Ms(200));
        Assert.Equal(new[] { (true, 0.0), (false, 200.0) }, sw);
    }

    [Fact]
    public void Axis_threshold_uses_hysteresis_against_flutter()
    {
        var (r, sw, _) = Create(new InputBinding { Signal = "xinput:1:rt", Role = InputRole.Switch, Threshold = 0.5, Hysteresis = 0.1 });
        r.Report("xinput:1:rt", 0.55, T.Ms(0));
        r.Report("xinput:1:rt", 0.45, T.Ms(10));   // innerhalb der Hysterese: bleibt gedrückt
        r.Report("xinput:1:rt", 0.52, T.Ms(20));
        r.Report("xinput:1:rt", 0.35, T.Ms(30));   // jetzt los
        Assert.Equal(new[] { (true, 0.0), (false, 30.0) }, sw);
    }

    [Fact]
    public void Negative_threshold_means_other_direction()
    {
        var (r, _, acts) = Create(
            new InputBinding { Signal = "ext:atem", Role = InputRole.Pause, Threshold = -0.5 },
            new InputBinding { Signal = "ext:atem", Role = InputRole.Next, Threshold = 0.5 });
        r.Report("ext:atem", -0.8, T.Ms(0));
        r.Report("ext:atem", 0, T.Ms(100));
        r.Report("ext:atem", 0.8, T.Ms(200));
        r.Report("ext:atem", 0, T.Ms(300));
        Assert.Equal(new[] { InputRole.Pause, InputRole.Next }, acts.Select(a => a.role));
    }

    private static InputBinding[] TwoLevels() => new[]
    {
        new InputBinding { Signal = "ext:druck", Role = InputRole.Next, Threshold = 0.3 },
        new InputBinding { Signal = "ext:druck", Role = InputRole.Switch, Threshold = 0.8 },
    };

    [Fact]
    public void Levels_short_light_press_counts_as_lower_level_tap()
    {
        var (r, sw, acts) = Create(TwoLevels());
        r.Report("ext:druck", 0.4, T.Ms(0));
        r.Tick(T.Ms(100));
        r.Report("ext:druck", 0.1, T.Ms(150));
        Assert.Equal(InputRole.Next, Assert.Single(acts).role);
        Assert.Empty(sw);
    }

    [Fact]
    public void Levels_passing_through_lower_level_does_not_trigger_it()
    {
        var (r, sw, acts) = Create(TwoLevels());
        r.Report("ext:druck", 0.4, T.Ms(0));     // auf dem Weg nach oben
        r.Report("ext:druck", 0.9, T.Ms(60));    // oberste Stufe: gilt sofort, Halten möglich
        Assert.Equal(new[] { (true, 60.0) }, sw);
        r.Tick(T.Ms(1000));
        r.Report("ext:druck", 0.5, T.Ms(1100));  // etwas nachlassen: bleibt gedrückt
        Assert.True(r.SwitchDown);
        r.Report("ext:druck", 0.0, T.Ms(1500));
        Assert.Equal(new[] { (true, 60.0), (false, 1500.0) }, sw);
        Assert.Empty(acts);
    }

    [Fact]
    public void Levels_holding_lower_level_commits_it_after_settle_time()
    {
        var bindings = new[]
        {
            new InputBinding { Signal = "ext:druck", Role = InputRole.Switch, Threshold = 0.3 },
            new InputBinding { Signal = "ext:druck", Role = InputRole.Pause, Threshold = 0.8 },
        };
        var (r, sw, acts) = Create(bindings);
        r.Report("ext:druck", 0.4, T.Ms(0));
        r.Tick(T.Ms(200));
        Assert.Empty(sw);
        r.Tick(T.Ms(310));
        Assert.Equal(new[] { (true, 300.0) }, sw);   // gilt ab Ende der Wartezeit – gehalten
        r.Report("ext:druck", 0.9, T.Ms(500));       // danach höher: ändert nichts mehr
        r.Report("ext:druck", 0.0, T.Ms(900));
        Assert.Equal(new[] { (true, 300.0), (false, 900.0) }, sw);
        Assert.Empty(acts);
    }

    [Fact]
    public void Tap_from_level_lasts_long_enough_for_the_filter()
    {
        var bindings = new[]
        {
            new InputBinding { Signal = "ext:druck", Role = InputRole.Switch, Threshold = 0.3 },
            new InputBinding { Signal = "ext:druck", Role = InputRole.Pause, Threshold = 0.8 },
        };
        var (r, sw, _) = Create(bindings);
        r.Report("ext:druck", 0.4, T.Ms(0));
        r.Report("ext:druck", 0.0, T.Ms(100));
        Assert.Equal(new[] { (true, 100.0) }, sw);
        r.Tick(T.Ms(300));
        Assert.Equal(new[] { (true, 100.0), (false, 100.0 + InputRouter.TapMs) }, sw);
    }

    [Fact]
    public void Already_held_input_does_not_fire_after_reconfigure()
    {
        var (r, sw, _) = Create(new InputBinding { Signal = "joy:1:b1", Role = InputRole.Switch });
        r.Report("joy:1:b1", 1, T.Ms(0));
        r.Configure(new ControllerSettings { Bindings = { new InputBinding { Signal = "joy:1:b1", Role = InputRole.Switch } } });
        r.Report("joy:1:b1", 0, T.Ms(100));
        r.Report("joy:1:b1", 1, T.Ms(200));
        Assert.Equal((true, 200.0), sw[^1]);
        Assert.DoesNotContain((true, 0.0), sw.Skip(2));
    }

    [Fact]
    public void Pointer_axes_have_dead_zone_and_full_speed_at_the_stop()
    {
        var (r, _, _) = Create(
            new InputBinding { Signal = "joy:1:x", Role = InputRole.PointerX, DeadZone = 0.2, Speed = 1000 },
            new InputBinding { Signal = "joy:1:y", Role = InputRole.PointerY, DeadZone = 0.2, Speed = -500 });
        r.Report("joy:1:x", 0.1, T.Ms(0));
        r.Report("joy:1:y", -1, T.Ms(0));
        var v = r.PointerVelocity();
        Assert.Equal(0, v.X);
        Assert.Equal(500, v.Y, 3);
        r.Report("joy:1:x", 1, T.Ms(10));
        Assert.Equal(1000, r.PointerVelocity().X, 3);
        r.Report("joy:1:x", 0.6, T.Ms(20));
        Assert.InRange(r.PointerVelocity().X, 100, 500);   // sanfter Anfang
    }

    [Fact]
    public void Learning_picks_the_first_clearly_moved_input_and_triggers_nothing()
    {
        var (r, sw, _) = Create(new InputBinding { Signal = "joy:1:b1", Role = InputRole.Switch });
        r.Report("joy:1:z", -1, T.Ms(0));          // Trigger, der bei −1 ruht
        string? learned = null;
        r.BeginLearn((s, _) => learned = s);
        r.Report("joy:1:x", 0.2, T.Ms(10));        // Stick wackelt leicht
        r.Report("joy:1:b1", 1, T.Ms(20));         // wird eingelernt, nicht als Taster gewertet
        Assert.Equal("joy:1:b1", learned);
        Assert.Empty(sw);
        r.BeginLearn((s, _) => learned = s);
        r.Report("joy:1:z", -0.2, T.Ms(30));       // Trigger gedrückt: 0,8 aus der Ruhe
        Assert.Equal("joy:1:z", learned);
    }

    [Fact]
    public void Settings_round_trip_through_json()
    {
        var s = new AppSettings();
        s.Controllers.Bindings.Add(new InputBinding { Signal = "XInput:1:RT", Role = InputRole.Hotkey, Argument = "Strg+C", Threshold = 0.7 });
        s.Controllers.ApiEnabled = true;
        var back = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(s, AppSettings.JsonOptions), AppSettings.JsonOptions)!.Normalize();
        var b = Assert.Single(back.Controllers.Bindings);
        Assert.Equal("xinput:1:rt", b.Signal);
        Assert.Equal(InputRole.Hotkey, b.Role);
        Assert.True(back.Controllers.ApiEnabled);
    }
}

public sealed class SignalProtocolTests
{
    [Theory]
    [InlineData("down", ProtocolKind.Switch, "", 1)]
    [InlineData("UP", ProtocolKind.Switch, "", 0)]
    [InlineData("tap", ProtocolKind.Tap, "", 0)]
    [InlineData("fuss down", ProtocolKind.Signal, "ext:fuss", 1)]
    [InlineData("signal fuss up", ProtocolKind.Signal, "ext:fuss", 0)]
    [InlineData("druck 0.73", ProtocolKind.Signal, "ext:druck", 0.73)]
    [InlineData("achse -2", ProtocolKind.Signal, "ext:achse", -1)]
    [InlineData("pause", ProtocolKind.Action, "pause", 0)]
    [InlineData("action next", ProtocolKind.Action, "next", 0)]
    [InlineData("# Kommentar", ProtocolKind.Ignore, "", 0)]
    [InlineData("mousescan 1", ProtocolKind.Ignore, "", 0)]
    [InlineData("", ProtocolKind.Ignore, "", 0)]
    public void Parses_lines(string line, ProtocolKind kind, string name, double value)
    {
        var c = SignalProtocol.Parse(line);
        Assert.Equal(kind, c.Kind);
        Assert.Equal(name, c.Name);
        Assert.Equal(value, c.Value, 3);
    }

    [Theory]
    [InlineData("fuss weit")]
    [InlineData("action format-c")]
    [InlineData("rm -rf /")]
    [InlineData("ä down")]
    [InlineData("x 1 2")]
    public void Rejects_bad_lines(string line) => Assert.Equal(ProtocolKind.Invalid, SignalProtocol.Parse(line).Kind);

    [Fact]
    public void Web_pages_cannot_pass_the_greeting()
    {
        Assert.True(SignalProtocol.LooksLikeHttp("POST /down HTTP/1.1"));
        Assert.True(SignalProtocol.LooksLikeHttp("GET / HTTP/1.1"));
        Assert.False(SignalProtocol.IsHello("POST / HTTP/1.1"));
        Assert.True(SignalProtocol.IsHello("mousescan 1"));
        Assert.True(SignalProtocol.IsHello("MouseScan 1 kamera"));
        Assert.False(SignalProtocol.IsHello("mousescan 2"));
    }

    [Fact]
    public void Lost_device_releases_everything_it_held()
    {
        var router = new InputRouter(new ControllerSettings { Bindings = { new InputBinding { Signal = "ext:fuss", Role = InputRole.Switch } } });
        var ext = new ExternalInputs(router);
        var main = new List<bool>();
        ext.Switch += (d, _) => main.Add(d);
        ext.Handle("netz", SignalProtocol.Parse("down"), T.Ms(0));
        ext.Handle("arduino", SignalProtocol.Parse("fuss down"), T.Ms(10));
        Assert.True(router.SwitchDown);
        ext.Handle("arduino", new ProtocolCommand(ProtocolKind.Action, "disconnect"), T.Ms(20));
        ext.Handle("netz", new ProtocolCommand(ProtocolKind.Action, "disconnect"), T.Ms(30));
        Assert.False(router.SwitchDown);
        Assert.Equal(new[] { true, false }, main);
    }

    [Fact]
    public async Task Network_interface_accepts_greeted_clients_and_refuses_http()
    {
        int port = 47000 + Random.Shared.Next(900);
        var got = new List<ProtocolCommand>();
        using var server = new SignalServer(port, (_, c) => { lock (got) got.Add(c); });
        server.Start();

        using (var http = new System.Net.Sockets.TcpClient())
        {
            await http.ConnectAsync("127.0.0.1", port);
            var w = new StreamWriter(http.GetStream()) { AutoFlush = true };
            await w.WriteAsync("POST / HTTP/1.1\r\nHost: x\r\n\r\ndown\n");
            await Task.Delay(200);
        }
        using (var ok = new System.Net.Sockets.TcpClient())
        {
            await ok.ConnectAsync("127.0.0.1", port);
            var s = ok.GetStream();
            var w = new StreamWriter(s) { AutoFlush = true, NewLine = "\n" };
            var rd = new StreamReader(s);
            await w.WriteLineAsync("mousescan 1 test");
            Assert.Equal("ok mousescan 1", await rd.ReadLineAsync());
            await w.WriteLineAsync("fuss down");
            await w.WriteLineAsync("quatsch quatsch quatsch");
            Assert.StartsWith("fehler", await rd.ReadLineAsync());
        }
        await Task.Delay(200);
        lock (got)
        {
            Assert.DoesNotContain(got, c => c.Kind == ProtocolKind.Switch);           // die Webseite kam nicht durch
            Assert.Contains(got, c => c.Kind == ProtocolKind.Signal && c.Name == "ext:fuss");
            Assert.Contains(got, c => c.Kind == ProtocolKind.Action && c.Name == "disconnect");
        }
    }
}

public sealed class TwoSwitchScanTests
{
    [Fact]
    public void Next_moves_highlight_one_step_and_keeps_running()
    {
        var s = T.Fast(InteractionStyle.Tap);
        var nav = new ScanNavigator(s);
        var items = Enumerable.Range(0, 5).Select(i => new ScanItem { Label = "F" + i, Execute = () => { } }).ToList();
        nav.Open(items, T.Ms(0), held: false);
        nav.Tick(T.Ms(10));
        int start = nav.Current!.Highlight;
        Assert.True(nav.Advance(T.Ms(20)));
        Assert.Equal(start + 1, nav.Current!.Highlight);
        Assert.True(nav.Advance(T.Ms(25)));
        Assert.Equal(start + 2, nav.Current!.Highlight);
        nav.Tick(T.Ms(25 + 30));
        Assert.Equal(start + 2, nav.Current!.Highlight);   // der neue Schritt dauert wieder einen ganzen Takt
    }

    [Fact]
    public void Next_does_nothing_while_held_or_closed()
    {
        var nav = new ScanNavigator(T.Fast());
        Assert.False(nav.Advance(T.Ms(0)));
        var items = Enumerable.Range(0, 5).Select(i => new ScanItem { Label = "F" + i, Execute = () => { } }).ToList();
        nav.Open(items, T.Ms(0), held: true);
        Assert.False(nav.Advance(T.Ms(10)));
    }
}
