#nullable disable
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;

namespace SlappyProps;

// What a firework does, from the moment its fuse is lit: which shot goes when, where to, what it opens into. All of it follows from its
// number, how it's set and how long it's been going - so it's the same show on every screen, and whoever comes in half way sees that half.
public enum FireStyle { Surprise, Peony, Chrysanthemum, Willow, Palm, Ring, Crackle, Strobe, Heart, Star, Saturn, Double, Crown, Glitter, Bouquet, Rainbow }   // (from Double on: put together out of the others. Only ever added to at the end)

/// <summary>One burst or stream of sparks, as the card's told of it (Fire.hlsl's Burst, row by row).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct FireEmitter
{
    public Vector3 At; public float Age;
    public Vector3 Axis; public float Kind;                     // (0 a burst, 1 a stream, 2 a comet's tail, 3 a shape, 4 a glow)
    public Vector3 Side; public float Own;
    public Vector3 First; public float Strong;
    public Vector3 Then; public float Turns;
    public float Speed,Drag,Falls,Unlike;
    public float Lasts,LastsUnlike,Tail,Thick;
    public float Twinkle,Many,Cone,Until;
    public float Pops,Glitter,Glow,Points;                      // (a shape: how many places, Cone which of Forms)
}
/// <summary>...its light on what's there.</summary>
public readonly record struct FireLight(Vector3 At,float Reach,Vector3 Tint);
/// <summary>Something to be heard: what, where, how loud (1: as made).</summary>
public readonly record struct FireSound(string What,Vector3 At,float Loud);

/// <summary>What a firework does once it's lit, worked out from how it's set: every shot, its sparks, its light, what's heard.</summary>
public sealed class FireShow
{
    /// <summary>One shot: when it goes up, how long it's on its way, where to (its tube's own way: z up), what it opens into.</summary>
    public readonly record struct Shot(float At,float Climbs,float High,Vector3 Way,FireStyle Style,Vector3 A,Vector3 B,float Wide,float Own,int Tube,bool Along=false);   // (Along: goes up in the one before it, only its burst's its own)

    public const float Fuse=3.2f;                               // (seconds from the flame to the first shot)
    public string Kind {get;private init;}
    public Shot[] Shots {get;private init;}=[];
    /// <summary>All over, the last spark out.</summary>
    public float Ends {get;private init;}
    /// <summary>When the last one's gone up: nothing left in it.</summary>
    public float Empty {get;private init;}

    // ---- colours: as light on light, so none of them dark
    public static readonly (string Name,Vector3 At)[] Hues=
    [
        ("Gold",new(1,.62f,.20f)),("Red",new(1,.17f,.12f)),("Green",new(.24f,1,.28f)),("Blue",new(.24f,.42f,1)),("Purple",new(.66f,.26f,1)),
        ("Pink",new(1,.32f,.66f)),("White",new(1,.95f,.86f)),("Turquoise",new(.14f,.95f,.86f)),("Orange",new(1,.42f,.10f)),
        ("Lime",new(.68f,1,.16f)),("Magenta",new(1,.16f,.90f)),("Ice blue",new(.55f,.82f,1)),("Lilac",new(.80f,.62f,1)),
    ];
    const int AnyHue=9;                                          // (what "any colour" picks from: as many as there always were, or it'd come out differently on an older plugin)
    public static readonly string[] Shows=["Mixed","Gold rain","Hearts","Crackle","Fans","Rainbow","Rings","Stars","Dahlias","Grand finale"];
    public static readonly FireStyle[] Rockets=[FireStyle.Surprise,FireStyle.Peony,FireStyle.Chrysanthemum,FireStyle.Willow,FireStyle.Palm,FireStyle.Ring,FireStyle.Saturn,FireStyle.Crackle,FireStyle.Strobe,FireStyle.Heart,FireStyle.Star,FireStyle.Double,FireStyle.Crown,FireStyle.Glitter,FireStyle.Bouquet,FireStyle.Rainbow];
    /// <summary>Which of the old ones it's most like.</summary>
    public static FireStyle Like(FireStyle s)=>s switch{FireStyle.Double or FireStyle.Rainbow=>FireStyle.Peony,FireStyle.Crown=>FireStyle.Willow,FireStyle.Glitter=>FireStyle.Chrysanthemum,FireStyle.Bouquet=>FireStyle.Palm,<=FireStyle.Saturn=>s,_=>FireStyle.Surprise};
    public static string NameOf(FireStyle s)=>s switch{FireStyle.Peony=>"Ball",FireStyle.Chrysanthemum=>"Dahlia",FireStyle.Willow=>"Gold rain",FireStyle.Palm=>"Palm",_=>s.ToString()};

    /// <summary>A number of its own for each, out of one: the same everywhere.</summary>
    struct Dice(int seed)
    {
        uint s=(uint)seed*2654435761u+0x9E3779B9u;
        public float Next(){s^=s<<13;s^=s>>17;s^=s<<5;return (s>>8)/16777216f;}
        public float Between(float a,float b)=>a+(b-a)*Next();
        public int Of(int n)=>Math.Min(n-1,(int)(Next()*n));
    }

    static readonly int[] Bow=[1,8,0,2,7,3,4,5];                 // (red to pink, as a rainbow has them)
    /// <param name="style">A rocket's: FireStyle. A battery's: which of Shows.</param>
    /// <param name="a">Its colours, 0 to 1. Null: a different one each time.</param>
    /// <param name="high">How high a rocket goes, metres.</param>
    /// <param name="broad">How big it opens, 1 as it comes. pace: how fast one follows the other. rounds: how many times over a battery does it.</param>
    public static FireShow Of(string kind,int style,Vector3? a,Vector3? b,float high,int seed,float broad=1,float pace=1,int rounds=1)
    {
        var d=new Dice(seed);
        Vector3 Hue()=>Hues[d.Of(AnyHue)].At;
        Vector3 A()=>a??Hue();Vector3 B(Vector3 not){if(b is {} set)return set;if(a!=null)return a.Value;for(int i=0;i<6;i++){var h=Hue();if(h!=not)return h;}return Hues[0].At;}
        FireStyle Any(){FireStyle[] some=[FireStyle.Peony,FireStyle.Chrysanthemum,FireStyle.Willow,FireStyle.Palm,FireStyle.Ring,FireStyle.Crackle,FireStyle.Strobe,FireStyle.Saturn,FireStyle.Peony,FireStyle.Chrysanthemum];return some[d.Of(some.Length)];}
        var shots=new List<Shot>();
        void Add(float at,float climbs,float up,Vector3 way,FireStyle s,Vector3 c,Vector3 e,float wide,int tube)=>shots.Add(new(at,climbs,up,Vector3.Normalize(way),s==FireStyle.Surprise?Any():s,c,e,wide,d.Between(1,50),tube));
        switch(kind)
        {
            case "rocket":
            {
                var c=A();var lean=new Vector3(d.Between(-.05f,.05f),d.Between(-.05f,.05f),1);
                Add(Fuse,.75f+high*.031f,high,lean,Like((FireStyle)style),c,B(c),4.2f+high*.23f,0);
                // (more than one in it: they go up together, the others open right after)
                var one=shots[0];void Then(FireStyle s,float after,float by,Vector3 c2,Vector3 e2)=>shots.Add(one with {Style=s,Climbs=one.Climbs+after,Wide=one.Wide*by,A=c2,B=e2,Along=true});
                switch((FireStyle)style)
                {
                    case FireStyle.Double:Then(FireStyle.Peony,.42f,.62f,one.B,one.A);break;
                    case FireStyle.Crown:Then(FireStyle.Ring,.10f,.95f,one.B,one.A);Then(FireStyle.Strobe,.55f,.45f,Hues[6].At,one.A);break;
                    case FireStyle.Glitter:Then(FireStyle.Strobe,.30f,1.15f,one.B,Hues[6].At);break;
                    case FireStyle.Bouquet:Then(FireStyle.Crackle,.35f,.70f,one.B,one.A);Then(FireStyle.Peony,.05f,.40f,one.B,one.B);break;
                    case FireStyle.Rainbow:for(int i=0;i<4;i++){var h=Hues[Bow[(i*2+seed)%Bow.Length]].At;Then(FireStyle.Peony,.12f+.13f*i,.82f-.17f*i,h,h);}break;
                }
                break;
            }
            case "cake":
            {
                float t=Fuse,up=high*.80f;int tube=0;
                int Tube()=>tube++;
                Vector3 Fan(float side)=>new(MathF.Sin(side),d.Between(-.03f,.03f),MathF.Cos(side));
                void Row(int n,float every,float spread,FireStyle s,float tall,float wide,bool one=true)
                {
                    var c=A();var e=B(c);
                    for(int i=0;i<n;i++){if(!one){c=A();e=B(c);}Add(t+i*every,.7f+tall*.030f,tall,Fan(n==1?d.Between(-.08f,.08f):spread*(2f*i/(n-1)-1)),s,c,e,wide,Tube());}
                    t+=(n-1)*every;
                }
                var gold=a??Hues[0].At;var white=Hues[6].At;
                void Gold(int n,float every,float spread,FireStyle s,float tall,float wide){for(int i=0;i<n;i++)Add(t+i*every,.7f+tall*.030f,tall,Fan(n==1?0:spread*(2f*i/(n-1)-1)),s,gold,b??white,wide,Tube());t+=(n-1)*every;}
                const float slow=1.3f;
                for(int round=0;round<rounds;round++){if(round>0)t+=1.1f*slow;
                switch(style)
                {
                    case 1:
                        Gold(3,1.0f,.16f,FireStyle.Willow,up*.80f,up*.24f);t+=1.2f*slow;Gold(5,.13f,.34f,FireStyle.Palm,up*.70f,up*.20f);t+=1.5f*slow;
                        Gold(4,.55f,.22f,FireStyle.Chrysanthemum,up*.85f,up*.24f);t+=1.2f*slow;Gold(5,.13f,-.34f,FireStyle.Palm,up*.70f,up*.20f);t+=1.6f*slow;
                        Gold(3,.7f,.14f,FireStyle.Willow,up,up*.27f);t+=1.1f*slow;Gold(5,.16f,.30f,FireStyle.Willow,up*1.05f,up*.31f);break;
                    case 2:
                        Row(3,.9f,.14f,FireStyle.Peony,up*.75f,up*.22f,false);t+=1.1f*slow;Row(1,0,0,FireStyle.Heart,up*.9f,up*.27f);t+=1.5f*slow;Row(5,.14f,.32f,FireStyle.Crackle,up*.7f,up*.17f);t+=1.4f*slow;
                        Row(2,.35f,.20f,FireStyle.Heart,up*.85f,up*.22f,false);t+=1.5f*slow;Row(5,.30f,.24f,FireStyle.Ring,up*.8f,up*.20f,false);t+=1.2f*slow;Row(3,.6f,.16f,FireStyle.Chrysanthemum,up*.9f,up*.24f,false);t+=1.0f*slow;
                        Row(3,.22f,.30f,FireStyle.Heart,up,up*.24f);t+=.25f*slow;Row(3,.2f,.18f,FireStyle.Peony,up*.8f,up*.23f,false);break;
                    case 3:
                        Row(4,.6f,.18f,FireStyle.Crackle,up*.8f,up*.23f,false);t+=.9f*slow;Row(5,.11f,.36f,FireStyle.Crackle,up*.65f,up*.18f);t+=1.2f*slow;Row(3,.7f,.14f,FireStyle.Strobe,up*.9f,up*.24f,false);t+=1.0f*slow;
                        Row(5,.11f,-.36f,FireStyle.Crackle,up*.65f,up*.18f);t+=1.2f*slow;Row(3,.5f,.16f,FireStyle.Chrysanthemum,up*.9f,up*.25f,false);t+=.9f*slow;Row(5,.17f,.28f,FireStyle.Crackle,up,up*.28f,false);break;
                    default:
                        Row(4,.85f,.14f,FireStyle.Surprise,up*.75f,up*.22f,false);t+=1.0f*slow;Row(5,.12f,.34f,FireStyle.Palm,up*.68f,up*.19f);t+=1.3f*slow;Row(3,.65f,.16f,FireStyle.Surprise,up*.85f,up*.24f,false);t+=.9f*slow;
                        Row(5,.12f,-.34f,FireStyle.Crackle,up*.68f,up*.19f);t+=1.2f*slow;Row(2,.5f,.12f,FireStyle.Saturn,up*.9f,up*.25f,false);t+=1.1f*slow;Row(6,.22f,.26f,FireStyle.Surprise,up,up*.27f,false);break;
                    case 4:
                        Row(7,.13f,.42f,FireStyle.Peony,up*.72f,up*.18f);t+=.35f*slow;Row(7,.13f,-.42f,FireStyle.Crackle,up*.72f,up*.17f);t+=1.3f*slow;Row(5,.015f,.40f,FireStyle.Palm,up*.85f,up*.22f);t+=1.8f*slow;
                        Row(7,.10f,.46f,FireStyle.Chrysanthemum,up*.8f,up*.20f);t+=.2f*slow;Row(7,.10f,-.46f,FireStyle.Strobe,up*.8f,up*.20f);t+=1.4f*slow;Row(5,.015f,.36f,FireStyle.Willow,up,up*.27f);break;
                    case 5:
                    {
                        void Bows(FireStyle s,float every,float spread,float tall,float wide){for(int i=0;i<Bow.Length;i++){var h=Hues[Bow[i]].At;Add(t+i*every,.7f+tall*.030f,tall,Fan(spread*(2f*i/(Bow.Length-1)-1)),s,h,h,wide,Tube());}t+=(Bow.Length-1)*every;}
                        Bows(FireStyle.Peony,.50f,.20f,up*.80f,up*.22f);t+=1.1f*slow;Bows(FireStyle.Ring,.09f,.44f,up*.70f,up*.17f);t+=1.4f*slow;Bows(FireStyle.Chrysanthemum,.14f,-.34f,up,up*.25f);break;
                    }
                    case 6:
                        Row(3,.8f,.16f,FireStyle.Ring,up*.8f,up*.24f,false);t+=1.0f*slow;Row(5,.13f,.36f,FireStyle.Ring,up*.68f,up*.18f);t+=1.3f*slow;Row(3,.6f,.20f,FireStyle.Saturn,up*.9f,up*.25f,false);t+=1.1f*slow;
                        Row(5,.13f,-.36f,FireStyle.Ring,up*.68f,up*.18f);t+=1.2f*slow;Row(6,.22f,.28f,FireStyle.Saturn,up,up*.26f,false);break;
                    case 7:
                        Row(3,.8f,.16f,FireStyle.Star,up*.8f,up*.23f,false);t+=1.1f*slow;Row(5,.13f,.34f,FireStyle.Strobe,up*.68f,up*.18f);t+=1.5f*slow;Row(2,.45f,.18f,FireStyle.Star,up*.9f,up*.25f,false);t+=1.2f*slow;
                        Row(5,.13f,-.34f,FireStyle.Crackle,up*.68f,up*.17f);t+=1.2f*slow;Row(5,.20f,.30f,FireStyle.Star,up,up*.24f,false);t+=.3f*slow;Row(3,.2f,.20f,FireStyle.Strobe,up*.85f,up*.23f,false);break;
                    case 8:
                        Row(4,.75f,.16f,FireStyle.Chrysanthemum,up*.85f,up*.26f,false);t+=1.2f*slow;Row(5,.14f,.34f,FireStyle.Peony,up*.68f,up*.19f);t+=1.2f*slow;Row(3,.55f,.20f,FireStyle.Chrysanthemum,up*.95f,up*.28f,false);t+=1.2f*slow;
                        Row(5,.14f,-.34f,FireStyle.Peony,up*.70f,up*.20f);t+=1.0f*slow;Row(6,.20f,.28f,FireStyle.Chrysanthemum,up,up*.29f,false);break;
                    case 9:
                        Row(3,.7f,.14f,FireStyle.Surprise,up*.8f,up*.23f,false);t+=.8f*slow;Row(5,.12f,.34f,FireStyle.Palm,up*.68f,up*.19f);t+=1.0f*slow;Row(6,.16f,.30f,FireStyle.Surprise,up*.85f,up*.22f,false);t+=.6f*slow;
                        Row(7,.09f,-.42f,FireStyle.Crackle,up*.66f,up*.17f);t+=.4f*slow;Row(8,.10f,.36f,FireStyle.Surprise,up*.9f,up*.24f,false);t+=.25f*slow;Row(7,.06f,.44f,FireStyle.Willow,up*1.05f,up*.30f);t+=.2f*slow;Row(9,.07f,-.40f,FireStyle.Surprise,up,up*.27f,false);break;
                }
                }
                break;
            }
        }
        if(broad!=1||pace!=1)for(int i=0;i<shots.Count;i++)shots[i]=shots[i] with {Wide=shots[i].Wide*broad,At=Fuse+(shots[i].At-Fuse)/pace};
        float ends=Fuse,empty=Fuse;
        foreach(var s in shots){ends=MathF.Max(ends,s.At+s.Climbs+Lasting(s.Style)+.3f);empty=MathF.Max(empty,s.At);}
        if(kind=="sparkler")ends=empty=float.PositiveInfinity;
        return new FireShow{Kind=kind,Shots=shots.ToArray(),Ends=ends,Empty=empty,};
    }

    static float Lasting(FireStyle s)=>s switch{FireStyle.Willow=>3.9f,FireStyle.Palm=>2.6f,FireStyle.Chrysanthemum=>2.4f,FireStyle.Crackle=>2.1f,FireStyle.Strobe=>2.9f,FireStyle.Heart or FireStyle.Star=>2.3f,_=>1.9f};

    /// <summary>What there's to see and hear of it now.</summary>
    /// <param name="age">Seconds since it was lit. was: as of the last frame - what's to be heard since is.</param>
    /// <param name="tube">Where a shot leaves, which way its tube points and which way that's right: by its number.</param>
    /// <param name="seen">Who looks (a shape's turned to whoever stands there: the same way for all, so by who lit it).</param>
    public void At(float age,float was,Func<int,(Vector3 At,Quaternion Turn)> tube,Vector3 shapesRight,List<FireEmitter> to,List<FireLight> lights,List<FireSound> sounds)
    {
        for(int i=0;i<Shots.Length;i++)
        {
            var s=Shots[i];float t=age-s.At;
            if(t<0||t>s.Climbs+Lasting(s.Style)+.4f)continue;
            var (from,turn)=tube(i);
            var way=Vector3.Transform(s.Way,turn);
            if(was<s.At&&!s.Along)sounds.Add(new(Kind=="rocket"?"rocket":"lift",from,1));
            var up=way;                                         // (straight on, and slower and slower)
            var top=from+up*s.High+Sideways(s,s.Climbs);         // (one that went along: where the other's got to)
            // on its way
            float tail=Kind=="rocket"?.75f:.5f;
            if(t<s.Climbs+tail&&!s.Along)
            {
                var hue=Kind=="rocket"?Hues[0].At:Vector3.Lerp(s.A,Hues[0].At,.5f);
                to.Add(new(){At=from,Age=t,Axis=up,Kind=2,Side=Bend(s),Own=s.Own,First=hue,Strong=.75f,Then=Hues[8].At,Turns=.5f,Speed=s.Climbs,Drag=3.2f,Falls=2.4f,Unlike=s.High,
                    Lasts=tail,LastsUnlike=.35f,Tail=.10f,Thick=.028f,Many=Kind=="rocket"?110:60,Until=s.Climbs,Cone=1,Glitter=.4f,Glow=2.2f});
                if(t<s.Climbs)
                {
                    var here=from+Climb(s,up,t);
                    to.Add(Glowing(here,.8f,Hues[0].At,1.1f));to.Add(Glowing(here,.18f,Vector3.One,1.6f));
                    lights.Add(new(here,9,Hues[0].At*.5f*Unit(1-t*.8f)));
                }
            }
            float o=t-s.Climbs;
            if(o<0)continue;
            if(was<s.At+s.Climbs)sounds.Add(new(s.Style==FireStyle.Crackle?"crackle":s.Style==FireStyle.Willow?"boom_long":"boom",top,MathF.Min(1.2f,.55f+s.Wide*.075f)));
            Open(s,top,o,shapesRight,to,lights);
        }
    }

    static float Unit(float x)=>Math.Clamp(x,0,1);
    static FireEmitter Glowing(Vector3 at,float wide,Vector3 tint,float strong)=>new(){At=at,Kind=4,Axis=Vector3.UnitY,First=tint,Strong=strong,Thick=wide,Many=1};
    static Vector3 Bend(Shot s){var (y,x)=MathF.SinCos(s.Own*7);return new Vector3(x,0,y)*(s.High*.05f);}
    static Vector3 Sideways(Shot s,float t){float u=Unit(t/s.Climbs);return Bend(s)*(MathF.Sin(u*9+s.Own)*u*.35f);}
    static Vector3 Climb(Shot s,Vector3 way,float t){float left=1-Unit(t/s.Climbs);return way*(s.High*(1-left*left))+Sideways(s,t);}

    void Open(Shot s,Vector3 at,float o,Vector3 right,List<FireEmitter> to,List<FireLight> lights)
    {
        // how far they get is how fast they leave over how much the air slows them
        FireEmitter E(float wide,float drag,float lasts,int many)=>new(){At=at,Age=o,Axis=Vector3.UnitY,Side=right,Own=s.Own,First=s.A,Strong=1.7f,Then=s.B,Turns=2,Speed=wide*drag,Drag=drag,Falls=2.6f,Unlike=.06f,
            Lasts=lasts,LastsUnlike=.14f,Tail=.16f,Thick=MathF.Max(.02f,s.Wide*.0072f),Many=many,Cone=-1,Until=1e9f,Glow=5.0f};
        float w=s.Wide;
        switch(s.Style)
        {
            case FireStyle.Peony:
                to.Add(E(w,2.3f,1.55f,150) with {Turns=s.B==s.A?2:.45f});
                to.Add(E(w*.48f,2.3f,1.25f,46) with {First=s.B,Own=s.Own+3});
                break;
            case FireStyle.Chrysanthemum:to.Add(E(w*1.1f,1.9f,2.0f,130) with {Tail=.70f,Glitter=.3f,Turns=s.B==s.A?2:.55f,Strong=1.5f,Falls=2.2f});break;
            case FireStyle.Willow:to.Add(E(w*1.05f,1.75f,3.4f,110) with {Tail=1.35f,Glitter=.6f,Falls=4.2f,Strong=1.35f,Glow=2.6f,LastsUnlike=.2f,Turns=.7f,Then=Vector3.Lerp(s.A,Hues[8].At,.5f)});break;
            case FireStyle.Palm:to.Add(E(w*1.15f,1.6f,2.2f,17) with {Tail=.85f,Glitter=.5f,Falls=4.6f,Thick=MathF.Max(.03f,w*.0135f),Unlike=.16f,Strong=1.7f,Glow=3});to.Add(E(w*.4f,2.6f,1.0f,34) with {First=s.B,Own=s.Own+2});break;
            case FireStyle.Ring:to.Add(E(w*1.1f,2.1f,1.7f,64) with {Kind=3,Points=64,Cone=0,Axis=Lean(s,right),Side=Sided(Lean(s,right),right),Unlike=.02f});to.Add(E(w*.36f,2.4f,1.3f,36) with {First=s.B,Own=s.Own+2});break;
            case FireStyle.Saturn:to.Add(E(w*.62f,2.3f,1.6f,90));to.Add(E(w*1.25f,2.1f,1.7f,64) with {Kind=3,Points=64,Cone=0,Axis=Lean(s,right),Side=Sided(Lean(s,right),right),First=s.B,Then=s.B,Unlike=.02f});break;
            case FireStyle.Crackle:to.Add(E(w,2.2f,1.75f,110) with {Pops=1.15f,Tail=.30f,Glitter=.4f,LastsUnlike=.18f,Strong=1.3f,Thick=MathF.Max(.018f,w*.0056f)});break;
            case FireStyle.Strobe:to.Add(E(w,2.4f,2.6f,96) with {Twinkle=1,Falls=1.8f,Tail=.06f,Turns=.3f,Then=Hues[6].At,LastsUnlike=.22f});break;
            case FireStyle.Heart or FireStyle.Star:
            {
                int n=Points(s.Style).Length;
                to.Add(E(w*1.05f,2.6f,2.0f,n) with {Kind=3,Points=n,Cone=s.Style==FireStyle.Heart?1:2,Axis=Vector3.Cross(right,Vector3.UnitY),Unlike=.012f,Falls=.75f,Tail=.14f,LastsUnlike=.10f,Glow=4.2f,Turns=.6f,Thick=MathF.Max(.02f,w*.0095f)});
                break;
            }
        }
        // it opening: a flash, and what's left of its light
        var mix=Vector3.Lerp(s.A,Vector3.One,.25f);
        float first=MathF.Exp(-o*9),on=MathF.Exp(-o*(s.Style==FireStyle.Willow?.75f:1.5f));
        if(first>.03f)to.Add(Glowing(at,w*.8f,Vector3.Lerp(s.A,Vector3.One,.6f),first*1.1f));
        if(on>.06f)to.Add(Glowing(at-Vector3.UnitY*(o*o*.5f),w*1.5f,mix,on*.24f));
        lights.Add(new(at,24+w*3.4f,mix*(first*.55f+on*.85f)));
    }
    // (a ring: tipped its own way, never seen quite from its edge by whoever it's for)
    static Vector3 Lean(Shot s,Vector3 right){var ahead=Vector3.Cross(right,Vector3.UnitY);return Vector3.Normalize(ahead*.55f+Vector3.UnitY*.75f+right*(.55f*MathF.Sin(s.Own*5)));}
    static Vector3 Sided(Vector3 axis,Vector3 right)=>Vector3.Normalize(right-axis*Vector3.Dot(right,axis));

    /// <summary>A sparkler's end, or a fuse: sparks off every way, a white heart, its light on whoever holds it.</summary>
    /// <param name="strong">1: burning well. moved: how fast it's being waved about.</param>
    public static void Sparkle(Vector3 tip,Vector3 moved,Vector3 tint,float strong,float time,float own,float size,List<FireEmitter> to,List<FireLight> lights,bool fuse=false)
    {
        if(strong<=.01f)return;
        float s=size*(fuse?.55f:1),beat=1+.14f*MathF.Sin(time*37+own)+.12f*MathF.Sin(time*61+own*2);
        to.Add(new(){At=tip,Age=time%600+2,Axis=Vector3.UnitY,Kind=1,Side=moved*.55f,Own=own%50,First=Vector3.Lerp(tint,Hues[0].At,.15f),Strong=1.5f*strong,Then=tint,Turns=.6f,Speed=(fuse?.9f:2.15f)*s,Drag=6.5f,Falls=2.2f,Unlike=.65f,
            Lasts=.25f,LastsUnlike=.55f,Tail=.045f,Thick=.0014f*s,Many=fuse?30:190,Cone=-1,Until=1e9f,Pops=fuse?0:.8f,Glow=2.6f});
        to.Add(Glowing(tip,.17f*s,Vector3.Lerp(tint,Hues[0].At,.3f),.42f*strong*beat));to.Add(Glowing(tip,.030f*s,Vector3.One,1.7f*strong*beat));
        if(!fuse)lights.Add(new(tip,2.6f*size,Vector3.Lerp(tint,Hues[0].At,.35f)*(.60f*strong*beat)));
    }

    // ---- shapes: so many places round their middle, a metre's the most they're off it
    static readonly Dictionary<FireStyle,Vector2[]> forms=new();
    /// <summary>All there are, by a shape's Cone.</summary>
    public static Vector2[] Form(int which)=>Points(which switch{1=>FireStyle.Heart,2=>FireStyle.Star,_=>FireStyle.Ring});
    public static Vector2[] Points(FireStyle style)
    {
        lock(forms)
        {
            if(forms.TryGetValue(style,out var had))return had;
            return forms[style]=style switch{FireStyle.Heart=>Along(64,u=>{float t=u*MathF.Tau;var (s,c)=MathF.SinCos(t);return new Vector2(16*s*s*s,13*c-5*MathF.Cos(2*t)-2*MathF.Cos(3*t)-MathF.Cos(4*t)+1.5f)/17;}),
                FireStyle.Star=>Along(70,u=>{float k=u*10;int i=(int)k;Vector2 P(int j){var (s,c)=MathF.SinCos(j*MathF.PI/5);return new Vector2(s,c)*(j%2==0?1:.42f);}return Vector2.Lerp(P(i),P(i+1),k-i);}),
                _=>Along(64,u=>{var (s,c)=MathF.SinCos(u*MathF.Tau);return new Vector2(c,s);})};
        }
    }
    // (evenly along a closed line)
    static Vector2[] Along(int n,Func<float,Vector2> line)
    {
        const int fine=800;var p=new Vector2[fine+1];var far=new float[fine+1];
        for(int i=0;i<=fine;i++){p[i]=line(Math.Min(i/(float)fine,.99999f));if(i>0)far[i]=far[i-1]+Vector2.Distance(p[i],p[i-1]);}
        var to=new Vector2[n];int k=0;
        for(int i=0;i<n;i++){float at=far[fine]*i/n;while(far[k+1]<at)k++;to[i]=Vector2.Lerp(p[k],p[k+1],(at-far[k])/MathF.Max(far[k+1]-far[k],1e-6f));}
        return to;
    }
}
