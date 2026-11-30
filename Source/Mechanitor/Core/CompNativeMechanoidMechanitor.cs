using System.Collections.Generic;
using RimWorld;
using Verse;

namespace MAP_MechanoidMechanitor
{
    public sealed class CompProperties_NativeMechanoidMechanitor : CompProperties
    {
        public List<CommanderSkillLevel>? initialSkillLevels;

        public CompProperties_NativeMechanoidMechanitor()
        {
            compClass = typeof(CompNativeMechanoidMechanitor);
        }
    }

    public sealed class CompNativeMechanoidMechanitor : ThingComp
    {
        public override void PostPostMake()
        {
            base.PostPostMake();
            // 只在新建时赋值，确保身份登记后的工作和科研同步能读到初始等级。
            if (parent is Pawn pawn
                && props is CompProperties_NativeMechanoidMechanitor { initialSkillLevels: { } levels })
            {
                pawn.skills ??= new Pawn_SkillTracker(pawn);
                foreach (CommanderSkillLevel entry in levels)
                {
                    if (entry.skill != null)
                        pawn.skills.GetSkill(entry.skill).Level = entry.level;
                }
            }
            RegisterNativeMechanitorIfApplicable();
        }

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            RegisterNativeMechanitorIfApplicable();
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                RegisterNativeMechanitorIfApplicable();
            }
        }

        private void RegisterNativeMechanitorIfApplicable()
        {
            if (parent is not Pawn pawn)
            {
                return;
            }

            MechanoidMechanitorRoleUtility.RegisterNativeSource(pawn);
        }
    }
}
