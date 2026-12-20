using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.NetCode;
using Unity.Transforms;
using VaticanDefendor.Combat;
using VaticanDefendor.Construction;
using VaticanDefendor.Maps;
using VaticanDefendor.Movement;
using VaticanDefendor.RunEconomy;
using VaticanDefendor.Session;
using VaticanDefendor.Waves;

namespace VaticanDefendor.Production
{
    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    public partial class ResourceReplenishmentSystem : SystemBase
    {
        protected override void OnCreate()
        {
            RequireForUpdate<WaveState>();
        }

        protected override void OnUpdate()
        {
            int Wave = SystemAPI.GetSingleton<WaveState>().WaveNumber;
            foreach (var (Node, Structure) in SystemAPI.Query<RefRW<ResourceNode>, RefRO<StructureInstance>>())
            {
                if (Structure.ValueRO.Kind == StructureKind.ResourceDeposit && Node.ValueRO.Infinite == 0 &&
                    Node.ValueRO.Kind != ResourceKind.None && Node.ValueRO.WaveNumber < Wave)
                {
                    Node.ValueRW.WaveNumber = Wave;
                    Node.ValueRW.Remaining = Node.ValueRO.Capacity;
                }
            }
        }
    }

    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation | WorldSystemFilterFlags.ClientSimulation)]
    [UpdateInGroup(typeof(PredictedSimulationSystemGroup), OrderLast = true)]
    [UpdateAfter(typeof(CombatSimulationGroup))]
    public partial class GatheringSystem : SystemBase
    {
        private EntityQuery _nodes;

        protected override void OnCreate()
        {
            _nodes = GetEntityQuery(typeof(ResourceNode), typeof(StructureInstance), typeof(LocalTransform));
            RequireForUpdate<GatheringTuning>();
            RequireForUpdate<HeroActionState>();
        }

        protected override void OnUpdate()
        {
            RunActivityState Activity = SystemAPI.GetSingleton<RunActivityState>();
            if (Activity.Paused != 0 || Activity.Terminal != 0)
            {
                return;
            }
            GatheringTuning Tuning = SystemAPI.GetSingleton<GatheringTuning>();
            bool bServer = World.IsServer();
            float Delta = SystemAPI.Time.DeltaTime * Activity.Speed;
            ComponentLookup<CombatImpactState> Impacts = GetComponentLookup<CombatImpactState>(true);
            using NativeArray<Entity> Nodes = _nodes.ToEntityArray(Allocator.Temp);
            foreach (var (Action, Position, Health, Input, Hero) in
                SystemAPI.Query<RefRW<HeroActionState>, RefRO<LocalTransform>, RefRO<CombatHealth>, RefRO<HeroMoveInput>>()
                    .WithAll<Simulate>().WithEntityAccess())
            {
                ref HeroActionState State = ref Action.ValueRW;
                if (Health.ValueRO.Dead != 0 || math.any(Input.ValueRO.Direction != float2.zero) ||
                    Input.ValueRO.Charging != 0 || State.MotionKind != 0 || State.SwingRemaining > 0 ||
                    State.SpecialRecoveryRemaining > 0 || State.GuardRemaining > 0 ||
                    Impacts.TryGetComponent(Hero, out CombatImpactState Impact) &&
                    (Impact.FlashRemaining > 0 || Impact.PushRemaining > 0))
                {
                    State.CancelGathering();
                    continue;
                }
                Entity Target = Entity.Null;
                float Distance = Tuning.Range * Tuning.Range;
                foreach (Entity Candidate in Nodes)
                {
                    ResourceNode Node = EntityManager.GetComponentData<ResourceNode>(Candidate);
                    StructureInstance Structure = EntityManager.GetComponentData<StructureInstance>(Candidate);
                    if (Node.Kind == ResourceKind.None || !Node.HasResources ||
                        Structure.Kind != StructureKind.ResourceDeposit ||
                        EntityManager.HasComponent<CombatHealth>(Candidate) &&
                        EntityManager.GetComponentData<CombatHealth>(Candidate).Dead != 0 ||
                        State.GatheringTarget != 0 && State.GatheringTarget != Structure.StructureId)
                    {
                        continue;
                    }
                    float CandidateDistance = math.distancesq(Position.ValueRO.Position.xz,
                        EntityManager.GetComponentData<LocalTransform>(Candidate).Position.xz);
                    if (CandidateDistance <= Distance)
                    {
                        Target = Candidate;
                        Distance = CandidateDistance;
                    }
                }
                if (Target == Entity.Null)
                {
                    State.CancelGathering();
                    continue;
                }
                if (bServer && EntityManager.HasComponent<Simulate>(Target) && !EntityManager.IsComponentEnabled<Simulate>(Target))
                {
                    continue;
                }
                float3 TargetPosition = EntityManager.GetComponentData<LocalTransform>(Target).Position;
                State.GatheringTarget = EntityManager.GetComponentData<StructureInstance>(Target).StructureId;
                float2 Facing = math.normalizesafe(State.Facing, new float2(0, 1));
                float2 Direction = math.normalizesafe(TargetPosition.xz - Position.ValueRO.Position.xz, Facing);
                float Angle = math.atan2(Facing.y * Direction.x - Facing.x * Direction.y, math.dot(Facing, Direction));
                float TurnStep = Tuning.TurnRadiansPerSecond * Delta;
                if (math.abs(Angle) > TurnStep)
                {
                    math.sincos(math.clamp(Angle, -TurnStep, TurnStep), out float Sine, out float Cosine);
                    State.Facing = new float2(Facing.x * Cosine + Facing.y * Sine,
                        Facing.y * Cosine - Facing.x * Sine);
                    State.Gathering = 0;
                    continue;
                }
                State.Facing = Direction;
                State.Gathering = 1;
                State.GatheringProgress += Delta;
                ResourceNode Selected = EntityManager.GetComponentData<ResourceNode>(Target);
                while (State.GatheringProgress >= Tuning.CycleSeconds && Selected.HasResources)
                {
                    State.GatheringProgress -= Tuning.CycleSeconds;
                    int Amount = Selected.Take(Tuning.Amount);
                    if (bServer)
                    {
                        ResourcePickupDrops.Spawn(EntityManager, TargetPosition,
                            ResourceAmounts.For(Selected.Kind, Amount));
                    }
                }
                // GatheringProgress is predicted on the hero; the deposit is a
                // separate ghost and only the server may debit its finite reserve.
                if (bServer && Selected.Infinite == 0)
                {
                    EntityManager.SetComponentData(Target, Selected);
                }
                if (!Selected.HasResources)
                {
                    State.CancelGathering();
                }
            }
        }
    }

    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(PredictedSimulationSystemGroup), OrderLast = true)]
    [UpdateAfter(typeof(GatheringSystem))]
    public partial class ProductionSystem : SystemBase
    {
        private const float UnassistedCycleMultiplier = 2f;
        private static readonly float2[] DropDirections =
        {
            new(0, -1), new(1, 0), new(-1, 0), new(0, 1)
        };
        private EntityQuery _nodes;

        protected override void OnCreate()
        {
            _nodes = GetEntityQuery(typeof(ResourceNode), typeof(LocalTransform));
            RequireForUpdate<GatheringTuning>();
        }

        protected override void OnUpdate()
        {
            RunActivityState Activity = SystemAPI.GetSingleton<RunActivityState>();
            if (Activity.Paused != 0 || Activity.Terminal != 0)
            {
                return;
            }
            float Range = SystemAPI.GetSingleton<GatheringTuning>().ProductionRange;
            RiverMapConfiguration Map = null;
            if (SystemAPI.ManagedAPI.TryGetSingleton(out RiverMapState MapState))
            {
                Map = MapState.Configuration;
            }
            float ScatterRadius = SystemAPI.GetSingleton<ResourcePickupTuning>().ScatterRadius;
            using NativeArray<Entity> Nodes = _nodes.ToEntityArray(Allocator.Temp);
            foreach (var (Source, Position, Health, Producer) in SystemAPI.Query<RefRW<ProductionSource>, RefRO<LocalTransform>,
                RefRO<CombatHealth>>().WithAll<Simulate>().WithEntityAccess())
            {
                if (Health.ValueRO.Dead != 0 || Source.ValueRO.Kind == ResourceKind.None || Source.ValueRO.CycleSeconds <= 0 || Source.ValueRO.AmountPerCycle <= 0)
                {
                    continue;
                }
                ResourceKind Kind = Source.ValueRO.Kind;
                bool bHasBaseProduction = Kind == ResourceKind.Wood || Kind == ResourceKind.Stone;
                float BaseCycleSeconds = Source.ValueRO.CycleSeconds;
                if (bHasBaseProduction)
                {
                    BaseCycleSeconds *= UnassistedCycleMultiplier;
                }
                Source.ValueRW.ProgressSeconds = math.min(BaseCycleSeconds, Source.ValueRO.ProgressSeconds + SystemAPI.Time.DeltaTime * Activity.Speed);
                if (Source.ValueRO.ProgressSeconds < Source.ValueRO.CycleSeconds)
                {
                    continue;
                }
                Entity Selected = Entity.Null;
                float BestDistance = Range * Range;
                foreach (Entity Candidate in Nodes)
                {
                    ResourceNode Node = EntityManager.GetComponentData<ResourceNode>(Candidate);
                    if (Node.Kind != Kind || !Node.HasResources ||
                        EntityManager.HasComponent<CombatHealth>(Candidate) &&
                        EntityManager.GetComponentData<CombatHealth>(Candidate).Dead != 0 ||
                        EntityManager.HasComponent<Simulate>(Candidate) && !EntityManager.IsComponentEnabled<Simulate>(Candidate))
                    {
                        continue;
                    }
                    float Distance = math.distancesq(Position.ValueRO.Position.xz,
                        EntityManager.GetComponentData<LocalTransform>(Candidate).Position.xz);
                    if (Distance < BestDistance)
                    {
                        BestDistance = Distance;
                        Selected = Candidate;
                    }
                }
                int Amount = Source.ValueRO.AmountPerCycle;
                if (Selected != Entity.Null)
                {
                    Amount = Harvest(Selected, Amount);
                }
                else if (!bHasBaseProduction || Source.ValueRO.ProgressSeconds < BaseCycleSeconds)
                {
                    continue;
                }
                MatchMetric Metric = Kind switch
                {
                    ResourceKind.Wood => MatchMetric.ProducedWood,
                    ResourceKind.Stone => MatchMetric.ProducedStone,
                    _ => MatchMetric.ProducedIron
                };
                RunMatchLedger.Find(EntityManager)?.Record(Metric, Amount);
                Source.ValueRW.ProgressSeconds = 0;
                float3 DropOrigin = Position.ValueRO.Position;
                if (EntityManager.HasComponent<StructureInstance>(Producer))
                {
                    StructureInstance Structure = EntityManager.GetComponentData<StructureInstance>(Producer);
                    DropOrigin = ProductionDropOrigin(DropOrigin, Structure, ScatterRadius, Map);
                }
                ResourcePickupDrops.Spawn(EntityManager, DropOrigin, ResourceAmounts.For(Kind, Amount), Ground: Map);
            }
        }

        private static float3 ProductionDropOrigin(float3 Position, StructureInstance Structure, float ScatterRadius, RiverMapConfiguration Map)
        {
            float2 HalfExtents = ConstructionGeometry.HalfExtents(Structure.Kind, Structure.HalfExtent);
            math.sincos(Structure.RotationRadians, out float Sine, out float Cosine);
            float2 WorldExtents = math.mul(new float2x2(math.abs(Cosine), math.abs(Sine),
                math.abs(Sine), math.abs(Cosine)), HalfExtents);
            float2 NearestBank = Position.xz - new float2(0, WorldExtents.y + ScatterRadius + 0.25f);
            bool bFoundBank = false;
            foreach (float2 Direction in DropDirections)
            {
                float Offset = math.dot(math.abs(Direction), WorldExtents) + ScatterRadius + 0.25f;
                float2 Candidate = Position.xz + Direction * Offset;
                if (Map == null || Map.Contains(Candidate.x, Candidate.y, ScatterRadius) &&
                    Map.Height(Candidate.x, Candidate.y) >= Map.WaterLevel + 0.2f)
                {
                    if (Map == null)
                    {
                        return new float3(Candidate.x, Position.y, Candidate.y);
                    }
                    return RiverMapAccess.Position(Map, Candidate);
                }
                if (!bFoundBank && Map.Contains(Candidate.x, Candidate.y, ScatterRadius))
                {
                    NearestBank = Candidate;
                    bFoundBank = true;
                }
            }
            return RiverMapAccess.Position(Map, NearestBank);
        }

        private int Harvest(Entity DepositEntity, int Requested)
        {
            ResourceNode Deposit = EntityManager.GetComponentData<ResourceNode>(DepositEntity);
            int Amount = Deposit.Take(Requested);
            if (Deposit.Infinite == 0)
            {
                EntityManager.SetComponentData(DepositEntity, Deposit);
                if (!Deposit.HasResources && EntityManager.HasComponent<StructureInstance>(DepositEntity))
                {
                    StructureKind Kind = EntityManager.GetComponentData<StructureInstance>(DepositEntity).Kind;
                    if (Kind == StructureKind.Tree || Kind == StructureKind.Rock)
                    {
                        CombatHealth Harvested = EntityManager.GetComponentData<CombatHealth>(DepositEntity);
                        Harvested.Current = 0;
                        Harvested.Dead = 1;
                        EntityManager.SetComponentData(DepositEntity, Harvested);
                    }
                }
            }
            return Amount;
        }
    }
}
