using System;
using System.Linq;

namespace GrabbySlappy;

// What's typed after /slappy.
public sealed partial class Plugin {
    // every name it answers to (all open the settings)
    private static readonly string[] CommandNames = { "/slappy", "/grabby", "/slappygrabby", "/slappyandgrabby", "/slappy&grabby" };

    private void PoseRecordCommand(string label) {
        if(PoseRecorder.Now != null) { Chat.Print("[Slappy & Grabby] pose record: still at the last one."); return; }
        var clean = new string(label.Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_').Take(40).ToArray());
        new PoseRecorder(clean.Length > 0 ? clean : "pose", scene, filesAhead, SelfActor, () => hands, () => DpsPoseActors().Select(a => a.Address)).Start();
    }

    private void OnCommand(string args) {
        var arg = args.Trim();
        Log.Act("command", $"/slappy {new OurText(CommandWords.Known(arg))}");
        // (the dev's tools: only for the dev's character)
        if(arg.Equals("tuning", StringComparison.OrdinalIgnoreCase)) { if(TuningAllowed()) tuningWindow.Toggle(); }
        else if(arg.Equals("caffeine", StringComparison.OrdinalIgnoreCase) || arg.StartsWith("caffeine ", StringComparison.OrdinalIgnoreCase)) { if(tipsiness.Command(arg[8..].Trim()) is { } feels) Chat.Print($"[Slappy & Grabby] {feels}"); }
        else if(arg.Equals("prop dev", StringComparison.OrdinalIgnoreCase) || arg.StartsWith("prop dev ", StringComparison.OrdinalIgnoreCase)) LooseCommand(arg[8..].Trim());
        else if(arg.Equals("cumactors", StringComparison.OrdinalIgnoreCase)) { if(IsDev()) SayCumActors(); }
        else if(arg.Equals("perf", StringComparison.OrdinalIgnoreCase) || arg.StartsWith("perf ", StringComparison.OrdinalIgnoreCase)) PerfCommand(arg[4..].Trim());
        else if(arg.Equals("debug", StringComparison.OrdinalIgnoreCase)) {
            // (anyone: logging on / off - for a bug we can't see ourselves)
            config.DebugLog = !config.DebugLog;
            LoggingOn = config.DebugLog;
            Save();
            Chat.Print($"[Slappy & Grabby] debug logging {(config.DebugLog ? "on - /slappy debug again to turn it off" : "off")}");
        }
        else if(arg.Equals("mark", StringComparison.OrdinalIgnoreCase)) Chat.Print(SupportLog.Now is { } log ? $"[Slappy & Grabby] mark {log.Mark()} is in the support log." : "[Slappy & Grabby] there's no support log right now.");
        else if(arg.Equals("on", StringComparison.OrdinalIgnoreCase) || arg.Equals("off", StringComparison.OrdinalIgnoreCase) || arg.Equals("toggle", StringComparison.OrdinalIgnoreCase)) {
            // (the whole plugin on or off - as the switch in its window)
            var on = arg.Equals("toggle", StringComparison.OrdinalIgnoreCase) ? !config.Enabled : arg.Equals("on", StringComparison.OrdinalIgnoreCase);
            if(config.Enabled != on) { config.Enabled = on; Save(); }
            Chat.Print($"[Slappy & Grabby] {(on ? "on" : "off - /slappy on to turn it back on")}");
        }
        else if(arg.Equals("climax", StringComparison.OrdinalIgnoreCase)) HeartToggle();
        else if(arg.Equals("dps climax", StringComparison.OrdinalIgnoreCase)) ClimaxCommand();
        else if(arg.Equals("cum aim", StringComparison.OrdinalIgnoreCase) || arg.Equals("aim cum", StringComparison.OrdinalIgnoreCase)) CumAimCommand();
        else if(arg.Equals("group", StringComparison.OrdinalIgnoreCase)) cumGroup.Toggle();
        else if(arg.Equals("group clear", StringComparison.OrdinalIgnoreCase)) cumGroup.Clear();
        else if(arg.Equals("cum", StringComparison.OrdinalIgnoreCase)) {
            // (the heart's Cum button)
            if(SelfActor() is not { } meCum) Chat.Print("[Slappy & Grabby] not in the world right now");
            else if(ClimaxOn) Chat.Print("[Slappy & Grabby] already coming");
            else CumCommand();
        }
        else if(arg.Equals("test floor", StringComparison.OrdinalIgnoreCase)) floorDebug.Toggle();
        else if(arg.Equals("test body", StringComparison.OrdinalIgnoreCase)) BodyViewToggle();
        else if(arg.Equals("test gpose", StringComparison.OrdinalIgnoreCase)) GposeSettingsDebug();
        else if(arg.StartsWith("test gape", StringComparison.OrdinalIgnoreCase)) {
            var hole = arg.Contains("anus", StringComparison.OrdinalIgnoreCase) || arg.Contains("ass", StringComparison.OrdinalIgnoreCase) || arg.Contains("butt", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            if(SelfLalafell) Chat.Print("[Slappy & Grabby] can't now");
            else { openHoles.GapeTest(hole); Chat.Print($"[Slappy & Grabby] your {(hole == 0 ? "pussy" : "anus")} is left open as if just used - it closes over about a minute"); }
        }
        else if(arg.Equals("test belly", StringComparison.OrdinalIgnoreCase) || arg.Equals("test fill", StringComparison.OrdinalIgnoreCase)) {
            if(SelfLalafell) Chat.Print("[Slappy & Grabby] can't now");
            else if(!config.BellyFills) Chat.Print("[Slappy & Grabby] \"Belly fills up\" is off (DPS window, Anus)");
            else {
                bellies.BellyFillAdd(config); bellies.BellyFillAdd(config); bellies.BellyFillAdd(config);   // (full)
                holeFilled[1] = true;   // (the heart's Push out)
                Chat.Print("[Slappy & Grabby] your belly's full - /slappy test pushout (or the heart's Push out) lets it out");
            }
        }
        else if(arg.Equals("test pushout", StringComparison.OrdinalIgnoreCase) || arg.Equals("test push out", StringComparison.OrdinalIgnoreCase)) {
            if(!FloodStart(1)) Chat.Print("[Slappy & Grabby] can't push out now - is your anus set up (Configure Holes)?");
            else holeFilled[1] = false;
        }
        else if(arg.Equals("climax test", StringComparison.OrdinalIgnoreCase)) {
            if(!ReceiverClimaxStart()) Chat.Print("[Slappy & Grabby] can't now");
            else {
                CaptureStart(ReceiverBuild + ReceiverPeak + ReceiverAfter + 1);
                if(MeHasPenis) receiverShootAt = clock.Elapsed.TotalSeconds + ReceiverBuild;   // (shooting as it hits)
            }
        }
        else if(arg.Equals("clean", StringComparison.OrdinalIgnoreCase) || arg.Equals("clean all", StringComparison.OrdinalIgnoreCase)) {
            keptFluid.AskCleanAll();
            Chat.Print("[Slappy & Grabby] all cleaned up");
        }
        else if(arg.StartsWith("penis", StringComparison.OrdinalIgnoreCase)) {
            var value = arg.Length > 5 ? arg[5..].Trim().TrimEnd('%') : string.Empty;
            if(!MeHasPenis) Chat.Print("[Slappy & Grabby] no penis on");
            else if(PenisModeOf(SelfActor()!.Address) == PenisFlaccid) Chat.Print("[Slappy & Grabby] that one's a flaccid model - it only works on an erect one");
            else if(!float.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var hard) || !float.IsFinite(hard))
                Chat.Print("[Slappy & Grabby] /slappy penis 0-100 (0 soft, 100 hard)");
            else { hard = Math.Clamp(hard, 0f, 100f); PenisSetHard(hard / 100f); Chat.Print($"[Slappy & Grabby] penis {hard:0}% hard"); }
        }
        else if(arg.Equals("soft", StringComparison.OrdinalIgnoreCase) || arg.Equals("hard", StringComparison.OrdinalIgnoreCase)) {
            if(!MeHasPenis) Chat.Print("[Slappy & Grabby] no penis on");
            else if(PenisModeOf(SelfActor()!.Address) == PenisFlaccid) Chat.Print("[Slappy & Grabby] that one's a flaccid model - it only works on an erect one");
            else if(arg.Equals("soft", StringComparison.OrdinalIgnoreCase)) { PenisGoSoft(); Chat.Print("[Slappy & Grabby] soft - touching it (or /slappy hard) firms it up"); }
            else { PenisGoHard(); Chat.Print("[Slappy & Grabby] hard"); }
        }
        else if(arg.Equals("clean me", StringComparison.OrdinalIgnoreCase)) {
            keptFluid.AskCleanSelf();
            Chat.Print("[Slappy & Grabby] cleaned you up - /slappy clean for everything around");
        }
        else if(arg.StartsWith("squirt", StringComparison.OrdinalIgnoreCase)) {
            squirtLoop = arg.Contains("loop", StringComparison.OrdinalIgnoreCase);
            if(!SquirtStart()) Chat.Print("[Slappy & Grabby] can't squirt now - is the pussy's hole set up (Configure Holes), and Cum on?");
        }
        else if(arg.StartsWith("milk", StringComparison.OrdinalIgnoreCase) || arg.StartsWith("lactate", StringComparison.OrdinalIgnoreCase)) {
            milkLoop = arg.Contains("loop", StringComparison.OrdinalIgnoreCase);
            if(!MilkStart()) Chat.Print("[Slappy & Grabby] can't lactate now - is Cum on?");
        }
        else if(arg.Equals("fluids stop", StringComparison.OrdinalIgnoreCase)) FluidStop();
        else if(arg.StartsWith("flood", StringComparison.OrdinalIgnoreCase)) {
            var hole = arg.Contains("anus", StringComparison.OrdinalIgnoreCase) || arg.Contains("ass", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            if(!FloodStart(hole, arg.Contains("extreme", StringComparison.OrdinalIgnoreCase))) Chat.Print($"[Slappy & Grabby] can't flood now - is the {(hole == 0 ? "pussy" : "anus")}'s hole set up (Configure Holes)?");
        }
        else if(arg.Equals("dev", StringComparison.OrdinalIgnoreCase)) { if(IsDev()) devWindow.Toggle(); }
        else if(arg.StartsWith("devkey ", StringComparison.OrdinalIgnoreCase)) {
            config.DevKey = arg[7..].Trim();
            Save();
            if(IsDev()) Chat.Print("[Slappy & Grabby] dev tools on (/slappy dev).");
        }
        else if(arg.Equals("stop", StringComparison.OrdinalIgnoreCase) || arg.Equals("letgo", StringComparison.OrdinalIgnoreCase) || arg.Equals("let go", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("let go all", StringComparison.OrdinalIgnoreCase) || arg.Equals("letgoall", StringComparison.OrdinalIgnoreCase)) {
            LetGoOfEverything("/slappy " + arg.ToLowerInvariant());
            PutPropsAway();
            Say("[Slappy & Grabby] let go of everything - hands, leashes, walking with anyone.");
        }
        else if(arg.Equals("move", StringComparison.OrdinalIgnoreCase)) notesMoving = !notesMoving;
        else if(arg.Equals("dangle", StringComparison.OrdinalIgnoreCase)) dangleWindow.Toggle();
        else if(arg.Equals("faces", StringComparison.OrdinalIgnoreCase) || arg.Equals("face", StringComparison.OrdinalIgnoreCase)) idleFaceWindow.Toggle();
        else if(arg.Equals("signs", StringComparison.OrdinalIgnoreCase)) signsWindow.Toggle();
        else if(arg.Equals("status", StringComparison.OrdinalIgnoreCase)) characterStatus.Window.Toggle();
        else if(arg.StartsWith("status ", StringComparison.OrdinalIgnoreCase)) characterStatus.ByName(arg[7..].Trim());
        else if(arg.Equals("props", StringComparison.OrdinalIgnoreCase)) rpWindow.Toggle();
        else if(arg.Equals("bar", StringComparison.OrdinalIgnoreCase)) QuickBarToggle();
        else if(arg.Equals("bar settings", StringComparison.OrdinalIgnoreCase)) quickBarWindow.OpenFor(-1);
        else if(arg.Equals("photo", StringComparison.OrdinalIgnoreCase)) { if(phoneUp) phoneSnap.Take(); else Say("[Slappy & Grabby] take the phone out first: /slappy phone."); }
        else if(arg.Equals("signs off", StringComparison.OrdinalIgnoreCase)) LowerSign();
        else if(arg.StartsWith("face ", StringComparison.OrdinalIgnoreCase) && !arg.Equals("face record", StringComparison.OrdinalIgnoreCase) &&
                !arg.Equals("face capture", StringComparison.OrdinalIgnoreCase)) FaceByName(arg[5..].Trim());
        else if(arg.Equals("pose record", StringComparison.OrdinalIgnoreCase) || arg.StartsWith("pose record ", StringComparison.OrdinalIgnoreCase)) { if(TuningAllowed()) PoseRecordCommand(arg[11..].Trim()); }
        else if(arg.Equals("step", StringComparison.OrdinalIgnoreCase) || arg.StartsWith("step ", StringComparison.OrdinalIgnoreCase)) { if(TuningAllowed()) StepCommand(arg[4..].Trim()); }
        else if(arg.StartsWith("sign ", StringComparison.OrdinalIgnoreCase)) SignByName(arg[5..].Trim());
        else if(arg.StartsWith("pose ", StringComparison.OrdinalIgnoreCase)) SignByName(arg[5..].Trim());
        else if(arg.StartsWith("emote ", StringComparison.OrdinalIgnoreCase) && !arg.Equals("emote record", StringComparison.OrdinalIgnoreCase)) SignByName(arg[6..].Trim());
        else if(arg.Equals("emote record", StringComparison.OrdinalIgnoreCase)) { if(IsDev()) emoteRecorder.Toggle(); }
        else if(arg.Equals("timeline", StringComparison.OrdinalIgnoreCase)) { if(IsDev()) timelineWindow.Toggle(); }
        else if(arg.Equals("dps dev", StringComparison.OrdinalIgnoreCase)) dpsDevWindow.Toggle();
        else if(arg.Equals("capture", StringComparison.OrdinalIgnoreCase)) { if(IsDev()) CaptureCommand(); }
        else if(arg.Equals("skeletons", StringComparison.OrdinalIgnoreCase)) { if(IsDev()) SkeletonFinder.Command(); }
        else if(arg.Equals("face record", StringComparison.OrdinalIgnoreCase)) { if(IsDev()) faceRecorder.Toggle(); }
        else if(arg.Equals("face capture", StringComparison.OrdinalIgnoreCase)) { if(IsDev()) faceCaptureWindow.Toggle(); }
        else if(arg.Equals("hand demo", StringComparison.OrdinalIgnoreCase)) { if(IsDev()) handDemoWindow.Toggle(); }
        else if(arg.Equals("redress", StringComparison.OrdinalIgnoreCase) || arg.Equals("dress", StringComparison.OrdinalIgnoreCase)) RedressCommand();
        else if(arg.Equals("dress target", StringComparison.OrdinalIgnoreCase) || arg.Equals("redress target", StringComparison.OrdinalIgnoreCase)) RedressTargetCommand();
        else if(arg.StartsWith("toys ", StringComparison.OrdinalIgnoreCase) && ownToys.ToysCommand(arg[5..].Trim())) { }
        else if(arg.Equals("remote", StringComparison.OrdinalIgnoreCase)) RemoteToyCommand(string.Empty);
        else if(arg.StartsWith("remote ", StringComparison.OrdinalIgnoreCase)) RemoteToyCommand(arg[7..].Trim());
        else if(DpsCommandText(arg)) { }
        else if(arg.Equals("fight", StringComparison.OrdinalIgnoreCase)) FightCommand(string.Empty);
        else if(arg.Equals("drop", StringComparison.OrdinalIgnoreCase)) RpDropAll();
        else if(arg.Equals("prop count", StringComparison.OrdinalIgnoreCase)) { if(IsDev()) RpCountCommand(); }
        else if(arg.StartsWith("prop test", StringComparison.OrdinalIgnoreCase)) { if(IsDev()) RpPropTest(arg[9..]); }
        else if(arg.StartsWith("throw", StringComparison.OrdinalIgnoreCase)) RpThrowNow(arg[5..]);
        else if(arg.StartsWith("fight ", StringComparison.OrdinalIgnoreCase)) FightCommand(arg[6..].Trim());
        else if(arg.Equals("gpose", StringComparison.OrdinalIgnoreCase)) { dpsWindow.IsOpen = true; gposeDrawerOpen = true; }
        else if(arg.Equals("hold", StringComparison.OrdinalIgnoreCase) || arg.Equals("handhold", StringComparison.OrdinalIgnoreCase)) HoldCommand();
        else if(arg.Equals("yank", StringComparison.OrdinalIgnoreCase)) YankCommand();
        else if(arg.Equals("unleash", StringComparison.OrdinalIgnoreCase)) {
            Say(SlipLeashes() ? "[Slappy & Grabby] slipped off the leash - it can't go back on you for 30 seconds." : "[Slappy & Grabby] you aren't on anyone's leash.");
        }
        else if(arg.Equals("leash", StringComparison.OrdinalIgnoreCase)) LeashCommand(null);
        else if(arg.StartsWith("leash ", StringComparison.OrdinalIgnoreCase)) LeashCommand(arg[6..].Trim());
        else if(arg.Equals("phone", StringComparison.OrdinalIgnoreCase)) PhoneCommand();
        else if(arg.Equals("cpose", StringComparison.OrdinalIgnoreCase)) ChangePose();
        else if(arg.Equals("carry", StringComparison.OrdinalIgnoreCase)) CarryCommand();
        else if(arg.Equals("tail", StringComparison.OrdinalIgnoreCase)) TailDragCommand();
        else if(arg.Equals("kiss", StringComparison.OrdinalIgnoreCase)) KissCommand();
        else if(arg.Equals("sync", StringComparison.OrdinalIgnoreCase) || arg.Equals("animsync", StringComparison.OrdinalIgnoreCase) || arg.Equals("animationsync", StringComparison.OrdinalIgnoreCase)) lineUps.SyncAll();
        else if(arg.Equals("kiss target", StringComparison.OrdinalIgnoreCase)) KissTargetCommand();
        else if(arg.Equals("hug", StringComparison.OrdinalIgnoreCase) || arg.Equals("hug target", StringComparison.OrdinalIgnoreCase)) HugCommand();
        else if(arg.Equals("grabtits", StringComparison.OrdinalIgnoreCase) || arg.Equals("grab tits", StringComparison.OrdinalIgnoreCase)) ToggleGrabTits();
        else if(arg.Equals("balloon", StringComparison.OrdinalIgnoreCase)) BalloonCommand();
        else if(arg.Equals("carries", StringComparison.OrdinalIgnoreCase)) {
            if(carries.Count > 0) carryWindow.Toggle();
            else Say("[Slappy & Grabby] you aren't carrying anyone.");
        }
        else if(arg.Equals("leashes", StringComparison.OrdinalIgnoreCase)) {
            if(leashLines.Count > 0) leashWindow.Toggle();
            else Say("[Slappy & Grabby] nobody's on your leash.");
        }
        else if(arg.Equals("settings", StringComparison.OrdinalIgnoreCase) || arg.Equals("config", StringComparison.OrdinalIgnoreCase)) optionsWindow.IsOpen = true;
        else if(arg.Equals("intro", StringComparison.OrdinalIgnoreCase) || arg.Equals("introduction", StringComparison.OrdinalIgnoreCase)) introWindow.IsOpen = true;
        else if(arg.Length == 0) settingsWindow.Toggle();
        else Chat.Print("[Slappy & Grabby] /slappy - settings. /slappy leash [type] - a leash in your hands. /slappy leashes - who's on them. /slappy phone - the phone. /slappy cpose - the leash pose, or (holding hands / carrying) the next way of it. /slappy carry - pick your target up (a pair, or an NPC; up to 4), on them again: put down. /slappy carries - who you carry. /slappy tail - a hand takes your target's tail and, walking off, you drag them along by it (a pair, or an NPC; one at a time), on them again: let go. /slappy kiss target - a short kiss on your target (a pair is asked first). /slappy hug - your arms round your target (again: let go). /slappy balloon - your target goes on your retractable leash and floats above your hand like a balloon (again: back down; no target: everyone on your leash). /slappy sync (or animsync) - everyone in a DPS around you: their animations started over together. /slappy intro - the introduction again. /slappy gpose - the GPose window (your GPose target grabs and kisses; export the pose for Brio). /slappy handhold (or hold) - as the hold hands key on toggle: your target's hand taken, again on them: let go. /slappy yank - yank your leash. /slappy stop (or letgo) - let go of everything. /slappy unleash - slip off a pair's leash. /slappy move - drag the status notes where you want them. /slappy status - a status over your name (/slappy status <name>, /slappy status off). /slappy redress - back on, what the undress key took off. /slappy dangle - loose limbs on yourself. /slappy dress target - asks your target (a pair) to get dressed again. /slappy top <pussy | butthole | mouth> - DPS: yours into your target's (a pair); /slappy bot <...> - theirs into yours. /slappy dps - its settings (and, in GPose, who gives and receives). /slappy remote - the toy remote: buzz your target's toys (a pair is asked first) or set up your own; /slappy remote stop - your remote off. /slappy fight - invites your target (a pair) to a fight (an actor of yours: at once); /slappy fight leave - out of it. /slappy on / off / toggle - the whole plugin on or off. /slappy toys on / off - your toys (Intiface Central - the settings' Toys tab); /slappy toys stop - every toy stops at once, toys off. /slappy debug - more in the logs, for a bug report. /slappy mark - puts a mark in the support log when something goes wrong (Settings > Diagnostics saves it).");
    }

    // ---- by name: /slappy face <name>, /slappy sign | emote | pose <name>

    private void FaceByName(string name) {
        var key = CommandWords.NameKey(name);
        if(key is "none" or "off" or "clear") { WearIdleFace(0); Save(); Say("[Slappy & Grabby] face: none."); return; }
        var found = 0;
        foreach(var (id, look) in IdleLooks.Value) {
            var own = CommandWords.NameKey(look.Style.Name);
            if(own == key) { found = id; break; }
            if(found == 0 && own.StartsWith(key, StringComparison.Ordinal) && key.Length >= 3) found = id;
        }
        if(found == 0) { Say($"[Slappy & Grabby] no face called \"{name}\" - /slappy faces lists them."); return; }
        WearIdleFace(found);
        if(phoneUp) { UnlinkPhoneFace(); heldFaces.Stop(); phoneVanilla = false; }
        Save();
        Say($"[Slappy & Grabby] face: {IdleLooks.Value[found].Style.Name}.");
    }

    private void SignByName(string name) {
        var key = CommandWords.NameKey(name);
        if(key is "none" or "off" or "clear" or "stop") { if(phoneUp) PickPhoneSign(PhoneSignChoice(), Gesture.None); else LowerSign(); return; }
        var actor = SelfActor()?.Address ?? 0;
        var found = Gesture.None;
        for(var i = 1; i < GestureNames.Length; i++) {
            var kind = (Gesture)i;
            if(GestureNames[i].Length == 0 || !SignShown(kind) || !SignAllowed(actor, kind)) continue;
            var own = CommandWords.NameKey(GestureNames[i]);
            if(own == key) { found = kind; break; }
            if(found == Gesture.None && own.StartsWith(key, StringComparison.Ordinal) && key.Length >= 3) found = kind;
        }
        if(found == Gesture.None) { Say($"[Slappy & Grabby] no sign called \"{name}\" - /slappy signs lists them."); return; }
        if(phoneUp) {
            // (the phone's out: its free hand's - the two-handed ones wait till it's away)
            if(!PhoneGesture(found)) { Say($"[Slappy & Grabby] {GestureNames[(int)found]} takes both hands - put the phone away first."); return; }
            PickPhoneSign(PhoneSignChoice(), found);
        } else {
            duoState = null;
            characterSign = characterSign with { Kind = found, Height = 0, Width = 0, Reach = 0, Tilt = 0 };
        }
        Say($"[Slappy & Grabby] sign: {GestureNames[(int)found]}.");
    }
}
