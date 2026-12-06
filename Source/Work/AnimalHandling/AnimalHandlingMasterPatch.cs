using HarmonyLib;
using RimWorld;
using Verse;

namespace MAP_MechanoidMechanitor
{
    [HarmonyPatch(typeof(PawnUtility), nameof(PawnUtility.SpawnedMasteredPawns))]
    internal static class AnimalHandlingMasterPatch
    {
        // 出击按钮和征召状态变化共用此枚举，只放宽主人资格。
        [HarmonyInfix(typeof(RaceProperties), nameof(RaceProperties.Humanlike),
            InnerTargetKind.Getter, OuterBody = InfixOuterBody.Auto)]
        [HarmonyPostfix]
        private static void Postfix([HarmonyOuter] Pawn? ___master, ref bool __result)
        {
            if (!__result
                && ___master != null
                && ___master.RaceProps.IsMechanoid
                && AnimalHandlingWorkUtility.IsAuthorized(___master))
            {
                __result = true;
            }
        }
    }
}
