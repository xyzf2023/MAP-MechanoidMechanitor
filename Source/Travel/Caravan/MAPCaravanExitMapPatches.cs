using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Verse.AI;

namespace MAP_MechanoidMechanitor
{
    /// <summary>
    /// 让已注册且符合资格的机械族机械师，在非殖民地地图的绿色边缘撤离区
    /// 像普通殖民者一样离开地图并创建或加入远行队。
    /// </summary>
    [HarmonyPatch(
        typeof(FloatMenuOptionProvider_DraftedMove),
        nameof(FloatMenuOptionProvider_DraftedMove.PawnGotoAction))]
    public static class MAPCaravanExitMap_PawnGotoAction_Patch
    {
        [HarmonyPostfix]
        public static void Postfix(IntVec3 clickCell, Pawn pawn, IntVec3 gotoLoc)
        {
            if (pawn?.Map == null || pawn.jobs == null)
            {
                return;
            }

            if (!MAPTravelUtility.IsEligibleRegisteredMechanoidMechanitor(pawn))
            {
                return;
            }

            if (!pawn.Map.exitMapGrid.IsExitCell(clickCell))
            {
                return;
            }

            Job? curJob = pawn.CurJob;
            if (curJob == null
                || curJob.def != JobDefOf.Goto
                || curJob.targetA.Cell != gotoLoc)
            {
                return;
            }

            curJob.exitMapOnArrival = true;
            MechanicalFlightMapExitUtility.NotifyJobStarted(pawn, curJob);
        }
    }

    [HarmonyPatch(
        typeof(CaravanExitMapUtility),
        nameof(CaravanExitMapUtility.CanExitMapAndJoinOrCreateCaravanNow))]
    public static class MAPCaravanExitMap_CanExitMapAndJoinOrCreateCaravanNow_Patch
    {
        [HarmonyInfix(typeof(Pawn), nameof(Pawn.IsColonist), InnerTargetKind.Getter)]
        [HarmonyPostfix]
        public static void Postfix(Pawn? __instance, ref bool __result)
        {
            if (__result || __instance == null)
            {
                return;
            }

            __result = MAPTravelUtility.IsColonistOrEligibleMechanoidMechanitor(__instance);
        }
    }

    [HarmonyPatch(
        typeof(CaravanExitMapUtility),
        nameof(CaravanExitMapUtility.ExitMapAndJoinOrCreateCaravan))]
    public static class MAPCaravanExitMap_ExitMapAndJoinOrCreateCaravan_Patch
    {
        [HarmonyInfix(typeof(Pawn), nameof(Pawn.IsColonist), InnerTargetKind.Getter)]
        [HarmonyPostfix]
        public static void Postfix(Pawn? __instance, ref bool __result)
        {
            if (__result || __instance == null)
            {
                return;
            }

            __result = MAPTravelUtility.IsColonistOrEligibleMechanoidMechanitor(__instance);
        }
    }
}
