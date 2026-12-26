using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

// A sign's or a toy's hand taken hold of by the hand itself: with its preview on, a ghost a little bigger than the hand,
// put right on it, lights up under the mouse - in place of the circle. Drawn as the preview's is (HandPreviewNative.cs),
// from the hand's bones as the game's about to draw them. The circle's there with the preview off, or till it can be drawn.
public sealed partial class Plugin {
    private const float HandleGrow = .0035f;                    // (metres past the skin)
    private const float HandleNear = .32f, HandleOver = .8f, HandleHeld = 1f;   // (how lit: the mouse near it, on it, dragging it)
    private static readonly HandPreviewResult HandlePose = new(null!, new GhostMesh(), 0, 0, Vector3.Zero, false);

    internal enum PosePart { Hand, Elbow, Foot, Knee }
    private (nint Who, int Side, PosePart Part, float Lit, float Gap)? handleWant;   // (this frame's: the one the mouse is on, or nearest)
    private (nint Who, int Side, PosePart Part) handleShown;
    private float handleLit;
    private bool handleHeld;
    private long handleSince, handleAt;
    private NativeGhostFrame? handleGhostFrame;
    // (each hand's and elbow's mesh, once made: going from one to another makes nothing again)
    private readonly GhostSkinMesh?[] handleMeshes = new GhostSkinMesh?[8];
    private Task<GhostSkinMesh?>? handleMeshWork;
    private GhostHandMesh[]? handleMeshOf;
    private int handleMeshFor;
    private readonly GhostHandMesh[]?[] handleMeshNone = new GhostHandMesh[8][];   // (...one that can't be made: not tried again - a circle)
    private readonly GhostMesh handleCapture = new();

    /// <summary>What the graphics hook draws now: the hand in hand, else the preview. One left behind from a while ago isn't in the way of the next.</summary>
    private NativeGhostFrame? GhostFrameNow => OverlayLayers.First(Environment.TickCount64, static frame => frame.At,
        Volatile.Read(ref handleGhostFrame), Volatile.Read(ref rpGhostFrame), Volatile.Read(ref leanGhostFrame), Volatile.Read(ref nativeGhostFrame));

    private void BeginHandles() {
        handleWant = null;
        if(elbowDrag != null && !ImGui.IsMouseDown(ImGuiMouseButton.Left)) elbowDrag = null;   // (let go - or its arm's gone)
    }

    private void DropHandleGhost() {
        handleLit = 0;
        Volatile.Write(ref handleGhostFrame, null);
    }

    /// <summary>(After the handles) the hand lit this frame - eased in and out; another one: the last faded first.</summary>
    private void EndHandles() {
        var now = Environment.TickCount64;
        var dt = Math.Clamp(ImGui.GetIO().DeltaTime, 0f, .05f);
        var goal = 0f;
        if(handleWant is { } want) {
            if((want.Who, want.Side, want.Part) == handleShown || handleLit < .05f) {
                if((want.Who, want.Side, want.Part) != handleShown || handleLit < .02f) handleSince = now;
                handleShown = (want.Who, want.Side, want.Part);
                goal = want.Lit;
            }
        }
        handleHeld = goal >= HandleHeld;
        handleLit += (goal - handleLit) * (1 - MathF.Exp(-18f * dt));
        handleAt = now;
        if(handleLit < .02f) { handleLit = 0; if(handleGhostFrame != null) Volatile.Write(ref handleGhostFrame, null); }
        else if(GhostHostReady(now, PictureFor.Preview) && nativeGhostHost is { } host && now - handleSince > 250 && Volatile.Read(ref handleGhostFrame) != null) {
            if(now - host.LastDraw < 150) picture.Drawn();
            if(NativeGhostTimedOut(now, Math.Max(host.LastDraw, host.LastReached)))
                GhostTrouble("the moment to draw it in the game's picture never came (something else drawing over the game can do that).", now);
        }
    }

    internal static GhostHandMesh[][] GhostOf(SkinCloud cloud, PosePart part) => part switch { PosePart.Elbow => cloud.GhostElbow, PosePart.Foot => cloud.GhostFoot, PosePart.Knee => cloud.GhostKnee, _ => cloud.GhostHand };

    /// <summary>Can this hand (this elbow) be lit itself: the preview's on, and its skin read (asked for, if not).</summary>
    private bool HandleReady(nint who, int side, PosePart part) {
        if(!config.ShowPosePreview || !PictureOn || picture.Rests(Environment.TickCount64)) return false;
        RequestSkin(who, ghostHand: true);
        return skins.TryGetValue(who, out var cloud) && cloud.Done && GhostOf(cloud, part)[side].Length > 0;
    }

    /// <summary>Is it seen: drawn a moment ago, or only just asked for.</summary>
    private bool HandleSeen(nint who, int side, PosePart part) {
        var now = Environment.TickCount64;
        return (who, side, part) != handleShown || handleLit <= .02f || now - handleSince < 300 || nativeGhostHost is { } host && now - host.LastDraw < 300;
    }

    private void LightHandle(nint who, int side, PosePart part, float gap, bool over, bool held) {
        var lit = held ? HandleHeld : over ? HandleOver : HandleNear;
        if(handleWant is { } had && (had.Lit > lit || had.Lit == lit && had.Gap <= gap)) return;
        handleWant = (who, side, part, lit, gap);
    }

    private static readonly string[] HandleFingers = { "oya", "hito", "naka", "kusu", "ko" };

    /// <summary>How far the mouse is off a hand as it's seen (pixels; 0 or less: on it).</summary>
    private unsafe bool MouseOffHand(nint who, int side, Vector2 mouse, out float gap) {
        gap = float.MaxValue;
        var pose = Pose(who, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(who, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var body = HandBody(who);
        var s = SideName[side];
        if(!Joint($"j_te_{s}", out var wristW, out var wrist) || !Joint($"j_naka_a_{s}", out var knuckleW, out var knuckle)) return false;
        // (how big a hand is there: the palm's length on the screen may be seen end on, so by how big a metre is)
        if(!ScreenWays(wristW, out var right, out _)) return false;
        var palm = right.Length() * Vector3.Distance(wristW, knuckleW);
        gap = Off(wrist, knuckle) - .42f * palm;
        foreach(var finger in HandleFingers) {
            if(!Joint($"j_{finger}_a_{s}", out _, out var a) || !Joint($"j_{finger}_b_{s}", out _, out var b)) continue;
            var c = Joint($"iv_{finger}_c_{s}", out _, out var end) ? end : b + (b - a) * .6f;
            var tip = c + (c - b) * .7f;
            gap = MathF.Min(gap, MathF.Min(Off(a, b), MathF.Min(Off(b, c), Off(c, tip))) - .15f * palm);
        }
        return float.IsFinite(gap);

        bool Joint(string name, out Vector3 world, out Vector2 at) {
            at = default;
            world = default;
            if(!Read(pose, BoneIndex(body, pose, name), out var model, out _)) return false;
            world = rootAt + Vector3.Transform(model * rootScale, rootTurn);
            return GameGui.WorldToScreen(world, out at) || PhoneHandleProjection(world, out at, out _, out _);
        }
        float Off(Vector2 a, Vector2 b) => DistanceToSegment(mouse, a, b);
    }

    /// <summary>(The bones as drawn, Customize+ and all) the ghost put on the hand that's lit.</summary>
    private unsafe void RecordHandleGhost() {
        var now = Environment.TickCount64;
        if(handleLit < .02f || now - handleAt > 150 || !config.ShowPosePreview || nativeGhostHost == null || !ObjectAlive(handleShown.Who)) {
            if(handleGhostFrame != null) Volatile.Write(ref handleGhostFrame, null);
            return;
        }
        var (who, side, part) = handleShown;
        var pose = Pose(who, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(who, out var rootAt, out var rootTurn, out var rootScale) || !skins.TryGetValue(who, out var cloud) || !cloud.Done) return;
        var body = HandBody(who);
        handleCapture.Skins.Clear();
        if(!Read(pose, BoneIndex(body, pose, (part switch { PosePart.Elbow => "j_ude_b_", PosePart.Foot => "j_asi_d_", PosePart.Knee => "j_asi_b_", _ => "j_te_" }) + SideName[side]), out var wrist, out _) ||
           !CaptureGhostSkin(handleCapture, GhostOf(cloud, part)[side], cloud, body, pose, rootAt, rootTurn, rootScale, Matrix4x4.Identity, true)) return;
        // (the mesh: made once for a hand, off this thread)
        if(handleMeshWork is { IsCompleted: true } made) {
            handleMeshWork = null;
            if(made.IsCompletedSuccessfully && made.Result != null) handleMeshes[handleMeshFor] = made.Result;
            else handleMeshNone[handleMeshFor] = handleMeshOf;
        }
        var slot = (int)part * 2 + side;
        var handleMesh = handleMeshes[slot];
        if(handleMesh == null || !GhostSkinFits(handleMesh, handleCapture.Skins)) {
            if(handleMeshWork == null && !ReferenceEquals(handleMeshNone[slot], handleCapture.Skins[0].Meshes)) {
                handleMeshOf = handleCapture.Skins[0].Meshes;
                var skinsNow = new List<GhostSkin>(handleCapture.Skins);
                handleMeshFor = slot;
                handleMeshWork = Background.Run("pose handle's ghost", _ => MakeGhostSkin(skinsNow, HandleGrow));
            }
            Volatile.Write(ref handleGhostFrame, null);
            return;
        }
        var anchor = rootAt + Vector3.Transform(wrist * rootScale, rootTurn);
        if(!GhostSkinBonesOf(handleMesh, handleCapture.Skins, anchor, out var bones)) return;
        var geometry = new NativeGhostGeometry(HandlePose, -1, new GhostSkinPose(handleMesh, bones));
        var colour = handleHeld ? Vector3.Lerp(config.HandPreviewColor, Vector3.One, .3f) : config.HandPreviewColor;
        Volatile.Write(ref handleGhostFrame, new NativeGhostFrame(geometry, anchor, new Vector4(colour, .6f * handleLit), now, AtOnce: true));
    }
}
