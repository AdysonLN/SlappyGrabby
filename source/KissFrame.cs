using System.Collections.Generic;

namespace GrabbySlappy;

/// <summary>(The bone update) the kisses, and what's posed after them in the same go: a mouth in a DPS, crouching, breasts, legs, phones and hands.</summary>
internal sealed class KissFrame(Kissing kissing, KissBones kissBones, Oral oral, Sequence sequence, Stances stances, DpsBender dpsBender, MouthSounds mouthSounds, Sounds soundPlayer,
    CrouchFrame crouch, Tits tits, PhonePoser phonePoser, Scene scene, CarryPoser carryPoser, LiveHands liveHands, HeadWatch headWatch, Perf perf) {
    /// <summary>The DPS mouth leans just like a kiss, so even without a kiss the rest still runs.</summary>
    internal void Apply() {
        if(kissing.PoseKisses(soundPlayer)) headWatch.Trace("kiss");
        using(perf.Time("kiss: oral")) oral.Apply(new(sequence.Now?.MouthPace, stances, dpsBender, mouthSounds));
        headWatch.Trace("oral");
        stances.MouthsDone();
        using(var lent = Spare.List(out List<nint> readied)) {
            liveHands.ReadyLeft(readied);
            foreach(var who in readied) kissBones.MarkDone(who);
        }
        using(perf.Time("kiss: crouch")) crouch.AfterKisses();
        headWatch.Trace("crouch");
        using(perf.Time("kiss: tits")) tits.ApplyTits();   // (after the crouch: its bob on top of it - the crouch would set the back and head again)
        headWatch.Trace("tits");
        using(perf.Time("kiss: stances held")) { stances.HandsBowsLeft(); stances.KissStancesHold(); }
        headWatch.Trace("legs");
        using(perf.Time("kiss: phones after")) phonePoser.ApplyPhonesLate();
        using(perf.Time("kiss: hands after")) {
            if(kissBones.Moved.Count > 0 && scene.Carries.Count > 0) {
                using var lent = Spare.Set(out HashSet<nint> changed);
                try { carryPoser.HandsAfterKiss(kissBones.Moved, changed); }
                finally { foreach(var who in changed) kissBones.MarkDone(who); }   // (keep the ones done even if a later pair failed)
            }
            liveHands.HandsAfterKiss();
        }
        headWatch.Trace("hands-after");
        using(perf.Time("kiss: record")) kissBones.KissRecord();
    }
}
