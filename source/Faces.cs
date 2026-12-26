using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// Reactive faces in a DPS: the one taking it, and the one giving, each wear a face that goes with it - calm to begin
// with, more strained the more it goes on (each thrust adds to it, quiet lets it settle); a thrust's own reaction on top
// (a wince, a moan, a gasp at a hard one); now and then a smile; blinks. Over: a smirk, fading. The poses are the game's
// own face animations' (FacePoses.cs), put on each face as a change from its own rest pose - any race, any face.
// Everyone in a DPS on your screen, by their own setting (sent); the mouth's lips and jaw left to the DPS when it's in it.
internal sealed class FaceMood {
    public float Arousal, Show, Strength = 1f, KissHide;
    public float GameFace;   // (0..1: the animation playing has an expression of its own - an idle face set to give way does)
    public bool GameFaceOn;   // (KissHide: kissing - the pucker's face, ours eased off)
    public float IdleMouthStrength, IdleCheekStrength;
    public ExprStyle? MouthStyle;   // (a combined idle face: the mouth and cheeks from this one)
    public int StyleParts = FaceAll;   // (the parts of the face Style is worn on - an idle face's: not all of it when combined)
    public bool Giver, Mouth, In, GiveNow, TakeNow, MouthNow;
    public FaceDelta[]? Flash; public float FlashPeak; public double FlashAt, FlashHold, FlashFade;
    // (the reaction it's replacing: faded out from where it was, not dropped - a new one used to cut the last off dead)
    public FaceDelta[]? Prev; public float PrevWeight; public double PrevAt;
    public float ArousalShown = 0.15f;   // (how far gone, as the face shows it: eased - each thrust's jump in it was a jump in the face)
    public double NextIdle, NextBlink, BlinkAt = -10, LastImpact = -10, EndedAt = -10;
    public ExprStyle? Style;   // (an expression style held instead of the steady faces - kept till the face is gone)
    public bool Idle;          // (worn as an idle face - out of a DPS: IdleFace.cs)
    public SignExpression Sign;
    public float PropOver;     // (a DPS's face, something held at its lips meanwhile: how far the mouth and cheeks are that's - RpFaces.cs)
    public float Kick, StyleMouth, ImpactStrength = 1f;
    public double StyleAt, StyleStart;
    public FaceMotion Motion = new();
    public DroolRun? Drool;
    public bool TongueWanted, DroolWanted, FacePosed;
    public float StrokeRate, VoiceEnergy;

    /// <summary>How far gone it is, and moving, as at its very beginning.</summary>
    public void Anew() {
        Motion = new FaceMotion();
        LastImpact = -10;
        Arousal = ArousalShown = .15f;
        Kick = StyleMouth = 0;
        Flash = Prev = null;
    }

    /// <summary>A reaction now: up quick, held, eased off.</summary>
    public void React(FaceDelta[] pose, float peak, double hold, double fade, double now) {
        // (the one showing now: kept, fading from as strong as it is)
        var showing = Flash != null ? FlashEnvelope(now) * FlashPeak : 0f;
        var prevLeft = Prev != null ? PrevWeight * PrevFade(now) : 0f;
        if(showing >= prevLeft) { Prev = Flash; PrevWeight = showing; PrevAt = now; }
        Flash = pose; FlashPeak = peak; FlashAt = now; FlashHold = hold; FlashFade = fade;
    }

    private const double FlashRise = 0.2;

    /// <summary>A reaction's strength now (0..1): eased in, held, eased out - smooth at both ends.</summary>
    public float FlashEnvelope(double now) {
        var t = now - FlashAt;
        double e = t < FlashRise ? t / FlashRise : t < FlashRise + FlashHold ? 1.0 : Math.Max(0.0, 1.0 - (t - FlashRise - FlashHold) / FlashFade);
        e = Math.Clamp(e, 0, 1);
        return (float)(e * e * (3 - 2 * e));
    }
    public bool FlashOver(double now) => FlashEnvelope(now) <= 0 && now - FlashAt > FlashRise;

    /// <summary>How much of the replaced reaction is left (over a third of a second, eased).</summary>
    public float PrevFade(double now) {
        var x = Math.Clamp(1.0 - (now - PrevAt) / 0.35, 0, 1);
        return (float)(x * x * (3 - 2 * x));
    }
}

// (Drawn: the bones as drawn after our write - Customize+ & co on top - taken once the frame's rendered)
internal sealed class FaceWrite {
    public Rig? Rig;              // (the face it was written on, and where its tongue starts)
    public Vector3 TongueRoot;
    public hkQsTransformf[] Base = Array.Empty<hkQsTransformf>(), Result = Array.Empty<hkQsTransformf>(); public hkQsTransformf[]? Drawn, DrawnIn;   // (DrawnIn: the array Drawn's written into, again and again)
    // (where the head is drawn against where we posed it - Customize+ moving the head (a lower head, say): the drool,
    // and the picking of its spot, go by the head as drawn. Measured on the head bone, after each frame's drawn)
    public Matrix4x4 DrawnShift = Matrix4x4.Identity;
    public int ShiftBone = -2;
    public Vector3 LowerLip;
    public int LowerLipFrame = -2;
    public readonly Vector3?[] Corners = new Vector3?[2];
    public int CornerFrame = -2;
}

public sealed partial class Plugin {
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
                if(posed.Rotation.W != 0 && Matrix4x4.Invert(ToMatrix(ToVector(posed.Translation), TurnOf(posed), ToVector(posed.Scale)), out var undo)) {
                    var shift = undo * ToMatrix(ToVector(shown.Translation), TurnOf(shown), ToVector(shown.Scale));
                    // (only a real move: not a redraw's garbage)
                    if(float.IsFinite(shift.M11) && shift.Translation.Length() < 0.3f) w.DrawnShift = shift;
                }
            }
        }
        faceDrawnNow.Clear();
        PosedBones.Drawn();
    }
    private void ForgetFacesDrawn() { faceDrawnNow.Clear(); PosedBones.ForgetDrawn(); }   // (it failed: these poses may be gone by the next frame)

    private readonly Dictionary<nint, FaceMood> faceMoods = ByAddress.Map<FaceMood>();
    private readonly Dictionary<nint, FaceWrite> faceWrites = ByAddress.Map<FaceWrite>();
    private readonly System.Collections.Concurrent.ConcurrentQueue<(nint Actor, float Speed)> faceImpacts = new();
    // (the timeline's sequence driving a face: how far gone at least (a minus: set to that - calming down), and a face to
    // show now - 1 coming, 2 the glow after, 3 about to)
    private readonly System.Collections.Concurrent.ConcurrentQueue<(nint Actor, float Arousal, int Show)> faceDrive = new();
    internal void FaceDrive(nint actor, float arousal, int show = 0) { if(actor != 0) faceDrive.Enqueue((actor, arousal, show)); }
    private readonly Random faceRandom = new();
    private readonly MovingStyles movingStyles = new();
    internal readonly FaceDemo faceDemo;

    // Audio scheduling is on the UI thread. Only the bone update changes a face. Samples
    // are shared read-only with the sound cache, with no decoding on the render thread.
    private readonly System.Collections.Concurrent.ConcurrentQueue<(nint Actor, double Start, float[] Clip)> faceVoices = new();
    /// <summary>(UI) Someone's heard: their mouth goes with it.</summary>
    private void FaceVoice(nint actor, double start, float[] clip) { if(faceVoices.Count < 64) faceVoices.Enqueue((actor, start, clip)); }

    /// <summary>(A thrust, a stroke) their face reacts.</summary>
    private void FaceImpact(nint actor, float speed) => faceImpacts.Enqueue((actor, speed));

    private (bool On, float Strength, int Style, bool Tongue, bool Drool) FaceSettingsOf(nint actor, bool giver) {
        if(!MineFor(actor) && StyleFor(actor) is { } remote) {
            if(remote.Faces is not { } f) return default;
            return (f.On, f.Strength, giver ? f.GiverStyle : f.Style, giver ? f.GiverTongue : f.Tongue, f.Drool);
        }
        return (mainConfig.FacesOn, mainConfig.FaceStrength, giver ? mainConfig.FaceGiverStyle : mainConfig.FaceStyle,
            giver ? mainConfig.FaceGiverTongue : mainConfig.FaceTongue, mainConfig.FaceDrool);
    }

    private const float TongueLiftMost = 30f;   // (degrees up or down)

    /// <summary>How far this one's tongue is tipped up (+) or down (-), degrees: the idle face's or the DPS faces' own.</summary>
    private float TongueLiftOf(nint actor, bool idle) {
        float lift;
        if(idle && CrowdFace(CrowdOf(actor)) is { } given) return TongueTurn(given.TongueLift);
        if(!MineFor(actor) && StyleFor(actor) is { } remote) lift = idle ? remote.IdleTongueLift : remote.FaceTongueLift;
        else lift = idle ? mainConfig.IdleFaceTongueLift : mainConfig.FaceTongueLift;
        return float.IsFinite(lift) ? Math.Clamp(lift, -TongueLiftMost, TongueLiftMost) : 0f;
    }

    /// <summary>How far this one's tongue is swung left (-) or right (+), degrees: the idle face's or the DPS faces' own.</summary>
    private float TongueSideOf(nint actor, bool idle) {
        float side;
        if(idle && CrowdFace(CrowdOf(actor)) is { } given) return TongueTurn(given.TongueSide);
        if(!MineFor(actor) && StyleFor(actor) is { } remote) side = idle ? remote.IdleTongueSide : remote.FaceTongueSide;
        else side = idle ? mainConfig.IdleFaceTongueSide : mainConfig.FaceTongueSide;
        return float.IsFinite(side) ? Math.Clamp(side, -TongueLiftMost, TongueLiftMost) : 0f;
    }

    // Keep fm exactly two values for older clients.
    private string FaceMoodState(Settings s) {
        if(!s.DpsOn || SelfLalafell) return string.Empty;
        var state = FormattableString.Invariant($",\"fm\":[{(s.FacesOn ? 1 : 0)},{Math.Clamp(s.FaceStrength, 0f, 1.5f):0.##}]");
        if(s.FacesOn && s.FaceTongue) state += ",\"fmtg\":1";
        if(s.FacesOn && MathF.Abs(s.FaceTongueLift) >= 0.5f) state += FormattableString.Invariant($",\"fmtl\":{Math.Clamp(s.FaceTongueLift, -TongueLiftMost, TongueLiftMost):0.#}");
        if(s.FacesOn && MathF.Abs(s.FaceTongueSide) >= 0.5f) state += FormattableString.Invariant($",\"fmts\":{Math.Clamp(s.FaceTongueSide, -TongueLiftMost, TongueLiftMost):0.#}");
        if(s.FacesOn && s.FaceDrool) {
            state += ",\"fmd\":1";
            state += DroolRestState("fmlp", s.FaceLipRest) + DroolRestState("fmtp", s.FaceTongueRest);
        }
        if(!s.FacesOn) return state;
        var receiver = ReactiveStyle(s.FaceStyle)?.Id ?? 0;
        var giver = ReactiveStyle(s.FaceGiverStyle)?.Id ?? 0;
        if(receiver != 0) state += FormattableString.Invariant($",\"fms\":{receiver}");
        if(giver != receiver || s.FaceGiverTongue != s.FaceTongue)
            state += FormattableString.Invariant($",\"fmg\":[{giver},{(s.FaceGiverTongue ? 1 : 0)}]");
        return state;
    }

    internal static string DroolRestState(string key, Vector3 p) => ValidDroolRest(p)
        ? FormattableString.Invariant($",\"{key}\":[{p.X:0.########},{p.Y:0.########},{p.Z:0.########}]") : string.Empty;

    internal static Vector3 ReadDroolRest(JsonElement d, string key) {
        if(!d.TryGetProperty(key, out var a) || a.ValueKind != JsonValueKind.Array || a.GetArrayLength() != 3 ||
           a[0].ValueKind != JsonValueKind.Number || !a[0].TryGetSingle(out var x) ||
           a[1].ValueKind != JsonValueKind.Number || !a[1].TryGetSingle(out var y) ||
           a[2].ValueKind != JsonValueKind.Number || !a[2].TryGetSingle(out var z)) return default;
        var p = new Vector3(x, y, z);
        return ValidDroolRest(p) ? p : default;
    }

    internal static void ReceiveFaceMood(RemotePlayer remote, JsonElement d) {
        remote.Faces = null;
        remote.FaceLipRest = remote.FaceTongueRest = default;
        remote.FaceTongueSide = d.TryGetProperty("fmts", out var tsd) && tsd.ValueKind == JsonValueKind.Number && tsd.TryGetSingle(out var swungTo) && float.IsFinite(swungTo)
            ? Math.Clamp(swungTo, -TongueLiftMost, TongueLiftMost) : 0f;
        remote.FaceTongueLift = d.TryGetProperty("fmtl", out var tl) && tl.ValueKind == JsonValueKind.Number && tl.TryGetSingle(out var tipped) && float.IsFinite(tipped)
            ? Math.Clamp(tipped, -TongueLiftMost, TongueLiftMost) : 0f;
        if(!d.TryGetProperty("fm", out var f) || f.ValueKind != JsonValueKind.Array || f.GetArrayLength() != 2) return;
        if(f[0].ValueKind != JsonValueKind.Number || f[1].ValueKind != JsonValueKind.Number ||
            !f[0].TryGetInt32(out var on) || !f[1].TryGetSingle(out var strength) || !float.IsFinite(strength)) return;
        var id = d.TryGetProperty("fms", out var tag) && tag.ValueKind == JsonValueKind.Number && tag.TryGetInt32(out var value)
            ? ReactiveStyle(value)?.Id ?? 0 : 0;
        var tongue = on != 0 && d.TryGetProperty("fmtg", out var tg) && tg.ValueKind == JsonValueKind.Number &&
            tg.TryGetInt32(out var tongueBit) && tongueBit == 1;
        var drool = on != 0 && d.TryGetProperty("fmd", out var flag) && flag.ValueKind == JsonValueKind.Number &&
            flag.TryGetInt32(out var bit) && bit == 1;
        if(drool) {
            remote.FaceLipRest = ReadDroolRest(d, "fmlp");
            remote.FaceTongueRest = ReadDroolRest(d, "fmtp");
        }
        // A peer with only the original fields uses the same expression in both roles.
        var giver = id;
        var giverTongue = tongue;
        if(d.TryGetProperty("fmg", out var g) && g.ValueKind == JsonValueKind.Array && g.GetArrayLength() == 2 &&
           g[0].ValueKind == JsonValueKind.Number && g[0].TryGetInt32(out var style) &&
           g[1].ValueKind == JsonValueKind.Number && g[1].TryGetInt32(out var enabled)) {
            giver = ReactiveStyle(style)?.Id ?? 0;
            giverTongue = on != 0 && enabled == 1;
        }
        remote.Faces = (on != 0, Math.Clamp(strength, 0f, 1.5f), id, tongue, drool, giver, giverTongue);
    }

    /// <summary>(The bone update, before the mouth's) every face in a DPS: its mood a frame on, and worn.</summary>
    private unsafe void ApplyFaceMoods() {
        var now = clock.Elapsed.TotalSeconds;
        var picking = BeginDroolPickFrame();
        var dt = Math.Clamp(lastDt, 0.001f, 0.05f);
        foreach(var m in faceMoods.Values) {
            m.In = m.GiveNow = m.TakeNow = m.MouthNow = m.FacePosed = false;
            m.StrokeRate = m.VoiceEnergy = 0;
        }
        if(config.Enabled)
            foreach(var (from, on, which, _) in scene.Dps) {
                if(!DpsHand(which)) Mood(on, false, which == 2);   // (a hand's owner: no face for it)
                // (a hand on a pussy: she's the one taking it - whether or not the fingers are in her yet)
                // (...or fingering the butthole, whatever's in front)
                Mood(from, !(DpsHand(which) && (scene.Dps.Anal(from, on, which) || Fingered(from) == true)), false);
            }
        // (strokes this game wasn't told the DPS of - a pair on themselves: their face too; fingered: hers is the taking face)
        if(config.Enabled) foreach(var (from, _, _, finger) in scene.Strokes) Mood(from, !finger, false);
        // (their breasts played with by Grab Tits: the taking face)
        if(config.Enabled) foreach(var (_, on) in grabTitsNow) Mood(on, false, false);
        // (the test prop in one of your spots: your face as for a pair's)
        if(config.Enabled && testToy.Working is >= 0 and <= 2 and var propSpot && SelfActor() is { } propOn) Mood(propOn.Address, false, propSpot == 2);
        if(config.Enabled) foreach(var (toyOn, toySpot) in ToyboxTaken()) Mood(toyOn, false, toySpot == 2);
        if(config.Enabled) NoteFaceClimaxes(now, Mood);
        if(config.Enabled) foreach(var (owner, activity) in voices.Activity)
            if(faceMoods.TryGetValue(owner, out var face) && face.In)
                (face.StrokeRate, face.VoiceEnergy) = activity;
        if(faceDemo.Due) faceDemo.Step(now, config.Enabled && !SelfLalafell && SelfActor() is { } self && !DrawnLalafell(self.Address) ? self.Address : 0, faceMoods, who => Mood(who, false, false));   // (dev: the expression demo on you)
        while(faceVoices.TryDequeue(out var cue)) {
            if(!faceMoods.TryGetValue(cue.Actor, out var face) || !face.In || cue.Actor == faceDemo.Actor) continue;
            face.Motion.Clip = cue.Clip;
            face.Motion.VoiceStart = cue.Start;
        }
        // (their toys buzzing on a remote: the taking face - RemoteToy.cs)
        if(config.Enabled) foreach(var run in toyRuns) if(run.Active) Mood(run.Receiver, false, false);
        // (taking it - from anyone - wins over giving it: that's the face)
        foreach(var m in faceMoods.Values) if(m.In) { m.Giver = m.GiveNow && !m.TakeNow; m.Mouth = m.MouthNow; }
        while(faceImpacts.TryDequeue(out var hit)) {
            if(!faceMoods.TryGetValue(hit.Actor, out var m) || !m.In) continue;
            if(!float.IsFinite(hit.Speed) || hit.Speed <= 0) continue;
            var hard = MathF.Sqrt(Math.Clamp(hit.Speed / 3f, 0f, 1f));
            m.Motion.Impact(m, now, hit.Speed);
            m.Arousal = MathF.Min(1f, m.Arousal + (m.Giver ? 0.025f : 0.04f) + 0.11f * hard);
            // (the thrust's own reaction: harder and further in - stronger; not every one)
            if(faceRandom.NextDouble() < (m.Giver ? 0.35 : 0.6) * (0.5 + 0.5 * hard) && now - m.FlashAt > 0.35) {
                FaceDelta[] pose;
                if(m.Giver) pose = m.Arousal > 0.7 && faceRandom.NextDouble() < 0.4 ? FaceGiverMoan : faceRandom.NextDouble() < 0.5 ? FaceGiverOpen : FaceGiverLidded;
                else {
                    var roll = faceRandom.NextDouble();
                    pose = hard > 0.7 && roll < 0.2 ? FaceGasp : m.Arousal > 0.55 && roll < 0.6 ? FaceMoan : FaceWince;
                }
                m.React(pose, 0.55f + 0.45f * hard, 0.12 + 0.25 * hard, 0.5 + 0.4 * m.Arousal, now);
            }
        }
        while(faceDrive.TryDequeue(out var drive)) {
            if(!faceMoods.TryGetValue(drive.Actor, out var m) || !m.In) continue;
            m.Arousal = drive.Arousal >= 0 ? MathF.Max(m.Arousal, drive.Arousal) : MathF.Min(m.Arousal, -drive.Arousal);
            if(drive.Show == 0) continue;
            if(drive.Show == 1) {
                m.Motion.BeatAt = now;
                // (coming: the strongest face there is, held through the wave)
                var pose = m.Giver ? (faceRandom.NextDouble() < 0.5 ? FaceGiverStrain : FaceGiverMoan) : (faceRandom.NextDouble() < 0.55 ? FaceGasp : FaceMoan);
                m.React(pose, 1f, 0.45, 0.55, now);
            } else if(drive.Show == 2) {
                m.Motion.RestAt = now;
                m.React(m.Giver ? FaceGiverLidded : (faceRandom.NextDouble() < 0.5 ? FaceRelaxed : FaceSmile), 0.8f, 2.6, 2.2, now);
                m.NextIdle = now + 5 + faceRandom.NextDouble() * 4;
            } else if(drive.Show == 3) {
                m.Motion.StrainAt = now;
                if(now - m.FlashAt > 0.3) m.React(m.Giver ? FaceGiverStrain : FaceWince, 0.85f, 0.25, 0.35, now);
            }
        }
        IdleFaceMoods(now);
        List<nint>? gone = null;
        foreach(var (actor, m) in faceMoods) {
            if(!ObjectAlive(actor)) { (gone ??= new()).Add(actor); continue; }
            // (a Lalafell: only an idle face - nothing of a DPS's)
            if(DrawnLalafell(actor)) {
                if(IdleFaceFor(actor) == null) { (gone ??= new()).Add(actor); continue; }
                m.In = m.Mouth = m.Giver = false;
            }
            // (an idle face: out of a DPS - once the DPS's own face has faded out, not over it)
            var idleFace = m.In || actor == faceDemo.Actor ? null : IdleFaceFor(actor);
            // Clearing an idle selection should never trigger a DPS ending pose.
            if(m.Idle && idleFace == null && !m.In && actor != faceDemo.Actor) {
                (gone ??= new()).Add(actor);
                continue;
            }
            if(idleFace == null) m.Idle = false;
            else if(!m.Idle && m.Show <= 0f) {
                m.Idle = true;
                m.Mouth = m.Giver = false;
                m.Arousal = m.ArousalShown = 0.15f;
                m.Motion = new FaceMotion { IdleTempo = .92f + .16f * (float)faceRandom.NextDouble() };
                m.Flash = m.Prev = null;
                m.Kick = m.StyleMouth = 0;
                m.EndedAt = -10;
            }
            // (a drag, a sip and the rest while a DPS's face is on, or on its way out: over that one)
            m.Sign = m.Idle ? idleFace?.Sign ?? default : propFaces.FaceOver(actor, m);
            // (the tongue in first, then the lips round it)
            var propOver = m.Idle ? 0 : Math.Clamp(m.Sign.Weight / PropFaces.Takes, 0, 1) * (1 - m.Motion.TongueMix);
            m.PropOver = m.Idle ? 0 : m.PropOver + Math.Clamp(propOver - m.PropOver, -5 * dt, 5 * dt);
            m.IdleMouthStrength = idleFace?.Mouth ?? 0;
            m.IdleCheekStrength = idleFace?.Cheeks ?? 0;
            var (enabled, strength, styleId, tongue, drool) = m.Idle && idleFace is { } idle
                ? (true, idle.Strength, idle.Style, idle.Tongue, idle.Drool) : FaceSettingsOf(actor, m.Giver);
            m.TongueWanted = tongue && (enabled || actor == faceDemo.Actor) && !m.GameFaceOn && (m.Idle || m.Sign.Weight < .02f);   // (given way to an animation's own expression: the tongue in too)
            m.DroolWanted = drool && (enabled || actor == faceDemo.Actor);
            m.Strength = enabled ? Math.Clamp(strength, 0f, m.Idle ? MaxIdleStrength : 1.5f) : 0f;
            if(actor == faceDemo.Actor) {
                m.StyleParts = FaceAll;
                m.MouthStyle = null;
                if(m.Style?.Id == AhegaoStyle) m.TongueWanted = true;
                if(m.Strength < 0.5f) m.Strength = 1f;
            } else {
                ExprStyle? style = null;
                var styleParts = FaceAll;
                ExprStyle? mouthStyle = null;
                if(enabled && m.Idle) (style, styleParts, mouthStyle) = IdleStyles(styleId, idleFace?.MouthStyle ?? -1);
                else if(enabled) style = ReactiveStyle(styleId);
                m.StyleParts = styleParts;
                m.MouthStyle = mouthStyle;
                if(!ReferenceEquals(m.Style, style)) {
                    m.Style = style;
                    m.StyleStart = m.StyleAt = now;
                    m.Kick = m.StyleMouth = 0;
                }
            }
            m.ArousalShown += (m.Arousal - m.ArousalShown) * (1f - MathF.Exp(-dt / 0.7f));
            var waveTime = now - m.Motion.ReceiverAt - ReceiverBuild;
            m.Motion.Advance(m, now, dt, waveTime >= 0 && waveTime < ReceiverPeak ? ReceiverWave(waveTime) : 0f, actor == faceDemo.Actor);
            if(m.In) {
                m.Show = MathF.Min(1f, m.Show + dt / 1.2f);
                var quiet = now - m.LastImpact > 1.4 && m.Motion.Voice < .06f && m.Motion.Tension < .05f;
                m.Arousal = MathF.Max(0.15f, m.Arousal - dt * (quiet ? .15f : .055f));
                m.EndedAt = -10;
                // (quiet a while: now and then a smile, a flustered smirk)
                if(actor != faceDemo.Actor && now > m.NextIdle && quiet && m.Motion.Rest < .05f && now - m.Motion.BeatAt > 2) {
                    m.NextIdle = now + 7 + faceRandom.NextDouble() * 8;
                    if(now - m.FlashAt > 2) m.React(m.Giver ? FaceGiverSmile : faceRandom.NextDouble() < 0.5 ? FaceSmile : FaceSmirk, 0.65f, 1.2, 1.2, now);
                }
            } else if(m.Idle) {
                // (the idle face: eased in, and kept)
                m.Show = m.Style == null ? 0f : MathF.Min(1f, m.Show + dt / 0.3f);
                m.Arousal = 0.15f;
            } else {
                // (over: a smirk, then the face its own again)
                if(m.EndedAt < 0) {
                    m.EndedAt = now;
                    if(m.Motion.Tension < .1f && m.Motion.Rest < .1f && now - m.Motion.BeatAt > 2)
                        m.React(FaceSmirk, 0.7f, 2.5, 2.0, now);
                }
                m.Show = MathF.Max(0f, m.Show - dt / 4.5f);
                if(m.Show <= 0f && idleFace == null) { (gone ??= new()).Add(actor); continue; }   // (an idle face: it comes in next)
            }
            if(now > m.NextBlink) { m.BlinkAt = now; m.NextBlink = now + 2.5 + faceRandom.NextDouble() * 4; }
            // (kissing - or kissed on the lips: the game's pucker shows, ours eased off till it's over)
            var kissing = scene.Kisses.Lips(actor);
            m.KissHide = Math.Clamp(m.KissHide + (kissing ? dt : -dt) / 0.25f, 0f, 1f);
            if(m.KissHide >= 0.999f) continue;
            // (it in their mouth: the mouth's its own face - none of these; far off: not posed)
            if(actor != picking?.Actor && (m.Strength > 0.001f || !m.Idle && (m.Sign.Weight > 0 || m.PropOver > 0)) && !m.Mouth && !FarFromCamera(actor)) WearFace(actor, m, now);
        }
        if(gone != null) foreach(var who in gone) { faceMoods.Remove(who); faceWrites.Remove(who); movingStyles.Forget(who); }
        if(picking != null && !FarFromCamera(picking.Actor) &&
           (!faceMoods.TryGetValue(picking.Actor, out var current) || (!current.Mouth && current.KissHide < .01f))) {
            var preview = picking.Preview;
            preview.Motion.MouthClearance = picking.Tongue ? 1f : .32f;
            preview.Motion.TongueMix = preview.Motion.TongueReach = picking.Tongue ? 1f : 0f;
            WearFace(picking.Actor, preview, now, picking: true);
        }

        void Mood(nint actor, bool giver, bool mouth) {
            if(actor == 0) return;
            if(!faceMoods.TryGetValue(actor, out var m)) {
                if(faceMoods.Count > 32) return;
                faceMoods[actor] = m = new FaceMood { Arousal = 0.15f, NextIdle = now + 6 + faceRandom.NextDouble() * 6, NextBlink = now + 1 };
            }
            m.In = true;
            if(giver) m.GiveNow = true; else m.TakeNow = true;
            m.MouthNow |= mouth;
        }
    }

    // Use the existing body clocks even for a standalone climax, and keep a pair's
    // timing separate from ours. An existing interaction still owns the role and mouth.
    private void NoteFaceClimaxes(double now, Action<nint, bool, bool> mood) {
        void Note(nint actor, double start, bool giver) {
            if(actor == 0 || start > now || now - start > (giver ? ClimaxLength : ReceiverBuild + ReceiverPeak)) return;
            if(!faceMoods.TryGetValue(actor, out var face) || !face.In) {
                if(!ObjectAlive(actor) || DrawnLalafell(actor)) return;
                mood(actor, giver, false);
                if(!faceMoods.TryGetValue(actor, out face)) return;
            }
            if((giver ? face.Motion.GiverAt : face.Motion.ReceiverAt) != start)
                voices.Peak(actor, start, receiver: !giver);
            if(giver) face.Motion.GiverAt = start;
            else face.Motion.ReceiverAt = start;
        }
        if((now - receiverClimaxAt < ReceiverLength || now - climaxAt < ClimaxLength) && SelfActor() is { } self) {
            Note(self.Address, receiverClimaxAt, false);
            Note(self.Address, climaxAt, true);
        }
        foreach(var other in otherClimaxes) Note(other.Actor, other.At, true);
        if(!soloRuns.IsEmpty) foreach(var (actor, run) in soloRuns) Note(actor, run.At + (run.SpasmOnly ? 0 : SoloBuild), false);
    }

    /// <summary>The face as its mood has it, onto what the game has it doing: the steady face for how far gone, the reaction, the blink and
    /// the rest, bone by bone; the bones hung on them moved along.</summary>
    /// <param name="picking">The mouth held open while the drool's spot is picked: nothing of what goes on.</param>
    private unsafe void WearFace(nint actor, FaceMood m, double now, bool picking = false) {
        var pose = FacePose(actor, alternateJaw: true);
        if(pose == null || pose->Skeleton == null) return;
        var count = Math.Min(Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length), pose->Skeleton->ReferencePose.Length);
        count = Math.Min(count, pose->Skeleton->ParentIndices.Length);
        if(count <= 0 || count > 1024) return;
        // (an idle face that gives way to an animation's own expression: off while one plays - as seen last frame, below)
        var givesWay = m.Idle && !IdleFaceThroughEmotes(actor) && !JustIdling(actor);
        if(!givesWay) { m.GameFace = 0; m.GameFaceOn = false; }
        var names = FaceBoneIndex(pose);
        var last = LastOn(actor, pose, names, count);
        using var lentGame = Spare.Array(count, out hkQsTransformf[] game);
        using var lentLocal = Spare.Array(count, out (Vector3 At, Quaternion Turn, Vector3 Size)[] local);
        using var lentSizes = Spare.Array(count, out Vector3[] sizes);
        using var lentResult = Spare.Array(count, out hkQsTransformf[] result);
        var cards = !picking && actor == faceDemo.Actor && faceDemo.Cycling;
        faceWork.Begin(pose, names, m, now, picking, cards ? faceDemo.Left(now) : null, game, local, sizes);
        faceWork.Read(last);
        if(givesWay) GiveWay(actor, m, faceWork.GameFace());
        faceWork.TakeOff(EyesOnTarget(actor, m, now));
        if(m.Style is { } style) faceWork.Style(movingStyles.At(actor, m, style, now, cards),
            m.Idle && m.MouthStyle is { } mouth ? movingStyles.At(actor, m, mouth, now, cards, mouthPart: true) : null);
        else faceWork.Steady();
        faceWork.Chew();
        faceWork.Reactions();
        faceWork.Sign();
        faceWork.Response();
        faceWork.Glance();
        faceWork.Tongue(TongueLiftOf(actor, m.Idle), TongueSideOf(actor, m.Idle), DrawnAuRaFemale(actor));
        faceWork.Blink();
        // (Export Pose: the frame picked on its slider, held - FacePose.cs)
        var held = picking ? null : facePose.Held(actor, count);
        faceWork.Write(last, result, held, phoneUp && phoneCam == 0 && SelfActor()?.Address == actor);
        if(!picking) {
            facePose.Keep(actor, m, local, now);
            facePose.Take(actor, held != null, pose, result);
        }
        faceWork.KeepLips(last, result);
        faceDrawnNow.Add((last, (nint)pose, count));
        m.FacePosed = true;
    }
    private readonly FaceWork faceWork = new();

    /// <summary>What was written last on this face. Another one, by its bones: nothing yet. (A redraw can swap to another face with precisely the
    /// same number of bones.)</summary>
    private unsafe FaceWrite LastOn(nint actor, hkaPose* pose, Dictionary<string, int> names, int count) {
        var root = names.TryGetValue("j_f_bero_01", out var index) && (uint)index < (uint)count ? ToVector(pose->Skeleton->ReferencePose[index].Translation) : Vector3.Zero;
        var rig = Skeletons.Of(pose);
        if(faceWrites.TryGetValue(actor, out var last) && last.Rig == rig && last.TongueRoot == root && last.Base.Length == count) return last;
        ByAddress.MakeRoom(faceWrites, 64, actor);
        return faceWrites[actor] = new FaceWrite { Rig = rig, TongueRoot = root, Base = new hkQsTransformf[count], Result = new hkQsTransformf[count] };
    }

    /// <summary>The animation has an expression of its own, or not any more (back under half of what showed it).</summary>
    private static void GiveWay(nint actor, FaceMood m, float seen) {
        var was = m.GameFaceOn;
        if(seen >= 1) m.GameFaceOn = true; else if(seen <= 0.5f) m.GameFaceOn = false;
        if(LoggingOn && was != m.GameFaceOn) Log.Trace("face", $"{actor:X}: the animation's own expression {(m.GameFaceOn ? "on" : "over")} ({seen:0.##})");
        m.GameFace += ((m.GameFaceOn ? 1f : 0f) - m.GameFace) * (1f - MathF.Exp(-Math.Clamp(lastDt, 0.001f, 0.05f) / 0.12f));
    }

    // (how far the eyes are left to the game's own look at a target - eased, not snapped)
    private readonly Dictionary<nint, (float Weight, double At)> eyesOnTarget = ByAddress.Map<(float Weight, double At)>();

    /// <summary>Eyes this expression rolls back (Eyes Rolling Back, Ahegao): they stay so - not on a target, nor a camera.</summary>
    internal static bool RollsEyes(FaceMood m) => m.Style?.Id is 14 or AhegaoStyle && (m.StyleParts & FaceUpper) != 0;

    // (how far each one's eyes are rolled back now, as worn - eased, so a face changed for another doesn't snap them)
    private readonly Dictionary<nint, (float Weight, double At)> eyesRolled = ByAddress.Map<(float Weight, double At)>();

    /// <summary>...how far, 0 to 1: as much of it as the face is showing.</summary>
    private float EyesRolledBack(nint actor) {
        var now = clock.Elapsed.TotalSeconds;
        var want = faceMoods.TryGetValue(actor, out var m) && RollsEyes(m) ? Math.Clamp(m.Show * (1f - m.KissHide) * (m.Idle ? 1f - m.Sign.Weight : 1f) * (1f - m.GameFace), 0f, 1f) : 0f;
        if(!eyesRolled.TryGetValue(actor, out var was)) {
            if(want <= 0f) return 0f;
            ByAddress.MakeRoom(eyesRolled, 64, actor);
            was = (0f, now);
        }
        var step = (float)Math.Clamp(now - was.At, 0, 0.1) * 5f;
        var weight = was.Weight + Math.Clamp(want - was.Weight, -step, step);
        if(weight <= 0f && want <= 0f) eyesRolled.Remove(actor); else eyesRolled[actor] = (weight, now);
        return SmoothStep(weight);
    }

    /// <summary>Someone targeted - the eyes on them (the game's look): how far, 0 to 1, eased. The rolled-back eyes and
    /// the ahegao keep theirs.</summary>
    private unsafe float EyesOnTarget(nint actor, FaceMood m, double now) {
        // (a selfie - yours, or a pair's: on the camera)
        if(SelfActor()?.Address == actor ? phoneUp && phoneCam == 0 && config.PhoneSelfie.Look && config.PhoneSelfie.Eyes
            : RemoteFor(actor) is { PhoneUp: true } && RemoteHeldShown(actor) is { Look: true, Eyes: true }) return 1f - EyesRolledBack(actor);
        // (looking at your camera, as you told them: on that)
        if(crowd.TryGetValue(actor, out var look) && look.Weight > 0) return SmoothStep(look.Weight) * (1f - EyesRolledBack(actor));
        var chara = (FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)actor;
        // (you: your target as the game's targeting has it - the character's own field isn't kept for you)
        var targeting = SelfActor()?.Address == actor ? selfTargeting && !Client.IsGPosing : (ulong)chara->TargetId is not (0 or 0xE0000000UL);
        var on = targeting && !RollsEyes(m);
        var (weight, at) = eyesOnTarget.TryGetValue(actor, out var was) ? was : (0f, now);
        var dt = (float)Math.Clamp(now - at, 0, 0.1);
        weight = Math.Clamp(weight + (on ? 1f : -1f) * dt * 4f, 0f, 1f);
        ByAddress.MakeRoom(eyesOnTarget, 64, actor);
        if(weight > 0f || on) eyesOnTarget[actor] = (weight, now); else eyesOnTarget.Remove(actor);
        return SmoothStep(weight);
    }

    /// <summary>Yours as set (the phone out: always); a pair's as they say; anyone else's: over it, as ever.</summary>
    private bool IdleFaceThroughEmotes(nint actor) =>
        SelfActor() is { } me && me.Address == actor ? phoneUp || mainConfig.IdleFaceInEmotes : CrowdFace(CrowdOf(actor)) != null || RemoteFor(actor) is not { } remote || remote.IdleFaceInEmotes;

    /// <summary>Just standing or sitting there - its idle (any of them), a sit - with nothing played on top: an idle's
    /// own look is no expression to give way to.</summary>
    private unsafe bool JustIdling(nint actor) {
        try {
            var character = (FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)actor;
            var mode = character->Mode;
            var sitting = mode == FFXIVClientStructs.FFXIV.Client.Game.Character.CharacterModes.InPositionLoop;
            if(!sitting && mode != FFXIVClientStructs.FFXIV.Client.Game.Character.CharacterModes.Normal) return false;
            var ids = character->Timeline.TimelineSequencer.TimelineIds;
            // (an emote on top - the upper body's, an expression's: not just idling)
            for(var slot = 1; slot < ids.Length; slot++) if(ids[slot] != 0) return false;
            if(sitting || ids[0] == 0) return true;
            var key = TimelineKey(ids[0]);
            return key.Length == 0 || key.Contains("idle", StringComparison.OrdinalIgnoreCase) || key.Contains("pose", StringComparison.OrdinalIgnoreCase);
        } catch(Exception) { return false; }
    }

    /// <summary>The DPS window's Facial expressions section.</summary>
    internal bool DrawFaces() {
        var changed = UiToggle("Reactive faces##faceson", ref config.FacesOn);
        ImGui.SameLine(130 * UiScale);
        ImGui.SetNextItemWidth(160 * UiScale);
        if(!config.FacesOn) ImGui.BeginDisabled();
        var percent = Math.Clamp(config.FaceStrength, 0f, 1.5f) * 100f;
        if(ImGui.SliderFloat("##facestrength", ref percent, 0f, 150f, "%.0f%%")) { config.FaceStrength = Math.Clamp(percent / 100f, 0f, 1.5f); changed = true; }
        changed |= ResetIcon(config, "FacesOn", "FaceStrength");
        ImGui.AlignTextToFramePadding();
        changed |= DrawFaceRole("Giver", ref config.FaceGiverStyle, ref config.FaceGiverTongue, "FaceGiverStyle", "FaceGiverTongue");
        changed |= DrawFaceRole("Receiver", ref config.FaceStyle, ref config.FaceTongue, "FaceStyle", "FaceTongue");
        ImGui.SetCursorPosX(90 * UiScale);
        ImGui.SetNextItemWidth(160 * UiScale);
        changed |= ImGui.SliderFloat("Tongue up / down##facetonguelift", ref config.FaceTongueLift, -TongueLiftMost, TongueLiftMost, "%+.0f\u00b0");
        changed |= ResetIcon(config, "FaceTongueLift");
        ImGui.SetCursorPosX(90 * UiScale);
        ImGui.SetNextItemWidth(160 * UiScale);
        changed |= ImGui.SliderFloat("Tongue left / right##facetongueside", ref config.FaceTongueSide, -TongueLiftMost, TongueLiftMost, "%+.0f\u00b0");
        changed |= ResetIcon(config, "FaceTongueSide");
        ImGui.SetCursorPosX(90 * UiScale);
        changed |= UiToggle("Drool##reactive", ref config.FaceDrool);
        changed |= ResetIcon(config, "FaceDrool");
        if(config.FaceDrool && config.FacesOn) {
            droolPickShown = renderFrame;
            ImGui.SetCursorPosX(90 * UiScale);
            changed |= DrawDroolPick(false);
            ImGui.SameLine();
            changed |= DrawDroolPick(true);
        }
        if(!config.FacesOn) ImGui.EndDisabled();
        return changed;
    }

    private bool DrawFaceRole(string label, ref int id, ref bool tongue, string styleKey, string tongueKey) {
        var changed = false;
        ImGui.PushID(styleKey);
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(label);
        ImGui.SameLine(90 * UiScale);
        ImGui.SetNextItemWidth(200 * UiScale);
        var current = ReactiveStyle(id);
        if(ImGui.BeginCombo("##style", current?.Name ?? "Automatic")) {
            for(var i = 0; i < ExprStyleNames.Length; i++) {
                var choice = i == 0 ? 0 : ExprStyles[i - 1].Id;
                var selected = (current?.Id ?? 0) == choice;
                if(ImGui.Selectable(ExprStyleNames[i], selected)) {
                    PickFaceStyle(choice, ref id, ref tongue);
                    changed = true;
                }
                if(selected) ImGui.SetItemDefaultFocus();
            }
            ImGui.EndCombo();
        }
        changed |= ResetIcon(config, styleKey);
        ImGui.SetCursorPosX(90 * UiScale);
        changed |= UiToggle("Tongue##reactive", ref tongue);
        changed |= ResetIcon(config, tongueKey);
        ImGui.PopID();
        return changed;
    }
}
