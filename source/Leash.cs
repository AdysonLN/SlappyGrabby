using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using GameCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using Skeleton = FFXIVClientStructs.FFXIV.Client.Graphics.Render.Skeleton;

namespace GrabbySlappy;

// The leash (/slappy leash while holding hands): the hand you hold with holds a leash instead - the hand closes in a
// fist round the leash's handle, and the one you held walks behind you on it. The leash itself is the Slappy Leash
// minion mod (the Wind-Up Leviathan, rigged: j_leash_00 the clip .. j_leash_14 along the chain, j_leash_15 the handle):
// whoever of the two has it out, its bones are posed every frame - the clip at the leashed one's throat, the handle in
// the holder's fist, the chain hanging between them (a rope: gravity, the floor, its links' length).
internal sealed partial class LeashRopes(Settings config, Leashes leashes, LeashArms leashArms, LeashYanks leashYanks,
    Holds holds, Companions companions, LeashPoints leashPoints, SkinNow skinNow, PropModels propModels,
    StandIns standIns, StandInLooks standInLooks, Sounds soundPlayer, Perf perf, Func<nint, RemotePlayer?> RemoteFor,
    Func<nint, LeashTune> TuneFor) {

    internal const int LeashBones = 16;               // j_leash_00 .. j_leash_15 (15 the handle)
    private const float LeashLink = 0.0876f;          // between bone heads (metres, as modelled)
    private const float PlugEyeOut = 0.012f;          // the plug model: from its flange to its eye (bone 1's head)
    private const float RingEyeOut = 0.030f;          // the penis ring model: from its middle to its eye (bone 1's head)
    private const float ThinClipBack = 0.0417f;       // the thin chain's model: its clip starts this much further past its bone than the chain's
    private const float LeashGrip = 0.215f;           // from the handle bone's head (the ring) to the loop's far end (the old flat loop: 0.326)
    private const float LeashReelGrip = 0.1204f;      // a retractable's: from the handle bone's head to the D handle's grip

    private sealed class LeashRope {
        public readonly Vector3[] At = new Vector3[LeashBones], Was = new Vector3[LeashBones];
        public bool Started;
        public Rig? Rig;                              // (the minion's skeleton the bone indices are for)
        public readonly int[] Index = new int[LeashBones];
        public DateTime SeenAt;
        public readonly Vector3[] Before = new Vector3[LeashBones];   // (last frame's: how much the chain moves - its jingle)
        public float Motion;                          // (m/s, eased)
        public bool WasTight;
        public double NextJingle, TautAt;
        public Vector3 RingWay;                       // (the collar's ring: which way round the neck it's slid - their model space, flat)
        public string Type = string.Empty;            // (the leash's type it's laid out for)
    }

    private readonly Dictionary<(nint Holder, nint Leashed), LeashRope> ropes = new();

    // the ground under each chain: its ends written by the bone update, the ground along the line between them looked up
    // on the UI thread (the game's collision - not from the bone update), read back by the bone update
    private sealed class RopeGround {
        public Vector3 A, B;              // (the chain's ends, as last posed)
        public Vector3 SampledA, SampledB;
        public float[]? Samples;          // (the ground's height at RopeGroundSamples points from A to B)
        public float[]? Next;             // (...and the ones before those: written over for the next, while the bone update reads these)
        public DateTime SeenAt;
    }
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(nint, nint), RopeGround> ropeGrounds = ByAddress.Shared<(nint, nint), RopeGround>(k => k.Item1, k => k.Item2);
    private const int RopeGroundSamples = 9;

    /// <summary>The ground under a point of the chain: between the samples it's over (along the line between the ends).</summary>
    private static float GroundAlong(RopeGround ground, float[] samples, Vector3 p) {
        var ab = new Vector2(ground.SampledB.X - ground.SampledA.X, ground.SampledB.Z - ground.SampledA.Z);
        var ap = new Vector2(p.X - ground.SampledA.X, p.Z - ground.SampledA.Z);
        var t = ab.LengthSquared() > 1e-6f ? Math.Clamp(Vector2.Dot(ap, ab) / ab.LengthSquared(), 0, 1) : 0;
        var f = t * (samples.Length - 1);
        var i = Math.Min((int)f, samples.Length - 2);
        return samples[i] + (samples[i + 1] - samples[i]) * (f - i);
    }

    /// <summary>Every frame (UI): the ground under each chain looked up again - once its ends have moved a little.</summary>
    internal void UpdateRopeGrounds() {
        if(ropeGrounds.IsEmpty) return;
        var now = DateTime.UtcNow;
        using(perf.Time("leash: ground")) {
            foreach(var (key, ground) in ropeGrounds) {
                if((now - ground.SeenAt).TotalSeconds > 2) { ropeGrounds.TryRemove(key, out _); continue; }
                Vector3 a = ground.A, b = ground.B;
                if(ground.Samples != null && Vector3.Distance(a, ground.SampledA) < 0.03f && Vector3.Distance(b, ground.SampledB) < 0.03f) continue;
                var low = MathF.Min(a.Y, b.Y);
                var high = MathF.Max(a.Y, b.Y);
                var samples = ground.Next ?? new float[RopeGroundSamples];
                var fallback = low - 1.2f;
                for(var i = 0; i < samples.Length; i++) {
                    var spot = Vector3.Lerp(a, b, i / (float)(samples.Length - 1));
                    var found = FloorUnder(spot, low - 0.5f);
                    samples[i] = found is { } y && y <= high + 0.05f ? y : float.NaN;
                }
                // (no ground found at some: from their neighbours - or the old way, under the lower end)
                for(var i = 0; i < samples.Length; i++) {
                    if(!float.IsNaN(samples[i])) continue;
                    float? left = null, right = null;
                    for(var k = i - 1; k >= 0; k--) if(!float.IsNaN(samples[k])) { left = samples[k]; break; }
                    for(var k = i + 1; k < samples.Length; k++) if(!float.IsNaN(samples[k])) { right = samples[k]; break; }
                    samples[i] = left ?? right ?? fallback;
                }
                ground.SampledA = a;
                ground.SampledB = b;
                (ground.Next, ground.Samples) = (ground.Samples, samples);
            }
        }
    }
}

internal sealed partial class Leashes {
    /// <summary>How high this one's neck is standing (m): their skeleton's rest pose - race and height, not how they
    /// stand now. 0 if it can't be read.</summary>
    internal static unsafe float NeckHeight(nint actor) {
        var pose = Pose(actor, out _);
        if(pose == null || !Root(actor, out _, out _, out var rootScale)) return 0;
        var neck = BoneIndex(HandBody(actor), pose, "j_kubi");
        var reference = pose->Skeleton->ReferencePose;
        var parents = pose->Skeleton->ParentIndices;
        if(neck < 0 || neck >= reference.Length) return 0;
        var chain = new List<int>();
        for(var i = neck; i >= 0 && chain.Count < 64; i = parents[i]) chain.Add(i);
        Vector3 at = Vector3.Zero, scale = Vector3.One;
        var turn = Quaternion.Identity;
        for(var c = chain.Count - 1; c >= 0; c--) {
            var local = reference[chain[c]];
            at += Vector3.Transform(ToVector(local.Translation) * scale, turn);
            turn = Quaternion.Normalize(turn * new Quaternion(local.Rotation.X, local.Rotation.Y, local.Rotation.Z, local.Rotation.W));
            scale *= ToVector(local.Scale);
        }
        var height = at.Y * rootScale.Y;
        return float.IsFinite(height) && height >= 0.2f ? height : 0;
    }
}

internal sealed partial class LeashArms(Settings config, Leashes leashes, Holds holds, Scene scene, HandPoser handPoser,
    LeashPoints leashPoints, Func<nint, RemotePlayer?> RemoteFor, LeashArms.Bones bones) {
    internal sealed record Bones(Func<nint, int, bool> Lowered, Action<nint, HashSet<int>> NoteLowered,
        Func<Body, nint, int, hkQsTransformf, hkQsTransformf> StartLowered,
        Action<Body, nint, int, hkQsTransformf, hkQsTransformf, bool> RememberLowered,
        Func<Body, nint, int, hkQsTransformf, hkQsTransformf> StartAfterHands,
        Action<Body, nint, int, hkQsTransformf, hkQsTransformf, bool> RememberAfterHands);

    private readonly Dictionary<nint, float> carryWeight = ByAddress.Map<float>();   // (the carrying arms, eased in / out, per character)

    internal bool Cuffed(nint actor) => cuffs.ContainsKey(actor);
    internal bool Carrying(nint actor) => carryWeight.ContainsKey(actor);
    internal bool Fist(nint actor, int side) => leashFistPosed.ContainsKey((actor, side));
    internal bool Cancelled(nint actor) => leashCancelled.Contains(actor);
    internal bool ArmBusy(nint actor, int side) =>
        Cuffed(actor) || Carrying(actor) || Fist(actor, side) || frontArmWeight.GetValueOrDefault(actor) > 0;

    internal void Begin() {
        leashCancelled.Clear();
        leashFistPosed.Clear();
    }

    // ------------------------------------------------------------------ (test) the tall bending down to a small one's leash

    // Only while being clipped on: they bend down to the hand reaching for their throat (as it reaches), stay down a
    // moment once it's on, and straighten up again - not bent all the while they're on the leash.
    private sealed class LeashBendState {
        public float Weight, Amount, Hold;
        public Vector3 Toward;
        public nint Holder;
        public int Side;
        public bool Following;   // (this frame: following your hand's reach)
        public bool Rising;      // (clipped on without a reach - someone else's, or from holding hands: down and up again)
    }
    private readonly Dictionary<nint, LeashBendState> leashBends = ByAddress.Map<LeashBendState>();

    private LeashBendState? BendStateFor(nint leashed, nint holder, int side, string type) {
        if(!config.LeashBend || leashed == 0 || holder == 0) return null;
        if(!BendsFor(type)) return null;   // (only what goes on the throat - or the breasts: down to the hand)
        if(!leashBends.TryGetValue(leashed, out var state)) leashBends[leashed] = state = new LeashBendState();
        state.Holder = holder;
        state.Side = side;
        var taller = Leashes.NeckHeight(leashed) - Leashes.NeckHeight(holder);
        state.Amount = config.LeashBendAlways ? 1 : Math.Clamp(taller / Math.Max(config.LeashBendRange, 0.05f), 0, 1);
        return state;
    }

    /// <summary>(Bone update) your clip hand reaching for their throat: they bend toward it as far as it's got.</summary>
    private void BendWithReach(nint leashed, nint holder, int clipSide, float reach, nint crotchPicked) {
        if(crotchPicked == leashed) return;   // (clipped on lower down: no bending to it)
        if(BendStateFor(leashed, holder, clipSide, TypePart(leashes.CarrySkin)) is not { } state) return;
        state.Weight = MathF.Max(state.Weight, Math.Clamp(reach, 0, 1));
        state.Following = true;
        state.Rising = false;
        state.Hold = 0.35f;
    }

    /// <summary>The types the one clipped on bends down to the hand for: the throat's - and the nipple chain (not the
    /// plug, not handcuffs).</summary>
    private static bool BendsFor(string type) => type is not ("plug" or "cuffs" or "cockring");

    /// <summary>(Bone update) a leash just clipped on with no reach seen: down to the hand and up again.</summary>
    internal void BendOnce(nint leashed, nint holder, int side, string type, LeashLine? line) {
        if(leashBends.TryGetValue(leashed, out var known) && known.Weight > 0) return;   // (already bending - the reach)
        if(line is { Crotch: true }) return;
        if(BendStateFor(leashed, holder, side, type) is not { } state) return;
        state.Rising = true;
        state.Hold = 0.35f;
    }

    /// <summary>(Bone update, after the leashes) everyone bending: eased down / held / back up, and posed.</summary>
    internal void UpdateLeashBends(LeashYanks leashYanks) {
        // (one bend per character a frame: the clip-on bend or a yank, whichever's further)
        var bends = new Dictionary<nint, (Vector3 Toward, float Degrees)>();
        List<nint>? gone = null;
        foreach(var (who, state) in leashBends) {
            if(!state.Following) {
                if(state.Rising) {
                    state.Weight = Math.Clamp(state.Weight + lastDt / 0.45f, 0, 1);
                    if(state.Weight >= 1) state.Rising = false;
                } else if(state.Hold > 0) state.Hold -= lastDt;
                else state.Weight = Math.Clamp(state.Weight - lastDt / 0.7f, 0, 1);
            }
            state.Following = false;
            var done = state.Weight <= 0 || !ObjectAlive(who) || !config.LeashBend;
            if(!done && state.Toward != Vector3.Zero) bends[who] = (state.Toward, config.LeashBendMax * SmoothStep(state.Weight) * state.Amount);
            if(done && !state.Rising) (gone ??= new()).Add(who);
        }
        if(gone != null) foreach(var who in gone) leashBends.Remove(who);
        leashYanks.AddYankBends(bends);
        foreach(var (who, bend) in bends) if(ObjectAlive(who)) BendBody(who, bend.Toward, bend.Degrees, false);
        // (bent last frame, not now: straight again - nothing of ours left on them)
        foreach(var who in leashBentLast) if(!bends.ContainsKey(who) && ObjectAlive(who)) BendBody(who, Vector3.Zero, 0, true);
        leashBentLast.Clear();
        foreach(var who in bends.Keys) leashBentLast.Add(who);
    }

    private readonly HashSet<nint> leashBentLast = ByAddress.Set();
}

internal sealed class LeashYanks(Settings config, Leashes leashes, Leading leading, LedAnimation ledAnimation,
    Sounds soundPlayer, Names actorNames, Leashes.FindFist FistPoint) {
    private sealed class YankState { public nint Holder; public int Side; public float T; public Vector3 Toward; public float? Degrees; }   // (Degrees: something thrown at them - RpHitThem.cs)
    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, YankState> yanks = ByAddress.Shared<YankState>();   // (by the one yanked)
    private int yankCount;
    private nint yankTo;

    internal (int Count, nint Target) LastYank => (yankCount, yankTo);

    internal bool YankedRecently(nint who) => yanks.TryGetValue(who, out var had) && had.T < .35f;

    internal void KnockBack(nint who, Vector3 toward, float degrees) =>
        yanks[who] = new YankState { Side = -1, Toward = toward, Degrees = degrees };

    internal void AddYankBends(Dictionary<nint, (Vector3 Toward, float Degrees)> bends) {
        foreach(var (who, yank) in yanks) {
            yank.T += lastDt;
            var curve = YankBendCurve(yank.T);
            if(curve <= 0 || yank.Toward == Vector3.Zero) continue;
            var degrees = (yank.Degrees ?? config.LeashYankBend) * curve;
            if(!bends.TryGetValue(who, out var other) || other.Degrees < degrees) bends[who] = (yank.Toward, degrees);
        }
        foreach(var key in new List<nint>(yanks.Keys)) if(yanks[key].T > 1.2f) yanks.TryRemove(key, out _);
    }

    internal void AimYanks() {
        foreach(var yank in yanks.Values)
            if(ObjectAlive(yank.Holder) && FistPoint(yank.Holder, yank.Side, out var yankHand, out _)) yank.Toward = yankHand;
    }

    /// <summary>The yanked one's bend over time: jerked over fast, a moment there, back up slower.</summary>
    private static float YankBendCurve(float t) =>
        t < 0.1f ? SmoothStep(t / 0.1f) : t < 0.25f ? 1 : t < 0.9f ? 1 - SmoothStep((t - 0.25f) / 0.65f) : 0;

    /// <summary>The yanking arm's jerk back over time (sooner than their bend, and over sooner).</summary>
    private static float YankArmCurve(float t) =>
        t < 0.07f ? SmoothStep(t / 0.07f) : t < 0.15f ? 1 : t < 0.5f ? 1 - SmoothStep((t - 0.15f) / 0.35f) : 0;

    /// <summary>The hand that yanked: how far its arm is jerked back now (0..1).</summary>
    internal float YankArmNow(nint holder, int side) {
        var most = 0f;
        foreach(var yank in yanks.Values) if(yank.Holder == holder && yank.Side == side) most = MathF.Max(most, YankArmCurve(yank.T));
        return most;
    }

    /// <summary>A yank on the leash on <paramref name="leashed"/>: their body jerked over toward the hand, a step toward
    /// you, the arm jerking back, the chain snapping taut. Yours: told to your pairs, who see it too.</summary>
    internal unsafe void TriggerYank(nint holder, nint leashed) {
        if(holder == 0 || leashed == 0 || !ObjectAlive(leashed)) return;
        var side = leashes.YankSide(holder, leashed);
        if(side < 0) return;
        var yank = new YankState { Holder = holder, Side = side };
        if(FistPoint(holder, side, out var hand, out _)) yank.Toward = hand;
        yanks[leashed] = yank;
        var at = (Vector3)((GameObjectStruct*)leashed)->Position + Vector3.UnitY * 1.3f;
        // (a stagger - the game's own animation, as after a hard landing)
        if(config.LeashYankAnimOn && YankAnimId() is var anim and not 0)
            ((GameCharacter*)leashed)->Timeline.TimelineSequencer.PlayTimeline(anim);
        if(Leashes.Chainy(TypePart(leashes.LookOf(holder, leashed)))) {
            soundPlayer.PlayOf("chain_taut", 2, at, 1f, holder);
            soundPlayer.PlayOf("chain_rattle", 2, at, 0.6f, holder);
        }
        // (yours: a step toward you, and turning to you)
        if(SelfActor() is { } self && self.Address == holder) {
            leading.YankStep(leashed, config.LeashYankStep);   // (only taken while you're walking)
            yankCount++;
            yankTo = leashed;
            Log.Information($"[leash] yank - {actorNames.Who(leashed)}");
        }
    }

    private string? yankAnimFor;
    private ushort yankAnimId;

    /// <summary>The yank's stagger animation: the one named in the settings - or, with none named, "normal/damage", and
    /// without that the one the game plays on a hard landing (found by its name: "landing" and "damage" in it). 0: none found.</summary>
    internal ushort YankAnimId() {
        var wanted = string.IsNullOrEmpty(config.LeashYankAnim) ? "normal/damage" : config.LeashYankAnim;
        if(yankAnimFor == wanted) return yankAnimId;
        yankAnimFor = wanted;
        yankAnimId = 0;
        var names = ledAnimation.TimelineNames();
        foreach(var (id, key) in names) if(string.Equals(key, wanted, StringComparison.OrdinalIgnoreCase) && id <= ushort.MaxValue) { yankAnimId = (ushort)id; break; }
        if(yankAnimId == 0 && string.IsNullOrEmpty(config.LeashYankAnim)) {
            var best = int.MaxValue;
            foreach(var (id, key) in names) {
                if(id > ushort.MaxValue) continue;
                var k = key.ToLowerInvariant();
                var score = k.Contains("landing") && (k.Contains("damage") || k.Contains("dmg")) ? 0
                    : k.Contains("fall") && (k.Contains("damage") || k.Contains("dmg")) ? 1 : -1;
                if(score >= 0 && (score < best || (score == best && key.Length < ledAnimation.TimelineKey(yankAnimId).Length))) { best = score; yankAnimId = (ushort)id; }
            }
        }
        Log.Information($"[leash] yank animation: {(yankAnimId == 0 ? "none found" : $"{ledAnimation.TimelineKey(yankAnimId)} ({yankAnimId})")}");
        return yankAnimId;
    }

    /// <summary>(Dev) the game's animations whose names have this in them (at most this many).</summary>
    internal List<(uint Id, string Key)> FindAnimations(string part, int most) {
        var found = new List<(uint, string)>();
        var names = ledAnimation.TimelineNames();
        if(part.Length < 2) return found;
        foreach(var (id, key) in names) {
            if(key.Length == 0 || !key.Contains(part, StringComparison.OrdinalIgnoreCase)) continue;
            found.Add((id, key));
            if(found.Count >= most) break;
        }
        return found;
    }

    /// <summary>(Dev) an animation tried out: on the first one on your leash, else your target, else you.</summary>
    internal unsafe void TryAnimation(uint id) {
        if(id > ushort.MaxValue || Objects.LocalPlayer is not { } self) return;
        var who = leashes.Count > 0 && ObjectAlive(leashes.Mine[0].Actor) ? leashes.Mine[0].Actor : Targets.Target?.Address ?? self.Address;
        ((GameCharacter*)who)->Timeline.TimelineSequencer.PlayTimeline((ushort)id);
    }

    /// <summary>(Dev) the yank's animation now, by name.</summary>
    internal string YankAnimName() => YankAnimId() is var id and not 0 ? ledAnimation.TimelineKey(id) : "(none found)";
}

internal sealed partial class LeashMouse(Settings config, Keys keys, Leashes leashes, LeashReach leashReach, LeashYanks leashYanks,
    LeashPoints leashPoints, CreatureSkins creatures, Leading leading, Consents consents, CameraZoom cameraZoom,
    Sounds soundPlayer, Names names, Func<nint, string> NameOf, LeashMouse.Points SkinPointsNow) {
    internal delegate bool Points(nint actor, SkinCloud cloud, List<(Vector3 Model, Vector3 Normal, ZoneKind Kind)> output,
        ZoneKind? only = null, ZoneKind? also = null, List<SkinVertex>? which = null, Func<SkinVertex, bool>? keep = null);

    private DateTime yankAt;
    private bool yankMouseWas, yankHolding;
    private (LeashLine Line, DateTime At)? leashLengthShown;
    private bool yankHoverNow;   // (this frame: Ctrl over one on your leash - set by the yank click)

    internal bool Update(bool grabOverlayUp) => UpdateNippleSpot(grabOverlayUp) || UpdateMinionSpot(grabOverlayUp) ||
        UpdateLeashSpot(grabOverlayUp) || UpdateLeashClick() || UpdateYankClick(grabOverlayUp);

    /// <summary>Every frame (after the clicks): the zoom held while Ctrl's over one on your leash.</summary>
    internal void UpdateZoomLock() {
        var ctrl = Dalamud.Bindings.ImGui.ImGui.GetIO().KeyCtrl || (GetAsyncKeyState(0x11) & 0x8000) != 0;
        var over = yankHoverNow || nippleWheelHover || spotWheelHover;
        // (anywhere on the body of one on your leash - not only where the clicks look: those flickered off a frame now
        // and then, and a wheel turn in that frame zoomed)
        if(ctrl && !over && leashes.Count > 0) {
            var mouse = Dalamud.Bindings.ImGui.ImGui.GetMousePos();
            foreach(var line in leashes.Mine)
                if(ObjectAlive(line.Actor) && BodyUnderMouse(line.Actor, mouse) < 1.4f) { over = true; break; }
        }
        cameraZoom.Tick(ctrl, over, may: !keys.Typing && config.Enabled);
        yankHoverNow = false;
    }

    /// <summary>Every frame (UI): clicking a leash's chain - or Ctrl / Alt + clicking the one on it - yanks it.</summary>
    private unsafe bool UpdateYankClick(bool grabOverlayUp) {
        if(!config.LeashYank || leashes.Count == 0 || Objects.LocalPlayer is not { } self || Client.IsGPosing) return false;
        var io = Dalamud.Bindings.ImGui.ImGui.GetIO();
        if(io.WantCaptureMouse && !grabOverlayUp) return false;   // (over a window - but not our own see-through one, up while the grab keys are held: Ctrl's one of them)
        var mouse = Dalamud.Bindings.ImGui.ImGui.GetMousePos();
        var reach = 45 * UiScale;
        // which of the ones on your leashes the mouse is on: near their body, hips to neck
        LeashLine? hit = null;
        var best = float.MaxValue;
        foreach(var line in leashes.Mine) {
            if(!ObjectAlive(line.Actor) || !consents.LeashAcceptedBy(line) || !TorsoLine(line.Actor, out var chest, out var hips, out _)) continue;
            if(!GameGui.WorldToScreen(hips, out var hipsOnScreen)) continue;
            var top = leashPoints.CollarPoint(line.Actor, out var neck, out _) ? neck : chest;
            if(!GameGui.WorldToScreen(top, out var topOnScreen)) continue;
            var d = DistanceToSegment(mouse, hipsOnScreen, topOnScreen);
            if(d < reach && d < best) { best = d; hit = line; }
        }
        var down = GameInFront() && (GetAsyncKeyState(0x01) & 0x8000) != 0;   // (a click in another window isn't one here)
        var clicked = Dalamud.Bindings.ImGui.ImGui.IsMouseClicked(Dalamud.Bindings.ImGui.ImGuiMouseButton.Left) || (down && !yankMouseWas);
        yankMouseWas = down;
        // Ctrl + the mouse wheel over one of them: their leash shorter / longer (they walk to the new distance)
        var wheel = io.MouseWheel;
        var ctrl = io.KeyCtrl || (GetAsyncKeyState(0x11) & 0x8000) != 0;
        // (the camera kept where it is meanwhile: the game zooms on the wheel too - it's put back as it was)
        if(hit != null && ctrl) yankHoverNow = true;
        if((hit != null || nippleWheelHover || spotWheelHover) && ctrl) {
            if(wheel == 0) cameraZoom.Keep();
        } else cameraZoom.Forget();
        if(wheel != 0 && hit != null && ctrl) cameraZoom.Turned();
        else cameraZoom.PutBack();
        if(hit != null && ctrl && hit.SpotRest == null) {   // (a clip with a spot of its own: the wheel's the clip's - LeashSpot.cs)
            // (Ctrl over them: what the wheel does, shown - and it's theirs)
            leashLengthShown = (hit, DateTime.UtcNow);
            if(wheel != 0) {
                leashes.WheelLength(hit, wheel);
                Log.Information($"[leash] {names.Who(hit.Actor)}'s leash {hit.Length * 100:0}% (wheel {wheel})");
                if(leashLengthShown is { } now)
                    Dalamud.Bindings.ImGui.ImGui.GetForegroundDrawList().AddText(mouse + new Vector2(16, -18) * UiScale,
                        0xFFFFFFFF, $"{NameOf(now.Line.Actor)}'s leash: {now.Line.Length * 100:0}%  (Ctrl + wheel)");
                return true;   // (the wheel's the leash's - not turning a hand's elbow too)
            }
        }
        if(leashLengthShown is { } shown && (DateTime.UtcNow - shown.At).TotalSeconds < 1.2 && leashes.Mine.Contains(shown.Line))
            Dalamud.Bindings.ImGui.ImGui.GetForegroundDrawList().AddText(mouse + new Vector2(16, -18) * UiScale,
                0xFFFFFFFF, $"{NameOf(shown.Line.Actor)}'s leash: {shown.Line.Length * 100:0}%  (Ctrl + wheel)");
        // (the grab keys held - Alt / Ctrl: a click's a grab or slap as ever, not a yank; only Ctrl + the wheel is the leash's)
        if(io.WantCaptureMouse) { yankMouseWas = (GetAsyncKeyState(0x01) & 0x8000) != 0; return false; }
        // (the button still down from a yank: still the yank's - a grab didn't start under it a moment later)
        if(yankHolding) { if(down) return true; yankHolding = false; }
        if(hit == null) return false;
        if(!clicked) return false;   // (just over them: grabbing / slapping as ever - only the click is the yank's)
        if(!config.LeashYankOnClick) return false;   // (turned off in the leashes window: a click's a grab or slap as ever)
        if((DateTime.UtcNow - yankAt).TotalSeconds < 0.35) return true;
        yankAt = DateTime.UtcNow;
        yankHolding = down;
        leashYanks.TriggerYank(self.Address, hit.Actor);
        return true;   // (the click is the yank's - not a grab or slap)
    }
}

internal sealed partial class LeashArms {
    /// <summary>The back and neck bent toward a spot (world) - <paramref name="amount"/> of the furthest bend (never
    /// past pointing right at it); the head turned back up part of the way.</summary>
    private unsafe void BendBody(nint actor, Vector3 towardWorld, float degrees, bool done) {
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return;
        var body = HandBody(actor);
        int waist = BoneIndex(body, pose, "j_sebo_a"), neck = BoneIndex(body, pose, "j_kubi"), head = BoneIndex(body, pose, "j_kao");
        if(waist < 0 || neck < 0) return;
        var touched = new HashSet<int>();
        var starts = new Dictionary<int, hkQsTransformf>();
        foreach(var index in Subtree(body, pose, waist)) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            var start = bones.StartAfterHands(body, actor, index, *bone);
            *bone = start;
            starts[index] = start;
        }
        if(done || degrees <= 0.01f) {
            foreach(var index in starts.Keys) if(!scene.Posed.Has(actor, index) && !bones.Lowered(actor, index)) body.Last.Remove(index);
            return;
        }
        if(!Read(pose, waist, out var waistAt, out _) || !Read(pose, neck, out var neckAt, out _)) return;
        var toward = Vector3.Transform(towardWorld - rootAt, Quaternion.Inverse(rootTurn)) / rootScale;
        var up = neckAt - waistAt;
        var to = toward - waistAt;
        if(up.LengthSquared() < 1e-6f || to.LengthSquared() < 1e-6f) return;
        var axis = Vector3.Cross(Vector3.Normalize(up), Vector3.Normalize(to));
        if(axis.LengthSquared() < 1e-8f) return;
        axis = Vector3.Normalize(axis);
        var most = MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(up), Vector3.Normalize(to)), -1, 1));
        var angle = MathF.Min(most, MathF.Max(degrees, 0) * MathF.PI / 180);
        // (spread down the back: the lower back most, the neck least)
        var turns = new List<(Vector3 Pivot, Quaternion Turn)>();
        foreach(var (name, share) in new[] { ("j_sebo_a", 0.35f), ("j_sebo_b", 0.3f), ("j_sebo_c", 0.2f), ("j_kubi", 0.15f) }) {
            var index = BoneIndex(body, pose, name);
            if(index < 0 || !Read(pose, index, out var at, out _)) continue;
            var turn = Quaternion.CreateFromAxisAngle(axis, angle * share);
            RotateSubtree(body, pose, index, at, turn, touched);
            turns.Add((at, turn));
        }
        // (the head back up a little: looking at them, not at the floor)
        if(head >= 0 && config.LeashBendHead > 0 && Read(pose, head, out var headAt, out _)) {
            var turn = Quaternion.CreateFromAxisAngle(axis, -angle * Math.Clamp(config.LeashBendHead, 0, 1));
            RotateSubtree(body, pose, head, headAt, turn, touched);
            turns.Add((headAt, turn));
        }
        // the arms: still hanging the way they were (the shoulders go with the body, the arms don't swing up with it)
        var hang = Math.Clamp(config.LeashBendArmsHang, 0, 1);
        if(hang > 0)
            for(var side = 0; side < 2; side++) {
                var upper = BoneIndex(body, pose, $"j_ude_a_{SideName[side]}");
                if(upper < 0 || !starts.TryGetValue(upper, out var wasArm)) continue;
                var nowArm = BoneAt(pose, upper, hkaPose.PropagateOrNot.DontPropagate);
                if(nowArm == null) continue;
                var wasTurn = Quaternion.Normalize(new Quaternion(wasArm.Rotation.X, wasArm.Rotation.Y, wasArm.Rotation.Z, wasArm.Rotation.W));
                var nowTurn = Quaternion.Normalize(new Quaternion(nowArm->Rotation.X, nowArm->Rotation.Y, nowArm->Rotation.Z, nowArm->Rotation.W));
                var back = Quaternion.Slerp(Quaternion.Identity, Quaternion.Normalize(wasTurn * Quaternion.Inverse(nowTurn)), hang);
                RotateSubtree(body, pose, upper, ToVector(nowArm->Translation), back, touched);
            }
        // the face's, hair's, hat's (bunny ears'...) own skeletons: moved with the body bones they hang on
        MoveHungSkeletons(actor, pose, starts);
        foreach(var (index, start) in starts) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            bones.RememberAfterHands(body, actor, index, start, *bone, touched.Contains(index));
        }
    }
}

// Leashes: each one clipped on someone is a line - its handle in one of your hands (up to 3 a hand, 6 in all), them
// walking off to that side of you, each further out than the one before. A free leash can be carried (both hands)
// as well, to clip on someone next.
internal sealed class LeashLine {
    public nint Actor;
    public int Side;      // the hand its handle's in (0 left, 1 right)
    public int Slot;      // 0.. (which of that hand's leashes: how far out to the side they walk)
    public bool Relocating;   // (moved to another spot: walking over to it, even with you standing)
    public float Length = 1;  // (this one's leash: how far out their spot is - Ctrl + the mouse wheel over them)
    public string Skin = LeashSkinClassic;   // (its look)
    public bool CuffFront;    // (handcuffs: their hands cuffed in front - else behind their back; goes with the walk mode, /slappy cpose)
    public Vector3? MinionRest;   // (a minion: where on it - a point of its model, rest pose)
    public bool Crotch;           // (a chain / thin / leather / retractable clipped to their crotch - the chastity cage - not the throat)
    public float NippleOut;       // (nipple chain: its clamps this much further out of the skin - Ctrl + the wheel over the breasts)
    public Vector3? SpotRest;     // (a chain / leather / thin / retractable on a player: where its clip goes - a spot on their skin, rest pose. Null: the throat)
    public float SpotOut;         // (...and that much further out of the skin there: Ctrl + the wheel over them)
    public Vector3? NippleRest;   // (nipple chain: where its clamps go - a spot on the left breast's skin, rest pose; the right mirrored. Null: the tips)
    public bool Balloon;          // (/slappy balloon: the one on it floats above the hand like a balloon - Balloon.cs)

    // (while their sync is away, keep drawing just the line they took)
    private (nint Actor, int Side, int Slot, string Skin, bool Crotch, bool Balloon)? shown;
    internal bool ShowWith(bool? accepted) {
        var now = (Actor, Side, Slot, Skin, Crotch, Balloon);
        if(accepted is not bool yes) return shown == now;
        shown = yes ? now : null;
        return yes;
    }
}

internal sealed partial class Leashes(Settings config, Companions companions, Carrying carrying,
    Dictionary<string, RemotePlayer>.ValueCollection pairs, Func<LeashLine, bool> LeashVisible, Func<LeashLine, bool> LeashAcceptedBy,
    Func<nint, RemotePlayer?> RemoteFor, Func<nint, nint> GposeCopyOf, List<LeashLine> lines, Func<LeashTune> myTune,
    Names names, Func<nint, string> NameOf, Sounds soundPlayer, Action<nint> HideCarried, Action CountClip) {
    internal delegate bool FindFist(nint actor, int side, out Vector3 point, out Vector3 strapWay);

    internal const int PerHand = 3;
    internal const int HandleSide = 1;   // the handle's hand (the clip's in the other while carried)

    /// <summary>The leashes that go on the throat (or, clicked on there, the crotch).</summary>
    internal static bool ThroatType(string type) => type is not ("plug" or "cuffs" or "cockring" or "nipple");

    /// <summary>The types that are metal links (their sounds: a chain's) - not leather, not a cord.</summary>
    internal static bool Chainy(string type) => type is not ("leather" or "retract");

    private readonly List<LeashLine> leashLines = lines;
    private bool leashCarry;                          // a free leash in your hands (to clip on someone)
    private string leashCarrySkin = LeashSkinClassic; // (...its skin)
    private bool leashCarryBalloon;   // (the leash in your hand is a balloon's string: whoever it's clipped on floats)
    private nint leashReachTo;                        // clipping it on: the clip hand reaching to their throat
    private float leashReachT;                        // (0 .. 1: how far the reach has got)
    private bool leashReachClipped;                   // (there - clipped on; the arm eases back from it)
    private const float LeashReachTime = 1.0f;       // (the click's last snap: 1 s into it - when it's clipped on)

    internal IReadOnlyList<LeashLine> Mine => leashLines;
    internal LeashLine[] Snapshot() => leashLines.ToArray();
    internal LeashLine? FirstNonBalloon => leashLines.Find(l => !l.Balloon);
    internal bool HasBalloons => leashLines.Exists(l => l.Balloon);
    internal bool HasCuffs => leashLines.Exists(l => TypePart(l.Skin) == "cuffs");
    internal bool HandsFull => leashLines.Count >= PerHand * 2;
    internal bool Carrying => leashCarry;
    internal string CarrySkin => leashCarrySkin;
    internal bool CarryBalloon => leashCarryBalloon;
    internal nint Reaching => leashReachTo;
    internal bool ReachClipped => leashReachClipped;
    internal float ReachProgress => leashReachT;

    internal void BeginReach(nint who) {
        leashReachTo = who;
        leashReachT = 0;
        leashReachClipped = false;
    }

    internal void CancelReach(nint who) {
        if(leashReachTo == who && !leashReachClipped) leashReachTo = 0;
    }

    internal void EndReach() => leashReachTo = 0;

    internal bool AdvanceReach(float dt) {
        leashReachT += dt / LeashReachTime;
        if(leashReachT >= 1) { leashReachT = 1; leashReachClipped = true; return true; }
        return false;
    }

    /// <summary>The look picked now: the type and skin picked last, with the handle colour picked (if any).</summary>
    internal string PickedLook() => KnownSkin(LookKey(KnownType(config.LeashType), SkinPart(KnownSkin(config.LeashSkin)), config.LeashHandleColor));

    internal void Carry(string look) {
        leashCarry = true;
        leashCarrySkin = look;
    }

    internal void UsePickedLook() {
        if(!leashCarry) return;
        var look = PickedLook();
        if(leashCarrySkin != look) leashCarrySkin = look;
    }

    internal void PutAway(bool endReach = true) {
        HideMyLeashNow();   // (gone first - then the hands let go)
        leashCarry = false;
        // From settings the next reach update turns them back.
        if(endReach) leashReachTo = 0;
    }

    // Let go of everything: clipped on someone - back in your hands. Only carried - put away.
    internal void LetGo() {
        if(leashLines.Count > 0) {
            leashCarrySkin = leashLines[0].Skin;
            leashLines.Clear();
            leashCarry = true;
        } else if(leashCarry) { PutAway(); return; }
        leashReachTo = 0;
    }

    /// <summary>This one's leash unclipped (back in your hands as the free one).</summary>
    internal void Unclip(nint actor) {
        if(LeashLineOf(actor) is not { } line) return;
        leashLines.Remove(line);
        RenumberLeashes();
        Carry(line.Skin);
        Log.Information($"[leash] unclipped - {names.Who(actor)}");
    }

    /// <summary>A leash on someone who's gone: unclipped - back in your hands, the same one.</summary>
    private void LeashesOffGone(Predicate<nint> gone) {
        if(leashLines.Find(line => gone(line.Actor)) is not { } off) return;
        leashLines.RemoveAll(line => gone(line.Actor));
        RenumberLeashes();
        Carry(off.Skin);
    }

    /// <summary>Each leash on a spot of its own (spots can be left empty - one leash can be on a hand's 3rd): any on a
    /// spot that's taken, or off the end, put on that hand's first free one.</summary>
    private void RenumberLeashes() {
        for(var side = 0; side < 2; side++) {
            var taken = new bool[PerHand];
            var loose = new List<LeashLine>();
            foreach(var line in leashLines) {
                if(line.Side != side) continue;
                if(line.Slot >= 0 && line.Slot < PerHand && !taken[line.Slot]) taken[line.Slot] = true;
                else loose.Add(line);
            }
            foreach(var line in loose) {
                var free = Array.IndexOf(taken, false);
                if(free < 0) break;
                line.Slot = free;
                taken[free] = true;
            }
        }
    }

    internal void Unequip() {
        PutAway();
        leashCarryBalloon = false;
    }

    // Keep the hand that was holding them if it has room. Otherwise use the emptier hand, right on a tie.
    internal int HandForClip(int preferred) {
        int left = 0, right = 0;
        foreach(var line in leashLines) if(line.Side == 0) left++; else right++;
        if(preferred >= 0 && (preferred == 0 ? left : right) < PerHand) return preferred;
        if(left >= PerHand && right >= PerHand) return -1;
        return right <= left ? 1 : 0;
    }

    private readonly record struct ClipSpot(bool Crotch, Vector3? Minion, Vector3? Nipple);

    internal unsafe LeashLine Clip(nint actor, int side, string look, bool balloon, Action ClosePicker) {
        var spot = TakePickedSpot(actor);
        var type = TypePart(look);
        var added = new LeashLine {
            Actor = actor, Side = side, Slot = -1,   // (the hand's first free spot)
            Skin = look, Balloon = balloon, MinionRest = spot.Minion,
            Crotch = spot.Crotch && ThroatType(type),
            NippleRest = type == "nipple" ? spot.Nipple : null,
        };
        leashLines.Add(added);
        CountClip();
        if(type == "plug") soundPlayer.Play("plug_pop", (Vector3)((GameObjectStruct*)added.Actor)->Position + Vector3.UnitY * 0.9f);   // (in it goes)
        ClosePicker();   // (the picker's done with: it's on someone)
        RenumberLeashes();
        leashCarry = false;
        leashCarryBalloon = false;
        return added;
    }

    internal void Moved(nint from, nint to) {
        foreach(var line in leashLines) if(line.Actor == from) line.Actor = to;
    }

    internal int LeastLengthPercent => LeashFree ? 10 : 30;

    internal void SetChainLengths(int percent) {
        var length = Math.Clamp(percent / 100f, LeastLengthPercent / 100f, 1f);
        foreach(var line in leashLines) {
            if(line.Balloon) continue;   // (a balloon's string is its own length)
            line.Length = length;
            if(!LeashFree) line.Relocating = true;
        }
    }

    internal void WheelLength(LeashLine line, float wheel) =>
        SetLength(line, Math.Clamp(line.Length + MathF.Sign(wheel) * 0.05f, LeastLengthPercent / 100f, 1f));

    internal static void SetLength(LeashLine line, float length) {
        line.Length = length;
        line.Relocating = true;
    }

    internal void RelocateAll() {
        foreach(var line in leashLines) line.Relocating = true;
    }

    internal static void EndRelocation(LeashLine line) => line.Relocating = false;

    /// <summary>A leash's look made a balloon's string: the retractable, in the same colours.</summary>
    internal static string BalloonCord(string key) {
        if(TypePart(key) == "retract") return key;
        var slash = key.IndexOf('/');
        return "retract/" + (slash >= 0 ? key[(slash + 1)..] : key);
    }

    internal static void SetBalloon(LeashLine line, bool up) {
        line.Balloon = up;
        if(up) line.Skin = BalloonCord(line.Skin);
    }

    internal void SetBalloons(bool up) {
        foreach(var line in leashLines) SetBalloon(line, up);
    }

    internal static void SetSkin(LeashLine line, string skin) =>
        line.Skin = KnownSkin(LookKey(TypePart(line.Skin), skin, HandlePart(line.Skin)));

    internal static void SetType(LeashLine line, string type) =>
        line.Skin = KnownSkin(LookKey(type, SkinPart(line.Skin), HandlePart(line.Skin)));

    internal static void SetHandle(LeashLine line, Vector3? colour) =>
        line.Skin = KnownSkin(LookKey(TypePart(line.Skin), SkinPart(line.Skin), colour));

    internal static void ClipBack(LeashLine line) {
        line.SpotRest = null;
        line.SpotOut = 0;
    }

    internal static void PlaceClip(LeashLine line, Vector3 rest) {
        line.SpotRest = rest;
        line.Crotch = false;
    }

    internal static void PlaceClamps(LeashLine line, Vector3 rest) => line.NippleRest = rest;
    internal static void PlaceMinionClip(LeashLine line, Vector3 rest) => line.MinionRest = rest;

    internal static void WheelClip(LeashLine line, float wheel) =>
        line.SpotOut = Math.Clamp(line.SpotOut + MathF.Sign(wheel) * 0.01f, -0.3f, 0.3f);

    internal static void WheelClamps(LeashLine line, float wheel) =>
        line.NippleOut = Math.Clamp(line.NippleOut + MathF.Sign(wheel) * 0.002f, -0.03f, 0.06f);

    // Pulled behind you, their hands are in front. Walked in front, they're behind their back.
    internal void UpdateCuffs(LeashLine line) => line.CuffFront = !LeashFront;

    internal void ReleaseGone(Predicate<nint> gone) {
        // (on someone drawn as a Lalafell or a child since: off)
        if(leashLines.RemoveAll(line => !line.Balloon && Presence.At(line.Actor) is not null && DrawnLalafell(line.Actor)) > 0) RenumberLeashes();
        LeashesOffGone(gone);
    }

    internal LeashLine? AtSpot(int side, int slot) {
        for(var i = leashLines.Count - 1; i >= 0; i--) {
            var line = leashLines[i];
            if(line.Side == side && line.Slot == slot) return line;
        }
        return null;
    }

    /// <summary>A leash moved to another spot (a hand, and which of its leashes) - whoever's there takes its old one.</summary>
    internal void Move(LeashLine line, int side, int slot) {
        if(!leashLines.Contains(line)) return;   // (unclipped while dragging)
        if(line.Side == side && line.Slot == slot) return;
        var was = new Dictionary<LeashLine, (int, int)>();
        foreach(var l in leashLines) was[l] = (l.Side, l.Slot);
        if(AtSpot(side, slot) is { } there) {
            (there.Side, there.Slot) = (line.Side, line.Slot);
            (line.Side, line.Slot) = (side, slot);
        } else {
            var inHand = 0;
            foreach(var other in leashLines) if(other != line && other.Side == side) inHand++;
            if(inHand >= PerHand) return;
            line.Side = side;
            line.Slot = slot;   // (an empty spot: right there - the ones before it can stay empty)
        }
        leashLines.Sort((a, b) => a.Side != b.Side ? a.Side.CompareTo(b.Side) : a.Slot.CompareTo(b.Slot));
        RenumberLeashes();
        // (everyone whose spot changed walks over to the new one - now, not only once you move)
        foreach(var l in leashLines) if(was.TryGetValue(l, out var before) && before != (l.Side, l.Slot)) l.Relocating = true;
        Log.Information($"[leash] {names.Who(line.Actor)} moved to the {(line.Side == 0 ? "left" : "right")} hand's {line.Slot + 1}");
    }

    /// <summary>One leash taken off (from the leashes window) - not back in your hands: put away.</summary>
    internal void TakeOff(LeashLine line, bool quiet = false) {
        if(!leashLines.Remove(line)) return;
        RenumberLeashes();
        if(!quiet) Say($"[Slappy & Grabby] {NameOf(line.Actor)} is off your leash.");
        // the clip unclipped off them (a plug: popped out) - and a chain's rattle in your hands
        var type = TypePart(line.Skin);
        var at = ObjectAlive(line.Actor) ? ActorAt(line.Actor) + Vector3.UnitY * (type == "plug" ? 0.9f : 1.4f) : (Vector3?)null;
        soundPlayer.Play(type == "plug" ? "plug_pop" : "clip_click", at, 1, type == "plug" ? 0 : 0.75f);
        if(SelfActor() is { } me && Chainy(type)) soundPlayer.PlayOf("chain_rattle", 2, (Vector3)me.Position + Vector3.UnitY, 0.5f);
        Log.Information($"[leash] unclipped from the window - {names.Who(line.Actor)}");
    }

    // how big each leashed one is (to the size the leash is made for) - worked out in the bone update, read when walking
    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, float> leashBodyScales = ByAddress.Shared<float>();

    /// <summary>How big this one is to the leash's own size: their neck's height standing (their skeleton's rest pose -
    /// race and height, not crouching or sitting) over the neck height the leash is made for.</summary>
    internal float LeashBodyScale(nint actor) {
        if(!config.LeashScaleByBody || actor == 0) return 1;
        var height = NeckHeight(actor);
        if(height <= 0) return leashBodyScales.TryGetValue(actor, out var known) ? known : 1;
        var size = Math.Clamp(height / Math.Max(config.LeashBodyHeight, 0.5f), 0.4f, 1.6f);
        leashBodyScales[actor] = size;
        return size;
    }

    /// <summary>(Walking) this leashed one's size, as last worked out (1 till then).</summary>
    internal float LeashBodyScaleKnown(nint actor) =>
        !config.LeashScaleByBody ? 1 : leashBodyScales.TryGetValue(actor, out var s) ? s : companions.PairOfCopy(actor) is var r and not 0 && leashBodyScales.TryGetValue(r, out var t) ? t : 1;

    /// <summary>The spot (0..5: left hand's three, then the right's) - its angle round from behind (radians, toward that
    /// hand's side) and distance.</summary>
    internal (float Angle, float Distance) LeashSpot(int side, int slot, bool balloon = false) {
        var i = Math.Clamp(side, 0, 1) * PerHand + Math.Clamp(slot, 0, PerHand - 1);
        var front = LeashFront && !balloon;   // (a balloon: always pulled along behind)
        var angles = front ? config.LeashFrontAngle : config.LeashSpotAngle;
        var distances = front ? config.LeashFrontDistance : config.LeashSpotDistance;
        var angle = angles is { Length: 6 } ? angles[i] : (front ? 20f + slot * 25f : 28f + slot * 30f);
        var distance = distances is { Length: 6 } ? distances[i] : (front ? 1f : 1.15f);
        return (angle * MathF.PI / 180, Math.Clamp(distance * Math.Clamp(config.LeashDistanceScale, 0.3f, 1f), 0.3f, 4f));
    }

    internal bool LeashFront => config.LeashMode == 1;
    internal bool LeashFree => config.LeashMode == 2;
    // (one leash's own: a balloon's always pulled behind - never in front, never free)
    internal bool FreeFor(LeashLine? line) => LeashFree && line is not { Balloon: true };
    internal bool FrontFor(LeashLine? line) => LeashFront && line is not { Balloon: true };   // (free: nobody's walked, pulled or slowed - and it stays on however far apart you get)

    internal int Count => leashLines.Count;

    internal void AddWalkHolds(List<WalkHold> held) {
        // A free leash or a minion goes its own way, but still counts for spacing if led by another hold.
        foreach(var line in leashLines)
            held.Add(new(line.Actor, WalkHold.Kind.Leash, line.Side, !FreeFor(line) && !IsCompanion(line.Actor)));
    }

    /// <summary>Which way from you that spot is (flat, unit) - you at this facing.</summary>
    internal Vector3 LeashSpotWay(float rotation, int side, int slot, bool balloon = false) {
        var yaw = Quaternion.CreateFromAxisAngle(Vector3.UnitY, rotation);
        var left = Vector3.Transform(Vector3.UnitX, yaw);
        var back = Vector3.Transform(Vector3.UnitZ, yaw) * (LeashFront && !balloon ? 1 : -1);   // (from straight ahead, walking them in front)
        var (angle, _) = LeashSpot(side, slot, balloon);
        return Vector3.Normalize(back * MathF.Cos(angle) + left * (MathF.Sin(angle) * (side == 0 ? 1 : -1)));
    }

    internal LeashLine? LeashLineOf(nint actor) {
        var real = companions.PairOfCopy(actor) is var r and not 0 ? r : actor;
        foreach(var line in leashLines) if(line.Actor == real || line.Actor == actor) return line;
        // (GPose: the leash is drawn on their GPose copy - still theirs)
        if(Client.IsGPosing) foreach(var line in leashLines) if(InGPose(line.Actor) == actor) return line;
        return null;
    }

    internal int YankSide(nint holder, nint leashed) {
        if(SelfActor() is { } me && me.Address == holder) return LeashLineOf(leashed)?.Side ?? -1;
        var side = -1;
        if(RemoteFor(holder) is { } remote)
            foreach(var line in remote.Leashes.LeashLines) if(line.Actor == leashed) side = line.Side;
        return side;
    }

    internal enum Source { Mine, Pair, GPose }
    internal readonly record struct Held(nint Holder, LeashLine Line, Source From, bool Far = false);

    // Hands, cuffs and ropes use the same lines. Keep distant pairs in the list so their ropes can start afresh.
    internal void LeashesOf(List<Held> into, List<nint> carried, List<(nint Who, bool Left, bool Right)> fists) {
        const float shownWithin = 32f;
        var posing = Client.IsGPosing;
        void FromHand(nint holder, List<LeashLine> attached, Source from, bool loose) {
            if(attached.Count == 0 && !loose) return;
            var distant = from == Source.Pair && holder != 0 && !posing && FarAway(holder, shownWithin);
            bool left = false, right = false;
            foreach(var line in attached) {
                if(from == Source.Mine && (!ObjectAlive(line.Actor) || !LeashVisible(line))) continue;
                // A pair's rope is out of sight only when both ends are far from the camera.
                var far = distant && (line.Actor == 0 || FarAway(line.Actor, shownWithin));
                into.Add(new(holder, line, from, far));
                if(far) continue;
                if(line.Side == 0) left = true; else right = true;
            }
            if(holder == 0) return;
            if(loose) {
                if(!distant) carried.Add(holder);
            } else if(left || right) fists.Add((holder, left, right));
        }

        if(SelfActor() is { } me) FromHand(me.Address, leashLines, Source.Mine, Carrying);
        var firstPosed = into.Count;
        if(posing) foreach(var (holder, line) in PosedNow) into.Add(new(holder, line, Source.GPose));
        var endPosed = into.Count;
        foreach(var pair in pairs) FromHand(pair.Owner, pair.Leashes.LeashLines, Source.Pair, pair.Leashes.LeashOut);

        // A posed leash can be in a hand already holding another one.
        for(var i = firstPosed; i < endPosed; i++) {
            var held = into[i];
            if(!ObjectAlive(held.Holder) || !ObjectAlive(held.Line.Actor)) continue;
            var left = held.Line.Side == 0;
            var right = held.Line.Side == 1;
            var hand = 0;
            while(hand < fists.Count && fists[hand].Who != held.Holder) hand++;
            if(hand == fists.Count) fists.Add((held.Holder, left, right));
            else fists[hand] = (held.Holder, fists[hand].Left || left, fists[hand].Right || right);
        }
    }

    internal string LookOf(nint holder, nint leashed) => LookOf(holder, leashed, out _);

    // The rope's ends and length must come from the same line as its look.
    internal string LookOf(nint holder, nint leashed, out LeashLine? line) {
        line = PoseLeashLine(holder, leashed);
        if(line == null) {
            if(SelfActor() is { } me && me.Address == holder) {
                if(leashed == 0) return CarrySkin;
                line = LeashLineOf(leashed);
                if(line == null) return PickedLook();
            } else {
                if(RemoteFor(holder) is not { } remote) return LeashSkinClassic;
                if(leashed == 0) return remote.Leashes.CarrySkin;
                foreach(var held in remote.Leashes.LeashLines)
                    if(held.Actor == leashed) { line = held; break; }
                if(line == null) return LeashSkinClassic;
            }
        }
        // Older pairs may send another type for a balloon.
        return line.Balloon ? BalloonCord(line.Skin) : line.Skin;
    }

    /// <summary>In GPose: a character's GPose copy (the one drawn there), or 0 if they have none. Outside GPose: themselves.</summary>
    internal nint InGPose(nint actor) => Client.IsGPosing ? GposeCopyOf(actor) : actor;

    /// <summary>This pair has you on one of their leashes.</summary>
    internal bool LeashedBy(nint actor) {
        if(Objects.LocalPlayer is not { } self || RemoteFor(actor) is not { } remote) return false;
        if(carrying.CarriesMe(remote)) return true;   // (carried by them: led just the same - Carry.cs)
        foreach(var line in remote.Leashes.LeashLines) if(line.Actor == self.Address && (remote.Leashes.LeashMode != 2 || line.Balloon)) return true;   // (free mode: on it, but not led by it - a balloon always is)
        return false;
    }

    /// <summary>Your leash is on this one.</summary>
    internal bool MyLeashOn(nint actor) => LeashLineOf(actor) != null;
}

internal sealed partial class LeashCommands(Settings config, Leashes leashes, Balloons balloons, Carrying carrying,
    Holds holds, HoldPoses holdPoses, Consents consents, Companions companions, Dictionary<string, RemotePlayer>.ValueCollection pairs,
    Names names, Func<nint, string> NameOf, Sounds soundPlayer, Action Save, Action PutPhoneAway,
    Action<nint, nint> SayIfNoLeashMinion) {
    private Holds.Slots hands => holds.ActingNow.Hands;

    /// <summary>/slappy cpose: the pose of what you're doing changed - on a leash: them pulled along behind you, or walked
    /// in front of you.</summary>
    internal void ChangePose() {
        // carrying (or carried): the next way of carrying (Carry.cs)
        if(carrying.NextCarryPose()) return;
        // (handcuffs go with it: pulled along behind you - cuffed in front of them; walked in front of you - behind their back)
        if(leashes.Count > 0 || leashes.Carrying) {
            config.LeashMode = config.LeashMode switch { 0 => 1, 1 => 2, _ => 0 };
            Save();
            if(leashes.LeashFree) {
                Say("[Slappy & Grabby] leash: free mode - nobody's walked along or slowed down.");
                Log.Information("[leash] mode free");
                return;
            }
            var cuffs = leashes.HasCuffs
                ? (leashes.LeashFront ? " (cuffed behind their back)" : " (cuffed in front)") : string.Empty;
            Say((leashes.LeashFront ? "[Slappy & Grabby] leash: you walk them in front of you." : "[Slappy & Grabby] leash: you pull them along behind you.") + cuffs);
            Log.Information($"[leash] mode {(leashes.LeashFront ? "in front" : "behind")}");
            return;
        }
        // holding hands: the next way of holding them (HoldPoses.cs)
        if(holdPoses.Next()) return;
        Say("[Slappy & Grabby] nothing to change the pose of right now (/slappy cpose works with a leash out, or holding hands).");
    }

    /// <summary>/slappy leash: carrying one - put away; else the skins to pick from (picked: <see cref="ToggleLeash(string)"/>).
    /// "/slappy leash gold": that one, no picking.</summary>
    internal void LeashCommand(string? skin) {
        // (GPose: the leashes window - who holds one and who's on it picked there)
        if(Client.IsGPosing) { leashWindow.IsOpen = true; return; }
        if(carrying.CarryCount > 0 && !leashes.Carrying) { Say("[Slappy & Grabby] no leash while you carry someone - put them down first (/slappy carry)."); return; }
        if(leashes.Carrying) { ToggleLeash(null); return; }
        if(skin != null) {
            foreach(var (id, name, _) in LeashSkins)
                if(id.Equals(skin, StringComparison.OrdinalIgnoreCase) || name.Equals(skin, StringComparison.OrdinalIgnoreCase)) { ToggleLeash(id); return; }
            Say($"[Slappy & Grabby] no leash called {skin} - there's {string.Join(", ", Array.ConvertAll(LeashSkins, k => k.Id))}.");
            return;
        }
        leashPickWindow.IsOpen = true;   // (the picker, every time)
    }

    /// <summary>A leash taken out (or put away) - in this skin (null: the last one picked).</summary>
    internal void ToggleLeash(string? skin) {
        if(Objects.LocalPlayer is not { } self) return;
        if(skin != null && !leashes.Carrying) { config.LeashSkin = skin; Save(); }
        if(!leashes.Carrying) PutPhoneAway();   // (the leash in both hands: the phone put away)
        if(leashes.Carrying) {
            leashes.Unequip();
            Say(leashes.Count > 0 ? "[Slappy & Grabby] spare leash put away." : "[Slappy & Grabby] leash put away.");
            if(Leashes.Chainy(TypePart(leashes.CarrySkin))) soundPlayer.PlayOf("chain_rattle", 2, self.Position + Vector3.UnitY, 0.7f);
            Log.Information("[leash] put away");
            return;
        }
        if(leashes.HandsFull) { Say("[Slappy & Grabby] six leashes is all your hands can hold."); return; }
        if(leashes.Count == 0) {
            // your hand holds someone's hand: that hand takes a leash - they're on it
            foreach(var h in hands) {
                if(h is not { Releasing: false } || h.Actor == self.Address || ZoneDef.All[h.Zone].Kind != ZoneKind.Hand) continue;
                AttachLeash(h.Actor, h.Side);
                return;
            }
            // a pair holds your hand: on your leash (their hand lets go of yours when they hear it)
            foreach(var remote in pairs) {
                if(remote.Owner == 0 || !HoldsMyHandOnly(remote, self.Address) || !consents.HandsAgreed(remote)) continue;
                AttachLeash(companions.PairOfCopy(remote.Owner) is var r and not 0 ? r : remote.Owner);
                return;
            }
        }
        // a free one in your hands, ready to clip on
        leashes.Carry(leashes.PickedLook());
        if(Leashes.Chainy(TypePart(leashes.CarrySkin))) soundPlayer.PlayOf("chain_rattle", 2, self.Position + Vector3.UnitY, 0.8f);
        foreach(var h in hands) if(h is { Releasing: false }) h.LetGo(HandRelease.OtherUse);
        Say(leashes.Count > 0 ? $"[Slappy & Grabby] another leash in hand ({leashes.Count} on) - clip it on someone too."
            : "[Slappy & Grabby] leash in hand - hold the hold hands key, or Ctrl / Alt + click someone's throat, to clip it on.");
        SayIfNoLeashMinion(self.Address, 0);
        Log.Information("[leash] out - carried");
    }

    /// <summary>A leash clipped onto someone - its handle in the hand with the fewest leashes (the right, if even), or the
    /// one asked for.</summary>
    internal void AttachLeash(nint who, int side = -1, string? skin = null, bool balloon = false) {
        if(!ObjectAlive(who) || Objects.LocalPlayer is not { } self || leashes.MyLeashOn(who)) return;
        // (a balloon: Lalafell too - who doesn't want a balloon Lalafell)
        if(!balloon && DrawnLalafell(who)) return;   // (left out - like grabs; a minion drawn as one too)
        if(!balloon && !IsCompanion(who) && SelfLalafell) { Say("[Slappy & Grabby] your leash only goes on a minion."); return; }
        if(!consents.CheckLeashTarget(who)) return;
        if(leashes.LeashedBy(who) && (!leashes.LeashFree || balloon || (leashes.Carrying && leashes.CarryBalloon))) { Say($"[Slappy & Grabby] {NameOf(who)} is leading you - get off their leash first."); return; }   // (each led by the other: neither would move)
        side = leashes.HandForClip(side);
        if(side < 0) { Say("[Slappy & Grabby] six leashes is all your hands can hold."); return; }
        foreach(var h in hands) if(h is { Releasing: false }) h.LetGo(HandRelease.OtherUse);
        balloon |= leashes.Carrying && leashes.CarryBalloon;   // (a balloon's string in your hand: clipped on, they float)
        var look = skin ?? (leashes.Carrying ? leashes.CarrySkin : leashes.PickedLook());
        if(balloon) { look = Leashes.BalloonCord(look); balloons.Retarget(who, who); companions.BalloonBack(who); }
        var added = leashes.Clip(who, side, look, balloon, ClosePicker);
        if(!consents.SayLeashWaiting(added))
            Say($"[Slappy & Grabby] {NameOf(who)} is on your leash ({leashes.Count} on) - /slappy leash for another one.");
        SayIfNoLeashMinion(self.Address, who);
        Log.Information($"[leash] clipped on - {names.Who(who)} ({(side == 0 ? "left" : "right")} hand)");
    }
}

internal sealed class LeashReach(Settings config, Leashes leashes, Leading leading, Leading.People people, Sounds soundPlayer,
    LeashPoints leashPoints, LeashArms leashArms, Action<nint> AttachLeash) {

    /// <summary>Clipping the carried leash on someone: the clip hand reaches to their throat first, then it's on.</summary>
    internal void StartLeashReach(nint who) {
        if(!ObjectAlive(who) || (leashes.Reaching != 0 && !leashes.ReachClipped)) return;
        if(!leashes.CarryBalloon && DrawnLalafell(who)) return;   // (AttachLeash wouldn't clip it on)
        // (only someone right by you - within arm's reach, near enough)
        if(Objects.LocalPlayer is { } self && LeashApart(self.Position, who) > config.LeashReach) {
            if((DateTime.UtcNow - leashTooFarSaid).TotalSeconds > 3) {
                leashTooFarSaid = DateTime.UtcNow;
                Say($"[Slappy & Grabby] get closer to {people.NameOf(who)} to clip the leash on.");
            }
            return;
        }
        leashes.BeginReach(who);
        // (and they're your target - if they weren't)
        if(Targets.Target?.Address != who)
            foreach(var obj in Objects) if(obj.Address == who) { Targets.Target = obj; break; }
        // (the clip readied - a plug has none: it pops in when it's in)
        if(Objects.LocalPlayer is { } me && TypePart(leashes.CarrySkin) != "plug") soundPlayer.Play("clip_click", me.Position + Vector3.UnitY * 1.1f);
        // (where it goes is well below your hand - a minion on the ground: you kneel down to it - the game's own /kneel,
        // everyone sees it; moving gets you up)
        if(config.LeashKneel && Objects.LocalPlayer is { } kneeler && leading.OwnVelocity.Length() < 0.4f &&
           leashes.PickedClip(leashPoints, who, out var clipAt) && leashArms.FistPoint(kneeler.Address, 1 - Leashes.HandleSide, out var handAt, out _) &&
           clipAt.Y < handAt.Y - config.LeashKneelBelow) {
            Log.Information($"[leash] kneeling to clip it on ({handAt.Y - clipAt.Y:0.00} m below the hand)");
            GameCommand("/kneel");
        }
    }

    private DateTime leashTooFarSaid;

    /// <summary>How far apart you and they are, on the ground (m).</summary>
    private static unsafe float LeashApart(Vector3 from, nint who) => Horizontal((Vector3)((GameObjectStruct*)who)->Position - from).Length();

    /// <summary>Every frame (UI): the reach goes on; there - clipped on.</summary>
    internal void UpdateLeashReach() {
        if(leashes.Reaching == 0) { leashTurned.Clear(); return; }
        if(!leashes.Carrying && !leashes.ReachClipped || !ObjectAlive(leashes.Reaching)) { UnturnLeashed(); leashes.EndReach(); return; }
        if(!leashes.ReachClipped) {
            var dt = Math.Clamp(Dalamud.Bindings.ImGui.ImGui.GetIO().DeltaTime, 0, 0.1f);
            // (they've walked off out of reach meanwhile: the hand comes back, nothing clipped on)
            if(Objects.LocalPlayer is { } reacher) {
                if(LeashApart(reacher.Position, leashes.Reaching) > config.LeashReach + 0.6f) { UnturnLeashed(); leashes.EndReach(); return; }
                // they turn to face you as you reach for their throat (clipped on from the side, or behind) - and you to them;
                // handcuffs: they turn their back to you, hands behind it for you
                TurnToFaceYou(leashes.Reaching, reacher.Position, dt, TypePart(leashes.CarrySkin) == "cuffs");
                TurnYouToward(leashes.Reaching, dt);
            }
            if(leashes.AdvanceReach(dt)) { AttachLeash(leashes.Reaching); leashTurned.Clear(); }
        } else if(Objects.LocalPlayer is not { } me || !leashArms.Carrying(me.Address)) leashes.EndReach();   // (the arm's back)
    }
    private readonly Dictionary<nint, float> leashTurned = ByAddress.Map<float>();   // (turned to face you while being clipped on: as they faced before)

    /// <summary>Someone being clipped on turned toward you (on your screen - an NPC, or anyone who isn't a pair: a pair's
    /// own game turns them).</summary>
    private unsafe void TurnToFaceYou(nint who, Vector3 you, float dt, bool away = false) {
        var obj = (GameObjectStruct*)who;
        if(obj->ObjectKind == FFXIVClientStructs.FFXIV.Client.Game.Object.ObjectKind.Pc && people.IsPair(who)) return;
        if(obj->ObjectKind == FFXIVClientStructs.FFXIV.Client.Game.Object.ObjectKind.Pc && obj->ObjectIndex < 200 && !leading.IsLed(who)) return;   // (a real player: the server puts them back)
        if(!leashTurned.ContainsKey(who)) leashTurned[who] = obj->Rotation;
        var to = Horizontal(you - (Vector3)obj->Position);
        if(to.LengthSquared() < 1e-4f) return;
        var facing = TurnToward(obj->Rotation, MathF.Atan2(to.X, to.Z) + (away ? MathF.PI : 0), 5f * dt);
        obj->SetRotation(facing);
        leading.TurnLedTo(who, facing);
    }

    /// <summary>You turned toward someone (standing still - walking, the game turns you the way you go).</summary>
    private unsafe void TurnYouToward(nint who, float dt) {
        if(Objects.LocalPlayer is not { } self || leading.OwnVelocity.Length() > 0.4f) return;
        var me = (GameObjectStruct*)self.Address;
        var to = Horizontal((Vector3)((GameObjectStruct*)who)->Position - (Vector3)me->Position);
        if(to.LengthSquared() < 1e-4f) return;
        me->SetRotation(TurnToward(me->Rotation, MathF.Atan2(to.X, to.Z), 6f * dt));
    }

    /// <summary>A clip-on that didn't happen: they face the way they did before.</summary>
    private unsafe void UnturnLeashed() {
        foreach(var (who, rotation) in leashTurned)
            if(ObjectAlive(who) && !leashes.MyLeashOn(who)) ((GameObjectStruct*)who)->SetRotation(rotation);
        leashTurned.Clear();
    }
}

internal sealed partial class LeashMouse {
    private bool leashMouseWas;
    private const float LeashClickRange = 12f;       // (how far off a throat can be clicked to clip the leash on)

    /// <summary>Dev: the six spots drawn on the ground round you (the taken ones bright, with who's there).</summary>
    internal unsafe void DrawLeashSpots() {
        if(!config.LeashShowSpots || Objects.LocalPlayer is not { } self || Client.IsGPosing) return;
        var draw = Dalamud.Bindings.ImGui.ImGui.GetForegroundDrawList();
        var at = self.Position;
        var ring = config.LeashKeepApart * 0.5f;
        for(var side = 0; side < 2; side++)
            for(var slot = 0; slot < Leashes.PerHand; slot++) {
                var way = leashes.LeashSpotWay(self.Rotation, side, slot);
                var taken = leashes.AtSpot(side, slot);
                var spot = at + way * (leashes.LeashSpot(side, slot).Distance * (taken != null ? leashes.LeashBodyScaleKnown(taken.Actor) * taken.Length : 1));
                var hue = side == 0 ? new Vector4(0.35f, 0.75f, 1f, 1f) : new Vector4(1f, 0.55f, 0.35f, 1f);
                if(taken == null) hue.W = 0.45f;
                if(leashSpotHovered == side * Leashes.PerHand + slot) hue = new Vector4(1f, 1f, 0.3f, 1f);
                var colour = Dalamud.Bindings.ImGui.ImGui.GetColorU32(hue);
                // the ring (keep-apart size), the line out to it from you, an arrow for which way they'd face
                Vector2? first = null, last = null;
                for(var k = 0; k <= 24; k++) {
                    var a = k / 24f * MathF.PI * 2;
                    if(!GameGui.WorldToScreen(spot + new Vector3(MathF.Cos(a), 0, MathF.Sin(a)) * ring, out var q)) { last = null; continue; }
                    if(last is { } p) draw.AddLine(p, q, colour, taken != null ? 3f : 1.5f);
                    first ??= q;
                    last = q;
                }
                if(GameGui.WorldToScreen(at, out var me) && GameGui.WorldToScreen(spot, out var there)) {
                    draw.AddLine(me, there, colour, 1f);
                    draw.AddCircleFilled(there, 3, colour);
                    var label = $"{(side == 0 ? "L" : "R")}{slot + 1}";
                    if(taken != null) label += " " + NameOf(taken.Actor);
                    draw.AddText(there + new Vector2(8, -8), colour, label);
                }
                // (where they really stand now, if on this one: a dot joined to the spot)
                if(taken != null && leading.SpotOf(taken.Actor) is { } actual &&
                   GameGui.WorldToScreen(actual, out var now) && GameGui.WorldToScreen(spot, out var target))
                    draw.AddLine(now, target, Dalamud.Bindings.ImGui.ImGui.GetColorU32(new Vector4(1, 1, 1, 0.5f)), 1f);
            }
    }

    private int leashSpotHovered = -1;   // (dev window: the spot whose controls the mouse is over - drawn yellow)
    internal void HoverSpot(int slot) => leashSpotHovered = slot;

    /// <summary>Every frame (UI): carrying the leash, Ctrl / Alt held - the throats in reach are marked; a click on one
    /// clips it on.</summary>
    private unsafe bool UpdateLeashClick() {
        if(!leashes.Carrying || Objects.LocalPlayer is not { } self || Client.IsGPosing) return false;
        // (Ctrl / Alt: read both ways - the game's key state and ImGui's - Alt didn't always show in the game's)
        var io = Dalamud.Bindings.ImGui.ImGui.GetIO();
        var modifier = io.KeyCtrl || io.KeyAlt || KeyDown(Dalamud.Game.ClientState.Keys.VirtualKey.CONTROL) || KeyDown(Dalamud.Game.ClientState.Keys.VirtualKey.MENU) ||
            KeyDown(Dalamud.Game.ClientState.Keys.VirtualKey.LMENU) || KeyDown(Dalamud.Game.ClientState.Keys.VirtualKey.RMENU) ||
            (GetAsyncKeyState(0x12) & 0x8000) != 0 || (GetAsyncKeyState(0x11) & 0x8000) != 0;
        if(!modifier) return false;
        var mouse = Dalamud.Bindings.ImGui.ImGui.GetMousePos();
        nint best = 0;
        var bestDistance = 110f * UiScale;   // (round the throat - nothing drawn)
        var bestStart = bestDistance;
        foreach(var obj in Objects) {
            // (event NPCs are the game's own client-side objects - their indices are past 200, so no index limit here)
            if(obj.Address == self.Address || obj is not Dalamud.Game.ClientState.Objects.Types.ICharacter || leashes.MyLeashOn(obj.Address)) continue;
            if(obj.ObjectKind is not (ObjectKind.Pc or ObjectKind.EventNpc or ObjectKind.BattleNpc) && !IsHumanizedPet(obj.Address)) continue;
            if(Vector3.Distance(obj.Position, self.Position) > LeashClickRange || !Allowed(obj) || !consents.Leashable(obj)) continue;   // (players: pairs only - LeashConsent.cs)
            if(Horizontal(obj.Position - self.Position).Length() > config.LeashReach) continue;   // (only someone close enough to reach)
            // anywhere on them: over their body (its bones, as thick as the body / the limbs are) - or round the throat
            var distance = BodyUnderMouse(obj.Address, mouse) * bestStart;
            if(leashPoints.CollarPoint(obj.Address, out var throat, out _) && GameGui.WorldToScreen(throat, out var onScreen))
                distance = MathF.Min(distance, Vector2.Distance(onScreen, mouse));
            if(distance < bestDistance) { bestDistance = distance; best = obj.Address; }
        }
        if(best == 0) return false;
        // (the click: ImGui's, or the mouse button itself going down - the game window had it, not ImGui)
        var down = GameInFront() && (GetAsyncKeyState(0x01) & 0x8000) != 0;   // (a click in another window isn't one here)
        var clicked = Dalamud.Bindings.ImGui.ImGui.IsMouseClicked(Dalamud.Bindings.ImGui.ImGuiMouseButton.Left) || (down && !leashMouseWas);
        leashMouseWas = down;
        if(!clicked) return false;
        // (clicked on them, not on a spot: a nipple chain's clamps on the tips - but not while already reaching: the
        // button still down from picking the spot read as a new click here, and lost the spot)
        if(leashes.Reaching != 0 && !leashes.ReachClipped) return true;
        leashes.PickClamps(null);
        // (a throat leash clicked on their crotch: clipped on there - the chastity cage)
        leashes.PickCrotch(Leashes.ThroatType(TypePart(leashes.CarrySkin)) && CrotchPoint(best, out var crotchAt, out _, leashes.MyTune) && GameGui.WorldToScreen(crotchAt, out var crotchOn) &&
            Vector2.Distance(crotchOn, mouse) < 45f * UiScale ? best : 0);
        leashReach.StartLeashReach(best);
        return true;   // (the click is the leash's - not a grab)
    }
}

internal sealed partial class Leashes {
    /// <summary>Your leash hidden right now - before anything lets go of it (putting it away, let go of everything).</summary>
    private void HideMyLeashNow() { if(Objects.LocalPlayer is { } me) HideCarried(me.Address); }
}

internal sealed partial class LeashRopes {
    internal void SayIfNoLeashMinion(nint holder, nint leashed) {
        if(!standInLooks.OwnFailed) return;   // (the plugin brings its own leash)
        if(LeashMinion(holder, leashed) != 0) return;
        Say("[Slappy & Grabby] Penumbra isn't there to show the leash - one of you summons the Wind-Up Leviathan with the Slappy Leash mod on instead.");
    }

    // ------------------------------------------------------------------ the minion

    /// <summary>The leash minion out with these two (either one's): a companion whose skeleton has the leash bones.</summary>
    private unsafe nint LeashMinion(nint holder, nint leashed) {
        // the plugin's own leash for the holder (no minion needed) - asked for here, made on the UI thread
        if(holder != 0) {
            propModels.Want(holder, leashed, leashes.LookOf(holder, leashed));
            var own = propModels.Of(holder, leashed);
            if(own != 0 && MinionPose(own, out _) is var ownPose && ownPose != null && LeashBone(ownPose, "j_leash_00") >= 0) return own;
            if(!standInLooks.OwnFailed) return 0;   // (being made - a moment)
        }
        // (either of them gone: no minion of theirs)
        if(!ObjectAlive(holder)) holder = 0;
        if(!ObjectAlive(leashed)) leashed = 0;
        if(holder == 0 && leashed == 0) return 0;
        uint a = holder != 0 ? ((GameObjectStruct*)holder)->EntityId : 0, b = leashed != 0 ? ((GameObjectStruct*)leashed)->EntityId : 0;
        foreach(var obj in Objects) {
            if(obj.ObjectKind != ObjectKind.Companion) continue;
            // (whose it is: the minion's owner id - or the owner's own minion pointer; your own minion's owner id
            // didn't match the plain one)
            var c = (GameCharacter*)obj.Address;
            var owner = c->CompanionOwnerId;
            var plain = ((GameObjectStruct*)obj.Address)->OwnerId;
            var theirs = (a != 0 && (owner == a || plain == a)) || (b != 0 && (owner == b || plain == b)) ||
                (holder != 0 && (nint)((GameCharacter*)holder)->CompanionData.CompanionObject == obj.Address) ||
                (leashed != 0 && (nint)((GameCharacter*)leashed)->CompanionData.CompanionObject == obj.Address);
            if(!theirs) continue;
            if(MinionPose(obj.Address, out _) is var pose && pose != null && LeashBone(pose, "j_leash_00") >= 0) return obj.Address;
        }
        return 0;
    }

    // ------------------------------------------------------------------ every frame (bone update)

    /// <summary>Every frame, after the hands: the arms holding leashes, and which leashes there are - they're tied on once
    /// every body's where it's going to be (TieLeashes, PhoneCarry.cs).</summary>
    internal void ApplyLeashes(HeldStandIns standIns, nint crotchPicked) {
        var now = DateTime.UtcNow;
        leashArms.Begin();
        ropesNow.Clear();
        using var lent2 = Spare.List(out List<nint> carrying);
        using var lent3 = Spare.List(out List<(nint Who, bool Left, bool Right)> fists);
        using var lentLines = Spare.List(out List<Leashes.Held> lines);
        leashes.LeashesOf(lines, carrying, fists);

        leashArms.PoseLeashFists(fists, leashYanks);
        // (test) the tall bending down to the hand clipping a leash on them - before the arms reach and the leashes are posed
        // (the hand reaches for, and the clip goes to, where the neck ended up)
        leashArms.UpdateLeashBends(leashYanks);
        leashArms.PoseLeashCuffs(lines);
        PoseCarriedLeashes(carrying, standIns, now, crotchPicked);
        QueueAttachedLeashes(lines, standIns, now);
        RecordLeashes(fists, lines);
        standIns.Done(HeldStandIns.Whose.Leashes);
        if(ropes.Count > 0) {
            List<(nint, nint)>? old = null;
            foreach(var (key, rope) in ropes) if((now - rope.SeenAt).TotalSeconds > 2) (old ??= new()).Add(key);
            if(old != null) foreach(var key in old) ropes.Remove(key);
        }
    }

    private unsafe void QueueLeash(HeldStandIns standIns, DateTime now, nint holder, int side, nint leashed, int slot = 0) {
        if(holder == 0) return;
        var minion = LeashMinion(holder, leashed);
        if(minion == 0) return;
        standIns.Add(minion);
        if(minion == propModels.Of(holder, leashed)) propModels.Show(minion, holder, leashed);
        else if(((GameObjectStruct*)minion)->DrawObject is var shown && shown != null && !shown->IsVisible) shown->IsVisible = true;   // (a real minion)
        if(!ropes.TryGetValue((holder, leashed), out var rope)) {
            // (an NPC's copy taking over on the leash - or the real one back: the same leash carries on, no click)
            var other = leashed != 0 ? companions.RealOf(leashed) : 0;
            if(other == 0 && leashed != 0) other = companions.CopyOf(leashed, swappedOnly: false);
            if(other != 0 && ropes.Remove((holder, other), out var carried)) {
                ropes[(holder, leashed)] = rope = carried;
                rope.SeenAt = now;
                ropesNow.Add((rope, holder, side, leashed, minion, slot));
                return;
            }
            ropes[(holder, leashed)] = rope = new LeashRope();
            var reached = holds.ActingNow.Self is { } me && me.Address == holder && leashes.Reaching == leashed;
            if(leashed != 0 && !reached) {
                var type = TypePart(leashes.LookOf(holder, leashed, out var line));
                var popped = type == "plug";
                if(!popped || holds.ActingNow.Self is not { } popper || popper.Address != holder)   // (yours popped as it went on)
                    soundPlayer.Play(popped ? "plug_pop" : "clip_click", (Vector3)((GameObjectStruct*)leashed)->Position + Vector3.UnitY * (popped ? 0.9f : 1.4f), 1, popped ? 0 : 0.75f, source: holder);
                leashArms.BendOnce(leashed, holder, side, type, line);
            }
        }
        rope.SeenAt = now;
        ropesNow.Add((rope, holder, side, leashed, minion, slot));
    }
}

internal sealed partial class LeashArms {
    internal void PoseLeashFists(List<(nint Who, bool Left, bool Right)> fists, LeashYanks leashYanks) {
        // the hands holding leashes (not carrying one): closed round the handles - the arms as animated, or (walking
        // them in front of you) reaching forward a little
        foreach(var (who, left, right) in fists) {
            var front = holds.ActingNow.Self is { } meNow && meNow.Address == who ? leashes.LeashFront : RemoteFor(who) is { Leashes.LeashFrontMode: true };
            var was = frontArmWeight.TryGetValue(who, out var known) ? known : 0;
            var w = Math.Clamp(was + (front ? lastDt : -lastDt) / 0.4f, 0, 1);
            frontArmWeight[who] = w;
            LeashFists(leashYanks, who, left, right, SmoothStep(w), was > 0 && w <= 0);
        }
        using var lent4 = Spare.List(frontArmWeight.Keys, out var heldBefore);
        foreach(var who in heldBefore) {
            var stillHeld = false;
            foreach(var f in fists) if(f.Who == who) stillHeld = true;
            if(!stillHeld) { if(frontArmWeight[who] > 0) LeashFists(leashYanks, who, true, true, 0, true, false); frontArmWeight.Remove(who); }
        }
    }

    internal void PoseLeashCuffs(List<Leashes.Held> lines) {
        // handcuffs: the cuffed ones' hands behind their backs (or in front) - before the leashes go on their wrists
        foreach(var (holder, line, from, far) in lines) {
            if(from == Leashes.Source.GPose || far || holder == 0) continue;
            if(from == Leashes.Source.Mine) leashes.UpdateCuffs(line);
            if(line.Actor != 0 && ObjectAlive(line.Actor) && TypePart(line.Skin) == "cuffs") WantCuffs(line.Actor, line.CuffFront);
        }
        // (being cuffed: their hands behind their back, held out to you, as your hand comes)
        if(leashes.Reaching != 0 && !leashes.ReachClipped && leashes.Carrying && TypePart(leashes.CarrySkin) == "cuffs" && ObjectAlive(leashes.Reaching)) WantCuffs(leashes.Reaching, false);
        UpdateCuffs();
    }

    internal void Carriers(List<nint> carrying, List<nint> carriedBefore) {
        foreach(var who in carrying) if(!carryWeight.ContainsKey(who)) carryWeight[who] = 0;
        carriedBefore.AddRange(carryWeight.Keys);
    }

    internal bool PoseCarriedLeash(nint who, bool wanted, nint crotchPicked) {
        // carried: both forearms out in front, the handle in one hand, the clip in the other
        var w = Math.Clamp(carryWeight[who] + (wanted ? lastDt : -lastDt) / 0.35f, 0, 1);
        carryWeight[who] = w;
        if(!ObjectAlive(who)) { carryWeight.Remove(who); return false; }
        // (yours: the clip hand reaching to a throat - and once clipped on, only that arm eases back, the other
        // has the handle now)
        var mine = holds.ActingNow.Self is { } me && me.Address == who;
        var reachTo = mine && ObjectAlive(leashes.Reaching) ? leashes.Reaching : 0;   // (looked at in the game's update: they can have gone since)
        var reach = !mine || reachTo == 0 ? 0 : leashes.ReachClipped ? 1 : SmoothStep(Math.Clamp(leashes.ReachProgress, 0, 1));
        if(mine && reachTo != 0 && !leashes.ReachClipped) BendWithReach(reachTo, who, 1 - Leashes.HandleSide, SmoothStep(Math.Clamp(leashes.ReachProgress, 0, 1)), crotchPicked);
        var onlyClipArm = false;   // (both arms ease back together - the handle hand closes again as it settles)
        PoseCarryArms(who, SmoothStep(w), w <= 0, onlyClipArm, reachTo, reach);
        if(w <= 0 && !wanted) carryWeight.Remove(who);
        return wanted;
    }

    internal void AimBends() {
        // (where the hands are now, posed: what the bending ones bend toward next frame)
        foreach(var state in leashBends.Values)
            if(ObjectAlive(state.Holder) && FistPoint(state.Holder, state.Side, out var bendHand, out _)) state.Toward = bendHand;
    }

    internal void AddCarriers(List<nint> withLeash) {
        foreach(var who in carryWeight.Keys) if(!withLeash.Contains(who)) withLeash.Add(who);
    }
}

internal sealed partial class LeashRopes {
    private void PoseCarriedLeashes(List<nint> carrying, HeldStandIns standIns, DateTime now, nint crotchPicked) {
        using var lent5 = Spare.List(out List<nint> carriedBefore);
        leashArms.Carriers(carrying, carriedBefore);
        foreach(var who in carriedBefore)
            if(leashArms.PoseCarriedLeash(who, carrying.Contains(who), crotchPicked)) QueueLeash(standIns, now, who, Leashes.HandleSide, 0);
    }

    private void QueueAttachedLeashes(List<Leashes.Held> lines, HeldStandIns standIns, DateTime now) {
        // the leashes on people (after the arms: the handles go where the fists ended up)
        foreach(var (holder, line, from, far) in lines) {
            if(holder == 0 || (from == Leashes.Source.Pair && Client.IsGPosing)) continue;
            if(from == Leashes.Source.GPose && !ObjectAlive(holder)) continue;
            if(line.Actor == 0 || !ObjectAlive(line.Actor)) continue;
            if(far) {
                // Out of sight: keep it, but lay it out afresh when it comes back, without a click.
                if(ropes.TryGetValue((holder, line.Actor), out var away)) { away.SeenAt = now; away.Started = false; }
                continue;
            }
            var shownAs = from == Leashes.Source.Mine ? leashes.InGPose(line.Actor) : line.Actor;
            if(shownAs != 0) QueueLeash(standIns, now, holder, line.Side, shownAs, line.Slot);
        }
    }

    private void RecordLeashes(List<(nint Who, bool Left, bool Right)> fists, List<Leashes.Held> lines) {
        leashArms.AimBends();
        leashYanks.AimYanks();
        // the arms holding leashes: as we leave them, recorded - next frame, what Customize+ did to them is measured
        // against it (and undone)
        using var lent6 = Spare.List(out List<nint> withLeash);
        foreach(var (who, _, _) in fists) withLeash.Add(who);
        leashArms.AddCarriers(withLeash);
        // (and whoever has a clip / clamps on a spot of their skin: where that skin's drawn - after Customize+ & co have
        // sized them - is what the clip goes on, not where it was before that)
        foreach(var (_, line, from, far) in lines) {
            if(far || (from == Leashes.Source.Pair && line.Actor == 0)) continue;
            if(line.SpotRest == null && (from == Leashes.Source.GPose || line.NippleRest == null)) continue;
            if(!withLeash.Contains(line.Actor)) withLeash.Add(line.Actor);
        }
        // (spots measured: every nipple chain's wearer - its clamps go by the skin on their default spot too,
        // MeasuredBodies.cs: only the bones there, not all of theirs. GPose: the copy they're drawn on there)
        if(config.MeasuredSpots) {
            foreach(var (_, line, from, far) in lines) {
                if(far || (from == Leashes.Source.Pair && Client.IsGPosing)) continue;
                var who = from == Leashes.Source.Mine ? leashes.InGPose(line.Actor) : line.Actor;
                if(ObjectAlive(who) && line.Skin.StartsWith("nipple/", StringComparison.Ordinal) && !withLeash.Contains(who)) MeasuredRecord(who);
            }
        }
        foreach(var who in withLeash) {
            if(!ObjectAlive(who)) continue;
            RecordPre(who);
            Follow(who);
        }
    }

    // How each type's 16 bones hang together (the models are made to match: make_leash's leashtypes.py). Each bone points
    // at its Next; Runs are the stretches turned on from one to the next (no twisting flips); Pinned ends are put where
    // they go (the throat, the plug, nipples, wrists - and 15, the handle, in the fist).
    private sealed class LeashTopology {
        public int[] Next = new int[LeashBones];
        public bool[] Pinned = new bool[LeashBones];
        public int[][] Runs = Array.Empty<int[]>();
        public (int A, int B)[] Edges = Array.Empty<(int, int)>();
        public bool Simple;                 // (one straight chain: pulled tight, it's laid out straight)
        public int Tail;                    // (where its one chain to the handle starts: from there on, links can be taken up into the hand)
        public int[] Ends = Array.Empty<int>();
        public bool[] NoBody = new bool[LeashBones];   // (kept off the body: not these, by the ends on it)
    }

    private static LeashTopology MakeTopology(string type) {
        var t = new LeashTopology();
        var edges = new List<(int, int)>();
        void Chain(int from, int to) { for(var i = from; i < to; i++) { t.Next[i] = i + 1; edges.Add((i, i + 1)); } }
        switch(type) {
            case "nipple":
                Chain(0, 2); t.Next[2] = 6; edges.Add((2, 6));
                Chain(3, 5); t.Next[5] = 6; edges.Add((5, 6));
                Chain(6, 15);
                t.Pinned[0] = t.Pinned[3] = true;
                t.Runs = new[] { new[] { 0, 1, 2 }, new[] { 3, 4, 5 }, Enumerable.Range(6, 9).ToArray() };
                t.Tail = 6;
                t.Ends = new[] { 0, 3 };
                for(var i = 0; i <= 7; i++) t.NoBody[i] = true;
                break;
            case "cuffs":
                t.Next[0] = t.Next[1] = 2;
                Chain(2, 15);
                t.Pinned[0] = t.Pinned[1] = t.Pinned[2] = true;
                t.Runs = new[] { Enumerable.Range(2, 13).ToArray() };
                t.Tail = 2;
                t.Ends = new[] { 0, 1, 2 };
                for(var i = 0; i <= 4; i++) t.NoBody[i] = true;
                break;
            default:
                Chain(0, 15);
                t.Pinned[0] = true;
                t.Runs = new[] { Enumerable.Range(0, 15).ToArray() };
                t.Ends = new[] { 0 };
                t.Simple = type is not ("plug" or "cockring");
                if(type is "plug" or "cockring") {
                    // (the plug: bone 0 all of it, in along its own way - its eye at bone 1, held there too: the chain
                    // hangs from the eye, never pulled off it)
                    t.Pinned[1] = true;
                    t.Tail = 1;
                    t.Ends = new[] { 0, 1 };
                    for(var i = 0; i <= 3; i++) t.NoBody[i] = true;
                }
                // (the thin chain: its clip, its ring and the first link hang from the clip - not pushed off the body
                // with the rest. Its links are short: pushed off, the lengths' last rounds didn't bring them back onto
                // the clip, and it came apart from it - more, the further off the body)
                if(type == "thin") for(var i = 0; i <= 2; i++) t.NoBody[i] = true;
                break;
        }
        t.Pinned[LeashBones - 1] = true;
        t.Edges = edges.ToArray();
        return t;
    }

    private readonly Dictionary<string, LeashTopology> topologies = new();
    private LeashTopology TopologyOf(string type) {
        if(!topologies.TryGetValue(type, out var t)) topologies[type] = t = MakeTopology(type);
        return t;
    }

    private readonly record struct LeashEnds(Vector3[] At, Vector3[] Facing, Quaternion?[] Turn);
    private readonly record struct LeashSizes(float Chain, float Hand, float Ring, float HandleLength, float Reel);
    private readonly record struct LeashSpan(bool[] Pinned, int Free, Vector3 End, float Distance, float Link);
    private readonly record struct LeashObstacles(float Floor, RopeGround Ground, float[]? Samples,
        bool Body, Vector3 Chest, Vector3 Hips, float Clearance, Vector3 Outward);

    private unsafe void PoseLeash(LeashRope rope, nint holder, int side, nint leashed, nint minion, int slot = 0) {
        var pose = MinionPose(minion, out var skeleton);
        // (not skipped when the pose is out of sync: a skipped frame drew the leash as modelled, at the minion - gone)
        if(pose == null || skeleton == null) return;
        if(Skeletons.Of(pose) is var rig && rope.Rig != rig) {
            rope.Rig = rig;
            for(var i = 0; i < LeashBones; i++) rope.Index[i] = LeashBoneN(pose, i);
        }
        foreach(var index in rope.Index) if(index < 0) return;
        var type = TypePart(leashes.LookOf(holder, leashed, out var leashedLine));
        var topo = TopologyOf(type);
        if(rope.Type != type) { rope.Type = type; rope.Started = false; }
        if(!leashArms.FistPoint(holder, side, out var grip, out var strapWay)) return;
        // the ends: where each goes - and the way each faces ("up" for its bone), and for some their own way to point
        using var lentAt = Spare.Array(LeashBones, out Vector3[] endAt);
        using var lentFacing = Spare.Array(LeashBones, out Vector3[] endFacing);
        using var lentTurn = Spare.Array(LeashBones, out Quaternion?[] endTurn);
        var ends = new LeashEnds(endAt, endFacing, endTurn);
        if(!FindLeashEnds(rope, topo, holder, side, leashed, leashedLine, grip, ends, out var collar, out var collarFacing)) return;
        // (several in one hand: each handle a little further along the fist, so the loops don't sit inside each other)
        if(slot > 0) grip += strapWay * (slot * 0.018f * (side == 0 ? -1 : 1));
        var dt = Math.Clamp(lastDt, 0.001f, 1f / 30);
        var handleTurn = LeashHandleTurn(rope, side, grip, strapWay, collar, out var handleZ);
        var sizes = LeashSizesFor(holder, leashed, type);
        var link = LeashLink * sizes.Chain;
        FitLeashClip(rope, leashed, ends, grip, collar, collarFacing, sizes, link);
        var ring = grip - handleZ * (type != "retract" ? LeashGrip * sizes.HandleLength : LeashReelGrip * sizes.Reel) * sizes.Hand;
        var span = ShortenLeash(topo, type, holder, leashed, leashedLine, endAt, collar, ring, sizes.Chain, link);
        LayOutLeash(rope, topo, endAt, span.Pinned, collar, ring);

        var floor = (leashed != 0 ? MathF.Min(((GameObjectStruct*)holder)->Position.Y, ((GameObjectStruct*)leashed)->Position.Y) : ((GameObjectStruct*)holder)->Position.Y) + 0.006f;
        // (the real ground under the chain - stairs, ramps: looked up on the UI thread along the line between its ends)
        if(!ropeGrounds.TryGetValue((holder, leashed), out var ground)) ropeGrounds[(holder, leashed)] = ground = new RopeGround();
        ground.A = collar;
        ground.B = ring;
        ground.SeenAt = DateTime.UtcNow;
        var samples = ground.Samples;
        PlaceLeashMinion(minion, skeleton, collar, grip, floor);
        var obstacles = ObstaclesForLeash(holder, leashed, collarFacing, floor, ground, samples);
        RelaxLeash(rope, topo, span, collar, obstacles, dt);
        LeashSound(rope, holder, span, dt);
        WriteLeash(pose, skeleton, rope, topo, leashed, ends, collarFacing, handleTurn, sizes, span);
    }

    private unsafe bool FindLeashEnds(LeashRope rope, LeashTopology topo, nint holder, int side, nint leashed,
        LeashLine? leashedLine, Vector3 grip, LeashEnds ends, out Vector3 collar, out Vector3 collarFacing) {
        var type = rope.Type;
        var (endAt, endFacing, endTurn) = ends;
        collar = default;
        collarFacing = Vector3.UnitZ;
        if(leashed == 0) {
            // (carried: every end in the other fist)
            if(!leashArms.FistPoint(holder, 1 - side, out collar, out _)) return false;
            collarFacing = Vector3.Transform(Vector3.UnitZ, Quaternion.CreateFromAxisAngle(Vector3.UnitY, ((GameObjectStruct*)holder)->Rotation));
            foreach(var e in topo.Ends) { endAt[e] = collar; endFacing[e] = collarFacing; }
        } else if(type == "plug") {
            if(!leashPoints.PlugPoint(leashed, out collar, out var outWay, out var leftWay)) return false;
            collarFacing = outWay;
            endAt[0] = collar;
            endFacing[0] = outWay;
            endTurn[0] = Basis(leftWay, Vector3.Cross(outWay, leftWay), outWay);   // (the plug along its own way in: its bone's z, out)
        } else if(type == "cockring") {
            // the ring round the shaft, its eye on the side the chain hangs from (down, off the shaft)
            if(!ShaftRing(leashed, out collar, out var ringShaft, TuneFor(holder))) return false;
            var ringRim = SafeNormal(-Vector3.UnitY - ringShaft * Vector3.Dot(-Vector3.UnitY, ringShaft), SafeNormal(Vector3.Cross(ringShaft, Vector3.UnitY), Vector3.UnitX));
            var ringAcross = SafeNormal(Vector3.Cross(ringShaft, ringRim), Vector3.UnitX);
            collarFacing = ringRim;
            endAt[0] = collar;
            endFacing[0] = ringRim;
            endTurn[0] = Basis(ringAcross, Vector3.Cross(ringRim, ringAcross), ringRim);   // (its z the way to the eye, its y along the shaft)
        } else if(type == "nipple") {
            if(!NippleEnd(holder, leashed, leashedLine, 0, out var left, out var leftOut) || !NippleEnd(holder, leashed, leashedLine, 1, out var right, out var rightOut)) return false;
            endAt[0] = left; endFacing[0] = leftOut;
            endAt[3] = right; endFacing[3] = rightOut;
            collar = (left + right) / 2;
            collarFacing = SafeNormal(leftOut + rightOut, Vector3.UnitZ);
        } else if(type == "cuffs") {
            if(!WristPoint(leashed, 0, out var left, out var leftAlong) || !WristPoint(leashed, 1, out var right, out var rightAlong)) return false;
            var across = SafeNormal(right - left, Vector3.UnitX);
            Quaternion Cuff(Vector3 along) {
                var x = SafeNormal(across - along * Vector3.Dot(across, along), Vector3.UnitX);
                return Basis(x, Vector3.Cross(along, x), along);
            }
            endAt[0] = left; endTurn[0] = Cuff(leftAlong);
            endAt[1] = right; endTurn[1] = Cuff(rightAlong);
            collar = endAt[2] = (left + right) / 2;
            collarFacing = endFacing[2] = SafeNormal(Vector3.Cross(across, Vector3.UnitY), Vector3.UnitZ);
        } else {
            // (clipped to the crotch - the chastity cage: there; else the throat)
            if(leashedLine is { MinionRest: { } minionSpot }) { if(!leashPoints.MinionSpotNow(leashed, minionSpot, out collar, out collarFacing, TuneFor(holder))) return false; }   // (a minion: its spot)
            // (a spot of its own on their skin: there - if their skin's read; else where it'd be without one)
            else if(leashedLine is { SpotRest: { } ownSpot } && leashPoints.LeashSpotNow(leashed, ownSpot, leashedLine.SpotOut, out collar, out collarFacing)) { }
            else if(leashedLine is { Crotch: true }) { if(!CrotchPoint(leashed, out collar, out collarFacing, TuneFor(holder))) return false; }
            else if(!leashPoints.CollarPoint(leashed, out collar, out collarFacing, ref rope.RingWay, grip)) return false;
            endAt[0] = collar;
            endFacing[0] = collarFacing;
        }
        return true;
    }

    private Quaternion LeashHandleTurn(LeashRope rope, int side, Vector3 grip, Vector3 strapWay, Vector3 collar, out Vector3 handleZ) {
        // the handle hangs from the fist toward the chain (and a little up into the hand)
        var toChain = rope.Started ? rope.At[LeashBones - 2] - grip : collar - grip;
        handleZ = SafeNormal(-SafeNormal(toChain, -Vector3.UnitY) + Vector3.UnitY * 0.5f, Vector3.UnitY);
        var handleX = SafeNormal(strapWay - handleZ * Vector3.Dot(strapWay, handleZ), SafeNormal(Vector3.Cross(Vector3.UnitY, handleZ), Vector3.UnitX));
        if(config.LeashHandleTwist != 0) handleX = Vector3.Transform(handleX, Quaternion.CreateFromAxisAngle(handleZ, config.LeashHandleTwist * MathF.PI / 180));
        // (the fist's across is mirrored between the hands: a reel turned round in the right one - its case and brake
        // button on the thumb's side in both)
        if(rope.Type == "retract" && side == 1) handleX = -handleX;
        return Basis(handleX, Vector3.Cross(handleZ, handleX), handleZ);
    }

    private LeashSizes LeashSizesFor(nint holder, nint leashed, string type) {
        // (the chain sized to the one on it - or, carried, to you; the handle to the hand holding it)
        var holderTune = TuneFor(holder);   // (theirs, for a pair's leash - drawn as on their screen)
        // (and the holder's own "chain scale" on top of that: the links bigger / smaller - not the handle)
        var chainScale = Client.IsGPosing || (holds.ActingNow.Self is { } meScaling && meScaling.Address == holder) ? config.LeashChainScale
            : RemoteFor(holder) is { } scaler && float.IsFinite(scaler.Leashes.LeashChainScale) ? scaler.Leashes.LeashChainScale : 1f;
        var size = Math.Clamp(holderTune.Size * leashes.LeashBodyScale(leashed != 0 ? leashed : holder) * Math.Clamp(chainScale, 0.5f, 2f), 0.1f, 8f);
        var handSize = Math.Clamp(holderTune.Size * leashes.LeashBodyScale(holder), 0.2f, 4f);
        var ringSize = Math.Clamp(holderTune.RingSize, 0.3f, 3f);
        // (the reel case isn't a loop: its own size, not the loop's shorter / wider)
        var loopHandle = type != "retract";
        var handleLong = loopHandle ? Math.Clamp(config.LeashHandleLength, 0.3f, 1.5f) : 1f;
        var reel = Math.Clamp(config.LeashReelSize, 0.3f, 3f);
        return new(size, handSize, ringSize, handleLong, reel);
    }

    private static void FitLeashClip(LeashRope rope, nint leashed, LeashEnds ends, Vector3 grip, Vector3 collar,
        Vector3 collarFacing, LeashSizes sizes, float link) {
        var type = rope.Type;
        var at = rope.At;
        var (endAt, endFacing, endTurn) = ends;
        var (size, _, ringSize, _, _) = sizes;
        // (the thin chain: its clip's bone set back from the spot along the way the chain leaves it - its clip modelled
        // 4.2 cm out from its bone, so it hung that far off the collar, and swung further off with every turn of that bone)
        if(type == "thin") {
            var away = rope.Started ? SafeNormal(at[1] - at[0], -collarFacing) : SafeNormal(grip - endAt[0], -collarFacing);
            endAt[0] -= away * (ThinClipBack * size);
        }
        if(type == "cockring" && leashed != 0) {
            // the ring's bone: its middle on the shaft (bone 0's head that far back from its eye, as modelled, sized)
            var rimWay = Vector3.Transform(Vector3.UnitZ, endTurn[0] ?? Quaternion.Identity);
            var eye = endAt[0] + rimWay * (RingEyeOut * size * ringSize);
            endAt[1] = eye; endFacing[1] = endFacing[0];
            endAt[0] = eye - rimWay * (link * ringSize);
        }
        if((type == "plug" || type == "cockring") && leashed == 0) {
            // carried: held upright in the other fist by its neck - the bulb (the ring) up out of the top of the fist, its
            // eye under the fist and the chain hanging from it (bone 0's z: down)
            var down = -Vector3.UnitY;
            var across = SafeNormal(Vector3.Cross(collarFacing, down), Vector3.UnitX);
            var eyeAt = collar + down * ((type == "plug" ? 0.026f : 0.012f) * size);
            endAt[1] = eyeAt; endFacing[1] = collarFacing;
            endAt[0] = eyeAt - down * link;
            endTurn[0] = Basis(across, Vector3.Cross(down, across), down);
        } else if(type == "plug") {
            // the plug's bone from deep in to its eye (the flange where the plug point is, the eye just past it)
            var way = endTurn[0] is { } plugTurn ? Vector3.Transform(Vector3.UnitZ, plugTurn) : SafeNormal(collarFacing, Vector3.UnitZ);
            var eye = endAt[0] + way * (PlugEyeOut * size);
            endAt[1] = eye; endFacing[1] = endFacing[0];
            endAt[0] = eye - way * link;
            if(endTurn[0] == null) endTurn[0] = Basis(SafeNormal(Vector3.Cross(Vector3.UnitY, way), Vector3.UnitX), Vector3.Cross(way, SafeNormal(Vector3.Cross(Vector3.UnitY, way), Vector3.UnitX)), way);
        }
    }

    private LeashSpan ShortenLeash(LeashTopology topo, string type, nint holder, nint leashed, LeashLine? leashedLine,
        Vector3[] endAt, Vector3 collar, Vector3 ring, float size, float link) {
        var last = LeashBones - 1;
        var span = Vector3.Distance(collar, ring);
        // a reel: the cord as long as it needs to be (up to as far as it goes) - nearly straight, never a heap of slack
        if(type == "retract") link = Math.Clamp(span / last * 1.03f, 0.015f * size, Math.Max(config.LeashRetractMax, 0.5f) / last);
        endAt[last] = ring;
        // free mode: the chain shortened - its hand end taken up into the holder's hand, what's left of it hanging free
        // from the handle
        var pinned = topo.Pinned;
        var free = last;   // (how many links hang free)
        var freeEnd = ring;
        {
            // (GPose: nobody walks anywhere - as short as free mode's)
            var holderFree = Client.IsGPosing || (holds.ActingNow.Self is { } meHolding && meHolding.Address == holder ? leashes.LeashFree : RemoteFor(holder) is { Leashes.LeashMode: 2 });
            var wound = 0;
            // (every type but the reel, which winds itself in: from the handle back along its one chain - two links of
            // that always left, past where it forks or meets what it's clipped to)
            // (every mode: free - as short as 10%; walking them - no shorter than the 30% they walk at)
            if(leashed != 0 && type != "retract" && leashedLine != null)
                wound = Math.Clamp((int)MathF.Round((1 - Math.Clamp(leashedLine.Length, holderFree ? 0.1f : 0.3f, 1f)) * (last - 1)), 0, Math.Max(last - topo.Tail - 2, 0));
            if(wound > 0) {
                pinned = (bool[])topo.Pinned.Clone();
                free = last - wound;
                // (taken up into the hand: those links all at the handle's ring, shrunk away to nothing - the chain
                // just comes out of the hand shorter. Wound round the fist they showed as a few stiff straight pieces)
                for(var i = free; i < last; i++) { endAt[i] = ring; pinned[i] = true; }
                freeEnd = endAt[free];
            }
        }
        var freeSpan = Vector3.Distance(collar, freeEnd);
        return new(pinned, free, freeEnd, freeSpan, link);
    }

    private static void LayOutLeash(LeashRope rope, LeashTopology topo, Vector3[] endAt, bool[] pinned, Vector3 collar, Vector3 ring) {
        var at = rope.At;
        var was = rope.Was;
        var last = LeashBones - 1;
        // (new, or a jump - a teleport, a redraw: laid out straight between the ends)
        var far = !rope.Started || Vector3.Distance(at[last], ring) > 3;
        foreach(var e in topo.Ends) if(Vector3.Distance(at[e], endAt[e]) > 3) far = true;
        if(far) {
            for(var i = 0; i < LeashBones; i++) {
                var steps = 0;
                for(var k = i; k != last && steps < LeashBones; k = topo.Next[k]) steps++;
                var f = 1 - steps / (float)last;
                at[i] = was[i] = Vector3.Lerp(collar, ring, f) - Vector3.UnitY * 0.05f * MathF.Sin(MathF.PI * f);
            }
            rope.Started = true;
        }
        for(var i = 0; i < LeashBones; i++) if(pinned[i]) at[i] = was[i] = endAt[i];
    }

    private unsafe void PlaceLeashMinion(nint minion, Skeleton* skeleton, Vector3 collar, Vector3 grip, float floor) {
        // the minion kept between the two: the game culls it by where it stands - wandered off (or off screen while
        // the leash isn't), the whole leash vanished with it
        if(standIns.IsOne(minion)) {
            // (the plugin's own: held up in the middle of the leash and made big - the game culls it by where it stands and
            // how big its model is. Pinned on the floor (and minion-sized), looking at the hand or the neck from close up
            // the leash vanished. Its bones are posed against its size, so it's drawn the same)
            var middle = (collar + grip) / 2;
            var reachOfIt = Vector3.Distance(collar, grip);
            PlaceStandIn(minion, skeleton, middle, Math.Clamp(1 + reachOfIt * 1.5f, 2f, 25f));
        } else PinMinion(minion, new Vector3((collar.X + grip.X) / 2, floor - 0.006f, (collar.Z + grip.Z) / 2));
    }

    private LeashObstacles ObstaclesForLeash(nint holder, nint leashed, Vector3 collarFacing, float floor, RopeGround ground, float[]? samples) {
        // the leashed one's body: the chain kept off it (a round shape from the chest down to the hips)
        Vector3 chestAt = default, hipAt = default;
        var bodyScale = 1f;
        var body = leashed != 0 && TorsoLine(leashed, out chestAt, out hipAt, out bodyScale);
        // (how far off it: the holder's own setting - a pair's leash drawn as on their screen)
        var keepsOff = Client.IsGPosing || (holds.ActingNow.Self is { } meKeeping && meKeeping.Address == holder) ? config.LeashClearance
            : RemoteFor(holder) is { } keeper && float.IsFinite(keeper.Leashes.LeashClearance) ? keeper.Leashes.LeashClearance : config.LeashClearance;
        var clearance = keepsOff * bodyScale;
        return new(floor, ground, samples, body, chestAt, hipAt, clearance, collarFacing);
    }

    private static void RelaxLeash(LeashRope rope, LeashTopology topo, LeashSpan span, Vector3 collar, LeashObstacles obstacles, float dt) {
        var at = rope.At;
        var was = rope.Was;
        var (pinned, free, freeEnd, freeSpan, link) = span;
        for(var i = 0; i < LeashBones; i++) rope.Before[i] = at[i];
        if(topo.Simple && freeSpan >= link * free * 0.999f) {
            // pulled tight (or further than it reaches): straight, the links spread evenly
            for(var i = 1; i < free; i++) { at[i] = Vector3.Lerp(collar, freeEnd, i / (float)free); was[i] = at[i]; }
        } else {
            var gravity = new Vector3(0, -9.8f * dt * dt, 0);
            for(var i = 0; i < LeashBones; i++) {
                if(pinned[i]) continue;
                var moved = (at[i] - was[i]) * 0.97f;
                was[i] = at[i];
                at[i] += moved + gravity;
            }
            // (the last few rounds: the links' lengths only - a link pushed off the body further than it reaches came
            // apart from the one before it: the chain off its clip. Held together comes first; kept off, as far as that allows)
            for(var round = 0; round < 30; round++) {
                foreach(var (a, b) in topo.Edges) {
                    var d = at[b] - at[a];
                    var length = d.Length();
                    if(length < 1e-6f) continue;
                    var fix = d * ((length - link) / length);
                    bool pa = pinned[a], pb = pinned[b];
                    if(pa && pb) continue;
                    if(pa) at[b] -= fix;
                    else if(pb) at[a] += fix;
                    else { at[a] += fix * 0.5f; at[b] -= fix * 0.5f; }
                }
                KeepLeashClear(at, pinned, topo, obstacles, round);
            }
        }
    }

    private static void KeepLeashClear(Vector3[] at, bool[] pinned, LeashTopology topo, in LeashObstacles obstacles, int round) {
        var (floor, ground, samples, body, chestAt, hipAt, clearance, collarFacing) = obstacles;
        for(var i = 0; i < LeashBones; i++) {
            if(pinned[i]) continue;
            var under = samples != null ? GroundAlong(ground, samples, at[i]) + 0.006f : floor;
            if(at[i].Y < under) at[i].Y = under;
            if(body && round < 24 && !topo.NoBody[i]) at[i] = OutOfBody(at[i], chestAt, hipAt, clearance, collarFacing);
        }
    }

    private void LeashSound(LeashRope rope, nint holder, LeashSpan span, float dt) {
        var at = rope.At;
        var last = LeashBones - 1;
        // the sounds: links jingling as the chain moves, a snap as it's pulled tight (a chain's - not leather, not a cord)
        var moved = 0f;
        for(var i = 0; i < last; i++) moved += Vector3.Distance(at[i], rope.Before[i]);
        var speed = moved / last / dt;
        rope.Motion += (Math.Clamp(speed, 0, 5) - rope.Motion) * (1 - MathF.Exp(-dt * 6));
        var nowSeconds = clock.Elapsed.TotalSeconds;
        var tight = span.Distance >= span.Link * span.Free * 0.97f;
        var middle = at[LeashBones / 2];
        if(Leashes.Chainy(rope.Type)) {
            if(tight && !rope.WasTight && nowSeconds - rope.TautAt > 1.2) { rope.TautAt = nowSeconds; soundPlayer.PlayOf("chain_taut", 2, middle, 0.8f, holder); }
            if(rope.Motion > 0.25f && nowSeconds >= rope.NextJingle) {
                rope.NextJingle = nowSeconds + 0.3 + random.NextDouble() * 0.35;
                soundPlayer.PlayOf("chain_soft", 5, middle, Math.Clamp(rope.Motion / 1.5f, 0.25f, 0.8f), holder);
            }
        }
        rope.WasTight = tight;
    }

    private static void LeashTurns(LeashTopology topo, Vector3[] at, LeashEnds ends, Vector3 collarFacing, Quaternion handleTurn, Quaternion[] turns) {
        // the bones: each run's links from their heads toward the next (turned on from the one before - no twisting
        // flips); a run's first turned by its end's facing (or the end's own turn: the plug, the cuffs)
        var (_, endFacing, endTurn) = ends;
        var last = LeashBones - 1;
        using var lentDone = Spare.Array(LeashBones, out bool[] done);
        foreach(var run in topo.Runs) {
            Quaternion turn = default;
            var dir = Vector3.UnitZ;
            for(var n = 0; n < run.Length; n++) {
                var i = run[n];
                var next = SafeNormal(at[topo.Next[i]] - at[i], n == 0 ? -endFacing[i] : dir);
                if(n == 0) {
                    if(endTurn[i] is { } own) { turn = own; next = Vector3.Transform(Vector3.UnitZ, own); }
                    else {
                        var facing = endFacing[i] == Vector3.Zero ? collarFacing : endFacing[i];
                        var side0 = SafeNormal(Vector3.Cross(facing, next), SafeNormal(Vector3.Cross(Vector3.UnitY, next), Vector3.UnitX));
                        turn = Basis(side0, Vector3.Cross(next, side0), next);
                    }
                } else turn = Quaternion.Normalize(FromTo(dir, next) * turn);
                dir = next;
                turns[i] = turn;
                done[i] = true;
            }
        }
        for(var i = 0; i < last; i++) if(!done[i]) turns[i] = endTurn[i] ?? Quaternion.Identity;
        turns[last] = handleTurn;
    }

    private unsafe void WriteLeash(hkaPose* pose, Skeleton* skeleton, LeashRope rope, LeashTopology topo, nint leashed,
        LeashEnds ends, Vector3 collarFacing, Quaternion handleTurn, LeashSizes sizes, LeashSpan span) {
        var type = rope.Type;
        var at = rope.At;
        var last = LeashBones - 1;
        var loopHandle = type != "retract";
        var (size, handSize, ringSize, handleLong, reel) = sizes;
        var free = span.Free;
        var link = span.Link;
        var root = skeleton->Transform;
        var rootAt = (Vector3)root.Position;
        Quaternion rootTurn = root.Rotation;
        var rootScale = MathF.Max(root.Scale.Y, 0.01f);
        var toModel = Quaternion.Inverse(rootTurn);
        using var lentTurns = Spare.Array(LeashBones, out Quaternion[] turns);
        LeashTurns(topo, at, ends, collarFacing, handleTurn, turns);
        for(var i = 0; i < LeashBones; i++) {
            var bone = BoneAt(pose, rope.Index[i], hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            var t = Vector3.Transform(at[i] - rootAt, toModel) / rootScale;
            var q = Quaternion.Normalize(toModel * turns[i]);
            var k = (i == last ? handSize : size) / rootScale;   // (real size - times the size setting - however big the minion's drawn)
            var thick = i == last ? k : k * Math.Clamp(config.LeashThickness, 0.2f, 4f);   // (the chain's links: thicker / thinner)
            bone->Translation.X = t.X; bone->Translation.Y = t.Y; bone->Translation.Z = t.Z; bone->Translation.W = 1;
            bone->Rotation.X = q.X; bone->Rotation.Y = q.Y; bone->Rotation.Z = q.Z; bone->Rotation.W = q.W;
            if(i == last) {
                // the hand loop: shorter and wider than modelled (a hand fits in it), the strap thicker across
                if(loopHandle) {
                    bone->Scale.X = k * Math.Clamp(config.LeashHandleWidth, 0.5f, 3f);
                    bone->Scale.Y = k * Math.Clamp(config.LeashHandleThick, 0.5f, 6f);
                    bone->Scale.Z = k * handleLong;
                } else { bone->Scale.X = bone->Scale.Y = bone->Scale.Z = k * reel; }   // (the reel: its own size, round the grip)
            } else {
                // (taken up into the hand: not there to see)
                if(i >= free) { bone->Scale.X = bone->Scale.Y = bone->Scale.Z = 0.0001f; bone->Scale.W = 1; continue; }
                bone->Scale.X = thick; bone->Scale.Y = thick;
                if(i == 0 && type == "cockring" && leashed != 0) { bone->Scale.X = bone->Scale.Y = bone->Scale.Z = k * ringSize; bone->Scale.W = 1; continue; }   // (the ring: its own size)
                // (a reel's cord stretched to its links' length now)
                bone->Scale.Z = type == "retract" ? link / LeashLink / rootScale : k;
            }
            bone->Scale.W = 1;
        }
    }
}

internal sealed partial class LeashArms {
    // ---- handcuffs: the cuffed one's arms - wrists together behind the back (or in front), eased in and out
    private sealed class CuffState { public float Weight; public bool Front, Seen; }
    private readonly Dictionary<nint, CuffState> cuffs = ByAddress.Map<CuffState>();

    private void WantCuffs(nint who, bool front) {
        if(!cuffs.TryGetValue(who, out var state)) cuffs[who] = state = new CuffState();
        state.Front = front;
        state.Seen = true;
    }

    private void UpdateCuffs() {
        List<nint>? gone = null;
        foreach(var (who, state) in cuffs) {
            var was = state.Weight;
            state.Weight = Math.Clamp(state.Weight + (state.Seen ? lastDt : -lastDt) / 0.5f, 0, 1);
            var done = state.Weight <= 0;
            if(ObjectAlive(who) && (state.Weight > 0 || was > 0)) CuffArms(who, SmoothStep(state.Weight), state.Front, done);
            if(done && !state.Seen) (gone ??= new()).Add(who);
            state.Seen = false;
        }
        if(gone != null) foreach(var who in gone) cuffs.Remove(who);
    }

    /// <summary>The arms: both wrists brought together (a cuff's width apart) at the small of the back, or in front of
    /// the hips - the elbows out - blended with the animation by <paramref name="weight"/>.</summary>
    private unsafe void CuffArms(nint actor, float weight, bool front, bool done) {
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0) return;
        var body = HandBody(actor);
        var touched = new HashSet<int>();
        var starts = new Dictionary<int, hkQsTransformf>();
        var uppers = new int[2];
        for(var side = 0; side < 2; side++) {
            uppers[side] = BoneIndex(body, pose, $"j_ude_a_{SideName[side]}");
            if(uppers[side] < 0) return;
            foreach(var index in Subtree(body, pose, uppers[side])) {
                var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
                if(bone == null) continue;
                var start = bones.StartLowered(body, actor, index, *bone);
                *bone = start;
                starts[index] = start;
            }
        }
        if(done) {
            foreach(var index in starts.Keys) if(!bones.Lowered(actor, index)) body.Last.Remove(index);
            return;
        }
        if(!Read(pose, BoneIndex(body, pose, "j_kosi"), out var hips, out _) || !Read(pose, BoneIndex(body, pose, "j_kubi"), out var neck, out _)) return;
        var scale = Math.Clamp(Vector3.Distance(hips, neck) / 0.55f, 0.4f, 2f);
        var centre = front ? hips + new Vector3(0, config.LeashCuffFrontUp, config.LeashCuffFrontOut) * scale
                           : hips + new Vector3(0, config.LeashCuffBackUp, -config.LeashCuffBackOut) * scale;
        for(var side = 0; side < 2; side++) {
            var s = SideName[side];
            var outward = side == 0 ? 1f : -1f;   // (model +X: their left)
            int fore = BoneIndex(body, pose, $"j_ude_b_{s}"), hand = BoneIndex(body, pose, $"j_te_{s}");
            if(fore < 0 || hand < 0) continue;
            var goal = centre + new Vector3(outward * 0.07f * scale, 0, 0);
            var pole = front ? new Vector3(outward, -0.4f, -0.3f) : new Vector3(outward, -0.2f, -0.8f);
            ReachArm(body, pose, uppers[side], fore, hand, goal, pole, touched);
        }
        foreach(var (index, start) in starts) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            if(weight < 0.999f && touched.Contains(index)) *bone = Blend(start, *bone, weight);
            bones.RememberLowered(body, actor, index, start, *bone, touched.Contains(index));
        }
        bones.NoteLowered(actor, touched);   // (the phone's turn takes them along - not puts them back)
    }
}

internal sealed partial class Leashes {
    internal LeashTune MyTune => myTune();
    internal nint CrotchPicked => crotchPicked;
    internal void PickCrotch(nint actor) => crotchPicked = actor;

    private ClipSpot PickedSpot(nint actor) => new(crotchPicked == actor,
        minionPicked is { } minion && minion.Actor == actor ? minion.Spot : null,
        nipplePicked is { } nipple && nipple.Actor == actor ? nipple.Spot : null);

    internal bool PickedClip(LeashPoints leashPoints, nint actor, out Vector3 point) {
        var spot = PickedSpot(actor);
        return leashPoints.ClipSpot(actor, TypePart(CarrySkin), out point, MyTune, spot.Crotch, spot.Minion, spot.Nipple);
    }

    // The reach still needs the spot until the clip goes on.
    private ClipSpot TakePickedSpot(nint actor) {
        var spot = PickedSpot(actor);
        nipplePicked = null;
        minionPicked = null;
        crotchPicked = 0;
        return spot;
    }

    private nint crotchPicked;   // (clipping a throat leash on: clicked on their crotch - it goes there)
}

internal sealed partial class LeashArms {
    /// <summary>Carrying the leash: upper arms down at the sides, forearms straight out in front (elbows at 90), the
    /// hands closed - blended with the animation by <paramref name="weight"/>. <paramref name="done"/>: eased right out -
    /// what was written is forgotten.</summary>
    private unsafe void PoseCarryArms(nint actor, float weight, bool done, bool onlyClipArm = false, nint reachTo = 0, float reach = 0) {
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0) return;
        var body = HandBody(actor);
        var touched = new HashSet<int>();
        var starts = new Dictionary<int, hkQsTransformf>();
        var uppers = new int[2];
        var clipSide = 1 - Leashes.HandleSide;
        var sides = onlyClipArm ? 1 : 2;
        for(var k = 0; k < sides; k++) {
            var side = onlyClipArm ? clipSide : k;
            uppers[side] = BoneIndex(body, pose, $"j_ude_a_{SideName[side]}");
            if(uppers[side] < 0) return;
            foreach(var index in Subtree(body, pose, uppers[side])) {
                var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
                if(bone == null) continue;
                var start = bones.StartLowered(body, actor, index, *bone);
                *bone = start;
                starts[index] = start;
            }
        }
        if(done) {
            foreach(var index in starts.Keys) if(!bones.Lowered(actor, index)) body.Last.Remove(index);
            return;
        }
        for(var k = 0; k < sides; k++) {
            var side = onlyClipArm ? clipSide : k;
            var s = SideName[side];
            int upper = uppers[side], fore = BoneIndex(body, pose, $"j_ude_b_{s}"), hand = BoneIndex(body, pose, $"j_te_{s}");
            var outward = side == 0 ? 1f : -1f;   // (model +X: the character's left)
            if(!Read(pose, upper, out var shoulder, out _) || !Read(pose, fore, out var elbow, out _)) continue;
            static float Tan(float degrees) => MathF.Tan(Math.Clamp(degrees, -85f, 85f) * MathF.PI / 180);
            var hand01 = side == Leashes.HandleSide ? 0 : 1;   // (the settings: [0] the handle hand, [1] the clip hand)
            float At(float[] values, float fallback) => values is { Length: 2 } ? values[hand01] : fallback;
            var upperWay = Vector3.Normalize(new Vector3(outward * Tan(config.CarryUpperOut), -1f, Tan(config.CarryUpperForward)));
            RotateSubtree(body, pose, upper, shoulder, FromTo(elbow - shoulder, upperWay), touched);
            if(!Read(pose, fore, out elbow, out _) || !Read(pose, hand, out var wrist, out _)) continue;
            var foreWay = Vector3.Normalize(new Vector3(-outward * Tan(config.CarryForeIn), Tan(config.CarryForeUp), 1f));   // (straight out: the hands a shoulder width apart)
            RotateSubtree(body, pose, fore, elbow, FromTo(wrist - elbow, foreWay), touched);
            // clipping it on: this hand goes to their throat (stopping just short of it - the clip's in the fist)
            if(side == clipSide && reachTo != 0 && reach > 0 && leashes.PickedClip(leashPoints, reachTo, out var throatWorld) &&
               Root(actor, out var rootAt, out var rootTurn, out var rootScale) && Read(pose, upper, out shoulder, out _) && Read(pose, hand, out wrist, out _)) {
                var throat = Vector3.Transform(throatWorld - rootAt, Quaternion.Inverse(rootTurn)) / rootScale;
                var goal = throat - SafeNormal(throat - shoulder, Vector3.UnitZ) * 0.07f;
                ReachArm(body, pose, upper, fore, hand, Vector3.Lerp(wrist, goal, reach), new Vector3(outward * 0.6f, -1f, -0.2f), touched);
                foreWay = Read(pose, fore, out elbow, out _) && Read(pose, hand, out wrist, out _) ? SafeNormal(wrist - elbow, foreWay) : foreWay;
            }
            // the hand: fingers on forward, the palm turned in (toward the other hand) and a little up
            if(handPoser.PalmNormal(body, pose, side, out var palm, out var fingers, out _) && Read(pose, hand, out wrist, out _)) {
                var wantFingers = Vector3.Normalize(foreWay + new Vector3(-outward * Tan(At(config.CarryWristIn, hand01 == 0 ? -29f : -22f)), Tan(At(config.CarryWristUp, hand01 == 0 ? -53f : 0f)), 0));
                // (the palm: facing the other hand, turned up by the roll - about the way the fingers point)
                var roll = At(config.CarryPalmRoll, hand01 == 0 ? 77f : -16f) * MathF.PI / 180;
                var inward = new Vector3(-outward, 0, 0);
                var inwardFlat = SafeNormal(inward - wantFingers * Vector3.Dot(inward, wantFingers), inward);
                var upFlat = SafeNormal(Vector3.Cross(wantFingers, inwardFlat) * -outward, Vector3.UnitY);
                if(Vector3.Dot(upFlat, Vector3.UnitY) < 0) upFlat = -upFlat;
                var wantPalm = Vector3.Normalize(inwardFlat * MathF.Cos(roll) + upFlat * MathF.Sin(roll));
                RotateSubtree(body, pose, hand, wrist, TurnFrame(fingers, palm, wantFingers, wantPalm), touched);
            }
            LeashGripFingers(body, pose, side, touched);
            if(config.CancelArmChanges && BodyFor(actor).LocalDelta != null) CancelLeashArm(actor, body, pose, side, touched);
        }
        foreach(var (index, start) in starts) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            if(weight < 0.999f && touched.Contains(index)) *bone = Blend(start, *bone, weight);
            bones.RememberLowered(body, actor, index, start, *bone, touched.Contains(index));
        }
        bones.NoteLowered(actor, touched);   // (the phone's turn takes them along - not puts them back)
    }

    /// <summary>A hand closed tight round a leash's strap: the fist round a handle, the fingers curled on in further
    /// (a strap's much thinner than what that grip was made for).</summary>
    internal unsafe void LeashGripFingers(Body body, hkaPose* pose, int side, HashSet<int> touched) {
        handPoser.GripFingersPose(body, pose, side, touched, 0);
        if(!handPoser.HandFrame(body, pose, side, out var f, out var n, out _)) return;
        var s = SideName[side];
        // the thumb: each joint bent on toward the palm side (about its own crosswise axis)
        var thumbCurl = config.LeashThumbCurl * MathF.PI / 180;
        if(MathF.Abs(thumbCurl) > 0.001f)
            foreach(var (part, next, share) in new[] { ("j_oya_a", "j_oya_b", 0.45f), ("j_oya_b", "iv_oya_c", 0.55f) }) {
                int index = BoneIndex(body, pose, $"{part}_{s}"), nextIndex = BoneIndex(body, pose, $"{next}_{s}");
                if(index < 0 || !Read(pose, index, out var at, out _)) continue;
                var along = nextIndex >= 0 && Read(pose, nextIndex, out var nextAt, out _) ? SafeNormal(nextAt - at, f) : f;
                var bendAxis = SafeNormal(Vector3.Cross(along, n), Vector3.UnitX);
                RotateSubtree(body, pose, index, at, Quaternion.CreateFromAxisAngle(bendAxis, thumbCurl * share), touched);
            }
        var curl = config.LeashGripCurl * MathF.PI / 180;
        if(MathF.Abs(curl) < 0.001f) return;
        var axis = SafeNormal(Vector3.Cross(f, n), Vector3.UnitX);   // (turning the fingers toward the palm)
        foreach(var finger in new[] { "j_hito", "j_naka", "j_kusu", "j_ko" })
            foreach(var (part, share) in new[] { ("a", 0.4f), ("b", 0.6f) }) {
                var index = BoneIndex(body, pose, $"{finger}_{part}_{s}");
                if(index >= 0 && Read(pose, index, out var at, out _))
                    RotateSubtree(body, pose, index, at, Quaternion.CreateFromAxisAngle(axis, curl * share), touched);
            }
    }

    /// <summary>Customize+ & co's turns on this arm (down to the fingers) undone, so it's drawn just as posed here.</summary>
    private unsafe void CancelLeashArm(nint actor, Body body, hkaPose* pose, int side, HashSet<int> touched) {
        var s = SideName[side];
        int upper = BoneIndex(body, pose, $"j_ude_a_{s}"), hand = BoneIndex(body, pose, $"j_te_{s}");
        if(upper < 0) return;
        // (where the fist is as posed - read now: once Customize+'s turns are undone the bones are set off the other way
        // (it turns them back into place after us), and the handle went where the hand isn't drawn)
        var fist = FistPoint(actor, side, out var fistAt, out var strap);
        if(!CancelAfterUs(BodyFor(actor), body, pose, upper, hand, out _, fingers: false)) return;
        if(fist) {
            var known = LeashHand(actor, side, out var handAt, out var handTurn);
            leashFistPosed[(actor, side)] = (fistAt, strap, handAt, handTurn, known);
        }
        foreach(var index in Subtree(body, pose, upper)) touched.Add(index);
        leashCancelled.Add(actor);
    }

    private readonly HashSet<nint> leashCancelled = new();
    private readonly Dictionary<(nint, int), (Vector3 At, Vector3 Strap, Vector3 HandAt, Quaternion HandTurn, bool Known)> leashFistPosed = new();   // (this frame: fists as posed, before Customize+ was undone)   // (this frame: whose arms had Customize+ undone - measured again next frame)

    private readonly Dictionary<nint, float> frontArmWeight = ByAddress.Map<float>();   // (walking them in front: how far the arms are forward, eased)

    /// <summary>Hands holding leash handles: closed in fists - the arms as animated, or swung forward a little (by
    /// <paramref name="forward"/>: walking them in front of you).</summary>
    private unsafe void LeashFists(LeashYanks leashYanks, nint actor, bool left, bool right, float forward = 0, bool done = false, bool grip = true) {
        if(!ObjectAlive(actor)) return;
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0) return;
        var body = HandBody(actor);
        var touched = new HashSet<int>();
        var starts = new Dictionary<int, hkQsTransformf>();
        // (Customize+'s own turns on the arm / hand undone - as for hands holding hands - else a profile turning the hand
        // swings the fist away from the handle after we've put it there)
        var cancel = !done && config.CancelArmChanges && BodyFor(actor).LocalDelta != null;
        float jerkLeft = left ? leashYanks.YankArmNow(actor, 0) : 0, jerkRight = right ? leashYanks.YankArmNow(actor, 1) : 0;
        var arms = forward > 0 || done || cancel || jerkLeft > 0 || jerkRight > 0;
        if(arms)
            for(var side = 0; side < 2; side++) {
                if(side == 0 ? !left : !right) continue;
                var upper = BoneIndex(body, pose, $"j_ude_a_{SideName[side]}");
                if(upper < 0) continue;
                foreach(var index in Subtree(body, pose, upper)) {
                    var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
                    if(bone == null) continue;
                    var start = bones.StartLowered(body, actor, index, *bone);
                    *bone = start;
                    starts[index] = start;
                }
            }
        if(done) {
            // (back as animated: nothing of ours left on the arms)
            foreach(var index in starts.Keys) if(!bones.Lowered(actor, index)) body.Last.Remove(index);
            arms = false;
            forward = 0;
        }
        for(var side = 0; side < 2; side++) {
            if(side == 0 ? !left : !right) continue;
            var jerk = side == 0 ? jerkLeft : jerkRight;
            if(forward > 0 || jerk > 0) {
                // the arm swung forward at the shoulder, the forearm on up a bit more (turned about the body's side to side);
                // a yank: the arm jerked back, the elbow bending (the hand pulled up and back)
                var s = SideName[side];
                int upper = BoneIndex(body, pose, $"j_ude_a_{s}"), fore = BoneIndex(body, pose, $"j_ude_b_{s}");
                var upperAngle = -config.LeashFrontArm * forward + config.LeashYankArm * jerk;
                var foreAngle = -config.LeashFrontForearm * forward - config.LeashYankArm * 1.4f * jerk;
                if(upper >= 0 && Read(pose, upper, out var shoulder, out _))
                    RotateSubtree(body, pose, upper, shoulder, Quaternion.CreateFromAxisAngle(Vector3.UnitX, upperAngle * MathF.PI / 180), touched);
                if(fore >= 0 && Read(pose, fore, out var elbow, out _))
                    RotateSubtree(body, pose, fore, elbow, Quaternion.CreateFromAxisAngle(Vector3.UnitX, foreAngle * MathF.PI / 180), touched);
            }
            if(grip) LeashGripFingers(body, pose, side, touched);
        }
        if(cancel)
            for(var side = 0; side < 2; side++)
                if(side == 0 ? left : right) CancelLeashArm(actor, body, pose, side, touched);
        if(!arms) return;
        foreach(var (index, start) in starts) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            bones.RememberLowered(body, actor, index, start, *bone, touched.Contains(index));
        }
        bones.NoteLowered(actor, touched);   // (the phone's turn takes them along - not puts them back)
    }
}

internal sealed partial class LeashRopes {
    private static unsafe void PinMinion(nint minion, Vector3 at) {
        var obj = (GameObjectStruct*)minion;
        obj->Position = at;
        var draw = obj->DrawObject;
        if(draw != null) draw->Object.Position = at;
    }
}

internal sealed partial class LeashArms {
    internal bool FistPoint(nint actor, int side, out Vector3 point, out Vector3 strapWay) {
        if(leashFistPosed.TryGetValue((actor, side), out var posed)) { point = posed.At; strapWay = posed.Strap; return true; }
        return leashPoints.FistFromBones(actor, side, out point, out strapWay);
    }
}

internal sealed partial class Rig {
    internal int[]? LeashBones;                                             // (j_leash_NN by number: LeashBoneN)
}
