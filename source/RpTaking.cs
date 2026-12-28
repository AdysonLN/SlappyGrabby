#nullable disable
using GrabbySlappy;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using static SlappyProps.PropTurns;
using static SlappyProps.SceneMath;

namespace SlappyProps;

// One out of many: a cigar out of its box, a beer out of its six, a match out of its box, a hose off its hook. What it's taken out of is
// in the other hand, or put down - anybody's.
public sealed partial class PropScene
{
    /// <summary>Put in there, to be taken out of it.</summary>
    public bool TuckIn(long id,long from,int slot)
    {
        if(!items.TryGetValue(id,out var p)||!items.TryGetValue(from,out var t)||p.Busy||p.Side==null||t.Rig.Gives!=p.Like&&!(t.Rig.Kind=="hookah"&&p.Rig.Kind=="hose")&&!(t.Rig.Kind=="pack"&&p.Like=="rp_cigarette"))return false;
        if(t.Rig.Kind=="hookah"){if(slot<0||slot>1||p.On!=t&&(t.Taken>>slot&1)!=0)return false;}
        else if(t.Rig.Kind=="pack")slot=0;
        else{if(t.Count<=0)return false;slot=Round(t)?Nearest(t,p):t.Rig.Kind=="crate"?FromSix(t,p,null):t.Rig.Slots.Length>0?t.Count-1:0;}
        p.Pack=t;p.Slot=slot;p.On=t.Rig.Kind=="hookah"?t:null;p.Notch=slot;Rest(p);return true;
    }
    public static int FreePort(Prop hookah)=>(hookah.Taken&1)==0?0:(hookah.Taken&2)==0?1:-1;
    // As it's in there, that being so.
    static Pose InSlot(Prop p,Prop t,Pose at)
    {
        var r=t.Rig;Quaternion own;Vector3 spot;
        // (somebody's pack: as it stands in there, one pushed up a little)
        if(r.Kind=="pack"){var was=p.Pack;p.Pack=t;var stands=InPack(p,at);p.Pack=was;return stands with {At=stands.At+at.Axis(Z)*(.030f*t.Size*t.Open)};}
        switch(r.Kind)
        {
            case "hookah":
            {
                var h=r.Hooks[Math.Clamp(p.Slot,0,1)];var way=new Vector3(h[3],h[4],h[5]);
                own=Ape.Posing.TwoBone.Between(Z,-way);spot=new Vector3(h[0],h[1],h[2])+way*p.Rig.Chain[1];break;
            }
            // (a slice of a round: turned as it lies there)
            case "box":{var s=r.Slots[p.Slot];own=Rot(X,-MathF.PI/2);if(s.Length>3)own=Quaternion.Normalize(Rot(Z,s[3])*own);spot=new(s[0],s[1],s[2]);break;}
            case "matchbox":own=Quaternion.Identity;spot=new Vector3(.004f,.0024f,.0026f+r.Slide*Ease(t.Open));break;
            case "bag":{var s=r.Slots[p.Slot%Math.Max(1,r.Slots.Length)];own=s.Length>8?AsThere(s,Sign(p.Side)):InBag(Sign(p.Side));spot=new(s[0],s[1],s[2]);break;}   // (its near end up, leant to the hand that comes for it)
            default:own=Quaternion.Identity;spot=new(r.Slots[p.Slot]);break;
        }
        var turn=Quaternion.Normalize(at.Turn*own);
        return new(at.At+at.Axis((spot-r.Anchor)*t.Size)+Vector3.Transform(p.Rig.Anchor*p.Size,turn),turn);
    }
    // (one that's seen in there, a chip: just as that stands, a flat side of it to the fingers - where that is, which way it goes, one of its sides)
    static Quaternion AsThere(float[] s,float side)
    {
        Vector3 way=Unit(new(s[3],s[4],s[5]),-Z),flat=Unit(new(s[6],s[7],s[8]),X),like=Vector3.Transform(-Y,InBag(side));var best=flat;
        for(int i=0;i<4;i++,flat=Vector3.Cross(way,flat))if(Vector3.Dot(flat,like)>Vector3.Dot(best,like))best=flat;
        return Onto(Z,-Y,way,best);
    }
    static Vector3 WayOut(Prop p,Prop t){if(t.Rig.Kind=="bag"){var s=t.Rig.Slots[p.Slot%Math.Max(1,t.Rig.Slots.Length)];if(s.Length>8)return Unit(-new Vector3(s[3],s[4],s[5]),Z);}return Round(t)?SliceOut(t,p.Slot):OutOf(t).Way;}
    // (which way out of there, how far till it's clear)
    static (Vector3 Way,float Far) OutOf(Prop t)=>t.Rig.Kind switch{"pack"=>(Z,.075f),"crate"=>t.Rig.Neck>0?(Z,.150f):(-Z,.060f),"box"=>(Z,.055f),"matchbox"=>(Z,.050f),"bag"=>(Z,.085f),_=>(new Vector3(0,-.6f,.8f),.045f)};
    // ---- a round of slices, as wide as a forearm: it stays where it's held, and the one that's had is the one that lies to the hand that
    // comes for it - its crust that way. What's left lies on from there, round: moved up by one while its lid's down, when nobody sees.
    static int Slice(PropRig r,int round){int n=r.Slots.Length;round=(round%n+n)%n;for(int i=0;i<n;i++)if(((int)MathF.Round(r.Slots[i][3]/(MathF.Tau/n))%n+n)%n==round)return i;return 0;}
    // (where a hand has it as it's taken: a slice by its crust, that lifted off the bottom first - the way it's put down again. Lying flat there's no getting a thumb under it)
    static Pose Hadby(Prop p,Prop t)=>Round(t)?Tipped(p,InSlot(p,t,t.Grip),SliceUp):InSlot(p,t,t.Grip);
    const float InReach=.050f;
    const float SliceUp=52*MathF.PI/180;
    int Nearest(Prop t,Prop p)
    {
        if(actors.TryGetValue(p.Owner,out var a)&&t.Open<.02f)
        {
            Vector3 Own(Vector3 v)=>Vector3.Transform(v,Quaternion.Inverse(t.Grip.Turn));
            var to=Own(a.Shoulder(p.Side.Value)-t.Grip.At);var across=Own(a.Shoulder(p.Side.Value)-a.Shoulder(Other(p.Side.Value)));
            int n=t.Rig.Slots.Length;t.Ring=((int)MathF.Round(MathF.Atan2(to.X,-to.Y)/(MathF.Tau/n))%n+n)%n;t.RingBy=across.X<0?-1:1;t.Hole=false;
        }
        // (of those round it, the one that hand gets hold of easiest)
        if(t.Open<.02f&&Easiest!=null)
        {
            int all=t.Rig.Slots.Length,was=p.Slot;var ways=new Pose[all];
            for(int i=0;i<all;i++){p.Slot=i;ways[i]=Hadby(p,t);}
            int best=Easiest(p,ways);p.Slot=was;
            if(best>=0){t.Ring=((int)MathF.Round(t.Rig.Slots[best][3]/(MathF.Tau/all))%all+all)%all;t.Hole=false;}
        }
        return Slice(t.Rig,t.Ring);
    }
    // (which places are empty, by how many there still are: nobody said, the last ones)
    static int Emptied(Prop t){int all=t.Rig.Holds,gone=Math.Clamp(all-t.Count,0,all);if(System.Numerics.BitOperations.PopCount((uint)t.Empty)!=gone||t.Empty>>all!=0)t.Empty=((1<<gone)-1)<<(all-gone);return t.Empty;}
    // (the one of a six that hand has it easiest to: held, the furthest over to its own side, and ahead of the rest. Put down, the nearest)
    int FromSix(Prop t,Prop p,Quaternion? held)
    {
        int none=Emptied(t),best=-1;float most=float.MinValue;if(!actors.TryGetValue(p.Owner,out var a))return Math.Max(0,t.Count-1);
        for(int i=0;i<t.Rig.Slots.Length;i++)
        {
            if((none>>i&1)!=0)continue;
            float good=held is {} turn?Handy(a,p,turn,t.Rig.Slots[i]):-Vector3.Distance(t.World(new(t.Rig.Slots[i][0],t.Rig.Slots[i][1],t.Rig.Neck)),a.Shoulder(p.Side.Value));
            if(good>most+.001f){most=good;best=i;}
        }
        return best<0?0:best;
    }
    static float Handy(ActorPose a,Prop p,Quaternion turn,float[] slot){var f=FrontOf(a,p.Side);var off=Vector3.Transform(new Vector3(slot[0],slot[1],0),turn);return Vector3.Dot(off,f.Way(X))+.4f*Vector3.Dot(off,f.Way(Z));}
    // (up, and out over its edge)
    static Vector3 SliceOut(Prop t,int slot){var s=t.Rig.Slots[slot];return Unit(Unit(new(s[0],s[1],0),-Y)*.45f+Z,Z);}
    static void SlicesLeft(Prop p,int first)
    {
        if(p.Open<.001f)p.Hole=false;
        int n=p.Rig.Slots.Length,from=p.Hole?1:0;
        for(int o=0;o<n;o++){int i=Slice(p.Rig,p.Ring+p.RingBy*o);if(o<from||o>=from+p.Count)p.Parts[first+i]=Gone(new(p.Rig.Slots[i][0],p.Rig.Slots[i][1],p.Rig.Slots[i][2]));}
    }
    /// <summary>Something small in the one hand, a box as wide as that in the other: held beside it, up, the arm clear of it.</summary>
    internal static readonly Vector3 BesideIt=new(.150f,-.150f,.480f);
    internal Vector3 Beside(Prop p,Vector3 rest,float outward,float dt)
    {
        bool wide=false;
        if(rest.Y<-.18f&&p.Rig.Kind is not("purse" or "pistol" or "rope" or "gift" or "box" or "ashtray" or "crate" or "hookah" or "towel" or "dumbbell" or "book"))
            foreach(var q in items.Values)wide|=q.Owner==p.Owner&&q.Side!=null&&q.Side!=p.Side&&Round(q);
        p.ByIt=Math.Clamp(p.ByIt+(wide?dt:-dt)*1.7f,0,1);
        return p.ByIt<=0?rest:Vector3.Lerp(rest,BesideIt with {X=BesideIt.X*outward},Smooth(p.ByIt));
    }
    /// <summary>A box as wide as an arm, slices in it: never turned round, held low.</summary>
    static bool Round(Prop t)=>t.Rig.Kind=="box"&&t.Rig.Slots.Length>0&&t.Rig.Slots[0].Length>3;
    internal const float SixAlong=1;
    internal const float TakeFast=1.6f;                          // (one to throw, and the next: that much quicker)
    internal const float HadAt=1.42f;
    // (a lid lifted before it's had: a big one takes a while)
    internal static float LidTime(Prop t)=>t==null||t.Rig.Kind!="box"?0:Round(t)?1.05f:.80f;
    string RunTakeFrom(Job j,ActorPose a,float age)
    {
        var p=j.P;var t=j.T;if(t==null||!items.ContainsKey(t.Id))return "gone";
        // (its lid still down: which one it'll be, now the hand that takes it is known)
        if(Round(t)&&p.Pack==t&&t.Open<.02f&&age<.6f)p.Slot=Nearest(t,p);
        bool lid=t.Rig.Kind=="box",held=t.Side!=null&&t.Owner==p.Owner,slides=t.Rig.Kind=="matchbox";
        // (called off before it's had: put back. A lid's opened first)
        float end=j.Hold;bool stop=age>=end;float v=stop?end:age,opens=0;if(lid){opens=v;float more=LidTime(t);age=age<more?0:age-more;end-=more;v=stop?MathF.Max(end,0):age;}
        const float reach=.72f,outBy=.62f,home=.85f;float clear=HadAt+outBy,done=clear+home;
        float gone=stop?age-end:0;
        var f=FrontOf(a,p.Side);var hand=Other(t.Side??p.Side.Value);
        Vector3? side=null;
        if(held&&!Round(t))
        {
            // up before them, to where both hands have it easy
            var m=t.Rig.Kind switch{"crate"=>t.Rig.Neck>0?TwoHands.FromSix:TwoHands.FromCans,"box"=>TwoHands.FromBox,"bag"=>TwoHands.FromBag,_=>TwoHands.FromMatches};
            var o=FrontOf(a,t.Side);float near=Smooth((lid?opens:v)/.85f)*(1-Smooth((stop?gone:age-clear+.10f)/.85f));
            // (clear of their chest, however much of it there is)
            var there=o.At(m.At);var turned=o.Turn(m.One);
            // (the box moved along, if the one that's to be had lies on the side that hand comes from: right in front of its own elbow no wrist takes it up)
            if(lid&&p.Slot>=0&&p.Slot<t.Rig.Slots.Length)
            {
                float its=-Sign(t.Side),at=t.Rig.Slots[p.Slot][0]*its;
                if(at<InReach)there+=Vector3.Transform(X,turned)*((InReach-at)*its*t.Size);
            }
            // (a six moved along by where the one that's had stands in it: that hand goes about to the same spot each time)
            if(t.Rig.Kind=="crate")
            {
                var as_=t.Round?Quaternion.Normalize(turned*Rot(Z,MathF.PI)):turned;if(p.Pack==t&&age<.45f)p.Slot=FromSix(t,p,as_);
                Vector3 Off(float[] s)=>Vector3.Transform(new Vector3(s[0],s[1],0),as_);int first=0;for(int i=1;i<t.Rig.Slots.Length;i++)if(Handy(a,p,as_,t.Rig.Slots[i])>Handy(a,p,as_,t.Rig.Slots[first])+.001f)first=i;
                if(p.Slot>=0&&p.Slot<t.Rig.Slots.Length)there+=Flat(Off(t.Rig.Slots[first])-Off(t.Rig.Slots[p.Slot]))*(SixAlong*t.Size);
            }
            if(a.Room!=null&&!slides){var off=Vector3.Transform(there-o.Middle,Quaternion.Inverse(o.Chest));there=o.Middle+Vector3.Transform(a.Room.Clear(t.Rig,t.Size,Quaternion.Normalize(Quaternion.Inverse(o.Chest)*turned),off,a.RoomScale,-1),o.Chest);}
            Bring(t,new(there,turned),o.Way(m.OneSide),near);side=o.Way(m.TwoSide);
        }
        if(t.Rig.Kind!="pack")t.Open=lid?(Round(t)?Smooth((opens-.70f)/.85f):Smooth((opens-.80f)/.62f))*(1-Smooth((stop?gone:age-clear-(Round(t)?.26f:0))/(Round(t)?.60f:.45f))):slides?Turn(v,.55f,.85f)*(1-Ease((stop?gone:age-clear-.05f)/.22f)):0;
        // (its lid, heard as it comes up)
        if(lid&&!stop&&opens>=.82f&&(j.Heard&8)==0){j.Heard|=8;if(opens<1.15f)heard.Add(new(p.Owner,"lid",t.Grip.At,t.Type));}
        if(lid&&opens>.05f&&opens<(Round(t)?1.32f:1.36f)&&!stop)
        {
            // (its lid lifted first, by its front edge)
            var pin=new Vector3(t.Rig.Hinge);var edge=new Vector3(0,-t.Rig.Hinge[1]-.004f,t.Rig.Hinge[2]+.006f);
            var at=pin+Vector3.Transform(edge-pin,Rot(X,-1.80f*Ease(t.Open)));
            caps[(p.Owner,p.Side.Value)]=new(t.Id,t.World(at),t.Grip.Axis(X*Sign(p.Side)),f.Way(Unit(new(-.3f,-.35f,.9f),Z)),t.Size){Local=at,How="lid"};
        }
        // (a cigarette out of somebody's pack: by the end that shows, from over it)
        if(!held&&p.Rig.Kind=="smoke"&&(stop||age<clear+.05f))p.Out=t.Rig.Kind=="pack"?2:1;
        // (a bottle: by its neck, from over it - till it's out)
        p.ByTop=t.Rig.Kind=="crate"&&t.Rig.Neck>0&&(stop||age<clear-.10f);
        p.Reaching=!stop&&(lid?opens>.05f:v>reach-.42f);p.Placing=true;if(side is {} sd)p.HandWay=sd;p.HoldOpen=1-Ease((v-HadAt+.24f)/.22f);
        if(!stop&&age>=HadAt)
        {
            if(p.Pack!=null)
            {
                // (from here on where that was, by the chest: what it came out of goes back down)
                var was=Hadby(p,t);j.Out=new(Vector3.Transform(was.At-f.Middle,Quaternion.Inverse(f.Chest)),Quaternion.Normalize(Quaternion.Inverse(f.Chest)*was.Turn));j.OutWay=Vector3.Transform(t.Grip.Axis(WayOut(p,t)),Quaternion.Inverse(f.Chest));
                p.Pack=null;if(t.Rig.Kind=="hookah")t.Taken|=1<<p.Slot;else if(t.Rig.Kind!="pack"){if(t.Rig.Kind=="crate")t.Empty=Emptied(t)|1<<Math.Clamp(p.Slot,0,29);t.Count=Math.Max(0,t.Count-1);t.Hole=Round(t);}
                Hear(j,1,0,"take",p.Grip.At);
            }
            // clear of it, then to where it's held
            var own=new Pose(f.Middle+Vector3.Transform(j.Out.At,f.Chest),Quaternion.Normalize(f.Chest*j.Out.Turn));var far=Round(t)?.110f:OutOf(t).Far;
            var up=Vector3.Transform(j.OutWay,f.Chest)*(far*t.Size*Smooth((age-HadAt)/outBy));
            float back=Smooth((age-clear+.22f)/(home+.22f));
            if(p.Rig.Small!=0)
            {
                // (small enough to go straight in, a crisp: from there to the mouth, not down first)
                float t0=age-clear+.34f;string eaten=t0>0?RunBite(j,a,t0):null;
                if(t0<BiteThere){var mouth=t0>0?p.ToBe.Value:own;p.ToBe=Pose.Blend(own with {At=own.At+up},mouth,Smooth(t0/BiteThere));p.Grip=p.ToBe.Value;p.Away=1;p.HoldOpen=0;}
                p.HandWay=p.ToBe?.Axis(-Y);
                if(t0<=.1f)Watches(p.Owner,Use.TakeFrom,t.Grip.At+Y*.08f,1-Ease(t0/.1f));
                return eaten;
            }
            p.ToBe=own with {At=own.At+up};p.Grip=Pose.Blend(p.ToBe.Value,p.Grip,back);p.Away=1-back;p.HoldOpen=0;
        }
        else {p.Pack=t;p.Grip=Hadby(p,t);p.ToBe=p.Grip;p.Away=1;if(p.Rig.Small!=0)p.HandWay=p.Grip.Axis(-Y);}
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
        if(t.Rig.Kind=="firework")return RunFuse(j,a,age);
        const float come=.85f,leaves=3.10f,go=.85f;float near=There(age,come,leaves,go);
        var spot=t.World(new Vector3(t.Rig.Coals)+Z*.004f);var from=a.Shoulder(p.Side.Value);var ahead=Unit(Flat(spot-from),Z);
        bool match=p.Rig.Kind=="match";float round=(age-come)*1.6f;
        var on=spot-ahead*(.014f*t.Size)+new Vector3(MathF.Cos(round),0,MathF.Sin(round))*(.009f*t.Size)+Y*(match?.003f:.006f);
        // (its flame to them from their own side, leant over)
        var goal=AtSocket(p,TipOf(p),on,match?Quaternion.Normalize(Ape.Posing.TwoBone.Between(Z,Unit(ahead*.80f+Y*.12f,Z))):Quaternion.Normalize(Ape.Posing.TwoBone.Between(Z,Unit(ahead*.62f+Y*.78f,Y))));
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
        float come=p.ByHand?SmokeThere:Approach,go=p.ByHand?SmokeBack:Return,u=age-come;var d=j.Drag;j.LipsAt=come;d.Step(u);j.Held=d.Held;float stays=d.Leaves,out_=d.OutAt;
        p.AtLips=p.ByHand&&u<stays;p.Lipped=p.ByHand;p.Away=Ease(age/come)*(1-Ease((u-stays)/go));
        if(!p.ByHand&&!Move(p,DragPose(p,a.Lips,a.Lips.Axis(Z)),p.Away,false))return "lost mouth contact";
        p.Action=d.Flow(u)*(p.On.Lit?1:.35f);
        float lips=Ease((age-come+.35f)/.35f)*(1-Ease((u-stays)/.3f)),kept=Ease((u-stays+.1f)/.25f)*(1-Ease((u-out_+.05f)/.12f)),breath;(float smoke,breath)=d.Breath(u);
        if(!p.On.Lit)smoke=breath=0;
        Hear(j,0,u-out_+.05f,"breath",a.Lips.At);if(u>stays&&(j.Heard&32)==0){j.Heard|=32;p.Took=d.Much;Dragged?.Invoke(p);}
        faces.Add(new(p.Owner,Use.Puff,.03f*lips+.34f*breath,.40f*lips+.60f*breath+.10f*kept,0,p.Action,smoke,.32f*p.Action+.45f*kept+.25f*breath,0,MathF.Max(MathF.Max(lips,breath),Ease((age-come+.35f)/.35f)*(1-Ease((u-out_-d.Out+.1f)/.6f))),.45f*breath,Round:Parted(p,come-age,u-stays)*(1-breath)));
        return u>=MathF.Max(stays+go,out_+d.Out+.5f)?"complete":null;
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
            var goal=AtSocket(p,new(0,0,.004f),g.World(foot)+way*(.115f*g.Size*(1-inIt)),Quaternion.Normalize(Ape.Posing.TwoBone.Between(Z,way)));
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
