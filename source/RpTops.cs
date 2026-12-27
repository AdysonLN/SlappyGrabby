#nullable disable
using System;
using System.Numerics;

namespace SlappyProps;

/// <summary>What's on a drink, or in it. Kept as one number: that's all a pair has to be told.</summary>
[Flags] public enum Top { None = 0, Straw = 1, Cream = 2, Cherry = 4, Mint = 8, Umbrella = 16, Salt = 32, Garnish = 64, Slices = 128, Fluff = 256, Pearls = 512, Stick = 1024, Ice = 2048, Lid = 4096 }

// Toppings are parts of the glass itself, a bone each: shown or shrunk to nothing. They ride the drink - down with it as it's drunk,
// leaning a little as it's tipped. Ice and marshmallows float by themselves (RpIce.cs).
public static class GlassTops
{
    const int StrawAt=8, CreamAt=9, CherryAt=10, SprigAt=11, SaucerAt=12, ExtraAt=13, GarnishAt=14, RimAt=15;
    static bool Has(PropRig rig,string what)=>Array.IndexOf(rig.Tops,what)>=0;
    /// <summary>What a glass can have.</summary>
    public static Top Can(PropRig rig)
    {
        var t=Top.None;
        if(rig.Straw.Length>0)t|=Top.Straw;
        if(Has(rig,"cream"))t|=Top.Cream;
        if(Has(rig,"cherry"))t|=Top.Cherry;
        if(Has(rig,"mint"))t|=Top.Mint;
        if(Has(rig,"umbrella"))t|=Top.Umbrella;
        if(Has(rig,"salt"))t|=Top.Salt;
        if(Has(rig,"wheel")||rig.Garnish.Length>0)t|=Top.Garnish;
        if(Has(rig,"inside"))t|=Top.Slices;
        if(Has(rig,"fluff"))t|=Top.Fluff;else if(rig.Ice.Length>0)t|=Top.Ice;
        if(Has(rig,"pearls"))t|=Top.Pearls|Top.Lid;
        if(Has(rig,"stick"))t|=Top.Stick;
        return t;
    }
    /// <summary>What floats in it is marshmallows, not ice.</summary>
    public static bool Fluffy(PropRig rig)=>(Can(rig)&Top.Fluff)!=0;
    /// <summary>What one comes with.</summary>
    public static Top Usual(PropRig rig)=>(rig.Garnish.Length>0||Array.IndexOf(rig.Usual,"garnish")>=0?Top.Garnish:0)|(Has(rig,"pearls")?Top.Lid:0);
    static readonly Vector3 None=new(.0001f);
    static float Ease(float t){t=Math.Clamp(t,0,1);return t*t*(3-2*t);}
    static float Radius(PropRig rig,float at)
    {
        var q=rig.Inner;if(at<=q[0][0])return q[0][1];
        for(int i=1;i<q.Length;i++)if(at<=q[i][0])return q[i-1][1]+(q[i][1]-q[i-1][1])*(at-q[i-1][0])/MathF.Max(q[i][0]-q[i-1][0],1e-7f);
        return q[^1][1];
    }

    /// <summary>Into the drink's parts, after the drink's own and the ice's. drink: null for one that's shut. placed: 0 in a hand to
    /// 1 put down (a saucer comes in under it). turned: which way round the straw is (the glass's own up, from -y).</summary>
    public static void Pose(Span<Part> p,PropRig rig,Top on,DrinkLevel drink,float fill,float placed,float turned)
    {
        on&=Can(rig);
        var up=drink?.Up??Vector3.UnitZ;float floor=rig.Inner[0][0],most=rig.MaxFill;
        // where the drink's surface crosses the glass's middle
        float at=drink==null||fill<=0?floor:Math.Clamp(drink.Level/MathF.Max(up.Z,.25f),floor,most);
        float wide=Radius(rig,at)/Radius(rig,most),narrow=wide;
        // (cream and leaves lean with it, but not all the way: they stick to the glass)
        var tip=Vector3.Cross(Vector3.UnitZ,up);float far=MathF.Min(MathF.Asin(Math.Clamp(tip.Length(),0,1))*.35f,.22f);
        // (and so wide that its lower side's still in the glass)
        if(rig.Cream.Length>0){float own=rig.Cream[0],c=own*wide;for(int i=0;i<4;i++)c=MathF.Min(own*wide,Radius(rig,at-c*MathF.Sin(far)-.001f)/MathF.Cos(far)-.0006f);narrow=Math.Clamp(c/own,.05f,1.2f);}
        var lean=tip.LengthSquared()<1e-8f?Quaternion.Identity:Quaternion.CreateFromAxisAngle(Vector3.Normalize(tip),far);
        var middle=new Vector3(0,0,most);
        Part Hide(Vector3 to)=>Part.Map(to,to,Quaternion.Identity,None);
        Part Ride(float sx,float sz)=>Part.Map(middle,new(0,0,at),lean,new(sx,sx,sz));
        bool Is(Top t)=>(on&t)!=0;

        if(!Is(Top.Straw))p[StrawAt]=Hide(middle);
        else{var (foot,to,by)=StrawStands(rig,on);var round=Quaternion.CreateFromAxisAngle(Vector3.UnitZ,turned);p[StrawAt]=Part.Map(foot,Vector3.Transform(to,round),Quaternion.Normalize(round*by),Vector3.One);}
        // cream goes with what's under it: it sinks in a little, and it's gone with the last of the drink
        float left=Ease(fill/.10f),high=(.62f+.38f*fill)*left;
        bool cream=Is(Top.Cream)&&left>.001f;
        p[CreamAt]=cream?Ride(MathF.Max(narrow*.99f*(.5f+.5f*left),.001f),MathF.Max(high,.001f)):Hide(new(0,0,floor));
        if(Has(rig,"inside")){}
        else if(!Is(Top.Cherry))p[CherryAt]=Hide(middle);
        else
        {
            // on the cream; without any, in the drink; then on the floor of the glass
            var stands=new Vector3(0,0,rig.Cream.Length>1?rig.Cream[1]-.001f:most);
            float over=cream?(rig.Cream[1]-most)*high:.004f;
            p[CherryAt]=Part.Map(stands,new Vector3(0,0,MathF.Max(at,floor+.006f))+Vector3.Transform(new(0,0,over),lean),lean,Vector3.One);
        }
        if(!Is(Top.Mint))p[SprigAt]=Hide(middle);
        else
        {
            // (down in the glass its leaves fold in, as far as the wall lets them; on the floor it stands on its stem)
            float in_=1,foot=rig.Sprig.Length>0?-rig.Sprig[0][0]:0,tall=MathF.Min(1,.55f+.45f*wide),z=MathF.Max(at,floor+foot*tall+.001f),rim=rig.Rim[2];
            foreach(var q in rig.Sprig){float h=z+q[0]*tall;in_=MathF.Min(in_,(Radius(rig,h)-.0012f-MathF.Abs(q[0])*tall*MathF.Sin(far)+MathF.Max(h-rim,0)*3)/MathF.Max(q[1],1e-4f));}
            in_=Math.Clamp(in_,.12f,1);p[SprigAt]=Part.Map(middle,new(0,0,z),lean,new(in_,in_,tall));
        }
        if(rig.Saucer.Length>0)p[SaucerAt]=placed>.001f?Part.Map(new(0,0,-rig.Saucer[0]),new(0,0,-rig.Saucer[0]),Quaternion.Identity,new(Ease(placed),Ease(placed),MathF.Max(Ease(placed*1.6f),.001f))):Hide(default);
        else if(Has(rig,"pearls")&&!Is(Top.Lid))p[SaucerAt]=Hide(new(rig.Rim));
        p[ExtraAt]=Is(Top.Umbrella)||Is(Top.Stick)||Is(Top.Pearls)?Part.Identity:Hide(new(0,0,floor));
        // (what's on the rim stays there; what floats goes where Sample put it)
        if(!Is(Top.Garnish)&&rig.Cap.Length==0)p[GarnishAt]=Hide(middle);
        if(!Is(Top.Salt))p[RimAt]=Hide(new(rig.Rim));
        if(Has(rig,"inside"))foreach(var (b,own) in Slices)
        {
            if(!Is(Top.Slices)){p[b]=Hide(middle);continue;}
            // (pressed to the side: down it once the drink's below them)
            float low=floor+.0215f,z=fill<=0?low:Math.Clamp(at-.010f,low,own),by=MathF.Min(1,Radius(rig,z-.012f)/Radius(rig,own));
            p[b]=Part.Map(new(0,0,own),new(0,0,z),Quaternion.Identity,new(by,by,1));
        }
    }
    // (the tall glass's: each on a bone of its own, how high it's made)
    static readonly (int Bone,float At)[] Slices={(6,.112f),(7,.094f),(CherryAt,.071f)};

    // ---- through a straw
    /// <summary>How it stands in there: leant on the rim, as it's made - or, a lid on, up through the hole in the middle of that. Its foot as made, where that is, how it's turned.</summary>
    static (Vector3 Foot,Vector3 To,Quaternion By) StrawStands(PropRig rig,Top on)
    {
        var foot=new Vector3(rig.Straw[0],rig.Straw[1],rig.Straw[2]);
        if((on&Top.Lid)==0||!Has(rig,"pearls")||rig.Box.Length<6)return (foot,foot,Quaternion.Identity);
        var way=new Vector3(rig.Straw[3],rig.Straw[4],rig.Straw[5])-foot;var to=foot with {Y=MathF.Min(rig.Inner[0][1]-.0052f,.020f)};
        var hole=new Vector3(0,0,rig.Box[5])-to;
        return (foot,to,Quaternion.CreateFromAxisAngle(Vector3.UnitX,MathF.Atan2(-hole.Y,hole.Z)-MathF.Atan2(-way.Y,way.Z)));
    }
    static Vector3 OnStraw(PropRig rig,Top on,Vector3 made){var (foot,to,by)=StrawStands(rig,on);return to+Vector3.Transform(made-foot,by);}
    /// <summary>Its end, turned so (the prop's own axes).</summary>
    public static Vector3 StrawEnd(PropRig rig,Top on,float turned)=>Vector3.Transform(OnStraw(rig,on,new(rig.Straw[6],rig.Straw[7],rig.Straw[8])),Quaternion.CreateFromAxisAngle(Vector3.UnitZ,turned));
    /// <summary>Where fingers hold it: under its bend.</summary>
    public static Vector3 StrawHeld(PropRig rig,Top on,float turned){var lip=new Vector3(rig.Straw[3],rig.Straw[4],rig.Straw[5]);var way=Vector3.Normalize(lip-new Vector3(rig.Straw[0],rig.Straw[1],rig.Straw[2]));return Vector3.Transform(OnStraw(rig,on,lip+way*((on&Top.Lid)!=0?.052f:.020f)),Quaternion.CreateFromAxisAngle(Vector3.UnitZ,turned));}
    public static bool ByStraw(PropRig rig,Top on)=>(on&Top.Straw)!=0&&rig.Straw.Length>=10;
    /// <summary>How far over the glass is for it (radians): its top to the face, so it's clear of the chin - as far as nothing runs out.</summary>
    public static float StrawTilt(PropRig rig)=>Math.Clamp(MathF.Atan2(rig.Rim[2]-rig.MaxFill,rig.Wall[^1][1])*.95f,.10f,.32f);
    /// <summary>What comes to the lips: how far up from where it's held, how far out from its middle - as a glass's rim does (PropMouth).</summary>
    public static (float Along,float Out) StrawMouth(PropRig rig,Top on){var end=StrawEnd(rig,on,0);return (end.Z-rig.Grip[2],MathF.Sqrt(end.X*end.X+end.Y*end.Y));}
    /// <summary>Which way round it's to be for its end to point at a face: toward it, the glass's own axes.</summary>
    public static float StrawTo(Vector3 face)=>MathF.Atan2(face.X,-face.Y);
}
