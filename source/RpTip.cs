using System;
using System.Collections.Generic;
using System.Numerics;

using GrabbySlappy;

namespace SlappyProps;

// Drinking from a glass goes by how it's tipped, never by a clock: it's over far enough that what's left is at the lip, and what's
// left is what it still holds, held so. As it empties it has to go further, the head back with it for the last of it.
public sealed class DrinkTip
{
    const int N=48;
    const float D=MathF.PI/180;
    readonly float[] need=new float[N+1];                       // (how far over for its drink to be at the lip, that full: from empty to full)
    readonly float[] z,r;readonly float rim,wide,full;
    /// <summary>The last of it runs down the side: no more tipping than this, it comes by itself.</summary>
    public const float Drops=.05f;
    static readonly Dictionary<PropRig,DrinkTip> kept=new();
    public static DrinkTip Of(PropRig rig){lock(kept){if(!kept.TryGetValue(rig,out var t))kept[rig]=t=new(rig);return t;}}
    DrinkTip(PropRig rig)
    {
        z=Array.ConvertAll(rig.Inner,q=>q[0]);r=Array.ConvertAll(rig.Inner,q=>q[1]);(rim,wide)=(z[^1],r[^1]);
        full=Under(1e-3f,rig.MaxFill);
        for(int i=0;i<=N;i++)
        {
            float lo=0,hi=165*D,want=full*Math.Max(i/(float)N,.004f);
            // (what it still holds, tipped so: a plane through the lowest of its lip)
            for(int k=0;k<20;k++){float m=(lo+hi)/2;if(Under(m,MathF.Cos(m)*rim-MathF.Sin(m)*wide)>want)lo=m;else hi=m;}
            need[i]=(lo+hi)/2;
        }
    }
    float Under(float tilt,float level)
    {
        var (s,c)=MathF.SinCos(tilt);s=MathF.Max(s,1e-3f);float sum=0;
        for(int i=1;i<z.Length;i++)
        {
            float tall=z[i]-z[i-1];if(tall<=0)continue;
            float mid=(z[i]+z[i-1])/2,half=(r[i]+r[i-1])/2,q=Math.Clamp((level-c*mid)/s/half,-1,1);
            sum+=half*half*(MathF.PI/2+MathF.Asin(q)+q*MathF.Sqrt(1-q*q))*tall;
        }
        return sum;
    }
    /// <summary>How far over (radians) for that much of it to be just at the lip.</summary>
    public float Need(float fill)
    {
        float x=Math.Clamp(fill,0,1)*N;int i=Math.Min((int)x,N-1);return need[i]+(need[i+1]-need[i])*(x-i);
    }
    /// <summary>...and how much it still holds, that far over.</summary>
    public float Holds(float tilt)
    {
        if(tilt<=need[N])return 1;
        if(tilt>=need[0])return 0;
        int a=0,b=N;while(b-a>1){int m=(a+b)/2;if(need[m]>=tilt)a=m;else b=m;}
        return (a+(need[a]-tilt)/MathF.Max(need[a]-need[b],1e-6f))/N;
    }
}

// One go at a drink, from its lip being at yours to its leaving them: mouthful after mouthful, for as long as it's held on.
internal sealed class DrinkSips
{
    const float D=MathF.PI/180;
    readonly DrinkTip tip;readonly bool bottle;readonly float cap,straw;
    float from=float.NaN,take,into,stuck,down;bool ending,heard;
    /// <summary>How far over it's to be (radians, from straight up). Head: how far back with it.</summary>
    public float Tilt {get;private set;}
    public float Head {get;private set;}
    /// <summary>The mouthful that's swallowed now, ml, on the one frame it starts down (0: none): the throat's to do.</summary>
    public float Swallow {get;private set;}
    public bool Done {get;private set;}
    /// <summary>The last mouthful's taken: it's only to come level again and away.</summary>
    public bool Ending=>ending;
    /// <param name="straw">Drunk through one: how far over the glass is for that (0: from its lip).</param>
    public DrinkSips(PropRig rig,float capacityMl,float straw=0){tip=DrinkTip.Of(rig);bottle=rig.Cap.Length>0;cap=MathF.Max(capacityMl,1);this.straw=straw;}

    float At(float fill)=>tip.Need(MathF.Max(fill,DrinkTip.Drops));
    void Begin(float fill,float ml)
    {
        (from,into,stuck,heard)=(fill,0,0,false);take=MathF.Min(ml/cap,fill);
        // (a drop left over isn't another mouthful)
        if(fill-take<ml*.3f/cap)take=fill;
    }
    void Down(){if(heard)return;heard=true;Swallow=take*cap;}

    /// <param name="near">How near the lips it's come, 0 to 1.</param>
    /// <param name="tipped">How far over it really is, as last drawn: an arm's a moment behind what it's asked.</param>
    /// <param name="more">Another mouthful after this one: held on. Let go of, the one that's begun is still finished.</param>
    /// <param name="way">A mouthful, how long from one to the next, how long it runs for one, when it's swallowed.</param>
    /// <returns>How full it is now.</returns>
    internal float Step(float dt,float near,float tipped,float fill,bool more,RpGulp.Way way)
    {
        dt=Math.Clamp(dt,0,.1f);Swallow=0;
        if(straw>0)return Draw(dt,near,fill,more,way);
        float over=bottle?9*D:1.6f*D,least=bottle?78*D:0;
        if(near<.97f&&!ending)
        {
            // on its way: nothing's to run out before it's there
            float x=Math.Clamp((near-.25f)/.72f,0,1);x=x*x*(3-2*x);
            Tilt=MathF.Max(least,(At(fill)-7*D)*(.30f+.70f*x));Head=Back(Tilt)*x;from=float.NaN;return fill;
        }
        if(ending)
        {
            // level again before the lips let go
            down+=dt;Tilt=MathF.Max(0,At(fill)-(bottle?0:14*D)*MathF.Min(1,down/.16f));Head=Back(Tilt)*(1-MathF.Min(1,down/.5f));
            into+=dt;if(into>=way.Swallow)Down();
            Done=down>.2f&&heard;return fill;
        }
        if(float.IsNaN(from))Begin(fill,way.Ml);
        float u=Math.Clamp(into/way.Fills,0,1),goal=from-take*u*u*(3-2*u);
        if(u<1||fill>goal+.002f)
        {
            float holds=bottle?(tipped>=At(fill)-1*D?0:1):tip.Holds(tipped);
            // what's at the lip goes in: never more than it's over for - but the last of it, that runs down by itself
            if(fill<=DrinkTip.Drops+.001f&&tipped>At(0)-3*D)holds=0;
            fill=MathF.Min(fill,MathF.Max(holds,goal));
            // (it waits for the arm: the clock goes on only as the drink does)
            bool waits=fill>goal+(u>=1?.002f:.012f);stuck=waits?stuck+dt:0;
            if(!waits)into+=dt;else if(stuck>.9f){fill=MathF.Max(goal,fill-dt*MathF.Max(take,.04f)/way.Fills);into+=dt;}
            Tilt=MathF.Max(least,At(goal)+over+MathF.Min(stuck,.5f)*12*D);
            if(u>=1&&fill<=goal+.002f)fill=goal;
            if(!waits&&into>=way.Swallow)Down();
        }
        else
        {
            // had: it's off the lip a little meanwhile
            into+=dt;fill=goal;if(into>=way.Swallow)Down();
            float w=Math.Clamp((into-way.Fills)/MathF.Max(way.Every-way.Fills,.05f),0,1);
            if(goal<=.0005f||!more){ending=true;down=0;return goal;}
            Tilt=MathF.Max(least,At(goal)+over-(bottle?2:3.2f)*D*MathF.Sin(MathF.PI*w));
            if(w>=1){Down();Begin(goal,way.Ml);}
        }
        Head=Back(Tilt);
        return fill;
    }
    // Up a straw: the glass stays as it is and the head too, and it goes down as it's drawn.
    float Draw(float dt,float near,float fill,bool more,RpGulp.Way way)
    {
        Head=0;Tilt=straw*(.4f+.6f*Math.Clamp((near-.25f)/.72f,0,1));
        if(near<.97f&&!ending){from=float.NaN;return fill;}
        into+=dt;
        if(ending){down+=dt;if(into>=way.Swallow)Down();Done=down>.2f&&heard;return fill;}
        if(float.IsNaN(from))Begin(fill,way.Ml);
        float u=Math.Clamp(into/way.Fills,0,1);fill=MathF.Min(fill,from-take*u*u*(3-2*u));
        if(into>=way.Swallow)Down();
        if(u<1)return fill;
        if(from-take<=.0005f||!more){ending=true;down=0;return MathF.Max(from-take,0);}
        if(into>=way.Every){Down();Begin(from-take,way.Ml);}
        return fill;
    }
    /// <summary>The head with it: hardly for a full glass, well back for the last of one.</summary>
    static float Back(float tilt)=>Math.Clamp(.40f*(tilt-46*D),0,28*D);
}
