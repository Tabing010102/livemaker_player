using System.Xml.Linq;

namespace LiveMaker.Core.Verification;

internal sealed partial class VerificationScripts
{
    private void DbDelete()
    {
        var s = new Script(); s.Stage("DBDELETE: deleting row 0 of [11,22]");
        s.Calc("DBCreateTable(\"vk_delete\",FALSE)"); s.Calc("DBAddField(\"value\",PT_INT,0)");
        s.Calc("DBInsert(11)"); s.Calc("DBInsert(22)"); s.Calc("DBSetRecNo(0)");
        s.Var("vk_dbdelete_return", 1, "Int(DBDelete())");
        s.Var("vk_dbdelete_count", 1, "DBRecordCount()"); s.Var("vk_dbdelete_recno", 1, "DBGetRecNo()");
        s.Var("vk_dbdelete_value", 1, "DBGetInt(\"value\")"); Finish(s, "db-delete", 32); Put("db-delete", s);
    }

    private void NamedCinema()
    {
        var s = new Script(); s.Stage("NAMED CINEMA v113: left instance changes; right stays original");
        foreach (var (name, x) in new[] { ("cinema_a", 20), ("cinema_b", 330) })
            s.Object("Cinema", name, ("PR_PARENT", Q("stage")), ("PR_SOURCE", Q("named.lcm")), ("PR_LEFT", N(x)), ("PR_TOP", "100"), ("PR_REPEAT", "TRUE"));
        s.Wait(250); Capture(s, "named-before", false);
        s.Var("vk_named_before", 4, "GetCinemaProp(\"cinema_a\",\"chara\",COP_SOURCE)");
        s.Var("vk_named_upper", 4, "GetCinemaProp(\"cinema_a\",\"CHARA\",COP_SOURCE)");
        s.Calc("SetCinemaProp(\"cinema_a\",\"chara\",COP_SOURCE,\"grid.gal\")");
        s.Calc("SetCinemaProp(\"cinema_a\",\"chara\",COP_STARTX,53)");
        s.Calc("SetCinemaProp(\"cinema_a\",\"chara\",COP_NAME,\"renamed\")");
        s.Var("vk_named_source", 4, "GetCinemaProp(\"cinema_a\",\"renamed\",COP_SOURCE)");
        s.Var("vk_named_x", 1, "GetCinemaProp(\"cinema_a\",\"renamed\",COP_STARTX)");
        s.Var("vk_named_other", 4, "GetCinemaProp(\"cinema_b\",\"chara\",COP_SOURCE)");
        s.Wait(250); Capture(s, "named-after", false); s.Wait(700); Capture(s, "named-chain", false);
        Finish(s, "named-cinema", 33); Put("named-cinema", s);
    }

    private void ParticleModes()
    {
        var s = new Script(); s.Stage("VIS-M2: Star / Fluff / Twister; GAL top, LMT bottom; duration=500ms");
        s.Var("vk_visual_events", 4, Q("")); s.Var("vk_visual_clock", 1, "@TickCount");
        s.Object("Timer", "visual_tick", ("PR_DELAY", "100"), ("PR_ONNOTIFY", Q("visual-tick.lsb")), ("PR_PAUSED", "FALSE"));
        var tick = new Script(); tick.Calc("vk_visual_events=vk_visual_events ++ IntToStr(@TickCount-vk_visual_clock) ++ \";\""); tick.Add("Exit", ("Calc", "TRUE")); Put("visual-tick", tick);
        for (int row = 0; row < 2; row++) for (int col = 0; col < 3; col++)
        {
            string[] p = col switch { 0 => ["10", "1.05", "2"], 1 => ["0.01", "-1", "1"], _ => ["1", "50", "0.1"] };
            s.Object("ParticleNew", "mode" + N(row * 3 + col), ("PR_PARENT", Q("stage")), ("PR_SOURCE", Q(row == 0 ? "particle.gal" : "particle.lmt")),
                ("PR_LEFT", N(20 + col * 205)), ("PR_TOP", N(65 + row * 180)), ("PR_WIDTH", "180"), ("PR_HEIGHT", "160"),
                ("PR_DELAY", "40"), ("PR_DURATION", "500"), ("PR_PARTMOTION", N(col + 2)), ("PR_PARAM", p[0]), ("PR_PARAM2", p[1]), ("PR_PARAM3", p[2]),
                ("PR_APPEARX", "90"), ("PR_APPEARY", col == 0 ? "80" : "150"));
        }
        s.Object("FireNew", "restore_fire", ("PR_PARENT", Q("stage")), ("PR_LEFT", "540"), ("PR_TOP", "390"), ("PR_ORIGWIDTH", "48"), ("PR_ORIGHEIGHT", "64"), ("PR_POWER", "80"));
        s.Object("MemoNew", "restore_memo", ("PR_PARENT", Q("stage")), ("PR_LEFT", "20"), ("PR_TOP", "425"), ("PR_WIDTH", "480"), ("PR_HEIGHT", "45"), ("PR_TEXT", Q("line one\r\nline two\r\nline three")));
        int previous = 0;
        foreach (int time in new[] { 250, 500, 1000, 3000 })
        {
            s.Wait(time - previous); previous = time; Capture(s, "modes-" + N(time));
            for (int i = 0; i < 6; i++) s.Var("vk_modes_" + N(time) + "_" + N(i), 4, "IntToStr(Int(Exists(\"mode" + N(i) + "\"))) ++ \",\" ++ IntToStr(Int(GetProp(\"mode" + N(i) + "\",PR_PLAYING)))");
            if (time == 250) s.Save(34, "visual checkpoint 250ms", "visual-after.lsb");
        }
        s.Delete("visual_tick"); // Timer has no editor parent slot; terminate its lifetime explicitly.
        s.Stage("VIS-M2 REPEAT: GAL once/repeat (top); LMT once/repeat (bottom)");
        for (int row = 0; row < 2; row++) for (int column = 0; column < 2; column++)
            s.Object("Cinema", "repeat_probe" + N(row * 2 + column), ("PR_PARENT", Q("stage")),
                ("PR_SOURCE", Q($"particle-{(row == 0 ? "gal" : "lmt")}-{(column == 0 ? "once" : "repeat")}.lcm")),
                ("PR_LEFT", N(60 + column * 300)), ("PR_TOP", N(60 + row * 200)), ("PR_CLIPWIDTH", "200"), ("PR_CLIPHEIGHT", "180"));
        previous = 0;
        foreach (int time in new[] { 250, 500, 1000, 3000 }) { s.Wait(time - previous); previous = time; Capture(s, "repeat-modes-" + N(time)); }
        // Keep slot 34 at the early checkpoint for the restart experiment.
        s.Add("Exit", ("Calc", "TRUE")); Put("particle-modes", s);
        var after = new Script(); after.Var("vk_visual_loaded", 1, "1");
        after.Wait(16); Capture(after, "restore-0016", false); after.Wait(234); Capture(after, "restore-0250", false);
        after.Wait(750); Capture(after, "restore-1000", false); Finish(after, "visual-restore", 35, terminate: true); Put("visual-after", after);
        var load = new Script(); load.Add("GameLoad", ("No", "34")); load.Add("Exit", ("Calc", "TRUE")); Put("visual-restore", load);
    }

    private void VisualInput()
    {
        var s = new Script(); s.Stage("VIS-M3: map, Memo and Wave input\r\nFinish below");
        s.Var("vk_visual_input_events", 4, Q("")); s.Var("vk_visual_input_done", 1, "0"); s.Var("visual_input_clock", 1, "@TickCount");
        s.Var("vk_visual_map_selects", 1, "0"); s.Var("vk_wave_clicks", 1, "0");
        s.Caption("map-status", "Map: move over a region; click to count SELECT", 286);
        s.Caption("wave-status", "Wave clicks=0", 425);
        s.Caption("memo-status", "Memo bytes=0 (type in the right box)", 455);
        s.Object("MapImgNew", "map", ("PR_PARENT", Q("stage")), ("PR_LEFT", "20"), ("PR_TOP", "65"), ("PR_SOURCE", Q("map.gal")), ("PR_HOVERSOURCE", Q("map-hover.gal")), ("PR_MAPSOURCE", Q("regions.map")),
            ("PR_AUTOSCRAP", "FALSE"), ("PR_ONMAPIN", Q("visual-MAPIN.lsb")), ("PR_ONMAPOUT", Q("visual-MAPOUT.lsb")), ("PR_ONSELECT", Q("visual-SELECT.lsb")));
        foreach (string ev in new[] { "MAPIN", "MAPOUT", "SELECT" })
        {
            var h = new Script();
            h.Calc("vk_visual_input_events = vk_visual_input_events ++ IntToStr(@TickCount-visual_input_clock) ++ \":" + ev + ":\" ++ ArrayToString(@ParamStr) ++ \"\\n\"");
            if (ev == "SELECT") h.Calc("vk_visual_map_selects = vk_visual_map_selects + 1");
            h.Set("map-status", "PR_TEXT", Q("Map " + ev + " : ") + " ++ @ParamStr[0] ++ \"  SELECT=\" ++ IntToStr(vk_visual_map_selects)");
            h.Add("Exit", ("Calc", "TRUE")); Put("visual-" + ev, h);
        }
        s.Object("MemoNew", "memo", ("PR_PARENT", Q("stage")), ("PR_LEFT", "335"), ("PR_TOP", "65"), ("PR_WIDTH", "285"), ("PR_HEIGHT", "200"), ("PR_TEXT", Q("Type Chinese on several lines.\r\nSelect and scroll.")));
        s.Object("Timer", "memo_feedback", ("PR_DELAY", "250"), ("PR_ONNOTIFY", Q("memo-feedback.lsb")), ("PR_PAUSED", "FALSE"));
        var memo = new Script(); memo.Set("memo-status", "PR_TEXT", "\"Memo bytes=\" ++ IntToStr(Length(GetProp(\"memo\",PR_TEXT))) ++ \" - Finish saves text for the next restore\"");
        memo.Add("Exit", ("Calc", "TRUE")); Put("memo-feedback", memo);
        s.Object("WaveNew", "wave", ("PR_PARENT", Q("stage")), ("PR_LEFT", "30"), ("PR_TOP", "300"), ("PR_WIDTH", "360"), ("PR_HEIGHT", "110"), ("PR_AMP", "24"), ("PR_WAVELEN", "100"), ("PR_DELAY", "2000"));
        s.Object("Button", "wave_button", ("PR_PARENT", Q("wave")), ("PR_SOURCE", Q("button.gal")), ("PR_LEFT", "60"), ("PR_TOP", "20"), ("PR_ONNOTIFY", Q("wave-click.lsb")));
        var click = new Script(); click.Calc("vk_visual_input_events = vk_visual_input_events ++ \"wave-click\\n\""); click.Calc("vk_wave_clicks = vk_wave_clicks + 1");
        click.Set("wave-status", "PR_TEXT", "\"Wave clicks=\" ++ IntToStr(vk_wave_clicks) ++ \" - click received\""); click.Add("Exit", ("Calc", "TRUE")); Put("wave-click", click);
        s.Object("Button", "finish", ("PR_PARENT", Q("stage")), ("PR_SOURCE", Q("button.gal")), ("PR_LEFT", "450"), ("PR_TOP", "380"), ("PR_ONNOTIFY", Q("visual-input-finish.lsb")));
        s.Add("Wait", ("Calc", "vk_visual_input_done == 0"), ("Time", "180000"), ("StopEvent", "FALSE"));
        s.Delete("memo_feedback"); s.Var("vk_memo_text", 4, "GetProp(\"memo\",PR_TEXT)"); Capture(s, "visual-input", false);
        s.Var("vk_visual_input_saved", 1, "1"); s.Save(36, "visual-input", "visual-input-after.lsb"); s.Wait(1200); s.Add("Exit", ("Calc", "TRUE")); Put("visual-input", s);
        var finish = new Script(); finish.Calc("vk_visual_input_done=1"); finish.Add("Exit", ("Calc", "TRUE")); Put("visual-input-finish", finish);
        var after = new Script(); after.Wait(500); Capture(after, "memo-restored", false); after.Wait(2500); Finish(after, "memo-restore", 42, terminate: true); Put("visual-input-after", after);
        var load = new Script(); load.Add("GameLoad", ("No", "36")); load.Add("Exit", ("Calc", "TRUE")); Put("memo-restore", load);
    }

    private void MapProbes()
    {
        MapProbe("map-probe-large", "regions-map-large.map", "large rectangle", mapEvents: true, select: true);
        MapProbe("map-probe-short", "regions-map-short.map", "short name", mapEvents: true, select: true);
        MapProbe("map-probe-utf8", "regions-map-utf8.map", "UTF-8 name", mapEvents: true, select: true);
        MapProbe("map-probe-select", "regions-map-large.map", "SELECT only", mapEvents: false, select: true);

        var enter = new Script();
        enter.Calc("vk_map_probe_events = vk_map_probe_events ++ \"MAPIN\\n\"");
        enter.Set("probe-status", "PR_TEXT", Q("MAPIN received")); enter.Add("Exit", ("Calc", "TRUE")); Put("map-probe-in", enter);
        var leave = new Script();
        leave.Calc("vk_map_probe_events = vk_map_probe_events ++ \"MAPOUT\\n\"");
        leave.Set("probe-status", "PR_TEXT", Q("MAPOUT received")); leave.Add("Exit", ("Calc", "TRUE")); Put("map-probe-out", leave);
        var select = new Script();
        select.Calc("vk_map_probe_selects = vk_map_probe_selects + 1");
        select.Calc("vk_map_probe_events = vk_map_probe_events ++ \"SELECT\\n\"");
        select.Set("probe-status", "PR_TEXT", "\"SELECT received #\" ++ IntToStr(vk_map_probe_selects)");
        select.Add("Exit", ("Calc", "TRUE")); Put("map-probe-select-event", select);
    }

    private void MapProbe(string id, string mapSource, string label, bool mapEvents, bool select)
    {
        var s = new Script(); s.Stage("MAP PROBE: " + label + "\r\nMove into the rectangle and click");
        s.Var("vk_map_probe_events", 4, Q("")); s.Var("vk_map_probe_selects", 1, "0");
        s.Caption("probe-status", "No map callback yet", 300);
        var fields = new List<(string Name, object Value)>
        {
            ("PR_PARENT", Q("stage")), ("PR_LEFT", "20"), ("PR_TOP", "65"), ("PR_SOURCE", Q("map.gal")),
            ("PR_HOVERSOURCE", Q("map-hover.gal")), ("PR_MAPSOURCE", Q(mapSource)), ("PR_AUTOSCRAP", "FALSE")
        };
        if (mapEvents)
        {
            fields.Add(("PR_ONMAPIN", Q("map-probe-in.lsb"))); fields.Add(("PR_ONMAPOUT", Q("map-probe-out.lsb")));
        }
        if (select) fields.Add(("PR_ONSELECT", Q("map-probe-select-event.lsb")));
        s.Object("MapImgNew", "probe", [.. fields]);
        s.Wait(5000); Capture(s, id, false); s.Add("Terminate"); Put(id, s);
    }

    private void CabinetWait()
    {
        var s = new Script(); s.Stage("SF-03: Timer 100ms, event Wait 200ms, paused cabinet message");
        s.Var("vk_cab_events", 4, Q("")); s.Var("vk_cab_clock", 1, "@TickCount"); s.Var("vk_cab_saved", 1, "0");
        s.Object("MesNew", "cab_message", ("PR_PARENT", Q("stage")), ("PR_LEFT", "30"), ("PR_TOP", "100"), ("PR_WIDTH", "550"), ("PR_HEIGHT", "200"));
        s.Add("TextIns", ("Target", Q("cab_message")), ("Text", "A slowly advancing message inside a cabinet. " + new string('.', 120)), ("Wait", "FALSE"), ("Hist", "FALSE"), ("StopEvent", "FALSE"));
        s.Wait(50); s.Add("SaveCabinet", ("Act", "TRUE"), ("Targets", new XElement("Item", Q("cab_message"))));
        s.Object("Timer", "cab_timer", ("PR_DELAY", "100"), ("PR_ONNOTIFY", Q("cab-tick.lsb")), ("PR_PAUSED", "FALSE"));
        s.Object("Timer", "cab_snapshot", ("PR_DELAY", "150"), ("PR_ONNOTIFY", Q("cab-snapshot.lsb")), ("PR_PAUSED", "FALSE"));
        s.Wait(800); s.Delete("cab_timer"); s.Delete("cab_snapshot"); s.Add("LoadCabinet", ("Act", "TRUE"), ("Targets", new XElement("Item", Q("cab_message"))));
        s.Add("Exit", ("Calc", "TRUE")); Put("cabinet-wait", s);
        var tick = new Script(); tick.Calc("vk_cab_events=vk_cab_events ++ IntToStr(@TickCount-vk_cab_clock) ++ \":begin\\n\""); tick.Wait(200);
        tick.Calc("vk_cab_events=vk_cab_events ++ IntToStr(@TickCount-vk_cab_clock) ++ \":end\\n\""); tick.Add("Exit", ("Calc", "TRUE")); Put("cab-tick", tick);
        var snapshot = new Script(); snapshot.Delete("cab_snapshot"); snapshot.Calc("vk_cab_saved=1"); snapshot.Save(37, "cabinet suspended event", "cab-after.lsb"); snapshot.Wait(1200); snapshot.Add("Exit", ("Calc", "TRUE")); Put("cab-snapshot", snapshot);
        var after = new Script(); after.Var("vk_cab_restore_clock", 1, "@TickCount"); after.Calc("vk_cab_events=vk_cab_events ++ \"LOAD\\n\"");
        after.Wait(2000); after.Add("LoadCabinet", ("Act", "TRUE"), ("Targets", new XElement("Item", Q("cab_message"))));
        after.Wait(350); after.Var("vk_cab_text", 4, "GetProp(\"cab_message\",PR_TEXT)"); Capture(after, "cabinet-restored", false);
        Finish(after, "cabinet-restore", 38, terminate: true); Put("cab-after", after);
        var load = new Script(); load.Add("GameLoad", ("No", "37")); load.Add("Exit", ("Calc", "TRUE")); Put("cabinet-restore", load);
    }

    private void AudioStress()
    {
        var s = new Script(); s.Stage("MEDIA-M1/PERF-M2: MIDI / OGG switch, seek, pause and fade, heavy image");
        foreach (var (source, id) in new[] { ("markers.mid", "stress_midi"), ("tail.ogg", "stress_ogg") })
        {
            s.Sound("stress", source, true); s.Wait(350); s.Set("stress", "PR_INDEX", "GetProp(\"stress\",PR_COUNT)/2");
            s.Object("ImgNew", "heavy", ("PR_PARENT", Q("stage")), ("PR_SOURCE", Q("heavy.gal")), ("PR_ZOOMX", "64"), ("PR_ZOOMY", "48"), ("PR_TOP", "60"));
            Samples(s, id + "_middle", "stress", 50, 20); s.Set("stress", "PR_INDEX", "Max(0,GetProp(\"stress\",PR_COUNT)-200)");
            Samples(s, id + "_tail", "stress", 75, 20);
            s.Add("MovieStop", ("Target", Q("stress")), ("Time", "1000"), ("Wait", "FALSE"), ("StopEvent", "FALSE"));
            s.Wait(100); s.Set("stress", "PR_PAUSED", "TRUE"); Samples(s, id + "_pause", "stress", 60, 20);
            s.Set("stress", "PR_PAUSED", "FALSE"); Samples(s, id + "_resume", "stress", 60, 20); s.Delete("stress"); s.Delete("heavy");
        }
        Finish(s, "audio-stress", 39); Put("audio-stress", s);
    }

    private void Video()
    {
        VideoPage("video", ["timecode.mpg", "timecode.avi"], 40, "DirectShow");
        VideoPage("video-wmp", ["timecode.wmv"], 47, "WMP");
        foreach (string phase in new[] { "end", "click" })
        {
            var h = new Script(); h.Calc("vk_video_events=vk_video_events ++ IntToStr(@TickCount-video_clock) ++ \":" + phase + "\\n\"");
            h.Set("video-status", "PR_TEXT", Q("Event: " + phase));
            if (phase == "click") h.Delete("video"); h.Add("Exit", ("Calc", "TRUE")); Put("video-" + phase, h);
        }
    }

    private void VideoPage(string page, string[] sources, int slot, string backend)
    {
        var s = new Script(); s.Stage("MEDIA-M2: video/audio controls\r\n" + backend);
        s.Var("vk_video_events", 4, Q("")); s.Var("video_clock", 1, "@TickCount");
        s.Caption("video-status", "Starting " + backend + " video", 400);
        foreach (string source in sources)
        {
            string id = source.Split('.')[1];
            string clickHint = backend == "WMP" ? "Do not click video; WMP owns input" : "Click image to delete; F11 fullscreen";
            s.Title("VIDEO " + id + " / " + backend + "\r\n" + clickHint);
            foreach (bool overlay in new[] { false, true })
            {
                s.Set("video-status", "PR_TEXT", Q((overlay ? "OVERLAY" : "NORMAL") + " - playing; blue block is the occlusion reference"));
                s.Object("Movie", "video", ("PR_PARENT", Q("stage")), ("PR_SOURCE", Q(source)), ("PR_LEFT", "35"), ("PR_TOP", "80"), ("PR_ZOOMX", "384"), ("PR_ZOOMY", "384"), ("PR_OVERLAY", overlay ? "TRUE" : "FALSE"),
                    ("PR_AUTOSCRAP", "FALSE"), ("PR_REPEAT", "FALSE"), ("PR_ONPLAYEND", Q("video-end.lsb")), ("PR_ONLBTNUP", Q("video-click.lsb")));
                s.Box("video_occluder", 80, 130, 100, 50, "$FF0000");
                Samples(s, "video_" + id + (overlay ? "_overlay" : "_normal"), "video", 15, 100);
                Capture(s, "video-" + id + (overlay ? "-overlay-playing" : "-normal-playing"), false);
                s.Set("video-status", "PR_TEXT", Q("PAUSED for 500ms")); s.Set("video", "PR_PAUSED", "TRUE"); s.Wait(500); s.Set("video", "PR_PAUSED", "FALSE");
                s.Set("video-status", "PR_TEXT", Q("RESUMED - waiting for end / last frame"));
                s.Wait(2300); Capture(s, "video-" + id + (overlay ? "-overlay" : "-normal"), false);
                s.Var("vk_video_" + id + "_" + overlay + "_exists", 1, "Int(Exists(\"video\"))");
                s.Set("video-status", "PR_TEXT", Q("MediaPlay replay, then MovieStop 1000ms fade")); s.Add("MediaPlay", ("Target", Q("video"))); s.Wait(350);
                s.Add("MovieStop", ("Target", Q("video")), ("Time", "1000"), ("Wait", "FALSE"), ("StopEvent", "FALSE"));
                s.Wait(1300); s.Delete("video_occluder");
            }
        }
        if (page == "video") foreach (string source in new[] { "tone.wma", "tone.mp3" })
        { s.Set("video-status", "PR_TEXT", Q("Listening: " + source)); s.Sound("compressed", source, false); Samples(s, source.Replace('.', '_'), "compressed", 35, 100); s.Delete("compressed"); }
        s.Set("video-status", "PR_TEXT", Q("Completed " + backend + "; saving observations")); Finish(s, page, slot); Put(page, s);
    }

    private void HostFunctions()
    {
        var s = new Script(); s.Stage("HOST FUNCTIONS: dialogs and IME\r\nKit-folder paths only");
        s.Caption("function-status", "File dialog results appear below; IME field is in the middle.", 90);
        s.Object("MemoNew", "host_values", ("PR_PARENT", Q("stage")), ("PR_LEFT", "40"), ("PR_TOP", "230"), ("PR_WIDTH", "550"), ("PR_HEIGHT", "200"),
            ("PR_READONLY", "TRUE"), ("PR_COLOR", "$FFFFFF"), ("PR_FONTCOLOR", "0"), ("PR_TEXT", Q("Waiting for kit file/directory selection...")));
        s.Object("EditNew", "ime_probe", ("PR_PARENT", Q("stage")), ("PR_LEFT", "40"), ("PR_TOP", "140"), ("PR_WIDTH", "550"), ("PR_HEIGHT", "60"), ("PR_TEXT", Q("IME test field")));
        s.Wait(1500); // Present readable controls before the first modal dialog.
        foreach (string function in new[] { "SelectOpenFile", "SelectSaveFile", "SelectDirectory" })
        {
            s.Set("function-status", "PR_TEXT", Q(function + ": confirm a kit path, then cancel the second dialog"));
            string id = function.ToLowerInvariant(); s.Var("vk_" + id + "_path", 4, Q(""));
            s.Var("vk_" + id + "_ok", 1, "Int(" + function + "(vk_" + id + "_path))");
            if (function == "SelectOpenFile")
            {
                s.Var("vk_open_lines", 4, Q("")); s.Calc("SetArray(vk_open_lines,0)");
                s.Var("vk_open_read_ok", 1, "Int(LoadTextFile(vk_open_lines,vk_" + id + "_path))");
                s.Var("vk_open_text", 4, "ArrayToString(vk_open_lines)");
            }
            s.Var("vk_" + id + "_before_cancel", 4, "vk_" + id + "_path");
            s.Var("vk_" + id + "_cancel", 1, "Int(" + function + "(vk_" + id + "_path))");
            s.Var("vk_" + id + "_cancel_preserved", 1, "Int(vk_" + id + "_path == vk_" + id + "_before_cancel)");
        }
        s.Set("host_values", "PR_TEXT", "vk_selectopenfile_path ++ \"\\n\" ++ vk_open_text");
        s.Set("function-status", "PR_TEXT", Q("Type in the IME field; record candidate/commit behavior"));
        s.Var("vk_ime_set_unfocused", 1, "Int(SetImeOpened(\"ime_probe\",TRUE))");
        s.Calc("Alert(\"Click the edit box and type Chinese. The test will continue in 30 seconds.\")"); s.Wait(15000);
        s.Var("vk_ime_get_focused", 1, "Int(GetImeOpened(\"ime_probe\"))"); s.Var("vk_ime_set_focused", 1, "Int(SetImeOpened(\"ime_probe\",TRUE))"); s.Wait(15000);
        s.Var("vk_ime_text", 4, "GetProp(\"ime_probe\",PR_TEXT)");
        s.Var("vk_alert", 1, "Int(Alert(\"Dialog test complete. Next: open example.com, then set a temporary synthetic wallpaper.\"))");
        s.Var("vk_url", 1, "Int(OpenUrl(\"https://example.com/\"))");
        s.Var("vk_wallpaper", 1, "Int(SetWallPaper(\"old.gal\",2))"); s.Wait(2000);
        Capture(s, "host-functions", false); Finish(s, "host-functions", 41); Put("host-functions", s);
    }
}
