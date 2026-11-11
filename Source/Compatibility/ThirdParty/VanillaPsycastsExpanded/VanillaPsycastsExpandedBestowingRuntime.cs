using System;
using RimWorld;
using Verse;

namespace MAP_MechanoidMechanitor.Compatibility.ThirdParty.VanillaPsycastsExpanded
{
    /// <summary>只为已接管的授勋仪式重放调用上游结算，不限制受爵者种族或机械师身份。</summary>
    internal static class VanillaPsycastsExpandedBestowingRuntime
    {
        internal delegate void ApplyTitlePsylinkHandler(
            Pawn pawn, RoyalTitleDef? oldTitle, RoyalTitleDef newTitle);

        private const int ErrorKeyApplyTitlePsylink = unchecked((int)0x5650_0010);
        private static ApplyTitlePsylinkHandler? applyTitlePsylink;

        public static void Configure(ApplyTitlePsylinkHandler handler)
        {
            applyTitlePsylink = handler ?? throw new ArgumentNullException(nameof(handler));
        }

        public static void Clear()
        {
            applyTitlePsylink = null;
        }

        /// <summary>
        /// 返回是否已将本次结算交给上游；调用开始后即使失败也视为接管，避免部分升级后再次补发。
        /// 旧爵位允许为空，首次授勋的增量和既有灵能状态均由上游判断。
        /// </summary>
        public static bool TryApplyTitlePsylink(Pawn? pawn, RoyalTitleDef? oldTitle, RoyalTitleDef? newTitle)
        {
            ApplyTitlePsylinkHandler? handler = applyTitlePsylink;
            if (handler == null || pawn == null || newTitle == null)
            {
                return false;
            }

            try
            {
                handler(pawn, oldTitle, newTitle);
            }
            catch (Exception ex)
            {
                Log.ErrorOnce(
                    "[MAP-机械族机械师] 原版灵能拓展授勋结算失败，"
                    + "本次不再执行原版补发以避免重复奖励：" + ex,
                    ErrorKeyApplyTitlePsylink);
            }

            return true;
        }
    }
}
