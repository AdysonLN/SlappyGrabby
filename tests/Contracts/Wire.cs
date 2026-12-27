using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dalamud.Game.ClientState.Objects.SubKinds;

namespace GrabbySlappy.Tests;

/// <summary>What pairs are told, to the byte, and what's made of what they say. The people in it are made up.</summary>
internal static class Wire {
    public const string PalUid = "TESTAPAL22", OtherUid = "TESTATWO33";
    private static readonly IPlayerCharacter Me = Headless.Someone("Testa Probe", 0, new(100, 5, 80)), Pal = Headless.Someone("Proba Secunda", 2, new(101, 5, 80)), Other = Headless.Someone("Tertia Probe", 4, new(99, 5, 81));

    // ---- yours

    /// <summary>One thing going on at a time, on settings as they come (but for "settings...").</summary>
    private static IEnumerable<(string Name, Action<Headless> Do)> Cases() {
        yield return ("nothing", _ => { });
        yield return ("nobody", _ => Headless.Around());
        // ---- hands
        yield return ("hand.wave", h => Hands(h, ("Actor", Pal.Address), ("Zone", Zone("Hand"))));
        yield return ("hand.self", h => Hands(h, ("Actor", Me.Address), ("Zone", Zone("Breasts")), ("ElbowTwist", 24.6f)));
        yield return ("hand.goal", h => Hands(h, ("Actor", Pal.Address), ("Zone", Zone("Hair")), ("GripT", .333f), ("HairLock", "j_ex_h0101_ke_b"), ("ElbowGoal", -35f)));
        yield return ("hand.slap", h => Hands(h, ("Actor", Pal.Address), ("Zone", Zone("Butt")), ("SlapId", 7), ("SlapGroup", true)));
        yield return ("hand.tail", h => Hands(h, ("Actor", Pal.Address), ("Zone", Zone("Tail")), ("GripT", .5f), ("TailDrag", true)));
        yield return ("hand.stroke", h => Hands(h, ("Actor", Pal.Address), ("Zone", Zone("Penis")), ("HasChain", true), ("GripT", .41f), ("GripFrom", 2), ("Stroking", true), ("StrokeSpeed", 72.4f),
            ("StrokeAmount", .8f), ("StrokePhase", 9.0), ("ThumbToBase", true), ("StrokeThick", .011f), ("StrokeNudge", new Vector2(.01f, -.02f)), ("PatMode", 1), ("PatTurn", new Vector3(4.4f, -8, 12))));
        yield return ("hand.finger", h => Hands(h, ("Actor", Pal.Address), ("Zone", Zone("Penis")), ("Stroking", true), ("StrokeSpeed", 60f), ("StrokeAmount", .5f), ("Finger", true), ("FingerWhich", 1), ("FingerHigh", .015f)));
        yield return ("hand.skin", h => Hands(h, ("Actor", Pal.Address), ("Zone", Zone("Skin"))));
        yield return ("hand.told", h => {
            Hands(h, ("Actor", Pal.Address), ("Zone", Zone("Breasts")), ("Told", Told("ToldArm")), ("Meet", new Vector3(.1f, .2f, -.05f)), ("Grasp", true), ("GraspTold", Told("ToldGrasp")));
            var arms = h.Get("arms|armTrunk");
            if((arms != null && Headless.Field(arms.GetType(), "armTrunk") is { } its ? its.GetValue(arms) : arms) is { } trunk && Headless.Field(trunk.GetType(), "To") is { } to) to.SetValue(trunk, Activator.CreateInstance(to.FieldType, 6f, -12f, 3f));
        });
        // ---- leashes, and going along with someone
        yield return ("leash", h => {
            var first = Headless.New("LeashLine", ("Actor", Pal.Address), ("Side", 1), ("Slot", 0), ("CuffFront", true), ("Length", .6f), ("Crotch", true), ("NippleOut", .01f), ("NippleRest", new Vector3(.08f, 1.2f, .11f)));
            var second = Headless.New("LeashLine", ("Actor", Other.Address), ("Side", 0), ("Slot", 1), ("Balloon", true), ("SpotRest", new Vector3(0, 1.31f, .07f)), ("SpotOut", .02f));
            h.Put("leashLines|leashes.leashLines", first, second);
            (h["LeashMode"], h["LeashClearance"], h["LeashChainScale"], h["LeashSize"]) = (2, .12f, 1.4f, 1.3f);
            (h["leashCarry|leashes.leashCarry"], h["yankCount|leashYanks.yankCount"], h["yankTo|leashYanks.yankTo"]) = (true, 3, Pal.Address);
        });
        yield return ("follow", h => (h["followingPair|following.followingPair"], h["followedOwner|following.followedOwner"], h["claimCount|leading.claimCount"], h["letGoCount|letGo.Count"]) = (true, Pal.Address, 4, 9));
        yield return ("lead", h => h.Put("led|leading.led", Pal.Address, Headless.New("LedOne")));
        yield return ("carry", h => h.Put("carries|carrying.carries", Headless.New("CarryOne", ("To", Ident(Pal)), ("Kind", 2), ("Slot", 1), ("Fit", Headless.New("CarryFit", ("Kind", 2), ("Near", true), ("Nudge", new Vector3(.1f, 0, -.05f)), ("Turn", new Vector3(5, -10, 2.5f))))), Headless.New("CarryOne", ("To", Ident(Other)), ("Kind", 12))));
        // ---- asked, agreed, refused
        yield return ("consent", h => {
            var later = DateTime.UtcNow.AddHours(1);
            foreach(var denied in new[] { "handsDenied", "leashDenied", "kissDenied", "remoteToyDenied", "fightDenied" }) h.Put(denied, OtherUid, later);
            h.Put("handsUnticked", OtherUid, DateTime.UtcNow);
            (h["holdHandsDown|holdHandsKey.holdHandsDown"], h["holdHandsWith|holdHandsKey.holdHandsWith"]) = (true, Pal.Address);
            h["SyncPairs"] = new[] { Headless.New("SyncPair", ("Uid", PalUid), ("HandsOk", true)) };
            h.Put("syncPeers", PalUid, Headless.New("PeerInfo", ("Online", true), ("Ident", Ident(Pal)), ("Zone", "0:0")));
            h["lastHere"] = "here";
        });
        // (a pair asking for it all at once: taken, and turned away)
        yield return ("asked.yes", h => { Every(h, f => f.FieldType == typeof(bool), _ => true); Hear(h, PalUid, Asks); });
        yield return ("asked.no", h => {
            Hear(h, PalUid, Asks);
            foreach(var denied in new[] { "carryDenied", "kissDenied", "remoteToyDenied", "dpsDenied" }) h.Put(denied, PalUid, DateTime.UtcNow.AddHours(1));
        });
        // (two of theirs, one said yes to: which, on its own. The other way of being carried, and their tail in hand: so too)
        yield return ("asked.some", h => {
            var me = Ident(Me);
            Hear(h, PalUid, $"{{\"v\":1,\"h\":[],\"dp\":[\"{me}\",0,0],\"dpm\":[[\"{me}\",0,0],[\"{me}\",2,0]],\"cys\":[[\"{me}\",14,0]]}}");
            foreach(var once in new[] { "dpsOnce", "carryOnce" }) h.Put(once, PalUid);
            h.Put("dpsOnceFor", (object)new object[] { PalUid, 0, false });
        });
        yield return ("asked.tail", h => {
            var remote = ((IDictionary)h.Get("remotes")!)[PalUid]!;
            Headless.HandItems(remote).SetValue(Headless.New("HandHold", ("Side", 0), ("Actor", Me.Address), ("Zone", Zone("Tail")), ("TailDrag", true)), 0);
            h.Put("tailDragOnce", PalUid);
        });
        // (theirs where somebody else is already: one of a pair's two, and all of the other's)
        yield return ("asked.away", h => {
            var me = Ident(Me);
            Hear(h, PalUid, $"{{\"v\":1,\"h\":[],\"dp\":[\"{me}\",0,0],\"dpm\":[[\"{me}\",0,0],[\"{me}\",2,0]]}}");
            Hear(h, OtherUid, $"{{\"v\":1,\"h\":[],\"dp\":[\"{me}\",1,0],\"dpm\":[[\"{me}\",1,0]]}}");
            h.Put("dpsOnce", PalUid, OtherUid);
            h.Put("dpsOnceFor", (object)new object[] { PalUid, 2, false });
            h.Put("dpsHeld|dps.dpsHeld", 0, Other.Address, 1, Pal.Address);
        });
        // (on a leash of theirs: that yes is no yes to a balloon tied to you)
        yield return ("asked.leash", h => {
            var me = Ident(Me);
            Hear(h, PalUid, $"{{\"v\":1,\"h\":[],\"ll\":[{{\"to\":\"{me}\",\"s\":1,\"n\":0}}]}}");
            Hear(h, OtherUid, $"{{\"v\":1,\"h\":[],\"ll\":[{{\"to\":\"{me}\",\"s\":0,\"n\":0,\"bl\":1}}]}}");
            h.Put("leashOnce", PalUid, OtherUid);
        });
        // (older versions read lk. lx says which of that holder's lines aren't agreed to, by hand and slot)
        yield return ("asked.leashes", MixedLeashes);
        yield return ("undress.no", h => h.Put("undressDenied", OtherUid, DateTime.UtcNow.AddHours(1)));
        yield return ("kiss", h => (h["kissControls.myLips.Spot|myLips.Spot|kissMine"], h["kissControls.myLips.Tilt|myLips.Tilt|kissTilt"], h["KissSounds"], h["KissCrouch"]) = (new object[] { Pal.Address, 1234 }, new Vector2(11.6f, -7.2f), 2, false));
        yield return ("hug", h => h["hugging.hugOn|hugOn"] = Pal.Address);
        yield return ("undress", h => (h["undressCount"], h["undressTo"], h["undressSlot"]) = (2, Ident(Pal), 4));
        yield return ("holdhands", h => {
            (h["holdPoses.holdPoseStep|holdPoseStep"], h["holdPoses.holdPoseAt|holdPoseAt"], h["holdNudgeAt|leading.holdNudgeAt"]) = (3, 1700000000.125, 1700000100.5);
            (h["handInHand.holdChainTo|holdChainTo"], h["handInHand.holdChainCount|holdChainCount"], h["handInHand.holdChainUntil|holdChainUntil"]) = (Ident(Other), 5, DateTime.UtcNow.AddMinutes(5));
            h.Put("holdPoses.myHoldPoses|myHoldPoses", Pal.Address, new object[] { 2, 1700000050.25 });
        });
        // ---- signs, faces, the body's own
        yield return ("sign", h => {
            h["characterSign"] = Headless.New("SignChoice", ("Kind", 2), ("Sides", 3), ("Animate", false), ("Height", 1.5f), ("Width", -2f), ("Reach", 3.25f), ("Tilt", 10f), ("Face", true), ("Tongue", true));
            h.Put("grabbing.freeSwing|freeSwing", .5f, -.25f);
        });
        yield return ("sign.point", h => h["characterSign"] = Headless.New("SignChoice", ("Kind", Enum.Parse(Headless.Kind("Gesture")!, "Point")), ("Sides", 1)));
        yield return ("duo", h => h["duoState|pairEmotes.duoState"] = Headless.New("DuoState", ("Peer", PalUid), ("Token", 4711), ("Kind", 2), ("Stage", 2), ("At", 1700000000123L), ("Play", 1), ("Face", true)));
        yield return ("crouch", h => { h["crouching.yours|crouchLevel"] = .6f; h["GrabCrouchOn"] = true; });
        yield return ("legs", h => h.Put("legPoses", Headless.New("LegPose", ("Foot", new Vector3(.1f, .05f, -.2f)), ("Yaw", 12f), ("Pitch", -6f), ("Knee", .4f)), Headless.New("LegPose", ("Foot", new Vector3(0, 0, .3f)))));
        yield return ("tipsy", h => {
            var tipsy = h.Get("tipsiness.mine|tipsy")!;
            Headless.Set(tipsy, "past", .25f);
            Headless.Set(tipsy, "lungs", .5f);
            h["tipsiness.seed|tipsySeed"] = 4242;
        });
        yield return ("caffeine", h => Headless.Set(h.Get("tipsiness.caffeine|caffeine")!, "blood", 400f));
        yield return ("passedout", h => Headless.Set(h.Its("passedOut"), "mine|outMine", Headless.New("OutBody", ("Stage", 2), ("Way", 1), ("Mirror", true), ("Shift", new Vector2(0, .25f)))));
        for(var sign = 1; sign <= 8; sign += 4) { var n = sign; yield return ("phone.sign" + n, h => (h["phoneUse"], h["phoneCam"], h["mySign"], h["heldFaces.myFace|myFace"], h["heldFaces.myFacePlays|myFacePlays"]) = ("Mine", 0, n, 604, 2)); }
        yield return ("phone.selfie", h => { (h["phoneUse"], h["phoneCam"], h["PhoneSize"], h["PhoneRightHand"]) = ("Mine", 0, 1.2f, true); Nudge(h.Settings, "PhoneSeen"); });
        yield return ("phone.stick", h => (h["phoneUse"], h["phoneCam"], h["PhoneStick"], h["PhoneFlipCamera"], h["myPhoneFaces"]) = ("Mine", 0, true, true, new Vector3(0, .1f, -1)));
        yield return ("phone.film", h => (h["phoneUse"], h["phoneCam"]) = ("Mine", 1));
        yield return ("phone.me", h => { (h["phoneUse"], h["phoneCam"]) = ("Mine", 2); Nudge(h.Settings, "PhoneMe"); });
        yield return ("phone.remote", h => (h["phoneUse"], h["phoneCam"]) = ("Remote", 2));
        yield return ("fight", h => {
            var me = h.Get("fightMe")!;
            foreach(var (name, value) in new (string, object)[] { ("Hp", 61), ("AttackKind", 2), ("Block", true), ("Down", true), ("DownPose", 1), ("DownMirror", true) }) Headless.Set(me, name, value);
            (h["fightOn"], h["fightAttackCount"], h["fightStrikeCount"], h["fightStrikeKind"], h["fightStrikeCrit"]) = (true, 6, 5, 3, true);
            (h["fightHitCount"], h["fightLastHit"], h["fightLastHitFlags"], h["fightStaggerUntil"]) = (3, 12, 1, 1e9);
            (h["fightInviteTo"], h["fightInviteCount"], h["fightInviteAt"]) = (Ident(Other), 8, 1e9);
            h.Put("fightInvited", Ident(Other), 1.0);
            h.Put("fightStrikeOn", Ident(Pal));
        });
        // ---- DPS and all that goes with it
        yield return ("dps", h => {
            h.Put("myDps|dps.myDps", Headless.New("MyDps", ("To", Ident(Pal)), ("Hole", 1), ("Bottom", true)), Headless.New("MyDps", ("To", Ident(Other)), ("Hole", 2), ("Anal", true)));
            h["DpsHoles"] = new[] { Spot(1), Headless.New("DpsHole"), Spot(3) };
            Headless.Set(h.Its("dpsSpeeds"), "seq|dpsSpeedSeq", 3);
            (h["DpsSpeed"], h["rateWishText|dpsRates.rateWishText"]) = (1.6f, $",\"rw\":[[\"{Ident(Pal)}\",1,1.25,2]]");
        });
        yield return ("climax", h => {
            (h["climaxSyncCount"], h["climaxStartCount"], h["climaxStartInside"], h["climaxAimCount|cumAim.climaxAimCount"], h["cleanSyncCount"], h["receiverStartCount"]) = (3, 4, true, 4, 2, 5);
            (h["climaxAimSentAt|cumAim.climaxAimSentAt"], h["climaxAimSentLocal|cumAim.climaxAimSentLocal"], h["climaxAimSentOn|cumAim.climaxAimSentOn"]) = (new Vector3(101.5f, 6.25f, 79), new Vector3(.1f, .2222f, .3f), 0x1002u);
            (h["floodSentCount|flood.floodSentCount"], h["floodSentHole|flood.floodSentHole"], h["floodSentExtreme|flood.floodSentExtreme"], h["holeDripCount|drips.holeDripCount"], h["holeDripHole|drips.holeDripHole"], h["holeDripStringy|drips.holeDripStringy"]) = (2, 1, true, 3, 1, true);
            (h["squirtSent|jets.squirtSent"], h["milkSent|jets.milkSent"], h["puddleState|puddles.puddleState"], h["soloSeqCount"]) = (4, 6, ",\"pdl\":[1,2]", 2);
            h["milkHands|milkKey.milkHands"] = new object[] { new object[] { Pal.Address, 3 } };
            (h["grabTitsOf|grabTits.grabTitsOf"], h["grabTitsClimaxCount|grabTits.grabTitsClimaxCount"]) = (Pal.Address, 2);
            h.Put("cumGroup.added", Ident(Pal));
            Headless.Set(h.Get("soloMine")!, "At", ((System.Diagnostics.Stopwatch)h.Get("clock")!).Elapsed.TotalSeconds);
        });
        yield return ("soft", h => (h["penisSoftSent"], h["penisHeldSoft"], h["penisHardCount"], h["PenisRests"]) = (2, 1, 3, true));
        yield return ("kept", h => (h["keptSyncMine|keptFluidSync.keptSyncMine"], h["keptSyncAsk|keptFluidSync.keptSyncAsk"]) = (Headless.New("KeptSyncOut", ("Version", 12), ("Race", 201), ("EyeLeft", 40), ("Pages", new[] { "AAEC" }), ("Looks", new[] { new[] { "invented" } })), 7));
        yield return ("cage", h => h["Cages"] = new[] { Headless.New("CageSetup", ("Id", "testcage"), ("Name", "Invented"), ("Pitch", 33f)) });
        yield return ("toys", h => {
            h["remoteSession"] = Headless.New("RemoteSession", ("To", Ident(Pal)), ("Target", Pal.Address));
            (h["remotePattern"], h["remoteSpeed"], h["remoteMaster"], h["remoteBurst"]) = (3, 1.5f, .7f, true);
            var gear = Enumerable.Range(0, 4).Select(i => Headless.New("RemoteToyGear", ("On", i < 2), ("Size", 1.1f), ("Offset", new Vector3(0, i * .01f, 0)), ("Spin", i * 15f))).ToArray();
            h["RemoteToys"] = gear;
            h.Put("remoteToySides", PalUid, Headless.New("RemoteToySide", ("To", Ident(Me))));
            h.Put("remoteToyDenied", PalUid, DateTime.UtcNow.AddHours(1));
        });
        yield return ("toybox", h => {
            h.Put("toybox.toyInHand|toyInHand", 0, 1);
            h["toybox.toyAskSent|toyAskSent"] = Ident(Pal);
            var edit = Headless.New("SignEditData", ("Move", new Vector3(.01f, 0, -.02f)), ("Turn", Quaternion.Identity), ("Elbow", Vector3.Zero), ("Swing", .3f));
            h["toybox.toyboxNow|toyboxNow"] = new object[] { new object?[] { Me.Address, true, Headless.New("ToyHeld", ("Kind", 1), ("Side", 1), ("Color", new Vector3(.8f, .2f, .4f)), ("Motion", true), ("Pattern", 2), ("Vibe", .5f), ("Edit", edit)) } };
            h["toyPosing.myToyPick|myToyPick"] = new object[] { new object[] { 0, -1, 1, Vector3.Zero, Vector3.Zero }, new object[] { Pal.Address, 1, 1, new Vector3(.1f, 1, 0), Vector3.UnitZ } };
        });
        yield return ("anim", h => {
            (h["animPluginAt|animationSync.animPluginAt"], h["animMine|animationSync.animMine"]) = (Environment.TickCount64, Headless.New("AnimTold", ("To", new[] { PalUid }), ("Token", 77), ("Title", "Invented dance"), ("Data", "{}")));
            h["animMineText|animationSync.animMineText"] = $"[[\"{PalUid}\"],77,\"Invented dance\",\"{{}}\"]";
            h.Put("animNo|animationSync.animNo", new object[] { OtherUid, 78 }, 1L);
        });
        yield return ("props", h => {
            Ready(h);
            Props(h, (0, "rp_wine"), (1, "rp_cigarette"), (-1, "rp_bottle"));
        });
        yield return ("props.many", h => { Ready(h); Props(h, [.. Enumerable.Range(0, 10).Select(i => (-1, i % 2 == 0 ? "rp_martini" : "rp_wine"))]); });   // (every other one was a rose till 0.1.1885: gone since)
        yield return ("props.newer", h => { Ready(h); Props(h, (0, "rp_burger"), (1, "rp_dumbbell"), (-1, "rp_basketball")); });
        yield return ("props.shared", h => {
            h["rpShareSay|propSharing.rpShareSay"] = new object[] { "invented1", 2, 3, 1e9 };
            Headless.Set(((IDictionary)h.Get("remotes")!)[PalUid]!, "RpMissesFrom", Environment.TickCount64);
        });
        yield return ("props.toomuch", h => { Ready(h); Props(h, (0, "rp_wine")); (h["animPluginAt|animationSync.animPluginAt"], h["animMine|animationSync.animMine"], h["animMineText|animationSync.animMineText"]) = (Environment.TickCount64, Headless.New("AnimTold", ("To", new[] { PalUid })), $"[[\"{PalUid}\"],77,\"Invented\",\"{new string('x', 6700)}\"]"); });
        yield return ("faces", h => {
            foreach(var on in new[] { "FacesOn", "FaceDrool", "IdleFaceDrool", "FaceGiverTongue" }) h[on] = true;
            (h["FaceTongue"], h["FaceTongueLift"], h["FaceTongueSide"], h["FaceStyle"], h["FaceGiverStyle"], h["IdleFace"], h["IdleFaceTongueSide"], h["IdleFaceInEmotes"]) = (false, 6f, -5f, 1, 2, 1, 7f, false);
        });
        // ---- the settings, each kind of them moved
        yield return ("settings.on", h => Every(h, f => f.FieldType == typeof(bool), _ => true));
        yield return ("settings.off", h => Every(h, f => f.FieldType == typeof(bool), _ => false));
        yield return ("settings.more", h => {
            Every(h, f => f.FieldType == typeof(float), v => (float)v! * 1.25f + .1f);
            Every(h, f => f.FieldType == typeof(Vector3), v => (Vector3)v! + new Vector3(.01f, .02f, .03f));
            Every(h, f => f.FieldType == typeof(float[]), v => v is float[] all ? Array.ConvertAll(all, one => one * 1.25f + .1f) : null);
            Every(h, f => f.FieldType == typeof(int[]), v => v is int[] all ? Array.ConvertAll(all, one => one + 1) : null);
            Every(h, f => f.FieldType == typeof(int) && f.Name != "Version", v => (int)v! + 1);
            foreach(var on in new[] { "FacesOn", "FaceDrool", "LipsOffsetSet", "KnotOn", "MoanOn", "IdleFaceDrool" }) h[on] = true;
            (h["IdleFaceLinked"], h["DangleParts"], h["DangleNoLeft"], h["DangleNoRight"]) = (false, 0xffff, 0xffff, 0xffff);
        });
    }

    /// <summary>Someone who wants you for everything.</summary>
    private static string Asks { get { var me = Ident(Me); return $"{{\"v\":1,\"h\":[],\"dp\":[\"{me}\",0,0],\"dpm\":[[\"{me}\",0,0]],\"cys\":[[\"{me}\",0,0]],\"ks\":[\"{me}\",5],\"rtr\":[\"{me}\",0,1,0.5,0.5,0.5,0.5,0]}}"; } }

    public static void Ready(Headless h) {
        for(var until = Environment.TickCount64 + 20_000; !(bool)h.Call("RpReady|propPack.Ready")! && Environment.TickCount64 < until;) System.Threading.Thread.Sleep(20);
    }
    public static void Props(Headless h, params (int Side, string Type)[] each) {
        foreach(var (side, type) in each) Equip(h, side, type);
        // (what they're called is made up anew each time)
        var n = 0;
        foreach(var item in ((IDictionary)h.Get("rpItems|props.items")!).Values) { Headless.Set(item, "Key", "invented" + ++n); Headless.Set(item, "Host", 4711); }
    }
    /// <summary>(As Props.Equip does, but for the model: nobody's body is there to hold it.)</summary>
    private static void Equip(Headless h, int side, string type) {
        var scene = h.Call("RpSceneNow|props.SceneNow")!;
        var actors = (IDictionary)Headless.Field(scene.GetType(), "actors")!.GetValue(scene)!;
        actors[(long)Me.Address] = Activator.CreateInstance(actors.GetType().GetGenericArguments()[1]);
        object?[] args = side < 0 ? [(long)Me.Address, type, .75f, 1f] : [(long)Me.Address, h.Call("RpHand|props.RpHand", side), type, .75f, 1f];
        var prop = scene.GetType().GetMethod(side < 0 ? "Arrive" : "Equip")!.Invoke(scene, args)!;
        var items = (IDictionary)h.Get("rpItems|props.items")!;
        items[prop.GetType().GetProperty("Id")!.GetValue(prop)!] = Headless.New("RpItem", ("P", prop));
    }

    /// <summary>Your hands on a pair's.</summary>
    public static void Wave(Headless h) => Hands(h, ("Actor", Pal.Address), ("Zone", Zone("Hand")));
    private static void Hands(Headless h, params (string, object?)[] fields) {
        var here = fields.Where(f => Headless.HasHandField(f.Item1)).ToArray();   // (upstream's has no told arm)
        h.Put(Headless.OwnHands, Headless.New("HandHold", [("Side", 0), .. here]), Headless.New("HandHold", ("Side", 1), ("Actor", Other.Address), ("Zone", Zone("Hand"))));
    }
    private static object? Told(string type) => Headless.Kind(type) is not { } of ? null
        : of.GetConstructors(Headless.Any).First(c => !c.IsStatic && c.GetParameters() is [{ ParameterType: var p }] && p == typeof(float[])).Invoke([Enumerable.Range(0, 23).Select(i => type == "ToldArm" && i == 9 || type == "ToldGrasp" && i is 5 or 19 ? 1 : type == "ToldArm" ? i is >= 6 and < 9 ? 0 : i / 32f : i is >= 16 and < 19 ? 0 : i / 200f).ToArray()]);
    private static object Spot(int n) => Headless.New("DpsHole", ("Set", true), ("At", new Vector3(n, 90, 2)), ("Way", Vector3.UnitZ), ("InOut", .5f), ("Tilt", 3f), ("Turn", -4f), ("Inside", new Vector3(0, 1, n)), ("MidAlong", .5f), ("Mid", Vector3.UnitY), ("StartBy", new Vector3(0, n * .5f, 0)));
    private static void Every(Headless h, Func<FieldInfo, bool> which, Func<object?, object?> to) { foreach(var f in Headless.SettingsType.GetFields().Where(f => !f.IsStatic && !f.IsLiteral && which(f))) h.Setting(f.Name, to(f.GetValue(h.Settings))); }
    private static void Nudge(object settings, string pose) {
        var it = Headless.Field(Headless.SettingsType, pose)!.GetValue(settings)!;
        var n = 0;
        foreach(var f in it.GetType().GetFields().Where(f => f.FieldType == typeof(float))) f.SetValue(it, (float)f.GetValue(it)! + ++n * .01f);
    }
    /// <summary>The first zone of a kind, by its number.</summary>
    internal static int Zone(string kind) {
        var all = (Array)Headless.Field(Headless.Dll.GetType("GrabbySlappy.ZoneDef")!, "All")!.GetValue(null)!;
        for(var i = 0; i < all.Length; i++) if(all.GetValue(i)!.GetType().GetProperty("Kind")!.GetValue(all.GetValue(i))!.ToString() == kind) return i;
        throw new InvalidOperationException($"no zone {kind}");
    }
    private static string Ident(IPlayerCharacter who) => (string)(Headless.Kind("SyncCodes") ?? Headless.PluginType).GetMethod("CharacterIdent", Headless.Any)!.Invoke(null, [who.Name.TextValue, 0u])!;

    internal static void MixedLeashes(Headless h) {
        var me = Ident(Me);
        Hear(h, PalUid, $$"""{"v":1,"h":[],"ll":[{"to":"{{me}}","s":0,"n":0},{"to":"{{me}}","s":0,"n":1,"cr":1},{"to":"{{me}}","s":1,"n":0,"bl":1}]}""");
        h.Put("leashOnce", PalUid);
    }

    /// <summary>You and two pairs around, everything else as on a first start.</summary>
    public static Headless Start() {
        Headless.Around(Me, Pal, Other);
        var h = Headless.Start();
        foreach(var (uid, who) in new[] { (PalUid, Pal), (OtherUid, Other) }) {
            Hear(h, uid, "{\"v\":1,\"h\":[]}");
            var remote = ((IDictionary)h.Get("remotes")!)[uid]!;
            Headless.Set(remote, "Owner", who.Address);
        }
        (h["syncSession"], h["fightInviteCount"], h["tipsiness.seed|tipsySeed"]) = (31337, 1, 1);
        if(!Headless.Older) h["listed"] = (Func<nint, bool>)(_ => false);   // (no game here: nobody's on your blacklist)
        return h;
    }

    public static void CarryConsent(Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        var data = Headless.Kind("CarryData")!;
        var kinds = ((Array)data.GetField("Poses", Headless.Any)!.GetValue(null)!).Length;
        var upsideDown = (int)data.GetField("UpsideDown", Headless.Any)!.GetRawConstantValue()!;
        var carry = Headless.Kind("CarryPoser+ActiveCarry")!;
        var active = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(carry))!;
        var mine = Ident(Me);
        var theirs = Ident(Pal);
        for(var kind = 0; kind < kinds; kind++) {
            var h = Start();
            var pair = Headless.New("SyncPair", ("Uid", PalUid));
            h["SyncPairs"] = new[] { pair };
            h["ConsentNotifications"] = Enum.Parse(Headless.SettingsType.GetNestedType("ConsentDisplay")!, "DalamudToast");
            h["ConsentSound"] = 0;
            var remotes = (IDictionary)h.Get("remotes")!;
            void HearCarry(object state, string uid = PalUid) => h.Call("carrying.ReceiveCarry", remotes[uid], JsonSerializer.SerializeToElement(state));
            void Ask(string whom) => HearCarry(new { cys = new[] { new object[] { whom, kind, 0 } } });
            void Frame(string step, int? expected = null) {
                active.Clear();
                h.Call("carrying.FindMyCarries", Me.Address, mine, false, 0d, active);
                var requests = h.Call("carrying.FindPairCarries", Me.Address, mine, false, active);
                h.Call("carrying.CarryAnswers", Me.Address, mine, requests, "");
                if(active.Count != (expected.HasValue ? 1 : 0) || active.Count == 1 && !Equals(carry.GetProperty("Kind")!.GetValue(active[0]), expected))
                    wrong.Add($"carry {kind}, {step}: expected {expected?.ToString() ?? "none"}, got {string.Join(", ", active.Cast<object>())}");
            }
            void Answer(string choice, int? before = null) {
                Frame($"asked before {choice}", before);
                if(((IDictionary)h.Get("consentToasts")!)["carry"] is not { } toast || !Equals(h.Get("carryAsking"), PalUid)) {
                    wrong.Add($"carry {kind}: no question for {choice}");
                    return;
                }
                Headless.Set(toast, "choice", Enum.Parse(Headless.Kind("ConsentChoice")!, choice));
                Frame(choice, before);   // (the answer goes for the next frame)
                h.Call("CloseConsentToasts", true);
                h.Put("consentLine");   // (let the next question through without waiting)
            }

            void Replies(string uid, string from) {
                Frame($"{uid} hasn't answered");
                HearCarry(new { cyk = new[] { from }, cyd = new[] { from } }, uid);
                Frame($"{uid} agreed to tail only");
                if(kind == upsideDown) {
                    HearCarry(new { cyk = new[] { from }, cyb = new[] { from } }, uid);
                    Frame($"{uid} agreed to bridal only", 0);
                }
                HearCarry(new { cyk = new[] { from } }, uid);
                Frame($"{uid} said yes", kind);
                HearCarry(new { cyn = new[] { from } }, uid);
                Frame($"{uid} said no");
            }

            Headless.Set(h.Call("carrying.CarryStart", Pal.Address, theirs, 0)!, "Kind", kind);
            if(!Equals(h.Call("carrying.CarryState"), $",\"cys\":[[\"{theirs}\",{kind},0]]")) wrong.Add($"carry {kind}: wrong request");
            Replies(PalUid, mine);
            if(h.Call("carrying.CarryInvolves", Pal.Address) is true) wrong.Add($"carry {kind}: still asking after no");

            h.Put("byIdent", Ident(Other), Other.Address);
            Ask(Ident(Other));
            Replies(OtherUid, theirs);   // (between two others: their yes counts just the same)

            Ask(mine);
            Answer("Deny");
            Frame("refused");
            if(!Equals(h.Get("carryAsking"), "")) wrong.Add($"carry {kind}: asked again after no");
            h.Put("carryDenied");
            Answer("Always");
            Frame("allowed", kind == upsideDown ? 0 : kind);
            if(!Equals(Headless.Field(pair.GetType(), "CarryOk")!.GetValue(pair), true)) wrong.Add($"carry {kind}: always forgotten");
            if(kind == upsideDown) {
                Answer("Deny", 0);
                Frame("refused upside down", 0);
                h.Put("lewdDenied");
            }
            Headless.Set(pair, "CarryOk", false);
            Answer("Once");
            if(kind == upsideDown) Answer("Once", 0);
            Frame("allowed once", kind);
            HearCarry(new { cys = Array.Empty<object>() });
            h.Put("onceAt", ('c', PalUid), -10d, ('l', PalUid), -10d);
            h.Call("UpdateLeashConsent");   // (the extra yes for upside down expires here)
            Frame("put down");
            Ask(mine);
            Answer("Once");
            if(kind == upsideDown) Answer("Once", 0);
            Frame("asked again", kind);
            h.Call("remoteStates.Drop|DropRemote", PalUid);
            Frame("gone");
            if(h.Call("CarryAccepted", PalUid) is true) wrong.Add($"carry {kind}: once kept after they left");
        }
        check("both sides have to agree to a carry", wrong, $"{kinds} kinds");
    }

    /// <summary>What's said in each case, whole.</summary>
    public static SortedDictionary<string, string> Out() {
        var said = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach(var (name, put) in Cases()) {
            var h = Start();
            try {
                put(h);
                var text = Sent(h);
                Writers.Heard(h);
                using var message = JsonDocument.Parse(text);
                // (moments, by their clocks: that they're there)
                said[name] = Regex.Replace(message.RootElement.GetProperty("d").GetRawText(), "\"(pht|duoSent|animSent)\":[\\d.]+", "\"$1\":1");
                said[name] = Regex.Replace(said[name], "(\"rpo\":\\[\\d+,\\d+,\\d,)[\\d.]+", "${1}1");
            } catch(Exception ex) { said[name] = "! " + (ex.InnerException ?? ex).Message.Split('\n')[0].Trim(); }
        }
        Headless.Around(Me, Pal, Other);
        var talks = Start();
        talks["SyncPairs"] = new[] { Headless.New("SyncPair", ("Uid", PalUid)), Headless.New("SyncPair", ("Uid", OtherUid), ("Paused", true)) };
        said["message.pairs"] = Sent(talks, "SendPairs");
        said["message.here"] = (string)talks.Call("HereMessage")!;
        (talks["AutoPair"], talks["autoHandledFound"]) = (true, new HashSet<nint> { Pal.Address, Other.Address });
        said["message.auto"] = Sent(talks, "UpdateAutoPairs");
        return said;
    }

    /// <summary>What's put in the way to the server by that (null: your state).</summary>
    public static string Sent(Headless h, string? by = null) {
        (h["sync"], h["syncUid"]) = (Headless.New("SyncClient"), "TESTASELF4");
        if(by != null) h.Call(by);
        else if(h.Its("serverLink").GetType().GetMethod("SendState", Headless.Any) != null) h.Call("serverLink.SendState", h.Get(Headless.OwnHands));
        else h.Call("SendHands");
        return string.Join('\n', (IEnumerable<string>)Headless.Field(h.Get("sync")!.GetType(), "outbox")!.GetValue(h.Get("sync"))!);
    }

    // ---- theirs

    public static void Hear(Headless h, string uid, string state) {
        using var message = JsonDocument.Parse("{\"t\":\"state\",\"d\":" + state + "}");
        h.Call("ReceiveState", uid, (nint)0, message.RootElement);
    }

    /// <summary>What a pair is taken to be doing after saying that - what's not as if they'd said nothing.</summary>
    private static Dictionary<string, string> Heard(Headless h, string state) {
        var remotes = (IDictionary)h.Get("remotes")!;
        var pages = h.Get("keptFluidSync.keptSyncIn") as IDictionary;
        // (what's kept of them elsewhere, by their code)
        var kept = Headless.PluginType.GetFields(Headless.Any).Where(f => !f.IsStatic && f.FieldType.IsGenericType && f.FieldType.GetGenericArguments() is [var key, _] && key == typeof(string) && f.Name != "remotes")
            .Select(f => (f.Name, Of: f.GetValue(h.Plugin) as IDictionary)).Where(f => f.Of != null).ToList();
        if(h.Its("toyRemote") != h.Plugin) kept.Add(("remoteToySides", (IDictionary)h.Get("remoteToySides")!));
        // (still Plugin.pairSessions in the recordings)
        if(h.Its("serverLink") != h.Plugin) kept.Add(("pairSessions", (IDictionary)h.Get("pairSessions")!));
        remotes.Remove(PalUid);
        pages?.Remove(PalUid);
        foreach(var (_, of) in kept) of!.Remove(PalUid);
        Hear(h, PalUid, state);
        var remote = remotes[PalUid];
        var heard = new Dictionary<string, string>();
        if(remote == null) { heard["nothing taken"] = "true"; return heard; }
        foreach(var f in Show.Fields(remote.GetType(), false)) Show.Leaves(Show.Name(f), f.GetValue(remote), heard);
        // (keep the names and depth in the recordings from before the split)
        foreach(var part in Headless.PairParts(remote.GetType())) {
            var on = part.GetValue(remote);
            foreach(var f in Show.Fields(part.FieldType, true)) Show.Leaves(Show.Name(f), f.GetValue(on), heard);
        }
        if(pages != null) Show.Leaves("KeptIn", pages[PalUid], heard);
        foreach(var (name, of) in kept) Show.Leaves("Plugin." + name, of![PalUid], heard);
        return heard;
    }

    /// <summary>What's other in the second.</summary>
    private static IEnumerable<(string Field, string Value)> Changed(Dictionary<string, string> from, Dictionary<string, string> to) => to.Where(f => from.GetValueOrDefault(f.Key) != f.Value).Select(f => (f.Key, f.Value))
        .Concat(to.ContainsKey("nothing taken") ? [] : from.Keys.Where(f => !to.Keys.Any(t => t.StartsWith(f) || f.StartsWith(t))).Select(f => (f, "gone")));

    private static readonly string[] Broken = ["null", "true", "-7", "1e30", "\"x\"", "\"\"", "[]", "{}", "[null,{},\"x\",[],true]", "[\"x\",\"y\"]", "[-1e30,1e30,-1e30]", "{\"to\":5}", "\"" + new string('x', 100_000) + "\""];

    /// <summary>What this plugin makes of states said by the one being compared with (today's of an older one's), of what's written down in
    /// states.txt, of each word with something in it that nobody says - and of what the server sends.</summary>
    public static SortedDictionary<string, string> In(IReadOnlyDictionary<string, string> said, params string[] others) {
        var made = new SortedDictionary<string, string>(StringComparer.Ordinal);
        Headless.Around(Me, Pal, Other);
        var h = Headless.Start();
        h["syncUid"] = "TESTASELF4";
        var none = Heard(h, Plain);
        var usual = Heard(h, said["nothing"]);
        var states = said.Where(s => !s.Key.StartsWith("message.") && s.Value.StartsWith('{')).Select(s => (Name: s.Key, State: s.Value)).Concat(
            others.SelectMany(File.ReadAllLines).Where(l => l.Contains(" = ")).Select(l => (Name: "other." + l[..l.IndexOf(" = ")], State: l[(l.IndexOf(" = ") + 3)..]))).ToArray();
        foreach(var (name, state) in states) Changes(name, name == "nothing" || name.StartsWith("other.") ? none : usual, state);
        // (each word on its own, as one of them has it, then with one thing in it wrong)
        var words = new SortedDictionary<string, JsonNode>(StringComparer.Ordinal);
        var holds = new SortedDictionary<string, JsonNode>(StringComparer.Ordinal);
        foreach(var (_, state) in states) foreach(var (word, value) in JsonNode.Parse(state)!.AsObject()) {
            if(word is "h" or "v" || value == null) continue;
            if(!words.TryGetValue(word, out var had) || had.ToJsonString().Length < value.ToJsonString().Length) words[word] = value;
        }
        foreach(var (_, state) in states) foreach(var hold in JsonNode.Parse(state)!["h"]!.AsArray()) foreach(var (part, value) in hold!.AsObject()) if(value != null) holds.TryAdd(part, value);
        const string Hold = "{\"v\":1,\"h\":[{\"s\":0,\"z\":0,\"to\":\"self\"}]}";
        var held = Heard(h, Hold);
        foreach(var (word, value) in words) Try("broken." + word, none, value, b => $"{Plain[..^1]},\"{word}\":{b}}}");
        foreach(var (part, value) in holds) Try("broken.h." + part, held, value, b => $"{Hold[..^3]},\"{part}\":{b}}}]}}");
        Try("broken.h", none, new JsonArray(), b => $"{{\"v\":1,\"h\":{b}}}");
        // ---- the server's
        h["SyncPairs"] = new[] { Headless.New("SyncPair", ("Uid", PalUid)) };
        h.Put("byIdent", Ident(Pal), Pal.Address);
        h["sync"] = Headless.New("SyncClient");
        foreach(var (name, message) in new[] {
            ("1.welcome", "{\"t\":\"welcome\",\"uid\":\"TESTASELF4\"}"), ("2.pairs", $"{{\"t\":\"pairs\",\"pairs\":[{{\"uid\":\"{PalUid}\",\"online\":true}},{{\"uid\":\"{OtherUid}\",\"online\":true}}]}}"),
            ("3.here", $"{{\"t\":\"here\",\"from\":\"{PalUid}\",\"ident\":\"{Ident(Pal)}\",\"zone\":\"0:0\"}}"), ("4.stranger", $"{{\"t\":\"here\",\"from\":\"{OtherUid}\",\"ident\":\"{Ident(Other)}\",\"zone\":\"0:0\"}}"),
            ("5.state", $"{{\"t\":\"state\",\"from\":\"{PalUid}\",\"d\":{{\"v\":1,\"h\":[],\"cr\":0.5}}}}"), ("6.unread", $"{{\"t\":\"state\",\"from\":\"{PalUid}\",\"d\":[1]}}"), ("7.nonsense", "{\"t\":5}"), ("8.halfway", "{\"t\":\"sta"),
            ("9.error", "{\"t\":\"error\",\"msg\":\"invented\"}"), ("A.gone", $"{{\"t\":\"gone\",\"from\":\"{PalUid}\"}}") }) {
            h.Call("TakeSync", message);
            made["server." + name] = $"you {h.Get("syncUid")}, problem {Show.Value(h.Get("syncProblem"))}, peers {Show.Value(h.Get("syncPeers"))}, heard of {string.Join(", ", ((IDictionary)h.Get("remotes")!).Keys.Cast<string>().Order())}";
        }
        return made;

        void Changes(string name, Dictionary<string, string> from, string state) {
            try {
                var any = false;
                foreach(var (field, value) in Changed(from, Heard(h, state))) { made[$"{name}/{field}"] = value; any = true; }
                if(!any) made[name] = "nothing";
            } catch(Exception ex) { made[name] = "! " + ex.Message.Split('\n')[0].Trim(); }
        }
        void Try(string name, Dictionary<string, string> without, JsonNode value, Func<string, string> state) {
            foreach(var (how, b) in Broken.Select(b => (b.Length > 100 ? "100000 characters" : b, b)).Concat(Wrong(value))) {
                string of;
                try { of = string.Join(", ", Changed(without, Heard(h, state(b))).Select(f => $"{f.Field}={f.Value}")); }
                catch(Exception ex) { of = "! " + ex.Message.Split('\n')[0].Trim(); }
                if(of.Length > 0) made[$"{name}: {how}"] = of.Length > 300 ? $"{of[..200]}... {Contract.Hash(of)}" : of;
            }
            made.TryAdd(name, "read");
        }
    }
    private const string Plain = "{\"v\":1,\"h\":[]}";

    /// <summary>It as it is, and with one thing wrong.</summary>
    private static IEnumerable<(string, string)> Wrong(JsonNode value) {
        yield return ("as it is", value.ToJsonString());
        if(value is not JsonArray { Count: > 0 } whole) yield break;
        JsonArray Copy() => (JsonArray)whole.DeepClone();
        var one = Copy();
        one.RemoveAt(one.Count - 1);
        yield return ("one less", one.ToJsonString());
        one = Copy();
        one.Add(5);
        yield return ("one more", one.ToJsonString());
        foreach(var (how, wrong) in new[] { ("far too much", JsonValue.Create(1e30)), ("far too little", JsonValue.Create(-1e30)) }) yield return (how, Numbers(whole, wrong).ToJsonString());
        one = Copy();
        one[^1] = "x";
        yield return ("a text last", one.ToJsonString());
        static JsonNode Numbers(JsonNode? of, JsonValue to) => of switch {
            JsonArray list => new JsonArray([.. list.Select(o => Numbers(o, to))]),
            JsonValue v when v.GetValueKind() == JsonValueKind.Number => to.DeepClone(),
            _ => of?.DeepClone()!,
        };
    }
}
