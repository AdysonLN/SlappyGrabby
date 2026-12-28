using System;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using static GrabbySlappy.StrokeSettings;

namespace GrabbySlappy;

/// <summary>What hands hold, as pairs tell each other: yours in your state, theirs out of it (RemoteHands puts them there).</summary>
internal sealed class HandsSync(Settings config, Holds holds, TestToy testToy, LooseChains looseChains, Pairs pairs, Following following) {
    private HandSlots hands => holds.ActingNow.Hands;

    /// <summary>What your hands hold (empty: nothing).</summary>
    internal void State(StringBuilder text) {
        text.Append(",\"h\":[");
        var self = Objects.LocalPlayer;
        var first = true;
        if(self != null && !Client.IsGPosing)
            foreach(var hold in hands) {
                if(hold == null || hold.Releasing || hold.Test) continue;
                if(testToy.Held(hold.Actor) || testToy.ShaftOf(hold.Actor) != null) continue;   // (on the test toy: your screen only)
                var to = hold.Actor == self.Address ? "self" : pairs.IdentOf(hold.Actor);
                if(to.Length == 0) continue;
                if(!first) text.Append(',');
                first = false;
                text.Append("{\"s\":").Append(hold.Side).Append(",\"to\":\"").Append(to).Append("\",\"z\":").Append(hold.Zone);
                if(hold.Strike.SlapId != 0) text.Append(",\"sl\":").Append(hold.Strike.SlapId).Append(hold.Strike.SlapGroup ? ",\"sg\":1" : string.Empty);   // (a slap by hand)
                if(hold.Waits) text.Append(",\"wt\":1");   // (for whoever isn't paired with the one held, and can't know: not shown yet)
                if(hold.Grip.HasChain) text.Append(",\"g\":").Append(F(MathF.Round(hold.Grip.GripT * 50) / 50));
                if(ZoneDef.All[hold.Zone].Kind == ZoneKind.Hair) text.Append(HairHoldState(hold));
                // (the tail: where along it and where the hand has it, as you see it - their screen bends it there too. Dragging
                // them by it - TailDrag.cs: said so; an older client takes it as a plain hold)
                if(ZoneDef.All[hold.Zone].Kind == ZoneKind.Tail && !hold.Grip.HasChain) {
                    text.Append(",\"g\":").Append(F(MathF.Round(hold.Grip.GripT * 50) / 50)).Append(LooseSpotState(hold));
                    if(hold.TailDrag) text.Append(",\"td\":1");
                }
                if(hold.Grip.GripFrom != 0) text.Append(",\"gf\":").Append(hold.Grip.GripFrom);
                if(hold.Stroking) {
                    text.Append(",\"st\":1,\"gl\":").Append(F(Math.Clamp(config.PenisGripTilt, 0f, 60f)));
                    // (the stroke itself - its speed, its length, where in it the hand is: each screen runs it from these)
                    text.Append(",\"sp\":").Append(F(MathF.Round(hold.Grip.StrokeSpeed))).Append(",\"sa\":").Append(F(MathF.Round(hold.Grip.StrokeAmount * 100) / 100))
                        .Append(",\"ph\":").Append(F(MathF.Round((float)(hold.Grip.StrokePhase - Math.Floor(hold.Grip.StrokePhase / (Math.PI * 2)) * Math.PI * 2) * 20) / 20));
                    if(hold.Grip.StrokeAgainst) text.Append(",\"vs\":1");   // (your two hands against each other)
                    if(hold.Finger) text.Append(",\"fg\":1");
                    if(hold.Finger && hold.Grip.FingerWhich == 1) text.Append(",\"fa\":1");   // (the butthole - older versions: her pussy)   // (fingering her, not stroking: her pussy's spot)
                }
                if(hold.Grip.ThumbToBase) text.Append(",\"gb\":1");
                if(hold.Grip.StrokeThick != 0) text.Append(",\"gk\":").Append(F(hold.Grip.StrokeThick));
                if(hold.Grip.StrokeNudge != Vector2.Zero) text.Append(",\"gn\":[").Append(F(hold.Grip.StrokeNudge.X)).Append(',').Append(F(hold.Grip.StrokeNudge.Y)).Append(']');
                if(hold.Grip.FingerHigh != 0) text.Append(",\"gh\":").Append(F(hold.Grip.FingerHigh));
                if(hold.Stroking && hold.Grip.PatMode != 0) text.Append(",\"pk\":").Append(hold.Grip.PatMode);
                if(hold.Grip.PatTurn != Vector3.Zero) text.Append(",\"pt\":[").Append(F(MathF.Round(hold.Grip.PatTurn.X))).Append(',').Append(F(MathF.Round(hold.Grip.PatTurn.Y))).Append(',').Append(F(MathF.Round(hold.Grip.PatTurn.Z))).Append(']');
                if(hold.Spot.ClickedVertex >= 0 && hold.Spot.ClickedCloud is { } cloud && hold.Spot.ClickedVertex < cloud.Vertices.Count) {
                    var rest = cloud.Vertices[hold.Spot.ClickedVertex].WireRest;
                    text.Append(",\"c\":[").Append(F(rest.X)).Append(',').Append(F(rest.Y)).Append(',').Append(F(rest.Z)).Append(']');
                }
                ArmSync.Write(text, hold);
                text.Append(",\"w\":").Append(F(ArmRun.HandDistanceLocked ? ArmRun.LockedHandDistance : config.HandDistance));
                if(MathF.Round(float.IsNaN(hold.Arm.ElbowGoal) ? hold.Arm.ElbowTwist : hold.Arm.ElbowGoal) is var elbowAt and not 0) text.Append(",\"e\":").Append(F(elbowAt));
                if(bodies.TryGetValue(hold.Actor, out var body) && body.Springs[hold.Zone] is { } spring && !hold.Away) {
                    Vector3 o = spring.OffsetTarget, t = spring.TurnTarget;
                    text.Append(",\"p\":[").Append(F(o.X)).Append(',').Append(F(o.Y)).Append(',').Append(F(o.Z)).Append(',')
                        .Append(F(t.X)).Append(',').Append(F(t.Y)).Append(',').Append(F(t.Z)).Append(',').Append(F(spring.BulgeTarget)).Append(']');
                }
                text.Append('}');
            }
        text.Append(']');
    }

    /// <summary>A hand on a lock of hair: how far along it ("g"), which lock ("hb": its tip bone) and where the held spot
    /// is as you see it ("hd": LooseSpotState) - their screen bends that lock there too.</summary>
    private string HairHoldState(HandHold hold) {
        var text = new StringBuilder(",\"g\":").Append(F(MathF.Round(hold.Grip.GripT * 50) / 50));
        // (the hand's own lock - out of reach for now too; else the one being pulled)
        var hairLock = hold.Wrap.HairLock ?? looseChains.PickedHair(hold.Actor);
        if(hairLock != null && hairLock.Length <= 64 && hairLock.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '_'))
            text.Append(",\"hb\":\"").Append(hairLock).Append('"');
        return text.Append(LooseSpotState(hold)).ToString();
    }

    /// <summary>A hand on the tail / a lock of hair: where it has it as you see it ("hd": against the bone it hangs from - see
    /// LooseBase) - their screen bends it there too. "hk": the hand has it (not let go of for now, out of reach) - their screen
    /// leaves letting go of it to yours.</summary>
    private string LooseSpotState(HandHold hold) {
        if(!hold.Loose || !Root(hold.Actor, out var at, out var turn, out var scale) || !looseChains.Base(hold.Actor, hold.Zone, out var baseAt, out var baseTurn))
            return string.Empty;
        var model = Vector3.Transform(hold.Grip.GripPointWorld - at, Quaternion.Inverse(turn)) / scale;
        // (to 5 mm: a hand resting on it sends nothing new)
        var spot = Vector3.Transform(model - baseAt, Quaternion.Inverse(baseTurn));
        spot = new Vector3(MathF.Round(spot.X / 0.005f), MathF.Round(spot.Y / 0.005f), MathF.Round(spot.Z / 0.005f)) * 0.005f;
        return ",\"hd\":[" + F(spot.X) + "," + F(spot.Y) + "," + F(spot.Z) + "]" + (hold.Away ? string.Empty : ",\"hk\":1");
    }

    internal void Receive(RemotePlayer remote, JsonElement d) {
        var wanted = new WantedHold?[2];
        foreach(var h in d.GetProperty("h").EnumerateArray()) {
            if(h.ValueKind != JsonValueKind.Object) continue;
            var side = Int(h, "s", -1);
            var zone = Int(h, "z", -1);
            if(side is < 0 or > 1 || zone < 0 || zone >= ZoneDef.All.Length) continue;
            var grip = Num(h, "g", float.NaN);
            var w = new WantedHold { Side = side, Zone = zone, To = Str(h, "to"), Grip = float.IsFinite(grip) ? Math.Clamp(grip, 0f, HandPoser.GripMax) : float.NaN, Wheel = Num(h, "w", 0) };
            var from = Num(h, "gf", 0f);
            w.GripFrom = from is 1f or 2f ? (int)from : 0;
            w.ThumbToBase = Num(h, "gb", 0f) == 1f;
            w.Stroking = Num(h, "st", 0f) == 1f;
            w.Finger = w.Stroking && zone == PenisZone && Num(h, "fg", 0f) == 1f;
            w.FingerAnal = w.Finger && Num(h, "fa", 0f) == 1f;   // (only ever a hand DPS's: the penis's zone, its Lalafell and Touch checks)
            w.Against = w.Stroking && Num(h, "vs", 0f) == 1f;
            var strokeSpeed = Num(h, "sp", float.NaN);
            var strokePhase = Num(h, "ph", float.NaN);
            if(w.Stroking && float.IsFinite(strokeSpeed) && float.IsFinite(strokePhase)) {
                w.Speed = Math.Clamp(strokeSpeed, 10f, 240f);
                w.Amount = Math.Clamp(Num(h, "sa", 0.6f), 0.1f, 1f);
                w.Phase = Math.Clamp(strokePhase, 0f, MathF.Tau);
            }
            var tilt = Num(h, "gl", float.NaN);
            w.Tilt = float.IsFinite(tilt) ? Math.Clamp(tilt, 0f, 60f) : float.NaN;
            var thickBy = Num(h, "gk", 0f);
            // (a hand DPS's offsets: as far as its edit handles take them - HandDpsEdit.cs)
            w.Thick = float.IsFinite(thickBy) ? Math.Clamp(thickBy, -0.02f, HandEditThick) : 0f;
            if(h.TryGetProperty("gn", out var gn) && gn.ValueKind == JsonValueKind.Array && gn.GetArrayLength() == 2 &&
               gn[0].NumSingle(out var nx) && gn[1].NumSingle(out var ny) && float.IsFinite(nx) && float.IsFinite(ny))
                w.Nudge = new Vector2(Math.Clamp(nx, -HandEditReach, HandEditReach), Math.Clamp(ny, -HandEditReach, HandEditReach));
            w.PatMode = Math.Clamp((int)Num(h, "pk", 0f), 0, 2);
            w.PatTurn = Vector3.Zero;
            if(h.TryGetProperty("pt", out var pt) && pt.ValueKind == JsonValueKind.Array && pt.GetArrayLength() == 3 && pt[0].NumSingle(out var ptx) &&
               pt[1].NumSingle(out var pty) && pt[2].NumSingle(out var ptz) && float.IsFinite(ptx + pty + ptz))
                w.PatTurn = new Vector3(Math.Clamp(ptx, -HandEditTurn, HandEditTurn), Math.Clamp(pty, -HandEditTurn, HandEditTurn), Math.Clamp(ptz, -HandEditTurn, HandEditTurn));
            var highBy = Num(h, "gh", 0f);
            w.FingerHigh = float.IsFinite(highBy) ? Math.Clamp(highBy, -HandEditReach, HandEditReach) : 0f;
            w.Wheel = Math.Clamp(w.Wheel, ArmRun.HandCloser, ArmRun.HandFurther);
            w.Elbow = Num(h, "e", 0) is var elbow && float.IsFinite(elbow) ? Math.Clamp(elbow, -180f, 180f) : 0;
            w.SlapId = Int(h, "sl", 0);
            w.SlapGroup = Int(h, "sg", 0) == 1;
            w.Waits = Int(h, "wt", 0) == 1 && ZoneDef.All[zone].Kind == ZoneKind.Hand;
            w.TailDrag = Int(h, "td", 0) == 1 && ZoneDef.All[zone].Kind == ZoneKind.Tail;
            // (every number from a pair: finite and in range, or not taken - nothing they send can put a bone anywhere wild)
            if(h.TryGetProperty("c", out var c) && Vec(c, 0, 3) is { } clicked && clicked.Length() < 5) w.Clicked = clicked;
            (w.Arm, w.Meet, w.Grasp) = ArmSync.Read(h);
            if(w.Grasp == ToldGrasp.Waiting && (!w.Stroking || zone != PenisZone)) w.Grasp = null;
            if(Str(h, "hb") is { Length: > 0 and <= 64 } hairLock) w.HairLock = hairLock;
            if(h.TryGetProperty("hd", out var hd) && Vec(hd, 0, 3) is { } heldSpot && heldSpot.Length() < 5) w.HeldSpot = heldSpot;
            w.HasIt = Int(h, "hk", 0) == 1;
            if(h.TryGetProperty("p", out var p) && p.ValueKind == JsonValueKind.Array && p.GetArrayLength() == 7 &&
               Vec(p, 0, 7) is { } pullOffset && Vec(p, 3, 7) is { } pullTurn && Finite(p[6]) is { } bulge) {
                w.PullOffset = Vector3.Clamp(pullOffset, new Vector3(-0.5f), new Vector3(0.5f));
                w.PullTurn = Vector3.Clamp(pullTurn, new Vector3(-MathF.PI), new Vector3(MathF.PI));
                w.PullBulge = Math.Clamp(bulge, -1f, 1f);
            }
            if(w.To.Length > 0 && !HandPlans.HandsGrab(ZoneDef.All[zone])) continue;
            wanted[side] = w;
        }
        // (their hand holding yours changing over while you follow late: shown when you've got there too - FollowNatural.cs)
        var swapLate = following.HandSwapLate(remote, wanted);
        if(swapLate > 0 && remote.Grabs.WantedLate == null) { remote.Grabs.WantedLate = wanted; remote.Grabs.WantedLateDue = Environment.TickCount64 / 1000.0 + swapLate; }
        else if(remote.Grabs.WantedLate != null && Array.Exists(wanted, w => w != null && w.To == Presence.MyIdent() && ZoneDef.All[w.Zone].Kind == ZoneKind.Hand)) remote.Grabs.WantedLate = wanted;   // (still waiting: the newest, when its moment comes)
        else { remote.Grabs.Wanted = wanted; remote.Grabs.WantedLate = null; }   // (...let go of meanwhile: at once)
    }
}
