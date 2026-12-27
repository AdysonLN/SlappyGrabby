using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dalamud.Game.ClientState.Objects.SubKinds;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.Havok.Animation.Animation;
using FFXIVClientStructs.Havok.Animation.Playback;
using FFXIVClientStructs.Havok.Animation.Playback.Control.Default;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using CharacterBase = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using SceneObject = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Object;
using SceneObjectType = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType;

namespace GrabbySlappy.Tests;

// Lining up before a DPS, how fast one goes, and a scene lined up. The built GrabbySlappy.dll, started outside the game (tests/Contracts/Headless.cs), on
// people made up here: a bone or two, two animations each, and a SimpleHeels that moves you. What runs is the frame's own steps, by their names.
//   dotnet run            today's Debug build
//   dotnet run -- <dll>   another one, from before the classes too
internal static unsafe class Program {
    private const int Pussy = 0, Finger = 4;
    private static int failed;
    private static Drawn me = null!, pal = null!, third = null!;
    private static readonly List<string> heels = new();

    private static void Case(string what, Action<Headless, List<string>> look) {
        var wrong = new List<string>();
        (me, pal, third) = (new("Testa Probe", 0, new(100, 5, 80), 0.2f), new("Proba Secunda", 2, new(100.1f, 5, 80.6f), 1.1f), new("Tertia Probe", 4, new(99, 5, 81), 0));
        Headless.Around(me.Who, pal.Who, third.Who);
        heels.Clear();
        Headless.Answer("ICommandManager.ProcessCommand", args => Command((string)args[0]!));
        Headless.Answer("IClientState.IsLoggedIn", _ => false);
        var h = Headless.Start();
        Headless.Answer("IClientState.IsLoggedIn", _ => true);
        h.Setting("Enabled", true);
        h.Setting("DpsOn", true);
        h.Setting("MeasuredSpots", false);
        h.Errors.Clear();   // (starting says some: there's no game to hook)
        try { look(h, wrong); } catch(Exception ex) { wrong.Add((ex.InnerException ?? ex).ToString()); }
        wrong.AddRange(h.Errors.Take(1));
        Console.WriteLine($"{(wrong.Count == 0 ? "ok  " : "FAIL")} {what}{(wrong.Count == 0 ? "" : ": " + string.Join("; ", wrong))}");
        if(wrong.Count > 0) failed++;
    }

    private static void Is(List<string> wrong, string what, object? now, object? wanted) { if(!Equals(now, wanted)) wrong.Add($"{what} is {now ?? "none"}, not {wanted ?? "none"}"); }
    private static void Near(List<string> wrong, string what, float now, float wanted, float within = 0.0005f) { if(!(MathF.Abs(now - wanted) <= within)) wrong.Add($"{what} is {now}, not {wanted}"); }

    // ---- somebody drawn

    private sealed class Drawn {
        public readonly IPlayerCharacter Who;
        public readonly hkaDefaultAnimationControl* Body, Face;
        public readonly CharacterBase* Model;
        public nint At => Who.Address;
        private GameObject* Game => (GameObject*)At;

        public Drawn(string name, int index, Vector3 at, float facing) {
            Who = Headless.Someone(name, index, at);
            (Game->Position, Game->Rotation) = (at, facing);
            Model = Zeroed<CharacterBase>();
            var table = (SceneObject.ObjectVirtualTable*)Zeroed<CharacterBase.CharacterBaseVirtualTable>();
            *(nint*)&table->GetObjectType = (nint)(delegate* unmanaged<nint, uint>)&IsCharacter;
            *(nint*)&((CharacterBase.CharacterBaseVirtualTable*)table)->GetModelType = (nint)(delegate* unmanaged<nint, uint>)&IsHuman;
            ((SceneObject*)Model)->VirtualTable = table;
            Model->Skeleton = Zeroed<Skeleton>();
            Model->Skeleton->PartialSkeletons = Zeroed<PartialSkeleton>();
            Model->Skeleton->PartialSkeletonCount = 1;
            Model->Skeleton->PartialSkeletons->HavokPoses[0] = (ulong)Pose();
            var animated = Zeroed<hkaAnimatedSkeleton>();
            var controls = (nint*)NativeMemory.AllocZeroed(16);
            controls[0] = (nint)(Body = Control(2f, 1f));
            controls[1] = (nint)(Face = Control(0.5f, 0.1f));
            *(nint**)&animated->AnimationControls = controls;
            animated->AnimationControls.Length = 2;
            Model->Skeleton->PartialSkeletons->HavokAnimatedSkeletons[0] = (ulong)animated;
            Game->DrawObject = (FFXIVClientStructs.FFXIV.Client.Graphics.Scene.DrawObject*)Model;
            Put(default, 0);
        }

        /// <summary>Drawn off where they stand, as SimpleHeels does it.</summary>
        public void Put(Vector3 off, float degrees) {
            var stands = Quaternion.CreateFromAxisAngle(Vector3.UnitY, Game->Rotation);
            var at = (Vector3)Game->Position + Vector3.Transform(off, stands);
            ((SceneObject*)Model)->Position = at;
            Model->Skeleton->Transform.Position = at;
            Model->Skeleton->Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, Game->Rotation + degrees * MathF.PI / 180);
            Model->Skeleton->Transform.Scale = Vector3.One;
        }

        public Vector3 Bone(int one) => (Vector3)Model->Skeleton->Transform.Position + Vector3.Transform(bones[one].At, Model->Skeleton->Transform.Rotation);
        public Vector3 Stands => Game->Position;
        public float Facing => Game->Rotation;
    }

    private const int Shaft = 0, Hole = 1;
    private static readonly (string Name, Vector3 At)[] bones = [("iv_ochinko_d", new(0, 0.9f, 0.08f)), ("iv_omanko", new(0, 0.88f, 0.02f))];

    private static T* Zeroed<T>() where T : unmanaged => (T*)NativeMemory.AllocZeroed((nuint)sizeof(T));
    private static hkaDefaultAnimationControl* Control(float length, float weight) {
        var animation = Zeroed<hkaAnimation>();
        animation->Duration = length;
        var binding = Zeroed<hkaAnimationBinding>();
        binding->Animation.ptr = animation;
        var one = Zeroed<hkaDefaultAnimationControl>();
        one->hkaAnimationControl.Binding.ptr = binding;
        one->hkaAnimationControl.Weight = weight;
        one->hkaAnimationControl.LocalTime = 0.3f;
        one->MasterWeight = one->PlaybackSpeed = 1f;
        one->EaseStatus = hkaDefaultAnimationControl.EaseStatusEnum.EasedIn;
        return one;
    }

    private static hkaPose* Pose() {
        var pose = Zeroed<hkaPose>();
        var skeleton = Zeroed<hkaSkeleton>();
        var named = (hkaBone*)NativeMemory.AllocZeroed((nuint)(sizeof(hkaBone) * bones.Length));
        var model = (hkQsTransformf*)NativeMemory.AlignedAlloc((nuint)(sizeof(hkQsTransformf) * bones.Length), 16);
        var parents = (short*)NativeMemory.AllocZeroed((nuint)(sizeof(short) * bones.Length));
        for(var i = 0; i < bones.Length; i++) {
            var text = Encoding.UTF8.GetBytes(bones[i].Name + "\0");
            var to = (byte*)NativeMemory.AlignedAlloc((nuint)text.Length, 16);   // (the lowest bit's a flag)
            text.CopyTo(new Span<byte>(to, text.Length));
            *(nint*)&named[i].Name = (nint)to;
            model[i] = default;
            (model[i].Translation.X, model[i].Translation.Y, model[i].Translation.Z) = (bones[i].At.X, bones[i].At.Y, bones[i].At.Z);
            (model[i].Rotation.W, model[i].Scale.X, model[i].Scale.Y, model[i].Scale.Z) = (1, 1, 1, 1);
            parents[i] = -1;
        }
        skeleton->Bones.Data = named;
        skeleton->ReferencePose.Data = model;
        skeleton->ParentIndices.Data = parents;
        skeleton->Bones.Length = skeleton->ReferencePose.Length = skeleton->ParentIndices.Length = pose->ModelPose.Length = pose->LocalPose.Length = bones.Length;
        pose->ModelPose.Data = model;
        pose->Skeleton = skeleton;
        pose->ModelInSync = 1;
        return pose;
    }

    [UnmanagedCallersOnly] private static uint IsCharacter(nint one) => (uint)SceneObjectType.CharacterBase;
    [UnmanagedCallersOnly] private static uint IsHuman(nint one) => (uint)CharacterBase.ModelType.Human;
    [UnmanagedCallersOnly] private static void SetPosition(GameObject* one, float x, float y, float z) => one->Position = new Vector3(x, y, z);
    [UnmanagedCallersOnly] private static void SetRotation(GameObject* one, float turn) => one->Rotation = turn;

    /// <summary>SimpleHeels: you drawn off where you stand.</summary>
    private static object Command(string said) {
        if(!said.StartsWith("/heels")) return false;
        heels.Add(said);
        if(said == "/heels temp reset") { me.Put(default, 0); return true; }
        var n = Regex.Matches(said, @"-?\d+(\.\d+)?").Select(m => float.Parse(m.Value, CultureInfo.InvariantCulture)).ToArray();
        me.Put(new(n[2], n[0], n[1]), n[3]);
        return true;
    }

    // ---- the plugin: what the frame and a stop run, by their names

    private static void Step(Headless h, string list, string name) {
        var steps = Headless.Field(Headless.Field(h.Get("frames.frameLists")!.GetType(), list)!.FieldType, "steps")!.GetValue(Headless.Field(h.Get("frames.frameLists")!.GetType(), list)!.GetValue(h.Get("frames.frameLists")))!;
        var step = ((Array)steps).Cast<object>().Single(s => (string)Headless.Field(s.GetType(), "Name")!.GetValue(s)! == name);
        ((Action)Headless.Field(step.GetType(), "Run")!.GetValue(step)!)();
    }

    private static void Stop(Headless h, string why, string name) {
        var by = Enum.Parse(Headless.Dll.GetType("GrabbySlappy.LeftWhy", true)!, why);
        foreach(var one in (IEnumerable)h.Call("Stops", by)!)
            if((string)One(one, "Name")! == name && ((Array)One(one, "For")!).Cast<object>().Contains(by)) { ((Action)One(one, "Do")!)(); return; }
        throw new MissingMemberException(why, name);
        static object? One(object of, string what) => of.GetType().GetProperty(what, Headless.Any)?.GetValue(of) ?? Headless.Field(of.GetType(), what)!.GetValue(of);
    }

    private static void Bones(Headless h) { h["renderFrame"] = (int)h.Get("renderFrame")! + 1; Step(h, "Bones", "lineup: bodies"); }
    private static void Lines(Headless h) => Step(h, "UiOn", "lineup");
    private static void Speeds(Headless h) => Step(h, "UiOn", "dps speed");
    private static void Later(Headless h, double seconds) {
        var ticks = typeof(System.Diagnostics.Stopwatch).GetField("_elapsed", Headless.Any)!;
        ticks.SetValue(h.Get("clock"), (long)ticks.GetValue(h.Get("clock"))! + (long)(seconds * System.Diagnostics.Stopwatch.Frequency));
    }

    /// <summary>One of a part's methods, as it's named now or was before.</summary>
    private static object? Do(object part, string named, params object?[] args) {
        var one = named.Split('|').Select(n => part.GetType().GetMethods(Headless.Any).SingleOrDefault(m => m.Name == n && m.GetParameters().Length == args.Length)).First(m => m != null)!;
        try { return one.Invoke(one.IsStatic ? null : part, args); } catch(TargetInvocationException ex) { throw new InvalidOperationException($"{one.Name}: {ex.InnerException}", ex.InnerException); }
    }
    private static object LinesOf(Headless h) => h.Its("lineUps");
    private static object SpeedsOf(Headless h) => h.Its("dpsSpeeds");
    private static object ScenesOf(Headless h) => h.Its("sceneAligns");

    private static string Sent(Headless h) => (string)Do(SpeedsOf(h), "State|DpsSpeedState", h.Settings)!;
    private static float Speed(Headless h) => (float)Headless.Field(Headless.SettingsType, "DpsSpeed")!.GetValue(h.Settings)!;
    private static int Paced(Headless h) => ((Array)(Headless.Field(SpeedsOf(h).GetType(), "pacing") ?? Headless.Field(SpeedsOf(h).GetType(), "animPacing"))!.GetValue(SpeedsOf(h))!).Length;
    private static int Mine(Headless h) => ((ICollection)h.Get("myDps|dps.myDps")!).Count;
    private static void Begin(Headless h, Drawn who, int which, bool bottom) {
        if(LinesOf(h) == h.Plugin) Do(h.Plugin, "LineUpThenDps", who.At, "", which, bottom);
        else Do(LinesOf(h), "Begin", h.Settings, who.At, "", which, bottom);
    }

    private static void InScene(Headless h, Drawn giver, Drawn receiver, int which) {
        if(ScenesOf(h) == h.Plugin) Do(h.Plugin, "SceneAlignAsk", giver.At, receiver.At, which);
        else Do(ScenesOf(h), "Ask", h.Settings, giver.At, receiver.At, which);
    }

    private static void Dps(Headless h, params (Drawn From, Drawn On, int Which)[] pairs) {
        var spot = Headless.New("DpsHole");
        h.Going("Dps", "dpsNow", pairs.Select(p => (object)new object[] { p.From.At, p.On.At, p.Which, spot }).ToArray());
    }

    private static object Pair(Headless h, Drawn who, float speed, int seq) {
        var remote = Headless.New("RemotePlayer", ("Uid", who.Who.Name.TextValue), ("Owner", who.At), ("DpsSpeed", speed), ("DpsSpeedSeq", seq));
        ((IDictionary)h.Get("remotes")!)[who.Who.Name.TextValue] = remote;
        return remote;
    }

    private static int Main(string[] args) {
        Headless.Load(args.Length > 0 ? args[0] : Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        return All();
    }

    /// <summary>(On its own: the game's types are only found once the plugin's loaded.)</summary>
    private static int All() {
        Headless.Asked(typeof(GameObject), "SetPosition", (nint)(delegate* unmanaged<GameObject*, float, float, float, void>)&SetPosition);
        Headless.Asked(typeof(GameObject), "SetRotation", (nint)(delegate* unmanaged<GameObject*, float, void>)&SetRotation);
        Captures();
        Speed();
        LineUp();
        Restarts();
        Nudge();
        Scenes();
        Console.WriteLine(failed == 0 ? "all ok" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }

    private static void Captures() {
        Case("an animation with none of the tracked body bones still gives a complete capture line", (h, wrong) => {
            h.Call("CaptureStart", 60d);
            try { Step(h, "Bones", "climax capture"); }
            finally { Stop(h, "Unloaded", "capture"); }
            using var line = JsonDocument.Parse(File.ReadLines(Path.Combine(h.Folder, "climax_capture.jsonl")).Single());
            Near(wrong, "animation frame", line.RootElement.GetProperty("me").GetProperty("anim").GetSingle(), 9);
        });
        Case("a custom bone keeps its name in the peak of an expression", (h, wrong) => {
            const string bone = "j_f_\"left\\right";
            using var bytes = new MemoryStream();
            using var writer = new StreamWriter(bytes);
            h["faceCapture"] = writer;
            h["faceCaptureTimeline"] = (ushort)1;
            h["faceCaptureBones"] = new[] { bone };
            h.Put("faceCaptureFrames", (0d, new float[] { 1, 0, 0, 0, 0, 0, 1, 1, 1, 1 }));
            h.Call("FaceCaptureEnd");
            using var line = JsonDocument.Parse(bytes.ToArray());
            Is(wrong, "bone", line.RootElement.GetProperty("peak").GetProperty("bones")[0].GetProperty("bone").GetString(), bone);
        });
    }

    // ---- how fast

    private static void Speed() {
        Case("timeline closed after dropping the partner: play on, leaving a replacement animation alone", (h, wrong) => {
            Dps(h, (pal, me, Pussy));
            pal.Body->PlaybackSpeed = 1.5f;
            h.Call("TimelinePause", true, (nint)0);
            Near(wrong, "held", pal.Body->PlaybackSpeed, 0);
            h["timelineWithPartner"] = false;
            me.Face->hkaAnimationControl.Binding.ptr = third.Face->hkaAnimationControl.Binding.ptr;
            Stop(h, "Unloaded", "timeline");
            Near(wrong, "the partner", pal.Body->PlaybackSpeed, 1.5f);
            Near(wrong, "the new animation", me.Face->PlaybackSpeed, 0);
        });
        foreach(var on in new[] { false, true })
            Case($"another animation in a control the sequence holds still: {(on ? "goes on and " : "")}ends at its own speed", (h, wrong) => {
                Dps(h, (pal, me, Pussy));
                pal.Body->PlaybackSpeed = 1.5f;
                h.Call("SequenceStart", (nint)0, false);
                Later(h, 5);
                Step(h, "UiOn", "timeline sequence");
                Later(h, 9);
                Step(h, "UiOn", "timeline sequence");
                Near(wrong, "held", pal.Body->PlaybackSpeed, 0);
                pal.Body->hkaAnimationControl.Binding.ptr = third.Body->hkaAnimationControl.Binding.ptr;
                Step(h, "UiOn", "timeline sequence");
                if(on) { Later(h, 6.5); Step(h, "UiOn", "timeline sequence"); Step(h, "UiOn", "timeline sequence"); }
                Stop(h, "TurnedOff", "sequence");
                Near(wrong, "the partner", pal.Body->PlaybackSpeed, 1.5f);
            });
        foreach(var stop in new[] { false, true })
            Case($"partner dropped: their own speed again {(stop ? "on stop" : "the next frame")}", (h, wrong) => {
                Dps(h, (pal, me, Pussy));
                pal.Body->PlaybackSpeed = 1.5f;
                h.Call("SequenceStart", (nint)0, false);
                Later(h, 5);
                Step(h, "UiOn", "timeline sequence");
                if(!(pal.Body->PlaybackSpeed > 1.5f)) wrong.Add("the partner never sped up");
                h["timelineWithPartner"] = false;
                if(stop) Stop(h, "TurnedOff", "sequence");
                else Step(h, "UiOn", "timeline sequence");
                Near(wrong, "the partner", pal.Body->PlaybackSpeed, 1.5f);
            });
        Case("the speed you set: both play the DPS at it, the face's own little animation left be; sent, counted once", (h, wrong) => {
            Dps(h, (pal, me, Pussy));
            Speeds(h);
            Is(wrong, "sent at first", Sent(h), ",\"dsp\":1,\"dsq\":0");
            h.Setting("DpsSpeed", 2f);
            Speeds(h);
            Speeds(h);
            Is(wrong, "sent", Sent(h), ",\"dsp\":2,\"dsq\":1");
            Near(wrong, "yours", me.Body->PlaybackSpeed, 2);
            Near(wrong, "theirs", pal.Body->PlaybackSpeed, 2);
            Near(wrong, "your face", me.Face->PlaybackSpeed, 1);
            Near(wrong, "somebody else", third.Body->PlaybackSpeed, 1);
        });
        Case("over: back at its own speed, 100% again", (h, wrong) => {
            pal.Body->PlaybackSpeed = 1.5f;
            Dps(h, (pal, me, Pussy));
            Speeds(h);
            h.Setting("DpsSpeed", 2f);
            Speeds(h);
            Near(wrong, "theirs meanwhile", pal.Body->PlaybackSpeed, 3);
            Dps(h);
            Speeds(h);
            Near(wrong, "yours", me.Body->PlaybackSpeed, 1);
            Near(wrong, "theirs", pal.Body->PlaybackSpeed, 1.5f);
            Is(wrong, "the setting", Speed(h), 1f);
        });
        foreach(var (why, run) in new (string, Action<Headless>)[] { ("turned off", h => Step(h, "UiTurnOff", "restore DPS speed")), ("unloaded", h => Stop(h, "Unloaded", "DPS speed")), ("logged out", h => Stop(h, "LoggedOut", "DPS speed")) })
            Case($"{why} in the middle: its own speed again, and nobody's paced any more", (h, wrong) => {
                Dps(h, (pal, me, Pussy));
                Speeds(h);
                h.Setting("DpsSpeed", 3f);
                Speeds(h);
                Is(wrong, "how many paced", Paced(h), 2);
                run(h);
                Near(wrong, "yours", me.Body->PlaybackSpeed, 1);
                Near(wrong, "theirs", pal.Body->PlaybackSpeed, 1);
                Is(wrong, "the setting", Speed(h), 1f);
                Is(wrong, "still paced", Paced(h), 0);
            });
        Case("a pair in it changes the speed: taken on as yours, not sent on as a change of yours", (h, wrong) => {
            var remote = Pair(h, pal, 1f, 3);
            Dps(h, (pal, me, Pussy));
            Speeds(h);
            Headless.Set(remote, "DpsSpeed", 1.5f);
            Headless.Set(remote, "DpsSpeedSeq", 4);
            Speeds(h);
            Is(wrong, "yours", Speed(h), 1.5f);
            Is(wrong, "sent", Sent(h), ",\"dsp\":1.5,\"dsq\":0");
            Near(wrong, "your animation", me.Body->PlaybackSpeed, 1.5f);
        });
        Case("a DPS near you that you're not in: at the speed whoever in it changed it last, yours left be", (h, wrong) => {
            Headless.Set(Pair(h, pal, 2f, 1), "DpsSpeedChangedAt", 100);
            Headless.Set(Pair(h, third, 1.5f, 1), "DpsSpeedChangedAt", 200);
            Dps(h, (pal, third, Pussy));
            Speeds(h);
            Near(wrong, "theirs", pal.Body->PlaybackSpeed, 1.5f);
            Near(wrong, "the other's", third.Body->PlaybackSpeed, 1.5f);
            Near(wrong, "yours", me.Body->PlaybackSpeed, 1);
        });
        Case("another plugin's timing taken in the middle: at their own speed at once", (h, wrong) => {
            Dps(h, (pal, me, Pussy));
            Speeds(h);
            h.Setting("DpsSpeed", 2f);
            Speeds(h);
            Headless.Answer("IFramework.IsInFrameworkUpdateThread", _ => true);
            h.Call("IpcAnimHold|animationSync.IpcAnimHold", new[] { 0, 2 }, false);
            Near(wrong, "yours", me.Body->PlaybackSpeed, 1);
            Near(wrong, "theirs", pal.Body->PlaybackSpeed, 1);
            Speeds(h);
            Near(wrong, "yours, a frame on", me.Body->PlaybackSpeed, 1);
        });
    }

    // ---- lined up

    /// <summary>Frames, till the line-up's done: what's held on the way.</summary>
    private static int Run(Headless h, List<string> wrong) {
        for(var frame = 0; frame < 200; frame++) {
            Bones(h);
            if(me.Body->PlaybackSpeed != 0 || pal.Body->PlaybackSpeed != 0 || me.Body->hkaAnimationControl.LocalTime != 0) wrong.Add($"not held still in frame {frame}");
            Lines(h);
            if(Mine(h) > 0) return frame;
        }
        wrong.Add("not done in 200 frames");
        return -1;
    }

    private static void LineUp() {
        Case("theirs into yours: you're put on their shaft, both held still meanwhile, then the DPS and both play on", (h, wrong) => {
            me.Body->PlaybackSpeed = 1.2f;
            Begin(h, pal, Pussy, true);
            Is(wrong, "a DPS already", Mine(h), 0);
            Run(h, wrong);
            Near(wrong, "how far off (m)", Vector3.Distance(me.Bone(Hole), pal.Bone(Shaft)), 0, 0.002f);
            Bones(h);
            Near(wrong, "yours plays on", me.Body->PlaybackSpeed, 1.2f);
            Near(wrong, "theirs plays on", pal.Body->PlaybackSpeed, 1);
        });
        Case("yours into theirs: the same, your shaft hard at once", (h, wrong) => {
            Begin(h, pal, Pussy, false);
            Is(wrong, "asked to be hard at once", ((IEnumerable)h.Get("softSnapHard")!).Cast<nint>().Contains(me.At), true);
            Run(h, wrong);
            Near(wrong, "how far off (m)", Vector3.Distance(me.Bone(Shaft), pal.Bone(Hole)), 0, 0.002f);
        });
        Case("a hand: nothing to line up, the DPS at once", (h, wrong) => {
            Begin(h, pal, Finger, false);
            Is(wrong, "a DPS", Mine(h), 1);
            Is(wrong, "said to SimpleHeels", heels.Count, 0);
        });
        Case("auto align off: the DPS at once", (h, wrong) => {
            h.Setting("AutoAlign", false);
            Begin(h, pal, Pussy, true);
            Is(wrong, "a DPS", Mine(h), 1);
            Is(wrong, "said to SimpleHeels", heels.Count, 0);
        });
        Case("sped up when it's lined up: its own speed after, not the DPS's", (h, wrong) => {
            Dps(h, (pal, me, Finger));
            Speeds(h);
            h.Setting("DpsSpeed", 2f);
            Speeds(h);
            Begin(h, pal, Pussy, true);
            Bones(h);
            Near(wrong, "held", me.Body->PlaybackSpeed, 0);
            Stop(h, "Unloaded", "line up");
            Near(wrong, "yours", me.Body->PlaybackSpeed, 1);
            Near(wrong, "theirs", pal.Body->PlaybackSpeed, 1);
        });
        Case("unloaded in the middle of it: both play on", (h, wrong) => {
            Begin(h, pal, Pussy, true);
            Bones(h);
            Near(wrong, "held", pal.Body->PlaybackSpeed, 0);
            Stop(h, "Unloaded", "line up");
            Near(wrong, "yours", me.Body->PlaybackSpeed, 1);
            Near(wrong, "theirs", pal.Body->PlaybackSpeed, 1);
            Bones(h);
            Near(wrong, "theirs, a frame on", pal.Body->PlaybackSpeed, 1);
        });
        Case("stopped by you: your offset off, no DPS, both play on", (h, wrong) => {
            Begin(h, pal, Pussy, true);
            Bones(h);
            Do(LinesOf(h), "Cancel|CancelLineUp", true);
            Bones(h);
            Is(wrong, "last said to SimpleHeels", heels[^1], "/heels temp reset");
            Is(wrong, "a DPS", Mine(h), 0);
            Near(wrong, "theirs", pal.Body->PlaybackSpeed, 1);
        });
    }

    // ---- started over together

    private static void Restarts() {
        void Played(params Drawn[] who) { foreach(var one in who) one.Body->hkaAnimationControl.LocalTime = 0.7f; }
        Case("a DPS begins: everyone in its chain from the start, nobody else - and only once", (h, wrong) => {
            Dps(h, (pal, me, Pussy));
            Played(me, pal, third);
            Lines(h);
            Bones(h);
            Near(wrong, "yours", me.Body->hkaAnimationControl.LocalTime, 0);
            Near(wrong, "theirs", pal.Body->hkaAnimationControl.LocalTime, 0);
            Near(wrong, "somebody else's", third.Body->hkaAnimationControl.LocalTime, 0.7f);
            Played(me, pal);
            Lines(h);
            Bones(h);
            Near(wrong, "yours, a frame on", me.Body->hkaAnimationControl.LocalTime, 0.7f);
        });
        Case("one of them redrawn: their chain from the start again, half a second on", (h, wrong) => {
            Dps(h, (pal, me, Pussy));
            Lines(h);
            Bones(h);
            ((GameObject*)pal.At)->DrawObject = (FFXIVClientStructs.FFXIV.Client.Graphics.Scene.DrawObject*)new Drawn("Proba Secunda", 2, pal.Stands, 0).Model;
            Played(me);
            Lines(h);
            Bones(h);
            Near(wrong, "at once", me.Body->hkaAnimationControl.LocalTime, 0.7f);
            Later(h, 0.6);
            Lines(h);
            Bones(h);
            Near(wrong, "after it", me.Body->hkaAnimationControl.LocalTime, 0);
        });
        Case("turned off and on: a DPS still going counts as begun anew", (h, wrong) => {
            Dps(h, (pal, me, Pussy));
            Lines(h);
            Bones(h);
            Stop(h, "TurnedOff", "DPS watch");
            Played(me);
            Lines(h);
            Bones(h);
            Near(wrong, "yours", me.Body->hkaAnimationControl.LocalTime, 0);
        });
        Case("/slappy sync: everyone in a DPS from the start", (h, wrong) => {
            Dps(h, (pal, third, Pussy));
            Lines(h);
            Bones(h);
            Played(me, pal, third);
            Do(LinesOf(h), "SyncAll|AnimSyncCommand");
            Bones(h);
            Near(wrong, "theirs", pal.Body->hkaAnimationControl.LocalTime, 0);
            Near(wrong, "the other's", third.Body->hkaAnimationControl.LocalTime, 0);
            Near(wrong, "yours", me.Body->hkaAnimationControl.LocalTime, 0.7f);
        });
        Case("one the other plugin times: not started over", (h, wrong) => {
            Headless.Answer("IFramework.IsInFrameworkUpdateThread", _ => true);
            h.Call("IpcAnimHold|animationSync.IpcAnimHold", new[] { 2 }, false);
            Dps(h, (pal, me, Pussy));
            Played(me, pal);
            Lines(h);
            Bones(h);
            Near(wrong, "theirs", pal.Body->hkaAnimationControl.LocalTime, 0.7f);
            Near(wrong, "yours", me.Body->hkaAnimationControl.LocalTime, 0);
        });
    }

    // ---- nudged

    private static bool Ready(Headless h) => (bool)Do(LinesOf(h), "get_NudgeReady|get_AlignNudgeReady")!;
    private static void Push(Headless h, Vector3 by, float turn) {
        var lines = LinesOf(h);
        if(Headless.Field(lines.GetType(), "alignNudge") is { IsPublic: false, IsPrivate: false }) {   // (from before the classes: the window writes it)
            Headless.Set(lines, "alignNudge", by);
            Headless.Set(lines, "alignNudgeTurn", turn);
            Do(lines, "AlignNudgeApply");
        }
        else Do(lines, "Put", by, turn);
    }

    private static void Nudge() {
        Case("lined up, then nudged: on top of where that put you; over: you stay there", (h, wrong) => {
            Is(wrong, "to be nudged with no DPS", Ready(h), false);
            Begin(h, pal, Pussy, true);
            Run(h, wrong);
            Is(wrong, "to be nudged", Ready(h), true);
            var (was, hole) = (heels.Count, me.Bone(Hole));
            Push(h, new(0, 2, 0), 0);
            Is(wrong, "said", heels.Count, was + 1);
            Near(wrong, "up by (m)", me.Bone(Hole).Y - hole.Y, 0.02f);
            Push(h, default, 0);
            Near(wrong, "back (m)", Vector3.Distance(me.Bone(Hole), hole), 0);
            was = heels.Count;
            ((IList)h.Get("myDps|dps.myDps")!).Clear();
            Lines(h);
            Later(h, 3);
            Lines(h);
            Is(wrong, "said as it's over", heels.Count, was);
            Is(wrong, "to be nudged after it", Ready(h), false);
        });
        Case("the DPS you were lined up for goes on in another spot: still lined up for it; over: no more", (h, wrong) => {
            bool For() => Headless.Field(LinesOf(h).GetType(), "linedUpFor")!.GetValue(LinesOf(h)) != null;
            Begin(h, pal, Pussy, true);
            Run(h, wrong);
            h.Call("SwitchDps|dpsCommands.SwitchDps", pal.At, me.At, Pussy, Finger);
            Lines(h);
            Is(wrong, "lined up for it", For(), true);
            ((IList)h.Get("myDps|dps.myDps")!).Clear();
            Lines(h);
            Is(wrong, "lined up for one that's over", For(), false);
        });
        Case("a DPS somebody else began, nudged and put back: your offset off again", (h, wrong) => {
            Dps(h, (pal, me, Pussy));
            Lines(h);
            Is(wrong, "to be nudged", Ready(h), true);
            Push(h, new(0, 0, 3), 5);
            Is(wrong, "said", heels[^1], "/heels temp set height 0 forward 0.03 left 0 rotate 5 silent");
            Push(h, default, 0);
            Is(wrong, "said then", heels[^1], "/heels temp reset");
        });
    }

    // ---- a scene

    private static void Scenes() {
        Case("two of a scene, one of them an actor of yours: that one's put there, turned as the other", (h, wrong) => {
            h["scene.actorAddresses"] = new[] { third.At };
            InScene(h, pal, third, Pussy);
            Bones(h);
            Step(h, "UiOn", "scene align");
            third.Put(default, 0);
            Near(wrong, "how far off (m)", Vector3.Distance(third.Bone(Hole), pal.Bone(Shaft)), 0);
            Near(wrong, "facing", third.Facing, pal.Facing);
            Is(wrong, "the other's place", pal.Stands, new Vector3(100.1f, 5, 80.6f));
        });
        Case("neither can be moved, or auto align is off: nothing", (h, wrong) => {
            InScene(h, pal, third, Pussy);
            h["scene.actorAddresses"] = new[] { third.At };
            h.Setting("AutoAlign", false);
            InScene(h, pal, third, Pussy);
            Bones(h);
            Step(h, "UiOn", "scene align");
            Is(wrong, "their place", third.Stands, new Vector3(99, 5, 81));
        });
    }
}
