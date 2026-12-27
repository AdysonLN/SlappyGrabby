using System;

namespace GrabbySlappy;

// Actor presets, as Plappy's partner presets: a name, and the Penumbra collection, Glamourer design and Customize+
// profile put on the actor spawned from it - each optional. These are what's saved of them.

/// <summary>A collection, design or profile a preset uses: its id and the name it had when picked.</summary>
public sealed class ActorLink {
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
}

/// <summary>A look for a spawned actor, as saved.</summary>
public sealed class ActorPreset {
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public ActorLink? Collection { get; set; }
    public ActorLink? Design { get; set; }
    public ActorLink? Profile { get; set; }
    internal ActorPreset Copy() => (ActorPreset)MemberwiseClone();
}

/// <summary>A collection assigned to a preset's name in Penumbra - which saves it: kept till it's taken back.</summary>
public sealed class ActorAssignment {
    public string Name { get; set; } = string.Empty;
    public ushort World { get; set; }
    public Guid? Previous { get; set; }   // (what was there before - empty: Penumbra's None; null: nothing)
    public Guid Assigned { get; set; }
}
