#nullable disable
using System;
using System.Numerics;

namespace SlappyProps;

// A drink that stays level as its glass tips. It's a skin on the glass - 12 rings of 16 points, a bone each - a surface of 12
// rungs, and 15 points round what's wet of the floor. A level plane through the glass where the same drink's under it: at any
// height the glass is wet from its lowest side round to where the plane meets it, so a ring is that much of a circle. The rings
// are where the glass and the plane bend the most.
public sealed class DrinkLevel
{
    public const int Columns=16, Rings=12, First=16, Edge=208, Middle=232, Floor=233, Bones=248;
    readonly PropRig rig;
    readonly float[] z,r;              // the inside, floor to rim
    readonly float full;               // what's in it, full (the same measure as below)
    readonly float[] pz=new float[Most], pr=new float[Most], ph=new float[Most], pw=new float[Most];   // (along what's wet: height, radius, how far round, how much it's bent so far)
    const int Most=200;
    Vector3 lastUp; float lastFill=-1;
    float level;
    public float Level=>level;         // the plane: up . p = level
    public Vector3 Up {get;private set;}=Vector3.UnitZ;

    DrinkLevel(PropRig rig)
    {
        this.rig=rig;z=new float[rig.Inner.Length];r=new float[z.Length];
        for(int i=0;i<z.Length;i++){z[i]=rig.Inner[i][0];r[i]=rig.Inner[i][1];}
        full=Volume(Vector3.UnitZ,rig.MaxFill);
    }
    public static DrinkLevel For(PropRig rig)=>rig.Kind=="drink"&&rig.Inner.Length>1&&rig.Rows.Length>1&&rig.Rows.Length==Rings?new(rig):null;

    float Radius(float at)
    {
        if(at<=z[0])return r[0];
        for(int i=1;i<z.Length;i++)if(at<=z[i])return r[i-1]+(r[i]-r[i-1])*(at-z[i-1])/MathF.Max(z[i]-z[i-1],1e-7f);
        return r[^1];
    }
    // The wall's way out at a height: how far it leans up or down.
    float Lean(float at){const float h=.0012f;float a=MathF.Max(z[0],at-h),b=MathF.Min(z[^1],at+h);return MathF.Atan2(-(Radius(b)-Radius(a)),MathF.Max(b-a,1e-6f));}

    // How much is under a plane (cubic metres, as good as).
    float Volume(Vector3 up,float d)
    {
        float a=MathF.Sqrt(up.X*up.X+up.Y*up.Y),sum=0;
        for(int i=1;i<z.Length;i++)
        {
            float tall=z[i]-z[i-1];
            if(tall<=0)continue;
            // (a slice's middle and its two ends: the plane's edge comes through smoothly)
            float A(float at,float rad)
            {
                if(a<1e-4f){float under=(d-up.Z*at)*MathF.Sign(up.Z==0?1:up.Z);return MathF.PI*rad*rad*Math.Clamp(.5f+under/tall,0,1);}
                float q=Math.Clamp((d-up.Z*at)/a/rad,-1,1);
                return rad*rad*(MathF.PI/2+MathF.Asin(q)+q*MathF.Sqrt(1-q*q));
            }
            float mid=(z[i]+z[i-1])/2,half=(r[i]+r[i-1])/2;
            sum+=a<1e-4f?A(mid,half)*tall:tall/6*(A(z[i-1],r[i-1])+4*A(mid,half)+A(z[i],r[i]));
        }
        return sum;
    }

    /// <summary>An open glass tipped past what it'd hold: its drink's up to the lip and stays there, none of it lost.</summary>
    Vector3 Kept(Vector3 up,float want)
    {
        float over=MathF.Acos(Math.Clamp(up.Z,-1,1));
        var flat=new Vector2(up.X,up.Y);
        if(over<1e-3f||flat.LengthSquared()<1e-9f&&up.Z>0)return up;
        flat=flat.LengthSquared()<1e-9f?Vector2.UnitX:Vector2.Normalize(flat);
        Vector3 At(float by){var (s,c)=MathF.SinCos(by);return new(flat*s,c);}
        bool Holds(float by){var (s,c)=MathF.SinCos(by);return c>0&&Volume(At(by),c*z[^1]-s*r[^1]-.0005f)>=want;}
        if(Holds(over))return up;
        float lo=0,hi=MathF.Min(over,MathF.PI/2);
        for(int i=0;i<13;i++){float mid=(lo+hi)/2;if(Holds(mid))lo=mid;else hi=mid;}
        return At(lo);
    }

    /// <summary>The plane for this much in it and this way up (the glass's own axes).</summary>
    void Solve(Vector3 up,float fill)
    {
        if(rig.Cap.Length==0)up=Kept(up,full*Math.Clamp(fill,0,1));
        float a=MathF.Sqrt(up.X*up.X+up.Y*up.Y),lo=float.MaxValue,hi=float.MinValue;
        for(int i=0;i<z.Length;i++){lo=MathF.Min(lo,up.Z*z[i]-a*r[i]);hi=MathF.Max(hi,up.Z*z[i]+a*r[i]);}
        float want=full*Math.Clamp(fill,0,1);
        // (an open glass: no higher than the lowest of its lip)
        if(rig.Cap.Length==0)hi=MathF.Min(hi,MathF.Max(lo,up.Z*z[^1]-a*r[^1]-.0004f));
        for(int i=0;i<20;i++){float mid=(lo+hi)/2;if(Volume(up,mid)<want)lo=mid;else hi=mid;}
        level=(lo+hi)/2;Up=up;
    }

    /// <summary>The glass's wet stretch, that way round (heights) - none: where it'd first get wet.</summary>
    (float From,float To,bool Wet) Stretch(float angle)
    {
        float lean=Up.X*MathF.Cos(angle)+Up.Y*MathF.Sin(angle);
        float best=-1,from=0,to=0,least=float.MaxValue,leastAt=z[0],start=float.NaN;
        float F(int i)=>Up.Z*z[i]+lean*r[i]-level;
        float was=F(0);
        if(was<0)start=z[0];
        for(int i=0;i<z.Length;i++)
        {
            float f=F(i);
            if(f<least){least=f;leastAt=z[i];}
            if(i>0&&was<0!=f<0)
            {
                float c=z[i-1]+(z[i]-z[i-1])*(was/(was-f));
                if(f<0)start=c;
                else{if(c-start>best){best=c-start;from=start;to=c;}start=float.NaN;}
            }
            was=f;
        }
        if(!float.IsNaN(start)&&z[^1]-start>best){best=z[^1]-start;from=start;to=z[^1];}
        return best<0?(leastAt,leastAt,false):(from,to,true);
    }

    // What's wet, from its lowest height to its highest: how far round at each, and where it bends. False: nothing.
    bool Along(float plane,bool surface,out int count)
    {
        count=0;
        float slant=MathF.Max(MathF.Sqrt(Up.X*Up.X+Up.Y*Up.Y),1e-3f),out_=surface?0:rig.Shell;   // (the skin's: outside the glass)
        float Low(int i)=>Up.Z*z[i]-slant*(r[i]+out_)-plane;
        float High(int i)=>Up.Z*z[i]+slant*(r[i]+out_)-plane;
        // (its longest stretch: two pools of it - the bigger)
        float best=0,from=0,to=0,start=float.NaN;
        for(int i=0;i<z.Length;i++)
        {
            float f=Low(i),was=i>0?Low(i-1):f;
            if(i==0){if(f<0)start=z[0];continue;}
            if(was<0==f<0)continue;
            float at=z[i-1]+(z[i]-z[i-1])*(was/(was-f));
            if(f<0)start=at;else{if(at-start>best){best=at-start;from=start;to=at;}start=float.NaN;}
        }
        if(!float.IsNaN(start)&&z[^1]-start>best){best=z[^1]-start;from=start;to=z[^1];}
        if(best<=1e-6f)return false;
        // (where it's not all the way round)
        float partFrom=float.NaN,partTo=0,partBest=0,part=High0(from)>0?from:float.NaN;
        float High0(float at)=>Up.Z*at+slant*(Radius(at)+out_)-plane;
        for(int i=1;i<z.Length;i++)
        {
            float a=High(i-1),b=High(i);
            if(a<0==b<0)continue;
            float at=z[i-1]+(z[i]-z[i-1])*(a/(a-b));
            if(at<=from||at>=to)continue;
            if(b<0){if(!float.IsNaN(part)&&at-part>partBest){partBest=at-part;partFrom=part;partTo=at;}part=float.NaN;}
            else part=at;
        }
        if(!float.IsNaN(part)&&to-part>=partBest){partBest=to-part;partFrom=part;partTo=to;}
        bool any=!float.IsNaN(partFrom)&&partBest>0;
        if(surface&&!any)return false;
        const int fine=64;
        int n=0;
        void Add(float at)
        {
            if(n>0&&at<=pz[n-1])return;
            float rad=Radius(at)+out_,q=(Up.Z*at-plane)/(slant*MathF.Max(rad,1e-5f));
            pz[n]=at;pr[n]=rad;ph[n]=MathF.Acos(Math.Clamp(q,-1,1));n++;
        }
        float lo=surface?partFrom:from,hi=surface?partTo:to;
        int g=0;
        void Grid(float until){while(g<z.Length&&z[g]<until){if(z[g]>lo)Add(z[g]);g++;}}
        if(any)
        {
            if(!surface){Add(from);Grid(partFrom);}
            for(int i=0;i<=fine;i++)
            {
                float at=partFrom+partBest*(.5f-.5f*MathF.Cos(MathF.PI*i/fine));
                if(partBest>.004f)Grid(at);else while(g<z.Length&&z[g]<at)g++;
                Add(at);
            }
        }
        else Add(from);
        Grid(hi);Add(hi);
        count=n;
        if(n<2){pz[1]=pz[0];pr[1]=pr[0];ph[1]=ph[0];count=2;pw[0]=0;pw[1]=1;return true;}
        // (how much it bends: round the glass's edge of it, and up the glass's own side)
        float narrow=surface?1:MathF.Min(1,partBest/.004f);
        Vector3 Point(int i){var (s,c)=MathF.SinCos(ph[i]);return new(pr[i]*c,pr[i]*s,pz[i]);}
        Vector3 lastWay=default,at0=Point(0);Vector2 lastSide=default;float lastLong=0;
        pw[0]=0;
        Span<float> bend=stackalloc float[Most];
        for(int i=1;i<n;i++)
        {
            var at1=Point(i);var step=at1-at0;float len=step.Length();
            var side=new Vector2(pr[i]-pr[i-1],pz[i]-pz[i-1]);float sideLen=side.Length();
            float gain=.5f*(sideLen+narrow*(len-sideLen));
            if(len>1e-8f)
            {
                step/=len;if(sideLen>1e-8f)side/=sideLen;else side=lastSide;
                if(i>1&&lastLong>0)
                {
                    float mean=(len+lastLong)/2;
                    float turned=MathF.Acos(Math.Clamp(Vector3.Dot(step,lastWay),-1,1)),bent=MathF.Acos(Math.Clamp(Vector2.Dot(side,lastSide),-1,1));
                    // (bent inwards, a neck on its shoulder: straight across there would be outside the glass)
                    if(lastSide.X*side.Y-lastSide.Y*side.X<0)bent*=3.5f;
                    bend[i-1]=narrow*MathF.Sqrt(turned*mean)+(surface?0:MathF.Sqrt(bent*mean));
                }
                lastWay=step;lastSide=side;lastLong=len;
            }
            pw[i]=gain;at0=at1;
        }
        for(int i=1;i<n;i++)pw[i]=pw[i-1]+pw[i]+(bend[i-1]+bend[i])/2;
        if(pw[n-1]<=0)for(int i=0;i<n;i++)pw[i]=i;
        // (a ring just where it stops being all the way round, and where it's that again)
        breakA=breakB=0;
        if(!surface&&any)for(int i=1;i<n-1;i++){if(pz[i]==partFrom)breakA=i;else if(pz[i]==partTo)breakB=i;}
        return true;
    }
    int breakA,breakB;
    /// <summary>How far along a ring is (as `pw` has it): shared out evenly, one of them on each break.</summary>
    void Shares(int count,Span<float> want)
    {
        float all=pw[count-1];
        Span<int> at=stackalloc int[4];Span<float> of=stackalloc float[4];
        int n=1;at[0]=0;of[0]=0;
        foreach(int b in stackalloc[]{breakA,breakB})if(b>0)
        {
            int ring=Math.Clamp((int)MathF.Round(pw[b]/all*(Rings-1)),at[n-1]+1,Rings-2);
            at[n]=ring;of[n++]=pw[b];
        }
        at[n]=Rings-1;of[n++]=all;
        for(int s=1;s<n;s++)for(int j=at[s-1];j<=at[s];j++)want[j]=of[s-1]+(of[s]-of[s-1])*(j-at[s-1])/MathF.Max(at[s]-at[s-1],1);
    }
    (float Z,float R,float Round) Ring(int count,float want,ref int i)
    {
        while(i<count-2&&pw[i+1]<want)i++;
        float t=Math.Clamp((want-pw[i])/MathF.Max(pw[i+1]-pw[i],1e-9f),0,1);
        float at=pz[i]+(pz[i+1]-pz[i])*t;
        return (at,Radius(at),ph[i]+(ph[i+1]-ph[i])*t);
    }
    const float Under=.0006f;                                   // (the skin's edge: under the surface's)
    static Quaternion Spin(float angle)=>Quaternion.CreateFromAxisAngle(Vector3.UnitZ,angle);

    /// <summary>Each bone's part (16 on). True: something's changed.</summary>
    public bool Pose(Span<Part> parts,Vector3 up,float fill)
    {
        if(!float.IsFinite(up.LengthSquared())||up.LengthSquared()<.5f)up=Vector3.UnitZ;
        up=Vector3.Normalize(up);
        if(MathF.Abs(fill-lastFill)<1e-5f&&Vector3.DistanceSquared(up,lastUp)<1e-9f)return false;
        (lastUp,lastFill)=(up,fill);
        var gone=new Vector3(.0001f);
        var end=new Vector3(0,0,z[0]);
        parts[Middle]=Part.Map(end,end,Quaternion.Identity,gone);
        if(fill>0){Solve(up,fill);if(Volume(Up,level)<.004f*full)fill=0;}   // (next to nothing in it: none to see)
        int count=0;
        if(fill<=0||!Along(level-Under,false,out count))
        {
            for(int i=0;i<Columns*Rings;i++)parts[First+i]=Part.Map(SkinRest(i/Rings,i%Rings),end,Quaternion.Identity,gone);
            for(int i=0;i<24;i++)parts[Edge+i]=Part.Map(TopRest(i),end,Quaternion.Identity,gone);
            for(int i=0;i<Bones-Floor;i++)parts[Floor+i]=Part.Map(FloorRest(i),end,Quaternion.Identity,gone);
            return true;
        }
        up=Up;   // (as it's kept)
        float slant=MathF.Sqrt(up.X*up.X+up.Y*up.Y),low=slant<1e-6f?0:MathF.Atan2(-up.Y,-up.X);
        int near=0;
        Span<float> want=stackalloc float[Rings];
        Shares(count,want);
        for(int j=0;j<Rings;j++)
        {
            var (at,rad,round)=Ring(count,want[j],ref near);
            // (what's between two bones is as far out of line as a circle there would have it)
            float bulge=(rad+rig.Shell)/(Radius(rig.Rows[j])+rig.Shell)*round*round/(.97f*MathF.PI*.97f*MathF.PI);
            // (turned as the wall is there: how it's lit)
            var lean=Quaternion.CreateFromAxisAngle(Vector3.UnitY,Lean(rig.Rows[j])-Lean(at));
            for(int k=0;k<Columns;k++)
            {
                float way=low+round*(2f*k/(Columns-1)-1);
                var (s,c)=MathF.SinCos(way);
                parts[First+k*Rings+j]=Part.Map(SkinRest(k,j),new((rad+rig.Shell)*c,(rad+rig.Shell)*s,at),Spin(way)*lean*Spin(-SkinRound(k)),new(bulge));
            }
        }
        // (its surface: across from side to side, the highest of it first)
        bool top=Along(level,true,out count);
        var axis=Vector3.Cross(Vector3.UnitZ,up);
        var turn=(axis.LengthSquared()<1e-10f?up.Z<0?Quaternion.CreateFromAxisAngle(Vector3.UnitX,MathF.PI):Quaternion.Identity:Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis),MathF.Acos(Math.Clamp(up.Z,-1,1))))*Spin(low);
        near=0;
        for(int j=0;j<12;j++)
        {
            if(!top){parts[Edge+j]=Part.Map(TopRest(j),end,Quaternion.Identity,gone);parts[Edge+12+j]=Part.Map(TopRest(12+j),end,Quaternion.Identity,gone);continue;}
            var (at,rad,round)=Ring(count,pw[count-1]*j/11,ref near);
            for(int g=0;g<2;g++)
            {
                var (s,c)=MathF.SinCos(low+(g==0?round:-round));
                parts[Edge+12*g+j]=Part.Map(TopRest(12*g+j),new((rad-.0003f)*c,(rad-.0003f)*s,at),turn,Vector3.One);
            }
        }
        // (the floor, seen from below: round where it's wet, straight across where the drink ends)
        float clear=level-up.Z*z[0];
        float half=slant<1e-4f?(clear>0?MathF.PI:0):MathF.PI-MathF.Acos(Math.Clamp(clear/(slant*r[0]),-1,1));
        for(int i=0;i<Bones-Floor;i++)
        {
            var (s,c)=MathF.SinCos(low+half*(i/7f-1));
            float share=half/(.9f*MathF.PI);
            parts[Floor+i]=Part.Map(FloorRest(i),new((r[0]-.0002f)*c,(r[0]-.0002f)*s,z[0]-.0012f),Spin(low+half*(i/7f-1)-MathF.Tau*.9f*i/14),new(share*share));
        }
        return true;
    }
    // (where the model has them: set2.py's drink_skin, drink_top, drink_floor)
    static float SkinRound(int k)=>(2f*k/(Columns-1)-1)*.97f*MathF.PI;
    public Vector3 SkinRest(int k,int j){var (s,c)=MathF.SinCos(SkinRound(k));float q=Radius(rig.Rows[j])+rig.Shell;return new(q*c,q*s,rig.Rows[j]);}
    public Vector3 TopRest(int i){var (s,c)=MathF.SinCos(MathF.PI-MathF.PI*(i%12+.5f)/12);float q=Radius(rig.MaxFill)-.0003f;return new(q*c,i<12?q*s:-q*s,rig.MaxFill);}
    public Vector3 FloorRest(int i){var (s,c)=MathF.SinCos(MathF.Tau*.9f*i/14);return new((r[0]-.0002f)*c,(r[0]-.0002f)*s,z[0]-.0012f);}

    /// <summary>How high the drink's up a wall, that way round (a bubble's end).</summary>
    public float TopAt(float angle)
    {
        var (_,to,wet)=Stretch(angle);
        return wet?to:z[0];
    }
}

// The drink's own weight: which way is up to it, a moment behind the glass, and past it, and back.
public struct Slosh
{
    Vector3 lean,go,was,speed,push;
    bool known;
    const float Rate=11.5f, Damp=.17f, Most=.42f;
    public Vector3 Up=>Vector3.Normalize(new Vector3(lean.X,1,lean.Z));
    public void Step(Vector3 at,float dt)
    {
        if(!float.IsFinite(at.LengthSquared()))return;
        if(!known||dt<=0||Vector3.DistanceSquared(at,was)>.36f){if(!known||dt>0){lean=go=speed=push=default;was=at;known=true;}return;}
        dt=MathF.Min(dt,.1f);
        // (the glass's own shove, evened out: an arm's animation comes in little jerks)
        var now=(at-was)/dt;was=at;
        float even=1-MathF.Exp(-dt*22);
        var before=speed;speed=Vector3.Lerp(speed,now,even);
        push=Vector3.Lerp(push,(speed-before)/dt,1-MathF.Exp(-dt*16));
        var want=new Vector3(push.X,0,push.Z)/9.8f*.8f;
        if(want.Length()>.55f)want=Vector3.Normalize(want)*.55f;
        for(float left=dt;left>0;)
        {
            float t=MathF.Min(left,1/240f);left-=t;
            go+=((want-lean)*(Rate*Rate)-go*(2*Damp*Rate))*t;
            lean+=go*t;
        }
        if(lean.Length()>Most){lean=Vector3.Normalize(lean)*Most;go*=.6f;}
        if(!float.IsFinite(lean.LengthSquared()+go.LengthSquared()))lean=go=speed=push=default;
    }
}
