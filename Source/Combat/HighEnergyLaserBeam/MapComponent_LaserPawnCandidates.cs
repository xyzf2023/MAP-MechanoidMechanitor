using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace MAP_MechanoidMechanitor
{
    public sealed class MapComponent_LaserPawnCandidates : MapComponent
    {
        // 原版步态根坐标每轴至多偏移 1 格、0.32 格碰撞偏移和 0.5 格坐姿偏移。
        // 平滑系数超过 1 时的上界为 1.35；1.35 × 1.82 + 0.35 × 4 仍小于 4。
        // 再计入 0.35 格抖动、0.5 格探身和 0.6 格原版飞行偏移，普通目标落在 5.5 格内。
        private const float TweenRadius = 4f;
        private const float DrawRadius = 5.5f;
        private static readonly ConditionalWeakTable<Map, MapComponent_LaserPawnCandidates> ActiveMaps = new();
        private static readonly AccessTools.FieldRef<PawnLeaner, IntVec3> LeanSource =
            AccessTools.FieldRefAccess<PawnLeaner, IntVec3>("shootSourceOffset");
        private static readonly Dictionary<Type, bool> DriverOverridesOffset = new();
        private static readonly Lazy<bool> LocalDrawBoundsSupported = new(CheckDrawBoundsCompatibility);
        private readonly HashSet<Pawn> exceptional = new();
        private readonly HashSet<Pawn> seen = new();
        private readonly Predicate<Pawn> pruneException;
        private int lastQueryTick = -1;

        public MapComponent_LaserPawnCandidates(Map map) : base(map)
        {
            pruneException = pawn => !pawn.Spawned || pawn.Map != map || !NeedsExceptionalQuery(pawn);
        }

        internal static MapComponent_LaserPawnCandidates? ActiveFor(Pawn pawn) =>
            pawn.Map is Map map && ActiveMaps.TryGetValue(map, out var candidates) ? candidates : null;

        internal void NotifyRegistered(Pawn pawn)
        {
            if (lastQueryTick >= 0 && NeedsExceptionalQuery(pawn))
                exceptional.Add(pawn);
        }

        internal void NotifyDeregistered(Pawn pawn) => exceptional.Remove(pawn);

        internal void NotifyMoved(Pawn pawn, bool allowUnsettledStep = false)
        {
            // 缓存可能仍在移动前的格，尤其是未绘制的 Pawn 或刚发生远距离位移时。
            if (!HasLocalTween(pawn, allowUnsettledStep)) exceptional.Add(pawn);
        }

        internal static bool HasBoundedPathProgress(Pawn_PathFollower pather, bool checkPendingCost = true)
        {
            float progress = pather.MovePercentage;
            if (!(progress >= 0f && progress <= 1f)) return false;
            if (!checkPendingCost) return true;

            // 碰撞分支会用剩余费用直接计算插值比例，不截断到 0～1。
            float remaining = pather.nextCellCostLeft;
            float total = pather.nextCellCostTotal;
            return remaining >= 0f && remaining <= total && total > 0f && total < float.PositiveInfinity;
        }

        internal void NotifyJobStarted(Pawn pawn)
        {
            if (HasForcedOffset(pawn.jobs?.curDriver)) exceptional.Add(pawn);
        }

        internal void NotifyLeanChanged(Pawn pawn)
        {
            if (HasWideLean(pawn)) exceptional.Add(pawn);
        }

        internal bool TryCollect(Vector3 center, float halfSide, List<Pawn> candidates)
        {
            candidates.Clear();
            if (!LocalDrawBoundsSupported.Value
                || map.GetComponent<MapComponent_CombatPawnIndex>() is not { } index)
                return false;

            int tick = GenTicks.TicksGame;
            if (lastQueryTick < 0 || tick - lastQueryTick > CompHighEnergyLaserBeam.DamageInterval)
            {
                ClearIndex();
                lastQueryTick = tick;
                ActiveMaps.Add(map, this);
                foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
                    NotifyRegistered(pawn);
            }
            lastQueryTick = tick;

            try
            {
                CollectCandidates(index, center, halfSide, candidates);
            }
            finally
            {
                seen.Clear();
            }
            index.SortRegistered(candidates);
            return true;
        }

        private void CollectCandidates(MapComponent_CombatPawnIndex index, Vector3 center, float halfSide,
            List<Pawn> candidates)
        {
            float extent = halfSide + DrawRadius;
            int minX = Mathf.Max(0, Mathf.CeilToInt(center.x - extent - 0.5f));
            int maxX = Mathf.Min(map.Size.x - 1, Mathf.FloorToInt(center.x + extent - 0.5f));
            int minZ = Mathf.Max(0, Mathf.CeilToInt(center.z - extent - 0.5f));
            int maxZ = Mathf.Min(map.Size.z - 1, Mathf.FloorToInt(center.z + extent - 0.5f));
            index.CollectInRect(minX, minZ, maxX, maxZ, candidates);
            seen.UnionWith(candidates);

            exceptional.RemoveWhere(pruneException);
            foreach (Pawn pawn in exceptional)
                if (seen.Add(pawn)) candidates.Add(pawn);
            foreach (var record in GameComponent_MechanicalFlightRegistry.GetActiveRecordsForReading())
                if (record.Pawn is Pawn pawn && pawn.Map == map && seen.Add(pawn))
                    candidates.Add(pawn);
            if (map.GetComponent<MapComponent_GravityDisorderTargets>() is { } gravity)
                foreach (Pawn pawn in gravity.MouseTargets)
                    if (seen.Add(pawn)) candidates.Add(pawn);
        }

        public override void MapComponentTick()
        {
            if (lastQueryTick >= 0 && GenTicks.TicksGame - lastQueryTick > CompHighEnergyLaserBeam.DamageInterval)
                ClearIndex();
        }

        public override void MapRemoved() => ClearIndex();

        private void ClearIndex()
        {
            lastQueryTick = -1;
            ActiveMaps.Remove(map);
            exceptional.Clear();
            seen.Clear();
        }

        private bool NeedsExceptionalQuery(Pawn pawn)
        {
            if (pawn.GetType() != typeof(Pawn) || HasForcedOffset(pawn.jobs?.curDriver)
                || HasWideLean(pawn) || !HasLocalTween(pawn))
                return true;

            // 年龄阶段可以在两次查询之间切换，所有可用坐姿偏移都必须有界。
            foreach (LifeStageAge stage in pawn.RaceProps.lifeStageAges)
                if (stage.def.sittingOffset is float offset && !(Mathf.Abs(offset) <= 0.5f))
                    return true;
            return false;
        }

        private bool HasLocalTween(Pawn pawn, bool allowUnsettledStep = false)
        {
            IntVec3 cell = pawn.Position;
            Pawn_PathFollower pather = pawn.pather;
            if (!cell.InBounds(map) || pather == null) return false;
            IntVec3 next = pather.nextCell;
            if (!WithinOneCell(next.x, cell.x) || !WithinOneCell(next.z, cell.z)) return false;
            // 成功跨格的 setter 触发时旧步费用可能尚未结算，步末会再次检查。
            bool checkPendingCost = !allowUnsettledStep || next.x != cell.x || next.z != cell.z;
            if (!HasBoundedPathProgress(pather, checkPendingCost)) return false;
            Vector3 tween = pawn.Drawer.tweener.TweenedPos;
            return Mathf.Abs(tween.x - (cell.x + 0.5f)) <= TweenRadius
                && Mathf.Abs(tween.z - (cell.z + 0.5f)) <= TweenRadius;
        }

        private static bool WithinOneCell(int value, int anchor) =>
            value >= anchor - 1 && value <= anchor + 1;

        private static bool HasWideLean(Pawn pawn)
        {
            IntVec3 source = LeanSource(pawn.Drawer.leaner);
            return !WithinOneCell(source.x, 0) || !WithinOneCell(source.z, 0);
        }

        private static bool HasForcedOffset(JobDriver? driver)
        {
            if (driver == null) return false;
            Type type = driver.GetType();
            if (!DriverOverridesOffset.TryGetValue(type, out bool hasOffset))
            {
                hasOffset = AccessTools.PropertyGetter(type, nameof(JobDriver.ForcedBodyOffset))?.DeclaringType
                    != typeof(JobDriver);
                DriverOverridesOffset.Add(type, hasOffset);
            }
            return hasOffset;
        }

        private static bool CheckDrawBoundsCompatibility()
        {
            // 外部补丁可任意改变绘制坐标；这类配置沿用原始逐一读取 DrawPos 的查询。
            foreach (MethodBase method in Harmony.GetAllPatchedMethods())
            {
                Type? type = method.DeclaringType;
                string name = method.Name;
                bool affectsDrawBounds =
                    (type == typeof(Pawn_DrawTracker) && name is "get_DrawPos" or "OffsetForcedByJob" or "FlyingOffset")
                    || (type == typeof(PawnTweener) && name is "get_TweenedPos" or "TweenedPosRoot"
                        or nameof(PawnTweener.PreDrawPosCalculation) or nameof(PawnTweener.ResetTweenedPosToRoot))
                    || (type == typeof(PawnLeaner) && name is "get_LeanOffset" or nameof(PawnLeaner.ProcessPostTickVisuals))
                    || (type == typeof(JitterHandler) && name is "get_CurrentOffset"
                        or nameof(JitterHandler.AddOffset) or nameof(JitterHandler.ProcessPostTickVisuals))
                    || (type == typeof(PawnCollisionTweenerUtility)
                        && name == nameof(PawnCollisionTweenerUtility.PawnCollisionPosOffsetFor))
                    || (type == typeof(Pawn) && name is "get_DrawPos" or "get_Drawer")
                    || (type == typeof(Thing) && name == "get_Position")
                    || (type == typeof(JobDriver) && name == "get_ForcedBodyOffset")
                    || (type == typeof(Pawn_FlightTracker) && name == "get_PositionOffsetFactor")
                    || (type == typeof(Pawn_PathFollower) && name is "get_MovePercentage" or "SetupMoveIntoNextCell");
                if (!affectsDrawBounds || Harmony.GetPatchInfo(method) is not { } info) continue;
                if (info.Prefixes.Any(IsForeignPatch) || info.Postfixes.Any(IsForeignPatch)
                    || info.Transpilers.Any(IsForeignPatch) || info.Finalizers.Any(IsForeignPatch))
                    return false;
            }
            return true;
        }

        private static bool IsForeignPatch(Patch patch) =>
            patch.PatchMethod?.DeclaringType?.Assembly != typeof(MapComponent_LaserPawnCandidates).Assembly;
    }

    [HarmonyPatch(typeof(Thing), nameof(Thing.Position), MethodType.Setter)]
    internal static class LaserTargetPositionPatch
    {
        [HarmonyPriority(Priority.Last)]
        public static void Postfix(Thing __instance)
        {
            if (__instance is Pawn pawn)
            {
                MapComponent_CombatPawnIndex.NotifyPositionChanged(pawn);
                MapComponent_LaserPawnCandidates.ActiveFor(pawn)?.NotifyMoved(pawn, allowUnsettledStep: true);
            }
        }
    }

    [HarmonyPatch(typeof(Thing), nameof(Thing.SetPositionDirect))]
    internal static class LaserTargetDirectPositionPatch
    {
        [HarmonyPriority(Priority.Last)]
        public static void Postfix(Thing __instance)
        {
            if (__instance is Pawn pawn)
            {
                MapComponent_CombatPawnIndex.NotifyPositionChanged(pawn);
                MapComponent_LaserPawnCandidates.ActiveFor(pawn)?.NotifyMoved(pawn);
            }
        }
    }

    [HarmonyPatch(typeof(Pawn_PathFollower), "TryEnterNextPathCell")]
    internal static class LaserTargetPathStepPatch
    {
        [HarmonyPriority(Priority.Last)]
        public static void Postfix(Pawn_PathFollower __instance, Pawn ___pawn)
        {
            // 未能进格时，扣到负值的剩余费用可能留给下一次碰撞分支。
            if (!MapComponent_LaserPawnCandidates.HasBoundedPathProgress(__instance))
                MapComponent_LaserPawnCandidates.ActiveFor(___pawn)?.NotifyMoved(___pawn);
        }
    }

    [HarmonyPatch(typeof(Pawn_JobTracker), nameof(Pawn_JobTracker.StartJob))]
    internal static class LaserTargetJobPatch
    {
        [HarmonyPriority(Priority.Last)]
        public static void Postfix(Pawn ___pawn) =>
            MapComponent_LaserPawnCandidates.ActiveFor(___pawn)?.NotifyJobStarted(___pawn);
    }

    [HarmonyPatch(typeof(PawnLeaner), nameof(PawnLeaner.Notify_WarmingCastAlongLine))]
    internal static class LaserTargetLeanPatch
    {
        [HarmonyPriority(Priority.Last)]
        public static void Postfix(Pawn ___pawn) =>
            MapComponent_LaserPawnCandidates.ActiveFor(___pawn)?.NotifyLeanChanged(___pawn);
    }
}
