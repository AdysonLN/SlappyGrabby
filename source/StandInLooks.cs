using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

namespace GrabbySlappy;

// The leash without a minion: the plugin carries the leash's files (LeashFiles/, in the dll) and has Penumbra load them
// for one object only (StandIns.cs). Each look has a Penumbra collection of its own: the leash's files, with its type's model and its skin's material.
// Penumbra missing (or saying no): a real Wind-Up Leviathan with the Slappy Leash mod is still used.
/// <summary>The looks stand-ins are drawn with - a leash's, a phone's, a toy's, a liquid's: their files, written off the game's thread, and what of them Penumbra has.</summary>
/// <param name="propPack">The props' looks: theirs come from there.</param>
/// <param name="seconds">The plugin's own clock.</param>
internal sealed class StandInLooks(WhoseSettings whose, FilesAhead filesAhead, PropPack propPack, Func<double> seconds) {
    private Settings config => whose.Yours();

    // ---- each look's collection
    private readonly Dictionary<string, Guid> leashSkinCollections = new();
    // (a look whose collection couldn't be made: when - tried again a minute on. It was for the whole session: one failure
    // at login, Penumbra not up yet, and that look's liquid never showed again until a reload)
    private readonly Dictionary<string, DateTime> leashSkinsFailed = new();
    private const double LeashSkinRetrySeconds = 60;

    internal bool LeashSkinFailed(string skin) {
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
    internal float LooksLeft(nint holder, string skin) {
        if(skin == LeashSkinClassic || leashSkinCollections.ContainsKey(skin) || !looksLeft.TryGetValue(holder, out var l)) return LooksAtOnce;
        return MathF.Min(l.Left + (float)(DateTime.UtcNow - l.At).TotalSeconds, LooksAtOnce);
    }

    internal void TakeLook(nint holder, string skin) {
        if(skin != LeashSkinClassic && !leashSkinCollections.ContainsKey(skin)) looksLeft[holder] = (LooksLeft(holder, skin) - 1, DateTime.UtcNow);
    }

    /// <summary>A skin's look now: as tuned (the settings), or as it comes.</summary>
    internal LeashSkinLook SkinLook(string id) =>
        config.LeashSkinLooks != null && config.LeashSkinLooks.TryGetValue(id, out var tuned) && tuned != null ? tuned : DefaultSkinLook(id);

    private AskedAhead<Dictionary<string, string>>? standInFiles;

    /// <summary>A look's files for its Penumbra collection, written off the game's thread. Null: not yet.</summary>
    /// <param name="pays">Who has one new look less for it, 0: nobody.</param>
    private Dictionary<string, string>? StandInFilesOf(string look, nint pays = 0) => (standInFiles ??= new(filesAhead)).Take(look, seconds(), () => {
        if(pays != 0) TakeLook(pays, look);
        // (its colours by the settings, as they are now: made here)
        var bytes = propPack.Has(TypePart(look)) || SkinPart(look) == LeashSkinClassic ? null : SkinMaterialBytes(look);
        var folder = Path.Combine(Interface.GetPluginConfigDirectory(), "leash");
        return () => PathsFor(look, bytes == null ? null : leashWritten.NextMaterial(folder, SkinFileName(look), bytes));
    });

    /// <summary>(Every frame, before the stand-ins) looks tuned since: put on again once they're written.</summary>
    /// <param name="redraw">What's drawn with a look drawn again.</param>
    internal void RefreshLooks(Action<string> redraw) {
        if(standInFiles is not { Count: > 0 } asked) return;
        foreach(var look in asked.Names()) if(leashSkinCollections.ContainsKey(look)) RefreshLook(look, redraw);
        asked.Tidy(seconds(), 2);           // (what nobody's asked for since)
    }

    /// <summary>A look's material, made by the settings.</summary>
    internal byte[] SkinMaterialBytes(string id) {
        if(TypePart(id) == DroolType) return BuildSkinMaterial(new LeashSkinLook(), seeThrough: true, drool: true);
        // (the handle a colour of its own: the leather that colour - picked as you see it, the table's is linear)
        var look = SkinLook(SkinPart(id)).Copy();
        if(HandlePart(id) is { } handle) look.Leather = new Vector3(MathF.Pow(handle.X, 2.2f), MathF.Pow(handle.Y, 2.2f), MathF.Pow(handle.Z, 2.2f));
        string? toyClear = null;
        var silicone = Array.IndexOf(ToyTypes, TypePart(id)) >= 0 || Array.IndexOf(RemoteModelTypes, TypePart(id)) >= 0;
        var phone = TypePart(id) == PhoneType || TypePart(id) == TestToy.Type || silicone;
        if(phone) look.LeatherRough = 0.38f;   // (a phone case: a little shiny)
        // (a Toybox toy: its colour on the leather's rows, its second colour on the metal's - both plain, a little glossy silicone)
        if(silicone) {
            static Vector3 Linear(Vector3 c) => new(MathF.Pow(c.X, 2.2f), MathF.Pow(c.Y, 2.2f), MathF.Pow(c.Z, 2.2f));
            var main = Linear(HandlePart(id) ?? new Vector3(1f, 0.3f, 0.6f));
            var second = Linear(ToyAccentOf(SkinPart(id)) ?? HandlePart(id) ?? new Vector3(1f, 0.3f, 0.6f));
            look = new LeashSkinLook { Leather = main, LeatherRough = 0.34f, Metal = second, MetalRough = 0.34f, Metalness = 0f, Shine = 1f, Glow = 0f };
            if(ToySolidOf(SkinPart(id)) is { } solid) toyClear = ToyNormalPath(solid);   // (see-through: as the cum is, this solid)
            if(TypePart(id) == "toy6") {
                // (the wand: a satin metal handle, a soft matte head, polished trim in the handle's colour, white neck and buttons)
                look.LeatherRow = SkinRow(main, 0.30f, 0.85f, 1.3f, Vector3.Zero);
                look.MetalRow = SkinRow(second, 0.55f, 0f, 0.7f, Vector3.Zero);
                look.PlasticRow = SkinRow(Vector3.Lerp(main, Vector3.One, 0.25f), 0.10f, 1f, 1.8f, Vector3.Zero);
                look.LiningRow = SkinRow(new Vector3(0.80f, 0.80f, 0.80f), 0.32f, 0f, 1.1f, Vector3.Zero);
            }
            if(Array.IndexOf(RemoteModelTypes, TypePart(id)) >= 0) {
                // (the toy remote's toys: polished metal trim - the clamps' arms, rings - and white buttons)
                look.PlasticRow = SkinRow(new Vector3(0.75f, 0.75f, 0.78f), 0.14f, 1f, 1.6f, Vector3.Zero);
                look.LiningRow = SkinRow(new Vector3(0.80f, 0.80f, 0.80f), 0.32f, 0f, 1.1f, Vector3.Zero);
            }
        }
        if(TypePart(id) == StickType) {
            // (the selfie stick: brushed metal, not a mirror - polished, the rod was all stretched streaks; a matt grip)
            look.MetalRough = MathF.Max(look.MetalRough, 0.45f);
            look.Shine = MathF.Min(look.Shine, 0.7f);
            look.LeatherRough = 0.6f;
        }
        if(CumType(TypePart(id))) {
            look.LeatherRough = 0.08f;   // (the drips: wet - very shiny - and glowing in their colour as set)
            look.LeatherGlow = look.Leather * CumGlow * 2f;
        }
        return BuildSkinMaterial(look, phone, CumType(TypePart(id)), clearNormal: toyClear);
    }

    /// <summary>The cum's colour map: all of it the first pair of the colour table, cloudy between its two rows - the cum's
    /// colour and a darker, thinner one (which the fade shows more through) - in soft blotches that tile.</summary>
    private string WriteCumId() => leashWritten.Ready(Path.Combine(Interface.GetPluginConfigDirectory(), "leash", "cum_id_2.tex"), CumIdBytes);

    /// <summary>The drips' normal map: flat, its alpha how see-through they are - a small uncompressed texture, written out.</summary>
    private string WriteDripNormal(byte alpha = DripAlpha) => leashWritten.Ready(Path.Combine(Interface.GetPluginConfigDirectory(), "leash", $"drip_n_{alpha}.tex"), () => DripNormalBytes(alpha));

    /// <summary>A skin tuned: its material made again and given to its Penumbra collection, its leashes drawn again.</summary>
    internal void RefreshSkin(string skin, Action<string> redraw) {
        standInFiles?.Drop(look => SkinPart(look) == skin);      // (being written as it was: again)
        // (every look with this skin - each handle colour of it)
        foreach(var key in new List<string>(leashSkinCollections.Keys)) if(SkinPart(key) == skin) RefreshLook(key, redraw);
    }

    private void RefreshLook(string id, Action<string> redraw) {
        if(!leashSkinCollections.TryGetValue(id, out var collection) || SkinPart(id) == LeashSkinClassic) return;
        try {
            if(StandInFilesOf(id) is not { } paths) return;      // (being written: RefreshLooks)
            PenumbraFunc<string, Guid, int, int>("Penumbra.RemoveTemporaryMod.V5", LeashModTag, collection, 99);
            PenumbraFunc<string, Guid, Dictionary<string, string>, string, int, int>("Penumbra.AddTemporaryMod.V5", LeashModTag, collection, paths, string.Empty, 99);
            redraw(id);
        } catch(Exception ex) { Log.Warning($"[leash] skin {id} couldn't be put on again ({ex})"); }
    }

    // ---- a look's files

    /// <summary>(Off the game's thread, one after another: FilesAhead) the files a look's collection gets: the leash's, with its type's model and its
    /// skin's material - null: the leash's own.</summary>
    internal Dictionary<string, string> PathsFor(string key, string? material) {
        if(propPack.Paths(key) is { } props) return props;   // (an RP prop: PropPack.cs)
        var paths = new Dictionary<string, string>(leashPaths);
        if(material != null) paths[LeashMaterialPath] = material;
        var type = TypePart(key);
        if(type != LeashTypeChain) {
            var resource = $"m8146b0001_{type}.mdl";
            var file = LeashResource(resource);
            // (a see-through toy: the model's vertex colours' alpha is how solid it's drawn, as the cum's - a copy with it set)
            if(Array.IndexOf(ToyTypes, type) >= 0 && ToySolidOf(SkinPart(key)) is { } toySolid) file = ToyModelSolid(file, type, toySolid);
            paths[LeashModelPath] = file;
            if(type == DroolType) {
                foreach(var map in DroolMaps) paths[DroolTexturePath + map] = LeashResource(map);
            } else if(CumType(type)) { paths[DripNormalPath] = WriteDripNormal(); paths[CumIdPath] = WriteCumId(); }
            else if(Array.IndexOf(ToyTypes, type) >= 0 && ToySolidOf(SkinPart(key)) is { } solid) paths[ToyNormalPath(solid)] = WriteDripNormal(solid);   // (a see-through toy)
            // (the cum model - blobs and strands in one: on the cum skeleton, the leash's own with many more bones,
            // j_leash_00..247; only its look's collection gets it, the leash keeps its 16)
            if(CumBigType(type)) paths[LeashSkeletonPath] = LeashResource(CumSkeleton);
        }
        return paths;
    }

    private readonly WrittenFiles leashWritten = new();

    /// <summary>One of the leash's files in the dll, written out - where it is.</summary>
    internal string LeashResource(string name) => leashWritten.Ready(Path.Combine(Interface.GetPluginConfigDirectory(), "leash", name), () => ResourceBytes(name) ?? throw new FileNotFoundException($"{name} missing from the plugin"));

    private static byte[]? ResourceBytes(string name) {
        using var stream = typeof(StandInLooks).Assembly.GetManifestResourceStream($"GrabbySlappy.Leash.{name}");
        if(stream == null) return null;
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    /// <summary>A toy's model with every vertex's colour alpha set (the toys' models: ToyModels/build_toys.py's layout - the
    /// vertex count at 648, the second stream after the first, 28 bytes each, its colour at 16..19).</summary>
    private string ToyModelSolid(string from, string type, byte solid) => leashWritten.Ready(Path.Combine(Path.GetDirectoryName(from)!, $"m8146b0001_{type}_a{solid:x2}.mdl"), () => {
        var bytes = File.ReadAllBytes(from);
        const int VertexAt = 1456;
        int count = BitConverter.ToUInt16(bytes, 648), second = VertexAt + 28 * count;
        if(second + 28 * count <= bytes.Length) for(var j = 0; j < count; j++) bytes[second + 28 * j + 19] = solid;
        return bytes;
    });

    // ---- the leash's own files, and one collection for them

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
    internal bool LeashOwnFailed {
        get => DateTime.UtcNow < leashFailedUntil;
        set {
            if(!value) { leashFailedUntil = default; leashFails = 0; return; }
            var wait = Math.Min(15 << Math.Min(leashFails, 3), 120);
            leashFails++;
            leashFailedUntil = DateTime.UtcNow.AddSeconds(wait);
            Log.Warning($"[leash] the plugin's own leash is tried again in {wait}s");
        }
    }

    /// <summary>The files are on every Wind-Up Leviathan now: none has its own.</summary>
    internal bool ForAll => leashModAll;

    private uint leashModelChara;
    private uint crashTestModelChara;

    /// <summary>The model a leash's stand-in gets: the Wind-Up Leviathan's - or, for the dev's crash test, some other
    /// minion's (nothing of the leash anywhere near it).</summary>
    internal uint LeashModelWanted {
        get {
            if(!config.LeashVanillaTest) return leashModelChara;
            if(crashTestModelChara == 0)
                foreach(var row in Data.GetExcelSheet<Lumina.Excel.Sheets.Companion>())
                    if(row.Model.RowId != 0 && row.Model.RowId != leashModelChara && row.RowId > 1) { crashTestModelChara = row.Model.RowId; break; }
            return crashTestModelChara != 0 ? crashTestModelChara : leashModelChara;
        }
    }
    internal uint LeashModel => leashModelChara;
    /// <summary>(Dev) a crash test: left as the plain minion.</summary>
    internal bool Vanilla => config.LeashVanillaTest;
    private const string LeashModTag = "SlappyLeash";

    private static readonly (string Resource, string GamePath)[] LeashFileList = {
        ("m8146b0001.mdl", "chara/monster/m8146/obj/body/b0001/model/m8146b0001.mdl"),
        ("skl_m8146b0001.sklb", "chara/monster/m8146/skeleton/base/b0001/skl_m8146b0001.sklb"),
        ("mt_m8146b0001_a.mtrl", "chara/monster/m8146/obj/body/b0001/material/v0001/mt_m8146b0001_a.mtrl"),
        ("v01_m8146b0001_n.tex", "chara/monster/m8146/obj/body/b0001/texture/v01_m8146b0001_n.tex"),
        ("v01_m8146b0001_m.tex", "chara/monster/m8146/obj/body/b0001/texture/v01_m8146b0001_m.tex"),
        ("v01_m8146b0001_id.tex", "chara/monster/m8146/obj/body/b0001/texture/v01_m8146b0001_id.tex"),
    };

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
        WrittenFiles.OldGone(folder, "skin_*.mtrl", ours);   // (materials of looks from days before)
        foreach(var (resource, gamePath) in LeashFileList) {
            if(ResourceBytes(resource) is not { } bytes) return new(model, paths, $"{resource} missing from the plugin", 0);
            WrittenFiles.Put(paths[gamePath] = Path.Combine(folder, resource), bytes);
        }
        return new(model, paths, null, System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalMilliseconds);
    }

    /// <summary>The leash's files written out and given to Penumbra - once. False: not yet, or it can't be (LeashOwnFailed).</summary>
    internal bool PrepareLeashFiles() {
        if(leashFilesReady) return true;
        if(LeashOwnFailed) return false;                         // (tried again in a while, not every frame)
        try {
            var written = (leashAsked ??= new(filesAhead)).Take(string.Empty, 0, () => {
                var (model, folder, ours) = (leashModelChara, Path.Combine(Interface.GetPluginConfigDirectory(), "leash"), leashWritten.Materials());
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
            Log.Information($"[leash] files ready, Penumbra collection {collection} ({added}): written in {written.Ms:0.0} ms off the game's thread, Penumbra's part {System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalMilliseconds:0.0} ms on it");
            leashFilesReady = added == 0;
            if(!leashFilesReady) LeashOwnFailed = true;
            return leashFilesReady;
        } catch(Exception ex) {
            Log.Warning($"[leash] Penumbra isn't there to give the leash its files ({ex}) - a Wind-Up Leviathan with the mod is used instead");
            LeashOwnFailed = true;
            return false;
        }
    }

    private Dictionary<string, string> leashPaths = new();
    /// <summary>The leash's own files, by the game's paths: what a look has none of is from there.</summary>
    internal Dictionary<string, string> BasePaths => leashPaths;

    /// <summary>(Every frame, before the stand-ins) the files on every Wind-Up Leviathan taken off again once their time's
    /// up: the stand-ins made again, each with its own files.</summary>
    /// <returns>True: just now.</returns>
    internal bool LeashModAllExpire() {
        if(!leashModAll || DateTime.UtcNow < leashModAllUntil) return false;
        try { PenumbraFunc<string, int, int>("Penumbra.RemoveTemporaryModAll.V5", LeashModTag, 99); } catch(Exception) { }
        leashModAll = false;
        if(leashCollection == Guid.Empty) leashFilesReady = false;   // (no collection of its own was made then: tried again)
        return true;
    }

    /// <summary>(The per-object collection refused:) the files for every Wind-Up Leviathan on your screen.</summary>
    internal bool LeashFilesForAll() {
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

    /// <summary>A skin's own Penumbra collection: the leash's files, with that skin's material - made once. Null: its files are being written, ask again.</summary>
    /// <param name="pays">Who has one new look less for it, 0: nobody.</param>
    /// <param name="drawn">Whether something's drawn with a look now: that one keeps its collection.</param>
    internal bool? PrepareLeashSkin(string skin, Func<string, bool> drawn, nint pays = 0) {
        if(skin == LeashSkinClassic) { leashSkinCollections[skin] = leashCollection; return true; }
        // (made already: it stays - the limit is only for new ones. It used to come first: once more than 40 looks had been
        // made in a session - a busy place, many pairs' colours - not even one made before was taken any more, and no
        // cum, squirt or drip was drawn till the plugin was loaded again)
        if(leashSkinCollections.ContainsKey(skin)) return true;
        if(LeashSkinFailed(skin)) return false;
        // (a lot of colours made already: one nothing's drawn with now let go of to make room - none: the plain skin instead)
        if(leashSkinCollections.Count > LeashSkinsMost && !FreeUnusedLeashSkin(drawn)) {
            if((DateTime.UtcNow - leashSkinsFullSaidAt).TotalSeconds > 10) {
                leashSkinsFullSaidAt = DateTime.UtcNow;
                Log.Warning($"[leash] skin {skin}: {leashSkinCollections.Count} looks made, all in use - not made");
            }
            return false;
        }
        var collection = Guid.Empty;
        try {
            if(StandInFilesOf(skin, pays) is not { } paths) return null;   // (the material made by the plugin: LeashSkins.cs)
            (var made, collection) = PenumbraFunc<string, string, (int, Guid)>("Penumbra.CreateTemporaryCollection.V6", "GrabbySlappy", $"Slappy Leash ({skin})");
            if(made != 0 || collection == Guid.Empty) { Log.Warning($"[leash] skin {skin}: Penumbra made no collection ({made})"); LeashSkinFails(skin); return false; }
            var added = PenumbraFunc<string, Guid, Dictionary<string, string>, string, int, int>("Penumbra.AddTemporaryMod.V5", LeashModTag, collection, paths, string.Empty, 99);
            if(added != 0) { Log.Warning($"[leash] skin {skin}: Penumbra didn't take its files ({added})"); LeashSkinFails(skin); DropLeashCollection(collection); return false; }
            leashSkinCollections[skin] = collection;
            Log.Information($"[leash] skin {skin}: Penumbra collection {collection}");
            return true;
        } catch(Exception ex) {
            Log.Warning($"[leash] skin {skin} couldn't be made ({ex})");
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
    private bool FreeUnusedLeashSkin(Func<string, bool> drawn) {
        var now = DateTime.UtcNow;
        string? oldest = null;
        var oldestAt = DateTime.MaxValue;
        foreach(var (key, collection) in leashSkinCollections) {
            if(key == LeashSkinClassic || collection == leashCollection) continue;
            var at = leashSkinWantedAt.TryGetValue(key, out var wanted) ? wanted : DateTime.MinValue;
            if((now - at).TotalSeconds < 2 || at >= oldestAt) continue;   // (just asked for: about to be made)
            if(drawn(key)) continue;
            oldest = key;
            oldestAt = at;
        }
        if(oldest == null) return false;
        DropLeashCollection(leashSkinCollections[oldest]);
        var folder = Path.Combine(Interface.GetPluginConfigDirectory(), "leash");
        filesAhead.Later(() => { leashWritten.NoMaterials(folder, SkinFileName(oldest)); return true; });
        leashSkinCollections.Remove(oldest);
        leashSkinWantedAt.Remove(oldest);
        Log.Information($"[leash] skin {oldest}: not in use - let go of, to make room");
        return true;
    }

    /// <summary>Drawn with a material the plugin made ("skin_(look)_(n).mtrl") - but another look's, not this one's (any
    /// writing of its own is its own; one that isn't the plugin's isn't judged).</summary>
    internal static bool WrongSkinMaterial(string skin, string file) {
        var name = FileNameOf(file);
        if(!name.StartsWith("skin_", StringComparison.OrdinalIgnoreCase)) return false;
        return !string.Equals(name[..name.LastIndexOf('_')], "skin_" + SkinFileName(skin), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>What's drawn with a look is given these.</summary>
    internal Guid CollectionOf(string skin) => leashSkinCollections.TryGetValue(skin, out var skinned) ? skinned : leashCollection;

    /// <summary>It's wanted now: not the one to make room.</summary>
    internal void WantedNow(string skin) => leashSkinWantedAt[skin] = DateTime.UtcNow;

    /// <summary>Its files are being written.</summary>
    internal bool Coming(string skin) => standInFiles?.Has(skin) == true;

    /// <summary>On the fluids' skeleton, the leash's with many more bones.</summary>
    internal bool Big(string type) => CumBigType(type) || propPack.Big(type);

    /// <summary>One drawn as the leash it should be: a later failure waits the least.</summary>
    internal void Worked() {
        leashFails = 0;
        if(!leashModAll) leashModAllTimes = 0;
    }

    /// <summary>All of it taken out of Penumbra again.</summary>
    /// <param name="onceGone">Does it once everybody drawn with them is gone.</param>
    internal void Over(Action<Action> onceGone) {
        var collections = leashSkinCollections.Values.Append(leashCollection).Distinct().ToArray();   // (the classic skin's is leashCollection itself)
        onceGone(() => { foreach(var collection in collections) DropLeashCollection(collection); });
        try { if(leashModAll) PenumbraFunc<string, int, int>("Penumbra.RemoveTemporaryModAll.V5", LeashModTag, 99); } catch(Exception) { }
        leashModAll = false;
        leashCollection = Guid.Empty;
        leashSkinCollections.Clear();
        leashSkinWantedAt.Clear();
        leashFilesReady = false;
    }

    /// <summary>Penumbra's started again: what failed before is tried at once.</summary>
    internal void PenumbraStarted() {
        LeashOwnFailed = false;
        leashSkinsFailed.Clear();
    }
}
