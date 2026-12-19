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
    private sealed class FaceMood {
        public float Arousal, Show, Strength = 1f, KissHide;   // (KissHide: kissing - the pucker's face, ours eased off)
        public bool Giver, Mouth, In, GiveNow, TakeNow, MouthNow;
        public FaceDelta[]? Flash; public float FlashPeak; public double FlashAt, FlashHold, FlashFade;
        // (the reaction it's replacing: faded out from where it was, not dropped - a new one used to cut the last off dead)
        public FaceDelta[]? Prev; public float PrevWeight; public double PrevAt;
        public float ArousalShown = 0.15f;   // (how far gone, as the face shows it: eased - each thrust's jump in it was a jump in the face)
        public double NextIdle, NextBlink, BlinkAt = -10, LastImpact = -10, EndedAt = -10;
    }
    private sealed class FaceWrite { public hkQsTransformf[] Base = Array.Empty<hkQsTransformf>(), Result = Array.Empty<hkQsTransformf>(); }

    private readonly Dictionary<nint, FaceMood> faceMoods = new();
    private readonly Dictionary<nint, FaceWrite> faceWrites = new();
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
    private bool FarAway(nint actor, float within) {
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

    private (bool On, float Strength) FaceSettingsOf(nint actor) {
        if(MineFor(actor)) return (config.FacesOn, Math.Clamp(config.FaceStrength, 0f, 1.5f));
        if(StyleFor(actor) is { } remote) return remote.Faces ?? (false, 0f);
        return (config.FacesOn, config.FaceStrength);
    }

    private string FaceMoodState() => !config.DpsOn || SelfLalafell ? string.Empty :
        FormattableString.Invariant($",\"fm\":[{(config.FacesOn ? 1 : 0)},{Math.Clamp(config.FaceStrength, 0f, 1.5f):0.##}]");

    private static void ReceiveFaceMood(RemotePlayer remote, JsonElement d) {
        remote.Faces = null;
        if(!d.TryGetProperty("fm", out var f) || f.ValueKind != JsonValueKind.Array || f.GetArrayLength() != 2) return;
        if(!f[0].TryGetInt32(out var on) || !f[1].TryGetSingle(out var strength) || !float.IsFinite(strength)) return;
        remote.Faces = (on != 0, Math.Clamp(strength, 0f, 1.5f));
    }

    /// <summary>(The bone update, before the mouth's) every face in a DPS: its mood a frame on, and worn.</summary>
    private unsafe void ApplyFaceMoods() {
        var now = clock.Elapsed.TotalSeconds;
        var dt = Math.Clamp(lastDt, 0.001f, 0.05f);
        foreach(var m in faceMoods.Values) m.In = m.GiveNow = m.TakeNow = m.MouthNow = false;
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
        // (their toys buzzing on a remote: the taking face - RemoteToy.cs)
        if(config.Enabled) foreach(var run in toyRuns) if(run.Active) Mood(run.Receiver, false, false);
        // (taking it - from anyone - wins over giving it: that's the face)
        foreach(var m in faceMoods.Values) if(m.In) { m.Giver = m.GiveNow && !m.TakeNow; m.Mouth = m.MouthNow; }
        while(faceImpacts.TryDequeue(out var hit)) {
            if(!faceMoods.TryGetValue(hit.Actor, out var m) || !m.In) continue;
            var hard = Math.Clamp(hit.Speed / 1.5f, 0f, 1f);
            m.Arousal = MathF.Min(1f, m.Arousal + (m.Giver ? 0.05f : 0.08f) + 0.1f * hard);
            m.LastImpact = now;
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
            m.LastImpact = now;
            if(drive.Show == 1) {
                // (coming: the strongest face there is, held through the wave)
                var pose = m.Giver ? (faceRandom.NextDouble() < 0.5 ? FaceGiverStrain : FaceGiverMoan) : (faceRandom.NextDouble() < 0.55 ? FaceGasp : FaceMoan);
                Flash(m, pose, 1f, 0.45, 0.55, now);
            } else if(drive.Show == 2) {
                Flash(m, m.Giver ? FaceGiverLidded : (faceRandom.NextDouble() < 0.5 ? FaceRelaxed : FaceSmile), 0.8f, 2.6, 2.2, now);
                m.NextIdle = now + 5 + faceRandom.NextDouble() * 4;
            } else if(drive.Show == 3 && now - m.FlashAt > 0.3) {
                Flash(m, m.Giver ? FaceGiverStrain : FaceWince, 0.85f, 0.25, 0.35, now);
            }
        }
        List<nint>? gone = null;
        foreach(var (actor, m) in faceMoods) {
            if(!ObjectAlive(actor) || DrawnLalafell(actor)) { (gone ??= new()).Add(actor); continue; }
            var (enabled, strength) = FaceSettingsOf(actor);
            m.Strength = enabled ? Math.Clamp(strength, 0f, 1.5f) : 0f;
            m.ArousalShown += (m.Arousal - m.ArousalShown) * (1f - MathF.Exp(-dt / 0.7f));
            if(m.In) {
                m.Show = MathF.Min(1f, m.Show + dt / 1.2f);
                m.Arousal = MathF.Max(0.15f, m.Arousal - dt / 18f);
                m.EndedAt = -10;
                // (quiet a while: now and then a smile, a flustered smirk)
                if(now > m.NextIdle && now - m.LastImpact > 1.5) {
                    m.NextIdle = now + 7 + faceRandom.NextDouble() * 8;
                    if(now - m.FlashAt > 2) Flash(m, m.Giver ? FaceGiverSmile : faceRandom.NextDouble() < 0.5 ? FaceSmile : FaceSmirk, 0.65f, 1.2, 1.2, now);
                }
            } else {
                // (over: a smirk, then the face its own again)
                if(m.EndedAt < 0) { m.EndedAt = now; Flash(m, FaceSmirk, 0.7f, 2.5, 2.0, now); }
                m.Show = MathF.Max(0f, m.Show - dt / 4.5f);
                if(m.Show <= 0f) { (gone ??= new()).Add(actor); continue; }
            }
            if(now > m.NextBlink) { m.BlinkAt = now; m.NextBlink = now + 2.5 + faceRandom.NextDouble() * 4; }
            // (kissing - or kissed on the lips: the game's pucker shows, ours eased off till it's over)
            var kissing = false;
            foreach(var k in kissNow) if(k.Kisser == actor || (k.Target == actor && k.Vertex == KissLipsVertex)) { kissing = true; break; }
            m.KissHide = Math.Clamp(m.KissHide + (kissing ? dt : -dt) / 0.25f, 0f, 1f);
            if(m.KissHide >= 0.999f) continue;
            // (it in their mouth: the mouth's its own face - none of these; far off: not posed)
            if(m.Strength > 0.001f && !m.Mouth && !FarFromCamera(actor)) WearFace(actor, m, now);
        }
        if(gone != null) foreach(var who in gone) { faceMoods.Remove(who); faceWrites.Remove(who); }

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

    private static void Flash(FaceMood m, FaceDelta[] pose, float peak, double hold, double fade, double now) {
        // (the one showing now: kept, fading from as strong as it is)
        var showing = m.Flash != null ? FlashEnvelope(m, now) * m.FlashPeak : 0f;
        var prevLeft = m.Prev != null ? m.PrevWeight * PrevFade(m, now) : 0f;
        if(showing >= prevLeft) { m.Prev = m.Flash; m.PrevWeight = showing; m.PrevAt = now; }
        m.Flash = pose; m.FlashPeak = peak; m.FlashAt = now; m.FlashHold = hold; m.FlashFade = fade;
    }

    private const double FlashRise = 0.2;

    /// <summary>A reaction's strength now (0..1): eased in, held, eased out - smooth at both ends.</summary>
    private static float FlashEnvelope(FaceMood m, double now) {
        var t = now - m.FlashAt;
        double e = t < FlashRise ? t / FlashRise : t < FlashRise + m.FlashHold ? 1.0 : Math.Max(0.0, 1.0 - (t - FlashRise - m.FlashHold) / m.FlashFade);
        e = Math.Clamp(e, 0, 1);
        return (float)(e * e * (3 - 2 * e));
    }

    /// <summary>How much of the replaced reaction is left (over a third of a second, eased).</summary>
    private static float PrevFade(FaceMood m, double now) {
        var x = Math.Clamp(1.0 - (now - m.PrevAt) / 0.35, 0, 1);
        return (float)(x * x * (3 - 2 * x));
    }

    /// <summary>The face as its mood has it: the steady face for how far gone, the reaction, the blink - each blended onto
    /// what the game has it doing, bone by bone; the bones hung on them moved along.</summary>
    private readonly Dictionary<nint, Vector3[]> faceShapes = new();   // (each face's own moves - Customize+: off the game's plain face)

    private unsafe void WearFace(nint actor, FaceMood m, double now) {
        var pose = FacePose(actor);
        if(pose == null || pose->Skeleton == null) return;
        var count = Math.Min(Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length), pose->Skeleton->ReferencePose.Length);
        if(count <= 0 || count > 1024) return;
        var parents = pose->Skeleton->ParentIndices;
        var show = m.Show * (1f - m.KissHide);
        var amount = show * MathF.Min(m.Strength, 1f);
        var over = MathF.Max(m.Strength - 1f, 0f);   // (past 100%: each pose pushed further than it goes)
        // (what the game has: our last write undone if nothing's posed it since)
        if(!faceWrites.TryGetValue(actor, out var w) || w.Base.Length != count) faceWrites[actor] = w = new FaceWrite { Base = new hkQsTransformf[count], Result = new hkQsTransformf[count] };
        var game = new hkQsTransformf[count];
        for(var i = 0; i < count; i++) {
            var now_ = pose->ModelPose[i];
            game[i] = w.Result[i].Rotation.W != 0 && SameBone(now_, w.Result[i]) ? w.Base[i] : now_;
        }
        // (each bone against the one it hangs on)
        var local = new (Vector3 At, Quaternion Turn, Vector3 Size)[count];
        for(var i = 0; i < count; i++) {
            int p = parents[i];
            local[i] = p >= 0 && p < i ? Relative(game[p], game[i]) : (V(game[i].Translation), Q(game[i].Rotation), V(game[i].Scale));
        }
        var names = FaceBoneIndex(pose);
        var skip = m.Mouth ? (mouthBones ??= MouthBoneSet()) : null;
        // (the character's own face - Customize+ and the like: its sizes kept as they are; where it moves a bone, learned
        // while no face is being worn, and kept too - the expressions go on top of that face, not the game's plain one)
        if(!faceShapes.TryGetValue(actor, out var shape) || shape.Length != count) {
            if(faceShapes.Count > 64) faceShapes.Clear();
            faceShapes[actor] = shape = new Vector3[count];
            for(var i = 0; i < count; i++) shape[i] = local[i].At - V(pose->Skeleton->ReferencePose[i].Translation);
        } else if(show < 0.01f)
            for(var i = 0; i < count; i++) shape[i] = Vector3.Lerp(shape[i], local[i].At - V(pose->Skeleton->ReferencePose[i].Translation), 0.05f);
        var sizes = new Vector3[count];
        for(var i = 0; i < count; i++) sizes[i] = local[i].Size;
        // (the animation's own expression taken off first - the face at rest, the eyes still looking where they look)
        for(var i = 0; i < count; i++) {
            if(parents[i] < 0 || parents[i] >= i || KeepFaceBone(pose, i)) continue;
            var rest = pose->Skeleton->ReferencePose[i];
            local[i] = (Vector3.Lerp(local[i].At, V(rest.Translation) + shape[i], show), Quaternion.Slerp(local[i].Turn, Q(rest.Rotation), show), local[i].Size);
        }
        // the steady face: calm to strained, by how far gone
        if(m.Giver) {
            Blend(FaceGiverSmile, amount * 0.8f * (1f - m.ArousalShown));
            Blend(FaceGiverFocus, amount * 0.85f * Math.Clamp((m.ArousalShown - 0.2f) / 0.5f, 0f, 1f));
            Blend(FaceGiverStrain, amount * 0.6f * Math.Clamp((m.ArousalShown - 0.75f) / 0.25f, 0f, 1f));
        } else {
            Blend(FaceCalm, amount * 0.85f);
            Blend(FaceWorried, amount * 0.85f * Math.Clamp((m.ArousalShown - 0.15f) / 0.45f, 0f, 1f));
            Blend(FaceWince, amount * 0.7f * Math.Clamp((m.ArousalShown - 0.7f) / 0.3f, 0f, 1f));
        }
        // the reaction on top: up quick, held, eased off
        var faceOn = MathF.Max(m.Show, m.In ? 0f : 1f) * (1f - m.KissHide) * MathF.Min(m.Strength, 1f);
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
        // a blink: shut and open again in a fifth of a second
        var b = now - m.BlinkAt;
        if(b >= 0 && b < 0.2) Blend(FaceBlink, (float)(b < 0.08 ? b / 0.08 : 1.0 - (b - 0.08) / 0.12) * MathF.Min(1f, m.Strength + 0.3f) * (1f - m.KissHide));
        // (back to the character's space: each from the one it hangs on - and written)
        var result = new hkQsTransformf[count];
        for(var i = 0; i < count; i++) {
            int p = parents[i];
            result[i] = p >= 0 && p < i ? Compose(result[p], local[i]) : game[i];
        }
        for(var i = 0; i < count; i++) {
            pose->ModelPose[i] = result[i];
            w.Base[i] = game[i];
            w.Result[i] = result[i];
        }

        void Blend(FaceDelta[] deltas, float weight) {
            weight = Math.Clamp(weight, 0f, 1f);
            if(weight <= 0.001f) return;
            var push = 1f + over;
            foreach(var d in deltas) {
                if(skip != null && skip.Contains(d.Bone)) continue;
                if(!names.TryGetValue(d.Bone, out var i) || i >= count) continue;
                var rest = pose->Skeleton->ReferencePose[i];
                var restTurn = Q(rest.Rotation);
                var turn = push == 1f ? d.Turn : Quaternion.Slerp(Quaternion.Identity, d.Turn, push);
                var wanted = (V(rest.Translation) + shape[i] + d.Move * push, Quaternion.Normalize(restTurn * turn), sizes[i] * (Vector3.One + (d.Size - Vector3.One) * push));
                local[i] = (Vector3.Lerp(local[i].At, wanted.Item1, weight), Quaternion.Slerp(local[i].Turn, wanted.Item2, weight), Vector3.Lerp(local[i].Size, wanted.Item3, weight));
            }
        }
    }

    // (left as the animation has them: the eyes' look and the iris, the head and jaw roots)
    private static readonly HashSet<string> FaceKept = new() { "j_kao", "j_ago", "j_f_face", "j_f_eye_l", "j_f_eye_r", "j_f_irisprm_l", "j_f_irisprm_r", "j_f_noanim_ago", "j_f_noanim_eyesize_l", "j_f_noanim_eyesize_r" };
    private readonly Dictionary<nint, bool[]> faceKeptOf = new();
    private unsafe bool KeepFaceBone(hkaPose* pose, int index) {
        if(!faceKeptOf.TryGetValue((nint)pose->Skeleton, out var kept)) {
            if(faceKeptOf.Count > 64) faceKeptOf.Clear();
            var bones = pose->Skeleton->Bones;
            kept = new bool[bones.Length];
            for(var i = 0; i < bones.Length; i++) kept[i] = bones[i].Name.String is { } n && FaceKept.Contains(n);
            faceKeptOf[(nint)pose->Skeleton] = kept;
        }
        return index < kept.Length && kept[index];
    }

    private readonly Dictionary<nint, Dictionary<string, int>> faceBoneIndex = new();
    private unsafe Dictionary<string, int> FaceBoneIndex(hkaPose* pose) {
        if(faceBoneIndex.TryGetValue((nint)pose->Skeleton, out var found)) return found;
        if(faceBoneIndex.Count > 64) faceBoneIndex.Clear();
        found = new Dictionary<string, int>();
        var bones = pose->Skeleton->Bones;
        for(var i = 0; i < bones.Length; i++) if(bones[i].Name.String is { } name) found[name] = i;
        faceBoneIndex[(nint)pose->Skeleton] = found;
        return found;
    }

    private static HashSet<string> MouthBoneSet() {
        var set = new HashSet<string> { "j_ago", "j_f_ago", "j_f_dago", "j_f_bero_01", "j_f_bero_02", "j_f_bero_03", "j_f_hagukiup", "j_f_hagukidn" };
        foreach(var row in MouthShape) set.Add(row.Bone);
        return set;
    }

    private static Vector3 V(FFXIVClientStructs.Havok.Common.Base.Math.Vector.hkVector4f v) => new(v.X, v.Y, v.Z);
    private static Quaternion Q(FFXIVClientStructs.Havok.Common.Base.Math.Quaternion.hkQuaternionf q) => new(q.X, q.Y, q.Z, q.W);

    private static (Vector3 At, Quaternion Turn, Vector3 Size) Relative(hkQsTransformf parent, hkQsTransformf child) {
        var pTurn = Quaternion.Conjugate(Q(parent.Rotation));
        var pSize = V(parent.Scale);
        var at = Vector3.Transform(V(child.Translation) - V(parent.Translation), pTurn);
        var size = V(child.Scale);
        if(MathF.Abs(pSize.X) > 1e-5f && MathF.Abs(pSize.Y) > 1e-5f && MathF.Abs(pSize.Z) > 1e-5f) { at /= pSize; size /= pSize; }
        return (at, Quaternion.Normalize(pTurn * Q(child.Rotation)), size);
    }

    private static hkQsTransformf Compose(hkQsTransformf parent, (Vector3 At, Quaternion Turn, Vector3 Size) local) {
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

    /// <summary>The DPS window's Facial expressions section.</summary>
    internal bool DrawFaces() {
        var changed = ImGui.Checkbox("Reactive faces##faceson", ref config.FacesOn);
        ImGui.SameLine(130 * UiScale);
        ImGui.SetNextItemWidth(160 * UiScale);
        if(!config.FacesOn) ImGui.BeginDisabled();
        var percent = Math.Clamp(config.FaceStrength, 0f, 1.5f) * 100f;
        if(ImGui.SliderFloat("##facestrength", ref percent, 0f, 150f, "%.0f%%")) { config.FaceStrength = Math.Clamp(percent / 100f, 0f, 1.5f); changed = true; }
        changed |= ResetIcon("FacesOn", "FaceStrength");
        if(!config.FacesOn) ImGui.EndDisabled();
        return changed;
    }
}
