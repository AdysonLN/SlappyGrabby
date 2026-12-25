using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.Havok.Animation.Rig;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

// Minions: petted and kissed. They've no body like ours (no circles, no skin to touch) - so with the grab key held,
// a paw mark shows on the top of any minion's head in reach; clicked (left: left hand, right: right hand) and held, your
// hand goes onto its head and strokes it - down on your knees if it's small. Kissing one (the lip kiss key, the kiss
// button, /slappy kiss target with it targeted): you lean - kneel - down to the top of its head. On your screen.
public sealed partial class Plugin {
    private nint petMinion;
    private int petSide = 1;
    private float petW;                 // (how far into it: eased in and out)
    private double petAt;
    private float petCrouchWas = -1f;   // (your own crouch from before: back to it after)
    private Vector3 petTarget;
    private float petLevel;             // (how far down you've gone for it - more while the hand can't reach)
    private bool petHasTarget;

    // (a minion drawn as a person isn't one any more: kissed on the lips, held, carried like anyone - Humanized.cs)
    internal static unsafe bool IsMinion(nint actor) =>
        actor != 0 && ((GameObjectStruct*)actor)->ObjectKind == FFXIVClientStructs.FFXIV.Client.Game.Object.ObjectKind.Companion && !IsHumanizedPet(actor);

    /// <summary>The top of a minion's head (world): its highest bones, and a little above. (Its model's no human one -
    /// its skeleton read as it is.)</summary>
    internal static unsafe bool MinionTop(nint actor, out Vector3 top) {
        top = default;
        var draw = ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)actor)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType.CharacterBase) return false;
        var skeleton = ((FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase*)draw)->Skeleton;
        if(skeleton == null || skeleton->PartialSkeletons == null || skeleton->PartialSkeletonCount < 1) return false;
        var pose = skeleton->PartialSkeletons[0].GetHavokPose(0);
        if(pose == null || pose->Skeleton == null) return false;
        var transform = skeleton->Transform;
        Vector3 rootAt = transform.Position, rootScale = transform.Scale;
        Quaternion rootTurn = transform.Rotation;
        if(!float.IsFinite(rootAt.X) || !(rootScale.Y > 0.001f)) return false;
        var count = Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length);
        if(count <= 0 || count > 1024) return false;
        var highest = float.MinValue;
        for(var i = 0; i < count; i++) {
            var y = pose->ModelPose[i].Translation.Y;
            if(float.IsFinite(y) && y > highest) highest = y;
        }
        if(highest == float.MinValue) return false;
        var sum = Vector3.Zero;
        var n = 0;
        for(var i = 0; i < count; i++) {
            var t = pose->ModelPose[i].Translation;
            if(!float.IsFinite(t.X) || t.Y < highest - 0.04f) continue;
            sum += new Vector3(t.X, t.Y, t.Z);
            n++;
        }
        if(n == 0) return false;
        top = rootAt + Vector3.Transform(sum / n * rootScale, rootTurn) + Vector3.UnitY * 0.02f * rootScale.Y;
        return float.IsFinite(top.X) && float.IsFinite(top.Y) && float.IsFinite(top.Z);
    }

    /// <summary>(The grab overlay, every frame) the minions in reach: a mark on each one's head; clicked - petted while held.</summary>
    private unsafe void UpdatePetPick(Vector2 mouse, ImDrawListPtr draw) {
        if(Objects.LocalPlayer is not { } self) { petMinion = 0; return; }
        if(petMinion != 0) {
            // (held: on - let go, or it's wandered off: over)
            if(!handDown[petSide] || !ObjectAlive(petMinion) || Vector3.Distance(self.Position, ((GameObjectStruct*)petMinion)->Position) > 2.5f) petMinion = 0;
            return;
        }
        // (the mouse over a minion: anywhere on it - near any of its bones as seen, or its head's mark)
        nint best = 0;
        var bestFar = float.MaxValue;
        var bestScreen = Vector2.Zero;
        foreach(var obj in Objects) {
            if(!IsMinion(obj.Address) || Vector3.Distance(self.Position, obj.Position) > 2.2f) continue;
            if(!MinionTop(obj.Address, out var top) || !GameGui.WorldToScreen(top, out var screen)) continue;
            draw.AddCircle(screen, 6f * UiScale, 0x90FFB4E6u, 16, 2f);
            var far = MathF.Min(Vector2.Distance(screen, mouse) / (40f * UiScale), MinionHover(obj.Address, mouse));
            if(far < 1f && far < bestFar) { bestFar = far; best = obj.Address; bestScreen = screen; }
        }
        if(best == 0) return;
        draw.AddCircleFilled(bestScreen, 7f * UiScale, 0xC0FFB4E6u, 16);
        for(var side = 0; side < 2; side++)
            if(handClicked[side] && hands[side] == null) {
                petMinion = best;
                petSide = side;
                petAt = clock.Elapsed.TotalSeconds;
                break;
            }
    }

    /// <summary>How near the mouse is to the minion as it's seen (below 1: on it) - its bones as dots on the screen,
    /// each as wide as the minion's own size around it. (Its mesh isn't loaded - the bones stand in for its body.)</summary>
    internal static unsafe float MinionHover(nint actor, Vector2 mouse) {
        var draw = ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)actor)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType.CharacterBase) return float.MaxValue;
        var skeleton = ((FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase*)draw)->Skeleton;
        if(skeleton == null || skeleton->PartialSkeletons == null || skeleton->PartialSkeletonCount < 1) return float.MaxValue;
        var pose = skeleton->PartialSkeletons[0].GetHavokPose(0);
        if(pose == null || pose->Skeleton == null) return float.MaxValue;
        var transform = skeleton->Transform;
        Vector3 rootAt = transform.Position, rootScale = transform.Scale;
        Quaternion rootTurn = transform.Rotation;
        var count = Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length);
        if(count <= 0 || count > 1024) return float.MaxValue;
        // (its size on the screen: from the spread of its bones)
        var points = new List<Vector2>(count);
        for(var i = 0; i < count; i++) {
            var t = pose->ModelPose[i].Translation;
            if(!float.IsFinite(t.X)) continue;
            var world = rootAt + Vector3.Transform(new Vector3(t.X, t.Y, t.Z) * rootScale, rootTurn);
            if(GameGui.WorldToScreen(world, out var screen)) points.Add(screen);
        }
        if(points.Count == 0) return float.MaxValue;
        Vector2 low = points[0], high = points[0];
        foreach(var p in points) { low = Vector2.Min(low, p); high = Vector2.Max(high, p); }
        var reach = Math.Clamp(MathF.Max(high.X - low.X, high.Y - low.Y) * 0.18f, 10f, 60f);
        var nearest = float.MaxValue;
        foreach(var p in points) nearest = MathF.Min(nearest, Vector2.Distance(p, mouse));
        return nearest / reach;
    }

    /// <summary>The grab key let go: petting over.</summary>
    private void StopPet() => petMinion = 0;

    /// <summary>(The bone update, after the kiss's legs) your hand on the minion's head, stroking - your knees bent to
    /// it if it's low; eased in and out.</summary>
    private unsafe void ApplyPet() {
        var dt = Math.Clamp(lastDt, 0.001f, 0.05f);
        var minion = petMinion;
        petW = Math.Clamp(petW + (minion != 0 ? dt : -dt) / 0.3f, 0f, 1f);
        if(minion != 0 && MinionTop(minion, out var top)) { petTarget = top; petHasTarget = true; }
        // (down to it: crouched by as much as it's low - your own crouch back once it's over)
        if(petW <= 0f) {
            if(petCrouchWas >= 0f) { crouchLevel = petCrouchWas; petCrouchWas = -1f; }
            petLevel = 0f;
            petHasTarget = false;
            return;
        }
        if(!petHasTarget || SelfActor() is not { } me) return;
        var actor = me.Address;
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return;
        var body = HandBody(actor);
        var s = SideName[petSide];
        int upper = BoneIndex(body, pose, $"j_ude_a_{s}"), fore = BoneIndex(body, pose, $"j_ude_b_{s}"), hand = BoneIndex(body, pose, $"j_te_{s}");
        if(upper < 0 || fore < 0 || hand < 0) return;
        if(!Read(pose, upper, out var shoulder, out _) || !Read(pose, fore, out var elbow, out _) || !Read(pose, hand, out var wrist, out _)) return;
        var toModel = Quaternion.Inverse(rootTurn);
        var target = Vector3.Transform(petTarget - rootAt, toModel) / rootScale;
        var armLength = Vector3.Distance(shoulder, elbow) + Vector3.Distance(elbow, wrist);
        if(!(armLength > 0.05f)) return;
        if(petCrouchWas < 0f) petCrouchWas = crouchLevel;
        // (out of the hand's reach: down further - knees, kneeling, folded over - till it is; well in reach: up a little)
        var need = Vector3.Distance(shoulder, target + Vector3.UnitY * 0.035f) / armLength;
        if(need > 0.92f) petLevel = MathF.Min(CrouchMost, petLevel + dt * 1.2f * MathF.Min(need - 0.85f, 1f) * 3f);
        else if(need < 0.7f) petLevel = MathF.Max(0f, petLevel - dt * 0.4f);
        crouchLevel = MathF.Max(petCrouchWas, petLevel * petW);
        // the stroke: back and forth over the head, the hand flat on it - the wrist a palm's length back from it
        var t = clock.Elapsed.TotalSeconds - petAt;
        var across = new Vector3(target.X - shoulder.X, 0f, target.Z - shoulder.Z);
        var reachWay = across.LengthSquared() > 1e-6f ? Vector3.Normalize(across) : Vector3.UnitZ;
        var stroke = (float)Math.Sin(t * Math.PI * 2 * 1.1) * 0.035f;
        var wristWanted = target + reachWay * (stroke - 0.07f) + Vector3.UnitY * 0.035f;
        wristWanted = Vector3.Lerp(wrist, wristWanted, SmoothStep(petW));
        var touched = new HashSet<int>();
        // (two bones: the upper arm turned so the elbow sits where the two lengths meet the wrist's spot, bending the way it already bends)
        float a = Vector3.Distance(shoulder, elbow), b = Vector3.Distance(elbow, wrist);
        var toTarget = wristWanted - shoulder;
        var d = Math.Clamp(toTarget.Length(), MathF.Abs(a - b) + 0.001f, (a + b) * 0.999f);
        if(toTarget.LengthSquared() < 1e-8f) return;
        var dir = Vector3.Normalize(toTarget);
        var bendWay = (elbow - shoulder) - dir * Vector3.Dot(elbow - shoulder, dir);
        if(bendWay.LengthSquared() < 1e-8f) bendWay = Vector3.Cross(dir, Vector3.UnitY);
        if(bendWay.LengthSquared() < 1e-8f) return;
        bendWay = Vector3.Normalize(bendWay);
        var cos = Math.Clamp((a * a + d * d - b * b) / (2 * a * d), -1f, 1f);
        var elbowWanted = shoulder + a * (dir * cos + bendWay * MathF.Sqrt(1 - cos * cos));
        RotateSubtree(body, pose, upper, shoulder, FromTo(elbow - shoulder, elbowWanted - shoulder), touched);
        if(!Read(pose, fore, out elbow, out _) || !Read(pose, hand, out wrist, out _)) return;
        RotateSubtree(body, pose, fore, elbow, FromTo(wrist - elbow, shoulder + dir * d - elbow), touched);
        // (the palm down on it)
        if(PalmNormal(body, pose, petSide, out var palm, out _, out _) && Read(pose, hand, out wrist, out _)) {
            var down = Quaternion.Slerp(Quaternion.Identity, FromTo(palm, -Vector3.UnitY), 0.85f * SmoothStep(petW));
            RotateSubtree(body, pose, hand, wrist, down, touched);
        }
    }
}
