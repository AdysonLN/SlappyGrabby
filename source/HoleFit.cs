using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

// A pussy / butthole opened to fit what's in it: the opening's own edge found on the skin (the points its two side
// bones carry), how far that stands off the way in measured as it's drawn, and the opening made bigger or smaller till
// that's how thick the shaft is there. In place of a guess from the shaft's bones' scales. Each screen measures by itself.
public sealed partial class Plugin {
    internal sealed class HoleFitted {
        public volatile float Radius;      // (how thick what's in it is, at the opening - m, half across; the bend's)
        public double Seen;                // (last in it)
        public volatile float Open;        // (how open it is of its own - 0..1; the bone update's)
        public volatile float Fit = 1f;    // (how much more or less than its setting it opens, to fit - the UI's)
        public double MeasuredAt;
        public float Half;                 // (the edge as last measured - m, half across)
    }
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(nint Actor, int Which), HoleFitted> holeFitted = ByAddress.Shared<(nint Actor, int Which), HoleFitted>(k => k.Actor);
    private readonly List<(Vector3 Model, Vector3 Normal, ZoneKind Kind)> holeFitSkin = new();
    private readonly List<SkinVertex> holeFitVerts = new();
    private readonly List<float> holeFitLeft = new(), holeFitRight = new();
    private double holeFitLogged;

    /// <summary>(The bend) how thick it is where it goes in - m, half across (0: not known).</summary>
    private void HoleFitNote(nint on, int which, float radius) {
        if(which is not (0 or 1) || !(radius > 0.002f) || !float.IsFinite(radius)) return;
        if(!holeFitted.TryGetValue((on, which), out var f)) {
            ByAddress.MakeRoom(holeFitted, 128, (on, which));
            holeFitted[(on, which)] = f = new HoleFitted { Radius = radius };
        }
        f.Radius += (radius - f.Radius) * 0.2f;
        f.Seen = clock.Elapsed.TotalSeconds;
    }

    /// <summary>(The bone update) how much more or less than set this one opens, to fit.</summary>
    private float HoleFitOf((nint Actor, int Which) key, float open) {
        if(!config.HolesFit || !holeFitted.TryGetValue(key, out var f)) return 1f;
        f.Open = open;
        return f.Fit;
    }

    /// <summary>(Every frame, UI) each opening in use: its edge measured on the skin, ten times a second - opened a
    /// little more where the shaft's thicker than it, a little less where it stands off it.</summary>
    private void UpdateHoleFits() {
        if(holeFitted.IsEmpty) return;
        var now = clock.Elapsed.TotalSeconds;
        foreach(var (key, f) in holeFitted) {
            if(now - f.Seen > 20 || !ObjectAlive(key.Actor)) { holeFitted.TryRemove(key, out _); continue; }
            if(!config.HolesFit) { f.Fit = 1f; continue; }
            if(now - f.Seen > 0.3 || f.Open < 0.85f || now - f.MeasuredAt < 0.1) continue;
            f.MeasuredAt = now;
            try {
                if(!HoleEdgeHalf(key.Actor, key.Which, out var half)) continue;
                f.Half = half;
                // (toward the shaft's own thickness there - a part of the way each time, so it settles, not hunts)
                var off = (f.Radius - half) / MathF.Max(f.Radius, 0.004f);
                f.Fit = Math.Clamp(f.Fit * Math.Clamp(1f + 0.45f * off, 0.88f, 1.15f), 0.5f, 2.2f);
                if(LoggingOn && now - holeFitLogged > 1) {
                    holeFitLogged = now;
                    Log.Warning(FormattableString.Invariant($"[hole fit] {(key.Which == 0 ? "pussy" : "anus")}: shaft {f.Radius * 200:0.0} cm across, opening {half * 200:0.0} cm - opens x{f.Fit:0.00} of its setting"));
                }
            } catch(Exception ex) { if(LoggingOn) Log.Warning($"[hole fit] {ex.Message}"); }
        }
    }

    /// <summary>How far the opening's edge stands off the way in, as drawn now (m): the skin its two side bones carry,
    /// near the spot - the nearest of each side, the two averaged. (Its body measured: its opening's sides as they were
    /// found there - MeasuredBody.cs.)</summary>
    private bool HoleEdgeHalf(nint actor, int which, out float half) {
        half = 0f;
        if(MeasuredOpening(actor, which, out var m) is { } opening && MeasuredBones(actor, m!, m!.Outfit!.Holes[which]) is { } bones && HoleLine(actor, which, out var from, out var into, out var big) &&
           opening.HalfWidth(bones, from, into) is > 0f and var wide) {
            half = wide * big;
            return float.IsFinite(half);
        }
        RequestSkin(actor);
        if(!skins.TryGetValue(actor, out var cloud) || !cloud.Done) return false;
        int left = cloud.BoneNames.IndexOf(which == 0 ? "iv_inshin_l" : "iv_koumon_l"), right = cloud.BoneNames.IndexOf(which == 0 ? "iv_inshin_r" : "iv_koumon_r");
        if(left < 0 || right < 0) return false;
        static float On(SkinVertex v, int bone) { var w = 0f; for(var k = 0; k < v.Bones.Length; k++) if(v.Bones[k] == bone) w += v.Weights[k]; return w; }
        if(!SkinNow(actor, cloud, holeFitSkin, which: holeFitVerts, keep: v => On(v, left) + On(v, right) >= 0.35f) || holeFitSkin.Count != holeFitVerts.Count) return false;
        if(!HoleLine(actor, which, out var at, out var along, out var size)) return false;
        holeFitLeft.Clear(); holeFitRight.Clear();
        for(var i = 0; i < holeFitSkin.Count; i++) {
            var rel = holeFitSkin[i].Model - at;
            var t = Vector3.Dot(rel, along);
            if(MathF.Abs(t) > 0.03f) continue;
            var radial = (rel - along * t).Length();
            if(radial > 0.07f) continue;
            (On(holeFitVerts[i], left) >= On(holeFitVerts[i], right) ? holeFitLeft : holeFitRight).Add(radial);
        }
        if(holeFitLeft.Count < 4 || holeFitRight.Count < 4) return false;
        holeFitLeft.Sort(); holeFitRight.Sort();
        half = (holeFitLeft[holeFitLeft.Count / 5] + holeFitRight[holeFitRight.Count / 5]) * 0.5f * size;
        return float.IsFinite(half);
    }

    /// <summary>The spot and the way in there, in its body's own space - and how big that body is.</summary>
    private bool HoleLine(nint actor, int which, out Vector3 at, out Vector3 along, out float size) {
        at = along = default;
        size = 1f;
        var hole = DpsHoleFor(actor, which);
        if(hole is not { Set: true } || !DpsHoleWorld(actor, which, hole, out var spot, out var way) || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var undo = Quaternion.Inverse(rootTurn);
        size = MathF.Max(rootScale.Y, 0.01f);
        at = Vector3.Transform(spot - rootAt, undo) / size;
        along = SafeNormal(Vector3.Transform(way, undo), Vector3.UnitY);
        return true;
    }
}
