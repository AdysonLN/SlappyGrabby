using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;

namespace GrabbySlappy;

// The hands' code compiled ahead, on a quiet thread of its own as the plugin loads: .NET compiles a method the first time
// it's run, and the big ones took so long that the first grab (or the first ghost hand) froze the game for a moment. A
// plugin's code is compiled whole the first time, so what's made here is what runs. Nothing is run, only compiled; one
// that can't be is left for its first use, as before.
public sealed partial class Plugin {
    private volatile string warmNote = "not yet";
    private volatile bool warmStop;

    // (the ones a first grab, slide or ghost hand runs that take the longest to compile - their local functions with them)
    private static readonly string[] WarmNames = {
        "ApplyHandSet", "ElbowSwingFor", "Release", "KissLegsApply", "WrapFingers", "CaptureGhostHand", "MeshPick", "TryPlanHands", "UpdateDelta",
        "Signature", "CancelAfterUs", "SkinBoneNow", "AnchorHand", "AddTargets", "ApplyChain", "FingerReachBend", "HandsLegs", "StepAndApply", "DrawFrom",
        "ShaftGripFromArm", "TableGrip", "JointLimitsOne", "SolveHandPreview", "MakeGhostSkin", "DrawNativeGhost", "BlendArm", "HandsTwist", "WrapJoint",
        "NaturalArmRest", "AddTorsoOf", "GhostSkinBonesOf", "ApplyHands", "PoseFingers", "SideSolve", "Run", "RequestSkin", "PartFrame", "Follow", "FingerFollow",
        "DropGoneHolds", "SkinNow", "GripFrame", "ModelFiles", "PresetFor", "ClearPole", "Read", "CrouchShownBone", "PoseNaturalArm", "SlapOne", "SlapBoth",
        "UpdatePartners", "FrameTurn", "CaptureGhostSkin", "ShaftRing", "KeepHeadOnTarget", "HandMeet", "TurnFrame", "UpdateHandPreview", "PickHands", "PickSkin",
        "PickBonesNear", "SideReach", "CompleteHand", "DragOne", "HandsBack", "ResetToReference", "PalmDepth", "PoseSkin", "UploadSkin", "ShaftFrame", "RecordPre",
        "PenisRing", "PrepareNativeGhost", "Search", "AnchorNow", "BuildTorso", "FindTargets", "UpdateInteraction", "NewPlannedHold", "StartGrip", "HandPointNow",
        "HandSkinOn", "SkinPointNow", "NearestSkin", "SkinGap", "RotateSubtree", "PalmNormal", "FingersSeen", "TryStartHands", "BoneIndex", "InitializeShaders",
        "InitializeStates", "InitializeTargets", "OnTargets", "SkinTarget", "Pose",
        // (...and a sign or a toy moved by its handle)
        "Give", "Look", "Uneasy", "AnglesOf", "Aim", "Place", "Step", "Plan", "Past", "Off", "PlaceHand", "EaseEdit", "ToyByHand", "ElbowHandle", "ArcToyInto", "TurnUpperBody", "PoseSign", "PoseToyArm",
    };

    private void WarmUp() {
        var thread = new Thread(() => {
            var started = Stopwatch.GetTimestamp();
            int done = 0, failed = 0;
            try {
                foreach(var method in WarmMethods()) {
                    if(warmStop) return;
                    try { RuntimeHelpers.PrepareMethod(method.MethodHandle); done++; } catch(Exception) { failed++; }
                }
                HandPlace.Load();
                warmNote = FormattableString.Invariant($"{done} methods in {Stopwatch.GetElapsedTime(started).TotalMilliseconds:0} ms, on another thread{(failed > 0 ? $" ({failed} left for later)" : "")}");
            } catch(Exception ex) { warmNote = $"stopped ({ex.Message})"; }
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Slappy & Grabby warm-up" };
        thread.Start();
    }

    private static List<MethodBase> WarmMethods() {
        var wanted = new HashSet<string>(WarmNames, StringComparer.Ordinal);
        var found = new List<MethodBase>();
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        void From(Type type) {
            if(type.ContainsGenericParameters) return;
            foreach(var method in type.GetMethods(all)) {
                // ("<WrapFingers>g__Gap|12_3": a function inside WrapFingers)
                var name = method.Name;
                if(name.Length > 1 && name[0] == '<' && name.IndexOf('>') is > 1 and var end) name = name[1..end];
                if(wanted.Contains(name) && !method.ContainsGenericParameters && !method.IsAbstract && method.GetMethodBody() != null) found.Add(method);
            }
        }
        From(typeof(Plugin));
        // (its own small types: the lambdas' too, and the arm solver)
        foreach(var nested in typeof(Plugin).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)) From(nested);
        From(typeof(NaturalArm));
        From(typeof(HandPlace));
        From(typeof(HandPlaceArm));
        // (the biggest first: a quick first grab waits for the least)
        found.Sort((a, b) => (b.GetMethodBody()?.GetILAsByteArray()?.Length ?? 0).CompareTo(a.GetMethodBody()?.GetILAsByteArray()?.Length ?? 0));
        return found;
    }
}
