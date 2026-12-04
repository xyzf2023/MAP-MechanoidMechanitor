using System.Collections.Generic;
using RimWorld;
using Verse;

namespace MAP_MechanoidMechanitor
{
    /// <summary>
    /// 先天机械族机械师统一配置入口。
    /// 挂载此组件即可声明该机械族为先天机械族机械师并获得全套机械师基础能力；
    /// 未填写的数值与档案字段自动沿用标准机械师基线，兼容既有独立 Comp 的显式配置。
    /// </summary>
    public sealed class CompProperties_NativeMechanoidMechanitor : CompProperties
    {
        public int extraMechBandwidth = MechanoidMechanitorRoleUtility.AcquiredBaseExtraBandwidth;
        public int extraMechControlGroups = MechanoidMechanitorRoleUtility.AcquiredExtraControlGroups;
        public bool allowBossChipBandwidthUpgrade = true;
        public int maxIntrinsicBandwidth = MechanoidMechanitorRoleUtility.AcquiredMaxIntrinsicBandwidth;
        public BodyTypeDef? bodyType;
        public BackstoryDef? childhoodBackstory;
        public BackstoryDef? adulthoodBackstory;
        public List<CommanderSkillLevel>? initialSkillLevels;

        public CompProperties_NativeMechanoidMechanitor()
        {
            compClass = typeof(CompNativeMechanoidMechanitor);
        }
    }

    public sealed class CompNativeMechanoidMechanitor : ThingComp
    {
        public CompProperties_NativeMechanoidMechanitor? NativeProps =>
            props as CompProperties_NativeMechanoidMechanitor;

        public static CompProperties_NativeMechanoidMechanitor? GetProps(ThingDef? def)
        {
            return def?.GetCompProperties<CompProperties_NativeMechanoidMechanitor>();
        }

        public static CompProperties_NativeMechanoidMechanitor? GetProps(Pawn? pawn)
        {
            if (pawn == null)
            {
                return null;
            }

            return pawn.GetComp<CompNativeMechanoidMechanitor>()?.NativeProps
                ?? GetProps(pawn.def);
        }

        public override void PostPostMake()
        {
            base.PostPostMake();

            bool appliedNativeSkills = false;
            if (parent is Pawn pawn)
            {
                ApplyNativeProfile(pawn, initializeNewPawn: true);

                // 若 Def 未单独挂载 CompCommanderSkills，则由先天标记组件完成首次技能与兴趣初始化。
                if (pawn.GetComp<CompCommanderSkills>() == null
                    && NativeProps?.initialSkillLevels is { } levels
                    && levels.Exists(entry => entry?.skill != null))
                {
                    pawn.skills ??= new Pawn_SkillTracker(pawn);
                    appliedNativeSkills = MechInitialSkillUtility.ApplyLevels(
                        pawn,
                        MechInitialSkillUtility.GetRaceProfile(pawn.def));
                    if (appliedNativeSkills)
                    {
                        MechanoidMechanitorSkillUtility.ApplyConfiguredInitialPassionFloor(pawn);
                    }
                }
            }

            RegisterNativeMechanitorIfApplicable(markSkillsAndPassionApplied: appliedNativeSkills);
        }

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            if (parent is Pawn pawn)
            {
                ApplyNativeProfile(pawn, initializeNewPawn: false);
            }

            RegisterNativeMechanitorIfApplicable(markSkillsAndPassionApplied: false);
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                RegisterNativeMechanitorIfApplicable(markSkillsAndPassionApplied: false);
            }
        }

        private void ApplyNativeProfile(Pawn pawn, bool initializeNewPawn)
        {
            // 若 Def 挂载了 CompCommanderSkills，则由其全权管理体型与背景，避免重复覆写。
            if (pawn.Dead || pawn.Destroyed || pawn.GetComp<CompCommanderSkills>() != null)
            {
                return;
            }

            CompProperties_NativeMechanoidMechanitor? nativeProps = NativeProps;
            if (nativeProps == null)
            {
                return;
            }

            pawn.story ??= new Pawn_StoryTracker(pawn);
            if (pawn.story.bodyType == null)
            {
                pawn.story.bodyType = nativeProps.bodyType ?? BodyTypeDefOf.Male;
            }

            if (MindMappingUtility.HasMappedPersonality(pawn))
            {
                return;
            }

            if (nativeProps.childhoodBackstory != null
                && (initializeNewPawn || pawn.story.Childhood == null))
            {
                pawn.story.Childhood = nativeProps.childhoodBackstory;
            }

            if (nativeProps.adulthoodBackstory != null
                && (initializeNewPawn || pawn.story.Adulthood == null))
            {
                pawn.story.Adulthood = nativeProps.adulthoodBackstory;
            }
        }

        private void RegisterNativeMechanitorIfApplicable(bool markSkillsAndPassionApplied)
        {
            if (parent is not Pawn pawn)
            {
                return;
            }

            MechanoidMechanitorRecord? record =
                MechanoidMechanitorRoleUtility.RegisterNativeSource(pawn);
            if (markSkillsAndPassionApplied && record != null)
            {
                record.InitialSkillLevelsApplied = true;
                record.InitialPassionPolicyApplied = true;
            }

            // 未单独挂载 CompMAPMechanitorNode 时，由先天标记组件同步自律来源与基础机械师 Tracker，
            // 避免培育出仓瞬间被原版逻辑分配外部监管者。
            if (pawn.GetComp<CompMAPMechanitorNode>() == null)
            {
                MAPMechanitorNodeLifecycleUtility.NotifyLifecycle(pawn);
            }
        }
    }
}
