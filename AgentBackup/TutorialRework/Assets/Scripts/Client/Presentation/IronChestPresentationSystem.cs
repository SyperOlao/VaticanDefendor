#if !UNITY_SERVER || UNITY_EDITOR
using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Rendering;
using Unity.Transforms;
using UnityEngine.Rendering;
using VaticanDefendor.Content;
using VaticanDefendor.RunEconomy;
using VaticanDefendor.Session;

[WorldSystemFilter(WorldSystemFilterFlags.ClientSimulation | WorldSystemFilterFlags.Presentation)]
[UpdateInGroup(typeof(PresentationSystemGroup))]
[UpdateBefore(typeof(EntitiesGraphicsSystem))]
public partial class IronChestPresentationSystem : SystemBase
{
    private struct ChestVisual
    {
        public Entity Body;
        public Entity Lid;
        public float3 Position;
        public float Progress;
    }

    private readonly List<ChestVisual> Visuals = new List<ChestVisual>();
    private EntityQuery ChestOwner;
    private Entity Owner;
    private RenderMeshArray RenderMeshes;
    private bool bRenderMeshesReady;
    private ClientPresentationDefinition Settings;

    protected override void OnCreate()
    {
        ChestOwner = GetEntityQuery(typeof(IronChest), typeof(ChurchTag));
    }

    public void Initialize(ClientPresentationDefinition Presentation)
    {
        Settings = Presentation;
    }

    protected override void OnUpdate()
    {
        ChestOwner.TryGetSingletonEntity<ChurchTag>(out Entity CurrentOwner);
        if (Owner != CurrentOwner)
        {
            TrimVisuals(0);
            Owner = CurrentOwner;
        }
        if (Owner == Entity.Null || Settings == null || Settings.IronChestBody == null ||
            Settings.IronChestLid == null || Settings.IronChestMaterial == null)
        {
            return;
        }
        using NativeArray<IronChest> Chests = EntityManager.GetBuffer<IronChest>(Owner, true).ToNativeArray(Allocator.Temp);
        if (Chests.Length == 0)
        {
            TrimVisuals(0);
            return;
        }
        if (!bRenderMeshesReady)
        {
            RenderMeshes = new RenderMeshArray(new[] { Settings.IronChestMaterial },
                new[] { Settings.IronChestBody, Settings.IronChestLid });
            RenderMeshes.Retain();
            bRenderMeshesReady = true;
        }
        float AnimationStep = UnityEngine.Time.unscaledDeltaTime * 5f;
        if (SystemAPI.TryGetSingleton(out VaticanDefendor.Client.ClientRunStatus Status) && Status.Paused != 0)
        {
            AnimationStep = 0;
        }
        TrimVisuals(Chests.Length);
        for (int ChestIndex = 0; ChestIndex < Chests.Length; ChestIndex++)
        {
            IronChest Chest = Chests[ChestIndex];
            if (ChestIndex == Visuals.Count)
            {
                Visuals.Add(new ChestVisual { Body = CreatePart(0), Lid = CreatePart(1), Position = Chest.Position, Progress = Chest.OpeningProgress });
            }
            ChestVisual Visual = Visuals[ChestIndex];
            if (math.any(Visual.Position != Chest.Position))
            {
                Visual.Position = Chest.Position;
                Visual.Progress = Chest.OpeningProgress;
            }
            Visual.Progress += math.clamp(Chest.OpeningProgress - Visual.Progress, -AnimationStep, AnimationStep);
            Visuals[ChestIndex] = Visual;

            const float Scale = IronChest.ModelScale;
            quaternion Rotation = quaternion.RotateY(Chest.Rotation);
            float3 Position = Chest.Position + new float3(0, 0.07f * IronChest.SizeFactor * math.sin(math.PI * Visual.Progress), 0);
            float4x4 Body = float4x4.TRS(Position, Rotation, new float3(Scale));
            float Remaining = 1 - Visual.Progress;
            float LidAngle = math.radians(-105f) * (1 - Remaining * Remaining * (1 - 2.4f * Visual.Progress));
            EntityManager.SetComponentData(Visual.Body, new LocalToWorld { Value = Body });
            EntityManager.SetComponentData(Visual.Lid, new LocalToWorld
            {
                Value = math.mul(Body, float4x4.TRS(new float3(0, 1.30f, -0.87f), quaternion.RotateX(LidAngle), new float3(1)))
            });
        }
    }

    private Entity CreatePart(int MeshIndex)
    {
        Entity Part = EntityManager.CreateEntity();
        RenderMeshUtility.AddComponents(Part, EntityManager,
            new RenderMeshDescription(ShadowCastingMode.On, true), RenderMeshes,
            MaterialMeshInfo.FromRenderMeshArrayIndices(0, MeshIndex));
        return Part;
    }

    private void TrimVisuals(int Count)
    {
        for (int Index = Visuals.Count - 1; Index >= Count; Index--)
        {
            EntityManager.DestroyEntity(Visuals[Index].Body);
            EntityManager.DestroyEntity(Visuals[Index].Lid);
            Visuals.RemoveAt(Index);
        }
    }

    protected override void OnDestroy()
    {
        if (bRenderMeshesReady)
        {
            RenderMeshes.Release();
        }
    }
}
#endif
