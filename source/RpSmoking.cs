#nullable disable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace SlappyProps;

// Smoking: how a cigarette's held (easy, raised by the face, pinched - either way round, cupped to the mouth), hung from the lips with the hands
// free, and lit - in the lips, a lighter under it in one hand, the other round the flame.
public readonly record struct Assist(Vector3 At,Vector3 Toward,Vector3 Up);     // an empty hand's round something: where, which way its palm looks, its thumb's side

public sealed partial class PropScene
{
    public const int SmokePoses=5;
    readonly Dictionary<(long,Hand),Assist> assists=new();
    public Assist? AssistOf(long actor,Hand hand)=>assists.TryGetValue((actor,hand),out var a)?a:null;
    static Hand Other(Hand h)=>h==Hand.Left?Hand.Right:Hand.Left;
    public Prop InMouth(long actor){foreach(var p in items.Values)if(p.Owner==actor&&p.Mouth&&p.Side==null)return p;return null;}

    public bool SetPose(long actor,long id,int pose)
    {
        if(!items.TryGetValue(id,out var p)||p.Owner!=actor||p.Rig.Kind is not ("smoke" or "purse" or "pistol" or "dumbbell" or "fan" or "towel" or "book" or "bubbles" or "ball" or "dart" or "hoop" or "dartboard" or "drink")||pose<0||pose>=(p.Rig.Kind=="purse"?BagPoses(p.Rig):p.Rig.Kind=="pistol"?PistolPoses.Length:Fixture(p.Rig.Kind)?PlayPoses(p.Rig.Kind):Gym(p)?GymPoses(p.Rig.Kind):SmokePoses))return false;
        if(Gym(p)&&p.Pose!=pose)GymPosed(p);else if(p.Rig.Kind=="purse"&&p.Pose!=pose){if(pose==OnStrap&&!Slings(p.Rig))return false;BagPosed(p,pose);}
        if(p.Rig.Kind=="drink"&&pose>0&&(pose>2||TopHold.Of(p.Type,p.Rig)==null))return false;
        p.Pose=pose;return true;
    }
    public bool SetLips(long actor,long id,float lips)
    {
        if(!items.TryGetValue(id,out var p)||p.Owner!=actor||!p.Lipping||!float.IsFinite(lips))return false;
        p.Lips=Math.Clamp(lips,-1,1);return true;
    }
    // (put in at the middle, by a hand; let go of, it goes over to where it sits. Back to the middle for the hand that takes it out)
    static void SettleLips(Prop p,float dt)
    {
        float to=p.Mouth&&p.Side==null?p.Lips:0;
        // (setting off and stopping softly)
        const float stiff=11;dt=Math.Clamp(dt,0,.25f);
        float gap=p.Aside-to,push=(p.AsideBy+gap*stiff)*dt,left=MathF.Exp(-stiff*dt);
        (p.Aside,p.AsideBy)=(to+(gap+push)*left,(p.AsideBy-push*stiff)*left);
        if(MathF.Abs(to-p.Aside)<.001f&&MathF.Abs(p.AsideBy)<.01f)(p.Aside,p.AsideBy)=(to,0);
    }
    // (a pair's: there already)
    public void PutInMouth(long id)
    {
        if(!items.TryGetValue(id,out var p)||p.Busy||!p.Lipping)return;
        p.Side=null;p.Mouth=true;
    }

    // Between the lips, up to the teeth: straight out ahead, hanging down a little - or out of a corner of them, off to that side.
    const float AsideYaw=.66f, AsideDown=.29f;
    public const float LipsDeep=.0055f, LipsIn=-.0010f;     // (through the middle of the lips where they close on it, that much ahead of what's told as them; its end that far in from there)
    Pose LipsPose(Prop p)
    {
        var a=actors[p.Owner];var m=a.Lips;float s=p.Aside,k=MathF.Abs(s);
        var corner=a.Corner==default?new Vector3(.0125f,.0004f,-.0045f):a.Corner;
        var over=m.Axis(new Vector3(corner.X*s,corner.Y*k*k,corner.Z*k*k));
        // (a sweet: all of it inside, its stick straight out)
        if(p.Rig.Kind=="sweet")
        {
            var way=m.Turn*Rot(Y,.05f*(1-k)+AsideYaw*s)*Rot(X,a.Hang*.6f+(Math.Max(a.Hang,AsideDown)-a.Hang)*k);
            return AtSocket(p,new(0,0,p.Rig.Sweet[2]-p.Rig.Sweet[3]-.0030f),(a.Seam!=default?a.Seam:m.At)+over+m.Axis(Z)*(.0010f*p.Size),way*Rot(X,MathF.PI));
        }
        return Between(p,m,m.Turn*Rot(Y,.05f*(1-k)+AsideYaw*s)*Rot(X,a.Hang+(Math.Max(a.Hang,AsideDown)-a.Hang)*k),over);
    }
    // One in the lips, turned so: through the middle of them, its end a little further in.
    Pose Between(Prop p,Pose m,Quaternion q,Vector3 over=default)=>
        AtSocket(p,MouthOf(p),(actors[p.Owner].Seam is var seam&&seam!=default?seam:m.At)+over-m.Axis(Z)*(LipsIn*p.Size)-Vector3.Transform(Z,q)*(LipsDeep*p.Size),q);
    // Lips parting for one on its way, closing on it; open again as it's taken from them. (in: how long till it's there; out: since it's leaving)
    static float Parted(Prop p,float till,float leaving)=>
        p.Thick*(Ease((.42f-till)/.24f)*(1.30f-.30f*Ease((.06f-till)/.16f)))*(1+.40f*Ease(leaving/.12f))*(1-Ease((leaving-.16f)/.26f));
    // Which way a held one's lit end is, by itself, for the poses that say so.
    Quaternion SmokeRest(Prop p,Quaternion turn)
    {
        float side=Sign(p.Side);
        return p.Pose switch
        {
            1=>turn*FromTo(new Vector3(side*.40f,.46f,.79f)),
            2=>turn*FromTo(new Vector3(side*.20f,.60f,.80f)),
            4=>turn*FromTo(new Vector3(side*.16f,-.62f,.77f)),
            _=>turn*Rot(X,.24f),
        };
    }
    static Quaternion FromToAny(Vector3 from,Vector3 to)
    {
        var axis=Vector3.Cross(from,to);
        return axis.LengthSquared()<1e-9f?Quaternion.Identity:Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis),MathF.Acos(Math.Clamp(Vector3.Dot(from,to),-1,1)));
    }
    static Quaternion FromTo(Vector3 way)
    {
        way=Vector3.Normalize(way);var axis=Vector3.Cross(Z,way);
        return axis.LengthSquared()<1e-9f?Quaternion.Identity:Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis),MathF.Acos(Math.Clamp(way.Z,-1,1)));
    }
    // ...and at the lips, for a drag. (The ways a wrist has it easiest there: so is how far in the fingers lean, going up.)
    public static float DragLean(int pose)=>pose switch {1=>.5f,2=>1.2f,3=>.6f,_=>.75f};
    Pose DragPose(Prop p,Pose m,Vector3 forward)
    {
        float side=Sign(p.Side);
        var q=p.Pose switch
        {
            1=>m.Turn*Rot(Y,-side*.26f)*Rot(X,-.20f),
            2=>m.Turn*Rot(Y,side*.42f)*Rot(X,-.26f),
            3=>m.Turn*Rot(Y,side*.18f)*Rot(X,-.15f),
            _=>m.Turn*Rot(Y,-side*.20f)*Rot(X,-.17f),
        };
        return Between(p,m,q);
    }

    // ---- one out of a pack: brought up, opened, tapped, one pulled out of it by the other hand; shut and taken away.
    // (one that's brought for it comes out of a pocket, and goes back in there)
    public const float TakenAt=2.30f;
    const float InPocket=.42f, UpAt=1.16f, OpenAt=1.10f, TapAt=1.42f, ReachAt=1.34f, PulledAt=2.86f, BackAt=2.66f, ShutAt=2.70f, LeaveAt=2.84f, PutBack=.92f, TakeOver=4.85f;
    // Where the one that's taken stands in it: the middle of the front row, as high as the others.
    static readonly Vector3 PackSlot=new(0,-.0066f,.0866f);
    /// Put in a pack held in the other hand, to be taken out of it.
    public bool Tuck(long id,long pack)
    {
        if(!items.TryGetValue(id,out var p)||!items.TryGetValue(pack,out var t)||p.Owner!=t.Owner||p.Rig.Kind!="smoke"||t.Rig.Kind!="pack"||p.Side==null||t.Side==null||p.Busy)return false;
        p.Pack=t;Rest(p);return true;
    }
    public void Untuck(long id){if(items.TryGetValue(id,out var p)&&!p.Busy)p.Pack=null;}
    // As it's in there, that pack being so: its lit end down.
    public static Pose InPack(Prop p,Pose pack)
    {
        var t=p.Pack;
        if(t.Rig.Kind!="pack")return InSlot(p,t,pack);
        var turn=Quaternion.Normalize(pack.Turn*Rot(X,MathF.PI));
        var top=pack.At+pack.Axis((PackSlot-t.Rig.Anchor)*t.Size+Z*(p.Rise*t.Size));
        return new(top+Vector3.Transform((p.Rig.Anchor-new Vector3(p.Rig.Mouth))*p.Size,turn),turn);
    }
    // Where a pack's held for it: in front of the chest, its top leant to the hand that takes one; and which side of it the hand's on. (Off the
    // shoulder, as an arm of HandPlace.Arm's length has it easiest - both of them.)
    static readonly Vector3 PackUp=Vector3.Normalize(new Vector3(-.61f,.71f,-.35f)), PackHand=new(0,.45f,.89f);
    public Vector3 PackSpot {get;set;}=new(-.068f,-.136f,.304f);
    static readonly Vector3 PocketUp=Vector3.Normalize(new Vector3(-.46f,.56f,.68f)), PocketHand=new(.09f,-.74f,.67f);   // (the fingers down in it, the palm to the leg)
    static float Smooth(float x){x=Math.Clamp(x,0,1);return x*x*x*(10-15*x+6*x*x);}
    static Quaternion Framed(Vector3 up,Vector3 side)
    {
        up=Unit(up,Y);side=Unit(side-up*Vector3.Dot(side,up),X);var third=Vector3.Cross(up,side);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new Matrix4x4(side.X,side.Y,side.Z,0,third.X,third.Y,third.Z,0,up.X,up.Y,up.Z,0,0,0,0,1)));
    }
    string RunTakeOne(Job j,ActorPose a,float age)
    {
        var p=j.P;var t=j.T;
        float end=j.Hold;bool stop=age>=end;           // (called off: from there on)
        float v=stop?end:age;
        float s=Sign(t.Side),size=a.Reach/1.14f/.4604f;
        var chest=a.Chest==default?Facing(a.Lips.Axis(Z)):a.Chest;
        Vector3 Out(Vector3 own)=>Vector3.Transform(own with {X=own.X*s},chest);
        float Bump(float at,float up,float down)=>Ease((v-at)/up)*(1-Ease((v-at-up)/down));
        // the pack: there, two taps of it (a flick of the wrist), a little toward the hand that takes one, away again
        float gone=stop?age-end:age-LeaveAt;
        float taps=Bump(TapAt,.07f,.12f)+Bump(TapAt+.26f,.07f,.13f), meets=Smooth((v-ReachAt-.2f)/.7f)*(1-Smooth((v-TakenAt-.1f)/.5f)), pulled=Bump(TakenAt+.06f,.16f,.34f);
        var up=Unit(Out(PackUp),Y);var way=Unit(Out(PackHand),X);
        // (never quite still: an arm held up isn't)
        float c=(float)clock;
        var sway=new Vector3(MathF.Sin(c*1.7f)+.6f*MathF.Sin(c*2.9f+1),MathF.Sin(c*1.3f+2)+.6f*MathF.Sin(c*3.3f),.7f*MathF.Sin(c*2.1f+.5f))*.0026f;
        var spot=a.Shoulder(t.Side.Value)+Out(PackSpot+sway)*size-up*(.013f*t.Size*taps)+Out(new(-.022f*meets,.004f*meets+.008f*pulled,0))*size;
        var turned=Rot(way,-s*.10f*taps+.022f*MathF.Sin(c*1.9f+1))*Rot(Out(Z),.026f*MathF.Sin(c*1.45f)-s*(.05f*meets-.07f*pulled));
        up=Vector3.Transform(up,turned);way=Vector3.Transform(way,turned);
        if(t.Brought)
        {
            // out of the pocket on one bend: up out of it, forward round the hip, to the front; and the same way back
            var hips=a.Hips==default?chest:a.Hips;
            Vector3 Hip(Vector3 own)=>Vector3.Transform(own with {X=own.X*s},hips)*size;
            var pocket=t.Side==Hand.Left?a.LeftPocket:a.RightPocket;
            if(pocket==default)pocket=a.Shoulder(t.Side.Value)+Out(new(.012f,-.392f,.078f))*size;
            float u=Smooth((v-InPocket)/(UpAt-InPocket))*(1-Smooth(gone/PutBack));
            Vector3 p0=pocket+Hip(new(.008f,-.055f,-.004f)),p1=pocket+Hip(new(.045f,.095f,.075f)),p2=spot+Out(new(.085f,-.075f,.035f))*size;
            // (arms too short for it: as far down as they go)
            var reach=p0-a.Shoulder(t.Side.Value);float most=.98f*a.Reach/1.14f;
            if(reach.Length()>most)p0=a.Shoulder(t.Side.Value)+Unit(reach,-Y)*most;
            // (dug for, and pushed well down)
            p0+=Hip(new(-.004f,-.026f,0))*(Bump(InPocket-.16f,.16f,.20f)+Ease((gone-PutBack+.16f)/.16f)*(1-Ease((gone-PutBack-.04f)/.20f)));
            float w=1-u;
            var at_=p0*(w*w*w)+p1*(3*w*w*u)+p2*(3*w*u*u)+spot*(u*u*u);
            var turn=Quaternion.Slerp(Framed(Hip(PocketUp),Hip(PocketHand)),Framed(up,way),u);
            up=Vector3.Transform(Z,turn);way=Vector3.Transform(X,turn);
            t.Grip=new(at_,FromToAny(t.Grip.Axis(Z),up)*t.Grip.Turn);
            t.Away=1;t.Show=Ease((u-.03f)/.10f);
            t.Leaving=gone>PutBack+.16f;
        }
        else
        {
            float near=Smooth((age-.1f)/.9f)*(1-Smooth(gone/.9f));
            t.Grip=new(Vector3.Lerp(t.Grip.At,spot,near),FromToAny(t.Grip.Axis(Z),Vector3.Normalize(Vector3.Lerp(t.Grip.Axis(Z),up,near)))*t.Grip.Turn);
            t.Away=near;
        }
        t.HandWay=way;
        t.Open=Ease((v-OpenAt)/.17f)*(1-Ease((stop?age-end:age-ShutAt)/.16f));
        // the one: up a little with each tap, held, pulled out
        bool taken=!stop&&age>=TakenAt;
        p.Rise=(.015f*Ease((v-TapAt-.03f)/.09f)+.031f*Ease((v-TapAt-.29f)/.10f))*(stop?1-Ease((age-end)/.15f):1)+.090f*Smooth((age-TakenAt-.06f)/(PulledAt+.04f-TakenAt-.06f))*(taken?1:0);
        p.Pack=t;var at=InPack(p,t.Grip);// (from above, down to it)
        p.Goal=at with {At=at.At+up*(.075f*t.Size*(1-Smooth((age-TakenAt+.66f)/.62f)))};
        if(taken)p.Pack=null;else p.Grip=at;
        p.AtLips=age<BackAt;p.Reaching=!stop&&age>ReachAt;
        float looks=Ease((age-.30f)/.6f)*(1-Ease((stop?age-end:age-LeaveAt)/.6f));
        var between=(a.LeftShoulder+a.RightShoulder)/2;
        faces.Add(new(p.Owner,Use.TakeOne,0,0,0,0,0,.16f,0,Math.Max(.001f,.6f*looks),0,Vector3.Transform(a.Shoulder(t.Side.Value)+Out(PackSpot)*size-between,Quaternion.Inverse(chest)),looks));
        if(stop)return age>end+PutBack+.95f?"put back":null;
        return age>TakeOver?"complete":null;
    }

    public const float LetGo=.34f;
    string RunSmoking(Job j,ActorPose a,float age)
    {
        var p=j.P;var m=a.Lips;var forward=m.Axis(Z);
        switch(j.R.Action)
        {
            case Use.TakeOne:return RunTakeOne(j,a,age);
            case Use.ToLips:
            {
                float there=p.ByHand?SmokeThere:.62f;
                p.AtLips=p.Lipped=p.ByHand;
                // (there: the lips close on it, then the fingers let go)
                if(age<there+LetGo){if(!p.ByHand)Move(p,DragPose(p,m,forward),Ease(age/there),false);faces.Add(new(p.Owner,Use.ToLips,.03f,.35f,0,0,0,.1f,0,Ease((age-there+.5f)/.3f),Round:Parted(p,there-age,-1)));return null;}
                p.Side=null;p.Held=null;p.Mouth=true;return "complete";
            }
            case Use.TakeOut:
            {
                // (the hand goes to it; then it's the hand's)
                float there=p.ByHand?SmokeThere:.60f, away=p.ByHand?SmokeBack:.60f;
                p.Mouth=age<there;p.Lipped=p.ByHand;p.AtLips=p.ByHand&&age<there;
                p.Grip=age<there?LipsPose(p):p.ByHand?p.Grip:Pose.Blend(LipsPose(p),p.Grip,Ease((age-there)/away));
                faces.Add(new(p.Owner,Use.TakeOut,.03f,.35f,0,0,0,0,0,1-Ease((age-there-.14f)/.3f),Round:Parted(p,-1,age-there)));
                return age>there+away?"complete":null;
            }
            case Use.Flick:
            {
                // Open and burning till it's stopped; then shut.
                float shut=age-j.Hold;
                p.Open=Ease((age-.12f)/.10f)*(1-Ease((shut-.10f)/.09f));
                p.Action=Ease((age-.34f)/.07f)*(1-Ease((shut-.05f)/.12f));
                p.Flame=Ease((age-.40f)/.09f)*(1-Ease(shut/.05f));
                Hear(j,0,age-.33f,"strike",p.Grip.At);Hear(j,1,shut-.13f,"close",p.Grip.At);
                return shut>.38f?"complete":null;
            }
            default:
            {
                var t=j.T;bool lips=j.Other>0;          // (in the lips to begin with)
                float bring=p.ByHand?SmokeThere:.62f;const float over=3.75f;
                float v=age-(lips?0:bring);
                // (a cigar takes its time: turned in the flame, drawn on again and again. A match: the flame it's got)
                bool cigar=Fat(p.Rig),match=t.Rig.Kind=="match";float glows=1;
                if(cigar&&v>1.72f){float more=MathF.Min(v-1.72f,2.1f);glows=1-.62f*(.5f-.5f*MathF.Cos(more*2*MathF.PI/1.05f));v-=more;}
                var held=p.Grip;
                p.Lipped=p.ByHand&&p.Side!=null;p.AtLips=p.Lipped&&v<2.55f;
                if(v<0)
                {
                    if(!p.ByHand)Move(p,DragPose(p,m,forward),Ease(age/bring),false);
                    faces.Add(new(p.Owner,Use.LightUp,.03f,.35f,0,0,0,.1f,0,Ease((age-bring+.5f)/.3f),-.35f*Ease(age/bring),Round:Parted(p,bring-age,-1)));
                }
                else
                {
                    var at=LipsPose(p);
                    float back=Ease((v-2.55f)/.55f);
                    p.Mouth=lips||v<2.55f;p.Grip=p.Mouth?at:p.ByHand?held:Pose.Blend(at,held,back);
                    if(v>=1.12f&&!p.Lit)Light(p,true);
                    p.Action=Ease((v-1.12f)/.16f)*(1-Ease((v-2.0f)/.2f))*glows;
                    float breath=Ease((v-2.75f)/.18f)*(1-Ease((v-3.3f)/.4f)),bent=Ease((v+.4f)/.5f)*(1-Ease((v-2.05f)/.45f));
                    float mouth=lips?1:1-Ease((v-2.5f)/.2f);
                    faces.Add(new(p.Owner,Use.LightUp,.08f*mouth+.26f*breath,.80f*mouth*(1-breath)+.55f*breath,0,p.Action,breath,.42f*bent+.20f*breath,0,
                        Math.Max(mouth*(1-Ease((v-3.4f)/.35f)*(lips?1-HangShow:1)),breath),-.38f*bent+.34f*breath,Round:lips?LipsRound(p):Parted(p,-1,v-2.55f)*(1-breath)));
                }
                // The lighter: under the tip and a little ahead of it, upright; opened on its way, struck there.
                var tip=EffectCues.Socket(p.Rig,LipsPose(p).At,LipsPose(p).Turn,p.Size,TipOf(p));
                float near=(lips?Ease(v/.60f):Ease((v+.15f)/.60f))*(1-Ease((v-2.12f)/.60f));
                var fire=tip-Y*(.0165f*t.Size)+Flat(forward)*(.0015f*t.Size);
                // (leant to its own side, the hand in line with its forearm - and the one round it too: held bolt upright, both
                // wrists were bent as far as they go)
                var facing=Facing(Unit(Flat(forward),Z));
                float own=Sign(t.Side);
                var up=Vector3.Transform(Vector3.Normalize(new Vector3(own*.39f,.89f,-.23f)),facing);
                var turn=FromToAny(Y,up)*facing*Upright;
                t.HandWay=Vector3.Transform(new Vector3(own*-.88f,.43f,.16f),facing);
                var goal=AtSocket(t,match?TipOf(t):new Vector3(t.Rig.Tip),fire+(match?Y*(.006f*t.Size):default),turn);
                var from=a.Shoulder(t.Side.Value);var off=goal.At-from;
                if(off.Length()>.96f*a.Reach)goal=goal with {At=from+Unit(off,Z)*(.96f*a.Reach)};
                if(match||Jets(t))
                {
                    // (a match, a torch: the hand as it has it easiest, the flame where it's to be)
                    if(!match)goal=Aimed(t,tip,Vector3.Transform(Vector3.Normalize(new Vector3(own*-.53f,.78f,.33f)),facing),.034f);
                    else goal=AtSocket(t,TipOf(t),fire+Y*(.006f*t.Size),FromToAny(Y,Vector3.Transform(Vector3.Normalize(new Vector3(own*.45f,.89f,0)),facing))*facing*Upright);
                    t.HandWay=null;t.Placing=true;t.ToBe=goal;
                }
                t.Grip=Pose.Blend(t.Grip,goal,near);t.Away=near;
                // (burning already: open since then, as Flick has it)
                bool lit=!double.IsNaN(j.Burning);float since=lit?(float)(clock-j.Burning):0;
                if(match){if(t.Lit&&t.Flame<.05f)t.Flame=.05f;if(!t.Lit&&!p.Lit)return "burnt out";}
                else{
                t.Open=(lit?Ease((since-.12f)/.10f):Ease((v-.34f)/.10f))*(1-Ease((v-2.22f)/.09f));
                t.Action=(lit?Ease((since-.34f)/.07f):Ease((v-.72f)/.07f))*(1-Ease((v-2.14f)/.12f));
                t.Flame=(lit?Ease((since-.40f)/.09f):Ease((v-.78f)/.09f))*(1-Ease((v-2.08f)/.06f));
                Hear(j,0,lit?since-.33f:v-.72f,"strike",t.Grip.At);Hear(j,1,v-2.25f,"close",t.Grip.At);}
                Hear(j,2,v-2.68f,"breath",m.At);
                // The other hand round it, from outside and ahead: against the wind.
                var spare=Other(t.Side.Value);var there_=Held(p.Owner,spare);
                if(v>.12f&&v<2.18f&&(there_==null||there_==p))
                {
                    float s=Sign(spare);
                    assists[(p.Owner,spare)]=new(fire+Y*(.004f*t.Size),Vector3.Transform(Vector3.Normalize(new Vector3(s*-.48f,-.15f,-.86f)),facing),Vector3.Transform(Vector3.Normalize(new Vector3(s*.52f,.74f,-.42f)),facing));
                }
                return v>over?"complete":null;
            }
        }
    }
}
