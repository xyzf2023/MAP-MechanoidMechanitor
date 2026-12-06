using HarmonyLib;
using RimWorld;
using Verse;

namespace MAP_MechanoidMechanitor
{
    /// <summary>
    /// 原版 <see cref="CompOverseerSubject.TryMakeFeral"/> 在机械族长时间缺乏机械师监管后脱离控制时，
    /// 会无条件发送红色 <see cref="LetterDefOf.ThreatBig"/> 威胁信件。
    /// 本补丁仅在玩家派系与原版机械巢当前为非敌对关系时，将该信件改为灰色
    /// <see cref="LetterDefOf.NeutralEvent"/> 并替换正文，同时保留原版标题、分类计数名单与 LookTargets。
    /// 敌对状态下完全保持原版红色信件与原版正文。
    /// </summary>
    [HarmonyPatch(typeof(CompOverseerSubject), nameof(CompOverseerSubject.TryMakeFeral))]
    public static class MAPFeralLetterNeutralPatches
    {
        /// <summary>
        /// 独立的派系关系判断，仅区分“敌对”与“非敌对”，不依赖肃清协议、剧情配置或好感度数值。
        /// </summary>
        private static bool ShouldUseNeutralFeralLetter()
        {
            Faction? player = Faction.OfPlayerSilentFail;
            Faction? mechHive = Faction.OfMechanoids;
            if (player == null || mechHive == null)
            {
                return false;
            }

            return !player.HostileTo(mechHive) && !mechHive.HostileTo(player);
        }

        // 拦截正文键常量 "LetterMechsFeral"（不会误匹配标题键 "LetterLabelMechsFeral"）。
        [HarmonyInfix("LetterMechsFeral")]
        [HarmonyPostfix]
        public static void PostfixTextKey(ref string __result)
        {
            if (ShouldUseNeutralFeralLetter())
            {
                __result = "MAP_MechanoidMechanitor.Core.Reclamation.Letter.Text";
            }
        }

        // 拦截信件类型字段读取 LetterDefOf.ThreatBig。
        [HarmonyInfix(typeof(LetterDefOf), nameof(LetterDefOf.ThreatBig), InnerTargetKind.FieldRead)]
        [HarmonyPostfix]
        public static void PostfixLetterDef(ref LetterDef __result)
        {
            if (ShouldUseNeutralFeralLetter())
            {
                __result = LetterDefOf.NeutralEvent;
            }
        }
    }
}
