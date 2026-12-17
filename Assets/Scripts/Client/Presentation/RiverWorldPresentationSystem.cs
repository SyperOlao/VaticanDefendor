#if !UNITY_SERVER || UNITY_EDITOR
using System;
using System.Collections.Generic;
using Unity.Entities;
using Unity.Entities.Graphics;
using Unity.Mathematics;
using Unity.NetCode;
using Unity.Rendering;
using Unity.Transforms;
using UnityEngine;
using UnityEngine.Rendering;
using VaticanDefendor;
using VaticanDefendor.Maps;
using TerrainPoint = System.Numerics.Vector3;

public struct RiverTreeVisual : ICleanupBufferElementData
{
    public Entity Value;
    public Entity Translucent;
}

public struct RiverVisualPart : IComponentData
{
    public Entity Owner;
    public float4x4 Offset;
}

[WorldSystemFilter(WorldSystemFilterFlags.ClientSimulation | WorldSystemFilterFlags.Presentation)]
[UpdateInGroup(typeof(PresentationSystemGroup), OrderFirst = true)]
[UpdateBefore(typeof(EcsWorldPresentationSystem))]
public partial class RiverWorldPresentationSystem : SystemBase
{
    private const int EdgeSlopeSections = 8;
    private const float WaterSurfaceOffset = 0.015f;

    private readonly List<Mesh> _meshes = new List<Mesh>();
    private Material _edgeMaterial;
    private RenderMeshArray _renderMeshes;
    private Vector3[] _groundVertices;
    private List<int> _groundTriangles;
    private int[] _baseCells;
    private int[] _surfaceCells;
    private IReadOnlyList<Vector3> _surfaceVertices;
    private List<int> _surfaceTriangles;
    private List<int> _edgeTriangles;
    private Vector2[] _groundSurface;
    private Vector2[] _edgeCoordinates;
    private int _terrainRevision;
    private bool _initialized;

    internal Mesh GroundMesh
    {
        get
        {
            if (_meshes.Count == 0)
            {
                return null;
            }
            return _meshes[0];
        }
    }

    internal int TerrainRevision => _terrainRevision;

    protected override void OnCreate()
    {
        RequireForUpdate<RiverMapState>();
        if (World.IsClient())
        {
            RequireForUpdate<NetworkId>();
        }
    }

    protected override void OnUpdate()
    {
        RiverMapConfiguration Map = SystemAPI.ManagedAPI.GetSingleton<RiverMapState>().Configuration;
        if (!_initialized)
        {
            Initialize(Map);
            _initialized = true;
        }
        if (_terrainRevision != Map.TerrainRevision)
        {
            RefreshGround(Map);
            _terrainRevision = Map.TerrainRevision;
        }
    }

    private void Initialize(RiverMapConfiguration Map)
    {
        RiverWorldMaterials Settings = Resources.Load<RiverWorldMaterials>("RiverWorldMaterials");
        if (Settings == null || Settings.Materials == null || Settings.Materials.Length != 6)
        {
            throw new System.InvalidOperationException("River world materials are missing.");
        }
        int SampleCount = Map.SampleCount;
        var Vertices = new List<Vector3>(SampleCount * SampleCount);
        var Inside = new bool[SampleCount * SampleCount];
        for (int Row = 0; Row < SampleCount; Row++)
        {
            for (int Column = 0; Column < SampleCount; Column++)
            {
                int Index = Row * SampleCount + Column;
                var Point = new Vector3((Column / (float)(SampleCount - 1) - 0.5f) * Map.WidthMeters,
                    Map.Heights[Index], (Row / (float)(SampleCount - 1) - 0.5f) * Map.WidthMeters);
                Vertices.Add(Point);
                Inside[Index] = Map.Contains(Point.x, Point.z);
            }
        }
        var Ground = new List<int>();
        _baseCells = new int[(SampleCount - 1) * (SampleCount - 1) + 1];
        var BoundaryVertices = new Dictionary<(int, int), int>();
        var Boundary = new List<(int Start, int End)>();
        var Water = new List<int>();
        var WaterVertices = new List<Vector3>();
        Span<int> Triangle = stackalloc int[3];
        for (int Row = 0; Row < SampleCount - 1; Row++)
        {
            for (int Column = 0; Column < SampleCount - 1; Column++)
            {
                int Start = Row * SampleCount + Column;
                Triangle[0] = Start;
                Triangle[1] = Start + SampleCount;
                Triangle[2] = Start + 1;
                AddGroundTriangle(Triangle, Inside, Map, Vertices, Ground, BoundaryVertices, Boundary);
                Triangle[0] = Start + 1;
                Triangle[1] = Start + SampleCount;
                Triangle[2] = Start + SampleCount + 1;
                AddGroundTriangle(Triangle, Inside, Map, Vertices, Ground, BoundaryVertices, Boundary);
                _baseCells[Row * (SampleCount - 1) + Column + 1] = Ground.Count;
            }
        }
        for (int Index = 0; Index < Ground.Count; Index += 3)
        {
            AddShoreTriangle(Vertices[Ground[Index]], Vertices[Ground[Index + 1]], Vertices[Ground[Index + 2]],
                Map.WaterLevel + WaterSurfaceOffset, WaterVertices, Water);
        }
        var Edge = new List<int>();
        int GroundVertexCount = Vertices.Count;
        AddEdgeSlope(Map.Seed, Boundary, Vertices, Edge);
        Mesh GroundMesh = CreateMesh(Vertices.ToArray(), Ground, Edge);
        var Surface = new Vector2[Vertices.Count];
        var EdgeCoordinates = new Vector2[Vertices.Count];
        for (int Index = 0; Index < Vertices.Count; Index++)
        {
            Vector3 Point = Vertices[Index];
            Surface[Index] = new Vector2(Point.y - Map.WaterLevel,
                MeadowVariation(new float2(Point.x, Point.z), Map.Seed));
            if (Index >= GroundVertexCount)
            {
                EdgeCoordinates[Index].x = ((Index - GroundVertexCount) % EdgeSlopeSections + 1) / (float)EdgeSlopeSections;
            }
        }
        GroundMesh.uv = Surface;
        GroundMesh.uv2 = EdgeCoordinates;
        _groundVertices = GroundMesh.vertices;
        _groundTriangles = Ground;
        _surfaceCells = _baseCells;
        _surfaceVertices = _groundVertices;
        _surfaceTriangles = Ground;
        _edgeTriangles = Edge;
        _groundSurface = Surface;
        _edgeCoordinates = EdgeCoordinates;
        _meshes.Add(GroundMesh);
        Mesh WaterMesh = CreateMesh(WaterVertices.ToArray(), Water);
        WaterMesh.name = "River water surface";
        var WaterCoordinates = new Vector2[WaterVertices.Count];
        for (int Index = 0; Index < WaterVertices.Count; Index++)
        {
            Vector3 Point = WaterVertices[Index];
            WaterCoordinates[Index] = new Vector2(Point.x, Point.z);
        }
        WaterMesh.uv = WaterCoordinates;
        WaterMesh.RecalculateTangents();
        _meshes.Add(WaterMesh);
        var Materials = new List<Material>(Settings.Materials);
        _edgeMaterial = new Material(Materials[0]) { name = "River ground edge" };
        _edgeMaterial.renderQueue = (int)RenderQueue.Transparent - 1;
        _edgeMaterial.SetInt("_GroundDestinationBlend", (int)BlendMode.OneMinusSrcAlpha);
        _edgeMaterial.SetInt("_GroundDepthWrite", 0);
        _edgeMaterial.SetFloat("_GroundEdge", 1f);
        Materials.Add(_edgeMaterial);
        _renderMeshes = new RenderMeshArray(Materials.ToArray(), _meshes.ToArray());
        _renderMeshes.Retain();
        AddMesh(0, 0, ShadowCastingMode.On);
        Entity EdgeVisual = AddMesh(0, Materials.Count - 1, ShadowCastingMode.Off, 1);
        EntityManager.AddComponent<DepthSorted_Tag>(EdgeVisual);
        Entity WaterVisual = AddMesh(1, 3, ShadowCastingMode.Off);
        EntityManager.AddComponent<DepthSorted_Tag>(WaterVisual);
    }

    private void RefreshGround(RiverMapConfiguration Map)
    {
        const float BucketSize = 4;
        var Foundations = new Dictionary<(int, int), List<BuildingFoundation>>();
        if (Map.BuildingFoundations != null)
        {
            float Spacing = Map.WidthMeters / (Map.SampleCount - 1);
            foreach (BuildingFoundation Foundation in Map.BuildingFoundations.Values)
            {
                float Width = Foundation.BoundsExtents.X + Spacing;
                float Length = Foundation.BoundsExtents.Y + Spacing;
                int FirstColumn = Mathf.FloorToInt((Foundation.Center.X - Width) / BucketSize);
                int LastColumn = Mathf.FloorToInt((Foundation.Center.X + Width) / BucketSize);
                int FirstRow = Mathf.FloorToInt((Foundation.Center.Y - Length) / BucketSize);
                int LastRow = Mathf.FloorToInt((Foundation.Center.Y + Length) / BucketSize);
                for (int Row = FirstRow; Row <= LastRow; Row++)
                {
                    for (int Column = FirstColumn; Column <= LastColumn; Column++)
                    {
                        if (!Foundations.TryGetValue((Column, Row), out List<BuildingFoundation> Bucket))
                        {
                            Bucket = new List<BuildingFoundation>();
                            Foundations.Add((Column, Row), Bucket);
                        }
                        Bucket.Add(Foundation);
                    }
                }
            }
            foreach (List<BuildingFoundation> Bucket in Foundations.Values)
            {
                Bucket.Sort((First, Second) => First.Height.CompareTo(Second.Height));
            }
        }

        var Vertices = new List<Vector3>(_groundVertices);
        var Triangles = new List<int>(_groundTriangles.Count);
        if (_surfaceCells == _baseCells)
        {
            _surfaceCells = new int[_baseCells.Length];
        }
        int Cell = 0;
        for (int Index = 0; Index < _groundTriangles.Count; Index += 3)
        {
            while (_baseCells[Cell] == Index)
            {
                _surfaceCells[Cell++] = Triangles.Count;
            }
            int FirstIndex = _groundTriangles[Index];
            int SecondIndex = _groundTriangles[Index + 1];
            int ThirdIndex = _groundTriangles[Index + 2];
            Vector3 First = _groundVertices[FirstIndex];
            var Bucket = (Mathf.FloorToInt(First.x / BucketSize), Mathf.FloorToInt(First.z / BucketSize));
            if (Foundations.TryGetValue(Bucket, out List<BuildingFoundation> Nearby))
            {
                Vector3 Second = _groundVertices[SecondIndex];
                Vector3 Third = _groundVertices[ThirdIndex];
                CutFoundationTriangle(new TerrainPoint(First.x, First.y, First.z), new TerrainPoint(Second.x, Second.y, Second.z),
                    new TerrainPoint(Third.x, Third.y, Third.z), Nearby, 0, Vertices, Triangles);
            }
            else
            {
                Triangles.Add(FirstIndex);
                Triangles.Add(SecondIndex);
                Triangles.Add(ThirdIndex);
            }
        }
        while (Cell < _surfaceCells.Length)
        {
            _surfaceCells[Cell++] = Triangles.Count;
        }
        _surfaceVertices = Vertices;
        _surfaceTriangles = Triangles;
        var Surface = new Vector2[Vertices.Count];
        var EdgeCoordinates = new Vector2[Vertices.Count];
        _groundSurface.CopyTo(Surface, 0);
        _edgeCoordinates.CopyTo(EdgeCoordinates, 0);
        for (int Index = _groundVertices.Length; Index < Vertices.Count; Index++)
        {
            Vector3 Point = Vertices[Index];
            Surface[Index] = new Vector2(Point.y - Map.WaterLevel, MeadowVariation(new float2(Point.x, Point.z), Map.Seed));
        }
        Mesh Ground = _meshes[0];
        Ground.Clear();
        Ground.SetVertices(Vertices);
        Ground.uv = Surface;
        Ground.uv2 = EdgeCoordinates;
        Ground.subMeshCount = 2;
        Ground.SetTriangles(Triangles, 0, false);
        Ground.SetTriangles(_edgeTriangles, 1, false);
        Ground.RecalculateNormals();
        Ground.RecalculateBounds();
    }

    private static void CutFoundationTriangle(TerrainPoint First, TerrainPoint Second, TerrainPoint Third,
        List<BuildingFoundation> Foundations, int FoundationIndex, List<Vector3> Vertices, List<int> Triangles)
    {
        Span<TerrainPoint> Polygon = stackalloc TerrainPoint[8];
        Span<TerrainPoint> Inside = stackalloc TerrainPoint[8];
        Span<TerrainPoint> Outside = stackalloc TerrainPoint[8];
        Polygon[0] = First;
        Polygon[1] = Second;
        Polygon[2] = Third;
        int Count = 3;
        if (FoundationIndex >= Foundations.Count)
        {
            EmitFoundationTriangle(First, Second, Third, Vertices, Triangles);
            return;
        }
        BuildingFoundation Foundation = Foundations[FoundationIndex];
        for (int Plane = 0; Plane < 4 && Count >= 3; Plane++)
        {
            Count = Foundation.Split(Polygon[..Count], Plane, Inside, Outside, out int OutsideCount);
            for (int Index = 1; Index < OutsideCount - 1; Index++)
            {
                CutFoundationTriangle(Outside[0], Outside[Index], Outside[Index + 1], Foundations,
                    FoundationIndex + 1, Vertices, Triangles);
            }
            Inside[..Count].CopyTo(Polygon);
        }
        if (Count < 3)
        {
            return;
        }
        for (int Index = 1; Index < Count - 1; Index++)
        {
            EmitFoundationTriangle(OnFoundation(Polygon[0], Foundation.Height), OnFoundation(Polygon[Index], Foundation.Height),
                OnFoundation(Polygon[Index + 1], Foundation.Height), Vertices, Triangles);
        }
        for (int Index = 0; Index < Count; Index++)
        {
            TerrainPoint Start = Polygon[Index];
            TerrainPoint End = Polygon[(Index + 1) % Count];
            for (int Plane = 0; Plane < 4; Plane++)
            {
                if (Mathf.Abs(Foundation.PlaneDistance(Start, Plane)) < 0.0001f &&
                    Mathf.Abs(Foundation.PlaneDistance(End, Plane)) < 0.0001f)
                {
                    TerrainPoint BottomStart = OnFoundation(Start, Foundation.Height);
                    TerrainPoint BottomEnd = OnFoundation(End, Foundation.Height);
                    EmitFoundationTriangle(Start, BottomEnd, BottomStart, Vertices, Triangles);
                    EmitFoundationTriangle(Start, End, BottomEnd, Vertices, Triangles);
                    break;
                }
            }
        }
    }

    private static TerrainPoint OnFoundation(TerrainPoint Point, float Height)
    {
        Point.Y = Height;
        return Point;
    }

    private static void EmitFoundationTriangle(TerrainPoint First, TerrainPoint Second, TerrainPoint Third,
        List<Vector3> Vertices, List<int> Triangles)
    {
        if (TerrainPoint.Cross(Second - First, Third - First).LengthSquared() < 0.000000000001f)
        {
            return;
        }
        Triangles.Add(Vertices.Count);
        Triangles.Add(Vertices.Count + 1);
        Triangles.Add(Vertices.Count + 2);
        Vertices.Add(new Vector3(First.X, First.Y, First.Z));
        Vertices.Add(new Vector3(Second.X, Second.Y, Second.Z));
        Vertices.Add(new Vector3(Third.X, Third.Y, Third.Z));
    }

    private static void AddGroundTriangle(ReadOnlySpan<int> Triangle, bool[] Inside, RiverMapConfiguration Map,
        List<Vector3> Vertices, List<int> Ground, Dictionary<(int, int), int> BoundaryVertices,
        List<(int Start, int End)> Boundary)
    {
        int First = Triangle[0];
        int Second = Triangle[1];
        int Third = Triangle[2];
        if (Inside[First] && Inside[Second] && Inside[Third])
        {
            Ground.Add(First);
            Ground.Add(Second);
            Ground.Add(Third);
            return;
        }
        if (!Inside[First] && !Inside[Second] && !Inside[Third])
        {
            return;
        }
        Span<int> Polygon = stackalloc int[4];
        int Count = 0;
        int BoundaryStart = -1;
        int BoundaryEnd = -1;
        int Previous = Third;
        foreach (int Current in Triangle)
        {
            if (Inside[Previous] != Inside[Current])
            {
                int Inner = Previous;
                int Outer = Current;
                if (Inside[Current])
                {
                    Inner = Current;
                    Outer = Previous;
                }
                if (!BoundaryVertices.TryGetValue((Inner, Outer), out int Intersection))
                {
                    Vector3 InnerPoint = Vertices[Inner];
                    Vector3 OuterPoint = Vertices[Outer];
                    for (int Step = 0; Step < 9; Step++)
                    {
                        Vector3 Middle = (InnerPoint + OuterPoint) * 0.5f;
                        if (Map.Contains(Middle.x, Middle.z))
                        {
                            InnerPoint = Middle;
                        }
                        else
                        {
                            OuterPoint = Middle;
                        }
                    }
                    Intersection = Vertices.Count;
                    Vertices.Add((InnerPoint + OuterPoint) * 0.5f);
                    BoundaryVertices.Add((Inner, Outer), Intersection);
                }
                Polygon[Count++] = Intersection;
                if (Inside[Previous])
                {
                    BoundaryStart = Intersection;
                }
                else
                {
                    BoundaryEnd = Intersection;
                }
            }
            if (Inside[Current])
            {
                Polygon[Count++] = Current;
            }
            Previous = Current;
        }
        Boundary.Add((BoundaryStart, BoundaryEnd));
        for (int Index = 1; Index < Count - 1; Index++)
        {
            Ground.Add(Polygon[0]);
            Ground.Add(Polygon[Index]);
            Ground.Add(Polygon[Index + 1]);
        }
    }

    private static void AddEdgeSlope(int Seed, List<(int Start, int End)> Boundary, List<Vector3> Vertices, List<int> Edge)
    {
        var SlopeStarts = new Dictionary<int, int>(Boundary.Count);
        foreach ((int Start, int End) in Boundary)
        {
            Vector3 Point = Vertices[Start];
            var Horizontal = new float2(Point.x, Point.z);
            float2 Outward = math.normalize(Horizontal);
            float Variation = MeadowVariation(Horizontal, Seed);
            SlopeStarts.Add(Start, Vertices.Count);
            for (int Section = 1; Section <= EdgeSlopeSections; Section++)
            {
                float Progress = Section / (float)EdgeSlopeSections;
                float2 Position = Horizontal + Outward * ((9f + Variation * 1.5f) * Progress);
                float Height = Point.y - (12f + Variation * 2f) * Progress * Progress;
                Vertices.Add(new Vector3(Position.x, Height, Position.y));
            }
        }
        foreach ((int Start, int End) in Boundary)
        {
            int InnerStart = Start;
            int InnerEnd = End;
            int OuterStart = SlopeStarts[Start];
            int OuterEnd = SlopeStarts[End];
            for (int Section = 0; Section < EdgeSlopeSections; Section++)
            {
                Edge.Add(InnerEnd);
                Edge.Add(InnerStart);
                Edge.Add(OuterStart);
                Edge.Add(InnerEnd);
                Edge.Add(OuterStart);
                Edge.Add(OuterEnd);
                InnerStart = OuterStart;
                InnerEnd = OuterEnd;
                OuterStart++;
                OuterEnd++;
            }
        }
    }

    internal void CopyAttackSurface(RectInt Cells, RiverMapConfiguration Map, List<Vector3> Vertices, List<int> Indices)
    {
        int Stride = Map.SampleCount - 1;
        float WaterHeight = Map.WaterLevel + WaterSurfaceOffset;
        for (int Row = Cells.yMin; Row < Cells.yMax; Row++)
        {
            int Start = _surfaceCells[Row * Stride + Cells.xMin];
            int End = _surfaceCells[Row * Stride + Cells.xMax];
            for (int Index = Start; Index < End; Index += 3)
            {
                Vector3 First = _surfaceVertices[_surfaceTriangles[Index]];
                Vector3 Second = _surfaceVertices[_surfaceTriangles[Index + 1]];
                Vector3 Third = _surfaceVertices[_surfaceTriangles[Index + 2]];
                if (Vector3.Cross(Second - First, Third - First).y <= 0)
                {
                    continue;
                }
                if (First.y >= WaterHeight && Second.y >= WaterHeight && Third.y >= WaterHeight)
                {
                    Indices.Add(Vertices.Count);
                    Vertices.Add(First);
                    Indices.Add(Vertices.Count);
                    Vertices.Add(Second);
                    Indices.Add(Vertices.Count);
                    Vertices.Add(Third);
                    continue;
                }
                AddShoreTriangle(First, Second, Third, WaterHeight, Vertices, Indices);
                if (First.y > WaterHeight || Second.y > WaterHeight || Third.y > WaterHeight)
                {
                    AddShoreTriangle(First, Second, Third, WaterHeight, Vertices, Indices, true);
                }
            }
        }
    }

    private static void AddShoreTriangle(Vector3 First, Vector3 Second, Vector3 Third, float WaterHeight,
        List<Vector3> Vertices, List<int> Indices, bool bAboveWater = false)
    {
        Span<Vector3> Polygon = stackalloc Vector3[4];
        ReadOnlySpan<Vector3> Triangle = stackalloc Vector3[] { First, Second, Third };
        int Count = 0;
        Vector3 Previous = Third;
        foreach (Vector3 Current in Triangle)
        {
            if ((Previous.y < WaterHeight && Current.y > WaterHeight) ||
                (Previous.y > WaterHeight && Current.y < WaterHeight))
            {
                Polygon[Count++] = Vector3.LerpUnclamped(Previous, Current,
                    (WaterHeight - Previous.y) / (Current.y - Previous.y));
            }
            if (bAboveWater && Current.y >= WaterHeight || !bAboveWater && Current.y <= WaterHeight)
            {
                Polygon[Count++] = Current;
            }
            Previous = Current;
        }
        if (Count < 3)
        {
            return;
        }
        int Start = Vertices.Count;
        for (int Index = 0; Index < Count; Index++)
        {
            Vector3 Point = Polygon[Index];
            if (!bAboveWater)
            {
                Point.y = WaterHeight;
            }
            Vertices.Add(Point);
        }
        for (int Index = 1; Index < Count - 1; Index++)
        {
            Indices.Add(Start);
            Indices.Add(Start + Index);
            Indices.Add(Start + Index + 1);
        }
    }

    internal static float MeadowVariation(float2 Position, int Seed)
    {
        float2 Pattern = new float2(Seed & 1023, (Seed >> 10) & 1023);
        return noise.snoise(Position * 0.115f + Pattern) * 0.75f + noise.snoise(Position * 0.31f + Pattern) * 0.25f;
    }

    private Entity AddMesh(int MeshIndex, int MaterialIndex, ShadowCastingMode Shadows, ushort Submesh = 0)
    {
        Entity Visual = EntityManager.CreateEntity();
        RenderMeshUtility.AddComponents(Visual, EntityManager, new RenderMeshDescription(Shadows, true),
            _renderMeshes, MaterialMeshInfo.FromRenderMeshArrayIndices(MaterialIndex, MeshIndex, Submesh));
        EntityManager.SetComponentData(Visual, new LocalToWorld { Value = float4x4.identity });
        return Visual;
    }

    private Mesh CreateMesh(Vector3[] Vertices, List<int> Triangles, List<int> Edge = null)
    {
        var Result = new Mesh { name = "River world geometry", indexFormat = IndexFormat.UInt32 };
        Result.vertices = Vertices;
        if (Edge != null)
        {
            Result.subMeshCount = 2;
            Result.SetTriangles(Edge, 1, false);
        }
        Result.SetTriangles(Triangles, 0, false);
        Result.RecalculateNormals();
        Result.RecalculateBounds();
        return Result;
    }

    protected override void OnDestroy()
    {
        _renderMeshes.Release();
        foreach (Mesh Mesh in _meshes)
        {
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                UnityEngine.Object.DestroyImmediate(Mesh);
                continue;
            }
#endif
            UnityEngine.Object.Destroy(Mesh);
        }
        if (_edgeMaterial != null)
        {
            UnityEngine.Object.Destroy(_edgeMaterial);
        }
    }
}
#endif
