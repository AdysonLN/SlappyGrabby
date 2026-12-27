#nullable disable
using Ape.Posing;
using GrabbySlappy;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace SlappyProps;

// Books: shut, open, read, leaf by leaf - the paper bends as it's turned. A bottle of bubbles: its wand out of it, up to the lips, blown through, dipped
// again. (The hand's side of both: RpBookHold.cs. The bubbles themselves: SoapBubbles.cs, PropSoap.cs.)
public sealed partial class PropScene
{
    // ---- how each is held (looked for, as the others are)
    static readonly ArmSample BookSide=ArmSample.Of(new(.25f,-.965f,-.04f),new(-.09f,-.985f,.16f),new(.02f,-.99f,.13f),new(-.99f,-.03f,.12f)),
        BookChest=ArmSample.Of(new(.553f,-.814f,.176f),new(-.849f,.079f,.522f),new(-.985f,0,.174f),new(-.174f,0,-.985f)),
        BookOpen=ArmSample.Of(new(.310f,-.865f,.393f),new(-.421f,.292f,.859f),new(-.242f,.557f,.795f),new(0,.819f,-.574f)),
        SoapHand=ArmSample.Of(new(.396f,-.882f,.254f),new(-.426f,-.166f,.889f),new(-.341f,-.087f,.936f),new(-.940f,0,-.342f)),
        SoapSide=ArmSample.Of(new(.16f,-.985f,.02f),new(.02f,-.93f,.36f),new(-.06f,-.75f,.66f),new(-.99f,-.03f,-.12f));
    ArmSample ShelfPose(Prop p,int pose)=>p.Rig.Kind=="bubbles"?pose==1?SoapSide:SoapHand:pose switch{1=>BookChest,2=>BookOpen,_=>BookSide};
    internal static int ShelfPoses(string kind)=>kind=="book"?3:2;

    // ---- a book
    internal const int BookBones=32;                                    // (its spine, two boards, the pages, three leaves of seven strips, a ribbon)
    internal const int BookLeaves=63;                                  // (then it's at the first of them again)
    /// <summary>How many leaves lie on the left of it.</summary>
    internal static int BookAt(Prop p)=>(int)MathF.Round((1-Math.Clamp(p.Fill,0,1))*BookLeaves)%BookLeaves;
    static float BookFill(int at)=>1-((at%BookLeaves+BookLeaves)%BookLeaves)/(float)BookLeaves;
    static float BookShare(int at)=>.36f+.40f*at/BookLeaves;
    /// <summary>How far round each side is folded: 0 lying open, a quarter turn shut.</summary>
    static float BookFold(float open)=>(1-open)*MathF.PI/2;
    /// <summary>Open, for good: in a hand, lying there.</summary>
    internal static bool BookOpens(Prop p)=>p.Placed?p.PutYaw>MathF.Tau*12:p.Pose==2;
    internal const float BookInHand=.86f;
    /// <summary>On its way there, off and up to it softly, never past it.</summary>
    static (float,float) Settles(float x,float v,float to,float rate,float dt)
    {
        float d=x-to;if(MathF.Abs(d)<1e-4f&&MathF.Abs(v)<1e-3f)return (to,0);
        float c=(v+rate*d)*dt,e=MathF.Exp(-rate*dt);return (to+(d+c)*e,(v-rate*c)*e);
    }
    void ShelfLives(Prop p,float dt)
    {
        if(p.Rig.Kind!="book")return;
        // (put down open: open all the way)
        float to=!BookOpens(p)?0:p.Placed||p.Placing?1:BookInHand;int at=BookAt(p);
        if(!p.SpreadKnown){p.Spread=to;p.SpreadKnown=true;p.Share=BookShare(at);}
        (p.Spread,p.SpreadV)=Settles(p.Spread,p.SpreadV,to,to>p.Spread?14:17,dt);
        (p.Share,p.ShareV)=Settles(p.Share,p.ShareV,BookShare(at),9,dt);
    }

    // Looked at from its head: x to its right, y away from who reads it. A leaf's a run of strips, from the fold out.
    static Vector2 Turned2(Vector2 v,float a){var (s,c)=MathF.SinCos(a);return new(c*v.X-s*v.Y,s*v.X+c*v.Y);}
    /// <summary>A leaf that lies on that side (-1 left, 1 right): where each of its strips begins, over the pages under it by lift.</summary>
    static void LeafLies(PropRig r,Span<Vector2> to,int side,float share,float fold,float lift)
    {
        float wide=r.Book[0],half=r.Book[2]/2,high=r.Book[2]*share+lift;var (s,c)=MathF.SinCos(fold);
        var hinge=new Vector2(side*half,0);var way=new Vector2(side*c,-s);var off=new Vector2(-side*s,-c);var fold_=new Vector2(0,-.0040f-lift*.3f);
        float bend=MathF.Max(.016f,.9f*high);var there=hinge+way*bend+off*high;var a=fold_+new Vector2(0,-MathF.Min(high*.85f,.030f)*(.35f+.65f*c));var b=there-way*(bend*.62f);
        // (up out of the fold in a bow, then along the pages)
        const int N=20;Span<Vector2> bow=stackalloc Vector2[N+1];Span<float> far=stackalloc float[N+1];
        for(int i=0;i<=N;i++){float u=i/(float)N,v=1-u;bow[i]=fold_*(v*v*v)+a*(3*u*v*v)+b*(3*u*u*v)+there*(u*u*u);far[i]=i==0?0:far[i-1]+Vector2.Distance(bow[i],bow[i-1]);}
        float all=far[N]+wide-.0004f-bend;
        for(int k=0,at=0;k<to.Length;k++)
        {
            float l=r.Cuts[k]*all;if(l>=far[N]){to[k]=there+way*(l-far[N]);continue;}
            while(at<N-1&&far[at+1]<l)at++;to[k]=Vector2.Lerp(bow[at],bow[at+1],(l-far[at])/MathF.Max(far[at+1]-far[at],1e-7f));
        }
    }
    /// <summary>One that's on its way over (0 on the right, 1 on the left): its outer end first, dragged after at the last.</summary>
    static void LeafTurns(Span<Vector2> to,ReadOnlySpan<Vector2> right,ReadOnlySpan<Vector2> left,float gone)
    {
        int n=to.Length-1;float curl=.17f*MathF.Sin(MathF.Tau*gone),e=Smooth(gone);to[0]=Vector2.Lerp(right[0],left[0],e);
        for(int j=0;j<n;j++)
        {
            var r=right[j+1]-right[j];var l=left[j+1]-left[j];float ar=MathF.Atan2(-r.Y,r.X),al=MathF.Atan2(-l.Y,l.X);if(al<-1e-5f)al+=MathF.Tau;
            var (s,c)=MathF.SinCos(ar+(al-ar)*Smooth(gone+curl*(j/(n-1f)-.45f)));to[j+1]=to[j]+new Vector2(c,-s)*r.Length();
        }
    }
    /// <summary>The outer end of the leaf that's being turned - or that's about to be: forward the right one, back the left one (the book's own axes, so far up it).</summary>
    static Vector3 LeafEnd(Prop p,int way,float up)
    {
        var r=p.Rig;int n=(int)r.Leaves[2]+1;Span<Vector2> a=stackalloc Vector2[n],b=stackalloc Vector2[n],c=stackalloc Vector2[n];float fold=BookFold(p.Spread);
        LeafLies(r,b,-1,p.Share,fold,.0005f);LeafLies(r,a,1,1-p.Share,fold,.0005f);var end=way>0?a[n-1]:b[n-1];
        if(p.Turning!=0){LeafTurns(c,a,b,p.Turning>0?p.Turning:1+p.Turning);end=c[n-1];}
        return new(end.X,end.Y,r.Book[5]+r.Book[1]*up);
    }
    /// <summary>One as it lies there, open or shut: its parts (for the ghost of it, that shows where it'll be).</summary>
    internal static Part[] BookParts(PropRig rig,bool open)
    {
        var p=new Prop(0,"rp_book",rig,0,Hand.Right,1,1){SpreadKnown=true,Spread=open?1:0,Share=BookShare(0)};
        Array.Fill(p.Parts,Part.Identity);SampleBook(p);return p.Parts;
    }
    static void SampleBook(Prop p)
    {
        var r=p.Rig;if(r.Book.Length!=6||r.Leaves.Length!=4)return;
        var o=p.Parts;float half=r.Book[2]/2,fold=BookFold(p.Spread);
        Part Hinged(int side,float thick)
        {
            float a=side<0?fold:-fold;var at=new Vector2(side*half,0);var off=at-Turned2(at,a);return new(new(off.X,off.Y,0),Rot(Z,a),new(1,thick,1));
        }
        o[2]=Hinged(-1,1);o[3]=Hinged(1,1);o[4]=Hinged(-1,2*p.Share);o[5]=Hinged(1,2*(1-p.Share));
        int first=(int)r.Leaves[0],strips=(int)r.Leaves[2],n=p.Turning!=0?p.TurnFrom:BookAt(p);
        Span<Vector2> right=stackalloc Vector2[strips+1],left=stackalloc Vector2[strips+1],over=stackalloc Vector2[strips+1];
        LeafLies(r,left,-1,p.Share,fold,.0005f);LeafLies(r,right,1,1-p.Share,fold,.0005f);
        void Leaf(int i,ReadOnlySpan<Vector2> run,bool seen)
        {
            float y=-.10f-.04f*i;
            for(int j=0;j<strips;j++)
            {
                float from=r.Cuts[j]*r.Book[0],l=(r.Cuts[j+1]-r.Cuts[j])*r.Book[0];var d=run[j+1]-run[j];float a=MathF.Atan2(d.Y,d.X),k=seen?d.Length()/l:.0001f,w=seen?1:.0001f;
                var at=run[j]-Turned2(new(from*k,y*w),a);o[first+strips*i+j]=new(new(at.X,at.Y,0),Rot(Z,a),new(k,w,w));
            }
        }
        // (three of them, over and over: the one on the left, the one on the right, one under whichever's being lifted)
        int A=n%3,B=(n+1)%3,C=(n+2)%3;
        if(p.Turning>0){LeafTurns(over,right,left,p.Turning);Leaf(A,left,true);Leaf(C,right,true);Leaf(B,over,true);}
        else if(p.Turning<0){LeafTurns(over,right,left,1+p.Turning);Leaf(B,right,true);Leaf(C,left,true);Leaf(A,over,true);}
        else{Leaf(A,left,true);Leaf(B,right,true);Leaf(C,right,false);}
    }

    // ---- turned over: the other hand takes its corner, carries it across, lets go
    const float LeafThere=.50f,LeafOver=.86f,LeafOff=.56f,LeafGone=2.02f;
    internal static readonly Vector3[] LeafPalm={new(.17f,-.98f,-.13f),new(-.22f,-.81f,-.55f),new(.22f,-.95f,.05f)};
    /// <summary>One leaf, so far into that. True: it's over there.</summary>
    bool Leafs(Job j,Prop p,int k,float t,int way)
    {
        float at=(t-LeafThere)/LeafOver;
        if(at>0&&j.Bit!=k){j.Bit=k;j.Ends=false;p.TurnFrom=BookAt(p);}
        if(at>0&&at<1)p.Turning=way*Math.Clamp(at,.001f,.999f);
        float off=Smooth((t-LeafThere-LeafOver-.03f)/LeafOff);
        if(t>=0&&off<1&&!j.Quick)
        {
            // (its lower corner; a little in front of it till it's there)
            var hand=Other(p.Side.Value);float s=Sign(hand);var end=LeafEnd(p,at>=1?-way:way,.26f);end.X-=.006f*MathF.Sign(end.X);   // (over there: it's the other side's now)
            // (which way its palm is: by which side of the book it's over - its own, up in the middle, the far one)
            float over=Smooth(at),side=s*(way>0?1-2*over:2*over-1);
            // (let go: out to its own side with it, over the page, before that arm goes down. Straight down it went through the hand that has the book)
            if(off>0){end=Vector3.Lerp(end,new(-s*(p.Rig.Book[0]+.04f),-.07f,end.Z-.05f),off)-Vector3.UnitY*(.05f*MathF.Sin(MathF.PI*off));side=Math.Clamp(s*end.X/p.Rig.Book[0],-1,1);}
            var palm=side>0?Vector3.Lerp(LeafPalm[1],LeafPalm[0],side):Vector3.Lerp(LeafPalm[1],LeafPalm[2],-side);palm.X*=s;palm=Unit(palm,Y);
            caps[(p.Owner,hand)]=new(p.Id,p.World(end),p.Grip.Axis(Z),p.Grip.Axis(palm),p.Size){Local=end,How="page",Open=Ease((at-.90f)/.12f)};
        }
        if(at>=1&&!j.Ends){j.Ends=true;p.Fill=BookFill(p.TurnFrom+way);Hear(j,k%30,0,"page",p.Grip.At);if(j.R.Action!=Use.Read)p.Busy=false;}   // (the next one can be asked for already)
        return t>=(j.Quick?LeafThere+LeafOver:LeafGone);
    }
    /// <summary>A leaf that's over there, its hand only on its way back yet: done with, for something else.</summary>
    void LeafDone(Prop p)
    {
        if(p.Rig.Kind!="book")return;
        foreach(var j in jobs)if(j.P==p&&j.Ends&&j.R.Action is Use.Leaf or Use.LeafBack){jobs.Remove(j);Ended?.Invoke(j.R,"complete");return;}
    }
    void BookOut(Job j,Prop p){if(p.Pose!=2){GymPosed(p);p.Pose=2;j.Other=.70f;}}
    /// <summary>Where on it the eyes are: down the left page, then down the right one.</summary>
    void Reads(Prop p,Use use,float into,float down)
    {
        var r=p.Rig;bool right=down>=.5f;float y=(right?down-.5f:down)*2;var on=LeafEnd(p,right?1:-1,.86f-.66f*y);on.X*=.5f+.22f*MathF.Sin((float)(clock%1000)*2.9f);
        Watches(p.Owner,use,p.World(on),.95f*into);
    }
    string RunLeaf(Job j,ActorPose a,float age,int way)
    {
        var p=j.P;if(!j.Ends)BookOut(j,p);else if(p.Pose!=2)return "complete";
        p.Arm=GymRest(p);float t=age-j.Other;Reads(p,j.R.Action,Smooth(age/.4f)*(1-Smooth((t-LeafGone+.3f)/.4f)),way>0?.55f:.05f);
        return Leafs(j,p,0,t,way)&&t>=LeafGone?"complete":null;
    }
    // (when each leaf's been read)
    static float ReadTill(int k)=>8.5f+17*k+4.5f*MathF.Sin(k*2.4f+.6f);
    string RunRead(Job j,ActorPose a,float age)
    {
        var p=j.P;BookOut(j,p);p.Arm=GymRest(p);float t=age-j.Other,stop=j.Hold-j.Other;int k=Math.Max(0,(int)((t-8.5f)/17)-1);while(ReadTill(k)+LeafGone<=t)k++;
        float turn=ReadTill(k),before=k==0?0:ReadTill(k-1)+LeafGone;
        // (stopped: the leaf that's in the hand yet)
        bool leaf=t>=turn&&turn<stop;if(leaf)Leafs(j,p,k,t-turn,1);
        Reads(p,Use.Read,Smooth(age/.6f)*(1-Smooth((t-MathF.Max(stop,leaf?turn+LeafGone:0))/.5f)),leaf?.02f:Math.Clamp((t-before)/(turn-before),0,.999f));
        return t>=stop+.5f&&(!leaf||t>=turn+LeafGone)?"complete":null;
    }

    // ---- bubbles: the lid off with its wand, up to the lips, blown through, dipped, again - till it's stopped, then back on
    const float SoapTurns=.62f,SoapUp=.84f,SoapTo=1.14f,SoapOn=1.66f,SoapBeat=3.55f,SoapBlows=.14f,SoapBlown=1.84f,SoapBack=2.02f,SoapDips=2.42f,SoapWet=2.66f,SoapOut=2.92f,SoapHome=.62f;
    // (which way its palm is: on the bottle, up out of it, before the lips. The chest's way, x to its own side)
    internal static readonly Vector3[] WandPalm={new(.20f,.95f,.26f),new(.20f,.80f,.50f),new(.46f,.87f,.17f)};
    string RunBlow(Job j,ActorPose a,float age)
    {
        var p=j.P;var f=FrontOf(a,p.Side);var r=p.Rig;float s=Sign(Other(p.Side.Value)),size=a.Reach/.524f;float ring=r.Wand[0],lid=r.Wand[2]+r.Wand[3]/2,full=r.Wand[2]-ring+r.Wand[1]+.012f;
        // (stopped: this breath yet, then home with it)
        float t=age-SoapOn,last=age<j.Hold?float.PositiveInfinity:MathF.Max(0,MathF.Ceiling((j.Hold-SoapOn-SoapBlown)/SoapBeat))*SoapBeat+SoapDips;
        float lift,mouth,round=0,blow=0;
        if(age<SoapOn){round=Ease((age-SoapTurns)/(SoapUp-SoapTurns));lift=Smooth((age-SoapUp)/(SoapTo-SoapUp));mouth=Smooth((age-SoapTo+.06f)/(SoapOn-SoapTo+.06f));}
        else if(t<last)
        {
            float u=t-MathF.Floor(t/SoapBeat)*SoapBeat;blow=Ease((u-SoapBlows)/.22f)*(1-Ease((u-SoapBlown+.12f)/.14f));round=1;
            mouth=u<SoapBack?1:u<SoapOut?1-Smooth((u-SoapBlown-.04f)/(SoapDips-SoapBlown-.04f)):Smooth((u-SoapOut+.06f)/(SoapBeat-SoapOut-.02f));
            lift=u<SoapDips-.04f?1:u<SoapWet?1-.62f*Smooth((u-SoapDips+.04f)/(SoapWet-SoapDips+.04f)):.38f+.62f*Smooth((u-SoapWet)/(SoapOut-SoapWet));
        }
        else{float u=t-last;mouth=0;lift=1-Smooth(u/.42f);round=1-Ease((u-.36f)/.22f);}
        float over=t-last,busy=Smooth(age/.55f)*(1-Smooth((over-SoapHome)/.45f));
        p.Arm=GymRest(p);
        // where the wand is: up out of the neck; its ring before the lips, its lid out to that hand's side
        var up=p.Grip.Axis(Z);var seat=p.World(new(0,0,ring));var from=seat+up*(full*p.Size*lift);var stands=Quaternion.Normalize(p.Grip.Turn*Rot(Z,round*1.5f*s));
        var ahead=a.Lips.Axis(Z);var lips=a.Lips.At+ahead*(.046f*size)-a.Lips.Axis(Y)*(.004f*size);var side=Vector3.Transform(X,f.Chest)*s;if(Vector3.Dot(side,a.Shoulder(Other(p.Side.Value))-a.Lips.At)<0)side=-side;
        var rod=Unit(side*.80f-Y*.42f+ahead*.42f,X);var face=ahead-rod*Vector3.Dot(ahead,rod);var held=Facing_(rod,Unit(face,Y));
        // (the ring's a ring: either way round)
        if(Quaternion.Dot(held,stands)<0)held=-held;var other=Quaternion.Normalize(held*Rot(Z,MathF.PI));if(MathF.Abs(Quaternion.Dot(other,stands))>MathF.Abs(Quaternion.Dot(held,stands)))held=other;
        var at=Vector3.Lerp(from,lips,mouth)+(Unit(ahead-up*Vector3.Dot(ahead,up),ahead)*.05f+up*.02f)*(size*2*mouth*(1-mouth));var turn=Quaternion.Slerp(stands,held,mouth);
        // (blown through: a little shake of the hand)
        at+=rod*(.0012f*blow*MathF.Sin(age*23));
        var back=Quaternion.Inverse(p.Grip.Turn);var own=Quaternion.Normalize(back*turn);Vector3 Local(Vector3 v)=>r.Anchor+Vector3.Transform(v-p.Grip.At,back)/p.Size;
        p.Wand=new(Local(at)-Vector3.Transform(new(0,0,ring),own),own,Vector3.One);p.WandOut=lift>.02f||mouth>0;p.Blows=blow;
        if(age>.10f&&over<SoapHome)
        {
            var grab=p.Wand.Apply(new(0,0,lid));var toward=f.Way(Vector3.Lerp(WandPalm[0],mouth>0?WandPalm[2]:WandPalm[1],mouth>0?mouth:lift));
            caps[(p.Owner,Other(p.Side.Value))]=new(p.Id,p.World(grab),-Vector3.Transform(Z,turn),toward,p.Size){Local=grab,How="wand",Open=Ease((over-SoapHome+.10f)/.10f)};
        }
        // (looked at as it's dipped; past it, ahead, as it's blown)
        Watches(p.Owner,Use.Blow,p.World(new(0,0,r.Wand[2])),.75f*busy*(1-mouth)*(1-.6f*blow));
        faces.Add(new(p.Owner,Use.Blow,.04f*blow,.92f*MathF.Max(blow,.35f*mouth),0,.30f*mouth*(1-blow),0,.10f*blow,.12f*busy*(1-blow),busy));
        if(over<SoapHome+.45f)return null;
        p.Blows=0;p.WandOut=false;return "complete";
    }
    /// <summary>Its up along that, its back (y) that way.</summary>
    static Quaternion Facing_(Vector3 up,Vector3 back){var x=Vector3.Cross(back,up);return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new(x.X,x.Y,x.Z,0,back.X,back.Y,back.Z,0,up.X,up.Y,up.Z,0,0,0,0,1)));}
    void SampleSoap(Prop p){if(p.Rig.Wand.Length==4)p.Parts[2]=p.Busy&&p.WandOut?p.Wand:p.Busy&&p.Wand.Scale.X>.5f?p.Wand:Part.Identity;}
}
