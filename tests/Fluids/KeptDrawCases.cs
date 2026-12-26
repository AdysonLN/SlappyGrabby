using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using static GrabbySlappy.Tests.Program;

namespace GrabbySlappy.Tests;

/// <summary>Which stand-in what's kept is drawn on, and what's written to it: 600 frames with it coming and going, in many colours, on the floor and on four
/// bodies, the camera wandering. The numbers are those of cf820e4d, where one method did all of it.</summary>
internal static unsafe class KeptDrawCases {
    private static readonly nint[] Slots = [20, 21, 22, 23, 24, 25];
    private static Headless h = null!;

    private static void Run() {
        Headless.Asked(typeof(hkaPose), "AccessBoneModelSpace", StandInBonesCases.ModelBoneAt);
        Headless.Asked(typeof(hkaPose), "GetSyncedPoseModelSpace", (nint)(delegate* unmanaged<hkaPose*, nint>)&Synced);
        var random = new Random(62);
        var who = Enumerable.Range(0, 4).Select(i => Headless.Someone($"Body {(char)('A' + i)}", (ushort)(i * 2), default)).ToArray();
        var stands = Enumerable.Range(0, 6).Select(i => Headless.Someone("", (ushort)(20 + i * 2), default)).ToArray();
        for(var i = 0; i < 4; i++) {
            GroupCases.Drawn(who[i].Address, new(100 + i * 3, 5, 80 + i));
            ((GameObjectStruct*)who[i].Address)->EntityId = (uint)(0x10000001 + i);
        }
        Headless.Around([.. who, .. stands]);
        h = Headless.Start();
        var place = (nint*)NativeMemory.AllocZeroed(16);
        *place = (nint)NativeMemory.AllocZeroed(0x1000);
        Headless.Asked(typeof(CameraManager), "Instance", (nint)place);
        var camera = (Camera*)NativeMemory.AllocZeroed((nuint)sizeof(Camera));
        CameraManager.Instance()->Cameras[0] = camera;
        h["Enabled"] = true;
        var me = who[0].Address;
        var bones = new hkaPose*[6];
        var made = new List<object?>();
        for(var i = 0; i < 6; i++) {
            StandInBonesCases.Make(stands[i].Address, out bones[i], out _);
            made.Add(new object[] { me, Slots[i] });
            made.Add(Headless.New("LeashActor", ("Address", stands[i].Address), ("Stage", 2), ("Skin", "cumshot/silver"), ("DrawnAt", DateTime.UtcNow), ("FileChecked", true), ("ModelOk", true), ("Dumped", true), ("VerifiedAt", DateTime.MaxValue)));
        }
        h.Put("leashActors", [.. made]);
        h.Put("keptOwners.keptOwnerAt", [.. who.SelectMany(w => new object?[] { ((GameObjectStruct*)w.Address)->EntityId, w.Address })]);

        // (the clock stood still, and put on by the frame)
        var clock = (Stopwatch)h.Get("clock")!;
        var ticks = typeof(Stopwatch).GetField("_elapsed", Headless.Any)!;
        clock.Stop();
        var was = ticks.GetValue(clock);
        var said = new StringBuilder();
        var (slots, resting, most, colours) = (new HashSet<int>(), 0, 0, new HashSet<string>());
        try {
            var now = 1000.0;
            void At(double seconds) => ticks.SetValue(clock, (long)(seconds * Stopwatch.Frequency));
            At(now);
            h.Call("keptFluid.ApplyKeptCum");
            Vector3 view = new(100, 7, 80);
            for(var frame = 0; frame < 600; frame++) {
                At(now += 1 / 30.0);
                view += new Vector3((float)random.NextDouble() - .5f, 0, (float)random.NextDouble() - .5f) * 3;
                ((FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Object*)camera)->Position = view;
                if(frame % 100 == 0) h["cumShotUntil"] = now + 2 * random.NextDouble();
                for(var n = random.Next(frame % 90 == 0 ? 150 : 5); n > 0 && frame is < 320 or > 510; n--) {
                    var body = random.Next(3) == 0 ? -1 : random.Next(4);
                    var at = new Vector3(100 + 40 * (float)random.NextDouble() - 20, 5, 80 + 40 * (float)random.NextDouble() - 20);
                    var look = random.Next(4) == 0 ? null : $"cumshot/silver/{random.Next(frame < 300 ? 9 : 4)}";
                    var until = now + random.NextDouble() * random.NextDouble() * 6;
                    object piece;
                    if(random.Next(5) > 0)
                        piece = Headless.New("KeptBlob", ("Where", new Vector3(100, 5, 80)), ("Look", look), ("ExpireAt", until), ("Centre", at), ("OnSkin", body >= 0), ("Stretch", new Vector3(1 + (float)random.NextDouble())));
                    else {
                        // (all of it lying: a body of nobody's skin)
                        var points = Enumerable.Range(0, 5).Select(i => Headless.New("KeptPoint", ("State", 3), ("At", at + new Vector3(i * .03f, 0, 0)), ("Width", .5f))).ToArray();
                        piece = Headless.New("KeptStrand", ("Where", new Vector3(100, 5, 80)), ("Look", look), ("ExpireAt", until), ("Count", 5), ("P", points));
                        body = -1;
                    }
                    Keep(body < 0 ? $"f{(int)MathF.Floor(at.X / 4)},{(int)MathF.Floor(at.Z / 4)}" : $"b{0x10000001 + body}", body < 0 ? 0 : (uint)(0x10000001 + body), at, piece);
                }
                h.Call("keptFluid.ApplyKeptCum");
                var holds = ((IEnumerable)h.Get("keptFluid.drawing.keptSlotHolds")!).Cast<object?>().Select(x => x?.ToString() ?? "-").ToArray();
                foreach(var hold in holds.Where(x => x != "-")) colours.Add(hold.Split(',')[0]);
                slots.Add(holds.Count(x => x != "-"));
                most = Math.Max(most, (int)h.Get("keptFluid.KeptCount")!);
                said.Append(string.Join(" ", holds.Select(x => Named(x, who.Select(w => w.Address))))).Append('|').Append(string.Join(" ", ((string?[])h.Get("keptFluid.drawing.keptSlotLook")!).Select(x => x ?? "-"))).Append('|').Append(h.Get("keptFluid.drawing.keptMade"));
                var wanted = ((IDictionary)h.Get("leashActorsWanted")!);
                said.Append('|').Append(string.Join(" ", Slots.Select(s => wanted[(me, s)] ?? "-"))).Append('|');
                wanted.Clear();
                for(var i = 0; i < 6; i++) {
                    var stand = (GameObjectStruct*)stands[i].Address;
                    Number(stand->Position.X); Number(stand->Position.Z); Number(stand->DrawObject->Object.Scale.X);
                    for(var bone = 0; bone < 249; bone += 7) { ref var b = ref bones[i]->ModelPose.Data[bone]; Number(b.Translation.X); Number(b.Translation.Z); Number(b.Scale.X); }
                }
                said.Append('\n');
            }
        } finally {
            ticks.SetValue(clock, was);
            clock.Start();
            foreach(var what in new[] { "IEnumerable`1.GetEnumerator", "IEnumerable.GetEnumerator" }) StandIn.Answers.TryRemove(what, out _);   // (who's around: Dalamud's other lists are answered by the same name)
        }
        void Number(float it) => said.Append(it.ToString("0.00", CultureInfo.InvariantCulture)).Append(' ');
        var sum = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(said.ToString())))[..16];
        Check("what's kept, drawn on the stand-ins it was, piece by piece, 600 frames long", sum == "D00E9F5F0DB62E6C", sum);
        Check("...and it was put to the test: none to all six at once, many colours, hundreds of pieces", slots.SetEquals(Enumerable.Range(0, 7)) && colours.Count > 9 && most > 150, $"{string.Join(" ", slots.Order())}, {colours.Count}, {most}");
    }

    [UnmanagedCallersOnly] private static nint Synced(hkaPose* pose) => (nint)(&pose->ModelPose);

    /// <summary>(An address is another one each time.)</summary>
    private static string Named(string hold, IEnumerable<nint> who) { var n = 0; foreach(var one in who) hold = hold.Replace(one.ToString(), $"body {n++}"); return hold; }

    internal static void Keep(string key, uint owner, Vector3 at, object piece) {
        var group = h.Call("keptFluid.KeptGroupFor", key, owner, at)!;
        group.GetType().GetMethod("Add", [piece.GetType()])!.Invoke(group, [piece]);
        h.Call("keptFluid.KeptAdded", key, piece);
    }
}
