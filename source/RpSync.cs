using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using SlappyProps;

namespace GrabbySlappy;

// What pairs are told of your props ("rpp"): each one's kind, which hand or where it's put down, how full, what it's doing. Their
// screen has the pack too and works the rest out by itself. Older plugins don't know the word, and leave it.
public sealed partial class Plugin {
    private const int RpSentLength = 23;

    /// <summary>One of a pair's, as they said.</summary>
    private readonly record struct RpSaid(int Number, string Type, int Side, float Fill, bool Lit, bool Fizzy, int Doing, int Said, int Target, Vector3 Liquid, Vector3 At, float Yaw, SignEditData Edit);

    private string RpState() {
        if(SelfActor() is not { } me || rpScene is not { } scene || !rpItems.Values.Any(i => i.P.Owner == me.Address)) return string.Empty;
        var text = new StringBuilder(",\"rpp\":[");
        var first = true;
        foreach(var item in rpItems.Values) {
            var p = item.P;
            if(p.Owner != me.Address) continue;
            var doing = scene.Doing(p.Id);
            var edit = RpEditOf(item);
            var side = p.Side is { } hand ? RpSide(hand) : -1;
            // (its base on the ground, and which way round)
            var ahead = Vector3.Transform(-Vector3.UnitY, p.Grip.Turn);
            var at = side < 0 ? p.World(Vector3.Zero) : Vector3.Zero;
            text.Append(first ? "[" : ",[").Append(p.Id).Append(",\"").Append(p.Type).Append("\",").Append(side);
            first = false;
            void N(float v) => text.Append(',').Append(v.ToString("0.###", CultureInfo.InvariantCulture));
            N(p.Fill); N(p.Lit ? 1 : 0); N(p.Fizzy ? 1 : 0); N(doing is { } d ? (int)d.Action : -1); N(Math.Max(0, item.Said)); N(doing?.Target ?? 0);
            N(p.Liquid.X); N(p.Liquid.Y); N(p.Liquid.Z); N(at.X); N(at.Y); N(at.Z); N(side < 0 ? MathF.Atan2(ahead.X, ahead.Z) : 0);
            N(edit.Move.X); N(edit.Move.Y); N(edit.Move.Z);
            var turn = edit.Turn.W < 0 ? new Quaternion(-edit.Turn.X, -edit.Turn.Y, -edit.Turn.Z, -edit.Turn.W) : edit.Turn;   // (the fourth follows from these)
            N(turn.X); N(turn.Y); N(turn.Z); N(edit.Swing);
            text.Append(']');
        }
        return text.Append(']').ToString();
    }

    private static List<RpSaid> ReadRpProps(JsonElement d) {
        var all = new List<RpSaid>();
        if(!d.TryGetProperty("rpp", out var list) || list.ValueKind != JsonValueKind.Array) return all;
        foreach(var one in list.EnumerateArray()) {
            if(all.Count >= RpMost) break;
            if(one.ValueKind != JsonValueKind.Array || one.GetArrayLength() != RpSentLength || one[1].ValueKind != JsonValueKind.String || one[1].GetString() is not { Length: > 3 and < 24 } type) continue;
            var v = new float[RpSentLength];
            var ok = one[0].NumInt32(out var number) && number is > 0 and < 1_000_000_000;
            for(var i = 2; i < v.Length && ok; i++) ok = one[i].NumSingle(out v[i]) && float.IsFinite(v[i]) && MathF.Abs(v[i]) < 1e6f;
            if(!ok || v[2] is < -1 or > 1) continue;
            var w = MathF.Sqrt(MathF.Max(0, 1 - v[19] * v[19] - v[20] * v[20] - v[21] * v[21]));
            var edit = SignEditClamp(new SignEditData(new(v[16], v[17], v[18]), new(v[19], v[20], v[21], w), Vector3.Zero, v[22])) ?? SignEditData.None;
            all.Add(new RpSaid(number, type, (int)v[2], Math.Clamp(v[3], 0, 1), v[4] != 0, v[5] != 0, (int)v[6], (int)v[7], (int)v[8],
                Vector3.Clamp(new(v[9], v[10], v[11]), Vector3.Zero, Vector3.One), new(v[12], v[13], v[14]), v[15], edit));
        }
        return all;
    }

    private static void ReceiveRpProps(RemotePlayer remote, JsonElement d) => remote.RpProps = ReadRpProps(d);

    /// <summary>(The UI, every frame) pairs' props as they've said: made, changed, taken away.</summary>
    private void UpdateRpPairs() {
        var any = false;
        foreach(var remote in remotes.Values) any |= remote.RpProps.Count > 0;
        if(!any && !rpItems.Values.Any(i => i.From.Length > 0)) return;
        if(!RpReady()) return;
        var scene = RpSceneNow();
        foreach(var item in rpItems.Values.Where(i => i.From.Length > 0).ToArray())
            if(!remotes.TryGetValue(item.From, out var from) || from.Owner != item.P.Owner || !from.RpProps.Exists(s => s.Number == item.Theirs && s.Type == item.P.Type)) { rpEditsTheirs.Remove(item.P.Id); RpRemove(item.P.Id); }
        foreach(var remote in remotes.Values) {
            if(remote.Owner == 0 || !ObjectAlive(remote.Owner) || !Root(remote.Owner, out var theirsAt, out _, out _)) continue;
            foreach(var said in remote.RpProps) {
                RpItem? item = null;
                foreach(var one in rpItems.Values) if(one.From == remote.Uid && one.Theirs == said.Number) item = one;
                if(item == null) {
                    // (one put down's taken in a free hand first: the scene knows no other way in)
                    var side = said.Side >= 0 ? said.Side : RpHeld(remote.Owner, 0) == null ? 0 : 1;
                    if(said.Side < 0 && RpHeld(remote.Owner, side) != null) continue;
                    item = RpEquip(remote.Owner, side, said.Type, said.Fill, out _);
                    if(item == null) continue;
                    (item.From, item.Theirs, item.Said) = (remote.Uid, said.Number, said.Doing >= 0 ? said.Said - 1 : said.Said);
                    item.P.Liquid = said.Liquid;
                }
                var p = item.P;
                rpEditsTheirs[p.Id] = said.Edit;
                if(!p.Busy) {
                    if(said.Side < 0) {
                        if(Vector3.Distance(said.At, theirsAt) > 12f) continue;
                        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, said.Yaw) * PropScene.Upright;
                        p.Side = null;
                        p.Grip = new(said.At + Vector3.Transform(p.Rig.Anchor * p.Size, turn), turn);
                    } else if(p.Side != RpHand(said.Side) && RpHeld(remote.Owner, said.Side) == null) p.Side = RpHand(said.Side);
                    if(p.Capacity > 0 && said.Doing < 0) { p.Fill = said.Fill; p.Liquid = said.Liquid; }
                    if(p.Lit != said.Lit) scene.SetLit(p.Owner, p.Id, said.Lit);
                    if(p.Fizzy != said.Fizzy) scene.SetFizz(p.Owner, p.Id, said.Fizzy);
                }
                // (something new begun: begun here too - or ended)
                if(said.Doing >= 0 && said.Said != item.Said) {
                    if(p.Busy) scene.Stop(p.Owner, p.Id);
                    item.Said = said.Said;
                    var target = 0L;
                    if(said.Target != 0) foreach(var one in rpItems.Values) if(one.From == remote.Uid && one.Theirs == said.Target) target = one.P.Id;
                    if(Enum.IsDefined((Use)said.Doing) && (Use)said.Doing != Use.Interview) scene.Start(new Request(p.Owner, p.Id, (Use)said.Doing, target));
                } else if(said.Doing < 0 && scene.Doing(p.Id) is { Action: Use.Talk or Use.Film }) scene.Stop(p.Owner, p.Id);
            }
        }
    }
}
