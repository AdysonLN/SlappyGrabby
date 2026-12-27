using System;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Verb = GrabbySlappy.CommandTable.Verb;

namespace GrabbySlappy;

/// <summary>What's typed after /slappy, and whom it goes to.</summary>
internal sealed class SlashCommands(SlashCommands.Windows windows, SlashCommands.Developing dev, ActorSettings actorSettings, BodyCommands bodyCommands, NamedCommands namedCommands,
    SwitchCommands switchCommands, DpsCommands dpsCommands, LeashCommands leashCommands, LeashYanks leashYanks, ClimaxHearts hearts, CumGroup cumGroup, Jets jets, InteractionStop interactionStop,
    StatusNotes statusNotes, CharacterStatus characterStatus, QuickBar quickBar, Phone phone, PhoneSnap phoneSnap, Signs signs, Undressing undressing, UndressControls undressControls,
    OwnToys ownToys, Fight fight, Tumbling tumbling, Throwing throwing, Tipsiness tipsiness, HoldHandsKey holdHandsKey, Carrying carrying, TailDrag tailDrag, KissControls kissControls,
    LineUps lineUps, Hugging hugging, GrabTits grabTits) {
    /// <summary>The windows they open.</summary>
    internal sealed record Windows(SettingsWindow Main, Window Options, Window Intro, Window Dangle, Window Faces, Window Signs, Window Props, Window Games, QuickBarWindow QuickBar, Window Dps,
        GposeWindow Gpose, RemoteToyWindow RemoteToy);
    /// <summary>What's looked at and tried while something's made.</summary>
    internal sealed record Developing(DevKey Key, Window Window, Window Tuning, Window PerfWindow, Window FaceCapture, Window Timeline, Window Dps, Window HandDemo, Perf Perf, PropBench Props,
        Shots Shots, PropModels PropModels, FloorDebug Floor, BodyView Body, FaceRecorder FaceRecorder, EmoteRecorder EmoteRecorder, ClimaxCapture Capture, Action<string> Step, Action<string> RecordPose);

    // every name it answers to (all open the settings)
    private static readonly string[] CommandNames = { "/slappy", "/grabby", "/slappygrabby", "/slappyandgrabby", "/slappy&grabby" };

    internal void Listen() {
        foreach(var name in CommandNames)
            Commands.AddHandler(name, new CommandInfo((_, args) => OnCommand(args)) {
                HelpMessage = "Open Slappy & Grabby. /slappy on | off: toggle the plugin. /slappy stop (or letgo): release everything. /slappy clean: clear all nearby cum (clean me: yourself only). /slappy climax: toggle the climax heart controls. /slappy cum: climax now. /slappy soft | hard: set penis state (/slappy penis 0-100 for firmness). /slappy flood (extreme) (pussy | anus): push out. /slappy unleash: slip off a pair's leash. /slappy move: move on-screen status notes.",
                ShowInHelp = name == CommandNames[0],
            });
    }

    internal static void Unlisten() { foreach(var name in CommandNames) Commands.RemoveHandler(name); }

    private void OnCommand(string args) {
        var arg = args.Trim();
        Log.Act("command", $"/slappy {new OurText(CommandWords.Known(arg))}");
        foreach(var (call, who, rest) in CommandTable.Matches(arg)) {
            if(who == CommandTable.Gate.Dev && !dev.Key.IsDev()) return;
            if(who == CommandTable.Gate.Tuning && !dev.Key.TuningAllowed()) return;
            switch(call) {
                case Verb.Tuning: dev.Tuning.Toggle(); return;
                case Verb.Caffeine: if(tipsiness.Command(rest) is { } feels) Chat.Print($"[Slappy & Grabby] {feels}"); return;
                case Verb.Loose: dev.Props.LooseCommand(rest); return;
                case Verb.CumActors: dev.Shots.SayActors(dev.PropModels); return;
                case Verb.Perf: if(rest.Length == 0) dev.PerfWindow.Toggle(); else dev.Perf.PerfCommand(rest); return;
                case Verb.Debug: switchCommands.Debug(); return;
                case Verb.Mark: SwitchCommands.Mark(); return;
                case Verb.Enable: switchCommands.Enabled(arg); return;
                case Verb.Heart: hearts.HeartToggle(); return;
                case Verb.Climax: hearts.ClimaxCommand(); return;
                case Verb.Aim: hearts.CumAimCommand(); return;
                case Verb.Group: cumGroup.Toggle(); return;
                case Verb.ClearGroup: cumGroup.Clear(); return;
                case Verb.Cum: bodyCommands.CumNow(); return;
                case Verb.Floor: dev.Floor.Toggle(); return;
                case Verb.Body: dev.Body.Toggle(); return;
                case Verb.TestGpose: windows.Gpose.GposeSettingsDebug(actorSettings); return;
                case Verb.Gape: bodyCommands.Gape(arg); return;
                case Verb.Belly: bodyCommands.Belly(); return;
                case Verb.PushOut: bodyCommands.PushOut(); return;
                case Verb.ClimaxTest: bodyCommands.ClimaxTest(); return;
                case Verb.Clean: bodyCommands.Clean(false); return;
                case Verb.Penis: bodyCommands.Penis(rest); return;
                case Verb.Firm: bodyCommands.Firm(arg); return;
                case Verb.CleanMe: bodyCommands.Clean(true); return;
                case Verb.Squirt: bodyCommands.Squirt(arg); return;
                case Verb.Milk: bodyCommands.Milk(arg); return;
                case Verb.FluidsStop: jets.FluidStop(); return;
                case Verb.Flood: bodyCommands.FloodNow(arg); return;
                case Verb.Dev: dev.Window.Toggle(); return;
                case Verb.Key: switchCommands.Key(rest); return;
                case Verb.Stop: interactionStop.Command(arg); return;
                case Verb.Move: statusNotes.ToggleMove(); return;
                case Verb.Dangle: windows.Dangle.Toggle(); return;
                case Verb.Faces: windows.Faces.Toggle(); return;
                case Verb.Signs: windows.Signs.Toggle(); return;
                case Verb.Status: characterStatus.Window.Toggle(); return;
                case Verb.StatusName: characterStatus.ByName(rest); return;
                case Verb.Props: windows.Props.Toggle(); return;
                case Verb.Games: windows.Games.Toggle(); return;
                case Verb.Bar: quickBar.Toggle(); return;
                case Verb.BarSettings: windows.QuickBar.OpenFor(-1); return;
                case Verb.Photo: if(phone.IsOut) phoneSnap.Take(); else Say("[Slappy & Grabby] Take out the phone first with /slappy phone."); return;
                case Verb.SignsOff: signs.LowerSign(); return;
                case Verb.FaceRecord: dev.FaceRecorder.Toggle(); return;
                case Verb.FaceCapture: dev.FaceCapture.Toggle(); return;
                case Verb.Face: namedCommands.Face(rest); return;
                case Verb.PoseRecord: dev.RecordPose(rest); return;
                case Verb.Step: dev.Step(rest); return;
                case Verb.Sign: namedCommands.Sign(rest); return;
                case Verb.EmoteRecord: dev.EmoteRecorder.Toggle(); return;
                case Verb.Emote: namedCommands.Sign(rest); return;
                case Verb.Timeline: dev.Timeline.Toggle(); return;
                case Verb.DpsDev: dev.Dps.Toggle(); return;
                case Verb.Capture: dev.Capture.CaptureCommand(); return;
                case Verb.Skeletons: SkeletonFinder.Command(); return;
                case Verb.HandDemo: dev.HandDemo.Toggle(); return;
                case Verb.Redress: undressing.RedressCommand(); return;
                case Verb.DressTarget: undressControls.RedressTargetCommand(); return;
                case Verb.Toys: if(ownToys.ToysCommand(rest)) return; continue;
                case Verb.Remote: windows.RemoteToy.RemoteToyCommand(rest); return;
                case Verb.Dps: if(dpsCommands.DpsCommandText(rest)) return; continue;
                case Verb.Fight: fight.FightCommand(rest); return;
                case Verb.Drop: tumbling.RpDropAll(); return;
                case Verb.Count: dev.Props.RpCountCommand(); return;
                case Verb.PropTest: dev.Props.RpPropTest(rest); return;
                case Verb.Throw: throwing.RpThrowNow(rest); return;
                case Verb.Gpose: windows.Dps.IsOpen = true; windows.Gpose.OpenGposeDrawer(); return;
                case Verb.Hold: holdHandsKey.Command(); return;
                case Verb.Yank: leashCommands.YankCommand(leashYanks); return;
                case Verb.Unleash: leashCommands.UnleashCommand(); return;
                case Verb.Leash: leashCommands.LeashCommand(rest.Length == 0 ? null : rest); return;
                case Verb.Phone: phone.Toggle(); return;
                case Verb.ChangePose: leashCommands.ChangePose(); return;
                case Verb.Carry: carrying.CarryCommand(); return;
                case Verb.Tail: tailDrag.Command(); return;
                case Verb.Kiss: kissControls.Start(); return;
                case Verb.Sync: lineUps.SyncAll(); return;
                case Verb.KissTarget: kissControls.Timed(); return;
                case Verb.Hug: hugging.Start(); return;
                case Verb.GrabTits: grabTits.ToggleGrabTits(); return;
                case Verb.Balloon: leashCommands.BalloonCommand(); return;
                case Verb.Carries: carrying.CarriesCommand(); return;
                case Verb.Leashes: leashCommands.LeashesCommand(); return;
                case Verb.Settings: windows.Options.IsOpen = true; return;
                case Verb.Intro: windows.Intro.IsOpen = true; return;
                case Verb.Window: windows.Main.Toggle(); return;
            }
        }
        Chat.Print("[Slappy & Grabby] Commands: /slappy - main window. /slappy leash [type] - equip a leash. /slappy leashes - list leashed players. /slappy phone - toggle the phone. /slappy cpose - switch leash, hand-holding, or carry pose. /slappy carry - pick up or put down your target (pair or NPC; up to 4). /slappy carries - list who you're carrying. /slappy tail - grab and drag your target by the tail (pair or NPC; 1 at a time; use again to release). /slappy kiss target - briefly kiss your target (prompts pairs first). /slappy hug - hug your target (use again to let go). /slappy balloon - float your target above your hand on a retractable leash (use again to lower; no target applies to everyone on your leash). /slappy sync (or animsync) - restart nearby DPS animations together. /slappy intro - reopen the intro guide. /slappy gpose - open GPose controls (target grabs/kisses; Brio pose export). /slappy handhold (or hold) - hold or release your target's hand. /slappy yank - yank your leash. /slappy stop (or letgo) - release everything. /slappy unleash - slip off a pair's leash. /slappy move - reposition on-screen status notes. /slappy status - show a status over your name (/slappy status <name>, /slappy status off). /slappy redress - restore clothes removed by undress. /slappy dangle - loose limbs on yourself. /slappy dress target - ask your targeted pair to get dressed. /slappy top <pussy | butthole | mouth> - start DPS giving to your pair; /slappy bot <...> - receiving from them. /slappy dps - open DPS settings (and GPose giver/receiver setup). /slappy remote - open the toy remote to control a pair's toys (prompts first) or set up yours; /slappy remote stop - stop remote. /slappy fight - invite your targeted pair to a fight (your own actor: starts at once); /slappy fight leave - leave fight. /slappy on / off / toggle - enable or disable the plugin. /slappy toys on / off - toggle Intiface Central devices; /slappy toys stop - stop and disable all devices. /slappy debug - toggle debug logging for bug reports. /slappy mark - mark the support log when something goes wrong (Settings > Diagnostics saves it).");
    }
}
