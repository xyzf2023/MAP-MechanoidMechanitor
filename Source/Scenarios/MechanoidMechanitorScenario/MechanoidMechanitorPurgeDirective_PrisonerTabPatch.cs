using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace MAP_MechanoidMechanitor.Scenarios
{
    [HarmonyPatch(typeof(ITab_Pawn_Visitor), "DoPrisonerTab")]
    public static class MechanoidMechanitorPurgeDirective_PrisonerTabPatch
    {
        private static readonly FieldInfo? TmpPrisonerInteractionModesField =
            AccessTools.Field(
                typeof(ITab_Pawn_Visitor),
                "tmpPrisonerInteractionModes");

        [HarmonyPrefix]
        public static void Prefix()
        {
            if (!MechanoidMechanitorPurgeDirectivePopulationPolicy
                    .RestrictionActive)
            {
                return;
            }

            SanitizeHiddenPrisonerInteractionMode(Find.Selector.SingleSelectedThing as Pawn);
        }

        [HarmonyInfix(typeof(List<PrisonerInteractionModeDef>),
            nameof(List<PrisonerInteractionModeDef>.AddRange),
            typeof(IEnumerable<PrisonerInteractionModeDef>))]
        [HarmonyPostfix]
        public static void FilterAfterAddRange(List<PrisonerInteractionModeDef>? __instance)
        {
            if (__instance == null
                || !ReferenceEquals(__instance, TmpPrisonerInteractionModesField?.GetValue(null)))
            {
                return;
            }

            FilterPrisonerInteractionModes(__instance);
        }

        public static void FilterPrisonerInteractionModes(
            List<PrisonerInteractionModeDef> modes)
        {
            if (modes == null
                || !MechanoidMechanitorPurgeDirectivePopulationPolicy
                    .RestrictionActive)
            {
                return;
            }

            for (int i = modes.Count - 1; i >= 0; i--)
            {
                PrisonerInteractionModeDef mode = modes[i];
                if (mode == PrisonerInteractionModeDefOf.AttemptRecruit)
                {
                    modes.RemoveAt(i);
                    continue;
                }

                if (ModsConfig.IdeologyActive
                    && mode == PrisonerInteractionModeDefOf.Enslave)
                {
                    modes.RemoveAt(i);
                }
            }
        }

        private static void SanitizeHiddenPrisonerInteractionMode(Pawn? pawn)
        {
            if (pawn?.guest == null)
            {
                return;
            }

            PrisonerInteractionModeDef mode = pawn.guest.ExclusiveInteractionMode;
            if (mode == PrisonerInteractionModeDefOf.AttemptRecruit)
            {
                pawn.guest.SetExclusiveInteraction(PrisonerInteractionModeDefOf.MaintainOnly);
                return;
            }

            if (ModsConfig.IdeologyActive
                && mode == PrisonerInteractionModeDefOf.Enslave)
            {
                pawn.guest.SetExclusiveInteraction(PrisonerInteractionModeDefOf.MaintainOnly);
            }
        }
    }
}
