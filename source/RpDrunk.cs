using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Dalamud.Game.ClientState.Conditions;
using SlappyProps;

namespace GrabbySlappy;

// How drunk and how high everyone is: yours by what you swallow and breathe in and what sobers you up, a pair's as they say. What that
// does: the body (RpTipsyBody.cs), your own screen (RpMood.cs), the lids here.
public sealed partial class Plugin {
    private readonly RpTipsy tipsy = new();
    private readonly int tipsySeed = Random.Shared.Next(1, 60000);   // (whose sway it is: every screen works out the same from it)
    private double tipsyAt;
    private volatile bool tipsyOffNow;                     // (the screen)
    private volatile bool tipsyStill, tipsySwims;          // (the bodies: everywhere but against other players and in a cutscene)

    /// <summary>One person's, as it's shown: gone over to bit by bit.</summary>
    internal sealed class Tipsy {
        public float Drunk, High, Wired, Weight, Top;             // (Weight: the hips and the legs, where they're its to move. Top: the back, the neck, the head)
        public float Back = 1, Held;                       // (how much of the back's its to move, how far the head has to stay where it is: eased)
        public float Sat, Stands, Near;                    // (caffeine: sat down - only the legs are its to move then; the feet are down; something's at the lips. All eased)
        public int Seed = 1, Seen;
        public bool Walks = true;
        public readonly RpTipsyWalk Walk = new();
        public float Lids;
        public float Low;                                   // (the hips let down so far, for legs that wouldn't reach: eased)
        public bool OnlyLeans;                             // (here for that alone)
        public bool Leant;                                 // (gone up to something a hand's on, leant to it: SurfaceBody.cs)
        public bool Leg0;                                  // (the legs' pose has been ours: put back as it was once more)
    }
    private readonly Dictionary<nint, Tipsy> tipsies = ByAddress.Map<Tipsy>();

    /// <summary>Not shown for now. In a duty it always is, the fights too: that's the fun of it. (Not against other players.)</summary>
    internal static bool TipsyOff(bool fights, bool duty, bool pvp, bool elsewhere) => elsewhere || pvp || fights && !duty;

    /// <summary>(The UI, every frame) yours comes on and wears off; everyone's shown as much as it is.</summary>
    private void UpdateTipsy() {
        var now = clock.Elapsed.TotalSeconds;
        var dt = (float)Math.Clamp(now - tipsyAt, 0, 2);
        tipsyAt = now;
        tipsy.Step(dt, 1, config.RpWears);
        caffeine.Step(dt, config.RpWears);
        tipsyOffNow = TipsyOff(Conditions[ConditionFlag.InCombat] || Conditions[ConditionFlag.Casting], InDuty, InPvPMatch,
            Conditions[ConditionFlag.Mounted] || Conditions[ConditionFlag.Swimming] || Conditions[ConditionFlag.Diving] || InCutscene);
        (tipsyStill, tipsySwims) = (InPvPMatch || InCutscene, Conditions[ConditionFlag.Swimming] || Conditions[ConditionFlag.Diving]);
        if(SelfActor() is { } me) Shown(me.Address, config.RpTipsyBody ? tipsy.Drunk : 0, config.RpTipsyBody ? tipsy.High : 0, config.RpCaffeineBody ? caffeine.Level : 0, tipsySeed, config.RpTipsyWalk);
        foreach(var remote in remotes.Values) if(remote.Owner != 0) Shown(remote.Owner, remote.Drunk, remote.High, remote.Wired, remote.TipsySeed, remote.TipsyWalks);
        List<nint>? gone = null;
        foreach(var (who, t) in tipsies) if(!ObjectAlive(who) || t.Drunk <= 0 && t.High <= 0 && t.Wired <= 0 && t.Weight <= 0 && t.Top <= 0 && t.Sat <= 0 && !t.Leant) (gone ??= new()).Add(who);
        if(gone != null) foreach(var who in gone) tipsies.Remove(who);
        UpdateMood(dt);
        UpdateEars(dt);

        void Shown(nint who, float drunk, float high, float wired, int seed, bool walks) {
            if(!config.Enabled) (drunk, high, wired) = (0, 0, 0);
            if(!tipsies.TryGetValue(who, out var t)) {
                if(drunk < .01f && high < .01f && wired < .02f || tipsies.Count > 64 || !ObjectAlive(who)) return;
                tipsies[who] = t = new Tipsy();
            }
            (t.Seed, t.Walks) = (seed, walks);
            var k = 1 - MathF.Exp(-MathF.Min(dt, .1f) / 1.2f);
            t.Drunk += (drunk - t.Drunk) * k;
            t.High += (high - t.High) * k;
            t.Wired += (wired - t.Wired) * k;
            if(drunk <= 0 && t.Drunk < .004f) t.Drunk = 0;
            if(high <= 0 && t.High < .004f) t.High = 0;
            if(wired <= 0 && t.Wired < .004f) t.Wired = 0;
        }
    }

    /// <summary>Something of a drink's gone down: only yours counts here, a pair says how drunk they are.</summary>
    private void RpDrank(Prop p, float ml) {
        if(SelfActor()?.Address != RpWhoHas(p)) return;
        CaffeineDrank(p, ml);
        if(RpWater(p)) { var bottle = WaterDoes * ml / (p.Type == "rp_water" ? p.Capacity : 400); tipsy.Water(bottle); caffeine.Water(bottle); }
        else if(p.Strength >= .005f) tipsy.Drank(1, RpStrength.Drinks(ml, p.Strength, 2 * config.RpHead));
        // (coffee doesn't sober anyone up: it only feels like it. RpCaffeine.Edge)
        else if(p.Wakes <= 0) tipsy.Sobers(RpStrength.Sobers(ml, p.Strength));
    }
    private const float WaterDoes = 3.2f;                  // (a quarter of a bottle, and it's all gone)
    /// <summary>Water: a bottle of it, or a glass of something as clear, with nothing in it.</summary>
    internal static bool RpWater(Prop p) => p.Strength < .005f && (p.Type == "rp_water" || p.Of == "water" || p.Inside.Cloud(.5f) < .1f && MathF.Min(p.Liquid.X, MathF.Min(p.Liquid.Y, p.Liquid.Z)) > .62f);

    private void RpDragged(Prop p) {
        if(SelfActor()?.Address == RpWhoHas(p) && p.Like == "rp_joint")
            // (by how much it was. By itself they come more often than anyone clicks: each counts for less)
            tipsy.Drag(.28f * p.Took * (rpItems.TryGetValue(p.Id, out var item) && item.Auto ? .5f : 1) * config.RpHead);
    }

    // ---- what pairs are told: how drunk, how high, whose sway, whether they walk with it
    private string TipsyState() {
        float drunk = config.RpTipsyBody ? tipsy.Drunk : 0, high = config.RpTipsyBody ? tipsy.High : 0, wired = config.RpCaffeineBody ? caffeine.Level : 0;
        if(drunk < .01f && high < .01f && wired < .02f) return string.Empty;
        // (the caffeine last, and only if there is any: an older version reads the first four)
        return string.Create(CultureInfo.InvariantCulture, $",\"rpt\":[{drunk:0.##},{high:0.##},{tipsySeed},{(config.RpTipsyWalk ? 1 : 0)}{(wired < .02f ? string.Empty : FormattableString.Invariant($",{wired:0.##}"))}]");
    }

    internal static void ReceiveTipsy(RemotePlayer remote, JsonElement d) {
        (remote.Drunk, remote.High, remote.Wired) = (0, 0, 0);
        if(!d.TryGetProperty("rpt", out var list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() < 4) return;
        if(!list[0].NumSingle(out var drunk) || !list[1].NumSingle(out var high) || !list[2].NumInt32(out var seed) || !list[3].NumInt32(out var walks) || !float.IsFinite(drunk + high)) return;
        (remote.Drunk, remote.High, remote.TipsySeed, remote.TipsyWalks) = (Math.Clamp(drunk, 0, 2), Math.Clamp(high, 0, 1), Math.Clamp(seed, 1, 60000), walks != 0);
        if(list.GetArrayLength() > 4 && list[4].NumSingle(out var wired) && float.IsFinite(wired)) remote.Wired = Math.Clamp(wired, 0, 1);
    }

    // ---- the lids: heavier the more there is in you
    private float TipsyLids(nint actor) => outBodies.TryGetValue(actor, out var o) ? OutLids(o) : tipsies.TryGetValue(actor, out var t) ? t.Lids * MathF.Max(t.Weight, t.Top) * (1 - .55f * t.Wired) : 0;

    /// <summary>Passed out: shut, and up again a little before they are.</summary>
    private static float OutLids(OutBody o) {
        var t = (float)(RpClock - o.At);
        return o.Stage switch { RpSleepy.Stage.Going => Math.Clamp(.4f + t / 1.2f, 0, 1), RpSleepy.Stage.Out => 1, _ => Math.Clamp(1.1f - t / 3, .35f, 1) };
    }

    /// <summary>A face with heavy lids: on whatever there is of one.</summary>
    private SignExpression TipsyFace(nint actor, SignExpression face) {
        var lids = TipsyLids(actor);
        // (caffeine: wide open, one lid jumping)
        var wide = !outBodies.ContainsKey(actor) && tipsies.TryGetValue(actor, out var t) && t.Wired > .02f ? CaffeineBody(t) : default;
        var top = wide == default ? 0 : tipsies[actor].Top;
        if(lids < .02f && top <= 0) return face;
        if(face.Weight <= 0) face = new SignExpression(Gesture.None, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0) { Prop = true };
        if(top > 0) face = face with { Wide = wide.Wide * top * (1 - lids) / MathF.Max(face.Weight, .3f), LidLeft = Math.Clamp(wide.LidLeft * top / MathF.Max(face.Weight, .3f), 0, 1), LidRight = Math.Clamp(wide.LidRight * top / MathF.Max(face.Weight, .3f), 0, 1) };
        if(lids < .02f) return face;
        return face with { Lids = Math.Clamp(MathF.Max(face.Lids, lids / MathF.Max(face.Weight, .3f)), 0, 1) };
    }
}
