using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace MAP_MechanoidMechanitor
{
    /// <summary>只保存与 XML 默认值不同的初始技能等级。</summary>
    public sealed class MechInitialSkillSettings : IExposable
    {
        private List<MechInitialSkillLevelOverride> overrides = new List<MechInitialSkillLevelOverride>();
        private readonly Dictionary<string, MechInitialSkillLevelOverride> index =
            new Dictionary<string, MechInitialSkillLevelOverride>();

        private static string Identity(string profileKey, string skillDefName) =>
            profileKey.Length + ":" + profileKey + skillDefName;

        public int GetLevel(string profileKey, SkillDef skill, int xmlDefault)
        {
            int fallback = Mathf.Clamp(xmlDefault, 0, 20);
            if (profileKey.NullOrEmpty() || skill == null || skill.defName.NullOrEmpty()) return fallback;
            return index.TryGetValue(Identity(profileKey, skill.defName), out var entry)
                ? Mathf.Clamp(entry.level, 0, 20) : fallback;
        }

        public void SetLevel(string profileKey, SkillDef skill, int level, int xmlDefault)
        {
            if (profileKey.NullOrEmpty() || skill == null || skill.defName.NullOrEmpty()) return;
            level = Mathf.Clamp(level, 0, 20);
            string identity = Identity(profileKey, skill.defName);
            if (level == Mathf.Clamp(xmlDefault, 0, 20))
            {
                if (index.TryGetValue(identity, out var old))
                {
                    overrides.Remove(old);
                    index.Remove(identity);
                }
                return;
            }

            if (!index.TryGetValue(identity, out var entry))
            {
                entry = new MechInitialSkillLevelOverride
                {
                    profileKey = profileKey,
                    skillDefName = skill.defName
                };
                overrides.Add(entry);
                index.Add(identity, entry);
            }
            entry.level = level;
        }

        public void ResetProfile(string profileKey)
        {
            if (profileKey.NullOrEmpty()) return;
            overrides.RemoveAll(entry => entry.profileKey == profileKey);
            foreach (string key in index.Where(pair => pair.Value.profileKey == profileKey)
                .Select(pair => pair.Key).ToList())
                index.Remove(key);
        }

        public void ExposeData()
        {
            Scribe_Collections.Look(ref overrides, "overrides", LookMode.Deep);
            if (Scribe.mode != LoadSaveMode.PostLoadInit) return;
            overrides ??= new List<MechInitialSkillLevelOverride>();
            index.Clear();
            // 不查询 Def，保留暂时未加载的类型及技能名称。
            overrides.RemoveAll(entry => entry == null || entry.profileKey.NullOrEmpty()
                || entry.skillDefName.NullOrEmpty());
            foreach (var entry in overrides)
            {
                entry.level = Mathf.Clamp(entry.level, 0, 20);
                index[Identity(entry.profileKey, entry.skillDefName)] = entry;
            }
            overrides = index.Values.ToList();
        }
    }

    public sealed class MechInitialSkillLevelOverride : IExposable
    {
        public string profileKey = "";
        public string skillDefName = "";
        public int level;

        public void ExposeData()
        {
            Scribe_Values.Look(ref profileKey, "profileKey", "");
            Scribe_Values.Look(ref skillDefName, "skillDefName", "");
            Scribe_Values.Look(ref level, "level", 0);
        }
    }
}
