using System.Collections.Generic;
using System.Linq;
using System.Text;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace MAP_MechanoidMechanitor
{
    /// <summary>仅在资格查询时替换白名单读取，不修改共享 IncidentDef。</summary>
    [HarmonyPatch(typeof(IncidentWorker), nameof(IncidentWorker.CanFireNow))]
    internal static class WheelOfFateHerdMigrationBiomes
    {
        [HarmonyInfix(typeof(IncidentDef), nameof(IncidentDef.allowedBiomes), InnerTargetKind.FieldRead)]
        [HarmonyPostfix]
        private static void Postfix(IncidentDef? __instance, ref List<BiomeDef>? __result)
        {
            if (__instance?.defName == "HerdMigration"
                && GameComponent_WheelOfFateThemes.Current?.ActiveTheme?.ignoreHerdMigrationAllowedBiomes == true)
            {
                __result = null;
            }
        }
    }

    /// <summary>覆盖实际行进和编队/路线预览的共同入口，只缩短玩家队伍的移动耗时。</summary>
    [HarmonyPatch(typeof(CaravanTicksPerMoveUtility), nameof(CaravanTicksPerMoveUtility.GetTicksPerMove),
        new[] { typeof(List<Pawn>), typeof(float), typeof(float), typeof(bool), typeof(StringBuilder) })]
    internal static class WheelOfFateCaravanSpeed
    {
        private static void Postfix(List<Pawn> pawns, bool isShuttle, StringBuilder explanation, ref int __result)
        {
            float factor = GameComponent_WheelOfFateThemes.Current?.ActiveTheme?.caravanSpeedFactor ?? 1f;
            if (isShuttle || __result <= 0 || factor == 1f
                || !StorytellerCompProperties_WheelOfFateRandomMain.IsFinitePositive(factor)
                || pawns == null || !pawns.Any(pawn => pawn?.Faction == Faction.OfPlayer)) return;
            __result = Mathf.Max(1, Mathf.RoundToInt(__result / factor));
            if (explanation != null)
            {
                explanation.AppendLine();
                explanation.Append("  " + "MAP_WheelOfFate.TravelSpeed".Translate(
                    factor.ToStringPercent(), (GenDate.TicksPerDay / (float)__result).ToString("0.#")));
            }
        }
    }

    /// <summary>只缩放发射写入的新冷却；既有冷却及其原版存档不需要额外状态。</summary>
    [HarmonyPatch(typeof(Building_GravEngine), nameof(Building_GravEngine.ConsumeFuel))]
    internal static class WheelOfFateGravEngineCooldown
    {
        private static bool Prepare() => ModsConfig.OdysseyActive;

        [HarmonyInfix(typeof(GravshipUtility), nameof(GravshipUtility.LaunchCooldownFromQuality))]
        [HarmonyPostfix]
        private static void Postfix(ref float __result)
        {
            float factor = GameComponent_WheelOfFateThemes.Current?.ActiveTheme?.gravEngineCooldownFactor ?? 1f;
            if (ModsConfig.OdysseyActive
                && StorytellerCompProperties_WheelOfFateRandomMain.IsFinitePositive(factor))
            {
                __result *= factor;
            }
        }
    }
}
