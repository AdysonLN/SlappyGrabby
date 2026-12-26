using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using SlappyProps;

namespace GrabbySlappy;

// What's only standing there needs no bones: after a few seconds of nothing it's drawn with a plain model of itself, as it is just then
// (PropBaker.cs) - on one bone, in as few pieces as it has materials - and put where it is once. A hand, a kick, a drop more in it: its own
// model again, and the plain one stays till that's there, in the hand too.
public sealed partial class Plugin {
    private const double RpBakeAfter = 3, RpBakeEvery = .12, RpBakeKept = 60;   // (seconds: nothing changed for so long; one new a moment; not wanted for so long: gone)
    private const int RpBakesMost = 160;                         // (different ones at once)
    // (off: in game they were not to be seen at all, 2026-12-26 - a dart board gone four seconds after it was put down. Not to be turned on before
    // LooseModels.cs tells of these too: a model come (into rpBakedModels), gone (out of it), one that failed (RpBakeFails))
    private static readonly bool rpPlainTry = false;

    private sealed class RpBake { public string Look = string.Empty, File = string.Empty; public Task<PropBaker.Made>? Work; public PropBaker.Made Made; public bool Ready, Bad; public double UsedAt; }
    private sealed class RpStands { public Vector3 At; public Quaternion Turn; public uint How; public double Since; public float Fill; public string Look = string.Empty, Of = string.Empty; }   // (Of: what it looked like then)
    private sealed class RpPlain { public int Bone = -1, Seen; public Part Rest; public Vector3 At; public Quaternion Turn; public float Size; }   // (a model of one of those: where it's been put)
    private readonly Dictionary<string, RpBake> rpBakes = new();
    private readonly Dictionary<long, RpStands> rpStands = new();
    private readonly ConcurrentDictionary<string, string> rpBakeFiles = new();   // (a look's plain model: asked for off the game's thread too)
    private static readonly ConcurrentDictionary<nint, RpPlain> rpBakedModels = new();   // (the models there are of those)
    private static volatile bool rpPlainMoves;                   // (the game's touched the one bone they have after all: seen to every frame)
    private int rpBakeSwitched, rpPlainNow, rpPlainWas;          // (...; how many of them this frame, the last one)
    private double rpBakedAt = -99, rpBakeTidied; private int rpBakeFails; private volatile bool rpBakeFewBones = true, rpBakeOff;

    internal static bool RpIsBake(string look) => SkinPart(look).IndexOf("_b", StringComparison.Ordinal) > 0;
    /// <summary>The look it was made of.</summary>
    internal static string RpBakeOf(string look) {
        var skin = SkinPart(look);
        var cut = skin.IndexOf("_b", StringComparison.Ordinal);
        return cut <= 0 ? look : look.Replace("/" + skin, "/" + skin[..cut]);
    }
    private static string RpBakeLook(string look, uint how) { var skin = SkinPart(look); return look.Replace("/" + skin, $"/{skin}_b{how:x8}"); }

    /// <summary>What a prop's drawn with just now: a plain model of itself, if it's been standing long enough and that's ready.</summary>
    private string RpLookNow(RpItem item) {
        if(!rpStands.TryGetValue(item.P.Id, out var s) || s.Look.Length == 0 || s.Of != item.Look || s.Fill != item.P.Fill || !rpBakes.TryGetValue(s.Look, out var bake) || !bake.Ready || bake.Bad || !propModels.Works || looseModels.LooseFailed(s.Look)) return item.Look;
        bake.UsedAt = clock.Elapsed.TotalSeconds;
        return s.Look;
    }

    /// <summary>Only standing there: nobody's at it, nothing about it moves by itself.</summary>
    private bool RpOnlyStands(RpItem item) {
        var p = item.P;
        return p is { Placed: true, Busy: false, Making: false, Wants: null, On: null, Pack: null, Lit: false, Clearing: false } && p.Glow <= .01f && p.Haze <= .01f && p.Rig.Kind is not ("rope" or "hose" or "hookah" or "vapor" or "flash") &&
            item is { Going: false, Near: true, Shown: true, Spilling: false, Lent: false, WasIn: false } && item.Over >= 1 && item.There >= .999f && item.PutBy < 0 && (p.Rig.Kind != "drink" || p.Rig.Can || item.Stands is 0 or 1) &&
            rpSliding != p.Id && !rpAimedAt.Contains(p.Id);
    }

    /// <summary>(The UI, every frame) who's been standing for long enough.</summary>
    private void RpBakeStep() {
        RpBakeDone();
        if(!rpPlainTry || rpBakeOff || !propModels.Loose || props.Count == 0) { if(rpStands.Count > 0) rpStands.Clear(); return; }
        var now = clock.Elapsed.TotalSeconds;
        foreach(var item in props.All) {
            var p = item.P;
            if(!rpStands.TryGetValue(p.Id, out var s)) { if(!p.Placed) continue; rpStands[p.Id] = s = new RpStands { Since = now }; }
            if(!RpOnlyStands(item)) { s.Look = string.Empty; s.Since = now; continue; }
            // (being filled, or somebody else's sip of it)
            if(s.Fill != p.Fill) { (s.Fill, s.Look, s.Since) = (p.Fill, string.Empty, now - RpBakeAfter + 1); continue; }
            if(s.At != p.Grip.At || s.Turn != p.Grip.Turn) { (s.At, s.Turn, s.Look, s.Since) = (p.Grip.At, p.Grip.Turn, string.Empty, now); continue; }
            // (a few times a second is often enough to see whether anything of it has changed)
            if(s.Look.Length > 0 && s.Of == item.Look && (renderFrame + p.Id) % 16 != 0 || now - s.Since < RpBakeAfter) continue;
            var parts = p.Rig.Kind == "drink" && !p.Rig.Can || p.Rig.Many != 0 ? item.DrinkParts : p.Parts;
            if(parts == null) { s.Since = now; continue; }
            var how = RpHowNow(parts);
            var look = RpBakeLook(item.Look, how);
            if(look == s.Look) continue;
            // (still settling: an ice cube, a drop)
            if(how != s.How) { (s.How, s.Look, s.Since) = (how, string.Empty, now - RpBakeAfter + .5); continue; }
            // (a whole table of them the same moment: one after the other)
            if(renderFrame - rpBakeSwitched is >= 0 and < 6) continue;
            if(rpBakes.TryGetValue(look, out var there)) { if(!there.Bad) (s.Look, s.Of, rpBakeSwitched) = (look, item.Look, renderFrame); continue; }
            if(now - rpBakedAt < RpBakeEvery || rpBakes.Count >= RpBakesMost) continue;
            rpBakedAt = now;
            rpBakes[look] = RpBakeNew(look, p, parts, now);
            (s.Look, s.Of, rpBakeSwitched) = (look, item.Look, renderFrame);
        }
    }

    /// <summary>(The UI, every frame) those that are made now, and those nobody needs any more.</summary>
    private void RpBakeDone() {
        if(rpBakes.Count == 0) return;
        var now = clock.Elapsed.TotalSeconds;
        foreach(var bake in rpBakes.Values) if(bake.Work is { IsCompleted: true } work) {
            bake.Work = null;
            if(work.IsCompletedSuccessfully) { bake.Made = work.Result; bake.Ready = true; rpBakeFiles[bake.Look] = bake.File; }
            else { bake.Bad = true; if(LoggingOn) Log.Trace("props", $"{bake.Look} couldn't be made plain: {work.Exception?.InnerException?.Message}"); }
        }
        if(now - rpBakeTidied > 5) { rpBakeTidied = now; RpBakeTidy(now); }
    }

    /// <summary>How its bones are, in one number: to a fifth of a millimetre, a third of a degree.</summary>
    private static uint RpHowNow(Part[] parts) {
        var sum = 2166136261u;
        void Add(float v, float by) => sum = (sum ^ (uint)(int)MathF.Round(v * by)) * 16777619u;
        foreach(ref readonly var q in parts.AsSpan()) {
            Add(q.Scale.X, 200); if(MathF.Abs(q.Scale.X) + MathF.Abs(q.Scale.Y) + MathF.Abs(q.Scale.Z) < 4e-3f) continue;
            Add(q.Offset.X, 5000); Add(q.Offset.Y, 5000); Add(q.Offset.Z, 5000); Add(q.Scale.Y, 200); Add(q.Scale.Z, 200);
            var t = q.Turn.W < 0 ? -1f : 1f; Add(q.Turn.X * t, 340); Add(q.Turn.Y * t, 340); Add(q.Turn.Z * t, 340);
        }
        return sum;
    }

    private RpBake RpBakeNew(string look, Prop p, Part[] parts, double now) {
        var from = Path.Combine(propPack.Folder, "assets", p.Type, $"m8146b0001_{p.Type}.mdl");
        var to = Path.Combine(propPack.Looks, $"plain_{p.Type}_{SkinPart(look)}_{System.Threading.Interlocked.Increment(ref rpBakeNumber)}.mdl");
        var (as_, many, anchor) = ((Part[])parts.Clone(), p.Rig.Kind == "drink" || p.Rig.Many != 0, p.Rig.Anchor);
        return new RpBake { Look = look, File = to, UsedAt = now, Work = Background.Run("a prop's plain model", _ => {
            var made = PropBaker.Bake(File.ReadAllBytes(from), as_, many, anchor);
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            WrittenFiles.Put(to, made.File);
            return made with { File = Array.Empty<byte>() };
        }) };
    }
    private static int rpBakeNumber;

    /// <summary>What nobody's wanted for a while: its file away.</summary>
    private void RpBakeTidy(double now) {
        List<long>? left = null;
        foreach(var id in rpStands.Keys) if(!props.Has(id)) (left ??= new()).Add(id);
        if(left != null) foreach(var id in left) rpStands.Remove(id);
        List<string>? gone = null;
        foreach(var (look, bake) in rpBakes) if(bake.Work == null && now - bake.UsedAt > RpBakeKept && !rpStands.Values.Any(s => s.Look == look)) (gone ??= new()).Add(look);
        if(gone != null) foreach(var look in gone) RpBakeForget(look);
    }
    private void RpBakeForget(string look) {
        // (no weapon has it any more either: another of that look would find no file)
        looseModels.LooseStale(look);
        rpBakeFiles.TryRemove(look, out _);
        if(!rpBakes.Remove(look, out var bake) || bake.File.Length == 0) return;
        var file = bake.File;
        Background.Run("a prop's plain model away", _ => { try { File.Delete(file); } catch(Exception) { } });
    }

    /// <summary>(Off the game's thread) a plain model's files: the look's it was made of, with itself for the model - and few bones.</summary>
    private Dictionary<string, string>? RpBakePaths(string look) {
        if(!rpBakeFiles.TryGetValue(look, out var file) || propPack.Paths(RpBakeOf(look)) is not { } paths) return null;
        paths[LeashModelPath] = file;
        paths[LeashSkeletonPath] = rpBakeFewBones ? WriteOneBone() : standInLooks.BasePaths[LeashSkeletonPath];
        return paths;
    }
    private string WriteOneBone() {
        try { return standInLooks.LeashResource("skl_m8146b0001_one.sklb"); } catch(FileNotFoundException) { rpBakeFewBones = false; return standInLooks.BasePaths[LeashSkeletonPath]; }
    }

    /// <summary>One didn't come out: its own model stays. Twice the skeleton's fault: the usual one. Too often: none of this any more.</summary>
    private void RpBakeFails(string look, string why) {
        if(rpBakes.TryGetValue(look, out var bake)) bake.Bad = true;
        looseModels.LooseStale(look);
        rpBakeFails++;
        if(rpBakeFewBones && rpBakeFails == 2) { rpBakeFewBones = false; foreach(var b in rpBakes.Values.ToArray()) if(b.Bad) RpBakeForget(b.Look); }
        else if(rpBakeFails >= 6) rpBakeOff = true;
        if(LoggingOn) Log.Trace("props", $"{look} as a plain model: {why}{(rpBakeOff ? " - none of these any more" : string.Empty)}");
    }

    // ---------------------------------------------------------------- the bone update

    private void RpPlainBegin() => (rpPlainWas, rpPlainNow) = (rpPlainNow, 0);

    /// <summary>A plain one goes there as a whole - in a hand too, till its own model's there. False: it's none of those.</summary>
    internal static unsafe bool RpPutPlain(Posable by, hkaPose* pose, Skeleton* skeleton, Vector3 grip, Quaternion turn, float size) {
        if(!rpBakedModels.TryGetValue(by.Model, out var plain)) return false;
        RpPlacePlain(plain, by, pose, skeleton, grip, turn, size);
        return true;
    }

    /// <summary>Put where it is: the model itself. (Its bone looked at for its first second.)</summary>
    private static unsafe void RpPlacePlain(RpPlain plain, Posable by, hkaPose* pose, Skeleton* skeleton, Vector3 grip, Quaternion turn, float size) {
        by.Posed();
        if(plain.Bone < 0) {
            plain.Bone = LeashBone(pose, "j_leash_00");
            if(plain.Bone < 0) return;
            var rest = RestTransform(pose, plain.Bone);
            plain.Rest = new Part(rest.At, rest.Turn, rest.Scale);
        }
        if(rpPlainMoves || plain.Seen < 60) { plain.Seen++; RpPlainBone(plain, pose); }
        if(plain.At == grip && plain.Turn == turn && plain.Size == size) return;
        (plain.At, plain.Turn, plain.Size) = (grip, turn, size);
        var draw = (DrawObject*)by.Model;
        (draw->Object.Position, draw->Object.Rotation, draw->Object.Scale) = (grip, turn, new Vector3(size));
        draw->Object.IsTransformChanged = true;
        (skeleton->Transform.Position, skeleton->Transform.Rotation, skeleton->Transform.Scale) = (grip, turn, new Vector3(size));
    }

    /// <summary>Its one bone at rest: the game puts every loose model's bones back there each frame, which is just where this one's to be. Were it
    /// ever anywhere else, it's put there by us from then on.</summary>
    private static unsafe void RpPlainBone(RpPlain plain, hkaPose* pose) {
        var bone = BoneAt(pose, plain.Bone, hkaPose.PropagateOrNot.DontPropagate);
        if(bone == null) return;
        var (at, by, big) = (plain.Rest.Offset, plain.Rest.Turn, plain.Rest.Scale);
        if(MathF.Abs(bone->Translation.X - at.X) + MathF.Abs(bone->Translation.Y - at.Y) + MathF.Abs(bone->Translation.Z - at.Z) + MathF.Abs(bone->Scale.X - big.X) +
           (1 - MathF.Abs(bone->Rotation.X * by.X + bone->Rotation.Y * by.Y + bone->Rotation.Z * by.Z + bone->Rotation.W * by.W)) * 10 <= .0005f) return;
        if(plain.Seen > 2) rpPlainMoves = true;
        (bone->Translation.X, bone->Translation.Y, bone->Translation.Z) = (at.X, at.Y, at.Z);
        (bone->Rotation.X, bone->Rotation.Y, bone->Rotation.Z, bone->Rotation.W) = (by.X, by.Y, by.Z, by.W);
        (bone->Scale.X, bone->Scale.Y, bone->Scale.Z) = (big.X, big.Y, big.Z);
    }

    /// <summary>Standing there with its plain model on, nothing on its way: nothing to do for it at all.</summary>
    private unsafe bool RpStandsBaked(RpItem item) {
        var p = item.P;
        // (gone through as ever now and then all the same: how it is is worked out there)
        if((renderFrame + p.Id) % 32 == 0 || !item.Shown || !p.Placed || p.Busy || p.Grip.At != item.DrawnAt || p.Grip.Turn != item.DrawnTurn || !rpStands.TryGetValue(p.Id, out var s) || s.Look.Length == 0) return false;
        var model = looseModels.LooseSettled((nint)p.Owner, item.Slot, s.Look);
        if(model == 0 || !rpBakedModels.TryGetValue(model, out var plain) || plain.Seen < 60) return false;
        if(rpPlainMoves) { var pose = ModelPose(model, out _); if(pose == null) return false; RpPlainBone(plain, pose); }
        LooseModels.LoosePosed(model); rpPlainNow++;
        (item.At, item.Turn) = (p.Grip.At, p.Grip.Turn);
        return true;
    }
}
