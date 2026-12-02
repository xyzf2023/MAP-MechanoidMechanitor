using System.Collections.Generic;
using Verse;

namespace MAP_MechanoidMechanitor
{
    /// <summary>独立保存休息时段的补电完成记录，不混入身份或自律资格。</summary>
    public sealed class GameComponent_MechanoidMechanitorScheduledRecharge : GameComponent
    {
        private List<MechanoidMechanitorScheduledRechargeRecord> records =
            new List<MechanoidMechanitorScheduledRechargeRecord>();
        private readonly Dictionary<Pawn, MechanoidMechanitorScheduledRechargeRecord> byPawn =
            new Dictionary<Pawn, MechanoidMechanitorScheduledRechargeRecord>();

        internal static GameComponent_MechanoidMechanitorScheduledRecharge? Current =>
            CurrentGameComponentCache<GameComponent_MechanoidMechanitorScheduledRecharge>.Get();

        public GameComponent_MechanoidMechanitorScheduledRecharge(Game game)
        {
            CurrentGameComponentCache<GameComponent_MechanoidMechanitorScheduledRecharge>.Invalidate();
        }

        internal bool HasCompleted(Pawn pawn, MechanoidMechanitorRestPeriod period, float upperLimit) =>
            byPawn.TryGetValue(pawn, out MechanoidMechanitorScheduledRechargeRecord record)
            && record.PeriodMask == period.HourMask
            && record.CompletedAt >= period.StartTicksAbs
            && record.CompletedAt < period.EndTicksAbs
            && record.CompletedAt <= GenTicks.TicksAbs
            && GenTicks.TicksAbs < record.ValidUntil
            && record.ReachedEnergy >= upperLimit;

        internal void MarkCompleted(Pawn pawn, MechanoidMechanitorRestPeriod period, float upperLimit)
        {
            if (HasCompleted(pawn, period, upperLimit)) return;
            if (!byPawn.TryGetValue(pawn, out MechanoidMechanitorScheduledRechargeRecord record))
            {
                record = new MechanoidMechanitorScheduledRechargeRecord { Pawn = pawn };
                records.Add(record);
                byPawn.Add(pawn, record);
            }
            record.PeriodMask = period.HourMask;
            record.CompletedAt = GenTicks.TicksAbs;
            record.ValidUntil = period.EndTicksAbs;
            record.ReachedEnergy = pawn.needs.energy.CurLevel;
        }

        internal void NotifyAssignmentChanged(Pawn pawn)
        {
            if (!byPawn.TryGetValue(pawn, out MechanoidMechanitorScheduledRechargeRecord record)) return;
            if (GenTicks.TicksAbs < record.ValidUntil
                && MechanoidMechanitorScheduledRechargeUtility.TryGetCurrentRestPeriod(
                    pawn, out MechanoidMechanitorRestPeriod period))
            {
                // 当前休息没有中断时，延长或缩短边界沿用已达标事实，不制造新的补电机会。
                // 重新归属当前段也覆盖全天休息改成部分休息的情况。
                record.PeriodMask = period.HourMask;
                record.CompletedAt = GenTicks.TicksAbs;
                record.ValidUntil = period.EndTicksAbs;
                return;
            }
            byPawn.Remove(pawn);
            records.Remove(record);
        }

        /// <summary>生成失败回滚时移除该对象的补电记录，不影响正常死亡或离图记录。</summary>
        internal void RemoveFailedGeneratedPawn(Pawn pawn)
        {
            byPawn.Remove(pawn);
            records?.RemoveAll(record => ReferenceEquals(record?.Pawn, pawn));
        }

        public override void ExposeData()
        {
            if (Scribe.mode == LoadSaveMode.Saving) RemoveDiscardedRecords();
            Scribe_Collections.Look(ref records, "completedRestRecharges", LookMode.Deep);
            if (Scribe.mode != LoadSaveMode.PostLoadInit) return;
            CurrentGameComponentCache<GameComponent_MechanoidMechanitorScheduledRecharge>.Invalidate();
            records ??= new List<MechanoidMechanitorScheduledRechargeRecord>();
            byPawn.Clear();
            for (int i = records.Count - 1; i >= 0; i--)
            {
                MechanoidMechanitorScheduledRechargeRecord? record = records[i];
                Pawn? pawn = record?.Pawn;
                if (pawn == null || pawn.Discarded || record!.CompletedAt < 0
                    || record.ValidUntil <= record.CompletedAt
                    || record.PeriodMask <= 0 || (record.PeriodMask & ~0xFFFFFF) != 0
                    || float.IsNaN(record.ReachedEnergy) || float.IsInfinity(record.ReachedEnergy)
                    || byPawn.ContainsKey(pawn))
                {
                    records.RemoveAt(i);
                    continue;
                }
                byPawn.Add(pawn, record);
            }
        }

        private void RemoveDiscardedRecords()
        {
            for (int i = records.Count - 1; i >= 0; i--)
            {
                Pawn? pawn = records[i]?.Pawn;
                if (pawn != null && !pawn.Discarded) continue;
                if (pawn != null) byPawn.Remove(pawn);
                records.RemoveAt(i);
            }
        }
    }

    public sealed class MechanoidMechanitorScheduledRechargeRecord : IExposable
    {
        internal Pawn? Pawn;
        internal int PeriodMask;
        internal long CompletedAt = -1;
        internal long ValidUntil = -1;
        internal float ReachedEnergy;

        public void ExposeData()
        {
            Scribe_References.Look(ref Pawn, "pawn", saveDestroyedThings: true);
            Scribe_Values.Look(ref PeriodMask, "periodMask");
            Scribe_Values.Look(ref CompletedAt, "completedAt", -1L);
            Scribe_Values.Look(ref ValidUntil, "validUntil", -1L);
            Scribe_Values.Look(ref ReachedEnergy, "reachedEnergy");
        }
    }
}
