using System;
using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using SlappyProps;

namespace GrabbySlappy;

// Too much coffee, in the game: a heel that won't stay down, hands that shake - what they hold, too -, shoulders up, a head that's
// everywhere at once, wide eyes. Everyone who's paired sees it. And your own screen. What there is of it, and how it goes: RpCaffeine.cs.
public sealed partial class Plugin {
    private readonly RpCaffeine caffeine = new();
    private readonly RpCaffeine.Edge caffeineEdge = new();
    private float moodWired;

    // ---- what goes in: a mouthful of something, water
    private void CaffeineDrank(Prop p, float ml) { if(p.Wakes > 0) caffeine.Drank(ml * p.Wakes * config.RpHead); }

    private string CaffeineFeels() {
        var feels = RpTipsy.Feels(tipsy.Drunk, tipsy.High);
        if(RpCaffeine.Name(caffeine.Level) is not { } name) return feels;
        return (tipsy.Drunk < .06f && tipsy.High < .04f ? char.ToUpperInvariant(name[0]) + name[1..] : feels + ", " + name) + FormattableString.Invariant($" ({caffeine.Mg:0} mg)");
    }

    /// <summary>/slappy caffeine: so many milligrams in you, now. "off": none.</summary>
    private void CaffeineCommand(string arg) {
        if(arg.Equals("off", StringComparison.OrdinalIgnoreCase)) { caffeine.Clear(); return; }
        if(float.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out var mg) && float.IsFinite(mg)) caffeine.Set(mg);
        Chat.Print($"[Slappy & Grabby] {CaffeineFeels()} - /slappy caffeine 300 (milligrams; a coffee is about 100), or off");
    }

    // ---- your own screen (UpdateMood)
    private RpCaffeine.Screen CaffeineScreen(float dt, bool off) {
        var to = off ? 0 : caffeine.Level;
        moodWired += (to - moodWired) * (1 - MathF.Exp(-MathF.Min(dt, .1f) / (off ? .25f : 1.4f)));
        if(to <= 0 && moodWired < .004f) moodWired = 0;
        var seen = caffeineEdge.Step(dt, clock.Elapsed.TotalSeconds, (uint)tipsySeed, moodWired, config.RpScreenCaffeine, moodDrunk, moodHigh, (RpCaffeine.Looks)config.RpCaffeineLooks, config.RpScreenCalm);
        // (your heart, in your own ears only: with each beat that's seen, quietly)
        if(!off && caffeineEdge.Beats > .02f) DpsSoundPlay(0, DpsHeartSound, null, .10f + .16f * caffeineEdge.Beats, 0, 30f);
        return seen;
    }

    private void CaffeineSettings(float wide, float em, ref bool save) {
        var seen = config.RpScreenCaffeine * 100;
        if(PanelSlider("Caffeine screen", ref seen, 0, 100, 100, seen < .5f ? "off" : "%.0f%%", "Your own screen only. Too much coffee. With drink in you as well, you see less of that.", wide, ref save)) config.RpScreenCaffeine = seen / 100;
        ImGui.BeginDisabled(config.RpScreenCaffeine <= 0);
        if(ImGui.Selectable("What it looks like", false, ImGuiSelectableFlags.DontClosePopups)) ImGui.OpenPopup("##rpcaffeine");
        ImGui.EndDisabled();
        if(!PluginTip.BeginPopup("##rpcaffeine")) return;
        foreach(var (which, name, tip) in RpCaffeine.Ways) {
            var on = (config.RpCaffeineLooks & (int)which) != 0;
            if(UiToggle(name, ref on)) { config.RpCaffeineLooks ^= (int)which; save = true; }
            if(ImGui.IsItemHovered()) PluginTip.Text(tip);
        }
        PluginTip.EndPopup();
    }

    // ---- the body (TipsyBody)
    private RpCaffeine.Jitters CaffeineBody(Tipsy t) => t.Wired > 0 ? RpCaffeine.Body(RpClock, (uint)t.Seed, t.Wired, t.Drunk) : default;

    /// <summary>How near something they hold is to their lips, 0 to 1: the head stays with it then.</summary>
    private float RpAtLips(nint who) {
        var near = 0f;
        foreach(var item in rpItems.Values) if(item.P.Owner == who && item.P.Side != null && !item.P.Placed) near = MathF.Max(near, item.P.Near);
        return Math.Clamp(near, 0, 1);
    }

    /// <summary>What a hand that holds something shakes by (its own way: over, up and down, sideways - degrees).</summary>
    private Vector3 CaffeineShakes(nint who, bool left) {
        if(rpItems.Count == 0 || !tipsies.TryGetValue(who, out var t) || t.Wired <= .02f) return default;
        var j = CaffeineBody(t);
        return (left ? j.HandLeft : j.HandRight) * SmoothStep(t.Top);
    }

    private static readonly string[][] DrumFingers = [["j_hito_a_l", "j_naka_a_l", "j_kusu_a_l", "j_ko_a_l"], ["j_hito_a_r", "j_naka_a_r", "j_kusu_a_r", "j_ko_a_r"]];
    private static readonly string[] BallOfFoot = ["j_asi_e_l", "j_asi_e_r"], ShoulderBone = ["j_sako_l", "j_sako_r"], UpperArm = ["j_ude_a_l", "j_ude_a_r"], HandBone = ["j_te_l", "j_te_r"];

    /// <summary>A heel up over the ball of its foot: how the foot's turned for that, and where the ankle goes. None on a foot that isn't flat
    /// under its knee: crossed legs, lying down.</summary>
    private unsafe Quaternion HeelUp(Body body, hkaPose* pose, int side, Vector3 knee, Vector3 ankle, float unit, float much, out Vector3 by) {
        by = default;
        if(much <= .002f) return Quaternion.Identity;
        var toe = BoneIndex(body, pose, BallOfFoot[side]);
        if(toe < 0 || !Read(pose, toe, out var ball, out _)) return Quaternion.Identity;
        var foot = ball - ankle; var level = new Vector3(foot.X, 0, foot.Z);
        // (flat: the ball ahead of the ankle and hardly lower. Under the knee: that well above it)
        var flat = Math.Clamp((level.Length() - .8f * MathF.Abs(foot.Y + .05f * unit)) / (.03f * unit), 0, 1) * Math.Clamp(((knee.Y - ankle.Y) / unit - .18f) / .08f, 0, 1);
        if(flat <= 0) return Quaternion.Identity;
        var axis = SafeNormal(Vector3.Cross(Vector3.UnitY, level), Vector3.UnitX);
        var up = Quaternion.CreateFromAxisAngle(axis, much * flat * 25 * MathF.PI / 180);
        by = ball + Vector3.Transform(-foot, up) - ankle;
        return up;
    }

    /// <summary>The shoulders up, the hands and their fingers: whatever's still put there after this - a hold, a sign, a prop - goes over it.</summary>
    private unsafe void JitterArms(Body body, hkaPose* pose, in RpCaffeine.Jitters j, double now, float much) {
        if(much <= .002f) return;
        const float D = MathF.PI / 180;
        for(var side = 0; side < 2; side++) {
            var sign = side == 0 ? 1 : -1;
            int collar = BoneIndex(body, pose, ShoulderBone[side]), hand = BoneIndex(body, pose, HandBone[side]);
            var up = side == 0 ? j.Shoulders.X : j.Shoulders.Y;
            if(collar >= 0 && Read(pose, collar, out var at, out _)) {
                var shrug = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, sign * up * much * D);
                RotateSubtree(body, pose, collar, at, shrug, kissTouched);
                // (the arm hangs from it as it did)
                var arm = BoneIndex(body, pose, UpperArm[side]);
                if(arm >= 0 && Read(pose, arm, out var joint, out _)) RotateSubtree(body, pose, arm, joint, Quaternion.Inverse(shrug), kissTouched);
            }
            var shake = (side == 0 ? j.HandLeft : j.HandRight) * (much * D);
            if(hand < 0 || !Read(pose, hand, out var wrist, out _)) continue;
            RotateSubtree(body, pose, hand, wrist, Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitX, shake.Y) * Quaternion.CreateFromAxisAngle(Vector3.UnitY, shake.X * .5f) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, shake.Z)), kissTouched);
            var drums = (side == 0 ? j.Drums.X : j.Drums.Y) * much;
            if(drums <= .01f) continue;
            // (the fingers, one after the other: lifted off whatever they rest on, about the line across the knuckles)
            int first = BoneIndex(body, pose, DrumFingers[side][0]), last = BoneIndex(body, pose, DrumFingers[side][3]);
            if(first < 0 || last < 0 || !Read(pose, first, out var index, out _) || !Read(pose, last, out var little, out _)) continue;
            var across = SafeNormal(index - little, Vector3.UnitX);
            for(var finger = 0; finger < 4; finger++) {
                var bone = BoneIndex(body, pose, DrumFingers[side][finger]);
                if(bone >= 0 && Read(pose, bone, out var knuckle, out _)) RotateSubtree(body, pose, bone, knuckle, Quaternion.CreateFromAxisAngle(across, sign * RpCaffeine.Drum(now + side * 3.3, finger, drums) * D), kissTouched);
            }
        }
    }
}
