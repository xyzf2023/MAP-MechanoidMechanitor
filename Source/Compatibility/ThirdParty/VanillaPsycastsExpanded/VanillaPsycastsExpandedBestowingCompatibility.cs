using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace MAP_MechanoidMechanitor.Compatibility.ThirdParty.VanillaPsycastsExpanded
{
    /// <summary>为无心情仪式重放缓存上游授勋结算入口，与基础系统兼容独立启用。</summary>
    internal sealed class VanillaPsycastsExpandedBestowingCompatibility : IThirdPartyCompatibilityModule
    {
        private const string TargetTypeName =
            "VanillaPsycastsExpanded.RitualOutcomeEffectWorker_Bestowing_Apply_Patch";
        private const string TargetMethodName = "ApplyTitlePsylink";

        public string ModuleId => "VanillaPsycastsExpanded.Bestowing";
        public string DisplayName => "原版灵能拓展：授勋灵能奖励";
        public string PackageId => "VanillaExpanded.VPsycastsE";

        public ThirdPartyCompatibilityResult Apply(Harmony harmony)
        {
            VanillaPsycastsExpandedBestowingRuntime.Clear();
            MethodInfo? target = null;
            try
            {
                ModContentPack? mod = ThirdPartyCompatibilityTargetResolver.FindRunningMod(PackageId);
                if (mod == null)
                    return ThirdPartyCompatibilityResult.CreateInactive(ModuleId, DisplayName, PackageId);

                if (!ThirdPartyCompatibilityTargetResolver.TryResolveUniqueType(
                        mod, TargetTypeName, out Type? type, out string failure)
                    || !TryResolveTarget(type!, out target, out failure))
                {
                    return ThirdPartyCompatibilityResult.CreateTargetChanged(
                        ModuleId, DisplayName, PackageId, failure);
                }

                // 仅缓存已验证的上游方法，不额外安装补丁，也不复制上游灵能数据处理。
                var applyTitlePsylink = (VanillaPsycastsExpandedBestowingRuntime.ApplyTitlePsylinkHandler)
                    Delegate.CreateDelegate(
                        typeof(VanillaPsycastsExpandedBestowingRuntime.ApplyTitlePsylinkHandler), target!);
                VanillaPsycastsExpandedBestowingRuntime.Configure(applyTitlePsylink);

                return ThirdPartyCompatibilityResult.CreateApplied(
                    ModuleId, DisplayName, PackageId,
                    "无心情授勋仪式重放已接入上游爵位灵能增量奖励。");
            }
            catch (Exception ex)
            {
                VanillaPsycastsExpandedBestowingRuntime.Clear();
                return ThirdPartyCompatibilityResult.CreateFailed(
                    ModuleId, DisplayName, PackageId,
                    "授勋灵能奖励桥接初始化失败，已清除本功能缓存。", ex,
                    target == null ? Array.Empty<MethodBase>() : new MethodBase[] { target });
            }
        }

        private static bool TryResolveTarget(Type type, out MethodInfo? target, out string failure)
        {
            MethodInfo[] matches = type.GetMethods(
                    BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(candidate => candidate.Name == TargetMethodName
                    && !candidate.IsAbstract && !candidate.IsGenericMethod
                    && !candidate.ContainsGenericParameters
                    && candidate.ReturnType == typeof(void)
                    && candidate.GetParameters().Select(parameter => parameter.ParameterType)
                        .SequenceEqual(new[] { typeof(Pawn), typeof(RoyalTitleDef), typeof(RoyalTitleDef) }))
                .ToArray();
            target = matches.Length == 1 ? matches[0] : null;
            failure = target == null
                ? $"预期在 {TargetTypeName} 中唯一找到公开静态 void {TargetMethodName}(Pawn, RoyalTitleDef, RoyalTitleDef)，实际找到 {matches.Length} 个。"
                : string.Empty;
            return target != null;
        }
    }
}
