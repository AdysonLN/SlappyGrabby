using System;

namespace GrabbySlappy;

/// <summary>A face or a sign by its name, or how it begins: /slappy face [name], /slappy sign | emote | pose [name].</summary>
internal sealed class NamedCommands(WornFace worn, PhoneFaces phoneFaces, SignSelection selection, Signs signs, PairEmotes pairEmotes, Func<bool> phoneUp, Action save) {
    internal void Face(string name) {
        var key = CommandWords.NameKey(name);
        if(key is "none" or "off" or "clear") { worn.Wear(0); save(); Say("[Slappy & Grabby] face: none."); return; }
        var found = 0;
        foreach(var (id, look) in IdleLooks.Value) {
            var own = CommandWords.NameKey(look.Style.Name);
            if(own == key) { found = id; break; }
            if(found == 0 && own.StartsWith(key, StringComparison.Ordinal) && key.Length >= 3) found = id;
        }
        if(found == 0) { Say($"[Slappy & Grabby] no face called \"{name}\" - /slappy faces lists them."); return; }
        worn.Wear(found);
        if(phoneUp()) phoneFaces.ShowYours();
        save();
        Say($"[Slappy & Grabby] face: {IdleLooks.Value[found].Style.Name}.");
    }

    internal void Sign(string name) {
        var key = CommandWords.NameKey(name);
        if(key is "none" or "off" or "clear" or "stop") { if(phoneUp()) phoneFaces.Pick(Gesture.None); else signs.LowerSign(); return; }
        var actor = SelfActor()?.Address ?? 0;
        var found = Gesture.None;
        for(var i = 1; i < GestureNames.Length; i++) {
            var kind = (Gesture)i;
            if(GestureNames[i].Length == 0 || !selection.SignShown(kind) || !SignAllowed(actor, kind)) continue;
            var own = CommandWords.NameKey(GestureNames[i]);
            if(own == key) { found = kind; break; }
            if(found == Gesture.None && own.StartsWith(key, StringComparison.Ordinal) && key.Length >= 3) found = kind;
        }
        if(found == Gesture.None) { Say($"[Slappy & Grabby] no sign called \"{name}\" - /slappy signs lists them."); return; }
        if(phoneUp()) {
            // (the phone's out: its free hand's - the two-handed ones wait till it's away)
            if(!PhoneGesture(found)) { Say($"[Slappy & Grabby] {GestureNames[(int)found]} takes both hands - put the phone away first."); return; }
            phoneFaces.Pick(found);
        } else {
            pairEmotes.Stop();
            selection.PickSign(found);
        }
        Say($"[Slappy & Grabby] sign: {GestureNames[(int)found]}.");
    }
}
