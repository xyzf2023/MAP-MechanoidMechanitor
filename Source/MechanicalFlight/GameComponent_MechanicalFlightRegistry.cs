using System;
using System.Collections.Generic;
using RimWorld.Planet;
using Verse;

namespace MAP_MechanoidMechanitor
{
    public sealed class GameComponent_MechanicalFlightRegistry : GameComponent
    {
        private const string DefaultProfileDefName = "MAP_DefaultMechanicalFlightProfile";
        private static readonly IReadOnlyList<MechanicalFlightAuthorizationRecord> EmptySnapshot =
            Array.Empty<MechanicalFlightAuthorizationRecord>();

        private List<MechanicalFlightAuthorizationRecord> authorizationRecords = new();
        private Dictionary<Pawn, MechanicalFlightAuthorizationRecord> recordByPawn = new();
        private bool awaitingLoadedRecordIndex;
        private List<MechanicalFlightAuthorizationRecord> activeRecords = new();
        private readonly List<MechanicalFlightAuthorizationRecord> tickSnapshot = new();
        internal List<GroupFlightSession> GroupFlights = new();
        internal readonly List<GroupFlightSession> GroupTickSnapshot = new();
        internal bool TickingGroups;
        internal readonly Dictionary<Pawn, GroupFlightMember> GroupMembers = new();

        internal static MechanicalFlightAuthorizationRecord? EnsureRuntimeRecord(Pawn pawn)
        {
            var registry = CurrentRegistry;
            if (registry == null || pawn.Destroyed || pawn.Discarded)
                return null;
            var record = registry.FindRecord(pawn);
            if (record != null)
                return record;
            var profile = DefDatabase<MechanicalFlightProfileDef>.GetNamedSilentFail(
                DefaultProfileDefName);
            if (profile == null)
                return null;
            record = new MechanicalFlightAuthorizationRecord(
                pawn, profile, MechanicalFlightAuthorizationSource.None);
            registry.authorizationRecords.Add(record);
            registry.recordByPawn[pawn] = record;
            return record;
        }

        internal static void RemoveUnusedRuntimeRecord(MechanicalFlightAuthorizationRecord record)
        {
            if (!record.IsRuntimeActive && !record.HasSelfFlightAuthorization)
                CurrentRegistry?.RemoveRecord(record);
        }

        private static Game? cachedRegistryGame;
        private static GameComponent_MechanicalFlightRegistry? cachedRegistry;

        internal static GameComponent_MechanicalFlightRegistry? CurrentRegistry
        {
            get
            {
                Game? game = Current.Game;
                if (game == null)
                {
                    cachedRegistryGame = null;
                    cachedRegistry = null;
                    return null;
                }
                if (!ReferenceEquals(cachedRegistryGame, game))
                {
                    cachedRegistryGame = game;
                    cachedRegistry = game.GetComponent<GameComponent_MechanicalFlightRegistry>();
                }
                else if (cachedRegistry == null)
                {
                    cachedRegistry = game.GetComponent<GameComponent_MechanicalFlightRegistry>();
                }
                return cachedRegistry;
            }
        }

        public GameComponent_MechanicalFlightRegistry(Game game)
        {
        }

        public static bool IsAuthorized(Pawn? pawn)
        {
            return TryGetRecord(pawn, out var record)
                && record?.HasSelfFlightAuthorization == true;
        }

        public static bool HasAuthorizationRecord(Pawn? pawn)
        {
            GameComponent_MechanicalFlightRegistry? registry = CurrentRegistry;
            return registry != null && pawn != null && !pawn.Discarded
                && registry.FindRecord(pawn) != null;
        }

        public static bool HasAuthorizationSource(
            Pawn? pawn,
            MechanicalFlightAuthorizationSource source)
        {
            return TryGetRecord(pawn, out MechanicalFlightAuthorizationRecord? record)
                && record != null
                && record.HasAuthorizationSource(source);
        }

        public static bool TryGetRecord(
            Pawn? pawn,
            out MechanicalFlightAuthorizationRecord? record)
        {
            record = null;
            GameComponent_MechanicalFlightRegistry? registry = CurrentRegistry;
            if (registry == null || pawn == null || pawn.Discarded)
            {
                return false;
            }

            record = registry.FindRecord(pawn);
            return record != null;
        }

        public static IReadOnlyList<MechanicalFlightAuthorizationRecord>
            GetAuthorizationRecordSnapshot()
        {
            GameComponent_MechanicalFlightRegistry? registry = CurrentRegistry;
            if (registry == null)
            {
                return EmptySnapshot;
            }

            List<MechanicalFlightAuthorizationRecord> snapshot = new();
            for (int i = 0; i < registry.authorizationRecords.Count; i++)
            {
                MechanicalFlightAuthorizationRecord? record =
                    registry.authorizationRecords[i];
                if (record?.Pawn != null && !record.Pawn.Discarded)
                {
                    snapshot.Add(record);
                }
            }
            return snapshot;
        }

        /// <summary>
        /// 无分配只读入口：直接暴露当前活跃运行记录列表，调用方不得修改。
        /// </summary>
        internal static IReadOnlyList<MechanicalFlightAuthorizationRecord>
            GetActiveRecordsForReading()
        {
            GameComponent_MechanicalFlightRegistry? registry = CurrentRegistry;
            return registry != null ? registry.activeRecords : EmptySnapshot;
        }

        public static bool EnsureInnateAuthorization(
            Pawn? pawn,
            MechanicalFlightProfileDef? profile = null)
        {
            if (pawn == null
                || pawn.Destroyed
                || pawn.Discarded
                || pawn.GetComp<CompMechanicalFlightInnate>() == null)
            {
                return false;
            }

            GameComponent_MechanicalFlightRegistry? registry = CurrentRegistry;
            if (registry == null)
            {
                return false;
            }

            profile ??= pawn.GetComp<CompMechanicalFlightInnate>()?.Props.profile;
            profile ??= DefDatabase<MechanicalFlightProfileDef>.GetNamedSilentFail(
                DefaultProfileDefName);
            if (profile == null)
            {
                Log.Error("[MAP-机械族机械师] 无法登记先天飞行能力：飞行配置不存在。");
                return false;
            }

            MechanicalFlightAuthorizationRecord? existing = registry.FindRecord(pawn);
            if (existing != null)
            {
                existing.SetProfile(profile);
                existing.AddAuthorizationSource(
                    MechanicalFlightAuthorizationSource.Innate);
                return true;
            }

            MechanicalFlightAuthorizationRecord created = new(
                pawn,
                profile,
                MechanicalFlightAuthorizationSource.Innate);
            registry.authorizationRecords.Add(created);
            registry.recordByPawn[pawn] = created;
            return true;
        }

        public static bool TryAuthorize(
            Pawn? pawn,
            MechanicalFlightProfileDef? profile = null,
            MechanicalFlightAuthorizationSource source =
                MechanicalFlightAuthorizationSource.Direct)
        {
            GameComponent_MechanicalFlightRegistry? registry = CurrentRegistry;
            if (registry == null
                || pawn == null
                || pawn.Destroyed
                || pawn.Discarded
                || source == MechanicalFlightAuthorizationSource.None)
            {
                return false;
            }

            MechanicalFlightAuthorizationRecord? existing = registry.FindRecord(pawn);
            if (existing != null)
            {
                if (!existing.AddAuthorizationSource(source))
                {
                    return false;
                }

                if (source == MechanicalFlightAuthorizationSource.Innate
                    && profile != null)
                {
                    existing.SetProfile(profile);
                }
                return true;
            }

            profile ??= DefDatabase<MechanicalFlightProfileDef>.GetNamedSilentFail(
                DefaultProfileDefName);
            if (profile == null)
            {
                Log.Error("[MAP-机械族机械师] 无法授予飞行能力：默认飞行配置不存在。");
                return false;
            }

            MechanicalFlightAuthorizationRecord record = new(pawn, profile, source);
            registry.authorizationRecords.Add(record);
            registry.recordByPawn[pawn] = record;
            return true;
        }

        public static bool TryRemoveAuthorizationSource(
            Pawn? pawn,
            MechanicalFlightAuthorizationSource source)
        {
            GameComponent_MechanicalFlightRegistry? registry = CurrentRegistry;
            if (registry == null
                || pawn == null
                || source == MechanicalFlightAuthorizationSource.None)
            {
                return false;
            }

            MechanicalFlightAuthorizationRecord? record = registry.FindRecord(pawn);
            if (record == null || !record.HasAuthorizationSource(source))
            {
                return false;
            }

            MechanicalFlightAuthorizationSource remaining =
                record.AuthorizationSources & ~source;
            if (remaining != MechanicalFlightAuthorizationSource.None)
            {
                return record.RemoveAuthorizationSource(source);
            }

            if (record.IsRuntimeActive)
            {
                return false;
            }

            MechanicalFlightUtility.ClearRuntimeState(record, forceLand: false);
            registry.RemoveRecord(record);
            return true;
        }

        public static bool TryRevokeAuthorization(Pawn? pawn)
        {
            GameComponent_MechanicalFlightRegistry? registry = CurrentRegistry;
            if (registry == null || pawn == null)
            {
                return false;
            }

            MechanicalFlightAuthorizationRecord? record = registry.FindRecord(pawn);
            if (record == null)
            {
                return false;
            }

            // 授权记录不能在空中直接移除，否则原版飞行跟踪器和路径状态会失去
            // 对应状态机。先要求其正常/迫降完成，再允许撤销。
            if (record.IsRuntimeActive)
            {
                return false;
            }

            MechanicalFlightUtility.ClearRuntimeState(record, forceLand: false);
            registry.authorizationRecords.RemoveAll(candidate =>
                candidate != null && ReferenceEquals(candidate.Pawn, pawn));
            registry.recordByPawn.Remove(pawn);
            registry.activeRecords.Remove(record);
            return true;
        }

        internal static void NotifyRuntimeStateChanged(
            MechanicalFlightAuthorizationRecord record)
        {
            GameComponent_MechanicalFlightRegistry? registry = CurrentRegistry;
            if (registry == null)
            {
                return;
            }

            if (record.IsRuntimeActive)
            {
                if (!registry.activeRecords.Contains(record))
                {
                    registry.activeRecords.Add(record);
                }
            }
            else
            {
                registry.activeRecords.Remove(record);
            }
        }

        public override void GameComponentTick()
        {
            base.GameComponentTick();
            // 地面态记录不会进入 activeRecords；定期回收永久丢弃的 Pawn，
            // 同时清理权威列表和查询索引。死亡但仍可复活的 Pawn 必须保留授权。
            if (GenTicks.TicksGame % 2500 == 0)
            {
                CleanupDiscardedRecords();
            }
            GroupFlightUtility.TickGroups();
            tickSnapshot.Clear();
            tickSnapshot.AddRange(activeRecords);
            for (int i = 0; i < tickSnapshot.Count; i++)
            {
                MechanicalFlightAuthorizationRecord? record = tickSnapshot[i];
                if (record == null)
                {
                    continue;
                }

                Pawn? pawn = record.Pawn;
                if (pawn == null || pawn.Discarded)
                {
                    MechanicalFlightUtility.CleanupUnavailableRecord(record);
                    RemoveRecord(record);
                    continue;
                }

                if (!record.IsRuntimeActive)
                {
                    continue;
                }

                if (!recordByPawn.TryGetValue(
                        pawn, out MechanicalFlightAuthorizationRecord? current)
                    || !ReferenceEquals(current, record))
                {
                    continue;
                }

                MechanicalFlightUtility.Tick(record);
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                CleanupDiscardedRecords();
                RebuildAuthorizationIndex();
            }
            else if (Scribe.mode == LoadSaveMode.LoadingVars)
            {
                // 存档将替换授权列表，记录中的 Pawn 引用随后才解析。
                awaitingLoadedRecordIndex = true;
                recordByPawn.Clear();
                activeRecords.Clear();
            }

            Scribe_Collections.Look(ref authorizationRecords,
                "mechanicalFlightAuthorizationRecords", LookMode.Deep);
            authorizationRecords ??= new();
            Scribe_Collections.Look(ref GroupFlights, "mechanicalGroupFlights", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                // 只重建纯数据缓存；Pawn 尚未 Spawn，真正的飞行恢复在 LoadedGame。
                RebuildCaches();
            }
        }

        public override void StartedNewGame()
        {
            base.StartedNewGame();
            cachedRegistryGame = Current.Game;
            cachedRegistry = this;
            MechanicalFlightPresentationUtility.ClearAllRuntimeState();
            MechanicalFlightStraightPathPatch.ClearAllMotion();
            RebuildCaches();
        }

        public override void LoadedGame()
        {
            base.LoadedGame();
            cachedRegistryGame = Current.Game;
            cachedRegistry = this;
            MechanicalFlightPresentationUtility.ClearAllRuntimeState();
            MechanicalFlightStraightPathPatch.ClearAllMotion();
            RebuildCaches();
            ReconcileInnateAuthorizationsAfterLoad();
            GroupFlightUtility.ReconcileAfterLoad();
            MechanicalFlightUtility.ReconcileAfterLoad(new List<MechanicalFlightAuthorizationRecord>(activeRecords));
        }

        private void ReconcileInnateAuthorizationsAfterLoad()
        {
            for (int i = authorizationRecords.Count - 1; i >= 0; i--)
            {
                MechanicalFlightAuthorizationRecord record = authorizationRecords[i];
                Pawn? pawn = record.Pawn;
                if (!record.HasAuthorizationSource(
                        MechanicalFlightAuthorizationSource.Innate)
                    || pawn?.GetComp<CompMechanicalFlightInnate>() != null)
                {
                    continue;
                }

                MechanicalFlightAuthorizationSource remaining =
                    record.AuthorizationSources
                    & ~MechanicalFlightAuthorizationSource.Innate;
                if (remaining != MechanicalFlightAuthorizationSource.None)
                {
                    record.RemoveAuthorizationSource(
                        MechanicalFlightAuthorizationSource.Innate);
                    continue;
                }

                if (record.IsExternallyPowered)
                {
                    record.RemoveAuthorizationSource(MechanicalFlightAuthorizationSource.Innate);
                    continue;
                }
                MechanicalFlightUtility.ClearRuntimeState(record, forceLand: true);
                RemoveRecord(record);
            }

            RegisterInnatePawnsInWorld();
        }

        private static void RegisterInnatePawnsInWorld()
        {
            WorldPawns? worldPawns = Find.WorldPawns;
            if (worldPawns != null)
            {
                List<Pawn> allWorldPawns = worldPawns.AllPawnsAliveOrDead;
                for (int i = 0; i < allWorldPawns.Count; i++)
                {
                    Pawn pawn = allWorldPawns[i];
                    CompMechanicalFlightInnate? comp =
                        pawn.GetComp<CompMechanicalFlightInnate>();
                    if (comp != null)
                    {
                        EnsureInnateAuthorization(pawn, comp.Props.profile);
                    }
                }
            }

            List<Map> maps = Find.Maps;
            for (int i = 0; i < maps.Count; i++)
            {
                IReadOnlyList<Pawn> spawned = maps[i].mapPawns.AllPawnsSpawned;
                for (int j = 0; j < spawned.Count; j++)
                {
                    Pawn pawn = spawned[j];
                    CompMechanicalFlightInnate? comp =
                        pawn.GetComp<CompMechanicalFlightInnate>();
                    if (comp != null)
                    {
                        EnsureInnateAuthorization(pawn, comp.Props.profile);
                    }
                }
            }
        }

        private void RemoveRecord(MechanicalFlightAuthorizationRecord record)
        {
            Pawn? pawn = record.Pawn;
            authorizationRecords.Remove(record);
            activeRecords.Remove(record);
            if (pawn != null && recordByPawn.TryGetValue(pawn, out var indexed)
                && ReferenceEquals(indexed, record))
            {
                recordByPawn.Remove(pawn);
            }
            record.ResetRuntimeState();
        }

        private MechanicalFlightAuthorizationRecord? FindRecord(Pawn pawn)
        {
            if (recordByPawn.TryGetValue(pawn, out MechanicalFlightAuthorizationRecord? record)
                || !awaitingLoadedRecordIndex)
            {
                return record;
            }

            // 先天组件可能先于本注册表完成读档登记，复用列表中已解析的原记录。
            for (int i = 0; i < authorizationRecords.Count; i++)
            {
                MechanicalFlightAuthorizationRecord? candidate = authorizationRecords[i];
                if (candidate != null && ReferenceEquals(candidate.Pawn, pawn))
                {
                    recordByPawn[pawn] = candidate;
                    return candidate;
                }
            }
            return null;
        }

        private void CleanupDiscardedRecords()
        {
            for (int i = authorizationRecords.Count - 1; i >= 0; i--)
            {
                MechanicalFlightAuthorizationRecord? record = authorizationRecords[i];
                if (record == null)
                {
                    authorizationRecords.RemoveAt(i);
                }
                else if (record.Pawn == null || record.Pawn.Discarded)
                {
                    MechanicalFlightUtility.CleanupUnavailableRecord(record);
                    RemoveRecord(record);
                }
            }
        }

        private void RebuildAuthorizationIndex()
        {
            int originalCount = authorizationRecords.Count;
            Dictionary<Pawn, MechanicalFlightAuthorizationRecord> index = new(originalCount);
            for (int i = authorizationRecords.Count - 1; i >= 0; i--)
            {
                MechanicalFlightAuthorizationRecord? record = authorizationRecords[i];
                Pawn? pawn = record?.Pawn;
                if (record == null || pawn == null || pawn.Discarded
                    || (!record.IsRuntimeActive && !record.HasSelfFlightAuthorization)
                    || index.ContainsKey(pawn))
                {
                    authorizationRecords.RemoveAt(i);
                    continue;
                }
                index.Add(pawn, record);
            }
            recordByPawn = index;
            awaitingLoadedRecordIndex = false;

            if (authorizationRecords.Count != originalCount)
            {
                // 保存时也会清理记录，按保留的实例剔除失效项，保持其余活跃记录的顺序。
                activeRecords.RemoveAll(record => record.Pawn is not Pawn pawn
                    || !recordByPawn.TryGetValue(pawn, out var retained)
                    || !ReferenceEquals(retained, record));
            }
        }

        private void RebuildCaches()
        {
            activeRecords = new List<MechanicalFlightAuthorizationRecord>();
            RebuildAuthorizationIndex();
            GroupFlightUtility.RebuildIndex(this);
            for (int i = 0; i < authorizationRecords.Count; i++)
            {
                MechanicalFlightAuthorizationRecord record = authorizationRecords[i];
                if (record.IsRuntimeActive)
                {
                    activeRecords.Add(record);
                }
            }
        }
    }
}
