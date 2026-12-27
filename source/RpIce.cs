#nullable disable
using System;
using System.Numerics;

namespace SlappyProps;

// Ice in a glass: each cube's a bone. It floats with a tenth of it out, pushes the others and the glass, tips with the drink and
// turns a little; as the drink goes down so does it, and lies on the bottom of an empty one. Only to look at: nothing's synced.
public sealed class GlassIce
{
    public const int First=2, Most=6;
    struct Cube {public Vector3 Rest,At,Go;public Quaternion Turn;public Vector3 Spin;public float Half;}
    readonly Cube[] cubes;readonly float[][] inner;readonly float floor,rim,sinks;
    /// <summary>One's just knocked on the glass or another: how hard (metres a second) - 0: none. For a clink.</summary>
    public float Clink {get;private set;}
    public int Count => cubes.Length;
    GlassIce(PropRig rig)
    {
        inner=rig.Inner;floor=inner[0][0];rim=inner[^1][0];cubes=new Cube[Math.Min(rig.Ice.Length,Most)];sinks=rig.Floats>0?rig.Floats:.9f;
        for(int i=0;i<cubes.Length;i++){var q=rig.Ice[i];cubes[i]=new(){Rest=new(q[0],q[1],q[2]),At=new(q[0],q[1],q[2]),Half=q[3],Turn=Quaternion.Identity};}
    }
    public static GlassIce For(PropRig rig)=>rig.Ice.Length>0&&rig.Inner.Length>1?new(rig):null;
    float Radius(float at)
    {
        if(at<=inner[0][0])return inner[0][1];
        for(int i=1;i<inner.Length;i++)if(at<=inner[i][0])return inner[i-1][1]+(inner[i][1]-inner[i-1][1])*(at-inner[i-1][0])/MathF.Max(inner[i][0]-inner[i-1][0],1e-7f);
        return inner[^1][1];
    }

    /// <summary>A moment on. up: the world's up in the glass's own axes; surface, level: the drink's plane (DrinkLevel's Up and
    /// Level); wet: there's any; shove: how the glass is speeding up, its own axes, its own size (metres a second, a second).</summary>
    public void Step(Vector3 up,Vector3 surface,float level,bool wet,Vector3 shove,float dt)
    {
        Clink=0;
        if(!(dt>0)||!float.IsFinite(up.LengthSquared()+surface.LengthSquared()+shove.LengthSquared()+level))return;
        if(dt>.25f){Settle(up,surface,level,wet);return;}
        if(shove.Length()>25)shove*=25/shove.Length();
        int n=Math.Max(1,(int)MathF.Ceiling(dt*240));float t=dt/n;
        for(int k=0;k<n;k++)Once(up,surface,level,wet,shove,t);
    }
    /// <summary>Where they'd end up (just taken in hand, or a long moment gone by).</summary>
    public void Settle(Vector3 up,Vector3 surface,float level,bool wet){for(int i=0;i<360;i++)Once(up,surface,level,wet,default,1/240f);Clink=0;}

    void Once(Vector3 up,Vector3 surface,float level,bool wet,Vector3 shove,float t)
    {
        const float heavy=9.8f;
        for(int i=0;i<cubes.Length;i++)
        {
            ref var c=ref cubes[i];
            // how much of it's under: a cube's floats with nine tenths
            float deep=wet?Math.Clamp((level-Vector3.Dot(surface,c.At)+c.Half)/(2*c.Half),0,1):0;
            var push=up*(heavy*(deep/sinks-1))-shove*(1-deep);
            c.Go+=push*t;c.Go*=MathF.Exp(-t*(1.2f+7.5f*deep));
            c.At+=c.Go*t;
            // it lies flat on the drink, as near as it's turned: the side that's nearest up goes up
            var want=deep>.05f?surface:up;
            Vector3 best=default;float most=-2;
            for(int a=0;a<6;a++){var axis=(a>>1)switch{0=>Vector3.UnitX,1=>Vector3.UnitY,_=>Vector3.UnitZ}*((a&1)==0?1:-1);var w=Vector3.Transform(axis,c.Turn);float d=Vector3.Dot(w,want);if(d>most){most=d;best=w;}}
            c.Spin+=(Vector3.Cross(best,want)*(deep>.05f?60:90)-c.Spin*(6+5*deep))*t;
            if(c.Spin.LengthSquared()>1e-10f)c.Turn=Quaternion.Normalize(Quaternion.Concatenate(c.Turn,Quaternion.CreateFromAxisAngle(Vector3.Normalize(c.Spin),c.Spin.Length()*t)));
        }
        // out of each other, out of the glass: a few goes, so a stack of them holds
        for(int go=0;go<3;go++)
        {
            for(int i=0;i<cubes.Length;i++)for(int j=i+1;j<cubes.Length;j++)
            {
                ref var a=ref cubes[i];ref var b=ref cubes[j];
                var d=b.At-a.At;float long_=d.Length();
                if(long_<1e-6f){d=new(1e-4f,0,1e-4f);long_=d.Length();}
                d/=long_;
                float room=Support(a,d)+Support(b,-d)-long_;
                if(room<=0)continue;
                a.At-=d*(room*.5f);b.At+=d*(room*.5f);
                float into=Vector3.Dot(b.Go-a.Go,d);
                if(into<0){Clink=MathF.Max(Clink,-into);a.Go+=d*(into*.6f);b.Go-=d*(into*.6f);}
            }
            for(int i=0;i<cubes.Length;i++)
            {
                ref var c=ref cubes[i];
                var x=Vector3.Transform(Vector3.UnitX,c.Turn)*c.Half;var y=Vector3.Transform(Vector3.UnitY,c.Turn)*c.Half;var z=Vector3.Transform(Vector3.UnitZ,c.Turn)*c.Half;
                Vector2 side=default;float worst=0,low=float.MaxValue,high=float.MinValue;
                for(int k=0;k<8;k++)
                {
                    // (its corners are rounded: a little in from the sharp ones)
                    var p=c.At+((k&1)==0?x:-x)*.88f+((k&2)==0?y:-y)*.88f+((k&4)==0?z:-z)*.88f;
                    low=MathF.Min(low,p.Z);high=MathF.Max(high,p.Z);
                    float r=MathF.Sqrt(p.X*p.X+p.Y*p.Y),over=r-(Radius(p.Z)-.0007f);
                    if(over>worst&&r>1e-6f){worst=over;side=new Vector2(p.X,p.Y)/r;}
                }
                if(worst>0)
                {
                    c.At-=new Vector3(side*worst,0);
                    float into=c.Go.X*side.X+c.Go.Y*side.Y;
                    if(into>0){Clink=MathF.Max(Clink,into);c.Go-=new Vector3(side*(into*1.25f),0);}
                }
                if(low<floor+.0006f){c.At.Z+=floor+.0006f-low;if(c.Go.Z<0){Clink=MathF.Max(Clink,-c.Go.Z);c.Go.Z*=-.15f;}c.Go.X*=.97f;c.Go.Y*=.97f;}
                // (never out over the lip: there's no ice on the floor)
                if(high>rim+c.Half*.6f){c.At.Z-=high-rim-c.Half*.6f;c.Go.Z=MathF.Min(c.Go.Z,0);}
            }
        }
    }
    static float Support(in Cube c,Vector3 way)
    {
        var w=Vector3.Transform(way,Quaternion.Conjugate(c.Turn));
        // (between a ball's and a box's: its corners are round)
        return c.Half*(.25f+.75f*(MathF.Abs(w.X)+MathF.Abs(w.Y)+MathF.Abs(w.Z)));
    }
    /// <summary>Into the drink's parts, bones 2 on.</summary>
    public void Pose(Span<Part> parts)
    {
        for(int i=0;i<cubes.Length;i++)parts[First+i]=Part.Map(cubes[i].Rest,cubes[i].At,cubes[i].Turn,Vector3.One);
    }
    /// <summary>...none of it to be seen (a neat one).</summary>
    public static void Hide(Span<Part> parts,PropRig rig)
    {
        if(rig.Inner.Length<2)return;
        for(int i=0;i<Math.Min(rig.Ice.Length,Most);i++){var q=rig.Ice[i];parts[First+i]=Part.Map(new(q[0],q[1],q[2]),new(0,0,rig.Inner[0][0]),Quaternion.Identity,new(.0001f));}
    }
    public (Vector3 At,Quaternion Turn,float Half) this[int i]=>(cubes[i].At,cubes[i].Turn,cubes[i].Half);
}
