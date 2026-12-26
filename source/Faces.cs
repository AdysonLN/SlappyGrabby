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
public sealed partial class Plugin {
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
    }
    // (Drawn: the bones as drawn after our write - Customize+ & co on top - taken once the frame's rendered)
    internal sealed class FaceWrite {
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

    private readonly Dictionary<nint, FaceMood> faceMoods = ByAddress.Map<FaceMood>();
    private readonly Dictionary<nint, FaceWrite> faceWrites = ByAddress.Map<FaceWrite>();
    private readonly System.Collections.Concurrent.ConcurrentQueue<(nint Actor, float Speed)> faceImpacts = new();
    // (the timeline's sequence driving a face: how far gone at least (a minus: set to that - calming down), and a face to
    // show now - 1 coming, 2 the glow after, 3 about to)
    private readonly System.Collections.Concurrent.ConcurrentQueue<(nint Actor, float Arousal, int Show)> faceDrive = new();
    internal void FaceDrive(nint actor, float arousal, int show = 0) { if(actor != 0) faceDrive.Enqueue((actor, arousal, show)); }
    private readonly Random faceRandom = new();
    private static HashSet<string>? mouthBones;

    /// <summary>Further than 16 m from the camera: faces, the mouth, the holes and the shaft aren't posed (too small to see).
    /// Never you, nor anyone within 5 m of you.</summary>
    private const float PosedWithin = 16f, PosedRoundYou = 5f;
    private bool FarFromCamera(nint actor) => FarFromCamera(actor, PosedWithin);

    /// <summary>The same, this far from the camera (never you, nor anyone within 5 m of you).</summary>
    private bool FarFromCamera(nint actor, float within) => FarAway(actor, within) || OffScreen(actor);

    /// <summary>Only by how far from the camera - on the screen or not (what's heard, a rope whose ends are both off it).</summary>
    internal static bool FarAway(nint actor, float within) {
        if(!Root(actor, out var at, out _, out _)) return false;
        if(SelfActor() is { } self) {
            if(self.Address == actor) return false;
            if(Root(self.Address, out var mine, out _, out _) && Vector3.Distance(mine, at) <= PosedRoundYou) return false;
        }
        return CameraPosition(out var camera) && Vector3.Distance(camera, at) > within;
    }

    // (who's off the screen this frame - worked out once each, a frame)
    private readonly Dictionary<nint, bool> offScreenNow = new();
    private int offScreenFrame = -1;
    private const float OffScreenNeverWithin = 2f;   // (m from you: posed whether they're on the screen or not)

    /// <summary>Not on the screen at all this frame - behind the camera, or off to a side by more than their own size:
    /// nothing of them to pose for. Never you, nor anyone right by you, nor in GPose (the camera's anywhere).</summary>
    private bool OffScreen(nint actor) {
        if(actor == 0 || Client.IsGPosing || viewSize.X < 1 || viewSize.Y < 1) return false;
        if(offScreenFrame != renderFrame) { offScreenFrame = renderFrame; offScreenNow.Clear(); }
        if(offScreenNow.TryGetValue(actor, out var known)) return known;
        var off = false;
        try {
            if(SelfActor() is { } self && self.Address != actor && Root(actor, out var at, out _, out var scale) && CameraPosition(out var camera) &&
               !(Root(self.Address, out var mine, out _, out _) && Vector3.Distance(mine, at) <= OffScreenNeverWithin)) {
                var size = MathF.Max(scale.Y, 0.3f);
                var middle = at + Vector3.UnitY * (0.9f * size);
                var around = 2.2f * size;
                if(Vector3.Distance(camera, middle) >= around + 1f) {
                    if(!GameGui.WorldToScreen(middle, out var screen, out _)) off = true;   // (behind the camera)
                    else {
                        var sideways = SafeNormal(Vector3.Cross(SafeNormal(middle - camera, Vector3.UnitZ), Vector3.UnitY), Vector3.UnitX);
                        if(GameGui.WorldToScreen(middle + sideways * around, out var edge, out _) && float.IsFinite(screen.X + screen.Y + edge.X + edge.Y)) {
                            var wide = Vector2.Distance(screen, edge);
                            off = !(screen.X > viewAt.X - wide && screen.X < viewAt.X + viewSize.X + wide && screen.Y > viewAt.Y - wide && screen.Y < viewAt.Y + viewSize.Y + wide);
                        }
                    }
                }
            }
        } catch(Exception) { off = false; }
        offScreenNow[actor] = off;
        return off;
    }

    /// <summary>Nothing of these two to pose for this frame: both far off or off the screen (never with you in it).</summary>
    private bool BothUnseen(nint a, nint b) => FarFromCamera(a) && FarFromCamera(b);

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

    // Keep fm exactly two values for older clients. Only local GPose profiles pass an actor's settings.
    private string FaceMoodState(Settings? profile = null) {
        var s = profile ?? mainConfig;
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
            foreach(var (from, on, which, _) in dpsNow) {
                if(!DpsHand(which)) Mood(on, false, which == 2);   // (a hand's owner: no face for it)
                // (a hand on a pussy: she's the one taking it - whether or not the fingers are in her yet)
                // (...or fingering the butthole, whatever's in front)
                Mood(from, !(DpsHand(which) && (DpsAnal(from, on, which) || Fingered(from) == true)), false);
            }
        // (strokes this game wasn't told the DPS of - a pair on themselves: their face too; fingered: hers is the taking face)
        if(config.Enabled) foreach(var (from, _, _, finger) in handStrokesNow) Mood(from, !finger, false);
        // (their breasts played with by Grab Tits: the taking face)
        if(config.Enabled) foreach(var (_, on) in grabTitsNow) Mood(on, false, false);
        // (the test prop in one of your spots: your face as for a pair's)
        if(config.Enabled && DpsPropWorking() is >= 0 and <= 2 and var propSpot && SelfActor() is { } propOn) Mood(propOn.Address, false, propSpot == 2);
        if(config.Enabled) foreach(var (toyOn, toySpot) in ToyboxTaken()) Mood(toyOn, false, toySpot == 2);
        if(config.Enabled) NoteFaceClimaxes(now, Mood);
        if(config.Enabled) foreach(var (owner, activity) in faceActivity)
            if(faceMoods.TryGetValue(owner, out var face) && face.In)
                (face.StrokeRate, face.VoiceEnergy) = activity;
        if(exprDemoUntil > 0 || exprDemoAsk != 0) ExpressionDemoStep(now, Mood);   // (dev: the expression demo on you)
        while(faceVoices.TryDequeue(out var cue)) {
            if(!faceMoods.TryGetValue(cue.Actor, out var face) || !face.In || cue.Actor == exprDemoActor) continue;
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
                Flash(m, pose, 0.55f + 0.45f * hard, 0.12 + 0.25 * hard, 0.5 + 0.4 * m.Arousal, now);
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
                Flash(m, pose, 1f, 0.45, 0.55, now);
            } else if(drive.Show == 2) {
                m.Motion.RestAt = now;
                Flash(m, m.Giver ? FaceGiverLidded : (faceRandom.NextDouble() < 0.5 ? FaceRelaxed : FaceSmile), 0.8f, 2.6, 2.2, now);
                m.NextIdle = now + 5 + faceRandom.NextDouble() * 4;
            } else if(drive.Show == 3) {
                m.Motion.StrainAt = now;
                if(now - m.FlashAt > 0.3) Flash(m, m.Giver ? FaceGiverStrain : FaceWince, 0.85f, 0.25, 0.35, now);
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
            var idleFace = m.In || actor == exprDemoActor ? null : IdleFaceFor(actor);
            // Clearing an idle selection should never trigger a DPS ending pose.
            if(m.Idle && idleFace == null && !m.In && actor != exprDemoActor) {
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
            m.Sign = m.Idle ? idleFace?.Sign ?? default : RpFaceOver(actor, m);
            // (the tongue in first, then the lips round it)
            var propOver = m.Idle ? 0 : Math.Clamp(m.Sign.Weight / RpFaceTakes, 0, 1) * (1 - m.Motion.TongueMix);
            m.PropOver = m.Idle ? 0 : m.PropOver + Math.Clamp(propOver - m.PropOver, -5 * dt, 5 * dt);
            m.IdleMouthStrength = idleFace?.Mouth ?? 0;
            m.IdleCheekStrength = idleFace?.Cheeks ?? 0;
            var (enabled, strength, styleId, tongue, drool) = m.Idle && idleFace is { } idle
                ? (true, idle.Strength, idle.Style, idle.Tongue, idle.Drool) : FaceSettingsOf(actor, m.Giver);
            m.TongueWanted = tongue && (enabled || actor == exprDemoActor) && !m.GameFaceOn && (m.Idle || m.Sign.Weight < .02f);   // (given way to an animation's own expression: the tongue in too)
            m.DroolWanted = drool && (enabled || actor == exprDemoActor);
            m.Strength = enabled ? Math.Clamp(strength, 0f, m.Idle ? MaxIdleStrength : 1.5f) : 0f;
            if(actor == exprDemoActor) {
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
            m.Motion.Advance(m, now, dt, waveTime >= 0 && waveTime < ReceiverPeak ? ReceiverWave(waveTime) : 0f, actor == exprDemoActor);
            if(m.In) {
                m.Show = MathF.Min(1f, m.Show + dt / 1.2f);
                var quiet = now - m.LastImpact > 1.4 && m.Motion.Voice < .06f && m.Motion.Tension < .05f;
                m.Arousal = MathF.Max(0.15f, m.Arousal - dt * (quiet ? .15f : .055f));
                m.EndedAt = -10;
                // (quiet a while: now and then a smile, a flustered smirk)
                if(actor != exprDemoActor && now > m.NextIdle && quiet && m.Motion.Rest < .05f && now - m.Motion.BeatAt > 2) {
                    m.NextIdle = now + 7 + faceRandom.NextDouble() * 8;
                    if(now - m.FlashAt > 2) Flash(m, m.Giver ? FaceGiverSmile : faceRandom.NextDouble() < 0.5 ? FaceSmile : FaceSmirk, 0.65f, 1.2, 1.2, now);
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
                        Flash(m, FaceSmirk, 0.7f, 2.5, 2.0, now);
                }
                m.Show = MathF.Max(0f, m.Show - dt / 4.5f);
                if(m.Show <= 0f && idleFace == null) { (gone ??= new()).Add(actor); continue; }   // (an idle face: it comes in next)
            }
            if(now > m.NextBlink) { m.BlinkAt = now; m.NextBlink = now + 2.5 + faceRandom.NextDouble() * 4; }
            // (kissing - or kissed on the lips: the game's pucker shows, ours eased off till it's over)
            var kissing = false;
            foreach(var k in kissNow) if(k.Kisser == actor || (k.Target == actor && k.Vertex == KissLipsVertex)) { kissing = true; break; }
            m.KissHide = Math.Clamp(m.KissHide + (kissing ? dt : -dt) / 0.25f, 0f, 1f);
            if(m.KissHide >= 0.999f) continue;
            // (it in their mouth: the mouth's its own face - none of these; far off: not posed)
            if(actor != picking?.Actor && (m.Strength > 0.001f || !m.Idle && (m.Sign.Weight > 0 || m.PropOver > 0)) && !m.Mouth && !FarFromCamera(actor)) WearFace(actor, m, now);
        }
        if(gone != null) foreach(var who in gone) { faceMoods.Remove(who); faceWrites.Remove(who); styleNow.Remove(who); styleNowMouth.Remove(who); }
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

    internal static void Flash(FaceMood m, FaceDelta[] pose, float peak, double hold, double fade, double now) {
        // (the one showing now: kept, fading from as strong as it is)
        var showing = m.Flash != null ? FlashEnvelope(m, now) * m.FlashPeak : 0f;
        var prevLeft = m.Prev != null ? m.PrevWeight * PrevFade(m, now) : 0f;
        if(showing >= prevLeft) { m.Prev = m.Flash; m.PrevWeight = showing; m.PrevAt = now; }
        m.Flash = pose; m.FlashPeak = peak; m.FlashAt = now; m.FlashHold = hold; m.FlashFade = fade;
    }

    private const double FlashRise = 0.2;

    /// <summary>A reaction's strength now (0..1): eased in, held, eased out - smooth at both ends.</summary>
    internal static float FlashEnvelope(FaceMood m, double now) {
        var t = now - m.FlashAt;
        double e = t < FlashRise ? t / FlashRise : t < FlashRise + m.FlashHold ? 1.0 : Math.Max(0.0, 1.0 - (t - FlashRise - m.FlashHold) / m.FlashFade);
        e = Math.Clamp(e, 0, 1);
        return (float)(e * e * (3 - 2 * e));
    }

    /// <summary>How much of the replaced reaction is left (over a third of a second, eased).</summary>
    internal static float PrevFade(FaceMood m, double now) {
        var x = Math.Clamp(1.0 - (now - m.PrevAt) / 0.35, 0, 1);
        return (float)(x * x * (3 - 2 * x));
    }

    /// <summary>The face as its mood has it: the steady face for how far gone, the reaction, the blink - each blended onto
    /// what the game has it doing, bone by bone; the bones hung on them moved along.</summary>
    private readonly Dictionary<nint, (Rig Rig, Vector3 TongueRoot, Vector3[] Offsets)> faceShapes = ByAddress.Map<(Rig Rig, Vector3 TongueRoot, Vector3[] Offsets)>();

    /// <summary>The lip bones spread for a female Au Ra's tongue out: the corners most, the middle of the lips less.</summary>
    private static readonly (string Bone, float Part)[] AuRaMouthWiden = {
        ("j_f_uslip", .16f), ("j_f_dslip", .16f),
        ("j_f_umlip_02", .11f), ("j_f_dmlip_02", .11f),
        ("j_f_umlip_01", .07f), ("j_f_dmlip_01", .07f),
    };

    internal static unsafe bool DrawnAuRaFemale(nint actor) {
        if(actor == 0) return false;
        var character = (FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)actor;
        var draw = character->GameObject.DrawObject;
        if(draw != null && draw->Object.GetObjectType() == FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType.CharacterBase) {
            var characterBase = (FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase*)draw;
            if(characterBase->GetModelType() != FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase.ModelType.Human) return false;
            var human = (FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Human*)characterBase;
            return human->Customize.Race == 6 && human->Customize.Sex == 1;
        }
        return character->DrawData.CustomizeData.Race == 6 && character->DrawData.CustomizeData.Sex == 1;
    }

    private unsafe void WearFace(nint actor, FaceMood m, double now, bool picking = false) {
        var pose = FacePose(actor, alternateJaw: true);
        if(pose == null || pose->Skeleton == null) return;
        var count = Math.Min(Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length), pose->Skeleton->ReferencePose.Length);
        count = Math.Min(count, pose->Skeleton->ParentIndices.Length);
        if(count <= 0 || count > 1024) return;
        var parents = pose->Skeleton->ParentIndices;
        var sign = m.Sign;
        var signAmount = sign.Weight * (1f - m.KissHide);
        // (an idle face that gives way to an animation's own expression: off while one plays - as seen last frame, below)
        var givesWay = m.Idle && !IdleFaceThroughEmotes(actor) && !JustIdling(actor);
        if(!givesWay) { m.GameFace = 0; m.GameFaceOn = false; }
        // (a prop's face over a DPS's: the brows and the eyes stay the DPS's, the mouth and the cheeks are the prop's)
        var layered = !m.Idle && (sign.Weight > 0 || m.PropOver > 0);
        var faceShow = m.Strength > .001f ? m.Show * (1f - m.KissHide) * (1f - m.GameFace) : 0;
        var baseShow = faceShow * (1 - sign.Weight);
        var show = baseShow + signAmount;
        if(layered) baseShow = faceShow;
        var baseAmount = baseShow * MathF.Min(m.Strength, 1f);
        var amount = baseAmount + (layered ? 0 : signAmount);
        var mouthLeft = 1 - SmoothStep(m.PropOver);
        var over = MathF.Max(m.Strength - 1f, 0f);   // (past 100%: each pose pushed further than it goes)
        var previewing = !picking && actor == exprDemoActor && exprCycling;
        if(previewing) {
            // Return to neutral briefly between cards so a new pose doesn't snap onto the face.
            var fade = (float)Math.Clamp(Math.Min(now - m.StyleStart, exprDemoUntil - now) / 0.25, 0, 1);
            amount *= fade * fade * (3 - 2 * fade);
        }
        // A redraw can swap to another face with precisely the same number of bones.
        var names = FaceBoneIndex(pose);
        var tongueRoot = names.TryGetValue("j_f_bero_01", out var index) && (uint)index < (uint)count
            ? V(pose->Skeleton->ReferencePose[index].Translation) : Vector3.Zero;
        var knownRig = faceShapes.TryGetValue(actor, out var saved);
        var changedRig = !knownRig || saved.Rig != Skeletons.Of(pose) ||
            saved.TongueRoot != tongueRoot || saved.Offsets.Length != count;
        if(changedRig && knownRig) faceWrites.Remove(actor);
        // (what the game has: our last write undone if nothing's posed it since)
        if(!faceWrites.TryGetValue(actor, out var w) || w.Base.Length != count) faceWrites[actor] = w = new FaceWrite { Base = new hkQsTransformf[count], Result = new hkQsTransformf[count] };
        // (...or still as it was drawn: not posed again by the game, but changed after us - Customize+ & co. Taken as a
        // new pose, their change went on twice: the face's C+ sizes doubled on every frame the game left the face be)
        var drawn = w.Drawn is { } wasDrawn && wasDrawn.Length == count ? wasDrawn : null;
        w.Drawn = null;
        using var lentGame = Spare.Array(count, out hkQsTransformf[] game);
        for(var i = 0; i < count; i++) {
            var now_ = pose->ModelPose[i];
            game[i] = w.Result[i].Rotation.W != 0 && (SameBone(now_, w.Result[i]) || (drawn != null && Near(now_, drawn[i]))) ? w.Base[i] : now_;
        }
        // (each bone against the one it hangs on)
        using var lentLocal = Spare.Array(count, out (Vector3 At, Quaternion Turn, Vector3 Size)[] local);
        for(var i = 0; i < count; i++) {
            int p = parents[i];
            local[i] = p >= 0 && p < i ? Relative(game[p], game[i]) : (V(game[i].Translation), Q(game[i].Rotation), V(game[i].Scale));
        }
        if(givesWay) {
            // (the game's own face, off its rest: the brows, cheeks and lips - not the lids (blinks) nor the eyes. Past a
            // few degrees or a millimetre and a half on any of them: an expression's playing; back under half that: over)
            var tells = FaceTells(pose);
            var seen = 0f;
            for(var i = 0; i < count; i++) {
                if(!tells[i] || parents[i] < 0 || parents[i] >= i) continue;
                var rest = pose->Skeleton->ReferencePose[i];
                var turned = 2 * MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Dot(Quaternion.Normalize(local[i].Turn), Quaternion.Normalize(Q(rest.Rotation)))), 0, 1));
                var moved = Vector3.Distance(local[i].At, V(rest.Translation));
                seen = MathF.Max(seen, MathF.Max(turned / (3.5f * MathF.PI / 180), moved / 0.0015f));
            }
            var was = m.GameFaceOn;
            if(seen >= 1) m.GameFaceOn = true; else if(seen <= 0.5f) m.GameFaceOn = false;
            if(LoggingOn && was != m.GameFaceOn) Log.Trace("face", $"{actor:X}: the animation's own expression {(m.GameFaceOn ? "on" : "over")} ({seen:0.##})");
            m.GameFace += ((m.GameFaceOn ? 1f : 0f) - m.GameFace) * (1f - MathF.Exp(-Math.Clamp(lastDt, 0.001f, 0.05f) / 0.12f));
        }
        var skip = m.Mouth ? (mouthBones ??= MouthBoneSet()) : null;
        // (someone targeted: the eyes on them - the game's own look, the expression leaves the eyes alone. Not with the
        // eyes rolled back - those stay rolled)
        var eyesFree = EyesOnTarget(actor, m, now);
        // (the character's own face - Customize+ and the like: its sizes kept as they are; where it moves a bone, learned
        // while no face is being worn, and kept too - the expressions go on top of that face, not the game's plain one)
        var shape = saved.Offsets;
        if(changedRig || shape == null) {
            ByAddress.MakeRoom(faceShapes, 64, actor);
            // (no moves of its own learned off the face as it was then: that was whatever the face was doing - an emote's
            // smile, a face pose, last moment's expression - and it stayed under every expression after, a smirk at low
            // strength. Customize+'s moves go on after ours anyway; the face's sizes are still kept, below)
            shape = new Vector3[count];
            faceShapes[actor] = (Skeletons.Of(pose), tongueRoot, shape);
        }
        using var lentSizes = Spare.Array(count, out Vector3[] sizes);
        for(var i = 0; i < count; i++) sizes[i] = local[i].Size;
        // (the animation's own expression taken off first - the face at rest, the eyes still looking where they look)
        var idleLook = m.Idle && m.Style is { } worn ? IdleLookFor(worn.Id) : null;
        // A game animation can move the jaw root independently of the lip bones.
        // (combined: the lips go by the mouth's expression - none: the mouth left as it is; the eyes' blinks and winks only
        // with the eyes worn)
        var mouthLook = m.Idle && m.MouthStyle is { } mouthWorn ? IdleLookFor(mouthWorn.Id) : (m.StyleParts & FaceMouth) != 0 ? idleLook : null;
        var upperLook = (m.StyleParts & FaceUpper) != 0 ? idleLook : null;
        var closedJaw = mouthLook is { Lips: not IdleLipPose.Parted } && names.TryGetValue("j_ago", out var rootJaw) ? rootJaw : -1;
        for(var i = 0; i < count; i++) {
            if(parents[i] < 0 || parents[i] >= i || (i != closedJaw && KeepFaceBone(pose, i))) continue;
            var rest = pose->Skeleton->ReferencePose[i];
            local[i] = (Vector3.Lerp(local[i].At, V(rest.Translation) + shape[i], show), Quaternion.Slerp(local[i].Turn, Q(rest.Rotation), show), local[i].Size);
        }
        // the steady face: calm to strained, by how far gone - or the style, moving
        var styled = m.Style != null;
        var split = m.Idle && (m.IdleMouthStrength != m.Strength || m.IdleCheekStrength != m.Strength);
        if(m.Style is { } style) {
            var styleWeight = previewing ? amount : baseAmount;
            // (combined: the eyes, brows and the rest from the one; the mouth and cheeks from the other - or left alone)
            Blend(StyleMoving(actor, m, style, now), styleWeight, splitMouth: split, parts: m.Idle ? m.StyleParts : FaceAll);
            if(m.Idle && m.MouthStyle is { } mouthStyle)
                Blend(StyleMoving(actor, m, mouthStyle, now, mouthPart: true), styleWeight, splitMouth: split, parts: FaceMouth | FaceCheeks);
        }
        else if(m.Giver) {
            Blend(FaceGiverSmile, amount * 0.8f * (1f - m.ArousalShown));
            Blend(FaceGiverFocus, amount * 0.85f * Math.Clamp((m.ArousalShown - 0.2f) / 0.5f, 0f, 1f));
            Blend(FaceGiverStrain, amount * 0.6f * Math.Clamp((m.ArousalShown - 0.75f) / 0.25f, 0f, 1f));
        } else if(!picking && !m.Idle) {
            Blend(FaceCalm, amount * 0.85f);
            Blend(FaceWorried, amount * 0.85f * Math.Clamp((m.ArousalShown - 0.15f) / 0.45f, 0f, 1f));
            Blend(FaceWince, amount * 0.7f * Math.Clamp((m.ArousalShown - 0.7f) / 0.3f, 0f, 1f));
        }
        if(mouthLook?.Gesture is IdleGesture.Chew or IdleGesture.Talk) {
            var slide = m.Motion.ChewSide * baseAmount;
            var round = m.Motion.RoundLips * baseAmount;
            foreach(var delta in mouthLook.Style.Face) {
                if(!names.TryGetValue(delta.Bone, out var joint) || joint >= count) continue;
                var bone = delta.Bone;
                var outward = bone.EndsWith("_l", StringComparison.Ordinal) ? -1 : 1;
                if(bone == "j_ago") local[joint].At.Z -= .0024f * slide;
                else if(bone.Contains("hoho") && outward * slide > 0)
                    local[joint].At += new Vector3(.001f, .0006f, .003f * outward) * MathF.Abs(slide);
                else if(bone.Contains("lip") && !bone.Contains("_02")) {
                    var pinch = bone.Contains("slip") ? .0045f : .0015f;
                    local[joint].At += new Vector3(.003f * round, 0, -.0012f * slide - outward * pinch * round);
                }
            }
        }
        // the reaction on top: up quick, held, eased off
        var faceOn = MathF.Max(m.Show, m.In ? 0f : 1f) * (1f - m.KissHide) * MathF.Min(m.Strength, 1f) * (1f - m.GameFace);
        // (a style: the reactions lighter, and only on the brows and cheeks - its mouth, tongue and eyes its own)
        var beforeReactions = skip;
        if(styled) { faceOn *= previewing ? 0f : 0.4f; skip = StyleSkip(skip); }
        if(m.Prev is { } prev) {
            var left = PrevFade(m, now);
            if(left <= 0f) m.Prev = null;
            else Blend(prev, m.PrevWeight * left * faceOn);
        }
        if(m.Flash is { } flash) {
            var env = FlashEnvelope(m, now);
            if(env <= 0 && now - m.FlashAt > FlashRise) m.Flash = null;
            else Blend(flash, env * m.FlashPeak * faceOn);
        }
        // Only reactions should skip the style's eyelids. A blink needs the full lid pose.
        skip = beforeReactions;
        var mouthKept = mouthLeft;
        mouthLeft = 1;
        if(signAmount > 0 && sign.Prop) {
            Blend(RpFaceLayers.Smile, signAmount * sign.Smile, guide: true);
            Blend(RpFaceLayers.SmileLips, signAmount * sign.Smile, guide: true);
            Blend(FaceLayers.Open, signAmount * sign.Open, guide: true);
            Blend(RpFaceLayers.Pucker, signAmount * sign.Pucker, guide: true);
            if(sign.Wide > 0) Blend(FaceLayers.Wide, signAmount * sign.Wide, guide: true);
            Blend(FaceBlink, signAmount * sign.Lids, guide: true);
            if(sign.LidLeft > 0) Blend(RpFaceLayers.LidLeft, signAmount * sign.LidLeft * (1 - sign.Lids), guide: true);
            if(sign.LidRight > 0) Blend(RpFaceLayers.LidRight, signAmount * sign.LidRight * (1 - sign.Lids), guide: true);
            // (the cheeks drawn in; a swallow: the chin up a moment)
            void Shift(string bone, Vector3 by) { if(names.TryGetValue(bone, out var index) && index < count) local[index].At += by * signAmount; }
            foreach(var (side, inward) in new[] { ("l", 1f), ("r", -1f) }) {
                Shift("j_f_hoho_" + side, new Vector3(-.0012f, 0, .0034f * inward) * (sign.Hollow * .2f));   // (the upper cheeks hardly: it's below them that they go in)
                Shift("j_f_dhoho_" + side, new Vector3(-.0010f, .0006f, .0042f * inward) * sign.Hollow);
            }
            Shift("j_f_dago", new Vector3(0, .0016f, 0) * sign.Swallow);
            if(sign.Round > 0) foreach(var (part, ahead, off, into) in RpFaceLayers.Round) foreach(var (side, inward) in new[] { ("l", 1f), ("r", -1f) }) {
                var by = new Vector3(ahead, off, into * inward);
                // (the inner edge of a lip goes along with the rest of it: only the difference)
                if(part.EndsWith("_02", StringComparison.Ordinal) && names.TryGetValue("j_f_" + part + "_" + side, out var inner) && inner < count && names.TryGetValue("j_f_" + part[..^1] + "1_" + side, out var outer) && parents[inner] == outer)
                    foreach(var (whole, a, o, i) in RpFaceLayers.Round) if(whole == part[..^1] + "1") by -= new Vector3(a, o, i * inward);
                Shift("j_f_" + part + "_" + side, by * sign.Round);
            }
        } else if(signAmount > 0) {
            // These layers have their own calibrated strength, independent of
            // the idle exaggeration slider. Leave the final blink pass intact.
            Blend(SignFaceLayers.Relaxed, signAmount, guide: true);
            Blend(SignFaceLayers.Smirk, signAmount * sign.Smile, guide: true);
            Blend(SignFaceLayers.Smile, signAmount * sign.Smile, guide: true);
            Blend(sign.Kind == Gesture.MouthStroke ? FaceLayers.Gasp : FaceLayers.Open, signAmount * sign.Open, guide: true);
            Blend(FaceBlink, signAmount * sign.Lids, guide: true);
            if(sign.Kind == Gesture.CheekHook) {
                PullCorner("l", -1, sign.PullLeft);
                PullCorner("r", 1, sign.PullRight);
                void PullCorner(string side, float direction, float pull) {
                    if(pull <= 0) return;
                    var shift = new Vector3(.004f, -.004f, direction * .012f) * pull * (1 - m.KissHide);
                    void Move(string part, float share) {
                        if(names.TryGetValue("j_f_" + part + "_" + side, out var index) && index < count)
                            local[index].At += shift * share;
                    }
                    Move("uslip", 1); Move("dslip", 1);
                    Move("umlip_01", .55f); Move("dmlip_01", .55f);
                    Move("hoho", .37f); Move("dhoho", .42f);
                }
            }
        }
        mouthLeft = mouthKept;
        if(!previewing && !picking && !m.Idle) {
            // Shared by Automatic and every style. Preserve the style's individual expression
            // while letting the jaw, eyelids and brow react on different time scales.
            var motion = m.Motion;
            var weights = FaceResponse(m);
            Blend(m.Giver ? FaceLayers.Focus : FaceLayers.Tense, amount * weights.Brow);
            Blend(m.Style?.Preview?.Beat == FaceBeat.Surprise ? FaceLayers.Gasp : FaceLayers.Open, amount * weights.Jaw);
            Blend(FaceLayers.Gasp, amount * motion.LipRound * .65f);
            Blend(FaceLayers.Wide, amount * motion.LidLift);
            Blend(FaceBlink, amount * weights.Lids);
            Blend(FaceLayers.Release, amount * motion.Rest * .48f);
        }
        if(!previewing && !picking) {
            var motion = m.Motion;
            // Apply one head-relative glance to both eyes, on top of the current gaze.
            // Convert through each eye's own rest axes so the two eyes stay parallel.
            foreach(var name in EyeBones) {
                if(!names.TryGetValue(name, out var i) || i >= count) continue;
                var rest = RestTurn(pose, i);
                local[i].Turn = motion.TurnEye(local[i].Turn, rest, amount * (1f - eyesFree));
            }
        }
        // Captured styles include their own matched tongue and jaw deltas. For other styles
        // borrow the opening from the capture, with room for movement from the original lips.
        var tongue = m.Motion;
        var mouthOpens = amount * mouthLeft;
        mouthLeft = 1;
        if(tongue.MouthClearance > 0 && m.Style?.CapturedTongue != true) {
            var opening = tongue.MouthClearance * Math.Clamp(mouthOpens * 1.65f, 0, 1);
            // Recorded game expressions also rotate the jaw root. The capture only turns
            // the facial jaw, so remove that extra root turn as the mouth opens.
            if(names.TryGetValue("j_ago", out var jaw) && jaw < count) {
                var p = parents[jaw];
                if(p >= 0 && p < jaw) {
                    var original = Relative(game[p], game[jaw]);
                    local[jaw].At = Vector3.Lerp(local[jaw].At, original.At, opening);
                    local[jaw].Turn = Quaternion.Slerp(local[jaw].Turn, original.Turn, opening);
                }
            }
            Blend(FaceLayers.TongueMouth, opening * (.86f + .11f * tongue.Jaw), true);
            Blend(FaceLayers.Tongue, amount, true);
        }
        if(tongue.TongueMix > 0) {
            foreach(var d in FaceLayers.Tongue) {
                if(!names.TryGetValue(d.Bone, out var i) || i >= count) continue;
                var depth = d.Bone == "j_f_bero_01" ? .2f : d.Bone == "j_f_bero_02" ? .4f : .65f;
                local[i].Turn = tongue.TurnTongue(local[i].Turn, depth * amount);
            }
            RetargetTongue(pose, names, local, shape, amount * tongue.TongueReach, layered ? 0 : sign.Weight);
        }
        // (the tongue tipped up or down as set - while it's out: bent along its length, most at its root)
        var lift = TongueLiftOf(actor, m.Idle);
        var swing = TongueSideOf(actor, m.Idle);
        var liftBy = amount * MathF.Max(tongue.TongueMix, m.Style?.CapturedTongue == true ? 1f : 0f);
        if((lift != 0 || swing != 0) && liftBy > 0.001f) {
            var by = MathF.PI / 180 * Math.Clamp(liftBy, 0f, 1f);
            foreach(var (bone, share) in TongueLiftShares) {
                if(!names.TryGetValue(bone, out var i) || i >= count) continue;
                local[i].Turn = Quaternion.Normalize(local[i].Turn * Quaternion.CreateFromYawPitchRoll(swing * by * share, 0, lift * by * share));
            }
        }
        // female Au Ra: their mouth is narrower - the lips spread a little while the tongue's out, so it fits through
        if(tongue.MouthClearance > 0 && DrawnAuRaFemale(actor)) {
            var widen = tongue.MouthClearance * Math.Clamp(mouthOpens * 1.65f, 0, 1);
            if(widen > .001f) foreach(var (bone, part) in AuRaMouthWiden) {
                if(!names.TryGetValue(bone + "_l", out var l) || !names.TryGetValue(bone + "_r", out var r) || l >= count || r >= count) continue;
                if(parents[l] != parents[r]) continue;   // (apart along the line between the two sides, in their parent's space)
                var across = local[l].At - local[r].At;
                local[l].At += across * (part * widen * .5f);
                local[r].At -= across * (part * widen * .5f);
            }
        }
        // a blink: shut and open again in a fifth of a second
        if(upperLook != null) {
            var closure = upperLook.Gesture == IdleGesture.Shut ? baseShow : baseAmount;
            // A full blink is already closed, even on an exaggerated expression.
            Blend(FaceBlink, closure * m.Motion.IdleClose, guide: true);
            if(m.Motion.Wink > 0) Blend(upperLook.Gesture == IdleGesture.WinkLeft ? IdleLids.Left : IdleLids.Right, baseShow * m.Motion.Wink, guide: true);
        }
        var b = now - m.BlinkAt;
        if(b >= 0 && b < 0.2 && (!styled || m.Style!.Blinks || !layered && sign.Weight > .5f))
            Blend(FaceBlink, (float)(b < 0.08 ? b / 0.08 : 1.0 - (b - 0.08) / 0.12) *
                MathF.Min(1f, MathF.Max(sign.Weight, m.Strength) + 0.3f) * (1f - m.KissHide), guide: m.Idle);
        // (back to the character's space: each from the one it hangs on - and written)
        using var lentResult = Spare.Array(count, out hkQsTransformf[] result);
        var pop = upperLook?.Gesture == IdleGesture.DoubleTake
            ? m.Motion.EyePop * baseAmount * MathF.Min(1.45f, 1 + over * .2f) : 0;
        int popHead = -1, popLeft = -1, popRight = -1;
        // (Export Pose: the frame picked on its slider, held - FacePose.cs)
        var heldFrame = picking ? null : HeldFaceFrame(actor, count);
        var selfieEyes = heldFrame == null && eyesFree >= .999f && phoneUp && phoneCam == 0 && SelfActor()?.Address == actor;
        if((pop > .001f || selfieEyes) && names.TryGetValue("j_kao", out var popRoot)) {
            popHead = popRoot;
            if(names.TryGetValue("j_f_eye_l", out var lEye)) popLeft = lEye;
            if(names.TryGetValue("j_f_eye_r", out var rEye)) popRight = rEye;
        }
        for(var i = 0; i < count; i++) {
            int p = parents[i];
            // Move along the head's forward axis even while looking at a target.
            // Apply before composing the children so each iris travels with its eye.
            if(pop > .001f && (i == popLeft || i == popRight) && popHead >= 0 && popHead < i && p >= 0 && p < i) {
                var forward = Q(result[popHead].Rotation) * Quaternion.Inverse(RestTurn(pose, popHead));
                var inParent = Quaternion.Inverse(Q(result[p].Rotation)) * forward;
                local[i].At += Vector3.Transform(Vector3.UnitZ, inParent) * (.023f * pop);
                local[i].Size *= 1 + .48f * pop;
            }
            result[i] = p >= 0 && p < i ? Compose(result[p], heldFrame != null ? heldFrame[i] : local[i]) : game[i];
            if(selfieEyes && (i == popLeft || i == popRight))
                result[i].Rotation = game[i].Rotation;
        }
        for(var i = 0; i < count; i++) {
            pose->ModelPose[i] = result[i];
            w.Base[i] = game[i];
            w.Result[i] = result[i];
        }
        if(!picking) {
            KeepFaceFrame(actor, m, local, now);   // (Export Pose - FacePose.cs)
            TakeFacePose(actor, heldFrame != null, pose, result);
        }
        // Hands solve before faces. Keep the final lower lip in head space so
        // next frame's fingertip follows the jaw without lagging the head.
        if(sign.Kind == Gesture.LipTease && names.TryGetValue("j_kao", out var head) && head < count &&
           names.TryGetValue("j_f_dlip_02_l", out var leftLip) && leftLip < count &&
           names.TryGetValue("j_f_dlip_02_r", out var rightLip) && rightLip < count) {
            var center = (V(result[leftLip].Translation) + V(result[rightLip].Translation)) * .5f;
            w.LowerLip = Vector3.Transform(center - V(result[head].Translation), Quaternion.Inverse(Q(result[head].Rotation)));
            w.LowerLipFrame = renderFrame;
        }
        if(sign.Kind == Gesture.CheekHook && names.TryGetValue("j_kao", out var skull) && skull < count) {
            for(int side = 0; side < 2; side++) {
                w.Corners[side] = null;
                if(!names.TryGetValue("j_f_uslip_" + SideName[side], out var upper) || upper >= count ||
                   !names.TryGetValue("j_f_dslip_" + SideName[side], out var bottom) || bottom >= count) continue;
                var middle = (V(result[upper].Translation) + V(result[bottom].Translation)) * .5f;
                w.Corners[side] = Vector3.Transform(middle - V(result[skull].Translation), Quaternion.Inverse(Q(result[skull].Rotation)));
            }
            w.CornerFrame = renderFrame;
        }
        faceDrawnNow.Add((w, (nint)pose, count));
        m.FacePosed = true;

        void Blend(FaceDelta[] deltas, float weight, bool guide = false, bool splitMouth = false, int parts = FaceAll) {
            weight = Math.Clamp(weight, 0f, 1f);
            if(weight <= 0.001f) return;
            var defaultPush = guide ? 1f : 1f + over;
            foreach(var d in deltas) {
                if(skip != null && skip.Contains(d.Bone)) continue;
                if(!names.TryGetValue(d.Bone, out var i) || i >= count) continue;
                var part = FacePartOf(d.Bone);
                if((parts & part) == 0) continue;
                var influence = part == FaceUpper ? weight : weight * mouthLeft;
                if(influence <= .001f) continue;
                var push = defaultPush;
                if(splitMouth && part != FaceUpper) {
                    var partStrength = part == FaceMouth ? m.IdleMouthStrength : m.IdleCheekStrength;
                    influence = baseShow * MathF.Min(partStrength,1f);
                    if(influence <= .001f) continue;
                    push = MathF.Max(1f,partStrength);
                }
                if(eyesFree > 0f && d.Bone is "j_f_eye_l" or "j_f_eye_r") {
                    influence *= 1f - eyesFree;
                    if(influence <= .001f) continue;
                }
                if(d.Bone.StartsWith("j_f_bero", StringComparison.Ordinal)) {
                    influence *= m.Motion.TongueReach;
                    if(influence <= .001f) continue;
                }
                var rest = pose->Skeleton->ReferencePose[i];
                var restTurn = Q(rest.Rotation);
                var turn = push == 1f ? d.Turn : Quaternion.Slerp(Quaternion.Identity, d.Turn, push);
                var scale = Vector3.One + (d.Size - Vector3.One) * push;
                // At high strength, shrinking a bone past zero would mirror its children.
                if(m.Idle && push > 1f) scale = Vector3.Max(scale, new Vector3(.1f));
                var wanted = (V(rest.Translation) + shape[i] + d.Move * push, Quaternion.Normalize(restTurn * turn), sizes[i] * scale);
                local[i] = (Vector3.Lerp(local[i].At, wanted.Item1, influence), Quaternion.Slerp(local[i].Turn, wanted.Item2, influence), Vector3.Lerp(local[i].Size, wanted.Item3, influence));
            }
        }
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

    // (left as the animation has them: the eyes' look and the iris, the head and jaw roots)
    private static readonly HashSet<string> FaceKept = new() { "j_kao", "j_ago", "j_f_face", "j_f_eye_l", "j_f_eye_r", "j_f_irisprm_l", "j_f_irisprm_r", "j_f_noanim_ago", "j_f_noanim_eyesize_l", "j_f_noanim_eyesize_r" };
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

    /// <summary>The face's bones an expression shows on: brows, cheeks, lips.</summary>
    private unsafe bool[] FaceTells(hkaPose* pose) {
        var rig = Skeletons.Of(pose);
        if(rig.FaceTells is { } known) return known;
        var bones = pose->Skeleton->Bones;
        var tells = new bool[bones.Length];
        for(var i = 0; i < bones.Length; i++) tells[i] = bones[i].Name.String is { } n && n.StartsWith("j_f_", StringComparison.Ordinal) &&
            (n.Contains("mayu", StringComparison.Ordinal) || n.Contains("miken", StringComparison.Ordinal) || n.Contains("hoho", StringComparison.Ordinal) || n.Contains("lip", StringComparison.Ordinal));
        return rig.FaceTells = tells;
    }

    private unsafe bool KeepFaceBone(hkaPose* pose, int index) {
        var rig = Skeletons.Of(pose);
        if(rig.FaceKept is not { } kept) {
            var bones = pose->Skeleton->Bones;
            kept = new bool[bones.Length];
            for(var i = 0; i < bones.Length; i++) kept[i] = bones[i].Name.String is { } n &&
                (FaceKept.Contains(n) || n is "j_face" or "n_faceattach" or "n_faceroot");
            rig.FaceKept = kept;
        }
        return index < kept.Length && kept[index];
    }

    private unsafe Dictionary<string, int> FaceBoneIndex(hkaPose* pose) {
        var rig = Skeletons.Of(pose);
        if(rig.FaceNames is { } known) return known;
        var found = new Dictionary<string, int>();
        var bones = pose->Skeleton->Bones;
        for(var i = 0; i < bones.Length; i++) if(bones[i].Name.String is { } name) found[name] = i;
        // The alternate Hrothgar rig names the facial jaw j_jaw and omits the f_ prefix.
        if(!found.ContainsKey("j_f_ago") && found.TryGetValue("j_jaw", out var jaw) && found.ContainsKey("j_bero_01")) {
            found["j_f_ago"] = jaw;
            for(var i = 0; i < bones.Length; i++)
                if(bones[i].Name.String is { } name && name.StartsWith("j_", StringComparison.Ordinal) &&
                   !name.StartsWith("j_f_", StringComparison.Ordinal)) found.TryAdd("j_f_" + name[2..], i);
        }
        return rig.FaceNames = found;
    }

    // (an idle face's parts, each with its own strength when unlinked - and, combined, from its own expression)
    private const int FaceUpper = 1, FaceMouth = 2, FaceCheeks = 4, FaceAll = FaceUpper | FaceMouth | FaceCheeks;

    /// <summary>An idle face's styles: the eyes' expression and the parts it's worn on, and the mouth's own (combined).
    /// mouth: -1 not combined (the eyes' one all over), 0 combined with no mouth, else the mouth's expression.</summary>
    internal static (ExprStyle? Style, int Parts, ExprStyle? Mouth) IdleStyles(int eyes, int mouth) {
        var eyesLook = IdleLookFor(eyes);
        if(mouth < 0) return (eyesLook?.Style, FaceAll, null);
        var mouthLook = mouth > 0 ? IdleLookFor(mouth) : null;
        // (combined, only one of the two picked: that one's whole face)
        if(eyesLook == null) return (mouthLook?.Style, FaceAll, null);
        if(mouthLook == null) return (eyesLook.Style, FaceAll, null);
        return (eyesLook.Style, FaceUpper, mouthLook.Style);
    }
    internal static int FacePartOf(string bone) =>
        IsIdleMouthBone(bone) ? FaceMouth : bone.Contains("hoho", StringComparison.Ordinal) ? FaceCheeks : FaceUpper;

    internal static bool IsIdleMouthBone(string bone) =>
        bone is "j_ago" or "j_f_ago" or "j_f_dago" or "j_f_hagukiup" or "j_f_hagukidn" ||
        bone.Contains("lip",StringComparison.Ordinal) || bone.StartsWith("j_f_bero",StringComparison.Ordinal);

    internal static HashSet<string> MouthBoneSet() {
        var set = new HashSet<string> { "j_ago", "j_f_ago", "j_f_dago", "j_f_bero_01", "j_f_bero_02", "j_f_bero_03", "j_f_hagukiup", "j_f_hagukidn" };
        foreach(var row in MouthShape) set.Add(row.Bone);
        return set;
    }

    internal static Vector3 V(FFXIVClientStructs.Havok.Common.Base.Math.Vector.hkVector4f v) => new(v.X, v.Y, v.Z);
    internal static Quaternion Q(FFXIVClientStructs.Havok.Common.Base.Math.Quaternion.hkQuaternionf q) => new(q.X, q.Y, q.Z, q.W);

    internal static (Vector3 At, Quaternion Turn, Vector3 Size) Relative(hkQsTransformf parent, hkQsTransformf child) {
        var pTurn = Quaternion.Conjugate(Q(parent.Rotation));
        var pSize = V(parent.Scale);
        var at = Vector3.Transform(V(child.Translation) - V(parent.Translation), pTurn);
        var size = V(child.Scale);
        if(MathF.Abs(pSize.X) > 1e-5f && MathF.Abs(pSize.Y) > 1e-5f && MathF.Abs(pSize.Z) > 1e-5f) { at /= pSize; size /= pSize; }
        return (at, Quaternion.Normalize(pTurn * Q(child.Rotation)), size);
    }

    internal static hkQsTransformf Compose(hkQsTransformf parent, (Vector3 At, Quaternion Turn, Vector3 Size) local) {
        var pTurn = Q(parent.Rotation);
        var pSize = V(parent.Scale);
        var at = V(parent.Translation) + Vector3.Transform(local.At * pSize, pTurn);
        var turn = Quaternion.Normalize(pTurn * local.Turn);
        var size = pSize * local.Size;
        var r = parent;
        r.Translation.X = at.X; r.Translation.Y = at.Y; r.Translation.Z = at.Z;
        r.Rotation.X = turn.X; r.Rotation.Y = turn.Y; r.Rotation.Z = turn.Z; r.Rotation.W = turn.W;
        r.Scale.X = size.X; r.Scale.Y = size.Y; r.Scale.Z = size.Z;
        return r;
    }

    private static readonly (string Bone, float Share)[] TongueLiftShares = { ("j_f_bero_01", 0.6f), ("j_f_bero_02", 0.3f), ("j_f_bero_03", 0.1f) };

    /// <summary>The DPS window's Facial expressions section.</summary>
    internal bool DrawFaces() {
        var changed = UiToggle("Reactive faces##faceson", ref config.FacesOn);
        ImGui.SameLine(130 * UiScale);
        ImGui.SetNextItemWidth(160 * UiScale);
        if(!config.FacesOn) ImGui.BeginDisabled();
        var percent = Math.Clamp(config.FaceStrength, 0f, 1.5f) * 100f;
        if(ImGui.SliderFloat("##facestrength", ref percent, 0f, 150f, "%.0f%%")) { config.FaceStrength = Math.Clamp(percent / 100f, 0f, 1.5f); changed = true; }
        changed |= ResetIcon("FacesOn", "FaceStrength");
        ImGui.AlignTextToFramePadding();
        changed |= DrawFaceRole("Giver", ref config.FaceGiverStyle, ref config.FaceGiverTongue, "FaceGiverStyle", "FaceGiverTongue");
        changed |= DrawFaceRole("Receiver", ref config.FaceStyle, ref config.FaceTongue, "FaceStyle", "FaceTongue");
        ImGui.SetCursorPosX(90 * UiScale);
        ImGui.SetNextItemWidth(160 * UiScale);
        changed |= ImGui.SliderFloat("Tongue up / down##facetonguelift", ref config.FaceTongueLift, -TongueLiftMost, TongueLiftMost, "%+.0f\u00b0");
        changed |= ResetIcon("FaceTongueLift");
        ImGui.SetCursorPosX(90 * UiScale);
        ImGui.SetNextItemWidth(160 * UiScale);
        changed |= ImGui.SliderFloat("Tongue left / right##facetongueside", ref config.FaceTongueSide, -TongueLiftMost, TongueLiftMost, "%+.0f\u00b0");
        changed |= ResetIcon("FaceTongueSide");
        ImGui.SetCursorPosX(90 * UiScale);
        changed |= UiToggle("Drool##reactive", ref config.FaceDrool);
        changed |= ResetIcon("FaceDrool");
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

    internal static void PickFaceStyle(int id, ref int selected, ref bool tongue) {
        selected = id;
        if(id == AhegaoStyle) tongue = true;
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
        changed |= ResetIcon(styleKey);
        ImGui.SetCursorPosX(90 * UiScale);
        changed |= UiToggle("Tongue##reactive", ref tongue);
        changed |= ResetIcon(tongueKey);
        ImGui.PopID();
        return changed;
    }
}

internal sealed partial class Rig {
    internal bool[]? FaceKept, FaceTells;
    internal Dictionary<string, int>? FaceNames;                            // (FaceBoneIndex)
}
