using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace MAP_MechanoidMechanitor
{
    [HarmonyPatch(typeof(RitualOutcomeEffectWorker_Bestowing), nameof(RitualOutcomeEffectWorker_Bestowing.Apply))]
    internal static class MechanoidMechanitorBestowingMemoryPatch
    {
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            // 只匹配参加者获得仪式记忆的调用，授爵、灵能奖励和到场名单由原流程处理。
            CodeMatch[] writeMemory =
            {
                new CodeMatch(OpCodes.Ldfld, AccessTools.Field(typeof(Pawn), nameof(Pawn.needs))),
                new CodeMatch(OpCodes.Ldfld, AccessTools.Field(typeof(Pawn_NeedsTracker), nameof(Pawn_NeedsTracker.mood))),
                new CodeMatch(OpCodes.Ldfld, AccessTools.Field(typeof(Need_Mood), nameof(Need_Mood.thoughts))),
                new CodeMatch(OpCodes.Ldfld, AccessTools.Field(typeof(ThoughtHandler), nameof(ThoughtHandler.memories))),
                new CodeMatch(code => code.IsLdloc()),
                new CodeMatch(OpCodes.Ldfld, AccessTools.Field(typeof(RitualOutcomePossibility), nameof(RitualOutcomePossibility.memory))),
                new CodeMatch(OpCodes.Ldnull),
                new CodeMatch(OpCodes.Ldnull),
                CodeMatch.Calls(AccessTools.Method(typeof(MemoryThoughtHandler), nameof(MemoryThoughtHandler.TryGainMemory),
                    new[] { typeof(ThoughtDef), typeof(Pawn), typeof(Precept) }))
            };

            var matcher = new CodeMatcher(instructions).MatchStartForward(writeMemory);
            if (matcher.IsInvalid || matcher.Clone().Advance(1).MatchStartForward(writeMemory).IsValid)
            {
                Log.Error("[MAP-机械族机械师] 无法唯一定位授勋仪式的记忆写入，已保留原结算指令。");
                return matcher.InstructionEnumeration();
            }

            for (int i = 1; i < writeMemory.Length; i++)
            {
                CodeInstruction instruction = matcher.InstructionAt(i);
                if (instruction.labels.Count != 0 || instruction.blocks.Count != 0)
                {
                    Log.Error("[MAP-机械族机械师] 授勋记忆写入包含额外跳转或异常边界，已保留原结算指令。");
                    return matcher.InstructionEnumeration();
                }
            }

            // 保留栈上的参加者和原版的三个参数；由安全写入方法取得该参加者的记忆列表。
            for (int i = 0; i < 4; i++)
                matcher.SetAndAdvance(OpCodes.Nop, null);
            matcher.Advance(4).Set(OpCodes.Call, AccessTools.Method(typeof(MechanoidMechanitorBestowingMemoryPatch),
                nameof(GiveParticipantMemory)));
            return matcher.InstructionEnumeration();
        }

        private static void GiveParticipantMemory(Pawn pawn, ThoughtDef memory, Pawn? otherPawn, Precept? sourcePrecept)
        {
            pawn.needs?.mood?.thoughts?.memories?.TryGainMemory(memory, otherPawn, sourcePrecept);
        }
    }
}
