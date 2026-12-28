using System;

namespace GrabbySlappy;

/// <summary>When what happens in a climax: a shaft's throbs, a body's waves (seconds from its start). Everybody who shows or sounds one goes by these.</summary>
internal static class ClimaxTimes {
    internal const double ClimaxLength = 4.2;
    internal static readonly double[] ClimaxPulses = { 0.3, 1.0, 1.68, 2.32, 2.95, 3.55 };   // (a little more time between the shots - each its own throb)
    internal static readonly float[] ClimaxPulseStrength = { 1f, 0.85f, 0.62f, 0.42f, 0.28f, 0.16f };
    internal const double ReceiverBuild = 0.9, ReceiverPeak = 4.2, ReceiverAfter = 3.0;
    internal const double SoloBuild = 9.0;                              // (building up)
    internal const double SoloCome = ReceiverBuild + ReceiverPeak;      // (coming: tensing, then the waves)
    internal const double SoloRest = 5.0, SoloBack = 2.5;               // (slow after - and back up to as it was)
    internal const double SoloLength = SoloBuild + SoloCome + SoloRest + SoloBack;
    internal const double ReceiverLength = ReceiverBuild + ReceiverPeak + ReceiverAfter;
    // (each wave's moment after the build - closer together at first, further apart as it goes)
    internal static readonly double[] ReceiverWaves = { 0.0, 0.45, 0.85, 1.3, 1.8, 2.35, 2.95, 3.6 };
    internal static readonly float[] ReceiverWaveStrength = { 1f, 0.95f, 0.85f, 0.75f, 0.62f, 0.5f, 0.38f, 0.26f };

    /// <summary>How strong the wave is now (0..1) - quick to hit, slower to let go - and how far through the waves.</summary>
    internal static float ReceiverWave(double since) {
        var most = 0f;
        for(var i = 0; i < ReceiverWaves.Length; i++) {
            var x = since - ReceiverWaves[i];
            if(x < 0 || x > 1.4) continue;
            // (a wave: rising over a sixth of a second, letting go slowly - a clench, not a twitch)
            var shape = x < 0.22 ? 0.5f - 0.5f * MathF.Cos(MathF.PI * (float)(x / 0.22)) : MathF.Exp(-(float)(x - 0.22) * 3.2f);
            most = MathF.Max(most, shape * ReceiverWaveStrength[i]);
        }
        return most;
    }
}
