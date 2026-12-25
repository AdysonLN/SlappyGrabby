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

// The leash without a minion: the plugin carries the leash's files (LeashFiles/, in the dll) and has Penumbra load them
// for one object only - a leash of its own, made on your screen alone (like the old copies) for each leash that's out:
// the Wind-Up Leviathan's model, which those files turn into the leash. Nobody has to own the minion or have it out, or
// install a mod. Penumbra missing (or saying no): a real Wind-Up Leviathan with the Slappy Leash mod is still used.
public sealed partial class Plugin {
    internal sealed class LeashActor {
        public ushort Index;          // (client object index)
        public nint Address;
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

    // ---- skins: the leash's material, one per skin (the metal: shiny - metalness from the colour table, as gold rings'
    // in [Hanzo] Rings and Nails - on the Dawntrail character shader); each skin its own Penumbra collection
    internal const string LeashSkinClassic = "classic";
    internal static readonly (string Id, string Name, Vector3 Swatch)[] LeashSkins = {
        ("steel", "Steel", new(0.62f, 0.63f, 0.66f)),
        ("silver", "Silver", new(0.95f, 0.95f, 0.97f)),
        ("gold", "Gold", new(0.878f, 0.482f, 0.103f)),
        ("rosegold", "Rose gold", new(0.90f, 0.50f, 0.40f)),
        ("copper", "Copper", new(0.85f, 0.42f, 0.25f)),
        ("black", "Black", new(0.10f, 0.10f, 0.11f)),
        (LeashSkinClassic, "Default", new(0.30f, 0.30f, 0.32f)),
    };
    private const string LeashMaterialPath = "chara/monster/m8146/obj/body/b0001/material/v0001/mt_m8146b0001_a.mtrl";
    private const string LeashModelPath = "chara/monster/m8146/obj/body/b0001/model/m8146b0001.mdl";

    // ---- types: the leash's model (each its own .mdl on the same skeleton - LeashFiles/m8146b0001_<type>.mdl)
    internal const string LeashTypeChain = "chain";
    internal static readonly (string Id, string Name)[] LeashTypes = {
        (LeashTypeChain, "Chain"),
        ("thin", "Thin chain"),
        ("leather", "Leather"),
        ("retract", "Retractable"),
        ("nipple", "Nipple chain"),
        ("plug", "Plug"),
        ("cuffs", "Handcuffs"),
        ("cockring", "Penis ring"),
    };

    internal static string LeashTypeName(string key) {
        var type = TypePart(key);
        foreach(var (id, name) in LeashTypes) if(id == type) return name;
        return type;
    }

    /// <summary>The type part of a look's key ("leather/gold|5a1020" - no type: the chain).</summary>
    internal static string TypePart(string key) => key.IndexOf('/') is var slash and >= 0 ? key[..slash] : LeashTypeChain;
    private readonly Dictionary<string, Guid> leashSkinCollections = new();
    // (a look whose collection couldn't be made: when - tried again a minute on. It was for the whole session: one failure
    // at login, Penumbra not up yet, and that look's liquid never showed again until a reload)
    private readonly Dictionary<string, DateTime> leashSkinsFailed = new();
    private const double LeashSkinRetrySeconds = 60;

    private bool LeashSkinFailed(string skin) {
        if(!leashSkinsFailed.TryGetValue(skin, out var at)) return false;
        if((DateTime.UtcNow - at).TotalSeconds < LeashSkinRetrySeconds) return true;
        leashSkinsFailed.Remove(skin);
        return false;
    }

    private void LeashSkinFails(string skin) => leashSkinsFailed[skin] = DateTime.UtcNow;
    private readonly Dictionary<string, DateTime> leashSkinWantedAt = new();   // (when each look was last asked for - the one wanted longest ago makes room first)
    private DateTime leashSkinsFullSaidAt;
    private const int LeashSkinsMost = 40;   // (looks with a collection of their own at once - more: one not in use let go of first)

    // (new looks, by who holds them: a handful at once, then about one a second - someone going through colours had one
    // made for each, a collection, a file and a stand-in every time)
    private const float LooksAtOnce = 8;
    private readonly Dictionary<nint, (float Left, DateTime At)> looksLeft = ByAddress.Map<(float Left, DateTime At)>();

    /// <summary>How many new looks this holder can have made now (one that's made already: always).</summary>
    private float LooksLeft(nint holder, string skin) {
        if(skin == LeashSkinClassic || leashSkinCollections.ContainsKey(skin) || !looksLeft.TryGetValue(holder, out var l)) return LooksAtOnce;
        return MathF.Min(l.Left + (float)(DateTime.UtcNow - l.At).TotalSeconds, LooksAtOnce);
    }

    private void TakeLook(nint holder, string skin) {
        if(skin != LeashSkinClassic && !leashSkinCollections.ContainsKey(skin)) looksLeft[holder] = (LooksLeft(holder, skin) - 1, DateTime.UtcNow);
    }

    // A leash's look is a key: its type (left out: the chain), its skin, its handle's colour (left out: the skin's own) -
    // "gold", "gold|5a1020", "leather/gold|5a1020" (sRGB hex)

    /// <summary>The skin part of a look's key.</summary>
    internal static string SkinPart(string key) {
        var slash = key.IndexOf('/');
        var rest = slash >= 0 ? key[(slash + 1)..] : key;
        return rest.IndexOf('|') is var bar and >= 0 ? rest[..bar] : rest;
    }

    /// <summary>The handle colour of a look's key (sRGB, 0..1) - null: the skin's own leather.</summary>
    internal static Vector3? HandlePart(string key) {
        var bar = key.IndexOf('|');
        if(bar < 0 || key.Length - bar - 1 != 6 || !uint.TryParse(key[(bar + 1)..], System.Globalization.NumberStyles.HexNumber, null, out var rgb)) return null;
        return new Vector3((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF) / 255f;
    }

    internal static string LookKey(string skin, Vector3? handle) => LookKey(LeashTypeChain, skin, handle);

    internal static string LookKey(string type, string skin, Vector3? handle) {
        var key = type == LeashTypeChain ? skin : $"{type}/{skin}";
        if(handle is not { } c) return key;
        int R(float v) => (int)MathF.Round(Math.Clamp(v, 0, 1) * 255);
        return $"{key}|{R(c.X):x2}{R(c.Y):x2}{R(c.Z):x2}";
    }

    internal static string LeashSkinName(string id) {
        var skin = SkinPart(id);
        foreach(var (skinId, name, _) in LeashSkins) if(skinId == skin) return name;
        return skin;
    }

    /// <summary>A look's key made sure of: a skin there is (else the classic), its handle colour kept if it reads.</summary>
    internal static string KnownSkin(string? id) {
        if(string.IsNullOrEmpty(id)) return LeashSkinClassic;
        var type = KnownType(TypePart(id));
        var skin = SkinPart(id);
        foreach(var (skinId, _, _) in LeashSkins)
            if(skinId == skin) return LookKey(type, skin, skin == LeashSkinClassic ? null : HandlePart(id));
        return LookKey(type, LeashSkinClassic, null);
    }

    internal static string KnownType(string? type) {
        foreach(var (id, _) in LeashTypes) if(id == type) return id;
        return LeashTypeChain;
    }

    /// <summary>The look picked now: the type and skin picked last, with the handle colour picked (if any).</summary>
    private string PickedLook() => KnownSkin(LookKey(KnownType(config.LeashType), SkinPart(KnownSkin(config.LeashSkin)), config.LeashHandleColor));

    /// <summary>The files a look's collection gets: the leash's, with its type's model and its skin's material.</summary>
    private Dictionary<string, string> PathsFor(string key, string? material = null) {
        if(RpPaths(key) is { } props) return props;   // (an RP prop: RpProps.cs)
        using var alone = lookFilesLock.EnterScope();
        var paths = new Dictionary<string, string>(leashPaths);
        if(SkinPart(key) != LeashSkinClassic) paths[LeashMaterialPath] = material ?? WriteSkinMaterial(key);
        var type = TypePart(key);
        if(type != LeashTypeChain) {
            var resource = $"m8146b0001_{type}.mdl";
            var file = Path.Combine(Interface.GetPluginConfigDirectory(), "leash", resource);
            if(!File.Exists(file) || leashTypeWritten.Add(type)) {
                using var stream = typeof(Plugin).Assembly.GetManifestResourceStream($"GrabbySlappy.Leash.{resource}");
                if(stream == null) throw new FileNotFoundException($"{resource} missing from the plugin");
                using var output = File.Create(file);
                stream.CopyTo(output);
            }
            // (a see-through toy: the model's vertex colours' alpha is how solid it's drawn, as the cum's - a copy with it set)
            if(Array.IndexOf(ToyTypes, type) >= 0 && ToySolidOf(SkinPart(key)) is { } toySolid) file = ToyModelSolid(file, type, toySolid);
            paths[LeashModelPath] = file;
            if(type == DroolType) {
                foreach(var map in DroolMaps) {
                    var texture = Path.Combine(Interface.GetPluginConfigDirectory(), "leash", map);
                    using var data = typeof(Plugin).Assembly.GetManifestResourceStream($"GrabbySlappy.Leash.{map}")
                        ?? throw new FileNotFoundException($"{map} missing from the plugin");
                    using(var output = File.Create(texture)) data.CopyTo(output);
                    paths[DroolTexturePath + map] = texture;
                }
            } else if(CumType(type)) { paths[DripNormalPath] = WriteDripNormal(); paths[CumIdPath] = WriteCumId(); }
            else if(Array.IndexOf(ToyTypes, type) >= 0 && ToySolidOf(SkinPart(key)) is { } solid) paths[ToyNormalPath(solid)] = WriteDripNormal(solid);   // (a see-through toy)
            // (the cum model - blobs and strands in one: on the cum skeleton, the leash's own with many more bones,
            // j_leash_00..247; only its look's collection gets it, the leash keeps its 16)
            if(CumBigType(type)) paths[LeashSkeletonPath] = WriteCumSkeleton();
        }
        return paths;
    }
    private readonly System.Threading.Lock lookFilesLock = new();   // (a look's files: written for a loose weapon off the game's thread, for a stand-in on it)

    private readonly HashSet<string> leashTypeWritten = new();

    /// <summary>A toy's model with every vertex's colour alpha set (the toys' models: ToyModels/build_toys.py's layout - the
    /// vertex count at 648, the second stream after the first, 28 bytes each, its colour at 16..19).</summary>
    private string ToyModelSolid(string from, string type, byte solid) {
        var file = Path.Combine(Path.GetDirectoryName(from)!, $"m8146b0001_{type}_a{solid:x2}.mdl");
        if(File.Exists(file) && File.GetLastWriteTimeUtc(file) >= File.GetLastWriteTimeUtc(from)) return file;
        var bytes = File.ReadAllBytes(from);
        const int VertexAt = 1456;
        int count = BitConverter.ToUInt16(bytes, 648), second = VertexAt + 28 * count;
        if(second + 28 * count > bytes.Length) return from;
        for(var j = 0; j < count; j++) bytes[second + 28 * j + 19] = solid;
        File.WriteAllBytes(file, bytes);
        return file;
    }
    private const string LeashSkeletonPath = "chara/monster/m8146/skeleton/base/b0001/skl_m8146b0001.sklb";
    private bool cumSkeletonWritten;

    /// <summary>The cum skeleton (248 leash bones) written out (once a session) - its file.</summary>
    private string WriteCumSkeleton() {
        var file = Path.Combine(Interface.GetPluginConfigDirectory(), "leash", "skl_m8146b0001_cum.sklb");
        if(!File.Exists(file) || !cumSkeletonWritten) {
            using var stream = typeof(Plugin).Assembly.GetManifestResourceStream("GrabbySlappy.Leash.skl_m8146b0001_cum.sklb");
            if(stream == null) throw new FileNotFoundException("skl_m8146b0001_cum.sklb missing from the plugin");
            using var output = File.Create(file);
            stream.CopyTo(output);
            cumSkeletonWritten = true;
        }
        return file;
    }   // (this session: the type's model written out)

    /// <summary>Which skin this leash has: yours - the carried one's, or the one on them; a pair's - as they said.</summary>
    private string LeashSkinOf(nint holder, nint leashed) => BalloonLeash(holder, leashed, LeashSkinOfPicked(holder, leashed));

    private string LeashSkinOfPicked(nint holder, nint leashed) {
        if(PoseLeashLine(holder, leashed) is { } posed) return posed.Skin;   // (GPose: one put between the two there)
        if(SelfActor() is { } me && me.Address == holder)
            return leashed == 0 ? leashCarrySkin : LeashLineOf(leashed)?.Skin ?? PickedLook();
        if(RemoteFor(holder) is { } remote) {
            if(leashed == 0) return remote.CarrySkin;
            foreach(var line in remote.LeashLines) if(line.Actor == leashed) return line.Skin;
        }
        return LeashSkinClassic;
    }

    // by the one holding the leash and the one on it (0: the free one, carried)
    private readonly Dictionary<(nint Holder, nint Leashed), LeashActor> leashActors = new();
    private readonly Dictionary<(nint Holder, nint Leashed), string> leashActorsWanted = new();   // (asked for by the bone update - with its skin)
    private readonly object leashActorsLock = new();
    private Guid leashCollection = Guid.Empty;
    private bool leashFilesReady, leashModAll;
    // (the files on every Wind-Up Leviathan: only for a while, then each stand-in its own again. It was for the whole
    // session - one slow draw in a busy place, and nobody's cum, milk, squirt, drool, phone or toy showed again until a
    // reload: those can't have files of their own while every Leviathan has the leash's)
    private DateTime leashModAllUntil;
    private int leashModAllTimes;
    // the plugin's own leash didn't work: the mod's minion instead - for a while, then it's tried again (it was for the
    // whole session: one slow draw, or Penumbra not up yet at login, and nobody's leash showed again until a reload)
    private DateTime leashFailedUntil;
    private int leashFails;
    private bool LeashOwnFailed {
        get => DateTime.UtcNow < leashFailedUntil;
        set {
            if(!value) { leashFailedUntil = default; leashFails = 0; return; }
            var wait = Math.Min(15 << Math.Min(leashFails, 3), 120);
            leashFails++;
            leashFailedUntil = DateTime.UtcNow.AddSeconds(wait);
            Log.Warning($"[leash] the plugin's own leash is tried again in {wait}s");
        }
    }
    private DateTime leashLastFirstDraw;

    // (Penumbra started again - updated, reloaded: the collections made in it are gone. All of them made again, the
    // stand-ins with them - else every one was given a collection that isn't there, till this plugin was loaded again)
    private Dalamud.Plugin.Ipc.ICallGateSubscriber<object?>? penumbraStart;
    private volatile bool penumbraStarted;
    private void OnPenumbraStart() => penumbraStarted = true;

    private void PenumbraStartListen() {
        try {
            penumbraStart = Interface.GetIpcSubscriber<object?>("Penumbra.Initialized");
            penumbraStart.Subscribe(OnPenumbraStart);
        } catch(Exception ex) { penumbraStart = null; Log.Warning($"[leash] Penumbra starting can't be listened to: {ex.Message}"); }
    }

    private void PenumbraStartUnlisten() {
        try { penumbraStart?.Unsubscribe(OnPenumbraStart); } catch(Exception) { }
        penumbraStart = null;
    }

    private uint leashModelChara;
    private uint crashTestModelChara;

    /// <summary>The model a leash's stand-in gets: the Wind-Up Leviathan's - or, for the dev's crash test, some other
    /// minion's (nothing of the leash anywhere near it).</summary>
    private uint LeashModelWanted {
        get {
            if(!config.LeashVanillaTest) return leashModelChara;
            if(crashTestModelChara == 0)
                foreach(var row in Data.GetExcelSheet<Lumina.Excel.Sheets.Companion>())
                    if(row.Model.RowId != 0 && row.Model.RowId != leashModelChara && row.RowId > 1) { crashTestModelChara = row.Model.RowId; break; }
            return crashTestModelChara != 0 ? crashTestModelChara : leashModelChara;
        }
    }
    private const string LeashModTag = "SlappyLeash";

    private static readonly (string Resource, string GamePath)[] LeashFileList = {
        ("m8146b0001.mdl", "chara/monster/m8146/obj/body/b0001/model/m8146b0001.mdl"),
        ("skl_m8146b0001.sklb", "chara/monster/m8146/skeleton/base/b0001/skl_m8146b0001.sklb"),
        ("mt_m8146b0001_a.mtrl", "chara/monster/m8146/obj/body/b0001/material/v0001/mt_m8146b0001_a.mtrl"),
        ("v01_m8146b0001_n.tex", "chara/monster/m8146/obj/body/b0001/texture/v01_m8146b0001_n.tex"),
        ("v01_m8146b0001_m.tex", "chara/monster/m8146/obj/body/b0001/texture/v01_m8146b0001_m.tex"),
        ("v01_m8146b0001_id.tex", "chara/monster/m8146/obj/body/b0001/texture/v01_m8146b0001_id.tex"),
    };

    /// <summary>(Bone update) this one needs a leash of their own - made (UI thread) if there isn't one.</summary>
    private void WantStandIn(nint holder, nint leashed, string skin) {
        lock(leashActorsLock) leashActorsWanted[(holder, leashed)] = skin;
    }

    /// <summary>Your leash hidden right now - before anything lets go of it (putting it away, let go of everything).</summary>
    private unsafe void HideMyLeashNow() {
        if(Objects.LocalPlayer is not { } me) return;
        LooseHide(me.Address, 0);
        lock(leashActorsLock)
            if(leashActors.TryGetValue((me.Address, 0), out var a) && a.Stage == 2 && ObjectAt(a.Address) is var own && own != null && own->DrawObject is var draw && draw != null)
                draw->IsVisible = false;
    }

    /// <summary>(Dev) how many stand-in actors the cum has on screen now - and how many pieces they carry.</summary>
    internal unsafe void SayCumActors() {
        int made = 0, ready = 0, shown = 0, kept = 0;
        lock(leashActorsLock)
            foreach(var (key, a) in leashActors) {
                if(!CumType(TypePart(a.Skin))) continue;
                made++;
                if(KeptSlot(key.Leashed)) kept++;
                if(a.Stage != 2 || ObjectAt(a.Address) is var own && own == null) continue;
                ready++;
                var draw = own->DrawObject;
                if(draw != null && draw->IsVisible) shown++;
            }
        lock(looseLock) foreach(var (key, one) in loose) if(CumType(TypePart(one.Look))) {
            made++;
            if(KeptSlot(key.Slot)) kept++;
            if(one.Now is not { Model: not 0 } now) continue;
            ready++;
            if(ModelShown(now.Model)) shown++;
        }
        int flying = 0, settling = 0, strands = 0;
        foreach(var p in shotPieces) { if(p.Stage == 1) flying++; else if(p.Stage is 2 or 3 or 4 or 5) settling++; }
        foreach(var s in cumStrands) if(s.On) strands++;
        Chat.Print($"[Slappy & Grabby] cum actors: {shown} shown ({ready} ready, {made} made - {kept} of them for what's kept). Pieces: {KeptCount} kept, {flying} flying, {settling} settling, {strands} strands.");
    }

    /// <summary>Their own leash object, if it's made and drawn - and there still: the game takes them too (a zone change), and that's only
    /// seen by the UI pass (UpdateLeashActors), after the props have been posed on it.</summary>
    private nint StandInOf(nint holder, nint leashed) {
        nint its;
        lock(leashActorsLock) its = leashActors.TryGetValue((holder, leashed), out var a) && a.Stage == 2 ? a.Address : 0;
        return ObjectAlive(its) ? its : 0;
    }

    /// <summary>A cum stand-in's model checked to be its own (one that took another's slot can come out with the other's
    /// files - blobs drawn as strands are long thin lines across the floor): only then is it shown.</summary>
    private bool StandInChecked(nint holder, nint leashed) {
        if(RpIsLoose(holder, leashed)) return true;          // (looked at as it came: LooseArrives)
        lock(leashActorsLock) {
            if(!leashActors.TryGetValue((holder, leashed), out var a) || a.Stage != 2) return false;
            // (a cum stand-in's model looked at again and again, not just once: one checked fine and then drawn again with
            // the other look's model - the strands' tubes on the blobs' bones - drew lines from the pieces to the folded
            // ones at your feet. Hidden while it's wrong; the file check below put back to fix it)
            if(!leashModAll && !config.LeashVanillaTest && CumType(TypePart(a.Skin))) {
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
                        if(a.ModelOk && LeashMaterialFile(a.Address) is { } material && WrongSkinMaterial(a.Skin, material)) { a.ModelOk = false; name = material; }
                        if(!a.ModelOk && a.FileChecked) { a.FileChecked = false; Log.Warning($"[leash] a cum stand-in is drawn with {name} now - hidden, its files given again"); }
                    }
                }
                if(!a.ModelOk) return false;
                if(!a.Dumped) { a.Dumped = true; DumpStandIn(a); }
            }
            // (a blob or strand stand-in drawn with the leash's 16-bone skeleton - its files mixed up with another's: its
            // pieces past the 16th would sit where the model was built, in a heap. Hidden till it has them all)
            if(!leashModAll && !config.LeashVanillaTest && (CumBigType(TypePart(a.Skin)) || RpBigType(TypePart(a.Skin)))) {
                unsafe {
                    var pose = MinionPose(a.Address, out _);
                    if(pose == null || LeashBoneN(pose, CumBones - 1) < 0) return false;
                }
            }
            if(a.FileChecked || leashModAll || config.LeashVanillaTest) return true;
            return a.FileTries == 0 && (DateTime.UtcNow - a.DrawnAt).TotalSeconds > 2.5;   // (couldn't be judged: shown after a while)
        }
    }

    /// <summary>A stand-in that's a prop of yours, not a leash on someone (the phone, the test toy, the drips): its "leashed" half
    /// a number of its own, not a character.</summary>
    internal static bool PropStandInSlot(nint leashed) => RpSlot(leashed) || leashed == PhoneSlot || leashed == StickSlot || RemoteToySlot(leashed) || ToyHandSlot(leashed) || leashed == DpsPropSlot || leashed == DripSlot || leashed == PullRopeSlot || leashed == SquirtSlot || leashed == MilkSlot || leashed == DroolSlot || OtherLiveSlot(leashed) || Array.IndexOf(CumShotSlots, leashed) >= 0 || Array.IndexOf(CumStrandSlots, leashed) >= 0 || KeptSlot(leashed);

    /// <summary>Every frame (UI): leashes made for those who need one, and taken away when they don't any more.</summary>
    private unsafe void UpdateLeashActors() {
        List<(nint Holder, nint Leashed)> wanted;
        Dictionary<(nint, nint), string> skins;
        lock(leashActorsLock) { skins = new(leashActorsWanted); wanted = leashActorsWanted.Keys.ToList(); leashActorsWanted.Clear(); }
        var now = DateTime.UtcNow;
        var territory = Client.TerritoryType;
        var com = ClientObjectManager.Instance();
        if(com == null) return;
        if(penumbraStarted) {
            penumbraStarted = false;
            looseAgain = true;                           // (the props' too: RpWeapon.cs)
            Log.Warning("[leash] Penumbra started again - every stand-in made again");
            RemoveAllLeashActors();
            LeashOwnFailed = false;
            leashSkinsFailed.Clear();
        }
        LeashModAllExpire();
        // (yours before anyone's: what room there is, for what you hold)
        if(SelfActor()?.Address is { } self) wanted.Sort((a, b) => (a.Holder == self ? 0 : 1).CompareTo(b.Holder == self ? 0 : 1));
        foreach(var key in wanted) {
            var skin = skins[key];
            var isPhone = PropStandInSlot(key.Leashed);
            if(isPhone && (LeashSkinFailed(skin) || leashModAll)) continue;   // (a phone's its own look, or none)
            if(LeashSkinFailed(skin)) skin = LeashSkinClassic;
            // (too many new looks from one holder: what they have stays as it is for now)
            if(!leashModAll && LooksLeft(key.Holder, skin) < 1) {
                if(leashActors.TryGetValue(key, out var kept)) kept.WantedAt = now;
                continue;
            }
            leashSkinWantedAt[skin] = now;
            // (its skin changed: a new one in the new skin - this one's taken away. One in the plain skin because the look
            // asked for couldn't be made stays: it used to be taken away and made again in the plain skin every frame - never
            // drawn, four lines in the log each time)
            if(leashActors.TryGetValue(key, out var have) && have.Skin != skin && have.Asked != skin && !leashModAll) { RemoveLeashActor(key, have); have = null; }
            // (...but its own look tried again every few seconds: room made since, it's made again in that one)
            if(have != null && have.Skin != skin && have.Asked == skin && !leashModAll && (now - have.AskedAgainAt).TotalSeconds > 5) {
                have.AskedAgainAt = now;
                if(PrepareLeashSkin(skin)) { RemoveLeashActor(key, have); have = null; }
            }
            if(have != null) { have.WantedAt = now; continue; }
            // (the same holder's leash that isn't wanted as it was any more - the carried one just clipped on, or one
            // unclipped back into the hands: the same object carries on, no new one to wait for)
            (nint, nint)? spare = null;
            foreach(var (other, a) in leashActors)
                if(other.Holder == key.Holder && !wanted.Contains(other) && a.Stage == 2 && (a.Skin == skin || a.Asked == skin)) { spare = other; break; }
            if(spare is { } from) {
                lock(leashActorsLock) { var a = leashActors[from]; leashActors.Remove(from); leashActors[key] = a; a.WantedAt = now; }
                continue;
            }
            if(!ObjectAlive(key.Holder) || BetweenAreas || LeashOwnFailed || !PrepareLeashFiles()) continue;
            var asked = skin;
            if(!leashModAll) TakeLook(key.Holder, skin);
            if(!leashModAll && !PrepareLeashSkin(skin)) { if(RpSlot(key.Leashed) && !LeashSkinFailed(skin)) RpNoRoom(key.Holder); if(isPhone) continue; skin = LeashSkinClassic; }
            MakeLeashActor(key, now, territory, skin, asked);
        }
        foreach(var (key, a) in leashActors.ToList()) {
            var holder = key.Holder;
            // (no longer needed: gone at once - it used to linger, lying stiff where it was left)
            var gone = (now - a.WantedAt).TotalSeconds > 0.3 || a.Territory != territory || !ObjectAlive(holder) ||
                (key.Leashed != 0 && !PropStandInSlot(key.Leashed) && !ObjectAlive(key.Leashed));
            // (the game's taken it - somebody else in its slot isn't it either)
            if(!ownCharacters.There(a.Index, a.Address)) { lock(leashActorsLock) leashActors.Remove(key); ownCharacters.Forget(a.Index, a.Address); continue; }
            if(gone) { RemoveLeashActor(key, a); continue; }
            var obj = (GameObjectStruct*)a.Address;
            // (nameless and not targetable: it showed the name of the NPC it was copied from - "GATE Keeper")
            Nameless(a.Address);
            if(a.Kind != ObjectKind.None) continue;   // (not itself yet: Penumbra goes by its kind)
            if(a.Stage == 0) {
                // the leash's own files, for this object only - then it's drawn
                if(!leashModAll && !config.LeashVanillaTest) {   // (the dev's crash test: left as the plain minion)
                    // (none given its files while another is still loading its own - see where it's drawn)
                    if((now - leashLastFirstDraw).TotalSeconds < 0.25) continue;
                    var collection = leashSkinCollections.TryGetValue(a.Skin, out var skinned) ? skinned : leashCollection;
                    var result = -1;   // (Penumbra not there: a try that failed, like any other)
                    try { result = PenumbraFunc<Guid, int, bool, int>("Penumbra.AssignTemporaryCollection.V5", collection, obj->ObjectIndex, true); } catch(Exception) { }
                    Log.Warning($"[leash] object {obj->ObjectIndex}: Penumbra collection assigned ({result})");
                    // (not taken: asked again the next frames - a stand-in only just made isn't always one Penumbra can
                    // place yet - and only after that every Leviathan gets the files, for a while)
                    if(result is not 0 && ++a.AssignTries < 3) continue;
                    if(result is not 0) LeashFilesForAll();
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
                if(!leashModAll && !config.LeashVanillaTest) {
                    var own = leashSkinCollections.TryGetValue(a.Skin, out var ownSkin) ? ownSkin : leashCollection;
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
            if(a.Stage == 2 && ((CharacterStruct*)a.Address)->ModelContainer.ModelCharaId != (int)LeashModelWanted) {
                obj->DisableDraw();
                if(++a.LookTries > 5) { Log.Warning("[leash] the leash object won't take the leash's model - taken away"); LeashOwnFailed = true; RemoveLeashActor(key, a); continue; }
                Log.Warning($"[leash] object {obj->ObjectIndex} came out with model {((CharacterStruct*)a.Address)->ModelContainer.ModelCharaId} - set again");
                a.Stage = 1;
                continue;
            }
            // drawn with the wrong one's model - a phone where a leash should be, or the other way round: the object took
            // the slot of one taken away just before, and was drawn with its files. Its own files given again, drawn again
            if(a.Stage == 2 && !a.FileChecked && !leashModAll && !config.LeashVanillaTest && (now - a.DrawnAt).TotalSeconds > 0.6 &&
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
                var wrongColour = material != null && WrongSkinMaterial(a.Skin, material);
                if(wrongColour && string.Equals(fileName, expected, StringComparison.OrdinalIgnoreCase)) { fileName = FileNameOf(material!); expected = $"skin_{SkinFileName(a.Skin)}_*.mtrl"; }
                if(!wrongColour && ((!strict && !ownFile) || string.Equals(fileName, expected, StringComparison.OrdinalIgnoreCase) ||
                   !fileName.StartsWith("m8146b0001", StringComparison.OrdinalIgnoreCase))) {
                    a.FileChecked = true;   // (right - or not one of ours to judge: left be)
                } else if((now - leashLastFirstDraw).TotalSeconds < 0.25) {
                    continue;   // (drawn again only once nothing else is loading - the same mix-up again, else)
                } else if(++a.FileTries <= 2) {
                    leashLastFirstDraw = now;
                    Log.Warning($"[leash] object {obj->ObjectIndex} drawn as {fileName}, should be {expected} - its files given again, drawn again");
                    var collection = leashSkinCollections.TryGetValue(a.Skin, out var skinned) ? skinned : leashCollection;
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
                leashFails = 0;
                if(!leashModAll) leashModAllTimes = 0;
            }
            // drawn, but not as the leash (Penumbra didn't give this one object the files): every Wind-Up Leviathan
            // gets them then, and it's drawn again; still not - the real minion with the mod instead
            if(a.Stage == 2 && !config.LeashVanillaTest && (now - a.DrawnAt).TotalSeconds > 2.5 && !HasLeashBones(a.Address)) {
                if(a.Retries == 0 && LeashFilesForAll()) {
                    a.Retries = 1;
                    a.DrawnAt = now;
                    try { Interface.GetIpcSubscriber<int, int, object>("Penumbra.RedrawObject.V5").InvokeAction(obj->ObjectIndex, 0); } catch(Exception) { }
                    Log.Warning($"[leash] object {obj->ObjectIndex} wasn't drawn as the leash - files for every Wind-Up Leviathan, drawn again");
                } else {
                    LeashOwnFailed = true;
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
        var com = ClientObjectManager.Instance();
        var index = MakeCharacter(com);
        if(index == 0xFFFFFFFF && RpSlot(key.Leashed)) { RpNoRoom(holder); return; }
        if(index == 0xFFFFFFFF) { Log.Warning("[leash] no free object slot for a leash"); return; }
        var made = com->GetObjectByIndex((ushort)index);
        if(made == null) return;
        ownCharacters.Made((ushort)index, (nint)made);
        // (set up from you - not an NPC nearby: a copy of an NPC kept being that NPC to the game - its chat bubbles
        // came up over the leash. Penumbra's link to you is undone below, and the leash's own files go on it)
        var source = (CharacterStruct*)you.Address;
        made->CharacterSetup.CopyFromCharacter(source, CharacterSetupContainer.CopyFlags.Position);
        // (your effects and statuses aren't the leash's: emptied, nothing of yours kept)
        ForgetCopiedEffects((CharacterStruct*)made);
        SetLeashLook((CharacterStruct*)made);
        var obj = (GameObjectStruct*)made;
        Nameless((nint)made);   // (straight away - not your name on it even for a frame: other plugins go by names)
        Unparent(obj->ObjectIndex);
        // (just above you - the leash itself is drawn by its bones, wherever this is)
        var at = ((GameObjectStruct*)holder)->Position;
        obj->SetPosition(at.X, at.Y + LeashActorLift, at.Z);
        lock(leashActorsLock)
            leashActors[key] = new LeashActor { Index = (ushort)index, Address = (nint)made, ObjectIndex = obj->ObjectIndex, Territory = territory, WantedAt = now, Skin = skin, Asked = asked, AskedAgainAt = now };
        Log.Warning($"[leash] leash object made (object {obj->ObjectIndex}, kind {obj->ObjectKind}/{obj->SubKind}, model {leashModelChara}) for {NameOf(holder)}");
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
    internal static unsafe void KeepOutOfBrio(LeashActor a) {
        var obj = (GameObjectStruct*)a.Address;
        a.Kind = obj->ObjectKind;
        obj->ObjectKind = ObjectKind.Ornament;
    }

    /// <summary>(Every tick - after Brio's look, before the game's own update) the ones just made: themselves again.</summary>
    private void StandInKindsBack() {
        lock(leashActorsLock) foreach(var a in leashActors.Values) KindBack(a);
    }

    internal static unsafe void KindBack(LeashActor a) {
        if(a.Kind == ObjectKind.None) return;
        if(CharacterIn(a.Index) == a.Address) ((GameObjectStruct*)a.Address)->ObjectKind = a.Kind;
        a.Kind = ObjectKind.None;
    }

    private unsafe void RemoveLeashActor((nint, nint) key, LeashActor a) {
        lock(leashActorsLock) leashActors.Remove(key);
        KindBack(a);   // (the game takes it away by its kind)
        DeleteCloneIndex(a.Index, a.Address);
        Log.Warning($"[leash] leash object {a.ObjectIndex} taken away");
    }

    private void RemoveAllLeashActors() {
        foreach(var (key, a) in leashActors.ToList()) RemoveLeashActor(key, a);
        try {
            if(leashCollection != Guid.Empty) PenumbraFunc<Guid, int>("Penumbra.DeleteTemporaryCollection.V5", leashCollection);
            foreach(var collection in leashSkinCollections.Values)   // (the classic skin's is leashCollection itself: gone already)
                if(collection != leashCollection) PenumbraFunc<Guid, int>("Penumbra.DeleteTemporaryCollection.V5", collection);
            if(leashModAll) PenumbraFunc<string, int, int>("Penumbra.RemoveTemporaryModAll.V5", LeashModTag, 99);
        } catch(Exception) { }
        leashModAll = false;
        leashCollection = Guid.Empty;
        leashSkinCollections.Clear();
        leashSkinWantedAt.Clear();
        leashFilesReady = false;
    }

    /// <summary>A skin's own Penumbra collection: the leash's files, with that skin's material - made once.</summary>
    private bool PrepareLeashSkin(string skin) {
        if(skin == LeashSkinClassic) { leashSkinCollections[skin] = leashCollection; return true; }
        // (made already: it stays - the limit is only for new ones. It used to come first: once more than 40 looks had been
        // made in a session - a busy place, many pairs' colours - not even one made before was taken any more, and no
        // cum, squirt or drip was drawn till the plugin was loaded again)
        if(leashSkinCollections.ContainsKey(skin)) return true;
        if(LeashSkinFailed(skin)) return false;
        // (a lot of colours made already: one nothing's drawn with now let go of to make room - none: the plain skin instead)
        if(leashSkinCollections.Count > LeashSkinsMost && !FreeUnusedLeashSkin()) {
            if((DateTime.UtcNow - leashSkinsFullSaidAt).TotalSeconds > 10) {
                leashSkinsFullSaidAt = DateTime.UtcNow;
                Log.Warning($"[leash] skin {skin}: {leashSkinCollections.Count} looks made, all in use - not made");
            }
            return false;
        }
        var collection = Guid.Empty;
        try {
            var paths = PathsFor(skin);   // (the material made by the plugin: LeashSkins.cs)
            (var made, collection) = PenumbraFunc<string, string, (int, Guid)>("Penumbra.CreateTemporaryCollection.V6", "GrabbySlappy", $"Slappy Leash ({skin})");
            if(made != 0 || collection == Guid.Empty) { Log.Warning($"[leash] skin {skin}: Penumbra made no collection ({made})"); LeashSkinFails(skin); return false; }
            var added = PenumbraFunc<string, Guid, Dictionary<string, string>, string, int, int>("Penumbra.AddTemporaryMod.V5", LeashModTag, collection, paths, string.Empty, 99);
            if(added != 0) { Log.Warning($"[leash] skin {skin}: Penumbra didn't take its files ({added})"); LeashSkinFails(skin); DropLeashCollection(collection); return false; }
            leashSkinCollections[skin] = collection;
            Log.Warning($"[leash] skin {skin}: Penumbra collection {collection}");
            return true;
        } catch(Exception ex) {
            Log.Warning($"[leash] skin {skin} couldn't be made ({ex.Message})");
            LeashSkinFails(skin);
            DropLeashCollection(collection);
            return false;
        }
    }

    /// <summary>A collection made for nothing (its files didn't go on): taken away again, not left in Penumbra.</summary>
    private void DropLeashCollection(Guid collection) {
        if(collection == Guid.Empty) return;
        try { PenumbraFunc<Guid, int>("Penumbra.DeleteTemporaryCollection.V5", collection); } catch(Exception) { }
    }

    /// <summary>The look nothing's drawn with now and wanted longest ago: its collection let go of, to make room for a new
    /// one (false: every one's in use). Wanted again later, it's made again.</summary>
    private bool FreeUnusedLeashSkin() {
        var now = DateTime.UtcNow;
        string? oldest = null;
        var oldestAt = DateTime.MaxValue;
        lock(leashActorsLock)
            foreach(var (key, collection) in leashSkinCollections) {
                if(key == LeashSkinClassic || collection == leashCollection) continue;
                var at = leashSkinWantedAt.TryGetValue(key, out var wanted) ? wanted : DateTime.MinValue;
                if((now - at).TotalSeconds < 2 || at >= oldestAt) continue;   // (just asked for: about to be made)
                var inUse = false;
                foreach(var a in leashActors.Values) if(a.Skin == key) { inUse = true; break; }
                if(inUse) continue;
                oldest = key;
                oldestAt = at;
            }
        if(oldest == null) return false;
        DropLeashCollection(leashSkinCollections[oldest]);
        DeleteSkinMaterials(oldest);
        leashSkinCollections.Remove(oldest);
        leashSkinWantedAt.Remove(oldest);
        Log.Warning($"[leash] skin {oldest}: not in use - let go of, to make room");
        return true;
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
        c->ModelContainer.ModelCharaId = (int)LeashModelWanted;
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
    internal static unsafe void DumpStandIn(LeashActor a) {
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
            Log.Warning($"[leash] cum stand-in {a.Index}: skeleton {skFile} ({poseBones} bones in its pose, {(sk != null ? sk->PartialSkeletonCount : 0)} partials); model bones {(model != null ? model->BoneCount : -1)}: {list}");
        } catch(Exception e) { Log.Warning($"[leash] dump failed: {e.Message}"); }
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

    internal static string FileNameOf(string path) {
        var name = path.Replace('/', '\\');
        var slash = name.LastIndexOf('\\');
        return slash >= 0 ? name[(slash + 1)..] : name;
    }

    /// <summary>Drawn with a material the plugin made ("skin_(look)_(n).mtrl") - but another look's, not this one's (any
    /// writing of its own is its own; one that isn't the plugin's isn't judged).</summary>
    internal static bool WrongSkinMaterial(string skin, string file) {
        var name = FileNameOf(file);
        if(!name.StartsWith("skin_", StringComparison.OrdinalIgnoreCase)) return false;
        return !string.Equals(name[..name.LastIndexOf('_')], "skin_" + SkinFileName(skin), StringComparison.OrdinalIgnoreCase);
    }

    internal static unsafe bool HasLeashBones(nint actor) {
        var pose = MinionPose(actor, out _);
        return pose != null && LeashBone(pose, "j_leash_00") >= 0;
    }

    private readonly FilesAhead filesAhead = new();
    private AskedAhead<LeashFiles>? leashAsked;
    /// <summary>The model a leash is drawn with, its files - or why there's none. Ms: how long that took.</summary>
    internal sealed record LeashFiles(uint Model, Dictionary<string, string> Paths, string? Problem, double Ms);

    /// <summary>(Off the game's thread) the leash's files written out, from the dll.</summary>
    internal static LeashFiles WriteLeashFiles(uint model, string folder, HashSet<string> ours) {
        var from = System.Diagnostics.Stopwatch.GetTimestamp();
        var paths = new Dictionary<string, string>();
        // the model it's drawn with: the Wind-Up Leviathan's (monster 8146, body 1)
        if(model == 0) {
            foreach(var row in Data.GetExcelSheet<Lumina.Excel.Sheets.ModelChara>())
                if(row.Type == 3 && row.Model == 8146 && row.Base == 1) { model = row.RowId; if(row.Variant == 1) break; }
            if(model == 0) return new(0, paths, "the Wind-Up Leviathan's model wasn't found", 0);
        }
        Directory.CreateDirectory(folder);
        // (materials of looks from days before: nothing uses them - a day old, as another game running may have made one)
        foreach(var old in Directory.GetFiles(folder, "skin_*.mtrl"))
            try { if(File.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddDays(-1) && !ours.Contains(old)) File.Delete(old); } catch(Exception) { }
        foreach(var (resource, gamePath) in LeashFileList) {
            using var stream = typeof(Plugin).Assembly.GetManifestResourceStream($"GrabbySlappy.Leash.{resource}");
            if(stream == null) return new(model, paths, $"{resource} missing from the plugin", 0);
            var file = Path.Combine(folder, resource);
            using(var output = File.Create(file)) stream.CopyTo(output);
            paths[gamePath] = file;
        }
        return new(model, paths, null, System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalMilliseconds);
    }

    /// <summary>The leash's files written out and given to Penumbra - once. False: not yet, or it can't be (LeashOwnFailed).</summary>
    private bool PrepareLeashFiles() {
        if(leashFilesReady) return true;
        if(LeashOwnFailed) return false;                         // (tried again in a while, not every frame)
        try {
            var written = (leashAsked ??= new(filesAhead)).Take(string.Empty, 0, () => {
                var (model, folder, ours) = (leashModelChara, Path.Combine(Interface.GetPluginConfigDirectory(), "leash"), new HashSet<string>(leashSkinFiles));
                return () => WriteLeashFiles(model, folder, ours);
            });
            if(written == null) return false;                    // (being written)
            if(written.Model != 0) leashModelChara = written.Model;
            if(written.Problem != null) { Log.Error($"[leash] {written.Problem}"); LeashOwnFailed = true; return false; }
            var paths = leashPaths = written.Paths;
            var from = System.Diagnostics.Stopwatch.GetTimestamp();
            var (made, collection) = PenumbraFunc<string, string, (int, Guid)>("Penumbra.CreateTemporaryCollection.V6", "GrabbySlappy", "Slappy Leash");
            if(made != 0 || collection == Guid.Empty) {
                Log.Warning($"[leash] Penumbra didn't make a collection ({made}) - the leash goes on every Wind-Up Leviathan instead");
                return leashFilesReady = LeashFilesForAll();
            }
            leashCollection = collection;
            var added = PenumbraFunc<string, Guid, Dictionary<string, string>, string, int, int>("Penumbra.AddTemporaryMod.V5", LeashModTag, collection, paths, string.Empty, 99);
            Log.Warning(FormattableString.Invariant($"[leash] files ready, Penumbra collection {collection} ({added}): written in {written.Ms:0.0} ms off the game's thread, Penumbra's part {System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalMilliseconds:0.0} ms on it"));
            leashFilesReady = added == 0;
            if(!leashFilesReady) LeashOwnFailed = true;
            return leashFilesReady;
        } catch(Exception ex) {
            Log.Warning($"[leash] Penumbra isn't there to give the leash its files ({ex.Message}) - a Wind-Up Leviathan with the mod is used instead");
            LeashOwnFailed = true;
            return false;
        }
    }

    private Dictionary<string, string> leashPaths = new();

    /// <summary>(Every frame, before the stand-ins) the files on every Wind-Up Leviathan taken off again once their time's
    /// up: the stand-ins made again, each with its own files.</summary>
    private void LeashModAllExpire() {
        if(!leashModAll || DateTime.UtcNow < leashModAllUntil) return;
        try { PenumbraFunc<string, int, int>("Penumbra.RemoveTemporaryModAll.V5", LeashModTag, 99); } catch(Exception) { }
        leashModAll = false;
        if(leashCollection == Guid.Empty) leashFilesReady = false;   // (no collection of its own was made then: tried again)
        foreach(var (key, a) in leashActors.ToList()) RemoveLeashActor(key, a);
        Log.Warning("[leash] files off every Wind-Up Leviathan again - each stand-in its own");
    }

    /// <summary>(The per-object collection refused:) the files for every Wind-Up Leviathan on your screen.</summary>
    private bool LeashFilesForAll() {
        if(leashModAll) return true;
        try {
            var result = PenumbraFunc<string, Dictionary<string, string>, string, int, int>("Penumbra.AddTemporaryModAll.V5", LeashModTag, leashPaths, string.Empty, 99);
            leashModAll = result == 0;
            var wait = Math.Min(30 << Math.Min(leashModAllTimes, 3), 240);
            if(leashModAll) { leashModAllTimes++; leashModAllUntil = DateTime.UtcNow.AddSeconds(wait); }
            Log.Warning($"[leash] files for every Wind-Up Leviathan ({result}) - for {wait}s");
            return leashModAll;
        } catch(Exception) { LeashOwnFailed = true; return false; }
    }

    internal static TRet PenumbraFunc<T1, T2, TRet>(string label, T1 a, T2 b) => Interface.GetIpcSubscriber<T1, T2, TRet>(label).InvokeFunc(a, b);
    internal static TRet PenumbraFunc<T1, T2, T3, TRet>(string label, T1 a, T2 b, T3 c) => Interface.GetIpcSubscriber<T1, T2, T3, TRet>(label).InvokeFunc(a, b, c);
    internal static TRet PenumbraFunc<T1, T2, T3, T4, TRet>(string label, T1 a, T2 b, T3 c, T4 d) => Interface.GetIpcSubscriber<T1, T2, T3, T4, TRet>(label).InvokeFunc(a, b, c, d);
    internal static TRet PenumbraFunc<T1, T2, T3, T4, T5, TRet>(string label, T1 a, T2 b, T3 c, T4 d, T5 e) => Interface.GetIpcSubscriber<T1, T2, T3, T4, T5, TRet>(label).InvokeFunc(a, b, c, d, e);
    internal static TRet PenumbraFunc<T1, TRet>(string label, T1 a) => Interface.GetIpcSubscriber<T1, TRet>(label).InvokeFunc(a);
}
