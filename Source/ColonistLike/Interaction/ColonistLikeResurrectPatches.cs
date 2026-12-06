using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace MAP_MechanoidMechanitor
{
    // 只扩展复活剂效果派工时的使用者资格；目标、工作及消耗均保留原版逻辑。
    [HarmonyPatch]
    internal static class ColonistLikeResurrectPatches
    {
        private const string LogPrefix = "[MAP-机械族机械师] 复活剂使用者资格：";

        private static MethodBase? TargetMethod() => AccessTools.Method(
            typeof(CompTargetEffect_Resurrect),
            nameof(CompTargetEffect_Resurrect.DoEffectOn),
            new[] { typeof(Pawn), typeof(Thing) });

        private static bool Prepare()
        {
            if (TargetMethod() != null)
                return true;

            Log.ErrorOnce($"{LogPrefix}未找到 DoEffectOn(Pawn, Thing)，补丁未应用。", 879345431);
            return false;
        }

        [HarmonyInfix(typeof(Pawn), nameof(Pawn.IsColonistPlayerControlled), InnerTargetKind.Getter)]
        [HarmonyPostfix]
        private static void Postfix(Pawn? __instance, [HarmonyOuter, HarmonyArgument(0)] Pawn? user, ref bool __result)
        {
            // 仅对参数 user 放宽，避免误扩展其他 Pawn；null 禁止走仅限机械师植入体的特例。
            if (__result || __instance == null || __instance != user)
                return;

            __result = ColonistLikeCompUsableUtility.IsAuthorizedMechanicalCompUsableUser(__instance, null);
        }
    }
}
