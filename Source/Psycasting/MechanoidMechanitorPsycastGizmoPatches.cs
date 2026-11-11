using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace MAP_MechanoidMechanitor
{
    /// <summary>
    /// 为玩家控制的机械族机械师开放原版精神力阈值和心灵熵上限控件。
    /// </summary>
    [HarmonyPatch(typeof(PsychicEntropyGizmo), nameof(PsychicEntropyGizmo.GizmoOnGUI))]
    internal static class MechanoidMechanitorPsycastGizmoPatches
    {
        private const string LogPrefix = "[MAP-机械族机械师] 原版灵能面板：";
        private const int ErrorKeyResolveMembers = 879349400;
        private const int ErrorKeyMatchCount = 879349401;

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(
            IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> codes = new List<CodeInstruction>(instructions);
            MethodInfo? colonistGetter = AccessTools.PropertyGetter(
                typeof(Pawn), nameof(Pawn.IsColonistPlayerControlled));
            MethodInfo? replacement = AccessTools.Method(
                typeof(MechanoidMechanitorPsycastGizmoPatches),
                nameof(IsPlayerControlledPsycaster));
            if (colonistGetter == null || replacement == null)
            {
                Log.ErrorOnce(
                    $"{LogPrefix}无法解析灵能控件的控制权限方法，补丁未应用。",
                    ErrorKeyResolveMembers);
                return codes;
            }

            int matchCount = 0;
            foreach (CodeInstruction code in codes)
            {
                if (code.Calls(colonistGetter))
                {
                    matchCount++;
                }
            }

            // 原版分别在精神力拖动条和心灵熵上限按钮处检查控制权限。
            // 先验证两处调用，再统一替换，避免只开放一半控件。
            if (matchCount != 2)
            {
                Log.ErrorOnce(
                    $"{LogPrefix}GizmoOnGUI 中殖民者控制权限调用预期 2 处，实际找到 {matchCount} 处，补丁未应用。",
                    ErrorKeyMatchCount);
                return codes;
            }

            foreach (CodeInstruction code in codes)
            {
                if (!code.Calls(colonistGetter))
                {
                    continue;
                }

                // 参数及返回值保持一致，原位保留分支标签和异常块。
                code.opcode = OpCodes.Call;
                code.operand = replacement;
            }

            return codes;
        }

        private static bool IsPlayerControlledPsycaster(Pawn? pawn)
        {
            return pawn != null
                && (pawn.IsColonistPlayerControlled
                    // 复用原版机械体控制权限及公共灵能能力，兼容无需外部监管的机械师。
                    || (pawn.IsColonyMechPlayerControlled
                        && MechanoidMechanitorPsycastUtility.HasPsycastingCapability(pawn)));
        }
    }
}
