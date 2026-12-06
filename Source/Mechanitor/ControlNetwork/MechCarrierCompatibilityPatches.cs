using HarmonyLib;
using RimWorld;
using Verse;

namespace MAP_MechanoidMechanitor
{
    // UI 修复：自律战争女皇等 CompMechCarrier 持有者在无外部监管者时仍应显示
    // 原版 Carrier 资源 Gizmo 与「释放战争死卫」按钮。
    //
    // 原版 CompMechCarrier.CompGetGizmosExtra 在 GetOverseer() == null 时提前 yield break。
    // 后天机械师节点按设计对外 GetOverseer() 为 null，但仍是合法玩家可控殖民地机械体。
    //
    // 本补丁仅在 Carrier Gizmo 门控的状态机 MoveNext 中拦截 GetOverseer；
    // 不修改全局 GetOverseer、监管者关系或 Gizmo 实现。
    [HarmonyPatch(typeof(CompMechCarrier), nameof(CompMechCarrier.CompGetGizmosExtra))]
    public static class Patch_CompMechCarrier_CompGetGizmosExtra_CarrierOverseerGate
    {
        [HarmonyInfix(typeof(MechanitorUtility), nameof(MechanitorUtility.GetOverseer),
            typeof(Pawn), OuterBody = InfixOuterBody.Auto)]
        [HarmonyPostfix]
        public static void Postfix([HarmonyArgument(0)] Pawn? pawn, ref Pawn? __result)
        {
            if (__result == null
                && pawn != null
                && AutonomousMechUtility.IsPlayerAutonomousMech(pawn))
            {
                __result = pawn;
            }
        }
    }
}
