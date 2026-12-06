using System;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace MAP_MechanoidMechanitor.Compatibility.ThirdParty.MiliraRace
{
    internal sealed class MiliraAutoSuitCompatibility : IThirdPartyCompatibilityModule
    {
        public string ModuleId => "MiliraRace.AutoSuit";
        public string DisplayName => "Milira Race：机械族机械师自动为米莉安换装";
        public string PackageId => "Ancot.MiliraRace";

        public ThirdPartyCompatibilityResult Apply(Harmony harmony)
        {
            MiliraAutoSuitCompatibilityPatch.Enabled = false;
            ModContentPack? mod = ThirdPartyCompatibilityTargetResolver.FindRunningMod(PackageId);
            if (mod == null)
                return ThirdPartyCompatibilityResult.CreateInactive(ModuleId, DisplayName, PackageId);

            MethodInfo? target = null;
            MethodInfo? postfix = null;
            PropertyInfo? isColonistProp = null;
            bool attempted = false;
            try
            {
                try
                {
                    if (!ThirdPartyCompatibilityTargetResolver.TryResolveUniqueInstanceMethod(
                            mod, "Milira.WorkGiver_AutoSuitMilian", "HasJob", typeof(bool),
                            new[] { typeof(Pawn), typeof(Thing), typeof(bool) }, out target, out string failure))
                        throw new InvalidOperationException(failure);
                    if (target == null || !target.IsPublic || target.IsAbstract || target.IsGenericMethod
                        || target.ContainsGenericParameters || !typeof(WorkGiver_Scanner).IsAssignableFrom(target.DeclaringType))
                        throw new InvalidOperationException("米莉安自动换装 HasJob 不再是预期的公开工作检查方法。");

                    isColonistProp = AccessTools.Property(typeof(Pawn), nameof(Pawn.IsColonist));
                    postfix = AccessTools.DeclaredMethod(typeof(MiliraAutoSuitCompatibilityPatch),
                        nameof(MiliraAutoSuitCompatibilityPatch.Postfix));
                    if (isColonistProp == null || postfix == null || !postfix.IsStatic)
                        throw new InvalidOperationException("无法解析米莉安自动换装兼容 Infix 补丁。");

                    MiliraAutoSuitCompatibilityPatch.ValidateStructure(
                        PatchProcessor.GetOriginalInstructions(target));
                }
                catch (InvalidOperationException ex)
                {
                    return ThirdPartyCompatibilityResult.CreateTargetChanged(
                        ModuleId, DisplayName, PackageId, ex.Message,
                        target == null ? Array.Empty<MethodBase>() : new MethodBase[] { target });
                }

                attempted = true;
                PatchProcessor processor = harmony.CreateProcessor(target!);
                processor.AddInnerPostfix(new HarmonyMethod(postfix)
                {
                    innerTarget = new InnerTarget(isColonistProp, InnerTargetKind.Getter)
                });
                processor.Patch();
                MiliraAutoSuitCompatibilityPatch.Enabled = true;
            }
            catch (Exception ex)
            {
                MiliraAutoSuitCompatibilityPatch.Enabled = false;
                if (attempted && target != null && postfix != null)
                {
                    try { harmony.Unpatch(target, postfix); }
                    catch { /* 保留原始异常，只回滚本模块。 */ }
                }
                return ThirdPartyCompatibilityResult.CreateFailed(
                    ModuleId, DisplayName, PackageId,
                    "米莉安自动换装兼容安装失败，已关闭修正并尝试回滚本模块补丁。", ex,
                    target == null ? Array.Empty<MethodBase>() : new MethodBase[] { target });
            }

            return ThirdPartyCompatibilityResult.CreateApplied(
                ModuleId, DisplayName, PackageId,
                "已扩展正式玩家机械族机械师的自动换装工作资格，保留上游目标与工作条件。");
        }
    }
}
