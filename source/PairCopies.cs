using System;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using CharacterStruct = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using CharacterModes = FFXIVClientStructs.FFXIV.Client.Game.Character.CharacterModes;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

// A synced pair you lead by the hand, on your screen: a copy of them (like an NPC's - placed and animated by you, so
// nothing jitters) with everything Mare has put on the real one carried over locally: their mods and outfit (the copy
// is linked to them in Penumbra - Glamourer follows that), their body (their Customize+ profile, put on the copy for
// the while), their heels (drawn as high). The real one is hidden and really walks along underneath.
public sealed partial class Plugin {
    /// <summary>Penumbra: the copy is a copy of them (their collection - Mare's for them - and so their mods, Glamourer
    /// their outfit).</summary>
    private void LinkCopy(int copyIndex, int originalIndex) {
        foreach(var label in new[] { "Penumbra.SetCutsceneParentIndex.V5", "Penumbra.SetCutsceneParentIndex" })
            try {
                var result = Interface.GetIpcSubscriber<int, int, int>(label).InvokeFunc(copyIndex, originalIndex);
                CloneSay($"Penumbra: copy (object {copyIndex}) linked to them (object {originalIndex}): {result}");
                return;
            } catch(Exception) { }
        CloneSay("couldn't link the copy to them in Penumbra (Penumbra missing?) - it may show without their mods");
    }

    /// <summary>(Penumbra started again: it doesn't know any more whose copy each is, nor do Glamourer and Customize+, which ask it) every copy
    /// linked as it was made: the test copy and an actor that follows your look to you, a pair's to them.</summary>
    private void LinksAgain() {
        if(Objects.LocalPlayer is { } self) {
            LinkAgain(copyForTests.Address, self.Address);
            foreach(var a in actors) if(a is { Name.Length: 0, Look: null }) LinkAgain(a.Address, self.Address);
        }
        LinkPairsAgain();
    }

    private void LinkPairsAgain() {
        foreach(var c in npcClones) if(c.Pair && CloneAlive(c) && OriginalAlive(c)) LinkAgain(c.Clone, c.Original);
    }

    private unsafe void LinkAgain(nint copy, nint original) {
        GameObjectStruct* one = ObjectAt(copy), of = ObjectAt(original);
        if(one != null && of != null) LinkCopy(one->ObjectIndex, of->ObjectIndex);
    }

    private bool PairStillHere(nint actor) {
        var copy = CloneOf(actor);
        return copy == null || copy.Pair && OriginalAlive(copy);
    }

    private (nint Original, ushort StandingBase, bool Silenced)? LivePair(nint who) =>
        CloneOf(who) is { Pair: true, Swapped: true, Original: not 0 } c && OriginalAlive(c)
            ? (c.Original, c.StandingBase, c.Silenced) : null;

    private unsafe void HideBehindCopy(nint who, Vector3 at, ref Vector3 origin) {
        if(CloneOf(who) is { Pair: true, Swapped: true, Original: not 0 } pairCopy && OriginalAlive(pairCopy)) {
            var realOne = (GameObjectStruct*)pairCopy.Original;
            origin = realOne->Position;
            HideReal(pairCopy, at);
        }
    }

    // the real one out of sight, but still drawn (so the game and Mare treat them as ever - Mare keeps putting their
    // changes on them): shrunk to nothing and drawn right at the copy's head - targeting them, you look at the copy's
    // face, and the target arrow sits over the copy (their name plate is blanked: HideHiddenNamePlates)
    private const float Tiny = 0.001f;

    private unsafe void HideReal(NpcClone c, Vector3? copyNow = null) {
        var obj = (GameObjectStruct*)c.Original;
        if(!c.Shrunk) { c.RealScale = obj->Scale > 0.01f ? obj->Scale : 1f; c.Shrunk = true; }
        obj->Scale = Tiny;
        if(obj->DrawObject != null) obj->DrawObject->Object.Scale = new Vector3(Tiny);
        // where the copy's head is (else about head height over it)
        // (its head over where it stands, from its skeleton - posed a frame ago, so only that height and lean is taken
        // from it; where it stands is where it's put this frame - not a frame behind)
        var copy = (GameObjectStruct*)c.Clone;
        var headOver = new Vector3(0, 1.5f, 0);
        var pose = Pose(c.Clone, out _);
        if(pose != null && Root(c.Clone, out var at, out var turn, out var size) &&
            Read(pose, BoneIndex(BodyFor(c.Clone), pose, "j_kao"), out var face, out _)) headOver = at + Vector3.Transform(face * size, turn) - (Vector3)copy->Position;
        var head = (copyNow ?? (Vector3)copy->Position) + headOver;
        var real = (Vector3)obj->Position;
        var realStep = real - c.HideLastReal;
        var still = realStep.Length() < 0.005f;
        if(realStep.Length() > 0.6f) realStep = Vector3.Zero;   // (a jump in what the server says: not a step)
        c.HideLastReal = real;
        // (what's written now is drawn next frame - by then both have moved on: aimed where they'll be, or the hidden
        // one trails a step behind the copy, and your head turns to it)
        var headStep = head - c.HideLastHead;
        if(headStep.Length() > 0.6f) headStep = Vector3.Zero;
        c.HideLastHead = head;
        // moving: not a footstep from them (the copy's are the ones to hear) - the standing idle on them meanwhile
        var speed = new Vector3(realStep.X, 0, realStep.Z).Length() / Math.Max(Dalamud.Bindings.ImGui.ImGui.GetIO().DeltaTime, 0.001f);
        c.RealSpeed += (speed - c.RealSpeed) * 0.2f;
        SilenceReal(c, c.RealSpeed > 0.3f);
        if(c.Offset.Learn(obj, real, still) is { } vote)
            CloneSay($"copy #{c.Index}: the hidden real one's offset goes {(vote == 1 ? "in world directions" : "with their facing")}");
        c.Offset.Write(obj, (head + headStep) - (real + realStep));
    }

    /// <summary>The hidden real one moving: their walk / run (and its footsteps) swapped for the standing idle - no one
    /// sees them, but everyone hears footsteps. Stopped: their own animation again (emotes come through to the copy).</summary>
    private unsafe void SilenceReal(NpcClone c, bool silence) {
        var character = (CharacterStruct*)c.Original;
        // (their standing animation - their idle pose - remembered while they stand as themselves)
        if(!c.Silenced && character->Mode == CharacterModes.Normal) {
            var standing = character->Timeline.TimelineSequencer.GetSlotTimeline(0);
            if(standing != 0 && !MovementTimeline(standing)) c.StandingBase = standing;
        }
        if(silence && !c.Silenced) {
            LockAnim(character, c.Silence);
            character->Timeline.BaseOverride = Idle;
            character->Timeline.TimelineSequencer.PlayTimeline(Idle);
            c.Silenced = true;
        } else if(!silence && c.Silenced) {
            character->Timeline.BaseOverride = 0;
            UnlockAnim(character, c.Silence);
            c.Silenced = false;
            // (the game doesn't start a player's standing animation again on its own: it'd stay on the plain idle - and
            // their copy, mirroring it, lose their idle pose)
            if(c.StandingBase != 0 && character->Mode == CharacterModes.Normal) character->Timeline.TimelineSequencer.PlayTimeline(c.StandingBase);
        }
    }

    private unsafe void ShowReal(NpcClone c) {
        SilenceReal(c, false);
        var obj = (GameObjectStruct*)c.Original;
        obj->SetDrawOffset(0, 0, 0);
        if(c.Shrunk) {
            obj->Scale = c.RealScale;
            if(obj->DrawObject != null) obj->DrawObject->Object.Scale = new Vector3(c.RealScale);
            c.Shrunk = false;
        }
    }

    /// <summary>Every frame, a pair's copy that took over: targeting it targets them (the copy is only on your screen -
    /// you look at them, the game knows who you mean); and what Mare puts on them (outfit, mods, body) goes onto the copy.</summary>
    private unsafe void KeepPairCopy(NpcClone c, float dt) {
        if(c.Original == 0 || !OriginalAlive(c)) return;
        var real = (GameObjectStruct*)c.Original;
        // targets: the copy -> them
        IGameObject? them = null;
        foreach(var o in Objects) if(o.Address == c.Original) { them = o; break; }
        if(them != null) {
            if(Targets.Target?.Address == c.Clone) Targets.Target = them;
            if(Targets.SoftTarget?.Address == c.Clone) Targets.SoftTarget = them;
            if(Targets.MouseOverTarget?.Address == c.Clone) Targets.MouseOverTarget = them;
            if(Targets.FocusTarget?.Address == c.Clone) Targets.FocusTarget = them;
        }
        // their target on the copy: whoever the real one targets, the copy does - and turns its head to them, as an NPC
        // does to people near it (one hidden behind its own copy: that copy)
        var realCharacter = (CharacterStruct*)c.Original;
        var targetId = (ulong)realCharacter->TargetId;
        if(targetId != 0)
            foreach(var other in npcClones) {
                if(!other.Pair || !other.Swapped || other == c) continue;
                // (either of them may be gone: this one's own turn to be looked at comes later)
                GameObjectStruct* otherReal = ObjectAt(other.Original), otherCopy = ObjectAt(other.Clone);
                if(otherReal == null || otherCopy == null || (ulong)otherReal->GetGameObjectId() != targetId) continue;
                targetId = (ulong)otherCopy->GetGameObjectId();
                break;
            }
        var copyCharacter = (CharacterStruct*)c.Clone;
        if((ulong)copyCharacter->TargetId != targetId) {
            copyCharacter->TargetId = targetId;
            CloneSay($"copy #{c.Index} now targets {(targetId == 0 ? "nobody" : "somebody")} (as the real one does)");
        }
        // the copy being drawn again (hidden one frame, drawn the next - Penumbra / Glamourer put theirs on as it's made)
        var copy = (GameObjectStruct*)c.Clone;
        if(c.RedrawStage == 1) { copy->EnableDraw(); c.RedrawStage = 0; return; }
        // their changes: a new draw object (Mare / Penumbra redrew them - new mods), another outfit or body, another
        // Customize+ profile - carried over once it's settled a moment (Mare can redraw a few times in a row)
        var changed = (nint)real->DrawObject != c.WatchedDraw && c.WatchedDraw != 0;
        if(c.WatchedDraw == 0) c.WatchedDraw = (nint)real->DrawObject;
        c.LookCheck += dt;
        if(c.LookCheck > 0.5f) {
            c.LookCheck = 0;
            var look = LookOf((CharacterStruct*)c.Original);
            if(c.WatchedLook == null) c.WatchedLook = look;
            else if(!LooksRight((CharacterStruct*)c.Original, c.WatchedLook)) changed = true;
        }
        if(changed) { c.ChangedFor = 0; c.WatchedDraw = (nint)real->DrawObject; }
        if(c.ChangedFor < 0) return;
        c.ChangedFor += dt;
        if(c.ChangedFor < 0.6f || real->DrawObject == null) return;
        c.ChangedFor = -1;
        // carried over: their look, their mods (the copy drawn again), their body
        var newLook = LookOf((CharacterStruct*)c.Original);
        c.WatchedLook = newLook;
        c.WatchedDraw = (nint)real->DrawObject;
        c.Look = newLook;
        ApplyLook((CharacterStruct*)c.Clone, newLook);
        c.Lift = Math.Clamp(real->DrawObject->Object.Position.Y - real->Position.Y - c.Offset.WrittenY, -0.1f, 0.6f);
        SetCopyLift(c.Clone, c.Lift);
        copy->DisableDraw();
        c.RedrawStage = 1;
        CloneSay($"their look changed (Mare?) - the copy made again with it (lifted {c.Lift:0.00})");
    }

    private bool PairHidden(nint address, bool includeCopy) {
        foreach(var c in npcClones) if(c.Pair && c.Swapped && (c.Original == address || includeCopy && c.Clone == address)) return true;
        return false;
    }

    /// <summary>The copy of this pair walking with you (0: none) - their hands, their walking data go to it.</summary>
    private nint PairCopyOf(nint original) {
        foreach(var c in npcClones) if(c.Pair && c.Swapped && c.Original == original) return c.Clone;
        return 0;
    }

    /// <summary>The real pair a copy is of (0: not a pair's copy).</summary>
    private nint PairOfCopy(nint copy) {
        foreach(var c in npcClones) if(c.Pair && c.Clone == copy) return c.Original;
        return 0;
    }
}
