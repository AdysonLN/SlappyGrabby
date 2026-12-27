using System.Linq;
using Dalamud.Game.ClientState.Objects.Enums;
using static GrabbySlappy.Perf;

namespace GrabbySlappy;

/// <summary>What's going on while times are taken: what you're doing, and how much there is of everything.</summary>
internal sealed class PerfScene(Grabbing grabbing, GrabMesh grabMesh, HandPreview handPreview, Holds holds, Pairs pairs, Shafts shafts, Scene scene, Kissing kissing,
    Carrying carrying, Jets jets, KeptFluid keptFluid, Props props, Toybox toybox, DpsActors dpsActors) {
    internal PerfDoing Doing() {
        if(grabbing.PressedPart is { Grabbing: true }) {
            if(holds.ActingNow.Hands[0] is { Releasing: false } && holds.ActingNow.Hands[1] is { Releasing: false }) return PerfDoing.BothHands;
            return grabMesh.GrabSliding ? PerfDoing.Slide : PerfDoing.Grab;
        }
        if(grabMesh.GrabSliding) return PerfDoing.Slide;
        return handPreview.Showing ? PerfDoing.Preview : PerfDoing.Idle;
    }

    /// <param name="part">The props, toys and actors in the scene too: only the recorder asks for them.</param>
    internal PerfCounts Count(bool part) {
        int players = 0, pairsHere = 0, pairHands = 0;
        foreach(var obj in Objects) if(obj.ObjectKind == ObjectKind.Pc) players++;
        foreach(var remote in pairs.All) { if(remote.Owner == 0) continue; pairsHere++; if(remote.Hands[0] != null || remote.Hands[1] != null) pairHands++; }
        return new(players, pairsHere, pairHands, shafts.Tracked, scene.Stances.Count, kissing.Count, scene.Dps.Count, scene.Strokes.Count,
            carrying.CarryCount, scene.Carries.Count, SkinCount, Followed.Count, jets.MeasuredCount, keptFluid.Groups,
            part ? props.All.Count(i => !i.Going) : 0, part ? toybox.Now.Length : 0, part && Client.IsGPosing ? dpsActors.DpsPoseActors().Count : null);
    }
}
