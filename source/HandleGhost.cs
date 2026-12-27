using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

/// <summary>Limb joint type represented by an interactive pose handle: hand, elbow, foot, or knee.</summary>
internal enum PosePart { Hand, Elbow, Foot, Knee }

internal static partial class GhostSkins {
    private static readonly string[] HandleFingers = { "oya", "hito", "naka", "kusu", "ko" };

    // The plain hand mesh shapes the thumb separately.
    internal static ReadOnlySpan<string> GhostFingers(bool withThumb) => HandleFingers.AsSpan(withThumb ? 0 : 1);
}

// A sign's or a toy's hand taken hold of by the hand itself: with its preview on, a ghost a little bigger than the hand,
// put right on it, lights up under the mouse - in place of the circle. Drawn as the preview's is (HandPreviewNative.cs),
// from the hand's bones as the game's about to draw them. The circle's there with the preview off, or till it can be drawn.
internal sealed class HandleGhost(Settings config, MouseOwner mouseOwner, HandleScreen handleScreen, GhostPicture ghostPicture, Overlay overlay, OverlayGate picture) {
    private const float HandleGrow = .0035f;                    // (metres past the skin)
    private const float HandleNear = .32f, HandleOver = .8f, HandleHeld = 1f;   // (how lit: the mouse near it, on it, dragging it)

    private (nint Who, int Side, PosePart Part, float Lit, float Gap)? handleWant;   // (this frame's: the one the mouse is on, or nearest)
    private (nint Who, int Side, PosePart Part) handleShown;
    private float handleLit;
    private bool handleHeld;
    private long handleSince, handleAt;
    // (each hand's, elbow's, foot's and knee's: going from one to another makes nothing again. One that can't be made: a circle)
    private readonly GhostKept[] handleGhosts = Enumerable.Range(0, 8).Select(_ => new GhostKept("pose handle's ghost", HandleGrow)).ToArray();

    internal void BeginHandles() {
        mouseOwner.ResetHover();
        handleWant = null;
    }

    internal void DropHandleGhost() {
        handleLit = 0;
        overlay.Hide(OverlayLayer.Handle);
    }

    /// <summary>(After the handles) the hand lit this frame - eased in and out; another one: the last faded first.</summary>
    internal void EndHandles() {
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
        if(handleLit < .02f) { handleLit = 0; overlay.Hide(OverlayLayer.Handle); }
        else if(ghostPicture.GhostHostReady(now, PictureFor.Preview) && now - handleSince > 250 && overlay.Has(OverlayLayer.Handle)) {
            if(now - overlay.LastDraw < 150) picture.Drawn();
            if(ghostPicture.NativeGhostTimedOut(now, Math.Max(overlay.LastDraw, overlay.LastReached)))
                ghostPicture.GhostTrouble("the moment to draw it in the game's picture never came (something else drawing over the game can do that).", now);
        }
    }

    private static GhostHandMesh[][] GhostOf(SkinCloud cloud, PosePart part) => part switch { PosePart.Elbow => cloud.GhostElbow, PosePart.Foot => cloud.GhostFoot, PosePart.Knee => cloud.GhostKnee, _ => cloud.GhostHand };

    /// <summary>Can this hand (this elbow) be lit itself: the preview's on, and its skin read (asked for, if not).</summary>
    internal bool HandleReady(nint who, int side, PosePart part) {
        if(!config.ShowPosePreview || !ghostPicture.PictureOn || picture.Rests(Environment.TickCount64)) return false;
        RequestSkin(who, ghostHand: true);
        return Skin(who) is { } cloud && GhostOf(cloud, part)[side].Length > 0;
    }

    /// <summary>Is it seen: drawn a moment ago, or only just asked for.</summary>
    internal bool HandleSeen(nint who, int side, PosePart part) {
        var now = Environment.TickCount64;
        return (who, side, part) != handleShown || handleLit <= .02f || now - handleSince < 300 || now - overlay.LastDraw < 300;
    }

    internal void LightHandle(nint who, int side, PosePart part, float gap, bool over, bool held) {
        var lit = held ? HandleHeld : over ? HandleOver : HandleNear;
        if(handleWant is { } had && (had.Lit > lit || had.Lit == lit && had.Gap <= gap)) return;
        handleWant = (who, side, part, lit, gap);
    }

    /// <summary>How far the mouse is off a hand as it's seen (pixels; 0 or less: on it).</summary>
    internal unsafe bool MouseOffHand(nint who, int side, Vector2 mouse, out float gap) {
        gap = float.MaxValue;
        var pose = Pose(who, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(who, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var body = HandBody(who);
        var s = SideName[side];
        if(!Joint($"j_te_{s}", out var wristW, out var wrist) || !Joint($"j_naka_a_{s}", out var knuckleW, out var knuckle)) return false;
        // (how big a hand is there: the palm's length on the screen may be seen end on, so by how big a metre is)
        if(!handleScreen.ScreenWays(wristW, out var right, out _)) return false;
        var palm = right.Length() * Vector3.Distance(wristW, knuckleW);
        gap = Off(wrist, knuckle) - .42f * palm;
        foreach(var finger in GhostFingers(withThumb: true)) {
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
            return GameGui.WorldToScreen(world, out at) || handleScreen.PhoneHandleProjection(world, out at, out _, out _);
        }
        float Off(Vector2 a, Vector2 b) => DistanceToSegment(mouse, a, b);
    }

    /// <summary>(The bones as drawn, Customize+ and all) the ghost put on the hand that's lit. (And what the windows show, by this picture's camera.)</summary>
    internal unsafe void RecordHandleGhost() {
        SeenThroughNow(overlay);
        var now = Environment.TickCount64;
        if(handleLit < .02f || now - handleAt > 150 || !config.ShowPosePreview || !overlay.Up || !ObjectAlive(handleShown.Who)) {
            overlay.Hide(OverlayLayer.Handle);
            return;
        }
        var (who, side, part) = handleShown;
        var pose = Pose(who, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(who, out var rootAt, out var rootTurn, out var rootScale) || Skin(who) is not { } cloud) return;
        var body = HandBody(who);
        var ghost = handleGhosts[(int)part * 2 + side];
        if(!Read(pose, BoneIndex(body, pose, (part switch { PosePart.Elbow => "j_ude_b_", PosePart.Foot => "j_asi_d_", PosePart.Knee => "j_asi_b_", _ => "j_te_" }) + SideName[side]), out var wrist, out _) ||
           !ghost.Capture(GhostOf(cloud, part)[side], cloud, body, pose, rootAt, rootTurn, rootScale)) return;
        var anchor = rootAt + Vector3.Transform(wrist * rootScale, rootTurn);
        if(ghost.Posed(anchor) is not { } skin) { overlay.Hide(OverlayLayer.Handle); return; }
        var colour = handleHeld ? Vector3.Lerp(config.HandPreviewColor, Vector3.One, .3f) : config.HandPreviewColor;
        ghostPicture.ShowGhost(OverlayLayer.Handle, new NativeGhostGeometry(-1, skin), anchor, new Vector4(colour, .6f * handleLit), now, atOnce: true);
    }
}
