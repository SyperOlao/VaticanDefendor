using System;
using Unity.Core;
using Unity.Entities;
using Unity.Mathematics;
using Unity.NetCode;
using Unity.Transforms;
using UnityEditor;
using UnityEngine;
using VaticanDefendor.Combat;
using VaticanDefendor.Construction;
using VaticanDefendor.Content;
using VaticanDefendor.Gameplay;
using VaticanDefendor.Movement;
using VaticanDefendor.Navigation;
using VaticanDefendor.Production;
using VaticanDefendor.RunEconomy;
using VaticanDefendor.RunRules;
using VaticanDefendor.Session;
using VaticanDefendor.Waves;

namespace VaticanDefendor.Editor
{
    public static class GameplayVerification
    {
        [MenuItem("VaticanDefendor/Gameplay/Verify Shared Gameplay")]
        public static string Run()
        {
            ContentRelease Release = Resources.Load<ContentSelection>("NetworkContent").Release;
            ContentReleaseHash.Validate(Release);
            var SavedAttack = new VaticanDefendor.Server.CheckpointActor
            {
                CombatTuning = new EnemyCombatTuning { Damage = 17, AttackRadiusMeters = 2, WindupSeconds = 0.4f, RecoverySeconds = 0.8f }
            };
            var RestoredAttack = JsonUtility.FromJson<VaticanDefendor.Server.CheckpointActor>(JsonUtility.ToJson(SavedAttack));
            Require(RestoredAttack.CombatTuning.Damage == 17, "Checkpoint serialization discarded enemy combat tuning.");
            using var World = new World("Gameplay verification", WorldFlags.GameServer);
            EntityManager Entities = World.EntityManager;
            World.SetTime(new TimeData(1, 0.1f));
            Entity Clock = RunSimulationSession.Create(Entities, Guid.NewGuid().ToString());
            Entities.SetComponentData(Clock, new RunSimulationTime { DeltaSeconds = 0.1f, ElapsedSeconds = 1 });
            CombatSession.CreateRun(Entities, new CombatRunTuning
            {
                Damage = 18, IntervalSeconds = 0.5f, RangeMeters = 2.5f,
                HeroMaximumHealth = 100, MaximumStamina = 100, StaminaRecoveryPerSecond = 10,
                TargetMaximumHealth = 100, TargetSpawnForwardMeters = 3
            });
            Entity EconomyEntity = RunEconomySession.Create(Entities, 100, 2, 10);
            Entity Construction = ConstructionSession.Create(Entities, new ConstructionRunRules
            {
                GridWidth = 31, GridHeight = 31, CellSizeMeters = 1.2f,
                MaximumWallCells = 64, MinimumCommandIntervalSeconds = 0.05f, HeroClearanceMeters = 0.5f
            }, new[] { new ConstructionDefinitionRuntime { StableId = "initial", WoodPrice = 1, HalfExtentMeters = 0.5f } });
            NavigationFlowSystem Navigation = World.GetOrCreateSystemManaged<NavigationFlowSystem>();
            Navigation.Initialize(new NavigationGridConfig
            {
                Width = 31, Height = 31, CellSizeMeters = 1.2f, FlowCellsPerTick = 1024,
                GoalRefreshSeconds = 0.1f, GoalMoveThresholdMeters = 0.5f, MaximumDynamicObstacles = 100
            }, Array.Empty<float3>());
            SharedGameplayInitialization.Initialize(World, Release, true);
            SharedGameplayInitialization.SetWeapons(Entities, JsonUtility.FromJson<WeaponInventory>(Resources.Load<TextAsset>("DevelopmentWeapons").text));
            Entity Hero = Entities.CreateEntity(typeof(LocalTransform), typeof(CombatHealth), typeof(HeroCombatStamina),
                typeof(HeroActionState), typeof(HeroMoveInput), typeof(HeroMovementTuning), typeof(Simulate));
            Entities.AddBuffer<EquippedWeapon>(Hero);
            Entities.SetComponentData(Hero, LocalTransform.FromPosition(new float3(-5, 0, 0)));
            Entities.SetComponentData(Hero, new HeroMovementTuning { WalkSpeedMetersPerSecond = 4, RunSpeedMetersPerSecond = 6 });
            CombatSession.InitializeHero(Entities, Hero, Get<CombatRunTuning>(Entities));
            RunEconomyState Economy = Entities.GetComponentData<RunEconomyState>(EconomyEntity);
            ResourceAmounts Before = Economy.Resources;
            Require(!RunEconomySession.TrySpend(ref Economy, new ResourceAmounts(1, 100000, 0)) && Economy.Resources.Wood == Before.Wood,
                "A failed multi-resource transaction consumed a partial price.");
            Entity Church = Entities.CreateEntity(typeof(ChurchTag), typeof(ChurchRunState), typeof(StructureInstance),
                typeof(CombatHealth), typeof(LocalTransform), typeof(StructureCombatState));
            Entities.AddBuffer<ResourcePickup>(Church);
            Entities.SetComponentData(Church, new StructureInstance { StructureId = int.MaxValue - 1, Kind = StructureKind.Church, HalfExtent = 1.5f, Level = 1 });
            Entities.SetComponentData(Church, new CombatHealth { Current = 500, Maximum = 500 });
            Entities.SetComponentData(Church, LocalTransform.Identity);
            Entity Node = Entities.CreateEntity(typeof(ResourceNode), typeof(StructureInstance), typeof(LocalTransform));
            Entities.SetComponentData(Node, new ResourceNode { Kind = ResourceKind.Wood, Remaining = 20, Capacity = 20, WaveNumber = 1 });
            Entities.SetComponentData(Node, new StructureInstance { StructureId = 100, Kind = StructureKind.ResourceDeposit });
            Entities.SetComponentData(Node, LocalTransform.FromPosition(new float3(-6, 0, 0)));
            HeroMoveInput Input = default;
            Entities.SetComponentData(Hero, Input);
            CombatResolutionSystem Combat = World.GetOrCreateSystemManaged<CombatResolutionSystem>();
            GatheringSystem Gathering = World.GetOrCreateSystemManaged<GatheringSystem>();
            Combat.Update();
            Entities.AddComponent<Simulate>(Node);
            Entities.SetComponentEnabled<Simulate>(Node, false);
            for (int Step = 0; Step < 10; Step++)
            {
                Gathering.Update();
            }
            Require(Get<RunEconomyState>(Entities).Wood == Before.Wood &&
                Entities.GetComponentData<ResourceNode>(Node).Remaining == 20 &&
                Entities.GetComponentData<HeroActionState>(Hero).GatheringProgress == 0,
                "Gathering changed a deposit outside the current prediction tick.");
            Entities.SetComponentEnabled<Simulate>(Node, true);
            Gathering.Update();
            HeroActionState Turning = Entities.GetComponentData<HeroActionState>(Hero);
            Require(Turning.GatheringTarget == 100 && Turning.Gathering == 0 && Turning.GatheringProgress == 0 &&
                Turning.Facing.x < 0 && Turning.Facing.y > 0,
                "The hero must turn toward the deposit before starting automatic gathering.");
            for (int Step = 0; Step < 8; Step++)
            {
                Combat.Update();
                Gathering.Update();
            }
            HeroActionState GatheringAction = Entities.GetComponentData<HeroActionState>(Hero);
            Require(GatheringAction.Gathering != 0 && math.distancesq(GatheringAction.Facing, new float2(-1, 0)) < 0.0001f,
                "Automatic gathering did not start while the hero was facing the deposit.");
            Economy = Entities.GetComponentData<RunEconomyState>(EconomyEntity);
            long Dropped = 0;
            foreach (ResourcePickup Pickup in Entities.GetBuffer<ResourcePickup>(Church)) Dropped += Pickup.Amount;
            Require(Economy.Wood == Before.Wood && Dropped == Release.GetGameplay().GatheringAmount &&
                Entities.GetComponentData<ResourceNode>(Node).Remaining == 20 - Release.GetGameplay().GatheringAmount,
                "Gathering must debit the deposit and create pickups without immediate bank credit.");
            ResourcePickupSystem PickupSystem = World.GetOrCreateSystemManaged<ResourcePickupSystem>();
            for (int Step = 0; Step < 100; Step++) PickupSystem.Update();
            Require(Get<RunEconomyState>(Entities).Wood == Before.Wood + Dropped &&
                Entities.GetBuffer<ResourcePickup>(Church).Length == 0,
                "Server pickup collection did not credit the finite drop exactly once.");
            for (int Step = 0; Step < 10; Step++) PickupSystem.Update();
            Require(Get<RunEconomyState>(Entities).Wood == Before.Wood + Dropped,
                "Repeated collection credited the same drop twice.");
            Input.Direction = new float2(1, 0);
            Entities.SetComponentData(Hero, Input);
            Combat.Update();
            Gathering.Update();
            Require(Entities.GetComponentData<HeroActionState>(Hero).Gathering == 0, "Movement did not cancel gathering.");
            HeroActionState Action = Entities.GetComponentData<HeroActionState>(Hero);
            Action.Gathering = 1;
            Entities.SetComponentData(Hero, Action);
            CombatDamage.Apply(Entities, Hero, 1);
            Require(Entities.GetComponentData<HeroActionState>(Hero).Gathering == 0, "Damage did not cancel gathering.");
            Entity Producer = Entities.CreateEntity(typeof(ProductionSource), typeof(LocalTransform), typeof(CombatHealth), typeof(Simulate));
            Entities.SetComponentData(Producer, LocalTransform.FromPosition(new float3(-7, 0, 0)));
            Entities.SetComponentData(Producer, new CombatHealth { Current = 100, Maximum = 100 });
            Entities.SetComponentData(Producer, new ProductionSource { Kind = ResourceKind.Wood, CycleSeconds = 0.1f, AmountPerCycle = 100 });
            ProductionSystem Production = World.GetOrCreateSystemManaged<ProductionSystem>();
            Entities.SetComponentEnabled<Simulate>(Node, false);
            int RemainingBeforeProduction = Entities.GetComponentData<ResourceNode>(Node).Remaining;
            long BalanceBeforeProduction = Get<RunEconomyState>(Entities).Wood;
            Production.Update();
            Require(Entities.GetComponentData<ResourceNode>(Node).Remaining == RemainingBeforeProduction &&
                Get<RunEconomyState>(Entities).Wood == BalanceBeforeProduction,
                "Production changed a deposit outside the current prediction tick.");
            Entities.SetComponentEnabled<Simulate>(Node, true);
            Production.Update();
            long ExhaustedBalance = Get<RunEconomyState>(Entities).Wood;
            Require(Entities.GetComponentData<ResourceNode>(Node).Remaining == 0, "Production ignored the finite deposit.");
            int ExhaustedPickupCount = Entities.GetBuffer<ResourcePickup>(Church).Length;
            Production.Update();
            Require(Entities.GetBuffer<ResourcePickup>(Church).Length == ExhaustedPickupCount,
                "Production stayed at the accelerated rate after exhausting the deposit.");
            Production.Update();
            Require(Entities.GetBuffer<ResourcePickup>(Church).Length > ExhaustedPickupCount &&
                Entities.GetComponentData<ResourceNode>(Node).Remaining == 0 &&
                Get<RunEconomyState>(Entities).Wood == ExhaustedBalance,
                "Unassisted production did not drop resources after a full base cycle.");
            VerifyProductionHarvest(World, Producer, Church, Node);
            Input = default;
            Entities.SetComponentData(Hero, Input);
            Entity Enemy = Entities.CreateEntity(typeof(CombatTargetTag), typeof(CombatHealth), typeof(LocalTransform));
            Entities.SetComponentData(Enemy, LocalTransform.FromPosition(new float3(-4, 0, 0)));
            Entities.SetComponentData(Enemy, new CombatHealth { Current = 1000, Maximum = 1000 });
            Action = Entities.GetComponentData<HeroActionState>(Hero);
            Action.AttackRemaining = 0;
            Action.Facing = new float2(1, 0);
            Entities.SetComponentData(Hero, Action);
            Combat.Update();
            Require(Entities.GetComponentData<CombatHealth>(Enemy).Current < 1000, "Automatic weapon attack did not run.");
            DynamicBuffer<EquippedWeapon> Weapons = Entities.GetBuffer<EquippedWeapon>(Hero);
            EquippedWeapon Other = Weapons[0];
            Other.InstanceId = "00000000-0000-0000-0000-000000000002";
            Other.ModelIndex = 1;
            Other.Damage = 9;
            Weapons.Add(Other);
            Input.SelectedSlot = 2;
            Entities.SetComponentData(Hero, Input);
            Combat.Update();
            Require(Entities.GetComponentData<HeroActionState>(Hero).ActiveSlot == 1, "Active weapon selection was not simulated.");
            Input.SelectedSlot = 0;
            Entities.SetComponentData(Hero, Input);
            Combat.Update();
            Require(Entities.GetComponentData<HeroActionState>(Hero).ActiveSlot == 1, "Missing input changed the restored active weapon.");
            Entities.SetComponentData(Hero, LocalTransform.FromPosition(new float3(18, 0, 0)));
            Input.Direction = new float2(1, 0);
            Entities.SetComponentData(Hero, Input);
            for (int Step = 0; Step < 20; Step++)
            {
                World.GetOrCreateSystemManaged<HeroMovementSystem>().Update();
            }
            Require(Navigation.IsWalkable(Entities.GetComponentData<LocalTransform>(Hero).Position.xz), "Hero left the navigation grid.");
            Entities.SetComponentData(Hero, LocalTransform.FromPosition(new float3(-10, 0, 0)));
            HeroActionTuning DashTuning = Get<HeroActionTuning>(Entities);
            Action = Entities.GetComponentData<HeroActionState>(Hero);
            Action.Facing = new float2(1, 0);
            Action.DashRemaining = DashTuning.DashDuration;
            Action.MotionKind = 1;
            Action.MotionDuration = DashTuning.DashDuration;
            Action.MotionDistance = DashTuning.DashDistance;
            Action.AttackDirection = Action.Facing;
            Action.MotionElapsed = 0;
            Action.PreviousPosition = new float2(-10, 0);
            Entities.SetComponentData(Hero, Action);
            Entities.SetComponentData(Hero, new HeroMoveInput());
            for (int Step = 0; Step < 3; Step++)
            {
                World.GetOrCreateSystemManaged<HeroMovementSystem>().Update();
                Combat.Update();
            }
            Require(math.abs(Entities.GetComponentData<LocalTransform>(Hero).Position.x + 10 - DashTuning.DashDistance) < 0.001f,
                "Dash distance depended on a partial final simulation tick.");
            Entities.SetComponentData(Hero, LocalTransform.FromPosition(new float3(18, 0, 0)));
            Action = Entities.GetComponentData<HeroActionState>(Hero);
            Action.Facing = new float2(1, 0);
            Entities.SetComponentData(Hero, Action);
            float StaminaBefore = Entities.GetComponentData<HeroCombatStamina>(Hero).Current;
            Input = default;
            Input.Dash.Set();
            Entities.SetComponentData(Hero, Input);
            Combat.Update();
            Require(Entities.GetComponentData<HeroActionState>(Hero).DashRemaining == 0 &&
                Entities.GetComponentData<HeroCombatStamina>(Hero).Current >= StaminaBefore,
                "A dash with an invalid destination started or spent stamina.");
            Entities.SetComponentData(Hero, new HeroMoveInput());
            Entities.SetComponentData(Hero, LocalTransform.FromPosition(new float3(15, 0, 0)));
            VerifyConstruction(World, Construction, Hero);
            VerifyClientGathering(Release);
            VerifyTimedPickup(Release.GetGameplay());
            VerifyWallCollision(WorldFlags.GameServer);
            VerifyWallCollision(WorldFlags.GameClient);
            return "Shared gameplay passed: placement, construction replay, proximity, timed church upgrades and victory, sales, manual gathering, timed pickups, finite harvesting, infinite deposits, weapon selection, combat, wall collision and navigation.";
        }

        private static void VerifyWallCollision(WorldFlags Flags)
        {
            using var World = new World("Wall collision verification", Flags);
            World.SetTime(new TimeData(1, 0.25f));
            EntityManager Entities = World.EntityManager;
            Entities.CreateEntity(typeof(RunSimulationTime));
            NavigationFlowSystem Navigation = World.GetOrCreateSystemManaged<NavigationFlowSystem>();
            Navigation.Initialize(new NavigationGridConfig
            {
                Width = 31, Height = 31, CellSizeMeters = 0.75f, FlowCellsPerTick = 1024,
                GoalRefreshSeconds = 0.1f, GoalMoveThresholdMeters = 0.5f, MaximumDynamicObstacles = 10
            }, new[] { new float3(5, 0, 0.55f) });
            var Structures = World.GetOrCreateSystemManaged<StructureNavigationSystem>();
            var Movement = World.GetOrCreateSystemManaged<HeroMovementSystem>();
            Entity Wall = Entities.CreateEntity(typeof(StructureInstance), typeof(LocalTransform), typeof(CombatHealth));
            Entity Hero = Entities.CreateEntity(typeof(LocalTransform), typeof(HeroMoveInput), typeof(HeroMovementTuning),
                typeof(HeroActionState), typeof(Simulate));
            Entities.SetComponentData(Hero, new HeroMovementTuning { WalkSpeedMetersPerSecond = 12 });
            const float Rotation = 0.63f;
            float2 Along = new float2(math.sin(Rotation), math.cos(Rotation));
            float2 Across = new float2(Along.y, -Along.x);
            Entities.SetComponentData(Wall, new StructureInstance
            {
                StructureId = 1, Kind = StructureKind.Wall, HalfExtent = 0.8f, RotationRadians = Rotation
            });
            Entities.SetComponentData(Wall, LocalTransform.FromPosition(float3.zero));
            Entities.SetComponentData(Wall, new CombatHealth { Current = 100, Maximum = 100 });
            Structures.Update();
            Navigation.Update();
            Require(!Navigation.IsWalkable(float2.zero), "The diagonal wall did not block the enemy navigation grid.");
            Require(!Navigation.CanHeroLand(float2.zero) && Navigation.CanHeroLand(Across),
                "Dash landing did not distinguish a diagonal wall from the free ground beside it.");
            Require(Navigation.CanHeroMove(Across * 0.25f, Across), "A hero inside the wall clearance could not move out.");

            Entities.SetComponentData(Hero, LocalTransform.FromPosition(new float3(-Across.x, 0, -Across.y)));
            Entities.SetComponentData(Hero, new HeroMoveInput { Direction = Across });
            Movement.Update();
            Require(math.dot(Entities.GetComponentData<LocalTransform>(Hero).Position.xz, Across) < -0.37f,
                "Walking penetrated the diagonal wall.");

            float2 SidePath = Across * 0.55f - Along * 1.5f;
            Entities.SetComponentData(Hero, LocalTransform.FromPosition(new float3(SidePath.x, 0, SidePath.y)));
            Entities.SetComponentData(Hero, new HeroMoveInput { Direction = Along });
            Movement.Update();
            Require(math.dot(Entities.GetComponentData<LocalTransform>(Hero).Position.xz, Along) > 1.49f,
                "The wall blocked walking beside its visible footprint.");

            Entities.SetComponentData(Hero, LocalTransform.FromPosition(new float3(-Across.x, 0, -Across.y)));
            World.SetTime(new TimeData(1, 0.125f));
            Entities.SetComponentData(Hero, new HeroActionState
            {
                DashRemaining = 0.25f, MotionDuration = 0.25f, MotionDistance = 2, AttackDirection = Across, MotionKind = 1
            });
            Movement.Update();
            Require(math.lengthsq(Entities.GetComponentData<LocalTransform>(Hero).Position.xz) < 0.0001f,
                "The dash was stopped by a wall between its endpoints.");
            HeroActionState Dash = Entities.GetComponentData<HeroActionState>(Hero);
            Dash.DashRemaining = 0.125f;
            Dash.MotionElapsed = 0.125f;
            Entities.SetComponentData(Hero, Dash);
            Movement.Update();
            Require(math.distancesq(Entities.GetComponentData<LocalTransform>(Hero).Position.xz, Across) < 0.0001f,
                "The dash did not reach free ground beyond the wall.");

            Entities.SetComponentData(Hero, LocalTransform.FromPosition(new float3(-Across.x, 0, -Across.y)));
            World.SetTime(new TimeData(1, 0.25f));
            Dash.DashRemaining = 0.25f;
            Dash.MotionElapsed = 0;
            Dash.MotionDistance = 1;
            Entities.SetComponentData(Hero, Dash);
            Movement.Update();
            Require(math.distancesq(Entities.GetComponentData<LocalTransform>(Hero).Position.xz, -Across) < 0.0001f,
                "The dash ended inside a wall.");

            Entities.SetComponentData(Hero, LocalTransform.FromPosition(new float3(3, 0, 0)));
            Dash.AttackDirection = new float2(1, 0);
            Dash.MotionDistance = 4;
            Entities.SetComponentData(Hero, Dash);
            Movement.Update();
            Require(!Navigation.CanHeroLand(new float2(5, 0)) &&
                math.distancesq(Entities.GetComponentData<LocalTransform>(Hero).Position.xz, new float2(7, 0)) < 0.0001f,
                "A static obstacle blocked the dash path or accepted a landing inside it.");

            Entities.SetComponentData(Hero, LocalTransform.FromPosition(new float3(-Across.x, 0, -Across.y)));
            Dash.DashRemaining = 0;
            Dash.SpecialMotionRemaining = 0.25f;
            Dash.MotionKind = 2;
            Dash.MotionDistance = 2;
            Dash.AttackDirection = Across;
            Entities.SetComponentData(Hero, Dash);
            Entities.SetComponentData(Hero, new HeroMoveInput());
            Movement.Update();
            Require(math.distancesq(Entities.GetComponentData<LocalTransform>(Hero).Position.xz, Across) < 0.0001f,
                "The moving special was stopped by a wall between its endpoints.");

            Entities.SetComponentData(Hero, LocalTransform.FromPosition(new float3(-Across.x, 0, -Across.y)));
            Dash.MotionDistance = 1;
            Entities.SetComponentData(Hero, Dash);
            Movement.Update();
            Require(math.distancesq(Entities.GetComponentData<LocalTransform>(Hero).Position.xz, -Across) < 0.0001f,
                "The moving special landed inside a wall.");
        }

        private static void VerifyProductionHarvest(World World, Entity Producer, Entity Church, Entity Deposit)
        {
            EntityManager Entities = World.EntityManager;
            Entities.AddComponentData(Producer, new StructureInstance { Kind = StructureKind.Sawmill, HalfExtent = 2.7f,
                RotationRadians = math.PI / 4 });
            Entity Tree = Entities.CreateEntity(typeof(StructureInstance), typeof(DestructibleTree),
                typeof(ResourceNode), typeof(LocalTransform), typeof(CombatHealth));
            Entities.SetComponentData(Tree, new StructureInstance { StructureId = 101, Kind = StructureKind.Tree });
            Entities.SetComponentData(Tree, new ResourceNode { Kind = ResourceKind.Wood, Remaining = 10 });
            Entities.SetComponentData(Tree, LocalTransform.FromPosition(new float3(-8, 0, 0)));
            Entities.SetComponentData(Tree, new CombatHealth { Current = 30, Maximum = 30 });
            Entities.GetBuffer<ResourcePickup>(Church).Clear();
            ProductionSystem Production = World.GetOrCreateSystemManaged<ProductionSystem>();
            Production.Update();
            Require(Entities.GetComponentData<CombatHealth>(Tree).Dead != 0, "The sawmill did not fell the depleted tree.");
            int PickupCount = Entities.GetBuffer<ResourcePickup>(Church).Length;
            Require(PickupCount > 0, "The sawmill did not drop its output.");
            float Front = Entities.GetComponentData<LocalTransform>(Producer).Position.z - 2.7f * math.sqrt(2);
            foreach (ResourcePickup Pickup in Entities.GetBuffer<ResourcePickup>(Church))
            {
                Require(Pickup.Position.z < Front, "The sawmill dropped resources inside its rotated footprint.");
            }
            World.GetOrCreateSystemManaged<StructureDestructionSystem>().Update();
            Require(!Entities.Exists(Tree) && Entities.GetBuffer<ResourcePickup>(Church).Length == PickupCount,
                "An automatically harvested tree yielded resources twice.");
            Entities.SetComponentData(Deposit, new ResourceNode { Kind = ResourceKind.Wood, Infinite = 1 });
            Production.Update();
            int FirstCycle = Entities.GetBuffer<ResourcePickup>(Church).Length;
            Production.Update();
            Require(FirstCycle > PickupCount && Entities.GetBuffer<ResourcePickup>(Church).Length > FirstCycle &&
                Entities.GetComponentData<ResourceNode>(Deposit).HasResources &&
                Entities.GetComponentData<ProductionSource>(Producer).ProgressSeconds == 0,
                "An infinite deposit stopped supporting production.");
            Entities.GetBuffer<ResourcePickup>(Church).Clear();
        }

        private static void VerifyTimedPickup(GameplayConfiguration Configuration)
        {
            using var World = new World("Timed pickup verification", WorldFlags.GameServer);
            EntityManager Entities = World.EntityManager;
            Entity Clock = RunSimulationSession.Create(Entities, Guid.NewGuid().ToString());
            float Step = Configuration.PickupAttractionSeconds / 4;
            Entities.SetComponentData(Clock, new RunSimulationTime { DeltaSeconds = Step });
            Entity Economy = RunEconomySession.Create(Entities, 0, 0, 0);
            Entity Hero = Entities.CreateEntity(typeof(HeroActionState), typeof(CombatHealth), typeof(LocalTransform));
            Entities.SetComponentData(Hero, LocalTransform.Identity);
            Entity Church = Entities.CreateEntity(typeof(ChurchTag));
            Entities.AddBuffer<ResourcePickup>(Church);
            Entities.CreateSingleton(new ResourcePickupTuning
            {
                AttractionRadius = Configuration.PickupAttractionRadius,
                AttractionSeconds = Configuration.PickupAttractionSeconds,
                ReleaseDelay = Configuration.PickupReleaseDelay
            });
            float3 FarOrigin = new float3(Configuration.PickupAttractionRadius, 0.65f, 0);
            float3 NearOrigin = new float3(0.05f, 0.65f, 0);
            DynamicBuffer<ResourcePickup> Pickups = Entities.GetBuffer<ResourcePickup>(Church);
            Pickups.Add(new ResourcePickup { Identifier = 1, Kind = ResourceKind.Wood, Amount = 2, Position = FarOrigin, Age = Configuration.PickupReleaseDelay });
            Pickups.Add(new ResourcePickup { Identifier = 2, Kind = ResourceKind.Wood, Amount = 3, Position = NearOrigin, Age = Configuration.PickupReleaseDelay });
            ResourcePickupSystem System = World.GetOrCreateSystemManaged<ResourcePickupSystem>();
            System.Update();
            Require(Pickups.Length == 2 && math.distance(Pickups[0].Position, math.lerp(FarOrigin, new float3(0, 0.65f, 0), 0.25f)) < 0.0001f &&
                Entities.GetComponentData<RunEconomyState>(Economy).Wood == 0, "Pickups must advance by elapsed time without early credit.");

            float3 HeroPosition = new float3(0, 0, 1);
            Entities.SetComponentData(Hero, LocalTransform.FromPosition(HeroPosition));
            System.Update();
            float3 Midpoint = math.lerp(FarOrigin, HeroPosition + new float3(0, 0.65f, 0), 0.5f);
            Require(math.distance(Pickups[0].Position, Midpoint) < 0.0001f, "A moving hero must update the endpoint without resetting the pickup origin.");

            Pickups[0] = JsonUtility.FromJson<ResourcePickup>(JsonUtility.ToJson(Pickups[0]));
            Entities.SetComponentData(Clock, new RunActivityState { Paused = 1 });
            System.Update();
            Require(math.distance(Pickups[0].Position, Midpoint) < 0.0001f && Pickups[0].AttractionElapsed == Step * 2,
                "Checkpoint or pause changed the elapsed pickup flight.");
            Entities.SetComponentData(Clock, new RunActivityState { Started = 1 });
            System.Update();
            Require(Pickups.Length == 2 && Entities.GetComponentData<RunEconomyState>(Economy).Wood == 0,
                "Pickup credited the bank before the flight completed.");
            System.Update();
            System.Update();
            Require(Pickups.Length == 0 && Entities.GetComponentData<RunEconomyState>(Economy).Wood == 5,
                "Pickups at different distances must finish together and credit exactly once.");
        }

        private static void VerifyClientGathering(ContentRelease Release)
        {
            using var Client = new World("Gathering prediction authority", WorldFlags.GameClient);
            Client.SetTime(new TimeData(1, 0.1f));
            EntityManager Entities = Client.EntityManager;
            RunEconomySession.Create(Entities, 100, 1, 1);
            SharedGameplayInitialization.Initialize(Client, Release, false);
            Entity Church = Entities.CreateEntity(typeof(ChurchTag));
            Entities.AddBuffer<ResourcePickup>(Church);
            Entity Node = Entities.CreateEntity(typeof(ResourceNode), typeof(StructureInstance), typeof(LocalTransform), typeof(Simulate));
            Entities.SetComponentData(Node, new ResourceNode { Kind = ResourceKind.Wood, Remaining = 20, Capacity = 20 });
            Entities.SetComponentData(Node, new StructureInstance { StructureId = 1, Kind = StructureKind.ResourceDeposit });
            Entities.SetComponentData(Node, LocalTransform.Identity);
            Entities.SetComponentEnabled<Simulate>(Node, false);
            Entity Hero = Entities.CreateEntity(typeof(HeroActionState), typeof(HeroMoveInput), typeof(LocalTransform), typeof(CombatHealth), typeof(Simulate));
            Entities.SetComponentData(Hero, LocalTransform.Identity);
            Entities.SetComponentData(Hero, new CombatHealth { Current = 100, Maximum = 100 });
            GatheringSystem Gathering = Client.GetOrCreateSystemManaged<GatheringSystem>();
            for (int Replay = 0; Replay < 3; Replay++)
            {
                Entities.SetComponentData(Hero, new HeroActionState { Facing = new float2(0, 1) });
                for (int Step = 0; Step < 40; Step++) Gathering.Update();
            }
            Require(Entities.GetComponentData<HeroActionState>(Hero).GatheringTarget == 1,
                "Client no longer predicts gathering intent/progress.");
            ResourcePickupDrops.Spawn(Entities, float3.zero, new ResourceAmounts(50, 0, 0));
            Require(Entities.GetComponentData<ResourceNode>(Node).Remaining == 20 &&
                Get<RunEconomyState>(Entities).Wood == 100 && Entities.GetBuffer<ResourcePickup>(Church).Length == 0,
                "Client gathering/replay/drop helper changed confirmed deposits, bank or pickups.");
        }

        private static void VerifyConstruction(World World, Entity Construction, Entity Hero)
        {
            EntityManager Entities = World.EntityManager;
            Entity Prefab = Entities.CreateEntity(typeof(Prefab), typeof(StructureInstance), typeof(LocalTransform),
                typeof(ProductionSource), typeof(CombatHealth), typeof(StructureCombatState), typeof(ResourceNode));
            using EntityQuery ChurchQuery = Entities.CreateEntityQuery(typeof(ChurchTag));
            Entity Church = ChurchQuery.GetSingletonEntity();
            DynamicBuffer<IronChest> Chests = Entities.AddBuffer<IronChest>(Church);
            Chests.Add(new IronChest { Position = float3.zero, IronAmount = 2 });
            DynamicBuffer<ConstructionDefinitionRuntime> Definitions = Entities.GetBuffer<ConstructionDefinitionRuntime>(Construction, true);
            float TowerEdge = 0;
            foreach (ConstructionDefinitionRuntime Definition in Definitions)
            {
                if (Definition.Kind == StructureKind.Tower)
                {
                    TowerEdge = 5 + Definition.HalfExtentMeters;
                    break;
                }
            }
            Chests.Add(new IronChest { Position = new float3(TowerEdge + 0.8f, 0, 5), Rotation = math.PI / 2, IronAmount = 3 });
            Chests.Add(new IronChest { Position = new float3(TowerEdge + 1.2f, 0, 5), Rotation = math.PI / 2, IronAmount = 4 });
            NavigationFlowSystem Navigation = World.GetExistingSystemManaged<NavigationFlowSystem>();
            using EntityQuery NavigationQuery = Entities.CreateEntityQuery(typeof(NavigationGridConfig));
            Entity NavigationEntity = NavigationQuery.GetSingletonEntity();
            RunEconomyState Economy = Get<RunEconomyState>(Entities);
            Economy.Resources = new ResourceAmounts(1000, 1000, 1000);
            ConstructionRequest Request = new ConstructionRequest
            {
                OperationId = 1, DefinitionId = "structure.tower.default", StartX = 0, StartZ = 0, EndX = 0, EndZ = 0
            };
            RunSimulationTime Time = new RunSimulationTime { ElapsedSeconds = 10 };
            ConstructionResultRpc Result = ConstructionSession.Apply(Entities, Construction, Prefab, NavigationEntity,
                Navigation, Hero, default, Time, ref Economy, Request);
            Require(Result.Outcome == ConstructionOutcome.Occupied, "Construction overlapped the church.");
            Require(Entities.GetBuffer<IronChest>(Church).Length == 3, "Rejected construction removed a chest.");
            Request.OperationId++;
            Request.StartX = Request.EndX = 5;
            Request.StartZ = Request.EndZ = 5;
            Time.ElapsedSeconds++;
            ResourceAmounts Before = Economy.Resources;
            Result = ConstructionSession.Apply(Entities, Construction, Prefab, NavigationEntity, Navigation, Hero, default, Time, ref Economy, Request);
            Require(Result.Outcome == ConstructionOutcome.Built && Result.BuiltCount == 1, "Tower construction failed.");
            Chests = Entities.GetBuffer<IronChest>(Church);
            Require(Chests.Length == 2 && Chests[1].IronAmount == 4 && Economy.Resources.Iron == Before.Iron,
                "Tower construction did not clear the overlapping chest without awarding its loot.");
            ResourceAmounts After = Economy.Resources;
            Require(After.Wood < Before.Wood, "Construction did not consume resources.");
            ConstructionSession.Apply(Entities, Construction, Prefab, NavigationEntity, Navigation, Hero, default, Time, ref Economy, Request);
            Require(Economy.Resources.Wood == After.Wood, "A repeated construction command spent resources twice.");
            Request.OperationId++;
            Request.Operation = ConstructionOperation.Upgrade;
            Request.TargetStructureId = Entities.GetComponentData<ConstructionRunState>(Construction).NextStructureId - 1;
            Time.ElapsedSeconds++;
            Result = ConstructionSession.Apply(Entities, Construction, Prefab, NavigationEntity, Navigation, Hero, default, Time, ref Economy, Request);
            Require(Result.Outcome == ConstructionOutcome.HeroTooFar && Economy.Resources.Iron == After.Iron,
                "A remote upgrade was permitted or charged.");
            Entities.SetComponentData(Hero, LocalTransform.FromPosition(new float3(4, 0, 5)));
            Request.OperationId++;
            Time.ElapsedSeconds++;
            Result = ConstructionSession.Apply(Entities, Construction, Prefab, NavigationEntity, Navigation, Hero, default, Time, ref Economy, Request);
            Require(Result.Outcome == ConstructionOutcome.Built, "Structure upgrade failed.");
            Request.OperationId++;
            Request.Operation = ConstructionOperation.Sell;
            Time.ElapsedSeconds++;
            Before = Economy.Resources;
            Result = ConstructionSession.Apply(Entities, Construction, Prefab, NavigationEntity, Navigation, Hero, default, Time, ref Economy, Request);
            Require(Result.Outcome == ConstructionOutcome.Built && Economy.Wood > Before.Wood, "Structure sale did not refund resources.");

            VerifyChurchUpgrade(World, Construction, Hero, Church, ref Economy);
        }

        private static void VerifyChurchUpgrade(World World, Entity Construction, Entity Hero, Entity Church, ref RunEconomyState Economy)
        {
            EntityManager Entities = World.EntityManager;
            ConstructionEconomyTuning Tuning = Get<ConstructionEconomyTuning>(Entities);
            if (Tuning.ChurchMaximumLevel == 0)
            {
                return;
            }
            Entities.SetComponentData(Hero, LocalTransform.FromPosition(new float3(-3, 0, 0)));
            Entities.SetComponentData(Church, new ChurchRunState { Level = 4 });
            StructureInstance Structure = Entities.GetComponentData<StructureInstance>(Church);
            Structure.Level = 4;
            Entities.SetComponentData(Church, Structure);
            var Request = new ConstructionRequest { Operation = ConstructionOperation.Upgrade, TargetStructureId = Structure.StructureId };
            using EntityQuery ClockQuery = Entities.CreateEntityQuery(typeof(RunSimulationTime));
            Entity Clock = ClockQuery.GetSingletonEntity();
            Entities.AddComponent<RunLifecycle>(Clock);
            Entities.AddComponentData(Clock, new ChurchRunGoal { Level = 5 });
            Entity Wave = Entities.CreateEntity(typeof(WaveState));
            Entities.SetComponentData(Wave, new WaveState { WaveNumber = 3, Phase = 4 });
            var Time = new RunSimulationTime { ElapsedSeconds = 20 };
            long Iron = Economy.Iron;
            ConstructionOutcome Outcome = StructureActionRules.Apply(Entities, Construction, Hero, Request, Time, ref Economy);
            Require(Outcome == ConstructionOutcome.Built && Economy.Iron == Iron - Tuning.ChurchUpgradeCost.Iron &&
                Entities.GetComponentData<ChurchRunState>(Church).Level == 4 &&
                Entities.GetComponentData<StructureInstance>(Church).UpgradeSecondsRemaining == 30,
                "The church upgrade did not charge iron and start a 30-second timer.");
            Structure = Entities.GetComponentData<StructureInstance>(Church);
            Structure.UpgradeSecondsRemaining = 0;
            Entities.SetComponentData(Church, Structure);
            Outcome = StructureActionRules.Apply(Entities, Construction, Hero, Request, Time, ref Economy);
            Require(Outcome == ConstructionOutcome.UpgradeInProgress && Economy.Iron == Iron - Tuning.ChurchUpgradeCost.Iron,
                "A second church upgrade was charged before the first completed.");
            ChurchUpgradeSystem Upgrade = World.GetOrCreateSystemManaged<ChurchUpgradeSystem>();
            RunTerminalSystem Terminal = World.GetOrCreateSystemManaged<RunTerminalSystem>();
            Time.ElapsedSeconds = 49.9;
            Entities.SetComponentData(Clock, Time);
            Upgrade.Update();
            Terminal.Update();
            Require(Entities.GetComponentData<ChurchRunState>(Church).Level == 4 &&
                Entities.GetComponentData<RunLifecycle>(Clock).Outcome == RunOutcome.None,
                "The upgrade or the run completed before the church reached level five.");
            Time.ElapsedSeconds = 50;
            Entities.SetComponentData(Clock, Time);
            Entities.SetComponentData(Clock, new RunActivityState { Paused = 1 });
            Upgrade.Update();
            Require(Entities.GetComponentData<ChurchRunState>(Church).Level == 4, "A paused church upgrade completed.");
            Entities.SetComponentData(Clock, new RunActivityState());
            Upgrade.Update();
            Terminal.Update();
            Require(Entities.GetComponentData<ChurchRunState>(Church).Level == 5 &&
                Entities.GetComponentData<RunLifecycle>(Clock).Outcome == RunOutcome.Victory,
                "Completing church level five did not end the run in victory.");
        }

        private static T Get<T>(EntityManager Entities) where T : unmanaged, IComponentData
        {
            using EntityQuery Query = Entities.CreateEntityQuery(typeof(T));
            return Query.GetSingleton<T>();
        }

        private static void Require(bool Condition, string Message)
        {
            if (!Condition)
            {
                throw new InvalidOperationException(Message);
            }
        }
    }
}
