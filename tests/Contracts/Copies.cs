using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.ClientState.Objects.Types;

namespace GrabbySlappy.Tests;

/// <summary>Whose copy somebody in GPose is, when a pair has your name (on another world): Penumbra says whom each was made from. Without it, by name.</summary>
internal static class Copies {
    public static void Run(Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        const string name = "Testa Probe";
        // (theirs stands before yours in the list: by name alone it'd be taken for yours)
        Case("a pair with your name", name, new() { [201] = 2, [202] = 0 }, mine: 202, theirs: 201);
        Case("...made from a copy", name, new() { [201] = 2, [202] = 203, [203] = 0 }, mine: 202, theirs: 201);
        Case("...yours only just made, not known yet", name, new() { [201] = 2, [202] = -1 }, mine: 202, theirs: 201);
        Case("...none of theirs", name, new() { [202] = 0 }, mine: 202, theirs: 0);
        Case("...no Penumbra: the first with the name", name, null, mine: 201, theirs: 201);
        Case("a pair with a name of their own", "Proba Secunda", null, mine: 202, theirs: 201);
        Case("...and somebody else in the place yours was made from", "Proba Secunda", new() { [201] = 2, [202] = 7 }, mine: 202, theirs: 201);
        Headless.Answer("IClientState.IsGPosing", _ => false);
        Headless.Plugins(null);
        check("in GPose each has their own copy, whatever they're called", wrong, "so it is");

        void Case(string what, string called, Dictionary<int, int>? from, int mine, int theirs) {
            var h = Wire.Start();
            var me = Headless.Someone(name, 0, default);
            var pal = Headless.Someone(called, 2, default);
            var posed = new List<IGameObject>();
            if(theirs != 0) posed.Add(Headless.Someone(called, 201, default));
            posed.Add(Headless.Someone(name, 202, default));
            Headless.Plugins(from == null ? null : new() { ["GetCutsceneParentIndex"] = args => from.GetValueOrDefault((int)args[0]!, -1) });
            Headless.Answer("IClientState.IsGPosing", _ => true);
            Headless.Around([me, pal, .. posed]);
            var remote = ((IDictionary)h.Get("remotes")!)[Wire.PalUid]!;
            Headless.Set(remote, "Owner", pal.Address);
            void Is(string of, object? now, int wanted) {
                var there = now is nint address ? posed.Prepend(pal).Prepend(me).FirstOrDefault(p => p.Address == address)?.ObjectIndex ?? 0 : (now as IGameObject)?.ObjectIndex ?? 0;
                if(there != wanted) wrong.Add($"{what}: {of} is {there}, not {wanted}");
            }
            Is("your copy", h.Call("actorSettings.GposeSelfCopy"), mine);
            Is("you", h.Call("SelfActor"), mine);
            Is("whose toy it is", h.Call("ownToys.ToySelf"), mine);
            Is("your copy by address", h.Call("GposeCopyOf", me.Address), mine);
            Is("theirs by address", h.Call("GposeCopyOf", pal.Address), theirs);
            if(from == null && called == name) return;
            if(theirs != 0) Is("whom theirs is of", h.Call("GposeOriginalOf", posed[0].Address), 2);
            Is("whom yours is of", h.Call("GposeOriginalOf", posed[^1].Address), 0);
            h.Call("GposePairsFind");
            var pairs = ((IDictionary)h.Get("actorSettings.gposePairs")!).Keys.Cast<nint>().ToArray();
            if(!pairs.SequenceEqual(theirs == 0 ? [] : [posed[0].Address])) wrong.Add($"{what}: {pairs.Length} go by the pair's settings{(pairs.Contains(posed[^1].Address) ? ", yours too" : "")}");
            if(theirs != 0 && called != name) {
                Headless.Around([me, .. posed]);
                Is("theirs after they leave", h.Call("GposeOriginalOf", posed[0].Address), theirs);
                Headless.Around([me, pal, .. posed]);
                Is("theirs when they're back", h.Call("GposeOriginalOf", posed[0].Address), 2);
            }
        }
    }
}
