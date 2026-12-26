using System;
using System.Linq;
using Dalamud.Game.ClientState.Objects.Enums;

namespace GrabbySlappy;

// What the support log (SupportLog.cs) needs to know of the game: who somebody is in it, what's going on just now, and what an export says first.
public sealed partial class Plugin {
    // ---------------------------------------------------------------- who

    private (bool You, bool Test, ActorOne? Actor) LogActor(nint who) {
        if(who == Objects.LocalPlayer?.Address || Client.IsGPosing && who == GposeSelfCopy()?.Address) return (true, false, null);
        if(who == testClone) return (false, true, null);
        foreach(var a in actorsShown) if(a.Address == who) return (false, false, a);
        return default;
    }

    private string? LogPair(nint who) => RemoteFor(who)?.Uid;
    private Someone Who(RemotePlayer remote) => Who(remote.Owner != 0 ? remote.Owner : remote.BoundActor, remote.Uid);

    private static string Numbered(string kind, object who) => SupportLog.Now?.Named(kind, who) ?? kind;

    /// <summary>Someone in a log line, by their address.</summary>
    private Someone Who(nint actor) => new(NameOf(actor), AsOf(actor));
    private Someone Who(nint actor, string uid) => new(actor != 0 ? NameOf(actor) : "a pair", APair(uid).As);
    /// <summary>A pair by their code. (Any thread.)</summary>
    internal static Someone APair(string uid) => new(uid, Numbered("pair", uid));
    internal static Someone AnActor(ActorOne actor) => new(actor.Label, Numbered("actor", actor));

    private string AsOf(nint actor) {
        if(actor == 0) return "nobody";
        var real = PairOfCopy(actor) is var r and not 0 ? r : actor;
        var local = LogActor(real);
        if(local.You) return "you";
        if(local.Test) return "the test copy";
        if(local.Actor is { } a) return AnActor(a).As;
        if(LogPair(real) is { } uid) return APair(uid).As;
        foreach(var obj in Objects) {
            if(obj.Address != real) continue;
            // (GPose's copies have no id of their own: by where they are)
            object id = obj.GameObjectId is not (0 or 0xE0000000) ? obj.GameObjectId : real;
            return Numbered(obj.ObjectKind == ObjectKind.Pc ? "player" : "NPC", id);
        }
        return "somebody gone";
    }

    // ---------------------------------------------------------------- what's going on

    /// <summary>(Every frame, UI, last.) All that's going on, shown to the watch: what's new or over makes a line.</summary>
    private void WatchActions() {
        if(ActionWatch.Now is not { } watch) return;
        watch.Begin(clock.Elapsed.TotalSeconds);
        var me = SelfActor()?.Address ?? 0;
        if(me != 0) {
            if(SupportLog.Now is { LoggedOut: true } && Client.IsLoggedIn) SupportSession();
            watch.See(new("zone", 0, 0, (int)Client.TerritoryType, 0), 0, static (_, d) => $"in zone {d.What}");
            if(Client.IsGPosing) watch.See(new("gpose", 0, 0, 0, 0), 0, static (_, _) => "in GPose");
            if(phoneUp) watch.See(new("phone", 0, 0, 0, 0), 0, static (_, _) => "your phone's out");
            if(fightOn) watch.See(new("fight", 0, 0, 0, 0), 0, static (_, _) => "you're in a fight");
            if(fightMe.Down) watch.See(new("fight", 0, 0, 1, 0), 0, static (_, _) => "you're knocked out");
            if(hugOn != 0) watch.See(new("hug", me, hugOn, 0, 0), this, static (p, d) => $"{p.AsOf(d.Who)} hug {p.AsOf(d.Whom)}");
            WatchHands(watch, me, handsOwn);
        }
        foreach(var remote in remotes.Values) if(remote.Owner != 0) WatchHands(watch, remote.Owner, remote.Hands);
        foreach(var a in actorsShown) if(a.Address != 0) WatchHands(watch, a.Address, a.Hands);
        if(Client.IsGPosing) foreach(var (who, held) in gposeHands) WatchHands(watch, who, held);
        foreach(var (from, on, which, finger) in scene.Strokes)
            watch.See(new("hand dps", from, on, which * 2 + (finger ? 1 : 0), 0), this, static (p, d) =>
                (d.What & 1) != 0 ? $"{p.AsOf(d.Who)} fingering {p.AsOf(d.Whom)}" : $"{p.AsOf(d.Who)}, {WhichHand(d.What / 2)}: on {p.AsOf(d.Whom)}'s shaft");
        foreach(var (from, on, which, _) in scene.Dps)
            watch.See(new("dps", from, on, which, 0), this, static (p, d) => $"{p.AsOf(d.Who)} in {p.AsOf(d.Whom)}: {DpsNames[Math.Clamp(d.What, 0, DpsNames.Length - 1)]}");
        foreach(var (from, on, lick, _, _) in scene.Mouths)
            watch.See(new("oral", from, on, lick ? 1 : 0, 0), this, static (p, d) => $"{p.AsOf(d.Who)} and {p.AsOf(d.Whom)}: {(d.What != 0 ? "licking" : "blowjob")}");
        foreach(var (kisser, target, _, _, _) in scene.Kisses)
            watch.See(new("kiss", kisser, target, 0, 0), this, static (p, d) => $"{p.AsOf(d.Who)} kissing {p.AsOf(d.Whom)}");
        foreach(var carry in scene.Carries)
            watch.See(new("carry", carry.Carrier, carry.Carried, carry.Kind, carry.Drag ? 1 : 0), this, static (p, d) =>
                $"{p.AsOf(d.Who)} carrying {p.AsOf(d.Whom)}: {CarryData.Names[Math.Clamp(d.What, 0, CarryData.Names.Length - 1)]}{(d.Side != 0 ? ", moved by hand" : "")}");
        foreach(var (actor, _, toy) in toyboxNow)
            watch.See(new("toy", actor, toy.Target, toy.Kind, toy.Side * 2 + (toy.Motion ? 1 : 0)), this, static (p, d) =>
                $"{p.AsOf(d.Who)}, {WhichHand(d.Side / 2)}: {Toys[Math.Clamp(d.What, 0, ToyKinds - 1)].Name}{((d.Side & 1) != 0 ? $", going in {p.AsOf(d.Whom)}" : "")}");
        watch.End();
    }

    private const int WatchLeash = 1000, WatchTail = 1001, WatchSlap = 2000;   // (beside the parts' numbers)

    private void WatchHands(ActionWatch watch, nint who, HandHold?[] held) {
        foreach(var hold in held) {
            if(hold is not { Releasing: false, Test: false } || hold.Actor == 0 || hold.Finger || hold.Stroking || hold.Pat) continue;   // (those are hand DPS)
            var what = hold.Leash ? WatchLeash : hold.TailDrag ? WatchTail : hold.Slap ? WatchSlap + hold.Zone : hold.Zone;
            watch.See(new("hands", who, hold.Actor, what, hold.Side), this, static (p, d) => $"{p.AsOf(d.Who)}, {WhichHand(d.Side)}: " + d.What switch {
                WatchLeash => $"{p.AsOf(d.Whom)} on a leash",
                WatchTail => $"dragging {p.AsOf(d.Whom)} by the tail",
                >= WatchSlap => $"slaps {p.AsOf(d.Whom)}, {PartOf(d.What - WatchSlap)}",
                _ => $"on {p.AsOf(d.Whom)}, {PartOf(d.What)}",
            }, hold.Slap);
        }
    }

    private static string WhichHand(int side) => side == 0 ? "left hand" : "right hand";
    private static string PartOf(int zone) => zone >= 0 && zone < ZoneDef.All.Length ? ZoneDef.All[zone].Name : "skin";

    // ---------------------------------------------------------------- the sessions, and the file to send

    /// <summary>(First of all in the constructor.) From here on it's kept.</summary>
    private static void StartSupportLog() {
        SupportLog.Now = new(System.IO.Path.Combine(Interface.GetPluginConfigDirectory(), "support_log"), SupportVersions());
        ActionWatch.Now = new((area, line) => Log.Act(area, $"{new OurText(line)}"));
    }

    private static void StopSupportLog() {
        ActionWatch.Now = null;
        var log = SupportLog.Now;
        SupportLog.Now = null;
        log?.Dispose();
    }

    /// <summary>Another character's here: a file of their own.</summary>
    private static void SupportSession() {
        if(SupportLog.Now?.NewSession(SupportVersions()) is { } file) CrashNote.Now?.LogIs(file);
    }

    private static string SupportVersions() =>
        $"Slappy & Grabby {SettingsWindow.BuildVersion}, Dalamud {typeof(Dalamud.Plugin.IDalamudPluginInterface).Assembly.GetName().Version}, .NET {Environment.Version}, Windows {Environment.OSVersion.Version}";

    /// <summary>What an export says first. Only what's listed here goes in: no names, codes, paths, or anything typed.</summary>
    /// <param name="summary">The settings' own, as "Copy summary" copies it.</param>
    internal string SupportHeader(string summary) {
        var changed = SupportSettings.Changed(mainConfig, SettingsDefaults);
        return $"{summary}\n{SupportVersions()}\n{PluginsSaid()}\nPairs: {config.SyncPairs.Count}, near you: {remotes.Values.Count(r => r.Owner != 0)}\n\n" +
            $"Settings that aren't the defaults (sync key, codes, pairs, folders and anything typed are never in here):\n{(changed.Count == 0 ? "none" : string.Join("\n", changed))}";
    }
}
