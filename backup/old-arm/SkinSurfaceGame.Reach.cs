// Cut from the plugin when APE's arm became the only one. Not built: see README.md.

// ---- SkinSurfaceGame.cs 1023-1026 (at tag old-arm-last, less the branches to Pr96)
        if(moveTo >= 0) {
            if(!CornerOf(mesh, moveTo, out tri, out bary)) return false;
            how = "moved to where the arm reaches";
        } else if(slid) {

// ---- SkinSurfaceGame.cs 1067-1069 (at tag old-arm-last, less the branches to Pr96)
        hold.ReachMoveDue = moveTo < 0;
        (hold.ReachSearchDue, hold.ReachDueFor, hold.ReachDueFrames) = (false, 0, 0);
        if(moveTo < 0) (hold.ReachMoved, hold.ReachAskTri, hold.ReachAskBary) = (0, tri, bary);

// ---- SkinSurfaceGame.cs 1089-1265 (at tag old-arm-last, less the branches to Pr96)
    private const float ReachMoveShort = 0.06f;   // (model units: a landing nearer the shoulder than the arm folds by more than this is not moved - too far off what was asked)
    private const float ReachMoveMost = 0.08f;    // (m along the surface, at rest: as far as a landing is moved to where the arm reaches)
    private const float ReachMoveRing = 0.01f;    // (m: ...looked for ring by ring, this wide - one reach test a ring)
    private const int ReachMoveAgain = 2;         // (moved: checked again the next frame, at most this many times a landing)
    private const float ReachFromAsked = 0.10f;   // (m, in the world: never moved further than this from the spot first asked for)
    private const float ReachMoveUnder = 0.4f;    // (a spot it moves to: judged this well in reach at least - a margin under ArmReaching.SlideUnder)
    private const float ReachWaitMost = 0.75f;    // (s: a landing's check waits this long at most for an aim that's settled - the hold blends in in ReachTime)
    private const float ReachSettleWithin = 0.002f;   // (m, in the world: settled once the palm's later changes moved by no more than this since last frame)
    // (the spots round a landing it may move to - the bone update's only, built in a hand's landing section and judged in its
    // arm solve the same frame: surface vertex, along the surface, from the shoulder, where it is now and its outward (the
    // hand's model space), and the aim there of those NearestReached will test (null: not tested) - for reachMoveFor, then)
    private readonly List<int> reachMoveVertex = new();
    private readonly List<float> reachMoveAlong = new(), reachMoveFrom = new();
    private readonly List<Vector3> reachMoveAt = new(), reachMoveOut = new();
    private readonly List<(Vector3 Palm, Vector3 Face, Vector3 Fingers)?> reachMoveAim = new();
    private HandHold? reachMoveFor;
    private int reachMoveFrame = -1;
    private Vector3 reachMoveShoulder;   // (the arm's shoulder, in the held body's model space: for landing there)

    /// <summary>
    /// A hand just landed on the surface (AnchorSurface), checked once (ReachMoveDue) for being out of the arm's reach for
    /// being too near its own shoulder - the short term alone puts it out (nearer than the arm folds, by no more than
    /// ReachMoveShort; a folded arm may have its wrist a little past its stop too, and that's judged at the spot it moves to).
    /// One judge: <paramref name="score"/> and <paramref name="shortBy"/> (model units) are the frame's own judging of the
    /// anchor (Hands.cs: what lets go of it too), on the first frame whose aim has settled (<paramref name="settled"/>: false,
    /// it waited ReachWaitMost for that), <paramref name="frame"/> frames after the landing. True: too near - the spots round
    /// it are aimed next frame (SurfaceReachSpots) and the nearest the arm reaches taken (SurfaceReachPick). Checked again
    /// after a move: not well in reach there (SlideUnder, the short term in it), it's looked round again. What it decided
    /// goes into hold.ReachMoveNote (<paramref name="scale"/>: the hand's model space to the world, for the note).
    /// </summary>
    private bool SurfaceReachGate(HandHold hold, float score, float shortBy, float scale, int frame, bool settled) {
        var when = FormattableString.Invariant($"frame {frame}{(settled ? "" : ", not settled")}");
        var shortCm = shortBy * scale * 100;
        if(hold.ReachMoved > 0) {
            if(score <= ArmReaching.SlideUnder || shortBy <= 0) { SurfaceReachDone(hold, FormattableString.Invariant($"stays ({score:0.00}) after the move, {when}")); return false; }
        } else {
            if(score <= ArmReaching.OutPast) { SurfaceReachDone(hold, FormattableString.Invariant($"reaches ({score:0.00}), {when}")); return false; }
            if(shortBy / ArmReaching.ShortMost <= ArmReaching.OutPast) {
                SurfaceReachDone(hold, FormattableString.Invariant($"not too near (score {score:0.00}, short {shortCm:0.0} cm), {when}"));
                return false;
            }
        }
        if(shortBy > ReachMoveShort) { SurfaceReachDone(hold, FormattableString.Invariant($"too far too near (short {shortCm:0.0} cm), {when}")); return false; }
        (hold.ReachGateScore, hold.ReachGateWhen) = (score, when);
        return true;
    }

    /// <summary>A landing's check done (no move): what it decided, added on after "; " to a check after a move.</summary>
    private static void SurfaceReachDone(HandHold hold, string note) {
        hold.ReachMoveDue = hold.ReachSearchDue = false;
        SurfaceReachNote(hold, note);
    }

    private static void SurfaceReachNote(HandHold hold, string note) =>
        hold.ReachMoveNote = hold.ReachMoved > 0 && hold.ReachMoveNote.Length > 0 ? $"{hold.ReachMoveNote}; {note}" : note;

    /// <summary>
    /// A landing judged too near its shoulder (SurfaceReachGate): the spots round it it may move to - of the skin round it the
    /// hold may land on (the same piece, a part on its part; resting on the skin, the kinds it rests on now or was first
    /// asked onto too), at most ReachMoveMost away along it and ReachFromAsked from the spot first asked for - and of those
    /// the ones SurfaceMesh.NearestReached will test (the landing first, then the one furthest from the shoulder in each
    /// ring) aimed by <paramref name="aim"/> (a spot on the skin and its outward, the hand's model space: the palm, its
    /// facing and the fingers - Hands.cs AimOn), in the landing section as the anchor is. Judged in the arm solve the same
    /// frame (SurfaceReachPick). <paramref name="shoulderMine"/>, <paramref name="shoulderTheirs"/>: the arm's shoulder in
    /// the hand's model space and in the held body's; <paramref name="scale"/>: the hand's model space to the world.
    /// </summary>
    private unsafe bool SurfaceReachSpots(HandHold hold, ZoneKind kind, Func<Vector3, Vector3> toMine, Func<Vector3, Vector3> turnToMine, Vector3 shoulderMine,
        Vector3 shoulderTheirs, float scale, Func<Vector3, Vector3, (Vector3 Palm, Vector3 Face, Vector3 Fingers)> aim) {
        reachMoveFor = null;
        var cloud = hold.SurfCloud;
        var mesh = hold.SurfMesh;
        if(cloud == null || mesh == null || mesh != cloud.Surface || cloud.SurfaceLandScratch is not { } scratch || scratch.Mesh != mesh) return false;
        var pose = Pose(hold.Actor, out _);
        if(pose == null) return false;
        var body = BodyFor(hold.Actor);
        if(!SurfaceSpotNow(body, pose, cloud, mesh, hold.SurfTri, hold.SurfBary, hold.SurfSign, out var landedAt, out var landedOut)) return false;
        using var timing = Time("landing: reach move");
        var landedAtMine = toMine(landedAt);
        var landedOutMine = SafeNormal(turnToMine(landedOut), Vector3.UnitZ);
        reachMoveVertex.Clear(); reachMoveAlong.Clear(); reachMoveFrom.Clear(); reachMoveAt.Clear(); reachMoveOut.Clear(); reachMoveAim.Clear();
        reachMoveVertex.Add(-1); reachMoveAlong.Add(0); reachMoveFrom.Add(Vector3.Distance(landedAtMine, shoulderMine)); reachMoveAt.Add(landedAtMine); reachMoveOut.Add(landedOutMine);
        reachMoveAim.Add(null);
        var ownArm = SurfaceOwnArm(hold);
        // (over the skin the hold may land on, and skin of the kinds it rests on now or was first asked onto - a hand resting on
        // the skin, clicked on a breast, lands on the breast itself: it may move over that too. Never a part onto no kind)
        var restKind = new List<byte>(6);
        // (a part's hold stays on its part: only a hand resting on the skin)
        if(kind == ZoneKind.Skin) foreach(var t in new[] { hold.SurfTri, hold.ReachAskTri })
            if((uint)t < (uint)mesh.TriCount)
                for(var k = 0; k < 3; k++) if(mesh.Kind[mesh.Tri[t * 3 + k]] is var rk && rk != SurfaceSource.NoKind) restKind.Add(rk);
        bool MayMoveOnto(int v) => SurfaceTakes(mesh, kind, ownArm, v) || restKind.Contains(mesh.Kind[v]) && (ownArm < 0 || mesh.ArmSide[v] != ownArm);
        var askedFirstMine = (uint)hold.ReachAskTri < (uint)mesh.TriCount && SurfaceSpotNow(body, pose, cloud, mesh, hold.ReachAskTri, hold.ReachAskBary, hold.SurfSign, out var askedFirst, out _)
            ? toMine(askedFirst) : landedAtMine;
        var flood = scratch.Flood;
        mesh.Flood(hold.SurfTri, hold.SurfBary, ReachMoveMost, MayMoveOnto, flood);
        var start = mesh.RestAt(hold.SurfTri, hold.SurfBary);
        foreach(var v in flood) {
            if(!SurfaceVertexNow(body, pose, cloud, mesh, v, out var at, out var normal) || normal == Vector3.Zero) continue;
            var atMine = toMine(at);
            if(Vector3.Distance(atMine, askedFirstMine) * scale > ReachFromAsked) continue;
            reachMoveVertex.Add(v);
            // (the flood walks along the surface, nearest first: as the crow flies at rest is about that, this near)
            reachMoveAlong.Add(Vector3.Distance(mesh.Rest[v], start));
            reachMoveFrom.Add(Vector3.Distance(atMine, shoulderMine));
            reachMoveAt.Add(atMine);
            reachMoveOut.Add(SafeNormal(turnToMine(normal * hold.SurfSign), landedOutMine));
            reachMoveAim.Add(null);
        }
        // (the ones it'll test: the same spots give the same choice - aimed now, judged with the arm)
        SurfaceMesh.NearestReached(CollectionsMarshal.AsSpan(reachMoveAlong), CollectionsMarshal.AsSpan(reachMoveFrom), ReachMoveRing, ReachMoveMost, i => {
            if(i > 0) reachMoveAim[i] = aim(reachMoveAt[i], reachMoveOut[i]);
            return false;
        }, out _);
        (reachMoveFor, reachMoveFrame, reachMoveShoulder) = (hold, renderFrame, shoulderTheirs);
        return true;
    }

    /// <summary>
    /// The spots round a landing judged too near its shoulder (SurfaceReachSpots, this frame): moved to the nearest one
    /// <paramref name="reach"/> says is well in reach (ReachMoveUnder: a margin under ArmReaching.SlideUnder) -
    /// <paramref name="reach"/> judges an aim (the palm, its facing, the fingers: the hand's model space) as the frame judges
    /// the anchor. Gliding over, as a landing does; checked again from the next frame (ReachMoveAgain times at most). True if
    /// it moved (<paramref name="reached"/>: there). What it decided goes into hold.ReachMoveNote (<paramref name="frame"/>:
    /// frames since the landing; <paramref name="scale"/>: the hand's model space to the world).
    /// </summary>
    private unsafe bool SurfaceReachPick(HandHold hold, ZoneKind kind, float scale, int frame, Func<Vector3, Vector3, Vector3, ArmReached> reach, out ArmReached reached) {
        reached = default;
        var built = reachMoveFor == hold && reachMoveFrame == renderFrame;
        reachMoveFor = null;
        var cloud = hold.SurfCloud;
        var mesh = hold.SurfMesh;
        var pose = Pose(hold.Actor, out _);
        if(!built || cloud == null || mesh == null || mesh != cloud.Surface || pose == null) {
            SurfaceReachDone(hold, FormattableString.Invariant($"couldn't look round it, frame {frame}"));
            return false;
        }
        using var timing = Time("landing: reach move");
        var body = BodyFor(hold.Actor);
        ArmReached found = default;
        var best = float.MaxValue;
        bool Reaches(int i) {
            if(i == 0 || reachMoveAim[i] is not { } there) return false;   // (the landing's own: judged by the frame)
            var judged = reach(there.Palm, there.Face, there.Fingers);
            best = MathF.Min(best, judged.Score);
            if(judged.Score > ReachMoveUnder) return false;
            found = judged;
            return true;
        }
        var chosen = SurfaceMesh.NearestReached(CollectionsMarshal.AsSpan(reachMoveAlong), CollectionsMarshal.AsSpan(reachMoveFrom), ReachMoveRing, ReachMoveMost, Reaches, out var tests);
        if(chosen <= 0) {
            SurfaceReachDone(hold, tests > 1 ? FormattableString.Invariant($"none of {tests - 1} reaches (best {best:0.00}), {hold.ReachGateWhen}") : $"none round it to try, {hold.ReachGateWhen}");
            return false;
        }
        var moved = Vector3.Distance(reachMoveAt[0], reachMoveAt[chosen]) * scale;   // (m, in the world)
        var hadSpot = SurfaceSpotNow(body, pose, cloud, mesh, hold.SurfTri, hold.SurfBary, hold.SurfSign, out var landedAt, out var landedOut);
        if(!AnchorSurface(hold, cloud, mesh, kind, default, reachMoveShoulder, moveTo: reachMoveVertex[chosen])) {
            SurfaceReachDone(hold, FormattableString.Invariant($"couldn't land there, frame {frame}"));
            return false;
        }
        hold.ReachMoved++;
        hold.ReachMoveDue = hold.ReachMoved <= ReachMoveAgain;   // (checked again from next frame, round the new landing)
        hold.LandedHow = FormattableString.Invariant($"surface (moved {moved * 100:0.0} cm to where the arm reaches)");
        var nth = hold.ReachMoved == 2 ? "nd" : hold.ReachMoved == 3 ? "rd" : "th";
        var note = hold.ReachMoved > 1
            ? FormattableString.Invariant($"moved again {moved * 100:0.0} cm: {hold.ReachGateScore:0.00} -> {found.Score:0.00} ({hold.ReachMoved}{nth}), judged {hold.ReachGateWhen}, moved frame {frame}")
            : FormattableString.Invariant($"moved {moved * 100:0.0} cm: {hold.ReachGateScore:0.00} -> {found.Score:0.00}, {tests} tests, judged {hold.ReachGateWhen}, moved frame {frame}");
        hold.ReachMoveNote = hold.ReachMoved > 1 && hold.ReachMoveNote.Length > 0 ? $"{hold.ReachMoveNote}; {note}" : note;
        // glide over from where it was (as a landing does)
        if(hadSpot && SurfaceSpotNow(body, pose, cloud, mesh, hold.SurfTri, hold.SurfBary, hold.SurfSign, out var newAt, out var newOut)) {
            hold.SpotLag += landedAt - newAt;
            hold.FacingFrom = SafeNormal(Vector3.Lerp(landedOut, newOut, hold.FacingBlend), newOut);
            hold.FacingBlend = 0;
        }
        reached = found;
        return true;
    }


// ---- SkinSurfaceGame.cs 1348-1365 (at tag old-arm-last, less the branches to Pr96)
    /// <summary>Where a hold asked to go to skin point <paramref name="vertex"/> would land on <paramref name="mesh"/> (the
    /// skin's surface now), as AnchorSurface lands it, drawn now, and which way a hand there faces (target's model space):
    /// the pick's hit if it stands for the point, else the point's own surface vertex - a closed piece its outside, a sheet
    /// the side clicked, else the side <paramref name="shoulder"/> is on. False if neither (AnchorSurface would look for the
    /// surface nearest it).</summary>
    private unsafe bool SurfaceLandingNow(nint actor, SkinCloud cloud, SurfaceMesh mesh, SurfaceHit hit, int vertex, Vector3 shoulder, out Vector3 at, out Vector3 facing) {
        at = facing = default;
        int tri;
        Vector3 bary;
        var side = 0;
        if(HitFor(hit, mesh, vertex)) (tri, bary, side) = (hit.Tri, hit.Bary, hit.Side);
        else if(vertex < 0 || vertex >= cloud.Vertices.Count || !CornerOf(mesh, cloud.Vertices[vertex].Surf, out tri, out bary)) return false;
        var pose = Pose(actor, out _);
        if(pose == null || !SurfaceSpotNow(BodyFor(actor), pose, cloud, mesh, tri, bary, 1, out at, out facing)) return false;
        facing *= mesh.LandingSign(tri, side, facing, shoulder - at);
        return true;
    }


// ---- SkinSurfaceGame.cs 1390-1429 (at tag old-arm-last, less the branches to Pr96)
    private bool reachReadout;   // (DebugReach has been read: the frame's judging of the anchor gets its Past worked out too - one more reach test a frame)

    /// <summary>
    /// Dev only (for the game checks; goes in S9): a hand's reach as last judged. <paramref name="move"/>: what the check of
    /// its last surface landing decided, and on which frame after the landing / the move ("frame 16"; ", not settled": it
    /// waited ReachWaitMost for a settled aim) - SurfaceReachGate: "reaches (0.42), frame 16", "not too near (score 1.30,
    /// short 0.4 cm), ...", "too far too near (short 7.1 cm), ..."; SurfaceReachPick: "moved 3.1 cm: 2.10 -> 0.35, 4 tests,
    /// judged frame 16, moved frame 17", "none of 8 reaches (best 0.92), frame 16", "none round it to try, ...", "couldn't
    /// land there, ...", "couldn't look round it, ..."; "not checked (couldn't be judged in 0.75 s), ...", "not looked round
    /// (couldn't be judged), ..."; checked again after a move, added on after "; ": "stays (0.61) after the move, frame 1",
    /// "moved again 2.1 cm: 0.92 -> 0.30 (2nd), ..." or any of those; empty: none yet. The frame's own judging of the spot
    /// it's anchored on: <paramref name="score"/>, <paramref name="shortBy"/> (m, model space: how much nearer the shoulder
    /// than the arm folds), <paramref name="past"/> (the shoulder, wrist and body part alone: NaN until read once - from
    /// then on worked out every frame), the wrist it judged (<paramref name="wrist"/>, world; NaN: none yet), the hand's turn
    /// it judged (<paramref name="fingers"/>, <paramref name="face"/>: world), <paramref name="armNear"/> (m, model space: as
    /// near the shoulder as the arm folds) and <paramref name="undoBy"/> (m, world: how far the palm's later changes - the
    /// other hand under it, Customize+'s undo - moved the palm it judged). The slide judge's last:
    /// <paramref name="slideThere"/> (NaN: none yet) and whether it let the slide through.
    /// </summary>
    internal bool DebugReach(int side, out string move, out float score, out float shortBy, out float past, out float slideThere, out bool slideTaken,
        out Vector3 wrist, out Vector3 fingers, out Vector3 face, out float armNear, out float undoBy) {
        reachReadout = true;
        move = string.Empty;
        score = shortBy = armNear = undoBy = 0;
        past = slideThere = float.NaN;
        slideTaken = false;
        wrist = new Vector3(float.NaN);
        fingers = face = Vector3.Zero;
        if(side is not (0 or 1) || hands[side] is not { } hold) return false;
        move = hold.ReachMoveNote;
        (score, shortBy, past) = (hold.JudgedScore, hold.JudgedShort, hold.JudgedPast);
        (slideThere, slideTaken) = (hold.SlideThere, hold.SlideTaken);
        (wrist, fingers, face, armNear, undoBy) = (hold.JudgedWrist, hold.JudgedFingers, hold.JudgedFace, hold.JudgedNear, hold.JudgedUndo);
        return true;
    }

    /// <summary>Dev only: DebugReach as it was (the earlier test scripts).</summary>
    internal bool DebugReach(int side, out string move, out float score, out float shortBy, out float past, out float slideThere, out bool slideTaken) =>
        DebugReach(side, out move, out score, out shortBy, out past, out slideThere, out slideTaken, out _, out _, out _, out _, out _);

