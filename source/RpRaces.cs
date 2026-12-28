using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using SlappyProps;

using static GrabbySlappy.CardTables;

using static GrabbySlappy.PoolTables;

namespace GrabbySlappy;

// A little race track, eight karts, and you in one of them, as small as it takes. Everybody drives their own (RaceWorld, RaceCar) and tells whoever put the track up where they are, ten times or so a second;
// that one tells everybody where all of them are (RaceKeeper). Nobody's moved in the game: only where and how big they're drawn is changed, on the screens of those paired with whoever put it up (RpRacesShrink.cs).
internal sealed partial class Races(GameParts parts) : Game(parts) {
    // ---- what the props ask (Games.cs)
    internal override bool Has(string kind) => kind == "race";
    internal override string PutUpSays(string type) => "Shift + drag moves it, it takes some room. Click it to race.";
    internal override float Over(RpItem item) => config.RpRaceLift;   // (up on its stand)
    internal override (string[] Poses, string[] Tips, string[] Dyes, (string Name, string Dyes)[] Sets)? Words(string type) => (RpRacePoses, RpRaceTips, RpRaceDyes, RpRaceSets);
    internal override bool Stirs(RpItem item) => RaceStirs(item);
    internal override bool Played(RpItem item) => RacePlayed(item);
    internal override bool MineIs(RpItem item) => RaceMineIs(item);
    internal override Part[]? Parts(RpItem item) => RaceParts(item);
    internal override (string Name, Action Does)? First(RpItem item, int free) => raceMine == PoolKey(item) ? null : ("Race", () => RaceJoin(PoolKey(item)));
    internal override void Menu(RpItem item, nint me) => RaceMenu(item);
    internal override void MenuOfYours(RpItem item, nint me) {
        var p = item.P;
        Look.PanelHeading("Track", Dalamud.Interface.FontAwesomeIcon.ArrowsAlt, 234 * UiScale);
        ImGui.SetNextItemWidth(150 * UiScale);
        var wide = p.Size / RaceSmallest * 100;
        if(ImGui.SliderFloat("Size", ref wide, 100, RaceBiggest / RaceSmallest * 100, "%.0f%%", ImGuiSliderFlags.AlwaysClamp) && RpAdopt(item)) { config.RpRaceSize = p.Size = Math.Clamp(wide / 100 * RaceSmallest, RaceSmallest, RaceBiggest); props.Scene?.Put(p.Id, p.PutAt, p.PutYaw); }
        if(ImGui.IsItemDeactivatedAfterEdit()) Save();
        var foot = its.Balls.RpFootOf(item);
        ImGui.SetNextItemWidth(150 * UiScale);
        var high = config.RpRaceLift * 100;
        if(ImGui.SliderFloat("Height", ref high, 0, 150, "%.0f cm") && RpAdopt(item)) { config.RpRaceLift = Math.Clamp(high / 100, 0, 1.5f); props.Scene?.Put(p.Id, foot + Vector3.UnitY * config.RpRaceLift, p.PutYaw); }
        if(ImGui.IsItemDeactivatedAfterEdit()) Save();
    }
    /// <summary>The track you're in a race on. Empty: none.</summary>
    internal string Mine => raceMine;

    internal const float RaceNear = 14, RaceFar = 45, RaceLift = .024f * RaceTrack.Big;   // (metres: near enough to join; further off nothing's worked out. Lift: how high the road lies on its board)
    internal const double RaceTells = 1 / 12.0, RaceSays = .17;
    internal sealed class RaceLive {
        public string Key = string.Empty, Line = string.Empty; public long Item; public int Seen; public double SeenAt, ToldAt, StirsTill, StreamAt = -99; public RaceKeeper? Keep; public RaceWorld World = null!; public Part[]? Parts; public float Off, Turns; public bool Known; public string Stream = string.Empty;
        public bool Timed; public string Starter = string.Empty; public double StartsAt = -1; public int LeftSaid = -1;   // (somebody else's: whose it is to start, when it does. Timed: they say so, an older plugin doesn't)
        public readonly Quaternion[] Turn = new Quaternion[RaceTold.Karts]; public readonly Vector3[] At = new Vector3[RaceTold.Karts]; public readonly float[] Bumps = new float[RaceTold.Karts], Squash = new float[RaceTold.Karts], SquashBy = new float[RaceTold.Karts], Kick = new float[RaceTold.Karts]; public readonly bool[] Boosts = new bool[RaceTold.Karts], Flew = new bool[RaceTold.Karts]; public readonly nint[] Who = new nint[RaceTold.Karts]; public readonly RaceHeard[] Was = new RaceHeard[RaceTold.Karts]; public int Lamp = -1; public RacePhase Phase;
    }
    internal const float RaceSmallest = .25f, RaceBiggest = .5f;   // (of the size it's made in: said as 100 and 200 %)
    internal struct RaceHeard { public bool Boost, Burns, Spin, Umbrella, InAir, Big, Done; }   // (how a kart was, for what's to be heard of it)
    internal readonly Dictionary<string, RaceLive> raceLives = new(); internal string raceMine = string.Empty, raceSaid = string.Empty, raceStream = string.Empty; internal double raceSaidAt, raceEpoch = -1; internal readonly RaceWish raceWish = new(); private float raceAway;
    internal double? raceTestNow;                                // (the tests: theirs)
    internal double RaceNow { get { if(raceTestNow is { } t) return t; if(raceEpoch < 0) raceEpoch = RpClock; return RpClock - raceEpoch; } }
    internal static RaceTrack RaceTrackOf(Prop p) => p.Type switch { _ => RaceTrack.All[0] };   // (one so far)
    internal static Vector3 RaceAt(Prop p, Vector3 on) => p.Grip.At + Vector3.Transform(on * (p.Size / RaceTrack.Big), p.Grip.Turn); internal static Vector3 RaceWay(Prop p, Vector3 way) => Vector3.Transform(way, p.Grip.Turn);
    private RpItem? RaceItem(string key) { foreach(var i in props.All) if(i.P.Rig.Kind == "race" && !i.Going && PoolKey(i) == key) return i; return null; }
    private bool RaceMineIs(RpItem item) => raceMine.Length > 0 && item.P.Rig.Kind == "race" && raceMine == PoolKey(item);
    /// <summary>Somebody's in one of its karts: it stays where it is.</summary>
    internal bool RacePlayed(RpItem item) => raceLives.TryGetValue(PoolKey(item), out var live) && live.World.Told.People > 0;
    private bool RaceStirs(RpItem item) => raceLives.TryGetValue(PoolKey(item), out var live) && (live.World.Told.Phase != RacePhase.Waits || RaceNow < live.StirsTill || live.Off < RaceNear && live.World.Track.Turns.Length > 0);   // (near by, what moves beside the road moves)
    private readonly Dictionary<string, nint> raceWhos = new(); private readonly Dictionary<string, string> raceIdents = new(); private string raceMe = string.Empty;   // (who's who, this frame)
    private nint RaceWho(string who) => who.Length > 0 && raceWhos.TryGetValue(who, out var a) ? a : 0;
    private string RaceIdent(string ident) { if(raceIdents.TryGetValue(ident, out var short_)) return short_; if(raceIdents.Count > 300) raceIdents.Clear(); return raceIdents[ident] = PoolGame.Ident(ident); }
    private readonly Dictionary<string, double> raceAtSince = new();   // (when a pair last said they're at a track of yours)
    private void RaceKnows() { raceWhos.Clear(); foreach(var r in pairs.All) if(r.Owner != 0) raceWhos[RaceIdent(r.Ident)] = r.Owner; if(SelfActor() is not { } me) { raceMe = string.Empty; return; } if(raceMe.Length == 0 || renderFrame % 30 == 0) raceMe = Games.Pool.PoolMe; if(raceMe.Length > 0) raceWhos[raceMe] = me.Address; }
    /// <summary>The track you're in a kart of, and the kart.</summary>
    internal RaceLive? RaceYours(out RpItem item, out int kart) { item = null!; kart = -1; if(raceMine.Length == 0 || !raceLives.TryGetValue(raceMine, out var live) || !props.Find(live.Item, out var on)) return null; item = on; kart = live.World.Mine; return live; }

    // ---- going on

    /// <summary>(The bone update, every frame.)</summary>
    internal void RaceStep(float dt) {
        if(props.Count == 0 && raceLives.Count == 0) { if(raceMine.Length > 0) RaceLeave(); if(raceActs.Count > 0) RaceActsStep(dt); return; } var now = RaceNow; var frame = renderFrame;
        foreach(var item in props.All) if(item.P.Rig.Kind == "race" && !item.Going && item.P.Placed) {
            var key = PoolKey(item); if(!raceLives.TryGetValue(key, out var live)) { raceLives[key] = live = new RaceLive { Key = key, World = new RaceWorld(RaceTrackOf(item.P), Random.Shared.Next()), StirsTill = now + 1 }; live.World.Is(live.World.Told, string.Empty); }
            (live.Item, live.Seen, live.SeenAt) = (item.P.Id, frame, now); live.Off = CameraPosition(out var eye) ? MathF.Max(0, Vector3.Distance(eye, item.P.Grip.At) - 3 * item.P.Size) : 0;
            // (yours: you run it)
            if(item.From.Length == 0 && live.Keep == null) { live.Keep = new RaceKeeper(live.World.Track, Random.Shared.Next(1 << 24)); live.World = live.Keep.World; RaceSet(live); live.World.Is(live.Keep.Told, string.Empty); live.Known = true; } else if(item.From.Length > 0 && live.Keep != null) { live.Keep = null; live.World = new RaceWorld(live.World.Track, Random.Shared.Next()); live.Known = false; }
        }
        RaceKnows(); RaceHears(now); List<string>? gone = null;
        foreach(var (key, live) in raceLives) { if(now - live.SeenAt > 20) { (gone ??= new()).Add(key); continue; } if(live.Seen == frame && props.Find(live.Item, out var item)) RaceGoes(live, item, now, dt); }
        if(gone != null) foreach(var key in gone) raceLives.Remove(key); RaceMineStep(now, dt); RaceActsStep(dt);
    }
    internal void RaceSet(RaceLive live) => live.Keep?.Set(config.RpRaceLaps, config.RpRacePace, config.RpRaceThings);

    private void RaceGoes(RaceLive live, RpItem item, double now, float dt) {
        var world = live.World; var here = raceMine == live.Key; var me = here ? raceMe : string.Empty;
        if(live.Keep is { } keep) {
            foreach(var r in pairs.All) if(r.Owner != 0 && r.Games.RaceWish is { } said && said.Key == live.Key && now - r.Games.RaceAt < RaceKeeper.Gone) { raceAtSince[RaceIdent(r.Ident)] = now; if(r.Games.RaceRead != said.Line) (r.Games.RaceRead, r.Games.RaceSaid) = (said.Line, RaceWish.Hear(said.Line)); if(r.Games.RaceSaid is { } w) keep.Take(RaceIdent(r.Ident), w, now); }
            keep.Owner = raceMe; if(here) keep.Take(me, raceWish, now); else if(raceMe.Length > 0 && keep.Told.Of(raceMe) >= 0) keep.Take(raceMe, new RaceWish(), now);
            keep.Step(now, me, who => who == me || RaceWho(who) != 0 && now - raceAtSince.GetValueOrDefault(who, -99) < 2);   // (they say they've got out: at once, not only once they haven't been heard of for a while)
            if(keep.Changed) { world.Is(keep.Told, me); raceSaidAt = 0; live.StirsTill = now + 1.2; }
        } else if(here != world.Mine >= 0 && live.Known) world.Is(world.Told, me);
        if(live.Off > RaceFar && !here && live.Keep == null) return;
        world.Step(now, dt, here ? RaceDrives() : default); if(world.Told.Phase == RacePhase.Waits && now > live.StirsTill) return;
        // told on: by whoever runs it all of them, by the others their own
        if(world.Told.Phase != RacePhase.Waits && now - live.ToldAt >= RaceTells) {
            live.ToldAt = now - live.ToldAt < .5 ? live.ToldAt + RaceTells : now;
            if(live.Keep is { } all) { if(syncQuick) { var to = RaceTo(); if(to.Length > 0) RaceQuickly(to, live.Key + "|" + all.SayAll(now)); } }
            else if(world.Mine >= 0 && syncQuick && item.From.Length > 0) RaceQuickly("\"" + item.From + "\"", live.Key + "|" + world.SayMine(now));
        }
        RaceTurns(live, item.P, dt); RaceHeardOf(live, item, now);
    }
    /// <summary>How each kart lies on the road: along it, over its humps, into its bends.</summary>
    private void RaceTurns(RaceLive live, Prop p, float dt) {
        var w = live.World; var t = w.Track; for(var i = 0; i < RaceTold.Karts; i++) {
            var k = w.Karts[i]; live.Who[i] = k.In ? RaceWho(w.Told.Who[i]) : 0; if(!k.In) continue;
            // (a spring it sits on: pressed down as it lands or bumps, its nose up as it's pushed)
            if(live.Flew[i] && !k.InAir) live.SquashBy[i] -= 4.2f; if(k.InAir && !live.Flew[i]) live.SquashBy[i] += 2.2f; live.Flew[i] = k.InAir; if(k.Boost && !live.Boosts[i]) live.Kick[i] = 1; live.Boosts[i] = k.Boost; if(i == w.Mine && (w.Did & RaceDid.Bumped) != 0) live.SquashBy[i] = MathF.Min(live.SquashBy[i], -2.2f);
            var step = Math.Clamp(dt, 0, .05f); for(var n = 0; n < 2; n++) { live.SquashBy[i] += (-300 * live.Squash[i] - 15 * live.SquashBy[i]) * step / 2; live.Squash[i] = Math.Clamp(live.Squash[i] + live.SquashBy[i] * step / 2, -.32f, .28f); } live.Kick[i] *= MathF.Exp(-step * 3.4f); var ahead = t.High(k.S + .06f) - t.High(k.S - .06f); var slope = k.InAir ? 0 : MathF.Atan2(ahead, .12f) * MathF.Cos(k.Turn); var fast = MathF.Abs(k.Pace) / 2.1f; live.Bumps[i] += dt * (9 + 30 * fast);
            var rough = MathF.Min(1, fast) * (MathF.Abs(k.Off) > t.HalfAt(k.S) - .01f ? .035f : .008f); var roll = Math.Clamp(-k.Steer * fast * .07f - k.Slip * .17f, -.18f, .18f) + MathF.Sin(live.Bumps[i] * 1.7f + i) * rough; var pitch = -slope + MathF.Sin(live.Bumps[i] + i * 2) * rough + (k.Boost ? -.05f : 0) - .24f * live.Kick[i];
            live.Turn[i] = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, k.Yaw + k.Slip + k.SpinAt) * Quaternion.CreateFromAxisAngle(Vector3.UnitY, pitch) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, roll + (k.Flip > 0 ? SmoothStep(k.Flip) * MathF.Tau * (k.Steer < 0 ? 1 : -1) : 0))); live.At[i] = k.At + new Vector3(0, 0, RaceLift + .24f * live.Kick[i] * .058f + MathF.Abs(MathF.Sin(roll)) * .055f + MathF.Sin(MathF.PI * k.Flip) * .07f + MathF.Abs(MathF.Sin(live.Bumps[i] * .5f)) * rough * .03f);
        }
    }

    // ---- the model: where everything on it is as it's made (race.py)
    internal static readonly string[] RpRacePoses = { "On the floor" }, RpRaceDyes = { "Ground", "Road", "Kerbs", "Rails" }; internal static readonly string[] RpRaceTips = { "Eight karts. Get in, and you're as small as it takes." };
    internal static readonly (string Name, string Dyes)[] RpRaceSets = { ("Ice cream", "ffc2d67a4a35ee3f7858cdb4"), ("Seaside", "2fb8d8c98a50e8412f2868d8"), ("Arcade", "2a1f733b478fff2f9e2fe3ff"), ("Garden", "86c85a5c5f68e8402ff2b632"), ("Snow", "eef3f86d7f953f9fd8e8412f"), ("Desert", "e6c98d9a6a4a2f7fc0e2571e"), ("Night", "1b1f4a2c314af2b63258cdb4"), ("Pumpkin", "3a2a524a3b3bff7a1a7ed957") };
    internal const int RaceBones = 221, RaceMore = 155, RaceTurn0 = 189, RaceMovers = 16, RaceStar0 = 205, RaceStars = 15, RaceStand = 220, RaceKart = 2 /* (sixteen of them on the model: the last eight are never shown) */, RaceCaps = 98, RaceSoap = 114, RaceCork = 122, RaceUmbrella = 128, RacePuff = 134, RaceLamp = 150, RaceCup = 154;
    /// <summary>Something on the road, as those who drive have it: on the model it's a third as big.</summary>
    internal static Part RacePart(Vector3 rest, Vector3 at, Quaternion turn, Vector3 size) => Part.Map(rest, at / RaceTrack.Big, turn, size / RaceTrack.Big);
    /// <summary>How far down the floor is under a track: what stands under it reaches there.</summary>
    private float RaceStandHigh(RpItem item) { var at = item.P.PutAt; if(at != item.StoodAt || Math.Abs(RpClock - item.StoodWhen) > 5) { (item.StoodAt, item.StoodWhen) = (at, RpClock); item.StoodHigh = RagAround.RpHits(at + Vector3.UnitY * .02f, -Vector3.UnitY, 3) is { } floor ? MathF.Max(0, at.Y - floor.At.Y) : item.From.Length == 0 ? config.RpRaceLift : 0; } return item.StoodHigh; }
    internal static Vector3 RaceKartRest(int i) => new((i % 8 - 3.5f) * .24f, (i / 8 - .5f) * .40f, 1.6f); internal static readonly Part RaceHidden = new(Vector3.Zero, Quaternion.Identity, Vector3.Zero);
    internal static readonly Vector3 RaceFront = new(.062f, .053f, .0215f), RaceBack = new(-.058f, 0, .0270f), RaceWheel = new(.0225f, 0, .0485f), RaceColumn = Vector3.Normalize(new(-.72f, 0, .69f));
    private Part[] RaceParts(RpItem item) {
        var parts = item.DrinkParts; var made = parts?.Length == RaceBones; if(!made) { item.DrinkParts = parts = new Part[RaceBones]; Array.Fill(parts, RaceHidden); parts[0] = parts[1] = Part.Identity; } if(!raceLives.TryGetValue(PoolKey(item), out var live)) return parts!; var now = RaceNow; if(made && live.Parts == parts && !RaceStirs(item)) return parts!; live.Parts = parts;
        var w = live.World; var t = w.Track; var g = w.Told; var clock = w.Clock(now); int puff = 0; Span<bool> spots = stackalloc bool[RaceTold.Karts]; for(var i = 0; i < RaceTold.Karts; i++) if(g.Sits(i)) spots[g.Spot[i]] = true;
        var stood = RacePodiumOn(live); var winners = stood ? RaceWinners(w) : Array.Empty<int>(); var star = 0;
        for(var i = 0; i < RaceTold.Karts; i++) {
            var k = w.Karts[i]; var b = RaceKart + i * 6; var rest = RaceKartRest(i); Vector3 at; Quaternion q; float size = 1, steer = 0, wheel = 0;
            if(stood) { for(var j = 0; j < 6; j++) parts![b + j] = RaceHidden; continue; }
            if(k.In) { (at, q, size, steer, wheel) = (live.At[i], live.Turn[i], k.Size, k.Steer, k.Wheel); }
            else if(g.Phase == RacePhase.Waits) { var s = 0; while(s < RaceTold.Karts - 1 && spots[s]) s++; spots[s] = true; var (on, off) = t.Grid(s); at = t.Point(on, off) + new Vector3(0, 0, RaceLift); var way = t.Along(on); q = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.Atan2(way.Y, way.X)); }   // (nobody's: they stand there as well)
            else { for(var j = 0; j < 6; j++) parts![b + j] = RaceHidden; continue; }
            // (squashed as it lands, stretched as it's pushed)
            var sq = live.Squash[i]; var shape = new Vector3(1 - .45f * sq + .10f * live.Kick[i], 1 - .45f * sq, 1 + sq) * size; Part On(Vector3 own, Quaternion turn, bool whole = false) => RacePart(rest + own, at + Vector3.Transform(own * shape, q), q * turn, whole ? shape : new(size)); var spin = Quaternion.CreateFromAxisAngle(Vector3.UnitY, wheel); var front = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, steer * .45f - k.Slip * .8f) * spin;
            parts![b] = On(Vector3.Zero, Quaternion.Identity, true); parts[b + 1] = On(RaceFront, front); parts[b + 2] = On(RaceFront with { Y = -RaceFront.Y }, front); parts[b + 3] = On(RaceBack, spin); parts[b + 4] = On(RaceWheel, Quaternion.CreateFromAxisAngle(RaceColumn, steer * 1.15f * .62f)); parts[b + 5] = RaceHidden;   // (the wooden driver on the model: never shown)
            if(!k.In) continue; if(k.Dizzy > 0 && star + 5 <= RaceStars) for(var j = 0; j < 5; j++) { var round = (float)(now % 100) * 4.2f + j * MathF.Tau / 5; var there = Math.Clamp(k.Dizzy * 3, 0, 1); parts[RaceStar0 + star] = RacePart(new((star++ - 7) * .05f, 1.45f, 1.6f), at + new Vector3(MathF.Cos(round) * .075f, MathF.Sin(round) * .075f, (.165f + .012f * MathF.Sin(round * 2 + j)) * size) - new Vector3(.016f, 0, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, round * 1.7f), new(1.15f * there)); }
            // (puffs from behind: pushed along, sliding, off the road)
            var many = k.Boost ? 0 : k.Slide != 0 && !k.InAir ? 2 : MathF.Abs(k.Pace) > .5f && MathF.Abs(k.Off) > t.HalfAt(k.S) - .01f ? 1 : 0; for(var j = 0; j < many && puff < 16; j++) { var life = (float)((now * (k.Boost ? 5 : 3.4) + j / (double)many + i * .37) % 1); var side = k.Boost ? .024f : (j & 1) == 0 ? .055f : -.055f; parts[RacePuff + puff] = RacePart(new((puff - 7.5f) * .05f, 1.12f, 1.6f), at + Vector3.Transform(new Vector3(-.092f - life * (k.Boost ? .17f : .10f), side, (k.Boost ? .031f : .010f) + life * .030f) * size, q), Quaternion.Identity, new(size * (k.Boost ? .95f : .75f) * MathF.Sin(MathF.PI * MathF.Min(1, life * .85f + .15f)))); puff++; }
        }
        for(var i = star; i < RaceStars; i++) parts![RaceStar0 + i] = RaceHidden; for(var i = 0; i < 6; i++) parts![RaceUmbrella + i] = RaceHidden; { var h = RaceStandHigh(item); parts![RaceStand] = h > .004f ? new Part(Vector3.Zero, Quaternion.Identity, new(1, 1, h / MathF.Max(.05f, item.P.Size))) : RaceHidden; } for(var i = puff; i < 16; i++) parts![RacePuff + i] = RaceHidden;
        static int Cap(int i) => i < 16 ? RaceCaps + i : RaceMore + i - 16;
        for(var i = 0; i < RaceTrack.MostBoxes; i++) { if(i >= t.Boxes.Length || !g.Things) { parts![Cap(i)] = RaceHidden; continue; } var back = (float)(clock - w.BoxBack[i]); var grown = Math.Clamp(back * 4, 0, 1); if(grown <= 0) { parts![Cap(i)] = RaceHidden; continue; } var (s, off) = t.Boxes[i]; parts![Cap(i)] = RacePart(new((i - 7.5f) * .09f, .55f, 1.6f), t.Point(s, off) + new Vector3(0, 0, RaceLift + .100f + .012f * MathF.Sin((float)(now % 1000) * 2.2f + i)), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, (float)(now % 1000) * 1.3f + i) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, .16f * MathF.Sin((float)(now % 1000) * 1.7f + i)), new(2.1f * SmoothStep(grown))); }
        int soap = 0, cork = 0; foreach(var l in w.Laid) { if(l.Gone) continue; var (s, off) = l.Where(w, clock); var born = (float)Math.Clamp((clock - l.Born) * 6, 0, 1); var way = t.Along(s); var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.Atan2(way.Y, way.X)); if(l.What == RaceThing.Cork) { if(cork < 6) parts![RaceCork + cork] = RacePart(new((cork++ - 2.5f) * .08f, .75f, 1.6f), t.Point(s, off) + new Vector3(0, 0, RaceLift + .045f), turn * Quaternion.CreateFromAxisAngle(Vector3.UnitX, (float)(now % 100) * 9), new(1.5f * born)); } else if(soap < 8) parts![RaceSoap + soap] = RacePart(new((soap++ - 3.5f) * .20f, -.60f, 1.6f), t.Point(s, off) + new Vector3(0, 0, RaceLift + .001f), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, l.Id * 1.7f), new(born)); }
        for(var i = soap; i < 8; i++) parts![RaceSoap + i] = RaceHidden; for(var i = cork; i < 6; i++) parts![RaceCork + i] = RaceHidden;
        // the lamps over the line, one after another, then green
        var left = g.Phase == RacePhase.Lights ? g.Start - clock : g.Phase == RacePhase.Races ? g.Start - clock : 99; var line = t.Along(0); var face = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.Atan2(line.Y, line.X)); var mid = t.At[0] + new Vector3(0, 0, .346f * RaceTrack.Big); var lit = left is > 0 and < 3.2 ? left > 2.1 ? 1 : left > 1.05 ? 2 : 3 : 0; for(var i = 0; i < 3; i++) parts![RaceLamp + i] = i < lit ? RacePart(new((i - 1) * .10f, 1.25f, 1.6f), mid + Vector3.Transform(new Vector3(-.0130f, (1 - i) * .052f, 0) * RaceTrack.Big, face), face, new(RaceTrack.Big)) : RaceHidden;
        parts![RaceLamp + 3] = left is <= 0 and > -2.5 ? RacePart(new(0, 1.35f, 1.6f), mid + Vector3.Transform(new Vector3(-.0130f, 0, 0) * RaceTrack.Big, face), face, new(RaceTrack.Big)) : RaceHidden;
        // the cup, over whoever's won
        parts[RaceCup] = RaceHidden; if(g.Phase is RacePhase.Races or RacePhase.Over && w.First() is >= 0 and var won && w.Karts[won] is { } first && (stood || first.In)) { parts[RaceCup] = RacePart(new(.4f, 1.3f, 1.6f), (stood && winners.Length > 0 ? RaceStands(t, 0, 0).At + new Vector3(0, 0, .30f) : live.At[won] + new Vector3(0, 0, .185f * first.Size)) + new Vector3(0, 0, .006f * MathF.Sin((float)(now % 1000) * 3)), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, (float)(now % 1000) * 2), new(stood ? 1.6f : 1.1f)); }
        for(var i = 0; i < RaceMovers; i++) { if(i >= t.Turns.Length) { parts[RaceTurn0 + i] = RaceHidden; continue; } var m = t.Turns[i]; var (at, turn, size) = m.Then(now); parts[RaceTurn0 + i] = Part.Map(m.At, at, turn, size); }
        parts[0] = parts[1] = Part.Identity; return parts;
    }

    // ---- told

    private bool syncQuick => its.Server.Quicker;                                       // (the server passes quick little messages on, besides everybody's state: only then more than six of you)
    /// <summary>Whoever's about: all of them that see the track.</summary>
    private string RaceTo() { var t = new StringBuilder(); var n = 0; foreach(var (uid, r) in pairs.ByCode) if(r.Owner != 0 && n < 40) { t.Append(n++ > 0 ? ",\"" : "\"").Append(uid).Append('"'); } return t.ToString(); }
    private void RaceQuickly(string to, string what) => its.Server.Send("{\"t\":\"quick\",\"to\":[" + to + "],\"d\":\"" + what + "\"}");
    /// <summary>(One of those, from a pair.)</summary>
    internal void RaceQuick(string uid, string text) { if(pairs.ByCode.TryGetValue(uid, out var r) && r.Owner != 0) RaceStreamed(uid, r, text, RaceNow); }
    private void RaceStreamed(string uid, RemotePlayer r, string text, double now) {
        var cut = text.IndexOf('|'); if(cut is < 1 or > 24 || text.Length > 1000 || !raceLives.TryGetValue(text[..cut], out var live) || !props.Find(live.Item, out var item)) return; var line = text[(cut + 1)..];
        if(line.Length > 0 && line[0] == 'b') { if(live.Keep == null && item.From == uid && live.World.HearAll(line, now)) live.StreamAt = now; } else live.Keep?.Hear(RaceIdent(r.Ident), line, now);
    }

    internal string RaceSay() {
        var now = RaceNow; if(raceLives.Count == 0) return raceSaid = string.Empty; if(now - raceSaidAt is >= 0 and < RaceSays) return raceSaid; raceSaidAt = now; var text = new StringBuilder(700); var any = false;
        foreach(var live in raceLives.Values) if(live.Keep is { } keep && live.Key[0] != '#') { text.Append(any ? "," : ",\"rcw\":[").Append("[\"").Append(live.Key).Append("\",\"").Append(keep.Told.Say()).Append("\",").Append((int)(now / 6) & 63); any = true; if(!syncQuick && keep.Told.Phase != RacePhase.Waits) text.Append(",\"").Append(keep.SayAll(now)).Append('"'); text.Append(']'); } if(any) text.Append(']');
        // (whose it is to start, and how long yet. An older plugin has no such word: there all of them are ready, or it doesn't begin)
        if(any) { any = false; foreach(var live in raceLives.Values) if(live.Keep is { } keep && live.Key[0] != '#') { text.Append(any ? "," : ",\"rcs\":[").Append("[\"").Append(live.Key).Append("\",").Append((int)Math.Ceiling(keep.Left(now))).Append(",\"").Append(keep.Starter).Append("\"]"); any = true; } text.Append(']'); }
        if(raceMine.Length > 0 && raceLives.TryGetValue(raceMine, out var at) && at.Keep == null) { raceWish.Race = at.World.Told.Race; text.Append(",\"rq\":[\"").Append(raceMine).Append("\",\"").Append(raceWish.Say()).Append("\",").Append((int)(now / 4) & 63); if(!syncQuick && at.World.Told.Phase != RacePhase.Waits && at.World.Mine >= 0) text.Append(",\"").Append(at.World.SayMine(now)).Append('"'); text.Append(']'); } return raceSaid = text.ToString();
    }
    internal static void RaceHeardFrom(RemotePlayer remote, JsonElement d) {
        remote.Games.RaceStarts = null; if(d.TryGetProperty("rcs", out var starts) && starts.ValueKind == JsonValueKind.Array) foreach(var one in starts.EnumerateArray()) {
            if((remote.Games.RaceStarts?.Count ?? 0) >= 2) break; if(one.ValueKind != JsonValueKind.Array || one.GetArrayLength() != 3 || one[0].ValueKind != JsonValueKind.String || one[1].ValueKind != JsonValueKind.Number || !one[1].TryGetInt32(out var left) || one[2].ValueKind != JsonValueKind.String) continue;
            if(one[0].GetString() is { Length: > 0 and < 24 } key && one[2].GetString() is { Length: <= 24 } who) (remote.Games.RaceStarts ??= new()).Add((key, Math.Clamp(left, -1, 60), who));
        }
        remote.Games.Races = null; remote.Games.RaceWish = null; if(d.TryGetProperty("rcw", out var list) && list.ValueKind == JsonValueKind.Array) foreach(var one in list.EnumerateArray()) { if((remote.Games.Races?.Count ?? 0) >= 2) break; if(Of(one) is { } said) (remote.Games.Races ??= new()).Add(said); }
        if(d.TryGetProperty("rq", out var at) && Of(at) is { } wish) { remote.Games.RaceWish = (wish.Key, wish.Line); remote.Games.RaceStream = wish.Stream; remote.Games.RaceAt = -1; } else remote.Games.RaceStream = null;
        static (string Key, string Line, string? Stream)? Of(JsonElement one) => one.ValueKind == JsonValueKind.Array && one.GetArrayLength() is >= 2 and <= 4 && one[0].ValueKind == JsonValueKind.String && one[1].ValueKind == JsonValueKind.String && one[0].GetString() is { Length: > 0 and < 24 } key && one[1].GetString() is { Length: < 700 } line ? (key, line, one.GetArrayLength() == 4 && one[3].ValueKind == JsonValueKind.String && one[3].GetString() is { Length: < 900 } s ? s : null) : null;
    }
    /// <summary>The races of pairs, as they tell them: each only of its own.</summary>
    private void RaceHears(double now) {
        foreach(var (uid, r) in pairs.ByCode) {
            if(r.Games.RaceAt == -1) { r.Games.RaceAt = now; if(r.Games.RaceStream is { } own && r.Games.RaceWish is { } at && own != r.Games.RaceStreamed) RaceStreamed(uid, r, at.Key + "|" + (r.Games.RaceStreamed = own), now); }
            foreach(var live in raceLives.Values) if(live.Keep == null && props.Find(live.Item, out var its_) && its_.From == uid) {
                live.Timed = false; if(r.Games.RaceStarts is { } starts) foreach(var (key, left, who) in starts) if(key == live.Key) { (live.Timed, live.Starter) = (true, who); if(left != live.LeftSaid) (live.LeftSaid, live.StartsAt) = (left, left < 0 ? -1 : now + left); }
            }
            if(r.Games.Races is { } list) foreach(var (key, line, stream) in list) if(raceLives.TryGetValue(key, out var live) && live.Keep == null && props.Find(live.Item, out var item) && item.From == uid) { if(live.Line != line) { live.Line = line; if(RaceTold.Hear(line) is { } g) { live.World.Is(g, raceMine == key ? raceMe : string.Empty); live.Known = true; live.StirsTill = now + 1.2; if(raceMine == key) RaceToldOf(live); } } if(stream != null && stream != live.Stream) { live.Stream = stream; RaceStreamed(uid, r, key + "|" + stream, now); } }
        }
    }

    // ---- in and out

    /// <summary>In one of its karts: the first that's free.</summary>
    private void RaceJoin(string key) {
        if(RaceItem(key) is not { } item || SelfActor() is not { } me || !Root(me.Address, out var at, out _, out _) || !raceLives.TryGetValue(key, out var live)) return; if(RaceNot() is { } why) { rpSaid = why; return; } if(Vector3.Distance(at, item.P.Grip.At) > RaceNear * MathF.Max(1, item.P.Size)) { rpSaid = "Come up to the track."; return; }
        if(raceMine.Length > 0 && raceMine != key) RaceLeave(); var g = live.World.Told; var free = g.Of(raceMe); if(free < 0) free = RaceAnyKart(g); if(free < 0) { rpSaid = "All eight karts are taken."; return; }
        (raceMine, raceAway, raceWish.Kart, raceWish.Ready, raceWish.Race) = (key, 0, free, false, g.Race); raceSaidAt = 0;
    }
    private int RaceAnyKart(RaceTold g) { if(config.RpRaceKart is >= 0 and < RaceTold.Karts && RaceFree(g, config.RpRaceKart)) return config.RpRaceKart; var from = Random.Shared.Next(RaceTold.Karts); for(var i = 0; i < RaceTold.Karts; i++) { var k = (from + i * 5) % RaceTold.Karts; if(RaceFree(g, k)) return k; } return -1; }
    internal static bool RaceFree(RaceTold g, int kart) => !g.Sits(kart);
    /// <summary>Why you can't now. Null: you can.</summary>
    private string? RaceNot() => OutNow ? "Not while you're out." : SelfRiding() ? "Get off your mount first." : InDuty ? "Not in a duty." : Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat] ? "Not in the middle of a fight." : Client.IsGPosing || its.Walker.CarryLocked ? "Not now." : Games.Pool.poolMine.Length > 0 ? "You're in a game of pool. Leave that first." : Games.Cards.cardMine.Length > 0 ? "You're at a card table. Get up from that first." : Games.Boards.boardMine.Length > 0 ? "You're at a board. Get up from that first." : null;
    internal void RaceLeave() { if(raceMine.Length == 0) return; if(raceLives.TryGetValue(raceMine, out var live) && live.World.Mine >= 0 && live.Keep == null) live.World.Is(live.World.Told, string.Empty); raceMine = string.Empty; (raceWish.Kart, raceWish.Ready) = (-1, false); (raceGas, raceSteer, raceSlides) = (0, 0, false); raceSaidAt = 0; RaceCameraBack(); }
    /// <summary>Whose it is to start, and the seconds till it does (below nothing: not started). Null: whoever put it up has an older plugin, where all have to be ready.</summary>
    internal (string Who, double Left)? RaceStarts(RaceLive live) => live.Keep is { } keep ? (keep.Starter, keep.Left(RaceNow)) : live.Timed ? (live.Starter, live.StartsAt < 0 ? -1 : Math.Max(0, live.StartsAt - RaceNow)) : null;
    internal bool RaceMineToStart(RaceLive live) => RaceStarts(live) is { } it && it.Who.Length > 0 && it.Who == raceMe;
    private void RaceToldOf(RaceLive live) { if(live.World.Told.Phase is RacePhase.Lights && raceWish.Ready) raceWish.Ready = false; }
    private void RaceMineStep(double now, float dt) {
        if(raceMine.Length == 0) return; if(RaceItem(raceMine) is not { } item || !raceLives.TryGetValue(raceMine, out var live) || !config.Enabled) { RaceLeave(); return; } if(RaceNot() is { } why) { rpSaid = why; RaceLeave(); return; }
        // (somebody was quicker into that one: another)
        var g = live.World.Told; if(raceWish.Kart >= 0 && live.World.Mine != raceWish.Kart && !RaceFree(g, raceWish.Kart) && g.Phase is RacePhase.Waits or RacePhase.Over) { if(live.World.Mine >= 0) raceWish.Kart = live.World.Mine; else { raceWish.Kart = RaceAnyKart(g); if(raceWish.Kart < 0) { rpSaid = "All eight karts are taken."; RaceLeave(); return; } } raceSaidAt = 0; }
        if(live.World.Told.Phase == RacePhase.Lights) raceWish.Ready = false; raceAway = SelfActor() is { } me && Root(me.Address, out var at, out _, out _) && Vector3.Distance(at, item.P.Grip.At) > (RaceNear + 6) * MathF.Max(1, item.P.Size) ? raceAway + dt : 0; if(raceAway > 3) RaceLeave();
    }

    /// <summary>(Its menu.)</summary>
    private void RaceMenu(RpItem item) {
        var key = PoolKey(item); if(!raceLives.TryGetValue(key, out var live)) return; if(live.Keep is { Running: true } keep && ImGui.MenuItem("Stop the race")) keep.Stop(); if(raceMine == key && ImGui.MenuItem("Leave race")) RaceLeave();
        Look.PanelHeading("Drivers", Dalamud.Interface.FontAwesomeIcon.User, 234 * UiScale);
        ImGui.SetNextItemWidth(150 * UiScale); var head = config.RpRaceHead * 100; if(ImGui.SliderFloat("Head size", ref head, 100, 320, "%.0f%%")) config.RpRaceHead = Math.Clamp(head / 100, 1, 3.2f); if(ImGui.IsItemDeactivatedAfterEdit()) Save();
    }
}
