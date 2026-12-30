using System;
using System.Reflection;
using System.Threading.Tasks;

namespace GrabbySlappy;

// Apply the plugin's batch limit before APE copies the options for each new layout.
/// <summary>Solves and blends collision-free arm poses, skin holds, grasps, and elbow handles for hands and props.</summary>
internal sealed partial class Arms {
    internal static bool ArmFewCores() {
        try {
            if(typeof(Ape.ArmRig).Assembly.GetType("Ape.PointLayout")?.GetField("Half", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null) is not ParallelOptions on) return false;
            on.MaxDegreeOfParallelism = Background.BatchWorkers(Environment.ProcessorCount, layout: true);
            return true;
        } catch(Exception) { return false; }   // (another version of it: as it has it)
    }
}
