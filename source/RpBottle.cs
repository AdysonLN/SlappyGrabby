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
        internal float Tilt,Rate,Sent,Want=float.PositiveInfinity;internal float Off,Fall;internal Vector3 Nudge;   // (Nudge: put right by so much, to land in the middle)
        internal readonly Queue<(double At,float Ml)> Falling=new();
        internal bool Ends;
    }
    internal const float Runs=30, RunsFast=62;
    const float Measure=45, FallsFor=.20f, FallsFrom=.20f;   // (ml: a tap's worth; ml a second; s and m from the lip down)
    // How each kind of glass lets it out - worked out once.
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PropRig,RpFlow> flows=new();
    static RpFlow FlowOf(PropRig rig)=>rig.Kind=="drink"&&rig.Inner.Length>1?flows.GetValue(rig,r=>new RpFlow(r)):null;
    static float TiltOf(Prop p,float rate,float fill)=>FlowOf(p.Rig) is {} f?Math.Clamp(f.TiltFor(MathF.Min(rate,f.Most*.92f),MathF.Max(fill,.02f)),.5f,2.55f):1.96f;
    /// <summary>What's running out of something now: how much (ml a second), in what.</summary>
    internal readonly record struct Running(long From,long To,float Rate);
    readonly List<Running> running=new();
    internal IReadOnlyList<Running> Pours=>running;

    static Quaternion PourTurn(Prop p,ActorPose actor,float tilt)
    {
        // Rolled inward, as a wrist pours: the neck toward the body's middle and a little back.
        var ahead=Unit(Flat(actor.Lips.Axis(Z)),Z);
        var inward=Vector3.Transform(-Sign(p.Side)*X,Facing(ahead));
        return Facing(Unit(inward-ahead*.3f,inward))*Rot(X,tilt-MathF.PI/2);
    }
    internal static Vector3 LipOf(PropRig rig)=>rig.Spout.Length==3?new Vector3(rig.Spout[0],rig.Spout[1],rig.Spout[2]):rig.Kind=="shaker"?new Vector3(0,0,.218f):new Vector3(rig.Rim)-(rig.Cap.Length>0?default:Y*rig.Wall[^1][1]);
    internal static float LipWide(PropRig rig)=>rig.Spout.Length==3?.007f:rig.Kind=="shaker"?.011f:rig.Wall[^1][1];
    // (out of a neck along it; over an edge ahead and a little down)
    internal static Vector3 PourWay(Quaternion turn){var axis=Vector3.Transform(Z,turn);return Unit(Flat(axis)+Y*MathF.Min(axis.Y,-.25f),-Y);}
    // Where a hand has it, for what runs out to land in the middle of the glass.
    static Pose PourFrom(Prop p,Prop t,ActorPose a,float tilt,float rate,float falls=FallsFrom)
    {
        var q=PourTurn(p,a,tilt);
        var into=EffectCues.Socket(t.Rig,t.Grip.At,t.Grip.Turn,t.Size,new Vector3(0,0,t.Rig.Surface(Math.Clamp(t.Fill,.05f,1)).z));
        var ahead=RpStream.Ahead(PourWay(q)*RpStream.Leaves(rate,LipWide(p.Rig)),falls*t.Size);
        var lip=into+Y*(falls*t.Size)-ahead;
        return new(lip-Vector3.Transform((LipOf(p.Rig)-p.Rig.Anchor)*p.Size,q),q);
    }
    static float Falls(Prop p,Prop t,ActorPose a,float tilt,float rate,Vector3 nudge)
    {
        // (never under five over its rim)
        float least=MathF.Max(0,t.Rig.Rim[2]-t.Rig.Surface(Math.Clamp(t.Fill,.05f,1)).z)+.05f;
        for(float fall=MathF.Max(FallsFrom,least);fall>least;fall-=.025f)if(Vector3.Distance(PourFrom(p,t,a,tilt,rate,fall).At+nudge,a.Shoulder(p.Side.Value))<.93f*a.Reach)return fall;
        return least;
    }
    /// <summary>How far off where it's to go in at a glass's rim it comes down (level): a little on this side of the middle, it's on its way across.</summary>
    internal static Vector3 Lands(Prop p,Pose from,float rate,Prop t,Pose into)
    {
        var lip=EffectCues.Socket(p.Rig,from.At,from.Turn,p.Size,LipOf(p.Rig));
        var rim=EffectCues.Socket(t.Rig,into.At,into.Turn,t.Size,new Vector3(0,0,t.Rig.Rim[2]));
        var ahead=RpStream.Ahead(PourWay(from.Turn)*RpStream.Leaves(rate,LipWide(p.Rig)),MathF.Max(lip.Y-rim.Y,.01f));
        return Flat(lip+ahead-rim)+Unit(Flat(ahead),default)*(t.Rig.Inner[^1][1]*t.Size*.30f);
    }
    string RunPour(Job j,ActorPose a,float u,float window,float gate)
    {
        var p=j.P;var t=j.T;var f=j.Flow;
        float dt=j.Was>0?Math.Clamp((float)(clock-j.Was),0,.1f):0;j.Was=clock;
        p.Placing=true;
        if(!Allowed(p.Owner,t.Owner,t.Id,Access.PourInto))return "permission withdrawn";
        if(Vector3.Distance(t.Grip.At,j.LastTarget)>.25f*t.Size)return "target moved abruptly";
        j.LastTarget=t.Grip.At;
        if(!t.Placed && !Reach(actors[t.Owner],t.Side.Value,t.Grip.At))return "target hand unavailable";
        float most=j.R.Fast?RunsFast:Runs;
        // (let go of before any's run: a measure. After: that's enough)
        if(!j.Held&&float.IsPositiveInfinity(f.Want))f.Want=f.Sent<=0?Measure:f.Sent;
        float falling=0;foreach(var one in f.Falling)falling+=one.Ml;
        float room=t.Capacity*(1-t.Fill)-falling;
        if(p.Ml<.5f||room<.12f||f.Sent>=f.Want-.01f){f.Ends=true;j.Held=false;}
        // the tilt: over till it runs as it should, back to stop it
        float to=f.Ends?MathF.Max(.4f,TiltOf(p,1,p.Fill)-.45f):TiltOf(p,most,p.Fill);
        float first=TiltOf(p,1,p.Fill)-.10f;
        if(f.Tilt<=0)f.Tilt=first;
        if(u>=-.12f)f.Tilt+=Math.Clamp((to-f.Tilt)*(1-MathF.Exp(-dt*(f.Ends?11:5.5f))),-3.4f*dt,1.7f*dt);
        else f.Tilt+=(first-f.Tilt)*(1-MathF.Exp(-dt*8));
        float runs=0;
        // (nothing runs till it's over the glass)
        if(u>=0&&!f.Ends&&dt>0&&(f.Sent>0||f.Off<.38f||u>1.6f))
        {
            var flow=FlowOf(p.Rig);
            runs=MathF.Min(flow==null?most*Ease(u/.3f):flow.Out(f.Tilt,p.Fill),most*1.15f);
            // (over as far as it goes, and a few drops left: they come out too - a pot's spout is never quite empty by the sums)
            if(flow!=null&&p.Ml<3&&f.Tilt>=to-.05f)runs=MathF.Max(runs,5);
            var ml=MathF.Min(runs*dt,MathF.Min(MathF.Min(p.Ml,room),f.Want-f.Sent));
            if(ml>0){p.Fill=MathF.Max(0,p.Fill-ml/p.Capacity);f.Sent+=ml;f.Falling.Enqueue((clock,ml));}
        }
        f.Rate+=(runs-f.Rate)*(1-MathF.Exp(-dt*18));
        // what's been let go of a moment ago is in it now
        while(f.Falling.Count>0&&clock-f.Falling.Peek().At>=FallsFor)
        {
            var ml=f.Falling.Dequeue().Ml;
            PourIn(t,p,ml);
        }
        if(f.Ends&&f.Falling.Count==0&&float.IsPositiveInfinity(j.Hold))j.Hold=MathF.Max(u,0);
        p.Open=p.Uncapped?1:gate;if(!p.Uncapped&&u>=0&&(p.Rig.Tab.Length>0||Crowned(p)))p.Uncapped=true;
        // (from lower down, if that's too high up for the arm)
        float lower=Falls(p,t,a,f.Tilt,MathF.Max(f.Rate,8),f.Nudge);f.Fall=f.Fall<=0?lower:f.Fall+(lower-f.Fall)*(1-MathF.Exp(-dt*4));
        var goal=PourFrom(p,t,a,f.Tilt,MathF.Max(f.Rate,8),f.Fall);
        // (held by a handle, turned with the wrist, the arm not quite there: put right by where it'd land as both are drawn)
        if(p.Seen is {} from&&t.Seen is {} into&&u>=-.45f)
        {
            var off=Lands(p,from,MathF.Max(f.Rate,8),t,into);
            f.Off=off.Length()/MathF.Max(t.Rig.Inner[^1][1]*t.Size,.01f);
            f.Nudge+=Flat(off)*-(1-MathF.Exp(-dt*(u<0?9:6)));
            if(f.Nudge.Length()>.24f)f.Nudge=Vector3.Normalize(f.Nudge)*.24f;
        }
        goal=goal with {At=goal.At+f.Nudge};
        var arm=goal.At-a.Shoulder(p.Side.Value);if(arm.Length()>.985f*a.Reach)goal=goal with {At=a.Shoulder(p.Side.Value)+Unit(arm,Z)*(.985f*a.Reach)};
        // (a spout's where it is: the hand on the handle across from it)
        if(p.Rig.Spout.Length==3&&p.Turned is {} turned)p.HandWay=Vector3.Transform(X,Quaternion.Normalize(goal.Turn*Rot(Z,-(p.Side==Hand.Right?turned:180-turned)*MathF.PI/180)));
        bool transferring=u>=0&&float.IsPositiveInfinity(j.Hold);
        if(!Move(p,goal,window,transferring)||(transferring&&!t.Placed&&!Contact(t,t.Grip)))return "lost pour alignment";
        if(runs>.5f)running.Add(new(p.Id,t.Id,runs));
        return null;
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
        t.Strength=RpStrength.Mixed(had,t.Strength,ml,from.Strength);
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
    static bool Screws(string type)=>type is "rp_bottle" or "rp_vodka" or "rp_liqueur" or "rp_water";
    static float Turn(float t,float from,float to)=>Ease((t-from)/(to-from));
    // Off: up to the chest, two turns (a stopper: straight out), up and away with it. On: the same, the other way about.
    string RunCap(Job j,ActorPose a,float age)
    {
        var p=j.P;bool off=j.R.Action!=Use.Recap,screws=Screws(p.Type);
        // (no hand for it: the thumb flicks it)
        if(j.Quick){float t=Ease(age/.45f);p.Open=off?t:1-t;p.CapUp=0;if(age<.5f)return null;p.Uncapped=off;return "complete";}
        float ends=screws?2.35f:1.55f, whole=ends+.85f;
        float at=off?age:whole-age;                       // (putting it back: backwards)
        float near=Turn(age,0,.75f)*(1-Turn(age,whole-.75f,whole));
        var chest=a.Chest==default?Facing(a.Lips.Axis(Z)):a.Chest;
        float size=a.Reach/.524f, side=Sign(p.Side);
        Vector3 Own(float x,float y,float z)=>Vector3.Transform(new Vector3(x*side,y,z),chest);
        var middle=(a.LeftShoulder+a.RightShoulder)/2;
        // (held up in front of them, leant a little to the hand that's coming and ahead)
        var up=Unit(Own(-.2077f,.9559f,.2077f),Y);
        var turn=p.Grip.Turn;var now=p.Grip.Axis(Z);
        var over=Quaternion.Normalize(Between(now,up)*turn);
        var tall=(new Vector3(p.Rig.Rim)-p.Rig.Anchor).Z*p.Size;
        // (the cap's about where both hands reach: the bottle held that much lower)
        var goal=new Pose(middle+Own(.02f,-.03f,.255f)*size-up*tall,over);
        p.Placing=true;p.Away=near;p.Lipped=false;
        if(!Move(p,goal,near,false))return "out of reach";
        // the cap: how far round, how far off
        float first=Turn(at,1.05f,1.40f),second=Turn(at,1.70f,2.05f);
        float round=screws?(first+second)*70:0, back=screws?70*(Turn(at,1.40f,1.70f)):0;
        float lift=screws?Turn(at,2.05f,ends):Turn(at,1.0f,ends);
        p.CapTurn=round*MathF.PI/180;p.CapUp=lift*.075f;
        // (away with the hand: out of sight in it)
        float gone=Turn(at,ends,ends+.30f);
        p.Open=gone;p.CapHeld=true;
        if(at>.22f&&at<ends+.32f)
        {
            var way=p.Grip.Axis(Z);
            // (over it from its own side, the fingers on across and ahead: half a turn either way of that is as far as a wrist goes)
            var spin=Rot(way,(round-back-(screws?35:0))*MathF.PI/180);
            var toward=Vector3.Transform(Unit(Own(.64f,.25f,.73f),Z),spin);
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
