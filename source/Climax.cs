using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// Climax (a test - stroking yourself for now): while your own hand strokes your own shaft, a round pink heart shows on
// your screen (dragged: moved - kept where it's left). Clicked: the hand stops at the base, the shaft throbs a few
// times, and with each throb it shoots - pieces of its own (LeashFiles/m8146b0001_cumshot.mdl: sixteen blobs, each on
// one of the leash skeleton's bones; two stand-ins of it, so thirty-two) flying from the tip's opening (where it is: set
// in the Cum settings, with a marker to see it by), stretched along the way they fly, landing on the floor (the game's
// own ground, as the chains find it), spreading flat there, then soaking away. On your screen only.
public sealed partial class Plugin {
    /// <summary>Cum shown at all (DPS > Cum, on unless turned off) - yours, the settings' own.</summary>
    private bool CumOn => mainConfig.CumOn;
    private string CumShotLook => LookKey(config.CumSplats ? CumSplatType : CumShotType, "silver", config.CumColor);
    internal static bool CumType(string type) => type == Drips.DripType || type == CumShotType || type == CumSplatType || type == Shots.CumStrandType || type == Jets.SquirtType || type == Jets.MilkType || type == Drool.DroolType;
    internal static bool CumBigType(string type) => type == CumShotType || type == CumSplatType || type == Jets.SquirtType || type == Jets.MilkType || type == Drool.DroolType;   // (on the cum skeleton: all its bones)

    private double climaxAt = -100;
    private int climaxPulseNext;

    internal bool ClimaxOn => clock.Elapsed.TotalSeconds - climaxAt < ClimaxLength;
    /// <summary>The hand held at the base: while it lasts, and a moment after.</summary>
    private bool ClimaxHoldsHand => clock.Elapsed.TotalSeconds - climaxAt < ClimaxLength + 0.4;

    // ---------------------------------------------------------------- the tip's opening

    /// <summary>Where the opening of a shaft's tip is (world) and which way it points: past the chain's last joint by about
    /// a tenth of its length, then moved as set (along / up / to the side - cm). <paramref name="drawn"/>: read from the
    /// bones as posed this frame (the bone update) - else as the game last drew them (the UI).</summary>
    private const float FlaccidTipPast = 0.35f;   // (the flaccid shaft's skin past its last joint, as a share of its length: its last bone and the tip - not measured yet)

    private unsafe bool PenisTipWorld(nint actor, bool drawn, out Vector3 at, out Vector3 dir, bool bare = false, bool skinTip = false) {
        at = dir = default;
        // (a cage set up as one: out of its hole - its drip point for the drips)
        if(cages.CageOf(actor) is { } cage) return cages.CageHole(actor, cage, skinTip, out at, out dir);
        if(PenisZone < 0 || ZoneDef.All[PenisZone].Chains is not { Length: > 0 } chains) return false;
        if(!Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var pose = drawn ? Pose(actor, out _) : null;
        if(drawn && (pose == null || pose->ModelInSync == 0)) return false;
        var body = drawn ? HandBody(actor) : BodyFor(actor);
        // (the shaft it wears: flaccid - its own chain first; erect (or not known) - the erect one's)
        var mode = PenisModeOf(actor);
        var order = mode == PenisFlaccid && chains.Length > 1 ? new[] { chains[1], chains[0] } : chains;
        var setUp = bare ? null : TipSettingsOf(actor);   // (as its owner set it up: yours, a pair's - none known, the shaft's own)
        foreach(var chain in order) {
            var points = new List<Vector3>();
            foreach(var name in chain) {
                Vector3 p;
                if(drawn) { if(!Read(pose, BoneIndex(body, pose, name), out p, out _)) break; }
                else if(!ModelPoint(actor, body, name, out p)) break;
                points.Add(rootAt + Vector3.Transform(p * rootScale, rootTurn));
            }
            if(points.Count < 2) continue;
            var length = 0f;
            for(var i = 1; i < points.Count; i++) length += Vector3.Distance(points[i - 1], points[i]);
            if(length < 0.01f || !ShaftCurveAt(points, 1f, out var end, out var way)) continue;
            // (the bone update: read before Customize+ & co change the shaft - so moved to where it's really drawn, as
            // measured on the last frame; the UI reads it as drawn already)
            var drawnBy = Vector3.Zero;   // (the bone update: how far the end is drawn from where it reads it)
            if(drawn && OnBoneThread) {
                var inv = Quaternion.Inverse(rootTurn);
                tipPosed[actor] = (Vector3.Transform(end - rootAt, inv) / rootScale, length, clock.Elapsed.TotalSeconds);
                if(tipFixes.TryGetValue(actor, out var fix)) { drawnBy = Vector3.Transform(fix.Delta * rootScale, rootTurn); end += drawnBy; length *= fix.Ratio; }
            }
            dir = way;
            if(bare) { at = end; return float.IsFinite(at.X + at.Y + at.Z); }   // (the shaft's own end - no tip offsets)
            var measured = measuredTips.At(actor, setUp, out var skinEnd);   // (left as it comes, on a measured body: where its skin ends - MeasuredTips.cs)
            if(skinTip) {
                if(measured) { at = skinEnd; return true; }
                // (clicked by its owner: right there)
                if(setUp != null && ClickedTipWorld(actor, setUp, out at)) return true;
                // (the very end of its skin: as far past the last joint as its model goes - against the shaft as it rests,
                // so a soft, shorter one's tip is still where its skin ends)
                var past = dpsBender.TipPast(actor, chain == chains[0] ? 0 : 1);
                if(past <= 0f) past = 0.12f;
                // (its length hard - as drawn, Customize+ and all: a soft one's shortened, so taken back out of that)
                var restLength = length;
                if(softStates.TryGetValue(actor, out var softNow) && softNow.Soft * (1f - softNow.InBlend) >= 0.002f)
                    restLength = length / (1f - (1f - SoftLength) * SmoothStep(Math.Clamp(softNow.Soft * (1f - softNow.InBlend), 0f, 1f)));
                at = end + dir * past * restLength;
                return float.IsFinite(at.X + at.Y + at.Z);
            }
            var up = Vector3.Transform(Vector3.UnitY, rootTurn);
            up = SafeNormal(up - dir * Vector3.Dot(up, dir), Vector3.UnitY);
            var side = Vector3.Cross(dir, up);
            // (the opening as its owner set it for the shaft worn - not known, the shaft's tip)
            var (along, upBy, sideBy) = measured ? (MeasuredTips.TipOut * 100f, 0f, 0f) : setUp == null ? (0f, 0f, 0f) : chain == chains[0] ? (setUp.Along, setUp.Up, setUp.Side) : (setUp.AlongF, setUp.UpF, setUp.SideF);
            // (the erect shaft's last joint is at its tip. The flaccid one's isn't: iv_funyachin_phy_d starts a good way
            // short of the end of its skin - shot from just past that joint, the cum began inside the shaft and got caught
            // in it. From where its skin really ends instead (as measured off its model; its owner's clicked tip if set))
            var opening = measured ? skinEnd : end + dir * (length * 0.1f);
            if(chain != chains[0]) {
                // (a measured one: moved as a clicked one is, so that the first slider touched - which keeps it as a clicked one -
                // leaves it where it was)
                if(measured) opening += drawnBy;
                else {
                    var skinPast = dpsBender.TipPast(actor, 1);
                    opening = end + dir * length * (skinPast > 0.05f ? skinPast : FlaccidTipPast);
                    // (its owner's clicked tip: right there - not just as far along)
                    // (read on the bone update: before the game's own physics swings the soft shaft - moved as its end is
                    // drawn, else it came out where the shaft hangs unswung, down between the thighs)
                    if(setUp != null && ClickedTipWorld(actor, setUp, out var clicked)) opening = clicked + drawnBy;
                }
                // (and out the way the whole soft shaft points - root to opening: its last bone alone curls down and back
                // round the end, and shot that way it went down between the thighs)
                dir = SafeNormal(opening - points[0], dir);
                up = Vector3.Transform(Vector3.UnitY, rootTurn);
                up = SafeNormal(up - dir * Vector3.Dot(up, dir), Vector3.UnitY);
                side = Vector3.Cross(dir, up);
            }
            at = opening + dir * (along / 100f) + up * (upBy / 100f) + side * (sideBy / 100f);
            // (the way it shoots turned as set - the flaccid one's own way off its bones)
            if(setUp != null) {
                var (pitch, yaw) = chain == chains[0] ? (setUp.Pitch, setUp.Yaw) : (setUp.PitchF, setUp.YawF);
                if(pitch != 0 || yaw != 0)
                    dir = SafeNormal(Vector3.Transform(dir, Quaternion.CreateFromAxisAngle(up, yaw * MathF.PI / 180f) * Quaternion.CreateFromAxisAngle(side, pitch * MathF.PI / 180f)), dir);
            }
            return float.IsFinite(at.X + at.Y + at.Z);
        }
        return false;
    }

    // ---------------------------------------------------------------- the heart (UI)

    private bool heartDragged;
    private int climaxSyncCount;   // (the heart pressed in a DPS: counted - the pair's plugins play the sequence too, the climax is yours)
    private readonly System.Collections.Concurrent.ConcurrentQueue<RemotePlayer> climaxAsked = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<(RemotePlayer Remote, bool Inside)> remoteClimaxes = new();

    private void ClimaxSyncState(StringBuilder text) {
        text.Append(flood.FloodSyncState()).Append(drips.HoleDripState());
        jets.FluidSyncState(text);
        text.Append(grabTits.GrabTitsState()).Append(milkKey.MilkKeyState());
        if(climaxSyncCount != 0) text.Append(",\"cx\":").Append(climaxSyncCount);
        if(climaxStartCount != 0 && !SelfLalafell) text.Append(",\"cl\":[").Append(climaxStartCount).Append(climaxStartInside ? ",1]" : ",0]");
        if(!SelfLalafell) text.Append(cumAim.CumAimState(climaxStartCount));
        text.Append(cumGroup.State()).Append(SoloSeqState()).Append(ReceiverState());
    }

    private void ReceiveClimaxSync(RemotePlayer remote, System.Text.Json.JsonElement d) {
        flood.ReceiveFloodSync(remote, d);
        drips.ReceiveHoleDrip(remote, d);
        jets.ReceiveFluidSync(remote, d);
        GrabTits.ReceiveGrabTits(remote, d);
        MilkKey.ReceiveMilkKey(remote, d);
        CumAim.ReceiveCumAim(remote, d);
        CumGroup.Receive(remote, d);
        ReceiveSoloSeq(remote, d);
        ReceiveReceiver(remote, d);   // (after theirs fingering themselves: that one has its own coming in it)
        var count = d.TryGetProperty("cx", out var cx) && cx.NumInt32(out var n) ? n : 0;
        if(remote.Climax.ClimaxCount >= 0 && count > remote.Climax.ClimaxCount && climaxAsked.Count < 32) climaxAsked.Enqueue(remote);
        remote.Climax.ClimaxCount = count;
        // (they came - their shots shown here too: out of their tip, or, in a hole, its throbs)
        if(d.TryGetProperty("cl", out var cl) && cl.ValueKind == System.Text.Json.JsonValueKind.Array && cl.GetArrayLength() == 2 &&
           cl[0].NumInt32(out var started) && cl[1].NumInt32(out var inside)) {
            if(remote.Climax.ClimaxStarts >= 0 && started > remote.Climax.ClimaxStarts && remoteClimaxes.Count < 32) remoteClimaxes.Enqueue((remote, inside != 0));
            remote.Climax.ClimaxStarts = started;
        } else if(remote.Climax.ClimaxStarts < 0) remote.Climax.ClimaxStarts = 0;
    }

    /// <summary>Your own hand on your own shaft now.</summary>
    private bool StrokingYourself() {
        var me = SelfActor()?.Address ?? 0;
        if(me == 0) return false;
        return scene.Strokes.OnSelf(me, finger: false);
    }

    /// <summary>Every frame (UI): the heart while you stroke yourself (or it's going) - and, asked for, a marker at the tip.</summary>
    private void UpdateClimax() {
        SoftNearbyUpdate();
        UpdateTipFixes();
        floorDebug.Draw();
        DrawBodyView();
        if(!config.Enabled || SelfLalafell || SelfActor() is not { } self) {
            // (not played for you: let go of - not piling up, and all played at once later)
            climaxAsked.Clear(); remoteClimaxes.Clear(); flood.ForgetQueuedFloods(); otherClimaxAsked.Clear();
            heartCan = heartPressed = 0;
            return;
        }
        // (the marker: only while the DPS window's open on the Penis dropdown)
        if(penisSettingsSeen) DrawClickedTip();
        // (an actor's settings shown: on the actor, as it has it set)
        if(EditingSettings.CumShowTip && penisSettingsSeen && PenisTipWorld(EditingAnActor ? actorSettings.EditedActor : self.Address, false, out var tip, out var tipDir)) {
            var draw = ImGui.GetForegroundDrawList();
            if(GameGui.WorldToScreen(tip, out var screen)) {
                draw.AddCircleFilled(screen, 5f * UiScale, 0xFFB469FF, 16);
                draw.AddCircle(screen, 8f * UiScale, 0xFFFFFFFF, 20, 1.5f);
                if(GameGui.WorldToScreen(tip + tipDir * 0.06f, out var ahead)) draw.AddLine(screen, ahead, 0xFFB469FF, 2f);
            }
        }
        // (the skin to land on: read ahead of time - your copy's, and yours while you stroke - so the first shot can stick)
        var stroking = StrokingYourself();
        if(copyForTests.Address != 0) RequestSkin(copyForTests.Address);
        foreach(var actor in scene.Actors) RequestSkin(actor);
        // (yours kept read - looked at twice a second, read again only when what's worn changes: a penis put on or taken
        // off shows at once, not at the next DPS)
        if(config.DpsOn || stroking || ClimaxOn) RequestSkin(self.Address);
        strings.LearnTips(self.Address, dpsBender);   // (the drip off each tip: where its skin ends)
        // (in a DPS: yours and theirs read - and read again as gear changes - which penis each wears)
        foreach(var a in dpsSpeeds.Group()) RequestSkin(a);
        // (in a DPS - giving or taking: the heart plays the climax sequence for everyone in it - and theirs, a pair pressing it)
        flood.UpdateRemoteFloods();   // (a pair's push-out: shown here too)
        while(remoteClimaxes.TryDequeue(out var came))
            if(came.Remote.Owner != 0 && ObjectAlive(came.Remote.Owner)) { if(!came.Inside) cumAim.CumAimFor(came.Remote); OtherClimaxStart(came.Remote.Owner, came.Inside); }
        TakeHeartsPressed();
        var inDps = dpsSpeeds.Group().Count > 0;
        HeartWait(clock.Elapsed.TotalSeconds);
        if(heartPressed != 0) HeartPressesRun(self.Address, inDps);   // (pressed over IPC - IpcLive.cs)
        var going = HeartGoing(inDps);
        // (GPose with any fluid about: the heart out - its Clean up there for all of it)
        var gposeFluid = GposeFluid || drips.GposeActorFilled(HeartGposeActor());   // (or the actor targeted there's full)
        // (an actor of yours controlled - Actor Controls: the heart out, its own)
        var controlling = ActorControlOn;
        heartCan = Environment.TickCount64 - heartAskedAt < HeartAskedFor ? HeartCan(self.Address, inDps, idle: !going && !controlling) : 0;
        // (...out of GPose only: there, posing as another actor doesn't bring it up - the DPS window's heart button does)
        var bringsUp = controlling && !Client.IsGPosing;
        if(!going && !heartForced && !gposeFluid && !bringsUp) return;
        // (hidden with the game's own UI; /slappy climax or a heart button: shown even with the Climax UI off)
        if((!GameGui.GameUiHidden || !config.HeartHideWithUi) && (config.ClimaxUi || heartForced || gposeFluid || bringsUp)) DrawClimaxHeart(self.Address, inDps, idle: !going && !controlling);
    }

    /// <summary>The heart pressed by pairs in a DPS since the last frame: it's their climax. In one with you, its sequence
    /// plays here as there, so the two stay in step - you come by your own heart only, whichever version they have.</summary>
    private void TakeHeartsPressed() {
        while(climaxAsked.TryDequeue(out var asker))
            if(asker.Owner != 0 && dpsSpeeds.Group().Contains(asker.Owner) && !SequenceOn) {
                Log.Event("climax", "someone in the chain pressed the heart - the sequence");
                SequenceStart(asker.Owner);
                climaxSyncCount++;   // (passed on: for whoever's in the chain with you but not paired with them it plays too - already going, it's not taken again)
            }
            // (a DPS near you that you're not in: theirs played here as they play it - not passed on, nobody here comes)
            else if(asker.Owner != 0 && !SequenceOn && !Client.IsGPosing && dpsSpeeds.Group().Count == 0 && DpsSpeeds.ChainOf(scene, asker.Owner, withSelf: false).Count > 0
                    && !FarAway(asker.Owner, KissShownWithin * 2)) {
                Log.Event("climax", $"{Who(asker.Owner)} pressed the heart near you - their sequence played here");
                SequenceStart(asker.Owner, watch: true);
            }
    }

    /// <summary>In a DPS, your big heart would do something now: start the sequence, or have you come with a pair's.</summary>
    private bool HeartInDpsCan(double now) => !ClimaxOn && now >= sharedClimax.ReadyAt && (!SequenceOn || SequenceJoinable);

    /// <summary>Your big heart pressed in a DPS.</summary>
    private void HeartInDps() {
        if(SequenceOn) { sharedClimax.Join(); CountClimax(); }   // (a pair's plays already, there too: nothing to send)
        else { SequenceStart(); climaxSyncCount++; }
    }

    /// <summary><paramref name="inside"/>: it's in a hole - it throbs, and what comes out stays in there (nothing shot).</summary>
    internal void ClimaxStart(bool inside = false) {
        Log.Act("climax", $"yours begins{(inside ? ", inside" : "")}");
        if(ClimaxOn || SelfLalafell || !MeHasPenis) return;   // (no penis on: nothing to shoot)
        jets.FluidsOnClimax(0.3, fromHeartButton);   // (a pussy too: it squirts with it - milk if ticked)
        var caged = SelfActor() is { } caging && cages.CageSquirtMode(caging.Address) != 0;
        if(caged && !inside) jets.CageSquirtStart(0.3);   // (in a cage set to squirt: out of its hole instead of cum)
        Count(ref config.StatCame);
        climaxInside = inside;
        climaxStartCount++;
        climaxStartInside = inside;
        if(SelfActor() is { } aimer && !inside) cumAim.CumAimStarted(aimer.Address, climaxStartCount);
        if(SelfActor() is { } self) { PenisCame(self.Address); if(inside) { openHoles.CameIn(self.Address); drips.MarkGposeFilled(self.Address); } }
        if(!inside && !caged) strings.TipDripAfter(0, clock.Elapsed.TotalSeconds + ClimaxLength);   // (after: the tip drips stringy, 30 to 60 seconds)
        climaxAt = clock.Elapsed.TotalSeconds;
        climaxPulseNext = 0;
        shots.ClimaxStarted(climaxAt, mine: true);
        foreach(var target in shots.ShotTargets()) if(target != 0) RequestSkin(target);   // (their skin read, to land on)
        climaxRestart = true;   // (the rest on the bone update's own thread - what it works with)
    }

    private volatile bool climaxRestart;

    // ---------------------------------------------------------------- everyone else's (a pair's, your copy's)

    internal sealed class OtherClimax { public nint Actor; public double At; public int PulseNext; public bool Inside; }
    private readonly List<OtherClimax> otherClimaxes = new();   // (the bone update's)
    private readonly System.Collections.Concurrent.ConcurrentQueue<(nint Actor, bool Inside)> otherClimaxAsked = new();
    private int climaxStartCount;     // (your climaxes - sent: the others' plugins show yours)
    private bool climaxStartInside;

    /// <summary>Whether this one's coming now (yours; anyone else's as shown here) - a little past the last shot.</summary>
    private bool TitsComingFor(nint from, double now) {
        if(from == (SelfActor()?.Address ?? 0)) return now - climaxAt < ClimaxLength + 0.5;
        foreach(var o in otherClimaxes) if(o.Actor == from && now - o.At < ClimaxLength + 0.5) return true;
        return false;
    }

    /// <summary>(Logged out) nobody's there to come any more.</summary>
    private void OtherClimaxesForget() { otherClimaxAsked.Clear(); otherClimaxes.Clear(); }

    /// <summary>Someone else coming: their throbs and shots shown here, out of their own tip (in a hole: throbs only).</summary>
    internal void OtherClimaxStart(nint actor, bool inside) {
        if(actor == 0 || SelfActor()?.Address == actor || DrawnLalafell(actor)) return;
        jets.ActorFluidsOnClimax(actor, fromHeartButton);   // (an actor of yours: its liquids - FluidActors.cs)
        // (coming inside your pussy or anus: it's full - push out)
        if(inside && !Client.IsGPosing && SelfActor() is { } me) {   // (GPose: kept by actor - GposeHeart.cs)
            var filledMe = false;
            foreach(var (from, on, which, _) in scene.Dps) {
                if(from != actor || on != me.Address || which is not (0 or 1 or 2)) continue;
                filledMe = true;
                if(which is 0 or 1) { holeFilled[which] = true; drips.FillDripStart(me.Address, which); if(which == 1) bellies.BellyFillAdd(config); }   // (and it drips out a while)
            }
            if(filledMe) Count(ref config.StatFilled);   // (a pair came in you - your stats)
        }
        if(inside) drips.MarkGposeFilled(actor);   // (GPose: the actor it's in - full, to push out)
        if(inside) openHoles.CameIn(actor);   // (whoever's it's in: it stays open a while after - HoleOpen.cs)
        else if(cages.CageSquirtMode(actor) == 0) strings.TipDripAfter(actor, clock.Elapsed.TotalSeconds + ClimaxLength);   // (not inside: their tip drips after, as yours does)
        PenisCame(actor);   // (and theirs goes soft after - PenisSoft.cs)
        RequestSkin(actor);
        foreach(var target in shots.ShotTargets()) if(target != 0) RequestSkin(target);
        otherClimaxAsked.Enqueue((actor, inside));
    }

    private bool climaxInside;

    // ---------------------------------------------------------------- the throbs and the shots (bone update)

    private readonly HashSet<int> climaxTouched = new();

    // Drain incoming starts once. The shaft pose is needed by grips and emitters
    // even on frames when no new shot is due.
    private void PoseClimaxShafts() {
        var now = clock.Elapsed.TotalSeconds;
        while(otherClimaxAsked.TryDequeue(out var asked)) {
            if(!ObjectAlive(asked.Actor)) continue;   // (gone since they were asked for)
            // (someone not in a DPS with you: seen only if you're close - and what's left of their last shrinks)
            var me0 = SelfActor()?.Address ?? 0;
            var withYou = LocalOne(asked.Actor) || dpsSpeeds.Group().Contains(asked.Actor) || cumGroup.Has(asked.Actor) ||
                (me0 != 0 && cumAim.AimedAt(asked.Actor, me0));   // (in your group; or aimed at you: you're shown it)
            if(withYou) keptFluid.ComesWithYou(asked.Actor);
            else {
                if(me0 == 0) continue;   // (nobody of yours here - GPose without your copy: they're near nobody)
                if(!Root(me0, out var meAt0, out _, out _) || !Root(asked.Actor, out var themAt0, out _, out _) || Vector3.Distance(meAt0, themAt0) > ForeignSeen) continue;
                keptFluid.ComesApart(asked.Actor, now);
            }
            otherClimaxes.RemoveAll(o => o.Actor == asked.Actor);
            otherClimaxes.Add(new OtherClimax { Actor = asked.Actor, At = now, Inside = asked.Inside });
            shots.ClimaxStarted(now, mine: false);
        }
        if(now > shots.Until) return;
        if(!config.Enabled || SelfLalafell || SelfActor() is not { } self) return;
        var me = self.Address;
        var t = now - climaxAt;
        // the throbs: the shaft tipped up a little at each, the stronger ones more (yours - and anyone else's coming)
        if(t < ClimaxLength) ThrobShaft(me, t);
        foreach(var o in otherClimaxes) if(now - o.At < ClimaxLength && ObjectAlive(o.Actor)) ThrobShaft(o.Actor, now - o.At);
    }

    private void AddComing(List<nint> list) {
        foreach(var o in otherClimaxes) if(!list.Contains(o.Actor)) list.Add(o.Actor);
    }

    private bool ShotTip(nint from, nint me, out Vector3 at, out Vector3 dir) {
        bool ok;
        at = default; dir = Vector3.UnitZ;
        if(from == me) ok = PenisTipWorld(me, true, out at, out dir);
        else if(ObjectAlive(from) && (TipSettingsOf(from) != null || measuredTips.At(from, null, out _))) ok = PenisTipWorld(from, true, out at, out dir);   // (theirs, as they set it up)
        else {
            ok = ObjectAlive(from) && PenisTipWorld(from, true, out at, out dir, bare: true);
            if(ok) at += dir * 0.012f;   // (just past the shaft's last joint: the tip)
        }
        if(!ok) { at = default; dir = Vector3.UnitZ; }
        return ok;
    }

    /// <summary>Whoever came, or has some of it on them, gone from the game: what's theirs dropped - their body isn't
    /// there to read any more.</summary>
    private void ForgetGoneFluid() {
        using var lent1 = Spare.Set(out HashSet<nint> here);
        foreach(var obj in Objects) here.Add(obj.Address);
        for(var i = otherClimaxes.Count - 1; i >= 0; i--) if(!here.Contains(otherClimaxes[i].Actor)) otherClimaxes.RemoveAt(i);
        shots.ForgetGoneFluid(here);
    }

    /// <summary>Emit and simulate from the finished pose.</summary>
    private void ApplyClimax() {
        var (now, dt) = shots.BeginFrame();
        if(climaxRestart || now <= shots.Until) ForgetGoneFluid();
        if(climaxRestart) {
            climaxRestart = false;
            shots.Restart();
        }
        if(now > shots.Until) { shotHits.ShotsOver(); return; }
        if(!config.Enabled || SelfLalafell || SelfActor() is not { } self) { shotHits.ShotsOver(); return; }
        var me = self.Address;
        var t = now - climaxAt;
        var shotTargets = shots.ShotTargets();   // (this frame's - worked out once, the strands' too)
        shotHits.ShotsAt(shotTargets);
        // (the skin worked out again for this frame - the jiggle and the rest have moved the bodies since the hands looked)
        foreach(var target in shotTargets) skinNow.Forget(target);
        // the shots: at each throb, a strand - pieces one right after another, the first fastest, each a little slower so
        // it draws out long as it flies, thicker and thinner along it - and a few loose drops
        if(climaxInside) climaxPulseNext = ClimaxPulses.Length;   // (in a hole: nothing comes out - it stays in there)
        if(t < ClimaxLength && climaxPulseNext < ClimaxPulses.Length && t >= ClimaxPulses[climaxPulseNext]) { shots.Emit(me, climaxPulseNext, now); climaxPulseNext++; }
        // (anyone else coming - a pair's, your copy: their shots out of their own tips, here)
        foreach(var o in otherClimaxes) {
            var ot = now - o.At;
            if(o.Inside) o.PulseNext = ClimaxPulses.Length;
            if(ot < ClimaxLength && o.PulseNext < ClimaxPulses.Length && ot >= ClimaxPulses[o.PulseNext] && ObjectAlive(o.Actor)) { shots.Emit(o.Actor, o.PulseNext, now); o.PulseNext++; }
        }
        for(var i = otherClimaxes.Count - 1; i >= 0; i--) if(now - otherClimaxes[i].At > ClimaxLength + 1) otherClimaxes.RemoveAt(i);
        shots.ReleaseDrops(me, now);
        // the strands a frame on (their points out of the tip as they're due - where the tip is now)
        PenisTipWorld(me, true, out _, out _);   // (from the climax's start on, not only once something's shot: it notes where the end is posed, for TipDrawn.cs)
        shots.Step(me, now, dt, shotTargets);
        shots.Draw(me, now, coming: t < ClimaxLength || otherClimaxes.Count > 0);
    }

    // (each throb's load runs up the shaft: a bulge from the root to the tip, there just as the shot comes out)
    private const float ThrobTravel = 0.3f;   // (seconds from root to tip - the pulses are 0.6 s apart at the least)
    private const float ThrobWidth = 0.24f;   // (the bulge's length, as a share of the shaft)
    private const float ThrobBulge = 0.16f;   // (how much thicker the strongest throb makes the shaft where the bulge is)

    /// <summary>A shaft throbbing (t: seconds into its climax): at each throb the balls draw in, a bulge runs up the shaft
    /// to its tip, and the shaft kicks up a little as it shoots.</summary>
    private unsafe void ThrobShaft(nint actor, double t) {
        if(PenisZone >= 0 && ZoneDef.All[PenisZone].Chains is { Length: > 0 } chains) {
            var lift = 0f;
            var balls = 0f;
            var front = float.NaN;   // (where this throb's bulge is: 0 the root, 1 the tip)
            var load = 0f;
            for(var i = 0; i < ClimaxPulses.Length; i++) {
                var x = (float)(t - ClimaxPulses[i] + 0.05);
                if(x is > 0f and < 0.32f) lift += MathF.Sin(MathF.PI * x / 0.32f) * ClimaxPulseStrength[i];
                var b = (float)(t - ClimaxPulses[i]) + ThrobTravel + 0.12f;   // (the balls: just before the bulge leaves the root)
                if(b is > 0f and < 0.3f) balls += MathF.Sin(MathF.PI * b / 0.3f) * ClimaxPulseStrength[i];
                var f = 1f + (float)(t - ClimaxPulses[i]) / ThrobTravel;
                if(f is > -0.3f and < 1.3f) { front = f; load = ClimaxPulseStrength[i]; }
            }
            var pose = Pose(actor, out _);
            if((lift > 0.001f || balls > 0.001f || load > 0f) && pose != null && pose->ModelInSync != 0) {
                var body = HandBody(actor);
                climaxMoved.Add(actor);
                foreach(var chain in chains) {
                    var b0 = BoneIndex(body, pose, chain[0]);
                    var b1 = BoneIndex(body, pose, chain[^1]);
                    if(b0 < 0 || b1 < 0 || !Read(pose, b0, out var baseAt, out _) || !Read(pose, b1, out var endAt, out _)) continue;
                    var along = SafeNormal(endAt - baseAt, Vector3.UnitZ);
                    var axis = Vector3.Cross(along, Vector3.UnitY);
                    if(axis.LengthSquared() < 1e-6f) continue;
                    if(lift > 0.001f) {
                        climaxTouched.Clear();
                        var pulse = 10f * MathF.PI / 180f * MathF.Min(lift, 1.2f);
                        var room = MathF.Acos(Math.Clamp(along.Y, -1, 1));
                        RotateSubtree(body, pose, b0, baseAt, Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.Min(pulse, room)), climaxTouched);
                    }
                    if(load > 0f) BulgeShaft(body, pose, chain, front, load);
                    break;
                }
                // (the balls: drawn in as the load leaves them)
                ScaleBalls(body, pose, 1f - 0.1f * MathF.Min(balls, 1.2f));
            }
        }
    }

    /// <summary>The bulge of a throb's load at <paramref name="front"/> along the shaft (0 the root, 1 the tip): the bones
    /// near it thicker across the shaft - not longer, so the shaft keeps its length while the bulge runs up it.</summary>
    internal static unsafe void BulgeShaft(Body body, hkaPose* pose, string[] chain, float front, float load) {
        var n = chain.Length;
        if(n < 2) return;
        Span<nint> bones = stackalloc nint[n];
        for(var k = 0; k < n; k++) {
            var bone = BoneAt(pose, BoneIndex(body, pose, chain[k]), hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return;
            bones[k] = (nint)bone;
        }
        for(var k = 0; k < n; k++) {
            var d = (k / (float)(n - 1) - front) / ThrobWidth;
            var bump = ThrobBulge * MathF.Min(load, 1.2f) * MathF.Exp(-d * d);
            if(bump < 0.002f) continue;
            var bone = (hkQsTransformf*)bones[k];
            // (the shaft's way at this bone, in the bone's own axes: its scale is taken there)
            var from = k < n - 1 ? bone : (hkQsTransformf*)bones[k - 1];
            var to = k < n - 1 ? (hkQsTransformf*)bones[k + 1] : bone;
            var way = ToVector(to->Translation) - ToVector(from->Translation);
            if(way.LengthSquared() < 1e-10f) continue;
            var turn = new Quaternion(bone->Rotation.X, bone->Rotation.Y, bone->Rotation.Z, bone->Rotation.W);
            var local = Vector3.Transform(Vector3.Normalize(way), Quaternion.Inverse(Quaternion.Normalize(turn)));
            if(!float.IsFinite(local.X + local.Y + local.Z)) continue;
            bone->Scale.X *= 1f + bump * (1f - local.X * local.X);
            bone->Scale.Y *= 1f + bump * (1f - local.Y * local.Y);
            bone->Scale.Z *= 1f + bump * (1f - local.Z * local.Z);
        }
    }
}
