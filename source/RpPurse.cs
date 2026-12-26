#nullable disable
using System;
using System.Numerics;

namespace SlappyProps;

/// <summary>What a bag hangs from, this moment. All of it off where its holder stands (the world's axes): far out in the world there'd be too
/// few digits left for how fast it goes.</summary>
public struct PurseHold
{
    public Vector3 At;                                      // the middle of the bar in a fist; the top of an arm
    public Vector3 Bar;                                     // along the bar; across the arm, level: to the bag's right
    public float Round;                                     // half how thick the arm is
    public float Arm;                                       // how much it's on that already: 0 in a fist, 1 on the arm
    public StrapWay Way;                                    // over a shoulder: how it lies on them, either half of it. Null: from At straight down
    public int Caught;                                      // on the shoulder, a hand on the strap in front: which half of it (-1, 1; 0: none)
    public Vector3 Fist;                                    // ...where that is
    public Vector3 Back,Behind;                             // over a shoulder: a spot on their back, the way out of that (none: not to be had)
    public Pose? Thrown;                                    // over a shoulder, back from there: the bag itself, this moment (its middle, how it's turned)
    public bool Hangs;                                      // or else the bag itself is somewhere: in the hand, put down
    public bool Stands;                                     // ...put down
    public Pose Body;                                       // ...there
    public float Floor;                                     // ...on something this high
}

/// <summary>A strap over somebody's shoulder: spots along either half of it from its middle on, down their front, down their back; which way is off them there.</summary>
public sealed class StrapWay
{
    public const int Most=16;
    public readonly Vector3[][] At={new Vector3[Most],new Vector3[Most]},Off={new Vector3[Most],new Vector3[Most]};public readonly float[][] Far={new float[Most],new float[Most]};public int Count,Least;
    public readonly int[] Leaves=new int[2];
    /// <summary>How long it is by now; where it goes off them, for something that hangs there.</summary>
    public void Measure(){for(int h=0;h<2;h++){Far[h][0]=0;for(int i=1;i<Count;i++)Far[h][i]=Far[h][i-1]+Vector3.Distance(At[h][i-1],At[h][i]);}}
    /// <summary>Drawn tight to that spot: it's on them as far as it would go into them otherwise.</summary>
    public int Taut(int h,Vector3 to,float most)
    {
        int k=Least;while(k<Count-1&&Far[h][k+1]<most&&Vector3.Dot(Off[h][k],to-At[h][k])<0)k++;return Leaves[h]=k;
    }
    public Vector3 On(int h,float d){int k=1;while(k<Count-1&&Far[h][k]<d)k++;float a=Far[h][k-1],b=Far[h][k];return Vector3.Lerp(At[h][k-1],At[h][k],Math.Clamp((d-a)/MathF.Max(b-a,1e-6f),0,1));}
}

/// <summary>A leg, a hip: something it can't go through.</summary>
public readonly record struct PurseLimb(Vector3 A,Vector3 B,float Ra,float Rb);

// A bag on its strap: the bag one stiff thing that hangs from two points, the strap never longer than it is; its strap, the chain across its front and
// what dangles from it light, and only following. Everybody's screen works it out for itself: pairs are told how it's held and what colour it is.
public sealed class PurseSwing
{
    public const int Bones=64;
    const float G=9.8f,Air=.22f,LagTurn=.15f;               // (how much of the wind it feels; of being turned)
    /// <summary>How much of what moves it a thing that hangs feels - a bag, a towel, a tassel: with all of a runner's arm in it it'd be up by their
    /// elbow every step. The rest it simply goes along with.</summary>
    public const float Feel=.20f;
    /// <summary>...of somebody setting off or stopping: a runner here's at full speed at once, all of that would have it over their head.</summary>
    float Lag=>now.Way!=null?0:.16f/(1+wind.Length()/2.5f);
    readonly PropRig r;readonly Vector3 mid,half,inertia;readonly Vector3 lugL,lugR;readonly bool stiff,loop;
    readonly int n;readonly float whole;readonly Vector3[] at,go,was;readonly float[] low;
    readonly int m;readonly float drape;readonly Vector3[] sat,sgo,swas;readonly Vector3 swagL,swagR;
    readonly int hangs;readonly Vector3[] hat,hgo,hwas;readonly int[] first;
    // the bag: where its middle is, how it's turned, how fast
    Vector3 x,v,w;Quaternion q=Quaternion.Identity;
    bool set,hung,stood;float reel,since,still,settle,handle,handleBy;Pose from;Vector3 rootWas,wind,barWas,atWas;Quaternion rootTurn=Quaternion.Identity;float armWas,roundWas;int looks;
    /// <summary>Nothing about it moves any more: put down, and all of it at rest.</summary>
    public bool Asleep=>still>1.2f;
    public Vector3 Middle=>x;public Quaternion Turn=>q;public Vector3 Speed=>v;public Vector3 Spin=>w;public ReadOnlySpan<Vector3> Strap=>at;
    public PurseSwing(PropRig rig)
    {
        r=rig;mid=new(rig.Middle);half=new(rig.Half);stiff=rig.Handle.Length==3;loop=rig.Lugs.Length==1;lugL=new(rig.Lugs[0]);lugR=new(rig.Lugs[^1]);
        inertia=new Vector3(half.Y*half.Y+half.Z*half.Z,half.X*half.X+half.Z*half.Z,half.X*half.X+half.Y*half.Y)/3;
        n=stiff?0:(int)rig.Strap[0];whole=stiff?0:rig.Strap[1];at=new Vector3[n];go=new Vector3[n];was=new Vector3[n];low=new float[n];
        m=rig.Swag.Length==9?(int)rig.Swag[0]:0;if(m>0){drape=rig.Swag[1];swagL=new(rig.Swag.AsSpan(3,3));swagR=new(rig.Swag.AsSpan(6,3));}sat=new Vector3[m];sgo=new Vector3[m];swas=new Vector3[m];
        first=new int[rig.Hangs.Length+1];for(int i=0;i<rig.Hangs.Length;i++)first[i+1]=first[i]+(int)rig.Hangs[i][5];hangs=first[^1];hat=new Vector3[hangs];hgo=new Vector3[hangs];hwas=new Vector3[hangs];
    }
    public void Forget()=>set=false;
    static float Ease(float t){t=Math.Clamp(t,0,1);return t*t*(3-2*t);}
    static Vector3 Unit(Vector3 a,Vector3 or){float l=a.LengthSquared();return l<1e-12f?or:a/MathF.Sqrt(l);}
    static Vector3 Off(Vector3 a,Vector3 n)=>a-n*Vector3.Dot(a,n);
    Vector3 World(Vector3 own,float size)=>x+Vector3.Transform((own-mid)*size,q);

    /// <summary>How far under what it hangs from its rings are, hanging still.</summary>
    float Drop(float size,float round,float arm)
    {
        if(stiff)return r.Handle[1]*size;
        float side=lugR.X*size;if(loop)return LoopDrop(size,MathF.Max(round,.02f));
        float fist=r.Strap[3]>0?.036f*size:0,l=whole*size/2,a=MathF.Sqrt(MathF.Max(.0001f,(l-fist)*(l-fist)-(side-fist)*(side-fist))),b=MathF.Sqrt(MathF.Max(.0001f,(l-round*1.45f)*(l-round*1.45f)-(side-round)*(side-round)));
        return a+(b-a)*arm;
    }
    /// <summary>How far under a fist its rings are.</summary>
    public float Hang(float size)=>Drop(size,0,0);
    /// <summary>The bag as it hangs still from its rings, them there: its middle, how it's turned.</summary>
    public Pose Still(Vector3 rings,Vector3 bar,float size)
    {
        var turn=Axes(Unit(new Vector3(bar.X,0,bar.Z),Vector3.UnitX),Vector3.UnitY);var to=new Vector3(loop?lugL.X:0,0,lugL.Z)-mid;
        if(loop)turn=Quaternion.Normalize(turn*Quaternion.CreateFromAxisAngle(Vector3.UnitY,MathF.Atan2(-to.X,to.Z)));
        return new(rings-Vector3.Transform(to*size,turn),turn);
    }
    public float Deep=>half.Y;
    /// <summary>Between its rings, the bag there.</summary>
    public Vector3 Held(Vector3 middle,Quaternion turn,float size)=>middle+Vector3.Transform((new Vector3(loop?lugL.X:0,0,lugL.Z)-mid)*size,turn);
    float LoopDrop(float size,float round)
    {
        float l=whole*size,lo=round*1.001f,hi=l;
        for(int i=0;i<24;i++){float d=(lo+hi)/2;if(2*MathF.Sqrt(d*d-round*round)+2*round*(MathF.PI-MathF.Acos(round/d))<l)lo=d;else hi=d;}
        return (lo+hi)/2-round;
    }

    /// <summary>A moment on. ground: how high what's under a spot is (the same axes).</summary>
    public void Step(float dt,in PurseHold hold,Vector3 root,Quaternion facing,float size,ReadOnlySpan<PurseLimb> limbs,Func<Vector3,float> ground)
    {
        if(!(dt>0)&&set)return;
        dt=Math.Clamp(dt,.0005f,.1f);
        if(!float.IsFinite(hold.At.LengthSquared()+hold.Bar.LengthSquared()+hold.Body.At.LengthSquared()))return;
        if(!set||!float.IsFinite(x.LengthSquared()+q.LengthSquared()+v.LengthSquared()+w.LengthSquared())){Start(hold,root,facing,size,limbs,ground);return;}
        // (it stood there, whoever's it is now: off them it's somewhere else than it was)
        bool lay=stood;stood=hold.Stands;
        now=hold;
        // they've gone on: most of that it goes along with, the rest is what makes it swing
        var moved=root-rootWas;var turned=Quaternion.Normalize(facing*Quaternion.Inverse(rootTurn));rootWas=root;rootTurn=facing;
        if(moved.Length()<2.5f)
        {
            wind+=(Limit(moved/dt,9)-wind)*(1-MathF.Exp(-dt/.18f));
            var lag=moved*Lag;float l=lag.Length(),far=1.1f*dt;if(l>far)lag*=far/l;
            if(hold.Hangs&&!lay){x-=lag;for(int i=0;i<n;i++)at[i]-=lag*.5f;for(int i=0;i<hangs;i++)hat[i]-=lag;for(int i=0;i<m;i++)sat[i]-=lag;}
        }
        else wind=default;
        if(MathF.Abs(turned.W)<.99999f)
        {
            // (turned about at once, as they are here: no more of it than of somebody spinning round)
            float angle=2*MathF.Acos(Math.Clamp(MathF.Abs(turned.W),0,1)),late=hold.Hangs?MathF.Min(angle*LagTurn,2.6f*dt):0;
            var most=Quaternion.Slerp(Quaternion.Identity,turned,1-late/MathF.Max(angle,1e-5f));
            // (what's put down doesn't turn with anybody)
            if(!hold.Stands&&!lay){Round(most);if(hung){atWas=Vector3.Transform(atWas,turned);barWas=Vector3.Transform(barWas,turned);}}
        }
        if((hold.Stands||lay)&&moved!=default){x-=moved;from=new(from.At-moved,from.Turn);for(int i=0;i<n;i++){at[i]-=moved;low[i]-=moved.Y;}for(int i=0;i<hangs;i++)hat[i]-=moved;for(int i=0;i<m;i++)sat[i]-=moved;}
        if(hold.Hangs)
        {
            // (taken up, or over from one to the other: reeled in, not there at once)
            if(!hung){hung=true;since=0;reel=0;(atWas,barWas,armWas,roundWas)=(hold.At,hold.Bar,hold.Arm,hold.Round);v=w=default;reel=MathF.Max(0,Over(hold.At,hold.Bar,hold.Round,hold.Arm,size));}
            since+=dt;still=0;settle=0;
            {var go_=(hold.At-atWas)*(1-Feel);x+=go_;atWas+=go_;for(int i=0;i<n;i++)at[i]+=go_;for(int i=0;i<hangs;i++)hat[i]+=go_;for(int i=0;i<m;i++)sat[i]+=go_;}
        }
        else
        {
            if(hung||hold.Stands&&!lay){hung=false;since=-1;from=new(x,q);settle=1e-4f;for(int i=0;i<n;i++)low[i]=hold.Stands?hold.Floor:-1e6f;}
            // (it's put down for good: once nothing moves there's nothing to do)
            if(hold.Stands&&settle>=1&&Asleep&&Vector3.Distance(x,hold.Body.At+Vector3.Transform((mid-r.Anchor)*size,Quaternion.Normalize(hold.Body.Turn)))<.002f&&MathF.Abs(Quaternion.Dot(q,Quaternion.Normalize(hold.Body.Turn)))>.99999f)return;
            settle=MathF.Min(1,settle+dt/(hold.Stands?.45f:.28f));
        }
        // (what's under it, if it's anywhere near: they've sat down. Not what it's only just been taken off, nor a table's edge beside it)
        float under=hold.Hangs&&since>1?ground(x):-1e6f;if(x.Y-under>.7f*size||under>x.Y-.02f*size)under=-1e6f;
        int steps=Math.Clamp((int)MathF.Ceiling(dt*300),1,20);float h=dt/steps;
        if(hold.Stands&&n>0&&still<.8f)for(int k=0;k<4;k++){looks=(looks+7)%n;low[looks]=ground(at[looks]);}
        var with=hold.Hangs?Limit((hold.At-atWas)/dt,3):default;Vector3 a0=atWas,b0=barWas;float r0=roundWas,m0=armWas;Pose b1=new(x,q);
        for(int k=1;k<=steps;k++)
        {
            float t=k/(float)steps;
            if(hold.Hangs)
            {
                var bar=Unit(Vector3.Lerp(b0,hold.Bar,t),hold.Bar);var on=Vector3.Lerp(a0,hold.At,t);float round=r0+(hold.Round-r0)*t,arm=m0+(hold.Arm-m0)*t;
                if(hold.Way is {} way){way.Taut(0,World(lugL,size),whole*size*.44f);way.Taut(1,World(lugR,size),whole*size*.44f);}
                if(hold.Thrown is {} thrown){x=Vector3.Lerp(b1.At,thrown.At,t);q=Quaternion.Normalize(Quaternion.Slerp(b1.Turn,thrown.Turn,t));v=w=default;grounded=held_=false;if(stiff){var o=Vector3.Transform(on-(World(lugL,size)+World(lugR,size))/2,Quaternion.Inverse(q));handle=MathF.Atan2(-o.Y,o.Z);handleBy=0;}}
                else Swing(h,on,with,bar,round,arm,size,limbs,under);
                Rope(h,on,bar,round,arm,size,true,false);
            }
            else
            {
                var to=Quaternion.Normalize(hold.Body.Turn);var be=hold.Body.At+Vector3.Transform((mid-r.Anchor)*size,to);float e=Ease(settle);
                var goal=settle>=1?new Pose(be,to):new(Vector3.Lerp(from.At,be,e),Quaternion.Normalize(Quaternion.Slerp(from.Turn,to,e)));
                x=Vector3.Lerp(b1.At,goal.At,t);q=Quaternion.Normalize(Quaternion.Slerp(b1.Turn,goal.Turn,t));v=w=default;
                if(stiff)Flop(h,size);Rope(h,default,default,0,0,size,false,hold.Stands);
            }
            Dangle(h,size,hold.Stands?hold.Floor:-1e6f);
        }
        if(hold.Hangs)(atWas,barWas,roundWas,armWas)=(hold.At,hold.Bar,hold.Round,hold.Arm);
        else
        {
            float most=0;for(int i=0;i<n;i++)most=MathF.Max(most,go[i].LengthSquared());for(int i=0;i<hangs;i++)most=MathF.Max(most,hgo[i].LengthSquared());
            still=hold.Stands&&settle>=1&&most<.0004f*size&&MathF.Abs(handleBy)<.05f?still+dt:hold.Stands&&settle>=1?MathF.Max(0,still-dt)+dt*.12f:0;
        }
    }
    static Vector3 Limit(Vector3 a,float most){float l=a.Length();return l>most?a*(most/l):a;}
    void Round(Quaternion by)
    {
        x=Vector3.Transform(x,by);v=Vector3.Transform(v,by);w=Vector3.Transform(w,by);q=Quaternion.Normalize(by*q);
        All(at,go);All(hat,hgo);All(sat,sgo);
        void All(Vector3[] p,Vector3[] g){for(int i=0;i<p.Length;i++){p[i]=Vector3.Transform(p[i],by);g[i]=Vector3.Transform(g[i],by);}}
    }

    void Start(in PurseHold hold,Vector3 root,Quaternion facing,float size,ReadOnlySpan<PurseLimb> limbs,Func<Vector3,float> ground)
    {
        (rootWas,rootTurn,wind,v,w,reel,since,still,settle)=(root,facing,default,default,default,0,1,0,1);
        now=hold;hung=hold.Hangs;(atWas,barWas,armWas,roundWas)=(hold.At,hold.Bar,hold.Arm,hold.Round);
        if(hung)
        {
            var side=Unit(new Vector3(hold.Bar.X,0,hold.Bar.Z),Vector3.UnitX);q=Quaternion.Normalize(Axes(side,Vector3.UnitY));
            var ring=hold.At-Vector3.UnitY*(Drop(size,hold.Round,hold.Arm)+hold.Round*(loop?1:0));x=ring-Vector3.Transform((new Vector3(loop?lugL.X:0,0,lugL.Z)-mid)*size,q);
            if(loop)q=Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.Cross(side,Vector3.UnitY),0)*q);
        }
        else {q=Quaternion.Normalize(hold.Body.Turn);x=hold.Body.At+Vector3.Transform((mid-r.Anchor)*size,q);from=new(x,q);}
        Vector3 l=World(lugL,size),r_=World(lugR,size),top=hung?hold.At:(l+r_)/2+Vector3.Transform(Vector3.UnitZ,q)*(whole*size*.38f);
        for(int i=0;i<n;i++){float t=i/(n-1f);at[i]=was[i]=t<.5f?Vector3.Lerp(l,top,t*2):Vector3.Lerp(top,r_,t*2-1);go[i]=default;low[i]=hold.Stands?ground(at[i]):-1e6f;}
        for(int i=0;i<m;i++){float t=i/(m-1f);sat[i]=swas[i]=World(Vector3.Lerp(swagL,swagR,t),size)-Vector3.UnitY*(.05f*size*4*t*(1-t));sgo[i]=default;}
        for(int i=0;i<r.Hangs.Length;i++){var a=AnchorOf(i,size);float seg=r.Hangs[i][3]*size;for(int k=first[i];k<first[i+1];k++){a-=Vector3.UnitY*seg;hat[k]=hwas[k]=a;hgo[k]=default;}}
        handle=0;handleBy=0;set=true;
        // (hanging already as it's first seen)
        for(int k=0;k<150;k++)
        {
            if(hung&&hold.Way is {} way){way.Taut(0,World(lugL,size),whole*size*.44f);way.Taut(1,World(lugR,size),whole*size*.44f);}
            if(hung){Swing(1/150f,hold.At,default,hold.Bar,hold.Round,hold.Arm,size,limbs,-1e6f);v*=.97f;w*=.97f;Rope(1/150f,hold.At,hold.Bar,hold.Round,hold.Arm,size,true,false);}
            else{if(stiff)Flop(1/150f,size);Rope(1/150f,default,default,0,0,size,false,hold.Stands);}
            Dangle(1/150f,size,hold.Stands?hold.Floor:-1e6f);
        }
    }
    /// <summary>A turn from its two ways: the bag's right, and up.</summary>
    static Quaternion Axes(Vector3 right,Vector3 up)
    {
        up=Unit(up,Vector3.UnitY);right=Unit(Off(right,up),MathF.Abs(up.Y)<.9f?Vector3.Cross(Vector3.UnitY,up):Vector3.UnitX);var y=Vector3.Cross(up,right);
        return Quaternion.CreateFromRotationMatrix(new(right.X,right.Y,right.Z,0,y.X,y.Y,y.Z,0,up.X,up.Y,up.Z,0,0,0,0,1));
    }

    /// <summary>One side of the strap: from where it's left the hand, or gone round the arm, to its ring - how much of it that leaves.</summary>
    (Vector3 From,float Left) Side(int s,Vector3 p,Vector3 on,Vector3 bar,float round,float arm,float size)
    {
        if(stiff)return (on,MathF.Sqrt(r.Handle[1]*r.Handle[1]+lugR.X*lugR.X)*size);
        float l=whole*size/2,fist=r.Strap[3]>0?.036f*size:0;var a=on+bar*(s*fist);
        if(now.Way is {} way){int h=s<0?0:1,k=way.Leaves[h];return (way.At[h][k],MathF.Max(l-way.Far[h][k],.03f*size));}
        if(arm<=0||round<=0)return (a,l-fist);
        var up=Unit(Off(Vector3.UnitY,bar),Vector3.UnitY);float full=round+.0016f*size;var c=on-up*round;float t=Bent(s,p-c,bar,up,full);
        var b=c+(bar*(s*MathF.Sin(t))+up*MathF.Cos(t))*full;float lb=l-full*t;
        return arm>=1?(b,lb):(Vector3.Lerp(a,b,arm),l-fist+(lb-l+fist)*arm);
    }
    /// <summary>How far round the arm it goes before it's straight to its ring (radians, from the top).</summary>
    static float Bent(int s,Vector3 off,Vector3 bar,Vector3 up,float full)
    {
        float u=Vector3.Dot(off,bar)*s,z=Vector3.Dot(off,up),d=MathF.Sqrt(u*u+z*z);if(d<full*1.001f)return MathF.PI/2;
        float a=MathF.Atan2(u,z);if(a<-MathF.PI*.35f)a+=MathF.Tau;return Math.Clamp(a-MathF.Acos(full/d),0,MathF.PI*.95f);
    }
    float Over(Vector3 on,Vector3 bar,float round,float arm,float size)
    {
        float most=0;for(int s=-1;s<=1;s+=2){var p=World(s<0?lugL:lugR,size);var (from_,left)=Side(s,p,on,bar,round,arm,size);most=MathF.Max(most,Vector3.Distance(from_,p)-left);}
        return most;
    }

    void Push(Vector3 at_,Vector3 way,float far,bool quiet,ref Vector3 xw,ref Quaternion qw)
    {
        // (its weight counts for nothing: only how it's spread)
        var rel=at_-x;var back=Quaternion.Inverse(q);var rn=Vector3.Transform(Vector3.Cross(rel,way),back);var i=inertia*(sizeNow*sizeNow);
        float inv=1+rn.X*rn.X/i.X+rn.Y*rn.Y/i.Y+rn.Z*rn.Z/i.Z;float l=far/inv;x+=way*l;var th=Vector3.Transform(new Vector3(rn.X/i.X,rn.Y/i.Y,rn.Z/i.Z)*l,q);
        var by=new Quaternion(th*.5f,0);var add=by*q;q=Quaternion.Normalize(new(q.X+add.X,q.Y+add.Y,q.Z+add.Z,q.W+add.W));
        // (put somewhere without being thrown)
        if(quiet){xw+=way*l;add=by*qw;qw=Quaternion.Normalize(new(qw.X+add.X,qw.Y+add.Y,qw.Z+add.Z,qw.W+add.W));}
    }
    float sizeNow=1;bool grounded,held_;PurseHold now;

    void Swing(float h,Vector3 on,Vector3 with,Vector3 bar,float round,float arm,float size,ReadOnlySpan<PurseLimb> limbs,float under)
    {
        sizeNow=size;float slack=reel*(1-Ease(since/.38f));
        v-=Vector3.UnitY*(G*h);v-=(v+wind*(now.Way!=null?.3f:1-Lag))*(Air*h);
        // (a hand, a sleeve it lies on: a little of how they go it goes along with. A runner holds on to it)
        float wear=(stiff?4.4f-.6f*arm:loop?3.0f:2.6f+.4f*arm)+MathF.Min(wind.Length(),7)*.30f+(now.Way!=null?5:0);v+=(with-v)*(wear*h);w*=1-(.9f*wear+.8f)*h;
        // (its strap's sewn on, not hinged: it keeps more or less in line with that)
        {var on_=(World(lugL,size)+World(lugR,size))*.5f;var to=now.Way!=null||now.Behind!=default?Vector3.UnitY:Unit(on-on_,Vector3.UnitY);var up=Vector3.Transform(Vector3.UnitZ,q);if(!loop)w+=Vector3.Cross(up,to)*((now.Way!=null?110:34)*h);}
        // (along the bar it's held by: the strap's two halves see to some of that, a fist to the rest)
        var right=Vector3.Transform(Vector3.UnitX,q);var level=Unit(new Vector3(bar.X,0,bar.Z),bar);
        if(stiff){var to=Vector3.Lerp(bar,level,arm);w+=Vector3.Cross(right,Unit(to,level))*((60-25*arm)*h);w-=Off(w,Unit(to,level))*(4*h);}
        else {float y=Vector3.Dot(Vector3.Cross(Unit(new Vector3(right.X,0,right.Z),level),level),Vector3.UnitY);w+=Vector3.UnitY*(y*(loop?5:16)*h);w-=Vector3.UnitY*(w.Y*2.2f*h);}
        v=Limit(v,now.Way!=null?1.6f:4);w=Limit(w,now.Way!=null?5:11);
        var xw=x;var qw=q;x+=v*h;{var by=new Quaternion(w*(h*.5f),0)*q;q=Quaternion.Normalize(new(q.X+by.X,q.Y+by.Y,q.Z+by.Z,q.W+by.W));}
        for(int k=0;k<2;k++)for(int s=-1;s<=1;s+=2)
        {
            var p=World(s<0?lugL:lugR,size);var (f,left)=Side(s,p,on,bar,round,arm,size);var d=f-p;float l=d.Length();left+=slack;
            if(l<1e-5f||l<=left&&(!stiff||grounded))continue;
            // (held back by its strap: that much of a pull as swinging makes. More - pushed off them, the arm gone somewhere - only puts it there: no throw in that)
            float pull=MathF.Min(l-left,held_?.0002f:.0012f);Push(p,d/l,pull,false,ref xw,ref qw);if(l-left>pull)Push(p,d/l,l-left-pull,true,ref xw,ref qw);
        }
        // legs, hips: out of them, and no further
        float touched=0;var box=half*size;float edge=.012f*size;var inner=box-new Vector3(edge);inner=Vector3.Max(inner,new(.001f));Vector3 stop=default;
        // (down their back: against it, not in it)
        if(now.Behind!=default)for(int k=0;k<8;k++)
        {
            var c=x+Vector3.Transform(new Vector3((k&1)==0?-box.X:box.X,(k&2)==0?-box.Y:box.Y,(k&4)==0?-box.Z:box.Z),q);float deep=Vector3.Dot(now.Back-c,now.Behind);
            if(deep>0){Push(c,now.Behind,MathF.Min(deep*.6f,.0035f),true,ref xw,ref qw);touched=1;stop=now.Behind;}
        }
        foreach(var limb in limbs)
        {
            float reach=box.Length()+MathF.Max(limb.Ra,limb.Rb);var ab=limb.B-limb.A;float u=Math.Clamp(Vector3.Dot(x-limb.A,ab)/MathF.Max(ab.LengthSquared(),1e-6f),0,1);
            if(Vector3.DistanceSquared(limb.A+ab*u,x)>reach*reach)continue;
            for(int k=-1;k<=1;k++)
            {
                float t=Math.Clamp(u+k*.22f,0,1);var c=limb.A+ab*t;float rad=limb.Ra+(limb.Rb-limb.Ra)*t;var own=Vector3.Transform(c-x,Quaternion.Inverse(q));var near=Vector3.Clamp(own,-inner,inner);var off=own-near;float l=off.Length(),deep;Vector3 way;
                if(l>1e-5f){deep=rad+edge-l;way=-off/l;}else{var room=inner-Vector3.Abs(own);way=room.X<room.Y&&room.X<room.Z?new(-MathF.Sign(own.X),0,0):room.Y<room.Z?new(0,-MathF.Sign(own.Y),0):new(0,0,-MathF.Sign(own.Z));deep=rad+edge+MathF.Min(room.X,MathF.Min(room.Y,room.Z));}
                if(deep<=0)continue;
                var wd=Vector3.Transform(way,q);Push(x+Vector3.Transform(near,q),wd,MathF.Min(deep*.6f,.0035f),true,ref xw,ref qw);touched=1;stop=wd;
            }
        }
        grounded=false;
        if(under>-1e5f)for(int k=0;k<8;k++)
        {
            var c=x+Vector3.Transform(new Vector3((k&1)==0?-box.X:box.X,(k&2)==0?-box.Y:box.Y,(k&4)==0?-box.Z:box.Z),q);if(c.Y>=under)continue;
            grounded=true;Push(c,Vector3.UnitY,MathF.Min((under-c.Y)*.5f,.004f),true,ref xw,ref qw);touched=1;stop=Vector3.UnitY;
        }
        v=(x-xw)/h;{var dq=q*Quaternion.Inverse(qw);if(dq.W<0)dq=new(-dq.X,-dq.Y,-dq.Z,-dq.W);w=new Vector3(dq.X,dq.Y,dq.Z)*(2/h);}
        held_=touched>0;
        if(touched>0){float into=Vector3.Dot(v,stop);if(into<0)v-=stop*into;bool on_=now.Way!=null;v*=1-(on_?22:3f)*h;w*=1-(on_?34:5f)*h;}
        if(stiff){var up=on-(World(lugL,size)+World(lugR,size))/2;var o=Vector3.Transform(up,Quaternion.Inverse(q));handle=MathF.Atan2(-o.Y,o.Z);handleBy=0;}
    }

    /// <summary>A handle nobody has: over it falls.</summary>
    void Flop(float h,float size)
    {
        const float most=1.12f;if(handle==0&&handleBy==0)handleBy=.8f;
        handleBy+=MathF.Sin(handle)*(G/(r.Handle[1]*size))*h;handleBy*=1-1.2f*h;handle+=handleBy*h;
        if(MathF.Abs(handle)>most){handle=MathF.Sign(handle)*most;handleBy=MathF.Abs(handleBy)<.6f?0:-handleBy*.28f;}
    }

    void Rope(float h,Vector3 on,Vector3 bar,float round,float arm,float size,bool held,bool down)
    {
        if(n==0)return;
        float piece=whole*size/(n-1),fist=r.Strap[3]>0?.036f*size:0,full=round+.0016f*size;Vector3 l=World(lugL,size),r_=World(lugR,size);var up=held?Unit(Off(Vector3.UnitY,bar),Vector3.UnitY):default;var c=on-up*round;
        float bentL=0,bentR=0;if(held&&arm>0){bentL=Bent(-1,l-c,bar,up,full);bentR=Bent(1,r_-c,bar,up,full);}
        // (what's in the hand, or round the arm: just there)
        float caught=-9;
        bool Pinned(int i,out Vector3 to)
        {
            to=default;if(i==0){to=l;return true;}if(i==n-1){to=r_;return true;}
            if(!held)return false;float s=(i-(n-1)/2f)*piece;int k=s<0?0:1;if(now.Caught!=0&&s*now.Caught>0){if(MathF.Abs(i-caught)<=.5f){to=now.Fist;return true;}if(now.Way!=null&&i>caught==s>0&&MathF.Abs(s)<=now.Way.Far[k][now.Way.Leaves[k]])return false;}if(now.Way is {} way){float far=MathF.Abs(s);if(far>way.Far[k][way.Leaves[k]])return false;to=way.On(k,far);return true;}float d=MathF.Abs(s),bent=k==0?bentL:bentR,b=arm>0?full*bent:0,wide=loop&&arm<=0?piece*.51f:fist+(b-fist)*arm;if(d>wide)return false;
            var a=on+bar*s;if(arm<=0){to=a;return true;}float t=MathF.Min(d/full,bent);var e=c+(bar*((k==0?-1:1)*MathF.Sin(t))+up*MathF.Cos(t))*full;to=Vector3.Lerp(a,e,arm);return true;
        }
        // (a hand on it: whichever link comes to that by itself)
        if(held&&now.Caught!=0){float best=1e9f;for(int i=2;i<n-2;i++){float s=(i-(n-1)/2f)*piece;if(s*now.Caught<=full*1.5f)continue;float reach=MathF.Abs(MathF.Abs(s)-Vector3.Distance(now.Fist,on)*1.04f);if(reach<best){best=reach;caught=i;}}}
        Span<bool> pin=stackalloc bool[n];float keep=1-(down?6f:2.2f)*h;
        for(int i=0;i<n;i++)
        {
            was[i]=at[i];if(pin[i]=Pinned(i,out var to)){at[i]=to;continue;}
            go[i]-=Vector3.UnitY*(G*h);go[i]=Limit(go[i]*keep,9);at[i]+=go[i]*h;
        }
        float bend=r.Strap[3]>0?.05f:.12f;
        for(int k=0;k<5;k++)
        {
            for(int i=1;i<n-1;i++){var off=(at[i-1]+at[i+1])*.5f-at[i];off*=bend;if(!pin[i])at[i]+=off;if(!pin[i-1])at[i-1]-=off*.5f;if(!pin[i+1])at[i+1]-=off*.5f;}
            for(int j=0;j<n-1;j++){int i=(k&1)==0?j:n-2-j;var d=at[i+1]-at[i];float len=d.Length();if(len<1e-6f||pin[i]&&pin[i+1])continue;d*=(len-piece)/len;if(pin[i])at[i+1]-=d;else if(pin[i+1])at[i]+=d;else{at[i]+=d*.5f;at[i+1]-=d*.5f;}}
            if(held&&!loop)continue;
            // (on what it's put down on; not into the bag)
            var back=Quaternion.Inverse(q);var box=half*size+new Vector3(.003f*size);float thick=.0022f*size;
            for(int i=2;i<n-2;i++)
            {
                if(pin[i])continue;
                var own=Vector3.Transform(at[i]-x,back);var room=box-Vector3.Abs(own);
                if(room.X>0&&room.Y>0&&room.Z>0){if(room.Y<=room.X&&room.Y<=room.Z)own.Y=own.Y<0?-box.Y:box.Y;else if(room.X<=room.Z)own.X=own.X<0?-box.X:box.X;else own.Z=own.Z<0?-box.Z:box.Z;at[i]=x+Vector3.Transform(own,q);}
                if(down&&at[i].Y<low[i]+thick){at[i].Y=low[i]+thick;at[i]=Vector3.Lerp(at[i],new(was[i].X,at[i].Y,was[i].Z),.35f);}
            }
        }
        for(int i=0;i<n;i++)go[i]=(at[i]-was[i])/h;
    }

    Vector3 AnchorOf(int i,float size){var a=r.Hangs[i];return a[6]>=0?sat[(int)a[6]]:World(new(a[0],a[1],a[2]),size);}
    /// <summary>Its front there: how far out it is (its own y).</summary>
    float Front(Vector3 p)=>r.Front[0]+r.Front[1]*(p.X*p.X+(p.Z-r.Front[2])*(p.Z-r.Front[2]))+r.Front[3]*p.Z;
    Vector3 OffFront(Vector3 a,float out_,float size)
    {
        var own=mid+Vector3.Transform(a-x,Quaternion.Inverse(q))/size;if(MathF.Abs(own.X)>half.X||own.Z<mid.Z-half.Z||own.Z>mid.Z+half.Z*1.1f)return a;
        float f=Front(own)-out_;if(own.Y<=f)return a;own.Y=f;return World(own,size);
    }
    void Dangle(float h,float size,float floor)
    {
        if(m>0)
        {
            float piece=drape*size/(m-1);var l=World(swagL,size);var e=World(swagR,size);
            for(int i=0;i<m;i++){swas[i]=sat[i];if(i==0){sat[i]=l;continue;}if(i==m-1){sat[i]=e;continue;}sgo[i]-=Vector3.UnitY*(G*h);sgo[i]=Limit(sgo[i]*(1-2.4f*h),9);sat[i]+=sgo[i]*h;}
            for(int k=0;k<4;k++)
            {
                for(int j=0;j<m-1;j++){int i=(k&1)==0?j:m-2-j;var d=sat[i+1]-sat[i];float len=d.Length();if(len<1e-6f)continue;d*=(len-piece)/len;if(i==0)sat[1]-=d;else if(i==m-2)sat[i]+=d;else{sat[i]+=d*.5f;sat[i+1]-=d*.5f;}}
                for(int i=1;i<m-1;i++){sat[i]=OffFront(sat[i],.0042f,size);if(sat[i].Y<floor+.002f)sat[i].Y=floor+.002f;}
            }
            for(int i=0;i<m;i++)sgo[i]=(sat[i]-swas[i])/h;
        }
        for(int i=0;i<r.Hangs.Length;i++)
        {
            var a=AnchorOf(i,size);var spec=r.Hangs[i];float seg=spec[3]*size;bool front=spec[6]>=0||spec[1]<-.02f;
            for(int k=first[i];k<first[i+1];k++)
            {
                hwas[k]=hat[k];hgo[k]-=Vector3.UnitY*(G*h);hgo[k]=Limit(hgo[k]*(1-(floor>-1e5f?3.4f:1.6f)*h),9);hat[k]+=hgo[k]*h;
                for(int z=0;z<2;z++)
                {
                    var d=hat[k]-a;float len=d.Length();hat[k]=len<1e-6f?a-Vector3.UnitY*seg:a+d*(seg/len);
                    hat[k]=front?OffFront(hat[k],spec[6]>=0?.0065f:.0030f,size):OutOf(hat[k],.0050f*size,size);if(hat[k].Y<floor+.003f*size)hat[k].Y=floor+.003f*size;
                }
                hgo[k]=(hat[k]-hwas[k])/h;a=hat[k];
            }
        }
    }
    /// <summary>What hangs beside it: beside it.</summary>
    Vector3 OutOf(Vector3 a,float r_,float size)
    {
        var own=Vector3.Transform(a-x,Quaternion.Inverse(q));var box=half*size+new Vector3(r_);var room=box-Vector3.Abs(own);if(room.X<=0||room.Y<=0||room.Z<=0)return a;
        if(room.X<=room.Y)own.X=own.X<0?-box.X:box.X;else own.Y=own.Y<0?-box.Y:box.Y;return x+Vector3.Transform(own,q);
    }

    /// <summary>Its bones, the prop's own way: as if from that grip, turned so. root: where all of it's off.</summary>
    public void Pose(Span<Part> p,Vector3 root,Vector3 grip,Quaternion turn,float size)
    {
        for(int i=0;i<p.Length;i++)p[i]=Part.Identity;
        var back=Quaternion.Inverse(turn);var g=grip-root;Vector3 Own(Vector3 a)=>r.Anchor+Vector3.Transform(a-g,back)/size;var body=Quaternion.Normalize(back*q);
        p[1]=Part.Map(mid,Own(x),body,Vector3.One);p[0]=p[1];
        if(stiff){var pin=new Vector3(0,0,lugL.Z);p[2]=Part.Map(pin,p[1].Apply(pin),Quaternion.Normalize(body*Quaternion.CreateFromAxisAngle(Vector3.UnitX,handle)),Vector3.One);}
        for(int i=0;i<r.Hangs.Length;i++)
        {
            // (each a little further round towards where the one after it is)
            var spec=r.Hangs[i];var a=Own(AnchorOf(i,size));var rest=spec[6]>=0?Vector3.Zero:new Vector3(spec[0],spec[1],spec[2]);var turnNow=body;int b=(int)spec[4];
            for(int k=first[i];k<first[i+1];k++)
            {
                var e=Own(hat[k]);var way=Unit(e-a,-Vector3.UnitZ);turnNow=Quaternion.Normalize(To(Vector3.Transform(-Vector3.UnitZ,turnNow),way)*turnNow);
                p[b]=Part.Map(rest,a,turnNow,Vector3.One);rest-=Vector3.UnitZ*spec[3];a=e;b++;
            }
        }
        if(m>0)Line(p,sat,m,(int)r.Swag[2],drape/(m-1),Own,Vector3.Transform(Vector3.UnitY,body),default,0,false);
        if(n>0)Line(p,at,n,(int)r.Strap[2],whole/(n-1),Own,Vector3.Transform(Vector3.UnitY,body),Vector3.Transform(Vector3.UnitY,back),low.Length>0&&!hung?1:0,loop);
    }
    /// <summary>A strap's or a chain's: each turned the way it goes on, its flat side as the bag's front is - or as it lies.</summary>
    static void Line(Span<Part> p,Vector3[] at,int n,int first,float piece,Func<Vector3,Vector3> own,Vector3 side,Vector3 up,float lies,bool round)
    {
        Span<Vector3> o=stackalloc Vector3[n];for(int i=0;i<n;i++)o[i]=own(at[i]);var had=side;
        for(int i=0;i<n;i++)
        {
            var way=Unit(Unit(i<n-1?o[i+1]-o[i]:o[i]-o[i-1],Vector3.UnitZ)+Unit(i>0?o[i]-o[i-1]:o[1]-o[0],Vector3.UnitZ),Vector3.UnitZ);
            var s=side;if(lies>0){var flat=Vector3.Cross(up,way);if(Vector3.Dot(flat,had)<0)flat=-flat;float f=flat.Length();s=Vector3.Lerp(side,flat/MathF.Max(f,1e-4f),lies*Math.Clamp((f-.25f)*2,0,1)*Math.Clamp(MathF.Min(i,n-1-i)/3f,0,1));}
            s=Off(s,way);s=s.LengthSquared()<.02f?Off(had,way):s;s=Unit(s,Unit(Off(Vector3.UnitY,way),Vector3.UnitX));had=s;var a=Vector3.Cross(s,way);
            p[first+i]=Part.Map(new(0,0,piece*i),o[i],Quaternion.CreateFromRotationMatrix(new(a.X,a.Y,a.Z,0,s.X,s.Y,s.Z,0,way.X,way.Y,way.Z,0,0,0,0,1)),Vector3.One);
        }
    }
    static Quaternion To(Vector3 a,Vector3 b){float d=Vector3.Dot(a,b);if(d<-.9999f)return Quaternion.CreateFromAxisAngle(Unit(Vector3.Cross(a,MathF.Abs(a.X)<.9f?Vector3.UnitX:Vector3.UnitY),Vector3.UnitY),MathF.PI);var c=Vector3.Cross(a,b);return Quaternion.Normalize(new Quaternion(c,1+d));}
}
