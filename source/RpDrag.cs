#nullable disable
using GrabbySlappy;
using System;
using System.Collections.Generic;
using System.Numerics;
using static SlappyProps.SceneMath;

namespace SlappyProps;

// One drag, and no two alike: a quick one, the usual, a long one; two or three short ones without it leaving the lips. Drawn on harder at
// first than at the end, kept a moment, breathed out for as long as what was drawn takes. Held on to: for as long as you hold - till there's
// no breath left for it.
// (What people do: a cigarette 1.4 to 2 seconds at a time, a pod or a pen 3.5, a hookah 2.6 to 3.5. Each a good third longer or shorter than
// the last one.)

/// <summary>What's said of one, to do it and to tell pairs of it: how long it's drawn on in all (seconds; 0: not settled - held on to, or up
/// to here), how many times over, and what all the rest of it comes from.</summary>
public readonly record struct DragSaid(float Pull=0,int Times=1,int Seed=0)
{
    public enum Sort { Any, Quick, Usual, Long }
}

/// <summary>How one kind's smoked. Usual: seconds drawn on, Spread: how much that varies (of its logarithm), Least and Most: as it comes by
/// itself; Breath: the longest anybody can. Kept: before it's let out, by itself, more a second drawn, and up to so much more. Out: how long that
/// takes, the same way. Twice, Thrice: how often it's drawn on again before it leaves the lips.</summary>
internal readonly record struct DragWay(float Usual,float Spread,float Least,float Most,float Breath,float Kept,float KeptBy,float KeptMore,float Out,float OutBy,float OutMost,float Twice,float Thrice)
{
    static readonly DragWay
        Cigarette=new(1.40f,.34f,.50f,3.8f,5.0f, .18f,.14f,.55f, .62f,.60f,3.4f, .13f,.02f),
        Joint    =new(1.90f,.32f,.80f,4.4f,6.0f, .90f,.30f,1.6f, .80f,.52f,3.6f, .18f,.04f),
        Cigar    =new(1.90f,.30f,.60f,3.8f,4.5f, .35f,.10f,.75f, 1.05f,.42f,3.6f, .42f,.28f),
        Vape     =new(2.10f,.36f,.70f,4.8f,7.0f, .25f,.12f,.80f, .80f,.60f,4.4f, .10f,0),
        Hose     =new(2.90f,.28f,1.30f,5.6f,8.0f, .28f,.06f,.55f, 1.05f,.52f,4.6f, .08f,0),
        Glass    =new(2.50f,.24f,1.60f,4.4f,6.5f, .55f,.16f,1.2f, 1.10f,.34f,3.8f, 0,0);
    internal static DragWay Of(Prop p)=>p.Rig.Kind switch {"hose"=>Hose,"bong"=>Glass,"vape"=>Vape,_=>p.Rig.Thick>.007f?Cigar:p.Like=="rp_joint"?Joint:Cigarette};
}

/// <summary>One as it's being done: when what happens, from the moment it's at the lips.</summary>
internal sealed class DragRun
{
    readonly DragWay way;readonly int seed;readonly int times;readonly float lags;
    float pull,cut=float.PositiveInfinity;                      // (cut: broken off there)
    internal readonly bool Old;
    /// <summary>Drawn on till then; off the lips; let out from then on, for so long; and all of it over.</summary>
    internal float Ends=>Old?.76f:MathF.Min(End(times-1),cut);
    internal float Leaves=>Old?.83f:Ends+.10f+.24f*H(1);
    internal float OutAt=>Old?1.23f:MathF.Max(Leaves+.10f,Ends+way.Kept+way.KeptBy*Drawn+way.KeptMore*H(2)*H(3));
    internal float Out=>Old?1.27f:MathF.Min(way.OutMost,(way.Out+way.OutBy*Drawn)*(.86f+.30f*H(4)));
    /// <summary>So much drawn in all (s).</summary>
    internal float Drawn
    {
        get
        {
            if(Old)return .72f;if(float.IsPositiveInfinity(cut))return pull;
            float all=0;for(int i=0;i<times;i++)all+=Math.Clamp(cut-Start(i),0,pull*Share(i));return MathF.Max(all,.2f);
        }
    }
    /// <summary>...of what's usual: how much smoke that is.</summary>
    internal float Much=>Math.Clamp(Drawn/way.Usual,.3f,2.2f);
    internal bool Held=>float.IsPositiveInfinity(pull);
    internal DragSaid Said=>float.IsPositiveInfinity(cut)?new(Held?0:pull,times,seed):new(MathF.Round(Drawn*100)/100,1,seed);
    internal DragRun(DragWay way,DragSaid said,bool held,float lags=0){this.way=way;seed=said.Seed;Old=!held&&said.Pull<=0;times=held?1:Math.Clamp(said.Times,1,3);pull=held?float.PositiveInfinity:Math.Clamp(said.Pull,.2f,way.Breath);this.lags=lags;}
    /// <summary>One for this moment: as such things come.</summary>
    internal static DragSaid Pick(DragWay way,Random by,DragSaid.Sort sort=DragSaid.Sort.Any)
    {
        if(sort==DragSaid.Sort.Any)sort=by.NextDouble() switch {<.27=>DragSaid.Sort.Quick,<.83=>DragSaid.Sort.Usual,_=>DragSaid.Sort.Long};
        // (either side of the middle, seldom far)
        float off=(by.NextSingle()+by.NextSingle()+by.NextSingle()-1.5f)*1.6f;
        float much=way.Usual*MathF.Exp(way.Spread*off)*(sort==DragSaid.Sort.Quick?.56f:sort==DragSaid.Sort.Long?1.75f:1);
        double again=by.NextDouble();
        int times=sort==DragSaid.Sort.Long?1:again<way.Thrice?3:again<way.Thrice+way.Twice?2:1;
        return new(MathF.Round(Math.Clamp(much*(1+.22f*(times-1)),way.Least,way.Most)*100)/100,times,by.Next(1,10000));
    }
    /// <summary>Let go of, so long after it came to the lips. Before it was drawn on at all: a quick one.</summary>
    internal void LetGo(float at,float goesOn=0)
    {
        if(!Held)return;
        float had=at-Lag;
        pull=MathF.Round(Math.Clamp(MathF.Max(had,.42f+.24f*H(5))+goesOn,.3f,way.Breath)*100)/100;
    }
    /// <summary>...for so long, there where it's done.</summary>
    internal void LetGoAs(float at,float said)
    {
        if(!Held){if(said>0&&said<Drawn-.06f&&float.IsPositiveInfinity(cut))CutShort(MathF.Max(at,Lag+said));return;}
        if(said<=0)LetGo(at);else pull=Math.Clamp(MathF.Max(said,at-Lag),.3f,way.Breath);
    }
    /// <summary>Called off: no more of it.</summary>
    internal void CutShort(float at,float goesOn=0){if(Held)LetGo(at,goesOn);else if(!Old&&at+goesOn<Ends-.12f)cut=MathF.Max(at+goesOn,Lag+.2f)+.10f;}
    /// <summary>Out of breath.</summary>
    internal void Step(float at){if(Held&&at-Lag>=way.Breath)pull=way.Breath;}
    /// <summary>How near that is, 0 to 1.</summary>
    internal float Full(float at)=>Math.Clamp((at-Lag)/way.Breath,0,1);

    // the lips are on it a moment before it's drawn on
    float Lag=>Old?0:lags+.04f+.15f*H(6);
    // (two or three: the first's the longest)
    float Share(int i)=>times==1?1:times==2?(i==0?.50f+.16f*H(7):.50f-.16f*H(7)):i==0?.40f+.08f*H(7):i==1?.33f:.27f-.08f*H(7);
    float Start(int i){float at=Lag;for(int k=0;k<i;k++)at+=pull*Share(k)+.30f+.34f*H(8+k);return at;}
    float End(int i)=>Start(i)+pull*Share(i);
    // (the same everywhere: whole numbers, nothing a machine could round its own way)
    float H(int which)
    {
        uint x=unchecked((uint)seed*2654435761u^(uint)(which+1)*2246822519u);x^=x>>15;x=unchecked(x*2246822519u);x^=x>>13;x=unchecked(x*3266489917u);x^=x>>16;
        return (x>>8)/16777216f;
    }
    /// <summary>How hard it's drawn on: up to it at once, the most of it early on, less and less as the lungs fill; never quite even. (By how long it's
    /// been, never by how long there is to go: held on to, nobody knows that.)</summary>
    internal float Flow(float at)
    {
        if(Old)return Ease((at+.05f)/.15f)*(1-Ease((at-.68f)/.16f));
        float most=0;
        for(int i=0;i<times;i++)
        {
            float from=Start(i),t=at-from,left=MathF.Min(End(i),cut)-at;if(t<=0||left<=-.10f)continue;
            float rise=.13f+.16f*H(20+i),hard=.80f+.20f*H(30+i);
            // (a long one's drawn slow: that one's never as bright)
            float body=1-.34f*Ease((t-.55f)/(way.Breath*.75f))+.055f*MathF.Sin(t*(4.1f+2*H(40+i))+6.3f*H(41))+.03f*MathF.Sin(t*11.3f+6.3f*H(42));
            most=MathF.Max(most,Ease(t/rise)*(1-Ease((.12f-left)/.22f))*hard*body);
        }
        return Math.Clamp(most,0,1);
    }
    /// <summary>...breathed out: all there is at first, then thinner and thinner. Now and then in two goes. (Open: the mouth for it.)</summary>
    internal (float Smoke,float Open) Breath(float at)
    {
        float t=at-OutAt;if(t<=0)return default;
        if(Old){float was=Ease(t/.16f)*(1-Ease((t-.87f)/.42f));return (was,was);}
        float all=Out,open=Ease(t/.17f)*(1-Ease((t-all+.38f)/.44f));
        float gone=t/all,much=Math.Clamp(.40f+.44f*Drawn/way.Usual,.42f,1);
        float smoke=open*much*(1-.55f*Ease(gone*1.05f-.1f));
        if(all>1.3f&&H(9)<.34f){float mid=all*(.40f+.18f*H(10));smoke*=1-.88f*Ease((t-mid+.16f)/.14f)*(1-Ease((t-mid-.10f)/.16f));}
        return (smoke,open);
    }
    static float Ease(float x){x=Math.Clamp(x,0,1);return x*x*(3-2*x);}
}

public sealed partial class PropScene
{
    /// <summary>Whose chances: one of its own for whoever has to have it the same twice.</summary>
    internal Random Chances=Random.Shared;
    /// <summary>One as this kind's smoked.</summary>
    internal DragSaid PickDrag(Prop p,DragSaid.Sort sort=DragSaid.Sort.Any)=>DragRun.Pick(DragWay.Of(p),Chances,sort);
    // (a pair's: as they've said. Said nothing - an older plugin: as it always was)
    void Draws(Job j)
    {
        var said=j.R.Drag;string kind=j.P.Rig.Kind;
        if(j.R.Hold)said=new(0,1,said.Seed>0?said.Seed:Chances.Next(1,10000));
        else if(said.Pull<=0){if(!j.R.Sure)said=PickDrag(j.P);else if(kind is "hose" or "bong")said=new(2.3f,1,1);}
        j.Drag=new DragRun(DragWay.Of(j.P),said,j.R.Hold,kind=="bong"?.05f:0);j.Held=j.R.Hold;j.LipsAt=99;
    }
    Job Drawing(long item){foreach(var j in jobs)if(j.P.Id==item&&j.Drag!=null)return j;return null;}
    // (since it's at the lips)
    float AtLipsFor(Job j)=>(float)(clock-j.Start)-j.LipsAt;
    /// <summary>What there is to say of the one that's being taken. Nothing: none.</summary>
    internal DragSaid? DragOf(long item)=>Drawing(item)?.Drag.Said;
    /// <summary>...held on to, and how much breath that's taken; or how much of it all is over.</summary>
    internal (bool Held,float Much)? DragGoes(long item)
    {
        if(Drawing(item) is not {} j)return null;
        float at=AtLipsFor(j);if(j.Drag.Held)return (true,j.Drag.Full(at));
        return (false,Math.Clamp((at+j.LipsAt)/(j.LipsAt+j.Drag.OutAt+j.Drag.Out),0,1));
    }
    // (a bowl's flame is taken off it first: so much longer it's drawn on)
    static float GoesOn(Job j)=>j.P.Rig.Kind=="bong"?.50f:0;
    /// <summary>A pair has let go of theirs: it was drawn on for so long.</summary>
    internal void LetGoAs(long item,float pull){if(Drawing(item) is {} j){j.Drag.LetGoAs(AtLipsFor(j),pull);j.Held=j.Drag.Held;}}

    // To the lips, drawn on, down again, breathed out.
    string RunDrag(Job j,ActorPose a,float age)
    {
        var p=j.P;var d=j.Drag;var m=a.Lips;bool carried=p.ByHand&&p.Side!=null,hangs=p.Mouth&&p.Side==null;
        float come=j.LipsAt=carried?There(p):Approach,u=age-come,late=age-(come-.68f);      // (late: the face goes by when it gets there)
        d.Step(u);j.Held=d.Held;
        float leaves=d.Leaves;
        p.Away=Ease(age/come)*(1-Ease((u-leaves-.45f)/.62f));p.Lipped=carried;
        p.AtLips=carried&&u<leaves;
        if(!p.Mouth&&!carried)
        {
            var goal=p.Rig.Kind=="vape"?AtSocket(p,new Vector3(p.Rig.Mouth),m.At+m.Axis(Z)*.003f,m.Turn*Rot(Y,Sign(p.Side)*-.11f)*Rot(X,-2.39f)):DragPose(p,m,m.Axis(Z));
            if(!Move(p,goal,Ease(age/come)*(1-Ease((u-leaves)/.46f)),u>=0&&u<leaves))return "lost mouth contact";
        }
        p.Action=d.Flow(u);
        var (smoke,open)=d.Breath(u);
        // (hanging in the lips: what gets past it)
        if(hangs)smoke*=.80f;
        Hear(j,0,u-d.OutAt+.07f,"breath",m.At);
        if(u>d.Ends&&(j.Heard&32)==0){j.Heard|=32;p.Took=d.Much;Dragged?.Invoke(p);}
        float lips=Ease((late-.25f)/.35f)*(1-Ease((u-leaves)/.3f)),kept=Ease((u-d.Ends)/.2f)*(1-Ease((u-d.OutAt+.05f)/.12f)),over=u-d.OutAt-d.Out;
        // (a long one's enjoyed: the eyes nearly shut for it)
        float slow=Ease((u-1.7f)/1.6f)*(1-Ease((u-leaves)/.5f))*lips;
        float pucker=.42f*lips+.62f*open+.10f*kept,show=Math.Max(Math.Max(lips,open),Ease((late-.25f)/.35f)*(1-Ease((over+.10f)/.42f)));   // (one face all through: from holding it to letting it out too)
        // (hanging in the lips: they stay round it all along, a breath out goes past it)
        if(hangs){pucker=Math.Max(pucker,HangPucker*(1-.6f*MathF.Abs(p.Aside)));show=Math.Max(show,HangShow);}
        faces.Add(new(p.Owner,Use.Puff,.03f*lips+.30f*open,pucker,0,p.Action,smoke,.30f*p.Action+.24f*slow+.42f*kept+.25f*open,0,show,.42f*open*(.55f+.45f*Math.Min(1,d.Much)),Round:hangs?LipsRound(p):(p.Mouth?p.Thick:Parted(p,come-age,u-leaves))*(1-open)));
        // (the hand's nearly down: the next one can come)
        return u>=leaves+(carried?1.12f:1.84f)&&over>=.12f?"complete":null;
    }
}
