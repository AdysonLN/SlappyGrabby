using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using SlappyProps;

using static GrabbySlappy.CardTables;

namespace GrabbySlappy;

// Pool, in the game: a table that stands there or lies on another one, whoever joins it, the shots. The table's game (PoolGame) is one line of letters:
// whoever has the newest of it passes it on. A shot is only told as what the white one's hit with; those who play work out all of it for themselves (PoolRun)
// and see the balls go. For anybody else near by the balls lie as they lay, and lie elsewhere once it's over: nothing's worked out, nothing moves.
internal sealed partial class PoolTables(GameParts parts) : Game(parts) {
    // ---- what the props ask (Games.cs)
    internal override bool Has(string kind) => kind == "pool";
    internal override string PutUpSays(string type) => "Shift + drag moves it: onto another table, and it's only its top. Click it to play.";
    internal override bool Stands(PropScene scene, RpItem item, Vector3 spot, float yaw, bool sliding) { PoolStands(scene, item, spot, yaw, sliding); return true; }
    internal override (string[] Poses, string[] Tips, string[] Dyes, (string Name, string Dyes)[] Sets)? Words(string type) => (RpPoolPoses, RpPoolTips, RpPoolDyes, RpPoolSets);
    internal override bool Stirs(RpItem item) => PoolStirs(item);
    internal override bool Played(RpItem item) => PoolPlayed(item);
    internal override bool MineIs(RpItem item) => PoolMineIs(item);
    internal override Part[]? Parts(RpItem item) => PoolParts(item);
    internal override (string Name, Action Does)? First(RpItem item, int free) => poolMine == PoolKey(item) ? null : ("Play", () => PoolAsk(item));
    internal override void Menu(RpItem item, nint me) => PoolMenu(item);
    internal override void MenuOfYours(RpItem item, nint me) {
        var p = item.P;
        Look.PanelHeading("Placement", Dalamud.Interface.FontAwesomeIcon.ArrowsAlt, 234 * UiScale);
        var width = (234 * UiScale - ImGui.GetStyle().ItemSpacing.X) / 2;
        for(var i = 0; i < RpPoolPoses.Length; i++) {
            if(i > 0) ImGui.SameLine();
            if(Look.PanelChoice(i == 0 ? "Full table" : "Tabletop", width, p.Pose == i) && RpAdopt(item)) props.Scene?.SetPose(me, p.Id, i);
        }
        ImGui.SetNextItemWidth(150 * UiScale);
        var big = p.Size * 100;
        if(ImGui.SliderFloat("Size", ref big, PoolSmallest * 100, PoolBiggest * 100, "%.0f%%")) PoolSized(item, big / 100);
        if(ImGui.IsItemDeactivatedAfterEdit()) its.Balls.RpStandsAgain(item);
    }
    internal override bool Holds(nint who, int side) => PoolHoldOf(who, side) != null;
    internal override bool Aim(nint who, int side, PropHands.RpArm arm) {
        if(PoolHoldOf(who, side) is not { } on) return true;
        // (how the cue's held still being worked out: a hand that's down waits for it)
        if(!on.Front && arm.Form is { } form && !its.Grips.Ready(PoolGrips, form, arm.HandLength * arm.WorldScale, 1, 0)) return false;
        PoolAim(who, side, arm, on);
        return true;
    }
    internal override void Owners(HashSet<nint> owners) { foreach(var who in poolActs.Keys) owners.Add(who); }
    /// <summary>The table you're in a game at. Empty: none.</summary>
    internal string Mine => poolMine;
    /// <summary>Whoever's there with a cue.</summary>
    internal ICollection<nint> Players => poolActs.Keys;

    internal const float PoolJoins = 1.9f, PoolStays = 4.5f;      // (metres from its side: near enough to join; further off for a while and you're out)
    internal const double PoolLeaves = 8, PoolGone = 25, PoolSlow = 60, PoolSays = .2, PoolTheirs = 2.4;   // (seconds: ...; somebody who's not here any more; a shot that never comes; how often you're told of; how long somebody's waited for who's not down on it here yet)

    internal sealed class PoolLive {
        public PoolGame Game = null!, Shown = null!;             // (Shown: the balls of that one are what's on the table)
        public PoolGame? Next;                                   // (come in while the balls still run)
        public long Item;
        public PoolRun? Run; public Task<PoolRun>? Work;
        public double Began, Since, TurnAt, Waits;               // (when the white one's hit; when that was heard; ...; waited for whoever hits it till then)
        public readonly int[] At = new int[PoolTable.Balls];
        public readonly Quaternion[] Rolls = new Quaternion[PoolTable.Balls];
        public readonly Vector3[] On = new Vector3[PoolTable.Balls];     // (as drawn: x, y, over the cloth)
        public readonly float[] Drops = new float[PoolTable.Balls];      // (since it fell in, seconds; below 0: it's on the table)
        public int Knock, Seen, PutFor = -1;                     // (PutFor: the shot the white one's been heard put down for)
        public double Bursts = -1, Hush;                         // (the break that's been heard, and no clicks till then)
        public bool Stirs = true;                                // (something on it isn't where it was: its bones again)
        public Part[]? Parts;
        public double SeenAt;
        public readonly Dictionary<string, double> Missing = new();
        public string Told = string.Empty;
    }
    internal readonly Dictionary<string, PoolLive> poolLives = new();
    internal string poolMine = string.Empty;                      // (the table you're in a game at)
    private double poolAway, poolSaidAt;
    private string poolSaid = string.Empty;

    internal string PoolMe => SelfActor() is { } me ? PoolGame.Ident(IdentOf(me.Address)) : string.Empty;

    private RpItem? PoolItem(string key) { foreach(var i in props.All) if(i.P.Rig.Kind == "pool" && !i.Going && PoolKey(i) == key) return i; return null; }
    private PoolLive PoolLiveOf(string key) {
        if(poolLives.TryGetValue(key, out var live)) return live;
        var seed = 2166136261u; foreach(var c in key) seed = (seed ^ c) * 16777619u;
        live = new PoolLive { Game = PoolGame.Fresh(seed) }; live.Shown = live.Game; Array.Fill(live.Rolls, Quaternion.Identity); Array.Fill(live.Drops, -1);
        for(var i = 0; i < PoolTable.Balls; i++) live.Rolls[i] = PoolRest(seed, i);
        return poolLives[key] = live;
    }
    /// <summary>How far it is from the outside of a table to there, along the floor.</summary>
    internal static float PoolOff(Prop p, Vector3 at) { var own = PoolFrameOf(p).Own(at); float x = MathF.Abs(own.X) - (float)(PoolTable.Length / 2 + PoolTable.Side) * p.Size, y = MathF.Abs(own.Y) - (float)(PoolTable.Width / 2 + PoolTable.Side) * p.Size; return new Vector2(MathF.Max(x, 0), MathF.Max(y, 0)).Length() + MathF.Min(0, MathF.Max(x, y)); }

    /// <summary>The table you're playing at: not lit, nothing to click on it - you're aiming over it. (Its menu: a right click on the scoreboard)</summary>
    private bool PoolMineIs(RpItem item) => poolMine.Length > 0 && item.P.Rig.Kind == "pool" && poolMine == PoolKey(item);
    /// <summary>Somebody's at it with a cue: it stays where it is, as big as it is.</summary>
    internal bool PoolPlayed(RpItem item) { if(item.P.Rig.Kind == "race") return Games.Races.RacePlayed(item); if(item.P.Rig.Kind == "board") return Games.Boards.BoardPlayed(item); if(item.P.Rig.Kind == "cards") return Games.Cards.CardPlayed(item); if(item.P.Rig.Kind != "pool") return false; if(PoolMineIs(item)) return true; foreach(var act in poolActs.Values) if(act.Item == item.P.Id) return true; return false; }

    // ---- in and out

    /// <summary>What the button at a table says, and whether it can be pressed.</summary>
    internal static (string Says, bool Can) PoolJoinSays(PoolGame g, bool near, bool mine) => mine ? ("Leave", true) : g.In >= g.Room ? ($"Full {g.In}/{g.Room}", false) : near ? ($"Join {g.In}/{g.Room}", true) : ($"{g.In}/{g.Room}  Come closer", false);

    private void PoolJoin(string key) {
        if(PoolItem(key) is not { } item || SelfActor() is not { } me || !Root(me.Address, out var at, out _, out _) || PoolOff(item.P, at) > PoolJoins) { rpSaid = "Come up to the table."; return; }
        if(props.Held(me.Address, config.RpPoolLeft ? 0 : 1) != null) { rpSaid = $"Your {(config.RpPoolLeft ? "left" : "right")} hand's full: it's for the cue."; return; }
        if(Games.Cards.cardMine.Length > 0) { Games.Cards.CardWarns("You're at a card table. Get up from that first."); return; } if(Games.Boards.boardMine.Length > 0) { Games.Cards.CardWarns("You're at a board. Get up from that first."); return; } if(Games.Races.raceMine.Length > 0) { Games.Cards.CardWarns("You're in a race. Get out of the kart first."); return; }
        if(poolMine.Length > 0 && poolMine != key) PoolLeave();
        var live = PoolLiveOf(key);
        if((live.Next ?? live.Game).Join(PoolMe) is not { } joined) { rpSaid = "They're full."; return; }
        (poolMine, poolAway, rpSaid) = (key, 0, string.Empty); PoolPut(live, joined); PoolFirstLook(PoolFrameOf(item.P));
    }
    private void PoolLeave() {
        if(poolMine.Length == 0) return;
        if(poolLives.TryGetValue(poolMine, out var live) && (live.Next ?? live.Game).Leave(PoolMe) is { } left) { PoolPut(live, left); live.Told = left.Say(); poolSaidAt = 0; }
        if(SelfActor() is { } me) poolActs.Remove(me.Address);
        poolMine = string.Empty; PoolLook(PoolEye.Plan);
    }
    /// <summary>A newer one of a table's game: at once, or once the balls have come to rest.</summary>
    private void PoolPut(PoolLive live, PoolGame g) {
        if(live.Run != null || live.Work != null) {
            // (who's in it changes while they run: that's known at once, and is in what comes after)
            if(g.Shots == live.Game.Shots) { live.Game = g; return; }
            live.Next = g; return;
        }
        var was = live.Game; live.Game = g;
        if(g.Turn != was.Turn || g.Shots != was.Shots || g.Winner != was.Winner) live.TurnAt = RpClock;
        if(g.Shot is { } shot && !(was.Shot is { } old && was.Shots == g.Shots && old == shot)) { PoolBegins(live, g, shot); return; }
        if(g.Shot == null) { live.Shown = g; live.Stirs = true; for(var i = 0; i < PoolTable.Balls; i++) if(!was.Balls[i].On || g.Balls[i].On) live.Drops[i] = -1; }
    }

    // ---- a shot

    private PoolAct? PoolActOf(string who) { foreach(var (actor, act) in poolActs) if(PoolGame.Ident(IdentOf(actor)) == who) return act; return null; }

    /// <summary>One's been hit - yours, or told. Whoever's in the game works it out; for the rest it's enough to know how it ends, once they're told.</summary>
    private void PoolBegins(PoolLive live, PoolGame g, PoolShot shot) {
        live.Shown = g; live.Stirs = true; live.Since = RpClock;
        var act = PoolActOf(g.Who[g.Turn]); live.Waits = 0;
        if(act != null) { var (x, y) = PoolTable.Way(shot.Way); (act.Way, act.Ball, act.Tilt) = (new((float)x, (float)y), new((float)g.Balls[0].X, (float)g.Balls[0].Y), new(shot.Aside / 60f, shot.Up / 60f)); }
        // (someone else's, and they aren't down on it here yet: hit once they are)
        if(act is { Still: <= .1f } && g.Who[g.Turn] != PoolMe) { (act.Down, act.Waits, live.Waits, live.Began) = (true, true, RpClock + PoolTheirs, double.MaxValue); act.Pull = PoolPullOf(shot.Speed) * .5f; }
        else PoolStrikes(live, act, shot);
        if(poolMine.Length == 0 || PoolItem(poolMine) is not { } item || item.P.Id != live.Item) return;
        var balls = (PoolBall[])g.Balls.Clone(); live.Work = Background.Run("a shot worked out", _ => PoolRun.Of(balls, shot));
        Array.Clear(live.At); live.Knock = 0;
    }
    internal static void PoolStrikes(PoolLive live, PoolAct? act, PoolShot shot) {
        var pull = PoolPullOf(shot.Speed); live.Waits = 0; if(act != null) (act.StruckPull, act.StruckFor, act.Waits) = (pull, 0, false);
        PoolStroke(pull, 0, out var hits); live.Began = RpClock + hits;
    }
    internal static float PoolPullOf(int speed) => MathF.Pow(Math.Clamp((speed - PoolShot.Least) / (float)(PoolShot.Most - PoolShot.Least), 0, 1), 1 / 1.7f);
    internal static int PoolSpeedOf(float pull) => PoolShot.Least + (int)((PoolShot.Most - PoolShot.Least) * MathF.Pow(Math.Clamp(pull, 0, 1), 1.7f));

    /// <summary>Yours: the white one from there, that way, so hard, hit there.</summary>
    private void PoolHit(PoolLive live, Vector2 ball, int way, float pull, Vector2 tilt) {
        var shot = new PoolShot(way, PoolSpeedOf(pull), (int)MathF.Round(tilt.X * 60), (int)MathF.Round(tilt.Y * 60)).Fair;
        poolSaidAt = 0; PoolPut(live, live.Game.Played(shot, (int)Math.Round(ball.X / PoolTable.Grid), (int)Math.Round(ball.Y / PoolTable.Grid)));
    }

    // ---- going on

    /// <summary>(The UI, every frame.)</summary>
    internal void PoolStep(float dt) {
        if(props.Count == 0 && poolLives.Count == 0) { if(poolMine.Length > 0 || poolActs.Count > 0) { poolMine = string.Empty; poolActs.Clear(); PoolLook(PoolEye.Plan); } return; }
        var now = RpClock; var me = SelfActor(); var mine = PoolMe; var frame = renderFrame;
        foreach(var item in props.All) if(item.P.Rig.Kind == "pool" && !item.Going && item.P.Placed) { var live = PoolLiveOf(PoolKey(item)); (live.Item, live.Seen, live.SeenAt) = (item.P.Id, frame, now); }
        PoolHears();
        List<string>? gone = null;
        foreach(var (key, live) in poolLives) {
            if(now - live.SeenAt > 20) { (gone ??= new()).Add(key); continue; }
            if(live.Seen == frame) PoolGoes(live, now, dt, key == poolMine);
        }
        if(gone != null) foreach(var key in gone) poolLives.Remove(key);
        if(me == null || poolMine.Length == 0) return;
        if(!poolLives.TryGetValue(poolMine, out var table) || PoolItem(poolMine) is not { } on || !Root(me.Address, out var at, out _, out _)) { if(PoolItem(poolMine) == null) { poolMine = string.Empty; poolActs.Remove(me.Address); PoolLook(PoolEye.Plan); } return; }
        // (someone else joined that very moment: into the next place, if there's one)
        var g = table.Next ?? table.Game;
        if(g.SeatOf(mine) < 0) { if(g.Join(mine) is { } again) PoolPut(table, again); else { rpSaid = "They're full."; poolMine = string.Empty; poolActs.Remove(me.Address); PoolLook(PoolEye.Plan); return; } }
        // (walked off)
        poolAway = PoolOff(on.P, at) > PoolStays ? poolAway + dt : 0;
        if(poolAway > PoolLeaves) { PoolLeave(); return; }
        PoolMissing(table, now);
        PoolYours(me.Address, table, on, mine);
    }

    private void PoolYours(nint me, PoolLive live, RpItem on, string mine) {
        if(!poolActs.TryGetValue(me, out var act)) poolActs[me] = act = new PoolAct { Seed = 1, Hand = config.RpPoolLeft ? 0 : 1 };
        (act.Key, act.Item, act.Seat, act.Frame) = (poolMine, on.P.Id, live.Game.SeatOf(mine), renderFrame); if(act.StruckFor < 0) act.Hand = config.RpPoolLeft ? 0 : 1;
        PoolPlays(me, live, on, act);
    }

    /// <summary>The balls on their way, then lying where they come to rest - and whose shot it is then.</summary>
    private void PoolGoes(PoolLive live, double now, float dt, bool mine) {
        if(live.Work is { IsCompleted: true } done) { live.Work = null; if(done.IsCompletedSuccessfully) live.Run = done.Result; }
        if(live.Waits > 0 && live.Game.Shot is { } waits && PoolActOf(live.Game.Who[live.Game.Turn]) is var whose && (whose is not { Still: <= .1f } || now > live.Waits)) PoolStrikes(live, whose, waits);
        if(live.Waits > 0 && live.Game.Shot == null) { live.Waits = 0; foreach(var act in poolActs.Values) if(act.Item == live.Item) act.Waits = false; }   // (over by now, as they tell it)
        if(live.Run is { } run) {
            var t = (float)Math.Max(now - live.Began, -99); live.Stirs = true;
            // (of all that knocks together at once, one of each sort: the hardest)
            if(live.Knock < run.Knocks.Count && run.Knocks[live.Knock].T <= t) {
                Span<PoolRun.Knock> hard = stackalloc PoolRun.Knock[4]; hard.Clear();
                for(; live.Knock < run.Knocks.Count && run.Knocks[live.Knock].T <= t; live.Knock++) { var k = run.Knocks[live.Knock]; if(k.Hard > hard[(int)k.What].Hard) hard[(int)k.What] = k; }
                foreach(var k in hard) if(k.Hard > 0) PoolHeard(live, k, now);
            }
            if(t >= run.Lasts + .15f) {
                var after = live.Game.After(run); live.Run = null;
                for(var i = 0; i < PoolTable.Balls; i++) if(after.Balls[i].On) live.Drops[i] = -1;
                var next = live.Next is { } n && n.Newer(after) ? n : after; live.Next = null; poolSaidAt = 0; PoolPut(live, next);
            }
        }
        // (nobody who's not playing works anything out: a shot that's never followed by anything is only waited for)
        else if(live.Work == null && live.Game.Shot != null && now - live.Since > 30) live.Game = live.Game.Copy();
        PoolBalls(live, now, dt);
    }

    private void PoolBalls(PoolLive live, double now, float dt) {
        const float r = (float)PoolTable.Ball; var t = (float)Math.Max(now - live.Began, -99); var g = live.Shown; var stirs = false;
        // (in somebody's hand: where they put it, once they're down on it there. Yours at once)
        var put = g.Hand && g.Shot == null && live.Run == null && g.Winner < 0 && PoolActOf(g.Who[g.Turn]) is { } whose && (whose.Down || g.Who[g.Turn] == PoolMe) ? whose.Ball : (Vector2?)null;
        for(var i = 0; i < PoolTable.Balls; i++) {
            Vector3 to; var spin = Vector3.Zero; var on = g.Balls[i].On;
            if(live.Run is { } run && t > 0) {
                on = run.At(i, t, ref live.At[i], out var x, out var y, out spin.X, out spin.Y, out spin.Z); to = new(x, y, r);
                if(!on && live.Drops[i] < 0 && g.Balls[i].On) live.Drops[i] = 0;
            } else if(i == 0 && put is { } there) (to, on) = (new(there, r), true);
            else to = new((float)g.Balls[i].X, (float)g.Balls[i].Y, r);
            if(on) {
                live.Drops[i] = -1;
                // (somewhere else all at once: slid there, for whoever only sees that)
                var gap = Vector3.Distance(live.On[i], to);
                if(live.Run == null && gap > 1e-5f && live.On[i] != default && live.On[i].Z > 0) { to = gap < .0004f ? to : Vector3.Lerp(live.On[i], to, 1 - MathF.Exp(-dt * 7)); spin = new Vector3(-(to.Y - live.On[i].Y), to.X - live.On[i].X, 0) / (r * MathF.Max(dt, .001f)); }
                if(spin.LengthSquared() > 1e-6f) { var w = spin.Length(); live.Rolls[i] = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(spin / w, MathF.Min(w * dt, 2.8f)) * live.Rolls[i]); }
            } else if(live.Drops[i] >= 0) {
                // (down into the pocket, over its middle on the way)
                live.Drops[i] += dt; var hole = Vector2.Zero; var least = 9f; foreach(var (hx, hy, _) in PoolTable.Holes) { var d = Vector2.Distance(new((float)hx, (float)hy), new(live.On[i].X, live.On[i].Y)); if(d < least) (least, hole) = (d, new((float)hx, (float)hy)); }
                var u = live.Drops[i]; var k = 1 - MathF.Exp(-dt * 14); to = new(live.On[i].X + (hole.X - live.On[i].X) * k, live.On[i].Y + (hole.Y - live.On[i].Y) * k, r - 4.9f * u * u);
                if(u > .16f) to = new(0, 0, -9);
            } else to = new(0, 0, -9);
            if(live.On[i] != to) { live.On[i] = to; stirs = true; }
        }
        live.Stirs |= stirs;
    }
    /// <summary>Lying any way round, the same for everyone.</summary>
    internal static Quaternion PoolRest(uint seed, int ball) { var h = (seed ^ (uint)ball * 2654435761u) * 16777619u; float a(int s) => (h >> s & 255) / 255f * MathF.Tau; return Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, a(0)) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, .5f * MathF.Sin(a(8))) * Quaternion.CreateFromAxisAngle(Vector3.UnitY, .5f * MathF.Sin(a(16)))); }

    private void PoolHeard(PoolLive live, in PoolRun.Knock k, double now) {
        if(!props.Find(live.Item, out var item)) return;
        var hard = MathF.Min(1, k.Hard / 4); var at = PoolFrameOf(item.P).World(new Vector2(k.X, k.Y) * item.P.Size, .02f);
        // (the break: all of them at once, one sound for it - not a dozen clicks on top)
        if(k.What == PoolRun.Sort.Balls && !live.Shown.Broken) {
            if(live.Bursts != live.Began && hard > .25f) { live.Bursts = live.Began; live.Hush = now + .28; PlaySound("rp_pool_break", at, .40f + .40f * hard, far: PoolHeardTo, source: (nint)item.P.Owner); return; }
            if(now < live.Hush) return;
        }
        var (name, loud) = PoolSound(k.What, hard, live.Knock);
        if(loud > .07f) PlaySound(name, at, loud, far: PoolHeardTo, source: (nint)item.P.Owner);
    }
    /// <summary>What's heard of it, and how loud. (Clicks: three alike, not the very same one every time.)</summary>
    internal static (string Name, float Loud) PoolSound(PoolRun.Sort what, float hard, int which) => what switch {
        PoolRun.Sort.Cue => ("rp_pool_cue", .45f + .60f * hard), PoolRun.Sort.Balls => ("rp_pool_click_" + (which % 3 + 1), 1.15f * MathF.Sqrt(hard)),
        PoolRun.Sort.Cushion => ("rp_pool_cushion", .28f * MathF.Sqrt(hard)), _ => ("rp_pool_pocket", .42f) };
    internal const float PoolHeardTo = 13;                        // (metres from the camera)
    /// <summary>The white one put down by hand: yours as you click, somebody else's as they go down on it there.</summary>
    private void PoolPutDown(PoolLive live, Vector2 ball) {
        if(live.PutFor == live.Game.Shots || !props.Find(live.Item, out var item)) return;
        live.PutFor = live.Game.Shots; PlaySound("rp_pool_place", PoolFrameOf(item.P).World(ball * item.P.Size, .02f), .55f, far: PoolHeardTo, source: (nint)item.P.Owner);
    }

    /// <summary>Someone in it who's not to be seen any more: after a while, not in it any more. (By whoever sits first of those that are left.)</summary>
    private void PoolMissing(PoolLive live, double now) {
        var g = live.Game; if(live.Run != null || live.Work != null || g.Shot != null) return;
        foreach(var who in g.Who) {
            if(who.Length == 0 || who == PoolMe) continue;
            var there = false; foreach(var remote in pairs.All) there |= remote.Owner != 0 && remote.Games.Pool?.Key == poolMine && PoolGame.Ident(remote.Ident) == who;
            if(there) { live.Missing.Remove(who); continue; }
            if(!live.Missing.TryGetValue(who, out var since)) { live.Missing[who] = now; continue; }
            if(now - since > PoolGone && g.Leave(who) is { } left) { live.Missing.Remove(who); PoolPut(live, left); return; }
        }
    }

    // ---- told and heard

    internal sealed record PoolSaid(string Key, int Seat, int Hand, bool Down, Vector2 Way, Vector2 Ball, float Pull, Vector2 Tilt);

    /// <summary>,"plt": the games you know of at tables you're at, or that are yours; "pa": what you're at with your cue. A few times a second at most, and only what's new.</summary>
    internal string PoolSay() {
        var now = RpClock;
        if(poolLives.Count == 0 || now - poolSaidAt is >= 0 and < PoolSays) return poolLives.Count == 0 ? poolSaid = string.Empty : poolSaid;
        poolSaidAt = now;
        var text = new StringBuilder(260); var any = false;
        foreach(var (key, live) in poolLives) {
            if(key[0] == '#' || live.Seen == 0 || key != poolMine && !(props.Find(live.Item, out var item) && item.From.Length == 0) && live.Told.Length == 0) continue;
            var g = live.Game; if(g.In == 0 && g.Shots == 0 && g.Seq == 0) continue;
            text.Append(any ? "," : ",\"plt\":[").Append("[\"").Append(key).Append("\",\"").Append(g.Say()).Append("\"]"); any = true;
        }
        if(any) text.Append(']');
        if(poolMine.Length > 0 && SelfActor() is { } me && poolActs.TryGetValue(me.Address, out var act))
            text.Append(FormattableString.Invariant($",\"pa\":[\"{poolMine}\",{act.Seat},{act.Hand},{(act.Down ? 1 : 0)},{MathF.Round(MathF.Atan2(act.Way.Y, act.Way.X), 3):0.###},{act.Ball.X:0.###},{act.Ball.Y:0.###},{act.Pull:0.##},{act.Tilt.X:0.##},{act.Tilt.Y:0.##}]"));
        return poolSaid = text.ToString();
    }
    internal static void PoolHeardFrom(RemotePlayer remote, JsonElement d) {
        remote.Games.PoolGames = null; remote.Games.Pool = null;
        if(d.TryGetProperty("plt", out var list) && list.ValueKind == JsonValueKind.Array) foreach(var one in list.EnumerateArray()) {
            if((remote.Games.PoolGames?.Count ?? 0) >= 4) break;
            if(one.ValueKind != JsonValueKind.Array || one.GetArrayLength() < 2 || one[0].ValueKind != JsonValueKind.String || one[1].ValueKind != JsonValueKind.String || one[0].GetString() is not { Length: > 0 and < 24 } key || one[1].GetString() is not { } line) continue;
            if(remote.Games.PoolLines.TryGetValue(key, out var had) && had.Line == line) { (remote.Games.PoolGames ??= new()).Add((key, had.Game)); continue; }
            if(PoolGame.Hear(line) is not { } game) continue;
            if(remote.Games.PoolLines.Count > 8) remote.Games.PoolLines.Clear();
            remote.Games.PoolLines[key] = (line, game); (remote.Games.PoolGames ??= new()).Add((key, game));
        }
        if(!d.TryGetProperty("pa", out var at) || at.ValueKind != JsonValueKind.Array || at.GetArrayLength() < 10 || at[0].ValueKind != JsonValueKind.String || at[0].GetString() is not { Length: > 0 and < 24 } table) return;
        Span<float> v = stackalloc float[9]; for(var i = 0; i < 9; i++) if(!at[i + 1].NumSingle(out v[i]) || !float.IsFinite(v[i])) return;
        var (sin, cos) = MathF.SinCos(v[3]); const float x = (float)PoolTable.Length / 2, y = (float)PoolTable.Width / 2;
        remote.Games.Pool = new(table, Math.Clamp((int)v[0], 0, 3), v[1] == 0 ? 0 : 1, v[2] != 0, new(cos, sin), new(Math.Clamp(v[4], -x, x), Math.Clamp(v[5], -y, y)), Math.Clamp(v[6], 0, 1), Vector2.Clamp(new(v[7], v[8]), new(-.5f), new(.5f)));
    }
    /// <summary>What pairs say of the tables here, and of themselves at them.</summary>
    private void PoolHears() {
        foreach(var remote in pairs.All) {
            if(remote.Games.PoolGames is { } games) foreach(var (key, g) in games) if(poolLives.TryGetValue(key, out var live) && live.Seen == renderFrame && (live.Next == null || g.Newer(live.Next)) && g.Newer(live.Game)) PoolPut(live, g);
            if(remote.Owner == 0) continue;
            if(remote.Games.Pool is not { } said || PoolItem(said.Key) is not { } item || !ObjectAlive(remote.Owner)) { poolActs.Remove(remote.Owner); continue; }
            if(!poolActs.TryGetValue(remote.Owner, out var act)) poolActs[remote.Owner] = act = new PoolAct { Seed = remote.Uid.Length > 0 ? remote.Uid[0] : 3, WayShown = said.Way, BallShown = said.Ball };
            (act.Key, act.Item, act.Seat, act.Hand, act.Frame) = (said.Key, item.P.Id, said.Seat, said.Hand, renderFrame);
            if(act.Waits) continue;
            if(said.Down && !act.Down && said.Key == poolMine && poolLives.TryGetValue(said.Key, out var table) && table.Game is { Hand: true, Shot: null, Winner: < 0 } g_ && g_.Turn == said.Seat) PoolPutDown(table, said.Ball);
            act.Down = said.Down;
            if(act.StruckFor < 0) (act.Way, act.Ball, act.Pull, act.Tilt) = (said.Way, said.Ball, said.Pull, said.Tilt);
        }
        List<nint>? gone = null; var me = SelfActor()?.Address ?? 0;
        foreach(var (who, act) in poolActs) if(who != me && renderFrame - act.Frame > 2 || !ObjectAlive(who)) (gone ??= new()).Add(who);
        if(gone != null) foreach(var who in gone) poolActs.Remove(who);
    }

    // ---- its bones

    /// <summary>Whether anything of it is on the move: it's not left alone then.</summary>
    private bool PoolStirs(RpItem item) { if(poolLives.TryGetValue(PoolKey(item), out var live) && live.Stirs) return true; foreach(var act in poolActs.Values) if(act.Item == item.P.Id) return true; return false; }

    internal const int PoolBones = 32;                            // (its top, what that stands on, the triangle, the balls, the cues; crates to stand on, two stacks of four)
    internal static Vector3 PoolCrateRest(int i) => new(-.70f + .70f * (i % 4) - .35f * (i / 4), 0, 1.30f + .26f * (i / 4));   // (as they're made: their undersides)
    internal static readonly Part PoolHidden = Part.Identity with { Scale = new(.0001f) };
    private Part[] PoolParts(RpItem item) {
        var p = item.P; var live = PoolLiveOf(PoolKey(item)); var parts = item.DrinkParts; var made = parts?.Length == PoolBones;
        if(!made) item.DrinkParts = parts = new Part[PoolBones];
        var acts = false; foreach(var act in poolActs.Values) acts |= act.Item == p.Id;
        if(made && !live.Stirs && !acts && live.Parts == parts) return parts!;
        live.Parts = parts; live.Stirs = acts;
        float bed = (float)(p.Pose == 1 ? PoolTable.Thick : PoolTable.Bed), low = bed - (float)PoolTable.Bed;
        var g = live.Shown; var rig = p.Rig;
        parts![0] = Part.Identity; parts[1] = Part.Move(new(0, 0, low)); parts[2] = p.Pose == 1 ? PoolHidden : Part.Identity;
        parts[3] = !g.Broken && g.In == 0 ? Part.Move(new(0, 0, low)) : PoolHidden;
        for(var i = 0; i < PoolTable.Balls; i++) {
            var on = live.On[i]; if(on.Z < -1) { parts[4 + i] = PoolHidden; continue; }
            var rest = new Vector3(rig.Rest[0] + rig.Rest[1] * i, 0, rig.Rest[2]); parts[4 + i] = Part.Map(rest, on with { Z = on.Z + bed }, live.Rolls[i], Vector3.One);
        }
        var length = PoolCueSize(p.Size) / p.Size;
        for(var c = 0; c < 4; c++) {
            var rest = new Vector3(rig.Cue[0], rig.Cue[1] + rig.Cue[2] * c, rig.Cue[3]); PoolAct? its = null; nint who = 0;
            foreach(var (actor, act) in poolActs) if(act.Item == p.Id && act.Seat == c && act.Shown) (its, who) = (act, actor);
            if(its != null) {
                var back = Quaternion.Inverse(p.Grip.Turn); var tip = Vector3.Transform(its.Tip - p.Grip.At, back) / p.Size; var way = Vector3.Transform(its.Points, back);
                parts[20 + c] = Part.Map(rest, tip, FromTo(Vector3.UnitX, way), new(length));
            // (nobody at it: two of them across the wood)
            } else if(c < 2 && g.In == 0) { var way = Vector3.Normalize(new Vector3(c == 0 ? .10f : -.13f, c == 0 ? 1 : -1, 0)); parts[20 + c] = Part.Map(rest, new Vector3(c == 0 ? -.70f : -.80f, (c == 0 ? 1 : -1) * .70f, bed + (float)PoolTable.Rail + .015f + .012f * c), FromTo(Vector3.UnitX, way), new(length)); }
            else parts[20 + c] = PoolHidden;
        }
        var stack = 0; for(var i = 24; i < PoolBones; i++) parts[i] = PoolHidden;
        foreach(var (actor, act) in poolActs) {
            if(act.Item != p.Id || act.Crates <= 0 || act.CratesN <= 0 || stack > 1 || !Root(actor, out var rootAt, out _, out var rootScale)) continue;
            var tall = MathF.Max(rootScale.Y, .05f) * (its.Standing.BodyOf(actor) is { } body ? body.Base.Unit : 1); var wide = PoolCrateWide(tall) / p.Size; var high = act.Rise < PoolCrateHigh * .9f ? PoolCrateLow : PoolCrateHigh; var shown = SmoothStep(act.Crates);
            var table = PoolFrameOf(p); var back = Quaternion.Inverse(p.Grip.Turn);
            for(var i = 0; i < Math.Min(act.CratesN, PoolCratesMost); i++) {
                var at = table.World(act.CratesAt, 0) with { Y = rootAt.Y + i * high * shown }; var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, (act.CratesAcross ? MathF.PI / 2 : 0) + (i % 2 == 0 ? .035f : -.05f) * (i + 1) * .7f);
                parts[24 + stack * 4 + i] = Part.Map(PoolCrateRest(stack * 4 + i), Vector3.Transform(at - p.Grip.At, back) / p.Size, turn, new Vector3(wide, wide, high / PoolCrateHigh / p.Size) * MathF.Max(shown, .001f));
            }
            stack++;
        }
        return parts;
    }

    // ---- put up

    internal static readonly string[] RpPoolPoses = { "The whole table", "Only the top" };
    internal static readonly string[] RpPoolTips = { "On its own legs.", "To lay on a table that's there already." };
    internal static readonly string[] RpPoolDyes = { "Cloth", "Wood", "Underneath", "Metal" };
    internal static readonly (string Name, string Dyes)[] RpPoolSets = {
        ("Green", "1d65464a26161b1a1cc9a562"), ("Blue", "1f4f8f2b1d1818181bb9bec6"), ("Wine", "7a1f2e3a22161b1a1cc9a562"), ("Pink", "e985adf1ece8f7b7cdd9a441"), ("Lilac", "7f5fc02a2140171420c3b1ea"), ("Black", "1d1e2217171a101012c9a562"), ("Sand", "b79a66f1e6d2b98a56b9bec6"),
    };
    /// <summary>What's to stand on what's under the mouse: on the floor it's a whole table, on something higher only its top.</summary>
    private void PoolStands(PropScene scene, RpItem item, Vector3 spot, float yaw, bool own) {
        if(own && SelfActor() is { } me && Root(me.Address, out var at, out _, out _)) {
            var high = spot.Y - at.Y; var pose = high > .25f ? 1 : high < .12f ? 0 : item.P.Pose;
            if(pose != item.P.Pose && poolMine.Length == 0) scene.SetPose(item.P.Owner, item.P.Id, pose);
        }
        scene.Put(item.P.Id, spot, yaw);
    }
    /// <summary>(Its menu) How it's played, while nobody's at it yet; how you play.</summary>
    private void PoolMenu(RpItem item) {
        var live = PoolLiveOf(PoolKey(item)); var g = live.Next ?? live.Game;
        void Set(bool doubles, bool free) { if(g.Set(doubles, free) is { } set) { PoolPut(live, set); live.Told = set.Say(); poolSaidAt = 0; } }
        if(g.In <= 1 && g.Shot == null) {
            Look.PanelHeading("Rules", Dalamud.Interface.FontAwesomeIcon.Gamepad, 234 * UiScale);
            var doubles = g.Doubles;
            var free = g.Free;
            if(UiToggle("Doubles (2 vs 2)", ref doubles)) Set(doubles, g.Free);
            if(UiToggle("Free play", ref free)) Set(g.Doubles, free);
        }
        Look.PanelHeading("Player", Dalamud.Interface.FontAwesomeIcon.User, 234 * UiScale);
        if(UiToggle("Walk to shot", ref config.RpPoolWalks)) Save();
        if(UiToggle("Hide players inside table", ref config.RpPoolHides)) Save();
        if(UiToggle("Left-handed", ref config.RpPoolLeft)) Save();
    }
    internal const float PoolSmallest = .70f, PoolBiggest = 1.35f;
    private void PoolSized(RpItem item, float to) { if(!RpAdopt(item)) return; item.P.Size = Math.Clamp(to, PoolSmallest, PoolBiggest); props.Scene?.Put(item.P.Id, item.P.PutAt, item.P.PutYaw); PoolLiveOf(PoolKey(item)).Stirs = true; }
}
