using System;

namespace GrabbySlappy;

/// <summary>A face or a sign by its name, or how it begins: /slappy face [name], /slappy sign | emote | pose [name].</summary>
internal sealed class NamedCommands(WornFace worn, PhoneFaces phoneFaces, SignSelection selection, Signs signs, PairEmotes pairEmotes, Phone phone, Action save) {
    internal void Face(string name) {
        var key = CommandWords.NameKey(name);
        if(key is "none" or "off" or "clear") { worn.Wear(0); save(); Say("[Slappy & Grabby] Face: none."); return; }
        var found = 0;
        foreach(var (id, look) in IdleLooks.Value) {
            var own = CommandWords.NameKey(look.Style.Name);
            if(own == key) { found = id; break; }
            if(found == 0 && own.StartsWith(key, StringComparison.Ordinal) && key.Length >= 3) found = id;
        }
        if(found == 0) { Say($"[Slappy & Grabby] No face named \"{name}\". Use /slappy faces to list them."); return; }
        worn.Wear(found);
        if(phone.IsOut) phoneFaces.ShowYours();
        save();
        Say($"[Slappy & Grabby] Face: {IdleLooks.Value[found].Style.Name}.");
    }

    internal void Sign(string name) {
        var key = CommandWords.NameKey(name);
        if(key is "none" or "off" or "clear" or "stop") { if(phone.IsOut) phoneFaces.Pick(Gesture.None); else signs.LowerSign(); return; }
        var actor = SelfActor()?.Address ?? 0;
        var found = Gesture.None;
        for(var i = 1; i < GestureNames.Length; i++) {
            var kind = (Gesture)i;
            if(GestureNames[i].Length == 0 || !selection.SignKnown(kind) || !SignAllowed(actor, kind)) continue;
            var own = CommandWords.NameKey(GestureNames[i]);
            if(own == key) { found = kind; break; }
            if(found == Gesture.None && own.StartsWith(key, StringComparison.Ordinal) && key.Length >= 3) found = kind;
        }
        if(found == Gesture.None) { Say($"[Slappy & Grabby] No sign named \"{name}\". Use /slappy signs to list them."); return; }
        if(phone.IsOut) {
            // (the phone's out: its free hand's - the two-handed ones wait till it's away)
            if(!PhoneGesture(found)) { Say($"[Slappy & Grabby] {GestureNames[(int)found]} requires both hands - put the phone away first."); return; }
            phoneFaces.Pick(found);
        } else {
            pairEmotes.Stop();
            selection.PickSign(found);
        }
        Say($"[Slappy & Grabby] Sign: {GestureNames[(int)found]}.");
    }
}
