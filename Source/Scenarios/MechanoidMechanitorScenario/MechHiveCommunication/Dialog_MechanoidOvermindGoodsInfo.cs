using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace MAP_MechanoidMechanitor.Scenarios
{
    internal sealed class Dialog_MechanoidOvermindGoodsInfo : Window
    {
        private readonly MechanoidOvermindThingSpec spec;
        private readonly List<(StatDrawEntry Entry, string Label, string Value)> stats =
            new List<(StatDrawEntry Entry, string Label, string Value)>();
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
                listing.LabelDouble(stat.Label, stat.Value, stat.Entry.stat.description);
            }
            scrollHeight = listing.CurHeight;
            listing.End();
            Widgets.EndScrollView();
        }

        private void BuildStats()
        {
            StatRequest request = StatRequest.For(spec.Def, spec.Stuff, spec.Quality);
            foreach (StatDef stat in DefDatabase<StatDef>.AllDefsListForReading)
            {
                if (!stat.showNonAbstract || stat.category == null
                    || (spec.Def.hideStats && !DebugSettings.showHiddenInfo && !stat.overridesHideStats))
                    continue;

                try
                {
                    if (!stat.Worker.ShouldShowFor(request))
                        continue;

                    float value = stat.Worker.GetValue(request);
                    if (float.IsNaN(value) || (!stat.showOnDefaultValue && value == stat.defaultBaseValue))
                        continue;

                    var entry = new StatDrawEntry(stat.category, stat, value, request);
                    if (entry.ShouldDisplay())
                        stats.Add((entry, entry.LabelCap, entry.ValueString));
                }
                catch (Exception ex)
                {
                    LogStatFailure(stat, ex);
                }
            }

            // 原版静态请求不会把依赖实体品质的材质修正计入成品属性，单独显示所选品质对应的修正。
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
                    stats.Add((entry, entry.LabelCap, entry.ValueString));
                }
                catch (Exception ex)
                {
                    LogStatFailure(stat, ex);
                }
            }
        }

        private void LogStatFailure(StatDef stat, Exception exception)
        {
            Log.WarningOnce("[MAP-机械族机械师] 无法预览物资属性：" + spec.Def.defName + " / " + stat.defName
                + "\n" + exception, Gen.HashCombineInt(0x4D414750, stat.index));
        }
    }
}
