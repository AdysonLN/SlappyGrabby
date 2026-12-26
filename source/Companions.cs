using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using CharacterStruct = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

// NPCs and pairs walking in place of the real ones, on your screen.
internal sealed partial class Companions(OwnObjects ownObjects, Func<bool> throughTeleports, Func<nint, bool> localOne,
    Func<nint, bool> balloonFloatsOff, Companions.Callbacks lead) {
    internal delegate bool HandOn(nint actor, out int side, out int zone);

    internal sealed class Callbacks {
        internal required Func<ushort> SelfSwim { get; init; }
        internal required Func<ushort, bool> MovementTimeline { get; init; }
        internal required HandOn HeldByMe { get; init; }
        internal required Func<nint, (Vector3 At, float Facing, float Side, float Apart, bool Releasing)?> At { get; init; }
        internal required Action<nint, float> SetCopyLift { get; init; }
        internal required Action<nint, bool> ReleaseOriginal { get; init; }
        internal required Action<nint, nint, float?> LeadCopy { get; init; }
        internal required Action<nint, Vector3, float, (float Side, float Apart, int HandSide, int HandZone)> Arrived { get; init; }
        internal required Action<nint, nint> Moved { get; init; }
        internal required Action<nint, bool> Gone { get; init; }
    }

    internal void StopCopies() {
        travelling.Clear();
        while(npcClones.Count > 0) ForgetClone(npcClones[^1], true);
    }

    // An NPC you lead off is only drawn while you're near where it really is (the game drops it further away). So a
    // copy made on your side (its look as the game has it - vanilla, nothing to sync) takes over while you lead it:
    // the real one is hidden where it stands, the copy walks with you, and letting go puts the real one back.
    private sealed class NpcClone {
        public nint Original;
        public Own Own = Own.None;
        public nint Clone => Own.Address;
        public ushort Index => Own.Index;
        public uint EntityId, BaseId, Territory;
        public float Waited;
        public bool Drawn, Swapped;
        public NpcLook Look = new();
        public int Redraws;
        public Travel? Arriving;             // made after a teleport: coming in beside you, to be taken by the hand again
        public bool MadeInWater;             // made while you were swimming (diving / surfacing are teleports): the game keeps it a swimmer
        public bool Pair;                    // a copy of a synced player (their mods on it; the real one walks along hidden)
        public float Lift;                   // (a pair: how high the real one is drawn above where it stands - heels)
        public nint WatchedDraw;             // (a pair: the real one's draw object - a new one is Mare / Penumbra redrawing them)
        public NpcLook? WatchedLook;         // (their outfit / body as last carried over)
        public float ChangedFor = -1;        // (something of theirs changed this long ago: carried over once it's settled)
        public float LookCheck;
        public int RedrawStage;              // (the copy being drawn again: 1 = hidden this frame, drawn the next)
        public bool Shrunk;                  // (a pair's real one: shrunk to nothing at the copy's head - RealScale to put back)
        public float RealScale = 1f;
        public readonly DrawOffset Offset = new();
        public Vector3 HideLastHead;         // (the copy's head last frame - aimed where it'll be)
        public float RealSpeed;              // (how fast the hidden real one goes)
        public bool Silenced;                // (their walk swapped for the idle while they move - no footsteps from them)
        public ushort StandingBase;          // (their standing animation - idle pose - from before: started again after)
        public readonly LedOne Silence = new();
        public Vector3 HideLastReal;
    }

    /// <summary>A copy you were holding by the hand through a teleport: made again on the other side.</summary>
    private sealed class Travel {
        public NpcLook Look = new();
        public int HandSide, HandZone;
        public float Side, Apart;
        public float Settled;
        public float SettleTime = 1f;   // (out of the water: made again at once)
    }
    private readonly List<Travel> travelling = new();
    private bool wasSwimming;
    private readonly List<NpcClone> npcClones = new();
    private readonly HashSet<nint> cloneTried = ByAddress.Set();       // NPCs a copy was tried for while held (not again till let go)
    private string cloneNote = string.Empty;                 // (debug: what the copies last did)

    internal void CloneSay(string note) {
        cloneNote = note;
        Log.Information($"[NPC copy] {new OurText(note)}");
    }

    internal unsafe void StartClone(nint original, bool pair = false) {
        if(!ObjectAlive(original)) return;   // (all of them is copied)
        if(localOne(original)) return;   // (your test copy, an actor of yours: no copy of a copy)
        if(IsPetKind(original)) return;   // (a pet's data laid over a new battle character writes past its end - Humanized.cs)
        foreach(var c in npcClones)
            if(c.Original == original) {
                // (its copy floated off as a balloon let go of - taken in hand again: that one goes, a new one's made)
                if(!c.Pair && lead.At(c.Clone) is null && balloonFloatsOff(c.Clone)) { CloneSay($"copy #{c.Index} was floating off - a new one"); ForgetClone(c, true); break; }
                return;
            }
        if(!cloneTried.Add(original)) return;
        if(ownObjects.Make(out var clone, out var crowded) is not { } own) { CloneSay(crowded ?? "no free slot for a copy"); return; }
        var source = (CharacterStruct*)original;
        clone->CharacterSetup.CopyFromCharacter(source, CharacterSetupContainer.CopyFlags.Position | CharacterSetupContainer.CopyFlags.Name);
        // the look, as the game has it for the NPC (its model, body, gear, weapons) - set before it's first drawn
        var look = LookOf(source);
        ApplyLook(clone, look);
        var from = (GameObjectStruct*)original;
        var copy = (GameObjectStruct*)clone;
        copy->SetPosition(from->Position.X, from->Position.Y, from->Position.Z);
        copy->SetRotation(from->Rotation);
        var made = new NpcClone { Original = original, Own = own,
            EntityId = from->EntityId, BaseId = from->BaseId, Territory = Client.TerritoryType, Look = look, Pair = pair };
        if(pair) {
            // their mods (Penumbra - Mare's for them too) and their outfit (Glamourer): the copy is linked to them
            LinkCopy(copy->ObjectIndex, from->ObjectIndex);
            // how high they're drawn above where they stand (heels): the copy goes as high
            if(from->DrawObject != null && lead.SelfSwim() == 0) made.Lift = Math.Clamp(from->DrawObject->Object.Position.Y - from->Position.Y, -0.1f, 0.6f);
        }
        npcClones.Add(made);
        CloneSay($"copy #{own.Index} made (object {copy->ObjectIndex}, model {source->ModelContainer.ModelCharaId}, race {source->DrawData.CustomizeData.Race}{(pair ? $", a pair - lifted {made.Lift:0.00}" : "")})");
    }

    /// <summary>The copy's still there. (Somebody else in its slot: it's gone - it doesn't move.)</summary>
    private bool CloneAlive(NpcClone c) => c.Own.There;

    /// <summary>The real NPC is still there (the same one - not something else in its place).</summary>
    private unsafe bool OriginalAlive(NpcClone c) {
        foreach(var obj in Objects)
            if(obj.Address == c.Original) {
                var o = (GameObjectStruct*)c.Original;
                return o->EntityId == c.EntityId && o->BaseId == c.BaseId;
            }
        return false;
    }

    private NpcClone? CloneOf(nint actor) {
        foreach(var c in npcClones) if(c.Clone == actor) return c;
        return null;
    }

    internal bool IsCopy(nint actor) => CloneOf(actor) != null;
    internal bool IsNpcCopy(nint actor) => CloneOf(actor) is { Pair: false };
    internal bool FromTeleport(nint actor) => CloneOf(actor) is { Original: 0 };
    internal nint RealOf(nint copy) => CloneOf(copy)?.Original ?? 0;
    internal bool AnyCopies => npcClones.Count != 0;

    internal bool HasCopy(nint actor) {
        foreach(var c in npcClones) if(c.Original == actor) return true;
        return false;
    }

    // A leash can move over while the copy is being made. Carrying needs the one already shown.
    internal nint CopyOf(nint actor, bool swappedOnly) {
        foreach(var c in npcClones) if(c.Original == actor && (!swappedOnly || c.Swapped && c.Clone != 0)) return c.Clone;
        return 0;
    }

    internal bool CopyTried(nint actor) => cloneTried.Contains(actor);
    internal void RetryCopy(nint actor) => cloneTried.Remove(actor);
    internal void ClearCopyTries(HashSet<nint> holding, HashSet<nint> following) =>
        cloneTried.RemoveWhere(o => !holding.Contains(o) && !following.Contains(o));

    internal void AddLiveCopies(HashSet<nint> alive) {
        foreach(var c in npcClones) if(c.Swapped && CloneAlive(c)) alive.Add(c.Clone);
    }

    internal void ReleaseCopy(nint who) {
        // (a balloon let go of: its copy stays - floating off - and goes when that's over; else it goes now)
        if(CloneOf(who) is { Original: not 0 } c && !(!c.Pair && balloonFloatsOff(who))) ForgetClone(c);   // (one from a teleport stays, standing)
    }

    internal void DrawCopyDebug(Dalamud.Bindings.ImGui.ImDrawListPtr draw) {
        if(cloneNote.Length > 0 || npcClones.Count > 0 || travelling.Count > 0) {
            var vp = Dalamud.Bindings.ImGui.ImGui.GetMainViewport();
            draw.AddText(vp.Pos + new Vector2(20, vp.Size.Y * 0.35f), 0xFF66FFFF,
                $"NPC copies: {npcClones.Count} live, {ownObjects.Count} made, {travelling.Count} travelling | last: {cloneNote}");
        }
    }

    /// <summary>A real NPC hidden while its copy walks with you (not to be grabbed: the copy is).</summary>
    internal bool HiddenForClone(nint actor) {
        foreach(var c in npcClones) if(c.Swapped && c.Original == actor) return true;
        return false;
    }

    /// <summary>Every frame: copies being made take over once they're drawn; copies gone are cleaned up.</summary>
    internal unsafe void UpdateClones(float dt, bool between) {
        // out of the water: a copy made while you were in it (diving and surfacing are teleports - it's made again there)
        // stays a swimmer as far as the game's concerned (kept down at the water, even on land) - so it's made once more,
        // on land, the way it's made after a teleport
        var swimNow = !between && Objects.LocalPlayer != null && lead.SelfSwim() != 0;
        if(wasSwimming && !swimNow && !between)
            for(var i = npcClones.Count - 1; i >= 0; i--) {
                var c = npcClones[i];
                if(!c.MadeInWater || !c.Swapped || !CloneAlive(c) || !lead.HeldByMe(c.Clone, out var side, out var zone)) continue;
                var trip = new Travel { Look = c.Look, HandSide = side, HandZone = zone, Side = 1, Apart = 0.7f, SettleTime = 0.05f };
                if(lead.At(c.Clone) is { } going) { trip.Side = going.Side; trip.Apart = going.Apart; }
                travelling.Add(trip);
                CloneSay($"copy #{c.Index} was made in the water - out of it, made again on land");
                ForgetClone(c, true);
            }
        if(!between) wasSwimming = swimNow;
        for(var i = npcClones.Count - 1; i >= 0; i--) {
            if(i >= npcClones.Count) continue;
            var c = npcClones[i];
            var alive = CloneAlive(c);
            var leaving = between || !alive || c.Territory != Client.TerritoryType;
            // teleporting (or changing zone) with it by the hand: it comes along - made again on the other side
            if(leaving && c.Swapped && throughTeleports() && lead.HeldByMe(c.Clone, out var holdSide, out var holdZone)) {
                var trip = new Travel { Look = c.Look, HandSide = holdSide, HandZone = holdZone, Side = 1, Apart = 0.7f };
                if(lead.At(c.Clone) is { } going) { trip.Side = going.Side; trip.Apart = going.Apart; }
                travelling.Add(trip);
                CloneSay($"copy #{c.Index} comes along through the teleport");
                ForgetClone(c, true);
                continue;
            }
            if(!alive) { CloneSay($"copy #{c.Index} gone"); ForgetClone(c, true); continue; }
            if(leaving) { CloneSay("zone changed"); ForgetClone(c, true); continue; }
            if(c.Swapped) {
                if(c.Pair) KeepPairCopy(c, dt);   // (targets go to the real one; their changes - Mare - onto the copy)
                // one from a teleport, let go of: it stays - till you leave it far behind
                if(c.Original == 0 && lead.At(c.Clone) is null && Objects.LocalPlayer is { } me &&
                    Vector3.Distance(me.Position, ((GameObjectStruct*)c.Clone)->Position) > 80) { CloneSay($"copy #{c.Index} left behind"); ForgetClone(c, true); }
                continue;
            }
            if(c.Arriving != null) { Arrive(c, dt); continue; }
            // still being made: the real one is led meanwhile (and the copy kept on it, so there's only one to see)
            if(lead.At(c.Original) is not { Releasing: false } l) { CloneSay("let go before the copy was ready"); ForgetClone(c); continue; }
            if(!OriginalAlive(c)) { CloneSay("the NPC went before the copy was ready"); ForgetClone(c); continue; }
            var clone = (GameObjectStruct*)c.Clone;
            clone->SetPosition(l.At.X, l.At.Y, l.At.Z);
            clone->SetRotation(l.Facing);
            if(!c.Drawn) { clone->EnableDraw(); c.Drawn = true; continue; }
            c.Waited += dt;
            var pose = Pose(c.Clone, out _);
            if(clone->DrawObject == null || pose == null || pose->ModelInSync == 0 || c.Waited < 0.3f) {
                if(c.Waited > 5) {
                    CloneSay($"copy #{c.Index} never got drawn (draw object {(clone->DrawObject == null ? "none" : "ok")}, skeleton {(pose == null ? "none" : "ok")}) - leading the real one");
                    ForgetClone(c);
                }
                continue;
            }
            CloneSay($"copy #{c.Index} took over");
            SwapToClone(c);
        }
        // through the teleport: once you're there (and settled a moment), it's made again beside you
        for(var i = travelling.Count - 1; i >= 0; i--) {
            var trip = travelling[i];
            if(between || Objects.LocalPlayer == null) { trip.Settled = 0; continue; }
            trip.Settled += dt;
            if(trip.Settled < trip.SettleTime) continue;
            // (too many models there: they come once there's room, asked again in a second)
            if(MakeArriving(trip)) travelling.RemoveAt(i); else trip.Settled = trip.SettleTime - 1;
        }
    }

    private static unsafe Vector3 BesideMe(Travel trip) {
        var me = Objects.LocalPlayer!;
        var yaw = Quaternion.CreateFromAxisAngle(Vector3.UnitY, me.Rotation);
        return me.Position + Vector3.Transform(Vector3.UnitX, yaw) * trip.Side * trip.Apart;
    }

    /// <summary>False: there's no room for one more model yet.</summary>
    private unsafe bool MakeArriving(Travel trip) {
        if(ownObjects.Make(out var clone, out var crowded) is not { } own) {
            if(crowded == null || cloneNote != crowded) CloneSay(crowded ?? "no free slot for the copy after the teleport");
            return crowded == null;
        }
        // set up by the game as a copy of someone here (what makes it drawable at all), then given the NPC's look.
        // Someone: an NPC if there's one about - Penumbra / Glamourer treat a copy as the one it was copied from, so a
        // copy of you would get your mods and outfit put back on; only with no NPC about is it you (and Penumbra's link
        // to you undone)
        var source = SetupSource(out var fromYou);
        clone->CharacterSetup.CopyFromCharacter(source, CharacterSetupContainer.CopyFlags.Position);
        ApplyLook(clone, trip.Look);
        Unparent(((GameObjectStruct*)clone)->ObjectIndex);   // (else Glamourer puts the one it was copied from's look back on it)
        var spot = BesideMe(trip);
        var copy = (GameObjectStruct*)clone;
        copy->SetPosition(spot.X, spot.Y, spot.Z);
        copy->SetRotation(Objects.LocalPlayer!.Rotation);
        npcClones.Add(new NpcClone { Own = own, Territory = Client.TerritoryType, Look = trip.Look, Arriving = trip, MadeInWater = lead.SelfSwim() != 0 });
        CloneSay($"copy #{own.Index} made again after the teleport (set up from {(fromYou ? "you" : "an NPC here")})");
        return true;
    }

    /// <summary>Someone to set a copy up from: the nearest NPC (not one of our copies), else you.</summary>
    private unsafe CharacterStruct* SetupSource(out bool you) {
        var me = Objects.LocalPlayer!;
        nint best = 0;
        var bestDistance = float.MaxValue;
        foreach(var obj in Objects) {
            if(obj is not Dalamud.Game.ClientState.Objects.Types.ICharacter || obj.Address == me.Address || CloneOf(obj.Address) != null) continue;
            var kind = ((GameObjectStruct*)obj.Address)->ObjectKind;
            if(kind is not (ObjectKind.EventNpc or ObjectKind.BattleNpc) || obj.ObjectIndex is >= 200 and < 250) continue;
            // a drawn human (a monster or the like sets the copy up as something that can't wear the NPC's look)
            var character = (CharacterStruct*)obj.Address;
            if(character->ModelContainer.ModelCharaId != 0 || character->GameObject.DrawObject == null) continue;
            var distance = Vector3.Distance(obj.Position, me.Position);
            if(distance < bestDistance) { bestDistance = distance; best = obj.Address; }
        }
        you = best == 0;
        return (CharacterStruct*)(you ? me.Address : best);
    }

    /// <summary>Penumbra: this copy isn't a copy of you (no mods / outfit of yours on it).</summary>
    internal void Unparent(int objectIndex) {
        foreach(var label in new[] { "Penumbra.SetCutsceneParentIndex.V5", "Penumbra.SetCutsceneParentIndex" })
            try {
                var result = Interface.GetIpcSubscriber<int, int, int>(label).InvokeFunc(objectIndex, -1);
                CloneSay($"Penumbra link to you undone for copy (object {objectIndex}): {result}");
                return;
            } catch(Exception) { }
        CloneSay("couldn't undo Penumbra's link to you (Penumbra missing?)");
    }

    /// <summary>A copy made after a teleport: beside you till it's drawn, then your hand takes its hand again.</summary>
    private unsafe void Arrive(NpcClone c, float dt) {
        var trip = c.Arriving!;
        if(Objects.LocalPlayer is not { } me) return;
        var clone = (GameObjectStruct*)c.Clone;
        var spot = BesideMe(trip);
        clone->SetPosition(spot.X, spot.Y, spot.Z);
        clone->SetRotation(me.Rotation);
        // (the look again right before it's first drawn - the game's setup may have put yours back on it)
        if(!c.Drawn) { ApplyLook((CharacterStruct*)c.Clone, c.Look); clone->EnableDraw(); c.Drawn = true; return; }
        c.Waited += dt;
        var pose = Pose(c.Clone, out _);
        if(clone->DrawObject == null || pose == null || pose->ModelInSync == 0 || c.Waited < 0.3f) {
            if(c.Waited > 5) { CloneSay($"copy #{c.Index} never got drawn after the teleport"); ForgetClone(c, true); }
            return;
        }
        // drawn: but the game's setup (done a little later than asked) can have put the look of the one it was set
        // up from back on - then the NPC's look again, and drawn again (a few tries)
        var character = (CharacterStruct*)c.Clone;
        var body = c.Look.Equipment[1];
        CloneSay($"copy #{c.Index} drawn: race {character->DrawData.CustomizeData.Race} (wanted {c.Look.Customize.Race}), " +
            $"body gear {*(uint*)Unsafe.AsPointer(ref character->DrawData.Equipment(DrawDataContainer.EquipmentSlot.Body)):X8} (wanted {*(uint*)&body:X8})");
        if(!LooksRight(character, c.Look) && c.Redraws < 4) {
            c.Redraws++;
            ApplyLook(character, c.Look);
            clone->DisableDraw();
            c.Drawn = false;
            c.Waited = 0;
            CloneSay($"copy #{c.Index} had the wrong look - drawing it again (try {c.Redraws})");
            return;
        }
        for(var slot = 0; slot < 10; slot++) {
            var wanted = c.Look.Equipment[slot];
            character->DrawData.LoadEquipment((DrawDataContainer.EquipmentSlot)slot, &wanted, true);
        }
        c.Arriving = null;
        c.Swapped = true;
        lead.Arrived(c.Clone, spot, me.Rotation, (trip.Side, trip.Apart, trip.HandSide, trip.HandZone));
        CloneSay($"copy #{c.Index} is here - holding hands again");
    }

    private void SwapToClone(NpcClone c) {
        lead.ReleaseOriginal(c.Original, c.Pair);
        if(c.Pair) {
            // a player: their real position is the server's (never moved) - just hidden; their body (Customize+) on the copy
            // (their body - Customize+: not copied by us; Customize+ gives the copy theirs itself, through the Penumbra link
            // - copying it ourselves put a wrong profile on it, and took theirs off the real one after)
            HideReal(c);
            NamePlates.RequestRedraw();
        }
        lead.LeadCopy(c.Original, c.Clone, c.Pair ? c.Lift : null);
        lead.Moved(c.Original, c.Clone);
        c.Swapped = true;
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, byte> balloonGone = ByAddress.Shared<byte>();   // (NPCs floated off: not drawn any more)
    private readonly System.Collections.Concurrent.ConcurrentQueue<nint> balloonDespawnAsk = new();   // (NPCs floated off: gone - on the UI side)

    internal void FloatedOff(nint actor) => balloonDespawnAsk.Enqueue(actor);
    internal void BalloonBack(nint actor) => balloonGone.TryRemove(actor, out _);

    /// <summary>(Turned off, unloading) the NPCs that floated off: shown again.</summary>
    internal unsafe void BringBackFloatedOff() {
        balloonDespawnAsk.Clear();
        foreach(var gone in balloonGone.Keys) {
            if(!ObjectAlive(gone)) continue;
            var obj = (GameObjectStruct*)gone;
            if(obj->DrawObject == null) obj->EnableDraw(); else obj->DrawObject->IsVisible = true;
        }
        balloonGone.Clear();
    }

    internal unsafe void HideFloatedOff() {
        // (the NPCs that floated off: kept out of sight - till they're gone from here)
        if(!balloonGone.IsEmpty)
            foreach(var gone in balloonGone.Keys) {
                if(!ObjectAlive(gone)) { balloonGone.TryRemove(gone, out _); continue; }
                if(((GameObjectStruct*)gone)->DrawObject is var hidden && hidden != null && hidden->IsVisible) hidden->IsVisible = false;
            }
    }

    /// <summary>(UI) A balloon NPC that's floated off: its copy gone - and the real one not shown again (it floated away).</summary>
    internal unsafe void DespawnFloatedOff() {
        while(balloonDespawnAsk.TryDequeue(out var who)) {
            if(CloneOf(who) is { } c && !c.Pair) {
                var original = c.Original;
                ForgetClone(c, true);
                if(original != 0 && OriginalAlive(c)) { ((GameObjectStruct*)original)->DisableDraw(); balloonGone[original] = 0; }
            } else balloonGone[who] = 0;
        }
    }

    /// <summary>A copy goes: nothing may keep pointing at it; the real one shows again (if it's still there).</summary>
    private unsafe void ForgetClone(NpcClone c, bool dropHands = false) {
        npcClones.Remove(c);
        var originalAlive = c.Original != 0 && OriginalAlive(c);
        var back = originalAlive && !dropHands;
        if(back) lead.Moved(c.Clone, c.Original);
        lead.Gone(c.Clone, !back);
        ownObjects.LetGo(c.Own);
        if(c.Pair && originalAlive && c.Swapped) { ShowReal(c); NamePlates.RequestRedraw(); }
        else if(originalAlive && c.Swapped) ((GameObjectStruct*)c.Original)->EnableDraw();
    }
}
