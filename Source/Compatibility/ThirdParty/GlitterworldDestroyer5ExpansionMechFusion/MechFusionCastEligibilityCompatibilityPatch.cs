using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace MAP_MechanoidMechanitor.Compatibility.ThirdParty.GlitterworldDestroyer5ExpansionMechFusion
{
    /// <summary>
    /// 仅拦截 MechFusion / SuperMechFusion 的 Apply() 中机师链接门槛：
    /// 原版有 Mechlink 继续通过；没有 Mechlink 但属于机械族机械师时也通过。
    /// 不改融合配方、阵营、生成、监管关系或其他执行逻辑。
    /// </summary>
    internal static class MechFusionCastEligibilityCompatibilityPatch
    {
        private const string MechlinkDefName = "MechlinkImplant";

        internal static bool HasUniqueMechlinkGate(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> codes = new List<CodeInstruction>(instructions);
            MethodInfo? hasHediff = AccessTools.Method(
                typeof(HediffSet),
                nameof(HediffSet.HasHediff),
                new[] { typeof(HediffDef), typeof(bool) });
            if (hasHediff == null)
            {
                return false;
            }

            int matches = 0;
            for (int i = 0; i < codes.Count; i++)
            {
                if (codes[i].Calls(hasHediff) && HasNearbyMechlinkLiteral(codes, i))
                {
                    matches++;
                }
            }

            return matches == 1;
        }

        internal static void Postfix_HasHediff(
            HediffSet? __instance,
            [HarmonyArgument(0)] HediffDef? hediffDef,
            ref bool __result)
        {
            if (__result || __instance == null || hediffDef != HediffDefOf.MechlinkImplant)
            {
                return;
            }

            __result = MechFusionCompatibleMechanitorUtility.IsEligibleMechanitor(
                __instance.pawn);
        }

        private static bool HasNearbyMechlinkLiteral(
            List<CodeInstruction> codes,
            int callIndex)
        {
            int searchStart = Math.Max(0, callIndex - 8);
            for (int i = callIndex - 1; i >= searchStart; i--)
            {
                CodeInstruction instruction = codes[i];
                if (instruction.opcode == OpCodes.Ldstr
                    && instruction.operand is string value
                    && string.Equals(
                        value,
                        MechlinkDefName,
                        StringComparison.Ordinal))
                {
                    return true;
                }

                if (IsConditionalOrUnconditionalBranch(instruction))
                {
                    break;
                }
            }

            return false;
        }

        private static bool IsConditionalOrUnconditionalBranch(
            CodeInstruction instruction)
        {
            FlowControl flowControl = instruction.opcode.FlowControl;
            return flowControl == FlowControl.Branch
                || flowControl == FlowControl.Cond_Branch;
        }
    }
}
