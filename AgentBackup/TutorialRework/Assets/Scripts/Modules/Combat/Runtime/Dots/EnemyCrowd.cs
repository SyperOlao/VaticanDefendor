using System;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.NetCode;
using Unity.Transforms;
using VaticanDefendor.Navigation;

namespace VaticanDefendor.Combat
{
    public struct EnemyCrowd : IDisposable
    {
        public const float BodyDiameterMeters = 1f;
        private const float ContactClearanceMeters = 0.002f;
        private EntityManager Entities;
        private NativeParallelMultiHashMap<int2, Entity> Cells;

        public EnemyCrowd(EntityManager Entities, NativeArray<Entity> Candidates)
        {
            this.Entities = Entities;
            Cells = new NativeParallelMultiHashMap<int2, Entity>(math.max(1, Candidates.Length), Allocator.Temp);
            foreach (Entity Candidate in Candidates)
            {
                if (!Entities.HasComponent<CombatTargetTag>(Candidate) ||
                    Entities.GetComponentData<CombatHealth>(Candidate).Dead != 0 ||
                    Entities.HasComponent<CombatImpactState>(Candidate) &&
                    Entities.GetComponentData<CombatImpactState>(Candidate).SkeletalFlight != 0)
                {
                    continue;
                }
                Cells.Add(Cell(Entities.GetComponentData<LocalTransform>(Candidate).Position.xz), Candidate);
            }
        }

        public float2 ConstrainMovement(Entity Enemy, float2 Start, float2 End, NavigationFlowSystem Navigation)
        {
            float2 Translation = End - Start;
            float LengthSquared = math.lengthsq(Translation);
            if (LengthSquared <= 0.0000001f)
            {
                return Start;
            }
            float Fraction = 1;
            int2 Minimum = Cell(math.min(Start, End) - BodyDiameterMeters);
            int2 Maximum = Cell(math.max(Start, End) + BodyDiameterMeters);
            for (int Vertical = Minimum.y; Vertical <= Maximum.y; Vertical++)
            {
                for (int Horizontal = Minimum.x; Horizontal <= Maximum.x; Horizontal++)
                {
                    foreach (Entity Neighbor in Cells.GetValuesForKey(new int2(Horizontal, Vertical)))
                    {
                        if (Neighbor == Enemy)
                        {
                            continue;
                        }
                        float2 Offset = Start - Entities.GetComponentData<LocalTransform>(Neighbor).Position.xz;
                        float Projection = math.dot(Offset, Translation);
                        if (Projection >= 0)
                        {
                            continue;
                        }
                        float Separation = math.lengthsq(Offset) - BodyDiameterMeters * BodyDiameterMeters;
                        if (Separation <= 0)
                        {
                            Fraction = 0;
                            continue;
                        }
                        float Discriminant = Projection * Projection - LengthSquared * Separation;
                        if (Discriminant >= 0)
                        {
                            float Contact = (-Projection - math.sqrt(Discriminant)) / LengthSquared;
                            Fraction = math.min(Fraction, math.max(0, Contact - ContactClearanceMeters / math.sqrt(LengthSquared)));
                        }
                    }
                }
            }
            float2 Destination = Start + Translation * Fraction;
            int Steps = math.max(1, (int)math.ceil(math.distance(Start, Destination) / 0.2f));
            float2 Current = Start;
            for (int Step = 1; Step <= Steps; Step++)
            {
                float2 Candidate = math.lerp(Start, Destination, (float)Step / Steps);
                if (Navigation != null && !Navigation.IsWalkable(Candidate))
                {
                    break;
                }
                Current = Candidate;
            }
            return Current;
        }

        public void SetPosition(Entity Enemy, float2 Position, NavigationFlowSystem Navigation)
        {
            LocalTransform Transform = Entities.GetComponentData<LocalTransform>(Enemy);
            int2 PreviousCell = Cell(Transform.Position.xz);
            int2 NextCell = Cell(Position);
            if (math.any(PreviousCell != NextCell))
            {
                Cells.Remove(PreviousCell, Enemy);
                Cells.Add(NextCell, Enemy);
            }
            float Height = Transform.Position.y;
            if (Navigation != null && Navigation.Map != null)
            {
                Height = Navigation.Map.Height(Position.x, Position.y);
            }
            Transform.Position = new float3(Position.x, Height, Position.y);
            Entities.SetComponentData(Enemy, Transform);
        }

        public void Separate(NativeArray<Entity> Candidates, NavigationFlowSystem Navigation)
        {
            for (int Iteration = 0; Iteration < 8; Iteration++)
            {
                bool bMoved = false;
                foreach (Entity Enemy in Candidates)
                {
                    if (Entities.GetComponentData<CombatHealth>(Enemy).Dead != 0 ||
                        !Entities.HasComponent<Simulate>(Enemy) || !Entities.IsComponentEnabled<Simulate>(Enemy) ||
                        Entities.HasComponent<CombatImpactState>(Enemy) &&
                        Entities.GetComponentData<CombatImpactState>(Enemy).SkeletalFlight != 0)
                    {
                        continue;
                    }
                    float2 Position = Entities.GetComponentData<LocalTransform>(Enemy).Position.xz;
                    float2 Correction = float2.zero;
                    int2 Center = Cell(Position);
                    for (int Vertical = -1; Vertical <= 1; Vertical++)
                    {
                        for (int Horizontal = -1; Horizontal <= 1; Horizontal++)
                        {
                            foreach (Entity Neighbor in Cells.GetValuesForKey(Center + new int2(Horizontal, Vertical)))
                            {
                                if (Neighbor == Enemy)
                                {
                                    continue;
                                }
                                float2 Offset = Position - Entities.GetComponentData<LocalTransform>(Neighbor).Position.xz;
                                float Distance = math.length(Offset);
                                if (Distance >= BodyDiameterMeters)
                                {
                                    continue;
                                }
                                int Identifier = Enemy.Index;
                                int NeighborIdentifier = Neighbor.Index;
                                if (Entities.HasComponent<PersistentTargetId>(Enemy) && Entities.HasComponent<PersistentTargetId>(Neighbor))
                                {
                                    Identifier = Entities.GetComponentData<PersistentTargetId>(Enemy).Value;
                                    NeighborIdentifier = Entities.GetComponentData<PersistentTargetId>(Neighbor).Value;
                                }
                                float2 Fallback = new float2(1, 0);
                                if (Identifier < NeighborIdentifier)
                                {
                                    Fallback = -Fallback;
                                }
                                Correction += math.normalizesafe(Offset, Fallback) * (BodyDiameterMeters - Distance + ContactClearanceMeters);
                            }
                        }
                    }
                    if (math.lengthsq(Correction) < 0.000001f)
                    {
                        continue;
                    }
                    Correction = math.normalizesafe(Correction) * math.min(0.5f, math.length(Correction));
                    float2 Destination = Position + Correction;
                    if (Navigation == null || Navigation.IsWalkable(Destination) && Navigation.IsWalkable(Position + Correction * 0.5f))
                    {
                        SetPosition(Enemy, Destination, Navigation);
                        bMoved = true;
                    }
                }
                if (!bMoved)
                {
                    break;
                }
            }
        }

        private static int2 Cell(float2 Position)
        {
            return (int2)math.floor(Position / BodyDiameterMeters);
        }

        public void Dispose()
        {
            Cells.Dispose();
        }
    }
}
