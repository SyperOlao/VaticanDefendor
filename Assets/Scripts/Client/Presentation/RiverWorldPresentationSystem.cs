#if !UNITY_SERVER || UNITY_EDITOR
using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;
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
        for (int Row = 0; Row < SampleCount; Row++)
        {
            for (int Column = 0; Column < SampleCount; Column++)
            {
                int Index = Row * SampleCount + Column;
                Vertices[Index] = new Vector3((Column / (float)(SampleCount - 1) - 0.5f) * Map.WidthMeters,
                    Map.Heights[Index], (Row / (float)(SampleCount - 1) - 0.5f) * Map.WidthMeters);
            }
        }
        var Ground = new List<int>[] { new List<int>(), new List<int>(), new List<int>() };
        var Liquid = new List<int>();
        var Shallows = new List<int>();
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
                    int Material = 0;
                    if (Center.y < Map.WaterLevel + 0.5f)
                    {
                        Material = 1;
                    }
                    else if (Center.y > 2.5f)
                    {
                        Material = 2;
                    }
                    Ground[Material].AddRange(Triangle);
                    if (Center.y < Map.WaterLevel - Map.WadingDepth)
                    {
                        Liquid.AddRange(Triangle);
                    }
                    else if (Center.y < Map.WaterLevel + 0.03f)
                    {
                        Shallows.AddRange(Triangle);
                    }
                }
            }
        }
        for (int Index = 0; Index < Ground.Length; Index++)
        {
            _meshes.Add(CreateMesh(Vertices, Ground[Index]));
        }
        var WaterVertices = (Vector3[])Vertices.Clone();
        for (int Index = 0; Index < WaterVertices.Length; Index++)
        {
            WaterVertices[Index].y = Map.WaterLevel + 0.015f;
        }
        _meshes.Add(CreateMesh(WaterVertices, Liquid));
        _meshes.Add(CreateMesh(WaterVertices, Shallows));
        _renderMeshes = new RenderMeshArray(Settings.Materials, _meshes.ToArray());
        _renderMeshes.Retain();
        for (int Index = 0; Index < 4; Index++)
        {
            AddMesh(Index, Index);
        }
        AddMesh(4, 5);
    }

    private void AddMesh(int MeshIndex, int MaterialIndex)
    {
        Entity Visual = EntityManager.CreateEntity();
        RenderMeshUtility.AddComponents(Visual, EntityManager, new RenderMeshDescription(ShadowCastingMode.On, true),
            _renderMeshes, MaterialMeshInfo.FromRenderMeshArrayIndices(MaterialIndex, MeshIndex));
        EntityManager.SetComponentData(Visual, new LocalToWorld { Value = float4x4.identity });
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
                Object.DestroyImmediate(Mesh);
                continue;
            }
#endif
            Object.Destroy(Mesh);
        }
    }
}
#endif
