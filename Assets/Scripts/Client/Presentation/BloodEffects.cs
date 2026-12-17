#if !UNITY_SERVER || UNITY_EDITOR
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using VaticanDefendor;
using VaticanDefendor.Combat;

public partial class EcsWorldPresentationSystem
{
    private const float BloodPoolDuration = 24f;
    private const int BloodPoolSegments = 24;
    private const int BloodPoolRings = 4;
    private const int MaximumBloodPools = 40;
    private const int MaximumBloodHits = 32;
    private readonly List<BloodPool> _bloodPools = new();
    private readonly List<BloodHit> _bloodHits = new();
    private readonly List<Vector3> _bloodVertices = new();
    private readonly List<Color> _bloodColors = new();
    private readonly List<Vector3> _bloodCoordinates = new();
    private readonly List<int> _bloodIndices = new();
    private Camera _bloodCamera;
    private Material _bloodMaterial;
    private Mesh _bloodMesh;

    private struct BloodPool
    {
        public float3 Position;
        public float Age;
        public float Radius;
        public float Rotation;
        public int Decal;
    }

    private struct BloodHit
    {
        public float3 Position;
        public float2 Direction;
        public float Age;
        public float Size;
    }

    internal void AddBloodPool(float3 Position, uint Seed)
    {
        if (_bloodPools.Count >= MaximumBloodPools)
        {
            _bloodPools.RemoveAt(0);
        }
        var Random = new Unity.Mathematics.Random(math.hash(new uint2(Seed, 66491)) | 1);
        _bloodPools.Add(new BloodPool
        {
            Position = Position,
            Radius = Random.NextFloat(0.58f, 0.95f),
            Rotation = Random.NextFloat(0, 2 * math.PI),
            Decal = Random.NextInt(1, 3)
        });
    }

    private void AddBloodSpray(float3 Position, float2 Direction, uint Seed, float Scale)
    {
        if (_bloodHits.Count >= MaximumBloodHits)
        {
            _bloodHits.RemoveAt(0);
        }
        var Random = new Unity.Mathematics.Random(math.hash(new uint2(Seed, 74413)) | 1);
        _bloodHits.Add(new BloodHit
        {
            Position = Position,
            Direction = math.normalizesafe(Direction),
            Size = Random.NextFloat(0.9f, 1.15f) * Scale
        });
    }

    private float _battleDelta;

    internal void DrawBattleEffects(Unity.Jobs.JobHandle Visuals)
    {
        if (_bloodCamera == null || _catalog == null)
        {
            return;
        }
        float Delta = _battleDelta;
        RiverMapConfiguration Map = Surface;
        _bloodVertices.Clear();
        _bloodColors.Clear();
        _bloodCoordinates.Clear();
        _bloodIndices.Clear();
        for (int Index = _bloodPools.Count - 1; Index >= 0; Index--)
        {
            BloodPool Pool = _bloodPools[Index];
            Pool.Age += Delta;
            if (Pool.Age >= BloodPoolDuration)
            {
                _bloodPools.RemoveAt(Index);
                continue;
            }
            _bloodPools[Index] = Pool;
            if (Pool.Age > 0.22f)
            {
                DrawBloodPool(Pool, Map);
            }
        }
        const float HitDuration = 0.30f;
        for (int Index = _bloodHits.Count - 1; Index >= 0; Index--)
        {
            BloodHit Hit = _bloodHits[Index];
            Hit.Age += Delta;
            if (Hit.Age >= HitDuration)
            {
                _bloodHits.RemoveAt(Index);
                continue;
            }
            _bloodHits[Index] = Hit;
            DrawBloodHit(Hit, Hit.Age / HitDuration);
        }
        DrawEnemySpawnMarks(Map);
        if (_swingingHeroes.Count > 0)
        {
            Visuals.Complete();
        }
        DrawWeaponTrails(Delta);
        if (_bloodIndices.Count > 0)
        {
            if (_bloodMaterial == null)
            {
                _bloodMaterial = new Material(Resources.Load<Shader>("BloodEffects"));
                _bloodMaterial.SetTexture("_IrregularPool", Resources.Load<Texture2D>("BloodDecals/IrregularBloodPool"));
                _bloodMaterial.SetTexture("_SmallPool", Resources.Load<Texture2D>("BloodDecals/SmallBloodPool"));
                _bloodMaterial.SetTexture("_BloodHit", Resources.Load<Texture2D>("BloodDecals/HitFrames"));
                _bloodMesh = new Mesh { name = "Battle effects" };
                _bloodMesh.MarkDynamic();
            }
            _bloodMesh.Clear();
            _bloodMesh.SetVertices(_bloodVertices);
            _bloodMesh.SetColors(_bloodColors);
            _bloodMesh.SetUVs(0, _bloodCoordinates);
            _bloodMesh.SetTriangles(_bloodIndices, 0);
            var Parameters = new RenderParams(_bloodMaterial) { camera = _bloodCamera, worldBounds = _bloodMesh.bounds };
            Graphics.RenderMesh(Parameters, _bloodMesh, 0, Matrix4x4.identity);
        }
    }

    private void DrawEnemySpawnMarks(RiverMapConfiguration Map)
    {
        if (!EntityManager.HasBuffer<EnemySpawnMark>(_enemySpawnMarkSource))
        {
            return;
        }
        foreach (EnemySpawnMark Mark in EntityManager.GetBuffer<EnemySpawnMark>(_enemySpawnMarkSource, true))
        {
            float Opacity = math.smoothstep(0, 0.38f, Mark.Remaining);
            var Outer = new Color(0.52f, 0.035f, 0.014f, Opacity * 0.72f);
            var Inner = new Color(1f, 0.28f, 0.085f, Opacity);
            for (int Segment = 0; Segment < 36; Segment++)
            {
                DrawSpawnStroke(Mark.Position + SpawnMarkVertex(Segment, 36, 1.24f),
                    Mark.Position + SpawnMarkVertex(Segment + 1, 36, 1.24f), 0.055f, Outer, Map);
                DrawSpawnStroke(Mark.Position + SpawnMarkVertex(Segment, 36, 1.24f),
                    Mark.Position + SpawnMarkVertex(Segment + 1, 36, 1.24f), 0.024f, Inner, Map);
            }
            for (int Vertex = 0; Vertex < 5; Vertex++)
            {
                float2 First = Mark.Position + SpawnMarkVertex(Vertex, 5, 1.14f);
                float2 Last = Mark.Position + SpawnMarkVertex(Vertex + 2, 5, 1.14f);
                for (int Segment = 0; Segment < 8; Segment++)
                {
                    float2 Start = math.lerp(First, Last, Segment / 8f);
                    float2 End = math.lerp(First, Last, (Segment + 1) / 8f);
                    DrawSpawnStroke(Start, End, 0.077f, Outer, Map);
                    DrawSpawnStroke(Start, End, 0.035f, Inner, Map);
                }
            }
        }
    }

    private static float2 SpawnMarkVertex(int Index, int Count, float Radius)
    {
        math.sincos(2 * math.PI * Index / Count, out float Sine, out float Cosine);
        return new float2(Sine, Cosine) * Radius;
    }

    private void DrawSpawnStroke(float2 Start, float2 End, float HalfWidth, Color Tint, RiverMapConfiguration Map)
    {
        float2 Heading = math.normalizesafe(End - Start);
        float2 Offset = new float2(-Heading.y, Heading.x) * HalfWidth;
        int First = _bloodVertices.Count;
        AddPoint(Start - Offset);
        AddPoint(Start + Offset);
        AddPoint(End + Offset);
        AddPoint(End - Offset);
        AddBloodTriangle(First, First + 1, First + 2);
        AddBloodTriangle(First, First + 2, First + 3);

        void AddPoint(float2 Position)
        {
            AddBloodVertex(OnGround(new float3(Position.x, 0, Position.y), Map), Tint);
        }
    }

    private void DrawBloodPool(BloodPool Pool, RiverMapConfiguration Map)
    {
        float Radius = Pool.Radius * math.lerp(0.22f, 1, math.smoothstep(0.22f, 1.65f, Pool.Age));
        float Opacity = 1 - math.smoothstep(18, BloodPoolDuration, Pool.Age);
        var Tint = new Color(1, 1, 1, Opacity);
        int Center = _bloodVertices.Count;
        AddBloodVertex(OnGround(Pool.Position, Map), Tint, new Vector3(0.5f, 0.5f, Pool.Decal));
        math.sincos(Pool.Rotation, out float Sine, out float Cosine);
        for (int Ring = 1; Ring <= BloodPoolRings; Ring++)
        {
            float Distance = Ring / (float)BloodPoolRings;
            int Start = _bloodVertices.Count;
            for (int Segment = 0; Segment < BloodPoolSegments; Segment++)
            {
                float Angle = Segment * (2 * math.PI / BloodPoolSegments);
                math.sincos(Angle, out float DirectionVertical, out float DirectionHorizontal);
                float2 Coordinate = new float2(DirectionHorizontal, DirectionVertical);
                Coordinate *= Distance / math.cmax(math.abs(Coordinate));
                float3 Point = Pool.Position + new float3(Coordinate.x * Cosine - Coordinate.y * Sine, 0,
                    Coordinate.x * Sine + Coordinate.y * Cosine) * Radius;
                AddBloodVertex(OnGround(Point, Map), Tint,
                    new Vector3(Coordinate.x * 0.5f + 0.5f, Coordinate.y * 0.5f + 0.5f, Pool.Decal));
                int Current = Start + Segment;
                int Next = Start + (Segment + 1) % BloodPoolSegments;
                if (Ring == 1)
                {
                    AddBloodTriangle(Center, Next, Current);
                }
                else
                {
                    AddBloodTriangle(Current - BloodPoolSegments, Next - BloodPoolSegments, Current);
                    AddBloodTriangle(Current, Next - BloodPoolSegments, Next);
                }
            }
        }
    }

    private static float3 OnGround(float3 Position, RiverMapConfiguration Map)
    {
        if (Map != null)
        {
            Position.y = Map.Height(Position.x, Position.z);
        }
        Position.y += 0.035f;
        return Position;
    }

    private void DrawBloodHit(BloodHit Hit, float Progress)
    {
        const int Columns = 3;
        const int Rows = 2;
        int Frame = math.min(Columns * Rows - 1, (int)(Progress * Columns * Rows));
        float U = (Frame % Columns) / (float)Columns;
        float V = (Rows - 1 - Frame / Columns) / (float)Rows;
        float NextU = U + 1f / Columns;
        float NextV = V + 1f / Rows;
        float3 Right = (float3)_bloodCamera.transform.right * Hit.Size * 0.4f;
        float3 Up = (float3)_bloodCamera.transform.up * Hit.Size * 0.5f;
        float3 Center = Hit.Position + new float3(Hit.Direction.x, 0, Hit.Direction.y) * (0.64f * Progress * Hit.Size);
        Center.y += Progress * (0.45f - 0.83f * Progress);
        Center -= (float3)_bloodCamera.transform.forward * 0.25f;
        var Tint = new Color(1, 1, 1, 1 - math.smoothstep(0.6f, 1, Progress));
        int Start = _bloodVertices.Count;
        AddBloodVertex(Center - Right - Up, Tint, new Vector3(U, V, 3));
        AddBloodVertex(Center + Right - Up, Tint, new Vector3(NextU, V, 3));
        AddBloodVertex(Center + Right + Up, Tint, new Vector3(NextU, NextV, 3));
        AddBloodVertex(Center - Right + Up, Tint, new Vector3(U, NextV, 3));
        AddBloodTriangle(Start, Start + 1, Start + 2);
        AddBloodTriangle(Start, Start + 2, Start + 3);
    }

    private void AddBloodVertex(float3 Point, Color Tint, Vector3 Coordinate = default)
    {
        _bloodVertices.Add(Point);
        _bloodColors.Add(Tint);
        _bloodCoordinates.Add(Coordinate);
    }

    private void AddBloodTriangle(int First, int Second, int Third)
    {
        _bloodIndices.Add(First);
        _bloodIndices.Add(Second);
        _bloodIndices.Add(Third);
    }

    private void DisposeBloodEffects()
    {
        if (Application.isPlaying)
        {
            Object.Destroy(_bloodMesh);
            Object.Destroy(_bloodMaterial);
        }
        else
        {
            Object.DestroyImmediate(_bloodMesh);
            Object.DestroyImmediate(_bloodMaterial);
        }
    }
}
#endif
