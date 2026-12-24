using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using Skeleton = FFXIVClientStructs.FFXIV.Client.Graphics.Render.Skeleton;

namespace GrabbySlappy;

// Dev: the arm recorder (stage B0 of the arm rebuild). While it runs, every frame: the bones of you and of whoever your
// hands hold - as the hand pass finds them, as the arm solve starts, as the frame leaves them, as drawn - and your hands'
// asks and answers, stage by stage; once per body: its rig, its surface mesh as held, its capsules. Kept in memory and
// written on stop as a fixture (the format: APE docs/fixture-format.md). It only reads - no bone, no hold is changed
// by it, and nothing is cached on the way (its own bone lookups and its own skinning, not the frame's caches). Off (the
// default) every hook is one null test.
public sealed partial class Plugin {
    private volatile ArmRecorder? armRec;
    private Task<string>? armRecWrite;
    private readonly object armRecStartGate = new();
    private int armRecStarts;

    /// <summary>Dev / XIV Bridge: whether the arm recorder runs.</summary>
    public bool ArmRecording => armRec != null;

    /// <summary>Dev / XIV Bridge: starts the arm recorder. <paramref name="folder"/>: where its recording's folder goes
    /// (empty: the plugin's config folder, arm-records). It stops by itself after <paramref name="maxSeconds"/> or once it
    /// holds <paramref name="maxMegabytes"/>. Returns the recording's folder (or why it didn't start).</summary>
    public string ArmRecordStart(string label = "arm", string folder = "", double maxSeconds = 90, double maxMegabytes = 512) {
        var clean = new StringBuilder();
        foreach(var c in string.IsNullOrWhiteSpace(label) ? "arm" : label) clean.Append(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '_');
        if(string.IsNullOrWhiteSpace(folder)) folder = Path.Combine(Interface.GetPluginConfigDirectory(), "arm-records");
        lock(armRecStartGate) {
            if(armRec is { } running) return $"already recording to {running.Folder}";
            // (milliseconds and a count: two started within a second get two folders; one that's there already is never written into)
            var dir = Path.Combine(folder, FormattableString.Invariant($"{clean}-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{++armRecStarts}"));
            if(Directory.Exists(dir) || File.Exists(dir)) return $"not started: {dir} exists already";
            var rec = new ArmRecorder(this, clean.ToString(), dir, Math.Clamp(maxSeconds, 0.1, 600), Math.Clamp(maxMegabytes, 1, 4096));
            armRec = rec;
            RawLog.Information(FormattableString.Invariant($"[arm record] recording '{rec.Label}' to {dir} - stops by itself after {rec.MaxSeconds:0.#} s or {rec.MaxBytes / 1048576.0:0} MB held in memory, whichever comes first"));
            return dir;
        }
    }

    /// <summary>Unloading: a recording running is stopped and written (waited for a while - its hooks are gone already).</summary>
    private void ArmRecordUnload() {
        var rec = armRec;
        if(rec == null) return;
        var written = rec.Stop("stopped: the plugin unloaded");
        if(!written.Wait(TimeSpan.FromSeconds(15))) RawLog.Warning("[arm record] unloading: the recording is still being written - it may be left incomplete (no header.json)");
    }

    /// <summary>Dev / XIV Bridge: stops the arm recorder and writes its recording (in the background): the folder and a
    /// summary once written. Not recording: the last recording's.</summary>
    public Task<string> ArmRecordStop() {
        var rec = armRec;
        if(rec != null) return rec.Stop("stopped");
        return armRecWrite ?? Task.FromResult("not recording");
    }

    /// <summary>Dev: a line on the recorder for the tuning window.</summary>
    public string ArmRecordStatus {
        get {
            if(armRec is { } rec) {
                rec.CheckTime();   // (the time cap, also with no frames coming - the plugin off, a loading screen)
                return FormattableString.Invariant($"recording: {rec.FrameCount} frames, {rec.Bytes / 1048576.0:0.0} MB");
            }
            if(armRecWrite is not { } last) return "not recording";
            return last.IsCompleted ? last.Result : "writing";
        }
    }

    private sealed class ArmRecorder {
        public const int FormatVersion = 1;
        private const int Stages = 4, InStage = 0, SolveStage = 1, OutStage = 2, DrawnStage = 3;
        private static readonly string[] StageNames = { "in", "solve", "out", "drawn" };
        private static readonly string[] ArmJointBones = { "j_sako_", "j_ude_a_", "j_ude_b_", "j_te_" }, ArmJointKeys = { "collar", "upper", "fore", "hand" };
        private const int ChecksumVertices = 64;
        // per record flags (int32 bits of its second float)
        private const int FlagDelta = 1 << 4, FlagKissDrawn = 1 << 5, FlagExtrasMissing = 1 << 10, FlagChecksum = 1 << 11;
        private static int FlagStage(int stage) => 1 << stage;
        private static int FlagSync(int stage) => 1 << (6 + stage);
        private static int FlagExtrasStale(int stage) => 1 << (12 + stage);   // (one of the other skeletons out of sync at that stage)
        // (memory held besides the tapes' chunks: a frame's own objects, a body on it, a hand record being written)
        private const int FrameBytes = 256, FrameBodyBytes = 32, HandBytesGuess = 4096;

        private readonly Plugin p;
        public readonly object Gate = new();
        public readonly string Label, Folder;
        public readonly double MaxSeconds;
        public readonly long MaxBytes;
        private readonly DateTime startedUtc = DateTime.UtcNow;
        private readonly double startClock;
        private bool stopped;
        private string stopReason = string.Empty;
        private bool capHit;
        private Task<string>? write;
        private readonly List<BodyGen> gens = new();
        private readonly Dictionary<nint, BodyGen> current = new();
        private readonly List<FrameRec> frames = new();
        private readonly List<HandRec> handRecs = new();
        private readonly Dictionary<HandHold, int> holdIds = new(ReferenceEqualityComparer.Instance);
        private FrameRec? now;
        private long bytes;

        public int FrameCount => frames.Count;
        public long Bytes => bytes;

        public ArmRecorder(Plugin plugin, string label, string folder, double maxSeconds, double maxMegabytes) {
            p = plugin;
            Label = label;
            Folder = folder;
            MaxSeconds = maxSeconds;
            MaxBytes = (long)(maxMegabytes * 1048576);
            startClock = p.clock.Elapsed.TotalSeconds;
        }

        // ------------------------------------------------------------ what's kept

        /// <summary>One body as one rig and mesh: a new one when its skeleton, its surface or its capsules change.</summary>
        private sealed class BodyGen {
            public int Id;
            public nint Actor;
            public string Role = string.Empty;   // "self" (the hands' owner) or "other"
            public int ObjectIndex = -1;
            public nint Skeleton;
            public int Main;                      // the main skeleton's bones; the others' (Extra*) follow them
            public string[] Names = Array.Empty<string>();
            public int[] Parents = Array.Empty<int>();
            public float[] Local = Array.Empty<float>();   // Main x 10: the reference pose against the parent
            public float[] Bind = Array.Empty<float>();    // N x 10: model space at rest (NaN: none)
            public bool[] BindFromSkin = Array.Empty<bool>();
            public readonly Dictionary<string, int> Index = new(StringComparer.Ordinal);
            public int[] ExtraPartial = Array.Empty<int>(), ExtraIndex = Array.Empty<int>();
            public nint[] ExtraPose = Array.Empty<nint>();
            public string[] ExtraParent = Array.Empty<string>();
            public int N => Main + ExtraPartial.Length;
            public SkinCloud? Cloud;
            public SurfaceMesh? Mesh;
            public string[] SlotNames = Array.Empty<string>();
            public int[] SlotBone = Array.Empty<int>();
            public Matrix4x4[] SlotUndo = Array.Empty<Matrix4x4>();
            public float[]?[] SlotBind = Array.Empty<float[]?>();
            public BoneCapsule[] Capsules = Array.Empty<BoneCapsule>();
            public CapsuleFit[] Fits = Array.Empty<CapsuleFit>();
            public int[] Check = Array.Empty<int>();
            public readonly int[][] ArmJoints = { new[] { -1, -1, -1, -1 }, new[] { -1, -1, -1, -1 } };   // (by side: collar, upper, fore, hand)
            public ushort Race;
            public int[] StageSlot = { -1, -1, -1, -1 };
            public int StageCount;
            public int RootOff, BonesOff, DeltaOff, CheckOff, RecordFloats;
            public float[] Scratch = Array.Empty<float>();
            public int Flags;
            public readonly Tape Tape = new();
            public int Records, FirstFrame = -1;
        }

        /// <summary>Floats in 4 MB chunks: appended to, never moved.</summary>
        private sealed class Tape {
            private const int ChunkFloats = 1 << 20;
            private readonly List<float[]> chunks = new();
            public long Count;

            /// <summary>Appended; the bytes newly taken for it (a new chunk's whole size, else 0).</summary>
            public long Append(float[] from) {
                var done = 0;
                long taken = 0;
                while(done < from.Length) {
                    var chunk = (int)(Count / ChunkFloats);
                    var at = (int)(Count % ChunkFloats);
                    if(chunk == chunks.Count) {
                        chunks.Add(new float[ChunkFloats]);
                        taken += ChunkFloats * 4L;
                    }
                    var n = Math.Min(from.Length - done, ChunkFloats - at);
                    Array.Copy(from, done, chunks[chunk], at, n);
                    done += n;
                    Count += n;
                }
                return taken;
            }

            public void Read(long start, float[] into) {
                for(var i = 0; i < into.Length; i++) {
                    var at = start + i;
                    into[i] = chunks[(int)(at / ChunkFloats)][(int)(at % ChunkFloats)];
                }
            }

            public void WriteTo(Stream stream) {
                var left = Count;
                foreach(var chunk in chunks) {
                    if(left <= 0) break;
                    var n = (int)Math.Min(left, ChunkFloats);
                    stream.Write(MemoryMarshal.AsBytes(chunk.AsSpan(0, n)));
                    left -= n;
                }
            }
        }

        private sealed class FrameRec {
            public int Index, RenderFrame;
            public double T;
            public float Dt, DtReal;
            public readonly List<(BodyGen Gen, int Record)> Bodies = new();
            public readonly HandRec?[] Hands = new HandRec?[2];
            public string? Solve;   // "hands" / "afterKiss": the hand pass posed your arms this frame
        }

        private sealed class HandRec {
            public int Frame, Side, HoldId, TargetGen = -1;
            public HandHold Hold = null!;
            public ArrayBufferWriter<byte>? Buf = new(4096);
            public Utf8JsonWriter? W;
            public bool InRounds;
            public byte[]? Json;
            public (int Gen, int Tri, Vector3 Bary, int Sign) AskedHit = (-1, -1, default, 1), Accepted = (-1, -1, default, 1);
            public (int Gen, int Vertex) AskedVertex = (-1, -1), AcceptedVertex = (-1, -1);
        }

        // ------------------------------------------------------------ stopping

        public Task<string> Stop(string reason) {
            lock(Gate) return StopLocked(reason);
        }

        private Task<string> StopLocked(string reason) {
            if(stopped) return write ?? Task.FromResult("stopped");
            stopped = true;
            stopReason = reason;
            now = null;   // (a frame not finished: left out)
            if(ReferenceEquals(p.armRec, this)) p.armRec = null;
            var task = Task.Run(Write);
            write = task;
            p.armRecWrite = task;
            return task;
        }

        private void Fail(Exception ex) {
            RawLog.Error(ex, "[arm record] recording failed; stopping it");
            StopLocked($"failed: {ex.Message}");
        }

        /// <summary>The time cap where no frame commits (the plugin off, a loading screen, the bone update switched off).</summary>
        public void CheckTime() {
            lock(Gate) {
                if(stopped) return;
                var t = p.clock.Elapsed.TotalSeconds - startClock;
                if(t >= MaxSeconds) CapStop(t);
            }
        }

        private void CapStop(double t) {
            capHit = true;
            var why = FormattableString.Invariant($"cap reached ({t:0.0} s, {bytes / 1048576.0:0} MB of {MaxSeconds:0.#} s / {MaxBytes / 1048576.0:0} MB)");
            RawLog.Warning($"[arm record] {why}: stopped and writing");
            StopLocked(why);
        }

        /// <summary>A body recorded on a frame, by its character (null: not recorded on it).</summary>
        private static (BodyGen? Gen, int Record) BodyOn(FrameRec f, nint actor) {
            foreach(var b in f.Bodies) if(b.Gen.Actor == actor) return b;
            return (null, -1);
        }

        // ------------------------------------------------------------ the frame (bone update)

        /// <summary>Hooked before the hand pass: the frame begins, the bodies as the hand pass finds them.</summary>
        public void FrameIn() {
            lock(Gate) {
                if(stopped) return;
                try { FrameInLocked(); } catch(Exception ex) { Fail(ex); }
            }
        }

        private unsafe void FrameInLocked() {
            if(now != null) Commit(now);
            if(stopped) return;
            var f = new FrameRec { Index = frames.Count, RenderFrame = p.renderFrame, T = p.clock.Elapsed.TotalSeconds - startClock, Dt = p.lastDt, DtReal = p.lastDtReal };
            var self = SelfActor();
            var selfAt = self?.Address ?? 0;
            nint other0 = 0, other1 = 0;
            for(var side = 0; side < 2; side++)
                if(p.hands[side] is { World: false } h && h.Actor != 0 && h.Actor != selfAt && h.Actor != other0 && p.ObjectAlive(h.Actor)) {
                    if(other0 == 0) other0 = h.Actor;
                    else other1 = h.Actor;
                }
            bytes += FrameBytes;
            for(var k = 0; k < 3; k++) {
                var actor = k == 0 ? selfAt : k == 1 ? other0 : other1;
                if(actor == 0) continue;
                var role = k == 0 ? "self" : "other";
                var g = GenFor(actor, role, f.Index);
                if(g == null) continue;
                Array.Fill(g.Scratch, float.NaN);
                g.Flags = 0;
                ReadStage(g, InStage);
                // (what Customize+ & co did after us, as last measured: what the frame's skinning multiplies in)
                p.bodies.TryGetValue(actor, out var body);
                var delta = body?.Delta;
                var hasDelta = delta != null && delta.Length == g.Main;
                for(var b = 0; b < g.Main; b++) PutMatrix(g.Scratch, g.DeltaOff + b * 12, hasDelta ? delta![b] : Matrix4x4.Identity);
                if(hasDelta) g.Flags |= FlagDelta;
                // (posed by a kiss lately: the frame's skinning takes the body's bones as drawn last frame - SkinBoneNow)
                if(body != null && body.KissPosedFrame >= p.renderFrame - 2 && body.Drawn != null && g.Cloud?.ClimaxPosedFrame != p.renderFrame) g.Flags |= FlagKissDrawn;
                f.Bodies.Add((g, g.Records));
                bytes += FrameBodyBytes;
            }
            now = f;
        }

        /// <summary>Hooked as the hand pass starts on your arms (after the put-back, the legs and the torso's lean): the
        /// bones the arm solve starts from, and each hand's ask as it stands.</summary>
        public void Solve(HandHold?[] hands, nint actor, bool afterKiss) {
            if(!ReferenceEquals(hands, p.hands)) return;
            lock(Gate) {
                if(stopped || now is not { } f || f.RenderFrame != p.renderFrame) return;
                try {
                    var g = BodyOn(f, actor).Gen;
                    if(g == null || g.StageSlot[SolveStage] < 0) return;
                    ReadStage(g, SolveStage);
                    f.Solve = afterKiss ? "afterKiss" : "hands";
                    for(var side = 0; side < 2; side++)
                        if(hands[side] is { } hold) StartHand(f, side, hold);
                } catch(Exception ex) { Fail(ex); }
            }
        }

        public void Aim(HandHold?[] hands, int side, bool onSkin, Vector3 surface, Vector3 outward, Vector3 palm, Vector3 face, Vector3 fingers,
            Vector3? judgePalm, Vector3 judgeFace, Vector3 judgeFingers) {
            if(!ReferenceEquals(hands, p.hands)) return;
            lock(Gate) {
                if(stopped || Open(hands, side) is not { } h) return;
                try {
                    var w = Begin(h, "aim");
                    w.WriteBoolean("onSkin", onSkin);
                    Vec(w, "surface", surface);
                    Vec(w, "outward", outward);
                    Vec(w, "palm", palm);
                    Vec(w, "face", face);
                    Vec(w, "fingers", fingers);
                    if(judgePalm is { } jp) {
                        w.WriteStartObject("judged");
                        Vec(w, "palm", jp);
                        Vec(w, "face", judgeFace);
                        Vec(w, "fingers", judgeFingers);
                        w.WriteEndObject();
                    } else w.WriteNull("judged");
                    w.WriteEndObject();
                } catch(Exception ex) { Fail(ex); }
            }
        }

        public void Seat(HandHold?[] hands, int side, bool seated, Vector3 palmPosed, Vector3 palm, Vector3 judgedPalm, Vector3 face, Vector3 fingers,
            Vector3 meantFace, Vector3 meantFingers, Matrix4x4 handDelta) {
            if(!ReferenceEquals(hands, p.hands)) return;
            lock(Gate) {
                if(stopped || Open(hands, side) is not { } h) return;
                try {
                    var w = Begin(h, "seat");
                    w.WriteBoolean("seated", seated);
                    Num(w, "lift", h.Hold.SeatLift);
                    Vec2(w, "slope", h.Hold.SeatSlope);
                    Vec(w, "palmSeated", palmPosed);
                    Vec(w, "palm", palm);
                    Vec(w, "judgedPalm", judgedPalm);
                    Vec(w, "face", face);
                    Vec(w, "fingers", fingers);
                    Vec(w, "meantFace", meantFace);
                    Vec(w, "meantFingers", meantFingers);
                    Affine(w, "handDelta", handDelta);
                    w.WriteEndObject();
                } catch(Exception ex) { Fail(ex); }
            }
        }

        public void Collar(HandHold?[] hands, int side, Vector3 pivot, Quaternion wanted, Quaternion applied) {
            if(!ReferenceEquals(hands, p.hands)) return;
            lock(Gate) {
                if(stopped || Open(hands, side) is not { } h) return;
                try {
                    var w = Begin(h, "collar");
                    Vec(w, "pivot", pivot);
                    Quat(w, "wanted", wanted);
                    Quat(w, "applied", applied);
                    w.WriteEndObject();
                } catch(Exception ex) { Fail(ex); }
            }
        }

        public void Swing(HandHold?[] hands, int side, ArmAsk ask, Vector3 poleIn, Vector3 pole, Vector3 lastPole, Quaternion chestTurn, Vector3 wristTarget,
            Vector3 meantWrist, Vector3 meantFingers, Vector3 meantFace, float armNear, float armFar, ArmSwing swingBefore, bool outBefore) {
            if(!ReferenceEquals(hands, p.hands)) return;
            lock(Gate) {
                if(stopped || Open(hands, side) is not { } h) return;
                try {
                    var w = Begin(h, "swing");
                    WriteAsk(w, ask);
                    Vec(w, "poleIn", poleIn);
                    Vec(w, "pole", pole);
                    Vec(w, "lastPole", lastPole);
                    Quat(w, "chestTurn", chestTurn);
                    Vec(w, "wristTarget", wristTarget);
                    Vec(w, "meantWrist", meantWrist);
                    Vec(w, "meantFingers", meantFingers);
                    Vec(w, "meantFace", meantFace);
                    Num(w, "armNear", armNear);
                    Num(w, "armFar", armFar);
                    WriteSwing(w, "swingBefore", swingBefore);
                    w.WriteBoolean("outBefore", outBefore);
                    var hold = h.Hold;
                    w.WriteStartObject("verdict");
                    Num(w, "reachScore", hold.ReachScore);
                    w.WriteBoolean("reachOut", hold.ReachOut);
                    Num(w, "swingOff", hold.ElbowSwing);
                    Num(w, "shoulderPast", hold.ShoulderGuess);
                    Num(w, "cost", hold.ElbowSwingCost);
                    Vec(w, "costParts", hold.ElbowSwingParts);
                    WriteSwing(w, "swingAfter", hold.ElbowWay);
                    w.WriteEndObject();
                    w.WriteStartObject("predicted");
                    Vec(w, "shoulder", ask.Shoulder);
                    Vec(w, "elbow", ArmReaching.Elbow(ask, pole));
                    Vec(w, "wrist", ask.Wrist);
                    w.WriteEndObject();
                    w.WriteEndObject();
                } catch(Exception ex) { Fail(ex); }
            }
        }

        public void Round(HandHold?[] hands, int side, int round, Vector3 shoulder, Vector3 elbow, Vector3 wrist, Vector3 palmNow, Vector3 wristTarget,
            float distance, float d, Vector3 dir, Vector3 pole, Vector3 newElbow, Vector3 reached, float upper, float fore) {
            if(!ReferenceEquals(hands, p.hands)) return;
            lock(Gate) {
                if(stopped || Open(hands, side) is not { } h) return;
                try {
                    var w = h.W!;
                    if(!h.InRounds) { w.WriteStartArray("rounds"); h.InRounds = true; }
                    w.WriteStartObject();
                    w.WriteNumber("round", round);
                    Vec(w, "shoulder", shoulder);
                    Vec(w, "elbow", elbow);
                    Vec(w, "wrist", wrist);
                    Vec(w, "palmNow", palmNow);
                    Vec(w, "wristTarget", wristTarget);
                    Num(w, "distance", distance);
                    Num(w, "d", d);
                    Vec(w, "dir", dir);
                    Vec(w, "pole", pole);
                    Vec(w, "elbowTo", newElbow);
                    Vec(w, "wristTo", reached);
                    Num(w, "upper", upper);
                    Num(w, "fore", fore);
                    w.WriteEndObject();
                } catch(Exception ex) { Fail(ex); }
            }
        }

        /// <summary>Hooked as the hand pass leaves an arm (after its blend and the Customize+ cancel): its joints as written.</summary>
        public unsafe void Written(HandHold?[] hands, int side, float weight, bool cancelling, bool natural, bool grip, bool fingering, bool touch) {
            if(!ReferenceEquals(hands, p.hands)) return;
            lock(Gate) {
                if(stopped || Open(hands, side) is not { } h || now is not { } f) return;
                try {
                    var w = Begin(h, "written");
                    Num(w, "blend", weight);
                    w.WriteBoolean("cancelling", cancelling);
                    w.WriteBoolean("natural", natural);
                    w.WriteBoolean("grip", grip);
                    w.WriteBoolean("fingering", fingering);
                    w.WriteBoolean("touch", touch);
                    BodyGen? g = null;
                    foreach(var b in f.Bodies) if(b.Gen.Role == "self") { g = b.Gen; break; }
                    var pose = g != null ? Pose(g.Actor, out _) : null;
                    w.WriteStartObject("joints");
                    if(g != null && pose != null && (nint)pose->Skeleton == g.Skeleton) {
                        var joints = g.ArmJoints[side];
                        for(var k = 0; k < joints.Length; k++) {
                            var i = joints[k];
                            if(i >= 0 && i < pose->ModelPose.Length) Qs(w, ArmJointKeys[k], pose->ModelPose[i]);
                            else w.WriteNull(ArmJointKeys[k]);
                        }
                    }
                    w.WriteEndObject();
                    w.WriteEndObject();
                } catch(Exception ex) { Fail(ex); }
            }
        }

        /// <summary>Hooked after the frame's last step of ours: the bones as the frame leaves them, the checksum, and each
        /// hand's state at the end of the frame.</summary>
        public void FrameOut() {
            lock(Gate) {
                if(stopped || now is not { } f || f.RenderFrame != p.renderFrame) return;
                try {
                    foreach(var (g, _) in f.Bodies) {
                        ReadStage(g, OutStage);
                        if(g.Mesh != null && (g.Flags & FlagStage(OutStage)) != 0) {
                            var slot = g.StageSlot[OutStage];
                            for(var c = 0; c < g.Check.Length; c++)
                                if(SkinVertexAt(g, g.Scratch, slot, g.Check[c], out var at, out _)) PutVec(g.Scratch, g.CheckOff + c * 3, at);
                            g.Flags |= FlagChecksum;
                        }
                    }
                    for(var side = 0; side < 2; side++)
                        if(f.Hands[side] is { W: not null } h) EndHand(f, h);
                } catch(Exception ex) { Fail(ex); }
            }
        }

        /// <summary>Hooked after the game's own bone update returns (every plugin done with the bones): as drawn. The
        /// frame is kept.</summary>
        public void FrameDrawn() {
            lock(Gate) {
                if(stopped) return;
                if(now is not { } f || f.RenderFrame != p.renderFrame) {
                    // (no frame of ours this time - the plugin off, say: the time cap still runs)
                    if(p.clock.Elapsed.TotalSeconds - startClock >= MaxSeconds) CapStop(p.clock.Elapsed.TotalSeconds - startClock);
                    return;
                }
                try {
                    foreach(var (g, _) in f.Bodies) ReadStage(g, DrawnStage);
                    Commit(f);
                    now = null;
                } catch(Exception ex) { Fail(ex); }
            }
        }

        private void Commit(FrameRec f) {
            foreach(var (g, _) in f.Bodies) {
                g.Scratch[0] = BitConverter.Int32BitsToSingle(f.Index);
                g.Scratch[1] = BitConverter.Int32BitsToSingle(g.Flags);
                bytes += g.Tape.Append(g.Scratch);   // (counted as its chunks are taken: the memory held, not the floats used)
                g.Records++;
            }
            for(var side = 0; side < 2; side++)
                if(f.Hands[side] is { } h) {
                    Finish(h);
                    bytes += (h.Json?.Length ?? 0) - HandBytesGuess;
                }
            frames.Add(f);
            now = null;
            if(f.T >= MaxSeconds || bytes >= MaxBytes) CapStop(f.T);
        }

        // ------------------------------------------------------------ bodies

        private unsafe BodyGen? GenFor(nint actor, string role, int frame) {
            var pose = Pose(actor, out var skel);
            if(pose == null || skel == null) return null;
            p.skins.TryGetValue(actor, out var cloud);
            var mesh = cloud is { Done: true } ? cloud.Surface : null;   // (published last: the cloud's bone names, rest and capsules are whole)
            if(mesh == null) cloud = null;
            if(current.TryGetValue(actor, out var g) && g.Role == role && g.Skeleton == (nint)pose->Skeleton && g.Main == pose->Skeleton->Bones.Length &&
               g.Mesh == mesh && g.Cloud == cloud && (cloud == null || g.Capsules == cloud.Capsules) && ExtrasStill(g, skel)) return g;
            g = BuildGen(actor, role, pose, skel, cloud, mesh);
            g.FirstFrame = frame;
            bytes += g.Scratch.Length * 4L;
            gens.Add(g);
            current[actor] = g;
            return g;
        }

        private static unsafe bool ExtrasStill(BodyGen g, Skeleton* skel) {
            for(var e = 0; e < g.ExtraPartial.Length; e++) {
                var part = g.ExtraPartial[e];
                if(part >= skel->PartialSkeletonCount || (nint)skel->PartialSkeletons[part].GetHavokPose(0) != g.ExtraPose[e]) return false;
            }
            return true;
        }

        private unsafe BodyGen BuildGen(nint actor, string role, FFXIVClientStructs.Havok.Animation.Rig.hkaPose* pose, Skeleton* skel, SkinCloud? cloud, SurfaceMesh? mesh) {
            var g = new BodyGen { Id = gens.Count, Actor = actor, Role = role, Skeleton = (nint)pose->Skeleton, Cloud = cloud, Mesh = mesh };
            foreach(var o in Objects) if(o.Address == actor) { g.ObjectIndex = o.ObjectIndex; break; }
            var sk = pose->Skeleton;
            var main = g.Main = sk->Bones.Length;
            var names = new List<string>(main);
            var parents = new List<int>(main);
            for(var i = 0; i < main; i++) {
                var name = sk->Bones[i].Name.String ?? string.Empty;
                names.Add(name);
                parents.Add(i < sk->ParentIndices.Length ? sk->ParentIndices[i] : -1);
                if(name.Length > 0) g.Index.TryAdd(name, i);
            }
            g.Local = new float[main * 10];
            for(var i = 0; i < main && i < sk->ReferencePose.Length; i++) PutQs(g.Local, i * 10, sk->ReferencePose[i]);
            // the skin's bones that aren't the body's: in the character's other skeletons (face, hair, tail), the first by name
            var extraPartial = new List<int>();
            var extraIndex = new List<int>();
            var extraPose = new List<nint>();
            var extraParent = new List<string>();
            if(cloud != null) {
                Dictionary<string, (int Part, nint Pose, int Index, string Parent)>? others = null;
                foreach(var name in cloud.BoneNames) {
                    if(g.Index.ContainsKey(name)) continue;
                    if(others == null) {
                        others = new(StringComparer.Ordinal);
                        for(var part = 1; part < skel->PartialSkeletonCount; part++) {
                            var pp = skel->PartialSkeletons[part].GetHavokPose(0);
                            if(pp == null || pp->Skeleton == null || pp->Skeleton->Bones.Length > 4096) continue;
                            var bones = pp->Skeleton->Bones;
                            var pIdx = pp->Skeleton->ParentIndices;
                            for(var i = 0; i < bones.Length; i++) {
                                var n = bones[i].Name.String;
                                if(string.IsNullOrEmpty(n)) continue;
                                var parent = i < pIdx.Length && pIdx[i] >= 0 && pIdx[i] < bones.Length ? bones[pIdx[i]].Name.String ?? string.Empty : string.Empty;
                                others.TryAdd(n, (part, (nint)pp, i, parent));
                            }
                        }
                    }
                    if(!others.TryGetValue(name, out var found) || g.Index.ContainsKey(name)) continue;
                    g.Index[name] = main + extraPartial.Count;
                    names.Add(name);
                    extraPartial.Add(found.Part);
                    extraPose.Add(found.Pose);
                    extraIndex.Add(found.Index);
                    extraParent.Add(found.Parent);
                }
            }
            g.ExtraPartial = extraPartial.ToArray();
            g.ExtraIndex = extraIndex.ToArray();
            g.ExtraPose = extraPose.ToArray();
            g.ExtraParent = extraParent.ToArray();
            foreach(var parent in extraParent) parents.Add(g.Index.TryGetValue(parent, out var pi) ? pi : -1);
            g.Names = names.ToArray();
            g.Parents = parents.ToArray();
            // the bind pose: the skin's own (what its skinning undoes), else the reference pose chained
            var n0 = g.N;
            g.Bind = new float[n0 * 10];
            g.BindFromSkin = new bool[n0];
            Array.Fill(g.Bind, float.NaN);
            for(var i = 0; i < n0; i++) {
                if(cloud != null && cloud.Rest.TryGetValue(g.Names[i], out var rest)) {
                    PutTransform(g.Bind, i * 10, rest.At, rest.Turn, rest.Scale);
                    g.BindFromSkin[i] = true;
                } else if(i < main) {
                    var (at, turn, scale) = RestTransform(pose, i);
                    PutTransform(g.Bind, i * 10, at, turn, scale);
                }
            }
            // (the arm's joints as written, by side - looked up once)
            for(var side = 0; side < 2; side++)
                for(var k = 0; k < ArmJointBones.Length; k++)
                    g.ArmJoints[side][k] = g.Index.TryGetValue(ArmJointBones[k] + SideName[side], out var j) && j < main ? j : -1;
            if(cloud != null && mesh != null) {
                var slots = cloud.BoneNames.Count;
                g.SlotNames = cloud.BoneNames.ToArray();
                g.SlotBone = new int[slots];
                g.SlotUndo = new Matrix4x4[slots];
                g.SlotBind = new float[]?[slots];
                for(var s = 0; s < slots; s++) {
                    g.SlotBone[s] = g.Index.TryGetValue(g.SlotNames[s], out var b) ? b : -1;
                    // (as SkinBoneNow: the inverse of the skin's rest, or none)
                    if(cloud.Rest.TryGetValue(g.SlotNames[s], out var rest)) {
                        var bind = new float[10];
                        PutTransform(bind, 0, rest.At, rest.Turn, rest.Scale);
                        g.SlotBind[s] = bind;
                        g.SlotUndo[s] = Matrix4x4.Invert(ToMatrix(rest.At, rest.Turn, rest.Scale), out var undo) ? undo : Matrix4x4.Identity;
                    } else g.SlotUndo[s] = Matrix4x4.Identity;
                }
                g.Capsules = cloud.Capsules;
                g.Fits = cloud.CapsuleFits;
                g.Race = cloud.Race;
                // the checksum's vertices: spread evenly over the ones in a triangle that follow the body's own bones only
                var fit = new List<int>();
                for(var v = 0; v < mesh.Rest.Length; v++) {
                    if(v >= mesh.FirstTri.Length || mesh.FirstTri[v] < 0) continue;
                    var ok = true;
                    var total = 0;
                    for(var k = 0; k < SurfaceMesh.Slots; k++) {
                        var w = mesh.Weights[v * SurfaceMesh.Slots + k];
                        if(w == 0) continue;
                        int s = mesh.Bones[v * SurfaceMesh.Slots + k];
                        if(s >= slots || g.SlotBone[s] < 0 || g.SlotBone[s] >= main) { ok = false; break; }
                        total += w;
                    }
                    if(ok && total > 2.55f) fit.Add(v);
                }
                var count = Math.Min(ChecksumVertices, fit.Count);
                g.Check = new int[count];
                for(var c = 0; c < count; c++) g.Check[c] = fit[(int)((long)c * fit.Count / count)];
            }
            // the record's layout
            g.StageSlot = new[] { 0, -1, 1, 2 };
            if(role == "self") g.StageSlot = new[] { 0, 1, 2, 3 };
            g.StageCount = role == "self" ? 4 : 3;
            g.RootOff = 2;
            g.BonesOff = g.RootOff + g.StageCount * 10;
            g.DeltaOff = g.BonesOff + g.StageCount * g.N * 10;
            g.CheckOff = g.DeltaOff + g.Main * 12;
            g.RecordFloats = g.CheckOff + g.Check.Length * 3;
            g.Scratch = new float[g.RecordFloats];
            var skin = mesh != null ? $"{mesh.Rest.Length} vertices, {mesh.TriCount} triangles, {g.Capsules.Length} capsules" : "no surface yet";
            RawLog.Information(FormattableString.Invariant($"[arm record] body {g.Id} ({role}): {g.Main} bones + {g.ExtraPartial.Length} of other skeletons, {skin}; {g.RecordFloats * 4 / 1024.0:0.0} KB a frame"));
            return g;
        }

        private unsafe void ReadStage(BodyGen g, int stage) {
            var slot = g.StageSlot[stage];
            if(slot < 0) return;
            var pose = Pose(g.Actor, out var skel);
            if(pose == null || skel == null || (nint)pose->Skeleton != g.Skeleton || pose->ModelPose.Length < g.Main) return;
            var s = g.Scratch;
            if(Root(g.Actor, out var at, out var turn, out var scale)) PutTransform(s, g.RootOff + slot * 10, at, turn, scale);
            var o = g.BonesOff + slot * g.N * 10;
            for(var i = 0; i < g.Main; i++) PutQs(s, o + i * 10, pose->ModelPose[i]);
            for(var e = 0; e < g.ExtraPartial.Length; e++) {
                var part = g.ExtraPartial[e];
                var pp = part < skel->PartialSkeletonCount ? skel->PartialSkeletons[part].GetHavokPose(0) : null;
                if(pp == null || (nint)pp != g.ExtraPose[e] || g.ExtraIndex[e] >= pp->ModelPose.Length) { g.Flags |= FlagExtrasMissing; continue; }
                PutQs(s, o + (g.Main + e) * 10, pp->ModelPose[g.ExtraIndex[e]]);
                if(pp->ModelInSync == 0) g.Flags |= FlagExtrasStale(stage);
            }
            g.Flags |= FlagStage(stage);
            if(pose->ModelInSync != 0) g.Flags |= FlagSync(stage);
        }

        // ------------------------------------------------------------ hands

        /// <summary>This frame's record of a hand of yours, still being written - only for the hold it was started for.</summary>
        private HandRec? Open(HandHold?[] hands, int side) {
            var f = now;
            if(f == null || f.RenderFrame != p.renderFrame) return null;
            return f.Hands[side] is { W: not null } h && ReferenceEquals(hands[side], h.Hold) ? h : null;
        }

        private static Utf8JsonWriter Begin(HandRec h, string name) {
            var w = h.W!;
            if(h.InRounds) { w.WriteEndArray(); h.InRounds = false; }
            w.WriteStartObject(name);
            return w;
        }

        private static void Finish(HandRec h) {
            if(h.W is not { } w) return;
            if(h.InRounds) { w.WriteEndArray(); h.InRounds = false; }
            w.WriteEndObject();
            w.Flush();
            h.Json = h.Buf!.WrittenSpan.ToArray();
            w.Dispose();
            h.W = null;
            h.Buf = null;
        }

        private int GenOf(nint actor, SurfaceMesh? mesh) =>
            mesh != null && current.TryGetValue(actor, out var g) && g.Mesh == mesh ? g.Id : -1;

        /// <summary>A skin point of a cloud as the surface's vertex it's kept as (-1: none, or another surface).</summary>
        private (int Gen, int Vertex) PointVertex(nint actor, SkinCloud? cloud, int point) {
            if(cloud == null || point < 0 || !current.TryGetValue(actor, out var g) || g.Mesh == null || cloud.Surface != g.Mesh || point >= cloud.Vertices.Count) return (-1, -1);
            var v = cloud.Vertices[point].Surf;
            return v >= 0 ? (g.Id, v) : (-1, -1);
        }

        private void StartHand(FrameRec f, int side, HandHold hold) {
            if(!holdIds.TryGetValue(hold, out var id)) holdIds[hold] = id = holdIds.Count;
            var h = new HandRec { Frame = f.Index, Side = side, HoldId = id, Hold = hold };
            h.W = new Utf8JsonWriter(h.Buf!);
            f.Hands[side] = h;
            handRecs.Add(h);
            bytes += HandBytesGuess;
            var target = hold.World ? "world" : hold.Actor == 0 ? "none" : BodyOn(f, hold.Actor).Gen is { } tg ? tg.Role : "unrecorded";
            if(target is "self" or "other") h.TargetGen = current[hold.Actor].Id;
            // (a click's own side is the camera's - which way the triangle faced it - not the skin's: its facing taken as the mesh has it)
            h.AskedHit = (GenOf(hold.Actor, hold.ClickedHit.Mesh), hold.ClickedHit.Mesh != null ? hold.ClickedHit.Tri : -1, hold.ClickedHit.Bary, 1);
            h.AskedVertex = PointVertex(hold.Actor, hold.ClickedCloud, hold.ClickedVertex);
            var w = h.W;
            w.WriteStartObject();
            w.WriteNumber("frame", f.Index);
            w.WriteNumber("side", side);
            w.WriteNumber("hold", id);
            var def = ZoneDef.All[hold.Zone];
            w.WriteNumber("zone", hold.Zone);
            w.WriteString("zoneName", def.Name);
            w.WriteString("zoneKind", def.Kind.ToString());
            w.WriteString("target", target);
            w.WriteNumber("targetGen", h.TargetGen);
            w.WriteStartObject("start");
            Num(w, "weight", hold.Weight);
            WriteFlags(w, hold);
            w.WriteBoolean("cheap", p.handsCheapNow);
            w.WriteStartObject("asked");
            w.WriteNumber("point", hold.ClickedVertex);
            Hit(w, "hit", h.AskedHit);
            w.WriteNumber("hitCameraSide", hold.ClickedHit.Side);
            VertexRef(w, "vertex", h.AskedVertex);
            w.WriteNumber("slidePoint", hold.SlideTo);
            Hit(w, "slideHit", (GenOf(hold.Actor, hold.SlideHit.Mesh), hold.SlideHit.Mesh != null ? hold.SlideHit.Tri : -1, hold.SlideHit.Bary, 1));
            w.WriteNumber("slideHitCameraSide", hold.SlideHit.Side);
            VertexRef(w, "slideVertex", PointVertex(hold.Actor, hold.SlideCloud, hold.SlideTo));
            w.WriteEndObject();
            Hit(w, "anchor", (GenOf(hold.Actor, hold.SurfMesh), hold.SurfTri, hold.SurfBary, hold.SurfSign));
            Vec(w, "spotWorld", hold.SurfaceWorld);
            Vec(w, "outwardWorld", hold.OutwardWorld);
            Vec(w, "upWorld", hold.UpWorld);
            WriteKept(w, hold);
            w.WriteEndObject();
        }

        private void EndHand(FrameRec f, HandRec h) {
            var hold = h.Hold;
            var w = Begin(h, "end");
            Num(w, "weight", hold.Weight);
            w.WriteBoolean("released", !ReferenceEquals(p.hands[h.Side], hold));
            WriteFlags(w, hold);
            h.Accepted = (GenOf(hold.Actor, hold.SurfMesh), hold.SurfTri, hold.SurfBary, hold.SurfSign);
            h.AcceptedVertex = PointVertex(hold.Actor, hold.ClickedCloud, hold.ClickedVertex);
            w.WriteStartObject("accepted");
            w.WriteNumber("point", hold.ClickedVertex);
            Hit(w, "anchor", h.Accepted);
            VertexRef(w, "vertex", h.AcceptedVertex);
            w.WriteBoolean("sheet", hold.SurfSheet);
            Vec(w, "spotNow", hold.SurfSpotNow);
            Vec(w, "facingNow", hold.SurfFacingNow);
            Vec(w, "askedNow", hold.SurfHitNow);
            w.WriteEndObject();
            w.WriteStartObject("verdict");
            Num(w, "reachScore", hold.ReachScore);
            w.WriteBoolean("reachOut", hold.ReachOut);
            Num(w, "reachBackFor", hold.ReachBackFor);
            Num(w, "farFor", hold.FarFor);
            Num(w, "judgedScore", hold.JudgedScore);
            Num(w, "judgedShort", hold.JudgedShort);
            Num(w, "judgedNear", hold.JudgedNear);
            Num(w, "judgedPast", hold.JudgedPast);
            Vec(w, "judgedWristWorld", hold.JudgedWrist);
            Vec(w, "judgedFingersWorld", hold.JudgedFingers);
            Vec(w, "judgedFaceWorld", hold.JudgedFace);
            Num(w, "judgedUndo", hold.JudgedUndo);
            Num(w, "slideThere", hold.SlideThere);
            w.WriteBoolean("slideTaken", hold.SlideTaken);
            Num(w, "swingOff", hold.ElbowSwing);
            Num(w, "shoulderPast", hold.ShoulderGuess);
            Num(w, "cost", hold.ElbowSwingCost);
            Vec(w, "costParts", hold.ElbowSwingParts);
            w.WriteNumber("swingFrame", hold.SwingFrame - p.renderFrame);
            Num(w, "reachGateScore", hold.ReachGateScore);
            Num(w, "wristBend", hold.WristBend);
            w.WriteEndObject();
            Vec(w, "targetWorld", hold.TargetWorld);
            w.WriteNumber("targetFrame", hold.TargetFrame - p.renderFrame);
            Vec(w, "intendedPalmWorld", hold.IntendedPalm);
            WriteKept(w, hold);
            w.WriteStartObject("notes");
            w.WriteString("reachWhy", hold.ReachWhy);
            w.WriteString("awayWhy", hold.AwayWhy);
            w.WriteString("landed", hold.LandedHow);
            w.WriteString("reachGateWhen", hold.ReachGateWhen);
            w.WriteString("reachMove", hold.ReachMoveNote);
            w.WriteEndObject();
            w.WriteEndObject();
            Finish(h);
        }

        private static void WriteFlags(Utf8JsonWriter w, HandHold hold) {
            w.WriteStartObject("flags");
            w.WriteBoolean("releasing", hold.Releasing);
            w.WriteBoolean("away", hold.Away);
            w.WriteBoolean("reachOut", hold.ReachOut);
            w.WriteBoolean("slap", hold.Slap);
            w.WriteBoolean("slapHit", hold.SlapHit);
            w.WriteBoolean("pat", hold.Pat);
            w.WriteBoolean("test", hold.Test);
            w.WriteBoolean("leash", hold.Leash);
            w.WriteBoolean("loose", hold.Loose);
            w.WriteBoolean("finger", hold.Finger);
            w.WriteBoolean("partner", hold.Partner);
            w.WriteBoolean("world", hold.World);
            w.WriteBoolean("stroking", hold.Stroking);
            w.WriteBoolean("ownBody", hold.OwnBody);
            w.WriteBoolean("hasTarget", hold.HasTarget);
            w.WriteBoolean("sliding", hold.Way.Sliding);
            w.WriteBoolean("reachMoveDue", hold.ReachMoveDue);
            w.WriteBoolean("reachSearchDue", hold.ReachSearchDue);
            w.WriteEndObject();
        }

        /// <summary>What the hold keeps from frame to frame (what a replay starts each frame from).</summary>
        private void WriteKept(Utf8JsonWriter w, HandHold hold) {
            w.WriteStartObject("kept");
            Vec(w, "pole", hold.Pole);
            Vec(w, "chestPole", hold.ChestPole);
            Quat(w, "collar", hold.Shoulder);
            WriteSwing(w, "swing", hold.ElbowWay);
            Vec(w, "smoothFace", hold.SmoothFace);
            Vec(w, "smoothFingers", hold.SmoothFingers);
            Vec(w, "spotLag", hold.SpotLag);
            Vec(w, "spotLagSpeed", hold.SpotLagSpeed);
            Vec(w, "facingFrom", hold.FacingFrom);
            Num(w, "facingBlend", hold.FacingBlend);
            Num(w, "seatLift", hold.SeatLift);
            Vec2(w, "seatSlope", hold.SeatSlope);
            Num(w, "roll", hold.Roll);
            w.WriteBoolean("hasRoll", hold.HasRoll);
            Num(w, "elbowTwist", hold.ElbowTwist);
            Num(w, "handDistance", hold.Distance(p.config));
            Num(w, "reachDueFor", hold.ReachDueFor);
            w.WriteNumber("reachDueFrames", hold.ReachDueFrames);
            w.WriteNumber("reachMoved", hold.ReachMoved);
            w.WriteStartObject("handWay");
            w.WriteString("shape", hold.Way.Now.Preset?.Name);
            w.WriteNumber("shapeSide", hold.Way.Now.Side);
            w.WriteBoolean("carried", hold.Way.Now.Gate);
            w.WriteString("shapeFrom", hold.Way.From.Preset?.Name);
            Num(w, "turned", hold.Way.Turned);
            w.WriteNumber("turnSign", hold.Way.TurnSign);
            w.WriteNumber("wristSign", hold.Way.WristSign);
            Num(w, "otherFor", hold.Way.OtherFor);
            w.WriteBoolean("started", hold.Way.Started);
            w.WriteEndObject();
            w.WriteEndObject();
        }

        private static void WriteSwing(Utf8JsonWriter w, string name, ArmSwing s) {
            w.WriteStartObject(name);
            Vec(w, "way", s.Way);
            Vec(w, "goalWay", s.GoalWay);
            w.WriteBoolean("has", s.Has);
            Num(w, "jumpWait", s.JumpWait);
            Num(w, "rate", s.Rate);
            w.WriteEndObject();
        }

        private static void WriteAsk(Utf8JsonWriter w, ArmAsk a) {
            w.WriteStartObject("ask");
            Vec(w, "shoulder", a.Shoulder);
            Vec(w, "dir", a.Dir);
            Num(w, "d", a.D);
            Num(w, "upper", a.Upper);
            Num(w, "fore", a.Fore);
            Num(w, "short", a.Short);
            Vec(w, "fingerWay", a.FingerWay);
            Vec(w, "palmFace", a.PalmFace);
            w.WriteBoolean("wristModel", a.WristModel);
            Vec(w, "handFingers", a.HandFingers);
            Vec(w, "handNormal", a.HandNormal);
            w.WriteBoolean("shoulderRange", a.ShoulderRange);
            w.WriteStartObject("shoulderBox");
            Num(w, "twistMin", a.ShoulderBox.TwistMin);
            Num(w, "twistMax", a.ShoulderBox.TwistMax);
            Vec2(w, "bendMin", a.ShoulderBox.BendMin);
            Vec2(w, "bendMax", a.ShoulderBox.BendMax);
            w.WriteEndObject();
            Num(w, "shoulderRoom", a.ShoulderRoom);
            Quat(w, "upperRest", a.UpperRest);
            Quat(w, "collarTurn", a.CollarTurn);
            Vec(w, "alongLocal", a.AlongLocal);
            Vec(w, "frontLocal", a.FrontLocal);
            Vec(w, "forward", a.Forward);
            w.WriteStartArray("capsules");
            foreach(var (ca, cb, r) in a.Capsules) {
                w.WriteStartArray();
                NumValue(w, ca.X); NumValue(w, ca.Y); NumValue(w, ca.Z);
                NumValue(w, cb.X); NumValue(w, cb.Y); NumValue(w, cb.Z);
                NumValue(w, r);
                w.WriteEndArray();
            }
            w.WriteEndArray();
            w.WriteBoolean("skinGap", a.SkinGap != null);
            Num(w, "upperR", a.UpperR);
            Num(w, "foreR", a.ForeR);
            Num(w, "shoulderZone", a.ShoulderZone);
            Num(w, "touchAllowed", a.TouchAllowed);
            Vec(w, "wrist", a.Wrist);
            w.WriteEndObject();
        }

        // ------------------------------------------------------------ skinning (the plugin's formula, on recorded bones)

        private static Matrix4x4 BoneMatrix(float[] rec, int o) =>
            ToMatrix(new Vector3(rec[o], rec[o + 1], rec[o + 2]), new Quaternion(rec[o + 3], rec[o + 4], rec[o + 5], rec[o + 6]), new Vector3(rec[o + 7], rec[o + 8], rec[o + 9]));

        private static Matrix4x4 DeltaMatrix(float[] rec, int o) =>
            new(rec[o], rec[o + 1], rec[o + 2], 0, rec[o + 3], rec[o + 4], rec[o + 5], 0, rec[o + 6], rec[o + 7], rec[o + 8], 0, rec[o + 9], rec[o + 10], rec[o + 11], 1);

        /// <summary>A surface vertex skinned on a record's bones at a stage slot (SurfaceVertexNow's sum, uncached).</summary>
        private static bool SkinVertexAt(BodyGen g, float[] rec, int slot, int v, out Vector3 at, out Vector3 normal) {
            at = normal = default;
            var mesh = g.Mesh;
            if(mesh == null || slot < 0 || (uint)v >= (uint)mesh.Rest.Length) return false;
            var sum = Vector3.Zero;
            var facing = Vector3.Zero;
            var total = 0f;
            for(var k = 0; k < SurfaceMesh.Slots; k++) {
                var w = mesh.Weights[v * SurfaceMesh.Slots + k];
                if(w == 0) continue;
                int s = mesh.Bones[v * SurfaceMesh.Slots + k];
                if(s >= g.SlotBone.Length) continue;
                var b = g.SlotBone[s];
                if(b < 0) continue;
                var o = g.BonesOff + slot * g.N * 10 + b * 10;
                if(!float.IsFinite(rec[o])) continue;
                var m = g.SlotUndo[s] * BoneMatrix(rec, o) * (b < g.Main ? DeltaMatrix(rec, g.DeltaOff + b * 12) : Matrix4x4.Identity);
                sum += Vector3.Transform(mesh.Rest[v], m) * w;
                facing += Vector3.TransformNormal(mesh.Normal[v], m) * w;
                total += w;
            }
            if(total <= 2.55f) return false;
            at = sum / total;
            normal = facing.LengthSquared() > 1e-10f ? Vector3.Normalize(facing) : Vector3.Zero;
            return true;
        }

        private static bool SpotAt(BodyGen g, float[] rec, int slot, int tri, Vector3 bary, int sign, out Vector3 at, out Vector3 facing) {
            at = facing = default;
            var mesh = g.Mesh;
            if(mesh == null || (uint)tri >= (uint)mesh.TriCount) return false;
            if(!SkinVertexAt(g, rec, slot, mesh.Tri[tri * 3], out var a, out var na) || !SkinVertexAt(g, rec, slot, mesh.Tri[tri * 3 + 1], out var b, out var nb) ||
               !SkinVertexAt(g, rec, slot, mesh.Tri[tri * 3 + 2], out var c, out var nc)) return false;
            at = a * bary.X + b * bary.Y + c * bary.Z;
            var n = na * bary.X + nb * bary.Y + nc * bary.Z;
            if(n.LengthSquared() < 1e-8f) n = Vector3.Cross(b - a, c - a);
            facing = SafeNormal(n * sign, Vector3.UnitZ);
            return float.IsFinite(at.X + at.Y + at.Z);
        }

        // ------------------------------------------------------------ writing (in the background, after the stop)

        private string Write() {
            try {
                Directory.CreateDirectory(Folder);
                var files = new List<string>();
                var hashes = new Dictionary<int, (string Geometry, string Rig)>();
                // (a body made on a frame that was never kept - stopped mid-frame: left out, no files)
                var kept = gens.FindAll(g => g.Records > 0);
                foreach(var g in kept) hashes[g.Id] = WriteBody(g, files);
                WriteFrames(files);
                WriteHands(files);
                WriteHeader(files, hashes, kept);
                var seconds = frames.Count > 0 ? frames[^1].T : 0;
                var summary = FormattableString.Invariant($"{Folder}: {frames.Count} frames, {seconds:0.0} s, {kept.Count} bodies, {bytes / 1048576.0:0.0} MB ({stopReason})");
                RawLog.Information($"[arm record] written {summary}");
                return summary;
            } catch(Exception ex) {
                RawLog.Error(ex, "[arm record] writing the recording failed");
                return $"failed to write {Folder}: {ex.Message}";
            }
        }

        private (string Geometry, string Rig) WriteBody(BodyGen g, List<string> files) {
            var geometry = string.Empty;
            var arrays = new List<(string Name, string Type, int Components, int Count, long Offset, long Bytes)>();
            if(g.Mesh is { } mesh) {
                var binName = $"body-{g.Id}.bin";
                using var fs = File.Create(Path.Combine(Folder, binName));
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                long offset = 0;
                void Put<T>(string name, string type, int components, T[] data) where T : unmanaged {
                    var raw = MemoryMarshal.AsBytes(data.AsSpan());
                    fs.Write(raw);
                    hash.AppendData(raw);
                    // (the count of elements, each `components` scalars of `type` - from the bytes: a Vector3[] is already one a vertex)
                    var scalar = type switch { "f32" or "i32" => 4, "u16" => 2, _ => 1 };
                    arrays.Add((name, type, components, raw.Length / (scalar * components), offset, raw.Length));
                    offset += raw.Length;
                    var pad = (int)((4 - offset % 4) % 4);
                    if(pad > 0) {
                        var zero = new byte[pad];
                        fs.Write(zero);
                        hash.AppendData(zero);
                        offset += pad;
                    }
                }
                Put("rest", "f32", 3, mesh.Rest);
                Put("normal", "f32", 3, mesh.Normal);
                Put("slots", "u16", SurfaceMesh.Slots, mesh.Bones);
                Put("weights", "u8", SurfaceMesh.Slots, mesh.Weights);
                Put("kind", "u8", 1, mesh.Kind);
                Put("area", "u8", 1, mesh.Area);
                Put("armSide", "u8", 1, mesh.ArmSide);
                Put("ownSkin", "u8", 1, mesh.OwnSkin);
                Put("model", "i32", 1, mesh.Model);
                Put("point", "i32", 1, mesh.Point);
                Put("weld", "i32", 1, mesh.Weld);
                Put("piece", "i32", 1, mesh.Piece);
                Put("triangles", "i32", 3, mesh.Tri);
                Put("pieceSign", "i8", 1, mesh.Sign);
                Put("pieceSheet", "u8", 1, mesh.Sheet);
                geometry = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
                files.Add(binName);
            }
            // the rig's hash: names, parents, reference and bind pose
            string rig;
            using(var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256)) {
                for(var i = 0; i < g.N; i++) {
                    hash.AppendData(Encoding.UTF8.GetBytes(g.Names[i]));
                    hash.AppendData(new byte[] { 0 });
                    hash.AppendData(BitConverter.GetBytes(g.Parents[i]));
                }
                hash.AppendData(MemoryMarshal.AsBytes(g.Local.AsSpan()));
                hash.AppendData(MemoryMarshal.AsBytes(g.Bind.AsSpan()));
                rig = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
            }
            var poseName = $"pose-{g.Id}.bin";
            using(var fs = File.Create(Path.Combine(Folder, poseName))) g.Tape.WriteTo(fs);
            files.Add(poseName);
            var jsonName = $"body-{g.Id}.json";
            using(var fs = File.Create(Path.Combine(Folder, jsonName)))
            using(var w = new Utf8JsonWriter(fs, new JsonWriterOptions { Indented = true })) {
                w.WriteStartObject();
                w.WriteString("format", "linkik-fixture-body");
                w.WriteNumber("version", FormatVersion);
                w.WriteNumber("gen", g.Id);
                w.WriteString("role", g.Role);
                w.WriteNumber("objectIndex", g.ObjectIndex);
                w.WriteNumber("race", g.Race);
                w.WriteNumber("firstFrame", g.FirstFrame);
                w.WriteNumber("records", g.Records);
                w.WriteString("rigHash", rig);
                w.WriteStartArray("stages");
                for(var st = 0; st < Stages; st++) if(g.StageSlot[st] >= 0) w.WriteStringValue(StageNames[st]);
                w.WriteEndArray();
                w.WriteStartObject("bones");
                w.WriteNumber("count", g.N);
                w.WriteNumber("main", g.Main);
                w.WriteStartArray("list");
                for(var i = 0; i < g.N; i++) {
                    w.WriteStartObject();
                    w.WriteString("name", g.Names[i]);
                    w.WriteNumber("parent", g.Parents[i]);
                    if(i < g.Main) {
                        w.WriteNumber("skeleton", 0);
                        w.WriteNumber("skeletonIndex", i);
                        Transform(w, "local", g.Local, i * 10);
                    } else {
                        var e = i - g.Main;
                        w.WriteNumber("skeleton", g.ExtraPartial[e]);
                        w.WriteNumber("skeletonIndex", g.ExtraIndex[e]);
                        w.WriteString("parentName", g.ExtraParent[e]);
                        w.WriteNull("local");
                    }
                    Transform(w, "bind", g.Bind, i * 10);
                    w.WriteString("bindFrom", g.BindFromSkin[i] ? "skin" : "reference");
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
                w.WriteStartObject("record");
                w.WriteNumber("floats", g.RecordFloats);
                w.WriteNumber("bytes", g.RecordFloats * 4);
                w.WriteNumber("rootOffset", g.RootOff);
                w.WriteNumber("bonesOffset", g.BonesOff);
                w.WriteNumber("deltaOffset", g.DeltaOff);
                w.WriteNumber("checksumOffset", g.CheckOff);
                w.WriteNumber("checksumCount", g.Check.Length);
                w.WriteEndObject();
                if(g.Mesh is { } m) {
                    w.WriteStartObject("skin");
                    w.WriteStartArray("slots");
                    for(var s = 0; s < g.SlotNames.Length; s++) {
                        w.WriteStartObject();
                        w.WriteString("name", g.SlotNames[s]);
                        w.WriteNumber("bone", g.SlotBone[s]);
                        if(g.SlotBind[s] is { } bind) Transform(w, "bind", bind, 0);
                        else w.WriteNull("bind");
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                    w.WriteStartObject("mesh");
                    w.WriteString("file", $"body-{g.Id}.bin");
                    w.WriteString("geometryHash", geometry);
                    w.WriteNumber("vertices", m.Rest.Length);
                    w.WriteNumber("triangles", m.TriCount);
                    w.WriteNumber("pieces", m.PieceCount);
                    w.WriteNumber("slotsPerVertex", SurfaceMesh.Slots);
                    w.WriteStartArray("arrays");
                    foreach(var a in arrays) {
                        w.WriteStartObject();
                        w.WriteString("name", a.Name);
                        w.WriteString("type", a.Type);
                        w.WriteNumber("components", a.Components);
                        w.WriteNumber("count", a.Count);
                        w.WriteNumber("offset", a.Offset);
                        w.WriteNumber("bytes", a.Bytes);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                    w.WriteStartObject("kindNames");
                    foreach(ZoneKind k in Enum.GetValues(typeof(ZoneKind))) w.WriteString(((int)k).ToString(System.Globalization.CultureInfo.InvariantCulture), k.ToString());
                    w.WriteString("255", "none");
                    w.WriteEndObject();
                    w.WriteStartObject("areaNames");
                    foreach(TouchArea k in Enum.GetValues(typeof(TouchArea))) w.WriteString(((int)k).ToString(System.Globalization.CultureInfo.InvariantCulture), k.ToString());
                    w.WriteEndObject();
                    w.WriteEndObject();
                    w.WriteStartArray("capsules");
                    for(var c = 0; c < g.Capsules.Length; c++) {
                        var cap = g.Capsules[c];
                        w.WriteStartObject();
                        w.WriteNumber("slot", cap.Bone);
                        w.WriteNumber("bone", (uint)cap.Bone < (uint)g.SlotBone.Length ? g.SlotBone[cap.Bone] : -1);
                        Vec(w, "a", cap.A);
                        Vec(w, "b", cap.B);
                        Num(w, "radius", cap.Radius);
                        if(c < g.Fits.Length) {
                            w.WriteStartObject("fit");
                            Num(w, "p10", g.Fits[c].P10);
                            Num(w, "p50", g.Fits[c].P50);
                            Num(w, "p90", g.Fits[c].P90);
                            w.WriteEndObject();
                        } else w.WriteNull("fit");
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                    w.WriteStartArray("checksumVertices");
                    foreach(var v in g.Check) w.WriteNumberValue(v);
                    w.WriteEndArray();
                    w.WriteEndObject();
                } else w.WriteNull("skin");
                w.WriteEndObject();
            }
            files.Add(jsonName);
            return (geometry, rig);
        }

        private void WriteFrames(List<string> files) {
            using var fs = File.Create(Path.Combine(Folder, "frames.jsonl"));
            foreach(var f in frames) {
                using(var w = new Utf8JsonWriter(fs)) {
                    w.WriteStartObject();
                    w.WriteNumber("frame", f.Index);
                    w.WriteNumber("renderFrame", f.RenderFrame);
                    w.WriteNumber("t", f.T);
                    Num(w, "dt", f.Dt);
                    Num(w, "dtReal", f.DtReal);
                    w.WriteStartArray("bodies");
                    foreach(var (g, record) in f.Bodies) {
                        w.WriteStartObject();
                        w.WriteNumber("gen", g.Id);
                        w.WriteNumber("record", record);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                    if(f.Solve != null) w.WriteString("solve", f.Solve);
                    else w.WriteNull("solve");
                    w.WriteStartArray("hands");
                    for(var side = 0; side < 2; side++) if(f.Hands[side]?.Json != null) w.WriteNumberValue(side);
                    w.WriteEndArray();
                    w.WriteEndObject();
                }
                fs.WriteByte((byte)'\n');
            }
            files.Add("frames.jsonl");
        }

        private void WriteHands(List<string> files) {
            using var fs = File.Create(Path.Combine(Folder, "hands.jsonl"));
            var scratch = new Dictionary<int, float[]>();
            var tail = new ArrayBufferWriter<byte>(1024);
            foreach(var h in handRecs) {
                if(h.Json == null || h.Frame >= frames.Count) continue;
                // the spots asked for and taken, skinned on the target's bones as the hand pass had them, and as the frame left them
                tail.Clear();
                using(var w = new Utf8JsonWriter(tail)) {
                    w.WriteStartObject();
                    var f = frames[h.Frame];
                    (BodyGen? Gen, int Record) body = (null, -1);
                    foreach(var b in f.Bodies) if(b.Gen.Id == h.TargetGen) body = b;
                    if(body.Gen is { Mesh: not null } g) {
                        if(!scratch.TryGetValue(g.Id, out var rec)) scratch[g.Id] = rec = new float[g.RecordFloats];
                        g.Tape.Read((long)body.Record * g.RecordFloats, rec);
                        var flags = BitConverter.SingleToInt32Bits(rec[1]);
                        var passStage = g.StageSlot[SolveStage] >= 0 && (flags & FlagStage(SolveStage)) != 0 ? SolveStage : InStage;
                        w.WriteString("passStage", StageNames[passStage]);
                        foreach(var (key, stage) in new[] { ("atPass", passStage), ("atOut", OutStage) }) {
                            w.WriteStartObject(key);
                            var slot = (flags & FlagStage(stage)) != 0 ? g.StageSlot[stage] : -1;
                            SkinnedSpot(w, "asked", g, rec, slot, h.AskedHit);
                            SkinnedVertex(w, "askedVertex", g, rec, slot, h.AskedVertex);
                            SkinnedSpot(w, "accepted", g, rec, slot, h.Accepted);
                            SkinnedVertex(w, "acceptedVertex", g, rec, slot, h.AcceptedVertex);
                            w.WriteEndObject();
                        }
                    }
                    w.WriteEndObject();
                }
                // (the record's own object, then this as its "skinned")
                fs.Write(h.Json.AsSpan(0, h.Json.Length - 1));
                fs.Write(",\"skinned\":"u8);
                fs.Write(tail.WrittenSpan);
                fs.Write("}\n"u8);
            }
            files.Add("hands.jsonl");
        }

        private static void SkinnedSpot(Utf8JsonWriter w, string name, BodyGen g, float[] rec, int slot, (int Gen, int Tri, Vector3 Bary, int Sign) hit) {
            if(hit.Gen != g.Id || hit.Tri < 0 || slot < 0 || !SpotAt(g, rec, slot, hit.Tri, hit.Bary, hit.Sign, out var at, out var facing)) { w.WriteNull(name); return; }
            w.WriteStartObject(name);
            Vec(w, "at", at);
            Vec(w, "normal", facing);
            w.WriteEndObject();
        }

        private static void SkinnedVertex(Utf8JsonWriter w, string name, BodyGen g, float[] rec, int slot, (int Gen, int Vertex) v) {
            if(v.Gen != g.Id || v.Vertex < 0 || slot < 0 || !SkinVertexAt(g, rec, slot, v.Vertex, out var at, out var normal)) { w.WriteNull(name); return; }
            w.WriteStartObject(name);
            Vec(w, "at", at);
            Vec(w, "normal", normal);
            w.WriteEndObject();
        }

        private void WriteHeader(List<string> files, Dictionary<int, (string Geometry, string Rig)> hashes, List<BodyGen> kept) {
            using var fs = File.Create(Path.Combine(Folder, "header.json"));
            using var w = new Utf8JsonWriter(fs, new JsonWriterOptions { Indented = true });
            var cfg = p.config;
            w.WriteStartObject();
            w.WriteString("format", "linkik-fixture");
            w.WriteNumber("version", FormatVersion);
            w.WriteString("label", Label);
            w.WriteStartObject("writer");
            w.WriteString("name", "Slappy & Grabby");
            w.WriteString("version", typeof(Plugin).Assembly.GetName().Version?.ToString() ?? string.Empty);
            w.WriteEndObject();
            w.WriteString("startedUtc", startedUtc.ToString("O"));
            w.WriteNumber("frames", frames.Count);
            w.WriteNumber("seconds", frames.Count > 0 ? frames[^1].T : 0);
            w.WriteString("stopReason", stopReason);
            w.WriteStartObject("caps");
            w.WriteNumber("seconds", MaxSeconds);
            w.WriteNumber("megabytes", MaxBytes / 1048576.0);
            w.WriteBoolean("hit", capHit);
            w.WriteEndObject();
            w.WriteStartArray("bodies");
            foreach(var g in kept) {
                w.WriteStartObject();
                w.WriteNumber("gen", g.Id);
                w.WriteString("role", g.Role);
                w.WriteNumber("objectIndex", g.ObjectIndex);
                w.WriteNumber("firstFrame", g.FirstFrame);
                w.WriteNumber("records", g.Records);
                w.WriteString("body", $"body-{g.Id}.json");
                w.WriteString("pose", $"pose-{g.Id}.bin");
                if(g.Mesh != null) w.WriteString("mesh", $"body-{g.Id}.bin");
                else w.WriteNull("mesh");
                w.WriteString("geometryHash", hashes[g.Id].Geometry);
                w.WriteString("rigHash", hashes[g.Id].Rig);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartArray("files");
            foreach(var f in files) w.WriteStringValue(f);
            w.WriteStringValue("header.json");
            w.WriteEndArray();
            // (what bears on the arm: the writer's own settings and constants, by its own names)
            w.WriteStartObject("settings");
            w.WriteBoolean("SurfaceSkin", cfg.SurfaceSkin);
            w.WriteBoolean("SnapToSkin", cfg.SnapToSkin);
            w.WriteBoolean("AvoidBody", cfg.AvoidBody);
            w.WriteBoolean("CancelArmChanges", cfg.CancelArmChanges);
            w.WriteBoolean("SteadyElbows", cfg.SteadyElbows);
            w.WriteBoolean("MoreArmExamples", cfg.MoreArmExamples);
            w.WriteBoolean("ElbowFlip", cfg.ElbowFlip);
            w.WriteBoolean("FlipPalm", cfg.FlipPalm);
            w.WriteBoolean("WrapFingers", cfg.WrapFingers);
            Num(w, "HandDistance", cfg.HandDistance);
            Num(w, "FingerCurl", cfg.FingerCurl);
            Num(w, "ThumbCurl", cfg.ThumbCurl);
            Num(w, "PalmTurn", cfg.PalmTurn);
            Num(w, "ElbowDrop", cfg.ElbowDrop);
            Num(w, "ElbowEase", cfg.ElbowEase);
            Num(w, "ShoulderHelp", cfg.ShoulderHelp);
            Num(w, "ArmClearance", cfg.ArmClearance);
            Num(w, "LetGoPast", cfg.LetGoPast);
            Num(w, "FaceAwayAngle", cfg.FaceAwayAngle);
            Num(w, "ElbowOut", cfg.ElbowOut);
            Num(w, "ElbowDown", cfg.ElbowDown);
            Num(w, "ElbowBack", cfg.ElbowBack);
            Num(w, "ElbowTurn", cfg.ElbowTurn);
            w.WriteEndObject();
            w.WriteStartObject("constants");
            foreach(var type in new[] { typeof(ArmReaching), typeof(Plugin) })
                foreach(var field in type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)) {
                    if(type == typeof(Plugin) && Array.IndexOf(PluginConstants, field.Name) < 0) continue;
                    var value = field.IsLiteral ? field.GetRawConstantValue() : field.IsInitOnly ? field.GetValue(null) : null;
                    if(value is float fv) Num(w, $"{type.Name}.{field.Name}", fv);
                }
            w.WriteEndObject();
            w.WriteEndObject();
        }

        private static readonly string[] PluginConstants = {
            "ArmRadius", "ForearmRadius", "JointLimitRoom", "ShoulderZone", "TouchAllowed", "MaxShoulderTurn", "ShoulderDrop", "ShoulderRiseFrom",
            "ShoulderRiseMost", "MaxForearmRoll", "MaxHoldingRoll", "MaxWristBend", "HandTurnEase", "ReleaseTime", "ReachTime", "PalmThickness",
            "ReachSettleWithin", "ReachMoveShort", "ReachWaitMost", "GlideSpring", "GlideSpeed",
        };

        // ------------------------------------------------------------ little helpers

        private static void PutQs(float[] s, int o, in hkQsTransformf t) {
            s[o] = t.Translation.X; s[o + 1] = t.Translation.Y; s[o + 2] = t.Translation.Z;
            s[o + 3] = t.Rotation.X; s[o + 4] = t.Rotation.Y; s[o + 5] = t.Rotation.Z; s[o + 6] = t.Rotation.W;
            s[o + 7] = t.Scale.X; s[o + 8] = t.Scale.Y; s[o + 9] = t.Scale.Z;
        }

        private static void PutTransform(float[] s, int o, Vector3 at, Quaternion turn, Vector3 scale) {
            s[o] = at.X; s[o + 1] = at.Y; s[o + 2] = at.Z;
            s[o + 3] = turn.X; s[o + 4] = turn.Y; s[o + 5] = turn.Z; s[o + 6] = turn.W;
            s[o + 7] = scale.X; s[o + 8] = scale.Y; s[o + 9] = scale.Z;
        }

        private static void PutVec(float[] s, int o, Vector3 v) { s[o] = v.X; s[o + 1] = v.Y; s[o + 2] = v.Z; }

        private static void PutMatrix(float[] s, int o, in Matrix4x4 m) {
            s[o] = m.M11; s[o + 1] = m.M12; s[o + 2] = m.M13;
            s[o + 3] = m.M21; s[o + 4] = m.M22; s[o + 5] = m.M23;
            s[o + 6] = m.M31; s[o + 7] = m.M32; s[o + 8] = m.M33;
            s[o + 9] = m.M41; s[o + 10] = m.M42; s[o + 11] = m.M43;
        }

        private static void Num(Utf8JsonWriter w, string name, float v) {
            if(float.IsFinite(v)) w.WriteNumber(name, v);
            else w.WriteNull(name);
        }

        private static void NumValue(Utf8JsonWriter w, float v) {
            if(float.IsFinite(v)) w.WriteNumberValue(v);
            else w.WriteNullValue();
        }

        private static void Floats(Utf8JsonWriter w, string name, ReadOnlySpan<float> v) {
            foreach(var x in v) if(!float.IsFinite(x)) { w.WriteNull(name); return; }
            w.WriteStartArray(name);
            foreach(var x in v) w.WriteNumberValue(x);
            w.WriteEndArray();
        }

        private static void Vec(Utf8JsonWriter w, string name, Vector3 v) => Floats(w, name, stackalloc[] { v.X, v.Y, v.Z });
        private static void Vec2(Utf8JsonWriter w, string name, Vector2 v) => Floats(w, name, stackalloc[] { v.X, v.Y });
        private static void Quat(Utf8JsonWriter w, string name, Quaternion q) => Floats(w, name, stackalloc[] { q.X, q.Y, q.Z, q.W });

        private static void Affine(Utf8JsonWriter w, string name, in Matrix4x4 m) =>
            Floats(w, name, stackalloc[] { m.M11, m.M12, m.M13, m.M21, m.M22, m.M23, m.M31, m.M32, m.M33, m.M41, m.M42, m.M43 });

        private static void Qs(Utf8JsonWriter w, string name, in hkQsTransformf t) {
            w.WriteStartObject(name);
            Floats(w, "t", stackalloc[] { t.Translation.X, t.Translation.Y, t.Translation.Z });
            Floats(w, "r", stackalloc[] { t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W });
            Floats(w, "s", stackalloc[] { t.Scale.X, t.Scale.Y, t.Scale.Z });
            w.WriteEndObject();
        }

        private static void Transform(Utf8JsonWriter w, string name, float[] s, int o) {
            if(!float.IsFinite(s[o])) { w.WriteNull(name); return; }
            w.WriteStartObject(name);
            Floats(w, "t", s.AsSpan(o, 3));
            Floats(w, "r", s.AsSpan(o + 3, 4));
            Floats(w, "s", s.AsSpan(o + 7, 3));
            w.WriteEndObject();
        }

        private static void Hit(Utf8JsonWriter w, string name, (int Gen, int Tri, Vector3 Bary, int Sign) hit) {
            // (on no recorded mesh - its surface gone, an old triangle left on the hold: none)
            if(hit.Gen < 0 || hit.Tri < 0) { w.WriteNull(name); return; }
            w.WriteStartObject(name);
            w.WriteNumber("gen", hit.Gen);
            w.WriteNumber("tri", hit.Tri);
            Vec(w, "bary", hit.Bary);
            w.WriteNumber("sign", hit.Sign);
            w.WriteEndObject();
        }

        private static void VertexRef(Utf8JsonWriter w, string name, (int Gen, int Vertex) v) {
            if(v.Gen < 0 || v.Vertex < 0) { w.WriteNull(name); return; }
            w.WriteStartObject(name);
            w.WriteNumber("gen", v.Gen);
            w.WriteNumber("vertex", v.Vertex);
            w.WriteEndObject();
        }
    }
}
