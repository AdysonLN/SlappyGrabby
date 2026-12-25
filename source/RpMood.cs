using System;
using System.Numerics;
using System.Threading;

namespace GrabbySlappy;

// Your own screen after a few drinks, or a joint (RpScreen.cs draws it): off by itself in a fight, a duty, a cutscene. The camera's never
// moved; what the mouse is on is looked up where it's seen.
public sealed partial class Plugin {
    private float moodDrunk, moodHigh, moodShut, moodFocus = 4;
    private double moodFrom;
    private (float Drunk, float High, float Time)? moodShown;
    private bool RpScreenRests => picture.Screen.On(Environment.TickCount64);   // (it failed a moment ago: tried again in a while)

    private void UpdateMood(float dt) {
        var off = !config.Enabled || tipsyOffNow || Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas] || GameGui.GameUiHidden && InCutscene || RpScreenRests;
        float drunk = off ? 0 : MathF.Min(tipsy.Drunk, 1) * Math.Clamp(config.RpScreenDrunk, 0, 1), high = off ? 0 : tipsy.High * Math.Clamp(config.RpScreenHigh, 0, 1);
        var k = 1 - MathF.Exp(-MathF.Min(dt, .1f) / (off ? .25f : 1.4f));
        moodDrunk += (drunk - moodDrunk) * k;
        moodHigh += (high - moodHigh) * k;
        if(drunk <= 0 && moodDrunk < .004f) moodDrunk = 0;
        if(high <= 0 && moodHigh < .004f) moodHigh = 0;
        // (hardly there: nothing's drawn, so nothing's paid for)
        if(moodDrunk < .02f && moodHigh < .02f || SelfActor() is not { } me || !CameraPosition(out var camera) || !Root(me.Address, out var mine, out _, out var size)) {
            moodShown = null;
            if(moodFrame != null) Volatile.Write(ref moodFrame, null);
            return;
        }
        var now = Environment.TickCount64;
        if(!GhostHostReady(now, PictureFor.Effect)) { moodShown = null; return; }   // (nothing bent on the screen: the mouse is where it is)
        var time = clock.Elapsed.TotalSeconds;
        if(moodShown == null) moodFrom = time;
        var t = (float)(time - moodFrom);
        // (what's looked at: your target, else yourself)
        var near = mine + new Vector3(0, 1.35f * size.Y, 0);
        var on = Targets.Target is { } target && target.Address != me.Address && ObjectAlive(target.Address) ? target.Position + new Vector3(0, 1.35f, 0) : near;
        moodFocus += (Math.Clamp(Vector3.Distance(camera, on), .5f, 40) - moodFocus) * (1 - MathF.Exp(-MathF.Min(dt, .1f) * 3));
        // (lids: only once there's a lot in you, never all the way shut)
        var shut = moodDrunk > .5f ? Math.Clamp((RpTipsy.Body(RpClock, (uint)tipsySeed, MathF.Min(tipsy.Drunk, 1), 0).Lids - .42f) / .5f, 0, 1) * .5f * Math.Clamp((moodDrunk - .5f) / .3f, 0, 1) : 0;
        moodShut += (shut - moodShut) * (1 - MathF.Exp(-MathF.Min(dt, .1f) * 6));
        moodShown = (moodDrunk, moodHigh, t);
        Volatile.Write(ref moodFrame, new ScreenMood(moodDrunk, moodHigh, t, moodFocus, moodShut, config.RpScreenCalm ? 1 : 0, near, now));
    }

    /// <summary>Where the mouse is in the world as it's drawn: through the same bend as the picture.</summary>
    private Vector2 MoodMouse(Vector2 mouse) {
        if(moodShown is not { } m || config.RpScreenCalm) return mouse;
        var viewport = Dalamud.Bindings.ImGui.ImGui.GetMainViewport();
        var uv = (mouse - viewport.Pos) / viewport.Size;
        if(!(uv.X is >= 0 and <= 1 && uv.Y is >= 0 and <= 1)) return mouse;
        var to = new Aftertouch.Render.MoodFrame { Drunk = m.Drunk, High = m.High, Time = m.Time, Focus = 1, Near = default, ViewProjection = default }
            .Source(uv, viewport.Size.X / MathF.Max(viewport.Size.Y, 1));
        return float.IsFinite(to.X + to.Y) ? viewport.Pos + to * viewport.Size : mouse;
    }
}
