using System;
using System.Reflection;
using System.Threading.Tasks;

namespace GrabbySlappy;

// APE works a body out while the game runs, on half of all the cores there are: sixteen at once on a big one, for a moment, each new
// body. A few do: hardly later, and nobody's game or machine feels it.
public sealed partial class Plugin {
    private const int ArmCoresMost = 4;

    internal static bool ArmFewCores() {
        try {
            if(typeof(Ape.ArmRig).Assembly.GetType("Ape.PointLayout")?.GetField("Half", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null) is not ParallelOptions on) return false;
            on.MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, ArmCoresMost);
            return true;
        } catch(Exception) { return false; }   // (another version of it: as it has it)
    }
}
