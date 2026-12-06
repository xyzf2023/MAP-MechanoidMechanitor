using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace MAP_MechanoidMechanitor.Compatibility.ThirdParty.VanillaGravshipExpanded
{
    internal static class VanillaGravshipMaintenancePatch
    {
        internal static bool Enabled;
        private static WorkGiverDef? maintenanceWorkDef;
        private static FieldInfo? astronautField;

        internal static void Configure(WorkGiverDef workDef, FieldInfo field)
        {
            maintenanceWorkDef = workDef;
            astronautField = field;
        }

        internal static bool IsColonyMechWithoutMaintenanceAuthorization(Pawn pawn, WorkGiver giver)
        {
            bool original = pawn.IsColonyMech;
            if (!original) return false;

            return !(Enabled
                && Scribe.mode == LoadSaveMode.Inactive
                && !MechanoidMechanitorPostLoadSafetyCoordinator.ShouldDeferPositiveRestore
                && GameComponent_MechanoidMechanitorRegistry.IsPawnAliveAndInitialized(pawn)
                && pawn.health?.capacities != null
                && pawn.IsColonyMechPlayerControlled && !pawn.Downed
                && pawn.HostFaction == null && !pawn.IsPrisoner && !pawn.IsSlave
                && MechanoidMechanitorRoleUtility.IsMechanoidMechanitor(pawn)
                && maintenanceWorkDef != null && ReferenceEquals(giver.def, maintenanceWorkDef)
                && MechanoidMechanitorCapabilityUtility.AllowsWorkGiver(pawn, giver.def)
                && !pawn.WorkTypeIsDisabled(maintenanceWorkDef.workType)
                && !pawn.WorkTagIsDisabled(maintenanceWorkDef.workTags)
                && giver.MissingRequiredCapacity(pawn) == null);
        }

        internal static void ValidateStructure(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> codes = new List<CodeInstruction>(instructions);
            MethodInfo? getter = AccessTools.PropertyGetter(typeof(Pawn), nameof(Pawn.IsColonyMech));
            FieldInfo? pawnDef = AccessTools.Field(typeof(Thing), nameof(Thing.def));
            if (getter == null || pawnDef == null || astronautField == null)
                throw new InvalidOperationException("VGE 维护：无法解析机械体身份门槛。");

            // 已核对 1.6 上游：pawn.IsColonyMech && pawn.def != VGE_Astronaut 时返回 false。
            // 只接受唯一、直接读取 pawn 的短路分支，两个成功分支必须汇合到同一位置。
            List<int> significant = new List<int>();
            int getterCount = 0, astronautCount = 0, match = -1;
            for (int i = 0; i < codes.Count; i++)
            {
                if (codes[i].opcode != OpCodes.Nop) significant.Add(i);
                if (codes[i].Calls(getter)) getterCount++;
                if (codes[i].opcode == OpCodes.Ldsfld && Equals(codes[i].operand, astronautField)) astronautCount++;
            }
            for (int n = 1; n + 7 < significant.Count; n++)
            {
                int index = significant[n];
                if (!codes[index].Calls(getter)) continue;
                CodeInstruction branch = codes[significant[n + 1]];
                CodeInstruction equal = codes[significant[n + 5]];
                if (codes[significant[n - 1]].opcode != OpCodes.Ldarg_1
                    || (branch.opcode != OpCodes.Brfalse && branch.opcode != OpCodes.Brfalse_S)
                    || codes[significant[n + 2]].opcode != OpCodes.Ldarg_1
                    || codes[significant[n + 3]].opcode != OpCodes.Ldfld
                    || !Equals(codes[significant[n + 3]].operand, pawnDef)
                    || codes[significant[n + 4]].opcode != OpCodes.Ldsfld
                    || !Equals(codes[significant[n + 4]].operand, astronautField)
                    || (equal.opcode != OpCodes.Beq && equal.opcode != OpCodes.Beq_S)
                    || branch.operand is not Label destination || !Equals(equal.operand, destination)
                    || codes[significant[n + 6]].opcode != OpCodes.Ldc_I4_0
                    || codes[significant[n + 7]].opcode != OpCodes.Ret)
                    continue;

                int destinationIndex = codes.FindIndex(c => c.labels.Contains(destination));
                if (destinationIndex <= significant[n + 7]) continue;
                for (int i = significant[n - 1]; i <= significant[n + 7]; i++)
                {
                    if (codes[i].blocks.Count != 0 || (i > significant[n - 1] && codes[i].labels.Count != 0))
                        throw new InvalidOperationException("VGE 维护：身份门槛内部的分支或异常块已变化。");
                }
                match = index;
            }
            if (getterCount != 1 || astronautCount != 1 || match < 0)
                throw new InvalidOperationException(
                    $"VGE 维护：非宇航机械体门槛不再唯一或短路结构已变化（机械体判断 {getterCount}，宇航机械体引用 {astronautCount}）。");
        }

        internal static void Postfix(
            [HarmonyOuter] WorkGiver? __instance,
            [HarmonyOuter, HarmonyArgument(0)] Pawn? pawn,
            ref bool __result)
        {
            if (!__result || pawn == null || __instance == null) return;
            __result = IsColonyMechWithoutMaintenanceAuthorization(pawn, __instance);
        }
    }
}
