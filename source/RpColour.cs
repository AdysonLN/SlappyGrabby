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
// Penumbra's material editor shows a change. Wherever anything about it isn't just as expected it's left alone, and a new stand-in's
// made once the glass is still (RpLookOf), as ever.
public sealed partial class Plugin {
    /// <summary>What someone's mixed and kept: a name, how it looks, how strong.</summary>
    public sealed class RpKeptMix { public string Name = string.Empty; public Vector3 Colour; public float Strength; }

    internal static readonly (string Name, Vector3 Colour)[] RpColours = {
        ("Water", new(.83f, .90f, .93f)), ("Whisky", new(.64f, .38f, .06f)), ("Beer", new(.91f, .66f, .13f)), ("Champagne", new(.93f, .82f, .50f)), ("Red wine", new(.29f, .04f, .09f)), ("Cola", new(.17f, .06f, .03f)),
        ("Orange", new(.98f, .56f, .08f)), ("Pineapple", new(.98f, .84f, .25f)), ("Lime", new(.62f, .82f, .20f)), ("Melon", new(.35f, .80f, .30f)), ("Absinthe", new(.55f, .85f, .45f)), ("Blue", new(.05f, .42f, .85f)),
        ("Violet", new(.42f, .20f, .70f)), ("Pink", new(.96f, .45f, .62f)), ("Cranberry", new(.78f, .08f, .16f)), ("Grenadine", new(.72f, .03f, .07f)), ("Coffee", new(.20f, .11f, .06f)), ("Milk", new(.96f, .95f, .91f)),
    };

    private static Vector3 RpShown(Vector3 linear) => new(MathF.Pow(MathF.Max(linear.X, 0), 1 / 2.2f), MathF.Pow(MathF.Max(linear.Y, 0), 1 / 2.2f), MathF.Pow(MathF.Max(linear.Z, 0), 1 / 2.2f));
    private static Vector3 RpLinear(Vector3 shown) => new(MathF.Pow(MathF.Max(shown.X, 0), 2.2f), MathF.Pow(MathF.Max(shown.Y, 0), 2.2f), MathF.Pow(MathF.Max(shown.Z, 0), 2.2f));

    private bool rpLiveBroken;
    private readonly Dictionary<string, byte[]?> rpTables = new();   // (each material's table as its file has it)

    /// <summary>(The UI, every frame) one whose colour's changed since it was made: its tables made anew, a few times a second.</summary>
    private void RpLiveColour(RpItem item) {
        var p = item.P;
        if(rpLiveBroken || p.Rig.Kind != "drink" || p.Rig.Can || !item.Shown || item.Hidden) return;
        var stand = RpModelOf((nint)p.Owner, item.Slot);
        if(stand == 0) { item.LiveOn = 0; return; }
        if(p.Rig.Strips != 0 || p.Rig.Tops.Length > 0) { RpLivePaint(item, stand); return; }
        // (made in this colour: nothing to do till it's another)
        if(item.LiveOn != stand || item.LiveLook != item.Look) (item.LiveOn, item.LiveLook, item.LiveTint, item.LiveOk) = (stand, item.Look, p.Liquid, true);
        var now = clock.Elapsed.TotalSeconds;
        if(!item.LiveOk || Vector3.Distance(RpShown(item.LiveTint), RpShown(p.Liquid)) < .006f || now - item.LiveAt < .06) return;
        item.LiveAt = now;
        try {
            if(RpRetint(stand, p.Type, p.Rig, DrinkPaint.Plain(p.Liquid))) item.LiveTint = p.Liquid; else item.LiveOk = false;
        } catch(Exception ex) {
            rpLiveBroken = true;
            Log.Warning($"[props] a drink's colour can't be changed as it is here, its glass is made anew instead ({ex.Message})");
        }
    }

    /// <summary>One with layers, or something on it: painted from what's in it, whenever that's come out another colour somewhere.</summary>
    private void RpLivePaint(RpItem item, nint stand) {
        var p = item.P;
        if(item.LiveOn != stand || item.LiveLook != item.Look) (item.LiveOn, item.LiveLook, item.LiveOk, item.Painted) = (stand, item.Look, true, null);
        var now = clock.Elapsed.TotalSeconds;
        if(!item.LiveOk || now - item.LiveAt < .06) return;
        item.LiveAt = now;
        var paint = RpPaintOf(item);
        if(item.Painted is { } had && !paint.Off(had, .006f)) return;
        try {
            if(RpRetint(stand, p.Type, p.Rig, paint)) (item.Painted, item.LiveTint) = (paint, p.Liquid); else item.LiveOk = false;
        } catch(Exception ex) {
            rpLiveBroken = true;
            Log.Warning($"[props] a drink's colour can't be changed as it is here, its glass is made anew instead ({ex.Message})");
        }
    }

    /// <summary>How it's coloured now: what's in it by how high it is, and what's on it.</summary>
    private static DrinkPaint RpPaintOf(RpItem item) {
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

    private unsafe bool RpRetint(nint stand, string type, PropRig rig, in DrinkPaint paint) {
        var draw = (DrawObject*)stand;
        if(draw == null || !ModelShown(stand) || draw->Object.GetObjectType() != ObjectType.CharacterBase) return false;
        var model = (CharacterBase*)draw;
        if(model->ColorTableTextures == null || model->Materials == null || model->SlotCount < 1) return false;
        var textures = model->ColorTableTexturesSpan;
        var materials = model->MaterialsSpan;
        var made = 0;
        for(var i = 0; i < Math.Min(2, Math.Min(textures.Length, materials.Length)); i++) {
            Texture* had = textures[i];
            var material = materials[i].Value;
            if(had == null || material == null) return false;
            // (ours, and laid out as they all are: eight colours across, thirty-two rows)
            var file = material->FileName.ToString();
            if(!file.Contains("skin_rp_" + type, StringComparison.OrdinalIgnoreCase) || had->ActualWidth != 8 || had->ActualHeight != 32 || had->TextureFormat != TextureFormat.R16G16B16A16_FLOAT) return false;
            var solid = file.EndsWith("_b.mtrl", StringComparison.OrdinalIgnoreCase);
            if(RpTableOf(type, solid) is not { } table) return false;
            var mine = (byte[])table.Clone();
            DrinkTables.Write(mine, rig, solid, paint);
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
