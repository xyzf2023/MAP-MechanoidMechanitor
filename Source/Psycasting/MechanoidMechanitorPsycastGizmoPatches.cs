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
        // 原版分别在精神力拖动条和心灵熵上限按钮处检查控制权限。
        [HarmonyInfix(typeof(Pawn), nameof(Pawn.IsColonistPlayerControlled), InnerTargetKind.Getter)]
        [HarmonyPostfix]
        private static void Postfix(Pawn? __instance, ref bool __result)
        {
            if (__result || __instance == null)
            {
                return;
            }

            // 复用原版机械体控制权限及公共灵能能力，兼容无需外部监管的机械师。
            __result = __instance.IsColonyMechPlayerControlled
                && MechanoidMechanitorPsycastUtility.HasPsycastingCapability(__instance);
        }
    }
}
