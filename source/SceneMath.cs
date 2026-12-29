using System;
using System.Numerics;
using Ape.Posing;

namespace SlappyProps;

/// <summary>The ways, turns and easings everything in the prop scene is told with.</summary>
internal static class SceneMath
{
    internal static bool Finite(Vector3 v)=>float.IsFinite(v.LengthSquared());
    internal static Vector3 Y=>Vector3.UnitY;
    internal static Vector3 Z=>Vector3.UnitZ;
    internal static Vector3 X=>Vector3.UnitX;
    internal static Quaternion Rot(Vector3 axis,float angle)=>Quaternion.CreateFromAxisAngle(axis,angle);
    internal static Vector3 Flat(Vector3 v)=>new(v.X,0,v.Z);
    internal static Vector3 Unit(Vector3 v,Vector3 fallback)=>v.LengthSquared()<1e-8f?fallback:Vector3.Normalize(v);
    internal static Quaternion Facing(Vector3 forward)=>Rot(Y,MathF.Atan2(forward.X,forward.Z));
    internal static float Ease(float x){x=Math.Clamp(x,0,1);return x*x*(3-2*x);}
    internal static float Sign(Hand? h)=>h==Hand.Left?-1:1;
    internal static float Smooth(float x){x=Math.Clamp(x,0,1);return x*x*x*(10-15*x+6*x*x);}
    internal static float Bumped(float t,float at)=>Ease((t-at)/.05f)*(1-Ease((t-at-.05f)/.11f));
    internal static Hand Other(Hand h)=>h==Hand.Left?Hand.Right:Hand.Left;
    /// <summary>The same on the other side: x to its own.</summary>
    internal static Vector3 Mir(Vector3 v,float s)=>v with {X=v.X*s};
    internal static Quaternion Mir(Quaternion q,float s)=>s>0?q:new(q.X,-q.Y,-q.Z,q.W);
    internal static Vector2 Turned2(Vector2 v,float a){var (s,c)=MathF.SinCos(a);return new(c*v.X-s*v.Y,s*v.X+c*v.Y);}
    internal static float Beside(Vector3 p,Vector3 a,Vector3 b){var d=b-a;return Vector3.Distance(p,a+d*Math.Clamp(Vector3.Dot(p-a,d)/MathF.Max(d.LengthSquared(),1e-6f),0,1));}
    internal static void Eases(ref float x,ref float by,float to,float stiff,float dt)
    {
        float gap=x-to,push=(by+gap*stiff)*dt,left=MathF.Exp(-stiff*dt);(x,by)=(to+(gap+push)*left,(by-push*stiff)*left);
        if(MathF.Abs(x-to)<.0005f&&MathF.Abs(by)<.01f)(x,by)=(to,0);
    }
    /// <summary>As near there as an arm goes, with no stop to it: slower and slower over its last bit.</summary>
    internal static Vector3 Within(Vector3 from,Vector3 to,float reach)
    {
        var off=to-from;float far=off.Length();
        return far<=.82f*reach?to:from+off*(PinSolver.SoftDistance(far,.94f*reach,.12f*reach)/far);
    }
    internal static Quaternion Framed(Vector3 up,Vector3 side)
    {
        up=Unit(up,Y);side=Unit(side-up*Vector3.Dot(side,up),X);var third=Vector3.Cross(up,side);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new Matrix4x4(side.X,side.Y,side.Z,0,third.X,third.Y,third.Z,0,up.X,up.Y,up.Z,0,0,0,0,1)));
    }
    /// <summary>Its up along that, its back (y) that way.</summary>
    internal static Quaternion Facing_(Vector3 up,Vector3 back){var x=Vector3.Cross(back,up);return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new(x.X,x.Y,x.Z,0,back.X,back.Y,back.Z,0,up.X,up.Y,up.Z,0,0,0,0,1)));}
    internal static Vector3 None=>new(.0001f);
    internal static Part Gone(Vector3 at)=>Part.Map(at,at,Quaternion.Identity,None);
}
