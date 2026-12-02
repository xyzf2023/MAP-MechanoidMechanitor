using HarmonyLib;
using RimWorld;
using Verse;

namespace MAP_MechanoidMechanitor
{
    [HarmonyPatch(typeof(Pawn), nameof(Pawn.SpawnSetup))]
    internal static class AutonomousMechSpawnPatch
    {
        // 生成流程可能先查询受控状态，必须先恢复纯授权数据。
        [HarmonyPrefix]
        private static void Prefix(Pawn __instance) =>
            GameComponent_AutonomousMechRegistry.SynchronizeAutomaticSources(__instance);

        [HarmonyPostfix]
        private static void Postfix(Pawn __instance) =>
            GameComponent_AutonomousMechRegistry.NotifyPawnLifecycle(__instance);
    }

    [HarmonyPatch(typeof(Pawn), nameof(Pawn.SetFaction))]
    internal static class AutonomousMechFactionPatch
    {
        [HarmonyPostfix]
        private static void Postfix(Pawn __instance) =>
            GameComponent_AutonomousMechRegistry.NotifyPawnLifecycle(__instance);
    }

    // 除了常规击杀，原版生成尸体时也会直接设置死亡状态。
    [HarmonyPatch(typeof(Pawn_HealthTracker), nameof(Pawn_HealthTracker.SetDead))]
    internal static class AutonomousMechDeathPatch
    {
        private static void Postfix(Pawn ___pawn)
        {
            if (___pawn.health?.Dead == true) GameComponent_AutonomousMechRegistry.WakePendingRefresh(___pawn);
        }
    }

    [HarmonyPatch(typeof(Pawn), nameof(Pawn.Destroy))]
    internal static class AutonomousMechDestroyPatch
    {
        private static void Postfix(Pawn __instance)
        {
            if (__instance.Destroyed) GameComponent_AutonomousMechRegistry.WakePendingRefresh(__instance);
        }
    }

    [HarmonyPatch(typeof(Pawn), nameof(Pawn.Discard))]
    internal static class AutonomousMechDiscardPatch
    {
        private static void Postfix(Pawn __instance)
        {
            if (__instance.Discarded) GameComponent_AutonomousMechRegistry.WakePendingRefresh(__instance);
        }
    }

    [HarmonyPatch(typeof(ResurrectionUtility), nameof(ResurrectionUtility.TryResurrect))]
    internal static class AutonomousMechResurrectionPatch
    {
        private static void Postfix(Pawn pawn, bool __result)
        {
            // 离图复活可能没有 SpawnSetup，仍可立即处理该机体已排队的事件。
            if (__result) GameComponent_AutonomousMechRegistry.WakePendingRefresh(pawn);
        }
    }

    // 直接控制组分配也须拦截，不能仅依赖 UI 和双向关系的写入门控。
    [HarmonyPatch(typeof(MechanitorControlGroup), nameof(MechanitorControlGroup.Assign))]
    internal static class AutonomousMechControlGroupAssignmentPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(Pawn pawn) => !AutonomousMechUtility.IsAutonomousMech(pawn);
    }

    [HarmonyPatch(typeof(Pawn_MechanitorTracker), nameof(Pawn_MechanitorTracker.AssignPawnControlGroup))]
    internal static class AutonomousMechTrackerAssignmentPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(Pawn pawn) => !AutonomousMechUtility.IsAutonomousMech(pawn);
    }
}
