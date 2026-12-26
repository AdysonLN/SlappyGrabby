using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

// Passed out: a bubble in the middle of the screen, how much longer it is. Once that's over it's to be clicked - nobody gets up by themselves.
public sealed partial class Plugin {
    private float outBubble;
    /// <summary>(The UI, every frame.)</summary>
    private void DrawOutBubble() {
        var there = config.Enabled && sleepy.Now is RpSleepy.Stage.Going or RpSleepy.Stage.Out;
        outBubble += ((there ? 1 : 0) - outBubble) * (1 - MathF.Exp(-Math.Clamp(ImGui.GetIO().DeltaTime, .0001f, .1f) * (there ? 4 : 10)));
        if(outBubble < .02f) { if(!there) outBubble = 0; return; }
        var view = ImGui.GetMainViewport();
        var k = UiScale * BubbleUsual;
        var at = view.Pos + view.Size * new Vector2(.5f, .70f);
        var left = sleepy.Left;
        var ready = there && sleepy.Now == RpSleepy.Stage.Out && left <= 0;
        var size = 82 * k;
        var over = ready && Vector2.Distance(ImGui.GetMousePos(), at) < size * .5f;
        var room = new Vector2(size * 1.5f, size * 1.1f);
        ImGui.SetNextWindowPos(at - room, ImGuiCond.Always);
        ImGui.SetNextWindowSize(room * 2, ImGuiCond.Always);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoScrollWithMouse;
        if(!over) flags |= ImGuiWindowFlags.NoInputs;
        if(ImGui.Begin("##slappyout", flags)) {
            if(!ImGui.IsPopupOpen(string.Empty, ImGuiPopupFlags.AnyPopup)) ImGuiP.BringWindowToDisplayFront(ImGuiP.GetCurrentWindow());
            var draw = ImGui.GetWindowDrawList();
            var much = BubbleEase(outBubble);
            var beat = ready ? 1 + .05f * MathF.Max(0, MathF.Sin((float)clock.Elapsed.TotalSeconds * 3.4f)) : 1;
            Image(draw, ready ? "heart_base" : "cum_base", at, size * (over ? 1.08f : beat) * (.6f + .4f * much), much);
            // (all the way round: over)
            var round = size * .5f + 7 * k;
            void Ring(float share, float dim) { if(share <= 0) return; draw.PathArcTo(at, round, -MathF.PI / 2, -MathF.PI / 2 + MathF.Tau * MathF.Min(share, .9999f), 64); draw.PathStroke(ImGui.GetColorU32(new Vector4(1, 1, 1, dim * much)), ImDrawFlags.None, 3.4f * k); }
            Ring(1, .16f);
            Ring(1 - left / RpSleepy.OutFor, .95f);
            if(ready) BubbleWords("Get up", at, 18 * k, 1, much);
            else BubbleWords(((int)MathF.Ceiling(left)).ToString(System.Globalization.CultureInfo.InvariantCulture), at, 30 * k, 1, much);
            if(there) BubbleWords(ready ? "Click when you're ready" : "Passed out", at + new Vector2(0, round + 15 * k), 13 * k, ready ? 1 : .8f, much);
            if(over && ImGui.IsMouseClicked(ImGuiMouseButton.Left)) sleepy.GetUp();
        }
        ImGui.End();
        ImGui.PopStyleVar(2);
    }
}
