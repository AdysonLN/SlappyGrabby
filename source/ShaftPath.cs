using System;
using System.Numerics;
using Ape.Posing;

namespace GrabbySlappy;

/// <summary>The line a shaft follows into a spot, and what becomes of what's too long for it: a body's, the test toy's, a pair's vibrator.</summary>
internal static class ShaftPath {
    internal const float DpsPastStop = 0.08f;   // (what's past the point keeps this much of its length: bunched up just behind it)
    internal const float DpsSmallest = 0.2f;    // (and a joint all the way past it shrinks to this)

    /// <summary>Bend this frame's joints and tip together, in model metres for a body or world metres for the test toy.
    /// Kept gives the fraction of each stretch left. Shrunk starts at one and follows only the squeeze past the stop.</summary>
    internal static bool Follow(in ShaftRoute way, Vector3[] at, Quaternion[] turn, ref Vector3 tipAt, float[] along, float tip, float[] shrunk, float[]? kept = null) {
        Span<Vector3> joints = stackalloc Vector3[at.Length + 1];
        Span<float> distance = stackalloc float[joints.Length];
        Span<float> held = stackalloc float[joints.Length];
        Span<float> mapped = stackalloc float[joints.Length];
        Span<float> retained = kept == null ? stackalloc float[at.Length] : kept.AsSpan();
        at.AsSpan().CopyTo(joints);
        joints[^1] = tipAt;
        along.AsSpan().CopyTo(distance);
        distance[^1] = along[^1] + tip;
        for(var i = 0; i < distance.Length; i++) {
            held[i] = way.Held(distance[i]);
            mapped[i] = way.Pushed(held[i]);
        }
        if(!PinSolver.FollowPath(way.Line, way.Round, distance, mapped, way.Weight, joints, turn, retained)) return false;
        joints[..^1].CopyTo(at);
        tipAt = joints[^1];
        for(var i = 0; i < at.Length; i++) {
            if(distance[i + 1] <= way.Room) continue;
            var before = held[i + 1] - held[i];
            var left = mapped[i + 1] - mapped[i];
            // A knot easing off can ask for more than the full length. The skin still thins past the stop.
            var span = distance[i + 1] - distance[i];
            if(retained[i] == 1 && (span < 1e-5f || left - span < 1e-6f)) continue;
            if(before > 1e-6f) shrunk[i] = Math.Clamp(left / before, DpsSmallest, 1f);
        }
        return true;
    }
}

/// <summary>The way a shaft goes into a spot by now.</summary>
/// <param name="Line">Its base, the spot, the point between and the point inside.</param>
/// <param name="Round">How far either side of it a corner is rounded off, at most.</param>
/// <param name="Far">How far it is to the spot.</param>
/// <param name="Room">As deep as it goes, from its base: the point between the spot and the inside point. What's past it is pushed into itself - only
/// that part: the joints past the point bunched up at it and shrunk away (the tip with them), the rest of the shaft left as it is.</param>
/// <param name="Weight">How far it's come round to all that, 0 to 1.</param>
/// <param name="Knot">A knot held at the opening: where it is along the shaft, how much it's held, how far it's crept in.</param>
internal readonly record struct ShaftRoute(Vector3[] Line, float Round, float Far, float Room, float Weight, (float At, float Hold, float Creep) Knot = default) {
    /// <summary>Where on the line what's this far along the shaft belongs, by how deep it goes...</summary>
    internal float Pushed(float s) => s <= Room ? s : s + (Room + (s - Room) * DpsPastStop - s) * Weight;
    /// <summary>...by a knot that's held: the shaft before it squeezed up...</summary>
    internal float Held(float s) {
        if(Knot.Hold <= 0f || Knot.At <= 1e-4f) return s;
        var held = Far + Knot.Creep;
        var mapped = s <= Knot.At ? s * held / Knot.At : s - Knot.At + held;
        return s + (mapped - s) * Knot.Hold;
    }
    /// <summary>...by both.</summary>
    internal float Placed(float s) => Pushed(Held(s));
}
