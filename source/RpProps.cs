using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

// RP props: drinks, smokes, flowers, a microphone, a camera... held, put down, poured, drunk from. What each does - where it
// goes, how it moves, what's left in a glass - is worked out by the scene (RpScene.cs and its parts); here's which there are, whose,
// and what becomes of them. How that's put on the characters, frame by frame: PropsFrame.cs. The arms that have them: PropHands.cs.
//
// The scene has a character's left hand at -X; here +X is their left. So the hands are swapped going in and out (RpHand,
// RpSide): what it calls its right hand is the left one.
/// <param name="pack">What there is.</param>
internal sealed class Props(PropPack pack, Settings config, Props.Others others) {
    /// <param name="Me">Who you are now. 0: nobody.</param>
    /// <param name="Track">Where someone is, for the scene. False: nobody to give one to. (The arms': 6.4i)</param>
    /// <param name="SizeFor">How big a prop is in that hand of theirs; a bag. (The arms': 6.4i)</param>
    /// <param name="HandUp">How far up that hand is with what it has. Null: it isn't. (The arms': 6.4i)</param>
    /// <param name="Made">The scene's just been made: what it asks, and who hears of what happens in it. (6.4j, 6.4k)</param>
    /// <param name="Host">Who touched it last, for this: yours.</param>
    /// <param name="Say">What went wrong, said in the window.</param>
    internal sealed record Others(Func<nint> Me, Func<nint, bool> Track, Func<nint, int, bool, float> SizeFor, Func<nint, int, float?> HandUp, Action<PropScene> Made, int Host, Action<string> Say);

    internal static Hand RpHand(int side) => side == 0 ? Hand.Right : Hand.Left;
    internal static int RpSide(Hand hand) => hand == Hand.Right ? 0 : 1;
    internal const int RpPoseFirst = 4;                    // (how a cigarette, a joint are held till you've chosen: Reversed)

    private readonly Dictionary<long, RpItem> items = new();   // (by the scene's number for it)
    private readonly Retries<nint> rests = new();          // (whose props failed. 0: everyone's)
    private PropScene? scene;

    // ---- what happens to them, for whoever keeps something by the prop, or by who has it

    /// <summary>One's just been taken: it isn't among the others yet.</summary>
    internal event Action<RpItem>? Taken;
    /// <summary>One's on its way down with the hand that has it.</summary>
    internal event Action<RpItem>? Leaves;
    /// <summary>One's gone, however that came: it isn't among the others any more.</summary>
    internal event Action<RpItem>? Gone;
    /// <summary>All of them are about to be cleared away: they're there still.</summary>
    internal event Action? Clearing;
    /// <summary>...and are gone, with all that was kept for them.</summary>
    internal event Action? Cleared;
    /// <summary>Something went wrong with this one's: their arms are nobody's of these any more.</summary>
    internal event Action<nint>? Failed;
    /// <summary>Someone's gone, or starts from nothing: whatever's kept of them.</summary>
    internal event Action<nint>? Forgot;

    // ---- which there are

    /// <summary>Who you are now. 0: nobody.</summary>
    internal nint Me => others.Me();

    /// <summary>What they do together: who drinks what, what's poured where. Null: none has ever been taken. (All that's done with one is asked of it.)</summary>
    internal PropScene? Scene => scene;
    internal Dictionary<long, RpItem>.ValueCollection All => items.Values;
    internal int Count => items.Count;
    internal bool Has(long id) => items.ContainsKey(id);
    internal bool Find(long id, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out RpItem item) => items.TryGetValue(id, out item);
    /// <summary>What's in a hand.</summary>
    internal RpItem? Held(nint who, int side) => scene?.Held(who, RpHand(side)) is { } p && items.TryGetValue(p.Id, out var item) ? item : null;
    /// <summary>What a hand has - not what it's only just putting away.</summary>
    internal RpItem? Has(nint who, int side) => Held(who, side) is { Going: false } item ? item : null;
    /// <summary>What's between someone's lips, in neither hand.</summary>
    internal RpItem? InMouth(nint who) { foreach(var item in items.Values) if(item.P.Owner == who && item.P is { Mouth: true, Side: null }) return item; return null; }
    internal bool AnyMine { get { if(Me is not 0 and var me) foreach(var item in items.Values) if(item.P.Owner == me) return true; return false; } }
    /// <summary>What counts as somebody's own: all but the ones to try with.</summary>
    internal int CountOf(nint who) { var n = 0; foreach(var i in items.Values) if(i.P.Owner == who && !i.Going && !i.Test) n++; return n; }
    /// <summary>...and those.</summary>
    internal int Tests() { var n = 0; foreach(var i in items.Values) if(i.Test) n++; return n; }
    /// <summary>Who a drink goes down, whose breath it is: who has it, or whoever they give it to.</summary>
    internal nint Holder(Prop p) => scene?.FedTo(p.Id) is > 0 and var fed ? (nint)fed : (nint)p.Owner;
    /// <summary>How thick what someone smokes is. Null: nothing.</summary>
    internal float? SmokeThick(nint who) {
        foreach(var item in items.Values) if(item.P.Owner == who && item.P.Rig.Kind == "smoke") return item.P.Thick;
        return null;
    }

    // ---- taken

    internal PropScene SceneNow() {
        if(scene != null) return scene;
        scene = new PropScene(pack.Rigs!) { Mine = p => items.TryGetValue(p.Id, out var item) && (item.From.Length == 0 || item.LetsIn) };
        others.Made(scene);
        return scene;
    }

    /// <summary>A number of theirs that's free for one's model. 0: none.</summary>
    internal nint FreeSlot(nint who) {
        var used = 0UL;
        foreach(var item in items.Values) if(item.P.Owner == who && item.Slot - RpSlotFirst is >= 0 and < RpSlots and var at) used |= 1UL << (int)at;
        var free = BitOperations.TrailingZeroCount(~used);
        return free < RpSlots ? RpSlotFirst + free : 0;
    }

    /// <summary>A prop taken in a hand. Null: it couldn't be (said why).</summary>
    /// <param name="side">-1, 2: a pair's, there already - put down, or between the lips.</param>
    /// <param name="test">One of lots to try with: its number, it counts as nobody's (RpPropTest.cs).</param>
    internal RpItem? Equip(nint who, int side, string type, float fill, out string why, nint test = 0) {
        why = string.Empty;
        if(!pack.Ready()) { why = pack.Problem.Length > 0 ? "The props couldn't be loaded." : "Still loading."; return null; }
        if(LeftOut(who)) { why = "Something went wrong with the props. Try again in a moment."; return null; }
        if(!pack.Has(type) || test == 0 && CountOf(who) >= RpMost) { why = $"{RpMost} props at once at most."; return null; }
        var scene = SceneNow();
        var mine = Me == who;
        if(!others.Track(who)) { why = "Your character isn't ready."; return null; }
        // (side -1, 2 - a pair's: there already, put down or between the lips)
        if(side is 0 or 1 && Held(who, side) is { } had) Remove(had.P.Id);
        var slot = test != 0 ? test : FreeSlot(who);
        if(slot == 0) { why = "Too many props around."; return null; }
        try {
            var size = PropScene.Fixture(pack.Rigs![type].Kind) ? 1 : others.SizeFor(who, side == 1 ? 1 : 0, pack.Rigs![type].Kind == "purse") * RpTypeSize(type);
            var item = new RpItem { P = side is 0 or 1 ? scene.Equip(who, RpHand(side), type, fill, size) : scene.Arrive(who, type, fill, size), Slot = slot, Test = test != 0 };
            // (yours as you've last held one, or as they come; a pair's: as they say)
            if(mine && item.P.Rig.Zones.Length == 4) { scene.SetPose(who, item.P.Id, config.RpPoses?.GetValueOrDefault(type) ?? 0); if(config.RpDyes?.GetValueOrDefault(type) is { } dyes && RpDyesFit(dyes)) item.Dyes = dyes; }
            if(mine && item.P.Rig.Kind == "drink") scene.SetPose(who, item.P.Id, config.RpPoses?.GetValueOrDefault(type) ?? 0);
            if(mine && item.P.Rig.Kind == "smoke") scene.SetPose(who, item.P.Id, config.RpPoses != null && config.RpPoses.TryGetValue(type, out var posed) ? posed : RpPoseFirst);
            if(mine) scene.SetLips(who, item.P.Id, item.P.Rig.Kind == "sweet" ? config.RpLollyAt : config.RpLipAt);
            if(mine && !config.RpIce || RpFluffy(item.P)) item.P.IceOn = false;   // (marshmallows: only when they're asked for)
            // (an empty one: nothing in it, nothing on it)
            if(fill <= 0 && PropScene.Open(item.P.Rig)) { item.P.IceOn = false; scene.Dress(item.P.Id, Top.None, item.P.Dress); }
            if(mine) (item.Key, item.Host) = (RpNewKey(), others.Host);
            item.P.ByHand = PropArms.All.ContainsKey(item.P.Like);
            item.P.Turned = RpHowOf(type, item.P.Rig).Turned;
            Taken?.Invoke(item);
            items[item.P.Id] = item;
            return item;
        } catch(Exception ex) { why = ex.Message; return null; }
    }

    // ---- gone

    /// <summary>Put away as a hand does: down with it first. (Not in a hand: just gone.)</summary>
    internal void LetGo(long id) {
        if(!items.TryGetValue(id, out var item) || item.Going) return;
        var p = item.P;
        // (one that's lent for a drink: it's at their back, and gone there. The hand stays for the next)
        if(p.Kept && !p.Busy && item.Shown) { if(item.PutBy < 0) item.PutBy = 0; return; }
        // (a pack, one still in it: back in the pocket with them)
        if((p.Brought || p.Pack != null) && p.Busy) { scene?.Stop(p.Owner, p.Id); return; }
        if(p.Side is not { } hand || p.Pack != null || !item.Shown || others.HandUp((nint)p.Owner, RpSide(hand)) is not > .02f) { Remove(id); return; }
        if(p.Busy) { scene?.Stop(p.Owner, p.Id); if(p.Busy) scene?.Break(id); }
        item.Going = true;
        Leaves?.Invoke(item);
    }

    /// <summary>One character's put away.</summary>
    internal void PutAway(nint who) {
        foreach(var id in Of(who)) LetGo(id);
    }

    internal void Remove(long id) {
        scene?.Remove(id);
        if(items.Remove(id, out var item)) Gone?.Invoke(item);
    }

    /// <summary>All of them gone - yours, everyone's.</summary>
    internal void Clear() {
        Clearing?.Invoke();                                // (first: an arm that's back to throw is told by what it holds)
        var gone = items.Values.ToArray();
        items.Clear();
        scene?.Clear();
        foreach(var item in gone) Gone?.Invoke(item);
        Cleared?.Invoke();                                 // (with an arm still there it's made again, and what went wrong goes wrong again)
    }

    /// <summary>Someone's gone: theirs with them.</summary>
    internal void Forget(nint who) {
        scene?.Untrack(who);
        foreach(var id in Of(who)) if(items.Remove(id, out var item)) Gone?.Invoke(item);
        Forgot?.Invoke(who);
    }

    private long[] Of(nint who) => items.Values.Where(i => i.P.Owner == who).Select(i => i.P.Id).ToArray();

    // ---- what went wrong

    /// <summary>Something went wrong with this one's props, or with everyone's: none of theirs for a while.</summary>
    internal bool LeftOut(nint who) => rests.Rests(who, clock.Elapsed.TotalSeconds) || rests.Rests(0, clock.Elapsed.TotalSeconds);

    /// <summary>(The bone update) something went wrong with one's: theirs are gone, everyone else's stay. A pair's are there again after a while.</summary>
    internal void PutOff(nint who, Exception ex) {
        Log.Error(ex, $"[props] one's put away - something went wrong. Left out for {rests.Failed(who, clock.Elapsed.TotalSeconds):0} s");
        if(Me == who) others.Say("Something went wrong. See /xllog.");
        foreach(var id in Of(who)) Remove(id);
        Failed?.Invoke(who);
        Forget(who);
    }

    /// <summary>(The bone update) ...with everyone's.</summary>
    internal void PutOff(Exception ex) {
        // (never the whole bone update with it: these put away, and that's that)
        Log.Error(ex, $"[props] put away - something went wrong. Left out for {rests.Failed(0, clock.Elapsed.TotalSeconds):0} s");
        others.Say("Something went wrong. See /xllog.");
        Clear();
    }
}

/// <summary>One of them, as it's here: the scene's, and all that's kept of how it's shown.</summary>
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
    public string PassTo = string.Empty, Via = string.Empty; public double Waits; public long Row;   // (a ball: who it's thrown to, since when it waits there for them; which hoop at - RpBallGame.cs)
    public int Calm; public nint CalmModel; public Vector3 CalmAt; public FFXIVClientStructs.Havok.Common.Base.Math.QsTransform.hkQsTransformf[] CalmBones = [];   // (one of a lot: how long it's lain there as it is; what it was drawn with, where)
    public Part[] CalmParts = []; public AsIs CalmAs; public int CalmFor;   // (...and how it was as that began: RpCalm.cs)
    public Vector3 LevelUp; public float LevelFill = -1;   // (which way up its drink was last levelled for, how full)
    public bool Test;                                 // (one of a lot, only here: RpPropTest.cs)
    public bool Thrown; public double Lain, InBoard; public long ForBoard; public int LainFor;   // (thrown, and since when nobody's done anything with it)
    public bool Flew;                                 // (thrown, fallen, kicked since it was last in a hand: seen further off than what's been put down)
    public BallAir? Air;                              // (a ball: off its hand, how it's rolled round)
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

    /// <summary>As big as the hand that has it now is used to: over to that as it's taken hold of anew.</summary>
    internal float Swell => Slid == null || SwellFrom <= 0 || P.Size <= 0 ? 1 : 1 + (SwellFrom / P.Size - 1) * (1 - SmoothStep(Math.Clamp(Slides, 0, 1)));

    /// <summary>All of how it is that its own moving parts don't tell.</summary>
    internal readonly record struct AsIs(float Fill, float Size, float Show, float Swell, float Stands, float Straw, int Pose, int Tops, bool Ice, bool Dropped, SlappyProps.Pose Grip);
}
