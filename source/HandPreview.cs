using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

/// <summary>One posed vertex position and alpha opacity in a world-space ghost hand mesh.</summary>
internal readonly record struct GhostVertex(Vector3 At, float Opacity);
/// <summary>World-space triangles and pending skin snapshots for one hover hand preview frame.</summary>
internal sealed class GhostMesh {
    private readonly List<GhostVertex> vertices = new();
    private readonly List<int> indices = new();
    private readonly List<GhostSkin> skins = new();
    internal ReadOnlySpan<GhostVertex> Vertices => CollectionsMarshal.AsSpan(vertices);
    internal ReadOnlySpan<int> Indices => CollectionsMarshal.AsSpan(indices);
    internal IReadOnlyList<GhostSkin> Skins => skins;
    internal int Count => indices.Count + skins.Count;

    internal int Add(GhostVertex vertex) {
        var index = vertices.Count;
        vertices.Add(vertex);
        return index;
    }

    internal void Triangle(int a, int b, int c) {
        indices.Add(a);
        indices.Add(b);
        indices.Add(c);
    }

    internal void AddSkin(GhostSkin skin) => skins.Add(skin);

    internal void Clear() {
        vertices.Clear();
        indices.Clear();
        skins.Clear();
    }

    // (the worker poses the skins separately)
    internal void CopyTrianglesFrom(GhostMesh source) {
        Clear();
        vertices.AddRange(source.vertices);
        indices.AddRange(source.indices);
    }
}

/// <summary>Hover target, contact point, and preferred hand side requesting a ghost hand preview solve.</summary>
internal sealed record HandPreviewRequest(nint Actor, Target Target, Target? Partner, int Vertex, int PreferredSide, Vector3 Contact, Vector2 Mouse, long At, bool OnlySide = false, SurfaceHit Hit = default) {
    public bool SameSubject(HandPreviewRequest other) => Actor == other.Actor && Target.Actor == other.Target.Actor &&
        (Partner != null) == (other.Partner != null);

    public bool Near(HandPreviewRequest other) => SameSubject(other) && Target.Zone == other.Target.Zone &&
        Target.Lock == other.Target.Lock && PreferredSide == other.PreferredSide && Partner?.Zone == other.Partner?.Zone &&
        Vector2.DistanceSquared(Mouse, other.Mouse) <= 16f && Vector3.DistanceSquared(Contact, other.Contact) <= 0.000064f &&
        Vector3.Dot(Target.Outward, other.Target.Outward) > 0.99f;
}

/// <summary>Completed ghost hand preview mesh, resolved hand sides, anchor point, and reach status for a request.</summary>
internal sealed record HandPreviewResult(HandPreviewRequest Request, GhostMesh Mesh, int Sides, int SkinRead, Vector3 Anchor,
    bool OutOfReach);

// Only the bone update writes a mesh. The UI can still be fading out an older hand, and the worker posing another.
internal sealed class HandPreviewMeshes {
    private readonly GhostMesh[] meshes = [new(), new(), new()];
    private volatile HandPreviewResult? latest;
    private HandPreviewResult? displayed;
    private (GhostMesh? Mesh, Task? Work) worker;

    internal HandPreviewResult? Latest => latest;
    internal HandPreviewResult? Displayed => displayed;

    internal GhostMesh? ForSolve() {
        lock(meshes) {
            if(worker.Work is { IsCompleted: true }) worker = default;
            foreach(var mesh in meshes) {
                if(mesh == latest?.Mesh || mesh == displayed?.Mesh || mesh == worker.Mesh) continue;
                mesh.Clear();
                return mesh;
            }
            return null;
        }
    }

    internal bool AnyFree {
        get {
            lock(meshes) {
                foreach(var mesh in meshes)
                    if(mesh != latest?.Mesh && mesh != displayed?.Mesh && (mesh != worker.Mesh || worker.Work is { IsCompleted: true })) return true;
                return false;
            }
        }
    }

    internal void Publish(HandPreviewResult? result) {
        lock(meshes) latest = result;
    }

    // The UI can read the request freely. Before it reads the mesh, make sure the solver hasn't moved on.
    internal bool Display(HandPreviewResult? result) {
        lock(meshes) {
            if(result != null && (!ReferenceEquals(result, latest) || result.Mesh.Count == 0)) return false;
            displayed = result;
            return true;
        }
    }

    // The UI still holds this mesh when it queues the work. Even a task cancelled before it starts lets go.
    internal void Preparing(GhostMesh mesh, Task work) {
        lock(meshes) worker = (mesh, work);
    }
}

// The same planner chooses the hands for a grab. Only a preview can reuse its plan on the next try.
internal sealed class HandPreviewPlan {
    private readonly List<Target> targets = new(2);
    private readonly int[][] sides = [new int[1], new int[2]];
    private readonly float[][] looseAt = [new float[1], new float[2]];
    private int triedSides;
    private readonly HandSlots attempt = new();

    internal void BeginPass() => triedSides = 0;

    internal (List<Target> Targets, int[] Sides, float[] LooseAt) Start(bool pair) {
        targets.Clear();
        var index = pair ? 1 : 0;
        return (targets, sides[index], looseAt[index]);
    }

    internal bool TrySide(int bit) {
        if((triedSides & bit) != 0) return false;
        triedSides |= bit;
        return true;
    }

    internal HandSlots BeginAttempt() {
        attempt.Clear();
        return attempt;
    }

    // Posing can drop a hand before the other one lands.
    internal bool Paired => attempt[0] != null && attempt[1] != null;
}

/// <summary>Schedules, solves, skins, and renders hover ghost hand previews showing where a grab would land.</summary>
internal sealed partial class HandPreview(Settings config, Perf perf, GhostPicture ghostPicture, Overlay overlay, OverlayGate picture,
    Arms arms, SkinNow ghostSkin, HandPoser ghostPoser, HandPreviewPlan previewPlan, HandPreview.FindSkinTarget SkinTarget,
    HandPreview.PlanHands TryPlanHands, HandPreview.MakeHold NewPlannedHold, Func<nint, IGameObject?> previewActor, Action forgetLanding) {
    internal delegate bool FindSkinTarget(nint actor, int vertex, out Target target);
    internal delegate bool PlanHands(IGameObject self, Target first, Target? second, int? onlySide, int clicked, float reachFactor,
        bool preview, out (List<Target> Targets, int[] Sides, float[] LooseAt) plan, bool anyReach, Stance? stance);
    internal delegate HandHold MakeHold(Target target, int side, float along, int clicked, bool mirrored, float weight, bool preview,
        HandHold? continuing, SurfaceHit clickedHit);

    private readonly List<Target> hoverTargets = new();
    private readonly List<nint> hoverActors = new();
    private long searchAt;
    private nint searchActor;
    private bool searchGpose;
    private int lastHand = -1;

    internal void RememberHand(int side) => lastHand = side;

    // (the phone out: either button grabs with the free hand - so that's the one shown)
    internal int PreferredSide(int? phoneSide) => phoneSide is { } side ? 1 - side : lastHand;

    internal void ForgetTargets() => searchActor = 0;

    internal bool TryHoverTargets(nint actor, long now, List<Target> targets, List<nint> pickActors) {
        if(actor == 0 || actor != searchActor || Client.IsGPosing != searchGpose || now - searchAt >= 45) return false;
        // (found a few frames ago: whoever's gone since left out)
        targets.Clear();
        foreach(var found in hoverTargets) if(ObjectAlive(found.Actor)) targets.Add(found);
        pickActors.Clear();
        foreach(var found in hoverActors) if(ObjectAlive(found)) pickActors.Add(found);
        return true;
    }

    internal void KeepHoverTargets(nint actor, long now, List<Target> targets, List<nint> pickActors) {
        searchActor = actor;
        searchAt = now;
        searchGpose = Client.IsGPosing;
        hoverTargets.Clear();
        hoverTargets.AddRange(targets);
        hoverActors.Clear();
        hoverActors.AddRange(pickActors);
    }

    private HandPreviewRequest? handPreviewRequest;
    private float handPreviewOpacity;
    private Vector3 handPreviewAnchor, handPreviewVelocity;
    private long handPreviewLastSeen;
    // (ms: a ghost older than this isn't shown. Only for when nothing makes them any more - made late, at a low frame rate or
    // with much else to do off the game's thread, it's still the one to show: cut off at 300 it was gone for as long as that went on)
    private const long GhostKeptFor = 1000, GhostMissingFor = 1500;
    private long ghostMissingSince, ghostMissingSaid;

    internal HandPreviewRequest? Request => Volatile.Read(ref handPreviewRequest);
    internal bool Showing => previewMeshes.Displayed != null && handPreviewOpacity > 0;

    private void Expire(HandPreviewRequest request) {
        if(ReferenceEquals(Interlocked.CompareExchange(ref handPreviewRequest, null, request), request))
            previewMeshes.Publish(null);
    }

    private readonly HandPreviewMeshes previewMeshes = new();
    private long handPreviewSolvedAt, handPreviewErrorAt;
    private double handPreviewSolveMs;
    private readonly HandHold?[] previewHolds = new HandHold?[2];
    // Scratch data stays on the bone update thread. Only the completed mesh is published.
    private hkQsTransformf[] previewTransforms = Array.Empty<hkQsTransformf>();
    private readonly List<nint> previewFollowed = new();

    /// <summary>Where you'd stand to take it: facing the spot, on the side it faces, the grabbing shoulder an arm's
    /// easy reach from it (on their floor).</summary>
    private Stance? StanceBefore(HandPreviewRequest request, int? keptSide) {
        var target = request.Target;
        var spot = target.Centre;
        var outward = Vector3.Transform(target.Outward, target.RootRotation);
        if(request.Partner is { } partner) {
            spot = (spot + partner.Centre) / 2;
            outward += Vector3.Transform(partner.Outward, partner.RootRotation);
        }
        var s = SideName[keptSide ?? 1];
        var body = HandBody(request.Actor);
        if(!Root(request.Actor, out var mine, out _, out var scale) || !Root(target.Actor, out var theirs, out _, out _) ||
           !ModelPoint(request.Actor, body, $"j_ude_a_{s}", out var shoulder) || !ModelPoint(request.Actor, body, $"j_ude_b_{s}", out var elbow) ||
           !ModelPoint(request.Actor, body, $"j_te_{s}", out var wrist)) return null;
        // (the top of something - a head, a shoulder: from the side you're on)
        var way = outward with { Y = 0 };
        if(way.LengthSquared() < 0.04f) way = (mine - spot) with { Y = 0 };
        way = SafeNormal(way, Vector3.UnitZ);
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(-way.X, -way.Z));
        var arm = (Vector3.Distance(shoulder, elbow) + Vector3.Distance(elbow, wrist)) * scale.Y;
        var rise = spot.Y - (theirs.Y + shoulder.Y * scale.Y);
        var off = MathF.Sqrt(MathF.Max(0.64f * arm * arm - rise * rise, 0.16f * arm * arm));
        if(request.Partner != null) shoulder.X = 0;   // (both hands: stood square to it)
        var at = spot + way * off - Vector3.Transform(shoulder * scale, turn);
        at.Y = theirs.Y;
        return new(request.Actor, at, turn);
    }

    internal void Stop() {
        Volatile.Write(ref handPreviewRequest, null);
        ghostPicture.HideNativeGhost();
        if(previewMeshes.Displayed != null) nativeGhostGeneration++;
        previewMeshes.Display(null);
        handPreviewOpacity = 0f;
        handPreviewLastSeen = 0;
        handPreviewVelocity = Vector3.Zero;
    }

    internal void Update(Acting acting, Target? target, Target? partner, int vertex, SurfaceHit hit, int? phoneSide) {
        using var time = perf.Time("preview: all UI");
        var now = Environment.TickCount64;
        HandPreviewRequest? request = null;
        if(target is { } hovered && acting.Self is { } self) {
            RequestSkin(self.Address, ghostHand: true);
            var contact = hovered.Centre;
            if(config.SnapToSkin) {
                if(hovered.Actor != self.Address) RequestSkin(hovered.Actor);
                if(hovered.Zone != ZoneDef.SkinZone && vertex >= 0 && SkinTarget(hovered.Actor, vertex, out var skin))
                    contact = skin.Centre;
            }
            request = new HandPreviewRequest(self.Address, hovered, partner, vertex, PreferredSide(phoneSide), contact, ImGui.GetMousePos(), now, OnlySide: phoneSide != null && partner == null, Hit: hit);
        }
        Volatile.Write(ref handPreviewRequest, request);

        var dt = Math.Clamp(ImGui.GetIO().DeltaTime, 0f, 0.05f);
        var blend = 1f - MathF.Exp(-20f * dt);
        var displayed = previewMeshes.Displayed;
        var show = request == null && displayed != null && now - handPreviewLastSeen < 65;
        if(request is { } aim && previewMeshes.Latest is { } result && aim.SameSubject(result.Request) && now - result.Request.At <= GhostKeptFor) {
            var newHand = displayed == null || !result.Request.SameSubject(displayed.Request) || displayed.Sides != result.Sides;
            // let the old ghost fade first if the cursor crosses to another actor or hand
            if((!newHand || handPreviewOpacity <= 0.12f) && previewMeshes.Display(result)) {
                var goal = result.Anchor;
                // follow small changes in the picked contact while the next IK pose is being worked out
                if(aim.Partner == null && aim.Target.Zone == result.Request.Target.Zone && aim.Target.Lock == result.Request.Target.Lock) {
                    var lead = aim.Contact - result.Request.Contact;
                    var leadLength = lead.Length();
                    if(leadLength > 0.08f) lead *= 0.08f / leadLength;
                    goal += lead;
                }
                if(newHand) {
                    handPreviewAnchor = goal;
                    handPreviewVelocity = Vector3.Zero;
                    handPreviewOpacity = 0f;
                    nativeGhostGeneration++;
                } else {
                    GlidePreviewAnchor(goal, dt);
                }
                displayed = result;
                handPreviewLastSeen = now;
                show = true;
            }
        }
        handPreviewOpacity += ((show ? 1f : 0f) - handPreviewOpacity) * blend;
        SayGhostMissing(request, now);
        if(displayed == null || handPreviewOpacity <= 0.02f) { ghostPicture.HideNativeGhost(); return; }
        DrawNativeGhost(displayed, now);
    }

    /// <summary>There's a spot under the mouse, and for a while now no ghost was drawn there: where it hangs, in the support log.</summary>
    private void SayGhostMissing(HandPreviewRequest? request, long now) {
        if(request == null || now - overlay.LastDraw < 200) { ghostMissingSince = 0; return; }
        if(ghostMissingSince == 0) ghostMissingSince = now;
        if(now - ghostMissingSince < GhostMissingFor || now - ghostMissingSaid < 30_000) return;
        ghostMissingSaid = now;
        var latest = previewMeshes.Latest;
        Log.Warning($"[preview] none drawn for {now - ghostMissingSince} ms: zone {request.Target.Zone}, both {request.Partner != null}, solved {now - handPreviewSolvedAt} ms ago in {handPreviewSolveMs:0.0} ms, " +
            $"pose {(latest == null ? -1 : now - latest.Request.At)} ms old with {latest?.Mesh.Count ?? -1} parts, sides {latest?.Sides ?? -1}, waits {arms.GhostNow.Waits}, opacity {handPreviewOpacity:0.00}, " +
            $"readying {nativeGhostWork?.Status.ToString() ?? "none"}, mesh {(nativeGhostGeometry == null ? -1 : now - nativeGhostGeometry.At)} ms old, of now {nativeGhostGeometry?.Generation == nativeGhostGeneration}, " +
            $"picture up {overlay.Up}, reached {now - overlay.LastReached} ms ago, rests {picture.Rests(now)}, off {picture.Off != null}, a free mesh {previewMeshes.AnyFree}");
    }

    // out of reach pulses, so it reads even with two colours alike
    private Vector4 PreviewTint(bool far, long now) {
        var pulse = far ? 0.45f + 0.55f * (0.5f + 0.5f * MathF.Sin(now % 800 / 800f * MathF.Tau)) : 1f;
        return new Vector4(far ? config.HandPreviewFarColor : config.HandPreviewColor, 0.66f * handPreviewOpacity * pulse);
    }

    private void GlidePreviewAnchor(Vector3 goal, float dt) {
        const float response = 22f;
        Glide(ref handPreviewAnchor, ref handPreviewVelocity, goal, dt, response, MathF.Exp(-response * dt));
    }

    private static void Glide(ref Vector3 at, ref Vector3 velocity, Vector3 goal, float dt, float response, float decay) {
        var error = at - goal;
        var rate = velocity + error * response;
        at = goal + (error + rate * dt) * decay;
        velocity = (velocity - rate * (response * dt)) * decay;
    }

    internal void DrawHandPreviewRender() {
        if(Request == null) { arms.DropArmLooks(config.ClickTime); return; }
        try {
            SolveHandPreview();
        } catch(Exception ex) {
            previewMeshes.Publish(null);
            var now = Environment.TickCount64;
            if(now - handPreviewErrorAt > 5000) {
                handPreviewErrorAt = now;
                Log.Error(ex, "Slappy & Grabby: hand preview failed.");
            }
        }
        arms.DropArmLooks(config.ClickTime);
    }

    /// <summary>The ghost at a new spot, eased over from how it was drawn: its seat, the collarbone and the fingers' curl.
    /// Not its turn: the way it's in use is fallen back on where the arm comes straight at the skin (HandWay.OnSkin).</summary>
    private static void EaseGhostFrom(HandHold hold, HandHold before) {
        (hold.Spot.SeatLift, hold.Spot.SeatSlope) = (before.Spot.SeatLift, before.Spot.SeatSlope);
        hold.Arm.Put.EaseCollarFrom(before.Arm.Put);
        before.Arm.Curl.CopyTo(hold.Arm.Curl, 0);
        before.Arm.CurlGoal.CopyTo(hold.Arm.CurlGoal, 0);
        (hold.Ghost.PreviewWrappedAt, hold.Ghost.PreviewWrapContact) = (before.Ghost.PreviewWrappedAt, before.Ghost.PreviewWrapContact);
    }

    /// <summary>Whoever the preview's hand is on, and whose it is: Customize+ measured on them as with a real hand on them - without, the preview was put on a
    /// body without it (or, after a hand, on one from another pose).</summary>
    internal void PreviewMeasures(List<nint> measured) {
        if(!config.ShowHandPreview || !ghostPicture.PictureOn || Request is not { } request || Environment.TickCount64 - request.At > 500) return;
        if(!measured.Contains(request.Actor) && ObjectAlive(request.Actor)) measured.Add(request.Actor);
        if(!measured.Contains(request.Target.Actor) && ObjectAlive(request.Target.Actor)) measured.Add(request.Target.Actor);
    }

    private unsafe void SolveHandPreview() {
        var now = Environment.TickCount64;
        if(Request is not { } request) return;
        if(!config.ShowHandPreview || !ghostPicture.PictureOn || now - request.At > 500) {
            Expire(request);
            return;
        }
        // ArmGhostDue marks a new answer seen. Leave it for next time if every mesh is still in use.
        if(previewMeshes.ForSolve() is not { } mesh) return;
        var previous = previewMeshes.Latest;
        // expensive grips leave more time between solves; the display keeps gliding between them
        var interval = Math.Clamp(handPreviewSolveMs * (request.Partner == null ? 12.0 : 30.0), 90.0, 230.0);
        if(!arms.ArmGhostDue(request.Contact, previous is { Mesh.Count: > 0 }) && (now - handPreviewSolvedAt < interval ||
           previous != null && now - handPreviewSolvedAt < 200 && request.Near(previous.Request)) ||
           !ObjectAlive(request.Actor) || !ObjectAlive(request.Target.Actor) || request.Partner is { } other && !ObjectAlive(other.Actor)) return;
        var step = Math.Clamp((now - handPreviewSolvedAt) * 0.001f, 0.016f, 0.1f);
        handPreviewSolvedAt = now;
        using var time = perf.Time("preview: IK");
        var started = Stopwatch.GetTimestamp();
        var source = Pose(request.Actor, out _);
        if(source == null || source->ModelInSync == 0) return;
        var count = source->ModelPose.Length;
        if(count <= 0 || count > 4096) return;

        if(previewActor(request.Actor) is not { } self) return;
        if(previewTransforms.Length < count) previewTransforms = new hkQsTransformf[count];
        var copy = previewTransforms;
        var followed = previewFollowed;
        var sideMask = 0;
        var far = false;
        if(previous == null || !request.SameSubject(previous.Request) || now - previous.Request.At > GhostKeptFor) {
            Array.Clear(previewHolds);
            arms.ForgetArmFound();
        }
        fixed(hkQsTransformf* storage = copy) {
            var scratch = *source;
            scratch.ModelPose.Data = storage;
            bool Solve(PoseView view, int? side) {
                var planning = perf.Time("preview: plan");
                var planned = TryPlanHands(self, request.Target, request.Partner, side, request.Vertex, 1f, preview: true, out var plan, anyReach: far, view.Stance);
                planning.Dispose();
                if(!planned) return false;
                using(perf.Time("preview: pose copy"))
                    new ReadOnlySpan<hkQsTransformf>(source->ModelPose.Data, count).CopyTo(copy);
                var prepare = perf.Time("preview: prepare");
                followed.Clear();
                var holds = previewPlan.BeginAttempt();
                for(var i = 0; i < plan.Targets.Count; i++) {
                    var target = plan.Targets[i];
                    var hand = plan.Sides[i];
                    var continuing = previewHolds[hand];
                    if(continuing != null && (continuing.Actor != target.Actor || continuing.Zone != target.Zone ||
                        (target.Lock != null && continuing.Wrap.HairLock != target.Lock))) continuing = null;
                    // (moved on: a new hold, as a click there makes - gone on with, it was a hand slid there, which keeps the
                    // way and shape it had where the mouse came from. Only what's eased for the eye is taken along)
                    var before = continuing;
                    if(before != null && Vector3.DistanceSquared(before.Ghost.PreviewFrom, request.Contact) > PreviewSameSpot * PreviewSameSpot) continuing = null;
                    var hold = NewPlannedHold(target, hand, plan.LooseAt[i], request.Vertex, i != 0, 1f, preview: true, continuing, request.Hit);
                    if(continuing == null) {
                        hold.Ghost.PreviewFrom = request.Contact;
                        if(before != null) EaseGhostFrom(hold, before);
                    }
                    hold.Ghost.PreviewStep = step;
                    // Track cumulative movement since the last contact solve. Changing
                    // vertex IDs on a dense mesh need not refit ten fingers at once.
                    var distance = request.Partner == null ? 0.006f : 0.015f;
                    hold.Ghost.PreviewWrapNow = before == null || now - hold.Ghost.PreviewWrappedAt >= 220 ||
                        Vector3.DistanceSquared(hold.Ghost.PreviewWrapContact, request.Contact) >= distance * distance;
                    if(hold.Ghost.PreviewWrapNow) {
                        hold.Ghost.PreviewWrappedAt = now;
                        hold.Ghost.PreviewWrapContact = request.Contact;
                    }
                    holds.Take(hand, hold);
                }

                prepare.Dispose();
                var start = mesh.Count;
                forgetLanding();
                // (its own way of knowing where the skin is: worked out before the hands, it asks before the legs and the lean have moved the body - a
                // real hand would go where the skin would be without them. Posed since it last asked, or your other arm put to meet the hand: read again)
                ghostSkin.Forget(request.Actor);
                ghostSkin.Forget(request.Target.Actor);
                if(request.Partner is { } beside) ghostSkin.Forget(beside.Actor);
                arms.BeginArmGhost();
                try {
                    using(perf.Time("preview: apply"))
                        ghostPoser.PoseGhost(view, request.Actor, holds, followed, mesh, step);
                } finally { forgetLanding(); }
                if(mesh.Count == start && !arms.GhostNow.Waits) return false;
                for(var i = 0; i < plan.Sides.Length; i++) {
                    var hand = plan.Sides[i];
                    sideMask |= 1 << hand;
                    previewHolds[hand] = holds[hand];
                }
                return true;
            }

            int? keptSide = null;
            if(request.Partner == null) {
                if(request.PreferredSide >= 0) keptSide = request.PreferredSide;
                else if(previous is { Sides: 1 or 2 } && request.SameSubject(previous.Request)) keptSide = previous.Sides - 1;
            }
            // nothing within reach: once more for someone else, stood in front of it, shown in the out of reach colour
            for(var pass = 0; pass < 2 && sideMask == 0; pass++) {
                if(pass == 1 && request.Target.Actor == request.Actor) break;
                far = pass == 1;
                previewPlan.BeginPass(); // the virtual stance changes reach for both arms
                // use private model transforms; native bone access can dirty the live pose's other arrays
                var view = PoseView.Copy(&scratch, far ? StanceBefore(request, keptSide) : null);
                if(keptSide is { } side) {
                    if(!Solve(view, side) && !request.OnlySide) Solve(view, 1 - side);
                } else if(!Solve(view, null) && request.Partner == null && !Solve(view, 0)) {
                    Solve(view, 1);
                }
            }
        }
        using var publish = perf.Time("preview: publish");
        for(var hand = 0; hand < previewHolds.Length; hand++)
            if((sideMask & (1 << hand)) == 0) previewHolds[hand] = null;
        var skinRead = Skin(request.Actor) is { } cloud ? cloud.Read : 0;
        var anchor = Vector3.Zero;
        var anchors = 0;
        foreach(var hold in previewHolds) {
            if(hold is not { } placed || placed.Arm.IntendedPalm == Vector3.Zero) continue;
            anchor += placed.Arm.IntendedPalm;
            anchors++;
        }
        // (its arm's still being looked for - ArmPreview.cs: the last ghost of that hand on them meanwhile, or none yet)
        var ghost = arms.GhostNow;
        previewMeshes.Publish(ghost.Waits && previous is { Mesh.Count: > 0 } last && last.Sides == sideMask && request.SameSubject(last.Request)
            ? last with { Request = last.Request with { At = request.At } }
            : new HandPreviewResult(ghost.At is { } at ? request with { Contact = at } : request, mesh, sideMask, skinRead,
                anchors > 0 ? anchor / anchors : request.Target.Centre, far || ghost.Far));
        var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        handPreviewSolveMs += (elapsed - handPreviewSolveMs) * 0.35;
    }
}

internal sealed unsafe partial class HandPoser {
    private void CaptureGhostHand(GhostMesh mesh, Body body, PoseView pose, int side,
        Vector3 rootAt, Quaternion rootTurn, Vector3 rootScale, Matrix4x4 delta, bool cancelling) {
        if(Skin(body.Actor) is { } cloud &&
           CaptureGhostSkin(mesh, cloud.GhostHand[side], cloud, body, pose, rootAt, rootTurn, rootScale, delta, cancelling)) return;
        var s = SideName[side];
        if(!Find("j_te_" + s, out var wrist) || !Find("j_hito_a_" + s, out var index) ||
           !Find("j_ko_a_" + s, out var little) || !PalmNormal(body, pose, side, out var palmNormal, out _, out _)) return;
        var width = Vector3.Distance(index, little);
        if(!float.IsFinite(width) || width < 0.005f) return;
        var across = SafeNormal(little - index, Vector3.UnitX);
        var palmEnd = (index + little) / 2;
        var palmWay = SafeNormal(palmEnd - wrist, Vector3.UnitY);
        var wristToPalm = Vector3.Dot(palmEnd - wrist, palmWay);
        AddLimb(wrist + palmWay * (wristToPalm * 0.12f), palmEnd - palmWay * (width * 0.03f),
            across, width * 0.40f, width * 0.60f, width * 0.21f);
        foreach(var finger in GhostFingers(withThumb: false)) {
            if(!Find($"j_{finger}_a_{s}", out var a) || !Find($"j_{finger}_b_{s}", out var b) ||
               !Find($"iv_{finger}_c_{s}", out var c)) continue;
            var tip = c + (c - b) * 0.58f;
            AddDigit(a, b, c, tip, width * (finger == "ko" ? 0.11f : 0.14f));
        }

        if(Find("j_oya_a_" + s, out var thumb) && Find("j_oya_b_" + s, out var thumbNext)) {
            var end = Find("iv_oya_c_" + s, out var thumbEnd) ? thumbEnd : thumbNext + (thumbNext - thumb) * 0.64f;
            AddDigit(thumb, thumbNext, end, end + (end - thumbNext) * 0.48f, width * 0.19f);
        }

        bool Find(string name, out Vector3 point) => Read(pose, BoneIndex(body, pose, name), out point, out _);
        GhostVertex World(Vector3 point) {
            var distance = Vector3.Dot(point - wrist, palmWay);
            return new GhostVertex(rootAt + Vector3.Transform((cancelling ? point : Vector3.Transform(point, delta)) * rootScale, rootTurn),
                GhostWristOpacity(distance, wristToPalm * 0.65f));
        }
        void AddDigit(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float radius) {
            AddLimb(a, b, palmNormal, radius, radius * 0.87f, radius);
            AddLimb(b, c, palmNormal, radius * 0.87f, radius * 0.73f, radius * 0.87f);
            AddLimb(c, d, palmNormal, radius * 0.73f, 0, radius * 0.73f);
        }

        void AddLimb(Vector3 a, Vector3 b, Vector3 axis, float radiusA, float radiusB, float depth) {
            var direction = SafeNormal(b - a, Vector3.UnitZ);
            var x = SafeNormal(axis - direction * Vector3.Dot(axis, direction),
                SafeNormal(Vector3.Cross(direction, Vector3.UnitZ), Vector3.UnitX));
            var y = Vector3.Cross(direction, x);
            const int faces = 6;
            for(var i = 0; i < faces; i++) {
                var t0 = i * MathF.Tau / faces;
                var t1 = (i + 1) * MathF.Tau / faces;
                var a0 = World(a + x * (radiusA * MathF.Cos(t0)) + y * (depth * MathF.Sin(t0)));
                var a1 = World(a + x * (radiusA * MathF.Cos(t1)) + y * (depth * MathF.Sin(t1)));
                var b0 = World(b + x * (radiusB * MathF.Cos(t0)) + y * (depth * MathF.Sin(t0) * (radiusB == 0 ? 0 : 1)));
                var b1 = World(b + x * (radiusB * MathF.Cos(t1)) + y * (depth * MathF.Sin(t1) * (radiusB == 0 ? 0 : 1)));
                var ia = mesh.Add(a0);
                var ib = mesh.Add(a1);
                var ic = mesh.Add(b0);
                mesh.Triangle(ia, ib, ic);
                if(radiusB != 0) mesh.Triangle(ib, mesh.Add(b1), ic);
            }
        }
    }
}
