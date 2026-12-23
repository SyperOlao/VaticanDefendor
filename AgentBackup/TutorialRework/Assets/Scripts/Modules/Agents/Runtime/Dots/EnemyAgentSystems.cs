using Unity.Entities;
using Unity.Collections;
using Unity.Mathematics;
using Unity.NetCode;
using Unity.Transforms;
using VaticanDefendor.Combat;
using VaticanDefendor.Navigation;
using VaticanDefendor.Session;

namespace VaticanDefendor.Agents
{
    public struct EnemyAgentTag : IComponentData { }

    internal struct EnemyTargetCandidate
    {
        public Entity Entity;
        public float2 Position;
        public float Priority;
    }

    public struct EnemyAgentTuning : IComponentData
    {
        [GhostField] public float SpeedMetersPerSecond;
        [GhostField] public float FormationDistanceMeters;
    }

    public struct EnemyAgentRunTuning : IComponentData
    {
        public float SpeedMetersPerSecond;
        public float SpeedVariationMetersPerSecond;
        public float FormationDistanceMeters;
        public float AttackDamage;
        public float AttackRadiusMeters;
        public float WindupSeconds;
        public float RecoverySeconds;
        public float DespawnDelaySeconds;
    }

    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation | WorldSystemFilterFlags.ClientSimulation)]
    [UpdateInGroup(typeof(PredictedSimulationSystemGroup))]
    [UpdateBefore(typeof(NavigationFlowSystem))]
    public partial class EnemyDecisionSystem : SystemBase
    {
        private EntityQuery _simulatedEnemies;
        private EntityQuery _feel;
        private readonly CombatFeelConfiguration _defaultFeel = new();

        protected override void OnCreate()
        {
            RequireForUpdate<NavigationGoalRequest>();
            _simulatedEnemies = GetEntityQuery(typeof(EnemyAgentTag), typeof(Simulate));
            _feel = GetEntityQuery(typeof(CombatFeelSettings));
        }

        protected override void OnUpdate()
        {
            if (SystemAPI.GetSingleton<RunActivityState>().Paused != 0 ||
                SystemAPI.GetSingleton<RunActivityState>().Terminal != 0) return;
            Entity Church = Entity.Null;
            float2 ChurchPosition = float2.zero;
            foreach (var (Health, Transform, Candidate) in SystemAPI.Query<RefRO<CombatHealth>, RefRO<LocalTransform>>()
                .WithAll<ChurchTag>().WithEntityAccess())
            {
                if (Health.ValueRO.Dead == 0)
                {
                    Church = Candidate;
                    ChurchPosition = Transform.ValueRO.Position.xz;
                    break;
                }
            }
            SystemAPI.SetSingleton(new NavigationGoalRequest { Active = (byte)(Church != Entity.Null ? 1 : 0), Target = Church, Position = ChurchPosition });
            // IsEmpty respects Simulate enable bits; RequireForUpdate would ignore them.
            if (World.IsClient() && _simulatedEnemies.IsEmpty) return;
            if (World.IsClient())
            {
                ComponentLookup<CombatImpactState> ClientImpacts = SystemAPI.GetComponentLookup<CombatImpactState>(true);
                foreach (var (Health, Goal, Enemy) in SystemAPI.Query<RefRO<CombatHealth>, RefRW<NavigationGoal>>()
                    .WithAll<EnemyAgentTag, Simulate>().WithEntityAccess())
                {
                    Entity Target = Goal.ValueRO.Target;
                    if (Health.ValueRO.Dead != 0 || !EntityManager.HasComponent<CombatHealth>(Target) ||
                        EntityManager.GetComponentData<CombatHealth>(Target).Dead != 0 ||
                        ClientImpacts.TryGetComponent(Enemy, out CombatImpactState Impact) && Impact.SkeletalFlight != 0)
                    {
                        Goal.ValueRW.Active = 0;
                        continue;
                    }
                    Goal.ValueRW.Position = EntityManager.GetComponentData<LocalTransform>(Target).Position.xz;
                }
                return;
            }
            CombatFeelConfiguration Feel = _defaultFeel;
            if (!_feel.IsEmptyIgnoreFilter)
            {
                Feel = EntityManager.GetComponentObject<CombatFeelSettings>(_feel.GetSingletonEntity()).Configuration;
            }
            using var Candidates = new Unity.Collections.NativeList<EnemyTargetCandidate>(Unity.Collections.Allocator.Temp);
            foreach (var (Health, Transform, Candidate) in SystemAPI.Query<RefRO<CombatHealth>, RefRO<LocalTransform>>()
                .WithNone<CombatTargetTag>().WithEntityAccess())
            {
                if (Health.ValueRO.Dead != 0)
                {
                    continue;
                }
                bool bHero = EntityManager.HasComponent<HeroCombatStamina>(Candidate);
                bool bStructure = EntityManager.HasComponent<StructureCombatState>(Candidate) &&
                    EntityManager.GetComponentData<StructureCombatState>(Candidate).Level > 0;
                if (!bHero && !bStructure && Candidate != Church)
                {
                    continue;
                }
                float Priority = Feel.EnemyBuildingTargetPriority;
                if (bHero)
                {
                    Priority = Feel.EnemyPlayerTargetPriority;
                }
                else if (Candidate == Church)
                {
                    Priority = Feel.EnemyChurchTargetPriority;
                }
                Candidates.Add(new EnemyTargetCandidate { Entity = Candidate, Position = Transform.ValueRO.Position.xz, Priority = Priority });
            }
            ComponentLookup<CombatImpactState> Impacts = SystemAPI.GetComponentLookup<CombatImpactState>(true);
            ComponentLookup<EnemyCombatAttackState> Attacks = SystemAPI.GetComponentLookup<EnemyCombatAttackState>(true);
            var Tokens = new NativeHashMap<Entity, int>(Candidates.Length + 1, Allocator.Temp);
            try
            {
                foreach (EnemyTargetCandidate Candidate in Candidates)
                {
                    Tokens.Add(Candidate.Entity, 0);
                }
                foreach (var (Health, Goal, Enemy) in SystemAPI.Query<RefRO<CombatHealth>, RefRO<NavigationGoal>>()
                    .WithAll<EnemyAgentTag>().WithEntityAccess())
                {
                    if (Health.ValueRO.Dead == 0 &&
                        (!Impacts.TryGetComponent(Enemy, out CombatImpactState Impact) || Impact.SkeletalFlight == 0) &&
                        Tokens.TryGetValue(Goal.ValueRO.Target, out int Count))
                    {
                        Tokens[Goal.ValueRO.Target] = Count + 1;
                    }
                }
                foreach (var (Health, Transform, Goal, Tuning, Enemy) in
                    SystemAPI.Query<RefRO<CombatHealth>, RefRO<LocalTransform>, RefRW<NavigationGoal>, RefRO<EnemyCombatTuning>>()
                        .WithAll<EnemyAgentTag, Simulate>().WithEntityAccess())
                {
                    if (Health.ValueRO.Dead != 0 ||
                        Impacts.TryGetComponent(Enemy, out CombatImpactState Impact) && Impact.SkeletalFlight != 0)
                    {
                        Goal.ValueRW.Active = 0;
                        Goal.ValueRW.Target = Entity.Null;
                        continue;
                    }
                    Entity PreviousTarget = Goal.ValueRO.Target;
                    if (Tokens.TryGetValue(PreviousTarget, out int PreviousCount))
                    {
                        Tokens[PreviousTarget] = PreviousCount - 1;
                    }
                    Entity Target = Entity.Null;
                    float2 Position = Transform.ValueRO.Position.xz;
                    float2 TargetPosition = Position;
                    float Best = 0;
                    float PreviousScore = 0;
                    float2 PreviousPosition = Position;
                    Entity CommittedTarget = Entity.Null;
                    if (Attacks.TryGetComponent(Enemy, out EnemyCombatAttackState Attack) &&
                        (Attack.Phase == 1 || Attack.Phase == 3))
                    {
                        CommittedTarget = Attack.Target;
                    }
                    foreach (EnemyTargetCandidate Candidate in Candidates)
                    {
                        if (Candidate.Entity == CommittedTarget)
                        {
                            Target = Candidate.Entity;
                            TargetPosition = Candidate.Position;
                            PreviousScore = 0;
                            break;
                        }
                        float Distance = math.distance(Position, Candidate.Position);
                        float Score = Candidate.Priority / ((Feel.EnemyTargetDistanceOffset + Distance) *
                            (1 + Feel.EnemyTargetTokenPenalty * Tokens[Candidate.Entity]));
                        if (Candidate.Entity == PreviousTarget)
                        {
                            PreviousScore = Score;
                            PreviousPosition = Candidate.Position;
                        }
                        if (Score > Best)
                        {
                            Best = Score;
                            Target = Candidate.Entity;
                            TargetPosition = Candidate.Position;
                        }
                    }
                    if (PreviousScore > 0 && Best <= PreviousScore * Feel.EnemyTargetSwitchRatio)
                    {
                        Target = PreviousTarget;
                        TargetPosition = PreviousPosition;
                    }
                    if (Target != Entity.Null)
                    {
                        Tokens[Target] = Tokens[Target] + 1;
                    }
                    bool bActive = Target != Entity.Null && Health.ValueRO.Dead == 0;
                    Goal.ValueRW.Target = Target;
                    Goal.ValueRW.Active = (byte)(bActive ? 1 : 0);
                    Goal.ValueRW.Position = TargetPosition;
                    bool bHeroTarget = Target != Entity.Null && EntityManager.HasComponent<HeroCombatStamina>(Target);
                    Goal.ValueRW.StoppingDistanceMeters = Tuning.ValueRO.ApproachDistance(bHeroTarget);
                }
            }
            finally
            {
                Tokens.Dispose();
            }
        }
    }

    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation | WorldSystemFilterFlags.ClientSimulation)]
    [UpdateInGroup(typeof(PredictedSimulationSystemGroup))]
    [UpdateAfter(typeof(NavigationFlowSystem))]
    [UpdateBefore(typeof(CombatSimulationGroup))]
    public partial class EnemyMovementSystem : SystemBase
    {
        private EntityQuery Bodies;

        protected override void OnCreate()
        {
            RequireForUpdate<RunSimulationTime>();
            Bodies = GetEntityQuery(typeof(EnemyAgentTag), typeof(CombatTargetTag), typeof(CombatHealth), typeof(LocalTransform));
        }

        protected override void OnUpdate()
        {
            if (SystemAPI.GetSingleton<RunActivityState>().Paused != 0 ||
                SystemAPI.GetSingleton<RunActivityState>().Terminal != 0) return;
            float Delta = SystemAPI.GetSingleton<RunSimulationTime>().DeltaSeconds;
            if (Delta <= 0)
            {
                return;
            }
            NavigationFlowSystem Navigation = World.GetExistingSystemManaged<NavigationFlowSystem>();
            using NativeArray<Entity> Candidates = Bodies.ToEntityArray(Allocator.Temp);
            using var Crowd = new EnemyCrowd(EntityManager, Candidates);
            Crowd.Separate(Candidates, Navigation);
            ComponentLookup<CombatImpactState> Impacts = SystemAPI.GetComponentLookup<CombatImpactState>(true);
            ComponentLookup<EnemyCombatAttackState> Attacks = SystemAPI.GetComponentLookup<EnemyCombatAttackState>(true);
            ComponentLookup<EnemyCombatTuning> CombatTuning = SystemAPI.GetComponentLookup<EnemyCombatTuning>(true);
            foreach (var (Health, Transform, Steering, Tuning, Enemy) in
                SystemAPI.Query<RefRO<CombatHealth>, RefRO<LocalTransform>,
                    RefRO<NavigationSteering>, RefRO<EnemyAgentTuning>>().WithAll<EnemyAgentTag, Simulate>().WithEntityAccess())
            {
                if (Health.ValueRO.Dead != 0)
                {
                    continue;
                }
                if (Impacts.TryGetComponent(Enemy, out CombatImpactState Impact) &&
                    (Impact.PushRemaining > 0 || Impact.SkeletalFlight != 0))
                {
                    continue;
                }
                if (Attacks.TryGetComponent(Enemy, out EnemyCombatAttackState Attack) &&
                    (Attack.Phase == 1 || Attack.Phase == 3))
                {
                    continue;
                }
                float2 Position = Transform.ValueRO.Position.xz;
                float2 Direction = Steering.ValueRO.Direction;
                float Travel = Tuning.ValueRO.SpeedMetersPerSecond * Delta;
                if (CombatTuning.TryGetComponent(Enemy, out EnemyCombatTuning Combat))
                {
                    Entity Target = Steering.ValueRO.Target;
                    if (Target != Entity.Null && EntityManager.Exists(Target))
                    {
                        float2 Away = Position - EntityManager.GetComponentData<LocalTransform>(Target).Position.xz;
                        float Distance = math.length(Away);
                        bool bHeroTarget = EntityManager.HasComponent<HeroCombatStamina>(Target);
                        bool bMinimumRange = bHeroTarget || EntityManager.HasComponent<ChurchTag>(Target);
                        float Stop = Combat.ApproachDistance(bHeroTarget);
                        if (bMinimumRange && Distance < Combat.MinimumRange)
                        {
                            Direction = math.normalizesafe(Away, new float2(0, 1));
                            Travel = math.min(Travel, Combat.MinimumRange - Distance);
                        }
                        else if (Distance > Stop &&
                            Navigation.HasClearApproach(Position, Position - Away, Target))
                        {
                            Travel = math.min(Travel, Distance - Stop);
                        }
                    }
                }
                if (math.lengthsq(Direction) < 0.01f || Travel <= 0)
                {
                    continue;
                }
                float2 Destination = Crowd.ConstrainMovement(Enemy, Position, Position + Direction * Travel, Navigation);
                float BestScore = math.dot(Destination - Position, Direction);
                if (math.distance(Position, Destination) < Travel * 0.95f)
                {
                    float2 Side = new float2(-Direction.y, Direction.x);
                    for (int CandidateIndex = 0; CandidateIndex < 4; CandidateIndex++)
                    {
                        float SideSign = 1;
                        if (CandidateIndex % 2 != 0)
                        {
                            SideSign = -1;
                        }
                        float2 CandidateDirection = Side * SideSign;
                        if (CandidateIndex < 2)
                        {
                            CandidateDirection = math.normalizesafe(Direction + CandidateDirection);
                        }
                        float2 Candidate = Crowd.ConstrainMovement(Enemy, Position, Position + CandidateDirection * Travel, Navigation);
                        float Score = math.dot(Candidate - Position, Direction) + math.distance(Position, Candidate) * 0.1f;
                        if (Score > BestScore)
                        {
                            BestScore = Score;
                            Destination = Candidate;
                        }
                    }
                }
                Crowd.SetPosition(Enemy, Destination, Navigation);
            }
        }
    }
    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation | WorldSystemFilterFlags.ClientSimulation)]
    [UpdateInGroup(typeof(PredictedSimulationSystemGroup))]
    [UpdateAfter(typeof(EnemyMovementSystem))]
    [UpdateBefore(typeof(CombatSimulationGroup))]
    public partial class EnemyAttackIntentSystem : SystemBase
    {
        protected override void OnCreate()
        {
            RequireForUpdate<RunActivityState>();
        }

        protected override void OnUpdate()
        {
            RunActivityState Activity = SystemAPI.GetSingleton<RunActivityState>();
            if (Activity.Paused != 0 || Activity.Terminal != 0)
            {
                return;
            }
            ComponentLookup<CombatImpactState> Impacts = SystemAPI.GetComponentLookup<CombatImpactState>(true);
            foreach (var (Health, Position, Steering, Tuning, Attack, Intents, Enemy) in
                SystemAPI.Query<RefRO<CombatHealth>, RefRO<LocalTransform>, RefRO<NavigationSteering>,
                    RefRO<EnemyCombatTuning>, RefRW<EnemyCombatAttackState>, DynamicBuffer<EnemyAttackIntent>>()
                    .WithAll<EnemyAgentTag, Simulate>().WithEntityAccess())
            {
                Intents.Clear();
                if (Impacts.TryGetComponent(Enemy, out CombatImpactState Impact) && Impact.SkeletalFlight != 0)
                {
                    continue;
                }
                Entity Target = Steering.ValueRO.Target;
                if (Health.ValueRO.Dead != 0 || Attack.ValueRO.Phase != 0 || Target == Entity.Null || !EntityManager.Exists(Target))
                {
                    continue;
                }
                if (Tuning.ValueRO.Kind == EnemyCombatConfiguration.ShieldBearer || Tuning.ValueRO.Kind == EnemyCombatConfiguration.Catapult)
                {
                    Attack.ValueRW.Direction = math.normalizesafe(
                        EntityManager.GetComponentData<LocalTransform>(Target).Position.xz - Position.ValueRO.Position.xz, new float2(0, 1));
                }
                bool bHeroTarget = EntityManager.HasComponent<HeroCombatStamina>(Target);
                if (EntityManager.GetComponentData<CombatHealth>(Target).Dead == 0 &&
                    math.distance(Position.ValueRO.Position.xz, EntityManager.GetComponentData<LocalTransform>(Target).Position.xz) <=
                    Tuning.ValueRO.AttackStartDistance(bHeroTarget))
                {
                    Intents.Add(new EnemyAttackIntent { Target = Target });
                }
            }
        }
    }

}
