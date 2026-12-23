using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using VaticanDefendor.Combat;
using VaticanDefendor.Construction;
using VaticanDefendor.Movement;
using VaticanDefendor.Production;
using VaticanDefendor.RunEconomy;
using VaticanDefendor.Session;
using VaticanDefendor.Waves;

namespace VaticanDefendor.Tutorial
{
    public partial class TutorialDirectorSystem
    {
        private void RunResources(ref TutorialMissionState State, Entity Hero, RunSimulationTime Time,
            TutorialMissionTuning Tuning, long Resources, DynamicBuffer<TutorialTrackedEnemy> Tracked)
        {
            if (State.Step < 2)
            {
                if (State.WatchedId == 0)
                {
                    if (TryNearestProp(State.Step == 0 ? StructureKind.Tree : StructureKind.Rock, Tuning.Church,
                        out int Identifier, out float2 Position))
                    {
                        State.WatchedId = Identifier;
                        State.Marker = Position;
                    }
                }
                if (State.WatchedId == 0 || !IsStructureDead(State.WatchedId))
                {
                    return;
                }
                AdvanceStep(ref State, Time);
                State.WatchedId = 0;
                return;
            }
            if (State.WatchedId != 0 && IsStructureDead(State.WatchedId))
            {
                State.WatchedId = 0;
            }
            if (State.WatchedId == 0 && TryNearestLivingDeposit(Tuning.Church, out int DepositId, out float2 Deposit))
            {
                State.WatchedId = DepositId;
                State.Marker = Deposit;
            }
            if (State.WatchedId == 0)
            {
                return;
            }
            float2 HeroPosition = EntityManager.GetComponentData<LocalTransform>(Hero).Position.xz;
            HeroMoveInput Input = EntityManager.GetComponentData<HeroMoveInput>(Hero);
            if (math.distance(HeroPosition, State.Marker) <= GatherRange() && math.lengthsq(Input.Direction) < 0.01f)
            {
                NextChapter(ref State, Tracked, Time, Resources);
            }
        }

        private bool TryNearestLivingDeposit(float2 Origin, out int StructureId, out float2 Position)
        {
            // The recognizable deposit is the infinite stump, not a finite node drawn with the ordinary tree mesh.
            if (TryNearestDeposit(ResourceKind.Wood, Origin, out StructureId, out Position, out _, true) ||
                TryNearestDeposit(ResourceKind.Stone, Origin, out StructureId, out Position, out _, true) ||
                TryNearestDeposit(ResourceKind.Iron, Origin, out StructureId, out Position, out _, true))
            {
                return true;
            }
            return TryNearestDeposit(ResourceKind.Wood, Origin, out StructureId, out Position, out _) ||
                TryNearestDeposit(ResourceKind.Stone, Origin, out StructureId, out Position, out _) ||
                TryNearestDeposit(ResourceKind.Iron, Origin, out StructureId, out Position, out _);
        }

        private float GatherRange()
        {
            return SystemAPI.HasSingleton<GatheringTuning>()
                ? SystemAPI.GetSingleton<GatheringTuning>().Range
                : 2.6f;
        }

        private void RunBuildings(ref TutorialMissionState State, Entity Hero, Entity Church,
            RunSimulationTime Time, TutorialMissionTuning Tuning, long Resources,
            DynamicBuffer<TutorialTrackedEnemy> Tracked, DynamicBuffer<WaveSpawnRequest> Pending,
            NativeHashMap<int, Entity> Enemies)
        {
            TutorialBuildingStep Step = (TutorialBuildingStep)State.Step;
            if (State.GatherArmed == 0)
            {
                Ensure(LessonCost(State.Step));
                State.Marker = LessonMarker(State, Tuning);
                State.ChurchLevelBefore = EntityManager.GetComponentData<StructureInstance>(Church).Level;
                State.WeaponUpgradesBefore = EntityManager.GetBuffer<EquippedWeapon>(Hero)[0].MatchUpgrades;
                State.GatherArmed = 1;
            }
            switch (Step)
            {
                case TutorialBuildingStep.BuildTower:
                    if (TryNewBuild(ref State, StructureKind.Tower, out int TowerId, out _, out _, out _, out _))
                    {
                        State.TowerId = TowerId;
                        AdvanceStep(ref State, Time);
                    }
                    break;
                case TutorialBuildingStep.TowerDemonstration:
                case TutorialBuildingStep.CannonDemonstration:
                    RunTowerDemonstration(ref State, Hero, Tracked, Pending, Enemies, Time, Tuning);
                    break;
                case TutorialBuildingStep.UpgradeTower:
                    if (TryAction(ref State, ConstructionOperation.Upgrade, out ConstructionRunState Upgraded) &&
                        Upgraded.LastTargetStructureId == State.TowerId)
                    {
                        UpgradeLessonTower(State.TowerId, Hero, Time);
                        AdvanceStep(ref State, Time);
                    }
                    break;
                case TutorialBuildingStep.SawmillOverview:
                    EnsureShowcase(ref State.SawmillId, StructureKind.Sawmill, ResourceKind.Wood, Hero, Time, Tuning);
                    State.Marker = StructurePosition(State.SawmillId, Tuning.Church);
                    break;
                case TutorialBuildingStep.QuarryOverview:
                    EnsureShowcase(ref State.QuarryId, StructureKind.Quarry, ResourceKind.Stone, Hero, Time, Tuning);
                    State.Marker = StructurePosition(State.QuarryId, Tuning.Church);
                    break;
                case TutorialBuildingStep.IronMineOverview:
                    EnsureShowcase(ref State.IronMineId, StructureKind.IronMine, ResourceKind.Iron, Hero, Time, Tuning);
                    State.Marker = StructurePosition(State.IronMineId, Tuning.Church);
                    break;
                case TutorialBuildingStep.UpgradeChurch:
                    if (EntityManager.GetComponentData<StructureInstance>(Church).Level > State.ChurchLevelBefore)
                    {
                        AdvanceStep(ref State, Time);
                    }
                    break;
                case TutorialBuildingStep.BuildForge:
                    if (TryNewBuild(ref State, StructureKind.Forge, out int ForgeId, out _, out _, out _, out _))
                    {
                        State.ForgeId = ForgeId;
                        AdvanceStep(ref State, Time);
                    }
                    break;
                case TutorialBuildingStep.ForgePurpose:
                case TutorialBuildingStep.ForgeWeapon:
                    if (State.ForgeId == 0)
                    {
                        State.ForgeId = SpawnLessonBuilding(StructureKind.Forge, Tuning.Church, Hero, Time, Tuning);
                    }
                    if (Step == TutorialBuildingStep.ForgeWeapon &&
                        EntityManager.GetBuffer<EquippedWeapon>(Hero)[0].MatchUpgrades > State.WeaponUpgradesBefore)
                    {
                        NextChapter(ref State, Tracked, Time, Resources);
                    }
                    break;
            }
        }

        private void RunWave(ref TutorialMissionState State, DynamicBuffer<TutorialTrackedEnemy> Tracked,
            DynamicBuffer<WaveSpawnRequest> Pending, RunSimulationTime Time, TutorialMissionTuning Tuning,
            int Alive, int Defeated, long Resources)
        {
            bool bReady = State.Failed != 0 || Time.ElapsedSeconds - State.StepStartedSeconds >= Tuning.ChapterDelaySeconds;
            if (State.Spawned == 0)
            {
                if (bReady)
                {
                    for (int Kind = 0; Kind < 4; Kind++)
                    {
                        Spawn(ref State, Tracked, Pending, Kind, 1, float2.zero, false, 0);
                    }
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
        }

        private void RunTraining(ref TutorialMissionState State, Entity Hero, DynamicBuffer<TutorialTrackedEnemy> Tracked,
            DynamicBuffer<WaveSpawnRequest> Pending, NativeHashMap<int, Entity> Enemies, RunSimulationTime Time,
            TutorialMissionTuning Tuning, int Alive, bool bAnyHit, bool bDashHit)
        {
            if (State.Step == 3 && State.GatherArmed == 0)
            {
                PlaceHubPractice(ref State, Hero, Tuning);
                State.GatherArmed = 1;
            }
            if (State.Step != 3 && State.Step != 4)
            {
                if (Tracked.Length > 0)
                {
                    RemoveEnemies(Tracked, Enemies, Pending);
                    State.Spawned = 0;
                }
                return;
            }
            int RequiredModel = State.Step == 3 ? 1 : 2;
            if (Tracked.Length > 0 && Enemies.TryGetValue(Tracked[0].StableId, out Entity PracticeEnemy))
            {
                State.Marker = EntityManager.GetComponentData<LocalTransform>(PracticeEnemy).Position.xz;
            }
            bool bHit = bAnyHit && !bDashHit && ActiveModel(Hero) == RequiredModel;
            if (bHit)
            {
                if (State.Step == 4)
                {
                    RemoveEnemies(Tracked, Enemies, Pending);
                }
                AdvanceStep(ref State, Time);
                return;
            }
            bool bReady = Time.ElapsedSeconds - State.StepStartedSeconds >= Tuning.ChapterDelaySeconds;
            if (State.Spawned == 0 && bReady)
            {
                Spawn(ref State, Tracked, Pending, 0, 1, State.Marker, true);
            }
            else if (State.Spawned != 0 && Alive == 0)
            {
                RemoveEnemies(Tracked, Enemies, Pending);
                State.Spawned = 0;
            }
            State.Goal = 1;
            State.Progress = 0;
        }

        private bool TryNewBuild(ref TutorialMissionState State, StructureKind Kind, out int FirstId, out int Count,
            out float2 Start, out float2 End, out float2 Position)
        {
            FirstId = 0;
            Count = 0;
            Start = default;
            End = default;
            Position = default;
            if (!SystemAPI.HasSingleton<ConstructionRunState>())
            {
                return false;
            }
            ConstructionRunState Run = SystemAPI.GetSingleton<ConstructionRunState>();
            if (Run.LastOperationId <= State.SeenOperationId)
            {
                return false;
            }
            bool bKind = Run.LastOperation == ConstructionOperation.Build && DefinitionKind(Run.LastDefinitionId) == Kind;
            if (bKind && Run.LastOutcome == ConstructionOutcome.InsufficientResources)
            {
                Ensure(AttemptBuildCost(Kind, Run));
            }
            State.SeenOperationId = Run.LastOperationId;
            if (!bKind || Run.LastOutcome != ConstructionOutcome.Built || Run.LastBuiltCount < 1)
            {
                return false;
            }
            FirstId = Run.NextStructureId - Run.LastBuiltCount;
            Count = Run.LastBuiltCount;
            Start = new float2(Run.LastStartX, Run.LastStartZ);
            End = new float2(Run.LastEndX, Run.LastEndZ);
            Position = StructurePosition(FirstId, (Start + End) * 0.5f);
            return true;
        }

        private bool TryAction(ref TutorialMissionState State, ConstructionOperation Operation, out ConstructionRunState Run)
        {
            Run = default;
            if (!SystemAPI.HasSingleton<ConstructionRunState>())
            {
                return false;
            }
            Run = SystemAPI.GetSingleton<ConstructionRunState>();
            if (Run.LastOperationId <= State.SeenOperationId)
            {
                return false;
            }
            bool bMatch = Run.LastOperation == Operation;
            if (bMatch && Run.LastOutcome == ConstructionOutcome.InsufficientResources)
            {
                Ensure(ActionCost(Operation, Run.LastTargetStructureId));
            }
            State.SeenOperationId = Run.LastOperationId;
            return bMatch && Run.LastOutcome == ConstructionOutcome.Built;
        }

        private void Ensure(ResourceAmounts Cost)
        {
            if (Cost.IsEmpty)
            {
                return;
            }
            RunEconomyState Economy = SystemAPI.GetSingleton<RunEconomyState>();
            long Wood = Deficit(Economy.Wood, Cost.Wood);
            long Stone = Deficit(Economy.Stone, Cost.Stone);
            long Iron = Deficit(Economy.Iron, Cost.Iron);
            if (Wood == 0 && Stone == 0 && Iron == 0)
            {
                return;
            }
            RunEconomySession.Credit(ref Economy, new ResourceAmounts(Wood, Stone, Iron));
            SystemAPI.SetSingleton(Economy);
            UnityEngine.Debug.Log($"[Tutorial] Granted {Wood} wood, {Stone} stone, {Iron} iron.");
        }

        private ResourceAmounts LessonCost(byte Step)
        {
            ConstructionEconomyTuning Economy = SystemAPI.GetSingleton<ConstructionEconomyTuning>();
            switch ((TutorialBuildingStep)Step)
            {
                case TutorialBuildingStep.BuildTower:
                    return Price(StructureKind.Tower);
                case TutorialBuildingStep.UpgradeTower:
                    return Economy.ArmamentCost * Economy.MaximumLevel;
                case TutorialBuildingStep.UpgradeChurch:
                    return Economy.ChurchUpgradeCost;
                case TutorialBuildingStep.BuildForge:
                    return Price(StructureKind.Forge);
                case TutorialBuildingStep.ForgeWeapon:
                    return Economy.ForgeWeaponCost;
                default:
                    return default;
            }
        }

        private ResourceAmounts AttemptBuildCost(StructureKind Kind, ConstructionRunState Run)
        {
            if (!TryDefinition(Kind, out ConstructionDefinitionRuntime Definition))
            {
                return default;
            }
            int Cells = math.max(1, ConstructionGeometry.SegmentCount(new float2(Run.LastStartX, Run.LastStartZ),
                new float2(Run.LastEndX, Run.LastEndZ), Definition.HalfExtentMeters, Kind == StructureKind.Wall));
            return new ResourceAmounts(Definition.WoodPrice, Definition.StonePrice, Definition.IronPrice) * Cells;
        }

        private ResourceAmounts Price(StructureKind Kind)
        {
            if (!TryDefinition(Kind, out ConstructionDefinitionRuntime Definition))
            {
                return default;
            }
            return new ResourceAmounts(Definition.WoodPrice, Definition.StonePrice, Definition.IronPrice);
        }

        private ResourceAmounts ActionCost(ConstructionOperation Operation, int TargetId)
        {
            if (!SystemAPI.HasSingleton<ConstructionEconomyTuning>())
            {
                return default;
            }
            ConstructionEconomyTuning Economy = SystemAPI.GetSingleton<ConstructionEconomyTuning>();
            switch (Operation)
            {
                case ConstructionOperation.ForgeWeapon: return Economy.ForgeWeaponCost;
                case ConstructionOperation.ForgeHealth: return Economy.ForgeHealthCost;
                case ConstructionOperation.Upgrade:
                    return StructureActionRules.Cost(Operation, StructureKindOf(TargetId), Economy);
                default: return default;
            }
        }

        private bool ConsumeAcknowledge(TutorialMissionState State)
        {
            bool bMatched = false;
            var Commands = new EntityCommandBuffer(Allocator.Temp);
            foreach (var (Command, RpcEntity) in SystemAPI.Query<RefRO<TutorialAcknowledgeRpc>>().WithEntityAccess())
            {
                TutorialAcknowledgeRpc Rpc = Command.ValueRO;
                bMatched |= Rpc.Chapter == State.Chapter && Rpc.Step == State.Step;
                Commands.DestroyEntity(RpcEntity);
            }
            Commands.Playback(EntityManager);
            Commands.Dispose();
            return bMatched;
        }

        private TutorialPresentation Describe(TutorialMissionState State, TutorialMissionTuning Tuning)
        {
            TutorialPresentation View = new TutorialPresentation { Marker = State.Marker };
            switch ((TutorialChapter)State.Chapter)
            {
                case TutorialChapter.RoadToFord:
                    View.ShowMarker = 1;
                    View.Marker = Tuning.Ford;
                    View.MoveHint = TutorialMission.MoveWalk;
                    View.Approach = 1;
                    break;
                case TutorialChapter.Resources:
                    View.ShowMarker = (byte)(State.WatchedId != 0 ? 1 : 0);
                    View.Approach = View.ShowMarker;
                    break;
                case TutorialChapter.ChurchFirst:
                    if (State.Step == 1)
                    {
                        View.FocusCamera = 1;
                        View.BlockControls = 1;
                        View.Marker = Tuning.Church;
                    }
                    break;
                case TutorialChapter.Buildings:
                    View.PaletteKind = BuildingPalette(State.Step);
                    View.ActionMask = BuildingActions(State.Step);
                    BuildingFocus(State, out View.FocusFirstId, out View.FocusCount);
                    View.Marker = LessonMarker(State, Tuning);
                    View.ShowMarker = System.Convert.ToByte(View.PaletteKind != 0 || View.ActionMask != 0);
                    View.AwaitAcknowledge = System.Convert.ToByte(BuildingContinues(State.Step));
                    if (State.Step == (byte)TutorialBuildingStep.SawmillOverview && State.SawmillId == 0 ||
                        State.Step == (byte)TutorialBuildingStep.QuarryOverview && State.QuarryId == 0 ||
                        State.Step == (byte)TutorialBuildingStep.IronMineOverview && State.IronMineId == 0)
                    {
                        View.AwaitAcknowledge = 0;
                    }
                    View.FocusCamera = System.Convert.ToByte(IsBuildingDemonstration(State.Step));
                    View.BlockControls = System.Convert.ToByte(View.FocusCamera != 0 || View.AwaitAcknowledge != 0);
                    break;

                case TutorialChapter.Training:
                    View.InHub = State.BattleWon;
                    View.ShowWheel = (byte)(State.Step == 3 || State.Step == 4 ? 1 : 0);
                    View.ShowMarker = View.ShowWheel;
                    View.TrainingPage = TrainingPage(State.Step);
                    View.AwaitAcknowledge = (byte)(View.TrainingPage != 0 ? 1 : 0);
                    break;
            }
            return View;
        }

        private static bool SamePresentation(TutorialPresentation Left, TutorialPresentation Right)
        {
            return Left.ShowMarker == Right.ShowMarker && Left.ShowGather == Right.ShowGather &&
                Left.PaletteKind == Right.PaletteKind &&
                Left.ActionMask == Right.ActionMask && Left.ShowWheel == Right.ShowWheel &&
                Left.TrainingPage == Right.TrainingPage && Left.AwaitAcknowledge == Right.AwaitAcknowledge &&
                Left.MoveHint == Right.MoveHint && Left.Approach == Right.Approach &&
                Left.BlockControls == Right.BlockControls && Left.FocusCamera == Right.FocusCamera && Left.InHub == Right.InHub &&
                Left.FocusFirstId == Right.FocusFirstId && Left.FocusCount == Right.FocusCount &&
                math.all(Left.Marker == Right.Marker);
        }

        private float2 LessonMarker(TutorialMissionState State, TutorialMissionTuning Tuning)
        {
            switch ((TutorialBuildingStep)State.Step)
            {
                case TutorialBuildingStep.BuildTower:
                    return Tuning.TowerSite;
                case TutorialBuildingStep.TowerDemonstration:
                case TutorialBuildingStep.UpgradeTower:
                case TutorialBuildingStep.CannonDemonstration:
                    return StructurePosition(State.TowerId, Tuning.TowerSite);
                case TutorialBuildingStep.SawmillOverview:
                    return StructurePosition(State.SawmillId, Tuning.Church);
                case TutorialBuildingStep.QuarryOverview:
                    return StructurePosition(State.QuarryId, Tuning.Church);
                case TutorialBuildingStep.IronMineOverview:
                    return StructurePosition(State.IronMineId, Tuning.Church);
                case TutorialBuildingStep.ChurchPurpose:
                case TutorialBuildingStep.UpgradeChurch:
                case TutorialBuildingStep.ChurchUnlocks:
                    return Tuning.Church;
                case TutorialBuildingStep.ForgePurpose:
                case TutorialBuildingStep.ForgeWeapon:
                    return StructurePosition(State.ForgeId, Tuning.Church);
                default:
                    return Tuning.Church;
            }
        }

        private static byte BuildingPalette(byte Step)
        {
            switch ((TutorialBuildingStep)Step)
            {
                case TutorialBuildingStep.BuildTower:
                    return (byte)StructureKind.Tower;
                case TutorialBuildingStep.BuildForge:
                    return (byte)StructureKind.Forge;
                default:
                    return 0;
            }
        }

        private static byte BuildingActions(byte Step)
        {
            switch ((TutorialBuildingStep)Step)
            {
                case TutorialBuildingStep.UpgradeTower:
                case TutorialBuildingStep.UpgradeChurch:
                    return TutorialMission.ActionUpgrade;
                case TutorialBuildingStep.ForgeWeapon:
                    return TutorialMission.ActionForgeWeapon;
                default:
                    return 0;
            }
        }

        private void BuildingFocus(TutorialMissionState State, out int FirstId, out int Count)
        {
            FirstId = 0;
            switch ((TutorialBuildingStep)State.Step)
            {
                case TutorialBuildingStep.UpgradeTower:
                    FirstId = State.TowerId;
                    break;
                case TutorialBuildingStep.UpgradeChurch:
                    FirstId = EntityManager.GetComponentData<StructureInstance>(FindChurch()).StructureId;
                    break;
                case TutorialBuildingStep.ForgeWeapon:
                    FirstId = State.ForgeId;
                    break;
            }
            Count = System.Convert.ToInt32(FirstId != 0);
        }

        private static bool BuildingContinues(byte Step)
        {
            return Step == (byte)TutorialBuildingStep.Introduction ||
                Step >= (byte)TutorialBuildingStep.SawmillOverview && Step <= (byte)TutorialBuildingStep.ChurchPurpose ||
                Step == (byte)TutorialBuildingStep.ChurchUnlocks || Step == (byte)TutorialBuildingStep.ForgePurpose;
        }

        private static bool IsBuildingDemonstration(byte Step)
        {
            return Step == (byte)TutorialBuildingStep.TowerDemonstration || Step == (byte)TutorialBuildingStep.CannonDemonstration ||
                Step >= (byte)TutorialBuildingStep.SawmillOverview && Step <= (byte)TutorialBuildingStep.ChurchPurpose ||
                Step == (byte)TutorialBuildingStep.ChurchUnlocks || Step == (byte)TutorialBuildingStep.ForgePurpose;
        }

        private static byte TrainingPage(byte Step)
        {
            switch (Step)
            {
                case 0: return TutorialMission.PageEnergy;
                case 1: return TutorialMission.PageShop;
                case 2: return TutorialMission.PageLoadout;
                case 5: return TutorialMission.PageRating;
                default: return 0;
            }
        }



        private bool TryNearestProp(StructureKind Kind, float2 Origin, out int StructureId, out float2 Position)
        {
            StructureId = 0;
            Position = default;
            float Best = float.MaxValue;
            foreach (var (Structure, Transform, Health) in SystemAPI.Query<RefRO<StructureInstance>, RefRO<LocalTransform>, RefRO<CombatHealth>>())
            {
                if (Structure.ValueRO.Kind != Kind || Health.ValueRO.Dead != 0)
                {
                    continue;
                }
                float Distance = math.distancesq(Origin, Transform.ValueRO.Position.xz);
                if (Distance < Best)
                {
                    Best = Distance;
                    StructureId = Structure.ValueRO.StructureId;
                    Position = Transform.ValueRO.Position.xz;
                }
            }
            return StructureId != 0;
        }

        private bool TryNearestDeposit(ResourceKind Kind, float2 Origin, out int StructureId, out float2 Position, out int Remaining, bool bInfiniteOnly = false)
        {
            StructureId = 0;
            Position = default;
            Remaining = 0;
            float Best = float.MaxValue;
            foreach (var (Node, Structure, Transform, Health) in SystemAPI.Query<RefRO<ResourceNode>, RefRO<StructureInstance>, RefRO<LocalTransform>, RefRO<CombatHealth>>())
            {
                // An infinite deposit is the large stump. A finite one can reuse the ordinary tree mesh, and Remaining is zero on the stump.
                bool bHasResources = Node.ValueRO.Infinite != 0 || Node.ValueRO.Remaining > 0;
                if (Structure.ValueRO.Kind != StructureKind.ResourceDeposit || Node.ValueRO.Kind != Kind ||
                    !bHasResources || Health.ValueRO.Dead != 0 || bInfiniteOnly && Node.ValueRO.Infinite == 0)
                {
                    continue;
                }
                float Distance = math.distancesq(Origin, Transform.ValueRO.Position.xz);
                if (Distance < Best)
                {
                    Best = Distance;
                    StructureId = Structure.ValueRO.StructureId;
                    Position = Transform.ValueRO.Position.xz;
                    Remaining = Node.ValueRO.Remaining;
                }
            }
            return StructureId != 0;
        }

        private float2 DepositMarker(ResourceKind Kind, float2 Origin)
        {
            if (TryNearestDeposit(Kind, Origin, out _, out float2 Position, out _, true))
            {
                return Position;
            }
            return TryNearestDeposit(Kind, Origin, out _, out Position, out _) ? Position : Origin;
        }

        private bool IsStructureDead(int StructureId)
        {
            foreach (var (Structure, Health) in SystemAPI.Query<RefRO<StructureInstance>, RefRO<CombatHealth>>())
            {
                if (Structure.ValueRO.StructureId == StructureId)
                {
                    return Health.ValueRO.Dead != 0;
                }
            }
            return false;
        }

        private float2 StructurePosition(int StructureId, float2 Fallback)
        {
            foreach (var (Structure, Transform) in SystemAPI.Query<RefRO<StructureInstance>, RefRO<LocalTransform>>())
            {
                if (Structure.ValueRO.StructureId == StructureId)
                {
                    return Transform.ValueRO.Position.xz;
                }
            }
            return Fallback;
        }

        private StructureKind StructureKindOf(int StructureId)
        {
            foreach (var Structure in SystemAPI.Query<RefRO<StructureInstance>>())
            {
                if (Structure.ValueRO.StructureId == StructureId)
                {
                    return Structure.ValueRO.Kind;
                }
            }
            return StructureKind.Wall;
        }



        private float2 HeroFlat()
        {
            foreach (var Transform in SystemAPI.Query<RefRO<LocalTransform>>().WithAll<HeroMoveInput>())
            {
                return Transform.ValueRO.Position.xz;
            }
            return float2.zero;
        }

        private int ActiveModel(Entity Hero)
        {
            DynamicBuffer<EquippedWeapon> Weapons = EntityManager.GetBuffer<EquippedWeapon>(Hero);
            if (Weapons.Length == 0)
            {
                return -1;
            }
            int Slot = EntityManager.GetComponentData<HeroActionState>(Hero).ActiveSlot;
            if (Slot < 0 || Slot >= Weapons.Length)
            {
                Slot = 0;
            }
            return Weapons[Slot].ModelIndex;
        }



        private bool TryDefinition(StructureKind Kind, out ConstructionDefinitionRuntime Definition)
        {
            Definition = default;
            if (!SystemAPI.HasSingleton<ConstructionRunState>())
            {
                return false;
            }
            DynamicBuffer<ConstructionDefinitionRuntime> Definitions =
                EntityManager.GetBuffer<ConstructionDefinitionRuntime>(SystemAPI.GetSingletonEntity<ConstructionRunState>());
            for (int Index = 0; Index < Definitions.Length; Index++)
            {
                if (Definitions[Index].Kind == Kind)
                {
                    Definition = Definitions[Index];
                    return true;
                }
            }
            return false;
        }

        private StructureKind DefinitionKind(FixedString64Bytes Identifier)
        {
            if (!SystemAPI.HasSingleton<ConstructionRunState>())
            {
                return 0;
            }
            DynamicBuffer<ConstructionDefinitionRuntime> Definitions =
                EntityManager.GetBuffer<ConstructionDefinitionRuntime>(SystemAPI.GetSingletonEntity<ConstructionRunState>());
            for (int Index = 0; Index < Definitions.Length; Index++)
            {
                if (Definitions[Index].StableId == Identifier)
                {
                    return Definitions[Index].Kind;
                }
            }
            return 0;
        }

        private static long Deficit(long Have, long Cost)
        {
            return Cost > Have ? Cost - Have : 0;
        }



    }
}
