using HarmonyLib;
using MAP_MechanoidMechanitor;
using RimWorld;
using Verse;

namespace MAP_MechanoidMechanitor.Compatibility.ThirdParty.SRTSExpanded
{
    /// <summary>
    /// SRTS Expanded 驾驶员资格兼容补丁。
    /// 只拦截 CompLaunchableSRTS.IsPilot(Pawn) 中 Pawn.IsFreeColonist 调用；
    /// 原版自由殖民者完全保持原行为，额外放行拥有 MAP ShuttlePilot 能力的合法玩家机械体。
    /// SRTS 后续的 PilotingAbility、最低驾驶值、驾驶员人数及其他起飞规则全部保留。
    /// </summary>
    internal static class SRTSExpandedPilotPatch
    {
        internal static void PostfixIsPilot(Pawn? __instance, ref bool __result)
        {
            if (__result || __instance == null)
            {
                return;
            }

            __result = IsFreeColonistOrAuthorizedMAPShuttlePilot(__instance);
        }

        internal static bool IsFreeColonistOrAuthorizedMAPShuttlePilot(Pawn? pawn)
        {
            if (pawn == null)
            {
                return false;
            }

            // 完整保留 SRTS 对普通自由殖民者的既有行为。
            if (pawn.IsFreeColonist)
            {
                return true;
            }

            // 额外资格只授予合法、可操作的玩家机械体；不把普通玩家机械体宽泛视为驾驶员。
            if (pawn.RaceProps?.IsMechanoid != true
                || pawn.Faction == null
                || !pawn.Faction.IsPlayerSafe()
                || pawn.Dead
                || pawn.Destroyed
                || pawn.Downed)
            {
                return false;
            }

            // 资格来源统一走本 MOD 能力层：正式机械族机械师与其他被明确授予
            // ShuttlePilot 能力的机械体均可通过；兼容层不自行识别具体 PawnDef 或身份来源。
            return MechanoidMechanitorRoleUtility.AllowsShuttlePilot(pawn);
        }
    }
}
