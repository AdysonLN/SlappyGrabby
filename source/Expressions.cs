using System;
using System.Collections.Generic;
using GameCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

// Expressions from the phone: the game's own face poses (its "facial/pose/..." animations - what the expression emotes
// play, as VFXEditor lists them), played straight on the character's face slot, here - no emote sent to the game. Held
// while chosen (played again if something else takes the face). Pairs are sent which one; their plugin plays it on you.
internal sealed class HeldFaces(Scene scene, Dictionary<string, RemotePlayer> remotes) {
    internal const int FaceSlot = 2;   // (the timeline sequencer's facial slot)
    private List<(ushort Id, string Name)>? faces;
    private Dictionary<ushort, int>? faceIndex;
    private ushort neutralFace;      // (the game's own straight face: what a pucker's taken off with, if clearing the slot doesn't)
    private readonly Dictionary<nint, int> faceResets = ByAddress.Map<int>();   // (a straight face put on to take a pucker off: frames till it's let go of itself)
    private ushort kissFace;         // (the pucker: the face pose the game's own kissing emote plays - worn while kissing, Kiss.cs; 0: not found)
    private ushort myFace;
    private int myFacePlays;         // (+1 each "again" - pairs play it again too)
    private sealed class FaceHold { public ushort Id; public int Plays; public ushort Seen = ushort.MaxValue; }
    private readonly Dictionary<nint, FaceHold> faceHolds = ByAddress.Map<FaceHold>();

    /// <summary>The one you hold. 0: none.</summary>
    internal ushort Mine => myFace;

    /// <summary>One of them held: played from its start, the same one again too.</summary>
    internal void Wear(ushort id) {
        myFace = id;
        myFacePlays++;
    }

    internal void Stop() => myFace = 0;

    /// <summary>The game's face poses: each "facial/pose/..." animation, named after the emote that plays it if one
    /// does (an expression's name first), else after its own key.</summary>
    internal List<(ushort Id, string Name)> All() {
        if(faces != null) return faces;
        var list = new List<(ushort, string)>();
        var index = new Dictionary<ushort, int>();
        try {
            var named = new Dictionary<uint, (string Name, bool Expression)>();
            foreach(var emote in Data.GetExcelSheet<Lumina.Excel.Sheets.Emote>()) {
                var name = emote.Name.ExtractText();
                if(name.Length == 0) continue;
                var expression = emote.EmoteCategory.RowId == 3;
                var pucker = name.Equals("Pucker Up", StringComparison.OrdinalIgnoreCase) || (emote.TextCommand.ValueNullable is { } said &&
                    (said.Command.ExtractText().Equals("/puckerup", StringComparison.OrdinalIgnoreCase) || said.Alias.ExtractText().Equals("/puckerup", StringComparison.OrdinalIgnoreCase)));
                var straight = name.Equals("Straight Face", StringComparison.OrdinalIgnoreCase) || (emote.TextCommand.ValueNullable is { } plain &&
                    (plain.Command.ExtractText().Equals("/straightface", StringComparison.OrdinalIgnoreCase) || plain.Alias.ExtractText().Equals("/straightface", StringComparison.OrdinalIgnoreCase)));
                foreach(var t in emote.ActionTimeline) {
                    if(t.RowId == 0 || t.ValueNullable is not { } row || !row.Key.ExtractText().StartsWith("facial/pose/", StringComparison.Ordinal)) continue;
                    if(pucker && t.RowId <= ushort.MaxValue) kissFace = (ushort)t.RowId;
                    if(straight && t.RowId <= ushort.MaxValue) neutralFace = (ushort)t.RowId;
                    if(!named.TryGetValue(t.RowId, out var had) || (expression && !had.Expression)) named[t.RowId] = (name, expression);
                }
            }
            foreach(var row in Data.GetExcelSheet<Lumina.Excel.Sheets.ActionTimeline>()) {
                var key = row.Key.ExtractText();
                if(!key.StartsWith("facial/pose/", StringComparison.Ordinal) || row.RowId == 0 || row.RowId > ushort.MaxValue) continue;
                if(key.Contains("eyecxl", StringComparison.OrdinalIgnoreCase)) continue;   // (the eyes-only overlays: nothing on their own)
                var name = named.TryGetValue(row.RowId, out var n) ? n.Name : Pretty(key["facial/pose/".Length..]);
                if(NoFace.Contains(name)) continue;
                index[(ushort)row.RowId] = list.Count;
                list.Add(((ushort)row.RowId, name));
            }
        } catch(Exception e) {
            Log.Warning($"[phone] couldn't read the face poses: {e}");
        }
        Log.Debug($"[phone] {list.Count} face poses");
        faces = list;
        faceIndex = index;
        return list;
    }

    // (ones that do nothing played on their own)
    private static readonly HashSet<string> NoFace = new(StringComparer.OrdinalIgnoreCase) { "Distress" };

    internal static string Pretty(string key) {
        var words = key.Replace('_', ' ').Trim();
        return words.Length == 0 ? key : char.ToUpperInvariant(words[0]) + words[1..];
    }

    /// <summary>Where one stands in the list. -1: none of them.</summary>
    internal int IndexOf(ushort id) { All(); return faceIndex!.TryGetValue(id, out var at) ? at : -1; }

    /// <summary>Added to your state: the face pose you're holding (and how many times it's been started).</summary>
    internal string State(bool phoneUp) => myFace == 0 || !phoneUp ? string.Empty : $",\"fx\":[{myFace},{myFacePlays}]";

    internal void Receive(RemotePlayer remote, System.Text.Json.JsonElement d) {
        remote.Expression.Face = 0;
        if(!d.TryGetProperty("fx", out var a) || a.ValueKind != System.Text.Json.JsonValueKind.Array || a.GetArrayLength() < 2) return;
        if(!a[0].NumInt32(out var id) || id <= 0 || id > ushort.MaxValue || IndexOf((ushort)id) < 0) return;   // (only a face pose - nothing else played on them)
        remote.Expression.Face = (ushort)id;
        remote.Expression.FacePlays = a[1].NumInt32(out var plays) ? plays : 0;
    }

    /// <summary>Every frame (the game's thread): the face poses held - yours and pairs'. Played again if the face was
    /// taken over since (an emote, talking); let go of: the face put back to the game.</summary>
    /// <param name="mine">Yours is worn: the phone's up, or the window that writes faces down is open (FaceCapture.cs).</param>
    internal unsafe void Apply(bool mine) {
        using var lentWanted = Spare.Map(out Dictionary<nint, (ushort Id, int Plays)> wanted);
        if(SelfActor() is { } self && mine && myFace != 0) wanted[self.Address] = (myFace, myFacePlays);
        foreach(var remote in remotes.Values)
            if(remote.Owner != 0 && remote.Phone.PhoneUp && remote.Expression.Face != 0 && Presence.Has(remote.Owner)) wanted[remote.Owner] = (remote.Expression.Face, remote.Expression.FacePlays);
        // (kissing: puckered up - unless a face of their own is held)
        if(kissFace != 0)
            foreach(var k in scene.Kisses) {
                if(!wanted.ContainsKey(k.Kisser) && Presence.Has(k.Kisser)) wanted[k.Kisser] = (kissFace, 0);
                // (mouth to mouth: the one who's kissed puckers up too)
                if(k.Vertex == KissLink.Lips && !wanted.ContainsKey(k.Target) && Presence.Has(k.Target)) wanted[k.Target] = (kissFace, 0);
            }
        using var lentHeld = Spare.List(faceHolds.Keys, out var held);
        foreach(var who in held) {
            if(wanted.ContainsKey(who)) continue;
            // (let go: the face slot cleared - the game's own face back)
            if(Presence.Has(who) && ((GameObjectStruct*)who)->ObjectKind == FFXIVClientStructs.FFXIV.Client.Game.Object.ObjectKind.Pc) {
                var seq = &((GameCharacter*)who)->Timeline.TimelineSequencer;
                var hold = faceHolds[who];
                // (still ours on the face - not taken over since: the face slot stopped, the game's own face back)
                var now = seq->TimelineIds[FaceSlot];
                if(hold.Id == kissFace && kissFace != 0) {
                    // the pucker: off, wherever it's got to - every slot that shows it stopped, the face's own too; then
                    // the game's straight face put on over it for a moment (what takes an expression off, by hand)
                    var ids = seq->TimelineIds;
                    if(LoggingOn) {
                        var shown = new System.Text.StringBuilder();
                        for(var s = 0; s < ids.Length; s++) shown.Append(s == 0 ? string.Empty : ",").Append(ids[s]);
                        Log.Trace("kiss", $"pucker off: face pose {hold.Id} (seen as {hold.Seen}), straight face {neutralFace}; slots {shown}");
                    }
                    for(var s = 0; s < ids.Length; s++) if(ids[s] != 0 && (ids[s] == hold.Id || ids[s] == hold.Seen)) seq->SetSlotTimeline((uint)s, 0);
                    seq->SetSlotTimeline(FaceSlot, 0);
                    if(neutralFace != 0) { seq->PlayTimeline(neutralFace, null); faceResets[who] = 30; }
                }
                else if(now == hold.Seen || now == hold.Id || hold.Seen == ushort.MaxValue) seq->SetSlotTimeline(FaceSlot, 0);
            }
            faceHolds.Remove(who);
        }
        // (straight faces put on to take a pucker off: let go of after half a second - the game's own face back)
        if(faceResets.Count > 0) {
            using var lentStraight = Spare.List(faceResets.Keys, out var straight);
            foreach(var who in straight) {
                if(wanted.ContainsKey(who) || !Presence.Has(who)) { faceResets.Remove(who); continue; }
                var left = faceResets[who] - 1;
                if(left > 0) { faceResets[who] = left; continue; }
                faceResets.Remove(who);
                if(((GameObjectStruct*)who)->ObjectKind != FFXIVClientStructs.FFXIV.Client.Game.Object.ObjectKind.Pc) continue;
                var seq = &((GameCharacter*)who)->Timeline.TimelineSequencer;
                var ids = seq->TimelineIds;
                for(var s = 0; s < ids.Length; s++) if(ids[s] != 0 && ids[s] == neutralFace) seq->SetSlotTimeline((uint)s, 0);
                seq->SetSlotTimeline(FaceSlot, 0);
            }
        }
        foreach(var (who, (id, plays)) in wanted) {
            if(((GameObjectStruct*)who)->ObjectKind != FFXIVClientStructs.FFXIV.Client.Game.Object.ObjectKind.Pc) continue;
            var seq = &((GameCharacter*)who)->Timeline.TimelineSequencer;
            if(!faceHolds.TryGetValue(who, out var hold)) faceHolds[who] = hold = new FaceHold { Id = 0, Plays = plays - 1 };
            var now = seq->TimelineIds[FaceSlot];
            if(hold.Id != id || hold.Plays != plays || (hold.Seen != ushort.MaxValue && now != hold.Seen)) {
                seq->PlayTimeline(id, null);
                hold.Id = id;
                hold.Plays = plays;
                hold.Seen = ushort.MaxValue;   // (what the slot shows for it: seen next frame)
            } else if(hold.Seen == ushort.MaxValue) hold.Seen = now;
        }
    }

    /// <summary>(Turned off, unloading) every face pose held, the pucker and the straight face after it: let go of now.</summary>
    internal unsafe void Release() {
        var held = new HashSet<nint>(faceHolds.Keys);
        held.UnionWith(faceResets.Keys);
        foreach(var who in held) {
            if(!Presence.Has(who) || ((GameObjectStruct*)who)->ObjectKind != FFXIVClientStructs.FFXIV.Client.Game.Object.ObjectKind.Pc) continue;
            var seq = &((GameCharacter*)who)->Timeline.TimelineSequencer;
            var ids = seq->TimelineIds;
            var now = ids[FaceSlot];
            faceHolds.TryGetValue(who, out var hold);
            var straight = faceResets.ContainsKey(who);
            var pucker = hold != null && hold.Id != 0 && hold.Id == kissFace;
            for(var s = 0; s < ids.Length; s++)
                if(ids[s] != 0 && ((pucker && (ids[s] == hold!.Id || ids[s] == hold.Seen)) || (straight && ids[s] == neutralFace))) seq->SetSlotTimeline((uint)s, 0);
            // (something else on the face since: left)
            if(pucker || straight || (hold != null && (now == hold.Seen || now == hold.Id || hold.Seen == ushort.MaxValue))) seq->SetSlotTimeline(FaceSlot, 0);
        }
        faceHolds.Clear();
        faceResets.Clear();
    }
}
