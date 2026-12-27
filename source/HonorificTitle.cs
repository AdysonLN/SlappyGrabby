using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json;
using Dalamud.Game.ClientState.Conditions;

namespace GrabbySlappy;

/// <summary>One stat as an Honorific title (Settings.HonorificStats, by the stat): whether it's shown, and what it says then (none: as it comes).</summary>
public sealed class HonorificStat {
    public bool On;
    public string? Text;
}

// Your stats as your title, by the Honorific plugin: each stat with a message of its own (StatTitle.cs), shown as it goes up,
// or one after another. It's Honorific's from there - and the sync plugins', which pass your title on to your pairs. Off till you turn it on.
internal sealed class HonorificTitle(Settings mainConfig, Func<bool> honorificHere, Func<bool> selfLalafell) {
    internal const string Honorific = "Honorific";
    private const int TitleLookEvery = 1000, TitleRiseLookEvery = 100;
    // (the counts can go up several times a second, and each new title is sent on to every pair: Honorific itself holds back all but one in 5 seconds or so)
    private const int TitleAlwaysEvery = 10000, TitleRiseEvery = 1000;
    internal const int GlowOne = 1, GlowGradient = 2;

    internal enum TitleGroup { Slap, Hands, Leash, Kiss, Hug, Fight, Impact, Oral, Stroke, Undress, Cum, Climax }
    internal readonly record struct TitleStat(string Key, string Name, bool Adult, TitleGroup Group, string Message, Func<Settings, int> Read);
    internal static ReadOnlySpan<TitleStat> TitleStats => TitleChoices;
    private static readonly TitleStat[] TitleChoices = {
        new("SlapsGiven", "Slaps given", false, TitleGroup.Slap, "{count} slaps given", c => c.StatSlapsGiven),
        new("SlapsTaken", "Slaps taken", false, TitleGroup.Slap, "Slapped {count} times", c => c.StatSlapsTaken),
        new("HandsHeld", "Hands held", false, TitleGroup.Hands, "Held hands {count} times", c => c.StatHandsHeld),
        new("LeashesClipped", "Leashes clipped on", false, TitleGroup.Leash, "{count} leashes clipped on", c => c.StatLeashesClipped),
        new("TimesLeashed", "Times leashed", false, TitleGroup.Leash, "Leashed {count} times", c => c.StatTimesLeashed),
        new("KissesGiven", "Kisses given", false, TitleGroup.Kiss, "{count} kisses given", c => c.StatKissesGiven),
        new("KissesTaken", "Kisses received", false, TitleGroup.Kiss, "Kissed {count} times", c => c.StatKissesTaken),
        new("HugsGiven", "Hugs given", false, TitleGroup.Hug, "{count} hugs given", c => c.StatHugsGiven),
        new("HugsTaken", "Hugs received", false, TitleGroup.Hug, "Hugged {count} times", c => c.StatHugsTaken),
        new("Kills", "Kills", false, TitleGroup.Fight, "{count} kills", c => c.StatKills),
        new("Deaths", "Deaths", false, TitleGroup.Fight, "{count} deaths", c => c.StatDeaths),
        new("ImpactsGiven", "Impacts given", true, TitleGroup.Impact, "{count} impacts given", c => c.StatImpactsGiven),
        new("ImpactsTaken", "Impacts taken", true, TitleGroup.Impact, "{count} impacts taken", c => c.StatImpactsTaken),
        new("SucksGiven", "Sucks given", true, TitleGroup.Oral, "{count} sucks given", c => c.StatSucksGiven),
        new("SucksTaken", "Sucks taken", true, TitleGroup.Oral, "{count} sucks taken", c => c.StatSucksTaken),
        new("StrokesGiven", "Strokes given", true, TitleGroup.Stroke, "{count} strokes given", c => c.StatStrokesGiven),
        new("StrokesTaken", "Strokes received", true, TitleGroup.Stroke, "{count} strokes received", c => c.StatStrokesTaken),
        new("Undressed", "Undressed", true, TitleGroup.Undress, "Undressed {count} times", c => c.StatUndressed),
        new("Filled", "Filled", true, TitleGroup.Cum, "Filled {count} times", c => c.StatFilled),
        new("Came", "Came", true, TitleGroup.Cum, "Came {count} times", c => c.StatCame),
        new("Climaxes", "Climaxes", true, TitleGroup.Climax, "Climaxed {count} times", c => c.StatClimaxes),
    };

    private readonly TitleTurns titleTurns = new();
    private readonly int[] titleCounts = new int[TitleStats.Length];
    private readonly bool[] titleReady = new bool[TitleStats.Length];
    private string? titleSet;                 // (all of what Honorific has from us; null: none)
    private bool sendAgain;
    private (int, string, bool, bool, Vector3, int, Vector3, Vector3, int, int, bool) titleSetLook;
    private long titleSetAt, titleLookedAt, titleTypedAt;
    private Retry? titleRetry, takeOffRetry;

    internal bool Running => honorificHere();
    internal int Count(in TitleStat stat) => stat.Read(mainConfig);
    internal static string TitleMessage(Settings c, in TitleStat stat) => c.HonorificStats.GetValueOrDefault(stat.Key)?.Text ?? stat.Message;

    private static int TitleAt(string key) => Array.FindIndex(TitleChoices, s => s.Key == key);

    internal void TitlePicked(int which) => titleTurns.Show(which, Environment.TickCount64);

    internal void TitleTyped(int which) {
        titleTypedAt = Environment.TickCount64;
        titleTurns.Show(which, titleTypedAt + TitleLookEvery);   // (from when it's sent)
    }

    /// <summary>(Every frame, the plugin on or off) Honorific given your title when it's another - or taken back.</summary>
    internal void UpdateHonorificTitle() {
        var c = mainConfig;
        if(PluginStarts.Honorific()) ForgetTitle();
        if(!c.Enabled || !c.HonorificOn) {
            titleTurns.Forget();
            TakeTitleOff();
            return;
        }
        // (it lets go of a title whose character isn't there - between two zones: given again after)
        if(Objects.LocalPlayer == null || Conditions[ConditionFlag.BetweenAreas] || Conditions[ConditionFlag.BetweenAreas51]) { sendAgain = true; return; }
        var now = Environment.TickCount64;
        if(now - titleLookedAt < (c.HonorificAlways ? TitleLookEvery : TitleRiseLookEvery)) return;
        titleLookedAt = now;
        if(!Running) { ForgetTitle(); return; }

        var lalafell = selfLalafell();
        for(var i = 0; i < TitleStats.Length; i++) {
            ref readonly var stat = ref TitleStats[i];
            titleCounts[i] = Count(stat);
            titleReady[i] = c.HonorificStats.GetValueOrDefault(stat.Key) is { On: true } && !(stat.Adult && lalafell) && StatTitle.Made(TitleMessage(c, stat), titleCounts[i]).Problem.Length == 0;
        }
        var which = c.HonorificAlways ? titleTurns.Always(titleReady, TitleAt(c.HonorificLast), now, TitleAlwaysEvery)
            : titleTurns.Risen(titleCounts, titleReady, now, Math.Clamp(c.HonorificSeconds, 1, 5) * 1000);
        if(which < 0) { TakeTitleOff(); return; }
        c.HonorificLast = TitleStats[which].Key;
        if(titleRetry?.Rests(now / 1000d) == true) return;
        if(now - titleTypedAt < TitleLookEvery) return;   // (still being typed: not each letter sent)
        var message = TitleMessage(c, TitleStats[which]);
        var title = StatTitle.Made(message, titleCounts[which]).Text;

        var look = (which, message, c.HonorificUnder, c.HonorificColourOn, c.HonorificColour, c.HonorificGlowKind, c.HonorificGlow, c.HonorificGlow2, c.HonorificGradient, c.HonorificMotion, c.HonorificSupporter);
        if(!sendAgain && titleSet != null && look == titleSetLook && now - titleSetAt < (c.HonorificAlways ? TitleAlwaysEvery : TitleRiseEvery)) return;
        // (a gradient is Honorific's thanks to those who support it: only with that box ticked, as in Honorific)
        var gradient = c.HonorificGlowKind == GlowGradient && c.HonorificSupporter;
        var data = JsonSerializer.Serialize(new {
            Title = title, IsPrefix = !c.HonorificUnder,
            Color = c.HonorificColourOn ? Colour(c.HonorificColour) : null,
            Glow = c.HonorificGlowKind == GlowOne || gradient && c.HonorificGradient < 0 ? Colour(c.HonorificGlow) : null,
            Color3 = gradient && c.HonorificGradient < 0 ? Colour(c.HonorificGlow2) : null,
            GradientColourSet = gradient ? c.HonorificGradient : (int?)null,
            GradientAnimationStyle = gradient ? c.HonorificMotion : (int?)null,
        });
        if(!sendAgain && data == titleSet) { titleSetLook = look; return; }
        try {
            Interface.GetIpcSubscriber<int, string, object?>(Honorific + ".SetCharacterTitle").InvokeAction(0, data);
            (titleSet, titleSetLook, titleSetAt) = (data, look, now);
            sendAgain = false;
            titleRetry = takeOffRetry = null;
        } catch(Exception ex) {
            var first = titleRetry == null;
            (titleRetry ??= new Retry()).Failed(now / 1000d);
            if(first) Log.Warning($"[title] Honorific didn't take it: {ex}");
        }

        static object Colour(Vector3 v) => new { v.X, v.Y, v.Z };
    }

    private void ForgetTitle() {
        titleSet = null;
        titleRetry = takeOffRetry = null;
        sendAgain = false;
    }

    internal void Stop(LeftWhy why) {
        titleTurns.Forget();
        var last = why != LeftWhy.TurnedOff;   // (no more frames for this character)
        TakeTitleOff(last);
        if(last) ForgetTitle();
    }

    // Honorific adds IsOriginal and writes colours its own way. Compare the values, down to the glow.
    private readonly record struct TitleData(string? Title, bool? IsPrefix, bool IsOriginal, Vector3? Color, Vector3? Glow,
        Vector3? Color3, int? GradientColourSet, int? GradientAnimationStyle);
    private static readonly JsonSerializerOptions ReadTitle = new() { IncludeFields = true };

    internal void TakeTitleOff() => TakeTitleOff(false);

    /// <summary>Clearing our title lets Honorific choose yours again. Another plugin's stays.</summary>
    private void TakeTitleOff(bool last) {
        if(titleSet is not { } ours) return;
        var now = Environment.TickCount64 / 1000d;
        if(!last && (takeOffRetry?.Rests(now) == true || Objects.LocalPlayer == null)) return;
        try {
            var shown = Interface.GetIpcSubscriber<int, string>(Honorific + ".GetCharacterTitle").InvokeFunc(0);
            if(!string.IsNullOrEmpty(shown) && JsonSerializer.Deserialize<TitleData>(shown, ReadTitle) == JsonSerializer.Deserialize<TitleData>(ours, ReadTitle))
                Interface.GetIpcSubscriber<int, object?>(Honorific + ".ClearCharacterTitle").InvokeAction(0);
            titleSet = null;
            takeOffRetry = null;
        } catch(Exception ex) {
            sendAgain = true;
            var first = takeOffRetry == null;
            (takeOffRetry ??= new Retry()).Failed(now);
            if(first) Log.Warning($"[title] couldn't be taken off: {ex}");
        }
    }
}
