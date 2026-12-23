using System;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using VaticanDefendor.Agents;
using VaticanDefendor.Combat;
using VaticanDefendor.Session;

namespace VaticanDefendor.Waves
{
    public struct WaveScheduleConfig : IComponentData
    {
        public float InitialDelaySeconds;
        public int InitialEnemyCount;
        public int EnemiesAddedPerWave;
        public float SpawnIntervalSeconds;
        public int MaximumSpawnsPerTick;
        public float WaveDelaySeconds;
        public int RemainingEnemiesBeforeNextWave;
        public int MaximumSimultaneousEnemies;
        public int MaximumWaves;
        public float SpawnRadiusMeters;
        public int CampaignDifficulty;
    }

    public struct WaveState : IComponentData
    {
        public const byte Completed = 4;
        public const byte SpawningFinalAssault = 5;
        public const byte ClearingFinalAssault = 6;

        public int WaveNumber;
        public int SpawnedInWave;
        public int TotalSpawned;
        public double NextEventSeconds;
        public byte Phase;
    }

    public struct WaveSpawnRequest : IBufferElementData
    {
        public int StableId;
        public float2 Position;
        public float SpeedVariationUnit;
        public int WaveNumber;
        // Zero keeps the weighted choice; otherwise the enemy kind plus one.
        public int KindOverride;
        // Non-zero spawns at Position instead of a river entry.
        public byte ExactPosition;
    }

    [Serializable]
    public struct WaveSpawnPoint : IBufferElementData
    {
        public const int MaximumCount = 5;
        public const float MinimumHeroDistance = 12f;
        public const float MinimumSpacing = 10f;

        public int WaveNumber;
        public float2 Position;

        public static int CountForWave(int WaveNumber)
        {
            if (WaveNumber <= 1)
            {
                return 1;
            }
            return math.min(MaximumCount, 2 + (WaveNumber - 2) / 3);
        }
    }

    public static class WaveSession
    {
        public static Entity Create(EntityManager entities, WaveScheduleConfig config)
        {
            if (config.InitialDelaySeconds < 0f || config.InitialEnemyCount < 1 ||
                config.EnemiesAddedPerWave < 0 || config.SpawnIntervalSeconds <= 0f ||
                config.MaximumSpawnsPerTick < 1 || config.WaveDelaySeconds < 0f || config.RemainingEnemiesBeforeNextWave < 0 ||
                config.MaximumSimultaneousEnemies < 1 || config.MaximumWaves < 1 ||
                config.SpawnRadiusMeters <= 0f)
                throw new ArgumentException("Wave schedule is invalid.", nameof(config));
            Entity entity = entities.CreateEntity(typeof(WaveScheduleConfig), typeof(WaveState));
            entities.SetComponentData(entity, config);
            entities.SetComponentData(entity, new WaveState
            {
                WaveNumber = 1,
                NextEventSeconds = config.InitialDelaySeconds
            });
            entities.AddBuffer<WaveSpawnRequest>(entity);
            entities.AddBuffer<WaveSpawnPoint>(entity);
            return entity;
        }
    }

    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    public partial class WaveScheduleSystem : SystemBase
    {
        protected override void OnCreate()
        {
            RequireForUpdate<WaveScheduleConfig>();
            RequireForUpdate<HeroCombatStamina>();
            RequireForUpdate<RunSimulationTime>();
            RequireForUpdate<RunRandomState>();
        }

        protected override void OnUpdate()
        {
            RunActivityState activity = SystemAPI.GetSingleton<RunActivityState>();
            if (activity.Paused != 0 || activity.Terminal != 0) return;
            WaveScheduleConfig config = SystemAPI.GetSingleton<WaveScheduleConfig>();
            WaveState state = SystemAPI.GetSingleton<WaveState>();
            RunSimulationTime time = SystemAPI.GetSingleton<RunSimulationTime>();
            RunRandomState random = SystemAPI.GetSingleton<RunRandomState>();
            DynamicBuffer<WaveSpawnRequest> pending =
                EntityManager.GetBuffer<WaveSpawnRequest>(SystemAPI.GetSingletonEntity<WaveState>());
            int living = 0;
            foreach (RefRO<CombatHealth> health in
                SystemAPI.Query<RefRO<CombatHealth>>().WithAll<EnemyAgentTag>())
                if (health.ValueRO.Dead == 0) living++;

            if (state.Phase < WaveState.Completed &&
                SystemAPI.TryGetSingleton(out ChurchRunGoal goal) && goal.FinalAssault != 0 &&
                SystemAPI.GetSingleton<ChurchRunState>().Level >= goal.Level)
            {
                state.WaveNumber++;
                state.SpawnedInWave = 0;
                state.NextEventSeconds = time.ElapsedSeconds;
                state.Phase = WaveState.SpawningFinalAssault;
            }
            int Planned = config.InitialEnemyCount +
                (math.min(state.WaveNumber, config.MaximumWaves) - 1) * config.EnemiesAddedPerWave;
            bool bFinalAssault = state.Phase == WaveState.SpawningFinalAssault;
            if (bFinalAssault)
            {
                Planned += math.max(8, Planned / 2);
            }
            if (state.Phase == 0 && time.ElapsedSeconds >= state.NextEventSeconds)
            {
                state.Phase = 1;
                state.NextEventSeconds = time.ElapsedSeconds;
                Debug.Log($"[Waves] Started wave {state.WaveNumber}; target count {Planned}.");
            }

            if (state.Phase == 1 || bFinalAssault)
            {
                int budget = config.MaximumSpawnsPerTick;
                while (state.SpawnedInWave < Planned && budget-- > 0 &&
                    living + pending.Length < config.MaximumSimultaneousEnemies &&
                    time.ElapsedSeconds >= state.NextEventSeconds)
                {
                    float2 position;
                    if (state.WaveNumber == 1 && state.SpawnedInWave == 0)
                    {
                        position = new float2(0f, config.SpawnRadiusMeters);
                    }
                    else
                    {
                        float angle = RunSimulationSession.NextUnitFloat(ref random) *
                            math.PI * 2f;
                        position = new float2(math.sin(angle), math.cos(angle)) *
                            config.SpawnRadiusMeters;
                    }
                    pending.Add(new WaveSpawnRequest
                    {
                        StableId = state.TotalSpawned + 1,
                        Position = position,
                        SpeedVariationUnit = RunSimulationSession.NextUnitFloat(ref random) * 2f - 1f,
                        WaveNumber = state.WaveNumber
                    });
                    state.SpawnedInWave++;
                    state.TotalSpawned++;
                    state.NextEventSeconds += config.SpawnIntervalSeconds;
                }
                if (state.SpawnedInWave == Planned)
                {
                    if (bFinalAssault)
                    {
                        state.Phase = WaveState.ClearingFinalAssault;
                    }
                    else
                    {
                        state.Phase = 2;
                    }
                }
            }

            if (state.Phase == WaveState.ClearingFinalAssault && living == 0 && pending.Length == 0)
            {
                state.Phase = WaveState.Completed;
            }
            if (state.Phase == 2 && living <= config.RemainingEnemiesBeforeNextWave && pending.Length == 0)
            {
                if (state.WaveNumber >= config.MaximumWaves && !SystemAPI.HasSingleton<ChurchRunGoal>())
                {
                    if (living == 0)
                    {
                        state.Phase = WaveState.Completed;
                        Debug.Log($"[Waves] Completed {state.WaveNumber} waves.");
                    }
                }
                else
                {
                    state.Phase = 3;
                    state.NextEventSeconds = time.ElapsedSeconds + config.WaveDelaySeconds;
                }
            }
            if (state.Phase == 3 && time.ElapsedSeconds >= state.NextEventSeconds)
            {
                state.WaveNumber++;
                state.SpawnedInWave = 0;
                state.Phase = 1;
                Debug.Log($"[Waves] Started wave {state.WaveNumber}; target count " +
                    $"{config.InitialEnemyCount + (math.min(state.WaveNumber, config.MaximumWaves) - 1) * config.EnemiesAddedPerWave}.");
            }
            RunMatchLedger.Find(EntityManager)?.BeginWave(state.WaveNumber);
            SystemAPI.SetSingleton(state);
            SystemAPI.SetSingleton(random);
        }
    }
}
