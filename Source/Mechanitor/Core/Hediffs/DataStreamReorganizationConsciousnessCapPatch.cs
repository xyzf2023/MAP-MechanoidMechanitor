using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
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
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo original = AccessTools.Method(typeof(PawnCapacityModifier), nameof(PawnCapacityModifier.EvaluateSetMax));
            MethodInfo replacement = AccessTools.Method(typeof(DataStreamReorganizationConsciousnessCapPatch), nameof(EvaluateSetMax));
            int matches = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.Calls(original))
                {
                    // 健康状态和基因都从这里提交各自的上限，原版仍负责合并上限及计算偏移和倍率。
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = replacement;
                    matches++;
                }
                yield return instruction;
            }
            if (matches < 2)
                Log.Warning($"[MAP-机械族机械师] 数据流重整意识上限补丁匹配到 {matches} 处调用，原版健康状态和基因应各有一处。");
        }

        private static float EvaluateSetMax(PawnCapacityModifier modifier, Pawn pawn)
        {
            if (modifier.capacity == PawnCapacityDefOf.Consciousness
                && modifier.SetMaxDefined
                && !(modifier is PawnCapacityModifier_WhitelistedConsciousnessCap)
                && Current.Game?.researchManager != null
                && ResearchFeatureUnlockUtility.IsDataStreamReorganizationUnlocked()
                && GameComponent_MechanoidMechanitorRegistry.HasMechanitorIdentityHediff(pawn.health.hediffSet))
            {
                return float.PositiveInfinity;
            }
            return modifier.EvaluateSetMax(pawn);
        }
    }
}
