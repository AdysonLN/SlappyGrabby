using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

/// <summary>A blob or a strand.</summary>
internal abstract class KeptPiece {
    public nint Shooter;                     // (whose it is)
    public double ExpireAt = double.MaxValue;   // (someone's not in your DPS group: gone then - 5 minutes)
    public double SyncLocalAt = -1;          // (when it landed here - for a pair who sends what's on them: CumKeepSync.cs)
    public Vector3 Where;                    // (where it was kept - walk away from it: gone)
    public string? Look;                     // (whose look - their colour; none: yours)
    public int Points;                       // (on a body: how many points the skin had, read then)
    public int Read;                         // (the skin's reading its points are numbers in - another: put on that)
    public ushort Race;                      // (the race the body was read as then - another: not put back)
    public bool Shown;
    public int Nth;                          // (its place in its group - KeptGroup.Add)
}

/// <summary>One persistent fluid blob stuck to a character's skin or lying on the floor with its rest anchor.</summary>
internal sealed class KeptBlob : KeptPiece {
    public bool OnSkin;
    public Vector3 Centre, Stretch;          // (on the floor: as it lies - for good)
    public Quaternion Turn = Quaternion.Identity;
    public int Vertex = -1;                  // (on skin: which point)
    public int[] Around = Array.Empty<int>();
    public Vector3 Lay;
    public float Size, Streak;
    public int BehindVertex = -1;            // (a pair on an older version sends a strand's piece: the one behind it on the same skin - a line to it)
    public int[] BehindAround = Array.Empty<int>();
    public KeptAnchor Anchor, BehindAnchor;  // (where those points sat on the body at rest, as first kept - the same in any outfit)
    public OwnPoint? Own, BehindOwn;         // (landed on a measured body: right where, gone by instead of those points while what's worn is the same - never sent: ShotHits.cs)
}

/// <summary>One settled point along a persistent fluid strand, anchored on skin, on the floor, or hanging.</summary>
internal sealed class KeptPoint {
    public int State;                        // (2 on skin, 3 lying still - the floor, 4 hanging off the point From)
    public Vector3 At, Normal = Vector3.UnitY;   // (lying: world; hanging: off From, in the body's own turn and size)
    public float Width;
    public int Vertex = -1, From = -1;
    public int[] Around = Array.Empty<int>();
    public KeptAnchor Anchor;                // (on skin: where its point sat on the body at rest, as first kept)
    public OwnPoint? Own;                    // (...and right where it landed: KeptBlob's Own)
}

/// <summary>One persistent multi-point fluid strand that drapes across a character's body or floor.</summary>
internal sealed class KeptStrand : KeptPiece {
    public int Count;
    public float Spacing = 0.04f;
    public KeptPoint[] P = Array.Empty<KeptPoint>();
    public double DrawnAt = -1;              // (when it was last drawn on a body, which way that was turned - and then, each point:)
    public Quaternion DrawnTurn = Quaternion.Identity;
    public (Vector3 From, Vector3 Off, Vector3 Up)[] Drawn = Array.Empty<(Vector3, Vector3, Vector3)>();   // (where it'd be not pulled, how far off that it was, and its facing)
}

/// <summary>Collection of persistent fluid blobs and strands grouped on one character or on the floor.</summary>
internal sealed class KeptGroup {
    internal required uint Owner { get; init; }          // (0: the floor)
    internal required Vector3 Anchor { get; init; }
    internal required double Born { get; init; }
    internal List<KeptBlob> Blobs { get; } = new();
    internal List<KeptStrand> Strands { get; } = new();
    internal int SentVersion { get; set; }               // (what's on a pair as they sent it: which of theirs - CumKeepSync.cs)
    // (each numbered as it's added: their order's known from that - looking each up in its list for it, every frame,
    // took longer and longer as they piled up)
    private int added;
    internal void Add(KeptPiece p) {
        p.Nth = ++added;
        if(p is KeptBlob b) Blobs.Add(b); else Strands.Add((KeptStrand)p);
    }
    internal bool Remove(KeptPiece p) => p is KeptBlob b ? Blobs.Remove(b) : Strands.Remove((KeptStrand)p);
    internal bool Has(KeptPiece p) => p is KeptBlob b ? Blobs.Contains(b) : Strands.Contains((KeptStrand)p);
    internal int Count => Blobs.Count + Strands.Count;

    /// <summary>The name of the group on that owner's body (asked for every frame).</summary>
    internal static string On(uint owner) => names.Get(owner, static o => $"b{o}");
    private static readonly Newest<uint, string> names = new(256);
}

/// <summary>Where a kept point sat on the body at rest - its spot, its facing, whether that was the skin itself or
/// something worn, which piece it was in, and (skin) the worn pieces already right in front of it then. Not Known:
/// no such point. Sent: a pair's, as they sent it - any worn piece of theirs (the pieces' numbers are each screen's own),
/// and what was worn in front of it known only as nothing (WornThen empty) or as something (null: shown as they show it) -
/// CumKeepSync.cs.</summary>
internal readonly record struct KeptAnchor(bool Known, Vector3 Rest, Vector3 Normal, bool OwnSkin, int Model, int[]? WornThen, bool Sent = false, Vector3? OldRest = null) {
    internal Vector3 WireRest => OldRest ?? Rest;
}
