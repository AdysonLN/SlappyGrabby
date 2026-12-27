using System;
using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

/// <summary>The grab key, and a click where a prop's to stand.</summary>
internal sealed class PlaceByGrab(Props props, PlacedProps placedProps, PropDoings propDoings, PropGhost propGhost, PropFaces propFaces, Grabbing grabbing, LeanView leanView, LeanPicker leanPicker,
    SurfaceLook surfaceLook, Overlay overlay) {
    /// <summary>When one was last shown there.</summary>
    internal long ShownAt { get; private set; }

    /// <summary>(The grab key held, nobody under the mouse) what's in a hand shown where it'd stand; that hand's button: put there. False: nothing of the kind.</summary>
    internal bool Place(Vector2 mouse) {
        if(props.Scene is not { } scene || placedProps.IsPlacing || propDoings.RpOnWay || SelfActor() is not { } me || !Root(me.Address, out var rootAt, out _, out _)) return false;
        RpItem? In(int side) => props.Has(me.Address, side) is { Lent: false, P: { Busy: false, Pack: null } } item && item.P.Rig.Kind is not ("rope" or "hose") ? item : null;
        var clicked = grabbing.HandClicked(1) ? 1 : grabbing.HandClicked(0) ? 0 : -1;
        var item = clicked >= 0 ? In(clicked) : In(1) ?? In(0);
        if(item == null) return false;
        leanView.Look(Environment.TickCount64);
        var p = item.P;
        var flat = surfaceLook.SpotFor(mouse, rootAt, p, false, out var spot, out var why);
        var near = Vector3.Distance(spot, rootAt) < PropScene.PutReach - .6f;
        if(!flat) { if(clicked >= 0) propDoings.Say(why); if(overlay.Has(OverlayLayer.Prop)) propGhost.Drop(); return clicked >= 0; }
        var toMe = rootAt - spot;
        var yaw = MathF.Atan2(toMe.X, toMe.Z) + PropScene.LaidBy(p);
        propGhost.Show(p, PropScene.Resting(p.Rig, p.Size, spot, PropScene.PutWay(p, yaw)), near);
        ShownAt = Environment.TickCount64;
        if(near) propFaces.Heads.LookAt(me.Address, spot, .25f);
        leanPicker.HideWish();
        if(clicked < 0) return true;
        if(!near) { propDoings.Say("Too far away. Step closer."); return true; }
        propDoings.Say(string.Empty);
        propDoings.RpUpTo(spot, clicked, () => { if(!scene.Place(me.Address, p.Id, spot, yaw)) propDoings.Say(scene.Reason); });
        return true;
    }
}
