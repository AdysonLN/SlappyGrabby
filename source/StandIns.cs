using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using CharacterStruct = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

// A leash of its own, made on your screen alone for each that's out: the Wind-Up Leviathan's model, which the plugin's files (StandInLooks.cs) turn into
// the leash - or the phone, a toy, a liquid. Nobody has to own the minion or have it out, or install a mod.
/// <summary>The characters of ours that something of ours is drawn with, where it can't be a loose model (PropModels asks): who wants one, made, given
/// its look, watched that it has it, and taken away.</summary>
/// <param name="noRoom">No character left for a prop of theirs.</param>
/// <param name="unparent">To Penumbra it's no copy of you any more.</param>
/// <param name="who">Somebody's name for the log.</param>
internal sealed class StandIns(StandInLooks looks, OwnObjects ownObjects, Action<nint> noRoom, Action<int> unparent, Func<nint, Someone> who) {
    private sealed class LeashActor {
        public Own Own = Own.None;
        public ushort Index => Own.Index;   // (client object index)
        public nint Address => Own.Address;
        public int ObjectIndex;
        public int Stage;             // 0 made, 1 assigned (drawn next), 2 drawn
        public ObjectKind Kind;       // (what it is, put back in a moment - None: it's itself. KeepOutOfBrio)
        public uint Territory;
        public DateTime WantedAt;
        public DateTime DrawnAt;
        public int Retries, LookTries, FileTries, AssignTries;
        public bool FileChecked, Worked;
        public DateTime VerifiedAt;   // (a cum stand-in's model looked at again - every quarter second)
        public bool ModelOk;          // (...and it was its own)
        public bool Dumped;           // (debug: its model's bones and skeleton written to the log once)
        public string Skin = LeashSkinClassic;   // (its look: whose Penumbra collection it has)
        public string Asked = LeashSkinClassic;  // (the look it was made for - not Skin: that one couldn't be made, the plain one instead)
        public DateTime AskedAgainAt;            // (...and when that look was last tried again)
    }

    // by the one holding the leash and the one on it (0: the free one, carried). All of it on the frame's own thread: not locked
    private readonly Dictionary<(nint Holder, nint Leashed), LeashActor> leashActors = new();
    private readonly Dictionary<(nint Holder, nint Leashed), string> leashActorsWanted = new();   // (asked for by the bone update - with its skin)
    private DateTime leashLastFirstDraw;
    private Func<string, bool>? drawn;   // (each made once, not anew every frame)
    private Action<string>? redraw;

    /// <summary>How many there are.</summary>
    internal int Count => leashActors.Count;

    private bool DrawnWith(string look) {
        foreach(var a in leashActors.Values) if(a.Skin == look) return true;
        return false;
    }

    private void DrawAgain(string look) {
        foreach(var a in leashActors.Values)
            if(a.Skin == look && a.Address != 0)
                Interface.GetIpcSubscriber<int, int, object>("Penumbra.RedrawObject.V5").InvokeAction(a.ObjectIndex, 0);
    }

    /// <summary>A skin tuned: those that have it are drawn again.</summary>
    internal void SkinTuned(string skin) => looks.RefreshSkin(skin, DrawAgain);

    /// <summary>Penumbra started again - updated, reloaded: the collections made in it are gone. All of them made again, the
    /// stand-ins with them - else every one was given a collection that isn't there, till this plugin was loaded again.</summary>
    internal void PenumbraStarted() {
        RemoveAllLeashActors();
        looks.PenumbraStarted();
    }

    /// <summary>(Bone update) this one needs a leash of their own - made (UI thread) if there isn't one.</summary>
    internal void WantStandIn(nint holder, nint leashed, string skin) {
        Presence.OnThread("a stand-in asked for");
        leashActorsWanted[(holder, leashed)] = skin;
    }

    /// <summary>Theirs hidden this moment.</summary>
    internal unsafe void Hide(nint owner, nint slot) {
        if(ObjectAt(StandInOf(owner, slot)) is var own && own != null && own->DrawObject is var draw && draw != null) draw->IsVisible = false;
    }

    /// <summary>(Dev) how many the liquids have: made, ready, shown now - and how many of them for what's kept.</summary>
    internal unsafe (int Made, int Ready, int Shown, int Kept) Liquids() {
        int made = 0, ready = 0, shown = 0, kept = 0;
        foreach(var (key, a) in leashActors) {
            if(!CumType(TypePart(a.Skin))) continue;
            made++;
            if(FluidSlots.Lying(key.Leashed)) kept++;
            if(a.Stage != 2 || ObjectAt(a.Address) is var own && own == null) continue;
            ready++;
            var draw = own->DrawObject;
            if(draw != null && draw->IsVisible) shown++;
        }
        return (made, ready, shown, kept);
    }

    /// <summary>Their own leash object, if it's made and drawn - and there still: the game takes them too (a zone change), and that's only
    /// seen by the UI pass (UpdateLeashActors), after the props have been posed on it.</summary>
    internal nint StandInOf(nint holder, nint leashed) {
        Presence.OnThread("a stand-in looked up");
        return leashActors.TryGetValue((holder, leashed), out var a) && a.Stage == 2 && Presence.Has(a.Address) ? a.Address : 0;
    }

    /// <summary>One of the plugin's own stand-ins (a leash, a phone) - not a real minion.</summary>
    internal bool IsStandIn(nint obj) {
        if(LooseModels.IsLooseBody(obj)) return true;
        Presence.OnThread("whether it's a stand-in");
        foreach(var a in leashActors.Values) if(a.Address == obj) return true;
        return false;
    }

    /// <summary>A cum stand-in's model checked to be its own (one that took another's slot can come out with the other's
    /// files - blobs drawn as strands are long thin lines across the floor): only then is it shown.</summary>
    internal bool StandInChecked(nint holder, nint leashed) {
        if(!leashActors.TryGetValue((holder, leashed), out var a) || a.Stage != 2) return false;
        // (a cum stand-in's model looked at again and again, not just once: one checked fine and then drawn again with
        // the other look's model - the strands' tubes on the blobs' bones - drew lines from the pieces to the folded
        // ones at your feet. Hidden while it's wrong; the file check below put back to fix it)
        if(!looks.ForAll && !looks.Vanilla && CumType(TypePart(a.Skin))) {
            var now = DateTime.UtcNow;
            if((now - a.VerifiedAt).TotalSeconds > 0.25) {
                a.VerifiedAt = now;
                var file = LeashModelFile(a.Address);
                if(file != null) {
                    var name = file.Replace('/', '\\');
                    var slash = name.LastIndexOf('\\');
                    a.ModelOk = string.Equals(slash >= 0 ? name[(slash + 1)..] : name, $"m8146b0001_{TypePart(a.Skin)}.mdl", StringComparison.OrdinalIgnoreCase);
                    // (...and in its own colour: one that took the slot of another colour's can come out with the other's
                    // material - the same model, so it passed, and what's kept changed colour)
                    if(a.ModelOk && LeashMaterialFile(a.Address) is { } material && StandInLooks.WrongSkinMaterial(a.Skin, material)) { a.ModelOk = false; name = material; }
                    if(!a.ModelOk && a.FileChecked) { a.FileChecked = false; Log.Warning($"[leash] a cum stand-in is drawn with {name} now - hidden, its files given again"); }
                }
            }
            if(!a.ModelOk) return false;
            if(!a.Dumped) { a.Dumped = true; DumpStandIn(a); }
        }
        // (a blob or strand stand-in drawn with the leash's 16-bone skeleton - its files mixed up with another's: its
        // pieces past the 16th would sit where the model was built, in a heap. Hidden till it has them all)
        if(!looks.ForAll && !looks.Vanilla && looks.Big(TypePart(a.Skin))) {
            unsafe {
                var pose = MinionPose(a.Address, out _);
                if(pose == null || LeashBoneN(pose, CumBones - 1) < 0) return false;
            }
        }
        if(a.FileChecked || looks.ForAll || looks.Vanilla) return true;
        return a.FileTries == 0 && (DateTime.UtcNow - a.DrawnAt).TotalSeconds > 2.5;   // (couldn't be judged: shown after a while)
    }

    /// <summary>(Bone update, after the leashes and the phones) the stand-ins nobody holds this frame, not seen any more.</summary>
    internal unsafe void HideUnheldStandIns(HeldStandIns held) {
        // the plugin's own leashes no longer held this frame: hidden at once (not dropped to lie as modelled for the
        // moment till they're taken away)
        // (and put far under the ground, tiny: hidden alone, a phone put away still showed for a moment - as modelled,
        // out in front of whoever had it - before it was taken away)
        foreach(var ((_, slot), a) in leashActors) {
            var whose = slot == PhoneSlot || slot == StickSlot ? HeldStandIns.Whose.Phones : PropStandInSlot(slot) ? HeldStandIns.Whose.Others : HeldStandIns.Whose.Leashes;
            if(a.Stage != 2 || !held.Unheld(a.Address, whose)) continue;
            var unheld = ObjectAt(a.Address);
            if(unheld == null) continue;   // (the game's taken it: UpdateLeashActors forgets it)
            var hide = unheld->DrawObject;
            if(hide != null && hide->IsVisible) hide->IsVisible = false;
            var where = (Vector3)unheld->Position;
            if(where.Y > -500f && float.IsFinite(where.X + where.Y + where.Z)) {
                MinionPose(a.Address, out var under);
                PlaceStandIn(a.Address, under, new Vector3(where.X, where.Y - 1000f, where.Z), 0.01f);
            }
        }
    }

    /// <summary>A stand-in that's a prop of yours, not a leash on someone (the phone, the test toy, the drips): its "leashed" half
    /// a number of its own, not a character.</summary>
    internal static bool PropStandInSlot(nint leashed) => RpSlot(leashed) || leashed == PhoneSlot || leashed == StickSlot || RemoteToySlot(leashed) || ToyHandSlot(leashed) || leashed == TestToy.Slot || FluidSlots.Any(leashed);

    /// <summary>Every frame (UI): leashes made for those who need one, and taken away when they don't any more.</summary>
    internal unsafe void UpdateLeashActors() {
        using var lentWanted = Spare.List(out List<(nint Holder, nint Leashed)> wanted);
        using var lentSkins = Spare.Map(out Dictionary<(nint, nint), string> skins);
        foreach(var (which, skin) in leashActorsWanted) { wanted.Add(which); skins[which] = skin; }
        leashActorsWanted.Clear();
        var now = DateTime.UtcNow;
        var territory = Client.TerritoryType;
        if(looks.LeashModAllExpire()) {
            foreach(var (key, a) in leashActors.ToList()) RemoveLeashActor(key, a);
            Log.Information("[leash] files off every Wind-Up Leviathan again - each stand-in its own");
        }
        looks.RefreshLooks(redraw ??= DrawAgain);
        drawn ??= DrawnWith;
        // (yours before anyone's: what room there is, for what you hold)
        if(wanted.Count > 1) if(SelfActor()?.Address is { } self) wanted.Sort((a, b) => (a.Holder == self ? 0 : 1).CompareTo(b.Holder == self ? 0 : 1));
        foreach(var key in wanted) {
            var skin = skins[key];
            var isPhone = PropStandInSlot(key.Leashed);
            if(isPhone && (looks.LeashSkinFailed(skin) || looks.ForAll)) continue;   // (a phone's its own look, or none)
            if(looks.LeashSkinFailed(skin)) skin = LeashSkinClassic;
            // (too many new looks from one holder: what they have stays as it is for now)
            if(!looks.ForAll && !looks.Coming(skin) && looks.LooksLeft(key.Holder, skin) < 1) {
                if(leashActors.TryGetValue(key, out var kept)) kept.WantedAt = now;
                continue;
            }
            looks.WantedNow(skin);
            // (its skin changed: a new one in the new skin - this one's taken away. One in the plain skin because the look
            // asked for couldn't be made stays: it used to be taken away and made again in the plain skin every frame - never
            // drawn, four lines in the log each time)
            if(leashActors.TryGetValue(key, out var have) && have.Skin != skin && have.Asked != skin && !looks.ForAll) {
                // (another colour of the same: this one till its files are written)
                if(TypePart(have.Skin) == TypePart(skin) && looks.PrepareLeashSkin(skin, drawn, key.Holder) == null) { have.WantedAt = now; continue; }
                RemoveLeashActor(key, have);
                have = null;
            }
            // (...but its own look tried again every few seconds: room made since, it's made again in that one)
            if(have != null && have.Skin != skin && have.Asked == skin && !looks.ForAll && (now - have.AskedAgainAt).TotalSeconds > 5) {
                var again = looks.PrepareLeashSkin(skin, drawn);
                if(again != null) have.AskedAgainAt = now;
                if(again == true) { RemoveLeashActor(key, have); have = null; }
            }
            if(have != null) { have.WantedAt = now; continue; }
            // (the same holder's leash that isn't wanted as it was any more - the carried one just clipped on, or one
            // unclipped back into the hands: the same object carries on, no new one to wait for)
            (nint, nint)? spare = null;
            foreach(var (other, a) in leashActors)
                if(other.Holder == key.Holder && !wanted.Contains(other) && a.Stage == 2 && (a.Skin == skin || a.Asked == skin)) { spare = other; break; }
            if(spare is { } from) {
                leashActors.Remove(from, out var a);
                leashActors[key] = a!;
                a!.WantedAt = now;
                continue;
            }
            if(!Presence.Has(key.Holder) || BetweenAreas || looks.LeashOwnFailed || !looks.PrepareLeashFiles()) continue;
            var asked = skin;
            var ready = looks.ForAll ? true : looks.PrepareLeashSkin(skin, drawn, key.Holder);
            if(ready == null) continue;   // (its files being written: a frame or a few)
            if(ready == false) { if(RpSlot(key.Leashed) && !looks.LeashSkinFailed(skin)) noRoom(key.Holder); if(isPhone) continue; skin = LeashSkinClassic; }
            MakeLeashActor(key, now, territory, skin, asked);
        }
        using var lent1 = Spare.List(leashActors, out var now1);
        foreach(var (key, a) in now1) {
            var holder = key.Holder;
            // (no longer needed: gone at once - it used to linger, lying stiff where it was left)
            var gone = (now - a.WantedAt).TotalSeconds > 0.3 || a.Territory != territory || !Presence.Has(holder) ||
                (key.Leashed != 0 && !PropStandInSlot(key.Leashed) && !Presence.Has(key.Leashed));
            // (the game's taken it - somebody else in its slot isn't it either)
            if(!a.Own.There) { leashActors.Remove(key); continue; }
            if(gone) { RemoveLeashActor(key, a); continue; }
            var obj = (GameObjectStruct*)a.Address;
            // (nameless and not targetable: it showed the name of the NPC it was copied from - "GATE Keeper")
            Nameless(a.Address);
            if(a.Kind != ObjectKind.None) continue;   // (not itself yet: Penumbra goes by its kind)
            if(a.Stage == 0) {
                // the leash's own files, for this object only - then it's drawn
                if(!looks.ForAll && !looks.Vanilla) {   // (the dev's crash test: left as the plain minion)
                    // (none given its files while another is still loading its own - see where it's drawn)
                    if((now - leashLastFirstDraw).TotalSeconds < 0.25) continue;
                    var collection = looks.CollectionOf(a.Skin);
                    var result = -1;   // (Penumbra not there: a try that failed, like any other)
                    try { result = PenumbraFunc<Guid, int, bool, int>("Penumbra.AssignTemporaryCollection.V5", collection, obj->ObjectIndex, true); } catch(Exception) { }
                    Log.Information($"[leash] object {obj->ObjectIndex}: Penumbra collection assigned ({result})");
                    // (not taken: asked again the next frames - a stand-in only just made isn't always one Penumbra can
                    // place yet - and only after that every Leviathan gets the files, for a while)
                    if(result is not 0 && ++a.AssignTries < 3) continue;
                    if(result is not 0) looks.LeashFilesForAll();
                }
                a.Stage = 1;
                continue;
            }
            if(a.Stage == 1) {
                // (one stand-in drawn for the first time at a time, a moment apart: several loading their models at once
                // got each other's files - a strand drawn with the blobs' model came out as dots, the blobs with the
                // strands' as long ropes)
                if((now - leashLastFirstDraw).TotalSeconds < 0.25) continue;
                leashLastFirstDraw = now;
                // (its own files asked for again right before it's drawn: to Penumbra they're all the same nameless copy
                // of you, so whichever was given its files last, all of them were drawn with those - of several made in
                // one go, every one came out in the last one's colour)
                if(!looks.ForAll && !looks.Vanilla) {
                    var own = looks.CollectionOf(a.Skin);
                    try { PenumbraFunc<Guid, int, bool, int>("Penumbra.AssignTemporaryCollection.V5", own, obj->ObjectIndex, true); } catch(Exception) { }
                }
                // (the look's set again just before it's drawn - the game puts back the copied one's in between: it was
                // drawn as the NPC it was copied from)
                SetLeashLook((CharacterStruct*)a.Address);
                obj->EnableDraw();
                a.Stage = 2;
                a.DrawnAt = now;
                continue;
            }
            // drawn as anything but the leash's model: hidden at once, the look set again, drawn again (a few tries)
            if(a.Stage == 2 && ((CharacterStruct*)a.Address)->ModelContainer.ModelCharaId != (int)looks.LeashModelWanted) {
                obj->DisableDraw();
                if(++a.LookTries > 5) { Log.Warning("[leash] the leash object won't take the leash's model - taken away"); looks.LeashOwnFailed = true; RemoveLeashActor(key, a); continue; }
                Log.Warning($"[leash] object {obj->ObjectIndex} came out with model {((CharacterStruct*)a.Address)->ModelContainer.ModelCharaId} - set again");
                a.Stage = 1;
                continue;
            }
            // drawn with the wrong one's model - a phone where a leash should be, or the other way round: the object took
            // the slot of one taken away just before, and was drawn with its files. Its own files given again, drawn again
            if(a.Stage == 2 && !a.FileChecked && !looks.ForAll && !looks.Vanilla && (now - a.DrawnAt).TotalSeconds > 0.6 &&
               LeashModelFile(a.Address) is { } file) {
                var expected = TypePart(a.Skin) == LeashTypeChain ? "m8146b0001.mdl" : $"m8146b0001_{TypePart(a.Skin)}.mdl";
                var name = file.Replace('/', '\\');
                var slash = name.LastIndexOf('\\');
                var fileName = slash >= 0 ? name[(slash + 1)..] : name;
                // (judged only when it's Penumbra's file - "|...|C:\...\file.mdl" - and one of ours)
                // (a cum stand-in judged whatever the file came from: one drawn with the leash chain from an installed
                // leash mod - not Penumbra's temporary file - was taken as fine, and its bones drew long chain lines)
                var strict = CumType(TypePart(a.Skin)) && fileName.StartsWith("m8146b0001", StringComparison.OrdinalIgnoreCase);
                // (and one from our own leash folder - the plugin's temporary mod, no '|' in its path: several made at once got each
                // other's files, a whole leash drawn where a toy or the phone should be - toy remote)
                var ownFile = file.Contains('|') || name.Contains(Path.Combine(Interface.GetPluginConfigDirectory(), "leash") + '\\', StringComparison.OrdinalIgnoreCase);
                // (a cum stand-in in another colour's material - its own model, the other's files: given again the same way)
                var material = CumType(TypePart(a.Skin)) ? LeashMaterialFile(a.Address) : null;
                var wrongColour = material != null && StandInLooks.WrongSkinMaterial(a.Skin, material);
                if(wrongColour && string.Equals(fileName, expected, StringComparison.OrdinalIgnoreCase)) { fileName = FileNameOf(material!); expected = $"skin_{SkinFileName(a.Skin)}_*.mtrl"; }
                if(!wrongColour && ((!strict && !ownFile) || string.Equals(fileName, expected, StringComparison.OrdinalIgnoreCase) ||
                   !fileName.StartsWith("m8146b0001", StringComparison.OrdinalIgnoreCase))) {
                    a.FileChecked = true;   // (right - or not one of ours to judge: left be)
                } else if((now - leashLastFirstDraw).TotalSeconds < 0.25) {
                    continue;   // (drawn again only once nothing else is loading - the same mix-up again, else)
                } else if(++a.FileTries <= 2) {
                    leashLastFirstDraw = now;
                    Log.Warning($"[leash] object {obj->ObjectIndex} drawn as {fileName}, should be {expected} - its files given again, drawn again");
                    var collection = looks.CollectionOf(a.Skin);
                    try {
                        PenumbraFunc<Guid, int, bool, int>("Penumbra.AssignTemporaryCollection.V5", collection, obj->ObjectIndex, true);
                        Interface.GetIpcSubscriber<int, int, object>("Penumbra.RedrawObject.V5").InvokeAction(obj->ObjectIndex, 0);
                    } catch(Exception) { }
                    a.DrawnAt = now;
                    continue;
                } else {
                    // (still the wrong one: made again from scratch - next frame)
                    Log.Warning($"[leash] object {obj->ObjectIndex} still drawn as {fileName} - made again");
                    RemoveLeashActor(key, a);
                    continue;
                }
            }
            if(a.Stage == 2 && !a.Worked && HasLeashBones(a.Address)) {   // (working: a later failure waits the least)
                a.Worked = true;
                looks.Worked();
            }
            // drawn, but not as the leash (Penumbra didn't give this one object the files): every Wind-Up Leviathan
            // gets them then, and it's drawn again; still not - the real minion with the mod instead
            if(a.Stage == 2 && !looks.Vanilla && (now - a.DrawnAt).TotalSeconds > 2.5 && !HasLeashBones(a.Address)) {
                if(a.Retries == 0 && looks.LeashFilesForAll()) {
                    a.Retries = 1;
                    a.DrawnAt = now;
                    try { Interface.GetIpcSubscriber<int, int, object>("Penumbra.RedrawObject.V5").InvokeAction(obj->ObjectIndex, 0); } catch(Exception) { }
                    Log.Warning($"[leash] object {obj->ObjectIndex} wasn't drawn as the leash - files for every Wind-Up Leviathan, drawn again");
                } else {
                    looks.LeashOwnFailed = true;
                    Log.Warning("[leash] the plugin's own leash didn't work - using a Wind-Up Leviathan with the mod instead");
                    RemoveLeashActor(key, a);
                }
            }
        }
    }

    private const float LeashActorLift = 2.2f;   // (how far above you a leash's stand-in is made)

    private unsafe void MakeLeashActor((nint Holder, nint Leashed) key, DateTime now, uint territory, string skin, string asked) {
        var holder = key.Holder;
        if(Objects.LocalPlayer is not { } you) return;   // (set up from you, below - logging out: no leash made)
        if(ownObjects.Make(out var made) is not { } own) {
            if(RpSlot(key.Leashed)) noRoom(holder); else Log.Warning("[leash] no free object slot for a leash");
            return;
        }
        // (set up from you - not an NPC nearby: a copy of an NPC kept being that NPC to the game - its chat bubbles
        // came up over the leash. Penumbra's link to you is undone below, and the leash's own files go on it)
        var source = (CharacterStruct*)you.Address;
        made->CharacterSetup.CopyFromCharacter(source, CharacterSetupContainer.CopyFlags.Position);
        // (your effects and statuses aren't the leash's: emptied, nothing of yours kept)
        ForgetCopiedEffects((CharacterStruct*)made);
        SetLeashLook((CharacterStruct*)made);
        var obj = (GameObjectStruct*)made;
        Nameless((nint)made);   // (straight away - not your name on it even for a frame: other plugins go by names)
        unparent(obj->ObjectIndex);
        // (just above you - the leash itself is drawn by its bones, wherever this is)
        var at = ((GameObjectStruct*)holder)->Position;
        obj->SetPosition(at.X, at.Y + LeashActorLift, at.Z);
        leashActors[key] = new LeashActor { Own = own, ObjectIndex = obj->ObjectIndex, Territory = territory, WantedAt = now, Skin = skin, Asked = asked, AskedAgainAt = now };
        Log.Information($"[leash] leash object made (object {obj->ObjectIndex}, kind {obj->ObjectKind}/{obj->SubKind}, model {looks.LeashModel}) for {who(holder)}");
        if(BrioHere()) KeepOutOfBrio(leashActors[key]);   // (only with Brio loaded: nobody else lists them)
    }

    private static DateTime brioLookedAt;
    private static bool brioHere;

    /// <summary>Whether Brio's loaded (looked up every few seconds).</summary>
    internal static bool BrioHere() {
        var now = DateTime.UtcNow;
        if((now - brioLookedAt).TotalSeconds < 5) return brioHere;
        brioLookedAt = now;
        brioHere = false;
        try {
            foreach(var p in Interface.InstalledPlugins) if(p.IsLoaded && p.InternalName == "Brio") { brioHere = true; break; }
        } catch(Exception) { }
        return brioHere;
    }

    /// <summary>One just made isn't an actor to Brio: it lists every character made, looked at once - at the start of the next
    /// tick - and an accessory is all it leaves out. So it's one till then, and itself again (StandInKindsBack) before the
    /// game's own update that tick. (Not drawn yet all that time)</summary>
    private static unsafe void KeepOutOfBrio(LeashActor a) {
        var obj = (GameObjectStruct*)a.Address;
        a.Kind = obj->ObjectKind;
        obj->ObjectKind = ObjectKind.Ornament;
    }

    /// <summary>(Every tick - after Brio's look, before the game's own update) the ones just made: themselves again.</summary>
    internal void StandInKindsBack() {
        foreach(var a in leashActors.Values) KindBack(a);
    }

    private static unsafe void KindBack(LeashActor a) {
        if(a.Kind == ObjectKind.None) return;
        if(a.Own.Is != OwnIs.Gone) ((GameObjectStruct*)a.Address)->ObjectKind = a.Kind;
        a.Kind = ObjectKind.None;
    }

    private unsafe void RemoveLeashActor((nint, nint) key, LeashActor a) {
        leashActors.Remove(key);
        KindBack(a);   // (the game takes it away by its kind)
        ownObjects.LetGo(a.Own);
        Log.Information($"[leash] leash object {a.ObjectIndex} taken away");
    }

    internal void RemoveAllLeashActors() {
        foreach(var (key, a) in leashActors.ToList()) RemoveLeashActor(key, a);
        looks.Over(ownObjects.OnceGone);
    }

    /// <summary>What a copy took over from whoever it was copied from - their statuses, their visual effects (the
    /// game's own effect objects: theirs, not to be shared), the effect flags: cleared, nothing freed (it's theirs).
    /// (Copied from you standing in a hot spring's steam, a new leash crashed the game the moment it was updated.)</summary>
    internal static unsafe void ForgetCopiedEffects(CharacterStruct* c) {
        // the effect flags (EffectContainer.StatusEffects - one byte)
        ((byte*)&c->Effects)[0x30] = 0;
        // (not the visual effects: VfxContainer's slots are the game's own - wiping them crashed it in VfxContainer.Update)
        // the statuses (StatusManager: _status 0x8..0x3C8, NumValidStatuses 0x3D8)
        var statuses = (byte*)&((FFXIVClientStructs.FFXIV.Client.Game.Character.BattleChara*)c)->StatusManager;
        for(var i = 0x8; i < 0x3C8; i++) statuses[i] = 0;
        statuses[0x3D8] = 0;
    }

    /// <summary>No name over it and no targeting it: the copied NPC's name id and the targetable flag cleared.</summary>
    internal static unsafe void Nameless(nint actor) {
        var c = (CharacterStruct*)actor;
        c->NameId = 0;
        c->EventHandlerNameId = 0;
        c->TransformationNameId = 0;
        var obj = (GameObjectStruct*)actor;
        obj->BaseId = 0;      // (nobody's: no NPC's chat bubbles or the like)
        obj->LayoutId = 0;
        obj->TargetableStatus &= ~ObjectTargetableFlags.IsTargetable;
        var name = obj->Name;
        if(name.Length > 0 && name[0] != 0) name.Clear();
    }

    /// <summary>The leash object's look: the Wind-Up Leviathan's model, nothing else (no body, no gear).</summary>
    private unsafe void SetLeashLook(CharacterStruct* c) {
        c->ModelContainer.ModelCharaId = (int)looks.LeashModelWanted;
        c->ModelContainer.ModelSkeletonId = 0;
        c->DrawData.CustomizeData = default;
        // (but a real race kept on it - race, sex, body, height, clan: a hot spring's steam has the game work out the height
        // of everyone in it, and Penumbra's height hook looks the clan up - clan 0 went past its table and crashed the game)
        var look = (byte*)&c->DrawData.CustomizeData;
        look[0] = 1; look[1] = 0; look[2] = 1; look[3] = 50; look[4] = 1;
        for(var slot = 0; slot < 10; slot++) c->DrawData.Equipment((DrawDataContainer.EquipmentSlot)slot) = default;
        for(var slot = 0; slot < 2; slot++) c->DrawData.Weapon((DrawDataContainer.WeaponSlot)slot).ModelId = default;
    }

    /// <summary>The model file a stand-in's drawn with (as Penumbra gave it) - null: not drawn yet.</summary>
    /// <summary>(Debug) a cum stand-in's model's bones as the game tied them to the skeleton, and which skeleton it has.</summary>
    private static unsafe void DumpStandIn(LeashActor a) {
        try {
            var own = ObjectAt(a.Address);
            var draw = own != null ? own->DrawObject : null;
            if(draw == null) return;
            var cb = (FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase*)draw;
            var model = cb->SlotCount > 0 && cb->Models != null ? cb->Models[0] : null;
            var sk = cb->Skeleton;
            var skFile = sk != null && sk->PartialSkeletonCount > 0 && sk->PartialSkeletons[0].SkeletonResourceHandle != null ? ((FFXIVClientStructs.FFXIV.Client.System.Resource.Handle.ResourceHandle*)sk->PartialSkeletons[0].SkeletonResourceHandle)->FileName.ToString() + $" (bones {sk->PartialSkeletons[0].SkeletonResourceHandle->BoneCount})" : "?";
            var pose = MinionPose(a.Address, out _);
            var poseBones = pose != null ? pose->Skeleton->Bones.Length : -1;
            var list = new System.Text.StringBuilder();
            if(model != null && model->BoneList != null)
                for(var i = 0; i < model->BoneCount; i++) list.Append(((ushort*)model->BoneList)[i]).Append(' ');
            Log.Information($"[leash] cum stand-in {a.Index}: skeleton {skFile} ({poseBones} bones in its pose, {(sk != null ? sk->PartialSkeletonCount : 0)} partials); model bones {(model != null ? model->BoneCount : -1)}: {list}");
        } catch(Exception e) { Log.Warning($"[leash] dump failed: {e}"); }
    }

    internal static unsafe string? LeashModelFile(nint actor) {
        var own = ObjectAt(actor);
        var draw = own != null ? own->DrawObject : null;
        if(draw == null || draw->Object.GetObjectType() != FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType.CharacterBase) return null;
        var characterBase = (FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase*)draw;
        if(characterBase->SlotCount <= 0 || characterBase->Models == null) return null;
        var model = characterBase->Models[0];
        if(model == null || model->ModelResourceHandle == null) return null;
        var name = ResourcePath(ref model->ModelResourceHandle->ResourceHandle.FileName);
        return string.IsNullOrEmpty(name) ? null : name;
    }

    /// <summary>The material its model is drawn with now (the file's name as the game holds it), if it has one loaded.</summary>
    internal static unsafe string? LeashMaterialFile(nint actor) {
        var own = ObjectAt(actor);
        var draw = own != null ? own->DrawObject : null;
        if(draw == null || draw->Object.GetObjectType() != FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType.CharacterBase) return null;
        var characterBase = (FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase*)draw;
        if(characterBase->SlotCount <= 0 || characterBase->Models == null) return null;
        var model = characterBase->Models[0];
        if(model == null || model->MaterialCount <= 0 || model->Materials == null) return null;
        var material = model->Materials[0];
        if(material == null || material->MaterialResourceHandle == null) return null;
        var name = ResourcePath(ref ((FFXIVClientStructs.FFXIV.Client.System.Resource.Handle.ResourceHandle*)material->MaterialResourceHandle)->FileName);
        return string.IsNullOrEmpty(name) ? null : name;
    }

    internal static unsafe bool HasLeashBones(nint actor) {
        var pose = MinionPose(actor, out _);
        return pose != null && LeashBone(pose, "j_leash_00") >= 0;
    }
}
