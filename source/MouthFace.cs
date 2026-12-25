using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// DPS into the mouth: the face goes with it - as a hand-made animation of it has it. The jaw drops a little as soon as
// it's in and opens on the deeper it goes - the whole mouth with it, lips, corners, chin and tongue (a thick one: held
// wide open the whole time, stretched right round it), the cheeks draw in each time it pulls back, and deep down the
// throat swells (wider front to back than side to side) and eases back as it comes out. The face's bones on its own
// skeleton, the throat's on the body's - written over what the game has there each frame, gone once it's out. The one
// receiving's own settings decide (DPS settings, Bulge: "Mouth opens", "Throat").
public sealed partial class Plugin {
    internal sealed class MouthState {
        public float Want;           // (how open it wants to be, 0..1, as of the last bend)
        public float Open;           // (how open it is, eased)
        public float Hollow;         // (cheeks drawn in, eased)
        public float LastIn = -1f;   // (how far in, last bend - for the pulling back)
        public float Deep, Throat;   // (how far in against all the way, 0..1 - and the throat's swell, eased)
        public float Girth = 1f;     // (how thick it is, against a usual one)
        public float ThroatShown;    // (the throat's swell as shown, eased)
        public float Pull;           // (how fast it's pulling back, m/s, smoothed)
        public double Seen;          // (the last bend)
        public float Tongue, TongueShown;   // (the tongue out, licking - Oral.cs: how far, and as shown, eased)
        public float TonguePhase;    // (...where in its wave it is, radians: the lick's own)
    }
    private readonly Dictionary<nint, MouthState> mouthStates = ByAddress.Map<MouthState>();
    private readonly WrittenOn<(hkQsTransformf Base, hkQsTransformf Result)> mouthWritten = new();
    // (each written this frame, and as it was drawn after - Customize+ & co on top: taken once the frame's rendered)
    private readonly HashSet<(nint Pose, int Bone)> mouthWrittenNow = new();
    private readonly WrittenOn<hkQsTransformf> mouthDrawn = new();
    private readonly List<(FaceWrite W, nint Pose, int Count)> faceDrawnNow = new();

    /// <summary>(Render, after the game's own - every plugin done with the bones.) The face and mouth bones we wrote this
    /// frame, as they're drawn: next frame, a bone still just so wasn't posed again by the game.</summary>
    private unsafe void RecordFacesDrawn() {
        foreach(var (w, p, count) in faceDrawnNow) {
            var pose = (hkaPose*)p;
            if(pose->ModelPose.Length < count) continue;
            var drawn = w.DrawnIn?.Length == count ? w.DrawnIn : w.DrawnIn = new hkQsTransformf[count];
            for(var i = 0; i < count; i++) drawn[i] = pose->ModelPose[i];
            w.Drawn = drawn;
            // (the head as drawn against as we posed it: its bone, or the face's root)
            if(w.ShiftBone == -2) { var head = FaceBone(pose, "j_kao"); w.ShiftBone = head >= 0 && head < count ? head : 0; }
            w.DrawnShift = Matrix4x4.Identity;
            if(w.ShiftBone < count && w.ShiftBone < w.Result.Length) {
                var posed = w.Result[w.ShiftBone];
                var shown = drawn[w.ShiftBone];
                if(posed.Rotation.W != 0 && Matrix4x4.Invert(ToMatrix(V(posed.Translation), Q(posed.Rotation), V(posed.Scale)), out var undo)) {
                    var shift = undo * ToMatrix(V(shown.Translation), Q(shown.Rotation), V(shown.Scale));
                    // (only a real move: not a redraw's garbage)
                    if(float.IsFinite(shift.M11) && shift.Translation.Length() < 0.3f) w.DrawnShift = shift;
                }
            }
        }
        faceDrawnNow.Clear();
        foreach(var key in mouthWrittenNow) {
            var pose = (hkaPose*)key.Pose;
            if(key.Bone < pose->ModelPose.Length) mouthDrawn[pose, key.Bone] = pose->ModelPose[key.Bone];
        }
        mouthWrittenNow.Clear();
    }
    private void ForgetFacesDrawn() { faceDrawnNow.Clear(); mouthWrittenNow.Clear(); }   // (it failed: these poses may be gone by the next frame)

    private const float MouthFull = 0.05f;   // (m in for the jaw to be open all the way)

    /// <summary>(From the shaft's bend, the mouth:) how far in it is now.</summary>
    private void MouthNote(nint on, float inside, float weight, float girth = 1f) {
        if(!float.IsFinite(inside)) return;
        var dt = Math.Clamp(lastDt, 0.001f, 0.1f);
        if(!mouthStates.TryGetValue(on, out var m)) {
            ByAddress.MakeRoom(mouthStates, 16, on);
            mouthStates[on] = m = new MouthState();
        }
        inside = MathF.Max(inside, 0f);
        var w = Math.Clamp(weight, 0f, 1f);
        // (open a little as soon as it's in - more the deeper; thick: wide open the whole time)
        var deep = Math.Clamp(inside / MouthFull, 0f, 1f);
        var thick = Math.Clamp((girth - 1.2f) / 0.8f, 0f, 1f);
        m.Want = (inside > 0.003f ? MathF.Max(0.75f + 0.25f * deep, thick) * Math.Clamp(inside / 0.015f, 0f, 1f) : 0f) * w;
        m.Deep = deep * w;
        m.Girth += (girth - m.Girth) * 0.2f;
        // (the throat: once it's in past the mouth - about as far again as the mouth's full)
        // (from as deep as the one with it in their mouth has the throat start, to as deep as it's all the way)
        var (throatFrom, throatTo) = ThroatDepthsFor(on);
        m.Throat = Math.Clamp((inside - throatFrom) / MathF.Max(throatTo - throatFrom, 0.01f), 0f, 1f) * w;
        if(m.LastIn >= 0f) {
            var pull = (m.LastIn - inside) / dt;   // (+: coming out)
            m.Pull += (pull - m.Pull) * (1 - MathF.Exp(-dt * 12f));
        }
        m.LastIn = inside;
        m.Tongue = 0f;   // (a shaft in it: no tongue out)
        m.Seen = clock.Elapsed.TotalSeconds;
    }

    private bool MouthOpensFor(nint actor) => MineFor(actor) ? config.MouthOpens : StyleFor(actor)?.MouthOpens ?? (!PairSentNone(actor) && config.MouthOpens);
    private float ThroatFor(nint actor) {
        if(MineFor(actor)) return config.ThroatOn ? Math.Clamp(config.ThroatStrength, 0f, 3f) : 0f;
        return StyleFor(actor) is { Throat: { } theirs } ? theirs : !PairSentNone(actor) && config.ThroatOn ? Math.Clamp(config.ThroatStrength, 0f, 3f) : 0f;
    }

    internal const float ThroatDeepest = 0.4f;

    private (float From, float To) ThroatDepthsFor(nint actor) {
        var (from, to) = MineFor(actor) ? (config.ThroatDepthFrom, config.ThroatDepthTo) : StyleFor(actor)?.ThroatDepth ?? (config.ThroatDepthFrom, config.ThroatDepthTo);
        from = Math.Clamp(from, 0f, ThroatDeepest);
        return (from, MathF.Max(Math.Clamp(to, 0f, ThroatDeepest), from + 0.01f));
    }

    private (bool Sucks, bool Gags, float Volume, int Suck, int Gag, float GagVolume) BjSettingsOf(nint actor) =>
        MineFor(actor) ? (config.BjSucks, config.BjGags, config.BjVolume, config.BjSuckSound, config.BjGagSound, config.BjGagVolume) : StyleFor(actor)?.Bj ?? (false, false, 0f, 0, 0, 0f);

    // (the mouth's sounds to pick from - the first: picked by each stroke, as fast as it comes and the voice's sort)
    internal static readonly string[] BjSuckNames = { "Match the stroke", "Succ", "Wet Suck", "Suck", "Male Gag Suck #1", "Male Gag Suck #2" };
    private static readonly string[] BjSuckFamilies = { "", "suck_succ", "suck_wet", "suck_plain", "suck_male_1", "suck_male_2" };
    internal static readonly string[] BjGagNames = { "Match the stroke", "Small Gag", "Fast Gag", "Medium Gag", "Slow Gag", "Fast Glucks", "Male Gag Suck #1", "Male Gag Suck #2" };
    private static readonly string[] BjGagFamilies = { "", "gag_small", "gag_fast", "gag_medium", "gag_slow", "gag_gluck", "suck_male_1", "suck_male_2" };

    // (the sounds from a mouth: one at a time from each, a breath between)
    private readonly Dictionary<nint, (double BusyUntil, string Last)> mouthSounds = ByAddress.Map<(double BusyUntil, string Last)>();

    /// <summary>(The bone update) a stroke into a mouth turned back - as deep as it went, as fast as it came: the one
    /// giving maybe moans, and the mouth sucks - or, past where the throat starts, gags (the one with it in their mouth:
    /// their sounds, their voice's sort).</summary>
    private void MouthStroke(nint from, nint on, float speed, float inside) => mouthStrokes.Enqueue((from, on, speed, inside));
    // (inside NaN: a lick - Oral.cs)
    private readonly System.Collections.Concurrent.ConcurrentQueue<(nint From, nint On, float Speed, float Inside)> mouthStrokes = new();

    /// <summary>(UI, every frame) the strokes since: their sounds.</summary>
    private void UpdateMouthSounds() {
        var now = clock.Elapsed.TotalSeconds;
        while(mouthStrokes.TryDequeue(out var s)) {
            var prop = ToyStandInActor(s.From);   // (the test prop: no moans from it, not counted)
            if(float.IsNaN(s.Inside)) {
                // (a lick: the one licked moans, the licker's face goes with it - a wet sound now and then, as loud as the
                // licker set it; nothing counted)
                if(!prop) MoanImpact(s.From, s.On, s.Speed);
                FaceImpact(s.On, s.Speed * 0.5f);
                if(!ObjectAlive(s.On) || DrawnLalafell(s.On)) continue;
                var lickVolume = OralSetOf(s.On).LickVolume;
                if(lickVolume <= 0.001f || !DpsSoundHeard(s.On) || (mouthSounds.TryGetValue(s.On, out var licked) && now < licked.BusyUntil) || random.NextDouble() > 0.7) continue;
                var (lickFamily, lickTakes) = (KissPacks[1].Family, KissPacks[1].Takes);
                var lickName = $"{lickFamily}_{random.Next(1, lickTakes + 1)}";
                if(lickName == licked.Last && lickTakes > 1) lickName = $"{lickFamily}_{random.Next(1, lickTakes + 1)}";
                var lickLength = SoundClip(lickName) is { Length: > 0 } lickClip ? lickClip.Length / (double)SoundRate : 0.5;
                mouthSounds[s.On] = (now + Math.Min(lickLength, 0.9) + 0.05, lickName);
                ByAddress.MakeRoom(mouthSounds, 32);
                PlaySound(lickName, HeadWorld(s.On), Math.Clamp(lickVolume, 0f, 2f) * (0.85f + 0.3f * random.NextSingle()), fx: PlapSettingsOf(s.On).Echo, source: s.On, dps: true, far: HeardWithin(mainConfig.MouthFar, 10f));
                continue;
            }
            if(!prop) MoanImpact(s.From, s.On, s.Speed, Math.Clamp(s.Inside / .16f, 0, 1));
            FaceImpact(s.On, s.Speed * 0.7f);
            if(!prop && mainConfig.StatsOn && SelfActor() is { } counting) {   // (sucks: given - your mouth; received - into theirs)
                if(s.On == counting.Address) { config.StatSucksGiven++; statsUnsaved = true; }
                if(s.From == counting.Address) { config.StatSucksTaken++; statsUnsaved = true; }
            }
            if(!ObjectAlive(s.On) || DrawnLalafell(s.On)) continue;
            var (sucks, gags, suckVolume, suckPick, gagPick, gagVolume) = BjSettingsOf(s.On);
            sucks &= suckVolume > 0.001f;
            gags &= gagVolume > 0.001f;
            if((!sucks && !gags) || !DpsSoundHeard(s.On)) continue;
            if(mouthSounds.TryGetValue(s.On, out var was) && now < was.BusyUntil) continue;
            var deep = s.Inside >= ThroatDepthsFor(s.On).From;
            var gag = gags && deep && (!sucks || random.NextDouble() < 0.75);
            if(!gag && !sucks) continue;
            if(random.NextDouble() > (gag ? 0.85 : 0.7)) continue;
            string[] families;
            if(gag && gagPick > 0 && gagPick < BjGagFamilies.Length) families = new[] { BjGagFamilies[gagPick] };
            else if(!gag && suckPick > 0 && suckPick < BjSuckFamilies.Length) families = new[] { BjSuckFamilies[suckPick] };
            else if(VoiceMaleOf(s.On)) families = new[] { "suck_male_1", "suck_male_2" };
            else if(gag) families = s.Speed > 0.9f ? new[] { "gag_gluck", "gag_fast" } : s.Speed > 0.5f ? new[] { "gag_fast", "gag_medium" } : s.Speed > 0.25f ? new[] { "gag_medium", "gag_small" } : new[] { "gag_slow", "gag_small" };
            else families = s.Speed > 0.5f ? new[] { "suck_wet", "suck_plain" } : new[] { "suck_succ", "suck_wet", "suck_plain" };
            var family = families[random.Next(families.Length)];
            var takes = MoanTakes(family);
            if(takes == 0) continue;
            var name = $"{family}_{random.Next(1, takes + 1)}";
            if(name == was.Last && takes > 1) name = $"{family}_{random.Next(1, takes + 1)}";
            var length = SoundClip(name) is { Length: > 0 } clip ? clip.Length / (double)SoundRate : 0.5;
            // (a long one cut short of the next stroke: no more than most of a second over it)
            mouthSounds[s.On] = (now + Math.Min(length, 0.9) + 0.05, name);
            ByAddress.MakeRoom(mouthSounds, 32);
            PlaySound(name, HeadWorld(s.On), Math.Clamp(gag ? gagVolume : suckVolume, 0f, 2f) * (0.85f + 0.3f * random.NextSingle()), fx: PlapSettingsOf(s.On).Echo, source: s.On, far: HeardWithin(mainConfig.MouthFar, 10f));
        }
    }

    private float MouthJawFor(nint actor) => MineFor(actor) ? config.MouthJaw : StyleFor(actor)?.MouthJaw ?? config.MouthJaw;

    /// <summary>(Render, after the shafts are bent.) Each mouth with something in it - or just out - posed.</summary>
    private unsafe void ApplyMouths() {
        if(mouthStates.Count == 0) return;
        var dt = Math.Clamp(lastDt, 0.001f, 0.1f);
        var now = clock.Elapsed.TotalSeconds;
        List<nint>? gone = null;
        foreach(var (who, m) in mouthStates) {
            var fresh = now - m.Seen < 0.2;
            var want = fresh ? m.Want : 0f;
            m.Open += (want - m.Open) * (1 - MathF.Exp(-dt * (want > m.Open ? 9f : 5f)));
            var hollowWant = fresh && m.Want > 0.2f ? Math.Clamp(m.Pull / 0.25f, 0f, 1f) : 0f;
            var throatWant = fresh ? m.Throat : 0f;
            m.ThroatShown += (throatWant - m.ThroatShown) * (1 - MathF.Exp(-dt * (throatWant > m.ThroatShown ? 10f : 5f)));
            m.Hollow += (hollowWant - m.Hollow) * (1 - MathF.Exp(-dt * (hollowWant > m.Hollow ? 10f : 4f)));
            var tongueWant = fresh ? m.Tongue : 0f;
            m.TongueShown += (tongueWant - m.TongueShown) * (1 - MathF.Exp(-dt * (tongueWant > m.TongueShown ? 10f : 5f)));
            if(!fresh && m.Open < 0.003f && m.Hollow < 0.003f && m.ThroatShown < 0.003f && m.TongueShown < 0.003f) { (gone ??= new()).Add(who); continue; }
            if(!ObjectAlive(who)) { (gone ??= new()).Add(who); continue; }
            try {
                var thick = Math.Clamp((m.Girth - 1.2f) / 0.8f, 0f, 1f);
                // (the tongue out with the mouth's own face off: the jaw only ajar for it)
                var opens = MouthOpensFor(who);
                var tongue = Math.Clamp(m.TongueShown, 0f, 1f);
                if((opens || tongue > 0.003f) && !FarFromCamera(who))
                    MouthPose(who, opens ? SmoothStep(Math.Clamp(m.Open, 0f, 1f)) : 0.3f * tongue, SmoothStep(Math.Clamp(m.Hollow, 0f, 1f)), thick, tongue, m.TonguePhase);
                if(ThroatFor(who) > 0f) ThroatPose(who, SmoothStep(Math.Clamp(m.ThroatShown, 0f, 1f)) * ThroatFor(who) * (1f + 0.5f * thick));
            } catch(Exception ex) { Log.Warning($"[mouth] {ex.Message}"); }
        }
        if(gone != null) foreach(var who in gone) mouthStates.Remove(who);
    }

    /// <summary>The face's skeleton (the one with the jaw on it).</summary>
    internal static unsafe hkaPose* FacePose(nint actor, bool alternateJaw = false, [System.Runtime.CompilerServices.CallerMemberName] string reader = "") {
        if(!Presence.Has(actor, reader)) return null;
        var draw = ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)actor)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase) return null;
        var skeleton = ((CharacterBase*)draw)->Skeleton;
        if(skeleton == null || skeleton->PartialSkeletons == null) return null;
        for(var p = 1; p < skeleton->PartialSkeletonCount; p++) {
            var pose = skeleton->PartialSkeletons[p].GetHavokPose(0);
            if(pose == null || pose->Skeleton == null || pose->ModelInSync == 0) continue;
            if(FaceBone(pose, "j_f_ago") >= 0) return pose;
            if(alternateJaw && FaceBone(pose, "j_jaw") >= 0 && FaceBone(pose, "j_bero_01") >= 0) return pose;
        }
        return null;
    }

    /// <summary>A bone of this skeleton by its name (the first of it, and no other names tried). -1: it has none.</summary>
    internal static unsafe int FaceBone(hkaPose* pose, string name) {
        var rig = Skeletons.Of(pose);
        if(rig.Named is not { } named) {
            named = new();
            var bones = pose->Skeleton->Bones;
            for(var i = 0; i < bones.Length; i++) if(bones[i].Name.String is { } its) named.TryAdd(its, i);
            rig.Named = named;
        }
        return named.TryGetValue(name, out var index) ? index : -1;
    }

    /// <summary>The face's bone as the game has it now - our last write undone first if nothing's posed it since.</summary>
    private unsafe bool MouthStart(hkaPose* pose, int index, out hkQsTransformf start) {
        start = default;
        if(index < 0 || index >= pose->ModelPose.Length) return false;
        var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
        if(bone == null) return false;
        // (...or still as drawn: not posed again, but changed after us - Customize+: taken as new, its change went on twice)
        var drawnStill = mouthDrawn.Remove(pose, index, out var drawn) && Near(*bone, drawn);
        if(mouthWritten.TryGetValue(pose, index, out var was) && (SameBone(*bone, was.Result) || drawnStill)) *bone = was.Base;
        start = *bone;
        return true;
    }

    private unsafe void MouthWrite(hkaPose* pose, int index, hkQsTransformf start, hkQsTransformf result) {
        var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
        if(bone == null || !float.IsFinite(result.Translation.X) || !float.IsFinite(result.Rotation.W)) return;
        *bone = result;
        mouthWritten[pose, index] = (start, result);
        mouthWrittenNow.Add(((nint)pose, index));
    }

    // The mouth's shape, bone by bone (in the face's own directions: across to its left, up, out of the face - for a face
    // with its eyes 5 cm apart): where each bone goes and how it turns, opened round as wide as it goes - for the thickest.
    // A thinner one: the same shape, made smaller.
    private static readonly (string Bone, Vector3 Move, Quaternion Turn, Vector3 Stretch, Vector3 Shear)[] MouthShape = {
        ("j_f_ago", new(0.0000f, -0.0228f, 0.0030f), new(0.1583f, 0.0000f, 0.0000f, 0.9874f), new(0.0000f, 0.0000f, 0.0000f), new(0.0000f, 0.0000f, -0.0000f)),
        ("j_f_bero_01", new(0.0000f, -0.0205f, -0.0070f), new(0.2554f, 0.0000f, 0.0000f, 0.9668f), new(-0.1154f, -0.0995f, 0.2619f), new(0.0000f, 0.0000f, -0.0774f)),
        ("j_f_bero_02", new(0.0000f, -0.0289f, -0.0025f), new(0.1573f, 0.0000f, 0.0000f, 0.9876f), new(-0.2131f, -0.1332f, 0.5351f), new(0.0000f, 0.0000f, -0.2446f)),
        ("j_f_bero_03", new(0.0000f, -0.0362f, 0.0053f), new(0.3001f, 0.0000f, 0.0000f, 0.9539f), new(-0.0396f, 0.0220f, 0.0223f), new(0.0000f, 0.0000f, -0.0586f)),
        ("j_f_dago", new(0.0000f, -0.0223f, -0.0001f), new(0.1583f, 0.0000f, 0.0000f, 0.9874f), new(0.0000f, 0.0000f, 0.0000f), new(0.0000f, 0.0000f, -0.0000f)),
        ("j_f_dhoho_l", new(0.0279f, 0.0000f, 0.0000f), new(-0.0336f, -0.3059f, 0.2888f, 0.9066f), new(0.0260f, 0.1430f, -0.1308f), new(-0.1370f, -0.0443f, -0.0229f)),
        ("j_f_dhoho_r", new(-0.0279f, 0.0000f, 0.0000f), new(-0.0336f, 0.3059f, -0.2888f, 0.9066f), new(0.0260f, 0.1430f, -0.1308f), new(0.1370f, 0.0443f, -0.0229f)),
        ("j_f_dlip_01_l", new(0.0035f, -0.0502f, -0.0180f), new(0.1907f, -0.2882f, 0.0069f, 0.9384f), new(0.2570f, -0.1323f, -0.0076f), new(0.0068f, 0.2764f, -0.1119f)),
        ("j_f_dlip_01_r", new(-0.0035f, -0.0502f, -0.0180f), new(0.1907f, 0.2882f, -0.0069f, 0.9384f), new(0.2570f, -0.1323f, -0.0076f), new(-0.0068f, -0.2764f, -0.1119f)),
        ("j_f_dlip_02_l", new(0.0035f, -0.0517f, -0.0161f), new(0.2679f, -0.2672f, 0.0000f, 0.9257f), new(0.2360f, -0.0420f, -0.0853f), new(0.0168f, 0.2384f, -0.1485f)),
        ("j_f_dlip_02_r", new(-0.0035f, -0.0517f, -0.0161f), new(0.2679f, 0.2672f, -0.0000f, 0.9257f), new(0.2360f, -0.0420f, -0.0853f), new(-0.0168f, -0.2384f, -0.1485f)),
        ("j_f_dmlip_01_l", new(0.0092f, -0.0422f, -0.0138f), new(-0.0478f, -0.0420f, 0.1790f, 0.9818f), new(0.0574f, 0.1505f, -0.1426f), new(0.0319f, -0.1886f, 0.0295f)),
        ("j_f_dmlip_01_r", new(-0.0092f, -0.0422f, -0.0138f), new(-0.0478f, 0.0420f, -0.1790f, 0.9818f), new(0.0574f, 0.1505f, -0.1426f), new(-0.0319f, 0.1886f, 0.0295f)),
        ("j_f_dmlip_02_l", new(0.0092f, -0.0433f, -0.0121f), new(0.0918f, 0.0409f, 0.4311f, 0.8967f), new(-0.1463f, 0.6080f, -0.0697f), new(0.3635f, -0.0601f, -0.4431f)),
        ("j_f_dmlip_02_r", new(-0.0092f, -0.0433f, -0.0121f), new(0.0918f, -0.0409f, -0.4311f, 0.8967f), new(-0.1463f, 0.6080f, -0.0697f), new(-0.3635f, 0.0601f, -0.4431f)),
        ("j_f_dslip_l", new(0.0154f, -0.0300f, -0.0051f), new(-0.1046f, 0.0516f, 0.4752f, 0.8721f), new(-0.1129f, 0.7660f, 0.2805f), new(0.6139f, 0.4245f, 0.8572f)),
        ("j_f_dslip_r", new(-0.0154f, -0.0300f, -0.0051f), new(-0.1046f, -0.0516f, -0.4752f, 0.8721f), new(-0.1129f, 0.7660f, 0.2805f), new(-0.6139f, -0.4245f, 0.8572f)),
        ("j_f_hagukidn", new(0.0000f, -0.0397f, -0.0113f), new(0.1583f, 0.0000f, 0.0000f, 0.9874f), new(0.0000f, 0.0000f, 0.0000f), new(0.0000f, 0.0000f, -0.0000f)),
        ("j_f_hagukiup", new(0.0000f, 0.0093f, 0.0004f), new(0.0000f, 0.0000f, 0.0000f, 1.0000f), new(-0.0000f, -0.0000f, -0.0000f), new(0.0000f, 0.0000f, 0.0000f)),
        ("j_f_shoho_l", new(0.0163f, -0.0120f, 0.0042f), new(-0.0425f, 0.1657f, 0.2685f, 0.9480f), new(-0.0937f, 0.2719f, -0.1048f), new(-0.1625f, -0.0495f, 0.0848f)),
        ("j_f_shoho_r", new(-0.0163f, -0.0120f, 0.0042f), new(-0.0425f, -0.1657f, -0.2685f, 0.9480f), new(-0.0937f, 0.2719f, -0.1048f), new(0.1625f, 0.0495f, 0.0848f)),
        ("j_f_ulip_01_l", new(0.0035f, 0.0071f, 0.0113f), new(-0.0646f, -0.1109f, -0.0378f, 0.9910f), new(0.3717f, -0.1817f, -0.0984f), new(-0.0339f, 0.1147f, -0.0101f)),
        ("j_f_ulip_01_r", new(-0.0035f, 0.0071f, 0.0113f), new(-0.0646f, 0.1109f, 0.0378f, 0.9910f), new(0.3717f, -0.1817f, -0.0984f), new(0.0339f, -0.1147f, -0.0101f)),
        ("j_f_ulip_02_l", new(0.0035f, 0.0071f, 0.0113f), new(-0.0926f, -0.1027f, -0.0409f, 0.9895f), new(0.4453f, -0.2212f, -0.0995f), new(-0.0426f, 0.1237f, -0.0073f)),
        ("j_f_ulip_02_r", new(-0.0035f, 0.0071f, 0.0113f), new(-0.0926f, 0.1027f, 0.0409f, 0.9895f), new(0.4453f, -0.2212f, -0.0995f), new(0.0426f, -0.1237f, -0.0073f)),
        ("j_f_umlip_01_l", new(0.0096f, 0.0038f, 0.0076f), new(-0.1100f, -0.1516f, 0.0575f, 0.9806f), new(0.0762f, 0.0560f, -0.1177f), new(-0.0023f, -0.0468f, -0.0180f)),
        ("j_f_umlip_01_r", new(-0.0096f, 0.0038f, 0.0076f), new(-0.1100f, 0.1516f, -0.0575f, 0.9806f), new(0.0762f, 0.0560f, -0.1177f), new(0.0023f, 0.0468f, -0.0180f)),
        ("j_f_umlip_02_l", new(0.0096f, 0.0038f, 0.0074f), new(-0.1618f, -0.2410f, -0.0299f, 0.9565f), new(0.3614f, -0.2170f, -0.0572f), new(-0.0648f, -0.0055f, 0.0262f)),
        ("j_f_umlip_02_r", new(-0.0096f, 0.0038f, 0.0074f), new(-0.1618f, 0.2410f, 0.0299f, 0.9565f), new(0.3614f, -0.2170f, -0.0572f), new(0.0648f, 0.0055f, 0.0262f)),
        ("j_f_uslip_l", new(0.0159f, -0.0020f, 0.0029f), new(0.0555f, 0.2757f, -0.5263f, 0.8024f), new(-0.0230f, 1.1333f, -0.0821f), new(-0.9338f, 0.2919f, -0.3628f)),
        ("j_f_uslip_r", new(-0.0159f, -0.0020f, 0.0029f), new(0.0555f, -0.2757f, 0.5263f, 0.8024f), new(-0.0230f, 1.1333f, -0.0821f), new(0.9338f, -0.2919f, -0.3628f)),
    };

    // The tongue out, licking: each of its bones moved this far (m, the shape's left / up / out) - all the way out: the
    // whole tongue slid out together, as a lick animation has it (up a little: the shape, ajar for a lick, has it lower).
    private static readonly (string Bone, Vector3 By)[] TongueOut = {
        ("j_f_bero_01", new(0f, 0.0045f, 0.027f)),
        ("j_f_bero_02", new(0f, 0.0042f, 0.0265f)),
        ("j_f_bero_03", new(0f, 0.0042f, 0.0265f)),
    };
    // (licking: the tongue's middle and tip turned down from the face this far, degrees - waved this far either way with
    // each lick, the tip that far behind the middle; as a lick animation has them)
    private const float TongueDown = 19f, TongueWaveMid = 13f, TongueWaveTip = 22f, TongueTipLag = 35f;

    /// <summary>The throat swelled (the neck bone widened across - more front to back than side to side, as the animation
    /// has it), the skin there pushed out round what's in it.</summary>
    private unsafe void ThroatPose(nint actor, float swell) {
        if(swell < 0.002f) return;
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0) return;
        var body = HandBody(actor);
        int neck = BoneIndex(body, pose, "j_kubi"), head = BoneIndex(body, pose, "j_kao");
        if(neck < 0 || !MouthStart(pose, neck, out var s)) return;
        // (its own axes: the one along the neck left; of the other two, the one facing forward swells the more)
        var turn = Quaternion.Normalize(new Quaternion(s.Rotation.X, s.Rotation.Y, s.Rotation.Z, s.Rotation.W));
        var back = Quaternion.Inverse(turn);
        var along = head >= 0 ? SafeNormal(Vector3.Transform(ToVector(pose->ModelPose[head].Translation) - ToVector(s.Translation), back), Vector3.UnitX) : Vector3.UnitX;
        var forward = SafeNormal(Vector3.Transform(Vector3.UnitZ, back), Vector3.UnitZ);
        var a = new[] { MathF.Abs(along.X), MathF.Abs(along.Y), MathF.Abs(along.Z) };
        var length = a[0] >= a[1] && a[0] >= a[2] ? 0 : a[1] >= a[2] ? 1 : 2;
        var f = new[] { MathF.Abs(forward.X), MathF.Abs(forward.Y), MathF.Abs(forward.Z) };
        f[length] = -1;
        var front = f[0] >= f[1] && f[0] >= f[2] ? 0 : f[1] >= f[2] ? 1 : 2;
        var grow = new[] { 1f, 1f, 1f };
        for(var i = 0; i < 3; i++) if(i != length) grow[i] = 1f + swell * (i == front ? 0.54f : 0.35f);
        var r = s;
        r.Scale.X *= grow[0]; r.Scale.Y *= grow[1]; r.Scale.Z *= grow[2];
        MouthWrite(pose, neck, s, r);
    }

    private double mouthRingLogAt;

    private unsafe void MouthPose(nint actor, float open, float hollow, float thick = 0f, float tongue = 0f, float phase = float.NaN) => MouthPose(actor, open, hollow, thick, true, out _, tongue, phase);

    /// <summary>The middle of the mouth, opened as wide as it'll go round this one (model space) - where the shaft goes in.</summary>
    private bool MouthMiddle(nint actor, out Vector3 middle) {
        var thick = mouthStates.TryGetValue(actor, out var m) ? Math.Clamp((m.Girth - 1.2f) / 0.8f, 0f, 1f) : 0f;
        return MouthPose(actor, 1f, 0f, thick, false, out middle);
    }

    /// <summary>The mouth posed (<paramref name="write"/>: false - only worked out); <paramref name="middle"/>: the middle
    /// of the lips as they'd be; <paramref name="tongue"/>: how far the tongue's out (licking, 0..1); <paramref name="phase"/>:
    /// where in its wave it is (radians - NaN: not waved).</summary>
    private unsafe bool MouthPose(nint actor, float open, float hollow, float thick, bool write, out Vector3 middle, float tongue = 0f, float phase = float.NaN) {
        middle = default;
        var pose = FacePose(actor);
        if(pose == null) return false;
        var parents = pose->Skeleton->ParentIndices;
        var count = Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length);
        var rig = Skeletons.Of(pose);
        if(rig.MouthRows is not { } rows) {
            rows = new int[MouthShape.Length];
            for(var k = 0; k < rows.Length; k++) rows[k] = FaceBone(pose, MouthShape[k].Bone);
            rig.MouthRows = rows;
        }
        int cheekL = FaceBone(pose, "j_f_hoho_l"), cheekR = FaceBone(pose, "j_f_hoho_r");
        using var lent1 = Spare.Map(out Dictionary<int, int> row);
        for(var k = 0; k < rows.Length; k++) if(rows[k] >= 0 && rows[k] < count) row[rows[k]] = k;
        if(row.Count == 0) return false;
        // (the rest that hangs on a moved bone goes with it)
        using var lentFollow = Spare.List(out List<(int Bone, int Lead)> follow);
        for(var i = 0; i < count; i++) {
            if(row.ContainsKey(i)) continue;
            for(var p = i < parents.Length ? parents[i] : -1; p >= 0 && p < parents.Length; p = parents[p])
                if(row.ContainsKey(p)) { follow.Add((i, p)); break; }
        }
        // the game's pose of it all first (our last frame's undone)
        using var lentStart = Spare.Map(out Dictionary<int, hkQsTransformf> start);
        void Take(int i) { if(i >= 0 && !start.ContainsKey(i) && MouthStart(pose, i, out var s)) start[i] = s; }
        foreach(var i in row.Keys) Take(i);
        foreach(var (i, _) in follow) Take(i);
        Take(cheekL); Take(cheekR);
        Vector3 At(int i) => start.TryGetValue(i, out var t) ? ToVector(t.Translation) : ToVector(pose->ModelPose[i].Translation);

        // the face's own directions, as the shape has them: found from the face's bones that don't move with the mouth
        // (eyes, nose, brows, the face's own) - where they are here against where they are on the face the shape was
        // made on. That also gives how big this face is - and if its left and right are the other way round.
        using var lent2 = Spare.List(out List<(Vector3 Here, Vector3 There)> fit);
        foreach(var (name, there) in MouthMarks) { var i = FaceBone(pose, name); if(i >= 0 && i < count) fit.Add((At(i), there)); }
        if(!MouthFit(fit, out var o, out var big, out var flipped)) return false;
        Vector3 Map(Vector3 v) => new((float)(o[0, 0] * v.X + o[0, 1] * v.Y + o[0, 2] * v.Z), (float)(o[1, 0] * v.X + o[1, 1] * v.Y + o[1, 2] * v.Z), (float)(o[2, 0] * v.X + o[2, 1] * v.Y + o[2, 2] * v.Z));
        var toLeft = SafeNormal(Map(Vector3.UnitX), Vector3.UnitX);
        var up = SafeNormal(Map(Vector3.UnitY), Vector3.UnitY);
        var outward = SafeNormal(Map(Vector3.UnitZ), Vector3.UnitZ);
        if(write && LoggingOn && !rig.MouthLogged && (rig.MouthLogged = true))
            Log.Trace("mouth", FormattableString.Invariant($"face: {fit.Count} marks, size {big:0.###}, left/right flipped {flipped}, out {outward.X:0.##},{outward.Y:0.##},{outward.Z:0.##}"));
        var size = big;
        // (how far: as open as it is - by the receiving one's own "Jaw", 20 being the shape as made. How big: the shape as
        // made round the thickest; round a thinner one, the same ring of lips drawn in round its middle - still round)
        var full = open * Math.Clamp(MouthJawFor(actor) / 20f, 0f, 2f);
        var ring = 0.8f + 0.2f * thick;
        // (...the lips' ring drawn in only as far as it's open: shut, the lips as they are - not drawn in round nothing, a
        // fifth smaller the moment it starts and back the moment it ends)
        var lipRing = 1f + (ring - 1f) * Math.Clamp(open, 0f, 1f);
        if(write && LoggingOn && clock.Elapsed.TotalSeconds - mouthRingLogAt > 1.0) {
            mouthRingLogAt = clock.Elapsed.TotalSeconds;
            Log.Trace("mouth", FormattableString.Invariant($"open {open:0.##}, thick {thick:0.##}, ring {ring:0.##}"));
        }
        static bool IsLip(string bone) => bone.Contains("lip");
        // where each would be at its biggest - and the lips' middle there
        using var lent3 = Spare.Map(out Dictionary<int, Vector3> atFull);
        var centre = Vector3.Zero; var closed = Vector3.Zero; var centreN = 0;
        foreach(var (i, k) in row) {
            if(!start.TryGetValue(i, out var s)) continue;
            var p = ToVector(s.Translation) + Map(MouthShape[k].Move) * (full * size);
            atFull[i] = p;
            if(IsLip(MouthShape[k].Bone)) { centre += p; closed += ToVector(s.Translation); centreN++; }
        }
        if(centreN == 0) return false;
        centre /= centreN; closed /= centreN;
        // (a smaller ring: its middle only part of the way down from where the lips meet - the upper lip stays up)
        var ringCentre = Vector3.Lerp(closed, centre, lipRing);
        using var lent4 = Spare.Map(out Dictionary<int, hkQsTransformf> result);
        int tongueMid = -1, tongueTip = -1;   // (licking: the tongue's middle and tip, waved - and the middle's turn for it)
        var tongueMidTurn = Quaternion.Identity;
        foreach(var (i, k) in row) {
            if(!start.TryGetValue(i, out var s) || !atFull.TryGetValue(i, out var p)) continue;
            var shape = MouthShape[k];
            var lip = IsLip(shape.Bone);
            var from = ToVector(s.Translation);
            var to = lip ? ringCentre + (p - centre) * lipRing : from + (p - from) * ring;
            var by = to - from;
            var amount = lip ? full : full * ring;
            var spin = MouthTurnHere(o, ScaleTurn(shape.Turn, amount));
            var q = Quaternion.Normalize(spin * new Quaternion(s.Rotation.X, s.Rotation.Y, s.Rotation.Z, s.Rotation.W));
            var r = s;
            r.Translation.X += by.X; r.Translation.Y += by.Y; r.Translation.Z += by.Z;
            r.Rotation.X = q.X; r.Rotation.Y = q.Y; r.Rotation.Z = q.Z; r.Rotation.W = q.W;
            // (stretched as the shape has it - less round a smaller ring: each of the bone's own axes as long as the
            // stretch makes it)
            var stretchBy = full * ring;
            var st = shape.Stretch; var sh = shape.Shear;
            var d = new M3(st.X, sh.X, sh.Y, sh.X, st.Y, sh.Z, sh.Y, sh.Z, st.Z);
            var dm = M3Mul(M3Mul(o, d), M3T(o));
            float Along(Vector3 axis) {
                var g = Vector3.Transform(axis, q);
                var dg = new Vector3((float)(dm[0, 0] * g.X + dm[0, 1] * g.Y + dm[0, 2] * g.Z), (float)(dm[1, 0] * g.X + dm[1, 1] * g.Y + dm[1, 2] * g.Z), (float)(dm[2, 0] * g.X + dm[2, 1] * g.Y + dm[2, 2] * g.Z));
                return Math.Clamp((g + dg * stretchBy).Length(), 0.25f, 4f);
            }
            r.Scale.X = s.Scale.X * Along(Vector3.UnitX); r.Scale.Y = s.Scale.Y * Along(Vector3.UnitY); r.Scale.Z = s.Scale.Z * Along(Vector3.UnitZ);
            // (licking: the tongue out past the lips - in the shape's own directions, as big as this face)
            if(tongue > 0.001f) {
                foreach(var (tongueBone, tongueBy) in TongueOut)
                    if(tongueBone == shape.Bone) {
                        var push = Map(tongueBy) * (size * tongue);
                        if(float.IsFinite(push.X) && float.IsFinite(push.Y) && float.IsFinite(push.Z)) { r.Translation.X += push.X; r.Translation.Y += push.Y; r.Translation.Z += push.Z; }
                    }
                // (waved: turned down about the face's own left, as the shape turns it (a positive turn drops it with the
                // jaw) - all of it from the face, so less what the shape's own turn has done already)
                var down = !float.IsFinite(phase) ? float.NaN : shape.Bone == "j_f_bero_02" ? TongueDown + TongueWaveMid * MathF.Cos(phase) :
                    shape.Bone == "j_f_bero_03" ? TongueDown + TongueWaveTip * MathF.Cos(phase - TongueTipLag * MathF.PI / 180f) : float.NaN;
                if(float.IsFinite(down)) {
                    var own = 2f * MathF.Atan2(shape.Turn.X, shape.Turn.W) * amount;
                    var wave = MouthTurnHere(o, Quaternion.CreateFromAxisAngle(Vector3.UnitX, (down * MathF.PI / 180f - own) * tongue));
                    var bent = Quaternion.Normalize(wave * new Quaternion(r.Rotation.X, r.Rotation.Y, r.Rotation.Z, r.Rotation.W));
                    if(float.IsFinite(bent.W) && float.IsFinite(bent.X)) { r.Rotation.X = bent.X; r.Rotation.Y = bent.Y; r.Rotation.Z = bent.Z; r.Rotation.W = bent.W; }
                    if(shape.Bone == "j_f_bero_02") { tongueMid = i; tongueMidTurn = wave; }
                    else tongueTip = i;
                }
            }
            result[i] = r;
        }
        // (the tip hangs off the middle: swung down or up with it)
        if(tongueMid >= 0 && tongueTip >= 0 && result.TryGetValue(tongueMid, out var mid) && result.TryGetValue(tongueTip, out var tip)) {
            var pivot = ToVector(mid.Translation);
            var swung = pivot + Vector3.Transform(ToVector(tip.Translation) - pivot, tongueMidTurn);
            if(float.IsFinite(swung.X) && float.IsFinite(swung.Y) && float.IsFinite(swung.Z)) { tip.Translation.X = swung.X; tip.Translation.Y = swung.Y; tip.Translation.Z = swung.Z; result[tongueTip] = tip; }
        }
        // the cheeks: drawn in as it pulls back
        void Shift(int i, Vector3 by) {
            if(i < 0 || !start.TryGetValue(i, out var s)) return;
            var r = result.TryGetValue(i, out var had) ? had : s;
            r.Translation.X += by.X; r.Translation.Y += by.Y; r.Translation.Z += by.Z;
            result[i] = r;
        }
        Shift(cheekL, -toLeft * (0.006f * size * hollow));
        Shift(cheekR, toLeft * (0.006f * size * hollow));
        // (the middle: of the lips all round, as they'd be)
        var lips = Vector3.Zero; var lipN = 0;
        foreach(var (i, r) in result)
            if(row.TryGetValue(i, out var k) && MouthShape[k].Bone.Contains("lip")) { lips += ToVector(r.Translation); lipN++; }
        if(lipN == 0) return false;
        middle = lips / lipN;
        if(!write) return true;
        foreach(var (i, r) in result) MouthWrite(pose, i, start[i], r);
        // (what hangs on them: carried along as they moved)
        foreach(var (i, lead) in follow) {
            if(!start.TryGetValue(i, out var s) || !start.TryGetValue(lead, out var ls) || !result.TryGetValue(lead, out var lr)) continue;
            var d = Quaternion.Normalize(new Quaternion(lr.Rotation.X, lr.Rotation.Y, lr.Rotation.Z, lr.Rotation.W)
                * Quaternion.Inverse(new Quaternion(ls.Rotation.X, ls.Rotation.Y, ls.Rotation.Z, ls.Rotation.W)));
            var at = ToVector(lr.Translation) + Vector3.Transform(ToVector(s.Translation) - ToVector(ls.Translation), d);
            var q = Quaternion.Normalize(d * new Quaternion(s.Rotation.X, s.Rotation.Y, s.Rotation.Z, s.Rotation.W));
            var r = s;
            r.Translation.X = at.X; r.Translation.Y = at.Y; r.Translation.Z = at.Z;
            r.Rotation.X = q.X; r.Rotation.Y = q.Y; r.Rotation.Z = q.Z; r.Rotation.W = q.W;
            MouthWrite(pose, i, s, r);
        }
        return true;
    }

    // (how much room a mouth has inside, opened round what's in it - m, half across, on the face the shape was made on;
    // a face bigger or smaller has as much more or less)
    private const float MouthRoomRef = 0.018f;

    /// <summary>How thick something can be in this one's mouth without going through the cheeks - m, half across, as
    /// big as their face is and their body's scaled (0: no face found).</summary>
    private unsafe float MouthRoom(nint actor) {
        var pose = FacePose(actor);
        if(pose == null || !Root(actor, out _, out _, out var scale)) return 0f;
        var count = Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length);
        var fit = new List<(Vector3 Here, Vector3 There)>(MouthMarks.Length);
        foreach(var (name, there) in MouthMarks) { var i = FaceBone(pose, name); if(i >= 0 && i < count) fit.Add((ToVector(pose->ModelPose[i].Translation), there)); }
        if(!MouthFit(fit, out _, out var big, out _)) return 0f;
        var room = MouthRoomRef * big * MathF.Max(scale.Y, 0.01f);
        return float.IsFinite(room) ? room : 0f;
    }

    // by character: the room in their mouth, measured on the UI side - the face as drawn, after Customize+ (the bend runs
    // before it, and would read a scaled head as it was)
    private readonly Dictionary<nint, float> mouthRooms = ByAddress.Map<float>();

    /// <summary>(UI) Something's in this one's mouth: its room measured as their face is drawn now.</summary>
    private void MouthRoomNote(nint actor) {
        var room = MouthRoom(actor);
        ByAddress.MakeRoom(mouthRooms, 32, actor);
        if(room > 0f) mouthRooms[actor] = room;
        else mouthRooms.Remove(actor);
    }

    private static readonly (string Bone, Vector3 At)[] MouthMarks = {
        ("j_f_eye_l", new(0.0250f, 0.0319f, 0.0390f)),
        ("j_f_eye_r", new(-0.0250f, 0.0319f, 0.0390f)),
        ("j_f_hana_l", new(0.0060f, 0.0010f, 0.0719f)),
        ("j_f_hana_r", new(-0.0060f, 0.0010f, 0.0719f)),
        ("j_f_uhana", new(0.0000f, 0.0187f, 0.0740f)),
        ("j_f_mayu_l", new(0.0448f, 0.0433f, 0.0464f)),
        ("j_f_mayu_r", new(-0.0448f, 0.0433f, 0.0464f)),
        ("j_f_miken_01_l", new(0.0147f, 0.0454f, 0.0659f)),
        ("j_f_miken_01_r", new(-0.0147f, 0.0454f, 0.0659f)),
        ("j_f_face", new(0.0000f, 0.0000f, 0.0000f)),
    };

    /// <summary>The face's directions here against the shape's (<paramref name="o"/>: the shape's left / up / out, as
    /// they are here), how big it is against it, and whether its left and right are the other way round.</summary>
    internal static bool MouthFit(List<(Vector3 Here, Vector3 There)> fit, out M3 o, out float big, out bool flipped) {
        o = default; big = 1f; flipped = false;
        if(fit.Count < 4) return false;
        Vector3 hc = Vector3.Zero, tc = Vector3.Zero;
        foreach(var (h, t) in fit) { hc += h; tc += t; }
        hc /= fit.Count; tc /= fit.Count;
        M3 hm = default, am = default;
        foreach(var (h0, t0) in fit) {
            var h = h0 - hc; var t = t0 - tc;
            ReadOnlySpan<double> hv = [h.X, h.Y, h.Z], tv = [t.X, t.Y, t.Z];
            for(var r = 0; r < 3; r++) for(var c = 0; c < 3; c++) { hm[r, c] += hv[r] * tv[c]; am[r, c] += tv[r] * tv[c]; }
        }
        if(!M3Inv(am, out var ai)) return false;
        var m = M3Mul(hm, ai);
        var det = M3Det(m);
        if(!double.IsFinite(det) || Math.Abs(det) < 1e-9) return false;
        // (the turn in it, without the size: m and its inverse's transpose averaged till they meet)
        o = m;
        for(var n = 0; n < 20; n++) { if(!M3Inv(o, out var oi)) return false; var ot = M3T(oi); for(var r = 0; r < 3; r++) for(var c = 0; c < 3; c++) o[r, c] = 0.5 * (o[r, c] + ot[r, c]); }
        big = (float)Math.Clamp(Math.Cbrt(Math.Abs(det)), 0.3, 3.0);
        flipped = M3Det(o) < 0;
        return true;
    }

    /// <summary>A turn in the shape's directions, as it is here.</summary>
    internal static Quaternion MouthTurnHere(in M3 o, Quaternion q) {
        double x = q.X, y = q.Y, z = q.Z, w = q.W;
        var rq = new M3(
            1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w),
            2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w),
            2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y));
        var rm = M3Mul(M3Mul(o, rq), M3T(o));
        var turn = Quaternion.CreateFromRotationMatrix(new Matrix4x4(
            (float)rm[0, 0], (float)rm[1, 0], (float)rm[2, 0], 0,
            (float)rm[0, 1], (float)rm[1, 1], (float)rm[2, 1], 0,
            (float)rm[0, 2], (float)rm[1, 2], (float)rm[2, 2], 0, 0, 0, 0, 1));
        return float.IsFinite(turn.W) ? Quaternion.Normalize(turn) : Quaternion.Identity;
    }

    /// <summary>Three rows of three, by value: many a frame for one mouth.</summary>
    internal unsafe struct M3 {
        private fixed double at[9];
        internal M3(double a, double b, double c, double d, double e, double f, double g, double h, double i) {
            (at[0], at[1], at[2], at[3], at[4], at[5], at[6], at[7], at[8]) = (a, b, c, d, e, f, g, h, i);
        }
        internal double this[int r, int c] {
            readonly get => at[r * 3 + c];
            set => at[r * 3 + c] = value;
        }
    }

    internal static M3 M3Mul(in M3 a, in M3 b) {
        M3 r = default;
        for(var i = 0; i < 3; i++) for(var j = 0; j < 3; j++) r[i, j] = a[i, 0] * b[0, j] + a[i, 1] * b[1, j] + a[i, 2] * b[2, j];
        return r;
    }
    internal static M3 M3T(in M3 a) {
        M3 r = default;
        for(var i = 0; i < 3; i++) for(var j = 0; j < 3; j++) r[i, j] = a[j, i];
        return r;
    }
    internal static double M3Det(in M3 a) =>
        a[0, 0] * (a[1, 1] * a[2, 2] - a[1, 2] * a[2, 1]) - a[0, 1] * (a[1, 0] * a[2, 2] - a[1, 2] * a[2, 0]) + a[0, 2] * (a[1, 0] * a[2, 1] - a[1, 1] * a[2, 0]);
    internal static bool M3Inv(in M3 a, out M3 r) {
        r = default;
        var det = M3Det(a);
        if(!double.IsFinite(det) || Math.Abs(det) < 1e-15) return false;
        r[0, 0] = (a[1, 1] * a[2, 2] - a[1, 2] * a[2, 1]) / det; r[0, 1] = (a[0, 2] * a[2, 1] - a[0, 1] * a[2, 2]) / det; r[0, 2] = (a[0, 1] * a[1, 2] - a[0, 2] * a[1, 1]) / det;
        r[1, 0] = (a[1, 2] * a[2, 0] - a[1, 0] * a[2, 2]) / det; r[1, 1] = (a[0, 0] * a[2, 2] - a[0, 2] * a[2, 0]) / det; r[1, 2] = (a[0, 2] * a[1, 0] - a[0, 0] * a[1, 2]) / det;
        r[2, 0] = (a[1, 0] * a[2, 1] - a[1, 1] * a[2, 0]) / det; r[2, 1] = (a[0, 1] * a[2, 0] - a[0, 0] * a[2, 1]) / det; r[2, 2] = (a[0, 0] * a[1, 1] - a[0, 1] * a[1, 0]) / det;
        return true;
    }

    /// <summary>A turn, taken this many times over (0: none).</summary>
    internal static Quaternion ScaleTurn(Quaternion q, float by) {
        q = Quaternion.Normalize(q);
        if(q.W < 0) q = new Quaternion(-q.X, -q.Y, -q.Z, -q.W);
        var axis = new Vector3(q.X, q.Y, q.Z);
        var s = axis.Length();
        if(s < 1e-6f || by <= 0f) return Quaternion.Identity;
        var angle = 2f * MathF.Atan2(s, q.W) * by;
        return Quaternion.CreateFromAxisAngle(axis / s, angle);
    }
}

internal sealed partial class Rig {
    internal Dictionary<string, int>? Named;                                // (every bone, the first of its name: FaceBone)
    internal int[]? MouthRows;                                              // (MouthShape's bones)
    internal bool MouthLogged;
}
