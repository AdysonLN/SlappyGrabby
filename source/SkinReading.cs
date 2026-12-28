using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace GrabbySlappy;

// The skin around the grabbable parts, read from every model the character wears (body, legs, body mods...): the
// vertices that mostly follow a butt / breast / penis bone, kept in that bone's rest pose and moved with it every
// frame.
internal static unsafe partial class SkinLibrary {
    /// <summary>Which touch zone a skin point is in: by the bone it mostly follows and which way it faces (rest pose:
    /// +Z forward, +X the character's left). Hair: on the head. Throat: the neck, not its back. Feet: the feet and toes.
    /// Hips: the pelvis's sides. Back: the spine's skin facing behind (the waist's back up to between the shoulders).</summary>
    internal static TouchArea AreaOf(string bone, Vector3 facing, bool hair) {
        if(hair) return TouchArea.Hair;
        if(bone == "j_kubi" || bone.StartsWith("j_kubi", StringComparison.Ordinal)) return facing.Z > -0.25f ? TouchArea.Throat : TouchArea.None;
        if(bone.StartsWith("j_asi_d", StringComparison.Ordinal) || bone.StartsWith("j_asi_e", StringComparison.Ordinal)) return TouchArea.Feet;
        // (the knees and the lower legs: reached by crouching or kneeling to them - KissLegs.cs)
        if(bone.StartsWith("j_asi_b", StringComparison.Ordinal) || bone.StartsWith("j_asi_c", StringComparison.Ordinal)) return TouchArea.Legs;
        if(bone == "j_kosi" && MathF.Abs(facing.X) > 0.35f) return TouchArea.Hips;
        if(bone.StartsWith("j_sebo", StringComparison.Ordinal) && facing.Z < -0.3f) return TouchArea.Back;
        return TouchArea.None;
    }

    private static SkinRaces? gameRaces;
    private const int MaxPointsPerPart = 1500;
    private static readonly HashSet<string> TorsoBones = new() {
        "j_kosi", "j_sebo_a", "j_sebo_b", "j_sebo_c", "j_asi_a_l", "j_asi_a_r", "iv_fukubu_phys",
    };

    /// <summary>A bone whose skin a hand can rest on (the body's - not the face, hair, ears, tail or hands).</summary>
    internal static bool TouchBone(string bone) {
        if(TorsoBones.Contains(bone)) return true;
        foreach(var no in NotTouch) if(bone.StartsWith(no, StringComparison.Ordinal)) return false;
        return bone.StartsWith("j_", StringComparison.Ordinal) || bone.StartsWith("iv_", StringComparison.Ordinal);
    }

    // the hands (they're the ones touching), the tail and weapons; the head is touchable (face, ears, hair)
    private static readonly string[] NotTouch = {
        "j_sippo", "j_te_", "j_oya", "j_hito", "j_naka", "j_kusu", "j_ko_",
        "iv_hito", "iv_naka", "iv_kusu", "iv_ko_", "iv_oya", "j_buki", "j_kosi_sippo",
    };

    /// <summary>A bone of the head: the face, jaw, ears, hair.</summary>
    internal static bool HeadBone(string bone) =>
        bone.StartsWith("j_kao", StringComparison.Ordinal) || bone.StartsWith("j_f_", StringComparison.Ordinal) ||
        bone.StartsWith("j_ago", StringComparison.Ordinal) || bone.StartsWith("j_mimi", StringComparison.Ordinal) ||
        bone.StartsWith("j_zera", StringComparison.Ordinal) || bone.StartsWith("j_kami", StringComparison.Ordinal) ||
        bone.StartsWith("j_ex_h", StringComparison.Ordinal) || bone.StartsWith("j_ex_top", StringComparison.Ordinal);

    /// <summary>The eyes, lashes / brows, the inside of the mouth (the face model's other materials): not skin.</summary>
    internal static bool IsEyesOrMouth(string material) {
        var name = System.IO.Path.GetFileName(material).ToLowerInvariant();
        return name.Contains("_iri") || name.Contains("_etc") || name.Contains("eye") || name.Contains("teeth") || name.Contains("tongue");
    }

    /// <summary>The bones whose skin we want: the butt, breast and penis parts and what they carry.</summary>
    internal static Dictionary<string, ZoneKind> SkinBones() {
        var bones = new Dictionary<string, ZoneKind>();
        foreach(var zone in AllZoneVariants()) {
            // (the thighs: the butt's crease, where a hand cupping it from below lands)
            if(zone.Kind is not (ZoneKind.Butt or ZoneKind.Breasts or ZoneKind.Penis or ZoneKind.Balls or ZoneKind.Thighs or ZoneKind.Ears or ZoneKind.Tail)) continue;
            bones.TryAdd(zone.Bone, zone.Kind);
            foreach(var carried in zone.Carry) bones.TryAdd(carried, zone.Kind);
            if(zone.Chains != null) foreach(var chain in zone.Chains) foreach(var link in chain) bones.TryAdd(link, zone.Kind);
        }
        return bones;
    }

    internal static byte[]? ReadFileBytes(string file) => Path.IsPathRooted(file) ? File.ReadAllBytes(file) : Data.GetFile(file)?.Data;

    private static Ape.Game.CharacterCapture? skinCapture;
    private static Ape.Game.CharacterCapture SkinCapture => skinCapture ??= new(Interface, Data, RawLog);

    // Take the reader on the frame. Only the worker opens files with it.
    internal static Ape.BodyReader ModelReader => SkinCapture.Reader;

    // A game path can be absent. A mod gone from disk still counts as a read error.
    internal static Ape.DecodedModel? OpenModel(Ape.BodyReader reader, string file) {
        try { return reader.OpenModel(file); }
        catch(FileNotFoundException) when(!Path.IsPathRooted(file)) { return null; }
    }

    // The window needs APE's layers and sides, not the surface for picking. Only the open window keeps it.
    internal sealed record BodyPicture(Ape.CharacterBody Body, Ape.SurfaceMesh Surface, Ape.Game.LivePose Pose, Ape.Game.LiveTimes Times);

    private static BodyPicture? InspectOutfit(Ape.Outfit outfit, Ape.OutfitInput input, Ape.OutfitVersion version, Ape.Game.LiveTimes times) {
        var files = FilesOf(input);
        if(files.Revision != version.Files) return null;
        var start = Stopwatch.GetTimestamp();
        // OutfitOf kept every slot, including the hidden ones. Prepare the pose from that copy without another game read.
        var slots = Array.ConvertAll(input.Slots, static s =>
            new Ape.Game.CapturedSlot(s.Slot, s.Model.File, s.Model.Attributes, s.Model.Shapes, s.Model.Hidden));
        var pose = new Ape.Game.LivePose(outfit, new(input.Race, input.Partials, slots, version.Draw));
        var body = outfit.Body;
        var read = times.Read + Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        start = Stopwatch.GetTimestamp();
        var surface = body.Surface();
        var took = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        return files.Still() ? new(body, surface, pose, times with { Read = read, Surface = took }) : null;
    }

    // The tick checks the collection once the worker finishes, even if the window closes meanwhile.
    private static (SkinDraw Draw, ModPaths.Source Collection, Task Work)? checkingPicture;

    internal sealed class Inspector {
        private WornLooks.Generation? draw;
        private Ape.Outfit? outfit;
        private Task<BodyPicture?>? work;
        private long retryAt;

        internal BodyPicture? Picture { get; private set; }
        internal bool Reading { get; private set; }
        internal string? Failure { get; private set; }
        internal Ape.Game.LiveTimes Times { get; private set; }

        // The same outfit can be worn twice in GPose. Its pose belongs to just one draw.
        internal bool Update(nint actor) {
            Reading = actor != 0;
            if(actor != 0) RequestSkin(actor);
            if(work != null && (!work.IsCompleted || checkingPicture?.Work == work)) return false;
            var skin = actor != 0 ? Skin(actor) : null;
            var obj = ObjectAt(actor);
            if(skin is not { Draw: { } seen, Outfit: { } worn, Input: { } input } ||
               skin.Number != Presence.Number(actor) || !looks.Current(actor, seen) || obj == null) {
                (draw, outfit, work, Picture) = (null, null, null, null);
                Failure = skin is { Draw: null, Note.Length: > 0 } ? skin.Note : null;
                Reading &= Failure == null;
                return false;
            }
            if(draw != seen || outfit != worn) {
                (draw, outfit, work, Picture) = (seen, worn, null, null);
                Failure = null;
                retryAt = 0;
            }
            if(work != null) {
                if(work.IsCompletedSuccessfully) {
                    Picture = work.Result;
                    if(Picture == null) seen.Invalidate();
                } else {
                    Failure = work.Exception?.GetBaseException().Message;
                    retryAt = Environment.TickCount64 + 10_000;
                }
                work = null;
                if(seen.Changed) return false;
            }
            if(Picture == null) {
                Reading = Environment.TickCount64 >= retryAt;
                if(Reading && checkingPicture == null) {
                    var current = new SkinDraw(actor, skin.Number, obj->ObjectIndex, (nint)obj->DrawObject, seen);
                    if(!current.Current()) return false;
                    Failure = null;
                    work = Start(worn, input, seen.Version, skin.ReadTimes);
                    checkingPicture = (current, skin.Collection, work);
                }
                return false;
            }
            Reading = false;
            var start = Stopwatch.GetTimestamp();
            var good = SkinCapture.Pose(actor, worn, Picture.Pose);
            Times = Picture.Times with { Pose = Stopwatch.GetElapsedTime(start).TotalMilliseconds };
            return good && !seen.Changed;
        }

        private static Task<BodyPicture?> Start(Ape.Outfit outfit, Ape.OutfitInput input, Ape.OutfitVersion version, Ape.Game.LiveTimes times) =>
            Background.Run("body view", _ => InspectOutfit(outfit, input, version, times));
    }

    private static readonly List<SkinJob> skinJobs = new(SkinKeeper<SkinCloud>.AtOnce + 1);
    private static SkinJob? measuringOutfit;

    // Object IPC stays on the tick. A finished job waits for the next UI frame, never the other way round.
    internal static void ResolveSkinPaths() {
        var asked = false;
        foreach(var job in skinJobs) {
            try { job.Resolve(ref asked); }
            catch(Exception ex) {
                job.Failed(ex.Message);
                Log.Warning(ex, "[skin] couldn't resolve the drawn files");
            }
        }
        foreach(var job in surfaceJobs) job.CheckCollection();
        if(checkingPicture is { Work.IsCompleted: true } picture) {
            if(picture.Draw.Collection() != picture.Collection) picture.Draw.Look.Invalidate();
            checkingPicture = null;
        }
    }

    private static void PublishSkins() {
        if(checkingPicture is { } picture && !picture.Draw.Current()) {
            picture.Draw.Look.Invalidate();
            checkingPicture = null;
        }
        for(var i = skinJobs.Count - 1; i >= 0; i--) {
            var job = skinJobs[i];
            try {
                if(!job.Publish()) continue;
            } catch(Exception ex) {
                job.Failed(ex.Message);
                job.Discard();
                Log.Warning(ex, "[skin] couldn't give out the skin");
            }
            if(measuringOutfit == job) measuringOutfit = null;
            skinJobs.RemoveAt(i);
        }
    }

    internal readonly record struct SkinDraw(nint Actor, uint Number, ushort Index, nint Draw, WornLooks.Generation Look) {
        internal bool Current() {
            if(!looks.Current(Actor, Look) || Presence.Number(Actor) != Number) return false;
            var obj = ObjectAt(Actor);
            return Look.Matches(obj != null && obj->ObjectIndex == Index && (nint)obj->DrawObject == Draw
                ? SkinCapture.DrawSignature(Actor) : 0);
        }

        internal ModPaths.Source? Collection() {
            if(!Current()) return null;
            // An invalid index can silently give the default collection. Some copies aren't in the table.
            var source = Presence.Place(Actor) == Index ? ModPaths.Drawing(Actor, Draw) : default;
            return Current() ? source : null;
        }
    }

    internal static bool OnDisk(string file) => Path.IsPathRooted(file) && File.Exists(file);

    internal static WornLooks.Files FilesOf(Ape.OutfitInput input) {
        var files = new WornLooks.Files();
        foreach(var slot in input.Slots) files.Add(slot.Model.File);
        files.Add(input.RaceFile);
        return files;
    }

    private sealed class SkinJob(SkinDraw draw, Ape.Game.DrawSnapshot? snapshot, SkinCloud? skin, Ape.BodyReader reader, double copyMs,
        SkinWorld<SkinCloud>.Ghost? ghost = null) {
        /// <summary>Current pipeline stage of an asynchronous character skin and ghost-mesh read job.</summary>
        private enum Part { Paths, Outfit, Points, Ghost, Bare }
        private Part part;
        private ModPaths.Step step;
        private SkinCloud? cloud = skin;
        private readonly ModPaths paths = ghost != null ? ModPaths.ForHands(ghost.Skin.Collection) : draw.Look.Copy?.Paths ?? new();
        private Ape.OutfitInput? input = ghost?.Skin.Input ?? draw.Look.Copy?.Input;
        private WornLooks.Files revisions = null!;
        private Ape.OutfitAnswer answer;
        private bool unchanged, incomplete;
        private Task? work;
        private ushort[] races = [];
        private string[] hands = [];
        private SkinCloud.GhostMeshes? meshes;
        private string? handNote;

        internal nint Actor => draw.Actor;
        internal bool For(WornLooks.Generation? look) => step != ModPaths.Step.Gone && look == draw.Look;
        internal void Include(SkinCloud wanted) => cloud = wanted;

        internal void Failed(string? why = null) {
            step = ModPaths.Step.Gone;
            if(why == null || !looks.Current(draw.Actor, draw.Look)) return;
            if(ghost == null) draw.Look.Failed(why, Environment.TickCount64); else draw.Look.GhostFailed(Environment.TickCount64);
        }

        internal void Discard() {
            if(ghost != null) skins.FinishGhost(draw.Actor, ghost, null);
            else if(cloud != null) skins.Finish(draw.Actor, cloud, false);
        }

        private bool Wanted => ghost != null ? skins.Pending(draw.Actor, ghost) : cloud == null || skins.Pending(draw.Actor, cloud);
        private ModPaths.Source? Current() => Wanted ? draw.Collection() : null;

        internal void StartGhost() {
            part = Part.Ghost;
            work = Background.Run("skin's ghost", _ => {
                var target = ghost!.Skin;
                revisions = FilesOf(input!);
                if(revisions.Revision != draw.Look.Version.Files) return;
                meshes = WornGhost(target);
                if(meshes.Hand[0].Length == 0 || meshes.Hand[1].Length == 0) {
                    races = BaseHandRaces(target.Race, input!.RaceFile);
                    hands = BaseHandModels(races);
                }
                unchanged = revisions.Still();
            });
        }

        internal void Resolve(ref bool asked) {
            if(step != ModPaths.Step.Later || work is { IsCompleted: false }) return;
            var stopping = Background.Stopping;
            if(stopping.IsCancellationRequested) { Failed(); return; }
            if(part == Part.Paths) {
                if(!draw.Look.Settled(Environment.TickCount64)) return;
                if(input == null) {
                    step = paths.Ask(ref asked, Current, () => ModPaths.Files(draw.Index), stopping);
                    if(step != ModPaths.Step.Ready) return;
                } else if(!paths.Still(Current())) { draw.Look.Invalidate(); Failed(); return; }
                step = ModPaths.Step.Later;
                part = Part.Outfit;
                Start();
                return;
            }
            if(!work!.IsCompletedSuccessfully) { Failed(work.Exception?.GetBaseException().Message); return; }
            if(!unchanged) { draw.Look.Invalidate(); Failed(); return; }
            if(Current() is not { } current) { Failed(); return; }
            if(!paths.Still(current)) { draw.Look.Invalidate(); Failed(); return; }
            if(part == Part.Ghost && hands.Length != 0) {
                var resolved = paths.Hands(hands, () => draw.Current() && Presence.Place(draw.Actor) == draw.Index,
                    ModPaths.ResolveFor(draw.Index), stopping);
                if(resolved == null || !paths.Still(Current())) { Failed(); return; }
                part = Part.Bare;
                work = Background.Run("bare hands", _ => {
                    var inPlace = paths.HandFiles(hands, resolved, ModPaths.ResolvePaths);
                    handNote = LoadBaseGhostHands(ghost!.Skin, meshes!, reader, BaseHandFiles(races, hands, inPlace), revisions);
                    unchanged = revisions.Still();
                });
            } else step = ModPaths.Step.Ready;
        }

        // Only this frame can hand a result to the next reader, or put it back in use after a redraw.
        internal bool Publish() {
            // Catch a change back too. A discarded reading counts against the two until its worker ends.
            if(step != ModPaths.Step.Gone && (Background.Stopping.IsCancellationRequested || !Wanted || !draw.Current())) Failed();
            if(step == ModPaths.Step.Later || work is { IsCompleted: false }) return false;
            if(step == ModPaths.Step.Gone) { Discard(); return true; }
            if(ghost != null) {
                skins.FinishGhost(draw.Actor, ghost, target => {
                    if(handNote != null) target.Note += handNote;
                    target.Ghosts = meshes!;
                });
                return true;
            }
            if(cloud != null) return PublishSkin(cloud);
            draw.Look.Accept(revisions, answer.Version, new(input!, paths, answer));
            return true;
        }

        private bool PublishSkin(SkinCloud target) {
            SkinCloud? back = null;
            if(part == Part.Outfit) {
                // A skin joined while only the copy was in progress. Bind that same input.
                if(target.Outfit == null) { step = ModPaths.Step.Later; Start(); return false; }
                back = skins.Back(draw.Actor, target, old => old.Outfit == target.Outfit && old.Collection == target.Collection);
                if(back == null) {
                    step = ModPaths.Step.Later;
                    part = Part.Points;
                    work = Background.Run("skin", _ => Read(target));
                    return false;
                }
            }
            if(!draw.Look.Accept(revisions, answer.Version)) { Discard(); return true; }
            if(incomplete) draw.Look.Incomplete(Environment.TickCount64);
            var ready = back ?? target;
            ready.Draw = draw.Look;
            ready.ReadTimes = target.ReadTimes;
            SkinPrepared?.Invoke(draw.Actor, ready);
            skins.Finish(draw.Actor, target, true, back);
            return true;
        }

        private void Start() {
            var target = cloud;   // (the frame may add one while the worker is reading)
            work = Background.Run("outfit", _ => Open(target));
        }

        private void Open(SkinCloud? target) {
            var start = Stopwatch.GetTimestamp();
            if(input == null) {
                var captured = snapshot!;
                paths.Match(Array.ConvertAll(captured.Slots, slot => slot.File), ModPaths.ResolvePaths);
                input = OutfitOf(captured, paths);
            }
            revisions = FilesOf(input);
            var version = new Ape.OutfitVersion(draw.Look.Version.Draw, revisions.Revision);
            if(target == null) answer = reader.PrepareMeasures(version, input);
            else {
                target.Collection = paths.CollectionOfDraw;
                target.Input = input;
                target.Outfit = reader.Open(input);
                target.ReadTimes = new(copyMs, 0, Stopwatch.GetElapsedTime(start).TotalMilliseconds, 0);
                answer = Ape.OutfitAnswer.Ready(version, target.Outfit);
                target.Signature = answer.Version.Content.ToString("x16");
                foreach(var worn in target.Outfit.Slots.Span) incomplete |= !worn.Input.Hidden && worn.Model == null && OnDisk(worn.Input.File);
            }
            unchanged = revisions.Still();
        }

        private void Read(SkinCloud cloud) {
            LoadSkin(cloud);
            _ = cloud.RestUndo;
            cloud.Slots = new(cloud.BoneNames.Count);
            for(var i = 0; i < cloud.BoneNames.Count; i++) cloud.Slots[cloud.BoneNames[i]] = i;
            MakePatches(cloud);
            cloud.PickScratch = new(cloud.BoneNames.Count, cloud.Patches!.Length);
            // (as measured, without the surface, within a third: most of it is the outfit)
            var drawn = 0L;
            foreach(var worn in cloud.Outfit!.Slots.Span) foreach(var mesh in worn.Meshes.Span) drawn += mesh.Vertices.Length;
            cloud.Bytes = (2 << 20) + 140 * drawn;
            unchanged = revisions.Still();
        }
    }

    private static void LoadSkin(SkinCloud cloud) => new SkinBuilder(cloud, cloud.Outfit!).Read();

    // Only the worker needs the candidates. The surface keeps their labels, even for points we don't keep.
    private sealed class SkinBuilder(SkinCloud cloud, Ape.Outfit outfit) {
        private readonly Dictionary<string, ZoneKind> parts = SkinBones();
        private readonly int[] boneSlots = new int[outfit.Bones.Length];
        private readonly Dictionary<ZoneKind, Dictionary<string, List<SkinVertex>>> found = new();
        private readonly Dictionary<string, SkinCloud.LabelledMesh> meshes = new();
        private readonly Dictionary<string, string> groupNames = new();
        private readonly HashSet<string> eveMeshes = new();
        private readonly Dictionary<Ape.BoundSlot, List<HandPoint>>[] hands = [new(), new()];
        private readonly List<string> report = new(), kept = new();

        public void Read() {
            cloud.Race = outfit.Race;
            var bones = outfit.Bones.Span;
            for(var i = 0; i < bones.Length; i++) {
                var (name, parent, _) = bones[i];
                if(name.Length == 0) continue;
                var rest = outfit.Rest.Span[i];
                cloud.Rest[name] = (rest.At, rest.Turn, rest.Scale);
                if(parent >= 0) cloud.Parents[name] = bones[parent].Name;
            }
            Array.Fill(boneSlots, -1);

            var seen = new HashSet<string>();
            foreach(var worn in outfit.Slots.Span) {
                if(Background.Stopping.IsCancellationRequested) return;
                if(worn.Input.Hidden) continue;
                var file = worn.Input.File;
                ReadSlot(worn, seen.Add(file) ? file : $"{file}#{worn.Slot}");
            }
            cloud.EveShaft = EveShaftWorn(found.GetValueOrDefault(ZoneKind.Penis), eveMeshes);
            cloud.BulgeBone = BulgeBoneWorn(cloud, found, out var bulgeWhy);
            kept.Add($"belly bulging by {(cloud.BulgeBone ? BulgeBoneName : "the spine")} ({bulgeWhy})");
            Log.Event("skin", $"{kept[^1]}, Eve's shaft {cloud.EveShaft}");
            for(var side = 0; side < 2; side++) KeepHand(side);
            ChooseThighs();
            cloud.Meshes = [.. meshes.Values];
            cloud.PointBones = boneSlots;
            KeepPoints();
            MeasureAlongShaft(cloud);
            if(cloud.EveShaft) cloud.Fit = FitShaft(cloud);
            cloud.HasTail = cloud.Vertices.Exists(v => v.Kind == ZoneKind.Tail);
            for(var i = 0; i < cloud.Vertices.Count; i++) cloud.Vertices[i].Index = i;
            cloud.RestGrid = MakeRestGrid(cloud);
            if(cloud.Vertices.Exists(v => v.OldRest is { } old && CubeKey(old, RestGridSize) != CubeKey(v.Rest, RestGridSize)))
                cloud.WireGrid = MakeRestGrid(cloud, true);
            cloud.Note = $"Drawn as race {cloud.Race:0000} ({cloud.RaceFrom}).\nUsing: {string.Join(", ", kept)}.\n" + string.Join("\n", report);
        }

        private static string Known(Ape.BoundSlot worn) => worn.Input.GamePath ?? worn.Input.File;

        private void ReadSlot(Ape.BoundSlot worn, string piece) {
            var file = worn.Input.File;
            var known = Known(worn);
            var shortName = Path.GetFileName(file);
            if(known != file) shortName += $" (as {Path.GetFileName(known)})";
            if(worn.Model is not { } model) { report.Add($"{shortName}: not found ({file})"); return; }
            var slot = SlotOf(Path.GetFileName(known));
            var hiddenBody = Regex.IsMatch(Path.GetFileName(known), @"c\d{4}b0003", RegexOptions.IgnoreCase);
            var named = SkinRaces.RaceOf(known);
            var reshape = worn.MadeFor != 0 && worn.MadeFor != cloud.Race;
            // Pairs and saved spots used the game's race file, even when the collection replaces it.
            var oldShape = reshape ? WireReshape(cloud, worn.MadeFor) : null;
            var counts = new Dictionary<ZoneKind, int>();
            int meshNo = 0, vertices = 0, handCount = 0, drawn = 0, total = 0;
            foreach(var mesh in worn.Meshes.Span) {
                var source = mesh.Source;
                var material = source.Material;
                drawn += mesh.Vertices.Length;
                total += source.Positions.Length;
                var mouth = IsEyesOrMouth(material);
                var number = mouth ? -1 : meshNo++;
                if(mesh.Drawn.Hidden || source.Slots == 0) continue;
                var pieceMesh = new SkinMesh(mesh, model, worn.Input.Attributes);
                if(!hiddenBody && Array.Exists(pieceMesh.Bones, IsDroolBone))
                    CollectDroolMesh(cloud, pieceMesh, reshape, oldShape);
                if(mouth) continue;
                var group = $"{piece}#{number}";
                groupNames[group] = $"{Path.GetFileName(file)} mesh {number}{(material.Length > 0 ? $" ({Path.GetFileName(material)})" : string.Empty)}";
                if(material.Contains(EveShaftMaterial, StringComparison.OrdinalIgnoreCase)) eveMeshes.Add(group);
                var labels = new SkinCloud.Label[mesh.Vertices.Length];
                Array.Fill(labels, new SkinCloud.Label(SkinCloud.Label.Excluded, TouchArea.None));
                var skin = new SkinCloud.LabelledMesh(worn.Slot, pieceMesh, StringComparer.OrdinalIgnoreCase.GetHashCode(group),
                    IsSkinMaterial(material), IsHairMaterial(material), hiddenBody, labels);
                meshes.Add(group, skin);
                vertices += labels.Length;
                var handModel = slot is "glv" or "top" or "body";
                var palette = new FileBone[source.Palette.Length];
                for(var b = 0; b < palette.Length; b++) {
                    var name = pieceMesh.Bones[b];
                    var hand = handModel && cloud.Rest.ContainsKey(name) ? handBones.GetValueOrDefault(name, -1) : -1;
                    palette[b] = new(name, parts.TryGetValue(name, out var zone) ? zone : null, hand,
                        skin.Hair && HeadBone(name), TorsoBones.Contains(name), TouchBone(name));
                }
                var nails = IsNailMaterial(material);
                for(var i = 0; i < labels.Length; i++) {
                    var vertex = mesh.Vertices.Span[i];
                    if(vertex.Count == 0) continue;
                    var raw = pieceMesh.Vertices[i];
                    var weights = raw.Shares;
                    var influences = mesh.Influences.Span.Slice(vertex.FirstInfluence, vertex.Count);
                    var (kind, partBone, top, side, onHead) = Classify(palette, raw.Indices, weights, hiddenBody);
                    if(side >= 0) {
                        // Keep the whole hand on the surface. Nails mustn't stop a finger short of the skin.
                        labels[i] = new(SurfaceSource.NoKind, TouchArea.None);
                        if(nails) continue;
                        var hp = Hand(cloud, top, vertex.Rest, influences, weights, reshape);
                        if(PastFingertip(cloud, hp)) continue;
                        if(!hands[side].TryGetValue(worn, out var list)) hands[side][worn] = list = new();
                        list.Add(hp);
                        handCount++;
                        continue;
                    }
                    if(skin.Hair && !onHead) continue;
                    if(kind == null) {
                        labels[i] = new(SurfaceSource.NoKind, TouchArea.None);
                        continue;
                    }
                    var facing = vertex.Normal.LengthSquared() > 1e-8f ? vertex.Normal : raw.Normal;
                    var area = kind is ZoneKind.Body or ZoneKind.Skin ? AreaOf(top, facing, skin.Hair) : TouchArea.None;
                    var point = Point(vertex, influences, weights, raw.Position, oldShape);
                    point.Kind = kind.Value;
                    point.PartBone = partBone;
                    point.Area = area;
                    point.OwnSkin = skin.OwnSkin;
                    point.Model = skin.Model;
                    labels[i] = new((byte)point.Kind, area);
                    if(!found.TryGetValue(point.Kind, out var byFile)) found[point.Kind] = byFile = new();
                    if(!byFile.TryGetValue(group, out var points)) byFile[group] = points = new();
                    points.Add(point);
                    counts[point.Kind] = counts.GetValueOrDefault(point.Kind) + 1;
                }
            }
            var summary = counts.Select(pair => $"{pair.Key} {pair.Value}").ToList();
            if(handCount > 0) summary.Add($"Hands {handCount}");
            report.Add($"{shortName} (v{model.Version & 0xFF}, race {worn.MadeFor:0000}{(named == 0 ? " (guessed)" : string.Empty)}{(reshape ? $" -> {cloud.Race:0000}" : string.Empty)}): {worn.Meshes.Length} meshes, {vertices} verts (drawn: {drawn} of {total}; attributes {worn.Input.Attributes:x}, shapes {worn.Input.Shapes:x}){(summary.Count > 0 ? ", " + string.Join(", ", summary) : string.Empty)}");
            Log.Trace("skin", $"{Path.GetFileName(file)}: {report[^1]}");
        }

        private readonly record struct FileBone(string Name, ZoneKind? Part, int Hand, bool Head, bool Torso, bool Touch);

        // Even a bone missing from the skeleton counts towards the file's strongest bone and thresholds.
        private static (ZoneKind? Kind, string PartBone, string Top, int Hand, bool OnHead) Classify(
            FileBone[] palette, ReadOnlySpan<byte> indices, ReadOnlySpan<byte> weights, bool hiddenBody) {
            var top = string.Empty;
            var hand = -1;
            var partBone = string.Empty;
            ZoneKind? kind = null;
            float sum = 0, strongest = 0, best = 0, head = 0, torso = 0, touch = 0, mostTouch = 0;
            var touchBone = string.Empty;
            for(var k = 0; k < weights.Length; k++) {
                if(weights[k] == 0 || indices[k] >= palette.Length) continue;
                var bone = palette[indices[k]];
                var w = weights[k] / 255f;
                sum += w;
                if(w > strongest) { strongest = w; top = bone.Name; hand = bone.Hand; }
                if(bone.Head) head += w;
                if(w > best && bone.Part != null) { best = w; kind = bone.Part; partBone = bone.Name; }
                if(bone.Torso) torso += w;
                if(!bone.Touch) continue;
                touch += w;
                if(w > mostTouch) { mostTouch = w; touchBone = bone.Name; }
            }
            if(kind is ZoneKind.Ears or ZoneKind.Tail && best / sum < 0.4f) best = 0;
            if(kind == ZoneKind.Tail && hiddenBody) best = 0;
            if(best < 0.05f) {
                if(sum > 0 && torso / sum >= 0.5f) kind = ZoneKind.Body;
                else if(sum > 0 && touch / sum >= 0.5f) { kind = ZoneKind.Skin; partBone = touchBone; }
                else kind = null;
            }
            return (kind, partBone, top, strongest >= 0.5f ? hand : -1, head >= 0.5f);
        }

        private SkinVertex Point(Ape.BoundVertex vertex, ReadOnlySpan<Ape.BoundInfluence> influences, ReadOnlySpan<byte> raw,
            Vector3 original, Func<string, SkinRaces.Affine>? oldShape) {
            var bones = new int[influences.Length];
            var weights = new float[influences.Length];
            var total = 0f;
            for(var k = 0; k < influences.Length; k++) {
                var influence = influences[k];
                // Only point candidates number the bones. A surface-only vertex can't give a finger a new slot.
                ref var slot = ref boneSlots[influence.Bone];
                if(slot < 0) {
                    slot = cloud.BoneNames.Count;
                    cloud.BoneNames.Add(outfit.Bones.Span[influence.Bone].Name);
                }
                bones[k] = slot;
                weights[k] = raw[influence.Slot] / 255f;
                total += weights[k];
            }
            var old = oldShape == null ? original : Vector3.Zero;
            for(var k = 0; k < weights.Length; k++) {
                weights[k] /= total;
                if(oldShape != null) old += oldShape(cloud.BoneNames[bones[k]]).Apply(original) * weights[k];
            }
            return new SkinVertex { Rest = vertex.Rest, RestNormal = vertex.Normal, Bones = bones, Weights = weights,
                OldRest = old != vertex.Rest ? old : null };
        }

        internal static HandPoint Hand(SkinCloud cloud, string top, Vector3 rest, ReadOnlySpan<Ape.BoundInfluence> influences, ReadOnlySpan<byte> raw, bool reshaped) {
            var bones = new List<string>();
            var weights = new List<float>();
            foreach(var influence in influences) {
                var bone = cloud.Outfit!.Bones.Span[influence.Bone].Name;
                var w = raw[influence.Slot] / 255f;
                var at = bones.IndexOf(bone);
                if(at >= 0) weights[at] += w;
                else { bones.Add(bone); weights.Add(w); }
            }
            var total = 0f;
            foreach(var weight in weights) total += weight;
            // Keep the glove's order of additions, including two slots on the same knuckle.
            var pos = reshaped ? rest : Vector3.Zero;
            for(var k = 0; k < weights.Count; k++) {
                weights[k] /= total;
                if(!reshaped) pos += rest * weights[k];
            }
            var locals = new Vector3[bones.Count];
            for(var k = 0; k < bones.Count; k++) {
                var bone = cloud.Rest[bones[k]];
                locals[k] = Vector3.Transform(pos - bone.At, Quaternion.Inverse(bone.Turn));
            }
            return new HandPoint { Top = top, Bones = bones.ToArray(), Locals = locals, Weights = weights.ToArray(), Rest = pos };
        }

        private void KeepHand(int side) {
            if(hands[side].Count == 0) return;
            foreach(var (worn, points) in hands[side])
                if(CompleteHand(points, side)) cloud.HandCounts[side][worn.Slot] = points.Count;
            var (best, chosen) = hands[side].MaxBy(entry => entry.Value.Count);
            var file = Path.GetFileName(best.Input.File);
            var fingers = new HashSet<string>();
            var palm = 0;
            foreach(var hp in chosen) {
                if(hp.Top.StartsWith("j_te_", StringComparison.Ordinal)) palm++;
                else fingers.Add(hp.Top.Split('_')[1]);
            }
            // A cuff alone isn't a hand. Gloves have fewer points on the palm and fingers.
            var name = side == 0 ? "left" : "right";
            var glove = SlotOf(Path.GetFileName(Known(best))) == "glv";
            if(chosen.Count < (glove ? 80 : 300) || palm < (glove ? 10 : 40) || fingers.Count < 3) {
                kept.Add($"no {name} hand (best: {file}, {chosen.Count} pts, {palm} on the palm, {fingers.Count} fingers - not a hand)");
                return;
            }
            var step = Math.Max(1f, chosen.Count / 600f);
            for(var f = 0f; f < chosen.Count; f += step) cloud.Hand[side].Add(chosen[(int)f]);
            kept.Add($"{name} hand from {file}");
        }

        // Only the piece covering most of the thigh can be grabbed. The others still take a resting hand.
        private void ChooseThighs() {
            if(!found.TryGetValue(ZoneKind.Thighs, out var thighs) || thighs.Count < 2) return;
            var best = thighs.MaxBy(pair => Coverage(pair.Value));
            if(!found.TryGetValue(ZoneKind.Skin, out var skin)) found[ZoneKind.Skin] = skin = new();
            foreach(var (group, points) in thighs) {
                if(group == best.Key) continue;
                foreach(var v in points) v.Kind = ZoneKind.Skin;
                var labels = meshes[group].Labels;
                for(var i = 0; i < labels.Length; i++)
                    if(labels[i].Kind == (byte)ZoneKind.Thighs) labels[i] = new((byte)ZoneKind.Skin, labels[i].Area);
                skin[group + "#thighs"] = points;
                groupNames[group + "#thighs"] = groupNames[group] + " (thighs)";
            }
            found[ZoneKind.Thighs] = new() { [best.Key] = best.Value };
        }

        private void KeepPoints() {
            var onePiece = new Dictionary<int, int[]>();
            foreach(var (kind, groups) in found) {
                // Even a small piece that loses on coverage hides the skin under it.
                if(kind is not (ZoneKind.Ears or ZoneKind.Tail or ZoneKind.Penis or ZoneKind.Balls))
                    foreach(var points in groups.Values)
                        foreach(var v in points) {
                            if(v.OwnSkin || v.Area == TouchArea.Hair) continue;
                            var cube = CubeKey(v.Rest, 0.01f);
                            if(!cloud.Worn.TryGetValue(cube, out var pieces)) cloud.Worn[cube] = onePiece.TryGetValue(v.Model, out var one) ? one : onePiece[v.Model] = [v.Model];
                            else if(Array.IndexOf(pieces, v.Model) < 0) cloud.Worn[cube] = [.. pieces, v.Model];
                        }

                var cover = groups.ToDictionary(pair => pair.Key, pair => Coverage(pair.Value));
                var best = cover.MaxBy(pair => pair.Value).Key;
                var chosen = groups[best];
                var from = groupNames[best];
                if(kind is ZoneKind.Penis or ZoneKind.Skin or ZoneKind.Body) {
                    // Start with the broadest piece, then the others in drawing order.
                    var minimum = kind == ZoneKind.Penis ? cover[best] / 4 : 40;
                    foreach(var (group, points) in groups) {
                        if(group == best || cover[group] < minimum) continue;
                        if(chosen == groups[best]) chosen = new(chosen);
                        chosen.AddRange(points);
                        from += " + " + groupNames[group];
                    }
                }
                if(kind is ZoneKind.Skin or ZoneKind.Body) {
                    var taken = new HashSet<(int, int, int)>();
                    const float cube = 0.012f;
                    foreach(var v in chosen)
                        if(taken.Add(((int)MathF.Floor(v.Rest.X / cube), (int)MathF.Floor(v.Rest.Y / cube), (int)MathF.Floor(v.Rest.Z / cube))))
                            cloud.Vertices.Add(v);
                } else {
                    var step = Math.Max(1f, (float)chosen.Count / MaxPointsPerPart);
                    for(var f = 0f; f < chosen.Count; f += step) cloud.Vertices.Add(chosen[(int)f]);
                }
                kept.Add($"{kind} from {from}");
            }
        }
    }

    private static readonly System.Text.RegularExpressions.Regex SlotInName = new(@"_([a-z]{3})(?:_[^.]*)?\.mdl$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>The equipment slot a model file is for, from its name (c0201e0436_glv.mdl: "glv"); "body" for a body
    /// model (c0201b0001_top.mdl); empty if the name doesn't say (renamed mod files: treated as body).</summary>
    internal static string SlotOf(string fileName) {
        var m = SlotInName.Match(fileName);
        if(!m.Success) return "body";
        var slot = m.Groups[1].Value.ToLowerInvariant();
        // c....b....: the body itself (its _top / _glv / _dwn / _sho are skin, not clothes)
        if(System.Text.RegularExpressions.Regex.IsMatch(fileName, @"c\d{4}b\d{4}", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            return slot is "glv" ? "glv" : "body";
        return slot;
    }

    /// <summary>Each penis skin point: how far along its chain it is (rest pose) - so the shaft's cross-section
    /// anywhere along it is just the points that far along.</summary>
    internal static void MeasureAlongShaft(SkinCloud cloud) {
        var zone = Array.Find(ZoneDef.All, z => z.Kind == ZoneKind.Penis);
        if(zone?.Chains == null) return;
        var chains = zone.Chains;
        cloud.ChainLength = new float[chains.Length];
        var rest = new List<Vector3>[chains.Length];
        for(var c = 0; c < chains.Length; c++) {
            rest[c] = new List<Vector3>();
            foreach(var name in chains[c]) {
                if(!cloud.Rest.TryGetValue(name, out var r)) break;
                rest[c].Add(r.At);
            }
            for(var i = 1; i < rest[c].Count; i++) cloud.ChainLength[c] += Vector3.Distance(rest[c][i - 1], rest[c][i]);
        }
        foreach(var v in cloud.Vertices) {
            if(v.Kind != ZoneKind.Penis) continue;
            // its chain: the one its strongest shaft bone is in
            var chain = -1;
            var best = 0f;
            for(var k = 0; k < v.Bones.Length; k++) {
                var name = cloud.BoneNames[v.Bones[k]];
                for(var c = 0; c < chains.Length; c++)
                    if(Array.IndexOf(chains[c], name) >= 0 && v.Weights[k] > best) { best = v.Weights[k]; chain = c; }
            }
            if(chain < 0 || rest[chain].Count < 2 || cloud.ChainLength[chain] <= 0) continue;
            // the nearest spot on the chain's line (before the base / past the last joint: on along the end pieces)
            var points = rest[chain];
            float bestDistance = float.MaxValue, along = 0, done = 0;
            for(var i = 1; i < points.Count; i++) {
                var piece = points[i] - points[i - 1];
                var length = piece.Length();
                if(length < 1e-6f) continue;
                var s = Vector3.Dot(v.Rest - points[i - 1], piece) / (length * length);
                if(i > 1) s = MathF.Max(s, 0);
                if(i < points.Count - 1) s = MathF.Min(s, 1);
                var distance = Vector3.Distance(v.Rest, points[i - 1] + piece * s);
                if(distance < bestDistance) { bestDistance = distance; along = done + s * length; }
                done += length;
            }
            v.Chain = chain;
            v.T = along / cloud.ChainLength[chain];
        }
    }

    // Windows-1252's characters 0x80..0x9F (the rest map to themselves)
    private static readonly char[] Cp1252High = {
        '\u20AC', '\u0081', '\u201A', '\u0192', '\u201E', '\u2026', '\u2020', '\u2021', '\u02C6', '\u2030', '\u0160', '\u2039', '\u0152', '\u008D', '\u017D', '\u008F',
        '\u0090', '\u2018', '\u2019', '\u201C', '\u201D', '\u2022', '\u2013', '\u2014', '\u02DC', '\u2122', '\u0161', '\u203A', '\u0153', '\u009D', '\u017E', '\u0178',
    };

    private static readonly System.Text.UTF8Encoding StrictUtf8 = new(false, true);

    /// <summary>The path a game resource was loaded from: its bytes are UTF-8 (the game's own, a mod's folder in
    /// Chinese, Japanese, Cyrillic... as much as in English) - read as such, not as Windows' own language's text (on a
    /// Chinese Windows that's GBK: a Chinese mod folder came out as other characters, the file not found, nothing of
    /// that body read). Not UTF-8 after all: as it was read before.</summary>
    internal static string ResourcePath(ref FFXIVClientStructs.STD.StdString name) {
        try { return StrictUtf8.GetString(name.AsSpan()); }
        catch { return FixPath(name.ToString()); }
    }

    /// <summary>A file path the game gave as UTF-8 but that came out read as Windows text ("† nails" -> "â€ nails"):
    /// turned back into the real name. Paths that are fine stay as they are.</summary>
    internal static string FixPath(string path) {
        var plain = true;
        foreach(var c in path) if(c > 0x7F) { plain = false; break; }
        if(plain) return path;
        var bytes = new byte[path.Length];
        for(var i = 0; i < path.Length; i++) {
            var c = path[i];
            if(c <= 0xFF && (c < 0x80 || c > 0x9F)) { bytes[i] = (byte)c; continue; }
            var high = Array.IndexOf(Cp1252High, c);
            if(high < 0 && c is >= '\u0080' and <= '\u009F') high = c - 0x80;
            if(high < 0) return path;                       // a real non-Western character: it's already right
            bytes[i] = (byte)(0x80 + high);
        }
        try {
            return new System.Text.UTF8Encoding(false, true).GetString(bytes);
        } catch {
            return path;                                    // not UTF-8 after all
        }
    }

    /// <summary>The cube of this size a point at rest is in, as one number (SkinCloud.Worn, RestGrid).</summary>
    internal static long CubeKey(Vector3 rest, float size) =>
        CubeKey((long)MathF.Floor(rest.X / size), (long)MathF.Floor(rest.Y / size), (long)MathF.Floor(rest.Z / size));

    internal static long CubeKey(long x, long y, long z) =>
        (((x + (1 << 20)) & 0x1FFFFF) << 42) | (((y + (1 << 20)) & 0x1FFFFF) << 21) | ((z + (1 << 20)) & 0x1FFFFF);

    internal const float RestGridSize = 0.025f;   // (m: the furthest anything's looked for round a spot - the 27 cubes round it hold it all)

    /// <summary>The points by RestGridSize cube at rest (made once, with them).</summary>
    private static Dictionary<long, List<int>> MakeRestGrid(SkinCloud cloud, bool wire = false) {
        var grid = new Dictionary<long, List<int>>(cloud.Vertices.Count / 4);
        for(var i = 0; i < cloud.Vertices.Count; i++) {
            var key = CubeKey(cloud.Vertices[i].RestAt(wire), RestGridSize);
            if(!grid.TryGetValue(key, out var cube)) grid[key] = cube = new List<int>();
            cube.Add(i);
        }
        return grid;
    }

    /// <summary>The points in the 27 RestGridSize cubes round a spot at rest (all within RestGridSize of it among them).</summary>
    internal static IEnumerable<int> RestNear(SkinCloud cloud, Vector3 rest, bool wire = false) {
        var grid = wire ? cloud.WireGrid ?? cloud.RestGrid : cloud.RestGrid;
        if(grid == null) yield break;
        var (x, y, z) = ((long)MathF.Floor(rest.X / RestGridSize), (long)MathF.Floor(rest.Y / RestGridSize), (long)MathF.Floor(rest.Z / RestGridSize));
        for(var dx = -1; dx <= 1; dx++)
            for(var dy = -1; dy <= 1; dy++)
                for(var dz = -1; dz <= 1; dz++)
                    if(grid.TryGetValue(CubeKey(x + dx, y + dy, z + dz), out var cube)) foreach(var i in cube) yield return i;
    }

    private static readonly Regex SkinMaterial = new(@"mt_c\d{4}b\d{4}", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex FaceSkinMaterial = new(@"mt_c\d{4}f\d{4}", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    internal static bool IsBodySkinMaterial(string material) => SkinMaterial.IsMatch(material);

    /// <summary>The body's or face's own skin material - the body's as partial undress tells it (SkinMaterial:
    /// mt_c0201b0001_a, a body mod's mt_c0201b0001_bibo...), and a face's (mt_c1801f0001_fac_a...) - not a worn piece's own
    /// material, even in the same model. Ears, tails and hair have their own letters (z, t, h): not this.</summary>
    internal static bool IsSkinMaterial(string material) => IsBodySkinMaterial(material) || FaceSkinMaterial.IsMatch(material);

    /// <summary>A nail material (long nails, claws): on the finger, but not its skin.</summary>
    internal static bool IsNailMaterial(string material) {
        var name = System.IO.Path.GetFileName(material).ToLowerInvariant();
        return name.Contains("nail") || name.Contains("tsume") || name.Contains("claw");
    }

    // Ghosts and the face select by the file's weights, including bones missing from this skeleton.
    // Their points follow the same surviving bones and race steps as the skin.
    internal sealed class SkinMesh {
        internal Ape.BoundMesh Bound { get; }
        internal string[] Bones { get; }
        internal ReadOnlyMemory<int> Triangles { get; }
        internal DrawnVertices Vertices { get; }

        internal SkinMesh(Ape.BoundMesh mesh, Ape.DecodedModel model, uint attributes, bool bare = false) {
            Bound = mesh;
            Vertices = new(mesh);
            Bones = BoneNames(model, mesh.Source);
            Triangles = bare ? BareTriangles(mesh) : ShownTriangles(mesh, attributes);
        }

        internal static string[] BoneNames(Ape.DecodedModel model, Ape.DecodedMesh mesh) {
            var names = new string[mesh.Palette.Length];
            for(var b = 0; b < names.Length; b++) {
                var index = mesh.Palette.Span[b];
                names[b] = index < model.AllBones.Length ? model.AllBones.Span[index] : string.Empty;
            }
            return names;
        }

        // A cut part can end in one or two corners. Don't borrow the start of the next part.
        private static ReadOnlyMemory<int> ShownTriangles(Ape.BoundMesh mesh, uint attributes) {
            var drawn = mesh.Drawn.Corners;
            int[]? whole = null;
            int read = 0, kept = 0;
            foreach(var part in mesh.Source.Parts.Span) {
                if((part.Attributes & ~attributes) != 0) continue;
                var count = part.Count - part.Count % 3;
                if(whole == null && count != part.Count) {
                    whole = new int[drawn.Length];
                    drawn.Span[..read].CopyTo(whole);
                }
                if(whole != null) drawn.Span.Slice(read, count).CopyTo(whole.AsSpan(kept));
                read += part.Count;
                kept += count;
            }
            return whole == null ? drawn : whole.AsMemory(0, kept);
        }

        // A base glove has no drawn mask. Keep the file's triangle order even if its parts overlap.
        private static ReadOnlyMemory<int> BareTriangles(Ape.BoundMesh mesh) {
            var raw = mesh.Source.View().Corners;
            var original = mesh.Drawn.OriginalVertices.Span;
            if(original.Length == mesh.Source.Positions.Length) return raw;
            var index = new int[mesh.Source.Positions.Length];
            Array.Fill(index, -1);
            for(var i = 0; i < original.Length; i++) index[original[i]] = i;
            var mapped = raw.ToArray();
            for(var i = 0; i < mapped.Length; i++) if(mapped[i] >= 0) mapped[i] = index[mapped[i]];
            return mapped;
        }

        internal readonly struct DrawnVertices(Ape.BoundMesh mesh) {
            internal int Count => mesh.Vertices.Length;
            internal FileVertex this[int index] => new(mesh.Source, mesh.Drawn.OriginalVertices.Span[index]);
        }

        internal readonly struct FileVertex(Ape.DecodedMesh source, int index) {
            internal Vector3 Position => source.Positions.Span[index];
            internal Vector3 Normal => source.Normals.Span[index];
            internal ReadOnlySpan<byte> Indices => source.Indices.Span.Slice(index * source.Slots, source.Slots);
            internal ReadOnlySpan<byte> Shares => source.Weights.Span.Slice(index * source.Slots, source.Slots);
            internal FileWeights Weights => new(source.Weights.Slice(index * source.Slots, source.Slots));
        }

        internal readonly struct FileWeights(ReadOnlyMemory<byte> weights) {
            internal int Length => weights.Length;
            internal float this[int k] => weights.Span[k] / 255f;
        }
    }

    internal static HandPoint? HandPointOf(SkinCloud cloud, SkinMesh mesh, int index, string top, bool reshaped) {
        var vertex = mesh.Bound.Vertices.Span[index];
        if(vertex.Count == 0) return null;
        var influences = mesh.Bound.Influences.Span.Slice(vertex.FirstInfluence, vertex.Count);
        return SkinBuilder.Hand(cloud, top, vertex.Rest, influences, mesh.Vertices[index].Shares, reshaped);
    }

    // A lip or tongue spot was saved after combining repeated weights on the same bone.
    internal static Vector3 SavedRest(HandPoint point, Vector3 original, Func<string, SkinRaces.Affine>? oldShape) {
        var pos = Vector3.Zero;
        for(var k = 0; k < point.Bones.Length; k++)
            pos += (oldShape == null ? original : oldShape(point.Bones[k]).Apply(original)) * point.Weights[k];
        return pos;
    }

    /// <summary>A point past the end of the finger (a long nail sticking out, even in the skin's own material).</summary>
    internal static bool PastFingertip(SkinCloud cloud, HandPoint hp) {
        if(!hp.Top.StartsWith("iv_", StringComparison.Ordinal)) return false;    // (only the tip bones: iv_hito_c_l...)
        var parts = hp.Top.Split('_');
        if(parts.Length < 4) return false;
        var middle = $"j_{parts[1]}_b_{parts[3]}";
        if(!cloud.Rest.TryGetValue(hp.Top, out var tip) || !cloud.Rest.TryGetValue(middle, out var mid)) return false;
        var bone = tip.At - mid.At;
        var length = bone.Length();
        if(length < 1e-4f) return false;
        // the last bit of the finger is about as long as the middle one: anything well past that is nail
        return Vector3.Dot(hp.Rest - tip.At, bone / length) > length * 0.95f;
    }

    /// <summary>A hair material (pubic hair, fur...): it moves with the body's bones, but it isn't skin.</summary>
    internal static bool IsHairMaterial(string material) {
        var name = System.IO.Path.GetFileName(material).ToLowerInvariant();
        return name.Contains("hair") || name.Contains("_hir") || name.Contains("hir_") || name.Contains("pube") || name.Contains("fur");
    }

    /// <summary>How much of a part a model's points cover: the 1.5 cm cubes they touch (rest pose).</summary>
    internal static int Coverage(List<SkinVertex> points) {
        var cubes = new HashSet<(int, int, int)>();
        foreach(var v in points)
            cubes.Add(((int)MathF.Floor(v.Rest.X / CoverCube), (int)MathF.Floor(v.Rest.Y / CoverCube), (int)MathF.Floor(v.Rest.Z / CoverCube)));
        return cubes.Count;
    }

    private const float CoverCube = 0.015f;
}
