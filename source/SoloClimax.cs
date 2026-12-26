using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// Fingering yourself, the heart pressed: a climax of your own. It builds for a while - the fingers quicker and quicker,
// the hips rocking against them, the knees giving a little, the back arching, the head going back, the face and the
// moans further and further gone - then you come: the fingers pushed in deep and held, in again on each wave of it
// (the body's own spasms: ReceiverClimax.cs), a shaft shooting if you have one; then slow, and back to how it was.
// Pairs see all of it: it's run on their screens from when you started it.
public sealed partial class Plugin {
    internal const double SoloBuild = 9.0;                              // (building up)
    internal const double SoloCome = ReceiverBuild + ReceiverPeak;      // (coming: tensing, then the waves)
    private const double SoloRest = 5.0, SoloBack = 2.5;               // (slow after - and back up to as it was)
    private const double SoloLength = SoloBuild + SoloCome + SoloRest + SoloBack;
    private const double ReceiverLength = ReceiverBuild + ReceiverPeak + ReceiverAfter;

    internal sealed class SoloRun {
        public double At;
        public bool SpasmOnly;        // (no build-up: only the body coming - your copy's, in a climax with you)
        public int FaceWave;
        public double StrainAt;
        public bool Rested;
    }

    private SoloRun soloMine = new() { At = -1000 };
    private bool soloMineCame;
    private int soloSeqCount;   // (yours started: counted - sent while it lasts, with how far in)
    // (everyone else's shown here: pairs', your copy's - by whose body)
    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, SoloRun> soloRuns = ByAddress.Shared<SoloRun>();
    private readonly Dictionary<nint, float> soloPace = new();   // (how often each moans meanwhile - Voices.cs)

    internal bool SoloSeqOn => clock.Elapsed.TotalSeconds - soloMine.At < SoloLength;
    /// <summary>(The heart's ring) building up still: how much of it is left (1 just started .. 0 coming) - not building: -1.</summary>
    internal float SoloSeqToCome { get { var t = clock.Elapsed.TotalSeconds - soloMine.At; return t >= 0 && t < SoloBuild ? 1f - (float)(t / SoloBuild) : -1f; } }
    private float SoloPaceOf(nint actor) => soloPace.TryGetValue(actor, out var pace) ? pace : 1f;

    /// <summary>Your own hand fingering you now - pussy or butthole.</summary>
    internal bool FingeringYourself() {
        var me = SelfActor()?.Address ?? 0;
        if(me == 0) return false;
        return scene.Strokes.OnSelf(me, finger: true);
    }

    /// <summary>Your own hand on you now - fingering or stroking: your climax is built up to.</summary>
    internal bool OnYourself() => FingeringYourself() || StrokingYourself() || grabbedBreasts.GrabbedTitsNow(SelfActor()?.Address ?? 0) || toyPosing.ToyOnMe();

    internal bool SoloSeqStart() {
        if(SelfLalafell || SelfActor() == null || SoloSeqOn || ClimaxOn || ReceiverClimaxOn || SequenceOn || Client.IsGPosing) return false;
        soloMine = new SoloRun { At = clock.Elapsed.TotalSeconds };
        soloMineCame = false;
        soloSeqCount++;
        Log.Event("climax", "fingering yourself: your own climax started");
        return true;
    }

    private void SoloSeqStop() => soloMine.At = -1000;

    private void StartSoloFor(nint actor, double at) {
        ByAddress.MakeRoom(soloRuns, 32, actor);
        soloRuns[actor] = new SoloRun { At = at };
    }

    /// <summary>Someone else's body coming, shown here - no build-up (a pair's, as they tell it; your copy, fingered or
    /// licked in a climax with you).</summary>
    private void OtherReceiverStart(nint actor) {
        if(actor == 0 || actor == (SelfActor()?.Address ?? 0) || DrawnLalafell(actor)) return;
        jets.ActorFluidsOnClimax(actor, fromHeartButton);   // (an actor of yours: its liquids)
        // (in their own climax, fingering themselves: its coming is this one - shown already, with the rest of it)
        if(soloRuns.TryGetValue(actor, out var going) && !going.SpasmOnly && clock.Elapsed.TotalSeconds - going.At < SoloLength) return;
        ByAddress.MakeRoom(soloRuns, 32, actor);
        soloRuns[actor] = new SoloRun { At = clock.Elapsed.TotalSeconds, SpasmOnly = true };
    }

    /// <summary>How far into theirs this one is (seconds) - not in one: -1.</summary>
    private double SoloT(nint actor) {
        if(actor == 0) return -1;
        var now = clock.Elapsed.TotalSeconds;
        if(actor == (SelfActor()?.Address ?? 0)) { var mine = now - soloMine.At; return mine >= 0 && mine < SoloLength ? mine : -1; }
        return soloRuns.TryGetValue(actor, out var run) && !run.SpasmOnly && now - run.At >= 0 && now - run.At < SoloLength ? now - run.At : -1;
    }

    /// <summary>How fast their hands on themselves go meanwhile, against how they're set: up to nearly twice as fast as
    /// it builds; slow after; back to as set.</summary>
    private float SoloStrokeSpeed(nint actor) {
        var t = SoloT(actor);
        if(t < 0) return 1f;
        if(t < SoloBuild) return 1f + 0.9f * SmoothStep((float)(t / SoloBuild));
        if(t < SoloBuild + SoloCome + SoloRest) return 0.45f;
        return 0.45f + 0.55f * SmoothStep((float)Math.Clamp((t - SoloBuild - SoloCome - SoloRest) / SoloBack, 0, 1));
    }

    /// <summary>Coming: the fingers held deep - where in their in-out (pushed all the way in on each wave, a little
    /// back between them). False: not now, they go in and out.</summary>
    private bool SoloHoldPhase(nint actor, out double phase) {
        phase = 0;
        var t = SoloT(actor);
        var coming = t - SoloBuild;
        if(t < 0 || coming < 0 || coming >= SoloCome) return false;
        var wave = coming > ReceiverBuild ? ReceiverWave(coming - ReceiverBuild) : 0f;
        phase = Math.PI - 0.9 * (1 - MathF.Min(1f, wave * 1.3f));
        return true;
    }

    /// <summary>(Every frame, UI) yours a frame on - you come when it's built; everyone's faces and moans with it.</summary>
    private void UpdateSoloSeq() {
        var now = clock.Elapsed.TotalSeconds;
        var me = SelfActor()?.Address ?? 0;
        soloPace.Clear();
        if(SoloSeqOn) {
            var t = now - soloMine.At;
            // (the hand taken away before you came - or the plugin off: over)
            if(me == 0 || !config.Enabled || (!soloMineCame && t > 0.5 && !OnYourself())) SoloSeqStop();
            else {
                if(!soloMineCame && t >= SoloBuild) {
                    soloMineCame = true;
                    // (fingered - or no shaft: your body comes; a shaft stroked or with your fingers in you: it shoots)
                    // (your breasts played with, nothing else: your body comes - and the milk, if it's on)
                    // (a toy on you: in you, on your pussy or breasts - your body comes; with a shaft, it shoots too - on the
                    // shaft or the balls only: just that)
                    var toy = toyPosing.ToyOnMe(out var toyOnShaft, out var toyElsewhere);
                    var shaftWorked = StrokingYourself() || FingeringYourself() || toyOnShaft || (toy && MeHasPenis);
                    if(FingeringYourself() || !MeHasPenis || !shaftWorked || toyElsewhere) ReceiverClimaxStart();
                    if(MeHasPenis && shaftWorked) ClimaxStart();
                    CountClimax();
                }
                SoloMood(me, soloMine, t, now);
            }
        }
        foreach(var (actor, run) in soloRuns) {
            var t = now - run.At;
            if(t > (run.SpasmOnly ? ReceiverLength : SoloLength) || !ObjectAlive(actor)) { soloRuns.TryRemove(actor, out _); continue; }
            if(!run.SpasmOnly) SoloMood(actor, run, t, now);
        }
    }

    /// <summary>The face and the moans going with it: further gone as it builds, strained just before, coming on each
    /// wave, the glow after.</summary>
    private void SoloMood(nint actor, SoloRun run, double t, double now) {
        if(t < SoloBuild) {
            var u = (float)(t / SoloBuild);
            var mood = 0.4f + 0.5f * u;
            faces.Drive(actor, mood);
            soloPace[actor] = 1.1f + 1.1f * u;
            if(t > SoloBuild - 1.6 && now >= run.StrainAt) { run.StrainAt = now + 0.4; faces.Drive(actor, mood, 3); }
        } else if(t < SoloBuild + SoloCome) {
            faces.Drive(actor, 1f);
            soloPace[actor] = 0.6f;
            var since = t - SoloBuild - ReceiverBuild;
            while(run.FaceWave < ReceiverWaves.Length && since >= ReceiverWaves[run.FaceWave]) { faces.Drive(actor, 1f, 1); run.FaceWave++; }
        } else if(t < SoloBuild + SoloCome + SoloRest) {
            if(!run.Rested) { run.Rested = true; faces.Drive(actor, -0.35f, 2); }
            faces.Drive(actor, -0.35f);
            soloPace[actor] = 0.4f;
        } else faces.Drive(actor, 0.4f);
    }

    // ---------------------------------------------------------------- sent, taken

    private string SoloSeqState() => !SoloSeqOn || SelfLalafell ? string.Empty
        : FormattableString.Invariant($",\"ssq\":[{soloSeqCount},{Math.Floor(clock.Elapsed.TotalSeconds - soloMine.At):0}]");

    private void ReceiveSoloSeq(RemotePlayer remote, System.Text.Json.JsonElement d) {
        if(d.TryGetProperty("ssq", out var s) && s.ValueKind == System.Text.Json.JsonValueKind.Array && s.GetArrayLength() == 2 &&
           s[0].NumInt32(out var count) && s[1].NumDouble(out var elapsed) && double.IsFinite(elapsed)) {
            // (a new one - or theirs already going as they came into view: from as far in as it is)
            if(count != remote.Climax.SoloSeqSeen && remote.Owner != 0) {
                remote.Climax.SoloSeqSeen = count;
                ByAddress.MakeRoom(soloRuns, 32, remote.Owner);
                soloRuns[remote.Owner] = new SoloRun { At = clock.Elapsed.TotalSeconds - Math.Clamp(elapsed, 0, SoloLength) };
            }
        } else if(remote.Climax.SoloSeqSeen != -1) {
            // (over - or stopped early)
            remote.Climax.SoloSeqSeen = -1;
            if(remote.Owner != 0 && soloRuns.TryGetValue(remote.Owner, out var run) && !run.SpasmOnly) soloRuns.TryRemove(remote.Owner, out _);
        }
    }

    // ---------------------------------------------------------------- the bodies (bone update)

    /// <summary>How much of the build-up's pose is on: growing as it builds, most of it given over to the spasms as
    /// you come, the rest easing off after.</summary>
    internal static float SoloEnv(double t) {
        if(t < 0) return 0f;
        if(t < SoloBuild) return SmoothStep((float)(t / SoloBuild));
        var coming = t - SoloBuild;
        if(coming < ReceiverBuild) return 1f - 0.6f * (float)(coming / ReceiverBuild);
        if(coming < SoloCome) return 0.4f;
        return 0.4f * (1f - SmoothStep((float)Math.Clamp((coming - SoloCome) / ReceiverAfter, 0, 1)));
    }

    /// <summary>(The bone update, with the climax) the build-up on your body and on everyone's shown here - and theirs
    /// coming (yours: ReceiverClimax.cs, as any climax of your body's).</summary>
    private unsafe void ApplySoloBodies(double now) {
        if(!config.Enabled || Client.IsGPosing) return;
        if(SelfActor() is { } self && !SelfLalafell) {
            var mine = now - soloMine.At;
            if(mine >= 0 && mine < SoloLength) SoloBuildBody(self.Address, hands, mine);
        }
        foreach(var (actor, run) in soloRuns) {
            if(!ObjectAlive(actor) || DrawnLalafell(actor) || FarFromCamera(actor)) continue;
            var t = now - run.At;
            if(t < 0) continue;
            var set = RemoteFor(actor)?.Hands;
            if(run.SpasmOnly) { if(t < ReceiverLength) ReceiverBody(actor, set, t, false); continue; }
            if(t >= SoloLength) continue;
            SoloBuildBody(actor, set, t);
            var coming = t - SoloBuild;
            if(coming >= 0 && coming < ReceiverLength) ReceiverBody(actor, set, coming, false);
        }
    }

    private readonly HashSet<int> soloTouched = new();

    /// <summary>The build-up on one body, on top of its animation: the whole body down a little (the knees giving) and
    /// rocking, the hips tilting to and fro - quicker as it goes - the back arching and breathing, the head back. The feet
    /// stay where they stand; a hand fingering its own body goes with the hips.</summary>
    private unsafe void SoloBuildBody(nint actor, Holds.Slots? handSet, double t) {
        var e = SoloEnv(t);
        if(e <= 0.002f || scene.InCarryPose(actor)) return;
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null) return;
        var body = HandBody(actor);
        var root = BoneIndex(body, pose, "n_hara");
        if(root < 0 || BoneIndex(body, pose, "j_kosi") < 0) return;
        var tree = Subtree(body, pose, root);
        using var lentBefore = Spare.Map(out Dictionary<int, hkQsTransformf> before);
        foreach(var index in tree) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return;
            before[index] = *bone;
        }
        // (their own left and front, off the hips)
        var left = Vector3.UnitX;
        if(Read(pose, BoneIndex(body, pose, "j_asi_a_l"), out var hipLeft, out _) && Read(pose, BoneIndex(body, pose, "j_asi_a_r"), out var hipRight, out _))
            left = SafeNormal(hipLeft - hipRight, Vector3.UnitX);
        var front = SafeNormal(Vector3.Cross(left, Vector3.UnitY), Vector3.UnitZ);
        const float deg = MathF.PI / 180f;
        void Turn(string name, Vector3 axis, float angle) {
            if(MathF.Abs(angle) < 1e-4f) return;
            var index = BoneIndex(body, pose, name);
            if(index < 0 || !Read(pose, index, out var at, out _)) return;
            soloTouched.Clear();
            RotateSubtree(body, pose, index, at, Quaternion.CreateFromAxisAngle(axis, angle), soloTouched);
        }
        // (the feet: kept where they stand - the legs bend to them)
        using var lent1 = Spare.List(out List<(string Upper, string Lower, string End, Vector3 At, Quaternion Turn)> feet);
        foreach(var (upper, lower, end, side) in ReceiverLimbs)
            if(side < 0 && Read(pose, BoneIndex(body, pose, end), out var endAt, out var endTurn)) feet.Add((upper, lower, end, endAt, endTurn));
        using var lentFollow = Spare.List(out List<(string Upper, string Lower, string End, Vector3 Local, Quaternion Rel)> follow);
        HipsFollowers(actor, body, pose, handSet, follow);
        climaxMoved.Add(actor);
        // the rocking: from a little under once a second to over twice, as it builds - stopping as it hits
        var ts = (float)t;
        var tb = (float)Math.Min(t, SoloBuild);
        var rock = MathF.Sin(MathF.Tau * (0.9f * tb + 1.3f / (2f * (float)SoloBuild) * tb * tb + 2.2f * MathF.Max(0f, ts - (float)SoloBuild)));
        var rocking = t < SoloBuild ? SmoothStep((float)(t / SoloBuild)) : MathF.Max(0f, 1f - (float)(t - SoloBuild) / 0.6f);
        var breath = MathF.Sin(ts * (2.4f + 1.6f * e));
        // the whole body: down a little, wavering - not sat down - and to and fro with the rocking
        var drop = Seated(actor) ? 0f : e * (0.022f + 0.006f * MathF.Sin(ts * 1.7f));
        var shift = new Vector3(0f, -drop, 0f) + front * (0.005f * rock * rocking);
        foreach(var index in tree) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            bone->Translation.X += shift.X; bone->Translation.Y += shift.Y; bone->Translation.Z += shift.Z;
        }
        // the hips against the fingers, the back arching and breathing, the head going back - rolling a little
        Turn("j_kosi", left, (1f * e + 3f * rock * rocking) * deg);
        Turn("j_sebo_b", left, -(3.5f * e + 1f * breath * e) * deg);
        Turn("j_sebo_c", left, -(1.5f * e + 0.6f * breath * e) * deg);
        Turn("j_kubi", left, -8f * e * deg);
        Turn("j_kubi", front, 3f * e * MathF.Sin(ts * 0.9f) * deg);
        foreach(var (upper, lower, end, at, turn) in feet) ReachLimb(body, pose, upper, lower, end, at, turn);
        HipsFollow(body, pose, follow);
        // (the face's, hair's, ears' skeletons hung on the body: moved with it)
        MoveHungSkeletons(actor, pose, before);
    }
}
