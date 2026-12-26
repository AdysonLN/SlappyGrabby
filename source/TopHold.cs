#nullable disable
using System;
using System.Collections.Generic;

namespace SlappyProps;

/// <summary>What can be held by its top: the fingertips round it, a little under its rim (RpTopHold.cs).</summary>
public static class TopHold
{
    internal const float Under=.020f,Neck=.034f,Can=.024f;     // (metres below the rim: a glass, a bottle by its neck, a can)
    static readonly Dictionary<string,(float Radius,float Above)> known=new();
    /// <summary>How thick it is where the fingertips are, how far up that is from where it's held else. Null: it isn't held so.</summary>
    public static (float Radius,float Above)? Of(string type,PropRig rig)
    {
        lock(known)
        {
            if(known.TryGetValue(type,out var had))return had.Radius>0?had:null;
            (float Radius,float Above) found=(0,0);
            // (nothing with a spout or a saucer; nothing that something stands out of; not wider than a hand goes over: a martini, a coupe)
            if(rig.Kind=="drink"&&rig.Spout.Length==0&&rig.Rim.Length==3&&rig.Wall.Length>1&&type is not ("rp_iced" or "rp_teacup" or "rp_cup" or "rp_espresso"))
            {
                bool neck=rig.Cap.Length>0;float at=rig.Rim[2]-(neck?Neck:rig.Can?Can:Under),wide=0;
                for(int i=1;i<rig.Wall.Length;i++)if(at<=rig.Wall[i][0]){float[] a=rig.Wall[i-1],b=rig.Wall[i];wide=a[1]+(b[1]-a[1])*Math.Clamp((at-a[0])/MathF.Max(b[0]-a[0],1e-5f),0,1);break;}
                // (and the hand has to get over its rim: a martini's half as wide again as where the fingertips would be)
                float over=wide;foreach(var w in rig.Wall)if(w[0]>=at)over=MathF.Max(over,w[1]);
                if(wide>.009f&&over<.0445f&&(!neck||type is "rp_beer_amber" or "rp_beer_lager" or "rp_water"))found=(wide,at-rig.Anchor.Z);
            }
            known[type]=found;return found.Radius>0?found:null;
        }
    }
    /// <summary>How it's held right now: by its top only while nothing's done with it but drinking.</summary>
    internal static int Now(Prop p)=>p.Pose<=0||p.Rig.Kind!="drink"||p.Side==null||p.Aside_||p.Making||p.Kept||p.AsGripped!=null||p.OtherWay!=null||p.ByStraw||Of(p.Type,p.Rig)==null?0:Math.Min(p.Pose,2);
}
