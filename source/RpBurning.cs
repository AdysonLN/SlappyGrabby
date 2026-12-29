#nullable disable
using System;
using System.Collections.Generic;
using System.Numerics;
using static SlappyProps.SceneMath;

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
    internal static float FillSaid(Prop p)=>p.Rig.Kind=="sparkler"?p.Fill>Sparks.Whole?1:MathF.Ceiling(p.Fill*12)/12:!BurnsDown(p)?p.Fill:p.Fill<=0?0:p.Fill>=.9999f?1:Math.Clamp(MathF.Round(p.Fill*FillSteps)/FillSteps,.5f/FillSteps,.99f);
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

    // ---- a sparkler, what's put down and lit by its fuse (the arms for it: Sparks.cs)
    /// <summary>How long it's been going. Not lit: less than nothing.</summary>
    internal float FireAge(Prop p)=>p.Lit?(float)(clock-p.LitAt+p.Blaze.Ahead):-1;
    internal bool FireOver(Prop p)=>p.Lit&&FireAge(p)>p.Blaze.Show(p.Rig).Ends;
    /// <summary>One that's gone off, nothing left in it: a flame to it, and there's a new one in.</summary>
    internal bool Spent(Prop p)=>p.Rig.Kind=="firework"&&FireOver(p);
    /// <summary>Somebody's at its fuse.</summary>
    internal bool AtFuse(long id){foreach(var j in jobs)if(j.R.Action==Use.Kindle&&j.T?.Id==id)return true;return false;}
    /// <summary>A new one in it, as it was set. Its number follows from the one before: the same for everybody who sees it lit.</summary>
    void Fresh(Prop p,int? seed=null){Light(p,false);p.Fill=1;p.Blaze.Anew(seed??(int)(p.Fire.Seed*48271L%99991)+1);}
    /// <summary>(A pair's) told of anew while it's still thought to be the old one going: that's another one, just lit.</summary>
    internal void Relit(long id){if(items.TryGetValue(id,out var p)&&p.Rig.Kind=="firework"&&p.Lit){Light(p,false);Light(p,true);}}
    /// <summary>How much of the fuse is left.</summary>
    internal float FuseLeft(Prop p)=>p.Lit?Math.Clamp(1-FireAge(p)/FireShow.Fuse,0,1):1;
    internal bool SetFire(long id,FireSet to){if(!items.TryGetValue(id,out var p)||p.Rig.Kind is not ("firework" or "sparkler"))return false;p.Blaze.Is(to);return true;}
    /// <summary>A new one in its place.</summary>
    internal bool Renew(long actor,long id,int seed)
    {
        if(!items.TryGetValue(id,out var p)||p.Owner!=actor||p.Busy||p.Rig.Kind is not ("firework" or "sparkler"))return false;
        Fresh(p,Math.Clamp(seed,1,99999));return true;
    }
    /// <summary>(A pair's) it was lit here a moment ago, by someone here: they've not said so yet.</summary>
    internal bool JustLit(long id)=>items.TryGetValue(id,out var p)&&p.Lit&&p.Rig.Kind=="firework"&&clock-p.LitAt<1.6;

    const float FuseReach=4.2f;                                  // (arms: a fuse is low down, and they walk up to it)
    void SparkLives(Prop p,float dt)
    {
        GymLives(p,dt);if(!p.Lit)return;
        p.Fill=MathF.Max(0,p.Fill-dt/Sparks.Lasts);if(p.Fill<=0)Light(p,false);
    }
    // ---- waved about, till it's stopped: a figure of eight lying on its side, never twice quite the same; now and then once round
    const float WaveIn=.55f;
    string RunWave(Job j,ActorPose a,float age)
    {
        var p=j.P;bool stop=age>=j.Hold||!p.Lit;if(!p.Lit&&float.IsPositiveInfinity(j.Hold))j.Hold=age;
        float near=stop?MathF.Min(1,j.Hold/WaveIn)*(1-Smooth((age-j.Hold)/WaveIn)):Smooth(age/WaveIn),t=MathF.Max(0,age-.2f);
        p.Arm=Sparks.Waved(GymRest(p),p.Pose,t,near).Eased(.70f,.26f);
        faces.Add(new(p.Owner,Use.Wave,0,0,0,0,0,.05f*near,.55f*near,.9f*near));Watches(p.Owner,Use.Wave,p.World(TipOf(p)),.45f*near);
        return stop&&age-j.Hold>=WaveIn?"complete":null;
    }
    /// <summary>A heart drawn in the air, the light of it left standing a moment: from its dip round and back, a breath before it.</summary>
    internal const float DrawIn=.70f,DrawFor=2.3f;
    string RunDrawHeart(Job j,ActorPose a,float age)
    {
        var p=j.P;float u=Math.Clamp((age-DrawIn)/DrawFor,0,1),near=There(age,DrawIn,DrawIn+DrawFor+.12f,.75f);
        p.Blaze.Draws(age>DrawIn-.02f&&age<DrawIn+DrawFor+.03f);
        p.Arm=Sparks.Drawn(GymRest(p),u,near,Sign(p.Side)).Eased(.70f,.26f);
        faces.Add(new(p.Owner,Use.Draw,0,0,0,0,0,.04f*near,.45f*near,.9f*near));Watches(p.Owner,Use.Draw,p.World(TipOf(p)),.7f*near);
        return age>=DrawIn+DrawFor+.12f+.75f?"complete":null;
    }
    // ---- lit: over a lighter in the other hand, or at another that's burning
    string RunSparkLit(Job j,ActorPose a,float age)
    {
        var p=j.P;var t=j.T;if(t==null||!items.ContainsKey(t.Id))return "gone";
        const float come=.80f,leaves=2.05f,go=.75f;float near=There(age,come,leaves,go);bool other=t.Rig.Kind=="sparkler",match=t.Rig.Kind=="match";
        // (held low, across in front of them, its end well off them: below the chest, a good forearm ahead)
        p.Arm=SceneArm.Between(GymRest(p),other?Sparks.Light.To(Sparks.Light.Wrist()+new Vector3(.09f,0,0)):Sparks.Light,near);
        // (where its end is by now, as it's drawn: the flame goes there, from under it. The other forearm comes straight ahead for that, a little in)
        var f=FrontOf(a,t.Side);var tip=Seen(p,TipOf(p));
        if(other)t.Arm=SceneArm.Between(GymRest(t),Sparks.Light.To(Sparks.Light.Wrist()+new Vector3(.09f,0,0)),near);
        else
        {
            // (all of that arm as it's to be too. Once it's nearly there, the hand as much further as its flame's off the end)
            FlameHomes(j,t,f,ArmOf(a),tip-Y*(match?.004f:.010f),near,age);
            t.Arm=SceneArm.Between(Sparks.LighterHad,Sparks.LighterTo.To(Sparks.LighterTo.Wrist()+t.Blaze.Meets),near).Eased(.70f,.26f);
            if(!match)
            {
                float burning=double.IsNaN(j.Burning)||j.Burning<=0?0:1;
                t.Open=MathF.Max(burning,Ease((age-.30f)/.10f))*(1-Ease((age-leaves-.10f)/.10f));t.Action=Ease((age-.62f)/.07f)*(1-Ease((age-leaves)/.12f));t.Flame=MathF.Max(burning,Ease((age-.68f)/.09f))*(1-Ease((age-leaves+.02f)/.06f));
                if(burning==0)Hear(j,0,age-.62f,"strike",t.Grip.At);Hear(j,1,age-leaves-.12f,"close",t.Grip.At);
            }
        }
        if(age>=1.45f&&!p.Lit){if((match||other)&&!t.Lit)return "burnt out";Light(p,true);Hear(j,2,0,"fizz",tip);}
        Watches(p.Owner,Use.LightUp,tip,near);
        return age>=leaves+go?"complete":null;
    }
    /// <summary>How much further that hand goes, for what's at the tip of it to be there as it's drawn.</summary>
    void FlameHomes(Job j,Prop t,Front f,float arm,Vector3 there,float near,float age)
    {
        float dt=j.Was>0?Math.Clamp((float)(clock-j.Was),0,.1f):0;j.Was=clock;if(age<=dt){t.Blaze.MeetsAt(default);return;}
        var off=f.Own(there-Seen(t,TipOf(t)))/MathF.Max(arm,.05f);if(off.Length()>.5f)return;
        t.Blaze.MeetsAt(t.Blaze.Meets+off*(Math.Clamp((near-.80f)/.20f,0,1)*(1-MathF.Exp(-9*dt))));
    }

    // ---- a fuse, of something put down: down to it, the flame held to its end till it's caught, and away
    internal static Vector3 FuseAt(Prop t)=>t.World(CatchAt(t));
    /// <summary>The hand they're lighting a fuse with just now.</summary>
    internal Hand? FuseHand(long who){foreach(var j in jobs)if(j.R.Action==Use.Kindle&&j.P.Owner==who&&j.T?.Rig.Kind=="firework"&&clock-j.Start<2.1)return j.P.Side;return null;}
    string RunFuse(Job j,ActorPose a,float age)
    {
        var p=j.P;var t=j.T;const float come=.80f,catches=1.60f,leaves=1.95f,go=.80f;float near=There(age,come,leaves,go);
        bool lighter=p.Rig.Kind=="lighter",spark=p.Rig.Kind=="sparkler";var f=FrontOf(a,p.Side);float arm=MathF.Max(ArmOf(a),.05f);
        var low=spark?Sparks.AtFuse:Sparks.LighterLow;var fuse=FuseAt(t);var there=fuse+Y*(lighter?-.006f:.002f);
        FlameHomes(j,p,f,arm,there,near,age);
        // (the wrist for that. The body goes down till the arm gets there, easily)
        var from=a.Shoulder(p.Side.Value);var off=f.Own(there-from)/arm+p.Blaze.Meets;var (at,wrist)=Sparks.ToFuse(p,TipOf(p),low,off);low=at;
        if(age<leaves+.1f&&wrist.Length()>.80f)reaches.Add(new(p.Owner,p.Side.Value,from+f.Way(wrist*arm)));
        p.Arm=SceneArm.Between(spark?GymRest(p):Sparks.LighterHad,low.To(wrist),near).Eased(.70f,.26f);
        if(lighter)
        {
            p.Open=Ease((age-.30f)/.10f)*(1-Ease((age-leaves-.10f)/.10f));p.Action=Ease((age-.62f)/.07f)*(1-Ease((age-leaves)/.12f));p.Flame=Ease((age-.68f)/.09f)*(1-Ease((age-leaves+.02f)/.06f));
            Hear(j,0,age-.62f,"strike",p.Grip.At);Hear(j,1,age-leaves-.12f,"close",p.Grip.At);
        }
        // (only by a flame that's there: not with the hand half a metre off it)
        if(age>=catches&&(!t.Lit||Spent(t))){if(!lighter&&!p.Lit)return "burnt out";if(Vector3.Distance(Seen(p,TipOf(p)),fuse)<.30f*arm||age>leaves){if(t.Lit)Fresh(t);Light(t,true);}}
        Watches(p.Owner,Use.Kindle,fuse,near);
        return age>=leaves+go?"complete":null;
    }
}
