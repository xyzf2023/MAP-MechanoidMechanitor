using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace MAP_MechanoidMechanitor
{
    /// <summary>不属于具体种族的初始技能模板，目前用于后天机械师升格。</summary>
    public sealed class MechInitialSkillProfileDef : Def
    {
        public List<CommanderSkillLevel> skillLevels = new List<CommanderSkillLevel>();
    }

    /// <summary>统一适配种族组件和独立模板，默认数值只来自已加载的 XML。</summary>
    internal sealed class MechInitialSkillProfile
    {
        internal readonly string Key;
        internal readonly List<CommanderSkillLevel> SkillLevels;
        private readonly Def source;

        internal string Label => source.LabelCap.ToString();

        internal MechInitialSkillProfile(Def source, string key, List<CommanderSkillLevel> skillLevels)
        {
            this.source = source;
            Key = key;
            SkillLevels = skillLevels;
        }
    }

    internal static class MechInitialSkillUtility
    {
        private const string AcquiredProfileDefName = "MAP_AcquiredMechanitorInitialSkills";
        private static readonly Dictionary<ThingDef, MechInitialSkillProfile> raceProfiles =
            new Dictionary<ThingDef, MechInitialSkillProfile>();
        private static List<MechInitialSkillProfile>? profiles;
        private static MechInitialSkillProfile? acquiredProfile;

        // 仅在 Def 加载完成后的界面或技能初始化入口解析，不在设置反序列化时访问 Def。
        internal static List<MechInitialSkillProfile> GetProfiles()
        {
            if (profiles != null) return profiles;
            profiles = new List<MechInitialSkillProfile>();
            foreach (ThingDef def in DefDatabase<ThingDef>.AllDefsListForReading)
            {
                MechInitialSkillProfile? profile = GetRaceProfile(def);
                if (profile != null && profile.SkillLevels.Count > 0)
                    profiles.Add(profile);
            }
            MechInitialSkillProfile? acquired = GetAcquiredProfile();
            if (acquired != null) profiles.Add(acquired);
            return profiles;
        }

        internal static MechInitialSkillProfile? GetRaceProfile(ThingDef race)
        {
            if (race.race?.IsMechanoid != true) return null;
            if (raceProfiles.TryGetValue(race, out MechInitialSkillProfile profile)) return profile;

            CompProperties_CommanderSkills? commander = race.GetCompProperties<CompProperties_CommanderSkills>();
            List<CommanderSkillLevel> levels;
            if (commander != null)
                levels = commander.skillLevels ?? new List<CommanderSkillLevel>();
            else if (race.GetCompProperties<CompProperties_ColonistLikeMechProfile>() is { } props)
            {
                levels = new List<CommanderSkillLevel>();
                if (props.skillLevels != null)
                {
                    foreach (ColonistLikeMechSkillLevel entry in props.skillLevels)
                    {
                        if (entry?.skill != null)
                            levels.Add(new CommanderSkillLevel { skill = entry.skill, level = entry.level });
                    }
                }
            }
            else
            {
                var native = race.GetCompProperties<CompProperties_NativeMechanoidMechanitor>();
                if (native?.initialSkillLevels == null || !native.initialSkillLevels.Exists(entry => entry?.skill != null))
                    return null;
                levels = native.initialSkillLevels;
            }

            profile = new MechInitialSkillProfile(race, "race/" + race.defName, levels);
            raceProfiles.Add(race, profile);
            return profile;
        }

        internal static MechInitialSkillProfile? GetAcquiredProfile()
        {
            if (acquiredProfile != null) return acquiredProfile;
            MechInitialSkillProfileDef? def =
                DefDatabase<MechInitialSkillProfileDef>.GetNamedSilentFail(AcquiredProfileDefName);
            if (def == null)
            {
                Log.ErrorOnce("[MAP-机械族机械师] 缺少后天机械师初始技能模板，已跳过技能赋值。", 1847301201);
                return null;
            }
            acquiredProfile = new MechInitialSkillProfile(def, "profile/" + def.defName, def.skillLevels);
            return acquiredProfile;
        }

        internal static MechInitialSkillProfile? GetResetProfile(Pawn pawn) =>
            MechanoidMechanitorRoleUtility.IsAcquiredMechanoidMechanitor(pawn)
                ? GetAcquiredProfile()
                : GetRaceProfile(pawn.def);

        /// <summary>只由明确的首次初始化、首次升格或主动人格重置调用，不创建技能 Tracker。</summary>
        internal static bool ApplyLevels(Pawn pawn, MechInitialSkillProfile? profile, bool onlyRaise = false)
        {
            if (profile == null || pawn.skills?.skills == null) return false;
            foreach (CommanderSkillLevel entry in profile.SkillLevels)
            {
                if (entry?.skill == null) continue;
                int level = MAPMechanitorMod.Settings?.initialSkillLevels.GetLevel(
                    profile.Key, entry.skill, entry.level) ?? Mathf.Clamp(entry.level, 0, 20);

                SkillRecord? record = null;
                foreach (SkillRecord candidate in pawn.skills.skills)
                {
                    if (candidate?.def == entry.skill)
                    {
                        record = candidate;
                        break;
                    }
                }
                if (record == null)
                {
                    record = new SkillRecord(pawn, entry.skill);
                    pawn.skills.skills.Add(record);
                }

                // 比较保存的基础等级，避免技能禁用或 aptitude 修正造成已有更高等级被降低。
                if (!onlyRaise || record.levelInt < level)
                    record.Level = level;
            }
            return true;
        }

        internal static void ReportMissingTracker(Pawn pawn)
        {
            Log.ErrorOnce(
                $"[MAP-机械族机械师] 已初始化机械体 {pawn.ThingID} 的技能记录异常缺失；不会重新套用初始技能等级。",
                Gen.HashCombineInt(1847301202, pawn.thingIDNumber));
        }
    }
}
