using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using VaticanDefendor.Combat;
using VaticanDefendor.Construction;
using VaticanDefendor.Navigation;
using VaticanDefendor.Production;
using VaticanDefendor.RunEconomy;
using VaticanDefendor.Session;
using VaticanDefendor.Waves;

namespace VaticanDefendor.Tutorial
{
    public partial class TutorialDirectorSystem
    {
        private void PlaceHubPractice(ref TutorialMissionState State, Entity Hero, TutorialMissionTuning Tuning)
        {
            NavigationFlowSystem Navigation = World.GetExistingSystemManaged<NavigationFlowSystem>();
            for (float Radius = Tuning.DemonstrationSpawnDistance; Radius <= Tuning.ShowcaseSearchRadius; Radius += 1)
            {
                for (int DirectionIndex = 0; DirectionIndex < 24; DirectionIndex++)
                {
                    float Angle = DirectionIndex * math.PI * 2 / 24;
                    float2 Candidate = Tuning.Church + new float2(math.cos(Angle), math.sin(Angle)) * Radius;
                    bool bClear = true;
                    for (int SampleIndex = 0; SampleIndex <= 8; SampleIndex++)
                    {
                        if (!Navigation.IsWalkable(Candidate + new float2(0, SampleIndex * Tuning.DemonstrationSpawnDistance / 8)))
                        {
                            bClear = false;
                            break;
                        }
                    }
                    if (!bClear)
                    {
                        continue;
                    }
                    LocalTransform Transform = EntityManager.GetComponentData<LocalTransform>(Hero);
                    Transform.Position = new float3(Candidate.x, Navigation.Map.Height(Candidate.x, Candidate.y), Candidate.y);
                    EntityManager.SetComponentData(Hero, Transform);
                    State.Marker = Candidate + new float2(0, Tuning.DemonstrationSpawnDistance);
                    return;
                }
            }
            throw new System.InvalidOperationException("No clear tutorial hub practice lane was found.");
        }

        private void RunTowerDemonstration(ref TutorialMissionState State, Entity Hero,
            DynamicBuffer<TutorialTrackedEnemy> Tracked, DynamicBuffer<WaveSpawnRequest> Pending,
            NativeHashMap<int, Entity> Enemies, RunSimulationTime Time, TutorialMissionTuning Tuning)
        {
            if (State.TowerId == 0 || IsStructureDead(State.TowerId))
            {
                State.TowerId = SpawnLessonBuilding(StructureKind.Tower, Tuning.TowerSite, Hero, Time, Tuning);
                if (State.TowerId == 0)
                {
                    return;
                }
            }
            if (State.Step == (byte)TutorialBuildingStep.CannonDemonstration)
            {
                UpgradeLessonTower(State.TowerId, Hero, Time);
            }
            if (State.Spawned == 0)
            {
                if (Time.ElapsedSeconds - State.StepStartedSeconds < Tuning.ChapterDelaySeconds)
                {
                    return;
                }
                float2 Tower = StructurePosition(State.TowerId, Tuning.TowerSite);
                float2 AwayFromChurch = math.normalizesafe(Tower - Tuning.Church, new float2(1, 0));
                float2 SpawnPoint = Tuning.Ford;
                NavigationFlowSystem Navigation = World.GetExistingSystemManaged<NavigationFlowSystem>();
                float BestDirection = -2;
                for (int DirectionIndex = 0; DirectionIndex < 24; DirectionIndex++)
                {
                    float Angle = DirectionIndex * math.PI * 2 / 24;
                    float2 Direction = new float2(math.cos(Angle), math.sin(Angle));
                    float2 Candidate = Tower + Direction * Tuning.DemonstrationSpawnDistance;
                    float Alignment = math.dot(Direction, AwayFromChurch);
                    if (Alignment > BestDirection && Navigation.Map.CanWalk(Candidate.x, Candidate.y, 2))
                    {
                        SpawnPoint = Candidate;
                        BestDirection = Alignment;
                    }
                }
                int Count = 1;
                if (State.Step == (byte)TutorialBuildingStep.CannonDemonstration)
                {
                    Count = Tuning.CannonEnemyCount;
                }
                Spawn(ref State, Tracked, Pending, Tuning.DemonstrationEnemyKind, Count, SpawnPoint, false);
                return;
            }
            State.Goal = Tracked.Length;
            State.Progress = Tracked.Length - CountAlive(Tracked, Enemies, Pending);
            if (State.Progress == State.Goal)
            {
                Tracked.Clear();
                State.Spawned = 0;
                AdvanceStep(ref State, Time);
            }
        }

        private void UpgradeLessonTower(int Identifier, Entity Hero, RunSimulationTime Time)
        {
            Entity Tower = LessonStructure(Identifier);
            if (Tower == Entity.Null)
            {
                return;
            }
            ConstructionEconomyTuning Tuning = SystemAPI.GetSingleton<ConstructionEconomyTuning>();
            Ensure(Tuning.ArmamentCost * Tuning.MaximumLevel);
            Entity Run = SystemAPI.GetSingletonEntity<ConstructionRunState>();
            RunEconomyState Economy = SystemAPI.GetSingleton<RunEconomyState>();
            while (EntityManager.GetComponentData<StructureInstance>(Tower).Level < Tuning.MaximumLevel)
            {
                StructureInstance Structure = EntityManager.GetComponentData<StructureInstance>(Tower);
                ConstructionOperation Operation = ConstructionOperation.Upgrade;
                if (StructureActionRules.ChooseTowerBranch(Structure.Kind, Structure.Level, Tuning))
                {
                    Operation = ConstructionOperation.UpgradeCannon;
                }
                LocalTransform HeroPosition = EntityManager.GetComponentData<LocalTransform>(Hero);
                LocalTransform Nearby = HeroPosition;
                Nearby.Position = EntityManager.GetComponentData<LocalTransform>(Tower).Position;
                EntityManager.SetComponentData(Hero, Nearby);
                ConstructionOutcome Outcome = StructureActionRules.Apply(EntityManager, Run, Hero,
                    new ConstructionRequest { Operation = Operation, TargetStructureId = Identifier }, Time, ref Economy);
                EntityManager.SetComponentData(Hero, HeroPosition);
                if (Outcome != ConstructionOutcome.Built)
                {
                    throw new System.InvalidOperationException("Tutorial cannon upgrade failed: " + Outcome);
                }
            }
            SystemAPI.SetSingleton(Economy);
        }

        private Entity LessonStructure(int Identifier)
        {
            foreach (var (Structure, Candidate) in SystemAPI.Query<RefRO<StructureInstance>>().WithEntityAccess())
            {
                if (Structure.ValueRO.StructureId == Identifier)
                {
                    return Candidate;
                }
            }
            return Entity.Null;
        }

        private void EnsureShowcase(ref int Identifier, StructureKind Kind, ResourceKind Resource,
            Entity Hero, RunSimulationTime Time, TutorialMissionTuning Tuning)
        {
            if (Identifier != 0 && !IsStructureDead(Identifier))
            {
                return;
            }
            float2 Source = DepositMarker(Resource, Tuning.Church);
            Identifier = SpawnLessonBuilding(Kind, Source, Hero, Time, Tuning);
        }

        private int SpawnLessonBuilding(StructureKind Kind, float2 Center, Entity Hero,
            RunSimulationTime Time, TutorialMissionTuning Tuning)
        {
            if (!TryDefinition(Kind, out ConstructionDefinitionRuntime Definition))
            {
                throw new System.InvalidOperationException("Tutorial building definition is missing: " + Kind);
            }
            Ensure(Price(Kind));
            Entity Run = SystemAPI.GetSingletonEntity<ConstructionRunState>();
            Entity NavigationEntity = SystemAPI.GetSingletonEntity<NavigationGridConfig>();
            Entity Prefab = SystemAPI.GetSingleton<StructureGhostPrefab>().Value;
            NavigationFlowSystem Navigation = World.GetExistingSystemManaged<NavigationFlowSystem>();
            ConstructionRunState Previous = EntityManager.GetComponentData<ConstructionRunState>(Run);
            RunEconomyState Economy = SystemAPI.GetSingleton<RunEconomyState>();
            RunActivityState Activity = SystemAPI.GetSingleton<RunActivityState>();
            float SearchRadius = Tuning.ShowcaseSearchRadius;
            if (Definition.ProductionKind != ResourceKind.None)
            {
                SearchRadius = math.min(SearchRadius, SystemAPI.GetSingleton<GatheringTuning>().ProductionRange);
            }
            for (float Radius = Definition.HalfExtentMeters + 1; Radius <= SearchRadius; Radius += 1)
            {
                for (int DirectionIndex = 0; DirectionIndex < 24; DirectionIndex++)
                {
                    float Angle = DirectionIndex * math.PI * 2 / 24;
                    float2 Position = Center + new float2(math.cos(Angle), math.sin(Angle)) * Radius;
                    ConstructionResultRpc Result = ConstructionSession.Apply(EntityManager, Run, Prefab, NavigationEntity,
                        Navigation, Hero, Activity, Time, ref Economy, new ConstructionRequest
                        {
                            OperationId = Previous.LastOperationId + 1,
                            Operation = ConstructionOperation.Build,
                            DefinitionId = Definition.StableId,
                            StartX = Position.x,
                            StartZ = Position.y,
                            EndX = Position.x,
                            EndZ = Position.y
                        });
                    ConstructionRunState Current = EntityManager.GetComponentData<ConstructionRunState>(Run);
                    int Identifier = Previous.NextStructureId;
                    Previous.NextStructureId = Current.NextStructureId;
                    // Scripted buildings must not consume the player's command sequence.
                    EntityManager.SetComponentData(Run, Previous);
                    if (Result.Outcome == ConstructionOutcome.Built)
                    {
                        SystemAPI.SetSingleton(Economy);
                        return Identifier;
                    }
                    if (Result.Outcome == ConstructionOutcome.RateLimited)
                    {
                        return 0;
                    }
                }
            }
            throw new System.InvalidOperationException("No valid tutorial building position was found: " + Kind);
        }
    }
}
