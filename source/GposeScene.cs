using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.Types;

namespace GrabbySlappy;

// Into GPose with a DPS going - with a pair, with an actor of your own, a scene between your actors: it goes on there, on
// the actors GPose has for everyone in it (you: your own there; a pair: theirs, if there's one by their name - else they
// themselves, as they stand; an actor of yours: itself - it's there as it was). Nothing's ended for it: what you have with
// a pair is left as it is for them, and goes on when you come out. A scene with your own actors comes back out as GPose
// left it.
public sealed partial class Plugin {
    private (nint From, nint On, int Which, DpsHole Hole)[] dpsBeforeGpose = Array.Empty<(nint, nint, int, DpsHole)>();
    private HashSet<(nint From, nint On, int Which)> dpsAnalBeforeGpose = new();   // (...and which of it was on the butthole: a mouth, a hand)
    private (nint From, nint On, int Which)[] gposeSceneIn = Array.Empty<(nint, nint, int)>();   // (what was going, going in)
    private float gposeSceneFor;                                                               // (s left to find everyone in it there)
    private readonly List<(nint Giver, nint Receiver, int Hole)> gposeSceneLast = new();        // (GPose's list, as it was last there)
    private nint gposeSelfLast;                                                                // (...and who you were in it)

    /// <summary>(GPose) Your own actor there: the one with your name that isn't an actor of yours.</summary>
    private IGameObject? GposeSelfCopy() {
        if(Objects.LocalPlayer is not { } self) return null;
        var name = self.Name.TextValue;
        foreach(var obj in Objects)
            if(obj.ObjectIndex >= 200 && obj is ICharacter && obj.Name.TextValue == name && !IsActor(obj.Address)) return obj;
        return null;
    }

    private void GposeSceneEnter() {
        var real = Objects.LocalPlayer?.Address ?? 0;
        // (yours, and your actors': not what other pairs near you have with each other)
        gposeSceneIn = dpsBeforeGpose.Where(d => d.From == real || d.On == real || IsActor(d.From) || IsActor(d.On)).Select(d => (d.From, d.On, d.Which)).Distinct().ToArray();
        gposeSceneFor = gposeSceneIn.Length > 0 ? 4f : 0f;
        gposeSceneLast.Clear();
        gposeSelfLast = 0;
    }

    private void GposeSceneTick() {
        if(gposeSceneFor > 0) {
            gposeSceneFor -= Math.Clamp(ImGui.GetIO().DeltaTime, 0, 0.1f);
            if(GposeSceneTake(gposeSceneFor <= 0) || gposeSceneFor <= 0) gposeSceneFor = 0;
            return;
        }
        // (as it is there now: what comes back out with you)
        if(GposeSelfCopy() is not { } me) return;
        gposeSelfLast = me.Address;
        gposeSceneLast.Clear();
        gposeSceneLast.AddRange(dpsPose);
    }

    /// <summary>True: done - everyone in it found there (or, the last try, whoever was).</summary>
    private bool GposeSceneTake(bool last) {
        var real = Objects.LocalPlayer?.Address ?? 0;
        if(GposeSelfCopy() is not { } me) return false;   // (your own actor turns up a moment after going in)
        var waited = 4f - gposeSceneFor;
        var missing = false;
        nint There(nint who) {
            if(who == real) return me.Address;
            if(IsActor(who)) return ObjectAlive(who) ? who : 0;
            var pair = PairOfCopy(who) is var r and not 0 ? r : who;
            var copy = GposeCopyOf(pair);
            if(copy != 0 && copy != pair && copy != me.Address) return copy;
            // (no actor of theirs there - yet: a moment's wait, then they themselves, as they stand)
            if(waited < 1.5f && !last) { missing = true; return 0; }
            return ObjectAlive(pair) ? pair : 0;
        }
        var there = new List<(nint, nint, int)>();
        var behind = new List<(nint, nint, int)>();
        foreach(var (from, on, which) in gposeSceneIn) {
            var giver = There(from);
            var receiver = There(on);
            if(giver != 0 && receiver != 0 && !there.Contains((giver, receiver, which))) {
                there.Add((giver, receiver, which));
                if(dpsAnalBeforeGpose.Contains((from, on, which))) behind.Add((giver, receiver, which));
            }
        }
        if(missing) return false;
        // (as it was going - every part of it, a mouth and both hands on the one shaft too: put there as it is)
        dpsPose.Clear();
        foreach(var one in there) if(dpsPose.Count < 16) dpsPose.Add(one);
        ReleaseTimedByIpc();   // (another plugin has the timing already: these too)
        // (a mouth or a hand that was on the butthole: on it still - not round the front)
        foreach(var one in behind) if(dpsPose.Contains(one)) dpsPoseKinds[one] = 2;
        if(LoggingOn) Log.Warning($"[gpose] {there.Count} of {gposeSceneIn.Length} DPS going taken into GPose");
        return true;
    }

    private void GposeSceneLeave() {
        gposeSceneFor = 0;
        gposeSceneIn = Array.Empty<(nint, nint, int)>();
        var real = Objects.LocalPlayer?.Address ?? 0;
        var back = new List<(nint, nint, int)>();
        foreach(var (giver, receiver, hole) in gposeSceneLast) {
            var from = giver == gposeSelfLast ? real : giver;
            var on = receiver == gposeSelfLast ? real : receiver;
            // (between you and your actors only - and not what's yours with one already, started by hand: that goes on by itself)
            if(from == 0 || on == 0 || !(from == real || IsActor(from)) || !(on == real || IsActor(on)) || !ObjectAlive(from) || !ObjectAlive(on)) continue;
            if(MyDpsOf(from, on, hole) != null || back.Contains((from, on, hole))) continue;
            back.Add((from, on, hole));
        }
        gposeSceneLast.Clear();
        gposeSelfLast = 0;
        dpsPose.Clear();
        dpsPose.AddRange(back);
    }
}
