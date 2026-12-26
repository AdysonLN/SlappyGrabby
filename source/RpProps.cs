using System;
using System.Collections.Generic;
using System.IO;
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
    internal static Hand RpHand(int side) => side == 0 ? Hand.Right : Hand.Left;
    internal static int RpSide(Hand hand) => hand == Hand.Right ? 0 : 1;

    // ---- the pack

    private volatile Dictionary<string, PropRig>? rpRigs;
    private Task<long>? rpLoading;                         // (when it was done with, ready or not)
    private const long RpAgainAfter = 30_000;              // (ms: couldn't be made ready - tried again)
    private volatile string rpProblem = string.Empty;
    private string rpFolder = string.Empty, rpLooks = string.Empty;
    private int rpLookVersion;
    private PropScene? rpScene;

    /// <summary>The models unpacked (once a version) and read, off the game's thread. True: ready.</summary>
    private bool RpReady() {
        if(rpRigs != null) return true;
        if(rpLoading is { } last && (!last.IsCompletedSuccessfully || Environment.TickCount64 - last.Result < RpAgainAfter)) return false;   // (it throws nothing: not done yet, or unloading)
        rpProblem = string.Empty;
        var root = Path.Combine(Interface.GetPluginConfigDirectory(), "rpprops");
        rpLoading = Background.Run("props unpacked", stopping => {
            try {
                using var packed = RpPack() ?? throw new FileNotFoundException("the props are missing from the plugin");
                var folder = PackFolder.Ready(packed, root, TimeSpan.FromSeconds(5), stopping);
                // (each session's materials in a folder of their own; the ones from before let go of)
                var looks = Path.Combine(root, "looks");
                if(Directory.Exists(looks)) foreach(var old in Directory.GetDirectories(looks))
                    try { if(Directory.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddDays(-1)) Directory.Delete(old, true); } catch(Exception) { }
                rpLooks = Path.Combine(looks, $"{Environment.ProcessId}_{DateTime.UtcNow.Ticks:x}");
                rpFolder = folder;
                smokePictures = File.ReadAllBytes(Path.Combine(folder, "smoke", "atlas.r8"));
                rpRigs = PropRig.Load(Path.Combine(folder, "catalog.json"));
            } catch(Exception ex) {
                rpProblem = ex.Message;
                Log.Warning(ex, $"[props] couldn't be made ready - tried again in {RpAgainAfter / 1000} s");
            }
            return Environment.TickCount64;
        });
        return false;
    }

    /// <summary>The props' pack: beside the plugin. (Inside it, it was in memory all the time, twice while loading - or if it's still in there, that.)</summary>
    internal static Stream? RpPack() {
        var file = Path.Combine(Interface.AssemblyLocation.DirectoryName ?? string.Empty, "GrabbySlappy.RpProps.zip");
        return File.Exists(file) ? File.OpenRead(file) : typeof(Plugin).Assembly.GetManifestResourceStream("GrabbySlappy.RpProps.zip");
    }

    /// <summary>(Off the game's thread, one after another: FilesAhead) the files a prop's stand-in's drawn with - null: not one of these.</summary>
    private Dictionary<string, string>? RpPaths(string key) {
        if(RpIsBake(key)) return RpBakePaths(key);
        var type = TypePart(key);
        if(rpRigs is not { } rigs || !RpType(type)) return null;
        var paths = new Dictionary<string, string>(leashPaths);
        Vector3? tint = HandlePart(key) is { } c ? new Vector3(MathF.Pow(c.X, 2.2f), MathF.Pow(c.Y, 2.2f), MathF.Pow(c.Z, 2.2f)) : null;
        foreach(var (game, file) in PropFiles.Stage(rpFolder, rpLooks, key, ++rpLookVersion, rigs, tint)) paths[game] = file;
        // (a drink's points are a bone each: on the fluids' skeleton, the leash's with many more)
        if(rigs[type].Kind == "drink" || rigs[type].Many != 0 || SkinPart(key).EndsWith(PropFiles.InBits, StringComparison.Ordinal)) paths[LeashSkeletonPath] = LeashResource(CumSkeleton);
        return paths;
    }

    /// <summary>A drink: on the fluids' skeleton.</summary>
    private bool RpBigType(string type) => rpRigs is { } rigs && rigs.TryGetValue(type, out var rig) && (rig.Kind == "drink" || rig.Many != 0);

    private bool RpType(string type) => rpRigs is { } rigs && type.StartsWith("rp_", StringComparison.Ordinal) && rigs.TryGetValue(type, out var rig) && rig.Kind != "fluid";

    // ---- the props

    private const int RpPoseFirst = 4;                     // (how a cigarette, a joint are held till you've chosen: Reversed)
    internal const int RpMost = 40;                         // (one character's at once: two in hand, the rest put down - a bar's worth)
    private const int RpSlotFirst = 100, RpSlots = 64;     // (their models: their "leashed" half a number of its own)
    private const int RpFlashSlot = 170;
    internal static bool RpSlot(nint leashed) => leashed is >= RpSlotFirst and < RpSlotFirst + RpSlots or RpFlashSlot or >= RpWreckFirst and < RpWreckFirst + RpWreckSlots or >= RpTestSlot and < RpTestSlot + RpTestMost + RpMost;

    internal sealed class RpItem {
        public required Prop P;
        public nint Slot;
        public string Look = string.Empty;
        public string From = string.Empty;                 // (a pair's: whose - their code - and their number for it)
        public int Theirs, Said;                            // (Said: how many things have been done with it - told, a pair begins one as it changes: from 0, the first is 1)
        public Rig? Rig;                                   // (the stand-in's skeleton: its bones, where they are at rest)
        public int[] Bones = Array.Empty<int>();
        public Part[] Rest = Array.Empty<Part>();
        public Vector3 DrawnAt;                            // (as shown, on its way somewhere or there)
        public Quaternion DrawnTurn = Quaternion.Identity;
        public Vector3 At;                                 // (as drawn: its grip, the world's)
        public Quaternion Turn = Quaternion.Identity;
        public DrinkLevel? Drink;                          // (what's in it: level, sloshing)
        public Slosh Slosh;
        public string Key = string.Empty; public int Touched, Host;   // (what it's called everywhere, how often it's been touched, by whom last: RpPlaced.cs)
        public float Left;                                 // (put down and walked away from: how long)
        public Part[]? DrinkParts;
        public string PassTo = string.Empty, Via = string.Empty; public double Waits; public long Row;   // (a ball: who it\'s thrown to, since when it waits there for them; which hoop at - RpBallGame.cs)
        public int Calm; public nint CalmModel; public Vector3 CalmAt; public FFXIVClientStructs.Havok.Common.Base.Math.QsTransform.hkQsTransformf[] CalmBones = [];   // (one of a lot: how long it's lain there as it is; what it was drawn with, where)
        public Part[] CalmParts = []; public RpAsIs CalmAs; public int CalmFor;   // (...and how it was as that began: RpCalm.cs)
        public Vector3 LevelUp; public float LevelFill = -1;   // (which way up its drink was last levelled for, how full)
        public bool Test;                                 // (one of a lot, only here: RpPropTest.cs)
        public bool Thrown; public double Lain, InBoard; public long ForBoard; public int LainFor;   // (thrown, and since when nobody's done anything with it)
        public bool Flew;                                 // (thrown, fallen, kicked since it was last in a hand: seen further off than what's been put down)
        public BallAir? Air;                              // (a ball: off its hand, how it\'s rolled round)
        public TowelCloth? Cloth; public FanTassel? Tassel;   // (a towel as it hangs; what dangles from a fan)
        public PurseSwing? Purse; public float Crooked, Thick, Slung; public ShoulderStrap? Strap; public EvenHand? Even; public string Dyes = string.Empty, Dyed = string.Empty;   // (a bag: how it hangs; how much of it's on the arm, how thick that is; its colours, as last painted)
        public HoseRope? Rope; public float Astray;        // (a hose: how it hangs; how long it's been too far, or its hookah gone)
        public readonly Dictionary<(int, int), (float Y, int At)> Under = new(); public int UnderAt, UnderN;   // (...and what's under it)
        public string SaidMore = string.Empty;
        public nint LiveOn, LiveMade; public Vector3 LiveTint; public bool LiveOk; public double LiveAt, LiveFrom, ThickAt;   // (its colour changed on the model there is: RpColour.cs. ThickAt: can be seen through now, or can't any more, since when)
        public readonly IceInGlass Ice = new();
        public DrinkPaint? Painted;                         // (how it was last coloured)
        public float Stands, StrawBy;                      // (put down: its saucer in under it; which way round its straw is)
        public bool Flipped, Spilling, Dropped;            // (a glass turned over: its drink running out - and what floated in it gone too)
        public float SaidFill = -1; public string SaidDrink = string.Empty;
        public string? Split; public (string Drink, string More) Parted; public RpMoreSaid Tells;   // (what a pair says is in it, taken apart: once, not every frame)
        public string Told = string.Empty; public int ToldTimes; public double ToldAt, ToldNew, ToldLast;   // (yours, as pairs are told of it: RpTold.cs)
        public bool LetsIn; public float SwellFrom;         // (a pair's: they let you light it, pour into it; how big it was in the hand it's come from)
        public bool Passed; public SlappyProps.Pose? Slid; public float Slides;   // (out of another hand just now: where it was in this one, how far on from that - RpSharingHold.cs)
        public bool WasIn, Fresh;                          // (in its pack; just out of it, not lit yet)
        public string Has = string.Empty; public float PutBy = -1;   // (a lent one: what's in it; put by where it was got from - for so long, seconds)
        public bool WasMouth, Lent;                        // (between the lips; a lighter only there to light one with: put away after)
        public Hand? Was;                                  // (whose hand it was in, last frame - let go, or picked up: over to there, not all at once)
        public Vector3 FromAt;
        public Quaternion FromTurn = Quaternion.Identity;
        public nint FromWho;                               // (who had it there, and where they stood: it goes along with them. 0: nobody, it was put down)
        public (Vector3 At, Quaternion Turn) FromRoot;
        public float Over = 1;
        public readonly PropWay Way = new();
        public SlappyProps.Pose? WasFor;                      // (where it was to be, when it was put where it's drawn)
        public float Level;                                // (kept level as it's moved over in the hand)
        public (Vector3 At, Quaternion Turn)? CutAt, FellAt;   // (where what's falling off it came off)
        public bool Shown, Hidden;                         // (Hidden: out of sight - its owner too far, off the screen)
        public bool Near = true;
        public bool Going;                                 // (put away: the hand on its way down with it)
        public float There;                                // (there to be seen: from nothing as it's taken up, to nothing as it's put away)
        public float Idle = 1;                             // (not doing anything: turned as you've set it)
        public float Life = 1;                             // (a pair's: how much it moves by itself, as they've set it)
        public double WaitsFrom, DoneFrom, TriesFrom; public float EmptyFor;   // (a pair's: something new waiting for the last to be over here; that over there; said to be empty, not turned over yet)
        public bool Resize;                                // (its holder's another body: as big as that has it)
        public RpHabit? Habit;                             // (...and how it's smoked: RpHabit.cs)
        public bool Auto, AutoLit;                         // (puffed on by itself, now and then - RpAuto.cs; been lit since)
    }

    private readonly Dictionary<long, RpItem> rpItems = new();
    internal bool RpAnyMine { get { if(SelfActor() is { } me) foreach(var item in rpItems.Values) if(item.P.Owner == me.Address) return true; return false; } }

    /// <summary>One arm holding one, as it's posed: kept till it's down again.</summary>
    internal sealed class RpArm {
        public ArmAt? ThrowsFrom; public SlappyProps.Pose? ThrowsIn; public bool Throwing;   // (about to throw: the arm as it was before that, what's in it as it was in it - RpThrow.cs)
        public int BarIs = 1;                              // (a bar in the fist: which way along it the thumb is)
        public float Turns;                                // (what's in it is being let turn round: how far open the fingers are for that)
        public readonly PlacedHand Placed = new();
        public readonly PutArm Put = new();
        public readonly Dictionary<int, hkQsTransformf> Starts = new();
        public EvenRise? Rise;                             // (its bones on the way up or down: RpEven.cs)
        public readonly HashSet<int> Touched = new();
        public float Weight;
        public int Frame = -100;                           // (its bones put back as the game had them, this frame)
        public bool Has;
        public Vector3 Shoulder;                           // (model space)
        public Quaternion Heading = Quaternion.Identity;
        public float Length, HandLength, WorldScale = 1, Missed;   // (Missed: seconds nobody looked)
        public Vector3 WristOwn, Fingers = Vector3.UnitZ, Palm = -Vector3.UnitX;   // (the chest's frame; the wrist off the shoulder, arm lengths)
        public RpGripped? Hold;                            // (how it's held, worked out for this hand)
        public (float Size, float Scale, RpHandForm? Form) HoldFor;
        public RpHandForm? Form;
        public float HoldPalm;
        // (the hand as posed - before Customize+'s turns are undone on the bones, which leaves them set so that it's drawn there)
        public Vector3 HandAt;
        public Quaternion HandTurn = Quaternion.Identity;
        public int HandFrame = -100;
        // (and as it was drawn, from there: a little off, bigger; its own fingers' lengths)
        public Vector3 DrawnOff;
        public Quaternion DrawnBy = Quaternion.Identity;
        public float DrawnPalm;
        public RpHandForm? DrawnForm;
        public RpCarry? Carry;                             // (a cigarette, a glass: the arm on its own path - RpCarry.cs)
        public PlacedPose? Carried;                        // (...worked out this frame)
        public Quaternion? CollarShown;
        public int CollarFrame = -100;
        public Vector3 ShoulderWorld;
        public Quaternion FrameWorld = Quaternion.Identity;
        public float WasAway, RollBy;
        public bool WasBusy, Brought;
        public Vector3 BarWay = Vector3.UnitX, HeldBar;
        public float HeldFace = 1;
        public readonly RpBringing Over = new();                // (on its way to where something's done)
        public Quaternion HeldTurn = Quaternion.Identity;
        public EvenHand? Even;                             // (its way through all it's told: RpEven.cs)
        public bool Exact;                                 // (...no less than that, this moment: at the lips)
        public Vector3 Out, OutWay;                        // (its elbow as it's shown, off the line from the shoulder to the hand)
        public float OutGo;
        public int OutFrame = -100;
        public float Rising;                               // (how fast its weight goes, a second)
        public Vector3 ElbowShown;
        public int ElbowFrame = -100;
        public Vector3 SwayMid, Sway;                      // (...how that swings as they walk: RpPurseHold.cs)
        public Vector3 AnimHand;                           // (the hand as the game's animation has it: off the shoulder, chest's frame, arm lengths)
        public Vector3 Miss;                               // (how far off the drawn one came out, last frame: chest's frame, the world's metres)
        public float RollShown, HoldRoll;
        public float Roll;                                 // (the hand turned round the prop from there, to where it's easiest: held; at what it's doing)
        public SignEditData RollEdit = SignEditData.None;
        public float FaceSide = 1;                         // (one that's to face a way: which side of it the palm's on)
        public int RollFrame;
        public Vector3 RollGrip, RollAxis;
        public Vector3 NaturalFingers, NaturalPalm;        // (how a hand is at such a place: eased; its own side +X)
        public float[]? ShapeNow;
        public readonly float[] ShapeMade = new float[84];
        public float Ahead;                                // (a book held close: how much further off them)
        public float Beside;                               // (hanging down with something: how much further out to the side)
        public Vector3 GripWorld, Off;                     // (the held spot asked for; how far the last ones came out from it, made up for)
        public bool Second;                                // (the other hand on something held in the first)
        public Vector3 WristWorld, FingersWorld, PalmWorld;   // (the hand it was worked out for)
        public ArmJoints Joints;
        public Vector3 GizmoAt;
        public bool Gym, GymBusy; public Vector3 MidShoulder;   // (its whole arm the scene\'s: RpGymHold.cs. Its shoulder, off the middle of the two)
        public string Type = string.Empty;
    }

    private readonly Dictionary<(nint Who, int Side), RpArm> rpArms = new();

    private PropScene RpSceneNow() {
        if(rpScene != null) return rpScene;
        PropScene.Throwable = p => RpTumbles(p) && !PropScene.BurnsDown(p);
        rpScene = new PropScene(rpRigs!) { HandTaken = (who, hand) => SelfActor()?.Address == (nint)who ? !RpFreeHand((nint)who, RpSide(hand)) : RpStowed((nint)who, RpSide(hand)), Easiest = RpEasiest };
        rpScene.Permission = RpAllows;
        rpScene.Mine = p => rpItems.TryGetValue(p.Id, out var item) && (item.From.Length == 0 || item.LetsIn);
        rpScene.Caught += RpCaught;
        rpScene.Ended += (r, why) => { if(why == PropScene.OutOfReach && SelfActor()?.Address == (nint)r.Actor) rpSaid = "Too far away. Step closer."; else if(why == PropScene.NoAnswer && SelfActor()?.Address == (nint)r.Actor) rpSaid = $"{RpFirstName((nint)r.Interviewee)} didn't say yes."; };
        rpScene.Strain = RpStrain;
        RpTossReady(rpScene);
        rpScene.Drank += RpDrank;
        rpScene.Dragged += RpDragged;
        return rpScene;
    }

    private RpItem? RpHeld(nint who, int side) => rpScene?.Held(who, RpHand(side)) is { } p && rpItems.TryGetValue(p.Id, out var item) ? item : null;

    private nint RpFreeSlot(nint who) {
        var used = 0UL;
        foreach(var item in rpItems.Values) if(item.P.Owner == who && item.Slot - RpSlotFirst is >= 0 and < RpSlots and var at) used |= 1UL << (int)at;
        var free = BitOperations.TrailingZeroCount(~used);
        return free < RpSlots ? RpSlotFirst + free : 0;
    }

    /// <summary>A prop taken in a hand. Null: it couldn't be (said why).</summary>
    private unsafe RpItem? RpEquip(nint who, int side, string type, float fill, out string why, bool test = false) {
        why = string.Empty;
        if(!RpReady()) { why = rpProblem.Length > 0 ? "The props couldn't be loaded." : "Still loading."; return null; }
        if(RpLeftOut(who)) { why = "Something went wrong with the props. Try again in a moment."; return null; }
        if(!RpType(type) || !test && RpCountOf(who) >= RpMost) { why = $"{RpMost} props at once at most."; return null; }
        var scene = RpSceneNow();
        if(!RpTrack(who)) { why = "Your character isn't ready."; return null; }
        // (side -1, 2 - a pair's: there already, put down or between the lips)
        if(side is 0 or 1 && RpHeld(who, side) is { } had) RpRemove(had.P.Id);
        var slot = test ? RpTestFree() : RpFreeSlot(who);
        if(slot == 0) { why = "Too many props around."; return null; }
        try {
            var size = PropScene.Fixture(rpRigs![type].Kind) ? 1 : RpSizeFor(who, side == 1 ? 1 : 0, rpRigs![type].Kind == "purse") * RpTypeSize(type);
            var item = new RpItem { P = side is 0 or 1 ? scene.Equip(who, RpHand(side), type, fill, size) : scene.Arrive(who, type, fill, size), Slot = slot, Test = test };
            // (yours as you've last held one, or as they come; a pair's: as they say)
            if(SelfActor()?.Address == who && item.P.Rig.Zones.Length == 4) { scene.SetPose(who, item.P.Id, config.RpPoses?.GetValueOrDefault(type) ?? 0); if(config.RpDyes?.GetValueOrDefault(type) is { } dyes && RpDyesFit(dyes)) item.Dyes = dyes; }
            if(SelfActor()?.Address == who && item.P.Rig.Kind == "drink") scene.SetPose(who, item.P.Id, config.RpPoses?.GetValueOrDefault(type) ?? 0);
            if(SelfActor()?.Address == who && item.P.Rig.Kind == "smoke") scene.SetPose(who, item.P.Id, config.RpPoses != null && config.RpPoses.TryGetValue(type, out var posed) ? posed : RpPoseFirst);
            if(SelfActor()?.Address == who) scene.SetLips(who, item.P.Id, item.P.Rig.Kind == "sweet" ? config.RpLollyAt : config.RpLipAt);
            if(SelfActor()?.Address == who && !config.RpIce || RpFluffy(item.P)) item.P.IceOn = false;   // (marshmallows: only when they're asked for)
            // (an empty one: nothing in it, nothing on it)
            if(fill <= 0 && PropScene.Open(item.P.Rig)) { item.P.IceOn = false; scene.Dress(item.P.Id, Top.None, item.P.Dress); }
            if(SelfActor()?.Address == who) (item.Key, item.Host) = (RpNewKey(), rpHostName);
            item.P.ByHand = PropArms.All.ContainsKey(item.P.Like);
            item.P.Turned = RpHowOf(type, item.P.Rig).Turned;
            RpLookOf(item);
            rpItems[item.P.Id] = item;
            return item;
        } catch(Exception ex) { why = ex.Message; return null; }
    }

    /// <summary>What a hand has - not what it's only just putting away.</summary>
    private RpItem? RpHas(nint who, int side) => RpHeld(who, side) is { Going: false } item ? item : null;

    /// <summary>Put away as a hand does: down with it first. (Not in a hand: just gone.)</summary>
    private void RpLetGo(long id) {
        if(!rpItems.TryGetValue(id, out var item) || item.Going) return;
        var p = item.P;
        // (one that's lent for a drink: it's at their back, and gone there. The hand stays for the next)
        if(p.Kept && !p.Busy && item.Shown) { if(item.PutBy < 0) item.PutBy = 0; return; }
        // (a pack, one still in it: back in the pocket with them)
        if((p.Brought || p.Pack != null) && p.Busy) { rpScene?.Stop(p.Owner, p.Id); return; }
        if(p.Side is not { } hand || p.Pack != null || !item.Shown || !rpArms.TryGetValue(((nint)p.Owner, RpSide(hand)), out var arm) || arm.Weight <= .02f) { RpRemove(id); return; }
        if(p.Busy) { rpScene?.Stop(p.Owner, p.Id); if(p.Busy) rpScene?.Break(id); }
        item.Going = true;
        if(rpPlacing == id) rpPlacing = 0;
    }

    private void RpRemove(long id) {
        if(rpItems.TryGetValue(id, out var gone)) looseModels.LooseDrop((nint)gone.P.Owner, gone.Slot);
        rpScene?.Remove(id);
        rpItems.Remove(id);
    }

    /// <summary>All of them gone - yours, everyone's.</summary>
    private void RpClear() {
        RpTumbleStops();                                   // (first: an arm that's back to throw is told by what it holds)
        RpWrecksClear();
        foreach(var item in rpItems.Values) looseModels.LooseDrop((nint)item.P.Owner, item.Slot);
        rpItems.Clear();
        rpScene?.Clear();
        rpArms.Clear();
        leans.Clear();                                     // (with one still there its arm's made again, and what went wrong goes wrong again)
        rpPlacing = 0;
        rpHeads.Clear();
        rpGazes.Clear();
        RpEffectsClear();
    }

    private readonly Retries<nint> rpRests = new();        // (whose props failed. 0: everyone's)

    /// <summary>Something went wrong with this one's props, or with everyone's: none of theirs for a while.</summary>
    private bool RpLeftOut(nint who) => rpRests.Rests(who, clock.Elapsed.TotalSeconds) || rpRests.Rests(0, clock.Elapsed.TotalSeconds);

    /// <summary>(The bone update) something went wrong with one's: theirs are gone, everyone else's stay. A pair's are there again after a while.</summary>
    private void RpPutOff(nint who, Exception ex) {
        Log.Error(ex, $"[props] one's put away - something went wrong. Left out for {rpRests.Failed(who, clock.Elapsed.TotalSeconds):0} s");
        if(SelfActor()?.Address == who) rpSaid = "Something went wrong. See /xllog.";
        foreach(var id in rpItems.Where(i => i.Value.P.Owner == who).Select(i => i.Key).ToArray()) { rpEditsTheirs.Remove(id); RpRemove(id); }
        for(var side = 0; side < 2; side++) {
            // (made ready to be posed already: not left straight out to the side)
            if(rpArms.TryGetValue((who, side), out var arm)) try { RpArmBack(who, arm); } catch(Exception) { }
            leans.Remove((who, side));
        }
        RpForget(who);
        if(!rpItems.ContainsKey(rpPlacing)) rpPlacing = 0;
    }

    /// <summary>One character's put away.</summary>
    private void RpPutAway(nint who) {
        foreach(var id in rpItems.Where(i => i.Value.P.Owner == who).Select(i => i.Key).ToArray()) RpLetGo(id);
        rpPlacing = 0;
    }

    /// <summary>The model's look: the drink's own colour, or what it's been mixed to. A new look is a new model: only for one that isn't there
    /// yet, one whose colour can't be changed on it (RpColour.cs), or one that's to be seen through now, or not any more.</summary>
    internal static void RpLookOf(RpItem item, double now = -1) {
        var p = item.P;
        Vector3? tint = null;
        if(p.Rig.Kind == "drink" && !p.Rig.Can && p.Fill > 0) {   // (a can: its drink's not to be seen)
            var own = Convert.FromHexString(p.Rig.Looks[..6]);
            var shown = new Vector3(MathF.Pow(p.Liquid.X, 1 / 2.2f), MathF.Pow(p.Liquid.Y, 1 / 2.2f), MathF.Pow(p.Liquid.Z, 1 / 2.2f));
            shown = new Vector3(MathF.Round(shown.X * 24), MathF.Round(shown.Y * 24), MathF.Round(shown.Z * 24)) / 24;
            if(Vector3.Distance(shown, new Vector3(own[0], own[1], own[2]) / 255f) > .07f) tint = Vector3.Clamp(shown, Vector3.Zero, Vector3.One);
        }
        var skin = p.Clouded ? "milky" : LeashSkinClassic;
        var look = LookKey(p.Type, skin, tint);
        if(item.Look.Length == 0 || item.LiveOn == 0) { if(item.Look.Length == 0 || !p.Busy) (item.Look, item.ThickAt) = (look, -1); return; }
        if(item.Look == look || SkinPart(item.Look) == skin) item.ThickAt = -1;
        if(p.Busy || item.Look == look) return;
        if(SkinPart(item.Look) != skin) {
            // (empty: as it was till there's something in it again. And only once it's stayed so a moment: someone going through colours)
            if(p.Fill <= 0) return;
            if(item.ThickAt < 0) item.ThickAt = now;
            if(now - item.ThickAt < .3) return;
        } else if(item.LiveOk) return;
        (item.Look, item.ThickAt) = (look, -1);
    }

    // ---------------------------------------------------------------- the UI side, every frame

    private void UpdateRpProps() {
        var me = SelfActor();
        if(rpHeldOn != 0 && !Dalamud.Bindings.ImGui.ImGui.IsMouseDown(Dalamud.Bindings.ImGui.ImGuiMouseButton.Left)) { rpScene?.Release(rpHeldOn); rpHeldOn = 0; }
        if(rpPuffHold && !RpMouseDown) rpPuffHold = false;
        var between = Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas] || Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas51];
        if(!config.Enabled) rpKept = null; else if(!between) RpTakeKept();
        if(rpItems.Count == 0) return;
        if(config.Enabled && between) RpKeepMine();
        if(!config.Enabled || Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas] || Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas51]) { RpClear(); return; }
        using var lentEnds = Spare.List(out List<long> ends);
        var mineGone = false;
        foreach(var (id, i) in rpItems) if(!ObjectAlive((nint)i.P.Owner)) { ends.Add(id); mineGone |= i.From.Length == 0; }
        if(mineGone) RpKeepMine();
        foreach(var id in ends) RpRemove(id);
        // (a lighter lent to light one with: done with)
        if(rpLightNext is { } next) {
            // (there to be seen first: a stand-in takes a moment)
            var waited = clock.Elapsed.TotalSeconds - next.Since;
            if(!rpItems.TryGetValue(next.One, out var one) || !rpItems.TryGetValue(next.With, out var with)) rpLightNext = null;
            else if(RpModelOf((nint)with.P.Owner, with.Slot) != 0 && waited > .25 || waited > 3) { rpLightNext = null; RpDo(one, Use.LightUp, next.With); }
        }
        RpMoreStep(Math.Clamp(lastDt, 0, .1f));
        if(RpPuffDue() is { } puffed) RpDo(puffed, Use.Puff);
        if(me != null) RpAutoPuffs(me.Address);
        RpRoomsStep();
        if(rpTakeNext is { } take) {
            var waited = clock.Elapsed.TotalSeconds - take.Since;
            if(!rpItems.TryGetValue(take.One, out var one) || !rpItems.TryGetValue(take.Pack, out var pack)) rpTakeNext = null;
            else if(RpModelOf((nint)pack.P.Owner, pack.Slot) != 0 && RpModelOf((nint)one.P.Owner, one.Slot) != 0 && waited > .25 || waited > 3) {
                rpTakeNext = null;
                RpDo(one, Use.TakeOne, take.Pack);
                if(!one.P.Busy) rpScene?.Untuck(take.One);
            }
        }
        // (never taken out: gone with its pack)
        ends.Clear();
        foreach(var (id, i) in rpItems) if(i.From.Length == 0 && i.P is { Pack: not null, Busy: false } && rpTakeNext?.One != id && rpWithNext?.One != id) ends.Add(id);
        foreach(var id in ends) RpRemove(id);
        ends.Clear();
        foreach(var (id, i) in rpItems) if(i.Lent && !i.P.Busy && rpLightNext?.With != id && rpTakeNext?.Pack != id && rpWithNext?.With != id && rpWithNext?.One != id && rpStep == null && !(rpMaking != null && i.P.Kept)) ends.Add(id);
        foreach(var id in ends) RpLetGo(id);
        ends.Clear();
        foreach(var by in rpItems.Values) if(by.PutBy >= 0 && (by.PutBy += Math.Clamp(lastDt, 0, .1f)) > .15f) ends.Add(by.P.Id);
        foreach(var id in ends) RpRemove(id);
        RpPlacedLeft(Math.Clamp(lastDt, 0, .1f));
        RpWhoHasModels();
        RpBakeStep();
        foreach(var item in rpItems.Values) {
            if(!item.P.Still && (item.Calm <= RpCalmAfter || (renderFrame + item.P.Id) % 16 == 0)) {
                RpLiveColour(item);
                RpLookOf(item, clock.Elapsed.TotalSeconds);
            }
            if(!item.Near) continue;
            WantRpModel((nint)item.P.Owner, item.Slot, RpLookNow(item));
            if(item.P.Rig.Kind is "smoke" or "vape" or "sweet" or "hose" or "bong" or "food") RpMouthWanted((nint)item.P.Owner);
            // (the flash's own stand-in: ready before it's needed)
            var owner = (nint)item.P.Owner;
            if(item.P.Placed) continue;
            if(item.P.Rig.Kind == "camera") WantRpModel(owner, RpFlashSlot, LookKey("rp_flash", LeashSkinClassic, null));
        }
    }

    private (long One, long With, double Since)? rpLightNext;   // (one to be lit, as soon as the lighter lent for it is there)

    private (long One, long Pack, double Since)? rpTakeNext;   // (one to be taken out of its pack, as soon as both are there)

    /// <summary>A cigarette for this hand, out of a pack in the other one: that one's, or one brought for it. False: no hand for a pack.</summary>
    private bool RpTakeOne(nint who, int side) {
        var other = 1 - side;
        var had = RpHas(who, other);
        if(had != null ? had.P is not { Type: "rp_pack", Busy: false } : toyInHand[other] >= 0 || phoneUp && PhoneHandSide == other) return false;
        if(RpCountOf(who) + (had == null ? 2 : 1) - (RpHas(who, side) != null ? 1 : 0) > RpMost) return false;
        var pack = had ?? RpEquip(who, other, "rp_pack", 0, out rpSaid);
        if(pack == null) return false;
        if(had == null) pack.Lent = pack.P.Brought = true;
        if(RpEquip(who, side, RpSmokeOf("rp_cigarette"), 0, out rpSaid) is not { } one || !rpScene!.Tuck(one.P.Id, pack.P.Id)) { if(had == null) RpRemove(pack.P.Id); return false; }
        rpTakeNext = (one.P.Id, pack.P.Id, clock.Elapsed.TotalSeconds);
        return true;
    }

    // ---------------------------------------------------------------- the bone update

    private void ApplyRpProps() {
        PoseRpProps();
    }

    private void PoseRpProps() {
        if(rpScene is not { } scene) return;
        try {
            RpArmsIdle();
            if(rpItems.Count == 0 && rpArms.Count == 0 && rpHeads.Count == 0 && leans.Count == 0 && !RpSmokeAny && rpWrecks.Count == 0) return;
            StepRpProps(scene);
        } catch(Exception ex) {
            // (never the whole bone update with it: these put away, and that's that)
            Log.Error(ex, $"[props] put away - something went wrong. Left out for {rpRests.Failed(0, clock.Elapsed.TotalSeconds):0} s");
            rpSaid = "Something went wrong. See /xllog.";
            RpClear();
        }
    }

    /// <summary>Arms that are down with nothing to do, let go of: known for where they'd get to (a hand looked for on a table asks each frame), never
    /// posed. (Each was worked out from nothing, every frame, to be put on at a weight of 0 - 8 ms for two.)</summary>
    private void RpArmsIdle() {
        if(rpArms.Count == 0) return;
        using var lent = Spare.List(rpArms, out var now);
        foreach(var (key, arm) in now)
            if(arm.Weight <= 0 && !leans.ContainsKey(key) && RpHeld(key.Who, key.Side) == null && RpHelped(key.Who, key.Side, true) == null) rpArms.Remove(key);
    }

    private unsafe void StepRpProps(PropScene scene) {
        (rpStillWas, rpStillNow, rpPlainWas, rpPlainNow) = (rpStillNow, 0, rpPlainNow, 0);
        RpWhichStill();
        using var lent1 = Spare.Set(out HashSet<nint> owners);
        foreach(var item in rpItems.Values) owners.Add((nint)item.P.Owner);
        foreach(var key in rpArms.Keys) owners.Add(key.Who);
        foreach(var who in rpHeads.Keys) owners.Add(who);
        foreach(var key in leans.Keys) owners.Add(key.Who);
        foreach(var who in scene.Others()) if(ObjectAlive((nint)who)) owners.Add((nint)who);   // (with nothing of their own: held out to them)
        RpLookWho(owners);
        foreach(var who in owners) {
            if(!ObjectAlive(who)) { RpForget(who); continue; }
            if(!RpUnseen(who)) try { RpTiltHead(who); RpTrack(who, true); } catch(Exception ex) { RpPutOff(who, ex); }
        }
        foreach(var edit in rpEditsTheirs.Values) edit.Step(lastDt);
        scene.Tick(clock.Elapsed.TotalSeconds);
        // (a hand over what stands there: down to it with them)
        foreach(var to in scene.Reaches) {
            rpReaches[((nint)to.Actor, RpSide(to.Side))] = (to.Wrist, Environment.TickCount64);
            if(SelfActor()?.Address == (nint)to.Actor) leanLooks = Math.Max(leanLooks, Environment.TickCount64 - 250);
        }
        using var lent2 = Spare.List(out List<nint> posed);
        using var lent3 = Spare.List(rpArms, out var now3);
        foreach(var (key, arm) in now3) try {
            if(!rpArms.ContainsKey(key)) continue;         // (their other one failed: put away)
            var item = RpHeld(key.Who, key.Side);
            // (that hand's on someone now: what it had is out of the way, and there again after)
            var stowed = item is { Going: false, P.Mouth: false } && RpStowed(key.Who, key.Side);
            if(stowed && item!.P.Busy) scene.Break(item.P.Id);
            // (round a flame, whatever's its own; else its own; else on what's in the other)
            var helps = RpHelped(key.Who, key.Side, item == null);
            var lean = item == null && helps == null && leans.TryGetValue(key, out var onIt) ? onIt : null;
            // (how it's held still being worked out: a hand that's down waits for it, one that's up stays as it is)
            var unseen = RpUnseen(key.Who);
            var ready = unseen || arm.Length < .01f || (helps is { } other ? RpHelpReady(other, arm) : item == null || RpGripsReady(item, arm, arm.WorldScale));
            // (a toy just put away for it: on from where that has the hand)
            if(ready && item is { Going: false } && arm.Weight <= 0 && toyboxRuns.Count > 0 && toyboxRuns.TryGetValue(key, out var toy) && toy.Leaving) RpFromToy(key.Who, key.Side, arm, toy.Rise.At);
            if(!ready && arm.Weight <= 0) { RpArmBack(key.Who, arm); continue; }
            if(unseen) arm.Missed = MathF.Min(arm.Missed + Math.Clamp(lastDt, 0, .1f), 2);
            var past = item == null && helps == null && lean == null && !unseen ? RpFollows(key.Who, key.Side) : null;
            if(ready && !unseen && (helps != null || item != null)) RpAim(key.Who, key.Side, arm, item, helps);
            else if(past != null) RpThrowPast(arm, key.Who, key.Side, past);
            // (round a bar: how, still being worked out)
            if(lean is { Thick: > 0 } round && arm.Form is { } theirHand && !LeanRoundReady(round.Thick, theirHand, arm.HandLength * arm.WorldScale)) { if(arm.Weight <= 0) RpArmBack(key.Who, arm); continue; }
            if(!unseen && lean != null) LeanAim(key.Who, key.Side, arm, lean);
            // (what's shaken, what's at the lips: right where that has it. Not seen: from where it's to be, when they are again)
            arm.Exact = item is { P: { Busy: true, AtLips: true } or { Wind: > 0 } } && helps == null;
            if(!unseen) RpEvenHand(arm, lastDt, lean != null || past != null || ready && (helps != null || item != null), arm.Exact || item is { P: { Busy: true, Rig.Kind: "shaker" } });
            else arm.Even?.Forget();
            RpRise(arm, lastDt, (stowed ? -7f : past != null ? past.Since < .46f ? 2 : -1.9f : lean != null ? lean.Going ? -1.9f : arm.Weight < .3f && leanBodies.TryGetValue(key.Who, out var goes) && goes.ToGo > .20f ? -.4f : 1.9f : (item == null || item.Going) && PhoneIn(key.Who, key.Side) ? -4f : item is { Going: true } ? -1.6f : helps is { Type: "lid" } ? 1.35f : item != null && helps == null && RpPackRate(item.P) is { } packed ? packed : item is { P: { Mouth: true, AtLips: true } } && helps == null ? 1.25f : item != null ? item.P.Busy ? 2.6f : 1.55f : helps is { } on ? on.Type is "cap" or "crown" ? 1.25f : on.Type == "flame" ? 1.75f : 1.6f : arm.Type is "cap" or "crown" ? -1.05f : -1.5f));
            if(stowed && arm.Weight <= 0) { RpArmBack(key.Who, arm); continue; }
            if(arm.Frame != renderFrame) { if(item == null && helps == null && lean == null) rpArms.Remove(key); continue; }
            if(RpPoseArm(key.Who, key.Side, arm, helps == null ? item : null)) {
                if(!posed.Contains(key.Who)) posed.Add(key.Who);
                RpCarryPhone(key.Who, key.Side, arm);
            } else RpArmBack(key.Who, arm);
            if(item == null && helps == null && (lean == null || lean.Going) && arm.Weight <= 0) rpArms.Remove(key);
        } catch(Exception ex) { RpPutOff(key.Who, ex); }
        lastDtRp = Math.Clamp(lastDt, 0, .1f);
        // (a hand that's down again: what it had's put away)
        using var lentGone = Spare.List(out List<long> gone);
        foreach(var i in rpItems.Values) if(i.Going && (i.P.Side is not { } was || !rpArms.TryGetValue(((nint)i.P.Owner, RpSide(was)), out var down) || down.Weight <= 0)) gone.Add(i.P.Id);
        foreach(var id in gone) RpRemove(id);
        foreach(var item in rpItems.Values) {
            var most = (item.Going || item.P.Side is { } on && !item.P.Mouth && RpStowed((nint)item.P.Owner, RpSide(on))) && item.P.Side is { } side && rpArms.TryGetValue(((nint)item.P.Owner, RpSide(side)), out var held) ? Math.Clamp((held.Weight - .04f) / .30f, 0, 1) : 1;
            if(item.PutBy >= 0) most = MathF.Min(most, 1 - Math.Clamp(item.PutBy / .14f, 0, 1));
            item.There = item.Hidden ? most : item.Shown ? MathF.Min(most, item.There + lastDtRp / .22f) : item.There;
        }
        using var lent4 = Spare.List(rpItems.Values, out var now4);
        foreach(var item in now4) try {
            if(!rpItems.ContainsKey(item.P.Id)) continue;
            if(!item.P.Placed && RpUnseen((nint)item.P.Owner)) RpHide(item);
            else { item.Hidden = false; if(item.P.Pack == null && !RpRests(item) && !RpStandsBaked(item)) RpPlace(item); }
        } catch(Exception ex) { RpPutOff((nint)item.P.Owner, ex); }
        using var lent5 = Spare.List(rpItems.Values, out var now5);
        foreach(var item in now5) try {
            if(item.P.Pack != null && !item.Hidden && rpItems.ContainsKey(item.P.Id)) RpPlace(item);   // (as its pack's drawn)
        } catch(Exception ex) { RpPutOff((nint)item.P.Owner, ex); }
        RpEffects(scene);
        RpPoseWrecks();
        RpHear(scene);
        RpSmokeStep(scene);
        foreach(var who in posed) { RecordPre(who); Follow(who); }
    }

    private void RpForget(nint who) {
        rpHeads.Remove(who);
        rpGazes.Remove(who);
        rpLips.Remove(who);
        rpSeams.Remove(who);
        rpLipsOff.Remove(who);
        rpMouths.Remove(who);
        rpScene?.Untrack(who);
        foreach(var id in rpItems.Where(i => i.Value.P.Owner == who).Select(i => i.Key).ToArray()) rpItems.Remove(id);
        foreach(var side in new[] { 0, 1 }) rpArms.Remove((who, side));
    }

    /// <summary>A pack brought up and taken away, the hand that takes one out of it: how fast (a second). Null: as any.</summary>
    internal static float? RpPackRate(Prop p) => p.Brought ? p.Busy && !p.Leaving ? 2.4f : -1.35f : p.Pack != null ? p.Reaching ? 1.2f : -1.6f : p.Goal != null ? 1.2f : null;

    /// <summary>Where someone is, for the scene: their lips, their shoulders, where each hand holds a thing by itself.
    /// <paramref name="posing"/>: the arms that hold one put back as the game had them, to be posed from there.</summary>
    private unsafe bool RpTrack(nint who, bool posing = false) {
        var pose = Pose(who, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(who, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var body = HandBody(who);
        RpNewBody(who, body, pose);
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
                if(held != null || !posing || RpHelped(who, side, true) != null || leans.ContainsKey((who, side))) rpArms[(who, side)] = arm;
            }
            arm.Has = held != null;
            // (a hand doing something else - a sign, a grab, the phone: the prop stays in it, the arm's theirs)
            if(posing && rpArms.ContainsKey((who, side)) && !HandsPosed(who, hand) && !HandsPosed(who, fore)) {
                arm.Starts.Clear();
                arm.Touched.Clear();
                foreach(var index in Subtree(body, pose, ArmTop(body, pose, side, upper))) {
                    var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
                    if(bone == null) continue;
                    var start = StartAfterPhone(body, who, index, *bone);
                    *bone = start;
                    arm.Starts[index] = start;
                }
                if(Read(pose, upper, out var animUpper, out _) && Read(pose, fore, out var animFore, out _) && Read(pose, hand, out var animHand, out _))
                    arm.AnimHand = Vector3.Transform(animHand - animUpper, Quaternion.Inverse(heading)) / MathF.Max(.05f, Vector3.Distance(animUpper, animFore) + Vector3.Distance(animFore, animHand));
                ResetToReference(body, pose, upper, arm.Touched);
                arm.Frame = renderFrame;
            }
            if(!Read(pose, upper, out var shoulder, out _) || !Read(pose, fore, out var elbow, out _) || !Read(pose, hand, out var wrist, out _)) return false;
            arm.Shoulder = shoulder;
            arm.WorldScale = MathF.Max(rootScale.Y, .05f);
            arm.Heading = heading;
            arm.Length = Vector3.Distance(shoulder, elbow) + Vector3.Distance(elbow, wrist);
            // (as it's drawn, once that's been seen: a hand made bigger is that much further to its fingers)
            arm.HandLength = arm.DrawnPalm > 0 ? arm.DrawnPalm : PalmNormal(body, pose, side, out _, out var fingers, out _) ? Math.Clamp(fingers.Length(), .03f, .2f) : .085f;
            arm.Form = arm.DrawnForm ?? RpFormOf(body, pose, side) ?? arm.Form;
            var outward = side == 0 ? 1f : -1f;
            // (held in front of the chest; a balloon out to the side, clear of the face)
            var rest = held?.P.Rig.Kind switch { "rope" => new Vector3(outward * .34f, -.42f, .52f), "gift" or "box" or "ashtray" => new Vector3(outward * .10f, -.62f, .52f), "crate" => new Vector3(outward * .12f, -.93f, .13f), "hookah" => new Vector3(outward * .04f, -.42f, .66f), _ => new Vector3(outward * .06f, -.46f, .68f) };
            if(held?.P is { Rig.Kind: "smoke" } smoke) rest = smoke.Pose switch { 1 => new Vector3(outward * .31f, .24f, .50f), 2 => new Vector3(outward * .02f, -.34f, .66f), 4 => new Vector3(outward * -.114f, .116f, .449f), 3 => new Vector3(outward * .06f, -.44f, .60f), _ => new Vector3(outward * .08f, -.48f, .64f) };
            else if(held?.P.Rig.Kind == "lighter") rest = new Vector3(outward * .02f, -.36f, .64f);
            if(held != null && SlappyProps.PropScene.IdleOf(held.P) is { } put) rest = put with { X = put.X * outward };
            if(held != null && rpScene is { } sees) rest = sees.Beside(held.P, rest, outward, posing ? Math.Clamp(lastDt, 0, .1f) : 0);
            if(held?.P is { Rig.Kind: "purse" } purse) rest = OwnSide(RpPurseRest(purse, posing ? RpPurseSway(arm, outward, Math.Clamp(lastDt, 0, .1f)) : arm.Sway), outward);
            if(held != null) rest = RpHeldClear(who, side, held.P, rest, outward, arm.Length, rootScale.Y, Vector3.Transform(shoulder - RpMidShoulders(body, pose, shoulder), Quaternion.Inverse(heading)));
            if(held != null) rest += RpEditOf(held).Move;
            if(held?.P is { Rig.Kind: "pistol" } pistol) rest = OwnSide(PropScene.PistolPoses[pistol.Pose].At + (posing ? RpPurseSway(arm, outward, Math.Clamp(lastDt, 0, .1f)) : arm.Sway) * (pistol.Pose == 0 ? .30f : .05f), outward) + RpEditOf(held).Move;
            arm.MidShoulder = Vector3.Transform(shoulder - RpMidShoulders(body, pose, shoulder), Quaternion.Inverse(heading));
            if(posing && held?.P is { } swings && PropScene.Gym(swings)) RpPurseSway(arm, outward, Math.Clamp(lastDt, 0, .1f));
            var most = held?.P is { Rig.Kind: "purse" } hangs && !RpCrooked(hangs) || held?.P.Rig.Kind == "pistol" ? RpPurseReach : .98f;   // (what's in the hand, not the wrist)
            if(rest.Length() > most) rest = Vector3.Normalize(rest) * most;
            if(held is { Resize: true }) (held.P.Size, held.Resize) = (RpSizeBy(who, rootScale.Y * arm.Length, held.P.Rig.Kind == "purse") * RpTypeSize(held.P.Type), false);
            // (one in the lips: in neither hand, but as big)
            if(side == 0) foreach(var item in rpItems.Values) if(item.Resize && item.P.Owner == who && item.P is { Mouth: true, Side: null }) (item.P.Size, item.Resize) = (RpSizeBy(who, rootScale.Y * arm.Length) * RpTypeSize(item.P.Type), false);
            shoulders[side] = World(shoulder);
            grips[side] = World(shoulder + Vector3.Transform(rest, heading) * arm.Length);
            reach = MathF.Max(reach, arm.Length * 1.14f * rootScale.Y);
        }
        // (their front pockets: just out of the hip, as wide as they are at the shoulders)
        Span<Vector3> pockets = stackalloc Vector3[2];
        var hips = default(Quaternion);
        if(BoneIndex(body, pose, "j_kosi") is >= 0 and var pelvis && Read(pose, pelvis, out _, out var pelvisTurn)) {
            var hipWay = Quaternion.Normalize(pelvisTurn * Quaternion.Inverse(RestTurn(pose, pelvis)));
            for(var side = 0; side < 2; side++) {
                int leg = BoneIndex(body, pose, $"j_asi_a_{SideName[side]}"), upper = BoneIndex(body, pose, $"j_ude_a_{SideName[side]}");
                if(leg < 0 || upper < 0 || !Read(pose, leg, out var hip, out _)) continue;
                Vector3 legRest = RestTransform(pose, leg).At, armRest = RestTransform(pose, upper).At;
                var wide = MathF.Abs(armRest.X);
                var outward = side == 0 ? 1f : -1f;
                pockets[side] = World(hip + Vector3.Transform(new Vector3(outward * (wide * 1.12f - MathF.Abs(legRest.X)), .055f * MathF.Abs(armRest.Y - legRest.Y), wide * .58f), hipWay));
                hips = Quaternion.Normalize(rootTurn * hipWay);
            }
            if(pockets[0] == default || pockets[1] == default) (pockets[0], pockets[1], hips) = (default, default, default);
        }
        var headRest = RestTurn(pose, head);
        var face = Quaternion.Normalize(headTurn * Quaternion.Inverse(headRest));
        var lips = headAt + Vector3.Transform(KissLipsOf(who, pose, head, headRest, KissUnit(body, pose, pose->Skeleton->ReferencePose.Length)), face);
        // (where the lips meet, if this face's been read)
        Vector3? seam = null;
        var hang = .24f;
        var corner = Vector3.Zero;
        if(rpMouths.TryGetValue(who, out var mouth) && mouth.Shape is { } shape) {
            var unit = KissUnit(body, pose, pose->Skeleton->ReferencePose.Length);
            seam = headAt + Vector3.Transform(KissLipsBase(who, pose, head, headRest, unit) - new Vector3(0, 0, .004f * unit) + shape.Off, face);
            hang = RpHangOf(who, mouth, shape, rootScale.Y);
            if(shape.Side is { } side) corner = side * rootScale.Y;
        }
        // (as it's drawn: Customize+ may have it bigger, or elsewhere. Known all along, not only while there's a face on it:
        // found out as a puff's face began, the hand went for where the mouth wasn't, and snapped over just before it)
        // (measured on the head itself, the frame before: what was measured for the arms isn't gone on with while they're down -
        // one between the lips then stayed where the head had been)
        var measured = RpHeadShiftNow(who, pose, head);
        if(posing) RpHeadIs(who, pose, head);
        // (known for a while: right with it, a knock too - only what's just been found out is gone over to)
        var knownFor = rpHeadKnown[who] = measured == null ? 0 : Math.Min(rpHeadKnown.GetValueOrDefault(who) + 1, 1000);
        var shift = measured ?? DeltaOf(BodyFor(who), head);
        if(measured == null && shift.IsIdentity && faceWrites.TryGetValue(who, out var worn)) shift = worn.DrawnShift;
        if(!float.IsFinite(shift.M11) || !float.IsFinite(shift.M41) || shift.Translation.Length() > .3f || Vector3.Distance(Vector3.Transform(lips, shift), lips) > .15f) shift = Matrix4x4.Identity;
        // (and whatever comes to be known late - that, a face read - gone over to)
        var toFace = Quaternion.Inverse(face);
        var known = rpLipsOff.TryGetValue(who, out var off) && renderFrame - off.Frame <= 5;
        // (off and on again without a jolt: a weight on a spring, stopped as it gets there)
        var dt = Math.Clamp(lastDt, 0, .1f);
        void Over(ref Vector3 at, ref Vector3 by, Vector3 to) {
            const float stiff = 7.5f;
            if(!known) { (at, by) = (to, Vector3.Zero); return; }
            var gap = at - to;
            // (there: with it from then on, not after it)
            if(measured != null && gap.Length() < (knownFor > 40 ? .04f : .004f)) { (at, by) = (to + gap * MathF.Exp(-dt * (knownFor > 40 ? 60 : 20)), Vector3.Zero); return; }
            var push = (by + gap * stiff) * dt;
            var left = MathF.Exp(-stiff * dt);
            (at, by) = (to + (gap + push) * left, (by - push * stiff) * left);
        }
        Over(ref off.Lips, ref off.LipsBy, Vector3.Transform(Vector3.Transform(lips, shift) - lips, toFace));
        Over(ref off.Seam, ref off.SeamBy, Vector3.Transform(Vector3.Transform(seam ?? lips, shift) - lips, toFace));
        off.Hang = !known ? hang : off.Hang + (hang - off.Hang) * (1 - MathF.Exp(-dt * 6));
        off.Frame = renderFrame;
        rpLipsOff[who] = off;
        hang = off.Hang;
        if(seam != null) seam = lips + Vector3.Transform(off.Seam, face);
        lips += Vector3.Transform(off.Lips, face);
        if(seam is { } there) rpSeams[who] = World(there); else rpSeams.Remove(who);
        rpLips[who] = (new SlappyProps.Pose(World(lips), Quaternion.Normalize(rootTurn * face)), rootScale.Y);
        try {
            RpSceneNow().Track(who, new ActorPose(new SlappyProps.Pose(World(lips), Quaternion.Normalize(rootTurn * face)), grips[1], grips[0], shoulders[1], shoulders[0], Math.Clamp(reach, .05f, 9f), Quaternion.Normalize(rootTurn * heading),
                pockets[1], pockets[0], hips, seam is { } spot ? World(spot) : default, hang, corner, rpRooms.GetValueOrDefault(who), rootScale.Y));
        } catch(ArgumentException) { return false; }
        return true;
    }

    /// <summary>How you've moved and turned the hand that holds one (yours: kept per prop and hand; a pair's: as sent).</summary>
    private SignEditData RpEditOf(RpItem item) => RpDraggedBy(item) is var by && by != Vector3.Zero ? RpEditKept(item) is var kept ? kept with { Move = kept.Move + by } : kept : RpEditKept(item);
    private SignEditData RpEditKept(RpItem item) {
        if(item.P.Side is not { } hand) return SignEditData.None;
        if(item.From.Length > 0) return rpEditsTheirs.TryGetValue(item.P.Id, out var theirs) ? theirs.Shown : SignEditData.None;
        return config.RpEdits != null && config.RpEdits.TryGetValue($"{RpHoldType(item.P)}:{RpSide(hand)}", out var kept) && SignEditRead(kept) is { } e ? e : SignEditData.None;
    }

    private readonly Dictionary<nint, (Vector3 Lips, Vector3 Seam, float Hang, int Frame, Vector3 LipsBy, Vector3 SeamBy)> rpLipsOff = ByAddress.Map<(Vector3 Lips, Vector3 Seam, float Hang, int Frame, Vector3 LipsBy, Vector3 SeamBy)>();   // (the drawn mouth, off the bones' - the face's frame)
    private readonly Dictionary<nint, int> rpHeadKnown = ByAddress.Map<int>();   // (frames in a row the drawn head's been measured)
    private readonly Dictionary<long, RpEditSeen> rpEditsTheirs = new();

    private const float RpRollStep = 10 * MathF.PI / 180;
    private const float RpTucked = 28 * MathF.PI / 180;

    /// <summary>The hand turned round what it holds to where the arm has it easiest: a step either way from where it is, and now
    /// and then all the way round - taken only if it's clearly better, so it doesn't go back and forth.</summary>
    internal static float RpRollFor(HandPlaceArm arm, RpGripped hold, Vector3 grip, Vector3 axis, Vector3 side, float knuckles, float toTable, float roll, bool allRound) {
        axis = SafeNormal(axis, Vector3.UnitY);
        // (atMost: a way that costs as much or more isn't taken - how much more needn't be known)
        float Cost(float r, float atMost = 1e30f) {
            var (w, f, n) = hold.Hand(grip, axis, Vector3.Transform(side, Quaternion.CreateFromAxisAngle(axis, r)), knuckles);
            return arm.Try(GripOf(HandPlace.Shoulder + w * toTable, f, n), f, n, atMost);
        }
        var best = roll;
        var least = Cost(roll);
        if(allRound) for(var k = -5; k <= 6; k++) { var r = k * MathF.PI / 6; var c = Cost(r, least * .75f - 1); if(c < least * .75f - 1) { least = c; best = r; } }
        for(var way = -1; way <= 1; way += 2) { var c = Cost(best + way * RpRollStep, least - .15f); if(c < least - .15f) { least = c; best += way * RpRollStep; break; } }
        return best;
    }

    /// <summary>Which way round the hand is to a prop's up, by how a hand is there by itself.</summary>
    internal static Vector3 RpSideWay(RpGripped hold, Vector3 fingers, Vector3 palm) {
        var thumb = Vector3.Cross(palm, fingers);
        return fingers * hold.Side.X + palm * hold.Side.Y + thumb * hold.Side.Z;
    }

    /// <summary>Something for a hand to be on that isn't held in it.</summary>
    internal readonly record struct RpOn(Vector3 At, Vector3 Axis, RpHow How, string Type, float Size, Vector3? Toward, bool Theirs, float Open = 0);

    /// <summary>A flame to be round; or (an empty hand) what's held in the other that this one's on too.</summary>
    private RpOn? RpHelped(nint who, int side, bool empty) {
        if(rpScene is not { } scene || PhoneIn(who, side)) return null;   // (the phone's in that hand)
        // (what somebody holds out to them)
        if(empty && scene.TakingOf(who, RpHand(side)) is { } takes && rpItems.TryGetValue(takes.Item, out var out_)) return RpTakes(out_, takes);
        if(scene.AssistOf(who, RpHand(side)) is { } flame) return new RpOn(flame.At, flame.Up, RpShieldHow, "flame", 1, flame.Toward, false);
        // (a bottle's cap: where that's drawn)
        if(scene.CapOf(who, RpHand(side)) is { } cap && rpItems.TryGetValue(cap.Item, out var bottle))
            return new RpOn(bottle.Shown ? bottle.DrawnAt + Vector3.Transform(((cap.Local ?? new Vector3(bottle.P.Rig.Cap) + new Vector3(0, 0, .014f + bottle.P.CapUp)) - bottle.P.Rig.Anchor) * bottle.P.Size, bottle.DrawnTurn) : cap.At, cap.Axis, RpOnHow(cap.How), cap.How ?? "cap", cap.Size, cap.Toward, false, cap.Open);
        if(!empty || RpHeld(who, 1 - side) is not { P: { Second: true } p } both) return null;
        // (where the one that has it really has it, on its way or as far as that goes: this one's never beside it)
        var by = both.Shown && both.WasFor is { } told ? Quaternion.Normalize(both.DrawnTurn * Quaternion.Inverse(told.Turn)) : Quaternion.Identity;
        var at = p.World(new Vector3(0, 0, PropScene.ShakeSecond));
        if(both.Shown && both.WasFor is { } was) at = both.DrawnAt + p.Grip.At - was.At + Vector3.Transform(at - p.Grip.At, by);
        return new RpOn(at, Vector3.Transform(p.Grip.Axis(Vector3.UnitZ), by), RpSecondHow, p.Type + "+", p.Size, p.OtherWay is { } way ? Vector3.Transform(way, by) : null, true);
    }

    /// <summary>Where the hand goes for a prop as the scene has it now. <paramref name="on"/>: on that, instead.</summary>
    private unsafe void RpAim(nint who, int side, RpArm arm, RpItem? held, RpOn? on) {
        var second = on != null;
        if(arm.Length < .01f || !Root(who, out var rootAt, out var rootTurn, out var rootScale)) return;
        var scale = MathF.Max(rootScale.Y, .05f);
        var frame = Quaternion.Normalize(rootTurn * arm.Heading);
        var back = Quaternion.Inverse(frame);
        var outward = side == 0 ? 1f : -1f;
        var item = held!;                                  // (only looked at when it's not on something else)
        var p = second ? null! : item.P;
        var shoulder = rootAt + Vector3.Transform(arm.Shoulder * rootScale, rootTurn);
        Vector3 Own(Vector3 way) => OwnSide(Vector3.Transform(way, back), outward);
        Vector3 World(Vector3 way) => Vector3.Transform(OwnSide(way, outward), frame);
        (arm.ShoulderWorld, arm.FrameWorld) = (shoulder, frame);
        if(!second && arm.Form != null && p.Wind > 0 && p.Arm is { } throws) { if(arm.Gym) arm.Gym = false; arm.Throwing = p.Swung > 0; RpThrowHand(arm, item, throws, p.Wind, scale, outward); return; }
        (arm.ThrowsFrom, arm.Throwing) = (null, false);
        if(!second && arm.Form != null && RpCrooked(p)) { RpCrookHand(arm, item, scale, outward); return; }
        if(!second && arm.Form != null && p.Arm is { } gymArm) { RpGymHand(arm, item, gymArm, scale, outward); return; }
        if(!second && p.Rig.Kind == "book" && p.ToBe is { } lies && arm is { Gym: true, Hold: not null, Over.Known: true }) { RpBookDown(arm, item, lies, scale, outward); return; }
        if(arm.Gym) { arm.Gym = false; if(!second) arm.Type = string.Empty; }
        var carrying = held != null && arm.Form != null && RpCarries(held.P) && rpLips.ContainsKey(who);
        if(carrying) {
            RpCarryOn(who, arm, held!, scale, outward);
            if(!second && !p.Placing) { RpCarriedHand(arm, item, scale, outward); return; }
        }
        arm.Carried = null;
        // (the last ones out by a little - a wrist that doesn't go so far, an arm too short: made up for while it's at something)
        if(!second) {
            var out_ = p.Busy && !p.Mouth && item.Shown && item.Over >= 1 && arm.Weight >= 1 ? Vector3.Transform(arm.Miss, frame) : Vector3.Zero;
            var ease = 1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * (p.Busy ? 5 : 8));
            arm.Off = p.Busy ? arm.Off + out_ * ease : arm.Off * (1 - ease);
            var most = .07f * scale;
            if(!float.IsFinite(arm.Off.LengthSquared())) arm.Off = Vector3.Zero;
            else if(arm.Off.Length() > most) arm.Off = Vector3.Normalize(arm.Off) * most;
        }
        var past = on == null ? arm.Off : Vector3.Zero;
        // (brought somewhere: the hand as it's to be there, and the arm goes over to that by its joints)
        var brought = !second && p.ToBe != null && RpFrom(arm, p, carrying, outward, scale);
        var to = second ? default : brought ? p.ToBe!.Value : p.Grip;
        arm.GripWorld = (on?.At ?? to.At) + past;
        var grip = Own(arm.GripWorld - shoulder);
        // (how a hand is there by itself - eased: from one part of the tables to another it can turn a good way)
        var (fingers, palm) = arm.Placed.Arm.Natural(HandPlace.Shoulder + grip * (HandPlace.Arm / (arm.Length * scale)));
        var type = on?.Type ?? RpArmType(p);
        var size = on?.Size ?? p.Size;
        var moved = arm.Weight > .2f && arm.Hold != null && (arm.Type != type || !second && p.Brought && p.Busy && !arm.WasBusy);   // (or a pack out of a pocket, by a hand that's still up from something)
        if(moved && !second && p.Rig.Kind == "purse" && item.Shown) item.Over = 0;
        var k = arm.Type != type || arm.NaturalPalm == Vector3.Zero ? 1 : 1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * 9);
        // (brought somewhere: which way round it is there was looked for from how a hand was then. Gone on easing, that took the hand round with it, half folded)
        if(brought && arm.Brought && k < 1) k = 0;
        arm.NaturalFingers = SafeNormal(Vector3.Lerp(arm.NaturalFingers, fingers, k), fingers);
        arm.NaturalPalm = SafeNormal(Vector3.Lerp(arm.NaturalPalm, palm, k), palm);
        if(!second) item.Idle = Math.Clamp(item.Idle + Math.Clamp(lastDt, 0, .1f) * (p.Busy ? -4 : 4), 0, 1);
        if(!second && !carrying && !brought && item.Idle > 0) {
            var idle = SmoothStep(item.Idle);
            // (a cigarette just held: out of the back of the hand as that hangs there)
            if(p.Rig.Kind == "smoke" && p.Pose is 0 or 3) p.Grip = p.Grip with { Turn = Quaternion.Slerp(p.Grip.Turn, RpSmokeRest(World(-arm.NaturalPalm)), idle) };
            // (turned as you've set it, while it's only held)
            var edit = RpEditOf(item);
            if(edit.Turn.X != 0 || edit.Turn.Y != 0 || edit.Turn.Z != 0)
                p.Grip = p.Grip with { Turn = Quaternion.Normalize(Quaternion.Slerp(Quaternion.Identity, Quaternion.Normalize(frame * edit.Turn * back), idle) * p.Grip.Turn) };
            to = p.Grip;
        }
        var again = arm.Type != type || arm.Hold == null || arm.HoldFor != (size, scale, arm.Form) || MathF.Abs(arm.HoldPalm - arm.HandLength) > .01f * arm.HandLength;
        if(arm.Form == null) return;
        if(again) { arm.Hold = RpGripFor(on?.How ?? RpOutHow(p), arm.Form, arm.HandLength * scale, size, second ? RpHelpSpot(on!.Value) : p.Rig.Anchor.Z); arm.HoldFor = (size, scale, arm.Form); arm.HoldPalm = arm.HandLength; }
        var hold = arm.Hold!;
        arm.Type = type;
        arm.Second = second;
        var axis = SafeNormal(Own(on?.Axis ?? to.Axis(hold.How.Barred ? Vector3.UnitX : Vector3.UnitZ)), Vector3.UnitY);
        var knuckles = arm.HandLength * scale;
        var toTable = HandPlace.Arm / (arm.Length * scale);
        if(!second && hold.How.Barred) {
            // (a bar: the hand either way round on it. Chosen as it's picked up, and as it's brought somewhere; kept in between)
            if(again || brought && !arm.Brought || p.Rig.Kind == "purse" && arm.Weight < .15f) {
                float One(Vector3 along) { var by = p.HandWay is { } there ? Own(there) : Vector3.Zero;
                    if(brought && by != Vector3.Zero) return RpBringing.Hard(hold, grip, along, RpAcross(along, by, Vector3.UnitY), knuckles, toTable);
                    if(!brought) arm.Over.Nowhere();
                    arm.Over.Round(hold, grip, along, RpSideWay(hold, arm.NaturalFingers, arm.NaturalPalm), knuckles, toTable, out var least, true); return least; }
                // (brought somewhere: the way round it's held already, unless that's a good deal harder - else it was let spin round in the fist)
                var (one, other) = (One(axis), One(-axis));
                if(brought) { if(arm.BarIs < 0) one += 45; else other += 45; }
                arm.BarWay = other < one ? -axis : axis;
            }
            // (brought back: the way round it was held before)
            if(!brought && arm.Brought && arm.HeldBar != Vector3.Zero) arm.BarWay = arm.HeldBar;
            if(Vector3.Dot(axis, arm.BarWay) < 0) axis = -axis;
            arm.BarWay = axis;
            if(!brought) (arm.HeldBar, arm.BarIs) = (axis, Vector3.Dot(axis, Own(to.Axis(Vector3.UnitX))) < 0 ? -1 : 1);
        }
        // (looked for only while it's on the move, sixty times a second at most)
        // (one that's to face a way: the hand on the side of it that a hand is there)
        var sideWay = RpSideWay(hold, arm.NaturalFingers, arm.NaturalPalm);
        // (what's carried: the way round it's carried, gone along with it as it's tipped. Against how a hand is there by itself it
        // flipped over as the one passed the other)
        if(carrying && !second) sideWay = Vector3.Transform(arm.Carry!.Side, FromTo(arm.Carry.Up, axis));
        if(hold.How.Faces) {
            var across = Own(to.Axis(Vector3.UnitX));
            if(again) arm.FaceSide = RpBringing.Hard(hold, grip, axis, -across, knuckles, toTable) < RpBringing.Hard(hold, grip, axis, across, knuckles, toTable) ? -1 : 1;
            if(brought) arm.FaceSide = p.HandWay is { } facing ? Vector3.Dot(across, Own(facing)) < 0 ? -1 : 1 : arm.Brought ? arm.FaceSide : RpBringing.Hard(hold, grip, axis, -across, knuckles, toTable) - RpBringing.Hard(hold, grip, axis, across, knuckles, toTable) < (arm.HeldFace > 0 ? -45 : arm.HeldFace < 0 ? 45 : 0) ? -1 : 1;   // (the side it's on already, unless that's a good deal harder)
            else if(arm.Brought) arm.FaceSide = arm.HeldFace;
            else arm.HeldFace = arm.FaceSide;
            if(hold.How.Points) arm.FaceSide = Vector3.Dot(hold.Hand(grip, axis, across, knuckles).Fingers, Own(-to.Axis(Vector3.UnitY))) < 0 == p.Above ? 1 : -1;   // (had from over it, off something flat: the other way round)
            // (what's on it up, by the thumb's side of the hand)
            if(hold.How.Open) { var (_, ahead, out_) = hold.Hand(grip, axis, across, knuckles); arm.FaceSide = Vector3.Dot(Vector3.Cross(out_, ahead), Own(-to.Axis(Vector3.UnitY))) < 0 ? -1 : 1; }
            sideWay = across * arm.FaceSide;
        }
        if(on?.Toward is { } toward) sideWay = Own(toward);
        // (chosen as it's picked up, or moved by its handle; again only on the way to what's done with it. Never by itself: a hand
        // that went on looking turned with every step)
        var away = second || brought ? 1 : p.Away;
        var from = arm.HoldRoll;
        if(carrying && !second) {
            from = 0;                                      // (that's where it's carried)
            // (from the way it's carried, step by step to what's easier: never all the way round to look)
            if(arm.WasAway <= 0) { arm.Roll = arm.RollShown = from; arm.RollBy = 0; (arm.RollGrip, arm.RollAxis) = (grip, axis); }
        }
        var going = !second && p.Busy && (away > arm.WasAway + 1e-5f && away < .98f || p.Placing && p.Reaching && arm.Weight < .85f) && !brought;   // (or on its way to one that's in something)
        var set = !second && !p.Busy && RpEditOf(item) != arm.RollEdit;
        // (done: the way round it had for that's not how it's held. Broken off half way: over to that, not there at once)
        if(!second && arm.WasBusy && !p.Busy) {
            arm.Roll = arm.RollShown = arm.HoldRoll;
            arm.RollBy = 0;
        }
        if(!second) arm.WasBusy = p.Busy;
        // (told which way the hand's to be there: that)
        if(!second && p.HandWay is { } handWay) {
            Vector3 a = RpAcross(axis, sideWay, Vector3.UnitY), b = RpAcross(axis, Own(handWay), Vector3.UnitY);
            if(arm.WasAway <= 0) arm.RollBy = 0;
            arm.Roll = arm.RollShown = MathF.Atan2(Vector3.Dot(axis, Vector3.Cross(a, b)), Vector3.Dot(a, b));
            going = false;
        }
        if(hold.How.Faces || on?.Toward != null) arm.Roll = arm.RollShown = arm.HoldRoll = 0;
        else if(k == 1 && !(carrying && !second)) { arm.RollBy = 0; arm.Roll = arm.RollShown = arm.HoldRoll = RpRollFor(arm.Placed.Arm, hold, grip, axis, sideWay, knuckles, toTable, 0, true); (arm.RollGrip, arm.RollAxis) = (grip, axis); }
        else if(brought) {
            // (looked for once, all the way round: the one that's nearest to how the arm is)
            if(!arm.Brought) { arm.Roll = arm.Over.Round(hold, grip, axis, sideWay, knuckles, toTable); arm.RollBy = 0; }
            arm.RollShown = arm.Roll;
        }
        else if(tick60 && (second || going || set) && (set || Vector3.DistanceSquared(grip, arm.RollGrip) > 1e-6f || Vector3.Dot(axis, arm.RollAxis) < .99995f)) {
            if(going && arm.WasAway <= 0 && !carrying) { arm.Roll = arm.RollShown = arm.HoldRoll; arm.RollBy = 0; }
            arm.Roll = RpRollFor(arm.Placed.Arm, hold, grip, axis, sideWay, knuckles, toTable, arm.Roll, ++arm.RollFrame % 8 == 0 && !(carrying && !second));
            (arm.RollGrip, arm.RollAxis) = (grip, axis);
        }
        arm.RollShown = SwingBetween(arm.RollShown, arm.Roll, 1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * 10));
        if(!second) { if(!p.Busy) arm.HoldRoll = arm.RollShown; (arm.WasAway, arm.RollEdit) = (away, RpEditOf(item)); }
        // (how far round from there it goes: followed on, past half way round too - not the other way all at once)
        arm.RollBy += SwingWrap(arm.RollShown - from - arm.RollBy);
        sideWay = Vector3.Transform(sideWay, Quaternion.CreateFromAxisAngle(axis, second ? arm.RollShown : from + arm.RollBy * away));
        // (a cigarette at the lips: the fingers up over the face, leaning in - never the hand on its head)
        if(!second && !carrying && p.Rig.Kind == "smoke" && item.Idle < 1)
            sideWay = SafeNormal(Vector3.Lerp(RpAcross(axis, sideWay, Vector3.UnitY), RpAcross(axis, new Vector3(-PropScene.DragLean(p.Pose), 1, 0), Vector3.UnitY), 1 - SmoothStep(item.Idle)), sideWay);
        var (wrist, f, n) = hold.Hand(grip, axis, sideWay, knuckles);
        var first = brought && !arm.Brought;
        if(!second) { if(brought && !arm.Brought) arm.Over.Sets(HandPlace.Shoulder + wrist * toTable, f, n); arm.Brought = brought; }
        // (poured from: it turns with the hand)
        if(carrying && !second && rpScene?.Doing(p.Id) is { Action: Use.Pour }) to = to with { Turn = arm.Carry!.With(World(axis), World(sideWay)) };
        if(hold.How.Flat && !second) {
            // (its front's -Y: under the thumb)
            var up = to.Axis(Vector3.UnitZ);
            var back_ = SafeNormal(World(f * RpPress.X + n * RpPress.Y) - up * Vector3.Dot(World(f * RpPress.X + n * RpPress.Y), up), Vector3.UnitX);
            to = to with { Turn = Basis(Vector3.Cross(back_, up), back_, up) };
        }
        if(hold.How.Kind == RpHoldKind.Strike && !second) {
            // (its long way along the fingers, the hinge ahead of them)
            var up = to.Axis(Vector3.UnitZ);
            var ahead = World(f);
            ahead = SafeNormal(ahead - up * Vector3.Dot(ahead, up), Vector3.UnitX);
            to = to with { Turn = Basis(ahead, Vector3.Cross(up, ahead), up) };
        }
        if(hold.How.Kind == RpHoldKind.Box && !second) {
            // (its narrow sides between the thumb and the fingers, its front out of the palm)
            var up = to.Axis(Vector3.UnitZ);
            var across = World(RpAcross(axis, sideWay, Vector3.UnitX));
            if(Vector3.Dot(Vector3.Cross(up, across), World(n)) > 0) across = -across;
            to = to with { Turn = Basis(across, Vector3.Cross(up, across), up) };
        }
        if(brought) {
            // (as it is in the hand: from how it's carried to how it's there)
            var there = RpFrame(World(f), World(n));
            var inHand = new SlappyProps.Pose(Vector3.Transform(World(grip - wrist), Quaternion.Inverse(there)), Quaternion.Normalize(Quaternion.Inverse(there) * to.Turn));
            // (it's the same both ways round, and held the other way from how it's to be had there: turned round itself instead)
            arm.Over.Follows = rpScene?.FedTo(p.Id) is > 0;
            if(first && !arm.Over.Follows && (hold.How.Faces || hold.How.Barred) && !hold.How.Points && arm.Over.Turned(inHand) > 1.75f) p.Round = !p.Round;
            var (w, h, own) = arm.Over.There(HandPlace.Shoulder + wrist * toTable, f, n, p.Away, lastDt, outward, inHand);
            (wrist, f, n) = ((w - HandPlace.Shoulder) / toTable, h.Fingers, h.Palm);
            // (one had by its end that's to be had by its other one: let turn round in the hand on the way, its middle past the fingers - not out in the air and back)
            if(hold.How.Faces && hold.How.OverX > .03f && !hold.How.Points && arm.Over.Turned(inHand) > 1.75f) {
                var slid = 1 - MathF.Abs(MathF.Cos(MathF.PI * p.Away));
                own = own with { At = own.At - Vector3.Transform(World(RpAcross(axis, sideWay, Vector3.UnitX)) * (hold.How.OverX * size * .62f * slid), Quaternion.Inverse(there)) };
                arm.Turns = MathF.Sin(MathF.PI * Math.Clamp(p.Away, 0, 1));
            }
            arm.GripWorld = shoulder + World(wrist) + Vector3.Transform(own.At, RpFrame(World(f), World(n)));
            to = new SlappyProps.Pose(arm.GripWorld, Quaternion.Normalize(RpFrame(World(f), World(n)) * own.Turn));
            // (out of its six, from its neck over to round its body: the hand goes about it, it stands as it stood)
            if(p.Rig.Kind == "drink" && p.Pack == null && rpScene?.Doing(p.Id) is { Action: Use.TakeFrom }) to = to with { Turn = Quaternion.Normalize(FromTo(to.Axis(Vector3.UnitZ), p.ToBe!.Value.Axis(Vector3.UnitZ)) * to.Turn) };
            arm.Carried = new PlacedPose(Vector3.Transform(OwnSide(arm.Over.Elbow, outward), arm.Heading), arm.Over.Collar, Vector3.Zero);
            arm.Placed.Arm.Reset();
            arm.Placed.Solved = false;
        }
        if(!brought) arm.Turns = 0;
        if(!second && p.Pack == null) p.Grip = to;
        if(!second) arm.HeldTurn = to.Turn;
        if(!second && !brought) arm.Over.Known = p.Pack == null && !p.Busy;
        arm.WristOwn = OwnSide(wrist, outward) / (arm.Length * scale);
        arm.Fingers = OwnSide(f, outward);
        arm.Palm = OwnSide(n, outward);
        arm.ShapeNow = RpShapeNow(arm, hold, second ? 0 : p.Action, on?.Open ?? MathF.Max(p.HoldOpen, arm.Turns));
        (arm.WristWorld, arm.FingersWorld, arm.PalmWorld) = (shoulder + World(wrist), World(f), World(n));
    }

    /// <summary>Where a hand that's to bring something somewhere sets off from. False: nobody knows (it's only just been taken).</summary>
    private bool RpFrom(RpArm arm, Prop p, bool carrying, float outward, float scale) {
        if(arm.Form == null) return false;
        Vector3 Own(Vector3 v) => OwnSide(v, outward);
        if(carrying) {
            var c = arm.Carry!;
            var frame = arm.FrameWorld;
            Vector3 World(Vector3 way) => Vector3.Transform(Own(way), frame);
            var back = Quaternion.Inverse(RpFrame(World(c.Fingers), World(c.Palm)));
            var toTable = HandPlace.Arm / (arm.Length * scale);
            arm.Over.From(c.Motion.Now, c.Wrist, c.Fingers, c.Palm, new SlappyProps.Pose(Vector3.Transform(World(c.Spot - c.Wrist) / toTable, back), Quaternion.Normalize(back * (frame * c.Prop(outward, toTable).Turn))));
            return true;
        }
        if(arm.Brought) return true;
        if(p.Away >= 1 && p.Pack != null) { arm.Over.Known = false; arm.Over.Nowhere(); return true; }   // (in there already: the hand comes to it)
        if(!arm.Over.Known) return false;
        var hand = Quaternion.Inverse(RpFrame(arm.FingersWorld, arm.PalmWorld));
        arm.Over.From(arm.Placed.Arm.Now, HandPlace.Shoulder + Own(arm.WristOwn) * HandPlace.Arm, Own(arm.Fingers), Own(arm.Palm),
            new SlappyProps.Pose(Vector3.Transform(arm.GripWorld - arm.WristWorld, hand), Quaternion.Normalize(hand * arm.HeldTurn)), true);
        return true;
    }

    /// <summary>What's carried a moment on, and the prop as its hand has it then (unless the scene moves it, or it's in the lips).</summary>
    private void RpCarryOn(nint who, RpArm arm, RpItem item, float scale, float outward) {
        var p = item.P;
        var toTable = HandPlace.Arm / (arm.Length * scale);
        var theirs = item.From.Length > 0;
        arm.Carry ??= new RpCarry();
        arm.Carry.Shakes = CaffeineShakes(who, p.Side == Hand.Left);
        // (had up for a sip: from where it stood, as long as that's anywhere near an arm's length)
        var stand = p.GoesBack && PropScene.Resting(p.Rig, p.Size, p.PutAt, p.PutYaw) is var rests && Vector3.Distance(rests.At, arm.ShoulderWorld) < 1.35f * arm.Length * scale ? rests : (SlappyProps.Pose?)null;
        // (back in sight: on to where it'd be by now)
        for(; arm.Missed > 0; arm.Missed -= .1f) arm.Carry.Step(.1f, p, RpEditOf(item), arm.Form!, arm.HandLength * scale, (uint)(theirs ? item.Theirs : (int)p.Id), 0,
            new RpBodyNow(arm.ShoulderWorld, arm.FrameWorld, outward, toTable, RpLipsFor(who, p, rpLips[who].Lips), OwnSide(arm.AnimHand, outward) * HandPlace.Arm, RpClock, stand));
        arm.Missed = 0;
        arm.Carry.Step(lastDt, p, RpEditOf(item), arm.Form!, arm.HandLength * scale, (uint)(theirs ? item.Theirs : (int)p.Id), theirs ? item.Life : config.RpLife,
            new RpBodyNow(arm.ShoulderWorld, arm.FrameWorld, outward, toTable, RpLipsFor(who, p, rpLips[who].Lips), OwnSide(arm.AnimHand, outward) * HandPlace.Arm, RpClock, stand));
        var held = arm.Carry.Prop(outward, toTable);
        p.Held = held;
        // (how it really is, as it's drawn: a drink goes by that)
        p.Near = arm.Carry.Travel;
        p.Tipped = MathF.Acos(Math.Clamp(Vector3.Transform(Vector3.UnitZ, Quaternion.Normalize(arm.FrameWorld * held.Turn)).Y, -1, 1));
        p.Leant = rpHeads.GetValueOrDefault(rpScene?.FedTo(p.Id) is > 0 and var fed ? (nint)fed : who) * (RpNeckBack + RpHeadBack) * MathF.PI / 180;
        if(!p.Mouth && !p.Placing && p.Pack == null) p.Grip = new SlappyProps.Pose(arm.ShoulderWorld + Vector3.Transform(held.At, arm.FrameWorld), Quaternion.Normalize(arm.FrameWorld * held.Turn));
    }

    // (the same for everyone: what a hand does by itself goes by it)
    private static double RpClock => (DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds % 8640000;

    /// <summary>The hand of what's carried.</summary>
    private void RpCarriedHand(RpArm arm, RpItem item, float scale, float outward) {
        var (p, carry) = (item.P, arm.Carry!);
        var frame = arm.FrameWorld;
        Vector3 World(Vector3 way) => Vector3.Transform(OwnSide(way, outward), frame);
        var type = RpKeptType(p);
        arm.Brought = false;
        arm.HeldTurn = p.Grip.Turn;
        // (at the lips: what the drawn hand's off by made up for)
        var dt = Math.Clamp(lastDt, 0, .1f);
        if(carry.Travel > .9f && !p.Mouth && p.Pack == null && item.Shown && item.Over >= 1 && arm.Weight >= 1) arm.Off += Vector3.Transform(arm.Miss, frame) * (1 - MathF.Exp(-dt * 7));
        else arm.Off *= MathF.Exp(-dt * 6);
        if(!float.IsFinite(arm.Off.LengthSquared())) arm.Off = Vector3.Zero;
        else if(arm.Off.Length() > .05f * scale) arm.Off = Vector3.Normalize(arm.Off) * (.05f * scale);
        var toWorld = arm.Length * scale / HandPlace.Arm;
        var wrist = World(carry.Wrist - HandPlace.Shoulder) * toWorld + arm.Off;
        arm.GripWorld = arm.ShoulderWorld + World(carry.Spot - HandPlace.Shoulder) * toWorld + arm.Off;
        (arm.WristWorld, arm.FingersWorld, arm.PalmWorld) = (arm.ShoulderWorld + wrist, World(carry.Fingers), World(carry.Palm));
        arm.WristOwn = Vector3.Transform(wrist, Quaternion.Inverse(frame)) / (arm.Length * scale);
        (arm.Fingers, arm.Palm) = (OwnSide(carry.Fingers, outward), OwnSide(carry.Palm, outward));
        (arm.Type, arm.Second, arm.Hold) = (type, false, carry.HeldBy);
        (arm.HoldFor, arm.HoldPalm) = ((p.Size, scale, arm.Form), arm.HandLength);
        arm.ShapeNow = carry.Shape();
        // (the elbow as it's worked out; whatever comes after starts from there)
        arm.Carried = new PlacedPose(Vector3.Transform(OwnSide(carry.Elbow, outward), arm.Heading), carry.Collar, Vector3.Zero);
        arm.Placed.Arm.Reset();
        arm.Placed.Solved = false;
        arm.NaturalPalm = Vector3.Zero;
        arm.WasAway = 0;
        item.Idle = 1;
    }

    /// <summary>The elbow's way as it's shown: a little behind (no step of the solver's shows), never faster than an elbow goes.
    /// Kept as the chest has it: a body that turns takes it along.</summary>
    private PlacedPose RpElbowEased(RpArm arm, PlacedPose to) {
        var way = Vector3.Transform(to.Elbow, Quaternion.Inverse(arm.Heading));
        if(renderFrame - arm.ElbowFrame <= 5 && arm.ElbowShown != Vector3.Zero) {
            var dt = Math.Clamp(lastDt, .0005f, .1f);
            var off = MathF.Acos(Math.Clamp(Vector3.Dot(arm.ElbowShown, way), -1, 1));
            var share = arm.Throwing ? 1 : MathF.Min(1 - MathF.Exp(-dt * 24), 7 * dt / MathF.Max(off, 1e-6f));
            if(off > 1e-4f) way = TurnToward(arm.ElbowShown, way, share, Vector3.UnitZ);
        }
        (arm.ElbowShown, arm.ElbowFrame) = (way, renderFrame);
        return to with { Elbow = Vector3.Transform(way, arm.Heading) };
    }

    /// <summary>The fingers as they are now: a lighter's thumb where it's got to, one hold on its way to another.</summary>
    internal static float[]? RpShapeNow(RpArm arm, RpGripped hold, float struck, float open = 0) {
        if(hold.Shape is not { } shape) return null;
        var after = hold.After is { } other && struck > .001f ? other : null;
        if(after == null && open <= .001f) return shape;
        var now = arm.ShapeMade;
        if(after != null) EvenFingers(shape, after, struck, now); else shape.AsSpan(0, 84).CopyTo(now);
        // (on its way to it, or letting go: opened as far as it's to)
        if(open > .001f) EvenFingers(now, RpOpened, .80f * open, now, .55f * open);
        return now;
    }

    /// <summary>A cigarette's turn with its lit end that way.</summary>
    internal static Quaternion RpSmokeRest(Vector3 way) => FromTo(Vector3.UnitZ, way);

    /// <summary>The hand as a toy just had it: on from there.</summary>
    private unsafe void RpFromToy(nint who, int side, RpArm arm, float up) {
        var pose = Pose(who, out _);
        if(pose == null || arm.Length < .01f) return;
        var body = HandBody(who);
        if(!Read(pose, BoneIndex(body, pose, $"j_te_{SideName[side]}"), out var wrist, out _) || !PalmNormal(body, pose, side, out var palm, out var fingers, out _)) return;
        var back = Quaternion.Inverse(arm.Heading);
        arm.Weight = up;
        (arm.Even ??= new EvenHand()).From(Vector3.Transform(wrist - arm.Shoulder, back) / arm.Length, RpFrame(Vector3.Transform(fingers, back), Vector3.Transform(palm, back)));
    }

    /// <summary>An arm that isn't posed after all: as it was before it was made ready for that. (Left as it is then, straight
    /// out to the side, it stood like that for as long as a grip took to work out.)</summary>
    private unsafe void RpArmBack(nint who, RpArm arm) {
        if(arm.Frame != renderFrame) return;
        var pose = Pose(who, out _);
        if(pose == null) return;
        var body = HandBody(who);
        foreach(var (index, start) in arm.Starts) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            *bone = start;
            RememberAfterPhone(body, who, index, start, start, false);
        }
    }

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
        // (what the arm's own way was in is what the next one starts from: the chest's frame)
        var goes = arm.Carried is { } carried ? carried : PlaceHand(arm.Placed, shoulder, spot, fingersWay, palmWay, arm.Heading, arm.Length, outward, mine);
        // (on a hand that's palm up: the elbow in by the side - out where it usually is, no wrist turns that far)
        if(goes is { } flat && arm.Carried == null && arm.Hold?.How.Kind is RpHoldKind.Palm or RpHoldKind.Cup)
            goes = flat with { Elbow = Vector3.Transform(flat.Elbow, Quaternion.CreateFromAxisAngle(SafeNormal(spot - shoulder, Vector3.UnitZ), -outward * RpTucked)) };
        if(goes is { } worked) {
            var eased = RpElbowEased(arm, worked);
            // (one path taking over from the other: from the elbow as it is - the chest's way, a right arm's as if it was a left one, as
            // PlaceHand has it. As the model has it, every right arm twitched as something was done)
            if(arm.Carried != null) (arm.Placed.Elbow, arm.Placed.ElbowFrame) = (OwnSide(Vector3.Transform(eased.Elbow, Quaternion.Inverse(arm.Heading)), outward), renderFrame);
            arm.CollarShown = arm.CollarShown is { } was && arm.CollarFrame >= renderFrame - 5 ? Quaternion.Normalize(Quaternion.Slerp(was, eased.Collar, 1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * 18))) : eased.Collar;
            arm.CollarFrame = renderFrame;
            goes = eased with { Collar = arm.CollarShown.Value };
        }
        if(top != upper && Read(pose, top, out var collar, out _)) {
            var swing = goes is { } lifts ? lifts.Collar : SignShoulder(reach.Y, reach.Z, outward, false);
            RotateSubtree(body, pose, top, collar, arm.Heading * swing * Quaternion.Inverse(arm.Heading), touched);
        }
        if(Read(pose, upper, out var lifted, out _)) shoulder = lifted;
        var pole = goes is { } bends ? bends.Elbow : Vector3.Transform(new Vector3(outward * .6f, -1, -.18f), arm.Heading);
        if(item == null) pole = LeanElbow(who, side, arm, shoulder, spot, pole, outward);
        if(!arm.Type.StartsWith("lean", StringComparison.Ordinal)) pole = RpElbowOut(arm, shoulder, spot, pole);
        // (thrown: it goes as fast as the throw has it, not as an elbow's let go by itself)
        if(arm.Throwing) arm.Put.State.Reset();
        var swung = PlaceArm(body, pose, side, spot, fingersWay, palmWay, pole, item != null ? RpEditOf(item).Swing : 0, arm.Put, touched);
        // (round it by its thickness, from the grip tables - a cigarette between the fingers, a box on the open hand: as curled)
        if((arm.ShapeNow ?? arm.Hold?.Shape) is { } shape) PoseSignFingers(body, pose, side, shape, touched);
        else if(arm.Hold is { } hold) TableGrip(who, body, pose, side, touched, 2 * hold.How.Radius * arm.HoldFor.Size / scale, hold.How.Kind == RpHoldKind.Cup, lastDt, hold.How.Along);
        // (up and down as every other arm here goes: the shoulder first, the wrist and the fingers after it)
        var rise = arm.Rise ??= new EvenRise();
        if(arm.HandFrame < renderFrame - 5) rise.Forget();
        if(arm.Weight < 1 || rise.Off) {
            var dt = Math.Clamp(lastDt, .0005f, .1f);
            BlendArmRise(pose, Subtree(body, pose, top), fore, hand, arm.Starts, touched, arm.Weight, (index, turn) => index == upper ? rise.Step(0, turn, dt, arm.Rising < 0 ? arm.Weight : 1) : index == fore ? rise.Step(1, turn, dt, arm.Rising < 0 ? arm.Weight : 1) : index == hand ? rise.Step(2, turn, dt, arm.Rising < 0 ? arm.Weight : 1) : turn);
        } else rise.Forget();
        arm.Joints = ArmJointsOf(pose, upper, fore, hand, arm.Heading, swung);
        arm.GizmoAt = Read(pose, hand, out var at, out _) ? at : spot;
        if(PalmNormal(body, pose, side, out var palmPosed, out var fingersPosed, out _) && Read(pose, hand, out var wristPosed, out _))
            (arm.HandAt, arm.HandTurn, arm.HandFrame) = (wristPosed, RpFrame(fingersPosed, palmPosed), renderFrame);
        if(config.CancelArmChanges && BodyFor(who).LocalDelta != null && CancelAfterUs(BodyFor(who), body, pose, upper, hand, out _, fingers: false, share: SmoothStep(arm.Weight)))
            foreach(var index in Subtree(body, pose, upper)) touched.Add(index);
        foreach(var (index, start) in arm.Starts) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone != null) RememberAfterPhone(body, who, index, start, *bone, touched.Contains(index));
        }
        NotePlaced(who, body, pose, top, touched, false);
        return true;
    }

    /// <summary>A frame from the fingers' way and the palm's.</summary>
    internal static Quaternion RpFrame(Vector3 fingers, Vector3 palm) {
        var y = SafeNormal(palm, Vector3.UnitY);
        var z = SafeNormal(fingers - y * Vector3.Dot(fingers, y), SafeNormal(Vector3.Cross(y, Vector3.UnitX), Vector3.UnitZ));
        return Basis(Vector3.Cross(y, z), y, z);
    }

    /// <summary>(After the frame's bones are all done, Customize+ and all) each hand holding one as it's drawn: how far from where
    /// it was posed, how big, how long its fingers - for the next frame.</summary>
    private unsafe void RecordRpHands() {
        foreach(var (key, arm) in rpArms) {
            if(arm.HandFrame != renderFrame || !ObjectAlive(key.Who)) continue;
            var pose = Pose(key.Who, out _);
            if(pose == null || pose->ModelInSync == 0) continue;
            var body = HandBody(key.Who);
            if(!GripFrame(body, pose, key.Side, false, out var wrist, out var x, out var y, out var z, out var palm) || !PalmNormal(body, pose, key.Side, out var facing, out var fingers, out _)) continue;
            RpDrawn(arm, wrist, RpFrame(fingers, facing), palm, name => {
                var index = BoneIndex(body, pose, $"{name}_{SideName[key.Side]}");
                if(index < 0 || !Read(pose, index, out var at, out _)) return null;
                var off = at - wrist;
                return new Vector3(Vector3.Dot(off, x), Vector3.Dot(off, y), Vector3.Dot(off, z)) / palm;
            }, RpFormOf(body, pose, key.Side));
        }
    }

    /// <summary>The hand as it'll be drawn, from as it's posed.</summary>
    internal static (Vector3 Wrist, Quaternion Turn) RpHandDrawn(RpArm arm) =>
        (arm.HandAt + Vector3.Transform(arm.DrawnOff, arm.HandTurn), Quaternion.Normalize(arm.HandTurn * arm.DrawnBy));

    /// <summary>What's held, in a hand that's there: as it was to the hand it was worked out for.</summary>
    internal static (Vector3 At, Quaternion Turn) RpInHand(RpArm arm, Vector3 wrist, Quaternion hand, Quaternion prop) {
        var by = Quaternion.Normalize(hand * Quaternion.Inverse(RpFrame(arm.FingersWorld, arm.PalmWorld)));
        return (wrist + Vector3.Transform(arm.GripWorld - arm.WristWorld, by), Quaternion.Normalize(by * prop));
    }

    internal static void RpDrawn(RpArm arm, Vector3 wrist, Quaternion turn, float palm, Func<string, Vector3?> joint, RpHandForm? rest) {
        var back = Quaternion.Inverse(arm.HandTurn);
        var off = Vector3.Transform(wrist - arm.HandAt, back);
        var by = Quaternion.Normalize(back * turn);
        if(!float.IsFinite(off.LengthSquared() + by.LengthSquared() + palm) || off.Length() > .25f || palm is < .02f or > .3f) return;
        var first = arm.DrawnPalm <= 0;
        arm.DrawnOff = first ? off : Vector3.Lerp(arm.DrawnOff, off, .4f);
        arm.DrawnBy = first ? by : Quaternion.Normalize(Quaternion.Slerp(arm.DrawnBy, by, .4f));
        if(first || MathF.Abs(palm - arm.DrawnPalm) > .004f * palm) arm.DrawnPalm = palm;
        // (its fingers: worked out again only if they've changed)
        if(RpFormFrom(joint) is not { } form) return;
        if(rest != null) form.ThumbWay = rest.ThumbWay;
        if(arm.DrawnForm is not { } had || !had.Like(form)) arm.DrawnForm = form;
    }

    /// <summary>Put down, too far off for a model, and just as it was: nothing to do for it.</summary>
    internal static bool RpRests(RpItem item) =>
        item is { Near: false, Shown: true, Spilling: false, Over: >= 1, WasMouth: false, WasIn: false, Was: null } && item.P is { Placed: true, Busy: false, Pack: null } p && p.Grip.At == item.DrawnAt && p.Grip.Turn == item.DrawnTurn;

    /// <summary>The prop put where it is: in the hand as that's ended up, or where it was put down.</summary>
    private unsafe void RpPlace(RpItem item) {
        var p = item.P;
        if((p.Still || RpCalm(item)) && RpStillThere(item)) return;
        var who = (nint)p.Owner;
        (item.At, item.Turn) = (p.Grip.At, p.Grip.Turn);
        item.WasFor = p.Grip;
        // (in another hand than it was, or in none: nothing left of how it lay in that)
        if(p.Side == null || p.Mouth || p.Pack != null || item.Was != p.Side || item.WasMouth || item.WasIn || item.Passed) item.Even?.Forget();
        // (tossed: on its way, whatever the hand it\'s come out of is still at)
        if(rpScene?.Flying(p) is { } flying) (item.At, item.Turn, item.Over) = (flying.At, flying.Turn, 1);
        else if(p.Pack is { } pack) {
            if(rpItems.TryGetValue(pack.Id, out var from) && from.Shown) (item.At, item.Turn) = PropScene.InPack(p, new SlappyProps.Pose(from.DrawnAt, from.DrawnTurn)) is var inIt ? (inIt.At, inIt.Turn) : default;
        } else if(p.Side is { } heldIn && !p.Mouth && rpArms.TryGetValue((who, RpSide(heldIn)), out var arm)) {
            var side = RpSide(heldIn);
            var pose = Pose(who, out _);
            if(pose == null || !Root(who, out var rootAt, out var rootTurn, out var rootScale)) return;
            var body = HandBody(who);
            if(arm.Type != RpArmType(p) || arm.Hold == null) return;   // (its arm not worked out yet)
            // (from the hand as it's been posed - never from the bones after: those are set over for Customize+'s turns on the
            // whole arm, and move with the elbow)
            Vector3 wrist;
            Quaternion hand;
            if(arm.HandFrame == renderFrame) (wrist, hand) = RpHandDrawn(arm);
            else if(Read(pose, BoneIndex(body, pose, $"j_te_{SideName[side]}"), out wrist, out _) && PalmNormal(body, pose, side, out var palm, out var fingers, out _)) hand = RpFrame(fingers, palm);
            else return;
            // (from the hand it was worked out for to the hand there is)
            if(!RpCrooked(p)) {
                (item.At, item.Turn) = RpInHand(arm, rootAt + Vector3.Transform(wrist * rootScale, rootTurn), Quaternion.Normalize(rootTurn * hand), p.Grip.Turn);
                RpMissed(who, arm, item, RpSide(heldIn) == 0 ? 1f : -1f);
            } else if(!RpCrookAt(who, side, arm, p, rootAt, rootTurn, rootScale, out item.At, out item.Turn)) return;
            RpEvenProp(item, arm, rootAt + Vector3.Transform(wrist * rootScale, rootTurn), Quaternion.Normalize(rootTurn * hand), lastDt);
            RpRegrips(item, rootAt + Vector3.Transform(wrist * rootScale, rootTurn), Quaternion.Normalize(rootTurn * hand), lastDt);
        }
        // (let go, or picked up: over to there in a moment)
        if(item.Shown && p.Fly == null && (item.Was != p.Side && !(p.Mouth && item.WasMouth) || item.WasMouth != p.Mouth || item.WasIn && p.Pack == null)) {
            // (taken up: looked at. In the grip it had there already: it goes with the hand)
            if(item.Was == null && p.Side != null && !item.WasMouth && !item.WasIn) RpLookTo(who, item.FromAt, .7f);
            if(p.AsGripped == null) item.Over = 0;
        }
        if(item.WasIn && p.Pack == null) item.Fresh = true;
        (item.Was, item.WasMouth, item.WasIn) = (p.Side, p.Mouth, p.Pack != null);
        if(p.Lit) item.Fresh = false;
        Vector3 at = item.At;
        var turn = item.Turn;
        if(item.Over < 1) {
            var facing = Quaternion.Identity;
            // (off again before it was there: from where it's got to)
            if(item.Over <= 0) (item.FromAt, item.FromTurn) = (item.DrawnAt, item.DrawnTurn);
            if(item.FromWho != 0 && ObjectAlive(item.FromWho) && Root(item.FromWho, out var standsAt, out var standsTurn, out _)) {
                (item.FromAt, item.FromTurn) = PropOver.Along(item.FromAt, item.FromTurn, item.FromRoot, (standsAt, standsTurn));
                item.FromRoot = (standsAt, standsTurn);
                facing = standsTurn;
            }
            // (round as it is, a cigarette's never spun about itself on the way)
            if(p.Rig.Kind == "smoke" && item.Over <= 0) item.FromTurn = Quaternion.Normalize(FromTo(Vector3.Transform(Vector3.UnitZ, turn), Vector3.Transform(Vector3.UnitZ, item.FromTurn)) * turn);
            (item.Over, at, turn) = item.Way.Step(item.Over, ref item.FromAt, ref item.FromTurn, facing, at, turn, lastDt);
            // (a glass: level all the way)
            if(p.Rig.Kind == "drink" && p.Side != null && !p.Busy && !p.Mouth) turn = Quaternion.Normalize(FromTo(Vector3.Transform(Vector3.UnitZ, turn), Vector3.Transform(Vector3.UnitZ, p.Grip.Turn)) * turn);
        } else {
            (item.FromAt, item.FromTurn) = (at, turn);
            (item.FromWho, item.FromRoot) = !p.Placed && Root(who, out var stoodAt, out var stoodTurn, out _) ? (who, (stoodAt, stoodTurn)) : default;
        }
        if(p.Rig.Kind == "ball") RpBallOff(item, ref at, ref turn, lastDtRp, p.AirAt > 0 ? RpUnder(item, at with { Y = at.Y - .1f }) is > -1e5f and var ground ? ground : null : null);
        item.Shown = true;
        item.Way.Drawn(at, turn, item.FromWho, item.FromWho == 0 ? default : item.FromRoot.At, item.FromWho == 0 ? Quaternion.Identity : item.FromRoot.Turn, lastDt);
        (item.DrawnAt, item.DrawnTurn) = (at, turn);
        RpFallsOff(item, at, turn);
        p.Seen = new SlappyProps.Pose(at, turn);
        RpTurnedOver(item, turn, lastDtRp, p.Side is { } lifts && !p.Busy && rpArms.TryGetValue((who, RpSide(lifts)), out var up) && up.Weight < .75f);
        var parts = RpDrink(item, at, turn);
        var model = RpModelOf(who, item.Slot);
        if(model == 0) return;
        // (the one it takes over from: there too, till this one's been drawn)
        if(looseModels.RpModelBefore(who, item.Slot) is var before && before != 0) RpPutBones(item, before, 0, p.Rig, parts, at, turn, p.Size * RpSwell(item) * MathF.Max(p.Pack?.Show ?? p.Show, .0001f));
        RpPutBones(item, model, StandInOf(who, item.Slot), p.Rig, parts, at, turn, p.Size * RpSwell(item) * MathF.Max((p.Pack?.Show ?? p.Show) * (p.Brought || p.Pack != null ? 1 : SmoothStep(item.There)), .0001f));
        RpStillFrom(item, model);
    }

    /// <summary>How far off it's come out, for the next frame: what's at the lips by its mouth end, anything else by where it's held.</summary>
    private void RpMissed(nint who, RpArm arm, RpItem item, float outward) {
        var p = item.P;
        var back = Quaternion.Inverse(arm.FrameWorld);
        var off = Vector3.Transform(p.Grip.At - item.At, back);
        if(arm.Carried != null && arm.Carry is { } carry && carry.Travel > .5f && rpLips.TryGetValue(who, out var mouth) && Root(who, out _, out _, out var rootScale)) {
            var toTable = HandPlace.Arm / (arm.Length * MathF.Max(rootScale.Y, .05f));
            Vector3 Place(Vector3 world) => HandPlace.Shoulder + OwnSide(Vector3.Transform(world - arm.ShoulderWorld, back), outward) * toTable;
            Vector3 Way(Vector3 world) => OwnSide(Vector3.Transform(world, back), outward);
            var lips = Place(RpLipsFor(who, p, mouth.Lips).At);
            off = OwnSide(carry.MouthOf(carry.Spot, carry.Up, lips) - carry.MouthOf(Place(item.At), Way(Vector3.Transform(Vector3.UnitZ, item.Turn)), lips), outward) / toTable;
        }
        // (a hand still on its way isn't off)
        arm.Miss = float.IsFinite(off.LengthSquared()) && arm.Even is not ({ At.Off: true } or { Turn.Off: true }) ? off : Vector3.Zero;
    }

    /// <summary>A prop's parts - a drink's own with them, level however its glass is held.</summary>
    private Part[] RpDrink(RpItem item, Vector3 at, Quaternion turn) {
        var p = item.P;
        if(p.Rig.Many != 0) return RpManyParts(item, at, turn);
        if(p.Rig.Kind == "fan") return RpFanParts(item, at, turn);
        if(p.Rig.Kind != "drink") return p.Parts;
        item.Drink ??= DrinkLevel.For(p.Rig);
        if(item.Drink is not { } drink) return p.Parts;
        item.DrinkParts ??= new Part[DrinkLevel.Bones];
        item.Slosh.Step(at, lastDtRp);
        var back = Quaternion.Inverse(turn);
        // (as good as level still: as it was)
        var level = Vector3.Transform(item.Slosh.Up, back); var ease = RpLevelEase(at);
        if(item.LevelFill != p.Fill || Vector3.DistanceSquared(level, item.LevelUp) > ease * ease) { drink.Pose(item.DrinkParts, level, p.Fill); (item.LevelUp, item.LevelFill) = (level, p.Fill); }
        Array.Copy(p.Parts, item.DrinkParts, 16);
        if(p.Rig.Ice.Length > 0) {
            var up = Vector3.Transform(Vector3.UnitY, back);
            item.Ice.Pose(item.DrinkParts, p.Rig, p.IceOn, p.IceOn && !item.Dropped, up, drink.Up, drink.Level, p.Fill > 0, Vector3.Transform(item.Slosh.Push, back) / p.Size, lastDtRp);
        }
        if(p.Rig.Tops.Length > 0 || p.Rig.Straw.Length > 0 || p.Rig.Garnish.Length > 0) {
            var step = Math.Clamp(lastDtRp, 0, .1f);
            item.Stands = Math.Clamp(item.Stands + (p.Placed ? 4 : -6) * step, 0, 1);
            RpStrawTurns(item);
            // (its end to whoever's drinking, or about to: it swings round there)
            if(p.ByStraw && !p.Placed && rpLips.TryGetValue(RpWhoHas(p), out var mouth)) {
                var to = Vector3.Transform(mouth.Lips.At - at, back);
                if(to.X * to.X + to.Y * to.Y > 1e-4f) item.StrawBy = SwingBetween(item.StrawBy, GlassTops.StrawTo(to), 1 - MathF.Exp(-step * (p.Busy ? 14 : 4)));
            }
            // (turned over: all of it's gone but what's stuck to the rim)
            // (stirred with: round and round)
            p.StrawAt = item.StrawBy;
            GlassTops.Pose(item.DrinkParts, p.Rig, item.Dropped ? p.Tops & (Top.Salt | Top.Lid) : p.Tops, drink, p.Fill, item.Stands, item.StrawBy + p.Turns);
        }
        return item.DrinkParts;
    }

    /// <summary>Stirred with it: from then on it is where that left it, and swings round to a face from there. (Added on for good, it was as far
    /// past the lips as it had been stirred round.)</summary>
    private void RpStrawTurns(RpItem item) {
        var p = item.P;
        if(p.Turns == 0 || rpScene?.Doing(p.Id) is { Action: Use.Stir }) return;
        (item.StrawBy, p.Turns) = (SwingWrap(item.StrawBy + p.Turns), 0);
    }

    /// <summary>An open glass turned over (its mouth past level, downwards): out it all runs. A bottle's corked.</summary>
    internal static void RpTurnedOver(RpItem item, Quaternion turn, float dt, bool lifted = false) {
        var p = item.P;
        // (on its way up into the hand, or down out of it, it hangs off to the side a moment: nothing runs out for that)
        item.Flipped = !lifted && p.Rig.Kind == "drink" && !PropScene.Shut(p) && Vector3.Transform(Vector3.UnitZ, turn).Y < (p.Placed && p.Lies != null ? item.Flipped ? .40f : .30f : item.Flipped ? -.10f : -.17f);
        item.Spilling = item.Flipped && !p.Busy && p.Fill > 0;
        if(p.Fill > 0) item.Dropped = false;
        if(!item.Spilling) return;
        p.Fill = MathF.Max(0, p.Fill - dt * Math.Clamp(170 / MathF.Max(p.Capacity, 1), .55f, 1.8f));
        if(p.Fill < .004f) { p.Fill = 0; item.Dropped = true; }
    }

    private static float lastDtRp;

    /// <summary>A model's bones set so its prop's grip is there, turned so. (Integration.md's adapter.)</summary>
    private unsafe bool RpPutBones(RpItem kept, nint model, nint stand, PropRig rig, Part[] parts, Vector3 grip, Quaternion turn, float size) {
        var pose = ModelPose(model, out var skeleton);
        if(pose == null || skeleton == null || pose->Skeleton == null || !float.IsFinite(grip.LengthSquared() + turn.LengthSquared())) return false;
        var shown = (FFXIVClientStructs.FFXIV.Client.Graphics.Scene.DrawObject*)model;
        // (a plain one: it goes there as a whole - in a hand too, till its own model's there. RpBaking.cs)
        if(rpBakedModels.TryGetValue(model, out var plain)) { RpPlacePlain(plain, model, pose, skeleton, grip, turn, size); shown->IsVisible = true; return true; }
        if(!RpKnowBones(kept, pose, parts.Length)) return false;
        var at = rig.Kind == "rope" ? grip + Vector3.UnitY * (.6f * size) : grip;
        if(stand != 0 && (nint)((GameObjectStruct*)stand)->DrawObject is var its && its == model) PlaceStandIn(stand, skeleton, at, 3f);
        else {
            // (a stand-in that's on its way out: not both of them)
            if(stand != 0 && ((GameObjectStruct*)stand)->DrawObject is var old && old != null) old->IsVisible = false;
            PlaceModel(model, skeleton, at, 3f);
            LooseModels.loosePosed.Add(model);
        }
        shown->IsVisible = true;
        RpSetBones(kept, pose, skeleton, rig, parts, grip, turn, size);
        return true;
    }

    /// <summary>The bones a prop has in that skeleton, and where they are at rest.</summary>
    internal static unsafe bool RpKnowBones(RpItem kept, hkaPose* pose, int count) {
        var rig = Skeletons.Of(pose);
        if(kept.Rig == rig && kept.Bones.Length == count) return true;
        kept.Bones = new int[count];
        kept.Rest = new Part[count];
        for(var i = 0; i < count; i++) {
            kept.Bones[i] = LeashBoneN(pose, i);
            if(kept.Bones[i] < 0) { kept.Rig = null; kept.Bones = Array.Empty<int>(); return false; }
            var rest = RestTransform(pose, kept.Bones[i]);
            kept.Rest[i] = new Part(rest.At, rest.Turn, rest.Scale);
        }
        kept.Rig = rig;
        return true;
    }

    internal static unsafe void RpSetBones(RpItem kept, hkaPose* pose, FFXIVClientStructs.FFXIV.Client.Graphics.Render.Skeleton* skeleton, PropRig rig, Part[] parts, Vector3 grip, Quaternion turn, float size) {
        var root = skeleton->Transform;
        Quaternion rootTurn = root.Rotation;
        var back = Quaternion.Inverse(rootTurn);
        var scale = MathF.Max(.01f, root.Scale.Y);
        var anchor = Vector3.Transform(grip - (Vector3)root.Position, back) / scale;
        var q = Quaternion.Normalize(back * turn);
        for(var i = 0; i < parts.Length; i++) {
            // (the first the way it's always done: the pose is up to date after that, and the rest go straight in - as RpStillThere has it)
            var bone = i == 0 || pose->ModelInSync == 0 || kept.Bones[i] >= pose->ModelPose.Length ? BoneAt(pose, kept.Bones[i], hkaPose.PropagateOrNot.DontPropagate) : pose->ModelPose.Data + kept.Bones[i];
            if(bone == null) return;
            var b = rig.Bone(kept.Rest[i], parts[i], anchor, q, size / scale);
            bone->Translation.X = b.Offset.X; bone->Translation.Y = b.Offset.Y; bone->Translation.Z = b.Offset.Z; bone->Translation.W = 1;
            bone->Rotation.X = b.Turn.X; bone->Rotation.Y = b.Turn.Y; bone->Rotation.Z = b.Turn.Z; bone->Rotation.W = b.Turn.W;
            bone->Scale.X = b.Scale.X; bone->Scale.Y = b.Scale.Y; bone->Scale.Z = b.Scale.Z; bone->Scale.W = 1;
        }
    }
}
