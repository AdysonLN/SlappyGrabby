using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

// Grab Tits (the DPS row's Tits: Grab Tits / Titjob): both your hands on a pair of breasts - your target's (a pair, your
// test copy, an NPC), or your own with nobody targeted - playing with them: squeezing, rolling them round, pulling them
// out, lifting and letting them bounce - one of those, or each in turn (picked on its row in the DPS window). Grabs like any other: the pulls go to
// your pairs with your hands, and theirs need Touch on for you, as any grab does.
internal sealed class GrabTits(Settings config, ActorSettings actorSettings, Scene scene, Holds holds, BreastShape shape, HandGrips grips, HandGrabs handGrabs, Springs springs,
    PropDoings propDoings, Jets jets, Climaxes climaxes, Sequence sequence, GrabbedBreasts grabbed, Names names, DpsActors dpsActors,
    Dictionary<string, RemotePlayer> remotes, Dictionary<string, nint> byIdent,
    GrabTits.People people, GrabTits.Permissions consents, Action Save, Func<bool> notHere, Func<bool> IsDev) {
    internal sealed record People(Func<nint, RemotePlayer?> RemoteFor, Func<nint, string> IdentOf, Func<nint, string> NameOf, Func<nint, bool> PlayerRefused);
    internal sealed record Permissions(Func<nint, bool> TouchRefused, Func<RemotePlayer, bool> DpsOkFrom, Func<string, bool> PairTouchAllowed);

    private nint grabTitsOf;          // whose breasts (0: not grabbing)
    private double grabTitsAt;        // (when it started - the motions' clock)
    private bool grabTitsPlaced;      // (both hands have been on them - one gone since: over)
    private double grabTitsT, grabTitsLast = -1;
    private readonly bool[] grabTitsHad = new bool[2];   // (each hand: on them for Grab Tits since)   // (the motions' own clock - run at the speed set - and when it was last moved on)

    internal bool GrabbingTits => grabTitsOf != 0;
    internal bool GrabbingAnother => GrabbingTits && grabTitsOf != (SelfActor()?.Address ?? 0);
    internal bool GrabTitsCanClimax => !DrawnLalafell(grabTitsOf) && climaxes.Of(grabTitsOf).SoloT < 0 && GrabTitsHeartT < 0;

    // (what the hands do - the DPS window's row picks it: one, or each in turn)
    internal static readonly string[] GrabTitsModeNames = { "Cycle", "Squeeze", "Rotate", "Pull", "Bounce" };
    private int grabTitsModeWas;        // (the one before a change - eased out of)
    private double grabTitsModeAt = -10;

    internal void SetGrabTitsMode(int mode) {
        mode = Math.Clamp(mode, 0, GrabTitsModeNames.Length - 1);
        if(mode == config.GrabTitsMode) return;
        grabTitsModeWas = config.GrabTitsMode;
        grabTitsModeAt = clock.Elapsed.TotalSeconds;
        config.GrabTitsMode = mode;
        Save();
    }

    /// <summary>(The DPS window's row) whose they are.</summary>
    internal string GrabTitsWho => grabTitsOf == (SelfActor()?.Address ?? 0) ? "You, on yourself" : $"You  →  {dpsActors.ShownNameOf(grabTitsOf)}";

    /// <summary>Grab Tits pressed: your target's (yours, nobody targeted) - pressed again: let go.</summary>
    internal void ToggleGrabTits() {
        if(grabTitsOf != 0) { StopGrabTits("let go."); return; }
        if(Objects.LocalPlayer is not { } self || SelfActor() is not { } me) return;
        if(!config.Enabled || !config.UseHands || SelfLalafell || notHere() || Client.IsGPosing) { Say("[Slappy & Grabby] not now."); return; }
        if(!config.DpsOn) { config.DpsOn = true; Save(); }   // (used: on)
        var target = Targets.Target?.Address ?? 0;
        var who = target == 0 || target == self.Address || target == me.Address ? me.Address : target;
        // (both your hands on someone's breasts already - a group grab: those, as they are - and where they are kept for next time)
        if(GrabTitsAdopt(out var held)) {
            grabTitsOf = held;
            grabTitsAt = clock.Elapsed.TotalSeconds;
            grabTitsT = 0; grabTitsLast = -1;
            grabTitsPlaced = true;
            Log.Event("grab tits", $"took over your grab on {names.Who(held)}");
            return;
        }
        if(who != me.Address) {
            Dalamud.Game.ClientState.Objects.Types.IGameObject? obj = null;
            foreach(var o in Objects) if(o.Address == who) { obj = o; break; }
            if(obj is not Dalamud.Game.ClientState.Objects.Types.ICharacter) { Say("[Slappy & Grabby] target someone first - or nobody, for your own."); return; }
            if(obj is Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter && people.PlayerRefused(who)) { Say("[Slappy & Grabby] only your pairs (and your test copy)."); return; }
        }
        if(LalaGuard(who)) return;
        if(consents.TouchRefused(who)) { Say($"[Slappy & Grabby] {people.NameOf(who)} has Touch off for you - no hand of yours lands on them."); return; }
        // (your own, between them for a titjob: that first)
        if(who == me.Address && scene.Dps.Takes(who, DpsTits)) { Say("[Slappy & Grabby] your breasts are busy with a titjob."); return; }
        if(BreastShape.GrabTitsZone(0) < 0 || !grips.TargetFor(who, BreastShape.GrabTitsZone(0), out _) || !grips.TargetFor(who, BreastShape.GrabTitsZone(1), out _)) {
            Say($"[Slappy & Grabby] {(who == me.Address ? "your" : people.NameOf(who) + "'s")} breasts can't be found (their body needs breast bones).");
            return;
        }
        grabTitsOf = who;
        grabTitsAt = clock.Elapsed.TotalSeconds;
        grabTitsT = 0; grabTitsLast = -1;
        grabTitsPlaced = false;
        Log.Event("grab tits", $"on {names.Who(who)}");
    }

    /// <summary>Both your hands on one pair of breasts by a grab of your own: they're Grab Tits' now - and the spot the
    /// left breast's hand is on kept (your settings), for Grab Tits to land on from now on.</summary>
    private bool GrabTitsAdopt(out nint who) {
        who = 0;
        var hands = holds.ActingNow.Hands;
        int zoneL = BreastShape.GrabTitsZone(0), zoneR = BreastShape.GrabTitsZone(1);
        if(zoneL < 0 || hands[0] is not { Releasing: false, Away: false, Titjob: false } a || hands[1] is not { Releasing: false, Away: false, Titjob: false } b) return false;
        if(a.Actor != b.Actor || !((a.Zone == zoneL && b.Zone == zoneR) || (a.Zone == zoneR && b.Zone == zoneL)) || DrawnLalafell(a.Actor)) return false;
        who = a.Actor;
        a.Fondle = b.Fondle = true;
        grabTitsHad[0] = grabTitsHad[1] = true;
        var onLeft = a.Zone == zoneL ? a : b;
        // (the dev's: where that hand is kept - the spot, and off the middle of that breast's skin - to build the default from)
        if(IsDev() && onLeft.Spot.ClickedCloud is { } cloud && onLeft.Spot.ClickedVertex >= 0 && onLeft.Spot.ClickedVertex < cloud.Vertices.Count) {
            var spot = cloud.Vertices[onLeft.Spot.ClickedVertex].Rest;
            var sum = Vector3.Zero;
            var count = 0;
            foreach(var v in cloud.Vertices) if(v.Kind == ZoneKind.Breasts && v.Rest.X > 0.02f) { sum += v.Rest; count++; }
            config.GrabTitsSpot = spot;
            config.GrabTitsSpotOff = count > 0 ? spot - sum / count : Vector3.Zero;
            config.GrabTitsSpotSet = true;
            Save();
        }
        return true;
    }

    internal void StopGrabTits(string? why = null) {
        foreach(var hold in holds.ActingNow.Hands) if(hold is { Fondle: true, Releasing: false }) hold.LetGo(HandRelease.GrabEnded);
        if(grabTitsOf != 0 && why != null && LoggingOn) Log.Trace("grab tits", $"{new OurText(why)}");
        grabTitsOf = 0;
        grabTitsPlaced = false;
        grabTitsHad[0] = grabTitsHad[1] = false;
    }

    /// <summary>The hands' pace while the one they're on comes: a little quicker as it builds, slow after.</summary>
    private float GrabTitsClimaxPace(nint on) {
        var pace = climaxes.SoloStrokeSpeed(on);
        return pace > 1f ? 1f + (pace - 1f) * 0.55f : pace;
    }

    /// <summary>(Every frame, UI) the hands on them, and what they're doing now.</summary>
    private void UpdateGrabTits() {
        if(grabTitsOf == 0) return;
        var me = SelfActor()?.Address ?? 0;
        var who = grabTitsOf;
        if(me == 0 || !config.Enabled || !config.UseHands || !config.DpsOn || SelfLalafell || Client.IsGPosing || !ObjectAlive(who) || DrawnLalafell(who) ||
           (who == me && scene.Dps.Takes(me, DpsTits))) {
            StopGrabTits("over.");
            return;
        }
        var now = clock.Elapsed.TotalSeconds;
        // (the motions' clock: on at the speed set - changed meanwhile, on from where it is, no jump)
        if(grabTitsLast >= 0) grabTitsT += Math.Clamp(now - grabTitsLast, 0, 0.25) * Math.Clamp(config.GrabTitsSpeed, 0.25f, 3f) * GrabTitsClimaxPace(grabTitsOf);
        grabTitsLast = now;
        int zoneL = BreastShape.GrabTitsZone(0), zoneR = BreastShape.GrabTitsZone(1);
        if(zoneL < 0 || zoneR < 0 || !grips.TargetFor(who, zoneL, out var targetL) || !grips.TargetFor(who, zoneR, out var targetR)) return;
        var hands = holds.ActingNow.Hands;
        HandHold? Fondling(int zone) {
            foreach(var h in hands) if(h is { Fondle: true, Releasing: false } && h.Actor == who && h.Zone == zone) return h;
            return null;
        }
        // (each hand: on them, let go of - over -, busy with something else - the other one alone, or free)
        var onIt = new bool[2];
        var busy = new bool[2];
        for(var side = 0; side < 2; side++) {
            onIt[side] = hands[side] is { Fondle: true, Releasing: false } mine && mine.Actor == who;
            if(!onIt[side] && grabTitsHad[side]) {
                // (let go of by you - the x, let go of everything: over; taken for something else: the other goes on)
                if(hands[side] is not { Releasing: false }) { StopGrabTits("a hand was taken off."); return; }
                grabTitsHad[side] = false;
            }
            busy[side] = !onIt[side] && (hands[side] is { Releasing: false } || propDoings.RpHandFull(side));
        }
        if(busy[0] && busy[1] && !onIt[0] && !onIt[1]) {
            // (both hands busy: placed before - over; not yet - waited for)
            if(grabTitsPlaced) { StopGrabTits("both hands are busy."); return; }
            return;
        }
        // (the breast each hand takes: your own - the left hand the left one; someone facing you - the other way round)
        int BreastOf(int side) => who == me ? side : 1 - side;
        if(!onIt[0] && !onIt[1] && !busy[0] && !busy[1]) {
            // both hands free: taken as a group grab by the mouse would - the same hands, landing the same way
            // (the skin point the first lands on: the front of that breast - the other's the same, mirrored; none yet: a moment more)
            var found = shape.GrabTitsFrontVertex(who, 0, out _, out var vertex);
            if(!found && now - grabTitsAt < 3) return;
            if(!handGrabs.TryStartHands(targetL, targetR, null, found ? vertex : -1)) {
                if(now - grabTitsAt > 0.5) { Say($"[Slappy & Grabby] {(who == me ? "your" : people.NameOf(who) + "'s")} breasts are out of reach."); StopGrabTits("out of reach."); }
                return;
            }
            for(var side = 0; side < 2; side++)
                if(hands[side] is { Releasing: false } h && h.Actor == who && (h.Zone == zoneL || h.Zone == zoneR)) { h.Fondle = true; grabTitsHad[side] = true; }
        } else {
            // one hand busy (stroking, a leash, a hand held, another grab): the free one takes the breast on its side
            for(var side = 0; side < 2; side++) {
                if(onIt[side] || busy[side]) continue;
                var breast = BreastOf(side);
                var found = shape.GrabTitsFrontVertex(who, 0, out var cloud, out var vertex);
                if(!found && now - grabTitsAt < 3) continue;
                if(found && breast == 1 && cloud != null) vertex = MirroredVertex(cloud, vertex);
                if(!handGrabs.TryStartHands(breast == 0 ? targetL : targetR, null, side, vertex)) {
                    if(now - grabTitsAt > 0.5 && !grabTitsPlaced) { Say($"[Slappy & Grabby] {(who == me ? "your" : people.NameOf(who) + "'s")} breasts are out of reach."); StopGrabTits("out of reach."); return; }
                    continue;
                }
                if(hands[side] is { Releasing: false } h && h.Actor == who) { h.Fondle = true; grabTitsHad[side] = true; }
            }
        }
        var placed = 0;
        for(var breast = 0; breast < 2; breast++) {
            var zone = breast == 0 ? zoneL : zoneR;
            var t = breast == 0 ? targetL : targetR;
            if(Fondling(zone) is not { } hold) continue;
            placed++;
            if(hold.Away) continue;
            // what the hand does to it now (model space: X the body's left, Y up; out: the way the breast faces)
            var (pull, squeeze) = GrabTitsNow(now, breast, SafeNormal(t.Outward, Vector3.UnitZ));
            var spring = springs.Of(BodyFor(who), zone);
            // (a grab gives a breast only about 0.43 of the pull asked: asked for more, so it really moves)
            var (offset, turn) = GrabRules.GrabTargets(spring.Zone, pull * 2.3f, t.Outward, t.SpinAxis, t.Size, GrabMath.Strength(config) * MathF.Max(config.PullLimit, 3f), t.Lever);
            spring.Hold(offset, turn, -spring.Zone.Squeeze * GrabMath.Strength(config) * config.GrabSqueeze * squeeze);
        }
        if(placed > 0) grabTitsPlaced = true;
    }

    /// <summary>The pull and squeeze now, in the mode picked - just changed: eased over from the one before.</summary>
    private (Vector3 Pull, float Squeeze) GrabTitsNow(double now, int breast, Vector3 outward) {
        var t = grabTitsT;
        var mode = Math.Clamp(config.GrabTitsMode, 0, GrabTitsModeNames.Length - 1);
        var wanted = GrabTitsInMode(mode, t, breast, outward);
        var since = now - grabTitsModeAt;
        if(since >= 0.6) return wanted;
        var was = GrabTitsInMode(Math.Clamp(grabTitsModeWas, 0, GrabTitsModeNames.Length - 1), t, breast, outward);
        var k = SmoothStep((float)Math.Clamp(since / 0.6, 0, 1));
        return (Vector3.Lerp(was.Pull, wanted.Pull, k), was.Squeeze + (wanted.Squeeze - was.Squeeze) * k);
    }

    internal static (Vector3 Pull, float Squeeze) GrabTitsInMode(int mode, double t, int breast, Vector3 outward) =>
        mode == 0 ? GrabTitsMotion(t, breast, outward) : GrabTitsOne(mode - 1, t, breast, outward);

    // (each motion this long - one whole squeeze - eased into the next over the last part of it)
    private const double GrabTitsMotionFor = 5.5, GrabTitsBlend = 0.7;

    /// <summary>Cycle: the motions in turn - squeezed, rolled round, pulled out, lifted and let bounce.</summary>
    internal static (Vector3 Pull, float Squeeze) GrabTitsMotion(double t, int breast, Vector3 outward) {
        var index = (int)(t / GrabTitsMotionFor);
        var into = t - index * GrabTitsMotionFor;
        var now = GrabTitsOne(index % 4, into, breast, outward);
        if(into < GrabTitsMotionFor - GrabTitsBlend) return now;
        var next = GrabTitsOne((index + 1) % 4, into - GrabTitsMotionFor, breast, outward);
        var k = SmoothStep((float)((into - (GrabTitsMotionFor - GrabTitsBlend)) / GrabTitsBlend));
        return (Vector3.Lerp(now.Pull, next.Pull, k), now.Squeeze + (next.Squeeze - now.Squeeze) * k);
    }

    /// <summary>One motion's pull on a breast (m, model space) and how hard it's squeezed (1: a grab's) this far in.</summary>
    internal static (Vector3 Pull, float Squeeze) GrabTitsOne(int motion, double t, int breast, Vector3 outward) {
        var mirror = breast == 0 ? 1f : -1f;   // (the left one's +X is away from the other)
        var tau = 2 * Math.PI;
        switch(motion) {
            case 0: {   // squeezed: slowly in, held - moved about a little meanwhile - let back, a rest; again
                const double period = 5.5;
                var u = ((t % period) + period) % period;
                var held = u < 1.1 ? SmoothStep((float)(u / 1.1)) : u < 3.6 ? 1f : u < 4.7 ? 1f - SmoothStep((float)((u - 3.6) / 1.1)) : 0f;
                var about = new Vector3(mirror * (float)Math.Cos(u * tau * 0.45), (float)Math.Sin(u * tau * 0.45), 0) * 0.0035f * held;
                return (-outward * 0.007f * held + new Vector3(-mirror * 0.006f * held, 0, 0) + about, 0.5f + 1.5f * held);
            }
            case 1: {   // rolled round: each in circles, the two opposite ways
                var a = t * tau * 0.9;
                return (new Vector3(mirror * 0.016f * (float)Math.Cos(a), 0.016f * (float)Math.Sin(a), 0) + outward * 0.003f, 1.0f);
            }
            case 2: {   // pulled: straight out the way it faces and let back - one, then the other
                var pull = 0.5f - 0.5f * (float)Math.Cos(t * tau * 0.5 + (breast == 0 ? 0 : Math.PI));
                pull = SmoothStep(pull);
                return (outward * 0.04f * pull, 0.9f + 0.5f * pull);
            }
            default: {   // lifted and let bounce
                var lift = (float)Math.Sin(t * tau * 1.4);
                return (new Vector3(0, 0.018f * lift, 0) + outward * 0.004f * MathF.Abs(lift), 0.7f);
            }
        }
    }

    // ---------------------------------------------------------------- everyone's: whose hands on whose, faces, moans, milk, coming

    private int grabTitsClimaxCount;      // (the heart pressed while your hands are on a pair's: counted, sent - they come)
    private readonly List<(nint On, double At)> grabTitsComeDue = new();   // (one of yours here - a copy, an NPC: coming then)

    /// <summary>Sent with your hands: whose breasts yours are on by Grab Tits ("self": your own) - and the times you've
    /// pressed the heart for them since.</summary>
    internal string GrabTitsState() {
        if(grabTitsOf == 0 || SelfActor() is not { } me) return string.Empty;
        var to = grabTitsOf == me.Address ? "self" : people.IdentOf(grabTitsOf);
        return to.Length == 0 ? string.Empty : $",\"gt\":[\"{to}\",{grabTitsClimaxCount}]";
    }

    internal static void ReceiveGrabTits(RemotePlayer remote, System.Text.Json.JsonElement d) {
        if(d.TryGetProperty("gt", out var g) && g.ValueKind == System.Text.Json.JsonValueKind.Array && g.GetArrayLength() == 2 &&
           g[0].ValueKind == System.Text.Json.JsonValueKind.String && g[0].GetString() is { Length: > 0 and < 80 } to && g[1].NumInt32(out var count)) {
            remote.Breasts.GrabTitsTo = to;
            // (the heart pressed for them since we last heard: the first heard isn't one)
            if(remote.Breasts.GrabTitsClimaxSeen >= 0 && count != remote.Breasts.GrabTitsClimaxSeen) remote.Breasts.GrabTitsClimaxNew = true;
            remote.Breasts.GrabTitsClimaxSeen = count;
        } else { remote.Breasts.GrabTitsTo = null; remote.Breasts.GrabTitsClimaxSeen = -1; }
    }

    /// <summary>(Every frame, UI) who's at it: yours and your pairs' - and a pair's heart for you: you come.</summary>
    internal void UpdateGrabTitsEveryone() {
        UpdateGrabTits();
        var me = SelfActor()?.Address ?? 0;
        var list = new List<(nint, nint)>();
        // (their Touch off for you since, or passed out: over)
        if(grabTitsOf != 0 && (consents.TouchRefused(grabTitsOf) || PassedOut.Is(grabTitsOf))) StopGrabTits(consents.TouchRefused(grabTitsOf) ? "they've turned Touch off for you." : "they've passed out.");
        if(grabTitsOf != 0 && me != 0 && (grabTitsHad[0] || grabTitsHad[1])) list.Add((me, grabTitsOf));
        foreach(var remote in remotes.Values) remote.Consent.DpsOkNow = consents.DpsOkFrom(remote);   // (for the bone update: milking by hand)
        var dpsOn = config.Enabled && config.DpsOn;
        foreach(var remote in remotes.Values) {
            // (a heart pressed while it can't do anything here: not kept for later)
            var heart = remote.Breasts.GrabTitsClimaxNew;
            remote.Breasts.GrabTitsClimaxNew = false;
            if(!dpsOn || remote.Owner == 0 || remote.Breasts.GrabTitsTo is not { } to) continue;
            var on = to == "self" ? remote.Owner : byIdent.TryGetValue(to, out var found) ? found : 0;
            if(on == 0 || DrawnLalafell(on)) continue;
            // (on you with their Touch not allowed: not on you at all - as their grabs aren't, RemoteHands.cs)
            if(on == me && !consents.PairTouchAllowed(remote.Uid)) continue;
            if(PassedOut.Is(on) || (on != me && on != remote.Owner && people.RemoteFor(on) is { } touched && people.IdentOf(remote.Owner) is { Length: > 0 } by && touched.Consent.Refuses(by))) continue;
            list.Add((remote.Owner, on));
            // (their heart pressed for you, their hands on yours: you come - built up to, as on your own)
            if(heart) {
                // (only with DPS allowed with them - else nothing: grabbing isn't consent to that)
                if(on == me && !climaxes.SoloSeqOn && consents.DpsOkFrom(remote)) climaxes.StartSolo(sequence.SequenceOn);
                else if(on == me) Log.Event("grab tits", $"{names.Who(remote.Owner)} pressed the heart - DPS not allowed with them: you don't come");
            }
        }
        grabbed.Publish(list.ToArray());
        // (one of yours here coming: now's the time)
        var now = clock.Elapsed.TotalSeconds;
        for(var i = grabTitsComeDue.Count - 1; i >= 0; i--) {
            if(now < grabTitsComeDue[i].At) continue;
            var on = grabTitsComeDue[i].On;
            grabTitsComeDue.RemoveAt(i);
            if(!ObjectAlive(on)) continue;
            if(jets.FluidActor(on) && actorSettings.Of(on).LactateOnClimax) jets.StartJet(on, milk: true);
        }
    }

    /// <summary>The heart pressed, your hands on someone else's breasts: they come - built up to, the hands quicker; milk
    /// with it if they have it on. A pair: sent (their game brings it on). Yours here (your copy, an NPC): here.</summary>
    private double grabTitsHeartAt = -100;   // (when the heart was last pressed for the one whose breasts your hands are on)
    /// <summary>The heart, your hands on someone else's breasts: how far through their climax since you pressed it, s - below 0: not.</summary>
    internal double GrabTitsHeartT { get { var t = clock.Elapsed.TotalSeconds - grabTitsHeartAt; return GrabbingTits && t >= 0 && t < SoloLength ? t : -1; } }

    internal bool GrabTitsClimax() {
        var me = SelfActor()?.Address ?? 0;
        var on = grabTitsOf;
        if(on == 0 || on == me || DrawnLalafell(on) || climaxes.Of(on).SoloT >= 0) return false;
        var now = clock.Elapsed.TotalSeconds;
        if(now - grabTitsHeartAt < SoloLength) return false;   // (theirs still going from the last press - a pair's too)
        grabTitsHeartAt = now;   // (the heart: beating, its ring running as they build up, the wait after - ClimaxHeart.cs)
        if(people.RemoteFor(on) != null) { grabTitsClimaxCount++; return true; }
        climaxes.StartSolo(on, now);
        grabTitsComeDue.Add((on, now + SoloBuild));
        return true;
    }
}

/// <summary>Publishes the active Grab Tits pairs from the UI thread for the bone update to read.</summary>
internal sealed class GrabbedBreasts {
    // (every Grab Tits going that this screen knows of - yours, your pairs': whose hands, on whose breasts - the UI's, read by the bone update)
    private volatile (nint From, nint On)[] grabTitsNow = Array.Empty<(nint, nint)>();
    internal ReadOnlySpan<(nint From, nint On)> BreastGrabs() => grabTitsNow;
    internal void Publish((nint From, nint On)[] now) => grabTitsNow = now;

    /// <summary>Someone's hands on these breasts by Grab Tits now (yours, or a pair's).</summary>
    internal bool GrabbedTitsNow(nint on) {
        if(on == 0) return false;
        foreach(var (_, o) in grabTitsNow) if(o == on) return true;
        return false;
    }
}

/// <summary>Measures breast centers, front grip vertices, and cleavage geometry, and tracks the lead pair per shaft for titjobs and Grab Tits.</summary>
internal sealed partial class BreastShape {
    // (where the left breast's hand lands as it comes: from a group grab by hand - the skin's rest pose, on the body it
    // was taken on; a body shaped otherwise - no skin within 3 cm of it: the front of the breast instead)
    private static readonly Vector3 GrabTitsDefaultSpot = new(0.10564797f, 1.1794565f, 0.10756397f);

    /// <summary>The front of one breast on the skin (0 the left): its middle, the furthest forward - where a hand cups it.</summary>
    internal unsafe bool GrabTitsFrontVertex(nint actor, int breast, out SkinCloud? cloud, out int vertex) {
        vertex = -1;
        RequestSkin(actor);
        if(MeasuredFrontVertex(actor, breast, out cloud, out vertex)) return true;   // (measured: there - not the default spot below)
        if((cloud = Skin(actor)!) == null || !SkinPointsNow(actor, cloud, titsSkin, ZoneKind.Breasts, which: titsSkinVerts) || titsSkin.Count != titsSkinVerts.Count) return false;
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null) return false;
        var body = HandBody(actor);
        if(!Read(pose, BoneIndex(body, pose, "j_mune_l"), out var l, out _) || !Read(pose, BoneIndex(body, pose, "j_mune_r"), out var r, out _)) return false;
        var outward = SafeNormal((breast == 0 ? l : r) - (breast == 0 ? r : l), breast == 0 ? Vector3.UnitX : -Vector3.UnitX);
        var middle = (l + r) * 0.5f;
        // (its own skin: the points on its side of the middle line - their middle, left / right and up / down)
        var sum = Vector3.Zero;
        var count = 0;
        foreach(var p in titsSkin) if(Vector3.Dot(p.Model - middle, outward) > 0.02f) { sum += p.Model; count++; }
        if(count < 10) return false;
        var centre = sum / count;
        var best = float.MinValue;
        SkinVertex? pick = null;
        for(var i = 0; i < titsSkin.Count; i++) {
            var d = titsSkin[i].Model - centre;
            if(Vector3.Dot(titsSkin[i].Model - middle, outward) <= 0.02f) continue;
            // (as far forward as it goes - kept near its middle, side to side and up and down)
            var score = d.Z - 0.6f * MathF.Abs(Vector3.Dot(d, outward)) - 0.6f * MathF.Abs(d.Y - 0.015f);   // (a little above its middle: the palm over it, fingers up)
            if(score > best) { best = score; pick = titsSkinVerts[i]; }
        }
        // (the default spot: the skin point nearest it)
        if(breast == 0) {
            var nearest = 0.03f * 0.03f;
            for(var i = 0; i < titsSkinVerts.Count; i++) {
                var off = Vector3.DistanceSquared(titsSkinVerts[i].Rest, GrabTitsDefaultSpot);
                if(off < nearest) { nearest = off; pick = titsSkinVerts[i]; }
            }
        }
        if(pick != null) vertex = cloud.Vertices.IndexOf(pick);
        return vertex >= 0;
    }

    internal static int GrabTitsZone(int side) {
        for(var i = 0; i < ZoneDef.All.Length; i++)
            if(ZoneDef.All[i].Kind == ZoneKind.Breasts && GrabMath.SideOf(i) == side) return i;
        return -1;
    }
}
