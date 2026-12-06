using GD3;
using HarmonyLib;
using Verse;

namespace MAP_MechanoidMechanitor.GD5
{
    internal static class GD5CommunicationLayoutPatch
    {
        private static readonly AccessTools.FieldRef<CommunicationWindow_BlackMech, Pawn?> WindowPawn =
            AccessTools.FieldRefAccess<CommunicationWindow_BlackMech, Pawn?>("pawn");

        // 与原窗口绘制正文时的 Translate 参数保持一致，不提前修改正文或重复格式化姓名。
        internal static void CalcHeightPrefix(
            [HarmonyOuter] CommunicationWindow_BlackMech? __instance,
            [HarmonyArgument(0)] ref string text)
        {
            if (!GD5StoryFlowService.IsEnabled || __instance == null)
            {
                return;
            }

            Pawn? pawn = WindowPawn(__instance);
            if (pawn != null)
            {
                text = text.Translate(pawn.NameShortColored).ToString();
            }
        }
    }
}
