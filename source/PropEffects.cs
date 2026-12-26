using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using SlappyProps;

namespace GrabbySlappy;

// Smoke off a lit cigarette's tip, a drag blown out, a vape's cloud, the bubbles in a fizzy drink: puffs, each a flat picture of
// smoke turned to the camera, let go of one after another and carried by the air. Drawn on the card (PictureFrames.cs).
/// <summary>What props do beside being there: smoke, steam, flames, sparks and ash, soap bubbles, a pour, a camera's flash, what's heard of them.</summary>
internal sealed partial class PropEffects(Dictionary<long, RpItem> rpItems, Dictionary<nint, (SlappyProps.Pose Lips, float Scale)> rpLips, Dictionary<nint, Vector3> rpSeams,
    Dictionary<(nint Who, int Side), RpArm> rpArms, Overlay overlay, OverlayGate picture, SoundEngine sounds, Random random, PropEffects.Asks asks) {
    /// <summary>What they're told by whoever has them.</summary>
    internal sealed record Asks(Func<Settings> Config, Func<float> Dt, Func<Vector2> View, Func<bool> PictureOn, Func<bool> ScreenRests, Func<Dictionary<string, PropRig>?> Rigs, Func<long, PictureFor, bool> Ready,
        Func<nint, bool> Unseen, Func<Prop, nint> WhoHas, Func<nint, nint, nint> ModelOf, Func<nint, nint, nint> StandInOf, PutsBones PutBones, Func<RpItem, Vector3, float> Under,
        Plays Play, Allows Allow, Func<float> GameVolume, From SoundFrom, Func<string, float[]?> Clip, Func<nint, bool> Alive);
    internal delegate bool PutsBones(RpItem kept, nint model, nint stand, PropRig rig, Part[] parts, Vector3 grip, Quaternion turn, float size);
    internal delegate void Plays(string name, Vector3 at, float volume, float far, nint source);
    internal delegate bool Allows(nint source, out PairChannel? channel);
    internal delegate float From(Vector3? at, float? far, out float pan, out float? heard);
    private Settings config => asks.Config();
    private float lastDt => asks.Dt();
    private Vector2 viewSize => asks.View();
    private bool PictureOn => asks.PictureOn();
    private bool RpScreenRests => asks.ScreenRests();
    private Dictionary<string, PropRig>? rpRigs => asks.Rigs();
    private bool GhostHostReady(long now, PictureFor who) => asks.Ready(now, who);
    private bool RpUnseen(nint who) => asks.Unseen(who);
    private nint RpWhoHas(Prop p) => asks.WhoHas(p);
    private nint RpModelOf(nint owner, nint slot) => asks.ModelOf(owner, slot);
    private nint StandInOf(nint holder, nint leashed) => asks.StandInOf(holder, leashed);
    private bool RpPutBones(RpItem kept, nint model, nint stand, PropRig rig, Part[] parts, Vector3 grip, Quaternion turn, float size) => asks.PutBones(kept, model, stand, rig, parts, grip, turn, size);
    private float RpUnder(RpItem item, Vector3 at) => asks.Under(item, at);
    private void PlaySound(string name, Vector3 at, float volume, float far, nint source) => asks.Play(name, at, volume, far, source);
    private bool AllowSound(nint source, out PairChannel? channel) => asks.Allow(source, out channel);
    private float GameSoundVolume() => asks.GameVolume();
    private float SoundFrom(Vector3? at, float? far, out float pan, out float? heard) => asks.SoundFrom(at, far, out pan, out heard);
    private float[]? SoundClip(string name) => asks.Clip(name);
    private bool ObjectAlive(nint who) => asks.Alive(who);

    internal struct Smoke { public Vector3 At, Go; public float Age, Life, From, To, Thick, Turn, Spin, Own, Stretch, Light, Rise, Drag, Sway, Grow; public int Tile, Hot; public Vector3 Along; public long Who; }   // (Along: a stretch of a thread drawn out by someone moving, half of it; Who: whose breath)
    internal struct Walk { public Vector3 Was, By, Head; public float Size; public bool Had; }   // (someone on the move: how fast; the middle of their head)
    private readonly Dictionary<long, Walk> rpWalks = new();
    internal sealed class Smoker { public Vector3 Was, Last; public bool Had; public float Owed, Bubbles, Struck, Lean, Fast; public Vector3 Went; public int Seen; public readonly List<(Vector3 At, float Age, float Life, float Size)> Fizz = new(); }

    private readonly List<Smoke> rpSmoke = new();
    private readonly Dictionary<long, Smoker> rpSmokers = new();
    internal readonly Random rpAir = new();
    private readonly SmokePuff[][] rpSmokeSpare = { new SmokePuff[SmokeMost], new SmokePuff[SmokeMost], new SmokePuff[SmokeMost], new SmokePuff[SmokeMost] };
    private int rpSmokeTurn;
    private float rpSmokeTime;

    internal bool RpSmokeAny => rpSmoke.Count > 0 || rpFlows.Count > 0 || rpRuns.Count > 0 || overlay.Has(OverlayLayer.Smoke) || overlay.Has(OverlayLayer.Pour);
    private float Air(float from, float to) => from + (to - from) * rpAir.NextSingle();

    private void RpSmokeClear() {
        rpSmoke.Clear();
        rpSoap.Clear();
        rpSmokers.Clear();
        rpWalks.Clear();
        rpLips.Clear();
        rpSeams.Clear();
        rpFlows.Clear();
        rpStreams.Clear();
        rpRuns.Clear();
        overlay.Hide(OverlayLayer.Smoke);
        overlay.Hide(OverlayLayer.Pour);
    }

    /// <summary>(The bone update, the props where they are) a moment on.</summary>
    internal void RpSmokeStep(PropScene scene) {
        if(!config.RpSmoke && rpSmokers.Count > 0) RpSmokeClear();   // (a pour's no smoke: that stays)
        var dt = Math.Clamp(lastDt, 0, .1f);
        rpSmokeTime = (rpSmokeTime + dt) % 3600;
        if(config.RpSmoke) RpWalks(dt);
        RpSmokeAge(rpSmoke, dt, rpSmokeTime, rpWalks);
        RpPourStep(scene, dt);
        if(config.RpSmoke) foreach(var item in rpItems.Values) {
            var p = item.P;
            var steams = RpSteams(p);
            if(!p.Lit && !p.Fizzy && steams <= 0 && p.Rig.Kind != "lighter" || !item.Shown) { rpSmokers.Remove(p.Id); continue; }
            if(!rpSmokers.TryGetValue(p.Id, out var from)) rpSmokers[p.Id] = from = new Smoker();
            from.Seen = renderFrame;
            // (coals give off next to none, a match none; a cigar's is thicker, off where it's got to)
            if(p.Lit && p.Rig.Kind == "smoke" && !p.Spent) {
                var tip = item.DrawnAt + Vector3.Transform((p.Tip - p.Rig.Anchor) * p.Size, item.DrawnTurn);
                RpSmoulder(from, tip, p.Size * (p.Rig.Thick > .007f ? 1.5f : 1), dt);
            }
            if(p.Fizzy) RpFizz(from, item, dt);
            if(steams > 0) RpSteam(from, item, steams, dt);
            if(p.Rig.Kind == "lighter" && p.Rig.Jet.Length != 3) RpBurn(from, item, dt);
        }
        if(config.RpSmoke) RpSoapStep(scene, dt);
        (rpSteamWanted, rpSteamWants) = (rpSteamWants, 0);
        if(config.RpSmoke) foreach(var cue in scene.Faces) if(cue.Exhale > .03f && !RpUnseen((nint)cue.Actor) && rpLips.TryGetValue((nint)cue.Actor, out var mouth)) {
            bool vape = false, joint = false;
            foreach(var p in scene.Props.Values) if(p.Busy && RpWhoHas(p) == (nint)cue.Actor) { vape |= p.Rig.Kind is "vape" or "hose" or "bong"; joint |= p.Like == "rp_joint" || p.Rig.Thick > .007f; }
            RpBreathe(cue.Actor, mouth.Lips, mouth.Scale, cue.Exhale, vape, dt, joint);
        }
        RpSmokePublish();
    }

    /// <summary>How fast everyone who has something is going: their breath goes with them a while.</summary>
    private void RpWalks(float dt) {
        foreach(var (who, mouth) in rpLips) {
            var had = rpWalks.GetValueOrDefault(who);
            rpWalks[who] = RpWalkOn(had, mouth.Lips, mouth.Scale, dt);
        }
        if(rpWalks.Count > rpLips.Count) foreach(var gone in new List<long>(rpWalks.Keys)) if(!rpLips.ContainsKey((nint)gone)) rpWalks.Remove(gone);
    }

    internal static Walk RpWalkOn(Walk w, SlappyProps.Pose lips, float scale, float dt) {
        var by = w.Had && dt > 1e-4f ? (lips.At - w.Was) / dt : Vector3.Zero;
        // (put somewhere else: that's no walking)
        if(!float.IsFinite(by.LengthSquared()) || by.Length() > 25) by = w.By = Vector3.Zero;
        return new Walk { Was = lips.At, By = Vector3.Lerp(w.By, by, 1 - MathF.Exp(-dt * 12)), Head = lips.At + lips.Axis(new Vector3(0, .05f, -.085f)) * scale, Size = scale, Had = true };
    }

    /// <summary>A thin thread off the tip: puff after puff so near one another it's a line, coming apart as it climbs.</summary>
    private void RpSmoulder(Smoker from, Vector3 tip, float size, float dt) {
        if(!from.Had || Vector3.DistanceSquared(from.Was, tip) > 1) { from.Was = from.Last = tip; from.Had = true; }
        // (someone moving: it's drawn out into one long thread - so many stretches of it that it bends, each as long as from one to the next)
        var fast = dt > 1e-4f ? Vector3.Distance(from.Last, tip) / dt : 0;
        from.Last = tip;
        from.Fast += (fast - from.Fast) * (1 - MathF.Exp(-dt * 8));
        var drawn = Math.Clamp((fast - .10f) / .25f, 0, 1);
        from.Owed += dt * RpSmokeShare(tip) * MathF.Max(44, MathF.Min(fast / .035f, 170));
        var n = (int)from.Owed;
        from.Owed -= n;
        if(n == 0 && drawn > .5f) (n, from.Owed) = (1, 0);   // (never off the tip)
        // (a stretch ends where the tip was then: laid out round that spot, half of the last one was out in front of the cigarette)
        var each = n > 0 ? (tip - from.Was) / n : Vector3.Zero;
        // (a real one's is a hair of it, hardly there: thin and faint, gone within a hand's breadth or two)
        var wide = (.0015f + .0010f * drawn) * size;
        var long_ = each.Length() * .5f;
        var back = drawn > 0 && long_ > 1e-5f ? each / (long_ * 2) * ((long_ * StretchOver + wide) * StretchShare(long_, wide)) : Vector3.Zero;
        for(var i = 0; i < n && rpSmoke.Count < SmokeMost - 200; i++) {
            var t = (i + 1f) / n;
            var thin = drawn > .5f || rpAir.Next(4) != 0;
            rpSmoke.Add(new Smoke {
                At = Vector3.Lerp(from.Was, tip, t) - back + new Vector3(Air(-1, 1), 0, Air(-1, 1)) * .0009f * size, Go = new Vector3(Air(-.004f, .004f), Air(.066f, .076f), Air(-.004f, .004f)),
                Age = (1 - t) * dt, Life = Air(2.2f, 3.8f) / (1 + .55f * MathF.Min(from.Fast, 4)), Along = drawn > 0 ? (tip - from.Was) * (.5f / n) : Vector3.Zero, From = wide, To = Air(.016f, .036f) * size, Thick = (thin ? .15f : .16f) * (1 + .9f * drawn), Grow = 1.7f, Turn = Air(-.35f, .35f), Spin = Air(-.12f, .12f),
                Own = Air(0, 60), Stretch = Air(1.5f, 2.1f), Light = Air(.95f, 1.08f), Rise = .012f, Drag = .16f, Sway = .034f, Tile = thin ? 12 + rpAir.Next(3) : 8 + rpAir.Next(4),
            });
        }
        if(n > 0) from.Was = tip;
    }

    /// <summary>A lighter: sparks as it's struck, and how the flame's leaning.</summary>
    private void RpBurn(Smoker from, RpItem item, float dt) {
        var p = item.P;
        var wick = item.DrawnAt + Vector3.Transform((new Vector3(p.Rig.Tip) - p.Rig.Anchor) * p.Size, item.DrawnTurn);
        if(from.Had && dt > 0) from.Went = Vector3.Lerp(from.Went, (wick - from.Was) / dt, 1 - MathF.Exp(-dt * 9));
        if(from.Went.Length() > 3 || !float.IsFinite(from.Went.LengthSquared())) from.Went = Vector3.Zero;
        (from.Was, from.Had) = (wick, true);
        if(p.Action > .45f && from.Struck <= .45f) {
            var out_ = Vector3.Transform(Vector3.UnitX, item.DrawnTurn);
            for(var i = 0; i < 16 && rpSmoke.Count < SmokeMost; i++)
                rpSmoke.Add(new Smoke { At = wick - out_ * (.009f * p.Size), Go = out_ * Air(.10f, .75f) + new Vector3(Air(-.35f, .35f), Air(.05f, .75f), Air(-.35f, .35f)), Life = Air(.07f, .24f), From = Air(.0007f, .0013f) * p.Size, To = .0004f * p.Size,
                    Thick = 1, Grow = 1, Stretch = 1, Light = 1, Rise = -3.5f, Drag = 2, Hot = 3 });
        }
        from.Struck = p.Action;
    }

    private readonly Dictionary<long, float> rpBreath = new();

    /// <summary>Blown out: a narrow jet from the lips, slowed by the air, billowing out and hanging there.</summary>
    private void RpBreathe(long who, SlappyProps.Pose lips, float scale, float strength, bool vape, float dt, bool joint = false) {
        var owed = rpBreath.GetValueOrDefault(who) + dt * strength * (vape ? 59 : joint ? 49 : 39) * RpSmokeShare(lips.At);
        var n = (int)owed;
        rpBreath[who] = owed - n;
        var ahead = lips.Axis(Vector3.UnitZ);
        Vector3 side = lips.Axis(Vector3.UnitX), up = lips.Axis(Vector3.UnitY);
        for(var i = 0; i < n && rpSmoke.Count < SmokeMost; i++) {
            var speed = Air(.34f, .60f) * (.5f + .5f * strength) * (vape ? 1.05f : 1);
            var way = ahead + side * Air(-.17f, .17f) + up * Air(-.16f, .12f);
            var early = Air(0, dt);
            rpSmoke.Add(new Smoke {
                Who = who, At = lips.At + (ahead * .012f + side * Air(-.006f, .006f)) * scale + way * speed * early, Go = way * speed * scale, Age = early, Life = vape ? Air(3.6f, 6.2f) : Air(2.7f, 4.6f),
                From = Air(.010f, .016f) * scale, To = (vape ? Air(.24f, .42f) : Air(.15f, .27f)) * scale, Thick = (vape ? .36f : .27f) * Air(.35f, 1.5f), Grow = .72f, Turn = Air(0, MathF.Tau), Spin = Air(-.24f, .24f),
                Own = Air(0, 60), Stretch = Air(.85f, 1.15f), Light = Air(.94f, 1.08f), Rise = .016f, Drag = Air(1.2f, 1.8f), Sway = .034f, Tile = rpAir.Next(4) == 0 ? 12 + rpAir.Next(3) : rpAir.Next(8),
            });
        }
    }

    /// <summary>Every puff a moment on: carried up, slowed, swayed by the same air as those by it, grown, gone.</summary>
    internal static void RpSmokeAge(List<Smoke> all, float dt, float time, Dictionary<long, Walk>? walks = null) {
        var kept = 0;
        var drags = dt;
        for(var i = 0; i < all.Count; i++) {
            var s = all[i];
            s.Age += dt;
            if(s.Age >= s.Life || !float.IsFinite(s.At.LengthSquared())) continue;
            var a = s.At;
            var up = Math.Clamp(s.Age * .9f - .1f, 0, 1);   // (a thread's straight at first)
            var air = new Vector3(MathF.Sin(a.Y * 17 - time * 1.1f + a.Z * 3) + .7f * MathF.Sin(a.Y * 37 - time * 1.8f + s.Own * .012f), .35f * MathF.Sin(a.X * 9 + time * .6f),
                MathF.Cos(a.Y * 14 - time * .9f + a.X * 3) + .7f * MathF.Cos(a.Y * 33 - time * 1.6f + s.Own * .012f));
            s.Go = s.Go * MathF.Exp(-s.Drag * drags) + (air * (s.Sway * up) + Vector3.UnitY * s.Rise) * dt;
            s.At += s.Go * dt;
            // (breathed out by someone who's going somewhere: along with them, out ahead of their face - then left behind, round
            // their head, never through it)
            if(s.Who != 0 && walks != null && walks.TryGetValue(s.Who, out var walk) && walk.By.Length() is var pace && pace > .3f) {
                var with = 1 - SmoothStep(Math.Clamp((s.Age - .55f) / 1.1f, 0, 1));
                s.At += walk.By * (with * dt);
                var way = walk.By / pace;
                var off = s.At - walk.Head;
                var along = Vector3.Dot(off, way) / (.30f * walk.Size);
                if(with < 1 && along is > -1 and < 1) {
                    var beside = off - way * Vector3.Dot(off, way);
                    // (to one side or the other or over it, each its own way: under it there's the rest of them)
                    var (over, across) = MathF.SinCos((.12f + .76f * (s.Own * 1.618f % 1)) * MathF.PI);
                    var side = SafeNormal(Vector3.Cross(Vector3.UnitY, way), Vector3.UnitX) * across + Vector3.UnitY * over;
                    var room = .20f * walk.Size * MathF.Sqrt(1 - along * along) - Vector3.Dot(beside, side);
                    if(room > 0) s.At += side * (room * MathF.Min(1, (1 - with) * 5) * MathF.Min(1, pace - .3f));
                }
            }
            s.Turn += s.Spin * dt;
            all[kept++] = s;
        }
        all.RemoveRange(kept, all.Count - kept);
    }

    /// <summary>How a puff's turned to the camera and how long it is: a stretch of a drawn-out thread lies along it.</summary>
    internal static (float Turn, float Stretch) RpDrawnOut(in Smoke s, Vector3 camera, float size) {
        var own = 1 + (s.Stretch - 1) * MathF.Min(1, s.Age * 2);
        if(s.Along == Vector3.Zero) return (s.Turn, own);
        var view = SafeNormal(camera - s.At, Vector3.UnitZ);
        var right = SafeNormal(Vector3.Cross(Vector3.UnitY, view), Vector3.UnitX);
        float x = Vector3.Dot(s.Along, right), y = Vector3.Dot(s.Along, Vector3.Cross(view, right));
        var half = MathF.Sqrt(x * x + y * y);
        var share = StretchShare(half, size);   // (hardly longer than it's wide by now: as any)
        return (half < 1e-5f ? s.Turn : SwingBetween(s.Turn, s.Turn + SwingHalf(MathF.Atan2(-x, y) - s.Turn), share), own + ((half * StretchOver + size) / size - own) * share);
    }
    private const float StretchOver = 1.6f;               // (each a little over into the one before it)
    internal static float StretchShare(float half, float wide) => Math.Clamp(half / wide * 1.6f - .4f, 0, 1);
    // (a stretch has no front: half a turn's none)
    internal static float SwingHalf(float a) => a - MathF.PI * MathF.Round(a / MathF.PI);

    /// <summary>How big and how thick a puff is at its age.</summary>
    internal static (float Size, float Thick) RpPuffAt(in Smoke s) {
        var t = Math.Clamp(s.Age / s.Life, 0, 1);
        var size = s.From + (s.To - s.From) * MathF.Pow(t, s.Grow);
        var there = (s.Along == Vector3.Zero ? Math.Clamp(s.Age / .07f, 0, 1) : 1) * MathF.Pow(1 - t, 1.25f) * (1 - .45f * t);
        return (size, s.Thick * there);
    }

    /// <summary>Bubbles up the inside of a glass, near its side.</summary>
    private void RpFizz(Smoker from, RpItem item, float dt) {
        var p = item.P;
        var fizz = from.Fizz;
        var top = p.Rig.Surface(p.Fill).z;
        var drink = item.Drink;
        var floor = p.Rig.Bands.Length > 0 ? p.Rig.Bands[0][0] : 0;
        for(var i = fizz.Count - 1; i >= 0; i--) {
            var b = fizz[i];
            b.Age += dt;
            b.At.Z += dt * (.030f + b.Size * 14);
            if(b.Age > b.Life || b.At.Z > (drink?.TopAt(MathF.Atan2(b.At.Y, b.At.X)) ?? top) - .001f) fizz.RemoveAt(i); else fizz[i] = b;
        }
        if(p.Fill <= .02f) return;
        from.Bubbles += dt * 34;
        for(; from.Bubbles >= 1; from.Bubbles--) {
            if(fizz.Count > 130) continue;
            var a = Air(0, MathF.Tau);
            var z = floor + (top - floor) * MathF.Pow(rpAir.NextSingle(), 1.8f) * .8f;
            var r = p.Rig.Surface(1).r + .0012f + p.Rig.Shell + .0004f;
            fizz.Add((new Vector3(MathF.Cos(a) * r, MathF.Sin(a) * r, z), 0, 6, Air(.0006f, .0015f)));
        }
    }

    private static readonly float JetGlow = Aftertouch.Render.EffectSprite.Colour(new(.30f, .50f, 1)), JetHeart = Aftertouch.Render.EffectSprite.Colour(new(.75f, .90f, 1));

    private sealed class SmokeFarFirst : IComparer<SmokePuff> {
        private static readonly SmokeFarFirst only = new();
        private Vector3 eye;
        internal static SmokeFarFirst From(Vector3 eye) { only.eye = eye; return only; }
        public int Compare(SmokePuff a, SmokePuff b) => Vector3.DistanceSquared(b.At, eye).CompareTo(Vector3.DistanceSquared(a.At, eye));
    }

    /// <summary>All of it, the furthest first, to be drawn.</summary>
    private void RpSmokePublish() {
        var fizz = 0;
        foreach(var from in rpSmokers.Values) fizz += from.Fizz.Count;
        var alight = false;
        var rests = picture.Smoke.On(Environment.TickCount64);   // (it couldn't be drawn a moment ago: tried again in a while)
        PropScene.JetDrawn = config.RpSmoke && PictureOn && !rests;   // (not drawn: the torch's own flame, on its model)
        if(config.RpSmoke) foreach(var item in rpItems.Values) alight |= item.Shown && (item.P.Flame > .01f || item.P.Lit);
        if(rests || rpSmoke.Count == 0 && rpStreams.Count == 0 && fizz == 0 && !alight && !RpSoapAny || !CameraPosition(out var camera)) { overlay.Hide(OverlayLayer.Smoke); return; }
        var now = Environment.TickCount64;
        if(!GhostHostReady(now, PictureFor.Effect)) return;
        var puffs = rpSmokeSpare[rpSmokeTurn = (rpSmokeTurn + 1) % rpSmokeSpare.Length];
        var anchor = rpSmoke.Count > 0 ? rpSmoke[0].At : rpStreams.Count > 0 ? rpStreams[0].At : camera;
        var n = 0;
        foreach(var stream in rpStreams) if(n < SmokeMost) puffs[n++] = stream with { At = stream.At - anchor };
        foreach(var item in rpItems.Values) if(rpSmokers.TryGetValue(item.P.Id, out var from)) foreach(var b in from.Fizz) {
            if(n >= SmokeMost) break;
            var at = item.DrawnAt + Vector3.Transform((b.At - item.P.Rig.Anchor) * item.P.Size, item.DrawnTurn);
            if(n == 0 && rpSmoke.Count == 0) anchor = at;
            puffs[n++] = new SmokePuff { At = at - anchor, Size = b.Size * item.P.Size, Thick = .9f * Math.Clamp(b.Age * 8, 0, 1), Tile = 15, Stretch = 1, Light = 1.25f };
        }
        // (a flame, the light off it - and a cigarette's end, brighter on a drag)
        if(alight) foreach(var item in rpItems.Values) {
            var p = item.P;
            if(!item.Shown || n > SmokeMost - 4 || p.Flame <= .01f && !p.Lit) continue;
            // (where it burns: down to where a cigarette's got to, the coals of a hookah - that has no tip)
            var tip = item.DrawnAt + Vector3.Transform((PropScene.CatchAt(p) - p.Rig.Anchor) * p.Size, item.DrawnTurn);
            if(n == 0 && rpSmoke.Count == 0) anchor = tip;
            var view = SafeNormal(camera - tip, Vector3.UnitZ);
            if(p.Flame > .01f && p.Rig.Jet.Length == 3) {
                // (a torch: roaring out of its nozzle, blue, and its light on what's near)
                var way = SafeNormal(Vector3.Transform(new Vector3(p.Rig.Jet), item.DrawnTurn), Vector3.UnitZ);
                var (turn, picture) = Aftertouch.Render.EffectSprite.Aim(way);
                var roar = 1 + .05f * MathF.Sin(rpSmokeTime * 47) + .04f * MathF.Sin(rpSmokeTime * 83);
                var far = .085f * p.Size * (.25f + .75f * p.Flame);
                puffs[n++] = new SmokePuff { At = tip - anchor, Size = .0135f * p.Size, Thick = MathF.Min(1, p.Flame * 1.4f), Turn = turn, Tile = picture, Own = p.Id % 50, Stretch = far * (1 + .3f * (roar - 1)), Light = 1, Hot = 6 };
                puffs[n++] = new SmokePuff { At = tip + way * (far * .30f) + view * .010f - anchor, Size = .085f * p.Size, Thick = .55f * p.Flame * roar, Own = JetGlow, Stretch = 1, Light = 1, Hot = 2 };
                puffs[n++] = new SmokePuff { At = tip + way * (far * .12f) + view * .006f - anchor, Size = .020f * p.Size, Thick = .9f * p.Flame * roar, Own = JetHeart, Stretch = 1, Light = 1, Hot = 2 };
            } else if(p.Flame > .01f) {
                var went = rpSmokers.TryGetValue(p.Id, out var burns) ? burns.Went : Vector3.Zero;
                var across = SafeNormal(Vector3.Cross(Vector3.UnitY, view), Vector3.UnitX);
                var flicker = 1 + .09f * MathF.Sin(rpSmokeTime * 23) + .07f * MathF.Sin(rpSmokeTime * 41 + 1);
                puffs[n++] = new SmokePuff { At = tip - anchor, Size = .0165f * p.Size * (.55f + .45f * p.Flame) * (1 + .04f * MathF.Sin(rpSmokeTime * 17)), Thick = p.Flame, Turn = Math.Clamp(-1.6f * Vector3.Dot(went, across), -.9f, .9f), Own = p.Id % 50, Stretch = 1, Light = 1, Hot = 1 };
                puffs[n++] = new SmokePuff { At = tip + Vector3.UnitY * (.018f * p.Size) + view * .012f - anchor, Size = .135f * p.Size, Thick = .50f * p.Flame * flicker, Stretch = 1, Light = 1, Hot = 2 };
            }
            if(p.Lit) puffs[n++] = new SmokePuff { At = tip + view * (.004f * p.Size) - anchor, Size = (p.Rig.Kind == "hookah" ? .026f : .010f) * p.Size, Thick = (.34f + .32f * p.Action) * (1 + .10f * MathF.Sin(rpSmokeTime * 5 + p.Id)), Stretch = 1, Light = 1, Hot = 2 };
        }
        foreach(ref var s in System.Runtime.InteropServices.CollectionsMarshal.AsSpan(rpSmoke)) {
            if(n >= SmokeMost) break;
            var (size, thick) = RpPuffAt(s);
            if(thick < .004f) continue;
            var (turned, stretch) = RpDrawnOut(s, camera, size);
            puffs[n++] = new SmokePuff { At = s.At - anchor, Size = size, Thick = thick, Turn = turned, Tile = s.Tile, Own = s.Own, Stretch = stretch, Light = s.Light, Hot = s.Hot };
        }
        if(config.RpSmoke) n = RpSoapDrawn(puffs, n, anchor);
        var view_ = OverlayView();
        RpSmokeScreens = viewSize.X < 1 ? 8 : RpSmokeScreensFor(viewSize);
        if(view_ is { } through) n = RpSmokeFits(puffs, n, anchor, through);
        var eye = camera - anchor;
        Array.Sort(puffs, 0, n, SmokeFarFirst.From(eye));
        if(n == 0) overlay.Hide(OverlayLayer.Smoke); else overlay.Show(OverlayLayer.Smoke, new SmokeFrame(puffs, n, anchor, rpSmokeTime, now, view_));
    }
}
