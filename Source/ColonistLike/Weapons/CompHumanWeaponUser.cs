using RimWorld;
using Verse;

namespace MAP_MechanoidMechanitor
{
    public class CompProperties_HumanWeaponUser : CompProperties
    {
        public bool allowEquipFloatMenu = true;
        public bool allowDropEquipmentFloatMenu = true;
        public bool ensureEquipmentTracker = true;

        public CompProperties_HumanWeaponUser()
        {
            compClass = typeof(CompHumanWeaponUser);
        }
    }

    public class CompHumanWeaponUser : ThingComp
    {
        public CompProperties_HumanWeaponUser Props => (CompProperties_HumanWeaponUser)props;

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            EnsureTrackersIfNeeded();
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                EnsureTrackersIfNeeded();
            }
        }

        private void EnsureTrackersIfNeeded()
        {
            if (parent is Pawn pawn)
                MechanoidMechanitorCapabilityLifecycleUtility.EnsureInfrastructure(pawn);
        }

        internal static void EnsureEquipmentInfrastructure(Pawn pawn)
        {
            if (MechanoidMechanitorCapabilityUtility.HasCapability(pawn, MechanoidMechanitorCapability.HumanWeapons)
                && (GameComponent_MechanoidMechanitorRegistry.TryGetMechanitorRecord(pawn, out _)
                    || pawn.GetComp<CompHumanWeaponUser>()?.Props.ensureEquipmentTracker == true))
                pawn.equipment ??= new Pawn_EquipmentTracker(pawn);
        }

        public static bool PawnCanUseHumanWeapons(Pawn? pawn)
        {
            if (pawn == null || pawn.Dead)
            {
                return false;
            }

            if (pawn.Faction == null || !pawn.Faction.IsPlayerSafe())
            {
                return false;
            }

            if (!MechanoidMechanitorCapabilityUtility.HasCapability(
                    pawn,
                    MechanoidMechanitorCapability.HumanWeapons))
            {
                return false;
            }

            return pawn.equipment != null;
        }

        public static bool PawnAllowsEquipFloatMenu(Pawn? pawn)
        {
            if (!MechanoidMechanitorCapabilityUtility.HasCapability(
                    pawn,
                    MechanoidMechanitorCapability.HumanWeapons))
            {
                return false;
            }

            CompHumanWeaponUser? comp = pawn?.GetComp<CompHumanWeaponUser>();
            if (comp != null)
            {
                return comp.Props.allowEquipFloatMenu;
            }

            return GameComponent_MechanoidMechanitorRegistry.TryGetMechanitorRecord(
                pawn,
                out _);
        }

        public static bool PawnAllowsDropEquipmentFloatMenu(Pawn? pawn)
        {
            if (!MechanoidMechanitorCapabilityUtility.HasCapability(
                    pawn,
                    MechanoidMechanitorCapability.HumanWeapons))
            {
                return false;
            }

            CompHumanWeaponUser? comp = pawn?.GetComp<CompHumanWeaponUser>();
            if (comp != null)
            {
                return comp.Props.allowDropEquipmentFloatMenu;
            }

            return GameComponent_MechanoidMechanitorRegistry.TryGetMechanitorRecord(
                pawn,
                out _);
        }
    }
}
