namespace LiveMaker.Core.Verification;

internal sealed partial class VerificationScripts
{
    private static void MidiPort(Script s)
    {
        // Not all players expose this native system variable; preserve an explicit unavailable sentinel.
        s.Var("vk_midi_port", 1, "-999"); s.Add("If", ("Calc", "VarExists(\"@MidiPort\")"));
        s.Calc("vk_midi_port=@MidiPort"); s.Commands[^1].SetAttributeValue("Indent", 1);
    }

    private void MidiListening()
    {
        var s = new Script(); s.Stage("MIDI-M1: keep game/Windows volume fixed; two 10-second clips"); MidiPort(s);
        foreach (string source in new[] { "listen-ds.mid", "listen-deep.mid" })
        {
            s.Title(source + ": first 10 seconds, volume 500; compare attack/release, drums/pan, effects");
            s.Sound("listen", source, false); Samples(s, source == "listen-ds.mid" ? "listen_ds" : "listen_deep", "listen", 100, 100); s.Delete("listen");
        }
        s.Title("Explicit CC91/93=127: compare wet/dry effect with native mapper");
        s.Sound("listen", "midi-state.mid", false); Samples(s, "listen_cc", "listen", 80, 100); s.Delete("listen");
        Finish(s, "midi-listen", 43); Put("midi-listen", s);
    }

    private void MidiState()
    {
        var s = new Script(); s.Stage("MIDI-M2: long note across 3s save, program/CC7/11/64/RPN/bend, loop at 2s"); MidiPort(s);
        s.Sound("midi_state", "midi-state.mid", true); Samples(s, "state_before", "midi_state", 30, 100);
        s.Save(46, "MIDI midpoint input", "midi-after.lsb"); s.Wait(250); s.Set("midi_state", "PR_PAUSED", "TRUE");
        Samples(s, "state_pause", "midi_state", 10, 100); s.Set("midi_state", "PR_PAUSED", "FALSE");
        Samples(s, "state_continue", "midi_state", 100, 100); s.Delete("midi_state"); Finish(s, "midi-state", 44); Put("midi-state", s);
        var after = new Script(); after.Var("vk_midi_restored_index", 1, "GetProp(\"midi_state\",PR_INDEX)");
        Samples(after, "state_restored", "midi_state", 60, 100); after.Save(45, "MIDI restored observed"); after.Wait(1200); after.Add("Terminate"); Put("midi-after", after);
        var load = new Script(); load.Add("GameLoad", ("No", "46")); load.Add("Exit", ("Calc", "TRUE")); Put("midi-restore", load);
    }
}
