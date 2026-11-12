using System;
using HarmonyLib;
using Verse;

namespace MAP_MechanoidMechanitor
{
    /// <summary>只跟踪当前生成调用中新建的对象，失败时回滚本 MOD 的注册状态。</summary>
    internal sealed class MechanoidMechanitorPawnGenerationScope
    {
        [ThreadStatic]
        private static MechanoidMechanitorPawnGenerationScope? current;

        private readonly MechanoidMechanitorPawnGenerationScope? previous;
        private readonly bool newPawnAttempt;
        private readonly ThingDef? expectedRace;
        private Pawn? createdPawn;
        private bool completed;

        internal MechanoidMechanitorPawnGenerationScope(bool newPawnAttempt, ThingDef? expectedRace = null)
        {
            previous = current;
            this.newPawnAttempt = newPawnAttempt;
            this.expectedRace = expectedRace;
            current = this;
        }

        internal static void CaptureCreatedPawn(Pawn pawn)
        {
            // 在 PostMake 进入组件前捕获，连 MakeThing 尚未返回就抛错的对象也能清理。
            // 只接受新建尝试的第一个对象，不把组件另外创建的 Pawn 当成本次主对象。
            if (current?.newPawnAttempt == true && current.createdPawn == null
                && pawn.RaceProps?.IsMechanoid == true
                && ReferenceEquals(pawn.def, current.expectedRace))
                current.createdPawn = pawn;
        }

        internal void Complete(Pawn? result, Exception? exception)
        {
            if (completed) return;
            completed = true;
            current = previous;
            Pawn? pawn = createdPawn;
            createdPawn = null;
            if (pawn == null) return;

            if (exception != null || result == null || pawn.Discarded)
            {
                GameComponent_MechanoidMechanitorRegistry.RemoveFailedGeneratedMechanitor(pawn);
                return;
            }

            // 第三方可能替换返回值并接管原对象；非空替换不等于生成失败，也不向外层移交。
            // 同一新建对象通过尝试后，仍须等待外层健康校验与生成通知完成。
            if (newPawnAttempt && ReferenceEquals(pawn, result)
                && previous != null && !previous.newPawnAttempt)
                previous.createdPawn = pawn;
        }
    }

    [HarmonyPatch(typeof(PawnGenerator), nameof(PawnGenerator.GeneratePawn),
        new[] { typeof(PawnGenerationRequest) })]
    internal static class MechanoidMechanitorGeneratePawnCleanupPatch
    {
        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        private static void Prefix(out MechanoidMechanitorPawnGenerationScope __state) =>
            __state = new MechanoidMechanitorPawnGenerationScope(newPawnAttempt: false);

        [HarmonyFinalizer, HarmonyPriority(Priority.Last)]
        private static Exception? Finalizer(Pawn? __result, Exception? __exception,
            MechanoidMechanitorPawnGenerationScope? __state)
        {
            __state?.Complete(__result, __exception);
            return __exception;
        }
    }

    [HarmonyPatch(typeof(PawnGenerator), "TryGenerateNewPawnInternal")]
    internal static class MechanoidMechanitorNewPawnAttemptCleanupPatch
    {
        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        private static void Prefix(ref PawnGenerationRequest request,
            out MechanoidMechanitorPawnGenerationScope __state) =>
            __state = new MechanoidMechanitorPawnGenerationScope(newPawnAttempt: true,
                expectedRace: request.KindDef?.race);

        [HarmonyFinalizer, HarmonyPriority(Priority.Last)]
        private static Exception? Finalizer(Pawn? __result, Exception? __exception,
            MechanoidMechanitorPawnGenerationScope? __state)
        {
            __state?.Complete(__result, __exception);
            return __exception;
        }
    }

    [HarmonyPatch(typeof(Pawn), nameof(Pawn.PostMake))]
    internal static class MechanoidMechanitorNewPawnCapturePatch
    {
        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        private static void Prefix(Pawn __instance) =>
            MechanoidMechanitorPawnGenerationScope.CaptureCreatedPawn(__instance);
    }
}
