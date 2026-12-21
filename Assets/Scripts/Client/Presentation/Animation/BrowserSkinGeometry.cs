#if UNITY_WEBGL || UNITY_EDITOR
using System;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

public struct BrowserSkinVertex
{
    public float3 Position;
    public float3 Normal;
    public float4 Tangent;
    public float2 Coordinates;
    public int4 Bones;
    public float4 Weights;
}

public struct BrowserSkinGeometry
{
    public BlobArray<BrowserSkinVertex> Vertices;
    public BlobArray<int> Indices;
    public BlobArray<int> SubMeshOffsets;
    public float3 Center;
    public float3 Extents;
}

public struct BrowserSkinSource : IComponentData
{
    public BlobAssetReference<BrowserSkinGeometry> Geometry;
}

public struct BrowserSkinBinding : IComponentData
{
    public Entity Source;
}

#if UNITY_EDITOR
public static class BrowserSkinBaking
{
    public static BlobAssetReference<BrowserSkinGeometry> Create(Mesh Mesh)
    {
        Vector3[] Positions = Mesh.vertices;
        Vector3[] Normals = Mesh.normals;
        Vector4[] Tangents = Mesh.tangents;
        Vector2[] Coordinates = Mesh.uv;
        BoneWeight[] Weights = Mesh.boneWeights;
        if (Weights.Length != Positions.Length || Normals.Length != Positions.Length || Coordinates.Length != Positions.Length)
        {
            throw new InvalidOperationException("The browser skin requires positions, normals, texture coordinates and bone weights: " + Mesh.name);
        }
        using var Builder = new BlobBuilder(Allocator.Temp);
        ref BrowserSkinGeometry Geometry = ref Builder.ConstructRoot<BrowserSkinGeometry>();
        BlobBuilderArray<BrowserSkinVertex> Vertices = Builder.Allocate(ref Geometry.Vertices, Positions.Length);
        for (int Index = 0; Index < Positions.Length; Index++)
        {
            Vector4 Tangent = new Vector4(1, 0, 0, 1);
            if (Tangents.Length == Positions.Length)
            {
                Tangent = Tangents[Index];
            }
            BoneWeight Weight = Weights[Index];
            Vertices[Index] = new BrowserSkinVertex
            {
                Position = Positions[Index], Normal = Normals[Index], Tangent = Tangent, Coordinates = Coordinates[Index],
                Bones = new int4(Weight.boneIndex0, Weight.boneIndex1, Weight.boneIndex2, Weight.boneIndex3),
                Weights = new float4(Weight.weight0, Weight.weight1, Weight.weight2, Weight.weight3)
            };
        }
        var Indices = new System.Collections.Generic.List<int>();
        BlobBuilderArray<int> Offsets = Builder.Allocate(ref Geometry.SubMeshOffsets, Mesh.subMeshCount + 1);
        for (int SubMesh = 0; SubMesh < Mesh.subMeshCount; SubMesh++)
        {
            if (Mesh.GetTopology(SubMesh) != MeshTopology.Triangles)
            {
                throw new InvalidOperationException("The browser skin requires triangle submeshes: " + Mesh.name);
            }
            Offsets[SubMesh] = Indices.Count;
            Indices.AddRange(Mesh.GetIndices(SubMesh));
        }
        Offsets[Mesh.subMeshCount] = Indices.Count;
        BlobBuilderArray<int> GeometryIndices = Builder.Allocate(ref Geometry.Indices, Indices.Count);
        for (int Index = 0; Index < Indices.Count; Index++)
        {
            GeometryIndices[Index] = Indices[Index];
        }
        Geometry.Center = Mesh.bounds.center;
        Geometry.Extents = (float3)Mesh.bounds.extents + 1.5f;
        return Builder.CreateBlobAssetReference<BrowserSkinGeometry>(Allocator.Persistent);
    }
}
#endif

#if UNITY_WEBGL && UNITY_EDITOR
[WorldSystemFilter(WorldSystemFilterFlags.BakingSystem)]
[UpdateInGroup(typeof(PostBakingSystemGroup))]
public partial class BrowserSkinBindingBakingSystem : SystemBase
{
    protected override void OnUpdate()
    {
        using var Commands = new EntityCommandBuffer(Allocator.Temp);
        foreach (var (Parent, Entity) in SystemAPI.Query<RefRO<AdditionalEntityParent>>()
            .WithOptions(EntityQueryOptions.IncludePrefab | EntityQueryOptions.IncludeDisabledEntities).WithEntityAccess())
        {
            Entity Source = Parent.ValueRO.Parent;
            if (!EntityManager.HasComponent<BrowserSkinSource>(Source))
            {
                continue;
            }
            var Binding = new BrowserSkinBinding { Source = Source };
            if (EntityManager.HasComponent<BrowserSkinBinding>(Entity))
            {
                Commands.SetComponent(Entity, Binding);
            }
            else
            {
                Commands.AddComponent(Entity, Binding);
            }
        }
        Commands.Playback(EntityManager);
    }
}
#endif
#endif
