#nullable disable
using System;
using System.Collections.Generic;
using System.Numerics;
using Ape.Posing;
using static SlappyProps.SceneMath;

namespace SlappyProps;

/// <summary>One that's been flicked away: its whole way through the air and along the ground, worked out as it's let go of.</summary>
public sealed class Tossed
{
    internal const float Step=1/60f;
    internal readonly List<(Vector3 At,Quaternion Turn)> Way=new();          // (its middle)
    internal readonly List<(float When,Vector3 At,float Speed)> Knocks=new();
    internal double Since;internal int Heard;internal float Stays;
    internal Vector3 OffAt;internal Quaternion OffTurn=Quaternion.Identity;internal float ToldAt=-1;    // (a pair's: how far from where it lies over there)
    public bool Lost {get;internal set;}                        // (nothing under it: it fell and fell)
    /// <summary>(s) On its way so long, from when it's let go of.</summary>
    public float Flies=>(Way.Count-1)*Step;
    public (Vector3 At,Quaternion Turn) Ends=>Way[^1];
    internal (Vector3 At,Quaternion Turn) Where(float t)
    {
        float f=Math.Clamp(t/Step,0,Way.Count-1);int i=Math.Min((int)f,Way.Count-2);
        var (at,turn)=i<0?Way[0]:(Vector3.Lerp(Way[i].At,Way[i+1].At,f-i),Quaternion.Slerp(Way[i].Turn,Way[i+1].Turn,f-i));
        if(ToldAt<0)return(at,turn);
        float left=MathF.Max(Flies-ToldAt,.35f),k=Math.Clamp((t-ToldAt)/left,0,1);k=k*k*(3-2*k);
        return(at+OffAt*k,Quaternion.Normalize(Quaternion.Slerp(Quaternion.Identity,OffTurn,k)*turn));
    }
}

// Tossed: flicked away with a swing of the arm, off the fingers. It spins, bounces, rolls a little, lies there burning - and a few seconds later it's gone.
public sealed partial class PropScene
{
    public const float TossFar=6;                               // (m: no further than that)
    const float TossBack=.34f,TossLet=.52f,TossPast=.74f,TossHome=.86f, ShrinksFor=.5f;
    // (off the shoulder, an arm's .524: to its own side, up, ahead)
    static readonly Vector3 TossWound=new(.050f,-.300f,.225f),TossPassed=new(.115f,-.035f,.485f);
    // (...where its end points, which way the palm's turned: wound back, let go of)
    internal static Vector3[] TossTip={new(.87f,-.15f,.48f),new(.80f,.36f,.48f)},TossPalm={new(-.90f,0,.35f),new(-.80f,0,.55f)};
    /// <summary>What's in the way from there, that way, so far: where, and which way it faces. (the host's)</summary>
    public Func<Vector3,Vector3,float,(Vector3 At,Vector3 Normal)?> Hits {get;set;}
    /// <summary>One that's been tossed: let go of (no speed), or it's hit something.</summary>
    public event Action<Prop,Vector3,float> Knocked;

    /// <summary>speed: as it's let go of (m/s, the world's); spin (rad/s); stays: so long once it lies.</summary>
    public bool Toss(long actor,long id,Vector3 speed,Vector3 spin,float stays,bool sure=false)
    {
        Reason="";
        if(!items.TryGetValue(id,out var p)||p.Owner!=actor||!BurnsDown(p)||p.Side==null||p.Pack!=null||p.Busy||!Finite(speed)||!Finite(spin)||speed.Length()>12||spin.Length()>60)return Reject("Nothing to toss");
        if(jobs.Exists(j=>j.P.Owner==actor))return Reject("Finish the current gesture first");
        p.Busy=true;p.TossSaid=(speed,spin,Math.Clamp(stays,1,60));
        jobs.Add(new Job{P=p,R=new(actor,id,Use.Toss),Serial=++serial,Start=clock,Initial=p.Fill});return true;
    }
    /// <summary>Where it's let go of, about: for a throw that's to end somewhere.</summary>
    public Vector3 TossFrom(long actor,Hand side)=>actors.TryGetValue(actor,out var a)?a.Shoulder(side)+FrontOf(a,side).Way(Vector3.Lerp(TossWound,TossPassed,.58f)+Y*.03f)*FrontOf(a,side).Size:default;
    /// <summary>How fast, to come down there: a cigarette's light, the air holds it back.</summary>
    public static Vector3 TossTo(Prop p,Vector3 from,Vector3 to)
    {
        float far=Vector3.Distance(Flat(from),Flat(to)),time=.36f+.15f*far;var v=(to-from)/time+Y*(4.9f*time);
        for(int i=0;i<5;i++)
        {
            var at=from;var go=v;const float dt=.01f;for(float t=0;t<time;t+=dt){go+=(-Y*9.81f-go*(go.Length()*Drag(p)))*dt;at+=go*dt;}
            v+=(to-at)/time;
        }
        return v;
    }
    static float Drag(Prop p)=>Fat(p.Rig)?.03f:.11f;

    string RunToss(Job j,ActorPose a,float age)
    {
        var p=j.P;var f=FrontOf(a,p.Side);var (speed,spin,stays)=p.TossSaid;
        // (the arm turned to where it goes, as far as that's easy: further out than across)
        var ahead=f.Way(Z);var to=Flat(speed);float yaw=to.LengthSquared()<.01f?0:MathF.Atan2(ahead.Z*to.X-ahead.X*to.Z,ahead.X*to.X+ahead.Z*to.Z),own=f.S;
        yaw=own*Math.Clamp(own*yaw,-.45f,.95f);var round=Rot(Y,yaw);
        float back=Smooth(age/TossBack),u=Smooth((age-TossBack+.02f)/(TossPast-TossBack)),near=back;
        var off=Vector3.Lerp(TossWound,TossPassed,u)+Y*(.045f*MathF.Sin(MathF.PI*u));
        // (its end down a little, then flicked up; the palm in, then over)
        var way=Vector3.Lerp(TossTip[0],TossTip[1],u);var palm=Vector3.Lerp(TossPalm[0],TossPalm[1],u);
        var goal=new Pose(a.Shoulder(p.Side.Value)+Vector3.Transform(f.Way(off),round)*f.Size,Quaternion.Normalize(round*f.Turn(TwoBone.Between(Z,way))));
        Bring(p,goal,Vector3.Transform(f.Way(Unit(palm,-X)),round),near);
        if(p.Fly==null){Watches(p.Owner,Use.Toss,a.Shoulder(p.Side.Value)+Unit(speed,Z)*1.6f-Y*.5f,.55f*back);if(age>=TossLet)LetFly(p,speed,spin,stays);}
        else{p.HoldOpen=Ease((age-TossLet)/.08f);Watches(p.Owner,Use.Toss,p.Fly.Where((float)(clock-p.Fly.Since)).At,.55f*(1-Smooth((age-1.0f)/.5f)));}
        if(age<TossHome||p.Fly==null)return null;
        p.Side=null;p.Mouth=false;p.Held=null;p.Grip=FlyGrip(p);return "complete";
    }
    static Vector3 Middle(Prop p)=>new(0,0,p.Pushed+(TipOf(p).Z-p.Pushed+p.Rig.Burns[2]*p.Ash*.5f)*.5f);
    void LetFly(Prop p,Vector3 speed,Vector3 spin,float stays)
    {
        var from=p.Seen??p.Grip;
        p.Fly=Fling(p,from.At+Vector3.Transform((Middle(p)-p.Rig.Anchor)*p.Size,from.Turn),from.Turn,speed,spin,Hits);p.Fly.Since=clock;p.Fly.Stays=stays;
        var (at,turn)=p.Fly.Ends;p.PutAt=at;p.PutYaw=0;p.FlyMiddle=Middle(p);
        Knocked?.Invoke(p,EffectCues.Socket(p.Rig,from.At,from.Turn,p.Size,TipOf(p)),0);
    }
    Pose FlyGrip(Prop p){var (at,turn)=p.Fly.Where((float)(clock-p.Fly.Since));return new(at+Vector3.Transform((p.Rig.Anchor-p.FlyMiddle)*p.Size,turn),turn);}
    /// <summary>Where it's to be drawn, tossed as it is.</summary>
    public Pose? Flying(Prop p)=>p.Fly==null?null:FlyGrip(p);
    /// <summary>(Every moment) one that's on its way: what it hits; how long it's still there.</summary>
    void Flies(Prop p)
    {
        var f=p.Fly;float t=(float)(clock-f.Since);
        while(f.Heard<f.Knocks.Count&&t>=f.Knocks[f.Heard].When)
        {
            var k=f.Knocks[f.Heard++];
            // (its ash doesn't stay on through that)
            if(p.Ash>.03f){p.Ash=.03f;p.Fell=-1;}
            Knocked?.Invoke(p,k.At,k.Speed);
        }
        float left=f.Flies+f.Stays-t;
        if(left<ShrinksFor+.3f&&p.Lit&&!p.Busy)Light(p,false);
        if(left<=0||f.Lost&&t>=f.Flies)p.Spent=true;
        p.Show=p.Spent?0:Ease(left/ShrinksFor);
    }
    /// <summary>(a pair's) it lies there, over there: here it comes to that too. Not seen on its way: there already.</summary>
    public void TossEnds(long id,Vector3 at,Quaternion turn)
    {
        if(!items.TryGetValue(id,out var p)||p.Busy||!BurnsDown(p)||!Finite(at)||!(MathF.Abs(turn.LengthSquared()-1)<=.05f))return;
        if(p.Fly==null)
        {
            var lies=new Tossed{Since=clock,Stays=60,ToldAt=0};lies.Way.Add((at,turn));p.Fly=lies;p.FlyMiddle=Middle(p);p.Side=null;p.Mouth=false;p.Held=null;p.PutAt=at;p.Ash=0;return;
        }
        if(p.Fly.ToldAt>=0)return;
        var (here,how)=p.Fly.Ends;p.Fly.ToldAt=(float)(clock-p.Fly.Since);p.Fly.OffAt=at-here;p.Fly.OffTurn=Quaternion.Normalize(turn*Quaternion.Inverse(how));
        // (round as it is, it doesn't matter which way it's turned about itself)
        var way=Vector3.Transform(Z,how);p.Fly.OffTurn=TwoBone.Between(way,Vector3.Transform(Z,turn));p.PutAt=at;
    }

    /// <summary>The whole way of it: a short round stick, its two ends on whatever's under it, off whatever's in front of it.</summary>
    internal static Tossed Fling(Prop p,Vector3 at,Quaternion turn,Vector3 speed,Vector3 spin,Func<Vector3,Vector3,float,(Vector3 At,Vector3 Normal)?> hits)
    {
        const int fine=8;const float dt=Tossed.Step/fine,longest=5;
        float half=MathF.Max((TipOf(p).Z-p.Pushed)*.5f*p.Size,.008f),r=(Fat(p.Rig)?p.Rig.Thick:Thickness(p))*p.Size,drag=Drag(p),turns=3/(half*half+.75f*r*r);
        half-=r*.5f;bool fat=Fat(p.Rig);
        var f=new Tossed();f.Way.Add((at,turn));Vector3 v=speed,w=spin;float still=0,flies=0,last=-1;(Vector3 At,Vector3 N)? floor=null,wall=null;bool touched=false;
        while(flies<longest)
        {
            // what's round it, once a step
            float go=v.Length()*Tossed.Step;
            if(hits!=null)
            {
                float up=half+r+.02f;
                floor=hits(at+Y*up,-Y,up+half+r+MathF.Max(0,-v.Y)*Tossed.Step*2+.05f) is {} g&&g.Normal.Y>.35f?g:null;
                var ahead=Flat(v);wall=ahead.Length()>.15f&&hits(at,Unit(ahead,Z),half+r+go*1.5f) is {} h&&MathF.Abs(h.Normal.Y)<.6f&&Vector3.Dot(h.Normal,ahead)<0?h:null;
            }
            else floor=(new(at.X,0,at.Z),Y);
            bool on=false;
            for(int i=0;i<fine;i++)
            {
                v+=(-Y*9.81f-v*(v.Length()*drag))*dt;w*=1-dt*(on?9f:.8f);
                at+=v*dt;float a=w.Length();if(a>1e-4f)turn=Quaternion.Normalize(Rot(w/a,a*dt)*turn);
                on=false;var axis=Vector3.Transform(Z,turn);
                for(int side=-1;side<=1;side+=2)for(int what=0;what<2;what++)
                {
                    if((what==0?floor:wall) is not {} plane)continue;
                    var n=plane.N;var arm=axis*(half*side)-n*r;float deep=Vector3.Dot(plane.At-at-arm,n);
                    if(deep<=0||deep>.25f)continue;
                    on=true;var u=v+Vector3.Cross(w,arm);float into=-Vector3.Dot(u,n);
                    if(into>0)
                    {
                        var lever=Vector3.Cross(arm,n);float push=into*(1+(into>.45f?(fat?.14f:.24f):0))/(1+lever.LengthSquared()*turns);
                        var slide=u+n*into;float fast=slide.Length();var hold=fast<1e-5f?default:slide/fast;var lever2=Vector3.Cross(arm,hold);
                        float drags=MathF.Min((what==0?.62f:.25f)*push,fast/(1+lever2.LengthSquared()*turns));
                        var by=n*push-hold*drags;v+=by;w+=Vector3.Cross(arm,by)*turns;
                        if(into>.55f&&flies-last>.05f){f.Knocks.Add((flies+(i+1)*dt,at+arm,into));last=flies;touched=true;}
                    }
                    at+=n*(deep*.55f);
                }
            }
            flies+=Tossed.Step;f.Way.Add((at,turn));
            if(!on&&!touched&&at.Y<f.Way[0].At.Y-12){f.Lost=true;break;}
            still=on&&v.Length()<.05f&&w.Length()*half<.05f?still+Tossed.Step:0;
            if(still>.10f)break;
        }
        // (flat on what it's come to lie on, over the last of its way)
        if(floor is {} under&&!f.Lost)
        {
            var axis=Vector3.Transform(Z,turn);var flat=axis-under.N*Vector3.Dot(axis,under.N);
            if(flat.LengthSquared()>.05f)
            {
                var lays=TwoBone.Between(axis,Vector3.Normalize(flat));var rests=at-under.N*(Vector3.Dot(at-under.At,under.N)-r);int over=Math.Min(10,f.Way.Count-1);
                for(int i=1;i<=over+6;i++)
                {
                    float k=Ease(i/(over+6f));int n=f.Way.Count-1-over+i;
                    if(i<=over)f.Way[n]=(f.Way[n].At+(rests-at)*k,Quaternion.Normalize(Quaternion.Slerp(Quaternion.Identity,lays,k)*f.Way[n].Turn));
                    else f.Way.Add((at+(rests-at)*k,Quaternion.Normalize(Quaternion.Slerp(Quaternion.Identity,lays,k)*turn)));
                }
            }
        }
        if(f.Knocks.Count==0&&!f.Lost)f.Knocks.Add((f.Flies,f.Ends.At,.3f));
        return f;
    }
    static float Thickness(Prop p)=>p.Rig.Thins[^1][1];
}
