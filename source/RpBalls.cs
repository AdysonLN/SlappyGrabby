#nullable disable
using Ape.Posing;
using GrabbySlappy;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using static SlappyProps.SceneMath;

namespace SlappyProps;

// Balls, darts, what they're thrown at: how an arm has each, bounced on the floor, tossed up, thrown. A hoop's net, a board's stand. (The hand's
// side of it: RpBallHold.cs. Where a throw goes: RpBallGame.cs, TumbleRun.cs.)
public sealed partial class PropScene
{
    internal static bool Plays(Prop p)=>p.Rig.Kind is "ball" or "dart";
    /// <summary>Never in a hand: it's put where it's to stand.</summary>
    internal static bool Fixture(string kind)=>kind is "hoop" or "dartboard" or "race" or "board" or "cards" or "pool" or "firework";
    internal static int PlayPoses(string kind)=>kind switch{"ball"=>3,"hoop" or "board"=>3,"firework"=>1,_=>2};

    // ---- how each is held (looked for: where it's to be, then the arm a hand has it there with most easily)
    static readonly ArmSample BallHip=ArmSample.Of(new(.636f,-.639f,-.433f),new(.465f,-.782f,.414f),new(.049f,-.864f,.501f),new(-.977f,.064f,.206f)),
        BallPalm=ArmSample.Of(new(.430f,-.900f,.075f),new(-.050f,-.048f,.998f),new(.036f,-.129f,.991f),new(-.267f,.954f,.134f)),
        BallFinger=ArmSample.Of(new(.444f,-.889f,-.116f),new(.169f,.570f,.804f),new(.134f,.954f,.267f),new(-.037f,-.265f,.964f)),
        Dribbling=ArmSample.Of(new(.522f,-.835f,.173f),new(-.200f,-.264f,.943f),new(-.208f,-.136f,.969f),new(0,-.990f,-.139f)),
        Tossing=ArmSample.Of(new(.434f,-.900f,-.021f),new(-.108f,-.206f,.973f),new(.070f,-.251f,.966f),new(-.260f,.930f,.260f)),
        ShotBack=ArmSample.Of(new(.090f,-.090f,.992f),new(.066f,.833f,-.549f),new(.101f,.721f,-.686f),new(-.267f,.683f,.679f)),
        ShotOut=ArmSample.Of(new(.331f,.333f,.883f),new(-.258f,.948f,-.185f),new(-.306f,.812f,-.497f),new(-.137f,.479f,.867f)),
        ShotEnd=ArmSample.Of(new(.324f,.480f,.815f),new(-.250f,.940f,.230f),new(-.200f,.700f,.690f),new(-.050f,-.690f,.720f)),
        DartReady=ArmSample.Of(new(.169f,-.477f,.863f),new(.004f,.996f,.085f),new(.016f,.987f,-.157f),new(-.995f,0,-.098f)),
        DartBack=ArmSample.Of(new(.313f,-.401f,.861f),new(-.080f,.965f,-.250f),new(-.122f,.980f,-.157f),new(-.985f,-.138f,-.098f)),
        DartOut=ArmSample.Of(new(.180f,-.498f,.848f),new(-.015f,.835f,.551f),new(-.122f,.987f,-.108f),new(-.985f,-.133f,-.105f)),
        DartEnd=ArmSample.Of(new(.140f,-.400f,.905f),new(-.110f,.420f,.900f),new(-.200f,.560f,.800f),new(-.960f,-.260f,-.050f)),
        DartSide=ArmSample.Of(new(.431f,-.808f,-.401f),new(.014f,-.827f,.561f),new(-.331f,-.772f,.543f),new(-.939f,.327f,-.106f));
    ArmSample PlayPose(Prop p,int pose)=>p.Rig.Kind=="dart"?pose==1?DartSide:ByFace(p,DartReady):pose switch{1=>BallPalm,2=>BallFinger,_=>BallHip};

    /// <summary>Thrown: so long since that began. A ball: up over the head, and out from there. A dart: back to the cheek, and on.</summary>
    static ArmSample PlayThrown(Prop p,float since)
    {
        var (back,out_,past)=p.Rig.Kind=="dart"?(DartBack,DartOut,DartEnd):(ShotBack,ShotOut,ShotEnd);float on=Math.Clamp(since/SwingLets,0,1);
        var at=since<SwingLets?SceneArm.Between(back,out_,on*on*(1.4f-.4f*on)):SceneArm.Between(out_,past,1-MathF.Pow(1-Math.Clamp((since-SwingLets)/(SwingDone-SwingLets),0,1),2.6f));
        return at.AboutShoulder(Rot(Y,Math.Clamp(p.AimOut,-.55f,.95f)*(.7f+.3f*on)));
    }

    // ---- bounced on the floor, till it's stopped. Pushed down from the top of it, off the hand, and up into it again
    const float BounceIn=.50f,BouncePush=.115f;
    // (so far the hand goes with it, up from where it lets go of it; how high that is over the floor, a ball's middle - arm lengths)
    const float BounceWith=.33f,BounceHigh=1.72f;
    /// <summary>How long it's off the hand: down so far and up again, off at that speed.</summary>
    static float BounceFor(ActorPose a,float ball)
    {
        float arm=a.Reach/1.14f,far=MathF.Max(BounceHigh*arm-ball,.05f),v=BounceWith*arm*MathF.PI/2/BouncePush;
        return 2*(-v+MathF.Sqrt(v*v+2*9.81f*far))/9.81f;
    }
    string RunDribble(Job j,ActorPose a,float age)
    {
        var p=j.P;float ball=p.Rig.Ball[0]*p.Size,air=BounceFor(a,ball),beat=2*BouncePush+air,t=age-BounceIn;
        // (stopped: that one up into the hand yet)
        float last=age<j.Hold?float.PositiveInfinity:MathF.Max(0,MathF.Ceiling((j.Hold-BounceIn)/beat))*beat;bool over=t>=last;
        float s=t<0||over?0:t-MathF.Floor(t/beat)*beat,push=BouncePush,up,go;
        if(t<0||over)(up,go)=(1,0);
        else if(s<push){float u=s/push;up=MathF.Cos(u*MathF.PI/2);go=-MathF.Sin(u*MathF.PI/2);}
        // (after it a little, and there to meet it)
        else if(s<push+air){float u=(s-push)/air,w=u*(1-u);up=-(MathF.PI/2/push)*air*w*(1-.62f*4*w);go=-MathF.Cos(u*MathF.PI)*.8f;}
        else{float u=(s-push-air)/push;up=MathF.Sin(u*MathF.PI/2);go=MathF.Cos(u*MathF.PI/2);}
        p.AirAt=t>=0&&!over&&s>push&&s<push+air?(s-push)/air:0;p.AirFor=air;p.AirDown=true;
        float into=Smooth(age/BounceIn)*(1-Smooth((t-last)/.45f));
        var arm=Dribbling.To(Dribbling.Wrist()+new Vector3(.07f+.02f*MathF.Sin(age*1.3f),BounceWith*up,.03f*MathF.Sin(age*.9f)));
        arm=arm.TurnHand(Rot(X,-.34f*go));p.Arm=SceneArm.Between(GymRest(p),arm,into);
        // (looked at now and then, felt the rest of the time)
        Watches(p.Owner,Use.Dribble,p.Grip.At-Y*(.25f*a.Reach),(.30f+.22f*MathF.Sin(age*.8f))*into);
        return over&&t-last>=.45f?"complete":null;
    }

    // ---- tossed up and caught again, in one hand
    const float TossIn=.40f,TossDip=.22f,TossRest=.30f,TossPush=.12f,TossHigh=.95f;
    string RunJuggle(Job j,ActorPose a,float age)
    {
        var p=j.P;float arm=a.Reach/1.14f,high=TossHigh*arm*(p.Like=="rp_volleyball"?1:.62f),air=2*MathF.Sqrt(2*high/9.81f),v=9.81f*air/2/arm;
        // (caught going down with it, a moment, down a little and up)
        float down=v*TossPush/2,beat=TossPush+TossRest+TossPush+air,t=age-TossIn;
        float last=age<j.Hold?float.PositiveInfinity:MathF.Max(0,MathF.Ceiling((j.Hold-TossIn)/beat))*beat;bool over=t>=last;
        float s=t<0||over?0:t-MathF.Floor(t/beat)*beat,up,air_=0;
        if(t<0||over)up=-down;
        else if(s<TossRest)up=-down;
        else if(s<TossRest+TossPush){float u=(s-TossRest)/TossPush;up=-down+down*u*u;}
        else if(s<TossRest+TossPush+air){float u=(s-TossRest-TossPush)/air,w=u*(1-u);up=v*air*w*(1-.90f*4*w)*.8f;air_=u;}
        else{float u=(s-TossRest-TossPush-air)/TossPush;up=-down*(1-(1-u)*(1-u));}
        p.AirAt=air_>0?air_:0;p.AirFor=air;p.AirDown=false;
        float into=Smooth(age/TossIn)*(1-Smooth((t-last)/.45f));
        p.Arm=SceneArm.Between(GymRest(p),Tossing.To(Tossing.Wrist()+Y*up),into);
        Watches(p.Owner,Use.Juggle,p.Grip.At+Y*(p.AirAt>0?4*high*p.AirAt*(1-p.AirAt):0),.75f*into);
        faces.Add(new(p.Owner,Use.Juggle,0,0,0,0,0,0,.25f*into,into));
        return over&&t-last>=.45f?"complete":null;
    }

    // ---- a hoop: as high as it's set, its net after what's gone through it. A board: its stand folded away on a wall
    void HoopLives(Prop p,float dt)
    {
        if(p.Swish>0){p.Swish+=dt;if(p.Swish>1.7f)p.Swish=0;}
        float to=p.Rig.Heights[Math.Clamp(p.Pose,0,p.Rig.Heights.Length-1)];if(!p.SpreadKnown){p.Spread=to;p.SpreadKnown=true;}
        p.Spread=MathF.Abs(to-p.Spread)<.002f?to:p.Spread+Math.Clamp((to-p.Spread)*6*dt,-.8f*dt,.8f*dt);
    }
    /// <summary>Something's dropped through it: coming from there (its own axes).</summary>
    public void Swished(long id,Vector3 by){if(items.TryGetValue(id,out var p)&&p.Rig.Kind=="hoop"){p.Swish=.001f;p.SwishBy=by;}}
    void SampleHoop(Prop p)
    {
        if(p.Rig.Net.Length!=3||p.Rig.Rim.Length!=4)return;
        int first=(int)p.Rig.Net[0],many=(int)p.Rig.Net[1];p.Parts[2]=Part.Move(Y*0+Z*p.Spread);
        var rim=new Vector3(p.Rig.Rim[0],p.Rig.Rim[1],p.Rig.Rim[2]);float t=p.Swish;
        for(int i=0;i<many;i++)
        {
            // (row after row: wide as it comes through, pulled down with it, then up and round it till it hangs again)
            float down=(i+1f)/many,at=t-.045f*(i+1),wide=1,low=0;var off=Vector3.Zero;
            if(t>0&&at>0)
            {
                float through=MathF.Exp(-at*at/(2*.055f*.055f)),after=MathF.Max(0,at-.09f),swing=MathF.Exp(-after*4.2f)*(1-MathF.Exp(-after*22));
                wide=1+(.10f+.10f*down)*through-.24f*down*swing*MathF.Cos(after*17);low=-.045f*down*through+.17f*down*down*swing*MathF.Max(0,MathF.Cos(after*13));
                off=p.SwishBy*(.06f*down*swing*MathF.Cos(after*9));
            }
            p.Parts[first+i]=Part.Map(rim,rim+Z*(p.Spread+low)+off,Quaternion.Identity,new(wide,wide,1));
        }
    }
    void SampleBoard(Prop p){if(p.Pose==1)p.Parts[2]=Part.Identity with {Scale=new(.0001f),Offset=new(0,.02f,p.Rig.Heights.Length>0?0:1.7f)};}
}
