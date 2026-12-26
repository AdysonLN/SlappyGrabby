using System;
using System.Collections.Generic;
using System.Linq;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

/// <summary>Which loose weapons there are, and whose: wanted, made, swapped, let go of. What a look's files are is asked (Looks: RpWeapon.cs);
/// the game's calls are its owner's (OwnObjectsGame.cs).</summary>
/// <param name="clock">Seconds.</param>
/// <param name="frame">Which bone update it is.</param>
internal sealed class LooseModels(OwnObjects own, Func<double> clock, Func<int> frame, LooseModels.Looks looks) {
    /// <summary>What's asked of those who know the looks.</summary>
    /// <param name="Zone">The zone they can be in now, 0: nowhere.</param>
    /// <param name="May">Whether Penumbra gives our files, or it's to be tried (again).</param>
    /// <param name="Ready">...and it does.</param>
    /// <param name="Doubt">...asked afresh: at once, or a while after then.</param>
    /// <param name="Gone">(The game's tick) true: it has none of our files any more.</param>
    /// <param name="Given">A look's files given to the weapon lent to it.</param>
    /// <param name="IsProp">Whether that type's a prop.</param>
    /// <param name="StandIn">Whether there's a stand-in for them.</param>
    /// <param name="Arrived">A prop's model has come.</param>
    internal sealed record Looks(Func<uint> Zone, Func<double, bool> May, Func<double, bool> Ready, Action<double> Doubt, Func<double, bool> Gone, Give Given,
        Func<string, bool> IsProp, Func<nint, nint, bool> StandIn, Action<nint, nint> Arrived);
    internal delegate bool Give(LooseSlot slot, string look, nint owner, double now, out string? why);

    // (no item's, no NPC's, in no zone's scenery; one material, no animation or physics of their own. Lent to one look after another: whose
    // files a model has is settled as it's loaded, so a weapon's only taken for that long)
    private static readonly ushort[] LooseWeapons = { 1964, 1965, 1966, 1968, 1970, 1972, 1975, 1976, 1960, 1961, 1951, 1948, 1945, 1933, 1925, 1921, 1919, 1916, 1914, 1910, 1907, 1799, 1707, 509, 619, 690, 693, 1301, 5461, 5521, 551, 1908, 1917, 1918, 1944 };

    /// <summary>A weapon lent to a look: its files are that look's.</summary>
    internal sealed class LooseSlot { public required ushort Weapon; public string Look = string.Empty, Model = string.Empty, File = string.Empty, Material = string.Empty; public double UsedAt, FiledAt; public int Loading; }

    internal sealed class LooseModel {
        public required string Look;
        public nint Model;
        public LooseSlot? Slot;                                  // (while it loads)
        public string File = string.Empty, Material = string.Empty;   // (what it's to come as)
        public double MadeAt;
    }
    internal sealed class Loose {
        public string Look = string.Empty;                       // (wanted now)
        public double WantedAt;
        public nint Body;                                        // (what it's known by to what poses it - the RP props have none)
        public int WantedIn;                                     // (...in which frame last)
        public LooseModel? Now, Next;                            // (Next: another look's, on its way - what there is stays till it's there)
        public LooseModel? Before;                               // (a prop's: the one Now's just taken over from, seen till that's been drawn)
        public int BeforeTill;
    }

    internal readonly LooseSlot[] looseSlots = LooseWeapons.Select(w => new LooseSlot { Weapon = w }).ToArray();
    internal readonly Dictionary<(nint Owner, nint Slot), Loose> loose = new();
    internal readonly Dictionary<string, double> looseBad = new();   // (a look that didn't come out: not tried again till then)
    internal readonly object looseLock = new();

    private uint looseIn;
    internal int looseMade;

    /// <summary>That look wanted for them. False: a stand-in's to be there instead, or still.</summary>
    internal bool LooseWant(nint owner, nint slot, string look) {
        var now = clock();
        bool there, can;
        lock(looseLock) {
            can = looks.May(now) && !(looseBad.TryGetValue(look, out var till) && now < till);
            if(!loose.TryGetValue((owner, slot), out var one)) { if(can) loose[(owner, slot)] = one = new Loose { Body = RpSlot(slot) ? 0 : LooseBody() }; }
            there = one?.Now != null;
            if(one != null && (can || there)) (one.Look, one.WantedAt, one.WantedIn) = (can ? look : one.Now!.Look, now, frame());
        }
        // (a stand-in that's there already stays till the other is)
        return there || can && !looks.StandIn(owner, slot);
    }

    /// <summary>The loose weapon that's there for them. Null: none yet.</summary>
    internal Loose? LooseOf(nint owner, nint slot) { lock(looseLock) return loose.TryGetValue((owner, slot), out var one) && one.Now != null ? one : null; }

    /// <summary>...and it's what's wanted, not still what was there before.</summary>
    internal static bool LooseIsIt(Loose one) => TypePart(one.Now!.Look) == TypePart(one.Look);

    // (never given back while the plugin runs: one that's remembered somewhere a frame too long is still only an empty body)
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<nint, bool> looseBodies = new();
    private static readonly Queue<nint> looseSpare = new();

    internal static bool IsLooseBody(nint actor) => actor != 0 && looseBodies.ContainsKey(actor);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> refused = new();
    /// <summary>Asked for as a character or a thing of the game's: a loose model's body isn't one. It has a skeleton (Pose, Root,
    /// Skeletons.Of) and nothing else. Who needs more has whose it is, and for what: HideNow, RpModelOf. Told once for each who asks.</summary>
    internal static bool Refuses(nint actor, string reader) {
        if(!IsLooseBody(actor)) return false;
        if(refused.TryAdd(reader, true)) Log.Warning($"[own] {reader}: asked for more than the skeleton of a loose model - not given");
        return true;
    }

    /// <summary>(Held: looseLock) one not used for the longest while, or a new one.</summary>
    internal static unsafe nint LooseBody() {
        const int Size = 0x4000;                                 // (more than any character there is)
        if(looseSpare.Count > 16) return looseSpare.Dequeue();
        var body = (nint)System.Runtime.InteropServices.NativeMemory.AllocZeroed(Size);
        ((GameObjectStruct*)body)->ObjectIndex = ushort.MaxValue;
        looseBodies[body] = true;
        return body;
    }

    /// <summary>What it's drawn with from now on.</summary>
    private unsafe void LooseIs(Loose one, LooseModel? now) {
        lock(looseLock) {
            one.Now = now;
            if(one.Body != 0) ((GameObjectStruct*)one.Body)->DrawObject = (DrawObject*)(now?.Model ?? 0);
        }
    }

    /// <summary>Its body let go of: another's, in a while.</summary>
    private void LooseLeaves(Loose one) {
        LooseIs(one, null);
        lock(looseLock) { if(one.Body != 0) { looseSpare.Enqueue(one.Body); Presence.LetGo(one.Body); } one.Body = 0; }
    }

    /// <summary>(Unloading, the bone update off) the bodies freed.</summary>
    internal static unsafe void LooseBodiesGone() {
        looseSpare.Clear();
        foreach(var body in looseBodies.Keys.ToArray()) { looseBodies.TryRemove(body, out _); System.Runtime.InteropServices.NativeMemory.Free((void*)body); }
    }

    /// <summary>The one that's just been taken over from, a frame or two more. 0: none.</summary>
    internal nint RpModelBefore(nint owner, nint slot) { lock(looseLock) return loose.TryGetValue((owner, slot), out var one) && one.Before is { } before ? before.Model : 0; }

    private void LooseBeforeAway(Loose one) {
        LooseModel? before;
        lock(looseLock) (before, one.Before) = (one.Before, null);
        LooseAway(before);
    }

    /// <summary>A weapon for that look: the one that has it, else the one unused the longest - none that's being loaded from.</summary>
    internal static LooseSlot? LooseSlotFor(LooseSlot[] slots, string look) {
        LooseSlot? oldest = null;
        foreach(var slot in slots) {
            if(slot.Look == look) return slot;
            if(slot.Loading == 0 && (oldest == null || slot.UsedAt < oldest.UsedAt)) oldest = slot;
        }
        return oldest;
    }

    /// <summary>(The game's tick, before its own update) made, swapped, taken away.</summary>
    internal void UpdateLoose() {
        if(own.AllGoing) return;                                 // (unloading: all of them go at once, none made any more - DisposeLoose)
        var now = clock();
        try { if(loose.Count > 0) StepLoose(now); } catch(Exception ex) {
            Log.Warning(ex, "[props] loose models: stand-ins instead");
            LooseNone();
            looks.Doubt(now);
        }
        // (always, and after that: what's let go of in this tick isn't seen in this frame any more)
        own.StepRetired(false);
    }

    private void StepLoose(double now) {
        if(looks.Zone() is var zone && zone == 0) { LooseNone(); return; }
        if(looseIn != zone) { LooseNone(); looseIn = zone; return; }
        if(looks.Gone(now)) LooseForget();
        KeyValuePair<(nint Owner, nint Slot), Loose>[] all;
        lock(looseLock) all = loose.ToArray();               // (asked for by the bone update too)
        foreach(var (key, one) in all) {
            if(one.Before != null && frame() >= one.BeforeTill) LooseBeforeAway(one);
            // (on someone: gone with them)
            if(now - one.WantedAt > .3 || !Presence.Has(key.Owner) || key.Slot > 0xFFFF && !Presence.Has(key.Slot)) {
                lock(looseLock) loose.Remove(key);
                var (had, coming) = (one.Now, one.Next);
                LooseLeaves(one);
                LooseBeforeAway(one);
                LooseAway(had);
                LooseAway(coming);
                continue;
            }
            // (another prop where one was: that one's not to be seen as this)
            if(one.Now is { } other && TypePart(other.Look) != TypePart(one.Look)) { LooseIs(one, null); LooseBeforeAway(one); LooseAway(other); }
            if(one.Next is { } late && late.Look != one.Look) { one.Next = null; LooseAway(late); }
            if(one.Now?.Look == one.Look && one.Next == null) continue;
            // (the leash that was in the hands, just clipped on - or unclipped again: the same one carries on)
            if(one.Now == null && one.Body != 0 && all.FirstOrDefault(o => o.Key.Owner == key.Owner && o.Value != one && o.Value.Body != 0 && o.Value.WantedIn < one.WantedIn && o.Value.Now?.Look == one.Look) is { Value: { Now: { } spare } was }) {
                LooseIs(was, null);
                LooseIs(one, spare);
                if(one.Next is { } late2) { one.Next = null; LooseAway(late2); }
                continue;
            }
            // (not wanted any more, only not gone yet: nothing made for it)
            if(one.Next == null && one.WantedIn < frame() - 2) continue;
            if(!looks.Ready(now)) continue;
            if(one.Next == null) LooseMake(key.Owner, one, now);
            else {
                LooseArrives(one, one.Next, now);
                if(one.Next == null && one.Now != null && RpSlot(key.Slot)) looks.Arrived(key.Owner, key.Slot);
            }
        }
    }

    private void LooseMake(nint owner, Loose one, double now) {
        if(looseBad.TryGetValue(one.Look, out var till) && now < till) return;
        if(LooseSlotFor(looseSlots, one.Look) is not { } slot) return;   // (all loading: a moment)
        if(!looks.Given(slot, one.Look, owner, now, out var why)) {
            if(why != null) LooseFails(one.Look, now, why);
            return;
        }
        slot.UsedAt = now;
        var made = OwnObjects.MakeWeapon(slot.Weapon);
        if(made == 0) { LooseFails(one.Look, now, "the game made none"); return; }
        slot.Loading++;
        looseMade++;
        one.Next = new LooseModel { Look = one.Look, Model = made, Slot = slot, MadeAt = now, File = slot.File, Material = slot.Material };
    }

    private void LooseArrives(Loose one, LooseModel next, double now) {
        var state = OwnObjects.LooseState(next.Model);
        if(state != OwnObjects.LooseLoaded && state != OwnObjects.LooseFailed && now - next.MadeAt < RetiredModels.LoadsAtMost) return;
        if(next.Slot is { } slot) { slot.Loading--; next.Slot = null; }
        var why = LooseWrong(next, state);
        one.Next = null;
        if(why != null) { LooseAway(next); LooseFails(next.Look, now, why); return; }
        var had = one.Now;
        LooseIs(one, next);
        if(had == null || !looks.IsProp(TypePart(had.Look))) { LooseAway(had); return; }
        LooseBeforeAway(one);
        lock(looseLock) (one.Before, one.BeforeTill) = (had, frame() + 2);
    }

    private void LooseFails(string look, double now, string why) {
        lock(looseLock) looseBad[look] = now + 30;
        looks.Doubt(-99);                                         // (asked afresh whether it can be done at all)
        Log.Warning($"[props] {look} as a loose model: {why} - a stand-in instead for now");
    }

    /// <summary>The only way out for one: hidden at the end of this tick, destroyed in one a moment later, if the world still has it (OwnObjects.cs).
    /// The weapon it's still loading from is taken till it's done.</summary>
    private void LooseAway(LooseModel? one) {
        if(one == null) return;
        var slot = one.Slot;
        own.LetGo(one.Model, one.MadeAt, slot == null ? null : () => slot.Loading--);
        (one.Model, one.Slot) = (0, null);
    }

    /// <summary>All of them away.</summary>
    internal void LooseNone() {
        if(loose.Count == 0) return;
        Loose[] all;
        lock(looseLock) { all = loose.Values.ToArray(); loose.Clear(); }
        foreach(var one in all) foreach(var model in new[] { one.Now, one.Next, one.Before }) {
            LooseLeaves(one);
            LooseAway(model);
        }
    }

    /// <summary>Penumbra's started again: it has none of our files any more.</summary>
    private void LooseForget() {
        foreach(var slot in looseSlots) slot.Look = string.Empty;
        lock(looseLock) looseBad.Clear();
    }

    /// <summary>A look tuned: made again, what has it.</summary>
    internal void LooseAgain(string look) {
        foreach(var slot in looseSlots) if(slot.Look == look) slot.Look = string.Empty;
        lock(looseLock) foreach(var one in loose.Values) if(one.Now is { } now && now.Look == look) now.Look = look + " ";
    }

    /// <summary>Hidden this moment.</summary>
    internal void LooseHide(nint owner, nint slot) {
        lock(looseLock) if(loose.TryGetValue((owner, slot), out var one) && one.Now is { Model: not 0 } now) OwnObjects.LooseHidden(now.Model);
    }

    internal static readonly HashSet<nint> loosePosed = new();    // (this frame)

    /// <summary>(The bone update, last of all) one nobody's put anywhere now isn't seen: put away, it's there a moment longer - its
    /// bones as they come, three times too big.</summary>
    internal unsafe void LooseUnposed() {
        if(loose.Count == 0) return;
        lock(looseLock) foreach(var one in loose.Values) { Unposed(one.Now); Unposed(one.Before); }
        static void Unposed(LooseModel? of) {
            if(of is { Model: not 0 } now && !loosePosed.Contains(now.Model)) {
                // (and nothing of it either way, should it be drawn once more)
                if(ModelPose(now.Model, out var skeleton) != null) PlaceModel(now.Model, skeleton, ((DrawObject*)now.Model)->Object.Position, .0001f);
                OwnObjects.LooseHidden(now.Model);
            }
        }
    }

    /// <summary>Put away: its model goes in the game's next tick.</summary>
    internal void LooseDrop(nint owner, nint slot) { lock(looseLock) if(loose.TryGetValue((owner, slot), out var one)) one.WantedAt = -99; }

    internal (int There, int Coming) LooseCount() {
        int weapons = 0, coming = 0;
        lock(looseLock) foreach(var one in loose.Values) { if(one.Now != null) weapons++; else coming++; }
        return (weapons, coming);
    }
}
