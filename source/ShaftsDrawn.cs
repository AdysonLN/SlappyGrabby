using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

/// <summary>How a shaft is drawn against how we leave it: how many times as long each stretch is, and how far each bone moves. Customize+ changes
/// the bones after us, so in the bone update a shaft made longer still has its model's length: what's kept off the legs, and where a hand holds it, was
/// worked out for that one (#113). Measured each frame for whoever's was asked for, and taken for the next frame: it's the same change whatever the pose.
/// No game in here: tests/ShaftsDrawn.</summary>
internal sealed class ShaftsDrawn {
    internal const float Least = 0.2f, Most = 5f, FarthestOff = 0.5f;   // (times as long; m, model: past it something else is wrong)
    private const float Ease = 0.25f;                                    // (each frame's measure: this much of the new one)

    internal sealed class Shaft {
        /// <summary>How many times as long each stretch is drawn (1: as we leave it, or not measured yet).</summary>
        internal readonly float[] Longer;
        internal readonly nint Actor;
        internal readonly int Chain;
        internal readonly object Rig;
        internal bool Asked;
        private readonly Vector3[] left, offsets;
        private readonly Quaternion[] leftTurns;
        private bool isLeft, measured, movedApart;

        internal Shaft(nint actor, int chain, object rig, int joints) {
            (Actor, Chain, Rig, left, Longer) = (actor, chain, rig, new Vector3[joints], new float[joints - 1]);
            leftTurns = new Quaternion[joints];
            offsets = new Vector3[joints];
            Array.Fill(Longer, 1f);
        }

        internal int Joints => left.Length;

        /// <summary>Where a hand finds the joints. On a bend, an offset turns with its own bone.</summary>
        internal void AsDrawn(Span<Vector3> joints, ReadOnlySpan<Quaternion> turns) {
            if(movedApart) {
                for(var k = 0; k < joints.Length; k++) joints[k] += Vector3.Transform(offsets[k], turns[k]);
                return;
            }
            var from = joints[0];
            joints[0] += Vector3.Transform(offsets[0], turns[0]);
            for(var k = 1; k < joints.Length; k++) {
                var stretch = joints[k] - from;
                from = joints[k];
                joints[k] = joints[k - 1] + stretch * Longer[k - 1];
            }
        }

        /// <summary>(The bone update's end) its joints as we leave them.</summary>
        internal void Leave(ReadOnlySpan<Vector3> joints, ReadOnlySpan<Quaternion> turns) {
            joints.CopyTo(left);
            turns.CopyTo(leftTurns);
            isLeft = true;
        }

        /// <summary>(After every plugin) its joints as drawn, the same frame.</summary>
        internal void Draw(ReadOnlySpan<Vector3> joints) {
            if(!isLeft) return;
            isLeft = false;
            foreach(var at in joints) if(!float.IsFinite(at.X + at.Y + at.Z)) return;
            var share = measured ? Ease : 1f;
            var sideways = false;
            var sane = true;
            for(var k = 0; k < Longer.Length; k++) {
                var was = Vector3.Distance(left[k], left[k + 1]);
                var now = Vector3.Distance(joints[k], joints[k + 1]) / was;
                if(!(was > 1e-4f) || !float.IsFinite(now)) { sane = false; continue; }
                Longer[k] += (Math.Clamp(now, Least, Most) - Longer[k]) * share;
                // (a scale alone keeps each stretch pointing the way it was posed)
                sane &= now is >= Least and <= Most;
                sideways |= Vector3.Distance(joints[k + 1] - joints[k], (left[k + 1] - left[k]) * now) > 1e-5f;
            }
            for(var k = 0; k < left.Length; k++) {
                var by = Vector3.Transform(joints[k] - left[k], Quaternion.Conjugate(leftTurns[k]));
                if(by.Length() <= FarthestOff) offsets[k] += (by - offsets[k]) * share;
                else sane = false;
            }
            movedApart = sideways && sane;
            measured = true;
        }

        internal void Over() => Asked = isLeft = false;
    }

    private readonly Dictionary<(nint Actor, int Chain), Shaft> shafts = ByAddress.Map<(nint Actor, int Chain), Shaft>(key => key.Actor);

    /// <summary>The shafts asked for this frame.</summary>
    internal readonly List<Shaft> Now = new();

    /// <summary>Somebody's shaft, to be measured at the end of this frame too. Another skeleton, or another number of joints: started over.</summary>
    internal Shaft Of(nint actor, int chain, object rig, int joints) {
        if(!shafts.TryGetValue((actor, chain), out var shaft) || shaft.Rig != rig || shaft.Joints != joints)
            shafts[(actor, chain)] = shaft = new(actor, chain, rig, joints);
        if(!shaft.Asked) { shaft.Asked = true; Now.Add(shaft); }
        return shaft;
    }

    /// <summary>The frame's over, or its measuring failed: asked for anew in the next.</summary>
    internal void Over() {
        foreach(var shaft in Now) shaft.Over();
        Now.Clear();
    }
}
