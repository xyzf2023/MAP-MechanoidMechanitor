using System.Collections.Generic;
using RimWorld;
using Verse;

namespace MAP_MechanoidMechanitor
{
    /// <summary>
    /// 启动期扫描所有挂载 CompProperties_NativeMechanoidMechanitor 的机械族 ThingDef，
    /// 统一补齐原版基础组件（如可修复组件）并建立只读 Def 索引，避免各子系统维护静态白名单。
    /// </summary>
    internal static class NativeMechanoidMechanitorDefBootstrap
    {
        private static readonly HashSet<ThingDef> nativeMechanitorDefs = new HashSet<ThingDef>();

        internal static bool IsNativeMechanitorDef(ThingDef? def)
        {
            if (def == null)
            {
                return false;
            }

            return nativeMechanitorDefs.Contains(def)
                || CompNativeMechanoidMechanitor.GetProps(def) != null;
        }

        internal static void Initialize()
        {
            nativeMechanitorDefs.Clear();
            if (!ModsConfig.BiotechActive)
            {
                return;
            }

            List<ThingDef> allDefs = DefDatabase<ThingDef>.AllDefsListForReading;
            for (int i = 0; i < allDefs.Count; i++)
            {
                ThingDef def = allDefs[i];
                if (def.race?.IsMechanoid != true || def.comps == null)
                {
                    continue;
                }

                CompProperties_NativeMechanoidMechanitor? nativeProps = null;
                CompProperties_MAPMechanitorNode? nodeProps = null;
                bool hasRepairable = false;

                for (int j = 0; j < def.comps.Count; j++)
                {
                    CompProperties? compProps = def.comps[j];
                    if (compProps == null)
                    {
                        continue;
                    }

                    if (nativeProps == null && compProps is CompProperties_NativeMechanoidMechanitor foundNative)
                    {
                        nativeProps = foundNative;
                    }

                    if (nodeProps == null && compProps is CompProperties_MAPMechanitorNode foundNode)
                    {
                        nodeProps = foundNode;
                    }

                    if (!hasRepairable
                        && compProps.compClass != null
                        && typeof(CompMechRepairable).IsAssignableFrom(compProps.compClass))
                    {
                        hasRepairable = true;
                    }
                }

                if (nativeProps == null)
                {
                    continue;
                }

                nativeMechanitorDefs.Add(def);

                if (!hasRepairable)
                {
                    def.comps.Add(new CompProperties_MechRepairable());
                }

                if (nodeProps == null
                    && nativeProps.allowBossChipBandwidthUpgrade
                    && nativeProps.maxIntrinsicBandwidth > 0
                    && nativeProps.maxIntrinsicBandwidth < nativeProps.extraMechBandwidth)
                {
                    Log.Warning(
                        $"[MAP-机械族机械师] 先天机械师 Def {def.defName} 的 maxIntrinsicBandwidth"
                        + $"({nativeProps.maxIntrinsicBandwidth}) 小于 extraMechBandwidth"
                        + $"({nativeProps.extraMechBandwidth})，Boss 芯片带宽升级将不会生效。");
                }
            }
        }
    }
}
