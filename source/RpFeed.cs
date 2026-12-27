using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using SlappyProps;

namespace GrabbySlappy;

// A puff or a drink out of your own hand: held to a pair's lips, and once they've said yes they have as much of it as you give them. Theirs
// alone to say: it's asked on their screen, they've had enough whenever they say so - and what's in it goes to their head, not yours.
/// <summary>Manages sharing, handing over, lighting, pouring into, and feeding RP props between paired players.</summary>
internal sealed partial class PropSharing {
    // ---- given
    private static bool RpFeedable(RpItem item) => item.From.Length == 0 && !item.P.Busy && !item.P.Placed && PropScene.Feeds(item.P);
}

/// <summary>Draws hover prompts, bubble actions, and consent choices for props offered to or from nearby pairs.</summary>
internal sealed partial class PropOffers {
    internal static string RpFeedWords(Prop p, string name) => p.Rig.Kind == "drink" ? $"Let {name} drink" : $"Give {name} a puff";
    internal static FontAwesomeIcon RpFeedSign(Prop p) => p.Rig.Kind == "drink" ? FontAwesomeIcon.WineGlass : FontAwesomeIcon.Smoking;
}

internal sealed partial class PropSharing {
    /// <summary>Nothing else that mouth's at, and nobody's carrying them.</summary>
    private bool RpMouthFree(nint who) => !activity.CarryMoved(who) && !faces.Busy(who);

    /// <summary>Held to their lips - up to them first, if they're further off.</summary>
    internal void RpFeed(RpItem held, nint who, bool hold = false) {
        propDoings.Say(string.Empty);
        if(props.Scene is not { } scene || SelfActor() is not { } me || held.P.Side is not { } with) return;
        if(!RpCanWith(who)) { propDoings.Say("They're not here."); return; }
        if(!RpMouthFree(who)) { propDoings.Say("They're busy."); return; }
        void Now() {
            if(!props.Has(held.P.Id) || !propHands.RpTrack(me.Address) || !propHands.RpTrack(who)) return;
            if(!scene.Feed(me.Address, held.P.Id, who, hold && ImGui.IsMouseDown(ImGuiMouseButton.Left))) { propDoings.Say(scene.Reason); return; }
            propDoings.Began(held);
            if(hold) propDoings.Press(held.P.Id);
        }
        if(propHands.RpTrack(me.Address) && propHands.RpTrack(who) && scene.FeedReach(held.P.Id, who) is { } spot) propDoings.RpUpTo(spot, RpSide(with), Now, spot); else Now();
    }

    /// <summary>Another sip, another puff: one of them, or for as long as the mouse is held down.</summary>
    internal void RpFeedMore(RpItem held, bool hold) {
        if(props.Scene?.Another(held.P.Id, hold) == true && hold) propDoings.Press(held.P.Id);
    }
}

internal sealed partial class PropOffers {
    /// <summary>(The bubble of what you're giving) what a click on it does, a held one.</summary>
    internal (string Name, string Hold, string Off, Action? Tap, Action? HoldOn)? BubbleFed(RpItem item) {
        if(propSharing.Feeding(item) is not { } fed) return null;
        var name = propSharing.RpFirstName((nint)fed.To);
        if(!fed.Yes) return ($"Asking {name}", string.Empty, string.Empty, () => { }, null);
        var drink = item.P.Rig.Kind == "drink";
        return (drink ? "Another sip" : "Another puff", drink ? "Hold: they keep drinking" : "Hold: a long one", string.Empty, () => propSharing.RpFeedMore(item, false), () => propSharing.RpFeedMore(item, true));
    }

    /// <summary>(The mouse on what you hold to somebody's lips) as with its bubble.</summary>
    private void RpFedHover(RpItem item) {
        if(propSharing.Feeding(item) is not { } fed) return;
        var drink = item.P.Rig.Kind == "drink";
        if(fed.Yes) PluginTip.Show(RpName(item.P.Type), null, (drink ? "Tip it" : "Another puff", "Hold LMB"), ("Enough", "RMB"));
        else PluginTip.Show(RpName(item.P.Type), $"Waiting for {propSharing.RpFirstName((nint)fed.To)} to say yes.", ("Never mind", "RMB"));
        if(ImGui.IsMouseClicked(ImGuiMouseButton.Left)) propSharing.RpFeedMore(item, true);
        else if(ImGui.IsMouseClicked(ImGuiMouseButton.Right)) propDoings.RpStopIt(item);
    }
}

internal sealed partial class PropSharing {
    // ---- had
    internal void RpYesPlease(RpItem item) {
        propDoings.Say(string.Empty);
        if(props.Scene is not { } scene || SelfActor() is not { } me) return;
        if(!scene.TakesIt(item.P.Id, me.Address)) { propDoings.Say(scene.Reason); return; }
        RpSayShare(item.Key, 3, 1.6);
    }
}

internal sealed partial class PropOffers {
    /// <summary>What a click on it does, for whoever it's held to.</summary>
    private RpTheirsAct RpFedAct(RpItem item, bool accepted) {
        var name = RpName(item.P.Type);
        return accepted ? new(name, string.Empty, new[] { ("Enough", "RMB") }, () => { }, null, () => propSharing.RpNoThanks(item))
            : new(name, string.Empty, new[] { (item.P.Rig.Kind == "drink" ? "Drink" : "Take a puff", "LMB"), ("No, thanks", "RMB") }, () => propSharing.RpYesPlease(item), null, () => propSharing.RpNoThanks(item));
    }
}

internal sealed partial class PropSharing {
    internal (long To, bool Yes)? Feeding(RpItem item) =>
        item.From.Length == 0 && props.Scene?.Fed(item.P.Id) is { } fed ? (fed.To, fed.Yes) : null;

    /// <summary>(The UI, every frame) what's held to your lips: as you've set it - asked, let, never. And nobody's given anything who's out, or busy with their mouth.</summary>
    private void RpFedStep(PropScene scene, nint me) {
        foreach(var item in props.All.ToArray()) {
            if(scene.Fed(item.P.Id) is not { } fed) { props.Exchanges.EndFeed(item.P.Id); continue; }
            if(RpAwayFrom((nint)fed.To) || !RpMouthFree((nint)fed.To)) { scene.NotNow(item.P.Id); if(fed.To == me) RpSayShare(item.Key, -1, 1.6); continue; }
            if(item.From.Length == 0 || fed.To != me || fed.Yes || consent.Feed is not { } yes || !props.Exchanges.FirstAnswer(item.P.Id)) continue;
            if(yes) RpYesPlease(item); else RpNoThanks(item);
        }
    }

    /// <summary>(Told by a pair) what they've begun is held to somebody's lips: how many so far, whether it goes on, how it's held.</summary>
    internal static void RpFedHears(PropScene scene, long id, in RpMoreSaid tells, bool held) { if(scene.FedTo(id) != 0) scene.FeedUpto(id, tells.Fed, held, tells.FedSo); }
}

internal sealed partial class PropOffers {
    private static readonly (string Name, string Tip)[] RpFedNames = {
        ("Ask me", "A button by what's held to your lips: yes, or no, thanks."),
        ("Just let them", "Any of your pairs can give you a sip or a puff. You stop it with a right click."),
        ("Never", "They're told no by themselves."),
    };
    /// <summary>(The settings) a drink or a puff out of a pair's hand.</summary>
    internal bool RpFedChoice() {
        var saves = false;
        ImGui.TextUnformatted("A sip or a puff from a pair's hand");
        var wide = (ImGui.GetContentRegionAvail().X - ImGui.GetStyle().ItemSpacing.X * 2) / 3;
        for(var k = 0; k < RpFedNames.Length; k++) {
            if(k > 0) ImGui.SameLine();
            if(Look.PanelChoice(RpFedNames[k].Name, wide, config.RpFed == k)) { config.RpFed = k; saves = true; }
            Look.PanelOutline(config.RpFed == k);
            if(ImGui.IsItemHovered()) PluginTip.Text(RpFedNames[k].Tip);
        }
        return saves;
    }
}

internal sealed partial class PropHands {
    // ---- which way a hand has it easiest there
    // (no hand to measure: the scene can still pick its usual way. A grip on its way: wait for it)
    internal bool RpFeedReady(Prop p) => p.Side is not { } hand || RpArmOf((nint)p.Owner, RpSide(hand)) is not { Form: { } form } arm || arm.Length < .01f
        || grips.Ready(RpOutHow(p), form, arm.HandLength * arm.WorldScale, p.Size, p.Rig.Anchor.Z);

    /// <summary>(The scene asks) how hard the hand that has it would have it there so, with that side of it that way - leant over to it, if it's
    /// further than the arm goes. (What the table of arms says at once: near enough to choose by.)</summary>
    internal (float Cost, Vector3 Wrist, Vector3 Fingers, Vector3 Palm)? RpStrain(Prop p, SlappyProps.Pose there, Vector3 way, bool rough) {
        if(p.Side is not { } hand || RpArmOf((nint)p.Owner, RpSide(hand)) is not { } arm || arm.Form == null || arm.Length < .01f || !Root((nint)p.Owner, out var rootAt, out var rootTurn, out var rootScale)) return null;
        var outward = RpSide(hand) == 0 ? 1f : -1f;
        var scale = MathF.Max(rootScale.Y, .05f);
        var frame = Quaternion.Normalize(rootTurn * arm.Heading);
        var back = Quaternion.Inverse(frame);
        Vector3 Own(Vector3 v) => PlacedHands.OwnSide(Vector3.Transform(v, back), outward);
        Vector3 World(Vector3 v) => Vector3.Transform(PlacedHands.OwnSide(v, outward), frame);
        var shoulder = rootAt + Vector3.Transform(arm.Shoulder * rootScale, rootTurn);
        var knuckles = arm.HandLength * scale;
        var toTable = HandPlace.Arm / (arm.Length * scale);
        if(grips.WhenReady(RpOutHow(p), arm.Form, knuckles, p.Size, p.Rig.Anchor.Z) is not { } hold) return null;
        var axis = SafeNormal(Own(there.Axis(hold.How.Barred ? Vector3.UnitX : Vector3.UnitZ)), Vector3.UnitY);
        var side = RpAcross(axis, Own(way), Vector3.UnitY);
        if(hold.How.Faces) { var across = Own(there.Axis(Vector3.UnitX)); side = Vector3.Dot(across, Own(way)) < 0 ? -across : across; }
        var grip = Own(there.At - shoulder);
        var (w, f, n) = hold.Hand(grip, axis, side, knuckles);
        // (as they'd be leant over to it: that much nearer)
        var far = w.Length();
        var lean = MathF.Max(0, far - .94f * arm.Length * scale);
        var from = far > 1e-4f ? w * (1 - lean / far) : w;
        // (from how the arm is now: it goes over to what's near that, as RpBringing has it)
        Span<float> q = stackalloc float[HandPlace.Joints];
        var now = RpArmAngles((nint)p.Owner, RpSide(hand), RpCarries(p));
        var goal = HandPlace.Goal(HandPlace.Shoulder + from * toTable, f, n);
        var fit = HandPlace.Guide.Hold(goal, now, .12f, q, rough);
        if(!fit.Found) return (float.MaxValue, shoulder + World(w), World(f), World(n));
        return (fit.Cost + MathF.Max(0, HandPlace.Guide.Folded(q, goal) - 30) + 60 * lean, shoulder + World(w), World(f), World(n));
    }
}
