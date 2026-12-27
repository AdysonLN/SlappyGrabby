using System;
using System.Linq;
using Verb = GrabbySlappy.CommandTable.Verb;

namespace GrabbySlappy;

// What's typed after /slappy.
public sealed partial class Plugin {
    // every name it answers to (all open the settings)
    private static readonly string[] CommandNames = { "/slappy", "/grabby", "/slappygrabby", "/slappyandgrabby", "/slappy&grabby" };

    private void PoseRecordCommand(string label) {
        if(PoseRecorder.Now != null) { Chat.Print("[Slappy & Grabby] pose record: still at the last one."); return; }
        var clean = new string(label.Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_').Take(40).ToArray());
        new PoseRecorder(clean.Length > 0 ? clean : "pose", scene, filesAhead, SelfActor, () => hands, () => dpsActors.DpsPoseActors().Select(a => a.Address)).Start();
    }

    /// <summary>(Dev) how many stand-in actors the cum has on screen now - and how many pieces they carry.</summary>
    private void SayCumActors() {
        var (made, ready, shown, kept) = propModels.Liquids();
        var (flying, settling, strands) = shots.Counts();
        Chat.Print($"[Slappy & Grabby] cum actors: {shown} shown ({ready} ready, {made} made - {kept} of them for what's kept). Pieces: {keptFluid.Count} kept, {flying} flying, {settling} settling, {strands} strands.");
    }

    private void OnCommand(string args) {
        var arg = args.Trim();
        Log.Act("command", $"/slappy {new OurText(CommandWords.Known(arg))}");
        foreach(var (call, who, rest) in CommandTable.Matches(arg)) {
            if(who == CommandTable.Gate.Dev && !IsDev()) return;
            if(who == CommandTable.Gate.Tuning && !TuningAllowed()) return;
            switch(call) {
                case Verb.Tuning: tuningWindow.Toggle(); return;
                case Verb.Caffeine: CaffeineCommand(rest); return;
                case Verb.Loose: propBench.LooseCommand(rest); return;
                case Verb.CumActors: SayCumActors(); return;
                case Verb.Perf: if(rest.Length == 0) perfWindow.Toggle(); else perf.PerfCommand(rest); return;
                case Verb.Debug: DebugCommand(); return;
                case Verb.Mark: MarkCommand(); return;
                case Verb.Enable: EnabledCommand(arg); return;
                case Verb.Heart: hearts.HeartToggle(); return;
                case Verb.Climax: hearts.ClimaxCommand(); return;
                case Verb.Aim: hearts.CumAimCommand(); return;
                case Verb.Group: cumGroup.Toggle(); return;
                case Verb.ClearGroup: cumGroup.Clear(); return;
                case Verb.Cum: CumNowCommand(); return;
                case Verb.Floor: floorDebug.Toggle(); return;
                case Verb.Body: bodyView.Toggle(); return;
                case Verb.TestGpose: gposeWindow.GposeSettingsDebug(actorSettings); return;
                case Verb.Gape: TestGapeCommand(arg); return;
                case Verb.Belly: BellyCommand(); return;
                case Verb.PushOut: PushOutCommand(); return;
                case Verb.ClimaxTest: ClimaxTestCommand(); return;
                case Verb.Clean: CleanCommand(false); return;
                case Verb.Penis: PenisCommand(rest); return;
                case Verb.Firm: FirmCommand(arg); return;
                case Verb.CleanMe: CleanCommand(true); return;
                case Verb.Squirt: SquirtCommand(arg); return;
                case Verb.Milk: MilkCommand(arg); return;
                case Verb.FluidsStop: jets.FluidStop(); return;
                case Verb.Flood: FloodCommand(arg); return;
                case Verb.Dev: devWindow.Toggle(); return;
                case Verb.Key: DevKeyCommand(rest); return;
                case Verb.Stop: StopCommand(arg); return;
                case Verb.Move: statusNotes.ToggleMove(); return;
                case Verb.Dangle: dangleWindow.Toggle(); return;
                case Verb.Faces: idleFaceWindow.Toggle(); return;
                case Verb.Signs: signsWindow.Toggle(); return;
                case Verb.Status: characterStatus.Window.Toggle(); return;
                case Verb.StatusName: characterStatus.ByName(rest); return;
                case Verb.Props: rpWindow.Toggle(); return;
                case Verb.Bar: QuickBarToggle(); return;
                case Verb.BarSettings: quickBarWindow.OpenFor(-1); return;
                case Verb.Photo: PhotoCommand(); return;
                case Verb.SignsOff: signs.LowerSign(); return;
                case Verb.FaceRecord: faceRecorder.Toggle(); return;
                case Verb.FaceCapture: faceCaptureWindow.Toggle(); return;
                case Verb.Face: FaceByName(rest); return;
                case Verb.PoseRecord: PoseRecordCommand(rest); return;
                case Verb.Step: StepCommand(rest); return;
                case Verb.Sign: SignByName(rest); return;
                case Verb.EmoteRecord: emoteRecorder.Toggle(); return;
                case Verb.Emote: SignByName(rest); return;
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
                case Verb.Gpose: GposeCommand(); return;
                case Verb.Hold: holdHandsKey.Command(); return;
                case Verb.Yank: leashCommands.YankCommand(leashYanks); return;
                case Verb.Unleash: UnleashCommand(); return;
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
                case Verb.Carries: CarriesCommand(); return;
                case Verb.Leashes: LeashesCommand(); return;
                case Verb.Settings: optionsWindow.IsOpen = true; return;
                case Verb.Intro: introWindow.IsOpen = true; return;
                case Verb.Window: settingsWindow.Toggle(); return;
            }
        }
        Chat.Print("[Slappy & Grabby] /slappy - settings. /slappy leash [type] - a leash in your hands. /slappy leashes - who's on them. /slappy phone - the phone. /slappy cpose - the leash pose, or (holding hands / carrying) the next way of it. /slappy carry - pick your target up (a pair, or an NPC; up to 4), on them again: put down. /slappy carries - who you carry. /slappy tail - a hand takes your target's tail and, walking off, you drag them along by it (a pair, or an NPC; one at a time), on them again: let go. /slappy kiss target - a short kiss on your target (a pair is asked first). /slappy hug - your arms round your target (again: let go). /slappy balloon - your target goes on your retractable leash and floats above your hand like a balloon (again: back down; no target: everyone on your leash). /slappy sync (or animsync) - everyone in a DPS around you: their animations started over together. /slappy intro - the introduction again. /slappy gpose - the GPose window (your GPose target grabs and kisses; export the pose for Brio). /slappy handhold (or hold) - as the hold hands key on toggle: your target's hand taken, again on them: let go. /slappy yank - yank your leash. /slappy stop (or letgo) - let go of everything. /slappy unleash - slip off a pair's leash. /slappy move - drag the status notes where you want them. /slappy status - a status over your name (/slappy status <name>, /slappy status off). /slappy redress - back on, what the undress key took off. /slappy dangle - loose limbs on yourself. /slappy dress target - asks your target (a pair) to get dressed again. /slappy top <pussy | butthole | mouth> - DPS: yours into your target's (a pair); /slappy bot <...> - theirs into yours. /slappy dps - its settings (and, in GPose, who gives and receives). /slappy remote - the toy remote: buzz your target's toys (a pair is asked first) or set up your own; /slappy remote stop - your remote off. /slappy fight - invites your target (a pair) to a fight (an actor of yours: at once); /slappy fight leave - out of it. /slappy on / off / toggle - the whole plugin on or off. /slappy toys on / off - your toys (Intiface Central - the settings' Toys tab); /slappy toys stop - every toy stops at once, toys off. /slappy debug - more in the logs, for a bug report. /slappy mark - puts a mark in the support log when something goes wrong (Settings > Diagnostics saves it).");
    }

    private void CaffeineCommand(string arg) {
        if(tipsiness.Command(arg) is { } feels) Chat.Print($"[Slappy & Grabby] {feels}");
    }

    private void DebugCommand() {
        // (anyone: logging on / off - for a bug we can't see ourselves)
        config.DebugLog = !config.DebugLog;
        LoggingOn = config.DebugLog;
        Save();
        Chat.Print($"[Slappy & Grabby] debug logging {(config.DebugLog ? "on - /slappy debug again to turn it off" : "off")}");
    }

    private void MarkCommand() {
        Chat.Print(SupportLog.Now is { } log ? $"[Slappy & Grabby] mark {log.Mark()} is in the support log." : "[Slappy & Grabby] there's no support log right now.");
    }

    private void EnabledCommand(string arg) {
        // (the whole plugin on or off - as the switch in its window)
        var on = arg.Equals("toggle", StringComparison.OrdinalIgnoreCase) ? !config.Enabled : arg.Equals("on", StringComparison.OrdinalIgnoreCase);
        if(config.Enabled != on) { config.Enabled = on; Save(); }
        Chat.Print($"[Slappy & Grabby] {(on ? "on" : "off - /slappy on to turn it back on")}");
    }

    private void CumNowCommand() {
        // (the heart's Cum button)
        if(SelfActor() is null) Chat.Print("[Slappy & Grabby] not in the world right now");
        else if(climaxes.ClimaxOn) Chat.Print("[Slappy & Grabby] already coming");
        else hearts.CumCommand();
    }

    private void TestGapeCommand(string arg) {
        var hole = arg.Contains("anus", StringComparison.OrdinalIgnoreCase) || arg.Contains("ass", StringComparison.OrdinalIgnoreCase) || arg.Contains("butt", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        if(SelfLalafell) Chat.Print("[Slappy & Grabby] can't now");
        else { openHoles.GapeTest(hole); Chat.Print($"[Slappy & Grabby] your {(hole == 0 ? "pussy" : "anus")} is left open as if just used - it closes over about a minute"); }
    }

    private void BellyCommand() {
        if(SelfLalafell) Chat.Print("[Slappy & Grabby] can't now");
        else if(!config.BellyFills) Chat.Print("[Slappy & Grabby] \"Belly fills up\" is off (DPS window, Anus)");
        else {
            bellies.BellyFillAdd(config); bellies.BellyFillAdd(config); bellies.BellyFillAdd(config);   // (full)
            climaxes.SetHoleFilled(1, true);   // (the heart's Push out)
            Chat.Print("[Slappy & Grabby] your belly's full - /slappy test pushout (or the heart's Push out) lets it out");
        }
    }

    private void PushOutCommand() {
        if(!flood.FloodStart(1)) Chat.Print("[Slappy & Grabby] can't push out now - is your anus set up (Configure Holes)?");
        else climaxes.SetHoleFilled(1, false);
    }

    private void ClimaxTestCommand() {
        if(!climaxes.StartReceiver()) Chat.Print("[Slappy & Grabby] can't now");
        else {
            climaxCapture.CaptureStart(ReceiverBuild + ReceiverPeak + ReceiverAfter + 1);
            climaxes.ShootAtPeak();
        }
    }

    private void CleanCommand(bool self) {
        if(self) keptFluid.AskCleanSelf();
        else keptFluid.AskCleanAll();
        Chat.Print(self ? "[Slappy & Grabby] cleaned you up - /slappy clean for everything around" : "[Slappy & Grabby] all cleaned up");
    }

    private void PenisCommand(string rest) {
        var value = rest.Trim().TrimEnd('%');
        if(!penisModes.MeHasPenis) Chat.Print("[Slappy & Grabby] no penis on");
        else if(penisModes.PenisModeOf(SelfActor()!.Address) == PenisFlaccid) Chat.Print("[Slappy & Grabby] that one's a flaccid model - it only works on an erect one");
        else if(!float.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var hard) || !float.IsFinite(hard))
            Chat.Print("[Slappy & Grabby] /slappy penis 0-100 (0 soft, 100 hard)");
        else { hard = Math.Clamp(hard, 0f, 100f); shafts.PenisSetHard(hard / 100f); Chat.Print($"[Slappy & Grabby] penis {hard:0}% hard"); }
    }

    private void FirmCommand(string arg) {
        if(!penisModes.MeHasPenis) Chat.Print("[Slappy & Grabby] no penis on");
        else if(penisModes.PenisModeOf(SelfActor()!.Address) == PenisFlaccid) Chat.Print("[Slappy & Grabby] that one's a flaccid model - it only works on an erect one");
        else if(arg.Equals("soft", StringComparison.OrdinalIgnoreCase)) { shafts.PenisGoSoft(); Chat.Print("[Slappy & Grabby] soft - touching it (or /slappy hard) firms it up"); }
        else { shafts.PenisGoHard(); Chat.Print("[Slappy & Grabby] hard"); }
    }

    private void SquirtCommand(string arg) {
        jets.LoopJet(milk: false, arg.Contains("loop", StringComparison.OrdinalIgnoreCase));
        if(!jets.StartJet(0, milk: false)) Chat.Print("[Slappy & Grabby] can't squirt now - is the pussy's hole set up (Configure Holes), and Cum on?");
    }

    private void MilkCommand(string arg) {
        jets.LoopJet(milk: true, arg.Contains("loop", StringComparison.OrdinalIgnoreCase));
        if(!jets.StartJet(0, milk: true)) Chat.Print("[Slappy & Grabby] can't lactate now - is Cum on?");
    }

    private void FloodCommand(string arg) {
        var hole = arg.Contains("anus", StringComparison.OrdinalIgnoreCase) || arg.Contains("ass", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        if(!flood.FloodStart(hole, arg.Contains("extreme", StringComparison.OrdinalIgnoreCase))) Chat.Print($"[Slappy & Grabby] can't flood now - is the {(hole == 0 ? "pussy" : "anus")}'s hole set up (Configure Holes)?");
    }

    private void DevKeyCommand(string key) {
        config.DevKey = key;
        Save();
        if(IsDev()) Chat.Print("[Slappy & Grabby] dev tools on (/slappy dev).");
    }

    private void StopCommand(string arg) {
        interactionStop.StopAll("/slappy " + arg.ToLowerInvariant());
        Say("[Slappy & Grabby] let go of everything - hands, leashes, walking with anyone.");
    }

    private void PhotoCommand() {
        if(phone.IsOut) phoneSnap.Take();
        else Say("[Slappy & Grabby] take the phone out first: /slappy phone.");
    }

    private void GposeCommand() {
        dpsWindow.IsOpen = true;
        gposeWindow.OpenGposeDrawer();
    }

    private void UnleashCommand() {
        Say(consents.SlipLeashes() ? "[Slappy & Grabby] slipped off the leash - it can't go back on you for 30 seconds." : "[Slappy & Grabby] you aren't on anyone's leash.");
    }

    private void CarriesCommand() {
        if(carrying.CarryCount > 0) carrying.ToggleCarryWindow();
        else Say("[Slappy & Grabby] you aren't carrying anyone.");
    }

    private void LeashesCommand() {
        if(leashes.Count > 0) leashCommands.ToggleWindow();
        else Say("[Slappy & Grabby] nobody's on your leash.");
    }

    // ---- by name: /slappy face <name>, /slappy sign | emote | pose <name>

    private void FaceByName(string name) {
        var key = CommandWords.NameKey(name);
        if(key is "none" or "off" or "clear") { wornFace.Wear(0); Save(); Say("[Slappy & Grabby] face: none."); return; }
        var found = 0;
        foreach(var (id, look) in IdleLooks.Value) {
            var own = CommandWords.NameKey(look.Style.Name);
            if(own == key) { found = id; break; }
            if(found == 0 && own.StartsWith(key, StringComparison.Ordinal) && key.Length >= 3) found = id;
        }
        if(found == 0) { Say($"[Slappy & Grabby] no face called \"{name}\" - /slappy faces lists them."); return; }
        wornFace.Wear(found);
        if(phone.IsOut) phoneFaces.ShowYours();
        Save();
        Say($"[Slappy & Grabby] face: {IdleLooks.Value[found].Style.Name}.");
    }

    private void SignByName(string name) {
        var key = CommandWords.NameKey(name);
        if(key is "none" or "off" or "clear" or "stop") { if(phone.IsOut) phoneFaces.Pick(Gesture.None); else signs.LowerSign(); return; }
        var actor = SelfActor()?.Address ?? 0;
        var found = Gesture.None;
        for(var i = 1; i < GestureNames.Length; i++) {
            var kind = (Gesture)i;
            if(GestureNames[i].Length == 0 || !signSelection.SignShown(kind) || !SignAllowed(actor, kind)) continue;
            var own = CommandWords.NameKey(GestureNames[i]);
            if(own == key) { found = kind; break; }
            if(found == Gesture.None && own.StartsWith(key, StringComparison.Ordinal) && key.Length >= 3) found = kind;
        }
        if(found == Gesture.None) { Say($"[Slappy & Grabby] no sign called \"{name}\" - /slappy signs lists them."); return; }
        if(phone.IsOut) {
            // (the phone's out: its free hand's - the two-handed ones wait till it's away)
            if(!PhoneGesture(found)) { Say($"[Slappy & Grabby] {GestureNames[(int)found]} takes both hands - put the phone away first."); return; }
            phoneFaces.Pick(found);
        } else {
            pairEmotes.Stop();
            signSelection.PickSign(found);
        }
        Say($"[Slappy & Grabby] sign: {GestureNames[(int)found]}.");
    }
}
