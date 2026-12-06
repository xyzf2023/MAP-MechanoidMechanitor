using HarmonyLib;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace MAP_MechanoidMechanitor
{
    /// <summary>
    /// 仅拦截 Lord.Notify_FactionRelationsChanged 末尾对 Pawn_JobTracker.EndCurrentJob 的调用，
    /// 将其重定向到 CerebrexRelationJobRefreshBatch.EndCurrentJobOrQueue，便于在接管关系同步批次内
    /// 收集并去重工作刷新请求。保留 CheckTransitionOnSignal 与原有遍历结构。
    /// </summary>
    [HarmonyPatch(typeof(Lord), nameof(Lord.Notify_FactionRelationsChanged))]
    public static class Lord_NotifyFactionRelationsChanged_JobRefreshPatch
    {
        public static bool Prepare() => ModsConfig.OdysseyActive;

        [HarmonyInfix(typeof(Pawn_JobTracker), nameof(Pawn_JobTracker.EndCurrentJob),
            typeof(JobCondition), typeof(bool), typeof(bool))]
        [HarmonyPrefix]
        public static bool Prefix(
            Pawn_JobTracker __instance,
            [HarmonyArgument(0)] JobCondition condition,
            [HarmonyArgument(1)] bool startNewJob,
            [HarmonyArgument(2)] bool canReturnToPool)
        {
            CerebrexRelationJobRefreshBatch.EndCurrentJobOrQueue(
                __instance,
                condition,
                startNewJob,
                canReturnToPool);
            return false;
        }
    }
}
