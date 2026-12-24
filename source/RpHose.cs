#nullable disable
using System;
using System.Numerics;

namespace SlappyProps;

// A hookah's hose: from the mouthpiece in somebody's hand to where it goes into the hookah, hanging between the two, lying on whatever's under it.
// Worked out by each screen for itself: nobody's told anything of it but whose hand it's in.
public sealed class HoseRope
{
    public const int Bones=248;
    readonly int n;readonly float long_,from;                    // (how many, how long it is, how far down the mouthpiece it starts)
    readonly Vector3[] at,was;readonly float[] floor,low;bool set;float left,still;int looks;
    /// <summary>How far between its ends it goes at all (its own metres).</summary>
    public float Longest=>long_*.985f;
    public ReadOnlySpan<Vector3> Points=>at;
    public HoseRope(PropRig rig){n=(int)rig.Chain[0];from=rig.Chain[1];long_=rig.Chain[2];at=new Vector3[n];was=new Vector3[n];floor=new float[n];low=new float[n];}
    public void Forget()=>set=false;
    /// <summary>A moment on. Both ends as they are now - where, and which way it goes on from there. ground: how high what's under a spot is.</summary>
    public void Step(float dt,Vector3 a,Vector3 aWay,Vector3 b,Vector3 bWay,float size,Func<Vector3,float> ground)
    {
        float whole=long_*size,piece=whole/(n-1),thick=.0070f*size;
        if(!set||Vector3.Distance(at[0],a)>1||!float.IsFinite(at[n/2].LengthSquared()))
        {
            // (just taken: hanging already)
            float gap=Vector3.Distance(a,b),sag=MathF.Sqrt(MathF.Max(0,whole*whole-gap*gap))*.42f;
            for(int i=0;i<n;i++){float t=i/(n-1f);at[i]=Vector3.Lerp(a,b,t)-Vector3.UnitY*(sag*4*t*(1-t));floor[i]=ground(at[i]+Vector3.UnitY*.25f)+thick;at[i].Y=MathF.Max(at[i].Y,floor[i]);low[i]=floor[i];was[i]=at[i];}
            set=true;left=0;for(int k=0;k<120;k++)Move(1/120f,a,aWay,b,bWay,piece,thick,.90f);
            for(int i=0;i<n;i++)was[i]=at[i];
        }
        // (what's under it: a few spots a frame, each in its turn)
        // (nobody moving it: it comes to rest, and lies as it lies)
        still=Vector3.Distance(at[0],a)+Vector3.Distance(at[n-1],b)>.010f*size*MathF.Max(dt*60,.2f)*.25f?MathF.Max(0,still-dt*3):MathF.Min(still+dt,4);
        if(still<3)for(int k=0;k<4;k++){looks=(looks+7)%n;float under=ground(at[looks]+Vector3.UnitY*.12f)+thick;
            // (beside a table, well under its top: it hangs there. In between the two it went up and down for good)
            if(under<floor[looks]+.03f||at[looks].Y>under-.035f)floor[looks]=under;}
        left+=Math.Clamp(dt,0,.1f);const float h=1/120f;int steps=Math.Min((int)(left/h),12);left-=steps*h;if(steps==12)left=0;
        Vector3 a0=at[0],b0=at[n-1];
        for(int k=1;k<=steps;k++){float t=k/(float)steps;Move(h,Vector3.Lerp(a0,a,t),aWay,Vector3.Lerp(b0,b,t),bWay,piece,thick,.988f-.10f*Math.Clamp(still-1,0,1));}
        // (between two moments of it: what's by the hand goes with that)
        if(steps==0){at[1]+=a-a0;at[2]+=(a-a0)*.6f;at[3]+=(a-a0)*.3f;}
        at[0]=a;at[n-1]=b;
    }
    void Move(float h,Vector3 a,Vector3 aWay,Vector3 b,Vector3 bWay,float piece,float thick,float keep)
    {
        for(int i=1;i<n-1;i++){var v=(at[i]-was[i])*keep;was[i]=at[i];if(v.Length()>.03f)v*=.03f/v.Length();at[i]+=v-Vector3.UnitY*(9.8f*h*h);
            // (come in under an edge: up onto it bit by bit, not there at once)
            low[i]=floor[i]>low[i]?MathF.Min(floor[i],MathF.Max(low[i],at[i].Y)+.45f*h):floor[i];}
        for(int round=0;round<14;round++)
        {
            at[0]=a;at[n-1]=b;at[1]=a+aWay*piece;at[n-2]=b+bWay*piece;
            // (it doesn't kink: one's not far off the middle of those next to it)
            for(int i=1;i<n-1;i++){var off=(at[i-1]+at[i+1])*.5f-at[i];at[i]+=off*.16f;at[i-1]-=off*.08f*(i>1?1:0);at[i+1]-=off*.08f*(i<n-2?1:0);}
            for(int i=0;i<n-1;i++)Tie(i,i+1,piece);for(int i=n-2;i>=0;i--)Tie(i,i+1,piece);
            for(int i=2;i<n-2;i++)if(at[i].Y<low[i]){at[i].Y=low[i];was[i]=Vector3.Lerp(was[i],at[i],.25f);}
        }
        at[0]=a;at[n-1]=b;
    }
    void Tie(int i,int j,float piece)
    {
        var d=at[j]-at[i];float l=d.Length();if(l<1e-6f)return;
        bool fi=i<=1,fj=j>=n-2;if(fi&&fj)return;
        var off=d*((l-piece)/l);if(fi)at[j]-=off;else if(fj)at[i]+=off;else{at[i]+=off*.5f;at[j]-=off*.5f;}
    }
    /// <summary>Its bones, the prop's own way (as if from its rest: laid out straight behind the mouthpiece).</summary>
    public void Pose(Span<Part> p,PropRig rig,Vector3 grip,Quaternion turn,float size)
    {
        for(int i=0;i<p.Length;i++)p[i]=Part.Identity;
        var back=Quaternion.Inverse(turn);float piece=long_/(n-1);
        Vector3 Own(Vector3 w)=>rig.Anchor+Vector3.Transform(w-grip,back)/size;
        var way=Vector3.UnitZ;var spun=Quaternion.Identity;
        for(int i=0;i<n;i++)
        {
            var next=i<n-1?Own(at[i+1])-Own(at[i]):Own(at[i])-Own(at[i-1]);var last=i>0?Own(at[i])-Own(at[i-1]):next;
            var to=Vector3.Normalize(next.LengthSquared()+last.LengthSquared()<1e-10f?way:Vector3.Normalize(next)+Vector3.Normalize(last)+way*1e-4f);
            var by=Vector3.Cross(way,to);float w=1+Vector3.Dot(way,to);if(w>1e-4f)spun=Quaternion.Normalize(new Quaternion(by,w)*spun);way=to;
            p[2+i]=Part.Map(new(0,0,from+piece*i),Own(at[i]),spun,Vector3.One);
        }
    }
}
