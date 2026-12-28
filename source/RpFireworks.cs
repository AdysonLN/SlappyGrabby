using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using Dalamud.Bindings.ImGui;
using SlappyProps;

using static GrabbySlappy.CardTables;

using static GrabbySlappy.Races;

namespace GrabbySlappy;

// Fireworks and sparklers in the game: every spark drawn on the card (Aftertouch's FireRenderer), their light on what's round them, their smoke, what
// they sound like and how long that takes to get here - and how they're put up, set and lit. What each does and when: FireShow.cs.
internal sealed partial class Fireworks(GameParts parts) : Game(parts) {
    // ---- what the props ask (Games.cs)
    internal override bool Has(string kind) => kind is "firework" or "sparkler";
    internal override bool Several => true;
    internal override Vector3 Beside(Vector3 spot, Quaternion turn) => FireSpot(spot, turn);
    internal override void PutUp(RpItem item) => FirePutUp(item);
    internal override void Menu(RpItem item, nint me) => FireMenu(item, me);
    internal override string PutUpSays(string type) => "Shift + drag moves it, click it to light it. Right-click for its colours and more.";
    internal override (string[] Poses, string[] Tips, string[] Dyes, (string Name, string Dyes)[] Sets)? Words(string type) => FireWords(type);
    /// <summary>One that's going off stays where it is.</summary>
    internal override bool Played(RpItem item) => item.P is { Rig.Kind: "firework", Lit: true } && props.Scene?.FireOver(item.P) != true;
    internal override string Says(RpItem item) => FireSaying(item.P);
    internal override string SaysMore(RpItem item) => item.P.Fire.More();
    internal override void Hears(RpItem item, string said) { var both = said.Split('|'); if(FireSet.Read(both[0]) is { } fire) FireHeard(item, both.Length > 1 ? fire.With(both[1]) : fire, both[0].Split(':') is { Length: 7 } words ? words[6] : string.Empty); }
    internal override void Again(RpItem item) => FireAgain(item);
    internal override (string Name, Action Does)? First(RpItem item, int free) => item.P.Rig.Kind == "firework" ? FireFirst(item, free) : null;
    internal override float Comes => 2.4f;
    internal override bool Holds(nint who, int side) => FireRests(who, side) != null;
    internal override bool Aim(nint who, int side, PropHands.RpArm arm) { if(FireRests(who, side) is { } on) Games.Cards.CardAim(who, side, arm, on); return true; }

    // ---- what's drawn
    internal const int SkyMost = 260, SkyLightsMost = 24, SkyTrailMost = 420;   // (bursts and streams at once; lights to pick from; dots of light left standing)
    private readonly (FireEmitter[] Bursts, FireLight[] Lights)[] skySpare = Enumerable.Range(0, 4).Select(_ => (new FireEmitter[SkyMost], new FireLight[SkyLightsMost])).ToArray();
    internal const float SkyBright = 1, SkyLit = 1;         // (how bright all of the sparks are; how strongly they light up what's round them)
    private int skyTurn;
    private readonly List<FireEmitter> skyTo = new();
    private readonly List<FireLight> skyLights = new();
    private readonly List<FireSound> skySounds = new();
    private readonly Vector2[][] skyForms = [FireShow.Form(0), FireShow.Form(1), FireShow.Form(2)];

    /// <summary>One that's there, as it goes here.</summary>
    internal sealed class FireLive {
        public bool Was, New;                              // (lit, last time; a pair's: they've said it's just been lit)
        public float HeardTo;                              // (as of when there's been something to hear)
        public Vector3 Right = Vector3.UnitX, Tip, Moved, Mark;  // (which way a heart's right is: as you look at it. A sparkler's end, how fast that goes, where its light was left last)
        public bool Had;
        public float Strong, Smokes, Spent;                // (Spent: empty for so long, and nobody's at it)
        public long Lit;                                   // (which time it's been lit this is)
        public readonly List<(Vector3 At, float Age, float Life)> Trail = new();
    }
    private readonly List<(double Due, string Name, Vector3 At, float Loud, float Far, nint Source)> skyHeard = new();
    private readonly Dictionary<string, float> fireAhead = new();   // (each pair's clock, against this one: seconds)
    internal const float FireNew = .8f;                     // (seconds: it's only just been lit)
    internal bool rpTrails;
    internal bool RpSkyAny => skyTo.Count > 0 || Games.Races.RaceFire || rpTrails || skyHeard.Count > 0;

    internal void RpFireClear() {
        its.Overlay.Hide(OverlayLayer.Sky);
        skyHeard.Clear();
        rpTrails = false;
        fireDown = default; fireSquats.Clear();
    }

    /// <summary>(The bone update, the props where they are) a moment on.</summary>
    internal void RpFireStep(PropScene scene) {
        skyTo.Clear();
        skyLights.Clear();
        var (now, dt) = (RpClock, Math.Clamp(lastDt, 0, .1f));
        var trails = false;
        fireGone.Clear();
        foreach(var item in props.All) {
            var p = item.P;
            if(p.Rig.Kind is not ("firework" or "sparkler")) continue;
            var live = item.Fire ??= new FireLive();
            if(p.Rig.Kind == "firework") FireStands(scene, item, live, dt); else FireHeld(scene, item, live, dt);
            trails |= live.Trail.Count > 0;
        }
        // (empty for long enough: away with it, a little smoke where it stood)
        foreach(var (id, at) in fireGone) { for(var i = 0; i < 4; i++) FireSmoke(at + Vector3.UnitY * (.04f + .05f * i), .04f, .22f, .16f, 1.3f, .3f); if(fireAsks == id) fireAsks = 0; props.Remove(id); }
        rpTrails = trails;
        if(Games.Races.RaceFire) Games.Races.RaceSparks(skyTo, skyLights);
        // (seen first, heard after: as long as it takes from there)
        for(var i = skyHeard.Count - 1; i >= 0; i--) {
            var s = skyHeard[i];
            if(now < s.Due && s.Due - now < 5) continue;
            skyHeard.RemoveAt(i);
            if(now - s.Due < .5) PlaySound(s.Name, s.At, s.Loud * (.92f + .16f * rpAir.NextSingle()), far: s.Far, source: s.Source);
        }
        SkyPublish();
    }

    /// <summary>What's put down: from its fuse on, for as long as it goes.</summary>
    private void FireStands(PropScene scene, RpItem item, FireLive live, float dt) {
        var p = item.P;
        if(!p.Lit || !p.Placed) { (live.Was, live.HeardTo, live.Spent) = (false, 0, 0); return; }
        // (lit again before it was ever seen out)
        if(live.Lit != p.LitSerial) (live.Lit, live.Was, live.HeardTo, live.Spent) = (p.LitSerial, false, 0, 0);
        if(!live.Was) {
            live.Was = true;
            if(item.From.Length == 0) {
                // (yours: since now. As high as there's room for)
                var high = FireRoof(p) is { } roof ? Math.Min(p.Fire.High, (int)MathF.Max(3, roof - 2)) : p.Fire.High;
                scene.SetFire(p.Id, p.Fire with { Since = FireSet.Now(), High = high });
            } else if(p.Fire.Since > 0) {
                // (a pair's: since when they say. Heard of as it was lit, that's now - and how far their clock's off this one, for those heard of late)
                var ago = FireSet.Ago(p.Fire.Since, FireSet.Now());
                if(live.New) fireAhead[item.From] = ago;
                else p.Ahead = ago - fireAhead.GetValueOrDefault(item.From) is var since and < 3600 ? Math.Max(0, since) : 3600;
            }
            live.HeardTo = p.Ahead > .5 ? scene.FireAge(p) : 0;
        }
        var age = scene.FireAge(p);
        var show = PropScene.ShowOf(p);
        // (yours, and empty: it goes by itself after a while. Not while somebody's lighting it anew)
        if(item.From.Length == 0 && age > show.Empty) {
            live.Spent = scene.AtFuse(p.Id) || fireDown.Id == p.Id ? 0 : live.Spent + dt;
            if(live.Spent > FireStaysEmpty && age > show.Ends) { fireGone.Add((p.Id, p.PutAt)); return; }
        }
        if(age > show.Ends + 2) { live.HeardTo = age; return; }
        // (a picture in the sky: turned to whoever looks)
        if(CameraPosition(out var camera)) live.Right = SafeNormal(Vector3.Cross((p.Grip.At - camera) with { Y = 0 }, Vector3.UnitY), live.Right);
        if(p.Rig.Fuse.Length == 3 && scene.FuseLeft(p) is var left and > .03f) {
            Vector3 root = new(p.Rig.Fuse), end = new(p.Rig.Coals);
            var at = p.World(root + (end - root) * left);
            FireShow.Sparkle(at, Vector3.Zero, FireShow.Hues[0].At, 1, rpSmokeTime, p.Id % 50, p.Size, skyTo, skyLights, fuse: true);
            FireGoes(p, "rp_fw_fuse_loop", at, .16f, 12);
        }
        skySounds.Clear();
        (Vector3, Quaternion) Tube(int i) {
            var at = new Vector3(p.Rig.Muzzle);
            if(p.Rig.Tubes.Length == 2) { var n = (int)p.Rig.Tubes[0]; at += new Vector3(i % n - (n - 1) / 2f, i / n % n - (n - 1) / 2f, 0) * p.Rig.Tubes[1]; }
            return (p.World(at), p.Grip.Turn);
        }
        show.At(age, live.HeardTo, Tube, live.Right, skyTo, skyLights, skySounds);
        live.HeardTo = age;
        foreach(var s in skySounds) FireHeard(p, s);
    }

    /// <summary>In a hand, lying there, thrown: sparks off its end, what it's drawn in the air.</summary>
    private void FireHeld(PropScene scene, RpItem item, FireLive live, float dt) {
        var p = item.P;
        for(var i = live.Trail.Count - 1; i >= 0; i--) { var t = live.Trail[i]; t.Age += dt; if(t.Age > t.Life) live.Trail.RemoveAt(i); else live.Trail[i] = t; }
        var lit = p.Lit && item is { Shown: true, Hidden: false };
        live.Strong += ((lit ? 1 : 0) - live.Strong) * (1 - MathF.Exp(-dt * (lit ? 9 : 14)));
        if(!lit) { live.Had = live.Was = false; if(live.Strong > .03f && item.Shown) Sparks(live.Tip); return; }
        var tip = item.DrawnAt + Vector3.Transform((PropScene.TipOf(p) - p.Rig.Anchor) * p.Size, item.DrawnTurn);
        // (somewhere else all at once: not from there to here)
        if(live.Had && Vector3.DistanceSquared(tip, live.Tip) > .5f) (live.Had, live.Moved) = (false, Vector3.Zero);
        if(live.Had && dt > 1e-4f) {
            live.Moved += ((tip - live.Tip) / dt - live.Moved) * (1 - MathF.Exp(-dt * 30));
            // (its light left standing where it's been: a moment, a heart for longer - a dot each thumb's breadth, however slow the picture)
            var life = p.Drawing ? 4.6f : .16f;
            var gap = .011f * p.Size; var far = Vector3.Distance(live.Mark, tip);
            for(var d = gap; d <= far && live.Trail.Count < 260; d += gap) live.Trail.Add((Vector3.Lerp(live.Mark, tip, d / far), dt * (1 - MathF.Min(1, d / far)), life));
            if(far >= gap) live.Mark = Vector3.Lerp(live.Mark, tip, MathF.Floor(far / gap) * gap / far);
        } else live.Mark = tip;
        (live.Tip, live.Had, live.Was) = (tip, true, true);
        Sparks(tip);
        FireGoes(p, "rp_fw_sparkler_loop", tip, .15f, 9);
        live.Smokes += dt * 1.6f;
        for(; live.Smokes >= 1; live.Smokes--) FireSmoke(tip + Vector3.UnitY * .01f, .008f, .07f, .10f, 1.6f, .10f);
        void Sparks(Vector3 at) => FireShow.Sparkle(at, live.Moved.Length() > 7 ? Vector3.Normalize(live.Moved) * 7 : live.Moved, FireShow.Hues[Math.Max(0, p.Fire.A)].At, live.Strong, rpSmokeTime, p.Id % 50, p.Size, skyTo, skyLights);
    }

    private void FireGoes(Prop p, string name, Vector3 at, float loud, float far) {
        its.Effects.Sounds(p.Id, name, at, loud, far, (nint)p.Owner);
    }

    /// <summary>Something's gone up, or open: how that sounds, when it's here - and what smoke there is of it.</summary>
    private void FireHeard(Prop p, in FireSound s) {
        var (name, loud, far) = s.What switch {
            "rocket" => ("rp_fw_rocket", .42f, 55f), "lift" => ($"rp_fw_lift_{rpAir.Next(1, 4)}", .42f, 55),
            "boom" or "boom_long" or "crackle" => ($"rp_fw_boom_{rpAir.Next(1, 4)}", .55f, 80 + 1.3f * p.Fire.High), _ => (string.Empty, 0, 0),
        };
        if(name.Length == 0) return;
        var takes = CameraPosition(out var camera) ? Vector3.Distance(camera, s.At) / 343f : 0;
        if(skyHeard.Count < 64) {
            skyHeard.Add((RpClock + takes, name, s.At, loud * s.Loud, far, (nint)p.Owner));
            if(s.What is "crackle" or "boom_long") skyHeard.Add((RpClock + takes + (s.What == "crackle" ? .9 : .5), s.What == "crackle" ? "rp_fw_crackle" : "rp_fw_sizzle", s.At, .42f * s.Loud, 95 + 1.3f * p.Fire.High, (nint)p.Owner));
        }
        var sky = s.What is "boom" or "boom_long" or "crackle";
        for(var i = 0; i < (sky ? 5 : 3); i++) {
            if(sky) FireSmoke(s.At + new Vector3(Air(-1, 1), Air(-1, 1), Air(-1, 1)) * (1.5f * s.Loud), .8f * s.Loud, 3.6f * s.Loud, .085f, 4.2f, .10f);
            else FireSmoke(s.At + Vector3.UnitY * (.05f + .22f * i), .05f, .38f, .22f, 1.9f, .5f);
        }
    }
    internal void FireSmoke(Vector3 at, float from, float to, float thick, float life, float up) {
        its.Effects.Puff(new SmokeAir.Puff { At = at, Go = new Vector3(Air(-.12f, .12f), up * Air(.7f, 1.4f), Air(-.12f, .12f)), Life = life * Air(.8f, 1.2f), From = from, To = to, Thick = thick, Grow = .55f, Turn = Air(0, MathF.Tau), Spin = Air(-.25f, .25f), Own = Air(0, 60), Stretch = 1, Light = Air(.45f, .60f), Rise = .02f, Drag = 1.4f, Sway = .10f, Tile = rpAir.Next(8) });
    }

    /// <summary>What a sparkler's drawn in the air: dots of its light, one next to the other (with the smoke: RpSmokePublish).</summary>
    internal int RpFireTrails(SmokePuff[] puffs, int n, Vector3 anchor) {
        if(!rpTrails) return n;
        var most = Math.Min(SmokeMost, n + SkyTrailMost);
        foreach(var item in props.All) {
            if(item.Fire is not { Trail.Count: > 0 } live) continue;
            var (size, hue) = (item.P.Size, FireShow.Hues[Math.Max(0, item.P.Fire.A)].At);
            var own = Aftertouch.Render.EffectSprite.Colour(Vector3.Lerp(hue, Vector3.One, .30f));
            foreach(var (at, age, life) in live.Trail) {
                if(n >= most) break;
                var left = 1 - age / life;
                puffs[n++] = new SmokePuff { At = at - anchor, Size = (life > 1 ? .020f : .011f) * size * (.6f + .4f * left), Thick = (life > 1 ? MathF.Min(1, 1.15f * MathF.Pow(left, .6f)) : .34f * MathF.Pow(left, 1.4f)), Own = own, Stretch = 1, Light = 1, Hot = 2 };
            }
        }
        return n;
    }

    private void SkyPublish() {
        if(skyTo.Count == 0 && skyLights.Count == 0 || !config.RpFire) { its.Overlay.Hide(OverlayLayer.Sky); return; }
        var now = Environment.TickCount64;
        if(!its.Ghosts.GhostHostReady(now, PictureFor.Effect)) return;
        var (bursts, lights) = skySpare[skyTurn = (skyTurn + 1) % skySpare.Length];
        var anchor = skyTo.Count > 0 ? skyTo[0].At : skyLights[0].At;
        int n = 0, m = 0;
        foreach(var one in skyTo) {
            if(n >= SkyMost) break;
            var burst = one;
            burst.At -= anchor;
            // (softer: the flash as it opens most of all)
            burst.Strong *= !config.RpFireSoft ? SkyBright : burst.Kind == 4 ? SkyBright * .35f : SkyBright * .75f;
            bursts[n++] = burst;
        }
        if(config.RpFireLight) foreach(var light in skyLights) {
            if(m >= SkyLightsMost) break;
            lights[m++] = new FireLight(light.At - anchor, light.Reach, light.Tint * (config.RpFireSoft ? SkyLit * .4f : SkyLit));
        }
        its.Overlay.Show(OverlayLayer.Sky, new SkyFrame(bursts, n, lights, m, skyForms, anchor, rpSmokeTime, now, PictureView.SmokeView()));
    }

    // ---- put up, set, lit

    /// <summary>How far up there's a roof over it. Null: open sky.</summary>
    internal static float? FireRoof(Prop p) => RagAround.RpHits(p.PutAt + Vector3.UnitY * .7f, Vector3.UnitY, FireSet.Highest + 6) is { } roof ? roof.At.Y - p.PutAt.Y : null;
    internal const float FireRoom = 9;                      // (metres: less than that over it, and it's not lit)
    internal bool FireFits(RpItem item) {
        if(FireRoof(item.P) is not { } roof || roof >= FireRoom) return true;
        rpSaid = "It needs open sky over it.";
        return false;
    }
    internal const float FireStaysEmpty = 10;              // (seconds)
    private readonly List<(long Id, Vector3 At)> fireGone = new();
    /// <summary>To be lit: a new one, or one that's empty (there's a new one in it then).</summary>
    internal bool FireReady(RpItem item) => item.P is { Rig.Kind: "firework", Placed: true, Busy: false } && (!item.P.Lit || props.Scene?.FireOver(item.P) == true) && !item.Going;
    /// <summary>A pair's that lets you light theirs.</summary>
    private bool LetsIn(RpItem item) => props.Exchanges.LetsIn(item.P.Id);
    internal bool FireMine(RpItem item) => item.From.Length == 0;

    /// <summary>One just put up: as you last set one of those. Beside the others, not on top of them.</summary>
    internal long fireAsks;                                       // (whose window's up: the one just put out, or picked on its menu)
    /// <summary>What paper it may come in.</summary>
    internal static (string Name, string Dyes)[] FirePapers(Prop p) => FireWords(p.Type) is { } w ? w.Sets : [];
    internal void FirePaper(RpItem item, string dyes) { if(!RpAdopt(item)) return; item.Dyes = dyes; (config.RpDyes ??= new())[item.P.Type] = dyes; Save(); }
    private void FirePutUp(RpItem item) {
        fireAsks = item.P.Id;
        var had = config.RpFireSets?.GetValueOrDefault(item.P.Type);
        props.Scene?.SetFire(item.P.Id, new FireSet(had is { Length: >= 4 } ? Math.Clamp(had[0], 0, 31) : 0, had is { Length: >= 4 } ? Math.Clamp(had[1], -1, FireShow.Hues.Length - 1) : -1, had is { Length: >= 4 } ? Math.Clamp(had[2], -1, FireShow.Hues.Length - 1) : -1,
            had is { Length: >= 4 } ? Math.Clamp(had[3], FireSet.Lowest, FireSet.Highest) : FireSet.Usual.High, rpAir.Next(1, 99999), 0,
            had is { Length: >= 7 } ? Math.Clamp(had[4], FireSet.Least, FireSet.Most) : 100, had is { Length: >= 7 } ? Math.Clamp(had[5], FireSet.Least, FireSet.Most) : 100, had is { Length: >= 7 } ? Math.Clamp(had[6], 1, FireSet.MostRounds) : 1));
    }
    private Vector3 FireSpot(Vector3 spot, Quaternion turn) {
        var right = Vector3.Transform(Vector3.UnitX, turn);
        for(var i = 0; i < 9; i++) {
            var at = spot + right * ((i + 1) / 2 * (i % 2 == 0 ? .55f : -.55f));
            if(!props.All.Any(o => o.P is { Placed: true, Rig.Kind: "firework" } && Vector3.Distance(o.P.PutAt with { Y = 0 }, at with { Y = 0 }) < .42f)) return at;
        }
        return spot;
    }
    internal void FireSaid(RpItem item, FireSet to) {
        if(props.Scene?.SetFire(item.P.Id, to) != true || !FireMine(item)) return;
        (config.RpFireSets ??= new())[item.P.Type] = new[] { to.Style, to.A, to.B, to.High, to.Wide, to.Pace, to.Rounds };
        Save();
    }
    internal void FireAgain(RpItem item) { if(FireMine(item) && SelfActor() is { } me) props.Scene?.Renew(me.Address, item.P.Id, rpAir.Next(1, 99999)); }

    /// <summary>By its fuse: with what burns in your hand, or a lighter that's there for it.</summary>
    internal void FireLight(RpItem item, int side) {
        rpSaid = string.Empty;
        if(SelfActor() is not { } me || !FireReady(item) || !FireFits(item)) return;
        if(!FireMine(item) && !LetsIn(item)) { rpSaid = "They light their own."; return; }
        // (from too far off, or where you don't walk up to things by yourself: not with the hand a metre off it)
        if(Root(me.Address, out var from, out _, out var size) && ((item.P.PutAt - from) with { Y = 0 }).Length() > (config.GrabObjects && !its.Standing.StayOff ? 1.7f : .95f) * MathF.Max(size.Y, .05f)) { rpSaid = "Too far away. Step closer."; return; }
        // (a flame that's in your hand already, or a lighter for this)
        if(!its.Doings.RpHeldAs(me.Address, FireFlame, out var flame)) {
            if(side < 0) { rpSaid = "Your hands are full."; return; }
            if(its.Doings.Equip(me.Address, side, "rp_lighter", 0) is not { } lent) return;
            lent.Lent = true;
            flame = lent;
        }
        // (up to it and down to its fuse, and only then lit. Down there with it all the while)
        var with = RpSide(flame.P.Side ?? Hand.Right);
        fireDown = (item.P.Id, flame.P.Id, with, RpClock + 8);
        its.Doings.RpUpTo(item.P.World(new Vector3(item.P.Rig.Coals)), with, () => its.Waits.Models(flame.P.Id, Use.Kindle, item.P.Id, clock.Elapsed.TotalSeconds), FireHandAt(item, me.Address, with));
    }
    private (long Id, long With, int Side, double Till) fireDown;
    /// <summary>Where that wrist is to be, for a flame in the hand to be at its fuse.</summary>
    private Vector3 FireHandAt(RpItem item, nint who, int side) {
        var fuse = item.P.World(new Vector3(item.P.Rig.Coals));
        if(!RpTrack(who) || its.Hands.RpArmOf(who, side) is not { } arm || !Root(who, out _, out _, out var size)) return fuse + Vector3.UnitY * .1f;
        var back = SafeNormal((arm.ShoulderWorld - fuse) with { Y = 0 }, Vector3.UnitZ);
        // (from a little further off than that hand gets by itself: squatted down in front of it, not bent over it)
        var reach = arm.Length * MathF.Max(size.Y, .05f);
        var apart = .05f + .17f * Math.Clamp(((arm.ShoulderWorld.Y - fuse.Y) / reach - .8f) / .9f, 0, 1);
        return fuse + (back * (.23f + apart) + Vector3.UnitY * .02f) * reach;
    }
    // (who lights one with which hand, till they've stood up again)
    internal readonly Dictionary<nint, (int Lights, double At)> fireSquats = ByAddress.Map<(int Lights, double At)>();
    /// <summary>Down at a fuse, or on their way: with no step to take for it, too.</summary>
    internal bool FireSquats(nint who) => fireSquats.ContainsKey(who) || fireDown.Id != 0 && SelfActor()?.Address == who;
    /// <summary>(Down at a fuse) the other arm: lying across that knee, the hand hanging loose off it, or on the knee with the arm out to it where that's further away.</summary>
    internal unsafe CardHold? FireRests(nint who, int side) {
        var now = props.Scene?.FuseHand(who) is { } hand ? RpSide(hand) : fireDown.Id != 0 && SelfActor()?.Address == who ? fireDown.Side : -1;
        if(now >= 0) fireSquats[who] = (now, RpClock);
        else if(fireSquats.Count == 0 || !fireSquats.TryGetValue(who, out var was)) return null;
        else if(RpClock - was.At > 2.5) return null;
        else now = was.Lights;
        if(now == side || props.Held(who, side) != null || !its.Standing.Known(who)) return null;
        var pose = Pose(who, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null || !Root(who, out var rootAt, out var rootTurn, out var rootScale)) return null;
        var body = HandBody(who); var own = SideName[side];
        bool At(string bone, out Vector3 at) { at = default; var i = BoneIndex(body, pose, bone + own); return i >= 0 && Read(pose, i, out at, out _); }
        bool At2(string bone, out Vector3 at) { at = default; var i = BoneIndex(body, pose, bone); return i >= 0 && Read(pose, i, out at, out _); }
        if(!At("j_ude_a_", out var from) || !At("j_ude_b_", out var elbow) || !At("j_te_", out var wrist) || !At("j_naka_a_", out var knuckle) || !At("j_asi_a_", out var hip) || !At("j_asi_b_", out var knee)) return null;
        // (stood, or hardly down: it hangs as it is)
        var leg = SafeNormal(knee - hip, -Vector3.UnitY);
        if(leg.Y < -.955f && (!At2("j_sebo_a", out var low) || !At2("j_kubi", out var high) || SafeNormal(high - low, Vector3.UnitY).Y > .88f)) return null;
        float upper = Vector3.Distance(from, elbow), fore = Vector3.Distance(elbow, wrist), palm = Vector3.Distance(wrist, knuckle), arm = upper + fore, outward = side == 0 ? 1 : -1;
        // over the leg just behind the knee: somewhere along the forearm when that's close, the palm when it's an arm away
        var over = SafeNormal(Vector3.UnitY - leg * leg.Y, Vector3.UnitZ); var on = knee - leg * (.07f * arm) + over * (.18f * arm);
        var line = on - from; var far = line.Length(); var way = SafeNormal(line, -Vector3.UnitY);
        // (right down, with the knee up by the shoulder: the forearm along the leg, or the elbow would stick up in the air)
        var close = SmoothStep(Math.Clamp((.56f - far / arm) / .22f, 0, 1));
        var part = float.Lerp(fore * float.Lerp(.84f, .76f, close), fore + palm * .62f, SmoothStep(Math.Clamp((far / arm - .45f) / .45f, 0, 1)));
        if(far < MathF.Abs(upper - part) + .02f * arm) return null;
        far = MathF.Min(far, (upper + part) * .985f);
        // (the elbow out to its side and a little back)
        var pole = Vector3.Lerp(new Vector3(.78f * outward, .10f, -.62f), new Vector3(.30f * outward, .05f, 0) - leg, close); pole = SafeNormal(pole - way * Vector3.Dot(pole, way), Vector3.UnitX * outward);
        var c = Math.Clamp((upper * upper + far * far - part * part) / (2 * upper * far), -1, 1);
        var bent = from + (way * c + pole * MathF.Sqrt(1 - c * c)) * upper;
        var along = SafeNormal(from + way * far - bent, way);
        // (loose: the hand sinks a little past the knee)
        var loose = Math.Clamp((fore + palm * .3f - part) / (.3f * fore), 0, 1);
        var fingers = SafeNormal(along - Vector3.UnitY * (.42f * loose), along); var under = -over; under = SafeNormal(under - fingers * Vector3.Dot(under, fingers), -Vector3.UnitZ);
        var to = bent + along * fore + (fingers * CardPalm.X + under * CardPalm.Y) * palm;
        Vector3 World(Vector3 v) => Vector3.Transform(v, rootTurn);
        return new(rootAt + World(to * rootScale), World(fingers), World(under), World(SafeNormal(bent - from, pole)), CardShape.Rest, CardTouch.Palm, 0, true);   // (with the knee as it goes, no way behind it)
    }
    /// <summary>(The UI, every frame) down to a fuse, till the hand's at it by itself.</summary>
    internal void FireStoops() {
        if(fireSquats.Count > 0) foreach(var (who, squat) in fireSquats.ToArray()) if(RpClock - squat.At > 2.5) fireSquats.Remove(who);
        if(fireDown.Id == 0) return;
        if(SelfActor() is not { } me || RpClock > fireDown.Till || !props.Find(fireDown.Id, out var item) || !FireReady(item) || !props.Find(fireDown.With, out var flame) || flame.P.Side == null || !its.Doings.RpOnWay && its.Waits.Together == null) { fireDown = default; return; }
        if(!its.Doings.RpOnWay) { its.Standing.Reaches(me.Address, fireDown.Side, FireHandAt(item, me.Address, fireDown.Side)); its.View.Look(Environment.TickCount64); }
    }
    internal static bool FireFlame(Prop p) => p.Rig.Kind == "lighter" || PropDoings.RpBurnsNow(p) || p is { Rig.Kind: "sparkler", Lit: true, Fill: > .06f };

    /// <summary>What's said of one: how it's set, since when it's going - and if that's just now.</summary>
    private string FireSaying(Prop p) => p.Fire.Said() + (props.Scene?.FireAge(p) is >= 0 and < FireNew ? ":n" : string.Empty);
    private void FireHeard(RpItem item, FireSet fire, string tail) {
        if(item.P.Busy || item.P.Rig.Kind is not ("firework" or "sparkler")) return;
        (item.Fire ??= new FireLive()).New = tail == "n";
        // (told of as another one, while the old one's still lit here)
        var again = item.P.Lit && item.From.Length > 0 && fire.Since > 0 && fire.Seed != item.P.Fire.Seed;
        if(item.P.Fire != fire) props.Scene?.SetFire(item.P.Id, fire);
        if(again) props.Scene?.Relit(item.P.Id);
    }

    /// <summary>What a click on it does.</summary>
    private (string Name, Action Does)? FireFirst(RpItem item, int free) {
        if(FireReady(item)) return FireMine(item) || LetsIn(item) ? (item.P.Lit ? "Light it again" : "Light it", () => FireLight(item, free)) : null;
        return null;
    }

    private void FireMenu(RpItem item, nint me) {
        var p = item.P;
        var free = its.Doings.RpHandFor(me, p.Grip.At);
        var over = props.Scene?.FireOver(p) == true;
        if(!FireMine(item)) {
            if(FireReady(item) && LetsIn(item) && ImGui.Selectable(over ? "Light it again" : "Light it")) FireLight(item, free);
            FireLooks();
            return;
        }
        if(over) { if(ImGui.Selectable("Light it again")) FireLight(item, free); if(ImGui.Selectable("Put a new one in")) FireAgain(item); }
        else if(p.Lit) ImGui.TextDisabled("Going off...");
        else {
            if(ImGui.Selectable("Light it")) FireLight(item, free);
            if(ImGui.Selectable("Set it off from here") && FireFits(item)) props.Scene?.SetLit(me, p.Id, true);
        }
        if(ImGui.Selectable("Change it...")) fireAsks = p.Id;
        ImGui.Separator();
        ImGui.BeginDisabled(p.Lit && !over);
        var fire = p.Fire;
        if(p.Rig.Fires == "rocket" && ImGui.BeginMenu("Burst")) {
            foreach(var style in FireShow.Rockets) if(ImGui.MenuItem(FireShow.NameOf(style), string.Empty, fire.Style == (int)style)) FireSaid(item, fire with { Style = (int)style });
            ImGui.EndMenu();
        }
        if(p.Rig.Fires == "cake" && ImGui.BeginMenu("Show")) {
            for(var i = 0; i < FireShow.Shows.Length; i++) if(ImGui.MenuItem(FireShow.Shows[i], string.Empty, fire.Style == i)) FireSaid(item, fire with { Style = i });
            ImGui.EndMenu();
        }
        if(ImGui.BeginMenu("Sparks")) {
            if(ImGui.MenuItem("Any colour", string.Empty, fire.A < 0)) FireSaid(item, fire with { A = -1, B = -1 });
            for(var i = 0; i < FireShow.Hues.Length; i++) if(FireHueLine(i, fire.A == i)) FireSaid(item, fire with { A = i });
            if(fire.A >= 0) {
                ImGui.Separator();
                ImGui.TextDisabled("And then");
                if(ImGui.MenuItem("The same##then", string.Empty, fire.B < 0)) FireSaid(item, fire with { B = -1 });
                ImGui.PushID("then");
                for(var i = 0; i < FireShow.Hues.Length; i++) if(FireHueLine(i, fire.B == i)) FireSaid(item, fire with { B = i });
                ImGui.PopID();
            }
            ImGui.EndMenu();
        }
        var high = fire.High;
        ImGui.SetNextItemWidth(150 * UiScale);
        if(ImGui.SliderInt("Height", ref high, FireSet.Lowest, FireSet.Highest, "%d m") && props.Scene != null) props.Scene.SetFire(p.Id, fire with { High = Math.Clamp(high, FireSet.Lowest, FireSet.Highest) });
        if(ImGui.IsItemDeactivatedAfterEdit()) FireSaid(item, p.Fire);
        ImGui.EndDisabled();
        FireLooks();
    }
    /// <summary>How all of them are for you, whoever's they are.</summary>
    private void FireLooks() {
        if(!ImGui.BeginMenu("On your screen")) return;
        void On(string name, ref bool on) { if(ImGui.MenuItem(name, string.Empty, on)) { on ^= true; Save(); } }
        On("Sparks", ref config.RpFire);
        On("Light on what's around", ref config.RpFireLight);
        On("Softer flashes", ref config.RpFireSoft);
        ImGui.EndMenu();
    }
    internal static bool FireHueLine(int i, bool on) {
        var (name, at) = FireShow.Hues[i];
        ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(Vector3.Lerp(at, Vector3.One, .25f), 1));
        ImGui.TextUnformatted("\u25CF");
        ImGui.PopStyleColor();
        ImGui.SameLine();
        return ImGui.MenuItem(name, string.Empty, on);
    }

    /// <summary>(The prop window) what colour a sparkler's sparks are.</summary>
    internal void RpSparkHues(Prop p) {
        for(var i = 0; i < FireShow.Hues.Length; i++) {
            if(i > 0) ImGui.SameLine();
            var (name, at) = FireShow.Hues[i];
            var on = Math.Max(0, p.Fire.A) == i;
            if(ImGui.ColorButton("##spark" + i, new Vector4(at, 1), ImGuiColorEditFlags.NoTooltip | ImGuiColorEditFlags.NoAlpha) && props.Find(p.Id, out var item)) FireSaid(item, p.Fire with { A = i });
            if(on) ImGui.GetWindowDrawList().AddRect(ImGui.GetItemRectMin() - Vector2.One, ImGui.GetItemRectMax() + Vector2.One, 0xFFFFFFFFu, 3 * UiScale, ImDrawFlags.None, 1.6f * UiScale);
            if(ImGui.IsItemHovered()) PluginTip.Text(name);
        }
    }

    // ---- what they're called, their colours
    internal static readonly string[] RpSparkPoses = { "Out ahead", "Up high", "Down low" }, RpSparkTips = { "In front of you, a little to the side.", "Over your head.", "By your side." };
    internal static readonly string[] RpSparkDyes = { "Wire", "Coating", "Handle", "Burnt" }, RpRocketDyes = { "Paper", "Print", "Tip", "Bottle" }, RpCakeDyes = { "Paper", "Print", "Star", "Top" };
    internal static readonly (string Name, string Dyes)[] RpSparkSets = {
        ("Pink handle", "8f949ba7a39de2467c2b2725"), ("Gold", "8f949ba7a39dd9a4412b2725"), ("Red", "8f949ba7a39dc1272d2b2725"), ("Blue", "8f949ba7a39d2f63b82b2725"), ("Lilac", "8f949ba7a39d9a7fd12b2725"), ("Black", "5c6066746f6a1d1e222b2725"),
    };
    internal static readonly (string Name, string Dyes)[] RpRocketSets = {
        ("Red and gold", "c8202ff4d35e23408e2c4a34"), ("Black and gold", "18181cd9a441d9a4412c4a34"), ("Pink", "f58fb6fffffff4d35e6b3a2a"), ("Blue and white", "23408ef2f2f0c8202f2c4a34"), ("Lilac", "9a7fd1fff1b8f58fb62c4a34"), ("Green", "1f7a4df4d35ec8202f6b3a2a"), ("White and silver", "eef0f3a9b1bba9b1bb1d2430"),
    };
    internal static readonly (string Name, string Dyes)[] RpCakeSets = {
        ("Night blue", "1d2a6bf2f0eae8b23ac22a3a"), ("Black and gold", "17171bd9a441d9a44117171b"), ("Pink", "f07fabffffffffe08af7c3d6"), ("Purple", "4a2a78f2d9ffe8b23a2e1a4e"), ("Red", "b3202cffe6a8ffd23f1d2a6b"), ("White and gold", "f3efe6b88a34d9a441f3efe6"),
    };
    internal static (string[] Poses, string[] Tips, string[] Dyes, (string Name, string Dyes)[] Sets)? FireWords(string type) => type switch {
        "rp_sparkler" => (RpSparkPoses, RpSparkTips, RpSparkDyes, RpSparkSets), "rp_rocket" => (RpNoPoses, RpNoPoses, RpRocketDyes, RpRocketSets), "rp_cake" => (RpNoPoses, RpNoPoses, RpCakeDyes, RpCakeSets),
        _ => null,
    };
    internal static readonly string[] RpNoPoses = { "" };
}
