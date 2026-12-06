using HarmonyLib;
using RimWorld;
using Verse;

namespace MAP_MechanoidMechanitor
{
    [HarmonyPatch(typeof(Bill_ResurrectMech), nameof(Bill_ResurrectMech.CreateProducts))]
    internal static class MechResurrectionHealthPatches
    {
        [HarmonyInfix(typeof(Pawn_HealthTracker), nameof(Pawn_HealthTracker.RemoveAllHediffs))]
        [HarmonyPrefix]
        private static bool Prefix(Pawn_HealthTracker __instance)
        {
            MechResurrectionHealthUtility.RemoveUnprotectedOrAllHediffs(__instance);
            return false;
        }

        [HarmonyPostfix]
        private static void Postfix(Thing __result)
        {
            if (__result is Pawn pawn)
                MechResurrectionHealthUtility.SynchronizeAfterResurrection(pawn);
        }
    }
}
