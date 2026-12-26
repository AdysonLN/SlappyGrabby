#nullable disable
using System;
using System.Linq;
using System.Numerics;
using GrabbySlappy;

namespace SlappyProps;

// A puff, a drink, out of somebody else's hand: held before their lips till they say yes, brought to them then, and they have as much
// of it as whoever holds it gives. A drink's tipped for them; a smoke's drawn on for as long as it's left there.
public sealed partial class PropScene
{
    sealed class Feeding
    {
        internal double Yes=double.NaN;                     // (they've said so: since when)
        internal int Goes,Told;                             // how many they've begun; (a pair's) how many there are over there
        internal bool On,Enough,LongHeld,Refused,Missed;                // one's being had; no more after that; a long one; said no to, called off; never got there
        internal double Idle=double.NaN;                    // (nothing being had: since when)
        internal float To,ToBy,Tilt=float.NaN,Waits,Shy,ShyBy;     // how near it is; how far over; out of the way of a breath
        internal int Pick=-1;internal Picking Picks;internal double Since=double.NaN;   // ...how it's held there (as it's looked for); since when it's on its way
        internal float Late=float.NaN;                      // (away with it: how much later the hand sets off)
        internal Vector3? Wrist;                            // (that hand's wrist, by it)
        internal DrinkSips Sips;internal RpGulp Gulp;internal int Mouthfuls;
        internal double Draws=double.NaN,Drawn=double.NaN;  // (a puff: since when, till when)
        internal float Long;internal int Drags;             // ...how long the last one was
        internal bool Known;internal Pose Last;internal Vector3 Put;   // (where it was held; put right by where the two of them are drawn)
        internal float DrawnFor(double now)=>double.IsNaN(Draws)?0:(float)((double.IsNaN(Drawn)?now:Drawn)-Draws);
    }
    internal const string NoAnswer="no answer";
    internal const float FedFar=1.55f;                      // (arms, from the shoulder to those lips: leant over to them, no further)
    internal const float FeedStays=4.5f;                     // (s: ready for another, before it's taken away)
    internal const float DrawLeast=.75f,DrawUsual=1.7f,DrawMost=5f;     // (s, a puff: at least; clicked; however long it's left there)

    /// <summary>What somebody else can have out of your hand: a drink with something in it, a smoke that burns.</summary>
    internal static bool Feeds(Prop p)=>p.Pack==null&&p.Side!=null&&p.Rig.Kind switch
    {
        "drink"=>p.Rig.Spout.Length==0&&p.Fill>.001f,
        "smoke"=>p.Lit&&!BurntOut(p)&&!p.Spent&&(p.Rig.Burns.Length!=3||p.Cut),
        "vape"=>true,_=>false
    };
    /// <summary>Whom something's being given to, for them to have it there and then (0: nobody).</summary>
    internal long FedTo(long item){foreach(var j in jobs)if(j.P.Id==item&&j.Feeds!=null)return j.Shares.With;return 0;}
    /// <summary>What's being held to somebody's lips by another.</summary>
    internal Prop FedWith(long who){foreach(var j in jobs)if(j.Feeds!=null&&j.Shares.With==who&&double.IsNaN(j.Shares.Leaves))return j.P;return null;}
    /// <summary>To whom; whether they've said yes; whether one's being had now; how many so far; whether another could be begun.</summary>
    internal (long To,bool Yes,bool On,int Goes,bool Ready)? Fed(long item)
    {
        foreach(var j in jobs)if(j.P.Id==item&&j.Feeds is {} f&&double.IsNaN(j.Shares.Leaves))return (j.Shares.With,!double.IsNaN(f.Yes),f.On,f.Goes,!double.IsNaN(f.Yes)&&!f.On&&!f.Enough&&Breath(f)<=0&&Feeds(j.P));
        return null;
    }

    /// <summary>Held before somebody's lips. Hold: as long as it's held on to, once they've said yes.</summary>
    public bool Feed(long actor,long id,long to,bool hold=false,bool sure=false)
    {
        Reason="";
        if(!items.TryGetValue(id,out var p)||p.Owner!=actor||p.Side is not {} side||p.Placed)return Reject("Hold it in a hand");
        if(!sure&&!Feeds(p))return Reject(p.Rig.Kind=="smoke"?"Light it first":p.Rig.Kind=="drink"?"There's nothing in it":"Not that");
        if(actor==to||!actors.TryGetValue(actor,out var a)||!actors.TryGetValue(to,out var b))return Reject("Nobody there");
        if(p.Busy||jobs.Any(j=>j.P.Owner==actor))return Reject("Finish the current gesture first");
        if(p.Making)return Reject("Finish making it first");
        if(!sure)
        {
            if(!Allowed(actor,to,id,Access.Feed))return Reject("They don't want that");
            if(jobs.Any(j=>j.P.Owner==to||j.Feeds!=null&&j.Shares.With==to))return Reject("They're busy");
            if(InMouth(to)!=null)return Reject("They've one in their lips already");
        }
        if(Flat(Mid(b)-Mid(a)).Length()>(sure?2:1)*ShareFar)return Reject("Too far away. Step closer.");
        if(!sure)
        {
            var off=b.Lips.At-a.Shoulder(side);
            // (up to somebody that much taller, the arm nearly straight up: that's no way to tip a glass)
            if(off.Y>.75f*ArmOf(a))return Reject("Too high up. Have them sit down.");
            var seen=Towards(b,a.Lips.At);if(Vector3.Dot(Unit(Flat(seen.Lips.Axis(Z)),Z),Unit(Flat(Mid(a)-seen.Lips.At),Z))<.2f)return Reject("They're turned away from you");
            if(off.Length()>FedFar*ArmOf(a))return Reject("Too far away. Step closer.");
        }
        var job=new Job{P=p,R=new(actor,id,Use.Feed,Interviewee:to),Serial=++serial,Start=clock,Initial=p.Fill,Hold=float.PositiveInfinity,Held=hold,Shares=new(){With=to},Feeds=new()};
        job.Quick=Held(actor,Other(side))!=null||HandTaken?.Invoke(actor,Other(side))==true;
        job.Opening=Shut(p);
        p.Busy=p.Aside_=true;jobs.Add(job);return true;    // (had by its top: round it for this)
    }
    /// <summary>They've said yes. False: it isn't held to them (any more).</summary>
    internal bool TakesIt(long id,long who)
    {
        foreach(var j in jobs)if(j.P.Id==id&&j.Feeds is {} f&&j.Shares.With==who&&double.IsNaN(j.Shares.Leaves)){if(double.IsNaN(f.Yes)){f.Yes=clock;f.Told=Math.Max(f.Told,1);}return true;}
        return Reject("It isn't held out any more");
    }
    /// <summary>Another sip, another puff - for as long as it's held on to, if it is.</summary>
    internal bool Another(long id,bool hold)
    {
        foreach(var j in jobs)if(j.P.Id==id&&j.Feeds is {} f&&double.IsNaN(j.Shares.Leaves))
        {
            j.Held=hold;if(double.IsNaN(f.Yes)||f.Enough)return false;
            if(!f.On&&f.Goes>=f.Told)f.Told=f.Goes+1;
            return true;
        }
        return false;
    }
    /// <summary>(A pair's) how many they're at over there, and whether it's held on to.</summary>
    internal void FeedUpto(long id,int goes,bool hold,int pick)
    {
        foreach(var j in jobs)if(j.P.Id==id&&j.Feeds is {} f)
        {
            if(f.Pick<0&&pick>=0&&pick<FeedPicks)f.Pick=pick;
            if(goes>0&&double.IsNaN(f.Yes))f.Yes=clock;
            // (come in late: at the one they're at)
            if(goes>f.Told){f.Told=goes;if(!f.On)f.Goes=Math.Max(f.Goes,goes-1);}
            if(goes>=f.Goes)j.Held=hold;
        }
    }
    /// <summary>(for pairs) how many have been begun, and how it's held.</summary>
    internal (int Goes,int Pick)? FeedSaid(long id){foreach(var j in jobs)if(j.P.Id==id&&j.Feeds is {} f)return (double.IsNaN(f.Yes)?0:Math.Max(f.Goes,1),f.Pick);return null;}
    /// <summary>(before it's held to them) where that wrist's to be.</summary>
    internal Vector3? FeedReach(long item,long to)
    {
        if(!items.TryGetValue(item,out var p)||p.Side is not {} side||!actors.TryGetValue(p.Owner,out var a)||!actors.TryGetValue(to,out var b))return null;
        b=Towards(b,a.Lips.At);var spot=b.Lips.At+Unit(Flat(b.Lips.Axis(Z)),Z)*.09f;return spot+Unit(a.Shoulder(side)-spot,Y)*(.17f*ArmOf(a));
    }

    /// <summary>Somebody as they'll be once they look at that: the head goes over to it, not all of the way.</summary>
    static ActorPose Towards(ActorPose b,Vector3 at)
    {
        var m=b.Lips;float big=b.Reach/.524f;var neck=m.At+m.Axis(new Vector3(0,-.045f,-.085f)*big);
        Vector3 face=m.Axis(Z),way=Unit(at-m.At,face);var axis=Vector3.Cross(face,way);if(axis.LengthSquared()<1e-6f)return b;
        var by=Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis),MathF.Min(MathF.Acos(Math.Clamp(Vector3.Dot(face,way),-1,1))*.52f,34*MathF.PI/180)*.7f);
        return b with {Lips=new(neck+Vector3.Transform(m.At-neck,by),Quaternion.Normalize(by*m.Turn)),Seam=b.Seam==default?default:neck+Vector3.Transform(b.Seam-neck,by)};
    }

    // (a breath out after a puff: how much of it is still to come, s)
    static float BreathLong(float drew)=>.62f+.22f*MathF.Min(drew,4);
    static float KeptIn(float drew)=>.34f+.08f*MathF.Min(drew,4);
    float Breath(Feeding f)=>double.IsNaN(f.Drawn)?0:KeptIn(f.Long)+BreathLong(f.Long)+.15f-(float)(clock-f.Drawn);

    static void Eases(ref float x,ref float by,float to,float stiff,float dt)
    {
        float gap=x-to,push=(by+gap*stiff)*dt,left=MathF.Exp(-stiff*dt);(x,by)=(to+(gap+push)*left,(by-push*stiff)*left);
        if(MathF.Abs(x-to)<.0005f&&MathF.Abs(by)<.01f)(x,by)=(to,0);
    }

    // Which part of it goes to their lips, seen that way: a glass's rim on their side of it, the middle of a bottle's mouth, a straw's end.
    static Vector3 DrunkFrom(Prop p,Quaternion turn,Vector3 toLips)
    {
        var rig=p.Rig;var own=Vector3.Transform(toLips,Quaternion.Inverse(turn));own=Unit(own with {Z=0},Y);
        if(p.ByStraw){var end=GlassTops.StrawMouth(rig,p.Tops);return new(own.X*end.Out,own.Y*end.Out,rig.Grip[2]+end.Along);}
        return new Vector3(rig.Rim)+own*(rig.Cap.Length>0?0:rig.Wall[^1][1]);
    }
    // ---- how it's held there: which side it comes from, which way round it that hand is. Looked for once, by what's easiest for that arm
    // where the two of them stand, and out of the way of their face; a pair's hand has it as they've said.
    internal const int FeedPicks=FeedSides*FeedRounds*2;const int FeedSides=7,FeedRounds=16;
    internal static (float Side,float Round,float Up) PickOf(int pick)=>((pick/2/FeedRounds-FeedSides/2)*.36f,(pick/2%FeedRounds)*MathF.Tau/FeedRounds,(pick&1)==0?.12f:.46f);
    /// <summary>(The host says) how hard a hand has it there so, that hand's side of it told: what it costs that arm; where its wrist is then, which
    /// way its fingers and its palm. Null: nobody knows.</summary>
    internal Func<Prop,Pose,Vector3,bool,(float Cost,Vector3 Wrist,Vector3 Fingers,Vector3 Palm)?> Strain;
    internal Func<Prop,bool> FeedReady {private get;set;}

    static float Beside(Vector3 p,Vector3 a,Vector3 b){var d=b-a;return Vector3.Distance(p,a+d*Math.Clamp(Vector3.Dot(p-a,d)/MathF.Max(d.LengthSquared(),1e-6f),0,1));}
    float FeedCost(Prop p,ActorPose a,ActorPose b,int pick,float to,float tilt,bool rough)
    {
        var (goal,_,_,way)=ToTheirs(p,a,b,to,tilt,PickOf(pick),0);
        if(Strain?.Invoke(p,goal,way,rough) is not {} s)return float.NaN;
        float big=b.Reach/.524f,hand=a.Reach/.524f,cost=s.Cost;var m=b.Lips;
        // (off their face: a ball of a head behind the lips; ahead of those, not beside a cheek)
        var skull=m.At+m.Axis(new Vector3(0,.055f,-.075f)*big);var mid=s.Wrist+s.Fingers*(.045f*hand);var ends=s.Wrist+s.Fingers*(.095f*hand);
        float off=MathF.Min(Vector3.Distance(ends,skull),MathF.Min(Vector3.Distance(mid,skull),Vector3.Distance(s.Wrist,skull)))-(.085f+.018f)*big;
        cost+=2200*MathF.Max(0,.038f-off);var ahead=Unit(Flat(m.Axis(Z)),Z);
        cost+=700*MathF.Max(0,.035f-Vector3.Dot(mid-m.At,ahead));
        if(p.Rig.Kind=="smoke")
        {
            // (its burning end away from that hand, and from the face behind it)
            var tip=EffectCues.Socket(p.Rig,goal.At,goal.Turn,p.Size,TipOf(p));
            cost+=1500*MathF.Max(0,.032f-MathF.Min(Beside(tip,s.Wrist,ends),Vector3.Distance(tip,ends+s.Palm*(.02f*hand))))+300*MathF.Max(0,.14f-Vector3.Distance(tip,a.Lips.At));
        }
        return cost;
    }
    // (a hundred and more of them to look at, each an arm worked out: so many a frame, while it's still down there. First all of them roughly, one
    // moment of it; then the better ones in full; then the best few properly.)
    const int PickAFrame=16,PickBetter=26,PickBest=4,PickWaits=36;
    sealed class Picking{internal readonly float[] Costs=new float[FeedPicks],Whole=new float[FeedPicks];internal int Stage,Next,Best=-1,Waited;internal float Least=float.MaxValue;}
    int PickFeed(Feeding f,Prop p,ActorPose a,ActorPose b,bool told)
    {
        bool drink=p.Rig.Kind=="drink";var q=f.Picks??=new();
        // (a pair's: they say it, a moment later)
        if(told&&q.Waited++<PickWaits)return -1;
        // (nobody knows: as a right hand has it easiest facing them, a left one's the other way round)
        int usual=drink?p.Side==Hand.Right?24:216:p.Side==Hand.Right?198:10;
        float full=0,later=0;
        if(drink)
        {
            float least=p.Rig.Cap.Length>0?78*MathF.PI/180:0;var tip=DrinkTip.Of(p.Rig);
            full=p.ByStraw?GlassTops.StrawTilt(p.Rig):MathF.Max(least,tip.Need(p.Fill)+.12f);later=p.ByStraw?full:MathF.Max(least,tip.Need(p.Fill*.4f)+.12f);
        }
        // (at their lips; before them, and a drink with less in it: that's further over)
        float One(int pick,bool rough){var (side,_,up)=PickOf(pick);return 7*side*side+(drink?0:4*up)+(drink?.45f:.75f)*FeedCost(p,a,b,pick,1,full,rough);}
        float Rest(int pick,bool rough)=>drink?.30f*FeedCost(p,a,b,pick,0,Offered(p),rough)+.25f*FeedCost(p,a,b,pick,1,later,rough):.25f*FeedCost(p,a,b,pick,0,0,rough);
        int Least(float[] of){int at=0;for(int k=1;k<of.Length;k++)if(of[k]<of[at])at=k;return at;}
        for(int n=0;n<PickAFrame;)
        {
            if(q.Stage==0)
            {
                if(q.Next>=FeedPicks){(q.Stage,q.Next)=(1,0);Array.Fill(q.Whole,float.MaxValue);continue;}
                int pick=q.Next++;if(drink&&(pick&1)==1){q.Costs[pick]=float.MaxValue;continue;}
                n++;if(float.IsNaN(q.Costs[pick]=One(pick,true)))return usual;
            }
            else if(q.Stage==1)
            {
                if(q.Next++>=PickBetter){(q.Stage,q.Next)=(2,0);continue;}
                int pick=Least(q.Costs);n+=drink?2:1;q.Whole[pick]=q.Costs[pick]+Rest(pick,true);q.Costs[pick]=float.MaxValue;
            }
            else
            {
                if(q.Next++>=PickBest)return q.Best<0?usual:q.Best;
                int pick=Least(q.Whole);n+=PickAFrame;q.Whole[pick]=float.MaxValue;float cost=One(pick,false)+Rest(pick,false);
                if(cost<q.Least)(q.Least,q.Best)=(cost,pick);
            }
        }
        return -1;
    }
    // (offered: only leant to them)
    static float Offered(Prop p)=>p.Rig.Kind!="drink"?0:p.ByStraw?.10f:p.Rig.Cap.Length>0||p.Rig.Can?.45f:MathF.Min(.30f*DrinkTip.Of(p.Rig).Need(MathF.Max(p.Fill,.05f)),.30f);

    /// <summary>One before somebody's lips (to: 0), or at them (1).</summary>
    static (Pose At,Vector3 Socket,Vector3 Spot,Vector3 Way) ToTheirs(Prop p,ActorPose a,ActorPose b,float to,float tilt,(float Side,float Round,float Up) pick,float shy)
    {
        var m=b.Lips;var ahead=Unit(Flat(m.Axis(Z)),Z);var face=Facing(ahead);var lips=b.Seam!=default?b.Seam:m.At;
        var round=new Vector3(MathF.Cos(pick.Round),MathF.Sin(pick.Round),0);
        if(p.Rig.Kind=="drink")
        {
            var turn=Quaternion.Normalize(face*Rot(Y,pick.Side)*Rot(X,-MathF.PI/2-tilt));var toLips=Vector3.Transform(Y,turn);var way=Vector3.Transform(round,turn);
            // (one with a handle: that to the hand that has it)
            turn=HandleTo(p,turn,way);
            var from=DrunkFrom(p,turn,toLips);
            var spot=lips+ahead*(.003f+(1-to)*.10f)-Y*((1-to)*.080f);
            return (AtSocket(p,from,spot,turn),from,spot,way);
        }
        else
        {
            bool vape=p.Rig.Kind=="vape";
            var level=Quaternion.Slerp(face,m.Turn,to);
            var turn=Quaternion.Normalize(vape?level*Rot(Y,pick.Side)*Rot(X,-2.39f+pick.Up):level*Rot(Y,pick.Side)*Rot(X,-pick.Up));
            var from=vape?new Vector3(p.Rig.Mouth):MouthOf(p);
            var spot=vape?lips+ahead*.003f:lips-m.Axis(Z)*(LipsIn*p.Size)-Vector3.Transform(Z,turn)*(LipsDeep*p.Size);
            // (out of the way of a breath out)
            var aside=Vector3.Transform(X,face)*(Vector3.Dot(a.Shoulder(p.Side.Value)-m.At,Vector3.Transform(X,face))<0?-1:1);
            spot+=ahead*((1-to)*.055f+shy*.05f)-Y*((1-to)*.012f+shy*.085f)+aside*(shy*.075f);
            return (AtSocket(p,from,spot,turn),from,spot,Vector3.Transform(round,turn));
        }
    }

    string RunFeed(Job j,ActorPose a,float age)
    {
        var p=j.P;var s=j.Shares;var f=j.Feeds;float dt=j.Was>0?Math.Clamp((float)(clock-j.Was),0,.1f):0;j.Was=clock;
        bool there=actors.TryGetValue(s.With,out var b),drink=p.Rig.Kind=="drink",yes=!double.IsNaN(f.Yes);
        bool leaves=!double.IsNaN(s.Leaves);
        // (one that's held up beside the face can't be turned to somebody else so: between finger and thumb)
        int pinch=p.Rig.Kind=="smoke"&&p.Pose==1?2:0;
        // ---- which way first
        bool ready=true;
        if(double.IsNaN(f.Since)&&there)
        {
            p.Out=pinch;
            ready=FeedReady?.Invoke(p)!=false;
            if(ready&&f.Pick<0)f.Pick=PickFeed(f,p,a,Towards(b,a.Lips.At),j.R.Sure);
            p.Out=0;
        }
        if(!ready||f.Pick<0){Bring(p,p.Grip,null,0,false);return there&&!leaves?null:"stopped";}
        if(double.IsNaN(f.Since))
        {
            f.Since=clock;
            // (where that wrist is by it, for how far they've to lean: it goes along with it)
            var at=ToTheirs(p,a,Towards(b,a.Lips.At),1,Offered(p),PickOf(f.Pick),0);
            p.Out=pinch;if(Strain?.Invoke(p,at.At,at.Way,true) is {} s_)f.Wrist=Vector3.Transform(s_.Wrist-at.At.At,Quaternion.Inverse(at.At.Turn));
        }
        age=(float)(clock-f.Since);
        // ---- how it goes on: the next one, or away with it
        float breath=Breath(f);
        if(!f.On&&yes&&!leaves&&!f.Enough&&f.Goes<f.Told&&breath<=0&&age>OfferThere*.8f)
        {
            if(!Feeds(p))f.Enough=true;
            else{(f.On,f.Waits,f.Mouthfuls)=(true,0,0);f.Goes=Math.Max(f.Goes+1,f.Told);f.Draws=f.Drawn=double.NaN;f.Drags=0;f.LongHeld=false;f.Sips=drink?new DrinkSips(p.Rig,p.Capacity,p.ByStraw?GlassTops.StrawTilt(p.Rig):0):null;if(drink)f.Gulp=new(RpGulp.Pace.Sip,Strongly(p));j.Heard=0;}
        }
        if(f.On)f.Idle=double.NaN;else if(double.IsNaN(f.Idle))f.Idle=clock;
        if(!leaves&&(!there||Flat(Mid(b)-Mid(a)).Length()>ShareFar*1.3f||!yes&&age>OfferFor||!f.On&&yes&&breath<=0&&(f.Enough||!Feeds(p)||f.Goes>=f.Told&&clock-f.Idle>FeedStays))){s.Leaves=clock;leaves=true;f.On=false;}
        // (still at their lips as it's taken away: a moment later. As it was then - asked anew each frame it skipped on, half way)
        if(leaves&&float.IsNaN(f.Late))f.Late=there&&f.To>.3f?.12f:0;
        float away=leaves?(float)(clock-s.Leaves):0,near=Smooth(age/OfferThere)*(1-Smooth((away-(leaves?f.Late:0))/OfferBack));
        if(!there)
        {
            Bring(p,f.Known?f.Last:p.Grip,null,near,false);
            return away>=OfferBack?"complete":null;
        }
        Eases(ref f.To,ref f.ToBy,f.On?1:0,f.On?6.5f:7.5f,dt);
        float to=Math.Clamp(f.To,0,1);
        // ---- as it's drawn: how far off their lips it is, how far over
        float close=9,tipped=float.IsNaN(f.Tilt)?0:f.Tilt;
        bool seen=p.Seen!=null;var has=p.Seen??p.Grip;
        if(seen){tipped=MathF.Acos(Math.Clamp(Vector3.Transform(Z,has.Turn).Y,-1,1));}
        float tilt=0;
        if(drink)
        {
            // (as it gets there, as far over as what's in it has to be)
            float offered=Offered(p);
            float over=f.On&&f.Sips!=null&&f.Sips.Tilt>0?f.Sips.Tilt:offered+.10f;
            tilt=offered+(over-offered)*Ease((to-.35f)/.55f);
            f.Tilt=float.IsNaN(f.Tilt)?tilt:f.Tilt+(tilt-f.Tilt)*(1-MathF.Exp(-dt*11));
        }
        Eases(ref f.Shy,ref f.ShyBy,!drink&&!f.On&&breath>0?1:0,7,dt);
        var (goal,socket,spot,way_)=ToTheirs(p,a,b,to,f.Tilt,PickOf(f.Pick),f.Shy);
        if(seen){var at=EffectCues.Socket(p.Rig,has.At,has.Turn,p.Size,socket);close=Vector3.Distance(at,spot);
            if(near>.95f&&!leaves){f.Put+=(spot-at)*(1-MathF.Exp(-dt*6));float most=.07f*p.Size;if(f.Put.Length()>most)f.Put=Unit(f.Put,Y)*most;}}
        f.Waits=f.On&&to>.95f?f.Waits+dt:0;
        bool at_=f.On&&to>.955f&&(!seen||close<.012f*p.Size||f.Waits>1.1f);
        // (it doesn't get there: not poured out before their face)
        if(!j.R.Sure&&f.On&&f.Waits>1.05f&&seen&&close>.030f*p.Size&&f.Mouthfuls==0&&double.IsNaN(f.Draws)&&!leaves){(f.On,f.Missed)=(false,true);s.Leaves=clock;return null;}
        // ---- had
        float reach=Ease((to-.45f)/.5f),back=0;
        FaceCue cue;
        if(drink)
        {
            p.Open=p.Uncapped?1:p.Open;p.Tilt=f.Tilt;
            if(f.On)
            {
                var way=RpGulp.Of(j.Held&&f.Mouthfuls>1?RpGulp.Pace.Gulps:RpGulp.Pace.Sip,Strongly(p));
                float had=p.Fill;p.Fill=f.Sips.Step(dt,at_||f.Sips.Ending||f.Mouthfuls>0&&to>.9f?1:MathF.Min(to,.96f),seen?tipped:f.Tilt,p.Fill,j.Held&&!f.Enough,way);
                if(p.Ml<.5f)p.Fill=0;if(had>p.Fill)Drank?.Invoke(p,(had-p.Fill)*p.Capacity);
                if(f.Sips.Swallow>0)f.Mouthfuls++;
                back=f.Sips.Head;
                if(f.Sips.Done)f.On=false;
            }
            float swallow=0,after=0;
            if(f.Gulp!=null)
            {
                f.Gulp.Went(dt,f.On||f.Sips.Done?f.Sips.Swallow:0,f.Sips.Ending);
                if(!f.Gulp.Over||f.On)throats[s.With]=f.Gulp.Now;swallow=Math.Clamp(f.Gulp.Now.Rise,0,1);
                if(!f.On&&f.Goes>0){float gone=(float)(clock-(double.IsNaN(f.Idle)?clock:f.Idle));after=Ease((gone-.15f)/.25f)*(1-Ease((gone-.75f)/.3f));}
            }
            bool straw=p.ByStraw;
            back=Math.Clamp(back-(MathF.Asin(Math.Clamp(b.Lips.Axis(Z).Y,-.9f,.9f))-p.Leant),0,42*MathF.PI/180);
            cue=new(s.With,Use.Sip,(straw?.04f:.20f)*reach+(straw?0:.05f)*swallow,(straw?.85f:.52f)*reach,swallow,straw?.22f*reach:.10f*swallow,0,(straw?.22f:.42f)*reach,.55f*after,Math.Max(reach,after),back*reach/HeadBack-.10f*Ease(to/.4f)*(1-reach));
        }
        else
        {
            bool open=false;
            if(f.On)
            {
                if(double.IsNaN(f.Draws)){if(at_)f.Draws=clock;}
                float u=f.DrawnFor(clock);
                // (clicked: a usual one. Held: as long as that; let go of: that was it)
                float till=j.Held?DrawMost:!f.Enough&&!f.LongHeld?DrawUsual:DrawLeast;
                if(j.Held&&!double.IsNaN(f.Draws)&&u>.25f)f.LongHeld=true;
                if(!double.IsNaN(f.Draws)&&u>=till){f.Drawn=clock;f.Long=u;f.On=false;}
                p.Action=double.IsNaN(f.Draws)?0:Ease((u+.03f)/.16f);
                // (what's in a puff: counted as one's had of it)
                if(!double.IsNaN(f.Draws)&&u>.55f+1.8f*f.Drags){f.Drags++;p.Took=1;Dragged?.Invoke(p);}
                open=true;
            }
            if(!open){p.Action*=MathF.Exp(-dt*14);if(p.Action<.02f)p.Action=0;}
            float gone=double.IsNaN(f.Drawn)?-1:(float)(clock-f.Drawn),kept=KeptIn(f.Long),out_=BreathLong(f.Long);
            float blows=gone<0||f.On?0:Ease((gone-kept)/.16f)*(1-Ease((gone-kept-out_*.55f)/(out_*.45f))),keeps=gone<0||f.On?0:Ease(gone/.18f)*(1-Ease((gone-kept+.04f)/.12f));
            if(gone>=kept-.05f&&(j.Heard&1)==0){j.Heard|=1;heard.Add(new(s.With,"breath",b.Lips.At));}
            float lips=reach,pucker=.42f*lips*(1-blows)+.62f*blows+.10f*keeps,show=Math.Max(Math.Max(lips,blows),keeps);
            cue=new(s.With,Use.Puff,.03f*lips+.30f*blows,pucker,0,p.Action,blows,.30f*p.Action+.42f*keeps+.25f*blows,.18f*(gone>0&&!f.On?Ease((gone-kept-out_)/.3f)*(1-Ease((gone-kept-out_-.8f)/.4f)):0),Math.Max(show,gone>0&&!f.On?1-Ease((gone-kept-out_-.8f)/.4f):0),-.12f*Ease(to/.4f)*(1-lips)+.42f*blows,
                Round:p.Thick*(f.On?Ease((to-.55f)/.3f)*(1.30f-.30f*Ease((to-.88f)/.10f)):Ease((to-.45f)/.45f)*1.25f)*(1-blows));
        }
        // ---- their eyes: on it as it's held out, on whoever gives it while they have it
        var lookAt=Vector3.Lerp(p.Grip.At,a.Lips.At+Y*.06f,yes?.35f+.5f*reach:.15f);var chest=b.Chest==default?Facing(b.Lips.Axis(Z)):b.Chest;
        float looks=(yes?.55f-.20f*reach:.75f)*Ease(age/.5f)*(1-Ease(away/.4f))*(1-.6f*cue.Exhale);
        cue=cue with {Look=Vector3.Transform(lookAt-Mid(b),Quaternion.Inverse(chest)),Looks=looks,Show=Math.Max(cue.Show,MathF.Max(.001f,.6f*looks))};
        faces.Add(cue);
        Watches(p.Owner,Use.Feed,b.Lips.At+Y*.02f*(1-reach),.85f*Ease(age/.4f)*(1-Ease(away/.5f)));
        // ---- the hand that gives it
        p.Out=near>.02f?pinch:0;f.Known=true;f.Last=goal with {At=goal.At+f.Put*near};
        Bring(p,f.Last,null,near,false);p.HandWay=way_;
        // (leant over to them only as far as the arm doesn't go by itself: too near, it's all folded up)
        if(near>.25f)
        {
            var from=a.Shoulder(p.Side.Value);var wrist=f.Wrist is {} by?goal.At+Vector3.Transform(by,goal.Turn):goal.At-Unit(goal.At-from,Z)*(.12f*ArmOf(a));
            reaches.Add(new(p.Owner,p.Side.Value,wrist-Unit(wrist-from,Z)*(.03f*ArmOf(a))));
        }
        return away>=OfferBack+.12f?f.Missed?OutOfReach:yes||f.Refused?"complete":NoAnswer:null;
    }
}
