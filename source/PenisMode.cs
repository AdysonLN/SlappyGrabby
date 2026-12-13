using System;
using System.Text.Json;

namespace GrabbySlappy;

// Whose penis is what: read off the body itself, not set - the skin read for each one (what's worn now) tells which shaft
// its penis skin hangs on: the erect one (iv_ochinko_*) or the flaccid (iv_funyachin_*); none - no penis. Read again as
// gear changes (the skin's read again then). Yours is sent: the others' plugins shoot yours from the right shaft.
public sealed partial class Plugin {
    internal const int PenisNone = -1, PenisErect = 0, PenisFlaccid = 1;
    internal long penisSettingsSeenAt;   // (the DPS window's Penis dropdown last drawn - its tip marker shows only then)
    private bool penisSettingsSeen => Environment.TickCount64 - penisSettingsSeenAt < 300;

    /// <summary>The penis this one wears now: erect, flaccid - or none. Read off their skin (not read yet: erect, if the
    /// body has its bones - as it always was).</summary>
    internal int PenisModeOf(nint actor) {
        if(actor == 0) return PenisNone;
        if(actor != (SelfActor()?.Address ?? 0) && RemoteFor(actor) is { PenisMode: { } sent }) return sent;
        if(!skins.TryGetValue(actor, out var cloud) || !cloud.Done) return PenisZone >= 0 ? PenisErect : PenisNone;
        int erect = 0, flaccid = 0;
        foreach(var v in cloud.Vertices) {
            if(v.Kind != ZoneKind.Penis) continue;
            if(v.Chain == 1) flaccid++; else erect++;
        }
        if(erect == 0 && flaccid == 0) return PenisNone;
        return flaccid > erect ? PenisFlaccid : PenisErect;   // (both, or a tie: erect)
    }

    /// <summary>You wear a penis now (taking it and coming, you shoot).</summary>
    internal bool MeHasPenis => SelfActor() is { } self && PenisZone >= 0 && PenisModeOf(self.Address) != PenisNone;

    private string PenisModeState() {
        if(!config.DpsOn || SelfActor() is not { } self) return string.Empty;
        return $",\"pm\":{PenisModeOf(self.Address)}";
    }

    private static void ReceivePenisMode(RemotePlayer remote, JsonElement d) {
        remote.PenisMode = d.TryGetProperty("pm", out var m) && m.TryGetInt32(out var v) && v is >= -1 and <= 1 ? v : null;
    }
}
