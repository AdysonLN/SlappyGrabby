#nullable disable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace SlappyProps;

// Glass with water in it: a bong, its bowl lit while it's drawn on; a rig, its bucket made hot with a torch first. And the torch, for whatever
// else wants lighting.
public sealed partial class PropScene
{
    /// <summary>A torch's flame is drawn with the smoke (RpSmoke.cs): not the one that's part of its model.</summary>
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
        turn=Quaternion.Normalize(Between(Vector3.Transform(jet,turn),way)*turn);
        return new(on-way*(off*size)-Vector3.Transform((new Vector3(r.Tip)-r.Anchor)*size,turn),turn);
    }
    static void Burns(Prop t,float flame)
    {
        t.Flame=flame;t.Action=Ease(flame*2);t.Open=flame>0?1:0;
    }
    internal const float HitFor=6.9f, DabFor=11.3f;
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
            if(age<hot+.30f)Bring(p,new(g.At(w.At),g.Turn(w.One)),g.Way(w.OneSide),near);
            float flame=Ease((age-on)/.10f)*(1-Ease((age-off)/.08f));
            // (where its bucket is while it's held there: on its way to the lips nobody goes after it with a flame)
            var set=new Pose(g.At(w.At),g.Turn(w.One));var side=set.At+set.Axis((new Vector3(p.Rig.Bowl)+Z*.010f-p.Rig.Anchor)*p.Size);
            Bring(t,Aimed(t,side,g.Way(w.TwoSide),.030f+.02f*(1-Ease((age-.7f)/.3f))),null,nearT);Burns(t,flame);
            Hear(j,0,age-on,"torch",side);
            p.Glow=flame>.5f?MathF.Min(1,p.Glow+dt/2.4f):MathF.Max(0,p.Glow-dt/3.4f);
            p.Bead=Ease((age-off-.55f)/.25f)*(1-.9f*Ease((age-hot-1.0f)/2.2f));
            if(age<hot)Watches(p.Owner,Use.Puff,side,Ease(age/.5f)*(1-Ease((age-hot+.2f)/.4f)));
        }
        else p.Glow=0;
        // to the lips; the flame turned down onto the bowl; drawn on, the water going, the smoke coming up it - then cleared
        float v=age-hot,there=p.ByHand?SmokeThere:Approach,back=p.ByHand?SmokeBack:Return,u=v-there;
        const float pulls=2.35f,clears=.80f,holds=.55f,blows=1.75f;float leaves=pulls+clears+.10f;
        p.AtLips=p.ByHand&&v>=0&&u<leaves;p.Lipped=p.ByHand&&v>=0;
        if(p.ByHand){if(v>=.30f){p.Placing=false;p.ToBe=null;}p.Away=v>=0&&!p.Placing?Ease(v/there)*(1-Ease((u-leaves)/back)):p.Away;}
        else if(v>=0&&!Move(p,Between(p,m,m.Turn*Rot(X,2.05f)),Ease(v/there)*(1-Ease((u-leaves)/back)),false))return "lost mouth contact";
        if(!rig)
        {
            var bowl=new Vector3(p.Rig.Bowl);float near=Smooth((v-.35f)/.70f)*(1-Smooth((u-pulls+.45f)/.75f)),flame=Ease((u-.02f)/.10f)*(1-Ease((u-pulls+.50f)/.08f));
            var on=p.World(bowl);
            if(Jets(t)){Bring(t,Aimed(t,on+Y*.012f,Unit(-f.Way(X)*.75f-Y*.62f,-Y),.030f),null,near);Burns(t,flame);}
            else
            {
                // (held over it on its side, so the flame licks down into it)
                var up=Vector3.Normalize(-f.Way(X)*.62f+Y*.62f+f.Way(Z)*.25f);
                var goal=AtSocket(t,TipOf(t),on+Y*(.012f*p.Size)+f.Way(X)*(.004f*p.Size),Quaternion.Normalize(Between(Z,up)));
                Bring(t,goal,f.Way(new(-.35f,.60f,.35f)),near);
                if(t.Rig.Kind!="match"){t.Open=Ease((u+.30f)/.10f)*(1-Ease((u-pulls+.36f)/.10f));t.Action=Ease((u+.02f)/.07f)*(1-Ease((u-pulls+.50f)/.12f));t.Flame=flame;Hear(j,0,u,"strike",t.Grip.At);Hear(j,1,u-pulls+.34f,"close",t.Grip.At);}
            }
            p.Glow=MathF.Max(flame,Ease((u-.1f)/.2f)*(1-Ease((u-pulls-clears+.2f)/.4f)));
            if(flame>.5f)p.Fill=MathF.Max(.02f,p.Fill-dt*.10f);
        }
        p.Action=Ease((u-.05f)/.20f)*(1-Ease((u-pulls-clears+.10f)/.15f));
        p.Haze=Smooth((u-.25f)/(pulls-.25f))*(1-Smooth((u-pulls)/clears));p.Clearing=u>pulls;
        float outAt=leaves+holds,lips=Ease((v-there+.35f)/.35f)*(1-Ease((u-leaves)/.3f)),kept=Ease((u-leaves+.1f)/.25f)*(1-Ease((u-outAt+.05f)/.12f)),breath=Ease((u-outAt)/.18f)*(1-Ease((u-outAt-blows+.35f)/.55f));
        Hear(j,2,u-outAt+.05f,"breath",m.At);if(u>leaves&&(j.Heard&32)==0){j.Heard|=32;Dragged?.Invoke(p);}
        // (the lips inside its rim: parted, not round anything)
        faces.Add(new(p.Owner,Use.Puff,.16f*lips+.36f*breath,.22f*lips+.60f*breath+.10f*kept,0,.7f*p.Action,breath,.40f*lips+.45f*kept+.25f*breath,0,MathF.Max(MathF.Max(lips,breath),Ease((v-there+.35f)/.35f)*(1-Ease((u-outAt-blows)/.4f))),.45f*breath));
        return u>=MathF.Max(outAt+blows+.35f,leaves+back)?"complete":null;
    }
}
