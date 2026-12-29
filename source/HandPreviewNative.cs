using System;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

/// <summary>Versioned GPU-skinned ghost mesh snapshot and reach flag passed to the native overlay renderer.</summary>
internal sealed record NativeGhostGeometry(int Generation, GhostSkinPose Skin, long At = 0, bool OutOfReach = false);
/// <summary>One frame of native ghost preview overlay data including geometry, anchor, tint, and camera transform.</summary>
internal sealed record NativeGhostFrame(NativeGhostGeometry Geometry, Vector3 Anchor, Vector4 Tint, long At, Matrix4x4? Through, Vector3 Eye, bool AtOnce = false) : IOverlayFrame {
    internal const string GhostNoSmoothing = "the game's picture is drawn in a way it can't be put into (multisampled).";
    IOverlayFrame IOverlayFrame.Seen(Matrix4x4 through, Vector3 eye) => this with { Through = through, Eye = eye };
}

/// <summary>Gates and manages the in-picture graphics overlay used by hand previews, smoke, pours, and screen effects.</summary>
internal sealed class GhostPicture(Settings mainConfig, OverlayGate picture, Overlay overlay, Func<bool> loaded) {
    private long nativeGhostWaitingSince;

    /// <summary>Drawing in the game's picture: not turned off, by you or by trouble. (Yours always: the graphics hook asks too.)</summary>
    internal static bool Drawing(Settings settings, OverlayGate gate) => settings.DrawInPicture && gate.Off == null;
    internal static bool Previews(Settings settings) => settings.ShowHandPreview || settings.ShowPosePreview;
    internal bool PictureOn => Drawing(mainConfig, picture);
    internal bool PreviewsOn => Previews(mainConfig);

    internal void HideNativeGhost() {
        nativeGhostWaitingSince = 0;
        overlay.Hide(OverlayLayer.Preview);
    }

    // (from the bone update: the UI counts the failures and tells you)
    internal void OverlayFollowFailed(Exception ex) {
        picture.Report($"the game's picture changed, and its drawing couldn't follow ({ex.Message})");
        Log.Warning(ex, "[overlay] couldn't follow the game's picture");
    }

    /// <summary>It couldn't be drawn, and why. A few times running (or something that won't change): it's off till the next start,
    /// and you're told - there's no other way it's drawn. No setting's touched.</summary>
    /// <param name="sent">What the support log has of it, if <paramref name="why"/> is what an error says.</param>
    internal void GhostTrouble(string why, long now, bool forGood = false, Exception? ex = null, string? sent = null) {
        HideNativeGhost();
        var what = new Instead(why, sent ?? why);
        if(ex != null) why = $"{why} ({ex.Message}).";
        var off = picture.Trouble(why, now, forGood);
        Log.Warning($"[overlay] trouble, {picture.Troubles} of {OverlayGate.TroublesMost}: {what} {ex}{(off ? " Off till the next start." : string.Empty)}");
        if(off) Chat.Print($"[Slappy & Grabby] Smoke, fireworks and hand previews are off until the next start because they couldn't be drawn: {why} You can turn them back on in Slappy's window.");
    }

    /// <summary>That's off since a crash: said here, so what the crash note has of it needs no lines of its own.</summary>
    internal bool OffAfterCrash => picture.AfterCrash && mainConfig.DrawInPicture;

    /// <summary>(Slappy's window, the settings) that it's off, till when, and a button to have it on now. Why: on hovering.</summary>
    internal void PictureOffNotice(Action<string> tip) {
        if(picture.Off is not { } why || !mainConfig.DrawInPicture) return;
        var crashed = picture.AfterCrash;
        ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1f, 0.75f, 0.4f, 1f));
        ImGui.TextWrapped(crashed ? CrashedNote : TroubleNote);
        ImGui.PopStyleColor();
        if(ImGui.IsItemHovered()) tip(crashed && CrashNote.Now is { Closed.Length: > 0 } crash ? $"{crash.Closed}\n\nTell this if you report a crash." : $"Why: {why}");
        if(ImGui.Button("Turn on now##picture")) {
            Log.Information("[overlay] tried again");
            picture.TryAgain();
            if(crashed && CrashNote.Now is { } told) told.Closed = string.Empty;   // (read, or not wanted)
        }
        if(ImGui.IsItemHovered()) tip("If it goes wrong again, turn off \"Draw in the game's picture\" in the Grab settings.");
        ImGui.Spacing();
    }
    private const string CrashedNote = "Smoke, fireworks and hand previews are off because of a crash. They'll be back the next time you open the game.",
        TroubleNote = "Smoke, fireworks and hand previews couldn't be drawn. They'll be back the next time you open the game.";

    /// <summary>The drawing in place, or put there. False: not for that, not now - or it's gone wrong, and that's been said.</summary>
    internal bool GhostHostReady(long now, PictureFor who) {
        if(picture.TakeProblem() is { } problem) { GhostTrouble(problem, now, problem == NativeGhostFrame.GhostNoSmoothing, sent: problem == NativeGhostFrame.GhostNoSmoothing ? problem : "an error while drawing."); return false; }
        if(picture.Ask(who, loaded(), mainConfig.DrawInPicture, PreviewsOn, now) != OverlayGate.Answer.Yes) return false;
        if(overlay.Up) return true;
        try {
            if(overlay.Start()) { Log.Information($"[overlay] drawing hooks made, for: {who}"); return true; }
            picture.RestTill(now + 1000);   // (the game's own not ready yet)
        } catch(Exception ex) { GhostTrouble("failed to initialize renderer", now, ex: ex); }
        return false;
    }

    /// <summary>That's the ghost there from now on, with the camera it's seen through.</summary>
    internal void ShowGhost(OverlayLayer layer, NativeGhostGeometry geometry, Vector3 anchor, Vector4 tint, long now, bool atOnce = false) {
        if(CameraPosition(out var eye)) overlay.Show(layer, new NativeGhostFrame(geometry, anchor, tint, now, OverlayView(), eye, atOnce));
        else overlay.Hide(layer);
    }

    internal bool NativeGhostTimedOut(long now, long lastDraw) {
        // Allow hook warmup, then stop preparing meshes if the game never draws one.
        if(now - lastDraw < 150) nativeGhostWaitingSince = 0;
        else if(nativeGhostWaitingSince == 0) nativeGhostWaitingSince = now;
        return nativeGhostWaitingSince != 0 && now - nativeGhostWaitingSince >= 500;
    }
}

internal sealed partial class HandPreview {
    private NativeGhostGeometry? nativeGhostGeometry;
    private Task<NativeGhostGeometry?>? nativeGhostWork;
    private HandPreviewResult? nativeGhostQueued;
    private int nativeGhostQueuedGeneration;
    private int nativeGhostGeneration;
    private readonly GhostMesh nativePosed = new();
    private readonly GhostScratch nativeScratch = new();
    private readonly GhostKept nativeKept = new("hand's ghost");   // (the worker's, both: the mesh as it stays on the card)
    private GhostSkinMesh? nativePlainMesh;

    // (nobody wants it any more, or it's off. The hooks stay, once made: taking them off and on again crashed)
    internal void DropUnusedNativeGhost() {
        if(!overlay.Up || ghostPicture.PictureOn && (ghostPicture.PreviewsOn || overlay.Wanted)) return;
        ghostPicture.HideNativeGhost();
        overlay.Hide(OverlayLayer.Handle);
        nativeGhostGeometry = null;
        nativeGhostQueued = null;
        picture.RestTill(0);
    }

    private void DrawNativeGhost(HandPreviewResult pose, long now) {
        if(!ghostPicture.GhostHostReady(now, PictureFor.Preview)) return;
        if(nativeGhostWork is { IsCompleted: true } completed) {
            nativeGhostWork = null;
            if(completed.IsCanceled) return;   // (unloading)
            try {
                if(completed.GetAwaiter().GetResult() is { } geometry && geometry.Generation == nativeGhostGeneration)
                    nativeGhostGeometry = geometry;
            } catch(Exception ex) {
                ghostPicture.GhostTrouble("failed to prepare hand mesh", now, ex: ex);
                return;
            }
        }
        var generation = nativeGhostGeneration;
        var current = nativeGhostGeometry;
        if(nativeGhostWork == null && (!ReferenceEquals(nativeGhostQueued, pose) || nativeGhostQueuedGeneration != generation)) {
            nativeGhostQueued = pose;
            nativeGhostQueuedGeneration = generation;
            nativeGhostWork = Background.Run("hand's ghost", _ => PrepareNativeGhost(pose, generation, current));
            previewMeshes.Preparing(pose.Mesh, nativeGhostWork);
        }
        if(current == null || current.Generation != generation || now - current.At > GhostKeptFor) {
            ghostPicture.HideNativeGhost();
            return;
        }
        if(now - overlay.LastDraw < 150) picture.Drawn();
        // (the moment to draw it came, but there was nothing to see - off the screen: no trouble)
        if(ghostPicture.NativeGhostTimedOut(now, Math.Max(overlay.LastDraw, overlay.LastReached))) {
            ghostPicture.GhostTrouble("the render pass was never reached (another overlay may be interfering).", now);
            return;
        }
        ghostPicture.ShowGhost(OverlayLayer.Preview, current, handPreviewAnchor, PreviewTint(current.OutOfReach, now), now);
    }

    /// <summary>The ghost for the card to pose itself: only its bones worked out here. Null: it can't (no skin read - the
    /// plain shapes - or too many bones); the processor poses it then.</summary>
    private NativeGhostGeometry? PrepareSkinnedGhost(HandPreviewResult pose, int generation, NativeGhostGeometry? previous) {
        var skins = pose.Mesh.Skins;
        if(skins.Count == 0 || !pose.Mesh.Indices.IsEmpty) return null;
        if(nativeKept.Here(skins) is not { } mesh || !GhostSkinBonesOf(mesh, skins, pose.Anchor, out var bones)) return null;
        return GhostPosed(pose, generation, previous, mesh, bones);
    }

    // (the same pose again: the same bones handed over, nothing's sent for it)
    private static NativeGhostGeometry GhostPosed(HandPreviewResult pose, int generation, NativeGhostGeometry? previous, GhostSkinMesh mesh, Matrix4x4[] bones) {
        var skin = previous != null && previous.Generation == generation && ReferenceEquals(previous.Skin.Mesh, mesh) && previous.Skin.Bones.AsSpan().SequenceEqual(bones)
            ? previous.Skin : new GhostSkinPose(mesh, bones);
        return new NativeGhostGeometry(generation, skin, pose.Request.At, pose.OutOfReach);
    }

    private NativeGhostGeometry? PrepareNativeGhost(HandPreviewResult pose, int generation, NativeGhostGeometry? previous) {
        if(PrepareSkinnedGhost(pose, generation, previous) is { } skinned) return skinned;
        var mesh = nativePosed;
        mesh.CopyTrianglesFrom(pose.Mesh);
        var skins = pose.Mesh.Skins;
        for(var i = 0; i < skins.Count; i++) SkinGhostHand(mesh, skins[i], nativeScratch);
        if(mesh.Indices.IsEmpty) return null;
        nativePlainMesh = PlainGhost(mesh, pose.Anchor, nativePlainMesh, out var bones);
        return GhostPosed(pose, generation, previous, nativePlainMesh, bones);
    }

    /// <summary>A shape there are no bones for (the plain tubes, a hand whose skin can't be read), for the card all the same: every four
    /// of its points on a bone of their own - a corner and the ends of its three edges, wherever those are. So the mesh stays there, and
    /// each pose is only bones, eased into as any. Too many points for that: on one bone, made anew each time.</summary>
    private static unsafe GhostSkinMesh PlainGhost(GhostMesh mesh, Vector3 anchor, GhostSkinMesh? had, out Matrix4x4[] bones) {
        var points = mesh.Vertices;
        var whole = points.Length > GhostSkinBones * 4;
        bones = new Matrix4x4[whole ? 1 : (points.Length + 3) / 4];
        if(whole) bones[0] = Matrix4x4.Identity;
        else for(var b = 0; b < bones.Length; b++) {
            var first = points[b * 4].At - anchor;
            Vector3 Edge(ReadOnlySpan<GhostVertex> all, int n) => b * 4 + n < all.Length ? all[b * 4 + n].At - anchor - first : Vector3.Zero;
            Vector3 x = Edge(points, 1), y = Edge(points, 2), z = Edge(points, 3);
            bones[b] = new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, first.X, first.Y, first.Z, 1);
        }
        if(!whole && had != null && had.Vertices.Length == points.Length && had.Bones.Length == bones.Length && mesh.Indices.SequenceEqual(had.Indices)) return had;
        var made = new GhostSkinVertex[points.Length];
        for(var i = 0; i < made.Length; i++) {
            made[i].RestA = whole ? points[i].At - anchor : (i % 4) switch { 0 => Vector3.Zero, 1 => Vector3.UnitX, 2 => Vector3.UnitY, _ => Vector3.UnitZ };
            made[i].BonesA[0] = (byte)(whole ? 0 : i / 4);
            made[i].WeightsA[0] = 1;
            made[i].Opacity = points[i].Opacity;
        }
        return new GhostSkinMesh { Bones = new (int, string, Matrix4x4)[bones.Length], Vertices = made, Indices = mesh.Indices.ToArray() };
    }
}
