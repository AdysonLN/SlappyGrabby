// Cut from the plugin when APE's arm became the only one. Not built: see README.md.

// ---- Program.cs 567-596 (at tag old-arm-last, less the branches to Pr96)

        // a landing too near the shoulder: moved to the nearest spot round it the arm reaches (as SurfaceReachPick asks:
        // the skin round it 8 cm along the surface, rings of 1 cm). The shoulder 10 cm above the front of the torso, 3 cm out
        dressed.Closest(new Vector3(0, 0.1f, TorsoR), every, dressed.Rest, t => TriModel(dressed, t) == 0, out var chest, out var chestAt, out _);
        var landed = dressed.RestAt(chest, chestAt);
        var shoulder = landed + new Vector3(0, 0.1f, 0.03f);
        var near = new List<int>();
        dressed.Flood(chest, chestAt, 0.08f, null, near);
        var along = new[] { 0f }.Concat(near.Select(v => Vector3.Distance(dressed.Rest[v], landed))).ToArray();
        var spotsAt = new[] { landed }.Concat(near.Select(v => dressed.Rest[v])).ToArray();
        var fromShoulder = spotsAt.Select(p => Vector3.Distance(p, shoulder)).ToArray();
        var asked = Vector3.Distance(landed, shoulder);
        int Move(float tooNear, out int tests) =>
            SurfaceMesh.NearestReached(along, fromShoulder, 0.01f, 0.08f, i => fromShoulder[i] >= asked + tooNear, out tests);
        var moved = Move(0.03f, out var movedTests);
        Check(moved > 0 && along[moved] <= 0.05f && fromShoulder[moved] >= asked + 0.03f && movedTests <= 9,
            $"a landing 3 cm too near the shoulder: moved {(moved > 0 ? along[moved] * 100 : float.NaN):0.0} cm along the surface to where it reaches ({movedTests} reach tests, {near.Count} spots round it)");
        var stays = Move(-0.01f, out var stayTests);
        Check(stays == 0 && stayTests == 1, $"a landing that reaches: not moved ({stayTests} reach test)");
        var refused = Move(0.15f, out var refusedTests);
        Check(refused == -1 && refusedTests <= 9, $"a landing 15 cm too near: none within 8 cm reaches - left as it is ({refusedTests} reach tests)");
        var again = Enumerable.Range(0, 5).Select(_ => Move(0.03f, out _)).Distinct().ToArray();
        Check(again.Length == 1 && again[0] == moved, "a landing too near: the same spot every time for the same spots");
        // (SurfaceReachSpots aims, in a run where none reaches, the spots a judging run will test: those must be all it tests)
        var aimed = new HashSet<int>();
        SurfaceMesh.NearestReached(along, fromShoulder, 0.01f, 0.08f, i => { aimed.Add(i); return false; }, out var aimedTests);
        var tested = new List<int>();
        SurfaceMesh.NearestReached(along, fromShoulder, 0.01f, 0.08f, i => { tested.Add(i); return fromShoulder[i] >= asked + 0.03f; }, out _);
        Check(tested.Count > 1 && tested.All(aimed.Contains) && aimed.Count == aimedTests,
            $"a landing too near: the spots aimed beforehand ({aimed.Count}) are all the judging tests ({tested.Count})");
