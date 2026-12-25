#nullable disable
using GrabbySlappy;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace SlappyProps;

// One out of many: a cigar out of its box, a beer out of its six, a match out of its box, a hose off its hook. What it's taken out of is
// in the other hand, or put down - anybody's.
public sealed partial class PropScene
{
    /// <summary>Put in there, to be taken out of it.</summary>
    public bool TuckIn(long id,long from,int slot)
    {
        if(!items.TryGetValue(id,out var p)||!items.TryGetValue(from,out var t)||p.Busy||p.Side==null||t.Rig.Gives!=p.Type&&!(t.Rig.Kind=="hookah"&&p.Rig.Kind=="hose"))return false;
        if(t.Rig.Kind=="hookah"){if(slot<0||slot>1||p.On!=t&&(t.Taken>>slot&1)!=0)return false;}
        else{if(t.Count<=0)return false;slot=t.Rig.Slots.Length>0?t.Count-1:0;}
        p.Pack=t;p.Slot=slot;p.On=t.Rig.Kind=="hookah"?t:null;p.Notch=slot;Rest(p);return true;
    }
    public static int FreePort(Prop hookah)=>(hookah.Taken&1)==0?0:(hookah.Taken&2)==0?1:-1;
    // As it's in there, that being so.
    static Pose InSlot(Prop p,Prop t,Pose at)
    {
        var r=t.Rig;Quaternion own;Vector3 spot;
        switch(r.Kind)
        {
            case "hookah":
            {
                var h=r.Hooks[Math.Clamp(p.Slot,0,1)];var way=new Vector3(h[3],h[4],h[5]);
                own=Between(Z,-way);spot=new Vector3(h[0],h[1],h[2])+way*p.Rig.Chain[1];break;
            }
            case "box":own=Rot(X,-MathF.PI/2);spot=new(r.Slots[p.Slot]);break;
            case "matchbox":own=Quaternion.Identity;spot=new Vector3(.004f,.0024f,.0026f+r.Slide*Ease(t.Open));break;
            default:own=Quaternion.Identity;spot=new(r.Slots[p.Slot]);break;
        }
        var turn=Quaternion.Normalize(at.Turn*own);
        return new(at.At+at.Axis((spot-r.Anchor)*t.Size)+Vector3.Transform(p.Rig.Anchor*p.Size,turn),turn);
    }
    // (which way out of there, how far till it's clear)
    static (Vector3 Way,float Far) OutOf(Prop t)=>t.Rig.Kind switch{"crate"=>t.Rig.Neck>0?(Z,.150f):(-Z,.075f),"box"=>(Z,.055f),"matchbox"=>(Z,.050f),_=>(new Vector3(0,-.6f,.8f),.045f)};
    internal const float HadAt=1.42f;
    string RunTakeFrom(Job j,ActorPose a,float age)
    {
        var p=j.P;var t=j.T;if(t==null||!items.ContainsKey(t.Id))return "gone";
        bool lid=t.Rig.Kind=="box",held=t.Side!=null,slides=t.Rig.Kind=="matchbox";
        // (called off before it's had: put back. A lid's opened first)
        float end=j.Hold;bool stop=age>=end;float v=stop?end:age,opens=0;if(lid){opens=v;const float more=.60f;age=age<more?0:age-more;end-=more;v=stop?MathF.Max(end,0):age;}
        const float reach=.72f,outBy=.62f,home=.85f;float clear=HadAt+outBy,done=clear+home;
        float gone=stop?age-end:0;
        var f=FrontOf(a,p.Side);var hand=Other(t.Side??p.Side.Value);
        Vector3? side=null;
        if(held)
        {
            // up before them, to where both hands have it easy
            var m=t.Rig.Kind switch{"crate"=>t.Rig.Neck>0?TwoHands.FromSix:TwoHands.FromCans,"box"=>TwoHands.FromBox,_=>TwoHands.FromMatches};
            var o=FrontOf(a,t.Side);float near=Smooth((lid?opens:v)/.85f)*(1-Smooth((stop?gone:age-clear+.10f)/.85f));
            // (clear of their chest, however much of it there is)
            var there=o.At(m.At);var turned=o.Turn(m.One);
            if(a.Room!=null&&!slides){var off=Vector3.Transform(there-o.Middle,Quaternion.Inverse(o.Chest));there=o.Middle+Vector3.Transform(a.Room.Clear(t.Rig,t.Size,Quaternion.Normalize(Quaternion.Inverse(o.Chest)*turned),off,a.RoomScale,-1),o.Chest);}
            Bring(t,new(there,turned),o.Way(m.OneSide),near);side=o.Way(m.TwoSide);
        }
        t.Open=lid?Turn(opens,.72f,1.12f)*(1-Smooth((stop?gone:age-clear)/.45f)):slides?Turn(v,.55f,.85f)*(1-Ease((stop?gone:age-clear-.05f)/.22f)):0;
        if(lid&&opens>.05f&&opens<1.14f&&!stop)
        {
            // (its lid lifted first, by its front edge)
            var pin=new Vector3(t.Rig.Hinge);var edge=new Vector3(0,-t.Rig.Hinge[1]-.004f,t.Rig.Hinge[2]+.006f);
            var at=pin+Vector3.Transform(edge-pin,Rot(X,-1.80f*Ease(t.Open)));
            caps[(p.Owner,p.Side.Value)]=new(t.Id,t.World(at),t.Grip.Axis(Vector3.Transform(X,Quaternion.Identity)),f.Way(Unit(new(-.3f,-.35f,.9f),Z)),t.Size){Local=at,How="lid"};
        }
        p.Reaching=!stop&&(lid?opens>.05f:v>reach-.42f);p.Placing=true;if(side is {} sd)p.HandWay=sd;p.HoldOpen=1-Ease((v-HadAt+.24f)/.22f);
        if(!stop&&age>=HadAt)
        {
            if(p.Pack!=null)
            {
                // (from here on where that was, by the chest: what it came out of goes back down)
                var was=InSlot(p,t,t.Grip);j.Out=new(Vector3.Transform(was.At-f.Middle,Quaternion.Inverse(f.Chest)),Quaternion.Normalize(Quaternion.Inverse(f.Chest)*was.Turn));j.OutWay=Vector3.Transform(t.Grip.Axis(OutOf(t).Way),Quaternion.Inverse(f.Chest));
                p.Pack=null;if(t.Rig.Kind=="hookah")t.Taken|=1<<p.Slot;else t.Count=Math.Max(0,t.Count-1);
                Hear(j,1,0,"take",p.Grip.At);
            }
            // clear of it, then to where it's held
            var own=new Pose(f.Middle+Vector3.Transform(j.Out.At,f.Chest),Quaternion.Normalize(f.Chest*j.Out.Turn));var far=OutOf(t).Far;
            var up=Vector3.Transform(j.OutWay,f.Chest)*(far*t.Size*Smooth((age-HadAt)/outBy));
            float back=Smooth((age-clear+.22f)/(home+.22f));
            p.ToBe=own with {At=own.At+up};p.Grip=Pose.Blend(p.ToBe.Value,p.Grip,back);p.Away=1-back;p.HoldOpen=0;
        }
        else {p.Pack=t;p.Grip=InSlot(p,t,t.Grip);p.ToBe=p.Grip;p.Away=1;}
        Watches(p.Owner,Use.TakeFrom,t.Grip.At+Y*.08f,Ease((lid?opens:v)/.5f)*(1-Ease((stop?gone:age-clear)/.5f)));
        if(stop)return gone>.95f?"put back":null;
        return age>=done?"complete":null;
    }

    // ---- a hookah: its coals lit, its hose taken, hung up again
    /// <summary>(before anything's done) which of its hoses are out, who's drawing on it.</summary>
    void Pipes()
    {
        foreach(var h in items.Values)if(h.Rig.Kind=="hookah")
        {
            int out_=0;float drawn=0;
            foreach(var q in items.Values)if(q.Rig.Kind=="hose"&&q.On==h&&q.Pack==null&&!q.Spent){out_|=1<<q.Notch;drawn=MathF.Max(drawn,q.Lipped?q.Action:0);}
            h.Taken=out_;h.Drawn=drawn;
        }
    }
    string RunKindle(Job j,ActorPose a,float age)
    {
        var p=j.P;var t=j.T;if(t==null||!items.ContainsKey(t.Id))return "gone";
        const float come=.85f,leaves=3.10f,go=.85f;float near=There(age,come,leaves,go);
        var spot=t.World(new Vector3(t.Rig.Coals)+Z*.004f);var from=a.Shoulder(p.Side.Value);var ahead=Unit(Flat(spot-from),Z);
        bool match=p.Rig.Kind=="match";float round=(age-come)*1.6f;
        var on=spot-ahead*(.014f*t.Size)+new Vector3(MathF.Cos(round),0,MathF.Sin(round))*(.009f*t.Size)+Y*(match?.003f:.006f);
        // (its flame to them from their own side, leant over)
        var goal=AtSocket(p,TipOf(p),on,match?Quaternion.Normalize(Between(Z,Unit(ahead*.80f+Y*.12f,Z))):Quaternion.Normalize(Between(Z,Unit(ahead*.62f+Y*.78f,Y))));
        Bring(p,goal,null,near);
        if(!match)
        {
            p.Open=Ease((age-.30f)/.10f)*(1-Ease((age-leaves-.10f)/.10f));p.Action=Ease((age-.62f)/.07f)*(1-Ease((age-leaves)/.12f));p.Flame=Ease((age-.68f)/.09f)*(1-Ease((age-leaves+.02f)/.06f));
            Hear(j,0,age-.62f,"strike",p.Grip.At);Hear(j,1,age-leaves-.12f,"close",p.Grip.At);
        }
        if(age>=2.4f&&!t.Lit){if(match&&!p.Lit)return "burnt out";Light(t,true);}
        Watches(p.Owner,Use.Kindle,spot,near);
        return age>=leaves+go?"complete":null;
    }
    string RunHangUp(Job j,ActorPose a,float age)
    {
        var p=j.P;var t=p.On;if(t==null||!items.ContainsKey(t.Id))return "gone";
        const float come=1.0f;float near=Smooth(age/come);p.Slot=p.Notch;var to=InSlot(p,t,t.Grip);
        Bring(p,to with {At=to.At+t.Grip.Axis(new Vector3(0,-.6f,.8f))*(.045f*(1-Smooth((age-.55f)/.45f)))},null,near);
        if(age<come+.10f)return null;
        // (the hand's on it still: it goes down empty)
        if(!p.Spent){p.Spent=true;Pipes();}
        p.Show=0;p.HoldOpen=Ease((age-come-.10f)/.15f);
        return age>=come+.22f?"complete":null;
    }

    // A long pull on it - the water bubbling, the coals bright - held a moment, and a great deal of smoke.
    string RunDraw(Job j,ActorPose a,float age)
    {
        var p=j.P;if(p.On==null||!items.ContainsKey(p.On.Id))return "gone";
        const float stays=2.5f,out_=3.15f;float come=p.ByHand?SmokeThere:Approach,go=p.ByHand?SmokeBack:Return,u=age-come;
        p.AtLips=p.ByHand&&u<stays;p.Lipped=p.ByHand;p.Away=Ease(age/come)*(1-Ease((u-stays)/go));
        if(!p.ByHand&&!Move(p,DragPose(p,a.Lips,a.Lips.Axis(Z)),p.Away,false))return "lost mouth contact";
        p.Action=p.On.Lit?Ease((u-.05f)/.35f)*(1-Ease((u-stays+.35f)/.30f)):.35f*Ease((u-.05f)/.35f)*(1-Ease((u-stays+.35f)/.30f));
        float lips=Ease((age-come+.35f)/.35f)*(1-Ease((u-stays)/.3f)),kept=Ease((u-stays+.1f)/.25f)*(1-Ease((u-out_+.05f)/.12f)),breath=Ease((u-out_)/.18f)*(1-Ease((u-out_-1.55f)/.60f));
        if(!p.On.Lit)breath*=.0f;
        Hear(j,0,u-out_+.05f,"breath",a.Lips.At);if(u>stays&&(j.Heard&32)==0){j.Heard|=32;Dragged?.Invoke(p);}
        faces.Add(new(p.Owner,Use.Puff,.03f*lips+.34f*breath,.40f*lips+.60f*breath+.10f*kept,0,p.Action,breath,.32f*p.Action+.45f*kept+.25f*breath,0,MathF.Max(MathF.Max(lips,breath),Ease((age-come+.35f)/.35f)*(1-Ease((u-out_-1.55f)/.6f))),.45f*breath,Round:Parted(p,come-age,u-stays)*(1-breath)));
        return u>=MathF.Max(stays+go,out_+2.2f)?"complete":null;
    }

    // ---- stirred; a thing put on it
    string RunStir(Job j,ActorPose a,float age)
    {
        var p=j.P;bool spoon=p.Rig.Kind=="spoon";var g=spoon?j.T:p;if(g==null||!items.ContainsKey(g.Id))return "gone";
        const float come=.85f,leaves=3.35f,go=.80f;float near=There(age,come,leaves,go),inIt=Smooth((age-.75f)/.35f)*(1-Smooth((age-leaves+.30f)/.35f)),on=Ease((age-1.05f)/.25f)*(1-Ease((age-leaves+.35f)/.25f));
        float dt=j.Was>0?Math.Clamp((float)(clock-j.Was),0,.1f):0;j.Was=clock;
        p.Turns+=dt*on*8.2f;float turn=p.Turns;
        if(on>.3f&&g.Fill>0&&g.Capacity>0){g.Inside.Stir(dt*1.7f);g.Liquid=g.Mixed=RpRecipes.Middle(g.Mix);if(age>1.5f&&g.Dress.Art!=Art.None)g.Dress=g.Dress with {Art=Art.None};}
        g.Stirred=on;
        if(spoon)
        {
            var f=FrontOf(a,g.Side??Other(p.Side.Value));var m=TwoHands.Stir;
            if(g.Side!=null)Bring(g,new(f.At(m.At),f.Turn(m.One)),f.Way(m.OneSide),near);
            // round inside it: its bowl near the wall, its stem on the rim across
            var r=g.Rig;float rim=r.Rim[2],wide=r.Wall[^1][1],floor=r.Bands[0][0],deep=MathF.Max(floor+.006f,rim-.105f);
            float inner=MathF.Min(Inside(r,deep+.010f)-.012f,wide*.62f);if(inner<.002f)inner=.002f;
            var foot=new Vector3(MathF.Cos(turn)*inner,MathF.Sin(turn)*inner,deep);
            // (its stem leant to the hand that has it, going round a little with it)
            var lean=g.Side!=null?Vector3.Transform(Vector3.Transform(Z,f.Turn(m.Two)),Quaternion.Inverse(f.Turn(m.One))):Vector3.Transform(Unit(Flat(a.Shoulder(p.Side.Value)-g.Grip.At),Z)*.30f+Y,Quaternion.Inverse(g.Grip.Turn));
            lean=Unit(lean+new Vector3(MathF.Cos(turn),MathF.Sin(turn),0)*.10f,Z);
            // (over the rim, never through its side)
            {
                float up=MathF.Max(rim-deep,.01f),room=MathF.Max(MathF.Min(wide,Inside(r,rim))-.0055f,.004f);var over=new Vector3(foot.X+lean.X/MathF.Max(lean.Z,.2f)*up,foot.Y+lean.Y/MathF.Max(lean.Z,.2f)*up,0);
                if(over.Length()>room)over*=room/over.Length();lean=Unit(new((over.X-foot.X)/up,(over.Y-foot.Y)/up,1),Z);
            }
            var way=g.Grip.Axis(lean);
            var goal=AtSocket(p,new(0,0,.004f),g.World(foot)+way*(.115f*g.Size*(1-inIt)),Quaternion.Normalize(Between(Z,way)));
            Bring(p,goal,g.Side!=null?f.Way(m.TwoSide):null,near);
        }
        else
        {
            var f=FrontOf(a,p.Side);var m=TwoHands.Straw;
            Bring(p,new(f.At(m.At),f.Turn(m.One)),f.Way(m.OneSide),near);
            if(age>.20f&&age<leaves+.10f)
            {
                var end=GlassTops.StrawHeld(p.Rig,p.Tops,p.Turns+p.StrawAt);
                caps[(p.Owner,Other(p.Side.Value))]=new(p.Id,p.World(end),p.Grip.Axis(Z),f.Way(m.TwoSide),p.Size){Local=end,How="straw"};
            }
        }
        Watches(p.Owner,Use.Stir,g.World(new(g.Rig.Rim)),near*.8f);
        if(age<leaves+go)return null;
        g.Stirred=0;return "complete";
    }
    static float Inside(PropRig r,float at){var q=r.Inner;if(at<=q[0][0])return q[0][1];for(int i=1;i<q.Length;i++)if(at<=q[i][0])return q[i-1][1]+(q[i][1]-q[i-1][1])*(at-q[i-1][0])/MathF.Max(q[i][0]-q[i-1][0],1e-6f);return q[^1][1];}
    string RunDress(Job j,ActorPose a,float age)
    {
        // (it stands there: down onto it where it is, by whichever hand)
        var p=j.P;var hand=p.Side is {} its?Other(its):j.R.Into;var f=FrontOf(a,Other(hand));var m=TwoHands.Dress;
        const float come=.75f,lets=1.15f,leaves=1.35f,go=.75f;float near=There(age,come,leaves,go);
        if(p.Side!=null)Bring(p,p.Making?HeldUp(a,p):new(f.At(m.At),f.Turn(m.One)),f.Way(m.OneSide),near);else if(!p.Placed)return "gone";
        if(p.Placed){p.Wants=new(p.Owner,hand,p.World(new(p.Rig.Rim))+Y*(.075f*p.Size)-Flat(f.Way(new(0,0,.05f))));reaches.Add(p.Wants.Value);}
        // (down to its rim, open, up again. Taken off: the same)
        if(age>.10f&&age<leaves+.12f)
        {
            float high=.060f*(1-Smooth((age-.72f)/.36f))+.050f*Smooth((age-lets)/.30f);
            var at=new Vector3(0,0,p.Rig.Rim[2]+.026f+high);
            caps[(p.Owner,hand)]=new(p.Id,p.World(at),Vector3.Transform(Z,f.Turn(m.Two)),f.Way(m.TwoSide),p.Size){Local=at,How="top",Open=Ease((age-lets+.06f)/.12f)};
        }
        if(age>=lets&&(j.Heard&2)==0){j.Heard|=2;if(j.R.Top!=0){SetTop(p.Owner,p.Id,j.R.Top,j.R.Hold);Dressed?.Invoke(p,j.R.Top,j.R.Hold);}}
        Watches(p.Owner,Use.Dress,p.World(new(p.Rig.Rim)),near*.8f);
        return age>=leaves+go?"complete":null;
    }
    public event Action<Prop,Top,bool> Dressed;

    // ---- a lollipop: at the lips, a taste of it
    string RunTaste(Job j,ActorPose a,float age)
    {
        var p=j.P;float come=p.ByHand?SmokeThere:Approach,go=p.ByHand?SmokeBack:Return;const float stays=1.7f;float u=age-come;
        p.AtLips=p.ByHand&&u<stays;p.Lipped=p.ByHand;p.Away=Ease(age/come)*(1-Ease((u-stays)/go));
        if(!p.ByHand&&!Move(p,DragPose(p,a.Lips,a.Lips.Axis(Z)),p.Away,false))return "lost mouth contact";
        float on=Ease((u+.18f)/.20f)*(1-Ease((u-stays+.10f)/.25f)),beat=.5f+.5f*MathF.Sin(u*5.4f);
        p.Taste=on;if(u>0&&u<stays)p.Fill=MathF.Max(.06f,p.Fill-(float)Math.Clamp(clock-j.Was,0,.1)*.022f);j.Was=clock;
        faces.Add(new(p.Owner,Use.Taste,(.10f+.16f*beat)*on,(.30f+.25f*(1-beat))*on,0,.10f*beat*on,0,.30f*on,.22f*on+.30f*Ease((u-stays)/.3f)*(1-Ease((u-stays-.5f)/.4f)),MathF.Max(on,.6f*Ease((u-stays)/.3f)*(1-Ease((u-stays-.5f)/.4f)))));
        return u>=stays+go?"complete":null;
    }
}
