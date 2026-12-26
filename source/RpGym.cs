#nullable disable
using GrabbySlappy;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace SlappyProps;

/// <summary>An arm as it's to be: which way its upper half goes, which way the lower one and how that's turned, how the hand's bent on it. By the
/// chest: x to its own side, y up, z ahead. Gone from one to another by these, it's always as long as it is and no wrist bends further than at either end.</summary>
public readonly record struct ArmAt(Vector3 Upper,Quaternion Low,Quaternion Bend)
{
    internal const float U=HandPlace.Upper/HandPlace.Arm,F=HandPlace.Fore/HandPlace.Arm;
    static Vector3 Unit(Vector3 a)=>a.LengthSquared()<1e-12f?Vector3.UnitY:Vector3.Normalize(a);
    static Quaternion Frame(Vector3 z,Vector3 y)
    {
        z=Unit(z);y-=z*Vector3.Dot(y,z);y=y.LengthSquared()<1e-8f?Unit(Vector3.Cross(z,Vector3.UnitX)):Unit(y);var x=Vector3.Cross(y,z);
        return Quaternion.CreateFromRotationMatrix(new(x.X,x.Y,x.Z,0,y.X,y.Y,y.Z,0,z.X,z.Y,z.Z,0,0,0,0,1));
    }
    internal static Quaternion Onto(Vector3 a,Vector3 b)
    {
        a=Unit(a);b=Unit(b);float d=Vector3.Dot(a,b);if(d<-.9999f)return Quaternion.CreateFromAxisAngle(Unit(Vector3.Cross(a,MathF.Abs(a.X)<.9f?Vector3.UnitX:Vector3.UnitY)),MathF.PI);
        var c=Vector3.Cross(a,b);return Quaternion.Normalize(new(c.X,c.Y,c.Z,1+d));
    }
    static Vector3 Between(Vector3 a,Vector3 b,float t)=>Vector3.Transform(a,Quaternion.Slerp(Quaternion.Identity,Onto(a,b),t));
    public static ArmAt Of(Vector3 upper,Vector3 fore,Vector3 fingers,Vector3 palm){var low=Frame(fore,palm);return new(Unit(upper),low,Quaternion.Normalize(Quaternion.Inverse(low)*Frame(fingers,palm)));}
    public Vector3 Fore=>Vector3.Transform(Vector3.UnitZ,Low);
    public Quaternion Hand=>Quaternion.Normalize(Low*Bend);
    public Vector3 Fingers=>Vector3.Transform(Vector3.UnitZ,Hand);
    public Vector3 Palm=>Vector3.Transform(Vector3.UnitY,Hand);
    /// <summary>Off the shoulder, arm lengths.</summary>
    public Vector3 Wrist=>Upper*U+Fore*F;
    public static ArmAt Between(ArmAt a,ArmAt b,float t)=>t<=0?a:t>=1?b:new(Between(a.Upper,b.Upper,t),Quaternion.Normalize(Quaternion.Slerp(a.Low,b.Low,t)),Quaternion.Normalize(Quaternion.Slerp(a.Bend,b.Bend,t)));
    /// <summary>Thrown from the one to the other: the upper arm first, the forearm faster and faster after it, the hand last.</summary>
    public static ArmAt Whip(ArmAt a,ArmAt b,float t)
    {
        t=Math.Clamp(t,0,1);float early=1-MathF.Pow(1-t,1.6f),late=t*t*(1.15f-.15f*t);
        return new(Between(a.Upper,b.Upper,early),Quaternion.Normalize(Quaternion.Slerp(a.Low,b.Low,late)),Quaternion.Normalize(Quaternion.Slerp(a.Bend,b.Bend,late*t)));
    }
    /// <summary>By way of a third: down to straight up is half a turn, there's no telling which way round that would go by itself.</summary>
    public static ArmAt Between(ArmAt a,ArmAt half,ArmAt b,float t)=>t<=0?a:t>=1?b:Between(Between(a,half,t),Between(half,b,t),t);
    /// <summary>How far the forearm turns from the one to the other (radians).</summary>
    public static float Turns(ArmAt a,ArmAt b)=>2*MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Dot(a.Low,b.Low)),0,1));
    /// <summary>The hand bent no further off the forearm than a wrist goes: past 40 degrees less and less, 55 at most.</summary>
    public ArmAt Eased()
    {
        const float from=.70f,more=.26f;var way=Vector3.Transform(Vector3.UnitZ,Bend);float a=MathF.Acos(Math.Clamp(way.Z,-1,1));if(a<=from)return this;
        var axis=Vector3.Cross(way,Vector3.UnitZ);if(axis.LengthSquared()<1e-8f)return this;
        return this with {Bend=Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Unit(axis),a-from-more*(1-MathF.Exp(-(a-from)/more)))*Bend)};
    }
    /// <summary>All of it about the shoulder.</summary>
    public ArmAt Round(Quaternion by)=>this with {Upper=Vector3.Transform(Upper,by),Low=Quaternion.Normalize(by*Low)};
    /// <summary>The wrist there instead, the elbow on the side of it where it is, the hand turned as it was.</summary>
    public ArmAt To(Vector3 wrist)
    {
        float d=wrist.Length();if(d<1e-4f)return this;var way=wrist/d;d=Math.Clamp(d,MathF.Abs(U-F)+.02f,.992f);
        float cos=Math.Clamp((U*U+d*d-F*F)/(2*U*d),-1,1);var out_=Upper-way*Vector3.Dot(Upper,way);out_=Unit(out_.LengthSquared()<1e-6f?new Vector3(.3f,-1,-.2f):out_);
        var up=way*cos+out_*MathF.Sqrt(1-cos*cos);var fore=Unit(way*d-up*U);var low=Quaternion.Normalize(Onto(Fore,fore)*Low);
        return new(up,low,Quaternion.Normalize(Quaternion.Inverse(low)*Hand));
    }
    /// <summary>The hand turned some more, the arm as it is.</summary>
    public ArmAt Turned(Quaternion by)=>this with {Bend=Quaternion.Normalize(Quaternion.Inverse(Low)*by*Hand)};
}

// For the gym, for a hot day: a dumbbell lifted, a fan fanned with, a towel. How the arm has each, moment by moment (how the hand's round it: RpGymHold.cs).
public sealed partial class PropScene
{
    internal static bool Gym(Prop p)=>p.Rig.Kind is "dumbbell" or "fan" or "towel" or "book" or "bubbles" or "ball" or "dart";
    internal static int GymPoses(string kind)=>kind switch{"dumbbell"=>3,"fan"=>3,"towel"=>2,"book" or "bubbles"=>ShelfPoses(kind),"ball" or "dart"=>PlayPoses(kind),_=>1};

    // ---- how each is held
    static readonly ArmAt[] Dumbbell={
        ArmAt.Of(new(.15f,-.985f,-.02f),new(.09f,-.985f,.11f),new(.05f,-.99f,.10f),new(-.985f,-.04f,.14f)),
        Curl(1),
        ArmAt.Of(new(.34f,-.66f,.67f),new(-.03f,.95f,-.31f),new(-.02f,.96f,-.27f),new(-.97f,-.02f,.22f)),
    };
    /// <summary>A curl, so far up: the elbow stays by the side, the palm's turned up as it goes.</summary>
    static ArmAt Curl(float up)
    {
        const float D=MathF.PI/180;float bent=(9+127*up)*D,round=(8+76*Smooth(up/.45f))*D;var (s,c)=MathF.SinCos(bent);
        var fore=new Vector3(.08f-.10f*up,-c,s);var ahead=new Vector3(0,s,c);var palm=Vector3.UnitX*-MathF.Cos(round)+ahead*MathF.Sin(round);
        // (its weight has the wrist back a little)
        return ArmAt.Of(new(.14f-.02f*up,-.985f,-.05f+.17f*up),fore,Vector3.Normalize(fore)-palm*.11f,palm);
    }
    /// <summary>Pressed up over the head, so far. wide: further out, for arms that are short for the head they go past.</summary>
    static ArmAt Pressed(float up,float wide)
    {
        var low=ArmAt.Of(new(.66f,-.62f,.42f),new(-.03f,1,.05f),new(-.02f,1,-.04f),new(-.22f,.05f,.97f));
        var high=ArmAt.Of(new(.24f+.55f*wide,.95f,.16f),new(-.10f+.50f*wide,.99f,.01f),new(-.05f+.35f*wide,1,-.08f),new(-.12f,.08f,.99f));
        return ArmAt.Between(low,high,up);
    }
    // (looked for: the place, then the arm a hand has it there with most easily)
    static readonly ArmAt FanOpen=ArmAt.Of(new(.373f,-.882f,.288f),new(-.319f,.506f,.801f),new(-.277f,.499f,.821f),new(-.850f,.271f,-.451f)),
        FanNear=ArmAt.Of(new(.428f,-.893f,.139f),new(-.413f,.324f,.851f),new(-.668f,.444f,.597f),new(-.617f,.119f,-.778f)),
        FanMouth=ArmAt.Of(new(.697f,-.677f,.237f),new(-.701f,.573f,.423f),new(-.897f,.286f,.337f),new(-.378f,-.103f,-.920f)),
        FanShut=ArmAt.Of(new(.12f,-.985f,.05f),new(-.25f,.10f,.96f),new(-.20f,.12f,.97f),new(-.95f,-.10f,-.20f)),
        TowelHand=ArmAt.Of(new(.13f,-.99f,-.02f),new(.10f,-.985f,.12f),new(.06f,-.99f,.12f),new(-.985f,-.04f,.16f)),
        TowelArm=ArmAt.Of(new(.17f,-.97f,.14f),new(-.30f,.10f,.95f),new(-.34f,-.40f,.85f),new(-.58f,-.72f,-.38f)),
        // (half way up to the face: the forearm out ahead, the palm on its way round)
        TowelHalf=ArmAt.Of(new(.14f,-.86f,.49f),new(-.12f,.08f,.99f),new(-.12f,.11f,.98f),new(-.80f,.59f,-.14f)),
        TowelBrow=ArmAt.Of(new(.131f,-.330f,.935f),new(-.311f,.921f,-.233f),new(-.468f,.866f,.176f),new(-.352f,0,-.936f)),
        TowelCheek=ArmAt.Of(new(.415f,-.481f,.772f),new(-.472f,.823f,-.315f),new(-.391f,.866f,.311f),new(-.622f,0,-.783f)),
        TowelNeck=ArmAt.Of(new(.451f,-.840f,.300f),new(-.512f,.818f,.262f),new(-.292f,.862f,.415f),new(-.704f,.101f,-.704f)),
        SlingUp=ArmAt.Of(new(.279f,-.605f,.745f),new(-.447f,.888f,-.108f),new(-.259f,.946f,-.193f),new(0,-.200f,-.980f)),
        SlingOver=ArmAt.Of(new(.346f,-.678f,.649f),new(-.385f,.920f,-.074f),new(-.259f,.805f,-.534f),new(0,-.552f,-.834f)),
        ScarfUp=ArmAt.Of(new(.309f,-.666f,.679f),new(-.632f,.761f,.149f),new(-.490f,.866f,.100f),new(-.200f,0,-.980f)),
        ScarfOver=ArmAt.Of(new(.360f,-.624f,.694f),new(-.471f,.874f,-.121f),new(-.563f,.811f,-.159f),new(-.251f,-.351f,-.902f)),
        GrabFront=ArmAt.Of(new(.571f,-.816f,.095f),new(-.686f,.110f,.720f),new(-.954f,0,.301f),new(-.301f,0,-.954f));
    /// <summary>Where the lips were, off that shoulder, as all these were looked for (arm lengths, x to its own side).</summary>
    internal static Vector3 LipsUsual=new(-.26f,.27f,.25f);

    /// <summary>Where someone's lips are off that shoulder, as an arm has it.</summary>
    static Vector3 LipsOff(ActorPose a,Hand side)
    {
        var f=FrontOf(a,side);float s=f.S;var v=Vector3.Transform(a.Lips.At-a.Shoulder(side),Quaternion.Inverse(f.Chest))/(a.Reach/1.14f);return v with {X=v.X*s};
    }
    /// <summary>One that goes to the face: there, however tall they are and wherever they look.</summary>
    ArmAt ByFace(Prop p,ArmAt arm)
    {
        if(p.Side is not {} side||!actors.TryGetValue(p.Owner,out var a))return arm;
        var off=LipsOff(a,side)-LipsUsual;p.FaceOff=p.FaceSeen?Vector3.Lerp(p.FaceOff,off,1-MathF.Exp(-9*gymStep)):off;p.FaceSeen=true;
        return arm.To(arm.Wrist+Vector3.Clamp(p.FaceOff,new(-.5f),new(.5f)));
    }
    ArmAt GymPose(Prop p,int pose)=>p.Rig.Kind switch{
        "dumbbell"=>Dumbbell[Math.Clamp(pose,0,2)],
        "book" or "bubbles"=>ShelfPose(p,pose),
        "fan"=>pose switch{1=>ByFace(p,FanMouth),2=>FanShut,_=>FanOpen},
        "purse"=>BagAt(p,pose),
        "towel"=>pose==1?TowelArm:TowelHand,
        _=>PlayPose(p,pose)};

    /// <summary>The arm for one that's only held: over from how it was to how it's to be, never quite still.</summary>
    ArmAt GymRest(Prop p)
    {
        var to=GymPose(p,p.Pose);float k=Smooth((float)(clock-p.PosedAt)/PoseTakes(p));if(k<1&&p.PosedFrom is {} from)to=ArmAt.Turns(from,to)>2.4f?ArmAt.Between(from,p.Rig.Kind is "towel" or "purse"?TowelHalf:Curl(.5f),to,k):ArmAt.Between(from,to,k);
        float t=(float)(clock%10000)+(p.Id&15)*.7f;
        return to.Round(Quaternion.CreateFromYawPitchRoll(.008f*MathF.Sin(t*.9f),.011f*MathF.Sin(t*1.45f),.006f*MathF.Sin(t*.67f+1)));
    }
    static readonly ArmAt WoundBack=ArmAt.Of(new(.80f,.02f,.10f),new(.12f,.93f,-.34f),new(.08f,.90f,-.43f),new(-.12f,.42f,.90f)),ThrowOut=ArmAt.Of(new(.440f,-.526f,.728f),new(-.314f,.713f,.627f),new(-.259f,.638f,.725f),new(0,-.751f,.661f)),
        ThrownOut=ArmAt.Of(new(.30f,-.10f,.95f),new(-.20f,.25f,.95f),new(-.16f,.05f,.98f),new(-.05f,-.95f,.15f));
    /// <summary>Wound up to throw it (0 to 1): back over the shoulder, then forward, quicker and quicker.</summary>
    ArmAt GymWind(Prop p,float wound)
    {
        float back=Smooth(wound/.56f),on=Math.Clamp((wound-.56f)/.44f,0,1);on*=on;
        return ArmAt.Between(p.Rig.Kind=="towel"?ArmAt.Between(GymRest(p),TowelHalf,WoundBack,back):ArmAt.Between(GymRest(p),WoundBack,back),ArmAt.Between(ThrowOut,ThrownOut,on),on);
    }
    void GymPosed(Prop p){p.PosedFrom=p.Arm;p.PosedAt=p.Arm==null?-9:clock;}
    /// <summary>Folded: held so, or on its way to somewhere.</summary>
    internal static bool FanShuts(Prop p)=>p.Pose==2&&!p.Fanning||p.Placing;
    float gymStep;
    /// <summary>(Every moment) a fan on its way open or shut.</summary>
    void GymLives(Prop p,float dt)
    {
        gymStep=dt;ShelfLives(p,dt);if(p.Rig.Kind!="fan")return;
        float to=p.Placed?p.Spread>.5f?1:0:FanShuts(p)?0:1;if(!p.SpreadKnown){p.Spread=to;p.SpreadKnown=true;}
        p.Spread=to>p.Spread?MathF.Min(1,p.Spread+dt/.30f):MathF.Max(0,p.Spread-dt/.36f);
    }
    void SampleGym(Prop p)
    {
        if(p.Rig.Folds.Length!=4)return;
        // (thrown open: a little too far, and back)
        var f=p.Rig.Folds;int n=(int)f[1];float u=p.Spread,k=u>=1?1:u*u*(3-2*u)*(1+.05f*MathF.Sin(MathF.PI*u));
        for(int i=0;i<n;i++){float x=2f*i/(n-1)-1;p.Parts[(int)f[0]+i]=new(default,Rot(Y,(f[3]*k+f[2]*(1-k)-f[3])*.5f*x*MathF.PI/180),Vector3.One);}
    }

    // ---- lifted, up and down, till it's stopped: one arm, or the two in turn if there's one in each hand
    const float LiftIn=.70f,LiftEvery=2.05f,LiftUp=.72f,LiftStay=.14f,LiftDown=1.02f;
    /// <summary>How far down a curl goes between two lifts: the forearm just under level, the weight still on the arm.</summary>
    const float LiftLow=.47f;
    static float Lifted(float t)=>t<=0?0:t<LiftUp?Smooth(t/LiftUp):t<LiftUp+LiftStay?1:1-Smooth((t-LiftUp-LiftStay)/LiftDown);
    string RunLift(Job j,ActorPose a,float age)
    {
        var p=j.P;bool press=j.R.Action==Use.Press;bool two=j.T!=null;float every=two?LiftEvery*1.12f:LiftEvery;
        // (stopped: the one it's at finished, no other begun)
        float at=age-LiftIn,last=age<j.Hold?float.PositiveInfinity:MathF.Max(0,MathF.Ceiling((j.Hold-LiftIn-.12f)/every))*every;
        float wide=Math.Clamp((LipsOff(a,p.Side.Value).Y-.30f)/.35f,0,1),effort=0;
        void Do(Prop q,float t,bool first)
        {
            float end=last;var rest=GymRest(q);float gone=MathF.Max(0,t-end),into=Smooth((at+LiftIn)/LiftIn)*(1-Smooth(gone/.6f));
            float rep=MathF.Floor(MathF.Max(t,0)/every),u=t<0||t>=end?0:Lifted(t-rep*every);
            // (no two quite the same)
            float some=MathF.Sin(rep*2.4f+(q.Id&7));u*=1-.035f-.035f*some;if(!press)u=LiftLow+(1-LiftLow)*u;
            var lifted=(press?Pressed(u,wide):Curl(u)).Round(Rot(Z,.012f*some*u));
            // (off the shoulder and down again: out ahead, not back through the elbow)
            q.Arm=!press&&q.Pose==2?ArmAt.Between(rest,Curl(.5f),lifted,into):ArmAt.Between(rest,lifted,into);
            if(t>=0&&t<end){float s=t-rep*every;effort=MathF.Max(effort,Ease((s-.05f)/.25f)*(1-Ease((s-LiftUp-.05f)/.45f)));}
        }
        Do(p,at,true);if(two)Do(j.T,at-every*.5f,false);
        if(effort>.01f)faces.Add(new(p.Owner,j.R.Action,.05f*effort,.30f*effort,0,0,0,.16f*effort,0,effort));
        // (the first one or two are looked at)
        if(!press&&at>0&&at<2*every)Watches(p.Owner,j.R.Action,p.Grip.At,.42f*Smooth(at/.6f)*(1-Smooth((at-every*1.5f)/.8f)));
        return at>=last+(two?every*.5f:0)+.6f?"complete":null;
    }

    // ---- fanned: to the face and off it, most of it the forearm turning, some the wrist, a little the elbow. Quicker, slower, a moment's rest
    const float FanIn=.55f;
    string RunFan(Job j,ActorPose a,float age)
    {
        var p=j.P;bool stop=age>=j.Hold;float near=stop?MathF.Min(1,j.Hold/FanIn)*(1-Smooth((age-j.Hold)/FanIn)):Smooth(age/FanIn);p.Fanning=!stop;
        bool mouth=p.Pose==1;float t=MathF.Max(0,age-FanIn*.7f);
        float slow=.5f+.5f*MathF.Sin(t*.55f-1.2f),much=(mouth?.34f:1)*(.80f+.20f*slow)*near*Smooth(t/.5f);
        float turn=MathF.Tau*(mouth?.95f:1.45f)*(t+.10f*MathF.Sin(t*.55f));
        // (on to the face a little quicker than back: the wrist after the arm, the elbow ahead of both)
        float s=MathF.Sin(turn+.16f*MathF.Sin(turn)),late=MathF.Sin(turn-.45f),first=MathF.Sin(turn+.35f);
        var arm=ArmAt.Between(GymRest(p),mouth?ByFace(p,FanMouth):ByFace(p,FanNear),near);
        // (its own up is along the hand to the thumb's side: turned about that it only twists. It's about the fingers that it goes to and fro)
        var fingers=arm.Fingers;var thumb=Vector3.Transform(X,arm.Hand);
        arm=arm with {Low=Quaternion.Normalize(Quaternion.CreateFromAxisAngle(arm.Fore,FanWay*FanArm*much*late)*arm.Low)};
        arm=arm.Turned(Quaternion.CreateFromAxisAngle(fingers,FanWay*FanWrist*much*s)*Quaternion.CreateFromAxisAngle(thumb,FanFlex*much*late));
        p.Arm=arm.To(arm.Wrist+new Vector3(-.10f,.03f,-.55f)*(FanElbow*much*first));
        faces.Add(new(p.Owner,Use.Fan,0,.06f*near,0,0,0,.20f*near,.22f*near,.8f*near));
        return stop&&age-j.Hold>=FanIn?"complete":null;
    }
    const float FanWay=1,FanArm=.28f,FanWrist=.36f,FanFlex=.12f,FanElbow=.09f;

    // ---- a towel: over the face with it, over a shoulder, round the neck, off again
    const float WipeIn=.75f,WipeFor=3.6f;
    string RunWipe(Job j,ActorPose a,float age)
    {
        var p=j.P;float u=age-WipeIn,near=Smooth(age/WipeIn)*(1-Smooth((u-WipeFor)/.8f));
        ArmAt brow=ByFace(p,TowelBrow),cheek=ByFace(p,TowelCheek),neck=ByFace(p,TowelNeck);
        // (across the brow and back, down the cheek, dabbed at the neck)
        float x=u<1.3f?.5f-.5f*MathF.Cos(MathF.Tau*Math.Clamp(u/1.3f,0,1)):0;var at=brow.To(brow.Wrist-X*(.13f*x));
        at=ArmAt.Between(at,cheek,Smooth((u-1.2f)/.5f));at=ArmAt.Between(at,neck,Smooth((u-2.2f)/.5f));
        float dab=u>2.6f?MathF.Sin((u-2.6f)*MathF.Tau*1.5f)*(1-Smooth((u-3.4f)/.3f)):0;at=at.To(at.Wrist+new Vector3(.02f,0,.03f)*MathF.Max(0,dab));
        p.Arm=ArmAt.Between(GymRest(p),TowelHalf,at,near);p.Dabs=near;
        float shut=Ease((u+.2f)/.25f)*(1-Ease((u-2.0f)/.3f));faces.Add(new(p.Owner,Use.Wipe,0,.05f*near,0,0,0,.85f*shut+.1f*near,0,near));
        return u>=WipeFor+.8f?"complete":null;
    }
    const float SlingUpFor=.74f,SlingLet=1.15f,SlingDone=2.0f;
    /// <summary>Which shoulder, or the neck: 1 the left one, 2 the right one, 3 round the neck.</summary>
    static int WornBy(Use use,Hand side)=>use==Use.Scarf?3:Sign(side)>0?1:2;
    string RunSling(Job j,ActorPose a,float age)
    {
        var p=j.P;bool neck=j.R.Action==Use.Scarf;var up=neck?ScarfUp:SlingUp;p.PosedFrom=null;var over=neck?ScarfOver:SlingOver;
        // (a bag that's on the shoulder already, a hand on its strap: let go of, that's all)
        if(p.Rig.Kind=="purse"&&p.Pose==OnStrap)
        {
            p.Lays=1;p.LaysOn=WornBy(j.R.Action,p.Side.Value);p.HoldOpen=Ease(age/.14f);p.Arm=ArmAt.Between(BagStrap,BagDown,Smooth((age-.08f)/.52f));if(age<.62f)return null;
            p.Worn=p.LaysOn;p.Side=null;p.Held=null;p.Arm=null;p.Pose=0;return "complete";
        }
        var rest=GymRest(p);float back=Smooth((age-SlingLet-.05f)/(SlingDone-SlingLet-.05f));
        var at=ArmAt.Between(ArmAt.Between(rest,up,Smooth(age/SlingUpFor)),over,Smooth((age-SlingUpFor*.62f)/(SlingLet-SlingUpFor*.62f)));
        p.Arm=ArmAt.Between(at,rest,back);p.Lays=Smooth((age-SlingUpFor+.08f)/.64f);p.HoldOpen=Ease((age-SlingLet)/.12f)*(1-back);p.LaysOn=WornBy(j.R.Action,p.Side.Value);
        if(age<SlingDone)return null;
        p.Worn=p.LaysOn;p.Side=null;p.Held=null;p.Arm=null;if(p.Rig.Kind=="purse")p.Pose=0;return "complete";
    }
    const float OffThere=.80f,OffDone=2.0f;
    string RunTakeOff(Job j,ActorPose a,float age)
    {
        // (taken by its front end, drawn off over the shoulder)
        // (a bag: by its strap, off the shoulder it's on)
        var p=j.P;var grab=p.Rig.Kind!="purse"?GrabFront:p.LaysOn==(Sign(p.Side.Value)>0?1:2)?SlingOver:BagAcross;var rest=GymRest(p);
        p.Arm=age<OffThere+.05f?ArmAt.Between(rest,grab,Smooth(age/OffThere)):ArmAt.Between(grab,rest,Smooth((age-OffThere-.05f)/(OffDone-OffThere-.05f)));
        p.Lays=1-Smooth((age-OffThere)/.58f);p.HoldOpen=1-Ease((age-OffThere+.12f)/.14f);
        if(age>=OffThere)p.Worn=0;
        return age>=OffDone?"complete":null;
    }
    /// <summary>What someone has on: over a shoulder, round the neck.</summary>
    public Prop Wearing(long actor){foreach(var p in items.Values)if(p.Owner==actor&&p.Worn>0&&p.Side==null)return p;return null;}
    /// <summary>(a pair's, one that's been kept: on already)</summary>
    public void Wear(long id,int where)
    {
        if(!items.TryGetValue(id,out var p)||p.Busy||!Slings(p.Rig)||where<1||where>(p.Rig.Kind=="towel"?3:2))return;
        p.Side=null;p.Mouth=false;p.Held=null;p.Worn=where;p.LaysOn=where;p.Arm=null;Rest(p);
    }
    Pose WornPose(Prop p){var f=FrontOf(actors[p.Owner],null);return new(f.Middle,f.Chest);}
    static bool GymGoesOn(Use use)=>use is Use.Curl or Use.Press or Use.Fan or Use.Read or Use.Blow or Use.Dribble or Use.Juggle;
}
