using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace MAP_MechanoidMechanitor
{
    /// <summary>按地图分区收集范围技能的目标，并保留 Pawn 的原版登记顺序。</summary>
    public sealed class MapComponent_CombatPawnIndex : MapComponent
    {
        private const int BucketSize = 8;
        private static readonly ConditionalWeakTable<Map, MapComponent_CombatPawnIndex> ActiveMaps = new();

        private sealed class PawnRegistration
        {
            internal readonly long Order;
            internal (int X, int Z)? Bucket;

            internal PawnRegistration(long order) => Order = order;
        }

        private Dictionary<Pawn, PawnRegistration>? registrations;
        private Dictionary<(int X, int Z), HashSet<Pawn>>? spatialBuckets;
        private long keepSpatialThroughTick;
        private long nextOrder;
        private readonly Predicate<Pawn> isUnregistered;
        private readonly Comparison<Pawn> compareOrder;

        public MapComponent_CombatPawnIndex(Map map) : base(map)
        {
            isUnregistered = pawn => !registrations!.ContainsKey(pawn);
            compareOrder = (left, right) => registrations![left].Order.CompareTo(registrations[right].Order);
        }

        internal void SortRegistered(List<Pawn> candidates)
        {
            if (candidates.Count == 0) return;
            EnsureRegistrations();
            candidates.RemoveAll(isUnregistered);
            if (candidates.Count > 1) candidates.Sort(compareOrder);
        }

        private void EnsureRegistrations()
        {
            if (registrations != null) return;

            // 第一次需要排序或分桶时直接沿用原版名单，包括从旧档生成的已登记 Pawn。
            IReadOnlyList<Pawn> spawned = map.mapPawns.AllPawnsSpawned;
            registrations = new Dictionary<Pawn, PawnRegistration>(spawned.Count, ReferencePawnComparer.Instance);
            for (int i = 0; i < spawned.Count; i++) AddRegistration(spawned[i]);
        }

        internal void CollectWavefront(IntVec3 center, float front, float reachedRadius, List<Pawn> candidates)
        {
            candidates.Clear();
            if (!center.InBounds(map)) return;
            BeginSpatialQuery(1);

            // 桶范围留足舍入余量，命中仍按原版的当前格距离与半格容差精确判定。
            double outer = (double)front + 0.5;
            double inner = Math.Max(0.0, (double)reachedRadius - 1.0);
            int minX = (int)Math.Max(0.0, center.x - outer);
            int minZ = (int)Math.Max(0.0, center.z - outer);
            int maxX = (int)Math.Min(map.Size.x - 1, center.x + outer);
            int maxZ = (int)Math.Min(map.Size.z - 1, center.z + outer);
            CollectBuckets(minX, minZ, maxX, maxZ, candidates, center, inner * inner, outer * outer);
            if (candidates.Count > 1) candidates.Sort(compareOrder);
        }

        internal void CollectInRect(int minX, int minZ, int maxX, int maxZ, List<Pawn> candidates)
        {
            candidates.Clear();
            minX = Math.Max(0, minX);
            minZ = Math.Max(0, minZ);
            maxX = Math.Min(map.Size.x - 1, maxX);
            maxZ = Math.Min(map.Size.z - 1, maxZ);
            if (minX > maxX || minZ > maxZ) return;

            BeginSpatialQuery(CompHighEnergyLaserBeam.DamageInterval);
            CollectBuckets(minX, minZ, maxX, maxZ, candidates);
        }

        private void CollectBuckets(int minX, int minZ, int maxX, int maxZ, List<Pawn> candidates,
            IntVec3? center = null, double innerSquared = 0, double outerSquared = 0)
        {
            int minBucketX = minX / BucketSize;
            int minBucketZ = minZ / BucketSize;
            int maxBucketX = maxX / BucketSize;
            int maxBucketZ = maxZ / BucketSize;
            long queryBucketCount = (long)(maxBucketX - minBucketX + 1) * (maxBucketZ - minBucketZ + 1);
            var buckets = spatialBuckets!;
            if (queryBucketCount <= buckets.Count)
            {
                for (int z = minBucketZ; z <= maxBucketZ; z++)
                    for (int x = minBucketX; x <= maxBucketX; x++)
                        if (buckets.TryGetValue((x, z), out var occupants))
                            AddBucket(x, z, occupants);
            }
            else
            {
                // 查询区域大而地图稀疏时，只访问已有 Pawn 的桶。
                foreach (var bucket in buckets)
                {
                    var (x, z) = bucket.Key;
                    if (x >= minBucketX && x <= maxBucketX && z >= minBucketZ && z <= maxBucketZ)
                        AddBucket(x, z, bucket.Value);
                }
            }

            void AddBucket(int x, int z, HashSet<Pawn> occupants)
            {
                if (center is IntVec3 origin)
                {
                    // 用桶内最近格与最远格分别排除外圈和内圈。
                    int minCellX = x * BucketSize;
                    int minCellZ = z * BucketSize;
                    int maxCellX = minCellX + BucketSize - 1;
                    int maxCellZ = minCellZ + BucketSize - 1;
                    double nearX = Math.Max(0, Math.Max(minCellX - origin.x, origin.x - maxCellX));
                    double nearZ = Math.Max(0, Math.Max(minCellZ - origin.z, origin.z - maxCellZ));
                    if (nearX * nearX + nearZ * nearZ > outerSquared) return;

                    double farX = Math.Max(Math.Abs(minCellX - origin.x), Math.Abs(maxCellX - origin.x));
                    double farZ = Math.Max(Math.Abs(minCellZ - origin.z), Math.Abs(maxCellZ - origin.z));
                    if (farX * farX + farZ * farZ < innerSquared) return;
                    foreach (Pawn pawn in occupants)
                        if (pawn.RaceProps.IsMechanoid) candidates.Add(pawn);
                    return;
                }

                foreach (Pawn pawn in occupants)
                {
                    IntVec3 cell = pawn.Position;
                    if (cell.x >= minX && cell.x <= maxX && cell.z >= minZ && cell.z <= maxZ) candidates.Add(pawn);
                }
            }
        }

        private void BeginSpatialQuery(int keepAliveTicks)
        {
            keepSpatialThroughTick = Math.Max(keepSpatialThroughTick, (long)GenTicks.TicksGame + keepAliveTicks);
            if (spatialBuckets != null) return;

            spatialBuckets = new Dictionary<(int X, int Z), HashSet<Pawn>>();
            if (registrations == null)
            {
                EnsureRegistrations();
            }
            else
            {
                foreach (var pair in registrations)
                {
                    pair.Value.Bucket = null;
                    UpdateBucket(pair.Key, pair.Value, spatialBuckets);
                }
            }
            ActiveMaps.Add(map, this);
        }

        internal void NotifyRegistered(Pawn pawn)
        {
            if (registrations != null && !registrations.ContainsKey(pawn)) AddRegistration(pawn);
        }

        private void AddRegistration(Pawn pawn)
        {
            var registration = new PawnRegistration(nextOrder++);
            registrations!.Add(pawn, registration);
            if (spatialBuckets is { } buckets) UpdateBucket(pawn, registration, buckets);
        }

        internal void NotifyDeregistered(Pawn pawn)
        {
            if (registrations == null || !registrations.TryGetValue(pawn, out var registration)) return;
            if (spatialBuckets is { } buckets) RemoveFromBucket(pawn, registration, buckets);
            registrations.Remove(pawn);
        }

        internal static void NotifyPositionChanged(Pawn pawn)
        {
            if (pawn.Map is Map map && ActiveMaps.TryGetValue(map, out var index)
                && index.spatialBuckets is { } buckets && index.registrations!.TryGetValue(pawn, out var registration))
            {
                index.UpdateBucket(pawn, registration, buckets);
            }
        }

        private void UpdateBucket(Pawn pawn, PawnRegistration registration, Dictionary<(int X, int Z), HashSet<Pawn>> buckets)
        {
            IntVec3 cell = pawn.Position;
            (int X, int Z)? key = cell.InBounds(map) ? (cell.x / BucketSize, cell.z / BucketSize) : null;
            if (registration.Bucket == key) return;

            RemoveFromBucket(pawn, registration, buckets);
            registration.Bucket = key;
            if (key is not { } bucket) return;

            if (!buckets.TryGetValue(bucket, out var occupants))
            {
                occupants = new HashSet<Pawn>(ReferencePawnComparer.Instance);
                buckets.Add(bucket, occupants);
            }
            occupants.Add(pawn);
        }

        private static void RemoveFromBucket(Pawn pawn, PawnRegistration registration,
            Dictionary<(int X, int Z), HashSet<Pawn>> buckets)
        {
            if (registration.Bucket is not { } bucket) return;
            HashSet<Pawn> occupants = buckets[bucket];
            occupants.Remove(pawn);
            if (occupants.Count == 0) buckets.Remove(bucket);
        }

        public override void MapComponentTick()
        {
            if (spatialBuckets != null && GenTicks.TicksGame > keepSpatialThroughTick) ClearSpatialBuckets();
        }

        public override void MapRemoved()
        {
            ClearSpatialBuckets();
            registrations = null;
            nextOrder = 0;
        }

        private void ClearSpatialBuckets()
        {
            spatialBuckets = null;
            keepSpatialThroughTick = 0;
            ActiveMaps.Remove(map);
        }
    }

    [HarmonyPatch(typeof(MapPawns), nameof(MapPawns.RegisterPawn))]
    internal static class CombatPawnRegisteredPatch
    {
        private static void Postfix(Map ___map, Pawn p)
        {
            // 原版只把成功登记的新角色追加到名单末尾；已存在的对象保留原顺序。
            IReadOnlyList<Pawn> spawned = ___map.mapPawns.AllPawnsSpawned;
            if (spawned.Count == 0 || !ReferenceEquals(spawned[spawned.Count - 1], p)) return;
            ___map.GetComponent<MapComponent_CombatPawnIndex>()?.NotifyRegistered(p);
            ___map.GetComponent<MapComponent_LaserPawnCandidates>()?.NotifyRegistered(p);
        }
    }

    [HarmonyPatch(typeof(MapPawns), nameof(MapPawns.DeRegisterPawn))]
    internal static class CombatPawnDeregisteredPatch
    {
        private static void Postfix(Map ___map, Pawn p)
        {
            ___map.GetComponent<MapComponent_CombatPawnIndex>()?.NotifyDeregistered(p);
            ___map.GetComponent<MapComponent_LaserPawnCandidates>()?.NotifyDeregistered(p);
        }
    }
}
