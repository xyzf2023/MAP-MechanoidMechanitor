using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace MAP_MechanoidMechanitor
{
    [HarmonyPatch]
    public static class PsychicRitualRoleDef_PawnCanDo_Patch
    {
        private const int ResolveErrorKey = 879347351;
        private static MethodInfo? targetMethod;

        public static bool Prepare()
        {
            targetMethod = AccessTools.Method(
                typeof(PsychicRitualRoleDef),
                nameof(PsychicRitualRoleDef.PawnCanDo),
                new[]
                {
                    typeof(PsychicRitualRoleDef.Context),
                    typeof(Pawn),
                    typeof(TargetInfo),
                    typeof(AnyEnum).MakeByRefType()
                });

            if (targetMethod == null || targetMethod.DeclaringType != typeof(PsychicRitualRoleDef)
                || !targetMethod.IsFamily || targetMethod.IsStatic || targetMethod.ReturnType != typeof(bool))
            {
                Log.WarningOnce("[MAP-机械族机械师] 心灵仪式角色校验签名发生变化，已跳过机械体种族放行。", ResolveErrorKey);
                return false;
            }

            return true;
        }

        public static MethodBase TargetMethod() => targetMethod!;

        // 只扩展 NonHumanlike 的允许条件，让精神状态、燃烧、寻路等后续检查继续执行。
        [HarmonyInfix(typeof(PsychicRitualRoleDef), nameof(PsychicRitualRoleDef.ConditionAllowed),
            typeof(PsychicRitualRoleDef.Condition))]
        [HarmonyPostfix]
        public static void Postfix(
            PsychicRitualRoleDef __instance,
            [HarmonyArgument(0)] PsychicRitualRoleDef.Condition condition,
            [HarmonyOuter, HarmonyArgument(1)] Pawn? pawn,
            ref bool __result)
        {
            if (__result
                || pawn == null
                || condition != PsychicRitualRoleDef.Condition.NonHumanlike
                || !ModsConfig.AnomalyActive)
            {
                return;
            }

            __result = MAPPsychicRitualUtility.PawnCanDoSafeRole(pawn, __instance);
        }
    }
}
