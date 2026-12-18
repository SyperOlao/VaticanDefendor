using System;
using Unity.Core;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEditor;
using VaticanDefendor.Agents;
using VaticanDefendor.Combat;
using VaticanDefendor.Construction;
using VaticanDefendor.Navigation;
using VaticanDefendor.Session;

namespace VaticanDefendor.Editor
{
    public static class EnemyNavigationVerification
    {
        [MenuItem("VaticanDefendor/Gameplay/Verify Enemy Siege")]
        public static string Run()
        {
            VerifyStaticRaster();
            VerifyObstacleOwners();
            foreach (WorldFlags Flags in new[] { WorldFlags.GameServer })
            {
                Verify(Flags, "Open", false, false, false, false);
                Verify(Flags, "Full wall", true, false, false, false);
                Verify(Flags, "Wall opening", true, true, false, false);
                Verify(Flags, "Enclosed church", false, false, true, false);
                Verify(Flags, "Construction during rebuild", true, false, false, true);
                VerifySelectedTarget(Flags, false);
                VerifySelectedTarget(Flags, true);
            }
            VerifyClientRouteAndConfirmation();
            VerifyHeroAttackReach(0, 3.65f);
            VerifyHeroAttackReach(1, 3.35f);
            VerifyHeroAttackReach(2, 9.45f);
            foreach (WorldFlags Flags in new[] { WorldFlags.GameServer, WorldFlags.GameClient })
            {
                VerifyCrowd(Flags);
                VerifyForcedMovement(Flags, false);
                VerifyForcedMovement(Flags, true);
                VerifyCoveredTarget(Flags);
                VerifyUnreachableHero(Flags);
                VerifyArcherStructureRange(Flags);
            }
            return "Enemy AI passed: hero attack reach, siege, target routing, crowd separation/avoidance, swept dash/knockback, cover, unreachable hero fallback and client prediction without authority.";
        }

        private static void VerifyStaticRaster()
        {
            float2[] Positions = { new float2(0, 0), new float2(1.2f, 0), new float2(1.2f, 1.2f) };
            int[] ExpectedCounts = { 1, 2, 4 };
            for (int Case = 0; Case < Positions.Length; Case++)
            {
                using var World = new World("Static obstacle coverage verification");
                World.EntityManager.CreateEntity(typeof(RunSimulationTime));
                NavigationFlowSystem Navigation = World.GetOrCreateSystemManaged<NavigationFlowSystem>();
                Navigation.Initialize(new NavigationGridConfig
                {
                    Width = 15, Height = 15, CellSizeMeters = 2.4f, FlowCellsPerTick = 64,
                    GoalRefreshSeconds = 0.5f, GoalMoveThresholdMeters = 1.2f, MaximumDynamicObstacles = 128
                }, new[] { new float3(Positions[Case], 0.82868874f) });
                int Blocked = 0;
                for (int Horizontal = -7; Horizontal <= 7; Horizontal++)
                {
                    for (int Vertical = -7; Vertical <= 7; Vertical++)
                    {
                        if (!Navigation.IsStaticWalkable(new float2(Horizontal * 2.4f, Vertical * 2.4f)))
                        {
                            Blocked++;
                        }
                    }
                }
                Require(Blocked == ExpectedCounts[Case], "Static circle lost its occupied cells after a subcell offset.");
            }
        }

        private static void VerifyObstacleOwners()
        {
            using var World = new World("Navigation obstacle owners verification", WorldFlags.GameServer);
            EntityManager Entities = World.EntityManager;
            NavigationFlowSystem Navigation = Initialize(World);
            Entity First = Entities.CreateEntity();
            Entity Second = Entities.CreateEntity();
            using EntityQuery Configuration = Entities.CreateEntityQuery(typeof(NavigationGridConfig));
            Entity Settings = Configuration.GetSingletonEntity();
            Entities.GetBuffer<NavigationObstacleRequest>(Settings).Add(new NavigationObstacleRequest
            {
                StableId = 1, Owner = First, RadiusMeters = 0.4f, BoxHalfWidthMeters = 0.4f
            });
            Entities.GetBuffer<NavigationObstacleRequest>(Settings).Add(new NavigationObstacleRequest
            {
                StableId = 2, Owner = Second, RadiusMeters = 0.4f, BoxHalfWidthMeters = 0.4f
            });
            Navigation.Update();
            Require(!Navigation.IsWalkableIgnoring(float2.zero, First), "Ignoring one owner removed another obstacle in the same cell.");
            Entities.GetBuffer<NavigationObstacleRequest>(Settings).Add(new NavigationObstacleRequest { StableId = 2, Remove = 1 });
            Navigation.Update();
            Require(Navigation.IsWalkableIgnoring(float2.zero, First), "Removing an overlapping obstacle left stale ownership.");
            Require(!Navigation.IsWalkableIgnoring(float2.zero, Second), "The remaining obstacle was ignored with the wrong owner.");
            Entities.GetBuffer<NavigationObstacleRequest>(Settings).Add(new NavigationObstacleRequest
            {
                StableId = 3, RadiusMeters = 0.4f
            });
            Navigation.Update();
            Require(!Navigation.IsWalkableIgnoring(float2.zero, First), "An unowned natural obstacle disappeared behind an ignored building.");
        }

        private static Entity CreateStructure(EntityManager Entities, int Identifier, StructureKind Kind, float2 Position, float Health)
        {
            Entity Structure = Entities.CreateEntity(typeof(StructureInstance), typeof(CombatHealth),
                typeof(StructureCombatState), typeof(LocalTransform));
            float HalfExtent = 0.8f;
            if (Kind == StructureKind.Church)
            {
                HalfExtent = 1.5f;
                Entities.AddComponent<ChurchTag>(Structure);
            }
            Entities.SetComponentData(Structure, new StructureInstance
            {
                StructureId = Identifier, Kind = Kind, HalfExtent = HalfExtent, Level = 1
            });
            Entities.SetComponentData(Structure, new StructureCombatState { Level = 1 });
            Entities.SetComponentData(Structure, new CombatHealth { Current = Health, Maximum = Health });
            Entities.SetComponentData(Structure, LocalTransform.FromPosition(new float3(Position.x, 0, Position.y)));
            return Structure;
        }

        private static Entity CreateEnemy(EntityManager Entities, float2 Position)
        {
            Entity Enemy = Entities.CreateEntity(typeof(EnemyAgentTag), typeof(CombatTargetTag), typeof(CombatHealth),
                typeof(EnemyCombatAttackState), typeof(EnemyCombatTuning), typeof(EnemyAgentTuning),
                typeof(NavigationGoal), typeof(NavigationSteering), typeof(LocalTransform), typeof(Simulate));
            Entities.AddBuffer<EnemyAttackIntent>(Enemy);
            Entities.SetComponentData(Enemy, LocalTransform.FromPosition(new float3(Position.x, 0, Position.y)));
            Entities.SetComponentData(Enemy, new CombatHealth { Current = 45, Maximum = 45 });
            Entities.SetComponentData(Enemy, new EnemyCombatTuning
            {
                AttackRadiusMeters = 3.2f, Damage = 7, WindupSeconds = 0.7f, RecoverySeconds = 1.3f
            });
            Entities.SetComponentData(Enemy, new EnemyAgentTuning { SpeedMetersPerSecond = 2.55f });
            if ((Entities.WorldUnmanaged.Flags & WorldFlags.GameClient) == WorldFlags.GameClient)
            {
                using EntityQuery Churches = Entities.CreateEntityQuery(typeof(ChurchTag), typeof(LocalTransform));
                if (!Churches.IsEmptyIgnoreFilter)
                {
                    Entity Church = Churches.GetSingletonEntity();
                    Entities.SetComponentData(Enemy, new NavigationGoal
                    {
                        Active = 1, Target = Church,
                        Position = Entities.GetComponentData<LocalTransform>(Church).Position.xz,
                        StoppingDistanceMeters = 3.65f
                    });
                }
            }
            return Enemy;
        }

        private static NavigationFlowSystem Initialize(World World, float3[] StaticObstacles = null)
        {
            EntityManager Entities = World.EntityManager;
            Entity Clock = Entities.CreateEntity(typeof(RunSimulationTime), typeof(RunActivityState));
            Entities.SetComponentData(Clock, new RunActivityState { Started = 1 });
            Entities.CreateEntity(typeof(CombatRunState));
            Entity Concurrency = Entities.CreateEntity(typeof(EnemyCombatConcurrency));
            Entities.SetComponentData(Concurrency, new EnemyCombatConcurrency { MaximumSimultaneousWindups = 1 });
            Entity Construction = Entities.CreateEntity(typeof(ConstructionRunState));
            Entities.AddBuffer<OccupiedStructure>(Construction);
            NavigationFlowSystem Navigation = World.GetOrCreateSystemManaged<NavigationFlowSystem>();
            Navigation.Initialize(new NavigationGridConfig
            {
                Width = 15, Height = 15, CellSizeMeters = 2.4f, FlowCellsPerTick = 64,
                GoalRefreshSeconds = 0.5f, GoalMoveThresholdMeters = 1.2f, MaximumDynamicObstacles = 128
            }, StaticObstacles ?? Array.Empty<float3>());
            return Navigation;
        }

        private static void Tick(World World, int TickNumber, bool bChooseTarget)
        {
            World.SetTime(new TimeData(TickNumber / 60.0, 1f / 60));
            EntityManager Entities = World.EntityManager;
            using (EntityQuery Clock = Entities.CreateEntityQuery(typeof(RunSimulationTime)))
            {
                Clock.SetSingleton(new RunSimulationTime { DeltaSeconds = 1f / 60, ElapsedSeconds = TickNumber / 60.0 });
            }
            World.GetOrCreateSystemManaged<StructureNavigationSystem>().Update();
            if (bChooseTarget)
            {
                World.GetOrCreateSystemManaged<EnemyDecisionSystem>().Update();
            }
            World.GetOrCreateSystemManaged<NavigationFlowSystem>().Update();
            World.GetOrCreateSystemManaged<EnemyMovementSystem>().Update();
            World.GetOrCreateSystemManaged<EnemyAttackIntentSystem>().Update();
            World.GetOrCreateSystemManaged<EnemyCombatResolutionSystem>().Update();
            World.GetOrCreateSystemManaged<StructureDestructionSystem>().Update();
        }

        private static void CreateWallRow(EntityManager Entities, bool bOpening)
        {
            for (int Horizontal = -7; Horizontal <= 7; Horizontal++)
            {
                if (bOpening && math.abs(Horizontal) <= 1)
                {
                    continue;
                }
                CreateStructure(Entities, Horizontal + 8, StructureKind.Wall, new float2(Horizontal * 2.4f, 0), 160);
            }
        }

        private static void Verify(WorldFlags Flags, string Name, bool bWall, bool bOpening, bool bEnclosure, bool bDelayed)
        {
            using var World = new World("Siege verification " + Name, Flags);
            EntityManager Entities = World.EntityManager;
            NavigationFlowSystem Navigation = Initialize(World);
            Entity Church = CreateStructure(Entities, 1000, StructureKind.Church, new float2(0, -3), 600);
            Entity Enemy = CreateEnemy(Entities, new float2(0, 16.8f));
            Entities.SetComponentData(Enemy, new NavigationGoal
            {
                Active = 1, Target = Church, Position = new float2(0, -3),
                StoppingDistanceMeters = 3.65f
            });
            if (bWall && !bDelayed)
            {
                CreateWallRow(Entities, bOpening);
            }
            if (bEnclosure)
            {
                int Identifier = 1;
                for (int Horizontal = -3; Horizontal <= 3; Horizontal++)
                {
                    for (int Vertical = -4; Vertical <= 2; Vertical++)
                    {
                        if (math.abs(Horizontal) == 3 || Vertical == -4 || Vertical == 2)
                        {
                            CreateStructure(Entities, Identifier++, StructureKind.Wall,
                                new float2(Horizontal * 2.4f, Vertical * 2.4f), 160);
                        }
                    }
                }
            }
            int InitialWalls = 0;
            using (EntityQuery Structures = Entities.CreateEntityQuery(typeof(StructureInstance)))
            {
                InitialWalls = Structures.CalculateEntityCount() - 1;
            }
            bool bChurchDamaged = false;
            for (int TickNumber = 0; TickNumber < 36000; TickNumber++)
            {
                if (bDelayed && TickNumber == 1)
                {
                    CreateWallRow(Entities, false);
                    InitialWalls = 15;
                }
                Tick(World, TickNumber, false);
                float2 Position = Entities.GetComponentData<LocalTransform>(Enemy).Position.xz;
                Require(Navigation.IsWalkable(Position), Name + ": enemy entered an occupied cell.");
                if (Entities.GetComponentData<CombatHealth>(Church).Current < 600)
                {
                    bChurchDamaged = true;
                    break;
                }
            }
            Require(bChurchDamaged, Name + ": enemy never damaged the church after breaching.");
            if (InitialWalls > 0)
            {
                using EntityQuery Structures = Entities.CreateEntityQuery(typeof(StructureInstance));
                if (bOpening)
                {
                    Require(Structures.CalculateEntityCount() - 1 == InitialWalls, Name + ": enemy attacked walls instead of using the opening.");
                }
                else
                {
                    Require(Structures.CalculateEntityCount() - 1 < InitialWalls, Name + ": no wall was destroyed.");
                }
            }
        }

        private static void VerifySelectedTarget(WorldFlags Flags, bool bBarrier)
        {
            using var World = new World("Selected target route verification", Flags);
            EntityManager Entities = World.EntityManager;
            Initialize(World);
            CreateStructure(Entities, 1000, StructureKind.Church, new float2(0, -3), 600);
            Entity Factory = CreateStructure(Entities, 1001, StructureKind.Sawmill, new float2(12, 12), 150);
            Entity Enemy = CreateEnemy(Entities, new float2(-14.4f, 12));
            Entities.SetComponentData(Enemy, new NavigationGoal
            {
                Active = 1, Target = Factory, Position = new float2(12, 12), StoppingDistanceMeters = 3.7f
            });
            using (EntityQuery Goal = Entities.CreateEntityQuery(typeof(NavigationGoalRequest)))
            {
                Goal.SetSingleton(new NavigationGoalRequest { Active = 1, Position = new float2(0, -3) });
            }
            if (bBarrier)
            {
                for (int Vertical = -7; Vertical <= 7; Vertical++)
                {
                    CreateStructure(Entities, Vertical + 8, StructureKind.Wall, new float2(0, Vertical * 2.4f), 160);
                }
            }
            for (int TickNumber = 0; TickNumber < 7200; TickNumber++)
            {
                Tick(World, TickNumber, false);
                if (Entities.GetComponentData<CombatHealth>(Factory).Current < 150)
                {
                    return;
                }
            }
            Require(false, "Route to selected factory followed the church field instead.");
        }

        private static void VerifyClientRouteAndConfirmation()
        {
            using var Client = new World("Client routing and confirmed obstacles", WorldFlags.GameClient);
            EntityManager Entities = Client.EntityManager;
            NavigationFlowSystem Navigation = Initialize(Client);
            Entity Church = CreateStructure(Entities, 1000, StructureKind.Church, new float2(0, -3), 600);
            Entity Enemy = CreateEnemy(Entities, new float2(0, 16.8f));
            Entity Unready = CreateStructure(Entities, 0, StructureKind.Wall, new float2(0, 12), 100);
            Client.GetOrCreateSystemManaged<StructureNavigationSystem>().Update();
            Navigation.Update();
            Require(Navigation.DynamicObstacleCount == 1,
                "A ghost without a stable snapshot ID entered the navigation cache.");
            Entities.DestroyEntity(Unready);
            float InitialDistance = math.distance(new float2(0, 16.8f), new float2(0, -3));
            for (int Step = 0; Step < 900; Step++)
            {
                Client.SetTime(new TimeData(Step / 60.0, 1f / 60));
                using EntityQuery Clock = Entities.CreateEntityQuery(typeof(RunSimulationTime));
                Clock.SetSingleton(new RunSimulationTime { DeltaSeconds = 1f / 60, ElapsedSeconds = Step / 60.0 });
                Client.GetOrCreateSystemManaged<StructureNavigationSystem>().Update();
                Client.GetOrCreateSystemManaged<EnemyDecisionSystem>().Update();
                Navigation.Update();
                Client.GetOrCreateSystemManaged<EnemyMovementSystem>().Update();
                Client.GetOrCreateSystemManaged<EnemyAttackIntentSystem>().Update();
                Client.GetOrCreateSystemManaged<EnemyCombatResolutionSystem>().Update();
            }
            Require(math.distance(Entities.GetComponentData<LocalTransform>(Enemy).Position.xz, new float2(0, -3)) < InitialDistance - 1 &&
                Entities.GetComponentData<CombatHealth>(Church).Current == 600,
                "Client path prediction failed or locally confirmed siege damage.");
            // A despawn received from authority must invalidate the derived cache.
            Entities.DestroyEntity(Church);
            Client.GetOrCreateSystemManaged<StructureNavigationSystem>().Update();
            Navigation.Update();
            Require(Navigation.DynamicObstacleCount == 0,
                "Confirmed structure removal left a client obstacle behind.");
        }

        private static void VerifyCrowd(WorldFlags Flags)
        {
            using var World = new World("Enemy crowd verification", Flags);
            EntityManager Entities = World.EntityManager;
            Initialize(World);
            Entity Church = CreateStructure(Entities, 1000, StructureKind.Church, new float2(12, 0), 10000);
            Entity[] Enemies = new Entity[12];
            for (int EnemyIndex = 0; EnemyIndex < Enemies.Length; EnemyIndex++)
            {
                Enemies[EnemyIndex] = CreateEnemy(Entities, new float2(-12 + EnemyIndex % 3 * 1.3f, -2 + EnemyIndex / 3 * 1.3f));
            }
            for (int TickNumber = 0; TickNumber < 900; TickNumber++)
            {
                Tick(World, TickNumber, true);
                for (int FirstIndex = 0; FirstIndex < Enemies.Length; FirstIndex++)
                {
                    float2 FirstPosition = Entities.GetComponentData<LocalTransform>(Enemies[FirstIndex]).Position.xz;
                    for (int SecondIndex = FirstIndex + 1; SecondIndex < Enemies.Length; SecondIndex++)
                    {
                        Require(math.distance(FirstPosition, Entities.GetComponentData<LocalTransform>(Enemies[SecondIndex]).Position.xz) >=
                            EnemyCrowd.BodyDiameterMeters - 0.001f, "Living enemies overlapped during approach or attack.");
                    }
                }
            }
            Require(math.distance(Entities.GetComponentData<LocalTransform>(Enemies[11]).Position.xz, new float2(12, 0)) < 7,
                "The rear of the crowd failed to advance around the front line.");
            if (Flags == WorldFlags.GameServer)
            {
                Require(Entities.GetComponentData<CombatHealth>(Church).Current < 10000, "The crowd reached the church but never attacked.");
            }
            else
            {
                Require(Entities.GetComponentData<CombatHealth>(Church).Current == 10000, "Client crowd prediction applied damage.");
            }
            Entity First = Enemies[0];
            Entity Second = Enemies[1];
            Entities.SetComponentData(First, LocalTransform.FromPosition(new float3(-12, 0, -12)));
            Entities.SetComponentData(Second, LocalTransform.FromPosition(new float3(-12, 0, -12)));
            Entities.SetComponentEnabled<Simulate>(Second, false);
            World.GetOrCreateSystemManaged<EnemyMovementSystem>().Update();
            Require(math.distance(Entities.GetComponentData<LocalTransform>(First).Position, Entities.GetComponentData<LocalTransform>(Second).Position) >=
                EnemyCrowd.BodyDiameterMeters - 0.001f, "Coincident enemies were not separated.");
            Require(math.all(Entities.GetComponentData<LocalTransform>(Second).Position == new float3(-12, 0, -12)),
                "Crowd resolution moved a ghost outside the current prediction tick.");
        }

        private static void VerifyForcedMovement(WorldFlags Flags, bool bDash)
        {
            using var World = new World("Enemy forced movement verification", Flags);
            EntityManager Entities = World.EntityManager;
            Initialize(World);
            Entity Enemy = CreateEnemy(Entities, new float2(-4, 0));
            Entity Blocker = CreateEnemy(Entities, new float2(-2, 0));
            Entities.SetComponentEnabled<Simulate>(Blocker, false);
            if (bDash)
            {
                EnemyCombatTuning Tuning = Entities.GetComponentData<EnemyCombatTuning>(Enemy);
                Tuning.Kind = 2;
                Tuning.DashDistance = 6;
                Tuning.DashDuration = 0.45f;
                Entities.SetComponentData(Enemy, Tuning);
                Entities.SetComponentData(Enemy, new EnemyCombatAttackState { Phase = 3, Remaining = 0.45f, Direction = new float2(1, 0) });
            }
            else
            {
                Entity Feel = Entities.CreateEntity();
                Entities.AddComponentObject(Feel, new CombatFeelSettings { Configuration = new CombatFeelConfiguration() });
                Entities.AddComponentData(Enemy, new CombatImpactState { Velocity = new float2(30, 0), PushRemaining = 0.45f, PushDuration = 0.45f });
            }
            for (int TickNumber = 0; TickNumber < 25; TickNumber++)
            {
                float Delta = 1f / 600;
                if (TickNumber == 0)
                {
                    Delta = 0.4f;
                }
                World.SetTime(new TimeData(TickNumber / 60.0, Delta));
                using EntityQuery Clock = Entities.CreateEntityQuery(typeof(RunSimulationTime));
                Clock.SetSingleton(new RunSimulationTime { DeltaSeconds = Delta, ElapsedSeconds = TickNumber / 60.0 });
                if (bDash)
                {
                    World.GetOrCreateSystemManaged<EnemyCombatResolutionSystem>().Update();
                }
                else
                {
                    World.GetOrCreateSystemManaged<CombatImpactSystem>().Update();
                }
                Require(Entities.GetComponentData<LocalTransform>(Enemy).Position.x <= -3 + 0.001f,
                    "Dash or knockback crossed another living enemy.");
            }
            CombatHealth Health = Entities.GetComponentData<CombatHealth>(Blocker);
            Health.Dead = 1;
            Entities.SetComponentData(Blocker, Health);
            using EntityQuery Bodies = Entities.CreateEntityQuery(typeof(CombatTargetTag), typeof(CombatHealth), typeof(LocalTransform));
            using var Candidates = Bodies.ToEntityArray(Unity.Collections.Allocator.Temp);
            using var Crowd = new EnemyCrowd(Entities, Candidates);
            Require(Crowd.ConstrainMovement(Enemy, new float2(-4, 0), new float2(0, 0), World.GetExistingSystemManaged<NavigationFlowSystem>()).x == 0,
                "A dead enemy still blocked movement.");
        }

        private static void VerifyHeroAttackReach(int Kind, float InitialDistance)
        {
            using var World = new World("Hero attack reach verification", WorldFlags.GameServer);
            EntityManager Entities = World.EntityManager;
            Initialize(World);
            Entity Hero = Entities.CreateEntity(typeof(CombatHealth), typeof(HeroCombatStamina), typeof(LocalTransform));
            Entities.SetComponentData(Hero, new CombatHealth { Current = 100, Maximum = 100 });
            Entities.SetComponentData(Hero, LocalTransform.Identity);
            Entity Enemy = CreateEnemy(Entities, new float2(0, InitialDistance));
            EnemyCombatTuning Tuning = Entities.GetComponentData<EnemyCombatTuning>(Enemy);
            Tuning.Kind = Kind;
            if (Kind == 1)
            {
                Tuning.AttackRadiusMeters = 2.9f;
            }
            if (Kind == 2)
            {
                Tuning.AttackRadiusMeters = 9;
                Tuning.DashDistance = 6;
                Tuning.DashDuration = 0.45f;
                Tuning.ThrustLength = 2.5f;
            }
            Entities.SetComponentData(Enemy, Tuning);

            for (int TickNumber = 0; TickNumber < 180; TickNumber++)
            {
                Tick(World, TickNumber, true);
                EnemyCombatAttackState Attack = Entities.GetComponentData<EnemyCombatAttackState>(Enemy);
                if (Attack.Sequence == 1 && Attack.Phase == 1)
                {
                    Require(math.length(Attack.Origin) <= Tuning.AttackStartDistance(true),
                        $"Enemy kind {Kind} started an attack beyond its reach.");
                }
                if (Entities.GetComponentData<CombatHealth>(Hero).Current < 100)
                {
                    return;
                }
            }

            throw new InvalidOperationException($"Enemy kind {Kind} did not hit the stationary hero after approaching.");
        }

        private static void VerifyCoveredTarget(WorldFlags Flags)
        {
            using var World = new World("Covered target verification", Flags);
            EntityManager Entities = World.EntityManager;
            Initialize(World, new[] { new float3(0, 0, 0.1f) });
            Entity Hero = Entities.CreateEntity(typeof(CombatHealth), typeof(HeroCombatStamina), typeof(LocalTransform));
            Entities.SetComponentData(Hero, new CombatHealth { Current = 1000, Maximum = 1000 });
            Entities.SetComponentData(Hero, LocalTransform.FromPosition(new float3(2.4f, 0, 0)));
            Entity Enemy = CreateEnemy(Entities, new float2(-2.4f, 0));
            float Stop = Entities.GetComponentData<EnemyCombatTuning>(Enemy).ApproachDistance(true);
            Entities.SetComponentData(Enemy, new NavigationGoal { Active = 1, Target = Hero, Position = new float2(2.4f, 0), StoppingDistanceMeters = Stop });
            for (int TickNumber = 0; TickNumber < 600; TickNumber++)
            {
                Tick(World, TickNumber, false);
            }
            NavigationFlowSystem Navigation = World.GetExistingSystemManaged<NavigationFlowSystem>();
            Require(CombatDamage.HasLineOfSight(Navigation, Entities.GetComponentData<LocalTransform>(Enemy).Position.xz, new float2(2.4f, 0), Hero),
                "An enemy stopped within attack distance on the wrong side of cover.");
            if (Flags == WorldFlags.GameServer)
            {
                Require(Entities.GetComponentData<CombatHealth>(Hero).Current < 1000, "An enemy failed to attack after navigating around cover.");
            }
        }

        private static void VerifyUnreachableHero(WorldFlags Flags)
        {
            using var World = new World("Unreachable hero verification", Flags);
            EntityManager Entities = World.EntityManager;
            float3[] Barrier = new float3[15];
            for (int BarrierIndex = 0; BarrierIndex < Barrier.Length; BarrierIndex++)
            {
                Barrier[BarrierIndex] = new float3(0, (BarrierIndex - 7) * 2.4f, 0.1f);
            }
            Initialize(World, Barrier);
            Entity Church = CreateStructure(Entities, 1000, StructureKind.Church, new float2(-7.2f, -7.2f), 600);
            Entity Hero = Entities.CreateEntity(typeof(CombatHealth), typeof(HeroCombatStamina), typeof(LocalTransform));
            Entities.SetComponentData(Hero, new CombatHealth { Current = 1000, Maximum = 1000 });
            Entities.SetComponentData(Hero, LocalTransform.FromPosition(new float3(2.4f, 0, 7.2f)));
            Entity Enemy = CreateEnemy(Entities, new float2(-2.4f, 7.2f));
            Entities.SetComponentData(Enemy, new NavigationGoal
            {
                Active = 1, Target = Hero, Position = new float2(2.4f, 7.2f),
                StoppingDistanceMeters = 3.65f
            });
            for (int TickNumber = 0; TickNumber < 900; TickNumber++)
            {
                Tick(World, TickNumber, true);
            }
            Require(math.distance(Entities.GetComponentData<LocalTransform>(Enemy).Position.xz, new float2(-7.2f, -7.2f)) < 4,
                "An unreachable nearby hero prevented movement to the reachable church.");
            if (Flags == WorldFlags.GameServer)
            {
                Require(Entities.GetComponentData<CombatHealth>(Church).Current < 600, "Fallback navigation did not resume attacks on the church.");
            }
        }

        private static void VerifyArcherStructureRange(WorldFlags Flags)
        {
            using var World = new World("Archer structure range verification", Flags);
            EntityManager Entities = World.EntityManager;
            Initialize(World);
            Entity Structure = CreateStructure(Entities, 1000, StructureKind.Sawmill, float2.zero, 600);
            Entity Archer = CreateEnemy(Entities, new float2(2.4f, 0));
            EnemyCombatTuning Tuning = Entities.GetComponentData<EnemyCombatTuning>(Archer);
            Tuning.Kind = 3;
            Tuning.MinimumRange = 4;
            Tuning.AttackRadiusMeters = 13;
            Entities.SetComponentData(Archer, Tuning);
            Entities.SetComponentData(Archer, new NavigationGoal { Active = 1, Target = Structure, Position = float2.zero, StoppingDistanceMeters = 13.45f });
            Tick(World, 1, false);
            Require(math.all(Entities.GetComponentData<LocalTransform>(Archer).Position.xz == new float2(2.4f, 0)),
                "An archer retreated from a structure despite having a valid attack at its current range.");
        }

        private static void Require(bool bCondition, string Message)
        {
            if (!bCondition)
            {
                throw new InvalidOperationException(Message);
            }
        }
    }
}
