// Timeout: 300
// One benchmark run, the same in every version of the plugin: run through XIV Bridge by bench.py, recorded by the plugin's
// own recorder (PerfRecord.cs). Your own body is hovered, grabbed and slid over with the real mouse and the real grab key;
// the copy in front of you is held and slid over from the script, since you stand behind it as the camera sees it.
// Only what every version has is named here. What only some have (the rebuilt arm, its settings) goes by reflection.
using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using P = GrabbySlappy.Plugin;

struct Spot { public int X, Y; }
static class Win {
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out Spot at);
    [DllImport("user32.dll")] public static extern bool ClientToScreen(nint window, ref Spot at);
    [DllImport("user32.dll")] public static extern void mouse_event(uint what, uint x, uint y, uint data, nint extra);
    [DllImport("user32.dll")] public static extern void keybd_event(byte key, byte scan, uint flags, nint extra);
    [DllImport("user32.dll")] public static extern uint MapVirtualKeyW(uint code, uint how);
}

const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
var seconds = (double?)Args["seconds"] ?? 6;
var warm = (double?)Args["warm"] ?? 1.5;
var settings = Args["settings"] as JsonObject ?? new JsonObject();

var p = (P)PluginInstance("GrabbySlappy");
if(P.SelfActor() is not { } self) return "ERROR: no character";
var me = self.Address;
if(p.hands[0] != null || p.hands[1] != null || p.press != null) return "ERROR: your hands are busy - let go of everything first";
if(p.testClone != 0) return "ERROR: a test copy is out already - remove it first";
if(p.PerfRecording) return "ERROR: a recording is running already";
if(!p.config.Enabled || !p.config.UseHands || !p.config.MeshPick || !p.config.SnapToSkin) return "ERROR: needs the plugin, hands, mesh pick and snap to skin on";
if(p.config.Key is < 1 or > 254) return $"ERROR: the grab key has to be a single key (it's {p.config.Key})";
var grabKey = (byte)p.config.Key;

// ---- settings: in memory for the run, put back and saved after it
FieldInfo Setting(string name) => p.config.GetType().GetField(name, Any);
var wanted = new Dictionary<string, object> { ["PerfLog"] = false, ["HandPreviewGpu"] = true, ["ShowHandPreview"] = false };
foreach(var (name, value) in settings) wanted[name] = value.GetValue<bool>();
var missing = wanted.Keys.Where(n => Setting(n) == null).ToArray();
if(missing.Length > 0) return "ERROR: this build has no setting " + string.Join(", ", missing);
var before = wanted.Keys.ToDictionary(n => n, n => Setting(n).GetValue(p.config));
var (lockWas, spotWas, farWas, offWas, lieWas, turnWas) = (p.handLock, p.TestCloneSpot, p.TestCloneDistance, p.TestCloneOffset, p.TestCloneLying, p.TestCloneTurn);

var keyDown = false; var buttonDown = new bool[2];
void Key(bool down) {
    if(down == keyDown) return;
    Win.keybd_event(grabKey, (byte)Win.MapVirtualKeyW(grabKey, 0), down ? 0u : 2u, 0);
    keyDown = down;
}
void Button(int side, bool down) {
    if(down == buttonDown[side]) return;
    Win.mouse_event(side == 0 ? (down ? 2u : 4u) : (down ? 8u : 16u), 0, 0, 0, 0);
    buttonDown[side] = down;
}
void LetGo() {
    foreach(var h in p.hands) if(h is { Releasing: false }) { p.LetPartGo(h); h.Releasing = true; }
}
var undone = false;
void Undo() {
    if(undone) return;
    undone = true;
    Button(0, false); Button(1, false); Key(false);
    LetGo();
    p.RemoveTestClone();
    (p.handLock, p.TestCloneSpot, p.TestCloneDistance, p.TestCloneOffset, p.TestCloneLying, p.TestCloneTurn) = (lockWas, spotWas, farWas, offWas, lieWas, turnWas);
    foreach(var (name, value) in before) Setting(name).SetValue(p.config, value);
    p.Save();   // (the plugin saves by itself now and then: a test value it saved is written over)
}
Defer("perf bench: keys, hands, copy and settings back", Undo);

// ---- the mouse
var window = Process.GetCurrentProcess().MainWindowHandle;
Spot? cursor = null;
void Interrupted() {
    if(!P.GameInFront()) throw new InvalidOperationException("the game isn't in front any more");
    if(cursor is { } set && Win.GetCursorPos(out var now) && Math.Abs(now.X - set.X) + Math.Abs(now.Y - set.Y) > 12) throw new InvalidOperationException("the mouse was moved");
}
void Mouse(Vector2 to) {
    Interrupted();
    var corner = new Spot();
    Win.ClientToScreen(window, ref corner);
    var at = to - Dalamud.Interface.Utility.ImGuiHelpers.MainViewport.Pos;
    cursor = new Spot { X = corner.X + (int)MathF.Round(at.X), Y = corner.Y + (int)MathF.Round(at.Y) };
    Win.SetCursorPos(cursor.Value.X, cursor.Value.Y);
}
async Task Until(Func<bool> done, double most, string what) {
    var clock = Stopwatch.StartNew();
    while(!done()) {
        if(clock.Elapsed.TotalSeconds > most) throw new InvalidOperationException($"{what}: not within {most:0} s");
        await NextFrame(1);
    }
}
async Task Hold(double time, Action<double> each = null) {
    var clock = Stopwatch.StartNew();
    while(clock.Elapsed.TotalSeconds < time) {
        if(cursor != null) Interrupted();
        each?.Invoke(clock.Elapsed.TotalSeconds);
        await NextFrame(1);
    }
}

// ---- spots on a body: picked on the body at rest, so they're the same in every version
int Near(nint who, Vector3 want, Vector3 facing) {
    var cloud = p.skins[who]; var best = -1; var off = float.MaxValue;
    for(var i = 0; i < cloud.Vertices.Count; i++) {
        var v = cloud.Vertices[i];
        if(!v.OwnSkin || v.Kind != GrabbySlappy.ZoneKind.Skin || Vector3.Dot(v.RestNormal, facing) < .5f) continue;
        var d = Vector3.Distance(v.Rest, want);
        if(d < off) { off = d; best = i; }
    }
    return best;
}
// Belly, hip, down the front of the thigh, on one side.
int[] Path(nint who, int side) {
    var X = side == 0 ? 1f : -1f; var rest = p.skins[who].Rest; var way = side == 0 ? "l" : "r";
    var stops = new[] { rest["j_sebo_a"].At + new Vector3(X * .04f, 0, .13f), rest["j_kosi"].At + new Vector3(X * .07f, .01f, .13f), rest["j_asi_a_" + way].At + new Vector3(X * .02f, -.1f, .1f) };
    var path = new int[25];
    for(var i = 0; i < path.Length; i++) {
        var t = i / 12f; var leg = Math.Min((int)t, 1);
        path[i] = Near(who, Vector3.Lerp(stops[leg], stops[leg + 1], t - leg), Vector3.UnitZ);
        if(path[i] < 0) throw new InvalidOperationException("no skin found along the path");
    }
    return path;
}
unsafe bool World(nint who, int vertex, out Vector3 at, out Vector3 outward, out Quaternion turn, out Vector3 scale) {
    (at, outward, turn, scale) = (default, default, default, default);
    var pose = P.Pose(who, out _); var cloud = p.skins[who];
    if(pose == null || !P.Root(who, out var root, out turn, out scale) || !p.SkinPointNow(p.BodyFor(who), pose, cloud, cloud.Vertices[vertex], out var model, out var normal)) return false;
    outward = Vector3.Normalize(normal);
    at = root + Vector3.Transform(model * scale, turn);
    return true;
}
Vector2 Screen(int vertex) {
    if(!World(me, vertex, out var at, out _, out _, out _) || !P.GameGui.WorldToScreen(at, out var screen)) throw new InvalidOperationException("the spot isn't on the screen - your whole body has to be in view");
    return screen;
}
// There and back along the path, 4 s a round.
double Along(double time) => (.5 - .5 * Math.Cos(time * Math.PI / 2)) * 24;
Vector2 On(int[] path, double time) {
    var t = Along(time); var i = Math.Min((int)t, 23);
    return Vector2.Lerp(Screen(path[i]), Screen(path[i + 1]), (float)(t - i));
}

// ---- what only some versions have
object Of(string field) => typeof(P).GetField(field, Any)?.GetValue(p);
var rebuilt = settings["ArmRebuild"]?.GetValue<bool>() == true;
object Field(object of, string name) => of?.GetType().GetField(name, Any)?.GetValue(of);
unsafe nint SkeletonNow(nint who) { var pose = P.Pose(who, out _); return pose == null ? 0 : (nint)pose->Skeleton; }
// (the body as it is now: a second copy can be where the first one was, whose preparation is still there)
bool Prepared(nint who) {
    if(!rebuilt) return true;
    if(Of("armScenes") is not System.Collections.IDictionary scenes || !scenes.Contains(who)) return false;
    var body = Field(scenes[who], who == me ? "Mine" : "Theirs");
    return Field(body, "Mesh") is { } mesh && ReferenceEquals(mesh, Field(p.skins[who], "Surface")) && Field(body, "Skeleton") is nint made && made == SkeletonNow(who);
}
void Prepare(nint who) {
    p.RequestSkin(who);
    if(!rebuilt) return;
    typeof(P).GetMethod("RequestSurface", Any)?.Invoke(p, new object[] { who });
    if(who != me && Of("armMaking") is not Task { IsCompleted: false }) typeof(P).GetMethod("PrepareArm", Any)?.Invoke(p, new object[] { me, who });
}
async Task Ready(nint who, string say) => await Until(() => {
    Prepare(who);
    return p.skins.TryGetValue(who, out var c) && c.Done && c.Rest.ContainsKey("j_kosi") && Prepared(who);
}, 60, say + " read and prepared");
bool? NewArm(int side) => p.hands[side] is { } h ? h.GetType().GetField("NewArm", Any)?.GetValue(h) as bool? : null;
var slide = typeof(P).GetMethod("MoveHandTo", Any);
void SlideTo(nint who, int vertex) {
    var a = slide.GetParameters();
    slide.Invoke(p, a.Length == 6
        ? new object[] { who, GrabbySlappy.ZoneKind.Skin, -1, vertex, Activator.CreateInstance(a[4].ParameterType), false }
        : new object[] { who, GrabbySlappy.ZoneKind.Skin, -1, vertex, false });
}

// ---- the parts
var recording = false;
var parts = new List<object>();
async Task Part(string name, Action<double> each = null) {
    if(recording) p.PerfNextPart(name, true);
    await Hold(recording ? seconds : warm, each);
    if(!recording) return;
    p.PerfNextPart("(getting ready)", false);
    parts.Add(new { name, hands = new[] { p.hands[0] is { Releasing: false }, p.hands[1] is { Releasing: false } }, rebuiltArm = new[] { NewArm(0), NewArm(1) } });
}
async Task Grab(int side, int vertex) {
    await Hold(.4, _ => Mouse(Screen(vertex)));
    await Until(() => p.grabOverlayUp, 2, "the grab key taken (a window under the mouse?)");
    await Until(() => p.lastPick is { } hit && hit.Actor == me, 3, "the mouse on your own body (something in front of it?)");
    Mouse(Screen(vertex));
    Button(side, true);
    await Until(() => p.hands[side] is { Releasing: false }, 3, $"your {(side == 0 ? "left" : "right")} hand on it ({p.handsMissWhy})");
    await Hold(1.2);
}
async Task Free() {
    Button(0, false); Button(1, false);
    await NextFrame(2);
    p.handLock = false;
    LetGo();
    await Until(() => p.hands[0] == null && p.hands[1] == null, 8, "the hands let go");
}
async Task Work() {
    int[] left = Path(me, 0), right = Path(me, 1);
    cursor = null;
    Mouse(Dalamud.Interface.Utility.ImGuiHelpers.MainViewport.Pos + new Vector2(60, 60));   // (off your body)
    await Hold(.6);
    await Part("1 idle");
    // the grab key held, the mouse over your own body
    Key(true);
    await Hold(.6, t => Mouse(On(left, 0)));
    await Part("2 hover, no preview", t => Mouse(On(left, t)));
    p.config.ShowHandPreview = true;
    await Hold(1, t => Mouse(On(left, 0)));
    await Part("3 hover, hand preview", t => Mouse(On(left, t)));
    p.config.ShowHandPreview = false;
    // one hand on your own body
    await Grab(0, left[0]);
    await Part("4 own body, one hand still");
    await Part("5 own body, one hand sliding", t => Mouse(On(left, t)));
    await Free();
    // both: the left one locked on, the right one with the mouse
    p.handLock = true;
    await Grab(0, left[6]);
    Button(0, false);
    await Hold(.3);
    await Grab(1, right[0]);
    await Part("6 own body, both hands still");
    await Part("7 own body, both on, one sliding", t => Mouse(On(right, t)));
    await Free();
    Key(false);
    cursor = null;
    // somebody else: a copy of you in front, facing you
    (p.TestCloneSpot, p.TestCloneDistance, p.TestCloneOffset, p.TestCloneLying, p.TestCloneTurn) = (0, .6f, Vector3.Zero, 0, Vector3.Zero);
    p.SpawnTestClone();
    if(p.testClone == 0) throw new InvalidOperationException("no copy: " + p.testCloneNote);
    var other = p.testClone;
    await NextFrame(40);
    await Ready(other, "the copy");
    var over = Path(other, 0);   // (its left side: in front of your right hand)
    if(!World(other, over[0], out var at, out var outward, out var turn, out var scale)) throw new InvalidOperationException("the spot on the copy can't be read");
    p.handLock = true;
    var target = new P.Target(other, GrabbySlappy.ZoneDef.SkinZone, at, Vector2.Zero, 8f, outward, outward, 1f, turn, scale, Vector3.Zero, Vector3.UnitY);
    if(!p.TryStartHands(target, null, 1, over[0], 1f)) throw new InvalidOperationException("no hand on the copy: " + p.handsMissWhy);
    await Hold(2, _ => Prepare(other));
    await Part("8 someone else, one hand still");
    await Part("9 someone else, one hand sliding", t => SlideTo(other, over[(int)Math.Round(Along(t))]));
    await Free();
    p.RemoveTestClone();
    await Hold(1);
    await Part("10 idle again");
}

try {
    await Until(P.GameInFront, 60, "the game in front (click into it)");
    if(!P.CameraPosition(out var camera)) return "ERROR: no camera";
    var forward = new Vector3(MathF.Sin(self.Rotation), 0, MathF.Cos(self.Rotation));
    var to = camera - self.Position;
    var facing = Vector3.Dot(Vector3.Normalize(to with { Y = 0 }), forward);
    if(facing < .8f) return $"ERROR: turn the camera to look at your character's front ({facing:0.00}, needs 0.80)";
    foreach(var (name, value) in wanted) Setting(name).SetValue(p.config, value);
    await Ready(me, "your own body");
    await Work();       // (short, not recorded: code compiled, bodies read)
    recording = true;
    p.PerfStart(false);
    p.PerfNextPart("(getting ready)", false);
    await Work();
    p.PerfStop();
    await Until(() => p.perfNote.StartsWith("Saved") || p.perfNote.StartsWith("Couldn't"), 30, "the report written");
    if(!p.perfNote.StartsWith("Saved")) return "ERROR: " + p.perfNote;
    return new {
        mvid = typeof(P).Assembly.ManifestModule.ModuleVersionId, stem = p.perfNote.Split(' ')[1].Replace("_report.txt", ""), folder = p.PerfFolder,
        camera = new[] { to.X, to.Y, to.Z }, view = new[] { p.viewSize.X, p.viewSize.Y }, parts,
    };
} catch(InvalidOperationException ex) {
    if(p.PerfRecording) { p.PerfStop(); }
    return "ERROR: " + ex.Message;
} finally { Undo(); }
