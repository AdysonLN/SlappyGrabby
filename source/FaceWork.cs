using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

/// <summary>One face while it's put on, a part after the other: what the game has it doing, that taken off, the steady face or a style, the
/// reactions, a sign's or a prop's, the response, the eyes, the tongue, the blink - and all of it written. Each part goes on top of those before
/// it, so their order is the face's (Faces.WearFace). Begun anew for every face and frame; keeps nothing for the next.</summary>
internal sealed unsafe class FaceWork {
    private hkaPose* pose;
    private int count;
    private Dictionary<string, int> names = null!;
    private FaceMood m = null!;
    private double now;
    private bool picking;
    private hkQsTransformf[] game = null!;                                  // (the character's space, as the game has it)
    private (Vector3 At, Quaternion Turn, Vector3 Size)[] local = null!;    // (each bone against the one it hangs on)
    private Vector3[] sizes = null!;                                        // (the character's own: Customize+ and the like)

    // ---- how much of what shows
    private bool layered;          // (a prop's face over a DPS's: the brows and the eyes stay the DPS's, the mouth and the cheeks are the prop's)
    private bool previewing;       // (the dev's cards, one after another)
    private float signAmount, show, baseShow, baseAmount, amount;
    private float over;            // (past 100%: each pose pushed further than it goes)
    private float mouthLeft;       // (what the prop leaves of the mouth and the cheeks)
    private float eyesFree;        // (the eyes on somebody, or a lens: how far they're left alone)
    private HashSet<string>? skip; // (bones a layer leaves alone)
    private IdleLook? mouthLook, upperLook;

    private hkQsTransformf Rest(int i) => pose->Skeleton->ReferencePose[i];
    private int Parent(int i) => pose->Skeleton->ParentIndices[i];
    private bool Has(string bone, out int index) => names.TryGetValue(bone, out index) && index < count;

    /// <param name="cardLeft">The dev's cards: till this one's over. Null: none of them.</param>
    internal void Begin(hkaPose* onto, Dictionary<string, int> bones, FaceMood mood, double at, bool preview, double? cardLeft,
        hkQsTransformf[] had, (Vector3 At, Quaternion Turn, Vector3 Size)[] each, Vector3[] big) {
        pose = onto;
        (names, m, now, picking, game, local, sizes, count) = (bones, mood, at, preview, had, each, big, had.Length);
        var sign = m.Sign;
        signAmount = sign.Weight * (1f - m.KissHide);
        layered = !m.Idle && (sign.Weight > 0 || m.PropOver > 0);
        var faceShow = m.Strength > .001f ? m.Show * (1f - m.KissHide) * (1f - m.GameFace) : 0;
        baseShow = faceShow * (1 - sign.Weight);
        show = baseShow + signAmount;
        if(layered) baseShow = faceShow;
        baseAmount = baseShow * MathF.Min(m.Strength, 1f);
        amount = baseAmount + (layered ? 0 : signAmount);
        mouthLeft = 1 - SmoothStep(m.PropOver);
        over = MathF.Max(m.Strength - 1f, 0f);
        previewing = cardLeft != null;
        if(cardLeft is { } left) {
            // Return to neutral briefly between cards so a new pose doesn't snap onto the face.
            var fade = (float)Math.Clamp(Math.Min(now - m.StyleStart, left) / 0.25, 0, 1);
            amount *= fade * fade * (3 - 2 * fade);
        }
        eyesFree = 0;
        skip = null;
        // (combined: the lips go by the mouth's expression - none: the mouth left as it is; the eyes' blinks and winks only
        // with the eyes worn)
        var idleLook = m.Idle && m.Style is { } worn ? IdleLookFor(worn.Id) : null;
        mouthLook = m.Idle && m.MouthStyle is { } mouthWorn ? IdleLookFor(mouthWorn.Id) : (m.StyleParts & FaceMouth) != 0 ? idleLook : null;
        upperLook = (m.StyleParts & FaceUpper) != 0 ? idleLook : null;
    }

    /// <summary>What the game has it doing: our last write undone if nothing's posed it since.</summary>
    internal void Read(FaceWrite last) {
        // (...or still as it was drawn: not posed again by the game, but changed after us - Customize+ & co. Taken as a
        // new pose, their change went on twice: the face's C+ sizes doubled on every frame the game left the face be)
        var drawn = last.Drawn is { } wasDrawn && wasDrawn.Length == count ? wasDrawn : null;
        last.Drawn = null;
        for(var i = 0; i < count; i++) {
            var its = pose->ModelPose[i];
            game[i] = last.Result[i].Rotation.W != 0 && (SameBone(its, last.Result[i]) || (drawn != null && Near(its, drawn[i]))) ? last.Base[i] : its;
        }
        for(var i = 0; i < count; i++) {
            var p = Parent(i);
            local[i] = p >= 0 && p < i ? Relative(game[p], game[i]) : (ToVector(game[i].Translation), TurnOf(game[i]), ToVector(game[i].Scale));
            sizes[i] = local[i].Size;
        }
    }

    /// <summary>How far the game's own face is off its rest: the brows, cheeks and lips - not the lids (blinks) nor the eyes. 1: a few
    /// degrees or a millimetre and a half on any of them, an expression's playing.</summary>
    internal float GameFace() {
        var tells = FaceTells(pose);
        var seen = 0f;
        for(var i = 0; i < count; i++) {
            var p = Parent(i);
            if(!tells[i] || p < 0 || p >= i) continue;
            var rest = Rest(i);
            var turned = 2 * MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Dot(Quaternion.Normalize(local[i].Turn), Quaternion.Normalize(TurnOf(rest)))), 0, 1));
            var moved = Vector3.Distance(local[i].At, ToVector(rest.Translation));
            seen = MathF.Max(seen, MathF.Max(turned / (3.5f * MathF.PI / 180), moved / 0.0015f));
        }
        return seen;
    }

    /// <summary>The animation's own expression taken off first: the face at rest, the eyes still looking where they look. (No moves of its own
    /// learned off a face: that was whatever it was doing then, and it stayed under every expression after. Customize+'s go on after ours
    /// anyway, and the face's sizes are kept.)</summary>
    /// <param name="free">How far the eyes are left alone from here on.</param>
    internal void TakeOff(float free) {
        eyesFree = free;
        // A game animation can move the jaw root independently of the lip bones.
        var closedJaw = mouthLook is { Lips: not IdleLipPose.Parted } && names.TryGetValue("j_ago", out var rootJaw) ? rootJaw : -1;
        for(var i = 0; i < count; i++) {
            var p = Parent(i);
            if(p < 0 || p >= i || (i != closedJaw && KeepFaceBone(pose, i))) continue;
            var rest = Rest(i);
            local[i] = (Vector3.Lerp(local[i].At, ToVector(rest.Translation), show), Quaternion.Slerp(local[i].Turn, TurnOf(rest), show), local[i].Size);
        }
    }

    /// <summary>A style, as it is this frame.</summary>
    /// <param name="mouth">Combined: the mouth and the cheeks from this one, the eyes, brows and the rest from the other.</param>
    internal void Style(FaceDelta[] moving, FaceDelta[]? mouth) {
        var split = m.Idle && (m.IdleMouthStrength != m.Strength || m.IdleCheekStrength != m.Strength);
        var weight = previewing ? amount : baseAmount;
        Blend(moving, weight, splitMouth: split, parts: m.Idle ? m.StyleParts : FaceAll);
        if(mouth != null) Blend(mouth, weight, splitMouth: split, parts: FaceMouth | FaceCheeks);
    }

    /// <summary>No style: the steady face, calm to strained, by how far gone.</summary>
    internal void Steady() {
        if(m.Giver) {
            Blend(FaceGiverSmile, amount * 0.8f * (1f - m.ArousalShown));
            Blend(FaceGiverFocus, amount * 0.85f * Math.Clamp((m.ArousalShown - 0.2f) / 0.5f, 0f, 1f));
            Blend(FaceGiverStrain, amount * 0.6f * Math.Clamp((m.ArousalShown - 0.75f) / 0.25f, 0f, 1f));
        } else if(!picking && !m.Idle) {
            Blend(FaceCalm, amount * 0.85f);
            Blend(FaceWorried, amount * 0.85f * Math.Clamp((m.ArousalShown - 0.15f) / 0.45f, 0f, 1f));
            Blend(FaceWince, amount * 0.7f * Math.Clamp((m.ArousalShown - 0.7f) / 0.3f, 0f, 1f));
        }
    }

    /// <summary>An idle face that chews or talks: the jaw from side to side, the lips rounded.</summary>
    internal void Chew() {
        if(mouthLook?.Gesture is not (IdleGesture.Chew or IdleGesture.Talk)) return;
        var slide = m.Motion.ChewSide * baseAmount;
        var round = m.Motion.RoundLips * baseAmount;
        foreach(var delta in mouthLook.Style.Face) {
            var bone = delta.Bone;
            if(!Has(bone, out var joint)) continue;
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

    /// <summary>The reaction on top: up quick, held, eased off. Over a style they're lighter, and only on the brows and cheeks - its mouth,
    /// tongue and eyes are its own.</summary>
    internal void Reactions() {
        var on = MathF.Max(m.Show, m.In ? 0f : 1f) * (1f - m.KissHide) * MathF.Min(m.Strength, 1f) * (1f - m.GameFace);
        if(m.Style != null) { on *= previewing ? 0f : 0.4f; skip = StyleKept.Value; }
        if(m.Prev is { } prev) {
            var left = m.PrevFade(now);
            if(left <= 0f) m.Prev = null;
            else Blend(prev, m.PrevWeight * left * on);
        }
        if(m.Flash is { } flash) {
            if(m.FlashOver(now)) m.Flash = null;
            else Blend(flash, m.FlashEnvelope(now) * m.FlashPeak * on);
        }
        // Only reactions should skip the style's eyelids. A blink needs the full lid pose.
        skip = null;
    }

    /// <summary>What's held at the lips, or a hand's sign: its own strength, whatever the face's is.</summary>
    internal void Sign() {
        if(signAmount <= 0) return;
        var kept = mouthLeft;
        mouthLeft = 1;
        if(m.Sign.Prop) PropFace(m.Sign); else HandSign(m.Sign);
        mouthLeft = kept;
    }

    private void PropFace(in SignExpression sign) {
        Blend(PropFaces.Layers.Smile, signAmount * sign.Smile, guide: true);
        Blend(PropFaces.Layers.SmileLips, signAmount * sign.Smile, guide: true);
        Blend(FaceLayers.Open, signAmount * sign.Open, guide: true);
        Blend(PropFaces.Layers.Pucker, signAmount * sign.Pucker, guide: true);
        if(sign.Wide > 0) Blend(FaceLayers.Wide, signAmount * sign.Wide, guide: true);
        Blend(FaceBlink, signAmount * sign.Lids, guide: true);
        if(sign.LidLeft > 0) Blend(PropFaces.Layers.LidLeft, signAmount * sign.LidLeft * (1 - sign.Lids), guide: true);
        if(sign.LidRight > 0) Blend(PropFaces.Layers.LidRight, signAmount * sign.LidRight * (1 - sign.Lids), guide: true);
        // (the cheeks drawn in; a swallow: the chin up a moment)
        foreach(var (side, inward) in Sides) {
            Shift("j_f_hoho_" + side, new Vector3(-.0012f, 0, .0034f * inward) * (sign.Hollow * .2f));   // (the upper cheeks hardly: it's below them that they go in)
            Shift("j_f_dhoho_" + side, new Vector3(-.0010f, .0006f, .0042f * inward) * sign.Hollow);
        }
        Shift("j_f_dago", new Vector3(0, .0016f, 0) * sign.Swallow);
        if(sign.Round > 0) foreach(var (part, ahead, off, into) in PropFaces.Layers.Round) foreach(var (side, inward) in Sides) {
            var by = new Vector3(ahead, off, into * inward);
            // (the inner edge of a lip goes along with the rest of it: only the difference)
            if(part.EndsWith("_02", StringComparison.Ordinal) && Has("j_f_" + part + "_" + side, out var inner) && names.TryGetValue("j_f_" + part[..^1] + "1_" + side, out var outer) && Parent(inner) == outer)
                foreach(var (whole, a, o, i) in PropFaces.Layers.Round) if(whole == part[..^1] + "1") by -= new Vector3(a, o, i * inward);
            Shift("j_f_" + part + "_" + side, by * sign.Round);
        }
    }
    private static readonly (string Side, float Inward)[] Sides = { ("l", 1f), ("r", -1f) };
    private void Shift(string bone, Vector3 by) { if(Has(bone, out var index)) local[index].At += by * signAmount; }

    // These layers have their own calibrated strength, independent of
    // the idle exaggeration slider. Leave the final blink pass intact.
    private void HandSign(in SignExpression sign) {
        Blend(SignFaceLayers.Relaxed, signAmount, guide: true);
        Blend(SignFaceLayers.Smirk, signAmount * sign.Smile, guide: true);
        Blend(SignFaceLayers.Smile, signAmount * sign.Smile, guide: true);
        Blend(sign.Kind == Gesture.MouthStroke ? FaceLayers.Gasp : FaceLayers.Open, signAmount * sign.Open, guide: true);
        Blend(FaceBlink, signAmount * sign.Lids, guide: true);
        if(sign.Kind != Gesture.CheekHook) return;
        PullCorner("l", -1, sign.PullLeft);
        PullCorner("r", 1, sign.PullRight);
    }

    private void PullCorner(string side, float direction, float pull) {
        if(pull <= 0) return;
        var shift = new Vector3(.004f, -.004f, direction * .012f) * pull * (1 - m.KissHide);
        void Move(string part, float share) { if(Has("j_f_" + part + "_" + side, out var index)) local[index].At += shift * share; }
        Move("uslip", 1); Move("dslip", 1);
        Move("umlip_01", .55f); Move("dmlip_01", .55f);
        Move("hoho", .37f); Move("dhoho", .42f);
    }

    /// <summary>In a DPS, shared by Automatic and every style: the jaw, eyelids and brow react on different time scales, the style's own
    /// expression preserved.</summary>
    internal void Response() {
        if(previewing || picking || m.Idle) return;
        var motion = m.Motion;
        var weights = FaceMotion.FaceResponse(m);
        Blend(m.Giver ? FaceLayers.Focus : FaceLayers.Tense, amount * weights.Brow);
        Blend(m.Style?.Preview?.Beat == FaceBeat.Surprise ? FaceLayers.Gasp : FaceLayers.Open, amount * weights.Jaw);
        Blend(FaceLayers.Gasp, amount * motion.LipRound * .65f);
        Blend(FaceLayers.Wide, amount * motion.LidLift);
        Blend(FaceBlink, amount * weights.Lids);
        Blend(FaceLayers.Release, amount * motion.Rest * .48f);
    }

    /// <summary>One head-relative glance on both eyes, on top of the current gaze. Converted through each eye's own rest axes so the two
    /// eyes stay parallel.</summary>
    internal void Glance() {
        if(previewing || picking) return;
        foreach(var name in EyeBones) {
            if(!Has(name, out var i)) continue;
            local[i].Turn = m.Motion.TurnEye(local[i].Turn, RestTurn(pose, i), amount * (1f - eyesFree));
        }
    }

    /// <summary>The tongue out, the mouth open for it.</summary>
    /// <param name="up">Tipped up (+) or down (-) as set, degrees.</param>
    /// <param name="aside">Swung left (-) or right (+).</param>
    /// <param name="narrow">A female Au Ra: their mouth is narrower - the lips spread a little while it's out, so it fits through.</param>
    internal void Tongue(float up, float aside, bool narrow) {
        // Captured styles include their own matched tongue and jaw deltas. For other styles
        // borrow the opening from the capture, with room for movement from the original lips.
        var tongue = m.Motion;
        var captured = m.Style?.CapturedTongue == true;
        var opens = tongue.MouthClearance * Math.Clamp(amount * mouthLeft * 1.65f, 0, 1);
        mouthLeft = 1;
        if(tongue.MouthClearance > 0 && !captured) {
            // Recorded game expressions also rotate the jaw root. The capture only turns
            // the facial jaw, so remove that extra root turn as the mouth opens.
            if(Has("j_ago", out var jaw)) {
                var p = Parent(jaw);
                if(p >= 0 && p < jaw) {
                    var original = Relative(game[p], game[jaw]);
                    local[jaw].At = Vector3.Lerp(local[jaw].At, original.At, opens);
                    local[jaw].Turn = Quaternion.Slerp(local[jaw].Turn, original.Turn, opens);
                }
            }
            Blend(FaceLayers.TongueMouth, opens * (.86f + .11f * tongue.Jaw), true);
            Blend(FaceLayers.Tongue, amount, true);
        }
        if(tongue.TongueMix > 0) {
            foreach(var d in FaceLayers.Tongue) {
                if(!Has(d.Bone, out var i)) continue;
                var depth = d.Bone == "j_f_bero_01" ? .2f : d.Bone == "j_f_bero_02" ? .4f : .65f;
                local[i].Turn = tongue.TurnTongue(local[i].Turn, depth * amount);
            }
            RetargetTongue(pose, names, local, amount * tongue.TongueReach, layered ? 0 : m.Sign.Weight);
        }
        // (tipped up or down as set - while it's out: bent along its length, most at its root)
        var tipped = amount * MathF.Max(tongue.TongueMix, captured ? 1f : 0f);
        if((up != 0 || aside != 0) && tipped > 0.001f) {
            var by = MathF.PI / 180 * Math.Clamp(tipped, 0f, 1f);
            foreach(var (bone, share) in TongueLiftShares) {
                if(!Has(bone, out var i)) continue;
                local[i].Turn = Quaternion.Normalize(local[i].Turn * Quaternion.CreateFromYawPitchRoll(aside * by * share, 0, up * by * share));
            }
        }
        if(!narrow || opens <= .001f) return;
        foreach(var (bone, part) in AuRaMouthWiden) {
            if(!Has(bone + "_l", out var l) || !Has(bone + "_r", out var r)) continue;
            if(Parent(l) != Parent(r)) continue;   // (apart along the line between the two sides, in their parent's space)
            var across = local[l].At - local[r].At;
            local[l].At += across * (part * opens * .5f);
            local[r].At -= across * (part * opens * .5f);
        }
    }

    /// <summary>The lids: an idle face's own, and a blink - shut and open again in a fifth of a second.</summary>
    internal void Blink() {
        if(upperLook != null) {
            var closure = upperLook.Gesture == IdleGesture.Shut ? baseShow : baseAmount;
            // A full blink is already closed, even on an exaggerated expression.
            Blend(FaceBlink, closure * m.Motion.IdleClose, guide: true);
            if(m.Motion.Wink > 0) Blend(upperLook.Gesture == IdleGesture.WinkLeft ? IdleLids.Left : IdleLids.Right, baseShow * m.Motion.Wink, guide: true);
        }
        var b = now - m.BlinkAt;
        if(b >= 0 && b < 0.2 && (m.Style is not { Blinks: false } || !layered && m.Sign.Weight > .5f))
            Blend(FaceBlink, (float)(b < 0.08 ? b / 0.08 : 1.0 - (b - 0.08) / 0.12) *
                MathF.Min(1f, MathF.Max(m.Sign.Weight, m.Strength) + 0.3f) * (1f - m.KissHide), guide: m.Idle);
    }

    /// <summary>Back to the character's space, each from the one it hangs on - and written.</summary>
    /// <param name="held">A frame of it that's held instead (Export Pose). Null: as worked out.</param>
    /// <param name="selfie">Your eyes stay on your own lens, as the phone has turned them.</param>
    internal void Write(FaceWrite last, hkQsTransformf[] result, (Vector3 At, Quaternion Turn, Vector3 Size)[]? held, bool selfie) {
        var pop = upperLook?.Gesture == IdleGesture.DoubleTake
            ? m.Motion.EyePop * baseAmount * MathF.Min(1.45f, 1 + over * .2f) : 0;
        var eyesStay = held == null && selfie && eyesFree >= .999f;
        int head = -1, left = -1, right = -1;
        if((pop > .001f || eyesStay) && names.TryGetValue("j_kao", out var root)) {
            head = root;
            if(names.TryGetValue("j_f_eye_l", out var l)) left = l;
            if(names.TryGetValue("j_f_eye_r", out var r)) right = r;
        }
        for(var i = 0; i < count; i++) {
            var p = Parent(i);
            // Move along the head's forward axis even while looking at a target.
            // Apply before composing the children so each iris travels with its eye.
            if(pop > .001f && (i == left || i == right) && head >= 0 && head < i && p >= 0 && p < i) {
                var forward = TurnOf(result[head]) * Quaternion.Inverse(RestTurn(pose, head));
                var inParent = Quaternion.Inverse(TurnOf(result[p])) * forward;
                local[i].At += Vector3.Transform(Vector3.UnitZ, inParent) * (.023f * pop);
                local[i].Size *= 1 + .48f * pop;
            }
            result[i] = p >= 0 && p < i ? Compose(result[p], held != null ? held[i] : local[i]) : game[i];
            if(eyesStay && (i == left || i == right)) result[i].Rotation = game[i].Rotation;
        }
        for(var i = 0; i < count; i++) {
            pose->ModelPose[i] = result[i];
            last.Base[i] = game[i];
            last.Result[i] = result[i];
        }
    }

    /// <summary>Where a finger at the lips goes. Hands solve before faces: the final lips are kept in head space, so next frame's
    /// fingertip follows the jaw without lagging the head.</summary>
    internal void KeepLips(FaceWrite last, hkQsTransformf[] result) {
        if(m.Sign.Kind is not (Gesture.LipTease or Gesture.CheekHook) || !Has("j_kao", out var head)) return;
        if(m.Sign.Kind == Gesture.LipTease) {
            if(Between("j_f_dlip_02_l", "j_f_dlip_02_r") is not { } lip) return;
            last.LowerLip = lip;
            last.LowerLipFrame = renderFrame;
            return;
        }
        for(var side = 0; side < 2; side++) last.Corners[side] = Between("j_f_uslip_" + SideName[side], "j_f_dslip_" + SideName[side]);
        last.CornerFrame = renderFrame;

        Vector3? Between(string one, string other) {
            if(!Has(one, out var a) || !Has(other, out var b)) return null;
            var middle = (ToVector(result[a].Translation) + ToVector(result[b].Translation)) * .5f;
            return Vector3.Transform(middle - ToVector(result[head].Translation), Quaternion.Inverse(TurnOf(result[head])));
        }
    }

    /// <param name="guide">Its strength is its own: not pushed further with the face's.</param>
    /// <param name="splitMouth">The mouth and the cheeks each by their own strength (an idle face, unlinked).</param>
    /// <param name="parts">The parts of the face it goes on.</param>
    private void Blend(FaceDelta[] deltas, float weight, bool guide = false, bool splitMouth = false, int parts = FaceAll) {
        weight = Math.Clamp(weight, 0f, 1f);
        if(weight <= 0.001f) return;
        var defaultPush = guide ? 1f : 1f + over;
        foreach(var d in deltas) {
            if(skip != null && skip.Contains(d.Bone)) continue;
            if(!Has(d.Bone, out var i)) continue;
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
            var rest = Rest(i);
            var turn = push == 1f ? d.Turn : Quaternion.Slerp(Quaternion.Identity, d.Turn, push);
            var scale = Vector3.One + (d.Size - Vector3.One) * push;
            // At high strength, shrinking a bone past zero would mirror its children.
            if(m.Idle && push > 1f) scale = Vector3.Max(scale, new Vector3(.1f));
            local[i] = (Vector3.Lerp(local[i].At, ToVector(rest.Translation) + d.Move * push, influence), Quaternion.Slerp(local[i].Turn, Quaternion.Normalize(TurnOf(rest) * turn), influence),
                Vector3.Lerp(local[i].Size, sizes[i] * scale, influence));
        }
    }
}
