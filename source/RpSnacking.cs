using System.Linq;
using SlappyProps;

namespace GrabbySlappy;

// One crisp after another, until the bag's empty or it's clicked again.
public sealed partial class Plugin {
    /// <summary>A six pack with nothing left in it: away with it, once the last one's out.</summary>
    private void RpSixesGone() {
        if(rpItems.Count == 0) return;
        foreach(var six in rpItems.Values.Where(i => i.From.Length == 0 && !i.Going && i.P is { Rig.Kind: "crate", Count: <= 0, Busy: false }).ToArray()) {
            if(rpItems.Values.Any(i => i.P.Pack == six.P)) continue;
            RpLetGo(six.P.Id);
        }
    }

    private long rpMunch;   // (the bag; 0: none)
    private void RpMunchOn() {
        if(rpMunch == 0) return;
        if(SelfActor() is not { } me || !rpItems.TryGetValue(rpMunch, out var bag) || bag.Going || bag.P.Side is not { } side || bag.P.Count <= 0) { rpMunch = 0; return; }
        if(bag.P.Busy || rpWithNext != null) return;
        var free = 1 - RpSide(side);
        var had = rpItems.Values.FirstOrDefault(i => i.P.Owner == me.Address && i.P.Side is { } s && RpSide(s) == free);
        if(had != null) {
            // (the last one's still being eaten, or was left in the hand)
            if(had.P.Rig.Small == 0) rpMunch = 0;
            else if(!had.P.Busy && !had.P.Spent && !had.Going) RpDo(had, Use.Bite);
            return;
        }
        if(!RpTakeFrom(bag, free)) rpMunch = 0;
    }
}
