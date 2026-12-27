using System;
using System.Collections.Generic;

namespace GrabbySlappy;

/// <summary>Everything let go of at once: the let go key, /slappy stop, STOP ALL, turned off, logged out. Whoever has something of yours going on is
/// put on the list as the plugin's built (Plugin.cs), and lets go in that order, each on its own: one that fails doesn't keep the rest.</summary>
internal sealed class LetGoOfAll(Settings config, Keys keys) {
    private const double NotWalkingFor = 2;

    private readonly List<(string Name, Action Do)> owners = new();
    private bool keyWas;
    private DateTime notWalkingUntil;

    /// <summary>(Sent) how many times: at a new one pairs' hands on you let go, and their hold hands key, if it's on, goes off.</summary>
    internal int Count { get; private set; }

    /// <summary>Only just: not walking with anyone meanwhile.</summary>
    internal bool JustNow => DateTime.UtcNow < notWalkingUntil;

    internal void Add(string name, Action letGo) => owners.Add((name, letGo));

    internal void UpdateKey() {
        var down = config.LetGoKey != 0 && keys.Capturing == 0 && keys.Down(config.LetGoKey);
        var pressed = down && !keyWas;
        keyWas = down;
        if(pressed) Now("let go key");
    }

    internal void Now(string why) {
        foreach(var (name, letGo) in owners)
            try { letGo(); } catch(Exception ex) { Log.Warning(ex, $"[let go] '{new OurText(name)}' failed"); }
        Count++;
        notWalkingUntil = DateTime.UtcNow.AddSeconds(NotWalkingFor);
        Log.Event("let go", $"let go of everything ({new OurText(why)})");
    }
}
