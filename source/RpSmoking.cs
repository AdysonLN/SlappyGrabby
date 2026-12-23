#nullable disable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace SlappyProps;

// Smoking: how a cigarette's held (easy, raised by the face, pinched, cupped to the mouth), hung from the lips with the hands
// free, and lit - in the lips, a lighter under it in one hand, the other round the flame.
public readonly record struct Assist(Vector3 At,Vector3 Toward,Vector3 Up);     // an empty hand's round something: where, which way its palm looks, its thumb's side

public sealed partial class PropScene
{
    public const int SmokePoses=4;
    readonly Dictionary<(long,Hand),Assist> assists=new();
    public Assist? AssistOf(long actor,Hand hand)=>assists.TryGetValue((actor,hand),out var a)?a:null;
    static Hand Other(Hand h)=>h==Hand.Left?Hand.Right:Hand.Left;
    public Prop InMouth(long actor){foreach(var p in items.Values)if(p.Owner==actor&&p.Mouth&&p.Side==null)return p;return null;}

    public bool SetPose(long actor,long id,int pose)
    {
        if(!items.TryGetValue(id,out var p)||p.Owner!=actor||p.Rig.Kind!="smoke"||pose<0||pose>=SmokePoses)return false;
        p.Pose=pose;return true;
    }
    // (a pair's: there already)
    public void PutInMouth(long id)
    {
        if(!items.TryGetValue(id,out var p)||p.Busy||p.Rig.Kind!="smoke")return;
        p.Side=null;p.Mouth=true;
    }

    // Between the lips: out ahead, a little down and to one side.
    Pose LipsPose(Prop p)
    {
        var m=actors[p.Owner].Lips;
        var q=m.Turn*Rot(Y,.13f)*Rot(X,.20f);
        return AtSocket(p,new Vector3(p.Rig.Mouth),m.At-m.Axis(Z)*(.005f*p.Size),q);
    }
    // Which way a held one's lit end is, by itself, for the poses that say so.
    Quaternion SmokeRest(Prop p,Quaternion turn)
    {
        float side=Sign(p.Side);
        return p.Pose switch
        {
            1=>turn*FromTo(new Vector3(side*.40f,.46f,.79f)),
            2=>turn*FromTo(new Vector3(side*.20f,.60f,.80f)),
            _=>turn*Rot(X,.24f),
        };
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
        return AtSocket(p,new Vector3(p.Rig.Mouth),m.At-forward*(.004f*p.Size),q);
    }

    string RunSmoking(Job j,ActorPose a,float age)
    {
        var p=j.P;var m=a.Lips;var forward=m.Axis(Z);
        switch(j.R.Action)
        {
            case Use.ToLips:
            {
                const float there=.62f;
                if(age<there){Move(p,DragPose(p,m,forward),Ease(age/there),false);faces.Add(new(p.Owner,Use.ToLips,.16f,.5f,0,0,0,.1f,0,Ease((age-.2f)/.3f)));return null;}
                p.Side=null;p.Mouth=true;return "complete";
            }
            case Use.TakeOut:
            {
                // (the hand goes to it; then it's the hand's)
                const float there=.60f, away=.60f;
                p.Mouth=age<there;
                p.Grip=age<there?LipsPose(p):Pose.Blend(LipsPose(p),p.Grip,Ease((age-there)/away));
                faces.Add(new(p.Owner,Use.TakeOut,.10f,.45f,0,0,0,0,0,1-Ease((age-there)/.25f)));
                return age>there+away?"complete":null;
            }
            case Use.Flick:
            {
                // Open and burning till it's stopped; then shut.
                float shut=age-j.Hold;
                p.Open=Ease((age-.12f)/.10f)*(1-Ease((shut-.10f)/.09f));
                p.Action=Ease((age-.34f)/.07f)*(1-Ease((shut-.05f)/.12f));
                p.Flame=Ease((age-.40f)/.09f)*(1-Ease(shut/.05f));
                return shut>.38f?"complete":null;
            }
            default:
            {
                var t=j.T;bool lips=j.Other>0;          // (in the lips to begin with)
                const float bring=.62f, over=3.75f;
                float v=age-(lips?0:bring);
                var held=p.Grip;
                if(v<0)
                {
                    Move(p,DragPose(p,m,forward),Ease(age/bring),false);
                    faces.Add(new(p.Owner,Use.LightUp,.16f,.55f,0,0,0,.1f,0,Ease((age-.2f)/.3f),-.35f*Ease(age/bring)));
                }
                else
                {
                    var at=LipsPose(p);
                    float back=Ease((v-2.55f)/.55f);
                    p.Mouth=lips||v<2.55f;p.Grip=p.Mouth?at:Pose.Blend(at,held,back);
                    if(v>=1.12f&&!p.Lit)Light(p,true);
                    p.Action=Ease((v-1.12f)/.16f)*(1-Ease((v-2.0f)/.2f));
                    float breath=Ease((v-2.75f)/.18f)*(1-Ease((v-3.3f)/.4f)),bent=Ease((v+.4f)/.5f)*(1-Ease((v-2.05f)/.45f));
                    float mouth=lips?1:1-Ease((v-2.5f)/.2f);
                    faces.Add(new(p.Owner,Use.LightUp,.08f*mouth+.26f*breath,.80f*mouth*(1-breath)+.55f*breath,0,p.Action,breath,.42f*bent+.20f*breath,0,
                        Math.Max(mouth*(1-Ease((v-3.4f)/.35f)*(lips?.6f:1)),breath),-.38f*bent+.34f*breath));
                }
                // The lighter: under the tip and a little ahead of it, upright; opened on its way, struck there.
                var tip=EffectCues.Socket(p.Rig,LipsPose(p).At,LipsPose(p).Turn,p.Size,new Vector3(p.Rig.Tip));
                float near=Ease((v+.15f)/.60f)*(1-Ease((v-2.12f)/.60f));
                var fire=tip-Y*(.0165f*t.Size)+Flat(forward)*(.0015f*t.Size);
                var turn=Facing(Unit(Flat(forward),Z))*Upright;
                var goal=AtSocket(t,new Vector3(t.Rig.Tip),fire,turn);
                var from=a.Shoulder(t.Side.Value);var off=goal.At-from;
                if(off.Length()>.96f*a.Reach)goal=goal with {At=from+Unit(off,Z)*(.96f*a.Reach)};
                t.Grip=Pose.Blend(t.Grip,goal,near);
                t.Open=Ease((v-.34f)/.10f)*(1-Ease((v-2.22f)/.09f));
                t.Action=Ease((v-.72f)/.07f)*(1-Ease((v-2.14f)/.12f));
                t.Flame=Ease((v-.78f)/.09f)*(1-Ease((v-2.08f)/.06f));
                // The other hand round it, from outside and ahead: against the wind.
                var spare=Other(t.Side.Value);var there_=Held(p.Owner,spare);
                if(v>.12f&&v<2.18f&&(there_==null||there_==p))
                {
                    float s=Sign(spare);var side=Vector3.Transform(X,Facing(Unit(Flat(forward),Z)))*s;var ahead=Unit(Flat(forward),Z);
                    assists[(p.Owner,spare)]=new(fire+Y*(.004f*t.Size),Vector3.Normalize(-side-ahead*.85f-Y*.28f),Vector3.Normalize(Y+side*.25f-ahead*.28f));
                }
                return v>over?"complete":null;
            }
        }
    }
}
