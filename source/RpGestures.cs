#nullable disable
// (from RP_Props/runtime/PropGestures.cs)
using System;
using System.Numerics;
using Ape.Posing;
using static SlappyProps.PropTurns;

namespace SlappyProps;

public sealed partial class PropScene
{
    // Up the shaker: where it's cradled, a hand on either side.
    public const float ShakeMiddle=.118f, ShakeSecond=.085f, ShakeBeat=.565f;
    static Pose Mirror(Prop p,Pose mouth)
    {
        var q=mouth.Turn*Rot(Y,MathF.PI)*Upright;
        var point=mouth.At+mouth.Axis(new Vector3(Sign(p.Side)*.108f,.015f,.29f));
        return AtSocket(p,new Vector3(p.Rig.Face),point,q);
    }
    // A turn with the prop's top (+Z) one way and its back (+Y) as near another as that leaves.
    static Quaternion Aimed(Vector3 top,Vector3 back)
    {
        var z=Unit(top,Y);var y=Unit(back-z*Vector3.Dot(back,z),X);var x=Vector3.Cross(y,z);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new Matrix4x4(x.X,x.Y,x.Z,0,y.X,y.Y,y.Z,0,z.X,z.Y,z.Z,0,0,0,0,1)));
    }
    /// <summary>As near there as an arm goes, with no stop to it: slower and slower over its last bit.</summary>
    static Vector3 Within(Vector3 from,Vector3 to,float reach)
    {
        var off=to-from;float far=off.Length();
        return far<=.82f*reach?to:from+off*(PinSolver.SoftDistance(far,.94f*reach,.12f*reach)/far);
    }
    // Its lid in the other hand: down over the bow, up and off to that hand's side, back on. A ring's box is small enough to flick open
    void LidHeld(Prop p,ActorPose a,float age,float after)
    {
        var other=Other(p.Side.Value);p.LidBy=0;
        if(p.Rig.Box.Length!=6||p.Rig.Lid[2]<.06f||Held(p.Owner,other)!=null||HandTaken?.Invoke(p.Owner,other)==true)return;
        p.LidBy=-(int)Sign(p.Side);
        if(age<.12f||after>.15f)return;
        var f=FrontOf(a,p.Side);var at=new Vector3(0,0,p.Rig.Box[5]-.006f)+LidOff(p);
        caps[(p.Owner,other)]=new(p.Id,p.World(at),-p.Grip.Axis(Z),f.Way(Unit(new(.866f,0,.5f),Z)),p.Size){Local=at};
    }
    // A camera's eyepiece, where it's held under its lens; from the lips to the right eye
    static readonly Vector3 Eyepiece=new(-.040f,.204f,.206f),Lens=new(-.002f,-.128f,.142f),EyeOff=new(-.031f,.064f,.002f);
    void LensHeld(Prop p)
    {
        var other=Other(p.Side.Value);
        if(Held(p.Owner,other)!=null||HandTaken?.Invoke(p.Owner,other)==true)return;
        caps[(p.Owner,other)]=new(p.Id,p.World(Lens),p.Grip.Axis(Y),p.Grip.Axis(new Vector3(-Sign(other)*.95f,0,-.70f)),p.Size){Local=Lens,How="lens"};
    }
    bool Gesture(Job j,ActorPose actor,float time,float age,float window,float gate,bool active)
    {
        var p=j.P;var m=actor.Lips;
        var turn=Facing(m.Axis(Z));
        var forward=Vector3.Transform(Z,turn);var right=Vector3.Transform(X,turn);
        float side=Sign(p.Side), u=age-Approach;
        var outward=right*side;
        var ahead=m.At+forward*.31f-Y*.21f;
        Pose goal;
        switch(j.R.Action)
        {
            case Use.Shake:
                // As a bartender does it (measured off one, frame by frame): beside the face, over the shoulder. Thrown out high, back in by the
                // cheek, thrown out low, back in - its far end dropping behind each time it's thrown.
                float round=MathF.Max(0,time)*MathF.Tau/ShakeBeat,on=Ease(time/.30f)*Ease((j.Hold-time)/.55f);
                float high=.30f+(.20f-.5f*MathF.Cos(round))*on, thrown=.35f+(.15f+.5f*MathF.Cos(2*round-.6f))*on;
                float big=Math.Clamp(actor.Reach/.53f,.35f,1.7f);
                p.Second=Held(p.Owner,p.Side==Hand.Left?Hand.Right:Hand.Left)==null;
                // (both hands: lying in them, its cap back at the face, its bottom out ahead. One: stood up more, further out)
                var along=p.Second?Unit(-outward*.56f+Y*(-.06f+.26f*thrown)-forward*.70f,Y):Unit(-outward*.55f+Y*(.62f+.24f*thrown)-forward*.12f,Y);
                // (not so far ahead up there: an arm's only so long)
                var middle=m.At+(forward*(.125f+(.205f-.060f*high)*thrown)+outward*((p.Second?.165f:.185f)+.018f*thrown)+Y*(-.110f+.225f*high))*big;
                goal=AtSocket(p,new Vector3(0,0,ShakeMiddle),middle,Aimed(along,-forward));
                if(p.Second)
                {
                    // (a palm on either side of it, a little from under: the wrists below, the fingers up over it)
                    var level=Unit(Vector3.Cross(along,Y),outward);if(Vector3.Dot(level,outward)>0)level=-level;
                    p.HandWay=Unit(level*.86f+Y*.50f,Y);p.OtherWay=Unit(-level*.86f+Y*.50f,Y);
                }
                // (as far as both hands go, slowing up to that: neither comes off it)
                if(p.Second)
                {
                    var cap=EffectCues.Socket(p.Rig,goal.At,goal.Turn,p.Size,new Vector3(0,0,ShakeSecond));
                    goal=goal with {At=goal.At+Within(actor.Shoulder(p.Side==Hand.Left?Hand.Right:Hand.Left),cap,actor.Reach)-cap};
                }
                goal=goal with {At=Within(actor.Shoulder(p.Side.Value),goal.At,actor.Reach)};
                faces.Add(new(p.Owner,Use.Shake,0,0,0,0,0,0,.45f,window));
                break;
            case Use.Present:case Use.Reveal:
                // (a box lies on the open hand: lower, where that turns up easily)
                goal=p.Rig.Kind=="gift"?new(m.At+forward*.29f+outward*.09f-Y*.33f,turn*Upright):
                    // (its screen out, the arm behind it: its other end in the hand, let turn round in that on the way up)
                    p.Rig.Kind=="console"?new(m.At+forward*.24f+outward*.03f-Y*.27f,turn*Rot(X,-.17f)*Upright):
                    p.Rig.Kind=="purse"&&p.Rig.Lugs.Length==1?new(m.At+forward*.25f-outward*.02f-Y*.27f,turn*Rot(X,-.17f)*Upright):
                    p.Rig.Kind=="food"?new(ahead+forward*.12f+outward*.055f,turn*FoodShown(p.Type,side)):new(ahead+forward*.12f+outward*.055f,turn*Upright);
                faces.Add(new(p.Owner,j.R.Action,0,0,0,0,0,0,.70f,window));
                // (a flat bag: by its end while it's shown, no hand over the front of it)
                p.Offered=p.Rig.Kind=="purse"&&p.Rig.Lugs.Length==1&&age>.12f&&u<j.Hold+.45f;
                if(j.R.Action==Use.Reveal)
                {
                    p.Open=Ease(time/.44f)*(1-Ease((time-1.19f)/.36f));
                    p.Action=Ease((time-.41f)/.29f)*(1-Ease((time-.9f)/.24f));
                    LidHeld(p,actor,age,u-j.Hold);
                }
                break;
            case Use.Smell:
                var flower=p.Type=="rp_rose"? .31f:.30f;
                goal=AtSocket(p,new(0,0,flower),m.At+Y*.03f+forward*(p.Type=="rp_rose"?.044f:.086f),
                    turn*Rot(X,-1.92f));
                float sniff=MathF.Sin(MathF.PI*time/j.Hold);
                faces.Add(new(p.Owner,Use.Smell,0,0,0,.25f*sniff,0,.80f*sniff,.62f,window));
                break;
            case Use.Talk:case Use.Interview:
                bool guest=j.R.Action==Use.Interview;
                if(guest && (!actors.ContainsKey(j.R.Interviewee)||!Allowed(p.Owner,j.R.Interviewee,p.Id,Access.Interview)))return false;
                var mouth=guest?actors[j.R.Interviewee].Lips:m;
                var micTurn=guest?Facing(mouth.At-actor.Shoulder(p.Side.Value))*Rot(X,-.58f):turn*Rot(X,-2.16f);
                goal=AtSocket(p,new Vector3(p.Rig.Head),mouth.At+mouth.Axis(Z)*.105f-Y*.047f,micTurn);
                if(!guest)faces.Add(new(p.Owner,Use.Talk,.20f+.13f*MathF.Sin(17*time)*MathF.Sin(3.1f*time)+.07f*MathF.Sin(29*time),.10f+.10f*MathF.Sin(6.3f*time),0,0,0,0,.22f,window));
                break;
            case Use.Film:case Use.Photo:
                p.Open=gate;p.Action=active?1:0;
                // (its eyepiece at the eye: the grip's under that and ahead of it)
                goal=AtSocket(p,Eyepiece,m.At+m.Axis(EyeOff)*(actor.Reach/.524f),m.Turn*Upright);
                // (and the other hand under its lens, if there's nothing in that)
                if(window>.05f)LensHeld(p);
                if(active&&j.R.Action==Use.Photo&&time>=.12f)
                {
                    var light=EffectCues.Socket(p.Rig,goal.At,goal.Turn,p.Size,new Vector3(p.Rig.Light));
                    CueOnce(j,new("rp_flash",light+m.Axis(Z)*.006f,goal.Turn,p.Size),"mesh",j.Start+Approach+.12,.14f);
                }
                break;
            case Use.Brush:
                float cycle=time/.92f%1;
                float stroke=cycle<.62f?Smooth(cycle/.62f):1-Smooth((cycle-.62f)/.38f);
                float clear=cycle<.62f?0:.0375f*(1-MathF.Cos((cycle-.62f)/.38f*MathF.Tau));
                var cheek=m.At+outward*(.117f+clear)+Y*(.16f-.225f*stroke)-forward*(.065f+.045f*stroke);
                // (the handle across the hand, forward and down off the hair; the bristles to the head)
                goal=AtSocket(p,new(0,-.039f,.17f),cheek,Aimed(-forward*.62f+Y*.78f,outward));
                break;
            case Use.Apply:
                if(j.T!=null&&!Move(j.T,Mirror(j.T,m),window,active))return false;
                p.Open=gate;p.Action=Ease((age-.29f)/.33f)*(1-Ease((age-Approach-j.Hold-.05f)/.27f));
                float slide=.015f*MathF.Sin(2*MathF.PI*time/j.Hold);
                var lip=m.At+m.Axis(new Vector3(slide,-.005f,.005f));
                goal=AtSocket(p,new Vector3(p.Rig.Tip),lip,m.Turn*Rot(Y,side*.26f)*Rot(X,-2.49f));
                // Lips stretched open for it, then pressed together and let go.
                float open=Ease((age-.35f)/.3f)*(1-Ease((u-j.Hold+.12f)/.18f)), smack=Ease((u-j.Hold-.10f)/.13f)*(1-Ease((u-j.Hold-.34f)/.14f));
                faces.Add(new(p.Owner,Use.Apply,.34f*open,.16f*open+.40f*smack,0,.18f*smack,0,.12f*open,.35f*smack,Math.Max(open,smack)));
                break;
            case Use.CheckMirror:
                goal=Mirror(p,m);faces.Add(new(p.Owner,Use.CheckMirror,0,0,0,0,0,0,.40f+.2f*MathF.Sin(2.4f*time),window));break;
            case Use.Tug:
                p.Action=Ease(time/.32f)*(1-Ease((time-.57f)/.92f));
                goal=new(ahead+outward*.21f-Y*(.11f*p.Action),turn*Upright);break;
            default:return false;
        }
        // (these are held out into the air: as far as the arm goes, not given up on)
        if(j.R.Action is Use.Present or Use.Reveal or Use.Film or Use.Photo or Use.Tug)
        {
            goal=goal with {At=ArmPlacer.Within(actor.Shoulder(p.Side.Value),goal.At,.94f*actor.Reach)};
        }
        // (what's held out, or up to the eye: the arm over to that joint by joint)
        if(j.R.Action is Use.Present or Use.Reveal or Use.Film or Use.Photo&&p.Rig.Kind!="drink"){Bring(p,goal,null,window,false);return true;}
        return Move(p,goal,window,active);
    }
}
