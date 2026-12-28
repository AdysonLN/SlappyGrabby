#nullable disable
using System;
using System.Numerics;

namespace SlappyProps;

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
