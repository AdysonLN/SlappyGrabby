using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;

namespace GrabbySlappy.Tests;

// Somebody who has gone since: what the plugin still knows of them is dropped before it's used, and nothing is read where they were. The
// built GrabbySlappy.dll, started outside the game (tests/Contracts/Headless.cs). Whoever's gone here was at an address nothing can be read
// at: a read there ends this program, as it would the game. The case it was in is the last line said.
//   dotnet run            today's Debug build
//   dotnet run -- <dll>   another one
internal static class Program {
    private const string Uid = "TESTAPAL22";
    private static readonly nint Gone = 0x10, GoneToo = 0x20;
    private static readonly IPlayerCharacter Me = Headless.Someone("Testa Probe", 0, new(100, 5, 80)), Pal = Headless.Someone("Proba Secunda", 2, new(101, 5, 80));
    private static int failed;

    private static void Case(string what, Func<Headless, bool> right) {
        Console.WriteLine($"     {what}");
        Console.Out.Flush();
        string? why = null;
        Headless.Around(Me, Pal);
        var h = Headless.Start();
        if(Headless.Dll.GetType("GrabbySlappy.Presence")?.GetProperty("Acts", Headless.Any) is { } acts) acts.SetValue(null, true);   // (off in the game till it's been looked at there)
        h.Errors.Clear();   // (starting says some: there's no game to hook)
        try { if(!right(h)) why = "it isn't so"; } catch(Exception ex) { why = (ex.InnerException ?? ex).ToString(); }
        if(why == null && h.Errors.FirstOrDefault() is { } error) why = error;
        Console.WriteLine($"{(why == null ? "ok  " : "FAIL")} {what}{(why == null ? "" : ": " + why)}");
        if(why != null) failed++;
    }

    private unsafe delegate bool Finder(nint actor, string name, out FFXIVClientStructs.Havok.Animation.Rig.hkaPose* pose, out int index);
    private static unsafe bool Finds(string method) => Headless.Dll.GetType("GrabbySlappy.Skeletons", true)!.GetMethod(method, Headless.Any)!.CreateDelegate<Finder>()(Gone, "j_kao", out _, out _);

    private static object Hold(nint on, int side = 0) => Headless.New("HandHold", ("Side", side), ("Actor", on));
    private static object Line(nint on, int side = 0) => Headless.New("LeashLine", ("Actor", on), ("Side", side));

    private static object Remote(Headless h, nint owner, object?[] hands, params object[] leashes) {
        var remote = Headless.New("RemotePlayer", ("Uid", Uid), ("Owner", owner), ("Hands", hands), ("LeashLines", leashes));
        h.Put("remotes", Uid, remote);
        return remote;
    }

    private static object? Of(object it, string field) => Headless.Field(it.GetType(), field)!.GetValue(it);
    private static nint Owner(object remote) => (nint)Of(remote, "Owner")!;
    private static int Leashes(object remote) => ((ICollection)Headless.PairValue(remote, "LeashLines")!).Count;
    private static object?[] Hands(object remote) => Headless.HandItems(remote).Cast<object?>().ToArray();
    private static int Count(Headless h, string field) => ((ICollection)h.Get(field)!).Count;
    private static bool Empty(Headless h, string queue) => (bool)h.Get(queue)!.GetType().GetProperty("IsEmpty")!.GetValue(h.Get(queue))!;
    private static void Queue(Headless h, string queue, params object[] what) {
        var to = h.Get(queue)!;
        var of = to.GetType().GetGenericArguments()[0];
        to.GetType().GetMethod("Enqueue")!.Invoke(to, [Activator.CreateInstance(of, what)]);
    }

    private static int Main(string[] args) {
        Headless.Load(args.Length > 0 ? args[0] : Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        Headless.Older = args.Length > 0;   // (what an older one hasn't got is left out)

        // ---- hands, and a pair's leashes
        Case("a pair out of sight: the first update lets go and drops both hands and the leash, but remembers who it was", h => {
            (h["Enabled"], h["SyncEnabled"], h["syncUid"]) = (true, true, "TESTASELF4");
            h["SyncPairs"] = new[] { Headless.New("SyncPair", ("Uid", Uid)) };
            var hand = Hold(Me.Address);
            var remote = Remote(h, Pal.Address, [hand, Hold(Me.Address, 1)], Line(Me.Address));
            Headless.Set(remote, "BoundActor", Pal.Address);
            h.Call("remoteHands.Update|UpdateRemotes");
            return ((IDictionary)h.Get("remotes")!)[Uid] == remote && (nint)Of(remote, "BoundActor")! == Pal.Address &&
                Owner(remote) == 0 && Leashes(remote) == 0 && Hands(remote) is [null, null] && (bool)Of(hand, "Releasing")!;
        });
        Case("a pair dropped: a copy still using their settings sees no hands or leash", h => {
            var remote = Remote(h, Pal.Address, [Hold(Me.Address), null], Line(Me.Address));
            h.Call("remoteStates.Drop|DropRemote", Uid);
            return Count(h, "remotes") == 0 && Owner(remote) == 0 && Leashes(remote) == 0 && Hands(remote) is [null, null];
        });
        Case("a pair gone who only held a leash: the leash and who held it dropped together", h => {
            var remote = Remote(h, Gone, [null, null], Line(Me.Address));
            h.Call("DropGoneHolds|holds.DropGoneHolds");
            return Owner(remote) == 0 && Leashes(remote) == 0;
        });
        Case("a pair gone with hands on you: all of it dropped", h => {
            var remote = Remote(h, Gone, [Hold(Me.Address), null], Line(Me.Address));
            h.Call("DropGoneHolds|holds.DropGoneHolds");
            return Owner(remote) == 0 && Leashes(remote) == 0 && Hands(remote).All(x => x == null);
        });
        Case("a pair who's there: what's on you kept, what's on somebody gone dropped", h => {
            var remote = Remote(h, Pal.Address, [Hold(Me.Address), Hold(Gone, 1)], Line(Me.Address), Line(Gone, 1));
            h.Call("DropGoneHolds|holds.DropGoneHolds");
            return Owner(remote) == Pal.Address && Leashes(remote) == 1 && Hands(remote) is [not null, null];
        });
        Case("your hands: on somebody there kept, on the test toy that's gone dropped", h => {
            h.Put(Headless.OwnHands, Hold(Pal.Address), Hold(Gone, 1));
            var toy = h.Get("testToy")!;
            Headless.Field(toy.GetType(), "shaft")!.SetValue(toy, Headless.New("PropShaft", ("Actor", Gone)));
            h.Call("DropGoneHolds|holds.DropGoneHolds");
            return ((Array)h.Get(Headless.OwnHands)!).Cast<object?>().ToArray() is [not null, null];
        });
        Case("your hand on a copy the game took away: dropped, though it's still in our list", h => {
            h.Put(Headless.OwnHands, Hold(Gone), null);
            h.Put("npcClones|companions.npcClones", Headless.New("NpcClone", ("Clone", Gone)));
            h.Call("DropGoneHolds|holds.DropGoneHolds");
            return ((Array)h.Get(Headless.OwnHands)!).GetValue(0) == null;
        });
        Case("the test toy not there: nothing left of it for the hands", h => {
            h["DpsOn"] = true;
            var toy = h.Get("testToy")!;
            System.Reflection.FieldInfo Its(string name) => Headless.Field(toy.GetType(), name)!;
            Its("On").SetValue(toy, true);
            Its("HandActor").SetValue(toy, Gone);
            Its("shaft").SetValue(toy, Headless.New("PropShaft", ("Actor", Gone)));
            toy.GetType().GetMethod("Apply", Headless.Any)!.Invoke(toy, null);
            return Its("shaft").GetValue(toy) == null && (nint)Its("HandActor").GetValue(toy)! == 0;
        });

        // ---- leading, being led, leashes
        Case("somebody gone isn't copied, nor put on a leash, nor reached for", h => {
            h.Call("StartClone|companions.StartClone", Gone, true);
            h["leashCarry|leashes.leashCarry"] = true;
            h.Call("leashReach.StartLeashReach", Gone, Headless.New("Leashes+ClipSpot"));
            h.Call("AttachLeash|leashCommands.AttachLeash", Gone, -1, null, false);
            return Count(h, "npcClones|companions.npcClones") == 0 && Count(h, "leashLines|leashes.leashLines") == 0 && (nint)h.Call("leashes.get_Reaching")! == 0;
        });
        Case("a handle gone while held doesn't pass its click to a leash", h => {
            var handle = Headless.New("MouseOwner+Handle", ("Who", Gone));
            if(!(bool)h.Call("mouseOwner.TryTake", handle, false)!) return false;
            bool Click() => (bool)h.Get("leashMouse.pressed")! || (bool)h.Get("leashMouse.clicked")!;
            h.Call("leashMouse.BeginFrame", true, true);
            if(Click()) return false;
            h.Call("mouseOwner.Gone", Gone);
            h.Call("leashMouse.BeginFrame", true, false);
            if(Click()) return false;
            h.Call("leashMouse.BeginFrame", false, false);
            h.Call("leashMouse.BeginFrame", true, false);
            return (bool)h.Get("leashMouse.pressed")! && (bool)h.Get("leashMouse.clicked")!;
        });
        Case("a clip whose picker missed the release isn't dragged by the next press", h => {
            h.Call("leashMouse.BeginFrame", true, false);
            var line = Line(Gone);
            h["leashMouse.spotDragging"] = line;
            h.Call("leashMouse.BeginFrame", false, false);
            if(h.Get("leashMouse.spotDragging") != line) return false;
            h.Call("leashMouse.BeginFrame", true, false);
            return h.Get("leashMouse.spotDragging") == null;
        });
        Case("a spot picked before they went away isn't used when they're back", h => {
            h.Call("leashes.Carry", "classic");
            h.Call("leashes.BeginReach", Pal.Address, Headless.New("Leashes+ClipSpot", ("Crotch", true)));
            if((nint)h.Call("leashes.get_CrotchPicked")! != Pal.Address) return false;
            Headless.Around(Me);
            h.Call("leashReach.UpdateLeashReach");
            Headless.Around(Me, Pal);
            var line = h.Call("leashes.Clip", Pal.Address, 0, "classic", false, (Action)(() => { }))!;
            return !(bool)Of(line, "Crotch")!;
        });
        Case("the one leading you gone: neither shown, copied nor followed", h => {
            var lead = Headless.New("LeadInfo", ("Leader", Vector3.One), ("Spot", Vector3.Zero), ("Moving", true));
            h.Call("ShowLeader|following.ShowLeader", Gone, lead, Vector3.Zero, false);
            h.Call("LeaderCopy|following.LeaderCopy", Gone, lead, Vector3.Zero);
            h.Call("FollowWithGame|following.FollowWithGame", Gone, lead, Me);
            return (nint)h.Get("shownLeader|following.shownLeader")! == 0 && (nint)h.Get("gameFollowing|following.gameFollowing")! == 0 && Count(h, "led|leading.led") == 0;
        });
        Case("somebody led gone: said without reading them", h => { h.Call("LeadWhy|walkSync.LeadWhy", Gone, "invented"); return true; });
        Case("a minion taken away: its old address no longer counts, even with its kind still there", h => {
            var pet = Headless.Someone("", 1, default);
            unsafe { ((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)pet.Address)->ObjectKind = FFXIVClientStructs.FFXIV.Client.Game.Object.ObjectKind.Companion; }
            Headless.Around(Me, pet);
            var there = (bool)h.Call("IsCompanion", pet.Address)!;
            Headless.Around(Me);
            return there && !(bool)h.Call("IsCompanion", pet.Address)! && !(bool)h.Call("IsCompanion", Gone)!;
        });
        Case("no minion of two who are gone", h => { h["standInLooks.failedUntil"] = DateTime.MaxValue; return (nint)h.Call("leashRopes.LeashMinion", Gone, GoneToo)! == 0; });
        Case("a stand-in of ours the game took away: no files of it to look at", h => h.Call("standIns.ModelFile", Gone) == null && h.Call("standIns.MaterialFile", Gone) == null);
        Case("your leash hidden, its stand-in gone", h => {
            h.Put("standIns.ours", new object[] { Me.Address, 0 }, Headless.New("StandIns+StandIn", ("Address", Gone), ("Stage", 2)));
            h.Call("leashes.HideMyLeashNow");
            h.Call("shots.SayActors", h.Get("propModels"));
            return true;
        });
        Case("a chain swap by a copy that's gone: your hand stays where it is", h => {
            var remote = Remote(h, Gone, [null, null]);
            Headless.Set(remote, "HoldChainCount", 0);
            h.Put("byIdent", "invented", Pal.Address);
            var hand = Enumerable.Range(0, 64).First(z => ZoneKind(z) == "Hand");
            h.Put(Headless.OwnHands, Headless.New("HandHold", ("Side", 0), ("Actor", Pal.Address), ("Zone", hand)), null);
            using var said = JsonDocument.Parse("{\"hswn\":1,\"hsw\":\"invented\"}");
            h.Call("handInHand.ReceiveHoldChain|ReceiveHoldChain", remote, said.RootElement);
            var now = ((Array)h.Get(Headless.OwnHands)!).GetValue(0)!;
            return (nint)Of(now, "Actor")! == Pal.Address && !(bool)Of(now, "Releasing")!;
        });

        // ---- licks, climaxes, what's kept
        Case("a lick on somebody gone: forgotten", h => {
            h.Put("openHoles.clits", Gone, new object[] { Vector3.UnitY, -5 }, GoneToo, new object[] { Vector3.UnitY, h.Get("renderFrame")! });
            h.Call("openHoles.ApplyClits");
            return Count(h, "openHoles.clits") == 0;
        });
        Case("a climax of somebody gone: not played", h => {
            Queue(h, "otherClimaxAsked", Gone, false);
            h.Call("PoseClimaxShafts");
            return Empty(h, "otherClimaxAsked") && Count(h, "otherClimaxes") == 0;
        });
        Case("a climax of somebody here, and none of you: near nobody", h => {
            Queue(h, "otherClimaxAsked", Pal.Address, false);
            Headless.Answer("IObjectTable.LocalPlayer", _ => null);
            h.Call("PoseClimaxShafts");
            return Empty(h, "otherClimaxAsked") && Count(h, "otherClimaxes") == 0;
        });
        Case("somebody gone keeps nothing on them, and is asked for nothing", h => (uint)h.Call("keptOwners.KeptOwnerOf", Gone)! == 0 && !(bool)h.Call("keptOwners.KeptOwnBody", Gone)!);
        Case("whose bodies there's something on: the gone left out before it's drawn", h => {
            h.Put("keptOwners.keptOwnerAt", 1u, Gone, 2u, Pal.Address);
            Headless.Answer("IObjectTable.LocalPlayer", _ => null);   // (it ends after that: there's no camera here to go on with)
            h.Call("keptFluid.ApplyKeptCum");
            var left = (IDictionary)h.Get("keptOwners.keptOwnerAt")!;
            return left.Count == 1 && left.Contains(2u);
        });

        // ---- their skeleton and what they're drawn with
        Case("a pose asked for before the actor went away skips their skeleton", h => {
            h.Call("poseExport.Ask", Pal.Address);
            Headless.Around(Me);
            h.Call("poseExport.Frame");
            if(h.Get("poseExport.Said") is not "They're gone.") return false;
            h.Call("poseExport.Ask", Me.Address);
            h.Call("poseExport.Frame");
            return h.Get("poseExport.Said") is "Couldn't read actor's skeleton.";
        });
        Case("the skin of a minion that has just gone: dropped without reading the address", h => {
            var skins = (IDictionary)h.Get("creatures.creatureSkins")!;
            skins[Gone] = Headless.New("CreatureSkins+CreatureCloud", ("Done", true), ("CheckedAt", -10_000L));
            return h.Call("creatures.CreatureSkin", Gone) == null && !skins.Contains(Gone);
        });
        Case("a minion redrawn while its skin was being read: checked before the first leash spot", h => {
            var who = Me.Address;
            var skins = (IDictionary)h.Get("creatures.creatureSkins")!;
            var number = Headless.Kind("Presence")!.GetMethod("Number", Headless.Any)!.Invoke(null, [who]);
            object Reading(ulong signature) {
                var draw = Headless.New("SkinDraw", ("Actor", who), ("Number", number), ("Look", h.Call("looks.Look", who, signature)));
                return skins[who] = Headless.New("CreatureSkins+CreatureCloud", ("Draw", draw));
            }
            object? Skin() => h.Call("creatures.CreatureSkin", who);
            // The stand-in has no model. The cached look still says it had one when the worker started.
            var old = Reading(123);
            if(Skin() != null || skins[who] != old) return false;
            Headless.Set(old, "Done", true);
            if(Skin() != null || skins.Contains(who)) return false;
            // Same address and signature, another draw.
            var replaced = Reading(0);
            h.Call("looks.Forget", who);
            h.Call("looks.Look", who, 0UL);
            Headless.Set(replaced, "Done", true);
            if(Skin() != null || skins.Contains(who)) return false;
            var same = Reading(0);
            Headless.Set(same, "Done", true);
            return Skin() == same && Skin() == same;
        });
        Case("whoever asks for a bone, the race or the models of somebody gone: none, and nothing noted for the next one there", h => {
            return !Finds("FindAnyBone") && !Finds("CachedAnyBone") && !(bool)h.Call("StillPartial", Gone, GoneToo)! && !((IDictionary)h.Get("anyBoneMissing")!).Contains((Gone, "j_kao"))
                && (ushort)h.Call("DrawnRace", Gone, null)! == 0 && ((ICollection)h.Call("ModelFiles", Gone)!).Count == 0 && (long)h.Call("SkeletonsPrint", Gone)! == 0;
        });
        Case("...nor is anything of theirs moved or measured", h => {
            h.Call("MoveHungSkeletons", Gone, null, new Dictionary<int, FFXIVClientStructs.Havok.Common.Base.Math.QsTransform.hkQsTransformf>(), "a test");
            h.Call("RequestMeasure", Gone);
            return Count(h, "measuring") == 0 && Count(h, "measuredFrom") == 0;
        });

        Case("gone between the bone update and the windows: the skin request ends without reading the address", h => {
            h.Call("RequestSkin", Gone, true);
            if(!(bool)h.Call("SkinBeingRead", Gone)!) return false;
            h.Call("TidySkins");
            return !(bool)h.Call("SkinBeingRead", Gone)! && h.Call("Skin", Gone) == null;
        });
        Case("a skin let go of: whoever is at the address next isn't said to have a tail because the last one had", h => {
            var (keeper, tails) = (h.Get("skins")!, (IDictionary)h.Get("tailKnown")!);
            ((IDictionary)Of(keeper, "there")!)[Pal.Address] = Headless.New("SkinCloud", ("Done", true));
            tails[Pal.Address] = true;
            h.Call("SkinGone", Pal.Address);
            return !tails.Contains(Pal.Address);
        });

        // ---- our own, taken by the game while nobody looked
        Case("an actor of ours and the test copy gone: not laid, posed or moved", h => {
            var actor = Headless.New("ActorOne", ("Address", Gone), ("Drawn", true), ("Lift", 1f));
            h.Put("actors", actor);
            h["actorsShown"] = new[] { actor };
            h.Call("LayActors");
            var animations = h.Get("actorAnimations")!;
            animations.GetType().GetMethod("StartOver", Headless.Any)!.Invoke(animations, [actor]);
            animations.GetType().GetMethod("Free", Headless.Any)!.Invoke(animations, [actor]);
            animations.GetType().GetMethod("Copy", Headless.Any)!.Invoke(animations, [actor, Me.Address]);
            var copy = h.Get("copyForTests")!;
            h.TestCopy = GoneToo;
            Headless.Set(copy, "drawn", true);
            Headless.Set(copy, "lying", 1);
            void Run(string method) => copy.GetType().GetMethod(method, Headless.Any, Type.EmptyTypes)!.Invoke(copy, null);
            h.Get("fightSparring")!.GetType().GetMethod("Start")!.Invoke(h.Get("fightSparring"), [GoneToo, true, 0.0]);
            Run("Lay");
            h.Call("ApplyFight");
            Run("LockAnimation");
            Run("FreeAnimation");
            Run("Place");
            return true;
        });

        // ---- who's who
        Case("you in GPose: the first there with your name, looked for once a phase - the puppet, while there's one", h => {
            IPlayerCharacter first = Headless.Someone("Testa Probe", 201, default), second = Headless.Someone("Testa Probe", 205, default);
            var looks = 0;
            nint Who(params IPlayerCharacter[] people) {
                Headless.Around([Me, Pal, .. people]);
                var there = people.Prepend(Pal).Prepend(Me).ToArray();
                Headless.Answer("IEnumerable`1.GetEnumerator", _ => { looks++; return ((IEnumerable<Dalamud.Game.ClientState.Objects.Types.IGameObject>)there).GetEnumerator(); });
                nint you = 0;
                for(var i = 0; i < 50; i++) you = ((IPlayerCharacter?)h.Call("SelfActor"))?.Address ?? 0;
                return you;
            }
            if(Who(first, second) != Me.Address || looks != 0) return false;
            Headless.Answer("IClientState.IsGPosing", _ => true);
            try {
                if(Who(first, second) != first.Address || Who(second) != second.Address || Who() != 0 || looks != 3) return false;
                h["gposePuppet"] = Pal.Address;
                return Who(first) == Pal.Address && looks == 4;
            } finally { h["gposePuppet"] = (nint)0; Headless.Answer("IClientState.IsGPosing", _ => false); }
        });
        Case("who's who: full of people who've gone, they make room - who's there is still known", h => {
            var all = (IDictionary)Headless.Dll.GetType("GrabbySlappy.Presence", true)!.GetField("idents", Headless.Any)!.GetValue(null)!;
            all.Clear();
            var ident = (string)h.Call("IdentOf", Me.Address)!;
            for(var i = 0; all.Count < 400; i++) all[(nint)(0x100 + i)] = Activator.CreateInstance(all.GetType().GetGenericArguments()[1]);
            h.Call("RefreshIdents");
            return all.Count == 2 && all.Contains(Me.Address) && ident.Length == 24 && ident == Headless.MyIdent() && ident == (string)h.Call("IdentOf", Me.Address)!;
        });

        // ---- what's kept by their address (source/ByAddress.cs): every field of the plugin's own, but those in tests/Structure/byaddress.txt
        Case("somebody else at the address of one who's gone: nothing of the one before, whatever's kept of you stays", h => {
            var all = Kept(h);
            IdOf(Pal, 0xA1);
            Phase();
            foreach(var (_, map, key) in all) { Keep(map, key, Me.Address); Keep(map, key, Pal.Address); }
            h["actorSettings.gposeEditing"] = Pal.Address;
            Phase();
            var lost = all.Where(a => !Has(a.Map, a.Key, Me.Address) || !Has(a.Map, a.Key, Pal.Address)).Select(a => a.Name).ToList();
            IdOf(Pal, 0xB2);
            Phase();
            IdOf(Pal, 0);
            var wrong = all.Where(a => !Has(a.Map, a.Key, Me.Address) || Has(a.Map, a.Key, Pal.Address)).Select(a => a.Name).ToList();
            Console.WriteLine($"     {all.Count} fields");
            if(lost.Count + wrong.Count > 0) throw new InvalidOperationException($"dropped with nobody gone: {string.Join(" ", lost)}; not right after: {string.Join(" ", wrong)}");
            return all.Count > 200 && (nint)h.Get("actorSettings.gposeEditing")! == 0;
        });
        Case("...another zone: yours stay, somebody's who isn't there goes, though never seen going. Logged out: all of it goes", h => {
            var all = Kept(h);
            Noted(h, () => {
                Phase();
                foreach(var (_, map, key) in all) { Keep(map, key, Me.Address); Keep(map, key, Gone); }
                Zone(131);
                Phase();
            }, false);
            var wrong = all.Where(a => !Has(a.Map, a.Key, Me.Address) || Has(a.Map, a.Key, Gone)).Select(a => a.Name).ToList();
            var leave = Headless.Dll.GetType("GrabbySlappy.Presence", true)!.GetMethod("Leave", Headless.Any)!;
            leave.Invoke(null, [Enum.Parse(leave.GetParameters()[0].ParameterType, "LoggedOut"), ""]);
            wrong.AddRange(all.Where(a => Has(a.Map, a.Key, Me.Address)).Select(a => a.Name + " (logged out)"));
            return wrong.Count == 0 ? true : throw new InvalidOperationException(string.Join(" ", wrong));
        });

        // ---- who has gone, noted (Presence.cs)
        Case("who goes, who's somebody else, and everybody left behind: in the log, with logging on", h => {
            var told = Noted(h, () => {
                Phase();
                Headless.Around(Me);
                Phase();
                Headless.Around(Me, Pal);
                IdOf(Pal, 0xA1);
                Phase();
                IdOf(Pal, 0xB2);
                Phase();
                Zone(131);
                Phase();
                h.Call("endings.OnLogout", 0, 0);
                h.Call("endings.TurnOffEverything");
            });
            IdOf(Pal, 0);
            string[] wanted = ["gone: object 2 (no id", "REPLACED, never seen empty: object 2 (id B2", "LEFT: Zone (130 to 131), 2 there", "LEFT: LoggedOut, 2 there", "LEFT: TurnedOff, 2 there"];
            return wanted.FirstOrDefault(w => told.Count(t => t.Contains(w)) != 1) is not { } missing ? true : throw new InvalidOperationException($"not once: {missing} in {string.Join(" / ", told)}");
        });
        Case("...with it off: nothing", h => Noted(h, () => { Phase(); Headless.Around(Me); Phase(); }, false).Count == 0);

        Console.WriteLine(failed == 0 ? "all ok" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }

    /// <summary>Every field that's kept by an address, the plugin's and those of the classes it has, and isn't in the list of those that aren't dropped with who was there.</summary>
    private static List<(string Name, object Map, Type Key)> Kept(Headless h) {
        var listed = File.ReadAllLines(Path.Combine(Headless.Meta("Here"), "..", "Structure", "byaddress.txt")).Where(l => l.StartsWith("  ")).Select(l => l.Trim()).ToHashSet();
        var all = new List<(string, object, Type)>();
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var known = new HashSet<object>(ReferenceEqualityComparer.Instance);
        Look(Headless.PluginType, name => h.Get(name));
        return all.Where(a => !known.Contains(a.Item2)).ToList();   // (one of the list's, handed to another class: that's the same one)

        void Look(Type of, Func<string, object?> get) {
            foreach(var field in of.GetFields(Headless.Any)) {
                var type = field.FieldType;
                if(type is { IsClass: true, Namespace: "GrabbySlappy" } && type != Headless.PluginType && !type.IsSubclassOf(typeof(Delegate))) {
                    if(get(field.Name) is { } owner && seen.Add(owner)) Look(owner.GetType(), name => owner.GetType().GetField(name, Headless.Any)!.GetValue(owner));
                    continue;
                }
                var name = $"{of.Name.Split('`')[0]}.{field.Name.Replace("<", "").Replace(">k__BackingField", "")}";   // (as the list has it, a WrittenOn<T> too, and a property that keeps it itself)
                if(listed.Contains(name)) { if(get(field.Name) is { } its) known.Add(its); continue; }
                if(!type.IsGenericType || type.GetGenericTypeDefinition().Name is not ("Dictionary`2" or "ConcurrentDictionary`2" or "HashSet`1")) continue;
                var key = type.GetGenericArguments()[0];
                if(of.IsGenericType && of.GetGenericTypeDefinition().GetField(field.Name, Headless.Any)!.FieldType.GetGenericArguments()[0].IsGenericParameter) continue;   // (Retries: by whatever its owner says, over in a minute by itself)
                if(key != typeof(nint) && !(key.IsGenericType && key.FullName!.StartsWith("System.ValueTuple") && key.GetGenericArguments().Contains(typeof(nint)))) continue;
                if(get(field.Name) is { } map && seen.Add(map)) all.Add((name, map, key));
            }
        }
    }

    private static object KeyOf(Type key, nint who) => key == typeof(nint) ? who
        : Activator.CreateInstance(key, key.GetGenericArguments().Select(t => t == typeof(nint) ? who : t == typeof(string) ? "invented" : Activator.CreateInstance(t)).ToArray())!;

    private static void Keep(object map, Type key, nint who) {
        var one = KeyOf(key, who);
        if(map is IDictionary by) by[one] = map.GetType().GetGenericArguments()[1] is { IsValueType: true } value ? Activator.CreateInstance(value) : null;
        else map.GetType().GetMethod("Add")!.Invoke(map, [one]);
    }

    private static bool Has(object map, Type key, nint who) =>
        map is IDictionary by ? by.Contains(KeyOf(key, who)) : (bool)map.GetType().GetMethod("Contains", [key])!.Invoke(map, [KeyOf(key, who)])!;

    private static void Phase() => Headless.Dll.GetType("GrabbySlappy.Presence", true)!.GetMethod("Begin", Headless.Any)!.Invoke(null, ["the tick"]);
    private static unsafe void IdOf(IPlayerCharacter who, uint id) => ((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)who.Address)->EntityId = id;
    private static void Zone(int id) {
        Headless.Answer("IClientState.IsLoggedIn", _ => id != 0);
        Headless.Answer("IClientState.TerritoryType", _ => Convert.ChangeType(id, typeof(IClientState).GetProperty("TerritoryType")!.PropertyType));
    }

    /// <summary>What Presence writes to the log meanwhile.</summary>
    private static List<string> Noted(Headless h, Action what, bool logging = true) {
        var told = new List<string>();
        Headless.Answer("IPluginLog.Warning", args => { if(args.OfType<string>().FirstOrDefault() is { } line && line.StartsWith("[presence]")) told.Add(line); return null; });
        h["LoggingOn|loggingOn"] = logging;
        Zone(130);
        try { what(); } finally { h["LoggingOn|loggingOn"] = false; Zone(0); }
        return told;
    }

    private static string ZoneKind(int zone) {
        var one = ((Array)Headless.Field(Headless.Dll.GetType("GrabbySlappy.ZoneDef")!, "All")!.GetValue(null)!).GetValue(zone)!;
        return one.GetType().GetProperty("Kind")!.GetValue(one)!.ToString()!;
    }
}
