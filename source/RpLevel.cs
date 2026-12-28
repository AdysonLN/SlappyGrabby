#nullable disable
using System;
using System.Numerics;
using System.Runtime.Intrinsics;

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
    readonly BoxedGlass box;           // (a bottle that isn't round: how - null: round)
    readonly float[] e;                // how far out it goes towards the lowest side, at each of those (round: r)
    readonly float full;               // what's in it, full (the same measure as below)
    readonly float[] pz=new float[Most], pr=new float[Most], ph=new float[Most], pc=new float[Most], pw=new float[Most];   // (along what's wet: height, radius, how far round and the cosine of that, how much it's bent so far)
    const int Most=200;
    readonly float[] mid,half;         // (each slice's middle: how high, how far out)
    readonly Vector3[] skinAt=new Vector3[Columns*Rings], topAt=new Vector3[24], floorAt=new Vector3[Bones-Floor];   // (where the model has each bone)
    readonly Quaternion[] skinBack=new Quaternion[Columns];
    readonly float[] rowOut=new float[Rings], rowLean=new float[Rings];
    readonly float[] sinA=new float[Columns],cosA=new float[Columns],sinB=new float[Columns],cosB=new float[Columns];
    static readonly float[] Fine=new float[65],Share=new float[Columns];   // (points close together at the ends; how far round a column is, -1 to 1)
    static DrinkLevel(){for(int i=0;i<=64;i++)Fine[i]=.5f-.5f*MathF.Cos(MathF.PI*i/64);for(int k=0;k<Columns;k++)Share[k]=2f*k/(Columns-1)-1;}
    Vector3 lastUp; float lastFill=-1;
    float level;
    public float Level=>level;         // the plane: up . p = level
    public float Fill=>MathF.Max(lastFill,0);
    public Vector3 Up {get;private set;}=Vector3.UnitZ;

    DrinkLevel(PropRig rig)
    {
        this.rig=rig;z=new float[rig.Inner.Length];r=new float[z.Length];
        for(int i=0;i<z.Length;i++){z[i]=rig.Inner[i][0];r[i]=rig.Inner[i][1];}
        box=BoxedGlass.For(rig,z,r);e=box==null?r:(float[])r.Clone();
        mid=new float[z.Length];half=new float[z.Length];
        for(int i=1;i<z.Length;i++){mid[i]=(z[i]+z[i-1])/2;half[i]=(r[i]+r[i-1])/2;}
        full=Volume(Vector3.UnitZ,rig.MaxFill);
        for(int k=0;k<Columns;k++){skinBack[k]=Spin(-SkinRound(k));for(int j=0;j<Rings;j++)skinAt[k*Rings+j]=SkinRest(k,j);}
        for(int j=0;j<Rings;j++){rowOut[j]=Radius(rig.Rows[j])+rig.Shell;rowLean[j]=Lean(rig.Rows[j]);}
        for(int i=0;i<24;i++)topAt[i]=TopRest(i);
        for(int i=0;i<floorAt.Length;i++)floorAt[i]=FloorRest(i);
    }
    public static DrinkLevel For(PropRig rig)=>rig.Kind=="drink"&&rig.Inner.Length>1&&rig.Rows.Length>1&&rig.Rows.Length==Rings?new(rig):null;

    float Radius(float at)=>Between(r,at);
    float Between(float[] of,float at)
    {
        if(at<=z[0])return of[0];
        if(at>z[^1])return of[^1];
        // (the first that's no lower)
        int a=0,b=z.Length-1;
        while(b-a>1){int m=(a+b)>>1;if(z[m]<at)a=m;else b=m;}
        return of[b-1]+(of[b]-of[b-1])*(at-z[b-1])/MathF.Max(z[b]-z[b-1],1e-7f);
    }
    // The wall's way out at a height: how far it leans up or down.
    float Lean(float at){const float h=.0012f;float a=MathF.Max(z[0],at-h),b=MathF.Min(z[^1],at+h);return MathF.Atan2(-(Radius(b)-Radius(a)),MathF.Max(b-a,1e-6f));}

    // How much is under a plane (cubic metres, as good as).
    float Volume(Vector3 up,float d)=>Volume(up,d,out _);
    /// <param name="grows">How much more for each metre the plane goes up.</param>
    float Volume(Vector3 up,float d,out float grows)
    {
        grows=0;
        if(box!=null)return box.Volume(up,d,out grows);
        float a=MathF.Sqrt(up.X*up.X+up.Y*up.Y),sum=0,more=0;
        if(a<1e-4f)
        {
            float way=MathF.Sign(up.Z==0?1:up.Z);
            for(int i=1;i<z.Length;i++)
            {
                float tall=z[i]-z[i-1];
                if(tall<=0)continue;
                float area=MathF.PI*half[i]*half[i],part=.5f+(d-up.Z*mid[i])*way/tall;
                sum+=area*Math.Clamp(part,0,1)*tall;
                if(part>0&&part<1)more+=area;
            }
            grows=more;return sum;
        }
        // (a slice's middle and its two ends: the plane's edge comes through smoothly. Its far end is the next one's near end)
        static float A(float above,float a,float rad,ref float chord)
        {
            float q=above/a/rad;
            if(q<=-1){chord=0;return 0;}
            if(q>=1){chord=0;return rad*rad*MathF.PI;}
            float s=MathF.Sqrt(1-q*q);
            chord=rad*s;
            return rad*rad*(MathF.PI/2+MathF.Asin(q)+q*s);
        }
        float c0=0,c1=0,c2=0,last=A(d-up.Z*z[0],a,r[0],ref c0);
        for(int i=1;i<z.Length;i++)
        {
            float tall=z[i]-z[i-1],here=A(d-up.Z*z[i],a,r[i],ref c2);
            if(tall>0){sum+=tall/6*(last+4*A(d-up.Z*mid[i],a,half[i],ref c1)+here);more+=tall/6*(c0+4*c1+c2);}
            last=here;c0=c2;
        }
        grows=2*more/a;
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
        // (how much less than that it'd hold, tipped so: the way between the two it's just enough at)
        float Short(float by){var (s,c)=MathF.SinCos(by);return want-(c>0?Volume(At(by),c*z[^1]-s*r[^1]-.0005f):0);}
        float lo=0,hi=MathF.Min(over,MathF.PI/2),a0=Short(0),a1=Short(hi);
        if(a0>0)return At(0);
        for(int i=0,was=0;i<26&&hi-lo>2e-5f;i++)
        {
            float at=i>8?(lo+hi)/2:Math.Clamp(hi-a1*(hi-lo)/(a1-a0),lo+(hi-lo)*.02f,hi-(hi-lo)*.02f),v=Short(at);
            if(v>0){hi=at;a1=v;if(was>0)a0/=2;was=1;}else{lo=at;a0=v;if(was<0)a1/=2;was=-1;if(v>-full*2e-6f)break;}
        }
        return At(lo);
    }

    /// <summary>The plane for this much in it and this way up (the glass's own axes).</summary>
    void Solve(Vector3 up,float fill)
    {
        if(rig.Cap.Length==0)up=Kept(up,full*Math.Clamp(fill,0,1));
        float a=MathF.Sqrt(up.X*up.X+up.Y*up.Y),lo=float.MaxValue,hi=float.MinValue;
        box?.Reach(MathF.Atan2(-up.Y,-up.X),z,r,e);
        for(int i=0;i<z.Length;i++){lo=MathF.Min(lo,up.Z*z[i]-a*e[i]);hi=MathF.Max(hi,up.Z*z[i]+a*e[i]);}
        float want=full*Math.Clamp(fill,0,1);
        // (an open glass: no higher than the lowest of its lip)
        if(rig.Cap.Length==0)hi=MathF.Min(hi,MathF.Max(lo,up.Z*z[^1]-a*r[^1]-.0004f));
        // (from where it was: that's nearly there, and how fast it fills says how far off)
        float guess=level>lo&&level<hi?level:(lo+hi)/2;
        for(int i=0;i<24;i++)
        {
            float v=Volume(up,guess,out var grows)-want;
            if(v>0)hi=guess;else lo=guess;
            if(MathF.Abs(v)<=full*1e-6f||hi-lo<2e-7f)break;
            float next=grows>0?guess-v/grows:float.NaN,step=MathF.Abs(next-guess);
            if(!(next>lo&&next<hi))next=(lo+hi)/2;else if(step<1e-7f){guess=next;break;}
            guess=next;
        }
        level=guess;Up=up;
        return;
    }

    /// <summary>The glass's wet stretch, that way round (heights) - none: where it'd first get wet.</summary>
    (float From,float To,bool Wet) Stretch(float angle)
    {
        float lean=Up.X*MathF.Cos(angle)+Up.Y*MathF.Sin(angle);
        float best=-1,from=0,to=0,least=float.MaxValue,leastAt=z[0],start=float.NaN;
        float F(int i)=>Up.Z*z[i]+lean*r[i]*(box?.Scale(z[i],angle)??1)-level;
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
        // (how far out towards the lowest side, and the highest: a box is the same both ways)
        float Out(float at)=>box==null?Radius(at)+out_:Between(e,at)*(1+out_/Radius(at));
        float Low(int i)=>Up.Z*z[i]-slant*(box==null?r[i]+out_:e[i]*(1+out_/r[i]))-plane;
        float High(int i)=>Up.Z*z[i]+slant*(box==null?r[i]+out_:e[i]*(1+out_/r[i]))-plane;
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
        float High0(float at)=>Up.Z*at+slant*Out(at)-plane;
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
            float rad=Out(at),q=(Up.Z*at-plane)/(slant*MathF.Max(rad,1e-5f));
            pz[n]=at;pr[n]=rad;pc[n]=Math.Clamp(q,-1,1);ph[n]=q<=-1?MathF.PI:q>=1?0:MathF.Acos(q);n++;
        }
        float lo=surface?partFrom:from,hi=surface?partTo:to;
        int g=0;
        void Grid(float until){while(g<z.Length&&z[g]<until){if(z[g]>lo)Add(z[g]);g++;}}
        if(any)
        {
            if(!surface){Add(from);Grid(partFrom);}
            for(int i=0;i<=fine;i++)
            {
                float at=partFrom+partBest*Fine[i];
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
        Vector3 Point(int i){float c=pc[i];return new(pr[i]*c,pr[i]*MathF.Sqrt(MathF.Max(0,1-c*c)),pz[i]);}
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
                    float turned=Turned(Vector3.DistanceSquared(step,lastWay)),bent=Turned(Vector2.DistanceSquared(side,lastSide));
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
    /// <summary>The angle between two ways, by how far apart they are (squared) a metre along.</summary>
    static float Turned(float apart)=>apart<.2f?MathF.Sqrt(apart)*(1+apart*(1/24f+apart*(3/640f+apart*(5/7168f)))):MathF.Acos(Math.Clamp(1-apart/2,-1,1));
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
            for(int i=0;i<Columns*Rings;i++)parts[First+i]=Part.Map(skinAt[i],end,Quaternion.Identity,gone);
            for(int i=0;i<24;i++)parts[Edge+i]=Part.Map(topAt[i],end,Quaternion.Identity,gone);
            for(int i=0;i<Bones-Floor;i++)parts[Floor+i]=Part.Map(floorAt[i],end,Quaternion.Identity,gone);
            return true;
        }
        up=Up;   // (as it's kept)
        float slant=MathF.Sqrt(up.X*up.X+up.Y*up.Y),low=slant<1e-6f?0:MathF.Atan2(-up.Y,-up.X);
        int near=0;
        Span<float> want=stackalloc float[Rings];
        Shares(count,want);
        int first=box?.FirstColumn(low)??0;
        for(int j=0;j<Rings;j++)
        {
            var (at,rad,round)=Ring(count,want[j],ref near);
            // (what's between two bones is as far out of line as a circle there would have it)
            float bulge=(rad+rig.Shell)/rowOut[j]*round*round/(.97f*MathF.PI*.97f*MathF.PI);
            // (turned as the wall is there: how it's lit)
            var lean=Quaternion.CreateFromAxisAngle(Vector3.UnitY,rowLean[j]-Lean(at));
            if(box!=null)
            {
                // (from where it's wet on the one side round to the other, always at the same spots on the corners: nothing's cut across)
                at=box.Dip(at,pz[count/2],h=>Radius(h)+rig.Shell,low,MathF.Max(slant,1e-3f),up.Z,level-Under);
                float side=Radius(at)+rig.Shell;
                var (a0,a1)=box.Wet(at,side,low,MathF.Max(slant,1e-3f),up.Z,level-Under);
                for(int k=0;k<Columns;k++)
                {
                    float way=box.Column(at,k,first,a0,a1),faces=box.Faces(at,way),out_=side*box.Scale(at,way);
                    var (s,c)=MathF.SinCos(way);
                    parts[First+k*Rings+j]=Part.Map(skinAt[k*Rings+j],new(out_*c,out_*s,at),Spin(faces)*lean*skinBack[k],new(.05f));
                }
                continue;
            }
            // (Spin(way)*lean*skinBack[k], written out: half of low, and of how far round it goes there less - and more - than the model has it)
            var (sinLean,cosLean)=(lean.Y,lean.W);
            float outer=rad+rig.Shell;
            for(int k=0;k<Columns;k+=8)
            {
                var u=Vector256.LoadUnsafe(ref Share[k]);
                var (sa,ca)=Vector256.SinCos(Vector256.Create(low/2)+u*((round-.97f*MathF.PI)/2));
                var (sb,cb)=Vector256.SinCos(Vector256.Create(low/2)+u*((round+.97f*MathF.PI)/2));
                sa.CopyTo(sinA,k);ca.CopyTo(cosA,k);sb.CopyTo(sinB,k);cb.CopyTo(cosB,k);
            }
            for(int k=0;k<Columns;k++)
            {
                float s=sinA[k]*cosB[k]+cosA[k]*sinB[k],c=cosA[k]*cosB[k]-sinA[k]*sinB[k];
                var turned=new Quaternion(-sinLean*sinB[k],sinLean*cosB[k],cosLean*sinA[k],cosLean*cosA[k]);
                parts[First+k*Rings+j]=Part.Map(skinAt[k*Rings+j],new(outer*c,outer*s,at),turned,new(bulge));
            }
        }
        // (its surface: across from side to side, the highest of it first)
        bool top=Along(level,true,out count);
        var axis=Vector3.Cross(Vector3.UnitZ,up);
        var turn=(axis.LengthSquared()<1e-10f?up.Z<0?Quaternion.CreateFromAxisAngle(Vector3.UnitX,MathF.PI):Quaternion.Identity:Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis),MathF.Acos(Math.Clamp(up.Z,-1,1))))*Spin(low);
        near=0;
        for(int j=0;j<12;j++)
        {
            if(!top){parts[Edge+j]=Part.Map(topAt[j],end,Quaternion.Identity,gone);parts[Edge+12+j]=Part.Map(topAt[12+j],end,Quaternion.Identity,gone);continue;}
            var (at,rad,round)=Ring(count,pw[count-1]*j/11,ref near);
            if(box!=null)
            {
                // (a hair in from its two ends: against a flat side it's as wide as that from the start)
                float hair=(pz[count-1]-pz[0])*.012f;at=Math.Clamp(at,pz[0]+hair,pz[count-1]-hair);
                at=box.Dip(at,(pz[0]+pz[count-1])/2,h=>Radius(h)-.0003f,low,MathF.Max(slant,1e-3f),up.Z,level);float side=Radius(at)-.0003f;var (a0,a1)=box.Wet(at,side,low,MathF.Max(slant,1e-3f),up.Z,level);
                for(int g=0;g<2;g++)
                {
                    float way=g==0?a1:a0,out_=side*box.Scale(at,way);var (s,c)=MathF.SinCos(way);
                    parts[Edge+12*g+j]=Part.Map(topAt[12*g+j],new(out_*c,out_*s,at),turn,Vector3.One);
                }
                continue;
            }
            for(int g=0;g<2;g++)
            {
                var (s,c)=MathF.SinCos(low+(g==0?round:-round));
                parts[Edge+12*g+j]=Part.Map(topAt[12*g+j],new((rad-.0003f)*c,(rad-.0003f)*s,at),turn,Vector3.One);
            }
        }
        // (the floor, seen from below: round where it's wet, straight across where the drink ends)
        float clear=level-up.Z*z[0];
        float half=slant<1e-4f?(clear>0?MathF.PI:0):MathF.PI-MathF.Acos(Math.Clamp(clear/(slant*r[0]),-1,1));
        if(box!=null)
        {
            float side=r[0]-.0002f;var (a0,a1)=box.Wet(z[0],side,low,MathF.Max(slant,1e-3f),up.Z,level);
            bool wet=Up.Z*z[0]-slant*e[0]<level;
            for(int i=0;i<Bones-Floor;i++)
            {
                float way=box.At(z[0],float.Lerp(box.Share(z[0],a0),box.Share(z[0],a1),i/14f)),out_=side*box.Scale(z[0],way);
                var (s,c)=MathF.SinCos(way);
                parts[Floor+i]=wet?Part.Map(floorAt[i],new(out_*c,out_*s,z[0]-.0012f),Quaternion.Identity,new(.05f)):Part.Map(floorAt[i],end,Quaternion.Identity,gone);
            }
            return true;
        }
        for(int i=0;i<Bones-Floor;i++)
        {
            var (s,c)=MathF.SinCos(low+half*(i/7f-1));
            float share=half/(.9f*MathF.PI);
            parts[Floor+i]=Part.Map(floorAt[i],new((r[0]-.0002f)*c,(r[0]-.0002f)*s,z[0]-.0012f),Spin(low+half*(i/7f-1)-MathF.Tau*.9f*i/14),new(share*share));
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

// A bottle that's a box with rounded corners up to its shoulders and round at its neck: its profile's radius is half its narrow
// side, and this is how much further out it goes than that, each way round (set4.py's Cross).
public sealed class BoxedGlass
{
    const int Fine=256, Sides=40;
    readonly float hx,hy,rc,z0,z1,narrow;
    readonly float[] share=new float[Fine+1];                       // (from -pi: how much of it's behind you - mostly how much it's turned)
    readonly float[] faces=new float[Fine+1];                       // (which way its side looks there)
    readonly float[] z,r;readonly Vector2[][] slice;                // (its inside, cut across)
    readonly float[] whole,widest;                                  // (all of each slice, and how far out it goes)
    readonly float[] neckSpot=new float[16],bodySpot=new float[16]; // (the sixteen spots, on something round and on the box)
    public static BoxedGlass For(PropRig rig,float[] z,float[] r)=>rig.Cross.Length==5&&rig.Cap.Length>0?new(rig.Cross,z,r):null;
    BoxedGlass(float[] c,float[] z,float[] r)
    {
        (hx,hy,rc,z0,z1)=(c[0],c[1],c[2],c[3],c[4]);narrow=MathF.Min(hx,hy);
        Vector2 P(double a){float q=Box((float)a);return new(q*(float)Math.Cos(a),q*(float)Math.Sin(a));}
        double step=Math.Tau/Fine;var turn=new double[Fine];var run=new double[Fine];double turned=0,length=0;
        for(int i=0;i<=Fine;i++)
        {
            double a=-Math.PI+step*i;var way=P(a+step/2)-P(a-step/2);
            float f=MathF.Atan2(way.Y,way.X)-MathF.PI/2;
            f+=MathF.Tau*MathF.Round(((float)a-f)/MathF.Tau);faces[i]=f;
            if(i==0)continue;
            turned+=turn[i-1]=Math.Max(0,faces[i]-faces[i-1]);length+=run[i-1]=Vector2.Distance(P(a),P(a-step));
        }
        share[0]=-MathF.PI;double at=0;
        for(int i=0;i<Fine;i++){at+=.80*turn[i]/turned+.20*run[i]/length;share[i+1]=(float)(at*Math.Tau-Math.PI);}
        // (how much is in it: cut across at evenly spaced heights)
        const int n=40;this.z=new float[n];this.r=new float[n];slice=new Vector2[n][];
        for(int i=0,j=1;i<n;i++)
        {
            float h=z[0]+(z[^1]-z[0])*i/(n-1);while(j<z.Length-1&&z[j]<h)j++;
            this.z[i]=h;this.r[i]=r[j-1]+(r[j]-r[j-1])*Math.Clamp((h-z[j-1])/MathF.Max(z[j]-z[j-1],1e-7f),0,1);slice[i]=new Vector2[Sides];
            for(int k=0;k<Sides;k++){float a=At(h,MathF.Tau*(k+.5f)/Sides-MathF.PI),q=this.r[i]*Scale(h,a);slice[i][k]=new(q*MathF.Cos(a),q*MathF.Sin(a));}
        }
        whole=new float[n];widest=new float[n];
        for(int i=0;i<n;i++)
        {
            whole[i]=Area(slice[i],Vector2.Zero,-1,out _);
            for(int k=0;k<Sides;k++)widest[i]=MathF.Max(widest[i],slice[i][k].Length());
        }
        for(int m=0;m<16;m++)(neckSpot[m],bodySpot[m])=(Spot(m,false),Spot(m,true));
    }
    float Box(float a)
    {
        float c=MathF.Max(MathF.Abs(MathF.Cos(a)),1e-6f),s=MathF.Max(MathF.Abs(MathF.Sin(a)),1e-6f),cx=hx-rc,cy=hy-rc;
        if(hx*s/c<=cy)return hx/c;
        if(hy*c/s<=cx)return hy/s;
        float d=c*cx+s*cy;return d+MathF.Sqrt(MathF.Max(0,rc*rc-(cx*cx+cy*cy)+d*d));
    }
    float Much(float at){float t=Math.Clamp((at-z0)/(z1-z0),0,1);return 1-t*t*(3-2*t);}
    /// <summary>How much further out than its profile, at a height, that way round.</summary>
    public float Scale(float at,float a){float w=Much(at);return w<=0?1:1+(Box(a)/narrow-1)*w;}
    static float Look(float[] of,float a)
    {
        float turns=MathF.Floor((a+MathF.PI)/MathF.Tau),u=(a+MathF.PI-turns*MathF.Tau)/MathF.Tau*Fine;
        int i=Math.Clamp((int)u,0,Fine-1);return of[i]+(of[i+1]-of[i])*(u-i)+turns*MathF.Tau;
    }
    public float Share(float at,float a)=>float.Lerp(a,Look(share,a),Much(at));
    public float Faces(float at,float a)=>float.Lerp(a,Look(faces,a),Much(at));
    /// <summary>The way round with that much behind it.</summary>
    public float At(float at,float want)
    {
        // (never far from as much as it turns: a third of a turn either way has it)
        float much=Much(at);
        if(much<=0)return want;
        if(much>=1)
        {
            float turns=MathF.Floor((want+MathF.PI)/MathF.Tau),u=want-turns*MathF.Tau;int a=0,b=Fine;
            while(b-a>1){int m=(a+b)/2;if(share[m]<=u)a=m;else b=m;}
            return MathF.Tau*(a+(u-share[a])/MathF.Max(share[b]-share[a],1e-7f))/Fine-MathF.PI+turns*MathF.Tau;
        }
        float lo=want-1.2f,hi=want+1.2f;
        for(int i=0;i<13;i++){float mid=(lo+hi)/2;if(Share(at,mid)<want)lo=mid;else hi=mid;}
        return (lo+hi)/2;
    }
    // Sixteen spots round it, four to a corner: where its side looks 0, 30, 60 and 90 degrees round that corner.
    static float Looks(int m){int k=(int)MathF.Floor(m/4f);return MathF.PI/2*k+MathF.PI/6*(m-4*k);}
    float Spot(int m,bool boxed)
    {
        int k=(int)MathF.Floor(m/4f),i=m-4*k;
        float f=Looks(m);
        if(!boxed)return f+(i==0?.05f:i==3?-.05f:0);
        var (s,c)=MathF.SinCos(f);var (qs,qc)=MathF.SinCos(MathF.PI/2*k+MathF.PI/4);
        float body=MathF.Atan2(MathF.CopySign(hy-rc,qs)+rc*s,MathF.CopySign(hx-rc,qc)+rc*c);return f+MathF.IEEERemainder(body-f,MathF.Tau);
    }
    float Spot(float at,int m)
    {
        int turns=(int)MathF.Floor(m/16f);m-=16*turns;
        return float.Lerp(neckSpot[m],bodySpot[m],Much(at))+turns*MathF.Tau;
    }
    /// <summary>The first of the drink's columns: the spot nearest the side that's highest, so that's where it opens.</summary>
    public int FirstColumn(float low)
    {
        float from=(low-MathF.PI)/(MathF.PI/6);int n=(int)MathF.Round(from),k=(int)MathF.Floor(n/3f),i=n-3*k;
        return 4*k+i-(i==0&&from<n-1e-3f?1:0);              // (a flat side's two ends look the same way: the one it's nearer)
    }
    /// <summary>Which way round a column is at a height, wet from there to there.</summary>
    public float Column(float at,int k,int first,float from,float to)
    {
        float a=Spot(at,first+k);
        if(to-from>MathF.Tau-1e-3f)return a;
        return k==0?from:k==15?to:Math.Clamp(a,from,to);
    }
    /// <summary>How far out it goes that way at each height (a corner's worth, if that's further than straight ahead).</summary>
    public void Reach(float way,float[] z,float[] r,float[] into){for(int i=0;i<into.Length;i++)into[i]=r[i]*Furthest(z[i],way).Out;}
    /// <summary>The spot at that height that's furthest along a way: where, and how far for a radius of one.</summary>
    (float Way,float Out) Furthest(float at,float way)
    {
        float much=Much(at);
        if(much<=0)return (way,1);
        var (s,c)=MathF.SinCos(way);
        // (all box: its corner's middle that way, and its corner's own round on from there)
        float x=MathF.CopySign(hx-rc,c)+rc*c,y=MathF.CopySign(hy-rc,s)+rc*s,corner=way+MathF.IEEERemainder(MathF.Atan2(y,x)-way,MathF.Tau);
        if(much>=1)return (corner,(x*c+y*s)/narrow);
        // (part of the way to round: between there and straight ahead)
        float where=way,best=-1;
        for(int i=0;i<=6;i++){float a=way+(corner-way)*(i*1.15f/6),q=Scale(at,a)*MathF.Cos(a-way);if(q>best){best=q;where=a;}}
        float step=MathF.Abs(corner-way)*(1.15f/6)+.01f,lo=where-step,hi=where+step;
        // (closing in on the highest: one more look each time)
        const float g=.618034f;
        float m0=hi-(hi-lo)*g,m1=lo+(hi-lo)*g,f0=Scale(at,m0)*MathF.Cos(m0-way),f1=Scale(at,m1)*MathF.Cos(m1-way);
        for(int i=0;i<6;i++)
        {
            if(f0<f1){lo=m0;m0=m1;f0=f1;m1=lo+(hi-lo)*g;f1=Scale(at,m1)*MathF.Cos(m1-way);}
            else{hi=m1;m1=m0;f1=f0;m0=hi-(hi-lo)*g;f0=Scale(at,m0)*MathF.Cos(m0-way);}
        }
        where=(lo+hi)/2;return (where,Scale(at,where)*MathF.Cos(where-way));
    }
    /// <summary>What's wet of it at a height: from this way round to that. (low: which way's the lowest)</summary>
    public (float From,float To) Wet(float at,float radius,float low,float slant,float rise,float plane)
    {
        float need=(rise*at-plane)/MathF.Max(slant*radius,1e-7f);        // (wet: further along `low` than this)
        float Along(float a)=>Scale(at,a)*MathF.Cos(a-low);
        var (deep,most)=Furthest(at,low);
        if(most<=need)return (deep,deep);
        var (high,least)=Furthest(at,low+MathF.PI);
        while(high<deep)high+=MathF.Tau;while(high-MathF.Tau>deep)high-=MathF.Tau;
        if(-least>=need)return (high-MathF.Tau,high);
        float Edge(float wet,float dry,float fWet,float fDry)
        {
            // (a straight line between the two says where, near enough to look there next)
            for(int i=0,was=0;i<18&&MathF.Abs(dry-wet)>1.2e-5f;i++)
            {
                float t=fWet-fDry>1e-9f?Math.Clamp(fWet/(fWet-fDry),.01f,.99f):.5f;if(i>7)t=.5f;
                float mid=wet+(dry-wet)*t,f=Along(mid)-need;
                if(f>0){wet=mid;fWet=f;if(was>0)fDry/=2;was=1;}else{dry=mid;fDry=f;if(was<0)fWet/=2;was=-1;}
                if(MathF.Abs(f)<2e-6f)return mid;
            }
            return (wet+dry)/2;
        }
        return (Edge(deep,high-MathF.Tau,most-need,-least-need),Edge(deep,high,most-need,-least-need));
    }
    /// <summary>That height - or, if it's dry there, the nearest to it on the way to another that isn't. (Where the plane only just
    /// touches a shoulder, a hair up or down is a long way along.)</summary>
    public float Dip(float at,float other,Func<float,float> radius,float low,float slant,float rise,float plane)
    {
        bool Dry(float h)=>rise*h-slant*radius(h)*Furthest(h,low).Out>=plane;
        if(!Dry(at)||Dry(other))return at;
        for(int i=0;i<10;i++){float mid=(at+other)/2;if(Dry(mid))at=mid;else other=mid;}
        return other;
    }
    /// <summary>How much of it's under a plane - and how much more for each metre that goes up.</summary>
    public float Volume(Vector3 up,float d,out float grows)
    {
        float sum=0,last=0,cut=0,flat=MathF.Sqrt(up.X*up.X+up.Y*up.Y);grows=0;
        for(int i=0;i<z.Length;i++)
        {
            float a,across=0;
            if(flat<1e-4f)
            {
                // (upright: the one it's in only in part)
                a=whole[i];
                if(i>0)
                {
                    float tall=z[i]-z[i-1],t=Math.Clamp((up.Z<0?z[i]+d:d-z[i-1])/tall,0,1);
                    sum+=tall*t*(up.Z<0?a+(last-a)*t/2:last+(a-last)*t/2);
                    if(t>0&&t<1)grows+=up.Z<0?a+(last-a)*t:last+(a-last)*t;
                }
            }
            else
            {
                // (all of it under, or none: seen by how far out it goes)
                float most=d-up.Z*z[i],out_=widest[i]*flat;
                a=most>=out_?whole[i]:most<=-out_?0:Area(slice[i],new(up.X,up.Y),most,out across);
                if(i>0){float tall=z[i]-z[i-1];sum+=(last+a)/2*tall;grows+=(cut+across)/2*tall/flat;}
            }
            last=a;cut=across;
        }
        return sum;
    }
    // (a polygon's part on one side of a line, and how long the line is across it)
    static float Area(Vector2[] p,Vector2 n,float most,out float across)
    {
        across=0;
        if(n==Vector2.Zero){float all=0;for(int i=0;i<p.Length;i++){var a=p[i];var b=p[i+1<p.Length?i+1:0];all+=a.X*b.Y-a.Y*b.X;}return all/2;}
        float sum=0,fa=p[0].X*n.X+p[0].Y*n.Y-most;Vector2 at=p[0],into=default,out_=default;int cuts=0;
        for(int i=0;i<p.Length;i++)
        {
            var b=p[i+1<p.Length?i+1:0];float fb=b.X*n.X+b.Y*n.Y-most;
            if(fa<=0&&fb<=0)sum+=at.X*b.Y-at.Y*b.X;
            else if(fa<=0!=fb<=0)
            {
                float t=fa/(fa-fb);var c=at+(b-at)*t;cuts++;
                if(fa<=0){sum+=at.X*c.Y-at.Y*c.X;out_=c;}else{sum+=c.X*b.Y-c.Y*b.X;into=c;}
            }
            at=b;fa=fb;
        }
        if(cuts<2)return sum/2;
        across=Vector2.Distance(out_,into);
        return (sum+out_.X*into.Y-out_.Y*into.X)/2;
    }
}

// The drink's own weight: which way is up to it, a moment behind the glass, and past it, and back.
public struct Slosh
{
    Vector3 lean,go,was,speed,push;
    bool known;
    const float Rate=11.5f, Damp=.17f, Most=.42f;
    public Vector3 Up=>Vector3.Normalize(new Vector3(lean.X,1,lean.Z));
    public Vector3 Push=>push;         // how the glass is speeding up (metres a second, a second)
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
