using System.Numerics;
using static GrabbySlappy.Tests.Program;

namespace GrabbySlappy.Tests;

/// <summary>Where it was swept: remembered for as long as it says, however long somebody went on.</summary>
internal static class SweepCases {
    private static void Run() {
        Vector3 first = new(10, 0, 10), second = new(20, 0, 10);
        var swept = new SweptSpots(1f, 300, 4);
        swept.Add(first, 0);
        for(var t = 1.0; t < 61; t += 0.25) swept.Add(second, t);
        Check("a minute in one place: the one swept before isn't forgotten", swept.Here(first, 61) && swept.Here(second, 61) && swept.Count == 2, swept.Count);
        Check("...till its time is up, from the last time on", !swept.Here(first, 300) && swept.Here(second, 360) && !swept.Here(second, 361));
        Check("a metre round it, on that floor only", swept.Here(second + new Vector3(0.9f, 1, 0), 61) && !swept.Here(second + new Vector3(1.1f, 0, 0), 61) && !swept.Here(second + new Vector3(0, 2, 0), 61));

        swept = new(1f, 300, 4);
        for(var i = 0; i < 4; i++) swept.Add(new(i * 10, 0, 0), i);
        swept.Add(new(0, 0, 0), 4);
        swept.Add(new(90, 0, 0), 5);
        Check("too many places: the one swept longest ago goes", swept.Count == 4 && swept.Here(new(0, 0, 0), 6) && !swept.Here(new(10, 0, 0), 6) && swept.Here(new(90, 0, 0), 6));

        swept = new(1f, 300);
        for(var i = 0; i <= 100; i++) swept.Add(new(i * 0.03f, 0, 0), i);
        Check("moved on bit by bit: all the way remembered", swept.Here(new(0, 0, 0), 101) && swept.Here(new(3, 0, 0), 101));
    }
}
