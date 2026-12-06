using HarmonyLib;
using RimWorld;
using Verse;

namespace MAP_MechanoidMechanitor
{
    // XML 白名单标记：只保留使用此类型的那一条容量修正的意识上限。
    public sealed class PawnCapacityModifier_WhitelistedConsciousnessCap : PawnCapacityModifier
    {
    }

    [HarmonyPatch(typeof(PawnCapacityUtility), nameof(PawnCapacityUtility.CalculateCapacityLevel))]
    internal static class DataStreamReorganizationConsciousnessCapPatch
    {
        // 健康状态和基因都从这里提交各自的上限，原版仍负责合并上限及计算偏移和倍率。
        [HarmonyInfix(typeof(PawnCapacityModifier), nameof(PawnCapacityModifier.EvaluateSetMax), typeof(Pawn))]
        [HarmonyPostfix]
        private static void Postfix(
            PawnCapacityModifier __instance,
            [HarmonyArgument(0)] Pawn pawn,
            ref float __result)
        {
            if (__instance.capacity == PawnCapacityDefOf.Consciousness
                && __instance.SetMaxDefined
                && !(__instance is PawnCapacityModifier_WhitelistedConsciousnessCap)
                && Current.Game?.researchManager != null
                && ResearchFeatureUnlockUtility.IsDataStreamReorganizationUnlocked()
                && GameComponent_MechanoidMechanitorRegistry.HasMechanitorIdentityHediff(pawn.health.hediffSet))
            {
                __result = float.PositiveInfinity;
            }
        }
    }
}
