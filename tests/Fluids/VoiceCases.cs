using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using static GrabbySlappy.Tests.Program;

namespace GrabbySlappy.Tests;

/// <summary>What a DPS is heard doing: its strokes, throbs and heartbeat, the impacts, the voices (source/DpsSounds.cs, Plaps.cs, Voices.cs), and what's counted of it.</summary>
internal static class VoiceCases {
    private const int Pussy = 0, Tits = 5;
    private static Headless h = null!;

    /// <summary>What's asked of them, whatever has it.</summary>
    private static class Asks {
        internal static void Thrust(nint from, nint on, int which, float far) => h.Call("dpsSounds.Thrust", from, on, which, far, .2f, 1f, Vector3.One);
        internal static void Stroke(object hold) => h.Call("dpsSounds.Stroke", hold, Actor(hold), Grip(hold), Vector3.One, 60f);
        internal static void Finger(object hold) => h.Call("dpsSounds.Finger", hold, Actor(hold), Grip(hold), Vector3.One, 60f);
        internal static void Throbs() => h.Call("SoundThrobs");
        internal static void Beat() => h.Call("SoundBeat");
        internal static void Plap(nint on, float speed) => h.Call("plaps.Play", on, Vector3.One, speed);
        internal static void Impact(nint who, nint partner, float speed) => h.Call("voices.Impact", who, partner, speed, .5f);
        internal static void Voices() => h.Call("moaning.Update|UpdateMoans");
        internal static (float Stroke, float Energy)? Going(nint who) => ((IDictionary)h.Get("voices.activity")!)[who] is ITuple now ? ((float)now[0]!, (float)now[1]!) : null;
        internal static int VoicesKept => ((ICollection)h.Get("voices.voices")!).Count;
        internal static void Pace(nint[] who, float pace, double comesAt = double.PositiveInfinity) => h.Call("voices.Pace", who, pace, comesAt);
        internal static void Strokes(nint who, float rate) => ((IDictionary)h.Get("moanStrokeRates|dpsHands.moanStrokeRates")!)[who] = rate;
        internal static void CountImpact(nint from, nint on) => h.Call("tally.Impact", from, on);
        internal static bool Waiting => (bool)h.Get("tally.Waiting")!;
        internal static float Wet(nint on, int which) => ((IDictionary)h.Get("dpsSounds.holeWet")!)[(on, which)] is ITuple wet ? (float)wet[0]! : 0;
        private static nint Actor(object hold) => (nint)Headless.Field(hold.GetType(), "Actor")!.GetValue(hold)!;
        private static float Grip(object hold) => (float)Headless.HandValue(hold, "GripT")!;
    }

    private static ICollection Queue(string field) => (ICollection)Headless.Field(h.Get("soundPlayer")!.GetType(), field)!.GetValue(h.Get("soundPlayer"))!;
    /// <summary>The DPS's own sounds asked for since the last time: how loud, how far, whose.</summary>
    private static List<(float Volume, float Far, nint Source)> Clips() {
        var all = Queue("askedClips").Cast<ITuple>().Select(c => ((float)c[2]!, (float)c[3]!, (nint)c[5]!)).ToList();
        h.Ask("soundPlayer", "Clear");
        return all;
    }
    /// <summary>...and those by their name.</summary>
    private static List<(string Name, float Volume, bool Fx, bool Voice, nint Source)> Named() {
        var all = Queue("asked").Cast<ITuple>().Select(c => ((string)c[0]!, (float)c[2]!, (bool)c[4]!, (bool)c[5]!, (nint)c[7]!)).ToList();
        h.Ask("soundPlayer", "Clear");
        return all;
    }

    private static double Now => ((Stopwatch)h.Get("clock")!).Elapsed.TotalSeconds;
    private static void Later(double seconds) {
        var ticks = typeof(Stopwatch).GetField("_elapsed", Headless.Any)!;
        ticks.SetValue(h.Get("clock"), (long)ticks.GetValue(h.Get("clock"))! + (long)(seconds * Stopwatch.Frequency));
    }
    private static void Frames(int frames, Action<int> each) { for(var i = 0; i < frames; i++) { Later(1 / 60.0); each(i); } }
    /// <summary>In and out, so many frames each time: 0 .. 1.</summary>
    private static float Swing(int frame, int each = 90) => .5f - .5f * MathF.Cos(frame * MathF.Tau / each);

    private static void Run() {
        var me = Headless.Someone("Testa Probe", 0, new(100, 5, 80));
        var pal = Headless.Someone("Proba Secunda", 2, new(101, 5, 80));
        Headless.Around(me, pal);
        h = Headless.Start();
        foreach(var on in new[] { "Enabled", "DpsOn", "SoundDps", "SoundDpsOthers", "SndStrokeOn", "SndTitsOn", "SndSquelchOn", "SndThrobOn", "SndFingerOn", "SndHeartOn", "PlapOn", "MoanOn", "StatsOn" }) h[on] = true;
        foreach(var loud in new[] { "SndStrokeVolume", "SndTitsVolume", "SndSquelchVolume", "SndThrobVolume", "SndFingerVolume", "SndHeartVolume", "PlapBoost", "MoanVolume" }) h[loud] = 1f;
        (nint Me, nint Pal) who = (me.Address, pal.Address);

        // ---- the DPS's own
        // (each set is read the first time it's wanted)
        Check("a shaft between the breasts: heard once its sound is read", Soon(() => { Frames(90, i => Asks.Thrust(who.Pal, who.Me, Tits, .15f * Swing(i))); return Clips().Count > 0; }));
        Frames(90, i => Asks.Thrust(who.Pal, who.Me, Tits, .15f * Swing(i)));
        Clips();
        Frames(360, i => Asks.Thrust(who.Pal, who.Me, Tits, .15f * Swing(i)));
        var tits = Clips();
        Check("...each way of each stroke, by whoever has the breasts", tits.Count is 7 or 8 && tits.All(t => t.Source == who.Me && t.Volume is >= .65f and <= 1.2f), $"{tits.Count}: {string.Join(" ", tits)}");
        h["SndTitsVolume"] = .5f;
        Frames(360, i => Asks.Thrust(who.Pal, who.Me, Tits, .15f * Swing(i)));
        var quiet = Clips();
        Check("...half as loud", quiet.Count is 7 or 8 && Math.Abs(quiet.Average(t => t.Volume) / tits.Average(t => t.Volume) - .5f) < .05f, string.Join(" ", quiet));
        h["SoundDps"] = false;
        Frames(360, i => Asks.Thrust(who.Pal, who.Me, Tits, .15f * Swing(i)));
        h["SoundDps"] = true;
        Check("...the DPS's sounds off: none", Clips().Count == 0);

        Soon(() => { Frames(90, i => Asks.Thrust(who.Pal, who.Me, Pussy, .15f * Swing(i))); return Clips().Count > 0; });
        var wet = Asks.Wet(who.Me, Pussy);
        Frames(900, i => Asks.Thrust(who.Pal, who.Me, Pussy, .15f * Swing(i)));
        var wetter = Asks.Wet(who.Me, Pussy);
        var squelches = Clips();
        Check("a hole: wetter with each stroke, squelching as it's pulled back", Math.Abs(wetter - wet - .25f) < .06f && squelches.Count is > 0 and <= 11, $"{wet} to {wetter}, {squelches.Count}");

        object Hold(bool finger) => Headless.New("HandHold", ("Actor", who.Pal), ("GripT", 0f), ("Finger", finger), ("Stroking", true), ("StrokeSpeed", 60f));
        var (stroking, fingering) = (Hold(false), Hold(true));
        void Hands(object hold, Action<object> note, int frames, int each = 45) => Frames(frames, i => { Headless.Set(hold, "GripT", Swing(i, each)); note(hold); });
        Soon(() => { Hands(stroking, Asks.Stroke, 90); return Clips().Count > 0; });
        Hands(stroking, Asks.Stroke, 180);
        var strokes = Clips();
        Check("a hand on a shaft: each way", strokes.Count is 7 or 8 && strokes.All(s => s.Source == who.Pal && Math.Abs(s.Volume - .9f) < 1e-4f), string.Join(" ", strokes));
        Soon(() => { Hands(fingering, Asks.Finger, 90); return Clips().Count > 0; });
        Hands(fingering, Asks.Finger, 180);
        var fingers = Clips();
        Check("fingers: each push in", fingers.Count is 3 or 4 or 5 && fingers.All(s => s.Source == who.Pal && Math.Abs(s.Volume - .9f) < 1e-4f), string.Join(" ", fingers));

        // ---- coming
        void Coming(int frames) => Frames(frames, i => { Asks.Thrust(who.Me, who.Pal, Tits, .05f); Asks.Throbs(); });
        Soon(() => { h["climaxAt"] = Now; Coming(60); return Clips().Count > 0; });
        h["climaxAt"] = -100.0;
        Coming(5);
        Clips();
        h["climaxAt"] = Now;
        Coming(300);
        var throbs = Clips();
        Check("you come: a throb for each shot", throbs.Count == 6 && throbs.All(t => t == (1f, throbs[0].Far, who.Me)), string.Join(" ", throbs));
        Coming(60);
        Check("...and no more of them", Clips().Count == 0);
        h["climaxAt"] = -100.0;
        h.Put("otherClimaxes", Headless.New("OtherClimax", ("Actor", who.Pal), ("At", Now)));
        Frames(300, i => { Asks.Thrust(who.Pal, who.Me, Tits, .05f); Asks.Throbs(); });
        var theirs = Clips();
        Check("somebody else comes: theirs", theirs.Count == 6 && theirs.All(t => t.Source == who.Pal), string.Join(" ", theirs));
        h.Put("otherClimaxes");

        List<(float Volume, float Far, nint Source)> Beats(double from, int frames) {
            h["soloMine"] = Headless.New("SoloRun", ("At", Now - from));
            h["dpsSounds.beatNext"] = 0.0;   // (when the next one was due by the climax before isn't always the same)
            Frames(frames, _ => Asks.Beat());
            return Clips();
        }
        Soon(() => Beats(0, 60).Count > 0);
        var (first, last, after) = (Beats(0, 180), Beats(6.5, 140), Beats(20.5, 60));
        Check("your own climax: a heartbeat, in your ears", first.Count >= 4 && first.All(b => b.Source == 0), string.Join(" ", first));
        Check("...faster and louder the nearer it is", last.Count is 5 or 6 && last[^1].Volume > first[0].Volume + .2f, string.Join(" ", last));
        Check("...over with it", after.Count == 0, string.Join(" ", after));
        h["soloMine"] = Headless.New("SoloRun", ("At", -1000.0));
        Frames(60, _ => Asks.Beat());
        Check("...and none without one", Clips().Count == 0);

        // ---- impacts
        h["PlapSound"] = 2; h["RoomEcho"] = true;
        Frames(20, _ => Asks.Plap(who.Me, 1f));
        var plaps = Named();
        Check("impacts on you: as you've set them, never the same take twice", plaps.Count == 20 && plaps.All(p => p.Name.StartsWith("plap_hard_") && p.Volume == 2f && p.Fx && p.Source == who.Me)
            && !plaps.Zip(plaps.Skip(1)).Any(p => p.First.Name == p.Second.Name), string.Join(" ", plaps));
        ((IDictionary)h.Get("remotes")!)["TESTAPAL22"] = Headless.New("RemotePlayer", ("Uid", "TESTAPAL22"), ("Owner", who.Pal), ("Plap", (true, 3, .5f, false)));
        Asks.Plap(who.Pal, 0f);
        plaps = Named();
        Check("...on a pair: as they have", plaps is [{ Volume: .55f, Fx: false } one] && one.Name.StartsWith("plap_sloppy_"), string.Join(" ", plaps));
        h["PlapOn"] = false;
        Asks.Plap(who.Me, 1f);
        Check("...off: none", Named().Count == 0);

        // ---- counted
        foreach(var stat in new[] { "StatImpactsGiven", "StatImpactsTaken" }) h[stat] = 0;
        int Count(string stat) => (int)Headless.Field(h.Settings.GetType(), stat)!.GetValue(h.Settings)!;
        h.Call("statCounts.Write", true);
        Asks.CountImpact(who.Pal, who.Pal);
        Check("an impact between others: not yours", Count("StatImpactsGiven") + Count("StatImpactsTaken") == 0 && !Asks.Waiting);
        Asks.CountImpact(who.Me, who.Pal);
        Asks.CountImpact(who.Pal, who.Me);
        Asks.CountImpact(who.Pal, who.Me);
        Check("...given and taken, to be written", Count("StatImpactsGiven") == 1 && Count("StatImpactsTaken") == 2 && Asks.Waiting);
        h["StatsOn"] = false;
        Asks.CountImpact(who.Me, who.Pal);
        Check("...not with the statistics off", Count("StatImpactsGiven") == 1);
        h.Call("statCounts.Write", true);
        Check("...written: nothing waits", !Asks.Waiting);

        // ---- voices
        h["MoanGender"] = 1; h["MoanVoice"] = 0; h["MoanRate"] = 1f;
        Asks.Voices();
        Check("nobody's in anything: no voice", Asks.VoicesKept == 0 && Asks.Going(who.Me) == null);
        h.Going("Dps", "dpsNow", [new object[] { who.Pal, who.Me, Pussy, Headless.New("DpsHole") }]);
        Asks.Voices();
        Check("a DPS: a voice for each of the two", Asks.VoicesKept == 2 && Asks.Going(who.Me) is { Energy: 0 } && Asks.Going(who.Pal) != null);
        Soon(() => h.Ask("soundPlayer", "Clip", "moan_deep_1") is float[] { Length: > 0 });
        Named();
        void Moaning(int seconds, float speed) => Frames(60 * seconds, i => { if(speed > 0 && i % 30 == 0) Asks.Impact(who.Me, who.Pal, speed); Asks.Voices(); });
        Moaning(20, 2f);
        var worked = Asks.Going(who.Me)!.Value.Energy;
        var moans = Named();
        Check("thrusts: she's further gone, and heard in her voice", worked > .3f && moans.Count is > 4 and < 40 && moans.All(m => m.Source == who.Me && m.Voice && m.Name.StartsWith("moan_deep_")), $"{worked}, {moans.Count}: {string.Join(" ", moans.Take(4))}");
        Check("...he hasn't said he's to be heard", Asks.Going(who.Pal) is { Energy: 0 });
        Check("...her face is told of each", ((ICollection)h.Get("faces.voices")!).Count == moans.Count, ((ICollection)h.Get("faces.voices")!).Count);
        Moaning(20, 0);
        Check("...left alone: calmer", Asks.Going(who.Me)!.Value.Energy < worked * .5f, Asks.Going(who.Me));
        Asks.Strokes(who.Me, 120);
        Asks.Voices();
        Check("...a hand's strokes are told to the face", Asks.Going(who.Me) is { Stroke: 120 });
        Asks.Pace([who.Me, who.Pal], 2.2f);
        Moaning(8, 0);
        Check("...nearly coming with somebody: far gone, without a thrust", Asks.Going(who.Me)!.Value.Energy > .8f, Asks.Going(who.Me));
        Named();
        Asks.Pace([who.Me, who.Pal], 2.2f, Now);
        Moaning(8, 0);
        Check("...no moan begun there's no time for before they come", Named().Count == 0 && Asks.Going(who.Me)!.Value.Energy > .8f);
        h.Call("voices.Unpace");
        h["MoanOn"] = false;
        Named();
        Moaning(10, 2f);
        Check("moans off: not heard, still felt", Named().Count == 0 && Asks.Going(who.Me)!.Value.Energy > .2f, Asks.Going(who.Me));
        h["MoanOn"] = true;
        h.Going("Dps", "dpsNow", [new object[] { who.Pal, who.Me, 2, Headless.New("DpsHole") }]);
        Later(10);
        Asks.Voices();
        Check("her mouth full: no voice out of it, his stays", Asks.VoicesKept == 1 && Asks.Going(who.Me) == null && Asks.Going(who.Pal) != null);
        h.Ask("scene", "Over");
        Later(10);
        Asks.Voices();
        Check("over: none", Asks.VoicesKept == 0);
    }
}
