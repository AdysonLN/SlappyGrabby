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
internal sealed class TestCopy(OwnObjects ownObjects, TestCopy.Find objectAt, TestCopy.Appearance look, Action sparringStillThere) {
    internal unsafe delegate GameObjectStruct* Find(nint address, string reader);
    internal unsafe delegate void CopyLook(CharacterStruct* copy, CharacterStruct* source);
    internal readonly record struct Appearance(CopyLook Apply, Action<int, int> Link);

    internal nint Address => character.Address;
    internal bool Is(nint actor) => actor == Address;
    private Own character = Own.None;
    private bool drawn;
    internal string Note { get; private set; } = string.Empty;
    private float distance = 0.6f;
    private int where;   // 0 in front facing you, 1 in front facing away, 2 on your left facing you, 3 on your right facing you
    internal static readonly string[] Spots = { "In front, facing you", "In front, back to you", "On your left, facing you", "On your right, facing you" };
    private int lying;   // 0 standing, 1 on its back, 2 on its stomach
    internal static readonly string[] LyingOptions = { "Standing", "On its back", "On its stomach" };
    private Vector3 offset;     // (moved: cm - its left (+X), up (+Y), forward (+Z), as it faces)
    private Vector3 rotation;   // (turned: degrees - tipped forward / back (X), turned (Y), rolled (Z) - round its feet)

    internal (int Where, float Distance, int Lying) Spot => (where, distance, lying);
    internal (Vector3 Offset, Vector3 Turn) Adjustment => (offset, rotation);

    internal void Place(int spot, float distance) {
        (where, this.distance) = (spot, distance);
        Place();
    }

    internal void SetLying(int lying) => this.lying = lying;
    internal void Adjust(Vector3 offset, Vector3 turn) => (this.offset, rotation) = (offset, turn);

    /// <summary>(The bone update, first) the copy laid down as set: its whole model tipped over round its feet and raised
    /// off the floor by its body's thickness - head away from you. Everything else (hands, the skin, the shots) goes by
    /// this, so it's all as it's drawn.</summary>
    internal unsafe void Lay() {
        if(Address == 0 || !drawn) return;
        if(lying == 0 && offset == Vector3.Zero && rotation == Vector3.Zero) return;
        var copy = objectAt(Address, reader: "LayTestClone");   // (the game may have taken it since the UI looked)
        if(copy == null) return;
        var draw = copy->DrawObject;
        if(draw == null) return;
        var pose = Pose(Address, out var skeleton, reader: "LayTestClone");
        if(pose == null || skeleton == null) return;
        var yaw = Quaternion.CreateFromAxisAngle(Vector3.UnitY, copy->Rotation);
        var tip = lying == 0 ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(Vector3.UnitX, lying == 1 ? -MathF.PI / 2 : MathF.PI / 2);
        const float deg = MathF.PI / 180f;
        var own = Quaternion.CreateFromAxisAngle(Vector3.UnitY, rotation.Y * deg) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, rotation.X * deg) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, rotation.Z * deg);
        var turn = Quaternion.Normalize(yaw * own * tip);
        var size = MathF.Max(skeleton->Transform.Scale.Y, 0.3f);
        var at = (Vector3)copy->Position + Vector3.UnitY * (lying == 0 ? 0f : (lying == 1 ? 0.11f : 0.13f) * size)
            + Vector3.Transform(offset / 100f, yaw);
        if(!float.IsFinite(at.X + at.Y + at.Z) || !float.IsFinite(turn.W)) return;
        draw->Object.Position = at;
        draw->Object.Rotation = turn;
        skeleton->Transform.Position = at;
        skeleton->Transform.Rotation = turn;
    }

    private ushort animation;   // (the animation it's locked into: 0 - none, its own)
    internal bool Frozen { get; private set; }   // (its animation stopped where it is)
    private bool wasFrozen;

    internal bool Locked => animation != 0;
    internal void SetFrozen(bool frozen) => Frozen = frozen;

    /// <summary>(Every frame) the copy's animation held still - every one it plays, at no speed - or let run again.</summary>
    private unsafe void ApplyFreeze() {
        if(Address == 0 || (!Frozen && !wasFrozen)) return;
        var seq = &((CharacterStruct*)Address)->Timeline.TimelineSequencer;
        var speed = Frozen ? 0f : 1f;
        for(var slot = 0; slot < seq->TimelineIds.Length; slot++) seq->SetSlotSpeed((uint)slot, speed);
        wasFrozen = Frozen;
    }

    /// <summary>The copy locked into the animation you're in now (standing, sat, an emote's loop...): it stays in it
    /// whatever you do after, till it's let go.</summary>
    internal unsafe void LockAnimation() {
        if(!Presence.Has(Address) || Objects.LocalPlayer is not { } self) return;
        var mine = ((CharacterStruct*)self.Address)->Timeline.TimelineSequencer.GetSlotTimeline(0);
        if(mine == 0) { Note = "no animation of yours to copy"; return; }
        var copy = (CharacterStruct*)Address;
        animation = mine;
        copy->Timeline.BaseOverride = mine;
        copy->Timeline.TimelineSequencer.PlayTimeline(mine);
        Note = $"locked into your animation ({mine})";
    }

    internal unsafe void FreeAnimation() {
        animation = 0;
        if(!Presence.Has(Address)) return;
        ((CharacterStruct*)Address)->Timeline.BaseOverride = 0;
        Note = "animation let go";
    }

    internal unsafe void Spawn(bool standingInFront = false) {
        if(standingInFront) where = lying = 0;
        Stop();
        if(Objects.LocalPlayer is not { } self) { Note = "no character"; return; }
        if(ownObjects.Make(out var clone, out var crowded) is not { } own) { Note = crowded ?? "no free slot for a copy"; return; }
        var source = (CharacterStruct*)self.Address;
        // (not your name: a copy of ours with your name is taken for your GPose self)
        clone->CharacterSetup.CopyFromCharacter(source, CharacterSetupContainer.CopyFlags.Position);
        look.Apply(clone, source);
        var copy = (GameObjectStruct*)clone;
        look.Link(copy->ObjectIndex, ((GameObjectStruct*)self.Address)->ObjectIndex);   // (your mods on it too)
        character = own;
        drawn = false;
        Place();
        Note = $"copy #{own.Index} made (object {copy->ObjectIndex})";
    }

    /// <summary>The copy put where it's set to stand, from where you are now.</summary>
    internal unsafe void Place() {
        if(Objects.LocalPlayer is not { } self) return;
        var copy = objectAt(Address, reader: "PlaceTestClone");
        if(copy == null) return;
        var turn = self.Rotation;
        var forward = new Vector3(MathF.Sin(turn), 0, MathF.Cos(turn));
        var left = new Vector3(forward.Z, 0, -forward.X);   // (the game: + rotation is to the left)
        var d = Math.Clamp(distance, 0.2f, 5f);
        var (spot, facing) = where switch {
            1 => (forward * d, turn),
            2 => (left * d, turn - MathF.PI / 2),
            3 => (-left * d, turn + MathF.PI / 2),
            _ => (forward * d, turn + MathF.PI),
        };
        var at = self.Position + spot;
        copy->SetPosition(at.X, at.Y, at.Z);
        copy->SetRotation(facing);
    }

    internal void Stop() {
        ownObjects.LetGo(character);
        character = Own.None;
        animation = 0;
        wasFrozen = false;
        sparringStillThere();
    }

    /// <summary>Every frame: drawn once it's set up; gone (a zone change, the game cleared it): forgotten.</summary>
    internal unsafe void Update() {
        if(Address == 0) return;
        if(!character.There) {
            character = Own.None; animation = 0; Note = "the copy's gone";
            sparringStillThere();
            return;
        }
        if(!drawn) { ((GameObjectStruct*)Address)->EnableDraw(); drawn = true; }
        ApplyFreeze();
        // (locked into an animation: kept in it - played again if the game's put it back in another)
        if(animation != 0) {
            var copy = (CharacterStruct*)Address;
            if(copy->Timeline.BaseOverride != animation) copy->Timeline.BaseOverride = animation;
            if(copy->Timeline.TimelineSequencer.GetSlotTimeline(0) != animation) copy->Timeline.TimelineSequencer.PlayTimeline(animation);
        }
    }
}
