using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace MAP_MechanoidMechanitor
{
    [HarmonyPatch(
        typeof(Pawn_RoyaltyTracker),
        nameof(Pawn_RoyaltyTracker.ApplyRewardsForTitle))]
    public static class Patch_PawnRoyaltyTracker_ApplyRewardsForTitle_Mechanitor
    {
        [HarmonyInfix(typeof(Pawn), nameof(Pawn.IsColonist), InnerTargetKind.Getter)]
        [HarmonyPostfix]
        public static void Postfix(Pawn? __instance, ref bool __result)
        {
            if (__result || __instance == null)
            {
                return;
            }

            __result = MechanoidMechanitorRoyaltyUtility.IsColonistOrSupportedMechanicalRoyal(__instance);
        }
    }

    [HarmonyPatch]
    public static class Patch_PawnRoyaltyTracker_OnPreTitleChanged_Mechanitor
    {
        private static MethodBase? TargetMethod()
        {
            return AccessTools.Method(
                typeof(Pawn_RoyaltyTracker),
                "OnPreTitleChanged");
        }

        [HarmonyInfix(typeof(Pawn), nameof(Pawn.IsColonist), InnerTargetKind.Getter)]
        [HarmonyPostfix]
        public static void Postfix(Pawn? __instance, ref bool __result)
        {
            if (__result || __instance == null)
            {
                return;
            }

            __result = MechanoidMechanitorRoyaltyUtility.IsColonistOrSupportedMechanicalRoyal(__instance);
        }
    }
}
