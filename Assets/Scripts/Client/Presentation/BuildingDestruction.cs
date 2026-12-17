#if !UNITY_SERVER || UNITY_EDITOR
using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEngine;
using UnityEngine.Rendering;
using VaticanDefendor.Combat;
using VaticanDefendor.Construction;

internal struct BuildingVisualState : ICleanupComponentData
{
    public float3 Position;
    public StructureKind Kind;
    public int Level;
    public TowerBranch Branch;
    public Matrix4x4 Placement;
    public int Addition;
    public Matrix4x4 AdditionPlacement;
    public bool Collapsed;
}

public partial class EcsWorldPresentationSystem
{
    private readonly Dictionary<string, int> _siegeModels = new();
    private readonly Dictionary<StructureKind, int> _ruins = new();

    private void InitializeSiegeModels(CombatRenderCatalog Catalog)
    {
        for (int Index = 0; Index < Catalog.Models.Length; Index++)
        {
            _siegeModels[Catalog.Models[Index].Name] = Index;
        }
        foreach (StructureKind Kind in _buildingModels.Keys)
        {
            _ruins.Add(Kind, _siegeModels["Ruins" + Kind]);
        }
    }

    private void BuildStructureVisual(Entity Owner, StructureInstance Structure)
    {
        StructureKind Kind = Structure.Kind;
        var Building = _buildingModels[Kind];
        TowerBranch Branch = EntityManager.GetComponentData<StructureCombatState>(Owner).Branch;
        Quaternion Rotation = Quaternion.Euler(0, Structure.RotationRadians * Mathf.Rad2Deg, 0);
        float2 Extents = ConstructionGeometry.HalfExtents(Kind, Structure.HalfExtent);
        float Height = Building.HeightMeters;
        float BodyHeight = Height;
        string Addition = null;
        Vector3 ReferenceSize = Vector3.one;
        if (Kind == StructureKind.Church)
        {
            ReferenceSize = new Vector3(5.2f, 6.3f, 5.2f);
        }
        else if (Kind == StructureKind.Tower)
        {
            ReferenceSize = new Vector3(3.4f, 5.3f, 3.4f);
        }
        if (Structure.Level == 1 && (Kind == StructureKind.Wall || Kind == StructureKind.Tower))
        {
            BodyHeight *= 0.79f;
        }
        if (Structure.Level > 1)
        {
            switch (Kind)
            {
                case StructureKind.Wall:
                    Addition = "Wall" + math.min(3, Structure.Level);
                    ReferenceSize = new Vector3(0.61f, 2, 2.4f);
                    BodyHeight *= 0.81f;
                    break;
                case StructureKind.HealingShrine:
                    Addition = "HealingShrine" + math.min(3, Structure.Level);
                    ReferenceSize = new Vector3(2.8f, 2, 2.8f);
                    BodyHeight *= 0.72f;
                    break;
                case StructureKind.Church:
                    Addition = "Church" + math.min(5, Structure.Level);
                    break;
                case StructureKind.Tower:
                    Addition = "Tower2";
                    if (Branch == TowerBranch.Cannon)
                    {
                        Addition = "TowerCannon";
                    }
                    else if (Branch == TowerBranch.Archers || Structure.Level >= 3)
                    {
                        Addition = "TowerArchers";
                    }
                    BodyHeight *= 0.76f;
                    break;
            }
        }
        Vector3 Size = Building.Bounds.size;
        Vector3 Center = Building.Bounds.center;
        Vector3 Scale = new Vector3(2 * Extents.x / Size.x, BodyHeight / Size.y, 2 * Extents.y / Size.z);
        if (Kind == StructureKind.Church && Structure.Level > 1)
        {
            Scale.x *= 0.76f;
        }
        Matrix4x4 Placement = Matrix4x4.TRS(Vector3.zero, Rotation, Scale) *
            Matrix4x4.Translate(new Vector3(-Center.x, -Building.Bounds.min.y, -Center.z));
        Vector3 Fit = new Vector3(2 * Extents.x / ReferenceSize.x, Height / ReferenceSize.y, 2 * Extents.y / ReferenceSize.z);
        int Upgrade = -1;
        if (Addition != null)
        {
            Upgrade = _siegeModels[Addition];
        }
        Matrix4x4 UpgradePlacement = Matrix4x4.TRS(Vector3.zero, Rotation, Fit);
        EntityManager.SetComponentData(Owner, new BuildingVisualState
        {
            Kind = Kind, Level = Structure.Level, Branch = Branch, Placement = Placement,
            Addition = Upgrade, AdditionPlacement = UpgradePlacement,
            Position = EntityManager.GetComponentData<LocalTransform>(Owner).Position
        });
        EntityManager.SetComponentData(Owner, new BuildingOcclusion
        {
            Extents = new float3(Extents.x, Height * 0.5f, Extents.y),
            CenterHeight = Height * 0.5f, Rotation = Structure.RotationRadians, Opacity = 1
        });
        AddModel(Owner, Building.Index, Placement, Shadows: ShadowCastingMode.On);
        AddOrnaments(Owner, Kind, UpgradePlacement);
        if (Upgrade >= 0)
        {
            AddModel(Owner, Upgrade, UpgradePlacement, Shadows: ShadowCastingMode.On);
            if (Branch == TowerBranch.Cannon)
            {
                AddModel(Owner, _siegeModels["Bombard"], Matrix4x4.TRS(Vector3.up * Height * 0.89f,
                    Quaternion.Euler(-8, 0, 0), Fit), Shadows: ShadowCastingMode.On);
            }
        }
    }

    private void AddOrnaments(Entity Owner, StructureKind Kind, Matrix4x4 Placement)
    {
        if (Kind == StructureKind.Church)
        {
            AddModel(Owner, _siegeModels["Basilica"], Placement, Shadows: ShadowCastingMode.On);
        }
        else if (Kind == StructureKind.Tower)
        {
            AddModel(Owner, _siegeModels["WatchLights"], Placement, Shadows: ShadowCastingMode.On);
        }
    }

    private void UpdateStructureVisual(Entity Owner, CombatHealth Health)
    {
        BuildingVisualState State = EntityManager.GetComponentData<BuildingVisualState>(Owner);
        if (Health.Dead != 0)
        {
            CollapseBuilding(Owner);
            return;
        }
        StructureInstance Structure = EntityManager.GetComponentData<StructureInstance>(Owner);
        if (State.Level != Structure.Level || State.Branch != EntityManager.GetComponentData<StructureCombatState>(Owner).Branch)
        {
            using var Children = EntityManager.GetBuffer<WorldVisualChild>(Owner).ToNativeArray(Allocator.Temp);
            foreach (WorldVisualChild Child in Children)
            {
                EntityManager.DestroyEntity(Child.Value);
            }
            EntityManager.GetBuffer<WorldVisualChild>(Owner).Clear();
            BuildStructureVisual(Owner, Structure);
        }
        float Fraction = Health.Current / math.max(1, Health.Maximum);
        if (Fraction <= _presentation.SmokeHealthFraction)
        {
            GameObject Plume = _presentation.BuildingSmoke;
            if (Fraction <= _presentation.FireHealthFraction)
            {
                Plume = _presentation.BuildingFire;
            }
            float Height = _buildingModels[State.Kind].HeightMeters;
            float Opacity = EntityManager.GetComponentData<BuildingOcclusion>(Owner).Opacity;
            if (Opacity <= _presentation.ObstructingBuildingOpacity)
            {
                return;
            }
            float Size = math.clamp(Height * 0.28f, 0.7f, 1.5f) * math.unlerp(_presentation.ObstructingBuildingOpacity, 1, Opacity);
            float EmitterHeight = Height * 0.78f;
            if (State.Kind == StructureKind.Church || State.Kind == StructureKind.Tower && State.Level >= 3 && State.Branch != TowerBranch.Cannon)
            {
                EmitterHeight = Height;
            }
            FollowCombatEffect(Owner, Plume, State.Position + math.up() * EmitterHeight,
                new float2(0, 1), Size, -1);
        }
    }

    private void ShedMasonry(BuildingVisualState State, uint Sequence)
    {
        float Height = _buildingModels[State.Kind].HeightMeters;
        for (int Chip = 0; Chip < 4; Chip++)
        {
            float Angle = Sequence * 2.4f + Chip * 1.57f;
            float2 Direction = new float2(math.cos(Angle), math.sin(Angle));
            SpawnEffect(State.Position + math.up() * Height * 0.66f, new WorldCombatEffect
            {
                Kind = WorldCombatEffect.Masonry, Color = new float4(1), Direction = Direction,
                Scale = new float3(0.8f), Duration = 0.83f,
                Velocity = new float3(Direction.x, 0.33f, Direction.y) * 3.6f
            });
        }
    }

    private void CollapseBuilding(Entity Owner)
    {
        BuildingVisualState State = EntityManager.GetComponentData<BuildingVisualState>(Owner);
        if (State.Collapsed)
        {
            return;
        }
        if (_lanterns.Remove(Owner, out Light Lamp))
        {
            Object.Destroy(Lamp.gameObject);
        }
        State.Collapsed = true;
        EntityManager.SetComponentData(Owner, State);
        float Height = _buildingModels[State.Kind].HeightMeters;
        Entity Rubble = EntityManager.CreateEntity(typeof(LocalTransform), typeof(WorldCombatEffect));
        EntityManager.SetComponentData(Rubble, LocalTransform.FromPosition(State.Position));
        EntityManager.SetComponentData(Rubble, new WorldCombatEffect
        {
            Kind = WorldCombatEffect.Collapse, Duration = _presentation.CollapseSeconds,
            Scale = new float3(Height * 0.26f, Height * 1.25f, 0)
        });
        EntityManager.AddBuffer<WorldVisualChild>(Rubble);
        AddModel(Rubble, _ruins[State.Kind], State.Placement, Shadows: ShadowCastingMode.On);
        AddOrnaments(Rubble, State.Kind, State.AdditionPlacement);
        if (State.Addition >= 0)
        {
            AddModel(Rubble, State.Addition, State.AdditionPlacement, Shadows: ShadowCastingMode.On);
        }
        ShedMasonry(State, 0);
        PlayImportedEffect(CombatEffectAssets().LandingDust, State.Position, new float2(0, 1), Height * 0.58f, 1.2f);
    }
}
#endif
