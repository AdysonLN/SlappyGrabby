using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Game.ClientState.Keys;

namespace GrabbySlappy;

public sealed partial class Plugin {
    private int CapturingKey => keys.Capturing;

    private int? GrabPhoneHand => phoneUp ? PhoneHandSide : null;

    private (bool Left, bool RightClicked, bool Slide) UpdateHandButtons() {
        var slide = CapturingKey == 0 && keys.Down(config.SlideKey);
        var left = CapturingKey == 0 && keys.Down(config.LeftHandKey);
        var right = CapturingKey == 0 && keys.Down(config.RightHandKey);
        return grabbing.MapHandButtons(left, right, slide);
    }

    /// <summary>Whether anyone's grabbed or slapped at all now, whatever's pressed.</summary>
    private bool GrabAllowed() => config.Enabled && HandsRunning && Client.IsLoggedIn &&
        !Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat] && !InPvPMatch &&   // never in combat / PvP
        (config.InGpose || !Client.IsGPosing) && (config.InDuty || !InDuty || InCutscene);

    private void UpdateInteraction(Acting acting, Lips mouth) {
        using var scope = acting.Begin();
        var now = clock.Elapsed.TotalSeconds;
        handModes.UpdateHandLock();
        handModes.UpdateUpDownMirror();
        var buttons = UpdateHandButtons();
        grabbing.SlapsWaitingTick(now);
        handPreview.DropUnusedNativeGhost();
        grabbing.UpdateGrabOverlay(acting, now, GrabKeys(acting, mouth, buttons), out grabOverlayUp);
    }

    private Grabbing.GrabInput? GrabKeys(Acting acting, Lips mouth, (bool Left, bool RightClicked, bool Slide) buttons) {
        var group = CapturingKey == 0 && keys.Down(config.GroupKey);
        var grabOn = keys.Down(config.Key);
        var kissKey = CapturingKey == 0 && config.KissKey != 0 && keys.Down(config.KissKey);
        kissControls.KissKeyPress(mouth, keys.Pressed(KeyList.Kiss));
        var held = GrabAllowed() && CapturingKey == 0 && (grabOn || group || kissKey) && !(SelfLalafell && kissKey);
        // (the kiss key held - or, kissing on, the group key: the mouse is the lips'; the grab key still grabs)
        {
            var lips = held && (kissKey || (kissControls.KissMode && group));
            if(lips || !(grabOn || group)) held = false;
            kissControls.UpdateKissInput(acting, mouth, lips, handModes.Locked, buttons.RightClicked, buttons.Left, buttons.Slide);
        }
        return held ? new Grabbing.GrabInput(group, grabOn, GrabPhoneHand, PickHandNow, handModes.Mirror) : null;
    }

    private void SayGrabKeyUp() =>
        Log.Trace("hands", $"let go: the grab key's off / not allowed now (enabled {config.Enabled}, hands running {HandsRunning}, combat {Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat]}, duty {InDuty})");

    private bool SkinHidesCircle(nint actor, ZoneKind kind) => SkinCovers(actor, kind) || SkinLacks(actor, kind);

    private void AimAtSurface(Vector2 mouse, bool grabOn) {
        // The group key alone can still put a prop down.
        if(!RpPlaceByGrab(mouse) && grabOn) LeanHover(mouse);
    }

    private bool MayPickPlayer(nint actor) => pairRoster.IsPair(actor) || StrangersTest || ownActors.IsLocal(actor);   // (test: anyone; your test copy)

    private void DropUnusedGrabBody(nint actor, Body body) {
        // nothing touched it: don't keep it - unless it's still in use: Customize+ measured on it (your own, while
        // your hands hold someone else - dropped, its measuring was lost every frame the key was held, and your
        // profile's arm turns came back)
        foreach(var spring in body.Springs) if(spring != null) return;
        if(grabbing.PressedPart?.Actor != actor && hands[0]?.Actor != actor && hands[1]?.Actor != actor && !RemoteHolds(actor) &&
            !Follows(actor) && body.Pre == null) bodies.Remove(actor);
    }

    private bool statsDirty;
    private DateTime statsSavedAt = DateTime.UtcNow;
    private void Count(ref int stat) { if(!mainConfig.StatsOn) return; stat++; statsDirty = true; }
    private double climaxCountedAt = -100;
    /// <summary>A climax for the stats - shooting and the body's waves at the same time: one.</summary>
    private void CountClimax() {
        var now = clock.Elapsed.TotalSeconds;
        if(now - climaxCountedAt < 8) return;
        climaxCountedAt = now;
        Count(ref config.StatClimaxes);
    }
    /// <summary>Every stat back to 0 (yours - and the GPose actor's, if that's who's set).</summary>
    internal void ResetStats() {
        foreach(var settings in new[] { mainConfig, config })
            foreach(var f in CountFields) f.SetValue(settings, 0);
        mainConfig.CountsReset++;
        Save();
        (statsDirty, statsSavedAt) = (true, default);   // (in their file too, at once)
    }

    // ---- the stats' own file: CountsFile.cs
    private static readonly System.Reflection.FieldInfo[] CountFields = Array.FindAll(typeof(Settings).GetFields(), f => f.FieldType == typeof(int) && f.Name.StartsWith("Stat", StringComparison.Ordinal));
    private System.Threading.Tasks.Task countsWriting = System.Threading.Tasks.Task.CompletedTask;
    private volatile bool countsFailed;
    private bool countsAhead;                   // (the settings have fewer than their file)
    private static string StatsFile => System.IO.Path.Combine(Interface.GetPluginConfigDirectory(), "stats.json");
    private CountsFile.Kept CountsNow() {
        var counts = new Dictionary<string, int>(CountFields.Length);
        foreach(var f in CountFields) counts[f.Name] = (int)f.GetValue(mainConfig)!;
        return new(mainConfig.CountsReset, counts);
    }

    /// <summary>(Loading) as many as the settings or the file have.</summary>
    private void LoadCounts() {
        var kept = CountsFile.Together(CountsNow(), CountsFile.Read(StatsFile));
        mainConfig.CountsReset = kept.Resets;
        foreach(var f in CountFields) f.SetValue(mainConfig, kept.Counts[f.Name]);
    }

    /// <summary>Written off this thread, as they are now. False: the last ones are still being written. (now: these after them.)</summary>
    private bool WriteCounts(bool now = false) {
        if(!now && !countsWriting.IsCompleted) return false;
        statsDirty = false;
        tally.Take(clock.Elapsed.TotalSeconds);
        countsAhead = true;
        statsSavedAt = DateTime.UtcNow;
        var (path, counts) = (StatsFile, CountsNow());
        countsWriting = filesAhead.Surely(() => {
            try { CountsFile.Write(path, counts); }
            catch(Exception ex) { countsFailed = true; Log.Warning($"[stats] couldn't be written, in the settings instead: {ex}"); }
        });
        return true;
    }
    /// <summary>Every frame: the counts saved now and then (not on every slap). now: unloading - what isn't written yet is, and waited for with all else.</summary>
    private void SaveStats(bool now = false) {
        knownCodes.SaveKnownCodes(now, now);
        if(now ? statsDirty || tally.Waiting : statsDirty && (DateTime.UtcNow - statsSavedAt).TotalSeconds >= 60) WriteCounts(now);
        // (unloading: in the settings as well - an older version run next knows only those, and whether the file could be written nobody waits to hear)
        if(countsFailed || now && countsAhead) { countsFailed = countsAhead = false; Save(); }
    }
}
