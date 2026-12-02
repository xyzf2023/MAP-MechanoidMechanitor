using System;
using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace MAP_MechanoidMechanitor
{
    public sealed class FloatMenuOptionProvider_MindMappingAutonomousDirectiveCore : FloatMenuOptionProvider
    {
        protected override bool Drafted => true;
        protected override bool Undrafted => true;
        protected override bool Multiselect => false;
        protected override bool MechanoidCanDo => true;

        protected override bool AppliesInt(FloatMenuContext context)
            => context.FirstSelectedPawn != null;

        public override IEnumerable<FloatMenuOption> GetOptionsFor(
            Thing clickedThing,
            FloatMenuContext context)
        {
            if (clickedThing == null)
            {
                yield break;
            }

            CompMindMappingAutonomousDirectiveCore? core =
                clickedThing.TryGetComp<CompMindMappingAutonomousDirectiveCore>();
            Pawn pawn = context.FirstSelectedPawn;
            if (core == null || pawn == null || !pawn.RaceProps.IsMechanoid)
            {
                yield break;
            }

            if (core.IsBlank)
            {
                if (!MindMappingUtility.HasMappedPersonality(pawn))
                {
                    yield break;
                }

                string exportLabel = "MAP_MindMapping.Command.Export".Translate();
                yield return MechInitialSkillUtility.GetResetProfile(pawn) == null
                    ? new FloatMenuOption(exportLabel + ": " + MindMappingUtility.MissingExportProfileKey.Translate(), null)
                    : MakeOption(pawn, clickedThing, exportLabel, MAPMechanitor_JobDefOf.MAP_ExportMindData);

                string copyLabel = "MAP_MindMapping.Command.Copy".Translate();
                if (MindMappingUtility.HasCopyCooldown(pawn))
                {
                    yield return new FloatMenuOption(
                        copyLabel + ": " + "MAP_MindMapping.Reason.CopyCooldown".Translate(),
                        null);
                }
                else
                {
                    yield return MakeOption(
                        pawn,
                        clickedThing,
                        copyLabel,
                        MAPMechanitor_JobDefOf.MAP_CopyMindData);
                }

                yield break;
            }

            if (MechanoidMechanitorRoleUtility.IsMechanoidMechanitor(pawn))
            {
                if (!MindMappingUtility.HasMappedPersonality(pawn))
                {
                    yield return MakeOption(
                        pawn,
                        clickedThing,
                        "MAP_MindMapping.Command.Import".Translate(),
                        MAPMechanitor_JobDefOf.MAP_ImportMindData);
                }

                yield break;
            }

            if (MechanoidMechanitorRoleUtility.CanBecomeAcquiredMechanoidMechanitor(pawn))
            {
                yield return MakeOption(
                    pawn,
                    clickedThing,
                    clickedThing.LabelCap,
                    MAPMechanitor_JobDefOf.MAP_AscendWithMindData);
            }
        }

        private static FloatMenuOption MakeOption(
            Pawn pawn,
            Thing core,
            string label,
            JobDef jobDef)
        {
            if (!pawn.CanReach(core, PathEndMode.Touch, Danger.Deadly))
            {
                return new FloatMenuOption(
                    label + ": " + "NoPath".Translate().CapitalizeFirst(),
                    null);
            }

            if (!pawn.CanReserve(core))
            {
                return new FloatMenuOption(
                    label + ": " + "Reserved".Translate().CapitalizeFirst(),
                    null);
            }

            Action action = () =>
            {
                core.SetForbidden(false, false);
                pawn.jobs.TryTakeOrderedJob(
                    JobMaker.MakeJob(jobDef, core),
                    JobTag.Misc);
            };
            return FloatMenuUtility.DecoratePrioritizedTask(
                new FloatMenuOption(label, action),
                pawn,
                core,
                reservedText: "Reserved");
        }
    }

    public sealed class JobDriver_UseMindMappingAutonomousDirectiveCore : JobDriver
    {
        private const int WorkTicks = 600;

        private bool exportConfirmed;

        [Unsaved(false)]
        private bool confirmationWindowOpen;

        private Thing Core => TargetThingA;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            return pawn.Reserve(
                job.GetTarget(TargetIndex.A),
                job,
                1,
                -1,
                null,
                errorOnFailed);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref exportConfirmed, "exportConfirmed", false);
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            AddFailCondition(() => !MindMappingUtility.CanPerform(pawn, Core, job.def));
            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);

            if (job.def == MAPMechanitor_JobDefOf.MAP_ExportMindData)
            {
                Toil confirmation = new Toil
                {
                    defaultCompleteMode = ToilCompleteMode.Never
                };
                confirmation.tickAction = () => TickExportConfirmation(confirmation.actor);
                yield return confirmation;
            }

            Toil wait = Toils_General.Wait(WorkTicks, TargetIndex.A);
            wait.WithProgressBarToilDelay(TargetIndex.A);
            yield return wait;
            yield return Toils_General.Do(ApplyOperation);
        }

        private void TickExportConfirmation(Pawn actor)
        {
            if (exportConfirmed)
            {
                actor.jobs.curDriver.ReadyForNextToil();
                return;
            }

            if (confirmationWindowOpen)
            {
                return;
            }

            confirmationWindowOpen = true;
            Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
                "MAP_MindMapping.Export.Confirm".Translate(),
                confirmedAct: () =>
                {
                    confirmationWindowOpen = false;
                    exportConfirmed = true;
                },
                cancelAct: () =>
                {
                    confirmationWindowOpen = false;
                    if (actor.jobs?.curDriver == this)
                    {
                        actor.jobs.EndCurrentJob(JobCondition.InterruptForced);
                    }
                },
                destructive: true));
        }

        private void ApplyOperation()
        {
            if (!MindMappingUtility.CanPerform(pawn, Core, job.def))
            {
                Messages.Message(
                    "MAP_MindMapping.Message.Invalidated".Translate(),
                    pawn,
                    MessageTypeDefOf.RejectInput);
                return;
            }

            CompMindMappingAutonomousDirectiveCore core =
                Core.TryGetComp<CompMindMappingAutonomousDirectiveCore>();
            AcceptanceReport result;
            if (job.def == MAPMechanitor_JobDefOf.MAP_AscendWithMindData)
            {
                result = MindMappingUtility.TryAscend(pawn, core);
                if (result)
                {
                    Core.Destroy(DestroyMode.Vanish);
                }
            }
            else if (job.def == MAPMechanitor_JobDefOf.MAP_ImportMindData)
            {
                result = MindMappingUtility.TryImport(pawn, core);
            }
            else if (job.def == MAPMechanitor_JobDefOf.MAP_ExportMindData)
            {
                result = exportConfirmed ? MindMappingUtility.TryExport(pawn, core) : AcceptanceReport.WasRejected;
            }
            else
            {
                result = MindMappingUtility.TryCopy(pawn, core);
            }

            Messages.Message(
                result.Accepted
                    ? "MAP_MindMapping.Message.Success".Translate().ToString()
                    : result.Reason ?? "MAP_MindMapping.Message.Invalidated".Translate().ToString(),
                pawn,
                result.Accepted ? MessageTypeDefOf.PositiveEvent : MessageTypeDefOf.RejectInput);
        }
    }

    internal static class MindMappingUtility
    {
        internal const string MissingExportProfileKey = "MAP_MindMapping.Reason.MissingExportProfile";

        public static bool HasMappedPersonality(Pawn? pawn)
        {
            return GameComponent_MechanoidMechanitorRegistry.TryGetMechanitorRecord(
                    pawn,
                    out MechanoidMechanitorRecord? record)
                && record?.HasMappedPersonality == true;
        }

        public static bool HasCopyCooldown(Pawn? pawn)
        {
            return pawn?.health?.hediffSet != null
                && pawn.health.hediffSet.HasHediff(MAPMechanitor_HediffDefOf.MAP_MindMappingLoad);
        }

        public static bool CanPerform(Pawn? pawn, Thing? coreThing, JobDef? operation)
        {
            if (pawn == null
                || coreThing == null
                || coreThing.Destroyed
                || !coreThing.Spawned
                || !pawn.RaceProps.IsMechanoid)
            {
                return false;
            }

            CompMindMappingAutonomousDirectiveCore? core =
                coreThing.TryGetComp<CompMindMappingAutonomousDirectiveCore>();
            if (core == null)
            {
                return false;
            }

            if (operation == MAPMechanitor_JobDefOf.MAP_AscendWithMindData)
            {
                return !core.IsBlank
                    && MechanoidMechanitorRoleUtility.CanBecomeAcquiredMechanoidMechanitor(pawn);
            }

            if (operation == MAPMechanitor_JobDefOf.MAP_ImportMindData)
            {
                return !core.IsBlank
                    && MechanoidMechanitorRoleUtility.IsMechanoidMechanitor(pawn)
                    && !HasMappedPersonality(pawn);
            }

            if (operation == MAPMechanitor_JobDefOf.MAP_ExportMindData)
            {
                return core.IsBlank && HasMappedPersonality(pawn);
            }

            if (operation == MAPMechanitor_JobDefOf.MAP_CopyMindData)
            {
                return core.IsBlank && HasMappedPersonality(pawn) && !HasCopyCooldown(pawn);
            }

            return false;
        }

        public static bool TryAscend(
            Pawn pawn,
            CompMindMappingAutonomousDirectiveCore core)
        {
            MindMappingData? data = core.Data;
            if (data == null
                || !MechanoidMechanitorRoleUtility.PromoteToAcquiredMechanoidMechanitor(pawn))
            {
                return false;
            }

            if (!TryApplyMappedPersonality(pawn, data))
            {
                return false;
            }

            // 后续 Destroy 的通知即使异常，也不能让已应用的数据再次用于另一个 Pawn。
            core.Clear();
            return true;
        }

        public static bool TryImport(
            Pawn pawn,
            CompMindMappingAutonomousDirectiveCore core)
        {
            MindMappingData? data = core.Data;
            if (data == null || !TryApplyMappedPersonality(pawn, data))
            {
                return false;
            }

            core.Clear();
            return true;
        }

        private static bool TryApplyMappedPersonality(Pawn pawn, MindMappingData data)
        {
            // 先取得本次提交的权威记录，应用成功后不再做一次可能失败的记录查询。
            if (!GameComponent_MechanoidMechanitorRegistry.TryGetMechanitorRecord(
                    pawn, out MechanoidMechanitorRecord? record)
                || record == null || record.HasMappedPersonality
                || !data.TryApplyTo(pawn))
            {
                return false;
            }

            record.HasMappedPersonality = true;
            return true;
        }

        public static AcceptanceReport TryExport(
            Pawn pawn,
            CompMindMappingAutonomousDirectiveCore core)
        {
            if (!core.IsBlank
                || !GameComponent_MechanoidMechanitorRegistry.TryGetMechanitorRecord(pawn, out var record)
                || record == null || !record.HasMappedPersonality)
            {
                return AcceptanceReport.WasRejected;
            }

            MechInitialSkillProfile? profile = MechInitialSkillUtility.GetResetProfile(pawn);
            if (profile == null)
                return MissingExportProfileKey.Translate();

            MindMappingData data;
            Action? rollback = null;
            try
            {
                data = MindMappingData.Capture(pawn);
                rollback = MindMappingData.CapturePersonalityRollback(pawn);
                MindMappingData.ResetToConfiguredBaseline(pawn, profile);
            }
            catch (Exception exception)
            {
                Log.Error($"[MAP-机械族机械师] {pawn.ThingID} 心智人格导出失败：{exception}");
                try
                {
                    rollback?.Invoke();
                }
                catch (Exception rollbackException)
                {
                    Log.Error($"[MAP-机械族机械师] {pawn.ThingID} 导出失败后恢复人格时发生异常：{rollbackException}");
                    return "MAP_MindMapping.Message.ExportRollbackFailed".Translate();
                }
                return "MAP_MindMapping.Message.ExportFailed".Translate();
            }

            // 重置成功后只写入核心数据和已取得的记录，两步都不触发外部回调。
            core.Store(data);
            record.HasMappedPersonality = false;
            return AcceptanceReport.WasAccepted;
        }

        public static bool TryCopy(
            Pawn pawn,
            CompMindMappingAutonomousDirectiveCore core)
        {
            if (!core.IsBlank || HasCopyCooldown(pawn))
            {
                return false;
            }

            core.Store(MindMappingData.Capture(pawn));
            pawn.health.AddHediff(MAPMechanitor_HediffDefOf.MAP_MindMappingLoad);
            return true;
        }
    }
}
