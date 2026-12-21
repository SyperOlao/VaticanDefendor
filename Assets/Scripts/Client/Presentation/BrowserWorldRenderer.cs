#if UNITY_WEBGL || UNITY_EDITOR
using System;
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Deformations;
using Unity.Entities;
using Unity.Entities.Graphics;
using Unity.Mathematics;
using Unity.Jobs;
using Unity.Rendering;
using Unity.Transforms;
using UnityEngine;
using UnityEngine.Rendering;

[WorldSystemFilter(WorldSystemFilterFlags.ClientSimulation | WorldSystemFilterFlags.Presentation)]
[UpdateInGroup(typeof(PresentationSystemGroup), OrderLast = true)]
public partial class BrowserWorldRenderer : SystemBase
{
    private EntityQuery Renderables;
    private readonly Dictionary<Entity, BrowserSkinMesh> Skins = new();
    private readonly List<Entity> RemovedSkins = new();
    private readonly HashSet<Entity> UpdatedSkins = new();
    private readonly Dictionary<Material, Material> InstancedMaterials = new();
    private readonly Dictionary<(Mesh Mesh, Material Material, int SubMesh, RenderFilterSettings Filter,
        Vector4 Color, Vector4 Emission, Vector4 CombatLight, Vector4 UpgradeColor, float Dissolve, float Cutoff), int> BatchIndices = new();
    private readonly List<BrowserDrawBatch> Batches = new();
    private int BatchCount;

    protected override void OnCreate()
    {
        Renderables = GetEntityQuery(new EntityQueryDesc
        {
            All = new[] { ComponentType.ReadOnly<MaterialMeshInfo>(), ComponentType.ReadOnly<RenderMeshArray>(),
                ComponentType.ReadOnly<RenderFilterSettings>(), ComponentType.ReadOnly<LocalToWorld>() },
            None = new[] { ComponentType.ReadOnly<DisableRendering>() }
        });
#if !UNITY_WEBGL
        Enabled = false;
#endif
    }

    protected override void OnUpdate()
    {
        EntityManager.CompleteAllTrackedJobs();
        RemovedSkins.Clear();
        foreach (var Skin in Skins)
        {
            if (!EntityManager.HasComponent<BrowserSkinSource>(Skin.Key))
            {
                Skin.Value.Dispose();
                RemovedSkins.Add(Skin.Key);
            }
        }
        foreach (Entity Removed in RemovedSkins)
        {
            Skins.Remove(Removed);
        }
        BatchIndices.Clear();
        UpdatedSkins.Clear();
        BatchCount = 0;
        using NativeArray<Entity> Entities = Renderables.ToEntityArray(Allocator.Temp);
        foreach (Entity Entity in Entities)
        {
            MaterialMeshInfo Information = EntityManager.GetComponentData<MaterialMeshInfo>(Entity);
            RenderMeshArray Meshes = EntityManager.GetSharedComponent<RenderMeshArray>(Entity);
            Mesh SkinMesh = null;
            Entity SkinEntity = Entity;
            if (EntityManager.HasComponent<BrowserSkinBinding>(Entity))
            {
                SkinEntity = EntityManager.GetComponentData<BrowserSkinBinding>(Entity).Source;
            }
            if (EntityManager.HasComponent<BrowserSkinSource>(SkinEntity))
            {
                if (!Skins.TryGetValue(SkinEntity, out BrowserSkinMesh Skin))
                {
                    Skin = new BrowserSkinMesh(EntityManager.GetComponentData<BrowserSkinSource>(SkinEntity).Geometry);
                    Skins.Add(SkinEntity, Skin);
                }
                if (UpdatedSkins.Add(SkinEntity))
                {
                    Skin.Update(EntityManager.GetBuffer<SkinMatrix>(SkinEntity, true));
                }
                SkinMesh = Skin.Mesh;
            }
            if (Information.HasMaterialMeshIndexRange)
            {
                RangeInt Range = Information.MaterialMeshIndexRange;
                for (int Index = Range.start; Index < Range.end; Index++)
                {
                    MaterialMeshIndex Part = Meshes.MaterialMeshIndices[Index];
                    Add(Entity, Meshes, MaterialMeshInfo.FromRenderMeshArrayIndices(Part.MaterialIndex, Part.MeshIndex,
                        (ushort)Part.SubMeshIndex), SkinMesh);
                }
            }
            else
            {
                Add(Entity, Meshes, Information, SkinMesh);
            }
        }
        for (int Index = 0; Index < BatchCount; Index++)
        {
            Batches[Index].Draw();
        }
    }

    private void Add(Entity Entity, RenderMeshArray Meshes, MaterialMeshInfo Information, Mesh SkinMesh)
    {
        Mesh Mesh = SkinMesh;
        if (Mesh == null)
        {
            Mesh = Meshes.GetMesh(Information);
        }
        Material Source = Meshes.GetMaterial(Information);
        if (Mesh == null || Source == null)
        {
            throw new InvalidOperationException("The browser renderer requires baked mesh and material indices.");
        }
        if (!InstancedMaterials.TryGetValue(Source, out Material Material))
        {
            Material = new Material(Source) { enableInstancing = true };
            InstancedMaterials.Add(Source, Material);
        }
        Vector4 Color = ReadColor(Source, "_BaseColor", Vector4.one);
        if (EntityManager.HasComponent<URPMaterialPropertyBaseColor>(Entity))
        {
            Color = EntityManager.GetComponentData<URPMaterialPropertyBaseColor>(Entity).Value;
        }
        Vector4 Emission = ReadColor(Source, "_EmissionColor", Vector4.zero);
        if (EntityManager.HasComponent<URPMaterialPropertyEmissionColor>(Entity))
        {
            Emission = EntityManager.GetComponentData<URPMaterialPropertyEmissionColor>(Entity).Value;
        }
        Vector4 CombatLight = Vector4.zero;
        Vector4 UpgradeColor = Vector4.zero;
        float Dissolve = 0;
        float Cutoff = 0;
        if (Source.HasProperty("_Cutoff"))
        {
            Cutoff = Source.GetFloat("_Cutoff");
        }
        if (EntityManager.HasComponent<CharacterCombatLight>(Entity))
        {
            CombatLight = EntityManager.GetComponentData<CharacterCombatLight>(Entity).Value;
            UpgradeColor = EntityManager.GetComponentData<CharacterUpgradeColor>(Entity).Value;
            Dissolve = EntityManager.GetComponentData<CharacterCorpseDissolve>(Entity).Value;
        }
        if (EntityManager.HasComponent<URPMaterialPropertyCutoff>(Entity))
        {
            Cutoff = EntityManager.GetComponentData<URPMaterialPropertyCutoff>(Entity).Value;
        }
        RenderFilterSettings Filter = EntityManager.GetSharedComponent<RenderFilterSettings>(Entity);
        var Key = (Mesh, Material, (int)Information.SubMesh, Filter, Color, Emission, CombatLight, UpgradeColor, Dissolve, Cutoff);
        if (!BatchIndices.TryGetValue(Key, out int BatchIndex))
        {
            BatchIndex = BatchCount++;
            BatchIndices.Add(Key, BatchIndex);
            if (BatchIndex == Batches.Count)
            {
                Batches.Add(new BrowserDrawBatch());
            }
            Batches[BatchIndex].Reset(Mesh, Material, Information.SubMesh, Filter, Color, Emission,
                CombatLight, UpgradeColor, Dissolve, Cutoff);
        }
        Batches[BatchIndex].Add(EntityManager.GetComponentData<LocalToWorld>(Entity).Value);
    }

    private static Vector4 ReadColor(Material Material, string Property, Vector4 Fallback)
    {
        if (Material.HasProperty(Property))
        {
            return Material.GetColor(Property);
        }
        return Fallback;
    }

    protected override void OnDestroy()
    {
        foreach (BrowserSkinMesh Skin in Skins.Values)
        {
            Skin.Dispose();
        }
        foreach (Material Material in InstancedMaterials.Values)
        {
            UnityEngine.Object.Destroy(Material);
        }
    }
}

internal sealed class BrowserDrawBatch
{
    private Mesh DrawMesh;
    private int SubMeshIndex;
    private RenderParams Parameters;
    private readonly MaterialPropertyBlock Properties = new();
    private Matrix4x4[] Transforms = new Matrix4x4[16];
    private Bounds[] InstanceBounds = new Bounds[16];
    private int InstanceCount;
    private Bounds DrawBounds;

    public void Reset(Mesh Mesh, Material Material, int SubMesh, RenderFilterSettings Filter, Vector4 Color,
        Vector4 Emission, Vector4 CombatLight, Vector4 UpgradeColor, float Dissolve, float Cutoff)
    {
        DrawMesh = Mesh;
        SubMeshIndex = SubMesh;
        InstanceCount = 0;
        Properties.SetVector("_BaseColor", Color);
        Properties.SetVector("_EmissionColor", Emission);
        Properties.SetVector("_CombatLight", CombatLight);
        Properties.SetVector("_UpgradeColor", UpgradeColor);
        Properties.SetFloat("_CorpseDissolve", Dissolve);
        Properties.SetFloat("_Cutoff", Cutoff);
        Parameters = new RenderParams(Material)
        {
            matProps = Properties, layer = Filter.Layer, renderingLayerMask = Filter.RenderingLayerMask,
            shadowCastingMode = Filter.ShadowCastingMode, receiveShadows = Filter.ReceiveShadows,
            motionVectorMode = MotionVectorGenerationMode.Camera, lightProbeUsage = LightProbeUsage.BlendProbes
        };
    }

    public void Add(Matrix4x4 Transform)
    {
        if (InstanceCount == Transforms.Length)
        {
            Array.Resize(ref Transforms, Transforms.Length * 2);
            Array.Resize(ref InstanceBounds, Transforms.Length);
        }
        Transforms[InstanceCount] = Transform;
        Vector3 Extents = DrawMesh.bounds.extents;
        var WorldBounds = new Bounds(Transform.MultiplyPoint3x4(DrawMesh.bounds.center), Vector3.zero);
        WorldBounds.extents = new Vector3(
            Mathf.Abs(Transform.m00) * Extents.x + Mathf.Abs(Transform.m01) * Extents.y + Mathf.Abs(Transform.m02) * Extents.z,
            Mathf.Abs(Transform.m10) * Extents.x + Mathf.Abs(Transform.m11) * Extents.y + Mathf.Abs(Transform.m12) * Extents.z,
            Mathf.Abs(Transform.m20) * Extents.x + Mathf.Abs(Transform.m21) * Extents.y + Mathf.Abs(Transform.m22) * Extents.z);
        InstanceBounds[InstanceCount] = WorldBounds;
        if (InstanceCount == 0)
        {
            DrawBounds = WorldBounds;
        }
        else
        {
            DrawBounds.Encapsulate(WorldBounds);
        }
        InstanceCount++;
    }

    public void Draw()
    {
        Parameters.worldBounds = DrawBounds;
        if (InstanceCount == 1 || Parameters.material.renderQueue >= 3000 || !SystemInfo.supportsInstancing)
        {
            for (int Index = 0; Index < InstanceCount; Index++)
            {
                Parameters.worldBounds = InstanceBounds[Index];
                Graphics.RenderMesh(Parameters, DrawMesh, SubMeshIndex, Transforms[Index]);
            }
            return;
        }
        for (int Offset = 0; Offset < InstanceCount; Offset += 256)
        {
            Graphics.RenderMeshInstanced(Parameters, DrawMesh, SubMeshIndex, Transforms, Math.Min(256, InstanceCount - Offset), Offset);
        }
    }
}

internal sealed class BrowserSkinMesh : IDisposable
{
    public readonly Mesh Mesh;
    private readonly BlobAssetReference<BrowserSkinGeometry> SkinGeometry;
    private NativeArray<Vector3> Positions;
    private NativeArray<Vector3> Normals;
    private NativeArray<Vector4> Tangents;

    public BrowserSkinMesh(BlobAssetReference<BrowserSkinGeometry> Geometry)
    {
        SkinGeometry = Geometry;
        ref BrowserSkinGeometry Source = ref Geometry.Value;
        Positions = new NativeArray<Vector3>(Source.Vertices.Length, Allocator.Persistent);
        Normals = new NativeArray<Vector3>(Source.Vertices.Length, Allocator.Persistent);
        Tangents = new NativeArray<Vector4>(Source.Vertices.Length, Allocator.Persistent);
        var Coordinates = new Vector2[Source.Vertices.Length];
        for (int Index = 0; Index < Coordinates.Length; Index++)
        {
            Positions[Index] = Source.Vertices[Index].Position;
            Coordinates[Index] = Source.Vertices[Index].Coordinates;
        }
        Mesh = new Mesh { name = "Browser character skin", indexFormat = IndexFormat.UInt32 };
        Mesh.MarkDynamic();
        Mesh.SetVertices(Positions);
        Mesh.uv = Coordinates;
        Mesh.subMeshCount = Source.SubMeshOffsets.Length - 1;
        for (int SubMesh = 0; SubMesh < Mesh.subMeshCount; SubMesh++)
        {
            int Start = Source.SubMeshOffsets[SubMesh];
            int[] Indices = new int[Source.SubMeshOffsets[SubMesh + 1] - Start];
            for (int Index = 0; Index < Indices.Length; Index++)
            {
                Indices[Index] = Source.Indices[Start + Index];
            }
            Mesh.SetIndices(Indices, MeshTopology.Triangles, SubMesh, false);
        }
        Mesh.bounds = new Bounds(Source.Center, Source.Extents * 2);
    }

    public void Update(DynamicBuffer<SkinMatrix> Matrices)
    {
        new BrowserSkinningJob
        {
            Geometry = SkinGeometry, Matrices = Matrices.AsNativeArray(),
            Positions = Positions, Normals = Normals, Tangents = Tangents
        }.Schedule(Positions.Length, 128).Complete();
        const MeshUpdateFlags Flags = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;
        Mesh.SetVertices(Positions, 0, Positions.Length, Flags);
        Mesh.SetNormals(Normals, 0, Normals.Length, Flags);
        Mesh.SetTangents(Tangents, 0, Tangents.Length, Flags);
    }

    public void Dispose()
    {
        Positions.Dispose();
        Normals.Dispose();
        Tangents.Dispose();
        UnityEngine.Object.Destroy(Mesh);
    }
}

[BurstCompile]
internal struct BrowserSkinningJob : IJobParallelFor
{
    [ReadOnly] public BlobAssetReference<BrowserSkinGeometry> Geometry;
    [ReadOnly] public NativeArray<SkinMatrix> Matrices;
    public NativeArray<Vector3> Positions;
    public NativeArray<Vector3> Normals;
    public NativeArray<Vector4> Tangents;

    public void Execute(int Index)
    {
        ref BrowserSkinVertex Vertex = ref Geometry.Value.Vertices[Index];
        float3x4 Transform = Matrices[Vertex.Bones.x].Value * Vertex.Weights.x +
            Matrices[Vertex.Bones.y].Value * Vertex.Weights.y +
            Matrices[Vertex.Bones.z].Value * Vertex.Weights.z +
            Matrices[Vertex.Bones.w].Value * Vertex.Weights.w;
        float3x3 Rotation = new float3x3(Transform.c0, Transform.c1, Transform.c2);
        Positions[Index] = math.mul(Rotation, Vertex.Position) + Transform.c3;
        Normals[Index] = math.normalizesafe(math.mul(Rotation, Vertex.Normal));
        Tangents[Index] = new float4(math.normalizesafe(math.mul(Rotation, Vertex.Tangent.xyz)), Vertex.Tangent.w);
    }
}
#endif
