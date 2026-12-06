using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;

namespace MAP_MechanoidMechanitor
{
    /// <summary>仅标记本主题正在执行的袭击参数，在原版完整点数修正之后乘最终系数。</summary>
    [HarmonyPatch(typeof(IncidentWorker_Raid), nameof(IncidentWorker_Raid.TryGenerateRaidInfo))]
    internal static class WheelOfFateRaidPoints
    {
        private const float FinalPointsFactor = 0.5f;
        private static readonly HashSet<IncidentParms> scaledRaids = new HashSet<IncidentParms>();
        private static bool installed;

        internal static bool TryFire(FiringIncident incident)
        {
            // 补丁结构不符时已在加载期报告；不得退化成原强度的四波袭击。
            if (!installed) return false;
            scaledRaids.Add(incident.parms);
            try
            {
                return Find.Storyteller.TryFire(incident);
            }
            finally
            {
                scaledRaids.Remove(incident.parms);
            }
        }

        private static bool Prepare()
        {
            installed = false;
            var target = AccessTools.Method(typeof(IncidentWorker_Raid), nameof(IncidentWorker_Raid.TryGenerateRaidInfo));
            var adjusted = AccessTools.Method(typeof(IncidentWorker_Raid), nameof(IncidentWorker_Raid.AdjustedRaidPoints));
            var generate = AccessTools.Method(typeof(RaidStrategyWorker), nameof(RaidStrategyWorker.TryGenerateThreats));
            if (target == null || adjusted == null || generate == null)
            {
                Log.Error("[MAP-机械族机械师] 四面楚歌：袭击点数生成结构不符，已停用主题连波以避免生成错误强度的袭击。");
                return false;
            }

            List<CodeInstruction> codes = PatchProcessor.GetOriginalInstructions(target);
            if (codes.Count(code => code.Calls(adjusted)) != 1
                || codes.Count(code => code.Calls(generate)) != 1)
            {
                Log.Error("[MAP-机械族机械师] 四面楚歌：袭击点数生成结构不符，已停用主题连波以避免生成错误强度的袭击。");
                return false;
            }

            installed = true;
            return true;
        }

        // 保留 AdjustedRaidPoints 及其补丁的返回值，随后乘系数，再写入 parms.points。
        [HarmonyInfix(typeof(IncidentWorker_Raid), nameof(IncidentWorker_Raid.AdjustedRaidPoints))]
        [HarmonyPostfix]
        private static void PostfixAdjustedPoints(
            [HarmonyOuter, HarmonyArgument(0)] IncidentParms parms,
            ref float __result)
        {
            if (scaledRaids.Contains(parms))
                __result *= FinalPointsFactor;
        }

        [HarmonyInfix(typeof(RaidStrategyWorker), nameof(RaidStrategyWorker.TryGenerateThreats))]
        [HarmonyPrefix]
        private static bool PrefixGenerateThreats(
            RaidStrategyWorker __instance,
            [HarmonyArgument(0)] IncidentParms parms)
        {
            if (!scaledRaids.Contains(parms))
                return true;

            // 机械族围攻在正式点数赋值之前生成集群草图，必须也使用完整修正后的半额点数。
            // 暂时改点数仅供预生成读取，随后恢复，避免后面的正常结算再次缩放。
            float originalPoints = parms.points;
            try
            {
                parms.points = IncidentWorker_Raid.AdjustedRaidPoints(originalPoints, parms.raidArrivalMode,
                    parms.raidStrategy, parms.faction, parms.pawnGroupKind ?? PawnGroupKindDefOf.Combat,
                    parms.target, parms.raidAgeRestriction) * FinalPointsFactor;
                __instance.TryGenerateThreats(parms);
            }
            finally
            {
                parms.points = originalPoints;
            }
            return false;
        }
    }
}
