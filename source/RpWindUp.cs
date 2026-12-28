#nullable disable
using System;
using System.Numerics;
using Ape.Posing;
using static SlappyProps.SceneMath;

namespace SlappyProps;

// The throw itself: the arm drawn back, held there while it's aimed, and let go - the elbow first, the forearm after it, the hand last. All of the
// arm's given, not only the hand: it goes over the shoulder the way an arm does. What's in it leaves it at the end of that (RpThrow.cs). An
// open glass with something in it goes upright, from beside the shoulder: over it, it'd be poured down one's back.
public sealed partial class Prop
{
    /// <summary>How far back the arm is to throw it (0: not at all); since when it's on its way out of the hand (seconds; below 0: it isn't).</summary>
    public float Wind {get;internal set;}
    public float Swung {get;internal set;}=-1;
    /// <summary>Which way it's to go: out to its own side from straight ahead of the chest, up (radians).</summary>
    public float AimOut {get;internal set;} public float AimUp {get;internal set;}
    /// <summary>In pieces: nothing to be seen of it any more, nothing to be done with it.</summary>
    public bool Smashed {get;internal set;}
}
public sealed partial class PropScene
{
    /// <summary>(seconds) back; from there till it's let go of; till the arm's done.</summary>
    public const float WindTakes=.40f,SwingLets=.17f,SwingDone=.62f;
    /// <summary>What can be thrown (the host's: it knows what it weighs).</summary>
    public static Func<Prop,bool> Throwable {get;set;}
    static readonly ArmSample FlungBack=ArmSample.Of(new(.70f,.36f,-.22f),new(-.16f,.80f,-.58f),new(-.12f,.62f,-.78f),new(-.90f,.12f,.42f)),
        FlungOut=ArmSample.Of(new(.28f,.38f,.88f),new(-.06f,.34f,.94f),new(-.05f,.06f,1f),new(-.98f,.04f,-.05f)),
        FlungPast=ArmSample.Of(new(.02f,-.52f,.85f),new(-.42f,-.66f,.62f),new(-.50f,-.74f,.45f),new(-.80f,.35f,-.48f)),
        PushBack=ArmSample.Of(new(.46f,-.74f,-.49f),new(.06f,.56f,.83f),new(-.16f,.26f,.95f),new(-.97f,.04f,-.17f)),
        PushOut=ArmSample.Of(new(.20f,-.02f,.98f),new(-.06f,.30f,.95f),new(-.08f,.12f,.99f),new(-.98f,.05f,-.08f)),
        PushPast=ArmSample.Of(new(.14f,-.40f,.91f),new(-.16f,-.05f,.99f),new(-.18f,-.30f,.93f),new(-.96f,.14f,-.14f));
    static bool Pushed(Prop p)=>p.Rig.Kind=="drink"&&(p.Rig.Cap.Length==0||p.Uncapped)&&p.Fill>.02f&&!p.Rig.Can||p.Rig.Kind is "gift" or "box" or "ashtray"||p.Rig.Kind=="bag"&&p.Fill>.02f;
    /// <summary>The arm as it's drawn back that way, then thrown: so long since that began. own: where it's let go of.</summary>
    public static ArmSample ThrownArm(Prop p,float since)
    {
        if(Plays(p))return PlayThrown(p,since);
        bool push=Pushed(p);var (back,out_,past)=push?(PushBack,PushOut,PushPast):(FlungBack,FlungOut,FlungPast);
        var at=since<=0?back:since<SwingLets?SceneArm.Whip(back,out_,since/SwingLets):SceneArm.Between(out_,past,1-MathF.Pow(1-Math.Clamp((since-SwingLets)/(SwingDone-SwingLets),0,1),2.6f));
        // (round to where it goes; as high as it goes. Drawn back it's turned less far: it comes round as it's thrown)
        float on=since<=0?0:Math.Clamp(since/SwingLets,0,1),out__=Math.Clamp(p.AimOut,-.70f,1.15f)*(.55f+.45f*on),up=Math.Clamp(p.AimUp,-.26f,.75f)*(.25f+.45f*on);
        return at.AboutShoulder(Quaternion.Normalize(Rot(Y,out__)*Rot(X,-up)));
    }
    void WindUp(Prop p,ActorPose a)=>p.Arm=ThrownArm(p,p.Swung);
    /// <summary>About to be thrown: how far back it is, which way. 0: not any more.</summary>
    public void Wind(long id,float how,float out_=0,float up=0)
    {
        if(!items.TryGetValue(id,out var p))return;
        p.Wind=p.Busy||p.Side==null||p.Pack!=null?0:Math.Clamp(how,0,1);if(p.Wind<=0){p.Swung=-1;return;}
        if(float.IsFinite(out_)&&float.IsFinite(up))(p.AimOut,p.AimUp)=(out_,up);
    }
    /// <summary>On its way out of the hand: so long now.</summary>
    public void Swing(long id,float since){if(items.TryGetValue(id,out var p)&&p.Wind>0)p.Swung=since;}
    /// <summary>In pieces.</summary>
    public void Smash(long id){if(!items.TryGetValue(id,out var p))return;p.Smashed=true;p.Busy=true;p.Show=0;p.Side=null;p.Mouth=false;}
}
