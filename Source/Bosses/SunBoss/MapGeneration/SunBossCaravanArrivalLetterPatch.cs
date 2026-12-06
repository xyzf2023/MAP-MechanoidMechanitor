using HarmonyLib;
using RimWorld.Planet;
using Verse;

namespace MAP_MechanoidMechanitor
{
    // 仅拦截远行队新生成地点地图后的标准抵达信；入场与已有地图通知仍走原版流程。
    [HarmonyPatch(typeof(CaravanArrivalAction_VisitSite), "DoEnter",
        new[] { typeof(Caravan), typeof(Site) })]
    internal static class SunBossCaravanArrivalLetterPatch
    {
        // 新地图分支传入已构造的 Letter；已有地图分支使用 TaggedString 重载，不匹配此处。
        [HarmonyInfix(typeof(LetterStack), nameof(LetterStack.ReceiveLetter),
            typeof(Letter), typeof(string), typeof(int), typeof(bool))]
        [HarmonyPrefix]
        private static bool Prefix([HarmonyOuter, HarmonyArgument(1)] Site? site)
        {
            // 自定义信件由 Site.PostMapGenerate 的生成完成回调发送，此处不重复发送。
            return site?.def?.defName != "MAP_SunBossFacility";
        }
    }
}
