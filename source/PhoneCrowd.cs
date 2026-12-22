using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// Everyone around looking at the phone's camera: their eyes, head and neck, and the back a little for one off to a side.
// On your screen only - nothing of it is sent. Each turns in their own time; one with their back to you, lying down, or
// busy with something the plugin has them in is left as they are.
public sealed partial class Plugin {
    private sealed class CrowdLook {
        public readonly Body Body;
        public readonly float Quick;        // (how fast they turn)
        public float Wait;                  // (seconds till they notice)
        public float Weight, Back, Round;
        public bool Looks;
        public Vector3 Lens;                // (what they look at - or did last, looking away again)
        public readonly Dictionary<int, (hkQsTransformf Base, hkQsTransformf Result)> Written = new();
        public CrowdLook(nint actor) {
            Body = new Body { Actor = actor };
            var own = new Random(HashCode.Combine(actor));
            Quick = 1.6f + 1.8f * own.NextSingle();
            Wait = .7f * own.NextSingle();
        }
    }
    private const int CrowdMost = 24;
    private const float CrowdLeast = 1, CrowdFurthest = 25, CrowdUsual = 8;   // (how near you they have to be, as the slider goes)
    private readonly Dictionary<nint, CrowdLook> crowd = new();
    private volatile nint[] crowdNear = Array.Empty<nint>();   // (who's round you - looked for by the UI)
    private DateTime crowdLookedFor;
    private readonly PhonePose crowdEyes = new() { EyesMost = 34 };

    /// <summary>(UI) the people nearest you, a few times a second.</summary>
    private void FindCrowd() {
        if(!config.PhoneCrowd || !phoneUp) { if(crowdNear.Length > 0) crowdNear = Array.Empty<nint>(); return; }
        if((DateTime.UtcNow - crowdLookedFor).TotalSeconds < .3 || SelfActor() is not { } me) return;
        crowdLookedFor = DateTime.UtcNow;
        var within = Math.Clamp(config.PhoneCrowdWithin, CrowdLeast, CrowdFurthest);
        var near = new List<(float Far, nint Who)>();
        foreach(var o in Objects) {
            if(o is not Dalamud.Game.ClientState.Objects.Types.ICharacter || o.Address == 0 || o.Address == me.Address || IsStandIn(o.Address)) continue;
            var far = Vector3.Distance(o.Position, me.Position);
            if(far <= within) near.Add((far, o.Address));
        }
        near.Sort((a, b) => a.Far.CompareTo(b.Far));
        if(near.Count > CrowdMost) near.RemoveRange(CrowdMost, near.Count - CrowdMost);
        crowdNear = near.ConvertAll(n => n.Who).ToArray();
    }

    /// <summary>How near they have to be: a small strip over the zoom's (no room there: under the bar), while they look.
    /// Its top's handed back, as the zoom's is.</summary>
    private float DrawCrowdRange(Vector2 bar, Vector2 barSize, float top, ImGuiViewportPtr viewport, float pad, float height, Vector2 barAt, bool zoomUnder) {
        if(!config.PhoneCrowd) return top;
        var gap = 5 * UiScale;
        var slider = MathF.Ceiling(height * .62f);
        var size = new Vector2(MathF.Round(barSize.X * .46f), slider + pad * 1.2f);
        var at = new Vector2(bar.X + MathF.Round((barSize.X - size.X) / 2), top - size.Y - gap);
        var above = at.Y >= viewport.Pos.Y;
        if(!above) at.Y = bar.Y + barSize.Y + gap + (zoomUnder ? PhoneZoomTall(pad, height) + gap : 0);
        ImGui.SetNextWindowPos(at, ImGuiCond.Always);
        ImGui.SetNextWindowSize(size, ImGuiCond.Always);
        ImGui.PushStyleColor(ImGuiCol.SliderGrab, new Vector4(.54f, .4f, .8f, 1));
        ImGui.PushStyleColor(ImGuiCol.SliderGrabActive, new Vector4(.7f, .55f, 1, 1));
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, new Vector4(.16f, .15f, .23f, 1));
        ImGui.PushStyleColor(ImGuiCol.FrameBgActive, new Vector4(.2f, .18f, .29f, 1));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(pad, pad * .6f));
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(gap, MathF.Max(1, (slider - ImGui.GetFontSize()) / 2)));
        if(ImGui.Begin("##slappyphonecrowd", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings |
            ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoNav)) {
            ImGui.SetNextItemWidth(size.X - 2 * pad);
            var within = Math.Clamp(config.PhoneCrowdWithin, CrowdLeast, CrowdFurthest);
            if(ImGui.SliderFloat("##phonecrowdwithin", ref within, CrowdLeast, CrowdFurthest, "Within %.0f m", ImGuiSliderFlags.NoInput)) {
                config.PhoneCrowdWithin = MathF.Round(within);
                crowdLookedFor = default;   // (seen at once)
            }
            if(ImGui.IsItemDeactivatedAfterEdit()) Save();
            if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) { config.PhoneCrowdWithin = CrowdUsual; crowdLookedFor = default; Save(); }
            if(ImGui.IsItemHovered()) PluginTip.Text("How close people have to be to look at the camera.");
            else if(ImGui.IsMouseClicked(ImGuiMouseButton.Left) && ImGui.IsWindowHovered()) {
                phoneBarPress = ImGui.GetIO().MousePos;
                phoneBarPressAt = barAt;
            }
            if(phoneBarMoving) ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
        }
        ImGui.End();
        ImGui.PopStyleVar(2);
        ImGui.PopStyleColor(4);
        return above ? at.Y : top;
    }

    private bool CrowdBusy(nint who) {
        if(phoneWeight.ContainsKey(who) || kissWeight.ContainsKey(who) || kissStances.ContainsKey(who) || carryPosed.Contains(who) || carryCarriers.Contains(who)) return true;
        foreach(var (from, on, _, _) in dpsNow) if(from == who || on == who) return true;
        foreach(var o in oralNow) if(o.On == who || o.From == who) return true;
        return false;
    }

    /// <summary>(Bone update, after the phones) the crowd's heads.</summary>
    private void ApplyCrowd() {
        var near = crowdNear;
        if(near.Length == 0 && crowd.Count == 0) return;
        var on = config.PhoneCrowd && phoneUp && CameraPosition(out var camera);
        if(!CameraPosition(out camera)) return;
        if(on) foreach(var who in near) if(!crowd.ContainsKey(who) && ObjectAlive(who)) crowd[who] = new CrowdLook(who);
        var dt = Math.Clamp(lastDt, 0, .1f);
        List<nint>? gone = null;
        foreach(var (who, look) in crowd)
            if(!ObjectAlive(who) || CrowdBusy(who) || !LookAtCamera(who, look, camera, on && Array.IndexOf(near, who) >= 0, dt)) (gone ??= new()).Add(who);
        if(gone != null) foreach(var who in gone) { crowd.Remove(who); phoneFace.Remove(who); }
    }

    /// <summary>One of them turned to it. False: done with them.</summary>
    private unsafe bool LookAtCamera(nint who, CrowdLook look, Vector3 camera, bool wanted, float dt) {
        var pose = Pose(who, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(who, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var body = look.Body;
        int spine = BoneIndex(body, pose, TwistJoints[0]), chest = BoneIndex(body, pose, "j_sebo_c"), neck = BoneIndex(body, pose, "j_kubi"), head = BoneIndex(body, pose, "j_kao");
        if(spine < 0 || chest < 0 || neck < 0 || head < 0) return false;
        // (hands posed on them already: the back's left alone - it'd take the hands off what they hold)
        var headOnly = handsPosedNow.ContainsKey(who);
        var tree = Subtree(body, pose, headOnly ? neck : spine);
        // (not animated again since: as it was before our turn, not turned a second time)
        var first = BoneAt(pose, neck, hkaPose.PropagateOrNot.DontPropagate);
        if(first == null) return false;
        var again = look.Written.TryGetValue(neck, out var had) && MathF.Abs(Quaternion.Dot(Q(first->Rotation), Q(had.Result.Rotation))) > 1 - 1e-7f
            && MathF.Abs(Quaternion.Dot(Q(had.Base.Rotation), Q(had.Result.Rotation))) < 1 - 1e-6f;
        var starts = new Dictionary<int, hkQsTransformf>(tree.Length);
        foreach(var index in tree) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return false;
            if(again && look.Written.TryGetValue(index, out var was)) *bone = was.Base;
            starts[index] = *bone;
        }
        if(!Read(pose, chest, out var chestAt, out var chestTurn) || !Read(pose, head, out _, out _)) return false;
        var chestFull = Quaternion.Normalize(chestTurn * Quaternion.Inverse(RestTurn(pose, chest)));
        var ahead = Vector3.Transform(Vector3.UnitZ, chestFull);
        var upright = Vector3.Transform(Vector3.UnitY, chestFull).Y > .57f && ahead.X * ahead.X + ahead.Z * ahead.Z > .05f;
        if(wanted) look.Lens = camera;
        var lens = Vector3.Transform(look.Lens - rootAt, Quaternion.Inverse(rootTurn)) / rootScale;
        var off = lens - chestAt;
        if(upright && off.X * off.X + off.Z * off.Z > .01f) look.Round = RoundFrom(look.Round, MathF.Atan2(off.X, off.Z) - MathF.Atan2(ahead.X, ahead.Z));
        // (behind them: not looked round for; one looking already gives up a little further round)
        const float degree = MathF.PI / 180;
        look.Looks = wanted && upright && MathF.Abs(look.Round) < (look.Looks ? 140 : 125) * degree;
        if(look.Looks && look.Wait > 0) look.Wait -= dt;
        look.Weight = Math.Clamp(look.Weight + (look.Looks && look.Wait <= 0 ? dt : -dt) * look.Quick, 0, 1);
        if(look.Weight <= 0) {
            look.Back = 0;
            look.Written.Clear();
            phoneFace.Remove(who);
            return wanted;
        }
        var w = SmoothStep(look.Weight);
        var touched = new HashSet<int>();
        var back = headOnly ? 0 : MathF.Sign(look.Round) * MathF.Min(MathF.Max(MathF.Abs(look.Round) - 35 * degree, 0) * .5f, 40 * degree);
        look.Back += (back - look.Back) * (1 - MathF.Exp(-dt * 4));
        if(!headOnly && MathF.Abs(look.Back) > .002f) {
            for(var j = 0; j < TwistJoints.Length; j++) {
                var joint = BoneIndex(body, pose, TwistJoints[j]);
                if(joint >= 0 && Read(pose, joint, out var pivot, out _))
                    RotateSubtree(body, pose, joint, pivot, Quaternion.CreateFromAxisAngle(Vector3.UnitY, look.Back * TwistShare[j]), touched);
            }
            chestFull = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitY, look.Back) * chestFull);
        }
        FaceLens(who, body, pose, neck, head, lens, chestFull, touched);
        if(w < .999f)
            foreach(var index in touched) {
                var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
                if(bone != null && starts.TryGetValue(index, out var start)) *bone = Blend(start, *bone, w);
            }
        MoveHungSkeletons(who, pose, starts);
        if(Read(pose, head, out _, out var skull)) LookEyesAt(who, lens, w, crowdEyes, skull, RestTurn(pose, head));
        look.Written.Clear();
        foreach(var index in tree) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone != null) look.Written[index] = (starts[index], *bone);
        }
        phoneTurnedAt[who] = renderFrame;   // (a hand on them: put on them as they're turned - PhoneHands.cs)
        return true;
    }

    // (each face's head and eye bones, by its skeleton: looked for once - every name read each frame, for a crowd, is a lot)
    private readonly Dictionary<nint, (int Head, int Left, int Right)> eyeBonesOf = new();
    private unsafe (int Head, int Left, int Right) EyeBonesIn(hkaSkeleton* skeleton) {
        if(eyeBonesOf.TryGetValue((nint)skeleton, out var known) && known.Head < skeleton->Bones.Length && known.Left < skeleton->Bones.Length && known.Right < skeleton->Bones.Length) return known;
        var found = (Head: -1, Left: -1, Right: -1);
        var bones = skeleton->Bones;
        for(var i = 0; i < bones.Length; i++)
            switch(bones[i].Name.String) { case "j_kao": found.Head = i; break; case "j_f_eye_l": found.Left = i; break; case "j_f_eye_r": found.Right = i; break; }
        if(eyeBonesOf.Count > 256) eyeBonesOf.Clear();
        return eyeBonesOf[(nint)skeleton] = found;
    }
}
