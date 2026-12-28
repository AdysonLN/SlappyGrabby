using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

// The skin round the grabbable parts, as read (SkinReading.cs): its points in the rest pose, each with the bones it goes with.
/// <summary>Rest-pose position, normal, bone weights, and body-zone metadata for one sampled vertex on a character's skin.</summary>
internal sealed partial class SkinVertex {
    public Vector3 Rest;          // rest pose position (model space)
    internal Vector3? OldRest;    // a pair or a saved spot still knows the point before the race steps were corrected
    internal Vector3 WireRest => OldRest ?? Rest;
    internal Vector3 RestAt(bool wire) => wire ? WireRest : Rest;
    // A told arm can land between points. Keep its offset from the point it follows.
    internal Vector3 ToWire(Vector3 spot) => OldRest is { } old ? spot + (old - Rest) : spot;
    internal Vector3 FromWire(Vector3 spot) => OldRest is { } old ? spot + (Rest - old) : spot;
    public Vector3 RestNormal;    // the surface's facing there (out of the skin)
    public int[] Bones = null!;   // into SkinCloud.BoneNames
    public float[] Weights = null!;
    public ZoneKind Kind;
    public float T = float.NaN;   // penis: how far along the shaft (0 = base, 1 = last joint; past it: the tip)
    public int Chain = -1;        // penis: which chain (erect / flaccid)
    public string PartBone = string.Empty;   // the part bone it follows most (its side: _l / _r)
    public int Index = -1;                   // its place in its cloud's list (-1: not kept - thinned out)
    public TouchArea Area;                   // skin a hand rests on: which of the touch zones it's in (None: not one)
    public int MainBone = -1;                // the patch of skin it's in (into SkinCloud.Patches) - set with them
    public bool OwnSkin;                     // the body's or face's own skin (its skin material) - not something worn over it
    public int Model;                        // which piece it's from - one mesh of one model file (worn: the same piece again, or not)
}

/// <summary>The zones a hand just rests on (the skin's other parts can't be grabbed at all).</summary>
internal enum TouchArea : byte { None, Hair, Throat, Feet, Hips, Back, Legs }

/// <summary>A point of the character's own hand skin: blended over the bones it's weighted to (at a knuckle it
/// bends with both), each bone's share kept in that bone's own space (rest pose).</summary>
internal sealed class HandPoint {
    public string Top = string.Empty;          // the bone it follows most (which finger / the palm)
    public string[] Bones = Array.Empty<string>();
    public Vector3[] Locals = Array.Empty<Vector3>();
    public float[] Weights = Array.Empty<float>();
    public Vector3 Rest;                       // rest pose position (model space)
    // (where its bones are in the skeleton it was last asked about - looked up by name once, not every time)
    private Dictionary<string, int>? knownIn;
    private int[] slots = Array.Empty<int>();
    private int topSlot;
    public ReadOnlySpan<int> Slots(Dictionary<string, int> names, out int top) {
        if(!ReferenceEquals(knownIn, names)) {
            if(slots.Length != Bones.Length) slots = new int[Bones.Length];
            for(var k = 0; k < slots.Length; k++) slots[k] = names.TryGetValue(Bones[k], out var at) ? at : -1;
            topSlot = names.TryGetValue(Top, out var topAt) ? topAt : -1;
            knownIn = names;
        }
        top = topSlot;
        return slots;
    }
}

/// <summary>Holds a character's sampled skin vertices, bone rest transforms, spatial patches, hand meshes, and built collision surface.</summary>
internal sealed partial class SkinCloud : KeptSkin {
    // In drawn vertex order, even where coverage or thinning left the point out. NoKind still hides what's behind it.
    internal readonly record struct Label(byte Kind, TouchArea Area) {
        internal const byte Excluded = 254;
    }
    internal sealed record LabelledMesh(int Slot, SkinMesh Mesh, int Model, bool OwnSkin, bool Hair, bool HiddenBody, Label[] Labels);
    internal LabelledMesh[] Meshes = [];
    internal int[] PointBones = [];   // outfit bone to BoneNames, -1 if no point candidate used it

    public readonly DroolSurface Lip = new(), Tongue = new();
    public readonly List<string> BoneNames = new();
    public readonly Dictionary<string, (Vector3 At, Quaternion Turn, Vector3 Scale)> Rest = new();   // every skeleton bone
    public readonly List<SkinVertex> Vertices = new();
    public readonly int Read = System.Threading.Interlocked.Increment(ref skinReads);   // (which reading this is - a new one, a new outfit)
    // (where anything worn sits on the body at rest - every worn mesh's points, before the skin's thinned out, by
    // centimetre cube: which pieces (SkinVertex.Model) are there - a top over the skin, even one the thinning left out
    // of Vertices)
    public readonly Dictionary<long, int[]> Worn = new();
    // (Vertices by RestGridSize cube at rest - made with them, so a look round a spot is a few cubes' points)
    public Dictionary<long, List<int>>? RestGrid;
    internal Dictionary<long, List<int>>? WireGrid;   // only when the old spots fall in different cubes
    public Ape.OutfitInput? Input;   // (as read, including the game path and masks of each slot)
    public Ape.Outfit? Outfit;
    public WornLooks.Generation? Draw;
    internal override bool Outdated => Draw?.Changed == true;
    public Ape.Game.LiveTimes ReadTimes;
    public ModPaths.Source Collection;

    // the skin in small patches, each following one bone: where its middle is against that bone (the bone's own
    // space, rest pose) and how far from it its furthest point is - to tell which of the skin is near the mouse
    // without working every point of it out
    public (int Bone, Vector3 Local, float Radius)[]? Patches;
    public PickState? PickScratch;   // (the mouse's look over this skin: its lists, kept from frame to frame)
    public int[][] PatchPoints = Array.Empty<int[]>();   // (each patch's skin points: into Vertices)
    public int[] LoosePoints = Array.Empty<int>();       // (the points in no patch: always looked at)
    // (each patch's skin a hand can rest on: the box it's in at rest, and every bone that moves any of it)
    public (Vector3 Middle, Vector3 Half, int[] Bones)[] PatchBoxes = Array.Empty<(Vector3, Vector3, int[])>();
    public int[][] BonePatches = Array.Empty<int[]>();   // (per bone: its patches - none: empty)
    public (Vector3 Local, float Radius)[] BoneBalls = Array.Empty<(Vector3, float)>();   // (per bone: a ball all its patches' skin is in, the bone's own space)
    public readonly Dictionary<string, string> Parents = new();   // bone -> its parent (for the race reshaping)
    public ushort Race;                                             // the skeleton's race code (1801 = Viera woman...)
    public string RaceFrom = string.Empty;
    // the character's own hands: each hand / finger skin point in its bone's own space (rest pose), by side
    public readonly List<HandPoint>[] Hand = { new(), new() };
    // Full hands before thinning, for choosing a glove when a preview is asked for later.
    internal readonly Dictionary<int, int>[] HandCounts = [new(), new()];
    internal sealed class GhostMeshes {
        internal readonly GhostHandMesh[][] Hand = [[], []], Elbow = [[], []], Foot = [[], []], Knee = [[], []];
    }
    private static readonly GhostMeshes noGhost = new();
    internal volatile GhostMeshes Ghosts = noGhost;
    internal GhostHandMesh[][] GhostHand => Ghosts.Hand;
    internal GhostHandMesh[][] GhostElbow => Ghosts.Elbow;
    internal GhostHandMesh[][] GhostFoot => Ghosts.Foot;
    internal GhostHandMesh[][] GhostKnee => Ghosts.Knee;
    public string Note = string.Empty;
    public bool EveShaft;                     // (Eve's erect penis is worn - PenisSoftEve.cs)
    public bool BulgeBone;                    // (its belly can bulge by its own bone - BellyBone.cs)
    public bool HasTail;                      // (some of it follows the tail's bones - a tail drawn: set as it's read)
    public ShaftFit? Fit;                     // (Eve's: the parts under her shaft, its thickness - PenisSoftEve.cs)
    public TailFit? TailFit;                  // (its tail's middle and thickness along its bones - made when first held: TailFit.cs)
    public float[] ChainLength = Array.Empty<float>();   // penis chains' rest lengths
    public bool[]? GenitalBone;               // (per bone: a penis's - erect or flaccid - or a testicle's: cum slides off them)
    /// <summary>Per bone: what takes the skin from how it rests into the bone's own space. (Made when first asked for, the skin read.)</summary>
    public Matrix4x4[] RestUndo => restUndo ??= BoneNames.ConvertAll(name => Rest.TryGetValue(name, out var rest) &&
        Matrix4x4.Invert(ToMatrix(rest.At, rest.Turn, rest.Scale), out var undo) ? undo : Matrix4x4.Identity).ToArray();
    private Matrix4x4[]? restUndo;
    public Dictionary<string, int>? Slots;    // (each of BoneNames' place in it, for ShotHits)
    public readonly float[] PalmDepth = { -1, -1 };
    public readonly int[] WristPoint = { -2, -2 };   // (by side: the point at the wrist, into Vertices - -1: none, -2: not looked for yet)
    // A landing keeps its own mesh and point map even if the UI drops the surface meanwhile.
    internal sealed record BuiltSurface(SurfaceMesh Mesh, int[] PointToSurface, SurfacePick Pick, SurfaceLanding Landing, Ape.OuterSurface Outside);
    internal volatile BuiltSurface? Built;
    internal SurfaceMesh? Surface => Built?.Mesh;
    public string SurfaceNote = string.Empty;          // (its summary and pieces, for the dev window)
    public long SurfaceUsedAt;                         // (ms: last asked for)
    public long SurfaceFailedAt = long.MinValue / 2;   // (ms: its last build failed then - not tried again for a while)
    public volatile bool SurfaceBuilding;
}
