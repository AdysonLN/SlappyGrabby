using System;
using Verb = GrabbySlappy.CommandTable.Verb;

namespace GrabbySlappy;

// What's typed after /slappy.
public sealed partial class Plugin {
    // every name it answers to (all open the settings)
    private static readonly string[] CommandNames = { "/slappy", "/grabby", "/slappygrabby", "/slappyandgrabby", "/slappy&grabby" };

    private void OnCommand(string args) {
        var arg = args.Trim();
        Log.Act("command", $"/slappy {new OurText(CommandWords.Known(arg))}");
        foreach(var (call, who, rest) in CommandTable.Matches(arg)) {
            if(who == CommandTable.Gate.Dev && !devKey.IsDev()) return;
            if(who == CommandTable.Gate.Tuning && !devKey.TuningAllowed()) return;
            switch(call) {
                case Verb.Tuning: tuningWindow.Toggle(); return;
                case Verb.Caffeine: if(tipsiness.Command(rest) is { } feels) Chat.Print($"[Slappy & Grabby] {feels}"); return;
                case Verb.Loose: propBench.LooseCommand(rest); return;
                case Verb.CumActors: shots.SayActors(propModels); return;
                case Verb.Perf: if(rest.Length == 0) perfWindow.Toggle(); else perf.PerfCommand(rest); return;
                case Verb.Debug: switchCommands.Debug(); return;
                case Verb.Mark: SwitchCommands.Mark(); return;
                case Verb.Enable: switchCommands.Enabled(arg); return;
                case Verb.Heart: hearts.HeartToggle(); return;
                case Verb.Climax: hearts.ClimaxCommand(); return;
                case Verb.Aim: hearts.CumAimCommand(); return;
                case Verb.Group: cumGroup.Toggle(); return;
                case Verb.ClearGroup: cumGroup.Clear(); return;
                case Verb.Cum: bodyCommands.CumNow(); return;
                case Verb.Floor: floorDebug.Toggle(); return;
                case Verb.Body: bodyView.Toggle(); return;
                case Verb.TestGpose: gposeWindow.GposeSettingsDebug(actorSettings); return;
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
                case Verb.Dev: devWindow.Toggle(); return;
                case Verb.Key: switchCommands.Key(rest); return;
                case Verb.Stop: interactionStop.Command(arg); return;
                case Verb.Move: statusNotes.ToggleMove(); return;
                case Verb.Dangle: dangleWindow.Toggle(); return;
                case Verb.Faces: faceWindow.Toggle(); return;
                case Verb.Signs: signsWindow.Toggle(); return;
                case Verb.Status: characterStatus.Window.Toggle(); return;
                case Verb.StatusName: characterStatus.ByName(rest); return;
                case Verb.Props: rpWindow.Toggle(); return;
                case Verb.Bar: quickBar.Toggle(); return;
                case Verb.BarSettings: quickBarWindow.OpenFor(-1); return;
                case Verb.Photo: if(phone.IsOut) phoneSnap.Take(); else Say("[Slappy & Grabby] take the phone out first: /slappy phone."); return;
                case Verb.SignsOff: signs.LowerSign(); return;
                case Verb.FaceRecord: faceRecorder.Toggle(); return;
                case Verb.FaceCapture: faceCaptureWindow.Toggle(); return;
                case Verb.Face: namedCommands.Face(rest); return;
                case Verb.PoseRecord: PoseRecorder.Command(rest, scene, filesAhead, holds, dpsActors); return;
                case Verb.Step: frames.StepCommand(rest); return;
                case Verb.Sign: namedCommands.Sign(rest); return;
                case Verb.EmoteRecord: emoteRecorder.Toggle(); return;
                case Verb.Emote: namedCommands.Sign(rest); return;
                case Verb.Timeline: timelineWindow.Toggle(); return;
                case Verb.DpsDev: dpsDevWindow.Toggle(); return;
                case Verb.Capture: climaxCapture.CaptureCommand(); return;
                case Verb.Skeletons: SkeletonFinder.Command(); return;
                case Verb.HandDemo: handDemoWindow.Toggle(); return;
                case Verb.Redress: undressing.RedressCommand(); return;
                case Verb.DressTarget: undressControls.RedressTargetCommand(); return;
                case Verb.Toys: if(ownToys.ToysCommand(rest)) return; continue;
                case Verb.Remote: remoteToyWindow.RemoteToyCommand(rest); return;
                case Verb.Dps: if(dpsCommands.DpsCommandText(rest)) return; continue;
                case Verb.Fight: fight.FightCommand(rest); return;
                case Verb.Drop: tumbling.RpDropAll(); return;
                case Verb.Count: propBench.RpCountCommand(); return;
                case Verb.PropTest: propBench.RpPropTest(rest); return;
                case Verb.Throw: throwing.RpThrowNow(rest); return;
                case Verb.Gpose: dpsWindow.IsOpen = true; gposeWindow.OpenGposeDrawer(); return;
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
                case Verb.Settings: optionsWindow.IsOpen = true; return;
                case Verb.Intro: introWindow.IsOpen = true; return;
                case Verb.Window: settingsWindow.Toggle(); return;
            }
        }
        Chat.Print("[Slappy & Grabby] /slappy - settings. /slappy leash [type] - a leash in your hands. /slappy leashes - who's on them. /slappy phone - the phone. /slappy cpose - the leash pose, or (holding hands / carrying) the next way of it. /slappy carry - pick your target up (a pair, or an NPC; up to 4), on them again: put down. /slappy carries - who you carry. /slappy tail - a hand takes your target's tail and, walking off, you drag them along by it (a pair, or an NPC; one at a time), on them again: let go. /slappy kiss target - a short kiss on your target (a pair is asked first). /slappy hug - your arms round your target (again: let go). /slappy balloon - your target goes on your retractable leash and floats above your hand like a balloon (again: back down; no target: everyone on your leash). /slappy sync (or animsync) - everyone in a DPS around you: their animations started over together. /slappy intro - the introduction again. /slappy gpose - the GPose window (your GPose target grabs and kisses; export the pose for Brio). /slappy handhold (or hold) - as the hold hands key on toggle: your target's hand taken, again on them: let go. /slappy yank - yank your leash. /slappy stop (or letgo) - let go of everything. /slappy unleash - slip off a pair's leash. /slappy move - drag the status notes where you want them. /slappy status - a status over your name (/slappy status <name>, /slappy status off). /slappy redress - back on, what the undress key took off. /slappy dangle - loose limbs on yourself. /slappy dress target - asks your target (a pair) to get dressed again. /slappy top <pussy | butthole | mouth> - DPS: yours into your target's (a pair); /slappy bot <...> - theirs into yours. /slappy dps - its settings (and, in GPose, who gives and receives). /slappy remote - the toy remote: buzz your target's toys (a pair is asked first) or set up your own; /slappy remote stop - your remote off. /slappy fight - invites your target (a pair) to a fight (an actor of yours: at once); /slappy fight leave - out of it. /slappy on / off / toggle - the whole plugin on or off. /slappy toys on / off - your toys (Intiface Central - the settings' Toys tab); /slappy toys stop - every toy stops at once, toys off. /slappy debug - more in the logs, for a bug report. /slappy mark - puts a mark in the support log when something goes wrong (Settings > Diagnostics saves it).");
    }
}
