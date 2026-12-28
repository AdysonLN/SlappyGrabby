using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Ape.Posing;
using Dalamud.Game.ClientState.Keys;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// Passed out: too many of them (RpSleepy.cs), or because they say so. Yours decides itself, a pair's says it. How it's drawn: the falls in
// RpOutPose.cs, over whatever the game plays; where someone is stays the game's. While they're out nobody starts anything with them but
// waking them up, a hand on the shoulder, carrying them off.
/// <param name="ends">What goes on with you, and ends as you go down.</param>
/// <param name="clock">Seconds, the same on every screen.</param>
internal sealed class PassedOut(Settings config, Tipsiness tipsiness, Dictionary<string, RemotePlayer> remotes, PassedOut.Around around, PassedOut.Limbs limbs, PassedOut.End[] ends, Func<double> clock) {
    /// <param name="Me">Who you are now: in GPose, who you pose as.</param>
    /// <param name="Pairs">The pair a character is, their copy too.</param>
    /// <param name="Kept">A duty, a fight, GPose, another plugin's animation with you in it: nobody passes out now, and whoever's out gets up.</param>
    internal readonly record struct Around(Func<nint> Me, Pairs Pairs, Func<bool> Kept);

    /// <param name="Sits">Whether they're sat down, and whether they lean on something.</param>
    /// <param name="Shape">Which of its bones the floor poses know.</param>
    /// <param name="Done">What's been turned is kept track of.</param>
    internal unsafe readonly record struct Limbs(Func<nint, (bool Down, bool Leans)> Sits, ShapeOf Shape, Posed Done);
    internal unsafe delegate FightSkeleton ShapeOf(hkaPose* pose, int count);

    /// <summary>Something that ends as you go down: what it is, for the log, and how. Each on its own: one that fails doesn't keep the others going.</summary>
    internal readonly record struct End(string What, Action<nint> Now);

    // ---------------------------------------------------------------- who's out: asked by whoever has to know, on any thread

    /// <summary>All of it at one moment, never changed again: another one takes its place.</summary>
    private sealed class Cold(HashSet<nint> shown, bool me) {
        private readonly HashSet<nint> who = shown;
        internal bool Me => me;
        internal bool Has(nint one) => who.Contains(one);
        internal bool Same(Dictionary<nint, OutBody> now, bool meNow) {
            if(me != meNow || who.Count != now.Count) return false;
            foreach(var (one, _) in now) if(!who.Contains(one)) return false;
            return true;
        }
    }
    private static readonly Cold nobody = new(new(), false);
    private static volatile Cold cold = nobody;

    /// <summary>Out cold, or on the way there or back: nothing's started with them, nothing goes on - no DPS, no kiss, nothing below a shoulder or a hand.</summary>
    internal static bool Is(nint who) => cold.Has(who);
    /// <summary>...and you: then nothing with anyone.</summary>
    internal static bool Me => cold.Me;

    private static void Tell(Dictionary<nint, OutBody> shown, bool me) {
        if(!cold.Same(shown, me)) cold = shown.Count == 0 && !me ? nobody : new([.. shown.Keys], me);
    }

    // ---------------------------------------------------------------- yours, and everyone's

    private readonly RpSleepy sleepy = new();
    private OutBody? mine;
    private readonly Dictionary<nint, OutBody> shown = ByAddress.Map<OutBody>();
    private int looked;                                          // (how often it's been worked out who's shown)
    private bool moves;                                          // (a movement key's held)
    private RpSleepy.Stage stageWas;
    private readonly Retry keysSaid = new();                     // (what went wrong with the keys: not in the log every tick)
    private readonly Dictionary<int, hkQsTransformf> before = new();   // (the body being posed: as it was, and which bones of it are ours)
    private readonly HashSet<int> touched = new();

    private bool Now => sleepy.Now != RpSleepy.Stage.Awake;
    /// <summary>Your own screen, from in there.</summary>
    internal RpSleepy.View Screen => sleepy.Shown;
    /// <summary>Down, or going down.</summary>
    internal bool Down => sleepy.Now is RpSleepy.Stage.Going or RpSleepy.Stage.Out;
    /// <summary>Over: they may get up whenever they like.</summary>
    internal bool Ready => sleepy.Now == RpSleepy.Stage.Out && Left <= 0;
    /// <summary>Seconds till then.</summary>
    internal float Left => sleepy.Left;
    internal void GetUp() => sleepy.GetUp();

    /// <summary>(The UI, every frame, after Tipsiness) yours comes on, goes, and everyone's is shown.</summary>
    internal void Update() {
        var dt = Math.Clamp(lastDt, 0, .1f);
        var me = around.Me();
        var may = config.Enabled && config.RpPassOut && me != 0 && !around.Kept();
        // (as it was the last time it was looked at: told to go in between, it had gone already by now, and nobody fell)
        var was = stageWas;
        sleepy.Step(dt, tipsiness.Drunk, may, moves, me != 0 && limbs.Sits(me) is var (down, leans) && (down || leans), Woken(me, dt),
            mine == null ? 3 : RpOutPose.Falls(mine.Way), mine == null ? 5 : RpOutPose.Rises(mine.Way));
        if(sleepy.Now != was) {
            stageWas = sleepy.Now;
            if(sleepy.Now == RpSleepy.Stage.Going) Begins(me);
            if(sleepy.Now == RpSleepy.Stage.Waking) tipsiness.SetDrunk(MathF.Min(tipsiness.Drunk, .9f));   // (slept some of it off: "Wasted", not worse)
            if(mine != null) (mine.Stage, mine.At) = (sleepy.Now, clock());
            if(sleepy.Now == RpSleepy.Stage.Awake) mine = null;
        }
        // whose is shown
        var frame = ++looked;
        void Shown(nint who, OutBody? o) { if(who == 0 || o == null || o.Stage == RpSleepy.Stage.Awake || !config.Enabled || !Presence.Has(who)) return; o.Seen = frame; shown[who] = o; }
        Shown(me, mine);
        foreach(var remote in remotes.Values) { OutTheirs(remote, dt); if(!SelfLalafell) Shown(remote.Owner, remote.PassingOut.OutShown); }
        List<nint>? gone = null;
        foreach(var (who, o) in shown) if(o.Seen != frame) (gone ??= new()).Add(who);
        if(gone != null) foreach(var who in gone) shown.Remove(who);
        Tell(shown, Now);
    }

    /// <summary>(Off, logged out, unloading - or it failed) nobody's out any more. What's refused because of it too, or it stayed refused for good.</summary>
    internal void Clear() {
        (mine, stageWas, moves) = (null, RpSleepy.Stage.Awake, false);
        sleepy.Clear();
        shown.Clear();
        Tell(shown, false);
    }

    private void Begins(nint me) {
        // (nothing goes on with someone who's out: all of it over, and pairs told so)
        foreach(var end in ends) try { end.Now(me); } catch(Exception ex) { Log.Warning(ex, $"[out] {new OurText(end.What)} couldn't be ended"); }
        // (whatever's found out about where they are: down they go)
        var shift = Vector2.Zero; var round = new RpOutPose.Round { FreeAhead = 1.5f, FreeBack = 1.5f, FreeLeft = 1.2f, FreeRight = 1.2f, WallBehind = 9, TableAhead = 9 };
        try { if(Root(me, out var at, out var turn, out var scale)) round = RoundThem(me, at, turn, MathF.Max(scale.Y, .05f), out shift); } catch(Exception ex) { Log.Warning(ex, "[out] what's round them couldn't be looked at"); }
        // (over the way they're swaying)
        var sway = RpTipsy.Body(clock(), (uint)tipsiness.Seed, MathF.Max(tipsiness.Drunk, 1), 0).Hips;
        var lean = new Vector2(sway.X, sway.Z) / .03f;
        var (way, mirror) = RpOutPose.Pick(round, lean, (uint)tipsiness.Seed + (uint)(clock() / 60));
        mine = new OutBody { Stage = RpSleepy.Stage.Going, Way = way, Mirror = mirror, At = clock(), Shift = way is RpOutPose.Way.Wall or >= RpOutPose.Way.Table ? shift : default };
    }
    /// <summary>What's round you: a few looks, once.</summary>
    private RpOutPose.Round RoundThem(nint me, Vector3 at, Quaternion turn, float size, out Vector2 shift) {
        shift = default;
        var r = new RpOutPose.Round { Sits = limbs.Sits(me).Down, WallBehind = 9, TableAhead = 9 };
        float Look(float up, Vector3 way, float far) {
            var from = at + Vector3.UnitY * (up * size); way = Vector3.Normalize(Vector3.Transform(way, turn));
            return BGCollisionModule.RaycastMaterialFilter(from, way, out var hit, far * size) ? Vector3.Distance(from, hit.Point) / size : far;
        }
        // (room to lie: at the height of someone lying, and is there floor out there)
        float Free(Vector3 way, float far) {
            var free = Look(.35f, way, far);
            var there = at + Vector3.Transform(way, turn) * (MathF.Min(free, far) * .8f * size) + Vector3.UnitY * (.6f * size);
            return BGCollisionModule.RaycastMaterialFilter(there, -Vector3.UnitY, out var under, 1.2f * size) && MathF.Abs(under.Point.Y - at.Y) < .12f * size ? free : .3f;
        }
        (r.FreeAhead, r.FreeBack, r.FreeLeft, r.FreeRight) = (Free(Vector3.UnitZ, 1.5f), Free(-Vector3.UnitZ, 1.5f), Free(Vector3.UnitX, 1.2f), Free(-Vector3.UnitX, 1.2f));
        float low = Look(.45f, -Vector3.UnitZ, .6f), high = Look(1.15f, -Vector3.UnitZ, .6f);
        if(high < .6f && MathF.Abs(low - high) < .08f) { r.WallBehind = high; shift.Y = -(high - .15f); }
        // (a top ahead: something in the way low down, and nothing over it)
        for(var ahead = .20f; ahead <= .50f; ahead += .1f) {
            var over = at + Vector3.Transform(new Vector3(0, 0, ahead), turn) * size + Vector3.UnitY * (1.35f * size);
            if(!BGCollisionModule.RaycastMaterialFilter(over, -Vector3.UnitY, out var top, 1.3f * size)) continue;
            var up = (top.Point.Y - at.Y) / size;
            if(up is < .55f or > 1.2f) continue;
            (r.TableAhead, r.TableTop) = (ahead - .05f, up);
            shift.Y = r.TableAhead - (r.Sits ? .28f : .19f);
            break;
        }
        return r;
    }

    /// <summary>Shaken, slapped, a hand on them: so many seconds of it, this frame.</summary>
    private float Woken(nint me, float dt) {
        if(me == 0) return 0;
        var much = 0f;
        foreach(var remote in remotes.Values) foreach(var hold in remote.Hands) {
            if(hold is not { Releasing: false } || hold.Actor != me) continue;
            much += hold.Slap ? dt * 6 : ZoneDef.All[hold.Zone].Kind is ZoneKind.Skin or ZoneKind.Hand or ZoneKind.Hair or ZoneKind.Ears ? dt : 0;
        }
        return much;
    }

    /// <summary>(The framework's update, before the game reads its keys) out: they don't walk off in their sleep. (And all else that walks, WalkDetour)</summary>
    /// <param name="ours">The keys are for the game now: nobody's typing, and it's in front.</param>
    internal void KeysTick(bool ours) {
        moves = false;
        if(!config.Enabled || !ours) return;
        try {
            static bool Down(VirtualKey key) => (GetAsyncKeyState((int)key) & 0x8000) != 0;
            var modified = Down(VirtualKey.MENU) || Down(VirtualKey.CONTROL) || Down(VirtualKey.SHIFT);
            foreach(var key in FightMoveKeys) {
                if(Down(key)) moves = true;
                if(Now && Stops(key, modified) && Services.Keys.IsVirtualKeyValid(key) && Services.Keys[key]) Services.Keys[key] = false;
            }
        } catch(Exception ex) { if(!keysSaid.Rests(clock())) { keysSaid.Failed(clock()); Log.Warning(ex, "[out] the keys couldn't be held"); } }
    }
    /// <summary>Whether a movement key's kept from the game while you're out: not with Alt, Ctrl or Shift held, then it's another of their keys
    /// (Alt+S for the chat). What walks by it all the same is stopped there (WalkDetour). Space always: nothing else keeps them from jumping.</summary>
    internal static bool Stops(VirtualKey key, bool modified) => key == VirtualKey.SPACE || !modified;
    /// <summary>(It failed)</summary>
    internal void KeysFailed() => moves = false;

    // ---------------------------------------------------------------- the body

    private static readonly int[] likes = { 0, 1, 2, 2, 0, 0, 2, 2, 2, 2, 2 };   // (fingers and tail: as one of the fight's floor poses has them)

    /// <summary>(The bone update, after StandingBody, before the hands.)</summary>
    internal void Pose() {
        if(shown.Count == 0) return;
        foreach(var (who, o) in shown) {
            if(!Presence.Has(who) || FarFromCamera(who)) continue;
            PoseOne(who, o);
        }
    }

    private unsafe void PoseOne(nint who, OutBody o) {
        var pose = Skeletons.Pose(who, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null) return;
        var body = HandBody(who);
        var count = Math.Min(Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length), Math.Min(pose->LocalPose.Length, pose->Skeleton->ReferencePose.Length));
        if(count <= 0 || count > 1024) return;
        var info = limbs.Shape(pose, count);
        var rig = Skeletons.Of(pose);
        if(rig.OutBones is not { } map || map.Count != count) {
            map = (count, new sbyte[count], new sbyte[count]);
            for(var i = 0; i < count; i++) { map.Mine[i] = (sbyte)Array.IndexOf(RpOutPose.Names, pose->Skeleton->Bones[i].Name.String ?? string.Empty); map.Other[i] = map.Mine[i] < 0 ? (sbyte)-1 : (sbyte)RpOutPose.Other[map.Mine[i]]; }
            rig.OutBones = map;
        }
        var dt = Math.Clamp(lastDt, 0, .1f);
        var t = (float)Math.Clamp(clock() - o.At, 0, 1e6);
        var up = o.Stage == RpSleepy.Stage.Waking;
        float rises = RpOutPose.Rises(o.Way), falls = RpOutPose.Falls(o.Way);
        Span<Quaternion> turns = stackalloc Quaternion[RpOutPose.Bones];
        RpOutPose.Sample(o.Way, up, o.Stage == RpSleepy.Stage.Out ? falls : t, o.Mirror, turns, out var hips);
        RpOutPose.Alive(o.Way, turns, clock(), (uint)Math.Max(1, who == around.Me() ? tipsiness.Seed : around.Pairs.For(who)?.Drink.TipsySeed ?? 1), o.Stage == RpSleepy.Stage.Out ? SmoothStep(MathF.Min(t / 1.5f, 1)) : up ? 1 - SmoothStep(MathF.Min(t / .6f, 1)) : 0);
        var parents = pose->Skeleton->ParentIndices;
        var reference = pose->Skeleton->ReferencePose;
        // (how high the hips stand at rest: gone up the chain for it. The root's own axes can be upside down, its number alone came out under the floor)
        var size = 1f;
        if(info.Hara >= 0) {
            var high = ToVector(reference[info.Hara].Translation);
            for(int p = parents[info.Hara], guard = 0; p >= 0 && guard < 8; p = parents[p], guard++) {
                var r = reference[p].Rotation;
                high = ToVector(reference[p].Translation) + Vector3.Transform(high, Quaternion.Normalize(new Quaternion(r.X, r.Y, r.Z, r.W)));
            }
            size = Math.Clamp(high.Y, .35f, 1.7f);
            if(!float.IsFinite(size)) size = 1;
        }
        // (into it from whatever the game has them doing, and out of it into that again)
        var w = o.Stage == RpSleepy.Stage.Going ? SmoothStep(MathF.Min(t / .45f, 1)) : up ? 1 - SmoothStep(Math.Clamp((t - rises + .7f) / .7f, 0, 1)) : 1;
        w = o.W < 0 ? w : Math.Clamp(w, o.W - dt / .3f, o.W + dt / .3f);
        o.W = w;
        if(w <= 0) return;
        var there = o.Stage == RpSleepy.Stage.Going ? SmoothStep(MathF.Min(t / 1.2f, 1)) : up ? 1 - SmoothStep(Math.Clamp((t - rises + 1.6f) / 1.6f, 0, 1)) : 1;
        hips += new Vector3(o.Shift.X, 0, o.Shift.Y) * there;
        // (down on the floor, not as high off it as the shoes had them: off as they come down, on again as they get up. Slumped over something,
        // sat on a chair: the shoes still stand on the floor. From how they're drawn here, a pair's too)
        if(o.Way <= RpOutPose.Way.Wall) {
            var lift = stood.Heels(who);
            o.Heels = o.Heels < 0 ? lift : o.Heels + (lift - o.Heels) * (1 - MathF.Exp(-dt * 8));
            hips.Y -= o.Heels / size * RpOutPose.OffShoes(hips.Y);
        }
        OutEven(o, turns, ref hips);

        var like = FightData.Deaths[likes[(int)o.Way]];
        before.Clear();
        touched.Clear();
        // (swaying till now: down from that, not from how the game has them stand)
        var sways = w < 1 && stood.Sways(who) && !FarFromCamera(who);
        Span<hkQsTransformf> asIs = stackalloc hkQsTransformf[count];
        for(var i = 0; i < count; i++) {
            var bone = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return;
            before[i] = StartOf(body, i, *bone);
            asIs[i] = sways ? *bone : before[i];
        }
        Span<MotionTransform> start = stackalloc MotionTransform[count], posed = stackalloc MotionTransform[count];
        for(var i = 0; i < count; i++) start[i] = StanceReach.Transform(asIs[i]);
        var lying = PoseFromRest(pose, count, start, posed);
        for(var i = 0; i < count; i++) {
            if(!lying.Hangs(i)) { lying.Leave(i); continue; }
            var from = lying.Change(i);
            var at = o.Mirror ? info.Mirror[i] : info.Data[i];
            var to = map.Mine[i] >= 0 ? turns[map.Mine[i]] : at >= 0 && like[at].LengthSquared() > .5f ? FightTurn(like[at], o.Mirror) : info.RestIfMissing[i] ? Quaternion.Identity : from;
            var turn = Quaternion.Slerp(from, to, w);
            if(!(i == info.Hara ? lying.Put(i, lying.Turned(parents[i]) * turn, Vector3.Lerp(start[i].Position, hips * size, w)) : lying.Put(i, turn))) continue;
            StanceReach.Place(BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate), posed[i]);
            touched.Add(i);
        }
        if(touched.Count > 0) limbs.Done(who, body, pose, count, before, touched);
    }

    /// <summary>One thing after another that doesn't follow from it - up again half way down, another way of lying: over to that, never at once.</summary>
    private static void OutEven(OutBody o, Span<Quaternion> turns, ref Vector3 hips) {
        var now = RpClock;
        var fresh = o.Last == null;
        o.Last ??= new Quaternion[RpOutPose.Bones];
        if(!fresh && (o.Stage != o.LastStage || o.Way != o.LastWay || o.Mirror != o.LastMirror)) {
            var far = Vector3.Distance(hips, o.LastHips) * 2;
            for(var b = 0; b < turns.Length; b++) far = MathF.Max(far, 1 - MathF.Abs(Quaternion.Dot(turns[b], o.Last[b])));
            if(far > .002f) { o.From ??= new Quaternion[RpOutPose.Bones]; o.Last.CopyTo(o.From, 0); (o.FromHips, o.FadeAt) = (o.LastHips, now); }
        }
        var k = (float)Math.Clamp((now - o.FadeAt) / RpOutShown.Over, 0, 1);
        if(k < 1 && o.From is { } from) {
            k = SmoothStep(k);
            for(var b = 0; b < turns.Length; b++) turns[b] = Quaternion.Slerp(from[b], turns[b], k);
            hips = Vector3.Lerp(o.FromHips, hips, k);
        }
        turns.CopyTo(o.Last);
        (o.LastHips, o.LastStage, o.LastWay, o.LastMirror) = (hips, o.Stage, o.Way, o.Mirror);
    }

    /// <summary>A wave going over you, still up: the knees give a little, the head drops. On top of the drunk's sway.</summary>
    internal float Wave(nint who) => who == around.Me() ? sleepy.Wave : around.Pairs.For(who)?.PassingOut.OutWaveShown ?? 0;

    /// <summary>How far they were as they went: how high their shoes lift them, whether they sway. (Those are made after this.)</summary>
    private (Func<nint, float> Heels, Func<nint, bool> Sways) stood = (static _ => 0, static _ => false);
    internal void Stands(Func<nint, float> heels, Func<nint, bool> sways) => stood = (heels, sways);
    /// <summary>How much of it there is over what they'd do else, 0 to 1. Only as it begins and ends less than all.</summary>
    internal float Over(nint who) => shown.TryGetValue(who, out var o) ? MathF.Max(o.W, .001f) : 0;

    /// <summary>Their lids: shut, and up again a little before they are. Null: they aren't out.</summary>
    internal float? Lids(nint who) => shown.TryGetValue(who, out var o) ? LidsOf(o) : null;
    private float LidsOf(OutBody o) {
        var t = (float)(clock() - o.At);
        return o.Stage switch { RpSleepy.Stage.Going => Math.Clamp(.4f + t / 1.2f, 0, 1), RpSleepy.Stage.Out => 1, _ => Math.Clamp(1.1f - t / 3, .35f, 1) };
    }

    // ---------------------------------------------------------------- pairs
    internal string State() {
        var wave = sleepy.Wave;
        if(mine is not { } o) return wave < .05f ? string.Empty : string.Create(CultureInfo.InvariantCulture, $",\"rpo\":[0,{wave:0.#}]");
        return string.Create(CultureInfo.InvariantCulture, $",\"rpo\":[{(int)o.Stage},{(int)o.Way},{(o.Mirror ? 1 : 0)},{clock() - o.At:0.#},{o.Shift.Y:0.##}]");
    }
    internal void Receive(RemotePlayer remote, JsonElement d) {
        if(!d.TryGetProperty("rpo", out var list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() < 2 || !list[0].NumInt32(out var stage) || stage is < 0 or > 3) { remote.PassingOut.Out = null; remote.PassingOut.OutWave = 0; return; }
        if(stage == 0) { remote.PassingOut.Out = null; remote.PassingOut.OutWave = list[1].NumSingle(out var wave) && float.IsFinite(wave) ? Math.Clamp(wave, 0, 1) : 0; return; }
        remote.PassingOut.OutWave = 0;
        if(list.GetArrayLength() < 5 || !list[1].NumInt32(out var way) || way is < 0 or > (int)RpOutPose.Way.HighBar || !list[2].NumInt32(out var mirror) || !list[3].NumSingle(out var age) || !list[4].NumSingle(out var shift) || !float.IsFinite(age + shift)) return;
        // (the same one going on: it keeps its own time, so a late message doesn't make it jump)
        var at = clock() - Math.Clamp(age, 0, 1e5f);
        if(remote.PassingOut.Out is { } had && had.Stage == (RpSleepy.Stage)stage && had.Way == (RpOutPose.Way)way && Math.Abs(had.At - at) < 1.5) return;
        remote.PassingOut.Out = new OutBody { Stage = (RpSleepy.Stage)stage, Way = (RpOutPose.Way)way, Mirror = mirror != 0, At = at, Shift = new Vector2(0, Math.Clamp(shift, -.6f, .6f)) };
    }

    // ---- a pair's, as it's seen here (RpOutShown.cs)

    /// <summary>(The UI, every frame) a pair's, a frame on.</summary>
    private static void OutTheirs(RemotePlayer remote, float dt) {
        // (the wave before it: said a few times a second, in tenths)
        remote.PassingOut.OutWaveShown += (remote.PassingOut.OutWave - remote.PassingOut.OutWaveShown) * (1 - MathF.Exp(-dt * 8));
        if(remote.PassingOut.OutWave <= 0 && remote.PassingOut.OutWaveShown < .004f) remote.PassingOut.OutWaveShown = 0;
        remote.PassingOut.OutSeenFor += dt;
        var (said, shown) = (remote.PassingOut.Out, remote.PassingOut.OutShown);
        if(said == null && shown == null) return;
        var way = shown?.Way ?? said!.Way;
        var (stage, played) = RpOutShown.Step(shown == null ? 0 : (int)shown.Stage, shown?.Played ?? 0, dt, said == null ? 0 : (int)said.Stage, said == null ? 0 : (float)Math.Max(0, RpClock - said.At),
            RpOutPose.Falls(way), RpOutPose.Rises(way), remote.PassingOut.OutSeenFor < 4);
        if(stage == 0) { remote.PassingOut.OutShown = null; return; }
        if(shown == null) remote.PassingOut.OutShown = shown = new OutBody { Way = said!.Way, Mirror = said.Mirror, Shift = said.Shift, W = stage == 2 ? 1 : 0 };
        // (another way of lying than was thought: over to that)
        else if(said != null && stage != 3 && (said.Way != shown.Way || said.Mirror != shown.Mirror)) (shown.Way, shown.Mirror, shown.Shift) = (said.Way, said.Mirror, said.Shift);
        (shown.Stage, shown.Played, shown.At) = ((RpSleepy.Stage)stage, played, RpClock - played);
    }
}

/// <summary>One person's, as it's shown.</summary>
internal sealed class OutBody {
    public RpSleepy.Stage Stage;
    public RpOutPose.Way Way;
    public bool Mirror;
    public double At;                                            // (when this stage began, by the clock every screen has)
    public Vector2 Shift;                                        // (gone over to what they lie on, or lean against: x to their left, y ahead. Metres of a body whose hips stand 1 m high)
    public int Seen;
    public float Heels = -1;                                     // (how high the shoes lift them, eased. Under 0: not looked yet)
    public float Played;                                         // (a pair's: how far into this stage it's shown)
    public float W = -1;                                         // (how much of it there is over what the game plays: never all at once. Under 0: not begun)
    // (as it was drawn last, and what's still left of that when it goes on another way)
    public Quaternion[]? Last, From; public Vector3 LastHips, FromHips; public double FadeAt = -99; public RpSleepy.Stage LastStage; public RpOutPose.Way LastWay; public bool LastMirror;
}

internal sealed partial class Rig {
    internal (int Count, sbyte[] Mine, sbyte[] Other)? OutBones;   // (which of its bones is which of the falls': RpPassOut.cs)
}
