#nullable disable
// (from RP_Props/runtime/PropScene.cs)
using GrabbySlappy;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Ape.Posing;
using static SlappyProps.PropTurns;

namespace SlappyProps;

/// <summary>Which hand of a character holds or uses an RP prop.</summary>
public enum Hand { Left, Right }
/// <summary>Actions a character can perform with an RP prop in the prop scene.</summary>
public enum Use { Pour, Sip, Finish, Puff, Shake, Present, Reveal, Smell, Talk, Interview, Film, Photo, Brush, Apply, CheckMirror, Tug, PutDown, LightUp, ToLips, TakeOut, Flick, TakeOne, Uncap, Recap, TakeFrom, Snip, Strike, ShakeOut, Tap, StubOut, RestOn, Taste, Kindle, HangUp, Stir, Dress, Bite, Eat, Play, Curl, Press, Fan, Wipe, Sling, Scarf, TakeOff, HandOver, LightFor, Catch, Toss, Read, Leaf, LeafBack, Blow, Throw, Dribble, Juggle, Feed, Wave, Draw, Renew }
/// <summary>Cross-actor prop operations that require pair permission from the host.</summary>
public enum Access { PourInto, Receive, PickUp, Interview, Light, Feed }
/// <summary>Position and rotation of a prop or body socket in the prop scene.</summary>
public readonly record struct Pose(Vector3 At, Quaternion Turn)
{
    public Vector3 Axis(Vector3 axis)=>Vector3.Transform(axis,Turn);
    public static Pose Blend(Pose a,Pose b,float f)=>new(Vector3.Lerp(a.At,b.At,f),Quaternion.Slerp(a.Turn,b.Turn,f));
}
// Grip positions are palm contact targets before this layer runs. Lip local +Z faces out, +Y is up.
public readonly record struct ActorPose(Pose Lips,Vector3 LeftGrip,Vector3 RightGrip,Vector3 LeftShoulder,Vector3 RightShoulder,float Reach,Quaternion Chest=default,
    Vector3 LeftPocket=default,Vector3 RightPocket=default,Quaternion Hips=default,
    Vector3 Seam=default,float Hang=.24f,Vector3 Corner=default,BodyRoom Room=null,float RoomScale=1)     // (Corner: from there out to the left side of the mouth, the face's own axes. Seam: where the lips meet, if that's known; Hang: how steeply one hangs out of them)     // (the front pockets of what they wear: on them, where a hand goes in)
{
    public Vector3 Grip(Hand side)=>side==Hand.Left?LeftGrip:RightGrip;
    public Vector3 Shoulder(Hand side)=>side==Hand.Left?LeftShoulder:RightShoulder;
}
/// <summary>Facial expression and gaze weights emitted by the prop scene for one actor.</summary>
public readonly record struct FaceCue(long Actor,Use Action,float Mouth,float Pucker,float Swallow,float Inhale,float Exhale,float Lids=0,float Smile=0,float Show=1,float Back=0,
    Vector3 Look=default,float Looks=0,float Round=0);     // (Look: what they've their eyes on, off the middle of the shoulders, the chest's frame; how much. Round: the lips round something so thick, half of it, metres)
/// <summary>Unique identifier for one active prop effect channel, serial, and cycle.</summary>
public readonly record struct FxKey(long Item,long Serial,int Cycle,string Channel);
/// <summary>One active prop visual or sound effect cue with its age in seconds.</summary>
public readonly record struct Effect(FxKey Key,Cue Cue,float AgeSeconds);
/// <summary>Command asking the prop scene to start an actor's action on a prop.</summary>
public readonly record struct Request(long Actor,long Item,Use Action,long Target=0,float Ml=0,bool Amber=true,long Interviewee=0,Hand Into=Hand.Right,bool Fast=false,bool Hold=false,Top Top=Top.None,bool Sure=false,DragSaid Drag=default);     // (Sure: a pair's, who got there whatever it looks like from here. Fast: gulped down, poured quickly, a cap flicked off. Hold: a pour that goes on till it's let go of)

/// <summary>Live runtime state of one RP prop instance, including its owner, fill, heat, and pose.</summary>
public sealed partial class Prop
{
    internal Prop(long id,string type,PropRig rig,long owner,Hand hand,float size,float fill)
    {
        Parts=new Part[rig.Kind=="book"?PropScene.BookBones:16];Id=id; Type=type; Like=PropScene.LikeOf(type); Rig=rig; Owner=owner; Side=hand; Size=size; Fill=fill;
        // (a cigar, a match, a sweet: whole. An ashtray: empty)
        if(rig.Burns.Length>0||rig.Kind is "match" or "sweet" or "bong" or "food" or "sparkler")Fill=1;
        Cut=rig.Thins.Length>0&&rig.Sleeve>0;               // (nothing to cut off it)
        Count=rig.Kind=="matchbox"?26:rig.Holds;Uncapped=rig.Can&&rig.Tab.Length==0;
        Capacity=rig.Kind is "drink" or "shaker"?EffectCues.CapacityMl(rig):0;
        if(Capacity>0) Liquid=Linear(rig.Kind=="shaker"?"ed9152":rig.Looks);
        Strength=RpStrength.Of(type,rig.Strength);Wakes=RpWakes.In(type);IceOn=rig.Ice.Length>0;
        Tops=GlassTops.Usual(rig);Dress=DrinkDress.Usual;
        if(RpRecipes.Starts.TryGetValue(type,out var own)&&Capacity>0){Mix=RpMix.Full(RpRecipes.Things[own].Drink,Capacity);Liquid=Mixed=RpRecipes.Middle(Mix);if(fill>0)Mix.Be(Capacity*fill);else Mix=new();if(fill>0)Heated(RpRecipes.Heat(own));}
    }
    public long Id {get;}
    public string Type {get;}
    public PropRig Rig {get;}
    public float Size {get;internal set;}
    public long Owner {get;internal set;}
    public Hand? Side {get;internal set;}
    public bool Placed=>Side==null&&!Mouth&&Worn==0;
    public float Thick=>Rig.Thick>0?Size*MathF.Min(Rig.Thick*.72f,.0072f):Rig.Kind=="sweet"?Size*.0019f:Size*(Rig.Kind=="vape"?.0040f:Like=="rp_joint"?.0044f:Rig.Kind=="smoke"?.0039f:0);     // what of it's between the lips: half how thick
    public int Pose {get;internal set;}                         // how a cigarette's held
    public float Lips {get;internal set;}                       // ...and where in the lips: 0 their middle, 1 out of the left corner, -1 out of the right
    public float Aside {get;internal set;}                      // (how far over it is by now: 1 left, -1 right)
    internal float AsideBy;
    public bool Mouth {get;internal set;}                       // between the lips (and in no hand, with no side)
    public float Flame {get;internal set;}                      // a lighter's
    public Pose Grip {get;internal set;}
    public bool Busy {get;internal set;}
    public bool Lit {get;internal set;}
    public bool Fizzy {get;internal set;}
    public float Fill {get;internal set;}
    public float Capacity {get;}
    public float Ml=>Capacity*Fill;
    public Vector3 Liquid {get;internal set;}
    internal Vector3 Mixed;                                     // (...and the colour that came to)
    internal RpMix Mix;                                         // (what's been poured together in it, while it's that)
    public float Wakes {get;internal set;}                      // milligrams of caffeine in a millilitre of it (RpCaffeine.cs)
    public float Strength {get;internal set;}                   // how much of it is alcohol, 0 to 1
    public float Heat {get;internal set;}                       // how hot it is: 1 just made, cooler by and by, 0 cold (PropSteam.cs)
    internal void Heated(float heat){Heat=heat;if(Dress.Hot!=Heat>.35f)Dress=Dress with {Hot=Heat>.35f};}
    /// <summary>So much of something that hot gone in, on so much there was.</summary>
    internal void Heated(float had,float ml,float heat)=>Heated(had<.3f?heat:(Heat*had+heat*ml)/(had+ml));
    /// <summary>A cup's cold in half an hour, a pot keeps it longer.</summary>
    internal void Cools(float dt){if(Heat>0)Heated(Heat<.02f?0:Heat*MathF.Exp(-dt/(Rig.Spout.Length==3?4500:1500)));}
    public Top Tops {get;internal set;}                         // what's on it (its ice apart: IceOn, marshmallows too)
    public DrinkDress Dress {get;internal set;}                 // froth, a pattern on it, what colour its straw is and the like
    public string Recipe {get;internal set;}="";                // made from: as it's made, till something else is poured in
    /// <summary>What's in it, as it's mixed - only its colour, if that's all that's known.</summary>
    internal RpMix Inside
    {
        get
        {
            if(Mix==null||Vector3.DistanceSquared(Mixed,Liquid)>1e-6f)
            {
                Mix=RpMix.Full(new(new(MathF.Pow(MathF.Max(Liquid.X,0),1/2.2f),MathF.Pow(MathF.Max(Liquid.Y,0),1/2.2f),MathF.Pow(MathF.Max(Liquid.Z,0),1/2.2f))),MathF.Max(Ml,.1f));Mixed=Liquid;
            }
            if(Mix.Ml>Ml+.01f)Mix.Take(Mix.Ml-Ml);
            // (filled up again: as it was made, or as it's always been)
            else if(Ml>.1f&&Mix.Ml<Ml-.5f)
            {
                if(Mix.Ml<.5f)Mix=RpRecipes.Find(Recipe) is {} made&&made.Glass==Type?RpRecipes.Make(made,Rig,Capacity).Mix:RpRecipes.Starts.TryGetValue(Type,out var own)?RpMix.Full(RpRecipes.Things[own].Drink,Ml):RpMix.Full(new(new(MathF.Pow(MathF.Max(Liquid.X,0),1/2.2f),MathF.Pow(MathF.Max(Liquid.Y,0),1/2.2f),MathF.Pow(MathF.Max(Liquid.Z,0),1/2.2f))),Ml);
                Mix.Be(Ml);
            }
            return Mix;
        }
    }
    /// <summary>Can't be seen through.</summary>
    internal bool Clouded=>Rig.Strips!=0&&Fill>0&&RpRecipes.Thick(Inside);
    public bool ByStraw=>GlassTops.ByStraw(Rig,Tops);
    public bool IceOn {get;internal set;}                       // its ice in it, if it comes with any
    static Vector3 Linear(string hex)
    {
        var rgb=Convert.FromHexString(hex[..6]);
        float Channel(int i)=>MathF.Pow(rgb[i]/255f,2.2f);
        return new(Channel(0),Channel(1),Channel(2));
    }
    public float Open {get;internal set;}
    // ---- (RpKit.cs, RpTaking.cs)
    public int Count {get;internal set;}                        // how many are left in it
    public float Ash {get;internal set;}                        // a cigar's: as much as hangs on, 1
    public bool Cut {get;internal set;}                         // ...its end's off
    public string Ends {get;internal set;}="";                  // an ashtray's: what's been stubbed out in it, in turn
    public Prop On {get;internal set;}                          // the ashtray it lies in; a hose's hookah
    public int Notch {get;internal set;}                        // ...where in its rim; which of its hoses
    public int Slot {get;internal set;}                         // which one it is of what it's taken out of
    public int Ring {get;internal set;}                         // a pizza's: which of its slices is had next, which way round the others lie from there
    internal int RingBy=1;internal bool Hole;                   // ...one's just gone from there
    public int Taken {get;internal set;}                        // a hookah's: which of its hoses are out
    public float Drawn {get;internal set;}                      // ...how hard it's being drawn on
    public bool Spent {get;internal set;}                       // done with: nothing left of it to hold
    public float HoldOpen {get;internal set;}                   // its hand not closed on it yet
    public float Glow {get;internal set;}                       // a bowl, a bucket: red hot
    public float Haze {get;internal set;}                       // ...how much smoke stands in it
    public float Bead {get;internal set;}
    internal bool Clearing;
    internal Vector3 BitAt;                                     // food: where the last bite was
    public float Played {get;internal set;}                     // a console: how long there's been a game on
    public float Taste {get;internal set;}                      // a sweet: at the lips
    public float Turns {get;internal set;}                      // stirring: how far round
    public float Stirred {get;internal set;}                    // ...being stirred
    public float StrawAt {get;set;}                             // which way round its straw is, as drawn
    internal float HeapIs;internal double HeapAt=double.NaN;    // (how high what's in it lies by now)
    internal float Fell=-1,FellFrom,Snipped=-1,Flung=-1;        // (its ash on its way down; its end; a crown)
    public bool Lipping=>Rig.Kind=="smoke"||Rig.Kind=="sweet"&&Rig.Bulky==0;   // can be left between the lips
    public Vector3 Tip=>PropScene.TipOf(this);                  // where it burns
    // ---- (RpBooks.cs)
    public float Turning {get;internal set;}                    // a leaf on its way over: 0 to 1 forward, 0 to -1 back; how many lay on the left as it was taken
    internal int TurnFrom;
    internal float SpreadV,ShareV;                              // (how fast it's opening, how fast those go over)
    internal float Share;                                       // (how much of the book's on the left)
    public Part Wand {get;internal set;}                        // the bubbles' wand: where that is, by the bottle; out of it; how hard it's being blown through
    public bool WandOut {get;internal set;}
    public float Blows {get;internal set;}
    public bool Uncapped {get;internal set;}                    // its cap's off, and stays off
    internal float CapTurn,CapUp;                               // (a cap on its way: how far round, how far up)
    internal bool CapHeld;
    internal (double At,float Open,float Action,float CapUp,float CapTurn,bool Held) Broke=(-1e9,0,0,0,0,false);   // (how it was open as something it was at ended: over to how it is from there)
    public float Action {get;internal set;}
    public float Took {get;internal set;}=1;                    // the last drag on it: how much of a usual one that was
    public bool ByHand {get;internal set;}                      // its arm's taken to the lips and back by the host (RpCarry.cs): here only when
    public bool AtLips {get;internal set;}                      // ...on its way there, or there
    public bool Lipped {get;internal set;}                      // doing something at the lips
    public float Tipped {get;set;}                             // ...how far over it is, as last drawn (radians from straight up); how near the lips it's come;
    public float Near {get;set;}                               // how far back the head's been put for it (radians): the plugin says, each frame
    public float Leant {get;set;}
    public float Tilt {get;internal set;}                       // a glass there: how far over
    /// <summary>Brought somewhere: how it is there (Away: how much of the way).</summary>
    public Pose? ToBe {get;internal set;}
    /// <summary>A drink's being made in it: held up before them all along (Raised: how far up that is). Kept: one that's lent for it, at their back till it's wanted.</summary>
    public bool Making {get;internal set;}
    public bool Kept {get;internal set;}
    internal float Raised;internal Pose? Up;internal Pose Before;
    internal PropScene.Reaching? Wants;                         // (one that stands there, a drink being made in it: whose hand's to get to it, and where)
    /// <summary>One that's the same both ways, brought the other way round: that's how it's held.</summary>
    public bool Round {get;internal set;}
    public float Away {get;internal set;}                       // how far from where it's held to what it's doing (0 to 1)
    /// <summary>Taken up as a hand was round it where it stood: held just so, by its body - which way round it is in that hand (radians). Null: held as it's made to be.</summary>
    public float? AsGripped {get;set;}
    /// <summary>Only had up for a sip: it goes back to where it stood (PutAt). That's where it's held meanwhile, not down at their side.</summary>
    public bool GoesBack {get;set;}
    /// <summary>What there is in it, if it's all one thing out of the list: a pair's has the same.</summary>
    public string Of {get;internal set;}="";
    public bool Gently {get;internal set;}                       // poured slowly: what it's poured on stays under it, or over
    /// <summary>Where it's drawn, in the hand as that's ended up (the host's; null: nobody's said).</summary>
    public Pose? Seen {get;set;}
    public Vector3? OtherWay {get;internal set;}               // cradled in both hands: which way the other one's palm is to it
    public Vector3? HandWay {get;internal set;}                 // which side of it the hand's on there (the fingers' way), if that's told
    public float? Turned {get;set;}                             // one with a handle: which way round it is in a left hand (degrees; the host's hold)
    public bool Placing {get;internal set;}                     // moved by the scene for all that: poured from, put down
    public Prop Pack {get;internal set;}                        // still in a pack: that one
    internal float ByIt;                                       // held beside something wide that's in the other hand: how far over there
    internal bool Above;                                       // ...the hand comes to it from over it, its thumb on top
    public bool Reaching {get;internal set;}                    // ...a hand on its way to it, or there
    public Pose? Goal {get;internal set;}                       // ...where it's taken hold of, and pulled up to
    public float Rise {get;internal set;}                       // ...how far up out of it
    public bool Brought {get;set;}                              // a pack only there for one out of it: brought up, taken away again
    public bool Leaving {get;internal set;}
    public float Show {get;internal set;}=1;                    // how much of it there is to see: nothing of it, in a pocket
    public Pose? Held {get;internal set;}                       // where its hand has it: off the shoulder, as the chest's turned
    internal int LidBy;                                        // a box's lid in their other hand: which side of it that's on (0: in nobody's)
    internal bool Offered;                                     // held out to be looked at
    public bool Second {get;internal set;}                      // the other hand's on it too
    public Vector3 PutAt {get;internal set;}                    // the spot it was put down on, and which way round
    public float PutYaw {get;internal set;}
    public Quaternion? Lies {get;internal set;}                 // (put down some other way than on its foot: fallen, thrown - RpTumble.cs)
    public Part[] Parts {get;}
    // ---- (RpGym.cs)
    public ArmSample? Arm {get;internal set;}                       // the whole arm that has it, if the scene has that worked out
    internal ArmSample? PosedFrom;internal double PosedAt=-9;       // (over from another pose: how it was, since when)
    public float Spread {get;internal set;}                     // a fan: how far open
    internal bool SpreadKnown,Fanning,FaceSeen;internal Vector3 FaceOff;
    public int Worn {get;internal set;}                         // a towel in no hand: over the left shoulder, the right one, round the neck
    public int LaysOn {get;internal set;}                       // ...where it's being put, or taken from: how much of it's there already
    public float Lays {get;internal set;}
    public float Dabs {get;internal set;}                       // ...on the open hand
    /// <summary>Lies there, nothing to do with it, nothing changing (the host's to say: RpPropTest.cs).</summary>
    public bool Still {get;set;}
    // ---- (RpBalls.cs)
    public float AirAt {get;internal set;}                      // a ball off the hand: how far through that (0: in it), how long it takes, to the floor or up
    public float AirFor {get;internal set;}
    public bool AirDown {get;internal set;}
    public float Swish {get;internal set;}                      // a hoop: something's just gone through its net (seconds since; 0: long ago), from which side
    internal Vector3 SwishBy;
    public Vector3 World(Vector3 socket)=>EffectCues.Socket(Rig,Grip.At,Grip.Turn,Size,socket);
    internal double LitAt,FizzAt;
    public int Out {get;internal set;}                          // 1 held out to somebody: a smoke between finger and thumb, however it's held else; 2 on its way out of somebody's pack, by its end
    internal float Warm;                                        // (unlit, a flame at it: how near it is to burning)
    internal long Guest;                                        // (a glass: who else pours into it)
    // ---- (RpBurning.cs, RpToss.cs)
    public string Like {get;}                                   // what it\'s held and handled like, if it\'s a kind of something there already is
    public float Lasts {get;set;}                               // one that burns down: how long, left to itself (minutes; 0: as usual)
    public bool Told {get;set;}                                 // ...a pair\'s: its ash falls when they say so
    public float Pushed=>PropScene.PushOf(this);                // ...how far it\'s been moved on in the fingers, as it gets short
    internal float BurnOff;internal int Falls;
    public Tossed Fly {get;internal set;}                       // tossed: its way
    internal Vector3 FlyMiddle;internal (Vector3 Speed,Vector3 Spin,float Stays) TossSaid;
    /// <summary>A glass by its top: 1 up in front, 2 at their side. 0: round it (TopHold.cs).</summary>
    public int Grasp=>TopHold.Now(this);
    internal int Empty;                                          // (a six: which places nothing stands in, a bit each)
    internal bool ByTop;                                         // (by its neck for now: on its way out of a six)
    internal bool Aside_;                                       // (something else is being done with it than drinking: the hand round it till that\'s over)
    internal long LitSerial,FizzSerial;
}

// Single authority per scene. All methods and frame output consumption on the same thread.
public sealed partial class PropScene
{
    readonly IReadOnlyDictionary<string,PropRig> catalog;
    readonly Dictionary<long,Prop> items=new();
    readonly Dictionary<long,ActorPose> actors=new();
    readonly List<Job> jobs=new();
    readonly List<Effect> effects=new();
    readonly List<FaceCue> faces=new();
    readonly List<long> facesOf=new();                          // (whose: the job's number; one just hanging in the lips: less than nothing)
    readonly Dictionary<long,(long Of,FaceCue Cue,FaceCue From,double Since)> faceWas=new();
    readonly List<(Effect Effect,double Start,double End)> tails=new();
    long next,serial;
    double clock;
    public PropScene(IReadOnlyDictionary<string,PropRig> rigs)=>catalog=rigs;
    public IReadOnlyDictionary<long,Prop> Props=>items;
    public IReadOnlyList<Effect> Effects=>effects;
    public IReadOnlyList<FaceCue> Faces=>faces;
    // The host checks pair permissions using requester, other actor, instance, operation.
    public Func<long,long,long,Access,bool> Permission {get;set;}=(_,_,_,_)=>false;
    // Optional feedback from the previous IK pass. Returning false aborts before any new transfer.
    public Func<Prop,Pose,bool> Contact {get;set;}=(_,_)=>true;
    // Notification only. Queue commands until Tick completes.
    public event Action<Request,string> Ended;
    public string Reason {get;private set;}="";
    bool Reject(string why){Reason=why;return false;}
    static bool Finite(Vector3 v)=>float.IsFinite(v.LengthSquared());
    static Vector3 Y=>Vector3.UnitY;
    static Vector3 Z=>Vector3.UnitZ;
    static Vector3 X=>Vector3.UnitX;
    static Quaternion Rot(Vector3 axis,float angle)=>Quaternion.CreateFromAxisAngle(axis,angle);
    static Vector3 Flat(Vector3 v)=>new(v.X,0,v.Z);
    static Vector3 Unit(Vector3 v,Vector3 fallback)=>v.LengthSquared()<1e-8f?fallback:Vector3.Normalize(v);
    static Quaternion Facing(Vector3 forward)=>Rot(Y,MathF.Atan2(forward.X,forward.Z));
    static float Ease(float x){x=Math.Clamp(x,0,1);return x*x*(3-2*x);}
    static float Sign(Hand? h)=>h==Hand.Left?-1:1;
    public void Track(long actor,ActorPose pose)
    {
        if(actor<=0 || !Finite(pose.Lips.At) || !Finite(pose.LeftGrip)||!Finite(pose.RightGrip)||
            !Finite(pose.LeftShoulder)||!Finite(pose.RightShoulder)|| !(pose.Reach>0 && pose.Reach<=10)||
            !(MathF.Abs(pose.Lips.Turn.LengthSquared()-1)<.01f))throw new ArgumentException("Invalid actor pose");
        actors[actor]=pose with {Lips=pose.Lips with {Turn=Quaternion.Normalize(pose.Lips.Turn)}};
    }
    public Prop Held(long actor,Hand hand)=>items.Values.FirstOrDefault(p=>p.Owner==actor && p.Side==hand);
    public Prop Equip(long actor,Hand hand,string type,float fill=1,float size=1)
    {
        if(!actors.ContainsKey(actor)||!Enum.IsDefined(hand)||Held(actor,hand)!=null)throw new InvalidOperationException("Hand unavailable");
        if(!catalog.TryGetValue(type,out var rig)||rig.Kind is "fluid" or "flash" or "vapor" or "stream"||
           !(fill>=0 && fill<=1) || !(size>=.25f && size<=3))throw new ArgumentException("Invalid prop");
        var p=new Prop(++next,type,rig,actor,hand,size,rig.Kind is "drink" or "shaker"?fill:0);
        items.Add(p.Id,p); Rest(p); Sample(p);return p;
    }
    /// <summary>(a pair's, as it's first heard of) there already, in nobody's hand: put down (Put), or between the lips (PutInMouth).</summary>
    public Prop Arrive(long actor,string type,float fill=1,float size=1)
    {
        if(!actors.ContainsKey(actor))throw new InvalidOperationException("Nobody there");
        if(!catalog.TryGetValue(type,out var rig)||rig.Kind is "fluid" or "flash" or "vapor" or "stream"||
           !(fill>=0 && fill<=1) || !(size>=.25f && size<=3))throw new ArgumentException("Invalid prop");
        var p=new Prop(++next,type,rig,actor,Hand.Right,size,rig.Kind is "drink" or "shaker"?fill:0){Side=null};
        items.Add(p.Id,p); Sample(p);return p;
    }
    static bool Reach(ActorPose a,Hand hand,Vector3 pos)=>Vector3.Distance(pos,a.Shoulder(hand))<=a.Reach;
    bool Allowed(long a,long b,long id,Access op)=>a==b||Permission(a,b,id,op);
    // Hit point is the base of the vessel, not its grip. No actor transform is read after placement.
    // Where a prop is when it's been put down on a spot: on its end, or on its back.
    public static Pose Resting(PropRig rig,float size,Vector3 point,float yaw)
    {
        if(!rig.Lies)
        {
            var stands=Rot(Y,yaw)*Upright;
            var foot=rig.Box.Length==6?rig.Box[2]:0;
            return new(point+Vector3.Transform((rig.Anchor-new Vector3(0,0,foot))*size,stands),stands);
        }
        // (flat on the side its hand's at, what it points with ahead)
        if(rig.Kind=="book"&&yaw<=MathF.Tau*12)
        {
            // (shut: on its back, its title to who put it there)
            var shut=Rot(Y,yaw)*Aimed(-Z,-X);return new(point+Vector3.Transform((rig.Anchor-new Vector3(rig.Box[3],(rig.Box[1]+rig.Box[4])/2,(rig.Box[2]+rig.Box[5])/2))*size,shut),shut);
        }
        if(rig.Flank!=0&&rig.Kind!="book"&&rig.Box.Length==6)
        {
            bool over=yaw>MathF.Tau*4;var side=Rot(Y,yaw)*Rot(Z,over?0:MathF.PI)*new Quaternion(.5f,.5f,.5f,.5f);
            return new(point+Vector3.Transform((rig.Anchor-new Vector3(rig.Box[over?0:3],(rig.Box[1]+rig.Box[4])/2,(rig.Box[2]+rig.Box[5])/2))*size,side),side);
        }
        // Its front (-Y) up, its length along the surface, balanced on its middle.
        var q=Rot(Y,yaw)*Rot(X,MathF.PI);
        q=Rot(Y,yaw)*Aimed(Z,-Y);
        float back=rig.Box.Length==6?rig.Box[4]:.01f, middle=rig.Box.Length==6?(rig.Box[2]+rig.Box[5])/2:0;
        return new(point+Vector3.Transform((rig.Anchor-new Vector3(0,back,middle))*size,q),q);
    }
    /// <summary>Which way round it's put down there; what lies on its side has which one in that too (eight turns more: a left hand's).</summary>
    public static float PutWay(Prop p,float yaw)=>p.Rig.Flank==0?yaw:p.Rig.Kind=="book"?p.Pose==2?MathF.IEEERemainder(yaw,MathF.Tau)+MathF.Tau*16+MathF.PI:MathF.IEEERemainder(yaw-.95f*Sign(p.Side),MathF.Tau):MathF.IEEERemainder(yaw,MathF.Tau)+(Sign(p.Side)>0?MathF.Tau*8:0);
    public const float PutReach=3.2f;
    // Anything but a balloon, anywhere near: the hand goes toward the spot and lets go of it there.
    public bool Place(long actor,long id,Vector3 point,float yaw=0)
    {
        Reason="";
        if(!items.TryGetValue(id,out var p)||p.Owner!=actor||p.Placed||p.Busy||p.Rig.Kind is "rope" or "hose")return Reject("That can't be put down");
        if(jobs.Any(j=>j.P.Owner==actor))return Reject("Finish the current gesture first");
        if(!Finite(point)||!float.IsFinite(yaw))return Reject("Pick a spot");
        if(Vector3.Distance(point,actors[actor].Shoulder(p.Side.Value))>PutReach)return Reject("Too far away");
        p.PutAt=point;p.PutYaw=PutWay(p,yaw);p.Busy=true;
        jobs.Add(new Job{P=p,R=new(actor,id,Use.PutDown),Serial=++serial,Start=clock,Initial=p.Fill});
        return true;
    }
    // (a pair's: there already)
    public void Put(long id,Vector3 point,float yaw)
    {
        if(!items.TryGetValue(id,out var p)||p.Busy)return;
        p.PutAt=point;p.PutYaw=yaw;p.Side=null;p.Worn=0;p.Lies=null;p.Grip=Resting(p.Rig,p.Size,point,yaw);
    }
    /// <summary>Lying there, or on its way: out of whatever hand it was in. (spot: what's under it)</summary>
    public bool Lie(long id,Pose grip,Vector3 spot)
    {
        if(!items.TryGetValue(id,out var p)||p.Busy||!Finite(grip.At)||!Finite(spot))return false;
        if(!p.Placed){p.Side=null;p.Mouth=false;p.Worn=0;p.Held=null;p.AsGripped=null;p.GoesBack=false;p.Wind=0;RestBy(p);}
        p.PutAt=spot;p.Lies=grip.Turn;p.Grip=grip;return true;
    }
    // Another's, put down: touched, it's this one's, where it stands.
    public bool Adopt(long id,long actor)
    {
        if(!items.TryGetValue(id,out var p)||!p.Placed||p.Busy||!actors.ContainsKey(actor))return false;
        p.Owner=actor;p.Held=null;return true;
    }
    public bool PickUp(long actor,long id,Hand hand)
    {
        Reason="";
        if(!items.TryGetValue(id,out var p)||!p.Placed||p.Busy||!actors.TryGetValue(actor,out var a)||
            !Enum.IsDefined(hand)||Held(actor,hand)!=null||!Allowed(actor,p.Owner,id,Access.PickUp))
            return Reject("Pickup unavailable");
        if(Vector3.Distance(p.Grip.At,a.Shoulder(hand))>PutReach)return Reject("Too far away");
        p.Owner=actor;p.Side=hand;p.Worn=0;p.Arm=null;p.Lies=null;p.Held=null;p.Fly=null;if(p.Rig.Kind!="hose")p.On=null;Rest(p);return true;
    }
    public bool Give(long actor,long id,long to,Hand hand)
    {
        Reason="";
        if(!items.TryGetValue(id,out var p)||p.Placed||p.Busy||p.Owner!=actor||
           !actors.TryGetValue(to,out var a)||!Enum.IsDefined(hand)||Held(to,hand)!=null||
           !Allowed(actor,to,id,Access.Receive))return Reject("Hand-off unavailable");
        if(!Reach(a,hand,p.Grip.At))return Reject("Recipient out of reach");
        p.Owner=to;p.Side=hand;p.Held=null;Rest(p);return true;
    }
    // From one of its holder's hands to the other.
    public bool ToHand(long actor,long id,Hand hand)
    {
        Reason="";
        if(!items.TryGetValue(id,out var p)||p.Owner!=actor||p.Side==null||p.Pack!=null||p.Busy||
           !actors.ContainsKey(actor)||!Enum.IsDefined(hand))return Reject("Not in a hand");
        if(p.Side==hand)return true;
        if(Held(actor,hand)!=null)return Reject("That hand is full");
        p.Side=hand;p.Held=null;Rest(p);return true;
    }
    // (Handed from one to another: RpTogether.cs)
    public bool SetLit(long actor,long id,bool on)
    {
        if(!items.TryGetValue(id,out var p)||p.Owner!=actor||p.Busy||p.Rig.Kind is not ("smoke" or "match" or "hookah" or "firework" or "sparkler")||on&&(BurntOut(p)||p.Rig.Kind=="sparkler"&&p.Fill<=0))return false;
        Light(p,on);return true;
    }
    void Light(Prop p,bool on)
    {
        if(p.Lit==on)return;
        p.Lit=on;p.LitAt=clock;p.LitSerial=++serial;p.Ahead=0;
    }
    public bool SetFizz(long actor,long id,bool on)
    {
        if(!items.TryGetValue(id,out var p)||p.Owner!=actor||p.Type!="rp_highball")return false;
        if(p.Fizzy==on)return true;
        p.Fizzy=on;p.FizzAt=clock;p.FizzSerial=++serial;return true;
    }
    public bool SetIce(long actor,long id,bool on)
    {
        if(!items.TryGetValue(id,out var p)||p.Owner!=actor||p.Rig.Ice.Length==0)return false;
        Iced(p,on);p.IceOn=on;return true;
    }
    /// <summary>Made: in the glass it's in, if that's the right one - what's in it, what's on it.</summary>
    internal bool Make(long actor,long id,RpRecipes.Recipe r)
    {
        if(!items.TryGetValue(id,out var p)||p.Owner!=actor||p.Busy||p.Capacity<=0||p.Type!=r.Glass)return false;
        var m=RpRecipes.Make(r,p.Rig,p.Capacity);
        (p.Mix,p.Fill,p.Strength,p.Tops,p.Dress,p.Recipe)=(m.Mix,m.Fill,m.Strength,m.Tops&~(Top.Ice|Top.Fluff),m.Dress,r.Id);p.Wakes=RpWakes.Made(r.Parts);
        p.Liquid=p.Mixed=RpRecipes.Middle(m.Mix);p.IceOn=(m.Tops&(Top.Ice|Top.Fluff))!=0;p.Heated(r.Hot?1:0);
        return true;
    }
    /// <summary>All of it's in there: from here on it's that drink, as exactly as it's written. What's on it stays as it is.</summary>
    internal bool Finish(long actor,long id,RpRecipes.Recipe r)
    {
        if(!items.TryGetValue(id,out var p)||p.Owner!=actor||p.Busy||p.Type!=r.Glass)return false;
        var m=RpRecipes.Make(r,p.Rig,p.Capacity);
        (p.Mix,p.Fill,p.Strength,p.Dress,p.Recipe)=(m.Mix,m.Fill,m.Strength,m.Dress,r.Id);p.Wakes=RpWakes.Made(r.Parts);p.Liquid=p.Mixed=RpRecipes.Middle(m.Mix);p.Heated(r.Hot?1:0);
        return true;
    }
    public bool SetTop(long actor,long id,Top top,bool on)
    {
        if(!items.TryGetValue(id,out var p)||p.Owner!=actor||(GlassTops.Can(p.Rig)&top)==0)return false;
        if((top&(Top.Ice|Top.Fluff))!=0){Iced(p,on);p.IceOn=on;return true;}
        // (one or the other through the same hole, on the same spot)
        p.Tops=on?p.Tops|top:p.Tops&~top;return true;
    }
    public void Dress(long id,Top tops,DrinkDress dress){if(items.TryGetValue(id,out var p)){p.Tops=tops&GlassTops.Can(p.Rig)&~(Top.Ice|Top.Fluff);var hot=p.Dress.Hot;p.Dress=dress;if(hot!=dress.Hot)p.Heated(dress.Hot?1:0);}}
    /// <summary>Some more of something in it: slowly, it stays on what's there or goes under it.</summary>
    internal bool AddTo(long actor,long id,string thing,float ml,bool slowly)
    {
        if(!items.TryGetValue(id,out var p)||p.Owner!=actor||p.Busy||p.Rig.Can&&p.Rig.Solid==0||!RpRecipes.Things.TryGetValue(thing,out _))return false;
        ml=MathF.Min(ml,p.Capacity-p.Ml);if(ml<.5f)return Reject("It's full");
        if(p.Ml<.3f){p.Mix=new();p.Strength=p.Wakes=0;p.Dress=DrinkDress.Usual with {Straw=p.Dress.Straw};p.Mixed=p.Liquid;}
        p.Heated(p.Ml,ml,RpRecipes.Heat(thing));
        p.Wakes=RpStrength.Mixed(p.Ml,p.Wakes,ml,RpWakes.Of(thing));
        var mix=p.Inside;p.Strength=RpRecipes.Add(mix,p.Strength,thing,ml,slowly);p.Fill=Math.Clamp(p.Fill+ml/p.Capacity,0,1);p.Liquid=p.Mixed=RpRecipes.Middle(mix);p.Recipe="";return true;
    }
    /// <summary>A bottle of that, to be poured from. gently: down the side, so it stays in a layer.</summary>
    internal void Holds(long id,string thing,bool gently)
    {
        if(!items.TryGetValue(id,out var p)||p.Capacity<=0||!RpRecipes.Things.TryGetValue(thing,out var of))return;
        p.Mix=RpMix.Full(of.Drink,MathF.Max(p.Ml,.1f));p.Liquid=p.Mixed=RpRecipes.Middle(p.Mix);p.Strength=of.Strength;p.Wakes=RpWakes.Of(thing);p.Recipe="";p.Uncapped=true;p.Open=1;p.Gently=gently;p.Of=thing;p.Heated(RpRecipes.Heat(thing));
    }
    /// <summary>Stirred till it's all one.</summary>
    public bool StirIt(long actor,long id){if(!items.TryGetValue(id,out var p)||p.Owner!=actor||p.Fill<=0)return false;p.Inside.Stir(4);p.Dress=p.Dress with {Art=Art.None};p.Liquid=p.Mixed=RpRecipes.Middle(p.Mix);return true;}
    // Another drink in it: that colour (as light goes), and nothing of what was mixed before.
    public void SetColour(long id,Vector3 linear){if(items.TryGetValue(id,out var p)&&!p.Busy&&p.Capacity>0&&Finite(linear)){p.Liquid=Vector3.Clamp(linear,default,Vector3.One);p.Mix=null;p.Recipe="";}}
    public void SetStrength(long id,float strength,float wakes=0){if(items.TryGetValue(id,out var p)&&float.IsFinite(strength+wakes))(p.Strength,p.Wakes)=(Math.Clamp(strength,0,1),Math.Clamp(wakes,0,4));}
    // Local bar setup command. Use it to stock a shaker or replenish a bottle outside an action.
    public bool Stock(long actor,long id,float ml,Vector3 linearRgb)
    {
        if(!items.TryGetValue(id,out var p)||p.Owner!=actor||p.Busy||p.Capacity==0||
           !(ml>=0&&ml<=p.Capacity)||!Finite(linearRgb)||Vector3.Clamp(linearRgb,default,Vector3.One)!=linearRgb)return false;
        p.Fill=ml/p.Capacity;p.Liquid=linearRgb;if(ml>0&&RpRecipes.Starts.TryGetValue(p.Type,out var own))p.Heated(RpRecipes.Heat(own));return true;
    }
    /// <summary>Where it's held while it's only held, if that's been worked out for it (off the shoulder, arm lengths, x to its own side).</summary>
    internal static Vector3? IdleOf(Prop p)=>TwoHands.Idle.TryGetValue(p.Type,out var idle)?idle.At:null;
    /// <summary>...and how it's turned there, by the chest. (s: 1 for a left hand)</summary>
    internal static Quaternion IdleTurn(Prop p,float s)=>TwoHands.Idle.TryGetValue(p.Type,out var idle)?Mir(idle.Turn,s):Upright;
    void Rest(Prop p)
    {
        RestBy(p);p.Before=p.Grip;p.Up=null;
        if((p.Kept||p.Raised>0)&&actors.TryGetValue(p.Owner,out var a))HoldUp(p,a);
        else if(p.Wind>0&&p.Side!=null&&p.Pack==null&&!p.Busy&&actors.TryGetValue(p.Owner,out a))WindUp(p,a);
    }
    void RestBy(Prop p)
    {
        p.Open=p.Uncapped?1:0;p.CapTurn=p.CapUp=0;p.CapHeld=false;p.Action=0;p.Flame=0;p.Second=false;p.OtherWay=null;p.AtLips=false;p.Lipped=false;p.Placing=false;p.Away=0;p.HandWay=null;p.ToBe=null;
        p.Goal=null;p.Reaching=false;p.Above=false;p.Leaving=false;p.Turning=0;p.Blows=0;p.WandOut=false;p.AirAt=0;p.Arm=null;p.Lays=p.Dabs=0;p.Fanning=false;p.Drawing=false;p.Out=0;p.ByTop=false;p.Show=p.Brought||p.Spent||p.Smashed?0:1;p.HoldOpen=0;p.Offered=false;p.Taste=0;p.Stirred=0;p.Haze=0;p.Bead=0;if(!p.Busy)p.Glow=0;
        if(p.Rig.Kind=="match"&&p.Lit)p.Flame=Ease((float)(clock-p.LitAt)/.10f)*Ease(p.Fill/.05f);
        if(p.Pack!=null){p.Rise=0;p.Grip=InPack(p,p.Pack.Grip);return;}
        if(p.Placed){if(p.Fly!=null)p.Grip=FlyGrip(p);else if(p.On!=null&&p.Rig.Kind=="smoke"&&!p.Busy)p.Grip=InNotch(p,p.On,p.Notch);return;}
        if(p.Side==null&&p.Worn>0){p.Grip=WornPose(p);return;}
        if(p.Side==null){p.Grip=LipsPose(p);return;}
        if((Gym(p)||BagArm(p))&&!p.Busy)p.Arm=GymRest(p);
        var a=actors[p.Owner];
        // (as the chest is: the head looks round without it)
        var chest=a.Chest==default?Facing(a.Lips.Axis(Z)):a.Chest;
        if(p.Held is {} held){p.Grip=new(a.Shoulder(p.Side.Value)+Vector3.Transform(held.At,chest),Quaternion.Normalize(chest*held.Turn));return;}
        var turn=Facing(Vector3.Transform(Z,chest));
        if(TwoHands.Idle.TryGetValue(p.Type,out var idle)){p.Grip=new(a.Grip(p.Side.Value),Quaternion.Normalize(turn*Mir(p.ByIt>0&&p.Rig.Kind=="food"?Rot(Y,.55f*Smooth(p.ByIt))*idle.Turn:idle.Turn,Sign(p.Side))));return;}   // (out to the side, past a box: its far end no longer across them)
        p.Grip=new(a.Grip(p.Side.Value),p.Rig.Kind=="smoke"?SmokeRest(p,turn):p.Rig.Kind=="crate"?turn*Rot(Y,MathF.PI/2)*Upright:p.Rig.Kind=="pistol"?turn*PistolTurn(p.Pose,Sign(p.Side)):p.Rig.Kind=="purse"?turn*Rot(X,p.Rig.Lugs.Length==1?-.36f:0)*Rot(Y,Sign(p.Side)*MathF.PI/2)*Upright:p.Rig.Kind=="match"?turn*TwoBone.Between(Z,new Vector3(Sign(p.Side)*-.18f,.93f,.32f)):p.Rig.Kind=="hose"?turn*TwoBone.Between(Z,new Vector3(Sign(p.Side)*.30f,-.62f,.72f)):p.Type=="rp_mirror"?turn*Rot(Y,MathF.PI)*Upright:turn*Upright);
    }
    // (stopped half way open, or with its cap off: shut from there, not shut at once)
    const float Mends=.30f;
    void Broken(Prop p)=>p.Broke=(clock,p.Open,p.Action,p.CapUp,p.CapTurn,p.CapHeld);
    void Sample(Prop p)
    {
        float since=(float)(clock-p.Broke.At);
        if(since is <0 or >=Mends||p.Busy){SampleAs(p);return;}
        var (open,action,up,round,held)=(p.Open,p.Action,p.CapUp,p.CapTurn,p.CapHeld);
        float s=Smooth(since/Mends);var b=p.Broke;
        (p.Open,p.Action,p.CapUp,p.CapTurn,p.CapHeld)=(b.Open+(open-b.Open)*s,b.Action+(action-b.Action)*s,b.CapUp+(up-b.CapUp)*s,b.CapTurn+(round-b.CapTurn)*s,held||b.Held);
        SampleAs(p);
        (p.Open,p.Action,p.CapUp,p.CapTurn,p.CapHeld)=(open,action,up,round,held);
    }
    void SampleAs(Prop p)
    {
        p.Rig.Sample(p.Parts.AsSpan(0,16),(float)clock,p.Fill,p.Open,p.Action);
        // Stow detached caps after the lift to avoid a floating cap beside the face.
        int cap=p.Rig.Kind switch { "drink" when p.Rig.Cap.Length>0=>14,"shaker" or "lipstick"=>3,_=>-1 };
        if(cap>=0 && p.Open>.55f)
        {
            var b=p.Parts[cap]; float shrink=1-.9999f*Ease((p.Open-.55f)/.35f);
            var pivot=new Vector3(p.Rig.Cap);
            p.Parts[cap]=Part.Map(pivot,b.Apply(pivot),b.Turn,new(shrink));
        }
        // (in a hand: with that)
        if(p.CapHeld&&p.Rig.Cap.Length>0)
        {
            var pivot=new Vector3(p.Rig.Cap);
            p.Parts[14]=Part.Map(pivot,pivot+Z*p.CapUp,Rot(Z,p.CapTurn),new(1-.9999f*Ease(p.Open)));
        }
        SampleMore(p);
        if(p.Rig.Kind=="smoke" && !p.Lit && p.Rig.Burns.Length==0)
        {
            var tip=new Vector3(p.Rig.Tip);
            p.Parts[2]=Part.Map(tip,tip-Z*.004f,Quaternion.Identity,new(.0001f));
        }
    }
    public void Remove(long id)
    {
        if(!items.TryGetValue(id,out var p))return;
        foreach(var j in jobs.Where(j=>j.P==p||j.T==p).ToArray())End(j,"removed");
        foreach(var q in items.Values){if(q.Pack==p)q.Pack=null;if(q.On==p){if(q.Side==null&&!q.Mouth){q.PutAt=q.Grip.At;}q.On=null;}}
        tails.RemoveAll(t=>t.Effect.Key.Item==id);items.Remove(id);
    }
    public void Untrack(long actor,bool keepPlaced=false)
    {
        foreach(var j in jobs.Where(j=>j.P.Owner==actor||j.T?.Owner==actor||j.R.Interviewee==actor).ToArray())End(j,"actor left");
        foreach(var p in items.Values.Where(p=>p.Owner==actor&&(!keepPlaced||!p.Placed)).ToArray())Remove(p.Id);
        actors.Remove(actor);
    }
    public void Clear()
    {
        foreach(var j in jobs.ToArray())End(j,"scene cleared");
        items.Clear();actors.Clear();effects.Clear();faces.Clear();tails.Clear();assists.Clear();takings.Clear();fires.Clear();running.Clear();caps.Clear();throats.Clear();
    }
}
