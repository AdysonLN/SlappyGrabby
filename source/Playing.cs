using System;
using System.Collections.Generic;
using GameCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

namespace GrabbySlappy;

/// <summary>Inspects a character's currently playing ActionTimeline and Penumbra animation path and builds timeline groups.</summary>
internal sealed class Playing {
    internal const float TimelineFps = 30f;
    private readonly Dictionary<(nint, string), (double At, string File)> timelineResolved = ByAddress.Map<(nint, string), (double At, string File)>(k => k.Item1);

    /// <summary>Whose animation it shows: yours, or your target's.</summary>
    internal static nint TimelineWho(bool useTarget) {
        if(useTarget && Targets.Target is { } target && target.Address != 0) return target.Address;
        return SelfActor()?.Address ?? 0;
    }

    /// <summary>What they play now: its timeline's name, the game file, the file Penumbra plays for it.</summary>
    internal unsafe (string Key, string GamePath, string File) TimelineNowOf(nint actor) {
        if(actor == 0 || !Presence.Has(actor)) return (string.Empty, string.Empty, string.Empty);
        var timeline = &((GameCharacter*)actor)->Timeline;
        uint id = timeline->BaseOverride;
        if(id == 0) id = timeline->TimelineSequencer.TimelineIds[0];
        if(id == 0) return (string.Empty, string.Empty, string.Empty);
        var key = Data.GetExcelSheet<Lumina.Excel.Sheets.ActionTimeline>().GetRowOrDefault(id) is { } row ? row.Key.ExtractText() : $"#{id}";
        if(string.IsNullOrEmpty(key)) key = $"#{id}";
        var race = DrawnRace(actor, out _);
        var gamePath = key.StartsWith('#') ? string.Empty : $"chara/human/c{race:0000}/animation/a0001/bt_common/{key}.pap";
        var file = gamePath;
        if(gamePath.Length > 0) {
            var now = clock.Elapsed.TotalSeconds;
            if(timelineResolved.TryGetValue((actor, gamePath), out var known) && now - known.At < 2) file = known.File;
            else {
                try { file = Interface.GetIpcSubscriber<string, int, string>(ModPaths.ResolveGameObjectPath).InvokeFunc(gamePath, ((GameCharacter*)actor)->GameObject.ObjectIndex); }
                catch(Exception) { file = gamePath; }
                if(string.IsNullOrEmpty(file)) file = gamePath;
                if(timelineResolved.Count > 64) timelineResolved.Clear();
                timelineResolved[(actor, gamePath)] = (now, file);
            }
        }
        return (key, gamePath, file);
    }

    /// <summary>The ones held with them: them, and whoever's in a DPS with them (the partner - so the two stay together).</summary>
    internal static List<nint> TimelineGroup(nint who, Scene scene, nint copy, bool withPartner, nint watchedLead) {
        var group = new List<nint> { who };
        var watching = watchedLead != 0 && who == watchedLead;
        if(withPartner || watching) {
            // (the whole chain - everyone in a DPS with them, and on through those: a climax speeds them all up together)
            foreach(var a in DpsSpeeds.ChainOf(scene, who, withSelf: true)) if(!group.Contains(a)) group.Add(a);
            if(copy != 0 && !group.Contains(copy) && !watching) group.Add(copy);
        }
        return group;
    }

    /// <summary>Who they're paired with for the timeline: your copy if it's out - else whoever's in a DPS with them.</summary>
    internal static nint TimelinePartner(nint who, Scene scene, nint copy) {
        if(copy != 0 && who != copy && Presence.Has(copy)) return copy;
        return scene.Dps.With(who);
    }

    internal static string TimelineKeyOf(string file, string key) => file.Length > 0 ? file : key;
}
