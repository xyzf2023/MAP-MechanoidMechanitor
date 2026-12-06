using HarmonyLib;
using RimWorld;
using Verse;

namespace MAP_MechanoidMechanitor
{
    [HarmonyPatch(typeof(CompUsable), nameof(CompUsable.CanBeUsedBy))]
    public static class Patch_CompUsable_CanBeUsedBy_MechanoidMechanitorImplant
    {
        [HarmonyInfix(typeof(CompProperties_Usable), nameof(CompProperties_Usable.userMustHaveHediff),
            InnerTargetKind.FieldRead)]
        [HarmonyPostfix]
        public static void Postfix(
            [HarmonyOuter] CompUsable __instance,
            [HarmonyOuter, HarmonyArgument(0)] Pawn p,
            ref HediffDef? __result)
        {
            __result = MechanoidMechanitorImplantUtility.ResolveRequiredHediff(
                __result,
                __instance,
                p);
        }
    }

    [HarmonyPatch(typeof(CompUseEffect_InstallImplant), nameof(CompUseEffect_InstallImplant.CanBeUsedBy))]
    public static class Patch_CompUseEffect_InstallImplant_CanBeUsedBy_MechanoidMechanitorImplant
    {
        [HarmonyInfix(typeof(CompProperties_UseEffectInstallImplant),
            nameof(CompProperties_UseEffectInstallImplant.allowNonColonists),
            InnerTargetKind.FieldRead)]
        [HarmonyPostfix]
        public static void PostfixAllowNonColonists(
            [HarmonyOuter] CompUseEffect_InstallImplant __instance,
            [HarmonyOuter, HarmonyArgument(0)] Pawn p,
            ref bool __result)
        {
            __result = MechanoidMechanitorImplantUtility.ResolveAllowNonColonists(
                __result,
                __instance,
                p);
        }

        [HarmonyInfix(typeof(CompProperties_UseEffectInstallImplant),
            nameof(CompProperties_UseEffectInstallImplant.bodyPart),
            InnerTargetKind.FieldRead)]
        [HarmonyPostfix]
        public static void PostfixBodyPart(
            [HarmonyOuter] CompUseEffect_InstallImplant __instance,
            [HarmonyOuter, HarmonyArgument(0)] Pawn p,
            ref BodyPartDef? __result)
        {
            __result = MechanoidMechanitorImplantUtility.ResolveImplantBodyPart(
                __result,
                __instance,
                p);
        }
    }

    [HarmonyPatch(typeof(CompUseEffect_InstallImplant), nameof(CompUseEffect_InstallImplant.DoEffect))]
    public static class Patch_CompUseEffect_InstallImplant_DoEffect_MechanoidMechanitorImplant
    {
        [HarmonyInfix(typeof(CompProperties_UseEffectInstallImplant),
            nameof(CompProperties_UseEffectInstallImplant.bodyPart),
            InnerTargetKind.FieldRead)]
        [HarmonyPostfix]
        public static void Postfix(
            [HarmonyOuter] CompUseEffect_InstallImplant __instance,
            [HarmonyOuter, HarmonyArgument(0)] Pawn user,
            ref BodyPartDef? __result)
        {
            __result = MechanoidMechanitorImplantUtility.ResolveImplantBodyPart(
                __result,
                __instance,
                user);
        }
    }

    [HarmonyPatch(typeof(CompUseEffect_InstallImplant), nameof(CompUseEffect_InstallImplant.GetExistingImplant))]
    public static class Patch_CompUseEffect_InstallImplant_GetExistingImplant_MechanoidMechanitorImplant
    {
        [HarmonyInfix(typeof(CompProperties_UseEffectInstallImplant),
            nameof(CompProperties_UseEffectInstallImplant.bodyPart),
            InnerTargetKind.FieldRead)]
        [HarmonyPostfix]
        public static void Postfix(
            [HarmonyOuter] CompUseEffect_InstallImplant __instance,
            [HarmonyOuter, HarmonyArgument(0)] Pawn p,
            ref BodyPartDef? __result)
        {
            __result = MechanoidMechanitorImplantUtility.ResolveImplantBodyPart(
                __result,
                __instance,
                p);
        }
    }
}
