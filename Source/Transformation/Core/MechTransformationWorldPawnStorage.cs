using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace MAP_MechanoidMechanitor
{
    /// <summary>
    /// 形态转换源 Pawn 的世界暂存入口。保留原版保存、计时和通知，仅阻止此次暂存的
    /// Notify_PassedToWorld 自动改派阵营，避免 SetFaction 连带清理机械师关系。
    /// </summary>
    internal static class MechTransformationWorldPawnStorage
    {
        [ThreadStatic] private static Pawn? storingSource;

        internal static bool IsAvailable => MechTransformationWorldPawnFactionPatch.Installed;

        internal static bool IsStoring(Pawn pawn) => ReferenceEquals(storingSource, pawn);

        internal static void EnsureStored(Pawn source, Faction? originalFaction)
        {
            if (source.Spawned)
                throw new InvalidOperationException("形态暂存需要已离图的源 Pawn。");
            if (source.Destroyed || source.Discarded)
                return;

            bool alreadyStored = Find.WorldPawns.Contains(source);
            // 补丁结构不匹配时在转入世界前失败，由现有事务恢复，不能冒险改派阵营。
            if (!alreadyStored && !IsAvailable)
                throw new InvalidOperationException("形态世界暂存阵营保护未安装，已取消转入世界。");

            RestoreStoredFaction(source, originalFaction);
            if (alreadyStored)
                return;

            Pawn? previous = storingSource;
            storingSource = source;
            try
            {
                Find.WorldPawns.PassToWorld(source, PawnDiscardDecideMode.KeepForever);
            }
            finally
            {
                // 先恢复线程上下文，即使后续图形刷新或第三方回调异常也不泄漏保护范围。
                storingSource = previous;
                if (!source.Destroyed && !source.Discarded)
                    RestoreStoredFaction(source, originalFaction);
            }
        }

        private static void RestoreStoredFaction(Pawn source, Faction? originalFaction)
        {
            if (ReferenceEquals(source.Faction, originalFaction))
                return;

            // 这里只维护暂存身份，不恢复监管者、不重新接管下属，也不重新触发 SetFaction。
            source.SetFactionDirect(originalFaction);
            source.Drawer?.renderer?.SetAllGraphicsDirty();
        }
    }

    [HarmonyPatch(typeof(Pawn), nameof(Pawn.Notify_PassedToWorld))]
    internal static class MechTransformationWorldPawnFactionPatch
    {
        internal static bool Installed { get; private set; }

        private static bool Prepare()
        {
            Installed = false;
            MethodInfo? outer = AccessTools.Method(typeof(Pawn), nameof(Pawn.Notify_PassedToWorld));
            MethodInfo? target = AccessTools.Method(typeof(Thing), nameof(Thing.SetFaction),
                new[] { typeof(Faction), typeof(Pawn) });
            if (outer == null || target == null)
            {
                Log.Error("[MAP-机械族机械师] 形态暂存阵营保护无法解析目标方法，已禁用形态世界暂存。");
                return false;
            }

            List<CodeInstruction> codes = PatchProcessor.GetOriginalInstructions(outer);
            int count = 0;
            foreach (CodeInstruction code in codes)
                if (code.Calls(target))
                    count++;

            // 当前原版：额外母阵营、随机阵营、已败阵营和空阵营共四个调用。
            Installed = count == 4;
            if (!Installed)
            {
                Log.Error("[MAP-机械族机械师] 形态暂存阵营保护目标不匹配："
                    + $"预期 4 个 SetFaction 调用，实际 {count}；已禁用形态世界暂存。");
                return false;
            }

            return true;
        }

        [HarmonyInfix(typeof(Thing), nameof(Thing.SetFaction), typeof(Faction), typeof(Pawn))]
        [HarmonyPrefix]
        private static bool Prefix(Thing __instance)
        {
            return !(__instance is Pawn pawn && MechTransformationWorldPawnStorage.IsStoring(pawn));
        }
    }
}
