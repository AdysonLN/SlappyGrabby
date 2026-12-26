using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using SlappyProps;

namespace GrabbySlappy;

// (Dev) /slappy prop test (so many) (which): lots of props on the floor round you, to see what so many cost. Only here: pairs aren't told of them, and they don't
// count as any of the forty you may have. One you pick up is an ordinary one from then on. As many as the game takes: it stops adding by
// itself once a model's refused, or there are hardly any frames left. Some a frame, those of a kind one after the other.
public sealed partial class Plugin {
    private const int RpTestUsual = 100;
    internal const int RpTestMost = 10000, RpTestSlot = 1000;
    private readonly Queue<string> rpTestNext = new();
    private Vector3 rpTestAt; private float rpTestWide; private int rpTestN, rpTestHad, rpTestMany, rpTestOut, rpTestSlotNext; private double rpTestSlow;

    /// <summary>What counts as somebody's own: all but the ones for this.</summary>
    private int RpCountOf(nint who) { var n = 0; foreach(var i in rpItems.Values) if(i.P.Owner == who && !i.Going && !i.Test) n++; return n; }
    private int RpTests() { var n = 0; foreach(var i in rpItems.Values) if(i.Test) n++; return n; }

    internal void RpPropTest(string arg) {
        arg = arg.Trim();
        if(arg.Equals("clear", StringComparison.OrdinalIgnoreCase) || arg.Equals("off", StringComparison.OrdinalIgnoreCase) || arg == "0") {
            var gone = rpItems.Values.Where(i => i.Test).Select(i => i.P.Id).ToArray();
            rpTestNext.Clear();
            foreach(var id in gone) RpRemove(id);
            if(gone.Length > 0) rpTestSlotNext = rpTestSlotNext > RpTestMost / 2 ? 0 : rpTestSlotNext;
            Say($"[Slappy & Grabby] {gone.Length} test props gone.");
            return;
        }
        if(arg.Equals("plain", StringComparison.OrdinalIgnoreCase)) { Say("[Slappy & Grabby] stand-ins with one bone aren't in this version yet."); return; }   // (RpBaking.cs)
        // (a number, a name, both either way round)
        var many = RpTestUsual; var words = new List<string>();
        foreach(var word in arg.Split(' ', StringSplitOptions.RemoveEmptyEntries)) if(int.TryParse(word, out var number)) many = number; else words.Add(word);
        string[]? only = null; var called = string.Join(' ', words);
        if(called.Length > 0 && (only = RpTestNamed(called)).Length == 0) { Say($"[Slappy & Grabby] no prop called \"{called}\". Try /slappy prop test basketball 200"); return; }
        if(many <= 0) { Say("[Slappy & Grabby] /slappy prop test, /slappy prop test 300, /slappy prop test basketball 200, /slappy prop test clear"); return; }
        if(SelfActor() is not { } me || !Root(me.Address, out var at, out _, out _) || !propPack.RpReady()) { Say("[Slappy & Grabby] the props aren't loaded yet, try again in a moment."); return; }
        if(rpTestNext.Count > 0) { Say($"[Slappy & Grabby] {rpTestNext.Count} are still coming."); return; }
        var had = RpTests();
        many = Math.Min(many, RpTestMost - had);
        if(many <= 0) { Say($"[Slappy & Grabby] {had} test props are out already, that's the most. /slappy prop test clear"); return; }
        foreach(var type in RpTestPick(propPack.Rigs!, many, random, only)) rpTestNext.Enqueue(type);
        // (as much floor as they need; more of them: round the ones there are)
        (rpTestAt, rpTestN, rpTestHad, rpTestMany, rpTestOut) = (at, 0, had, rpTestNext.Count, 0);
        rpTestWide = RpTestWide(had + many); rpTestSlow = 0;
        Say($"[Slappy & Grabby] {many} {(only == null ? "props" : only.Length == 1 ? "of " + RpName(only[0]).ToLowerInvariant() : $"of {only.Length} kinds")} coming, {had + many} in all. Only you see them. /slappy prop test clear takes them away.");
    }

    /// <summary>So many, any that can stand on a floor: those of a kind together.</summary>
    private static List<string> RpTestPick(Dictionary<string, PropRig> rigs, int many, Random by, string[]? only = null) {
        var types = (only ?? RpGroups.SelectMany(g => g.Props.Select(p => p.Type)).Distinct()).Where(t => rigs.TryGetValue(t, out var rig) && rig.Kind is not ("rope" or "hose" or "hoop" or "dartboard")).ToArray();
        var all = new List<string>(many); if(types.Length == 0) return all;
        // (every kind about as often, whichever are left over by chance)
        while(all.Count < many) { by.Shuffle(types); all.AddRange(types.Take(many - all.Count)); }
        all.Sort(StringComparer.Ordinal);
        return all;
    }
    /// <summary>What's called that: one by its name, else all that have it in theirs - "beer", "ball" -, else a group's: "darts". More than one of them: as well.</summary>
    internal static string[] RpTestNamed(string name) {
        static string Bare(string s) => new(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        var all = RpGroups.SelectMany(g => g.Props).Where(p => p.Type is not ("rp_hoop" or "rp_dartboard")).DistinctBy(p => p.Type).ToArray();
        var full = Bare(name);
        foreach(var want in new[] { full, full.EndsWith("ies") ? full[..^3] + "y" : full, full.EndsWith("es") ? full[..^2] : full, full.EndsWith('s') ? full[..^1] : full }.Distinct()) {
            if(want.Length < 2) continue;
            if(all.Where(p => Bare(p.Type[3..]) == want || Bare(p.Name) == want).Select(p => p.Type).ToArray() is { Length: > 0 } own) return own;
        }
        if(RpGroups.Where(g => Bare(g.Title) == full || Bare(g.Tab.ToString()) == full).SelectMany(g => g.Props.Select(p => p.Type)).Distinct().Where(t => all.Any(p => p.Type == t)).ToArray() is { Length: > 0 } group) return group;
        foreach(var want in new[] { full, full.EndsWith('s') ? full[..^1] : full }.Distinct())
            if(want.Length >= 3 && all.Where(p => Bare(p.Type[3..]).Contains(want) || Bare(p.Name).Contains(want)).Select(p => p.Type).ToArray() is { Length: > 0 } some) return some;
        return Array.Empty<string>();
    }
    private static float RpTestWide(int many) => Math.Clamp(MathF.Sqrt(many) * .52f, 2.2f, 38);
    /// <summary>The n-th one's place, from the middle: evenly over the floor, a little out of line.</summary>
    private static Vector2 RpTestPlace(int n, int all, float wide, Random by) {
        var far = .9f + (wide - .9f) * MathF.Sqrt((n + .5f) / Math.Max(all, 1)); var a = n * 2.399963f;
        return new Vector2(MathF.Cos(a), MathF.Sin(a)) * far + new Vector2(by.NextSingle() - .5f, by.NextSingle() - .5f) * .16f;
    }

    /// <summary>(Every frame) the next few.</summary>
    private void UpdateRpTest() {
        // (people come in: room made for them, before the game's list is full)
        if(looseModels.SkeletonsNow > LooseModels.SkeletonsShed && rpTestN > 0) { var go = rpItems.Values.Where(i => i.Test).Take(looseModels.SkeletonsNow - LooseModels.SkeletonsFull).Select(i => i.P.Id).ToArray(); foreach(var id in go) RpRemove(id); if(go.Length > 0) { rpTestNext.Clear(); looseModels.LooseShed(); Say($"[Slappy & Grabby] {go.Length} test props taken away: the game needs the room."); } }
        if(rpTestNext.Count == 0) return;
        if(SelfActor() is not { } me || !config.Enabled) { rpTestNext.Clear(); return; }
        // (the game takes no more of them; or it's on its knees)
        rpTestSlow = Framework.UpdateDelta.TotalSeconds > .16 ? rpTestSlow + Framework.UpdateDelta.TotalSeconds : 0;
        if(!looseModels.LooseRoom(20)) { rpTestNext.Clear(); Say($"[Slappy & Grabby] stopped at {RpTests()} props. The game can animate {LooseModels.SkeletonPlaces} models at once, everyone's together, and crashes past that. {looseModels.SkeletonsNow} are in use."); return; }
        var refused = looseModels.LooseFailures > 0 || !propModels.Works && RpTests() > 40; if(refused || rpTestSlow > 2) { rpTestNext.Clear(); Say($"[Slappy & Grabby] stopped at {RpTests()} props: {(refused ? "the game takes no more models" : "under 6 FPS")}. /slappy prop test clear"); return; }
        for(int k = 0, most = Math.Clamp(rpTestMany / 300, 3, 16); k < most && rpTestNext.Count > 0; k++) {
            var type = rpTestNext.Dequeue();
            // (those of a kind aren't to lie side by side: here and there in turn)
            var n = rpTestN++; var place = RpTestPlace(rpTestHad + (int)(n * 7919L % rpTestMany), rpTestHad + rpTestMany, rpTestWide, random);
            if(RpTestFloor(rpTestAt, place) is not { } spot) { rpTestOut++; continue; }
            if(RpEquip(me.Address, -1, type, rpPlainTry ? .5f + .25f * random.Next(3) : .45f + .55f * random.NextSingle(), out var why, true) is not { } item) { Say($"[Slappy & Grabby] prop test stopped: {why}"); rpTestNext.Clear(); return; }
            rpScene!.Put(item.P.Id, spot, random.NextSingle() * MathF.Tau);
            RpShape(item.P);                                     // (what it's like to fall: worked out now, not all of them at the first throw)
        }
        if(rpTestNext.Count == 0) Say($"[Slappy & Grabby] {RpTests()} test props on the floor{(rpTestOut > 0 ? $", {rpTestOut} had no floor to stand on" : string.Empty)}.");
    }
    /// <summary>(Before the scene goes on) which of them lie there as they have for a while: nothing's worked out for those.</summary>
    private void RpWhichStill() {
        foreach(var item in rpItems.Values) {
            if(!item.Test) { if(item.P.Still) item.P.Still = false; RpCalms(item); continue; }
            var p = item.P;
            item.Calm = p.Placed && !p.Busy && !p.Making && !p.Lit && p.Fly == null && p.Pack == null && !item.Going && !item.Spilling && item.Shown && item.Over >= 1 && item.There >= 1 && item.DrawnAt == p.Grip.At && item.DrawnTurn == p.Grip.Turn ? Math.Min(item.Calm + 1, 1000) : 0;
            p.Still = item.Calm > 45;
        }
    }
    /// <summary>As it was put, once: to know it again.</summary>
    private unsafe void RpStillFrom(RpItem item, nint model) {
        item.CalmModel = 0;
        if(item.Calm < 20 || item.Bones.Length < 1) return;
        var pose = ModelPose(model, out var skeleton); if(pose == null || skeleton == null || pose->ModelInSync == 0) return;
        if(item.CalmBones.Length != item.Bones.Length) item.CalmBones = new FFXIVClientStructs.Havok.Common.Base.Math.QsTransform.hkQsTransformf[item.Bones.Length];
        for(var i = 0; i < item.Bones.Length; i++) { var at = item.Bones[i]; if(at < 0 || at >= pose->ModelPose.Length) return; item.CalmBones[i] = pose->ModelPose.Data[at]; }
        (item.CalmModel, item.CalmAt) = (model, skeleton->Transform.Position);
    }
    /// <summary>Put there again just as it was, nothing worked out for it: the game sets its bones back every frame (seen: none was ever left as it was).
    /// False: it's not as it was - another model, another place.</summary>
    private unsafe bool RpStillThere(RpItem item) {
        if(item.CalmModel == 0) return false;
        var model = propModels.ModelOf((nint)item.P.Owner, item.Slot); if(model != item.CalmModel || looseModels.RpModelBefore((nint)item.P.Owner, item.Slot) != 0) return false;
        var pose = ModelPose(model, out var skeleton); if(pose == null || skeleton == null || Skeletons.Of(pose) != item.Rig) return false;
        if((Vector3)skeleton->Transform.Position != item.CalmAt || !ModelShown(model) || item.CalmBones.Length != item.Bones.Length || item.Bones.Length == 0) return false;
        // (the first the way it's always done: the pose is up to date after that, and the rest go straight in)
        var first = BoneAt(pose, item.Bones[0], hkaPose.PropagateOrNot.DontPropagate); if(first == null || pose->ModelInSync == 0) return false;
        *first = item.CalmBones[0]; var into = pose->ModelPose.Data; var count = pose->ModelPose.Length;
        for(var i = 1; i < item.Bones.Length; i++) { var at = item.Bones[i]; if(at < count) into[at] = item.CalmBones[i]; }
        LooseModels.LoosePosed(model); rpStillNow++;
        return true;
    }
    private int rpStillNow, rpStillWas;                          // (left alone, this frame, the last one)

    /// <summary>The floor there - nearer by, if a wall's between. Null: none.</summary>
    private static Vector3? RpTestFloor(Vector3 from, Vector2 place) {
        for(var tries = 0; tries < 5; tries++, place *= .62f) {
            var way = new Vector3(place.X, 0, place.Y); var far = way.Length(); if(far < .3f) return null;
            var chest = from + Vector3.UnitY * 1.1f;
            if(RpHits(chest, way / far, far + .15f) != null) continue;
            if(RpHits(chest + way, -Vector3.UnitY, 4 + far * .25f) is { } floor && floor.Normal.Y > .85f) return floor.At;
        }
        return null;
    }
    private int RpTestFree() {
        // (one after the other; round again: the first that's free)
        if(rpTestSlotNext < RpTestMost + RpMost) return RpTestSlot + rpTestSlotNext++;
        var used = new HashSet<nint>(); foreach(var i in rpItems.Values) used.Add(i.Slot);
        for(var k = 0; k < RpTestMost + RpMost; k++) if(!used.Contains(RpTestSlot + k)) return RpTestSlot + k;
        return 0;
    }

    /// <summary>(Dev) /slappy prop dev: what they're drawn with now. old: the other way, or back.</summary>
    private void LooseCommand(string arg) {
        if(!IsDev()) return;
        if(arg.Equals("old", StringComparison.OrdinalIgnoreCase)) { config.RpLoose = !config.RpLoose; Save(); Chat.Print($"[Slappy & Grabby] props, toys, leashes, liquids as {(config.RpLoose ? "weapon models" : "stand-in characters")}"); return; }
        propModels.Tell(rpItems.Count, leashActors.Count);
    }
}
