#nullable disable
using GrabbySlappy;
using System;
using System.Collections.Generic;
using System.Numerics;

namespace SlappyProps;

// Pouring as fast as it's tipped, for as long as it's held on to; and a bottle's cap, taken off by the other hand and left off till
// it's put back.
public sealed partial class PropScene
{
    // ---- a pour
    sealed class Flowing
    {
        internal float Tilt,Turns,Rate,Sent,Want=float.PositiveInfinity;internal float Off=9,Moves=9;internal Vector3 Nudge,LipWas;   // (Off: how far beside the middle of the rim it'd come down, in rims; Moves: how fast its lip goes, m/s; Nudge: put right by so much)
        internal readonly Queue<(double At,float Ml)> Falling=new();
        internal bool Ends;
        internal float Ramp,Lip=8,Most,Drains=1,Neck=float.NaN,LeftAt=-1,Over;   // (Ramp: it doesn't come all at once; Lip: what the lip's held for, a moment behind; ml a second; how much less a lent one's seen to go down; its neck's way round; when it's taken away again; how high over the rim)
    }
    internal const float Runs=30, RunsFast=62;
    const float Measure=45, FallsFor=.12f;                             // (ml: a tap's worth; ml a second; s from the lip down)
    const float MakingLooks=.60f;                                      // (how much their eyes are on a glass a drink's being made in, between one thing and the next)
    const float PourThere=.74f, PourBack=.64f, LipOver=.040f;          // (s; m from the lip down to the rim)
    // How each kind of glass lets it out - worked out once.
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PropRig,RpFlow> flows=new();
    static RpFlow FlowOf(PropRig rig)=>rig.Kind=="drink"&&rig.Inner.Length>1?flows.GetValue(rig,r=>new RpFlow(r)):null;
    static float TiltOf(Prop p,float rate,float fill)=>FlowOf(p.Rig) is {} f?Math.Clamp(f.TiltFor(MathF.Min(rate,f.Most*.92f),MathF.Max(fill,.02f)),.5f,2.55f):1.96f;
    /// <summary>What's running out of something now: how much (ml a second), in what.</summary>
    internal readonly record struct Running(long From,long To,float Rate);
    readonly List<Running> running=new();
    internal IReadOnlyList<Running> Pours=>running;

    internal static Vector3 LipOf(PropRig rig)=>rig.Spout.Length==3?new Vector3(rig.Spout[0],rig.Spout[1],rig.Spout[2]):rig.Kind=="shaker"?new Vector3(0,0,.218f):new Vector3(rig.Rim)-(rig.Cap.Length>0?default:Y*rig.Wall[^1][1]);
    internal static float LipWide(PropRig rig)=>rig.Spout.Length==3?.007f:rig.Kind=="shaker"?.011f:rig.Wall[^1][1];
    /// <summary>...and as it's held: over an edge, the lowest of that, whichever way round it is.</summary>
    internal static Vector3 LipAt(PropRig rig,Quaternion turn)
    {
        if(rig.Spout.Length==3||rig.Kind=="shaker"||rig.Cap.Length>0)return LipOf(rig);
        var down=Vector3.Transform(-Y,Quaternion.Inverse(turn));return new Vector3(rig.Rim)+Unit(new(down.X,down.Y,0),-Y)*rig.Wall[^1][1];
    }
    // (out of a neck along it; over an edge ahead and a little down)
    internal static Vector3 PourWay(Quaternion turn){var axis=Vector3.Transform(Z,turn);return Unit(Flat(axis)+Y*MathF.Min(axis.Y,-.25f),-Y);}

    // ---- both hands at it ("Drink motions"): the glass up before them, what's poured over it, short of nothing in between
    static readonly Vector3 GlassRim=new(.020f,-.195f,.285f);          // (its rim, off the middle of the shoulders, x to the hand that has it)
    static readonly Vector3 GlassSide=new(-.866f,0,-.5f);              // (which side of it that hand's on: as for what's put on it)
    // (a lent one's got from their back, by way of the hip, and put back so: off its own shoulder; how far round its neck points and how far over it
    // is, radians; which side of it the hand's on, degrees. What a wrist does there without being bent)
    readonly record struct Held_(Vector3 At,float Neck,float Tilt,float Side);
    static readonly Held_ AtTheirBack=new(new(.080f,-.390f,-.055f),.52f,1.26f,195), ByTheirHip=new(new(.100f,-.295f,.185f),.52f,.52f,208);
    /// <summary>A glass held up to be poured into, dressed.</summary>
    static Pose HeldUp(ActorPose a,Prop t)
    {
        var f=FrontOf(a,t.Side);var turn=HandleTo(t,f.Turn(Upright),f.Way(GlassSide));
        var at=f.At(GlassRim)-Vector3.Transform((new Vector3(t.Rig.Rim)-t.Rig.Anchor)*t.Size,turn);
        // (clear of their chest, however much of it there is)
        if(a.Room!=null){var off=Vector3.Transform(at-f.Middle,Quaternion.Inverse(f.Chest));at=f.Middle+Vector3.Transform(a.Room.Clear(t.Rig,t.Size,Quaternion.Normalize(Quaternion.Inverse(f.Chest)*turn),off,a.RoomScale,-1),f.Chest);}
        return new(at,turn);
    }
    // (a cup by its handle: that's where the hand is, whichever side of it that's to be)
    static Quaternion HandleTo(Prop p,Quaternion turn,Vector3 hand)
    {
        if(p.Turned is not {} turned||p.AsGripped!=null||p.Rig.Spout.Length==3||p.Rig.Cap.Length>0)return turn;
        var own=Vector3.Transform(hand,Quaternion.Inverse(turn));
        return Quaternion.Normalize(turn*Rot(Z,MathF.Atan2(own.Y,own.X)+(p.Side==Hand.Right?turned:180-turned)*MathF.PI/180));
    }
    // Up and down with it, as long as there's something to be done to it; and one that's lent, at their back till it's wanted.
    void Raise(float dt)
    {
        foreach(var p in items.Values)
        {
            bool up=false;
            if(p.Side!=null&&p.Rig.Kind=="drink"&&p.Mouth==false)
            {
                up=p.Making&&!p.Kept;
                foreach(var j in jobs)if(j.Flow!=null&&j.T==p&&j.Flow.LeftAt<0){up=true;p.Guest=j.P.Owner==p.Owner?0:j.P.Owner;}
            }
            p.Raised=Math.Clamp(p.Raised+(up?dt/PourThere:-dt/.90f),0,1);
            if(!up&&p.Raised<=0)p.Guest=0;
        }
    }
    void HoldUp(Prop p,ActorPose a)
    {
        if(p.Side==null||p.Pack!=null)return;
        if(p.Kept){var b=FromBack(p,a,0,default,HandleOf(p) is {} at?AtTheirBack with {Side=(p.Side==Hand.Left?180-at:at)+360}:AtTheirBack);p.Placing=true;p.Away=1;p.ToBe=b.At;p.Grip=b.At;p.HandWay=b.Way;return;}
        if(p.Raised<=0)return;
        float near=Smooth(p.Raised);var up=GlassUp(a,p);p.Up=up;
        p.Placing=true;p.Away=near;p.ToBe=up;p.Grip=Pose.Blend(p.Grip,up,near);p.HandWay=FrontOf(a,p.Side).Way(GlassSide);
    }
    // Which way a neck points as it's poured from, and which side of the bottle its hand's on: the easiest there is for the arm, looked for
    // offline by where the glass is. (degrees round from straight ahead, toward the other hand; the side in the bottle's own axes)
    static float NeckFor(Vector3 rim)=>Math.Clamp(74-140*rim.X-60*MathF.Max(0,rim.Z-.34f)-80*MathF.Max(0,-.32f-rim.Y),10,112);
    static float HandSide(float high)=>Math.Clamp(280+(high+.17f)*150,240,320);
    static Vector3 HandOn(Prop p,float side){float s=side*MathF.PI/180;return new((p.Side==Hand.Left?-1:1)*MathF.Cos(s),MathF.Sin(s),0);}
    // (into what stands somewhere: across before them; by a handle, a little toward them)
    static float Across(Prop p)=>(p.Rig.Spout.Length==3?110:85)*MathF.PI/180;
    static Quaternion Poured(Vector3 neck,float tilt)=>Facing(neck)*Rot(X,tilt-MathF.PI/2);
    // (the hand on a handle's across from the spout; round a neck: where the arm has it easiest)
    static float? HandleOf(Prop p)=>p.Rig.Spout.Length==3&&p.Turned is {} turned?-(p.Side==Hand.Right?turned:180-turned):null;
    static Vector3 SideOf(Prop p,Quaternion turn,float high)=>HandleOf(p) is {} at?Vector3.Transform(X,Quaternion.Normalize(turn*Rot(Z,at*MathF.PI/180))):Vector3.Transform(HandOn(p,HandSide(high)),turn);
    /// <summary>So far from their back to there. (There: in the world, the rest its own side's.)</summary>
    static (Pose At,Vector3 Way) FromBack(Prop p,ActorPose a,float k,Vector3 at,in Held_ there,float? over=null)
    {
        var f=FrontOf(a,p.Side);var shoulder=a.Shoulder(p.Side.Value);float x=(1-k)*(1-k),y=2*k*(1-k),z=k*k;
        Held_ from=AtTheirBack,by=ByTheirHip;
        // (what stands high up: up beside it first, then over - not through the edge it stands by)
        if(over is {} high)by=by with {At=new(by.At.X+.03f,MathF.Max(by.At.Y,(high-shoulder.Y)/f.Size+.02f),.10f)};
        float neck=x*from.Neck+y*by.Neck+z*there.Neck,tilt=x*from.Tilt+y*by.Tilt+z*there.Tilt,side=x*from.Side+y*by.Side+z*there.Side;
        var way=Unit(Flat(f.Way(new(-MathF.Sin(neck),0,MathF.Cos(neck)))),Z);
        var turn=Poured(way,tilt);var on=Vector3.Transform(HandOn(p,side),turn);
        // (by its handle: it's that that goes round in the hand)
        if(HandleOf(p)!=null)turn=Quaternion.Normalize(turn*Rot(Z,(p.Side==Hand.Left?-1:1)*(side-there.Side)*MathF.PI/180));
        return(new((shoulder+f.Way(from.At)*f.Size)*x+(shoulder+f.Way(by.At)*f.Size)*y+at*z,turn),on);
    }
    static Vector3 RimOf(Prop t)=>t.World(new Vector3(t.Rig.Rim));
    // The neck's way: into what's held, by where that is for the arm; into what stands there, across before them.
    static Vector3 NeckOf(ActorPose a,Prop p,Prop t,float neck){var f=FrontOf(a,p.Side);return Unit(Flat(f.Way(new(-MathF.Sin(neck),0,MathF.Cos(neck)))),Z);}
    static float NeckNow(ActorPose a,Prop p,Vector3 rim)
    {
        var f=FrontOf(a,p.Side);var off=Vector3.Transform(rim-a.Shoulder(p.Side.Value),Quaternion.Inverse(f.Chest))/f.Size;off.X*=f.S;
        return NeckFor(off)*MathF.PI/180;
    }
    /// <summary>Where its lip is to be, for what runs out to go in at the middle of the rim and come down inside.</summary>
    static Vector3 LipFor(Vector3 rim,Prop p,Prop t,Vector3 way,float rate,float over)
    {
        float wide=t.Rig.Inner[^1][1]*t.Size,deep=(t.Rig.Rim[2]-t.Rig.Surface(Math.Clamp(t.Fill,.02f,1)).z)*t.Size;
        var go=way*RpStream.Leaves(rate,LipWide(p.Rig));
        float first=Flat(RpStream.Ahead(go,over)).Length(),last=Flat(RpStream.Ahead(go,over+deep)).Length();
        // (in past the near edge, down before the far one)
        float back=MathF.Min((first+last)/2,first+.45f*wide);
        return rim+Y*over-Unit(Flat(way),default)*back;
    }
    /// <summary>How far beside that it'd come in as both are drawn (level).</summary>
    static Vector3 OffRim(Prop p,Pose from,float rate,Prop t,Pose into,float over)
    {
        var lip=EffectCues.Socket(p.Rig,from.At,from.Turn,p.Size,LipAt(p.Rig,from.Turn));var rim=EffectCues.Socket(t.Rig,into.At,into.Turn,t.Size,new Vector3(t.Rig.Rim));
        return Flat(lip-LipFor(rim,p,t,PourWay(from.Turn),rate,MathF.Max(lip.Y-rim.Y,.01f)))+Y*(lip.Y-rim.Y-over);
    }
    static Pose PourFrom(Prop p,Vector3 lip,Vector3 neck,float tilt){var q=Poured(neck,tilt);return new(lip-Vector3.Transform((LipAt(p.Rig,q)-p.Rig.Anchor)*p.Size,q),q);}
    /// <summary>Where a hand has it, poured into what's there: for how near to go, how far to bend. (By the way there from them, not by their arm as it is now: that goes along.)</summary>
    internal static Vector3 PourHand(Prop p,Prop t,ActorPose a,Hand side)
    {
        var rim=RimOf(t);var middle=(a.LeftShoulder+a.RightShoulder)/2;float s=Sign(side);
        var ahead=Unit(Flat(rim-middle),Z);var neck=Vector3.Transform(ahead,Rot(Y,-s*Across(p)));
        var at=PourFrom(p,LipFor(rim,p,t,neck,Runs,LipOver*t.Size),neck,1.75f).At;
        // (past there, and lower: a body that only just gets a hand there has that arm straight, its wrist bent, and nothing to spare as the bottle empties)
        return at-ahead*(.040f*p.Size)-Y*((p.Rig.Spout.Length==3?.20f:.10f)*p.Size);
    }
    internal Vector3? PourReach(long item,long target)=>items.TryGetValue(item,out var p)&&p.Side is {} side&&items.TryGetValue(target,out var t)&&actors.TryGetValue(p.Owner,out var a)?PourHand(p,t,a,side):null;
    /// <summary>Hands to be somewhere further than an arm goes from where they are: whose, which, where that wrist is to be.</summary>
    internal readonly record struct Reaching(long Actor,Hand Side,Vector3 Wrist);
    readonly List<Reaching> reaches=new();
    internal IReadOnlyList<Reaching> Reaches=>reaches;
    /// <summary>One lent for a drink that's being made, and that drink's glass: the glass stays up, what's lent waits at their back.</summary>
    public void Make(long id,bool on,bool lent=false){if(items.TryGetValue(id,out var p)){p.Making=on;p.Kept=on&&lent;}}

    string RunPour(Job j,ActorPose a,float age)
    {
        var p=j.P;var t=j.T;var f=j.Flow;
        float dt=j.Was>0?Math.Clamp((float)(clock-j.Was),0,.1f):0;j.Was=clock;
        if(!Allowed(p.Owner,t.Owner,t.Id,Access.PourInto))return "permission withdrawn";
        if(Vector3.Distance(t.Grip.At,j.LastTarget)>.25f*t.Size)return "target moved abruptly";
        j.LastTarget=t.Grip.At;
        if(!t.Placed && !Reach(actors[t.Owner],t.Side.Value,t.Grip.At))return "target hand unavailable";
        // (let go of before any's run: a measure. After: that's enough)
        if(!j.Held&&float.IsPositiveInfinity(f.Want))f.Want=f.Sent<=0?Measure:f.Sent;
        // (all of it in one go: a little of something in a moment, a glassful no longer than anyone'd look on)
        float most=j.R.Fast?RunsFast:Runs;
        f.Most=float.IsPositiveInfinity(f.Want)?most:j.Held?Math.Clamp(f.Want/2,15,most):Math.Clamp(f.Want/2,15,75);
        // (one that's lent has enough in it, whatever it's asked for)
        float falling=0;foreach(var one in f.Falling)falling+=one.Ml;
        float room=t.Capacity*(1-t.Fill)-falling;
        if(p.Kept&&f.Sent<=0)f.Drains=MathF.Min(1,.80f*p.Ml/MathF.Max(MathF.Min(f.Want,room),1));
        if(p.Ml<.5f||room<.12f||f.Sent>=f.Want-.01f){f.Ends=true;j.Held=false;}
        if(p.Seen==null||t.Seen==null)f.Off=f.Moves=0;     // (nobody sees it: as it's meant)
        bool there=age>=PourThere-.06f,still=f.Off<.50f&&f.Moves<.12f||age>PourThere+2.2f&&f.Off<.80f;
        // the way it's held, over the rim: that first, then over with it
        var rim=RimOf(t);
        bool theirs=!t.Placed&&t.Owner!=p.Owner,far=t.Placed||theirs;   // (somebody else's, held out: as if it stood there)
        float neckTo=far?theirs&&p.Rig.Spout.Length==3?PotRound:Across(p):NeckNow(a,p,rim);
        if(float.IsNaN(f.Neck)){f.Neck=neckTo;f.Over=LipOver*t.Size;}
        f.Neck+=(neckTo-f.Neck)*(1-MathF.Exp(-dt*5));
        Vector3 neck;
        if(far){var ahead=Unit(Flat(rim-(a.LeftShoulder+a.RightShoulder)/2),Z);neck=Vector3.Transform(ahead,Rot(Y,-Sign(p.Side)*f.Neck));}
        else neck=NeckOf(a,p,t,f.Neck);
        // the tilt: over till it runs as it should, back to stop it
        float first=TiltOf(p,1,p.Fill)-.32f,back=MathF.Max(.4f,TiltOf(p,1,p.Fill)-.45f);
        if(f.Tilt<=0)f.Tilt=first;
        // (on a spring: neither set off nor stopped with a jerk. Back up quicker than over)
        {
            float to=f.LeftAt<0&&!f.Ends&&there&&(f.Sent>0||still)?TiltOf(p,f.Most,p.Fill):f.Ends?back:first,stiff=f.Ends?10.5f:7.5f;
            float gap=f.Tilt-to,push=(f.Turns+gap*stiff)*dt,fades=MathF.Exp(-stiff*dt);
            (f.Tilt,f.Turns)=(to+(gap+push)*fades,(f.Turns-push*stiff)*fades);
        }
        float runs=0;
        // (nor out of one that's not over as far as that yet, as it's drawn)
        bool over_=p.Seen is not {} seen||MathF.Acos(Math.Clamp(Vector3.Transform(Z,seen.Turn).Y,-1,1))>f.Tilt-.22f;
        // (nothing runs but into the glass: beside it, a moment's stop)
        if(there&&over_&&!f.Ends&&dt>0&&(f.Sent>0?f.Off<(f.Rate>1?.95f:.60f):still))
        {
            var flow=FlowOf(p.Rig);
            runs=MathF.Min(flow==null?f.Most*Ease((age-PourThere)/.3f):flow.Out(f.Tilt,p.Fill),f.Most*1.15f);
            f.Ramp+=dt*f.Most*3;runs=MathF.Min(runs,5+f.Ramp);
            // (over as far as it goes, and a few drops left: they come out too - a pot's spout is never quite empty by the sums)
            if(flow!=null&&p.Ml<3&&f.Tilt>=TiltOf(p,f.Most,p.Fill)-.05f)runs=MathF.Max(runs,5);
            var ml=MathF.Min(runs*dt,MathF.Min(MathF.Min(p.Ml/f.Drains,room),f.Want-f.Sent));
            if(ml>0){p.Fill=MathF.Max(0,p.Fill-ml*f.Drains/p.Capacity);f.Sent+=ml;f.Falling.Enqueue((clock,ml));}
        }
        f.Rate+=(runs-f.Rate)*(1-MathF.Exp(-dt*18));
        // what's been let go of a moment ago is in it now
        while(f.Falling.Count>0&&clock-f.Falling.Peek().At>=FallsFor)PourIn(t,p,f.Falling.Dequeue().Ml);
        // (it can't be got over there: let be, not poured beside it)
        if(f.LeftAt<0&&f.Sent<=0&&age>PourThere+3.2f){f.Ends=true;j.Missed=true;}
        if(f.Ends&&f.Falling.Count==0&&f.LeftAt<0&&f.Tilt<=back+.22f)f.LeftAt=age;
        p.Open=p.Uncapped?1:Ease(age/.45f)*(f.LeftAt<0?1:1-Ease((age-f.LeftAt-.35f)/.22f));if(!p.Uncapped&&there&&(p.Rig.Tab.Length>0||Crowned(p)))p.Uncapped=true;
        float near=Smooth(age/PourThere)*(f.LeftAt<0?1:1-Smooth((age-f.LeftAt)/PourBack));
        // (a hand's breadth higher on its way there and off again: over the edge, not through it)
        f.Lip+=(MathF.Max(f.Rate,8)-f.Lip)*(1-MathF.Exp(-dt*14));float rate=f.Lip,over=f.Over+.030f*p.Size*(1-near);
        var goal=PourFrom(p,LipFor(rim,p,t,PourWay(Poured(neck,MathF.Max(f.Tilt,1.4f))),rate,over),neck,f.Tilt);
        // (held by a handle, turned with the wrist, the arm not quite there: put right by where it'd come down as both are drawn)
        if(p.Seen is {} from&&t.Seen is {} into&&f.LeftAt<0&&age>PourThere*.8f)
        {
            var off=OffRim(p,from,rate,t,into,f.Over);
            var lip=EffectCues.Socket(p.Rig,from.At,from.Turn,p.Size,LipAt(p.Rig,from.Turn))-into.At;
            f.Moves+=((dt>0&&f.LipWas!=default?Vector3.Distance(lip,f.LipWas)/dt:1)-f.Moves)*(1-MathF.Exp(-dt*22));f.LipWas=lip;
            f.Off=Flat(off).Length()/MathF.Max(t.Rig.Inner[^1][1]*t.Size,.01f);
            f.Nudge-=off*(1-MathF.Exp(-dt*(f.Sent>0?7:10)));
            if(f.Nudge.Length()>.16f*p.Size)f.Nudge=Vector3.Normalize(f.Nudge)*(.16f*p.Size);
        }
        goal=goal with {At=goal.At+f.Nudge*near};
        var shoulder=a.Shoulder(p.Side.Value);var side=SideOf(p,goal.Turn,Math.Clamp((rim.Y-shoulder.Y)/(a.Reach/.524f),-.45f,.1f));
        if(p.Kept)
        {
            var fr=FrontOf(a,p.Side);var own=Vector3.Transform(neck,Quaternion.Inverse(Facing(Unit(Flat(Vector3.Transform(Z,fr.Chest)),Z))));
            float high=HandleOf(p) is {} at?(p.Side==Hand.Left?180-at:at)+360:HandSide(Math.Clamp((rim.Y-shoulder.Y)/(a.Reach/.524f),-.45f,.1f));
            var b=FromBack(p,a,near,goal.At,new(default,MathF.Atan2(-own.X*fr.S,own.Z),f.Tilt,high),t.Placed?rim.Y:null);Bring(p,b.At,b.Way,1,false);
        }
        else Bring(p,goal,side,near,false);
        if(t.Placed&&f.LeftAt<0){t.Wants=new(p.Owner,p.Side.Value,PourHand(p,t,a,p.Side.Value));reaches.Add(t.Wants.Value);}
        else if(theirs&&f.LeftAt<0){Leans(p.Owner,p.Side.Value,PourHand(p,t,a,p.Side.Value),a);if(actors.TryGetValue(t.Owner,out var b))Leans(t.Owner,t.Side.Value,HeldOutTo(b,t,a).At,b,.09f);}
        if(theirs)Watches(t.Owner,Use.Pour,rim,.75f*Ease((age-.15f)/.4f)*(f.LeftAt<0?1:1-Ease((age-f.LeftAt)/.45f)));
        // the eyes with it, and on the glass
        // (a drink that's being made: on the glass all along, not off to each new bottle at their back and round again)
        var looks=t.Making?rim:Vector3.Lerp(p.World(LipAt(p.Rig,p.Grip.Turn)),rim,Smooth(age/(PourThere*.8f)));
        Watches(p.Owner,Use.Pour,looks,t.Making?MakingLooks+(.85f-MakingLooks)*Ease(age/.6f)*(f.LeftAt<0?1:1-Ease((age-f.LeftAt)/.5f)):.85f*Ease(age/.35f)*(f.LeftAt<0?1:1-Ease((age-f.LeftAt)/.45f)));
        if(runs>.5f)running.Add(new(p.Id,t.Id,runs));
        return f.LeftAt>=0&&age>=f.LeftAt+PourBack?j.Missed?"lost pour alignment":"complete":null;
    }
    // Some of one goes into another: how much there is, what colour, how strong.
    static void PourIn(Prop t,Prop from,float ml)
    {
        float had=t.Ml;
        // (a drink's a colour for the light it takes out: blue and yellow are green, not grey. Mixed as it goes in, and it stays so)
        // (what's known of it goes with it: milk stays milk, fizz fizz)
        var of=from.Inside;
        if(had<.3f){t.Mix=new();t.Dress=DrinkDress.Usual with {Straw=t.Dress.Straw};}
        var mix=had<.3f?t.Mix:t.Inside;
        // (off the top of the other: a little of that kept, for what's still to come)
        mix.PourFrom(of,MathF.Min(ml,of.Ml),from.Gently?0:1);if(of.Ml<ml)of.Clear();if(!from.Gently)mix.Stir(12);
        t.Liquid=t.Mixed=RpRecipes.Middle(mix);t.Recipe="";
        if(t.Dress.Art!=Art.None)t.Dress=t.Dress with {Art=Art.None};
        t.Heated(had,ml,from.Heat);
        t.Strength=RpStrength.Mixed(had,t.Strength,ml,from.Strength);t.Wakes=RpStrength.Mixed(had,t.Wakes,ml,from.Wakes);
        t.Fill=Math.Clamp(t.Fill+ml/t.Capacity,0,1);
    }

    // ---- the cap
    /// <summary>The other hand on a cap: where, which way it's on it, and round to where.</summary>
    internal readonly record struct CapHand(long Item,Vector3 At,Vector3 Axis,Vector3 Toward,float Size)
    {
        internal Vector3? Local {get;init;}                     // (where on it, its own way)
        internal string How {get;init;}                         // what it's got hold of there: none, a cap
        internal float Open {get;init;}                         // its fingers let go of it already
    }
    readonly Dictionary<(long,Hand),CapHand> caps=new();
    internal CapHand? CapOf(long actor,Hand hand)=>caps.TryGetValue((actor,hand),out var c)?c:null;
    internal static bool ScrewsOff(string type)=>Screws(type);
    static bool Screws(string type)=>type is "rp_bottle" or "rp_sake" or "rp_juice" or "rp_vodka" or "rp_liqueur" or "rp_water";
    static float Turn(float t,float from,float to)=>Ease((t-from)/(to-from));
    // Off: up to the chest, two turns (a stopper: straight out), up and away with it. On: the same, the other way about.
    string RunCap(Job j,ActorPose a,float age)
    {
        var p=j.P;bool off=j.R.Action!=Use.Recap,screws=Screws(p.Type);
        // (no hand for it: the thumb flicks it)
        if(j.Quick){float t=Ease(age/.45f);if(off)Hear(j,3,age-.06f,"flick",p.World(new Vector3(p.Rig.Cap)));p.Open=off?t:1-t;p.CapUp=0;if(age<.5f)return null;p.Uncapped=off;return "complete";}
        float ends=screws?2.35f:1.55f, whole=ends+.85f;
        float at=off?age:whole-age;                       // (putting it back: backwards)
        float near=Turn(age,0,.75f)*(1-Turn(age,whole-.75f,whole));
        var chest=a.Chest==default?Facing(a.Lips.Axis(Z)):a.Chest;
        float size=a.Reach/.524f, side=Sign(p.Side);
        Vector3 Own(float x,float y,float z)=>Vector3.Transform(new Vector3(x*side,y,z),chest);
        var middle=(a.LeftShoulder+a.RightShoulder)/2;
        // (held up in front of them, leant a little to the hand that's coming and ahead)
        var up=Unit(Own(-.36f,.93f,.11f),Y);
        var turn=p.Grip.Turn;var now=p.Grip.Axis(Z);
        var over=Quaternion.Normalize(Between(now,up)*turn);
        var tall=(new Vector3(p.Rig.Rim)-p.Rig.Anchor).Z*p.Size;
        // (the cap's about where both hands reach: the bottle held that much lower)
        var lid=middle+Own(.03f,-.20f,.28f)*size;              // (low enough for a hand to lie flat over it, the elbow down)
        // (a bottle as long as their arm, a Lalafell's: brought in to where the one hand gets to it and the other over it)
        if(!Reach(a,p.Side.Value,lid-up*tall))
        {
            Vector3 In(Vector3 at,Vector3 from,float most){var d=at-from;return d.Length()<=most?at:from+Unit(d,Z)*most;}
            for(int i=0;i<12;i++){lid=In(lid,a.Shoulder(Other(p.Side.Value)),.86f*a.Reach);lid=In(lid-up*tall,a.Shoulder(p.Side.Value),.93f*a.Reach)+up*tall;}
        }
        var goal=new Pose(lid-up*tall,over);
        p.Placing=true;p.Away=near;p.Lipped=false;
        if(!Move(p,goal,near,false))return "out of reach";
        // the cap: how far round, how far off
        float first=Turn(at,1.05f,1.40f),second=Turn(at,1.70f,2.05f);
        float round=screws?(first+second)*70:0, back=screws?70*(Turn(at,1.40f,1.70f)):0;
        float lift=screws?Turn(at,2.05f,ends):Turn(at,1.0f,ends);
        p.CapTurn=round*MathF.PI/180;p.CapUp=lift*.075f;
        if(off){var top=p.World(new Vector3(p.Rig.Cap));if(screws){Hear(j,3,age-1.03f,"unscrew",top);Hear(j,4,age-1.68f,"unscrewed",top);}else Hear(j,3,age-1.08f,"uncork",top);}
        // (away with the hand: out of sight in it)
        float gone=Turn(at,ends,ends+.30f);
        p.Open=gone;p.CapHeld=true;
        if(at>.22f&&at<ends+.32f)
        {
            var way=p.Grip.Axis(Z);
            // (over it from its own side, the fingers on across and ahead: half a turn either way of that is as far as a wrist goes)
            var spin=Rot(way,(round-back-(screws?35:0))*MathF.PI/180);
            var toward=Vector3.Transform(Unit(Own(.866f,0,.5f),Z),spin);
            caps[(p.Owner,Other(p.Side.Value))]=new(p.Id,p.World(new Vector3(p.Rig.Cap)+Z*(.014f+p.CapUp)),-way,toward,p.Size);
        }
        if(age<whole)return null;
        p.Uncapped=off;return "complete";
    }
    static Quaternion Between(Vector3 from,Vector3 to)
    {
        from=Unit(from,Y);to=Unit(to,Y);float d=Vector3.Dot(from,to);
        if(d<-.9999f)return Rot(Unit(Vector3.Cross(from,X),Z),MathF.PI);
        return Quaternion.Normalize(new Quaternion(Vector3.Cross(from,to),1+d));
    }
    // Taken off, left off: or not.
    public void SetCap(long item,bool off){if(items.TryGetValue(item,out var p)&&(p.Rig.Cap.Length>0||p.Rig.Tab.Length>0)&&!p.Busy)p.Uncapped=off;}
}
