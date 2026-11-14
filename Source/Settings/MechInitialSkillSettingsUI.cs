using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace MAP_MechanoidMechanitor
{
    internal static class MechInitialSkillSettingsUI
    {
        // 展开状态仅属于界面，不写入设置或存档。
        private static readonly HashSet<string> expandedProfiles = new HashSet<string>();

        internal static void Draw(Listing_Standard listing)
        {
            MechInitialSkillSettings? settings = MAPMechanitorMod.Settings?.initialSkillLevels;
            if (settings == null) return;

            List<MechInitialSkillProfile> profiles = MechInitialSkillUtility.GetProfiles();
            if (profiles.Count == 0)
            {
                listing.Label("MAP_Settings.InitialSkills.Empty".Translate());
                return;
            }

            foreach (MechInitialSkillProfile profile in profiles)
                DrawProfile(listing, profile, settings);
        }

        private static void DrawProfile(
            Listing_Standard listing, MechInitialSkillProfile profile, MechInitialSkillSettings settings)
        {
            if (profile == null || profile.Key.NullOrEmpty() || profile.SkillLevels == null) return;
            bool expanded = expandedProfiles.Contains(profile.Key);
            string title = (expanded ? "▼ " : "▶ ")
                + (profile.Label.NullOrEmpty() ? profile.Key : profile.Label);
            float titleWidth = Mathf.Max(1f, listing.ColumnWidth - 12f);
            Rect header = listing.GetRect(Mathf.Max(30f, Text.CalcHeight(title, titleWidth) + 8f));
            Widgets.DrawHighlight(header);
            Widgets.DrawHighlightIfMouseover(header);
            Widgets.Label(new Rect(header.x + 6f, header.y + 4f, titleWidth, header.height - 4f), title);
            if (Widgets.ButtonInvisible(header))
            {
                GUI.FocusControl(null);
                if (expanded) expandedProfiles.Remove(profile.Key);
                else expandedProfiles.Add(profile.Key);
                expanded = !expanded;
            }

            if (expanded)
            {
                listing.Gap(6f);
                float originalWidth = listing.ColumnWidth;
                listing.Indent(12f);
                listing.ColumnWidth = Mathf.Max(1f, originalWidth - 12f);
                try
                {
                    if (listing.ButtonText("MAP_Settings.InitialSkills.ResetProfile".Translate()))
                    {
                        settings.ResetProfile(profile.Key);
                        GUI.FocusControl(null);
                    }
                    foreach (CommanderSkillLevel entry in profile.SkillLevels)
                    {
                        if (entry == null || entry.skill == null) continue;
                        SkillDef skill = entry.skill;
                        int current = settings.GetLevel(profile.Key, skill, entry.level);
                        string label = "MAP_Settings.InitialSkills.Level".Translate(
                            skill.LabelCap, current, Mathf.Clamp(entry.level, 0, 20));
                        float raw = MAPMechanitorMod.DrawSettingsSlider(listing, label, current, 0f, 20f);
                        if (raw != current)
                        {
                            int next = Mathf.Clamp(Mathf.RoundToInt(raw), 0, 20);
                            if (next != current) settings.SetLevel(profile.Key, skill, next, entry.level);
                        }
                    }
                }
                finally
                {
                    listing.ColumnWidth = originalWidth;
                    listing.Outdent(12f);
                }
            }
            listing.Gap(6f);
        }
    }
}
