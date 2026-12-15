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
[UpdateInGroup(typeof(PresentationSystemGroup))]
public partial class RiverWorldPresentationSystem : SystemBase
{
    private readonly List<Mesh> _meshes = new List<Mesh>();
    private RenderMeshArray _renderMeshes;
    private bool _initialized;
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
        if (!_initialized)
        {
            Initialize(SystemAPI.ManagedAPI.GetSingleton<RiverMapState>().Configuration);
            _initialized = true;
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
        var Vertices = new Vector3[SampleCount * SampleCount];
        var Surface = new Vector2[Vertices.Length];
        for (int Row = 0; Row < SampleCount; Row++)
        {
            for (int Column = 0; Column < SampleCount; Column++)
            {
                int Index = Row * SampleCount + Column;
                Vertices[Index] = new Vector3((Column / (float)(SampleCount - 1) - 0.5f) * Map.WidthMeters,
                    Map.Heights[Index], (Row / (float)(SampleCount - 1) - 0.5f) * Map.WidthMeters);
                Vector3 Point = Vertices[Index];
                Surface[Index] = new Vector2(Point.y - Map.WaterLevel,
                    MeadowVariation(new float2(Point.x, Point.z), Map.Seed));
            }
        }
        var Ground = new List<int>();
        var Water = new List<int>();
        var WaterVertices = new List<Vector3>();
        float WaterHeight = Map.WaterLevel + 0.015f;
        for (int Row = 0; Row < SampleCount - 1; Row++)
        {
            for (int Column = 0; Column < SampleCount - 1; Column++)
            {
                int Start = Row * SampleCount + Column;
                foreach (int[] Triangle in new[] { new[] { Start, Start + SampleCount, Start + 1 }, new[] { Start + 1, Start + SampleCount, Start + SampleCount + 1 } })
                {
                    Vector3 Center = (Vertices[Triangle[0]] + Vertices[Triangle[1]] + Vertices[Triangle[2]]) / 3;
                    if (!Map.Contains(Center.x, Center.z))
                    {
                        continue;
                    }
                    Ground.AddRange(Triangle);
                    AddWaterTriangle(Triangle, Vertices, WaterHeight, WaterVertices, Water);
                }
            }
        }
        Mesh GroundMesh = CreateMesh(Vertices, Ground);
        GroundMesh.uv = Surface;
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
        _renderMeshes = new RenderMeshArray(Settings.Materials, _meshes.ToArray());
        _renderMeshes.Retain();
        AddMesh(0, 0, ShadowCastingMode.On);
        Entity WaterVisual = AddMesh(1, 3, ShadowCastingMode.Off);
        EntityManager.AddComponent<DepthSorted_Tag>(WaterVisual);
    }

    private static void AddWaterTriangle(int[] Triangle, Vector3[] Ground, float WaterHeight,
        List<Vector3> Vertices, List<int> Indices)
    {
        Span<Vector3> Polygon = stackalloc Vector3[4];
        int Count = 0;
        Vector3 Previous = Ground[Triangle[2]];
        foreach (int Index in Triangle)
        {
            Vector3 Current = Ground[Index];
            if ((Previous.y < WaterHeight && Current.y > WaterHeight) ||
                (Previous.y > WaterHeight && Current.y < WaterHeight))
            {
                Polygon[Count++] = Vector3.LerpUnclamped(Previous, Current,
                    (WaterHeight - Previous.y) / (Current.y - Previous.y));
            }
            if (Current.y <= WaterHeight)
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
            Vertices.Add(new Vector3(Point.x, WaterHeight, Point.z));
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

    private Entity AddMesh(int MeshIndex, int MaterialIndex, ShadowCastingMode Shadows)
    {
        Entity Visual = EntityManager.CreateEntity();
        RenderMeshUtility.AddComponents(Visual, EntityManager, new RenderMeshDescription(Shadows, true),
            _renderMeshes, MaterialMeshInfo.FromRenderMeshArrayIndices(MaterialIndex, MeshIndex));
        EntityManager.SetComponentData(Visual, new LocalToWorld { Value = float4x4.identity });
        return Visual;
    }

    private Mesh CreateMesh(Vector3[] Vertices, List<int> Triangles)
    {
        var Result = new Mesh { name = "River world geometry", indexFormat = IndexFormat.UInt32 };
        Result.vertices = Vertices;
        Result.SetTriangles(Triangles, 0);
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
    }
}
#endif
