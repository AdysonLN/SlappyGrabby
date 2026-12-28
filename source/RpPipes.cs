#nullable disable
using System;
using System.Collections.Generic;
using System.Numerics;
using static SlappyProps.SceneMath;

namespace SlappyProps;

// Glass with water in it: a bong, its bowl lit while it's drawn on; a rig, its bucket made hot with a torch first. And the torch, for whatever
// else wants lighting.
public sealed partial class PropScene
{
    /// <summary>A torch's flame is drawn with the smoke (PropSmoke.cs): not the one that's part of its model.</summary>
    internal static bool JetDrawn;
    /// <summary>A torch: which way its flame goes.</summary>
    static bool Jets(Prop t)=>t.Rig.Jet.Length==3;
    // One's flame on something: from its hand's side, blowing at it. (way: which way the flame goes there)
    static Pose Aimed(Prop t,Vector3 on,Vector3 way,float off)=>AimedAt(t.Rig,t.Size,on,way,off);
    static Pose AimedAt(PropRig r,float size,Vector3 on,Vector3 way,float off)
    {
        way=Unit(way,Z);var jet=new Vector3(r.Jet);
        // (its handle down, as near as that leaves)
        var up=Unit(Y-way*Vector3.Dot(Y,way),X);var turn=Framed(up,Vector3.Cross(-way,up));   // (its own -Y ahead)
        turn=Quaternion.Normalize(Ape.Posing.TwoBone.Between(Vector3.Transform(jet,turn),way)*turn);
        return new(on-way*(off*size)-Vector3.Transform((new Vector3(r.Tip)-r.Anchor)*size,turn),turn);
    }
    static void Burns(Prop t,float flame)
    {
        t.Flame=flame;t.Action=Ease(flame*2);t.Open=flame>0?1:0;
    }
    static readonly Vector3[] OverWays={Vector3.Normalize(new(-.62f,.62f,.25f)),Vector3.Normalize(new(-.30f,.85f,.42f)),Vector3.Normalize(new(-.20f,.90f,-.35f)),Vector3.Normalize(new(-.75f,.60f,-.25f)),Vector3.Normalize(new(.10f,.70f,.70f)),Vector3.Normalize(new(.45f,.80f,.40f)),Vector3.Normalize(new(.50f,.80f,-.30f))};
    static readonly Vector3[] TorchWays={Vector3.UnitX,Vector3.Normalize(new(.8f,0,.6f)),Vector3.Normalize(new(.45f,0,.9f)),Vector3.Normalize(new(.85f,-.5f,0)),Vector3.Normalize(new(.65f,-.45f,.6f)),Vector3.Normalize(new(.3f,-.6f,.75f)),Vector3.Normalize(new(.8f,0,-.6f))};
    internal const float Waits=.28f, HitFor=6.9f+Waits, DabFor=11.3f;
    string RunHit(Job j,ActorPose a,float age)
    {
        var p=j.P;var t=j.T;if(t==null||!items.ContainsKey(t.Id))return "no lighter";
        var m=a.Lips;var f=FrontOf(a,t.Side);bool rig=p.Rig.Quartz!=0;float dt=j.Was>0?Math.Clamp((float)(clock-j.Was),0,.1f):0;j.Was=clock;
        if(age<.05f&&p.Fill<.12f)p.Fill=1;                    // (packed again)
        float hot=0;
        if(rig)
        {
            // made hot: the torch at the side of the bucket till it glows; a moment for it to cool; a dab of it in there
            const float come=.85f,on=1.05f,off=3.95f;var w=TwoHands.Heat;var g=FrontOf(a,p.Side);
            hot=4.75f;
            float near=There(age,come,hot-.55f,.85f),nearT=There(age,come,off+.10f,.80f);
            if(age<hot+.30f)Bring(p,new(g.At(w.At),g.Turn(w.One)),null,near);   // (it stands on their hand)
            float flame=Ease((age-on)/.10f)*(1-Ease((age-off)/.08f));
            // (where its bucket is while it's held there: on its way to the lips nobody goes after it with a flame)
            var set=new Pose(g.At(w.At),g.Turn(w.One));var side=set.At+set.Axis((new Vector3(p.Rig.Bowl)+Z*.010f-p.Rig.Anchor)*p.Size);
            // (its flame from that side, a little from above or from before them: as the hand that has it goes)
            var ways=new Pose[TorchWays.Length];for(int i=0;i<ways.Length;i++)ways[i]=Aimed(t,side,g.Way(TorchWays[i]),.030f+.02f*(1-Ease((age-.7f)/.3f)));
            Bring(t,Easy(j,t,ways),null,nearT);Burns(t,flame);
            Hear(j,0,age-on,"torch",side);
            p.Glow=flame>.5f?MathF.Min(1,p.Glow+dt/2.4f):MathF.Max(0,p.Glow-dt/3.4f);
            p.Bead=Ease((age-off-.55f)/.25f)*(1-.9f*Ease((age-hot-1.0f)/2.2f));
            if(age<hot)Watches(p.Owner,Use.Puff,side,Ease(age/.5f)*(1-Ease((age-hot+.2f)/.4f)));
        }
        else p.Glow=0;
        // to the lips; the flame turned down onto the bowl; drawn on, the water going, the smoke coming up it - then cleared
        float v=age-hot,there=p.ByHand?SmokeThere:Approach,back=p.ByHand?SmokeBack:Return,u=v-there-(rig?0:Waits);
        // (for as long as this one is: RpDrag.cs)
        var d=j.Drag;j.LipsAt=age-u;d.Step(u);j.Held=d.Held;
        const float clears=.80f;float pulls=d.Ends,holds=MathF.Max(.35f,d.OutAt-d.Ends-.5f),blows=d.Out,leaves=pulls+clears+.10f;
        p.AtLips=p.ByHand&&v>=0&&u<leaves;p.Lipped=p.ByHand&&v>=0;
        if(p.ByHand){if(v>=.30f){p.Placing=false;p.ToBe=null;}p.Away=v>=0&&!p.Placing?Ease(v/there)*(1-Ease((u-leaves)/back)):p.Away;}
        else if(v>=0&&!Move(p,Between(p,m,m.Turn*Rot(X,2.05f)),Ease(v/there)*(1-Ease((u-leaves)/back)),false))return "lost mouth contact";
        if(!rig)
        {
            var bowl=new Vector3(p.Rig.Bowl);float near=Smooth((v-.68f)/.55f)*(1-Smooth((u-pulls+.45f)/.75f)),flame=Ease((u-.02f)/.10f)*(1-Ease((u-pulls+.50f)/.08f));
            var on=p.World(bowl);
            if(Jets(t)){Bring(t,Aimed(t,on+Y*.012f,Unit(-f.Way(X)*.75f-Y*.62f,-Y),.030f),null,near);Burns(t,flame);}
            else
            {
                // (held over it on its side, so the flame licks down into it)
                // (over whichever way that hand has it easiest)
                var ways=new Pose[OverWays.Length];
                for(int i=0;i<ways.Length;i++)ways[i]=AtSocket(t,TipOf(t),on+Y*(.012f*p.Size)+f.Way(X)*(.004f*p.Size),Quaternion.Normalize(Ape.Posing.TwoBone.Between(Z,f.Way(OverWays[i]))));
                // (asked once it's nearly up at the lips: where it came from, none of them was in reach)
                Bring(t,Easy(j,t,ways,v>=.68f),null,near);
                if(t.Rig.Kind!="match"){t.Open=Ease((u+.30f)/.10f)*(1-Ease((u-pulls+.36f)/.10f));t.Action=Ease((u+.02f)/.07f)*(1-Ease((u-pulls+.50f)/.12f));t.Flame=flame;Hear(j,0,u,"strike",t.Grip.At);Hear(j,1,u-pulls+.34f,"close",t.Grip.At);}
            }
            p.Glow=MathF.Max(flame,Ease((u-.1f)/.2f)*(1-Ease((u-pulls-clears+.2f)/.4f)));
            if(flame>.5f)p.Fill=MathF.Max(.02f,p.Fill-dt*.10f);
        }
        p.Action=Ease((u-.05f)/.20f)*(1-Ease((u-pulls-clears+.10f)/.15f));
        p.Haze=Smooth((MathF.Min(u,pulls)-.25f)/2.1f)*(1-Smooth((u-pulls)/clears));p.Clearing=u>pulls;
        float outAt=leaves+holds,lips=Ease((v-there+.35f)/.35f)*(1-Ease((u-leaves)/.3f)),kept=Ease((u-leaves+.1f)/.25f)*(1-Ease((u-outAt+.05f)/.12f)),breath;
        (float smoke,breath)=d.Breath(u-outAt+d.OutAt);
        Hear(j,2,u-outAt+.05f,"breath",m.At);if(u>leaves&&(j.Heard&32)==0){j.Heard|=32;p.Took=d.Much;Dragged?.Invoke(p);}
        // (the lips inside its rim: parted, not round anything)
        faces.Add(new(p.Owner,Use.Puff,.16f*lips+.36f*breath,.22f*lips+.60f*breath+.10f*kept,0,.7f*p.Action,smoke,.40f*lips+.45f*kept+.25f*breath,0,MathF.Max(MathF.Max(lips,breath),Ease((v-there+.35f)/.35f)*(1-Ease((u-outAt-blows)/.4f))),.45f*breath));
        return u>=MathF.Max(outAt+blows+.35f,leaves+back)?"complete":null;
    }
}
