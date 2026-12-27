using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// Hands on a body a phone has turned. The hands are posed before the phones - so a hand on your own hips, chest or head
// was put where they'd be without the turn, and whoever held you had their hand there too. Those are put off till the
// body's turned (as the kiss does with hands held), and what's picked with the mouse goes by the body as it's drawn.
internal sealed partial class PhoneBodies(Scene scene, Crouching crouching, Func<nint, bool> kissed) {
    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, int> phoneTurnedAt = ByAddress.Shared<int>();   // (who a phone turned, and the frame it last did)

    // (the body turned by a phone, as its hands are posed after it: how far round the chest is, and the middle it's turned
    // about. An arm's own side, "in toward the chest" and the example poses go by the chest - by the way the character
    // stands, a chest a quarter turn round had its shoulder past the middle, and the elbow was sent through the chest)
    internal Quaternion HandsBodyTurn { get; private set; } = Quaternion.Identity;
    private Vector3 handsBodyMid;
    internal Vector3 OffBody(Vector3 way) => Vector3.Transform(way, Quaternion.Conjugate(HandsBodyTurn));   // (a way, off the chest)
    internal Vector3 InBodyFrame(Vector3 at) => OffBody(at - handsBodyMid);                                  // (a place, from its middle)
    internal void HandFrame(Quaternion turn, Vector3 mid) => (HandsBodyTurn, handsBodyMid) = (turn, mid);

    internal bool AnyTurned => !phoneTurnedAt.IsEmpty;
    internal void NotePhoneTurn(nint who) => phoneTurnedAt[who] = renderFrame;
    internal bool PhoneTurned(nint actor, bool thisFrame = false) =>
        phoneTurnedAt.TryGetValue(actor, out var at) && (thisFrame ? at == renderFrame : at >= renderFrame - 2);

    /// <summary>...and how they're drawn is measured each frame (a crowd's aren't - what was last measured of them could be old).</summary>
    internal bool PhoneDrawn(nint actor) => PhoneTurned(actor) && Follows(actor);

    internal void RefreshTurns(SkinNow skinNow) {
        foreach(var (actor, at) in phoneTurnedAt) {
            if(at < renderFrame - 2) phoneTurnedAt.TryRemove(actor, out _);
            else skinNow.Forget(actor);   // (read before the turn: read again)
        }
    }
}

internal sealed partial class PhonePoser {
    private readonly Dictionary<nint, (Holds.Slots Set, bool Local, bool Cheap)> handsWithPhone = new();   // (on their own body, the phone in the other hand: in the phone's own pass)
    private readonly List<(nint Who, Holds.Slots Set, bool Local, bool Cheap)> handsAfterPhones = new();   // (on someone turned: once all the phones are done)

    internal void ForgetPhoneHands() {
        handsWithPhone.Clear();
        handsAfterPhones.Clear();
    }

    /// <summary>These hands are put off till the phones have turned who they're on (true: not posed now).</summary>
    internal bool HandsWaitForPhone(nint actor, Holds.Slots set, bool local, bool cheap) {
        if(!phoneBodies.AnyTurned) return false;
        if(phoneBodies.Weight(actor) is { } up) {
            // (all the way up: while it's still coming up or going down, the old way - along with the turn)
            var side = phone.SideOf(actor);
            if(up < .999f || !phoneBodies.PhoneTurned(actor) || set[side] != null || set[1 - side] is not { Leash: false } own || own.Actor != actor) return false;
            handsWithPhone[actor] = (set, local, cheap);
            return true;
        }
        var on = false;
        foreach(var hold in set) {
            if(hold == null) continue;
            if(hold.Leash || ZoneDef.All[hold.Zone].Kind == ZoneKind.Hand) return false;
            on |= hold.Actor != actor && phoneBodies.PhoneTurned(hold.Actor);
        }
        if(on) handsAfterPhones.Add((actor, set, local, cheap));
        return on;
    }

    /// <summary>(The phone's pass, the body turned) the other hand, on its own body.</summary>
    private unsafe void PoseHandWithPhone(nint actor, Body body, hkaPose* pose, float? chestTurn,
        Dictionary<int, FFXIVClientStructs.Havok.Common.Base.Math.QsTransform.hkQsTransformf> starts, HashSet<int> touched) {
        if(!handsWithPhone.Remove(actor, out var waiting)) return;
        // (what the game had under the arm as the turn's carried it: the hands start from it as it is now, and note that)
        var other = 1 - phone.SideOf(actor);
        var upper = BoneIndex(body, pose, Sided.Bone("j_ude_a_", SideName[other]));
        if(upper >= 0)
            foreach(var index in Subtree(body, pose, handPoser.ArmTop(body, pose, other, upper))) {
                var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
                if(bone != null && starts.TryGetValue(index, out var start)) body.Last[index] = new Written { Valid = true, Base = GameUnder(body, actor, index, start), Result = *bone };
            }
        skinNow.Forget(actor);
        if(chestTurn is { } twist && Read(pose, BoneIndex(body, pose, "j_sebo_c"), out var chestAt, out _)) {
            phoneBodies.HandFrame(Quaternion.CreateFromAxisAngle(Vector3.UnitY, twist), chestAt with { Y = 0 });
        }
        using var lent = Spare.List(out List<nint> followed);
        try { handPoser.ApplyBesidePhone(actor, waiting.Set, waiting.Local, followed, waiting.Cheap); }
        finally { phoneBodies.HandFrame(Quaternion.Identity, default); }
        if(upper >= 0) foreach(var index in Subtree(body, pose, handPoser.ArmTop(body, pose, other, upper))) touched.Add(index);
    }

    /// <summary>(After the phones) the hands on someone turned; and any still waiting for a phone that didn't come.</summary>
    internal void HandsAfterPhones() {
        phoneBodies.RefreshTurns(skinNow);
        foreach(var (who, waiting) in handsWithPhone) handsAfterPhones.Add((who, waiting.Set, waiting.Local, waiting.Cheap));
        handsWithPhone.Clear();
        if(handsAfterPhones.Count == 0) return;
        using var lent1 = Spare.List(out List<nint> followed);
        foreach(var (who, set, local, cheap) in handsAfterPhones) {
            if(!ObjectAlive(who) || liveHands.WaitForKiss(who, set, local, followed, cheap)) continue;
            handPoser.ApplyHandSet(who, set, local, followed, true, cheap: cheap);
        }
        handsAfterPhones.Clear();
        foreach(var who in followed) { RecordPre(who); Follow(who); }
    }
}

internal sealed partial class PhoneBodies {
    /// <summary>(Off the bone update) how far one of their other skeletons - the hair's, the face's, a tail's - is from
    /// where the body as drawn has the bone it hangs on. Nothing if it's there already.</summary>
    internal unsafe Matrix4x4 PhoneHungShift(nint actor, hkaPose* hung) {
        if(OnBoneThread || hung == null || hung->Skeleton == null || !PhoneDrawn(actor) || BodyFor(actor).Drawn is not { } drawn) return Matrix4x4.Identity;
        if(crouching.Shifts(actor)) return Matrix4x4.Identity;   // (crouched: moved by that)
        // Presence knows the actor. Each of their poses has its own shift for this frame.
        if(!phoneHung.TryGetValue(actor, out var had)) {
            ByAddress.MakeRoom(phoneHung, 64, actor);
            had = (renderFrame, new());
        } else if(had.Frame != renderFrame) had.Shifts.Clear();
        else if(had.Shifts.TryGetValue((nint)hung, out var known)) return known;
        phoneHung[actor] = (renderFrame, had.Shifts);
        return had.Shifts[(nint)hung] = PhoneHungFrom(actor, hung, drawn);
    }
    private readonly Dictionary<nint, (int Frame, Dictionary<nint, Matrix4x4> Shifts)> phoneHung = ByAddress.Map<(int, Dictionary<nint, Matrix4x4>)>();   // (UI only)

    private unsafe Matrix4x4 PhoneHungFrom(nint actor, hkaPose* hung, FFXIVClientStructs.Havok.Common.Base.Math.QsTransform.hkQsTransformf[] drawn) {
        var body = HandBody(actor);
        var pose = Pose(actor, out _);
        if(pose == null || pose == hung) return Matrix4x4.Identity;
        var bones = hung->Skeleton->Bones;
        for(var i = 0; i < bones.Length; i++) {
            var text = BoneText(hung, i);
            var name = BoneName.Is(text, "j_kao") ? "j_kao" : BoneName.Is(text, "j_kosi") ? "j_kosi" : null;
            if(name == null) continue;
            var on = BoneIndex(body, pose, name);
            if(on < 0 || on >= drawn.Length || !PeekModel(hung, i, out var now)) break;
            var turn = Quaternion.Normalize(TurnOf(drawn[on]) * Quaternion.Conjugate(TurnOf(now)));
            var shift = Matrix4x4.CreateTranslation(-ToVector(now.Translation)) * Matrix4x4.CreateFromQuaternion(turn) * Matrix4x4.CreateTranslation(ToVector(drawn[on].Translation));
            return float.IsFinite(shift.M41 + shift.M42 + shift.M43 + shift.M11) ? shift : Matrix4x4.Identity;
        }
        return Matrix4x4.Identity;
    }
}
