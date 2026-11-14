using System;
using System.Collections.Generic;
using MAP_MechanoidMechanitor.Scenarios;
using RimWorld;
using Verse;

namespace MAP_MechanoidMechanitor
{
    public sealed class GameComponent_MechanoidMechanitorFeatureManager : GameComponent
    {
        private const int UnlockStateSafetyCheckIntervalTicks = 60000;

        private const int ForcedSyncShortRetryIntervalTicks = 60;
        private const int ForcedSyncMediumRetryIntervalTicks = 600;
        private const int ForcedSyncLongRetryIntervalTicks = 60000;
        private const int ForcedSyncShortStageMaxFailures = 3;
        private const int ForcedSyncMediumStageMaxFailures = 6;

        private const int DynamicConsciousnessRefreshShortRetryIntervalTicks = 60;
        private const int DynamicConsciousnessRefreshMediumRetryIntervalTicks = 600;
        private const int DynamicConsciousnessRefreshLongRetryIntervalTicks = 60000;
        private const int DynamicConsciousnessRefreshShortStageMaxFailures = 3;
        private const int DynamicConsciousnessRefreshMediumStageMaxFailures = 6;

        private const int PendingPawnSyncShortRetryIntervalTicks = 60;
        private const int PendingPawnSyncMediumRetryIntervalTicks = 600;
        private const int PendingPawnSyncLongRetryIntervalTicks = 60000;
        private const int PendingPawnSyncShortStageMaxFailures = 3;
        private const int PendingPawnSyncMediumStageMaxFailures = 6;

        private const string AbilityUnlockLetterTitleKey =
            "MAP_MechanoidMechanitor.Justice.Unlock.Ability.Letter.Title";
        private const string AbilityUnlockLetterSpecialScenarioTextKey =
            "MAP_MechanoidMechanitor.Justice.Unlock.Ability.Letter.SpecialScenario.Text";
        private const string AbilityUnlockLetterJusticeOnlyTextKey =
            "MAP_MechanoidMechanitor.Justice.Unlock.Ability.Letter.JusticeOnly.Text";
        private const string FeatureUnlockLetterTitleKey =
            "MAP_MechanoidMechanitor.Justice.Unlock.Feature.Letter.Title";
        private const string FeatureUnlockLetterTextKey =
            "MAP_MechanoidMechanitor.Justice.Unlock.Feature.Letter.Text";

        private bool pendingForcedSync;
        private bool pendingDynamicConsciousnessRefresh;
        private readonly HashSet<Pawn> pendingPawnSyncs = new HashSet<Pawn>();
        private HashSet<string> pendingUnlockLetterIds = new HashSet<string>();
        private HashSet<string> pendingFeatureUnlockLetterIds = new HashSet<string>();
        private readonly HashSet<string> attemptedAbilityUnlockLetterIdsThisSession =
            new HashSet<string>();
        private readonly HashSet<string> attemptedFeatureUnlockLetterIdsThisSession =
            new HashSet<string>();
        private Dictionary<string, bool>? lastKnownUnlockStates;
        private Dictionary<string, bool>? lastKnownFeatureUnlockStates;
        private int nextUnlockStateSafetyCheckTick;
        private int nextForcedSyncAttemptTick;
        private int forcedSyncFailureCount;
        private string? lastForcedSyncFailureSignature;
        private int dynamicConsciousnessRefreshFailureCount;
        private int nextDynamicConsciousnessRefreshAttemptTick;
        private int pendingPawnSyncFailureCount;
        private int nextPendingPawnSyncAttemptTick;

        public GameComponent_MechanoidMechanitorFeatureManager(Game game)
        {
        }

        private static GameComponent_MechanoidMechanitorFeatureManager? CurrentManager
        {
            get
            {
                if (Current.Game == null)
                {
                    return null;
                }

                return Current.Game
                    .GetComponent<GameComponent_MechanoidMechanitorFeatureManager>();
            }
        }

        public static void NotifyResearchProjectFinished()
        {
            CurrentManager?.OnResearchProjectFinished();
        }

        /// <summary>
        /// 机械族机械师注册数量可能变化时调用。仅设置 pending，由 GameComponentUpdate 在安全时合并刷新。
        /// </summary>
        public static void NotifyMechanitorRosterChanged()
        {
            GameComponent_MechanoidMechanitorFeatureManager? manager = CurrentManager;
            if (manager == null)
            {
                return;
            }

            // 新 pending：允许立即处理。已有 pending（含失败退避中）：保留重试时间，避免连续通知绕过节流。
            if (!manager.pendingDynamicConsciousnessRefresh)
            {
                manager.nextDynamicConsciousnessRefreshAttemptTick = 0;
            }

            manager.pendingDynamicConsciousnessRefresh = true;
        }

        public static void NotifyMechanitorInitialized(Pawn? pawn)
        {
            if (!GameComponent_MechanoidMechanitorRegistry.IsPawnAliveAndInitialized(pawn))
            {
                return;
            }

            GameComponent_MechanoidMechanitorFeatureManager? manager = CurrentManager;
            if (manager == null)
            {
                return;
            }

            if (manager.IsSyncEnvironmentSafe())
            {
                try
                {
                    SyncPawnResearchState(pawn!);
                }
                catch (Exception ex)
                {
                    // 立即同步失败：并入 pending，不向初始化调用链传播异常。
                    manager.pendingPawnSyncs.Add(pawn!);
                    TickManager? tickManager = Find.TickManager;
                    int ticksGame = tickManager?.TicksGame ?? 0;
                    manager.SchedulePendingPawnSyncRetry(ticksGame);
                    Log.Error(
                        "[MAP-机械族机械师] 机械师初始化时科研能力同步失败，已加入待处理队列并进入分级退避重试：" +
                        $"pawn={pawn!.LabelShort}（{pawn.ThingID}）：{ex}");
                }

                return;
            }

            // 环境暂不安全：入队但不计为同步失败。
            manager.EnqueuePendingPawnSync(pawn!);
        }

        /// <summary>
        /// 单个 Pawn 的科研状态同步共同入口。
        /// 立即同步路径与 pendingPawnSyncs 重试路径必须都走这里，
        /// 避免出现“重试时只同步能力而遗漏轨道数据网络”的分歧。
        /// </summary>
        private static void SyncPawnResearchState(Pawn pawn)
        {
            // 新正义可能尚未入图；先完成一次初始技能，避免随后入图覆盖轨道备份。
            CompCommanderSkills? initialSkills = pawn.GetComp<CompCommanderSkills>();
            if (initialSkills != null && !initialSkills.EnsureInitialSkillsOnce())
                throw new InvalidOperationException("[MAP-机械族机械师] 科研同步前的初始技能配置尚未完成。");
            ManagedResearchAbilitySyncUtility.SyncPawn(pawn);

            // 轨道数据网络：合并新机械师技能、下发历史备份、统一兴趣并同步机械意识。
            if (!OrbitalDataNetworkSkillSyncUtility.SyncForNewMechanitor(pawn))
            {
                // 该同步入口会自行记录具体失败项并返回 false。
                // 向外抛出统一异常，使立即同步与 pending 重试路径沿用管理器既有的失败处理。
                throw new InvalidOperationException(
                    "[MAP-机械族机械师] 单个机械族机械师的轨道数据网络状态同步未完全成功。");
            }

            if (GameComponent_MechanoidMechanitorRegistry.IsPawnAliveAndInitialized(pawn))
            {
                DynamicConsciousnessBonusUtility.RefreshForPawn(pawn);
            }
        }

        public override void StartedNewGame()
        {
            base.StartedNewGame();
            CaptureAbilityUnlockStates();
            CaptureFeatureUnlockStates();
            pendingForcedSync = true;
            attemptedAbilityUnlockLetterIdsThisSession.Clear();
            attemptedFeatureUnlockLetterIdsThisSession.Clear();
            ResetForcedSyncRetryState();
            ResetDynamicConsciousnessRefreshRetryState();
            ResetPendingPawnSyncRetryState();
            ScheduleNextUnlockStateSafetyCheck();
        }

        public override void LoadedGame()
        {
            base.LoadedGame();
            CaptureAbilityUnlockStates();
            CaptureFeatureUnlockStates();
            pendingForcedSync = true;
            // attempted 仅会话态；pending 由存档保留，待首次强制全量同步成功后再试发一次。
            attemptedAbilityUnlockLetterIdsThisSession.Clear();
            attemptedFeatureUnlockLetterIdsThisSession.Clear();
            ResetForcedSyncRetryState();
            ResetDynamicConsciousnessRefreshRetryState();
            ResetPendingPawnSyncRetryState();
            ScheduleNextUnlockStateSafetyCheck();
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(
                ref pendingUnlockLetterIds,
                "pendingAbilityUnlockLetterIds",
                LookMode.Value);
            Scribe_Collections.Look(
                ref pendingFeatureUnlockLetterIds,
                "pendingFeatureUnlockLetterIds",
                LookMode.Value);

            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                pendingUnlockLetterIds ??= new HashSet<string>();
                pendingFeatureUnlockLetterIds ??= new HashSet<string>();
                SanitizePendingLetterIds(pendingUnlockLetterIds);
                SanitizePendingLetterIds(pendingFeatureUnlockLetterIds);
            }
        }

        public override void GameComponentUpdate()
        {
            base.GameComponentUpdate();

            TickManager? tickManager = Find.TickManager;
            if (tickManager == null)
            {
                // TickManager 暂不可用：不执行同步/安全检查，不清除 pending，不改失败与排程。
                return;
            }

            // 仅在存在已到期任务时才做完整环境检查；退避等待期间快速返回。
            if (!HasDueWork(tickManager))
            {
                return;
            }

            if (!IsSyncEnvironmentSafe())
            {
                return;
            }

            if (pendingForcedSync)
            {
                TryProcessPendingForcedSync();
            }

            // 全量同步的失败退避不得阻塞独立队列；各队列仍使用自己的到期时间。
            ProcessPendingPawnSyncs();
            ProcessPendingDynamicConsciousnessRefresh();
            if (!pendingForcedSync)
            {
                TryRunUnlockStateSafetyCheck();
            }
        }

        /// <summary>
        /// 是否存在本帧可尝试执行的到期任务。全量同步与独立队列分别检查到期时间。
        /// </summary>
        private bool HasDueWork(TickManager tickManager)
        {
            int ticksGame = tickManager.TicksGame;

            if (pendingForcedSync && ticksGame >= nextForcedSyncAttemptTick)
            {
                return true;
            }

            if (pendingPawnSyncs.Count > 0
                && ticksGame >= nextPendingPawnSyncAttemptTick)
            {
                return true;
            }

            if (pendingDynamicConsciousnessRefresh
                && ticksGame >= nextDynamicConsciousnessRefreshAttemptTick)
            {
                return true;
            }

            return !pendingForcedSync && ticksGame >= nextUnlockStateSafetyCheckTick;
        }

        private void TryProcessPendingForcedSync()
        {
            TickManager? tickManager = Find.TickManager;
            int ticksGame = tickManager?.TicksGame ?? 0;
            if (ticksGame < nextForcedSyncAttemptTick)
            {
                return;
            }

            if (TryPerformForcedFullSync())
            {
                pendingForcedSync = false;
                pendingPawnSyncs.Clear();
                ScheduleNextUnlockStateSafetyCheck();
                SendPendingUnlockLetters();
            }

            // 失败时由 TryPerformForcedFullSync 内统一计数、排程与日志，此处不再重复处理。
        }

        private bool TryPerformForcedFullSync()
        {
            try
            {
                CaptureAbilityUnlockStates();
                CaptureFeatureUnlockStates();
                ManagedResearchAbilitySyncUtility.SyncAllRelevantPawns();

                // 全量同步前清除 pending；失败时恢复原 pending。同步过程中新置位的请求予以保留。
                bool hadPendingConsciousnessRefresh = pendingDynamicConsciousnessRefresh;
                pendingDynamicConsciousnessRefresh = false;
                if (!ManagedResearchFeatureSyncUtility.SyncAllFeatures())
                {
                    if (hadPendingConsciousnessRefresh)
                    {
                        pendingDynamicConsciousnessRefresh = true;
                    }

                    throw new InvalidOperationException(
                        "一个或多个受管理特性同步失败。");
                }

                if (forcedSyncFailureCount > 0)
                {
                    Log.Message(
                        "[MAP-机械族机械师] 受管理科研能力/特性全量同步已恢复。");
                }

                ResetForcedSyncRetryState();
                // SyncAllFeatures 已含动态意识刷新；仅清除失败退避状态，不覆盖同步中新产生的 pending。
                ResetDynamicConsciousnessRefreshRetryState();
                // SyncAllRelevantPawns 已同步相关能力；仅清除单 Pawn pending 退避状态，不清空集合。
                ResetPendingPawnSyncRetryState();
                return true;
            }
            catch (Exception ex)
            {
                TickManager? tickManager = Find.TickManager;
                int ticksGame = tickManager?.TicksGame ?? 0;
                ScheduleForcedSyncRetry(ticksGame, ex);
                return false;
            }
        }

        private void ResetForcedSyncRetryState()
        {
            forcedSyncFailureCount = 0;
            nextForcedSyncAttemptTick = 0;
            lastForcedSyncFailureSignature = null;
        }

        private void ScheduleForcedSyncRetry(int currentTick, Exception exception)
        {
            forcedSyncFailureCount++;
            pendingForcedSync = true;

            int retryIntervalTicks;
            if (forcedSyncFailureCount <= ForcedSyncShortStageMaxFailures)
            {
                retryIntervalTicks = ForcedSyncShortRetryIntervalTicks;
            }
            else if (forcedSyncFailureCount <= ForcedSyncMediumStageMaxFailures)
            {
                retryIntervalTicks = ForcedSyncMediumRetryIntervalTicks;
            }
            else
            {
                retryIntervalTicks = ForcedSyncLongRetryIntervalTicks;
            }

            nextForcedSyncAttemptTick = currentTick + retryIntervalTicks;
            LogForcedSyncFailure(exception, retryIntervalTicks);
        }

        private static string BuildForcedSyncFailureSignature(Exception exception)
        {
            Exception root = exception;
            while (root.InnerException != null)
            {
                root = root.InnerException;
            }

            return root.GetType().FullName + ": " + (root.Message ?? string.Empty);
        }

        private void LogForcedSyncFailure(Exception exception, int retryIntervalTicks)
        {
            string signature = BuildForcedSyncFailureSignature(exception);
            if (forcedSyncFailureCount == 1
                || !string.Equals(
                    lastForcedSyncFailureSignature, signature, StringComparison.Ordinal))
            {
                Log.Error(
                    "[MAP-机械族机械师] 受管理科研能力/特性全量同步失败，已进入分级退避重试："
                    + exception);
                lastForcedSyncFailureSignature = signature;
            }

            if (forcedSyncFailureCount == ForcedSyncShortStageMaxFailures + 1)
            {
                Log.Warning(
                    "[MAP-机械族机械师] 强制全量同步已连续失败 " +
                    $"{forcedSyncFailureCount} 次，进入中期退避，下次重试间隔 {retryIntervalTicks} tick。");
            }
            else if (forcedSyncFailureCount == ForcedSyncMediumStageMaxFailures + 1)
            {
                Log.Warning(
                    "[MAP-机械族机械师] 强制全量同步已连续失败 " +
                    $"{forcedSyncFailureCount} 次，进入长期退避，下次重试间隔 {retryIntervalTicks} tick。");
            }
        }

        private void ProcessPendingPawnSyncs()
        {
            if (pendingPawnSyncs.Count == 0)
            {
                ResetPendingPawnSyncRetryState();
                return;
            }

            TickManager? tickManager = Find.TickManager;
            if (tickManager == null)
            {
                // TickManager 暂不可用：保留整个 pending 集合，不视为失败。
                return;
            }

            int ticksGame = tickManager.TicksGame;
            if (ticksGame < nextPendingPawnSyncAttemptTick)
            {
                return;
            }

            // 先复制再清空：同步过程中的新请求可留在原集合。
            List<Pawn> toSync = new List<Pawn>(pendingPawnSyncs);
            pendingPawnSyncs.Clear();

            bool anySyncFailed = false;
            for (int i = 0; i < toSync.Count; i++)
            {
                Pawn pawn = toSync[i];
                if (!GameComponent_MechanoidMechanitorRegistry.IsPawnAliveAndInitialized(pawn))
                {
                    continue;
                }

                try
                {
                    SyncPawnResearchState(pawn);
                }
                catch (Exception ex)
                {
                    // 失败回填直接 Add，避免经入队辅助方法因“集合为空”而重置连续失败次数。
                    pendingPawnSyncs.Add(pawn);
                    anySyncFailed = true;
                    Log.Error(
                        "[MAP-机械族机械师] 待处理 Pawn 同步异常：" +
                        $"pawn={pawn.LabelShort}（{pawn.ThingID}）：{ex}");
                }
            }

            if (anySyncFailed)
            {
                SchedulePendingPawnSyncRetry(ticksGame);
            }
            else
            {
                ResetPendingPawnSyncRetryState();
            }
        }

        /// <summary>
        /// 环境不安全时的入队。集合从空变为非空时清除旧退避，使其可立即处理。
        /// 失败回填不要调用本方法。
        /// </summary>
        private void EnqueuePendingPawnSync(Pawn pawn)
        {
            bool wasEmpty = pendingPawnSyncs.Count == 0;
            pendingPawnSyncs.Add(pawn);
            if (wasEmpty)
            {
                ResetPendingPawnSyncRetryState();
            }
        }

        private void ResetPendingPawnSyncRetryState()
        {
            pendingPawnSyncFailureCount = 0;
            nextPendingPawnSyncAttemptTick = 0;
        }

        private void SchedulePendingPawnSyncRetry(int currentTick)
        {
            pendingPawnSyncFailureCount++;
            int retryIntervalTicks;
            if (pendingPawnSyncFailureCount <= PendingPawnSyncShortStageMaxFailures)
            {
                retryIntervalTicks = PendingPawnSyncShortRetryIntervalTicks;
            }
            else if (pendingPawnSyncFailureCount <= PendingPawnSyncMediumStageMaxFailures)
            {
                retryIntervalTicks = PendingPawnSyncMediumRetryIntervalTicks;
            }
            else
            {
                retryIntervalTicks = PendingPawnSyncLongRetryIntervalTicks;
            }

            nextPendingPawnSyncAttemptTick = currentTick + retryIntervalTicks;
        }

        private void TryRunUnlockStateSafetyCheck()
        {
            TickManager? tickManager = Find.TickManager;
            if (tickManager == null)
            {
                return;
            }

            int ticksGame = tickManager.TicksGame;
            if (ticksGame < nextUnlockStateSafetyCheckTick)
            {
                return;
            }

            nextUnlockStateSafetyCheckTick =
                ticksGame + UnlockStateSafetyCheckIntervalTicks;

            if (!HasAbilityUnlockStateChanged() && !HasFeatureUnlockStateChanged())
            {
                return;
            }

            if (TryPerformForcedFullSync())
            {
                pendingPawnSyncs.Clear();
                SendPendingUnlockLetters();
            }

            // 失败时由 TryPerformForcedFullSync 内统一计数与排程。
        }

        private void OnResearchProjectFinished()
        {
            if (Current.ProgramState != ProgramState.Playing)
            {
                pendingForcedSync = true;
                return;
            }

            EnqueueNewlyUnlockedAbilityLetterIds();
            EnqueueNewlyUnlockedFeatureLetterIds();

            if (!IsSyncEnvironmentSafe())
            {
                pendingForcedSync = true;
                return;
            }

            if (!HasAbilityUnlockStateChanged()
                && !HasFeatureUnlockStateChanged()
                && pendingUnlockLetterIds.Count == 0
                && pendingFeatureUnlockLetterIds.Count == 0)
            {
                return;
            }

            // 已在失败退避或排队中：保留 pending，信件已入队，由统一入口执行。
            if (pendingForcedSync)
            {
                return;
            }

            if (TryPerformForcedFullSync())
            {
                pendingPawnSyncs.Clear();
                ScheduleNextUnlockStateSafetyCheck();
                SendPendingUnlockLetters();
            }

            // 失败时由 TryPerformForcedFullSync 内统一计数与排程。
        }

        /// <summary>
        /// 处理机械师名册变化引起的动态意识合并刷新请求。
        /// 失败时按连续失败次数分级退避，避免每个 Unity 更新帧立即重试。
        /// </summary>
        private void ProcessPendingDynamicConsciousnessRefresh()
        {
            if (!pendingDynamicConsciousnessRefresh)
            {
                return;
            }

            TickManager? tickManager = Find.TickManager;
            if (tickManager == null)
            {
                // TickManager 暂不可用：不视为同步失败，保留 pending，不写错误日志。
                return;
            }

            int ticksGame = tickManager.TicksGame;
            if (ticksGame < nextDynamicConsciousnessRefreshAttemptTick)
            {
                return;
            }

            // 先清除再同步：同步过程中若死亡/名册变化再次置位，可保留到下一次处理。
            pendingDynamicConsciousnessRefresh = false;
            try
            {
                if (ManagedResearchFeatureSyncUtility.SyncDynamicConsciousnessBonuses())
                {
                    ResetDynamicConsciousnessRefreshRetryState();
                    return;
                }

                // 底层已记录具体失败 Pawn，此处不再写泛化错误。
                ScheduleDynamicConsciousnessRefreshRetry(ticksGame);
            }
            catch (Exception ex)
            {
                ScheduleDynamicConsciousnessRefreshRetry(ticksGame);
                Log.Error(
                    "[MAP-机械族机械师] 机械师名册变化后的动态意识加成刷新失败，已进入分级退避重试："
                    + ex);
            }
        }

        private void ResetDynamicConsciousnessRefreshRetryState()
        {
            dynamicConsciousnessRefreshFailureCount = 0;
            nextDynamicConsciousnessRefreshAttemptTick = 0;
        }

        private void ScheduleDynamicConsciousnessRefreshRetry(int currentTick)
        {
            dynamicConsciousnessRefreshFailureCount++;
            int retryIntervalTicks;
            if (dynamicConsciousnessRefreshFailureCount
                <= DynamicConsciousnessRefreshShortStageMaxFailures)
            {
                retryIntervalTicks = DynamicConsciousnessRefreshShortRetryIntervalTicks;
            }
            else if (dynamicConsciousnessRefreshFailureCount
                <= DynamicConsciousnessRefreshMediumStageMaxFailures)
            {
                retryIntervalTicks = DynamicConsciousnessRefreshMediumRetryIntervalTicks;
            }
            else
            {
                retryIntervalTicks = DynamicConsciousnessRefreshLongRetryIntervalTicks;
            }

            nextDynamicConsciousnessRefreshAttemptTick = currentTick + retryIntervalTicks;
            pendingDynamicConsciousnessRefresh = true;
        }

        private List<ManagedResearchAbilityDescriptor> CollectNewlyUnlockedAbilities()
        {
            List<ManagedResearchAbilityDescriptor> newlyUnlocked =
                new List<ManagedResearchAbilityDescriptor>();
            lastKnownUnlockStates ??= new Dictionary<string, bool>();

            IReadOnlyList<ManagedResearchAbilityDescriptor> all =
                ManagedResearchAbilityCatalog.All;
            for (int i = 0; i < all.Count; i++)
            {
                ManagedResearchAbilityDescriptor descriptor = all[i];
                if (!descriptor.ParticipatesInResearchUnlockNotifications)
                {
                    continue;
                }

                bool current = ResearchFeatureUnlockUtility.IsAbilityUnlocked(descriptor);
                if (!lastKnownUnlockStates.TryGetValue(descriptor.Id, out bool previous))
                {
                    continue;
                }

                if (!previous && current)
                {
                    newlyUnlocked.Add(descriptor);
                }
            }

            return newlyUnlocked;
        }

        private List<ManagedResearchFeatureDescriptor> CollectNewlyUnlockedFeatures()
        {
            List<ManagedResearchFeatureDescriptor> newlyUnlocked =
                new List<ManagedResearchFeatureDescriptor>();
            lastKnownFeatureUnlockStates ??= new Dictionary<string, bool>();

            IReadOnlyList<ManagedResearchFeatureDescriptor> all =
                ManagedResearchFeatureCatalog.All;
            for (int i = 0; i < all.Count; i++)
            {
                ManagedResearchFeatureDescriptor descriptor = all[i];
                bool current = ResearchFeatureUnlockUtility.IsFeatureUnlocked(descriptor);
                if (!lastKnownFeatureUnlockStates.TryGetValue(descriptor.Id, out bool previous))
                {
                    continue;
                }

                if (!previous && current)
                {
                    newlyUnlocked.Add(descriptor);
                }
            }

            return newlyUnlocked;
        }

        private void EnqueueNewlyUnlockedAbilityLetterIds()
        {
            List<ManagedResearchAbilityDescriptor> newlyUnlocked =
                CollectNewlyUnlockedAbilities();
            for (int i = 0; i < newlyUnlocked.Count; i++)
            {
                pendingUnlockLetterIds.Add(newlyUnlocked[i].Id);
            }
        }

        private void EnqueueNewlyUnlockedFeatureLetterIds()
        {
            List<ManagedResearchFeatureDescriptor> newlyUnlocked =
                CollectNewlyUnlockedFeatures();
            for (int i = 0; i < newlyUnlocked.Count; i++)
            {
                pendingFeatureUnlockLetterIds.Add(newlyUnlocked[i].Id);
            }
        }

        private static void SanitizePendingLetterIds(HashSet<string> letterIds)
        {
            letterIds.RemoveWhere(static id => string.IsNullOrEmpty(id));
        }

        private void SendPendingUnlockLetters()
        {
            if (Current.ProgramState != ProgramState.Playing
                || LongEventHandler.AnyEventNowOrWaiting)
            {
                // 尚未进入可发送状态：不标记 attempted，不算真正尝试。
                return;
            }

            if (Find.LetterStack == null)
            {
                MarkUnattemptedPendingLettersAttemptedDueToMissingLetterStack();
                return;
            }

            SendPendingAbilityUnlockLetters();
            SendPendingFeatureUnlockLetters();
        }

        private void MarkUnattemptedPendingLettersAttemptedDueToMissingLetterStack()
        {
            int abilityMarked = MarkUnattemptedIds(
                pendingUnlockLetterIds,
                attemptedAbilityUnlockLetterIdsThisSession);
            int featureMarked = MarkUnattemptedIds(
                pendingFeatureUnlockLetterIds,
                attemptedFeatureUnlockLetterIdsThisSession);

            if (abilityMarked == 0 && featureMarked == 0)
            {
                return;
            }

            Log.Warning(
                "[MAP-机械族机械师] 信件系统不可用（LetterStack 为 null），" +
                $"已保留待发送科研解锁信件（能力 {abilityMarked}，特性 {featureMarked}）。" +
                "本次游戏会话不再尝试，将在下次加载存档后再次尝试。");
        }

        private static int MarkUnattemptedIds(
            HashSet<string> pendingIds,
            HashSet<string> attemptedIds)
        {
            int marked = 0;
            foreach (string id in pendingIds)
            {
                if (string.IsNullOrEmpty(id))
                {
                    continue;
                }

                if (attemptedIds.Add(id))
                {
                    marked++;
                }
            }

            return marked;
        }

        private void SendPendingAbilityUnlockLetters()
        {
            if (pendingUnlockLetterIds.Count == 0)
            {
                return;
            }

            List<string> ids = new List<string>(pendingUnlockLetterIds);
            for (int i = 0; i < ids.Count; i++)
            {
                string id = ids[i];
                ManagedResearchAbilityDescriptor? descriptor = FindAbilityDescriptorById(id);
                if (descriptor == null
                    || !descriptor.ParticipatesInResearchUnlockNotifications)
                {
                    pendingUnlockLetterIds.Remove(id);
                    continue;
                }

                if (!ResearchFeatureUnlockUtility.IsAbilityUnlocked(descriptor))
                {
                    pendingUnlockLetterIds.Remove(id);
                    continue;
                }

                AbilityDef? abilityDef = descriptor.AbilityDef;
                if (abilityDef == null)
                {
                    Log.Error(
                        "[MAP-机械族机械师] 无法发送科研解锁信件：缺少 AbilityDef，" +
                        $"descriptorId={descriptor.Id}，" +
                        $"abilityDefName={descriptor.AbilityDefName}。");
                    pendingUnlockLetterIds.Remove(id);
                    continue;
                }

                if (attemptedAbilityUnlockLetterIdsThisSession.Contains(id))
                {
                    continue;
                }

                attemptedAbilityUnlockLetterIdsThisSession.Add(id);
                try
                {
                    SendAbilityUnlockLetter(descriptor, abilityDef);
                    pendingUnlockLetterIds.Remove(id);
                }
                catch (Exception ex)
                {
                    Log.Warning(
                        "[MAP-机械族机械师] 发送科研解锁信件失败：" +
                        $"descriptorId={descriptor.Id}，" +
                        $"abilityDefName={descriptor.AbilityDefName}：{ex}。" +
                        "已保留待发送记录，本次游戏会话不再重试，将在下次加载存档后再次尝试。");
                }
            }
        }

        private void SendPendingFeatureUnlockLetters()
        {
            if (pendingFeatureUnlockLetterIds.Count == 0)
            {
                return;
            }

            List<string> ids = new List<string>(pendingFeatureUnlockLetterIds);
            for (int i = 0; i < ids.Count; i++)
            {
                string id = ids[i];
                ManagedResearchFeatureDescriptor? descriptor = FindFeatureDescriptorById(id);
                if (descriptor == null)
                {
                    pendingFeatureUnlockLetterIds.Remove(id);
                    continue;
                }

                if (!ResearchFeatureUnlockUtility.IsFeatureUnlocked(descriptor))
                {
                    pendingFeatureUnlockLetterIds.Remove(id);
                    continue;
                }

                ResearchProjectDef? research = descriptor.ResearchProjectDef;
                if (research == null)
                {
                    Log.Error(
                        "[MAP-机械族机械师] 无法发送特性解锁信件：缺少 ResearchProjectDef，" +
                        $"descriptorId={descriptor.Id}，" +
                        $"research={descriptor.ResearchProjectDefName}。");
                    pendingFeatureUnlockLetterIds.Remove(id);
                    continue;
                }

                if (attemptedFeatureUnlockLetterIdsThisSession.Contains(id))
                {
                    continue;
                }

                attemptedFeatureUnlockLetterIdsThisSession.Add(id);
                try
                {
                    SendFeatureUnlockLetter(descriptor, research);
                    pendingFeatureUnlockLetterIds.Remove(id);
                }
                catch (Exception ex)
                {
                    Log.Warning(
                        "[MAP-机械族机械师] 发送特性解锁信件失败：" +
                        $"descriptorId={descriptor.Id}，" +
                        $"research={descriptor.ResearchProjectDefName}：{ex}。" +
                        "已保留待发送记录，本次游戏会话不再重试，将在下次加载存档后再次尝试。");
                }
            }
        }

        private void SendAbilityUnlockLetter(
            ManagedResearchAbilityDescriptor descriptor,
            AbilityDef abilityDef)
        {
            TaggedString abilityLabel = abilityDef.LabelCap;
            TaggedString description =
                descriptor.UnlockLetterDescriptionKey!.Translate();
            TaggedString title = AbilityUnlockLetterTitleKey.Translate(abilityLabel);
            TaggedString text = GameComponent_MechanoidMechanitorScenarioState.IsEnabled
                ? AbilityUnlockLetterSpecialScenarioTextKey.Translate(abilityLabel, description)
                : AbilityUnlockLetterJusticeOnlyTextKey.Translate(abilityLabel, description);

            Find.LetterStack.ReceiveLetter(title, text, LetterDefOf.PositiveEvent);
        }

        private void SendFeatureUnlockLetter(
            ManagedResearchFeatureDescriptor descriptor,
            ResearchProjectDef research)
        {
            TaggedString researchLabel = research.LabelCap;
            TaggedString description = descriptor.UnlockLetterDescriptionKey.Translate();
            TaggedString title = FeatureUnlockLetterTitleKey.Translate(researchLabel);
            TaggedString text = FeatureUnlockLetterTextKey.Translate(researchLabel, description);
            Find.LetterStack.ReceiveLetter(title, text, LetterDefOf.PositiveEvent);
        }

        private static ManagedResearchAbilityDescriptor? FindAbilityDescriptorById(string id)
        {
            IReadOnlyList<ManagedResearchAbilityDescriptor> all =
                ManagedResearchAbilityCatalog.All;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].Id == id)
                {
                    return all[i];
                }
            }

            return null;
        }

        private static ManagedResearchFeatureDescriptor? FindFeatureDescriptorById(string id)
        {
            IReadOnlyList<ManagedResearchFeatureDescriptor> all =
                ManagedResearchFeatureCatalog.All;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].Id == id)
                {
                    return all[i];
                }
            }

            return null;
        }

        private bool IsSyncEnvironmentSafe()
        {
            if (Current.Game == null)
            {
                return false;
            }

            if (Current.ProgramState != ProgramState.Playing)
            {
                return false;
            }

            if (LongEventHandler.AnyEventNowOrWaiting)
            {
                return false;
            }

            if (Current.Game.GetComponent<GameComponent_MechanoidMechanitorRegistry>() == null)
            {
                return false;
            }

            return Current.Game.researchManager != null;
        }

        private void ScheduleNextUnlockStateSafetyCheck()
        {
            TickManager? tickManager = Find.TickManager;
            if (tickManager == null)
            {
                nextUnlockStateSafetyCheckTick = UnlockStateSafetyCheckIntervalTicks;
                return;
            }

            nextUnlockStateSafetyCheckTick =
                tickManager.TicksGame + UnlockStateSafetyCheckIntervalTicks;
        }

        private bool HasAbilityUnlockStateChanged()
        {
            lastKnownUnlockStates ??= new Dictionary<string, bool>();
            IReadOnlyList<ManagedResearchAbilityDescriptor> all =
                ManagedResearchAbilityCatalog.All;
            for (int i = 0; i < all.Count; i++)
            {
                ManagedResearchAbilityDescriptor descriptor = all[i];
                if (!descriptor.ParticipatesInResearchUnlockNotifications)
                {
                    continue;
                }

                bool current = ResearchFeatureUnlockUtility.IsAbilityUnlocked(descriptor);
                if (!lastKnownUnlockStates.TryGetValue(descriptor.Id, out bool previous)
                    || previous != current)
                {
                    return true;
                }
            }

            return false;
        }

        private bool HasFeatureUnlockStateChanged()
        {
            lastKnownFeatureUnlockStates ??= new Dictionary<string, bool>();
            IReadOnlyList<ManagedResearchFeatureDescriptor> all =
                ManagedResearchFeatureCatalog.All;
            for (int i = 0; i < all.Count; i++)
            {
                ManagedResearchFeatureDescriptor descriptor = all[i];
                bool current = ResearchFeatureUnlockUtility.IsFeatureUnlocked(descriptor);
                if (!lastKnownFeatureUnlockStates.TryGetValue(descriptor.Id, out bool previous)
                    || previous != current)
                {
                    return true;
                }
            }

            return false;
        }

        private void CaptureAbilityUnlockStates()
        {
            lastKnownUnlockStates ??= new Dictionary<string, bool>();
            lastKnownUnlockStates.Clear();
            IReadOnlyList<ManagedResearchAbilityDescriptor> all =
                ManagedResearchAbilityCatalog.All;
            for (int i = 0; i < all.Count; i++)
            {
                ManagedResearchAbilityDescriptor descriptor = all[i];
                if (!descriptor.ParticipatesInResearchUnlockNotifications)
                {
                    continue;
                }

                lastKnownUnlockStates[descriptor.Id] =
                    ResearchFeatureUnlockUtility.IsAbilityUnlocked(descriptor);
            }
        }

        private void CaptureFeatureUnlockStates()
        {
            lastKnownFeatureUnlockStates ??= new Dictionary<string, bool>();
            lastKnownFeatureUnlockStates.Clear();
            IReadOnlyList<ManagedResearchFeatureDescriptor> all =
                ManagedResearchFeatureCatalog.All;
            for (int i = 0; i < all.Count; i++)
            {
                ManagedResearchFeatureDescriptor descriptor = all[i];
                lastKnownFeatureUnlockStates[descriptor.Id] =
                    ResearchFeatureUnlockUtility.IsFeatureUnlocked(descriptor);
            }
        }
    }
}
