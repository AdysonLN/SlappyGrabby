using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Graphics.Kernel;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using SlappyProps;

namespace GrabbySlappy;

// A drink's colour changed on the glass that's there, as it's poured into: its materials' table of colours made anew, the way
// Penumbra's material editor shows a change. Wherever anything about it isn't just as expected it's left alone, and a new glass
// made instead once it's still (RpLookOf).
public sealed partial class Plugin {
    /// <summary>What someone's mixed and kept: a name, how it looks, how strong.</summary>
    public sealed class RpKeptMix { public string Name = string.Empty; public Vector3 Colour; public float Strength, Wakes; }

    internal static readonly (string Name, Vector3 Colour)[] RpColours = {
        ("Water", new(.83f, .90f, .93f)), ("Whisky", new(.64f, .38f, .06f)), ("Beer", new(.91f, .66f, .13f)), ("Champagne", new(.93f, .82f, .50f)), ("Red wine", new(.29f, .04f, .09f)), ("Cola", new(.17f, .06f, .03f)),
        ("Orange", new(.98f, .56f, .08f)), ("Pineapple", new(.98f, .84f, .25f)), ("Lime", new(.62f, .82f, .20f)), ("Melon", new(.35f, .80f, .30f)), ("Absinthe", new(.55f, .85f, .45f)), ("Blue", new(.05f, .42f, .85f)),
        ("Violet", new(.42f, .20f, .70f)), ("Pink", new(.96f, .45f, .62f)), ("Cranberry", new(.78f, .08f, .16f)), ("Grenadine", new(.72f, .03f, .07f)), ("Coffee", new(.20f, .11f, .06f)), ("Milk", new(.96f, .95f, .91f)),
    };

    internal static Vector3 RpShown(Vector3 linear) => new(MathF.Pow(MathF.Max(linear.X, 0), 1 / 2.2f), MathF.Pow(MathF.Max(linear.Y, 0), 1 / 2.2f), MathF.Pow(MathF.Max(linear.Z, 0), 1 / 2.2f));
    internal static Vector3 RpLinear(Vector3 shown) => new(MathF.Pow(MathF.Max(shown.X, 0), 2.2f), MathF.Pow(MathF.Max(shown.Y, 0), 2.2f), MathF.Pow(MathF.Max(shown.Z, 0), 2.2f));

    private bool rpLiveBroken;
    private readonly Dictionary<string, byte[]?> rpTables = new();   // (each material's table as its file has it)

    /// <summary>(The UI, every frame) one whose colour's changed since it was made: its tables made anew, a few times a second.</summary>
    private void RpLiveColour(RpItem item, bool arrived = false) {
        var p = item.P;
        if(p.Rig.Zones.Length == 4) { if(!rpLiveBroken && (arrived || item.Shown && !item.Hidden)) { if(RpModelOf((nint)p.Owner, item.Slot) is var there and not 0) { if(item.LiveOn == there && item.LiveMade != 0 && RpTableThere(there) != item.LiveMade) item.LiveOn = 0; RpLiveDye(item, there); } else item.LiveOn = 0; } return; }
        if(rpLiveBroken || p.Rig.Kind != "drink" || p.Rig.Can || !arrived && (!item.Shown || item.Hidden)) return;
        var stand = RpModelOf((nint)p.Owner, item.Slot);
        if(stand == 0) { item.LiveOn = 0; return; }
        // (another model where that one was, or its tables made again by the game: painted afresh)
        if(item.LiveOn == stand && item.LiveMade != 0 && RpTableThere(stand) != item.LiveMade) item.LiveOn = 0;
        if(p.Rig.Strips != 0 || p.Rig.Tops.Length > 0) { RpLivePaint(item, stand); return; }
        var now = clock.Elapsed.TotalSeconds;
        // (made in its look's colour: nothing to do till it's another)
        if(item.LiveOn != stand) { RpLiveNew(item, stand, now); item.LiveTint = HandlePart(item.Look) is { } made ? RpLinear(made) : RpOwnColour(p.Rig); }
        if(!item.LiveOk || Vector3.Distance(RpShown(item.LiveTint), RpShown(p.Liquid)) < .006f || now - item.LiveAt < .06) return;
        item.LiveAt = now;
        try {
            if(RpRetint(stand, p.Type, p.Rig, DrinkPaint.Plain(p.Liquid)) is { } done) { if(done) (item.LiveTint, item.LiveMade) = (p.Liquid, RpTableThere(stand)); else RpLiveCant(item); }
            else if(now - item.LiveFrom > 3) RpLiveCant(item);
        } catch(Exception ex) {
            rpLiveBroken = true;
            Log.Warning($"[props] a drink's colour can't be changed as it is here, its glass is made anew instead ({ex})");
        }
    }

    internal static void RpLiveNew(RpItem item, nint stand, double now) => (item.LiveOn, item.LiveOk, item.LiveAt, item.LiveFrom, item.LiveMade) = (stand, true, -1, now, 0);

    internal static unsafe nint RpTableThere(nint stand) {
        var draw = (DrawObject*)stand;
        return draw->Object.GetObjectType() != ObjectType.CharacterBase || ((CharacterBase*)draw)->ColorTableTextures == null ? 0 : (nint)((CharacterBase*)draw)->ColorTableTextures[0];
    }

    internal static void RpLiveCant(RpItem item) {
        item.LiveOk = false;
        Log.Warning($"[props] the colour of {item.P.Type} can't be changed on the glass that's there: made anew");
    }

    /// <summary>A drink's colour as it comes.</summary>
    internal static Vector3 RpOwnColour(PropRig rig) { var own = Convert.FromHexString(rig.Looks[..6]); return RpLinear(new Vector3(own[0], own[1], own[2]) / 255f); }

    /// <summary>(The game's tick) its model's just come, or come anew: in the colour it has by now before it's seen.</summary>
    private void RpArrived(nint owner, nint slot) {
        foreach(var item in rpItems.Values) if(item.P.Owner == owner && item.Slot == slot) RpLiveColour(item, true);
    }

    /// <summary>Whether a material's the one of ours that look has - and which: a drink's second is its surface, solid. Null: not ours.
    /// (Named by the look as it's written out: PropFiles.Stage.)</summary>
    internal static bool? RpMaterialOf(string file, string type) {
        var name = file[(file.LastIndexOfAny(new[] { '/', '\\' }) + 1)..];
        if(!name.EndsWith(".mtrl", StringComparison.OrdinalIgnoreCase)) return null;
        foreach(var skin in new[] { LeashSkinClassic, "milky" }) if(name.StartsWith($"skin_{type}_{skin}_", StringComparison.OrdinalIgnoreCase)) return name.EndsWith("_b.mtrl", StringComparison.OrdinalIgnoreCase);
        return null;
    }

    /// <summary>One with layers, or something on it: painted from what's in it, whenever that's come out another colour somewhere.</summary>
    private void RpLivePaint(RpItem item, nint stand) {
        var p = item.P;
        var now = clock.Elapsed.TotalSeconds;
        if(item.LiveOn != stand) { RpLiveNew(item, stand, now); item.Painted = null; }
        if(!item.LiveOk || now - item.LiveAt < .06) return;
        item.LiveAt = now;
        var paint = RpPaintOf(item);
        if(item.Painted is { } had && !paint.Off(had, .006f)) return;
        try {
            if(RpRetint(stand, p.Type, p.Rig, paint) is { } done) { if(done) (item.Painted, item.LiveTint, item.LiveMade) = (paint, p.Liquid, RpTableThere(stand)); else RpLiveCant(item); }
            else if(now - item.LiveFrom > 3) RpLiveCant(item);
        } catch(Exception ex) {
            rpLiveBroken = true;
            Log.Warning($"[props] a drink's colour can't be changed as it is here, its glass is made anew instead ({ex})");
        }
    }

    /// <summary>How it's coloured now: what's in it by how high it is, and what's on it.</summary>
    internal static DrinkPaint RpPaintOf(RpItem item) {
        var p = item.P;
        var mix = p.Inside;
        var paint = DrinkPaint.Plain(p.Liquid);
        p.Dress.On(ref paint);
        if(item.Drink is not { } drink || item.DrinkParts is not { } parts || p.Fill <= 0) return paint;
        Span<float> heights = stackalloc float[12];
        DrinkTables.Heights(parts, drink, p.Rig, heights);
        // (froth goes down with the drink, and is gone before the last of it)
        DrinkTables.Fill(ref paint, p.Rig, mix, heights, p.Rig.Surface(p.Fill).z, p.Dress.Froth * Math.Clamp(p.Fill * 1.6f, 0, 1), p.Dress.Foam);
        return paint;
    }

    /// <summary>Null: not yet - its tables aren't made till it's all there.</summary>
    private bool? RpRetint(nint stand, string type, PropRig rig, in DrinkPaint paint) { var with = paint; return RpRetint(stand, type, (table, solid) => DrinkTables.Write(table, rig, solid, with)); }
    private unsafe bool? RpRetint(nint stand, string type, Action<byte[], bool> write) {
        var draw = (DrawObject*)stand;
        if(draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase) return false;
        var model = (CharacterBase*)draw;
        if(model->ColorTableTextures == null || model->Materials == null || model->SlotCount < 1) return null;
        var textures = model->ColorTableTexturesSpan;
        var materials = model->MaterialsSpan;
        var made = 0;
        // (a glass has two materials, most things one: with one of theirs done, that's all of it)
        var all = RpTableOf(type, true) == null ? 1 : 2;
        for(var i = 0; i < Math.Min(all, Math.Min(textures.Length, materials.Length)); i++) {
            Texture* had = textures[i];
            var material = materials[i].Value;
            if(had == null || material == null) return made > 0 ? false : null;
            // (ours, and laid out as they all are: eight colours across, thirty-two rows)
            if(RpMaterialOf(material->FileName.ToString(), type) is not { } solid || had->ActualWidth != 8 || had->ActualHeight != 32 || had->TextureFormat != TextureFormat.R16G16B16A16_FLOAT) return false;
            if(RpTableOf(type, solid) is not { } table) return false;
            var mine = (byte[])table.Clone();
            write(mine, solid);
            var fresh = Texture.CreateTexture2D(8, 32, 1, TextureFormat.R16G16B16A16_FLOAT, TextureFlags.TextureType2D | TextureFlags.Managed | TextureFlags.Immutable, 7);
            if(fresh == null) return false;
            bool filled;
            fixed(byte* data = mine) filled = fresh->InitializeContents(data);
            if(!filled) { fresh->DecRef(); return false; }
            model->ColorTableTextures[i] = fresh;
            had->DecRef();
            made++;
        }
        return made > 0;
    }

    private byte[]? RpTableOf(string type, bool solid) {
        var key = type + (solid ? "_b" : string.Empty);
        if(rpTables.TryGetValue(key, out var had)) return had;
        byte[]? table = null;
        var file = Path.Combine(rpFolder, "assets", type, $"skin_rp_{key}.mtrl");
        if(File.Exists(file)) {
            var data = File.ReadAllBytes(file);
            var at = 40 + BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(8));
            if(at + 2048 <= data.Length) table = data.AsSpan(at, 2048).ToArray();
        }
        return rpTables[key] = table;
    }
}
