#nullable disable
// (from RP_Props/runtime/PropActions.cs)
using GrabbySlappy;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace SlappyProps;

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
        internal bool Triggered;
        internal bool Opening,Quick;                        // (shut still: opened first. Quick: that hand's own thumb, the other one's busy)
        internal RpGulp Gulp;                               // (drinking: how it goes down)
        internal DrinkSips Sips;internal float LeftAt;internal bool Left;
        internal bool Held;                                 // (as long as it's held on: gone on with)
        internal double Was;
        internal int Heard;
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
        if(p.Pack!=null){yield return p.Pack.Rig.Kind=="pack"?Use.TakeOne:Use.TakeFrom;yield break;}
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
                if(p.Rig.Burns.Length==3&&!p.Cut){yield return Use.Snip;yield return p.Mouth?Use.TakeOut:Use.ToLips;break;}
                yield return Use.Puff;
                if(!p.Lit)yield return Use.LightUp;
                yield return p.Mouth?Use.TakeOut:Use.ToLips;
                if(!p.Mouth){if(p.Lit)yield return Use.Tap;yield return Use.StubOut;}
                break;
            case "sweet":
                if(!p.Mouth)yield return Use.Taste;
                if(p.Lipping)yield return p.Mouth?Use.TakeOut:Use.ToLips;
                if(!p.Mouth)yield return Use.Present;
                break;
            case "match":if(p.Lit){yield return Use.ShakeOut;yield return Use.Kindle;}else if(p.Fill>.9f)yield return Use.Strike;else yield return Use.StubOut;break;
            case "box":case "crate":case "matchbox":if(p.Count>0)yield return Use.TakeFrom;yield return Use.Present;break;
            case "bong":yield return Use.Puff;break;
            case "hose":yield return Use.Puff;yield return Use.HangUp;break;
            case "spoon":yield return Use.Stir;break;
            case "vape":yield return Use.Puff;break;
            case "lighter":yield return Use.Flick;yield return Use.Kindle;break;
            case "pack":yield return Use.TakeOne;break;
            case "gift":yield return Use.Reveal;yield return Use.Present;break;
            case "rope":yield return Use.Tug;break;
            case "camera":yield return Use.Film;yield return Use.Photo;break;
            case "lipstick":yield return Use.Apply;break;
            default:
                switch(p.Type)
                {
                    case "rp_brush":yield return Use.Brush;break;
                    case "rp_mirror":yield return Use.CheckMirror;break;
                    case "rp_mic":case "rp_pressmic":yield return Use.Talk;yield return Use.Interview;break;
                    case "rp_rose":case "rp_bouquet":case "rp_flowers":yield return Use.Smell;yield return Use.Present;break;
                }
                break;
        }
    }
    // Enumerate on demand for the picker. Start repeats permission and exact reach checks.
    public IEnumerable<Prop> PourTargets(long actor,long source)
    {
        if(!items.TryGetValue(source,out var p)||p.Owner!=actor||!Actions(p).Contains(Use.Pour))yield break;
        var a=actors[actor];
        foreach(var t in items.Values)
        {
            if(t==p||t.Busy||t.Rig.Kind!="drink"||t.Rig.Cap.Length>0||t.Rig.Can||t.Fill>=1||
               !Allowed(actor,t.Owner,t.Id,Access.PourInto))continue;
            if(t.Placed?Vector3.Distance(t.Grip.At,a.Shoulder(p.Side.Value))<2.2f:Reach(a,p.Side.Value,t.Side==null||t.Owner==actor?a.Shoulder(p.Side.Value):PourHand(p,t,a,p.Side.Value)))yield return t;   // (what stands there: gone up to)
        }
    }
    const float SureReach=4;
    public bool Start(Request r)
    {
        Reason="";
        // (a pair's: they got there. But not from the other end of the room)
        if(r.Sure&&r.Target!=0&&items.TryGetValue(r.Target,out var far)&&far.Side==null&&actors.TryGetValue(r.Actor,out var whose)&&Vector3.Distance(far.Grip.At,whose.Shoulder(Hand.Right))>SureReach)return Reject("Too far away");
        if(!items.TryGetValue(r.Item,out var p)||p.Owner!=r.Actor||!Actions(p).Contains(r.Action)&&!(r.Action==Use.Dress&&p.Placed&&!p.Busy&&Open(p.Rig))||
            !float.IsFinite(r.Ml)||r.Ml<0)return Reject("Unavailable action");
        // (a lighter open and burning: one's lit with that very flame)
        var open=r.Action==Use.LightUp?BurningJob(r.Target):null;
        if(jobs.Any(j=>j.P.Owner==r.Actor&&j!=open))return Reject("Finish the current gesture first");
        Prop t=null;
        if(r.Action==Use.Pour)
        {
            if(!items.TryGetValue(r.Target,out t)||t==p||t.Busy||t.Rig.Kind!="drink"||t.Fill>=1||
               t.Rig.Cap.Length>0||t.Rig.Can)return Reject("Choose another open glass with space");
            if(!Allowed(r.Actor,t.Owner,t.Id,Access.PourInto))return Reject("Guest pour not permitted");
            if(!t.Placed)Rest(t);
        }
        else if(r.Action==Use.Apply && r.Target!=0)
        {
            if(!items.TryGetValue(r.Target,out t)||t.Owner!=r.Actor||t.Busy||t.Type!="rp_mirror"||t.Placed)
                return Reject("Hold the mirror in the other hand");
        }
        else if(r.Action==Use.LightUp)
        {
            if(!items.TryGetValue(r.Target,out t)||t.Owner!=r.Actor||t.Busy&&open==null||!(t.Rig.Kind=="lighter"||t.Rig.Kind=="match"&&t.Lit&&t.Fill>.18f)||t.Side==null)return Reject("Hold a lighter in the other hand");
        }
        else if(r.Action==Use.TakeOne)
        {
            if(p.Pack==null||!items.TryGetValue(r.Target,out t)||t!=p.Pack||t.Busy||t.Side==null)return Reject("Hold a pack in the other hand");
        }
        else if(r.Action==Use.TakeFrom)
        {
            if(p.Pack==null||!items.TryGetValue(r.Target,out t)||t!=p.Pack||t.Side!=null&&(t.Busy||t.Owner!=r.Actor))return Reject("Nothing to take it out of");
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
            if(!items.TryGetValue(r.Target,out t)||t.Rig.Kind!="hookah"||t.Lit||!r.Sure&&!Near(actors[r.Actor],p.Side.Value,t.World(new(t.Rig.Coals))))return Reject("No hookah in reach");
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
        if(r.Action==Use.ToLips&&InMouth(r.Actor)!=null)return Reject("There's one in your lips already");
        if(r.Action==Use.TakeOut)
        {
            if(!Enum.IsDefined(r.Into)||Held(r.Actor,r.Into)!=null)return Reject("That hand is full");
            p.Side=r.Into;p.Held=null;
        }
        if(r.Action==Use.Interview && (r.Interviewee==r.Actor || !actors.ContainsKey(r.Interviewee)||
            !Allowed(r.Actor,r.Interviewee,p.Id,Access.Interview)))return Reject("Interview unavailable");
        float hold=r.Action switch {
            Use.Puff=>2.05f,Use.TakeFrom or Use.Pour or Use.Uncap or Use.Recap or Use.Sip or Use.Finish or Use.Film or Use.Talk or Use.Interview or Use.Flick or Use.TakeOne=>float.PositiveInfinity,
            Use.Photo=>.48f,Use.Apply=>1.85f,Use.Shake=>3.0f,Use.Brush=>2.2f,_=>1.55f};
        var job=new Job{P=p,T=t,R=r,Serial=++serial,Start=clock,Initial=p.Fill,Other=t?.Fill??0,
            Hold=hold,LastTarget=t?.Grip.At??default,Flow=r.Action==Use.Pour?new():null};
        if(r.Action is Use.Sip or Use.Finish){job.Gulp=new(r.Action==Use.Sip?RpGulp.Pace.Sip:r.Fast?RpGulp.Pace.Chug:RpGulp.Pace.Gulps,p.Strength);job.Held=r.Action==Use.Finish;p.Near=p.Tipped=0;}
        if(r.Action==Use.Pour)
        {
            // (what they hold themselves comes up to it; what stands there, they've gone up to and bent down for: only what's out of the question)
            var a=actors[r.Actor];
            if(!r.Sure&&(t.Placed||t.Owner!=r.Actor)&&Vector3.Distance(PourHand(p,t,a,p.Side.Value),a.Shoulder(p.Side.Value))>a.Reach*(t.Placed?1.75f:1.12f))return Reject("Too far away. Step closer.");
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
        jobs.Add(job);return true;
    }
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
    public void Release(long item){foreach(var j in jobs)if(j.P.Id==item)j.Held=false;}
    // (put on what stands there: with which hand)
    public (int Pace,bool Held) Going(long item){foreach(var j in jobs)if(j.P.Id==item&&j.R.Action==Use.Dress&&j.P.Placed)return (j.R.Into==Hand.Left?2:1,true);foreach(var j in jobs)if(j.P.Id==item&&j.R.Action is (Use.Finish or Use.Pour or Use.Uncap or Use.Recap))return (j.R.Fast?2:1,j.Held);return default;}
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
    public readonly record struct Heard(long Actor,string What,Vector3 At);
    readonly List<Heard> heard=new();
    public IReadOnlyList<Heard> Sounds=>heard;
    void Hear(Job j,int which,float since,string what,Vector3 at)
    {
        if(since<0||(j.Heard&1<<which)!=0)return;
        j.Heard|=1<<which;
        if(since<.3f)heard.Add(new(j.P.Owner,what,at));     // (long past: a pair's, come in late)
    }
    public bool Stop(long actor,long item)
    {
        var job=jobs.FirstOrDefault(j=>(j.P.Id==item||j.T?.Id==item)&&(j.P.Owner==actor||j.T?.Owner==actor));
        if(job==null)return false;
        // (a lighter's shut first)
        if(job.Opening){End(job,"stopped");return true;}
        if(job.Gulp!=null&&clock-job.Start>There(job.P)){job.Held=false;return true;}
        if(job.Flow!=null&&clock-job.Start>PourThere){job.Held=false;if(job.Flow.Sent>0)job.Flow.Want=MathF.Min(job.Flow.Want,job.Flow.Sent);return true;}
        if(job.R.Action==Use.Flick){if(float.IsPositiveInfinity(job.Hold))job.Hold=(float)(clock-job.Start);return true;}
        // (one out of a pack: let go of before it's out, the pack taken away with it; after that it's soon done)
        if(job.R.Action==Use.TakeOne){float at=(float)(clock-job.Start);if(at<TakenAt&&float.IsPositiveInfinity(job.Hold))job.Hold=at;return true;}
        // (nothing's let go of half way out: back in it goes; a glass isn't left with a hand in it)
        if(job.R.Action==Use.TakeFrom){float at=(float)(clock-job.Start);if(at<HadAt+(job.T?.Rig.Kind=="box"?.60f:0)&&float.IsPositiveInfinity(job.Hold))job.Hold=at;return true;}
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
        if(j.P.Side!=null)j.P.Mouth=false;
        if(reason!="put back")j.P.Pack=null;
        if(j.R.Action==Use.RestOn&&reason!="complete")j.P.On=null;
        j.P.Busy=false;Rest(j.P);
        if(j.T!=null){j.T.Busy=false;j.T.Stirred=0;Rest(j.T);}
        if(reason!="complete")tails.RemoveAll(t=>t.Effect.Key.Serial==j.Serial);
        Ended?.Invoke(j.R,reason);
    }
    const float Approach=.68f, Return=.62f;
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
            p.AtLips=true;p.Lipped=true;p.Away=1;p.Open=p.Uncapped?1:Ease(age/(p.Rig.Tab.Length>0?.5f:.25f));
            if(!p.Uncapped&&age>.5f&&(p.Rig.Tab.Length>0||Crowned(p))){p.Uncapped=true;if(Crowned(p))p.Open=1;}p.Tilt=j.Sips.Tilt;
            // (a head that's down already comes up as much further)
            head=Math.Clamp(j.Sips.Head-(MathF.Asin(Math.Clamp(forward.Y,-.9f,.9f))-p.Leant),0,42*MathF.PI/180);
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
        float age=(float)(clock-j.Start), u=age-come, late=age-(come-Approach);   // (late: the face and the rest go by when it gets there)
        float window=Ease(age/come)*(1-Ease((u-j.Hold)/go));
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
            case Use.TakeFrom:return RunTakeFrom(j,a,age);case Use.Snip:return RunSnip(j,a,age);case Use.Strike:return RunStrike(j,a,age);case Use.ShakeOut:return RunShakeOut(j,a,age);
            case Use.Tap:return RunTap(j,a,age);case Use.StubOut:return RunStub(j,a,age);case Use.RestOn:return RunRestOn(j,a,age);case Use.Taste:return RunTaste(j,a,age);
            case Use.Kindle:return RunKindle(j,a,age);case Use.HangUp:return RunHangUp(j,a,age);case Use.Stir:return RunStir(j,a,age);case Use.Dress:return RunDress(j,a,age);
            case Use.Puff when p.Rig.Kind=="hose":return RunDraw(j,a,age);case Use.Puff when p.Rig.Kind=="bong":return RunHit(j,a,age);
            case Use.Uncap:case Use.Recap:return RunCap(j,a,age);
            case Use.Sip when carried:case Use.Finish when carried:return Drinks(j,age,forward);
            case Use.LightUp:case Use.ToLips:case Use.TakeOut:case Use.Flick:case Use.TakeOne:return RunSmoking(j,a,age);
            case Use.PutDown:
            {
                float down=p.GoesBack?.24f:.62f;                // (there already)
                var to=Resting(p.Rig,p.Size,p.PutAt,p.PutYaw);
                var from=a.Shoulder(p.Side.Value);var off=to.At-from;
                var near=off.Length()>.96f*a.Reach?to with {At=from+Unit(off,Z)*(.96f*a.Reach)}:to;
                p.Placing=true;p.Away=Ease(age/down);
                p.Grip=Pose.Blend(p.Grip,near,Ease(age/down));
                // (as it's gripped: the hand stays where it is on it)
                if(p.AsGripped is {} roll)p.HandWay=Vector3.Transform(X,p.Grip.Turn*Rot(Z,-roll));
                Watches(p.Owner,Use.PutDown,p.PutAt+Y*(.05f*p.Size),Ease(age/.22f));
                if(age<down)return null;
                p.Side=null;p.Grip=to;
                return "complete";
            }
            case Use.Pour:return RunPour(j,a,age);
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
            case Use.Puff:
            {
                bool vape=p.Rig.Kind=="vape";
                var goal=vape?AtSocket(p,new Vector3(p.Rig.Mouth),face+forward*.003f,q*Rot(Y,side*-.11f)*Rot(X,-2.39f)):DragPose(p,m,forward);
                float touch=Ease(age/Approach)*(1-Ease((u-.83f)/.46f));
                p.AtLips=carried&&u<.83f;
                if(p.Mouth)touch=1;
                else if(!carried&&!Move(p,goal,touch,u>=0&&u<.83f))return "lost mouth contact";
                p.Action=Ease((u+.05f)/.15f)*(1-Ease((u-.68f)/.16f));
                float breath=Ease((u-1.23f)/.16f)*(1-Ease((u-2.10f)/.42f));
                Hear(j,0,u-1.16f,"breath",m.At);
                if(u>.68f&&(j.Heard&32)==0){j.Heard|=32;Dragged?.Invoke(p);}
                float lips=Ease((late-.25f)/.35f)*(1-Ease((u-.83f)/.3f)), kept=Ease((u-.8f)/.2f)*(1-Ease((u-1.18f)/.12f));
                float pucker=.42f*lips+.62f*breath+.10f*kept, show=Math.Max(Math.Max(lips,breath),Ease((late-.25f)/.35f)*(1-Ease((u-2.10f)/.42f)));   // (one face all through: from holding it to letting it out too)
                // (hanging in the lips: they stay round it all along, a breath out goes past it)
                bool hangs=p.Mouth&&p.Side==null;
                if(hangs){pucker=Math.Max(pucker,HangPucker*(1-.6f*MathF.Abs(p.Aside)));show=Math.Max(show,HangShow);}
                faces.Add(new(p.Owner,Use.Puff,.03f*lips+.30f*breath,pucker,0,p.Action,breath,.30f*p.Action+.42f*kept+.25f*breath,0,show,.42f*breath,Round:hangs?LipsRound(p):(p.Mouth?p.Thick:Parted(p,come-age,u-.83f))*(1-breath)));
                break;
            }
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
    public void Tick(double seconds)
    {
        if(seconds<clock||!double.IsFinite(seconds))throw new ArgumentOutOfRangeException(nameof(seconds));
        foreach(var p in items.Values){p.Cools((float)Math.Clamp(seconds-clock,0,5));if(p.Lipping)SettleLips(p,(float)(seconds-clock));Lives(p,(float)(seconds-clock));if(p.Flung>=0){p.Flung+=(float)Math.Clamp(seconds-clock,0,.25);if(p.Flung>1.2f)p.Flung=-1;}}
        Raise((float)Math.Clamp(seconds-clock,0,.1));
        clock=seconds;Pipes();reaches.Clear();faces.Clear();effects.Clear();assists.Clear();heard.Clear();throats.Clear();running.Clear();caps.Clear();
        // (one just hanging there: the lips round it)
        facesOf.Clear();
        foreach(var p in items.Values)if(p.Pack==null&&(p.On==null||!p.Placed))Rest(p);
        foreach(var p in items.Values)if(p.Pack!=null||p.On!=null&&p.Placed)Rest(p);   // (as what they're in is)
        for(int i=jobs.Count-1;i>=0;i--)
        {
            var job=jobs[i];var reason=Run(job);
            while(facesOf.Count<faces.Count)facesOf.Add(job.Serial);
            if(reason!=null)End(job,reason);
        }
        foreach(var p in items.Values)if(p.Mouth&&p.Side==null&&!p.Busy&&actors.ContainsKey(p.Owner)){faces.Add(new(p.Owner,Use.ToLips,0,HangPucker*(1-.6f*MathF.Abs(p.Aside)),0,0,0,0,0,HangShow,Round:LipsRound(p)));facesOf.Add(-p.Id);}
        // (between one thing that goes in it and the next: their eyes on it still)
        foreach(var p in items.Values)if(p.Making&&!p.Kept&&!p.Busy&&actors.ContainsKey(p.Owner)&&!faces.Exists(c=>c.Actor==p.Owner)){Watches(p.Owner,Use.Pour,RimOf(p),MakingLooks);facesOf.Add(-1_000_000-p.Id);}
        // (...and down to it still: they don't straighten up in between)
        foreach(var p in items.Values)if(!p.Making||!p.Placed)p.Wants=null;else if(p.Wants is {} wants&&!reaches.Exists(q=>q.Actor==wants.Actor))reaches.Add(wants);
        SettleFaces();
        foreach(var p in items.Values)
        {
            Sample(p);
        }
        for(int i=tails.Count-1;i>=0;i--)
        {
            var tail=tails[i];
            if(clock>=tail.End)tails.RemoveAt(i);
            else effects.Add(tail.Effect with {AgeSeconds=(float)(clock-tail.Start)});
        }
    }
}
