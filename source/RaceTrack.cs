using System;
using System.Collections.Generic;
using System.Numerics;

namespace SlappyProps;

/// <summary>A ramp: up to S, that far left of the middle; Land: where across the road its landing's painted; Air: how long it throws you, seconds.</summary>
public readonly record struct RaceJump(float S, float Off, float Land, float Air) {
    public const float Half = .24f * RaceTrack.Grown, Run = .66f * RaceTrack.Grown, High = .12f * RaceTrack.Grown, LandHalf = .20f * RaceTrack.Grown; public float From => S + 2.05f * RaceTrack.Grown / RaceTrack.Longer * Air; public float To => S + 4.0f * RaceTrack.Grown / RaceTrack.Longer * Air;
}
/// <summary>Driven over: a push.</summary>
public readonly record struct RacePad(float S, float Off) { public const float Half = .17f * RaceTrack.Grown; }

/// <summary>What moves beside the road. Kind: 0 turns, 1 goes round with something that turns (Far off its middle), 2 floats, 3 jumps now and then, 4 flaps (by Far), 5 rolls round in a ring. At: where it's made, in the model's metres.</summary>
public readonly record struct RaceTurn(int Kind, Vector3 At, Vector3 Axis, float Speed, float Far, float Phase) {
    /// <summary>Where it is then, how it's turned, how big.</summary>
    public (Vector3 At, Quaternion Turn, Vector3 Size) Then(double now) {
        var on = (float)(now * Speed % (Math.Tau * 100)); var one = Vector3.One;
        switch(Kind) {
            case 0: return (At, Quaternion.CreateFromAxisAngle(Axis, on), one);
            case 1: { var a = Phase - on; return (At + Far * new Vector3(MathF.Cos(a) - MathF.Cos(Phase), 0, MathF.Sin(a) - MathF.Sin(Phase)), Quaternion.CreateFromAxisAngle(Vector3.UnitY, .08f * MathF.Sin(on * 6 + Phase)), one); }
            case 2: { var a = on + Phase; return (At + new Vector3(Far * MathF.Cos(a), Far * MathF.Sin(a), .008f * MathF.Sin(on * 2.3f + At.X) + (Far > 0 ? .06f * MathF.Sin(on * 1.7f) : 0)), Quaternion.CreateFromAxisAngle(Vector3.UnitX, .09f * MathF.Sin(on * 1.9f + At.Y)), one); }
            case 3: { var u = (float)((now * .42 + Phase * .37) % 1) / .42f; var s = .30f * MathF.Exp(-5 * u) * MathF.Sin(u * 17); return (At, Quaternion.Identity, new(1 - s * .5f, 1 - s * .5f, 1 + s)); }
            case 4: { var u = (float)((now + Phase) % 2.9); var up = u < .09f ? u / .09f : u < .24f ? 1 : MathF.Max(0, 1 - (u - .24f) / .22f); return (At, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, Far * up), one); }
            default: { var out_ = new Vector3(MathF.Cos(on), MathF.Sin(on), 0); return (At + out_ * Far, Quaternion.CreateFromAxisAngle(out_, -on * Far / MathF.Max(.01f, At.Z - .02f)), one); }
        }
    }
}

// One of the little race tracks: the middle of its road, all the way round (RaceTracks.cs), and what's where on it. In a driver's units - a kart's .19 long -, Big of them to a metre of the model; z is up.
public sealed partial class RaceTrack {
    /// <summary>How much bigger than its model it is to those who drive: the karts are that much smaller.</summary>
    public const float Big = 4.5f;
    /// <summary>It was made for karts as big as they'd be at 3: so much bigger is all of it now to those who drive. Longer: how much longer a ramp throws them for it.</summary>
    internal const float Grown = Big / 3, Longer = 1.2f;
    public const float Grass = .13f * Grown;                              // (beside the road, up to what it's fenced in with)
    public readonly string Name; public readonly float HalfX, HalfY, Length, Step; public readonly int Count;
    public readonly Vector3[] At; public readonly Vector2[] Way; public readonly float[] Half, Bend;   // (Bend: 1 / how round it is there, left is more than nothing)
    public readonly (float S, float Off)[] Boxes; public readonly RaceJump[] Jumps; public readonly RacePad[] Pads; public RaceTurn[] Turns = Array.Empty<RaceTurn>(); private Vector3 podium; public Vector3 PodiumAt { get => podium; init => podium = value * Grown; } public float PodiumYaw;   // (the podium: the middle of its foot, as high as that is in the model; the way they look from it)
    /// <summary>The three steps of it: ahead, to the left, how high.</summary>
    public static readonly Vector3[] PodiumSteps = { new(0, 0, .20f * Grown), new(0, .27f * Grown, .14f * Grown), new(0, -.27f * Grown, .09f * Grown) };
      // (Boxes: where the capsules are)
    public const int BoxesAcross = 5, MostBoxes = 50;

    private RaceTrack(string name, float hx, float hy, string told, float[] rows, RaceJump[] jumps, RacePad[] pads) {
        (Name, HalfX, HalfY, Count) = (name, hx * Grown, hy * Grown, told.Length / 10); Jumps = Array.ConvertAll(jumps, j => new RaceJump(j.S * Grown, j.Off * Grown, j.Land * Grown, j.Air * Longer)); Pads = Array.ConvertAll(pads, p => new RacePad(p.S * Grown, p.Off * Grown)); At = new Vector3[Count]; Way = new Vector2[Count]; Half = new float[Count]; Bend = new float[Count];
        for(var i = 0; i < Count; i++) { int N(int k, int n) { var v = 0; for(var j = 0; j < n; j++) v = v * 91 + Of(told[i * 10 + k + j]); return v; } At[i] = new Vector3(N(0, 3) / 18000f - 20, N(3, 3) / 18000f - 20, N(6, 2) / 4000f) * Grown; Half[i] = N(8, 2) / 4000f * Grown; }
        for(var i = 0; i < Count; i++) Length += Vector2.Distance(Flat(At[i]), Flat(At[(i + 1) % Count])); Step = Length / Count;
        for(var i = 0; i < Count; i++) Way[i] = Vector2.Normalize(Flat(At[(i + 2) % Count]) - Flat(At[(i + Count - 2) % Count]));
        for(var i = 0; i < Count; i++) { var a = Way[(i + Count - 3) % Count]; var b = Way[(i + 3) % Count]; Bend[i] = MathF.Atan2(a.X * b.Y - a.Y * b.X, Vector2.Dot(a, b)) / (6 * Step); }
        var boxes = new List<(float, float)>(); foreach(var row in rows) for(var i = 0; i < BoxesAcross; i++) boxes.Add((row * Grown, ((i + .5f) / BoxesAcross * 2 - 1) * (Half[(int)(row * Grown / Step) % Count] - .04f))); Boxes = boxes.ToArray();
    }
    private static int Of(char c) => Math.Clamp(c - 35 - (c > 92 ? 1 : 0), 0, 90);
    public static Vector2 Flat(Vector3 v) => new(v.X, v.Y);
    public float Wrap(float s) => (s %= Length) < 0 ? s + Length : s;
    /// <summary>How far on that is from there: behind it, less than nothing.</summary>
    public float From(float s, float to) => Wrap(to - s + Length / 2) - Length / 2;

    /// <summary>Where on it that is. hint: the point it was at last (below 0: looked for all over; a bridge goes over the road, so how high it is counts).</summary>
    public (float S, float Off) On(Vector3 p, ref int hint) {
        var best = float.MaxValue; int at = 0, from = hint < 0 ? 0 : hint - 14, to = hint < 0 ? Count : hint + 15;
        for(var i = from; i < to; i++) { var j = ((i % Count) + Count) % Count; var d = At[j] - p; var far = d.X * d.X + d.Y * d.Y + (hint < 0 ? d.Z * d.Z * 4 : 0); if(far < best) (best, at) = (far, j); }
        // (in a bend it's further round the outside than the inside: without that how far on something is went forward in little jerks, one for every point it passed)
        hint = at; var q = Flat(p) - Flat(At[at]); var w = Way[at]; var off = w.X * q.Y - w.Y * q.X; var bend = 1 - off * Bend[at]; return (Wrap(at * Step + Vector2.Dot(q, w) / MathF.Max(.35f, bend)), off);
    }
    public (int A, int B, float T) Between(float s) { var f = Wrap(s) / Step; var a = (int)f; return (a % Count, (a + 1) % Count, f - a); }
    /// <summary>That far along it, that far left of its middle.</summary>
    public Vector3 Point(float s, float off = 0) { var (a, b, t) = Between(s); var w = Along(s); var m = Vector3.Lerp(At[a], At[b], t); return new(m.X - w.Y * off, m.Y + w.X * off, m.Z); }
    public Vector2 Along(float s) { var (a, b, t) = Between(s); return Vector2.Normalize(Vector2.Lerp(Way[a], Way[b], t)); }
    public float High(float s) { var (a, b, t) = Between(s); return At[a].Z + (At[b].Z - At[a].Z) * t; }
    /// <summary>...with the ramps on it: what's under the wheels.</summary>
    public float Floor(float s, float off) { var high = High(s); foreach(var j in Jumps) if(MathF.Abs(off - j.Off) < RaceJump.Half && From(s, j.S) is >= 0 and < RaceJump.Run and var left) { var t = 1 - left / RaceJump.Run; return high + RaceJump.High * t * t; } return high; }
    public float HalfAt(float s) { var (a, b, t) = Between(s); return Half[a] + (Half[b] - Half[a]) * t; }
    public float BendAt(float s) { var (a, b, t) = Between(s); return Bend[a] + (Bend[b] - Bend[a]) * t; }
    /// <summary>Where the nth one starts from: four side by side behind the line, each a bit further back.</summary>
    public (float S, float Off) Grid(int n) => (-.20f - n / 4 * .36f - (n & 3) * .07f, (1.5f - (n & 3)) * .27f);
}
