#nullable disable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace SlappyProps;

// Smokes that really burn down (the "rp_burn_" ones). Their paper's in short pieces, each on a bone: what's burnt goes in under the char, what's
// left stays as it is. The ash grows, sinks over as it gets long, falls off. All the way down, and it's out. Everything else is as with the first
// ones: how they're held, lit, drawn on, handed over, stubbed out.
public sealed partial class PropScene
{
    /// <summary>What it's held and handled like.</summary>
    internal static string LikeOf(string type)=>type.StartsWith("rp_burn_",StringComparison.Ordinal)?string.Concat("rp_",type.AsSpan(8)):type;
    public static bool BurnsDown(Prop p)=>p.Rig.Thins.Length>0;
    /// <summary>Nothing left of it to smoke.</summary>
    public static bool BurntOut(Prop p)=>BurnsDown(p)&&p.Fill<=.0005f&&!p.Lit;
    static bool Fat(PropRig r)=>r.Thick>.007f;
    public const float LastsUsual=6;                            // (minutes, a cigarette that's left to itself)
    const float DragBurns=6, AshLeft=.80f, Dies=.55f, AshFalls=.55f;     // (a drag: so much faster. So much of what's burnt stays on as ash; s)
    /// <summary>Short by now, it's pushed on between the fingers: its coal's never at them.</summary>
    internal static float PushOf(Prop p)=>!BurnsDown(p)||p.Pack!=null?0:(Fat(p.Rig)?.0140f:.0180f)*Ease((.72f-p.Fill)/.56f);
    static Vector3 MouthOf(Prop p)=>new Vector3(p.Rig.Mouth)+Z*p.Pushed;
    static float Lasts(Prop p)=>60*(p.Lasts>0?p.Lasts:LastsUsual)*(Fat(p.Rig)?3.5f:p.Type=="rp_burn_joint"?1.15f:1);
    static float Length(Prop p)=>p.Rig.Burns[0]-p.Rig.Burns[1];

    void Smoulders(Prop p,float dt)
    {
        if(p.Lit&&p.Pack==null)
        {
            float gone=MathF.Min(p.Fill,dt*(1+DragBurns*Ease(p.Action))/Lasts(p));
            p.Fill-=gone;p.Ash=MathF.Min(1,p.Ash+gone*Length(p)*AshLeft/p.Rig.Burns[2]);
            if(p.Fill<=0){p.Fill=0;Light(p,false);}
        }
        // (a pair's: as far down as they said, in a moment)
        if(p.BurnOff!=0){float by=p.BurnOff*(1-MathF.Exp(-dt*1.6f));if(MathF.Abs(p.BurnOff)<.0004f)by=p.BurnOff;p.BurnOff-=by;p.Fill=Math.Clamp(p.Fill+by,0,1);}
        // (as much as hangs on: it falls off by itself, never quite at the same length. A pair's does when theirs does)
        if(!p.Told&&p.Ash>AshHolds(p)){p.Falls++;DropAsh(p);}
        if(p.Fell>=0){p.Fell+=dt;if(p.Fell>AshFalls)p.Fell=-1;}
        if(p.Snipped>=0){p.Snipped+=dt;if(p.Snipped>.7f)p.Snipped=-1;}
    }
    static float AshHolds(Prop p){float r=MathF.Sin((p.Id*3+p.Falls)*12.9898f)*43758.547f;return .66f+.32f*(r-MathF.Floor(r));}
    /// <summary>How far down one is, as pairs are told: a step at a time. Never whole again once it's been lit.</summary>
    internal static float FillSaid(Prop p)=>p.Rig.Kind=="sparkler"?p.Fill>SparkWhole?1:MathF.Ceiling(p.Fill*12)/12:!BurnsDown(p)?p.Fill:p.Fill<=0?0:p.Fill>=.9999f?1:Math.Clamp(MathF.Round(p.Fill*FillSteps)/FillSteps,.5f/FillSteps,.99f);
    const float FillSteps=40;
    void HearBurn(Prop p,float fill,bool cut,float ash)
    {
        p.Cut|=cut;
        if(fill>=0)
        {
            // (told as it goes by the middle between two steps)
            float to=fill<=0?0:fill>=1?1:MathF.Min(fill+(p.Lit?.5f/FillSteps:0),.995f),off=to-p.Fill;
            if(fill<=0||MathF.Abs(off)>.09f){p.Fill=to;p.BurnOff=0;}else p.BurnOff=off;
        }
        if(p.Ash-ash>.36f&&p.Fell<0)DropAsh(p);
        if(p.Fell<0||ash>.05f)p.Ash=ash<=.05f?MathF.Min(p.Ash,.15f):MathF.Abs(p.Ash-ash)>.16f?ash:p.Ash;
    }
    float Thin(PropRig r,float z)
    {
        var t=r.Thins;if(z<=t[0][0])return t[0][1];
        for(int i=1;i<t.Length;i++)if(z<=t[i][0]){float f=(z-t[i-1][0])/(t[i][0]-t[i-1][0]);return t[i-1][1]+(t[i][1]-t[i-1][1])*f;}
        return t[^1][1];
    }
    void SampleBurn(Prop p)
    {
        var r=p.Rig;var b=p.Parts;float full=r.Burns[0],push=p.Pushed,foot=TipOf(p).Z-push,len=r.Burns[2],wide=Thin(r,full);bool been=p.Lit||p.Fill<.9999f;
        var end=new Vector3(0,0,full);float s=Thin(r,foot)/wide;var thin=new Vector3(s,s,1);
        static Part To(float from,float to,Vector3 size)=>Part.Map(new(0,0,from),new(0,0,to),Quaternion.Identity,size);
        b[2]=To(full,foot-(been?r.Tuck:0),thin);
        // the paper: every piece further out than it's burnt, there
        float lie=been?foot-r.Under:full;
        for(int i=1;i<r.Thins.Length-1;i++){float z=r.Thins[i][0],to=MathF.Min(z,lie),q=Thin(r,to)/r.Thins[i][1];b[7+i]=To(z,to,new(q,q,1));}
        // (its end that's cut off; or where the char begins, on a cone)
        if(r.Sleeve>0)b[3]=been?To(full-r.Sleeve,foot-r.Sleeve,new(Thin(r,foot-r.Sleeve)/wide,Thin(r,foot-r.Sleeve)/wide,1)):Gone(end);
        else b[3]=!p.Cut?Part.Identity:p.Snipped>=0?Part.Move(Vector3.Transform(-Y*(4.9f*p.Snipped*p.Snipped/p.Size),Quaternion.Inverse(p.Grip.Turn))-Z*(.004f*MathF.Min(1,p.Snipped*8))):Gone(default);
        b[4]=been?To(full,foot,thin):Gone(end);
        // the coal: gone out, it's in under the ash a moment later
        float dead=p.Lit?0:been?Ease((float)(clock-p.LitAt)/Dies):1;
        b[7]=dead<1?To(full,foot-dead*r.Sinks,thin with {X=s*(1-.12f*dead),Y=s*(1-.12f*dead)}):Gone(end);
        float ash=p.Fell>=0?p.FellFrom:p.Ash;
        if(!been||ash<.012f){b[5]=b[6]=b[15]=Gone(end);Push(b,push);return;}
        ash=MathF.Max(ash,.07f);
        var back=Quaternion.Inverse(p.Grip.Turn);var down=Vector3.Transform(-Y,back);var fell=p.Fell>=0?down*(4.9f*p.Fell*p.Fell/p.Size):default;down.Z=0;
        // (longer, it sinks over; off, it goes on turning over that way)
        float sinks=(Fat(r)?.12f:.34f)*len*ash*ash,to_=foot-dead*r.Sinks;var tip=down*sinks;if(p.Fell>=0){tip+=down*(len*ash*1.2f*MathF.Min(1,p.Fell*3));}
        b[5]=Part.Map(end,new Vector3(0,0,to_)+fell,Quaternion.Identity,thin);
        b[15]=Part.Map(end+Z*(len/2),new Vector3(0,0,to_+len*.5f*ash)+tip*.28f+fell,Quaternion.Identity,thin with {X=s*.985f,Y=s*.985f});
        b[6]=Part.Map(end+Z*len,new Vector3(0,0,to_+len*ash)+tip+fell,Quaternion.Identity,thin with {X=s*.96f,Y=s*.96f});
        Push(b,push);
    }
    static void Push(Part[] b,float by){b[1]=Part.Identity;for(int i=1;i<b.Length;i++)b[i]=b[i] with {Offset=b[i].Offset+Z*by};}
}
