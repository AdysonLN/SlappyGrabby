using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;

namespace GrabbySlappy;

// The leash skins' material, made by the plugin itself (not shipped as a file): the Dawntrail character shader, as the
// gold rings in [Hanzo] Rings and Nails - the metal's shine is the colour table's metalness (real reflections). Each
// skin's colours / roughness / shine can be tuned in the dev window, and the material is made again and put on at once.
public sealed partial class Plugin {
    /// <summary>One skin's look: the metal (colour, roughness, how metal, how bright its shine, a little glow), the leather.</summary>
    public sealed class LeashSkinLook {
        public Vector3 Metal;
        public float MetalRough, Metalness = 1, Shine = 1, Glow;
        public Vector3 Leather;
        public float LeatherRough = 0.65f;
        public Vector3 LeatherGlow;
        // (a Toybox toy's own colour-table rows, in place of the skin's - never saved)
        [Newtonsoft.Json.JsonIgnore, System.Text.Json.Serialization.JsonIgnore] public float[]? LeatherRow, MetalRow, PlasticRow, LiningRow;

        public LeashSkinLook Copy() => (LeashSkinLook)MemberwiseClone();
    }

    /// <summary>A skin's look now: as tuned (the settings), or as it comes.</summary>
    internal LeashSkinLook SkinLook(string id) =>
        config.LeashSkinLooks != null && config.LeashSkinLooks.TryGetValue(id, out var tuned) && tuned != null ? tuned : DefaultSkinLook(id);

    private AskedAhead<Dictionary<string, string>>? standInFiles;

    /// <summary>A look's files for its Penumbra collection, written off the game's thread. Null: not yet.</summary>
    /// <param name="pays">Who has one new look less for it, 0: nobody.</param>
    private Dictionary<string, string>? StandInFilesOf(string look, nint pays = 0) => (standInFiles ??= new(filesAhead)).Take(look, clock.Elapsed.TotalSeconds, () => {
        if(pays != 0) TakeLook(pays, look);
        // (its colours by the settings, as they are now: made here)
        var bytes = propPack.Has(TypePart(look)) || SkinPart(look) == LeashSkinClassic ? null : SkinMaterialBytes(look);
        var folder = Path.Combine(Interface.GetPluginConfigDirectory(), "leash");
        return () => PathsFor(look, bytes == null ? null : leashWritten.NextMaterial(folder, SkinFileName(look), bytes));
    });

    /// <summary>(Every frame, before the stand-ins) looks tuned since: put on again once they're written.</summary>
    private void RefreshLooks() {
        if(standInFiles is not { Count: > 0 } asked) return;
        foreach(var look in asked.Names()) if(leashSkinCollections.ContainsKey(look)) RefreshLook(look);
        asked.Tidy(clock.Elapsed.TotalSeconds, 2);           // (what nobody's asked for since)
    }

    private byte[] SkinMaterialBytes(string id) {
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
    internal void RefreshSkin(string skin) {
        standInFiles?.Drop(look => SkinPart(look) == skin);      // (being written as it was: again)
        // (every look with this skin - each handle colour of it)
        foreach(var key in new List<string>(leashSkinCollections.Keys)) if(SkinPart(key) == skin) RefreshLook(key);
        propModels.SkinTuned(skin);
    }

    private unsafe void RefreshLook(string id) {
        if(!leashSkinCollections.TryGetValue(id, out var collection) || SkinPart(id) == LeashSkinClassic) return;
        try {
            if(StandInFilesOf(id) is not { } paths) return;      // (being written: RefreshLooks)
            PenumbraFunc<string, Guid, int, int>("Penumbra.RemoveTemporaryMod.V5", LeashModTag, collection, 99);
            PenumbraFunc<string, Guid, Dictionary<string, string>, string, int, int>("Penumbra.AddTemporaryMod.V5", LeashModTag, collection, paths, string.Empty, 99);
            foreach(var a in leashActors.Values)
                if(a.Skin == id && a.Address != 0)
                    Interface.GetIpcSubscriber<int, int, object>("Penumbra.RedrawObject.V5").InvokeAction(a.ObjectIndex, 0);
        } catch(Exception ex) { Log.Warning($"[leash] skin {id} couldn't be put on again ({ex})"); }
    }
}
