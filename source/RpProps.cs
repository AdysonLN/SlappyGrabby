using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using SlappyProps;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

// RP props: drinks, smokes, flowers, a microphone, a camera... held, put down, poured, drunk from. What each does - where it
// goes, how it moves, what's left in a glass - is worked out by the scene (RpScene.cs and its parts); here that's put on the
// characters: the arm to it, the fingers round it, the prop in the hand as it ends up, each prop a stand-in as the leash is.
//
// The scene has a character's left hand at -X; here +X is their left. So the hands are swapped going in and out (RpHand,
// RpSide): what it calls its right hand is the left one.
public sealed partial class Plugin {
    private static Hand RpHand(int side) => side == 0 ? Hand.Right : Hand.Left;
    private static int RpSide(Hand hand) => hand == Hand.Right ? 0 : 1;

    // ---- the pack

    private volatile Dictionary<string, PropRig>? rpRigs;
    private Task? rpLoading;
    private volatile string rpProblem = string.Empty;
    private string rpFolder = string.Empty, rpLooks = string.Empty;
    private int rpLookVersion;
    private PropScene? rpScene;

    /// <summary>The models unpacked (once a version) and read, off the game's thread. True: ready.</summary>
    private bool RpReady() {
        if(rpRigs != null) return true;
        if(rpLoading != null) return false;
        var root = Path.Combine(Interface.GetPluginConfigDirectory(), "rpprops");
        rpLoading = Task.Run(() => {
            try {
                using var packed = typeof(Plugin).Assembly.GetManifestResourceStream("GrabbySlappy.RpProps.zip") ?? throw new FileNotFoundException("the props are missing from the plugin");
                using var kept = new MemoryStream();
                packed.CopyTo(kept);
                var id = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(kept.ToArray()))[..12].ToLowerInvariant();
                var folder = Path.Combine(root, id);
                var done = Path.Combine(folder, "unpacked");
                if(!File.Exists(done)) {
                    if(Directory.Exists(folder)) Directory.Delete(folder, true);
                    kept.Position = 0;
                    using(var zip = new ZipArchive(kept, ZipArchiveMode.Read)) RpUnpack(zip, folder);
                    File.WriteAllText(done, string.Empty);
                }
                // (each session's materials in a folder of their own; the ones from before let go of)
                var looks = Path.Combine(root, "looks");
                if(Directory.Exists(looks)) foreach(var old in Directory.GetDirectories(looks))
                    try { if(Directory.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddDays(-1)) Directory.Delete(old, true); } catch(Exception) { }
                rpLooks = Path.Combine(looks, $"{Environment.ProcessId}_{DateTime.UtcNow.Ticks:x}");
                rpFolder = folder;
                rpRigs = PropRig.Load(Path.Combine(folder, "catalog.json"));
            } catch(Exception ex) {
                rpProblem = ex.Message;
                Log.Warning(ex, "[props] couldn't be made ready");
            }
        });
        return false;
    }

    private static void RpUnpack(ZipArchive zip, string folder) {
        var root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
        foreach(var entry in zip.Entries) {
            var name = entry.FullName.Replace('\\', '/');
            if(name.EndsWith('/')) continue;
            var to = Path.GetFullPath(Path.Combine(folder, name));
            if(!to.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(name);
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            entry.ExtractToFile(to, true);
        }
    }

    /// <summary>The files a prop's stand-in's drawn with - null: not one of these.</summary>
    private Dictionary<string, string>? RpPaths(string key) {
        var type = TypePart(key);
        if(rpRigs is not { } rigs || !RpType(type)) return null;
        var paths = new Dictionary<string, string>(leashPaths);
        Vector3? tint = HandlePart(key) is { } c ? new Vector3(MathF.Pow(c.X, 2.2f), MathF.Pow(c.Y, 2.2f), MathF.Pow(c.Z, 2.2f)) : null;
        foreach(var (game, file) in PropFiles.Stage(rpFolder, rpLooks, key, ++rpLookVersion, rigs, tint)) paths[game] = file;
        return paths;
    }

    private bool RpType(string type) => rpRigs is { } rigs && type.StartsWith("rp_", StringComparison.Ordinal) && rigs.TryGetValue(type, out var rig) && rig.Kind != "fluid";

    // ---- the props

    private const int RpMost = 6;                          // (one character's at once: two in hand, the rest put down)
    private const int RpSlotFirst = 100, RpSlots = 32;     // (their stand-ins: their "leashed" half a number of its own)
    private const int RpFlashSlot = 140, RpCloudSlot = 141;
    private static bool RpSlot(nint leashed) => leashed is >= RpSlotFirst and < RpSlotFirst + RpSlots or RpFlashSlot or RpCloudSlot;

    private sealed class RpItem {
        public required Prop P;
        public nint Slot;
        public string Look = string.Empty;
        public string From = string.Empty;                 // (a pair's: whose - their code - and their number for it)
        public int Theirs, Said = -1;
        public nint Skeleton;                              // (the stand-in's: its bones, where they are at rest)
        public int[] Bones = Array.Empty<int>();
        public Part[] Rest = Array.Empty<Part>();
        public Vector3 At;                                 // (as drawn: its grip, the world's)
        public Quaternion Turn = Quaternion.Identity;
        public float Idle = 1;                             // (not doing anything: turned as you've set it)
    }

    private readonly Dictionary<long, RpItem> rpItems = new();
    internal bool RpAnyMine { get { if(SelfActor() is { } me) foreach(var item in rpItems.Values) if(item.P.Owner == me.Address) return true; return false; } }

    /// <summary>One arm holding one, as it's posed: kept till it's down again.</summary>
    private sealed class RpArm {
        public readonly PlacedHand Placed = new();
        public readonly HandHold Wrist = new();
        public readonly Dictionary<int, hkQsTransformf> Starts = new();
        public readonly HashSet<int> Touched = new();
        public float Weight;
        public int Frame = -100;                           // (its bones put back as the game had them, this frame)
        public bool Has;
        public Vector3 Shoulder;                           // (model space)
        public Quaternion Heading = Quaternion.Identity;
        public float Length, HandLength;
        public Vector3 WristOwn, Fingers = Vector3.UnitZ, Palm = -Vector3.UnitX;   // (the chest's frame; the wrist off the shoulder, arm lengths)
        public RpHow How;
        public float Size = 1;
        public float RollShown;
        public float Roll;                                 // (the hand turned round the prop from there, to where it's easiest)
        public int RollFrame;
        public Vector3 RollGrip, RollAxis;
        public Vector3 NaturalFingers, NaturalPalm;        // (how a hand is at such a place: eased; its own side +X)
        public Vector3 WristWorld, FingersWorld, PalmWorld;   // (the hand it was worked out for)
        public ArmJoints Joints;
        public Vector3 GizmoAt;
        public string Type = string.Empty;
    }

    private readonly Dictionary<(nint Who, int Side), RpArm> rpArms = new();

    private PropScene RpSceneNow() => rpScene ??= new PropScene(rpRigs!);

    private RpItem? RpHeld(nint who, int side) => rpScene?.Held(who, RpHand(side)) is { } p && rpItems.TryGetValue(p.Id, out var item) ? item : null;

    private nint RpFreeSlot() {
        for(var i = 0; i < RpSlots; i++) {
            var slot = (nint)(RpSlotFirst + i);
            var used = false;
            foreach(var item in rpItems.Values) used |= item.Slot == slot;
            if(!used) return slot;
        }
        return 0;
    }

    /// <summary>A prop taken in a hand. Null: it couldn't be (said why).</summary>
    private unsafe RpItem? RpEquip(nint who, int side, string type, float fill, out string why) {
        why = string.Empty;
        if(!RpReady()) { why = rpProblem.Length > 0 ? "The props couldn't be loaded." : "Still loading."; return null; }
        if(!RpType(type) || rpItems.Values.Count(i => i.P.Owner == who) >= RpMost) { why = $"{RpMost} props at once at most."; return null; }
        var scene = RpSceneNow();
        if(!RpTrack(who)) { why = "Your character isn't ready."; return null; }
        if(RpHeld(who, side) is { } had) RpRemove(had.P.Id);
        var slot = RpFreeSlot();
        if(slot == 0) { why = "Too many props around."; return null; }
        try {
            var size = Root(who, out _, out _, out var scale) && rpArms.TryGetValue((who, side), out var arm) ? Math.Clamp(scale.Y * arm.Length / .46f, .5f, 1.6f) : 1f;
            var item = new RpItem { P = scene.Equip(who, RpHand(side), type, fill, size), Slot = slot };
            RpLookOf(item);
            rpItems[item.P.Id] = item;
            return item;
        } catch(Exception ex) { why = ex.Message; return null; }
    }

    private void RpRemove(long id) {
        rpScene?.Remove(id);
        rpItems.Remove(id);
    }

    /// <summary>All of them gone - yours, everyone's.</summary>
    private void RpClear() {
        rpItems.Clear();
        rpScene?.Clear();
        rpArms.Clear();
        rpPlacing = 0;
        RpEffectsClear();
    }

    /// <summary>One character's put away.</summary>
    private void RpPutAway(nint who) {
        foreach(var id in rpItems.Where(i => i.Value.P.Owner == who).Select(i => i.Key).ToArray()) RpRemove(id);
        rpPlacing = 0;
    }

    /// <summary>The stand-in's look: the drink's own colour, or what it's been mixed to. Changed only while it's still: a new
    /// look is a new stand-in.</summary>
    private static void RpLookOf(RpItem item) {
        var p = item.P;
        Vector3? tint = null;
        if(p.Rig.Kind == "drink" && p.Fill > 0) {
            var own = Convert.FromHexString(p.Rig.Colors[1][..6]);
            var now = new Vector3(MathF.Pow(p.Liquid.X, 1 / 2.2f), MathF.Pow(p.Liquid.Y, 1 / 2.2f), MathF.Pow(p.Liquid.Z, 1 / 2.2f));
            now = new Vector3(MathF.Round(now.X * 24), MathF.Round(now.Y * 24), MathF.Round(now.Z * 24)) / 24;
            if(Vector3.Distance(now, new Vector3(own[0], own[1], own[2]) / 255f) > .07f) tint = Vector3.Clamp(now, Vector3.Zero, Vector3.One);
        }
        var look = LookKey(p.Type, LeashSkinClassic, tint);
        if(item.Look.Length == 0 || !p.Busy && item.Look != look) item.Look = look;
    }

    // ---------------------------------------------------------------- the UI side, every frame

    private void UpdateRpProps() {
        var me = SelfActor();
        if(rpItems.Count == 0) { if(rpArms.Count == 0 && rpEffects.Count > 0) RpEffectsClear(); return; }
        if(!config.Enabled || Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas] || Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas51]) { RpClear(); return; }
        foreach(var id in rpItems.Where(i => !ObjectAlive((nint)i.Value.P.Owner)).Select(i => i.Key).ToArray()) RpRemove(id);
        bool camera = false, smoke = false;
        foreach(var item in rpItems.Values) {
            RpLookOf(item);
            WantLeashActor((nint)item.P.Owner, item.Slot, item.Look);
            if(me == null || item.P.Owner != me.Address) continue;
            camera |= item.P.Rig.Kind == "camera";
            smoke |= item.P.Rig.Kind is "smoke" or "vape";
        }
        // (the flash's and the cloud's own stand-ins: ready before they're needed)
        if(me != null && camera) WantLeashActor(me.Address, RpFlashSlot, LookKey("rp_flash", LeashSkinClassic, null));
        if(me != null && smoke && !config.RpNativeEffects) WantLeashActor(me.Address, RpCloudSlot, LookKey("rp_vapor", LeashSkinClassic, null));
    }

    // ---------------------------------------------------------------- the bone update

    private void ApplyRpProps() {
        if(rpScene is not { } scene || rpItems.Count == 0 && rpArms.Count == 0) return;
        try { StepRpProps(scene); } catch(Exception ex) {
            // (never the whole bone update with it: these put away, and that's that)
            Log.Error(ex, "[props] put away - something went wrong");
            rpSaid = "Something went wrong. See /xllog.";
            RpClear();
        }
    }

    private unsafe void StepRpProps(PropScene scene) {
        var owners = new HashSet<nint>();
        foreach(var item in rpItems.Values) owners.Add((nint)item.P.Owner);
        foreach(var key in rpArms.Keys) owners.Add(key.Who);
        foreach(var who in owners) {
            if(ObjectAlive(who)) { RpTrack(who, true); continue; }
            scene.Untrack(who);
            foreach(var id in rpItems.Where(i => i.Value.P.Owner == who).Select(i => i.Key).ToArray()) rpItems.Remove(id);
            foreach(var side in new[] { 0, 1 }) rpArms.Remove((who, side));
        }
        scene.Tick(clock.Elapsed.TotalSeconds);
        var posed = new List<nint>();
        foreach(var (key, arm) in rpArms.ToArray()) {
            var item = RpHeld(key.Who, key.Side);
            if(item != null) RpAim(key.Who, key.Side, arm, item);
            arm.Weight = Math.Clamp(arm.Weight + Math.Clamp(lastDt, 0, .1f) * (item != null ? 2.6f : -3.4f), 0, 1);
            if(arm.Frame != renderFrame) { if(item == null) rpArms.Remove(key); continue; }
            if(RpPoseArm(key.Who, key.Side, arm, item) && !posed.Contains(key.Who)) posed.Add(key.Who);
            if(item == null && arm.Weight <= 0) rpArms.Remove(key);
        }
        foreach(var item in rpItems.Values) RpPlace(item);
        RpEffects(scene);
        if(posed.Count == 0) return;
        var all = new List<nint>(deltaActors);
        foreach(var who in posed) { RecordPre(who); if(!all.Contains(who)) all.Add(who); }
        deltaActors = all.ToArray();
    }

    /// <summary>Where someone is, for the scene: their lips, their shoulders, where each hand holds a thing by itself.
    /// <paramref name="posing"/>: the arms that hold one put back as the game had them, to be posed from there.</summary>
    private unsafe bool RpTrack(nint who, bool posing = false) {
        var pose = Pose(who, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(who, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var body = HandBody(who);
        int chest = BoneIndex(body, pose, "j_sebo_c"), head = BoneIndex(body, pose, "j_kao");
        if(!Read(pose, chest, out _, out var chestTurn) || !Read(pose, head, out var headAt, out var headTurn)) return false;
        var heading = Quaternion.Normalize(chestTurn * Quaternion.Inverse(RestTurn(pose, chest)));
        Vector3 World(Vector3 model) => rootAt + Vector3.Transform(model * rootScale, rootTurn);
        Span<Vector3> grips = stackalloc Vector3[2], shoulders = stackalloc Vector3[2];
        var reach = 0f;
        for(var side = 0; side < 2; side++) {
            var s = SideName[side];
            int upper = BoneIndex(body, pose, $"j_ude_a_{s}"), fore = BoneIndex(body, pose, $"j_ude_b_{s}"), hand = BoneIndex(body, pose, $"j_te_{s}");
            if(upper < 0 || fore < 0 || hand < 0) return false;
            var held = RpHeld(who, side);
            if(!rpArms.TryGetValue((who, side), out var arm)) {
                arm = new RpArm();
                if(held != null || !posing) rpArms[(who, side)] = arm;
            }
            arm.Has = held != null;
            // (a hand doing something else - a sign, a grab, the phone: the prop stays in it, the arm's theirs)
            if(posing && rpArms.ContainsKey((who, side)) && !HandsPosed(who, hand) && !HandsPosed(who, fore)) {
                arm.Starts.Clear();
                arm.Touched.Clear();
                foreach(var index in Subtree(body, pose, ArmTop(body, pose, side, upper))) {
                    var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
                    if(bone == null) continue;
                    var start = StartAfterHands(body, who, index, *bone);
                    *bone = start;
                    arm.Starts[index] = start;
                }
                ResetToReference(body, pose, upper, arm.Touched);
                arm.Frame = renderFrame;
            }
            if(!Read(pose, upper, out var shoulder, out _) || !Read(pose, fore, out var elbow, out _) || !Read(pose, hand, out var wrist, out _)) return false;
            arm.Shoulder = shoulder;
            arm.Heading = heading;
            arm.Length = Vector3.Distance(shoulder, elbow) + Vector3.Distance(elbow, wrist);
            arm.HandLength = PalmNormal(body, pose, side, out _, out var fingers, out _) ? Math.Clamp(fingers.Length(), .03f, .2f) : .085f;
            var outward = side == 0 ? 1f : -1f;
            // (held in front of the chest; a balloon out to the side, clear of the face)
            var rest = held?.P.Rig.Kind switch { "rope" => new Vector3(outward * .34f, -.42f, .52f), "gift" => new Vector3(outward * .10f, -.62f, .52f), _ => new Vector3(outward * .06f, -.46f, .68f) };
            if(held != null) rest += RpEditOf(held).Move;
            if(rest.Length() > .98f) rest = Vector3.Normalize(rest) * .98f;
            shoulders[side] = World(shoulder);
            grips[side] = World(shoulder + Vector3.Transform(rest, heading) * arm.Length);
            reach = MathF.Max(reach, arm.Length * 1.14f * rootScale.Y);
        }
        var headRest = RestTurn(pose, head);
        var face = Quaternion.Normalize(headTurn * Quaternion.Inverse(headRest));
        var lips = headAt + Vector3.Transform(KissLipsOf(who, pose, head, headRest, KissUnit(body, pose, pose->Skeleton->ReferencePose.Length)), face);
        try {
            RpSceneNow().Track(who, new ActorPose(new SlappyProps.Pose(World(lips), Quaternion.Normalize(rootTurn * face)), grips[1], grips[0], shoulders[1], shoulders[0], Math.Clamp(reach, .05f, 9f)));
        } catch(ArgumentException) { return false; }
        return true;
    }

    /// <summary>How you've moved and turned the hand that holds one (yours: kept per prop and hand; a pair's: as sent).</summary>
    private SignEditData RpEditOf(RpItem item) {
        if(item.P.Side is not { } hand) return SignEditData.None;
        if(item.From.Length > 0) return rpEditsTheirs.TryGetValue(item.P.Id, out var theirs) ? theirs : SignEditData.None;
        return config.RpEdits != null && config.RpEdits.TryGetValue($"{item.P.Type}:{RpSide(hand)}", out var kept) && SignEditRead(kept) is { } e ? e : SignEditData.None;
    }

    private readonly Dictionary<long, SignEditData> rpEditsTheirs = new();

    /// <summary>How a prop's held: which way, how thick it is there (metres), how far each finger's curled (where the grip tables
    /// don't say), and the thumb.</summary>
    private readonly record struct RpHow(Hold Style, float Radius, Vector4 Curl, float Thumb);

    private static RpHow RpHowOf(string type, PropRig rig) => type switch {
        "rp_rocks" => new(Hold.Wrap, .034f, default, 0), "rp_highball" => new(Hold.Wrap, .028f, default, 0), "rp_decanter" => new(Hold.Wrap, .046f, default, 0),
        "rp_shaker" => new(Hold.Wrap, .038f, default, 0), "rp_bottle" => new(Hold.Wrap, .037f, default, 0), "rp_shot" => new(Hold.Wrap, .019f, default, 0),
        "rp_wine" or "rp_martini" or "rp_coupe" => new(Hold.Stem, .005f, default, 0),
        "rp_lipstick" or "rp_vapepen" => new(Hold.Pinch, .009f, default, 0), "rp_balloon" => new(Hold.Pinch, .004f, default, 0),
        "rp_joint" or "rp_cigarette" => new(Hold.Cigarette, .004f, new(.10f, .14f, .46f, .55f), .3f),
        "rp_gift" or "rp_ringbox" => new(Hold.Support, rig.Anchor.Z, new(.10f, .08f, .10f, .16f), .1f),
        "rp_vape" => new(Hold.Handle, .013f, default, 0), "rp_bouquet" or "rp_flowers" => new(Hold.Handle, .018f, default, 0), "rp_rose" => new(Hold.Pinch, .004f, default, 0),
        _ => new(Hold.Handle, .014f, default, 0),
    };

    /// <summary>A hand on a prop (all the left hand's, its own side +X; metres): the prop's axis up through the fist, the hand
    /// turned round that to how a hand is at such a place - they're round, any way round them will do. A cigarette: through
    /// between the fingers, its lit end out of the back of the hand. A box: on the open palm.</summary>
    private static (Vector3 Wrist, Vector3 Fingers, Vector3 Palm) RpHoldFor(in RpHow how, float size, Vector3 grip, Vector3 axis, Vector3 naturalFingers, Vector3 naturalPalm, float knuckles) {
        static Vector3 Across(Vector3 v, Vector3 axis, Vector3 other) {
            var flat = v - axis * Vector3.Dot(v, axis);
            return flat.LengthSquared() > .01f ? Vector3.Normalize(flat) : SafeNormal(other - axis * Vector3.Dot(other, axis), Vector3.UnitX);
        }
        axis = SafeNormal(axis, Vector3.UnitY);
        if(how.Style == Hold.Support) {
            var ahead = Across(naturalFingers, axis, Vector3.UnitZ);
            return (grip - axis * (how.Radius * size + .16f * knuckles) - ahead * (1.05f * knuckles), ahead, axis);
        }
        if(how.Style == Hold.Cigarette) {
            var along = Across(naturalFingers, axis, Vector3.UnitY);
            return (grip - along * (1.55f * knuckles), along, -axis);
        }
        // (the palm where a palm is there, off the axis; the thumb's side toward the prop's top)
        var palm = Across(naturalPalm, axis, -Vector3.UnitX);
        var fingers = Vector3.Cross(axis, palm);
        var diameter = 2 * how.Radius * size;
        var place = GripPlaceAt(false, Math.Clamp(diameter / (2.11f * knuckles), .02f, 6f));
        var (sin, cos) = MathF.SinCos(place[3] * MathF.PI / 180);
        fingers = Vector3.Normalize(fingers * cos + axis * sin);
        return (grip - fingers * (knuckles * place[0]) - palm * (knuckles * place[1] + how.Radius * size), fingers, palm);
    }

    private const float RpRollStep = 10 * MathF.PI / 180;

    /// <summary>The hand turned round what it holds to where the arm has it easiest: a step either way from where it is, and now
    /// and then all the way round - taken only if it's clearly better, so it doesn't go back and forth.</summary>
    private static float RpRollFor(HandPlaceArm arm, in RpHow how, float size, Vector3 grip, Vector3 axis, Vector3 fingers, Vector3 palm, float knuckles, float toTable, float roll, bool allRound) {
        axis = SafeNormal(axis, Vector3.UnitY);
        float Cost(in RpHow h, float r) {
            var turn = Quaternion.CreateFromAxisAngle(axis, r);
            var (w, f, n) = RpHoldFor(h, size, grip, axis, Vector3.Transform(fingers, turn), Vector3.Transform(palm, turn), knuckles);
            return arm.Try(GripOf(HandPlace.Shoulder + w * toTable, f, n), f, n);
        }
        var best = roll;
        var least = Cost(how, roll);
        if(allRound) for(var k = -5; k <= 6; k++) { var r = k * MathF.PI / 6; var c = Cost(how, r); if(c < least * .75f - 1) { least = c; best = r; } }
        for(var way = -1; way <= 1; way += 2) { var c = Cost(how, best + way * RpRollStep); if(c < least - .15f) { least = c; best += way * RpRollStep; break; } }
        return best;
    }

    /// <summary>Where the hand goes for a prop as the scene has it now.</summary>
    private unsafe void RpAim(nint who, int side, RpArm arm, RpItem item) {
        if(arm.Length < .01f || !Root(who, out var rootAt, out var rootTurn, out var rootScale)) return;
        var scale = MathF.Max(rootScale.Y, .05f);
        var frame = Quaternion.Normalize(rootTurn * arm.Heading);
        var back = Quaternion.Inverse(frame);
        var outward = side == 0 ? 1f : -1f;
        var p = item.P;
        var shoulder = rootAt + Vector3.Transform(arm.Shoulder * rootScale, rootTurn);
        Vector3 Own(Vector3 way) => OwnSide(Vector3.Transform(way, back), outward);
        Vector3 World(Vector3 way) => Vector3.Transform(OwnSide(way, outward), frame);
        var grip = Own(p.Grip.At - shoulder);
        // (how a hand is there by itself - eased: from one part of the tables to another it can turn a good way)
        var (fingers, palm) = arm.Placed.Arm.Natural(HandPlace.Shoulder + grip * (HandPlace.Arm / (arm.Length * scale)));
        var k = arm.Type != p.Type || arm.NaturalPalm == Vector3.Zero ? 1 : 1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * 9);
        arm.NaturalFingers = SafeNormal(Vector3.Lerp(arm.NaturalFingers, fingers, k), fingers);
        arm.NaturalPalm = SafeNormal(Vector3.Lerp(arm.NaturalPalm, palm, k), palm);
        item.Idle = Math.Clamp(item.Idle + Math.Clamp(lastDt, 0, .1f) * (p.Busy ? -4 : 4), 0, 1);
        if(item.Idle > 0) {
            var idle = SmoothStep(item.Idle);
            // (a cigarette just held: out of the back of the hand as that hangs there)
            if(p.Rig.Kind == "smoke") p.Grip = p.Grip with { Turn = Quaternion.Slerp(p.Grip.Turn, RpSmokeRest(World(-arm.NaturalPalm)), idle) };
            // (turned as you've set it, while it's only held)
            var edit = RpEditOf(item);
            if(edit.Turn.X != 0 || edit.Turn.Y != 0 || edit.Turn.Z != 0)
                p.Grip = p.Grip with { Turn = Quaternion.Normalize(Quaternion.Slerp(Quaternion.Identity, Quaternion.Normalize(frame * edit.Turn * back), idle) * p.Grip.Turn) };
        }
        arm.How = RpHowOf(p.Type, p.Rig);
        arm.Type = p.Type;
        arm.Size = p.Size;
        var axis = SafeNormal(Own(p.Grip.Axis(Vector3.UnitZ)), Vector3.UnitY);
        var knuckles = arm.HandLength * scale;
        var toTable = HandPlace.Arm / (arm.Length * scale);
        // (looked for only while it's on the move, sixty times a second at most)
        if(k == 1) { arm.Roll = arm.RollShown = RpRollFor(arm.Placed.Arm, arm.How, p.Size, grip, axis, arm.NaturalFingers, arm.NaturalPalm, knuckles, toTable, 0, true); (arm.RollGrip, arm.RollAxis) = (grip, axis); }
        else if(tick60 && (Vector3.DistanceSquared(grip, arm.RollGrip) > 1e-6f || Vector3.Dot(axis, arm.RollAxis) < .99995f)) {
            arm.Roll = RpRollFor(arm.Placed.Arm, arm.How, p.Size, grip, axis, arm.NaturalFingers, arm.NaturalPalm, knuckles, toTable, arm.Roll, ++arm.RollFrame % 8 == 0);
            (arm.RollGrip, arm.RollAxis) = (grip, axis);
        }
        arm.RollShown = SwingBetween(arm.RollShown, arm.Roll, 1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * 10));
        var round = Quaternion.CreateFromAxisAngle(axis, arm.RollShown);
        var (wrist, f, n) = RpHoldFor(arm.How, p.Size, grip, axis, Vector3.Transform(arm.NaturalFingers, round), Vector3.Transform(arm.NaturalPalm, round), knuckles);
        arm.WristOwn = OwnSide(wrist, outward) / (arm.Length * scale);
        arm.Fingers = OwnSide(f, outward);
        arm.Palm = OwnSide(n, outward);
        (arm.WristWorld, arm.FingersWorld, arm.PalmWorld) = (shoulder + World(wrist), World(f), World(n));
    }

    /// <summary>A cigarette's turn with its lit end that way.</summary>
    private static Quaternion RpSmokeRest(Vector3 way) => FromTo(Vector3.UnitZ, way);

    /// <summary>The arm to the prop as the scene has it, the fingers round it - and the prop then where the hand really is.</summary>
    private unsafe bool RpPoseArm(nint who, int side, RpArm arm, RpItem? item) {
        var pose = Pose(who, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(who, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var body = HandBody(who);
        var s = SideName[side];
        int upper = BoneIndex(body, pose, $"j_ude_a_{s}"), fore = BoneIndex(body, pose, $"j_ude_b_{s}"), hand = BoneIndex(body, pose, $"j_te_{s}");
        var top = ArmTop(body, pose, side, upper);
        var outward = side == 0 ? 1f : -1f;
        var touched = arm.Touched;
        var mine = SelfActor()?.Address == who;
        var scale = MathF.Max(rootScale.Y, .05f);
        // (a number gone wrong never gets to the bones)
        if(arm.Length < .01f || !float.IsFinite(arm.WristOwn.LengthSquared() + arm.Fingers.LengthSquared() + arm.Palm.LengthSquared() + arm.Shoulder.LengthSquared())) return false;
        var shoulder = arm.Shoulder;
        var reach = arm.WristOwn;
        if(reach.Length() > .985f) reach = Vector3.Normalize(reach) * .985f;
        var spot = shoulder + Vector3.Transform(reach, arm.Heading) * arm.Length;
        Vector3 fingersWay = Vector3.Transform(arm.Fingers, arm.Heading), palmWay = Vector3.Transform(arm.Palm, arm.Heading);
        var goes = PlaceHand(arm.Placed, shoulder, spot, fingersWay, palmWay, arm.Heading, arm.Length, outward, mine);
        if(top != upper && Read(pose, top, out var collar, out _)) {
            var swing = goes is { } lifts ? lifts.Collar : SignShoulder(reach.Y, reach.Z, outward, false);
            RotateSubtree(body, pose, top, collar, arm.Heading * swing * Quaternion.Inverse(arm.Heading), touched);
        }
        if(Read(pose, upper, out var lifted, out _)) shoulder = lifted;
        var pole = goes is { } bends ? bends.Elbow : Vector3.Transform(new Vector3(outward * .6f, -1, -.18f), arm.Heading);
        if(item != null && RpEditOf(item).Swing is var elbowSwing and not 0) pole = ElbowSwung(pole, spot - shoulder, elbowSwing, outward);
        ReachArm(body, pose, upper, fore, hand, spot, pole, touched);
        if(Read(pose, fore, out var bent, out _) && Read(pose, hand, out var reached, out _)) {
            AlignElbow(body, pose, upper, fore, shoulder, bent, reached, touched);
            if(Read(pose, hand, out var rolled, out _)) RotateSubtree(body, pose, fore, bent, FromTo(rolled - bent, reached - bent), touched);
        }
        if(PalmNormal(body, pose, side, out var palmNow, out var fingersNow, out _) && Read(pose, hand, out var wristNow, out _) && Read(pose, fore, out var elbowNow, out _)) {
            arm.Wrist.Side = side;
            WristLimited(body, pose, side, fore, hand, elbowNow, wristNow, TurnFrame(fingersNow, palmNow, fingersWay, palmWay), touched, arm.Wrist);
        }
        // (round it by its thickness, from the grip tables - a cigarette between the fingers, a box on the open hand: as curled)
        if(arm.How.Style is Hold.Cigarette or Hold.Support || !TableGrip(who, body, pose, side, touched, 2 * arm.How.Radius * arm.Size / scale, false, lastDt))
            PoseSignFingers(body, pose, side, RpCurl(arm.How.Curl, arm.How.Thumb), touched);
        if(arm.Weight < 1) BlendArm(pose, Subtree(body, pose, top), arm.Starts, touched, SmoothStep(arm.Weight));
        arm.Joints = ArmJointsOf(pose, upper, fore, hand, arm.Heading);
        arm.GizmoAt = Read(pose, hand, out var at, out _) ? at : spot;
        if(config.CancelArmChanges && BodyFor(who).LocalDelta != null && CancelAfterUs(BodyFor(who), body, pose, upper, hand, out _, fingers: false))
            foreach(var index in Subtree(body, pose, upper)) touched.Add(index);
        foreach(var (index, start) in arm.Starts) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone != null) RememberAfterHands(body, who, index, start, *bone, touched.Contains(index));
        }
        NotePlaced(who, body, pose, top, touched, false);
        return true;
    }

    private static readonly Dictionary<Vector4, float[]> rpCurls = new();

    /// <summary>A hand's shape from how far each finger's curled (0 straight, 1 shut; index to little) - as a sign's shape is.</summary>
    private static float[] RpCurl(Vector4 curl, float thumb) {
        if(rpCurls.TryGetValue(curl with { W = curl.W + 10 * MathF.Round(thumb * 20) }, out var had)) return had;
        var shape = new float[84];
        void Set(int joint, Vector3 way, Vector3 across) {
            way = Vector3.Normalize(way);
            across = Vector3.Normalize(across - way * Vector3.Dot(way, across));
            (shape[joint * 6], shape[joint * 6 + 1], shape[joint * 6 + 2]) = (way.X, way.Y, way.Z);
            (shape[joint * 6 + 3], shape[joint * 6 + 4], shape[joint * 6 + 5]) = (across.X, across.Y, across.Z);
        }
        // (the thumb: out along the side, or across to meet the fingers)
        Set(0, Vector3.Lerp(new(.62f, .18f, -.76f), new(.51f, .72f, -.47f), thumb), new(-.55f, -.14f, -.83f));
        Set(1, Vector3.Lerp(new(.86f, .12f, -.50f), new(.80f, .52f, -.30f), thumb), new(-.60f, -.14f, -.78f));
        for(var f = 0; f < 4; f++) {
            var c = f switch { 0 => curl.X, 1 => curl.Y, 2 => curl.Z, _ => curl.W };
            Span<float> bends = [c * 78, c * 168, c * 215];
            for(var j = 0; j < 3; j++) {
                var (sin, cos) = MathF.SinCos(MathF.Min(bends[j], 215) * MathF.PI / 180);
                Set(2 + f * 3 + j, new(cos, sin, .035f * (f - 1.2f)), -Vector3.UnitZ);
            }
        }
        if(rpCurls.Count > 64) rpCurls.Clear();
        return rpCurls[curl with { W = curl.W + 10 * MathF.Round(thumb * 20) }] = shape;
    }

    /// <summary>A frame from the fingers' way and the palm's.</summary>
    private static Quaternion RpFrame(Vector3 fingers, Vector3 palm) {
        var y = SafeNormal(palm, Vector3.UnitY);
        var z = SafeNormal(fingers - y * Vector3.Dot(fingers, y), SafeNormal(Vector3.Cross(y, Vector3.UnitX), Vector3.UnitZ));
        return Basis(Vector3.Cross(y, z), y, z);
    }

    /// <summary>The prop put where it is: in the hand as that's ended up, or where it was put down.</summary>
    private unsafe void RpPlace(RpItem item) {
        var p = item.P;
        var who = (nint)p.Owner;
        (item.At, item.Turn) = (p.Grip.At, p.Grip.Turn);
        if(p.Side is { } heldIn && rpArms.TryGetValue((who, RpSide(heldIn)), out var arm)) {
            var side = RpSide(heldIn);
            var pose = Pose(who, out _);
            if(pose == null || !Root(who, out var rootAt, out var rootTurn, out var rootScale)) return;
            var body = HandBody(who);
            if(arm.Type != p.Type) return;   // (its arm not worked out yet)
            if(Read(pose, BoneIndex(body, pose, $"j_te_{SideName[side]}"), out var wrist, out _) && PalmNormal(body, pose, side, out var palm, out var fingers, out _)) {
                // (from the hand it was worked out for to the hand there is)
                var from = RpFrame(arm.FingersWorld, arm.PalmWorld);
                var to = Quaternion.Normalize(rootTurn * RpFrame(fingers, palm));
                var by = Quaternion.Normalize(to * Quaternion.Inverse(from));
                item.At = rootAt + Vector3.Transform(wrist * rootScale, rootTurn) + Vector3.Transform(p.Grip.At - arm.WristWorld, by);
                item.Turn = Quaternion.Normalize(by * p.Grip.Turn);
            }
        }
        var prop = LeashActorOf(who, item.Slot);
        if(prop == 0) return;
        RpPutBones(item, prop, p.Rig, p.Parts, item.At, item.Turn, p.Size);
    }

    /// <summary>A stand-in's bones set so its prop's grip is there, turned so. (Integration.md's adapter.)</summary>
    private static unsafe bool RpPutBones(RpItem kept, nint prop, PropRig rig, Part[] parts, Vector3 grip, Quaternion turn, float size) {
        var pose = MinionPose(prop, out var skeleton);
        if(pose == null || skeleton == null || pose->Skeleton == null || !float.IsFinite(grip.LengthSquared() + turn.LengthSquared())) return false;
        if(kept.Skeleton != (nint)pose->Skeleton || kept.Bones.Length != 16) {
            kept.Bones = new int[16];
            kept.Rest = new Part[16];
            for(var i = 0; i < 16; i++) {
                kept.Bones[i] = LeashBone(pose, $"j_leash_{i:00}");
                if(kept.Bones[i] < 0) { kept.Skeleton = 0; kept.Bones = Array.Empty<int>(); return false; }
                var rest = RestTransform(pose, kept.Bones[i]);
                kept.Rest[i] = new Part(rest.At, rest.Turn, rest.Scale);
            }
            kept.Skeleton = (nint)pose->Skeleton;
        }
        if(((GameObjectStruct*)prop)->DrawObject is var shown && shown != null && !shown->IsVisible) shown->IsVisible = true;
        PlaceStandIn(prop, skeleton, rig.Kind == "rope" ? grip + Vector3.UnitY * (.6f * size) : grip, 3f);
        var root = skeleton->Transform;
        Quaternion rootTurn = root.Rotation;
        var back = Quaternion.Inverse(rootTurn);
        var scale = MathF.Max(.01f, root.Scale.Y);
        var anchor = Vector3.Transform(grip - (Vector3)root.Position, back) / scale;
        var q = Quaternion.Normalize(back * turn);
        for(var i = 0; i < 16; i++) {
            var bone = BoneAt(pose, kept.Bones[i], hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return false;
            var b = rig.Bone(kept.Rest[i], parts[i], anchor, q, size / scale);
            bone->Translation.X = b.Offset.X; bone->Translation.Y = b.Offset.Y; bone->Translation.Z = b.Offset.Z; bone->Translation.W = 1;
            bone->Rotation.X = b.Turn.X; bone->Rotation.Y = b.Turn.Y; bone->Rotation.Z = b.Turn.Z; bone->Rotation.W = b.Turn.W;
            bone->Scale.X = b.Scale.X; bone->Scale.Y = b.Scale.Y; bone->Scale.Z = b.Scale.Z; bone->Scale.W = 1;
        }
        return true;
    }
}
