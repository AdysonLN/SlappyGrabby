using System;
using System.Diagnostics;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using FFXIVClientStructs.FFXIV.Client.Graphics.Kernel;
using TerraFX.Interop.DirectX;

namespace GrabbySlappy;

public sealed partial class Plugin {
    private const int GhostTextureSize = 256;
    private const uint GhostWhite = 0xFFFFFFu;   // tinted as it is drawn
    private uint[] ghostPixels = Array.Empty<uint>();
    private float[] ghostDepth = Array.Empty<float>();
    private (Vector2 At, float Depth, float Opacity)[] ghostProjected = Array.Empty<(Vector2, float, float)>();
    private sealed record GhostImage(int Generation, int Width, int Height, Vector2 Origin, Vector2 Size,
        Vector2 Anchor, float Depth, HandPreviewResult Pose, ScreenProjection Projection, bool Settled);
    private Task<GhostImage?>? ghostImageWork;
    private IDalamudTextureWrap? ghostTexture;
    private GhostImage? ghostImage;
    private int ghostImageGeneration;
    private long ghostImageTime;
    private long ghostImageErrorAt;

    // only the worker touches these buffers, with one job at a time
    private readonly GhostMesh ghostPosed = new();
    private HandPreviewResult? ghostPose;
    private int ghostPoseGeneration;
    private (Vector3 At, Vector3 Velocity)[] ghostMotion = Array.Empty<(Vector3, Vector3)>();

    private void DiscardGhostImage() {
        ghostImage = null;
        ghostImageTime = 0;
        ghostImageGeneration++;
    }

    private void DrawGhostImage(ImDrawListPtr draw, HandPreviewResult pose, long now) {
        using var time = Time("preview: image UI");
        if(!ScreenProjection.TryGet(out var projection) ||
           !projection.TryProject(handPreviewAnchor, out var anchor, out var depth)) return;

        if(ghostImageWork is { IsCompleted: true } completed) {
            ghostImageWork = null;
            try {
                if(completed.GetAwaiter().GetResult() is not { } finished) ghostImage = null;
                else if(finished.Generation == ghostImageGeneration && UploadGhostImage(finished.Width, finished.Height))
                    ghostImage = finished;
            } catch(Exception ex) {
                if(now - ghostImageErrorAt > 5000) {
                    ghostImageErrorAt = now;
                    Log.Warning(ex, "[hands] couldn't draw the preview image");
                }
            }
        }

        // skip settled frames, and use the latest pose when the previous image is done
        var moving = ghostImage is not { Settled: true } || !ReferenceEquals(ghostImage.Pose, pose) ||
            Vector2.DistanceSquared(ghostImage.Anchor, anchor) > 4f ||
            MathF.Abs(ghostImage.Depth - depth) > 0.01f * depth;
        if(ghostImageWork == null && (moving || ghostImage?.Projection != projection)) {
            var stamp = Stopwatch.GetTimestamp();
            var elapsed = (float)Stopwatch.GetElapsedTime(ghostImageTime, stamp).TotalSeconds;
            // The UI still moves the image every frame. Only rasterization is throttled.
            if(ghostImageTime == 0 || elapsed >= 1f / (moving ? 30f : 20f)) {
                ghostImageTime = stamp;
                var dt = ghostImage is { Settled: true } ? MathF.Min(elapsed, 1f / 30f) : elapsed;
                var generation = ghostImageGeneration;
                var centre = handPreviewAnchor;
                ghostImageWork = Task.Run(() => RasterGhostImage(pose, projection, generation, centre, anchor, depth, Math.Clamp(dt, 0f, 0.05f)));
            }
        }

        if(ghostImage is not { } image || ghostTexture == null) return;
        var zoom = Math.Clamp(depth / image.Depth, 0.5f, 2f);
        var origin = anchor + (image.Origin - image.Anchor) * zoom;
        var uvMin = new Vector2(0.5f / GhostTextureSize);
        var uvMax = (new Vector2(image.Width, image.Height) - new Vector2(0.5f)) / GhostTextureSize;
        draw.AddImage(ghostTexture.Handle, origin, origin + image.Size * zoom, uvMin, uvMax,
            ImGui.GetColorU32(PreviewTint(image.Pose.OutOfReach, now)));
    }

    private GhostImage? RasterGhostImage(HandPreviewResult pose, ScreenProjection projection, int generation,
        Vector3 centre, Vector2 anchor, float anchorDepth, float dt) {
        var reset = generation != ghostPoseGeneration || ghostPose?.SkinRead != pose.SkinRead;
        if(!ReferenceEquals(ghostPose, pose)) {
            var previousCount = ghostPosed.Vertices.Count;
            ghostPosed.Vertices.Clear();
            ghostPosed.Indices.Clear();
            ghostPosed.Vertices.AddRange(pose.Mesh.Vertices);
            ghostPosed.Indices.AddRange(pose.Mesh.Indices);
            foreach(var skin in pose.Mesh.Skins) SkinGhostHand(ghostPosed, skin, overlayScratch);
            reset |= previousCount != ghostPosed.Vertices.Count;
            ghostPose = pose;
        }
        ghostPoseGeneration = generation;
        var vertices = ghostPosed.Vertices;
        var indices = ghostPosed.Indices;
        if(ghostProjected.Length < vertices.Count) {
            ghostProjected = new (Vector2, float, float)[vertices.Count];
            ghostMotion = new (Vector3, Vector3)[vertices.Count];
        }
        var min = new Vector2(float.PositiveInfinity);
        var max = new Vector2(float.NegativeInfinity);
        var settled = true;
        // smooth the finger pose relative to the palm so following the cursor adds no extra lag
        const float response = 28f;
        var decay = MathF.Exp(-response * dt);
        for(var i = 0; i < vertices.Count; i++) {
            var vertex = vertices[i];
            var goal = vertex.At - pose.Anchor;
            ref var motion = ref ghostMotion[i];
            if(reset) motion = (goal, Vector3.Zero);
            else {
                Glide(ref motion.At, ref motion.Velocity, goal, dt, response, decay);
                if(Vector3.DistanceSquared(motion.At, goal) < 1e-8f && motion.Velocity.LengthSquared() < 4e-6f)
                    motion = (goal, Vector3.Zero);
                else settled = false;
            }
            if(!projection.TryProject(centre + motion.At, out var at, out var depth)) depth = 0f;
            else { min = Vector2.Min(min, at); max = Vector2.Max(max, at); }
            ghostProjected[i] = (at, depth, vertex.Opacity);
        }
        min = Vector2.Max(min - Vector2.One, projection.Origin);
        max = Vector2.Min(max + Vector2.One, projection.Origin + 2f * projection.HalfSize);
        var size = max - min;
        if(!(size.X > 0f && size.Y > 0f)) return null;
        var scale = MathF.Min(1.25f, (GhostTextureSize - 2f) / MathF.Max(size.X, size.Y));
        var width = Math.Min(GhostTextureSize, (int)MathF.Ceiling(size.X * scale) + 2);
        var height = Math.Min(GhostTextureSize, (int)MathF.Ceiling(size.Y * scale) + 2);
        var origin = min - Vector2.One / scale;
        if(ghostDepth.Length == 0) {
            ghostPixels = new uint[GhostTextureSize * GhostTextureSize];
            ghostDepth = new float[GhostTextureSize * GhostTextureSize];
        }
        Array.Clear(ghostDepth, 0, width * height);
        // keep the same RGB in transparent pixels so linear filtering doesn't leave a dark seam
        Array.Fill(ghostPixels, GhostWhite, 0, width * height);

        for(var i = 0; i < indices.Count; i += 3) {
            var va = ghostProjected[indices[i]];
            var vb = ghostProjected[indices[i + 1]];
            var vc = ghostProjected[indices[i + 2]];
            if(va.Depth <= 0f || vb.Depth <= 0f || vc.Depth <= 0f) continue;
            var a = (va.At - origin) * scale;
            var b = (vb.At - origin) * scale;
            var c = (vc.At - origin) * scale;
            var area = Cross(b - a, c - a);
            if(MathF.Abs(area) < 0.0001f) continue;

            // only test pixel centres the triangle can reach
            var lo = Vector2.Min(a, Vector2.Min(b, c));
            var hi = Vector2.Max(a, Vector2.Max(b, c));
            var margin = (hi - lo) * 0.0002f;
            var x0 = (int)Math.Clamp(MathF.Ceiling(lo.X - margin.X - 0.5f), 1f, width - 2f);
            var y0 = (int)Math.Clamp(MathF.Ceiling(lo.Y - margin.Y - 0.5f), 1f, height - 2f);
            var x1 = (int)Math.Clamp(MathF.Floor(hi.X + margin.X - 0.5f), 1f, width - 2f);
            var y1 = (int)Math.Clamp(MathF.Floor(hi.Y + margin.Y - 0.5f), 1f, height - 2f);
            if(x1 < x0 || y1 < y0) continue;
            var invArea = 1f / area;
            var acrossB = (c.Y - a.Y) * invArea;
            var acrossC = (a.Y - b.Y) * invArea;
            var downB = (a.X - c.X) * invArea;
            var downC = (b.X - a.X) * invArea;
            var sample = new Vector2(x0 + 0.5f, y0 + 0.5f) - a;
            var rowB = sample.X * acrossB + sample.Y * downB;
            var rowC = sample.X * acrossC + sample.Y * downC;
            for(var y = y0; y <= y1; y++, rowB += downB, rowC += downC) {
                var wb = rowB;
                var wc = rowC;
                var pixel = y * width + x0;
                for(var x = x0; x <= x1; x++, pixel++, wb += acrossB, wc += acrossC) {
                    var wa = 1f - wb - wc;
                    if(wa < -0.0001f || wb < -0.0001f || wc < -0.0001f) continue;
                    var da = va.Depth * wa;
                    var db = vb.Depth * wb;
                    var dc = vc.Depth * wc;
                    var depth = da + db + dc;
                    if(depth <= ghostDepth[pixel]) continue;
                    ghostDepth[pixel] = depth;
                    var opacity = (va.Opacity * da + vb.Opacity * db + vc.Opacity * dc) / depth;
                    ghostPixels[pixel] = GhostWhite | (uint)(Math.Clamp(opacity, 0f, 1f) * 255f + 0.5f) << 24;
                }
            }
        }

        return new GhostImage(generation, width, height, origin, new Vector2(width, height) / scale,
            anchor, anchorDepth, pose, projection, settled);
    }

    private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;

    private unsafe bool UploadGhostImage(int width, int height) {
        var device = Device.Instance();
        if(device == null || device->D3D11DeviceContext == null) return false;
        var context = (ID3D11DeviceContext*)device->D3D11DeviceContext;
        ghostTexture ??= Textures.CreateEmpty(RawImageSpecification.Rgba32(GhostTextureSize, GhostTextureSize),
            cpuRead: false, cpuWrite: true, debugName: "Slappy hand preview");
        var view = (ID3D11ShaderResourceView*)ghostTexture.Handle.Handle;
        ID3D11Resource* resource = null;
        view->GetResource(&resource);
        if(resource == null) return false;
        try {
            D3D11_MAPPED_SUBRESOURCE mapped;
            if(context->Map(resource, 0, D3D11_MAP.D3D11_MAP_WRITE_DISCARD, 0, &mapped).FAILED) return false;
            try {
                for(var y = 0; y < height; y++) {
                    var row = new Span<uint>((byte*)mapped.pData + y * mapped.RowPitch, width);
                    ghostPixels.AsSpan(y * width, width).CopyTo(row);
                }
            } finally { context->Unmap(resource, 0); }
        } finally { resource->Release(); }
        return true;
    }
}
