#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Ape.Posing;
using static SlappyProps.PropTurns;
using static SlappyProps.SceneMath;

namespace SlappyProps;

// What two of them do with one thing: held out and taken out of the hand, a light for somebody else's, a glass held out to be poured into.
// And a flame that lights whatever it's held to, whoever holds it.
public sealed partial class PropScene
{
    sealed class Sharing
    {
        internal long With;                                 // (the other one)
        internal Hand? By;                                  // (their hand, on its way to it - since when)
        internal double Since,Leaves=double.NaN;
        internal bool Known,Took;
        internal Vector3 At;internal Quaternion Turn;       // (where it's held out, a little behind the two of them)
        internal float On;internal double Lit=double.NaN;   // (a flame at it: for how long; since when it burns)
    }
    internal const float OfferThere=.80f, OfferBack=.75f, OfferFor=60, TakesFor=.64f, HasAt=.80f;     // (s: held out; back; no longer than that; a hand to it; it's that hand's)
    internal const string OutOfReach="out of reach";
    internal const float ShareFar=2.6f;                                // (m, between the two: further, and there's nothing to be held out to)

    static float ArmOf(ActorPose a)=>a.Reach/1.14f;
    static Vector3 Mid(ActorPose a)=>(a.LeftShoulder+a.RightShoulder)/2;
    static Vector3 AheadOf(ActorPose a)=>Unit(Flat(Vector3.Transform(Z,a.Chest==default?a.Lips.Turn:a.Chest)),Z);
    static Vector3 Seen(Prop p,Vector3 socket)=>p.Seen is {} s?EffectCues.Socket(p.Rig,s.At,s.Turn,p.Size,socket):p.World(socket);

    // ---- who's in it with whom
    readonly Dictionary<(long,Hand),Taking> takings=new();
    /// <summary>An empty hand on its way to what someone else holds out, or on it. Open: how far its fingers are from closing.</summary>
    internal readonly record struct Taking(long Item,long From,float Open);
    internal Taking? TakingOf(long actor,Hand hand)=>takings.TryGetValue((actor,hand),out var t)?t:null;
    /// <summary>Everybody something's being done with who may have nothing themselves: to be tracked like the rest.</summary>
    internal IEnumerable<long> Others(){foreach(var j in jobs)if(j.Shares!=null)yield return j.Shares.With;}
    /// <summary>Held out: to whom, and whose hand's on its way to it.</summary>
    internal (long To,Hand? By)? OutFor(long item){foreach(var j in jobs)if(j.P.Id==item&&j.R.Action==Use.HandOver&&double.IsNaN(j.Shares.Leaves))return (j.Shares.With,j.Shares.By);return null;}
    internal long WithWhom(long item){foreach(var j in jobs)if(j.P.Id==item&&j.Shares!=null)return j.Shares.With;return 0;}
    /// <summary>What can go from one hand to another's.</summary>
    internal static bool Hands(Prop p)=>p.Pack==null&&!p.Placed&&!p.Brought&&p.Rig.Kind is not("hose" or "hookah" or "pistol" or "purse" or "book" or "fluid" or "flash" or "vapor" or "stream");
    /// <summary>...and one out of it, not all of it.</summary>
    internal static bool GivesOne(Prop p)=>p.Rig.Kind=="pack"||p.Rig.Kind is "box" or "crate" or "matchbox"&&p.Count>0;

    Hand HandTo(long who,Hand theirs)
    {
        // (the one across from the hand that has it, if that's free)
        if(Held(who,theirs)==null&&HandTaken?.Invoke(who,theirs)!=true)return theirs;
        var other=Other(theirs);return Held(who,other)==null&&HandTaken?.Invoke(who,other)!=true?other:theirs;
    }

    // Between the two of them, at the height of the ribs: each arm bent as much as the other, however long they are.
    static Vector3 Between(ActorPose a,Vector3 from,ActorPose b,Vector3 to,float low)
    {
        float ra=ArmOf(a),rb=ArmOf(b);
        var at=Vector3.Lerp(from,to,ra/(ra+rb))-Y*(low*MathF.Min(ra,rb));
        return ArmPlacer.Within(from,at,1.02f*ra);
    }
    static Pose OutTo(Prop p,ActorPose a,ActorPose b,Hand mine,Hand theirs)
    {
        var at=Between(a,a.Shoulder(mine),b,b.Shoulder(theirs),p.Rig.Kind=="crate"?.82f:.44f);
        var facing=Facing(Unit(Flat(Mid(b)-Mid(a)),AheadOf(a)));float s=Sign(mine);
        Quaternion turn=p.Rig.Kind switch
        {
            // (across between them, its end up: room for a finger and a thumb on either end)
            "smoke" or "sweet" or "match" or "spoon" or "sparkler"=>facing*TwoBone.Between(Z,OutWay with {X=OutWay.X*s}),
            "cutter"=>facing*TwoBone.Between(Z,new(-.80f*s,.62f,-.60f)),
            "food"=>facing*FoodShown(p.Type,s),
            // (by its handle: that runs from the one to the other)
            "crate"=>facing*Rot(Y,MathF.PI/2)*Upright,
            _=>facing*Upright,
        };
        return new(at,Quaternion.Normalize(turn));
    }
    static readonly Vector3 OutPalm=new(-.68f,.03f,-.73f);              // (that hand's palm, x to its own side)
    // (bent over to it, both of them: so much further than an arm)
    const float Bent=1.15f;
    static bool GetsTo(Prop p,ActorPose a,ActorPose b,Hand theirs)
    {
        Vector3 from=a.Shoulder(p.Side.Value),to=b.Shoulder(theirs);float ra=ArmOf(a),rb=ArmOf(b);
        var at=Vector3.Lerp(from,to,ra/(ra+rb))-Y*(.44f*MathF.Min(ra,rb));
        // (down to somebody small: that goes further)
        return Vector3.Distance(at,from)<Bent*(ra>1.2f*rb?1.25f:1)*ra&&Vector3.Distance(at,to)<Bent*(rb>1.2f*ra?1.25f:1)*rb;
    }
    internal static Vector3 OutWay=new(-.38f,.90f,-.30f);

    /// <summary>Held out to somebody, till they've taken it or it's called off.</summary>
    public bool HoldOut(long actor,long id,long to,bool sure=false)
    {
        Reason="";
        if(!items.TryGetValue(id,out var p)||p.Owner!=actor||p.Side==null||p.Busy||!Hands(p))return Reject("That can't be handed over");
        if(actor==to||!actors.TryGetValue(actor,out var a)||!actors.TryGetValue(to,out var b))return Reject("Nobody there");
        if(jobs.Any(j=>j.P.Owner==actor))return Reject("Finish the current gesture first");
        if(!Allowed(actor,to,id,Access.Receive))return Reject("They don't take things");
        if(Flat(Mid(b)-Mid(a)).Length()>(sure?2:1)*ShareFar)return Reject("Too far away. Step closer.");
        if(!sure&&!GetsTo(p,a,b,HandTo(to,p.Side.Value)))return Reject("Too far away. Step closer.");
        p.Busy=true;
        jobs.Add(new Job{P=p,R=new(actor,id,Use.HandOver,Interviewee:to),Serial=++serial,Start=clock,Initial=p.Fill,Hold=float.PositiveInfinity,Shares=new(){With=to}});
        return true;
    }
    /// <summary>Their hand to it. False: it isn't held out to them.</summary>
    internal bool TakeHold(long id,long who,Hand hand)
    {
        foreach(var j in jobs)if(j.P.Id==id&&j.R.Action==Use.HandOver&&j.Shares.With==who&&double.IsNaN(j.Shares.Leaves))
        {
            if(j.Shares.By==hand)return true;
            if(Held(who,hand)!=null)return Reject("That hand is full");
            (j.Shares.By,j.Shares.Since)=(hand,clock);return true;
        }
        return Reject("It isn't held out any more");
    }
    /// <summary>Not after all: nobody's hand on its way to it.</summary>
    internal void LetBe(long id){foreach(var j in jobs)if(j.P.Id==id&&j.Shares!=null)j.Shares.By=null;}
    /// <summary>How long that hand's been on its way; whether both have it.</summary>
    internal float TakenFor(long id){foreach(var j in jobs)if(j.P.Id==id&&j.Shares is {By:not null} s)return (float)(clock-s.Since);return -1;}
    /// <summary>In another one's hand from now on, as it is: the very same thing.</summary>
    internal bool PassOn(long id,long to,Hand hand)
    {
        if(!items.TryGetValue(id,out var p)||!actors.ContainsKey(to)||Held(to,hand) is {} had&&had!=p)return false;
        foreach(var j in jobs.Where(j=>j.P==p||j.T==p).ToArray())End(j,"complete");
        p.Owner=to;p.Side=hand;p.Mouth=false;p.Held=null;p.Pack=null;p.Up=null;p.Raised=0;p.Guest=0;p.AsGripped=null;p.GoesBack=p.Making=p.Kept=p.Busy=false;if(p.Rig.Kind!="hose")p.On=null;
        Rest(p);return true;
    }
    /// <summary>Whatever somebody else is doing with it, or holds out to them: no more of that.</summary>
    internal bool NotNow(long id)
    {
        bool any=false;
        foreach(var j in jobs.ToArray())
        {
            if(j.P.Id==id&&j.R.Action is Use.HandOver or Use.Feed){if(j.Feeds!=null)(j.Feeds.On,j.Feeds.Refused)=(false,true);if(double.IsNaN(j.Shares.Leaves))j.Shares.Leaves=clock;any=true;}
            else if(j.T?.Id==id&&j.P.Owner!=j.T.Owner&&j.R.Action is Use.Pour or Use.LightFor){Stop(j.P.Owner,j.P.Id);any=true;}
        }
        return any;
    }
    // (stopped by whoever has it: back with it. After it's lit, or run: as it goes)
    bool StopShared(Job j)
    {
        if(j.Shares==null)return false;
        // (a mouthful they're at: that's still had)
        if(j.Feeds is {On:true} f){(f.Enough,j.Held)=(true,false);return true;}
        if(j.Feeds!=null)j.Feeds.Refused=true;             // (called off, not left without an answer)
        if(double.IsNaN(j.Shares.Leaves))j.Shares.Leaves=clock;
        if(j.R.Action==Use.LightFor)j.Shares.Took=true;    // (called off, not missed)
        return true;
    }

    string RunHandOver(Job j,ActorPose a,float age)
    {
        var p=j.P;var s=j.Shares;float dt=j.Was>0?Math.Clamp((float)(clock-j.Was),0,.1f):0;j.Was=clock;
        bool there=actors.TryGetValue(s.With,out var b);
        // (gone off, or nobody's come for it)
        if(double.IsNaN(s.Leaves)&&(!there||Flat(Mid(b)-Mid(a)).Length()>ShareFar*1.3f||s.By==null&&age>OfferFor))s.Leaves=clock;
        // (one's been taken out of it: a moment for another, and away with it)
        bool out_=false;foreach(var q in jobs)out_|=q.T==p&&q.R.Action==Use.TakeFrom;
        if(out_)(s.Took,s.On)=(true,0);else if(s.Took&&(s.On+=dt)>1.6f&&double.IsNaN(s.Leaves)&&s.By==null)s.Leaves=clock;
        float away=double.IsNaN(s.Leaves)?0:(float)(clock-s.Leaves),near=Smooth(age/OfferThere)*(1-Smooth(away/OfferBack));
        if(there)
        {
            var to=OutTo(p,a,b,p.Side.Value,s.By??HandTo(s.With,p.Side.Value));
            float k=s.Known?1-MathF.Exp(-dt*(s.By==null?5:2.5f)):1;s.Known=true;
            s.At=Vector3.Lerp(s.At,to.At,k);s.Turn=k>=1?to.Turn:Quaternion.Normalize(Quaternion.Slerp(s.Turn,to.Turn,k));
        }
        p.Out=near>.02f?1:0;Bring(p,new(s.At,s.Turn),p.Rig.Kind switch{"smoke"=>FrontOf(a,p.Side).Way(OutPalm),"gift" or "box" or "ashtray"=>FrontOf(a,p.Side).Way(new(-.40f,0,.92f)),_=>(Vector3?)null},near,false);
        // (a pack: open, for one of them to be taken)
        if(p.Rig.Kind=="pack")p.Open=Ease((age-.55f)/.20f)*(1-Ease(away/.20f));
        if(there&&near>.4f)Leans(j.R.Actor,p.Side.Value,s.At,a,.09f);
        if(there&&s.By is {} hand&&double.IsNaN(s.Leaves))
        {
            // the other hand to it; then these fingers open as those close
            float t=(float)(clock-s.Since);
            takings[(s.With,hand)]=new(p.Id,p.Owner,1-Ease((t-TakesFor+.18f)/.24f));
            p.HoldOpen=Ease((t-TakesFor+.02f)/.20f);
            Leans(s.With,hand,p.Grip.At,b,.09f);
            Watches(s.With,Use.HandOver,p.Grip.At,.8f*Ease(t/.25f));
        }
        // (at them, not at it; at the hand, once that's coming)
        if(there)Watches(p.Owner,Use.HandOver,Vector3.Lerp(b.Lips.At+Y*.06f,p.Grip.At,s.By==null?1-.9f*Ease((age-.2f)/.7f):Ease((float)(clock-s.Since)/.4f)),.85f*Ease(age/.35f)*(1-Ease(away/.5f)));
        return away>=OfferBack?"complete":null;
    }
    // (further than their arm goes: down and over to it with them, if they can be)
    void Leans(long who,Hand side,Vector3 at,ActorPose a,float short_=.03f)
    {
        // (told where that wrist's to be: a hand's length short of it)
        var off=at-a.Shoulder(side);float arm=ArmOf(a);if(off.Length()>.78f*arm)reaches.Add(new(who,side,at-Unit(off,Z)*(short_*arm)));
    }

    // ---- a light for somebody else's: in their lips, or taken there out of their hand; lying in an ashtray
    /// <summary>What a flame lights.</summary>
    internal static bool Catches(Prop p)=>!p.Lit&&p.Pack==null&&!p.Spent&&p.Rig.Kind switch{"smoke"=>p.Fly==null&&(p.Fill>.03f||p.Rig.Burns.Length==0),"match"=>p.Fill>.9f,"sparkler"=>p.Fill>Sparks.Whole,"hookah" or "firework"=>true,_=>false};
    /// <summary>...and where: its burning end; a hookah's coals.</summary>
    internal static Vector3 CatchAt(Prop p)=>Sparks.Fused(p)?new Vector3(p.Rig.Coals)+Z*.004f:TipOf(p);
    static bool HasFlame(Prop p)=>p.Rig.Kind=="lighter"||p.Rig.Kind=="match"&&p.Lit&&p.Fill>.18f;

    public bool LightFor(long actor,long id,long target,long whose=0,bool sure=false)
    {
        Reason="";Prop t=null;
        if(!items.TryGetValue(id,out var p)||p.Owner!=actor||p.Side==null||!HasFlame(p)||p.Pack!=null)return Reject("Hold a lighter");
        if(target!=0&&items.TryGetValue(target,out t))
        {
            if(t.Owner==actor)return Reject("That one's your own");
            if(t.Rig.Kind!="smoke"||!Catches(t))return Reject("That one's burning already");
            if(t.Rig.Burns.Length==3&&!t.Cut)return Reject("Its end isn't cut off yet");
            if(t.Busy)return Reject("They're busy with it");
            whose=t.Owner;
        }
        // (somebody's who's not a pair of whoever looks on: a flame held to their lips all the same)
        else if(!sure||whose==0)return Reject("Nothing to light");
        if(whose==actor||!actors.TryGetValue(actor,out var a)||!actors.TryGetValue(whose,out var b))return Reject("Nobody there");
        if(!sure&&!Allowed(actor,whose,t.Id,Access.Light))return Reject("They light their own");
        if(Flat(Mid(b)-Mid(a)).Length()>(sure?2:1)*ShareFar)return Reject("Too far away. Step closer.");
        // (as near as it gets, them bent over to it)
        if(!sure&&Vector3.Distance(LightSpot(t,b),a.Shoulder(p.Side.Value))>1.52f*ArmOf(a))return Reject("Too far away. Step closer.");
        var open=BurningJob(id);
        if(p.Busy&&open==null||jobs.Any(j=>j.P.Owner==actor&&j!=open))return Reject("Finish the current gesture first");
        // (somebody who's drinking, say: when they've had that)
        if(t is {Placed:false}&&jobs.Any(j=>j.P.Owner==whose))return Reject("They're busy");
        var job=new Job{P=p,T=t,R=new(actor,id,Use.LightFor,t?.Id??0,Interviewee:whose),Serial=++serial,Start=clock,Initial=p.Fill,Hold=float.PositiveInfinity,Shares=new(){With=whose}};
        p.Busy=true;if(t!=null)t.Busy=true;
        if(open!=null){jobs.Remove(open);job.Burning=open.Start;job.Heard=open.Heard&1;Ended?.Invoke(open.R,"complete");}
        jobs.Add(job);return true;
    }
    /// <summary>Where the flame's to be, near enough: before their lips; where it lies.</summary>
    static Vector3 LightSpot(Prop t,ActorPose b)=>t is {Placed:true}?t.World(TipOf(t)):b.Lips.At+Unit(Flat(b.Lips.Axis(Z)),Z)*(t==null?.085f:TipOf(t).Z*t.Size)-Y*.02f;
    string RunLightFor(Job j,ActorPose a,float age)
    {
        var p=j.P;var t=j.T;var s=j.Shares;float dt=j.Was>0?Math.Clamp((float)(clock-j.Was),0,.1f):0;j.Was=clock;
        if(!actors.TryGetValue(s.With,out var b)||t!=null&&!items.ContainsKey(t.Id))return "gone";
        bool lies=t is {Placed:true},hand=t is {Side:not null},match=p.Rig.Kind=="match";
        // theirs to their lips first, if it's in their hand
        float bring=hand?(t.ByHand?SmokeThere:.62f):0,come=MathF.Max(.85f,bring+.20f);
        float lit=double.IsNaN(s.Lit)?-1:(float)(clock-s.Lit);
        // (burning, held to it a little longer; can't be got to, called off, burnt out: away)
        if(double.IsNaN(s.Leaves)&&(lit>.55f||lit<0&&age>come+3.2f||match&&!p.Lit||Flat(Mid(b)-Mid(a)).Length()>ShareFar*1.3f))s.Leaves=clock;
        float away=double.IsNaN(s.Leaves)?0:(float)(clock-s.Leaves);bool leaves=!double.IsNaN(s.Leaves);
        float near=Smooth((age-(come-.80f))/.80f)*(1-Smooth((away-.10f)/.80f));
        var bAhead=Unit(Flat(b.Lips.Axis(Z)),Z);
        // ---- theirs
        float draws=lit<0?0:Ease(lit/.16f)*(1-Ease((lit-.85f)/.2f)),last=lit<0?(leaves?away:-1):lit-1.35f;
        Vector3 end;
        if(t==null)end=b.Lips.At+bAhead*.085f-Y*.010f;
        else if(lies)end=t.World(TipOf(t));
        else
        {
            float v=age-bring;
            if(hand)
            {
                bool stays=last<0;
                t.Lipped=t.ByHand;t.AtLips=t.ByHand&&stays;var held=t.Grip;
                if(v<0){if(!t.ByHand)Move(t,DragPose(t,b.Lips,b.Lips.Axis(Z)),Ease(age/bring),false);}
                else{var at=LipsPose(t);t.Mouth=stays;t.Grip=stays?at:t.ByHand?held:Pose.Blend(at,held,Ease(last/.55f));}
            }
            t.Action=draws;
            var lips=LipsPose(t);end=EffectCues.Socket(t.Rig,lips.At,lips.Turn,t.Size,TipOf(t));
            if(t.Seen is {} seen&&v>=.1f&&last<0)end=EffectCues.Socket(t.Rig,seen.At,seen.Turn,t.Size,TipOf(t));
            // (the lips round it, a drag on it as it catches, that breathed out)
            float breath=lit<0?0:Ease((lit-1.45f)/.18f)*(1-Ease((lit-2.05f)/.4f)),mouth=hand?Ease((v+.35f)/.3f)*(1-Ease(last/.2f)):1;
            faces.Add(new(t.Owner,Use.LightFor,.06f*mouth+.26f*breath,.72f*mouth*(1-breath)+.55f*breath,0,draws,breath,.30f*draws+.20f*breath,0,
                Math.Max(mouth*(hand?1:1-Ease((lit-1.9f)/.35f)*(1-HangShow)),breath),-.10f*near+.30f*breath,Round:hand?Parted(t,-v,last)*(1-breath):LipsRound(t)*(1-breath)));
            Hear(j,2,lit-1.40f,"breath",b.Lips.At);
        }
        // ---- the flame: under that end of it, from their own side
        float own=Sign(p.Side);var from=a.Shoulder(p.Side.Value);var facing=Facing(Unit(Flat(end-Mid(a)),AheadOf(a)));
        var fire=end-Y*(.0165f*p.Size)-Unit(Flat(b.Lips.Axis(Z)),Z)*(lies?0:.002f*p.Size);
        Pose goal;Vector3? way=null;
        if(match)goal=AtSocket(p,TipOf(p),fire+Y*(.006f*p.Size),facing*TwoBone.Between(Z,LightWay with {X=LightWay.X*own}));
        else if(Jets(p))goal=Aimed(p,end,Vector3.Transform(Vector3.Normalize(new Vector3(own*-.30f,.86f,.30f)),facing),.034f);
        else goal=AtSocket(p,new Vector3(p.Rig.Tip),fire,facing*TwoBone.Between(Z,LightWay with {X=LightWay.X*own}));
        bool burning=!double.IsNaN(j.Burning);float since=burning?(float)(clock-j.Burning):0;
        if(match){if(p.Lit&&p.Flame<.05f)p.Flame=.05f;}
        else
        {
            float strikes=come-.12f;
            p.Open=(burning?Ease((since-.12f)/.10f):Ease((age-strikes+.26f)/.10f))*(1-Ease((away-.20f)/.09f));
            p.Action=(burning?Ease((since-.34f)/.07f):Ease((age-strikes)/.07f))*(1-Ease((away-.12f)/.12f));
            p.Flame=(burning?Ease((since-.40f)/.09f):Ease((age-strikes-.06f)/.09f))*(1-Ease((away-.06f)/.06f));
            Hear(j,0,burning?since-.33f:age-strikes,Jets(p)?"torch":"strike",p.Grip.At);if(!Jets(p))Hear(j,1,away-.23f,"close",p.Grip.At);
        }
        // (put right by where the two of them are drawn: neither stands quite still)
        if(p.Seen is {} at_&&near>.9f&&!leaves)
        {
            var tip=EffectCues.Socket(p.Rig,at_.At,at_.Turn,p.Size,TipOf(p));var to=Jets(p)?end-Vector3.Normalize(goal.Axis(new Vector3(p.Rig.Jet)))*(.034f*p.Size):fire;
            s.At+=(to-tip)*(1-MathF.Exp(-dt*7));if(s.At.Length()>.07f*p.Size)s.At=Unit(s.At,Y)*(.07f*p.Size);
            bool on=Vector3.Distance(tip,to)<.026f*p.Size&&p.Flame>.5f&&(t==null||lies||age>bring+.12f);
            s.On=on?s.On+dt:MathF.Max(0,s.On-dt);
        }
        // (nobody sees it: as it's meant)
        else if((p.Seen==null||t!=null&&t.Seen==null)&&age>come+.30f&&!leaves)s.On+=dt;
        Bring(p,goal with {At=goal.At+s.At*near},way,near,false);
        Leans(p.Owner,p.Side.Value,goal.At,a);
        if(s.On>=.50f&&double.IsNaN(s.Lit)&&!leaves){s.Lit=clock;if(t!=null)Light(t,true);}
        // their free hand round it, against the wind
        var spare=t?.Side is {} its?Other(its):HandTo(s.With,Hand.Left);
        if(t!=null&&!lies&&!Jets(p)&&near>.35f&&!leaves&&Held(s.With,spare)==null&&HandTaken?.Invoke(s.With,spare)!=true)
        {
            float q=Sign(spare);var face=Facing(bAhead);
            assists[(s.With,spare)]=new(fire+Y*(.004f*p.Size),Vector3.Transform(Vector3.Normalize(new Vector3(q*-.48f,-.15f,-.86f)),face),Vector3.Transform(Vector3.Normalize(new Vector3(q*.52f,.74f,-.42f)),face));
        }
        Watches(p.Owner,Use.LightFor,end,.85f*Ease(age/.4f)*(1-Ease((away-.3f)/.5f)));
        return away>=(lit<0?1.0f:1.75f)&&(lit<0||lit>2.45f)?lit<0&&!s.Took?OutOfReach:"complete":null;
    }
    internal static Vector3 LightWay=new(.30f,.93f,-.20f);

    // ---- a glass held out to somebody else's bottle
    internal static float PotRound=88*MathF.PI/180;        // (a pot's spout, off straight ahead: where a wrist with its handle has it easiest)
    /// <summary>...as it's held then: on their side, at the height of the ribs of the lower of the two, no further out than an arm has it easy.</summary>
    static Pose HeldOutTo(ActorPose a,Prop t,ActorPose g)
    {
        var f=FrontOf(a,t.Side);var turn=HandleTo(t,Quaternion.Normalize(Facing(AheadOf(a))*Upright),f.Way(GlassSide));float ra=ArmOf(a),rg=ArmOf(g);   // (upright, however far they lean over with it)
        Vector3 from=a.Shoulder(t.Side.Value),to=Mid(g);
        var level=Flat(to-from);var ahead=Unit(level,AheadOf(a));
        // (no further round than an arm goes: they've turned their back on it)
        float turned=MathF.Atan2(Vector3.Dot(Vector3.Cross(AheadOf(a),ahead),Y),Vector3.Dot(AheadOf(a),ahead)),most=1.25f;
        if(MathF.Abs(turned)>most)ahead=Vector3.Transform(AheadOf(a),Rot(Y,MathF.CopySign(most,turned)));
        float out_=Math.Clamp(level.Length()*ra/(ra+rg)*.92f,.42f*ra,.80f*ra);
        // (as they've it easy; for somebody much smaller lower, for somebody much taller held up to them)
        float rim=Math.Clamp(Math.Clamp(from.Y-.40f*ra,to.Y-.85f*rg,to.Y-.10f*rg),from.Y-1.05f*ra,from.Y+.30f*ra);
        var at=from+ahead*out_;at.Y=MathF.Max(rim-(t.Rig.Rim[2]-t.Rig.Anchor.Z)*t.Size,from.Y-1.15f*ra);
        return new(ArmPlacer.Within(from,at,1.10f*ra),turn);
    }
    Pose GlassUp(ActorPose a,Prop t)=>t.Guest!=0&&actors.TryGetValue(t.Guest,out var g)?HeldOutTo(a,t,g):HeldUp(a,t);
    /// <summary>(before it's held out) where a bottle's hand would be over it then.</summary>
    internal Vector3? PourReachOut(long item,long target)
    {
        if(!items.TryGetValue(item,out var p)||p.Side is not {} side||!items.TryGetValue(target,out var t)||t.Side==null||!actors.TryGetValue(p.Owner,out var a)||!actors.TryGetValue(t.Owner,out var b))return null;
        var was=t.Grip;t.Grip=HeldOutTo(b,t,a);var at=PourHand(p,t,a,side);t.Grip=was;return at;
    }
    /// <summary>(before it's held out) where this one's hand has to get to with it, for the other's to get there as well.</summary>
    internal Vector3? MeetSpot(long actor,long item,long to)
    {
        if(!items.TryGetValue(item,out var p)||p.Side is not {} side||!actors.TryGetValue(actor,out var a)||!actors.TryGetValue(to,out var b))return null;
        Vector3 from=a.Shoulder(side),there=b.Shoulder(HandTo(to,side));float ra=ArmOf(a),rb=ArmOf(b);
        var off=from-there;float far=off.Length();var at=there+Unit(off,-AheadOf(b))*MathF.Min(far*rb/(ra+rb),.78f*rb)-Y*(.44f*MathF.Min(ra,rb));
        // (that hand's wrist, a little short of it)
        return at+Unit(from-at,Y)*(.12f*ra);
    }
    /// <summary>(before a light's given) where that wrist's to be.</summary>
    internal Vector3? LightReach(long item,long target)
    {
        if(!items.TryGetValue(item,out var p)||p.Side is not {} side||!items.TryGetValue(target,out var t)||!actors.TryGetValue(p.Owner,out var a)||!actors.TryGetValue(t.Owner,out var b))return null;
        var spot=LightSpot(t,b);return spot+Unit(a.Shoulder(side)-spot,Y)*(.17f*ArmOf(a));
    }
    /// <summary>Somebody's hands and chest: where they are.</summary>
    internal Vector3[] BodyOf(long who)=>actors.TryGetValue(who,out var a)?new[]{Mid(a)-Y*(.45f*ArmOf(a)),a.LeftGrip,a.RightGrip}:null;

    // ---- a flame held to something that burns: it does, whoever holds which of the two
    /// <summary>What the host has a say in: only that catches here, the rest is told.</summary>
    internal Func<Prop,bool> Mine {get;set;}
    /// <summary>What's caught fire, and off what. Notification only, in Tick.</summary>
    internal event Action<Prop,Prop> Caught;
    internal readonly record struct Fire(long From,Vector3 At,Vector3 Way,float Long,float Wide,float Needs);
    readonly List<Fire> fires=new();
    internal IReadOnlyList<Fire> Fires=>fires;
    const float FlameTakes=.32f,EmberTakes=1.15f;                       // (s: in a flame; on another's glowing end)
    /// <summary>A flame as big as it's drawn, and a little more: nobody holds it to a millimetre.</summary>
    static Fire? FireOf(Prop p)
    {
        if(p.Pack!=null||p.Spent)return null;float s=p.Size;
        if(p.Rig.Kind=="lighter"&&p.Flame>.5f)return Jets(p)?new(p.Id,Seen(p,new Vector3(p.Rig.Tip)),Vector3.Normalize(Vector3.Transform(new Vector3(p.Rig.Jet),(p.Seen??p.Grip).Turn)),.085f*s,.026f*s,FlameTakes):new(p.Id,Seen(p,TipOf(p)),Y,.052f*s,.024f*s,FlameTakes);
        if(p.Rig.Kind=="match"&&p.Lit&&p.Fill>.05f)return new(p.Id,Seen(p,TipOf(p)),Y,.044f*s,.024f*s,FlameTakes);
        if(p.Rig.Kind=="sparkler"&&p.Lit)return new(p.Id,Seen(p,TipOf(p))-Y*(.015f*s),Y,.040f*s,.030f*s,FlameTakes);
        if(p.Rig.Kind=="smoke"&&p.Lit)return new(p.Id,Seen(p,TipOf(p)),Y,.020f*s,.020f*s,EmberTakes);
        return null;
    }
    void Touches(float dt)
    {
        fires.Clear();if(Mine==null)return;
        foreach(var p in items.Values)if(FireOf(p) is {} f)fires.Add(f);
        foreach(var t in items.Values)
        {
            if(fires.Count==0||t.Busy||!Catches(t)||!Mine(t)){t.Warm=0;continue;}
            var at=Seen(t,CatchAt(t));float quick=0;long by=0;
            foreach(var f in fires)
            {
                if(f.From==t.Id)continue;var off=at-f.At;float along=Vector3.Dot(off,f.Way),room=.012f*t.Size;
                if(along<-room||along>f.Long||(off-f.Way*along).Length()>f.Wide+(t.Rig.Kind=="hookah"?.020f*t.Size:0)||1/f.Needs<=quick)continue;
                (quick,by)=(1/f.Needs,f.From);
            }
            t.Warm=quick>0?t.Warm+dt*quick:MathF.Max(0,t.Warm-dt*2);
            if(t.Warm>=1&&items.TryGetValue(by,out var from)){t.Warm=0;if(t.Rig.Burns.Length==3&&!t.Cut)continue;Caught?.Invoke(t,from);}
        }
    }
    /// <summary>It's alight: drawn on, if it's at their lips; a match flares up.</summary>
    public bool CatchFire(long actor,long id,bool sure=false)
    {
        Reason="";
        if(!items.TryGetValue(id,out var p)||p.Owner!=actor||p.Busy||!Catches(p)&&!(sure&&p.Rig.Kind=="smoke"))return Reject("That doesn't burn");
        if(p.Rig.Kind!="smoke"||p.Placed||jobs.Any(j=>j.P.Owner==actor)){Light(p,true);return true;}
        p.Busy=true;jobs.Add(new Job{P=p,R=new(actor,id,Use.Catch),Serial=++serial,Start=clock,Initial=p.Fill});return true;
    }
    string RunCatch(Job j,ActorPose a,float age)
    {
        var p=j.P;Light(p,true);
        bool lips=p.Mouth&&p.Side==null;p.Action=(lips?1:.35f)*Ease(age/.16f)*(1-Ease((age-.80f)/.2f));
        if(!lips)return age>1.0f?"complete":null;
        float breath=Ease((age-1.25f)/.18f)*(1-Ease((age-1.95f)/.4f));
        Hear(j,0,age-1.20f,"breath",a.Lips.At);
        faces.Add(new(p.Owner,Use.Catch,.05f+.24f*breath,.70f*(1-breath)+.55f*breath,0,p.Action,breath,.35f*p.Action+.20f*breath,0,Math.Max(1-Ease((age-1.7f)/.4f)*(1-HangShow),breath),-.15f*p.Action+.30f*breath,Round:LipsRound(p)*(1-breath)));
        return age>2.45f?"complete":null;
    }
}
