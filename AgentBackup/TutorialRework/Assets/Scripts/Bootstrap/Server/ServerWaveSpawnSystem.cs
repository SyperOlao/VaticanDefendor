using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEngine;
using VaticanDefendor.Agents;
using VaticanDefendor.Combat;
using VaticanDefendor.Navigation;
using VaticanDefendor.Network;
using VaticanDefendor.Waves;
using VaticanDefendor.Session;
using VaticanDefendor.Gameplay;

namespace VaticanDefendor.Server
{
    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateAfter(typeof(WaveScheduleSystem))]
    public partial class ServerWaveSpawnSystem : SystemBase
    {
        private double _nextSpawnSearch;

        protected override void OnCreate()
        {
            RequireForUpdate<RunSession>();
            RequireForUpdate<TargetGhostPrefab>();
            RequireForUpdate<WaveState>();
            RequireForUpdate<EnemyAgentRunTuning>();
        }

        protected override void OnUpdate()
        {
            RunActivityState activity = SystemAPI.GetSingleton<RunActivityState>();
            if (activity.Paused != 0 || activity.Terminal != 0) return;
            RunSimulationTime Time = SystemAPI.GetSingleton<RunSimulationTime>();
            Entity Church = SystemAPI.GetSingletonEntity<ChurchTag>();
            DynamicBuffer<EnemySpawnMark> Marks = EntityManager.GetBuffer<EnemySpawnMark>(Church);
            for (int MarkIndex = Marks.Length - 1; MarkIndex >= 0; MarkIndex--)
            {
                EnemySpawnMark Mark = Marks[MarkIndex];
                Mark.Remaining -= Time.DeltaSeconds;
                if (Mark.Remaining <= 0)
                {
                    Marks.RemoveAt(MarkIndex);
                }
                else
                {
                    Marks[MarkIndex] = Mark;
                }
            }
            Entity wave = SystemAPI.GetSingletonEntity<WaveState>();
            DynamicBuffer<WaveSpawnRequest> requests = EntityManager.GetBuffer<WaveSpawnRequest>(wave);
            if (requests.Length == 0) return;
            // Instantiate/AddComponent invalidate DynamicBuffer safety handles, even
            // when the wave entity itself stays in its chunk. Copy just this batch.
            using NativeArray<WaveSpawnRequest> pending = requests.ToNativeArray(Allocator.Temp);
            Entity prefab = SystemAPI.GetSingleton<TargetGhostPrefab>().Value;
            CombatRunTuning combat = SystemAPI.GetSingleton<CombatRunTuning>();
            EnemyAgentRunTuning agent = SystemAPI.GetSingleton<EnemyAgentRunTuning>();
            NavigationFlowSystem navigation = World.GetExistingSystemManaged<NavigationFlowSystem>();
            SystemAPI.TryGetSingleton(out WaveScheduleConfig schedule);
            int Spawned = 0;
            for (int index = 0; index < pending.Length; index++)
            {
                WaveSpawnRequest request = pending[index];
                float2 position = navigation.NearestWalkable(request.Position);
                if (navigation.Map != null && request.ExactPosition == 0)
                {
                    DynamicBuffer<WaveSpawnPoint> Points = EntityManager.GetBuffer<WaveSpawnPoint>(wave);
                    if (!TryResolveSpawnPoint(navigation, request, Points, Church, Time.ElapsedSeconds, out position))
                    {
                        break;
                    }
                }
                Entity enemy = CombatSession.SpawnTarget(EntityManager, prefab, combat);
                var Configuration = SystemAPI.ManagedAPI.GetSingleton<RunGameplayConfiguration>().Configuration;
                CombatHealth Health = EntityManager.GetComponentData<CombatHealth>(enemy);
                int TotalWeight = 0;
                foreach (EnemyCombatConfiguration Profile in Configuration.Enemies)
                {
                    TotalWeight += Profile.SpawnWeight;
                }
                int Selection = (int)(math.hash(new uint2((uint)request.StableId, 7919)) % (uint)TotalWeight);
                EnemyCombatConfiguration Selected = Configuration.Enemies[0];
                foreach (EnemyCombatConfiguration Profile in Configuration.Enemies)
                {
                    Selection -= Profile.SpawnWeight;
                    if (Selection < 0)
                    {
                        Selected = Profile;
                        break;
                    }
                }
                if (request.KindOverride != 0)
                {
                    Selected = System.Array.Find(Configuration.Enemies, Profile => Profile.Kind == request.KindOverride - 1) ??
                        throw new System.InvalidOperationException($"Unknown enemy kind {request.KindOverride - 1} in spawn request.");
                }
                Health.Maximum = Selected.Health * (1 + (request.WaveNumber - 1) * Configuration.EnemyHealthGrowth) *
                    (1 + schedule.CampaignDifficulty * 0.008f);
                Health.Current = Health.Maximum;
                EntityManager.SetComponentData(enemy, Health);
                EntityManager.SetComponentData(enemy, new PersistentTargetId
                {
                    Value = request.StableId
                });
                EntityManager.SetComponentData(enemy,
                    LocalTransform.FromPosition(VaticanDefendor.Maps.RiverMapAccess.Position(navigation.Map, position)));
                EntityManager.SetComponentData(enemy, new CombatTargetRole { AgentControlled = 1 });
                EntityManager.SetComponentData(enemy, new CombatDeathLifecycle
                {
                    DespawnDelaySeconds = CombatFeelConfiguration.EnemyCorpseLifetime
                });

                EntityManager.SetComponentData(enemy, new EnemyAgentTuning
                {
                    SpeedMetersPerSecond = Selected.Speed + request.SpeedVariationUnit * Selected.SpeedVariation,
                    FormationDistanceMeters = Selected.FormationDistance
                });
                EntityManager.SetComponentData(enemy, new NavigationGoal
                {
                    StoppingDistanceMeters = agent.FormationDistanceMeters
                });
                EntityManager.SetComponentData(enemy, new NavigationSteering());
                EntityManager.SetComponentData(enemy, new EnemyCombatTuning
                {
                    Kind = Selected.Kind,
                    ShieldCosine = math.cos(math.radians(Configuration.Combat.ShieldHalfAngleDegrees)),
                    ArmorTier = math.clamp(request.WaveNumber / 3, 0, 3),
                    HalfWidth = Selected.HalfWidth,
                    MinimumRange = Selected.MinimumRange,
                    DashDistance = Selected.DashDistance,
                    DashDuration = Selected.DashDuration,
                    ThrustLength = Selected.ThrustLength,
                    ProjectileSpeed = Selected.ProjectileSpeed,
                    Damage = Selected.Damage * Configuration.EnemyDamageMultiplier *
                        (1 + (request.WaveNumber - 1) * Configuration.EnemyDamageGrowth) *
                        (1 + schedule.CampaignDifficulty * 0.004f),
                    AttackRadiusMeters = Selected.Range,
                    WindupSeconds = Selected.Windup,
                    RecoverySeconds = Selected.Recovery
                });
                EntityManager.SetComponentData(enemy, new EnemyCombatAttackState());
                string StatKey = "enemy.kind." + Selected.Kind.ToString(System.Globalization.CultureInfo.InvariantCulture);
                EntityManager.AddComponentData(enemy, new MatchTrackedEnemy { Wave = request.WaveNumber, Key = new Unity.Collections.FixedString128Bytes(StatKey) });
                RunMatchLedger.Find(EntityManager)?.Record(MatchMetric.Spawned, 1, wave: request.WaveNumber);
                AddSpawnMark(EntityManager.GetBuffer<EnemySpawnMark>(Church), position);
                Spawned++;

                if (index < 8 || index % 100 == 0)
                    Debug.Log($"[Waves] Spawned enemy wave={request.WaveNumber} " +
                        $"position=({position.x:F1},{position.y:F1}) entity={enemy.Index}.");
            }
            if (Spawned > 0)
            {
                EntityManager.GetBuffer<WaveSpawnRequest>(wave).RemoveRange(0, Spawned);
            }
        }

        private bool TryResolveSpawnPoint(NavigationFlowSystem Navigation, WaveSpawnRequest Request,
            DynamicBuffer<WaveSpawnPoint> Points, Entity Church, double Now, out float2 Position)
        {
            if (Points.Length > 0 && Points[0].WaveNumber == Request.WaveNumber)
            {
                return TryAvailablePoint(Navigation, Points, Request.StableId, out Position);
            }
            Position = default;
            Entity Hero = SystemAPI.GetSingleton<RunSession>().Hero;
            if (Now < _nextSpawnSearch || !EntityManager.HasComponent<LocalTransform>(Hero))
            {
                return false;
            }
            _nextSpawnSearch = Now + 0.5;
            Points.Clear();
            float2 HeroPosition = EntityManager.GetComponentData<LocalTransform>(Hero).Position.xz;
            float2 ChurchPosition = EntityManager.GetComponentData<LocalTransform>(Church).Position.xz;
            using var Candidates = new NativeList<float2>(Allocator.Temp);
            Navigation.CollectWaveSpawnCandidates(ChurchPosition, HeroPosition, WaveSpawnPoint.MinimumHeroDistance, Candidates);
            RunRandomState Random = SystemAPI.GetSingleton<RunRandomState>();
            int Count = WaveSpawnPoint.CountForWave(Request.WaveNumber);
            while (Points.Length < Count && Candidates.Length > 0)
            {
                int Index = (int)(RunSimulationSession.NextUnitFloat(ref Random) * Candidates.Length);
                float2 Candidate = Candidates[Index];
                Candidates.RemoveAtSwapBack(Index);
                bool bSeparated = true;
                foreach (WaveSpawnPoint Point in Points)
                {
                    if (math.distancesq(Point.Position, Candidate) < math.square(WaveSpawnPoint.MinimumSpacing))
                    {
                        bSeparated = false;
                        break;
                    }
                }
                if (bSeparated)
                {
                    Points.Add(new WaveSpawnPoint { WaveNumber = Request.WaveNumber, Position = Candidate });
                }
            }
            SystemAPI.SetSingleton(Random);
            return TryAvailablePoint(Navigation, Points, Request.StableId, out Position);
        }

        private bool TryAvailablePoint(NavigationFlowSystem Navigation, DynamicBuffer<WaveSpawnPoint> Points,
            int SpawnId, out float2 Position)
        {
            for (int Offset = 0; Offset < Points.Length; Offset++)
            {
                Position = Points[(SpawnId + Offset) % Points.Length].Position;
                bool bOccupied = false;
                foreach (var (Health, Transform) in SystemAPI.Query<RefRO<CombatHealth>, RefRO<LocalTransform>>().WithAll<EnemyAgentTag>())
                {
                    if (Health.ValueRO.Dead == 0 && math.distancesq(Position, Transform.ValueRO.Position.xz) <
                        EnemyCrowd.BodyDiameterMeters * EnemyCrowd.BodyDiameterMeters)
                    {
                        bOccupied = true;
                        break;
                    }
                }
                if (!bOccupied && Navigation.IsWalkable(Position))
                {
                    return true;
                }
            }
            Position = default;
            return false;
        }

        private static void AddSpawnMark(DynamicBuffer<EnemySpawnMark> Marks, float2 Position)
        {
            var Mark = new EnemySpawnMark { Position = Position, Remaining = EnemySpawnMark.Duration };
            for (int Index = 0; Index < Marks.Length; Index++)
            {
                if (math.all(Marks[Index].Position == Position))
                {
                    Marks[Index] = Mark;
                    return;
                }
            }
            Marks.Add(Mark);
        }
    }
}
