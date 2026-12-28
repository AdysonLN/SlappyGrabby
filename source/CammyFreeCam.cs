using System;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;

namespace GrabbySlappy;

// Cammy's free cam takes your movement keys for the camera - holding hands you'd be stuck. So taking someone's hand
// (or them yours) with Cammy's free cam on and not locked: it's switched off (its own "/cammy freecam"). Cammy's lock
// (its "cycle through enemies" key) leaves you free to walk, and is left alone.
/// <param name="time">Seconds.</param>
internal sealed class CammyFreeCam(Func<double> time) {
    private PropertyInfo? enabled;
    private FieldInfo? locked;
    private double lookedAt = double.NegativeInfinity, toggledAt = double.NegativeInfinity;
    private bool missing;

    /// <summary>On, and not locked (taking your movement keys). (Read from Cammy itself, if loaded.)</summary>
    private bool TakingKeys() {
        // (reloaded or updated: the one found is the old one, gone from the loaded but still in memory)
        if(enabled != null && time() - lookedAt >= 10) {
            lookedAt = time();
            if(!AssemblyLoadContext.All.Contains(AssemblyLoadContext.GetLoadContext(enabled.Module.Assembly))) (enabled, missing) = (null, false);
        }
        if(enabled == null) {
            // (looked for now and then - Cammy may load after us)
            if(missing && time() - lookedAt < 10) return false;
            lookedAt = time();
            var type = AssemblyLoadContext.All.SelectMany(c => c.Assemblies)
                .Where(a => a.GetName().Name == "Cammy").Select(a => a.GetType("Cammy.FreeCam")).FirstOrDefault(t => t != null);
            enabled = type?.GetProperty("Enabled", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            locked = type?.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                .FirstOrDefault(f => f.FieldType == typeof(bool) && f.Name.Contains("lock", StringComparison.OrdinalIgnoreCase));
            missing = enabled == null;
            if(enabled == null) return false;
            Log.Trace("cammy", $"found Cammy's free cam (lock: {(locked != null ? locked.Name : "not found")})");
        }
        try {
            if(enabled.GetValue(null) is not true) return false;
            return locked?.GetValue(null) is not true;
        } catch(Exception) { enabled = null; missing = true; return false; }
    }

    /// <summary>Every frame while you hold hands: off, if it takes your keys.</summary>
    internal void Off() {
        if(time() - toggledAt < 2 || !TakingKeys()) return;
        toggledAt = time();
        try {
            Commands.ProcessCommand("/cammy freecam");
            Say("[Slappy & Grabby] free cam off while holding hands");
            Log.Trace("cammy", "holding hands: Cammy's free cam switched off");
        } catch(Exception ex) { Log.Warning(ex, "Couldn't switch Cammy's free cam off."); }
    }
}
