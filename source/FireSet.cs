using Ape.Posing;
#nullable disable
using GrabbySlappy;
using System;
using System.Collections.Generic;
using System.Numerics;

namespace SlappyProps;

/// <summary>How a firework's set: what it opens into (a battery: which show), its two colours (-1: a new one each time), how high (metres), its
/// own number - all that comes of it follows from that - and since when it's going (tenths of a second of the world's clock; 0: not told). How
/// big it opens and how fast a battery goes (hundredths), how many times over it does its show.</summary>
public readonly record struct FireSet(int Style,int A,int B,int High,int Seed,long Since,int Wide=100,int Pace=100,int Rounds=1)
{
    public static readonly FireSet Usual=new(0,-1,-1,24,1,0);
    public const int Lowest=10,Highest=120,Least=50,Most=200,MostRounds=4;
    public string Said()=>FormattableString.Invariant($"{(Style<=(int)FireStyle.Saturn?Style:(int)FireShow.Like((FireStyle)Style))}:{A}:{B}:{High}:{Seed}:{Since}");   // (a burst older ones don't know: the one that's most like it)
    /// <summary>What came later, for whoever knows of it: an older plugin shows it plain. Nothing: there's nothing to add.</summary>
    public string More()=>Style<=(int)FireStyle.Saturn&&Wide==100&&Pace==100&&Rounds==1?string.Empty:FormattableString.Invariant($"{Style}:{Wide}:{Pace}:{Rounds}");
    public FireSet With(string more)
    {
        var w=more.Split(':');if(w.Length<4)return this;Span<int> n=stackalloc int[4];for(int i=0;i<4;i++)if(!int.TryParse(w[i],System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out n[i]))return this;
        return this with {Style=Math.Clamp(n[0],0,31),Wide=Math.Clamp(n[1],Least,Most),Pace=Math.Clamp(n[2],Least,Most),Rounds=Math.Clamp(n[3],1,MostRounds)};
    }
    public static FireSet? Read(string said)
    {
        var w=said.Split(':');if(w.Length is not (6 or 7))return null;Span<long> n=stackalloc long[6];
        for(int i=0;i<6;i++)if(!long.TryParse(w[i],System.Globalization.NumberStyles.AllowLeadingSign,System.Globalization.CultureInfo.InvariantCulture,out n[i]))return null;
        return new((int)Math.Clamp(n[0],0,31),(int)Math.Clamp(n[1],-1,FireShow.Hues.Length-1),(int)Math.Clamp(n[2],-1,FireShow.Hues.Length-1),(int)Math.Clamp(n[3],3,Highest),(int)Math.Clamp(n[4],1,99999),Math.Clamp(n[5],0,Round-1));
    }
    /// <summary>The world's clock, tenths of a second, round and round (eleven days).</summary>
    public const long Round=10_000_000;
    public static long Now()=>Math.Max(1,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()/100%Round);
    /// <summary>How many seconds ago that was. Less than nothing: their clock's ahead.</summary>
    public static float Ago(long since,long now){long d=(now-since)%Round;if(d<-Round/2)d+=Round;if(d>Round/2)d-=Round;return d/10f;}
}
