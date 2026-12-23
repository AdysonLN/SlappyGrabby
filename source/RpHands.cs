#nullable disable
// (from RP_Props/runtime/PropHands.cs)
using System;
using System.Numerics;

namespace SlappyProps;

public enum Hold { Wrap, Stem, Pinch, Cigarette, Support, Handle }
public readonly record struct ArmTarget(Hold Style,Vector3 Wrist,Vector3 Elbow,Vector3 Fingers,
    Vector3 Palm,Vector4 Curl,float Thumb,float Error,float Radius);

public sealed partial class PropScene
{
    // Use real shoulder-to-elbow and elbow-to-wrist lengths. handLength is wrist to middle fingertip.
    // These are IK goals. Finger values are normalized curl hints in index-to-little order.
    public ArmTarget Arm(long item,float upper,float fore,float handLength)
    {
        if(!items.TryGetValue(item,out var p)||p.Placed)throw new ArgumentException("Expected a held prop");
        if(!(upper>.001f&&upper<5&&fore>.001f&&fore<5&&handLength>0&&handLength<2))
            throw new ArgumentOutOfRangeException();
        var actor=actors[p.Owner];var side=p.Side.Value;var sign=Sign(side);
        var outwards=Vector3.Transform(X,Facing(actor.Lips.Axis(Z)))*sign;
        var shoulder=actor.Shoulder(side);
        var (style,radius,curl,thumb)=p.Type switch {
            "rp_rocks" or "rp_highball" or "rp_decanter" or "rp_shaker" or "rp_bottle" =>
                (Hold.Wrap,p.Type=="rp_decanter"?.046f:p.Type=="rp_highball"?.030f:.037f,new Vector4(.54f,.6f,.63f,.66f),.51f),
            "rp_wine" or "rp_martini" or "rp_coupe" =>(Hold.Stem,.005f,new Vector4(.64f,.75f,.6f,.48f),.72f),
            "rp_shot" or "rp_lipstick" or "rp_balloon" =>(Hold.Pinch,p.Type=="rp_shot"?.019f:.009f,new Vector4(.56f,.62f,.76f,.8f),.72f),
            "rp_joint" or "rp_cigarette" =>(Hold.Cigarette,.004f,new Vector4(.14f,.18f,.61f,.72f),.34f),
            "rp_gift" or "rp_ringbox" =>(Hold.Support,p.Rig.Anchor.Z,new Vector4(.12f,.1f,.12f,.2f),.18f),
            _ =>(Hold.Handle,.014f,new Vector4(.73f,.78f,.8f,.82f),.7f)
        };
        var axis=p.Grip.Axis(Z);
        var fingers=p.Grip.Axis(Y);
        var palm=-sign*p.Grip.Axis(X);
        float handOffset=.35f;
        if(style==Hold.Support)
        {
            palm=axis;fingers=p.Grip.Axis(Y);handOffset=.51f;
        }
        else if(style==Hold.Cigarette)
        {
            // Pin between index and middle with the fingers pointing diagonally up at the lips.
            fingers=Unit(Y-axis*Vector3.Dot(Y,axis),p.Grip.Axis(Y));
            palm=-axis;handOffset=.72f;
        }
        else if(style==Hold.Pinch || style==Hold.Stem)handOffset=.51f;
        var desired=p.Grip.At-palm*(radius*p.Size+.085f*handLength)-fingers*(handOffset*handLength);
        var delta=desired-shoulder;
        float len=delta.Length(),d=Math.Clamp(len,Math.Abs(upper-fore)+.00001f,upper+fore-.00001f);
        var dir=Unit(delta,Z);
        var pole=outwards*.66f-Y;
        var off=pole-Vector3.Dot(pole,dir)*dir;
        off=Unit(off,Unit(Vector3.Cross(dir,Z),X));
        float along=(upper*upper-fore*fore+d*d)/(2*d);
        var elbow=shoulder+along*dir+off*MathF.Sqrt(Math.Max(0,upper*upper-along*along));
        return new(style,shoulder+dir*d,elbow,fingers,palm,curl,thumb,Math.Abs(len-d),radius);
    }
}
