using System;
using HarmonyLib;
using RimWorld;
using Verse;

namespace MAP_MechanoidMechanitor
{
    // 原版房间部件忽略布局传入的派系；在其公共守军生成入口替换机械巢归属。
    [HarmonyPatch(typeof(RoomGenUtility), nameof(RoomGenUtility.SpawnDormantThreatCluster),
        new[] { typeof(LayoutRoom), typeof(Map), typeof(Faction), typeof(Func<PawnKindDef, bool>),
            typeof(float), typeof(string) })]
    internal static class SunBossDormantGuardFactionPatch
    {
        private static void Prefix(Map map, ref Faction faction)
        {
            Faction? facilityFaction = map.GetComponent<MapComponent_SunBossArena>().FacilityFaction;
            if (facilityFaction != null && faction == Faction.OfMechanoids)
                faction = facilityFaction;
        }
    }

    // 保留原版出仓位置、空仓状态、眩晕和战斗组分配，只替换其写死的机械巢查询。
    // 自动靠近触发、摧毁出仓和 BOSS 主动释放都会走 Trigger。
    [HarmonyPatch(typeof(CompMechGestatorTank), "Trigger", new[] { typeof(Map) })]
    internal static class SunBossGestatorFactionPatch
    {
        [HarmonyInfix(typeof(Faction), nameof(Faction.OfMechanoids), InnerTargetKind.Getter)]
        [HarmonyPostfix]
        private static void Postfix([HarmonyOuter, HarmonyArgument(0)] Map map, ref Faction? __result)
        {
            __result = SunBossFactionUtility.GetMechFactionForMap(map);
        }
    }
}
