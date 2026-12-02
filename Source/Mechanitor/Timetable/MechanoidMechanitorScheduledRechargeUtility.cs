using HarmonyLib;
using RimWorld;
using Verse;

namespace MAP_MechanoidMechanitor
{
    /// <summary>当前连续休息段的小时分布及实际起止时刻；跨午夜不分段。</summary>
    internal readonly struct MechanoidMechanitorRestPeriod
    {
        internal readonly int HourMask;
        internal readonly long StartTicksAbs;
        internal readonly long EndTicksAbs;

        internal MechanoidMechanitorRestPeriod(int hourMask, long startTicksAbs, long endTicksAbs)
        {
            HourMask = hourMask;
            StartTicksAbs = startTicksAbs;
            EndTicksAbs = endTicksAbs;
        }
    }

    internal static class MechanoidMechanitorScheduledRechargeUtility
    {
        internal static bool CanUseScheduledRecharge(Pawn pawn) =>
            pawn?.needs?.energy != null && !pawn.Dead && !pawn.Destroyed
            && MechanoidMechanitorCapabilityUtility.HasCapability(pawn, MechanoidMechanitorCapability.ManagedSchedule)
            && !(MechanoidMechanitorSelfWorkModeUtility.TryGetCurrentMode(pawn, out MechWorkModeDef? mode)
                && (MechanoidMechanitorSelfWorkModeUtility.IsRechargeMode(mode)
                    || MechanoidMechanitorSelfWorkModeUtility.IsSelfShutdownMode(mode)));

        /// <summary>充电站与整备台共用的自动入站判定；已达标后恢复普通下限。</summary>
        internal static bool TryEvaluate(Pawn pawn, out bool shouldRecharge, out float upperLimit)
        {
            shouldRecharge = false;
            upperLimit = 0f;
            if (!CanUseScheduledRecharge(pawn)
                || !MechanoidMechanitorTimetableUtility.IsSleepTime(pawn)
                || !MechanoidMechanitorRechargeUtility.TryGetRechargeThresholds(pawn, out FloatRange thresholds,
                    out AutonomousMechAuthorizationRecord? record)
                || !TryGetRestPeriod(pawn, out MechanoidMechanitorRestPeriod period)) return false;

            Need_MechEnergy energy = pawn.needs.energy;
            upperLimit = MechanoidMechanitorRechargeUtility.GetStopRechargeEnergy(pawn, thresholds);
            GameComponent_MechanoidMechanitorScheduledRecharge? state =
                GameComponent_MechanoidMechanitorScheduledRecharge.Current;
            if (energy.CurLevel >= upperLimit)
            {
                // 初次评估时已经达标，也算本段补电完成。
                state?.MarkCompleted(pawn, period, upperLimit);
                return true;
            }
            shouldRecharge = state?.HasCompleted(pawn, period, upperLimit) != true
                || energy.CurLevel + 0.1f < Patch_JobGiver_GetEnergy_GetMinAutorechargeThreshold
                    .GetThresholdDuringScheduledRecharge(pawn, record!);
            return true;
        }

        /// <summary>在实际结束充电或整备台越过上限时记录，避免下次思考前掉电而漏记。</summary>
        internal static void NotifyReachedUpperLimit(Pawn? pawn)
        {
            // 创建机体时已经可以补齐作息，但原版尚未创建健康追踪器。
            if (Scribe.mode != LoadSaveMode.Inactive || pawn == null || pawn.Destroyed || pawn.Discarded
                || pawn.health == null || pawn.health.Dead
                || pawn.needs?.energy is not Need_MechEnergy energy
                || !MechanoidMechanitorCapabilityUtility.HasCapability(
                    pawn, MechanoidMechanitorCapability.ManagedSchedule)) return;
            float upperLimit = MechanoidMechanitorRechargeUtility.GetStopRechargeEnergy(pawn);
            if (energy.CurLevel < upperLimit
                || !TryGetCurrentRestPeriod(pawn, out MechanoidMechanitorRestPeriod period)) return;
            GameComponent_MechanoidMechanitorScheduledRecharge.Current?.MarkCompleted(pawn, period, upperLimit);
        }

        internal static void NotifyEnergyGained(Pawn pawn, float previousEnergy)
        {
            // 每次加电只比较阈值；仅首次越过上限才读取整张作息表。
            float upperLimit = MechanoidMechanitorRechargeUtility.GetStopRechargeEnergy(pawn);
            if (previousEnergy < upperLimit && pawn.needs.energy.CurLevel >= upperLimit)
                NotifyReachedUpperLimit(pawn);
        }

        internal static bool TryGetCurrentRestPeriod(Pawn pawn, out MechanoidMechanitorRestPeriod period)
        {
            period = default;
            return MechanoidMechanitorTimetableUtility.IsSleepTime(pawn) && TryGetRestPeriod(pawn, out period);
        }

        private static bool TryGetRestPeriod(Pawn pawn, out MechanoidMechanitorRestPeriod period)
        {
            period = default;
            if (pawn.timetable?.times == null || pawn.timetable.times.Count != 24) return false;

            // 只认原版休息格，不能把工作模式 Recharge 或其他自定义作息算进来。
            int sleepMask = 0;
            for (int hour = 0; hour < 24; hour++)
                if (pawn.timetable.GetAssignment(hour) == TimeAssignmentDefOf.Sleep)
                    sleepMask |= 1 << hour;
            int dayTick = GenLocalDate.DayTick(pawn);
            int currentHour = dayTick / GenDate.TicksPerHour;
            if ((sleepMask & (1 << currentHour)) == 0) return false;
            if (sleepMask == 0xFFFFFF)
            {
                // 全天休息没有自然分界，达标记录不会在午夜或次日自动失效。
                period = new MechanoidMechanitorRestPeriod(sleepMask, long.MinValue, long.MaxValue);
                return true;
            }

            int mask = 1 << currentHour;
            int precedingHours = 0;
            for (int offset = 1; offset < 24; offset++)
            {
                int hour = (currentHour - offset + 24) % 24;
                if ((sleepMask & (1 << hour)) == 0) break;
                precedingHours++;
                mask |= 1 << hour;
            }
            int followingHours = 0;
            for (int offset = 1; offset < 24 - precedingHours; offset++)
            {
                int hour = (currentHour + offset) % 24;
                if ((sleepMask & (1 << hour)) == 0) break;
                followingHours++;
                mask |= 1 << hour;
            }
            long hourStart = (long)GenTicks.TicksAbs - dayTick % GenDate.TicksPerHour;
            period = new MechanoidMechanitorRestPeriod(mask,
                hourStart - (long)precedingHours * GenDate.TicksPerHour,
                hourStart + (long)(followingHours + 1) * GenDate.TicksPerHour);
            return true;
        }
    }

    [HarmonyPatch(typeof(Building_MechCharger), nameof(Building_MechCharger.StopCharging))]
    internal static class MechanoidMechanitorScheduledRechargeFinishedPatch
    {
        private static void Prefix(Building_MechCharger __instance) =>
            MechanoidMechanitorScheduledRechargeUtility.NotifyReachedUpperLimit(__instance.CurrentlyChargingMech);
    }

    [HarmonyPatch(typeof(Pawn_TimetableTracker), nameof(Pawn_TimetableTracker.SetAssignment))]
    internal static class MechanoidMechanitorRestAssignmentChangedPatch
    {
        private static void Prefix(Pawn_TimetableTracker __instance, int __0, out bool __state) =>
            __state = __instance.GetAssignment(__0) == TimeAssignmentDefOf.Sleep;

        private static void Postfix(Pawn_TimetableTracker __instance, int __0, bool __state)
        {
            if (Scribe.mode != LoadSaveMode.Inactive
                || (__instance.GetAssignment(__0) == TimeAssignmentDefOf.Sleep) == __state) return;
            Pawn? pawn = MechanoidMechanitorTimetablePatches.PawnFieldRef(__instance);
            if (pawn?.health != null)
            {
                GameComponent_MechanoidMechanitorScheduledRecharge.Current?.NotifyAssignmentChanged(pawn);
                MechanoidMechanitorScheduledRechargeUtility.NotifyReachedUpperLimit(pawn);
            }
        }
    }
}
