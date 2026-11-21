using System.Globalization;
using System.Text;
using System.Xml.Linq;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.Lsc;
using LiveMaker.Core.Text;

namespace LiveMaker.Core.Verification;

/// <summary>Small, auditable LSC source programs. All source strings are ASCII, hence also exact CP932.</summary>
internal sealed partial class VerificationScripts
{
    public Dictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal);
    public List<string> Screenshots { get; } = [];

    public void Build()
    {
        Main(); Transitions(); Compositing(); Midi(); Ogg(); SaveState(); Effects(); Lpm(); Defaults(); Input(); Host();
        PauseFade(); RepeatSelection(); Focus(); Captions(); Transient(); MissingMovie();
        DbDelete(); NamedCinema(); ParticleModes(); VisualInput(); MapProbes(); CabinetWait(); AudioStress(); Video(); HostFunctions();
        MidiListening(); MidiState();
        var all = new Script(); all.Var("vk_done", 1, "0");
        foreach (var experiment in VerificationCatalog.Experiments.Where(e => e.Automatic)) all.Call(experiment.Id + ".lsb");
        all.Calc("vk_done = 1"); all.Title("DONE - zip the results directory (save.dat and captures).");
        all.Save(0, "COMPLETE " + VerificationCatalog.KitId); all.Wait(5000); all.Add("Terminate"); Put("automatic", all);
        var load = new Script(); load.Add("Jump", ("Page", ":readback"), ("Calc", "GetSaveCaption(24) == \"interop empty-stack return\""));
        load.Add("GameLoad", ("No", "48")); load.Add("Exit", ("Calc", "TRUE"));
        load.Label("readback"); load.Add("GameLoad", ("No", "24")); load.Add("Exit", ("Calc", "TRUE")); Put("interop-load", load);
        foreach (var id in VerificationCatalog.Experiments.Select(e => e.Id).Append("automatic"))
        {
            var entry = new Script(); entry.Call(id + ".lsb"); entry.Wait(1200); entry.Add("Terminate"); Put("entry-" + id, entry);
        }
    }

    private void Put(string name, Script source)
    {
        var xml = new XDocument(new XElement("Page", new XElement("Version", "200"), new XElement("ParamType", "1"), new XElement("Command", source.Commands))).ToString();
        if (xml.Any(c => c > 127)) throw new InvalidDataException("Verification LSC must be ASCII for exact native CP932 output.");
        var script = LscReader.Read(Encoding.UTF8.GetBytes(xml));
        foreach (var type in NativeComponentProperties.Commands)
            if (script.ComponentProperties(type).Except(NativeComponentProperties.ObservedForCommand(type)).Any())
                throw new InvalidDataException($"Synthetic {name}: {type} contains a property outside observed editor rows.");
        // Symbolic labels are a source convenience; native Jump/Call use a compiled command index.
        foreach (var command in script.Commands)
            if (command.Arguments.GetValueOrDefault("Page") is LabelReference reference && reference.Page.Text.StartsWith(':'))
            {
                var label = reference.Page.Text[1..];
                var pc = script.Commands.FindIndex(c => c.Type == CommandType.Label && c.Get<LsbString>("Name").Text == label);
                if (pc < 0) throw new InvalidDataException("Missing verification label " + label);
                command.Arguments["Page"] = new LabelReference(LsbString.FromText(name + ".lsb", LmEncoding.Cp932), (uint)pc);
            }
        Files.Add(name + ".lsc", Encoding.ASCII.GetBytes(xml));
        var bytes = script.Write(LsbFileFormat.Legacy);
        if (!bytes.AsSpan().SequenceEqual(LsbScript.Read(bytes, LmEncoding.Cp932).Write())) throw new InvalidDataException("LSB roundtrip failed.");
        Files.Add(name + ".lsb", bytes);
    }

    private void Main()
    {
        var s = new Script(); s.Var("vk_choice", 1, "-1"); s.Label("menu"); s.Calc("vk_choice = -1");
        s.Stage("LiveMaker verification kit v1 - choose an experiment");
        s.Object("Menu", "menu", ("PR_PARENT", "\"\""), ("PR_LEFT", "20"), ("PR_TOP", "55"),
            ("PR_FONTHEIGHT", "20"), ("PR_ROWCOUNT", "20"), ("PR_FONTCOLOR", "$FFFFFF"), ("PR_TEXT", Q("Run automatic suite\r\n" + string.Join("\r\n", VerificationCatalog.Experiments.Select(e => e.Title)) + "\r\nQuit")),
            ("PR_FONTHOVERCOLOR", "$00FFFF"), ("PR_HOVERCOLOR", "$804020"), ("PR_ONSELECT", Q("select.lsb")));
        s.Add("Wait", ("Calc", "vk_choice < 0"), ("Time", "0"), ("StopEvent", "FALSE")); s.Delete("menu");
        s.Add("Call", ("Page", "automatic.lsb"), ("Calc", "vk_choice == 0"));
        for (var i = 0; i < VerificationCatalog.Experiments.Count; i++)
            s.Add("Call", ("Page", VerificationCatalog.Experiments[i].Id + ".lsb"), ("Calc", "vk_choice == " + N(i + 1)));
        s.Add("Jump", ("Page", ":menu"), ("Calc", "vk_choice != " + N(VerificationCatalog.Experiments.Count + 1))); s.Add("Terminate"); Put("main", s);
        var select = new Script(); select.Calc("vk_choice = StrToIntDef(@ParamStr[1], -1)"); select.Add("Exit", ("Calc", "TRUE")); Put("select", select);
    }

    private void Transitions()
    {
        var s = new Script(); s.Stage("TRANSITIONS - external capture records blended frames"); s.Var("vk_transitions_count", 1, "0");
        var cases = new List<(int Wipe, bool Diff, bool Reverse)>
        { (20, false, false), (20, true, false), (20, false, true), (20, true, true), (12, false, false), (12, true, false) };
        cases.AddRange(new[] { 2, 3, 4, 5, 8, 11, 15, 16, 17, 22, 24, 28, 36, 38 }.Select(w => (w, false, false)));
        for (int i = 0; i < cases.Count; i++)
        {
            var (wipe, diff, reverse) = cases[i];
            s.Delete("old"); s.Delete("new"); s.Title($"TRANSITION {i:D2} / wipe={wipe} diff={diff} reverse={reverse}");
            s.Object("ImgNew", "old", ("PR_SOURCE", Q("old.gal")), ("PR_PARENT", "\"\""), ("PR_TOP", "60")); s.Wait(100);
            Capture(s, $"transition-{i:D2}-before");
            s.Object("ImgNew", "new", ("PR_SOURCE", Q("new.gal")), ("PR_PARENT", "BACKSURFACE"), ("PR_TOP", "60"));
            s.Add("Flip", ("Wipe", N(wipe)), ("Time", "1200"), ("Reverse", reverse ? "TRUE" : "FALSE"), ("Act", "FL_OUT"),
                ("Targets", new XElement("Item", Q("old"))), ("Delete", "TRUE"),
                ("Param", new[] { new XElement("Item", wipe is 12 or 20 ? "0" : "16"), new XElement("Item", wipe is 12 or 20 ? "0" : "1") }),
                ("Source", Q("")), ("StopEvent", "TRUE"), ("DifferenceOnly", diff ? "TRUE" : "FALSE"));
            s.Wait(100); Capture(s, $"transition-{i:D2}-after"); s.Calc("vk_transitions_count = vk_transitions_count + 1");
        }
        s.Delete("old"); s.Delete("new"); Finish(s, "transitions", 10); Put("transitions", s);
    }

    private void Compositing()
    {
        var s = new Script(); s.Stage("COMPOSITING - alpha / brightness / rotation"); s.Var("vk_compositing_values", 4, Q(""));
        int[] alphas = [255, 256, 257, 383, 510, 511];
        for (var i = 0; i < alphas.Length; i++)
        {
            var name = "alpha" + N(i); s.Box("under" + N(i), 12 + i * 100, 75, 90, 80, "$406080");
            s.Object("ImgNew", name, ("PR_PARENT", Q("stage")), ("PR_SOURCE", Q("color.gal")), ("PR_LEFT", N(12 + i * 100)), ("PR_TOP", "75"), ("PR_ALPHA", N(alphas[i])));
            s.Calc("vk_compositing_values = vk_compositing_values ++ IntToStr(GetProp(" + Q(name) + ", PR_ALPHA)) ++ \",\"");
        }
        int[] brightness = [-255, -1, 0, 128, 255, 256];
        for (var i = 0; i < brightness.Length; i++)
        {
            var name = "bright" + N(i); s.Object("ImgNew", name, ("PR_PARENT", Q("stage")), ("PR_SOURCE", Q("color.gal")),
                ("PR_LEFT", N(12 + i * 100)), ("PR_TOP", "180"), ("PR_BRIGHTNESS", N(brightness[i])));
            s.Calc("vk_compositing_values = vk_compositing_values ++ IntToStr(GetProp(" + Q(name) + ", PR_BRIGHTNESS)) ++ \",\"");
        }
        for (var i = 0; i < 4; i++) s.Object("ImgNew", "rotate" + N(i), ("PR_PARENT", Q("stage")), ("PR_SOURCE", Q("grid.gal")),
            ("PR_LEFT", N(80 + i * 145)), ("PR_TOP", "360"), ("PR_OFFSETX", "32"), ("PR_OFFSETY", "32"), ("PR_ANGLE", N(i * 13)), ("PR_ZOOMX", "320"), ("PR_ZOOMY", "320"));
        s.Wait(100); Capture(s, "compositing"); Finish(s, "compositing", 11); Put("compositing", s);
    }

    private void Midi()
    {
        var s = new Script(); s.Stage("MIDI: 6s file, CC111 at 2s/4s; sample for 16s");
        s.Sound("probe", "markers.mid", true); Samples(s, "midi", "probe", 160, 100);
        s.Delete("probe"); Finish(s, "midi", 12); Put("midi", s);
    }

    private void Ogg()
    {
        var s = new Script(); s.Stage("OGG: loop tags and final 2048 sample frames");
        foreach (var repeat in new[] { false, true })
        {
            s.Sound("probe", "tail.ogg", repeat);
            s.Set("probe", "PR_INDEX", "Max(0, GetProp(\"probe\", PR_COUNT) - 400)");
            Samples(s, repeat ? "ogg_loop" : "ogg_tail", "probe", 40, 50); s.Delete("probe");
        }
        Finish(s, "ogg", 13); Put("ogg", s);
    }

    private static void Samples(Script s, string id, string sound, int count, int interval)
    {
        s.Var("vk_" + id + "_count", 1, $"GetProp({Q(sound)}, PR_COUNT)");
        s.Var("vk_" + id + "_index", 1, "0"); s.Calc($"SetArray(vk_{id}_index, {count})");
        s.Var("vk_" + id + "_playing", 1, "0"); s.Calc($"SetArray(vk_{id}_playing, {count})");
        s.Var("vk_" + id + "_elapsed", 1, "0"); s.Calc($"SetArray(vk_{id}_elapsed, {count})");
        s.Var("sample_clock", 1, "0"); s.Calc("sample_clock = @TickCount");
        // Unrolled sampling avoids conflating array/counter loop semantics with media observations.
        for (var i = 0; i < count; i++)
        {
            s.Calc($"vk_{id}_index[{i}] = GetProp({Q(sound)}, PR_INDEX)");
            s.Calc($"vk_{id}_elapsed[{i}] = @TickCount - sample_clock");
            s.Calc($"vk_{id}_playing[{i}] = Int(GetProp({Q(sound)}, PR_PLAYING))");
            s.Add("Wait", ("Calc", "TRUE"), ("Time", $"Max(1, {(i + 1) * interval} - (@TickCount - sample_clock))"), ("StopEvent", "FALSE"));
        }
    }

    private void SaveState()
    {
        var s = new Script(); s.Stage("SAVE: nested calls / PushVar / DB / audio / timer");
        s.Var("vk_save_ticks", 1, "0"); s.Var("vk_save_value", 1, "41"); s.Var("vk_save_loaded", 1, "0");
        s.Calc("DBDeleteTable(\"vk_table\")"); s.Calc("DBCreateTable(\"vk_table\", FALSE)"); s.Calc("DBSetActive(\"vk_table\")");
        s.Calc("DBAddField(\"value\", 1, 0)"); s.Calc("DBInsert(1, TRUE, \"\")"); s.Calc("DBSetInt(\"value\", 73)");
        s.Object("Timer", "save_timer", ("PR_DELAY", "100"), ("PR_ONNOTIFY", Q("tick.lsb")), ("PR_PAUSED", "FALSE"));
        s.Sound("save_audio", "markers.mid", true); s.Call("nested1.lsb"); s.Delete("save_timer"); s.Delete("save_audio");
        s.Add("Exit", ("Calc", "TRUE")); Put("save-state", s);
        var tick = new Script(); tick.Calc("vk_save_ticks = vk_save_ticks + 1"); tick.Add("Exit", ("Calc", "TRUE")); Put("tick", tick);
        var one = new Script(); one.Var("vk_save_local", 1, "101", 2); one.Call("nested2.lsb"); one.Add("Exit", ("Calc", "TRUE")); Put("nested1", one);
        var two = new Script(); two.Var("vk_save_local", 1, "202", 2);
        // Freeze a real, nonzero device cursor. Both generations now sample the same bookmark;
        // Timer and the ordinary nonempty-stack control continue to run.
        two.Wait(350); two.Set("save_audio", "PR_PAUSED", "TRUE");
        two.Save(48, "interop empty-stack seed", "after-load-empty.lsb"); two.Wait(1200);
        two.Set("save_audio", "PR_PAUSED", "FALSE");
        two.Calc("PushVar(\"vk_save_value\")"); two.Calc("vk_save_value = 99"); two.Wait(300);
        two.Var("vk_save_state_done", 1, "1"); two.Save(14, "save-state", "after-load.lsb"); two.Wait(1200); two.Calc("PopVar()"); two.Add("Exit", ("Calc", "TRUE")); Put("nested2", two);
        AfterLoad(false); AfterLoad(true);
    }

    private void AfterLoad(bool emptyStack)
    {
        var after = new Script();
        if (emptyStack) { after.Label("measure"); after.Var("interop_remeasure", 1, "0"); }
        after.Calc("vk_save_loaded = 1");
        if (emptyStack) { after.Calc("PushVar(\"vk_save_value\")"); after.Calc("vk_save_value = 99"); }
        after.Var("vk_interop_before_pop", 1, "vk_save_value");
        after.Calc("PopVar()"); after.Var("vk_interop_after_pop", 1, "vk_save_value");
        if (!emptyStack) after.Calc("PushVar(\"vk_save_value\")");
        after.Var("vk_interop_local_visible", 1, "Int(VarExists(\"vk_save_local\"))"); after.Calc("DBSetActive(\"vk_table\")"); after.Var("vk_interop_db", 1, "DBGetInt(\"value\")");
        after.Var("vk_interop_audio", 1, "GetProp(\"save_audio\", PR_INDEX)"); after.Var("vk_interop_ticks_before", 1, "vk_save_ticks"); after.Wait(300);
        after.Var("vk_interop_ticks_after", 1, "vk_save_ticks");
        if (emptyStack)
        {
            // A GameLoad callback is a real Call. Return to the suspended measuring frame
            // before repeating its observations, rather than saving inside a recursive callback.
            var mark = new Script(); mark.Calc("interop_remeasure = 1"); mark.Add("Exit", ("Calc", "TRUE")); Put("interop-return", mark);
            after.Save(24, "interop empty-stack return", "interop-return.lsb");
            after.Add("Jump", ("Page", ":measure"), ("Calc", "interop_remeasure != 0"));
        }
        else after.Save(24, "interop-load observed");
        after.Wait(1200); after.Add("Terminate"); Put(emptyStack ? "after-load-empty" : "after-load", after);
    }

    private void Effects()
    {
        var s = new Script(); s.Stage("EFFECTS: particle / fire / motion trails");
        s.Object("ParticleNew", "particles", ("PR_PARENT", Q("stage")), ("PR_SOURCE", Q("dot.gal")), ("PR_LEFT", "130"), ("PR_TOP", "200"),
            ("PR_WIDTH", "200"), ("PR_HEIGHT", "250"), ("PR_DELAY", "20"), ("PR_PARTMOTION", "1"), ("PR_PARAM", "1.5"), ("PR_PARAM2", "2.0"),
            ("PR_APPEARX", "Random(200)"), ("PR_APPEARY", "0"));
        s.Object("FireNew", "fire", ("PR_PARENT", Q("stage")), ("PR_LEFT", "360"), ("PR_TOP", "100"),
            ("PR_ORIGWIDTH", "96"), ("PR_ORIGHEIGHT", "128"), ("PR_ZOOMX", "384"), ("PR_ZOOMY", "384"), ("PR_POWER", "80"));
        s.Object("ImgNew", "trail", ("PR_PARENT", Q("stage")), ("PR_SOURCE", Q("dot.gal")), ("PR_LEFT", "30"), ("PR_TOP", "400"), ("PR_BLURSPAN", "8"), ("PR_BLURDELAY", "40"));
        s.Add("PropMotion", ("Name", Q("motion")), ("ObjName", Q("trail")), ("ObjProp", "PR_LEFT"), ("Value", "570"), ("Time", "1200"), ("MoveType", "0"), ("Paused", "FALSE"));
        s.Wait(250); Capture(s, "effects-0250"); s.Wait(250); Capture(s, "effects-0500"); s.Wait(500); Capture(s, "effects-1000");
        s.Delete("motion"); Finish(s, "effects", 15); Put("effects", s);
    }

    private void Lpm()
    {
        var s = new Script(); s.Stage("LPM: magenta BGFile; normal-only button state fallbacks");
        s.Object("PrevMenuNew", "preview", ("PR_PARENT", Q("stage")), ("PR_SOURCE", Q("probe.lpm")), ("PR_TOP", "70"));
        s.Wait(100); Capture(s, "lpm-normal"); s.Calc("SetSelected(\"preview\", \"probe\", TRUE)"); s.Wait(100); Capture(s, "lpm-selected");
        s.Calc("SetEnabled(\"preview\", \"probe\", FALSE)"); s.Wait(100); Capture(s, "lpm-disabled"); Finish(s, "lpm", 16); Put("lpm", s);
    }

    private void Defaults()
    {
        var s = new Script(); s.Stage("DEFAULTS: omitted properties, one component at a time");
        string[] kinds = ["BoxNew", "ImgNew", "MesNew", "Timer", "Movie", "Cinema", "Caption", "Menu", "Button", "ParticleNew", "FireNew", "Sound", "EditNew", "MemoNew", "MapImgNew", "WaveNew", "TileNew", "SliderNew", "ScrollbarNew", "GaugeNew", "CGCaption", "PrevMenuNew"];
        string[] properties = ["PR_ALPHA", "PR_BRIGHTNESS", "PR_VISIBLE", "PR_PAUSED", "PR_WIDTH", "PR_HEIGHT", "PR_DELAY", "PR_REPEAT", "PR_VOLUME", "PR_COUNT", "PR_INDEX", "PR_FONTHEIGHT", "PR_IGNOREMOUSE", "PR_CAPTUREMASK", "PR_PRIORITY", "PR_ZOOMX", "PR_ZOOMY", "PR_REWINDONLOAD"];
        foreach (var kind in kinds)
        {
            var variable = "vk_defaults_" + kind; s.Object(kind, "default_probe"); s.Var(variable, 4, Q(""));
            foreach (var property in properties) s.Calc(variable + " = " + variable + " ++ IntToStr(Int(GetProp(\"default_probe\", " + property + "))) ++ \",\"");
            s.Delete("default_probe");
        }
        Finish(s, "defaults", 17); Put("defaults", s);
    }

    private void Input()
    {
        var s = new Script(); s.Stage("INPUT: drag A out/back; click both sides of B; then Finish");
        s.Var("vk_input_events", 4, Q("")); s.Var("vk_input_done", 1, "0"); s.Var("vk_input_ordinal", 1, "0"); s.Var("input_clock", 1, "@TickCount");
        s.Box("parent", 50, 100, 250, 100, "$303030");
        s.Object("Button", "A", ("PR_PARENT", Q("parent")), ("PR_SOURCE", Q("button.gal")), ("PR_LEFT", "20"), ("PR_TOP", "20"));
        s.Object("Button", "B", ("PR_PARENT", Q("parent")), ("PR_SOURCE", Q("button.gal")), ("PR_LEFT", "180"), ("PR_TOP", "20"));
        foreach (var name in new[] { "A", "B", "parent" })
            foreach (var eventName in new[] { "PR_ONMOUSEIN", "PR_ONMOUSEOUT", "PR_ONLBTNDOWN", "PR_ONLBTNUP", "PR_ONNOTIFY", "PR_ONHOLD", "PR_ONRELEASE" })
            {
                s.Set(name, eventName, Q(eventName + ".lsb"));
                if (Files.ContainsKey(eventName + ".lsb")) continue;
                var handler = new Script(); handler.Calc("vk_input_ordinal = vk_input_ordinal + 1");
                handler.Calc("vk_input_events = vk_input_events ++ IntToStr(vk_input_ordinal) ++ \":\" ++ IntToStr(@TickCount - input_clock) ++ \":\" ++ @Sender ++ \":" + eventName + ":\" ++ ArrayToString(@ParamStr) ++ \"\\n\"");
                handler.Set("input-status", "PR_TEXT", "\"Event #\" ++ IntToStr(vk_input_ordinal) ++ \" : \" ++ @Sender ++ \" " + eventName + "\"");
                handler.Add("Exit", ("Calc", "TRUE")); Put(eventName, handler);
            }
        s.Object("Button", "finish", ("PR_PARENT", Q("stage")), ("PR_SOURCE", Q("button.gal")), ("PR_LEFT", "450"), ("PR_TOP", "380"), ("PR_ONNOTIFY", Q("input-finish.lsb")));
        s.Box("parent-edge", 300, 95, 2, 115, "$00FFFF");
        s.Caption("instructions", "Parent ends at yellow line x=300. B straddles this edge.\r\nClick visible B at (270,140), then outside at (320,140).\r\nA=(80,140). Event counter below confirms received input.", 225);
        s.Caption("input-status", "Event #0 : waiting for mouse input", 325);
        s.Add("Wait", ("Calc", "vk_input_done == 0"), ("Time", "0"), ("StopEvent", "FALSE")); Capture(s, "input-final", automatic: false); Finish(s, "input", 18); Put("input", s);
        var finish = new Script(); finish.Calc("vk_input_done = 1"); finish.Add("Exit", ("Calc", "TRUE")); Put("input-finish", finish);
    }

    private void Host()
    {
        var s = new Script(); s.Stage("HOST: Chinese IME, DPI/fullscreen, cursor and audio; Finish below");
        s.Var("vk_host_done", 1, "0"); s.Var("vk_host_cursor_clicks", 1, "0"); s.Var("vk_host_fades", 1, "0");
        s.Object("EditNew", "edit", ("PR_PARENT", Q("stage")), ("PR_LEFT", "50"), ("PR_TOP", "130"), ("PR_WIDTH", "500"), ("PR_HEIGHT", "48"),
            ("PR_FONTHEIGHT", "28"), ("PR_TEXT", Q("Type Chinese here")), ("PR_FONTCOLOR", "$FFFFFF"));
        s.Object("Button", "cursor", ("PR_PARENT", Q("stage")), ("PR_SOURCE", Q("button.gal")), ("PR_LEFT", "70"), ("PR_TOP", "240"), ("PR_CURSOR", Q("probe.cur")),
            ("PR_ONMOUSEIN", Q("host-cursor-in.lsb")), ("PR_ONMOUSEOUT", Q("host-cursor-out.lsb")), ("PR_ONNOTIFY", Q("host-cursor-click.lsb")));
        s.Object("Button", "fade", ("PR_PARENT", Q("stage")), ("PR_SOURCE", Q("button.gal")), ("PR_LEFT", "300"), ("PR_TOP", "240"), ("PR_ONNOTIFY", Q("host-fade.lsb")));
        s.Caption("host-help", "Cursor: hover/click left button. Fade: hear volume out/in.\r\nF11 or Alt+Enter: fullscreen. Ctrl +/-: scale.", 305);
        s.Caption("host-status", "Ready. Both buttons show hover/press feedback.", 355);
        s.Object("Button", "host_finish", ("PR_PARENT", Q("stage")), ("PR_SOURCE", Q("button.gal")), ("PR_LEFT", "450"), ("PR_TOP", "410"), ("PR_ONNOTIFY", Q("host-finish.lsb")));
        s.Sound("host_audio", "markers.mid", true); s.Add("Wait", ("Calc", "vk_host_done == 0"), ("Time", "300000"), ("StopEvent", "FALSE")); s.Delete("host_audio"); Finish(s, "host", 19); Put("host", s);
        foreach (string phase in new[] { "in", "out", "click" })
        {
            var cursor = new Script();
            if (phase == "click") cursor.Calc("vk_host_cursor_clicks = vk_host_cursor_clicks + 1");
            cursor.Set("host-status", "PR_TEXT", Q("Cursor " + phase + "; clicks=") + " ++ IntToStr(vk_host_cursor_clicks)");
            cursor.Add("Exit", ("Calc", "TRUE")); Put("host-cursor-" + phase, cursor);
        }
        var finish = new Script(); finish.Calc("vk_host_done = 1"); finish.Set("host-status", "PR_TEXT", Q("Finished - saving observations")); finish.Add("Exit", ("Calc", "TRUE")); Put("host-finish", finish);
        var fade = new Script();
        fade.Calc("vk_host_fades = vk_host_fades + 1");
        foreach (int volume in new[] { 0, 500 })
        {
            fade.Set("host-status", "PR_TEXT", Q(volume == 0 ? "Fade OUT: volume 500 -> 0" : "Fade IN: volume 0 -> 500"));
            fade.Add("PropMotion", ("Name", Q("volume_motion")), ("ObjName", Q("host_audio")), ("ObjProp", "PR_VOLUME"),
                ("Value", N(volume)), ("Time", "1000"), ("MoveType", "0"), ("Paused", "FALSE")); fade.Wait(1100);
        }
        fade.Set("host-status", "PR_TEXT", "\"Fade complete #\" ++ IntToStr(vk_host_fades) ++ \"; volume=500\"");
        fade.Add("Exit", ("Calc", "TRUE")); Put("host-fade", fade);
    }

    private void PauseFade()
    {
        var s = new Script(); s.Stage("PAUSED FADE: fade at 500ms; pause 600ms; resume 2600ms");
        s.Sound("fade_probe", "tone.wav", false); s.Var("fade_clock", 1, "@TickCount");
        foreach (var field in new[] { "elapsed", "index", "playing", "exists" })
        { s.Var("vk_pausefade_" + field, 1, "0"); s.Calc("SetArray(vk_pausefade_" + field + ", 36)"); }
        for (int i = 0; i < 36; i++)
        {
            if (i == 5) s.Add("MovieStop", ("Target", Q("fade_probe")), ("Time", "1000"), ("Wait", "FALSE"), ("StopEvent", "FALSE"));
            if (i == 6) s.Set("fade_probe", "PR_PAUSED", "TRUE");
            if (i == 26) s.Set("fade_probe", "PR_PAUSED", "FALSE");
            s.Calc($"vk_pausefade_elapsed[{i}] = @TickCount - fade_clock");
            s.Calc($"vk_pausefade_index[{i}] = GetProp(\"fade_probe\", PR_INDEX)");
            s.Calc($"vk_pausefade_playing[{i}] = Int(GetProp(\"fade_probe\", PR_PLAYING))");
            s.Calc($"vk_pausefade_exists[{i}] = Int(Exists(\"fade_probe\"))");
            s.Add("Wait", ("Calc", "TRUE"), ("Time", $"Max(1, {(i + 1) * 100} - (@TickCount - fade_clock))"), ("StopEvent", "FALSE"));
        }
        s.Delete("fade_probe"); Finish(s, "pause-fade", 25); Put("pause-fade", s);
    }

    private void RepeatSelection()
    {
        var s = new Script(); s.Stage("REPEAT: click A, B, A, B rapidly during confirmation; then Finish");
        s.Var("repeat_clock", 1, "@TickCount"); s.Var("vk_repeat_events", 4, Q("")); s.Var("vk_repeat_done", 1, "0");
        s.Object("PrevMenuNew", "repeat_menu", ("PR_PARENT", Q("stage")), ("PR_SOURCE", Q("repeat.lpm")), ("PR_TOP", "70"),
            ("PR_ONSELECT", Q("repeat-select.lsb")), ("PR_ONPLAYEND", Q("repeat-end.lsb")));
        foreach (var (label, x) in new[] { ("A", 108), ("B", 298) })
            s.Object("Caption", "repeat-label-" + label, ("PR_PARENT", Q("stage")), ("PR_LEFT", N(x)), ("PR_TOP", "145"), ("PR_TEXT", Q(label)), ("PR_IGNOREMOUSE", "TRUE"));
        // This event is a runtime property, but not an editor PrevMenuNew constructor slot.
        s.Set("repeat_menu", "PR_ONLBTNDOWN", Q("repeat-down.lsb"));
        s.Caption("repeat-help", "A=(80,150), B=(270,150).\r\nTarget repeats at +100/+200/+500ms.\r\nFinish below.", 275);
        s.Caption("repeat-status", "Waiting for A / B confirmation", 335);
        s.Object("Button", "repeat_finish", ("PR_PARENT", Q("stage")), ("PR_SOURCE", Q("button.gal")), ("PR_LEFT", "450"), ("PR_TOP", "380"), ("PR_ONNOTIFY", Q("repeat-finish.lsb")));
        s.Add("Wait", ("Calc", "vk_repeat_done == 0"), ("Time", "0"), ("StopEvent", "FALSE"));
        Finish(s, "repeat-selection", 26); Put("repeat-selection", s);
        foreach (var phase in new[] { "down", "select", "end" })
        {
            var handler = new Script();
            void Log(string kind) => handler.Calc("vk_repeat_events = vk_repeat_events ++ IntToStr(@TickCount - repeat_clock) ++ \":" + kind + ":\" ++ IntToStr(@StackCount) ++ \":\" ++ ArrayToString(@ParamStr) ++ \"\\n\"");
            Log(phase + "-begin");
            handler.Set("repeat-status", "PR_TEXT", Q("Last event: " + phase + " : ") + " ++ ArrayToString(@ParamStr)");
            if (phase == "select") { handler.Wait(700); Log("select-return"); }
            handler.Add("Exit", ("Calc", "TRUE")); Put("repeat-" + phase, handler);
        }
        var finish = new Script(); finish.Calc("vk_repeat_done = 1"); finish.Add("Exit", ("Calc", "TRUE")); Put("repeat-finish", finish);
    }

    private void Focus()
    {
        var s = new Script(); s.Stage("REL-M2: after 3s Alt+Tab away for 5s; return, then Finish");
        s.Var("focus_clock", 1, "@TickCount"); s.Var("vk_focus_events", 4, Q("")); s.Var("vk_focus_ticks", 1, "0"); s.Var("vk_focus_done", 1, "0");
        s.Object("MesNew", "focus_text", ("PR_PARENT", Q("stage")), ("PR_LEFT", "20"), ("PR_TOP", "90"), ("PR_WIDTH", "590"), ("PR_HEIGHT", "180"));
        s.Add("TextIns", ("Target", Q("focus_text")), ("Text", "<FONT NAME=Arial SIZE=24>Watch the text, moving square and MIDI while changing focus. " + new string('.', 240) + "</FONT>"), ("Hist", "FALSE"), ("Wait", "FALSE"), ("StopEvent", "FALSE"));
        s.Box("focus_marker", 30, 290, 30, 30, "$00FFFF");
        s.Add("PropMotion", ("Name", Q("focus_motion")), ("ObjName", Q("focus_marker")), ("ObjProp", "PR_LEFT"), ("Value", "570"), ("Time", "20000"), ("MoveType", "0"), ("Paused", "FALSE"));
        s.Sound("focus_audio", "markers.mid", true);
        s.Object("Timer", "focus_timer", ("PR_DELAY", "100"), ("PR_ONNOTIFY", Q("focus-tick.lsb")), ("PR_PAUSED", "FALSE"));
        s.Object("Button", "focus_finish", ("PR_PARENT", Q("stage")), ("PR_SOURCE", Q("button.gal")), ("PR_LEFT", "450"), ("PR_TOP", "380"), ("PR_ONNOTIFY", Q("focus-finish.lsb")));
        s.Caption("focus-status", "Ticks=0; yellow square and MIDI are advancing", 335);
        s.Add("Wait", ("Calc", "vk_focus_done == 0"), ("Time", "0"), ("StopEvent", "FALSE"));
        s.Delete("focus_timer"); s.Delete("focus_audio"); s.Delete("focus_motion"); Finish(s, "focus", 27); Put("focus", s);
        var tick = new Script(); tick.Calc("vk_focus_ticks = vk_focus_ticks + 1");
        tick.Set("focus-status", "PR_TEXT", "\"Ticks=\" ++ IntToStr(vk_focus_ticks) ++ \"  x=\" ++ IntToStr(GetProp(\"focus_marker\",PR_LEFT)) ++ \"  audio=\" ++ IntToStr(GetProp(\"focus_audio\",PR_INDEX))");
        tick.Calc("vk_focus_events = vk_focus_events ++ IntToStr(@TickCount - focus_clock) ++ \",\" ++ IntToStr(GetProp(\"focus_audio\", PR_INDEX)) ++ \",\" ++ IntToStr(Length(GetProp(\"focus_text\", PR_TEXT))) ++ \",\" ++ IntToStr(GetProp(\"focus_marker\", PR_LEFT)) ++ \"\\n\"");
        tick.Add("If", ("Calc", "vk_focus_ticks % 10 == 0")); tick.Save(27, "focus checkpoint"); tick.Commands[^1].SetAttributeValue("Indent", 1);
        tick.Add("Exit", ("Calc", "TRUE")); Put("focus-tick", tick);
        var finish = new Script(); finish.Calc("vk_focus_done = 1"); finish.Set("focus-status", "PR_TEXT", Q("Finish received - saving; window will close shortly")); finish.Add("Exit", ("Calc", "TRUE")); Put("focus-finish", finish);
    }

    private void Captions()
    {
        var s = new Script(); s.Stage("FIX-VIS: left / center / right; red lines mark 26px cells");
        for (int i = 0; i < 3; i++)
        {
            string name = "caption" + N(i), cg = "cgcaption" + N(i); int x = 30 + i * 200;
            s.Object("Caption", name, ("PR_PARENT", Q("stage")), ("PR_LEFT", N(x)), ("PR_TOP", "70"), ("PR_FONTNAME", Q("Arial")),
                ("PR_FONTHEIGHT", "24"), ("PR_FONTCOLOR", "$FFFFFF"), ("PR_HALIGN", N(i)), ("PR_TEXT", Q("AB A?\r\nB\r\n")));
            for (int row = 0; row < 4; row++) s.Box("guide" + N(i) + "_" + N(row), x, 190 + row * 26, 90, 1, "$0000FF");
            s.Object("CGCaption", cg, ("PR_PARENT", Q("stage")), ("PR_SOURCE", Q("atlas.gal")), ("PR_MAPTEXT", Q("ABA0123")),
                ("PR_GLYPHWIDTH", "12"), ("PR_GLYPHHEIGHT", "26"), ("PR_LEFT", N(x)), ("PR_TOP", "190"), ("PR_HALIGN", N(i)), ("PR_TEXT", Q("AB A?\r\nB\r\n")));
            s.Object("CGCaption", "triple" + N(i), ("PR_PARENT", Q("stage")), ("PR_SOURCE", Q("atlas.gal")), ("PR_MAPTEXT", Q("ABA0123")),
                ("PR_GLYPHWIDTH", "12"), ("PR_GLYPHHEIGHT", "26"), ("PR_LEFT", N(x)), ("PR_TOP", "310"), ("PR_TEXT", Q("AAA")));
            foreach (var target in new[] { name, cg })
                foreach (var prop in new[] { "WIDTH", "HEIGHT", "ORIGWIDTH", "ORIGHEIGHT" }) s.Var("vk_" + target + "_" + prop, 1, "GetProp(" + Q(target) + ", PR_" + prop + ")");
        }
        s.Wait(100); Capture(s, "captions-layout"); s.Stage("FIX-VIS-01: anonymous zoom X/Y from 1 to 256, 400ms");
        s.Var("vk_vis_page", 4, Q("")); s.Calc("vk_vis_page = 1 + 0 / 2");
        s.Caption("page", "", 390); s.Set("page", "PR_TEXT", "vk_vis_page ++ \"/2\"");
        for (int i = 0; i < 3; i++)
        {
            string name = "thumb" + N(i);
            s.Object("ImgNew", name, ("PR_PARENT", Q("stage")), ("PR_SOURCE", Q("grid.gal")), ("PR_LEFT", N(70 + i * 200)), ("PR_TOP", "180"), ("PR_ZOOMX", "1"), ("PR_ZOOMY", "1"));
            foreach (var axis in new[] { "X", "Y" }) s.Add("PropMotion", ("ObjName", Q(name)), ("ObjProp", "PR_ZOOM" + axis), ("Value", "256"), ("Time", "400"), ("MoveType", "0"), ("Paused", "FALSE"));
        }
        s.Wait(200); Capture(s, "thumbnails-middle"); s.Wait(250); Capture(s, "thumbnails-page1");
        for (int i = 0; i < 3; i++) foreach (var axis in new[] { "X", "Y" }) s.Var("vk_thumb" + N(i) + "_zoom" + axis, 1, "GetProp(" + Q("thumb" + N(i)) + ", PR_ZOOM" + axis + ")");
        s.Var("vk_vis_first_page", 4, "vk_vis_page"); s.Calc("vk_vis_page = 1 + 2 / 2"); s.Set("page", "PR_TEXT", "vk_vis_page ++ \"/2\"");
        s.Wait(32); Capture(s, "thumbnails-page2"); Finish(s, "captions", 28); Put("captions", s);
    }

    private void Transient()
    {
        var s = new Script(); s.Stage("FIX-SAVE: preparing a transient background (slot29)");
        s.Object("ImgNew", "transient_source", ("PR_PARENT", Q("stage")), ("PR_SOURCE", Q("old.gal")), ("PR_TOP", "60")); s.Wait(32);
        s.Var("vk_transient_capture", 1, "Int(SaveScreen(\"mem:__workscr.gal\", 0, 0, FALSE, 0))");
        s.Stage("Saved menu - temporary background reference"); s.Box("underlay", 0, 60, 640, 400, "$804000");
        s.Object("ImgNew", "transient_background", ("PR_PARENT", Q("stage")), ("PR_SOURCE", Q("mem:__workscr.gal")));
        s.Caption("menu_label", "Temporary menu overlay; load callback removes background", 350);
        s.Var("vk_transient_save_done", 1, "1"); s.Save(29, "transient-save", "transient-after.lsb"); s.Wait(1200); s.Add("Exit", ("Calc", "TRUE")); Put("transient-save", s);
        var after = new Script(); after.Var("vk_transient_exists_on_load", 1, "Int(FileExists(\"mem:__workscr.gal\"))");
        after.Wait(16); Capture(after, "transient-load", false); after.Delete("transient_background");
        after.Wait(16); Capture(after, "transient-cleanup", false); after.Stage("STORY RESTORED - transient overlay removed");
        after.Box("story", 60, 100, 520, 300, "$008040"); after.Wait(16); Capture(after, "transient-story", false);
        Finish(after, "transient-load", 30, terminate: true); Put("transient-after", after);
        var load = new Script(); load.Stage("FIX-SAVE: choose cold load or create a NEW menu first"); load.Var("transient_choice", 1, "-1");
        load.Object("Menu", "transient_mode", ("PR_PARENT", Q("stage")), ("PR_LEFT", "30"), ("PR_TOP", "90"),
            ("PR_FONTNAME", Q("Arial")), ("PR_FONTHEIGHT", "24"), ("PR_FONTCOLOR", "$FFFFFF"), ("PR_FONTHOVERCOLOR", "$00FFFF"),
            ("PR_COLOR", "$202020"), ("PR_HOVERCOLOR", "$804020"), ("PR_MARGINX", "12"), ("PR_MARGINY", "12"),
            ("PR_LINESPACE", "16"), ("PR_ROWCOUNT", "2"), ("PR_VISIBLE", "TRUE"),
            ("PR_TEXT", Q("Cold load\r\nWarm load")), ("PR_ONSELECT", Q("transient-choice.lsb")));
        load.Add("Wait", ("Calc", "transient_choice < 0"), ("Time", "0"), ("StopEvent", "FALSE"));
        load.Add("Call", ("Page", "transient-warm.lsb"), ("Calc", "transient_choice == 1")); load.Add("GameLoad", ("No", "29")); load.Add("Exit", ("Calc", "TRUE")); Put("transient-load", load);
        var choice = new Script(); choice.Calc("transient_choice = StrToIntDef(@ParamStr[1], -1)"); choice.Add("Exit", ("Calc", "TRUE")); Put("transient-choice", choice);
        var warm = new Script(); warm.Stage("NEW MENU IMAGE - distinct from saved background"); warm.Box("new_menu", 20, 60, 600, 300, "$FF00FF"); warm.Wait(32);
        warm.Calc("SaveScreen(\"mem:__workscr.gal\", 0, 0, FALSE, 0)"); warm.Add("Exit", ("Calc", "TRUE")); Put("transient-warm", warm);
    }

    private void MissingMovie()
    {
        var s = new Script(); s.Stage("MISSING MOVIE: record any dialog; the next checkpoint is after 5s");
        s.Var("vk_movie_events", 4, Q("")); s.Var("movie_clock", 1, "@TickCount");
        s.Var("vk_movie_before", 1, "1"); s.Save(31, "before missing movie");
        s.Object("Movie", "missing_movie", ("PR_PARENT", Q("stage")), ("PR_SOURCE", Q("missing-probe.avi")), ("PR_LEFT", "60"), ("PR_TOP", "100"), ("PR_ONPLAYEND", Q("movie-missing-end.lsb")));
        s.Var("vk_movie_exists_initial", 1, "Int(Exists(\"missing_movie\"))"); s.Var("vk_movie_playing_initial", 1, "Int(GetProp(\"missing_movie\", PR_PLAYING))");
        s.Var("movie_wait_clock", 1, "@TickCount");
        s.Add("Wait", ("Calc", "GetProp(\"missing_movie\", PR_PLAYING)"), ("Time", "5000"), ("StopEvent", "FALSE"));
        s.Var("vk_movie_wait_ms", 1, "@TickCount - movie_wait_clock"); s.Var("vk_movie_wait_returned", 1, "1");
        s.Add("Wait", ("Calc", "TRUE"), ("Time", "Max(1, 5000 - (@TickCount - movie_clock))"), ("StopEvent", "FALSE"));
        s.Var("vk_movie_elapsed", 1, "@TickCount - movie_clock"); s.Var("vk_movie_exists", 1, "Int(Exists(\"missing_movie\"))");
        foreach (var property in new[] { "PLAYING", "INDEX", "COUNT" }) s.Var("vk_movie_" + property, 1, "Int(GetProp(\"missing_movie\", PR_" + property + "))");
        s.Var("vk_movie_after", 1, "1"); Capture(s, "movie-missing", false); Finish(s, "movie-missing", 31); Put("movie-missing", s);
        var end = new Script(); end.Calc("vk_movie_events = vk_movie_events ++ IntToStr(@TickCount - movie_clock) ++ \":ONPLAYEND\\n\"");
        end.Add("Exit", ("Calc", "TRUE")); Put("movie-missing-end", end);
    }

    private void Capture(Script s, string name, bool automatic = true)
    {
        if (automatic) Screenshots.Add("save:" + name + ".gal");
        var variable = "vk_capture_" + name.Replace('-', '_'); s.Var(variable, 1, "0");
        s.Calc(variable + " = Int(SaveScreen(" + Q("save:" + name + ".gal") + ", 0, 0, FALSE, 0))");
    }
    private static void Finish(Script s, string id, int slot, bool terminate = false)
    { s.Var("vk_" + id.Replace('-', '_') + "_done", 1, "1"); s.Save(slot, id); s.Wait(1200); if (terminate) s.Add("Terminate"); else s.Add("Exit", ("Calc", "TRUE")); }
    private static string N(int number) => number.ToString(CultureInfo.InvariantCulture);
    private static string Q(string text) => "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal).Replace("\r\n", "\\n", StringComparison.Ordinal) + "\"";

    private sealed class Script
    {
        public List<XElement> Commands { get; } = [];
        public void Add(string command, params (string Name, object Value)[] fields) => Commands.Add(new("Item", new XAttribute("Command", command),
            new XAttribute("NotUpdate", command is "Wait" or "GameSave" or "Flip" ? 0 : 1), fields.Select(f => new XElement(f.Name, f.Value))));
        public void Var(string name, int type, string initial, int scope = 0) => Add("VarNew", ("Name", name), ("Type", N(type)), ("InitVal", initial), ("Scope", N(scope)));
        public void Calc(string expression) => Add("Calc", ("Calc", expression));
        public void Wait(int milliseconds) => Add("Wait", ("Calc", "TRUE"), ("Time", N(milliseconds)), ("StopEvent", "FALSE"));
        public void Call(string file) => Add("Call", ("Page", file), ("Calc", "TRUE"));
        public void Label(string name) => Add("Label", ("Name", name));
        public void Delete(string name) => Add("ObjDel", ("Name", Q(name)));
        public void Set(string name, string property, string value) => Add("SetProp", ("ObjName", Q(name)), ("ObjProp", property), ("Value", value));
        public void Save(int slot, string caption, string after = "") => Add("GameSave", ("No", N(slot)), ("Caption", Q(caption)), ("Page", after));
        private int nextLayer;
        public void Object(string kind, string name, params (string Name, object Value)[] fields)
        {
            var properties = NativeComponentProperties.ForCommand(Enum.Parse<CommandType>(kind));
            // Authored UI must be readable independently of native/Player default colors.
            // Keep the deliberately empty defaults probe untouched.
            if (name != "default_probe" && kind is "Button" or "Caption" or "Menu" or "EditNew" or "MemoNew" or "MesNew")
            {
                void Default(string property, object value)
                { if (properties.Contains(Enum.Parse<PropertyType>(property)) && !fields.Any(f => f.Name == property)) fields = [.. fields, (property, value)]; }
                Default("PR_FONTNAME", Q("Arial")); Default("PR_FONTHEIGHT", "18"); Default("PR_FONTCOLOR", "$FFFFFF");
                if (kind is "MemoNew" or "EditNew") Default("PR_COLOR", "$202020");
                if (kind == "Button")
                {
                    Default("PR_TEXT", Q(name.EndsWith("finish", StringComparison.Ordinal) ? "Finish" : name switch { "wave_button" => "Wave", "cursor" => "Cursor", "fade" => "Fade", _ => name }));
                    Default("PR_HOVERSOURCE", Q("button-hover.gal")); Default("PR_PRESSEDSOURCE", Q("button-down.gal"));
                }
            }
            // Explicit authoring order, not an implicit engine tie break. The defaults experiment
            // deliberately leaves priority empty and creates only one probe at a time.
            if (name != "default_probe" && properties.Contains(PropertyType.PR_PRIORITY) && !fields.Any(f => f.Name == "PR_PRIORITY"))
                fields = [.. fields, ("PR_PRIORITY", N(++nextLayer))];
            Add(kind, [("PR_NAME", Q(name)), .. fields]);
        }
        public void Box(string name, int x, int y, int width, int height, string color) => Object("BoxNew", name, ("PR_PARENT", Q("stage")),
            ("PR_LEFT", N(x)), ("PR_TOP", N(y)), ("PR_WIDTH", N(width)), ("PR_HEIGHT", N(height)), ("PR_COLOR", color));
        public void Caption(string name, string text, int top) => Object("Caption", name, ("PR_PARENT", Q("stage")), ("PR_TEXT", Q(text)),
            ("PR_LEFT", "12"), ("PR_TOP", N(top)), ("PR_FONTHEIGHT", "18"), ("PR_FONTCOLOR", "$FFFFFF"), ("PR_FONTNAME", Q("Arial")));
        public void Title(string text) { Delete("heading"); Caption("heading", text, 12); }
        public void Stage(string title)
        { Delete("stage"); Object("BoxNew", "stage", ("PR_PARENT", Q("")), ("PR_WIDTH", "640"), ("PR_HEIGHT", "480"), ("PR_COLOR", "$000000"), ("PR_PRIORITY", "-100000")); Title(title); }
        public void Sound(string name, string source, bool repeat) => Object("Sound", name, ("PR_SOURCE", Q(source)), ("PR_REPEAT", repeat ? "TRUE" : "FALSE"),
            ("PR_VOLUME", "500"), ("PR_PAUSED", "FALSE"), ("PR_AUTOSCRAP", "FALSE"), ("PR_REWINDONLOAD", "FALSE"), ("PR_MUTEONLOAD", "FALSE"));
    }
}
