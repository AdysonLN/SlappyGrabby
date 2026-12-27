using System;
using System.Numerics;

namespace GrabbySlappy;

internal sealed partial class Shafts {
    // ---------------------------------------------------------------- a recording (/slappy soft log): off unless asked for

    private System.Text.StringBuilder? softLog;
    private long softLogUntil;
    private nint softLogWho;
    private int softLogLimits, softLogPushes, softLogCalls;
    private long softLogFrame = -1;

    /// <summary>(/slappy soft log [seconds]) What a soft shaft's swing does, frame by frame, for a few seconds - your
    /// target's, or yours: into a file.</summary>
    internal void SoftLogStart(float seconds) {
        if(softLog != null) { Say("[Slappy & Grabby] Soft: already recording."); return; }
        seconds = float.IsFinite(seconds) ? Math.Clamp(seconds, 0.5f, 10f) : 3f;
        softLogWho = Targets.Target?.Address ?? SelfActor()?.Address ?? 0;
        var log = new System.Text.StringBuilder();
        log.Append("soft log ").Append(typeof(Shafts).Assembly.GetName().Version).Append(" - pairs shown: ").Append(pairs.All.Count)
           .Append(" - S (the swing): f frame, n = which time this frame, dt as used / as the frame took, soft, free, phys | hips: how fast, speeding up by | shove, hang, stiff | own = what it's kept off, lim = stretches at their limit, push = pushed off its own body | base, straight tip (as posed before the swing) | each stretch: the way it's wanted / the way it goes / how fast it turns | tip as left. U (as drawn, after everything): hips, the shaft's base and tip, tip from base\n");
        softLogUntil = Environment.TickCount64 + (long)(seconds * 1000);
        softLogFrame = -1;
        softLog = log;
        Say($"[Slappy & Grabby] Soft: recording for {seconds:0.#} s...");
    }

    internal void SoftLogTick() {
        var log = softLog;
        if(log == null) return;
        // (as drawn: after all that's done to the bones this frame)
        if(softLogWho != 0 && ObjectAlive(softLogWho) && log.Length < 2_000_000) {
            var body = HandBody(softLogWho);
            if(CurrentTransform(softLogWho, body, "j_kosi", out var hips, out _, out _) && CurrentTransform(softLogWho, body, ErectBones[0], out var first, out _, out _) && CurrentTransform(softLogWho, body, ErectBones[5], out var last, out _, out _))
                log.Append("U f=").Append(renderFrame).Append(" hips=").Append(LogV(hips)).Append(" base=").Append(LogV(first)).Append(" tip=").Append(LogV(last)).Append(" off=").Append(LogV(last - first)).Append('\n');
        }
        if(Environment.TickCount64 < softLogUntil) return;
        var text = log.ToString();
        softLog = null;
        try {
            var path = System.IO.Path.Combine(Interface.GetPluginConfigDirectory(), "soft_log.txt");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            System.IO.File.WriteAllText(path, text);
            Say($"[Slappy & Grabby] Soft: recorded ({text.Length / 1024} KB) - in {path}");
        } catch(Exception ex) { Say($"[Slappy & Grabby] Soft: the recording couldn't be saved - {ex.Message}"); }
    }

    /// <summary>(Render) One shaft's swing this frame into the recording.</summary>
    private void SoftLogLine(nint actor, SoftState s, float eased, float dt, float free, bool physics, int own, Vector3 shove, float hang, float stiff) {
        var log = softLog;
        var limits = softLogLimits; var pushes = softLogPushes;
        softLogLimits = 0; softLogPushes = 0;
        if(log == null || actor != softLogWho || log.Length > 2_000_000) return;
        if(softLogFrame != renderFrame) { softLogFrame = renderFrame; softLogCalls = 0; }
        softLogCalls++;
        log.Append("S f=").Append(renderFrame).Append(" n=").Append(softLogCalls).Append(" dt=").Append(LogN(dt)).Append('/').Append(LogN(lastDtReal)).Append(" soft=").Append(LogN(eased)).Append(" free=").Append(LogN(free)).Append(" phys=").Append(physics ? 1 : 0)
           .Append(" | hips=").Append(LogV(s.HipsSpeed)).Append(' ').Append(LogV(s.Accel))
           .Append(" | shove=").Append(LogV(shove)).Append(" hang=").Append(LogN(hang)).Append(" stiff=").Append(LogN(stiff))
           .Append(" | own=").Append(own).Append(" lim=").Append(limits).Append(" push=").Append(pushes)
           .Append(" | base=").Append(LogV(swingPosed[0])).Append(" straight=").Append(LogV(swingPosed[5])).Append(" |");
        for(var k = 0; k < 5; k++) log.Append(' ').Append(LogV(s.Dir[k])).Append('/').Append(LogN(s.Spin[k].Length()));
        log.Append(" | tip=").Append(LogV(swingAt[5])).Append('\n');
    }
}
