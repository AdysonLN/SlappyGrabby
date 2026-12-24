#nullable disable
// (from RP_Props/runtime/PropActions.cs)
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
        internal float Initial,Other,Dose,Hold;
        internal double Burning=double.NaN;                 // (lighting one: with a flame that's been struck already, since then)
        internal bool Triggered;
        internal int Heard;
        internal Vector3 LastTarget,OriginalTint;
    }
    public static IEnumerable<Use> Actions(Prop p)
    {
        if(p.Placed || p.Busy)yield break;
        if(p.Pack!=null){yield return Use.TakeOne;yield break;}
        switch(p.Rig.Kind)
        {
            case "drink":
                if(p.Fill>0){yield return Use.Pour;yield return Use.Sip;yield return Use.Finish;}
                break;
            case "shaker":
                yield return Use.Shake;
                if(p.Fill>0)yield return Use.Pour;
                break;
            case "smoke":
                yield return Use.Puff;
                if(!p.Lit)yield return Use.LightUp;
                yield return p.Mouth?Use.TakeOut:Use.ToLips;
                break;
            case "vape":yield return Use.Puff;break;
            case "lighter":yield return Use.Flick;break;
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
            if(t==p||t.Busy||t.Rig.Kind!="drink"||t.Rig.Cap.Length>0||t.Fill>=1||
               !Allowed(actor,t.Owner,t.Id,Access.PourInto))continue;
            var j=new Job{P=p,T=t,Initial=p.Fill,Other=t.Fill,Dose=45};
            if(Reach(a,p.Side.Value,PourAt(j,0,a).DesiredGrip))yield return t;
        }
    }
    public bool Start(Request r)
    {
        Reason="";
        if(!items.TryGetValue(r.Item,out var p)||p.Owner!=r.Actor||!Actions(p).Contains(r.Action)||
            !float.IsFinite(r.Ml)||r.Ml<0)return Reject("Unavailable action");
        // (a lighter open and burning: one's lit with that very flame)
        var open=r.Action==Use.LightUp?BurningJob(r.Target):null;
        if(jobs.Any(j=>j.P.Owner==r.Actor&&j!=open))return Reject("Finish the current gesture first");
        Prop t=null;
        if(r.Action==Use.Pour)
        {
            if(!items.TryGetValue(r.Target,out t)||t==p||t.Busy||t.Rig.Kind!="drink"||t.Fill>=1||
               t.Rig.Cap.Length>0)return Reject("Choose another open glass with space");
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
            if(!items.TryGetValue(r.Target,out t)||t.Owner!=r.Actor||t.Busy&&open==null||t.Rig.Kind!="lighter"||t.Side==null)return Reject("Hold a lighter in the other hand");
        }
        else if(r.Action==Use.TakeOne)
        {
            if(p.Pack==null||!items.TryGetValue(r.Target,out t)||t!=p.Pack||t.Busy||t.Side==null)return Reject("Hold a pack in the other hand");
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
        float dose=r.Action==Use.Finish?p.Ml:Math.Min(p.Ml,r.Ml>0?r.Ml:r.Action==Use.Pour?45:18);
        float hold=r.Action switch {
            Use.Pour=>66/30f,Use.Sip=>.84f,Use.Finish=>Math.Clamp(.72f+dose/78,1,6),
            Use.Puff=>2.05f,Use.Film or Use.Talk or Use.Interview or Use.Flick or Use.TakeOne=>float.PositiveInfinity,
            Use.Photo=>.48f,Use.Apply=>1.85f,Use.Shake=>3.0f,Use.Brush=>2.2f,_=>1.55f};
        var job=new Job{P=p,T=t,R=r,Serial=++serial,Start=clock,Initial=p.Fill,Other=t?.Fill??0,Dose=dose,
            Hold=hold,LastTarget=t?.Grip.At??default,OriginalTint=t?.Liquid??default};
        if(r.Action==Use.Pour)
        {
            var a=actors[r.Actor];
            foreach(float f in new[]{0f,55f})
                if(!Reach(a,p.Side.Value,PourAt(job,f,a).DesiredGrip))return Reject("Move the source hand closer to the glass");
        }
        p.Busy=true;if(t!=null)t.Busy=true;
        if(r.Action==Use.Puff&&p.Rig.Kind=="smoke")Light(p,true);
        if(r.Action==Use.LightUp)job.Other=p.Side==null?1:0;
        if(open!=null)
        {
            jobs.Remove(open);
            job.Burning=open.Start;job.Heard=open.Heard&1;   // (heard being struck already)
            Ended?.Invoke(open.R,"complete");
        }
        jobs.Add(job);return true;
    }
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
        if(job.R.Action==Use.Flick){if(float.IsPositiveInfinity(job.Hold))job.Hold=(float)(clock-job.Start);return true;}
        // (one out of a pack: let go of before it's out, the pack taken away with it; after that it's soon done)
        if(job.R.Action==Use.TakeOne){float at=(float)(clock-job.Start);if(at<TakenAt&&float.IsPositiveInfinity(job.Hold))job.Hold=at;return true;}
        End(job,"stopped");return true;
    }
    void End(Job j,string reason)
    {
        if(!jobs.Remove(j))return;
        if(j.R.Action==Use.Pour)
        {
            // Credit liquid still travelling to the source on interruptions.
            j.P.Fill=Math.Clamp(j.Initial-(j.T.Fill-j.Other)*j.T.Capacity/j.P.Capacity,0,1);
        }
        // (broken off on the way: in a hand, it's that one's)
        if(j.P.Side!=null)j.P.Mouth=false;
        if(reason!="put back")j.P.Pack=null;
        j.P.Busy=false;Rest(j.P);
        if(j.T!=null){j.T.Busy=false;Rest(j.T);}
        if(reason!="complete")tails.RemoveAll(t=>t.Effect.Key.Serial==j.Serial);
        Ended?.Invoke(j.R,reason);
    }
    static Quaternion PourAngle(Job j,ActorPose actor)
    {
        // Rolled inward, as a wrist pours: the neck toward the body's middle and a little back.
        var ahead=Unit(Flat(actor.Lips.Axis(Z)),Z);
        var inward=Vector3.Transform(-Sign(j.P.Side)*X,Facing(ahead));
        return Facing(Unit(inward-ahead*.3f,inward))*Rot(X,.39f);
    }
    static PourState PourAt(Job j,float frame,ActorPose a)
    {
        var p=j.P;var t=j.T;var q=PourAngle(j,a);
        var state=EffectCues.Pour(p.Rig,t.Rig,j.Initial,j.Other,j.Dose,frame,t.Grip.At,t.Grip.Turn,q,t.Size,j.R.Amber,p.Size);
        // Wide cups pour over the lowest edge, bottles use the neck centre.
        if(p.Rig.Kind=="drink" && p.Rig.Cap.Length==0)
            state=state with {DesiredGrip=state.DesiredGrip+Vector3.Transform(Y*p.Rig.Wall[^1][1]*p.Size,q)};
        return state;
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
    string Run(Job j)
    {
        var p=j.P;var t=j.T;var a=actors[j.R.Actor];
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
            case Use.LightUp:case Use.ToLips:case Use.TakeOut:case Use.Flick:case Use.TakeOne:return RunSmoking(j,a,age);
            case Use.PutDown:
            {
                const float down=.62f;
                var to=Resting(p.Rig,p.Size,p.PutAt,p.PutYaw);
                var from=a.Shoulder(p.Side.Value);var off=to.At-from;
                var near=off.Length()>.96f*a.Reach?to with {At=from+Unit(off,Z)*(.96f*a.Reach)}:to;
                p.Placing=true;p.Away=Ease(age/down);
                p.Grip=Pose.Blend(p.Grip,near,Ease(age/down));
                if(age<down)return null;
                p.Side=null;p.Grip=to;
                return "complete";
            }
            case Use.Pour:
            {
                p.Placing=true;
                if(!Allowed(p.Owner,t.Owner,t.Id,Access.PourInto))return "permission withdrawn";
                if(Vector3.Distance(t.Grip.At,j.LastTarget)>.25f*t.Size)return "target moved abruptly";
                j.LastTarget=t.Grip.At;
                if(!t.Placed && !Reach(actors[t.Owner],t.Side.Value,t.Grip.At))return "target hand unavailable";
                float frame=hold*30;
                var state=PourAt(j,frame,a);
                var goal=new Pose(state.DesiredGrip,PourAngle(j,a));
                p.Open=gate;
                bool transferring=active || (u>=j.Hold && !j.Triggered);
                if(!Move(p,goal,window,transferring) ||
                   (transferring&&!t.Placed&&!Contact(t,t.Grip)))return "lost pour alignment";
                if(u>=0)
                {
                    p.Fill=state.Bottle;t.Fill=state.Glass;
                    if(state.DeliveredMl>0)
                        t.Liquid=Vector3.Lerp(j.OriginalTint,p.Liquid,state.DeliveredMl/(j.Other*t.Capacity+state.DeliveredMl));
                    if(u>=j.Hold)j.Triggered=true;
                    if(active)effects.Add(new(new(p.Id,j.Serial,0,"pour"),state.Stream,u));
                }
                break;
            }
            case Use.Sip:case Use.Finish:
            {
                var rig=p.Rig;
                float phase=hold/j.Hold, progress=Ease((phase-.08f)/.80f);
                float level=Math.Max(0,j.Initial-j.Dose*progress/p.Capacity);
                float r=rig.Wall[^1][1];
                float tilt=rig.Cap.Length>0?1.64f+.31f*(1-level):
                    Math.Clamp(MathF.Atan2(rig.Rim[2]-rig.Surface(level).z,r)+.24f,.43f,1.56f);
                // (the glass as far over as it has to be: less past a head that's back already)
                tilt=MathF.Max(.22f,tilt-MathF.Asin(Math.Clamp(forward.Y,-.8f,.8f)));
                var turn=q*Rot(X,-MathF.PI/2-tilt);
                var lip=new Vector3(rig.Rim)+Y*r;
                var goal=AtSocket(p,lip,face+forward*.003f,turn);
                p.AtLips=carried&&u<j.Hold;p.Tilt=tilt;
                if(!carried&&!Move(p,goal,window,active || level<p.Fill))return "lost mouth contact";
                p.Open=gate;
                if(u>=0)p.Fill=level;
                float beats=Math.Max(1,MathF.Round(j.Hold/.82f));
                float swallow=MathF.Pow(MathF.Max(0,MathF.Sin(phase*beats*MathF.Tau-MathF.PI*.65f)),3);
                // Lips to the rim before it's there; the eyes half shut while it goes down, wholly for the last of a glass.
                float reach=Ease((late-.22f)/.4f)*(1-Ease((u-j.Hold)/.3f)), after=Ease((u-j.Hold-.12f)/.22f)*(1-Ease((u-j.Hold-.40f)/.22f));
                float deep=j.R.Action==Use.Finish?.72f:.42f;
                faces.Add(new(p.Owner,j.R.Action,.20f*reach+.05f*swallow,.52f*reach,swallow,.10f*swallow,0,deep*Ease(phase/.2f)*reach,.55f*after,Math.Max(reach,after),(j.R.Action==Use.Finish?.55f+.45f*Ease(phase):.62f)*reach));
                break;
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
        foreach(var p in items.Values)if(p.Rig.Kind=="smoke")SettleLips(p,(float)(seconds-clock));
        clock=seconds;faces.Clear();effects.Clear();assists.Clear();heard.Clear();
        // (one just hanging there: the lips round it)
        facesOf.Clear();
        foreach(var p in items.Values)Rest(p);
        for(int i=jobs.Count-1;i>=0;i--)
        {
            var job=jobs[i];var reason=Run(job);
            while(facesOf.Count<faces.Count)facesOf.Add(job.Serial);
            if(reason!=null)End(job,reason);
        }
        foreach(var p in items.Values)if(p.Mouth&&p.Side==null&&!p.Busy&&actors.ContainsKey(p.Owner)){faces.Add(new(p.Owner,Use.ToLips,0,HangPucker*(1-.6f*MathF.Abs(p.Aside)),0,0,0,0,0,HangShow,Round:LipsRound(p)));facesOf.Add(-p.Id);}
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
