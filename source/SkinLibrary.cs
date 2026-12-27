using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using GameCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

namespace GrabbySlappy;

/// <summary>Whose skin is there, and for how long: read from the models they're drawn with, kept as points and as a surface.</summary>
internal static unsafe partial class SkinLibrary {
    // (what it's told by the rest)
    internal static Func<bool> surfacesOn = () => false;
    internal static Func<nint, bool> heldBy = _ => false;
    private static Func<nint> yourBody = () => 0;

    /// <summary>Before any skin's asked for.</summary>
    /// <param name="surfaces">Whether the skin's wanted as a surface too.</param>
    /// <param name="held">Whether one of your hands holds them (or is reaching to).</param>
    /// <param name="you">Who you are right now (in GPose, whoever you act as). 0: nobody.</param>
    internal static void UseSkins(Func<bool> surfaces, Func<nint, bool> held, Func<nint> you) => (surfacesOn, heldBy, yourBody) = (surfaces, held, you);

    /// <summary>Which body is yours, for the skins and what's measured. 0: none.</summary>
    internal static nint YourBody() => yourBody();

    /// <summary>That one's skin has been let go of: what was made from it goes too, it would keep it.</summary>
    internal static event Action<nint>? SkinDropped;
    internal static event Action<nint, SkinCloud>? SkinPrepared;

    private const float SkinKeptWithin = 15f;      // (nobody's asked for it in a while: let go of, once they're further from the camera than this)
    private static readonly SkinKeeper<SkinCloud> skins = new(new() {
        Now = () => Environment.TickCount64, Ident = IdentAt, Number = Presence.Number, Worn = Worn, Near = who => Presence.Has(who) && !FarAway(who, SkinKeptWithin),
        There = who => Presence.Has(who), First = who => heldBy(who) || who == YourBody(),
        Read = BeginReading, Upgrade = BeginGhost, Changed = SayWornChanged, Dropped = SayDropped,
    });
    private static readonly WornLooks looks = new(who => ObjectAt(who) == null ? 0 : SkinCapture.DrawSignature(who), () => Environment.TickCount64, Presence.Number);
    internal static int skinReads;   // (every reading of anyone's skin, counted - SkinCloud.Read)

    /// <summary>That one's skin as it was read. Null: none, or not through yet. (Any thread. Asked for with RequestSkin.)</summary>
    internal static SkinCloud? Skin(nint actor) {
        var skin = skins.Of(actor);
        return skin?.Draw?.Changed == true ? null : skin;
    }

    /// <summary>Whether that one's skin is being read right now, or waits for its turn: there's none till it's through.</summary>
    internal static bool SkinBeingRead(nint actor) => skins.BeingRead(actor) || Skin(actor) == null && looks.Asked(actor);

    internal static int SkinCount => skins.Count;

    /// <summary>What somebody's drawn with: another string, something changed. Half a second old at most, unless there are too many to look at. Null: not
    /// looked at yet, ask again.</summary>
    internal static string? Worn(nint actor) => looks.Of(actor);

    private static Ape.Game.DrawSnapshot? CopyDraw(nint actor, out double ms) {
        var start = Stopwatch.GetTimestamp();
        var snapshot = SkinCapture.Snapshot(actor);
        ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        return snapshot;
    }

    internal static CrowdOutfits Outfits { get; } = new();

    /// <summary>LiveCrowd asks in priority order, on the UI frame. Only the first missing copy gets a turn.
    /// It goes behind the skins on the tick. The crowd does the measuring on its own worker.</summary>
    internal sealed class CrowdOutfits : Ape.IOutfitSource {
        private (nint Actor, WornLooks.Generation? Draw) reading;

        internal Ape.Game.LiveCrowd Open() => new(SkinCapture, this);
        public Ape.OutfitVersion Current(nint character) {
            var pending = character == reading.Actor ? reading.Draw : null;
            var version = looks.ForCrowd(character, pending);
            if(pending != null && version.Draw == 0) reading = default;
            return version;
        }
        internal WornLooks.Generation? Known(nint actor) => looks.Known(actor);
        internal bool Matches(nint actor, WornLooks.Generation draw) =>
            draw.Matches(ObjectAt(actor) == null ? 0 : SkinCapture.DrawSignature(actor));

        public Ape.OutfitAnswer Acquire(nint character, bool hits) {
            if(looks.Known(character) is not { } draw || draw.Version.Draw == 0) return Ape.OutfitAnswer.Pending;
            var skin = Skin(character);
            var answer = draw.Answer(skin != null && skin.Draw == draw ? skin.Outfit : null, hits);
            if(answer.State == Ape.OutfitState.Failed) return answer;
            if(answer.State == Ape.OutfitState.Ready) {
                if(!Matches(character, draw)) return Ape.OutfitAnswer.Pending;
                reading = (character, draw);
                return answer;
            }
            if(hits) RequestSkin(character);
            else BeginMeasures(character, draw);
            return Ape.OutfitAnswer.Pending;
        }

        // The shaft needs the drawn slots even with whole-body measurements off. Don't start the crowd or build skin points for it.
        internal (Ape.OutfitInput Input, Ape.Outfit? Outfit, ModPaths.Source Collection, Ape.BodyReader Reader)? ForShaft(nint actor, WornLooks.Generation draw) {
            if(Skin(actor) is { Input: { } input, Outfit: { } outfit } skin && skin.Draw == draw)
                return (input, outfit, skin.Collection, SkinCapture.Reader);
            if(draw.Copy is { } copy) return (copy.Input, null, copy.Paths.CollectionOfDraw, SkinCapture.Reader);
            BeginMeasures(actor, draw);
            return null;
        }

        private static void BeginMeasures(nint actor, WornLooks.Generation draw) {
            if(measuringOutfit != null || SkinBeingRead(actor) || !draw.Settled(Environment.TickCount64)) return;
            var obj = ObjectAt(actor);
            if(obj == null) return;
            var snapshot = CopyDraw(actor, out var copyMs);
            if(!draw.Matches(snapshot?.Signature ?? 0) || snapshot == null) return;
            measuringOutfit = new(new(actor, Presence.Number(actor), obj->ObjectIndex, (nint)obj->DrawObject, draw),
                snapshot, null, SkinCapture.Reader, copyMs);
            skinJobs.Add(measuringOutfit);
        }

        internal void Forget(nint actor) {
            if(reading.Actor == actor) reading = default;
            if(measuringOutfit?.Actor == actor) measuringOutfit.Failed();
            looks.Known(actor)?.DropMeasures();
        }

        internal void Clear() {
            reading = default;
            measuringOutfit?.Failed();
            looks.DropMeasures();
        }
    }

    /// <summary>Skins let go of, of those who've gone or are far off: some MB each. Wanted again, they're read again.</summary>
    internal static void TidySkins() {
        looks.Frame();
        PublishSkins();
        PublishSurfaces();
        looks.Take(static (who, need) => {
            if(!Presence.Has(who)) return;
            skins.Ask(who, (need & WornLooks.Need.Ghost) != 0);
            if((need & WornLooks.Need.Surface) != 0) StartSurface(who);
        });
        skins.Tidy();
        DropIdleSurfaces(Environment.TickCount64);
        models.Tidy();
    }

    // Nothing begun in the last area can answer for the next one.
    internal static void SkinsBetweenAreas() {
        looks.Clear();
        PublishSkins();
        PublishSurfaces();
    }

    /// <summary>They've gone.</summary>
    internal static void SkinGone(nint who) { looks.Forget(who); skins.Gone(who); }

    /// <summary>Everybody's left behind. (Another zone: whoever is still there keeps theirs. Not while nobody counts as gone yet.)</summary>
    internal static void SkinsLeft(LeftWhy why) {
        if(why == LeftWhy.LoggedOut) { looks.Clear(); skins.Clear(); }
        else if(why == LeftWhy.Zone && Presence.Acts) skins.Forget(who => !Presence.Has(who));
    }

    /// <summary>A copy of ours, taken away: somebody else is at its address next.</summary>
    internal static void ForgetSkin(nint who) { looks.Forget(who); skins.Forget(one => one == who); tailKnown.TryRemove(who, out _); }

    internal static void ForgetSkins() {
        looks.Clear();
        checkingPicture = null;
        skins.Clear();
        skinCapture?.Reader.Forget();
        models.Clear();
        tailKnown.Clear();
    }

    /// <summary>Who's at an address, to know them by at another: a player by their hash, the others by the number the game has for them. Empty: neither.</summary>
    private static string IdentAt(nint who) => Presence.At(who) switch {
        Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter pc => Presence.IdentOf(pc).Ident,
        { } other when !Occupants.NoId(other.EntityId) => $"{other.EntityId:x}",
        _ => string.Empty,
    };

    // (the tail too: whoever is there next hasn't one because the last one had)
    private static void SayDropped(nint who) { tailKnown.TryRemove(who, out _); SkinDropped?.Invoke(who); }
    private static void SayWornChanged(nint actor, SkinCloud old, string worn) {
        if(LoggingOn && actor == YourBody()) Log.Trace("skin", $"yours read again - what's worn changed:\n  was {old.Signature}\n  now {worn}");
    }
    /// <summary>The race the character is drawn as (its skeleton: 1801 = Viera woman...) - what the game reshapes models
    /// to. From the drawn body itself, not the character's settings (those can say another race: Glamourer, Mare...). 0: they've gone.</summary>
    internal static unsafe ushort DrawnRace(nint actor, out string from) {
        from = "settings";
        if(!Presence.Has(actor)) return 0;
        var customize = (byte*)&((GameCharacter*)actor)->DrawData.CustomizeData;
        var fromSettings = RaceDeformer.RaceCode(customize[0], customize[1], customize[4]);
        var draw = ((GameCharacter*)actor)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase) return fromSettings;
        var characterBase = (CharacterBase*)draw;
        if(characterBase->GetModelType() != CharacterBase.ModelType.Human) return fromSettings;
        var drawn = ((Human*)characterBase)->RaceSexId;
        if(drawn < 101 || drawn > 1899) return fromSettings;
        from = drawn == fromSettings ? "skeleton" : $"skeleton; settings say {fromSettings:0000}";
        return drawn;
    }

    /// <summary>Every model file the character is drawn with (disk paths for mods, game paths otherwise).</summary>
    internal static unsafe List<string> ModelFiles(nint actor) => ModelFiles(actor, null);

    /// <summary>The same - and each one's shape keys and attributes switched on as drawn now (a modded body's flat chest
    /// is often a shape of its big one; a part hidden, an attribute off).</summary>
    internal static unsafe List<string> ModelFiles(nint actor, Dictionary<string, (uint Attributes, uint Shapes)>? masks) {
        var files = new List<string>();
        if(!Presence.Has(actor)) return files;
        var draw = ((GameCharacter*)actor)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase) return files;
        var characterBase = (CharacterBase*)draw;
        for(var i = 0; i < characterBase->SlotCount; i++) {
            var model = characterBase->Models[i];
            if(model == null || model->ModelResourceHandle == null) continue;
            var name = ResourcePath(ref model->ModelResourceHandle->ResourceHandle.FileName);
            var bar = name.LastIndexOf('|');
            if(bar >= 0) name = name[(bar + 1)..];
            if(name.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase) && !files.Contains(name)) {
                files.Add(name);
                if(masks != null) masks[name] = (model->EnabledAttributeIndexMask, model->EnabledShapeKeyIndexMask);
            }
        }
        return files;
    }

    /// <summary>A character's skin is wanted: read once, and again when what's worn has changed.</summary>
    internal static void RequestSkin(nint actor, bool ghostHand = false) =>
        looks.Ask(actor, ghostHand ? WornLooks.Need.Skin | WornLooks.Need.Ghost : WornLooks.Need.Skin);

    private static void BeginGhost(nint actor, SkinWorld<SkinCloud>.Ghost ghost) {
        try {
            var cloud = ghost.Skin;
            if(cloud.Outfit == null) { skins.FinishGhost(actor, ghost, static _ => { }); return; }
            var obj = ObjectAt(actor);
            if(obj != null && cloud.Draw is { } look && looks.Current(actor, look)) {
                var draw = new SkinDraw(actor, ghost.Number, obj->ObjectIndex, (nint)obj->DrawObject, look);
                var job = new SkinJob(draw, null, cloud, SkinCapture.Reader, 0, ghost);
                job.StartGhost();
                skinJobs.Add(job);
                return;
            }
        } catch(Exception ex) { Log.Warning(ex, "[skin] couldn't start the ghost"); }
        skins.FinishGhost(actor, ghost, null);
    }

    /// <summary>Copy the draw here. Its partials and models are bound together on the worker.</summary>
    private static unsafe void BeginReading(nint actor, SkinCloud cloud) {
        try {
            var obj = ObjectAt(actor);
            if(obj == null || cloud.Number != Presence.Number(actor)) { skins.Finish(actor, cloud, false); return; }
            // A shot or grab can arrive while the crowd is waiting for its copy, or after it was measured.
            var draw = looks.Known(actor);
            var joining = measuringOutfit != null && measuringOutfit.For(draw);
            Ape.Game.DrawSnapshot? snapshot = null;
            var copyMs = 0d;
            if(draw == null || !joining && draw.Copy == null || !draw.Matches(SkinCapture.DrawSignature(actor))) {
                joining = false;
                snapshot = CopyDraw(actor, out copyMs);
                draw = looks.Look(actor, snapshot?.Signature ?? 0);   // (it may have waited for its turn)
            }
            cloud.Signature = draw.Worn;
            if(draw.Version.Draw == 0) {
                cloud.Note = "Nothing to read: missing models or skeleton.";
                skins.Finish(actor, cloud, true);
                return;
            }
            _ = DrawnRace(actor, out var raceFrom);
            cloud.RaceFrom = raceFrom;
            if(joining) {
                measuringOutfit!.Include(cloud);
                measuringOutfit = null;
            } else {
                var ahead = skinJobs.Count - (measuringOutfit != null ? 1 : 0);
                skinJobs.Insert(ahead, new(new(actor, cloud.Number, obj->ObjectIndex, (nint)obj->DrawObject, draw), snapshot, cloud, SkinCapture.Reader, copyMs));
            }
        } catch(Exception ex) {
            Log.Warning(ex, "Couldn't start reading the skin.");
            cloud.Note = "Couldn't start reading the skin.";
            skins.Finish(actor, cloud, true);
        }
    }

    /// <summary>One input in drawing order. The same file in another slot can stand for another piece and show different parts.</summary>
    private static Ape.OutfitInput OutfitOf(Ape.Game.DrawSnapshot draw, ModPaths paths) {
        var slots = new Ape.ModelSlot[draw.Slots.Length];
        var votes = new Dictionary<ushort, int>();
        for(var i = 0; i < slots.Length; i++) {
            var (slot, file, attributes, shapes, hidden) = draw.Slots[i];
            var game = paths.GamePath(file, slot, draw.Race);
            var race = RaceDeformer.RaceOf(game ?? file);
            if(race == 0 && game != null) race = RaceDeformer.RaceOf(file);
            slots[i] = new(slot, new(file, game, attributes, shapes, hidden), race);
            if(!hidden && race != 0 && race != draw.Race) votes[race] = votes.GetValueOrDefault(race) + 1;
        }
        // A renamed mod file may say nothing. Ties go to the first race worn.
        var guess = draw.Race;
        var most = 0;
        foreach(var (race, count) in votes) if(count > most) (guess, most) = (race, count);
        for(var i = 0; i < slots.Length; i++)
            if(slots[i].MadeFor == 0) slots[i] = slots[i] with { MadeFor = guess };
        return new(draw.Race, draw.Partials, slots, paths.RaceFile);
    }

    // (each one's tail as last read: kept while their skin's read again - an outfit / redraw - so a tail leash doesn't jump
    // to the throat and the tail's circles don't go meanwhile)
    internal static readonly ConcurrentDictionary<nint, bool> tailKnown = ByAddress.Shared<bool>();

    /// <summary>Whether they have a tail to take hold of: their skin read (asked for here if it isn't), and some of it
    /// follows the tail's bones. A tail hidden by a mod, or tail bones on a race without one (IVCS skeletons): none.
    /// Being read again: as it was last read.</summary>
    internal static bool HasTailMesh(nint actor) {
        if(actor == 0 || IsCompanion(actor)) return false;   // (a minion: no skin of ours)
        RequestSkin(actor);
        if(Skin(actor) is { } cloud) {
            if(!tailKnown.TryGetValue(actor, out var was) || was != cloud.HasTail) tailKnown[actor] = cloud.HasTail;
            return cloud.HasTail;
        }
        return tailKnown.TryGetValue(actor, out var last) && last;
    }
}
