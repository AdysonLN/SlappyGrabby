using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using Ape;
using Ape.Game;
using GameCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using GameControl = FFXIVClientStructs.FFXIV.Client.Game.Control.Control;
using GameDevice = FFXIVClientStructs.FFXIV.Client.Graphics.Kernel.Device;
using static GrabbySlappy.BodyProjection;

namespace GrabbySlappy;

internal sealed class BodyAims(Settings config, HoleSpots holeSpots, SpotShifts spotShifts, OpenMouths openMouths, MeasuredSpots measuredSpots) {
    internal bool Measured => config.MeasuredSpots;

    internal DpsHole For(nint who, int which) => holeSpots.For(who, which);

    internal (Vector3? At, bool Usual) Other(nint who, int which, DpsHole hole) {
        var shift = spotShifts.Hole(who, which);
        var other = shift != Vector3.Zero && holeSpots.World(who, which, hole, out var at, out _) ? at - shift : MeasuredAim(who, which, hole);
        return (other, shift != Vector3.Zero);
    }

    /// <summary>Where DPS would aim (world) if a spot moved by hand were left to the measuring. Null: not moved, or not measured.</summary>
    private Vector3? MeasuredAim(nint who, int which, DpsHole hole) =>
        which is 0 or 1 && !MeasuredSpots.LeftAlone(hole, which) && MeasuredOpeningAt(who, which, out _) && holeSpots.World(who, which, dpsDefaults[which], out var at, out _) ? at : null;

    /// <summary>What a spot DPS aims for on someone goes by.</summary>
    internal string Note(nint who, int which) {
        var hole = holeSpots.For(who, which);
        if(!holeSpots.World(who, which, hole, out var aim, out _)) return "not found right now";
        if(which == 2) return MeasuredMouth(who) != null ? "middle of the lips, measured" : openMouths.Middle(who, out _) ? "middle of the lips" : "usual spot";
        if(which == DpsTits) return "between the breasts";
        if(!MeasuredSpots.LeftAlone(hole, which))
            return MeasuredAim(who, which, hole) is { } at ? $"where it was put by hand, {Vector3.Distance(at, aim) * 100:0.0} cm from the measured spot" : "where it was put by hand";
        if(!config.MeasuredSpots) return "usual spot (Fit to each body is off)";
        return MeasuredAsk(who)?.Openings[which] == null ? "usual spot (not measured)" :
            $"measured, {spotShifts.Hole(who, which).Length() * 100:0.0} cm from the usual spot{(measuredSpots.Canal(who, which, hole, out _) ? ", the middle along its canal" : string.Empty)}";
    }
}

// /slappy test body: a character's body as APE reads it, drawn over the game in colours (again, or its window closed:
// off) - to see that the surface sits on the drawn body, and that its layers (skin, cloth, hair...) and regions are
// labelled right - and where DPS aims on it, worked out by what bends a shaft there (HoleSpots.World). Yours or your
// target's. Off, there's nothing of it: the reader and all it read are let go of.
internal sealed class BodyView(BodyAims aims, DpsPick dpsPick, Func<bool> worldSteady) {
    private Display? display;

    internal void Toggle() {
        display = display == null ? new Display(aims, dpsPick, worldSteady) : null;
        Chat.Print(display != null ? "[Slappy & Grabby] body view on - /slappy test body again: off" : "[Slappy & Grabby] body view off");
    }

    /// <summary>(Every frame, UI) the body view's window and the body - one that fails turns itself off.</summary>
    internal void Draw() {
        if(display == null) return;
        try {
            if(!display.Draw()) display = null;
        } catch(Exception ex) {
            display = null;
            Log.Error(ex, "Slappy & Grabby body view failed.");
            Chat.Print($"[Slappy & Grabby] body view off - it failed: {ex.Message}");
        }
    }

    private sealed unsafe class Display(BodyAims aims, DpsPick dpsPick, Func<bool> worldSteady) {
        private const int BlockVertices = 60000; // (ImGui's indices are 16 bits: a block of triangles uses at most this many vertices)

        private static readonly int[] DpsAims = { 0, 1, 2, DpsTits };
        private static readonly string[] LayerNames = Enum.GetNames<Cover>();
        private static readonly string[] LayerToggles = Array.ConvertAll(LayerNames, n => n + "##bodylayer");
        private static readonly string[] LayerOnly = Array.ConvertAll(LayerNames, n => "Only##bodylayer" + n);
        // (by the race's code: 0101, 0201... - a man's, then a woman's)
        private static readonly string[] Races = {
            "Midlander", "Highlander", "Elezen", "Miqo'te", "Roegadyn", "Lalafell", "Au Ra", "Hrothgar", "Viera",
        };

        private readonly BodyProjection projection = new(worldSteady, LayerNames.Length);

        // what's picked in the window
        private bool ofTarget, byRegion, showHands = true, showShape = true, showAims = true;
        private float opacity = 0.6f;
        private readonly bool[] hidden = new bool[LayerNames.Length];
        private bool repaint;

        private int[] blockOf = Array.Empty<int>(), placeInBlock = Array.Empty<int>();   // per vertex: the last block it was in, and where
        private readonly int[] blockVerts = new int[BlockVertices];
        private int block;
        private double drawMs;

        /// <summary>The window and the body, this frame. False: the window's been closed.</summary>
        internal bool Draw() {
            var frame = projection.Read(ofTarget);
            if(frame.Taken) {
                var count = projection.VertexCount;
                blockOf = new int[count];
                placeInBlock = new int[count];
                block = 0;
                Paint();
            }
            var open = Window(frame);
            if(!frame.Good) return open;
            if(repaint) Paint();
            var start = Stopwatch.GetTimestamp();
            projection.Project(opacity, ImGuiHelpers.MainViewport.Pos);
            Fill(ImGui.GetBackgroundDrawList());
            var hands = projection.Hands;
            var shape = projection.Shape;
            var parts = projection.Parts;
            if(showHands && hands is { IsCompletedSuccessfully: true })
                foreach(var hand in hands.Result) if(hand != null) Hand(ImGui.GetBackgroundDrawList(), hand);
            if(showShape && shape is { IsCompletedSuccessfully: true }) Measures(ImGui.GetBackgroundDrawList(), shape.Result.Shape, frame.Guarded);
            if(showShape && parts is { IsCompletedSuccessfully: true }) Measures(ImGui.GetBackgroundDrawList(), parts.Result.Parts);
            if(showAims && !frame.Guarded) {
                if(aims.Measured && parts is { IsCompletedSuccessfully: true }) Tube(ImGui.GetBackgroundDrawList(), parts.Result.Parts.Shaft, Packed(0xFF80B0, 255, 255));
                DrawDpsAims(ImGui.GetBackgroundDrawList(), frame.Who);
            }
            // (evened out, to be readable)
            drawMs += (Stopwatch.GetElapsedTime(start).TotalMilliseconds - drawMs) * 0.1;
            return open;
        }

        private void Paint() {
            projection.Paint(byRegion, hidden);
            repaint = false;
        }

        // ---------------------------------------------------------------- the window

        private bool Window(Reading frame) {
            var open = true;
            ImGui.SetNextWindowSize(new Vector2(400, 620) * UiScale, ImGuiCond.FirstUseEver);
            try {
                if(!ImGui.Begin("Body view###GrabbySlappyBodyView", ref open, ImGuiWindowFlags.NoFocusOnAppearing)) return open;
                if(ImGui.RadioButton("You##bodywho", !ofTarget)) ofTarget = false;
                ImGui.SameLine();
                if(ImGui.RadioButton("Your target##bodywho", ofTarget)) ofTarget = true;
                if(ImGui.RadioButton("Layers##bodycolours", !byRegion)) { byRegion = false; repaint = true; }
                ImGui.SameLine();
                if(ImGui.RadioButton("Regions##bodycolours", byRegion)) { byRegion = true; repaint = true; }
                UiToggle("Hands as the arm measures them##body", ref showHands);
                UiToggle("Body as measured##body", ref showShape);
                UiToggle("Where DPS aims##body", ref showAims);
                ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X * 0.55f);
                ImGui.SliderFloat("Opacity##body", ref opacity, 0.05f, 1f, "%.2f");
                ImGui.Separator();

                if(frame.Failure is { } failure) {
                    ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1f, 0.45f, 0.4f, 1f));
                    ImGui.TextWrapped(failure);
                    ImGui.PopStyleColor();
                }
                if(frame.ReadingBody) ImGui.Text("Reading the body");
                if(!frame.Good) {
                    if(!frame.ReadingBody && frame.Failure == null) ImGui.TextWrapped(frame.Missing);
                    return open;
                }
                if(showAims && !frame.Guarded) {
                    ImGui.Text("Where DPS aims");
                    foreach(var which in DpsAims) { ImGui.Bullet(); ImGui.TextWrapped($"{DpsNames[which]}: {aims.Note(frame.Who, which)}"); }
                    ImGui.TextWrapped("One put by hand stays there. To go by the measured spot, press Clear for it in Settings, DPS, DPS configurations.");
                    if(!ofTarget && MeasuredNote is { Length: > 0 } note) { ImGui.PushTextWrapPos(); ImGui.TextDisabled(note); ImGui.PopTextWrapPos(); }
                    ImGui.Separator();
                }
                Numbers(frame.Race);
                var hands = projection.Hands;
                var shape = projection.Shape;
                var parts = projection.Parts;
                if(hands is { IsFaulted: true }) ImGui.TextWrapped($"The hands couldn't be measured: {hands.Exception?.InnerException?.Message}");
                if(shape is { IsFaulted: true }) ImGui.TextWrapped($"The body couldn't be measured: {shape.Exception?.InnerException?.Message}");
                if(showShape && shape is { IsCompletedSuccessfully: true }) {
                    ImGui.Separator();
                    foreach(var line in shape.Result.Lines) ImGui.Text(line);
                    if(!frame.Guarded) foreach(var line in shape.Result.BallLines) ImGui.Text(line);
                    var missed = shape.Result.Shape.Missing;
                    if(missed.Length > 0) ImGui.Text("Not measured");
                    foreach(var why in missed) { ImGui.Bullet(); ImGui.TextWrapped(why); }
                }
                if(parts is { IsFaulted: true }) ImGui.TextWrapped($"The body's parts couldn't be measured: {parts.Exception?.InnerException?.Message}");
                if(showShape && parts is { IsCompletedSuccessfully: true }) {
                    ImGui.Separator();
                    foreach(var line in parts.Result.Lines) ImGui.Text(line);
                    if(!frame.Guarded) {
                        foreach(var line in parts.Result.GuardedLines) ImGui.Text(line);
                        var missed = parts.Result.Parts.Missing;
                        if(missed.Length > 0) ImGui.Text("Not measured of its parts");
                        foreach(var why in missed) { ImGui.Bullet(); ImGui.TextWrapped(why); }
                    }
                }
                ImGui.Separator();
                repaint |= Legend();
                ImGui.Separator();
                var problems = projection.Problems;
                ImGui.Text(problems.Length == 0 ? "No problems reading it" : "Problems reading it");
                foreach(var problem in problems) { ImGui.Bullet(); ImGui.TextWrapped(problem); }
                return open;
            } finally { ImGui.End(); }
        }

        private void Numbers(ushort race) {
            var code = race / 100;
            if(code >= 1 && code <= Races.Length * 2) ImGui.Text($"Race {race:0000}: {Races[(code - 1) / 2]}, {((code & 1) != 0 ? "man" : "woman")}");
            else ImGui.Text($"Race {race:0000}");
            ImGui.Text(projection.BodyLine);
            ImGui.Text(projection.SurfaceLine);
            var times = projection.Times;
            ImGui.Text($"Each frame: pose {times.Pose:0.00} ms, drawing {drawMs:0.00} ms");
            ImGui.Text($"Last read: copy {times.Copy:0.0} ms, read {times.Read:0.0} ms, surface {times.Surface:0.0} ms");
        }

        /// <summary>The layers, each to be shown or not, and the regions if they are what's coloured. True: a choice changed.</summary>
        private bool Legend() {
            var changed = false;
            if(ImGui.SmallButton("Show all layers##body")) { Array.Clear(hidden); changed = true; }
            for(var i = 0; i < LayerNames.Length; i++) {
                if(projection.LayerCounts[i] == 0) continue;
                if(!byRegion) { Swatch(LayerColour(i)); ImGui.SameLine(); }
                var on = !hidden[i];
                if(UiToggle(LayerToggles[i], ref on)) { hidden[i] = !on; changed = true; }
                ImGui.SameLine();
                if(ImGui.SmallButton(LayerOnly[i])) { Array.Fill(hidden, true); hidden[i] = false; changed = true; }
                ImGui.SameLine();
                ImGui.TextDisabled($"{projection.LayerCounts[i]} triangles");
            }
            if(!byRegion) return changed;
            ImGui.Separator();
            for(var i = 0; i < projection.RegionCounts.Length; i++) {
                if(projection.RegionCounts[i] == 0) continue;
                Swatch(RegionColour(i));
                ImGui.SameLine();
                ImGui.Text(RegionName(i));
                ImGui.SameLine();
                ImGui.TextDisabled($"{projection.RegionCounts[i]} triangles");
            }
            return changed;
        }

        private static void Swatch(uint rgb) {
            var top = ImGui.GetCursorScreenPos();
            var size = ImGui.GetFrameHeight();
            ImGui.Dummy(new Vector2(size, size));
            ImGui.GetWindowDrawList().AddRectFilled(top + new Vector2(size * 0.15f), top + new Vector2(size * 0.85f), Packed(rgb, 255, 255));
        }

        /// <summary>The spots DPS aims for on someone, as it would right now - and, a grey ring, the usual spot of one that's measured,
        /// or the measured spot of one that was moved by hand.</summary>
        private void DrawDpsAims(ImDrawListPtr list, nint who) {
            foreach(var which in DpsAims) {
                var hole = aims.For(who, which);
                dpsPick.DrawDpsMarker(list, who, which, hole);
                var (other, usual) = aims.Other(who, which, hole);
                if(other is not { } ring || !GameGui.WorldToScreen(ring, out var seen)) continue;
                list.AddCircle(seen, 5 * UiScale, 0xFFC0C0C0, 16, 2f);
                list.AddText(seen + new Vector2(8, 5) + new Vector2(1, 1), 0xE0000000, usual ? "usual" : "measured");
                list.AddText(seen + new Vector2(8, 5), 0xFFC0C0C0, usual ? "usual" : "measured");
            }
        }

        /// <summary>The triangles written straight into the draw list, their corners shared (AddTriangleFilled gives each its
        /// own and a soft edge: six vertices a triangle, and seams between them). ImGui's indices are 16 bits, so they go in
        /// blocks: reserving one that doesn't fit after what's there starts a new draw command, which counts from 0 again
        /// (its vertex offset - Dalamud's renderer has it).</summary>
        private void Fill(ImDrawListPtr list) {
            var drawn = projection.Drawn;
            var white = ImGui.GetFontTexUvWhitePixel();
            // (the font's own texture, as Add... functions take it: the list's is another, and its white is half transparent)
            list.PushTextureID(ImGui.GetFont().ContainerAtlas.Textures[0].TexID);
            for(var from = 0; from < drawn;) {
                block++;
                var verts = 0;
                var to = from;
                for(; to < drawn && verts + 3 <= BlockVertices; to++)
                    for(var k = 0; k < 3; k++) {
                        var v = projection.Vertex(to, k);
                        if(blockOf[v] == block) continue;
                        blockOf[v] = block;
                        placeInBlock[v] = verts;
                        blockVerts[verts++] = v;
                    }
                list.PrimReserve((to - from) * 3, verts);
                var raw = list.Handle;
                var first = raw->VtxCurrentIdx;
                var vertex = raw->VtxWritePtr;
                for(var i = 0; i < verts; i++) {
                    var v = blockVerts[i];
                    vertex[i].Pos = projection.Position(v);
                    vertex[i].Uv = white;
                    vertex[i].Col = projection.Colour(v);
                }
                var index = raw->IdxWritePtr;
                for(var i = from; i < to; i++)
                    for(var k = 0; k < 3; k++) *index++ = (ushort)(first + placeInBlock[projection.Vertex(i, k)]);
                raw->VtxWritePtr = vertex + verts;
                raw->IdxWritePtr = index;
                raw->VtxCurrentIdx = first + (uint)verts;
                from = to;
            }
            list.PopTextureID();
        }

        /// <summary>A measured hand over the body: each finger's two limbs in outline, a dot on its tip, and the palm's skin
        /// from its heel to the knuckles.</summary>
        private void Hand(ImDrawListPtr list, HandShape hand) {
            uint finger = Packed(0xFFE040, 255, 255), palm = Packed(0x40E0FF, 255, 255);
            var thick = 1.5f * UiScale;
            for(var i = 0; i < hand.AtRest.Length; i++) {
                var limb = hand.AtRest[i];
                var bone = hand.Bones[i];
                if(projection.OnScreen(limb.A, limb.RadiusA, bone, out var r) is not { } a || projection.OnScreen(limb.B, limb.RadiusB, bone, out var s) is not { } b) continue;
                list.AddCircle(a, r, finger, 24, thick);
                list.AddCircle(b, s, finger, 24, thick);
                var way = b - a;
                var length = way.Length();
                if(length > MathF.Abs(r - s) + 0.01f) {
                    way /= length;
                    var cos = (r - s) / length;
                    var aside = new Vector2(-way.Y, way.X) * MathF.Sqrt(1 - cos * cos);
                    list.AddLine(a + (way * cos + aside) * r, b + (way * cos + aside) * s, finger, thick);
                    list.AddLine(a + (way * cos - aside) * r, b + (way * cos - aside) * s, finger, thick);
                }
                if((i & 1) != 0 && projection.OnScreen(limb.B + SafeNormal(limb.B - limb.A, Vector3.Zero) * limb.RadiusB, 0, bone, out _) is { } tip)
                    list.AddCircleFilled(tip, 3 * UiScale, finger);
            }
            foreach(var (heel, knuckles) in hand.PalmAtRest) {
                if(projection.OnScreen(heel, 0, hand.HandBone, out _) is not { } a || projection.OnScreen(knuckles, 0, hand.HandBone, out _) is not { } b) continue;
                list.AddLine(a, b, palm, thick);
                list.AddCircleFilled(a, 3 * UiScale, palm);
                list.AddCircleFilled(b, 3 * UiScale, palm);
            }
        }

        /// <summary>The measured body over the drawn one: the cuts of the torso (its waist and hips in another colour) and the
        /// limbs as rings, a limb's joined by lines, the breasts and the butt as circles with a dot on their front, a dot on
        /// top of each shoulder.</summary>
        private void Measures(ImDrawListPtr list, BodyShape measured, bool guarded) {
            uint cuts = Packed(0xFFE040, 255, 255), special = Packed(0xFF5030, 255, 255), balls = Packed(0x40E0FF, 255, 255), shoulders = Packed(0xFFFFFF, 255, 255);
            foreach(var limb in measured.Limbs)
                for(var i = 0; i < limb.Cuts.Length; i++) {
                    var cut = limb.Cuts[i];
                    Ring(list, cut, cuts);
                    if(i == 0) continue;
                    var before = limb.Cuts[i - 1];
                    Line(list, projection.Shown(before.Front), projection.Shown(cut.Front), cuts);
                    Line(list, projection.Shown(before.Back), projection.Shown(cut.Back), cuts);
                    Line(list, projection.Shown(before.Left), projection.Shown(cut.Left), cuts);
                    Line(list, projection.Shown(before.Right), projection.Shown(cut.Right), cuts);
                }
            foreach(var cut in measured.Torso) if(cut != measured.Waist && cut != measured.Hips) Ring(list, cut, cuts);
            if(measured.Waist is { } waist) Ring(list, waist, special);
            if(measured.Hips is { } hips) Ring(list, hips, special);
            for(var side = 0; side < 2; side++) {
                if(!guarded) {
                    Ball(list, measured.Breast(side == 0), balls);
                    Ball(list, measured.Butt(side == 0), balls);
                }
                if(measured.Shoulder(side == 0) is { } shoulder) Dot(list, projection.Shown(shoulder), shoulders);
            }
        }

        /// <summary>The measured parts over the drawn ones: the tail and the ears as rings on their middle line, the lips' spots
        /// as dots. (The openings and the shaft: with where DPS aims.)</summary>
        private void Measures(ImDrawListPtr list, BodyParts measured) {
            uint tubes = Packed(0x70FF70, 255, 255), lips = Packed(0xFF5030, 255, 255);
            Tube(list, measured.Tail, tubes);
            Tube(list, measured.Ear(true), tubes);
            Tube(list, measured.Ear(false), tubes);
            if(measured.Lips is not { } mouth) return;
            Dot(list, projection.Shown(mouth.Upper), lips);
            Dot(list, projection.Shown(mouth.Lower), lips);
            Dot(list, projection.Shown(mouth.LeftCorner), lips);
            Dot(list, projection.Shown(mouth.RightCorner), lips);
            Dot(list, projection.Shown(mouth.Middle), lips);
        }

        /// <summary>A tube: each ring square to the way from the middle before it to the one after, a line through the middles
        /// and a dot on its tip.</summary>
        private void Tube(ImDrawListPtr list, BodyTube? tube, uint colour) {
            if(tube == null) return;
            const int Steps = 24;
            var rings = tube.Rings;
            var tip = projection.Shown(tube.Tip);
            for(var i = 0; i < rings.Length; i++) {
                var (at, radius) = projection.Shown(rings[i]);
                var next = i + 1 < rings.Length ? projection.Shown(rings[i + 1]).At : tip;
                Line(list, at, next, colour);
                var way = SafeNormal(next - (i > 0 ? projection.Shown(rings[i - 1]).At : at), Vector3.UnitY);
                var aside = Vector3.Normalize(Vector3.Cross(way, MathF.Abs(way.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
                var across = Vector3.Cross(way, aside);
                var last = at + aside * radius;
                for(var step = 1; step <= Steps; step++) {
                    var (sin, cos) = MathF.SinCos(step * MathF.Tau / Steps);
                    var on = at + (aside * cos + across * sin) * radius;
                    Line(list, last, on, colour);
                    last = on;
                }
            }
            Dot(list, tip, colour);
        }

        /// <summary>A cut's ring through its four spots, with no corner at them: past each it goes the way from the spot before
        /// it to the one after (on a round cut: a circle). Between the spots it's only a guess at the skin.</summary>
        private void Ring(ImDrawListPtr list, BodyCut cut, uint colour) {
            const int Steps = 6;
            const float Round = 0.8284f;   // (how fast past a spot: this much of the way between its neighbours makes four spots of a circle one)
            Span<Vector3> spots = stackalloc[] { projection.Shown(cut.Front), projection.Shown(cut.Left), projection.Shown(cut.Back), projection.Shown(cut.Right) };
            var last = spots[0];
            for(var quarter = 0; quarter < 4; quarter++) {
                Vector3 from = spots[quarter], to = spots[(quarter + 1) % 4];
                Vector3 leaving = (to - spots[(quarter + 3) % 4]) * Round, coming = (spots[(quarter + 2) % 4] - from) * Round;
                for(var step = 1; step <= Steps; step++) {
                    var t = (float)step / Steps;
                    var rest = 1 - t;
                    var next = from * (rest * rest * (1 + 2 * t)) + leaving * (rest * rest * t) + to * (t * t * (3 - 2 * t)) - coming * (t * t * rest);
                    Line(list, last, next, colour);
                    last = next;
                }
            }
        }

        private void Ball(ImDrawListPtr list, BodyBall? ball, uint colour) {
            if(ball == null) return;
            var (at, radius) = projection.Shown(ball);
            if(projection.OnScreen(at, radius, out var size) is { } middleAt) list.AddCircle(middleAt, size, colour, 32, 1.5f * UiScale);
            Dot(list, projection.Shown(ball.Front), colour);
        }

        private void Line(ImDrawListPtr list, Vector3 from, Vector3 to, uint colour) {
            if(projection.OnScreen(from, 0, out _) is { } a && projection.OnScreen(to, 0, out _) is { } b) list.AddLine(a, b, colour, 1.5f * UiScale);
        }

        private void Dot(ImDrawListPtr list, Vector3 world, uint colour) {
            if(projection.OnScreen(world, 0, out _) is { } at) list.AddCircleFilled(at, 3 * UiScale, colour);
        }
    }
}

// APE's body, its measurements and the triangles to draw, farthest first.
internal sealed unsafe class BodyProjection(Func<bool> worldSteady, int layers) {
    private const float Near = 0.05f;        // (m before the camera: a triangle with a corner nearer, or behind it, isn't drawn)
    private const int DepthSteps = 16384;    // (the body's depth cut in this many for the sort: about 0.1 mm each)

    // (0xRRGGBB, in the order of APE's Cover - skin green, to be seen on skin)
    private static readonly uint[] LayerColours = {
        0x3D85E0, 0x45B86A, 0xE0409A, 0xB07840, 0x8E5BD0, 0x40D0D0, 0xF0F0F0, 0xD03030, 0xF2D030,
    };
    // (and of its BodyArea: neighbours on the body far apart in colour)
    private static readonly uint[] RegionColours = {
        0x808080, 0xF2C14E, 0xE0559A, 0x4CB0E0, 0xE07030, 0x8E5BD0, 0x45B86A, 0xE0508A, 0xF0D040, 0x3D85E0, 0xE04848, 0x50C8A8,
        0x9A7850, 0xA060D8, 0xF09040, 0xD040C0, 0x40B0C8, 0xD8C840, 0x6078E0, 0x58C050, 0xC06848, 0x7090A8, 0x7A5A90,
    };
    private static readonly string[] RegionNames = MakeRegionNames();

    private readonly CharacterCapture capture = new(Interface, Data, RawLog);
    private LiveBody? live;   // (null: nobody looked at since the world last went)

    // the body taken in, once for each read (Take)
    private CharacterBody? body;
    private Ape.SurfaceMesh? surface;
    internal Task<HandShape?[]>? Hands { get; private set; }   // (measured in the background)
    internal Task<(BodyShape Shape, string[] Lines, string[] BallLines)>? Shape { get; private set; }   // (and so is this, with its numbers for the window)
    internal Task<(BodyParts Parts, string[] Lines, string[] GuardedLines)>? Parts { get; private set; }   // (and this)
    private Matrix4x4[] unrest = Array.Empty<Matrix4x4>();                    // per bone: rest model space to its own
    private int[] holdStart = Array.Empty<int>();                             // per vertex: its bones in holdBone / holdWeight
    private ushort[] holdBone = Array.Empty<ushort>(), mainBone = Array.Empty<ushort>();
    private float[] holdWeight = Array.Empty<float>();
    private byte[] region = Array.Empty<byte>();                              // per vertex: BodyArea * 3 + BodySide
    private byte[] layer = Array.Empty<byte>();                               // per triangle: Cover

    // its colours, once for each choice (Paint)
    private uint[] colour = Array.Empty<uint>();                              // per vertex, 0xRRGGBB
    private int[] shown = Array.Empty<int>();
    private int shownCount;
    private readonly int[] layerCounts = new int[layers], regionCounts = new int[RegionNames.Length];

    // this frame's (the arrays kept from frame to frame)
    private Matrix4x4[] toClip = Array.Empty<Matrix4x4>(), toWorld = Array.Empty<Matrix4x4>();   // (per bone, from the rest pose; toWorld: the last frame's)
    private Matrix4x4[] boneShown = Array.Empty<Matrix4x4>();                 // per bone: its own space to the world, as the picture shows it
    private Matrix4x4 view;                                                   // the world to the screen's clip space
    private Vector3[] ahead = Array.Empty<Vector3>();                         // per bone: the camera's direction in the rest pose, by that bone
    private Vector2[] at = Array.Empty<Vector2>();                            // per vertex: on the screen
    private float[] depth = Array.Empty<float>();                             // per vertex: m before the camera, 0 not to be drawn
    private uint[] lit = Array.Empty<uint>();
    private int[] facing = Array.Empty<int>(), order = Array.Empty<int>();    // the triangles facing the camera: as found, and farthest first
    private float[] facingDepth = Array.Empty<float>();
    private readonly int[] steps = new int[DepthSteps + 1];
    private int drawn;
    private Vector2 half, middle;                                             // the screen: half its size, and its middle

    internal readonly record struct Reading(nint Who, ushort Race, bool Guarded, bool Good, bool Taken, bool ReadingBody, string? Failure, string Missing);

    internal Reading Read(bool ofTarget) {
        var who = Who(ofTarget, out var race, out var missing);
        var guarded = who != 0 && LalaGuard(who);   // (nothing of their breasts, butt, openings and shaft)
        // (between areas, logged out: all of theirs let go of - an address could be someone else's after it)
        if(!worldSteady()) { live = null; body = null; surface = null; }
        else live ??= new LiveBody(capture);
        var good = who != 0 && live != null && live.Update(who) && live.Body != null && live.Surface != null && live.Pose.Bones.Length >= live.Body.Bones.Length;
        var taken = good && (live!.Surface != surface || live.Body != body);
        if(taken) Take(live!.Body!, live.Surface!, !DrawnLalafell(who));
        var theirs = who != 0 ? live : null;
        return new(who, race, guarded, good, taken, theirs is { Reading: true }, theirs?.Failure, missing);
    }

    /// <summary>Whose body: their address, 0 for nobody (and why).</summary>
    private nint Who(bool ofTarget, out ushort race, out string missing) {
        race = 0;
        missing = "You are not in the world right now.";
        if(!worldSteady() || SelfActor() is not { } self) return 0;
        var one = !ofTarget ? self : Client.IsGPosing ? Targets.GPoseTarget : Targets.SoftTarget ?? Targets.Target;
        missing = "Target a player or a human NPC first.";
        if(one is not ICharacter) return 0;
        var draw = ((GameCharacter*)one.Address)->GameObject.DrawObject;
        missing = "Not drawn right now.";
        if(draw == null) return 0;
        missing = "Not a human body.";
        if(draw->Object.GetObjectType() != ObjectType.CharacterBase || ((CharacterBase*)draw)->GetModelType() != CharacterBase.ModelType.Human) return 0;
        race = ((Human*)draw)->RaceSexId;
        missing = "Waiting for the body.";
        return one.Address;
    }

    internal ReadOnlySpan<string> Problems => body!.Problems;
    internal LiveTimes Times => live!.Times;
    internal string BodyLine => $"Body: {body!.Rest.Length} vertices, {body.Corners.Length / 3} triangles, {body.Bones.Length} bones";
    internal string SurfaceLine => $"Surface: {surface!.Rest.Length} vertices, {surface.TriCount} triangles, {drawn} drawn";
    internal ReadOnlySpan<int> LayerCounts => layerCounts;
    internal ReadOnlySpan<int> RegionCounts => regionCounts;
    internal static string RegionName(int i) => RegionNames[i];
    internal static uint LayerColour(int i) => LayerColours[i % LayerColours.Length];

    private static string[] MakeRegionNames() {
        var areas = Enum.GetNames<BodyArea>();
        var names = new string[areas.Length * 3];
        for(var i = 0; i < names.Length; i++) {
            var area = areas[i / 3] switch { "None" => "No region", "UpperArm" => "Upper arm", var name => name };
            names[i] = (BodySide)(i % 3) switch { BodySide.Left => area + ", left", BodySide.Right => area + ", right", _ => area };
        }
        return names;
    }

    /// <summary>The measured body's sizes at rest, a line each (a cut's: its widest and its deepest, wherever on it).</summary>
    private static string[] SizesOf(BodyShape shape) {
        var lines = new List<string>();
        void Cut(string name, BodyCut? cut) {
            if(cut != null) lines.Add($"{name}: {cut.Width * 100:0.0} cm wide, {cut.Depth * 100:0.0} deep, {On(cut.On)}");
        }
        Cut("Waist", shape.Waist);
        Cut("Hips", shape.Hips);
        // (the chest: the deepest cut above the waist - no waist found: of the upper half)
        var torso = shape.Torso;
        var from = shape.Waist?.Middle.Y ?? (torso.Length > 0 ? (torso[0].Middle.Y + torso[^1].Middle.Y) * 0.5f : 0);
        BodyCut? chest = null;
        foreach(var cut in torso) if(cut.Middle.Y > from && (chest == null || cut.Depth > chest.Depth)) chest = cut;
        Cut("Chest", chest);
        // (a limb's thickness at a cut: halfway between its width and its depth)
        foreach(var limb in shape.Limbs) {
            float thickest = 0, thinnest = float.MaxValue;
            var on = Ground.None;
            foreach(var cut in limb.Cuts) {
                var thick = (cut.Width + cut.Depth) * 0.5f;
                thickest = MathF.Max(thickest, thick);
                thinnest = MathF.Min(thinnest, thick);
                if(cut.On > on) on = cut.On;   // (some of it on cloth: said so)
            }
            if(limb.Cuts.Length > 0) lines.Add($"{RegionNames[(int)limb.Area * 3 + (int)limb.Side]}: {thickest * 100:0.0} cm at its thickest, {thinnest * 100:0.0} at its thinnest, {On(on)}");
        }
        return lines.ToArray();
    }

    /// <summary>And its breasts' and butt's: the ball that fits the skin of each best.</summary>
    private static string[] BallSizesOf(BodyShape shape) {
        var lines = new List<string>();
        void Balls(string name, BodyBall? left, BodyBall? right) {
            if(left != null) lines.Add($"{name}, left: radius {left.Radius * 100:0.0} cm, {On(left.On)}, {left.Points} points");
            if(right != null) lines.Add($"{name}, right: radius {right.Radius * 100:0.0} cm, {On(right.On)}, {right.Points} points");
        }
        Balls("Breast", shape.Breast(true), shape.Breast(false));
        Balls("Butt", shape.Butt(true), shape.Butt(false));
        return lines.ToArray();
    }

    /// <summary>Its tail, ears and lips at rest, a line each.</summary>
    private static string[] PartLinesOf(BodyParts parts) {
        var lines = new List<string>();
        if(parts.Tail is { } tail) lines.Add($"Tail: {TubeSizes(tail)}");
        if(parts.Ear(true) is { } left) lines.Add($"Ear, left: {TubeSizes(left)}");
        if(parts.Ear(false) is { } right) lines.Add($"Ear, right: {TubeSizes(right)}");
        if(parts.Lips is { } lips) lines.Add($"Lips: {Vector3.Distance(lips.LeftCorner.Rest, lips.RightCorner.Rest) * 100:0.0} cm between the corners, {Vector3.Distance(lips.Upper.Rest, lips.Lower.Rest) * 100:0.0} from upper to lower");
        return lines.ToArray();
    }

    /// <summary>And its openings and shaft. An opening's width: at rest, straight in from its spot.</summary>
    private static string[] GuardedLinesOf(CharacterBody body, BodyParts parts) {
        var lines = new List<string>();
        var rest = Array.ConvertAll(body.Bones, b => b.Reference);
        void Opening(string name, BodyOpening? opening) {
            if(opening == null) return;
            var half = opening.HalfWidth(rest, opening.Spot.Rest, -opening.Spot.RestFacing);
            lines.Add($"{name}: {(float.IsFinite(half) ? $"{half * 100:0.0} cm half across" : "no width")}, {opening.Left.Length} spots left, {opening.Right.Length} right");
        }
        Opening("Pussy", parts.Front);
        Opening("Butthole", parts.Rear);
        if(parts.Shaft is { } shaft) lines.Add($"Shaft{(parts.ShaftSoft ? ", soft" : string.Empty)}: {TubeSizes(shaft)}");
        return lines.ToArray();
    }

    private static string TubeSizes(BodyTube tube) => $"{tube.Length * 100:0.0} cm long, radius {tube.Radius * 100:0.0} cm, {On(tube.On)}, {tube.Rings.Length} rings";

    private static string On(Ground on) => on switch { Ground.Skin => "on skin", Ground.Cloth => "on cloth", _ => "on nothing" };

    // ---------------------------------------------------------------- a body read

    private void Take(CharacterBody newBody, Ape.SurfaceMesh newSurface, bool withParts) {
        (body, surface) = (newBody, newSurface);
        Hands = Background.Run("body view: the hands measured", _ => new[] { newBody.Hand(true), newBody.Hand(false) });
        Shape = Background.Run("body view: the body measured", _ => { var made = newBody.Shape(); return (made, SizesOf(made), BallSizesOf(made)); });
        // (its parts: never a Lalafell's or a child's)
        Parts = !withParts ? null : Background.Run("body view: the body's parts measured", _ => { var made = newBody.Parts(); return (made, PartLinesOf(made), GuardedLinesOf(newBody, made)); });
        const int Slots = Ape.SurfaceMesh.Slots;
        var bones = body.Bones.Length;
        var count = surface.Rest.Length;
        var tris = surface.TriCount;
        unrest = new Matrix4x4[bones];
        for(var b = 0; b < bones; b++) Matrix4x4.Invert(body.Bones[b].Reference, out unrest[b]);
        toClip = new Matrix4x4[bones];
        toWorld = Array.Empty<Matrix4x4>();
        boneShown = new Matrix4x4[bones];
        ahead = new Vector3[bones];

        // (only the bones that hold each vertex, one after another)
        holdStart = new int[count + 1];
        mainBone = new ushort[count];
        var holds = new List<ushort>(count * 3);
        var weights = new List<float>(count * 3);
        for(var v = 0; v < count; v++) {
            int sum = 0, most = 0;
            for(var k = v * Slots; k < (v + 1) * Slots; k++) sum += surface.Weights[k];
            for(var k = v * Slots; k < (v + 1) * Slots; k++) {
                if(surface.Weights[k] == 0) continue;
                holds.Add(surface.Bones[k]);
                weights.Add(surface.Weights[k] / (float)sum);
                if(surface.Weights[k] > most) { most = surface.Weights[k]; mainBone[v] = surface.Bones[k]; }
            }
            holdStart[v + 1] = holds.Count;
        }
        holdBone = holds.ToArray();
        holdWeight = weights.ToArray();

        // (the surface doesn't say left or right, except for arms - but each of its vertices is one of the body's, whole,
        // so the side is the one APE gave that one)
        var sides = new Dictionary<(int Mesh, byte Area, Vector3 At), BodySide>(count);
        for(var v = 0; v < count; v++) sides[(surface.Model[v], surface.Area[v], surface.Rest[v])] = BodySide.Middle;
        for(var m = 0; m < body.Meshes.Length; m++) {
            var mesh = body.Meshes[m];
            for(var v = mesh.FirstVertex; v < mesh.FirstVertex + mesh.VertexCount; v++) {
                if(body.Sides[v] == BodySide.Middle) continue;
                var key = (m, (byte)body.Areas[v], body.Rest[v]);
                if(sides.ContainsKey(key)) sides[key] = body.Sides[v];
            }
        }
        region = new byte[count];
        for(var v = 0; v < count; v++) region[v] = (byte)(surface.Area[v] * 3 + (int)sides[(surface.Model[v], surface.Area[v], surface.Rest[v])]);

        layer = new byte[tris];
        Array.Clear(layerCounts);
        for(var t = 0; t < tris; t++) layerCounts[layer[t] = (byte)LayerOf(surface.Tri[t * 3])]++;

        colour = new uint[count];
        shown = new int[tris];
        at = new Vector2[count];
        depth = new float[count];
        lit = new uint[count];
        facing = new int[tris];
        order = new int[tris];
        facingDepth = new float[tris];
    }

    private Cover LayerOf(int vertex) => body!.Meshes[surface!.Model[vertex]].Cover;

    /// <summary>The colours and the triangles to draw, as picked.</summary>
    internal void Paint(bool byRegion, ReadOnlySpan<bool> hidden) {
        for(var v = 0; v < colour.Length; v++) colour[v] = byRegion ? RegionColour(region[v]) : LayerColour((int)LayerOf(v));
        shownCount = 0;
        Array.Clear(regionCounts);
        var tri = surface!.Tri;
        for(var t = 0; t < layer.Length; t++) {
            if(hidden[layer[t]]) continue;
            shown[shownCount++] = t;
            // (a triangle counts for the region most of its corners are in)
            byte a = region[tri[t * 3]], b = region[tri[t * 3 + 1]], c = region[tri[t * 3 + 2]];
            regionCounts[b == c ? b : a]++;
        }
    }

    /// <summary>A region's colour: lighter on the left, darker on the right.</summary>
    internal static uint RegionColour(int region) {
        var rgb = RegionColours[region / 3 % RegionColours.Length];
        uint Each(Func<uint, uint> change) => change(rgb >> 16 & 255) << 16 | change(rgb >> 8 & 255) << 8 | change(rgb & 255);
        return (BodySide)(region % 3) switch {
            BodySide.Left => Each(c => c + (255 - c) * 45 / 100),
            BodySide.Right => Each(c => c * 55 / 100),
            _ => rgb,
        };
    }

    // ---------------------------------------------------------------- each frame

    internal int VertexCount => at.Length;
    internal int Drawn => drawn;
    internal int Vertex(int triangle, int corner) => surface!.Tri[order[triangle] * 3 + corner];
    internal Vector2 Position(int vertex) => at[vertex];
    internal uint Colour(int vertex) => lit[vertex];

    internal void Project(float opacity, Vector2 viewport) {
        Skin(live!.Pose, opacity, viewport);
        Sort();
    }

    /// <summary>Every vertex moved by its bones and put on the screen, lit a little by how it faces the camera.</summary>
    private void Skin(LivePose pose, float opacity, Vector2 viewport) {
        // (the matrix and the screen GameGui.WorldToScreen goes by)
        view = GameControl.Instance()->ViewProjectionMatrix;
        var device = GameDevice.Instance();
        half = new Vector2(device->Width, device->Height) * 0.5f;
        middle = viewport + half;
        var forward = new Vector3(view.M14, view.M24, view.M34);
        // (the picture under it shows the last frame's bones, with this frame's camera)
        var first = toWorld.Length == 0;
        if(first) toWorld = new Matrix4x4[unrest.Length];
        for(var b = 0; b < unrest.Length; b++) {
            var next = unrest[b] * pose.Bones[b] * pose.World;
            var shownNow = first ? next : toWorld[b];
            toWorld[b] = next;
            toClip[b] = shownNow * view;
            boneShown[b] = body!.Bones[b].Reference * shownNow;
            ahead[b] = SafeNormal(Vector3.TransformNormal(forward, Matrix4x4.Transpose(shownNow)), Vector3.Zero);
        }
        var rest = surface!.Rest;
        var normal = surface.Normal;
        var alpha = (uint)(Math.Clamp(opacity, 0f, 1f) * 255f);
        for(var v = 0; v < rest.Length; v++) {
            var p = Vector4.Zero;
            for(var k = holdStart[v]; k < holdStart[v + 1]; k++) p += Vector4.Transform(rest[v], toClip[holdBone[k]]) * holdWeight[k];
            if(!(p.W > Near && p.W < 10000f)) { depth[v] = 0; continue; }   // (also not a number)
            depth[v] = p.W;
            at[v] = middle + new Vector2(p.X, -p.Y) / p.W * half;
            var light = 0.7f + 0.3f * MathF.Min(1f, MathF.Abs(Vector3.Dot(normal[v], ahead[mainBone[v]])));
            lit[v] = Packed(colour[v], (uint)(light * 255f), alpha);
        }
    }

    /// <summary>The triangles facing the camera, farthest first.</summary>
    private void Sort() {
        var tri = surface!.Tri;
        float nearest = float.MaxValue, farthest = 0;
        drawn = 0;
        for(var i = 0; i < shownCount; i++) {
            var t = shown[i];
            int a = tri[t * 3], b = tri[t * 3 + 1], c = tri[t * 3 + 2];
            if(depth[a] <= 0 || depth[b] <= 0 || depth[c] <= 0) continue;
            // (the corners go round to the left seen from outside - and the screen's y goes down)
            Vector2 ab = at[b] - at[a], ac = at[c] - at[a];
            if(!(ab.X * ac.Y - ab.Y * ac.X < 0)) continue;
            var far = depth[a] + depth[b] + depth[c];
            nearest = MathF.Min(nearest, far);
            farthest = MathF.Max(farthest, far);
            facing[drawn] = t;
            facingDepth[drawn++] = far;
        }
        // (a counting sort: how many are in each step of depth, so where each step starts)
        var perStep = (DepthSteps - 1) / MathF.Max(farthest - nearest, 1e-4f);
        Array.Clear(steps);
        for(var i = 0; i < drawn; i++) steps[(int)((farthest - facingDepth[i]) * perStep) + 1]++;
        for(var s = 1; s <= DepthSteps; s++) steps[s] += steps[s - 1];
        for(var i = 0; i < drawn; i++) order[steps[(int)((farthest - facingDepth[i]) * perStep)]++] = facing[i];
    }

    /// <summary>Where a measured spot is in the world, as the picture shows it.</summary>
    internal Vector3 Shown(BodySpot spot) => spot.At(boneShown).At;
    internal (Vector3 At, float Radius) Shown(BodyRing ring) => ring.At(boneShown);
    internal (Vector3 At, float Radius) Shown(BodyBall ball) => ball.At(boneShown);

    /// <summary>Where a ball in the world is on the screen, and how big. Null: not before the camera.</summary>
    internal Vector2? OnScreen(Vector3 world, float radius, out float size) {
        var p = Vector4.Transform(world, view);
        size = 0;
        if(!(p.W > Near)) return null;
        size = radius * new Vector3(view.M12, view.M22, view.M32).Length() / p.W * half.Y;
        return middle + new Vector2(p.X, -p.Y) / p.W * half;
    }

    /// <summary>Where a ball of the rest pose that goes with a bone is on the screen, and how big. Null: not before the camera.</summary>
    internal Vector2? OnScreen(Vector3 rest, float radius, int bone, out float size) {
        var clip = toClip[bone];
        var p = Vector4.Transform(rest, clip);
        size = 0;
        if(!(p.W > Near)) return null;
        // (up the screen, in the rest pose by that bone: a step that way moves only the height)
        size = radius * new Vector3(clip.M12, clip.M22, clip.M32).Length() / p.W * half.Y;
        return middle + new Vector2(p.X, -p.Y) / p.W * half;
    }

    /// <summary>0xRRGGBB, dimmed (255: not at all), as ImGui has its colours.</summary>
    internal static uint Packed(uint rgb, uint light, uint alpha) =>
        alpha << 24 | (rgb & 255) * light / 255 << 16 | (rgb >> 8 & 255) * light / 255 << 8 | (rgb >> 16 & 255) * light / 255;
}
