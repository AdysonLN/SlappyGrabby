#nullable disable
using System;
using System.Buffers.Binary;
using System.Numerics;
using GrabbySlappy;

namespace SlappyProps;

/// <summary>The pattern poured on a coffee.</summary>
public enum Art { None, Heart, Leaf, Tulip }

/// <summary>How a drink and all that's on it is coloured (linear light). What its two tables of colours are written from.</summary>
public struct DrinkPaint
{
    public Vector3 Top;                    // the surface
    public Vector3[] Rings;                // the drink on the glass, at each of its twelve rings
    public Art Art;public Vector3 Milk;    // the pattern, and what it's poured with
    public Vector3 Drizzle;                // over the cream (as the cream: none)
    public Vector3 Cream,Fluff;
    public Vector3 StrawA,StrawB,Slice,Rind,Paper;
    public static readonly Vector3 White=new(.956f,.905f,.80f);
    /// <summary>Another than that one, by more than so much somewhere (as the eye has it).</summary>
    public readonly bool Off(in DrinkPaint o,float by)
    {
        static float D(Vector3 a,Vector3 b){static Vector3 S(Vector3 c)=>new(MathF.Sqrt(MathF.Max(c.X,0)),MathF.Sqrt(MathF.Max(c.Y,0)),MathF.Sqrt(MathF.Max(c.Z,0)));return Vector3.Distance(S(a),S(b));}
        if(Art!=o.Art||D(Top,o.Top)>by||D(Drizzle,o.Drizzle)>by||D(StrawB,o.StrawB)>by||D(Slice,o.Slice)>by||D(Milk,o.Milk)>by)return true;
        for(int i=0;i<12;i++)if(D(Rings[i],o.Rings[i])>by)return true;
        return false;
    }
    public static DrinkPaint Plain(Vector3 liquid)
    {
        var p=new DrinkPaint{Top=liquid,Rings=new Vector3[12],Milk=new(.86f,.74f,.56f),Cream=White,Drizzle=White,Fluff=new(.98f,.955f,.90f),StrawA=new(.90f,.86f,.80f),StrawB=new(.58f,.021f,.045f),Slice=new(.90f,.555f,.031f),Rind=new(.86f,.46f,.012f),Paper=new(.76f,.08f,.19f)};
        Array.Fill(p.Rings,liquid);return p;
    }
}

/// <summary>What's on a drink, besides what's shown or not: froth and its colour, a pattern, the colours of the rest. Hot: it steams.</summary>
public readonly record struct DrinkDress(float Froth,Vector3 Foam,Art Art,Vector3 Slice,Vector3 Drizzle,Vector3 Straw,bool Hot)
{
    public static readonly DrinkDress Usual=new(0,new(.86f,.74f,.56f),Art.None,new(.90f,.555f,.031f),DrinkPaint.White,new(.58f,.021f,.045f),false);
    public void On(ref DrinkPaint p)
    {
        (p.Art,p.Drizzle,p.StrawB,p.Slice,p.Paper)=(Art,Drizzle,Straw,Slice,Straw);p.Rind=new(MathF.Max(Slice.X*.92f,.01f),Slice.Y*.82f,Slice.Z*.5f);
    }
}

/// <summary>Writes liquid gradient, foam, latte art, and garnish colors into a drink prop's material color tables.</summary>
public static class DrinkTables
{
    // (set5.py's SK: which pair of rows is between which two rings)
    static readonly int[] Between={1,4,5,6,7,8,9,10,11,12,13};
    static void Put(Span<byte> table,int row,Vector3 c){for(int i=0;i<3;i++)BinaryPrimitives.WriteHalfLittleEndian(table[(64*row+2*i)..],(Half)(i==0?c.X:i==1?c.Y:c.Z));}
    static void Pair(Span<byte> table,int pair,Vector3 a,Vector3 b){Put(table,2*pair,a);Put(table,2*pair+1,b);}
    static bool Has(PropRig rig,string what)=>Array.IndexOf(rig.Tops,what)>=0;
    /// <summary>Both of a drink's materials have a table of 32 rows, 64 bytes each. solid: the second one's.</summary>
    public static void Write(Span<byte> table,PropRig rig,bool solid,in DrinkPaint p)
    {
        if(rig.Can)return;
        if(!solid)
        {
            if(rig.Strips==0){if(rig.Solid==0)Pair(table,1,p.Top,p.Top);return;}
            for(int i=0;i<Between.Length;i++)Pair(table,Between[i],p.Rings[i],p.Rings[i+1]);
            return;
        }
        if(Has(rig,"art"))
        {
            // eight pairs: a dot in the heart, the leaf, the tulip, or any two or all of them. The one that's on is milk, the rest coffee
            int on=p.Art==Art.None?0:1<<((int)p.Art-1);
            for(int i=0;i<8;i++){var c=(i&on)!=0?p.Milk:p.Top;Pair(table,1+i,c,c*((i&on)!=0?.93f:.74f));}
        }
        else Pair(table,1,p.Top,p.Top);
        if(rig.Tops.Length==0&&rig.Straw.Length==0)return;
        if(rig.Straw.Length>0)Pair(table,11,p.StrawA,p.StrawB);
        if(Has(rig,"cream"))Pair(table,9,p.Cream,p.Drizzle);
        if(Has(rig,"fluff"))Pair(table,13,p.Fluff,p.Fluff);
        if(Has(rig,"wheel")||Has(rig,"inside")){Put(table,4,p.Slice);Pair(table,3,p.Rind,p.Rind*.62f);}
        if(Has(rig,"umbrella"))Put(table,9,p.Paper);
    }

    /// <summary>What's in a glass, painted: layers where they are, froth on top of it. heights: filled in with how high each ring is
    /// (Heights below). froth: how thick, metres.</summary>
    internal static void Fill(ref DrinkPaint p,PropRig rig,RpMix mix,ReadOnlySpan<float> heights,float level,float froth,Vector3 foam)
    {
        static Vector3 L(Vector3 s)=>new(MathF.Pow(MathF.Max(s.X,0),2.2f),MathF.Pow(MathF.Max(s.Y,0),2.2f),MathF.Pow(MathF.Max(s.Z,0),2.2f));
        float all=MathF.Max(Under(rig,level),1e-9f);
        for(int i=0;i<12;i++)
        {
            var c=L(mix.Colour(Math.Clamp(Under(rig,heights[i])/all,0,1)));
            if(froth>.0005f){float t=Math.Clamp((heights[i]-(level-froth*1.25f))/(froth*.5f),0,1);c=Vector3.Lerp(c,foam,t*t*(3-2*t));}
            p.Rings[i]=c;
        }
        p.Top=froth>.0005f?foam:L(mix.Colour(1));
    }
    // (how much is under a height, the glass standing)
    static float Under(PropRig rig,float at)
    {
        float sum=0;var b=rig.Inner;
        for(int i=1;i<b.Length;i++)
        {
            float tall=b[i][0]-b[i-1][0],h=Math.Clamp(at-b[i-1][0],0,tall);if(tall<=0||h<=0)continue;
            float r0=b[i-1][1],r1=r0+(b[i][1]-r0)*h/tall;sum+=h*(r0*r0+r0*r1+r1*r1);
        }
        return sum;
    }
    /// <summary>How high up the drink each of its rings is now, as the glass would hold it standing. (Each ring's one colour all round: tipped far over, layers go with the glass.)</summary>
    public static void Heights(ReadOnlySpan<Part> parts,DrinkLevel drink,PropRig rig,Span<float> to)
    {
        // along the world's up, from the lowest of the drink to its surface
        var up=drink.Up;float low=float.MaxValue;Span<float> mean=stackalloc float[12];
        for(int j=0;j<12;j++)
        {
            float sum=0;
            for(int k=2;k<14;k+=3){float h=Vector3.Dot(up,parts[DrinkLevel.First+k*12+j].Apply(drink.SkinRest(k,j)));sum+=h/4;low=MathF.Min(low,h);}
            mean[j]=sum;
        }
        float floor=rig.Inner[0][0],stands=Standing(rig,drink,out var tall);
        for(int j=0;j<12;j++)to[j]=floor+Math.Clamp((mean[j]-low)/MathF.Max(drink.Level-low,1e-4f),0,1)*tall;
        _=stands;
    }
    static float Standing(PropRig rig,DrinkLevel drink,out float tall){float z=rig.Surface(drink.Fill).z;tall=MathF.Max(z-rig.Inner[0][0],1e-4f);return z;}
}
