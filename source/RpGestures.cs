#nullable disable
// (from RP_Props/runtime/PropGestures.cs)
using System;
using System.Numerics;

namespace SlappyProps;

public sealed partial class PropScene
{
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
    bool Gesture(Job j,ActorPose actor,float time,float age,float window,float gate,bool active)
    {
        var p=j.P;var m=actor.Lips;
        var turn=Facing(m.Axis(Z));
        var forward=Vector3.Transform(Z,turn);var right=Vector3.Transform(X,turn);
        float side=Sign(p.Side);
        var outward=right*side;
        var ahead=m.At+forward*.31f-Y*.21f;
        Pose goal;
        switch(j.R.Action)
        {
            case Use.Shake:
                float phase=time*MathF.Tau*3.1f;
                float beat=MathF.Sin(phase)*Ease(time/.3f)*Ease((j.Hold-time)/.3f);
                goal=new(ahead+outward*.10f-forward*.03f+(forward+Y)*(.055f*beat),
                    Aimed(Y*(.75f+.2f*beat)-outward*.6f+forward*(.25f-.2f*beat),-forward));
                break;
            case Use.Present:case Use.Reveal:
                // (a box lies on the open hand: lower, where that turns up easily)
                goal=p.Rig.Kind=="gift"?new(m.At+forward*.27f+outward*.10f-Y*.44f,turn*Upright):new(ahead+forward*.12f+outward*.055f,turn*Upright);
                if(j.R.Action==Use.Reveal)
                {
                    p.Open=Ease(time/.44f)*(1-Ease((time-1.19f)/.36f));
                    p.Action=Ease((time-.41f)/.29f)*(1-Ease((time-.9f)/.24f));
                }
                break;
            case Use.Smell:
                var flower=p.Type=="rp_rose"? .31f:.30f;
                goal=AtSocket(p,new(0,0,flower),m.At+Y*.03f+forward*(p.Type=="rp_rose"?.044f:.086f),
                    turn*Rot(X,-1.92f));
                faces.Add(new(p.Owner,Use.Smell,0,0,0,MathF.Sin(MathF.PI*time/j.Hold)*window,0));
                break;
            case Use.Talk:case Use.Interview:
                bool guest=j.R.Action==Use.Interview;
                if(guest && (!actors.ContainsKey(j.R.Interviewee)||!Allowed(p.Owner,j.R.Interviewee,p.Id,Access.Interview)))return false;
                var mouth=guest?actors[j.R.Interviewee].Lips:m;
                var micTurn=guest?Facing(mouth.At-actor.Shoulder(p.Side.Value))*Rot(X,-.58f):turn*Rot(X,-2.16f);
                goal=AtSocket(p,new Vector3(p.Rig.Head),mouth.At+mouth.Axis(Z)*.105f-Y*.047f,micTurn);
                if(!guest)faces.Add(new(p.Owner,Use.Talk,window*(.19f+.08f*MathF.Sin(21*time)+.05f*MathF.Sin(36*time)),0,0,0,0));
                break;
            case Use.Film:case Use.Photo:
                p.Open=gate;p.Action=active?1:0;
                goal=new(m.At+forward*.24f+outward*.15f-Y*.20f,m.Turn*Upright);
                if(active&&j.R.Action==Use.Photo&&time>=.12f)
                {
                    var light=EffectCues.Socket(p.Rig,goal.At,goal.Turn,p.Size,new Vector3(p.Rig.Light));
                    CueOnce(j,new("rp_flash",light+m.Axis(Z)*.006f,goal.Turn,p.Size),"mesh",j.Start+Approach+.12,.14f);
                }
                break;
            case Use.Brush:
                float cycle=time/.74f%1;
                float stroke=cycle<.73f?Ease(cycle/.73f):1-Ease((cycle-.73f)/.27f);
                float clear=cycle<.73f?0:.075f*MathF.Sin((cycle-.73f)/.27f*MathF.PI);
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
                faces.Add(new(p.Owner,Use.Apply,.08f*window,.22f*window,0,0,0));
                break;
            case Use.CheckMirror:
                goal=Mirror(p,m);break;
            case Use.Tug:
                p.Action=Ease(time/.32f)*(1-Ease((time-.57f)/.92f));
                goal=new(ahead+outward*.21f-Y*(.11f*p.Action),turn*Upright);break;
            default:return false;
        }
        // (these are held out into the air: as far as the arm goes, not given up on)
        if(j.R.Action is Use.Shake or Use.Present or Use.Reveal or Use.Film or Use.Photo or Use.Tug)
        {
            var from=actor.Shoulder(p.Side.Value);var off=goal.At-from;
            if(off.Length()>.94f*actor.Reach)goal=goal with {At=from+Unit(off,Z)*(.94f*actor.Reach)};
        }
        return Move(p,goal,window,active);
    }
}
