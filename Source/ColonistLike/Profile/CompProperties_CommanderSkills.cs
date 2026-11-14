using System.Collections.Generic;
using RimWorld;
using Verse;

namespace MAP_MechanoidMechanitor
{
    public class CommanderSkillLevel
    {
        public SkillDef? skill;
        // XML 默认等级；首次初始化由玩家设置解析实际值。
        public int level;
    }

    public class CompProperties_CommanderSkills : CompProperties
    {
        public BodyTypeDef? bodyType;
        public BackstoryDef? childhoodBackstory;
        public BackstoryDef? adulthoodBackstory;
        public List<CommanderSkillLevel>? skillLevels;

        public CompProperties_CommanderSkills()
        {
            compClass = typeof(CompCommanderSkills);
        }
    }
}
