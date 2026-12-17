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
        private const float FordWallLength = 3f;
        private const float ArtilleryReach = 3f;

        // Building steps: 0 dry wall, 1 sawmill, 2 one wood pickup, 3 quarry, 4 iron mine,
        // 5 tower over the ford, 6 shrine, 7 enter the heal circle, 8 upgrade the wall,
        // 9 forge, 10 forge the sword, 11 forge health, 12 artillery on the far bank,
        // 13 the three fighters fall.
        private void RunEnemies(ref TutorialMissionState State, DynamicBuffer<TutorialTrackedEnemy> Tracked,
            DynamicBuffer<WaveSpawnRequest> Pending, RunSimulationTime Time, TutorialMissionTuning Tuning,
            int Alive, int Defeated, long Resources)
        {
            bool bReady = Time.ElapsedSeconds - State.StepStartedSeconds >= Tuning.ChapterDelaySeconds;
            if (State.Spawned == 0)
            {
                if (bReady && State.Step <= 3)
                {
                    Spawn(ref State, Tracked, Pending, State.Step, 1, Tuning.Ford, false);
                }
            }
            else
            {
                State.Goal = 1;
                State.Progress = Defeated;
                if (Alive == 0)
                {
                    if (State.Step >= 3)
                    {
                        NextChapter(ref State, Tracked, Time, Resources);
                    }
                    else
                    {
                        AdvanceStep(ref State, Time);
                        State.Spawned = 0;
                    }
                }
            }
        }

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

        private void RunBuildings(ref TutorialMissionState State, RunSimulationTime Time, TutorialMissionTuning Tuning,
            long Resources, DynamicBuffer<TutorialTrackedEnemy> Tracked, DynamicBuffer<WaveSpawnRequest> Pending,
            NativeHashMap<int, Entity> Enemies)
        {
            if (State.GatherArmed == 0)
            {
                Ensure(LessonCost(State.Step));
                State.Marker = LessonMarker(State, Tuning);
                State.GatherArmed = 1;
            }
            switch (State.Step)
            {
                case 0:
                    if (TryNewBuild(ref State, StructureKind.Wall, out int WallId, out int WallCount, out float2 WallStart, out float2 WallEnd, out _))
                    {
                        if (math.distance(WallStart, WallEnd) < FordWallLength)
                        {
                            Ensure(LessonCost(0));
                            break;
                        }
                        State.CombatFirstId = WallId;
                        State.CombatCount = WallCount;
                        AdvanceStep(ref State, Time);
                    }
                    break;
                case 1:
                    AcceptBuilt(ref State, Time, StructureKind.Sawmill);
                    break;
                case 2:
                    if (State.NodeRemaining < 0)
                    {
                        State.ResourceBaseline = WoodOnGround();
                        State.NodeRemaining = 0;
                    }
                    else if (WoodOnGround() > State.ResourceBaseline)
                    {
                        AdvanceStep(ref State, Time);
                    }
                    break;
                case 3:
                    AcceptBuilt(ref State, Time, StructureKind.Quarry);
                    break;
                case 4:
                    AcceptBuilt(ref State, Time, StructureKind.IronMine);
                    break;
                case 5:
                    if (TryNewBuild(ref State, StructureKind.Tower, out _, out _, out _, out _, out _))
                    {
                        AdvanceStep(ref State, Time);
                    }
                    break;
                case 6:
                    if (TryNewBuild(ref State, StructureKind.HealingShrine, out int ShrineId, out _, out _, out _, out float2 Shrine))
                    {
                        State.ShrineId = ShrineId;
                        State.Marker = Shrine;
                        AdvanceStep(ref State, Time);
                    }
                    break;
                case 7:
                    if (HeroInside(State.ShrineId, HeroFlat()))
                    {
                        AdvanceStep(ref State, Time);
                    }
                    break;
                case 8:
                    if (TryAction(ref State, ConstructionOperation.Upgrade, out ConstructionRunState Upgraded) &&
                        InRange(Upgraded.LastTargetStructureId, State.CombatFirstId, State.CombatCount))
                    {
                        AdvanceStep(ref State, Time);
                    }
                    break;
                case 9:
                    if (TryNewBuild(ref State, StructureKind.Forge, out int ForgeId, out _, out _, out _, out _))
                    {
                        State.ForgeId = ForgeId;
                        AdvanceStep(ref State, Time);
                    }
                    break;
                case 10:
                    if (TryAction(ref State, ConstructionOperation.ForgeWeapon, out ConstructionRunState Forged) &&
                        Forged.LastTargetStructureId == State.ForgeId)
                    {
                        AdvanceStep(ref State, Time);
                    }
                    break;
                case 11:
                    if (TryAction(ref State, ConstructionOperation.ForgeHealth, out ConstructionRunState Healed) &&
                        Healed.LastTargetStructureId == State.ForgeId)
                    {
                        AdvanceStep(ref State, Time);
                    }
                    break;
                case 12:
                    if (TryAction(ref State, ConstructionOperation.Artillery, out ConstructionRunState Strike))
                    {
                        float2 Point = new float2(Strike.LastStartX, Strike.LastStartZ);
                        if (math.distance(Point, Tuning.FarBank) <= ArtilleryReach)
                        {
                            State.NodeRemaining = 1;
                        }
                        else
                        {
                            Ensure(LessonCost(12));
                        }
                    }
                    bool bReady = Time.ElapsedSeconds - State.StepStartedSeconds >= Tuning.ChapterDelaySeconds;
                    if (State.Spawned == 0 && bReady)
                    {
                        Spawn(ref State, Tracked, Pending, 0, 3, Tuning.FarBank, false);
                    }
                    else if (State.NodeRemaining != 1 && State.Spawned != 0 && CountAlive(Tracked, Enemies, Pending) == 0)
                    {
                        RemoveEnemies(Tracked, Enemies, Pending);
                        State.Spawned = 0;
                    }
                    if (State.NodeRemaining == 1 && State.Spawned != 0)
                    {
                        AdvanceStep(ref State, Time);
                    }
                    break;
                default:
                    int Alive = CountAlive(Tracked, Enemies, Pending);
                    State.Goal = math.max(1, Tracked.Length);
                    State.Progress = Tracked.Length - Alive;
                    if (State.Spawned != 0 && Alive == 0)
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
            if (State.Step == 0)
            {
                return;
            }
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
                Spawn(ref State, Tracked, Pending, 0, 1, Tuning.Ford, true);
            }
            else if (State.Spawned != 0 && Alive == 0)
            {
                RemoveEnemies(Tracked, Enemies, Pending);
                State.Spawned = 0;
            }
            State.Goal = 1;
            State.Progress = 0;
        }

        private void AcceptBuilt(ref TutorialMissionState State, RunSimulationTime Time, StructureKind Kind)
        {
            if (!TryNewBuild(ref State, Kind, out _, out _, out _, out _, out _))
            {
                return;
            }
            AdvanceStep(ref State, Time);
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
            ConstructionEconomyTuning Economy = SystemAPI.HasSingleton<ConstructionEconomyTuning>()
                ? SystemAPI.GetSingleton<ConstructionEconomyTuning>() : default;
            switch (Step)
            {
                case 0: return Price(StructureKind.Wall) * 4;
                case 1: return Price(StructureKind.Sawmill);
                case 3: return Price(StructureKind.Quarry);
                case 4: return Price(StructureKind.IronMine);
                case 5: return Price(StructureKind.Tower);
                case 6: return Price(StructureKind.HealingShrine);
                case 8: return CombatWallUpgradeCost(Economy);
                case 9: return Price(StructureKind.Forge);
                case 10: return Economy.ForgeWeaponCost;
                case 11: return Economy.ForgeHealthCost;
                case 12: return Economy.ArtilleryCost;
                default: return default;
            }
        }

        private ResourceAmounts CombatWallUpgradeCost(ConstructionEconomyTuning Economy)
        {
            TutorialMissionState Mission = SystemAPI.GetSingleton<TutorialMissionState>();
            var Walls = new System.Collections.Generic.List<WallSectionSegment>();
            float HalfExtent = 0.8f;
            foreach (var (Structure, Transform, Health) in SystemAPI.Query<RefRO<StructureInstance>, RefRO<LocalTransform>, RefRO<CombatHealth>>())
            {
                if (Structure.ValueRO.Kind != StructureKind.Wall || Health.ValueRO.Dead != 0 ||
                    !InRange(Structure.ValueRO.StructureId, Mission.CombatFirstId, Mission.CombatCount))
                {
                    continue;
                }
                HalfExtent = Structure.ValueRO.HalfExtent;
                Walls.Add(new WallSectionSegment
                {
                    StructureId = Structure.ValueRO.StructureId,
                    Position = Transform.ValueRO.Position.xz,
                    RotationRadians = Structure.ValueRO.RotationRadians,
                    HalfExtent = HalfExtent,
                    Level = Structure.ValueRO.Level
                });
            }
            if (Walls.Count == 0)
            {
                return Economy.FortificationCost;
            }
            System.Collections.Generic.List<WallSectionSegment> Section = WallSection.Find(Walls, Walls[0].StructureId);
            float Length = 0f;
            foreach (WallSectionSegment Segment in Section)
            {
                Length += Segment.Length;
            }
            return WallSection.Cost(Economy.FortificationCost, Length, HalfExtent * 2f);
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
                case ConstructionOperation.Artillery: return Economy.ArtilleryCost;
                case ConstructionOperation.ForgeWeapon: return Economy.ForgeWeaponCost;
                case ConstructionOperation.ForgeHealth: return Economy.ForgeHealthCost;
                case ConstructionOperation.Upgrade:
                    return StructureKindOf(TargetId) == StructureKind.Wall
                        ? CombatWallUpgradeCost(Economy)
                        : StructureActionRules.Cost(Operation, StructureKindOf(TargetId), Economy);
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
                case TutorialChapter.Buildings:
                    View.PaletteKind = BuildingPalette(State.Step);
                    View.ShowArtillery = (byte)(State.Step == 12 ? 1 : 0);
                    View.ActionMask = BuildingActions(State.Step);
                    BuildingFocus(State, out View.FocusFirstId, out View.FocusCount);
                    View.ShowMarker = (byte)(BuildingShowsMarker(State.Step) ? 1 : 0);
                    if (State.Step == 0)
                    {
                        View.Marker = Tuning.WallSite;
                    }
                    else if (State.Step == 5)
                    {
                        View.Marker = Tuning.TowerSite;
                    }
                    else if (State.Step == 12)
                    {
                        View.Marker = Tuning.FarBank;
                    }
                    if (State.Step == 7)
                    {
                        View.Approach = 1;
                    }
                    break;
                case TutorialChapter.Wave when State.Step == 0:
                    View.AwaitAcknowledge = 1;
                    break;
                case TutorialChapter.Training:
                    View.ShowWheel = (byte)(State.Step == 3 || State.Step == 4 ? 1 : 0);
                    View.TrainingPage = TrainingPage(State.Step);
                    View.AwaitAcknowledge = (byte)(View.TrainingPage != 0 ? 1 : 0);
                    break;
            }
            return View;
        }

        private static bool SamePresentation(TutorialPresentation Left, TutorialPresentation Right)
        {
            return Left.ShowMarker == Right.ShowMarker && Left.ShowGather == Right.ShowGather &&
                Left.PaletteKind == Right.PaletteKind && Left.ShowArtillery == Right.ShowArtillery &&
                Left.ActionMask == Right.ActionMask && Left.ShowWheel == Right.ShowWheel &&
                Left.TrainingPage == Right.TrainingPage && Left.AwaitAcknowledge == Right.AwaitAcknowledge &&
                Left.MoveHint == Right.MoveHint && Left.Approach == Right.Approach &&
                Left.FocusFirstId == Right.FocusFirstId && Left.FocusCount == Right.FocusCount &&
                math.all(Left.Marker == Right.Marker);
        }

        private float2 LessonMarker(TutorialMissionState State, TutorialMissionTuning Tuning)
        {
            switch (State.Step)
            {
                case 0:
                    return Tuning.WallSite;
                case 1:
                    return DepositMarker(ResourceKind.Wood, Tuning.Church);
                case 3:
                    return DepositMarker(ResourceKind.Stone, Tuning.Church);
                case 4:
                    return DepositMarker(ResourceKind.Iron, Tuning.Church);
                case 5:
                    return Tuning.TowerSite;
                case 7:
                    return StructurePosition(State.ShrineId, State.Marker);
                case 12:
                    return Tuning.FarBank;
                default:
                    return State.Marker;
            }
        }

        private static byte BuildingPalette(byte Step)
        {
            switch (Step)
            {
                case 0: return (byte)StructureKind.Wall;
                case 1: return (byte)StructureKind.Sawmill;
                case 3: return (byte)StructureKind.Quarry;
                case 4: return (byte)StructureKind.IronMine;
                case 5: return (byte)StructureKind.Tower;
                case 6: return (byte)StructureKind.HealingShrine;
                case 9: return (byte)StructureKind.Forge;
                default: return 0;
            }
        }

        private static byte BuildingActions(byte Step)
        {
            switch (Step)
            {
                case 8: return TutorialMission.ActionUpgrade;
                case 10: return TutorialMission.ActionForgeWeapon;
                case 11: return TutorialMission.ActionForgeHealth;
                default: return 0;
            }
        }

        private static void BuildingFocus(TutorialMissionState State, out int FirstId, out int Count)
        {
            FirstId = 0;
            Count = 0;
            switch (State.Step)
            {
                case 8:
                    FirstId = State.CombatFirstId;
                    Count = State.CombatCount;
                    break;
                case 10:
                case 11:
                    FirstId = State.ForgeId;
                    Count = State.ForgeId == 0 ? 0 : 1;
                    break;
            }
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

        private static bool BuildingShowsMarker(byte Step)
        {
            return Step == 0 || Step == 1 || Step == 3 || Step == 4 || Step == 5 || Step == 7 || Step == 12;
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

        private bool HeroInside(int StructureId, float2 Hero)
        {
            foreach (var (Structure, Transform, Combat) in SystemAPI.Query<RefRO<StructureInstance>, RefRO<LocalTransform>, RefRO<StructureCombatState>>())
            {
                if (Structure.ValueRO.StructureId != StructureId)
                {
                    continue;
                }
                float Range = Combat.ValueRO.Range > 0 ? Combat.ValueRO.Range : 4f;
                return math.distance(Hero, Transform.ValueRO.Position.xz) <= Range;
            }
            return false;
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

        private long WoodOnGround()
        {
            long Sum = SystemAPI.GetSingleton<RunEconomyState>().Wood;
            Entity Church = FindChurch();
            if (Church == Entity.Null)
            {
                return Sum;
            }
            foreach (ResourcePickup Pickup in EntityManager.GetBuffer<ResourcePickup>(Church))
            {
                if (Pickup.Kind == ResourceKind.Wood)
                {
                    Sum += Pickup.Amount;
                }
            }
            return Sum;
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

        private static bool InRange(int Identifier, int FirstId, int Count)
        {
            return Count > 0 && Identifier >= FirstId && Identifier < FirstId + Count;
        }
    }
}
