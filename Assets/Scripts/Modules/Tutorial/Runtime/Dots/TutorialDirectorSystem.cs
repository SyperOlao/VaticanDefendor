using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.NetCode;
using Unity.Transforms;
using VaticanDefendor.Agents;
using VaticanDefendor.Combat;
using VaticanDefendor.Movement;
using VaticanDefendor.RunEconomy;
using VaticanDefendor.RunRules;
using VaticanDefendor.Session;
using VaticanDefendor.Waves;

namespace VaticanDefendor.Tutorial
{
    // Runs after the authoritative combat tick and before the run outcome is decided, so the
    // church floor and the scripted victory apply in the same tick as the damage that caused them.
    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateAfter(typeof(PredictedSimulationSystemGroup))]
    [UpdateBefore(typeof(RunTerminalSystem))]
    public partial class TutorialDirectorSystem : SystemBase
    {
        // A protected enemy is healed back before it reaches its floor, so hits keep dealing
        // real damage and keep charging the special attack.
        private const float ProtectedHealFraction = 0.5f;
        private const float SpawnSpreadMeters = 1.5f;

        protected override void OnCreate()
        {
            RequireForUpdate<TutorialMissionState>();
            RequireForUpdate<RunActivityState>();
            RequireForUpdate<RunSimulationTime>();
            RequireForUpdate<RunEconomyState>();
            RequireForUpdate<WaveState>();
        }

        protected override void OnUpdate()
        {
            RunActivityState Activity = SystemAPI.GetSingleton<RunActivityState>();
            if (Activity.Paused != 0 || Activity.Terminal != 0)
            {
                return;
            }
            Entity Hero = FindHero();
            Entity Church = FindChurch();
            if (Hero == Entity.Null || Church == Entity.Null)
            {
                return;
            }
            if (!EntityManager.HasComponent<CombatHealthFloor>(Church))
            {
                EntityManager.AddComponentData(Church, new CombatHealthFloor { Minimum = 1 });
            }

            Entity Mission = SystemAPI.GetSingletonEntity<TutorialMissionState>();
            TutorialMissionState State = EntityManager.GetComponentData<TutorialMissionState>(Mission);
            TutorialMissionTuning Tuning = EntityManager.GetComponentData<TutorialMissionTuning>(Mission);
            RunSimulationTime Time = SystemAPI.GetSingleton<RunSimulationTime>();
            HeroActionState Action = EntityManager.GetComponentData<HeroActionState>(Hero);
            long Resources = TotalResources();
            if (State.Initialized == 0)
            {
                State.Initialized = 1;
                State.Chapter = (byte)TutorialChapter.RoadToFord;
                State.ChapterStartedSeconds = Time.ElapsedSeconds;
                State.StepStartedSeconds = Time.ElapsedSeconds;
                State.ResourceBaseline = Resources;
                State.SpecialUses = Action.SpecialUses;
                State.NodeRemaining = -1;
                State.Revision = 1;
            }
            if (State.Completed != 0)
            {
                return;
            }
            bool bAcknowledged = ConsumeAcknowledge(State);
            TutorialMissionState Before = State;

            using NativeHashMap<int, Entity> Enemies = MapEnemies();
            UpdateProtection(Mission, State, Enemies);

            DynamicBuffer<TutorialTrackedEnemy> Tracked = EntityManager.GetBuffer<TutorialTrackedEnemy>(Mission);
            DynamicBuffer<WaveSpawnRequest> Pending = EntityManager.GetBuffer<WaveSpawnRequest>(SystemAPI.GetSingletonEntity<WaveState>());
            bool bDashHit = TrackHits(Tracked, Enemies, Action, ref State, out bool bAnyHit);
            if (bAcknowledged)
            {
                SkipLesson(ref State, Tracked, Enemies, Pending, Time, Resources);
            }
            bool bSpecialUsed = Action.SpecialUses > State.SpecialUses;
            State.SpecialUses = Action.SpecialUses;

            CombatHealth ChurchHealth = EntityManager.GetComponentData<CombatHealth>(Church);
            if (ChurchHealth.Current < ChurchHealth.Maximum * Tuning.ChurchFailFraction)
            {
                ChurchHealth.Current = ChurchHealth.Maximum;
                EntityManager.SetComponentData(Church, ChurchHealth);
                bool bRestartChurch = State.Chapter == (byte)TutorialChapter.ChurchFirst;
                bool bRestartWave = State.Chapter == (byte)TutorialChapter.Wave;
                if (bRestartChurch || bRestartWave)
                {
                    RemoveEnemies(Tracked, Enemies, Pending);
                    if (bRestartChurch)
                    {
                        State.Step = 0;
                        State.WatchedId = 0;
                    }
                    State.Spawned = 0;
                    State.Failed = 1;
                    State.ChapterStartedSeconds = Time.ElapsedSeconds;
                    State.StepStartedSeconds = Time.ElapsedSeconds;
                }
            }

            int Alive = CountAlive(Tracked, Enemies, Pending);
            int Defeated = Tracked.Length - Alive;
            bool bChapterReady = Time.ElapsedSeconds - State.ChapterStartedSeconds >= Tuning.ChapterDelaySeconds;
            float2 HeroPosition = EntityManager.GetComponentData<LocalTransform>(Hero).Position.xz;
            CombatHealth HeroHealth = EntityManager.GetComponentData<CombatHealth>(Hero);
            State.Goal = 0;
            State.Progress = 0;
            switch ((TutorialChapter)State.Chapter)
            {
                case TutorialChapter.RoadToFord:
                    if (math.distance(HeroPosition, Tuning.Ford) <= Tuning.FordReachRadius)
                    {
                        NextChapter(ref State, Tracked, Time, Resources);
                    }
                    break;
                case TutorialChapter.AutoAttack:
                    if (State.Step == 0)
                    {
                        State.Goal = 1;
                        // Alive was counted before any spawn of this tick, so kills are judged from the next tick.
                        if (State.Spawned == 0)
                        {
                            if (bChapterReady)
                            {
                                Spawn(ref State, Tracked, Pending, Tuning.AutoAttackEnemyKind, 1, Tuning.Ford, false);
                            }
                        }
                        else
                        {
                            State.Progress = Defeated;
                            if (Alive == 0)
                            {
                                AdvanceStep(ref State, Time);
                                State.ResourceBaseline = Resources;
                            }
                        }
                    }
                    else if (Resources > State.ResourceBaseline ||
                        Time.ElapsedSeconds - State.StepStartedSeconds >= Tuning.PickupWaitSeconds &&
                        EntityManager.GetBuffer<ResourcePickup>(Church).Length == 0)
                    {
                        NextChapter(ref State, Tracked, Time, Resources);
                    }
                    break;
                case TutorialChapter.Dash:
                    if (State.Step == 0)
                    {
                        if (State.Spawned == 0 && bChapterReady)
                        {
                            Spawn(ref State, Tracked, Pending, Tuning.DashEnemyKind, Tuning.DashEnemyCount, Tuning.Ford, false);
                        }
                        else if (State.Spawned != 0 && Alive == 0 && !bDashHit)
                        {
                            // The lesson needs a living target until the dash connects.
                            Spawn(ref State, Tracked, Pending, Tuning.DashEnemyKind, 1, Tuning.Ford, false);
                        }
                        State.Goal = 1;
                        if (bDashHit)
                        {
                            AdvanceStep(ref State, Time);
                        }
                    }
                    else
                    {
                        State.Goal = Tracked.Length;
                        State.Progress = Defeated;
                        if (Alive == 0)
                        {
                            NextChapter(ref State, Tracked, Time, Resources);
                        }
                    }
                    break;
                case TutorialChapter.Special:
                    if (State.Spawned == 0 && bChapterReady)
                    {
                        Spawn(ref State, Tracked, Pending, Tuning.SpecialEnemyKind, 1, Tuning.Ford, true);
                    }
                    if (State.Step == 0)
                    {
                        State.Goal = (int)math.ceil(Action.ComboRequired);
                        State.Progress = (int)math.floor(math.min(Action.Combo, Action.ComboRequired));
                        if (Action.ComboRequired > 0 && Action.Combo >= Action.ComboRequired)
                        {
                            AdvanceStep(ref State, Time);
                            State.Goal = 0;
                            State.Progress = 0;
                        }
                    }
                    else if (State.Step == 1 && bSpecialUsed)
                    {
                        AdvanceStep(ref State, Time);
                    }
                    else if (State.Step == 2)
                    {
                        State.Goal = 1;
                        State.Progress = Defeated;
                        if (Alive == 0)
                        {
                            NextChapter(ref State, Tracked, Time, Resources);
                        }
                    }
                    break;
                case TutorialChapter.ChurchFirst:
                    if (State.Spawned == 0 && bChapterReady)
                    {
                        Spawn(ref State, Tracked, Pending, Tuning.ChurchEnemyKind, 1, Tuning.Ford, false);
                    }
                    if (State.WatchedId == 0 && Tracked.Length != 0 &&
                        Enemies.TryGetValue(Tracked[0].StableId, out Entity Spearman))
                    {
                        CombatHealth SpearmanHealth = EntityManager.GetComponentData<CombatHealth>(Spearman);
                        SpearmanHealth.Maximum *= Tuning.ChurchEnemyHealthMultiplier;
                        SpearmanHealth.Current *= Tuning.ChurchEnemyHealthMultiplier;
                        EntityManager.SetComponentData(Spearman, SpearmanHealth);
                        State.WatchedId = Tracked[0].StableId;
                    }
                    if (State.Step == 0 && State.Spawned != 0)
                    {
                        if (HeroHealth.Dead != 0)
                        {
                            State.ChurchHitSequenceBefore = ChurchHealth.HitSequence;
                            AdvanceStep(ref State, Time);
                        }
                        else if (IsNear(Tracked, Enemies, HeroPosition, Tuning.ScriptedKillDistance))
                        {
                            // The lesson is that a fallen hero respawns while the church keeps the run alive.
                            HeroActionState Current = EntityManager.GetComponentData<HeroActionState>(Hero);
                            CombatDamage.Apply(EntityManager, Hero, (HeroHealth.Maximum + Current.Shield) * 10);
                            State.ChurchHitSequenceBefore = ChurchHealth.HitSequence;
                            AdvanceStep(ref State, Time);
                        }
                    }
                    else if (State.Step == 1)
                    {
                        if (HeroHealth.Dead == 0)
                        {
                            AdvanceStep(ref State, Time);
                        }
                        else
                        {
                            HeroActionState Current = EntityManager.GetComponentData<HeroActionState>(Hero);
                            if (ChurchHealth.HitSequence - State.ChurchHitSequenceBefore < 2 && Alive != 0)
                            {
                                Current.RespawnRemaining = SystemAPI.GetSingleton<HeroActionTuning>().RespawnSeconds;
                            }
                            else
                            {
                                Current.RespawnRemaining = 0.001f;
                            }
                            EntityManager.SetComponentData(Hero, Current);
                        }
                    }
                    else if (State.Step == 2)
                    {
                        State.Goal = 1;
                        State.Progress = Defeated;
                        if (Alive == 0)
                        {
                            NextChapter(ref State, Tracked, Time, Resources);
                        }
                    }
                    break;
                case TutorialChapter.Resources:
                    RunResources(ref State, Hero, Time, Tuning, Resources, Tracked);
                    break;
                case TutorialChapter.Buildings:
                    RunBuildings(ref State, Hero, Church, Time, Tuning, Resources, Tracked, Pending, Enemies);
                    break;
                case TutorialChapter.Wave:
                    RunWave(ref State, Tracked, Pending, Time, Tuning, Alive, Defeated, Resources);
                    break;
                case TutorialChapter.Training:
                    RunTraining(ref State, Hero, Tracked, Pending, Enemies, Time, Tuning, Alive, bAnyHit, bDashHit);
                    break;
            }

            if (State.Chapter > TutorialMission.ChapterCount)
            {
                State.Completed = 1;
                WaveState Waves = SystemAPI.GetSingleton<WaveState>();
                Waves.Phase = 4;
                SystemAPI.SetSingleton(Waves);
                UnityEngine.Debug.Log("[Tutorial] Mission completed.");
            }
            if (State.Chapter == (byte)TutorialChapter.Special && Before.Chapter != State.Chapter)
            {
                Action.Combo = 0;
                Action.ComboIdle = 0;
                Action.ComboPendingLoss = 0;
                Action.ChargeProgress = 0;
                Action.SpecialRemaining = 0;
                EntityManager.SetComponentData(Hero, Action);
            }
            bool bSpecialPractice = TutorialMission.IsSpecialPractice(State.Chapter, State.Step, State.Completed);
            bool bSpecialReady = TutorialMission.IsSpecialActivation(State.Chapter, State.Step, State.Completed) && HeroHealth.Dead == 0 &&
                Action.ComboRequired > 0 && Action.Combo >= Action.ComboRequired;
            bool bSafeLesson = State.Completed == 0 && (State.Chapter == (byte)TutorialChapter.Buildings ||
                State.Chapter == (byte)TutorialChapter.Training);
            bool bProtectHero = bSpecialReady || bSafeLesson;
            bool bInvulnerable = EntityManager.HasComponent<CombatInvulnerability>(Hero);
            if (bProtectHero && !bInvulnerable)
            {
                EntityManager.AddComponent<CombatInvulnerability>(Hero);
            }
            else if (!bProtectHero && bInvulnerable)
            {
                EntityManager.RemoveComponent<CombatInvulnerability>(Hero);
            }
            if (bSafeLesson && !EntityManager.HasComponent<CombatInvulnerability>(Church))
            {
                EntityManager.AddComponent<CombatInvulnerability>(Church);
            }
            else if (!bSafeLesson && EntityManager.HasComponent<CombatInvulnerability>(Church))
            {
                EntityManager.RemoveComponent<CombatInvulnerability>(Church);
            }
            if (bSpecialReady && Activity.MapOpenedAt == 0)
            {
                Activity.MapOpenedAt = SystemAPI.GetSingleton<NetworkTime>().ServerTick.SerializedData;
            }
            else if (!bSpecialReady && (Activity.PreserveFullSpecial != 0 || bSpecialPractice))
            {
                Activity.MapOpenedAt = 0;
            }
            Activity.PreserveFullSpecial = System.Convert.ToByte(bSpecialPractice);
            SystemAPI.SetSingleton(Activity);

            TutorialPresentation Shown = EntityManager.GetComponentData<TutorialPresentation>(Mission);
            TutorialPresentation NextView = Describe(State, Tuning);
            bool bViewChanged = !SamePresentation(Shown, NextView);
            EntityManager.SetComponentData(Mission, NextView);
            if (State.Chapter != Before.Chapter || State.Step != Before.Step || State.Progress != Before.Progress ||
                State.Goal != Before.Goal || State.Completed != Before.Completed || State.Failed != Before.Failed || bViewChanged)
            {
                State.Revision++;
                if (State.Chapter != Before.Chapter || State.Step != Before.Step)
                {
                    UnityEngine.Debug.Log($"[Tutorial] Chapter {State.Chapter}, step {State.Step}.");
                }
            }
            EntityManager.SetComponentData(Mission, State);
        }

        private Entity FindHero()
        {
            foreach (var (Action, Candidate) in SystemAPI.Query<RefRO<HeroActionState>>()
                .WithAll<HeroMoveInput, CombatHealth, LocalTransform>().WithEntityAccess())
            {
                return Candidate;
            }
            return Entity.Null;
        }

        private Entity FindChurch()
        {
            // Before the gameplay spawn the church is a plain entity; only its ghost replacement is played on.
            foreach (var (Health, Candidate) in SystemAPI.Query<RefRO<CombatHealth>>()
                .WithAll<ChurchTag, LocalTransform, GhostInstance>().WithEntityAccess())
            {
                return Candidate;
            }
            return Entity.Null;
        }

        private long TotalResources()
        {
            RunEconomyState Economy = SystemAPI.GetSingleton<RunEconomyState>();
            return Economy.Wood + Economy.Stone + Economy.Iron;
        }

        private NativeHashMap<int, Entity> MapEnemies()
        {
            var Enemies = new NativeHashMap<int, Entity>(16, Allocator.Temp);
            foreach (var (Identifier, Candidate) in SystemAPI.Query<RefRO<PersistentTargetId>>()
                .WithAll<EnemyAgentTag, CombatHealth>().WithEntityAccess())
            {
                Enemies.TryAdd(Identifier.ValueRO.Value, Candidate);
            }
            return Enemies;
        }

        private void UpdateProtection(Entity Mission, TutorialMissionState State, NativeHashMap<int, Entity> Enemies)
        {
            bool bWanted = TutorialMission.IsSpecialPractice(State.Chapter, State.Step, State.Completed) ||
                State.Chapter == (byte)TutorialChapter.Training && (State.Step == 3 || State.Step == 4);
            using var Targets = new NativeList<Entity>(Allocator.Temp);
            foreach (TutorialTrackedEnemy Enemy in EntityManager.GetBuffer<TutorialTrackedEnemy>(Mission))
            {
                if (Enemy.Protected != 0 && Enemies.TryGetValue(Enemy.StableId, out Entity Target))
                {
                    Targets.Add(Target);
                }
            }
            foreach (Entity Target in Targets)
            {
                CombatHealth Health = EntityManager.GetComponentData<CombatHealth>(Target);
                bool bHasFloor = EntityManager.HasComponent<CombatHealthFloor>(Target);
                if (bWanted && Health.Dead == 0)
                {
                    if (!bHasFloor)
                    {
                        EntityManager.AddComponentData(Target, new CombatHealthFloor { Minimum = 1 });
                    }
                    if (Health.Current < Health.Maximum * ProtectedHealFraction)
                    {
                        Health.Current = Health.Maximum;
                        EntityManager.SetComponentData(Target, Health);
                    }
                }
                else if (!bWanted && bHasFloor)
                {
                    EntityManager.RemoveComponent<CombatHealthFloor>(Target);
                }
            }
        }

        private bool TrackHits(DynamicBuffer<TutorialTrackedEnemy> Tracked, NativeHashMap<int, Entity> Enemies,
            HeroActionState Action, ref TutorialMissionState State, out bool bAnyHit)
        {
            // A dash may end in the same tick it connects, so the previous tick's motion also counts.
            bool bDashing = Action.MotionKind == 1 || State.DashedLastTick != 0;
            State.DashedLastTick = (byte)(Action.MotionKind == 1 ? 1 : 0);
            bool bDashHit = false;
            bAnyHit = false;
            for (int Index = 0; Index < Tracked.Length; Index++)
            {
                TutorialTrackedEnemy Enemy = Tracked[Index];
                if (!Enemies.TryGetValue(Enemy.StableId, out Entity Target))
                {
                    continue;
                }
                uint Sequence = EntityManager.GetComponentData<CombatHealth>(Target).HitSequence;
                if (Sequence != Enemy.LastHitSequence)
                {
                    bAnyHit = true;
                    bDashHit |= bDashing;
                    Enemy.LastHitSequence = Sequence;
                    Tracked[Index] = Enemy;
                }
            }
            return bDashHit;
        }

        private int CountAlive(DynamicBuffer<TutorialTrackedEnemy> Tracked, NativeHashMap<int, Entity> Enemies,
            DynamicBuffer<WaveSpawnRequest> Pending)
        {
            int Alive = 0;
            foreach (TutorialTrackedEnemy Enemy in Tracked)
            {
                if (Enemies.TryGetValue(Enemy.StableId, out Entity Target))
                {
                    if (EntityManager.GetComponentData<CombatHealth>(Target).Dead == 0)
                    {
                        Alive++;
                    }
                }
                else if (IsPending(Pending, Enemy.StableId))
                {
                    Alive++;
                }
            }
            return Alive;
        }

        private bool IsNear(DynamicBuffer<TutorialTrackedEnemy> Tracked, NativeHashMap<int, Entity> Enemies,
            float2 Position, float Distance)
        {
            foreach (TutorialTrackedEnemy Enemy in Tracked)
            {
                if (Enemies.TryGetValue(Enemy.StableId, out Entity Target) &&
                    EntityManager.GetComponentData<CombatHealth>(Target).Dead == 0 &&
                    math.distance(EntityManager.GetComponentData<LocalTransform>(Target).Position.xz, Position) <= Distance)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsPending(DynamicBuffer<WaveSpawnRequest> Pending, int StableId)
        {
            foreach (WaveSpawnRequest Request in Pending)
            {
                if (Request.StableId == StableId)
                {
                    return true;
                }
            }
            return false;
        }

        private static void Spawn(ref TutorialMissionState State, DynamicBuffer<TutorialTrackedEnemy> Tracked,
            DynamicBuffer<WaveSpawnRequest> Pending, int Kind, int Count, float2 Center, bool bProtected, byte ExactPosition = 1)
        {
            for (int Index = 0; Index < Count; Index++)
            {
                float Angle = Index * math.PI * 2 / math.max(1, Count);
                int StableId = ++State.NextStableId;
                Pending.Add(new WaveSpawnRequest
                {
                    StableId = StableId,
                    Position = Center + (Count > 1 ? new float2(math.cos(Angle), math.sin(Angle)) * SpawnSpreadMeters : float2.zero),
                    SpeedVariationUnit = -1,
                    WaveNumber = 1,
                    KindOverride = Kind + 1,
                    ExactPosition = ExactPosition
                });
                Tracked.Add(new TutorialTrackedEnemy { StableId = StableId, Protected = (byte)(bProtected ? 1 : 0) });
            }
            State.Spawned = 1;
        }

        private void RemoveEnemies(DynamicBuffer<TutorialTrackedEnemy> Tracked, NativeHashMap<int, Entity> Enemies,
            DynamicBuffer<WaveSpawnRequest> Pending)
        {
            foreach (TutorialTrackedEnemy Enemy in Tracked)
            {
                if (Enemies.TryGetValue(Enemy.StableId, out Entity Target))
                {
                    CombatHealth Health = EntityManager.GetComponentData<CombatHealth>(Target);
                    Health.Current = 0;
                    Health.Dead = 1;
                    EntityManager.SetComponentData(Target, Health);
                }
                for (int Index = Pending.Length - 1; Index >= 0; Index--)
                {
                    if (Pending[Index].StableId == Enemy.StableId)
                    {
                        Pending.RemoveAt(Index);
                    }
                }
            }
            Tracked.Clear();
        }

        private void SkipLesson(ref TutorialMissionState State, DynamicBuffer<TutorialTrackedEnemy> Tracked,
            NativeHashMap<int, Entity> Enemies, DynamicBuffer<WaveSpawnRequest> Pending, RunSimulationTime Time, long Resources)
        {
            RemoveEnemies(Tracked, Enemies, Pending);
            State.Spawned = 0;
            int ChapterIndex = State.Chapter - 1;
            if (ChapterIndex < 0 || ChapterIndex >= TutorialMission.StepCounts.Length ||
                State.Step + 1 >= TutorialMission.StepCounts[ChapterIndex])
            {
                NextChapter(ref State, Tracked, Time, Resources);
                return;
            }
            AdvanceStep(ref State, Time);
        }

        private static void AdvanceStep(ref TutorialMissionState State, RunSimulationTime Time)
        {
            State.Step++;
            State.Failed = 0;
            State.GatherArmed = 0;
            State.NodeRemaining = -1;
            State.StepStartedSeconds = Time.ElapsedSeconds;
        }

        private static void NextChapter(ref TutorialMissionState State, DynamicBuffer<TutorialTrackedEnemy> Tracked,
            RunSimulationTime Time, long Resources)
        {
            if (State.Chapter == (byte)TutorialChapter.Wave)
            {
                State.BattleWon = 1;
            }
            State.Chapter++;
            State.Step = 0;
            State.Spawned = 0;
            State.Failed = 0;
            State.Goal = 0;
            State.Progress = 0;
            State.ChapterStartedSeconds = Time.ElapsedSeconds;
            State.StepStartedSeconds = Time.ElapsedSeconds;
            State.ResourceBaseline = Resources;
            State.GatherArmed = 0;
            State.NodeRemaining = -1;
            State.WatchedId = 0;
            State.TowerId = 0;
            State.ForgeId = 0;
            Tracked.Clear();
        }
    }
}
