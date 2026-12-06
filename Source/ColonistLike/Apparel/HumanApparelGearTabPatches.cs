using HarmonyLib;
using RimWorld;
using Verse;

namespace MAP_MechanoidMechanitor
{
    public static class HumanApparelGearTabPatches
    {
        public static bool GearTabCountsAsColonistPlayerControlled(Pawn pawn)
        {
            if (pawn == null)
            {
                return false;
            }

            if (pawn.IsColonistPlayerControlled)
            {
                return true;
            }

            if (pawn.Faction == Faction.OfPlayer
                && MechanoidMechanitorRoleUtility.AllowsHumanWeapons(pawn))
            {
                return true;
            }

            return HumanApparelUtility.TryGetApparelComp(pawn, out CompHumanApparelUser? comp)
                && comp!.AllowRemoveApparel;
        }

        [HarmonyPatch(typeof(ITab_Pawn_Gear), "CanControlColonist", MethodType.Getter)]
        public static class Patch_ITab_Pawn_Gear_CanControlColonist
        {
            [HarmonyInfix(typeof(Pawn), nameof(Pawn.IsColonistPlayerControlled), InnerTargetKind.Getter)]
            [HarmonyPostfix]
            public static void Postfix(Pawn? __instance, ref bool __result)
            {
                if (__result || __instance == null)
                {
                    return;
                }

                __result = GearTabCountsAsColonistPlayerControlled(__instance);
            }
        }
    }
}
