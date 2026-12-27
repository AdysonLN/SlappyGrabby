using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

/// <summary>A mouth moves its owner, or who it's on: the hands of those, and any hand on them, are put on after it (Kiss.cs, Oral.cs) - once, on
/// the bodies as it left them.</summary>
internal sealed class MouthHands(HandPoser handPoser, Holds holds, Actors ownActors, Scene scene, Leaning leaning, Stances stances, SkinNow skinNow, Kissing kissing, KissBones kissBones, Oral oral,
    Dictionary<string, RemotePlayer> remotes, Perf perf) {
    // (Legs: they may take their owner's legs and back to what they hold. Ready: those are there already, or go with the lean.)
    private readonly record struct Waiting(nint Who, Holds.Slots Set, bool Local, bool Cheap, bool Legs, bool Ready);
    private readonly List<Waiting> handsAfterKiss = new();
    private readonly HashSet<nint> waiting = ByAddress.Set();   // (whose hands wait: one on their arm waits too)

    /// <summary>(Before the hands, a part of its own:) what they left for the parts after them the frame before. Those go on while
    /// the hands are left out after errors, and would take it for this frame's.</summary>
    internal void Forget() {
        handsAfterKiss.Clear();
        waiting.Clear();
    }

    /// <summary>A mouth moves their body this frame.</summary>
    private bool MouthMoves(nint who) => leaning.Has(who) || kissing.InPose(who) || scene.Kisses.Lips(who) || scene.Mouths.By(who) || oral.By(who);

    /// <summary>(Before the hands) whose wait this frame.</summary>
    internal void FindWaiting() {
        waiting.Clear();
        if(scene.Kisses.Count == 0 && kissing.Count == 0 && scene.Mouths.Count == 0 && !oral.Any && !leaning.Any) return;
        for(bool more = true; more;) {
            more = false;
            if(SelfActor() is { } self) more |= Finds(self.Address, holds.ActingNow.Hands);
            foreach(var remote in remotes.Values) if(remote.Owner != 0) more |= Finds(remote.Owner, remote.Hands);
            foreach(var (who, set) in holds.Others) more |= Finds(who, set);
        }

        bool Finds(nint who, Holds.Slots set) => !waiting.Contains(who) && MouthWants(who, set) && waiting.Add(who);
    }

    /// <summary>A mouth moves them or somebody they hold. (A leash alone: its hand's where the arm hangs.)</summary>
    private bool MouthWants(nint who, Holds.Slots set) {
        foreach(var h in set) if(h is { Leash: false } && (MouthMoves(who) || h.Actor != who && (MouthMoves(h.Actor) || waiting.Contains(h.Actor)))) return true;
        return false;
    }

    /// <summary>Put off till the mouths are done. True: not posed now.</summary>
    internal bool Wait(nint who, Holds.Slots set, bool local, List<nint> followed, bool cheap = false, bool legs = true) {
        if(MouthWants(who, set)) {
            // (a mouth that has their legs: the body goes to what the hands hold with its lean)
            var late = stances.LegsForLips(who);
            var one = new Waiting(who, set, local, cheap, legs, !late);
            using(var scope = ActingFor(one).Begin()) handPoser.ReadyHandSet(who, set, local, followed, legs, !late);
            handsAfterKiss.Add(one);
            return true;
        }
        if(!WaitsFor(who, set)) return false;
        handsAfterKiss.Add(new(who, set, local, cheap, false, true));
        return true;
    }

    // (the actor whose hands the mouse has: as its own, as yours are - Actors.cs)
    private Acting ActingFor(in Waiting one) =>
        one.Local && one.Who == ownActors.HandsShown && ownActors.HandsObject is { } asActor && asActor.Address == one.Who ? new(one.Set, asActor) : holds.ActingNow;

    /// <summary>(In a mouth's lean, their legs where it has them) the back bowed to what their hands hold.</summary>
    internal unsafe bool BowUnderLips(nint who, Body body, hkaPose* pose, Quaternion headWas, HashSet<int> touched) {
        foreach(var one in handsAfterKiss)
            if(one.Who == who && one.Legs && !one.Ready) {
                using var scope = ActingFor(one).Begin();
                return stances.BowUnderLips(who, body, pose, one.Set, headWas, touched);
            }
        return stances.BowUnderLips(who, body, pose, null, headWas, touched);
    }

    /// <summary>...and turned to it.</summary>
    internal unsafe bool TurnUnderLips(nint who, Body body, hkaPose* pose, Quaternion headWas, HashSet<int> touched) {
        var turned = false;
        for(var i = 0; i < handsAfterKiss.Count; i++) {
            var one = handsAfterKiss[i];
            if(one.Who != who || one.Ready) continue;
            handsAfterKiss[i] = one with { Ready = true };
            using var scope = ActingFor(one).Begin();
            turned |= handPoser.TurnUnderLips(who, body, pose, one.Set, one.Local, one.Legs, headWas, touched);
        }
        return turned;
    }

    /// <summary>(The mouths are done) one that had their legs has let go of them: the hands have them again.</summary>
    internal void ReadyLeft(List<nint> followed) {
        for(var i = 0; i < handsAfterKiss.Count; i++) {
            var one = handsAfterKiss[i];
            if(one.Ready || !ObjectAlive(one.Who)) continue;
            handsAfterKiss[i] = one with { Ready = true };
            using var scope = ActingFor(one).Begin();
            handPoser.ReadyHandSet(one.Who, one.Set, one.Local, followed, one.Legs, true);
        }
    }

    /// <summary>Hands that go on after a mouth whether it moves anybody now or not.</summary>
    internal bool WaitsFor(nint actor, Holds.Slots set) {
        var kissed = kissing.InPose(actor) || scene.Stances.Has(actor);
        // (a mouth on a shaft or a pussy: crouched or kneeling for it after the hands - a hand on your own shaft or pussy
        // meanwhile reaches it where the body's gone down to, not where it stood)
        // (...till it has let go of the body altogether: still easing out once it's over)
        var mouth = scene.Mouths.Has(actor) || oral.Involves(actor);
        if(!kissed && !mouth) return false;
        foreach(var h in set) {
            if(h is not { Leash: false }) continue;
            if(kissed && ZoneDef.All[h.Zone].Kind == ZoneKind.Hand && h.Actor != actor) return true;
            if(h.Actor == actor && h.Stroking && !h.Releasing) return true;
        }
        return false;
    }

    /// <summary>The hands put off till after the mouths: posed now, the bodies as those left them.</summary>
    internal void Apply() {
        if(handsAfterKiss.Count == 0) return;
        using var lent = Spare.List(out List<nint> followed);
        // (read as they are from here on, not as they were drawn last frame)
        foreach(var one in handsAfterKiss) {
            BodyFor(one.Who).FinalFrame = renderFrame;
            foreach(var h in one.Set) if(h != null && ObjectAlive(h.Actor)) BodyFor(h.Actor).FinalFrame = renderFrame;
        }
        foreach(var one in handsAfterKiss)
            if(ObjectAlive(one.Who)) using(perf.Time("hands: after the kiss")) {
                skinNow.Forget(one.Who);
                foreach(var h in one.Set) if(h != null && h.Actor != one.Who) skinNow.Forget(h.Actor);
                using var scope = ActingFor(one).Begin();
                handPoser.ApplyHandSet(one.Who, one.Set, one.Local, followed, false, true, one.Cheap);
            }
        handsAfterKiss.Clear();
        foreach(var who in followed) kissBones.MarkDone(who);   // (noted with the kiss's: kissBones.KissRecord)
    }
}
