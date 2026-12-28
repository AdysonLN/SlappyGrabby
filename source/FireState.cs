#nullable disable
using GrabbySlappy;
using System.Numerics;

namespace SlappyProps;

/// <summary>What a firework or a sparkler is set to do, and what it's at.</summary>
internal sealed class FireState
{
    internal FireSet Set {get;private set;}=FireSet.Usual;
    internal double Ahead {get;private set;}                     // (how long it had been going when it was lit here: seconds)
    internal Vector3 Meets {get;private set;}                    // (a lighter brought to one: how much further that hand's to go, arm lengths)
    internal bool Drawing {get;private set;}                     // (a sparkler: what it draws in the air is to be left standing a while)
    FireShow does;FireSet doesOf;

    internal void Is(FireSet to)=>Set=to;
    /// <summary>A new one in it, else as it was.</summary>
    internal void Anew(int seed){Ahead=0;Set=Set with {Seed=seed,Since=0};}
    internal void HadGone(double seconds)=>Ahead=seconds;
    internal void Draws(bool on)=>Drawing=on;
    internal void MeetsAt(Vector3 off)=>Meets=off.Length()>.25f?Vector3.Normalize(off)*.25f:off;
    /// <summary>What it does once it's lit: the same for everyone, by how it's set.</summary>
    internal FireShow Show(PropRig rig)
    {
        var of=Set with {Since=0};if(does!=null&&doesOf==of)return does;
        Vector3? Hue(int i)=>i<0||i>=FireShow.Hues.Length?null:FireShow.Hues[i].At;
        doesOf=of;return does=FireShow.Of(rig.Fires,of.Style,Hue(of.A),Hue(of.B),of.High,of.Seed,of.Wide/100f,of.Pace/100f,of.Rounds);
    }
}
