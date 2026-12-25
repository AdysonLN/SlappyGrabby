using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

// What props are heard doing: a lighter struck and shut, smoke breathed out - in a man's breath or a softer one, by the body
// they've on (as it's drawn: Glamourer's, a pair's as they have it).
public sealed partial class Plugin {
    // (how loud, and how far from the camera there's anything of it: a breath only right by them, a lighter's clink across a table)
    private const float RpBreathLoud = .30f, RpBreathTo = 5, RpClinkLoud = .45f, RpClinkTo = 11;

    private void RpHear(PropScene scene) {
        foreach(var (actor, what, at) in scene.Sounds) {
            if(what is not ("strike" or "close" or "breath" or "match" or "torch" or "snip")) continue;   // (none of its own yet)
            var name = what switch { "strike" or "match" or "torch" => "rp_lighter_strike", "close" or "snip" => "rp_lighter_close", _ => DrawnFemale((nint)actor) ? "rp_exhale_soft" : "rp_exhale_male" };
            var breath = what == "breath";
            // (nobody looking at them: from where they are)
            var from = RpUnseen((nint)actor) && Root((nint)actor, out var stands, out _, out var tall) ? stands + Vector3.UnitY * (1.4f * tall.Y) : at;
            PlaySound(name, from, (breath ? RpBreathLoud : RpClinkLoud) * (.92f + .16f * rpAir.NextSingle()), far: breath ? RpBreathTo : RpClinkTo, source: (nint)actor);
        }
    }
}
