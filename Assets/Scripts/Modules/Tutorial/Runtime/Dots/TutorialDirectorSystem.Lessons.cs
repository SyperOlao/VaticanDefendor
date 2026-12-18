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

        // Building steps: 0 a wall on dry ground, 1 a tower. Any accepted placement of that kind completes the step.
        private void RunBuildings(ref TutorialMissionState State, RunSimulationTime Time, TutorialMissionTuning Tuning,
            long Resources, DynamicBuffer<TutorialTrackedEnemy> Tracked)
        {
            if (State.GatherArmed == 0)
            {
                Ensure(LessonCost(State.Step));
                State.Marker = State.Step == 0 ? Tuning.WallSite : Tuning.TowerSite;
                State.GatherArmed = 1;
            }
            if (State.Step == 0)
            {
                if (TryNewBuild(ref State, StructureKind.Wall, out _, out _, out float2 WallStart, out float2 WallEnd, out _))
                {
                    if (math.distance(WallStart, WallEnd) < FordWallLength)
                    {
                        Ensure(LessonCost(0));
                        return;
                    }
                    AdvanceStep(ref State, Time);
                }
                return;
            }
            if (TryNewBuild(ref State, StructureKind.Tower, out _, out _, out _, out _, out _))
            {
                NextChapter(ref State, Tracked, Time, Resources);
            }
        }

        // Step 3 shows the weapon wheel and completes on any switch. Step 4 is the practice wave with that weapon.
        private void RunTraining(ref TutorialMissionState State, Entity Hero, DynamicBuffer<TutorialTrackedEnemy> Tracked,
            DynamicBuffer<WaveSpawnRequest> Pending, RunSimulationTime Time, TutorialMissionTuning Tuning,
            int Alive, int Defeated)
        {
            if (State.Step == 3)
            {
                int Slot = ActiveSlot(Hero);
                if (Slot < 0)
                {
                    return;
                }
                if (State.NodeRemaining < 0)
                {
                    State.NodeRemaining = Slot;
                    return;
                }
                if (Slot != State.NodeRemaining)
                {
                    AdvanceStep(ref State, Time);
                }
                return;
            }
            if (State.Step != 4)
            {
                return;
            }
            bool bReady = State.Failed != 0 || Time.ElapsedSeconds - State.StepStartedSeconds >= Tuning.ChapterDelaySeconds;
            if (State.Spawned == 0)
            {
                if (bReady)
                {
                    for (int Entrance = 0; Entrance < 4; Entrance++)
                    {
                        Spawn(ref State, Tracked, Pending, 0, 1, float2.zero, false, 0);
                    }
                }
                return;
            }
            State.Goal = Tracked.Length;
            State.Progress = Defeated;
            if (Alive == 0)
            {
                AdvanceStep(ref State, Time);
                State.Spawned = 0;
            }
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
            switch (Step)
            {
                case 0: return Price(StructureKind.Wall) * 4;
                case 1: return Price(StructureKind.Tower);
                default: return default;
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
                    View.PaletteKind = (byte)(State.Step == 0 ? StructureKind.Wall : StructureKind.Tower);
                    View.ShowMarker = 1;
                    View.Marker = State.Step == 0 ? Tuning.WallSite : Tuning.TowerSite;
                    break;
                case TutorialChapter.Training:
                    View.ShowWheel = (byte)(State.Step == 3 || State.Step == 4 ? 1 : 0);
                    View.AwaitAcknowledge = (byte)(State.Step != 3 && State.Step != 4 ? 1 : 0);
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

        private int ActiveSlot(Entity Hero)
        {
            if (!EntityManager.HasBuffer<EquippedWeapon>(Hero))
            {
                return -1;
            }
            DynamicBuffer<EquippedWeapon> Weapons = EntityManager.GetBuffer<EquippedWeapon>(Hero);
            if (Weapons.Length == 0)
            {
                return -1;
            }
            int Slot = EntityManager.GetComponentData<HeroActionState>(Hero).ActiveSlot;
            if (Slot < 0 || Slot >= Weapons.Length)
            {
                return 0;
            }
            return Slot;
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
