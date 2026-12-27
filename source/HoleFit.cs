using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

// A pussy / butthole opened to fit what's in it: the opening's own edge found on the skin (the points its two side
// bones carry), how far that stands off the way in measured as it's drawn, and the opening made bigger or smaller till
// that's how thick the shaft is there. In place of a guess from the shaft's bones' scales. Each screen measures by itself.
/// <param name="on">Openings are made to fit (the settings).</param>
internal sealed class HoleFits(Func<bool> on, MeasuredSpots measuredSpots, HoleFits.SkinPoints skinNow) {
    /// <summary>Where the points of a body's skin that are to be kept are now, and which they are.</summary>
    internal delegate bool SkinPoints(nint actor, SkinCloud cloud, List<(Vector3 Model, Vector3 Normal, ZoneKind Kind)> output, List<SkinVertex> which, Func<SkinVertex, bool> keep);

    // (how much further than set it may open: the bones are moved that far, but grown only as far as MostGrown -
    // past it they ballooned)
    private const float Most = 4f;
    internal const float MostGrown = 2.2f;

    private sealed class HoleFitted {
        public volatile float Radius;      // (how thick what's in it is, at the opening - m, half across; the bend's)
        public double Seen;                // (last in it)
        public volatile float Open;        // (how open it is of its own - 0..1; the bone update's)
        public volatile float Fit = 1f;    // (how much more or less than its setting it opens, to fit - the UI's)
        public double MeasuredAt;
        public float Half;                 // (the edge as last measured - m, half across)
    }
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(nint Actor, int Which), HoleFitted> fitted = ByAddress.Shared<(nint Actor, int Which), HoleFitted>(k => k.Actor);
    private readonly List<(Vector3 Model, Vector3 Normal, ZoneKind Kind)> skin = new();
    private readonly List<SkinVertex> verts = new();
    private int left, right;
    private Func<SkinVertex, bool>? keepEdge;
    private Vector3[] edge = Array.Empty<Vector3>();
    private float[] widths = Array.Empty<float>();
    private double loggedAt;

    /// <summary>(The bend) how thick it is where it goes in - m, half across (0: not known).</summary>
    internal void Note(nint on, int which, float radius) {
        if(which is not (0 or 1) || !(radius > 0.002f) || !float.IsFinite(radius)) return;
        if(!fitted.TryGetValue((on, which), out var f)) {
            ByAddress.MakeRoom(fitted, 128, (on, which));
            fitted[(on, which)] = f = new HoleFitted { Radius = radius };
        }
        f.Radius += (radius - f.Radius) * 0.2f;
        f.Seen = clock.Elapsed.TotalSeconds;
    }

    /// <summary>(The bone update) how much more or less than set this one opens, to fit.</summary>
    internal float Of((nint Actor, int Which) key, float open) {
        if(!on() || !fitted.TryGetValue(key, out var f)) return 1f;
        f.Open = open;
        return f.Fit;
    }

    /// <summary>(Every frame, UI) each opening in use: its edge measured on the skin, ten times a second - opened a
    /// little more where the shaft's thicker than it, a little less where it stands off it.</summary>
    internal void Update() {
        if(fitted.IsEmpty) return;
        var now = clock.Elapsed.TotalSeconds;
        foreach(var (key, f) in fitted) {
            if(now - f.Seen > 20 || !Presence.Has(key.Actor)) { fitted.TryRemove(key, out _); continue; }
            if(!on()) { f.Fit = 1f; continue; }
            if(now - f.Seen > 0.3 || f.Open < 0.85f || now - f.MeasuredAt < 0.1) continue;
            f.MeasuredAt = now;
            try {
                if(!EdgeHalf(key.Actor, key.Which, out var half)) continue;
                f.Half = half;
                // (toward the shaft's own thickness there - a part of the way each time, so it settles, not hunts)
                f.Fit = HandSeat.CorrectWidth(f.Fit, half, f.Radius, 0.45f, new(0.88f, 1.15f), new(0.5f, Most), minimum: 0.004f);
                if(LoggingOn && now - loggedAt > 1) {
                    loggedAt = now;
                    Log.Trace("hole fit", $"{(key.Which == 0 ? "pussy" : "anus")}: shaft {f.Radius * 200:0.0} cm across, opening {half * 200:0.0} cm - opens x{f.Fit:0.00} of its setting");
                }
            } catch(Exception ex) { Log.Warning($"[hole fit] {ex}"); }
        }
    }

    /// <summary>How far the opening's edge stands off the way in, as drawn now (m): the skin its two side bones carry,
    /// near the spot - the nearest of each side, the two averaged. (Its body measured: its opening's sides as they were
    /// found there - MeasuredParts.cs.)</summary>
    private bool EdgeHalf(nint actor, int which, out float half) {
        half = 0f;
        if(MeasuredOpening(actor, which, out var m) is { } opening && MeasuredBones(actor, m!, m!.Outfit!.Holes[which]) is { } bones && measuredSpots.Line(actor, which, out var from, out var into, out var big) &&
           opening.HalfWidth(bones, from, into) is > 0f and var wide) {
            half = wide * big;
            return float.IsFinite(half);
        }
        RequestSkin(actor);
        if(Skin(actor) is not { } cloud) return false;
        left = cloud.BoneNames.IndexOf(which == 0 ? "iv_inshin_l" : "iv_koumon_l");
        right = cloud.BoneNames.IndexOf(which == 0 ? "iv_inshin_r" : "iv_koumon_r");
        if(left < 0 || right < 0) return false;
        static float On(SkinVertex v, int bone) { var w = 0f; for(var k = 0; k < v.Bones.Length; k++) if(v.Bones[k] == bone) w += v.Weights[k]; return w; }
        keepEdge ??= v => On(v, left) + On(v, right) >= 0.35f;
        if(!skinNow(actor, cloud, skin, verts, keepEdge) || skin.Count != verts.Count) return false;
        if(!measuredSpots.Line(actor, which, out var at, out var along, out var size)) return false;
        if(edge.Length < skin.Count) {
            edge = new Vector3[skin.Capacity];
            widths = new float[skin.Capacity];
        }
        // Keep the sides at opposite ends. Each gets the same say, however dense its skin.
        int leftCount = 0, rightStart = skin.Count;
        for(var i = 0; i < skin.Count; i++) {
            if(On(verts[i], left) >= On(verts[i], right)) edge[leftCount++] = skin[i].Model;
            else edge[--rightStart] = skin[i].Model;
        }
        bool Width(ReadOnlySpan<Vector3> side, out float width) => HandSeat.Band(side, at, along, 0.03f, 0.07f, 0.2f, widths, out width);
        if(!Width(edge.AsSpan(0, leftCount), out var leftHalf) || !Width(edge.AsSpan(rightStart, skin.Count - rightStart), out var rightHalf)) return false;
        half = (leftHalf + rightHalf) * 0.5f * size;
        return float.IsFinite(half);
    }
}
