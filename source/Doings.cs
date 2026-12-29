using System;
using System.Collections.Generic;

namespace GrabbySlappy;

/// <summary>Reports active plugin interactions each frame to the action watch so starts and ends are logged.</summary>
internal sealed class Doings(Scene scene, Names names, Holds holds, Phone phone, Fight fight, Hugging hugging, Toybox toybox,
    Dictionary<string, RemotePlayer>.ValueCollection pairs, Actors ownActors) {
    /// <summary>(Every frame, UI, last.) All that's going on, shown to the watch: what's new or over makes a line.</summary>
    internal void WatchActions() {
        if(ActionWatch.Now is not { } watch) return;
        watch.Begin(clock.Elapsed.TotalSeconds);
        var me = SelfActor()?.Address ?? 0;
        if(me != 0) {
            if(SupportLog.Now is { LoggedOut: true } && Client.IsLoggedIn) SupportSessions.Next();
            watch.See(new("zone", 0, 0, (int)Client.TerritoryType, 0), 0, static (_, d) => $"in zone {d.What}");
            if(Client.IsGPosing) watch.See(new("gpose", 0, 0, 0, 0), 0, static (_, _) => "in GPose");
            if(phone.IsOut) watch.See(new("phone", 0, 0, 0, 0), 0, static (_, _) => "your phone's out");
            if(fight.On) watch.See(new("fight", 0, 0, 0, 0), 0, static (_, _) => "you're in a fight");
            if(fight.Down) watch.See(new("fight", 0, 0, 1, 0), 0, static (_, _) => "you're knocked out");
            if(hugging.Target != 0) watch.See(new("hug", me, hugging.Target, 0, 0), names, static (p, d) => $"{p.AsOf(d.Who)} hug {p.AsOf(d.Whom)}");
            WatchHands(watch, me, holds.Own);
        }
        foreach(var remote in pairs) if(remote.Owner != 0) WatchHands(watch, remote.Owner, remote.Hands);
        foreach(var a in ownActors.Shown) if(a.Address != 0) WatchHands(watch, a.Address, a.Hands);
        if(Client.IsGPosing) foreach(var (who, held) in holds.Others) WatchHands(watch, who, held);
        foreach(var (from, on, which, finger) in scene.Strokes)
            watch.See(new("hand dps", from, on, which * 2 + (finger ? 1 : 0), 0), names, static (p, d) =>
                (d.What & 1) != 0 ? $"{p.AsOf(d.Who)} fingering {p.AsOf(d.Whom)}" : $"{p.AsOf(d.Who)}, {WhichHand(d.What / 2)}: on {p.AsOf(d.Whom)}'s shaft");
        foreach(var (from, on, which, _) in scene.Dps)
            watch.See(new("dps", from, on, which, 0), names, static (p, d) => $"{p.AsOf(d.Who)} in {p.AsOf(d.Whom)}: {DpsNames[Math.Clamp(d.What, 0, DpsNames.Length - 1)]}");
        foreach(var (from, on, lick, _, _) in scene.Mouths)
            watch.See(new("oral", from, on, lick ? 1 : 0, 0), names, static (p, d) => $"{p.AsOf(d.Who)} and {p.AsOf(d.Whom)}: {(d.What != 0 ? "licking" : "blowjob")}");
        foreach(var (kisser, target, _, _, _) in scene.Kisses)
            watch.See(new("kiss", kisser, target, 0, 0), names, static (p, d) => $"{p.AsOf(d.Who)} kissing {p.AsOf(d.Whom)}");
        foreach(var carry in scene.Carries)
            watch.See(new("carry", carry.Carrier, carry.Carried, carry.Kind, carry.Drag ? 1 : 0), names, static (p, d) =>
                $"{p.AsOf(d.Who)} carrying {p.AsOf(d.Whom)}: {CarryData.Names[Math.Clamp(d.What, 0, CarryData.Names.Length - 1)]}{(d.Side != 0 ? ", moved by hand" : "")}");
        foreach(var (actor, _, toy) in toybox.Now)
            watch.See(new("toy", actor, toy.Target, toy.Kind, toy.Side * 2 + (toy.Motion ? 1 : 0)), names, static (p, d) =>
                $"{p.AsOf(d.Who)}, {WhichHand(d.Side / 2)}: {Toys[Math.Clamp(d.What, 0, ToyCount - 1)].Name}{((d.Side & 1) != 0 ? $", going in {p.AsOf(d.Whom)}" : "")}");
        watch.End();
    }

    private const int WatchLeash = 1000, WatchTail = 1001, WatchSlap = 2000, WatchAway = 3000;   // (beside the parts' numbers)

    private void WatchHands(ActionWatch watch, nint who, HandSlots held) {
        foreach(var hold in held) {
            if(hold is not { Releasing: false, Test: false } || hold.Actor == 0 || hold.Finger || hold.Stroking || hold.Pat) continue;   // (those are hand DPS)
            // (Away alone is also an arm still being looked for; a pair's told arm keeps an old FarFor: only the plain reach check's own)
            if(hold.Away && hold.Arm.FarFor > 0 && hold.Arm.Told == null) watch.See(new("hands", who, hold.Actor, WatchAway, hold.Side), names, static (p, d) => $"{p.AsOf(d.Who)}, {WhichHand(d.Side)}: out of reach of {p.AsOf(d.Whom)}");
            var what = hold.Leash ? WatchLeash : hold.TailDrag ? WatchTail : hold.Slap ? WatchSlap + hold.Zone : hold.Zone;
            watch.See(new("hands", who, hold.Actor, what, hold.Side), names, static (p, d) => $"{p.AsOf(d.Who)}, {WhichHand(d.Side)}: " + d.What switch {
                WatchLeash => $"{p.AsOf(d.Whom)} on a leash",
                WatchTail => $"dragging {p.AsOf(d.Whom)} by the tail",
                >= WatchSlap => $"slaps {p.AsOf(d.Whom)}, {PartOf(d.What - WatchSlap)}",
                _ => $"on {p.AsOf(d.Whom)}, {PartOf(d.What)}",
            }, hold.Slap);
        }
    }

    private static string WhichHand(int side) => side == 0 ? "left hand" : "right hand";
    private static string PartOf(int zone) => zone >= 0 && zone < ZoneDef.All.Length ? ZoneDef.All[zone].Name : "skin";
}

// The versions and the crash note need the game. SupportLog.cs also builds without it.
/// <summary>Starts, rotates, and stops support log sessions and formats their version and settings headers.</summary>
internal static partial class SupportSessions {
    /// <summary>Another character's here: a file of their own.</summary>
    internal static void Next() {
        if(SupportLog.Now?.NewSession(Versions()) is { } file) CrashNote.Now?.LogIs(file);
    }

    internal static string Versions() =>
        $"Slappy & Grabby {PluginInfo.BuildVersion}, Dalamud {typeof(Dalamud.Plugin.IDalamudPluginInterface).Assembly.GetName().Version}, .NET {Environment.Version}, Windows {Environment.OSVersion.Version}, game in {Client.ClientLanguage}";
}
