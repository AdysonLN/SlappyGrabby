using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Interface.Utility;
using SceneCamera = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Camera;
using SceneCameraManager = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CameraManager;
using SceneObject = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Object;

namespace GrabbySlappy;

// PR 96's side of Interaction.cs (its own version of what's changed there): see Arm96.cs.
public sealed partial class Plugin {
    /// <summary>The hand you're sliding over someone goes on over their hair, ears and tail too: on yourself, or once it's on a breast
    /// or the butt.</summary>
    private bool SlidesFree(nint actor) => press is { Grabbing: true, Touch: { Releasing: false } hold } && hold.Actor == actor && (hold.OwnBody || OnGlided(hold));
    private static bool OnGlided(HandHold hold) => hold.ClickedCloud is { } cloud && hold.SpotVertex >= 0 && hold.SpotVertex < cloud.Vertices.Count &&
        ZoneDef.GlidesOver(cloud.Vertices[hold.SpotVertex].Kind);

    /// <summary>Dragging a hand over the skin: it lands again at most ~12 times a second (landing works the skin out
    /// afresh - every frame was a big slowdown); the last spot is caught up with as soon as the mouse rests.</summary>
    private const double SlideEvery = 0.08;   // (s)
    /// <summary>The mouse moved since the resting hand was last slid (a hair: a hand on the mouse is never quite still). Held
    /// still, the skin under it moves as you breathe, and another bit of it - a hem, a strap, the edge of your waist - was
    /// nearest every few frames: the hand ran between them.</summary>
    private static bool SlideMoved(Press p, Vector2 mouse) => Vector2.Distance(p.SlidMouse, mouse) > 2 * UiScale;

    /// <summary>Holding on, not walking over: what's under the mouse only matters to a hand resting on the skin, to slide
    /// to - and that lands again at most every SlideEvery. Till then, and holding a part or a grip (the mouse itself
    /// drags those), nothing would use it: not looked for. The circles or skin dots shown, or the slide button
    /// held: looked for as ever. Looked for a little before the slide's due: the pick itself takes a moment.
    /// The mouse resting since: the hand stays on its spot - not looked for either.</summary>
    private bool PickIdle(Vector2 mouse, DateTime now) {
        if(press is not { Grabbing: true, Approaching: false } holding || config.ShowCircles || ShowSkin || slideDown) return false;
        return holding.Touch is not { Releasing: false } resting || (now - resting.SlidAt).TotalSeconds < SlideEvery - 0.003 || !SlideMoved(holding, mouse);
    }
}
