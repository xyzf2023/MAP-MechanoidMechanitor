using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using MAP_MechanoidMechanitor.Scenarios;
using RimWorld;
using Verse;

namespace MAP_MechanoidMechanitor
{
    public sealed class GameComponent_MechanoidMechanitorRegistry : GameComponent
    {
        private const string MechanicalConsciousnessHediffDefName = "MAP_MechanicalConsciousness";
        private const string NativeMechanitorHediffDefName = "MAP_NativeMechanoidMechanitor";

        private static HediffDef? cachedMechanicalConsciousnessHediffDef;
        private static HediffDef? cachedNativeMechanitorHediffDef;

        private Pawn? mechanicalConsciousnessHost;
        private List<MechanoidMechanitorRecord> mechanitorRecords = new List<MechanoidMechanitorRecord>();
        private Dictionary<Pawn, MechanoidMechanitorRecord> recordByPawn =
            new Dictionary<Pawn, MechanoidMechanitorRecord>();
        private bool awaitingLoadedRecordIndex;
        private List<Pawn>? registeredMechanitorsCache;
        private ReadOnlyCollection<Pawn>? registeredMechanitorsReadOnlyCache;
        private bool registeredMechanitorsCacheNeedsRetry;
        private HashSet<Pawn> pendingMechanitorInitializations = new HashSet<Pawn>();
        // 仅运行时重试状态；读档由现有生命周期重新排队，不写入存档。
        private readonly Dictionary<Pawn, int> initializationRetryTicks = new Dictionary<Pawn, int>();
        private readonly Dictionary<Pawn, int> initializationFailureCounts = new Dictionary<Pawn, int>();

        public Pawn? MechanicalConsciousnessHost => mechanicalConsciousnessHost;

        private static readonly IReadOnlyList<Pawn> EmptyRegisteredMechanitors =
            Array.Empty<Pawn>();

        public IReadOnlyList<Pawn> RegisteredMechanitors
        {
            get
            {
                EnsureRegisteredMechanitorsCache();
                return registeredMechanitorsReadOnlyCache!;
            }
        }

        /// <summary>
        /// 当前游戏中已注册且活跃的机械族机械师只读缓存（排除 Dead/Destroyed）。
        /// 无游戏或注册表时返回空列表。调试窗口应改用 GetPersistentRecordSnapshot()。
        /// </summary>
        public static IReadOnlyList<Pawn> CurrentRegisteredMechanitors
        {
            get
            {
                GameComponent_MechanoidMechanitorRegistry? registry = CurrentRegistry;
                return registry?.RegisteredMechanitors ?? EmptyRegisteredMechanitors;
            }
        }

        private static GameComponent_MechanoidMechanitorRegistry? CurrentRegistry =>
            CurrentGameComponentCache<GameComponent_MechanoidMechanitorRegistry>.Get();

        public GameComponent_MechanoidMechanitorRegistry(Game game)
        {
            // 读档会在同一 Game 中替换组件，后续迁移必须取得新注册表。
            CurrentGameComponentCache<GameComponent_MechanoidMechanitorRegistry>.Invalidate();
        }

        public static Pawn? CurrentMechanicalConsciousnessHost =>
            CurrentRegistry?.mechanicalConsciousnessHost;

        public static bool IsMechanicalConsciousnessHost(Pawn? pawn)
        {
            return pawn != null && ReferenceEquals(CurrentMechanicalConsciousnessHost, pawn);
        }

        /// <summary>
        /// 机械意识健康状态同步的外部入口。
        /// 实际逻辑仍在私有的 SynchronizeMechanicalConsciousnessHediff 内，
        /// 因此读档安全协调阶段对该方法的 Harmony 延迟保护依旧生效，不会被绕过。
        /// </summary>
        public static void RequestMechanicalConsciousnessHediffSync()
        {
            CurrentRegistry?.SynchronizeMechanicalConsciousnessHediff();
        }

        public static bool CanHostMechanicalConsciousness(Pawn? pawn)
        {
            return MechanoidMechanitorScenarioUtility.IsScenarioActive
                && pawn != null
                && pawn.health != null
                && !pawn.health.Dead
                && !pawn.Destroyed
                && pawn.RaceProps.IsMechanoid
                && pawn.Faction != null
                && pawn.Faction.IsPlayerSafe()
                && MechanoidMechanitorRoleUtility.IsMechanoidMechanitor(pawn);
        }

        public static bool TryGetMechanitorRecord(
            Pawn? pawn,
            out MechanoidMechanitorRecord? record)
        {
            record = null;
            GameComponent_MechanoidMechanitorRegistry? registry = CurrentRegistry;
            if (registry == null || pawn == null || pawn.Destroyed)
            {
                return false;
            }

            record = registry.FindRecordForPawn(pawn);
            return record != null;
        }

        public static bool TryGetNativeMechanitorRecord(
            Pawn? pawn,
            out MechanoidMechanitorRecord? record)
        {
            record = null;
            if (!TryGetMechanitorRecord(pawn, out MechanoidMechanitorRecord? candidate)
                || candidate == null
                || candidate.Origin != MechanoidMechanitorOrigin.Native)
            {
                return false;
            }

            record = candidate;
            return true;
        }

        public static bool TryGetAcquiredMechanitorRecord(
            Pawn? pawn,
            out MechanoidMechanitorRecord? record)
        {
            record = null;
            if (!TryGetMechanitorRecord(pawn, out MechanoidMechanitorRecord? candidate)
                || candidate == null
                || candidate.Origin != MechanoidMechanitorOrigin.Acquired)
            {
                return false;
            }

            record = candidate;
            return true;
        }

        /// <summary>
        /// 是否存在持久化机械师记录（含死亡/尸体中/离图；不含 Discarded）。
        /// </summary>
        public static bool HasPersistentRecord(Pawn? pawn)
        {
            GameComponent_MechanoidMechanitorRegistry? registry = CurrentRegistry;
            if (registry == null || pawn == null || pawn.Discarded)
            {
                return false;
            }

            return registry.FindRecordForPawn(pawn) != null;
        }

        // 仅供独立能力迁移读取旧数据，包含可复活尸体；不用于玩家控制判定。
        internal static bool TryGetPersistentRecord(Pawn pawn, out MechanoidMechanitorRecord? record)
        {
            record = null;
            GameComponent_MechanoidMechanitorRegistry? registry = CurrentRegistry;
            if (pawn.Discarded || registry == null)
                return false;
            record = registry.FindRecordForPawn(pawn, cacheDuringLoad: false);
            return record != null;
        }

        /// <summary>
        /// 持久化记录快照：供调试窗口读取真实存档记录，而非活跃缓存。
        /// 包含死亡、尸体中、远行队、未生成与暂时离图；排除空记录与 Discarded。
        /// </summary>
        public static IReadOnlyList<MechanoidMechanitorRegistrySnapshotEntry>
            GetPersistentRecordSnapshot()
        {
            GameComponent_MechanoidMechanitorRegistry? registry = CurrentRegistry;
            if (registry == null)
            {
                return Array.Empty<MechanoidMechanitorRegistrySnapshotEntry>();
            }

            List<MechanoidMechanitorRegistrySnapshotEntry> snapshot =
                new List<MechanoidMechanitorRegistrySnapshotEntry>();
            List<MechanoidMechanitorRecord> records = registry.mechanitorRecords;
            if (records == null)
                return snapshot;
            for (int i = 0; i < records.Count; i++)
            {
                MechanoidMechanitorRecord? record = records[i];
                Pawn? pawn = record?.Pawn;
                if (record == null || pawn == null || pawn.Discarded)
                {
                    continue;
                }

                snapshot.Add(new MechanoidMechanitorRegistrySnapshotEntry(
                    pawn,
                    record.Origin,
                    ReferenceEquals(registry.mechanicalConsciousnessHost, pawn)));
            }

            return snapshot;
        }

        /// <summary>
        /// 开发者模式统一注册入口。同步由注册表与现有权威升格流程负责。
        /// </summary>
        public static bool TryRegisterFromDebug(Pawn? pawn)
        {
            GameComponent_MechanoidMechanitorRegistry? registry = CurrentRegistry;
            if (registry == null
                || pawn == null
                || pawn.health == null
                || pawn.health.Dead
                || pawn.Destroyed
                || pawn.Discarded
                || pawn.RaceProps == null
                || !pawn.RaceProps.IsMechanoid)
            {
                return false;
            }

            if (registry.FindRecordForPawn(pawn) != null)
            {
                return false;
            }

            if (MechanoidMechanitorRoleUtility.HasNativeMechanitorMarker(pawn))
            {
                if (!EnsureNativeMechanitorRecord(pawn) || !HasPersistentRecord(pawn))
                {
                    return false;
                }

                // 注册表已提交：后续同步异常只记日志，仍返回成功，避免“失败但已有记录”。
                try
                {
                    MechanoidMechanitorWorkAuthorizationUtility.GrantAndEnsureInfrastructure(pawn);
                }
                catch (Exception ex)
                {
                    Log.Error(
                        "[MAP-机械族机械师] 调试注册原生机械族机械师后状态同步失败：" +
                        $"phase=GrantAndEnsureInfrastructure，" +
                        $"pawn={pawn.LabelShort}（{pawn.ThingID}）：{ex}");
                }

                try
                {
                    MechanoidMechanitorRoleUtility.EnsureRoleState(pawn);
                }
                catch (Exception ex)
                {
                    Log.Error(
                        "[MAP-机械族机械师] 调试注册原生机械族机械师后状态同步失败：" +
                        $"phase=EnsureRoleState，" +
                        $"pawn={pawn.LabelShort}（{pawn.ThingID}）：{ex}");
                }

                try
                {
                    NotifyScenarioColonistDisplaysIfNeeded();
                }
                catch (Exception ex)
                {
                    Log.Error(
                        "[MAP-机械族机械师] 调试注册原生机械族机械师后状态同步失败：" +
                        $"phase=NotifyScenarioColonistDisplays，" +
                        $"pawn={pawn.LabelShort}（{pawn.ThingID}）：{ex}");
                }

                return HasPersistentRecord(pawn);
            }

            return MechanoidMechanitorRoleUtility.PromoteToAcquiredMechanoidMechanitor(pawn);
        }

        /// <summary>
        /// 开发者模式统一删除入口。由注册表删除记录并收尾身份健康状态与派生同步。
        /// </summary>
        public static bool TryUnregisterFromDebug(Pawn? pawn)
        {
            GameComponent_MechanoidMechanitorRegistry? registry = CurrentRegistry;
            if (registry == null || pawn == null)
            {
                return false;
            }

            MechanoidMechanitorRecord? record = registry.FindRecordForPawn(pawn);
            if (record == null)
            {
                return false;
            }

            MechanoidMechanitorOrigin origin = record.Origin;
            bool wasHost = ReferenceEquals(registry.mechanicalConsciousnessHost, pawn);

            // 原生/后天均撤销附属动态工作授权；单个注册表失败不阻止主记录删除。
            try
            {
                MechanoidMechanitorWorkAuthorizationUtility.RevokeGrantedAuthorizations(pawn);
            }
            catch (Exception ex)
            {
                Log.Error(
                    "[MAP-机械族机械师] 调试删除机械族机械师时撤销工作授权异常：" +
                    $"pawn={pawn.LabelShort}（{pawn.ThingID}）：{ex}");
            }

            registry.RemoveRecordForPawnInternal(pawn);
            registry.pendingMechanitorInitializations.Remove(pawn);

            if (wasHost)
            {
                registry.mechanicalConsciousnessHost = null;
            }

            try
            {
                HediffDef? consciousnessDef = GetMechanicalConsciousnessHediffDef();
                if (consciousnessDef != null)
                {
                    RemoveAllHediffsFromPawn(pawn, consciousnessDef, "机械意识");
                }

                if (origin == MechanoidMechanitorOrigin.Acquired)
                {
                    HediffDef? acquiredDef =
                        MechanoidMechanitorRoleUtility.GetAcquiredIdentityDef();
                    if (acquiredDef != null)
                    {
                        RemoveAllHediffsFromPawn(pawn, acquiredDef, "机械族机械师");
                    }
                }
                else if (origin == MechanoidMechanitorOrigin.Native)
                {
                    HediffDef? nativeDef = GetNativeMechanitorHediffDef();
                    if (nativeDef != null)
                    {
                        RemoveAllHediffsFromPawn(pawn, nativeDef, "先天机械族机械师");
                    }
                }

                registry.SynchronizeMechanicalConsciousnessHediff();

                // 尸体 InnerPawn 为 Destroyed，业务同步跳过；健康状态已在上方按 Origin 清理。
                if (!pawn.Destroyed && !pawn.Discarded)
                {
                    MechanoidMechanitorSelfWorkModeUtility.SyncSelfWorkModeEffects(pawn);
                    pawn.Notify_DisabledWorkTypesChanged();
                    PawnComponentsUtility.AddAndRemoveDynamicComponents(
                        pawn,
                        actAsIfSpawned: true);
                    pawn.mechanitor?.Notify_BandwidthChanged();
                }

                NotifyScenarioColonistDisplaysIfNeeded();
            }
            catch (Exception ex)
            {
                Log.Error(
                    "[MAP-机械族机械师] 调试删除机械族机械师记录后状态同步失败：" +
                    $"pawn={pawn.LabelShort}（{pawn.ThingID}）：{ex}");
            }

            return true;
        }

        public static bool EnsureNativeMechanitorRecord(Pawn? pawn)
        {
            GameComponent_MechanoidMechanitorRegistry? registry = CurrentRegistry;
            if (registry == null
                || pawn == null
                || pawn.Destroyed
                || !MechanoidMechanitorRoleUtility.HasNativeMechanitorMarker(pawn))
            {
                return false;
            }

            MechanoidMechanitorRecord? existing = registry.FindRecordForPawn(pawn);
            if (existing != null)
            {
                bool convertedToNative = existing.Origin != MechanoidMechanitorOrigin.Native;
                if (convertedToNative)
                {
                    existing.Origin = MechanoidMechanitorOrigin.Native;
                    registry.InvalidateDerivedCaches();
                    registry.SynchronizeAcquiredMechanitorHediffs();
                }

                registry.SynchronizeNativeMechanitorHediffs();
                return true;
            }

            registry.AddRecord(new MechanoidMechanitorRecord(
                pawn,
                MechanoidMechanitorOrigin.Native));
            registry.SynchronizeAcquiredMechanitorHediffs();
            registry.SynchronizeNativeMechanitorHediffs();
            return true;
        }

        /// <summary>
        /// 仅用于新 Pawn 生成事务失败、且该 Pawn 从未成为正式宿主时的注册表清理。
        /// </summary>
        /// <returns>
        /// 成功清理或确认无记录且非宿主时返回 true；宿主拒绝、注册表不可用或异常时返回 false。
        /// </returns>
        internal static bool RemoveFailedGeneratedMechanitor(Pawn? pawn)
        {
            bool rollbackAllowed = false;
            bool succeeded = false;
            try
            {
                if (pawn == null)
                {
                    return true;
                }

                if (IsMechanicalConsciousnessHost(pawn))
                {
                    Log.Error(
                        "[MAP-机械族机械师] 拒绝清理失败生成 Pawn：其已成为机械意识宿主，" +
                        $"pawn={pawn.LabelShort}（{pawn.ThingID}）。");
                    return false;
                }

                // 只有显式生成失败且宿主保护通过，才允许移除其他系统的派生记录。
                rollbackAllowed = true;
                GameComponent_MechanoidMechanitorRegistry? registry = CurrentRegistry;
                if (registry == null)
                {
                    return false;
                }

                // 缓存失效和派生同步也可能抛错，先移除初始化事件，避免留下永久重试。
                registry.pendingMechanitorInitializations.Remove(pawn);
                registry.RemoveRecordForPawnInternal(pawn);

                if (HasRecordForPawnIncludingDestroyed(pawn))
                {
                    Log.Error(
                        "[MAP-机械族机械师] 失败生成 Pawn 注册表清理验证失败：记录仍存在，" +
                        $"pawn={pawn.ThingID}，" +
                        $"pawnDestroyed={pawn.Destroyed}。");
                }
                else
                {
                    succeeded = true;
                }
            }
            catch (Exception ex)
            {
                Log.Error(
                    "[MAP-机械族机械师] 失败生成 Pawn 注册表清理异常：" +
                    $"pawn={pawn?.ThingID ?? "null"}：{ex}");
            }
            finally
            {
                if (rollbackAllowed && pawn != null)
                {
                    // 身份删除会同步派生来源，最后再清理，防止重新创建授权与刷新事件。
                    // 各套派生状态分别兜底，任一清理异常都不能覆盖原始生成异常。
                    try
                    {
                        if (!MechanoidMechanitorWorkAuthorizationUtility
                                .RemoveFailedGeneratedAuthorizations(pawn))
                            succeeded = false;
                    }
                    catch (Exception ex)
                    {
                        succeeded = false;
                        Log.Error("[MAP-机械族机械师] 失败生成 Pawn 工作授权清理异常："
                            + $"pawn={pawn.ThingID}：{ex}");
                    }

                    try
                    {
                        GameComponent_AutonomousMechRegistry.RemoveFailedGeneratedPawn(pawn);
                    }
                    catch (Exception ex)
                    {
                        succeeded = false;
                        Log.Error("[MAP-机械族机械师] 失败生成 Pawn 自律状态清理异常："
                            + $"pawn={pawn.ThingID}：{ex}");
                    }

                    try
                    {
                        GameComponent_MechanoidMechanitorScheduledRecharge.Current
                            ?.RemoveFailedGeneratedPawn(pawn);
                    }
                    catch (Exception ex)
                    {
                        succeeded = false;
                        Log.Error("[MAP-机械族机械师] 失败生成 Pawn 补电记录清理异常："
                            + $"pawn={pawn.ThingID}：{ex}");
                    }
                }
            }

            return succeeded;
        }

        /// <summary>
        /// 按引用查询机械师记录；包含已 Destroyed 的 Pawn，仅供失败事务清理与诊断使用。
        /// </summary>
        internal static bool HasRecordForPawnIncludingDestroyed(Pawn? pawn)
        {
            GameComponent_MechanoidMechanitorRegistry? registry = CurrentRegistry;
            if (registry == null || pawn == null)
            {
                return false;
            }

            return registry.FindRecordForPawn(pawn, cacheDuringLoad: false) != null;
        }

        internal static bool GrantAcquiredMechanitorIdentity(Pawn? pawn)
        {
            GameComponent_MechanoidMechanitorRegistry? registry = CurrentRegistry;
            if (registry == null || pawn == null || pawn.Destroyed)
            {
                return false;
            }

            if (!pawn.RaceProps.IsMechanoid
                || MechanoidMechanitorRoleUtility.HasNativeMechanitorMarker(pawn))
            {
                return false;
            }

            MechanoidMechanitorRecord? existing = registry.FindRecordForPawn(pawn);
            if (existing != null && existing.Origin == MechanoidMechanitorOrigin.Acquired)
            {
                try
                {
                    AcquiredMechanitorStateUtility.EnsureAcquiredMechanitorState(
                        pawn,
                        existing);
                }
                catch (Exception ex)
                {
                    LogAcquiredMechanitorStateFailure(
                        pawn,
                        existing,
                        hadExistingRecord: true,
                        phase: "已有后天机械师状态修复",
                        ex);
                    return false;
                }

                registry.SynchronizeAcquiredMechanitorHediffs();
                registry.SynchronizeNativeMechanitorHediffs();
                NotifyScenarioColonistDisplaysIfNeeded();
                return true;
            }

            if (!MechanoidMechanitorRoleUtility.CanBecomeAcquiredMechanoidMechanitor(pawn))
            {
                return false;
            }

            MechanoidMechanitorRecord record = new MechanoidMechanitorRecord(
                pawn,
                MechanoidMechanitorOrigin.Acquired);
            registry.AddRecord(record);

            try
            {
                AcquiredMechanitorStateUtility.EnsureAcquiredMechanitorState(pawn, record);
            }
            catch (Exception ex)
            {
                LogAcquiredMechanitorStateFailure(
                    pawn,
                    record,
                    hadExistingRecord: false,
                    phase: "新建后天机械师初始化",
                    ex);

                try
                {
                    registry.RollbackFailedNewAcquiredIdentity(pawn);
                }
                catch (Exception rollbackEx)
                {
                    Log.Error(
                        "[MAP-机械族机械师] 新建后天机械师初始化失败后回滚异常：" +
                        $"pawn={pawn.LabelShort}（{pawn.ThingID}）：{rollbackEx}");
                }

                return false;
            }

            registry.SynchronizeAcquiredMechanitorHediffs();
            registry.SynchronizeNativeMechanitorHediffs();
            NotifyScenarioColonistDisplaysIfNeeded();
            return true;
        }

        private static void LogAcquiredMechanitorStateFailure(
            Pawn pawn,
            MechanoidMechanitorRecord record,
            bool hadExistingRecord,
            string phase,
            Exception ex)
        {
            Log.Error(
                $"[MAP-机械族机械师] {phase}失败：" +
                $"pawn={pawn.LabelShort}（{pawn.ThingID}），" +
                $"hadExistingRecord={hadExistingRecord}，" +
                $"recordOrigin={record.Origin}：{ex}");
        }

        private void RollbackFailedNewAcquiredIdentity(Pawn pawn)
        {
            if (IsMechanicalConsciousnessHost(pawn))
            {
                Log.Error(
                    "[MAP-机械族机械师] 新建后天机械师初始化失败回滚中止：其为当前机械意识宿主，" +
                    $"pawn={pawn.LabelShort}（{pawn.ThingID}）。");
                return;
            }

            RemoveRecordForPawnInternal(pawn);
            pendingMechanitorInitializations.Remove(pawn);
        }

        private static void NotifyScenarioColonistDisplaysIfNeeded()
        {
            if (!GameComponent_MechanoidMechanitorScenarioState.IsEnabled)
            {
                return;
            }

            MechanoidMechanitorScenarioFreeColonistUtility.NotifyColonistDisplaysDirtyIfReady();
        }

        public static IEnumerable<Pawn> GetMechanicalConsciousnessCandidates()
        {
            GameComponent_MechanoidMechanitorRegistry? registry = CurrentRegistry;
            if (registry == null)
            {
                yield break;
            }

            for (int i = 0; i < registry.mechanitorRecords.Count; i++)
            {
                MechanoidMechanitorRecord record = registry.mechanitorRecords[i];
                Pawn? pawn = record.Pawn;
                if (pawn == null
                    || pawn.health == null
                    || pawn.health.Dead
                    || pawn.Destroyed
                    || !pawn.RaceProps.IsMechanoid
                    || pawn.Faction == null
                    || !pawn.Faction.IsPlayerSafe())
                {
                    continue;
                }

                yield return pawn;
            }
        }

        public static bool RegisterScenarioPawn(Pawn? pawn, bool promoteIfNeeded = true)
        {
            GameComponent_MechanoidMechanitorRegistry? registry = CurrentRegistry;
            if (registry == null
                || pawn == null
                || !MechanoidMechanitorScenarioUtility.IsScenarioActive)
            {
                return false;
            }

            if (!PrepareHost(pawn, promoteIfNeeded))
            {
                return false;
            }

            registry.mechanicalConsciousnessHost = pawn;
            FinalizeHostAssignment(pawn);
            registry.SynchronizeMechanicalConsciousnessHediff();
            return true;
        }

        internal static bool TryReplaceMechanicalConsciousnessHost(
            Pawn expectedCurrentHost,
            Pawn newHost)
        {
            GameComponent_MechanoidMechanitorRegistry? registry = CurrentRegistry;
            if (registry == null
                || !MechanoidMechanitorScenarioUtility.IsScenarioActive)
            {
                return false;
            }

            if (expectedCurrentHost == null
                || newHost == null
                || ReferenceEquals(expectedCurrentHost, newHost))
            {
                return false;
            }

            if (!ReferenceEquals(registry.mechanicalConsciousnessHost, expectedCurrentHost))
            {
                return false;
            }

            if (!CanHostMechanicalConsciousness(newHost))
            {
                return false;
            }

            MechanoidMechanitorRoleUtility.EnsureRoleState(newHost);
            if (!MechanoidMechanitorRoleUtility.IsMechanoidMechanitor(newHost))
            {
                return false;
            }

            MAPOverseerlessNodeUtility.ClearExternalOverseerIfNode(newHost);

            registry.mechanicalConsciousnessHost = newHost;

            try
            {
                registry.SynchronizeMechanicalConsciousnessHediff();
                NotifyScenarioColonistDisplaysIfNeeded();
            }
            catch (Exception ex)
            {
                Log.Error(
                    "[MAP-机械族机械师] 替换机械意识宿主后 post-commit 处理失败：" +
                    $"newHost={newHost.LabelShort}（{newHost.ThingID}），" +
                    $"oldHost={expectedCurrentHost.LabelShort}（{expectedCurrentHost.ThingID}）：{ex}");
            }

            return true;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                // 仅清理永久 Discarded；不得因 Destroyed/Dead 误删可复活尸体中的记录。
                RebuildRecordIndex();
            }
            else if (Scribe.mode == LoadSaveMode.LoadingVars)
            {
                awaitingLoadedRecordIndex = true;
                recordByPawn.Clear();
            }

            Scribe_Collections.Look(
                ref mechanitorRecords,
                "mechanitorRecords",
                LookMode.Deep);
            mechanitorRecords ??= new List<MechanoidMechanitorRecord>();
            Scribe_References.Look(
                ref mechanicalConsciousnessHost,
                "mechanicalConsciousnessHost");

            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                RebuildRecordIndex();

                // 读档后立即补齐 timetable，保证机械族机械师在进入首个游戏 Tick /
                // 打开 Schedule UI 之前已拥有合法 24 格。
                // 顺序必须在 RebuildRecordIndex 之后：recordByPawn 已重建，
                // IsMechanoidMechanitor 才能正确命中。详见 EnsureTimetableStateForAllRecords。
                EnsureTimetableStateForAllRecords();
            }
        }

        /// <summary>
        /// 读档 PostLoadInit 后遍历权威持久化记录，立即补齐 timetable。
        /// 必须在 RebuildRecordIndex 之后调用（recordByPawn 已重建，IsMechanoidMechanitor 才能命中）。
        /// </summary>
        private void EnsureTimetableStateForAllRecords()
        {
            for (int i = 0; i < mechanitorRecords.Count; i++)
            {
                MechanoidMechanitorRecord? record = mechanitorRecords[i];
                Pawn? pawn = record?.Pawn;
                if (record == null || pawn == null || pawn.Discarded)
                {
                    continue;
                }

                // Destroyed 尸体 InnerPawn 不适合补 tracker；EnsureTimetableState 内部对
                // Destroyed 也会因 IsMechanoidMechanitor 返回 false 而安全 no-op。
                // 活体（含死亡但可复活尸体）机械族机械师全部立即拥有合法 24 格 timetable。
                MechanoidMechanitorRoleUtility.EnsureTimetableState(pawn);
            }
        }

        public static void QueuePostSpawnInitialization(Pawn? pawn)
        {
            if (pawn == null || pawn.Destroyed)
            {
                return;
            }

            CurrentRegistry?.QueuePostSpawnInitializationInternal(pawn);
        }

        public override void GameComponentUpdate()
        {
            base.GameComponentUpdate();
            ProcessPendingMechanitorInitializations();
        }

        public override void StartedNewGame()
        {
            base.StartedNewGame();
            RebuildRecordIndex();
            TryRepairMechanicalConsciousnessHost();
        }

        public override void LoadedGame()
        {
            base.LoadedGame();
            RebuildRecordIndex();
            RestoreAcquiredRecordsAfterLoad();
            SynchronizeAcquiredMechanitorHediffs();
            SynchronizeNativeMechanitorHediffs();
            SynchronizeSelfWorkModeEffectsAfterLoad();
            TryRepairMechanicalConsciousnessHost();

            if (mechanicalConsciousnessHost != null
                && MechanoidMechanitorRoleUtility.IsMechanoidMechanitor(
                    mechanicalConsciousnessHost))
            {
                FinalizeHostAssignment(mechanicalConsciousnessHost);
            }

            SynchronizeMechanicalConsciousnessHediff();
        }

        private static bool PrepareHost(Pawn pawn, bool promoteIfNeeded)
        {
            if (pawn.health == null
                || pawn.health.Dead
                || pawn.Destroyed
                || !pawn.RaceProps.IsMechanoid
                || pawn.Faction == null
                || !pawn.Faction.IsPlayerSafe())
            {
                return false;
            }

            if (!MechanoidMechanitorRoleUtility.IsMechanoidMechanitor(pawn))
            {
                if (!promoteIfNeeded
                    || !MechanoidMechanitorRoleUtility
                        .PromoteToAcquiredMechanoidMechanitor(pawn))
                {
                    return false;
                }
            }

            MechanoidMechanitorRoleUtility.EnsureRoleState(pawn);
            return CanHostMechanicalConsciousness(pawn);
        }

        private static void FinalizeHostAssignment(Pawn pawn)
        {
            MechanoidMechanitorRoleUtility.EnsureRoleState(pawn);
            MAPOverseerlessNodeUtility.ClearExternalOverseerIfNode(pawn);
        }

        private void AddRecord(MechanoidMechanitorRecord record)
        {
            if (record.Pawn == null)
            {
                return;
            }

            mechanitorRecords.Add(record);
            recordByPawn[record.Pawn] = record;
            InvalidateDerivedCaches();
            GameComponent_MechanoidStoryDeparture.NotifyPlayerReturned(record.Pawn);
            GameComponent_MechanoidMechanitorFeatureManager.NotifyMechanitorRosterChanged();

            // 记录正式进入 Registry 后立即保证 timetable（在 recordByPawn 写入之后，
            // 确保 IsMechanoidMechanitor 能命中）。方法幂等，不会覆盖玩家已设置作息。
            MechanoidMechanitorRoleUtility.EnsureTimetableState(record.Pawn);
        }

        private void RemoveRecordForPawnInternal(Pawn pawn)
        {
            initializationRetryTicks.Remove(pawn);
            initializationFailureCounts.Remove(pawn);
            bool removed = false;
            for (int i = (mechanitorRecords?.Count ?? 0) - 1; i >= 0; i--)
            {
                MechanoidMechanitorRecord? record = mechanitorRecords![i];
                if (record != null && ReferenceEquals(record.Pawn, pawn))
                {
                    mechanitorRecords.RemoveAt(i);
                    removed = true;
                }
            }

            bool removedFromIndex = recordByPawn.Remove(pawn);
            InvalidateDerivedCaches();
            if (removed || removedFromIndex)
            {
                GameComponent_MechanoidMechanitorFeatureManager.NotifyMechanitorRosterChanged();
                // 注销或初始化回滚后撤销派生接收器，由其自身安全清理，保留真实启灵神经。
                MechanoidMechanitorPsycastUtility.SyncPsychicReceiver(pawn);
            }
        }

        /// <summary>
        /// 移除空记录、空 Pawn 引用，以及已经永久 Discarded 的 Pawn。
        /// 死亡、位于尸体中、未生成、远行队中或暂时离图的 Pawn 仍保留记录。
        /// 不可用 Destroyed 判断：尸体中的 InnerPawn 同样处于 Destroyed，但仍可复活。
        /// 永久清理应使用 Discarded。
        /// </summary>
        private bool CleanupRecords()
        {
            mechanitorRecords ??= new List<MechanoidMechanitorRecord>();
            int countBefore = mechanitorRecords.Count;

            for (int i = mechanitorRecords.Count - 1; i >= 0; i--)
            {
                MechanoidMechanitorRecord record = mechanitorRecords[i];
                if (record == null || record.Pawn == null || record.Pawn.Discarded)
                {
                    mechanitorRecords.RemoveAt(i);
                }
            }

            for (int i = mechanitorRecords.Count - 1; i >= 0; i--)
            {
                MechanoidMechanitorRecord record = mechanitorRecords[i];
                Pawn? pawn = record.Pawn;
                if (pawn == null)
                {
                    continue;
                }

                for (int j = i - 1; j >= 0; j--)
                {
                    if (ReferenceEquals(pawn, mechanitorRecords[j].Pawn))
                    {
                        mechanitorRecords.RemoveAt(i);
                        break;
                    }
                }
            }

            return mechanitorRecords.Count != countBefore;
        }

        private void RebuildRecordIndex()
        {
            bool removedRecords = CleanupRecords();
            bool saving = Scribe.mode == LoadSaveMode.Saving;
            if (saving && !removedRecords)
                return;

            var index = new Dictionary<Pawn, MechanoidMechanitorRecord>(mechanitorRecords.Count);
            for (int i = 0; i < mechanitorRecords.Count; i++)
            {
                MechanoidMechanitorRecord record = mechanitorRecords[i];
                Pawn? pawn = record.Pawn;
                // 排除永久 Discarded；尸体中的死亡 Pawn（Destroyed 但仍可复活）保留索引。
                if (pawn != null && !pawn.Discarded)
                {
                    index[pawn] = record;
                }
            }
            recordByPawn = index;
            awaitingLoadedRecordIndex = false;

            if (removedRecords)
            {
                GameComponent_MechanoidMechanitorFeatureManager.NotifyMechanitorRosterChanged();
            }
            if (saving)
            {
                // 标记活跃名单和节点分类失效，避免在写存档期间触发自律授权迁移。
                registeredMechanitorsReadOnlyCache = null;
                MAPMechanitorNodeUtility.InvalidateVanillaControlNodeProfileCache();
                return;
            }

            int previousActiveCount = CountActiveRegisteredInRecords();
            InvalidateDerivedCaches();

            int newActiveCount = CountActiveRegisteredInRecords();
            if (previousActiveCount != newActiveCount)
            {
                GameComponent_MechanoidMechanitorFeatureManager.NotifyMechanitorRosterChanged();
            }
        }

        private int CountActiveRegisteredInRecords()
        {
            int count = 0;
            for (int i = 0; i < mechanitorRecords.Count; i++)
            {
                Pawn? pawn = mechanitorRecords[i]?.Pawn;
                if (!IsPawnAliveAndInitialized(pawn))
                {
                    continue;
                }

                count++;
            }

            return count;
        }

        private void InvalidateDerivedCaches()
        {
            registeredMechanitorsCache = null;
            registeredMechanitorsReadOnlyCache = null;
            registeredMechanitorsCacheNeedsRetry = false;
        }

        /// <summary>
        /// Pawn 是否已足够初始化且活跃（health 已创建、未死亡、未销毁、未永久丢弃）。
        /// health == null 的半初始化 Pawn 视为“暂不可用”，缓存侧会标记重试而非永久排除。
        /// </summary>
        internal static bool IsPawnAliveAndInitialized(Pawn? pawn)
        {
            return pawn != null
                && !pawn.Destroyed
                && !pawn.Discarded
                && pawn.health != null
                && !pawn.health.Dead;
        }

        /// <summary>
        /// 活跃机械师缓存：排除 Dead / Destroyed（含尸体 InnerPawn）。
        /// 调试管理窗口必须改读持久化记录快照，不得仅依赖本缓存。
        /// </summary>
        private void EnsureRegisteredMechanitorsCache()
        {
            if (registeredMechanitorsReadOnlyCache != null
                && !registeredMechanitorsCacheNeedsRetry)
            {
                return;
            }

            registeredMechanitorsCache = new List<Pawn>();
            bool needsRetry = false;
            for (int i = 0; i < mechanitorRecords.Count; i++)
            {
                MechanoidMechanitorRecord? record = mechanitorRecords[i];
                Pawn? pawn = record?.Pawn;
                if (pawn == null)
                {
                    continue;
                }

                if (pawn.Destroyed || pawn.Discarded)
                {
                    continue;
                }

                if (pawn.health == null)
                {
                    // 半初始化 Pawn：安全跳过，并标记需要重试，避免其被永久排除在缓存之外。
                    needsRetry = true;
                    continue;
                }

                if (!pawn.health.Dead)
                {
                    registeredMechanitorsCache.Add(pawn);
                }
            }

            registeredMechanitorsCacheNeedsRetry = needsRetry;
            registeredMechanitorsReadOnlyCache =
                new ReadOnlyCollection<Pawn>(registeredMechanitorsCache);
        }

        private void SynchronizeSelfWorkModeEffectsAfterLoad()
        {
            for (int i = 0; i < mechanitorRecords.Count; i++)
            {
                MechanoidMechanitorRecord record = mechanitorRecords[i];
                Pawn? pawn = record.Pawn;
                if (pawn == null || pawn.Destroyed)
                {
                    continue;
                }

                CompMechanoidMechanitorSelfWorkModeUser? workModeComp =
                    CompMechanoidMechanitorSelfWorkModeUser.GetFor(pawn);
                workModeComp?.SyncSelfWorkModeEffectsFromAuthoritativeState();

                if (record.Origin == MechanoidMechanitorOrigin.Acquired
                    && MechanoidMechanitorSelfWorkModeUtility.HasSelfWorkMode(pawn))
                {
                    MechanoidMechanitorSelfWorkModeUtility.ApplyAcquiredSelfWorkMode(
                        pawn,
                        MechanoidMechanitorSelfWorkModeUtility.SanitizeWorkMode(
                            record.SelfWorkMode));
                }
            }
        }

        private MechanoidMechanitorRecord? FindRecordForPawn(Pawn pawn, bool cacheDuringLoad = true)
        {
            if (recordByPawn.TryGetValue(pawn, out MechanoidMechanitorRecord? indexed)
                || !awaitingLoadedRecordIndex)
            {
                return indexed;
            }

            // 自律能力迁移和先天登记可能先于本组件的 PostLoadInit，但已解析的记录应当可见。
            for (int i = 0; i < mechanitorRecords.Count; i++)
            {
                MechanoidMechanitorRecord candidate = mechanitorRecords[i];
                if (candidate != null && ReferenceEquals(candidate.Pawn, pawn))
                {
                    if (cacheDuringLoad && !pawn.Discarded)
                    {
                        recordByPawn[pawn] = candidate;
                    }

                    return candidate;
                }
            }

            return null;
        }

        private void RestoreAcquiredRecordsAfterLoad()
        {
            for (int i = 0; i < mechanitorRecords.Count; i++)
            {
                MechanoidMechanitorRecord record = mechanitorRecords[i];
                if (record.Origin != MechanoidMechanitorOrigin.Acquired
                    || record.Pawn == null
                    || record.Pawn.Destroyed)
                {
                    continue;
                }

                try
                {
                    AcquiredMechanitorStateUtility.EnsureAcquiredMechanitorState(
                        record.Pawn,
                        record);
                }
                catch (Exception ex)
                {
                    Log.Error(
                        "[MAP-机械族机械师] 读档恢复后天机械族机械师状态失败：" +
                        $"pawn={record.Pawn.LabelShort}（{record.Pawn.ThingID}）：{ex}");
                }
            }
        }

        private void QueuePostSpawnInitializationInternal(Pawn pawn)
        {
            pendingMechanitorInitializations.Add(pawn);
        }

        internal static void NotifyPawnLifeStateChanged(Pawn pawn)
        {
            GameComponent_MechanoidMechanitorRegistry? registry = CurrentRegistry;
            if (registry == null || !HasPersistentRecord(pawn)) return;
            registry.InvalidateDerivedCaches();
            GameComponent_MechanoidStoryDeparture.NotifyPlayerReturned(pawn);
            // 新生周期不继承上一生命周期的退避；死亡不删除持久身份。
            registry.initializationRetryTicks.Remove(pawn);
            registry.initializationFailureCounts.Remove(pawn);
            GameComponent_MechanoidMechanitorFeatureManager.NotifyMechanitorRosterChanged();
        }

        private void RestoreRegisteredIdentityState(Pawn pawn)
        {
            MechanoidMechanitorRecord? record = FindRecordForPawn(pawn);
            if (record == null) return;
            HediffDef? identityDef = record.Origin == MechanoidMechanitorOrigin.Acquired
                ? MechanoidMechanitorRoleUtility.GetAcquiredIdentityDef()
                : GetNativeMechanitorHediffDef();
            if (identityDef == null)
                throw new InvalidOperationException("机械师身份 HediffDef 缺失。");

            // 只恢复注册记录的派生状态，不能重新升格、导入人格或设置技能下限。
            EnsureSingleHediffOnPawn(pawn, identityDef, "机械族机械师");
            if (!pawn.health.hediffSet.HasHediff(identityDef))
                throw new InvalidOperationException("机械师身份健康状态未能恢复。");
            if (!IsPawnAliveAndInitialized(pawn)) return;
            GameComponent_AutonomousMechRegistry.NotifyPawnLifecycle(pawn);
            pawn.Notify_DisabledWorkTypesChanged();
        }

        private void ProcessPendingMechanitorInitializations()
        {
            if (Scribe.mode != LoadSaveMode.Inactive
                || MechanoidMechanitorPostLoadSafetyCoordinator.LoadInProgress)
                return;

            if (pendingMechanitorInitializations.Count == 0)
            {
                return;
            }

            if (LongEventHandler.AnyEventNowOrWaiting)
            {
                return;
            }

            int currentTick = Find.TickManager?.TicksGame ?? 0;
            List<Pawn> pending = new List<Pawn>(pendingMechanitorInitializations);
            for (int i = 0; i < pending.Count; i++)
            {
                Pawn pawn = pending[i];
                if (pawn == null || pawn.Destroyed || pawn.Discarded)
                {
                    if (pawn != null)
                    {
                        pendingMechanitorInitializations.Remove(pawn);
                        initializationRetryTicks.Remove(pawn);
                        initializationFailureCounts.Remove(pawn);
                    }
                    continue;
                }

                if (initializationRetryTicks.TryGetValue(pawn, out int retryTick)
                    && currentTick < retryTick)
                    continue;
                pendingMechanitorInitializations.Remove(pawn);

                if (pawn.health == null)
                {
                    // 半初始化：保留待处理，由下一次 GameComponentUpdate 重试，不视为永久失败。
                    pendingMechanitorInitializations.Add(pawn);
                    continue;
                }

                if (pawn.health.Dead
                    || pawn.Faction == null
                    || !pawn.Faction.IsPlayerSafe())
                {
                    initializationRetryTicks.Remove(pawn);
                    initializationFailureCounts.Remove(pawn);
                    continue;
                }
                string phase = "恢复身份与工作资格";
                try
                {
                    // 在科研/能力查询前失效；离图复活同样改变活跃名单。
                    InvalidateDerivedCaches();
                    RestoreRegisteredIdentityState(pawn);
                    if (IsPawnAliveAndInitialized(pawn))
                    {
                        phase = "补齐能力基础设施";
                        MechanoidMechanitorCapabilityLifecycleUtility.EnsureInfrastructure(pawn);
                        if (MAPMechanitorNodeUtility.IsMechanitorNodeController(pawn))
                        {
                            phase = "恢复机械师控制组与科研状态";
                            if (!pawn.Spawned || pawn.Map == null)
                            {
                                MAPMechanitorNodeLifecycleUtility.EnsureBasicTrackers(pawn);
                                MAPMechanitorNodeLifecycleUtility.RepairMissingControlGroups(pawn);
                                GameComponent_MechanoidMechanitorFeatureManager.NotifyMechanitorInitialized(pawn);
                            }
                            else
                            {
                                MAPMechanitorInitializationUtility.FinalizeNow(pawn);
                            }
                        }
                        phase = "刷新技能禁用缓存";
                        pawn.Notify_DisabledWorkTypesChanged();
                    }
                    initializationRetryTicks.Remove(pawn);
                    initializationFailureCounts.Remove(pawn);
                }
                catch (Exception ex)
                {
                    int failures = initializationFailureCounts.TryGetValue(pawn, out int previous)
                        ? Math.Min(previous + 1, 7) : 1;
                    initializationFailureCounts[pawn] = failures;
                    int delay = failures <= 3 ? 60 : failures <= 6 ? 600 : 60000;
                    initializationRetryTicks[pawn] = currentTick + delay;
                    pendingMechanitorInitializations.Add(pawn);
                    MechanoidMechanitorRecord? record = FindRecordForPawn(pawn);
                    Log.Error("[MAP-机械族机械师] 机械师初始化失败，已延迟重试："
                        + $"pawn={pawn.ThingID}，phase={phase}，origin={record?.Origin}，"
                        + $"mapped={record?.HasMappedPersonality}，skillsPresent={pawn.skills != null}，"
                        + $"retryTicks={delay}：{ex}");
                }
            }
        }

        private void TryRepairMechanicalConsciousnessHost()
        {
            if (!MechanoidMechanitorScenarioUtility.IsScenarioActive)
            {
                mechanicalConsciousnessHost = null;
                return;
            }

            if (mechanicalConsciousnessHost != null)
            {
                return;
            }

            Pawn? fallback = null;
            for (int i = 0; i < mechanitorRecords.Count; i++)
            {
                MechanoidMechanitorRecord record = mechanitorRecords[i];
                Pawn? pawn = record.Pawn;
                if (pawn == null
                    || pawn.health == null
                    || pawn.health.Dead
                    || pawn.Destroyed
                    || !pawn.RaceProps.IsMechanoid
                    || pawn.Faction == null
                    || !pawn.Faction.IsPlayerSafe())
                {
                    continue;
                }

                if (record.Origin == MechanoidMechanitorOrigin.Native)
                {
                    fallback = pawn;
                    break;
                }

                if (fallback == null && record.Origin == MechanoidMechanitorOrigin.Acquired)
                {
                    fallback = pawn;
                }
            }

            if (fallback == null)
            {
                return;
            }

            mechanicalConsciousnessHost = fallback;
        }

        private static HediffDef? GetMechanicalConsciousnessHediffDef()
        {
            return cachedMechanicalConsciousnessHediffDef ??=
                DefDatabase<HediffDef>.GetNamedSilentFail(MechanicalConsciousnessHediffDefName);
        }

        private static HediffDef? GetNativeMechanitorHediffDef()
        {
            return cachedNativeMechanitorHediffDef ??=
                DefDatabase<HediffDef>.GetNamedSilentFail(NativeMechanitorHediffDefName);
        }

        internal static bool HasMechanitorIdentityHediff(HediffSet hediffSet)
        {
            HediffDef? native = GetNativeMechanitorHediffDef();
            HediffDef? acquired = MechanoidMechanitorRoleUtility.GetAcquiredIdentityDef();
            foreach (Hediff hediff in hediffSet.hediffs)
            {
                if (hediff.def == native || hediff.def == acquired)
                    return true;
            }
            return false;
        }

        private void SynchronizeAcquiredMechanitorHediffs()
        {
            if (Current.Game == null)
            {
                return;
            }

            try
            {
                HediffDef? def = MechanoidMechanitorRoleUtility.GetAcquiredIdentityDef();
                if (def == null)
                {
                    Log.Error(
                        "[MAP-机械族机械师] 后天机械族机械师健康状态同步失败：未找到 HediffDef " +
                        "MAP_AcquiredMechanoidMechanitor。");
                    return;
                }

                for (int i = 0; i < mechanitorRecords.Count; i++)
                {
                    MechanoidMechanitorRecord? record = mechanitorRecords[i];
                    if (record == null)
                    {
                        continue;
                    }

                    Pawn? pawn = record.Pawn;
                    if (pawn == null || pawn.Destroyed)
                    {
                        continue;
                    }

                    if (record.Origin == MechanoidMechanitorOrigin.Acquired)
                    {
                        EnsureSingleHediffOnPawn(pawn, def, "机械族机械师");
                    }
                    else
                    {
                        RemoveAllHediffsFromPawn(pawn, def, "机械族机械师");
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error(
                    "[MAP-机械族机械师] 后天机械族机械师健康状态同步异常：" +
                    $"{ex}");
            }
        }

        private void SynchronizeNativeMechanitorHediffs()
        {
            if (Current.Game == null)
            {
                return;
            }

            try
            {
                HediffDef? def = GetNativeMechanitorHediffDef();
                if (def == null)
                {
                    Log.Error(
                        "[MAP-机械族机械师] 先天机械族机械师健康状态同步失败：未找到 HediffDef " +
                        $"{NativeMechanitorHediffDefName}。");
                    return;
                }

                for (int i = 0; i < mechanitorRecords.Count; i++)
                {
                    MechanoidMechanitorRecord? record = mechanitorRecords[i];
                    if (record == null)
                    {
                        continue;
                    }

                    Pawn? pawn = record.Pawn;
                    if (pawn == null || pawn.Destroyed)
                    {
                        continue;
                    }

                    if (record.Origin == MechanoidMechanitorOrigin.Native)
                    {
                        EnsureSingleHediffOnPawn(pawn, def, "先天机械族机械师");
                    }
                    else
                    {
                        RemoveAllHediffsFromPawn(pawn, def, "先天机械族机械师");
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error(
                    "[MAP-机械族机械师] 先天机械族机械师健康状态同步异常：" +
                    $"{ex}");
            }
        }

        private void SynchronizeMechanicalConsciousnessHediff()
        {
            if (Current.Game == null)
            {
                return;
            }

            try
            {
                HediffDef? def = GetMechanicalConsciousnessHediffDef();
                if (def == null)
                {
                    Log.Error(
                        "[MAP-机械族机械师] 机械意识健康状态同步失败：未找到 HediffDef " +
                        $"{MechanicalConsciousnessHediffDefName}。");
                    return;
                }

                Pawn? host = mechanicalConsciousnessHost;
                if (host != null && !host.Destroyed)
                {
                    EnsureSingleHediffOnPawn(host, def, "机械意识");
                }

                // 轨道数据网络完成后，机械意识不再由唯一载体独占，
                // 而是分发给所有存活且完成初始化的注册机械族机械师。
                // mechanicalConsciousnessHost 字段本身的含义不变：
                // 它仍然只表示旧意识转移流程中的主要载体身份。
                bool distributeToAll =
                    ResearchFeatureUnlockUtility.IsOrbitalDataNetworkUnlocked();

                List<Pawn> changedPawns = new List<Pawn>();
                for (int i = 0; i < mechanitorRecords.Count; i++)
                {
                    MechanoidMechanitorRecord? record = mechanitorRecords[i];
                    Pawn? pawn = record?.Pawn;
                    if (pawn == null || pawn.Destroyed)
                    {
                        continue;
                    }

                    if (distributeToAll)
                    {
                        // 死亡、销毁或半初始化的 Pawn 不参与分发，也不强行刷新其健康状态。
                        if (!IsPawnAliveAndInitialized(pawn))
                        {
                            continue;
                        }

                        if (EnsureSingleHediffOnPawn(pawn, def, "机械意识"))
                        {
                            changedPawns.Add(pawn);
                        }

                        continue;
                    }

                    if (ReferenceEquals(pawn, host))
                    {
                        EnsureSingleHediffOnPawn(pawn, def, "机械意识");
                    }
                    else if (RemoveAllHediffsFromPawn(pawn, def, "机械意识"))
                    {
                        changedPawns.Add(pawn);
                    }
                }

                for (int i = 0; i < changedPawns.Count; i++)
                {
                    Pawn pawn = changedPawns[i];
                    if (!IsPawnAliveAndInitialized(pawn))
                    {
                        continue;
                    }

                    DynamicConsciousnessBonusUtility.RefreshForPawn(pawn);
                }
            }
            catch (Exception ex)
            {
                Pawn? host = mechanicalConsciousnessHost;
                Log.Error(
                    "[MAP-机械族机械师] 机械意识健康状态同步异常：" +
                    $"currentHost={host?.LabelShort ?? "null"}（{host?.ThingID ?? "null"}）：{ex}");
            }
        }

        /// <returns>本次是否新添加了该健康状态。</returns>
        private static bool EnsureSingleHediffOnPawn(
            Pawn pawn,
            HediffDef def,
            string contextLabel)
        {
            if (pawn.health?.hediffSet == null)
            {
                return false;
            }

            Hediff? keeper = null;
            List<Hediff> hediffs = pawn.health.hediffSet.hediffs;
            for (int i = hediffs.Count - 1; i >= 0; i--)
            {
                Hediff? hediff = hediffs[i];
                if (hediff?.def != def)
                {
                    continue;
                }

                if (keeper == null)
                {
                    keeper = hediff;
                    continue;
                }

                try
                {
                    pawn.health.RemoveHediff(hediff);
                }
                catch (Exception ex)
                {
                    Log.Error(
                        $"[MAP-机械族机械师] 移除重复{contextLabel}健康状态失败：" +
                        $"pawn={pawn.LabelShort}（{pawn.ThingID}），" +
                        $"hediffDef={def.defName}：{ex}");
                }
            }

            if (keeper != null)
            {
                return false;
            }

            try
            {
                pawn.health.AddHediff(def);
                return true;
            }
            catch (Exception ex)
            {
                Log.Error(
                    $"[MAP-机械族机械师] 添加{contextLabel}健康状态失败：" +
                    $"pawn={pawn.LabelShort}（{pawn.ThingID}），" +
                    $"hediffDef={def.defName}：{ex}");
                return false;
            }
        }

        /// <returns>本次是否至少移除了一个该健康状态。</returns>
        private static bool RemoveAllHediffsFromPawn(
            Pawn pawn,
            HediffDef def,
            string contextLabel)
        {
            if (pawn.health?.hediffSet == null)
            {
                return false;
            }

            bool removedAny = false;
            List<Hediff> hediffs = pawn.health.hediffSet.hediffs;
            for (int i = hediffs.Count - 1; i >= 0; i--)
            {
                Hediff? hediff = hediffs[i];
                if (hediff?.def != def)
                {
                    continue;
                }

                try
                {
                    pawn.health.RemoveHediff(hediff);
                    removedAny = true;
                }
                catch (Exception ex)
                {
                    Log.Error(
                        $"[MAP-机械族机械师] 移除{contextLabel}健康状态失败：" +
                        $"pawn={pawn.LabelShort}（{pawn.ThingID}），" +
                        $"hediffDef={def.defName}：{ex}");
                }
            }

            return removedAny;
        }
    }
}
