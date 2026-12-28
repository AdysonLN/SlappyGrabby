using System;
using System.Collections.Generic;
using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

/// <summary>The props there are and who's by them, as the effects are told of it: they ask nobody else.</summary>
/// <param name="Props">Which there are: where each is drawn, whether it's seen.</param>
/// <param name="LipsKnown">Whose lips are known.</param>
/// <param name="LipsOf">Where someone's are, and how big they are. Null: not known.</param>
/// <param name="Unseen">Too far off, or off the screen.</param>
/// <param name="Holder">Who has it at the lips: its owner, or who's given it.</param>
/// <param name="Hand">Someone's hand that holds something, by its side: the wrist, which way the fingers go. Null: it holds nothing.</param>
/// <param name="Hits">What's there of the world, from a spot that way, this far at most.</param>
internal sealed record PropsSeen(Props Props, Func<Dictionary<nint, (SlappyProps.Pose Lips, float Scale)>.KeyCollection> LipsKnown, Func<nint, (SlappyProps.Pose Lips, float Scale)?> LipsOf,
    Func<nint, bool> Unseen, Func<Prop, nint> Holder, Func<nint, int, (Vector3 Wrist, Vector3 Fingers)?> Hand, Func<Vector3, Vector3, float, (Vector3 At, Vector3 Normal)?> Hits) {
    /// <summary>A spot on a prop, its own axes', as it's drawn: the world's.</summary>
    internal static Vector3 On(RpItem item, Vector3 own) => item.DrawnAt + Vector3.Transform((own - item.P.Rig.Anchor) * item.P.Size, item.DrawnTurn);
}

/// <summary>The game's picture, for what's drawn in it.</summary>
/// <param name="GhostHostReady">May it be drawn there now. (ms)</param>
/// <param name="Drawn">It's drawn there at all.</param>
/// <param name="SmokeRests">The smoke couldn't be drawn a moment ago: tried again in a while. (And the next: the pours, the drunk screen.)</param>
/// <param name="View">The screen's size.</param>
internal sealed record PropPicture(Overlay Overlay, Func<long, PictureFor, bool> GhostHostReady, Func<bool> Drawn, Func<bool> SmokeRests, Func<bool> ScreenRests, Func<Vector2> View);

/// <summary>What props do beside being there: smoke, steam, flames, sparks and ash, soap bubbles, a pour, a camera's flash, what's heard of them.
/// Each has a class of its own; here's in what order they go, and what ends them.</summary>
/// <param name="smokes">Smoke's on (the settings).</param>
internal sealed class PropEffects(PropsSeen seen, PropPicture picture, SmokeAir air, PropFlash flash, PropSounds sounds, Func<bool> smokes) {
    private readonly PropSmoke smoke = new(seen, picture, air);
    private readonly PropSteam steam = new(air);
    private readonly PropSoap soap = new(seen, air, sounds);
    private readonly PropPours pours = new(seen, picture, air);
    /// <summary>What's let go of all at once: ash, sparks, glitter.</summary>
    internal readonly PropSparks Sparks = new(seen, air, smokes);

    private bool was;                                      // (smoke was on, the last time)

    /// <summary>Something's still in the air, or drawn.</summary>
    internal bool Any => air.Count > 0 || smoke.AnyBesides || pours.Any || picture.Overlay.Has(OverlayLayer.Smoke) || picture.Overlay.Has(OverlayLayer.Pour);

    /// <summary>What somebody else has in the air with it: drawn with the rest.</summary>
    internal void Also(Func<bool> any, Func<SmokePuff[], int, Vector3, int> drawn) => smoke.Also(any, drawn);
    /// <summary>One more puff, if smoke's on and there's room.</summary>
    internal void Puff(in SmokeAir.Puff puff) { if(smokes() && air.Room(200)) air.Add(puff); }
    /// <summary>The air's own time.</summary>
    internal float Time => air.Time;
    /// <summary>(Said every frame) something that goes on sounding there.</summary>
    internal void Sounds(long id, string name, Vector3 at, float loud, float far, nint source) => sounds.Goes(id, name, at, loud, far, source);

    /// <summary>(The bone update) a camera's flash, as the scene has it.</summary>
    internal void Flash(PropScene scene) => flash.Step(scene);
    /// <summary>(The bone update) what's heard of them.</summary>
    internal void Hear(PropScene scene) => sounds.Hear(scene);
    /// <summary>(The UI, every frame) what goes on sounding.</summary>
    internal void Loops() => sounds.Loops();

    /// <summary>(The bone update, the props where they are) all that's in the air a moment on.</summary>
    internal void Step(PropScene scene, float dt) {
        var on = smokes();
        if(!on && was) ClearSmoke();   // (a pour's no smoke: that stays)
        was = on;
        air.Step(dt, on ? seen : null);
        pours.Step(scene, dt);
        if(on) {
            smoke.Gone();
            steam.Gone(seen.Props);
            foreach(var item in seen.Props.All) {
                smoke.Step(item, dt);
                steam.Step(item, dt);
            }
            steam.Shared();
            soap.Step(dt);
            smoke.Breaths(scene, dt);
        }
        smoke.Draw(on, pours.Strips, soap);
    }

    /// <summary>Someone's gone.</summary>
    internal void Forget(nint who) {
        air.Forget(who);
        smoke.Forget(who);
    }

    /// <summary>All of it gone.</summary>
    internal void Clear() {
        flash.Clear();
        ClearSmoke();
        pours.Clear();
    }

    private void ClearSmoke() {
        air.Clear();
        smoke.Clear();
        steam.Clear();
        soap.Clear();
    }
}
