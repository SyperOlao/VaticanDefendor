using Unity.NetCode;
using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using Unity.Profiling;
using VaticanDefendor.Session;

namespace VaticanDefendor.Navigation
{
    public struct NavigationGridConfig : IComponentData
    {
        public int Width;
        public int Height;
        public float CellSizeMeters;
        public int FlowCellsPerTick;
        public float GoalRefreshSeconds;
        public float GoalMoveThresholdMeters;
        public int MaximumDynamicObstacles;
    }

    public struct NavigationGoalRequest : IComponentData
    {
        public Entity Target;
        public float2 Position;
        public byte Active;
    }

    public struct NavigationGoal : IComponentData
    {
        [GhostField] public Entity Target;
        [GhostField] public float2 Position;
        [GhostField] public float StoppingDistanceMeters;
        [GhostField] public byte Active;
    }

    public struct NavigationSteering : IComponentData
    {
        public Entity Target;
        public float2 Direction;
        public uint FlowVersion;
    }

    // Construction submits upserts/removals here. Navigation owns the resulting occupancy.
    public struct NavigationObstacleRequest : IBufferElementData
    {
        public int StableId;
        public Entity Owner;
        public float2 Center;
        public float RadiusMeters;
        public float BoxHalfWidthMeters;
        public float RotationRadians;
        public byte Remove;
    }

    internal struct NavigationDynamicObstacle
    {
        public int StableId;
        public Entity Owner;
        public float2 Center;
        public float RadiusMeters;
        public float BoxHalfWidthMeters;
        public float RotationRadians;
    }

    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation | WorldSystemFilterFlags.ClientSimulation)]
    [UpdateInGroup(typeof(PredictedSimulationSystemGroup))]
    public partial class NavigationFlowSystem : SystemBase
    {
        private static readonly ProfilerMarker OccupancyMarker = new ProfilerMarker("VaticanDefendor.Navigation.RebuildOccupancy");
        private NativeArray<byte> _staticBlocked;
        private NativeArray<byte> _blocked;
        private NativeArray<byte> _blockedWithoutBuildings;
        private NativeArray<Entity> CellObstacleOwners;
        private NativeArray<byte> CellMultipleObstacleOwners;
        private NativeArray<int> _activeDistances;
        private NativeArray<int> _workingDistances;
        private NativeArray<int> _queue;
        private NativeList<NavigationDynamicObstacle> _dynamicObstacles;
        private Entity _configEntity;
        private int _head;
        private int _tail;
        private int _workingGoal;
        private int _activeGoal;
        private bool _building;
        private bool _hasField;
        private bool _dirty;
        private double _nextGoalRefresh;
        private float2 _lastGoalPosition;
        private uint _version;
        private readonly List<RouteField> _routes = new List<RouteField>();
        private int _routeCount;
        private int[] _routeQueue;
        private uint OccupancyVersion;
        private NavigationGridConfig GridConfiguration;

        private sealed class RouteField
        {
            public float2 Goal;
            public float StoppingDistance;
            public bool StaticOnly;
            public Entity Target;
            public int[] Distances;
            public uint OccupancyVersion;
            public bool Valid;
        }

        protected override void OnCreate()
        {
            RequireForUpdate<NavigationGridConfig>();
            RequireForUpdate<RunSimulationTime>();
        }

        public void Initialize(NavigationGridConfig config, float3[] staticObstacles)
        {
            Map = VaticanDefendor.Maps.RiverMapAccess.Get(EntityManager);
            if (Map != null)
            {
                config.Width = 129;
                config.Height = 129;
                config.CellSizeMeters = Map.WidthMeters / 128;
                config.MaximumDynamicObstacles = 512;
                config.FlowCellsPerTick = 4096;
                staticObstacles = Array.Empty<float3>();
            }
            if (_blocked.IsCreated || config.Width < 3 || config.Height < 3 ||
                config.CellSizeMeters <= 0f || config.FlowCellsPerTick < 1 ||
                config.MaximumDynamicObstacles < 1 || staticObstacles == null)
                throw new ArgumentException("Navigation grid initialization is invalid.");
            int cells = checked(config.Width * config.Height);
            GridConfiguration = config;
            _routeQueue = new int[cells];
            _staticBlocked = new NativeArray<byte>(cells, Allocator.Persistent);
            _blocked = new NativeArray<byte>(cells, Allocator.Persistent);
            _blockedWithoutBuildings = new NativeArray<byte>(cells, Allocator.Persistent);
            CellObstacleOwners = new NativeArray<Entity>(cells, Allocator.Persistent);
            CellMultipleObstacleOwners = new NativeArray<byte>(cells, Allocator.Persistent);
            _activeDistances = new NativeArray<int>(cells, Allocator.Persistent);
            _workingDistances = new NativeArray<int>(cells, Allocator.Persistent);
            _queue = new NativeArray<int>(cells, Allocator.Persistent);
            _dynamicObstacles = new NativeList<NavigationDynamicObstacle>(Allocator.Persistent);
            _configEntity = EntityManager.CreateEntity(typeof(NavigationGridConfig),
                typeof(NavigationGoalRequest));
            EntityManager.SetComponentData(_configEntity, config);
            EntityManager.AddBuffer<NavigationObstacleRequest>(_configEntity);
            if (Map != null)
            {
                for (int Index = 0; Index < cells; Index++)
                {
                    float2 Center = CellCenter(config, Index);
                    if (!Map.CanTraverseCell(Center.x, Center.y, config.CellSizeMeters))
                    {
                        _staticBlocked[Index] = 1;
                    }
                }
            }
            foreach (float3 obstacle in staticObstacles)
            {
                MarkCircle(_staticBlocked, config, obstacle.xy, obstacle.z);
            }
            CopyBlocked(config);
            _activeGoal = -1;
            _dirty = true;
        }

        protected override void OnUpdate()
        {
            NavigationGridConfig config = SystemAPI.GetSingleton<NavigationGridConfig>();
            GridConfiguration = config;
            RunSimulationTime time = SystemAPI.GetSingleton<RunSimulationTime>();
            DynamicBuffer<NavigationObstacleRequest> requests =
                EntityManager.GetBuffer<NavigationObstacleRequest>(_configEntity);
            if (requests.Length > 0)
            {
                ApplyRequests(config, requests);
                requests.Clear();
            }

            NavigationGoalRequest goal = SystemAPI.GetSingleton<NavigationGoalRequest>();
            if (goal.Active != 0 && time.ElapsedSeconds >= _nextGoalRefresh &&
                (!_building && (_dirty || !_hasField ||
                 _hasField && math.distancesq(goal.Position, _lastGoalPosition) >=
                 config.GoalMoveThresholdMeters * config.GoalMoveThresholdMeters)))
            {
                int goalCell = NearestWalkableIndex(config, goal.Position);
                BeginBuild(goalCell);
                _lastGoalPosition = goal.Position;
                _nextGoalRefresh = time.ElapsedSeconds + config.GoalRefreshSeconds;
                _dirty = false;
            }
            if (_building) AdvanceBuild(config, config.FlowCellsPerTick);

            _routeCount = 0;
            foreach (var (Steering, Goal, Position) in
                SystemAPI.Query<RefRW<NavigationSteering>, RefRO<NavigationGoal>, RefRO<LocalTransform>>().WithAll<Simulate>())
            {
                Steering.ValueRW.Target = Entity.Null;
                Steering.ValueRW.Direction = float2.zero;
                Steering.ValueRW.FlowVersion = _version;
                if (Goal.ValueRO.Active == 0)
                {
                    continue;
                }
                float2 Origin = Position.ValueRO.Position.xz;
                if (TryNavigate(config, Origin, Goal.ValueRO.Position, Goal.ValueRO.StoppingDistanceMeters, Goal.ValueRO.Target,
                    out float2 Direction, out Entity Target))
                {
                    Steering.ValueRW.Direction = Direction;
                    Steering.ValueRW.Target = Target;
                    continue;
                }
                if (goal.Active != 0 && goal.Target != Entity.Null && goal.Target != Goal.ValueRO.Target &&
                    TryNavigate(config, Origin, goal.Position, Goal.ValueRO.StoppingDistanceMeters, goal.Target, out Direction, out Target))
                {
                    Steering.ValueRW.Direction = Direction;
                    Steering.ValueRW.Target = Target;
                }
            }
        }

        private bool TryNavigate(NavigationGridConfig Configuration, float2 Origin, float2 Goal, float StoppingDistance,
            Entity Target, out float2 Direction, out Entity Destination)
        {
            Destination = Target;
            if (TryRoute(Configuration, Origin, Goal, StoppingDistance, Target, out Direction))
            {
                return true;
            }
            if (TryFindBlocker(Configuration, Origin, Goal, Configuration.CellSizeMeters, out NavigationDynamicObstacle Blocker) &&
                TryRoute(Configuration, Origin, Blocker.Center, StoppingDistance, Blocker.Owner, out Direction))
            {
                Destination = Blocker.Owner;
                return true;
            }
            return false;
        }

        public bool HasClearApproach(float2 Origin, float2 Target, Entity IgnoredTarget)
        {
            int Steps = (int)math.ceil(math.distance(Origin, Target) / 0.25f);
            for (int Step = 1; Step < Steps; Step++)
            {
                if (!IsWalkableIgnoring(math.lerp(Origin, Target, (float)Step / Steps), IgnoredTarget))
                {
                    return false;
                }
            }
            return true;
        }

        public void CollectWaveSpawnCandidates(float2 Church, float2 Hero, float MinimumHeroDistance, NativeList<float2> Candidates)
        {
            if (Map == null || !_staticBlocked.IsCreated)
            {
                return;
            }
            NavigationGridConfig Configuration = GridConfiguration;
            int PreviousRouteCount = _routeCount;
            RouteField TerrainRoute = GetRouteField(Configuration, Church, Configuration.CellSizeMeters, true);
            float MinimumHeroDistanceSquared = MinimumHeroDistance * MinimumHeroDistance;
            for (int Index = 0; Index < _blocked.Length; Index++)
            {
                if (_blocked[Index] != 0 || TerrainRoute.Distances[Index] == int.MaxValue)
                {
                    continue;
                }
                float2 Position = CellCenter(Configuration, Index);
                if (math.distancesq(Position, Hero) >= MinimumHeroDistanceSquared &&
                    Map.Height(Position.x, Position.y) > Map.WaterLevel + 0.05f)
                {
                    Candidates.Add(Position);
                }
            }
            _routeCount = PreviousRouteCount;
        }

        private RouteField GetRouteField(NavigationGridConfig Configuration, float2 Goal, float StoppingDistance, bool StaticOnly, Entity Target = default)
        {
            for (int Index = 0; Index < _routes.Count; Index++)
            {
                RouteField Existing = _routes[Index];
                if (Existing.Valid && math.all(Existing.Goal == Goal) && Existing.StoppingDistance == StoppingDistance &&
                    Existing.StaticOnly == StaticOnly && Existing.Target == Target &&
                    (StaticOnly || Existing.OccupancyVersion == OccupancyVersion))
                {
                    if (Index >= _routeCount)
                    {
                        _routes[Index] = _routes[_routeCount];
                        _routes[_routeCount++] = Existing;
                    }
                    return Existing;
                }
            }
            if (_routeCount == _routes.Count)
            {
                _routes.Add(new RouteField { Distances = new int[_blocked.Length] });
            }
            RouteField Field = _routes[_routeCount++];
            Field.Goal = Goal;
            Field.StoppingDistance = StoppingDistance;
            Field.StaticOnly = StaticOnly;
            Field.Target = Target;
            Field.OccupancyVersion = OccupancyVersion;
            Field.Valid = true;
            NativeArray<byte> Blocked = _blocked;
            if (StaticOnly)
            {
                Blocked = _staticBlocked;
            }
            int Head = 0;
            int Tail = 0;
            for (int Index = 0; Index < Field.Distances.Length; Index++)
            {
                Field.Distances[Index] = int.MaxValue;
                if (Blocked[Index] == 0 && math.distancesq(CellCenter(Configuration, Index), Goal) <= StoppingDistance * StoppingDistance &&
                    (StaticOnly || HasClearApproach(CellCenter(Configuration, Index), Goal, Target)))
                {
                    Field.Distances[Index] = 0;
                    _routeQueue[Tail++] = Index;
                }
            }
            while (Head < Tail)
            {
                int Current = _routeQueue[Head++];
                int Horizontal = Current % Configuration.Width;
                int Vertical = Current / Configuration.Width;
                if (Horizontal > 0)
                {
                    VisitRoute(Current - 1, Current, Field, Blocked, ref Tail);
                }
                if (Horizontal + 1 < Configuration.Width)
                {
                    VisitRoute(Current + 1, Current, Field, Blocked, ref Tail);
                }
                if (Vertical > 0)
                {
                    VisitRoute(Current - Configuration.Width, Current, Field, Blocked, ref Tail);
                }
                if (Vertical + 1 < Configuration.Height)
                {
                    VisitRoute(Current + Configuration.Width, Current, Field, Blocked, ref Tail);
                }
            }
            return Field;
        }

        private void VisitRoute(int Candidate, int Current, RouteField Field, NativeArray<byte> Blocked, ref int Tail)
        {
            if (Blocked[Candidate] != 0 || Field.Distances[Candidate] != int.MaxValue)
            {
                return;
            }
            Field.Distances[Candidate] = Field.Distances[Current] + 1;
            _routeQueue[Tail++] = Candidate;
        }

        private bool TryRoute(NavigationGridConfig Configuration, float2 Origin, float2 Goal, float StoppingDistance, Entity Target, out float2 Direction)
        {
            Direction = float2.zero;
            bool bClearApproach = HasClearApproach(Origin, Goal, Target);
            if (math.distancesq(Origin, Goal) <= StoppingDistance * StoppingDistance && bClearApproach)
            {
                return true;
            }
            int Start = ToIndex(Configuration, Origin);
            if (Start < 0)
            {
                return false;
            }
            if (bClearApproach)
            {
                Direction = math.normalizesafe(Goal - Origin);
                return true;
            }
            RouteField Field = GetRouteField(Configuration, Goal, StoppingDistance, false, Target);
            if (Field.Distances[Start] == int.MaxValue)
            {
                return false;
            }
            if (Field.Distances[Start] == 0)
            {
                Direction = math.normalizesafe(CellCenter(Configuration, Start) - Origin);
                return true;
            }
            int Next = NextRouteCell(Configuration, Start, Field);
            if (Next < 0)
            {
                return false;
            }
            Direction = math.normalizesafe(CellCenter(Configuration, Next) - Origin);
            return true;
        }

        private static int NextRouteCell(NavigationGridConfig Configuration, int Current, RouteField Field)
        {
            int Best = -1;
            int Distance = Field.Distances[Current];
            int Horizontal = Current % Configuration.Width;
            int Vertical = Current / Configuration.Width;
            void ChooseRoute(int Candidate)
            {
                if (Field.Distances[Candidate] < Distance)
                {
                    Best = Candidate;
                    Distance = Field.Distances[Candidate];
                }
            }
            if (Horizontal > 0)
            {
                ChooseRoute(Current - 1);
            }
            if (Horizontal + 1 < Configuration.Width)
            {
                ChooseRoute(Current + 1);
            }
            if (Vertical > 0)
            {
                ChooseRoute(Current - Configuration.Width);
            }
            if (Vertical + 1 < Configuration.Height)
            {
                ChooseRoute(Current + Configuration.Width);
            }
            return Best;
        }

        private bool TryFindBlocker(NavigationGridConfig Configuration, float2 Origin, float2 Goal, float StoppingDistance,
            out NavigationDynamicObstacle Blocker)
        {
            Blocker = default;
            int Current = ToIndex(Configuration, Origin);
            if (Current < 0)
            {
                return false;
            }
            RouteField Field = GetRouteField(Configuration, Goal, StoppingDistance, true);
            if (Field.Distances[Current] == int.MaxValue)
            {
                return false;
            }
            while (Field.Distances[Current] > 0)
            {
                int Next = NextRouteCell(Configuration, Current, Field);
                if (Next < 0)
                {
                    return false;
                }
                if (_blocked[Next] != 0)
                {
                    float2 Center = CellCenter(Configuration, Next);
                    foreach (NavigationDynamicObstacle Candidate in _dynamicObstacles)
                    {
                        if (Candidate.Owner != Entity.Null && InsideObstacleCell(Center, Candidate, Configuration.CellSizeMeters))
                        {
                            Blocker = Candidate;
                            return true;
                        }
                    }
                    return false;
                }
                Current = Next;
            }
            return false;
        }

        public bool IsStaticWalkable(float2 Position)
        {
            if (!_staticBlocked.IsCreated)
            {
                return false;
            }
            NavigationGridConfig Configuration = GridConfiguration;
            int Index = ToIndex(Configuration, Position);
            return Index >= 0 && _staticBlocked[Index] == 0;
        }

        public bool IsWalkable(float2 position)
        {
            if (!_blocked.IsCreated) return false;
            NavigationGridConfig config = GridConfiguration;
            int index = ToIndex(config, position);
            return index >= 0 && _blocked[index] == 0;
        }

        public bool CanHeroLand(float2 Position)
        {
            if (!IsStaticWalkable(Position))
            {
                return false;
            }
            foreach (NavigationDynamicObstacle Obstacle in _dynamicObstacles)
            {
                float2 Offset = Position - Obstacle.Center;
                if (Obstacle.BoxHalfWidthMeters > 0)
                {
                    float2 Extents = new float2(Obstacle.BoxHalfWidthMeters, Obstacle.RadiusMeters) + 0.2f;
                    math.sincos(Obstacle.RotationRadians, out float Sine, out float Cosine);
                    if (math.all(math.abs(ToLocal(Offset, Sine, Cosine)) <= Extents))
                    {
                        return false;
                    }
                }
                else if (math.lengthsq(Offset) <= math.square(Obstacle.RadiusMeters))
                {
                    return false;
                }
            }
            return true;
        }

        public bool CanHeroMove(float2 Start, float2 End)
        {
            const float BuildingContactClearance = 0.2f;
            if (!_blockedWithoutBuildings.IsCreated)
            {
                return false;
            }
            NavigationGridConfig Configuration = GridConfiguration;
            int Index = ToIndex(Configuration, End);
            if (Index < 0 || _blockedWithoutBuildings[Index] != 0)
            {
                return false;
            }
            float2 PathCenter = (Start + End) * 0.5f;
            float2 PathExtents = math.abs(End - Start) * 0.5f;
            foreach (NavigationDynamicObstacle Obstacle in _dynamicObstacles)
            {
                if (Obstacle.BoxHalfWidthMeters <= 0)
                {
                    continue;
                }
                float2 Extents = new float2(Obstacle.BoxHalfWidthMeters, Obstacle.RadiusMeters) + BuildingContactClearance;
                if (math.any(math.abs(PathCenter - Obstacle.Center) > PathExtents + math.csum(Extents)))
                {
                    continue;
                }
                math.sincos(Obstacle.RotationRadians, out float Sine, out float Cosine);
                float2 LocalStart = ToLocal(Start - Obstacle.Center, Sine, Cosine);
                float2 LocalEnd = ToLocal(End - Obstacle.Center, Sine, Cosine);
                float2 DistanceToFace = Extents - math.abs(LocalStart);
                if (math.all(DistanceToFace >= 0))
                {
                    int Axis = 0;
                    if (DistanceToFace.y < DistanceToFace.x)
                    {
                        Axis = 1;
                    }
                    if (math.abs(LocalEnd[Axis]) > math.abs(LocalStart[Axis]) &&
                        LocalStart[Axis] * LocalEnd[Axis] >= 0)
                    {
                        continue;
                    }
                    return false;
                }
                float2 HalfTravel = (LocalEnd - LocalStart) * 0.5f;
                float2 Midpoint = LocalStart + HalfTravel;
                if (math.all(math.abs(Midpoint) <= Extents + math.abs(HalfTravel)) &&
                    math.abs(HalfTravel.x * Midpoint.y - HalfTravel.y * Midpoint.x) <= math.dot(math.abs(HalfTravel.yx), Extents))
                {
                    return false;
                }
            }
            return true;
        }

        public bool IsWalkableIgnoring(float2 Position, Entity IgnoredTarget)
        {
            NavigationGridConfig Configuration = GridConfiguration;
            int Index = ToIndex(Configuration, Position);
            if (Index < 0 || _staticBlocked[Index] != 0)
            {
                return false;
            }
            if (_blocked[Index] == 0)
            {
                return true;
            }
            if (IgnoredTarget == Entity.Null)
            {
                return false;
            }
            return CellMultipleObstacleOwners[Index] == 0 && CellObstacleOwners[Index] == IgnoredTarget;
        }

        public float2 NearestWalkable(float2 position)
        {
            NavigationGridConfig config = GridConfiguration;
            int index = NearestWalkableIndex(config, position);
            return index < 0 ? position : CellCenter(config, index);
        }

        public uint FlowVersion => _version;
        public RiverMapConfiguration Map { get; private set; }
        public int DynamicObstacleCount => _dynamicObstacles.IsCreated ? _dynamicObstacles.Length : 0;

        private void ApplyRequests(NavigationGridConfig config, DynamicBuffer<NavigationObstacleRequest> requests)
        {
            for (int requestIndex = 0; requestIndex < requests.Length; requestIndex++)
            {
                NavigationObstacleRequest request = requests[requestIndex];
                if (request.StableId <= 0) throw new InvalidOperationException("Navigation obstacle StableId must be positive.");
                int found = -1;
                for (int index = 0; index < _dynamicObstacles.Length; index++)
                    if (_dynamicObstacles[index].StableId == request.StableId) { found = index; break; }
                if (request.Remove != 0)
                {
                    if (found >= 0) _dynamicObstacles.RemoveAtSwapBack(found);
                }
                else
                {
                    if (!math.all(math.isfinite(request.Center)) ||
                        !math.isfinite(request.RadiusMeters) || request.RadiusMeters <= 0f ||
                        !math.isfinite(request.BoxHalfWidthMeters) || request.BoxHalfWidthMeters < 0f)
                        throw new InvalidOperationException($"Navigation obstacle {request.StableId} has invalid geometry.");
                    var obstacle = new NavigationDynamicObstacle
                    {
                        StableId = request.StableId,
                        Owner = request.Owner,
                        Center = request.Center,
                        RadiusMeters = request.RadiusMeters,
                        BoxHalfWidthMeters = request.BoxHalfWidthMeters,
                        RotationRadians = request.RotationRadians
                    };
                    if (found >= 0)
                    {
                        if (obstacle.Owner == Entity.Null)
                        {
                            obstacle.Owner = _dynamicObstacles[found].Owner;
                        }
                        _dynamicObstacles[found] = obstacle;
                    }
                    else
                    {
                        if (_dynamicObstacles.Length >= config.MaximumDynamicObstacles)
                            throw new InvalidOperationException("Navigation dynamic obstacle capacity exceeded.");
                        _dynamicObstacles.Add(obstacle);
                    }
                }
            }
            CopyBlocked(config);
            _building = false;
            _hasField = false;
            _dirty = true;
            _nextGoalRefresh = 0d;
        }

        private void CopyBlocked(NavigationGridConfig config)
        {
            using var Scope = OccupancyMarker.Auto();
            OccupancyVersion++;
            for (int Index = 0; Index < CellObstacleOwners.Length; Index++)
            {
                CellObstacleOwners[Index] = Entity.Null;
                CellMultipleObstacleOwners[Index] = 0;
            }
            NativeArray<byte>.Copy(_staticBlocked, _blockedWithoutBuildings);
            foreach (NavigationDynamicObstacle Obstacle in _dynamicObstacles)
            {
                if (Obstacle.BoxHalfWidthMeters == 0)
                {
                    MarkBox(_blockedWithoutBuildings, config, Obstacle);
                }
            }
            NativeArray<byte>.Copy(_blockedWithoutBuildings, _blocked);
            foreach (NavigationDynamicObstacle Obstacle in _dynamicObstacles)
            {
                if (Obstacle.BoxHalfWidthMeters > 0)
                {
                    MarkBox(_blocked, config, Obstacle);
                }
            }
        }

        private static float2 ToLocal(float2 Offset, float Sine, float Cosine)
        {
            return new float2(Offset.x * Cosine - Offset.y * Sine, Offset.x * Sine + Offset.y * Cosine);
        }

        private static void RasterExtents(NavigationDynamicObstacle Obstacle, float CellSize, float Sine, float Cosine,
            out float2 LocalExtents, out float2 WorldExtents)
        {
            float2 AbsoluteRotation = math.abs(new float2(Cosine, Sine));
            if (Obstacle.BoxHalfWidthMeters > 0)
            {
                float2 Extents = new float2(Obstacle.BoxHalfWidthMeters, Obstacle.RadiusMeters);
                float CellHalfExtent = CellSize * 0.5f;
                LocalExtents = Extents + CellHalfExtent * math.csum(AbsoluteRotation);
                WorldExtents = new float2(math.dot(Extents, AbsoluteRotation), math.dot(Extents, AbsoluteRotation.yx)) + CellHalfExtent;
            }
            else
            {
                LocalExtents = new float2(Obstacle.RadiusMeters + CellSize * 0.35f);
                WorldExtents = new float2(LocalExtents.x * math.csum(AbsoluteRotation));
            }
        }

        private static bool InsideObstacleCell(float2 Position, NavigationDynamicObstacle Obstacle, float CellSize)
        {
            math.sincos(Obstacle.RotationRadians, out float Sine, out float Cosine);
            RasterExtents(Obstacle, CellSize, Sine, Cosine, out float2 LocalExtents, out float2 WorldExtents);
            float2 Offset = Position - Obstacle.Center;
            return math.all(math.abs(Offset) <= WorldExtents) && math.all(math.abs(ToLocal(Offset, Sine, Cosine)) <= LocalExtents);
        }

        private void MarkBox(NativeArray<byte> Grid, NavigationGridConfig Configuration, NavigationDynamicObstacle Obstacle)
        {
            math.sincos(Obstacle.RotationRadians, out float Sine, out float Cosine);
            RasterExtents(Obstacle, Configuration.CellSizeMeters, Sine, Cosine, out float2 LocalExtents, out float2 WorldExtents);
            int2 GridCenter = new int2(Configuration.Width / 2, Configuration.Height / 2);
            int2 Minimum = math.max((int2)math.floor((Obstacle.Center - WorldExtents) / Configuration.CellSizeMeters) + GridCenter, 0);
            int2 Maximum = math.min((int2)math.ceil((Obstacle.Center + WorldExtents) / Configuration.CellSizeMeters) + GridCenter,
                new int2(Configuration.Width - 1, Configuration.Height - 1));
            for (int Vertical = Minimum.y; Vertical <= Maximum.y; Vertical++)
            {
                for (int Horizontal = Minimum.x; Horizontal <= Maximum.x; Horizontal++)
                {
                    float2 Offset = new float2(Horizontal - GridCenter.x, Vertical - GridCenter.y) * Configuration.CellSizeMeters - Obstacle.Center;
                    if (math.all(math.abs(Offset) <= WorldExtents) && math.all(math.abs(ToLocal(Offset, Sine, Cosine)) <= LocalExtents))
                    {
                        int Index = Horizontal + Vertical * Configuration.Width;
                        if (Grid[Index] == 0)
                        {
                            CellObstacleOwners[Index] = Obstacle.Owner;
                        }
                        else if (CellObstacleOwners[Index] != Obstacle.Owner)
                        {
                            CellMultipleObstacleOwners[Index] = 1;
                        }
                        Grid[Index] = 1;
                    }
                }
            }
        }

        private static void MarkCircle(NativeArray<byte> grid, NavigationGridConfig config,
            float2 center, float radius)
        {
            for (int Index = 0; Index < grid.Length; Index++)
            {
                float2 Distance = math.max(math.abs(CellCenter(config, Index) - center) - config.CellSizeMeters * 0.5f, 0);
                if (math.lengthsq(Distance) <= radius * radius)
                {
                    grid[Index] = 1;
                }
            }
        }

        private void BeginBuild(int goalCell)
        {
            _head = 0;
            _tail = 0;
            _workingGoal = goalCell;
            for (int index = 0; index < _workingDistances.Length; index++)
                _workingDistances[index] = int.MaxValue;
            if (goalCell < 0)
            {
                _building = false;
                _hasField = false;
                return;
            }
            _workingDistances[goalCell] = 0;
            _queue[_tail++] = goalCell;
            _building = true;
        }

        private void AdvanceBuild(NavigationGridConfig config, int budget)
        {
            int processed = 0;
            while (_head < _tail && processed++ < budget)
            {
                int cell = _queue[_head++];
                int x = cell % config.Width;
                int z = cell / config.Width;
                if (x > 0) Visit(cell - 1, cell);
                if (x + 1 < config.Width) Visit(cell + 1, cell);
                if (z > 0) Visit(cell - config.Width, cell);
                if (z + 1 < config.Height) Visit(cell + config.Width, cell);
            }
            if (_head == _tail)
            {
                (_activeDistances, _workingDistances) = (_workingDistances, _activeDistances);
                _activeGoal = _workingGoal;
                _building = false;
                _hasField = true;
                _version++;
            }
        }

        private void Visit(int neighbor, int source)
        {
            if (_blocked[neighbor] != 0 || _workingDistances[neighbor] != int.MaxValue) return;
            _workingDistances[neighbor] = _workingDistances[source] + 1;
            _queue[_tail++] = neighbor;
        }

        private int NearestWalkableIndex(NavigationGridConfig config, float2 position)
        {
            int nearest = -1;
            float distance = float.MaxValue;
            for (int index = 0; index < _blocked.Length; index++)
            {
                if (_blocked[index] != 0) continue;
                float candidate = math.distancesq(position, CellCenter(config, index));
                if (candidate < distance) { distance = candidate; nearest = index; }
            }
            return nearest;
        }

        private static int ToIndex(NavigationGridConfig config, float2 position)
        {
            int x = (int)math.round(position.x / config.CellSizeMeters) + config.Width / 2;
            int z = (int)math.round(position.y / config.CellSizeMeters) + config.Height / 2;
            return x < 0 || z < 0 || x >= config.Width || z >= config.Height
                ? -1 : x + z * config.Width;
        }

        private static float2 CellCenter(NavigationGridConfig config, int index) =>
            new float2((index % config.Width - config.Width / 2) * config.CellSizeMeters,
                (index / config.Width - config.Height / 2) * config.CellSizeMeters);

        protected override void OnDestroy()
        {
            if (_staticBlocked.IsCreated) _staticBlocked.Dispose();
            if (_blocked.IsCreated) _blocked.Dispose();
            if (_blockedWithoutBuildings.IsCreated)
            {
                _blockedWithoutBuildings.Dispose();
            }
            if (CellObstacleOwners.IsCreated)
            {
                CellObstacleOwners.Dispose();
                CellMultipleObstacleOwners.Dispose();
            }
            if (_activeDistances.IsCreated) _activeDistances.Dispose();
            if (_workingDistances.IsCreated) _workingDistances.Dispose();
            if (_queue.IsCreated) _queue.Dispose();
            if (_dynamicObstacles.IsCreated) _dynamicObstacles.Dispose();
        }
    }
}
