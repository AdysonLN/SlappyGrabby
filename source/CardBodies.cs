using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using CharacterStruct = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using SlappyProps;
using static GrabbySlappy.BoardTables;
using static GrabbySlappy.PoolTables;

namespace GrabbySlappy;

// Everyone at a card table, as they're drawn: sat on their stool (the game's own way of sitting, moved to it), looking at their cards, knocking, pushing chips
// out, throwing their cards away; the dealer dealing. All of it follows from the game as it's told, the same for you and for a pair. Only with a free hand: one
// with a drink, a smoke, something to eat in it stays at that, and the other does it.
/// <summary>Whoever sits at a card table: how they sit and look, where their hands go.</summary>
internal sealed class CardBodies(GameParts parts, GameHub games) : Game(parts, games) {
    /// <summary>(The bone update) whoever's sat at one, with nothing of the props' in hand: how they're drawn is what their seat goes by.</summary>
    internal void CardPosedToo(List<nint> posed) { foreach(var (who, s) in cardSits) if(s.Shown && s.W > .5f && s.Seat >= 0 && !posed.Contains(who) && ObjectAlive(who)) posed.Add(who); }
    internal enum CardMove : byte { Rest, Riffle, Drum, Peek, Knock, Push, AllIn, Flick, Show, Rake, Tap, Wave, Split, Sweep, One }
    internal enum CardShape : byte { Rest, Flat, Fist, Point, Two, Pinch, Cup, Drum, Piece, Man }
    internal enum CardTouch : byte { Palm, Tip, Knuckle }
    internal readonly record struct CardHold(Vector3 At, Vector3 Fingers, Vector3 Palm, Vector3 Elbow, CardShape Shape, CardTouch Touch, float Bend, bool Quick);
    internal sealed class CardSitter {
        public BoardTables.BoardLive? Board; public float High = BoardScene.TableHigh;   // (at a chess board: BoardTablesBody.cs)
        public string Key = string.Empty; public long Item; public int Seat = -9, Frame, DidNo = -1, Round = -1, TurnNo = -1; public CardStage Stage; public bool Wants, Shown; public float W, Lean, Peeks, Yaw, Turns;
        public CardTable.Fit Fit = new(CardTable.How.Stool, .47f, 0, 1, .255f, 1); public CardTable.Body Body = CardTable.Body.Usual; public double MeasuredAt = -9;
        public CardMove Move, Idle; public double MoveAt = -99, IdleTill, PeekAt = -1, ThenAt = -1, LookTill; public CardMove Then; public int Lead = 1; public Vector2 Aim; public Vector3 LooksAt; public Vector2? Looks;
        public readonly bool[] Free = { true, true }; public readonly int[] HeldAt = { -9, -9 }; public readonly CardHold?[] Held = new CardHold?[2]; public readonly List<(double At, Vector2 To)> Throws = new(); public Vector3 Eye; public uint Seed = 1; public float Smile, Frown, Knocks; public ushort Anim; public double ShowsTill;
        public SkinCloud? Skin; public int[] Under = Array.Empty<int>(); public float JointY = float.NaN, Flesh, Wide, FleshTo, WideTo; public double FleshAt = -9; public SkinCloud? FleshLogged;   // (what they sit on, as it's drawn: CardFlesh)
        public float Size = 1;   // (how big the table is they're at: their measures here are its own metres)
        /// <summary>At a table that big. True: it's another size than before.</summary>
        internal bool Sized(float size) { if(Size == size) return false; var k = Size / size; (Flesh, Wide, FleshTo, WideTo, Size, MeasuredAt) = (Flesh * k, Wide * k, FleshTo * k, WideTo * k, size, -9); return true; }
        public int Fore;   // (the hand that lies a little ahead of the other: 0, 1 or neither. Theirs once and for all - by Seed, which goes on with each thing that's left to chance, it was told a new place each time)
        internal uint Next() { Seed ^= Seed << 13; Seed ^= Seed >> 17; Seed ^= Seed << 5; if(Seed == 0) Seed = 7; return Seed; } internal float Chance() => (Next() & 0xFFFF) / 65536f;
    }
    internal Dictionary<nint, CardSitter> cardSits { get; } = ByAddress.Map<CardSitter>(); internal Vector2 cardLooks { get; private set; } internal bool cardPeeks { get; private set; }
    internal static float CardLasts(CardMove m) => m switch { CardMove.Peek => 2.5f, CardMove.Knock => .85f, CardMove.Push => 1.05f, CardMove.AllIn => 1.35f, CardMove.Flick => .65f, CardMove.Show => 1.0f, CardMove.Rake => 1.7f, CardMove.Tap => .85f, CardMove.Wave => 1.0f, CardMove.Split => .9f, CardMove.One => 1.15f, CardMove.Sweep => 3.2f, _ => 1e9f };

    /// <summary>Somebody's own measures, off their skeleton at rest: metres as they're drawn.</summary>
    internal unsafe CardTable.Body CardBodyOf(nint who) {
        var usual = CardTable.Body.Usual; var pose = Pose(who, out _); if(pose == null || pose->Skeleton == null || !Root(who, out _, out _, out var scale)) return usual; var body = HandBody(who); var k = MathF.Max(scale.Y, .05f); var parents = pose->Skeleton->ParentIndices; var rest = pose->Skeleton->ReferencePose;
        bool At(string name, out Vector3 at) {
            at = default; var i = BoneIndex(body, pose, name); if(i < 0 || i >= rest.Length) return false;
            for(var guard = 0; i >= 0 && guard < 40; i = parents[i], guard++) { var r = rest[i]; at = ToVector(r.Translation) + Vector3.Transform(at, Quaternion.Normalize(new Quaternion(r.Rotation.X, r.Rotation.Y, r.Rotation.Z, r.Rotation.W))); } return float.IsFinite(at.LengthSquared());
        }
        if(!At("j_asi_a_l", out var hip) || !At("j_asi_b_l", out var knee) || !At("j_asi_d_l", out var ankle) || !At("j_ude_a_l", out var shoulder) || !At("j_ude_a_r", out var other) || !At("j_ude_b_l", out var elbow) || !At("j_te_l", out var wrist) || !At("j_kao", out var head)) return usual;
        var made = new CardTable.Body(hip.Y * k, (shoulder.Y - Vector3.Distance(shoulder, elbow) - hip.Y) * k, (head.Y + .075f * hip.Y - hip.Y) * k, Vector3.Distance(hip, knee) * k, (Vector3.Distance(knee, ankle) + ankle.Y) * k, Vector3.Distance(shoulder, other) * k * 1.22f, (Vector3.Distance(shoulder, elbow) + Vector3.Distance(elbow, wrist)) * k);
        return made.Hips > .05f && made.Thigh > .02f && made.Arm > .02f && made.Eyes > 0 ? made : usual;
    }

    // ---- who sits where, what they do

    /// <summary>(The UI, every frame)</summary>
    internal void CardSitters(nint me, float dt, double now) {
        // (off somewhere in first person: that way; else at whatever they look at)
        cardLooks = Games.Cards.Camera.cardEye && Games.Cards.cardSat ? Games.Cards.Camera.CardEyeLooks() : default; cardPeeks = Games.Cards.Moves.cardPeekHover;
        if(Games.Cards.cardMine.Length > 0) Sits(me, Games.Cards.cardMine, Games.Cards.cardSat, Games.Cards.cardIsDealer, Games.Cards.Camera.cardEye && Games.Cards.cardSat ? cardLooks : null, Games.Cards.CardMe);
        foreach(var r in pairs.All) if(r.Owner != 0 && r.Games.Cards is { } said) Sits(r.Owner, said.Key, said.Sat, said.Deals, said.Yaw != 0 || said.Pitch != 0 ? new Vector2(said.Yaw, said.Pitch) : null, CardLetters.Ident(r.Ident), said.Peeks);
        Games.Boards.Bodies.BoardSits(me, dt, now);
        List<nint>? gone = null; HashSet<nint>? seated = null;
        foreach(var (who, s) in cardSits) {
            if(!ObjectAlive(who)) { (gone ??= new()).Add(who); continue; } if(s.Frame != renderFrame) s.Wants = false;
            s.W = Math.Clamp(s.W + (s.Wants ? 1 : -1.4f) * dt / .85f, 0, 1); CardAnim(who, s); if(s.W <= 0 && !s.Wants) (gone ??= new()).Add(who); else if(s.W > .02f && s.Fit.How != CardTable.How.Own) (seated ??= new()).Add(who);
        }
        if(gone != null) foreach(var who in gone) cardSits.Remove(who); TableSeats.Are(seated);

        void Sits(nint who, string key, bool sat, bool deals, Vector2? looks, string ident, bool peeks = false) {
            if(who == 0 || !ObjectAlive(who) || !Games.Cards.cardLives.TryGetValue(key, out var live) || live.Seen != renderFrame || live.Game is not { Closed: false } g || !props.Find(live.Item, out var item)) return;
            var seat = deals ? -1 : g.SeatOf(ident); if(deals ? (!g.Hosted && !g.AutomaticWheel) || g.Host != ident : seat < 0) return; if(!Root(who, out var at, out _, out _)) return;
            if(!cardSits.TryGetValue(who, out var s)) { if(!sat) return; cardSits[who] = s = new CardSitter { Seed = (uint)who.GetHashCode() | 1, Stage = g.Stage }; foreach(var c in ident) s.Seed = (s.Seed ^ c) * 16777619; s.Fore = (int)(s.Seed % 3); }
            if(s.Board != null) (s.Board, s.Key, s.MeasuredAt) = (null, string.Empty, -9); if(s.Key != key || s.Seat != seat) (s.Key, s.Seat, s.DidNo, s.Round) = (key, seat, -1, -1); (s.Item, s.Frame, s.Looks) = (live.Item, renderFrame, looks);
            s.Sized(item.P.Size); CardFlesh(who, s, CardTables.CardFrameOf(item.P), CardTable.At(g.Kind, g.Hosted, seat), dt, now); var again = now - s.MeasuredAt > 3; if(again) { s.MeasuredAt = now; s.Body = CardBodyOf(who).Times(1 / s.Size); }
            if(again || MathF.Abs(s.Body.Flesh - s.Flesh) + MathF.Abs(s.Body.Wide - s.Wide) > .0004f) { s.Body = s.Body with { Flesh = s.Flesh, Wide = s.Wide }; var fit = CardTable.FitOf(s.Body, g.Kind, deals && g.Banked, 0, s.Size); if(fit != s.Fit) { s.Fit = fit; live.Scene.Anew(); } }
            // (over there really, not only told so; and not at something else with all of them)
            var spot = CardTables.CardFrameOf(item.P).Floor(CardTable.At(g.Kind, g.Hosted, seat).Seat); s.Wants = sat && s.Fit.Sits && Vector2.Distance(new(spot.X, spot.Z), new(at.X, at.Z)) < 2.6f && !PassedOut.Is(who) && !its.Scene.InCarryPose(who) && !Mounted(who) && !its.Leashes.LeashedBy(who) && !its.Fight.Down;
            for(var side = 0; side < 2; side++) s.Free[side] = props.Held(who, side) == null && its.Hands.RpHelped(who, side, true) == null; CardPlays(who, s, live, g, item, peeks || who == me && cardPeeks, dt, now);
        }
    }
    private readonly Dictionary<nint, (float Flesh, float Wide, float Hips)> cardFlesh = ByAddress.Map<(float Flesh, float Wide, float Hips)>();
    /// <summary>How far down what they sit on really goes, and how far out: their own skin (or what's worn on it) over the seat, as it was drawn - Customize+, a
    /// bigger body, all of it. The seat's as low as that needs, they stay as high as they were.</summary>
    internal unsafe void CardFlesh(nint who, CardSitter s, in CardFrame table, in CardTable.Place place, float dt, double now) {
        if(s.FleshTo <= 0 && cardFlesh.TryGetValue(who, out var had) && MathF.Abs(had.Hips - s.Body.Hips * s.Size) < .02f) (s.Flesh, s.Wide, s.FleshTo, s.WideTo) = (had.Flesh / s.Size, had.Wide / s.Size, had.Flesh / s.Size, had.Wide / s.Size);   // (sat here before)
        if(s.FleshTo > 0) { if(s.Flesh <= 0) s.Flesh = s.Body.Usually; var ease = 1 - MathF.Exp(-dt * 5); s.Flesh += (s.FleshTo - s.Flesh) * ease; s.Wide += (s.WideTo - s.Wide) * ease; }
        if(s.W < 1 || !s.Shown || s.Fit.How != CardTable.How.Stool || !float.IsFinite(s.JointY) || now - s.FleshAt < (s.FleshTo > 0 ? 1.2 : .3)) return; s.FleshAt = now;
        RequestSkin(who); if(SkinLibrary.Skin(who) is not { Done: true } cloud || !bodies.TryGetValue(who, out var body) || body.Drawn is not { } drawn || !Root(who, out var rootAt, out var rootTurn, out var rootScale)) return; var pose = Pose(who, out _); if(pose == null) return; var scale = MathF.Max(rootScale.Y, .05f); var own = scale / table.Size;   // (own: from their model's metres to the table's)
        if(s.Skin != cloud) {
            // (what goes with the thighs and the cheeks; of the hips only bare skin: a coat's tails hang off those too)
            s.Skin = cloud; var under = new List<int>(); for(var i = 0; i < cloud.Vertices.Count; i++) { var v = cloud.Vertices[i]; if(v.Bones.Length == 0) continue; var main = 0; for(var k = 1; k < v.Weights.Length; k++) if(v.Weights[k] > v.Weights[main]) main = k; var bone = cloud.BoneNames[v.Bones[main]]; if(bone.StartsWith("j_asi_a", StringComparison.Ordinal) || bone.Contains("shiri", StringComparison.Ordinal) || bone == "j_kosi" && v.OwnSkin) under.Add(i); }
            var each = Math.Max(1, under.Count / 900); s.Under = under.Where((_, i) => i % each == 0).ToArray();
        }
        if(s.Under.Length < 24) return; var moved = new Dictionary<int, Matrix4x4?>(); Matrix4x4? Of(int slot) {
            if(moved.TryGetValue(slot, out var known)) return known; var i = BoneIndex(body, pose, cloud.BoneNames[slot]); Matrix4x4? m = null;
            if(i >= 0 && i < drawn.Length && cloud.Rest.TryGetValue(cloud.BoneNames[slot], out var r) && Matrix4x4.Invert(ToMatrix(r.At, r.Turn, r.Scale), out var undo)) { var b = drawn[i]; m = undo * ToMatrix(ToVector(b.Translation), new Quaternion(b.Rotation.X, b.Rotation.Y, b.Rotation.Z, b.Rotation.W), ToVector(b.Scale)); }
            return moved[slot] = m;
        }
        var toModel = Quaternion.Inverse(rootTurn); Vector3 Model(Vector3 world) => Vector3.Transform(world - rootAt, toModel) / scale; var middle = Model(table.Floor(place.Edge + place.Away * s.Fit.Out)); var right = Vector3.Transform(table.Way(place.Right), toModel); var round = (CardTable.SeatWide * MathF.Max(1, s.Fit.Broad)) / own; var low = new List<float>(); var out_ = new List<float>();
        foreach(var i in s.Under) {
            var v = cloud.Vertices[i]; var at = Vector3.Zero; var all = 0f; for(var k = 0; k < v.Bones.Length; k++) if(v.Weights[k] > 0 && Of(v.Bones[k]) is { } m) { at += Vector3.Transform(v.Rest, m) * v.Weights[k]; all += v.Weights[k]; } if(all < .5f) continue; at /= all; var off = (at - middle) with { Y = 0 }; if(!float.IsFinite(at.X + at.Y + at.Z) || at.Y > s.JointY) continue;
            if(off.Length() < round) low.Add(at.Y); var side = Vector3.Dot(off, right); if((off - right * side).Length() < .7f * round) out_.Add(MathF.Abs(side));
        }
        if(low.Count < 12 || out_.Count < 12) return; low.Sort(); out_.Sort(); var hips = s.Body.Hips;
        // (pressed a little into it)
        var flesh = Math.Clamp((s.JointY - low[low.Count * 3 / 100]) * own - .006f * hips, .055f * hips, .30f * hips); var wide = Math.Clamp(out_[out_.Count * 95 / 100] * own * .94f, 0, .36f * hips);
        if(MathF.Abs(flesh - s.FleshTo) > .005f * hips) s.FleshTo = flesh; if(MathF.Abs(wide - s.WideTo) > .012f * hips) s.WideTo = wide; if(cardFlesh.Count > 40) cardFlesh.Clear(); cardFlesh[who] = (s.FleshTo * s.Size, s.WideTo * s.Size, hips * s.Size);
        if(LoggingOn && s.FleshLogged != cloud) { s.FleshLogged = cloud; Log.Warning($"[cards] sits on {flesh * 100:0.0} cm under the hips (usually {s.Body.Usually * 100:0.0}), {wide * 100:0.0} cm to a side; the seat {s.Fit.Seat * 100:0} cm up"); }
    }
    private void CardDoes(CardSitter s, CardMove m, double now, float wait = 0) {
        if(wait > 0) { (s.Then, s.ThenAt) = (m, now + wait); return; } (s.Move, s.MoveAt, s.Knocks) = (m, now, 0); if(s.Peeks > .2f && m != CardMove.Peek) s.PeekAt = -1;
    }
    private void CardPlays(nint who, CardSitter s, CardTables.CardLive live, CardGame g, RpItem item, bool peeks, float dt, double now) {
        // (the right one, if that's free)
        s.Lead = s.Free[1] || !s.Free[0] ? 1 : 0; var seat = s.Seat; var place = CardTable.At(g.Kind, g.Hosted, seat);
        if(seat >= 0) {
            var q = g.Seats[seat]; if(q.DidNo != s.DidNo) {
                if(s.DidNo >= 0) switch(q.Did) {
                    case CardAct.Fold: CardDoes(s, CardMove.Flick, now); break; case CardAct.Check: CardDoes(s, CardMove.Knock, now); break; case CardAct.Hit: CardDoes(s, CardMove.Tap, now); break; case CardAct.Stand: CardDoes(s, CardMove.Wave, now); break;
                    case CardAct.Double: CardDoes(s, CardMove.Push, now); CardDoes(s, CardMove.One, now, .95f); break; case CardAct.Call or CardAct.Raise: case CardAct.Blind or CardAct.Bet when q.DidFor > 0: if(q.Lays.Count > 0) s.Aim = Wheel.Spots[q.Lays[^1].On].At; CardDoes(s, CardMove.Push, now); break; case CardAct.AllIn: CardDoes(s, CardMove.AllIn, now); break; case CardAct.Split: CardDoes(s, CardMove.Split, now); CardDoes(s, CardMove.Push, now, .85f); break;
                    case CardAct.Won: CardDoes(s, CardMove.Rake, now, g.Kind == CardKind.Roulette ? 3.4f : g.Kind == CardKind.Blackjack ? 1.0f : .9f); s.Smile = 1; break; case CardAct.Lost: s.Frown = 1; break;
                }
                s.DidNo = q.DidNo;
            }
            if(g.Kind == CardKind.Poker) {
                if(g.Stage == CardStage.Deal && s.Stage != CardStage.Deal) s.PeekAt = now + CardKeeper.DealTakes(2 * g.Seats.Count(x => x.In), CardTable.DealEvery(g)) - .5 + 1.6 * s.Chance(); if(g.Turn == seat && s.TurnNo != g.TurnNo) { s.TurnNo = g.TurnNo; if(s.Chance() < .30f) s.PeekAt = now + .3 + .8 * s.Chance(); }
                if(q.Hands[0].Count == 2 && q.Hands[0][0] >= 0 && s.Round != g.Round && q.Plays) { s.Round = g.Round; CardDoes(s, CardMove.Show, now); }
                if(q.Folded || g.Stage < CardStage.Deal || g.Stage >= CardStage.Show || !q.In) s.PeekAt = -1;
                if(g.Stage == CardStage.Pay && s.Stage != CardStage.Pay && q.In && !q.Folded && q.Won == 0) s.Frown = 1;
            }
        } else if(g.Stage != s.Stage && g.Stage == CardStage.Pay) CardDoes(s, CardMove.Sweep, now, g.Kind == CardKind.Roulette ? 0 : .5f);
        s.Stage = g.Stage; if(s.ThenAt > 0 && now >= s.ThenAt) { s.ThenAt = -1; CardDoes(s, s.Then, now); } var since = (float)(now - s.MoveAt); if(since > CardLasts(s.Move)) { s.Move = CardMove.Rest; s.MoveAt = now; }
        if(s.PeekAt > 0 && now >= s.PeekAt && s.Move <= CardMove.Drum) { s.PeekAt = -1; CardDoes(s, CardMove.Peek, now); }
        // (looked at for as long as you've the mouse on them)
        if(peeks && seat >= 0 && g.Kind == CardKind.Poker && g.Seats[seat].Plays && g.Stage is >= CardStage.Deal and < CardStage.Show) { if(s.Move <= CardMove.Drum) CardDoes(s, CardMove.Peek, now); else if(s.Move == CardMove.Peek && since > 1.2f) s.MoveAt = now - 1.2f; }
        if(s.Move <= CardMove.Drum && now > s.IdleTill) { var c = s.Chance(); s.IdleTill = now + 3.5 + 6 * s.Chance(); var turn = seat >= 0 && g.Turn == seat; s.Move = seat < 0 ? CardMove.Rest : c < (turn ? .45f : .16f) ? CardMove.Drum : c < .52f && g.Seats[seat].Money > 0 && s.Free[1] && g.Kind != CardKind.Blackjack ? CardMove.Riffle : CardMove.Rest; s.MoveAt = now; }
        var peek = s.Move == CardMove.Peek ? SmoothStep(Math.Clamp((since - .42f) / .35f, 0, 1)) * (1 - SmoothStep(Math.Clamp((since - 2.0f) / .35f, 0, 1))) : 0; s.Peeks = (s.Free[0] || s.Free[1]) && s.W > .8f ? peek : 0;
        // knocked, tapped: heard as it lands
        if(s.Move is CardMove.Knock or CardMove.Tap && s.W > .8f && (s.Free[0] || s.Free[1])) { var hits = since > .52f ? 2 : since > .30f ? 1 : 0; if(hits > s.Knocks) { s.Knocks = hits; live.Scene.Noises.Add((s.Move == CardMove.Knock ? CardNoise.Knock : CardNoise.Tap, place.On(.12f, .14f), .7f)); } }
        s.Throws.RemoveAll(t => now - t.At > .5); s.Smile = MathF.Max(0, s.Smile - dt / 4.5f); s.Frown = MathF.Max(0, s.Frown - dt / 3.5f);
        // what they look at: their cards, whoever's turn it is, what's just been turned up
        var table = CardTables.CardFrameOf(item.P); if(s.W < .3f) return;
        if(s.Looks is { } way) { var dir = table.Way(place.Ahead); var yaw = MathF.Atan2(dir.X, dir.Z) + way.X; var (sy, cy) = MathF.SinCos(yaw); var (sp, cp) = MathF.SinCos(way.Y); s.LooksAt = s.Eye + new Vector3(sy * cp, sp, cy * cp) * 2; }
        else if(s.Move == CardMove.Peek && since > .15f) { s.LooksAt = table.World(place.On(0, .11f)); s.LookTill = now + .25; }
        else if(s.Throws.Count > 0 && s.Seat < 0) s.LooksAt = Vector3.Lerp(s.LooksAt, table.World(s.Throws[0].To, .05f), 1 - MathF.Exp(-dt * 5));
        else if(g.Kind == CardKind.Roulette && (g.Stage == CardStage.Play || now > s.LookTill) && WheelLooks(live, g, table, g.Stage == CardStage.Play ? .3f : s.Chance()) is { } rolls) { if(g.Stage == CardStage.Play) s.LooksAt = s.LooksAt == default ? rolls : Vector3.Lerp(s.LooksAt, rolls, 1 - MathF.Exp(-dt * 6)); else if(now > s.LookTill) { s.LookTill = now + 1.2 + 2.4 * s.Chance(); s.LooksAt = rolls; } }
        else if(now > s.LookTill) {
            var c = s.Chance(); s.LookTill = now + .9 + 2.6 * s.Chance(); Vector3? face(int i) { foreach(var o in cardSits.Values) if(o != s && o.Key == s.Key && o.Seat == i && o.Eye != default) return o.Eye; return i < 0 && !g.Hosted || i >= 0 && !g.Seats[i].There ? null : table.World(CardTable.At(g.Kind, g.Hosted, i).Seat, .34f); }
            s.LooksAt = (g.Turn >= 0 && g.Turn != seat && c < .55f ? face(g.Turn) : g.Stage == CardStage.Pay && c < .7f && Array.FindIndex(g.Seats, x => x.Won > 0) is >= 0 and var won && won != seat ? face(won) : g.Kind == CardKind.Blackjack && seat >= 0 && c < .8f ? table.World(CardTable.DealersAt(1).At) : c < .72f && g.Table.Count > 0 ? table.World(CardTable.BoardAt(2).At) : c < .88f ? face((int)(s.Next() % (uint)g.Seats.Length)) : null) ?? table.World(g.Turn == seat ? place.On(.05f, .20f) : CardTable.BoardAt(2).At);
        }
        RpLookTo(who, s.LooksAt, .4f); var ahead = table.Way(place.Ahead); var to = s.LooksAt - s.Eye; var by = s.Eye == default ? 0 : Math.Clamp(WrapPi(MathF.Atan2(to.X, to.Z) - MathF.Atan2(ahead.X, ahead.Z)), -1.35f, 1.35f); s.Yaw += (by - s.Yaw) * (1 - MathF.Exp(-dt * 4.5f));
    }

    /// <summary>What's on their face: what they've won, what they've lost. What they hold isn't.</summary>
    internal SignExpression? CardFaceFor(nint who) {
        if(!cardSits.TryGetValue(who, out var s) || s.W < .5f) return null; float up = SmoothStep(MathF.Min(1, s.Smile * 1.6f)), down = SmoothStep(MathF.Min(1, s.Frown * 1.5f)); if(up < .02f && down < .02f) return null;
        return new SignExpression(Gesture.None, MathF.Max(up, down), 0, 0, down * .28f, up * .85f, up * .22f, 0, 0, 0, 0) { Pucker = down * .30f, Wide = up * .15f };
    }

    /// <summary>The game's own way of sitting on a chair (on the floor, for somebody too tall for one), on their own body: here only.</summary>
    private unsafe void CardAnim(nint who, CardSitter s) {
        var want = s.Wants && s.W > 0 && s.Fit.How is not (CardTable.How.Stands or CardTable.How.Own) ? CardSitsBy(s.Fit.How == CardTable.How.Cushion) : (ushort)0; if(want == 0 && s.Anim == 0) return; var c = CharacterAt(who); if(c == null) return;
        if(s.Anim != 0 && (want != s.Anim || c->Timeline.BaseOverride != s.Anim)) { if(c->Timeline.BaseOverride == s.Anim) { c->Timeline.BaseOverride = 0; if(c->Timeline.TimelineSequencer.GetSlotTimeline(0) == s.Anim) c->Timeline.TimelineSequencer.PlayTimeline(LedAnimation.Idle); } s.Anim = 0; }
        if(want == 0 || s.Anim != 0 || c->Timeline.BaseOverride != 0 || SeatedByGame(who)) return;   // (sat already, by themselves; or something else has them)
        c->Timeline.BaseOverride = want; c->Timeline.TimelineSequencer.PlayTimeline(want); s.Anim = want;
    }
    private ushort? cardChairAnim, cardFloorAnim;
    internal static readonly string[] CardChairKeys = { "event_base/event_base_chair_sit", "emote/s_pose01_loop", "emote/sit_loop" }, CardFloorKeys = { "event_base/event_base_ground_sit", "emote/j_pose01_loop", "emote/jmn_loop" };
    private ushort CardSitsBy(bool floor) {
        if((floor ? cardFloorAnim : cardChairAnim) is { } known) return known; ushort found = 0; foreach(var name in floor ? CardFloorKeys : CardChairKeys) { foreach(var (id, key) in its.Timelines.TimelineNames()) if(id <= ushort.MaxValue && string.Equals(key, name, StringComparison.OrdinalIgnoreCase)) { found = (ushort)id; break; } if(found != 0) break; }
        if(LoggingOn) Log.Warning($"[cards] sits by {(found == 0 ? "bones alone" : its.Timelines.TimelineKey(found))}"); if(floor) cardFloorAnim = found; else cardChairAnim = found; return found;
    }
    /// <summary>(Turned off, or gone) nobody left sitting there.</summary>
    internal void CardsOff() { try { if(Games.Cards.cardMine.Length > 0) { Games.Cards.Stay.CardRemembersNow(); } foreach(var live in Games.Cards.cardLives.Values.ToArray()) if(live.Care is not { Next.Count: > 0 }) Games.Cards.CardOrphaned(live); } catch(Exception e) { Log.Warning(e, "Card tables: closing them"); }   // (the plugin's going: what it came to isn't lost)
        foreach(var (who, s) in cardSits) if(ObjectAlive(who)) { s.Wants = false; CardAnim(who, s); } cardSits.Clear(); TableSeats.Are(null); Games.Cards.CardNotAt(); }

    // ---- the hands

    /// <summary>Where that hand is and what it's doing. Null: it's not at the table (up yet), or it's busy.</summary>
    internal CardHold? CardHoldOf(nint who, int side) { if(!cardSits.TryGetValue(who, out var s)) return Games.Fire.FireRests(who, side); if(s.HeldAt[side] != renderFrame) (s.HeldAt[side], s.Held[side]) = (renderFrame, CardHoldNow(who, s, side)); return s.Held[side]; }
    private CardHold? CardHoldNow(nint who, CardSitter s, int side) {
        if(s.Board != null) return Games.Boards.Bodies.BoardHold(who, s, side);
        if(!s.Wants || s.W < .55f || !s.Free[side] || !props.Find(s.Item, out var item) || !Games.Cards.cardLives.TryGetValue(s.Key, out var live) || live.Game is not { } g) return null;
        var table = CardTables.CardFrameOf(item.P); var place = CardTable.At(g.Kind, g.Hosted, s.Seat); float m = side == 1 ? 1 : -1, l = s.Lead == 1 ? 1 : -1, b = Math.Clamp(s.Body.Broad / .36f, .70f / table.Size, 1.5f), t = (float)(RpClock - s.MoveAt); var lead = side == s.Lead; var alone = !s.Free[1 - side]; var stands = s.Fit.How == CardTable.How.Stands;
        var near = s.Seat < 0 || g.Banked ? 1 : s.Fit.Near; 
        // (z: how far over it, as thick as a hand is; on: over what lies there besides, as thick as that is on this table)
        Vector3 P(float r, float f, float z, float on = 0) { var to = f < 0 ? place.On(r, f) : place.In(r, f, near); return table.World(table.Size > 1 ? CardTable.Reached(place, to, m, s.Body, table.Size) : to, on + z / table.Size); } Vector3 D(float r, float f, float z) => SafeNormal(table.Way(place.Right * r + place.Ahead * f, z), Vector3.UnitZ);
        var elbow = D(m * (stands ? .55f : .62f), -.35f, stands ? -.6f : -.72f); static float S(float t, float a, float b_) => SmoothStep(Math.Clamp((t - a) / (b_ - a), 0, 1));
        var chips = g.Kind == CardKind.Roulette ? new Vector2(.06f, .050f) : g.Kind == CardKind.Blackjack ? new Vector2(.02f, .045f) : new Vector2(.225f, .085f); var bet = g.Kind == CardKind.Blackjack ? new Vector2(.01f, .142f) : new Vector2(-.01f, .262f);
        // (lying on the soft edge, one a little ahead of the other)
        CardHold Rest() => new(P(m * (stands ? .24f : .165f) * b, CardTable.OnEdge((stands ? -.045f : -.050f) + (s.Fore == side ? .018f : 0), table.Size), .030f), D(-.30f * m, .95f, -.10f), D(-.06f * m, -.10f, -1), elbow, CardShape.Rest, CardTouch.Palm, 0, false);
        if(g.Kind == CardKind.Roulette) { if(WheelHold(s, live, g, table, place, side, t) is { } atWheel) return atWheel; if(s.Seat < 0) return Rest(); }
        if(s.Seat < 0) return Dealing(); 
        switch(s.Move) {
            case CardMove.Riffle when side == 1 && live.Scene.Chips[s.Seat].Shows > 0: { var u = .5f + .5f * MathF.Sin(t * 4.6f); return new(P(chips.X - .012f, chips.Y - .016f, .020f + .012f * u, .030f), D(-.22f, .70f, -.68f), D(0, -.68f, -.73f), elbow, CardShape.Pinch, CardTouch.Tip, u, false); }
            case CardMove.Drum when lead: return new(P(m * .150f * b, CardTable.OnEdge(.005f, table.Size), .052f), D(-.24f * m, .93f, -.26f), D(-.04f * m, -.26f, -.96f), elbow, CardShape.Drum, CardTouch.Palm, t * 1.6f % 1, false);
            case CardMove.Peek: return t > 2.25f ? Rest() : new(P(m * .047f + (alone ? m * -.012f : 0), .085f, .016f + .016f * s.Peeks), D(-m * .60f, .77f, -.18f), D(-m * .42f, -.24f, -.87f), D(m * .85f, -.25f, -.45f), CardShape.Cup, CardTouch.Tip, s.Peeks, false);
            case CardMove.Knock when lead: { var hit = MathF.Max(1 - MathF.Abs(t - .30f) / .10f, 1 - MathF.Abs(t - .52f) / .10f); return new(P(m * .125f, .135f, .062f - .060f * SmoothStep(Math.Clamp(hit, 0, 1))), D(-.16f * m, .95f, -.20f), D(0, -.20f, -.98f), elbow, CardShape.Fist, CardTouch.Knuckle, 0, t is > .16f and < .62f); }
            case CardMove.Push when lead: { var k = S(t, .34f, .70f); var at = Vector2.Lerp(new(chips.X, chips.Y - .035f), new(bet.X + .01f * m, bet.Y - .040f), k); return t > .92f ? Rest() : new(P(at.X, at.Y, .016f), D(-.12f * m, .96f, -.24f), D(0, -.24f, -.97f), elbow, CardShape.Flat, CardTouch.Tip, 0, false); }
            case CardMove.AllIn: { var k = S(t, .42f, .92f); var mid = Vector2.Lerp(chips, bet, k); if(t > 1.18f) return Rest(); if(alone) return new(P(mid.X, mid.Y - .07f, .016f), D(-.05f * m, .97f, -.22f), D(0, -.22f, -.97f), elbow, CardShape.Flat, CardTouch.Tip, 0, false); return new(P(mid.X + m * .105f, mid.Y - .055f, .040f), D(-m * .34f, .93f, -.12f), D(-m * .92f, -.34f, -.12f), elbow, CardShape.Flat, CardTouch.Palm, 0, false); }
            case CardMove.Flick when lead: { var k = S(t, .18f, .34f); return t > .56f ? Rest() : new(P(.01f * m, .080f + .110f * k, .014f + .018f * k), D(-.08f * m, .93f, -.36f + .30f * k), D(0, -.36f, -.93f), elbow, CardShape.Flat, CardTouch.Tip, 0, t > .12f); }
            case CardMove.Show: { var k = S(t, .22f, .55f); return t > .86f ? Rest() : new(P(m * .055f, .095f + .02f * k, .016f + .050f * k * (1 - .5f * k)), D(-m * .45f, .85f, -.20f), SafeNormal(Vector3.Lerp(D(-m * .35f, -.24f, -.90f), D(-m * .72f, -.60f, .22f), k), Vector3.UnitY), elbow, CardShape.Cup, CardTouch.Tip, 1 - k, false); }
            case CardMove.Rake: { var k = S(t, .62f, 1.20f); if(t > 1.5f) return Rest(); var from = new Vector2(m * .155f, MathF.Min(.27f, s.Body.Arm * .52f)); var to = new Vector2(chips.X * .6f + m * .115f, chips.Y + .03f); var at = Vector2.Lerp(from, to, k); return new(P(at.X, at.Y, .042f), D(-m * .52f, .84f, -.14f), D(-m * .74f, -.62f, -.24f), elbow, CardShape.Cup, CardTouch.Palm, .4f, false); }
            case CardMove.Tap when lead: { var hit = MathF.Max(1 - MathF.Abs(t - .30f) / .10f, 1 - MathF.Abs(t - .52f) / .10f); return new(P(m * .105f, .165f, .046f - .044f * SmoothStep(Math.Clamp(hit, 0, 1))), D(-.12f * m, .74f, -.66f), D(0, -.66f, -.75f), elbow, CardShape.Point, CardTouch.Tip, 0, t is > .16f and < .62f); }
            case CardMove.Wave when lead: return t > .90f ? Rest() : new(P(m * .02f + .095f * MathF.Sin(MathF.Tau * MathF.Max(0, t - .20f) / .46f) * S(t, .15f, .3f), .150f, .060f), D(-.14f * m, .985f, -.08f), D(0, -.08f, -1), elbow, CardShape.Flat, CardTouch.Palm, 0, false);
            case CardMove.One when lead: return t > 1.0f ? Rest() : new(P(m * .115f, .150f, .040f + .075f * S(t, .05f, .30f)), D(-.10f * m, .42f, .90f), D(-.05f * m, .90f, -.42f), elbow, CardShape.Point, CardTouch.Palm, 0, false);
            case CardMove.Split when lead: return t > .80f ? Rest() : new(P(m * .105f, .165f, .006f), D(-.12f * m, .76f, -.64f), D(0, -.64f, -.77f), elbow, CardShape.Two, CardTouch.Tip, 0, false);
        }
        return Rest();

        // whoever deals: one hand at the pack, the other sends them out
        CardHold? Dealing() {
            var pack = CardTable.DeckOf(g); Vector2 Mine(Vector2 on) { var d = on - place.On(0, 0); return new(Vector2.Dot(d, place.Right), Vector2.Dot(d, place.Ahead)); } var deck = Mine(pack); var jack = g.Kind == CardKind.Blackjack; var now = RpClock;
            (double At, Vector2 To)? next = null; foreach(var x in s.Throws) if(now - x.At is > -.35 and < .22 && (next == null || Math.Abs(now - x.At) < Math.Abs(now - next.Value.At))) next = x;
            if(next is { } n) {
                var d = (float)(now - n.At); var to = Mine(n.To); var way = to - deck; var far = way.Length(); way = far > 1e-4f ? way / far : Vector2.UnitY; var most = MathF.Min(far * .55f, .13f / table.Size + .16f * s.Body.Arm); var goes = d < -.03f ? 0 : S(d, -.03f, .16f); var at = deck + way * (most * goes);
                // (blackjack: one draws it out of the shoe, the other takes it on from there)
                if(jack) { if(side == (deck.X > 0 ? 1 : 0)) return new(P(deck.X + (.05f + .13f * goes) * (deck.X > 0 ? -1 : 1), deck.Y + .02f, .012f, .008f), D(-m * .45f, .82f, -.34f), D(0, -.34f, -.94f), elbow, CardShape.Flat, CardTouch.Tip, 0, d > -.13f); var a = Vector2.Lerp(new(deck.X * .25f, deck.Y + .06f), new(Math.Clamp(to.X * .42f, -.28f, .28f), MathF.Min(to.Y * .60f, .30f)), goes); return new(P(a.X, a.Y, .019f, .015f), D(-m * .20f, .90f, -.38f), D(0, -.38f, -.92f), elbow, CardShape.Pinch, CardTouch.Tip, 1 - goes, d > -.13f); }
                if(lead) return new(P(at.X, at.Y, .019f, .015f), SafeNormal(table.Way(place.Right * (way.X * .5f - .25f * m) + place.Ahead * MathF.Max(way.Y, .55f), -.35f), Vector3.UnitZ), D(-m * .1f, -.35f, -.92f), elbow, CardShape.Pinch, CardTouch.Tip, 1 - goes, d > .02f);
            }
            if(s.Move == CardMove.Sweep && lead && t < .95f) { var k = S(t, .25f, .75f); return new(P(-m * .20f + m * .40f * k, .26f - .06f * k, .030f), D(m * .35f, .92f, -.16f), D(m * .80f, -.55f, -.22f), elbow, CardShape.Flat, CardTouch.Palm, 0, false); }
            // (meanwhile: that one's on the pack)
            if(!jack && lead && g.Stage is >= CardStage.Shuffle and <= CardStage.River && g.Betting == false) return new(P(deck.X, deck.Y, .019f, .015f), SafeNormal(table.Way(place.Right * (-.55f * m) + place.Ahead * .75f, -.35f), Vector3.UnitZ), D(-m * .1f, -.35f, -.92f), elbow, CardShape.Pinch, CardTouch.Tip, 1, false);
            return Rest();
        }
    }

    private readonly Dictionary<(RpHandForm, CardShape, int), (RpGripped Hold, Vector3 Tip, Vector3 Knuckle)> cardShapes = new();
    /// <summary>A hand that way: how its fingers are bent, where their ends are and the knuckles it raps with (palms, off the wrist: along it, out of the palm, to the thumb).</summary>
    private (RpGripped Hold, Vector3 Tip, Vector3 Knuckle) CardShapeOf(RpHandForm form, CardShape shape, float bend) {
        var step = shape is CardShape.Drum ? (int)(bend * 16) & 15 : shape is CardShape.Pinch or CardShape.Cup or CardShape.Piece or CardShape.Man ? (int)MathF.Round(Math.Clamp(bend, 0, 1) * 8) : 0; if(cardShapes.TryGetValue((form, shape, step), out var had)) return had; if(cardShapes.Count > 400) cardShapes.Clear();
        var s = new float[84]; var u = step / 8f; var f = new (float A, float B, float C, float W)[5]; Vector3 one = new(.84f, .02f, .48f), two = new(.95f, .10f, .16f);
        switch(shape) {
            case CardShape.Flat: f[1] = (6, 8, 6, 5); f[2] = (5, 7, 5, 1); f[3] = (6, 8, 6, -3); f[4] = (9, 11, 8, -8); break;
            case CardShape.Fist: f[1] = (62, 84, 40, 0); f[2] = (64, 86, 42, 0); f[3] = (66, 86, 42, 0); f[4] = (68, 86, 42, 0); (one, two) = (new(.62f, .18f, .50f), new(.62f, .62f, -.25f)); break;
            case CardShape.Point: f[1] = (10, 8, 6, 2); f[2] = (58, 78, 46, 0); f[3] = (62, 82, 48, 0); f[4] = (64, 82, 48, 0); (one, two) = (new(.66f, .12f, .50f), new(.72f, .50f, -.15f)); break;
            case CardShape.Two: f[1] = (10, 8, 6, 10); f[2] = (9, 8, 6, -7); f[3] = (62, 82, 48, 0); f[4] = (64, 82, 48, 0); (one, two) = (new(.62f, .16f, .48f), new(.66f, .55f, -.20f)); break;
            case CardShape.Pinch: f[1] = (34 - 8 * u, 36, 22, 2); f[2] = (38 - 10 * u, 38, 24, 0); f[3] = (44, 42, 28, -2); f[4] = (48, 46, 30, -5); (one, two) = (new(.74f, .22f, .52f), new(.90f, .30f, .02f)); break;
            case CardShape.Cup: f[1] = (22 + 8 * u, 24, 16, 3); f[2] = (24 + 8 * u, 26, 16, 1); f[3] = (28 + 8 * u, 28, 18, -2); f[4] = (32 + 8 * u, 30, 20, -6); (one, two) = (new(.72f, .16f, .55f), new(.84f, .26f - .10f * u, .16f)); break;
            case CardShape.Drum: for(var i = 1; i < 5; i++) { var lift = MathF.Max(0, 1 - MathF.Abs((step / 16f * 5 - (5 - i) + 5) % 5 - .5f) * 1.5f); f[i] = (24 - 22 * lift, 22 - 6 * lift, 14, i switch { 1 => 5, 2 => 1, 3 => -3, _ => -8 }); } break;
            default: f[1] = (14, 18, 12, 4); f[2] = (17, 21, 13, 1); f[3] = (20, 24, 15, -2); f[4] = (24, 28, 17, -6); break;
        }
        if(shape is CardShape.Piece or CardShape.Man) { var pinch = RpPinch(new RpHow(RpHoldKind.Dart, 0, Pose: 8), form, (shape == CardShape.Man ? .21f : .10f) + .13f * (1 - u)); return cardShapes[(form, shape, step)] = (pinch, pinch.At, pinch.At); }   // (a chess piece, by its head from above: as one's pulled out of a pack)
        for(var i = 1; i < 5; i++) RpSetFinger(s, form, i, f[i].A, f[i].A + f[i].B, f[i].A + f[i].B + f[i].C, f[i].W); RpSetThumb(s, form, one, two, new(.2f, .7f, -.6f));
        Vector3 At(int i, int joint) => RpFingerAt(form, i, f[i].A, f[i].A + f[i].B, f[i].A + f[i].B + f[i].C, f[i].W, joint);
        var made = (new RpGripped(new RpHow(RpHoldKind.Palm, 0), s, new Vector3(.8f, .1f, 0), Vector3.UnitY, Vector3.UnitX), shape is CardShape.Point ? At(1, 3) : (At(1, 3) + At(2, 3)) / 2, (At(1, 1) + At(2, 1)) / 2); return cardShapes[(form, shape, step)] = made;
    }
    internal static readonly Vector3 CardPalm = new(.62f, .17f, .02f);

    /// <summary>(The bone update) where the arm's to be posed for that.</summary>
    internal LaidHand? CardAim(nint who, int side, in RpArmView arm, in CardHold on) {
        if(arm.Form is not { } form || LeanArm(who, side, arm) is not { } b || !Root(who, out _, out var rootTurn, out _)) return null; var back = Quaternion.Inverse(b.Frame);
        Vector3 Own(Vector3 way) => PlacedHands.OwnSide(Vector3.Transform(way, back), b.Outward);
        var (hold, tip, knuckle) = CardShapeOf(form, on.Shape, on.Bend); var knuckles = arm.HandLength * b.Scale; Vector3 f = Own(on.Fingers), n = Own(on.Palm); if(on.Shape is CardShape.Piece or CardShape.Man) {
            // (upright over it, whichever way that puts the hand: the way through its fingertips straight down)
            var a = hold.Axis; var one = SafeNormal(Vector3.UnitX - a * a.X, Vector3.UnitZ); var other = Vector3.Cross(a, one); Vector3 down = Own(-Vector3.UnitY), ahead = Own(SafeNormal(on.Fingers with { Y = 0 }, Vector3.UnitZ)), across = Vector3.Cross(ahead, down); f = down * a.X + ahead * one.X + across * other.X; n = down * a.Y + ahead * one.Y + across * other.Y;
        }
        n = SafeNormal(n - f * Vector3.Dot(n, f), Vector3.UnitY); var thumb = Vector3.Cross(n, f);
        var touch = on.Touch == CardTouch.Palm ? CardPalm : on.Shape is CardShape.Piece or CardShape.Man ? tip : on.Touch == CardTouch.Tip ? tip with { Y = tip.Y + .05f } : knuckle + new Vector3(0, .02f, 0); var wrist = Own(on.At - b.Shoulder) - (f * touch.X + n * touch.Y + thumb * touch.Z) * knuckles;
        return new("lean cards", hold, b, on.At, wrist, f, n, Vector3.Transform(on.Elbow, Quaternion.Inverse(rootTurn)), on.Quick);
    }

    // ---- the body

    /// <summary>(The bone update, before the hands.)</summary>
    internal void PoseSitters() { if(cardSits.Count == 0) return; foreach(var (who, s) in cardSits) { if(s.W <= 0 || !ObjectAlive(who) || its.Scene.CarryMoved(who)) continue; if(FarFromCamera(who)) { s.Shown = false; continue; } if(CardBodyPose(who, s)) { s.Shown = true; its.Crouching.NotePosed(who, cardTouched); } } }

    private readonly Dictionary<int, hkQsTransformf> cardBefore = new(); private readonly HashSet<int> cardTouched = new();
    private Vector3[] cardAt = Array.Empty<Vector3>(); private Quaternion[] cardTurn = Array.Empty<Quaternion>();
    private unsafe bool CardBodyPose(nint who, CardSitter s) {
        var pose = Pose(who, out _); if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null || !Root(who, out var rootAt, out var rootTurn, out var rootScale) || !props.Find(s.Item, out var item)) return false; CardTables.CardLive? live = null; if(s.Board == null && !Games.Cards.cardLives.TryGetValue(s.Key, out live)) return false; var body = HandBody(who); var own = s.Fit.How == CardTable.How.Own;
        var count = Math.Min(Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length), Math.Min(pose->LocalPose.Length, pose->Skeleton->ReferencePose.Length)); if(count <= 0 || count > 4096) return false; int hara = BoneIndex(body, pose, "n_hara"), kosi = BoneIndex(body, pose, "j_kosi"), head = BoneIndex(body, pose, "j_kao"), neck = BoneIndex(body, pose, "j_kubi");
        Span<int> back = stackalloc int[] { BoneIndex(body, pose, "j_sebo_a"), BoneIndex(body, pose, "j_sebo_b"), BoneIndex(body, pose, "j_sebo_c") }, thigh = stackalloc int[2], knee = stackalloc int[2], ankle = stackalloc int[2], upper = stackalloc int[2];
        for(var i = 0; i < 2; i++) { thigh[i] = BoneIndex(body, pose, "j_asi_a_" + SideName[i]); knee[i] = BoneIndex(body, pose, "j_asi_b_" + SideName[i]); ankle[i] = BoneIndex(body, pose, "j_asi_d_" + SideName[i]); upper[i] = BoneIndex(body, pose, "j_ude_a_" + SideName[i]); if(thigh[i] < 0 || knee[i] < 0 || ankle[i] < 0 || upper[i] < 0 || thigh[i] >= count || knee[i] >= count || ankle[i] >= count || upper[i] >= count) return false; }
        foreach(var bone in back) if(bone < 0 || bone >= count) return false; if(hara < 0 || head < 0 || neck < 0 || hara >= count || head >= count || neck >= count) return false;
        // as the game has them this moment (swaying already, with a few drinks: on from that)
        if(cardAt.Length < count) (cardAt, cardTurn) = (new Vector3[count + 64], new Quaternion[count + 64]); var at = cardAt; var turn = cardTurn; var sways = its.Standing.SwayOf(who).Much > 0; cardBefore.Clear(); cardTouched.Clear();
        for(var i = 0; i < count; i++) { var bone = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate); if(bone == null) return false; var start = StartOf(body, i, *bone); cardBefore[i] = start; if(!sways) *bone = start; var now = sways ? *bone : start; at[i] = ToVector(now.Translation); turn[i] = new Quaternion(now.Rotation.X, now.Rotation.Y, now.Rotation.Z, now.Rotation.W); }
        // (worked out beside them, put on them once at the end)
        void Turned(int root, Vector3 pivot, Quaternion by) { if(!float.IsFinite(by.W + by.X)) return; foreach(var i in Subtree(body, pose, root)) if(i < count) { at[i] = pivot + Vector3.Transform(at[i] - pivot, by); turn[i] = by * turn[i]; } }
        void At(int bone, Quaternion by) => Turned(bone, at[bone], by);
        var w = SmoothStep(s.W); var scale = MathF.Max(rootScale.Y, .05f); var metres = scale / s.Size; var dt = Math.Clamp(lastDt, 0, .1f); var toModel = Quaternion.Inverse(rootTurn); var table = s.Board != null ? BoardBodies.BoardBodyFrame(item.P, s) : CardTables.CardFrameOf(item.P); var kind = CardTables.CardKindOf(item.P); var hosted = s.Board != null ? s.High < .28f : live?.Game?.Hosted ?? false; var place = CardTable.At(kind, hosted, s.Seat); var stands = s.Fit.How == CardTable.How.Stands; var floor = s.Fit.How == CardTable.How.Cushion;
        Vector3 Model(Vector3 world) => Vector3.Transform(world - rootAt, toModel) / scale; var ahead = Vector3.Transform(own ? table.At - rootAt : table.Way(place.Ahead), toModel); var yaw = MathF.Atan2(ahead.X, ahead.Z);
        // round to the table, all of them
        if(!own) At(hara, Quaternion.CreateFromAxisAngle(Vector3.UnitY, WrapPi(yaw) * w)); Span<Vector3> hipAt = stackalloc Vector3[2], knees = stackalloc Vector3[2], feet = stackalloc Vector3[2]; Span<Quaternion> feetTurn = stackalloc Quaternion[2]; for(var i = 0; i < 2; i++) (hipAt[i], knees[i], feet[i], feetTurn[i]) = (at[thigh[i]], at[knee[i]], at[ankle[i]], turn[ankle[i]]);
        var joints = (hipAt[0] + hipAt[1]) / 2; var legs = Vector3.Distance(hipAt[0], knees[0]); var sits = (joints.Y - (knees[0].Y + knees[1].Y) / 2) < legs * .62f;   // (the game has them sitting already: the thighs lie)
        // to where they sit (stand), the hips as high as that has them. On the floor the game's own height off it stays
        var spot = place.Edge + place.Away * (s.Fit.Out - (stands ? 0 : floor ? .02f : .015f * s.Fit.Broad)); var seat = Model(table.Floor(spot, stands ? s.Fit.Seat : s.Fit.Seat + (floor ? 0 : s.Body.Sinks))); var to = new Vector3(seat.X, stands ? seat.Y + joints.Y : floor ? sits ? seat.Y + joints.Y : seat.Y + .11f * s.Body.Hips / metres : seat.Y, seat.Z) - joints;
        // (sat down: back first, then down onto it)
        var down = to with { Y = 0 } * SmoothStep(Math.Clamp(s.W * 1.35f, 0, 1)) + new Vector3(0, to.Y * w, 0); if(!own) foreach(var i in Subtree(body, pose, hara)) if(i < count) at[i] += down;
        // the back: over the table as far as the hands need it, the head up again
        var waist = at[back[0]]; var face = Vector3.Transform(Vector3.UnitZ, Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw)); var across = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, face)); var need = s.Move == CardMove.Peek ? 11f : 3.5f; var limit = s.Board != null ? 62f : stands ? 60f : 34f; if(own) need = 0; var arm = s.Body.Arm / metres;
        for(var i = 0; i < 2; i++) if(s.Free[i] && CardHoldOf(who, i) is { } on) {
            // (its wrist: about a hand's length back from there)
            var shoulder = at[upper[i]] - waist; var wrist = Model(on.At - on.Fingers * ((on.Touch == CardTouch.Palm ? .10f : .16f) * s.Body.Arm * s.Size / .53f)) - waist; for(var lean = need; lean < limit + 3; lean += 3) { if(Vector3.DistanceSquared(Vector3.Transform(shoulder, Quaternion.CreateFromAxisAngle(across, lean * MathF.PI / 180 * .86f)), wrist) < arm * arm * .865f) { need = lean; break; } if(lean > limit) need = limit; }
        }
        s.Lean += Math.Clamp((need - s.Lean) * (1 - MathF.Exp(-dt * 6)), -70 * dt, 70 * dt); Quaternion X(float degrees) => Quaternion.CreateFromAxisAngle(across, degrees * MathF.PI / 180 * w); Quaternion Y(float by) => Quaternion.CreateFromAxisAngle(Vector3.UnitY, by * w); s.Turns += (s.Yaw * (s.Move is CardMove.Rest or CardMove.Riffle or CardMove.Drum ? 1 : .5f) - s.Turns) * (1 - MathF.Exp(-dt * 5)); var look = s.Turns;
        At(back[0], X(s.Lean * (stands ? .55f : .45f))); At(back[1], Y(look * .06f) * X(s.Lean * .30f)); At(back[2], Y(look * .10f) * X(s.Lean * .20f)); At(neck, Y(look * .16f) * X(-s.Lean * .45f)); At(head, Y(look * .14f) * X(-s.Lean * .30f));
        // the legs: as the game has them sit, off the floor if they'd be under it; bent for it where it doesn't
        if(!stands && !own) for(var i = 0; i < 2; i++) {
            Vector3 hip = at[thigh[i]], bent = at[knee[i]], foot = at[ankle[i]]; float a = Vector3.Distance(hipAt[i], knees[i]), c = Vector3.Distance(knees[i], feet[i]), sole = MathF.Max(.02f, (s.Body.Shin / metres) - c); var out_ = across * (i == 0 ? 1 : -1); Vector3 goal, pole; Vector3? kneeAt = null; var ground = Model(table.Floor(spot, s.Fit.Foot)).Y + sole;
            // (the thigh flat, the shin back from there as far as it's to be)
            Vector3 Under(float v) { var tuck = MathF.Sqrt(MathF.Max(0, c * c - v * v)); kneeAt = hip + SafeNormal(face + out_ * (.10f + .22f * tuck / c), face) * a; return kneeAt.Value + SafeNormal(out_ * .28f - face, -face) * tuck - Vector3.UnitY * v; }
            if(sits && !floor) {
                // (feet as the game has them; none under the floor: back under the chair with long ones, the knees no higher than the seat)
                goal = foot; if(s.Fit.Foot <= 0 && foot.Y < ground || MathF.Abs(foot.Y - ground) < .12f * a) { goal.Y = ground; var v = MathF.Max(.01f, hip.Y - ground); if(v < c) goal = Under(v); } pole = bent - hip; }
            else if(sits) { goal = foot; pole = bent - hip; }
            else if(floor) { goal = hip + face * (a * .62f) - out_ * (a * .42f); goal.Y = Model(table.Floor(spot, s.Fit.Seat)).Y + sole * .7f + .02f * i; pole = out_ * 1.0f + face * .55f + Vector3.UnitY * .30f; }
            else { var v = MathF.Max(.01f, hip.Y - ground); goal = v < c ? Under(v) : hip + face * (a * .97f) + out_ * (.10f * a); goal.Y = ground; pole = Vector3.UnitY * 1f + face * .8f + out_ * .12f; }
            var (kneeTo, ankleTo) = kneeAt is { } flat ? (flat, goal) : Bent(hip, goal, a, c, pole, .9995f);
            Turned(thigh[i], hip, Quaternion.Slerp(Quaternion.Identity, FromTo(bent - hip, kneeTo - hip), w)); bent = at[knee[i]]; Turned(knee[i], bent, Quaternion.Slerp(Quaternion.Identity, FromTo(at[ankle[i]] - bent, ankleTo - bent), w));
            // (flat on whatever's under it)
            if(!floor && !sits) At(ankle[i], Quaternion.Slerp(Quaternion.Identity, Quaternion.Normalize(feetTurn[i] * Quaternion.Inverse(Quaternion.Normalize(turn[ankle[i]]))), w));
        }
        foreach(var i in Subtree(body, pose, hara)) {
            if(i >= count) continue; var q = Quaternion.Normalize(turn[i]); if(!float.IsFinite(q.W + at[i].X + at[i].Y + at[i].Z)) return false;
            var bone = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate); (bone->Translation.X, bone->Translation.Y, bone->Translation.Z) = (at[i].X, at[i].Y, at[i].Z); (bone->Rotation.X, bone->Rotation.Y, bone->Rotation.Z, bone->Rotation.W) = (q.X, q.Y, q.Z, q.W); cardTouched.Add(i);
        }
        { var neckAt = at[neck]; var high = s.Body.Eyes / metres; var eye = rootAt + Vector3.Transform((neckAt + Vector3.UnitY * (high * .205f) + face * (high * .135f)) * scale, rootTurn); s.Eye = s.Eye == default || Vector3.Distance(s.Eye, eye) > .5f ? eye : Vector3.Lerp(s.Eye, eye, 1 - MathF.Exp(-dt * 14)); }
        s.JointY = (at[thigh[0]].Y + at[thigh[1]].Y) / 2; if(cardTouched.Count > 0) its.KissBones.KissDone(who, body, pose, count, cardBefore, cardTouched); return true;
    }

    // ---- the hands
    /// <summary>As near to there as that arm gets, from its place: to the right of it, ahead (the table's metres).</summary>
    internal static Vector2 WheelReach(in CardTable.Place place, Vector2 on, float side, float arm, float hips, float size = 1) {
        var d = on - place.On(0, 0); var to = new Vector2(Vector2.Dot(d, place.Right), Vector2.Dot(d, place.Ahead)); var from = new Vector2(side * .17f * hips, CardTable.OnEdge(-.20f, size)); var way = to - from; var most = .06f / size + .72f * arm; return way.Length() > most ? from + way / way.Length() * most : to;
    }
    /// <summary>What a hand does at it that isn't what it does at cards. Null: that.</summary>
    private CardHold? WheelHold(CardSitter s, CardTables.CardLive live, CardGame g, in CardFrame table, CardTable.Place place, int side, float t) {
        float m = side == 1 ? 1 : -1; var lead = side == s.Lead; var frame = table; Vector3 P(Vector2 at, float z, float on = 0) => frame.World(place.On(at.X, at.Y), on + z / frame.Size); Vector3 D(float r, float f, float z) => SafeNormal(frame.Way(place.Right * r + place.Ahead * f, z), Vector3.UnitZ);
        var stands = s.Seat < 0; var elbow = D(m * (stands ? .55f : .62f), -.35f, stands ? -.6f : -.72f); static float S(float t, float a, float b) => SmoothStep(Math.Clamp((t - a) / (b - a), 0, 1)); Vector2 Near(Vector2 on) => WheelReach(place, on, m, s.Body.Arm, s.Body.Hips / .94f, frame.Size);
        if(!stands) {
            if(s.Move != CardMove.Push || !lead || t > .95f) return null; var from = new Vector2(.06f, .035f); var to = Near(s.Aim); var k = S(t, .22f, .60f); var at = Vector2.Lerp(from, to, k); return new(P(at, .016f + .05f * 4 * k * (1 - k), .004f), D(-.10f * m, .92f, -.38f), D(0, -.38f, -.92f), elbow, CardShape.Pinch, CardTouch.Tip, 1 - k * .5f, false);
        }
        var scene = live.Scene; var wheel = CardTable.WheelDealer.Right.X > 0 ? 1 : 0; if(!s.Free[wheel]) wheel = 1 - wheel;
        // the dealer's: the wheel given a push, the ball thrown the other way round
        if(g.Stage == CardStage.Play && scene.Spun is >= 0 and < 2.0f && side == wheel) {
            var u = scene.Spun; if(u < .95f) { var a = -2.2f + (u < .35f ? 0 : -1.1f * S(u, .35f, .75f)); var at = Near(Wheel.Middle + new Vector2(MathF.Cos(a), MathF.Sin(a)) * .15f); return new(P(at, .012f, .048f), D(m * .35f, .80f, -.50f), D(-m * .2f, -.45f, -.86f), elbow, CardShape.Point, CardTouch.Tip, 0, u is > .3f and < .8f); }
            var h = Wheel.HandAt + .55f * S(u, 1.12f, 1.42f); var on = Near(Wheel.Middle + new Vector2(MathF.Cos(h), MathF.Sin(h)) * .318f); return new(P(on, .014f + .02f * S(u, 1.42f, 1.7f), .068f), D(m * .45f, .70f, -.55f), D(-m * .4f, -.45f, -.80f), elbow, CardShape.Pinch, CardTouch.Tip, 1 - S(u, 1.3f, 1.42f), u is > 1.05f and < 1.55f);
        }
        if(g.Stage == CardStage.Pay && scene.Marked >= 0) {
            var u = t; // (since it was called)
            if(side == 1 - wheel || !s.Free[1 - wheel]) { if(u is > .05f and < 1.0f) { var at = Near(Wheel.At(scene.Marked)); return new(P(at, .015f + .06f * (1 - S(u, .05f, .55f)), .045f), D(-m * .15f, .86f, -.48f), D(0, -.48f, -.88f), elbow, CardShape.Pinch, CardTouch.Tip, .8f, false); } }
            // (what's lost, raked in; what's won, put to it)
            if(u is > 1.0f and < 2.2f) { var k = S(u, 1.15f, 1.85f); var a = Near(new(-.32f + m * .20f, .02f)); var b = Near(CardTable.WheelTray + new Vector2(m * .13f, .05f)); var at = Vector2.Lerp(a, b, k); return new(P(at, .040f), D(-m * .52f, .84f, -.14f), D(-m * .74f, -.62f, -.24f), elbow, CardShape.Cup, CardTouch.Palm, .4f, false); }
            if(u is >= 2.2f and < 3.1f && side == 1 - wheel) { var k = S(u, 2.25f, 2.65f); var a = Near(CardTable.WheelTray); var b = Near(Wheel.At(scene.Marked)); var at = Vector2.Lerp(a, b, k); return new(P(at, .030f + .05f * 4 * k * (1 - k)), D(-m * .1f, .90f, -.42f), D(0, -.42f, -.90f), elbow, CardShape.Pinch, CardTouch.Tip, 1 - k, false); }
        }
        return null;
    }
    /// <summary>What they look at: the ball while it runs, the number that came, the field. Null: whoever's there.</summary>
    internal static Vector3? WheelLooks(CardTables.CardLive live, CardGame g, in CardFrame table, float chance) => live.Scene.HasBall && g.Stage == CardStage.Play ? table.World(Wheel.Middle + new Vector2(live.Scene.Ball.X, live.Scene.Ball.Y) * .5f, .05f) : g.Stage == CardStage.Pay && live.Scene.Marked >= 0 && chance < .8f ? table.World(Wheel.At(live.Scene.Marked)) : chance < .62f ? table.World(new Vector2(-.70f + chance * 1.4f, -.02f)) : null;
}
