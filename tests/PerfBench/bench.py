"""Slappy's performance, version against version, in the running game (through XIV Bridge).

  python -I tests/PerfBench/bench.py build [local upstream pr96]   build into out/builds (never into the game's folder)
  python -I tests/PerfBench/bench.py check                         is everything ready? changes nothing
  python -I tests/PerfBench/bench.py run [--rounds 2] [--only ...] switch, measure, switch... then compare
  python -I tests/PerfBench/bench.py compare [RUN-FOLDER]          the table again (default: the newest run)
  python -I tests/PerfBench/bench.py use local                     put one version in the game's folder
  python -I tests/PerfBench/bench.py restore-settings              after a run that broke off: local's own settings back

Four variants: local with LinkIk's arms and measurements on, local with them off, upstream, PR 96. Before `run`: the dev
plugin at source/bin/Release loaded with automatic reloading, /bridge on, standing still with the camera on your
character's front, whole body in view. During it: hands off the mouse and keyboard, the game in front.

The game's folder is source/bin/Release: a version is switched by copying its build there. What's loaded is told by the
assembly's own id, so a result can't end up under the wrong name.
"""
import argparse
import csv
import ctypes
import datetime
import json
import os
import pathlib
import re
import shutil
import statistics
import subprocess
import sys
import time

HERE = pathlib.Path(__file__).resolve().parent
REPO = HERE.parent.parent
OUT = HERE / "out"
BUILDS = OUT / "builds"
RUNS = OUT / "runs"
SLOT = REPO / "source" / "bin" / "Release"
CONFIG = pathlib.Path(os.environ["APPDATA"]) / "XIVLauncher" / "pluginConfigs" / "GrabbySlappy.json"
KEPT = OUT / "local-settings.json"   # there only while a run is going, or after one that broke off
sys.path.insert(0, str(REPO.parent / "XIV-Bridge" / "tools"))
import bridge  # noqa: E402

SOURCES = {
    "local": REPO,
    "upstream": REPO / ".claude" / "worktrees" / "bench-upstream",
    "pr96": REPO / ".claude" / "worktrees" / "bench-pr96",
}
LINKIK = {"ArmRebuild": True, "MeasuredSpots": True, "SurfaceSkin": True}
VARIANTS = {
    "local-linkik": ("local", LINKIK),
    "local-off": ("local", {"ArmRebuild": False, "MeasuredSpots": False, "SurfaceSkin": True}),
    "upstream": ("upstream", {}),
    "pr96": ("pr96", {}),
}
LOCAL_ONLY = ("ArmRebuild", "MeasuredSpots", "SurfaceSkin", "DpsRestHands", "AnimSync")   # settings the others drop when they save
IDENTIFY = 'return PluginInstance("GrabbySlappy").GetType().Assembly.ManifestModule.ModuleVersionId.ToString();'
PUT_BACK = """
using GrabbySlappy;
var p = (Plugin)PluginInstance("GrabbySlappy");
var changed = new List<string>();
foreach(var (name, value) in (System.Text.Json.Nodes.JsonObject)Args["kept"]) {
    var field = p.config.GetType().GetField(name);
    object was = field.GetValue(p.config);
    object want = field.FieldType == typeof(bool) ? value.GetValue<bool>() : field.FieldType.IsEnum ? Enum.ToObject(field.FieldType, value.GetValue<int>()) : value.GetValue<int>();
    if(!want.Equals(was)) { field.SetValue(p.config, want); changed.Add(name); }
}
foreach(var one in (System.Text.Json.Nodes.JsonArray)Args["people"]) {
    var (list, id, value) = ((string)one[0], (string)one[1], (Settings.EmotePolicy)one[2].GetValue<int>());
    if(list == "auto") { if(p.config.AutoPairPrefs.Find(a => a.Ident == id) is { AnimSync: null } pref) { pref.AnimSync = value; changed.Add("a person's Animation Sync"); } }
    else if((list == "" ? p.config.SyncPairs : p.config.CharacterSyncs.TryGetValue(list, out var c) ? c.Pairs : null)?.Find(s => s.Uid == id) is { AnimSync: null } pair) { pair.AnimSync = value; changed.Add("a pair's Animation Sync"); }
}
if(changed.Count > 0) p.Save();
return changed;
"""


class Stop(Exception):
    pass


def sh(*command, cwd=REPO):
    done = subprocess.run([str(c) for c in command], cwd=cwd, capture_output=True, text=True, encoding="utf-8", errors="replace")
    if done.returncode:
        raise Stop(f"{command[0]} failed:\n{(done.stdout + done.stderr)[-3000:]}")
    return done.stdout.strip()


def mvid(dll):
    """The assembly's own id, as the game tells it."""
    path = str(dll).replace("'", "''")
    return sh("pwsh", "-NoProfile", "-Command",
              f"$s=[IO.File]::OpenRead('{path}'); $r=[Reflection.Metadata.PEReaderExtensions]::GetMetadataReader("
              "[Reflection.PortableExecutable.PEReader]::new($s)); $r.GetGuid($r.GetModuleDefinition().Mvid).ToString(); $s.Dispose()")


def info(name):
    file = BUILDS / f"{name}.json"
    if not file.exists():
        raise Stop(f"no build of {name}: run  bench.py build {name}")
    return json.loads(file.read_text(encoding="utf-8"))


# ---------------------------------------------------------------- build

def build(names):
    for name in names or SOURCES:
        source, folder = SOURCES[name], BUILDS / name
        if folder.exists():
            shutil.rmtree(folder)   # (only ever made here)
        print(f"building {name}...", flush=True)
        sh("dotnet", "build", source / "source" / "GrabbySlappy.csproj", "-c", "Release", "-o", folder, "-v", "q", "--nologo", "-clp:ErrorsOnly", cwd=source)
        note(name)


def note(name):
    source = SOURCES[name]
    about = {"commit": sh("git", "log", "-1", "--format=%h %s", cwd=source),
             "changed": sh("git", "status", "--porcelain", "--untracked-files=no", cwd=source).splitlines(),
             "mvid": mvid(BUILDS / name / "GrabbySlappy.dll"), "built": f"{datetime.datetime.now():%Y-%m-%d %H:%M}"}
    if (source / "LinkIk" / ".git").exists():
        about["linkik"] = sh("git", "log", "-1", "--format=%h %s", cwd=source / "LinkIk")
    (BUILDS / f"{name}.json").write_text(json.dumps(about, indent=1), encoding="utf-8")
    print(f"  {name}: {about['commit']}" + (f", {len(about['changed'])} uncommitted files" if about["changed"] else ""))


# ---------------------------------------------------------------- the game

def loaded():
    """The id of the Slappy that's running, or None while it's off or loading."""
    try:
        return bridge.call("exec", {"code": IDENTIFY, "args": {}, "timeout_seconds": 20, "read_only": True}, timeout=40).get("result")
    except RuntimeError:
        return None


def use(name, wait=90):
    """The build copied into the game's folder; waits until the game has loaded that very one."""
    want = info(name)["mvid"]
    if loaded() == want:
        return
    source = BUILDS / name
    files = [f for f in source.iterdir() if f.is_file()]
    files.sort(key=lambda f: f.name == "GrabbySlappy.dll")   # (the one Dalamud watches: last, when the rest is there)
    for f in files:
        shutil.copy2(f, SLOT / f.name)
    os.utime(SLOT / "GrabbySlappy.dll")
    end = time.monotonic() + wait
    while time.monotonic() < end:
        time.sleep(2)
        if loaded() == want:
            print(f"  {name} loaded")
            time.sleep(5)   # (its own start-up over)
            return
    raise Stop(f"{name} was copied to {SLOT} but the game didn't load it: is the dev plugin there on, with automatic reloading?")


def cpu(seconds=3.0):
    """How busy the whole processor is, in percent (the game included)."""
    def read():
        idle, kernel, user = (ctypes.c_ulonglong() for _ in range(3))
        ctypes.windll.kernel32.GetSystemTimes(ctypes.byref(idle), ctypes.byref(kernel), ctypes.byref(user))
        return idle.value, kernel.value + user.value
    idle, total = read()
    time.sleep(seconds)
    idle2, total2 = read()
    return round(100 * (1 - (idle2 - idle) / max(total2 - total, 1)))


def check(names):
    problems = []
    built = {}
    for name in dict.fromkeys(["local", *(VARIANTS[v][0] for v in names)]):   # (local: always, it's put back at the end)
        try:
            built[name] = info(name)
            print(f"{name:9} {built[name]['commit']}" + (f"  (LinkIk {built[name]['linkik']})" if "linkik" in built[name] else ""))
        except Stop as stop:
            problems.append(str(stop))
    if "local" in built:
        now = sh("git", "log", "-1", "--format=%h %s")
        link = sh("git", "log", "-1", "--format=%h %s", cwd=REPO / "LinkIk")
        if (now, link) != (built["local"]["commit"], built["local"].get("linkik")):
            problems.append("local has moved on since it was built: run  bench.py build local")
        if sh("git", "status", "--porcelain", "--untracked-files=no"):
            print("note: local has uncommitted changes")
    try:
        status = bridge.call("status", {})
        health = status.get("health", {})
        if not status.get("loggedIn"):
            problems.append("no character logged in")
        if status.get("gpose"):
            problems.append("leave GPose")
        if health.get("driver"):
            problems.append(f"another session has the game: {health['driver']}")
        automation = bridge.call("automation")
        if not automation.get("ready"):
            problems.append(automation.get("notReady") or "automation is off: type /bridge on")
        now = loaded()
        name = next((n for n, b in built.items() if b["mvid"] == now), None)
        print(f"in game:  {name or ('another build' if now else 'Slappy is not loaded')}")
        if not now:
            problems.append("Slappy isn't loaded")
    except (OSError, RuntimeError) as error:
        problems.append(f"XIV Bridge doesn't answer: {error}")
    busy = cpu()
    print(f"processor {busy}% busy")
    if busy > 60:
        print("note: other work is running; close it for numbers you can trust")
    for problem in problems:
        print(f"PROBLEM: {problem}")
    return not problems


def measure(variant, folder, number, seconds):
    name, settings = VARIANTS[variant]
    use(name)
    busy = cpu()
    try:
        done = bridge.run_script(HERE / "workload.csx", {"seconds": seconds, "settings": settings}, timeout_seconds=300)
    finally:
        cleaned = bridge.call("exec.cleanup", timeout=120)
    result = done.get("result")
    if not isinstance(result, dict):
        raise Stop(f"{variant}: {result or json.dumps(done)[:1500]}")
    if result["mvid"] != info(name)["mvid"]:
        raise Stop(f"{variant}: another build was measured ({result['mvid']})")
    stem = f"{number:02}_{variant}"
    for end in ("_report.txt", "_frames.csv"):
        shutil.copy2(pathlib.Path(result["folder"]) / (result["stem"] + end), folder / (stem + end))
    result.update(variant=variant, cpu=busy, build=info(name), cleanup=cleaned.get("userData"))
    (folder / f"{stem}.json").write_text(json.dumps(result, indent=1), encoding="utf-8")
    if settings.get("ArmRebuild"):
        plain = [p["name"] for p in result["parts"] if any(p["hands"]) and True not in p["rebuiltArm"]]
        if plain:
            print(f"  WARNING: LinkIk's arm wasn't used in: {', '.join(plain)}")
    print(f"  {variant}: done, processor {busy}% busy before it")


def run(names, rounds, seconds):
    if not check(names):
        raise Stop("not ready")
    keep_settings()
    folder = RUNS / f"{datetime.datetime.now():%Y%m%d_%H%M%S}"
    folder.mkdir(parents=True)
    shutil.copy2(CONFIG, folder / "GrabbySlappy.before.json")
    order = [v for r in range(rounds) for v in (names if r % 2 == 0 else names[::-1])]   # (there and back: a drift hits all alike)
    print(f"\n{len(order)} runs, about {len(order) * (10 * seconds + 90) / 60:.0f} minutes. Click into the game, then hands off.\n", flush=True)
    failed = []
    try:
        for number, variant in enumerate(order, 1):
            print(f"[{number}/{len(order)}] {variant}", flush=True)
            for attempt in (1, 2):
                try:
                    measure(variant, folder, number, seconds)
                    break
                except (Stop, RuntimeError) as error:
                    print(f"  {error}")
                    if attempt == 2 or "ERROR: the mouse was moved" in str(error) or "isn't in front" in str(error):
                        raise
    except (Stop, RuntimeError) as error:
        failed.append(str(error))
    finally:
        try:
            restore_settings()
        except (Stop, RuntimeError, OSError) as error:
            print(f"local's own settings are NOT back yet ({error}): run  bench.py restore-settings")
    if any(folder.glob("*_frames.csv")):
        compare(folder)
    if failed:
        raise Stop("stopped early: " + failed[0])


def keep_settings():
    """The settings only local has: the others drop them when they save, so they're kept here until local is back."""
    if KEPT.exists():
        print("a run broke off before this one: putting local's settings back first")
        restore_settings()
    now = json.loads(CONFIG.read_text(encoding="utf-8-sig"))
    KEPT.write_text(json.dumps({"kept": {n: now[n] for n in LOCAL_ONLY if n in now}, "people": people(now)}), encoding="utf-8")


def people(config):
    """What's set per person that only local has (Animation Sync): [list, who, value]; the list is auto, "" (this character's pairs) or a character's."""
    lists = [("auto", "Ident", config.get("AutoPairPrefs")), ("", "Uid", config.get("SyncPairs"))]
    lists += [(who, "Uid", own.get("Pairs")) for who, own in (config.get("CharacterSyncs") or {}).items() if isinstance(own, dict)]
    return [[name, one[key], one["AnimSync"]] for name, key, ones in lists for one in ones or [] if one.get("AnimSync") is not None]


def restore_settings():
    if not KEPT.exists():
        print("nothing to put back")
        return
    use("local")
    kept = json.loads(KEPT.read_text(encoding="utf-8"))
    try:
        changed = bridge.call("exec", {"code": PUT_BACK, "args": kept, "timeout_seconds": 20}).get("result")
    finally:
        bridge.call("exec.cleanup", timeout=120)
    KEPT.unlink()
    print("local's own settings: " + (f"put back {', '.join(changed)}" if changed else "as they were"))


# ---------------------------------------------------------------- compare

def share(values, part):
    values = sorted(values)
    return values[min(len(values) - 1, max(0, round(len(values) * part + .5) - 1))]


def read_run(frames):
    """A run's parts: {part: numbers}."""
    parts = {}
    with open(frames, encoding="utf-8", newline="") as file:
        for row in csv.DictReader(file):
            if not row["part"].startswith("("):
                parts.setdefault(row["part"], []).append(row)
    out = {}
    for name, rows in parts.items():
        ours, whole = [float(r["ours_ms"]) for r in rows], [float(r["frame_ms"]) for r in rows]
        out[name] = {"ours": statistics.fmean(ours), "p99": share(ours, .99), "worst": max(ours), "kb": statistics.fmean(float(r["our_kb"]) for r in rows),
                     "frame": statistics.median(whole), "frame99": share(whole, .99), "spikes": sum(r["cause"] in ("Ours", "OurCompile") for r in rows), "frames": len(rows)}
    return out


def read_steps(report):
    """Our steps' own ms a frame, from the report's fourth section: {part: {step: ms}}."""
    out, part = {}, None
    text = report.read_text(encoding="utf-8")
    for line in text.partition("4. OUR STEPS")[2].splitlines():
        if head := re.match(r"\s+\[(.+?)\]  ", line):
            part = out.setdefault(head[1], {})
        elif part is not None and (row := re.match(r"\s+([\d.]+)\s+[\d.]+\s+[\d.]+\s+[\d.]+\s\s(\S.*)$", line)):
            part[row[2]] = float(row[1])
    return out


def compare(folder):
    runs, steps, about = {}, {}, {}
    for frames in sorted(folder.glob("*_frames.csv")):
        stem = frames.name.removesuffix("_frames.csv")
        variant = stem.split("_", 1)[1]
        runs.setdefault(variant, []).append(read_run(frames))
        steps.setdefault(variant, []).append(read_steps(folder / f"{stem}_report.txt"))
        about.setdefault(variant, []).append(json.loads((folder / f"{stem}.json").read_text(encoding="utf-8")))
    if not runs:
        raise Stop(f"no runs in {folder}")
    names = [v for v in VARIANTS if v in runs]
    parts = list(runs[names[0]][0])
    text = [f"# Slappy performance, {folder.name}", ""]
    for v in names:
        b = about[v][0]["build"]
        text.append(f"- **{v}**: {b['commit']}" + (f", LinkIk {b['linkik']}" if "linkik" in b else "") + (f", {len(b['changed'])} uncommitted files" if b["changed"] else "")
                    + f"; {len(runs[v])} runs, processor {'/'.join(str(a['cpu']) for a in about[v])}% busy before them")
    cameras = [a["camera"] for v in names for a in about[v]]
    apart = max(sum((x - y) ** 2 for x, y in zip(c, cameras[0])) ** .5 for c in cameras)
    if apart > .05:
        text.append(f"- **Warning:** the camera moved between runs ({apart * 100:.0f} cm)")

    def table(title, key, digits):
        text.extend(["", f"## {title}", "", "| part | " + " | ".join(names) + " |", "|---|" + "---:|" * len(names)])
        for part in parts:
            cells = []
            for v in names:
                found = [r[part][key] for r in runs[v] if part in r]
                if not found:
                    cells.append("-")
                    continue
                spread = f" ({min(found):.{digits}f}-{max(found):.{digits}f})" if len(found) > 1 else ""
                cells.append(f"{statistics.fmean(found):.{digits}f}{spread}")
            text.append(f"| {part} | " + " | ".join(cells) + " |")

    table("Slappy's own time, ms a frame (between runs)", "ours", 2)
    table("Slappy's own time, 1 frame in 100 over (ms)", "p99", 2)
    table("Slappy's worst frame (ms)", "worst", 1)
    table("Garbage Slappy makes, KB a frame", "kb", 1)
    table("Whole frame, the usual one (ms; a frame limit hides differences here)", "frame", 2)
    table("Whole frame, 1 in 100 over (ms)", "frame99", 1)
    table("Spikes that were Slappy's", "spikes", 1)

    text.extend(["", "## Biggest differences by step (own ms a frame)", "", "| part | step | " + " | ".join(names) + " |", "|---|---|" + "---:|" * len(names)])
    rows = []
    for part in parts:
        for step in {s for v in names for r in steps[v] for s in r.get(part, {})}:
            means = [statistics.fmean(r.get(part, {}).get(step, 0) for r in steps[v]) for v in names]
            rows.append((max(means) - min(means), part, step, means))
    for _, part, step, means in sorted(rows, key=lambda r: -r[0])[:25]:
        text.append(f"| {part} | {step} | " + " | ".join(f"{m:.3f}" for m in means) + " |")
    result = folder / "comparison.md"
    result.write_text("\n".join(text) + "\n", encoding="utf-8")
    print("\n" + "\n".join(text[:text.index("## Slappy's worst frame (ms)")]) + f"\nAll of it: {result}")


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest="command", required=True)
    commands.add_parser("build").add_argument("names", nargs="*", metavar="NAME")
    for name in ("check", "run"):
        commands.add_parser(name).add_argument("--only", nargs="+", choices=VARIANTS, default=list(VARIANTS))
    commands.choices["run"].add_argument("--rounds", type=int, default=2)
    commands.choices["run"].add_argument("--seconds", type=float, default=6, help="each part's length")
    commands.add_parser("compare").add_argument("folder", nargs="?", type=pathlib.Path)
    commands.add_parser("use").add_argument("name", choices=SOURCES)
    commands.add_parser("restore-settings")
    args = parser.parse_args()
    try:
        if args.command == "build":
            if unknown := set(args.names) - set(SOURCES):
                raise Stop(f"unknown: {', '.join(unknown)}")
            build(args.names)
        elif args.command == "check":
            return 0 if check(args.only) else 1
        elif args.command == "run":
            run(args.only, args.rounds, args.seconds)
        elif args.command == "compare":
            folder = args.folder or max((f for f in RUNS.glob("*") if f.is_dir()), default=None)
            if folder is None:
                raise Stop("no runs yet")
            compare(folder)
        elif args.command == "use":
            use(args.name)
        else:
            restore_settings()
    except (Stop, RuntimeError, OSError) as error:
        print(f"STOPPED: {error}")
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
