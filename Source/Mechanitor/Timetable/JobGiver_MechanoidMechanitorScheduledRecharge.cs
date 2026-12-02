using RimWorld;
using Verse;
using Verse.AI;

namespace MAP_MechanoidMechanitor
{
    /// <summary>
    /// 作息 Sleep 时段的主动补电 JobGiver（三层架构中 C 层的“Recharge 执行入口”）。
    ///
    /// 只决定“为什么现在应该充电”，实际 Job 仍复用原版 MechCharge +
    /// JobGiver_GetEnergy_Charger 的寻站/预约/JobDriver 逻辑，不复制第二套充电实现。
    ///
    /// 重要：本节点位于普通 ThinkNode_Priority 之内。原版 ThinkNode_Priority 按 subNodes
    /// 顺序直接调用 TryIssueJobPackage，进而调用 TryGiveJob，不会先调用 GetPriority()。
    /// GetPriority 与 TryGiveJob 分别使用同一资格判断；实际发任务时再检查补电记录。
    /// 同层实际顺序由 XML 决定（ScheduledRecharge 位于 ConditionalRecharging 之前），
    /// ScheduledPriority 仅为常规占位，不表示比工作更高的优先级。
    /// </summary>
    public sealed class JobGiver_MechanoidMechanitorScheduledRecharge : ThinkNode_JobGiver
    {
        // 常规占位优先级，仅用于 GetPriority 返回；同层行为顺序由 XML 决定，与数值无关。
        private const float ScheduledPriority = 9.6f;

        public override float GetPriority(Pawn pawn)
        {
            return MechanoidMechanitorScheduledRechargeUtility.CanUseScheduledRecharge(pawn)
                && MechanoidMechanitorTimetableUtility.IsSleepTime(pawn) ? ScheduledPriority : 0f;
        }

        protected override Job? TryGiveJob(Pawn pawn)
        {
            if (!MechanoidMechanitorScheduledRechargeUtility.TryEvaluate(pawn, out bool shouldRecharge, out float upperLimit))
            {
                return null;
            }

            // 本段达标后只按下限重新出发；已经开始的作息充电仍需持续到上限。
            Need_MechEnergy energyNeed = pawn.needs.energy!;
            bool continuing = MechanoidMechanitorTimetableUtility.IsExecutingManagedScheduledRecharge(pawn)
                && energyNeed.CurLevel < upperLimit;
            if (!shouldRecharge && !continuing)
            {
                return null;
            }

            Building_MechCharger closestCharger =
                JobGiver_GetEnergy_Charger.GetClosestCharger(pawn, pawn, forced: false);
            if (closestCharger == null)
            {
                return null;
            }

            Job job = JobMaker.MakeJob(JobDefOf.MechCharge, closestCharger);
            // 短到期 + 允许 override：周期性触发 Pawn_JobTracker.CheckForJobOverride，
            // 让 Sleep 结束/出现工作时能重新评估，而不是每 Tick 重启 Job。
            job.expiryInterval = 60;
            job.checkOverrideOnExpire = true;
            job.overrideFacing = Rot4.South;
            return job;
        }
    }
}
