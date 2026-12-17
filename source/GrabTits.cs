using System;
using System.Numerics;

namespace GrabbySlappy;

// Grab Tits (the DPS row's Tits: Grab Tits / Titjob): both your hands on a pair of breasts - your target's (a pair, your
// test copy, an NPC), or your own with nobody targeted - playing with them: squeezing, rolling them round, pulling them
// out, lifting and letting them bounce - one of those, or each in turn (picked on its row in the DPS window). Grabs like any other: the pulls go to
// your pairs with your hands, and theirs need Touch on for you, as any grab does.
public sealed partial class Plugin {
    private nint grabTitsOf;          // whose breasts (0: not grabbing)
    private double grabTitsAt;        // (when it started - the motions' clock)
    private bool grabTitsPlaced;      // (both hands have been on them - one gone since: over)

    internal bool GrabbingTits => grabTitsOf != 0;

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
    internal string GrabTitsWho => grabTitsOf == (SelfActor()?.Address ?? 0) ? "You, on yourself" : $"You  →  {ShownNameOf(grabTitsOf)}";

    /// <summary>Grab Tits pressed: your target's (yours, nobody targeted) - pressed again: let go.</summary>
    internal void ToggleGrabTits() {
        if(grabTitsOf != 0) { StopGrabTits("let go."); return; }
        if(Objects.LocalPlayer is not { } self || SelfActor() is not { } me) return;
        if(!config.Enabled || !config.UseHands || SelfLalafell || NoFollowHere || Client.IsGPosing) { Say("[Slappy & Grabby] not now."); return; }
        if(!config.DpsOn) { config.DpsOn = true; Save(); }   // (used: on)
        var target = Targets.Target?.Address ?? 0;
        var who = target == 0 || target == self.Address || target == me.Address ? me.Address : target;
        if(who != me.Address) {
            Dalamud.Game.ClientState.Objects.Types.IGameObject? obj = null;
            foreach(var o in Objects) if(o.Address == who) { obj = o; break; }
            if(obj is not Dalamud.Game.ClientState.Objects.Types.ICharacter) { Say("[Slappy & Grabby] target someone first - or nobody, for your own."); return; }
            if(obj is Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter && !IsPair(who) && !LocalOne(who) && !StrangersTest) { Say("[Slappy & Grabby] only your pairs (and your test copy)."); return; }
        }
        if(DrawnLalafell(who)) return;
        // (your own, between them for a titjob: that first)
        if(who == me.Address && Array.Exists(dpsNow, d => d.Which == DpsTits && d.On == who)) { Say("[Slappy & Grabby] your breasts are busy with a titjob."); return; }
        if(GrabTitsZone(0) < 0 || !TargetFor(who, GrabTitsZone(0), out _) || !TargetFor(who, GrabTitsZone(1), out _)) {
            Say($"[Slappy & Grabby] {(who == me.Address ? "your" : NameOf(who) + "'s")} breasts can't be found (their body needs breast bones).");
            return;
        }
        grabTitsOf = who;
        grabTitsAt = clock.Elapsed.TotalSeconds;
        grabTitsPlaced = false;
        if(LoggingOn) Log.Warning($"[grab tits] on {NameOf(who)}");
    }

    private void StopGrabTits(string? why = null) {
        foreach(var hold in hands) if(hold is { Fondle: true, Releasing: false }) { hold.Releasing = true; LetPartGo(hold); }
        if(grabTitsOf != 0 && why != null && LoggingOn) Log.Warning($"[grab tits] {why}");
        grabTitsOf = 0;
        grabTitsPlaced = false;
    }

    /// <summary>The front of one breast on the skin (0 the left): its middle, the furthest forward - where a hand cups it.</summary>
    private unsafe bool GrabTitsFrontVertex(nint actor, int breast, out SkinCloud? cloud, out int vertex) {
        vertex = -1;
        RequestSkin(actor);
        if(!skins.TryGetValue(actor, out cloud) || !cloud.Done || !SkinNow(actor, cloud, titsSkin, ZoneKind.Breasts, which: titsSkinVerts) || titsSkin.Count != titsSkinVerts.Count) return false;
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
            var score = d.Z - 0.6f * MathF.Abs(Vector3.Dot(d, outward)) - 0.6f * MathF.Abs(d.Y);
            if(score > best) { best = score; pick = titsSkinVerts[i]; }
        }
        if(pick != null) vertex = cloud.Vertices.IndexOf(pick);
        return vertex >= 0;
    }

    private static int GrabTitsZone(int side) {
        for(var i = 0; i < ZoneDef.All.Length; i++)
            if(ZoneDef.All[i].Kind == ZoneKind.Breasts && SideOf(i) == side) return i;
        return -1;
    }

    /// <summary>(Every frame, UI) the hands on them, and what they're doing now.</summary>
    private void UpdateGrabTits() {
        if(grabTitsOf == 0) return;
        var me = SelfActor()?.Address ?? 0;
        var who = grabTitsOf;
        if(me == 0 || !config.Enabled || !config.UseHands || !config.DpsOn || SelfLalafell || Client.IsGPosing || !ObjectAlive(who) || DrawnLalafell(who) ||
           (who == me && Array.Exists(dpsNow, d => d.Which == DpsTits && d.On == me))) {
            StopGrabTits("over.");
            return;
        }
        var own = who == me;
        var now = clock.Elapsed.TotalSeconds;
        var placed = 0;
        for(var breast = 0; breast < 2; breast++) {
            var zone = GrabTitsZone(breast);
            if(zone < 0 || !TargetFor(who, zone, out var t)) continue;
            // (your own: the left hand on the left one; someone facing you: their left one is on your right)
            var side = own ? breast : 1 - breast;
            var hold = hands[side];
            if(hold is not { Fondle: true, Releasing: false }) {
                // (a hand taken off them since - by the mouse, let go of everything: over)
                if(grabTitsPlaced) { StopGrabTits("a hand was taken off."); return; }
                // (busy with a titjob, a leash, in a hand DPS: waited for; a plain grab: let go of, for this)
                if(hold is { Releasing: false } && (hold.Titjob || hold.Leash || hold.Finger || hold.Stroking || ZoneDef.All[hold.Zone].Kind == ZoneKind.Hand)) continue;
                if(hold is { Releasing: false } busy) LetPartGo(busy);
                var outward = Vector3.Normalize(Vector3.Transform(t.Outward, t.RootRotation));
                if(!own && !HandReaches(me, side, t.Centre + outward * 0.03f, out _, out _)) {
                    if(now - grabTitsAt > 0.5) { Say($"[Slappy & Grabby] {NameOf(who)}'s breasts are out of reach."); StopGrabTits("out of reach."); }
                    return;
                }
                // (the skin point it lands on: the front of that breast, as a click there would - none yet: a moment more)
                var found = GrabTitsFrontVertex(who, breast, out var cloud, out var vertex);
                if(!found && now - grabTitsAt < 3) continue;
                hands[side] = hold = new HandHold {
                    Side = side, Actor = who, Zone = zone, SurfaceWorld = t.Centre, Fondle = true, OwnBody = own,
                    OutwardWorld = outward, HasTarget = true,
                    UpWorld = Vector3.Normalize(Vector3.Transform(t.BodyUp, t.RootRotation)),
                    Weight = hold?.Weight ?? 0, Size = t.Size,
                };
                if(found) { hold.ClickedVertex = vertex; hold.ClickedCloud = cloud; }
                StartGrip(hold, t.Centre);
            }
            placed++;
            if(hold.Away) continue;
            // what the hand does to it now (model space: X the body's left, Y up, Z out the front)
            var (pull, squeeze) = GrabTitsNow(now, breast);
            var spring = SpringFor(BodyFor(who), zone);
            spring.Held = true;
            // (a grab gives a breast only about 0.43 of the pull asked: asked for more, so it really moves)
            var (offset, turn) = GrabRules.GrabTargets(spring.Zone, pull * 2.3f, t.Outward, t.SpinAxis, t.Size, Strength * MathF.Max(config.PullLimit, 3f), t.Lever);
            spring.OffsetTarget = offset;
            spring.TurnTarget = turn;
            spring.BulgeTarget = -spring.Zone.Squeeze * Strength * config.GrabSqueeze * squeeze;
        }
        if(placed == 2) grabTitsPlaced = true;
    }

    /// <summary>The pull and squeeze now, in the mode picked - just changed: eased over from the one before.</summary>
    private (Vector3 Pull, float Squeeze) GrabTitsNow(double now, int breast) {
        var t = now - grabTitsAt;
        var mode = Math.Clamp(config.GrabTitsMode, 0, GrabTitsModeNames.Length - 1);
        var wanted = GrabTitsInMode(mode, t, breast);
        var since = now - grabTitsModeAt;
        if(since >= 0.6) return wanted;
        var was = GrabTitsInMode(Math.Clamp(grabTitsModeWas, 0, GrabTitsModeNames.Length - 1), t, breast);
        var k = SmoothStep((float)Math.Clamp(since / 0.6, 0, 1));
        return (Vector3.Lerp(was.Pull, wanted.Pull, k), was.Squeeze + (wanted.Squeeze - was.Squeeze) * k);
    }

    private static (Vector3 Pull, float Squeeze) GrabTitsInMode(int mode, double t, int breast) => mode == 0 ? GrabTitsMotion(t, breast) : GrabTitsOne(mode - 1, t, breast);

    // (each motion this long, eased into the next over the last part of it)
    private const double GrabTitsMotionFor = 3.2, GrabTitsBlend = 0.7;

    /// <summary>The pull on one breast (m, model space) and how hard it's squeezed (1: a grab's) this far in - the
    /// motions in turn: squeezing, rolling round, pulled out, lifted and let bounce.</summary>
    private static (Vector3 Pull, float Squeeze) GrabTitsMotion(double t, int breast) {
        var index = (int)(t / GrabTitsMotionFor);
        var into = t - index * GrabTitsMotionFor;
        var now = GrabTitsOne(index % 4, into, breast);
        if(into < GrabTitsMotionFor - GrabTitsBlend) return now;
        var next = GrabTitsOne((index + 1) % 4, into - GrabTitsMotionFor, breast);
        var k = SmoothStep((float)((into - (GrabTitsMotionFor - GrabTitsBlend)) / GrabTitsBlend));
        return (Vector3.Lerp(now.Pull, next.Pull, k), now.Squeeze + (next.Squeeze - now.Squeeze) * k);
    }

    private static (Vector3 Pull, float Squeeze) GrabTitsOne(int motion, double t, int breast) {
        var mirror = breast == 0 ? 1f : -1f;   // (toward the other one: the left one's +X is outward)
        var tau = 2 * Math.PI;
        switch(motion) {
            case 0: {   // squeezing: kneaded in pulses, pressed in a little and together
                var pulse = 0.5f + 0.5f * (float)Math.Sin(t * tau * 1.3);
                return (new Vector3(-mirror * 0.008f * pulse, 0, -0.006f * pulse), 0.8f + 1.1f * pulse);
            }
            case 1: {   // rolled round: each in circles, the two opposite ways
                var a = t * tau * 0.9;
                return (new Vector3(mirror * 0.016f * (float)Math.Cos(a), 0.016f * (float)Math.Sin(a), 0.003f), 1.0f);
            }
            case 2: {   // pulled out and let back, in turn
                var pull = 0.5f - 0.5f * (float)Math.Cos(t * tau * 0.75 + (breast == 0 ? 0 : Math.PI));
                return (new Vector3(mirror * 0.006f * pull, -0.004f * pull, 0.03f * pull), 0.9f + 0.4f * pull);
            }
            default: {   // lifted and let bounce
                var lift = (float)Math.Sin(t * tau * 1.4);
                return (new Vector3(0, 0.018f * lift, 0.004f * MathF.Abs(lift)), 0.7f);
            }
        }
    }
}
