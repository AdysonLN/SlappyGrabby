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
// Penumbra's material editor shows a change. A bag's four colours the same way. Wherever anything about it isn't just as expected it's
// left alone, and a new glass made instead once it's still (Look).
/// <param name="items">The props there are.</param>
/// <param name="clock">Seconds.</param>
/// <param name="modelOf">What a prop's drawn with now, by whose it is and its slot. 0: nothing yet.</param>
/// <param name="folder">Where the props' files are.</param>
internal sealed class DrinkColour(IReadOnlyDictionary<long, RpItem> items, Func<double> clock, Func<nint, nint, nint> modelOf, Func<string> folder) {
    internal static readonly (string Name, Vector3 Colour)[] RpColours = {
        ("Water", new(.83f, .90f, .93f)), ("Whisky", new(.64f, .38f, .06f)), ("Beer", new(.91f, .66f, .13f)), ("Champagne", new(.93f, .82f, .50f)), ("Red wine", new(.29f, .04f, .09f)), ("Cola", new(.17f, .06f, .03f)),
        ("Orange", new(.98f, .56f, .08f)), ("Pineapple", new(.98f, .84f, .25f)), ("Lime", new(.62f, .82f, .20f)), ("Melon", new(.35f, .80f, .30f)), ("Absinthe", new(.55f, .85f, .45f)), ("Blue", new(.05f, .42f, .85f)),
        ("Violet", new(.42f, .20f, .70f)), ("Pink", new(.96f, .45f, .62f)), ("Cranberry", new(.78f, .08f, .16f)), ("Grenadine", new(.72f, .03f, .07f)), ("Coffee", new(.20f, .11f, .06f)), ("Milk", new(.96f, .95f, .91f)),
    };

    internal static Vector3 RpShown(Vector3 linear) => new(MathF.Pow(MathF.Max(linear.X, 0), 1 / 2.2f), MathF.Pow(MathF.Max(linear.Y, 0), 1 / 2.2f), MathF.Pow(MathF.Max(linear.Z, 0), 1 / 2.2f));
    internal static Vector3 RpLinear(Vector3 shown) => new(MathF.Pow(MathF.Max(shown.X, 0), 2.2f), MathF.Pow(MathF.Max(shown.Y, 0), 2.2f), MathF.Pow(MathF.Max(shown.Z, 0), 2.2f));

    /// <summary>One prop's colour, on the model it was last put on.</summary>
    private sealed class OnModel {
        public nint On, Table;                             // (which model, 0: none; its table as we made it, 0: as it came)
        public bool Can;                                   // (it can be changed there)
        public double At = -1, From;                       // (when it was last looked at; since when it's that model)
        public Vector3 Tint;                               // (a plain drink's as it's shown now...)
        public DrinkPaint? Paint;                          // (...one with layers or something on it, null: not painted yet...)
        public string Dyes = string.Empty;                 // (...a bag's)
        public double ThickFrom = -1;                      // (it can be seen through now, or can't any more, by what's in it: since when. -1: it's as its model is)

        public void Is(nint model, double now) => (On, Table, Can, At, From, Paint, Dyes) = (model, 0, true, -1, now, null, string.Empty);
    }

    private readonly Dictionary<long, OnModel> known = new();   // (by the prop's number)
    private readonly Dictionary<string, byte[]?> tables = new();   // (each material's table as its file has it)
    private bool broken;

    /// <summary>It's gone.</summary>
    internal void Forget(long id) => known.Remove(id);
    internal void Clear() => known.Clear();

    /// <summary>(The UI, every frame) one whose colour's changed since it was made: its tables made anew, a few times a second.</summary>
    /// <param name="arrived">Its model's just come: it isn't seen yet.</param>
    internal void Step(RpItem item, bool arrived = false) {
        var p = item.P;
        var bag = p.Rig.Zones.Length == 4;
        if(broken || !bag && (p.Rig.Kind != "drink" || p.Rig.Can) || !arrived && (!item.Shown || item.Hidden)) return;
        var model = modelOf((nint)p.Owner, item.Slot);
        if(!known.TryGetValue(p.Id, out var its)) {
            if(model == 0) return;
            known[p.Id] = its = new();
        }
        // (another model where that one was, or its tables made again by the game: painted afresh)
        if(model == 0 || its.On == model && its.Table != 0 && TableThere(model) != its.Table) its.On = 0;
        if(model == 0) return;
        var now = clock();
        if(its.On != model) {
            its.Is(model, now);
            // (made in its look's colour: nothing to do till it's another)
            if(!bag) its.Tint = HandlePart(item.Look) is { } made ? RpLinear(made) : OwnColour(p.Rig);
        }
        if(!its.Can || now - its.At < .06) return;
        if(bag) { if(its.Dyes != item.Dyes) Dye(item, its, now); }
        else if(p.Rig.Strips != 0 || p.Rig.Tops.Length > 0) Layers(item, its, now);
        else if(Vector3.Distance(RpShown(its.Tint), RpShown(p.Liquid)) >= .006f && Put(item, its, now, With(p.Rig, DrinkPaint.Plain(p.Liquid)))) its.Tint = p.Liquid;
    }

    /// <summary>One with layers, or something on it: painted from what's in it, whenever that's come out another colour somewhere.</summary>
    private void Layers(RpItem item, OnModel its, double now) {
        its.At = now;
        var paint = PaintOf(item);
        if(its.Paint is { } had && !paint.Off(had, .006f)) return;
        if(Put(item, its, now, With(item.P.Rig, paint))) its.Paint = paint;
    }

    private void Dye(RpItem item, OnModel its, double now) {
        var (rig, dyes) = (item.P.Rig, RpDyesOf(item));
        if(Put(item, its, now, (table, solid) => RpDyeTable(table, rig, dyes, solid))) its.Dyes = item.Dyes;
    }

    private static Action<byte[], bool> With(PropRig rig, DrinkPaint paint) => (table, solid) => DrinkTables.Write(table, rig, solid, paint);

    /// <summary>Its tables made anew. False: not now, or it can't be done on this one.</summary>
    private bool Put(RpItem item, OnModel its, double now, Action<byte[], bool> write) {
        its.At = now;
        var type = item.P.Type;
        try {
            var done = Retint(its.On, type, write);
            if(done == true) { its.Table = TableThere(its.On); return true; }
            if(done == false || now - its.From > 3) {
                its.Can = false;
                Log.Warning($"[props] the colour of {type} can't be changed on the one that's there: made anew");
            }
        } catch(Exception ex) {
            broken = true;
            Log.Warning($"[props] colours can't be changed as they are here: a glass is made anew instead, a bag stays as it came ({ex})");
        }
        return false;
    }

    private static unsafe nint TableThere(nint model) {
        var draw = (DrawObject*)model;
        return draw->Object.GetObjectType() != ObjectType.CharacterBase || ((CharacterBase*)draw)->ColorTableTextures == null ? 0 : (nint)((CharacterBase*)draw)->ColorTableTextures[0];
    }

    /// <summary>A drink's colour as it comes.</summary>
    private static Vector3 OwnColour(PropRig rig) { var own = Convert.FromHexString(rig.Looks[..6]); return RpLinear(new Vector3(own[0], own[1], own[2]) / 255f); }

    /// <summary>(The game's tick) its model's just come, or come anew: in the colour it has by now before it's seen.</summary>
    internal void Arrived(nint owner, nint slot) {
        foreach(var item in items.Values) if(item.P.Owner == owner && item.Slot == slot) Step(item, true);
    }

    /// <summary>Whether a material's the one of ours that look has - and which: a drink's second is its surface, solid. Null: not ours.
    /// (Named by the look as it's written out: PropFiles.Stage.)</summary>
    private static bool? MaterialOf(string file, string type) {
        var name = file[(file.LastIndexOfAny(new[] { '/', '\\' }) + 1)..];
        if(!name.EndsWith(".mtrl", StringComparison.OrdinalIgnoreCase)) return null;
        foreach(var skin in new[] { LeashSkinClassic, "milky" }) if(name.StartsWith($"skin_{type}_{skin}_", StringComparison.OrdinalIgnoreCase)) return name.EndsWith("_b.mtrl", StringComparison.OrdinalIgnoreCase);
        return null;
    }

    /// <summary>How it's coloured now: what's in it by how high it is, and what's on it.</summary>
    private static DrinkPaint PaintOf(RpItem item) {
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
    private unsafe bool? Retint(nint stand, string type, Action<byte[], bool> write) {
        var draw = (DrawObject*)stand;
        if(draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase) return false;
        var model = (CharacterBase*)draw;
        if(model->ColorTableTextures == null || model->Materials == null || model->SlotCount < 1) return null;
        var textures = model->ColorTableTexturesSpan;
        var materials = model->MaterialsSpan;
        var made = 0;
        // (a glass has two materials, most things one: with one of theirs done, that's all of it)
        var all = TableOf(type, true) == null ? 1 : 2;
        for(var i = 0; i < Math.Min(all, Math.Min(textures.Length, materials.Length)); i++) {
            Texture* had = textures[i];
            var material = materials[i].Value;
            if(had == null || material == null) return made > 0 ? false : null;
            // (ours, and laid out as they all are: eight colours across, thirty-two rows)
            if(MaterialOf(material->FileName.ToString(), type) is not { } solid || had->ActualWidth != 8 || had->ActualHeight != 32 || had->TextureFormat != TextureFormat.R16G16B16A16_FLOAT) return false;
            if(TableOf(type, solid) is not { } table) return false;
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

    private byte[]? TableOf(string type, bool solid) {
        var key = type + (solid ? "_b" : string.Empty);
        if(tables.TryGetValue(key, out var had)) return had;
        byte[]? table = null;
        var file = Path.Combine(folder(), "assets", type, $"skin_rp_{key}.mtrl");
        if(File.Exists(file)) {
            var data = File.ReadAllBytes(file);
            var at = 40 + BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(8));
            if(at + 2048 <= data.Length) table = data.AsSpan(at, 2048).ToArray();
        }
        return tables[key] = table;
    }

    /// <summary>The model's look: the drink's own colour, or what it's been mixed to. A new look is a new model: only for one that isn't there
    /// yet, one whose colour can't be changed on it (Step), or one that's to be seen through now, or not any more.</summary>
    internal void Look(RpItem item, double now = -1) {
        var p = item.P;
        Vector3? tint = null;
        if(p.Rig.Kind == "drink" && !p.Rig.Can && p.Fill > 0) {   // (a can: its drink's not to be seen)
            var own = Convert.FromHexString(p.Rig.Looks[..6]);
            var shown = new Vector3(MathF.Pow(p.Liquid.X, 1 / 2.2f), MathF.Pow(p.Liquid.Y, 1 / 2.2f), MathF.Pow(p.Liquid.Z, 1 / 2.2f));
            shown = new Vector3(MathF.Round(shown.X * 24), MathF.Round(shown.Y * 24), MathF.Round(shown.Z * 24)) / 24;
            if(Vector3.Distance(shown, new Vector3(own[0], own[1], own[2]) / 255f) > .07f) tint = Vector3.Clamp(shown, Vector3.Zero, Vector3.One);
        }
        var skin = p.Clouded ? "milky" : LeashSkinClassic;
        var look = LookKey(p.Type, skin, tint);
        if(item.Look.Length == 0 || !known.TryGetValue(p.Id, out var its) || its.On == 0) { if(item.Look.Length == 0 || !p.Busy) item.Look = look; return; }
        if(item.Look == look || SkinPart(item.Look) == skin) its.ThickFrom = -1;
        if(p.Busy || item.Look == look) return;
        if(SkinPart(item.Look) != skin) {
            // (empty: as it was till there's something in it again. And only once it's stayed so a moment: someone going through colours)
            if(p.Fill <= 0) return;
            if(its.ThickFrom < 0) its.ThickFrom = now;
            if(now - its.ThickFrom < .3) return;
        } else if(its.Can) return;
        (item.Look, its.ThickFrom) = (look, -1);
    }
}
