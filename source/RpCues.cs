#nullable disable
// (from RP_Props/runtime/EffectCues.cs)
using System;
using System.Numerics;

namespace SlappyProps;

// The host owns AVFX playback. This file handles coordinates, scale and drink state.
public readonly record struct Cue(string Path, Vector3 Position, Quaternion Turn, float Scale);
public readonly record struct PourState(float Bottle, float Glass, float DeliveredMl, Vector3 DesiredGrip, Cue Stream);

public static class EffectCues
{
    const string Folder="vfx/slappy/rp/eff/";
    public static float CapacityMl(PropRig rig)
    {
        if (rig.Kind=="shaker") return 500;
        if (rig.Kind!="drink") throw new ArgumentException("Expected a drink");
        float sum=0;
        for(int i=1;i<rig.Bands.Length;i++)
        {
            var a=rig.Bands[i-1]; var b=rig.Bands[i];
            sum+=(b[0]-a[0])*(a[1]*a[1]+a[1]*b[1]+b[1]*b[1]);
        }
        return sum*(MathF.PI/3)*1_000_000;
    }
    public static Vector3 Socket(PropRig rig, Vector3 grip, Quaternion turn, float size, Vector3 socket)
        => grip+Vector3.Transform((socket-rig.Anchor)*size,turn);

    // All coordinates are world metres. Keep the receiving glass upright.
    // Re-evaluate from the SAME initial fills every frame, never from last frame's return values.
    public static PourState Pour(PropRig bottle, PropRig glass, float bottleStart, float glassStart,
        float requestedMl, float frame, Vector3 glassGrip, Quaternion glassTurn, Quaternion bottleTurn,
        float size=1, bool amber=true, float? sourceSize=null)
    {
        if(!(size>0) || !float.IsFinite(size) || !float.IsFinite(frame) || !float.IsFinite(requestedMl)
            || !(bottleStart>=0 && bottleStart<=1 && glassStart>=0 && glassStart<=1))
            throw new ArgumentOutOfRangeException();
        float src=CapacityMl(bottle),dst=CapacityMl(glass);
        float dose=Math.Clamp(requestedMl,0,MathF.Min(src*bottleStart,dst*(1-glassStart)));
        if(dose<=0) return new(bottleStart,glassStart,0,default,default);
        // 49 frames of flow and 6 frames of flight. The stream temporarily holds the difference.
        float sent=dose*Math.Clamp(frame/49,0,1);
        float received=dose*Math.Clamp((frame-6)/49,0,1);
        float a=Math.Clamp(bottleStart-sent/src,0,1),b=Math.Clamp(glassStart+received/dst,0,1);
        var surface=Socket(glass,glassGrip,glassTurn,size,new Vector3(0,0,glass.Surface(b).z));
        var spout=surface+Vector3.UnitY*(.20f*size);
        var rim=bottle.Kind=="shaker"?new Vector3(0,0,.218f):new Vector3(bottle.Rim);
        if(sourceSize is float s && (!(s>0) || !float.IsFinite(s)))throw new ArgumentOutOfRangeException(nameof(sourceSize));
        var desired=spout-Vector3.Transform((rim-bottle.Anchor)*(sourceSize??size),bottleTurn);
        var cue=new Cue(Folder+(amber?"pour_amber":"pour_clear")+".avfx",spout,Quaternion.Identity,size);
        return new(a,b,received,desired,cue);
    }
    public static Cue Cigarette(PropRig stick,Vector3 grip,Quaternion turn,float size)
        => new(Folder+"cigarette.avfx",Socket(stick,grip,turn,size,new Vector3(stick.Tip)),Quaternion.Identity,size);
    public static Cue Vape(Vector3 lips, Vector3 facing, float size)
    {
        Vector3 flat=new(facing.X,0,facing.Z);
        if(flat.LengthSquared()<1e-6f)flat=Vector3.UnitZ;
        flat=Vector3.Normalize(flat);
        var q=Quaternion.CreateFromAxisAngle(Vector3.UnitY,MathF.Atan2(-flat.Z,flat.X));
        return new(Folder+"vape.avfx",lips+.022f*size*flat,q,size);
    }
    public static Cue HighballFizz(PropRig glass,Vector3 grip,Quaternion turn,float size,float fill)
    {
        if(glass.Kind!="drink" || !(fill>0))return default;
        float h=glass.Surface(fill).z-glass.Bands[0][0];
        if(h<.018f)return default;
        var floor=Socket(glass,grip,turn,size,new Vector3(0,0,glass.Bands[0][0]));
        return new(Folder+"bubbles.avfx",floor,Quaternion.Normalize(turn*
            Quaternion.CreateFromAxisAngle(Vector3.UnitX,MathF.PI/2)),size*h/.12f);
    }
}
