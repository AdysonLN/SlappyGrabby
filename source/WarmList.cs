using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using Ape.Posing;

namespace GrabbySlappy;

/// <summary>What there is to compile ahead (Warm.cs): ours, and a library's.</summary>
internal static class WarmList {
    /// <summary>Methods worth compiling ahead, including generics made with structs.</summary>
    /// <returns>With the types a generic one is made with.</returns>
    internal static List<(MethodBase Method, RuntimeTypeHandle[]? With)> WarmMethods(Assembly of) {
        var found = new List<(MethodBase Method, RuntimeTypeHandle[]? With)>();
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        void Local(MethodBase method) {
            if(method.IsAbstract || method.ContainsGenericParameters || (method.Attributes & MethodAttributes.PinvokeImpl) != 0 ||
               (method.MethodImplementationFlags & (MethodImplAttributes.CodeTypeMask | MethodImplAttributes.InternalCall)) != MethodImplAttributes.IL) return;
            // Only property accessors need an IL size check. Reading every body to sort the queue
            // also materializes its locals and exception clauses before any worker can start.
            if(method.IsSpecialName && (method.Name.StartsWith("get_", StringComparison.Ordinal) || method.Name.StartsWith("set_", StringComparison.Ordinal)) &&
               method.GetMethodBody()?.GetILAsByteArray() is { Length: <= 8 }) return;
            // Typed equality and hashing are hot in dictionaries. Leave the generated wrappers for first use.
            if((method.Name is "PrintMembers" or "ToString" or "<Clone>$" or "Deconstruct" or "op_Equality" or "op_Inequality" ||
                method.Name == "Equals" && method.GetParameters() is [{ ParameterType: var arg }] && arg == typeof(object)) &&
               method.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), false)) return;
            found.Add((method, null));
        }
        // The bone hook can run as soon as the main batch finishes. These poses run in that
        // hook, while point layouts and the practice hold can compile on the first body worker.
        var body = of == typeof(Ape.BodyShape).Assembly;
        var plugin = of == typeof(WarmList).Assembly;
        Type[] types = body ? [typeof(Ape.BodyPose), typeof(Ape.BodySpot), typeof(Ape.BodyShape),
            typeof(Ape.ArmFrame), typeof(Ape.CrowdPerson), typeof(Ape.HandWay), typeof(Ape.HandSeat),
            typeof(ArmPlacer), typeof(ArmPlaceState), typeof(ArmBones), typeof(ArmReachSolver), typeof(TwoBone),
            typeof(HandShapes), typeof(PalmFrame), typeof(PalmPlacement), typeof(PoleSpring), typeof(TurnSolver),
            typeof(ElbowSolver), typeof(MotionMath), typeof(MotionTransform), typeof(LimpLimb), typeof(PinSolver),
            typeof(PoseRig), typeof(BodyReach), typeof(ReachRig), typeof(ObstacleBody),
            typeof(ArmGuide), typeof(ArmGuideState), typeof(ArmGuideDriver), typeof(ArmGuideGoal), typeof(ArmSample),
            typeof(ArmTransfer), typeof(JointLimits), typeof(JumpEase), typeof(TurnEase), typeof(HandShapeEase),
            typeof(PalmRest), typeof(FingerMeasure), typeof(AxialSurface), typeof(ThumbRound), typeof(Ape.GraspTube),
            typeof(Ape.CapsuleBody), typeof(PalmContact), typeof(Ape.ArmPose), typeof(Ape.ArmLimits),
            typeof(ArmPlaceHistory), typeof(PlacedArm), typeof(ArmGuideSearch)] : of.GetTypes();
        foreach(var type in types) {
            LocalType(type);
            // The first grip also needs the guide's rotations and the hand's nested rim search.
            if(body) foreach(var nested in type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)) LocalType(nested);
        }
        void LocalType(Type type) {
            if(type.ContainsGenericParameters) return;
            // Warm feature entry points, callbacks and shared static helpers. Private instance
            // helpers behind a feature can wait until it runs. Keep nested state machines intact.
            var optional = type.Name.EndsWith("Window", StringComparison.Ordinal) || type.Name.EndsWith("Commands", StringComparison.Ordinal);
            var defer = plugin && !type.IsNested && !FrameHelpers(type.Name);
            foreach(var method in type.GetMethods(all)) {
                if(defer && method.IsPrivate && !method.IsVirtual &&
                   (optional || !method.IsStatic && !method.IsSpecialName && !method.Name.StartsWith('<'))) continue;
                Local(method);
            }
            foreach(var ctor in type.GetConstructors(all)) Local(ctor);
        }
        // A metadata scan here would bring back generic calls from every unused solver.
        if(body) return found;
        static bool Struct(Type t) => t.IsValueType;
        var generic = new HashSet<Type>();
        void Made(MethodBase method, Type? type) {
            if(method.IsAbstract || method.ContainsGenericParameters) return;
            Type[] with = type is { IsConstructedGenericType: true } ? type.GetGenericArguments() : [];
            if(method.IsGenericMethod) with = [.. with, .. method.GetGenericArguments()];
            if(Array.Exists(with, Struct)) found.Add((method, Array.ConvertAll(with, w => w.TypeHandle)));
        }
        References(of, method => {
            Made(method, method.DeclaringType);
            if(method.DeclaringType is { IsConstructedGenericType: true, ContainsGenericParameters: false } type) generic.Add(type);
        });
        // A single lookup used to pull in bulk copies and set operations for every closed type.
        // Filter only the extra helpers here. Direct references above always get their turn.
        foreach(var type in generic) {
            var definition = type.GetGenericTypeDefinition();
            foreach(var method in type.GetMethods(all & ~BindingFlags.Public))
                if(!method.IsGenericMethodDefinition && !method.Name.Contains('.') && !ColdHelper(definition, method.Name)) Made(method, type);
        }
        return found;
    }

    // These helpers run synchronously in the first pose or the first frame with a prop or ghost hand.
    private static bool FrameHelpers(string name) => name is
        "HandPreview" or "HandPoser" or "HandPlans" or "HandReach" or "HandGrips" or "Holds" or "Arms" or
        "GhostMesh" or "GhostSkins" or "SkinNow" or "Shafts" or "CumAim" or "ToyPosing" or
        "PropScene" or "PropHands" or "PropDoings" or "PropWords" or "PropModels" or "PropHeads" or
        "PropsFrame" or "PropsDrawn" or "PropFaces" or "PropBones" or "Props" or
        "DrinkLevel" or "GlassIce" or "PropPours" or "PropCalm" or "RpMix" or "Fireworks" or "PropSounds" or
        "Grips" or "Leaning" or "SmokeAir" or "PropLife" or "Wrecks" or "Carrying";

    private static bool ColdHelper(Type definition, string name) {
        if(definition == typeof(Dictionary<,>)) return name is "AddRange" or "CopyEntries" or "CopyTo" or "IsCompatibleKey";
        if(definition == typeof(List<>)) return name is "GrowForInsertion" or "IsCompatibleObject";
        if(definition == typeof(HashSet<>)) return name is "SymmetricExceptWithEnumerable" or "SymmetricExceptWithUniqueHashSet"
            or "CheckUniqueAndUnfoundElements" or "IntersectWithEnumerable" or "IntersectWithHashSetWithSameComparer" or "IsSubsetOfHashSetWithSameComparer";
        if(definition == typeof(System.Collections.Concurrent.ConcurrentDictionary<,>)) return name is "InitializeFromCollection"
            or "GetCapacityFromCollection" or "CopyToPairs" or "CopyToObjects" or "CopyToEntries" or "ThrowKeyNotFoundException" or "ThrowIfInvalidObjectValue";
        return false;
    }

    private static unsafe void References(Assembly of, Action<MethodBase> visit) {
        var module = of.ManifestModule;
        void Read(int token) {
            MethodBase? method;
            try { method = module.ResolveMethod(token); } catch(Exception) { return; }
            if(method != null) visit(method);
        }
        // A closed generic call either names a constructed type or has a MethodSpec of its own.
        // Read the loaded image, including when Dalamud loaded it from memory.
        if(!of.TryGetRawMetadata(out var data, out int length)) {
            // Some hosts don't expose the raw image. Resolve through the module as before.
            foreach(var table in new[] { 0x0A000000, 0x2B000000 })
                for(int row = 1; ; row++) {
                    MemberInfo? member;
                    try { member = module.ResolveMember(table + row); }
                    catch(ArgumentOutOfRangeException) { break; }
                    catch(Exception) { continue; }
                    if(member is MethodBase method) visit(method);
                }
            return;
        }
        try {
            var metadata = new MetadataReader(data, length);
            foreach(var handle in metadata.MemberReferences) {
                var member = metadata.GetMemberReference(handle);
                if(member.Parent.Kind == HandleKind.TypeSpecification && member.GetKind() == MemberReferenceKind.Method)
                    Read(MetadataTokens.GetToken(handle));
            }
            int count = metadata.GetTableRowCount(TableIndex.MethodSpec);
            for(int i = 1; i <= count; i++) Read(MetadataTokens.GetToken(MetadataTokens.MethodSpecificationHandle(i)));
        } finally { GC.KeepAlive(of); }
    }
}
