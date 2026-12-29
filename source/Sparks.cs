#nullable disable
using Ape.Posing;
using GrabbySlappy;
using System;
using System.Numerics;
using static SlappyProps.SceneMath;

namespace SlappyProps;

// A sparkler, what's put down and lit by its fuse. How long each burns, what of its model goes with that, and the arm that waves one about.
// (What there is to see: FireShow.cs. Where it's drawn, heard, set: Fireworks.cs. Lit, burning down, burnt out: RpBurning.cs)
/// <summary>How a sparkler and a firework burn down, and the arms that hold, wave and light them.</summary>
internal static class Sparks
{
    /// <summary>Lit where it stands, by a flame brought to it.</summary>
    internal static bool Fused(Prop p)=>p.Rig.Kind is "hookah" or "firework";
    internal const float Lasts=75,Whole=.97f;          // (seconds; as good as new)
    /// <summary>How high up a sparkler's burning.</summary>
    internal static float EndOf(Prop p)=>p.Rig.Burn[0]+(p.Rig.Burn[1]-p.Rig.Burn[0])*p.Fill;
    internal static void Sample(Prop p,float age,float left)
    {
        var r=p.Rig;var b=p.Parts;
        if(r.Kind=="sparkler")
        {
            // (what's burnt off is gone, from its end down; there it's white hot)
            float z=EndOf(p);var end=new Vector3(0,0,r.Burn[1]);b[2]=Part.Move(Z*(z-r.Burn[1]));
            b[3]=p.Lit?Part.Map(end,end+Z*(z-r.Burn[1]),Quaternion.Identity,Vector3.One):Gone(end);return;
        }
        var root=new Vector3(r.Fuse);
        b[3]=left<.03f?Gone(root):Part.Map(root,root,Quaternion.Identity,new(left));
        float gone=age-FireShow.Fuse;if(gone<=0)return;
        // (a rocket: seen for as long as the eye can follow it. A battery's paper: torn off by the first one out)
        if(r.Fires=="rocket")b[2]=gone>.14f?Gone(new(r.Muzzle)):Part.Move(Z*(gone*(8+90*gone)));
        else if(r.Fires=="cake")b[2]=Gone(new(r.Muzzle));
        if(r.Fires=="rocket")b[3]=Gone(root);
    }

    // ---- held: out ahead, up high, down by the side
    // (off the shoulder, arm lengths, x to its own side. Each worked out for a stick that's to point so: the elbow where it hangs, the wrist as good as
    // straight, the forearm turned as little as goes. The stick's between the finger tips, up and ahead of them, never back at their own face)
    static readonly ArmSample Out=ArmSample.Of(new(.365f,-.827f,.428f),new(.025f,.346f,.938f),new(.100f,.163f,.982f),new(-.995f,-.005f,.102f));
    static readonly ArmSample High=ArmSample.Of(new(.579f,.574f,.579f),new(0,.968f,.251f),new(.200f,.958f,.208f),new(.109f,-.233f,.966f));
    static readonly ArmSample Low=ArmSample.Of(new(.432f,-.886f,-.167f),new(.323f,-.829f,.456f),new(.365f,-.839f,.405f),new(-.924f,-.380f,.045f));
    internal static ArmSample Light {get;}=ArmSample.Of(new(.416f,-.893f,.170f),new(-.398f,-.051f,.916f),new(-.358f,-.114f,.927f),new(-.753f,-.551f,-.359f));
    internal static ArmSample LighterHad {get;}=ArmSample.Of(new(.433f,-.901f,-.030f),new(-.332f,.020f,.943f),new(-.209f,.090f,.974f),new(-.971f,.099f,-.217f));   // (how a lighter's only held)
    internal static ArmSample LighterTo {get;}=ArmSample.Of(new(.324f,-.735f,.595f),new(-.321f,.113f,.940f),new(-.272f,.054f,.961f),new(-.936f,-.247f,-.251f));
    internal static ArmSample LighterLow {get;}=ArmSample.Of(new(.365f,-.881f,.302f),new(-.064f,-.507f,.860f),new(-.030f,-.489f,.872f),new(-.988f,-.116f,-.099f));     // (leant over to something low)
    internal static ArmSample AtFuse {get;}=ArmSample.Of(new(.540f,-.823f,.176f),new(-.286f,-.588f,.757f),new(-.172f,-.835f,.523f),new(-.984f,.118f,-.135f));
    static readonly ArmSample Wave=ArmSample.Of(new(.680f,-.669f,.299f),new(.278f,.496f,.823f),new(.466f,.343f,.816f),new(-.787f,-.261f,.559f));
    static readonly ArmSample Draw=Out.To(Out.Wrist()+new Vector3(.03f,-.07f,.02f));
    internal const int Poses=3;
    internal static ArmSample At(int pose)=>pose switch{1=>High,2=>Low,_=>Out};

    /// <summary>Waved about, so long already. near: how far into it.</summary>
    internal static ArmSample Waved(ArmSample rest,int pose,float t,float near)
    {
        // (out at their side, wide, all of the arm in it. Quicker, slower)
        float turn=MathF.Tau*(.62f*t+.10f*MathF.Sin(t*.62f)+.05f*MathF.Sin(t*1.71f)),wide=.23f*(1+.18f*MathF.Sin(t*.47f+1)),tall=.12f*(1+.30f*MathF.Sin(t*.71f));
        // (eight, then a while of circles, over from the one to the other)
        float round=Smooth((MathF.Sin(t*.38f-.6f)-.15f)/.5f);var (s,c)=MathF.SinCos(turn);var (s2,_)=MathF.SinCos(2*turn);
        var at=new Vector3(.08f+wide*s,tall*(s2*(1-round)+1.7f*c*round),-.07f*s*s);
        var wave=pose==1?High:Wave;
        // (the hand goes with the forearm, the stick comes after it: that's how it stays easy on the wrist)
        wave=wave.To(wave.Wrist()+(pose==1?at with {X=.62f*at.X,Y=.5f*at.Y}:at)*near) with {Bend=wave.Bend};
        return SceneArm.Between(rest,wave.TurnHand(Quaternion.CreateFromAxisAngle(Z,.05f*c*near)),near);
    }
    /// <summary>So much of a heart drawn in the air (HeartAt).</summary>
    internal static ArmSample Drawn(ArmSample rest,float u,float near,float side)
    {
        // (drawn from where they stand: on its right side from the front. Slower round the point)
        var at=HeartAt(u);
        var off=new Vector3(at.X*side,at.Y,0)*.28f;
        // (the hand goes a third of the way with the forearm)
        var arm=Draw.To(Draw.Wrist()+off);arm=arm with {Bend=Quaternion.Slerp(arm.Bend,Draw.Bend,.35f)};
        return SceneArm.Between(rest,arm,near);
    }
    /// <summary>Round a heart, from its dip (0) to its dip (1): evenly, but for a moment longer at its two points.</summary>
    internal static Vector2 HeartAt(float u)
    {
        u=u-.045f*MathF.Sin(4*MathF.PI*u)/MathF.PI;var all=FireShow.Points(FireStyle.Heart);float k=Math.Clamp(u,0,1)*all.Length;int i=(int)k;
        return Vector2.Lerp(all[i%all.Length],all[(i+1)%all.Length],k-i);
    }
    /// <summary>Where that hand's wrist is for its flame to be there (off it, arm lengths, their own frame).</summary>
    static Vector3 FlameOff(Prop p,Vector3 tip,ArmSample low)
    {
        // (as each is held: so far along the fingers, out of the palm, up by the thumb. Metres on a hand of an arm of 46 cm)
        float up=(tip-p.Rig.Anchor).Z*p.Size;
        var (along,out_,by)=p.Rig.Kind switch{"sparkler"=>(.067f+.65f*up,.022f+.08f*up,.001f+.75f*up),"match"=>(.089f,.061f,.021f+up),_=>(.084f+.09f*up,.013f+.10f*up,.011f+up)};
        return (low.Fingers*along+low.Palm*out_+Vector3.Transform(Vector3.UnitX,low.Hand)*by)/.4604f;
    }
    /// <summary>The arm that has its flame there (off the shoulder, its own frame), and where its wrist is then.</summary>
    internal static (ArmSample Arm,Vector3 Wrist) ToFuse(Prop p,Vector3 tip,ArmSample first,Vector3 off)
    {
        // (all of the arm round to where that is, the hand with it: the wrist stays as good as straight, wherever it's to go)
        var low=first;var wrist=off-FlameOff(p,tip,low);for(int i=0;i<3;i++){low=first.About(Quaternion.Slerp(Quaternion.Identity,SceneArm.Onto(first.Wrist(),wrist),.9f));wrist=off-FlameOff(p,tip,low);}
        return (low,wrist);
    }
}
