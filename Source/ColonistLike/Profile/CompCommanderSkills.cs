using RimWorld;
using Verse;

namespace MAP_MechanoidMechanitor
{
    public class CompCommanderSkills : ThingComp
    {
        private bool skillsInitialized;

        private CompProperties_CommanderSkills? SkillProps => props as CompProperties_CommanderSkills;

        public override void PostExposeData()
        {
            base.PostExposeData();
            // 旧存档缺少该字段时默认 true，避免更新 MOD 后首次读档重置已有技能。
            Scribe_Values.Look(ref skillsInitialized, "skillsInitialized", true);
        }

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);

            if (parent is not Pawn pawn || SkillProps == null)
            {
                return;
            }

            ApplyBodyType(pawn, SkillProps);
            ApplyBackstories(pawn, SkillProps, initializeNewPawn: !skillsInitialized && !respawningAfterLoad);
            EnsureInitialSkillsOnce();
        }

        internal bool EnsureInitialSkillsOnce()
        {
            if (parent is not Pawn pawn || SkillProps == null) return false;
            // 已有后天机械师可能尚未首次入图；其升格数据不能被延迟执行的种族模板覆盖。
            if (!skillsInitialized
                && GameComponent_MechanoidMechanitorRegistry.TryGetAcquiredMechanitorRecord(pawn, out var record)
                && record?.InitialSkillLevelsApplied == true)
                skillsInitialized = true;
            if (skillsInitialized)
            {
                if (pawn.skills == null) MechInitialSkillUtility.ReportMissingTracker(pawn);
                return true;
            }

            // 仅首次初始化读取玩家配置；已初始化对象的 Tracker 缺失不能成为重新赋值的理由。
            // 机械师科研同步可能早于首次入图，两个生命周期入口共用同一个存档标记。
            pawn.skills ??= new Pawn_SkillTracker(pawn);
            if (!MechInitialSkillUtility.ApplyLevels(pawn, MechInitialSkillUtility.GetRaceProfile(pawn.def)))
                return false;
            if (MechanoidMechanitorRoleUtility.HasNativeMechanitorMarker(pawn))
            {
                MechanoidMechanitorSkillUtility.ApplyConfiguredInitialPassionFloor(pawn);
            }
            skillsInitialized = true;
            return true;
        }

        private static void ApplyBodyType(Pawn pawn, CompProperties_CommanderSkills props)
        {
            if (props.bodyType == null)
            {
                return;
            }

            if (pawn.story == null)
            {
                pawn.story = new Pawn_StoryTracker(pawn);
            }

            pawn.story.bodyType = props.bodyType;
        }

        private static void ApplyBackstories(Pawn pawn, CompProperties_CommanderSkills props, bool initializeNewPawn)
        {
            // 导入人格允许没有成年背景；已有背景不因重入图而恢复种族默认值。
            if (pawn.Dead || pawn.Destroyed || MindMappingUtility.HasMappedPersonality(pawn))
            {
                return;
            }

            if (props.childhoodBackstory == null && props.adulthoodBackstory == null)
            {
                return;
            }

            if (pawn.story == null)
            {
                pawn.story = new Pawn_StoryTracker(pawn);
            }

            if (props.childhoodBackstory != null && (initializeNewPawn || pawn.story.Childhood == null))
            {
                pawn.story.Childhood = props.childhoodBackstory;
            }

            if (props.adulthoodBackstory != null && (initializeNewPawn || pawn.story.Adulthood == null))
            {
                pawn.story.Adulthood = props.adulthoodBackstory;
            }
        }
    }
}
