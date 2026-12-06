using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace MAP_MechanoidMechanitor
{
    /// <summary>
    /// 让拥有远行队物资收集能力的机械族，
    /// 像普通殖民者一样获得 PrepareCaravan_GatherItems Duty。
    /// </summary>
    [HarmonyPatch(
        typeof(LordToil_PrepareCaravan_GatherItems),
        nameof(LordToil_PrepareCaravan_GatherItems.UpdateAllDuties))]
    public static class MAPLordToilPrepareCaravanGatherItemsPatch
    {
        [HarmonyInfix(typeof(Pawn), nameof(Pawn.IsColonist), InnerTargetKind.Getter)]
        [HarmonyPostfix]
        public static void Postfix(Pawn? __instance, ref bool __result)
        {
            if (__result || __instance == null)
            {
                return;
            }

            __result = MAPTravelUtility.CanActAsCaravanCollector(__instance);
        }
    }

    /// <summary>
    /// 让远行队物资完成判定等待所有机械搬运者完成收集，
    /// 避免机械族尚未完成搬运时过早进入下一阶段。
    /// </summary>
    [HarmonyPatch(
        typeof(CaravanFormingUtility),
        nameof(CaravanFormingUtility.AllItemsLoadedOntoCaravan))]
    public static class MAPCaravanAllItemsLoadedPatch
    {
        [HarmonyInfix(typeof(Pawn), nameof(Pawn.IsColonist), InnerTargetKind.Getter)]
        [HarmonyPostfix]
        public static void Postfix(Pawn? __instance, ref bool __result)
        {
            if (__result || __instance == null)
            {
                return;
            }

            __result = MAPTravelUtility.CanActAsCaravanCollector(__instance);
        }
    }
}
