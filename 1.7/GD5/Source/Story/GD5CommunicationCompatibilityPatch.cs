using Verse;

namespace MAP_MechanoidMechanitor.GD5
{
    internal static class GD5CommunicationCompatibilityPatch
    {
        private static bool IsHiveAlly =>
            GD5StoryFlowService.GetHiveRelation() == GD5DialogueCondition.HiveAlly;

        // 只替换传入的已解锁交易说明，不覆盖尚未建立合作时的提示。
        internal static void TradeWindowPrefix(ref string description)
        {
            if (GD5StoryFlowService.IsEnabled
                && description == "GD.BlackMechTradeDescription".Translate().ToString())
                description = "MAP_GD5.Communication.TradeDescription".Translate();
        }

        internal static void ShouldPayTaxPostfix(ref bool __result)
        {
            if (IsHiveAlly) __result = false;
        }

        // 仅替换当前通讯窗口的税款文案键，不全局覆盖翻译或重写窗口布局。
        internal static void TaxTextPostfix(ref string __result)
        {
            if (IsHiveAlly) __result = "MAP_GD5.Communication.HiveAllyTaxExempt";
        }
    }
}
