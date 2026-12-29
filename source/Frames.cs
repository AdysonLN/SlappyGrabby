using System;
using System.Linq;

namespace GrabbySlappy;

/// <summary>What we do in a frame, in order (FrameSteps.cs: each on its own). Its order is held by tests/FrameSteps/order.txt.</summary>
internal sealed record FrameLists(FrameSteps Tick, FrameSteps Bones, FrameSteps Drawn, FrameSteps UiFirst, FrameSteps UiTurnOff, FrameSteps UiOff, FrameSteps UiOn, FrameSteps UiLast) {
    internal const string HandsStep = "hands";
    internal bool HandsRest => Bones.Rests(HandsStep);

    internal readonly FrameSteps[] All = { Tick, Bones, Drawn, UiFirst, UiTurnOff, UiOff, UiOn, UiLast };

    /// <summary>The first runs on the windows' side, spread over frames. (Not turning off: that's done all at once.)</summary>
    internal readonly FirstRuns Firsts = UiFirst.Firsts = UiOn.Firsts = UiLast.Firsts = new FirstRuns();

    /// <summary>The parts of the bone update left out for now after failing again and again. Empty: none.</summary>
    internal string Resting => Bones.Resting.Length == 0 ? string.Empty : string.Join(", ", Bones.Resting);
}

/// <summary>Runs the lists: before the game's own update (OnFrameworkUpdate), on its bone update (OnRender) and as the windows are drawn (OnDraw).
/// They're handed over last of all, once the plugin's whole; until then, and until the code's compiled (Warm.cs), none of ours runs.</summary>
/// <param name="whileOff">Every frame while the plugin's off, before its lists.</param>
internal sealed class Frames(Settings config, WarmUp warmUp, FrameWatch watch, Perf perf, Overlay overlay, RenderOrder renderOrder, Stances stances, Action whileOff) {
    private volatile FrameLists? frameLists;
    internal FrameLists? Lists => frameLists;
    internal void Start(FrameLists lists) => frameLists = lists;

    /// <summary>Our part of the frame can run: the constructor's through, and the code's compiled - or that's taking too long (a very busy start).</summary>
    private bool CodeReady => frameLists != null && warmUp.CodeReady;

    /// <summary>Hands can be posed: we're on the bone update, and their part of it isn't left out for now.</summary>
    internal bool HandsRunning => renderOrder.Hooked && frameLists?.HandsRest == false;

    private DateTime offAt;   // (when the plugin was turned off - default while it's on)
    /// <summary>How long it's been off (s), while it is.</summary>
    internal double OffFor => (DateTime.UtcNow - offAt).TotalSeconds;

    internal void OnFrameworkUpdate(Dalamud.Plugin.Services.IFramework framework) {
        overlay.Ticked();
        if(!CodeReady) return;   // (loading - Warm.cs)
        using var noted = CrashNote.Now?.During(CrashNote.Phase.Tick);
        if(config.Enabled && warmUp.LibrariesReady) overlay.Ahead();   // (the libraries: what draws there is one of them)
        Presence.Begin("the tick");
        using var allUpdate = perf.Time("all: update");
        frameLists!.Tick.Run();   // (there: CodeReady)
    }

    internal void OnDraw() {
        if(!CodeReady) return;   // (loading: still being compiled - Warm.cs)
        using var noted = CrashNote.Now?.During(CrashNote.Phase.Ui);
        var from = watch.Begin();
        try { DrawFrame(); } finally { watch.SayFreeze("our drawing", from); }
    }

    private void DrawFrame() {
        Presence.Begin("the windows");
        var lists = frameLists!;   // (there: CodeReady)
        if(lists.Firsts.Frame() is { } told && LoggingOn) Log.Trace("warm", $"{new OurText(told)}");
        using var allUi = perf.Time("all: ui");
        lists.UiFirst.Run();
        // (the plugin turned off: everything lets go, the pairs told - then sync disconnects and nothing more runs)
        if(!config.Enabled) {
            whileOff();
            if(offAt == default) {
                offAt = DateTime.UtcNow;
                lists.UiTurnOff.Run();
            }
            lists.UiOff.Run();
        } else {
            offAt = default;
            lists.UiOn.Run();
        }
        lists.UiLast.Run();
    }

    /// <summary>The game's bone update. Nothing of ours gets out of here, and the game's own part runs once whatever happens to ours -
    /// outside every guard: an error of its own (or of another plugin's on it) isn't ours to swallow. The hook's never switched off:
    /// what's let go of is taken away in here (DeleteQueuedObjects).</summary>
    /// <param name="hook">The one this is run by, the same all through: another may be put in front of it meanwhile (RenderOrder.cs).</param>
    internal nint OnRender(GameHook<RenderOrder.RenderDelegate> hook, nint a1, nint a2, nint a3, int a4) {
        if(!CodeReady || frameLists is not { } lists) return hook.Original!(a1, a2, a3, a4);
        var noted = CrashNote.Now?.During(CrashNote.Phase.Bones);
        BeginBoneUpdate();
        try {
            var from = BonesBefore(lists);
            CrashNote.Now?.Step(CrashNote.Phase.Bones, "the game's own part");   // (other plugins' too)
            var result = hook.Original!(a1, a2, a3, a4);
            BonesAfter(lists, from);
            noted?.Dispose();   // (not after an error: one that gets out of here takes the game down, and the note has to say so)
            return result;
        } finally { EndBoneUpdate(); }
    }

    private (long At, TimeSpan Jit, TimeSpan Pause) BonesBefore(FrameLists lists) {
        (long, TimeSpan, TimeSpan) from = default;
        try {
            from = watch.Begin();
            renderOrder.LookAtRenderOrder();
            Presence.Begin("the bone update");
            // (the plugin off: no bones touched - a moment after, once everything's let go and whoever knelt is up again)
            var posing = config.Enabled || offAt == default || OffFor < 1.4;
            if(!posing) stances.KissStancesOver();
            if(!WorldSteady()) return from;
            BoneUpdate();
            LooseModels.LoosePosedNone();
            using var allBones = perf.Time("all: bone update");
            if(posing) lists.Bones.Run();
        } catch(Exception ex) { lists.Bones.Say("the bone update failed", "bone update", ex); }
        return from;
    }

    private void BonesAfter(FrameLists lists, (long At, TimeSpan Jit, TimeSpan Pause) from) {
        lists.Drawn.Run();
        try { if(from.At != 0) watch.SayFreeze("the bone update (the game's own in it)", from); } catch(Exception) { }
    }

    /// <summary>/slappy step fail [name] [seconds] (dev): that part of the frame throws for so long - the others go on, and it comes back.</summary>
    internal void StepCommand(string arg) {
        const string say = "[Slappy & Grabby] ";
        if(frameLists is not { } lists) return;
        if(!arg.StartsWith("fail ", StringComparison.OrdinalIgnoreCase)) { Chat.Print($"{say}/slappy step fail <name> [seconds]. The names: {string.Join(", ", lists.All.SelectMany(l => l.Names))}"); return; }
        var name = arg[5..].Trim();
        var seconds = 5;
        if(name.LastIndexOf(' ') is > 0 and var at && int.TryParse(name[(at + 1)..], out var given)) (name, seconds) = (name[..at].Trim(), Math.Clamp(given, 1, 300));
        Chat.Print(say + (lists.All.Any(l => l.Fail(name, seconds * 1000L)) ? $"'{name}' fails for {seconds} s." : $"no step '{name}' (/slappy step: their names)."));
    }
}
