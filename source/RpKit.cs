#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace SlappyProps;

// Beer by the six, cigars, matches, ashtrays, lollipops: what each has of its own to keep (how far it's burnt, what's been stubbed out in it),
// what of its model moves with that - and what's done with two hands.
public sealed partial class PropScene
{
    // ---- what goes on by itself
    const float CigarLasts=1500, CigarAsh=210, MatchLasts=15, SweetLasts=420;   // (seconds)
    void Lives(Prop p,float dt)
    {
        dt=Math.Clamp(dt,0,.25f);
        switch(p.Rig.Kind)
        {
            case "dumbbell" or "fan" or "towel" or "book" or "bubbles" or "ball" or "dart":GymLives(p,dt);break;
            case "sparkler":SparkLives(p,dt);break;
            case "hoop":HoopLives(p,dt);break;
            case "smoke" when BurnsDown(p):Smoulders(p,dt);break;
            case "smoke" when p.Rig.Burns.Length==3:
                if(p.Lit&&p.Pack==null)
                {
                    bool drawn=p.Action>.3f;
                    p.Fill=MathF.Max(0,p.Fill-dt*(drawn?14:1)/CigarLasts);p.Ash+=dt*(drawn?16:1)/CigarAsh;
                    if(p.Fill<=0)Light(p,false);
                }
                // (more than hangs on: it falls off by itself)
                if(p.Ash>1)DropAsh(p);
                if(p.Fell>=0){p.Fell+=dt;if(p.Fell>.55f)p.Fell=-1;}
                if(p.Snipped>=0){p.Snipped+=dt;if(p.Snipped>.7f)p.Snipped=-1;}
                break;
            case "match":
                if(p.Lit){p.Fill=MathF.Max(0,p.Fill-dt/MatchLasts);if(p.Fill<=0)Light(p,false);}
                break;
            case "food":if(p.Fell>=0){p.Fell+=dt;if(p.Fell>.65f)p.Fell=-1;}break;
            case "sweet":
                if(p.Mouth&&p.Side==null)p.Fill=MathF.Max(.06f,p.Fill-dt/SweetLasts);
                break;
        }
    }
    /// <summary>Its ash off.</summary>
    void DropAsh(Prop p){float had=MathF.Min(p.Ash,1);Drop(p);Fell_?.Invoke(p,had*.6f);}
    static void Drop(Prop p){p.FellFrom=MathF.Min(p.Ash,1);p.Fell=0;p.Ash=.03f;}
    /// <summary>Where it burns: that end of it, however short it is by now.</summary>
    internal static Vector3 TipOf(Prop p)
    {
        var r=p.Rig;
        if(r.Burns.Length==3)return new(0,0,r.Burns[1]+(r.Burns[0]-r.Burns[1])*p.Fill+p.Pushed);
        if(r.Kind=="match"){var (x,z)=Burnt(p);return new(x*.6f,0,MathF.Min(z+.013f,r.Tip[2]-.002f*(1-p.Fill)));}
        if(r.Kind=="sparkler")return new(0,0,SparkZ(p));
        return r.Tip.Length==3?new(r.Tip):default;
    }
    // (a match: how far down it's charred, and how far over what's charred has bent)
    static (float X,float Z) Burnt(Prop p){var b=p.Rig.Burn;float gone=1-p.Fill;return (.0042f*gone*gone,b[2]+(b[1]-.0016f-b[2])*p.Fill);}

    static readonly Vector3 None=new(.0001f);
    static Part Gone(Vector3 at)=>Part.Map(at,at,Quaternion.Identity,None);
    // (a lid in the other hand: where that has it by now)
    static Vector3 LidOff(Prop p){float o=Ease(p.Open);return new(p.LidBy*.060f*o*o,0,(.045f+.35f*p.Rig.Lid[2])*o);}
    /// <summary>What of it moves, over what its rig does by itself.</summary>
    void SampleMore(Prop p)
    {
        var r=p.Rig;var b=p.Parts;
        // (the world's down, as it has that)
        Vector3 Down(float t)=>Vector3.Transform(-Y*(4.9f*t*t/p.Size),Quaternion.Inverse(p.Grip.Turn));
        switch(r.Kind)
        {
            case "smoke" when r.Thins.Length>0:SampleBurn(p);break;
            case "smoke" when r.Burns.Length==3:
            {
                float foot=TipOf(p).Z,off=foot-r.Burns[0],full=r.Burns[2];var by=Z*off;var at=new Vector3(0,0,r.Burns[0]);
                bool been=p.Lit||p.Fill<.9999f;
                b[2]=Part.Move(by);
                b[3]=!p.Cut?Part.Identity:p.Snipped>=0?Part.Move(Down(p.Snipped)-Z*(.004f*MathF.Min(1,p.Snipped*8))):Gone(default);
                b[4]=been?Part.Move(by):Gone(at);
                b[7]=p.Lit?Part.Move(by):Gone(at);
                // (from its coal, as long as it's got: a stub of it's always there once it's been lit)
                float ash=p.Fell>=0?p.FellFrom:p.Ash;var fell=p.Fell>=0?Down(p.Fell):default;
                if(!been||ash<.004f)b[5]=b[6]=Gone(at);
                else{b[5]=Part.Move(by+fell);b[6]=Part.Move(by+fell-Z*(full*(1-MathF.Max(ash,.05f))));}
                break;
            }
            case "firework" or "sparkler":SampleFire(p);break;
            case "hoop":SampleHoop(p);break;
            case "dartboard":SampleBoard(p);break;
            case "match":
            {
                var (x,z)=Burnt(p);var m=r.Burn;
                b[2]=Part.Move(Z*(z-m[0]));b[3]=Part.Move(new(x,0,-x*.35f));b[4]=p.Lit||p.Fill<.999f?Part.Move(new(x,0,-x*.35f)):Gone(new(0,0,m[1]));
                break;
            }
            case "gift":
            {
                // (a ring's box: its lid back on its hinge. A big one: lifted off by the other hand - or tipped back too, if that's got something in it)
                float o=Ease(p.Open);
                if(p.LidBy==0){var pin=new Vector3(0,r.Box[4]-.002f,r.Lid[2]);b[2]=Part.Map(pin,pin,Rot(X,-1.75f*o),Vector3.One);}
                else b[2]=Part.Move(LidOff(p));
                break;
            }
            case "fan":SampleGym(p);break;
            case "book":SampleBook(p);break;
            case "bubbles":SampleSoap(p);break;
            case "cutter":b[2]=Part.Move(X*(-r.Travel*p.Action));b[3]=Part.Move(X*(r.Travel*p.Action));break;
            case "matchbox":b[2]=Part.Move(Z*(r.Slide*Ease(p.Open)));break;
            case "box":
            {
                var pin=new Vector3(r.Hinge);b[2]=Part.Map(pin,pin,Rot(X,-1.80f*Ease(p.Open)),Vector3.One);
                if(Round(p))SlicesLeft(p,3);else Left(p,3);break;
            }
            case "crate":Left(p,2);break;
            case "food":case "bag":case "console":SampleSnack(p);break;
            case "sweet":
            {
                float s=MathF.Cbrt(.10f+.90f*p.Fill);var at=new Vector3(0,0,r.Sweet[2]-r.Sweet[3]*.40f);b[2]=Part.Map(at,at,Quaternion.Identity,new(s));
                break;
            }
            case "ashtray":
            {
                var at=new Vector3(0,0,r.Floor-.0016f);b[2]=p.Fill<.015f?Gone(at):Part.Map(at,at,Quaternion.Identity,new(.45f+.55f*MathF.Sqrt(p.Fill),.45f+.55f*MathF.Sqrt(p.Fill),.15f+.85f*p.Fill));
                int c=0,g=0,m=0;foreach(char e in p.Ends){if(e=='c')c++;else if(e=='g')g++;else m++;}
                for(int i=0;i<13;i++)if(!(i<6?i<c:i<9?i-6<g:i-9<m))b[3+i]=Gone(at);
                break;
            }
            case "hookah":
                b[p.Lit?2:3]=Gone(new(r.Coals));
                for(int i=0;i<2;i++)if((p.Taken>>i&1)!=0)b[4+i]=Gone(new(r.Hooks[i][0],r.Hooks[i][1],r.Hooks[i][2]));
                break;
            case "bong":
            {
                var at=new Vector3(r.Bowl);
                if(r.Quartz!=0)
                {
                    b[3]=p.Glow<.02f?Gone(at):Part.Map(at-Z*.0212f,at-Z*.0212f,Quaternion.Identity,new(1,1,p.Glow));
                    b[4]=p.Bead<.02f?Gone(at-Z*.017f):Part.Map(at-Z*.017f,at-Z*.017f,Quaternion.Identity,new(MathF.Cbrt(p.Bead)*(1+.4f*(1-p.Bead)),MathF.Cbrt(p.Bead)*(1+.4f*(1-p.Bead)),p.Bead));
                }
                else{b[p.Glow>.3f?2:3]=Gone(at);if(p.Fill<.03f&&p.Glow<=.3f)b[2]=Gone(at);}
                // (up from the water as it's drawn; let go of from below, as it's cleared)
                var low=new Vector3(0,0,r.Air[0]);var top=new Vector3(0,0,r.Air[1]);
                b[5]=p.Haze<.02f?Gone(low):Part.Map(p.Clearing?top:low,p.Clearing?top:low,Quaternion.Identity,new(1,1,p.Haze));
                break;
            }
            case "lighter" when r.Jet.Length==3:
            {
                var at=new Vector3(r.Tip);float flick=1+.05f*MathF.Sin((float)clock*47)+.04f*MathF.Sin((float)clock*83);
                b[2]=JetDrawn||p.Flame<.02f?Gone(at):Part.Map(at,at,Quaternion.Identity,new(1,p.Flame*flick,1));b[3]=Part.Move(Y*(.0035f*p.Action));
                break;
            }
            case "drink" when r.Tab.Length==3:
            {
                // the ring up, the flap down with it, the ring back over
                var pin=new Vector3(r.Tab);float o=p.Open,lift=Ease(o/.45f)*(1-.93f*Ease((o-.62f)/.38f));
                b[2]=Part.Map(pin,pin,Rot(X,1.25f*lift),Vector3.One);b[3]=Part.Map(pin,pin,Rot(X,1.85f*Ease((o-.22f)/.30f)),Vector3.One);
                break;
            }
        }
        if(p.Flung>=0&&r.Cap.Length>0)
        {
            // (a crown popped off: up, round and round, down again)
            float t=p.Flung;var pivot=new Vector3(r.Cap);
            b[14]=t>.75f?Gone(pivot):Part.Map(pivot,pivot+Vector3.Transform(new Vector3(.35f*t,1.5f*t,.55f*t)/p.Size,Quaternion.Inverse(p.Grip.Turn))+Down(t),Rot(Vector3.Normalize(new(1,.3f,.2f)),17*t),Vector3.One);
        }
    }
    // (so many of them left in it: the last are taken first; one that's being taken is drawn by itself)
    void Left(Prop p,int first)
    {
        // (a six: whichever's nearest to the hand that takes is the one that goes, so it's not always the last)
        if(p.Rig.Kind=="crate")
        {
            int none=Emptied(p);foreach(var q in items.Values)if(q.Pack==p&&q.Slot is >=0 and <30)none|=1<<q.Slot;
            for(int i=0;i<p.Rig.Holds;i++)if((none>>i&1)!=0)p.Parts[first+i]=Gone(new(p.Rig.Slots[i][0],p.Rig.Slots[i][1],p.Rig.Slots[i][2]));
            return;
        }
        int n=p.Count;foreach(var q in items.Values)if(q.Pack==p)n--;
        for(int i=Math.Max(n,0);i<p.Rig.Holds;i++)p.Parts[first+i]=Gone(new(p.Rig.Slots[i][0],p.Rig.Slots[i][1],p.Rig.Slots[i][2]));
    }

    // ---- where two hands do something: the spot they meet at (off the middle of the shoulders, the chest's way), how each thing's turned there and
    // which side of it its hand's on. Looked for offline: the easiest for both arms. The one's hand x to its own side.
    internal readonly record struct Meet(Vector3 At,Quaternion One,Vector3 OneSide,Quaternion Two,Vector3 TwoSide);
    static Vector3 Mir(Vector3 v,float s)=>v with {X=v.X*s};
    static Quaternion Mir(Quaternion q,float s)=>s>0?q:new(q.X,-q.Y,-q.Z,q.W);
    readonly record struct Front(Quaternion Chest,Vector3 Middle,float Size,float S)
    {
        public Vector3 Way(Vector3 v)=>Vector3.Transform(Mir(v,S),Chest);
        public Vector3 At(Vector3 v)=>Middle+Way(v)*Size;
        public Quaternion Turn(Quaternion q)=>Quaternion.Normalize(Chest*Mir(q,S));
    }
    static Front FrontOf(ActorPose a,Hand? side)=>new(a.Chest==default?Facing(a.Lips.Axis(Z)):a.Chest,(a.LeftShoulder+a.RightShoulder)/2,a.Reach/.524f,Sign(side));
    // (that spot, but never nearer than their chest is out just there: the forearms go by before it, not through it)
    static Vector3 Before(ActorPose a,Front f,Vector3 at,float gap=.075f)
    {
        if(a.Room==null)return at;
        var off=Vector3.Transform(at-f.Middle,Quaternion.Inverse(f.Chest));float s=a.RoomScale;off.Z=MathF.Max(off.Z,a.Room.Ahead(off.Y-.09f*s,off.Y+.07f*s,s)+gap*s);
        return f.Middle+Vector3.Transform(off,f.Chest);
    }
    // One brought there and back. (near: how far)
    void Bring(Prop p,Pose goal,Vector3? way,float near,bool round=true)
    {
        // (not begun with yet: which way round the hand has it there is looked for as it sets off, not where that was going to be a moment ago)
        if(near<=0&&p.Up==null){p.Placing=true;p.Away=0;p.Lipped=false;return;}
        if(p.Round&&round)goal=goal with {Turn=Quaternion.Normalize(goal.Turn*Rot(Z,MathF.PI))};
        if(way is {} hand&&p.Rig.Kind=="drink")goal=goal with {Turn=HandleTo(p,goal.Turn,hand)};
        // (held up for a drink that's being made: from there, not from where it's only held)
        if(!p.Kept&&p.Up is {} up){goal=Pose.Blend(up,goal,near);p.Grip=p.Before;near=1-(1-Smooth(p.Raised))*(1-near);}
        p.Placing=true;p.Away=near;p.Lipped=false;
        goal=goal with {At=Ape.Posing.ArmPlacer.Within(actors[p.Owner].Shoulder(p.Side.Value),goal.At,.96f*actors[p.Owner].Reach)};
        p.ToBe=goal;p.Grip=Pose.Blend(p.Grip,goal,near);if(way is {} w)p.HandWay=w;
    }
    // (put down, a little further than an arm goes: the hand as near as it gets, the rest let be)
    const float Nearly=1.45f;
    internal static bool Near(ActorPose a,Hand hand,Vector3 pos)=>Vector3.Distance(pos,a.Shoulder(hand))<=a.Reach*Nearly;
    // (up to it softly, back softly)
    static float There(float age,float come,float leaves,float go)=>Smooth(age/come)*(1-Smooth((age-leaves)/go));

    // ---- the end cut off a cigar
    string RunSnip(Job j,ActorPose a,float age)
    {
        var p=j.P;var t=j.T;var f=FrontOf(a,p.Side);var m=TwoHands.Snip;
        const float come=.85f,cuts=1.30f,leaves=1.75f,go=.85f;
        float near=There(age,come,leaves,go),off=.030f*(1-Smooth((age-.70f)/.42f))+.034f*Smooth((age-1.50f)/.35f);
        var spot=Before(a,f,f.At(m.At));var one=f.Turn(m.One);var along=Vector3.Transform(Z,one);
        Bring(p,AtSocket(p,new(0,0,.0012f),spot,one),f.Way(m.OneSide),near);
        // (over the end of it, from off it; the two blades home at once, and open again)
        Bring(t,AtSocket(t,default,spot-along*(off*p.Size),f.Turn(m.Two)),f.Way(m.TwoSide),near);
        t.Action=Ease((age-cuts)/.09f)*(1-Ease((age-cuts-.22f)/.22f));
        if(age>=cuts+.06f&&!p.Cut){p.Cut=true;p.Snipped=0;}
        Hear(j,0,age-cuts-.05f,"snip",spot);
        Watches(p.Owner,Use.Snip,spot,near);
        return age>=leaves+go?"complete":null;
    }
    // (their eyes on it)
    void Watches(long who,Use of,Vector3 spot,float much)
    {
        var a=actors[who];var chest=a.Chest==default?Facing(a.Lips.Axis(Z)):a.Chest;
        faces.Add(new(who,of,0,0,0,0,0,.12f*much,0,Math.Max(.001f,.6f*much),0,Vector3.Transform(spot-(a.LeftShoulder+a.RightShoulder)/2,Quaternion.Inverse(chest)),much));
    }

    // ---- a match: along the side of its box, away from it, alight; shaken out
    internal const float StruckAt=1.02f;
    string RunStrike(Job j,ActorPose a,float age)
    {
        var p=j.P;var t=j.T;var f=FrontOf(a,p.Side);var m=TwoHands.Strike;
        const float come=.80f,leaves=1.30f,go=.80f;
        float near=There(age,come,leaves,go);
        var box=f.Turn(m.Two);if(t.Round)box=Quaternion.Normalize(box*Rot(Z,MathF.PI));var strip=Vector3.Transform(Z,box);var out_=Vector3.Transform(X,box)*(Vector3.Dot(Vector3.Transform(X,box),f.Way(X))<0?-1:1);
        // (set on the end of the strip, drawn along it - and off, in a curve)
        float run=Smooth((age-StruckAt+.06f)/.20f),rest=Ease((age-StruckAt-.12f)/.25f);
        var spot=Before(a,f,f.At(m.At));var on=spot+strip*((-.019f+.040f*run)*t.Size)+out_*((.0010f+.045f*rest)*t.Size)+strip*(.018f*rest*t.Size)+Y*(.02f*rest*t.Size);
        var side=t.Rig.Strike;
        Bring(t,AtSocket(t,new(side[0]*(Vector3.Dot(Vector3.Transform(X,box),f.Way(X))<0?-1:1),side[1],side[2]),spot,box),f.Way(m.TwoSide),near,false);
        Bring(p,AtSocket(p,new(0,0,p.Rig.Tip[2]),on,f.Turn(m.One)),f.Way(m.OneSide),near);
        if(age>=StruckAt&&!p.Lit&&p.Fill>.9f){Light(p,true);}
        Hear(j,0,age-StruckAt+.06f,"match",spot);
        Watches(p.Owner,Use.Strike,spot,near);
        return age>=leaves+go?"complete":null;
    }
    string RunShakeOut(Job j,ActorPose a,float age)
    {
        var p=j.P;var f=FrontOf(a,p.Side);const float out_=.52f;
        float near=There(age,.30f,.62f,.45f),s=MathF.Sin(MathF.Max(0,age-.16f)*2*MathF.PI*5.2f)*Ease((age-.16f)/.10f)*(1-Ease((age-out_)/.16f));
        var held=p.Grip;var at=held.At+f.Way(new(.03f,.06f,.05f))*f.Size;
        Bring(p,new(at+f.Way(X)*(.030f*s*f.Size),Quaternion.Normalize(Rot(f.Way(Z),-f.S*.55f*s)*held.Turn)),null,near);
        if(age>=out_&&p.Lit)Light(p,false);
        return age>=1.07f?"complete":null;
    }

    // ---- into an ashtray: its ash tapped off, the end of it stubbed out, itself laid down in the rim
    Pose InTray(Prop p,Prop t,Vector3 own,float down,float yaw,ActorPose a)
    {
        // (its burning end there: from the hand's side, so steeply down)
        var spot=t.World(own);var from=a.Shoulder(p.Side.Value);var ahead=Unit(Flat(spot-from),Z);ahead=Vector3.Transform(ahead,Rot(Y,yaw));
        var way=ahead*MathF.Cos(down)-Y*MathF.Sin(down);
        return AtSocket(p,TipOf(p),spot,Quaternion.Normalize(Ape.Posing.TwoBone.Between(Z,way)));
    }
    // How steeply down it goes in there to have its ash tapped off, to be stubbed out, and which way its other end is up, off facing whoever has it (a right
    // hand's): by how it's held, the way that wrist has it easiest. Worked out offline ("Grip fixes") - its end to them whatever the hold, it was folded double.
    static (float Tap,float Stub,float Way) TrayWay(Prop p)
    {
        const float d=MathF.PI/180;float s=-Sign(p.Side);
        var (tap,stub,way)=p.Rig.Kind=="match"?(32f,40f,150f):p.Pose switch{2 or 4=>(50f,62f,178f),3=>(28f,48f,-36f),1=>(50f,66f,-6f),_=>(50f,66f,-14f)};
        return (tap*d,stub*d,way*d*s);
    }
    string RunTap(Job j,ActorPose a,float age)
    {
        var p=j.P;var t=j.T;var f=FrontOf(a,p.Side);
        const float come=.75f,go=.75f,leaves=1.62f;
        float near=There(age,come,leaves,go),first=Bumped(age,1.02f),second=Bumped(age,1.27f),tap=first+second;
        Pose goal;
        if(t!=null)
        {
            if(!items.ContainsKey(t.Id))return "tray gone";
            var way=TrayWay(p);goal=InTray(p,t,new(0,0,t.Rig.Floor+.040f+Hang(p)),way.Tap,way.Way,a);
        }
        // (none near: out to the side, onto the ground)
        else goal=AtSocket(p,TipOf(p),f.At(new(.27f,-.42f,.30f)),Ape.Posing.TwoBone.Between(Z,f.Way(Vector3.Normalize(new(.35f,-.62f,.70f)))));
        // (knocked: its end down a little, quick, and up)
        var over=Vector3.Transform(X,goal.Turn);
        goal=goal with {Turn=Quaternion.Normalize(Rot(Unit(Vector3.Cross(Vector3.Transform(Z,goal.Turn),-Y),over),.16f*tap)*goal.Turn)};
        Bring(p,goal,null,near);
        if(age>=1.06f&&(j.Heard&4)==0){j.Heard|=4;Fell_?.Invoke(p,(p.Rig.Burns.Length==3?p.Ash:.18f)*.3f);}
        if(age>=1.31f&&(j.Heard&2)==0)
        {
            j.Heard|=2;float had=p.Rig.Burns.Length==3?p.Ash:.18f;
            if(p.Rig.Burns.Length==3)Drop(p);
            Fell_?.Invoke(p,had);
            if(t!=null)t.Fill=MathF.Min(1,t.Fill+.10f*MathF.Max(had,.12f));
        }
        Watches(p.Owner,Use.Tap,p.World(TipOf(p)),near*.8f);
        return age>=leaves+go?"complete":null;
    }
    static float Hang(Prop p)=>p.Rig.Burns.Length==3?p.Rig.Burns[2]*p.Ash:0;
    static float Bumped(float t,float at)=>Ease((t-at)/.05f)*(1-Ease((t-at-.05f)/.11f));
    /// <summary>So much ash knocked off one: (as it happens) its end, how much.</summary>
    public event Action<Prop,float> Fell_;
    string RunStub(Job j,ActorPose a,float age)
    {
        var p=j.P;var t=j.T;var f=FrontOf(a,p.Side);
        if(!items.ContainsKey(t.Id))return "tray gone";
        const float come=.80f,leaves=2.05f,go=.80f;
        float near=There(age,come,leaves,go),down=Smooth((age-.62f)/.45f)*(1-Smooth((age-leaves)/.30f)),grind=Ease((age-1.10f)/.12f)*(1-Ease((age-1.90f)/.12f)),turns=MathF.Sin((age-1.10f)*9.5f)*grind;
        var spot=new Vector3(.010f*turns,.006f*MathF.Cos((age-1.10f)*9.5f)*grind,t.Rig.Floor+.050f*(1-down)+.006f-.003f*grind+Hang(p)*(1-down));
        var way=TrayWay(p);var goal=InTray(p,t,spot,way.Stub,way.Way,a);
        goal=goal with {Turn=Quaternion.Normalize(Rot(Vector3.Transform(Z,goal.Turn),.7f*turns)*goal.Turn)};
        Bring(p,goal,null,near);
        if(age>=1.12f&&p.Ash>.05f){t.Fill=MathF.Min(1,t.Fill+.10f*p.Ash);p.Ash=.03f;}
        if(age>=1.45f&&p.Lit)Light(p,false);
        // (let go of, there: it's one of those in it now)
        if(age>=1.98f&&(j.Heard&2)==0){j.Heard|=2;p.Spent=true;Leave(t,p.Rig.Kind=="match"?'m':Fat(p.Rig)?'g':'c');t.Fill=MathF.Min(1,t.Fill+.05f);}
        if(p.Spent)p.Show=0;
        Watches(p.Owner,Use.StubOut,t.World(new(0,0,t.Rig.Floor)),near*.8f);
        return age>=leaves+go?"complete":null;
    }
    static void Leave(Prop t,char what)
    {
        int n=0;foreach(char c in t.Ends)if(c==what)n++;
        if(n<(what=='c'?6:what=='g'?3:4))t.Ends+=what;
    }
    /// <summary>(a pair's) how it is.</summary>
    public void SetMore(long id,float fill,int count,bool cut,float ash,string ends)
    {
        if(!items.TryGetValue(id,out var p)||p.Busy||p.Rig.Kind is "drink" or "shaker")return;
        if(BurnsDown(p)){HearBurn(p,fill,cut,ash);return;}
        // (a sparkler burns down here by itself: only what's news)
        if(p.Rig.Kind=="sparkler"&&p.Lit&&MathF.Abs(fill-p.Fill)<.15f)return;
        if(fill>=0)p.Fill=fill;if(count>=0&&p.Rig.Holds>0)p.Count=Math.Min(count,p.Rig.Holds);p.Cut=cut;p.Ash=ash;if(p.Rig.Kind=="ashtray")p.Ends=ends??"";
    }
    public void Refill(long id){if(items.TryGetValue(id,out var p)&&!p.Busy&&p.Rig.Holds>0)p.Count=p.Rig.Holds;}
    public void TakeOff(long id){if(items.TryGetValue(id,out var p)&&!p.Busy)p.On=null;}
    /// <summary>What's being put on it now. None: nothing is.</summary>
    public Top? TopOf(long id){foreach(var j in jobs)if(j.P.Id==id&&j.R.Action==Use.Dress)return j.R.Top;return null;}
    public void EmptyTray(long actor,long id){if(items.TryGetValue(id,out var t)&&t.Owner==actor&&t.Rig.Kind=="ashtray"){t.Ends="";t.Fill=0;}}
    /// <summary>A free place in its rim. -1: none.</summary>
    public int FreeNotch(Prop t){for(int i=0;i<t.Rig.Rests.Length;i++){bool used=false;foreach(var q in items.Values)used|=q.On==t&&q.Notch==i&&q.Rig.Kind!="hose";if(!used)return i;}return -1;}
    // As it lies in there: its burning end in over the ash, a little down.
    static Pose InNotch(Prop p,Prop t,int notch)
    {
        var n=t.Rig.Rests[notch];bool fat=Fat(p.Rig);float foot=TipOf(p).Z,on=MathF.Max(foot-(fat?.046f:.040f),foot*.30f),thick=fat?p.Rig.Thick:.0040f,dip=.10f;
        var (sin,cos)=MathF.SinCos(n[3]);var way=new Vector3(-cos*MathF.Cos(dip),-sin*MathF.Cos(dip),-MathF.Sin(dip));
        // (so deep in it as it's wide)
        float deep=MathF.Sqrt(MathF.Max(0,1-MathF.Min(1,(thick/t.Rig.CutR)*(thick/t.Rig.CutR))));
        var spot=new Vector3(n[0],n[1],n[2]-t.Rig.CutR*.86f+thick+t.Rig.CutR*.30f*(1-deep));
        var turn=Quaternion.Normalize(t.Grip.Turn*Ape.Posing.TwoBone.Between(Z,way));
        return AtSocket(p,new(0,0,on),t.World(spot),turn);
    }
    public bool RestIn(long actor,long id,long tray)
    {
        Reason="";
        if(!items.TryGetValue(id,out var p)||p.Owner!=actor||p.Side==null||p.Busy||p.Rig.Kind!="smoke"||!items.TryGetValue(tray,out var t)||t.Rig.Kind!="ashtray"||!t.Placed)return Reject("Nothing to rest it in");
        if(jobs.Any(q=>q.P.Owner==actor))return Reject("Finish the current gesture first");
        int notch=FreeNotch(t);if(notch<0)return Reject("There's no room in that one");
        p.On=t;p.Notch=notch;p.Busy=true;jobs.Add(new Job{P=p,T=null,R=new(actor,id,Use.RestOn,tray),Serial=++serial,Start=clock,Initial=p.Fill});return true;
    }
    /// <summary>(a pair's: there already)</summary>
    public void PutIn(long id,long tray,int notch)
    {
        if(!items.TryGetValue(id,out var p)||p.Busy||!items.TryGetValue(tray,out var t)||notch<0||notch>=(t.Rig.Kind=="ashtray"?t.Rig.Rests.Length:2))return;
        p.On=t;p.Notch=notch;if(t.Rig.Kind=="ashtray"&&p.Rig.Kind=="smoke"){p.Side=null;p.Mouth=false;}
    }
    string RunRestOn(Job j,ActorPose a,float age)
    {
        var p=j.P;const float down=.90f;
        if(p.On==null||!items.ContainsKey(p.On.Id)){p.On=null;return "tray gone";}
        var to=InNotch(p,p.On,p.Notch);float near=Smooth(age/down);
        // (from above)
        Bring(p,to with {At=to.At+Y*(.05f*(1-Smooth((age-.45f)/.45f)))},null,near);
        if(age<down+.08f)return null;
        p.Side=null;p.Grip=to;return "complete";
    }

    // ---- a can's ring; a beer's crown
    string RunTab(Job j,ActorPose a,float age)
    {
        var p=j.P;
        if(j.Quick)
        {
            // (no hand for it: that hand's own finger)
            p.Open=Ease((age-.10f)/.42f);Hear(j,0,age-.22f,"can",p.World(new(p.Rig.Tab)));
            if(age<.6f)return null;p.Uncapped=true;return "complete";
        }
        var f=FrontOf(a,p.Side);var m=TwoHands.Tab;const float come=.75f,leaves=1.55f,go=.75f;
        float near=There(age,come,leaves,go);var pin=new Vector3(p.Rig.Tab);
        Bring(p,AtSocket(p,pin,f.At(m.At),f.Turn(m.One)),f.Way(m.OneSide),near);
        p.Open=Ease((age-.92f)/.50f);
        if(age>.20f&&age<leaves+.10f)
        {
            // (a fingertip under the far end of the ring, up with it)
            float o=p.Open,lift=1.25f*Ease(o/.45f)*(1-.93f*Ease((o-.62f)/.38f)),long_=.0165f;
            var ring=pin+new Vector3(0,long_*MathF.Cos(lift),long_*MathF.Sin(lift)+.0035f);
            caps[(p.Owner,Other(p.Side.Value))]=new(p.Id,p.World(ring),Vector3.Transform(Z,f.Turn(m.Two)),f.Way(m.TwoSide),p.Size){Local=ring,How="tab"};
        }
        Hear(j,0,age-1.02f,"can",p.World(pin));Watches(p.Owner,Use.Uncap,f.At(m.At),near);
        if(age<leaves+go)return null;
        p.Uncapped=true;return "complete";
    }
    static bool Crowned(Prop p)=>p.Type.StartsWith("rp_beer_",StringComparison.Ordinal);
    string RunCrown(Job j,ActorPose a,float age)
    {
        var p=j.P;var t=j.Opening?null:j.T;var f=FrontOf(a,p.Side);
        if(j.Quick&&t==null)
        {
            // (flicked off with a thumb)
            if(age>=.20f&&p.Flung<0&&!p.Uncapped)p.Flung=0;Hear(j,0,age-.20f,"pop",p.World(new(p.Rig.Cap)));
            if(age<.6f)return null;p.Uncapped=true;return "complete";
        }
        const float come=.80f,pops=1.28f,leaves=1.60f,go=.80f;float near=There(age,come,leaves,go);
        if(t!=null)
        {
            // a lighter's end under its edge, over a finger: down with the hand, off it comes
            var m=TwoHands.Pop;float press=Ease((age-pops+.07f)/.09f)*(1-Ease((age-pops-.10f)/.22f));
            Bring(p,AtSocket(p,new Vector3(p.Rig.Cap)-Z*.0030f,f.At(m.At),f.Turn(m.One)),f.Way(m.OneSide),near);
            var up=p.Grip.Axis(Z);var under=p.World(new Vector3(p.Rig.Cap)-Z*.0056f);var lies=f.Turn(m.Two);var along=Vector3.Transform(Z,lies);
            var tilt=Rot(Unit(Vector3.Cross(up,along),X),-.42f*press);
            Bring(t,AtSocket(t,new(0,0,.0010f),under-along*(.0130f*p.Size+.03f*(1-Smooth((age-.75f)/.35f)))-up*(.0010f*p.Size),Quaternion.Normalize(tilt*lies)),f.Way(m.TwoSide),near);
            if(age>=pops&&p.Flung<0&&!p.Uncapped){p.Flung=0;p.Uncapped=true;}
            Hear(j,0,age-pops,"pop",under);Watches(p.Owner,Use.Uncap,under,near);
            return age>=leaves+go?"complete":null;
        }
        // twisted off: the palm over it, a turn, up and away with it in the hand
        var c=TwoHands.Crown;var top=new Vector3(p.Rig.Cap);
        Bring(p,AtSocket(p,top,f.At(c.At),f.Turn(c.One)),f.Way(c.OneSide),near);
        float round=75*Turn(age,1.00f,1.32f),lift=Turn(age,1.28f,1.55f);
        p.CapTurn=round*MathF.PI/180;p.CapUp=lift*.070f;p.CapHeld=!p.Uncapped||age<leaves+go;p.Open=Turn(age,1.55f,1.85f);
        Hear(j,0,age-1.24f,"pop",p.World(top));Watches(p.Owner,Use.Uncap,p.World(top),near);
        if(age>.20f&&age<1.90f)
        {
            var way=p.Grip.Axis(Z);var toward=Vector3.Transform(f.Way(c.TwoSide),Rot(way,(round-36)*MathF.PI/180*-f.S));
            caps[(p.Owner,Other(p.Side.Value))]=new(p.Id,p.World(top+Z*(.010f+p.CapUp)),-way,toward,p.Size){Local=top+Z*(.010f+p.CapUp),How="crown"};
        }
        if(age<leaves+go)return null;
        p.Uncapped=true;return "complete";
    }
}
