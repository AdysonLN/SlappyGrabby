#nullable disable
using System;
using System.Numerics;

namespace SlappyProps;

// Food, a bite at a time: out of the hand, or one after another out of a bag. And something to play on, with both hands.
public sealed partial class PropScene
{
    /// <summary>How often it's been bitten into, going by how much there is of it.</summary>
    internal static int Bitten(Prop p)=>p.Rig.Bites.Length-(int)MathF.Round(p.Fill*p.Rig.Bites.Length);

    // From one pair of directions to another: that one exactly there, the other as near as it goes.
    static Quaternion Onto(Vector3 way,Vector3 up,Vector3 toWay,Vector3 toUp)
    {
        static Quaternion Axes(Vector3 z,Vector3 y){z=Unit(z,Z);y=Unit(y-z*Vector3.Dot(y,z),MathF.Abs(z.Y)<.9f?Y:X);var x=Vector3.Cross(y,z);return Quaternion.CreateFromRotationMatrix(new(x.X,x.Y,x.Z,0,y.X,y.Y,y.Z,0,z.X,z.Y,z.Z,0,0,0,0,1));}
        return Quaternion.Normalize(Axes(toWay,toUp)*Quaternion.Inverse(Axes(way,up)));
    }

    internal static Quaternion OntoIt2(Vector3 top,Vector3 back)=>Aimed(top,back);
    internal static Quaternion BetweenIt(Vector3 way)=>Ape.Posing.TwoBone.Between(Z,way);
    /// <summary>Lying flat, its top up, its far end that way.</summary>
    internal static Quaternion OntoIt(Vector3 way)=>Onto(Z,-Y,way,Y);

    /// <summary>Held for a bite, down before them: its near end lowest, tipped back so far, its top ahead and a little in. (A left hand's)</summary>
    internal static Quaternion Ahead(float back,float in_)=>Rot(Y,-in_*MathF.PI/180)*Rot(X,-(90+back)*MathF.PI/180);

    // How a crisp's had out of its bag: from the side that hand comes from, its top (under the fingers) ahead of it
    const float BagLean=25,BagIn=20;
    internal static Quaternion InBag(float s){var (st,ct)=MathF.SinCos(BagLean*MathF.PI/180);var (sp,cp)=MathF.SinCos(BagIn*MathF.PI/180);return Onto(Z,-Y,new(-s*st*cp,-st*sp,-ct),new(-s*ct*cp,-ct*sp,st));}

    // Up to the mouth, shut on it, a moment there, back; how long till the next one
    const float BiteThere=.80f,BiteShut=.13f,BiteLeaves=.30f,BiteBack=.85f,Again=2.15f,FeedFor=.26f;
    string RunBite(Job j,ActorPose a,float age)
    {
        var p=j.P;var r=p.Rig;int all=r.Bites.Length;bool on=j.R.Action==Use.Eat;
        if(j.Bit<0){if(all==0||p.Fill<.001f)return "nothing left";j.Bit=j.Was_=Bitten(p);j.From=on?(BiteThere+BiteLeaves+Again)*MathF.Floor(age/(BiteThere+BiteLeaves+Again)):0;}   // (a pair's, come in late: at the bite they're at)
        float t=age-j.From;bool stop=age>=j.Hold,lick=j.Bit<r.Licks,last=j.Bit>=all-1;
        // (the hand: up, a moment there, back - or only as far as the chin, if there's another one to come)
        float Chewed=r.Small!=0?1.35f:2.5f;bool more=on&&!last&&!stop;float low=j.From>0?.52f:0,stays=lick?.75f:BiteLeaves;bool half=on&&!last&&(!stop||j.Hold-j.From>=BiteThere+stays);
        float near=t<BiteThere?low+(1-low)*Smooth(t/BiteThere):1-(half?.48f:1)*Smooth((t-BiteThere-stays)/BiteBack);
        if(j.Ends){near=j.Near*(1-Smooth((t-j.EndAt)/BiteBack));}
        else if(stop&&t<BiteThere-.05f){j.Ends=true;j.EndAt=t;j.Near=near;}
        else if(stop&&on&&t>=BiteThere+stays&&!last){j.Ends=true;j.EndAt=t;j.Near=near;}
        // where it's bitten into: that spot of it at the teeth, a little way in. From where it was before to this
        static Vector3 At(float[] b)=>new(b[0],b[1],b[2]);static Vector3 Way(float[] b)=>new(b[3],b[4],b[5]);
        float over=Smooth(t/BiteThere);var was=r.Bites[Math.Min(j.Was_,all-1)];var now=r.Bites[Math.Min(j.Bit,all-1)];
        var spot=Vector3.Lerp(At(was),At(now),over);var up=r.Up.Length==3?new Vector3(r.Up[0],r.Up[1],r.Up[2]):Z;
        float u=t-BiteThere,into=Ease((u+.10f)/.16f)*(1-Ease((u-BiteShut)/.12f)),tug=lick?0:Ease((u-BiteShut)/.10f)*(1-Ease((u-.32f)/.22f));
        var m=a.Lips;var lips=a.Seam!=default?a.Seam:m.At;float slides=lick?.010f*MathF.Sin(MathF.Min(MathF.Max(u,0),.75f)*8.4f):0;
        float feeds=r.Small!=0&&!lick&&(j.Heard&1)!=0?Ease((u-BiteShut)/FeedFor):0,left=MathF.Max(0,now[2]-p.Rig.Anchor.Z-.006f);
        float side=Sign(p.Side);var turn=m.Turn*(r.Comes.Length==2?Rot(Y,side*r.Comes[0]*MathF.PI/180)*Rot(X,r.Comes[1]*MathF.PI/180):Quaternion.Identity)*Quaternion.Slerp(Onto(Way(was),up,-Z,Y),Onto(Way(now),up,-Z,Y),over);
        var goal=AtSocket(p,spot,lips+m.Axis(Z)*((.006f-.017f*into+.022f*(r.Small!=0?0:tug)-left*feeds)*p.Size)+m.Axis(Y)*((slides-.002f)*p.Size),turn*Rot(X,-.10f*tug));
        Bring(p,goal,r.Small!=0?goal.Axis(-Y):null,Math.Clamp(near,0,1),false);
        // the teeth together: that much less of it
        if(u>=(lick?.55f:BiteShut)&&(j.Heard&1)==0&&!j.Ends)
        {
            j.Heard|=1;p.Fill=MathF.Max(0,MathF.Round(p.Fill*all-1)/all);if(p.Fill<.001f)p.Fill=0;if(!lick){p.Fell=0;p.BitAt=At(now);}
            heard.Add(new(p.Owner,lick?"lick":"bite",lips,p.Type));
            // (the last of it's in the mouth: nothing left to hold)
            if(p.Fill<=0&&r.Lasts==0)p.Spent=true;
        }
        if(p.Spent){bool goesIn=r.Small!=0&&u<BiteShut+FeedFor;p.Show=goesIn?1:0;p.HoldOpen=Ease((u-(r.Small!=0?BiteShut+FeedFor:.35f))/.2f);}
        // the mouth: open for it, shut on it, chewing - its corners up a little
        float open=lick?.42f*Ease((u+.30f)/.24f)*(1-Ease((u-.62f)/.16f)):Ease((u+.42f)/.30f)*(1-Ease((u-.02f)/.11f));float had=u-(lick?.75f:BiteShut);
        float ends=j.Ends?1-Smooth((t-j.EndAt)/BiteBack):1;float chew=lick||(j.Heard&1)==0?0:ends*Ease(had/.18f)*(1-Ease((had-(Chewed-.75f))/.30f));float jaw=.5f-.5f*MathF.Cos(MathF.Max(had,0)*10.2f);
        float down=lick||j.Ends?0:Ease((had-(Chewed-.60f))/.10f)*(1-Ease((had-(Chewed-.35f))/.15f));
        float show=MathF.Max(MathF.Max(open>0?Ease(open*4):0,chew),MathF.Max(down,lick?Ease((had+.2f)/.2f)*(1-Ease((had-.5f)/.4f)):0));
        if(show>.01f)faces.Add(new(p.Owner,Use.Bite,.80f*open+chew*(.03f+.17f*jaw),chew*(.10f+.16f*(1-jaw)),down,0,0,.16f*open+.10f*chew,.10f*chew+(lick?.18f*show:0),show));
        if(u<-.15f&&j.From==0)Watches(p.Owner,Use.Bite,p.Grip.At,.35f*Ease(t/.25f)*(1-Ease((u+.40f)/.25f)));
        // and on to the next
        if(j.Ends)return t-j.EndAt>=BiteBack?"complete":null;
        if(more&&u>=stays+Again-(lick?.9f:0)){j.Was_=j.Bit;j.Bit=Bitten(p);j.From=age;j.Heard=0;return null;}
        return !more&&u>=MathF.Max(stays+BiteBack,lick?1.2f:BiteShut+Chewed)?"complete":null;
    }

    // ---- to play on. Held up before them in both hands, looked at; what's on it runs by itself, and the hands go by that
    const float PlayUp=.95f,PlayTilt=40;
    internal static Quaternion Before(float tilt)=>new(0,MathF.Cos((90+tilt)*MathF.PI/360),MathF.Sin((90+tilt)*MathF.PI/360),0);   // (its front to whoever has it, its top leant away so far)
    string RunPlay(Job j,ActorPose a,float age)
    {
        var p=j.P;var r=p.Rig;var f=FrontOf(a,p.Side);bool stop=age>=j.Hold;float near=stop?MathF.Min(1,j.Hold/PlayUp)*(1-Smooth((age-j.Hold)/PlayUp)):Smooth(age/PlayUp);
        // (a big jump: it goes up with it a little)
        float hop=Runner.Hop(p.Played);bool one=Held(p.Owner,Other(p.Side.Value))!=null;float dt=j.Was>0?Math.Clamp((float)(clock-j.Was),0,.1f):0;j.Was=clock;
        // (a mug in the other hand: over to its own side, out of that one's way)
        j.Near=dt<=0?one?1:0:j.Near+((one?1:0)-j.Near)*(1-MathF.Exp(-5*dt));
        var at=f.At(new(.085f*j.Near,-.235f+.006f*hop,.315f));
        Bring(p,new(at,f.Turn(Before(PlayTilt)*Rot(Z,.05f*MathF.Sin(p.Played*.9f)*near))),f.Way(-X),near,false);
        p.Open=stop?1-Ease((age-j.Hold)/.25f):Ease((age-.55f)/.30f);
        if(p.Open>.9f&&!stop)p.Played+=dt;
        // (the other hand on its other side, if there's nothing in it)
        if(near>.05f&&!stop||stop&&age-j.Hold<.25f)
        {
            var other=Other(p.Side.Value);float s=-Sign(other);
            if(Held(p.Owner,other)==null&&HandTaken?.Invoke(p.Owner,other)!=true)
            {
                var side=new Vector3(s*r.HoldAt[0],r.HoldAt[1],r.Anchor.Z);
                caps[(p.Owner,other)]=new(p.Id,p.World(side),p.Grip.Axis(Z),p.Grip.Axis(X*-s),p.Size){Local=side,How="handle"};
            }
        }
        Hear(j,0,age-.6f,"play",p.Grip.At);
        Watches(p.Owner,Use.Play,p.World(new(0,r.Screen[3],r.Screen[4])),near);
        return stop&&age-j.Hold>=PlayUp?"complete":null;
    }

    /// <summary>What's on its screen: somebody running, things in the way, jumped over. All of it from how long it's been played.</summary>
    internal static class Runner
    {
        const float Speed=.066f,Every=.074f,Far=.104f,Cat=-.0415f,Airs=.62f,High=.0185f;
        static float Hash(int n){uint h=(uint)n*2654435761u;h^=h>>15;h*=0x2c1b3c6d;h^=h>>12;return (h&0xffff)/65535f;}
        /// <summary>The thing in the way that's so many along: where it is, which of the three it looks like. Null: none there.</summary>
        static (float X,int Look)? Thing(int n,float t)
        {
            if(n<1||Hash(n)<.22f)return null;
            return (Far+n*Every+(Hash(n+77)-.5f)*.020f-t*Speed,(int)(Hash(n+31)*2.999f));
        }
        static float Up(float x){float u=(x-Cat)/(Speed*Airs)+.5f;return u is >0 and <1?4*u*(1-u):0;}   // (over the middle of it at the top)
        internal static float Hop(float t){float h=0;int first=(int)((t*Speed-2*Far)/Every);for(int n=first;n<first+5;n++)if(Thing(n,t) is {} o)h=MathF.Max(h,Up(o.X));return h;}
        internal static void Pose(Prop p)
        {
            var b=p.Parts;var r=p.Rig;float t=p.Played;bool lit=p.Open>.35f;
            if(!lit){for(int i=2;i<10;i++)b[i]=Gone(default);b[15]=Gone(default);}
            else
            {
                Span<bool> had=stackalloc bool[3];float jump=0,coin=9;int first=(int)((t*Speed-2*Far)/Every);
                for(int n=first;n<first+5;n++)if(Thing(n,t) is {} o&&o.X is >-Far and <Far){jump=MathF.Max(jump,Up(o.X));if(!had[o.Look]){had[o.Look]=true;b[4+o.Look]=Part.Move(X*o.X);if(Hash(n+9)>.45f&&o.X>Cat+.003f)coin=o.X;}}
                for(int i=0;i<3;i++)if(!had[i])b[4+i]=Gone(default);
                b[15]=coin<9?Part.Move(new(coin,0,.0012f*MathF.Sin(t*6))):Gone(default);
                b[3]=Part.Move(Z*(jump>0?High*jump:.0011f*MathF.Abs(MathF.Sin(t*11))));
                float drift(float x,float by){float w=2*Far;return x-by-w*MathF.Floor((x-by+Far)/w);}
                b[7]=Part.Move(X*drift(.035f,t*Speed*.16f));b[8]=Part.Move(X*drift(-.055f,t*Speed*.27f));b[9]=Part.Move(X*-(t*Speed%.0170f));
            }
            // its sticks, a button, a trigger: as the thumbs would have them
            float hop=lit?Hop(t):0,push=lit?Ease(hop*3):0;
            Part Lean(float[] at,float x,float z){var pin=new Vector3(at[0],at[1],at[2]);return Part.Map(pin,pin,Rot(Z,x)*Rot(X,z),Vector3.One);}
            float o1=p.Open*(.20f+.06f*MathF.Sin(t*2.3f)),o2=p.Open*.10f*MathF.Sin(t*1.1f);
            b[10]=Lean(r.Sticks[0],o1,.05f*p.Open*MathF.Sin(t*3.1f));b[11]=Lean(r.Sticks[1],o2,p.Open*.08f*MathF.Sin(t*.7f));
            b[12]=Part.Move(Y*(.0020f*push));b[14]=Part.Move(new Vector3(0,.0010f,-.0014f)*(lit&&Hash((int)(t*.8f))>.7f?1:0));
        }
    }

    // ---- what of them moves
    /// <summary>What's in a bag or a tub, one leaf of it: down it goes as it's eaten.</summary>
    void Heaped(Prop p)
    {
        var r=p.Rig;int n=p.Count;foreach(var q in items.Values)if(q.Pack==p)n--;
        float to=r.Holds>0?Math.Clamp(n/(float)r.Holds,0,1):0;if(double.IsNaN(p.HeapAt)||p.HeapAt>clock||clock-p.HeapAt>1)p.HeapIs=to;else p.HeapIs+=(to-p.HeapIs)*(1-MathF.Exp(-(float)(clock-p.HeapAt)*7));p.HeapAt=clock;
        float u=p.HeapIs,s=1-u;var h=r.Heap;p.Parts[(int)h[0]]=n<=0?Gone(new(0,0,h[2])):Part.Map(new(0,0,h[1]),new(0,0,h[2]+(h[1]-h[2])*u),Quaternion.Identity,new(1+(h[3]-1)*s,1+(h[4]-1)*s,1));
    }
    void SampleSnack(Prop p)
    {
        var r=p.Rig;var b=p.Parts;
        switch(r.Kind)
        {
            case "food":
            {
                // (one whole mesh for each time it's been bitten: only that one)
                int all=r.Bites.Length,at=Math.Clamp(Bitten(p),0,all);
                if(r.Small==0)
                {
                    for(int i=0;i<=all;i++)if(i!=at||i==all&&r.Lasts==0)b[2+i]=Gone(r.Anchor);
                    for(int c=0;c<3;c++)
                    {
                        if(p.Fell<0){b[11+c]=Gone(r.Anchor);continue;}
                        float t=p.Fell;var out_=new Vector3((c-1)*.10f,(c==1?-.06f:.05f),.02f)*t;b[11+c]=new(p.BitAt+out_+Vector3.Transform(-Y*(4.9f*t*t/p.Size),Quaternion.Inverse(p.Grip.Turn)),Rot(X,t*(5+c)),new(1-.5f*t));
                    }
                }
                break;
            }
            case "bag":if(r.Heap.Length==5)Heaped(p);else Left(p,2);break;
            case "console":Runner.Pose(p);break;
        }
    }
}
