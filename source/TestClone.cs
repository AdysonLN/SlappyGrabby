using System;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using CharacterStruct = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

// Dev test: a copy of you, standing where you put it - an NPC on your screen only (nothing's sent anywhere), with your
// look and your mods (linked to you in Penumbra). Grab it, hold its hand, leash it, film it with the phone - to try
// things out without a second player.
public sealed partial class Plugin {
    internal nint testClone;
    private ushort testCloneIndex = ushort.MaxValue;
    private bool testCloneDrawn;
    internal string testCloneNote = string.Empty;
    internal float TestCloneDistance = 0.6f;
    internal int TestCloneSpot;   // 0 in front facing you, 1 in front facing away, 2 on your left facing you, 3 on your right facing you
    internal static readonly string[] TestCloneSpots = { "In front, facing you", "In front, back to you", "On your left, facing you", "On your right, facing you" };
    internal int TestCloneLying;   // 0 standing, 1 on its back, 2 on its stomach
    internal static readonly string[] TestCloneLyings = { "Standing", "On its back", "On its stomach" };
    internal Vector3 TestCloneOffset;   // (moved: cm - its left (+X), up (+Y), forward (+Z), as it faces)
    internal Vector3 TestCloneTurn;     // (turned: degrees - tipped forward / back (X), turned (Y), rolled (Z) - round its feet)

    /// <summary>(The bone update, first) the copy laid down as set: its whole model tipped over round its feet and raised
    /// off the floor by its body's thickness - head away from you. Everything else (hands, the skin, the shots) goes by
    /// this, so it's all as it's drawn.</summary>
    private unsafe void LayTestClone() {
        if(testClone == 0 || !testCloneDrawn) return;
        if(TestCloneLying == 0 && TestCloneOffset == Vector3.Zero && TestCloneTurn == Vector3.Zero) return;
        var copy = (GameObjectStruct*)testClone;
        var draw = copy->DrawObject;
        if(draw == null) return;
        var pose = Pose(testClone, out var skeleton);
        if(pose == null || skeleton == null) return;
        var yaw = Quaternion.CreateFromAxisAngle(Vector3.UnitY, copy->Rotation);
        var tip = TestCloneLying == 0 ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(Vector3.UnitX, TestCloneLying == 1 ? -MathF.PI / 2 : MathF.PI / 2);
        const float deg = MathF.PI / 180f;
        var own = Quaternion.CreateFromAxisAngle(Vector3.UnitY, TestCloneTurn.Y * deg) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, TestCloneTurn.X * deg) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, TestCloneTurn.Z * deg);
        var turn = Quaternion.Normalize(yaw * own * tip);
        var size = MathF.Max(skeleton->Transform.Scale.Y, 0.3f);
        var at = (Vector3)copy->Position + Vector3.UnitY * (TestCloneLying == 0 ? 0f : (TestCloneLying == 1 ? 0.11f : 0.13f) * size)
            + Vector3.Transform(TestCloneOffset / 100f, yaw);
        if(!float.IsFinite(at.X + at.Y + at.Z) || !float.IsFinite(turn.W)) return;
        draw->Object.Position = at;
        draw->Object.Rotation = turn;
        skeleton->Transform.Position = at;
        skeleton->Transform.Rotation = turn;
    }

    internal ushort testCloneAnim;   // (the animation it's locked into: 0 - none, its own)
    internal bool testCloneFrozen;   // (its animation stopped where it is)
    private bool testCloneWasFrozen;

    /// <summary>(Every frame) the copy's animation held still - every one it plays, at no speed - or let run again.</summary>
    private unsafe void FreezeTestClone() {
        if(testClone == 0 || (!testCloneFrozen && !testCloneWasFrozen)) return;
        var seq = &((CharacterStruct*)testClone)->Timeline.TimelineSequencer;
        var speed = testCloneFrozen ? 0f : 1f;
        for(var slot = 0; slot < seq->TimelineIds.Length; slot++) seq->SetSlotSpeed((uint)slot, speed);
        testCloneWasFrozen = testCloneFrozen;
    }

    /// <summary>The copy locked into the animation you're in now (standing, sat, an emote's loop...): it stays in it
    /// whatever you do after, till it's let go.</summary>
    internal unsafe void LockTestCloneAnim() {
        if(testClone == 0 || Objects.LocalPlayer is not { } self) return;
        var mine = ((CharacterStruct*)self.Address)->Timeline.TimelineSequencer.GetSlotTimeline(0);
        if(mine == 0) { testCloneNote = "no animation of yours to copy"; return; }
        var copy = (CharacterStruct*)testClone;
        testCloneAnim = mine;
        copy->Timeline.BaseOverride = mine;
        copy->Timeline.TimelineSequencer.PlayTimeline(mine);
        testCloneNote = $"locked into your animation ({mine})";
    }

    internal unsafe void FreeTestCloneAnim() {
        testCloneAnim = 0;
        if(testClone == 0) return;
        ((CharacterStruct*)testClone)->Timeline.BaseOverride = 0;
        testCloneNote = "animation let go";
    }

    internal unsafe void SpawnTestClone() {
        RemoveTestClone();
        if(Objects.LocalPlayer is not { } self) { testCloneNote = "no character"; return; }
        var com = ClientObjectManager.Instance();
        if(com == null) { testCloneNote = "no client object manager"; return; }
        var index = com->CreateBattleCharacter();
        if(index == 0xFFFFFFFF) { testCloneNote = "no free slot for a copy"; return; }
        cloneIndices.Add((ushort)index);   // (taken away with every other copy of ours, whatever happens)
        var clone = com->GetObjectByIndex((ushort)index);
        if(clone == null) { testCloneNote = $"copy #{index} made but not found"; DeleteCloneIndex((ushort)index); return; }
        var source = (CharacterStruct*)self.Address;
        // (not your name: a copy of ours with your name is taken for your GPose self)
        clone->CharacterSetup.CopyFromCharacter(source, CharacterSetupContainer.CopyFlags.Position);
        ApplyLook((CharacterStruct*)clone, LookOf(source));
        var copy = (GameObjectStruct*)clone;
        LinkCopy(copy->ObjectIndex, ((GameObjectStruct*)self.Address)->ObjectIndex);   // (your mods on it too)
        testClone = (nint)clone;
        testCloneIndex = (ushort)index;
        testCloneDrawn = false;
        PlaceTestClone();
        testCloneNote = $"copy #{index} made (object {copy->ObjectIndex})";
    }

    /// <summary>The copy put where it's set to stand, from where you are now.</summary>
    internal unsafe void PlaceTestClone() {
        if(testClone == 0 || Objects.LocalPlayer is not { } self) return;
        var copy = (GameObjectStruct*)testClone;
        var turn = self.Rotation;
        var forward = new Vector3(MathF.Sin(turn), 0, MathF.Cos(turn));
        var left = new Vector3(forward.Z, 0, -forward.X);   // (the game: + rotation is to the left)
        var d = Math.Clamp(TestCloneDistance, 0.2f, 5f);
        var (spot, facing) = TestCloneSpot switch {
            1 => (forward * d, turn),
            2 => (left * d, turn - MathF.PI / 2),
            3 => (-left * d, turn + MathF.PI / 2),
            _ => (forward * d, turn + MathF.PI),
        };
        var at = self.Position + spot;
        copy->SetPosition(at.X, at.Y, at.Z);
        copy->SetRotation(facing);
    }

    internal void RemoveTestClone() {
        ActorLookDrop();   // (a look from a file on it: its collection and files gone with it - Actors.cs)
        TestCloneOffset = Vector3.Zero;
        TestCloneTurn = Vector3.Zero;
        if(testCloneIndex != ushort.MaxValue) DeleteCloneIndex(testCloneIndex);
        testClone = 0;
        testCloneIndex = ushort.MaxValue;
        testCloneAnim = 0;
        testCloneWasFrozen = false;
    }

    /// <summary>Every frame: drawn once it's set up; gone (a zone change, the game cleared it): forgotten.</summary>
    private unsafe void UpdateTestClone() {
        if(testClone == 0) return;
        var com = ClientObjectManager.Instance();
        if(com == null || (nint)com->GetObjectByIndex(testCloneIndex) != testClone) {
            testClone = 0; testCloneIndex = ushort.MaxValue; testCloneAnim = 0; testCloneNote = "the copy's gone";
            ActorLookDrop();
            return;
        }
        // (a look from a file: not drawn till it's read and its mods are on - Actors.cs)
        var waits = UpdateActorLook();
        if(testClone == 0) return;
        if(!testCloneDrawn && !waits) { ((GameObjectStruct*)testClone)->EnableDraw(); testCloneDrawn = true; }
        // (it has you targeted, or not: its head turns to its target by itself)
        if(Objects.LocalPlayer is { } looked) {
            var wanted = actorTargetsYou ? looked.GameObjectId : 0xE0000000UL;
            var mine = (CharacterStruct*)testClone;
            if((ulong)mine->TargetId != wanted) mine->TargetId = wanted;
        }
        // (hand in hand, leashed, carried: where it is is yours - its own offset gone)
        var ledNow = ActorLed();
        if(ledNow && (TestCloneOffset != Vector3.Zero || TestCloneTurn != Vector3.Zero)) { TestCloneOffset = Vector3.Zero; TestCloneTurn = Vector3.Zero; }
        FreezeTestClone();
        // (locked into an animation: kept in it - played again if the game's put it back in another)
        // (...walked along: its walk, not the one it's locked into)
        if(testCloneAnim != 0 && !led.ContainsKey(LedKey(testClone))) {
            var copy = (CharacterStruct*)testClone;
            if(copy->Timeline.BaseOverride != testCloneAnim) copy->Timeline.BaseOverride = testCloneAnim;
            if(copy->Timeline.TimelineSequencer.GetSlotTimeline(0) != testCloneAnim) copy->Timeline.TimelineSequencer.PlayTimeline(testCloneAnim);
        }
    }
}
