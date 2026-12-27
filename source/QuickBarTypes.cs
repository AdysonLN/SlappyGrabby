using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace GrabbySlappy;

// What a slot of the Quick Action Bar can hold. The bar, its settings and its picker know only these: a new thing to put on it
// is a new action from a source (QuickBarCatalog.cs), and nothing else changes.

/// <summary>Live availability state of a Quick Bar action slot: idle, active, waiting, needs target, or unavailable.</summary>
internal enum QuickState { Idle, On, Waiting, NeedsTarget, Unavailable }

/// <summary>How an action is right now - and why, when it can't be done (short, for its tooltip).</summary>
internal readonly record struct QuickNow(QuickState State, string? Why = null);

/// <summary>One thing that can be done. Id: kept in the settings, so never changed once it's out ("sign:Peace").
/// Now: read every frame it's shown - cheap, nothing made; what costs something is its source's Glance. Press: a click. Stop: Shift and a click - ended, put away
/// (null: Press does that itself, or there's nothing to end).</summary>
internal sealed record QuickAction(string Id, string Label, FontAwesomeIcon Icon, Vector4 Accent, Vector4 Fill, Func<QuickNow> Now, Action Press) {
    public Action? Stop { get; init; }
    public string? Tip { get; init; }
    /// <summary>What a click does right now, for the tooltip ("Puff"). None: its label.</summary>
    public Func<string>? PressName { get; init; }
    public string? StopName { get; init; }
    /// <summary>Shift and a right click, while it's on: something else it does (a smoke: into the lips and out). OtherName:
    /// what that is right now, for the tooltip - null: nothing at the moment.</summary>
    public Action? Other { get; init; }
    public Func<string?>? OtherName { get; init; }
    /// <summary>The keybind it has already, if any (as Keys.ComboLabel takes it).</summary>
    public Func<int>? Key { get; init; }
    /// <summary>A letter on its icon, where others have the same one.</summary>
    public string? Letter { get; init; }
    /// <summary>It's done to your target: the tooltip names them.</summary>
    public bool OnTarget { get; init; }
    /// <summary>What it's called in a log line, where its id says something you've written yourself: that isn't sent.</summary>
    public string? LogName { get; init; }
}

/// <summary>One group in the picker. Actions: asked for again whenever the picker opens (favourites come and go).
/// Find: one by its id, without making the whole list; null if it isn't this group's or isn't there (now).</summary>
internal sealed record QuickSource(string Name, FontAwesomeIcon Icon, Vector4 Accent, Func<IEnumerable<QuickAction>> Actions, Func<string, QuickAction?> Find) {
    /// <summary>What its actions' Now goes by that costs something to ask.</summary>
    public QuickGlance? Glance { get; init; }
    /// <summary>What to call one of its ids that isn't there (now). Null: not one of its own.</summary>
    public Func<string, string?>? NameOf { get; init; }
    /// <summary>Whether the picker has it now. Null: always.</summary>
    public Func<bool>? Listed { get; init; }
}

/// <summary>How things are, looked at ten times a second at most.</summary>
internal sealed class QuickGlance(Action look) {
    private double seenAt = double.NegativeInfinity;

    internal void Look() {
        var now = ImGui.GetTime();
        if(now - seenAt < .1) return;
        seenAt = now;
        look();
    }

    /// <summary>Something's been pressed: looked at again right after.</summary>
    internal void Again() => seenAt = double.NegativeInfinity;
}
