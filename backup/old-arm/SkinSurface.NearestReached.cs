// Cut from the plugin when APE's arm became the only one. Not built: see README.md.

// ---- SkinSurface.cs 786-813 (at tag old-arm-last, less the branches to Pr96)
    /// <summary>
    /// A landing the arm can't reach (too near its shoulder): of the spots round it - <paramref name="along"/> how far each
    /// is from it along the surface (the landing itself first, at 0), <paramref name="fromShoulder"/> how far from the
    /// shoulder - the nearest one <paramref name="reaches"/> says yes to. The landing's own first; then ring by ring,
    /// <paramref name="ring"/> wide, out to <paramref name="most"/>, in each the spot furthest from the shoulder (the one
    /// likeliest to reach, a tie the first) - one test a ring, so at most 1 + most / ring (<paramref name="tests"/>: how many
    /// were). -1: none does. The same spots give the same answer.
    /// </summary>
    public static int NearestReached(ReadOnlySpan<float> along, ReadOnlySpan<float> fromShoulder, float ring, float most, Func<int, bool> reaches, out int tests) {
        tests = 0;
        if(along.Length == 0 || along.Length != fromShoulder.Length || !(ring > 0)) return -1;
        tests++;
        if(reaches(0)) return 0;
        var rings = (int)MathF.Ceiling(most / ring);
        for(var k = 1; k <= rings; k++) {
            float low = (k - 1) * ring, high = MathF.Min(k * ring, most);
            var best = -1;
            for(var i = 1; i < along.Length; i++) {
                if(!(along[i] > low && along[i] <= high)) continue;
                if(best < 0 || fromShoulder[i] > fromShoulder[best]) best = i;
            }
            if(best < 0) continue;
            tests++;
            if(reaches(best)) return best;
        }
        return -1;
    }

