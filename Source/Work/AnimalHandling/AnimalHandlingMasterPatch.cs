using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace MAP_MechanoidMechanitor
{
    [HarmonyPatch(typeof(PawnUtility), nameof(PawnUtility.SpawnedMasteredPawns), MethodType.Enumerator)]
    internal static class AnimalHandlingMasterPatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            // 出击按钮和征召状态变化共用此枚举，只放宽主人资格。
            var matcher = new CodeMatcher(instructions).MatchStartForward(
                CodeMatch.Calls(AccessTools.PropertyGetter(typeof(Pawn), nameof(Pawn.RaceProps))),
                CodeMatch.Calls(AccessTools.PropertyGetter(typeof(RaceProperties), nameof(RaceProperties.Humanlike))));
            if (matcher.IsInvalid)
            {
                Log.Error("[MAP-机械族机械师] 未找到原版动物主人查询中的类人判断，驯兽授权机械体的出击补丁未应用。");
                return matcher.InstructionEnumeration();
            }

            return matcher
                .SetAndAdvance(OpCodes.Call, AccessTools.Method(typeof(AnimalHandlingMasterPatch), nameof(CanCommandAnimals)))
                .Set(OpCodes.Nop, null)
                .InstructionEnumeration();
        }

        private static bool CanCommandAnimals(Pawn master)
        {
            return master.RaceProps.Humanlike
                || (master.RaceProps.IsMechanoid && AnimalHandlingWorkUtility.IsAuthorized(master));
        }
    }
}
