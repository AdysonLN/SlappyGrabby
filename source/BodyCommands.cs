using System;

namespace GrabbySlappy;

/// <summary>What's typed about your body: hard or soft, cum and what else runs, how full your belly is.</summary>
internal sealed class BodyCommands(Settings config, PenisModes penisModes, Shafts shafts, Climaxes climaxes, ClimaxHearts hearts, ClimaxCapture climaxCapture, OpenHoles openHoles,
    Bellies bellies, Flood flood, Jets jets, KeptFluid keptFluid) {
    internal void CumNow() {
        // (the heart's Cum button)
        if(SelfActor() is null) Chat.Print("[Slappy & Grabby] not in the world right now");
        else if(climaxes.ClimaxOn) Chat.Print("[Slappy & Grabby] already coming");
        else hearts.CumCommand();
    }

    internal void Gape(string arg) {
        var hole = arg.Contains("anus", StringComparison.OrdinalIgnoreCase) || arg.Contains("ass", StringComparison.OrdinalIgnoreCase) || arg.Contains("butt", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        if(SelfLalafell) Chat.Print("[Slappy & Grabby] can't now");
        else { openHoles.GapeTest(hole); Chat.Print($"[Slappy & Grabby] your {(hole == 0 ? "pussy" : "anus")} is left open as if just used - it closes over about a minute"); }
    }

    internal void Belly() {
        if(SelfLalafell) Chat.Print("[Slappy & Grabby] can't now");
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
        if(!climaxes.StartReceiver()) Chat.Print("[Slappy & Grabby] can't now");
        else {
            climaxCapture.CaptureStart(ReceiverBuild + ReceiverPeak + ReceiverAfter + 1);
            climaxes.ShootAtPeak();
        }
    }

    internal void Clean(bool self) {
        if(self) keptFluid.AskCleanSelf();
        else keptFluid.AskCleanAll();
        Chat.Print(self ? "[Slappy & Grabby] cleaned you up - /slappy clean for everything around" : "[Slappy & Grabby] all cleaned up");
    }

    internal void Penis(string rest) {
        var value = rest.Trim().TrimEnd('%');
        if(!penisModes.MeHasPenis) Chat.Print("[Slappy & Grabby] no penis on");
        else if(penisModes.PenisModeOf(SelfActor()!.Address) == PenisFlaccid) Chat.Print("[Slappy & Grabby] that one's a flaccid model - it only works on an erect one");
        else if(!float.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var hard) || !float.IsFinite(hard))
            Chat.Print("[Slappy & Grabby] /slappy penis 0-100 (0 soft, 100 hard)");
        else { hard = Math.Clamp(hard, 0f, 100f); shafts.PenisSetHard(hard / 100f); Chat.Print($"[Slappy & Grabby] penis {hard:0}% hard"); }
    }

    internal void Firm(string arg) {
        if(!penisModes.MeHasPenis) Chat.Print("[Slappy & Grabby] no penis on");
        else if(penisModes.PenisModeOf(SelfActor()!.Address) == PenisFlaccid) Chat.Print("[Slappy & Grabby] that one's a flaccid model - it only works on an erect one");
        else if(arg.Equals("soft", StringComparison.OrdinalIgnoreCase)) { shafts.PenisGoSoft(); Chat.Print("[Slappy & Grabby] soft - touching it (or /slappy hard) firms it up"); }
        else { shafts.PenisGoHard(); Chat.Print("[Slappy & Grabby] hard"); }
    }

    internal void Squirt(string arg) {
        jets.LoopJet(milk: false, arg.Contains("loop", StringComparison.OrdinalIgnoreCase));
        if(!jets.StartJet(0, milk: false)) Chat.Print("[Slappy & Grabby] can't squirt now - is the pussy's hole set up (Configure Holes), and Cum on?");
    }

    internal void Milk(string arg) {
        jets.LoopJet(milk: true, arg.Contains("loop", StringComparison.OrdinalIgnoreCase));
        if(!jets.StartJet(0, milk: true)) Chat.Print("[Slappy & Grabby] can't lactate now - is Cum on?");
    }

    internal void FloodNow(string arg) {
        var hole = arg.Contains("anus", StringComparison.OrdinalIgnoreCase) || arg.Contains("ass", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        if(!flood.FloodStart(hole, arg.Contains("extreme", StringComparison.OrdinalIgnoreCase))) Chat.Print($"[Slappy & Grabby] can't flood now - is the {(hole == 0 ? "pussy" : "anus")}'s hole set up (Configure Holes)?");
    }
}
