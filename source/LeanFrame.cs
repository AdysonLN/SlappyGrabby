using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace GrabbySlappy;

// The UI step brings the hands, the body and the mouse together. StandingBody already asks Leans where the hands are.
internal sealed class LeanFrame(Settings config, Leans leans, LeanAgain leanAgain, LeanPicker picker, LeanPoses poses, StandingBody standing,
    PropPack propPack, Props props, PropHands propHands, MouseOwner mouseOwner, Dictionary<string, RemotePlayer>.ValueCollection pairs) {
    /// <summary>(The UI, every frame) yours slid along and let go of; pairs' as they've said.</summary>
    internal void UpdateLeans() {
        // (where you've stepped to: not kept in a fight, switched off. The crouch key's level: till you walk off)
        var mine = leans.Self?.Address ?? 0;
        leans.Follow(mine);
        standing.Yours(mine, !config.Enabled || !config.GrabObjects || BetweenAreas || Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat]);
        if(mine != 0 && config.Enabled) leanAgain.PutBack(mine);
        var leanSide = leans.LeanSide();
        if(!leans.Any && leanSide < 0 && !pairs.Any(r => r.Standing.Leans is { Length: > 0 })) return;
        var me = leans.Self?.Address ?? 0;
        if(!config.Enabled || me == 0 || BetweenAreas) { leans.Clear(); mouseOwner.End(MouseOwner.Kind.Lean); return; }
        foreach(var remote in pairs) {
            if(remote.Owner == 0 || remote.Owner == me || !ObjectAlive(remote.Owner) || !Root(remote.Owner, out var theirsAt, out _, out _)) continue;
            for(var side = 0; side < 2; side++) {
                LeanSaid? said = null;
                foreach(var one in remote.Standing.Leans ?? Array.Empty<LeanSaid>()) if(one.Side == side) said = one;
                var has = leans.At(remote.Owner, side);
                if(said == null) { has?.LetGo(); continue; }
                if(!propPack.Ready() || props.LeftOut(remote.Owner)) continue;
                props.SceneNow();
                if(has == null || has.Going) leans.Rest(remote.Owner, side, has = new LeanHand { Theirs = true });
                if(has.Heard(said)) continue;
                var pole = said.Thick > 0 && MathF.Abs(said.Along.Y) > .6f && ((remote.Standing.Stood?.Round ?? 0) >> side & 1) == 0;
                has.FromPair(said, StandingBody.LeanTheirs(remote, theirsAt) + said.At, pole);
            }
        }
        if(leanSide >= 0) picker.Slide(leans.Slid, leanSide);
        var dt = Math.Clamp(lastDt, 0, .1f);
        // All the new hands are in. Removing one leaves the enumerator valid.
        foreach(var (key, lean) in leans) {
            if(!ObjectAlive(key.Who)) { leans.Forget(key.Who, key.Side); continue; }
            var known = propHands.RpArmOf(key.Who, key.Side);
            if(!lean.Going && known is { } arm && LeanPoses.LeanArm(key.Who, key.Side, arm) is { } b) {
                // (walked off from it, turned away)
                if(lean.Wrist == Vector3.Zero) lean.LocateWrist(poses.LeanWristOf(key.Who, lean, arm, b));
                var lacks = standing.Short(key.Who, key.Side) ?? MathF.Max(0, Vector3.Distance(lean.Wrist, b.Shoulder) - arm.Length * b.Scale);
                var back = Vector3.Transform(lean.At - b.Shoulder, Quaternion.Inverse(b.Frame)).Z < -.36f * arm.Length * b.Scale;
                // (on the way to it yet: it may well be behind)
                var far = lacks > .06f && Environment.TickCount64 - lean.SlidAt > 100 || back && standing.ToGo(key.Who) <= .05f;
                // (a pair's: they say when it's let go of. Only on their way here yet, as they're seen: it waits)
                if(lean.Theirs && lacks < .6f * arm.Length * b.Scale) far = false;
                lean.OutOfReach(far, dt);
            }
            if(!lean.Going) continue;
            if(lean.FadeOut(dt) || known is null or { Weight: <= 0 }) leans.Forget(key.Who, key.Side);
        }
    }
}
