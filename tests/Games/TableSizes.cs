using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy.Tests;

// A table as big as it's made, half as big again, twice that; somebody small, somebody as most are, somebody tall. All of them sit there as they'd sit at a table that fits: on their stool, their
// hands on it and not in it or over it, their eyes above it.
internal static unsafe partial class Program {
    /// <summary>One of your bones, in the world.</summary>
    private static Vector3 BoneOf(string name) {
        for(var b = 0; b < myPose->Skeleton->Bones.Length; b++) if(myPose->Skeleton->Bones[b].Name.String == name) { var q = myPose->ModelPose[b].Translation; var k = mySkeleton->Transform.Scale.Y; return (Vector3)mySkeleton->Transform.Position + new Vector3(q.X, q.Y, q.Z) * k; }
        throw new InvalidOperationException(name);
    }
    /// <summary>As big as it was set, for the next one too; told to pairs, and told again once it's back to the usual. No smaller, whatever's in the settings.</summary>
    private static void SizeKept() {
        var words = Open.Of(h.Get("propWords")!);
        foreach(var (type, kept, want) in new[] { ("rp_cardtable", 1.7f, 1.7f), ("rp_roulette", .4f, 1f), ("rp_chess", 9f, 2f) }) {
            var board = type == "rp_chess"; h.Setting(board ? "RpBoardSize" : "RpCardSize", kept); var item = Up(type, Stood + new Vector3(0, 0, 4)); props.Games.Of(item).PutUp(item); Frames(3); Check((float)item.P.Size == want, type + ": as big as the last one", item.P.Size);
            string More() => (string)words.RpSayMore(item, 0L); var said = More(); Check(said.Contains("S2") || said.Contains("S1.7") || want == 1 && !said.Contains('S'), type + ": its size, told", said); item.P.Size = 1f; Frames(2); if(want > 1) Check(((float)Open.Kind("PropWords").RpReadMore(More()).Size) == 1, type + ": back to the usual, told", More());
            h.Call("propHandles.OpenFor", (long)item.P.Id); for(var i = 0; i < 3; i++) { ImGui.NewFrame(); ImGui.Begin("size test"); h.Call("propHandles.RpPlacedMenu", me); ImGui.End(); ImGui.Render(); }
            Gone(item); Check(Till(12, () => !AnyLeft()), type + ": something's still on");
        }
    }
    private static void Sizes() {
        var cards = games.Cards; h.Setting("RpCardWalks", false); h.Setting("RpWheelHosted", true); h.Setting("RpCardHosted", false); var tell = Environment.GetEnvironmentVariable("TELL") == "1"; string only = Environment.GetEnvironmentVariable("SIZES") ?? ""; var all = only.Length > 0;   // (all of them: minutes. Here those that show the most)
        foreach(var tall in all ? new[] { 1f, .56f, 1.35f } : new[] { 1f, .56f }) foreach(var (name, type, pose, seat) in new[] { ("poker", "rp_cardtable", 0, 1), ("blackjack dealt", "rp_cardtable", 1, -1), ("roulette dealt", "rp_roulette", 0, -1), ("chess", "rp_chess", 0, 0), ("a board on the floor", "rp_chess", 1, 0) }) foreach(var size in all ? new[] { 1f, 1.5f, 2f } : new[] { 2f }) {
            if(all ? name != only : name is "roulette dealt" || name == "a board on the floor" && tall != 1) continue;
            var what = $"{name}, {size * 100:0} %, somebody {tall:0.00} as tall"; mySkeleton->Transform.Scale = new Vector3(tall); var board = type == "rp_chess"; h.Setting(board ? "RpBoardSize" : "RpCardSize", size); var item = Up(type, Stood + new Vector3(0, 0, 4), pose: pose); item.P.Size = size; Frames(5); string key = item.Key;
            dynamic table = board ? Open.Kind("BoardTables").BoardFrameOf(item.P) : Open.Kind("CardTables").CardFrameOf(item.P); var place = board ? Open.Kind("BoardTables").BoardPlace(seat, pose == 1 ? 0f : .74f) : Open.Kind("CardTable").At(type == "rp_roulette" ? 2 : pose, name != "poker", seat); var spot = (Vector3)table.Floor(place.Seat); stands = new(spot.X, Stood.Y, spot.Z); Frames(5);
            if(board) { games.Boards.BoardJoin(key, seat); Against(key); } else { cards.CardOpen(key); Frames(3); if(seat >= 0) cards.CardJoin(key, seat, 2_000_000L); }
            var sat = Till(8, () => board ? (bool)games.Boards.boardSat : (bool)cards.cardSat); Check(sat, what + ": not sat", cards.cardWarn); if(!sat) { Gone(item); Till(26, () => !AnyLeft()); stands = Stood; mySkeleton->Transform.Scale = Vector3.One; Frames(3); continue; }
            Frames(150); var s = cards.Bodies.cardSits[me]; for(var i = 0; i < 900 && s.Move.ToString() != "Rest"; i++) { if(i % 40 == 39) s.IdleTill = 0d; Frame(); } Frames(40); Check(Finite(), what + ": a bone's nowhere");
            float top = pose == 1 && board ? Stood.Y : (float)table.Top, scale = tall; var hips = (BoneOf("j_asi_a_l").Y + BoneOf("j_asi_a_r").Y) / 2; var eyes = BoneOf("j_kao").Y + .06f * tall; var stool = Stood.Y + (float)s.Fit.Seat * size; float over = 9, under = -9, off = 0; var hands = 0;
            for(var side = 0; side < 2; side++) { dynamic? on = cards.Bodies.CardHoldOf(me, side); if(on is null) continue; Vector3 to = on!.At; var palm = BoneOf(side == 0 ? "j_te_l" : "j_te_r"); hands++; over = MathF.Min(over, palm.Y - top); under = MathF.Max(under, palm.Y - top); off = MathF.Max(off, Vector3.Distance(palm, to)); }
            if(tell) Console.WriteLine($"   {what,-60} {s.Fit.How,-8} seat {stool - Stood.Y,5:0.00} hips over it {(hips - stool) / tall,5:0.000} top {top - Stood.Y,5:0.00} eyes over it {(eyes - top) / tall,6:0.00} hands {hands}: wrist over it {over / tall,6:0.000}..{under / tall,6:0.000}, from where told {off / tall:0.000}, lean {s.Lean:0}");
            if(name != "a board on the floor") { Check(hands == 2 && off < .065f * tall, what + ": a hand isn't where it's told", off / tall); Check(MathF.Abs((hips - stool) / tall - (s.Fit.How.ToString() == "Stands" ? .894f : .079f)) < .01f, what + ": not on what they sit on", (hips - stool) / tall); Check(eyes - top > .10f * tall, what + ": they don't see over it", (eyes - top) / tall); }
            Gone(item); Check(Till(26, () => !AnyLeft()), what + ": something's still on"); stands = Stood; mySkeleton->Transform.Scale = Vector3.One; Frames(3);
        }
        if(!all) SizeKept();
        h.Setting("RpCardSize", 1f); h.Setting("RpBoardSize", 1f); h.Setting("RpCardWalks", true); h.Setting("RpCardOwed", null); games.Cards.Hud.cardOwesOpen = false;
    }
}
