using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using Skeleton = FFXIVClientStructs.FFXIV.Client.Graphics.Render.Skeleton;

namespace GrabbySlappy;

/// <summary>Which loose weapons there are, and whose: wanted, made, swapped, let go of. What a look's files are is asked (Looks: RpWeapon.cs);
/// the game's calls are its owner's (OwnObjectsGame.cs). All of it on the game's thread, unloading too (CanUnloadAsync is false):
/// nothing's locked.</summary>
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
    /// <param name="Back">A weapon's files taken back: it's the game's own again.</param>
    /// <param name="Tested">Whether there are test props: every tick counts then.</param>
    /// <param name="Wrong">What's wrong with one that's done loading, or couldn't. Null: nothing.</param>
    internal sealed record Looks(Func<uint> Zone, Func<double, bool> May, Func<double, bool> Ready, Action<double> Doubt, Func<double, bool> Gone, Give Given,
        Func<string, bool> IsProp, Func<nint, nint, bool> StandIn, Action<nint, nint> Arrived, Action<ushort> Back, Func<bool> Tested, Func<LooseModel, byte, string?> Wrong);
    internal delegate bool Give(LooseSlot slot, string look, nint owner, double now, out string? why);

    // (no item's, no NPC's, no instrument, in no animation's hands - looked for in the game's own tables, in what each animation calls up and in the
    // animations of people themselves, 25 December 2026: most of those there used to be are what an emote holds, a tomestone, a book, a bouquet, and
    // that was one of ours then. One material, no animation or physics of their own. Lent to one look after another: whose files a model has is
    // settled as it's loaded, so a weapon's only taken for that long, and given back right after)
    private static readonly ushort[] LooseWeapons = { 1951, 1914, 1707, 1301, 619, 551, 5461, 5521 };
    private const double LooseKeeps = .6;                        // (seconds after the last one's come: more of the same may be wanted)
    private const double LooseAsks = 3;                          // (...while Penumbra's still waited for: longer than that takes to be called off - LooseLooks.LooseGiven)

    /// <summary>A weapon lent to a look: its files are that look's.</summary>
    internal sealed class LooseSlot { public required ushort Weapon; public string Look = string.Empty, Model = string.Empty, File = string.Empty, Material = string.Empty; public double UsedAt, FiledAt; public int Loading; public bool Lent; }   // (Lent: its files are ours at the moment, whatever look they're of)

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

    private readonly LooseSlot[] looseSlots = LooseWeapons.Select(w => new LooseSlot { Weapon = w }).ToArray();
    private readonly Dictionary<(nint Owner, nint Slot), Loose> loose = new();
    private readonly Dictionary<string, double> looseBad = new();   // (a look that didn't come out: not tried again till then)

    private uint looseIn;
    private int looseMade;

    /// <summary>That look didn't come out: not tried again for now.</summary>
    internal bool LooseFailed(string look) => looseBad.ContainsKey(look);
    /// <summary>How many looks that is; how many models have been made so far; how many weapons there are to lend, and which are lent.</summary>
    internal int LooseFailures => looseBad.Count;
    internal int LooseMade => looseMade;
    internal int LooseWeaponsAll => looseSlots.Length;
    internal IEnumerable<ushort> LooseLent => looseSlots.Where(s => s.Lent).Select(s => s.Weapon);
    /// <summary>All there are, wanted by whom and what for, how long since they last were. Model 0: on its way.</summary>
    internal IEnumerable<(nint Owner, nint Slot, string Look, nint Model, double Ago)> LooseAll() {
        var now = clock();
        foreach(var ((owner, slot), one) in loose) yield return (owner, slot, one.Look, one.Now?.Model ?? 0, now - one.WantedAt);
    }
    internal bool LooseAny => loose.Count > 0;

    /// <summary>That look wanted for them. False: a stand-in's to be there instead, or still.</summary>
    internal bool LooseWant(nint owner, nint slot, string look) {
        if(own.AllGoing) return true;                            // (unloading: nothing more's made, a stand-in neither)
        Presence.OnThread("a loose model asked for");
        var now = clock();
        var can = looks.May(now) && !(looseBad.TryGetValue(look, out var till) && now < till);
        if(!loose.TryGetValue((owner, slot), out var one)) { if(can) loose[(owner, slot)] = one = new Loose { Body = RpSlot(slot) ? 0 : LooseBody() }; }
        var there = one?.Now != null;
        if(one != null && (can || there)) (one.Look, one.WantedAt, one.WantedIn) = (can ? look : one.Now!.Look, now, frame());
        // (a stand-in that's there already stays till the other is)
        return there || can && !looks.StandIn(owner, slot);
    }

    /// <summary>The loose weapon that's there for them. Null: none yet.</summary>
    internal Loose? LooseOf(nint owner, nint slot) {
        Presence.OnThread("a loose model looked up");
        return loose.TryGetValue((owner, slot), out var one) && one.Now != null ? one : null;
    }

    /// <summary>...its model, if it's had that look for a while: nothing on its way, nothing just taken over from. 0: it isn't so.</summary>
    internal nint LooseSettled(nint owner, nint slot, string look) => loose.TryGetValue((owner, slot), out var one) && one is { Next: null, Before: null, Now: { } now } && now.Look == look ? now.Model : 0;

    /// <summary>...and it's what's wanted, not still what was there before.</summary>
    internal static bool LooseIsIt(Loose one) => TypePart(one.Now!.Look) == TypePart(one.Look);

    // (never given back while the plugin runs: one that's remembered somewhere a frame too long is still only an empty body)
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<nint, bool> looseBodies = new();
    private static readonly Queue<nint> looseSpare = new();

    internal static bool IsLooseBody(nint actor) => actor != 0 && looseBodies.ContainsKey(actor);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> refused = new();
    /// <summary>Asked for as a character or a thing of the game's: a loose model's body isn't one. It has a skeleton (Pose, Root,
    /// Skeletons.Of) and nothing else. Who needs more has whose it is, and for what: HideNow, PropModels.ModelOf. Told once for each who asks.</summary>
    internal static bool Refuses(nint actor, string reader) {
        if(!IsLooseBody(actor)) return false;
        if(refused.TryAdd(reader, true)) Log.Warning($"[own] {reader}: asked for more than the skeleton of a loose model - not given");
        return true;
    }

    /// <summary>One not used for the longest while, or a new one.</summary>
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
        one.Now = now;
        if(one.Body != 0) ((GameObjectStruct*)one.Body)->DrawObject = (DrawObject*)(now?.Model ?? 0);
    }

    /// <summary>Its body let go of: another's, in a while.</summary>
    private void LooseLeaves(Loose one) {
        LooseIs(one, null);
        if(one.Body != 0) { looseSpare.Enqueue(one.Body); Presence.LetGo(one.Body); }
        one.Body = 0;
    }

    /// <summary>(Unloading, the bone update off) the bodies freed.</summary>
    internal static unsafe void LooseBodiesGone() {
        looseSpare.Clear();
        foreach(var body in looseBodies.Keys.ToArray()) { looseBodies.TryRemove(body, out _); System.Runtime.InteropServices.NativeMemory.Free((void*)body); }
    }

    /// <summary>The one that's just been taken over from, a frame or two more. 0: none.</summary>
    internal nint RpModelBefore(nint owner, nint slot) => loose.TryGetValue((owner, slot), out var one) && one.Before is { } before ? before.Model : 0;

    private void LooseBeforeAway(Loose one) {
        LooseAway(one.Before);
        one.Before = null;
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

    /// <summary>Whether a weapon's done with: all that were made from it are there.</summary>
    internal static bool LooseDone(LooseSlot slot, double now) => slot.Lent && slot.Loading == 0 && now - Math.Max(slot.UsedAt, slot.FiledAt) > (slot.Model.Length > 0 ? LooseAsks : LooseKeeps);
    /// <summary>Given back: from here on that weapon's its own again, for whoever holds one. What's been made keeps the files it came with.</summary>
    private void LooseGiveBack(double now) {
        foreach(var slot in looseSlots) {
            if(!LooseDone(slot, now)) continue;
            try { looks.Back(slot.Weapon); } catch(Exception ex) { slot.UsedAt = now + 5; Log.Warning($"[props] weapon {slot.Weapon} couldn't be given back: {ex.Message}"); continue; }
            slot.Lent = false;
            (slot.Look, slot.Model, slot.File, slot.Material) = (string.Empty, string.Empty, string.Empty, string.Empty);
        }
    }

    /// <summary>(The game's tick, before its own update) made, swapped, taken away.</summary>
    internal void UpdateLoose() {
        if(own.AllGoing) return;                                 // (unloading: all of them go at once, none made any more - PropModels.End)
        var now = clock();
        try {
            CountSkeletons();
            LooseGiveBack(now);
            if(loose.Count > 0) StepLoose(now);
        } catch(Exception ex) {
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
        var all = loose.ToArray();
        looseComing = 0;
        foreach(var (_, one) in all) if(one.Next != null) looseComing++;
        var left = 200;                                          // (of a great many: not all in one go)
        foreach(var (key, one) in all) {
            if(one.Before != null && frame() >= one.BeforeTill) LooseBeforeAway(one);
            // (on someone: gone with them)
            if(now - one.WantedAt > .3 || !Presence.Has(key.Owner) || key.Slot > 0xFFFF && !Presence.Has(key.Slot)) {
                if(key.Slot is >= RpTestSlot and < RpTestSlot + RpTestMost + RpMost && left-- <= 0) continue;
                loose.Remove(key);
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
            // (the game has no place for more)
            if(one.Next == null && !SkeletonRoom(skeletonsNow, looseComing)) continue;
            if(one.Next == null) { LooseMake(key.Owner, one, now); if(one.Next != null) looseComing++; }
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
        var made = own.MakeWeapon(slot.Weapon);
        if(made == 0) { LooseFails(one.Look, now, "the game made none"); return; }
        slot.Loading++;
        looseMade++;
        one.Next = new LooseModel { Look = one.Look, Model = made, Slot = slot, MadeAt = now, File = slot.File, Material = slot.Material };
    }

    private void LooseArrives(Loose one, LooseModel next, double now) {
        var state = OwnObjects.LooseState(next.Model);
        if(state != OwnObjects.LooseLoaded && state != OwnObjects.LooseFailed && now - next.MadeAt < RetiredModels.LoadsAtMost) return;
        if(next.Slot is { } slot) { slot.Loading--; slot.UsedAt = now; next.Slot = null; }
        var why = looks.Wrong(next, state);
        one.Next = null;
        if(why != null) { LooseAway(next); LooseFails(next.Look, now, why); return; }
        var had = one.Now;
        LooseIs(one, next);
        if(had == null || !looks.IsProp(TypePart(had.Look))) { LooseAway(had); return; }
        LooseBeforeAway(one);
        (one.Before, one.BeforeTill) = (had, frame() + 2);
    }

    private void LooseFails(string look, double now, string why) {
        looseBad[look] = now + 30;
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
        var all = loose.Values.ToArray();
        loose.Clear();
        foreach(var one in all) foreach(var model in new[] { one.Now, one.Next, one.Before }) {
            LooseLeaves(one);
            LooseAway(model);
        }
    }

    /// <summary>Penumbra's started again: it has none of our files any more.</summary>
    private void LooseForget() {
        foreach(var slot in looseSlots) (slot.Look, slot.Lent) = (string.Empty, false);
        looseBad.Clear();
    }

    /// <summary>That look's files aren't what a weapon has any more: given to one anew.</summary>
    internal void LooseStale(string look) { foreach(var slot in looseSlots) if(slot.Look == look) slot.Look = string.Empty; }

    /// <summary>Looks tuned: made again, what has one.</summary>
    internal void LooseAgain(Func<string, bool> which) {
        foreach(var look in looseSlots.Select(s => s.Look).Where(l => l.Length > 0 && which(l)).Distinct().ToArray()) LooseAgain(look);
    }
    private void LooseAgain(string look) {
        LooseStale(look);
        foreach(var one in loose.Values) if(one.Now is { } now && now.Look == look) now.Look = look + " ";
    }

    /// <summary>Hidden this moment.</summary>
    internal void LooseHide(nint owner, nint slot) {
        Presence.OnThread("a loose model hidden");
        if(loose.TryGetValue((owner, slot), out var one) && one.Now is { Model: not 0 } now) OwnObjects.LooseHidden(now.Model);
    }

    private static readonly HashSet<nint> loosePosed = new();     // (this frame)
    /// <summary>(The bone update) that model's been put where it's to be, in this frame: it's seen.</summary>
    internal static void LoosePosed(nint model) => loosePosed.Add(model);
    /// <summary>(The bone update, first of all) none yet.</summary>
    internal static void LoosePosedNone() => loosePosed.Clear();

    /// <summary>(The bone update, last of all) one nobody's put anywhere now isn't seen: put away, it's there a moment longer - its
    /// bones as they come, three times too big.</summary>
    internal unsafe void LooseUnposed() {
        if(loose.Count == 0) return;
        foreach(var one in loose.Values) { Unposed(one.Now); Unposed(one.Before); }
        static void Unposed(LooseModel? of) {
            if(of is { Model: not 0 } now && !loosePosed.Contains(now.Model)) {
                // (and nothing of it either way, should it be drawn once more)
                if(ModelPose(now.Model, out var skeleton) != null) PlaceModel(now.Model, skeleton, ((DrawObject*)now.Model)->Object.Position, .0001f);
                OwnObjects.LooseHidden(now.Model);
            }
        }
    }

    /// <summary>Where a prop's model is, for the game: what of it's in sight goes by that, and by how big it's said to be.</summary>
    internal static unsafe void PlaceModel(nint model, Skeleton* skeleton, Vector3 at, float size) {
        var draw = (DrawObject*)model;
        draw->Object.Position = at;
        draw->Object.Rotation = Quaternion.Identity;
        draw->Object.Scale = new Vector3(size);
        draw->Object.IsTransformChanged = true;
        skeleton->Transform.Position = at;
        skeleton->Transform.Rotation = Quaternion.Identity;
        skeleton->Transform.Scale = new Vector3(size);
    }

    /// <summary>Put away: its model goes in the game's next tick.</summary>
    internal void LooseDrop(nint owner, nint slot) { if(loose.TryGetValue((owner, slot), out var one)) one.WantedAt = -99; }

    /// <summary>What a prop's drawn with goes along to its new owner's: not a new one made, that takes a moment.</summary>
    internal void LooseMoves((nint Owner, nint Slot) from, (nint Owner, nint Slot) to) {
        Presence.OnThread("a loose model handed on");
        if(!loose.Remove(from, out var one)) return;
        // (one that's on its way out there still: it goes where this was)
        if(loose.Remove(to, out var other)) loose[from] = other;
        loose[to] = one;
        (one.WantedAt, one.WantedIn) = (clock(), frame());
    }

    // ---- how many there's room for. The game goes through every skeleton there is each frame - everyone's body, clothes, weapons, mounts, and
    // each loose model of ours - and has a list for them with 2048 places. One more, and it crashes (seen at 2051, 25 December 2026). So they're
    // counted, and none of ours is made once there's hardly any room left: what the zone itself brings comes first.

    internal const int SkeletonPlaces = 2048;
    internal const int SkeletonsFull = 1900, SkeletonsShed = 1985;   // (no more of ours from here on; from here on some of the test props go)
    private int skeletonsNow, skeletonsOurs, looseComing;
    private long skeletonsAt;
    internal int SkeletonsNow => skeletonsNow;
    /// <summary>...but for ours.</summary>
    internal int SkeletonsOthers => skeletonsNow - skeletonsOurs;
    /// <summary>Whether there's room for that many more, now.</summary>
    internal bool LooseRoom(int more) => SkeletonRoom(skeletonsNow, looseComing + more);
    /// <summary>Some of ours taken away to make room: gone in a moment, and only counted again once they are.</summary>
    internal void LooseShed() => (skeletonsNow, skeletonsAt) = (SkeletonsFull, Environment.TickCount64 + 1000);

    /// <summary>(The game's tick) how many there are. Not to be told just now - logged out, nobody there: as many others as there were.</summary>
    private void CountSkeletons() {
        var now = Environment.TickCount64;
        if(now - skeletonsAt < (skeletonsNow > 1200 || looks.Tested() ? 0 : 500)) return;
        skeletonsAt = now;
        // (ours are known in any case, each has one: never fewer than those and a few people)
        var ours = 0;
        foreach(var one in loose.Values) { if(one.Now != null) ours++; if(one.Before != null) ours++; }
        (skeletonsNow, skeletonsOurs) = (Math.Max(ours + 60, SkeletonsListed() ?? skeletonsNow - skeletonsOurs + ours), ours);
    }

    /// <summary>Gone along the list they're in, from your own. Stopped a little past what fits. Null: yours isn't there.</summary>
    internal static unsafe int? SkeletonsListed() {
        if(Objects.LocalPlayer is not { } me || ObjectAt(me.Address) is var who && who == null) return null;
        var draw = who->DrawObject;
        if(draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase) return null;
        var mine = ((CharacterBase*)draw)->Skeleton;
        if(mine == null) return null;
        // (what's in it is told by its kind: anything else is the list's end)
        var kind = (nint)mine->VirtualTable; var n = 1; const int most = SkeletonPlaces + 64;
        var s = mine->LinkedListNext;
        for(; s != null && s != mine && (nint)s->VirtualTable == kind && n < most; s = s->LinkedListNext) n++;
        if(s == mine) return n;                                  // (once round: all of them)
        for(s = mine->LinkedListPrevious; s != null && s != mine && (nint)s->VirtualTable == kind && n < most; s = s->LinkedListPrevious) n++;
        return n;
    }

    /// <summary>As the game had it last (minus: not just now), to compare.</summary>
    internal static unsafe int SkeletonsSorted() { try { var n = Skeleton.SortedSkeletonCount(); return n == null ? -2 : *n; } catch(Exception) { return -3; } }

    /// <summary>Whether there's room for that many more, those still loading counted in.</summary>
    internal static bool SkeletonRoom(int there, int coming) => there + coming < SkeletonsFull;

    internal (int There, int Coming) LooseCount() {
        int weapons = 0, coming = 0;
        foreach(var one in loose.Values) { if(one.Now != null) weapons++; else coming++; }
        return (weapons, coming);
    }
}
