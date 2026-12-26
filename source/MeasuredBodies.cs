using System;

namespace GrabbySlappy;

/// <summary>What the measured bodies are told by the rest (Plugin.cs).</summary>
internal sealed class MeasuredTold {
    /// <summary>Whether bodies are measured at all (a setting), whether the plugin's on, and whether the code for it is ready.</summary>
    public Func<bool> Wanted = () => false, On = () => false, Ready = () => false;
    /// <summary>How somebody is tied to you: that decides who comes first.</summary>
    public Func<nint, MeasuredTie> Tied = _ => MeasuredTie.None;
    /// <summary>A player you could grab: measured as soon as you target them.</summary>
    public Func<nint, bool> MayGrab = _ => false;
    /// <summary>Whoever a shot could land on, or everyone in a DPS with you. Another array each time.</summary>
    public Func<nint[]> ShotAt = () => [];
    /// <summary>What they're called in the log.</summary>
    public Func<nint, Someone> Who = _ => default;
}

internal enum MeasuredTie { None, Held, Leashed }

internal static unsafe partial class MeasuredBodies {
    internal static MeasuredTold measuredTold = new();

    /// <summary>Before anybody's measured.</summary>
    internal static void UseMeasured(MeasuredTold told) => measuredTold = told;
}
