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
        if(CageOf(actor) != null) return PenisFlaccid;   // (in a cage set up as one: a flaccid penis - Cages.cs)
        if(actor != (SelfActor()?.Address ?? 0) && RemoteFor(actor) is { PenisMode: { } sent }) return sent;   // (theirs: "I have a penis" counted in by them)
        if(SaysHasPussy(actor)) return PenisNone;   // ("I have a pussy" ticked: no penis - a pussy - whatever's read)
        var read = PenisModeRead(actor);
        // ("I have a penis" ticked - yours, or an actor's: one, whatever's read off the skin - the shaft the body has the
        // bones of (erect if both, or none found); unticked: as read)
        if(read != PenisNone || !SaysHasPenis(actor)) return read;
        return DpsChain(actor, out _, out var whichChain) && whichChain == 1 ? PenisFlaccid : PenisErect;
    }

    // (yours - or, posed as an actor with settings of its own, those; an actor's own settings - never someone else's taken for yours)
    private bool SaysHasPenis(nint actor) =>
        actor == (SelfActor()?.Address ?? 0) ? SettingsFor(actor).IHavePenis : SceneMode && gposeSettings.TryGetValue(actor, out var own) && own.IHavePenis;

    private bool SaysHasPussy(nint actor) =>
        actor == (SelfActor()?.Address ?? 0) ? SettingsFor(actor).IHavePussy : SceneMode && gposeSettings.TryGetValue(actor, out var own) && own.IHavePussy;

    private int PenisModeRead(nint actor) {
        if(skins.TryGetValue(actor, out var cloud) && cloud.Done) {
            // (worked out once per read - not counted over the whole skin each time it's asked)
            if(penisModes.TryGetValue(actor, out var known) && known.Read == cloud.Read) return known.Mode;
            int erect = 0, flaccid = 0;
            foreach(var v in cloud.Vertices) {
                if(v.Kind != ZoneKind.Penis) continue;
                if(v.Chain == 1) flaccid++; else erect++;
            }
            var mode = erect == 0 && flaccid == 0 ? PenisNone : flaccid > erect ? PenisFlaccid : PenisErect;   // (both, or a tie: erect)
            ByAddress.MakeRoom(penisModes, 64, actor);
            penisModes[actor] = (cloud.Read, mode);
            return mode;
        }
        // (being read again - gear, mods, a redraw: as it was till that's done, not taken for erect in the meantime)
        if(penisModes.TryGetValue(actor, out var was)) return was.Mode;
        return PenisZone >= 0 ? PenisErect : PenisNone;
    }
    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, (int Read, int Mode)> penisModes = ByAddress.Shared<(int Read, int Mode)>();

    /// <summary>You wear a penis now (taking it and coming, you shoot).</summary>
    internal bool MeHasPenis => SelfActor() is { } self && PenisZone >= 0 && PenisModeOf(self.Address) != PenisNone;

    private string PenisModeState() {
        if(!config.DpsOn || SelfActor() is not { } self) return string.Empty;
        return $",\"pm\":{PenisModeOf(self.Address)}";
    }

    internal static void ReceivePenisMode(RemotePlayer remote, JsonElement d) {
        remote.PenisMode = d.TryGetProperty("pm", out var m) && m.NumInt32(out var v) && v is >= -1 and <= 1 ? v : null;
    }
}
