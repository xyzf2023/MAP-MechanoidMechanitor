using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace MAP_MechanoidMechanitor
{
    [HarmonyPatch(typeof(PawnRenderUtility),
        nameof(PawnRenderUtility.DrawEquipmentAndApparelExtras))]
    internal static class MechanicalFlightEquipmentAimPatch
    {
        [HarmonyInfix(typeof(Thing), nameof(Thing.DrawPos), InnerTargetKind.Getter)]
        [HarmonyPostfix]
        public static void Postfix(
            Thing? __instance,
            [HarmonyOuter, HarmonyArgument(0)] Pawn? pawn,
            [HarmonyOuter, HarmonyArgument(1)] Vector3 drawPos,
            ref Vector3 __result)
        {
            // 仅在仍具有空中视觉偏移且读取射手自身 DrawPos 时，改用武器当前的实际绘制锚点。
            if (__instance == pawn
                && pawn != null
                && MechanicalFlightUtility.TryGetHoverVisualState(pawn, out _, out _))
            {
                __result = drawPos;
            }
        }
    }

    [HarmonyPatch(typeof(Verb), "TryCastNextBurstShot")]
    internal static class MechanicalFlightMuzzleFlashPatch
    {
        // 原版调用的是 FleckMaker.Static(IntVec3, Map, FleckDef, float) 重载；
        // 对仍具有飞行悬浮视觉的机械体，改用 Vector3 重载以对齐武器与弹丸的视觉锚点。
        [HarmonyInfix(typeof(FleckMaker), nameof(FleckMaker.Static),
            typeof(IntVec3), typeof(Map), typeof(FleckDef), typeof(float))]
        [HarmonyPrefix]
        public static bool Prefix(
            [HarmonyOuter] Verb? __instance,
            [HarmonyArgument(1)] Map map,
            [HarmonyArgument(2)] FleckDef fleckDef,
            [HarmonyArgument(3)] float scale)
        {
            if (__instance?.caster is Pawn pawn
                && MechanicalFlightUtility.TryGetHoverVisualState(pawn, out _, out _))
            {
                FleckMaker.Static(pawn.DrawPos, map, fleckDef, scale);
                return false;
            }

            return true;
        }
    }
}
