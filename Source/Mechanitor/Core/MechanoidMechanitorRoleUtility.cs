using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace MAP_MechanoidMechanitor
{
    public static class MechanoidMechanitorRoleUtility
    {
        public const int AcquiredBaseExtraBandwidth = 20;
        public const int AcquiredExtraControlGroups = 5;
        public const int AcquiredMaxIntrinsicBandwidth = 500;

        private const string AcquiredIdentityDefName = "MAP_AcquiredMechanoidMechanitor";

        // 仅用于旧存档迁移：这些类别原本已开放，不重新启用玩家关闭的工作。
        private static readonly HashSet<string> legacyRoleWorkTypeDefNames = new HashSet<string>
        {
            "Firefighter",
            "Patient",
            "Doctor",
            "PatientBedRest",
            "BasicWorker",
            "Cooking",
            "Hunting",
            "Construction",
            "Growing",
            "Mining",
            "PlantCutting",
            "Smithing",
            "Tailoring",
            "Art",
            "Crafting",
            "Hauling",
            "Cleaning",
            "Research",
            "DarkStudy",
            "Fishing"
        };

        private static HediffDef? acquiredIdentityDef;
        private static List<WorkTypeDef>? cachedRoleWorkTypes;
        private static int cachedRoleWorkTypeDefCount = -1;

        public static bool HasNativeMechanitorMarker(Pawn? pawn)
        {
            return pawn?.GetComp<CompNativeMechanoidMechanitor>() != null;
        }

        internal static MechanoidMechanitorRecord? RegisterNativeSource(Pawn pawn)
        {
            MechanoidMechanitorRecord? record =
                GameComponent_MechanoidMechanitorRegistry.GetOrCreateRecordForNativeSource(pawn);
            if (record == null)
                return null;
            MechanoidMechanitorWorkAuthorizationUtility.GrantAndEnsureInfrastructure(pawn);
            GameComponent_MechanoidMechanitorRegistry.QueuePostSpawnInitialization(pawn);
            return record;
        }

        public static bool HasAcquiredMechanitorHediff(Pawn? pawn)
        {
            HediffDef? def = GetAcquiredIdentityDef();
            return pawn?.health?.hediffSet != null
                && def != null
                && pawn.health.hediffSet.HasHediff(def);
        }

        public static bool IsNativeMechanoidMechanitor(Pawn? pawn)
        {
            return GameComponent_MechanoidMechanitorRegistry.TryGetNativeMechanitorRecord(
                pawn,
                out _);
        }

        public static bool IsAcquiredMechanoidMechanitor(Pawn? pawn)
        {
            return GameComponent_MechanoidMechanitorRegistry.TryGetAcquiredMechanitorRecord(
                pawn,
                out _);
        }

        public static bool IsMechanoidMechanitor(Pawn? pawn)
        {
            return GameComponent_MechanoidMechanitorRegistry.TryGetMechanitorRecord(
                pawn,
                out _);
        }

        public static bool IsMechanicalConsciousnessHost(Pawn? pawn)
        {
            return GameComponent_MechanoidMechanitorRegistry
                .IsMechanicalConsciousnessHost(pawn);
        }

        public static bool CanBecomeAcquiredMechanoidMechanitor(Pawn? pawn)
        {
            if (!GameComponent_MechanoidMechanitorRegistry.IsPawnAliveAndInitialized(pawn))
            {
                return false;
            }

            if (!ModsConfig.BiotechActive || !pawn!.RaceProps.IsMechanoid)
            {
                return false;
            }

            if (pawn.health?.hediffSet == null
                || HasNativeMechanitorMarker(pawn)
                || IsMechanoidMechanitor(pawn))
            {
                return false;
            }

            if (Current.Game?.GetComponent<GameComponent_MechanoidMechanitorRegistry>() == null)
            {
                return false;
            }

            return pawn.Faction == null || pawn.Faction.IsPlayerSafe();
        }

        public static bool PromoteToAcquiredMechanoidMechanitor(Pawn pawn)
        {
            if (pawn == null)
            {
                return false;
            }

            if (IsNativeMechanoidMechanitor(pawn))
            {
                GameComponent_MechanoidMechanitorRegistry.EnsureNativeMechanitorRecord(pawn);
                EnsureRoleState(pawn);
                return true;
            }

            if (IsAcquiredMechanoidMechanitor(pawn))
            {
                return GameComponent_MechanoidMechanitorRegistry
                    .GrantAcquiredMechanitorIdentity(pawn);
            }

            if (!CanBecomeAcquiredMechanoidMechanitor(pawn))
            {
                return false;
            }

            Pawn? previousOverseer = pawn.GetOverseer();
            RemoveExternalOverseerForPromotion(pawn, previousOverseer);

            try
            {
                if (!GameComponent_MechanoidMechanitorRegistry
                        .GrantAcquiredMechanitorIdentity(pawn))
                {
                    RestoreExternalOverseerAfterFailedPromotion(pawn, previousOverseer);
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                if (!IsAcquiredMechanoidMechanitor(pawn))
                {
                    RestoreExternalOverseerAfterFailedPromotion(pawn, previousOverseer);
                }

                Log.Error(
                    $"[MAP-机械族机械师] PromoteToAcquiredMechanoidMechanitor 对 {pawn} 失败：{ex}");
                return false;
            }
        }

        public static void EnsureRoleState(Pawn? pawn)
        {
            if (pawn == null || !IsMechanoidMechanitor(pawn))
            {
                return;
            }

            if (pawn.Faction == null)
            {
                pawn.SetFactionDirect(Faction.OfPlayer);
            }

            pawn.relations ??= new Pawn_RelationsTracker(pawn);
            MAPMechanitorNodeLifecycleUtility.EnsureBasicTrackers(pawn);
            pawn.equipment ??= new Pawn_EquipmentTracker(pawn);
            pawn.interactions ??= new Pawn_InteractionsTracker(pawn);
            pawn.guest ??= new Pawn_GuestTracker(pawn);
            pawn.genes ??= new Pawn_GeneTracker(pawn);
            EnsureSkillInfrastructure(pawn);

            if (pawn.story!.bodyType == null)
            {
                pawn.story.bodyType =
                    CompNativeMechanoidMechanitor.GetProps(pawn)?.bodyType ?? BodyTypeDefOf.Male;
            }

            // 未入图的隐者也可能首次升格，必须先完成种族初始技能，再执行只补足的升格配置。
            CompCommanderSkills? initialSkills = pawn.GetComp<CompCommanderSkills>();
            if (initialSkills != null && !initialSkills.EnsureInitialSkillsOnce())
                throw new InvalidOperationException("[MAP-机械族机械师] 角色初始化时的种族技能配置失败。");
            EnsureAcquiredSkillProfile(pawn);
            EnsureNativeInitialPassionPolicy(pawn, initialSkills);
            EnsureWorkSettings(pawn);

            PawnComponentsUtility.AddAndRemoveDynamicComponents(
                pawn,
                actAsIfSpawned: true);
            MechanoidMechanitorRecreationUtility.EnsureReadingTracker(pawn);
            MAPMechanitorInitializationUtility.FinalizeNow(pawn);
            ColonistLikeSocialTrackerUtility.EnsureTrackers(pawn);
            MechanoidMechanitorIdeologyAdaptationUtility.EnsureIdeologyState(pawn);

            // 接入原版 Pawn_TimetableTracker：仅对机械族机械师补齐，
            // 普通机械族 / 人类殖民者不受影响。
            EnsureTimetableState(pawn);

            if (Scribe.mode == LoadSaveMode.Inactive
                && !MechanoidMechanitorPostLoadSafetyCoordinator.ShouldDeferPositiveRestore)
            {
                MechanoidMechanitorSelfWorkModeUtility.SyncSelfWorkModeEffects(pawn);
            }
        }

        /// <summary>
        /// 机械族机械师生命周期入口：补齐原版 Pawn_TimetableTracker。
        /// 仅对正式机械族机械师生效（确保历史行为不变），
        /// 真实数据修复逻辑已抽离到 ColonistLikeMechTimetableUtility.EnsureTimetableState，
        /// 非机械师机械族由 CompColonistLikeTimetableUser 直接调用该共享 Utility。
        /// 完全幂等：已有合法 24 格时不做任何修改，绝不覆盖玩家已设置的作息。
        /// </summary>
        public static void EnsureTimetableState(Pawn? pawn)
        {
            if (pawn == null || !IsMechanoidMechanitor(pawn))
            {
                return;
            }

            ColonistLikeMechTimetableUtility.EnsureTimetableState(pawn);
        }

        public static bool UsesVanillaControlPath(Pawn? pawn)
        {
            if (IsAcquiredMechanoidMechanitor(pawn))
            {
                return true;
            }

            if (CompMAPMechanitorNode.TryGetNodeComp(
                    pawn,
                    out CompMAPMechanitorNode? comp)
                && comp?.NodeProps != null)
            {
                return comp.NodeProps.controlBackend == MAPMechanitorControlBackend.Vanilla;
            }

            return IsMechanoidMechanitor(pawn) || HasNativeMechanitorMarker(pawn);
        }

        public static bool RequiresExternalOverseer(Pawn? pawn)
        {
            if (AutonomousMechUtility.IsAutonomousMech(pawn))
            {
                return false;
            }

            return MAPMechanitorNodeUtility.HasNode(pawn);
        }

        public static int GetExtraMechBandwidth(Pawn? pawn)
        {
            if (GameComponent_MechanoidMechanitorRegistry.TryGetMechanitorRecord(
                    pawn,
                    out MechanoidMechanitorRecord? record)
                && record != null
                && record.Pawn != null)
            {
                return GetBaseIntrinsicBandwidth(record.Pawn, record) + record.ChipBandwidthBonus;
            }

            if (CompMAPMechanitorNode.TryGetNodeComp(
                    pawn,
                    out CompMAPMechanitorNode? nodeComp)
                && nodeComp != null)
            {
                return nodeComp.CurrentIntrinsicBandwidth;
            }

            if (CompNativeMechanoidMechanitor.GetProps(pawn) is { } nativeProps)
            {
                return nativeProps.extraMechBandwidth;
            }

            return 0;
        }

        public static int GetExtraMechControlGroups(Pawn? pawn)
        {
            if (IsAcquiredMechanoidMechanitor(pawn))
            {
                return AcquiredExtraControlGroups;
            }

            if (CompMAPMechanitorNode.TryGetNodeComp(
                    pawn,
                    out CompMAPMechanitorNode? nativeComp)
                && nativeComp?.NodeProps != null)
            {
                return nativeComp.NodeProps.extraMechControlGroups;
            }

            if (CompNativeMechanoidMechanitor.GetProps(pawn) is { } nativeProps)
            {
                return nativeProps.extraMechControlGroups;
            }

            return 0;
        }

        public static bool AllowsBossChipBandwidthUpgrade(Pawn? pawn)
        {
            if (IsAcquiredMechanoidMechanitor(pawn))
            {
                return true;
            }

            if (CompMAPMechanitorNode.TryGetNodeComp(
                    pawn,
                    out CompMAPMechanitorNode? nativeComp)
                && nativeComp?.NodeProps != null)
            {
                return nativeComp.NodeProps.allowBossChipBandwidthUpgrade
                    && nativeComp.NodeProps.maxIntrinsicBandwidth > 0;
            }

            if (CompNativeMechanoidMechanitor.GetProps(pawn) is { } nativeProps)
            {
                return nativeProps.allowBossChipBandwidthUpgrade
                    && nativeProps.maxIntrinsicBandwidth > 0;
            }

            return false;
        }

        public static int GetMaxIntrinsicBandwidth(Pawn? pawn)
        {
            if (IsAcquiredMechanoidMechanitor(pawn))
            {
                return AcquiredMaxIntrinsicBandwidth;
            }

            if (CompMAPMechanitorNode.TryGetNodeComp(
                    pawn,
                    out CompMAPMechanitorNode? nativeComp)
                && nativeComp != null)
            {
                return nativeComp.MaxIntrinsicBandwidth;
            }

            if (CompNativeMechanoidMechanitor.GetProps(pawn) is { } nativeProps)
            {
                return nativeProps.maxIntrinsicBandwidth;
            }

            return 0;
        }

        public static int GetRemainingIntrinsicBandwidth(Pawn? pawn)
        {
            if (!GameComponent_MechanoidMechanitorRegistry.TryGetMechanitorRecord(
                    pawn,
                    out MechanoidMechanitorRecord? record)
                || record == null
                || record.Pawn == null)
            {
                return 0;
            }

            int maxIntrinsic = GetMaxIntrinsicBandwidth(pawn);
            if (maxIntrinsic <= 0)
            {
                return 0;
            }

            int current = GetBaseIntrinsicBandwidth(record.Pawn, record) + record.ChipBandwidthBonus;
            return Math.Max(0, maxIntrinsic - current);
        }

        public static int AddChipBandwidth(Pawn? pawn, int requestedAmount)
        {
            if (requestedAmount <= 0
                || !AllowsBossChipBandwidthUpgrade(pawn)
                || !GameComponent_MechanoidMechanitorRegistry.TryGetMechanitorRecord(
                    pawn,
                    out MechanoidMechanitorRecord? record)
                || record == null)
            {
                return 0;
            }

            int actualAdded = Math.Min(requestedAmount, GetRemainingIntrinsicBandwidth(pawn));
            if (actualAdded <= 0)
            {
                return 0;
            }

            record.ChipBandwidthBonus += actualAdded;
            pawn?.mechanitor?.Notify_BandwidthChanged();
            return actualAdded;
        }

        public static bool AllowsHumanWeapons(Pawn? pawn) =>
            MechanoidMechanitorCapabilityUtility.HasCapability(
                pawn,
                MechanoidMechanitorCapability.HumanWeapons);

        public static bool AllowsColonistLikeFloatMenu(Pawn? pawn) =>
            MechanoidMechanitorCapabilityUtility.HasCapability(
                pawn,
                MechanoidMechanitorCapability.ColonistLikeFloatMenu);

        public static bool AllowsGravshipPilot(Pawn? pawn) =>
            MechanoidMechanitorCapabilityUtility.HasCapability(
                pawn,
                MechanoidMechanitorCapability.GravshipPilot);

        public static bool AllowsWorkTab(Pawn? pawn) =>
            MechanoidMechanitorCapabilityUtility.HasCapability(
                pawn,
                MechanoidMechanitorCapability.WorkTab);

        public static bool AllowsPsychicRituals(Pawn? pawn) =>
            MechanoidMechanitorCapabilityUtility.HasCapability(
                pawn,
                MechanoidMechanitorCapability.PsychicRituals);

        public static bool AllowsShuttlePilot(Pawn? pawn) =>
            MechanoidMechanitorCapabilityUtility.HasCapability(
                pawn,
                MechanoidMechanitorCapability.ShuttlePilot);

        public static bool AllowsIdeologyMembership(Pawn? pawn) =>
            MechanoidMechanitorCapabilityUtility.HasCapability(
                pawn,
                MechanoidMechanitorCapability.IdeologyMembership);

        public static bool AllowsIdeologyFullParticipation(Pawn? pawn) =>
            MechanoidMechanitorCapabilityUtility.HasCapability(
                pawn,
                MechanoidMechanitorCapability.IdeologyFullParticipation);

        public static bool IsRoleWorkType(WorkTypeDef? workType)
        {
            return MechWorkTypeAuthorizationUtility.IsGeneralWorkType(workType);
        }

        internal static bool IsLegacyRoleWorkType(WorkTypeDef workType) =>
            legacyRoleWorkTypeDefNames.Contains(workType.defName);

        public static List<WorkTypeDef> GetRoleWorkTypes()
        {
            List<WorkTypeDef> all = DefDatabase<WorkTypeDef>.AllDefsListForReading;
            if (cachedRoleWorkTypes == null || cachedRoleWorkTypeDefCount != all.Count)
            {
                cachedRoleWorkTypes = new List<WorkTypeDef>();
                for (int i = 0; i < all.Count; i++)
                {
                    WorkTypeDef def = all[i];
                    if (IsRoleWorkType(def))
                    {
                        cachedRoleWorkTypes.Add(def);
                    }
                }
                cachedRoleWorkTypeDefCount = all.Count;
            }

            return cachedRoleWorkTypes;
        }

        internal static HediffDef? GetAcquiredIdentityDef()
        {
            return acquiredIdentityDef ??=
                DefDatabase<HediffDef>.GetNamedSilentFail(AcquiredIdentityDefName);
        }

        private static void RemoveExternalOverseerForPromotion(
            Pawn pawn,
            Pawn? previousOverseer)
        {
            if (previousOverseer?.relations == null)
            {
                return;
            }

            List<Pawn>? controlledPawns = pawn.mechanitor?.ControlledPawns;
            if (controlledPawns != null
                && controlledPawns.Contains(previousOverseer))
            {
                return;
            }

            previousOverseer.relations.RemoveDirectRelation(
                PawnRelationDefOf.Overseer,
                pawn);
        }

        private static void RestoreExternalOverseerAfterFailedPromotion(
            Pawn pawn,
            Pawn? previousOverseer)
        {
            if (IsAcquiredMechanoidMechanitor(pawn)
                || previousOverseer == null
                || previousOverseer.Destroyed
                || previousOverseer.relations == null
                || pawn.GetOverseer() != null)
            {
                return;
            }

            if (previousOverseer.relations.DirectRelationExists(
                    PawnRelationDefOf.Overseer,
                    pawn))
            {
                return;
            }

            MAPOverseerAssignmentUtility.TryAssignActualOverseer(previousOverseer, pawn);
        }

        private static int GetBaseIntrinsicBandwidth(
            Pawn pawn,
            MechanoidMechanitorRecord record)
        {
            if (record.Origin == MechanoidMechanitorOrigin.Acquired)
            {
                return AcquiredBaseExtraBandwidth;
            }

            if (CompMAPMechanitorNode.TryGetNodeComp(pawn, out CompMAPMechanitorNode? nativeComp)
                && nativeComp != null)
            {
                return nativeComp.BaseExtraMechBandwidth;
            }

            if (CompNativeMechanoidMechanitor.GetProps(pawn) is { } nativeProps)
            {
                return nativeProps.extraMechBandwidth;
            }

            return 0;
        }

        private static void EnsureSkillInfrastructure(Pawn pawn)
        {
            pawn.story ??= new Pawn_StoryTracker(pawn);
            pawn.story.traits ??= new TraitSet(pawn);
            pawn.skills ??= new Pawn_SkillTracker(pawn);
        }

        private static void EnsureWorkSettings(Pawn pawn)
        {
            MechWorkSettingsUtility.SynchronizeGeneralWorkSettings(pawn);
        }

        private static void EnsureAcquiredSkillProfile(Pawn pawn)
        {
            if (!GameComponent_MechanoidMechanitorRegistry.TryGetAcquiredMechanitorRecord(pawn, out var record)
                || record == null || record.InitialSkillLevelsApplied)
            {
                return;
            }

            // 在科研最终化之前完成一次补足，之后读档、状态维护及人格导出均不再补级。
            if (!MechInitialSkillUtility.ApplyLevels(pawn, MechInitialSkillUtility.GetAcquiredProfile(), onlyRaise: true))
            {
                throw new InvalidOperationException("[MAP-机械族机械师] 首次升格技能初始化失败，缺少技能记录或默认模板。");
            }
            record.InitialSkillLevelsApplied = true;
        }

        internal static void EnsureNativeInitialPassionPolicy(
            Pawn pawn,
            CompCommanderSkills? commanderSkills)
        {
            // 已挂载 CompCommanderSkills 的 Def 由其自身 skillsInitialized 负责一次性兴趣保底。
            if (commanderSkills != null
                || !GameComponent_MechanoidMechanitorRegistry.TryGetNativeMechanitorRecord(
                    pawn,
                    out MechanoidMechanitorRecord? record)
                || record == null
                || record.InitialPassionPolicyApplied)
            {
                return;
            }

            MechanoidMechanitorSkillUtility.ApplyConfiguredInitialPassionFloor(pawn);
            record.InitialPassionPolicyApplied = true;
        }
    }
}
