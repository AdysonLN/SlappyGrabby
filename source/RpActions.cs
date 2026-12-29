#nullable disable
// (from RP_Props/runtime/PropActions.cs)
using GrabbySlappy;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using static SlappyProps.PropTurns;
using static SlappyProps.SceneMath;

namespace SlappyProps;

/// <summary>Single-threaded simulation authority managing RP prop instances, actor poses, actions, effects, and face cues.</summary>
public sealed partial class PropScene
{
    sealed class Job
    {
        internal Prop P,T;
        internal Request R;
        internal long Serial;
        internal double Start;
        internal float Initial,Other,Hold;
        internal double Burning=double.NaN;                 // (lighting one: with a flame that's been struck already, since then)
        internal Flowing Flow;
        internal int Bit=-1,Was_;internal float From,Near,EndAt;internal bool Ends;   // (eating: which bite it is, since when; broken off)
        internal bool Triggered;
        internal Sharing Shares;                            // (with somebody else: RpTogether.cs)
        internal Feeding Feeds;                             // (held to somebody's lips: RpFeeding.cs)
        internal bool Opening,Quick;                        // (shut still: opened first. Quick: that hand's own thumb, the other one's busy)
        internal DragRun Drag;internal float LipsAt;        // (drawing on one: RpDrag.cs. LipsAt: how long it takes there)
        internal RpGulp Gulp;                               // (drinking: how it goes down)
        internal DrinkSips Sips;internal float LeftAt;internal bool Left;
        internal bool Held;                                 // (as long as it's held on: gone on with)
        internal double Was;
        internal int Heard;
        internal int Pick=-1;                               // (which of the ways it could be done: the one its hand has easiest)
        internal bool Missed;                               // (never got to where it was to be poured)
        internal Vector3 LastTarget,OutWay;internal Pose Out;  // (out of something: where it was in it, which way it went - by the chest)
    }
    /// <summary>A bottle, a can, a pot: what others are filled from. Nobody pours one glass into another.</summary>
    internal static bool PoursOut(PropRig rig)=>rig.Kind=="shaker"||rig.Kind=="drink"&&(rig.Cap.Length>0||rig.Can||rig.Spout.Length>0);
    /// <summary>An open glass or a cup: what a drink's made in.</summary>
    internal static bool Open(PropRig rig)=>rig.Kind=="drink"&&!PoursOut(rig);
    // What can be done with one. busy: with one that's at something too, once it's done.
    public static IEnumerable<Use> Actions(Prop p,bool busy=false)
    {
        if(p.Rig.Kind=="hookah"||p.Placed || p.Busy&&!busy)yield break;
        if(p.Pack!=null){yield return p.Pack.Rig.Kind=="pack"&&p.Pack.Owner==p.Owner?Use.TakeOne:Use.TakeFrom;yield break;}
        if(p.Side==null&&p.Worn>0){yield return Use.TakeOff;yield break;}
        switch(p.Rig.Kind)
        {
            case "drink":
                if(p.Fill>0){if(PoursOut(p.Rig))yield return Use.Pour;if(p.Rig.Spout.Length==0){yield return Use.Sip;yield return Use.Finish;}}   // (nobody drinks out of a pot)
                if(p.Rig.Cap.Length>0&&!(Crowned(p)&&p.Uncapped))yield return p.Uncapped?Use.Recap:Use.Uncap;
                if(p.Rig.Tab.Length>0&&!p.Uncapped)yield return Use.Uncap;
                if(p.Rig.Cap.Length==0&&!p.Rig.Can&&p.Rig.Spout.Length==0){if(p.Fill>0)yield return Use.Stir;yield return Use.Dress;}
                break;
            case "shaker":
                yield return Use.Shake;
                if(p.Fill>0)yield return Use.Pour;
                break;
            case "smoke":
                if(BurntOut(p)){if(p.Mouth)yield return Use.TakeOut;else{yield return Use.Toss;yield return Use.StubOut;}break;}
                if(p.Rig.Burns.Length==3&&!p.Cut){yield return Use.Snip;yield return p.Mouth?Use.TakeOut:Use.ToLips;break;}
                yield return Use.Puff;
                if(!p.Lit)yield return Use.LightUp;
                yield return p.Mouth?Use.TakeOut:Use.ToLips;
                if(!p.Mouth){if(p.Lit)yield return Use.Tap;yield return Use.StubOut;if(BurnsDown(p))yield return Use.Toss;}
                break;
            case "sweet":
                if(!p.Mouth)yield return Use.Taste;
                if(p.Lipping)yield return p.Mouth?Use.TakeOut:Use.ToLips;
                break;
            case "food":if(p.Fill>.001f){yield return Use.Bite;if(p.Rig.Bites.Length>1)yield return Use.Eat;}break;
            case "console":yield return Use.Play;break;
            case "match":if(p.Lit){yield return Use.ShakeOut;}else if(p.Fill>.9f)yield return Use.Strike;else yield return Use.StubOut;break;
            case "bag":if(p.Count>0){yield return Use.TakeFrom;yield return Use.Eat;}break;
            case "box":case "crate":case "matchbox":if(p.Count>0)yield return Use.TakeFrom;break;
            case "bong":yield return Use.Puff;break;
            case "purse":if(Slings(p.Rig))yield return Use.Sling;break;
            case "ball":yield return Use.Dribble;yield return Use.Juggle;break;
            case "pistol":break;                            // (only stood there with)
            case "book":yield return Use.Read;yield return Use.Leaf;yield return Use.LeafBack;break;
            case "bubbles":yield return Use.Blow;break;
            case "dumbbell":yield return Use.Curl;yield return Use.Press;break;
            case "fan":yield return Use.Fan;break;
            case "sparkler":if(p.Lit){yield return Use.Wave;yield return Use.Draw;}else if(p.Fill>Sparks.Whole)yield return Use.LightUp;else yield return Use.Renew;break;
            case "towel":yield return Use.Wipe;yield return Use.Sling;yield return Use.Scarf;break;
            case "hose":yield return Use.Puff;yield return Use.HangUp;break;
            case "spoon":yield return Use.Stir;break;
            case "vape":yield return Use.Puff;break;
            case "lighter":yield return Use.Flick;break;
            case "pack":yield return Use.TakeOne;break;
            case "gift":yield return Use.Reveal;break;
            case "rope":yield return Use.Tug;break;
            case "camera":yield return Use.Film;yield return Use.Photo;break;
            case "lipstick":yield return Use.Apply;break;
            default:
                switch(p.Type)
                {
                    case "rp_brush":yield return Use.Brush;break;
                    case "rp_mirror":yield return Use.CheckMirror;break;
                    case "rp_mic":case "rp_pressmic":yield return Use.Talk;yield return Use.Interview;break;
                }
                break;
        }
        if(!p.Mouth&&Throwable?.Invoke(p)==true)yield return Use.Throw;
    }
    // Enumerate on demand for the picker. Start repeats permission and exact reach checks.
    public IEnumerable<Prop> PourTargets(long actor,long source)
    {
        if(!items.TryGetValue(source,out var p)||p.Owner!=actor||!Actions(p).Contains(Use.Pour))yield break;
        var a=actors[actor];
        foreach(var t in items.Values)
        {
            if(t==p||t.Busy||t.Side!=null&&t.Owner!=actor||t.Lies!=null&&t.Placed||t.Rig.Kind!="drink"||t.Rig.Cap.Length>0||t.Rig.Can||t.Fill>=1||
               !Allowed(actor,t.Owner,t.Id,Access.PourInto))continue;
            if(t.Placed?Vector3.Distance(t.Grip.At,a.Shoulder(p.Side.Value))<2.2f:Reach(a,p.Side.Value,t.Side==null||t.Owner==actor?a.Shoulder(p.Side.Value):PourHand(p,t,a,p.Side.Value)))yield return t;   // (what stands there: gone up to)
        }
    }
    const float SureReach=4;
    public bool Start(Request r)
    {
        // (with somebody else: RpTogether.cs)
        if(r.Action==Use.HandOver)return HoldOut(r.Actor,r.Item,r.Interviewee,r.Sure);
        if(r.Action==Use.LightFor)return LightFor(r.Actor,r.Item,r.Target,r.Interviewee,r.Sure);
        if(r.Action==Use.Catch)return CatchFire(r.Actor,r.Item,r.Sure);
        if(r.Action==Use.Feed)return Feed(r.Actor,r.Item,r.Interviewee,r.Hold,r.Sure);
        if(!r.Sure&&r.Action is Use.Sip or Use.Finish or Use.Puff or Use.Bite or Use.Eat or Use.LightUp or Use.ToLips or Use.TakeOne&&FedWith(r.Actor)!=null)return Reject("Have this first");
        Reason="";
        // (a pair's: they got there. But not from the other end of the room)
        if(r.Sure&&r.Target!=0&&items.TryGetValue(r.Target,out var far)&&far.Side==null&&actors.TryGetValue(r.Actor,out var whose)&&Vector3.Distance(far.Grip.At,whose.Shoulder(Hand.Right))>SureReach)return Reject("Too far away");
        if(!items.TryGetValue(r.Item,out var p)||p.Owner!=r.Actor||!Actions(p).Contains(r.Action)&&!(r.Sure&&r.Action==Use.Present&&p.Side!=null)&&!(r.Action==Use.Kindle&&p.Side!=null&&!p.Busy&&p.Rig.Kind is "lighter" or "match" or "sparkler")&&!(r.Action==Use.Dress&&p.Placed&&!p.Busy&&Open(p.Rig))||
            !float.IsFinite(r.Ml)||r.Ml<0)return Reject("Unavailable action");
        // (Present, held out for show: only older versions still do it. Given is given: HandOver)
        // (a lighter open and burning: one's lit with that very flame)
        var open=r.Action==Use.LightUp?BurningJob(r.Target):null;
        LeafDone(p);
        if(jobs.Any(j=>j.P.Owner==r.Actor&&j!=open))return Reject("Finish the current gesture first");
        Prop t=null;
        if(r.Action==Use.Pour)
        {
            if(!items.TryGetValue(r.Target,out t)||t==p||t.Busy||t.Rig.Kind!="drink"||t.Fill>=1||
               t.Rig.Cap.Length>0||t.Rig.Can)return Reject("Choose another open glass with space");
            if(!Allowed(r.Actor,t.Owner,t.Id,Access.PourInto))return Reject(t.Side!=null?"They pour their own":"Guest pour not permitted");
            // (somebody that much smaller doesn't get up over it)
            if(t.Side!=null&&t.Owner!=r.Actor&&!r.Sure&&ArmOf(actors[r.Actor])<.72f*ArmOf(actors[t.Owner]))return Reject("Too high up. Have it put down first.");
            if(!t.Placed){if(t.Owner!=r.Actor)t.Guest=r.Actor;Rest(t);}
        }
        else if(r.Action==Use.Apply && r.Target!=0)
        {
            if(!items.TryGetValue(r.Target,out t)||t.Owner!=r.Actor||t.Busy||t.Type!="rp_mirror"||t.Placed)
                return Reject("Hold the mirror in the other hand");
        }
        else if(r.Action==Use.LightUp)
        {
            if(!items.TryGetValue(r.Target,out t)||t.Owner!=r.Actor||t.Busy&&open==null||!(t.Rig.Kind=="lighter"||t.Rig.Kind=="match"&&t.Lit&&t.Fill>.18f||p.Rig.Kind=="sparkler"&&t.Rig.Kind=="sparkler"&&t.Lit)||t.Side==null)return Reject("Hold a lighter in the other hand");
        }
        else if(r.Action==Use.TakeOne)
        {
            if(p.Pack==null||!items.TryGetValue(r.Target,out t)||t!=p.Pack||t.Busy||t.Side==null)return Reject("Hold a pack in the other hand");
        }
        else if(r.Action==Use.TakeFrom)
        {
            if(p.Pack==null||!items.TryGetValue(r.Target,out t)||t!=p.Pack||t.Side!=null&&(t.Busy||t.Owner!=r.Actor)&&OutFor(t.Id)?.To!=r.Actor)return Reject("Nothing to take it out of");
            if(!r.Sure&&!Near(actors[r.Actor],p.Side.Value,InSlot(p,t,t.Grip).At)&&t.Side==null)return Reject("Too far away");
        }
        else if(r.Action==Use.Snip)
        {
            if(!items.TryGetValue(r.Target,out t)||t.Owner!=r.Actor||t.Busy||t.Rig.Kind!="cutter"||t.Side==null)return Reject("Hold a cutter in the other hand");
        }
        else if(r.Action==Use.Strike)
        {
            if(!items.TryGetValue(r.Target,out t)||t.Owner!=r.Actor||t.Busy||t.Rig.Kind!="matchbox"||t.Side==null)return Reject("Hold a matchbox in the other hand");
        }
        else if(r.Action is Use.Tap or Use.StubOut)
        {
            if(r.Target!=0&&(!items.TryGetValue(r.Target,out t)||t.Rig.Kind!="ashtray"||!r.Sure&&!Near(actors[r.Actor],p.Side.Value,t.Grip.At)))return Reject("Too far away");
            if(r.Action==Use.StubOut&&t==null)return Reject("No ashtray in reach");
        }
        else if(r.Action==Use.Puff&&p.Rig.Kind=="bong")
        {
            if(!items.TryGetValue(r.Target,out t)||t.Owner!=r.Actor||t.Busy&&open==null||t.Side==null||!(t.Rig.Kind=="lighter"||t.Rig.Kind=="match"&&t.Lit)||p.Rig.Quartz!=0&&!Jets(t))return Reject(p.Rig.Quartz!=0?"Hold a blowtorch in the other hand":"Hold a lighter in the other hand");
        }
        else if(r.Action==Use.Kindle)
        {
            if(!items.TryGetValue(r.Target,out t)||!Sparks.Fused(t)||t.Lit&&!r.Sure&&!Spent(t)||!r.Sure&&!Near(actors[r.Actor],p.Side.Value,t.World(new(t.Rig.Coals)))&&(t.Rig.Kind!="firework"||Vector3.Distance(t.World(new(t.Rig.Coals)),actors[r.Actor].Shoulder(p.Side.Value))>FuseReach*actors[r.Actor].Reach))return Reject(t?.Rig.Kind=="firework"?"Too far away. Step closer.":"No hookah in reach");
            // (somebody else's: if they let you)
            if(t.Rig.Kind=="firework"&&t.Owner!=r.Actor&&!Allowed(r.Actor,t.Owner,t.Id,Access.Light))return Reject("They light their own");
        }
        else if(r.Action==Use.HangUp)
        {
            if(p.On==null||!r.Sure&&!Near(actors[r.Actor],p.Side.Value,p.On.World(new(p.On.Rig.Hooks[p.Notch][0],p.On.Rig.Hooks[p.Notch][1],p.On.Rig.Hooks[p.Notch][2]))))return Reject("Too far away");
        }
        else if(r.Action==Use.Uncap&&r.Target!=0)
        {
            if(!Crowned(p)||!items.TryGetValue(r.Target,out t)||t.Owner!=r.Actor||t.Busy||t.Rig.Kind!="lighter"||t.Side==null)return Reject("Hold a lighter in the other hand");
        }
        else if(r.Action==Use.Stir)
        {
            if(p.Rig.Kind=="spoon")
            {
                if(!items.TryGetValue(r.Target,out t)||t.Busy||t.Rig.Kind!="drink"||t.Rig.Cap.Length>0||t.Rig.Can||t.Fill<=0||t.Side!=null&&t.Owner!=r.Actor)return Reject("Nothing to stir");
                if(!r.Sure&&t.Side==null&&!Near(actors[r.Actor],p.Side.Value,t.Grip.At))return Reject("Too far away");
            }
            else if(!p.ByStraw||Held(r.Actor,Other(p.Side.Value))!=null)return Reject("Nothing to stir it with");
        }
        else if(r.Action==Use.Dress)
        {
            if(Held(r.Actor,p.Side is {} its?Other(its):r.Into)!=null)return Reject("Your other hand is full");
            if(!r.Sure&&p.Placed&&!Near(actors[r.Actor],r.Into,p.World(new(p.Rig.Rim))))return Reject("Too far away. Step closer.");
        }
        else if(r.Target!=0)return Reject("Unexpected target");
        if(r.Action==Use.Blow&&!r.Sure&&(Held(r.Actor,Other(p.Side.Value))!=null||HandTaken?.Invoke(r.Actor,Other(p.Side.Value))==true))return Reject("You need your other hand for the wand");
        if(r.Action==Use.ToLips&&InMouth(r.Actor)!=null)return Reject("There's one in your lips already");
        if(r.Action is Use.Sling or Use.Scarf&&Wearing(r.Actor)!=null)return Reject("You\'ve got one on already");
        // (one in each hand: both, in turn)
        if(r.Action is Use.Curl or Use.Press&&Held(r.Actor,Other(p.Side.Value)) is {Busy:false,Rig.Kind:"dumbbell"} also)t=also;
        if(r.Action is Use.TakeOut or Use.TakeOff)
        {
            if(!Enum.IsDefined(r.Into)||Held(r.Actor,r.Into)!=null)return Reject("That hand is full");
            p.Side=r.Into;p.Held=null;
        }
        if(r.Action==Use.Interview && (r.Interviewee==r.Actor || !actors.ContainsKey(r.Interviewee)||
            !Allowed(r.Actor,r.Interviewee,p.Id,Access.Interview)))return Reject("Interview unavailable");
        float hold=r.Action switch {
            Use.Wave or Use.Curl or Use.Press or Use.Fan or Use.Read or Use.Blow or Use.Dribble or Use.Juggle=>float.PositiveInfinity,Use.Bite or Use.Eat or Use.Play or Use.TakeFrom or Use.Pour or Use.Uncap or Use.Recap or Use.Sip or Use.Finish or Use.Film or Use.Talk or Use.Interview or Use.Flick or Use.TakeOne=>float.PositiveInfinity,
            Use.Photo=>.48f,Use.Apply=>1.85f,Use.Shake=>3.0f,Use.Brush=>2.2f,_=>1.55f};
        var job=new Job{P=p,T=t,R=r,Serial=++serial,Start=clock,Initial=p.Fill,Other=t?.Fill??0,
            Hold=hold,LastTarget=t?.Grip.At??default,Flow=r.Action==Use.Pour?new():null};
        if(r.Action is Use.Sip or Use.Finish){job.Gulp=new(r.Action==Use.Sip?RpGulp.Pace.Sip:r.Fast?RpGulp.Pace.Chug:RpGulp.Pace.Gulps,Strongly(p));job.Held=r.Action==Use.Finish;p.Near=p.Tipped=0;}
        if(r.Action==Use.Puff)Draws(job);
        if(r.Action==Use.Pour)
        {
            // (what they hold themselves comes up to it; what stands there, they've gone up to and bent down for: only what's out of the question)
            var a=actors[r.Actor];
            var over=t.Side!=null&&t.Owner!=r.Actor&&PourReachOut(p.Id,t.Id) is {} held?held:PourHand(p,t,a,p.Side.Value);
            if(!r.Sure&&(t.Placed||t.Owner!=r.Actor)&&Vector3.Distance(over,a.Shoulder(p.Side.Value))>a.Reach*(t.Placed?1.75f:1.24f))return Reject("Too far away. Step closer.");
            job.Held=r.Hold;if(r.Ml>0){job.Held=false;job.Flow.Want=r.Ml;}
        }
        // (a can, a beer, a bottle with its cap on: off with that first)
        job.Quick=r.Action is Use.Uncap or Use.Recap?r.Fast:p.Side is {} with&&(Held(r.Actor,Other(with))!=null||HandTaken?.Invoke(r.Actor,Other(with))==true);
        job.Opening=p.Side!=null&&(r.Action is Use.Sip or Use.Finish?Shut(p):r.Action==Use.Pour&&Shut(p)&&(p.Rig.Tab.Length>0||Crowned(p)));
        p.Busy=true;if(t!=null&&(t.Side!=null||t.Rig.Kind=="drink"))t.Busy=true;
        if(r.Action==Use.Puff&&p.Rig.Kind=="smoke")Light(p,true);
        if(r.Action==Use.LightUp)job.Other=p.Side==null?1:0;
        if(r.Action is Use.Stir or Use.Taste)job.Was=clock;
        if(open!=null)
        {
            jobs.Remove(open);
            job.Burning=open.Start;job.Heard=open.Heard&1;   // (heard being struck already)
            Ended?.Invoke(open.R,"complete");
        }
        // (out of what somebody holds out: after that's been held out, each frame)
        if(r.Action==Use.TakeFrom&&t.Side!=null&&t.Owner!=r.Actor)jobs.Insert(0,job);else jobs.Add(job);return true;
    }
    /// <summary>How strong it is to whoever drinks it: water under 0 (RpGulp.Of).</summary>
    internal static float Strongly(Prop p)=>p.Strength<.005f&&(p.Type=="rp_water"||p.Of=="water")?-1:p.Strength;
    /// <summary>Its cap or its ring is as it was made.</summary>
    internal static bool Shut(Prop p)=>p.Rig.Kind=="drink"&&!p.Uncapped&&(p.Rig.Cap.Length>0||p.Rig.Tab.Length>0);
    /// <summary>Whether someone's hand is at something the scene knows nothing of: on somebody, on a phone.</summary>
    internal Func<long,Hand,bool> HandTaken;
    // What an item's doing now, and since when (this scene's seconds).
    public (Use Action,double Since,long Target)? Doing(long item)
    {
        foreach(var j in jobs)if(j.P.Id==item)return (j.R.Action,j.Start,j.R.Target);
        return null;
    }
    // A lighter open and burning, not about to be shut.
    Job BurningJob(long lighter)
    {
        foreach(var j in jobs)if(j.P.Id==lighter&&j.R.Action==Use.Flick&&float.IsPositiveInfinity(j.Hold))return j;
        return null;
    }
    public bool Burning(long lighter)=>BurningJob(lighter)!=null;
    // Let go of: the mouthful it's at is finished, no other begun. How it's being drunk: 0 not held on to, 1 gulped, 2 fast.
    public void Release(long item){foreach(var j in jobs)if(j.P.Id==item){j.Held=false;j.Drag?.LetGo(AtLipsFor(j),GoesOn(j));if(GymGoesOn(j.R.Action)&&float.IsPositiveInfinity(j.Hold))j.Hold=(float)(clock-j.Start);}}
    // (put on what stands there: with which hand)
    public (int Pace,bool Held) Going(long item){foreach(var j in jobs)if(j.P.Id==item&&j.Feeds!=null)return (1,j.Held);if(Drawing(item) is {} drag)return (1,drag.Drag.Held);foreach(var j in jobs)if(j.P.Id==item&&GymGoesOn(j.R.Action))return (1,float.IsPositiveInfinity(j.Hold));foreach(var j in jobs)if(j.P.Id==item&&j.R.Action==Use.TakeFrom&&j.R.Fast)return (2,true);foreach(var j in jobs)if(j.P.Id==item&&j.R.Action==Use.Dress&&j.P.Placed)return (j.R.Into==Hand.Left?2:1,true);foreach(var j in jobs)if(j.P.Id==item&&j.R.Action is (Use.Finish or Use.Pour or Use.Uncap or Use.Recap))return (j.R.Fast?2:1,j.Held);return default;}
    /// <summary>How much is to be poured out of it, if that's settled (0: for as long as it's held).</summary>
    /// <summary>How much has run out of it so far, this pour; and how much there's to be, held or not.</summary>
    internal float PouredMl(long item){foreach(var j in jobs)if(j.P.Id==item&&j.Flow!=null)return j.Flow.Sent;return 0;}
    internal void PourUpto(long item,float ml){foreach(var j in jobs)if(j.P.Id==item&&j.Flow is {Ends:false} f)f.Want=MathF.Max(f.Sent,ml);}
    public float PourMl(long item){foreach(var j in jobs)if(j.P.Id==item&&j.Flow!=null)return j.R.Ml;return 0;}
    // What's gone down (ml), a drag that's been breathed in: as it happens.
    public event Action<Prop,float> Drank;
    public event Action<Prop> Dragged;
    // Each throat with something going down it.
    readonly Dictionary<long,RpGulp.Throat> throats=new();
    internal IReadOnlyDictionary<long,RpGulp.Throat> Throats=>throats;
    // Over, whatever it's at.
    public void Break(long item){foreach(var j in jobs.Where(j=>j.P.Id==item||j.T?.Id==item).ToArray())End(j,"stopped");}
    // ---- what's to be heard: each once, as its moment comes
    public readonly record struct Heard(long Actor,string What,Vector3 At,string Of="");     // (Of: which kind of prop it is)
    readonly List<Heard> heard=new();
    public IReadOnlyList<Heard> Sounds=>heard;
    readonly List<Heard> soon=new();                            // (done between two of them: heard with the next)
    /// <summary>Ice put into it, once it's there to be seen.</summary>
    void Iced(Prop p,bool on){if(on&&!p.IceOn&&p.Show>.9f&&(GlassTops.Can(p.Rig)&Top.Ice)!=0)soon.Add(new(p.Owner,"ice",p.Grip.At,p.Type));}
    void Hear(Job j,int which,float since,string what,Vector3 at)
    {
        if(since<0||(j.Heard&1<<which)!=0)return;
        j.Heard|=1<<which;
        if(since<.3f)heard.Add(new(j.P.Owner,what,at,j.P.Type));     // (long past: a pair's, come in late)
    }
    public bool Stop(long actor,long item)
    {
        var job=jobs.FirstOrDefault(j=>(j.P.Id==item||j.T?.Id==item)&&(j.P.Owner==actor||j.T?.Owner==actor));
        if(job==null)return false;
        // (a lighter's shut first)
        if(job.Opening){End(job,"stopped");return true;}
        if(StopShared(job))return true;
        // (at the lips: no more of it, and what there is is breathed out)
        if(job.Drag!=null&&AtLipsFor(job)>0){job.Drag.CutShort(AtLipsFor(job),GoesOn(job));job.Held=false;return true;}
        if(job.Gulp!=null&&clock-job.Start>There(job.P)){job.Held=false;return true;}
        if(job.Flow!=null&&clock-job.Start>PourThere){job.Held=false;if(job.Flow.Sent>0)job.Flow.Want=MathF.Min(job.Flow.Want,job.Flow.Sent);return true;}
        // (a mouthful finished, a game put away)
        if(job.R.Action is Use.Leaf or Use.LeafBack)return true;   // (in the hand already: over with it)
        if(job.R.Action is Use.Wave or Use.Dribble or Use.Juggle or Use.Read or Use.Blow or Use.Curl or Use.Press or Use.Fan or Use.Flick or Use.Bite or Use.Eat or Use.Play){if(float.IsPositiveInfinity(job.Hold))job.Hold=(float)(clock-job.Start);return true;}
        // (one out of a pack: let go of before it's out, the pack taken away with it; after that it's soon done)
        if(job.R.Action==Use.TakeOne){float at=(float)(clock-job.Start);if(at<TakenAt&&float.IsPositiveInfinity(job.Hold))job.Hold=at;return true;}
        // (nothing's let go of half way out: back in it goes; a glass isn't left with a hand in it)
        if(job.R.Action==Use.TakeFrom){float at=(float)(clock-job.Start)*(job.R.Fast?TakeFast:1);if(at<HadAt+LidTime(job.T)&&float.IsPositiveInfinity(job.Hold))job.Hold=at;return true;}
        End(job,"stopped");return true;
    }
    void End(Job j,string reason)
    {
        if(!jobs.Remove(j))return;
        if(j.R.Action==Use.Pour)
        {
            // Credit liquid still travelling to the source on interruptions.
            j.P.Fill=Math.Clamp(j.Initial-(j.T.Fill-j.Other)*j.T.Capacity*j.Flow.Drains/j.P.Capacity,0,1);
        }
        // (broken off on the way: in a hand, it's that one's)
        if(j.P.Side!=null)j.P.Mouth=false;if(j.P.Side!=null)j.P.Worn=0;
        if(reason!="put back")j.P.Pack=null;
        if(j.R.Action==Use.RestOn&&reason!="complete")j.P.On=null;
        // (broken off with the arm somewhere: back from there, not there at once)
        if(reason!="complete"){if(Gym(j.P))GymPosed(j.P);if(j.T!=null&&Gym(j.T))GymPosed(j.T);}
        Broken(j.P);j.P.Busy=false;Rest(j.P);
        if(j.T!=null){Broken(j.T);j.T.Busy=jobs.Any(q=>q.P==j.T);j.T.Stirred=0;if(j.R.Action==Use.LightFor&&j.T.Side!=null)j.T.Mouth=false;Rest(j.T);}
        if(reason!="complete")tails.RemoveAll(t=>t.Effect.Key.Serial==j.Serial);
        Ended?.Invoke(j.R,reason);
    }
    const float Approach=.80f, Return=.80f;
    // To the lips and back, its arm on one path (people take longer still).
    const float SmokeThere=.85f, SmokeBack=1.1f, DrinkThere=.95f, DrinkBack=1.2f;
    public static float There(Prop p)=>p.Rig.Kind=="drink"?DrinkThere:SmokeThere;
    public static float Back(Prop p)=>p.Rig.Kind=="drink"?DrinkBack:SmokeBack;
    static Pose AtSocket(Prop p,Vector3 socket,Vector3 target,Quaternion q)
        =>new(target-Vector3.Transform((socket-p.Rig.Anchor)*p.Size,q),q);
    bool Move(Prop p,Pose goal,float amount,bool check)
    {
        var a=actors[p.Owner];
        if(!Reach(a,p.Side.Value,goal.At))return false;
        p.Grip=Pose.Blend(p.Grip,goal,amount);
        return !check||Contact(p,goal);
    }
    void CueOnce(Job j,Cue cue,string channel,double start,float lifetime)
    {
        if(j.Triggered)return;
        j.Triggered=true;
        if(clock<start+lifetime)tails.Add((new Effect(new(j.P.Id,j.Serial,0,channel),cue,0),start,start+lifetime));
    }
    // Up to the lips, over till the drink's at them, mouthful by mouthful, down again. How far over it is says how much is left
    // (RpTip.cs) and it's done when it's drunk or let go of: no clock says so.
    string Drinks(Job j,float age,Vector3 forward)
    {
        var p=j.P;float dt=j.Was>0?(float)(clock-j.Was):0,head=0;j.Was=clock;
        if(!j.Left)
        {
            j.Sips??=new DrinkSips(p.Rig,p.Capacity,p.ByStraw?GlassTops.StrawTilt(p.Rig):0);
            // (nobody carrying it - out of sight - and it's drunk all the same)
            float near=age>DrinkThere+1.2f?1:p.Near,had=p.Fill;
            p.Fill=j.Sips.Step(dt,near,p.Tipped,p.Fill,j.Held,j.Gulp.Ways);
            if(p.Ml<.5f)p.Fill=0;
            if(had>p.Fill)Drank?.Invoke(p,(had-p.Fill)*p.Capacity);
            p.AtLips=true;p.Lipped=true;p.Away=1;p.Open=p.Uncapped?1:Ease(age/(p.Rig.Tab.Length>0?.5f:.40f));
            if(!p.Uncapped&&(p.Rig.Tab.Length>0||Crowned(p)))Hear(j,6,age-.25f,p.Rig.Tab.Length>0?"can":"pop",p.Grip.At);
            if(!p.Uncapped&&age>.5f&&(p.Rig.Tab.Length>0||Crowned(p))){p.Uncapped=true;if(Crowned(p))p.Open=1;}p.Tilt=j.Sips.Tilt;
            // (a head that's down already comes up as much further)
            head=Ape.Posing.HeadSolver.PitchNeeded(j.Sips.Head,forward,p.Leant,42*MathF.PI/180);
            if(j.Sips.Done){j.Left=true;j.LeftAt=age;}
        }
        else{p.AtLips=false;p.Away=1-Ease((age-j.LeftAt)/DrinkBack);p.Open=p.Uncapped?1:1-Ease((age-j.LeftAt-.35f)/.22f);}
        j.Gulp.Went(dt,j.Left?0:j.Sips.Swallow,j.Sips.Ending);throats[p.Owner]=j.Gulp.Now;
        float gone=age-j.LeftAt,reach=Ease((p.Near-.6f)/.4f)*(j.Left?1-Ease(gone/.3f):1),after=j.Left?Ease((gone-.12f)/.22f)*(1-Ease((gone-.40f)/.22f)):0;
        float swallow=Math.Clamp(j.Gulp.Now.Rise,0,1);
        // The eyes half shut while it goes down, wholly for the last of a glass.
        // (round a straw: the lips forward and nearly shut, the eyes hardly)
        bool straw=p.ByStraw;
        faces.Add(new(p.Owner,j.R.Action,(straw?.04f:.20f)*reach+(straw?0:.05f)*swallow,(straw?.85f:.52f)*reach,swallow,(straw?.22f*reach:.10f*swallow),0,(straw?.22f:j.R.Action==Use.Finish?.72f:.42f)*reach,.55f*after,Math.Max(reach,after),head*reach/HeadBack));
        return j.Left&&gone>DrinkBack&&j.Gulp.Over?"complete":null;
    }
    const float HeadBack=23*MathF.PI/180;                      // (RpHead's all the way back: its neck and head together)
    string Run(Job j)
    {
        var p=j.P;var t=j.T;var a=actors[j.R.Actor];
        if(j.Opening)
        {
            p.Away=0;p.Lipped=false;float since=(float)(clock-j.Start);
            var opened=p.Rig.Tab.Length>0?RunTab(j,a,since):Crowned(p)?RunCrown(j,a,since):RunCap(j,a,since);
            if(opened!="complete")return opened;
            // (open: what it was opened for, from its start)
            j.Opening=false;j.Start=clock;j.Heard=0;j.Was=0;caps.Remove((p.Owner,Other(p.Side.Value)));Rest(p);p.Open=1;
        }
        bool carried=p.ByHand&&p.Side!=null&&j.R.Action is Use.Puff or Use.Sip or Use.Finish;
        float come=carried?There(p):Approach, go=carried&&p.Rig.Kind=="drink"?DrinkBack:Return;
        float age=(float)(clock-j.Start), u=age-come, late=age-(come-.68f);   // (late: the face and the rest go by when it gets there)
        float window=Smooth(age/come)*(1-Smooth((u-j.Hold)/go));
        p.Away=window;p.Lipped=carried;
        float hold=Math.Clamp(u,0,j.Hold);
        bool active=u>=0 && u<j.Hold;
        float gate=Ease(age/.25f)*(1-Ease((u-j.Hold-.35f)/.22f));
        float side=Sign(p.Side);
        var m=a.Lips;var forward=m.Axis(Z);
        var face=m.At;
        var q=m.Turn;
        switch(j.R.Action)
        {
            case Use.Uncap when p.Rig.Tab.Length>0:return RunTab(j,a,age);
            case Use.Uncap when Crowned(p):return RunCrown(j,a,age);
            case Use.Dribble:return RunDribble(j,a,age);case Use.Juggle:return RunJuggle(j,a,age);
            case Use.TakeFrom:return RunTakeFrom(j,a,j.R.Fast?age*TakeFast:age);case Use.Snip:return RunSnip(j,a,age);case Use.Strike:return RunStrike(j,a,age);case Use.ShakeOut:return RunShakeOut(j,a,age);
            case Use.Tap:return RunTap(j,a,age);case Use.StubOut:return RunStub(j,a,age);case Use.RestOn:return RunRestOn(j,a,age);case Use.Taste:return RunTaste(j,a,age);
            case Use.Bite:case Use.Eat:return RunBite(j,a,age);case Use.Play:return RunPlay(j,a,age);
            case Use.Kindle:return RunKindle(j,a,age);case Use.HangUp:return RunHangUp(j,a,age);case Use.Stir:return RunStir(j,a,age);case Use.Dress:return RunDress(j,a,age);
            case Use.Puff when p.Rig.Kind=="hose":return RunDraw(j,a,age);case Use.Puff when p.Rig.Kind=="bong":return RunHit(j,a,age);
            case Use.Uncap:case Use.Recap:return RunCap(j,a,age);
            case Use.Sip when carried:case Use.Finish when carried:return Drinks(j,age,forward);
            case Use.LightUp when p.Rig.Kind=="sparkler":return RunSparkLit(j,a,age);case Use.Wave:return RunWave(j,a,age);case Use.Draw:return RunDrawHeart(j,a,age);
            case Use.LightUp:case Use.ToLips:case Use.TakeOut:case Use.Flick:case Use.TakeOne:return RunSmoking(j,a,age);
            case Use.Read:return RunRead(j,a,age);case Use.Leaf:return RunLeaf(j,a,age,1);case Use.LeafBack:return RunLeaf(j,a,age,-1);case Use.Blow:return RunBlow(j,a,age);
            case Use.Curl:case Use.Press:return RunLift(j,a,age);case Use.Fan:return RunFan(j,a,age);case Use.Wipe:return RunWipe(j,a,age);case Use.Sling:case Use.Scarf:return RunSling(j,a,age);case Use.TakeOff:return RunTakeOff(j,a,age);
            case Use.PutDown:
            {
                bool bag=p.Rig.Kind=="purse"&&p.Rig.Lugs.Length>1;float down=p.GoesBack?.24f:bag?.95f:.80f;                // (there already)
                // (the same both ways round, like a six-pack: whichever it's nearer to)
                if(p.Rig.Kind=="crate"&&!j.Triggered){j.Triggered=true;if(Vector3.Dot(p.Grip.Axis(X),Resting(p.Rig,p.Size,p.PutAt,p.PutYaw).Axis(X))<0)p.PutYaw=MathF.IEEERemainder(p.PutYaw+MathF.PI,MathF.Tau);}
                var lies=Resting(p.Rig,p.Size,p.PutAt,p.PutYaw);
                // (a bag: let down onto it from over it, by its strap - and up over the edge on the way there)
                var to=bag?new Pose(p.PutAt+Y*((p.Rig.Anchor.Z-p.Rig.Box[2])*p.Size*.96f),Rot(Y,p.PutYaw+(p.Rig.Lies?MathF.PI:0))*Upright):lies;
                var from=a.Shoulder(p.Side.Value);
                // (on its side: no further round than a hand goes, the rest of the way once it lies there)
                if(p.Rig.Flank!=0&&(p.Rig.Kind!="book"||p.Pose!=2))
                {
                    // (a shut book: across, from a hand that has it by its spine)
                    bool book=p.Rig.Kind=="book";float most=book?.8f:.7f;var d=from-p.PutAt;var round=MathF.IEEERemainder(p.PutYaw-MathF.Atan2(d.X,d.Z)-(book?-Sign(p.Side.Value)*MathF.PI/2:0),MathF.Tau);
                    to=Resting(p.Rig,p.Size,p.PutAt,p.PutYaw+Math.Clamp(round,-most,most)-round);
                }
                else if(!bag&&p.Rig.Lies)to=LetGoAt(p,from);
                var near=to with {At=Ape.Posing.ArmPlacer.Within(from,to.At,.96f*a.Reach)};
                float on=Smooth(age/down);p.Placing=true;p.Away=on;
                // (the arm over to that joint by joint. After it as it was turned, bit by bit, its hand was folded back on the way)
                if(p.Rig.Kind is not("drink" or "gift" or "box" or "ashtray"))p.ToBe=near;   // (what stands on an open hand stays level, straight there)
                p.Grip=Pose.Blend(p.Grip,near,on);if(bag)p.Grip=p.Grip with {At=p.Grip.At+Y*(.17f*p.Size*MathF.Sin(MathF.PI*on))};
                // (as it's gripped: the hand stays where it is on it)
                if(p.AsGripped is {} roll)p.HandWay=Vector3.Transform(X,p.Grip.Turn*Rot(Z,-roll));
                Watches(p.Owner,Use.PutDown,p.PutAt+Y*(.05f*p.Size),Ease(age/.22f));
                if(age<down)return null;
                p.Side=null;p.Grip=lies;Hear(j,4,age-down,"put",lies.At);
                return "complete";
            }
            case Use.Pour:return RunPour(j,a,age);
            case Use.HandOver:return RunHandOver(j,a,age);case Use.LightFor:return RunLightFor(j,a,age);case Use.Feed:return RunFeed(j,a,age);case Use.Catch:return RunCatch(j,a,age);
            case Use.Toss:return RunToss(j,a,age);
            case Use.Sip:case Use.Finish:
            {
                var rig=p.Rig;
                float dt=j.Was>0?(float)(clock-j.Was):0;j.Was=clock;
                if(u>=0)
                {
                    var gone=j.Gulp.Step(Math.Min(dt,u),p.Ml,j.Held);
                    if(gone>0){Drank?.Invoke(p,gone);p.Fill=Math.Max(0,p.Fill-gone/p.Capacity);if(p.Ml<.5f)p.Fill=0;}
                    if(j.Gulp.Done&&float.IsPositiveInfinity(j.Hold))j.Hold=u;
                    throats[p.Owner]=j.Gulp.Now;
                }
                float level=p.Fill;
                float r=rig.Wall[^1][1];
                float tilt=rig.Cap.Length>0?1.64f+.31f*(1-level):
                    Math.Clamp(MathF.Atan2(rig.Rim[2]-rig.Surface(level).z,r)+.24f,.43f,1.56f);
                // (the glass as far over as it has to be: less past a head that's back already)
                tilt=MathF.Max(.22f,tilt-MathF.Asin(Math.Clamp(forward.Y,-.8f,.8f)));
                var turn=q*Rot(X,-MathF.PI/2-tilt);
                var lip=new Vector3(rig.Rim)+Y*r;
                if(p.ByStraw){var end=GlassTops.StrawMouth(rig,p.Tops);tilt=GlassTops.StrawTilt(rig);turn=q*Rot(X,-MathF.PI/2-tilt);lip=new(0,end.Out,rig.Grip[2]+end.Along);}
                var goal=AtSocket(p,lip,face+forward*.003f,turn);
                p.AtLips=carried&&u<j.Hold;p.Tilt=tilt;
                if(!carried&&!Move(p,goal,window,active))return "lost mouth contact";
                p.Open=p.Uncapped?1:gate;
                float swallow=u>=0?Math.Clamp(j.Gulp.Now.Rise,0,1):0;
                // Lips to the rim before it's there; the eyes half shut while it goes down, wholly for the last of a glass.
                float reach=Ease((late-.22f)/.4f)*(1-Ease((u-j.Hold)/.3f)), after=Ease((u-j.Hold-.12f)/.22f)*(1-Ease((u-j.Hold-.40f)/.22f));
                float deep=j.R.Action==Use.Finish?.72f:.42f;
                faces.Add(new(p.Owner,j.R.Action,.20f*reach+.05f*swallow,.52f*reach,swallow,.10f*swallow,0,deep*Ease(u/.3f)*reach,.55f*after,Math.Max(reach,after),(j.R.Action==Use.Finish?.55f+.45f*(1-level):.62f)*reach));
                return u>=j.Hold+go&&j.Gulp.Over?"complete":null;
            }
            case Use.Puff:return RunDrag(j,a,age);
            default:
                if(!Gesture(j,a,hold,age,window,gate,active))return "gesture unavailable";
                break;
        }
        return u>=j.Hold+go?"complete":null;
    }

    void Repeat(Prop p,Cue cue,long id,double start,int period,int length,string channel)
    {
        if(cue.Path==null)return;
        double frames=(clock-start)*30;
        int latest=(int)(frames/period);
        for(int i=latest;i>=0&&frames-i*period<length;i--)
            effects.Add(new(new(p.Id,id,i,channel),cue,(float)((frames-i*period)/30)));
    }
    // The lips round one that just hangs there.
    const float HangPucker=.35f, HangShow=.45f, FaceOver=.30f;
    // (the lips round it: at a corner their middle's as good as shut)
    static float LipsRound(Prop p)=>p.Thick*(1-.55f*MathF.Abs(p.Aside));
    // One face for each: what shows most. From one thing to the next it goes over, never by way of no face at all.
    void SettleFaces()
    {
        var now=new Dictionary<long,(long Of,FaceCue Cue)>();
        for(int i=0;i<faces.Count;i++)if(!now.TryGetValue(faces[i].Actor,out var had)||faces[i].Show>had.Cue.Show)now[faces[i].Actor]=(facesOf[i],faces[i]);
        faces.Clear();
        foreach(var who in new List<long>(faceWas.Keys))if(!now.ContainsKey(who))now[who]=(0,new(who,Use.ToLips,0,0,0,0,0,Show:0));
        foreach(var (who,(of,cue)) in now)
        {
            if(!faceWas.TryGetValue(who,out var was))was=(of,cue,cue,double.NegativeInfinity);
            else if(was.Of!=of)was=(of,was.Cue,was.Cue,clock);
            float k=Ease((float)Math.Min(1,(clock-was.Since)/FaceOver));
            var shown=k>=1?cue:Between(was.From,cue,k);
            if(of==0&&k>=1){faceWas.Remove(who);continue;}
            faceWas[who]=(of,shown,was.From,was.Since);
            faces.Add(shown);
        }
    }
    static FaceCue Between(FaceCue a,FaceCue b,float k)
    {
        float L(float x,float y)=>x+(y-x)*k;
        return b with {Mouth=L(a.Mouth,b.Mouth),Pucker=L(a.Pucker,b.Pucker),Swallow=L(a.Swallow,b.Swallow),Inhale=L(a.Inhale,b.Inhale),Exhale=L(a.Exhale,b.Exhale),Lids=L(a.Lids,b.Lids),
            Smile=L(a.Smile,b.Smile),Show=L(a.Show,b.Show),Back=L(a.Back,b.Back),Look=b.Looks>0?b.Look:a.Look,Looks=L(a.Looks,b.Looks),Round=L(a.Round,b.Round)};
    }
    // Called after tracking all actors. Time is monotonic seconds relative to the session.
    readonly List<Prop> awake=new();
    public void Tick(double seconds)
    {
        if(seconds<clock||!double.IsFinite(seconds))throw new ArgumentOutOfRangeException(nameof(seconds));
        double gone=seconds-clock;
        // (what's lain there untouched for a while needs nothing: hundreds of them)
        awake.Clear();foreach(var p in items.Values)if(!p.Still||p.Busy||p.Making||p.Fly!=null||!p.Placed||p.Lit)awake.Add(p);
        foreach(var p in awake){p.Cools((float)Math.Clamp(seconds-clock,0,5));if(p.Lipping)SettleLips(p,(float)(seconds-clock));Lives(p,(float)(seconds-clock));if(p.Flung>=0){p.Flung+=(float)Math.Clamp(seconds-clock,0,.25);if(p.Flung>1.2f)p.Flung=-1;}}
        Raise((float)Math.Clamp(seconds-clock,0,.1));
        clock=seconds;Pipes();reaches.Clear();faces.Clear();effects.Clear();assists.Clear();takings.Clear();heard.Clear();heard.AddRange(soon);soon.Clear();throats.Clear();running.Clear();caps.Clear();
        // (one just hanging there: the lips round it)
        facesOf.Clear();
        foreach(var p in awake)if(p.Pack==null&&(p.On==null||!p.Placed))Rest(p);
        foreach(var p in awake)if(p.Pack!=null||p.On!=null&&p.Placed)Rest(p);   // (as what they're in is)
        for(int i=jobs.Count-1;i>=0;i--)
        {
            var job=jobs[i];var reason=Run(job);
            while(facesOf.Count<faces.Count)facesOf.Add(job.Serial);
            if(reason!=null)End(job,reason);
        }
        foreach(var p in awake)if(p.Mouth&&p.Side==null&&!p.Busy&&actors.ContainsKey(p.Owner)){faces.Add(new(p.Owner,Use.ToLips,0,HangPucker*(1-.6f*MathF.Abs(p.Aside)),0,0,0,0,0,HangShow,Round:LipsRound(p)));facesOf.Add(-p.Id);}
        // (between one thing that goes in it and the next: their eyes on it still)
        foreach(var p in awake)if(p.Making&&!p.Kept&&!p.Busy&&actors.ContainsKey(p.Owner)&&!faces.Exists(c=>c.Actor==p.Owner)){Watches(p.Owner,Use.Pour,RimOf(p),MakingLooks);facesOf.Add(-1_000_000-p.Id);}
        // (...and down to it still: they don't straighten up in between)
        foreach(var p in awake)if(!p.Making||!p.Placed)p.Wants=null;else if(p.Wants is {} wants&&!reaches.Exists(q=>q.Actor==wants.Actor))reaches.Add(wants);
        SettleFaces();
        foreach(var p in awake)
        {
            Sample(p);
        }
        Touches((float)Math.Clamp(gone,0,.1));
        foreach(var p in awake)if(p.Fly!=null)Flies(p);
        foreach(var p in awake)p.Aside_=p.Busy&&(p.Aside_||!p.Lipped);
        for(int i=tails.Count-1;i>=0;i--)
        {
            var tail=tails[i];
            if(clock>=tail.End)tails.RemoveAt(i);
            else effects.Add(tail.Effect with {AgeSeconds=(float)(clock-tail.Start)});
        }
    }
}
