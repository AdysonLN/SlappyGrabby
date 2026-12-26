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

    private PropScene? rpScene;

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
        public PurseSwing? Purse; public float Crooked, Thick, Slung; public ShoulderStrap? Strap; public EvenHand? Even; public string Dyes = string.Empty;   // (a bag: how it hangs; how much of it's on the arm, how thick that is; its colours)
        public HoseRope? Rope; public float Astray;        // (a hose: how it hangs; how long it's been too far, or its hookah gone)
        public readonly Dictionary<(int, int), (float Y, int At)> Under = new(); public int UnderAt, UnderN;   // (...and what's under it)
        public string SaidMore = string.Empty;
        public readonly IceInGlass Ice = new();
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
    private readonly PropEffects propEffects;
    private readonly DrinkColour drinkColour;
    internal bool RpAnyMine { get { if(SelfActor() is { } me) foreach(var item in rpItems.Values) if(item.P.Owner == me.Address) return true; return false; } }

    private PropScene RpSceneNow() {
        if(rpScene != null) return rpScene;
        PropScene.Throwable = p => RpTumbles(p) && !PropScene.BurnsDown(p);
        rpScene = new PropScene(propPack.Rigs!) { HandTaken = (who, hand) => SelfActor()?.Address == (nint)who ? !RpFreeHand((nint)who, RpSide(hand)) : RpStowed((nint)who, RpSide(hand)), Easiest = RpEasiest };
        rpScene.Permission = RpAllows;
        rpScene.Mine = p => rpItems.TryGetValue(p.Id, out var item) && (item.From.Length == 0 || item.LetsIn);
        rpScene.Caught += RpCaught;
        rpScene.Ended += (r, why) => { if(why == PropScene.OutOfReach && SelfActor()?.Address == (nint)r.Actor) rpSaid = "Too far away. Step closer."; else if(why == PropScene.NoAnswer && SelfActor()?.Address == (nint)r.Actor) rpSaid = $"{RpFirstName((nint)r.Interviewee)} didn't say yes."; };
        rpScene.Strain = RpStrain;
        RpTossReady(rpScene);
        rpScene.Drank += (p, ml) => { if(SelfActor()?.Address == RpWhoHas(p)) tipsiness.Drank(p, ml); };
        rpScene.Dragged += p => { if(SelfActor()?.Address == RpWhoHas(p) && p.Like == "rp_joint") tipsiness.Dragged(p.Took, rpItems.TryGetValue(p.Id, out var item) && item.Auto); };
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
        if(!propPack.Ready()) { why = propPack.Problem.Length > 0 ? "The props couldn't be loaded." : "Still loading."; return null; }
        if(RpLeftOut(who)) { why = "Something went wrong with the props. Try again in a moment."; return null; }
        if(!propPack.Has(type) || !test && RpCountOf(who) >= RpMost) { why = $"{RpMost} props at once at most."; return null; }
        var scene = RpSceneNow();
        if(!RpTrack(who)) { why = "Your character isn't ready."; return null; }
        // (side -1, 2 - a pair's: there already, put down or between the lips)
        if(side is 0 or 1 && RpHeld(who, side) is { } had) RpRemove(had.P.Id);
        var slot = test ? RpTestFree() : RpFreeSlot(who);
        if(slot == 0) { why = "Too many props around."; return null; }
        try {
            var size = PropScene.Fixture(propPack.Rigs![type].Kind) ? 1 : RpSizeFor(who, side == 1 ? 1 : 0, propPack.Rigs![type].Kind == "purse") * RpTypeSize(type);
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
            drinkColour.Look(item);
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
        drinkColour.Forget(id);
    }

    /// <summary>All of them gone - yours, everyone's.</summary>
    private void RpClear() {
        RpTumbleStops();                                   // (first: an arm that's back to throw is told by what it holds)
        RpWrecksClear();
        foreach(var item in rpItems.Values) looseModels.LooseDrop((nint)item.P.Owner, item.Slot);
        rpItems.Clear();
        drinkColour.Clear();
        rpScene?.Clear();
        rpArms.Clear();
        leans.Clear();                                     // (with one still there its arm's made again, and what went wrong goes wrong again)
        rpPlacing = 0;
        propFaces.Clear();
        propEffects.Clear();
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
            else if(propModels.ModelOf((nint)with.P.Owner, with.Slot) != 0 && waited > .25 || waited > 3) { rpLightNext = null; RpDo(one, Use.LightUp, next.With); }
        }
        RpMoreStep(Math.Clamp(lastDt, 0, .1f));
        if(RpPuffDue() is { } puffed) RpDo(puffed, Use.Puff);
        if(me != null) RpAutoPuffs(me.Address);
        RpRoomsStep();
        if(rpTakeNext is { } take) {
            var waited = clock.Elapsed.TotalSeconds - take.Since;
            if(!rpItems.TryGetValue(take.One, out var one) || !rpItems.TryGetValue(take.Pack, out var pack)) rpTakeNext = null;
            else if(propModels.ModelOf((nint)pack.P.Owner, pack.Slot) != 0 && propModels.ModelOf((nint)one.P.Owner, one.Slot) != 0 && waited > .25 || waited > 3) {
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
                drinkColour.Step(item);
                drinkColour.Look(item, clock.Elapsed.TotalSeconds);
            }
            if(!item.Near) continue;
            propModels.Want((nint)item.P.Owner, item.Slot, RpLookNow(item));
            if(item.P.Rig.Kind is "smoke" or "vape" or "sweet" or "hose" or "bong" or "food") propFaces.Mouths.Wanted((nint)item.P.Owner);
            // (the flash's own stand-in: ready before it's needed)
            var owner = (nint)item.P.Owner;
            if(item.P.Placed) continue;
            if(item.P.Rig.Kind == "camera") propModels.Want(owner, RpFlashSlot, LookKey("rp_flash", LeashSkinClassic, null));
        }
    }

    // ---------------------------------------------------------------- the bone update

    private void ApplyRpProps() {
        PoseRpProps();
    }

    private void PoseRpProps() {
        if(rpScene is not { } scene) return;
        try {
            RpArmsIdle();
            if(rpItems.Count == 0 && rpArms.Count == 0 && propFaces.Heads.Off.Count == 0 && leans.Count == 0 && !propEffects.Any && rpWrecks.Count == 0) return;
            StepRpProps(scene);
        } catch(Exception ex) {
            // (never the whole bone update with it: these put away, and that's that)
            Log.Error(ex, $"[props] put away - something went wrong. Left out for {rpRests.Failed(0, clock.Elapsed.TotalSeconds):0} s");
            rpSaid = "Something went wrong. See /xllog.";
            RpClear();
        }
    }

    private unsafe void StepRpProps(PropScene scene) {
        (rpStillWas, rpStillNow, rpPlainWas, rpPlainNow) = (rpStillNow, 0, rpPlainNow, 0);
        RpWhichStill();
        using var lent1 = Spare.Set(out HashSet<nint> owners);
        foreach(var item in rpItems.Values) owners.Add((nint)item.P.Owner);
        foreach(var key in rpArms.Keys) owners.Add(key.Who);
        foreach(var who in propFaces.Heads.Off) owners.Add(who);
        foreach(var key in leans.Keys) owners.Add(key.Who);
        foreach(var who in scene.Others()) if(ObjectAlive((nint)who)) owners.Add((nint)who);   // (with nothing of their own: held out to them)
        RpLookWho(owners);
        foreach(var who in owners) {
            if(!ObjectAlive(who)) { RpForget(who); continue; }
            if(!RpUnseen(who)) try { propFaces.Heads.Tilt(who, propFaces.FaceOf(who), RpHeadTaken(who), RpOnLens(who), lastDt); RpTrack(who, true); } catch(Exception ex) { RpPutOff(who, ex); }
        }
        foreach(var edit in rpEditsTheirs.Values) edit.Step(lastDt);
        scene.Tick(clock.Elapsed.TotalSeconds);
        // (a hand over what stands there: down to it with them)
        foreach(var to in scene.Reaches) {
            standing.Reaches((nint)to.Actor, RpSide(to.Side), to.Wrist);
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
            var ready = unseen || arm.Length < .01f || arm.Form is not { } its || (helps is { } other ? grips.Ready(other.How, its, arm.HandLength * arm.WorldScale, other.Size, other.Spot)
                : item == null || grips.Ready(item.P, its, arm.HandLength * arm.WorldScale, arm.Length * arm.WorldScale, arm.Weight >= 1));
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
            RpRise(arm, lastDt, (stowed ? -7f : past != null ? past.Since < .46f ? 2 : -1.9f : lean != null ? lean.Going ? -1.9f : arm.Weight < .3f && standing.ToGo(key.Who) > .20f ? -.4f : 1.9f : (item == null || item.Going) && PhoneIn(key.Who, key.Side) ? -4f : item is { Going: true } ? -1.6f : helps is { Type: "lid" } ? 1.35f : item != null && helps == null && RpPackRate(item.P) is { } packed ? packed : item is { P: { Mouth: true, AtLips: true } } && helps == null ? 1.25f : item != null ? item.P.Busy ? 2.6f : 1.55f : helps is { } on ? on.Type is "cap" or "crown" ? 1.25f : on.Type == "flame" ? 1.75f : 1.6f : arm.Type is "cap" or "crown" ? -1.05f : -1.5f));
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
        propEffects.Flash(scene);
        RpPoseWrecks();
        propEffects.Hear(scene);
        propEffects.Step(scene, Math.Clamp(lastDt, 0, .1f));
        foreach(var who in posed) { RecordPre(who); Follow(who); }
    }

    /// <summary>What's told of the props to what they do beside being there.</summary>
    private PropEffects MakePropEffects() {
        var seen = new PropsSeen(rpItems, () => propFaces.Mouths.Known, propFaces.Mouths.LipsOf, RpUnseen, RpWhoHas,
            (who, side) => rpArms.TryGetValue((who, side), out var arm) && arm.Weight > .3f ? (arm.WristWorld, arm.FingersWorld) : null, RpUnder, RpHits);
        var shown = new PropPicture(overlay, GhostHostReady, () => PictureOn, () => picture.Smoke.On(Environment.TickCount64), () => picture.Screen.On(Environment.TickCount64), () => viewSize);
        var air = new SmokeAir(new Random());
        var flash = new PropFlash(rpItems, () => propPack.Rigs, new(who => propModels.By(who, RpFlashSlot), RpPutBones, ObjectAlive));
        var heard = new PropSounds(seen, sounds, new((name, at, volume, far, source) => soundPlayer.Play(name, at, volume, far: far, source: source), pairSounds.Allow, () => config.SoundVolume * soundPlayer.GameVolume(), soundPlayer.From, soundPlayer.Clip),
            () => config.RpSounds, air.Chance);
        return new PropEffects(seen, shown, air, flash, heard, () => config.RpSmoke);
    }

    /// <summary>A kiss, a mouth that's busy, someone being carried: the head's theirs.</summary>
    private bool RpHeadTaken(nint who) => faces.Busy(who) || carryPosed.Contains(who);

    /// <summary>A phone has turned them to its lens this frame.</summary>
    private bool RpOnLens(nint who) => phoneTurnedAt.TryGetValue(who, out var turned) && turned == renderFrame;

    /// <summary>Their face is somebody else's to say: a face picked for a phone, one that's captured or shown as an example.</summary>
    private bool RpFaceElsewhere(nint who) => !config.Enabled || who == faces.Demo.Actor ||
        (SelfActor()?.Address == who ? phoneUp && heldFaces.Mine != 0 || FaceCapturing : RemoteFor(who) is { PhoneUp: true } remote && remote.Face != 0);

    /// <summary>What a swallow asks, and how the neck is written: as the mouth is.</summary>
    private unsafe PropThroats.Others RpThroatOthers => new(openMouths.ThroatBusy, FarFromCamera, PosedBones.PutBack, PosedBones.Write);

    /// <summary>How thick what someone smokes is. Null: nothing.</summary>
    private float? RpSmokeThick(nint who) {
        foreach(var item in rpItems.Values) if(item.P.Owner == who && item.P.Rig.Kind == "smoke") return item.P.Thick;
        return null;
    }

    private void RpForget(nint who) {
        propEffects.Forget(who);
        propFaces.Forget(who);
        rpScene?.Untrack(who);
        foreach(var id in rpItems.Where(i => i.Value.P.Owner == who).Select(i => i.Key).ToArray()) { rpItems.Remove(id); drinkColour.Forget(id); }
        foreach(var side in new[] { 0, 1 }) rpArms.Remove((who, side));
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
            else if(Read(pose, BoneIndex(body, pose, $"j_te_{SideName[side]}"), out wrist, out _) && handPoser.PalmNormal(body, pose, side, out var palm, out var fingers, out _)) hand = RpFrame(fingers, palm);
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
            if(item.Was == null && p.Side != null && !item.WasMouth && !item.WasIn) propFaces.Heads.LookAt(who, item.FromAt, .7f);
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
        var by = propModels.By(who, item.Slot);
        if(!by.There) return;
        // (the one it takes over from: there too, till this one's been drawn)
        if(propModels.Before(who, item.Slot) is { There: true } before) RpPutBones(item, before, p.Rig, parts, at, turn, p.Size * RpSwell(item) * MathF.Max(p.Pack?.Show ?? p.Show, .0001f));
        RpPutBones(item, by, p.Rig, parts, at, turn, p.Size * RpSwell(item) * MathF.Max((p.Pack?.Show ?? p.Show) * (p.Brought || p.Pack != null ? 1 : SmoothStep(item.There)), .0001f));
        RpStillFrom(item, by.Model);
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
            if(p.ByStraw && !p.Placed && propFaces.Mouths.LipsOf(RpWhoHas(p)) is { } mouth) {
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
    private unsafe bool RpPutBones(RpItem kept, Posable by, PropRig rig, Part[] parts, Vector3 grip, Quaternion turn, float size) {
        var pose = by.Pose(out var skeleton);
        if(pose == null || skeleton == null || pose->Skeleton == null || !float.IsFinite(grip.LengthSquared() + turn.LengthSquared())) return false;
        // (a plain one: it goes there as a whole - in a hand too, till its own model's there. RpBaking.cs)
        if(rpBakedModels.TryGetValue(by.Model, out var plain)) { RpPlacePlain(plain, by, pose, skeleton, grip, turn, size); by.Show(true); return true; }
        if(!RpKnowBones(kept, pose, parts.Length)) return false;
        by.Place(skeleton, rig.Kind == "rope" ? grip + Vector3.UnitY * (.6f * size) : grip, 3f);
        by.Show(true);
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
