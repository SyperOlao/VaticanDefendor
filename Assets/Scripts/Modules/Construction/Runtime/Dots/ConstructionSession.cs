using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using VaticanDefendor.Combat;
using VaticanDefendor.Navigation;
using VaticanDefendor.Production;
using VaticanDefendor.RunEconomy;
using VaticanDefendor.Session;

namespace VaticanDefendor.Construction
{
    public static class ConstructionSession
    {
        public static Entity Create(EntityManager entities, ConstructionRunRules rules,
            ConstructionDefinitionRuntime[] definitions)
        {
            if (rules.GridWidth < 3 || rules.GridHeight < 3 || rules.CellSizeMeters <= 0f ||
                rules.MaximumWallCells < 1 || rules.MinimumCommandIntervalSeconds <= 0f ||
                rules.HeroClearanceMeters <= 0f || definitions == null)
                throw new ArgumentException("Construction rules or definitions are invalid.");
            Entity run = entities.CreateEntity(typeof(ConstructionRunRules), typeof(ConstructionRunState));
            entities.SetComponentData(run, rules);
            entities.SetComponentData(run, new ConstructionRunState { NextStructureId = 1 });
            DynamicBuffer<ConstructionDefinitionRuntime> buffer =
                entities.AddBuffer<ConstructionDefinitionRuntime>(run);
            foreach (ConstructionDefinitionRuntime definition in definitions) buffer.Add(definition);
            entities.AddBuffer<OccupiedStructure>(run);
            return run;
        }

        public static ConstructionResultRpc Apply(EntityManager entities, Entity runEntity,
            Entity prefab, Entity navigationEntity, NavigationFlowSystem navigation,
            Entity hero, RunActivityState activity, RunSimulationTime time,
            ref RunEconomyState economy, ConstructionRequest request)
        {
            ConstructionRunState state = entities.GetComponentData<ConstructionRunState>(runEntity);
            var result = new ConstructionResultRpc
            {
                OperationId = request.OperationId,
                WoodAfter = economy.Wood
            };
            if (request.OperationId == 0 || request.OperationId <= state.LastOperationId)
            {
                result.Outcome = ConstructionOutcome.Duplicate;
                if (request.OperationId != 0 && request.OperationId == state.LastOperationId)
                {
                    if (request.Operation == state.LastOperation && request.TargetStructureId == state.LastTargetStructureId &&
                        request.DefinitionId == state.LastDefinitionId &&
                        request.StartX == state.LastStartX && request.StartZ == state.LastStartZ &&
                        request.EndX == state.LastEndX && request.EndZ == state.LastEndZ)
                    {
                        result.Outcome = state.LastOutcome;
                        result.BuiltCount = state.LastBuiltCount;
                        result.WoodAfter = state.LastWoodAfter;
                    }
                    else
                    {
                        result.Outcome = ConstructionOutcome.ConflictingOperation;
                    }
                }
                return result;
            }

            ConstructionRunRules rules = entities.GetComponentData<ConstructionRunRules>(runEntity);
            DynamicBuffer<ConstructionDefinitionRuntime> definitions =
                entities.GetBuffer<ConstructionDefinitionRuntime>(runEntity);
            ConstructionDefinitionRuntime definition = default;
            bool found = false;
            for (int index = 0; index < definitions.Length; index++)
            {
                if (definitions[index].StableId != request.DefinitionId) continue;
                definition = definitions[index];
                found = true;
                break;
            }

            if (activity.Paused != 0 || activity.Terminal != 0 ||
                hero == Entity.Null || !entities.Exists(hero) ||
                entities.GetComponentData<CombatHealth>(hero).Dead != 0)
                result.Outcome = ConstructionOutcome.InactiveRun;
            else if (time.ElapsedSeconds < state.NextAllowedSeconds)
            {
                result.Outcome = ConstructionOutcome.RateLimited;
            }
            else if (request.Operation != ConstructionOperation.Build)
            {
                result.Outcome = StructureActionRules.Apply(entities, runEntity, hero, request, time, ref economy);
                state.NextStructureId = entities.GetComponentData<ConstructionRunState>(runEntity).NextStructureId;
                result.WoodAfter = economy.Wood;
            }
            else if (!found) result.Outcome = ConstructionOutcome.InvalidDefinition;
            else if (time.ElapsedSeconds < state.NextAllowedSeconds)
                result.Outcome = ConstructionOutcome.RateLimited;
            else if (!InBounds(request.StartX, request.StartZ, rules) ||
                     !InBounds(request.EndX, request.EndZ, rules))
                result.Outcome = ConstructionOutcome.OutOfBounds;
            else
            {
                int length = ConstructionGeometry.SegmentCount(new float2(request.StartX, request.StartZ),
                    new float2(request.EndX, request.EndZ), definition.HalfExtentMeters, definition.Kind == StructureKind.Wall);
                if (length > (definition.Kind == StructureKind.Wall ? rules.MaximumWallCells : 1))
                    result.Outcome = ConstructionOutcome.InvalidPath;
                else
                {
                    List<float2> cells = ConstructionGeometry.Positions(new float2(request.StartX, request.StartZ),
                        new float2(request.EndX, request.EndZ), definition.HalfExtentMeters, definition.Kind == StructureKind.Wall);
                    float Rotation = ConstructionGeometry.Rotation(new float2(request.StartX, request.StartZ), new float2(request.EndX, request.EndZ));
                    bool bLevelGround = ConstructionGeometry.UsesLeveledFoundation(definition.Kind);
                    var FoundationHeights = new float[cells.Count];
                    using var ClearedScenery = new NativeList<Entity>(Allocator.Temp);
                    result.Outcome = ResolvePlacement(entities, runEntity, navigationEntity, navigation, hero,
                        rules, definition, cells, Rotation, economy.Resources, ClearedScenery, FoundationHeights);
                    if (result.Outcome == ConstructionOutcome.Built)
                    {
                        ResourceAmounts cost = new ResourceAmounts(definition.WoodPrice, definition.StonePrice, definition.IronPrice) * cells.Count;
                        if (!RunEconomySession.TrySpend(ref economy, cost))
                            throw new InvalidOperationException("Validated construction cost exceeded RunEconomy balance.");
                        DynamicBuffer<OccupiedStructure> occupied = entities.GetBuffer<OccupiedStructure>(runEntity);
                        DynamicBuffer<NavigationObstacleRequest> blockers =
                            entities.GetBuffer<NavigationObstacleRequest>(navigationEntity);
                        var commands = new EntityCommandBuffer(Allocator.Temp);
                        foreach (Entity Scenery in ClearedScenery)
                        {
                            int Identifier = entities.GetComponentData<StructureInstance>(Scenery).StructureId;
                            blockers.Add(new NavigationObstacleRequest { StableId = Identifier, Remove = 1 });
                            commands.DestroyEntity(Scenery);
                        }
                        float2 FoundationExtents = ConstructionGeometry.HalfExtents(definition.Kind, definition.HalfExtentMeters);
                        for (int Index = 0; Index < cells.Count; Index++)
                        {
                            float2 cell = cells[Index];
                            int structureId = state.NextStructureId++;
                            float2 position = CellCenter(cell, rules);
                            Entity instance = commands.Instantiate(prefab);
                            float Height = 0;
                            if (navigation.Map != null)
                            {
                                if (bLevelGround)
                                {
                                    Height = FoundationHeights[Index];
                                    navigation.Map.SetBuildingFoundation(structureId, new BuildingFoundation(position.x, position.y,
                                        FoundationExtents.x, FoundationExtents.y, Rotation, Height));
                                }
                                else
                                {
                                    Height = navigation.Map.Height(position.x, position.y);
                                }
                            }
                            commands.SetComponent(instance, LocalTransform.FromPositionRotation(
                                new float3(position.x, Height, position.y), quaternion.RotateY(Rotation)));
                            var Structure = new StructureInstance
                            {
                                StructureId = structureId,
                                DefinitionId = definition.StableId,
                                HalfExtent = definition.HalfExtentMeters,
                                Level = 1,
                                PaidWood = definition.WoodPrice,
                                PaidStone = definition.StonePrice,
                                PaidIron = definition.IronPrice,
                                Kind = definition.Kind,
                                PlacementHorizontal = cell.x,
                                PlacementVertical = cell.y,
                                RotationRadians = Rotation
                            };
                            commands.SetComponent(instance, Structure);
                            commands.SetComponent(instance, new ProductionSource
                            {
                                Kind = definition.ProductionKind,
                                CycleSeconds = definition.ProductionCycleSeconds,
                                AmountPerCycle = definition.ProductionAmountPerCycle
                            });
                            commands.SetComponent(instance, new CombatHealth { Current = definition.Health, Maximum = definition.Health });
                            commands.SetComponent(instance, new StructureCombatState
                            {
                                Range = definition.AttackRange, Damage = definition.AttackDamage, Interval = definition.AttackInterval,
                                Healing = (byte)(definition.Kind == StructureKind.HealingShrine ? 1 : 0), Level = 1
                            });
                            occupied.Add(new OccupiedStructure
                            {
                                StructureId = structureId,
                                X = cell.x,
                                Z = cell.y,
                                RotationRadians = Rotation,
                                HalfExtentMeters = definition.HalfExtentMeters
                            });
                            blockers.Add(ConstructionGeometry.NavigationObstacle(Structure, position, Entity.Null));
                        }
                        commands.Playback(entities);
                        using (EntityQuery ChestOwner = entities.CreateEntityQuery(typeof(ChurchTag), typeof(IronChest)))
                        {
                            if (ChestOwner.TryGetSingletonEntity<ChurchTag>(out Entity Church))
                            {
                                DynamicBuffer<IronChest> Chests = entities.GetBuffer<IronChest>(Church);
                                float2 Extents = ConstructionGeometry.HalfExtents(definition.Kind, definition.HalfExtentMeters);
                                foreach (float2 Cell in cells)
                                {
                                    RemoveOverlappingChests(Chests, CellCenter(Cell, rules), Extents, Rotation);
                                }
                            }
                        }
                        RunMatchLedger.Find(entities)?.Record(MatchMetric.Built, cells.Count, definition.Kind.ToString().ToLowerInvariant());
                        commands.Dispose();
                        result.BuiltCount = cells.Count;
                        result.WoodAfter = economy.Wood;
                    }
                }
            }

            if (result.Outcome != ConstructionOutcome.RateLimited)
                state.NextAllowedSeconds = time.ElapsedSeconds + rules.MinimumCommandIntervalSeconds;
            state.LastOperationId = request.OperationId;
            state.LastOperation = request.Operation;
            state.LastTargetStructureId = request.TargetStructureId;
            state.LastOutcome = result.Outcome;
            state.LastBuiltCount = result.BuiltCount;
            state.LastWoodAfter = result.WoodAfter;
            state.LastDefinitionId = request.DefinitionId;
            state.LastStartX = request.StartX;
            state.LastStartZ = request.StartZ;
            state.LastEndX = request.EndX;
            state.LastEndZ = request.EndZ;
            entities.SetComponentData(runEntity, state);
            return result;
        }

        public static void RemoveOverlappingChests(DynamicBuffer<IronChest> Chests, float2 Center, float2 Extents, float Rotation)
        {
            // The rear edge includes the lid's full opening sweep.
            const float Front = 0.94f * IronChest.ModelScale;
            const float Rear = 2.31f * IronChest.ModelScale;
            float2 ChestExtents = new float2(1.26f * IronChest.ModelScale, (Front + Rear) * 0.5f);
            for (int Index = Chests.Length - 1; Index >= 0; Index--)
            {
                IronChest Chest = Chests[Index];
                math.sincos(Chest.Rotation, out float Sine, out float Cosine);
                float2 ChestCenter = Chest.Position.xz + new float2(Sine, Cosine) * ((Front - Rear) * 0.5f);
                if (ConstructionGeometry.Overlaps(Center, Extents, Rotation, ChestCenter, ChestExtents, Chest.Rotation))
                {
                    Chests.RemoveAt(Index);
                }
            }
        }

        private static ConstructionOutcome ResolvePlacement(EntityManager Entities, Entity Run, Entity NavigationEntity,
            NavigationFlowSystem Navigation, Entity Hero, ConstructionRunRules Rules, ConstructionDefinitionRuntime Definition,
            List<float2> Cells, float Rotation, ResourceAmounts Resources, NativeList<Entity> ClearedScenery, float[] FoundationHeights)
        {
            float2 HeroPosition = Entities.GetComponentData<LocalTransform>(Hero).Position.xz;
            float2 Extents = ConstructionGeometry.HalfExtents(Definition.Kind, Definition.HalfExtentMeters);
            bool bHeroBlocks = Cells.Exists(Center => ConstructionGeometry.DistanceSquaredToFootprint(
                HeroPosition, Center, Extents, Rotation) < math.square(Rules.HeroClearanceMeters));
            if (!bHeroBlocks)
            {
                return ValidatePlacement(Entities, Run, NavigationEntity, Navigation, Rules, Definition,
                    Cells, Rotation, Resources, ClearedScenery, FoundationHeights);
            }

            float2 Span = Cells[Cells.Count - 1] - Cells[0];
            float LengthSquared = math.lengthsq(Span);
            float2 Away = Cells[0] - HeroPosition;
            float2 Fallback = new float2(0, -1);
            if (LengthSquared > 0.0001f)
            {
                float Along = math.saturate(math.dot(-Away, Span) / LengthSquared);
                Away += Span * Along;
                Fallback = math.normalize(new float2(Span.y, -Span.x));
            }
            else if (Entities.HasComponent<HeroActionState>(Hero))
            {
                Fallback = math.normalizesafe(-Entities.GetComponentData<HeroActionState>(Hero).Facing, Fallback);
            }
            float2 Direction = math.normalizesafe(Away, Fallback);
            float Step = math.clamp(Rules.CellSizeMeters * 0.5f, 0.15f, 0.5f);
            float MaximumOffset = math.length(Extents) + Rules.HeroClearanceMeters + 2;
            float2[] Original = Cells.ToArray();
            ConstructionOutcome Outcome = ConstructionOutcome.Blocked;
            for (float Offset = Step; Offset <= MaximumOffset; Offset += Step)
            {
                bool bClearOfHero = true;
                for (int Index = 0; Index < Cells.Count; Index++)
                {
                    float2 Candidate = math.round((Original[Index] + Direction * Offset) * 100) / 100;
                    Cells[Index] = Candidate;
                    if (ConstructionGeometry.DistanceSquaredToFootprint(HeroPosition, Candidate, Extents, Rotation) <
                        math.square(Rules.HeroClearanceMeters))
                    {
                        bClearOfHero = false;
                    }
                }
                if (!bClearOfHero)
                {
                    continue;
                }

                ClearedScenery.Clear();
                Outcome = ValidatePlacement(Entities, Run, NavigationEntity, Navigation, Rules, Definition,
                    Cells, Rotation, Resources, ClearedScenery, FoundationHeights);
                if (Outcome != ConstructionOutcome.Blocked && Outcome != ConstructionOutcome.Occupied &&
                    Outcome != ConstructionOutcome.OutOfBounds)
                {
                    return Outcome;
                }
            }
            return Outcome;
        }

        private static ConstructionOutcome ValidatePlacement(EntityManager entities, Entity runEntity,
            Entity navigationEntity, NavigationFlowSystem navigation,
            ConstructionRunRules rules, ConstructionDefinitionRuntime definition,
            List<float2> cells, float Rotation, ResourceAmounts resources, NativeList<Entity> ClearedScenery, float[] FoundationHeights)
        {
            NavigationGridConfig grid = entities.GetComponentData<NavigationGridConfig>(navigationEntity);
            DynamicBuffer<NavigationObstacleRequest> pending =
                entities.GetBuffer<NavigationObstacleRequest>(navigationEntity);
            if (navigation.DynamicObstacleCount + pending.Length + cells.Count > grid.MaximumDynamicObstacles ||
                entities.GetComponentData<ConstructionRunState>(runEntity).NextStructureId >
                int.MaxValue - cells.Count)
                return ConstructionOutcome.CapacityReached;
            float2 HalfExtents = ConstructionGeometry.HalfExtents(definition.Kind, definition.HalfExtentMeters);
            bool bLevelGround = ConstructionGeometry.UsesLeveledFoundation(definition.Kind);
            for (int Index = 0; Index < cells.Count; Index++)
            {
                float2 center = CellCenter(cells[Index], rules);
                if (!InBounds(center.x, center.y, rules))
                {
                    return ConstructionOutcome.OutOfBounds;
                }
                if (navigation.Map != null)
                {
                    bool bSupported;
                    if (bLevelGround)
                    {
                        bSupported = navigation.Map.TryGetBuildingFoundation(center.x, center.y, HalfExtents.x, HalfExtents.y, Rotation,
                            out FoundationHeights[Index]);
                    }
                    else
                    {
                        bSupported = navigation.Map.CanSupport(center.x, center.y, HalfExtents.x, HalfExtents.y, Rotation);
                    }
                    if (!bSupported)
                    {
                        return ConstructionOutcome.Blocked;
                    }
                }
                else if (!navigation.IsStaticWalkable(center))
                {
                    return ConstructionOutcome.Blocked;
                }
            }
            using (EntityQuery Structures = entities.CreateEntityQuery(typeof(StructureInstance), typeof(CombatHealth), typeof(LocalTransform)))
            using (NativeArray<Entity> StructuresPresent = Structures.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity StructureEntity in StructuresPresent)
                {
                    if (entities.GetComponentData<CombatHealth>(StructureEntity).Dead != 0)
                    {
                        continue;
                    }
                    StructureInstance Structure = entities.GetComponentData<StructureInstance>(StructureEntity);
                    if (Structure.Kind == StructureKind.Artillery)
                    {
                        continue;
                    }
                    float2 StructurePosition = entities.GetComponentData<LocalTransform>(StructureEntity).Position.xz;
                    if (ConstructionGeometry.CanClearForConstruction(Structure.Kind))
                    {
                        foreach (float2 Cell in cells)
                        {
                            if (ConstructionGeometry.DistanceSquaredToFootprint(StructurePosition, CellCenter(Cell, rules), HalfExtents, Rotation)
                                < math.square(Structure.HalfExtent))
                            {
                                ClearedScenery.Add(StructureEntity);
                                break;
                            }
                        }
                        continue;
                    }
                    float2 StructureExtents = ConstructionGeometry.HalfExtents(Structure.Kind, Structure.HalfExtent);
                    foreach (float2 Cell in cells)
                    {
                        if (ConstructionGeometry.Overlaps(CellCenter(Cell, rules), HalfExtents, Rotation,
                            StructurePosition, StructureExtents, Structure.RotationRadians))
                        {
                            return ConstructionOutcome.Occupied;
                        }
                    }
                }
            }
            ResourceAmounts cost = new ResourceAmounts(definition.WoodPrice, definition.StonePrice, definition.IronPrice) * cells.Count;
            return resources.Covers(cost) ? ConstructionOutcome.Built : ConstructionOutcome.InsufficientResources;
        }

        private static bool InBounds(float Horizontal, float Vertical, ConstructionRunRules Rules)
        {
            return math.isfinite(Horizontal) && math.isfinite(Vertical) &&
                math.abs(Horizontal) <= Rules.GridWidth * Rules.CellSizeMeters * 0.5f &&
                math.abs(Vertical) <= Rules.GridHeight * Rules.CellSizeMeters * 0.5f;
        }

        private static float2 CellCenter(float2 Position, ConstructionRunRules Rules)
        {
            return Position;
        }
    }
}
