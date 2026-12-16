using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace GrabbySlappy;

// Sound demos (/slappy sound demo): sets of sounds to try on parts of a DPS that have none yet, or to try instead -
// strokes in and out of a hole or between the breasts, the way in, pulling out, a hand stroking, throbs as it comes, a
// heartbeat. Each set off till ticked, with its own loudness and how far from the camera it's heard (the wet ones only
// close up). Their files are your own, in the plugin's config folder (SoundDemo\<set>.ogg and .txt) - none in the plugin.
public sealed partial class Plugin {
    internal enum DemoWhen { PushIn, PullBack, EveryStroke, GoesIn, PullsOut, ClimaxThrob, Heartbeat }
    internal static readonly string[] DemoWhenNames = { "Each push in", "Each pull back", "Every stroke, both ways", "Going in", "Pulling out", "Each throb, coming", "Heartbeat, coming" };
    internal const int DemoHoles = 1, DemoTits = 2, DemoHands = 4, DemoMouth = 8, DemoFingers = 16;
    internal static readonly string[] DemoWhereNames = { "Holes", "Breasts", "Hands", "Mouth", "Fingering" };

    /// <summary>One set: its file's name, what it's called, where it's listed, when and where it plays by default, how far
    /// off it's heard, and how many of its first variations go by speed (slowest first; 0: none do).</summary>
    internal sealed record DemoSound(string Id, string Label, int Section, DemoWhen When, int Where, float Far, int BySpeed = 0);
    internal static readonly string[] DemoSections = { "In and out - holes, breasts", "Stroking", "Coming", "Fingering" };
    internal static readonly DemoSound[] DemoSounds = {
        new("wet_insert", "Wet push in", 0, DemoWhen.PushIn, DemoHoles | DemoTits, 4f),
        new("wet_squelch", "Wet squelch", 0, DemoWhen.PullBack, DemoHoles | DemoTits, 4f),
        new("slide_inout", "Slide in and out", 0, DemoWhen.EveryStroke, DemoHoles, 4f),
        new("flesh_inout", "Wet slide in and out", 0, DemoWhen.EveryStroke, DemoHoles, 4f),
        new("fluid", "Fluid strokes", 0, DemoWhen.EveryStroke, DemoHoles, 4f, 2),
        new("gape", "Gape", 0, DemoWhen.PullsOut, DemoHoles, 4f),
        new("gape_pull", "Pull out", 0, DemoWhen.PullsOut, DemoHoles, 4f),
        new("tits_stroke", "Titjob strokes", 0, DemoWhen.EveryStroke, DemoTits, 4f),
        new("tits_lubed", "Lubed titjob", 0, DemoWhen.EveryStroke, DemoTits, 4f),
        new("squishy_strokes", "Squishy strokes", 1, DemoWhen.EveryStroke, DemoHands, 3f),
        new("skin_fast", "Skin slides (fast)", 1, DemoWhen.EveryStroke, DemoHands, 3f),
        new("skin_faster", "Skin slides (faster)", 1, DemoWhen.EveryStroke, DemoHands, 3f),
        new("hj_slow", "Handjob (slow)", 1, DemoWhen.EveryStroke, DemoHands, 3f),
        new("hj_normal", "Handjob (normal)", 1, DemoWhen.EveryStroke, DemoHands, 3f),
        new("hj_fast", "Handjob (fast)", 1, DemoWhen.EveryStroke, DemoHands, 3f),
        new("hj_faster", "Handjob (faster)", 1, DemoWhen.EveryStroke, DemoHands, 3f),
        new("hj_fastest", "Handjob (fastest, sloppy)", 1, DemoWhen.EveryStroke, DemoHands, 3f),
        new("hj_cut", "Handjob (cut from long takes)", 1, DemoWhen.EveryStroke, DemoHands, 3f, 3),
        new("rubbing", "Rubbing", 1, DemoWhen.EveryStroke, DemoHands, 3f, 3),
        new("throb", "Throbs", 2, DemoWhen.ClimaxThrob, DemoHoles | DemoTits | DemoHands | DemoMouth, 4f),
        new("balls_heartbeat", "Balls heartbeat", 2, DemoWhen.Heartbeat, 0, 30f, 3),   // (in your ears: no distance)
        new("heartbeat", "Heartbeat", 2, DemoWhen.Heartbeat, 0, 30f),
        new("finger_short", "Fingering", 3, DemoWhen.EveryStroke, DemoFingers, 3f),
        new("finger_cut", "Fingering (cut from long takes)", 3, DemoWhen.EveryStroke, DemoFingers, 3f, 2),
        new("grinding", "Grinding", 3, DemoWhen.EveryStroke, DemoFingers, 3f, 2),
        new("soft_rubbing", "Soft rubbing", 3, DemoWhen.EveryStroke, DemoFingers, 3f),
        new("dyn_wet", "Wet, building", 3, DemoWhen.EveryStroke, DemoFingers, 3f),
        new("wet_rough", "Wet and rough", 3, DemoWhen.EveryStroke, DemoFingers, 3f),
        new("squish", "Squish", 3, DemoWhen.EveryStroke, DemoFingers, 3f),
    };

    /// <summary>A set's files, read: each take, its variation (0..) and which way it goes (0 either, 1 in, 2 out).</summary>
    private sealed class DemoTakes {
        public string[] Sets = { string.Empty };
        public readonly List<(float[] Clip, int Set, int Way)> Takes = new();
        public int Last = -1;
    }

    private readonly ConcurrentDictionary<string, DemoTakes?> demoLoaded = new();   // (null: being read, or not there)
    private readonly ConcurrentQueue<(float[] Clip, Vector3? At, float Volume, float Far, bool Fx)> demoQueue = new();
    private readonly Random demoRandom = new();
    private readonly object demoPick = new();

    internal string DemoFolder => Path.Combine(Interface.GetPluginConfigDirectory(), "SoundDemo");

    private SoundDemoSet DemoSetOf(DemoSound sound) {
        mainConfig.SoundDemo ??= new();
        if(!mainConfig.SoundDemo.TryGetValue(sound.Id, out var set) || set == null) mainConfig.SoundDemo[sound.Id] = set = new SoundDemoSet { Far = sound.Far };
        return set;
    }

    private DemoWhen DemoWhenOf(DemoSound sound, SoundDemoSet set) => set.When >= 0 && set.When < DemoWhenNames.Length ? (DemoWhen)set.When : sound.When;
    private static int DemoWhereOf(DemoSound sound, SoundDemoSet set) => set.Where >= 0 ? set.Where : sound.Where;

    /// <summary>A set's files: read (in the background, the first time it's wanted) - null till they are, or if they aren't there.</summary>
    private DemoTakes? DemoTakesOf(DemoSound sound) {
        if(demoLoaded.TryGetValue(sound.Id, out var known)) return known;
        demoLoaded[sound.Id] = null;
        var folder = DemoFolder;
        Task.Run(() => {
            try {
                float[] all;
                string[] lines;
                if(sound.Id.StartsWith("res:", StringComparison.Ordinal)) {
                    // (one of the plugin's own: in the dll)
                    var name = sound.Id[4..];
                    using var stream = typeof(Plugin).Assembly.GetManifestResourceStream($"GrabbySlappy.Sounds.{name}.ogg");
                    using var listStream = typeof(Plugin).Assembly.GetManifestResourceStream($"GrabbySlappy.Sounds.{name}.txt");
                    if(stream == null || listStream == null) return;
                    all = OggSamples(stream);
                    using var reader = new StreamReader(listStream);
                    lines = reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
                } else {
                    var ogg = Path.Combine(folder, sound.Id + ".ogg");
                    var list = Path.Combine(folder, sound.Id + ".txt");
                    if(!File.Exists(ogg) || !File.Exists(list)) return;
                    using(var stream = File.OpenRead(ogg)) all = OggSamples(stream);
                    lines = File.ReadAllLines(list);
                }
                var takes = new DemoTakes();
                foreach(var raw in lines) {
                    var line = raw.TrimEnd('\r');
                    var parts = line.Split('\t');
                    if(parts.Length >= 2 && parts[0] == "sets") { takes.Sets = parts[1..]; continue; }
                    if(parts.Length < 4 || !int.TryParse(parts[0], out var start) || !int.TryParse(parts[1], out var length) ||
                       !int.TryParse(parts[2], out var setIndex) || !int.TryParse(parts[3], out var way)) continue;
                    if(start < 0 || length <= 0 || start + length > all.Length) continue;
                    takes.Takes.Add((all[start..(start + length)], setIndex, way));
                }
                if(takes.Takes.Count > 0) demoLoaded[sound.Id] = takes;
            } catch(Exception ex) { Log.Warning($"[sound demo] {sound.Id}: {ex.Message}"); }
        });
        return null;
    }

    /// <summary>Its files read again (new ones put in the folder).</summary>
    internal void DemoReload() => demoLoaded.Clear();

    /// <summary>One of a set's takes played - its variation as picked (or by <paramref name="speed"/>, 0 slow .. 1 fast),
    /// going <paramref name="way"/> where it has takes for that (0 either, 1 in, 2 out).</summary>
    private void DemoPlay(DemoSound sound, SoundDemoSet set, Vector3? at, float loud, float speed, int way) {
        if(DemoTake(sound, set, speed, way) is { } clip)
            demoQueue.Enqueue((clip, at, Math.Clamp(set.Volume, 0f, 2f) * loud, Math.Clamp(set.Far, 0.5f, 40f), config.RoomEcho));
    }

    /// <summary>One of a set's takes, picked (null: not read yet).</summary>
    private float[]? DemoTake(DemoSound sound, SoundDemoSet set, float speed, int way) {
        if(DemoTakesOf(sound) is not { } takes) return null;
        var count = takes.Sets.Length;
        int pick;
        if(set.Variant >= 0 && set.Variant < count) pick = set.Variant;
        else if(sound.BySpeed > 1) pick = Math.Clamp((int)MathF.Round(Math.Clamp(speed, 0f, 1f) * (Math.Min(sound.BySpeed, count) - 1)), 0, count - 1);
        else pick = 0;
        float[] clip;
        lock(demoPick) {
            var choices = new List<int>();
            for(var i = 0; i < takes.Takes.Count; i++) if(takes.Takes[i].Set == pick && (way == 0 || takes.Takes[i].Way == 0 || takes.Takes[i].Way == way)) choices.Add(i);
            if(choices.Count == 0) for(var i = 0; i < takes.Takes.Count; i++) if(takes.Takes[i].Set == pick) choices.Add(i);
            if(choices.Count == 0) return null;
            var take = choices[demoRandom.Next(choices.Count)];
            if(choices.Count > 1 && take == takes.Last) take = choices[(choices.IndexOf(take) + 1) % choices.Count];
            takes.Last = take;
            clip = takes.Takes[take].Clip;
        }
        return clip;
    }

    /// <summary>Something happened: every set that's on and plays then, there, played.</summary>
    private void DemoEvent(DemoWhen when, int where, Vector3? at, float loud, float speed, int way, (nint On, int Which)? hole = null) {
        if(!config.Enabled || !config.SoundDps || soundBroken) return;
        DpsSoundEvent(when, where, at, loud, way, hole);
        if(mainConfig.SoundDemo is not { Count: > 0 } sets) return;
        foreach(var sound in DemoSounds) {
            if(!sets.TryGetValue(sound.Id, out var set) || set is not { On: true }) continue;
            var plays = DemoWhenOf(sound, set);
            // (every stroke: either way - pushing in, pulling back)
            if(plays != when && !(plays == DemoWhen.EveryStroke && when is DemoWhen.PushIn or DemoWhen.PullBack)) continue;
            if(when != DemoWhen.Heartbeat && (DemoWhereOf(sound, set) & where) == 0) continue;
            DemoPlay(sound, set, at, loud, speed, way);
        }
    }

    // ---------------------------------------------------------------- what's happening (the bone update)

    private sealed class DemoThrust {
        public float FarWas = float.NaN, Turned, InsideWas;
        public int Way;              // (1 going in, 2 coming back, 0 not yet known)
        public double PushedAt, Seen;
        public float Rate;           // (strokes a minute, eased)
    }
    private readonly Dictionary<(nint From, nint On), DemoThrust> demoThrusts = new();
    // (where a shaft was last in something - its throbs there, as it comes)
    private readonly Dictionary<nint, (Vector3 At, int Where, double When, nint On, int Which)> demoShaftAt = new();

    private static int DemoWhereOfSpot(int which) => which switch { 2 => DemoMouth, DpsTits => DemoTits, DpsLeftHand or DpsRightHand => DemoHands, _ => DemoHoles };

    /// <summary>(The bone update, each shaft in a spot, every frame) how far its base is from the opening against how long
    /// it is: going in, coming back, all the way out.</summary>
    private void DemoThrustNote(nint from, nint on, int which, float far, float length, float weight, Vector3 holeAt) {
        if(!float.IsFinite(far) || !float.IsFinite(length) || length < 0.01f) return;
        var now = clock.Elapsed.TotalSeconds;
        var where = DemoWhereOfSpot(which);
        if(demoShaftAt.Count > 32) demoShaftAt.Clear();
        demoShaftAt[from] = (holeAt, where, now, on, which);
        if(!demoThrusts.TryGetValue((from, on), out var t) || now - t.Seen > 1.0) {
            if(demoThrusts.Count > 32) demoThrusts.Clear();
            demoThrusts[(from, on)] = t = new DemoThrust { FarWas = far, Turned = far, InsideWas = length - far, Seen = now };
            return;
        }
        var dt = (float)Math.Max(now - t.Seen, 0.001);
        t.Seen = now;
        if(weight < 0.5f || !(DpsSoundHeard(on) || DpsSoundHeard(from))) { t.FarWas = far; t.Turned = far; t.InsideWas = length - far; return; }
        var inside = length - far;
        var speed = MathF.Abs(far - t.FarWas) / dt;
        var loud = Math.Clamp(0.65f + speed * 0.6f, 0.65f, 1.2f);
        var bySpeed = Math.Clamp((t.Rate - 40f) / 120f, 0f, 1f);
        // (in and out: the tip past the opening, or back out of it)
        if(t.InsideWas <= 0.003f && inside > 0.003f) DemoEvent(DemoWhen.GoesIn, where, holeAt, loud, bySpeed, 1, (on, which));
        if(t.InsideWas > 0.01f && inside <= 0f) DemoEvent(DemoWhen.PullsOut, where, holeAt, loud, bySpeed, 2, (on, which));
        // (turned round - a few millimetres the other way: pushing in, or pulling back)
        const float Turn = 0.004f;
        if(t.Way != 1 && far < t.Turned - Turn) {
            t.Way = 1;
            if(t.PushedAt > 0) { var gap = now - t.PushedAt; if(gap > 0.15 && gap < 4) t.Rate = t.Rate <= 0 ? (float)(60 / gap) : t.Rate + ((float)(60 / gap) - t.Rate) * 0.4f; }
            t.PushedAt = now;
            if(inside > -0.03f) DemoEvent(DemoWhen.PushIn, where, holeAt, loud, bySpeed, 1, (on, which));
        } else if(t.Way != 2 && far > t.Turned + Turn) {
            t.Way = 2;
            if(inside > 0f) DemoEvent(DemoWhen.PullBack, where, holeAt, loud, bySpeed, 2, (on, which));
        }
        if(t.Way == 1) t.Turned = MathF.Min(t.Turned, far); else if(t.Way == 2) t.Turned = MathF.Max(t.Turned, far); else t.Turned = far;
        t.FarWas = far;
        t.InsideWas = inside;
    }

    private sealed class DemoStroke { public float GripWas = float.NaN, Turned; public int Way; public double Seen; }
    private readonly Dictionary<HandHold, DemoStroke> demoStrokes = new();

    /// <summary>(The bone update, each stroking hand, every frame) up and down the shaft: each turn a stroke. Down to the
    /// base: "in"; up to the tip: "out".</summary>
    private void DemoStrokeNote(HandHold hold) {
        if(hold.Finger || !float.IsFinite(hold.GripT)) return;
        var now = clock.Elapsed.TotalSeconds;
        if(demoShaftAt.Count > 32) demoShaftAt.Clear();
        demoShaftAt[hold.Actor] = (hold.GripPointWorld, DemoHands, now, 0, -1);
        if(!demoStrokes.TryGetValue(hold, out var s) || now - s.Seen > 1.0) {
            if(demoStrokes.Count > 16) demoStrokes.Clear();
            demoStrokes[hold] = s = new DemoStroke { GripWas = hold.GripT, Turned = hold.GripT, Seen = now };
            return;
        }
        s.Seen = now;
        var grip = hold.GripT;
        if(!DpsSoundHeard(hold.Actor)) { s.GripWas = grip; s.Turned = grip; return; }
        var bySpeed = Math.Clamp((hold.StrokeSpeed - 30f) / 120f, 0f, 1f);
        var loud = Math.Clamp(0.7f + hold.StrokeSpeed / 300f, 0.7f, 1.15f);
        const float Turn = 0.03f;
        if(s.Way != 1 && grip < s.Turned - Turn) { s.Way = 1; DemoEvent(DemoWhen.PushIn, DemoHands, hold.GripPointWorld, loud, bySpeed, 1); }
        else if(s.Way != 2 && grip > s.Turned + Turn) { s.Way = 2; DemoEvent(DemoWhen.PullBack, DemoHands, hold.GripPointWorld, loud, bySpeed, 2); }
        if(s.Way == 1) s.Turned = MathF.Min(s.Turned, grip); else if(s.Way == 2) s.Turned = MathF.Max(s.Turned, grip); else s.Turned = grip;
        s.GripWas = grip;
    }

    private readonly Dictionary<HandHold, DemoStroke> demoFingers = new();

    /// <summary>(The bone update, each fingering hand, every frame) in and out of her - or rubbing her: each turn a stroke.
    /// Deeper: "in"; back out: "out".</summary>
    private void DemoFingerNote(HandHold hold) {
        if(!hold.Finger || !hold.Stroking || hold.Releasing || !float.IsFinite(hold.GripT)) return;
        var now = clock.Elapsed.TotalSeconds;
        if(!demoFingers.TryGetValue(hold, out var s) || now - s.Seen > 1.0) {
            if(demoFingers.Count > 16) demoFingers.Clear();
            demoFingers[hold] = s = new DemoStroke { GripWas = hold.GripT, Turned = hold.GripT, Seen = now };
            return;
        }
        s.Seen = now;
        var grip = hold.GripT;
        if(!DpsSoundHeard(hold.Actor)) { s.GripWas = grip; s.Turned = grip; return; }
        var bySpeed = Math.Clamp((hold.StrokeSpeed - 30f) / 120f, 0f, 1f);
        var loud = Math.Clamp(0.7f + hold.StrokeSpeed / 300f, 0.7f, 1.15f);
        const float Turn = 0.05f;
        var at = hold.SurfaceWorld;
        if(s.Way != 1 && grip > s.Turned + Turn) { s.Way = 1; DemoEvent(DemoWhen.PushIn, DemoFingers, at, loud, bySpeed, 1); }
        else if(s.Way != 2 && grip < s.Turned - Turn) { s.Way = 2; DemoEvent(DemoWhen.PullBack, DemoFingers, at, loud, bySpeed, 2); }
        if(s.Way == 1) s.Turned = MathF.Max(s.Turned, grip); else if(s.Way == 2) s.Turned = MathF.Min(s.Turned, grip); else s.Turned = grip;
        s.GripWas = grip;
    }

    private double demoMyClimax = -1;
    private int demoMyThrobs;
    private readonly Dictionary<(nint, double), int> demoOtherThrobs = new();

    /// <summary>(The bone update, every frame, after the climax) the throbs of anyone coming: played where their shaft was
    /// last in something - a hole, the breasts, a hand, a mouth.</summary>
    private void SoundDemoTick() {
        var now = clock.Elapsed.TotalSeconds;
        void Throbs(nint who, double startedAt, ref int done) {
            var t = now - startedAt;
            var due = 0;
            while(due < ClimaxPulses.Length && t >= ClimaxPulses[due]) due++;
            if(due <= done) return;
            done = due;
            if(!DpsSoundHeard(who)) return;
            if(!demoShaftAt.TryGetValue(who, out var spot) || now - spot.When > 1.5) {
                // (in nothing - coming on their own: at the tip)
                if(!PenisTipWorld(who, false, out var tip, out _)) return;
                DemoEvent(DemoWhen.ClimaxThrob, DemoHands, tip, 1f, 0.5f, 0);
                return;
            }
            DemoEvent(DemoWhen.ClimaxThrob, spot.Where, spot.At, 1f, 0.5f, 0, spot.On != 0 ? (spot.On, spot.Which) : null);
        }
        if(SelfActor() is { } me && ClimaxOn) {
            if(demoMyClimax != climaxAt) { demoMyClimax = climaxAt; demoMyThrobs = 0; }
            Throbs(me.Address, climaxAt, ref demoMyThrobs);
        }
        foreach(var o in otherClimaxes) {
            if(now - o.At > ClimaxLength) continue;
            demoOtherThrobs.TryGetValue((o.Actor, o.At), out var done);
            Throbs(o.Actor, o.At, ref done);
            if(demoOtherThrobs.Count > 16) demoOtherThrobs.Clear();
            demoOtherThrobs[(o.Actor, o.At)] = done;
        }
    }

    private double demoBeatNext;

    /// <summary>(Every frame, UI) the heartbeat sets: as you come - quickening through the climax sequence, pounding as
    /// you come, slowing as you rest; alone (the heart's Cum, or coming as you're taken), while you come and a little after.</summary>
    private void SoundDemoBeat() {
        // (only the climax you started - not coming alone, not one you're watching; only you hear it, in your ears)
        if(SelfLalafell) return;
        var now = clock.Elapsed.TotalSeconds;
        double t, build = 0, came = 0, rest = 0;
        if(SequenceOn && !SequenceWatching) {
            t = now - seqAt;
            var i = 0;
            for(; i < TestSequence.Length && TestSequence[i].Mode != 2; i++) build += TestSequence[i].Length;
            if(i < TestSequence.Length) came = TestSequence[i].Length;
            if(i + 1 < TestSequence.Length) rest = TestSequence[i + 1].Length;
        } else if(SoloSeqOn) {
            // (fingering yourself, the heart pressed: your own climax - SoloClimax.cs)
            t = now - soloMine.At;
            build = SoloBuild; came = SoloCome; rest = SoloRest;
        } else return;
        if(t > build + came + rest) return;
        float gap, loud;
        if(t < build) { var k = (float)(t / Math.Max(build, 0.1)); gap = (float)(BeatCalm + (BeatFast - BeatCalm) * k); loud = 0.55f + 0.45f * k; }
        else if(t < build + came) { gap = (float)BeatFast * 0.95f; loud = 1f; }
        else { var k = (float)((t - build - came) / Math.Max(rest, 0.1)); gap = (float)(BeatFast + (BeatSlow - BeatFast) * k); loud = 1f - 0.85f * k; }
        if(t < 0.05) demoBeatNext = now;
        if(now < demoBeatNext) return;
        var bySpeed = Math.Clamp((float)((BeatSlow - gap) / (BeatSlow - BeatFast)), 0f, 1f);
        DemoEvent(DemoWhen.Heartbeat, 0, null, loud, bySpeed, 0);
        demoBeatNext = now + gap * (0.95 + 0.1 * demoRandom.NextDouble());
    }

    // ---------------------------------------------------------------- the window

    internal Window soundDemoWindow = null!;

    private sealed class SoundDemoWindow : Window {
        private readonly Plugin plugin;

        public SoundDemoWindow(Plugin plugin) : base("Sound demos###GrabbySlappySoundDemo", ImGuiWindowFlags.NoCollapse) {
            this.plugin = plugin;
            Size = new Vector2(560, 640);
            SizeCondition = ImGuiCond.FirstUseEver;
        }

        public override void Draw() {
            var config = plugin.mainConfig;
            var changed = false;
            ImGui.TextWrapped("Sounds to try. Each is off till ticked. They play from what's on screen and only get as far as you set from the camera.");
            if(!config.SoundDps) ImGui.TextColored(new Vector4(1f, 0.6f, 0.3f, 1f), "DPS sounds are off (Settings, Sound) - none of these play.");
            var found = 0;
            foreach(var sound in DemoSounds) if(File.Exists(Path.Combine(plugin.DemoFolder, sound.Id + ".ogg"))) found++;
            ImGui.TextDisabled($"Files found: {found} of {DemoSounds.Length}");
            ImGui.SameLine();
            if(ImGui.SmallButton("Read again##demoreload")) plugin.DemoReload();
            ImGui.SameLine();
            if(ImGui.SmallButton("Open folder##demofolder")) {
                try {
                    Directory.CreateDirectory(plugin.DemoFolder);
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = plugin.DemoFolder, UseShellExecute = true });
                } catch(Exception) { }
            }
            ImGui.SameLine();
            if(ImGui.SmallButton("All off##demoalloff") && config.SoundDemo != null) { foreach(var s in config.SoundDemo.Values) if(s != null) s.On = false; changed = true; }
            ImGui.Separator();
            ImGui.PushItemWidth(ImGui.GetFontSize() * 9f);
            for(var section = 0; section < DemoSections.Length; section++) {
                if(!ImGui.CollapsingHeader($"{DemoSections[section]}##demosection{section}", ImGuiTreeNodeFlags.DefaultOpen)) continue;
                foreach(var sound in DemoSounds) {
                    if(sound.Section != section) continue;
                    ImGui.PushID(sound.Id);
                    var set = plugin.DemoSetOf(sound);
                    var takes = plugin.DemoTakesOf(sound);
                    var there = File.Exists(Path.Combine(plugin.DemoFolder, sound.Id + ".ogg"));
                    if(!there) ImGui.BeginDisabled();
                    changed |= ImGui.Checkbox(sound.Label, ref set.On);
                    ImGui.SameLine();
                    if(ImGui.SmallButton("Play")) plugin.DemoTest(sound, set);
                    if(!there) ImGui.EndDisabled();
                    ImGui.SameLine();
                    ImGui.TextDisabled(!there ? "(no file)" : takes == null ? "(reading...)" : $"({takes.Takes.Count} takes)");
                    ImGui.Indent();
                    var volume = set.Volume * 100f;
                    if(ImGui.SliderFloat("Volume", ref volume, 0f, 200f, "%.0f%%")) { set.Volume = volume / 100f; changed = true; }
                    if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) { set.Volume = 1f; changed = true; }
                    ImGui.SameLine();
                    changed |= ImGui.SliderFloat("Heard within", ref set.Far, 0.5f, 40f, "%.1f m");
                    if(ImGui.IsItemHovered()) ImGui.SetTooltip("How far from the camera it's still heard - full up to a quarter of that, fading out to it.");
                    // (when, and where)
                    var when = (int)plugin.DemoWhenOf(sound, set);
                    if(ImGui.Combo("When", ref when, DemoWhenNames, DemoWhenNames.Length)) { set.When = when == (int)sound.When ? -1 : when; changed = true; }
                    if((DemoWhen)when != DemoWhen.Heartbeat) {
                        var where = DemoWhereOf(sound, set);
                        for(var i = 0; i < DemoWhereNames.Length; i++) {
                            ImGui.SameLine();
                            var on = (where & (1 << i)) != 0;
                            if(ImGui.Checkbox(DemoWhereNames[i], ref on)) {
                                where = on ? where | (1 << i) : where & ~(1 << i);
                                set.Where = where == sound.Where ? -1 : where;
                                changed = true;
                            }
                        }
                    }
                    // (its variations: by speed, or one picked)
                    if(takes != null && takes.Sets.Length > 1) {
                        var names = new List<string>();
                        if(sound.BySpeed > 1) names.Add("By speed");
                        names.AddRange(takes.Sets);
                        var at = sound.BySpeed > 1 ? (set.Variant < 0 ? 0 : set.Variant + 1) : Math.Max(set.Variant, 0);
                        if(ImGui.Combo("Kind", ref at, names.ToArray(), names.Count)) { set.Variant = sound.BySpeed > 1 ? at - 1 : at; changed = true; }
                    }
                    ImGui.Unindent();
                    ImGui.Spacing();
                    ImGui.PopID();
                }
            }
            ImGui.PopItemWidth();
            if(changed) plugin.Save();
        }
    }

    /// <summary>The Play button: a take of it now, in your ears.</summary>
    private void DemoTest(DemoSound sound, SoundDemoSet set) {
        if(DemoTakesOf(sound) == null) return;
        DemoPlay(sound, set, null, 1f, 0.5f, 0);
    }
}

/// <summary>A sound demo's settings (Settings.SoundDemo): on, how loud, how far off it's heard, and - if changed from its
/// own - when and where it plays, and which of its kinds.</summary>
public sealed class SoundDemoSet {
    public bool On;
    public float Volume = 1f;
    public float Far = 4f;
    public int When = -1;
    public int Where = -1;
    public int Variant = -1;
}
