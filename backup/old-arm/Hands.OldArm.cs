// Cut from the plugin when APE's arm became the only one. Not built: see README.md.

// ---- Hands.cs 64-64 (at tag old-arm-last, less the branches to Pr96)
        public float Roll;                  // the forearm's roll last frame (keeps it from flipping sides)

// ---- Hands.cs 73-85 (at tag old-arm-last, less the branches to Pr96)
        public bool HasRoll;
        public float ArmSwing;              // natural arms (the penis grip): the elbow swung round the shoulder-to-wrist line from Pole (degrees; searched near last frame's)
        public bool HasArmSwing;
        public ArmSwing ElbowWay;                     // plain holds: the elbow's way and where it's swinging to, in the chest's frame (ElbowSwingFor)
        public float ElbowSwing;                   // (...and how far that's swung off the way it'd have, radians - for the log)
        public float ElbowSwingCost;               // (...and how bad that swing still is: wrist past its easy bend, arm in a torso - for the log)
        public Vector3 ElbowSwingParts;            // (that cost's wrist, torso and shoulder parts - for the log)
        public float ShoulderGuess;                // (...the shoulder past its range as worked out for the swing, degrees)
        public int SwingFrame;                     // (...the frame that and the reach below are from)
        public float ReachScore;                   // plain holds: how far past what an arm does the spot is (ArmReaching.Reach; 1: the limit)
        public bool ReachOut;                      // (...out of reach: the arm's kept calm - no re-aiming, the elbow where it is - while the hand lets go)
        public float ReachBackFor;                 // (...let go of for that: seconds the spot's been well back in reach)
        public string ReachWhy = string.Empty;     // (...and what it was out of reach by, for the log)

// ---- Hands.cs 88-93 (at tag old-arm-last, less the branches to Pr96)
        public float? ArmGoal;              // (...crossing over to another side the wrist can do: the swing it's going to,
        public int ArmWay;                  // and which way round: +1 / -1)
        public float NaturalTwist;          // (...the hand's twist the wrist was last asked for, degrees: the next kept within half a turn of it)
        public bool HasNaturalTwist;
        public float? NaturalRoll;          // (...the forearm's roll and the hand's angles as posed last frame: neither turns
        public Vector3? NaturalAngles;      // more than 720 degrees a second from them - a let-go or turn-over blended, not snapped)

// ---- Hands.cs 116-131 (at tag old-arm-last, less the branches to Pr96)
        public bool ReachMoveDue;           // (landed on the surface, not yet checked for being a little too near its shoulder: SurfaceReachGate, once a landing)
        public bool ReachSearchDue;         // (...the frame's judging says it is: the spots round it aimed next frame, the nearest the arm reaches taken)
        public float ReachDueFor;           // (...waiting since the landing / the move for an aim that's settled: seconds, frames - ReachWaitMost at most)
        public int ReachDueFrames;
        public float ReachGateScore;        // (...the judging that sent it looking round, and on which frame)
        public string ReachGateWhen = string.Empty;
        public Vector3 ReachUndoWas = new(float.NaN);   // (what the palm's later changes did to it last frame: settled once they hold still)
        public int ReachMoved;              // (...moved this landing so far - checked again once after each, twice at most - and the spot first asked
        public int ReachAskTri = -1;        // for, on the surface: never moved further than ReachFromAsked from it)
        public Vector3 ReachAskBary;
        public string ReachMoveNote = string.Empty;   // (dev, for the game checks - DebugReach: what that check last decided, the frame's own
        public float JudgedScore, JudgedShort, JudgedPast = float.NaN;   // judging of the anchor (score, short term m, Past), the slide judge's last
        public float SlideThere = float.NaN;                 // score and whether it let the slide through; the wrist judged (world), the
        public bool SlideTaken;                              // turn judged (world), the arm's nearest (model), how far the later changes
        public Vector3 JudgedWrist = new(float.NaN), JudgedFingers, JudgedFace;   // moved the judged palm (m, world))
        public float JudgedNear, JudgedUndo;

// ---- Hands.cs 178-179 (at tag old-arm-last, less the branches to Pr96)
        public float GripTopRoom = GripTopStart;   // ("The top" / "Underneath": how far round from the side grip the hand turns toward it, degrees - natural arms widen / narrow it by the wrist's bend)
        public int GripTopFrom;                     // (the GripFrom that room is for: another, and it starts afresh)

// ---- Hands.cs 207-211 (at tag old-arm-last, less the branches to Pr96)
        public float LooseKeepBad = float.NaN, LooseFlipBad = float.NaN;   // (...how far outside its ranges the arm was that way and the other, when last weighed)
        public DateTime LooseWeighedAt, LooseLogAt;
        public bool LooseWeighed;           // (...weighed once already: after that, only a clearly better way is taken)
        public float ArmBad;                // natural arms: how far outside its ranges the arm was last frame (degrees, as the swing search weighs it)
        public float WristBend;             // (the wrist's bend last wanted, radians - for the log)

// ---- Hands.cs 306-309 (at tag old-arm-last, less the branches to Pr96)
    // Plain holds' kept elbow swing (ElbowSwing.cs, ArmReach.cs). Upstream has it off since 0.1.1610: its 0.1.1606 version
    // moved elbows late and in steps, and landed hands turned wrong. Here it's on - reworked since (the reach judged first,
    // the surface, no turn fed back from the last frame). Off: plain holds as upstream poses them.
    private static readonly bool PlainSwingOn = true;

// ---- Hands.cs 1047-1047 (at tag old-arm-last, less the branches to Pr96)
        if(hold.GripTopFrom != hold.GripFrom) { hold.GripTopFrom = hold.GripFrom; hold.GripTopRoom = GripTopStart; }

// ---- Hands.cs 1064-1067 (at tag old-arm-last, less the branches to Pr96)
            // (never wider than it takes to get there: widened past that while the wrist was easy, it took seconds to
            // narrow back before the hand moved at all once the wrist wasn't)
            hold.GripTopRoom = MathF.Min(hold.GripTopRoom, MathF.Abs(toward) * 180 / MathF.PI + 5);
            var room = Math.Clamp(hold.GripTopRoom, 0f, 180f) * MathF.PI / 180;

// ---- Hands.cs 1147-1149 (at tag old-arm-last, less the branches to Pr96)
    // "The top" / "Underneath" turned from the side grip: this far to start with (and always, without natural arms); then
    // natural arms keep the wrist inside about what the game's own clips bend it (Knowledge Vault, Arm and Leg Joint Ranges)
    private const float GripTopStart = 45f, WristEasyBend = 50f, WristEasySide = 45f;

// ---- Hands.cs 1391-1491 (at tag old-arm-last, less the branches to Pr96)
    /// <summary>The elbow's way (round the shoulder-to-wrist line) that lets the forearm lie along the palm - so the
    /// wrist needn't bend right back to make the palm face the skin. Left as it is if it's fine already; else the
    /// nearest way round that's fine (a little turn is preferred to a big one).</summary>
    private static Vector3 PalmFriendlyPole(Vector3 shoulder, Vector3 dir, float d, float upperLength, float foreLength, Vector3 wristTarget, Vector3 palmFace, Vector3 pole) {
        palmFace = SafeNormal(palmFace, -Vector3.UnitZ);
        var cos = Math.Clamp((upperLength * upperLength + d * d - foreLength * foreLength) / (2 * upperLength * MathF.Max(d, 1e-4f)), -1, 1);
        float Cost(Vector3 p, float turned) {
            var elbow = shoulder + dir * upperLength * cos + p * upperLength * MathF.Sqrt(MathF.Max(0, 1 - cos * cos));
            var fore = SafeNormal(wristTarget - elbow, dir);
            // how far off lying along the palm the forearm is (0: in the palm's plane; 1: straight into / out of it),
            // past about 40 degrees it starts to count; and a small price for turning the elbow away from where it was
            var off = MathF.Max(0, MathF.Abs(Vector3.Dot(fore, palmFace)) - 0.64f);
            // (and never in toward the body's middle - the elbow would go into the chest)
            var outward = MathF.Sign(shoulder.X);
            var inside = MathF.Max(0, MathF.Abs(shoulder.X) * 0.6f - elbow.X * outward);
            return off * 4 + turned * turned * 0.15f + inside * 40;
        }
        var bestPole = pole;
        var best = Cost(pole, 0);
        if(best <= 0) return pole;
        for(var step = -10; step <= 10; step++) {
            if(step == 0) continue;
            var turned = step / 10f * MathF.PI * 0.8f;   // (up to about 145 degrees round, either way)
            var p = Vector3.Transform(pole, Quaternion.CreateFromAxisAngle(dir, turned));
            var cost = Cost(p, MathF.Abs(turned));
            if(cost < best) { best = cost; bestPole = p; }
        }
        return bestPole;
    }

    // the palm must face where it goes: the roll is shared out along the forearm (not stopped short), only a near
    // half turn is held back (so it never flips over); the wrist bends up to 90 degrees
    private const float MaxForearmRoll = ArmReaching.RollMost, MaxWristBend = ArmReaching.BendMost;   // (175 and 90 degrees: ArmReach.cs judges a reach by the same)
    private const float MaxHoldingRoll = 95f * MathF.PI / 180;

    /// <summary>Turns the hand by <paramref name="turn"/> the way an arm does: its roll round the forearm shared out -
    /// half by the forearm (from the elbow), more at the wrist (its helper bone), all of it in the hand - and the rest a
    /// bend at the wrist, each only as far as an arm goes.</summary>
    /// <summary>The hand's <paramref name="turn"/> split as an arm does it: its roll round the forearm (kept on the side it
    /// went last frame, held to what a forearm turns) and the bend left at the wrist (held to what a wrist bends).
    /// <paramref name="store"/>: noted on the hold as this frame's (the last round).</summary>
    private static void SplitWristTurn(Vector3 axis, Quaternion turn, HandHold hold, bool store, out float roll, out Quaternion bend) {
        if(arm96) { SplitWristTurn96(axis, turn, hold, store, out roll, out bend); return; }
        // split the turn: its roll round the forearm, and the bend that's left
        var along = Vector3.Dot(new Vector3(turn.X, turn.Y, turn.Z), axis);
        var rollQ = new Quaternion(axis * along, turn.W);
        if(rollQ.LengthSquared() < 1e-8f) rollQ = Quaternion.Identity;
        rollQ = Quaternion.Normalize(rollQ);
        // signed, round the forearm (both parts from the normalized roll: the raw axial part against the normalized W
        // read a roll too small whenever the wrist also bent, and left the rest of the roll in the bend)
        roll = 2 * MathF.Atan2(Vector3.Dot(new Vector3(rollQ.X, rollQ.Y, rollQ.Z), axis), rollQ.W);
        if(roll > MathF.PI) roll -= 2 * MathF.PI;
        if(roll < -MathF.PI) roll += 2 * MathF.PI;
        // round the back (near a half turn either way): the way it went last frame, not flipping sides each frame
        // (...only there: kept on last frame's side from anywhere, a forearm once taken round the back stayed wrung the
        // long way - the wrist turned right round on itself - till the hand came all the way back past where it began)
        const float roundBack = 150f * MathF.PI / 180;
        if(hold.HasRoll && MathF.Abs(roll) > roundBack && MathF.Abs(hold.Roll) > roundBack && MathF.Sign(roll) != MathF.Sign(hold.Roll))
            roll += MathF.Sign(hold.Roll) * 2 * MathF.PI;
        // holding hands: only as far as a forearm turns comfortably (the palm a bit off rather than the forearm wrung)
        var maxRoll = ZoneDef.All[hold.Zone].Kind == ZoneKind.Hand ? MaxHoldingRoll : MaxForearmRoll;
        roll = Math.Clamp(roll, -maxRoll, maxRoll);
        // (the bend is what's left of the turn once the clamped roll is taken out)
        bend = Quaternion.Normalize(turn * Quaternion.Inverse(Quaternion.CreateFromAxisAngle(axis, roll)));
        var bendAngle = 2 * MathF.Acos(Math.Clamp(MathF.Abs(bend.W), 0, 1));
        if(store) {
            hold.Roll = roll;
            hold.HasRoll = true;
            hold.WristBend = bendAngle;
        }
        if(bendAngle > MaxWristBend) bend = Quaternion.Slerp(Quaternion.Identity, bend, MaxWristBend / bendAngle);
    }

    /// <summary>The hand's whole turn as <see cref="WristLimited"/> will leave it (the forearm's roll included), for turning
    /// the hand alone in the rounds before the last.</summary>
    private static Quaternion LimitedHandTurn(Vector3 elbow, Vector3 wrist, Quaternion turn, HandHold hold) {
        var axis = SafeNormal(wrist - elbow, Vector3.UnitY);
        SplitWristTurn(axis, turn, hold, false, out var roll, out var bend);
        return Quaternion.Normalize(bend * Quaternion.CreateFromAxisAngle(axis, roll));
    }

    private unsafe void WristLimited(Body body, hkaPose* pose, int side, int fore, int hand, Vector3 elbow, Vector3 wrist, Quaternion turn, HashSet<int> touched, HandHold hold) {
        var axis = SafeNormal(wrist - elbow, Vector3.UnitY);
        SplitWristTurn(axis, turn, hold, true, out var roll, out var bend);
        Quaternion Roll(float share) => Quaternion.CreateFromAxisAngle(axis, roll * share);
        var s = SideName[side];
        // the helpers start from the skeleton's rest (not the animation's twist)
        var wristHelper = BoneIndex(body, pose, $"n_hte_{s}");
        var elbowHelper = BoneIndex(body, pose, $"n_hhiji_{s}");
        if(wristHelper >= 0) ResetToReference(body, pose, wristHelper, touched);
        if(elbowHelper >= 0) ResetToReference(body, pose, elbowHelper, touched);
        // half the roll in the forearm (it carries the hand and the helpers with it)...
        RotateSubtree(body, pose, fore, elbow, Roll(0.5f), touched);
        // ...the elbow's helper turned back a little (the skin at the elbow barely turns), the wrist's on further...
        if(elbowHelper >= 0 && Read(pose, elbowHelper, out var elbowHelperAt, out _)) RotateSubtree(body, pose, elbowHelper, elbowHelperAt, Roll(-0.25f), touched);
        if(wristHelper >= 0 && Read(pose, wristHelper, out var wristHelperAt, out _)) RotateSubtree(body, pose, wristHelper, wristHelperAt, Roll(0.3f), touched);
        // ...and the hand the rest of its roll, then its bend
        Read(pose, hand, out var wristNow, out _);
        RotateSubtree(body, pose, hand, wristNow, Quaternion.Normalize(bend * Roll(0.5f)), touched);
    }


// ---- Hands.cs 2253-2421 (at tag old-arm-last, less the branches to Pr96)
    /// <summary>Rolls the upper arm round its own length so the inside of the elbow (its front, from the skeleton's
    /// rest pose: the side facing forward there) faces the way the forearm goes.</summary>
    private unsafe void AlignElbow(Body body, hkaPose* pose, int upper, int fore, Vector3 shoulder, Vector3 elbow, Vector3 reached, HashSet<int> touched) {
        var axis = elbow - shoulder;
        if(axis.LengthSquared() < 1e-8f) return;
        axis = Vector3.Normalize(axis);
        var bendTo = reached - elbow;
        bendTo -= axis * Vector3.Dot(bendTo, axis);
        if(bendTo.LengthSquared() < 1e-6f) return;   // (straight: no bend to line up with)
        var front = ElbowFront(pose, upper, fore);
        if(!Read(pose, upper, out _, out var turnNow)) return;
        var frontNow = Vector3.Transform(front, turnNow) * (config.ElbowFlip ? -1 : 1);
        frontNow -= axis * Vector3.Dot(frontNow, axis);
        if(frontNow.LengthSquared() < 1e-8f) return;
        Vector3 a = Vector3.Normalize(frontNow), b = Vector3.Normalize(bendTo);
        var roll = MathF.Atan2(Vector3.Dot(Vector3.Cross(a, b), axis), Vector3.Dot(a, b));
        RotateSubtree(body, pose, upper, shoulder, Quaternion.CreateFromAxisAngle(axis, roll), touched);
    }

    private Dictionary<(nint Skeleton, int Bone), Vector3> elbowFront = new();

    /// <summary>The elbow's inside in the upper arm's own space (rest pose: forward, across the arm).</summary>
    private unsafe Vector3 ElbowFront(hkaPose* pose, int upper, int fore) {
        var key = ((nint)pose->Skeleton, upper);
        if(elbowFront.TryGetValue(key, out var front)) return front;
        var restUpper = RestTransform(pose, upper);
        var restFore = RestTransform(pose, fore);
        var restAxis = SafeNormal(restFore.At - restUpper.At, -Vector3.UnitY);
        var forward = Vector3.UnitZ - restAxis * Vector3.Dot(Vector3.UnitZ, restAxis);
        front = Vector3.Transform(SafeNormal(forward, Vector3.UnitZ), Quaternion.Inverse(restUpper.Turn));
        return elbowFront[key] = front;
    }

    // ---- natural arms (the penis grip, NaturalArm.cs): the elbow a hinge, swung so the wrist stays in its range
    private readonly Dictionary<(nint Skeleton, int Upper), ArmRest?> naturalArmRests = new();
    private readonly DateTime[] naturalArmLogged = new DateTime[2];

    /// <summary>An arm's rest for natural arms, from the skeleton (kept); null if its bones don't hang as an arm's do.</summary>
    private unsafe ArmRest? NaturalArmRest(Body body, hkaPose* pose, int side, int upper, int fore, int hand) {
        var key = ((nint)pose->Skeleton, upper);
        var parents = pose->Skeleton->ParentIndices;
        var reference = pose->Skeleton->ReferencePose;
        static Quaternion Turn(in hkQsTransformf t) => Quaternion.Normalize(new Quaternion(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W));
        var armBones = upper >= 0 && fore >= 0 && hand >= 0 && Math.Max(upper, Math.Max(fore, hand)) < Math.Min(reference.Length, parents.Length) &&
            parents[fore] == upper && parents[hand] == fore;
        // (kept per skeleton's address - checked still to be that skeleton's: another can come at the same address)
        if(naturalArmRests.TryGetValue(key, out var cached) && (cached == null ? !armBones :
            cached.ForeBone == fore && cached.HandBone == hand && armBones &&
            MathF.Abs(Quaternion.Dot(cached.Fore, Turn(reference[fore]))) > 1 - 1e-6f && Vector3.DistanceSquared(cached.ForeOffset, ToVector(reference[hand].Translation)) < 1e-10f &&
            (cached.WristHelperBone < 0 || (cached.WristHelperBone < parents.Length && parents[cached.WristHelperBone] == fore)) &&
            (cached.ElbowHelperBone < 0 || (cached.ElbowHelperBone < parents.Length && parents[cached.ElbowHelperBone] == fore)))) return cached;
        ArmRest? rest = null;
        var s = SideName[side];
        var entry = Array.FindIndex(JointLimitTable, e => e.Bone == $"j_ude_a_{s}");
        if(entry >= 0 && armBones) {
            // (the shoulder's range as the let-go check has it - JointOver - so the two agree)
            var (_, twistMin, twistMax, bendMin, bendMax) = JointLimitTable[entry];
            const float room = JointLimitRoom;
            var foreRest = Turn(reference[fore]);
            var foreOffset = ToVector(reference[hand].Translation);
            var hinge = NaturalArm.Hinge(ToVector(reference[fore].Translation), foreRest, foreOffset);
            rest = new ArmRest {
                UpperBone = upper, ForeBone = fore, HandBone = hand,
                Upper = Turn(reference[upper]), Fore = foreRest, Hand = Turn(reference[hand]),
                ForeOffset = foreOffset, UpperHinge = hinge, ForeHinge = Vector3.Transform(hinge, Quaternion.Inverse(foreRest)),
                UpperLimit = new(new(twistMin - room, twistMax + room), new(bendMin.X - room, bendMax.X + room), new(bendMin.Y - room, bendMax.Y + room)),
                Wrist = NaturalArm.Wrist(side), ForeTwist = NaturalArm.ForeTwist(side),
            };
            // (the helpers, where they hang from the forearm)
            var wristHelper = BoneIndex(body, pose, $"n_hte_{s}");
            if(wristHelper >= 0 && wristHelper < reference.Length && parents[wristHelper] == fore) { rest.WristHelperBone = wristHelper; rest.WristHelper = Turn(reference[wristHelper]); }
            var elbowHelper = BoneIndex(body, pose, $"n_hhiji_{s}");
            if(elbowHelper >= 0 && elbowHelper < reference.Length && parents[elbowHelper] == fore) { rest.ElbowHelperBone = elbowHelper; rest.ElbowHelper = Turn(reference[elbowHelper]); }
        }
        naturalArmRests[key] = rest;
        return rest;
    }

    /// <summary>The arm as it is now, for <see cref="NaturalArm"/>: the shoulder, the upper arm's parent's turn, and the
    /// elbow / wrist offsets in the upper arm's / forearm's own frames.</summary>
    private static unsafe bool NaturalArmNow(hkaPose* pose, ArmRest rest, out Vector3 shoulder, out Quaternion parent, out Quaternion upperNow,
        out Vector3 upperOffset, out Vector3 foreOffset) {
        upperOffset = foreOffset = default;
        parent = Quaternion.Identity;
        if(!Read(pose, rest.UpperBone, out shoulder, out upperNow) || !Read(pose, rest.ForeBone, out var elbow, out var foreNow) ||
           !Read(pose, rest.HandBone, out var wrist, out _) || !Read(pose, pose->Skeleton->ParentIndices[rest.UpperBone], out _, out parent)) return false;
        upperOffset = Vector3.Transform(elbow - shoulder, Quaternion.Inverse(upperNow));
        foreOffset = Vector3.Transform(wrist - elbow, Quaternion.Inverse(foreNow));
        return true;
    }

    /// <summary>Natural arms, once a frame: the elbow's swing round the shoulder-to-wrist line that lets the wrist turn the
    /// hand to <paramref name="handGoal"/> inside its range: all round on a hold's first frame (<see cref="NaturalArm.Search"/>),
    /// after it near last frame's, or crossing over (<see cref="NaturalArm.Follow"/>).</summary>
    private unsafe void PickArmSwing(hkaPose* pose, int side, ArmRest rest, Vector3 dir, float d, float upperLength, float foreLength, Vector3 pole,
        Quaternion handGoal, HandHold hold, float dt, bool you) {
        using var timing = Time("hands: arm swing");
        if(!NaturalArmNow(pose, rest, out var shoulder, out var parent, out _, out var upperOffset, out var foreOffset)) return;
        // (the first frame: all the way round; after it, only as far from last frame's as the elbow moves in a frame - the
        // elbow speed setting: 40 degrees a second for each, 240 at the default)
        // (stuck on a side the wrist can't do while the other side can: crossed over to it - NaturalArm.Follow)
        float? twistNear = hold.HasNaturalTwist ? hold.NaturalTwist : null;
        ArmPose arm;
        float picked;
        if(!hold.HasArmSwing)
            picked = NaturalArm.Search(rest, side, parent, shoulder, dir, d, upperLength, foreLength, pole, handGoal, twistNear, 0, null, upperOffset, foreOffset, out arm);
        else picked = NaturalArm.Follow(rest, side, parent, shoulder, dir, d, upperLength, foreLength, pole, handGoal, twistNear, hold.ArmSwing,
            MathF.Max(2, 40 * config.ElbowEase * Math.Clamp(dt, 0, 0.1f)), ref hold.ArmGoal, ref hold.ArmWay, upperOffset, foreOffset, out arm);
        hold.ArmSwing = picked;
        hold.HasArmSwing = true;
        hold.ArmBad = arm.Bad;
        if(LoggingOn && (arm.WristExcess > 5 || arm.UpperExcess > 0) && (DateTime.UtcNow - naturalArmLogged[side]).TotalSeconds > 1) {
            naturalArmLogged[side] = DateTime.UtcNow;
            Log.Warning(FormattableString.Invariant($"[arm] {(you ? "you" : "them")}, {(side == 0 ? "left" : "right")}: wrist {arm.WristExcess:0}° past its range, upper arm {arm.UpperExcess:0}°, elbow swung {picked:0}°{(hold.ArmGoal != null ? " (crossing over)" : "")}"));
        }
    }

    /// <summary>Natural arms: how far outside its ranges the arm would be with the hand turned to <paramref name="handGoal"/>,
    /// its elbow swung wherever suits that best (all the way round) - degrees, as the swing search weighs it; NaN: not known.</summary>
    private static unsafe float ArmBadFor(hkaPose* pose, int side, ArmRest rest, Vector3 dir, float d, float upperLength, float foreLength, Vector3 pole, Quaternion handGoal) {
        if(!NaturalArmNow(pose, rest, out var shoulder, out var parent, out _, out var upperOffset, out var foreOffset)) return float.NaN;
        NaturalArm.Search(rest, side, parent, shoulder, dir, d, upperLength, foreLength, pole, handGoal, null, 0, null, upperOffset, foreOffset, out var arm);
        return arm.Bad;
    }

    /// <summary>Natural arms: the arm posed by <see cref="NaturalArm.Pose"/> - the upper arm and the forearm on the elbow's
    /// hinge, the forearm rolled by what the wrist can't twist, the hand turned inside the wrist's range - and the wrist's and
    /// elbow's helper bones turned as the game's animations turn them. <paramref name="keepTwist"/>: the hand's twist, the
    /// forearm's roll and the hand's angles noted for the next frame.</summary>
    private unsafe bool PoseNaturalArm(Body body, hkaPose* pose, int side, ArmRest rest, Vector3 dir, float d, float upperLength, float foreLength,
        Vector3 pole, Quaternion handGoal, HandHold hold, bool keepTwist, float dt, HashSet<int> touched) {
        using var timing = Time("hands: natural arm");
        if(!NaturalArmNow(pose, rest, out var shoulder, out var parent, out var upperNow, out var upperOffset, out var foreOffset)) return false;
        var arm = NaturalArm.Pose(rest, side, parent, shoulder, dir, d, upperLength, foreLength, pole, handGoal, hold.HasNaturalTwist ? hold.NaturalTwist : null,
            upperOffset, foreOffset, hold.NaturalRoll, hold.NaturalAngles, 720 * Math.Clamp(dt, 0, 0.1f));
        if(keepTwist) {
            hold.NaturalTwist = arm.Twist; hold.HasNaturalTwist = true;
            hold.NaturalRoll = arm.ForeRoll; hold.NaturalAngles = arm.HandAngles;
            // "The top" / "Underneath": turned toward it only as far as the wrist bends easily - narrowed while it's bent
            // further, widened again while it's well inside
            if(hold.GripFrom is 1 or 2) {
                var step = Math.Clamp(dt, 0, 0.1f);
                float bend = MathF.Abs(arm.HandAngles.Y), sideways = MathF.Abs(arm.HandAngles.Z);
                // (slowly: a stroke bends it more at one end than the other - followed quickly, the hand slid round the
                // shaft and back with every stroke)
                if(arm.WristExcess > 1 || bend > WristEasyBend || sideways > WristEasySide) hold.GripTopRoom = MathF.Max(0, hold.GripTopRoom - 20 * step);
                else if(bend < WristEasyBend - 6 && sideways < WristEasySide - 6) hold.GripTopRoom = MathF.Min(180, hold.GripTopRoom + 10 * step);
            }
        }
        RotateSubtree(body, pose, rest.UpperBone, shoulder, Quaternion.Normalize(arm.Upper * Quaternion.Inverse(upperNow)), touched);
        if(!Read(pose, rest.ForeBone, out var elbowNow, out var foreNow)) return false;
        RotateSubtree(body, pose, rest.ForeBone, elbowNow, Quaternion.Normalize(arm.Fore * Quaternion.Inverse(foreNow)), touched);
        // the hand and fingers: the skeleton's rest (none of the animation's), then turned as far as the wrist goes
        ResetToReference(body, pose, rest.HandBone, touched);
        if(Read(pose, rest.HandBone, out var wristNow, out var handNow))
            RotateSubtree(body, pose, rest.HandBone, wristNow, Quaternion.Normalize(arm.Hand * Quaternion.Inverse(handNow)), touched);
        // the wrist's helper half the hand's twist about the forearm, the elbow's halfway between the upper arm and the forearm
        var foreInverse = Quaternion.Inverse(arm.Fore);
        if(rest.WristHelperBone >= 0 && Read(pose, rest.WristHelperBone, out var wristHelperAt, out var wristHelperNow)) {
            var want = arm.Fore * NaturalArm.WristHelper(rest, foreInverse * arm.Hand);
            RotateSubtree(body, pose, rest.WristHelperBone, wristHelperAt, Quaternion.Normalize(want * Quaternion.Inverse(wristHelperNow)), touched);
        }
        if(rest.ElbowHelperBone >= 0 && Read(pose, rest.ElbowHelperBone, out var elbowHelperAt, out var elbowHelperNow)) {
            var want = arm.Fore * NaturalArm.ElbowHelper(rest, Quaternion.Inverse(arm.Upper) * arm.Fore);
            RotateSubtree(body, pose, rest.ElbowHelperBone, elbowHelperAt, Quaternion.Normalize(want * Quaternion.Inverse(elbowHelperNow)), touched);
        }
        return true;
    }


// ---- Hands.cs 2964-2965 (at tag old-arm-last, less the branches to Pr96)
                // the fingers go round it, one way or the other: whichever the arm can do best (weighed with the arm below -
                // the elbow swung for it - and kept); till then, down if they can (an overhand grip), else toward your middle

// ---- Hands.cs 3161-3169 (at tag old-arm-last, less the branches to Pr96)
            // a hand resting on the skin asked to slide to another skin point: where it'd be there (judged with the arm, below)
            var slideJudge = false;
            var slideVertex = -1;
            SkinCloud? slideCloud = null;
            SurfaceHit slideHit = default;
            Vector3 slideTarget = default, slideFace = default, slideFingers = default;
            // (gliding over to a new spot: the anchor's own aim, for the arm to judge - its palm and turn)
            Vector3? judgePalm = null;
            Vector3 judgeFace = default, judgeFingers = default;

// ---- Hands.cs 3378-3379 (at tag old-arm-last, less the branches to Pr96)
                        var (anchorSpot, anchorFacing) = (spot, facing);
                        var gliding = hold.SpotLag.LengthSquared() > 1e-8f || hold.FacingBlend < 0.999f && hold.FacingFrom != Vector3.Zero;   // (a tenth of a mm left: there)

// ---- Hands.cs 3388-3394 (at tag old-arm-last, less the branches to Pr96)
                        // the aim of a hold on a spot of the skin (your model space): where the palm goes, turned how - the hand
                        // posed on its spot as it glides over; and for the arm to judge the spot itself (the anchor's, not where
                        // the glide has the palm now), a spot it's asked to slide to, and one it may be moved to (SurfaceReachSpots)
                        // - one aim for all, so what's judged is what the hand will do there. `across`: the fingers laid across
                        // the palm, as the frame lays the posed hand's further on. `posed`: the posed hand's own, this frame's
                        // first - what moves the hand's way on (TouchAim); the others read it
                        (Vector3 Palm, Vector3 Face, Vector3 Fingers) AimOn(Vector3 onSkinAt, Vector3 outward, int vertex, bool across, bool posed = false) {

// ---- Hands.cs 3413-3424 (at tag old-arm-last, less the branches to Pr96)
                        (palmTarget, palmFace, fingerWay) = AimOn(spotMine, outMine, hold.ClickedVertex, false, posed: true);
                        // (gliding over: judged on the anchor's own spot, its own facing - the posed palm's still on its way. On the
                        // surface only: the points' landing isn't on the spot a slide was judged on (it drifts), and judged there at
                        // once a slide up the back flipped out and back that the glide used to carry over)
                        if(gliding && hold.SurfMesh != null) {
                            var judged = AimOn(ToMine(anchorSpot), SafeNormal(TurnToMine(anchorFacing), -faceWas), hold.ClickedVertex, true);
                            (judgePalm, judgeFace, judgeFingers) = (judged.Palm, judged.Face, judged.Fingers);
                        }
                        // (a landing judged a little too near your shoulder (SurfaceReachGate, last frame): the spots round it it may
                        // move to, aimed the same way here - judged with the arm below, as the anchor is)
                        if(hold.ReachSearchDue && hold.SurfMesh != null && hold.SurfMesh == surfaceNow && hold.SurfCloud == skinCloud && shoulderRead)
                            SurfaceReachSpots(hold, def.Kind, ToMine, TurnToMine, shoulder, FromMine(shoulder), rootScale.Y, (at, outward) => AimOn(at, outward, hold.ClickedVertex, true));

// ---- Hands.cs 3441-3442 (at tag old-arm-last, less the branches to Pr96)
                            if(vertex != hold.ClickedVertex)
                                shape = vertex >= 0 && vertex < skinCloud.Vertices.Count ? PresetFor(skinCloud, skinCloud.Vertices[vertex], approach, out shapeSide, hold.Actor != actor, side) : null;

// ---- Hands.cs 3458-3468 (at tag old-arm-last, less the branches to Pr96)
                            if(posed || vertex != hold.ClickedVertex) {
                                var at = vertex >= 0 && vertex < skinCloud.Vertices.Count && (vertex != hold.ClickedVertex || hold.ClickedCloud == skinCloud)
                                    ? skinCloud.Vertices[vertex].Rest : choice.At;
                                var jumped = Vector3.Distance(at, choice.At) >= HandWay.Jump;
                                if(jumped) roundWas = default;
                                // (on someone else: unless it'd twist the wrist right round)
                                var kept = !jumped && choice.Started && choice.Now.Preset == shape && choice.Now.Side == shapeSide ? choice.Now.Gate : (bool?)null;
                                var gate = shape != null && (hold.Actor == actor || WayOf(shape, shapeSide) is { } shapeWay &&
                                    Vector3.Dot(shapeWay, reachSpot) > (kept is { } wasOn ? (wasOn ? -0.4f : -0.2f) : -0.3f));
                                HandWay.Step(ref choice, (shape, shape == null ? 0 : shapeSide, gate), at, dt);
                            }

// ---- Hands.cs 3509-3512 (at tag old-arm-last, less the branches to Pr96)
                            if(posed) {
                                hold.Way = choice;
                                hold.RoundWayWas = roundWas;
                            }

// ---- Hands.cs 3514-3539 (at tag old-arm-last, less the branches to Pr96)
                        if(touch && shoulderRead) {
                            // asked to slide to another skin point: where the hand would be there, turned how - for the arm to
                            // say whether it reaches it (below, once this frame's arm is read)
                            // (on the surface: the very spot it would land on - the one the mouse is on, else the point's own
                            // surface vertex - facing as a landing there would; else the skin point's, its skin facing the same
                            // side as the skin the hand's on: some skins' own facings point inward)
                            Vector3 slideAt = default, slideOut = default;
                            var slideFound = false;
                            if(hold.SlideTo >= 0 && hold.SlideCloud == skinCloud && hold.SlideTo < skinCloud.Vertices.Count && Pose(hold.Actor, out _) is var slidePose && slidePose != null) {
                                if(surfaceNow != null && SurfaceLandingNow(hold.Actor, skinCloud, surfaceNow, hold.SlideHit, hold.SlideTo, FromMine(shoulder), out slideAt, out var slideFacing)) {
                                    slideOut = SafeNormal(TurnToMine(slideFacing), outMine);
                                    slideFound = true;
                                } else if(SkinPointNow(BodyFor(hold.Actor), slidePose, skinCloud, skinCloud.Vertices[hold.SlideTo], out slideAt, out var slideNormal)) {
                                    slideOut = SafeNormal(TurnToMine(Vector3.Dot(slideNormal, facing) < 0 ? -slideNormal : slideNormal), outMine);
                                    slideFound = true;
                                }
                            }
                            if(slideFound) {
                                // (try the landing itself: the first step carries too, a click far off takes that spot's shape)
                                (slideTarget, slideFace, slideFingers) = AimOn(ToMine(slideAt), slideOut, hold.SlideTo, true);
                                slideJudge = true;
                                slideVertex = hold.SlideTo;
                                slideCloud = skinCloud;
                                slideHit = hold.SlideHit;
                            }
                        }

// ---- Hands.cs 3548-3553 (at tag old-arm-last, less the branches to Pr96)
            // (a slide that can't be judged - not on the skin's own points yet: gone to as it is)
            if(hold.SlideTo >= 0 && !slideJudge) { hold.ClickedVertex = hold.SlideTo; hold.ClickedCloud = hold.SlideCloud; hold.ClickedHit = hold.SlideHit; hold.AnchorWheel = float.NaN; }
            hold.SlideTo = -1;
            if(onSkin) tubeOn = grip;
            else palmTarget += fallbackShift;
            armRec?.Aim(hands, side, onSkin, surface, outward, palmTarget, palmFace, fingerWay, judgePalm, judgeFace, judgeFingers);

// ---- Hands.cs 3571-3575 (at tag old-arm-last, less the branches to Pr96)
            // (the turn as meant: whether the arm reaches the spot is judged by it - ElbowSwing.cs; gliding over to a new
            // spot, the turn meant there, not on the way)
            Vector3 meantFace = palmFace, meantFingers = SafeNormal(fingerWay - palmFace * Vector3.Dot(fingerWay, palmFace), fingerWay);
            var facePosed = palmFace;   // (the posed palm's facing, not eased: what it's seated along - below)
            if(judgePalm != null) (meantFace, meantFingers) = (judgeFace, SafeNormal(judgeFingers - judgeFace * Vector3.Dot(judgeFingers, judgeFace), judgeFingers));

// ---- Hands.cs 3614-3615 (at tag old-arm-last, less the branches to Pr96)
                        if(slideJudge) { hold.ClickedVertex = slideVertex; hold.ClickedCloud = slideCloud; hold.ClickedHit = slideHit; hold.AnchorWheel = float.NaN; }
                        hold.ReachMoveDue = false;

// ---- Hands.cs 3695-3707 (at tag old-arm-last, less the branches to Pr96)
            (_, meantFace, meantFingers) = Seated(palmTarget, meantFace, meantFingers);
            // (the spot the arm judges: the anchor's own, gliding over to it - else where the palm's posed)
            var palmPosed = palmTarget;
            palmTarget = PalmLater(palmTarget, palmFace);
            var judgedPalm = judgePalm is { } anchorPalm && Seated(anchorPalm, judgeFace, judgeFingers) is var (anchorSeated, anchorFace, _) ? PalmLater(anchorSeated, anchorFace) : palmTarget;
            armRec?.Seat(hands, side, seated, palmPosed, palmTarget, judgedPalm, palmFace, fingerWay, meantFace, meantFingers, handDelta);
            // (a landing's check waits for an aim that's settled: blended in, the hand's Customize+ undo measured on a frame
            // posed so and holding still - on a hold's first frame it's not measured yet, while it blends in it's off by what
            // the blend leaves of Customize+'s turns. Measured: the arm's judging rose 0.5 from the first frame to the next)
            var undoShift = palmTarget - palmPosed;
            var aimSettled = !hold.Releasing && !hold.Away && SmoothStep(hold.Weight) >= 0.999f && (!cancelling || hold.HasWantedHand) &&
                hold.TargetFrame == renderFrame - 1 && float.IsFinite(hold.ReachUndoWas.X) && Vector3.Distance(undoShift, hold.ReachUndoWas) * rootScale.Y <= ReachSettleWithin;
            hold.ReachUndoWas = undoShift;

// ---- Hands.cs 3748-3759 (at tag old-arm-last, less the branches to Pr96)
            // (only the elbow's way round the body reads the torso: with that off - the default - it isn't made, but its
            // skin bones are still read here, as making it did - see ReadTorsoBones)
            var torsoOn = config.SnapToSkin && (config.AvoidBody ? BuildTorso(actor) : ReadTorsoBones(actor));
            // (someone else held - a hug, a hand on their back: their body too, for your arm to go round)
            // (the penis grip made for the arm: theirs too - reaching round from beside / behind them, the arm went
            // through their hip)
            // (fingering someone: round them too)
            var gripRound = (grip && AdaptiveGrip(hold) || fingering) && hold.Actor != actor;
            if(torsoOn && hold.Actor != actor && def.Kind != ZoneKind.Hand && (!grip || gripRound)) {
                if(config.AvoidBody) AddTorsoOf(hold.Actor, rootAt, rootTurn, rootScale);
                else ReadTorsoBonesOf(hold.Actor);
            }

// ---- Hands.cs 3770-3771 (at tag old-arm-last, less the branches to Pr96)
            // (not the plain holds whose elbow is swung below: kept steady there - fed its own last way back, it would drift)
            var steadyOn = config.SteadyElbows || (hold.Actor == actor && handDemoSteadyOwn && (!PlainSwingOn || grip || fingering || looseGrip));

// ---- Hands.cs 3777-4089 (at tag old-arm-last, less the branches to Pr96)
            // natural arms (the penis grip, fingering, an ear / the tail / a lock of hair - NaturalArm.cs): the hand's turn
            // wanted, whatever the forearm does, and where the palm sits on the hand - the wrist's spot from the start
            // (fingering: the middle knuckle, not the palm)
            // (a lock held in front of you: the palm toward it took a wrist bent right back and the forearm rolled half round -
            // held at the forearm's limit on the wrong side of that, the palm went to the chest. Here the elbow swings out to
            // where the wrist can do it)
            var natural = grip || fingering || looseGrip ? NaturalArmRest(body, pose, side, upper, fore, hand) : null;
            var handGoal = Quaternion.Identity;
            Quaternion? looseFlipGoal = null;   // (...the hand with its fingers round it the other way)
            var palmOnHand = Vector3.Zero;
            if(natural != null) {
                ResetToReference(body, pose, hand, touched);
                if(PalmNormal(body, pose, side, out var restNormal, out var restFingers, out var restPalm) && Read(pose, hand, out var restWrist, out var restHand)) {
                    handGoal = Quaternion.Normalize(TurnFrame(restFingers, restNormal, fingerWay, palmFace) * restHand);
                    if(looseGrip) looseFlipGoal = Quaternion.Normalize(TurnFrame(restFingers, restNormal, -fingerWay, palmFace) * restHand);
                    palmOnHand = Vector3.Transform(fingering ? restFingers : restPalm - restWrist, Quaternion.Inverse(restHand));
                } else natural = null;
            }
            // any other hold: the same - the hand's turn as it'll end up, and where the palm sits on it, so the first round
            // already aims the wrist where the palm lands on the spot (aimed at the spot itself, the elbow's way was chosen
            // for a wrist a hand's length off)
            var priorFrame = preview ? 0 : renderFrame - 1;
            // (the turn wanted, never the one posed last frame: fed back, a hand that couldn't turn onto its spot moved the
            // next frame's aim, and that the hand's turn again - near its own shoulder the aim went round 17 deg a frame)
            if(hold.TargetFrame < priorFrame) {
                hold.ElbowWay = default;
                hold.ReachOut = false;
                hold.ReachBackFor = 0;
            }
            // (only the holds whose elbow is swung below - a grip, holding hands: as before)
            var plainOffset = false;
            // (...and the hand turned some other way - as meant, not eased; on a spot it's asked to slide to)
            Vector3 restNormalAt = default, restFingersAt = default;
            var restHandAt = Quaternion.Identity;
            if(PlainSwingOn && natural == null && !fingering && !grip && def.Kind != ZoneKind.Hand) {
                ResetToReference(body, pose, hand, touched);
                if(PalmNormal(body, pose, side, out var plainNormal, out var plainFingers, out _) && Read(pose, hand, out var plainWrist, out var plainHand)) {
                    (restNormalAt, restFingersAt, restHandAt) = (plainNormal, plainFingers, plainHand);
                    handGoal = Quaternion.Normalize(TurnFrame(plainFingers, plainNormal, fingerWay, palmFace) * plainHand);
                    palmOnHand = Vector3.Transform(PalmCentre(body, pose, side, plainWrist) - plainWrist, Quaternion.Inverse(plainHand));
                    plainOffset = true;
                }
            }
            // (not posed so this frame - the setting off, not a grip, no arm to pose - or not posed last frame (a pair too far
            // off to pose, a hold parked for GPose): started fresh)
            if(natural == null || hold.TargetFrame < priorFrame) {
                hold.HasArmSwing = hold.HasNaturalTwist = false;
                hold.ArmGoal = hold.NaturalRoll = null;
                hold.ArmWay = 0;
                hold.NaturalAngles = null;
                hold.GripTopRoom = GripTopStart;
            }
            Phase(ref phase, "set: 5 arm solve");
            var probePoles = preview ? null : ArmPolesNow(side);   // (debug logging on: the elbow's way step by step - ArmJitter.cs)
            // a few rounds: bend the arm so the palm (not the wrist) lands on the spot, with the hand posed as it'll end up
            for(var round = 0; round < 3; round++) {
                Read(pose, upper, out shoulder, out _);
                Read(pose, fore, out var elbow, out _);
                Read(pose, hand, out var wrist, out _);
                // (fingering: the middle knuckle is what's put on the spot - the hand turned as far as the wrist goes, the
                // fingers then still start on the way in)
                // (a spot out of the arm's reach - ElbowSwing.cs: aimed once, by the hand's turn as wanted. Its palm can't get
                // there; aimed again by where it got to, the arm chased it from frame to frame while the hand let go)
                var calm = plainOffset && hold.ReachOut && hold.SwingFrame == renderFrame;
                var palmNow = round > 0 && !calm ? (fingering && Read(pose, BoneIndex(body, pose, $"j_naka_a_{s}"), out var knuckleNow, out _) ? knuckleNow : PalmCentre(body, pose, side, wrist))
                    : natural != null || plainOffset ? wrist + Vector3.Transform(palmOnHand, handGoal) : wrist;
                var wristTarget = palmTarget - (palmNow - wrist);
                float upperLength = Vector3.Distance(shoulder, elbow), foreLength = Vector3.Distance(elbow, wrist);
                var toTarget = wristTarget - shoulder;
                distance = toTarget.Length();
                reach = upperLength + foreLength;
                var dir = SafeNormal(toTarget, -Vector3.UnitY);
                if(!ArmRange(upperLength, foreLength, 0.999f, out var armNear, out var armFar)) break;   // (an arm read wrong - mid-redraw: left as the game has it)
                var d = Math.Clamp(distance, armNear, armFar);
                // keep the elbow on the side it bends now, a bit lower (steady, on your own body: where it was)
                Vector3 pole;
                if(ownSteady) pole = SafeNormal(lastPole - dir * Vector3.Dot(lastPole, dir), SafeNormal(Vector3.Cross(dir, Vector3.UnitX), -bodyUp));
                else {
                    pole = elbow - shoulder;
                    pole -= dir * Vector3.Dot(pole, dir);
                    pole -= bodyUp * config.ElbowDrop * MathF.Max(pole.Length(), 0.05f);
                    pole -= dir * Vector3.Dot(pole, dir);
                    pole = SafeNormal(pole, SafeNormal(Vector3.Cross(dir, Vector3.UnitX), -bodyUp));
                }
                // the example pose's elbow, where there is one
                if(elbowWay is { } way) pole = SafeNormal(way - dir * Vector3.Dot(way, dir), pole);
                if(round == 0 && probePoles != null) probePoles[0] = pole;
                // the example poses' elbows (ArmPoses.cs): a hand on someone else (hugging them, round their back, their
                // breasts from behind...) or reaching across yourself to your other side - the elbow out round the body
                // as posed there, by how near an example the reach is; your own same-side grips keep theirs (above)
                var acrossAt = InBodyFrame(wristTarget).X;
                var crossing = hold.Actor == actor && (side == 0 ? acrossAt < -0.02f : acrossAt > 0.02f);
                var byExamples = !grip && !looseGrip && !fingering && def.Kind != ZoneKind.Hand && (hold.Actor != actor || crossing);
                if(round == 0 && byExamples) {
                    var examplePole = Vector3.Transform(ArmExamplePole(OffBody(wristTarget - shoulder), side, hold.Actor == actor, out var sure), handsBodyTurn);
                    if(sure > 0 && examplePole != Vector3.Zero)
                        pole = SafeNormal(Vector3.Lerp(pole, SafeNormal(examplePole - dir * Vector3.Dot(examplePole, dir), pole), sure), pole);
                    if(probePoles != null) probePoles[1] = pole;
                }
                // the penis grip (and fingering): the elbow out to the side, a bit down and back (steady - not wherever the
                // animation had it)
                if(grip || fingering) {
                    var outSide = side == 0 ? Vector3.UnitX : -Vector3.UnitX;
                    var steady = Vector3.Transform(outSide * config.ElbowOut - Vector3.UnitY * config.ElbowDown - Vector3.UnitZ * config.ElbowBack, chestTurn);
                    pole = SafeNormal(steady - dir * Vector3.Dot(steady, dir), pole);
                    if(config.ElbowTurn != 0)
                        pole = Vector3.Transform(pole, Quaternion.CreateFromAxisAngle(dir, config.ElbowTurn * MathF.PI / 180 * (side == 0 ? 1 : -1)));
                }
                // (your own back - the hand round behind your waist, on its own side: the elbow out and back, more the further
                // behind. Neither the example poses nor the way round the body took it there: it stayed out at the side and
                // the wrist bent sharply to get the hand round)
                if(!PlainSwingOn && round == 0 && hold.Actor == actor && !grip && !fingering && natural == null && def.Kind != ZoneKind.Hand) {
                    var inChest = Vector3.Transform(wristTarget - shoulder, Quaternion.Inverse(chestTurn));
                    var behind = SmoothStep(Math.Clamp((-inChest.Z - 0.03f) / 0.12f, 0f, 1f));
                    if(behind > 0f) {
                        var outSideBack = side == 0 ? Vector3.UnitX : -Vector3.UnitX;
                        var rear = Vector3.Transform(outSideBack * 0.75f - Vector3.UnitZ * 1f - Vector3.UnitY * 0.15f, chestTurn);
                        rear = SafeNormal(rear - dir * Vector3.Dot(rear, dir), pole);
                        pole = SafeNormal(Vector3.Lerp(pole, rear, behind * 0.85f), pole);
                    }
                }
                if(tune != null && tune[8] != 0) pole = Vector3.Transform(pole, Quaternion.CreateFromAxisAngle(dir, tune[8] * MathF.PI / 180 * mirrorSide));
                if(round == 0 && probePoles != null && (grip || fingering || tune != null)) probePoles[2] = pole;
                // round your body, not through it (your torso's skin)
                if(round == 0 && torsoOn && config.AvoidBody && (grip || fingering)) {
                    pole = ClearPole(shoulder, shoulder + dir * d, upperLength, foreLength, dir, d, pole, lastPole, wide: gripRound);
                    if(probePoles != null) probePoles[3] = pole;
                }
                // the palm has to face the skin: with the elbow where it is, the forearm may come at the spot so that the
                // wrist would have to bend right back (the top of a breast from an elbow down at the waist: the forearm
                // points up, the palm has to face down) - past what a wrist does, the hand stops short, turned wrong. So
                // the elbow goes where the forearm can lie along the palm instead (out / up), as little moved as will do
                // (an ear / the tail / a lock of hair: as before - their natural arm swings it on from there)
                if(round == 0 && (natural != null || !PlainSwingOn) && !grip && !fingering && def.Kind != ZoneKind.Hand) {
                    pole = Vector3.Transform(PalmFriendlyPole(InBodyFrame(shoulder), OffBody(dir), d, upperLength, foreLength, InBodyFrame(wristTarget), OffBody(palmFace), OffBody(pole)), handsBodyTurn);
                    if(probePoles != null) probePoles[4] = pole;
                }
                // (the kept swing off: as it was before it - out of both bodies, yours and theirs: an arm round someone, not
                // through them, and across yourself, over your chest, not into it)
                if(!PlainSwingOn && round == 0 && torsoOn && config.AvoidBody && byExamples)
                    pole = ClearPole(shoulder, shoulder + dir * d, upperLength, foreLength, dir, d, pole, lastPole, wide: true);
                // the rest (a hand on the skin, breasts, butt): the elbow swung so the wrist can turn the hand onto the spot,
                // and out of both bodies - yours and theirs: an arm round someone, not through them, and across yourself, over
                // your chest, not into it. Kept from frame to frame, never hopping (ElbowSwing.cs)
                var swingKept = PlainSwingOn && round == 0 && natural == null && !grip && !fingering && def.Kind != ZoneKind.Hand;
                if(swingKept) {
                    Vector3 WristFor(Vector3 palmAt, Vector3 fingers, Vector3 face) =>
                        palmAt - Vector3.Transform(palmOnHand, Quaternion.Normalize(TurnFrame(restFingersAt, restNormalAt, fingers, face) * restHandAt));
                    // (judged on the anchor's own spot - gliding over to it, not where the palm's got to: judged there, a hand
                    // gliding back down from near its shoulder was out of reach on the way, and let go)
                    var meantWrist = plainOffset ? WristFor(judgedPalm, meantFingers, meantFace) : wristTarget;
                    var (outBefore, swingBefore, poleIn) = (hold.ReachOut, hold.ElbowWay, pole);
                    pole = ElbowSwingFor(hold, actor, body, pose, side, upper, fore, shoulder, dir, d, distance, armNear, armFar, upperLength, foreLength, fingerWay, palmFace,
                        meantWrist, meantFingers, meantFace, pole, lastPole, chestTurn, torsoOn && config.AvoidBody, rootAt, rootTurn, rootScale, dt);
                    armRec?.Swing(hands, side, swingAsk, poleIn, pole, lastPole, chestTurn, wristTarget, meantWrist, meantFingers, meantFace, armNear, armFar, swingBefore, outBefore);
                    var judgedShort = plainOffset ? MathF.Max(0, armNear - Vector3.Distance(meantWrist, shoulder)) : 0;
                    // (dev, for the game checks: the frame's own judging of the anchor - its short term always, its Past only
                    // while DebugReach is read: one more reach test a frame)
                    (hold.JudgedScore, hold.JudgedShort, hold.JudgedNear) = (hold.ReachScore, judgedShort, armNear);
                    (hold.JudgedWrist, hold.JudgedFingers, hold.JudgedFace) = (ToWorld(meantWrist), Vector3.Transform(meantFingers, rootTurn), Vector3.Transform(meantFace, rootTurn));
                    hold.JudgedUndo = Vector3.Distance(judgedPalm, judgePalm is { } seatedFrom ? Seated(seatedFrom, judgeFace, judgeFingers).Palm : palmPosed) * rootScale.Y;
                    if(reachReadout && plainOffset && !handsCheapNow)
                        using(Time("hands: reach readout")) hold.JudgedPast = ArmReaching.Past(swingAsk, AimReach(meantWrist, meantFingers, meantFace, armNear, armFar, poleIn).Way);
                    // just landed on the surface, a little too near its own shoulder for the arm (the palm's spot was exact - the
                    // points' landing drifted off it): moved to the nearest spot round it the arm reaches - once a landing, kept
                    // till it lands again (SkinSurfaceGame.cs SurfaceReachGate / SurfaceReachPick). One judge: whether it's too
                    // near is this frame's own judging of the anchor (just above - what lets go of it too), on the first frame
                    // whose aim has settled; the spots round it are aimed in the landing section the frame after (as the anchor
                    // is) and judged here as it is - the same later changes to the palm (PalmLater), this frame's arm, the elbow's
                    // way the anchor was judged with
                    var reachCheck = hold.ReachMoveDue && config.SurfaceSkin && hold.SurfMesh != null;
                    var movedNow = false;
                    if(reachCheck) {
                        var frameNow = hold.ReachDueFrames++;
                        hold.ReachDueFor += Math.Clamp(dt, 0, 0.1f);
                        // (letting go: not judged, and the check closed at once - not moved while it fades, nor kept from letting
                        // go. Not so one let go of for now - out of reach: landing anew too near its shoulder it never comes back
                        // by itself, the very case the move is for - it's judged as before, once the wait is over)
                        var letting = hold.Releasing;
                        var judging = !letting && onSkin && plainOffset && !handsCheapNow && !hold.Slap && !hold.Pat && !hold.Test && !(kissWeight.TryGetValue(actor, out var kissNow) && kissNow > 0.01f);
                        if(hold.ReachSearchDue) {
                            hold.ReachSearchDue = false;
                            ArmReached ReachAt(Vector3 palm, Vector3 face, Vector3 fingers) {
                                (palm, face, fingers) = Seated(palm, face, fingers);
                                var fingersFlat = SafeNormal(fingers - face * Vector3.Dot(fingers, face), fingers);
                                return AimReach(WristFor(PalmLater(palm, face), fingersFlat, face), fingersFlat, face, armNear, armFar, poleIn);
                            }
                            if(judging && SurfaceReachPick(hold, def.Kind, rootScale.Y, frameNow, ReachAt, out var movedReach)) {
                                movedNow = true;
                                hold.ReachScore = movedReach.Score;
                            } else if(!judging) SurfaceReachDone(hold, FormattableString.Invariant($"not looked round (couldn't be judged), frame {frameNow}"));
                        } else if(judging && (aimSettled || hold.ReachDueFor >= ReachWaitMost))
                            hold.ReachSearchDue = SurfaceReachGate(hold, hold.ReachScore, judgedShort, rootScale.Y, frameNow, aimSettled);
                        else if(letting)
                            SurfaceReachDone(hold, FormattableString.Invariant($"not checked (letting go), frame {frameNow}"));
                        else if(hold.ReachDueFor >= ReachWaitMost)
                            SurfaceReachDone(hold, FormattableString.Invariant($"not checked (couldn't be judged in {ReachWaitMost:0.00} s), frame {frameNow}"));
                    }
                    // (from a landing until its check is done, and on the frame it moves: not out of the arm's reach - not let go of
                    // for that meanwhile, its elbow's way not held but followed as for a spot in reach)
                    // (only a spot the move could help: too near its shoulder, by about as much as it moves for. One out of
                    // reach for the shoulder's range or a body is let go of at once, as before - never gone for first)
                    if((reachCheck && hold.ReachMoveDue && judgedShort > 0 && judgedShort <= ReachMoveShort + 0.02f || movedNow) && hold.ReachOut) {
                        (hold.ReachOut, hold.ElbowWay) = (false, swingBefore);
                        var step = ArmReaching.Follow(swingAsk, ref hold.ElbowWay, poleIn, lastPole, chestTurn, hold.Weight, hold.Releasing || hold.Away, handsCheapNow, false, dt);
                        (hold.ElbowSwing, hold.ShoulderGuess, hold.ElbowSwingCost, hold.ElbowSwingParts) = (step.Off, step.Shoulder, step.Cost, step.Parts);
                        pole = step.Pole;
                    }
                    // a hand resting on the skin, asked to slide to another spot: only if the arm reaches it there - or no
                    // worse than where it is (the anchor's own, judged above). Dragged on past what the arm reaches, it stops
                    // at the last spot it could (before: it went on, and let go out there)
                    // (a pair's arm some way off, a hand read wrong: not judged - gone to)
                    // (on the surface: its palm with the same later changes as the anchor's; on the points as before it)
                    if(slideJudge) {
                        // (on the points not seated: as they are)
                        var (slidePalm, slideFaceAt, slideFingersAt) = Seated(slideTarget, slideFace, slideFingers);
                        if(hold.SurfMesh != null) slidePalm = PalmLater(slidePalm, slideFaceAt);
                        var there = plainOffset && !handsCheapNow ? AimReach(WristFor(slidePalm, slideFingersAt, slideFaceAt), slideFingersAt, slideFaceAt, armNear, armFar, pole).Score : 0;
                        var taken = there < ArmReaching.SlideUnder || there <= hold.ReachScore;
                        (hold.SlideThere, hold.SlideTaken) = (there, taken);
                        if(taken) { hold.ClickedVertex = slideVertex; hold.ClickedCloud = slideCloud; hold.ClickedHit = slideHit; hold.AnchorWheel = float.NaN; }
                    }
                    slideJudge = false;
                    if(probePoles != null) probePoles[5] = pole;
                } else if(round == 0) {
                    // (not swung here this frame - a grip, fingering: started afresh when it is again, from where its elbow is then)
                    hold.ElbowWay = default;
                    hold.ReachOut = false;
                }
                // eased between frames, so the elbow never flips over (the swing above is already: eased again, the elbow lagged
                // where it was put, and the shoulder's range came out off from its estimate)
                if(round == 0) {
                    if(lastPole != Vector3.Zero && !swingKept) pole = SafeNormal(Vector3.Lerp(lastPole, pole, 1 - MathF.Exp(-Math.Clamp(dt, 0, 0.1f) * config.ElbowEase)), pole);
                    if(probePoles != null) probePoles[6] = pole;
                    hold.Pole = pole;
                    hold.ChestPole = Vector3.Transform(pole, Quaternion.Inverse(chestTurn));
                } else pole = hold.Pole;
                pole = SafeNormal(pole - dir * Vector3.Dot(pole, dir), pole);
                // natural arms: the elbow swung round from there, so the wrist can take the hand's turn (searched once a frame)
                if(natural != null) {
                    // (an ear / the tail / a lock of hair: which way round it the fingers go - whichever leaves the arm less
                    // outside its ranges, each with the elbow wherever suits it. On a hold's first frame; after, only while
                    // the arm's well outside them (twice a second at most), and only to a way clearly better - not to and fro)
                    if(round == 0 && looseFlipGoal is { } flipGoal && (!handsCheapNow || !hold.HasArmSwing) &&
                       (!hold.HasArmSwing || (hold.ArmBad > 10 && (DateTime.UtcNow - hold.LooseWeighedAt).TotalSeconds > 0.5))) {
                        hold.LooseWeighedAt = DateTime.UtcNow;
                        // (turned the other way round it, the hand puts its wrist somewhere else: the arm reaches for that)
                        var flipToWrist = palmTarget - Vector3.Transform(palmOnHand, flipGoal) - shoulder;
                        var flipDir = SafeNormal(flipToWrist, -Vector3.UnitY);
                        var flipD = Math.Clamp(flipToWrist.Length(), armNear, armFar);
                        var keepBad = ArmBadFor(pose, side, natural, dir, d, upperLength, foreLength, pole, handGoal);
                        var flipBad = ArmBadFor(pose, side, natural, flipDir, flipD, upperLength, foreLength, pole, flipGoal);
                        // (only the hold's very first weighing takes the better by a hair: after a gap in the posing - its elbow
                        // and turn forgotten, nothing blending a turn-over - a near tie turned the palm right round in a frame)
                        var first = !hold.LooseWeighed;
                        hold.LooseWeighed = true;
                        if(flipBad + (first ? 0.5f : 10) < keepBad) {
                            hold.LooseFingers = -hold.LooseFingers;
                            fingerWay = -fingerWay;
                            hold.SmoothFingers = -hold.SmoothFingers;   // (eased on from the other way: not through nothing)
                            handGoal = flipGoal;
                            dir = flipDir;
                            d = flipD;
                            (keepBad, flipBad) = (flipBad, keepBad);
                            // (the hand's twist taken afresh; the elbow crosses over at its own pace (NaturalArm.Follow) and the
                            // hand's turn-over is blended - NaturalRoll / NaturalAngles kept)
                            hold.HasNaturalTwist = false;
                            hold.ArmGoal = null;
                            hold.ArmWay = 0;
                        }
                        hold.LooseKeepBad = keepBad;
                        hold.LooseFlipBad = flipBad;
                    }
                    // (a pair's arm some way off: no search - but a hold's first one always, its elbow not left at no swing)
                    if(round == 0 && (!handsCheapNow || !hold.HasArmSwing)) PickArmSwing(pose, side, natural, dir, d, upperLength, foreLength, pole, handGoal, hold, dt, local);
                    pole = NaturalArm.Swung(pole, dir, hold.ArmSwing);
                    if(round == 0 && probePoles != null) probePoles[7] = pole;
                }
                // (swung round by its owner: last, on top of wherever it goes by itself - nothing above works against it)
                pole = ElbowTwisted(pole, dir, hold.ElbowTwist, side);
                var cos = Math.Clamp((upperLength * upperLength + d * d - foreLength * foreLength) / (2 * upperLength * d), -1, 1);
                newElbow = shoulder + dir * upperLength * cos + pole * upperLength * MathF.Sqrt(1 - cos * cos);
                reached = shoulder + dir * d;
                armRec?.Round(hands, side, round, shoulder, elbow, wrist, palmNow, wristTarget, distance, d, dir, pole, newElbow, reached, upperLength, foreLength);
                if(natural != null) {
                    if(!PoseNaturalArm(body, pose, side, natural, dir, d, upperLength, foreLength, pole, handGoal, hold, round == 2, dt, touched)) break;
                    continue;
                }
                RotateSubtree(body, pose, upper, shoulder, FromTo(elbow - shoulder, newElbow - shoulder), touched);
                // the upper arm rolled round its length so the elbow's inside faces where the forearm goes (a real
                // elbow only bends one way) - aiming alone would leave the animation's twist, bending it sideways
                AlignElbow(body, pose, upper, fore, shoulder, newElbow, reached, touched);
                Read(pose, fore, out var elbowNow, out _);
                Read(pose, hand, out var wristNow, out _);
                RotateSubtree(body, pose, fore, elbowNow, FromTo(wristNow - elbowNow, reached - elbowNow), touched);
                // the hand and fingers: the skeleton's rest pose (none of the animation's), then turned to face the part
                ResetToReference(body, pose, hand, touched);
                if(!PalmNormal(body, pose, side, out var normal, out var fingers, out _)) break;
                // one turn taking the hand's palm and fingers both where they go at once (two separate turns - the
                // palm first - flipped about when the palm had to turn right round: a hand that twitched)
                var turnHand = TurnFrame(fingers, normal, fingerWay, palmFace);
                Read(pose, hand, out wristNow, out _);
                // (the rounds before: the hand turned as far as the last round's arm will turn it - the wrist's limits too - so
                // where its palm lands is measured right; turned all the way, then held back at the last, the palm ended off the
                // spot and the elbow chased it)
                if(round < 2) { RotateSubtree(body, pose, hand, wristNow, LimitedHandTurn(elbowNow, wristNow, turnHand, hold), touched); continue; }
                // the last round: like a real arm - the hand's roll comes mostly from the forearm turning (shared out
                // along it: the forearm, its wrist helper, the hand), the wrist itself only bends so far; past what an
                // arm can do the hand stops short instead of snapping round
                WristLimited(body, pose, side, fore, hand, elbowNow, wristNow, turnHand, touched, hold);
            }
            Phase(ref phase, "set: 6 fingers, after");
            if(!preview) hold.Joints = ArmJointsOf(pose, upper, fore, hand, chestTurn);

// ---- Hands.cs 4161-4170 (at tag old-arm-last, less the branches to Pr96)
                    // (a plain hold - its elbow swung, ElbowSwing.cs: by whether the arm can get to the spot at all, worked out
                    // there before posing, from the spot and the body alone - the shoulder, the wrist, the arm through a body,
                    // nearer than it folds. By the shoulder as posed, a hand on your own back let go and took hold again
                    // every two or three seconds: held, its elbow was somewhere else than let go. Not a slap or a tap)
                    var swung = hold.SwingFrame == renderFrame && !hold.Slap && !hold.Pat;
                    var noShoulderCheck = def.Kind == ZoneKind.Hand || kissing || swung;
                    var shoulderOver = noShoulderCheck ? 0f : JointOver(body, pose, "j_ude_a_" + s, JointLimitRoom);
                    var shoulderBack = noShoulderCheck ? 0f : JointOver(body, pose, "j_ude_a_" + s, JointLimitRoom - 10f);
                    var reachOff = swung && !kissing && hold.ReachOut;
                    hold.ReachBackFor = swung && hold.Away && hold.ReachScore < ArmReaching.BackUnder ? hold.ReachBackFor + Math.Clamp(dt, 0, 0.1f) : 0;

// ---- Hands.cs 4230-4230 (at tag old-arm-last, less the branches to Pr96)
                        var off = !theirs && (tooFar || turnedAway > config.FaceAwayAngle || shoulderOff || reachOff || riding);

// ---- Hands.cs 4234-4241 (at tag old-arm-last, less the branches to Pr96)
                        // (a spot the arm can't get to, and the hand hardly on its way yet - or well out of reach: at once, the
                        // arm never goes for it)
                        if(hold.FarFor > 0.3f || (off && reachOff && (hold.Weight < 0.5f || hold.ReachScore > ArmReaching.FarOut))) {
                            hold.Away = true;
                            hold.ReachBackFor = 0;
                            hold.AwayWhy = FormattableString.Invariant($"{(tooFar ? $"too far ({distance:0.00} of {reach * (1 + letGo):0.00}) " : "")}{(turnedAway > config.FaceAwayAngle ? $"turned away {turnedAway:0}° " : "")}{(shoulderOff ? $"shoulder {shoulderOver:0}° past " : "")}{(reachOff ? $"out of the arm's reach ({hold.ReachScore:0.00}: {hold.ReachWhy}) " : "")}{(riding ? "riding " : "")}").TrimEnd();
                            if(!hold.Finger) LetPartGoForNow(hold);   // (fingering: no part pulled to let go of)
                            if(local) Log.Warning(FormattableString.Invariant($"[hands] let go for now (side {side}): distance {distance:0.000} reach {reach:0.000} (past by {letGo:0.00}), turned away {turnedAway:0}° (most {config.FaceAwayAngle:0}), shoulder past its range by {shoulderOver:0}°, arm's reach {(swung ? hold.ReachScore : 0):0.00}{(reachOff ? $" ({hold.ReachWhy})" : "")}, riding {SelfRiding()}, self {hold.Actor == actor}, target {palmTarget}"));

// ---- Hands.cs 4243-4245 (at tag old-arm-last, less the branches to Pr96)
                    } else if(theirs || (distance < reach * (1 + config.LetGoPast / 100f - 0.13f) || kissing) && turnedAway < config.FaceAwayAngle - 10 && (shoulderBack <= 0f || noShoulder) &&
                        (!swung || kissing || hold.ReachBackFor > 0.2f) && !(local && hold.Actor != actor && SelfRiding())) {
                        // (a plain hold: only once the spot's been well back in the arm's reach a moment - not at its edge)

// ---- Hands.cs 4247-4248 (at tag old-arm-last, less the branches to Pr96)
                        // (and the arm all the way back at the animation's: its elbow's way picked afresh)
                        if(swung && hold.Weight < 0.05f) hold.ElbowWay = default;

// ---- Hands.cs 4257-4260 (at tag old-arm-last, less the branches to Pr96)
                    var armNote = natural != null
                        ? FormattableString.Invariant($"twist wanted {hold.NaturalTwist:0}°, forearm roll {hold.NaturalRoll ?? 0:0}°, wrist {hold.NaturalAngles?.X ?? 0:0}/{hold.NaturalAngles?.Y ?? 0:0}/{hold.NaturalAngles?.Z ?? 0:0}°, arm {hold.ArmBad:0}° past its ranges, elbow swung {hold.ArmSwing:0}°")
                        : FormattableString.Invariant($"forearm roll {hold.Roll * 180 / MathF.PI:0}° (most {MaxForearmRoll * 180 / MathF.PI:0}), wrist bend wanted {hold.WristBend * 180 / MathF.PI:0}° (most {MaxWristBend * 180 / MathF.PI:0})");
                    Log.Warning(FormattableString.Invariant($"[hands] loose: {(local ? "your" : "a pair's")} {(side == 0 ? "left" : "right")} hand on {(hold.Actor == actor ? "own" : "their")} {def.Name}{(hold.HairLock != null ? $" ({hold.HairLock})" : "")} at {hold.GripT:0.00}, fingers {(hold.LooseFingers >= 0 ? "+" : "-")} (arm past its ranges {hold.LooseKeepBad:0}° that way, {hold.LooseFlipBad:0}° the other), palm as wanted {palmAs:0.00}, {armNote}, distance {distance:0.00} of {reach:0.00}{(hold.Away ? $", away: {hold.AwayWhy}" : "")}"));

// ---- Hands.cs 4302-4305 (at tag old-arm-last, less the branches to Pr96)
            if(probePoles != null)
                ArmProbe(actor, side, hold, body, pose, rootAt, rootTurn, rootScale, palmTarget, palmFace, distance, reach, natural != null,
                    $"{(hold.Actor == actor ? "own" : NameOf(hold.Actor))} {def.Name}{(grip ? " grip" : looseGrip ? " loose" : fingering ? " fingering" : met ? " holding" : partGrip != null ? " part" : touch ? " touch" : "")}" +
                    $"{(onSkin ? " on skin" : "")}{(natural != null ? " natural" : "")}{(ownSteady ? " steady" : "")}{(config.AvoidBody ? " avoid" : "")}", probePoles);

// ---- Hands.cs 4337-4337 (at tag old-arm-last, less the branches to Pr96)
            armRec?.Written(hands, side, w, cancelling, natural != null, grip, fingering, touch);
