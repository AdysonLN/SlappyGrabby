using System;
using System.Collections.Generic;
using System.Numerics;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

// A pair walking with you - their real character, not a copy: the game's own moving and turning of them is held on your
// screen (what the server says is kept aside, for when you let go), and they're placed and turned by us instead, with
// the walk we choose. Their mods, outfit changes (Mare), Customize+, idle poses, emotes, footsteps, targeting: all their
// own, as nothing stands in for them.
/// <param name="clock">Seconds.</param>
/// <param name="saysWhere">Where somebody says they really are. Null: they don't.</param>
/// <param name="led">Whether they're led still: nobody else is held.</param>
/// <param name="say">What happened, for the log.</param>
internal sealed class HeldPlayers(Func<double> clock, Func<nint, Vector3?> saysWhere, Func<nint, bool> led, Action<string> say) {
    private sealed class HeldOne {
        public Vector3 ServerAt;     // where the game would have put them (the server's) - eased back to as you let go
        public float Facing;         // how we turn them (held so, right up to drawing)
        public float ServerFacing;
    }
    internal unsafe delegate void SetPositionDelegate(GameObjectStruct* obj, float x, float y, float z);
    internal unsafe delegate void SetRotationDelegate(GameObjectStruct* obj, float value);
    private readonly GameHook<SetPositionDelegate> setPositionHook = new("set position");
    private readonly GameHook<SetRotationDelegate> setRotationHook = new("set rotation");
    private readonly Dictionary<nint, HeldOne> held = new();
    // (who's held is only changed on the frame's own thread. The game's set position / rotation ought to come on it too, and
    // Presence.OnThread tells when they don't. Till that has stayed quiet while somebody was held: under this lock, or the
    // dictionary could break mid-change and the game crash)
    private readonly object heldLock = new();
    private bool heldWriting;        // (our own placing / turning: let through)

    /// <summary>For as long as this is kept (using): it's us who place and turn the held ones, and that's let through.</summary>
    internal ByUs Placing() {
        heldWriting = true;
        return new(this);
    }
    internal readonly struct ByUs(HeldPlayers players) : IDisposable {
        public void Dispose() => players.heldWriting = false;
    }

    /// <summary>Held on your screen: placed by us.</summary>
    internal bool Holds(nint real) => held.ContainsKey(real);

    /// <summary>Where the game would have a held one: where the server says. Null: not held.</summary>
    internal Vector3? ServerSpot(nint real) {
        lock(heldLock) return held.TryGetValue(real, out var h) ? h.ServerAt : null;
    }

    /// <summary>Where a held one really is: what they say (sent while they follow), else what the game would have had. Null: not held.</summary>
    internal Vector3? TrueSpot(nint real) => ServerSpot(real) is { } server ? saysWhere(real) ?? server : null;

    /// <summary>Hold another player's real character on your screen (we place and turn them from now).</summary>
    internal unsafe bool HoldReal(nint real) {
        lock(heldLock) if(held.ContainsKey(real)) return true;
        if(!HoldHooksOn()) return false;   // (shown as a copy instead)
        var obj = (GameObjectStruct*)real;
        lock(heldLock) held[real] = new HeldOne { ServerAt = obj->Position, Facing = obj->Rotation, ServerFacing = obj->Rotation };
        say($"holding object {obj->ObjectIndex} - their real character, placed by us");
        return true;
    }

    /// <summary>Back to the game (once they've been eased back to where the server has them).</summary>
    private unsafe void LetGoReal(nint real) {
        HeldOne? h;
        lock(heldLock) if(!held.Remove(real, out h)) return;
        if(Presence.Has(real)) {
            var obj = (GameObjectStruct*)real;
            var to = saysWhere(real) ?? h.ServerAt;
            setPositionHook.Original?.Invoke(obj, to.X, to.Y, to.Z);
            setRotationHook.Original?.Invoke(obj, h.ServerFacing);
        }
        int left;
        lock(heldLock) left = held.Count;
        if(left == 0) { setPositionHook.Rest(); setRotationHook.Rest(); }
        say("let go of a held real character - the game has them again");
    }

    /// <summary>The hooks on set position / rotation, on while somebody's held: both, or neither.</summary>
    private unsafe bool HoldHooksOn() {
        var now = clock();
        // (0: not found as the game started, and it won't be later - said, not waited for)
        static nint Found(nint at) => at != 0 ? at : throw new InvalidOperationException("the game's function isn't known");
        if(setPositionHook.Ready(now, () => Found(GameObjectStruct.Addresses.SetPosition.Value), SetPositionDetour) &&
           setRotationHook.Ready(now, () => Found(GameObjectStruct.Addresses.SetRotation.Value), SetRotationDetour)) return true;
        setPositionHook.Rest();   // (nobody's held then: that takes both)
        return false;
    }

    // (the game's own thread: an error of ours here would crash the game - caught, and the game's own done instead. That one
    // not known: they stay where they are, till the game sets them again)
    private unsafe void SetPositionDetour(GameObjectStruct* obj, float x, float y, float z) {
        try {
            if(HeldSetPosition(obj, x, y, z)) return;
        } catch(Exception ex) { HookFailed("set position", ex); }
        setPositionHook.Original?.Invoke(obj, x, y, z);
    }

    private unsafe void SetRotationDetour(GameObjectStruct* obj, float value) {
        try {
            if(HeldSetRotation(obj, value)) return;
        } catch(Exception ex) { HookFailed("set rotation", ex); }
        setRotationHook.Original?.Invoke(obj, value);
    }

    private DateTime hookFailedSaidAt;

    /// <summary>One of our hooks on the game's own thread failed: said (once in a while), never passed on to the game.</summary>
    private void HookFailed(string which, Exception ex) {
        if((DateTime.UtcNow - hookFailedSaidAt).TotalSeconds < 10) return;
        hookFailedSaidAt = DateTime.UtcNow;
        Log.Error(ex, $"[hook] {new OurText(which)} failed - the game's own used instead");
    }

    /// <summary>The game's "set position": for one held, kept aside (unless it's us placing them).</summary>
    private unsafe bool HeldSetPosition(GameObjectStruct* obj, float x, float y, float z) {
        Presence.OnThread("set position");
        HeldOne? h;
        lock(heldLock) if(!held.TryGetValue((nint)obj, out h)) return false;
        if(heldWriting) return false;
        h.ServerAt = new Vector3(x, y, z);
        return true;
    }

    private unsafe bool HeldSetRotation(GameObjectStruct* obj, float value) {
        Presence.OnThread("set rotation");
        HeldOne? h;
        lock(heldLock) if(!held.TryGetValue((nint)obj, out h)) return false;
        if(heldWriting) { h.Facing = value; return false; }
        h.ServerFacing = value;
        return true;
    }

    /// <summary>Just before drawing: held ones turned as we turned them (the game writes facing straight, too).</summary>
    internal unsafe void HoldHeldFacing() {
        KeyValuePair<nint, HeldOne>[] now;
        lock(heldLock) { if(held.Count == 0) return; now = new KeyValuePair<nint, HeldOne>[held.Count]; ((ICollection<KeyValuePair<nint, HeldOne>>)held).CopyTo(now, 0); }
        foreach(var (real, h) in now) {
            if(!Presence.Has(real)) continue;   // (gone this frame - TidyHeld lets go of them on the UI's side)
            var obj = (GameObjectStruct*)real;
            if(obj->Rotation != h.Facing) obj->Rotation = h.Facing;
            var model = (FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Object*)obj->DrawObject;
            if(model != null) model->Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, h.Facing);
        }
    }

    /// <summary>Every frame: held ones gone (out of sight, zoned) dropped - and ones no longer led let go of.</summary>
    internal void TidyHeld() {
        if(held.Count == 0) return;
        List<nint>? gone = null;
        foreach(var real in held.Keys) if(!Presence.Has(real) || !led(real)) (gone ??= new()).Add(real);
        if(gone != null) foreach(var real in gone) LetGoReal(real);
    }

    internal void LetGoAllHeld() {
        foreach(var real in new List<nint>(held.Keys)) LetGoReal(real);
    }

    internal void DisposeHoldHooks() {
        LetGoAllHeld();
        try { setPositionHook.Off(); } finally { setRotationHook.Off(); }
    }
}
