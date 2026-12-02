using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace MAP_MechanoidMechanitor
{
    /// <summary>一次已释放的脉冲独立存档，离开施放者后仍以原释放点为圆心传播。</summary>
    public sealed class EnergyPulseWave : Thing
    {
        private Pawn? launcher;
        private Faction? sourceFaction;
        private float radius;
        private float speed;
        private int stunTicks;
        private int ageTicks;
        private float reachedRadius;
        private HashSet<Pawn> hitPawns = new HashSet<Pawn>();
        private readonly HashSet<Pawn> localCandidates = new HashSet<Pawn>();

        private int TravelTicks => Mathf.Max(1, Mathf.CeilToInt(radius / speed));

        internal void Initialize(Pawn actor, CompProperties_EnergyPulse settings)
        {
            launcher = actor;
            // 固定释放瞬间的派系；释放者转派系、离图或死亡不改变这一波的归属。
            sourceFaction = actor.Faction;
            radius = settings.radius;
            speed = settings.propagationSpeed;
            stunTicks = settings.stunTicks;
        }

        protected override void Tick()
        {
            if (!(radius > 0f) || !(speed > 0f) || stunTicks < 1)
            {
                Destroy();
                return;
            }
            ageTicks++;
            if (ageTicks <= TravelTicks)
            {
                float front = Mathf.Min(radius, ageTicks * speed);
                // 每 tick 按目标当前格判定扫过的波带；不预锁目标，不在波后持续施加眩晕。
                // 半格容差覆盖 Pawn 所占格，避免逐 tick 离散判定漏掉穿过波面的移动目标。
                StunWavefront(front);
                reachedRadius = front;
            }
            if (ageTicks >= TravelTicks) Destroy(DestroyMode.Vanish);
        }

        private void StunWavefront(float front)
        {
            IReadOnlyList<Pawn> spawned = Map.mapPawns.AllPawnsSpawned;
            if (spawned.Count == 0) return;
            localCandidates.Clear();
            bool local = CollectWavefrontCandidates(front, spawned.Count);
            // 按原版登记顺序眩晕，以保留战斗日志归并顺序。局部名单耗尽即可结束。
            for (int i = 0; i < spawned.Count && (!local || localCandidates.Count != 0); i++)
            {
                Pawn target = spawned[i];
                if (local && !localCandidates.Remove(target)) continue;
                if (target == launcher || target.Dead || target.Downed || !target.RaceProps.IsMechanoid
                    || target.stances?.stunner == null || hitPawns.Contains(target)
                    || (sourceFaction != null && target.Faction == sourceFaction)) continue;
                float distance = Position.DistanceTo(target.Position);
                if (distance > front || distance + 0.5f < reachedRadius) continue;
                if (!GenSight.LineOfSight(Position, target.Position, Map, skipFirstCell: true)) continue;
                hitPawns.Add(target);
                target.stances.stunner.StunFor(stunTicks, launcher, addBattleLog: true);
            }
            localCandidates.Clear();
        }

        private bool CollectWavefrontCandidates(float front, int pawnCount)
        {
            if (front >= GenRadial.MaxRadialPatternRadius) return false;
            int end = GenRadial.NumCellsInRadius(front);
            int first = 0;
            int upper = end;
            // 原版径向格按距离递增，半格容差的边界必须包含在本轮。
            while (first < upper)
            {
                int mid = (first + upper) / 2;
                if (GenRadial.RadialPatternRadii[mid] + 0.5f < reachedRadius) first = mid + 1;
                else upper = mid;
            }
            if (end - first >= pawnCount) return false;
            for (int i = first; i < end; i++)
            {
                IntVec3 cell = Position + GenRadial.RadialPattern[i];
                if (!cell.InBounds(Map)) continue;
                List<Thing> things = Map.thingGrid.ThingsListAtFast(cell);
                for (int j = 0; j < things.Count; j++)
                {
                    if (things[j] is Pawn pawn && pawn.Position == cell && pawn.RaceProps.IsMechanoid
                        && pawn != launcher && !hitPawns.Contains(pawn))
                        localCandidates.Add(pawn);
                }
            }
            return true;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref launcher, "launcher");
            Scribe_References.Look(ref sourceFaction, "sourceFaction");
            Scribe_Values.Look(ref radius, "radius");
            Scribe_Values.Look(ref speed, "speed");
            Scribe_Values.Look(ref stunTicks, "stunTicks");
            Scribe_Values.Look(ref ageTicks, "ageTicks");
            Scribe_Values.Look(ref reachedRadius, "reachedRadius");
            Scribe_Collections.Look(ref hitPawns, "hitPawns", LookMode.Reference);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                hitPawns ??= new HashSet<Pawn>();
                hitPawns.RemoveWhere(pawn => pawn == null);
            }
        }
    }
}
