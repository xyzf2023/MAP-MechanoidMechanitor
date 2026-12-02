using System;
using System.Collections.Generic;
using HarmonyLib;
using Verse;

namespace MAP_MechanoidMechanitor
{
    /// <summary>维护本地图受重力紊乱影响或正在恢复的鼠标候选。</summary>
    public sealed class MapComponent_GravityDisorderTargets : MapComponent
    {
        private readonly HashSet<Pawn> tracked = new();
        private readonly List<Pawn> recovering = new();
        private readonly List<Pawn> orderedTargets = new();
        private Pawn[]? mouseTargets;

        public MapComponent_GravityDisorderTargets(Map map) : base(map) { }

        // 选取条件可能调用其他代码。候选变化后才重建数组，当前查询仍可安全遍历。
        internal Pawn[] MouseTargets => mouseTargets ??= orderedTargets.Count == 0
            ? Array.Empty<Pawn>() : orderedTargets.ToArray();

        internal void TrackAffected(Pawn pawn)
        {
            recovering.Remove(pawn);
            Track(pawn);
        }

        internal void TrackRecovering(Pawn pawn)
        {
            if (!recovering.Contains(pawn))
                recovering.Add(pawn);
            Track(pawn);
        }

        private void Track(Pawn pawn)
        {
            if (tracked.Add(pawn))
                NotifyRegistered(pawn);
        }

        internal void Forget(Pawn pawn)
        {
            if (!tracked.Remove(pawn))
                return;
            recovering.Remove(pawn);
            RemoveTarget(pawn);
        }

        internal void NotifyRegistered(Pawn pawn)
        {
            if (!tracked.Contains(pawn) || orderedTargets.Contains(pawn))
                return;

            // 新生成或重新登记的 Pawn 通常在原版名单末尾。已在图上的 Pawn 得到效果时，
            // 只在此时查找插入位置，保留同一点击命中多个目标时沿用的原版登记顺序。
            IReadOnlyList<Pawn> spawned = map.mapPawns.AllPawnsSpawned;
            if (spawned.Count > 0 && spawned[spawned.Count - 1] == pawn)
            {
                InsertTarget(orderedTargets.Count, pawn);
                return;
            }

            int index = 0;
            for (int i = 0; i < spawned.Count; i++)
            {
                Pawn candidate = spawned[i];
                if (candidate == pawn)
                {
                    InsertTarget(index, pawn);
                    return;
                }
                if (index < orderedTargets.Count && orderedTargets[index] == candidate)
                    index++;
            }
        }

        internal void NotifyDeregistered(Pawn pawn)
        {
            if (!tracked.Contains(pawn))
                return;
            // 换派系或切换活动状态也会重新登记。只有真正离图才解除效果跟踪。
            if (pawn.Spawned && pawn.Map == map)
                RemoveTarget(pawn);
            else
                Forget(pawn);
        }

        private void InsertTarget(int index, Pawn pawn)
        {
            orderedTargets.Insert(index, pawn);
            mouseTargets = null;
        }

        private void RemoveTarget(Pawn pawn)
        {
            if (orderedTargets.Remove(pawn))
                mouseTargets = null;
        }

        public override void MapComponentTick()
        {
            for (int i = recovering.Count - 1; i >= 0; i--)
            {
                Pawn pawn = recovering[i];
                if (GravityDisorderPresentation.RecoveryProgress(pawn) >= 1f)
                {
                    GravityDisorderPresentation.ClearRecovery(pawn);
                    Forget(pawn);
                }
            }
        }

        public override void MapRemoved()
        {
            foreach (Pawn pawn in recovering)
                GravityDisorderPresentation.ClearRecovery(pawn);
            recovering.Clear();
            tracked.Clear();
            orderedTargets.Clear();
            mouseTargets = null;
        }
    }

    [HarmonyPatch(typeof(MapPawns), nameof(MapPawns.RegisterPawn))]
    internal static class GravityDisorderPawnRegisteredPatch
    {
        public static void Postfix(Map ___map, Pawn p) =>
            ___map.GetComponent<MapComponent_GravityDisorderTargets>()?.NotifyRegistered(p);
    }

    [HarmonyPatch(typeof(MapPawns), nameof(MapPawns.DeRegisterPawn))]
    internal static class GravityDisorderPawnDeregisteredPatch
    {
        public static void Postfix(Map ___map, Pawn p) =>
            ___map.GetComponent<MapComponent_GravityDisorderTargets>()?.NotifyDeregistered(p);
    }
}
