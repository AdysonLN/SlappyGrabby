using System;

namespace GrabbySlappy;

/// <summary>What's typed about your body: hard or soft, cum and what else runs, how full your belly is.</summary>
internal sealed class BodyCommands(Settings config, PenisModes penisModes, Shafts shafts, Climaxes climaxes, ClimaxHearts hearts, ClimaxCapture climaxCapture, OpenHoles openHoles,
    Bellies bellies, Flood flood, Jets jets, KeptFluid keptFluid) {
    internal void CumNow() {
        // (the heart's Cum button)
        if(SelfActor() is null) Chat.Print("[Slappy & Grabby] Your character isn't loaded right now.");
        else if(climaxes.ClimaxOn) Chat.Print("[Slappy & Grabby] Already climaxing.");
        else hearts.CumCommand();
    }

    internal void Gape(string arg) {
        var hole = arg.Contains("anus", StringComparison.OrdinalIgnoreCase) || arg.Contains("ass", StringComparison.OrdinalIgnoreCase) || arg.Contains("butt", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        if(SelfLalafell) Chat.Print("[Slappy & Grabby] Can't do that right now.");
        else { openHoles.GapeTest(hole); Chat.Print($"[Slappy & Grabby] your {(hole == 0 ? "pussy" : "anus")} is left open as if just used - it closes over about a minute"); }
    }

    internal void Belly() {
        if(SelfLalafell) Chat.Print("[Slappy & Grabby] Can't do that right now.");
        else if(!config.BellyFills) Chat.Print("[Slappy & Grabby] \"Belly fills up\" is off (DPS window, Anus)");
        else {
            bellies.BellyFillAdd(config); bellies.BellyFillAdd(config); bellies.BellyFillAdd(config);   // (full)
            climaxes.SetHoleFilled(1, true);   // (the heart's Push out)
            Chat.Print("[Slappy & Grabby] your belly's full - /slappy test pushout (or the heart's Push out) lets it out");
        }
    }

    internal void PushOut() {
        if(!flood.FloodStart(1)) Chat.Print("[Slappy & Grabby] can't push out now - is your anus set up (Configure Holes)?");
        else climaxes.SetHoleFilled(1, false);
    }

    internal void ClimaxTest() {
        if(!climaxes.StartReceiver()) Chat.Print("[Slappy & Grabby] Can't do that right now.");
        else {
            climaxCapture.CaptureStart(ReceiverBuild + ReceiverPeak + ReceiverAfter + 1);
            climaxes.ShootAtPeak();
        }
    }

    internal void Clean(bool self) {
        if(self) keptFluid.AskCleanSelf();
        else keptFluid.AskCleanAll();
        Chat.Print(self ? "[Slappy & Grabby] Cleaned up your character. Use /slappy clean to clear everything nearby." : "[Slappy & Grabby] All cleaned up.");
    }

    internal void Penis(string rest) {
        var value = rest.Trim().TrimEnd('%');
        if(!penisModes.MeHasPenis) Chat.Print("[Slappy & Grabby] No penis detected.");
        else if(penisModes.PenisModeOf(SelfActor()!.Address) == PenisFlaccid) Chat.Print("[Slappy & Grabby] Your current penis model is flaccid - this only works with an erect model.");
        else if(!float.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var hard) || !float.IsFinite(hard))
            Chat.Print("[Slappy & Grabby] Usage: /slappy penis 0-100 (0 = soft, 100 = hard).");
        else { hard = Math.Clamp(hard, 0f, 100f); shafts.PenisSetHard(hard / 100f); Chat.Print($"[Slappy & Grabby] Penis set to {hard:0}% hard."); }
    }

    internal void Firm(string arg) {
        if(!penisModes.MeHasPenis) Chat.Print("[Slappy & Grabby] No penis detected.");
        else if(penisModes.PenisModeOf(SelfActor()!.Address) == PenisFlaccid) Chat.Print("[Slappy & Grabby] Your current penis model is flaccid - this only works with an erect model.");
        else if(arg.Equals("soft", StringComparison.OrdinalIgnoreCase)) { shafts.PenisGoSoft(); Chat.Print("[Slappy & Grabby] Set to soft. Touch it or use /slappy hard to firm it up."); }
        else { shafts.PenisGoHard(); Chat.Print("[Slappy & Grabby] Set to hard."); }
    }

    internal void Squirt(string arg) {
        jets.LoopJet(milk: false, arg.Contains("loop", StringComparison.OrdinalIgnoreCase));
        if(!jets.StartJet(0, milk: false)) Chat.Print("[Slappy & Grabby] Can't squirt right now. Make sure the pussy spot is set up in Configure Holes and Cum is enabled.");
    }

    internal void Milk(string arg) {
        jets.LoopJet(milk: true, arg.Contains("loop", StringComparison.OrdinalIgnoreCase));
        if(!jets.StartJet(0, milk: true)) Chat.Print("[Slappy & Grabby] Can't lactate right now. Make sure Cum is enabled.");
    }

    internal void FloodNow(string arg) {
        var hole = arg.Contains("anus", StringComparison.OrdinalIgnoreCase) || arg.Contains("ass", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        if(!flood.FloodStart(hole, arg.Contains("extreme", StringComparison.OrdinalIgnoreCase))) Chat.Print($"[Slappy & Grabby] Can't flood right now. Make sure the {(hole == 0 ? "pussy" : "anus")} spot is set up in Configure Holes.");
    }
}
