using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace MAP_MechanoidMechanitor
{
    [HarmonyPatch(typeof(PawnRenderUtility),
        nameof(PawnRenderUtility.DrawEquipmentAndApparelExtras))]
    internal static class MechanicalFlightEquipmentAimPatch
    {
        [HarmonyInfix(typeof(Thing), nameof(Thing.DrawPos), InnerTargetKind.Getter)]
        [HarmonyPostfix]
        public static void Postfix(
            Thing? __instance,
            [HarmonyOuter, HarmonyArgument(0)] Pawn? pawn,
            [HarmonyOuter, HarmonyArgument(1)] Vector3 drawPos,
            ref Vector3 __result)
        {
            // 仅在仍具有空中视觉偏移且读取射手自身 DrawPos 时，改用武器当前的实际绘制锚点。
            if (__instance == pawn
                && pawn != null
                && MechanicalFlightUtility.TryGetHoverVisualState(pawn, out _, out _))
            {
                __result = drawPos;
            }
        }
    }

    [HarmonyPatch(typeof(Verb), "TryCastNextBurstShot")]
    internal static class MechanicalFlightMuzzleFlashPatch
    {
        private const string LogPrefix =
            "[MAP-机械族机械师] MechanicalFlightMuzzleFlashPatch：";

        internal static Vector3 GetMuzzlePosition(Thing caster)
        {
            // 仅对仍具有飞行悬浮视觉的机械体，将枪口火光移到与武器/弹丸一致的视觉锚点。
            if (caster is Pawn pawn
                && MechanicalFlightUtility.TryGetHoverVisualState(pawn, out _, out _))
            {
                return pawn.DrawPos;
            }
            // 与原版 IntVec3 重载内部的 cell.ToVector3Shifted() 保持一致。
            return caster.Position.ToVector3Shifted();
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(
            IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> codes = new List<CodeInstruction>(instructions);
            // 原版调用的是 FleckMaker.Static(IntVec3, Map, FleckDef, float) 重载。
            MethodInfo? fleckStaticCell = AccessTools.Method(
                typeof(FleckMaker),
                nameof(FleckMaker.Static),
                new[] { typeof(IntVec3), typeof(Map), typeof(FleckDef), typeof(float) });
            MethodInfo? fleckStaticVector = AccessTools.Method(
                typeof(FleckMaker),
                nameof(FleckMaker.Static),
                new[] { typeof(Vector3), typeof(Map), typeof(FleckDef), typeof(float) });
            MethodInfo? helperMethod = AccessTools.Method(
                typeof(MechanicalFlightMuzzleFlashPatch), nameof(GetMuzzlePosition));

            if (fleckStaticCell == null || fleckStaticVector == null
                || helperMethod == null)
            {
                Log.Error($"{LogPrefix}未找到 FleckMaker.Static 重载或辅助方法，补丁未应用。");
                return codes;
            }

            int fleckMatches = 0;
            int matchedPositionIndex = -1;
            int matchedFleckIndex = -1;
            for (int i = 0; i < codes.Count; i++)
            {
                CodeInstruction instruction = codes[i];
                if ((instruction.opcode != OpCodes.Call
                        && instruction.opcode != OpCodes.Callvirt)
                    || !(instruction.operand is MethodInfo method)
                    || !method.Equals(fleckStaticCell))
                {
                    continue;
                }

                fleckMatches++;
                int lowerBound = i - 12;
                if (lowerBound < 1)
                {
                    lowerBound = 1;
                }

                for (int j = i - 1; j >= lowerBound; j--)
                {
                    CodeInstruction candidate = codes[j];
                    if ((candidate.opcode != OpCodes.Call
                            && candidate.opcode != OpCodes.Callvirt)
                        || !(candidate.operand is MethodInfo positionGetter)
                        || positionGetter.Name != "get_Position")
                    {
                        continue;
                    }

                    CodeInstruction previous = codes[j - 1];
                    bool casterLoad =
                        (previous.opcode == OpCodes.Ldfld
                            && previous.operand is FieldInfo field
                            && field.Name == "caster")
                        || ((previous.opcode == OpCodes.Call
                                || previous.opcode == OpCodes.Callvirt)
                            && previous.operand is MethodInfo casterGetter
                            && casterGetter.Name == "get_Caster");
                    if (casterLoad)
                    {
                        if (matchedPositionIndex != -1)
                        {
                            matchedPositionIndex = -2;
                        }
                        else
                        {
                            matchedPositionIndex = j;
                            matchedFleckIndex = i;
                        }
                    }
                    break;
                }
            }

            // 先完成全部定位和唯一性校验，再修改指令对象。这样失败回退时
            // 返回的 codes 仍是完全未改动的原始 IL。
            if (fleckMatches != 1 || matchedPositionIndex < 0
                || matchedFleckIndex < 0)
            {
                Log.Error($"{LogPrefix}Verb.TryCastNextBurstShot 中枪口 Fleck 预期匹配 1 处，"
                    + $"实际 Fleck {fleckMatches} 处、有效位置 "
                    + $"{(matchedPositionIndex >= 0 ? 1 : 0)} 处，补丁未应用。");
                return codes;
            }

            codes[matchedPositionIndex].opcode = OpCodes.Call;
            codes[matchedPositionIndex].operand = helperMethod;
            codes[matchedFleckIndex].opcode = OpCodes.Call;
            codes[matchedFleckIndex].operand = fleckStaticVector;
            return codes;
        }
    }
}
