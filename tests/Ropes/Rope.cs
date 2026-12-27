using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Numerics;
using System.Reflection;

namespace GrabbySlappy.Tests;

/// <summary>One leash of the plugin's own, its ends put where the test wants them. What PoseLeash does with one but for the game's part: no hand, no
/// skeleton, no bones written.</summary>
internal sealed class Rope {
    private const int Points = 16, Last = Points - 1;
    private const float Link = .0876f;   // (as modelled: LeashLink)
    private const float Clearance = .19f;   // (how far off a body: as the setting comes)

    // The plugin's methods. Their types are private, so nothing here can name them: small methods made of them, which leave no garbage of their own.
    private delegate object Shortened(object topo, string type, object line, Vector3[] endAt, Vector3 collar, Vector3 ring, float link);
    private delegate void LaidOut(object rope, object topo, Vector3[] endAt, object span, Vector3 collar, Vector3 ring);
    private delegate void Relaxed(object rope, object topo, object span, Vector3 collar, float floor, object ground, float[]? samples,
        bool body, Vector3 chest, Vector3 hips, Vector3 outward, float dt);
    private static Shortened shorten = null!;
    private static LaidOut layOut = null!;
    private static Relaxed relax = null!;
    private static Type ropes = null!;

    public static void Reach(Headless h) {
        var its = h.Get("leashRopes")!;
        ropes = its.GetType();
        var kept = Inner("LeashObstacles").GetConstructors().Single(c => c.GetParameters().Length > 1);
        shorten = Made<Shortened>((p, call) => Expression.Convert(call(Expression.Constant(its), "ShortenLeash", new() {
            ["topo"] = p[0], ["type"] = p[1], ["holder"] = Expression.Constant((nint)1), ["leashed"] = Expression.Constant((nint)2), ["leashedLine"] = p[2],
            ["endAt"] = p[3], ["collar"] = p[4], ["ring"] = p[5], ["size"] = Expression.Constant(1f), ["link"] = p[6] }), typeof(object)));
        layOut = Made<LaidOut>((p, call) => call(null, "LayOutLeash", new() {
            ["rope"] = p[0], ["topo"] = p[1], ["endAt"] = p[2], ["pinned"] = Expression.Property(Expression.Convert(p[3], Inner("LeashSpan")), "Pinned"), ["collar"] = p[4], ["ring"] = p[5] }));
        relax = Made<Relaxed>((p, call) => call(null, "RelaxLeash", new() {
            ["rope"] = p[0], ["topo"] = p[1], ["span"] = p[2], ["collar"] = p[3], ["dt"] = p[11],
            ["obstacles"] = Expression.New(kept, Given(kept, new() {
                ["Floor"] = p[4], ["Ground"] = p[5], ["Samples"] = p[6], ["Body"] = p[7], ["Chest"] = p[8], ["Hips"] = p[9], ["Clearance"] = Expression.Constant(Clearance), ["Outward"] = p[10] })) }));
    }

    private static Type Inner(string name) => ropes.GetNestedType(name, Headless.Any) ?? throw new TypeLoadException(name);
    private static MethodInfo Method(string name) => ropes.GetMethod(name, Headless.Any) ?? throw new MissingMethodException(ropes.Name, name);
    private static object Of(object on, string name) => Headless.Field(on.GetType(), name)!.GetValue(on)!;

    /// <summary>What a method or constructor takes, by its parameters' names.</summary>
    private static IEnumerable<Expression> Given(MethodBase to, Dictionary<string, Expression> by) =>
        to.GetParameters().Select(p => by[p.Name!] is var one && one.Type == p.ParameterType ? one : Expression.Convert(one, p.ParameterType));

    private static T Made<T>(Func<ParameterExpression[], Func<Expression?, string, Dictionary<string, Expression>, Expression>, Expression> body) where T : Delegate {
        var takes = typeof(T).GetMethod("Invoke")!.GetParameters().Select(p => Expression.Parameter(p.ParameterType, p.Name)).ToArray();
        return Expression.Lambda<T>(body(takes, (on, name, by) => Expression.Call(on, Method(name), Given(Method(name), by))), takes).Compile();
    }

    // ---- one of them

    private readonly string type;
    private readonly object rope, topo, ground, line = Headless.New("LeashLine");
    private readonly (int A, int B)[] edges;
    private readonly bool[] noBody;
    private readonly int[] next;
    private readonly Vector3[] endAt = new Vector3[Points], before = new Vector3[Points];
    private object span = null!;
    private float[]? samples;

    /// <summary>Where its points are: 0 the clip, 15 the handle's ring.</summary>
    public readonly Vector3[] At;
    /// <summary>How much of it is asked for (1: all of it).</summary>
    public float Length { set => Headless.Set(line, "Length", value); }
    public float Floor = -100;
    public (Vector3 Chest, Vector3 Hips)? Body;
    /// <summary>The ground's height at places evenly from A to B, in place of a flat floor.</summary>
    public (Vector3 A, Vector3 B, float[] Heights) Ground { set { samples = value.Heights; Headless.Set(ground, "SampledA", value.A); Headless.Set(ground, "SampledB", value.B); } }

    public Rope(string type) {
        this.type = type;
        rope = Activator.CreateInstance(Inner("LeashRope"), true)!;
        Headless.Set(rope, "Type", type);
        ground = Activator.CreateInstance(Inner("RopeGround"), true)!;
        topo = Method("MakeTopology").Invoke(null, [type])!;
        At = (Vector3[])Of(rope, "At");
        edges = ((int, int)[])Of(topo, "Edges");
        noBody = (bool[])Of(topo, "NoBody");
        next = (int[])Of(topo, "Next");
    }

    private bool[] Pinned => (bool[])Of(span, "Pinned");
    private float Long => (float)Of(span, "Link");
    /// <summary>How many of its links aren't taken up into the hand.</summary>
    public int Hangs => (int)Of(span, "Free");
    /// <summary>The points nothing holds.</summary>
    public IEnumerable<int> Free => Enumerable.Range(0, Points).Where(i => !Pinned[i]);

    /// <summary>Its ends found, how much of it hangs free, and laid out if it's new or was far off.</summary>
    public void Lay(Vector3 neck, Vector3 hand) {
        endAt[0] = neck;
        if(type == "nipple") (endAt[0], endAt[3]) = (neck - Vector3.UnitX * .1f, neck + Vector3.UnitX * .1f);
        if(type == "cuffs") (endAt[0], endAt[1], endAt[2]) = (neck - Vector3.UnitX * .06f, neck + Vector3.UnitX * .06f, neck);
        if(type is "plug" or "cockring") (endAt[0], endAt[1]) = (neck + Vector3.UnitZ * (.012f - Link), neck + Vector3.UnitZ * .012f);   // (its eye 12 mm out)
        span = shorten(topo, type, line, endAt, neck, hand, Link);
        var from = GC.GetAllocatedBytesForCurrentThread();
        layOut(rope, topo, endAt, span, neck, hand);
        Left = GC.GetAllocatedBytesForCurrentThread() - from;
    }

    /// <summary>A frame of it.</summary>
    public void Step(Vector3 neck, Vector3 hand, float dt = 1 / 60f) {
        Lay(neck, hand);
        At.CopyTo(before, 0);
        var (chest, hips) = Body ?? default;
        var from = GC.GetAllocatedBytesForCurrentThread();
        relax(rope, topo, span, neck, Floor, ground, samples, Body != null, chest, hips, Vector3.UnitZ, dt);
        Left += GC.GetAllocatedBytesForCurrentThread() - from;
    }

    // ---- what became of it

    /// <summary>Bytes the last frame left: laid out and relaxed.</summary>
    public long Left;
    /// <summary>How far the point went that went furthest, in the last frame's relaxing.</summary>
    public float Moved => At.Zip(before, Vector3.Distance).Max();
    public bool Finite => At.All(p => float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z));
    /// <summary>How far the held points are from where they're held.</summary>
    public float OffPins() => Enumerable.Range(0, Points).Where(i => Pinned[i]).Max(i => Vector3.Distance(At[i], endAt[i]));
    /// <summary>How far off its length the worst link is, as a share of it. (Not one held at both ends.)</summary>
    public float Stretch() => edges.Where(e => !(Pinned[e.A] && Pinned[e.B])).Max(e => MathF.Abs(Vector3.Distance(At[e.A], At[e.B]) - Long) / Long);

    /// <summary>How far apart its ends are, as a share of the links between them. Over 1: it can't be as long as asked. (Of two ends the further one.)</summary>
    public float Tight() {
        var tight = 0f;
        for(var i = 0; i < Last; i++) {
            if(!Pinned[i]) continue;
            int to = next[i], links = 1;
            for(; !Pinned[to]; to = next[to]) links++;
            if(links > 1) tight = MathF.Max(tight, Vector3.Distance(endAt[i], endAt[to]) / (links * Long));
        }
        return tight;
    }

    /// <summary>How deep in the body's round shape its worst point is, of those that are kept off it - more than it has to be: a clip that's in it
    /// itself doesn't let the next ones all the way out.</summary>
    public float InBody() => Free.Where(i => !noBody[i]).Max(i => MathF.Max(0, MathF.Min(Clearance, FromBody(endAt[0]) + i * Long) - FromBody(At[i])));
    private float FromBody(Vector3 p) {
        // (the body goes on over the chest as far again)
        var (chest, hips) = Body!.Value;
        var up = chest + (chest - hips);
        return Vector3.Distance(p, up + (hips - up) * Math.Clamp(Vector3.Dot(p - up, hips - up) / (hips - up).LengthSquared(), 0, 1));
    }

    /// <summary>How far a point is over the ground there.</summary>
    public float OverGround(int i) {
        if(samples == null) return At[i].Y - Floor;
        Vector3 a = (Vector3)Of(ground, "SampledA"), b = (Vector3)Of(ground, "SampledB");
        var along = Math.Clamp((At[i].Z - a.Z) / (b.Z - a.Z), 0, 1) * (samples.Length - 1);   // (the test's grounds go along z)
        var n = Math.Min((int)along, samples.Length - 2);
        return At[i].Y - float.Lerp(samples[n], samples[n + 1], along - n);
    }
}
