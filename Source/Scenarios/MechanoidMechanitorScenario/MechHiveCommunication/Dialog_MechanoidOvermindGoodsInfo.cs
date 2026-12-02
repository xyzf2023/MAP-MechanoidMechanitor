using System;
using System.Collections.Generic;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;

namespace MAP_MechanoidMechanitor.Scenarios
{
    internal sealed class Dialog_MechanoidOvermindGoodsInfo : Window
    {
        private readonly MechanoidOvermindThingSpec spec;
        private readonly List<(StatDrawEntry Entry, string Label, string Value, string? Tooltip)> stats =
            new List<(StatDrawEntry Entry, string Label, string Value, string? Tooltip)>();
        private readonly Listing_Standard listing = new Listing_Standard { maxOneColumn = true };
        private Vector2 scrollPosition;
        private float scrollHeight;

        public override Vector2 InitialSize => new Vector2(640f, 640f);

        internal Dialog_MechanoidOvermindGoodsInfo(MechanoidOvermindThingSpec spec)
        {
            this.spec = spec;
            forcePause = true;
            absorbInputAroundWindow = true;
            closeOnClickedOutside = true;
            doCloseX = true;
            doCloseButton = true;
            soundAppear = SoundDefOf.InfoCard_Open;
            soundClose = SoundDefOf.InfoCard_Close;
            BuildStats();
        }

        public override void DoWindowContents(Rect inRect)
        {
            using var guiState = MechanoidOvermindUiStyle.Push();
            Rect icon = new Rect(inRect.x, inRect.y, 40f, 40f);
            Widgets.ThingIcon(icon, spec.Def, spec.Stuff);

            Rect definitionButton = new Rect(inRect.xMax - 120f, inRect.y, 120f, 32f);
            Text.Font = GameFont.Small;
            if (Widgets.ButtonText(definitionButton,
                "MAP_MechanoidMechanitor.PurgeDirective.Communication.Goods.DefinitionInfo".Translate()))
            {
                var definition = new Dialog_InfoCard(spec.Def, spec.Stuff);
                Close(doCloseSound: false);
                Find.WindowStack.Add(definition);
                return;
            }

            Text.Font = GameFont.Medium;
            string title = GenLabel.ThingLabel(spec.Def, spec.Stuff).CapitalizeFirst();
            float titleLeft = icon.xMax + 8f;
            float titleWidth = definitionButton.x - titleLeft - 8f;
            float titleHeight = Text.CalcHeight(title, titleWidth);
            Widgets.Label(new Rect(titleLeft, inRect.y, titleWidth, titleHeight), title);
            Text.Font = GameFont.Small;
            Rect quality = new Rect(titleLeft, inRect.y + titleHeight, titleWidth, Text.LineHeight);
            Widgets.Label(quality, "MAP_MechanoidMechanitor.PurgeDirective.Communication.Quality"
                .Translate(spec.Quality.GetLabel()));

            float contentTop = Mathf.Max(icon.yMax, quality.yMax) + 12f;
            Rect contentRect = new Rect(inRect.x, contentTop, inRect.width,
                Mathf.Max(0f, inRect.yMax - contentTop - CloseButSize.y));
            Rect viewRect = new Rect(0f, 0f, contentRect.width - 18f, Mathf.Max(contentRect.height, scrollHeight));
            Widgets.BeginScrollView(contentRect, ref scrollPosition, viewRect);
            listing.Begin(viewRect);
            if (!spec.Def.description.NullOrEmpty())
            {
                listing.Label(spec.Def.description);
                listing.Gap();
            }
            listing.Label("MAP_MechanoidMechanitor.PurgeDirective.Communication.Goods.PreviewStats".Translate());

            StatCategoryDef? category = null;
            foreach (var stat in stats)
            {
                if (category != stat.Entry.category)
                {
                    category = stat.Entry.category;
                    listing.GapLine();
                    listing.Label(category.LabelCap);
                }
                listing.LabelDouble(stat.Label, stat.Value, stat.Tooltip);
            }
            scrollHeight = listing.CurHeight;
            listing.End();
            Widgets.EndScrollView();
        }

        private void BuildStats()
        {
            StatRequest request = StatRequest.For(spec.Def, spec.Stuff, spec.Quality);
            (float DamagePerSecond, float ArmorPenetration)? meleeStats = null;
            foreach (StatDef stat in DefDatabase<StatDef>.AllDefsListForReading)
            {
                if (!stat.showNonAbstract || stat.category == null
                    || (spec.Def.hideStats && !DebugSettings.showHiddenInfo && !stat.overridesHideStats))
                    continue;

                try
                {
                    if (!stat.Worker.ShouldShowFor(request))
                        continue;

                    float value;
                    Type workerType = stat.Worker.GetType();
                    if (spec.Def.IsWeapon && !spec.Def.isTechHediff && (workerType == typeof(StatWorker_MeleeAverageDPS)
                        || workerType == typeof(StatWorker_MeleeAverageArmorPenetration)))
                    {
                        meleeStats ??= CalculateMeleeStats(request);
                        var melee = meleeStats.Value;
                        value = workerType == typeof(StatWorker_MeleeAverageDPS) ? melee.DamagePerSecond : melee.ArmorPenetration;
                        stat.Worker.FinalizeValue(request, ref value, applyPostProcess: true);
                    }
                    else
                    {
                        value = GetPreviewStatValue(stat, request);
                    }
                    if (float.IsNaN(value) || (!stat.showOnDefaultValue && value == stat.defaultBaseValue))
                        continue;

                    var entry = new StatDrawEntry(stat.category, stat, value, request);
                    if (entry.ShouldDisplay())
                        stats.Add((entry, entry.LabelCap, entry.ValueString, stat.description));
                }
                catch (Exception ex)
                {
                    LogStatFailure(stat, ex);
                }
            }

            AddSpecialStats(request);

            // 显示所选品质对应的材质修正。
            StuffProperties? material = spec.Stuff?.stuffProps;
            AddMaterialStats(material?.statFactorsQuality, StatCategoryDefOf.StuffStatFactors, ToStringNumberSense.Factor);
            AddMaterialStats(material?.statOffsetsQuality, StatCategoryDefOf.StuffStatOffsets, ToStringNumberSense.Offset);
            stats.Sort((left, right) =>
            {
                int order = left.Entry.category.displayOrder.CompareTo(right.Entry.category.displayOrder);
                if (order != 0) return order;
                order = string.CompareOrdinal(left.Entry.category.defName, right.Entry.category.defName);
                if (order != 0) return order;
                order = right.Entry.DisplayPriorityWithinCategory.CompareTo(left.Entry.DisplayPriorityWithinCategory);
                return order != 0 ? order : string.Compare(left.Label, right.Label, StringComparison.CurrentCulture);
            });
        }

        private void AddSpecialStats(StatRequest request)
        {
            VerbProperties? primaryVerb = spec.Def.Verbs?.Find(verb => verb.isPrimary);
            try
            {
                foreach (StatDrawEntry entry in spec.Def.SpecialDisplayStats(request))
                {
                    if (entry.category == null || entry.stat?.showNonAbstract == false
                        || (spec.Def.hideStats && !DebugSettings.showHiddenInfo && !entry.overridesHideStats))
                        continue;

                    try
                    {
                        StatDrawEntry preview = ApplySpecialStatQuality(entry, request, primaryVerb);
                        if (preview.ShouldDisplay())
                        {
                            stats.Add((preview, preview.LabelCap, preview.ValueString,
                                preview.GetExplanationText(StatRequest.ForEmpty())));
                        }
                    }
                    catch (Exception ex)
                    {
                        LogStatFailure(entry.stat, ex);
                    }
                }
            }
            catch (Exception ex)
            {
                LogStatFailure(null, ex);
            }
        }

        private StatDrawEntry ApplySpecialStatQuality(StatDrawEntry entry, StatRequest request, VerbProperties? verb)
        {
            StatDef? stat = entry.stat;
            if (entry.category == StatCategoryDefOf.EquippedStatOffsets && stat != null && !stat.parts.NullOrEmpty())
            {
                float offset = spec.Def.equippedStatOffsets.GetStatOffsetFromList(stat);
                if (Math.Abs(offset) <= float.Epsilon)
                    return entry;

                foreach (StatPart part in stat.parts)
                    part.TransformValue(request, ref offset);

                return new StatDrawEntry(entry.category, stat, offset, StatRequest.ForEmpty(),
                    ToStringNumberSense.Offset, entry.DisplayPriorityWithinCategory, forceUnfinalizedMode: true);
            }

            if (entry.category != StatCategoryDefOf.Weapon_Ranged || verb == null)
                return entry;

            // 原版这些条目从实体读取倍率。按定义卡的分类、排序优先级和标签识别对应条目，再用所选规格求值。
            string label = entry.LabelCap;
            ProjectileProperties? projectile = verb.defaultProjectile?.projectile;
            switch (entry.DisplayPriorityWithinCategory)
            {
                case 5500 when projectile?.damageDef?.harmsHealth == true && label == (string)"Damage".Translate().CapitalizeFirst():
                    var explanation = new StringBuilder();
                    explanation.AppendLine("Stat_Thing_Damage_Desc".Translate());
                    explanation.AppendLine();
                    float damageMultiplier = GetPreviewStatValue(StatDefOf.RangedWeapon_DamageMultiplier, request);
                    int damage = projectile.GetDamageAmount(damageMultiplier, null, explanation);
                    return new StatDrawEntry(entry.category, label, damage.ToString(), explanation.ToString(),
                        entry.DisplayPriorityWithinCategory);
                case 5400 when projectile?.damageDef?.armorCategory != null && label == (string)"ArmorPenetration".Translate().CapitalizeFirst():
                    return ScaleSpecialStat(entry, request, projectile.GetArmorPenetration(),
                        StatDefOf.RangedWeapon_ArmorPenetrationMultiplier, "ArmorPenetrationExplanation", value => value.ToStringPercent());
                case 5390 when verb.Ranged && label == (string)"Range".Translate().CapitalizeFirst():
                    return ScaleSpecialStat(entry, request, verb.range, StatDefOf.RangedWeapon_RangeMultiplier,
                        "Stat_Thing_Weapon_Range_Desc", value => value.ToString("F0"));
                case 3555 when verb.warmupTime > 0f && label == (string)"RangedWarmupTime".Translate().CapitalizeFirst():
                    return ScaleSpecialStat(entry, request, verb.warmupTime, StatDefOf.RangedWeapon_WarmupMultiplier,
                        "Stat_Thing_Weapon_RangedWarmupTime_Desc", value => value.ToString("0.##") + " " + "LetterSecond".Translate());
                default:
                    return entry;
            }
        }

        private static StatDrawEntry ScaleSpecialStat(StatDrawEntry entry, StatRequest request, float baseValue,
            StatDef multiplierStat, string descriptionKey, Func<float, string> formatValue)
        {
            float multiplier = GetPreviewStatValue(multiplierStat, request);
            if (Mathf.Approximately(multiplier, 1f))
                return entry;

            string finalValue = formatValue(baseValue * multiplier);
            string explanation = descriptionKey.Translate() + "\n\n"
                + "StatsReport_BaseValue".Translate() + ": " + formatValue(baseValue) + "\n"
                + multiplierStat.LabelCap + ": " + multiplier.ToStringPercent() + "\n"
                + "StatsReport_FinalValue".Translate() + ": " + finalValue;
            return new StatDrawEntry(entry.category, entry.LabelCap, finalValue, explanation, entry.DisplayPriorityWithinCategory);
        }

        private (float DamagePerSecond, float ArmorPenetration) CalculateMeleeStats(StatRequest request)
        {
            float damageMultiplier = GetPreviewStatValue(StatDefOf.MeleeWeapon_DamageMultiplier, request);
            float cooldownMultiplier = GetPreviewStatValue(StatDefOf.MeleeWeapon_CooldownMultiplier, request);
            float totalWeight = 0f;
            float weightedDamage = 0f;
            float weightedCooldown = 0f;
            float weightedPenetration = 0f;

            // 复用原版工具与招式的组合，并按无持有者武器的选择权重计算平均值。
            foreach (var attack in VerbUtility.GetAllVerbProperties(spec.Def.Verbs, spec.Def.tools))
            {
                VerbProperties verb = attack.verbProps;
                if (!verb.IsMeleeAttack)
                    continue;

                Tool? tool = attack.tool;
                float damage = tool == null ? verb.meleeDamageBaseAmount : tool.power * damageMultiplier;
                if (tool != null && spec.Stuff != null && verb.meleeDamageDef?.armorCategory?.multStat is StatDef materialStat)
                    damage *= spec.Stuff.GetStatValueAbstract(materialStat);

                float weight = damage >= 0.001f || !typeof(Verb_MeleeApplyHediff).IsAssignableFrom(verb.verbClass)
                    ? damage * damage : 1f;
                weight *= verb.commonality;
                if (tool != null)
                    weight *= tool.chanceFactor;
                float cooldown = tool == null ? verb.defaultCooldownTime : tool.cooldownTime * cooldownMultiplier;
                float basePenetration = tool?.armorPenetration ?? verb.meleeArmorPenetrationBase;
                float penetration = basePenetration < 0f ? damage * 0.015f : basePenetration * damageMultiplier;

                totalWeight += weight;
                weightedDamage += damage * weight;
                weightedCooldown += cooldown * weight;
                weightedPenetration += penetration * weight;
            }

            if (totalWeight == 0f)
                return (float.NaN, float.NaN);

            float averageDamage = weightedDamage / totalWeight;
            float averageCooldown = weightedCooldown / totalWeight;
            return (averageCooldown == 0f ? 0f : averageDamage / averageCooldown, weightedPenetration / totalWeight);
        }

        private static float GetPreviewStatValue(StatDef stat, StatRequest request)
        {
            StatWorker worker = stat.Worker;
            StuffProperties? material = request.StuffDef?.stuffProps;
            if (material == null || worker.GetType() != typeof(StatWorker))
                return worker.GetValue(request);

            float qualityFactor = material.statFactorsQuality.GetStatFactorFromList(stat, request.QualityCategory);
            float qualityOffset = material.statOffsetsQuality.GetStatOffsetFromList(stat, request.QualityCategory);
            if (qualityFactor == 1f && qualityOffset == 0f)
                return worker.GetValue(request);

            // 对使用标准计算器的属性，在原版执行属性部件、曲线及取整之前加入材质品质修正。
            float value = worker.GetBaseValueFor(request);
            if (value > 0f || stat.applyFactorsIfNegative)
            {
                value *= material.statFactors.GetStatFactorFromList(stat);
                value *= qualityFactor;
            }
            value += material.statOffsets.GetStatOffsetFromList(stat);
            value += qualityOffset;
            worker.FinalizeValue(request, ref value, applyPostProcess: true);
            return value;
        }

        private void AddMaterialStats(List<StatModifierQuality>? modifiers, StatCategoryDef category,
            ToStringNumberSense numberSense)
        {
            if (modifiers == null)
                return;

            foreach (StatModifierQuality modifier in modifiers)
            {
                StatDef stat = modifier.stat;
                if (spec.Def.hideStats && !DebugSettings.showHiddenInfo && !stat.overridesHideStats)
                    continue;

                try
                {
                    var entry = new StatDrawEntry(category, stat, modifier.GetValue(spec.Quality),
                        StatRequest.ForEmpty(), numberSense, forceUnfinalizedMode: true);
                    stats.Add((entry, entry.LabelCap, entry.ValueString, stat.description));
                }
                catch (Exception ex)
                {
                    LogStatFailure(stat, ex);
                }
            }
        }

        private void LogStatFailure(StatDef? stat, Exception exception)
        {
            Log.WarningOnce("[MAP-机械族机械师] 无法预览物资属性：" + spec.Def.defName + " / " + (stat?.defName ?? "特殊属性")
                + "\n" + exception, Gen.HashCombineInt(Gen.HashCombineInt(0x4D414750, spec.Def.shortHash), stat?.index ?? -1));
        }
    }
}
