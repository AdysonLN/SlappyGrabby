using System;
using System.Collections.Generic;
using System.Numerics;
using SlappyProps;
using DrawObject = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.DrawObject;

namespace GrabbySlappy;

// A camera's flash: a model of its own, a stand-in as the props are.
/// <param name="items">The props there are.</param>
/// <param name="rigs">What each kind is made of, once it's read.</param>
/// <param name="models">Where its model is, and its bones put.</param>
internal sealed class PropFlash(Dictionary<long, RpItem> items, Func<Dictionary<string, PropRig>?> rigs, PropFlash.Models models) {
    /// <param name="Of">Someone's: what's drawn for it. 0: nothing yet.</param>
    /// <param name="StandIn">Its stand-in's object.</param>
    /// <param name="Alive">They're still there.</param>
    internal sealed record Models(Func<nint, nint> Of, Func<nint, nint> StandIn, PutsBones PutBones, Func<nint, bool> Alive);
    internal delegate bool PutsBones(RpItem kept, nint model, nint stand, PropRig rig, Part[] parts, Vector3 grip, Quaternion turn, float size);

    private readonly Dictionary<nint, RpItem> stands = ByAddress.Map<RpItem>();   // (whose; what's kept of its bones)
    private readonly Part[] parts = new Part[16];

    internal void Clear() => stands.Clear();

    /// <summary>What the scene has going, shown.</summary>
    internal void Step(PropScene scene) {
        using var lent = Spare.Map(out Dictionary<nint, Effect> going);
        foreach(var effect in scene.Effects) if(effect.Key.Channel == "mesh" && scene.Props.TryGetValue(effect.Key.Item, out var prop) && prop.Owner != 0) going[(nint)prop.Owner] = effect;
        foreach(var item in items.Values) if((nint)item.P.Owner is var who && !stands.ContainsKey(who) && models.Of(who) != 0) stands[who] = new RpItem { P = null! };
        foreach(var (who, stand) in stands) {
            if(!models.Alive(who)) stands.Remove(who);
            else Show(who, stand, going.TryGetValue(who, out var effect) ? effect : null);
        }
    }

    private unsafe void Show(nint who, RpItem stand, Effect? effect) {
        var model = models.Of(who);
        if(model == 0) return;
        if(effect is { } e && rigs() is { } all && all.TryGetValue("rp_flash", out var rig) && rig.Sample(parts, e.AgeSeconds) &&
            models.PutBones(stand, model, models.StandIn(who), rig, parts, e.Cue.Position, e.Cue.Turn, e.Cue.Scale)) return;
        ((DrawObject*)model)->IsVisible = false;
    }
}
