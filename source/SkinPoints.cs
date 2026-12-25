using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using GameCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

namespace GrabbySlappy;

// The skin around the grabbable parts, read from every model the character wears (body, legs, body mods...): the
// vertices that mostly follow a butt / breast / penis bone, kept in that bone's rest pose and moved with it every
// frame. Step one of snapping hands to the body: drawn as dots, so we can see whether they sit on the real skin.
public sealed partial class Plugin {
    private sealed class SkinVertex {
        public Vector3 Rest;          // rest pose position (model space)
        public Vector3 RestNormal;    // the surface's facing there (out of the skin)
        public int[] Bones = null!;   // into SkinCloud.BoneNames
        public float[] Weights = null!;
        public ZoneKind Kind;
        public float T = float.NaN;   // penis: how far along the shaft (0 = base, 1 = last joint; past it: the tip)
        public int Chain = -1;        // penis: which chain (erect / flaccid)
        public string PartBone = string.Empty;   // the part bone it follows most (its side: _l / _r)
        public int Index;                        // its place in its cloud's list
        public TouchArea Area;                   // skin a hand rests on: which of the touch zones it's in (None: not one)
        public int MainBone = -1;                // the patch of skin it's in (into SkinCloud.Patches) - set with them
        public bool TwoSided;                    // another point right on it faces the other way (a hair card's back): its own normal can't tell its outside
        public bool Lined;                       // (belly, thighs, butt, breasts) ...the same, or close behind it: something worn, modelled with its inside
        public bool OwnSkin;                     // the body's or face's own skin (its skin material) - not something worn over it
        public bool ArmEnd;                      // the forearm by the wrist, and the hand: there for a hand put on that arm and for the mouse on yourself - for nothing else
        public int Model;                        // which piece it's from - one mesh of one model file (worn: the same piece again, or not)
    }

    /// <summary>The zones a hand just rests on (the skin's other parts can't be grabbed at all).</summary>
    internal enum TouchArea : byte { None, Hair, Throat, Feet, Hips, Back, Legs }

    /// <summary>Which touch zone a skin point is in: by the bone it mostly follows and which way it faces (rest pose:
    /// +Z forward, +X the character's left). Hair: on the head. Throat: the neck, not its back. Feet: the feet and toes.
    /// Hips: the pelvis's sides. Back: the spine's skin facing behind (the waist's back up to between the shoulders).</summary>
    private static TouchArea AreaOf(string bone, Vector3 facing, bool hair) {
        if(hair) return TouchArea.Hair;
        if(bone == "j_kubi" || bone.StartsWith("j_kubi", StringComparison.Ordinal)) return facing.Z > -0.25f ? TouchArea.Throat : TouchArea.None;
        if(bone.StartsWith("j_asi_d", StringComparison.Ordinal) || bone.StartsWith("j_asi_e", StringComparison.Ordinal)) return TouchArea.Feet;
        // (the knees and the lower legs: reached by crouching or kneeling to them - KissLegs.cs)
        if(bone.StartsWith("j_asi_b", StringComparison.Ordinal) || bone.StartsWith("j_asi_c", StringComparison.Ordinal)) return TouchArea.Legs;
        if(bone == "j_kosi" && MathF.Abs(facing.X) > 0.35f) return TouchArea.Hips;
        if(bone.StartsWith("j_sebo", StringComparison.Ordinal) && facing.Z < -0.3f) return TouchArea.Back;
        return TouchArea.None;
    }

    /// <summary>A point of the character's own hand skin: blended over the bones it's weighted to (at a knuckle it
    /// bends with both), each bone's share kept in that bone's own space (rest pose).</summary>
    private sealed class HandPoint {
        public string Top = string.Empty;          // the bone it follows most (which finger / the palm)
        public string[] Bones = Array.Empty<string>();
        public Vector3[] Locals = Array.Empty<Vector3>();
        public float[] Weights = Array.Empty<float>();
        public Vector3 Rest;                       // rest pose position (model space)
        // (where its bones are in the skeleton it was last asked about - looked up by name once, not every time)
        private Dictionary<string, int>? knownIn;
        private int[] slots = Array.Empty<int>();
        private int topSlot;
        public ReadOnlySpan<int> Slots(Dictionary<string, int> names, out int top) {
            if(!ReferenceEquals(knownIn, names)) {
                if(slots.Length != Bones.Length) slots = new int[Bones.Length];
                for(var k = 0; k < slots.Length; k++) slots[k] = names.TryGetValue(Bones[k], out var at) ? at : -1;
                topSlot = names.TryGetValue(Top, out var topAt) ? topAt : -1;
                knownIn = names;
            }
            top = topSlot;
            return slots;
        }
    }

    private sealed class SkinCloud {
        public readonly DroolSurface Lip = new(), Tongue = new();
        public readonly List<string> BoneNames = new();
        public Dictionary<string, int>? Slots;                // (which each is in there: ShotHits.cs, made once)
        public readonly Dictionary<string, (Vector3 At, Quaternion Turn, Vector3 Scale)> Rest = new();   // every skeleton bone
        public readonly List<SkinVertex> Vertices = new();
        public readonly int Read = System.Threading.Interlocked.Increment(ref skinReads);   // (which reading this is - a new one, a new outfit)
        // (where anything worn sits on the body at rest - every worn mesh's points, before the skin's thinned out, by
        // centimetre cube: which pieces (SkinVertex.Model) are there - a top over the skin, even one the thinning left out
        // of Vertices)
        public readonly Dictionary<long, int[]> Worn = new();
        // (Vertices by RestGridSize cube at rest - made with them, so a look round a spot is a few cubes' points)
        public Dictionary<long, List<int>>? RestGrid;
        public SkinFlat? Row;     // (Vertices in a row, for the reads that go through thousands of them: SkinTrack.cs)
        public SkinMesh? Mesh;   // your own: its drawn triangles too, for your own hand to lie on (SkinMesh.cs)
        public readonly Dictionary<string, (uint Attributes, uint Shapes)> Masks = new();   // (each model's shapes / attributes on, as read)
        // the skin in small patches, each following one bone: where its middle is against that bone (the bone's own
        // space, rest pose) and how far from it its furthest point is - to tell which of the skin is near the mouse
        // without working every point of it out
        public (int Bone, Vector3 Local, float Radius)[]? Patches;
        public PickState? PickScratch;   // (the mouse's look over this skin: its lists, kept from frame to frame)
        public int[][] PatchPoints = Array.Empty<int[]>();   // (each patch's skin points: into Vertices)
        public int[] LoosePoints = Array.Empty<int>();       // (the points in no patch: always looked at)
        // (each patch's skin a hand can rest on: the box it's in at rest, and every bone that moves any of it)
        public (Vector3 Middle, Vector3 Half, int[] Bones)[] PatchBoxes = Array.Empty<(Vector3, Vector3, int[])>();
        public int[][] BonePatches = Array.Empty<int[]>();   // (per bone: its patches - none: empty)
        public (Vector3 Local, float Radius)[] BoneBalls = Array.Empty<(Vector3, float)>();   // (per bone: a ball all its patches' skin is in, the bone's own space)
        public readonly Dictionary<string, string> Parents = new();   // bone -> its parent (for the race reshaping)
        public ushort Race;                                             // the skeleton's race code (1801 = Viera woman...)
        public string RaceFrom = string.Empty;
        // the character's own hands: each hand / finger skin point in its bone's own space (rest pose), by side
        public readonly List<HandPoint>[] Hand = { new(), new() };
        public readonly GhostHandMesh[][] GhostHand = { Array.Empty<GhostHandMesh>(), Array.Empty<GhostHandMesh>() };
        public readonly GhostHandMesh[][] GhostElbow = { Array.Empty<GhostHandMesh>(), Array.Empty<GhostHandMesh>() };   // (ElbowHandle.cs)
        public readonly GhostHandMesh[][] GhostFoot = { Array.Empty<GhostHandMesh>(), Array.Empty<GhostHandMesh>() }, GhostKnee = { Array.Empty<GhostHandMesh>(), Array.Empty<GhostHandMesh>() };   // (LegHandle.cs)
        public bool IncludeGhostHand;
        public string Note = string.Empty;
        public volatile bool Done;
        public volatile bool First;               // (waiting: read before the others - SkinQueue.cs)
        public bool EveShaft;                     // (Eve's erect penis is worn - PenisSoftEve.cs)
        public bool BulgeBone;                    // (its belly can bulge by its own bone - BellyBone.cs)
        public bool HasTail;                      // (some of it follows the tail's bones - a tail drawn: set as it's read)
        public ShaftFit? Fit;                     // (Eve's: the parts under her shaft, its thickness - PenisSoftEve.cs)
        public TailFit? TailFit;                  // (its tail's middle and thickness along its bones - made when first held: TailFit.cs)
        public string Signature = string.Empty;   // race + model files it was read from (changes: read again)
        public long CheckedAt;                    // when that was last compared (ms)
        public float[] ChainLength = Array.Empty<float>();   // penis chains' rest lengths
        public bool[]? GenitalBone;               // (per bone: a penis's - erect or flaccid - or a testicle's: cum slides off them)
        public readonly float[] PalmDepth = { -1, -1 };
        // bone update: each skin bone's rest-to-now transform, cached for the frame
        public int[] FrameStamp = Array.Empty<int>();
        public int ClimaxPosedFrame = -1;
        public Matrix4x4[] FrameMats = Array.Empty<Matrix4x4>(), RestUndo = Array.Empty<Matrix4x4>();
        public bool[] FrameOk = Array.Empty<bool>();
        public int[]? TorsoBones, TorsoBonesHalf;   // (the bones its torso's points hang off - all / every other one's - each once)
    }

    private readonly ConcurrentDictionary<nint, SkinCloud> skins = new();
    private static int skinReads;   // (every reading of anyone's skin, counted - SkinCloud.Read)
    private RaceDeformer? raceDeformer;
    internal bool ShowSkin;
    internal string SkinNote = string.Empty;
    private const int MaxPointsPerPart = 1500;
    private static readonly HashSet<string> TorsoBones = new() {
        "j_kosi", "j_sebo_a", "j_sebo_b", "j_sebo_c", "j_asi_a_l", "j_asi_a_r", "iv_fukubu_phys",
    };

    // the bone a skin point goes with: its part's, or on the torso (none there) the torso bone it follows most. -1: none
    private static unsafe int SkinBoneOf(Body body, hkaPose* pose, SkinCloud cloud, SkinVertex v) {
        if(v.PartBone.Length > 0) return BoneIndex(body, pose, v.PartBone);
        var (bone, most) = (-1, 0f);
        for(var k = 0; k < v.Bones.Length; k++) {
            if(v.Weights[k] <= most || !TorsoBones.Contains(cloud.BoneNames[v.Bones[k]])) continue;
            var index = BoneIndex(body, pose, cloud.BoneNames[v.Bones[k]]);
            if(index >= 0) (bone, most) = (index, v.Weights[k]);
        }
        return bone;
    }

    /// <summary>A bone whose skin a hand can rest on (the body's - not the face, hair, ears, tail or hands).</summary>
    private static bool TouchBone(string bone) {
        if(TorsoBones.Contains(bone)) return true;
        foreach(var no in NotTouch) if(bone.StartsWith(no, StringComparison.Ordinal)) return false;
        return bone.StartsWith("j_", StringComparison.Ordinal) || bone.StartsWith("iv_", StringComparison.Ordinal);
    }

    // the hands (they're the ones touching), the tail and weapons; the head is touchable (face, ears, hair)
    private static readonly string[] NotTouch = {
        "j_sippo", "j_te_", "j_oya", "j_hito", "j_naka", "j_kusu", "j_ko_",
        "iv_hito", "iv_naka", "iv_kusu", "iv_ko_", "iv_oya", "j_buki", "j_kosi_sippo",
    };

    /// <summary>A bone of the head: the face, jaw, ears, hair.</summary>
    private static bool HeadBone(string bone) =>
        bone.StartsWith("j_kao", StringComparison.Ordinal) || bone.StartsWith("j_f_", StringComparison.Ordinal) ||
        bone.StartsWith("j_ago", StringComparison.Ordinal) || bone.StartsWith("j_mimi", StringComparison.Ordinal) ||
        bone.StartsWith("j_zera", StringComparison.Ordinal) || bone.StartsWith("j_kami", StringComparison.Ordinal) ||
        bone.StartsWith("j_ex_h", StringComparison.Ordinal) || bone.StartsWith("j_ex_top", StringComparison.Ordinal);

    /// <summary>A bone of the inside of the mouth: the gums, the tongue.</summary>
    private static bool MouthInside(string bone) =>
        bone.StartsWith("j_f_haguki", StringComparison.Ordinal) || bone.StartsWith("j_f_bero", StringComparison.Ordinal);

    private static bool HiddenBody(string gamePath) =>
        System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(gamePath), @"^c\d{4}b0003", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>The eyes, lashes / brows, the inside of the mouth (the face model's other materials): not skin.</summary>
    private static bool IsEyesOrMouth(string material) {
        var name = System.IO.Path.GetFileName(material).ToLowerInvariant();
        return name.Contains("_iri") || name.Contains("_etc") || name.Contains("eye") || name.Contains("teeth") || name.Contains("tongue");
    }

    private const long SkinKeptMs = 120_000;       // (nobody's asked for it this long: every hold, every look of the mouse asks...)
    private const float SkinKeptWithin = 15f;      // (...and they're gone, or further from the camera than this)
    private long skinsTidiedAt;

    /// <summary>Skins let go of, of those who've gone or are far off: some MB each. Wanted again, they're read again.</summary>
    private void TidySkins() {
        var now = Environment.TickCount64;
        if(now - skinsTidiedAt is >= 0 and < 5000) return;
        skinsTidiedAt = now;
        foreach(var (who, cloud) in skins) {
            if(!cloud.Done || now - cloud.CheckedAt < SkinKeptMs || ObjectAlive(who) && !FarAway(who, SkinKeptWithin)) continue;
            if(!skins.TryRemove(new KeyValuePair<nint, SkinCloud>(who, cloud))) continue;
            // (and what was made from it: they'd keep it)
            skinUpgrades.Remove(who);
            armTubeRest.Remove(who);
            dpsTips.Remove(who);
            toyNippleRest.Remove(who);
            ringSkins.Remove(who);
            hairSets.TryRemove(who, out _);
            collideSkins.Remove(cloud);
            if(handBodies.TryGetValue(who, out var hands)) hands.SkinPlaces = null;
            if(bodies.TryGetValue(who, out var body)) body.SkinPlaces = null;
        }
        // (an arm as it was last drawn holds on to its hold, and that to the skin it's on: no use after 3 frames - ComeFromLast)
        foreach(var (arm, drawn) in drawnArms) if(renderFrame - drawn.Frame > 3) drawnArms.Remove(arm);
    }

    internal void ForgetSkins() { DropWaitingSkins(); gamePathsKnown.Clear(); skins.Clear(); skinUpgrades.Clear(); tailKnown.Clear(); SkinNote = string.Empty; }

    /// <summary>The bones whose skin we want: the butt, breast and penis parts and what they carry.</summary>
    private static Dictionary<string, ZoneKind> SkinBones() {
        var bones = new Dictionary<string, ZoneKind>();
        foreach(var zone in AllZoneVariants()) {
            // (the thighs: the butt's crease, where a hand cupping it from below lands)
            if(zone.Kind is not (ZoneKind.Butt or ZoneKind.Breasts or ZoneKind.Penis or ZoneKind.Balls or ZoneKind.Thighs or ZoneKind.Ears or ZoneKind.Tail)) continue;
            bones.TryAdd(zone.Bone, zone.Kind);
            foreach(var carried in zone.Carry) bones.TryAdd(carried, zone.Kind);
            if(zone.Chains != null) foreach(var chain in zone.Chains) foreach(var link in chain) bones.TryAdd(link, zone.Kind);
        }
        return bones;
    }

    /// <summary>The race the character is drawn as (its skeleton: 1801 = Viera woman...) - what the game reshapes models
    /// to. From the drawn body itself, not the character's settings (those can say another race: Glamourer, Mare...).</summary>
    private static unsafe ushort DrawnRace(nint actor, out string from) {
        from = "settings";
        var customize = (byte*)&((GameCharacter*)actor)->DrawData.CustomizeData;
        var fromSettings = RaceDeformer.RaceCode(customize[0], customize[1], customize[4]);
        var draw = ((GameCharacter*)actor)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase) return fromSettings;
        var characterBase = (CharacterBase*)draw;
        if(characterBase->GetModelType() != CharacterBase.ModelType.Human) return fromSettings;
        var drawn = ((Human*)characterBase)->RaceSexId;
        if(drawn < 101 || drawn > 1899) return fromSettings;
        from = drawn == fromSettings ? "skeleton" : $"skeleton; settings say {fromSettings:0000}";
        return drawn;
    }

    /// <summary>Every model file the character is drawn with (disk paths for mods, game paths otherwise).</summary>
    private static unsafe List<string> ModelFiles(nint actor) => ModelFiles(actor, null);

    /// <summary>The same - and each one's shape keys and attributes switched on as drawn now (a modded body's flat chest
    /// is often a shape of its big one; a part hidden, an attribute off).</summary>
    private static unsafe List<string> ModelFiles(nint actor, Dictionary<string, (uint Attributes, uint Shapes)>? masks) {
        var files = new List<string>();
        var draw = ((GameCharacter*)actor)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase) return files;
        var characterBase = (CharacterBase*)draw;
        for(var i = 0; i < characterBase->SlotCount; i++) {
            var model = characterBase->Models[i];
            if(model == null || model->ModelResourceHandle == null) continue;
            var name = ResourcePath(ref model->ModelResourceHandle->ResourceHandle.FileName);
            var bar = name.LastIndexOf('|');
            if(bar >= 0) name = name[(bar + 1)..];
            if(name.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase) && !files.Contains(name)) {
                files.Add(name);
                if(masks != null) masks[name] = (model->EnabledAttributeIndexMask, model->EnabledShapeKeyIndexMask);
            }
        }
        return files;
    }

    private byte[]? ReadModelBytes(string file) => Path.IsPathRooted(file) ? File.ReadAllBytes(file) : Data.GetFile(file)?.Data;

    /// <summary>A bone's rest transform (model space), from the skeleton's reference pose.</summary>
    private static unsafe (Vector3 At, Quaternion Turn, Vector3 Scale) RestTransform(hkaPose* pose, int index) {
        var parents = pose->Skeleton->ParentIndices;
        var reference = pose->Skeleton->ReferencePose;
        // (asked for fifty times a frame and arm: no list made for it. No skeleton goes a hundred bones deep)
        Span<int> chain = stackalloc int[128];
        var deep = 0;
        for(var i = index; i >= 0 && deep < chain.Length; i = parents[i]) chain[deep++] = i;
        var at = Vector3.Zero;
        var turn = Quaternion.Identity;
        var scale = Vector3.One;
        for(var k = deep - 1; k >= 0; k--) {
            var local = reference[chain[k]];
            at += Vector3.Transform(ToVector(local.Translation) * scale, turn);
            turn = Quaternion.Normalize(turn * new Quaternion(local.Rotation.X, local.Rotation.Y, local.Rotation.Z, local.Rotation.W));
            scale *= ToVector(local.Scale);
        }
        return (at, turn, scale);
    }

    /// <summary>Starts reading a character's skin (once): the skeleton's rest pose here, the models in the background.</summary>
    private readonly Dictionary<nint, (SkinCloud Old, SkinCloud New)> skinUpgrades = new();
    private unsafe void RequestSkin(nint actor, bool ghostHand = false) {
        string? signature = null;
        var beside = false;
        var now = Environment.TickCount64;
        if(skins.TryGetValue(actor, out var old)) {
            if(!old.Done) {
                if(!old.First && SkinFirst(actor)) old.First = true;   // (waiting still, and now you turn to them)
                return;
            }
            if(skinUpgrades.TryGetValue(actor, out var coming)) {
                if(!ReferenceEquals(coming.Old, old)) skinUpgrades.Remove(actor);
                else if(coming.New.Done) {
                    skinUpgrades.Remove(actor);
                    skins.TryUpdate(actor, coming.New, old);
                    return;
                } else ghostHand = false;   // (on its way)
            }
            var upgrade = ghostHand && !old.IncludeGhostHand;
            // check for outfit changes twice a second; load hand faces on the first preview
            if(!upgrade && now - old.CheckedAt < 500) return;
            old.CheckedAt = now;
            signature = Signature(actor);
            if(!upgrade && signature == old.Signature) return;
            if(signature != old.Signature && LoggingOn && actor == (SelfActor()?.Address ?? 0))
                Log.Warning($"[skin] yours read again - what's worn changed:\n  was {old.Signature}\n  now {signature}");
            ghostHand |= old.IncludeGhostHand;
            // (only the ghost's hand to add: read beside the one in use, and put in its place once it's done - taken away
            // first, everything on the skin was without it meanwhile)
            if(upgrade && signature == old.Signature) beside = true;
            else if(!skins.TryRemove(new KeyValuePair<nint, SkinCloud>(actor, old))) return;
        }
        var cloud = new SkinCloud { Signature = signature ?? Signature(actor), CheckedAt = now, IncludeGhostHand = ghostHand, First = ghostHand || SkinFirst(actor),
            Mesh = actor == (SelfActor()?.Address ?? 0) ? new() : null };
        if(beside) {
            if(skinUpgrades.Count > 32) skinUpgrades.Clear();
            skinUpgrades[actor] = (old!, cloud);
        } else if(!skins.TryAdd(actor, cloud)) return;
        try {
            var pose = Pose(actor, out _);
            var files = ModelFiles(actor, cloud.Masks);
            if(pose != null) {
                var bones = pose->Skeleton->Bones;
                var parents = pose->Skeleton->ParentIndices;
                for(var i = 0; i < bones.Length; i++) {
                    var name = bones[i].Name.String;
                    if(string.IsNullOrEmpty(name)) continue;
                    cloud.Rest[name] = RestTransform(pose, i);
                    if(parents[i] >= 0 && parents[i] < bones.Length && bones[parents[i]].Name.String is { } parent) cloud.Parents[name] = parent;
                }
                // (and the other skeletons' bones: the ears in the face's, the tail in its own)
                AddOtherSkeletons(actor, cloud.Rest, cloud.Parents);
                cloud.Race = DrawnRace(actor, out var raceFrom);
                cloud.RaceFrom = raceFrom;
            }
            if(pose == null || files.Count == 0) {
                cloud.Note = $"Nothing to read: {files.Count} models, skeleton {(pose == null ? "missing" : "ok")}.";
                cloud.Done = true;
                return;
            }
            // what game file each one stands in for (a mod / synced file can be named anything - a hash): its race and slot
            var gamePaths = new Dictionary<string, string>();
            var objectIndex = ((GameCharacter*)actor)->GameObject.ObjectIndex;
            foreach(var file in files) if(Path.IsPathRooted(file)) gamePaths[file] = GamePathKnown(file, objectIndex, cloud.Race);
            var baseHands = ghostHand ? BaseHandFiles(cloud.Race, objectIndex) : Array.Empty<BaseHandFile>();
            QueueSkin(new(cloud, files, gamePaths, baseHands));
        } catch(Exception ex) {
            Log.Warning(ex, "Couldn't start reading the skin.");
            cloud.Note = "Couldn't start reading the skin.";
            cloud.Done = true;
        }
    }

    /// <summary>The game path a replaced file stands in for (asked of Penumbra); empty if it doesn't say.</summary>
    private static string GamePathOf(string file, int objectIndex) {
        foreach(var label in new[] { "Penumbra.ReverseResolveGameObjectPath", "Penumbra.ReverseResolveGameObjectPath.V5" }) {
            try {
                var paths = Interface.GetIpcSubscriber<string, int, string[]>(label).InvokeFunc(file, objectIndex);
                foreach(var path in paths)
                    if(path.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase)) return path;
                if(paths.Length > 0) return paths[0];
                return string.Empty;
            } catch {
                // (that name not there: the other)
            }
        }
        return string.Empty;
    }

    private void LoadSkin(SkinCloud cloud, List<string> files, Dictionary<string, string> gamePaths, BaseHandFile[] baseHands) {
        // a file's name for its race / slot: the game path it stands in for, if known
        string Known(string file) => gamePaths.TryGetValue(file, out var game) && !string.IsNullOrEmpty(game) ? game : file;
        var parts = SkinBones();
        var report = new List<string>();
        // per part: each file's vertices for it (only the file with the most is kept - the body, not a piercing)
        var found = new Dictionary<ZoneKind, Dictionary<string, List<SkinVertex>>>();   // by part: each mesh's points
        var eveMeshes = new HashSet<string>();   // (those with the material of Eve's penis)
        var groupNames = new Dictionary<string, string>();
        var handFound = new[] { new Dictionary<string, List<HandPoint>>(), new Dictionary<string, List<HandPoint>>() };
        var armEnds = new List<SkinVertex>();
        var ghostFound = new[] { new Dictionary<string, List<GhostHandMesh>>(), new Dictionary<string, List<GhostHandMesh>>() };
        // (every piece worn there: what's under another isn't seen - the ghost's hidden behind it as the piece is)
        var elbows = new[] { new List<GhostHandMesh>(), new List<GhostHandMesh>() };
        List<GhostHandMesh>[] feet = { new(), new() }, knees = { new(), new() };
        var handBones = new Dictionary<string, int>();
        for(var side = 0; side < 2; side++) {
            var sn = side == 0 ? "l" : "r";
            handBones[$"j_te_{sn}"] = side;
            foreach(var f in new[] { "hito", "naka", "kusu", "ko" }) { handBones[$"j_{f}_a_{sn}"] = side; handBones[$"j_{f}_b_{sn}"] = side; handBones[$"iv_{f}_c_{sn}"] = side; }
            handBones[$"j_oya_a_{sn}"] = side; handBones[$"j_oya_b_{sn}"] = side;
        }
        var used = new List<int>();   // (one vertex's bones and weights: the same two lists for all of them)
        var ws = new List<float>();
        var boneSlot = new Dictionary<string, int>();
        int Slot(string bone) {
            if(boneSlot.TryGetValue(bone, out var slot)) return slot;
            boneSlot[bone] = cloud.BoneNames.Count;
            cloud.BoneNames.Add(bone);
            return cloud.BoneNames.Count - 1;
        }
        try {
            EnsureRaceDeformer();
            // a renamed mod file doesn't say its race: assume the one most of the other models are made for
            // (other than the character's own - e.g. Midlander-woman bodies worn by every race)
            var votes = new Dictionary<ushort, int>();
            foreach(var file in files) {
                var race = RaceDeformer.RaceOf(Known(file));
                if(race != 0 && race != cloud.Race) votes[race] = votes.GetValueOrDefault(race) + 1;
            }
            ushort guessRace = cloud.Race;
            var bestVotes = 0;
            foreach(var (race, n) in votes) if(n > bestVotes) { bestVotes = n; guessRace = race; }
            foreach(var file in files) {
                // (the low-poly body every character has loaded and never drawn - b0003: none of it is skin you see. It's all of a
                // body, up to some cm off the drawn one: a hand lay on it, and the drawn skin under it counted as covered)
                if(HiddenBody(Known(file))) continue;
                var shortName = Path.GetFileName(file);
                if(Known(file) != file) shortName += $" (as {Path.GetFileName(Known(file))})";
                var named = RaceDeformer.RaceOf(Known(file));
                var modelRace = named != 0 ? named : guessRace;
                var reshape = ModelReshape(cloud, modelRace);
                var slot = SlotOf(Path.GetFileName(Known(file)));
                var handModel = slot is "glv" or "top" or "body";
                var ghostModel = cloud.IncludeGhostHand && handModel;
                var legModel = cloud.IncludeGhostHand && (slot is "sho" or "dwn" or "top" or "body");
                var masked = cloud.Masks.TryGetValue(file, out var mask);
                MdlReader mdl;
                try {
                    var bytes = ReadModelBytes(file);
                    if(bytes == null) { report.Add($"{shortName}: not found ({file})"); continue; }
                    mdl = masked
                        ? MdlReader.Read(bytes, shown: mask, keepTriangles: cloud.Mesh != null ? _ => true : bone => IsDroolBone(bone) || (ghostModel && (handBones.ContainsKey(bone) || ElbowBone(bone))) || legModel && LegBone(bone))
                        : MdlReader.Read(bytes, keepTriangles: ghostModel || legModel ? bone => ghostModel && (handBones.ContainsKey(bone) || ElbowBone(bone)) || legModel && LegBone(bone) : null);
                } catch(Exception ex) {
                    report.Add($"{shortName}: unreadable ({ex.GetType().Name}: {file})");
                    Log.Warning($"[skin] couldn't read {file}: {ex}");
                    continue;
                }
                // Include mouth materials here only. Other pickers still exclude them.
                foreach(var mesh in mdl.Meshes)
                    if(!mesh.Hidden && Array.Exists(mesh.Bones, IsDroolBone))
                        CollectDroolMesh(cloud, mesh, reshape);
                int vertices = 0, handCount = 0;
                // which slot it is: rings, bracelets, earrings... are worn on the body, they aren't its skin;
                // the hands' skin is in the gloves / hands model (or a body model)
                var jewelry = slot is "ear" or "nek" or "wrs" or "rir" or "ril";
                var counts = new Dictionary<ZoneKind, int>();
                // (hair: only the hair on the head - to rest a hand on it; eyes, lashes, the inside of the mouth: not skin)
                var skinMeshes = mdl.Meshes.FindAll(m => !IsEyesOrMouth(m.Material));
                for(var meshNo = 0; meshNo < skinMeshes.Count; meshNo++) {
                    var mesh = skinMeshes[meshNo];
                    if(ghostModel && !mesh.Hidden && mesh.Triangles is { Count: > 0 })
                        for(var side = 0; side < 2; side++)
                            if(CollectGhostHand(cloud, mesh, handBones, side, reshape) is { } ghost) {
                                if(!ghostFound[side].TryGetValue(file, out var models)) ghostFound[side][file] = models = new();
                                models.Add(ghost);
                            }
                    if(ghostModel && !mesh.Hidden && mesh.Triangles is { Count: > 0 })
                        for(var side = 0; side < 2; side++)
                            if(CollectGhostElbow(cloud, mesh, side, reshape) is { } band) elbows[side].Add(band);
                    if(legModel && !mesh.Hidden && mesh.Triangles is { Count: > 0 })
                        for(var side = 0; side < 2; side++) {
                            if(CollectGhostLeg(cloud, mesh, side, true, reshape) is { } foot) feet[side].Add(foot);
                            if(CollectGhostLeg(cloud, mesh, side, false, reshape) is { } knee) knees[side].Add(knee);
                        }
                    if(mesh.Hidden) continue;   // (none of it drawn - every piece hidden by an attribute, as partial undress does: not on the body now)
                    // each mesh on its own (a model can hold the body and an accessory - a chain, a piercing - side by side)
                    var group = $"{file}#{meshNo}";
                    groupNames[group] = $"{Path.GetFileName(file)} mesh {meshNo}{(mesh.Material.Length > 0 ? $" ({Path.GetFileName(mesh.Material)})" : string.Empty)}";
                    var nails = IsNailMaterial(mesh.Material);
                    var hairMesh = IsHairMaterial(mesh.Material);
                    var ownSkin = IsSkinMaterial(mesh.Material);
                    if(mesh.Material.Contains(EveShaftMaterial, StringComparison.OrdinalIgnoreCase)) eveMeshes.Add(group);
                    var model = StringComparer.OrdinalIgnoreCase.GetHashCode(group);   // (the piece itself: one mesh of one model - a jacket and the top under it can be one file)
                    var drawnAt = cloud.Mesh != null && masked && mesh.Triangles != null ? new int[mesh.Vertices.Count] : null;   // (each point's place in cloud.Mesh; -1: not skin to lie on)
                    if(drawnAt != null) Array.Fill(drawnAt, -1);
                    var pointNo = -1;
                    foreach(var (p, normal, slots, weights) in mesh.Vertices) {
                        pointNo++;
                        vertices++;
                        var n = Math.Min(slots.Length, weights.Length);
                        // the hands: a point that mostly follows one hand / finger bone, kept in that bone's own space
                        var armEnd = false;
                        var top = -1;
                        for(var k = 0; k < n; k++) if(slots[k] < mesh.Bones.Length && (top < 0 || weights[k] > weights[top])) top = k;
                        if(handModel && top >= 0 && weights[top] >= 0.5f && handBones.TryGetValue(mesh.Bones[slots[top]], out var handSide) &&
                            cloud.Rest.ContainsKey(mesh.Bones[slots[top]])) {
                            // (nails aren't the finger: a long nail would stop the finger short of the skin)
                            if(nails) continue;
                            var hp = HandPointOf(cloud, mesh.Bones, slots, weights, n, mesh.Bones[slots[top]], p, reshape);
                            if(hp == null || PastFingertip(cloud, hp)) continue;
                            if(!handFound[handSide].TryGetValue(file, out var handList)) handFound[handSide][file] = handList = new();
                            handList.Add(hp);
                            handCount++;
                            armEnd = true;
                        }
                        // hair: only on the head, as skin to rest a hand on (pubic hair, fur: nothing)
                        // (on the head: mostly following its bones - one, or a few where a lock's bones meet)
                        if(hairMesh) {
                            var onHead = 0f;
                            for(var k = 0; k < n; k++)
                                if(weights[k] > 0 && slots[k] < mesh.Bones.Length && HeadBone(mesh.Bones[slots[k]])) onHead += weights[k];
                            if(top < 0 || onHead < 0.5f) continue;
                        }
                        // the inside of the mouth (the gums, the tongue - some faces have it in the skin's own material): not skin
                        if(top >= 0 && MouthInside(mesh.Bones[slots[top]])) continue;
                        // how much this vertex follows each part: its weights on that part's bones
                        ZoneKind? kind = null;
                        var partBone = string.Empty;
                        float best = 0, sum = 0, armMost = 0, onArm = 0;
                        var armBone = string.Empty;
                        for(var k = 0; k < n; k++) {
                            if(weights[k] <= 0 || slots[k] >= mesh.Bones.Length) continue;
                            sum += weights[k];
                            if(ArmOrHandSide(mesh.Bones[slots[k]]) >= 0) {
                                onArm += weights[k];
                                if(weights[k] > armMost) (armMost, armBone) = (weights[k], mesh.Bones[slots[k]]);
                            }
                            if(parts.TryGetValue(mesh.Bones[slots[k]], out var partKind) && weights[k] > best) { best = weights[k]; kind = partKind; partBone = mesh.Bones[slots[k]]; }
                        }
                        // ears / the tail: only what mostly follows them (not the head's or the hips' skin next to them)
                        if(kind is ZoneKind.Ears or ZoneKind.Tail && sum > 0 && best / sum < 0.4f) { kind = null; best = 0; }
                        // the torso (waist, belly, hips, chest): for the arms to stay out of
                        if(kind == null || best < 0.05f) {
                            // the torso (for the arms to stay out of) and the rest of the body's skin (arms, legs, neck...):
                            // by its weights on those bones together (at a joint a point is split between two of them)
                            float torsoWeight = 0, touchWeight = 0, topTouch = 0;
                            var touchBone = string.Empty;
                            for(var k = 0; k < n; k++) {
                                if(weights[k] <= 0 || slots[k] >= mesh.Bones.Length) continue;
                                var bone = mesh.Bones[slots[k]];
                                if(TorsoBones.Contains(bone)) torsoWeight += weights[k];
                                if(TouchBone(bone)) {
                                    touchWeight += weights[k];
                                    if(weights[k] > topTouch) { topTouch = weights[k]; touchBone = bone; }
                                }
                            }
                            if(sum > 0 && torsoWeight / sum >= 0.5f) { kind = ZoneKind.Body; best = 1; }
                            else if(sum > 0 && touchWeight / sum >= 0.5f) { kind = ZoneKind.Skin; best = 1; partBone = touchBone; }
                        }
                        // (...and what's left of the arms: the forearm's end hangs on the wrist's helper bone. With no skin from there on, a
                        // click on your own wrist or hand went through to what's behind it, and a hand sliding down the arm fell off it)
                        if(armEnd || ((kind == null || best < 0.05f) && !jewelry && !nails && !hairMesh && sum > 0 && onArm / sum >= 0.5f))
                            (armEnd, kind, best, partBone) = (true, ZoneKind.Skin, 1, armBone);
                        if(kind == null || best < 0.05f || sum <= 0) continue;
                        // keep every bone it's weighted to (the game blends them all)
                        used.Clear();
                        ws.Clear();
                        for(var k = 0; k < n; k++) {
                            if(weights[k] <= 0 || slots[k] >= mesh.Bones.Length) continue;
                            var bone = mesh.Bones[slots[k]];
                            if(!cloud.Rest.ContainsKey(bone)) continue;
                            used.Add(Slot(bone));
                            ws.Add(weights[k]);
                        }
                        if(used.Count == 0) continue;
                        var total = 0f;
                        foreach(var w in ws) total += w;
                        for(var k = 0; k < ws.Count; k++) ws[k] /= total;
                        // made for another race: reshaped onto this skeleton first, per bone by its weights (as the game does)
                        var pos = p;
                        var facing = normal;
                        if(reshape != null) {
                            pos = Vector3.Zero;
                            facing = Vector3.Zero;
                            for(var k = 0; k < used.Count; k++) {
                                var m = reshape(cloud.BoneNames[used[k]]);
                                pos += m.Apply(p) * ws[k];
                                facing += (m.Apply(normal) - m.Apply(Vector3.Zero)) * ws[k];
                            }
                            facing = facing.LengthSquared() > 1e-8f ? Vector3.Normalize(facing) : Vector3.Zero;
                        }
                        var list = armEnds;
                        if(!armEnd) {
                            if(!found.TryGetValue(kind.Value, out var byFile)) found[kind.Value] = byFile = new();
                            if(!byFile.TryGetValue(group, out var inGroup)) byFile[group] = inGroup = new();
                            list = inGroup;
                        }
                        // (skin to rest a hand on: which touch zone it's in - by the bone it follows most)
                        var area = kind is ZoneKind.Body or ZoneKind.Skin && top >= 0
                            ? AreaOf(mesh.Bones[slots[top]], facing.LengthSquared() > 1e-8f ? facing : normal, hairMesh) : TouchArea.None;
                        list.Add(new SkinVertex { Rest = pos, RestNormal = facing, Bones = used.ToArray(), Weights = ws.ToArray(), Kind = kind.Value, PartBone = partBone, Area = area, OwnSkin = ownSkin, Model = model, ArmEnd = armEnd });
                        if(!armEnd) counts[kind.Value] = counts.GetValueOrDefault(kind.Value) + 1;
                        if(drawnAt != null && (ZoneDef.Touchable(kind.Value) || kind is ZoneKind.Breasts or ZoneKind.Butt))
                            drawnAt[pointNo] = cloud.Mesh!.Add(pos, facing.LengthSquared() > 1e-8f ? facing : normal, used, ws, model, top >= 0 ? ArmOrHandSide(mesh.Bones[slots[top]]) : -1, armEnd);
                    }
                    if(drawnAt != null)
                        for(var t = 0; t + 2 < mesh.Triangles!.Count; t += 3) {
                            int a = mesh.Triangles[t], b = mesh.Triangles[t + 1], c = mesh.Triangles[t + 2];
                            if(a < 0 || b < 0 || c < 0 || drawnAt[a] < 0 || drawnAt[b] < 0 || drawnAt[c] < 0) continue;
                            cloud.Mesh!.Triangles.Add(drawnAt[a]); cloud.Mesh.Triangles.Add(drawnAt[b]); cloud.Mesh.Triangles.Add(drawnAt[c]);
                        }
                }
                var parts2 = new List<string>();
                foreach(var (k, c) in counts) parts2.Add($"{k} {c}");
                if(handCount > 0) parts2.Add($"Hands {handCount}");
                report.Add($"{shortName} (v{mdl.Version & 0xFF}, race {modelRace:0000}{(named == 0 ? " (guessed)" : string.Empty)}{(reshape != null ? $" -> {cloud.Race:0000}" : string.Empty)}): {mdl.Meshes.Count} meshes, {vertices} verts{(cloud.Masks.TryGetValue(file, out var shownMask) ? $" (drawn: {mdl.Meshes.Sum(m => m.Vertices.Count)} of {mdl.Meshes.Sum(m => m.Total)}; attributes {shownMask.Attributes:x}, shapes {shownMask.Shapes:x})" : string.Empty)}{(parts2.Count > 0 ? ", " + string.Join(", ", parts2) : string.Empty)}");
                if(LoggingOn) Log.Warning($"[skin] {Path.GetFileName(file)}: {report[^1]}"); else Log.Information($"[skin] {file}: {report[^1]}");
            }
            var kept = new List<string>();
            cloud.EveShaft = EveShaftWorn(found.GetValueOrDefault(ZoneKind.Penis), eveMeshes);
            cloud.BulgeBone = BulgeBoneWorn(cloud, found, out var bulgeWhy);
            kept.Add($"belly bulging by {(cloud.BulgeBone ? BulgeBoneName : "the spine")} ({bulgeWhy})");
            if(LoggingOn) Log.Warning($"[skin] {kept[^1]}, Eve's shaft {cloud.EveShaft}");
            for(var side = 0; side < 2; side++) {
                var visibleHand = ghostFound[side]
                    .Where(entry => handFound[side].TryGetValue(entry.Key, out var points) &&
                        CompleteHand(points, side) && entry.Value.Sum(mesh => mesh.Indices.Length) <= 27_000)
                    .OrderByDescending(entry => SlotOf(Path.GetFileName(Known(entry.Key))) == "glv")
                    .ThenByDescending(entry => handFound[side][entry.Key].Count)
                    .FirstOrDefault();
                if(visibleHand.Value != null) cloud.GhostHand[side] = visibleHand.Value.ToArray();
                if(elbows[side].Sum(mesh => mesh.Indices.Length) <= 27_000) cloud.GhostElbow[side] = elbows[side].ToArray();
                if(feet[side].Sum(mesh => mesh.Indices.Length) <= 60_000) cloud.GhostFoot[side] = feet[side].ToArray();
                if(knees[side].Sum(mesh => mesh.Indices.Length) <= 27_000) cloud.GhostKnee[side] = knees[side].ToArray();

                string? bestFile = null;
                foreach(var (file, list) in handFound[side]) if(bestFile == null || list.Count > handFound[side][bestFile].Count) bestFile = file;
                if(bestFile == null) continue;
                var chosen = handFound[side][bestFile];
                // only a real hand: plenty of points, on the palm and on at least three fingers (a cuff or a bit of
                // sleeve weighted to the wrist isn't one)
                var fingersCovered = new HashSet<string>();
                var onPalm = 0;
                foreach(var hp in chosen) {
                    if(hp.Top.StartsWith("j_te_", StringComparison.Ordinal)) onPalm++;
                    else fingersCovered.Add(hp.Top.Split('_')[1]);
                }
                var sideName = side == 0 ? "left" : "right";
                // (gloves are low on points: fewer will do there)
                var glove = SlotOf(Path.GetFileName(Known(bestFile))) == "glv";
                if(chosen.Count < (glove ? 80 : 300) || onPalm < (glove ? 10 : 40) || fingersCovered.Count < 3) {
                    kept.Add($"no {sideName} hand (best: {Path.GetFileName(bestFile)}, {chosen.Count} pts, {onPalm} on the palm, {fingersCovered.Count} fingers - not a hand)");
                    continue;
                }
                var step = Math.Max(1f, chosen.Count / 600f);
                for(var f = 0f; f < chosen.Count; f += step) cloud.Hand[side].Add(chosen[(int)f]);
                kept.Add($"{sideName} hand from {Path.GetFileName(bestFile)}");
            }
            if(baseHands.Length > 0) LoadBaseGhostHands(cloud, baseHands, handBones, kept);
            // the thighs come from one model (the one covering them most - stockings, say); what the others have of them
            // is still skin to rest a hand on
            if(found.TryGetValue(ZoneKind.Thighs, out var thighFiles) && thighFiles.Count > 1) {
                string? thighBest = null;
                var thighCover = new Dictionary<string, int>();
                foreach(var (file, list) in thighFiles) { thighCover[file] = Coverage(list); if(thighBest == null || thighCover[file] > thighCover[thighBest]) thighBest = file; }
                if(!found.TryGetValue(ZoneKind.Skin, out var skinFiles)) found[ZoneKind.Skin] = skinFiles = new();
                foreach(var (file, list) in thighFiles) {
                    if(file == thighBest) continue;
                    var moved = new List<SkinVertex>();
                    foreach(var v in list) { v.Kind = ZoneKind.Skin; moved.Add(v); }
                    skinFiles[file + "#thighs"] = moved;
                    groupNames[file + "#thighs"] = groupNames.GetValueOrDefault(file, file) + " (thighs)";
                }
                foreach(var file in new List<string>(thighFiles.Keys)) if(file != thighBest) thighFiles.Remove(file);
            }
            // (evenly by area: one point per small cube - a dense mesh in one place mustn't leave another bare)
            void ThinOut(List<SkinVertex> points) {
                var taken = new Dictionary<(int, int, int), SkinVertex>();
                const float cube = 0.012f;
                foreach(var v in points) {
                    var key = ((int)MathF.Floor(v.Rest.X / cube), (int)MathF.Floor(v.Rest.Y / cube), (int)MathF.Floor(v.Rest.Z / cube));
                    if(taken.TryGetValue(key, out var first)) {
                        // (one left out right on the kept one, facing the other way: the kept one is a two-sided sheet's)
                        if(Vector3.DistanceSquared(first.Rest, v.Rest) < 0.002f * 0.002f && Vector3.Dot(first.RestNormal, v.RestNormal) < -0.5f) first.TwoSided = true;
                        continue;
                    }
                    taken[key] = v;
                    cloud.Vertices.Add(v);
                }
            }
            var onePiece = new Dictionary<int, int[]>();   // (each piece's [piece], shared by all the cubes only it is in)
            foreach(var (kind, byFile) in found) {
                // (what's worn over the body, from every model - not hair, ears, a tail or a penis: they aren't worn over it)
                if(kind is not (ZoneKind.Ears or ZoneKind.Tail or ZoneKind.Penis or ZoneKind.Balls))
                    foreach(var list in byFile.Values)
                        foreach(var v in list) {
                            if(v.OwnSkin || v.Area == TouchArea.Hair) continue;
                            var cube = CubeKey(v.Rest, 0.01f);
                            if(!cloud.Worn.TryGetValue(cube, out var pieces)) cloud.Worn[cube] = onePiece.TryGetValue(v.Model, out var one) ? one : onePiece[v.Model] = [v.Model];
                            else if(Array.IndexOf(pieces, v.Model) < 0) cloud.Worn[cube] = [.. pieces, v.Model];
                        }
                // the model that covers the most of that part (by area: a detailed chain / piercing has lots of points
                // but covers little - the body covers it all)
                var cover = new Dictionary<string, int>();
                foreach(var (file, list) in byFile) cover[file] = Coverage(list);
                string? bestFile = null;
                foreach(var file in byFile.Keys) if(bestFile == null || cover[file] > cover[bestFile]) bestFile = file;
                var chosen = byFile[bestFile!];
                // the penis can be split over several models (shaft, head, skin...): all of them covering a real piece;
                // the rest of the body's skin is over several (arms in the top / gloves, legs in the trousers...): all of
                // those covering more than a hand's area
                if(kind is ZoneKind.Penis or ZoneKind.Skin or ZoneKind.Body) {
                    var merged = new List<SkinVertex>(chosen);
                    var from = new List<string> { groupNames.GetValueOrDefault(bestFile!, bestFile!) };
                    foreach(var (file, list) in byFile)
                        if(file != bestFile && (kind == ZoneKind.Penis ? cover[file] >= cover[bestFile!] / 4 : cover[file] >= 40)) {
                            merged.AddRange(list);
                            from.Add(groupNames.GetValueOrDefault(file, file));
                        }
                    chosen = merged;
                    bestFile = string.Join(" + ", from);
                }
                // thin out (drawing / searching every vertex isn't needed); the body's skin evenly by area
                if(kind is ZoneKind.Skin or ZoneKind.Body) ThinOut(chosen);
                else {
                    var step = Math.Max(1f, (float)chosen.Count / MaxPointsPerPart);
                    var kindFrom = cloud.Vertices.Count;
                    for(var f = 0f; f < chosen.Count; f += step) cloud.Vertices.Add(chosen[(int)f]);
                    if(ZoneDef.Touchable(kind) || ZoneDef.GlidesOver(kind)) MarkLined(cloud.Vertices, kindFrom, chosen);
                }
                kept.Add($"{kind} from {(kind is ZoneKind.Penis or ZoneKind.Skin or ZoneKind.Body ? bestFile : groupNames.GetValueOrDefault(bestFile!, bestFile!))}");
            }
            ThinOut(armEnds);   // (after all the others: those keep their places in the list)
            MeasureAlongShaft(cloud);
            if(cloud.EveShaft) cloud.Fit = FitShaft(cloud);
            cloud.HasTail = cloud.Vertices.Exists(v => v.Kind == ZoneKind.Tail);
            for(var i = 0; i < cloud.Vertices.Count; i++) cloud.Vertices[i].Index = i;
            cloud.RestGrid = MakeRestGrid(cloud);
            cloud.Row = new SkinFlat(cloud);
            if(cloud.Mesh != null) MakeSkinPatches(cloud.Mesh);
            cloud.Note = $"Drawn as race {cloud.Race:0000} ({cloud.RaceFrom}).\nUsing: {(kept.Count > 0 ? string.Join(", ", kept) : "nothing")}.\n" + string.Join("\n", report);
        } catch(Exception ex) {
            Log.Warning(ex, "Reading the skin failed.");
            cloud.Note = $"Reading the skin failed: {ex.Message}\n" + string.Join("\n", report);
        } finally {
            cloud.Done = true;
        }
    }

    /// <summary>A bone's current transform (model space), as posed now (springs included).</summary>
    private unsafe bool CurrentTransform(nint actor, Body body, string name, out Vector3 at, out Quaternion turn, out Vector3 scale) {
        at = default; turn = Quaternion.Identity; scale = Vector3.One;
        var pose = Pose(actor, out _);
        if(pose == null) return false;
        var index = BoneIndex(body, pose, name);
        // (not in the body's skeleton: the ears' / tail's, in the others)
        if(index < 0 && (!CachedAnyBone(actor, name, out pose, out index) || pose == null)) return false;
        // (just read - not "synced": asking the game to sync the skeleton here, from the UI, can change what the
        // bone update and Customize+ see next)
        if(!PeekModel(pose, index, out var t)) return false;
        at = ToVector(t.Translation);
        turn = new Quaternion(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W);
        scale = ToVector(t.Scale);
        return float.IsFinite(at.X) && float.IsFinite(turn.W);
    }

    /// <summary>Where a character's skin points are now (model space): each moved by all its bones, by their weights -
    /// the way the game skins the mesh.</summary>
    private bool SkinNow(nint actor, SkinCloud cloud, List<(Vector3 Model, Vector3 Normal, ZoneKind Kind)> output, ZoneKind? only = null, ZoneKind? also = null,
        List<SkinVertex>? which = null, Func<SkinVertex, bool>? keep = null) {
        output.Clear();
        which?.Clear();
        var body = BodyFor(actor);
        var count = cloud.BoneNames.Count;
        var ok = new bool[count];
        var curAt = new Vector3[count];
        var curTurn = new Quaternion[count];
        var grow = new Vector3[count];
        var restAt = new Vector3[count];
        var restUndo = new Quaternion[count];
        var spin = new Quaternion[count];
        for(var b = 0; b < count; b++) {
            var name = cloud.BoneNames[b];
            if(!cloud.Rest.TryGetValue(name, out var rest) || !CurrentTransform(actor, body, name, out var at, out var turn, out var scale)) continue;
            ok[b] = true;
            curAt[b] = at; curTurn[b] = turn;
            grow[b] = new Vector3(scale.X / MathF.Max(rest.Scale.X, 1e-4f), scale.Y / MathF.Max(rest.Scale.Y, 1e-4f), scale.Z / MathF.Max(rest.Scale.Z, 1e-4f));
            restAt[b] = rest.At; restUndo[b] = Quaternion.Inverse(rest.Turn);
            spin[b] = Quaternion.Normalize(turn * restUndo[b]);
        }
        foreach(var v in cloud.Vertices) {
            if(v.ArmEnd || (only != null && v.Kind != only && v.Kind != also)) continue;
            if(keep != null && !keep(v)) continue;
            var sum = Vector3.Zero;
            var facing = Vector3.Zero;
            var total = 0f;
            for(var k = 0; k < v.Bones.Length; k++) {
                var b = v.Bones[k];
                if(!ok[b]) continue;
                // rest pose -> that bone's own space -> where the bone is now
                var local = Vector3.Transform(v.Rest - restAt[b], restUndo[b]);
                sum += (curAt[b] + Vector3.Transform(local * grow[b], curTurn[b])) * v.Weights[k];
                facing += Vector3.Transform(v.RestNormal, spin[b]) * v.Weights[k];
                total += v.Weights[k];
            }
            if(total <= 0.01f) continue;
            output.Add((sum / total, facing.LengthSquared() > 1e-8f ? Vector3.Normalize(facing) : Vector3.Zero, v.Kind));
            which?.Add(v);
        }
        return output.Count > 0;
    }

    private readonly List<(Vector3 Model, Vector3 Normal, ZoneKind Kind)> skinScratch = new();

    /// <summary>Test view: the skin points round where your hands hold and where the mouse points, as dots over the game
    /// (only there - all of them, every frame, was a big slowdown).</summary>
    private unsafe void DrawSkin() {
        if(!ShowSkin) return;
        var self = SelfActor();
        if(self == null) return;
        var draw = ImGui.GetForegroundDrawList();
        uint butt = ImGui.GetColorU32(new Vector4(1f, 0.45f, 0.75f, 0.9f)), breasts = ImGui.GetColorU32(new Vector4(0.4f, 0.9f, 1f, 0.9f));
        uint penis = ImGui.GetColorU32(new Vector4(1f, 0.85f, 0.3f, 0.9f)), thighs = ImGui.GetColorU32(new Vector4(0.5f, 1f, 0.5f, 0.6f));
        uint torso = ImGui.GetColorU32(new Vector4(0.8f, 0.8f, 0.8f, 0.35f));
        uint loose = ImGui.GetColorU32(new Vector4(1f, 0.6f, 0.2f, 0.9f));   // ears, tail
        // your hands that hold something (white): where the bone update left their skin (already worked out there)
        var white = ImGui.GetColorU32(new Vector4(1f, 1f, 1f, 0.85f));
        for(var side = 0; side < 2; side++)
            if(handDebug[side] is { Valid: true, DrawnHand: { } drawnHand })
                foreach(var world in drawnHand) if(GameGui.WorldToScreen(world, out var held)) draw.AddCircleFilled(held, 1.4f, white);
        // where to show the skin: round each hand's spot, and round the spot under the mouse - that part's skin
        var focus = new List<(nint Actor, ZoneKind Kind, Vector3 World)>();
        foreach(var hold in hands)
            if(hold is { Releasing: false } && ZoneDef.All[hold.Zone].Kind != ZoneKind.Hand) focus.Add((hold.Actor, ZoneDef.All[hold.Zone].Kind, hold.SurfaceWorld));
        if(lastPick is { } pick && (DateTime.UtcNow - lastPickAt).TotalSeconds < 0.3 && skins.TryGetValue(pick.Actor, out var pickCloud) && pickCloud.Done &&
            pick.Vertex >= 0 && pick.Vertex < pickCloud.Vertices.Count) {
            var pickPose = Pose(pick.Actor, out _);
            if(pickPose != null && Root(pick.Actor, out var pickRoot, out var pickTurn, out var pickScale) &&
                SkinPointNow(BodyFor(pick.Actor), pickPose, pickCloud, pickCloud.Vertices[pick.Vertex], out var pickAt, out _))
                focus.Add((pick.Actor, pick.Kind, pickRoot + Vector3.Transform(pickAt * pickScale, pickTurn)));
        }
        var actors = new List<nint> { self.Address };
        foreach(var f in focus) if(!actors.Contains(f.Actor)) actors.Add(f.Actor);
        foreach(var actor in actors) {
            RequestSkin(actor);
            if(!skins.TryGetValue(actor, out var cloud)) continue;
            var note = cloud.Done ? cloud.Note : "Reading the models...";
            if(actor == self.Address) SkinNote = note;
            else SkinNote += $"\n\nThe character in your hand:\n{note}";
            if(!cloud.Done || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) continue;
            // this one's spots, in its model space
            var spots = new List<(ZoneKind Kind, Vector3 Model)>();
            var undo = Quaternion.Inverse(rootTurn);
            var size = MathF.Max(rootScale.Y, 0.01f);
            foreach(var f in focus) if(f.Actor == actor) spots.Add((f.Kind, Vector3.Transform(f.World - rootAt, undo) / size));
            if(spots.Count == 0) continue;
            const float Show = 0.25f, RestNear = 0.8f;   // shown this near a spot (as posed now); a first sift by the rest pose (anywhere-on-the-body only)
            bool Keep(SkinVertex v) {
                foreach(var (kind, model) in spots) {
                    if(kind == ZoneKind.Skin || kind == ZoneKind.Body) { if(ZoneDef.Touchable(v.Kind) && Vector3.DistanceSquared(v.Rest, model) < RestNear * RestNear) return true; }
                    else if(v.Kind == kind || (kind == ZoneKind.Butt && v.Kind == ZoneKind.Thighs)) return true;
                }
                return false;
            }
            if(!SkinNow(actor, cloud, skinScratch, keep: Keep)) continue;
            foreach(var (model, _, kind) in skinScratch) {
                var near = false;
                foreach(var spot in spots) if(Vector3.DistanceSquared(model, spot.Model) < Show * Show) { near = true; break; }
                if(!near) continue;
                var world = rootAt + Vector3.Transform(model * rootScale, rootTurn);
                if(GameGui.WorldToScreen(world, out var screen))
                    draw.AddCircleFilled(screen, kind is ZoneKind.Body or ZoneKind.Skin ? 1f : 1.6f, kind switch { ZoneKind.Butt => butt, ZoneKind.Breasts => breasts, ZoneKind.Thighs => thighs, ZoneKind.Body or ZoneKind.Skin => torso, ZoneKind.Ears or ZoneKind.Tail => loose, _ => penis });
            }
        }
    }

    // ---------------------------------------------------------------- contact: the held part's skin, for the hand

    private readonly List<Vector3> contactAt = new(), contactNormal = new();
    private bool contactOn;

    /// <summary>Whether a character's skin for that part has been read (the hand can snap to it).</summary>
    private bool SkinReady(nint actor, ZoneKind kind) {
        if(!skins.TryGetValue(actor, out var cloud) || !cloud.Done) return false;
        foreach(var v in cloud.Vertices) if(v.Kind == kind) return true;
        return false;
    }

    /// <summary>The skin nearest a point: that spot and its facing (averaged over the few nearest, so it's smooth).</summary>
    // the skin round the hand sorted into boxes (as big as the distance past which a point counts as plainly off the
    // skin anyway): the nearest skin to a point is looked for in its box and the ones next to it - a few dozen points,
    // not all of them (asked ~20 times per finger per point, every frame: all of them was most of the plugin's time)
    private readonly Dictionary<long, List<int>> contactGrid = new();
    private readonly List<List<int>> contactGridPool = new();
    private int contactVersion, contactGridVersion = -1;

    private static long GridKey(int x, int y, int z) => ((long)(x & 0x1FFFFF) << 42) | ((long)(y & 0x1FFFFF) << 21) | (long)(z & 0x1FFFFF);
    private static int Cell(float v) => (int)MathF.Floor(v / SkinTrust);

    private void BuildContactGrid() {
        foreach(var list in contactGrid.Values) { list.Clear(); contactGridPool.Add(list); }
        contactGrid.Clear();
        for(var i = 0; i < contactAt.Count; i++) {
            var at = contactAt[i];
            var key = GridKey(Cell(at.X), Cell(at.Y), Cell(at.Z));
            if(!contactGrid.TryGetValue(key, out var list)) {
                if(contactGridPool.Count > 0) { list = contactGridPool[^1]; contactGridPool.RemoveAt(contactGridPool.Count - 1); }
                else list = new List<int>();
                contactGrid[key] = list;
            }
            list.Add(i);
        }
        contactGridVersion = contactVersion;
    }

    // (the same boxes as one flat table, each looked up by where it sits in it - not by key, 27 times per point asked
    // about. Same boxes, same order inside each: the same nearest. Anything odd - a point that isn't one, a patch miles
    // across - the keyed boxes above, made only then)
    private bool contactBoxesOk;
    private int contactBoxesVersion = -1;
    private int contactBx, contactBy, contactBz, contactNx, contactNy, contactNz;
    private int[] contactBoxStart = Array.Empty<int>(), contactBoxFill = Array.Empty<int>(), contactBoxPoints = Array.Empty<int>(), contactPointBox = Array.Empty<int>();
    private const int ContactBoxesMost = 1 << 16;

    private void BuildContactBoxes() {
        contactBoxesVersion = contactVersion;
        contactBoxesOk = false;
        var n = contactAt.Count;
        if(n == 0) return;
        int x0 = int.MaxValue, y0 = int.MaxValue, z0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue, z1 = int.MinValue;
        for(var i = 0; i < n; i++) {
            var at = contactAt[i];
            if(!float.IsFinite(at.X + at.Y + at.Z) || MathF.Abs(at.X) > 1e4f || MathF.Abs(at.Y) > 1e4f || MathF.Abs(at.Z) > 1e4f) return;
            int x = Cell(at.X), y = Cell(at.Y), z = Cell(at.Z);
            x0 = Math.Min(x0, x); y0 = Math.Min(y0, y); z0 = Math.Min(z0, z);
            x1 = Math.Max(x1, x); y1 = Math.Max(y1, y); z1 = Math.Max(z1, z);
        }
        long nx = x1 - x0 + 1L, ny = y1 - y0 + 1L, nz = z1 - z0 + 1L;
        if(nx * ny * nz > ContactBoxesMost) return;
        var boxes = (int)(nx * ny * nz);
        if(contactBoxStart.Length < boxes + 1) { contactBoxStart = new int[boxes + 1]; contactBoxFill = new int[boxes]; }
        else Array.Clear(contactBoxStart, 0, boxes + 1);
        if(contactPointBox.Length < n) { contactPointBox = new int[n]; contactBoxPoints = new int[n]; }
        (contactBx, contactBy, contactBz, contactNx, contactNy, contactNz) = (x0, y0, z0, (int)nx, (int)ny, (int)nz);
        for(var i = 0; i < n; i++) {
            var at = contactAt[i];
            var box = ((Cell(at.X) - x0) * contactNy + (Cell(at.Y) - y0)) * contactNz + (Cell(at.Z) - z0);
            contactPointBox[i] = box;
            contactBoxStart[box + 1]++;
        }
        for(var b = 0; b < boxes; b++) { contactBoxStart[b + 1] += contactBoxStart[b]; contactBoxFill[b] = contactBoxStart[b]; }
        for(var i = 0; i < n; i++) contactBoxPoints[contactBoxFill[contactPointBox[i]]++] = i;   // (in order, as in the keyed boxes)
        contactBoxesOk = true;
    }

    private (Vector3 Point, Vector3 Normal) NearestSkin(Vector3 p) {
        const int K = 5;
        Span<int> best = stackalloc int[K];
        Span<float> bestD = stackalloc float[K];
        for(var k = 0; k < K; k++) { best[k] = -1; bestD[k] = float.MaxValue; }
        if(contactBoxesVersion != contactVersion) BuildContactBoxes();
        if(contactBoxesOk && float.IsFinite(p.X + p.Y + p.Z) && MathF.Abs(p.X) < 1e4f && MathF.Abs(p.Y) < 1e4f && MathF.Abs(p.Z) < 1e4f) {
            int bx = Cell(p.X) - contactBx, by = Cell(p.Y) - contactBy, bz = Cell(p.Z) - contactBz;
            for(var dx = -1; dx <= 1; dx++) {
                var x = bx + dx;
                if(x < 0 || x >= contactNx) continue;
                for(var dy = -1; dy <= 1; dy++) {
                    var y = by + dy;
                    if(y < 0 || y >= contactNy) continue;
                    for(var dz = -1; dz <= 1; dz++) {
                        var z = bz + dz;
                        if(z < 0 || z >= contactNz) continue;
                        var box = (x * contactNy + y) * contactNz + z;
                        for(var k = contactBoxStart[box]; k < contactBoxStart[box + 1]; k++) {
                            var i = contactBoxPoints[k];
                            var d = Vector3.DistanceSquared(p, contactAt[i]);
                            if(d >= bestD[K - 1]) continue;
                            var slot = K - 1;
                            while(slot > 0 && bestD[slot - 1] > d) { bestD[slot] = bestD[slot - 1]; best[slot] = best[slot - 1]; slot--; }
                            bestD[slot] = d; best[slot] = i;
                        }
                    }
                }
            }
        } else {
        if(contactGridVersion != contactVersion) BuildContactGrid();
        int cx = Cell(p.X), cy = Cell(p.Y), cz = Cell(p.Z);
        for(var dx = -1; dx <= 1; dx++)
        for(var dy = -1; dy <= 1; dy++)
        for(var dz = -1; dz <= 1; dz++) {
            if(!contactGrid.TryGetValue(GridKey(cx + dx, cy + dy, cz + dz), out var list)) continue;
            foreach(var i in list) {
                var d = Vector3.DistanceSquared(p, contactAt[i]);
                if(d >= bestD[K - 1]) continue;
                var slot = K - 1;
                while(slot > 0 && bestD[slot - 1] > d) { bestD[slot] = bestD[slot - 1]; best[slot] = best[slot - 1]; slot--; }
                bestD[slot] = d; best[slot] = i;
            }
        }
        }
        // (no skin within a box of it: plainly off the skin - as far as a box, at least)
        if(best[0] < 0) return (p - new Vector3(0, 0, SkinTrust * 1.5f), Vector3.UnitZ);
        var point = Vector3.Zero;
        var normal = Vector3.Zero;
        var n = 0;
        for(var k = 0; k < K && best[k] >= 0; k++) { point += contactAt[best[k]]; normal += contactNormal[best[k]]; n++; }
        return (point / n, normal.LengthSquared() > 1e-8f ? Vector3.Normalize(normal) : contactNormal[best[0]]);
    }

    /// <summary>How far a point is outside the skin (negative: inside it).</summary>
    private float SkinGap(Vector3 p) {
        var (at, normal) = NearestSkin(p);
        var off = p - at;
        // far from all the skin we know (past the patch round the hand): plainly outside - the facing of the patch's
        // edge says nothing about a point that far
        if(off.LengthSquared() > SkinTrust * SkinTrust) return off.Length();
        return Vector3.Dot(off, normal);
    }

    private const float SkinTrust = 0.04f;

    // ---------------------------------------------------------------- your own hand's skin, as posed right now


    /// <summary>Your hand's skin points as the hand is posed right now (mid-posing, from the pose we're writing),
    /// only those on the given bones (null: all). Model space.</summary>
    private unsafe int HandSkin(Body body, hkaPose* pose, nint self, int side, HashSet<int>? onBones, List<Vector3> output) {
        output.Clear();
        if(!skins.TryGetValue(self, out var cloud) || !cloud.Done) return 0;
        foreach(var hp in cloud.Hand[side]) {
            if(onBones != null && !onBones.Contains(BoneIndex(body, pose, hp.Top))) continue;
            if(HandPointNow(body, pose, hp, out var at, out _)) output.Add(at);
        }
        return output.Count;
    }

    /// <summary>As HandSkin - and which bone each point hangs off (its top one), into <paramref name="bones"/>.</summary>
    private unsafe void HandSkinOn(Body body, hkaPose* pose, nint self, int side, HashSet<int> onBones, List<Vector3> output, List<int> bones) {
        output.Clear();
        bones.Clear();
        if(!skins.TryGetValue(self, out var cloud) || !cloud.Done) return;
        var names = BoneNames(body, pose);
        foreach(var hp in cloud.Hand[side]) {
            hp.Slots(names, out var top);
            if(!onBones.Contains(top)) continue;
            if(!HandPointNow(body, pose, hp, out var at, out _)) continue;
            output.Add(at);
            bones.Add(top);
        }
    }
    private readonly List<int> fingerSkinBones = new();

    private bool HasHandSkin(nint self, int side) => skins.TryGetValue(self, out var cloud) && cloud.Done && cloud.Hand[side].Count > 20;

    /// <summary>Every zone, with the soft-bone belly / thigh variants.</summary>
    private static IEnumerable<ZoneDef> AllZoneVariants() {
        foreach(var zone in ZoneDef.All) yield return zone;
        foreach(var zone in ZoneDef.SoftThighs) yield return zone;
    }

    /// <summary>The penis's real cross-section at a point along it (from the skin near the hand): the ring of skin
    /// points within <paramref name="band"/> of it, their middle and how far they sit from it.</summary>
    private bool ShaftRing(Vector3 at, Vector3 along, float band, out Vector3 centre, out float radius) {
        centre = at; radius = 0;
        var offsets = new List<Vector3>();
        foreach(var q in contactAt) {
            var off = q - at;
            var axial = Vector3.Dot(off, along);
            if(MathF.Abs(axial) > band) continue;
            offsets.Add(off - along * axial);
        }
        if(offsets.Count < 8) return false;
        var mean = Vector3.Zero;
        foreach(var o in offsets) mean += o;
        mean /= offsets.Count;
        var radii = new List<float>(offsets.Count);
        foreach(var o in offsets) radii.Add((o - mean).Length());
        radii.Sort();
        radius = radii[radii.Count / 2];
        centre = at + mean;
        return radius > 0.002f;
    }

    private static readonly System.Text.RegularExpressions.Regex SlotInName = new(@"_([a-z]{3})(?:_[^.]*)?\.mdl$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>The equipment slot a model file is for, from its name (c0201e0436_glv.mdl: "glv"); "body" for a body
    /// model (c0201b0001_top.mdl); empty if the name doesn't say (renamed mod files: treated as body).</summary>
    private static string SlotOf(string fileName) {
        var m = SlotInName.Match(fileName);
        if(!m.Success) return "body";
        var slot = m.Groups[1].Value.ToLowerInvariant();
        // c....b....: the body itself (its _top / _glv / _dwn / _sho are skin, not clothes)
        if(System.Text.RegularExpressions.Regex.IsMatch(fileName, @"c\d{4}b\d{4}", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            return slot is "glv" ? "glv" : "body";
        return slot;
    }

    /// <summary>What a character is drawn with: race + model files (the models change with outfits, race, mods).</summary>
    private static unsafe string Signature(nint actor) {
        try {
            var masks = new Dictionary<string, (uint Attributes, uint Shapes)>();
            var files = ModelFiles(actor, masks);
            return $"{DrawnRace(actor, out _)}|{string.Join("|", files.Select(f => masks.TryGetValue(f, out var m) ? $"{f}#{m.Attributes:x}#{m.Shapes:x}" : f))}";
        } catch {
            return string.Empty;
        }
    }

    /// <summary>Each penis skin point: how far along its chain it is (rest pose) - so the shaft's cross-section
    /// anywhere along it is just the points that far along.</summary>
    private static void MeasureAlongShaft(SkinCloud cloud) {
        var zone = Array.Find(ZoneDef.All, z => z.Kind == ZoneKind.Penis);
        if(zone?.Chains == null) return;
        var chains = zone.Chains;
        cloud.ChainLength = new float[chains.Length];
        var rest = new List<Vector3>[chains.Length];
        for(var c = 0; c < chains.Length; c++) {
            rest[c] = new List<Vector3>();
            foreach(var name in chains[c]) {
                if(!cloud.Rest.TryGetValue(name, out var r)) break;
                rest[c].Add(r.At);
            }
            for(var i = 1; i < rest[c].Count; i++) cloud.ChainLength[c] += Vector3.Distance(rest[c][i - 1], rest[c][i]);
        }
        foreach(var v in cloud.Vertices) {
            if(v.Kind != ZoneKind.Penis) continue;
            // its chain: the one its strongest shaft bone is in
            var chain = -1;
            var best = 0f;
            for(var k = 0; k < v.Bones.Length; k++) {
                var name = cloud.BoneNames[v.Bones[k]];
                for(var c = 0; c < chains.Length; c++)
                    if(Array.IndexOf(chains[c], name) >= 0 && v.Weights[k] > best) { best = v.Weights[k]; chain = c; }
            }
            if(chain < 0 || rest[chain].Count < 2 || cloud.ChainLength[chain] <= 0) continue;
            // the nearest spot on the chain's line (before the base / past the last joint: on along the end pieces)
            var points = rest[chain];
            float bestDistance = float.MaxValue, along = 0, done = 0;
            for(var i = 1; i < points.Count; i++) {
                var piece = points[i] - points[i - 1];
                var length = piece.Length();
                if(length < 1e-6f) continue;
                var s = Vector3.Dot(v.Rest - points[i - 1], piece) / (length * length);
                if(i > 1) s = MathF.Max(s, 0);
                if(i < points.Count - 1) s = MathF.Min(s, 1);
                var distance = Vector3.Distance(v.Rest, points[i - 1] + piece * s);
                if(distance < bestDistance) { bestDistance = distance; along = done + s * length; }
                done += length;
            }
            v.Chain = chain;
            v.T = along / cloud.ChainLength[chain];
        }
    }

    // Windows-1252's characters 0x80..0x9F (the rest map to themselves)
    private static readonly char[] Cp1252High = {
        '\u20AC', '\u0081', '\u201A', '\u0192', '\u201E', '\u2026', '\u2020', '\u2021', '\u02C6', '\u2030', '\u0160', '\u2039', '\u0152', '\u008D', '\u017D', '\u008F',
        '\u0090', '\u2018', '\u2019', '\u201C', '\u201D', '\u2022', '\u2013', '\u2014', '\u02DC', '\u2122', '\u0161', '\u203A', '\u0153', '\u009D', '\u017E', '\u0178',
    };

    private static readonly System.Text.UTF8Encoding StrictUtf8 = new(false, true);

    /// <summary>The path a game resource was loaded from: its bytes are UTF-8 (the game's own, a mod's folder in
    /// Chinese, Japanese, Cyrillic... as much as in English) - read as such, not as Windows' own language's text (on a
    /// Chinese Windows that's GBK: a Chinese mod folder came out as other characters, the file not found, nothing of
    /// that body read). Not UTF-8 after all: as it was read before.</summary>
    private static string ResourcePath(ref FFXIVClientStructs.STD.StdString name) {
        try { return StrictUtf8.GetString(name.AsSpan()); }
        catch { return FixPath(name.ToString()); }
    }

    /// <summary>A file path the game gave as UTF-8 but that came out read as Windows text ("† nails" -> "â€ nails"):
    /// turned back into the real name. Paths that are fine stay as they are.</summary>
    private static string FixPath(string path) {
        var plain = true;
        foreach(var c in path) if(c > 0x7F) { plain = false; break; }
        if(plain) return path;
        var bytes = new byte[path.Length];
        for(var i = 0; i < path.Length; i++) {
            var c = path[i];
            if(c <= 0xFF && (c < 0x80 || c > 0x9F)) { bytes[i] = (byte)c; continue; }
            var high = Array.IndexOf(Cp1252High, c);
            if(high < 0 && c is >= '\u0080' and <= '\u009F') high = c - 0x80;
            if(high < 0) return path;                       // a real non-Western character: it's already right
            bytes[i] = (byte)(0x80 + high);
        }
        try {
            return new System.Text.UTF8Encoding(false, true).GetString(bytes);
        } catch {
            return path;                                    // not UTF-8 after all
        }
    }

    // ---------------------------------------------------------------- picking parts on the body itself

    private readonly List<(Vector3 Model, SkinVertex Vertex)> pickScratch = new();
    private readonly List<(nint Who, SkinVertex? V, int HandSide, float Depth, float Distance, Vector2 Screen)> pickCandidates = new();
    // (picking: the nearest skin to the camera in each little square of the screen round the mouse - every skin point,
    // pickable or not - so a point hidden behind nearer skin (the far breast / cheek / thigh, the body behind an arm)
    // can't be picked through it)
    private readonly Dictionary<(int, int), float> pickDepths = new();

    /// <summary>Whether a character's skin for that part is known (then it's picked on the body, not by its circle).</summary>
    /// <summary>Their skin read, and none of it is this part (a flat chest: no breasts): nothing to grab there - not
    /// the circle round where the part's bones are. Only the parts that are skin (not ears, a tail, a prop).</summary>
    private bool SkinLacks(nint actor, ZoneKind kind) =>
        kind is ZoneKind.Breasts or ZoneKind.Butt or ZoneKind.Thighs or ZoneKind.Belly &&
        skins.TryGetValue(actor, out var cloud) && cloud.Done && cloud.Vertices.Count > 0 && !SkinCovers(actor, kind);

    private bool SkinCovers(nint actor, ZoneKind kind) {
        if(!skins.TryGetValue(actor, out var cloud) || !cloud.Done) return false;
        foreach(var v in cloud.Vertices) if(v.Kind == kind) return true;
        return false;
    }

    // (each one's tail as last read: kept while their skin's read again - an outfit / redraw - so a tail leash doesn't jump
    // to the throat and the tail's circles don't go meanwhile)
    private readonly ConcurrentDictionary<nint, bool> tailKnown = new();

    /// <summary>Whether they have a tail to take hold of: their skin read (asked for here if it isn't), and some of it
    /// follows the tail's bones. A tail hidden by a mod, or tail bones on a race without one (IVCS skeletons): none.
    /// Being read again: as it was last read.</summary>
    private bool HasTailMesh(nint actor) {
        if(actor == 0 || IsCompanion(actor)) return false;   // (a minion: no skin of ours)
        RequestSkin(actor);
        if(skins.TryGetValue(actor, out var cloud) && cloud.Done) {
            if(!tailKnown.TryGetValue(actor, out var was) || was != cloud.HasTail) tailKnown[actor] = cloud.HasTail;
            return cloud.HasTail;
        }
        return tailKnown.TryGetValue(actor, out var last) && last;
    }

    /// <summary>The part under the mouse, on the characters' real skin: of the skin points right under the mouse, the
    /// one nearest the camera - the surface you see, not the side facing away (by depth, and by each point's own facing
    /// unless it's on a two-sided sheet). Its character, part and side (-1: none, the penis).</summary>
    private const float PickThroughBody = 0.07f;     // (m: this far behind nearer skin - the body's other side: never picked)
    private const float PickFacesAway = -0.15f;      // (...nor skin turned this far from the camera: the cosine)
    private const float PickPointGap = 0.015f;       // (m: as far as nearer skin covers round each of its points, for that - up to
    private const int PickCoverSpan = 8;              //  this many squares)
    private const float PickHiddenBehind = 0.015f;   // (m: further back than nearer skin there by this - hidden)

    private readonly List<(nint Who, SkinCloud Cloud, Vector3 At, Quaternion Turn, Vector3 Scale, float Front, PickState State)> pickBodies = new();

    private const float PatchSize = 0.09f;   // (m: a patch is the skin following one bone within a cube this big, in that bone's space)

    /// <summary>A character's skin cut into patches (once per skin): each point's patch, each patch's middle and reach.</summary>
    private static void MakePatches(SkinCloud cloud) {
        var count = cloud.BoneNames.Count;
        var index = new Dictionary<(int, int, int, int), int>();
        var sums = new List<Vector3>();
        var members = new List<int>();
        var bones = new List<int>();
        var locals = new Vector3[cloud.Vertices.Count];
        for(var n = 0; n < cloud.Vertices.Count; n++) {
            var v = cloud.Vertices[n];
            v.MainBone = -1;
            var main = 0;
            for(var k = 1; k < v.Weights.Length && k < v.Bones.Length; k++) if(v.Weights[k] > v.Weights[main]) main = k;
            if(v.Bones.Length == 0 || v.Bones[main] < 0 || v.Bones[main] >= count) continue;
            var bone = v.Bones[main];
            if(!cloud.Rest.TryGetValue(cloud.BoneNames[bone], out var rest)) continue;
            var local = Vector3.Transform(v.Rest - rest.At, Quaternion.Inverse(rest.Turn));
            if(!float.IsFinite(local.X + local.Y + local.Z)) continue;
            locals[n] = local;
            var key = (bone, (int)MathF.Floor(local.X / PatchSize), (int)MathF.Floor(local.Y / PatchSize), (int)MathF.Floor(local.Z / PatchSize));
            if(!index.TryGetValue(key, out var patch)) { index[key] = patch = sums.Count; sums.Add(Vector3.Zero); members.Add(0); bones.Add(bone); }
            sums[patch] += local;
            members[patch]++;
            v.MainBone = patch;
        }
        var patches = new (int Bone, Vector3 Local, float Radius)[sums.Count];
        for(var p = 0; p < patches.Length; p++) patches[p] = (bones[p], sums[p] / Math.Max(members[p], 1), 0f);
        for(var n = 0; n < cloud.Vertices.Count; n++) {
            var p = cloud.Vertices[n].MainBone;
            if(p < 0) continue;
            var far = Vector3.Distance(locals[n], patches[p].Local);
            if(far > patches[p].Radius) patches[p].Radius = far;
        }
        // each patch's points; each bone's patches, and a ball round all of that bone's skin
        var points = new List<int>[patches.Length];
        var loose = new List<int>();
        for(var n = 0; n < cloud.Vertices.Count; n++) {
            var p = cloud.Vertices[n].MainBone;
            if(p < 0) loose.Add(n); else (points[p] ??= new List<int>()).Add(n);
        }
        var ofBone = new List<int>[count];
        var middles = new Vector3[count];
        var weights = new int[count];
        for(var p = 0; p < patches.Length; p++) {
            (ofBone[patches[p].Bone] ??= new List<int>()).Add(p);
            middles[patches[p].Bone] += patches[p].Local * members[p];
            weights[patches[p].Bone] += members[p];
        }
        var balls = new (Vector3 Local, float Radius)[count];
        for(var b = 0; b < count; b++) {
            if(weights[b] == 0) continue;
            var middle = middles[b] / weights[b];
            var reach = 0f;
            foreach(var p in ofBone[b]) reach = MathF.Max(reach, Vector3.Distance(patches[p].Local, middle) + patches[p].Radius);
            balls[b] = (middle, reach);
        }
        cloud.PatchPoints = Array.ConvertAll(points, list => list?.ToArray() ?? Array.Empty<int>());
        cloud.LoosePoints = loose.ToArray();
        cloud.BonePatches = Array.ConvertAll(ofBone, list => list?.ToArray() ?? Array.Empty<int>());
        cloud.BoneBalls = balls;
        cloud.PatchBoxes = Array.ConvertAll(cloud.PatchPoints, list => PatchBox(cloud, list));
        cloud.Patches = patches;
    }

    /// <summary>A patch's skin a hand can rest on: the box it's in at rest, and every bone that moves any of it.</summary>
    private static (Vector3 Middle, Vector3 Half, int[] Bones) PatchBox(SkinCloud cloud, int[] list) {
        Vector3 low = new(float.MaxValue), high = new(float.MinValue);
        var bones = new List<int>();
        foreach(var n in list) {
            var v = cloud.Vertices[n];
            if(!ZoneDef.Touchable(v.Kind) && !ZoneDef.GlidesOver(v.Kind)) continue;
            low = Vector3.Min(low, v.Rest);
            high = Vector3.Max(high, v.Rest);
            foreach(var bone in v.Bones) if(!bones.Contains(bone)) bones.Add(bone);
        }
        return bones.Count == 0 ? (Vector3.Zero, Vector3.Zero, Array.Empty<int>()) : ((low + high) / 2, (high - low) / 2, bones.ToArray());
    }

    /// <summary>One character's bones as they are now, for a pick: each asked for once, when it's first needed.</summary>
    private sealed class PickState {
        public bool[] Near = Array.Empty<bool>();
        public byte[] Known = Array.Empty<byte>();   // (0: not asked yet, 1: found, 2: not found)
        public Vector3[] At = Array.Empty<Vector3>(), Grow = Array.Empty<Vector3>();
        public Quaternion[] Turn = Array.Empty<Quaternion>(), RestUndo = Array.Empty<Quaternion>();
        public Matrix4x4[] Move = Array.Empty<Matrix4x4>();   // (from the rest pose to now, in one)
        public PickState(int bones, int patches) {
            Near = new bool[patches];
            Known = new byte[bones];
            At = new Vector3[bones]; Grow = new Vector3[bones];
            Turn = new Quaternion[bones]; RestUndo = new Quaternion[bones];
            Move = new Matrix4x4[bones];
        }
    }

    private bool PickBone(nint who, Body body, SkinCloud cloud, PickState state, int bone) {
        // Keep the per-weight lookup small enough to inline. Only the first use resolves a bone.
        var known = state.Known[bone];
        return known == 1 || (known == 0 && ResolvePickBone(who, body, cloud, state, bone));
    }

    private bool ResolvePickBone(nint who, Body body, SkinCloud cloud, PickState state, int bone) {
        state.Known[bone] = 2;
        var name = cloud.BoneNames[bone];
        if(!cloud.Rest.TryGetValue(name, out var rest) || !CurrentTransform(who, body, name, out var nowAt, out var nowTurn, out var nowScale)) return false;
        state.Known[bone] = 1;
        state.At[bone] = nowAt; state.Turn[bone] = nowTurn; state.RestUndo[bone] = Quaternion.Inverse(rest.Turn);
        state.Grow[bone] = new Vector3(nowScale.X / MathF.Max(rest.Scale.X, 1e-4f), nowScale.Y / MathF.Max(rest.Scale.Y, 1e-4f), nowScale.Z / MathF.Max(rest.Scale.Z, 1e-4f));
        state.RestUndo[bone] = Quaternion.Inverse(rest.Turn);
        state.Move[bone] = Matrix4x4.CreateTranslation(-rest.At) * Matrix4x4.CreateFromQuaternion(state.RestUndo[bone]) *
            Matrix4x4.CreateScale(state.Grow[bone]) * Matrix4x4.CreateFromQuaternion(nowTurn) * Matrix4x4.CreateTranslation(nowAt);
        return true;
    }

    /// <summary>The skin points of the patches near the mouse (and the ones in no patch), where they are now - worked
    /// out as SkinNow does, only those.</summary>
    private bool pickNoHair;

    private bool PickSkin(nint who, SkinCloud cloud, PickState state, List<(Vector3 Model, SkinVertex Vertex)> output) {
        output.Clear();
        var body = BodyFor(who);
        var noHair = pickNoHair || HairRefused(who);
        var lala = LalaGuard(who);
        void One(int n) {
            var v = cloud.Vertices[n];
            if(noHair && v.Area == TouchArea.Hair) return;   // (a kiss: the hair isn't there - the skin behind it is what's picked; or their hair's off)
            if(lala && (LalaOff(v.Kind) || v.Area == TouchArea.Hips)) return;   // (a Lalafell's - or yours one: not these)
            var sum = Vector3.Zero;
            var total = 0f;
            for(var k = 0; k < v.Bones.Length; k++) {
                var b = v.Bones[k];
                if(b < 0 || b >= state.Known.Length || !PickBone(who, body, cloud, state, b)) continue;
                sum += Vector3.Transform(v.Rest, state.Move[b]) * v.Weights[k];
                total += v.Weights[k];
            }
            if(total <= 0.01f) return;
            output.Add((sum / total, v));
        }
        for(var p = 0; p < state.Near.Length; p++) if(state.Near[p]) foreach(var n in cloud.PatchPoints[p]) One(n);
        foreach(var n in cloud.LoosePoints) One(n);
        return output.Count > 0;
    }

    // Positions already resolved every influence for this pick. Only candidates under
    // the cursor need normals. Keep the same transform and accumulation order.
    private static Vector3 PickFacing(SkinVertex v, PickState state) {
        var facing = Vector3.Zero;
        for(var k = 0; k < v.Bones.Length; k++) {
            var b = v.Bones[k];
            if((uint)b >= (uint)state.Known.Length || state.Known[b] != 1) continue;
            facing += Vector3.Transform(Vector3.Transform(v.RestNormal, state.RestUndo[b]), state.Turn[b]) * v.Weights[k];
        }
        return facing;
    }

    /// <summary>Which patches of a character's skin could be within <paramref name="within"/> pixels of the mouse:
    /// first each bone's ball (all its skin's in it) put on the screen - the mouse nowhere near it: none of its patches;
    /// then each patch's middle of the rest (moved as its bone is now), with a circle as wide as it reaches - and half
    /// again, and a little: the skin's pulled about by the bones beside its own too. What can't be told (a bone not
    /// found, behind the camera) counts as near.</summary>
    /// <returns>How near the camera the nearest of that skin could be (m) - 0 if it can't be told; float.MaxValue if
    /// none of it is near the mouse.</returns>
    private float PickBonesNear(nint who, SkinCloud cloud, Vector3 at, Quaternion turn, Vector3 scale, Vector2 mouse, Vector3 camera, float within, PickState state, ScreenProjection projection) {
        var front = float.MaxValue;
        var patches = cloud.Patches!;
        var near = state.Near;
        var body = BodyFor(who);
        var size = MathF.Max(scale.Y, 0.01f);
        // (0: not near, 1: near - how near the camera it could be in "depth", 2: can't be told)
        int Ball(int bone, Vector3 local, float radius, out float depth) {
            depth = 0;
            var grow = state.Grow[bone];
            var world = at + Vector3.Transform((state.At[bone] + Vector3.Transform(local * grow, state.Turn[bone])) * scale, turn);
            if(!projection.TryProject(world, out var screen, out _)) return 2;
            var grown = MathF.Max(1f, MathF.Max(MathF.Abs(grow.X), MathF.Max(MathF.Abs(grow.Y), MathF.Abs(grow.Z))));
            var round = (radius * 1.5f * grown + 0.03f) * size;
            var sideways = SafeNormal(Vector3.Cross(SafeNormal(world - camera, Vector3.UnitZ), Vector3.UnitY), Vector3.UnitX);
            if(!projection.TryProject(world + sideways * round, out var edge, out _)) return 2;
            if(Vector2.Distance(mouse, screen) > Vector2.Distance(screen, edge) + within) return 0;
            depth = MathF.Max(Vector3.Distance(camera, world) - round, 0);
            return 1;
        }
        for(var bone = 0; bone < cloud.BonePatches.Length; bone++) {
            var own = cloud.BonePatches[bone];
            if(own.Length == 0) continue;
            if(!PickBone(who, body, cloud, state, bone)) { front = 0; foreach(var p in own) near[p] = true; continue; }
            var whole = Ball(bone, cloud.BoneBalls[bone].Local, cloud.BoneBalls[bone].Radius, out _);
            if(whole == 0) continue;   // (none of this bone's skin: its patches stay not near)
            foreach(var p in own) {
                var depth = 0f;
                var one = whole == 2 ? 2 : Ball(bone, patches[p].Local, patches[p].Radius, out depth);
                if(one == 0) continue;
                near[p] = true;
                front = one == 2 ? 0 : MathF.Min(front, depth);
            }
        }
        if(cloud.LoosePoints.Length > 0) front = 0;   // (points in no patch: looked at whatever)
        return front;
    }

    private const float SlideOntoArm = 1.5f;   // (sliding on yourself, over the shoulder onto your other arm: this far at once, in upper arm lengths)
    private const float SlideOffBelow = 0.25f;  // (...from no lower than this under the shoulder's joint, in the same)
    private const float SlideByShoulder = 0.5f; // (...this near that joint, that arm counts from there on wherever nothing else is under the mouse)
    private const float SlideOntoHeld = 0.5f;   // (...onto your other arm while its hand holds you too: this far at once, however it got there)
    private const float PickNearYou = 5f;   // (m from your character - further with a bigger one: nobody further off can be picked)

    /// <summary>Who's near enough to you to be picked: yourself always, others within PickNearYou. Everyone, if where you
    /// are isn't known.</summary>
    private readonly record struct Nearby(nint Self, Vector3? At, float Reach) {
        public bool Has(nint who) => who == Self || At is not { } at || Vector3.DistanceSquared(ActorAt(who), at) <= Reach * Reach;
    }

    private Nearby NearYou() {
        var self = SelfActor()?.Address ?? 0;
        return self != 0 && Root(self, out var at, out _, out var scale) ? new(self, at, PickNearYou * MathF.Max(scale.Y, 1f)) : new(self, null, 0);
    }

    private const float PickUnderCursor = 9f;   // (px: skin this near the cursor is what's under it - the nearest of it to the camera is picked)
    private static readonly string[] OnScreenBones = { "j_kao", "j_sebo_c", "j_kosi", "j_te_l", "j_te_r", "j_asi_c_l", "j_asi_c_r", "j_asi_d_l", "j_asi_d_r" };

    /// <summary>Whether any of their body's main bones (head, chest, hips, hands, knees, feet) is on the screen.</summary>
    private bool BodyOnScreen(nint who, Vector3 at, Quaternion turn, Vector3 scale) {
        var body = BodyFor(who);
        var view = ImGui.GetMainViewport();
        Vector2 from = view.Pos - new Vector2(50), to = view.Pos + view.Size + new Vector2(50);
        var any = false;
        foreach(var bone in OnScreenBones) {
            if(!ModelPoint(who, body, bone, out var model)) continue;
            any = true;
            if(GameGui.WorldToScreen(at + Vector3.Transform(model * scale, turn), out var screen) &&
               screen.X >= from.X && screen.Y >= from.Y && screen.X <= to.X && screen.Y <= to.Y) return true;
        }
        return !any;   // (no bones to tell by: looked at as ever)
    }   // (metres from your character: further off, their skin isn't picked under the mouse)
    private long pickPatchesAll, pickPatchesNear;
    private long pickPointsSeen, pickBodiesSeen, pickCalls;   // (for the timing log: how much a pick looks at)

    /// <summary>The hand whose button is pressed now (0 left, 1 right - as a press takes it, Interaction.cs); none: -1.</summary>
    private int PickHandNow => handClicked[1] || (handDown[1] && !handDown[0]) ? 1 : handClicked[0] || handDown[0] ? 0 : -1;

    private bool MeshPick(Vector2 mouse, Vector3 camera, IEnumerable<nint> actors, out nint actor, out ZoneKind kind, out int side, out int vertex,
        int? hand = null) {
        actor = 0; kind = default; side = -1; vertex = -1;
        if(!ScreenProjection.TryGet(out var projection)) return false;
        var pickHand = hand ?? PickHandNow;
        pickCalls++;
        // every skin point near the mouse; the front layer is the ones within a few cm of the nearest to the camera
        // (the far side of an arm / thigh / the body is further back than that); of those, the one nearest the mouse
        var wide = Math.Clamp(config.PickDistance, 2f, 200f) * UiScale;
        pickCandidates.Clear();
        pickDepths.Clear();
        var cell = 7f * UiScale;
        var coverNearest = float.MaxValue;
        void Cover(Vector2 screen, float depth) {
            var key = ((int)MathF.Floor(screen.X / cell), (int)MathF.Floor(screen.Y / cell));
            if(!pickDepths.TryGetValue(key, out var was) || depth < was) pickDepths[key] = depth;
            coverNearest = MathF.Min(coverNearest, depth);
        }
        var focal = 0f;   // (pixels a metre at a metre from the camera: from the first point put on the screen)
        var nearestDepth = float.MaxValue;
        var under = PickUnderCursor * UiScale;
        var nearestUnder = float.MaxValue;   // (the nearest to the camera of the skin right under the cursor, found so far)
        // whose skin could be under the mouse, and how near the camera the nearest of it could be - then looked at
        // nearest first: once one's skin is found there, in front of anything the ones behind could have, those aren't
        // looked at at all (the one in front is the one picked - two close together cost one, not two)
        pickBodies.Clear();
        // (only those near you: in a crowd, everyone on the screen near the mouse was looked at - the skin of thirty bodies,
        // a pick at a time. Yourself always; others within this far of you)
        var near = NearYou();
        var pickSelf = near.Self;
        // (a hand resting on the skin, sliding with the mouse: neither of your arms is under the mouse for it, nor in the way.
        // Its own: on top of your own head it's in front, and the hand slid onto it and chased itself. Your other one, hanging
        // at your waist or moving in front of the spot: the hand hopped onto it and back. That one counts once the hand has
        // been on it, and where it gets onto it over the skin: down from the shoulder - or that hand lies on you, and it slides into it)
        var stroking = press is { Grabbing: true, Touch.Releasing: false };
        var slidesFree = stroking && SlidesFree(press!.Target.Actor);
        int strokedArm = -1, armAhead = -1, armHeld = -1;
        Vector3 heldFrom = default;   // (...from where the hand is now, model space, and how far)
        var heldReach = 0f;
        var armFrom = Vector3.Zero;   // (...that arm's shoulder joint, rest pose)
        var armReach = 0f;            // (...and how far down from it the arm counts)
        if(stroking && press!.Target.Actor == pickSelf && press.Touch is { } stroke && stroke.ClickedVertex >= 0 && skins.TryGetValue(pickSelf, out var strokedSkin) &&
           strokedSkin == stroke.ClickedCloud && stroke.ClickedVertex < strokedSkin.Vertices.Count) {
            var on = strokedSkin.Vertices[stroke.ClickedVertex];
            if(ArmOrHandSide(on.PartBone) is var onArm && onArm == 1 - stroke.Side) press.Arm = onArm;
            strokedArm = press.Arm;
            if(strokedArm < 0 && strokedSkin.Rest.TryGetValue($"j_ude_a_{SideName[1 - stroke.Side]}", out var upper) && strokedSkin.Rest.TryGetValue($"j_ude_b_{SideName[1 - stroke.Side]}", out var lower)) {
                var armLong = Vector3.Distance(upper.At, lower.At);
                press.ByShoulder |= Vector3.Distance(on.Rest, upper.At) < armLong * SlideByShoulder;
                unsafe {
                    var pose = Pose(pickSelf, out _);
                    if(handsOwn[1 - stroke.Side] is { Releasing: false } held && held.Actor == pickSelf && pose != null && SkinPointNow(BodyFor(pickSelf), pose, strokedSkin, on, out heldFrom, out _))
                        (armHeld, heldReach) = (1 - stroke.Side, armLong * SlideOntoHeld);
                }
                // (from the shoulder only: off the ribs a hanging arm's a hop through the air, however near)
                if(on.Rest.Y > upper.At.Y - armLong * SlideOffBelow) {
                    armAhead = 1 - stroke.Side;
                    armFrom = upper.At;
                    armReach = armLong * SlideOntoArm - Vector3.Distance(on.Rest, upper.At);
                }
            }
        }
        foreach(var who in actors) {
            if(!near.Has(who)) continue;
            RequestSkin(who);
            if(!skins.TryGetValue(who, out var cloud) || !cloud.Done || !Root(who, out var at, out var turn, out var scale)) continue;
            // (nowhere near the mouse: not looked at at all - every one of their skin points worked out and put on the
            // screen, for everyone in reach, was most of what a held grab key cost in a crowd. All of a body's within
            // this far of its hips, whatever its pose; hips or that edge off the screen - a close-up: looked at as ever)
            // (off the screen altogether - behind the camera, or out to the side: none of their body's main bones on it -
            // not looked at)
            if(who != pickSelf && !BodyOnScreen(who, at, turn, scale)) continue;
            if(ModelPoint(who, BodyFor(who), "j_kosi", out var hipsModel)) {
                var hips = at + Vector3.Transform(hipsModel * scale, turn);
                var around = 1.7f * MathF.Max(scale.Y, 0.3f);
                var sideways = SafeNormal(Vector3.Cross(SafeNormal(hips - camera, Vector3.UnitZ), Vector3.UnitY), Vector3.UnitX);
                if(projection.TryProject(hips, out var hipsScreen) && projection.TryProject(hips + sideways * around, out var edgeScreen) &&
                   Vector2.Distance(mouse, hipsScreen) > Vector2.Distance(hipsScreen, edgeScreen) + wide + cell * 2) continue;
            }
            // (and of the one under the mouse, only the skin round the bones that are near it: each bone on the screen
            // with how far its skin reaches from it - the rest of the body's points not worked out at all)
            if(cloud.Patches == null) MakePatches(cloud);
            // (its working lists kept with the skin - one skin per character - and only cleared: not made anew each frame)
            var state = cloud.PickScratch;
            if(state == null || state.Known.Length != cloud.BoneNames.Count || state.Near.Length != cloud.Patches!.Length)
                cloud.PickScratch = state = new PickState(cloud.BoneNames.Count, cloud.Patches!.Length);
            else { Array.Clear(state.Known); Array.Clear(state.Near); }
            float front;
            using(Time("pick: bones")) front = PickBonesNear(who, cloud, at, turn, scale, mouse, camera, wide + cell * 2, state, projection);
            // (someone else's hands, to hold them: not by their bones' skin - looked at whatever)
            if(HoldsHandsWith(who) && SelfActor() is { } holder && who != holder.Address) front = 0;
            if(front == float.MaxValue) continue;
            pickBodies.Add((who, cloud, at, turn, scale, front, state));
        }
        pickBodies.Sort((a, b) => a.Front.CompareTo(b.Front));
        foreach(var (who, cloud, at, turn, scale, front, state) in pickBodies) {
            // (all this one could have is behind the skin found right under the cursor already: not it - skin in front a
            // little way off the cursor doesn't rule out the one under it)
            if(front > nearestUnder + 0.05f) break;
            var firstCandidate = pickCandidates.Count;
            pickBodiesSeen++;
            pickPatchesAll += state.Near.Length;
            foreach(var isNear in state.Near) if(isNear) pickPatchesNear++;
            bool any;
            using(Time("pick: skin")) any = PickSkin(who, cloud, state, pickScratch);
            if(!any) continue;
            pickPointsSeen += pickScratch.Count;
            using var onScreen = Time("pick: on screen");
            // (your own arm and hand: not there to that hand's own button - what's under it is, so the same hand can be put
            // again where it already lies, and never takes itself. Hanging idle in front of the spot too: the press went to
            // that arm, which its own hand can't hold, and nothing was grabbed. To the other hand's button, and with none
            // pressed, it's there: your other hand can take it. It was gone to both)
            var ownBody = who == pickSelf;
            var resting = ownBody && !stroking ? LeanArms(who) : 0;
            // (/slappy hand demo: an upright wall through the hips, turned to the camera - only the skin on the camera's side)
            var wallOn = false;
            Vector3 wallAt = default, wallWay = default;
            if(handDemoPick >= 2) wallOn = HandDemoWall(who, at, turn, scale, camera, out wallAt, out wallWay, out _, out _);
            for(var i = 0; i < pickScratch.Count; i++) {
                var (model, point) = pickScratch[i];
                var partKind = point.Kind;
                if(!ownBody && point.ArmEnd) continue;   // (someone else's hands: PickHands)
                // (an arm of yours that lies on a table, a wall: that's what's taken hold of there, not the arm - SurfaceHands.cs)
                if(ownBody && resting != 0 && ArmOrHandSide(point.PartBone) is var rests and >= 0 && (resting >> rests & 1) != 0) continue;
                if(ownBody && (pickHand >= 0 || stroking) && ArmOrHandSide(point.PartBone) is var limb and >= 0 &&
                    (limb == pickHand || (stroking && limb != strokedArm && !(limb == armAhead && Vector3.Distance(point.Rest, armFrom) < armReach) &&
                     !(limb == armHeld && Vector3.Distance(model, heldFrom) < heldReach)))) continue;
                // (nor their ears or tail to a hand sliding over the rest of them: it goes on under one, instead of stopping there)
                if(slidesFree && who == press!.Target.Actor && partKind is ZoneKind.Ears or ZoneKind.Tail) continue;
                // (put on the screen once: near the mouse or not at all)
                var world = at + Vector3.Transform(model * scale, turn);
                if(!projection.TryProject(world, out var screen)) continue;
                var distance = Vector2.Distance(mouse, screen);
                if(distance >= wide + cell * 2) continue;
                var depth = Vector3.Distance(camera, world);
                if(focal == 0 && projection.TryProject(world + SafeNormal(Vector3.Cross(world - camera, Vector3.UnitY), Vector3.UnitX) * 0.1f, out var aside))
                    focal = MathF.Max(Vector2.Distance(aside, screen) * 10 * depth, 1e-3f);
                // (every point near the mouse covers what's behind it - pickable or not)
                Cover(screen, depth);
                if(distance >= wide) continue;
                // (skin facing away from the camera - the body's far side: never under the mouse. Up close the near side's
                // points are far apart on the screen: none right by the cursor to cover a far one that is, and a hand
                // slid over the tummy jumped to the back. Not the thin parts - hair, ears, a tail are seen from both sides)
                // (the wall's for the torso: your own arms hang a little behind it, seen from the front, and couldn't be picked at all)
                if(wallOn && Vector3.Dot(world - wallAt, wallWay) < -0.02f * MathF.Max(scale.Y, 0.3f) && !(ownBody && ArmOrHandSide(point.PartBone) >= 0)) continue;
                if(handDemoPick is 0 or 3 && partKind is not (ZoneKind.Hair or ZoneKind.Ears or ZoneKind.Tail) && point.Area != TouchArea.Hair) {
                    var facingModel = PickFacing(point, state);
                    if(facingModel != Vector3.Zero &&
                       Vector3.Dot(SafeNormal(Vector3.Transform(facingModel, turn), Vector3.Zero), SafeNormal(camera - world, Vector3.Zero)) < -0.15f) continue;
                }
                // (a kiss: anywhere on the skin - the face, the belly, all of it; a hand: only the parts and the touch zones)
                if(!pickNoHair) {
                    var touch = config.UseHands && (ZoneDef.Touchable(partKind) || (stroking && who == press!.Target.Actor && ZoneDef.GlidesOver(partKind) && config.ZoneOn(partKind)));
                    // (the hair: its locks taken anywhere on it - hands or not)
                    var hairLock = point.Area == TouchArea.Hair && config.ZoneOn(ZoneKind.Hair);
                    if(!touch && !hairLock && (partKind is ZoneKind.Body or ZoneKind.Skin || !config.ZoneOn(partKind))) continue;
                    // (anywhere on the skin a hand can rest - the arms, the face, the hands, all of it; the belly's its own part)
                    if(partKind == ZoneKind.Belly) continue;
                }
                nearestDepth = MathF.Min(nearestDepth, depth);
                pickCandidates.Add((who, point, -1, depth, distance, screen));
            }
            // someone else's hands: picked too - grabbed at the wrist (holding hands is the hold hands key's only)
            if(SelfActor() is { } me && who != me.Address) PickHands(who, cloud, at, turn, scale, mouse, camera, wide, ref nearestDepth);
            for(var c = firstCandidate; c < pickCandidates.Count; c++)
                if(pickCandidates[c].Distance < under) nearestUnder = MathF.Min(nearestUnder, pickCandidates[c].Depth);
        }
        // (hands: they cover what's behind them too)
        foreach(var c in pickCandidates) if(c.V == null) Cover(c.Screen, c.Depth);
        // hidden: nearer skin a little in front of it right there (its square or the ones round it) - by more than a
        // finger's thickness, as two sides of a part are
        // (the body's far side: as far round as the near side's points are apart on the screen - up close that's many squares,
        // and the back showed through the gaps in the belly)
        bool Hidden(Vector2 screen, float depth, float behind = PickHiddenBehind) {
            var kx = (int)MathF.Floor(screen.X / cell);
            var ky = (int)MathF.Floor(screen.Y / cell);
            var span = behind >= PickThroughBody && focal > 0 && coverNearest < float.MaxValue
                ? Math.Clamp((int)MathF.Ceiling(focal * PickPointGap / MathF.Max(coverNearest, 0.05f) / cell), 1, PickCoverSpan) : 1;
            for(var dx = -span; dx <= span; dx++)
                for(var dy = -span; dy <= span; dy++)
                    if(pickDepths.TryGetValue((kx + dx, ky + dy), out var front) && front < depth - behind &&
                       (dx * dx + dy * dy <= 2 || MathF.Sqrt(dx * dx + dy * dy) * cell <= focal * PickPointGap / front + cell)) return true;
            return false;
        }
        // (facing away from you: the far side of a body, seen through a gap between the near side's points - up close those are wide
        // apart, and a hand rubbing the belly went round to the back. Looked at only for one that'd be picked)
        bool Faces(nint who, SkinVertex? v) {
            if(v == null || v.TwoSided || !skins.TryGetValue(who, out var cloud) || !Root(who, out var at, out var turn, out var scale)) return true;
            unsafe {
                var pose = Pose(who, out _);
                if(pose == null || !SkinPointNow(BodyFor(who), pose, cloud, v, out var model, out var normal) || normal == Vector3.Zero) return true;
                return Vector3.Dot(Vector3.Transform(normal, turn), SafeNormal(camera - (at + Vector3.Transform(model * scale, turn)), Vector3.Zero)) > PickFacesAway;
            }
        }
        (nint Who, SkinVertex? V, int HandSide)? pick = null;
        // right under the cursor: the nearest to the camera of the skin there - what you see at that spot (not the most
        // forward skin anywhere round it: your own shoulder, an arm in front, a breast's tip a few cm off took the pick)
        // - but not one the whole body's in front of right by it (the far side, where the near side has no point this close)
        var bestDepth = float.MaxValue;
        foreach(var (who, v, handSide, depth, distance, screen) in pickCandidates)
            if(distance < under && depth < bestDepth && !Hidden(screen, depth, PickThroughBody) && Faces(who, v)) { bestDepth = depth; pick = (who, v, handSide); }
        // none that close: of the skin near it, the front layer's nearest to the mouse
        var bestDistance = float.MaxValue;
        if(pick == null)
            foreach(var (who, v, handSide, depth, distance, screen) in pickCandidates)
                if(depth <= nearestDepth + 0.035f && distance < bestDistance && !Hidden(screen, depth) && Faces(who, v)) { bestDistance = distance; pick = (who, v, handSide); }
        // (all of them hidden - something just in front of every one: the nearest to the camera, as before - but not one
        // the whole body's in front of: the breasts from behind aren't under the mouse on the back)
        if(pick == null)
            foreach(var (who, v, handSide, depth, distance, screen) in pickCandidates)
                if(depth <= nearestDepth + 0.035f && distance < bestDistance && !Hidden(screen, depth, PickThroughBody) && Faces(who, v)) { bestDistance = distance; pick = (who, v, handSide); }
        if(pick is not { } found) {
            // (nothing there but the arm whose shoulder it came over, your chest in front of the way down it: that arm)
            if(!stroking || strokedArm >= 0 || !press!.ByShoulder) return false;
            press.Arm = 1 - press.Touch!.Side;
            if(MeshPick(mouse, camera, actors, out actor, out kind, out side, out vertex)) return true;
            press.Arm = -1;
            return false;
        }
        actor = found.Who;
        if(found.V == null) { kind = ZoneKind.Hand; side = found.HandSide; return true; }
        kind = found.V.Kind;
        vertex = found.V.Index;
        var bone = found.V.PartBone;
        side = bone.EndsWith("_l", StringComparison.Ordinal) ? 0 : bone.EndsWith("_r", StringComparison.Ordinal) ? 1 : -1;
        return true;
    }

    /// <summary>Whether a point's no skin to a hand on that spot: the end of an arm the spot isn't on (your hand hanging by your thigh, your
    /// other one resting next to it).</summary>
    private static bool ArmApart(SkinVertex v, SkinVertex? spot) => v.ArmEnd && (spot == null || ArmOrHandSide(spot.PartBone) != ArmOrHandSide(v.PartBone));

    /// <summary>Picking: someone's hand skin points near the mouse (as candidates, like the body's).</summary>
    private unsafe void PickHands(nint who, SkinCloud cloud, Vector3 at, Quaternion turn, Vector3 scale, Vector2 mouse, Vector3 camera, float wide, ref float nearestDepth) {
        var pose = Pose(who, out _);
        if(pose == null) return;
        var body = BodyFor(who);
        for(var side = 0; side < 2; side++) {
            var list = cloud.Hand[side];
            // no hand points (a glove too rough to read as a hand): its bones stand in - the palm and the fingers
            if(list.Count == 0) {
                var sn = side == 0 ? "l" : "r";
                foreach(var bone in new[] { $"j_te_{sn}", $"j_hito_a_{sn}", $"j_naka_a_{sn}", $"j_kusu_a_{sn}", $"j_ko_a_{sn}", $"j_oya_b_{sn}",
                             $"j_hito_b_{sn}", $"j_naka_b_{sn}", $"j_kusu_b_{sn}", $"j_ko_b_{sn}" }) {
                    if(!Read(pose, BoneIndex(body, pose, bone), out var model, out _)) continue;
                    var world = at + Vector3.Transform(model * scale, turn);
                    if(!GameGui.WorldToScreen(world, out var screen)) continue;
                    var distance = Vector2.Distance(mouse, screen);
                    if(distance >= wide) continue;
                    var depth = Vector3.Distance(camera, world);
                    nearestDepth = MathF.Min(nearestDepth, depth);
                    pickCandidates.Add((who, null, side, depth, distance, screen));
                }
                continue;
            }
            var step = Math.Max(1, list.Count / 120);
            for(var i = 0; i < list.Count; i += step) {
                if(!HandPointNow(body, pose, list[i], out var model, out _)) continue;
                var world = at + Vector3.Transform(model * scale, turn);
                if(!GameGui.WorldToScreen(world, out var screen)) continue;
                var distance = Vector2.Distance(mouse, screen);
                if(distance >= wide) continue;
                var depth = Vector3.Distance(camera, world);
                nearestDepth = MathF.Min(nearestDepth, depth);
                pickCandidates.Add((who, null, side, depth, distance, screen));
            }
        }
    }

    /// <summary>Someone's hand as a target (to hold it): their palm, now.</summary>
    private unsafe bool HandTarget(nint actor, int side, out Target target) {
        target = default;
        if(side < 0) return false;
        var pose = Pose(actor, out _);
        if(pose == null || !Root(actor, out var at, out var turn, out var scale)) return false;
        var body = BodyFor(actor);
        var s = side == 0 ? "l" : "r";
        if(!Read(pose, BoneIndex(body, pose, $"j_te_{s}"), out var wrist, out _) || !Read(pose, BoneIndex(body, pose, $"j_naka_a_{s}"), out var middle, out _)) return false;
        var world = at + Vector3.Transform(Vector3.Lerp(wrist, middle, 0.6f) * scale, turn);
        if(!GameGui.WorldToScreen(world, out var screen)) return false;
        target = new Target(actor, ZoneDef.HandZone(side), world, screen, 10 * UiScale,
            Vector3.UnitZ, Vector3.UnitZ, 1f, turn, scale, Vector3.Zero, Vector3.UnitY);
        return true;
    }

    /// <summary>A spot on a character's skin as a target (the "anywhere on the body" zone): where it is now, its facing.</summary>
    private readonly Dictionary<(SkinCloud Cloud, int Side), int> wristSkin = new();

    /// <summary>The skin point at someone's wrist (the hand's own skin isn't one a hand rests on): nearest the hand's
    /// joint in the rest pose - found once a body. -1: none.</summary>
    private int WristSkin(SkinCloud cloud, int side) {
        if(wristSkin.TryGetValue((cloud, side), out var known)) return known;
        var best = -1;
        if(cloud.Rest.TryGetValue(side == 0 ? "j_te_l" : "j_te_r", out var wrist)) {
            var nearest = float.MaxValue;
            for(var i = 0; i < cloud.Vertices.Count; i++) {
                if(cloud.Vertices[i].ArmEnd) continue;
                var d = Vector3.DistanceSquared(cloud.Vertices[i].Rest, wrist.At);
                if(d < nearest) { nearest = d; best = i; }
            }
        }
        if(wristSkin.Count > 64) wristSkin.Clear();
        return wristSkin[(cloud, side)] = best;
    }

    private unsafe bool SkinTarget(nint actor, int vertex, out Target target) {
        target = default;
        if(!skins.TryGetValue(actor, out var cloud) || !cloud.Done || vertex < 0 || vertex >= cloud.Vertices.Count) return false;
        var pose = Pose(actor, out _);
        if(pose == null || !Root(actor, out var at, out var turn, out var scale)) return false;
        if(!SkinPointNow(BodyFor(actor), pose, cloud, cloud.Vertices[vertex], out var model, out var normal)) return false;
        var world = at + Vector3.Transform(model * scale, turn);
        if(!GameGui.WorldToScreen(world, out var screen)) return false;
        var outward = SafeNormal(normal, Vector3.UnitZ);
        target = new Target(actor, ZoneDef.SkinZone, world, screen, 8 * UiScale,
            outward, outward, 1f, turn, scale, Vector3.Zero, Vector3.UnitY);
        return true;
    }

    /// <summary>Which of these points have another of their part close behind them that faces the other way (in front of it, it's the
    /// other side of a fold): their own facing can't tell which of the two is the outside.</summary>
    private static void MarkLined(List<SkinVertex> marked, int from, List<SkinVertex> all) {
        const float behind = 0.006f;
        var cubes = new Dictionary<long, List<SkinVertex>>();
        foreach(var v in all) {
            var key = CubeKey(v.Rest, behind);
            if(!cubes.TryGetValue(key, out var there)) cubes[key] = there = new List<SkinVertex>();
            there.Add(v);
        }
        for(var i = from; i < marked.Count; i++) {
            var v = marked[i];
            for(var n = 0; n < 27 && !v.Lined; n++) {
                var beside = v.Rest + new Vector3(n % 3 - 1, n / 3 % 3 - 1, n / 9 - 1) * behind;
                if(!cubes.TryGetValue(CubeKey(beside, behind), out var there)) continue;
                foreach(var other in there) {
                    var to = other.Rest - v.Rest;
                    if(to.LengthSquared() > behind * behind || Vector3.Dot(other.RestNormal, v.RestNormal) > -0.5f || Vector3.Dot(to, v.RestNormal) > 0.0005f) continue;
                    v.Lined = true;
                    break;
                }
            }
        }
    }

    /// <summary>The cube of this size a point at rest is in, as one number (SkinCloud.Worn, RestGrid).</summary>
    private static long CubeKey(Vector3 rest, float size) =>
        CubeKey((long)MathF.Floor(rest.X / size), (long)MathF.Floor(rest.Y / size), (long)MathF.Floor(rest.Z / size));

    private static long CubeKey(long x, long y, long z) =>
        (((x + (1 << 20)) & 0x1FFFFF) << 42) | (((y + (1 << 20)) & 0x1FFFFF) << 21) | ((z + (1 << 20)) & 0x1FFFFF);

    private const float RestGridSize = 0.025f;   // (m: the furthest anything's looked for round a spot - the 27 cubes round it hold it all)

    /// <summary>The points by RestGridSize cube at rest (made once, with them).</summary>
    private static Dictionary<long, List<int>> MakeRestGrid(SkinCloud cloud) {
        var grid = new Dictionary<long, List<int>>(cloud.Vertices.Count / 4);
        for(var i = 0; i < cloud.Vertices.Count; i++) {
            var key = CubeKey(cloud.Vertices[i].Rest, RestGridSize);
            if(!grid.TryGetValue(key, out var cube)) grid[key] = cube = new List<int>();
            cube.Add(i);
        }
        return grid;
    }

    /// <summary>The points in the 27 RestGridSize cubes round a spot at rest (all within RestGridSize of it among them).</summary>
    private static IEnumerable<int> RestNear(SkinCloud cloud, Vector3 rest) {
        if(cloud.RestGrid is not { } grid) yield break;
        var (x, y, z) = ((long)MathF.Floor(rest.X / RestGridSize), (long)MathF.Floor(rest.Y / RestGridSize), (long)MathF.Floor(rest.Z / RestGridSize));
        for(var dx = -1; dx <= 1; dx++)
            for(var dy = -1; dy <= 1; dy++)
                for(var dz = -1; dz <= 1; dz++)
                    if(grid.TryGetValue(CubeKey(x + dx, y + dy, z + dz), out var cube)) foreach(var i in cube) yield return i;
    }

    private static readonly System.Text.RegularExpressions.Regex FaceSkinMaterial =
        new(@"mt_c\d{4}f\d{4}", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>The body's or face's own skin material - the body's as partial undress tells it (SkinMaterial:
    /// mt_c0201b0001_a, a body mod's mt_c0201b0001_bibo...), and a face's (mt_c1801f0001_fac_a...) - not a worn piece's own
    /// material, even in the same model. Ears, tails and hair have their own letters (z, t, h): not this.</summary>
    private static bool IsSkinMaterial(string material) => SkinMaterial.IsMatch(material) || FaceSkinMaterial.IsMatch(material);

    /// <summary>Where a point of a reading of someone's skin sits on their body at rest - for cum still on it to be put
    /// back after the body's read again (not Known: that reading's gone).</summary>
    private KeptAnchor SkinAnchorOf(nint actor, int read, int vertex) =>
        skins.TryGetValue(actor, out var cloud) && cloud.Done && cloud.Read == read ? KeptAnchorOf(cloud, vertex) : default;

    /// <summary>(The bone update) a point of cum still on someone's skin (not kept yet), their body read again since:
    /// put on the new reading from where it sat at rest. False: no place on it (nothing that near, or something worn
    /// over it now) - let it go. True with nothing changed: the same reading, or none to put it on yet.</summary>
    private bool SkinPointStill(nint actor, ref int read, ref int vertex, ref int[] around, KeptAnchor anchor) {
        // (no reading of it at all - gone, or just being swapped for a new one - or not read yet: as it was)
        if(!skins.TryGetValue(actor, out var cloud) || !cloud.Done || cloud.Read == read || cloud.Vertices.Count == 0 || cloud.RestGrid == null) return true;
        vertex = KeptPlace(cloud, anchor, out _);
        around = SkinAround(cloud, vertex);
        read = cloud.Read;
        return vertex >= 0;
    }

    /// <summary>...<paramref name="own"/>: the place it's at between the points - on with it while the clothes are the same.</summary>
    private bool SkinPointStill(nint actor, ref int read, ref int vertex, ref int[] around, KeptAnchor anchor, ref OwnPoint? own) {
        var was = read;
        var still = SkinPointStill(actor, ref read, ref vertex, ref around, anchor);
        if(read != was) own = skins.TryGetValue(actor, out var cloud) ? own?.In(cloud) : null;
        return still;
    }

    /// <summary>A nail material (long nails, claws): on the finger, but not its skin.</summary>
    private static bool IsNailMaterial(string material) {
        var name = System.IO.Path.GetFileName(material).ToLowerInvariant();
        return name.Contains("nail") || name.Contains("tsume") || name.Contains("claw") || name.Contains("-mani") || name.Contains("_mani");
    }

    /// <summary>A hand skin point, blended over every bone it's weighted to (reshaped for the race first).</summary>
    private static HandPoint? HandPointOf(SkinCloud cloud, string[] meshBones, MdlReader.Slots slots, MdlReader.SlotWeights weights, int n, string top, Vector3 p,
        Func<string, RaceDeformer.Affine>? reshape) {
        var bones = new List<string>();
        var ws = new List<float>();
        for(var k = 0; k < n; k++) {
            if(weights[k] <= 0 || slots[k] >= meshBones.Length) continue;
            var bone = meshBones[slots[k]];
            if(!cloud.Rest.ContainsKey(bone)) continue;
            var at = bones.IndexOf(bone);
            if(at >= 0) { ws[at] += weights[k]; continue; }
            bones.Add(bone);
            ws.Add(weights[k]);
        }
        if(bones.Count == 0) return null;
        var total = 0f;
        foreach(var w in ws) total += w;
        var pos = Vector3.Zero;
        for(var k = 0; k < bones.Count; k++) {
            ws[k] /= total;
            pos += (reshape != null ? reshape(bones[k]).Apply(p) : p) * ws[k];
        }
        var locals = new Vector3[bones.Count];
        for(var k = 0; k < bones.Count; k++) {
            var rest = cloud.Rest[bones[k]];
            locals[k] = Vector3.Transform(pos - rest.At, Quaternion.Inverse(rest.Turn));
        }
        return new HandPoint { Top = top, Bones = bones.ToArray(), Locals = locals, Weights = ws.ToArray(), Rest = pos };
    }

    /// <summary>A point past the end of the finger (a long nail sticking out, even in the skin's own material).</summary>
    private static bool PastFingertip(SkinCloud cloud, HandPoint hp) {
        if(!hp.Top.StartsWith("iv_", StringComparison.Ordinal)) return false;    // (only the tip bones: iv_hito_c_l...)
        var parts = hp.Top.Split('_');
        if(parts.Length < 4) return false;
        var middle = $"j_{parts[1]}_b_{parts[3]}";
        if(!cloud.Rest.TryGetValue(hp.Top, out var tip) || !cloud.Rest.TryGetValue(middle, out var mid)) return false;
        var bone = tip.At - mid.At;
        var length = bone.Length();
        if(length < 1e-4f) return false;
        // the last bit of the finger is about as long as the middle one: anything well past that is nail
        return Vector3.Dot(hp.Rest - tip.At, bone / length) > length * 0.95f;
    }

    /// <summary>A hand point where it is with the bones as they are (model space).</summary>
    private static unsafe bool HandPointNow(Body body, hkaPose* pose, HandPoint hp, out Vector3 at, out int topIndex, float grow = 1) {
        at = Vector3.Zero; topIndex = -1;
        var total = 0f;
        var slots = hp.Slots(BoneNames(body, pose), out var top);
        for(var k = 0; k < slots.Length; k++) {
            var index = slots[k];
            if(!Read(pose, index, out var boneAt, out var turn)) continue;
            if(index == top) topIndex = index;
            at += (boneAt + Vector3.Transform(hp.Locals[k] * grow, turn)) * hp.Weights[k];
            total += hp.Weights[k];
        }
        if(total < 1e-4f) return false;
        at /= total;
        return true;
    }

    /// <summary>A hair material (pubic hair, fur...): it moves with the body's bones, but it isn't skin.</summary>
    private static bool IsHairMaterial(string material) {
        var name = System.IO.Path.GetFileName(material).ToLowerInvariant();
        return name.Contains("hair") || name.Contains("_hir") || name.Contains("hir_") || name.Contains("pube") || name.Contains("fur");
    }

    /// <summary>How much of a part a model's points cover: the 1.5 cm cubes they touch (rest pose).</summary>
    private static int Coverage(List<SkinVertex> points) {
        var cubes = new HashSet<(int, int, int)>();
        foreach(var v in points)
            cubes.Add(((int)MathF.Floor(v.Rest.X / CoverCube), (int)MathF.Floor(v.Rest.Y / CoverCube), (int)MathF.Floor(v.Rest.Z / CoverCube)));
        return cubes.Count;
    }

    private const float CoverCube = 0.015f;
}
