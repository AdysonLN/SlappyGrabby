using Ape.Posing;
#nullable disable
using GrabbySlappy;
using System;
using System.Collections.Generic;
using System.Numerics;

namespace SlappyProps;

/// <summary>How a firework's set: what it opens into (a battery: which show), its two colours (-1: a new one each time), how high (metres), its
/// own number - all that comes of it follows from that - and since when it's going (tenths of a second of the world's clock; 0: not told). How
/// big it opens and how fast a battery goes (hundredths), how many times over it does its show.</summary>
public readonly record struct FireSet(int Style,int A,int B,int High,int Seed,long Since,int Wide=100,int Pace=100,int Rounds=1)
{
    public static readonly FireSet Usual=new(0,-1,-1,24,1,0);
    public const int Lowest=10,Highest=120,Least=50,Most=200,MostRounds=4;
    public string Said()=>FormattableString.Invariant($"{(Style<=(int)FireStyle.Saturn?Style:(int)FireShow.Like((FireStyle)Style))}:{A}:{B}:{High}:{Seed}:{Since}");   // (a burst older ones don't know: the one that's most like it)
    /// <summary>What came later, for whoever knows of it: an older plugin shows it plain. Nothing: there's nothing to add.</summary>
    public string More()=>Style<=(int)FireStyle.Saturn&&Wide==100&&Pace==100&&Rounds==1?string.Empty:FormattableString.Invariant($"{Style}:{Wide}:{Pace}:{Rounds}");
    public FireSet With(string more)
    {
        var w=more.Split(':');if(w.Length<4)return this;Span<int> n=stackalloc int[4];for(int i=0;i<4;i++)if(!int.TryParse(w[i],System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out n[i]))return this;
        return this with {Style=Math.Clamp(n[0],0,31),Wide=Math.Clamp(n[1],Least,Most),Pace=Math.Clamp(n[2],Least,Most),Rounds=Math.Clamp(n[3],1,MostRounds)};
    }
    public static FireSet? Read(string said)
    {
        var w=said.Split(':');if(w.Length is not (6 or 7))return null;Span<long> n=stackalloc long[6];
        for(int i=0;i<6;i++)if(!long.TryParse(w[i],System.Globalization.NumberStyles.AllowLeadingSign,System.Globalization.CultureInfo.InvariantCulture,out n[i]))return null;
        return new((int)Math.Clamp(n[0],0,31),(int)Math.Clamp(n[1],-1,FireShow.Hues.Length-1),(int)Math.Clamp(n[2],-1,FireShow.Hues.Length-1),(int)Math.Clamp(n[3],3,Highest),(int)Math.Clamp(n[4],1,99999),Math.Clamp(n[5],0,Round-1));
    }
    /// <summary>The world's clock, tenths of a second, round and round (eleven days).</summary>
    public const long Round=10_000_000;
    public static long Now()=>Math.Max(1,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()/100%Round);
    /// <summary>How many seconds ago that was. Less than nothing: their clock's ahead.</summary>
    public static float Ago(long since,long now){long d=(now-since)%Round;if(d<-Round/2)d+=Round;if(d>Round/2)d-=Round;return d/10f;}
}

public sealed partial class Prop
{
    public FireSet Fire {get;internal set;}=FireSet.Usual;
    internal double Ahead;                                      // (how long it had been going when it was lit here: seconds)
    internal FireShow Does;internal FireSet DoesOf;
    internal Vector3 Meets;                                     // (a lighter brought to one: how much further that hand's to go, arm lengths)
    internal bool Drawing;                                      // (a sparkler: what it draws in the air is to be left standing a while)
}

// A sparkler, what's put down and lit by its fuse. How long each burns, what of its model goes with that, and the arm that waves one about.
// (What there is to see: FireShow.cs. Where it's drawn, heard, set: RpFireworks.cs)
public sealed partial class PropScene
{
    /// <summary>Lit where it stands, by a flame brought to it.</summary>
    internal static bool Fused(Prop p)=>p.Rig.Kind is "hookah" or "firework";
    internal const float SparkLasts=75,SparkWhole=.97f;          // (seconds; as good as new)
    /// <summary>How long it's been going. Not lit: less than nothing.</summary>
    internal float FireAge(Prop p)=>p.Lit?(float)(clock-p.LitAt+p.Ahead):-1;
    /// <summary>What it does once it's lit: the same for everyone, by how it's set.</summary>
    internal static FireShow ShowOf(Prop p)
    {
        var of=p.Fire with {Since=0};if(p.Does!=null&&p.DoesOf==of)return p.Does;
        Vector3? Hue(int i)=>i<0||i>=FireShow.Hues.Length?null:FireShow.Hues[i].At;
        p.DoesOf=of;return p.Does=FireShow.Of(p.Rig.Fires,of.Style,Hue(of.A),Hue(of.B),of.High,of.Seed,of.Wide/100f,of.Pace/100f,of.Rounds);
    }
    internal bool FireOver(Prop p)=>p.Lit&&FireAge(p)>ShowOf(p).Ends;
    /// <summary>One that's gone off, nothing left in it: a flame to it, and there's a new one in.</summary>
    internal bool Spent(Prop p)=>p.Rig.Kind=="firework"&&FireOver(p);
    /// <summary>Somebody's at its fuse.</summary>
    internal bool AtFuse(long id){foreach(var j in jobs)if(j.R.Action==Use.Kindle&&j.T?.Id==id)return true;return false;}
    /// <summary>A new one in it, as it was set. Its number follows from the one before: the same for everybody who sees it lit.</summary>
    void Fresh(Prop p){Light(p,false);p.Ahead=0;p.Fill=1;p.Fire=p.Fire with {Seed=(int)(p.Fire.Seed*48271L%99991)+1,Since=0};}
    /// <summary>(A pair's) told of anew while it's still thought to be the old one going: that's another one, just lit.</summary>
    internal void Relit(long id){if(items.TryGetValue(id,out var p)&&p.Rig.Kind=="firework"&&p.Lit){Light(p,false);Light(p,true);}}
    /// <summary>How much of the fuse is left.</summary>
    internal float FuseLeft(Prop p)=>p.Lit?Math.Clamp(1-FireAge(p)/FireShow.Fuse,0,1):1;
    internal bool SetFire(long id,FireSet to){if(!items.TryGetValue(id,out var p)||p.Rig.Kind is not ("firework" or "sparkler"))return false;p.Fire=to;return true;}
    /// <summary>A new one in its place.</summary>
    internal bool Renew(long actor,long id,int seed)
    {
        if(!items.TryGetValue(id,out var p)||p.Owner!=actor||p.Busy||p.Rig.Kind is not ("firework" or "sparkler"))return false;
        Light(p,false);p.Ahead=0;p.Fill=1;p.Fire=p.Fire with {Seed=Math.Clamp(seed,1,99999),Since=0};return true;
    }
    /// <summary>(A pair's) it was lit here a moment ago, by someone here: they've not said so yet.</summary>
    internal bool JustLit(long id)=>items.TryGetValue(id,out var p)&&p.Lit&&p.Rig.Kind=="firework"&&clock-p.LitAt<1.6;

    const float FuseReach=4.2f;                                  // (arms: a fuse is low down, and they walk up to it)
    static float SparkZ(Prop p)=>p.Rig.Burn[0]+(p.Rig.Burn[1]-p.Rig.Burn[0])*p.Fill;
    void SparkLives(Prop p,float dt)
    {
        GymLives(p,dt);if(!p.Lit)return;
        p.Fill=MathF.Max(0,p.Fill-dt/SparkLasts);if(p.Fill<=0)Light(p,false);
    }
    void SampleFire(Prop p)
    {
        var r=p.Rig;var b=p.Parts;
        if(r.Kind=="sparkler")
        {
            // (what's burnt off is gone, from its end down; there it's white hot)
            float z=SparkZ(p);var end=new Vector3(0,0,r.Burn[1]);b[2]=Part.Move(Z*(z-r.Burn[1]));
            b[3]=p.Lit?Part.Map(end,end+Z*(z-r.Burn[1]),Quaternion.Identity,Vector3.One):Gone(end);return;
        }
        float age=FireAge(p),left=FuseLeft(p);var root=new Vector3(r.Fuse);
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
    static readonly ArmSample SparkOut=ArmSample.Of(new(.365f,-.827f,.428f),new(.025f,.346f,.938f),new(.100f,.163f,.982f),new(-.995f,-.005f,.102f)),
        SparkHigh=ArmSample.Of(new(.579f,.574f,.579f),new(0,.968f,.251f),new(.200f,.958f,.208f),new(.109f,-.233f,.966f)),
        SparkLow=ArmSample.Of(new(.432f,-.886f,-.167f),new(.323f,-.829f,.456f),new(.365f,-.839f,.405f),new(-.924f,-.380f,.045f)),
        SparkLight=ArmSample.Of(new(.416f,-.893f,.170f),new(-.398f,-.051f,.916f),new(-.358f,-.114f,.927f),new(-.753f,-.551f,-.359f)),
        LighterHad=ArmSample.Of(new(.433f,-.901f,-.030f),new(-.332f,.020f,.943f),new(-.209f,.090f,.974f),new(-.971f,.099f,-.217f)),   // (how a lighter's only held)
        LighterTo=ArmSample.Of(new(.324f,-.735f,.595f),new(-.321f,.113f,.940f),new(-.272f,.054f,.961f),new(-.936f,-.247f,-.251f)),
        LighterLow=ArmSample.Of(new(.365f,-.881f,.302f),new(-.064f,-.507f,.860f),new(-.030f,-.489f,.872f),new(-.988f,-.116f,-.099f)),     // (leant over to something low)
        SparkFuse=ArmSample.Of(new(.540f,-.823f,.176f),new(-.286f,-.588f,.757f),new(-.172f,-.835f,.523f),new(-.984f,.118f,-.135f)),
        SparkWave=ArmSample.Of(new(.680f,-.669f,.299f),new(.278f,.496f,.823f),new(.466f,.343f,.816f),new(-.787f,-.261f,.559f)),
        SparkDraw=SparkOut.To(SparkOut.Wrist()+new Vector3(.03f,-.07f,.02f));
    internal const int SparkPoses=3;
    static ArmSample SparkAt(int pose)=>pose switch{1=>SparkHigh,2=>SparkLow,_=>SparkOut};

    // ---- waved about, till it's stopped: a figure of eight lying on its side, never twice quite the same; now and then once round
    const float WaveIn=.55f;
    string RunWave(Job j,ActorPose a,float age)
    {
        var p=j.P;bool stop=age>=j.Hold||!p.Lit;if(!p.Lit&&float.IsPositiveInfinity(j.Hold))j.Hold=age;
        float near=stop?MathF.Min(1,j.Hold/WaveIn)*(1-Smooth((age-j.Hold)/WaveIn)):Smooth(age/WaveIn),t=MathF.Max(0,age-.2f);
        // (out at their side, wide, all of the arm in it. Quicker, slower)
        float turn=MathF.Tau*(.62f*t+.10f*MathF.Sin(t*.62f)+.05f*MathF.Sin(t*1.71f)),wide=.23f*(1+.18f*MathF.Sin(t*.47f+1)),tall=.12f*(1+.30f*MathF.Sin(t*.71f));
        // (eight, then a while of circles, over from the one to the other)
        float round=Smooth((MathF.Sin(t*.38f-.6f)-.15f)/.5f);var (s,c)=MathF.SinCos(turn);var (s2,_)=MathF.SinCos(2*turn);
        var at=new Vector3(.08f+wide*s,tall*(s2*(1-round)+1.7f*c*round),-.07f*s*s);
        var rest=GymRest(p);var wave=p.Pose==1?SparkHigh:SparkWave;
        // (the hand goes with the forearm, the stick comes after it: that's how it stays easy on the wrist)
        wave=wave.To(wave.Wrist()+(p.Pose==1?at with {X=.62f*at.X,Y=.5f*at.Y}:at)*near) with {Bend=wave.Bend};
        var arm=SceneArm.Between(rest,wave.TurnHand(Quaternion.CreateFromAxisAngle(Z,.05f*c*near)),near);
        p.Arm=arm.Eased(.70f,.26f);
        faces.Add(new(p.Owner,Use.Wave,0,0,0,0,0,.05f*near,.55f*near,.9f*near));Watches(p.Owner,Use.Wave,p.World(TipOf(p)),.45f*near);
        return stop&&age-j.Hold>=WaveIn?"complete":null;
    }
    /// <summary>A heart drawn in the air, the light of it left standing a moment: from its dip round and back, a breath before it.</summary>
    internal const float DrawIn=.70f,DrawFor=2.3f;
    string RunDrawHeart(Job j,ActorPose a,float age)
    {
        var p=j.P;float u=Math.Clamp((age-DrawIn)/DrawFor,0,1),near=There(age,DrawIn,DrawIn+DrawFor+.12f,.75f);
        // (drawn from where they stand: on its right side from the front. Slower round the point)
        var at=HeartAt(u);float side=Sign(p.Side);var rest=GymRest(p);
        var off=new Vector3(at.X*side,at.Y,0)*.28f;p.Drawing=age>DrawIn-.02f&&age<DrawIn+DrawFor+.03f;
        // (the hand goes a third of the way with the forearm)
        var arm=SparkDraw.To(SparkDraw.Wrist()+off);arm=arm with {Bend=Quaternion.Slerp(arm.Bend,SparkDraw.Bend,.35f)};
        p.Arm=SceneArm.Between(rest,arm,near).Eased(.70f,.26f);
        faces.Add(new(p.Owner,Use.Draw,0,0,0,0,0,.04f*near,.45f*near,.9f*near));Watches(p.Owner,Use.Draw,p.World(TipOf(p)),.7f*near);
        return age>=DrawIn+DrawFor+.12f+.75f?"complete":null;
    }
    /// <summary>Round a heart, from its dip (0) to its dip (1): evenly, but for a moment longer at its two points.</summary>
    internal static Vector2 HeartAt(float u)
    {
        u=u-.045f*MathF.Sin(4*MathF.PI*u)/MathF.PI;var all=FireShow.Points(FireStyle.Heart);float k=Math.Clamp(u,0,1)*all.Length;int i=(int)k;
        return Vector2.Lerp(all[i%all.Length],all[(i+1)%all.Length],k-i);
    }

    // ---- lit: over a lighter in the other hand, or at another that's burning
    string RunSparkLit(Job j,ActorPose a,float age)
    {
        var p=j.P;var t=j.T;if(t==null||!items.ContainsKey(t.Id))return "gone";
        const float come=.80f,leaves=2.05f,go=.75f;float near=There(age,come,leaves,go);bool other=t.Rig.Kind=="sparkler",match=t.Rig.Kind=="match";
        // (held low, across in front of them, its end well off them: below the chest, a good forearm ahead)
        p.Arm=SceneArm.Between(GymRest(p),other?SparkLight.To(SparkLight.Wrist()+new Vector3(.09f,0,0)):SparkLight,near);
        // (where its end is by now, as it's drawn: the flame goes there, from under it. The other forearm comes straight ahead for that, a little in)
        var f=FrontOf(a,t.Side);var tip=Seen(p,TipOf(p));
        if(other)t.Arm=SceneArm.Between(GymRest(t),SparkLight.To(SparkLight.Wrist()+new Vector3(.09f,0,0)),near);
        else
        {
            // (all of that arm as it's to be too. Once it's nearly there, the hand as much further as its flame's off the end)
            FlameHomes(j,t,f,ArmOf(a),tip-Y*(match?.004f:.010f),near,age);
            t.Arm=SceneArm.Between(LighterHad,LighterTo.To(LighterTo.Wrist()+t.Meets),near).Eased(.70f,.26f);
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
        float dt=j.Was>0?Math.Clamp((float)(clock-j.Was),0,.1f):0;j.Was=clock;if(age<=dt){t.Meets=default;return;}
        var off=OwnOf(f,there-Seen(t,TipOf(t)))/MathF.Max(arm,.05f);if(off.Length()>.5f)return;
        t.Meets+=off*(Math.Clamp((near-.80f)/.20f,0,1)*(1-MathF.Exp(-9*dt)));if(t.Meets.Length()>.25f)t.Meets=Vector3.Normalize(t.Meets)*.25f;
    }
    static Vector3 OwnOf(Front f,Vector3 way)=>Mir(Vector3.Transform(way,Quaternion.Inverse(f.Chest)),f.S);

    // ---- a fuse, of something put down: down to it, the flame held to its end till it's caught, and away
    /// <summary>Where that hand's wrist is for its flame to be there (off it, arm lengths, their own frame).</summary>
    static Vector3 FlameOff(Prop p,ArmSample low)
    {
        // (as each is held: so far along the fingers, out of the palm, up by the thumb. Metres on a hand of an arm of 46 cm)
        float up=(TipOf(p)-p.Rig.Anchor).Z*p.Size;
        var (along,out_,by)=p.Rig.Kind switch{"sparkler"=>(.067f+.65f*up,.022f+.08f*up,.001f+.75f*up),"match"=>(.089f,.061f,.021f+up),_=>(.084f+.09f*up,.013f+.10f*up,.011f+up)};
        return (low.Fingers*along+low.Palm*out_+Vector3.Transform(Vector3.UnitX,low.Hand)*by)/.4604f;
    }
    internal static Vector3 FuseAt(Prop t)=>t.World(CatchAt(t));
    /// <summary>The hand they're lighting a fuse with just now.</summary>
    internal Hand? FuseHand(long who){foreach(var j in jobs)if(j.R.Action==Use.Kindle&&j.P.Owner==who&&j.T?.Rig.Kind=="firework"&&clock-j.Start<2.1)return j.P.Side;return null;}
    string RunFuse(Job j,ActorPose a,float age)
    {
        var p=j.P;var t=j.T;const float come=.80f,catches=1.60f,leaves=1.95f,go=.80f;float near=There(age,come,leaves,go);
        bool lighter=p.Rig.Kind=="lighter",spark=p.Rig.Kind=="sparkler";var f=FrontOf(a,p.Side);float arm=MathF.Max(ArmOf(a),.05f);
        var low=spark?SparkFuse:LighterLow;var fuse=FuseAt(t);var there=fuse+Y*(lighter?-.006f:.002f);
        FlameHomes(j,p,f,arm,there,near,age);
        // (the wrist for that. The body goes down till the arm gets there, easily)
        var from=a.Shoulder(p.Side.Value);var off=OwnOf(f,there-from)/arm+p.Meets;var wrist=off-FlameOff(p,low);
        // (all of the arm round to where that is, the hand with it: the wrist stays as good as straight, wherever it's to go)
        var first=low;for(int i=0;i<3;i++){low=first.About(Quaternion.Slerp(Quaternion.Identity,SceneArm.Onto(first.Wrist(),wrist),.9f));wrist=off-FlameOff(p,low);}
        if(age<leaves+.1f&&wrist.Length()>.80f)reaches.Add(new(p.Owner,p.Side.Value,from+f.Way(wrist*arm)));
        p.Arm=SceneArm.Between(spark?GymRest(p):LighterHad,low.To(wrist),near).Eased(.70f,.26f);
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
