using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

/// <summary>What's done to a shaft's joints after us - Customize+ and the like - learnt from how they're drawn against how we left them: so that the
/// bend is made on the joints as they'll be drawn, and what's written is what gets drawn so.</summary>
internal sealed class ShaftAfter(DpsRecording recording) {
    /// <summary>...as measured. Each joint either on its own (moved and turned
    /// by a fixed amount in its own space, whatever the one before it got) or carried by the one before it (what that
    /// one got goes on to it: its stretch from it grown and leant by a fixed amount, then its own turn). Which of the
    /// two a joint is shows in which one keeps telling where it's drawn.</summary>
    internal sealed class Change {
        public readonly Vector3[] Shift;
        public readonly Quaternion[] Turn, Lean, CarriedTurn;
        public readonly float[] Grow, ErrOwn, ErrCarried;
        public readonly bool[] Carried;
        /// <summary>Only while it tells where the joints are drawn: one that's out by centimetres - a big Customize+ profile it hasn't
        /// got the measure of, or never will - isn't gone by; the bend's made on the joints as the game has them, steady.</summary>
        public bool Told {
            get {
                for(var i = 0; i < Shift.Length; i++) {
                    var wrong = i > 0 && Carried[i] ? ErrCarried[i] : ErrOwn[i];
                    if(!(wrong <= 0.03f) || !(Carried[i] || Shift[i].Length() <= 1f) || !float.IsFinite(wrong)) return false;
                }
                return true;
            }
        }
        public Change(int count) {
            Shift = new Vector3[count];
            Turn = new Quaternion[count]; Lean = new Quaternion[count]; CarriedTurn = new Quaternion[count];
            Grow = new float[count]; ErrOwn = new float[count]; ErrCarried = new float[count];
            Carried = new bool[count];
            for(var i = 0; i < count; i++) { Turn[i] = Lean[i] = CarriedTurn[i] = Quaternion.Identity; Grow[i] = 1f; }
        }
    }

    /// <summary>The joints as they'll be drawn, from the joints as written.</summary>
    internal static void Drawn(Change? m, Vector3[] at, Quaternion[] turn, Vector3[] drawnAt, Quaternion[] drawnTurn) {
        for(var i = 0; i < at.Length; i++) {
            if(m == null) { drawnAt[i] = at[i]; drawnTurn[i] = turn[i]; continue; }
            if(i == 0 || !m.Carried[i]) {
                drawnAt[i] = at[i] + Vector3.Transform(m.Shift[i], turn[i]);
                drawnTurn[i] = Quaternion.Normalize(turn[i] * m.Turn[i]);
                continue;
            }
            var local = Vector3.Transform(at[i] - at[i - 1], Quaternion.Inverse(turn[i - 1]));
            drawnAt[i] = drawnAt[i - 1] + Vector3.Transform(Vector3.Transform(local, m.Lean[i]) * m.Grow[i], drawnTurn[i - 1]);
            var carry = drawnTurn[i - 1] * Quaternion.Inverse(turn[i - 1]);
            drawnTurn[i] = Quaternion.Normalize(carry * turn[i] * m.CarriedTurn[i]);
        }
    }

    /// <summary>The joints to write, for them to be drawn as given.</summary>
    internal static void Undrawn(Change? m, Vector3[] drawnAt, Quaternion[] drawnTurn, Vector3[] at, Quaternion[] turn) {
        for(var i = 0; i < at.Length; i++) {
            if(m == null) { at[i] = drawnAt[i]; turn[i] = drawnTurn[i]; continue; }
            if(i == 0 || !m.Carried[i]) {
                turn[i] = Quaternion.Normalize(drawnTurn[i] * Quaternion.Inverse(m.Turn[i]));
                at[i] = drawnAt[i] - Vector3.Transform(m.Shift[i], turn[i]);
                continue;
            }
            var carry = drawnTurn[i - 1] * Quaternion.Inverse(turn[i - 1]);
            turn[i] = Quaternion.Normalize(Quaternion.Inverse(carry) * drawnTurn[i] * Quaternion.Inverse(m.CarriedTurn[i]));
            var local = Vector3.Transform(drawnAt[i] - drawnAt[i - 1], Quaternion.Inverse(drawnTurn[i - 1]));
            at[i] = at[i - 1] + Vector3.Transform(Vector3.Transform(local, Quaternion.Inverse(m.Lean[i])) / MathF.Max(m.Grow[i], 0.05f), turn[i - 1]);
        }
    }

    internal static float Angle(Quaternion a, Quaternion b) => 2 * MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Dot(a, b)), 0f, 1f));

    // by character: its shaft's joints as we left them this frame - and what's done to them after that, as measured
    private readonly Dictionary<nint, (int Frame, hkQsTransformf[] Joints)> left = ByAddress.Map<(int Frame, hkQsTransformf[] Joints)>();
    private readonly Dictionary<nint, Change> after = ByAddress.Map<Change>();
    private Change? spare;

    /// <summary>(Bone update) Bent: as its joints are now, that's how we left them.</summary>
    internal unsafe void LeftAs(nint from, hkaPose* pose, int[] chain) {
        var joints = left.TryGetValue(from, out var before) && before.Joints.Length == chain.Length ? before.Joints : new hkQsTransformf[chain.Length];
        for(var i = 0; i < chain.Length; i++) {
            var bone = BoneAt(pose, chain[i], hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) { left.Remove(from); return; }
            joints[i] = *bone;
        }
        ByAddress.MakeRoom(left, 64, from);
        left[from] = (renderFrame, joints);
    }

    // by character: how much thicker across its shaft's middle is drawn than we left it (Customize+), eased
    private readonly Dictionary<nint, float> across = ByAddress.Map<float>();

    /// <summary>(UI) How much thicker across the shaft's middle joint is drawn than we left it: its scale drawn against
    /// as written, on the two axes that aren't the way to the next joint.</summary>
    private void AcrossLearn(nint actor, Vector3[] at, Quaternion[] turn, hkQsTransformf[] joints, Vector3[] drawnScale) {
        var count = at.Length;
        if(count < 2) return;
        var mid = count / 2;
        var next = mid + 1 < count ? mid + 1 : mid - 1;
        var to = Vector3.Abs(Vector3.Transform(at[next] - at[mid], Quaternion.Inverse(turn[mid])));
        var along = to.X >= to.Y && to.X >= to.Z ? 0 : to.Y >= to.Z ? 1 : 2;
        var ls = ToVector(joints[mid].Scale);
        var ds = drawnScale[mid];
        float Ratio(int k) {
            var l = MathF.Abs(k == 0 ? ls.X : k == 1 ? ls.Y : ls.Z);
            return l > 1e-3f ? MathF.Abs(k == 0 ? ds.X : k == 1 ? ds.Y : ds.Z) / l : 1f;
        }
        var now = 0f;
        for(var k = 0; k < 3; k++) if(k != along) now += Ratio(k) * 0.5f;
        if(!float.IsFinite(now)) return;
        now = Math.Clamp(now, 0.3f, 5f);
        ByAddress.MakeRoom(across, 64, actor);
        across[actor] = across.TryGetValue(actor, out var was) ? was + (now - was) * 0.2f : now;
    }

    /// <summary>(UI) The shaft as it's drawn against how we left it: what came after us.</summary>
    internal unsafe void Measure(nint actor) {
        try {
            if(!left.TryGetValue(actor, out var ours) || renderFrame - ours.Frame > 2) { after.Remove(actor); return; }
            var pose = Pose(actor, out _);
            if(pose == null || pose->ModelInSync == 0 || !DpsChain(actor, out var chain) || chain.Length != ours.Joints.Length || chain.Length < 2) return;
            var count = chain.Length;
            using var lentAt = Spare.Array(count, out Vector3[] at);
            using var lentTurn = Spare.Array(count, out Quaternion[] turn);
            using var lentDrawnAt = Spare.Array(count, out Vector3[] drawnAt);
            using var lentDrawnTurn = Spare.Array(count, out Quaternion[] drawnTurn);
            using var lentDrawnScale = Spare.Array(count, out Vector3[] drawnScale);
            var any = false;
            for(var i = 0; i < count; i++) {
                if(!PeekModel(pose, chain[i], out var drawn)) return;
                at[i] = ToVector(ours.Joints[i].Translation);
                turn[i] = TurnOf(ours.Joints[i]);
                drawnAt[i] = ToVector(drawn.Translation);
                drawnTurn[i] = TurnOf(drawn);
                drawnScale[i] = ToVector(drawn.Scale);
                if(i == count - 1) AcrossLearn(actor, at, turn, ours.Joints, drawnScale);
                // (drawn metres from where it was left: nothing to learn from - and what was learnt so far put it there: forgotten,
                // or it's never measured again and stays as it is)
                if(!float.IsFinite(drawnAt[i].X + drawnAt[i].Y + drawnAt[i].Z) || !float.IsFinite(drawnTurn[i].W) || Vector3.Distance(drawnAt[i], at[i]) > 3f) { after.Remove(actor); return; }
                any |= Vector3.Distance(drawnAt[i], at[i]) > 0.0005f || Angle(turn[i], drawnTurn[i]) > 0.01f;
            }
            if(recording.Of(actor) is { } log) {
                log.Append("U f=").Append(renderFrame).Append(" left f=").Append(ours.Frame).Append('\n');
                for(var i = 0; i < count; i++)
                    log.Append("  j").Append(i).Append(" drawn=").Append(LogV(drawnAt[i])).Append(LogQ(drawnTurn[i])).Append(" scale=").Append(LogV(drawnScale[i]))
                        .Append(" left=").Append(LogV(at[i])).Append(LogQ(turn[i])).Append(" scale=").Append(LogV(ToVector(ours.Joints[i].Scale))).Append('\n');
            }
            // (nothing came after: as it is)
            if(!any) { after.Remove(actor); return; }
            after.TryGetValue(actor, out var old);
            if(old != null && old.Shift.Length != count) old = null;
            // (the one before last's, written over: made anew each frame, it was eight arrays for each)
            var m = spare is { } one && one.Shift.Length == count ? one : new Change(count);
            spare = null;
            for(var i = 0; i < count; i++) {
                // on its own: how far it was moved and how it was turned, in its own space as we left it
                var back = Quaternion.Inverse(turn[i]);
                var shift = Vector3.Transform(drawnAt[i] - at[i], back);
                var own = Quaternion.Normalize(back * drawnTurn[i]);
                // carried: its stretch from the joint before it, in that one's space - as left and as drawn
                var grow = old?.Grow[i] ?? 1f;
                var lean = old?.Lean[i] ?? Quaternion.Identity;
                var carriedTurn = Quaternion.Identity;
                float errOwn = 0, errCarried = 0;
                if(i > 0) {
                    var local = Vector3.Transform(at[i] - at[i - 1], Quaternion.Inverse(turn[i - 1]));
                    var localDrawn = Vector3.Transform(drawnAt[i] - drawnAt[i - 1], Quaternion.Inverse(drawnTurn[i - 1]));
                    if(local.Length() > 1e-4f && localDrawn.Length() > 1e-5f) {
                        grow = Math.Clamp(localDrawn.Length() / local.Length(), 0.05f, 20f);
                        lean = FromTo(local, localDrawn);
                    }
                    var carry = drawnTurn[i - 1] * Quaternion.Inverse(turn[i - 1]);
                    carriedTurn = Quaternion.Normalize(Quaternion.Inverse(carry * turn[i]) * drawnTurn[i]);
                    // (how well each way told where this one's drawn, from what was known before)
                    if(old != null) {
                        var span = MathF.Max(localDrawn.Length(), 0.01f);
                        errOwn = Vector3.Distance(drawnAt[i], at[i] + Vector3.Transform(old.Shift[i], turn[i])) + span * Angle(old.Turn[i], own);
                        errCarried = Vector3.Distance(drawnAt[i], drawnAt[i - 1] + Vector3.Transform(Vector3.Transform(local, old.Lean[i]) * old.Grow[i], drawnTurn[i - 1]))
                                     + span * Angle(old.CarriedTurn[i], carriedTurn);
                    }
                }
                if(!float.IsFinite(shift.X + shift.Y + shift.Z) || !float.IsFinite(own.W) || !float.IsFinite(carriedTurn.W) || !float.IsFinite(lean.W) || !float.IsFinite(grow)) return;
                if(old != null) {
                    static Quaternion Ease(Quaternion before, Quaternion measured) => Quaternion.Normalize(Quaternion.Slerp(before, Quaternion.Dot(before, measured) < 0 ? Quaternion.Negate(measured) : measured, 0.5f));
                    shift = Vector3.Lerp(old.Shift[i], shift, 0.5f);
                    own = Ease(old.Turn[i], own);
                    carriedTurn = Ease(old.CarriedTurn[i], carriedTurn);
                    lean = Ease(old.Lean[i], lean);
                    grow = old.Grow[i] + (grow - old.Grow[i]) * 0.5f;
                    m.ErrOwn[i] = old.ErrOwn[i] * 0.8f + errOwn * 0.2f;
                    m.ErrCarried[i] = old.ErrCarried[i] * 0.8f + errCarried * 0.2f;
                    // (the other way only when it's clearly the one that tells it)
                    m.Carried[i] = old.Carried[i];
                    if(i > 0 && !m.Carried[i] && m.ErrCarried[i] < 0.5f * m.ErrOwn[i] - 0.0003f) m.Carried[i] = true;
                    else if(m.Carried[i] && m.ErrOwn[i] < 0.5f * m.ErrCarried[i] - 0.0003f) m.Carried[i] = false;
                } else (m.ErrOwn[i], m.ErrCarried[i], m.Carried[i]) = (0f, 0f, false);
                m.Shift[i] = shift; m.Turn[i] = own; m.Grow[i] = grow; m.Lean[i] = lean; m.CarriedTurn[i] = carriedTurn;
            }
            ByAddress.MakeRoom(after, 64, actor);
            after[actor] = m;
            spare = old;
        } catch(Exception ex) { Log.Warning($"[dps] measure: {ex}"); }
    }

    /// <summary>What's known to come after us, of a shaft with so many joints. Null: nothing, or nothing to go by.</summary>
    internal Change? Known(nint shaft, int count) => after.TryGetValue(shaft, out var known) && known.Shift.Length == count ? known : null;

    /// <summary>How much thicker across it's drawn than we leave it.</summary>
    internal float Across(nint shaft) => across.TryGetValue(shaft, out var now) && now is > 0.2f and < 5f ? now : 1f;

    /// <summary>The ones not going any more: forgotten.</summary>
    internal void KeepOnly(HashSet<nint> going) {
        foreach(var key in left.Keys) if(!going.Contains(key)) { left.Remove(key); after.Remove(key); across.Remove(key); }
    }
}
