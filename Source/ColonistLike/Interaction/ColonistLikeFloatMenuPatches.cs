using HarmonyLib;
using RimWorld;
using Verse;

namespace MAP_MechanoidMechanitor
{
    [HarmonyPatch(typeof(FloatMenuOptionProvider), nameof(FloatMenuOptionProvider.SelectedPawnValid))]
    public static class ColonistLikeFloatMenuPatches
    {
        [HarmonyInfix(typeof(RaceProperties), nameof(RaceProperties.IsMechanoid), InnerTargetKind.Getter)]
        [HarmonyPostfix]
        public static void Postfix([HarmonyOuter, HarmonyArgument(0)] Pawn? pawn, ref bool __result)
        {
            if (!__result || pawn == null)
            {
                return;
            }

            if (CompColonistLikeFloatMenuUser.PawnCanUseColonistLikeFloatMenu(pawn))
            {
                __result = false;
            }
        }
    }
}
