using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace MAP_MechanoidMechanitor
{
    /// <summary>
    /// CanStartRitualNow 调用作用域：仅管理 ThreadStatic 上下文，不跳过原版。
    /// </summary>
    [HarmonyPatch(typeof(RitualBehaviorWorker), nameof(RitualBehaviorWorker.CanStartRitualNow))]
    public static class GravshipRitualStart_CanStartRitualNow_Scope_Patch
    {
        private const string LogPrefix =
            "[MAP-机械族机械师] GravshipRitualStartPatches：";

        private const int ErrorKeyPushFailed = 879348001;

        [ThreadStatic]
        private static Stack<GravshipCanStartScopeFrame>? scopeStack;

        public sealed class GravshipCanStartScopeFrame
        {
            public RitualBehaviorWorker? Worker;
            public Precept_Ritual? Ritual;
            public TargetInfo Target;
            public bool IsActiveGravshipLaunch;
        }

        [HarmonyPrefix]
        public static void Prefix(
            RitualBehaviorWorker __instance,
            TargetInfo target,
            Precept_Ritual ritual,
            out bool __state)
        {
            __state = false;
            try
            {
                GravshipCanStartScopeFrame frame = new GravshipCanStartScopeFrame
                {
                    Worker = __instance,
                    Ritual = ritual,
                    Target = target,
                    IsActiveGravshipLaunch = IsActiveGravshipLaunchContext(
                        __instance,
                        ritual,
                        target)
                };

                GetScopeStack().Push(frame);
                __state = true;
            }
            catch (Exception ex)
            {
                Log.ErrorOnce(
                    $"{LogPrefix}压入 CanStartRitualNow 作用域失败：{ex}",
                    ErrorKeyPushFailed);
                __state = false;
            }
        }

        [HarmonyFinalizer]
        public static Exception? Finalizer(Exception? __exception, bool __state)
        {
            if (__state)
            {
                Stack<GravshipCanStartScopeFrame> stack = GetScopeStack();
                if (stack.Count > 0)
                {
                    stack.Pop();
                }
            }

            return __exception;
        }

        public static bool IsActiveForSelectedTarget(TargetInfo selectedTarget)
        {
            Stack<GravshipCanStartScopeFrame>? stack = scopeStack;
            if (stack == null || stack.Count == 0)
            {
                return false;
            }

            GravshipCanStartScopeFrame frame = stack.Peek();
            if (!frame.IsActiveGravshipLaunch)
            {
                return false;
            }

            Thing? selectedThing = selectedTarget.Thing;
            Thing? scopedThing = frame.Target.Thing;
            if (selectedThing == null
                || scopedThing == null
                || !ReferenceEquals(selectedThing, scopedThing))
            {
                return false;
            }

            Map? selectedMap = selectedTarget.Map;
            Map? scopedMap = frame.Target.Map;
            if (selectedMap != null
                && scopedMap != null
                && !ReferenceEquals(selectedMap, scopedMap))
            {
                return false;
            }

            return true;
        }

        public static bool TryGetActiveGravshipTarget(out TargetInfo target)
        {
            target = default;
            Stack<GravshipCanStartScopeFrame>? stack = scopeStack;
            if (stack == null || stack.Count == 0)
            {
                return false;
            }

            GravshipCanStartScopeFrame frame = stack.Peek();
            if (!frame.IsActiveGravshipLaunch)
            {
                return false;
            }

            target = frame.Target;
            return true;
        }

        private static bool IsActiveGravshipLaunchContext(
            RitualBehaviorWorker instance,
            Precept_Ritual ritual,
            TargetInfo target)
        {
            if (!ModsConfig.OdysseyActive)
            {
                return false;
            }

            if (instance is not RitualBehaviorWorker_GravshipLaunch)
            {
                return false;
            }

            if (!GravshipLaunchRitualUtility.IsSupportedLaunch(ritual))
            {
                return false;
            }

            if (!target.IsValid || target.Map == null || target.Thing == null)
            {
                return false;
            }

            return target.Thing.TryGetComp<CompPilotConsole>() != null;
        }

        private static Stack<GravshipCanStartScopeFrame> GetScopeStack()
        {
            return scopeStack ??= new Stack<GravshipCanStartScopeFrame>();
        }
    }

    /// <summary>
    /// 在原版候选列表 AddRange(动物) 之后追加机械驾驶员，不跳过/复制 CanStartRitualNow。
    /// </summary>
    [HarmonyPatch(typeof(RitualBehaviorWorker), nameof(RitualBehaviorWorker.CanStartRitualNow))]
    public static class GravshipRitualStart_CanStartRitualNow_CandidateList_Patch
    {
        public static void AddCurrentGravshipPilotCandidates(List<Pawn>? candidates)
        {
            if (candidates == null)
            {
                return;
            }

            if (!GravshipRitualStart_CanStartRitualNow_Scope_Patch.TryGetActiveGravshipTarget(
                    out TargetInfo target))
            {
                return;
            }

            Map? map = target.Map;
            if (map?.mapPawns == null)
            {
                return;
            }

            IReadOnlyList<Pawn> spawned = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < spawned.Count; i++)
            {
                Pawn pawn = spawned[i];
                if (!GravshipRitualPilotCandidateUtility.IsEligiblePilotCandidate(pawn))
                {
                    continue;
                }

                candidates.AddUnique(pawn);
            }
        }

        [HarmonyInfix(typeof(List<Pawn>), nameof(List<Pawn>.AddRange), typeof(IEnumerable<Pawn>))]
        [HarmonyPostfix]
        public static void Postfix(
            List<Pawn>? __instance,
            [HarmonyArgument(0)] IEnumerable<Pawn>? collection)
        {
            if (__instance == null || collection == null)
            {
                return;
            }

            if (GravshipRitualStart_CanStartRitualNow_Scope_Patch.TryGetActiveGravshipTarget(
                    out TargetInfo target)
                && ReferenceEquals(collection, target.Map?.mapPawns?.SpawnedColonyAnimals))
            {
                AddCurrentGravshipPilotCandidates(__instance);
            }
        }
    }
}
