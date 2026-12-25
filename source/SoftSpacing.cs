using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// A shaft whose bones Customize+ moves apart keeps that shape soft (PR #95 by ginqueerjay). Customize+ moves each bone after us, by its whole offset,
// turned with the bone: on a shaft made shorter and bent, the bones bunched up or changed places. So the offsets go on here, before the shaft
// swings, as much shorter as it is, and what Customize+ is about to add is taken off again once everything's posed.

/// <summary>Your own Customize+ profile: how far it moves each of the shaft's bones. No game in here (tests/SoftSpacing).</summary>
/// <param name="version">Customize+'s, the first number of it (null: it isn't there).</param>
/// <param name="active">Which profile is on somebody, by their place in the game's list.</param>
/// <param name="text">A profile, as text.</param>
internal sealed class SoftProfile(string[] bones, Func<int?> version, Func<int, Guid?> active, Func<Guid, string?> text) {
    internal const float Farthest = 0.25f;                      // (m, model: an offset past it isn't gone by)
    private const int Known = 6;
    private const long LookEvery = 1000, ReadEvery = 5000;      // (ms: which one's on; its text again, changed in Customize+'s window)

    private volatile Vector3[]? moves;
    private volatile int shown = -1;
    private Guid? id;
    private long nextLook, nextRead;
    private bool posed;

    /// <summary>How far each bone's moved, in its own space. Null: it isn't, or that can't be gone by.</summary>
    internal Vector3[]? Moves => moves;
    /// <summary>Your place in the game's list, as you're seen: in GPose your copy's. -1: that one doesn't have the profile on.</summary>
    internal int Shown => shown;
    internal string Said { get; private set; } = "Looking for your Customize+ profile...";

    /// <summary>(Every frame of the windows.)</summary>
    /// <param name="self">Your place in the list (null: between areas - all stays as it was).</param>
    /// <param name="copy">In GPose: your copy's.</param>
    internal void Look(bool on, int? self, Func<int?>? copy, long now) {
        if(!on) { if(nextLook != 0) { Gone("Looking for your Customize+ profile..."); nextLook = 0; } return; }
        if(posed != (copy != null)) { posed = copy != null; nextLook = 0; }
        if(now < nextLook) return;
        nextLook = now + LookEvery;
        if(self is not { } me) return;
        try {
            if(version() is not { } its) { Gone("Customize+ isn't there."); return; }
            if(its != Known) { Gone("This version of Customize+ isn't known here yet."); return; }
            if(active(me) is not { } profile) { Gone("You have no Customize+ profile on."); return; }
            if(profile != id || now >= nextRead) {
                if(text(profile) is { } json) {
                    moves = Offsets(json, bones, out var said);
                    (Said, id, nextRead) = (said, profile, now + ReadEvery);
                } else if(profile != id) { Gone("Your Customize+ profile couldn't be read."); return; }
            }
            shown = copy == null ? me : copy() is { } there && active(there) == profile ? there : -1;
        } catch(Exception) { Gone("Your Customize+ profile couldn't be read."); }   // (Customize+ going, or something new in it)
    }

    private void Gone(string why) => (moves, shown, id, Said) = (null, -1, null, why);

    /// <summary>The bones' offsets out of a profile's text, each turned as Customize+ turns it: with the bone, its own turn on it already.</summary>
    internal static Vector3[]? Offsets(string json, string[] names, out string said) {
        said = "This profile doesn't move the bones of the shaft.";
        using var doc = JsonDocument.Parse(json);
        if(doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("Bones", out var bones) || bones.ValueKind != JsonValueKind.Object) return null;
        var moves = new Vector3[names.Length];
        var any = false;
        for(var i = 0; i < names.Length; i++) {
            if(!bones.TryGetProperty(names[i], out var bone) || bone.ValueKind != JsonValueKind.Object) continue;
            foreach(var handedOn in new[] { "PropagateTranslation", "PropagateRotation", "PropagateScale" })
                if(bone.TryGetProperty(handedOn, out var yes) && yes.ValueKind == JsonValueKind.True) { said = "Left as it is: this profile hands a shaft bone's changes on to the ones after it."; return null; }
            var by = Three(bone, "Translation");
            if(by == Vector3.Zero) continue;
            var turn = Three(bone, "Rotation") * (MathF.PI / 180f);
            if(!(by.Length() <= Farthest) || !float.IsFinite(turn.LengthSquared())) { said = "Left as it is: this profile moves a shaft bone too far."; return null; }
            // (it has yaw in X and pitch in Y)
            moves[i] = Vector3.Transform(by, Quaternion.CreateFromYawPitchRoll(turn.X, turn.Y, turn.Z));
            any = true;
        }
        if(any) said = "Your Customize+ spacing is kept.";
        return any ? moves : null;

        static Vector3 Three(JsonElement bone, string name) {
            if(!bone.TryGetProperty(name, out var of) || of.ValueKind != JsonValueKind.Object) return default;
            float One(string axis) => of.TryGetProperty(axis, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetSingle(out var f) ? f : 0f;
            return new(One("X"), One("Y"), One("Z"));
        }
    }
}

/// <summary>The offsets on the shafts of this frame: put on, and taken off again before Customize+ adds its own. Yours by your profile. Of a pair's
/// (its temporary one can't be asked for) it's measured: how far each bone was moved after us the frame before.</summary>
internal sealed unsafe class SoftSpacing(SoftProfile mine, string[] bones, SoftSpacing.PoseOf poseOf, Func<nint, Plugin.Body> bodyOf, Func<long> clock) {
    internal delegate hkaPose* PoseOf(nint actor);
    internal const long OffFor = 3000;             // (ms: not taken off in a frame - it was on twice, so it's left alone for a while)

    internal readonly SoftProfile Mine = mine;

    private sealed class On(nint actor, nint pose, nint skeleton, string? pair, int count) {
        internal readonly nint Actor = actor;
        internal readonly string? Pair = pair;     // (a pair's code. Null: yours)
        internal Vector3[]? Moves;                 // (this frame's)
        internal float Share;                      // (how much of them is on)
        internal readonly Vector3[] Before = new Vector3[count], Measured = new Vector3[count];
        internal readonly Quaternion[] Turns = new Quaternion[count];
        internal bool Left;                        // (Before and Turns are this frame's)
        internal int MeasuredIn = int.MinValue;    // (the frame Measured is of)

        internal bool Is(hkaPose* now) => now != null && (nint)now == pose && (nint)now->Skeleton == skeleton && now->ModelInSync != 0;
    }

    private readonly Dictionary<nint, On> kept = ByAddress.Map<On>();
    private readonly List<On> now = new();
    private long offTill;

    /// <summary>(The soft shaft, made shorter, before it swings) its offsets put on: <paramref name="its"/> yours, or as measured of a pair's.</summary>
    /// <param name="length">How long it is now, against hard.</param>
    /// <param name="eased">How soft: so much of them. Customize+'s own stay for the rest.</param>
    internal void Put(nint actor, hkaPose* pose, Vector3[]? its, string? pair, float length, float eased, int frame) {
        if(clock() < offTill || !float.IsFinite(eased)) return;
        if(!kept.TryGetValue(actor, out var on) || !on.Is(pose) || on.Pair != pair) kept[actor] = on = new(actor, (nint)pose, (nint)pose->Skeleton, pair, bones.Length);
        (on.Share, on.Left) = (0f, false);
        on.Moves = pair == null ? its : on.MeasuredIn == frame - 1 ? on.Measured : null;
        now.Add(on);
        if(on.Moves == null || !Joints(on, pose, null, on.Turns)) return;
        if(Carried(on.Moves, on.Turns, length) is not { } by) return;
        for(var i = 0; i < by.Length; i++) by[i] *= eased;
        Move(on, pose, by);
        on.Share = eased;
    }

    /// <summary>The offsets as they are on it straight, shorter by as much as it is: the first bone's whole, each one after it by how much further it goes
    /// than the one before. Swung from there on, the shape turns along. Null: too far.</summary>
    internal static Vector3[]? Carried(Vector3[] moves, Quaternion[] turns, float length) {
        var by = new Vector3[moves.Length];
        var last = by[0] = Vector3.Transform(moves[0], turns[0]);
        for(var i = 1; i < by.Length; i++) {
            var its = Vector3.Transform(moves[i], turns[i]);
            by[i] = by[i - 1] + (its - last) * length;
            if(!(by[i].Length() <= SoftProfile.Farthest)) return null;
            last = its;
        }
        return by;
    }

    /// <summary>(The bone update, all posed) what Customize+ is about to add to them taken off.</summary>
    internal void TakeOff() {
        foreach(var on in now) {
            var pose = poseOf(on.Actor);
            if(!on.Is(pose)) { on.Share = 0f; continue; }
            if(on.Share > 0f) {
                if(!Joints(on, pose, null, on.Turns)) continue;
                var by = new Vector3[bones.Length];
                for(var i = 0; i < by.Length; i++) by[i] = -Vector3.Transform(on.Moves![i], on.Turns[i]) * on.Share;
                Move(on, pose, by);
                on.Share = 0f;
            }
            if(on.Pair != null) on.Left = Joints(on, pose, on.Before, on.Turns);
        }
    }

    /// <summary>(Every plugin done) how far a pair's were moved, for the next frame.</summary>
    internal void AsDrawn(int frame) {
        foreach(var on in now) {
            if(!on.Left || poseOf(on.Actor) is var pose && !on.Is(pose)) continue;
            var at = new Vector3[bones.Length];
            if(!Joints(on, pose, at, null)) continue;
            var any = false;
            var sane = true;
            for(var i = 0; i < at.Length; i++) {
                var by = at[i] - on.Before[i];
                sane &= by.Length() <= SoftProfile.Farthest;
                any |= by.Length() > 1e-6f;
                on.Measured[i] = Vector3.Transform(by, Quaternion.Conjugate(on.Turns[i]));
            }
            if(any && sane) on.MeasuredIn = frame;
        }
        Over();
    }

    /// <summary>The frame's over, whatever failed in it: nothing's left for the next. Still on, never taken off: none for a while.</summary>
    internal void Over() {
        foreach(var on in now) if(on.Share > 0f) { on.Share = 0f; offTill = clock() + OffFor; }
        now.Clear();
    }

    private bool Joints(On on, hkaPose* pose, Vector3[]? places, Quaternion[]? turns) {
        var body = bodyOf(on.Actor);
        for(var i = 0; i < bones.Length; i++) {
            if(!Plugin.Read(pose, Plugin.BoneIndex(body, pose, bones[i]), out var at, out var turn) || !(turn.LengthSquared() is > 0.99f and < 1.01f)) return false;
            if(places != null) places[i] = at;
            if(turns != null) turns[i] = Quaternion.Normalize(turn);
        }
        return true;
    }

    private void Move(On on, hkaPose* pose, Vector3[] by) {
        var body = bodyOf(on.Actor);
        for(var i = 0; i < by.Length; i++) {
            var bone = Plugin.BoneAt(pose, Plugin.BoneIndex(body, pose, bones[i]), hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            bone->Translation.X += by[i].X; bone->Translation.Y += by[i].Y; bone->Translation.Z += by[i].Z;
        }
    }
}
