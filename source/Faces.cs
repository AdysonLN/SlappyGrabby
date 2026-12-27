using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

/// <summary>Per-actor facial expression state holding arousal, active styles, reaction flashes, and motion data.</summary>
internal sealed class FaceMood {
    public float Arousal, Show, Strength = 1f, KissHide;
    public float GameFace;   // (0..1: the animation playing has an expression of its own - an idle face set to give way does)
    public bool GameFaceOn;   // (KissHide: kissing - the pucker's face, ours eased off)
    public float IdleMouthStrength, IdleCheekStrength;
    public ExprStyle? MouthStyle;   // (a combined idle face: the mouth and cheeks from this one)
    public int StyleParts = FaceAll;   // (the parts of the face Style is worn on - an idle face's: not all of it when combined)
    public bool Giver, Mouth, In;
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
/// <summary>Snapshot of last-written and post-Customize+ facial bones, head shift, and lip landmarks for one actor.</summary>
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

// Reactive faces in a DPS: the one taking it, and the one giving, each wear a face that goes with it - calm to begin
// with, more strained the more it goes on (each thrust adds to it, quiet lets it settle); a thrust's own reaction on top
// (a wince, a moan, a gasp at a hard one); now and then a smile; blinks. Over: a smirk, fading. The poses are the game's
// own face animations' (FacePoses.cs), put on each face as a change from its own rest pose - any race, any face.
// Everyone in a DPS on your screen, by their own setting (sent); the mouth's lips and jaw left to the DPS when it's in it.
/// <summary>Everybody's face: which moods there are, a frame on each, and worn. What somebody's face goes by is told (FaceFacts): it asks no
/// other feature.</summary>
/// <param name="peak">Somebody's climax has begun, and when: their voice goes with it. The last: theirs is the receiver's.</param>
/// <param name="onFace">The face as worn this frame. Null when the mood ends.</param>
internal sealed class Faces(FacePoseExport export, Action<nint, double, bool> peak, Action<nint, Faces.ForDrool?> onFace) {
    // The tongue can still be coming out or going in after the choice has changed.
    internal readonly record struct ForDrool(bool Wanted, bool Posed, bool Extended, bool Idle, bool Stopping, float Show) {
        internal static ForDrool Of(FaceMood m) => new(m.DroolWanted, m.FacePosed && !m.Mouth && m.KissHide <= .01f,
            m.Motion.TongueMix > .05f, m.Idle, !m.In && !m.Idle, m.Show);
    }

    private readonly Dictionary<nint, FaceMood> moods = ByAddress.Map<FaceMood>();
    private readonly Dictionary<nint, FaceWrite> writes = ByAddress.Map<FaceWrite>();
    private readonly List<(FaceWrite W, nint Pose, int Count)> drawn = new();   // (written this frame)
    private readonly FaceWork work = new();
    private readonly MovingStyles styles = new();
    private readonly Random random = new();
    // (told from wherever it happens, taken up by the next step)
    private readonly ConcurrentQueue<(nint Actor, float Speed)> impacts = new();
    private readonly ConcurrentQueue<(nint Actor, float Arousal, int Show)> drives = new();
    // Audio scheduling is on the UI thread. Only the bone update changes a face. Samples
    // are shared read-only with the sound cache, with no decoding on the render thread.
    private readonly ConcurrentQueue<(nint Actor, double Start, float[] Clip)> voices = new();

    private FaceDemo? demo;
    /// <summary>The dev's demo of the styles, on you.</summary>
    internal FaceDemo Demo => demo ??= new(Impact, (who, arousal, show) => Drive(who, arousal, show));

    // ---------------------------------------------------------------- told

    /// <summary>(A thrust, a stroke) their face reacts.</summary>
    internal void Impact(nint actor, float speed) => impacts.Enqueue((actor, speed));

    /// <summary>The timeline's sequence driving a face.</summary>
    /// <param name="arousal">How far gone at least (a minus: set to that - calming down).</param>
    /// <param name="show">A face to show now: 1 coming, 2 the glow after, 3 about to.</param>
    internal void Drive(nint actor, float arousal, int show = 0) { if(actor != 0) drives.Enqueue((actor, arousal, show)); }

    /// <summary>(UI) Someone's heard: their mouth goes with it.</summary>
    internal void Heard(nint actor, double start, float[] clip) { if(voices.Count < 64) voices.Enqueue((actor, start, clip)); }

    // ---------------------------------------------------------------- asked

    /// <summary>What mood somebody's face is in. Null: none, it's the game's.</summary>
    internal FaceMood? Of(nint actor) => moods.GetValueOrDefault(actor);
    public Dictionary<nint, FaceMood>.Enumerator GetEnumerator() => moods.GetEnumerator();

    /// <summary>In a DPS, or kissing: the head and the mouth are that's.</summary>
    internal bool Busy(nint actor) => Of(actor) is { } m && (m.In || m.KissHide > .01f);

    /// <summary>Where the head was drawn last, against where its face was posed. As posed: nothing's known of it.</summary>
    internal Matrix4x4 HeadShift(nint actor) => writes.TryGetValue(actor, out var last) ? last.DrawnShift : Matrix4x4.Identity;

    /// <summary>A corner of the mouth, as last frame's face had it (against the head): where a finger hooks in. Null: not known.</summary>
    internal Vector3? Corner(nint actor, int side) => writes.TryGetValue(actor, out var last) && last.CornerFrame == renderFrame - 1 ? last.Corners[side] : null;

    /// <summary>...and the middle of the lower lip.</summary>
    internal Vector3? LowerLip(nint actor) => writes.TryGetValue(actor, out var last) && last.LowerLipFrame == renderFrame - 1 ? last.LowerLip : null;

    /// <summary>Another one there now: how their head's drawn isn't known any more.</summary>
    internal void ForgetShift(nint actor) { if(writes.TryGetValue(actor, out var last)) last.DrawnShift = Matrix4x4.Identity; }

    /// <summary>What was put on somebody taken off again - only the bones that still have it: one the game has posed since is left.</summary>
    internal unsafe void TakeOff(nint actor) {
        if(!writes.Remove(actor, out var last)) return;
        var pose = FacePose(actor, alternateJaw: true);
        if(pose == null || last.Rig != Skeletons.Of(pose) || pose->ModelPose.Length < last.Result.Length) return;
        for(var i = 0; i < last.Result.Length; i++)
            if(SameBone(pose->ModelPose[i], last.Result[i])) pose->ModelPose[i] = last.Base[i];
    }

    // ---------------------------------------------------------------- once it's drawn

    /// <summary>(Render, after the game's own - every plugin done with the bones.) The face and mouth bones we wrote this
    /// frame, as they're drawn: next frame, a bone still just so wasn't posed again by the game.</summary>
    internal unsafe void Record() {
        foreach(var (w, p, count) in drawn) {
            var pose = (hkaPose*)p;
            if(pose->ModelPose.Length < count) continue;
            var now = w.DrawnIn?.Length == count ? w.DrawnIn : w.DrawnIn = new hkQsTransformf[count];
            for(var i = 0; i < count; i++) now[i] = pose->ModelPose[i];
            w.Drawn = now;
            // (the head as drawn against as we posed it: its bone, or the face's root)
            if(w.ShiftBone == -2) { var head = FaceBone(pose, "j_kao"); w.ShiftBone = head >= 0 && head < count ? head : 0; }
            w.DrawnShift = Matrix4x4.Identity;
            if(w.ShiftBone < count && w.ShiftBone < w.Result.Length) {
                var posed = w.Result[w.ShiftBone];
                var shown = now[w.ShiftBone];
                if(posed.Rotation.W != 0 && Matrix4x4.Invert(ToMatrix(ToVector(posed.Translation), TurnOf(posed), ToVector(posed.Scale)), out var undo)) {
                    var shift = undo * ToMatrix(ToVector(shown.Translation), TurnOf(shown), ToVector(shown.Scale));
                    // (only a real move: not a redraw's garbage)
                    if(float.IsFinite(shift.M11) && shift.Translation.Length() < 0.3f) w.DrawnShift = shift;
                }
            }
        }
        drawn.Clear();
    }
    /// <summary>It failed: these poses may be gone by the next frame.</summary>
    internal void ForgetDrawn() => drawn.Clear();

    // ---------------------------------------------------------------- the moods, a frame on

    /// <summary>(The bone update, before the mouth's) every face: its mood a frame on, and worn.</summary>
    /// <param name="facts">What's so of everybody there might be a face for, in the order they're come across.</param>
    /// <param name="pick">Where the drool's spot is being picked, a face of its own is worn. Null: nowhere.</param>
    internal void Step(Dictionary<nint, FaceFacts> facts, (nint Actor, FaceMood Preview, bool Tongue)? pick) {
        var now = clock.Elapsed.TotalSeconds;
        var dt = Math.Clamp(lastDt, 0.001f, 0.05f);
        foreach(var m in moods.Values) {
            m.In = m.FacePosed = false;
            m.StrokeRate = m.VoiceEnergy = 0;
        }
        foreach(var (actor, f) in facts) if(f.InDps && !f.Buzzed) TakePart(actor, f, now);
        if(Demo.Due) Demo.Step(now, facts.FirstOrDefault(f => f.Value.MayDemo).Key, moods, who => Begin(who, now));
        while(voices.TryDequeue(out var cue)) {
            if(!moods.TryGetValue(cue.Actor, out var face) || !face.In || cue.Actor == Demo.Actor) continue;
            face.Motion.Clip = cue.Clip;
            face.Motion.VoiceStart = cue.Start;
        }
        foreach(var (actor, f) in facts) if(f.Buzzed) TakePart(actor, f, now);
        // (taking it - from anyone - wins over giving it: that's the face)
        foreach(var (actor, m) in moods) {
            var f = facts.GetValueOrDefault(actor);
            if(m.In) m.Giver = f.Giving && !f.Taking && actor != Demo.Actor;
            // (out of their mouth: nothing of ours was on till now, so there's nothing to fade - the face they chose comes in at once)
            var mouth = m.In && f.Mouth;
            if(m.Mouth && !mouth && (!m.In || f.Idle != null)) m.Show = 0;
            m.Mouth = mouth;
        }
        while(impacts.TryDequeue(out var hit)) if(moods.TryGetValue(hit.Actor, out var m) && Reacts(m, facts.GetValueOrDefault(hit.Actor)) && float.IsFinite(hit.Speed) && hit.Speed > 0) Struck(m, hit.Speed, now);
        while(drives.TryDequeue(out var drive)) if(moods.TryGetValue(drive.Actor, out var m) && Reacts(m, facts.GetValueOrDefault(drive.Actor))) Driven(m, drive.Arousal, drive.Show, now);
        // (a face for everyone with an idle face who hasn't one going)
        foreach(var (actor, f) in facts)
            if(f.There && f.Idle != null && !moods.ContainsKey(actor) && moods.Count <= Most) moods[actor] = new FaceMood { Arousal = 0.15f, NextIdle = now + 6, NextBlink = now + 1 };

        using var lentGone = Spare.List(out List<nint> gone);
        foreach(var (actor, m) in moods) {
            var f = facts.GetValueOrDefault(actor);
            if(!On(actor, m, f, now, dt)) { gone.Add(actor); continue; }
            m.KissHide = Math.Clamp(m.KissHide + (f.Kissing ? dt : -dt) / 0.25f, 0f, 1f);   // (kissing - or kissed on the lips: the game's pucker shows, ours eased off till it's over)
            // (it in their mouth: the mouth's its own face - none of these; far off: not posed)
            if(m.KissHide < 0.999f && actor != pick?.Actor && (m.Strength > 0.001f || !m.Idle && (m.Sign.Weight > 0 || m.PropOver > 0)) && !m.Mouth && !FarFromCamera(actor)) Wear(actor, m, f, now);
            onFace(actor, ForDrool.Of(m));
        }
        foreach(var who in gone) { moods.Remove(who); writes.Remove(who); styles.Forget(who); onFace(who, null); }
        if(pick is var (picked, preview, tongue) && !FarFromCamera(picked) && (Of(picked) is not { } current || !current.Mouth && current.KissHide < .01f)) {
            preview.Motion.MouthClearance = tongue ? 1f : .32f;
            preview.Motion.TongueMix = preview.Motion.TongueReach = tongue ? 1f : 0f;
            Wear(picked, preview, facts.GetValueOrDefault(picked), now, picking: true);
        }
    }

    private const int Most = 32;

    /// <summary>In a DPS, from now on or still.</summary>
    private FaceMood? Begin(nint actor, double now) {
        if(!moods.TryGetValue(actor, out var m)) {
            if(moods.Count > Most) return null;
            moods[actor] = m = new FaceMood { Arousal = 0.15f, NextIdle = now + 6 + random.NextDouble() * 6, NextBlink = now + 1 };
        }
        m.In = true;
        return m;
    }

    private void TakePart(nint actor, in FaceFacts f, double now) {
        if(Begin(actor, now) is not { } m) return;
        (m.StrokeRate, m.VoiceEnergy) = (f.StrokeRate, f.VoiceEnergy);
        if(f.ReceiverAt is { } taken) {
            if(m.Motion.ReceiverAt != taken) peak(actor, taken, true);
            m.Motion.ReceiverAt = taken;
        }
        if(f.GiverAt is { } given) {
            if(m.Motion.GiverAt != given) peak(actor, given, false);
            m.Motion.GiverAt = given;
        }
    }

    // (the face they chose is worn in a DPS too: it stays as it is)
    private static bool Reacts(FaceMood m, in FaceFacts f) => m.In && !(m.Idle && f.Idle != null);

    private void Struck(FaceMood m, float speed, double now) {
        var hard = MathF.Sqrt(Math.Clamp(speed / 3f, 0f, 1f));
        m.Motion.Impact(m, now, speed);
        m.Arousal = MathF.Min(1f, m.Arousal + (m.Giver ? 0.025f : 0.04f) + 0.11f * hard);
        // (the thrust's own reaction: harder and further in - stronger; not every one)
        if(random.NextDouble() >= (m.Giver ? 0.35 : 0.6) * (0.5 + 0.5 * hard) || now - m.FlashAt <= 0.35) return;
        FaceDelta[] pose;
        if(m.Giver) pose = m.Arousal > 0.7 && random.NextDouble() < 0.4 ? FaceGiverMoan : random.NextDouble() < 0.5 ? FaceGiverOpen : FaceGiverLidded;
        else {
            var roll = random.NextDouble();
            pose = hard > 0.7 && roll < 0.2 ? FaceGasp : m.Arousal > 0.55 && roll < 0.6 ? FaceMoan : FaceWince;
        }
        m.React(pose, 0.55f + 0.45f * hard, 0.12 + 0.25 * hard, 0.5 + 0.4 * m.Arousal, now);
    }

    private void Driven(FaceMood m, float arousal, int show, double now) {
        m.Arousal = arousal >= 0 ? MathF.Max(m.Arousal, arousal) : MathF.Min(m.Arousal, -arousal);
        if(show == 1) {
            m.Motion.BeatAt = now;
            // (coming: the strongest face there is, held through the wave)
            var pose = m.Giver ? (random.NextDouble() < 0.5 ? FaceGiverStrain : FaceGiverMoan) : (random.NextDouble() < 0.55 ? FaceGasp : FaceMoan);
            m.React(pose, 1f, 0.45, 0.55, now);
        } else if(show == 2) {
            m.Motion.RestAt = now;
            m.React(m.Giver ? FaceGiverLidded : (random.NextDouble() < 0.5 ? FaceRelaxed : FaceSmile), 0.8f, 2.6, 2.2, now);
            m.NextIdle = now + 5 + random.NextDouble() * 4;
        } else if(show == 3) {
            m.Motion.StrainAt = now;
            if(now - m.FlashAt > 0.3) m.React(m.Giver ? FaceGiverStrain : FaceWince, 0.85f, 0.25, 0.35, now);
        }
    }

    /// <summary>One mood a frame on. False: there's nothing left of it, it goes.</summary>
    private bool On(nint actor, FaceMood m, in FaceFacts f, double now, float dt) {
        if(!f.There) return false;
        // (a Lalafell: only an idle face - nothing of a DPS's)
        if(f.Lalafell) {
            if(f.Idle == null) return false;
            m.In = m.Mouth = m.Giver = false;
        }
        var shown = actor == Demo.Actor;
        // (an idle face: once the DPS's own face has faded out, not over it)
        var idle = shown ? null : f.Idle;
        // Clearing an idle selection should never trigger a DPS ending pose.
        if(m.Idle && idle == null && !m.In && !shown) return false;
        if(idle == null) m.Idle = false;
        else if(!m.Idle && m.Show <= 0f) {
            var (received, given) = (m.Motion.ReceiverAt, m.Motion.GiverAt);   // (still coming: that isn't new again)
            m.Anew();
            (m.Motion.ReceiverAt, m.Motion.GiverAt) = (received, given);
            m.Idle = true;
            m.Mouth = m.Giver = false;
            m.Motion.IdleTempo = .92f + .16f * (float)random.NextDouble();
            m.EndedAt = -10;
        }
        // (a drag, a sip and the rest while a DPS's face is on, or on its way out: over that one)
        m.Sign = m.Idle ? idle?.Sign ?? default : m.Mouth || shown ? default : f.Over;
        // (the tongue in first, then the lips round it)
        var propOver = m.Idle ? 0 : Math.Clamp(m.Sign.Weight / PropFaces.Takes, 0, 1) * (1 - m.Motion.TongueMix);
        m.PropOver = m.Idle ? 0 : m.PropOver + Math.Clamp(propOver - m.PropOver, -5 * dt, 5 * dt);
        Choose(m, m.Idle ? idle : null, f.Dps, shown, now);
        m.ArousalShown += (m.Arousal - m.ArousalShown) * (1f - MathF.Exp(-dt / 0.7f));
        var waveTime = now - m.Motion.ReceiverAt - ReceiverBuild;
        m.Motion.Advance(m, now, dt, waveTime >= 0 && waveTime < ReceiverPeak ? ReceiverWave(waveTime) : 0f, shown);
        if(!Shows(m, idle != null, shown, now, dt)) return false;
        if(now > m.NextBlink) { m.BlinkAt = now; m.NextBlink = now + 2.5 + random.NextDouble() * 4; }
        return true;
    }

    /// <summary>Which face it is now: an idle one's, else the DPS's own as it's set, or the one that's demonstrated.</summary>
    private static void Choose(FaceMood m, WornIdle? worn, in FaceChoice dps, bool shown, double now) {
        m.IdleMouthStrength = worn?.Mouth ?? 0;
        m.IdleCheekStrength = worn?.Cheeks ?? 0;
        var on = worn != null || dps.On;
        m.TongueWanted = (worn?.Tongue ?? (m.Giver ? dps.GiverTongue : dps.Tongue)) && (on || shown) && !m.GameFaceOn && (m.Idle || m.Sign.Weight < .02f);   // (given way to an animation's own expression: the tongue in too)
        m.DroolWanted = (worn?.Drool ?? dps.Drool) && (on || shown);
        m.Strength = on ? Math.Clamp(worn?.Strength ?? dps.Strength, 0f, m.Idle ? MaxIdleStrength : 1.5f) : 0f;
        if(shown) {
            m.StyleParts = FaceAll;
            m.MouthStyle = null;
            if(m.Style?.Id == AhegaoStyle) m.TongueWanted = true;
            if(m.Strength < 0.5f) m.Strength = 1f;
            return;
        }
        ExprStyle? style = null;
        (m.StyleParts, m.MouthStyle) = (FaceAll, null);
        if(worn is { } idle) (style, m.StyleParts, m.MouthStyle) = IdleStyles(idle.Style, idle.MouthStyle);
        else if(on) style = ReactiveStyle(m.Giver ? dps.GiverStyle : dps.Style);
        if(ReferenceEquals(m.Style, style)) return;
        m.Style = style;
        m.StyleStart = m.StyleAt = now;
        m.Kick = m.StyleMouth = 0;
    }

    /// <summary>How much of it shows, and how far gone it is: up while it's on, away once it's over. False: it's gone.</summary>
    private bool Shows(FaceMood m, bool idleNext, bool shown, double now, float dt) {
        if(m.Idle) {
            // (the idle face: eased in, and kept)
            m.Show = m.Style == null ? 0f : MathF.Min(1f, m.Show + dt / 0.3f);
            m.Arousal = 0.15f;
            return true;
        }
        if(m.In) {
            m.Show = Math.Clamp(m.Show + (idleNext ? -dt : dt) / 1.2f, 0f, 1f);   // (the face they chose instead: once this one's out)
            var quiet = now - m.LastImpact > 1.4 && m.Motion.Voice < .06f && m.Motion.Tension < .05f;
            m.Arousal = MathF.Max(0.15f, m.Arousal - dt * (quiet ? .15f : .055f));
            m.EndedAt = -10;
            // (quiet a while: now and then a smile, a flustered smirk)
            if(shown || now <= m.NextIdle || !quiet || m.Motion.Rest >= .05f || now - m.Motion.BeatAt <= 2) return true;
            m.NextIdle = now + 7 + random.NextDouble() * 8;
            if(now - m.FlashAt > 2) m.React(m.Giver ? FaceGiverSmile : random.NextDouble() < 0.5 ? FaceSmile : FaceSmirk, 0.65f, 1.2, 1.2, now);
            return true;
        }
        // (over: a smirk, then the face its own again)
        if(m.EndedAt < 0) {
            m.EndedAt = now;
            if(m.Motion.Tension < .1f && m.Motion.Rest < .1f && now - m.Motion.BeatAt > 2) m.React(FaceSmirk, 0.7f, 2.5, 2.0, now);
        }
        m.Show = MathF.Max(0f, m.Show - dt / 4.5f);
        return m.Show > 0f || idleNext;   // (an idle face: it comes in next)
    }

    // ---------------------------------------------------------------- worn

    /// <summary>The face as its mood has it, onto what the game has it doing: the steady face for how far gone, the reaction, the blink and
    /// the rest, bone by bone; the bones hung on them moved along.</summary>
    /// <param name="picking">The mouth held open while the drool's spot is picked: nothing of what goes on.</param>
    private unsafe void Wear(nint actor, FaceMood m, in FaceFacts f, double now, bool picking = false) {
        var pose = FacePose(actor, alternateJaw: true);
        if(pose == null || pose->Skeleton == null) return;
        var count = Math.Min(Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length), pose->Skeleton->ReferencePose.Length);
        count = Math.Min(count, pose->Skeleton->ParentIndices.Length);
        if(count <= 0 || count > 1024) return;
        // (an idle face that gives way to an animation's own expression: off while one plays - as seen last frame, below)
        var givesWay = m.Idle && f.GivesWay;
        if(!givesWay) { m.GameFace = 0; m.GameFaceOn = false; }
        var names = FaceBoneIndex(pose);
        var last = LastOn(actor, pose, names, count);
        using var lentGame = Spare.Array(count, out hkQsTransformf[] game);
        using var lentLocal = Spare.Array(count, out (Vector3 At, Quaternion Turn, Vector3 Size)[] local);
        using var lentSizes = Spare.Array(count, out Vector3[] sizes);
        using var lentResult = Spare.Array(count, out hkQsTransformf[] result);
        var cards = !picking && actor == Demo.Actor && Demo.Cycling;
        work.Begin(pose, names, m, now, picking, cards ? Demo.Left(now) : null, game, local, sizes);
        work.Read(last);
        if(givesWay) GiveWay(actor, m, work.GameFace());
        work.TakeOff(EyesOnTarget(actor, m, f, now));
        if(m.Style is { } style) work.Style(styles.At(actor, m, style, now, cards),
            m.Idle && m.MouthStyle is { } mouth ? styles.At(actor, m, mouth, now, cards, mouthPart: true) : null);
        else work.Steady();
        work.Chew();
        work.Reactions();
        work.Sign();
        work.Response();
        work.Glance();
        var tongue = m.Idle && f.Idle is { } idle ? idle.TongueSet : f.Dps.TongueSet;
        work.Tongue(tongue.X, tongue.Y, f.NarrowMouth);
        work.Blink();
        // (Export Pose: the frame picked on its slider, held - FacePose.cs)
        var held = picking ? null : export.Held(actor, count);
        work.Write(last, result, held, f.Selfie);
        if(!picking) {
            export.Keep(actor, m, local, now);
            export.Take(actor, held != null, pose, result);
        }
        work.KeepLips(last, result);
        drawn.Add((last, (nint)pose, count));
        m.FacePosed = true;
    }

    /// <summary>What was written last on this face. Another one, by its bones: nothing yet. (A redraw can swap to another face with precisely the
    /// same number of bones.)</summary>
    private unsafe FaceWrite LastOn(nint actor, hkaPose* pose, Dictionary<string, int> names, int count) {
        var root = names.TryGetValue("j_f_bero_01", out var index) && (uint)index < (uint)count ? ToVector(pose->Skeleton->ReferencePose[index].Translation) : Vector3.Zero;
        var rig = Skeletons.Of(pose);
        if(writes.TryGetValue(actor, out var last) && last.Rig == rig && last.TongueRoot == root && last.Base.Length == count) return last;
        ByAddress.MakeRoom(writes, 64, actor);
        return writes[actor] = new FaceWrite { Rig = rig, TongueRoot = root, Base = new hkQsTransformf[count], Result = new hkQsTransformf[count] };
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

    /// <summary>Someone targeted - the eyes on them (the game's look): how far, 0 to 1, eased. The rolled-back eyes and
    /// the ahegao keep theirs.</summary>
    private float EyesOnTarget(nint actor, FaceMood m, in FaceFacts f, double now) {
        if(f.Lens > 0) return SmoothStep(f.Lens) * (1f - EyesRolledBack(actor));
        var on = f.Targets && !RollsEyes(m);
        var (weight, at) = eyesOnTarget.TryGetValue(actor, out var was) ? was : (0f, now);
        var dt = (float)Math.Clamp(now - at, 0, 0.1);
        weight = Math.Clamp(weight + (on ? 1f : -1f) * dt * 4f, 0f, 1f);
        ByAddress.MakeRoom(eyesOnTarget, 64, actor);
        if(weight > 0f || on) eyesOnTarget[actor] = (weight, now); else eyesOnTarget.Remove(actor);
        return SmoothStep(weight);
    }

    /// <summary>Eyes this expression rolls back (Eyes Rolling Back, Ahegao): they stay so - not on a target, nor a camera.</summary>
    private static bool RollsEyes(FaceMood m) => m.Style?.Id is 14 or AhegaoStyle && (m.StyleParts & FaceUpper) != 0;

    // (how far each one's eyes are rolled back now, as worn - eased, so a face changed for another doesn't snap them)
    private readonly Dictionary<nint, (float Weight, double At)> eyesRolled = ByAddress.Map<(float Weight, double At)>();

    /// <summary>...how far, 0 to 1: as much of it as the face is showing.</summary>
    internal float EyesRolledBack(nint actor) {
        var now = clock.Elapsed.TotalSeconds;
        var want = Of(actor) is { } m && RollsEyes(m) ? Math.Clamp(m.Show * (1f - m.KissHide) * (m.Idle ? 1f - m.Sign.Weight : 1f) * (1f - m.GameFace), 0f, 1f) : 0f;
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
}
