using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace MAP_MechanoidMechanitor
{
    [HarmonyPatch]
    public static class HumanApparelVerbCommandPatches
    {
        private const string LogPrefix = "[MAP-机械族机械师] HumanApparelVerbCommandPatches：";

        private const int ErrorKeyTargetMethodNotFound = 879345411;

        private static MethodInfo? cachedCreateVerbTargetCommandMethod;

        private static bool Prepare()
        {
            if (GetCreateVerbTargetCommandMethod() != null)
            {
                return true;
            }

            Log.ErrorOnce(
                $"{LogPrefix}未找到 CompApparelVerbOwner.CreateVerbTargetCommand(Thing, Verb)，补丁未应用。",
                ErrorKeyTargetMethodNotFound);

            return false;
        }

        private static MethodBase? TargetMethod()
        {
            return GetCreateVerbTargetCommandMethod();
        }

        private static MethodInfo? GetCreateVerbTargetCommandMethod()
        {
            if (cachedCreateVerbTargetCommandMethod != null)
            {
                return cachedCreateVerbTargetCommandMethod;
            }

            cachedCreateVerbTargetCommandMethod = AccessTools.Method(
                typeof(CompApparelVerbOwner),
                "CreateVerbTargetCommand",
                new[] { typeof(Thing), typeof(Verb) });

            return cachedCreateVerbTargetCommandMethod;
        }

        [HarmonyInfix(typeof(Pawn), nameof(Pawn.IsColonistPlayerControlled), InnerTargetKind.Getter)]
        [HarmonyPostfix]
        public static void Postfix(Pawn? __instance, ref bool __result)
        {
            if (__result || __instance == null)
            {
                return;
            }

            __result = HumanApparelUtility.CanUseApparelVerbCommands(__instance);
        }
    }
}
