namespace GrabbySlappy;

public sealed partial class Plugin {
    internal PerfScope Time(string name) => perf.Time(name);
    internal void Phase(ref PerfScope scope, string name) => perf.Phase(ref scope, name);
}
