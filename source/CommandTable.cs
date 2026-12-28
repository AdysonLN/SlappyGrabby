using System;
using System.Collections.Generic;
using System.Linq;

namespace GrabbySlappy;

// The first match wins. Toys and DPS can pass the text on to the next row.
internal static class CommandTable {
    internal enum Verb {
        Tuning, Caffeine, Loose, CumActors, Perf, Debug, Mark, Enable, Heart, Climax, Aim, Group, ClearGroup, Cum, Floor, Body, TestGpose,
        Gape, Belly, PushOut, ClimaxTest, Clean, Penis, Firm, CleanMe, Squirt, Milk, FluidsStop, Flood, Dev, Key, Stop, Move, Dangle,
        Faces, Signs, Status, StatusName, Props, Games, Bar, BarSettings, Photo, SignsOff, FaceRecord, FaceCapture, Face, PoseRecord, Step, Sign,
        EmoteRecord, Emote, Timeline, DpsDev, Capture, Skeletons, HandDemo, Redress, DressTarget, Toys, Remote, Dps, Fight, Drop, Count,
        PropTest, Throw, Gpose, Hold, Yank, Unleash, Leash, Phone, ChangePose, Carry, Tail, Kiss, Sync, KissTarget, Hug, GrabTits,
        Balloon, Carries, Leashes, Settings, Intro, Window,
    }

    internal enum Gate { Anyone, Dev, Tuning }
    private enum Form { Whole, Optional, Required, Prefix, Dps }
    private sealed record Row(Verb Call, string[] Words, Form How = Form.Whole, Gate Who = Gate.Anyone);
    private const string Top = "top", Bot = "bot";

    private static readonly Row[] Rows = [
        new(Verb.Tuning, ["tuning"], Who: Gate.Tuning),
        new(Verb.Caffeine, ["caffeine"], Form.Optional),
        new(Verb.Loose, ["prop dev"], Form.Optional, Gate.Dev),
        new(Verb.CumActors, ["cumactors"], Who: Gate.Dev),
        new(Verb.Perf, ["perf"], Form.Optional),
        new(Verb.Debug, ["debug"]),
        new(Verb.Mark, ["mark"]),
        new(Verb.Enable, ["on", "off", "toggle"]),
        new(Verb.Heart, ["climax"]),
        new(Verb.Climax, ["dps climax"]),
        new(Verb.Aim, ["cum aim", "aim cum"]),
        new(Verb.Group, ["group"]),
        new(Verb.ClearGroup, ["group clear"]),
        new(Verb.Cum, ["cum"]),
        new(Verb.Floor, ["test floor"]),
        new(Verb.Body, ["test body"]),
        new(Verb.TestGpose, ["test gpose"]),
        new(Verb.Gape, ["test gape"], Form.Prefix),
        new(Verb.Belly, ["test belly", "test fill"]),
        new(Verb.PushOut, ["test pushout", "test push out"]),
        new(Verb.ClimaxTest, ["climax test"]),
        new(Verb.Clean, ["clean", "clean all"]),
        new(Verb.Penis, ["penis"], Form.Prefix),
        new(Verb.Firm, ["soft", "hard"]),
        new(Verb.CleanMe, ["clean me"]),
        new(Verb.Squirt, ["squirt"], Form.Prefix),
        new(Verb.Milk, ["milk", "lactate"], Form.Prefix),
        new(Verb.FluidsStop, ["fluids stop"]),
        new(Verb.Flood, ["flood"], Form.Prefix),
        new(Verb.Dev, ["dev"], Who: Gate.Dev),
        new(Verb.Key, ["devkey"], Form.Required),
        new(Verb.Stop, ["stop", "letgo", "let go", "let go all", "letgoall"]),
        new(Verb.Move, ["move"]),
        new(Verb.Dangle, ["dangle"]),
        new(Verb.Faces, ["faces", "face"]),
        new(Verb.Signs, ["signs"]),
        new(Verb.Status, ["status"]),
        new(Verb.StatusName, ["status"], Form.Required),
        new(Verb.Props, ["props"]),
        new(Verb.Games, ["games"]),
        new(Verb.Bar, ["bar"]),
        new(Verb.BarSettings, ["bar settings"]),
        new(Verb.Photo, ["photo"]),
        new(Verb.SignsOff, ["signs off"]),
        // The recorders take these exact words before the name lookups, even for someone without the key.
        new(Verb.FaceRecord, ["face record"], Who: Gate.Dev),
        new(Verb.FaceCapture, ["face capture"], Who: Gate.Dev),
        new(Verb.Face, ["face"], Form.Required),
        new(Verb.PoseRecord, ["pose record"], Form.Optional, Gate.Tuning),
        new(Verb.Step, ["step"], Form.Optional, Gate.Tuning),
        new(Verb.Sign, ["sign", "pose"], Form.Required),
        new(Verb.EmoteRecord, ["emote record"], Who: Gate.Dev),
        new(Verb.Emote, ["emote"], Form.Required),
        new(Verb.Timeline, ["timeline"], Who: Gate.Dev),
        new(Verb.DpsDev, ["dps dev"]),
        new(Verb.Capture, ["capture"], Who: Gate.Dev),
        new(Verb.Skeletons, ["skeletons"], Who: Gate.Dev),
        new(Verb.HandDemo, ["hand demo"], Who: Gate.Dev),
        new(Verb.Redress, ["redress", "dress"]),
        new(Verb.DressTarget, ["dress target", "redress target"]),
        new(Verb.Toys, ["toys"], Form.Required),
        new(Verb.Remote, ["remote"], Form.Optional),
        // DPS tries the whole line, including bare spots. Only these first words may go in the log.
        new(Verb.Dps, ["dps", Top, Bot], Form.Dps),
        new(Verb.Fight, ["fight"], Form.Optional),
        new(Verb.Drop, ["drop"]),
        new(Verb.Count, ["prop count"], Who: Gate.Dev),
        new(Verb.PropTest, ["prop test"], Form.Prefix, Gate.Dev),
        new(Verb.Throw, ["throw"], Form.Prefix),
        new(Verb.Gpose, ["gpose"]),
        new(Verb.Hold, ["hold", "handhold"]),
        new(Verb.Yank, ["yank"]),
        new(Verb.Unleash, ["unleash"]),
        new(Verb.Leash, ["leash"], Form.Optional),
        new(Verb.Phone, ["phone"]),
        new(Verb.ChangePose, ["cpose"]),
        new(Verb.Carry, ["carry"]),
        new(Verb.Tail, ["tail"]),
        new(Verb.Kiss, ["kiss"]),
        new(Verb.Sync, ["sync", "animsync", "animationsync"]),
        new(Verb.KissTarget, ["kiss target"]),
        new(Verb.Hug, ["hug", "hug target"]),
        new(Verb.GrabTits, ["grabtits", "grab tits"]),
        new(Verb.Balloon, ["balloon"]),
        new(Verb.Carries, ["carries"]),
        new(Verb.Leashes, ["leashes"]),
        new(Verb.Settings, ["settings", "config"]),
        new(Verb.Intro, ["intro", "introduction"]),
        new(Verb.Window, [""]),
    ];

    // The tiles show the first spelling of a command.
    private static readonly Dictionary<Verb, string> Labels = Rows.ToDictionary(row => row.Call, row => "/slappy " + row.Words[0]);
    internal static string Text(Verb call) => Labels[call];
    internal static string DpsText(bool bottom, string spot) => $"/slappy {(bottom ? Bot : Top)} {spot}";

    internal static IEnumerable<string> FirstWords() {
        foreach(var row in Rows)
            foreach(var words in row.Words)
                if(words.Length != 0) yield return words.Split(' ', 2)[0];
    }

    internal static IEnumerable<(Verb Call, Gate Who, string Argument)> Matches(string arg) {
        arg = arg.Trim();
        foreach(var row in Rows) {
            if(row.How == Form.Dps) {
                yield return (row.Call, row.Who, arg);
                continue;
            }
            foreach(var words in row.Words) {
                if(!arg.StartsWith(words, StringComparison.OrdinalIgnoreCase)) continue;
                // A prefix can run straight into the value. Throw and prop test take even the leading spaces.
                if(row.How == Form.Prefix) yield return (row.Call, row.Who, arg[words.Length..]);
                else if(arg.Length == words.Length) {
                    if(row.How != Form.Required) yield return (row.Call, row.Who, string.Empty);
                } else if(row.How != Form.Whole && arg[words.Length] == ' ')
                    yield return (row.Call, row.Who, arg[words.Length..].Trim());
            }
        }
    }
}
