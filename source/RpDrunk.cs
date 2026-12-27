using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using SlappyProps;

namespace GrabbySlappy;

// How drunk, how high, how full of coffee everyone is: yours by what you swallow and breathe in and what sobers you up, a pair's as they say. What
// that does: the body (RpTipsyBody.cs), your own screen (RpMood.cs), your ears (RpEars.cs), the lids here.
/// <param name="sways">Seconds, the same on every screen: everyone's sway goes by it.</param>
internal sealed class Tipsiness(Settings config, Dictionary<string, RemotePlayer> remotes, Tipsiness.Around around, Tipsiness.Seen seen, Func<double> sways) {
    /// <param name="Me">Who you are now: in GPose, who you pose as.</param>
    internal readonly record struct Around(Func<nint> Me, Func<Place> Now);
    /// <param name="Away">On a mount, in the water, a cutscene.</param>
    internal readonly record struct Place(bool Fights, bool Duty, bool Pvp, bool Cutscene, bool Swims, bool Away) {
        internal static Place Here() {
            var swims = Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.Swimming] || Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.Diving];
            return new(Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat] || Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.Casting], InDuty, InPvPMatch, InCutscene, swims,
                Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.Mounted] || swims || InCutscene);
        }
    }
    /// <summary>What of it is seen of somebody.</summary>
    /// <param name="Body">How heavy their lids are, how much of the sway shows on them, how much of it up the back (StandingBody.SwayOf).</param>
    /// <param name="OutLids">Passed out: how far those are shut then. Null: they aren't.</param>
    internal readonly record struct Seen(Func<nint, (float Lids, float Much, float Top)> Body, Func<nint, float?> OutLids);

    /// <summary>One person's, as it's shown: gone over to bit by bit.</summary>
    /// <param name="Seed">Whose sway it is: every screen works out the same from it.</param>
    internal readonly record struct Level(float Drunk, float High, float Wired, int Seed = 1, bool Walks = true) {
        internal bool Any => Drunk > 0 || High > 0 || Wired > 0;
    }

    private readonly RpTipsy mine = new();
    private readonly RpCaffeine caffeine = new();
    private readonly int seed = Random.Shared.Next(1, 60000);
    private readonly Dictionary<nint, Level> people = ByAddress.Map<Level>();
    private readonly HashSet<nint> said = new();                   // (this frame: whose it's known of, yours or a pair's)
    private double at;
    private volatile bool off, still, swims;

    /// <summary>Yours, as it is.</summary>
    internal float Drunk => mine.Drunk;
    internal float High => mine.High;
    internal float Wired => caffeine.Level;
    internal int Seed => seed;
    /// <summary>Your screen's and your ears': not now.</summary>
    internal bool Off => off;
    /// <summary>Nobody's body sways: against other players and in a cutscene.</summary>
    internal bool Still => still;
    /// <summary>You're in the water.</summary>
    internal bool Swims => swims;

    /// <summary>Everyone it shows on.</summary>
    internal Dictionary<nint, Level>.KeyCollection Everyone => people.Keys;
    /// <summary>How much of it shows on somebody now: nothing on whoever isn't one of Everyone.</summary>
    internal Level LevelOf(nint who) => people.GetValueOrDefault(who);

    /// <summary>(The UI, every frame) yours comes on and wears off; everyone's shown as much as it is. How long it's been, in seconds.</summary>
    internal float Update() {
        var now = clock.Elapsed.TotalSeconds;
        var dt = (float)Math.Clamp(now - at, 0, 2);
        at = now;
        mine.Step(dt, 1, config.RpWears);
        caffeine.Step(dt, config.RpWears);
        var here = around.Now();
        // (in a duty it always shows, the fights too: that's the fun of it. Not against other players)
        off = here.Away || here.Pvp || here.Fights && !here.Duty;
        (still, swims) = (here.Pvp || here.Cutscene, here.Swims);
        said.Clear();
        if(around.Me() is not 0 and var me) Shown(me, new(config.RpTipsyBody ? mine.Drunk : 0, config.RpTipsyBody ? mine.High : 0, config.RpCaffeineBody ? caffeine.Level : 0, seed, config.RpTipsyWalk));
        foreach(var remote in remotes.Values) if(remote.Owner != 0) Shown(remote.Owner, new(remote.Drink.Drunk, remote.Drink.High, remote.Drink.Wired, remote.Drink.TipsySeed, remote.Drink.TipsyWalks));
        // (no pair any more, and still there: it wears off them. In GPose the copies stand in: whoever they stand for is as before once it's over)
        if(!Client.IsGPosing) foreach(var (who, had) in people) if(!said.Contains(who)) Shown(who, had with { Drunk = 0, High = 0, Wired = 0 });
        List<nint>? gone = null;
        foreach(var (who, level) in people) if(!Presence.Has(who) || !level.Any) (gone ??= new()).Add(who);
        if(gone != null) foreach(var who in gone) people.Remove(who);
        return dt;

        void Shown(nint who, Level to) {
            said.Add(who);
            if(!config.Enabled) to = to with { Drunk = 0, High = 0, Wired = 0 };
            if(!people.TryGetValue(who, out var had) && (to is { Drunk: < .01f, High: < .01f, Wired: < .02f } || people.Count > 64 || !Presence.Has(who))) return;
            var k = 1 - MathF.Exp(-MathF.Min(dt, .1f) / 1.2f);
            float Eased(float from, float goes) => from + (goes - from) * k is var its && goes <= 0 && its < .004f ? 0 : its;
            people[who] = to with { Drunk = Eased(had.Drunk, to.Drunk), High = Eased(had.High, to.High), Wired = Eased(had.Wired, to.Wired) };
        }
    }

    /// <summary>(It failed) shown on nobody. How much there is in you stays.</summary>
    internal void Forget() => people.Clear();
    /// <summary>(Logged out) nothing in you, and nobody it shows on.</summary>
    internal void Clear() {
        mine.Sober();
        caffeine.Clear();
        Forget();
    }

    // ---- what goes in, and what helps

    /// <summary>Something of a drink's gone down: of yours: a pair says how drunk they are.</summary>
    internal void Drank(Prop p, float ml) {
        if(p.Wakes > 0) caffeine.Drank(ml * p.Wakes * config.RpHead);
        if(IsWater(p)) { var bottle = WaterDoes * ml / (p.Type == "rp_water" ? p.Capacity : 400); mine.Water(bottle); caffeine.Water(bottle); }
        else if(p.Strength >= .005f) mine.Drank(1, RpStrength.Drinks(ml, p.Strength, 2 * config.RpHead));
        // (coffee doesn't sober anyone up: it only feels like it. RpCaffeine.Edge)
        else if(p.Wakes <= 0) mine.Sobers(RpStrength.Sobers(ml, p.Strength));
    }
    private const float WaterDoes = 3.2f;                  // (a quarter of a bottle, and it's all gone)
    /// <summary>Water: a bottle of it, or a glass of something as clear, with nothing in it.</summary>
    private static bool IsWater(Prop p) => p.Strength < .005f && (p.Type == "rp_water" || p.Of == "water" || p.Inside.Cloud(.5f) < .1f && MathF.Min(p.Liquid.X, MathF.Min(p.Liquid.Y, p.Liquid.Z)) > .62f);

    /// <summary>A drag of a joint, of yours: by how much it was. By itself they come more often than anyone clicks: each counts for less.</summary>
    internal void Dragged(float took, bool byItself) => mine.Drag(.28f * took * (byItself ? .5f : 1) * config.RpHead);

    /// <summary>Drunk this much, from now on.</summary>
    internal void SetDrunk(float level) => mine.SetDrunk(level);

    /// <summary>/slappy caffeine: so many milligrams in you, now. "off": none. What to say to that; null: nothing.</summary>
    internal string? Command(string arg) {
        if(arg.Equals("off", StringComparison.OrdinalIgnoreCase)) { caffeine.Clear(); return null; }
        if(float.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out var mg) && float.IsFinite(mg)) caffeine.Set(mg);
        return $"{Feels()} - /slappy caffeine 300 (milligrams; a coffee is about 100), or off";
    }

    /// <summary>How you feel, in words.</summary>
    internal string Feels() {
        var feels = RpTipsy.Feels(mine.Drunk, mine.High);
        if(RpCaffeine.Name(caffeine.Level) is not { } name) return feels;
        return (mine.Drunk < .06f && mine.High < .04f ? char.ToUpperInvariant(name[0]) + name[1..] : feels + ", " + name) + FormattableString.Invariant($" ({caffeine.Mg:0} mg)");
    }

    // ---- what pairs are told: how drunk, how high, whose sway, whether they walk with it
    internal string State() {
        float drunk = config.RpTipsyBody ? mine.Drunk : 0, high = config.RpTipsyBody ? mine.High : 0, wired = config.RpCaffeineBody ? caffeine.Level : 0;
        if(drunk < .01f && high < .01f && wired < .02f) return string.Empty;
        // (the caffeine last, and only if there is any: an older version reads the first four)
        return string.Create(CultureInfo.InvariantCulture, $",\"rpt\":[{drunk:0.##},{high:0.##},{seed},{(config.RpTipsyWalk ? 1 : 0)}{(wired < .02f ? string.Empty : FormattableString.Invariant($",{wired:0.##}"))}]");
    }

    internal static void Receive(RemotePlayer remote, JsonElement d) {
        (remote.Drink.Drunk, remote.Drink.High, remote.Drink.Wired) = (0, 0, 0);
        if(!d.TryGetProperty("rpt", out var list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() < 4) return;
        if(!list[0].NumSingle(out var drunk) || !list[1].NumSingle(out var high) || !list[2].NumInt32(out var seed) || !list[3].NumInt32(out var walks) || !float.IsFinite(drunk + high)) return;
        (remote.Drink.Drunk, remote.Drink.High, remote.Drink.TipsySeed, remote.Drink.TipsyWalks) = (Math.Clamp(drunk, 0, 2), Math.Clamp(high, 0, 1), Math.Clamp(seed, 1, 60000), walks != 0);
        if(list.GetArrayLength() > 4 && list[4].NumSingle(out var wired) && float.IsFinite(wired)) remote.Drink.Wired = Math.Clamp(wired, 0, 1);
    }

    // ---- the lids: heavier the more there is in them

    internal float LidsOf(nint actor) {
        if(seen.OutLids(actor) is { } shut) return shut;
        var (lids, much, _) = seen.Body(actor);
        return lids * much * (1 - .55f * LevelOf(actor).Wired);
    }

    /// <summary>A face with heavy lids: on whatever there is of one.</summary>
    internal SignExpression FaceOf(nint actor, SignExpression face) {
        var lids = LidsOf(actor);
        // (caffeine: wide open, one lid jumping)
        var wide = seen.OutLids(actor) == null && LevelOf(actor) is { Wired: > .02f } level ? Jitters(level) : default;
        var top = wide == default ? 0 : seen.Body(actor).Top;
        if(lids < .02f && top <= 0) return face;
        if(face.Weight <= 0) face = new SignExpression(Gesture.None, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0) { Prop = true };
        if(top > 0) face = face with { Wide = wide.Wide * top * (1 - lids) / MathF.Max(face.Weight, .3f), LidLeft = Math.Clamp(wide.LidLeft * top / MathF.Max(face.Weight, .3f), 0, 1), LidRight = Math.Clamp(wide.LidRight * top / MathF.Max(face.Weight, .3f), 0, 1) };
        if(lids < .02f) return face;
        return face with { Lids = Math.Clamp(MathF.Max(face.Lids, lids / MathF.Max(face.Weight, .3f)), 0, 1) };
    }

    /// <summary>What caffeine does to a body with that much of it, this moment.</summary>
    internal RpCaffeine.Jitters Jitters(in Level level) => level.Wired > 0 ? RpCaffeine.Body(sways(), (uint)level.Seed, level.Wired, level.Drunk) : default;

    /// <summary>What a hand that holds something shakes by (its own way: over, up and down, sideways - degrees).</summary>
    internal Vector3 Shakes(nint who, bool left) {
        if(LevelOf(who) is not { Wired: > .02f } level) return default;
        var j = Jitters(level);
        return (left ? j.HandLeft : j.HandRight) * SmoothStep(seen.Body(who).Top);
    }
}
