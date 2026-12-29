using System;
using System.Globalization;
using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

/// <summary>A pair at a pool table, as they say: where, and how they stand to the ball.</summary>
internal sealed record PoolSaid(string Key, int Seat, int Hand, bool Down, Vector2 Way, Vector2 Ball, float Pull, Vector2 Tilt) {
    internal const int Numbers = 9;
    /// <summary>All of it but the table, as it's sent.</summary>
    internal string Says() => FormattableString.Invariant($"{Seat},{Hand},{(Down ? 1 : 0)},{MathF.Round(MathF.Atan2(Way.Y, Way.X), 3):0.###},{Ball.X:0.###},{Ball.Y:0.###},{Pull:0.##},{Tilt.X:0.##},{Tilt.Y:0.##}");
    /// <summary>Heard: no further out than it can be. Null: that's nothing.</summary>
    internal static PoolSaid? Of(string key, ReadOnlySpan<float> v) {
        if(key.Length is < 1 or >= 24 || v.Length != Numbers) return null;
        foreach(var one in v) if(!float.IsFinite(one)) return null;
        var (sin, cos) = MathF.SinCos(v[3]); const float x = (float)PoolTable.Length / 2, y = (float)PoolTable.Width / 2;
        return new(key, Math.Clamp((int)v[0], 0, 3), v[1] == 0 ? 0 : 1, v[2] != 0, new(cos, sin), new(Math.Clamp(v[4], -x, x), Math.Clamp(v[5], -y, y)), Math.Clamp(v[6], 0, 1), Vector2.Clamp(new(v[7], v[8]), new(-.5f), new(.5f)));
    }
    /// <summary>(In one line: the table|the numbers)</summary>
    internal static PoolSaid? Hear(string line) {
        var cut = line.IndexOf('|'); if(cut < 1 || line.Length > 160) return null;
        var parts = line[(cut + 1)..].Split(','); if(parts.Length != Numbers) return null;
        Span<float> v = stackalloc float[Numbers];
        for(var i = 0; i < Numbers; i++) if(!float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i])) return null;
        return Of(line[..cut], v);
    }
}
