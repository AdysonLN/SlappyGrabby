#nullable disable
// (from RP_Props/runtime/PropRig.cs)
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text.Json;

namespace SlappyProps;

public readonly record struct Part(Vector3 Offset, Quaternion Turn, Vector3 Scale)
{
    public static Part Identity => new(Vector3.Zero, Quaternion.Identity, Vector3.One);
    public Vector3 Apply(Vector3 p) => Offset + Vector3.Transform(p * Scale, Turn);
    public static Part Map(Vector3 pivot, Vector3 target, Quaternion rotation, Vector3 scale)
        => new(target - Vector3.Transform(pivot * scale, rotation), rotation, scale);
    public static Part Move(Vector3 delta) => Identity with { Offset = delta };
}

public sealed class PropRig
{
    public string Kind { get; set; } = "";
    public float[] Grip { get; set; } = [];
    public float[][] Bands { get; set; } = [];
    public float[] Joints { get; set; } = [];
    public float[] Hinge { get; set; } = [];
    public float[] Rim { get; set; } = [];
    public float[][] Wall { get; set; } = [];
    public float[] Mouth { get; set; } = [];
    public float[] Head { get; set; } = [];
    public float[] Light { get; set; } = [];
    public float[] Face { get; set; } = [];
    public string[] Colors { get; set; } = [];
    public float[] Tip { get; set; } = [];
    public float[] Cap { get; set; } = [];
    public float[] Lid { get; set; } = [];
    public Dictionary<string,string> Paths { get; set; } = new();
    public static Dictionary<string,PropRig> Load(string file) =>
        JsonSerializer.Deserialize<Dictionary<string,PropRig>>(File.ReadAllText(file),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    static Vector3 Z(float z) => new(0,0,z);
    static float Unit(float t) => Math.Clamp(t,0f,1f);
    static float Ease(float t) { t = Unit(t); return t*t*(3-2*t); }
    static readonly Vector3 Tiny = new(.0001f);
    public Vector3 Anchor => new(Grip);

    // f is remaining volume divided by the authored full volume.
    // The common pi/3 factor cancels between frusta.
    public (float z,float r) Surface(float f)
    {
        if(f <= 0) return (Bands[0][0], Bands[0][1]);
        if(f >= 1) return (Bands[^1][0], Bands[^1][1]);
        static float Volume(float[] a,float[] b,float u)
        {
            float r = a[1] + (b[1]-a[1])*u;
            return (b[0]-a[0])*u*(a[1]*a[1]+a[1]*r+r*r);
        }
        float left=0;
        for(int i=1;i<Bands.Length;i++) left += Volume(Bands[i-1],Bands[i],1);
        left *= f;
        for(int i=1;i<Bands.Length;i++)
        {
            var a=Bands[i-1]; var b=Bands[i];
            float whole=Volume(a,b,1);
            if(left>whole && i<Bands.Length-1) { left-=whole; continue; }
            float lo=0, hi=1;
            for(int j=0;j<20;j++)
            {
                float u=(lo+hi)*.5f;
                if(Volume(a,b,u)<left) lo=u; else hi=u;
            }
            return (a[0]+(b[0]-a[0])*hi,a[1]+(b[1]-a[1])*hi);
        }
        throw new InvalidDataException("Missing fill profile");
    }

    // seconds is elapsed cue time. Return false to release a finished effect.
    // Reuse a 16-element buffer per active actor. Index by bone suffix.
    public bool Sample(Span<Part> p,float seconds,float fill=1,float open=0,float action=0)
    {
        if(Kind=="fluid") throw new InvalidOperationException("Keep the existing fluid pose driver");
        p[..16].Fill(Part.Identity);
        float t=MathF.Max(0,seconds), a=Ease(action), o=Ease(open);
        switch(Kind)
        {
            case "drink":
                var (h,r)=Surface(fill);
                for(int i=0;i<Bands.Length;i++)
                {
                    float z=Bands[i][0], s=r/Bands[i][1];
                    if(fill<=0) p[i+2]=Part.Map(Vector3.Zero,Z(Bands[0][0]),Quaternion.Identity,Tiny);
                    else if(z>h) p[i+2]=new(Z(h-z),Quaternion.Identity,new(s,s,1));
                }
                if(Cap.Length>0) p[14]=Part.Move(new(.046f*o*o,0,.052f*o));
                break;
            case "rope":
                Vector3 point=default;
                for(int i=0;i<Joints.Length;i++)
                {
                    float u=i/14f;
                    var q=Quaternion.CreateFromYawPitchRoll(
                        .12f*MathF.Sin(1.7f*t-2.1f*u)+.18f*a,
                        .08f*MathF.Cos(1.2f*t-u),0);
                    p[i+1]=Part.Map(Z(Joints[i]),point,q,Vector3.One);
                    if(i==14) p[0]=p[i+1];
                    else point+=Vector3.Transform(Z(Joints[i+1]-Joints[i]),q);
                }
                // Lock the blended rope point inside the hand as it sways.
                Vector3 correction=Anchor-Vector3.Lerp(p[1].Apply(Anchor),p[2].Apply(Anchor),98f/255);
                for(int j=0;j<16;j++) p[j]=p[j] with { Offset=p[j].Offset+correction };
                break;
            case "shaker":
                p[2]=Part.Move(Z(.09f*a));
                p[3]=Part.Move(Z(.09f*a+.063f*o));
                break;
            case "gift":
                p[2]=Part.Move(Z(Lid[2]*1.65f*o));
                p[3]=Part.Move(Z(.038f*a*o));
                break;
            case "lipstick":
                p[3]=Part.Move(new(.044f*Ease((open-.52f)*2.1f),0,.072f*Ease(open*1.9f)));
                p[2]=Part.Move(Z(-.030f*(1-a*o)));
                break;
            case "camera":
                var hinge=new Vector3(Hinge);
                p[3]=Part.Map(hinge,hinge,Quaternion.CreateFromAxisAngle(Vector3.UnitZ,-1.56f*(1-o)),Vector3.One);
                if(a<.5f) p[2]=Part.Identity with { Scale=Tiny };
                break;
            case "vape":
                if(a<.5f) p[2]=Part.Identity with { Scale=Tiny };
                break;
            case "smoke":
                p[2]=Part.Map(Z(.082f),Z(.082f),Quaternion.Identity,new(1+.12f*a,1+.12f*a,1));
                break;
            case "vapor":
                for(int i=0;i<12;i++)
                {
                    float age=t-i*.073f;
                    float u=Unit(age/1.35f);
                    float size=.0001f+(.53f+1.6f*u)*Ease(age/.12f)*Ease((1.35f-age)/.45f);
                    Vector3 drift=new(.067f*u*MathF.Sin(i*.73f+4*u),.04f*u*MathF.Cos(i+.5f*u),.33f*u);
                    p[i+1]=Part.Map(Z(.018f*i),drift,Quaternion.Identity,new(size));
                }
                return seconds>=0 && t<2.16f;
            case "flash":
                p[1]=Part.Identity with { Scale=new(.0001f+Ease(t/.022f)*Ease((.14f-t)/.118f)) };
                return seconds>=0 && t<.14f;
        }
        return true;
    }

    // rest is a model-space rest transform, q turns authored axes into actor model space.
    // Scale assumes the rest rotation preserves the model Z axis (or uniform scaling).
    public Part Bone(Part rest, Part anim, Vector3 gripModel, Quaternion q, float k) =>
        new(gripModel + Vector3.Transform((anim.Apply(rest.Offset)-Anchor)*k,q),
            Quaternion.Normalize(q*anim.Turn*rest.Turn),rest.Scale*anim.Scale*k);
}
