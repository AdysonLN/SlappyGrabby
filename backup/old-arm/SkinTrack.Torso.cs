// Cut from the plugin when APE's arm became the only one. Not built: see README.md.

// ---- SkinPoints.cs 130-130 (at tag old-arm-last, less the branches to Pr96)
        public int[]? TorsoBones, TorsoBonesHalf;   // (the bones its torso's points hang off - all / every other one's - each once)

// ---- SkinTrack.cs 756-1080 (at tag old-arm-last, less the branches to Pr96)

    // ---------------------------------------------------------------- your torso, for your arm to stay out of

    private readonly List<Vector3> torsoAt = new(), torsoNormal = new();
    // (made once a frame: both hands ask, and the skin's bones are taken once a frame anyway (SkinBoneNow) - the second
    // making came out the same, point for point. What's in the list now: whose torso, made when, and whose were added)
    private int torsoMade = -1, torsoMadeFrame = -1, torsoOwnCount, torsoSerial;
    private nint torsoMadeOf;
    private SkinCloud? torsoMadeFrom;
    private readonly List<nint> torsoAdded = new();
    private int torsoOthersFrame = -1;
    private readonly Dictionary<nint, (SkinCloud Cloud, Vector3 At, Quaternion Turn, Vector3 Scale, Vector3[] Points, Vector3[] Normals)> torsoOthers = new();

    /// <summary>Your torso's skin as drawn now (model space; facings out of the body). False if not known.</summary>
    private unsafe bool BuildTorso(nint self) {
        using var timing = Time("hands: torso");
        torsoAdded.Clear();
        if(torsoMadeOf == self && torsoMadeFrame == renderFrame && skins.TryGetValue(self, out var made) && ReferenceEquals(made, torsoMadeFrom)) {
            torsoAt.RemoveRange(torsoOwnCount, torsoAt.Count - torsoOwnCount);
            torsoNormal.RemoveRange(torsoOwnCount, torsoNormal.Count - torsoOwnCount);
            return true;
        }
        torsoMadeOf = 0;
        torsoMadeFrom = null;
        torsoSerial++;
        torsoAt.Clear();
        torsoNormal.Clear();
        if(!skins.TryGetValue(self, out var cloud) || !cloud.Done) return false;
        var pose = Pose(self, out _);
        if(pose == null) return false;
        var body = BodyFor(self);
        var middle = Vector3.Zero;
        foreach(var v in cloud.Vertices) {
            if(v.Kind is not (ZoneKind.Body or ZoneKind.Breasts)) continue;   // (the breasts too: an arm across the chest goes over them)
            if(!SkinPointNow(body, pose, cloud, v, out var at, out var normal) || normal == Vector3.Zero) continue;
            torsoAt.Add(at);
            torsoNormal.Add(normal);
            middle += at;
        }
        if(torsoAt.Count < 30) return false;
        middle /= torsoAt.Count;
        var outward = 0;
        for(var i = 0; i < torsoAt.Count; i++) outward += Vector3.Dot(torsoNormal[i], torsoAt[i] - middle) >= 0 ? 1 : -1;
        if(outward < 0) for(var i = 0; i < torsoNormal.Count; i++) torsoNormal[i] = -torsoNormal[i];
        torsoMadeOf = self;
        torsoMadeFrame = renderFrame;
        torsoMadeFrom = cloud;
        torsoOwnCount = torsoAt.Count;
        torsoMade = torsoSerial;
        return true;
    }

    /// <summary>What BuildTorso reads, without making the points (with the elbow's way round the body off nothing reads
    /// them): your torso's skin bones, each taken as it is now. A bone's first read in a frame is what the rest of the
    /// frame sees (the other hand, a pair's, a leash), so they're read here, just as making it did. True where it would
    /// have been made.</summary>
    private unsafe bool ReadTorsoBones(nint self) {
        using var timing = Time("hands: torso");
        if(!skins.TryGetValue(self, out var cloud) || !cloud.Done) return false;
        var pose = Pose(self, out _);
        if(pose == null) return false;
        var body = BodyFor(self);
        // (whether it would have been made: its first 30 points. Then every bone its points hang off, each once - which
        // order they're read in changes nothing, only which are)
        var made = 0;
        foreach(var v in cloud.Vertices) {
            if(v.Kind is not (ZoneKind.Body or ZoneKind.Breasts)) continue;
            if(SkinPointNow(body, pose, cloud, v, out _, out var normal) && normal != Vector3.Zero && ++made >= 30) break;
        }
        foreach(var bone in cloud.TorsoBones ??= TorsoBonesOf(cloud, half: false)) SkinBoneNow(body, pose, cloud, bone, out _);
        return made >= 30;
    }

    /// <summary>As AddTorsoOf, only the skin bones it reads (see ReadTorsoBones).</summary>
    private unsafe void ReadTorsoBonesOf(nint other) {
        using var timing = Time("hands: torso");
        if(!skins.TryGetValue(other, out var cloud) || !cloud.Done || !Root(other, out _, out _, out _)) return;
        var pose = Pose(other, out _);
        if(pose == null) return;
        var body = BodyFor(other);
        foreach(var bone in cloud.TorsoBonesHalf ??= TorsoBonesOf(cloud, half: true)) SkinBoneNow(body, pose, cloud, bone, out _);
    }

    // the bones a torso's points hang off (every point's, or every other one's as AddTorsoOf takes them), each once
    private static int[] TorsoBonesOf(SkinCloud cloud, bool half) {
        var seen = new HashSet<int>();
        var bones = new List<int>();
        var n = 0;
        foreach(var v in cloud.Vertices) {
            if(v.Kind is not (ZoneKind.Body or ZoneKind.Breasts) || half && (n++ & 1) == 1) continue;
            foreach(var bone in v.Bones) if(seen.Add(bone)) bones.Add(bone);
        }
        return bones.ToArray();
    }

    /// <summary>Someone else's torso (and breasts) added - in your model space - for your arm to go round, not
    /// through (a hug, a hand on their back or their breasts from behind). Every other point: enough to tell skin from
    /// inside, at half the cost.</summary>
    private unsafe void AddTorsoOf(nint other, Vector3 myAt, Quaternion myTurn, Vector3 myScale) {
        using var timing = Time("hands: torso");
        // (added already this frame, from the same spot: the same points again. Only this frame's are kept)
        if(torsoOthersFrame != renderFrame) { torsoOthers.Clear(); torsoOthersFrame = renderFrame; }
        if(torsoOthers.TryGetValue(other, out var kept) && kept.At == myAt && kept.Turn == myTurn && kept.Scale == myScale &&
           skins.TryGetValue(other, out var keptFrom) && ReferenceEquals(keptFrom, kept.Cloud)) {
            if(kept.Points.Length == 0) return;
            torsoAt.AddRange(kept.Points);
            torsoNormal.AddRange(kept.Normals);
            torsoAdded.Add(other);
            return;
        }
        if(!skins.TryGetValue(other, out var cloud) || !cloud.Done || !Root(other, out var theirAt, out var theirTurn, out var theirScale)) return;
        var pose = Pose(other, out _);
        if(pose == null) return;
        var body = BodyFor(other);
        var toMine = Quaternion.Inverse(myTurn);
        var turn = Quaternion.Normalize(toMine * theirTurn);
        var from = torsoAt.Count;
        var middle = Vector3.Zero;
        var n = 0;
        foreach(var v in cloud.Vertices) {
            if(v.Kind is not (ZoneKind.Body or ZoneKind.Breasts) || (n++ & 1) == 1) continue;
            if(!SkinPointNow(body, pose, cloud, v, out var at, out var normal) || normal == Vector3.Zero) continue;
            var world = theirAt + Vector3.Transform(at * theirScale, theirTurn);
            var mine = Vector3.Transform(world - myAt, toMine) / myScale;
            torsoAt.Add(mine);
            torsoNormal.Add(SafeNormal(Vector3.Transform(normal, turn), Vector3.UnitZ));
            middle += mine;
        }
        var added = torsoAt.Count - from;
        if(added < 30) {
            torsoAt.RemoveRange(from, added);
            torsoNormal.RemoveRange(from, added);
            torsoOthers[other] = (cloud, myAt, myTurn, myScale, Array.Empty<Vector3>(), Array.Empty<Vector3>());
            return;
        }
        middle /= added;
        var outward = 0;
        for(var i = from; i < torsoAt.Count; i++) outward += Vector3.Dot(torsoNormal[i], torsoAt[i] - middle) >= 0 ? 1 : -1;
        if(outward < 0) for(var i = from; i < torsoNormal.Count; i++) torsoNormal[i] = -torsoNormal[i];
        var keptAt = new Vector3[added];
        var keptNormal = new Vector3[added];
        torsoAt.CopyTo(from, keptAt, 0, added);
        torsoNormal.CopyTo(from, keptNormal, 0, added);
        torsoOthers[other] = (cloud, myAt, myTurn, myScale, keptAt, keptNormal);
        torsoAdded.Add(other);
    }

    /// <summary>How far a point is outside your torso's skin (negative: inside).</summary>
    private float TorsoGap(Vector3 p) {
        if(!TorsoGridFits()) BuildTorsoGrid();
        var best = torsoGridOk && float.IsFinite(p.X + p.Y + p.Z) ? NearestTorso(p) : NearestTorsoEach(p);
        return best < 0 ? float.MaxValue : Vector3.Dot(p - torsoAt[best], torsoNormal[best]);
    }

    // (each point checked: the nearest - the first of them, if some are as near)
    private int NearestTorsoEach(Vector3 p) {
        var best = -1;
        var bestD = float.MaxValue;
        for(var i = 0; i < torsoAt.Count; i++) {
            var d = Vector3.DistanceSquared(p, torsoAt[i]);
            if(d < bestD) { bestD = d; best = i; }
        }
        return best;
    }

    // ---- the torso's points sorted into cubes: the nearest looked for from the point's own cube outward, ring by ring,
    // till no cube further out can hold a nearer one - the same point as checking them all (ties too: the first), with
    // a few dozen looked at instead of thousands (asked 100+ times a hand a frame: checking them all was most of the
    // hands' time)
    private const float TorsoCube = 0.04f;
    private const int TorsoCubesMost = 1 << 18;
    private bool torsoGridOk;
    private int torsoGridSerial = -1, torsoGridCount = -1;
    private readonly List<nint> torsoGridAdded = new();
    private Vector3 torsoGridMin, torsoGridMax;
    private float torsoGridCube;
    private int torsoNx, torsoNy, torsoNz;
    private int[] torsoCubeStart = Array.Empty<int>(), torsoCubeFill = Array.Empty<int>(), torsoCubePoints = Array.Empty<int>(), torsoPointCube = Array.Empty<int>();

    // (made for what's in the list now: the same torso, the same ones added)
    private bool TorsoGridFits() {
        if(torsoGridSerial != (torsoMadeOf != 0 ? torsoMade : -2) || torsoGridCount != torsoAt.Count || torsoGridAdded.Count != torsoAdded.Count) return false;
        for(var i = 0; i < torsoAdded.Count; i++) if(torsoGridAdded[i] != torsoAdded[i]) return false;
        return true;
    }

    private void BuildTorsoGrid() {
        torsoGridSerial = torsoMadeOf != 0 ? torsoMade : -2;
        torsoGridCount = torsoAt.Count;
        torsoGridAdded.Clear();
        torsoGridAdded.AddRange(torsoAdded);
        torsoGridOk = false;
        // (not one made this frame - the list as it was left: checked the plain way)
        if(torsoMadeOf == 0) return;
        var n = torsoAt.Count;
        if(n == 0) return;
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        for(var i = 0; i < n; i++) {
            var p = torsoAt[i];
            if(!float.IsFinite(p.X + p.Y + p.Z)) return;   // (one that's not a point: the plain way)
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        var spread = max - min;
        if(!float.IsFinite(spread.X + spread.Y + spread.Z)) return;
        var cube = TorsoCube;
        int nx, ny, nz;
        while(true) {
            float fx = spread.X / cube, fy = spread.Y / cube, fz = spread.Z / cube;
            if(fx < TorsoCubesMost && fy < TorsoCubesMost && fz < TorsoCubesMost) {
                nx = (int)fx + 1;
                ny = (int)fy + 1;
                nz = (int)fz + 1;
                if((long)nx * ny * nz <= TorsoCubesMost) break;
            }
            cube *= 2;   // (someone's torso far off: bigger cubes, not millions of them)
        }
        var cubes = nx * ny * nz;
        if(torsoCubeStart.Length < cubes + 1) { torsoCubeStart = new int[cubes + 1]; torsoCubeFill = new int[cubes]; }
        else Array.Clear(torsoCubeStart, 0, cubes + 1);
        if(torsoPointCube.Length < n) { torsoPointCube = new int[n]; torsoCubePoints = new int[n]; }
        for(var i = 0; i < n; i++) {
            var p = torsoAt[i];
            var c = ((int)((p.X - min.X) / cube) * ny + (int)((p.Y - min.Y) / cube)) * nz + (int)((p.Z - min.Z) / cube);
            torsoPointCube[i] = c;
            torsoCubeStart[c + 1]++;
        }
        for(var c = 0; c < cubes; c++) { torsoCubeStart[c + 1] += torsoCubeStart[c]; torsoCubeFill[c] = torsoCubeStart[c]; }
        for(var i = 0; i < n; i++) torsoCubePoints[torsoCubeFill[torsoPointCube[i]]++] = i;   // (in order: a cube's first point first)
        torsoGridMin = min;
        torsoGridMax = max;
        torsoGridCube = cube;
        (torsoNx, torsoNy, torsoNz) = (nx, ny, nz);
        torsoGridOk = true;
    }

    private int NearestTorso(Vector3 p) {
        var cube = torsoGridCube;
        // (off the grid: from the cube nearest it - nothing outside is nearer than its own side's cubes)
        int cx = (int)Math.Clamp(MathF.Floor((p.X - torsoGridMin.X) / cube), 0, torsoNx - 1);
        int cy = (int)Math.Clamp(MathF.Floor((p.Y - torsoGridMin.Y) / cube), 0, torsoNy - 1);
        int cz = (int)Math.Clamp(MathF.Floor((p.Z - torsoGridMin.Z) / cube), 0, torsoNz - 1);
        // (how far it is past the points' outermost on each side, if it is: every point is at least that much further -
        // a hair less, for rounding)
        var past = Vector3.Max(Vector3.Max(torsoGridMin - p, p - torsoGridMax), Vector3.Zero);
        var outside = past.LengthSquared() * 0.9999f;
        var best = -1;
        var bestD = float.MaxValue;
        var rings = Math.Max(torsoNx, Math.Max(torsoNy, torsoNz));
        for(var r = 0; r < rings; r++) {
            // (every cube from this ring out is at least r - 1 cubes away, on top of how far off the grid it is - a
            // quarter cube spare for rounding)
            if(r >= 2) {
                var far = (r - 1.25f) * cube;
                if(bestD < outside + far * far) break;
            }
            int x0 = Math.Max(cx - r, 0), x1 = Math.Min(cx + r, torsoNx - 1);
            int y0 = Math.Max(cy - r, 0), y1 = Math.Min(cy + r, torsoNy - 1);
            int z0 = Math.Max(cz - r, 0), z1 = Math.Min(cz + r, torsoNz - 1);
            for(var x = x0; x <= x1; x++)
            for(var y = y0; y <= y1; y++) {
                var row = (x * torsoNy + y) * torsoNz;
                if(Math.Abs(x - cx) == r || Math.Abs(y - cy) == r)
                    for(var z = z0; z <= z1; z++) NearestIn(row + z, p, ref best, ref bestD);
                else {
                    // (inside the ring's sides: only its two ends)
                    if(cz - r >= 0) NearestIn(row + cz - r, p, ref best, ref bestD);
                    if(r > 0 && cz + r < torsoNz) NearestIn(row + cz + r, p, ref best, ref bestD);
                }
            }
        }
        return best;
    }

    private void NearestIn(int c, Vector3 p, ref int best, ref float bestD) {
        for(var k = torsoCubeStart[c]; k < torsoCubeStart[c + 1]; k++) {
            var i = torsoCubePoints[k];
            var d = Vector3.DistanceSquared(p, torsoAt[i]);
            if(d < bestD || (d == bestD && best >= 0 && i < best)) { bestD = d; best = i; }
        }
    }

    /// <summary>The elbow direction (round the shoulder-to-wrist line) nearest the wanted one whose upper arm and
    /// forearm stay out of your torso.</summary>
    /// <summary><paramref name="wide"/>: any hold but the penis grip - turned up to 90 degrees from the wanted elbow
    /// (round someone you hug), a firmer price on turning, and the forearm's last bit at the wrist not counted (it lies on
    /// what the hand holds).</summary>
    private Vector3 ClearPole(Vector3 shoulder, Vector3 reached, float upperLength, float foreLength, Vector3 dir, float d, Vector3 wanted, Vector3 last, bool wide = false) {
        using var timing = Time("hands: elbow clear");
        if(torsoAt.Count == 0) return wanted;
        var cos = Math.Clamp((upperLength * upperLength + d * d - foreLength * foreLength) / (2 * upperLength * d), -1, 1);
        var sin = MathF.Sqrt(1 - cos * cos);
        float Sunk(Vector3 pole) {
            var elbow = shoulder + dir * upperLength * cos + pole * upperLength * sin;
            var sunk = 0f;
            // (the upper arm's first third is always at the shoulder: not counted)
            float upperR = ArmRadius * config.ArmClearance, foreR = ForearmRadius * config.ArmClearance;
            float Into(Vector3 p, float radius) {
                // the shoulder / armpit: the arm always touches the body there - not counted
                if(Vector3.DistanceSquared(p, shoulder) < ShoulderZone * ShoulderZone) return 0;
                // a light touch is fine; only really sinking in counts
                return MathF.Max(0, radius - TorsoGap(p) - TouchAllowed);
            }
            for(var k = 1; k <= 4; k++) sunk += Into(Vector3.Lerp(shoulder, elbow, 0.25f + k * 0.1875f), upperR);
            for(var k = 0; k <= (wide ? 4 : 5); k++) sunk += Into(Vector3.Lerp(elbow, reached, k / 6f), foreR);
            return sunk;
        }
        var best = wanted;
        var bestCost = float.MaxValue;
        foreach(var degrees in wide ? WidePoleTries : PoleTries) {
            var pole = Vector3.Transform(wanted, Quaternion.CreateFromAxisAngle(dir, degrees * MathF.PI / 180));
            // clear first; then the nearest to the wanted
            // (and sticking with last frame's choice when two are about as good - no hopping between them)
            var stay = last == Vector3.Zero ? 0 : (1 - Vector3.Dot(SafeNormal(last - dir * Vector3.Dot(last, dir), pole), pole)) * 0.02f;
            var cost = Sunk(pole) * 100 + MathF.Abs(degrees) * (wide ? 0.004f : 0.0005f) + stay;
            if(cost < bestCost) { bestCost = cost; best = pole; }
        }
        return best;
    }

    private static readonly float[] PoleTries = { 0, 10, -10, 20, -20, 30, -30, 45, -45, 60, -60, 75, -75 };   // never far from the elbow you set
    private static readonly float[] WidePoleTries = { 0, 15, -15, 30, -30, 45, -45, 60, -60, 75, -75, 90, -90 };
    private const float ShoulderZone = 0.12f, TouchAllowed = 0.01f;
    private const float ArmRadius = 0.04f, ForearmRadius = 0.032f;   // model units
