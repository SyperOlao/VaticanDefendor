#if !UNITY_SERVER || UNITY_EDITOR
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.NetCode;
using Unity.Rendering;
using Unity.Transforms;
using UnityEngine;
using UnityEngine.Rendering;
using VaticanDefendor;
using VaticanDefendor.Agents;
using VaticanDefendor.Combat;
using VaticanDefendor.Client.Presentation;
using VaticanDefendor.Client.Shell;
using VaticanDefendor.Construction;
using VaticanDefendor.Content;
using VaticanDefendor.Production;

public struct WorldVisualChild : ICleanupBufferElementData
{
    public Entity Value;
}

public struct WorldVisualFeedback : IComponentData
{
    public uint HitSequence;
    public uint AttackSequence;
    public uint SpecialSequence;
}

public struct WorldDamageNumber : IComponentData
{
    public float Amount;
    public byte Hero;
}

public struct WorldProjectileVisual : IComponentData
{
    public float2 Direction;
    public byte Friendly;
}

public struct WorldCombatEffect : IComponentData
{
    public byte Kind;
    public float Age;
    public float Duration;
    public float3 Scale;
    public float Expansion;
    public float4 Color;
    public float2 Direction;
    public float3 Velocity;
}

public struct WorldVisualAttached : IComponentData { }

public struct WorldVisualPart : IComponentData
{
    public Entity Owner;
    public float4x4 LocalMatrix;
    public float4 Color;
    public float3 Pivot;
    public int WeaponIndex;
    public int Animation;
    public int PartIndex;
    public bool bGatheringTool;
}

[WorldSystemFilter(WorldSystemFilterFlags.ClientSimulation | WorldSystemFilterFlags.Presentation)]
[CreateAfter(typeof(EntitiesGraphicsSystem))]
[UpdateInGroup(typeof(PresentationSystemGroup), OrderFirst = true)]
public partial class EcsWorldPresentationSystem : SystemBase, IClientWorldPresentation
{
    private CombatRenderCatalog _catalog;
    private ClientPresentationDefinition _presentation;
    private readonly Dictionary<StructureKind, (int Index, Bounds Bounds, float HeightMeters)> _buildingModels = new();
    private RenderMeshArray _meshes;
    private int _gatheringShovelModel;
    private EntityQuery _logical;
    private EntityQuery _cleanup;
    private EntityQuery _effects;
    private EntityQuery _damageNumbers;
    private EntityQuery _riverMaps;
    private EntitiesGraphicsSystem _characterGraphics;
    private readonly Dictionary<Mesh, BatchMeshID> _characterMeshes = new();
    private readonly Dictionary<Material, BatchMaterialID> _characterMaterials = new();
    private readonly Dictionary<(int Source, uint Sequence, byte Friendly), Entity> _projectileVisuals = new();
    private readonly HashSet<(int Source, uint Sequence, byte Friendly)> _activeProjectiles = new();
    private readonly List<(int Source, uint Sequence, byte Friendly)> _removedProjectiles = new();

    protected override void OnCreate()
    {
        RequireForUpdate(GetEntityQuery(typeof(CombatFeelSettings)));
        RequireForUpdate<CharacterVisualPrefab>();
        _effects = GetEntityQuery(typeof(WorldCombatEffect));
        _damageNumbers = GetEntityQuery(ComponentType.ReadOnly<WorldDamageNumber>(),
            ComponentType.ReadOnly<WorldCombatEffect>(), ComponentType.ReadOnly<LocalTransform>());
        _riverMaps = GetEntityQuery(typeof(VaticanDefendor.Maps.RiverMapState));
        _buildingOccluders = GetEntityQuery(typeof(BuildingOcclusion), typeof(CombatHealth), typeof(LocalTransform), typeof(WorldVisualChild));
        _logical = GetEntityQuery(new EntityQueryDesc
        {
            All = new[] { ComponentType.ReadOnly<LocalTransform>() },
            Any = new[] { ComponentType.ReadOnly<HeroActionState>(), ComponentType.ReadOnly<CombatTargetTag>(), ComponentType.ReadOnly<StructureInstance>() },
            None = new[] { ComponentType.ReadOnly<WorldVisualAttached>() }
        });
        _cleanup = GetEntityQuery(new EntityQueryDesc
        {
            All = new[] { ComponentType.ReadOnly<WorldVisualChild>() },
            None = new[] { ComponentType.ReadOnly<LocalTransform>() }
        });
    }

    protected override void OnDestroy()
    {
        _meshes.Release();
        EntitiesGraphicsSystem Graphics = _characterGraphics;
        if (Graphics != null)
        {
            foreach (BatchMeshID Mesh in _characterMeshes.Values)
            {
                Graphics.UnregisterMesh(Mesh);
            }
            foreach (BatchMaterialID Material in _characterMaterials.Values)
            {
                Graphics.UnregisterMaterial(Material);
            }
        }
    }

    public void Initialize(CombatRenderCatalog Catalog, ClientPresentationDefinition Presentation)
    {
        if (_catalog != null)
        {
            return;
        }
        if (Catalog == null || Catalog.Models == null || Catalog.Meshes == null || Catalog.Materials == null)
        {
            throw new System.InvalidOperationException("ECS presentation catalog is required.");
        }
        foreach (StructureKind Kind in System.Enum.GetValues(typeof(StructureKind)))
        {
            if (!StructureActionRules.CanInteract(Kind))
            {
                continue;
            }
            string Name = Kind.ToString();
            int ModelIndex = System.Array.FindIndex(Catalog.Models, Model => Model.Name == Name);
            if (ModelIndex < 0)
            {
                throw new System.InvalidOperationException("The ECS presentation catalog is missing the building model: " + Name);
            }
            Vector3 Minimum = Vector3.positiveInfinity;
            Vector3 Maximum = Vector3.negativeInfinity;
            foreach (CombatRenderPartDefinition Part in Catalog.Models[ModelIndex].Parts)
            {
                Bounds MeshBounds = Catalog.Meshes[Part.Mesh].bounds;
                Vector3 Center = Part.Matrix.MultiplyPoint3x4(MeshBounds.center);
                Vector3 Extents = MeshBounds.extents;
                Vector3 Transformed = new Vector3(
                    Mathf.Abs(Part.Matrix.m00) * Extents.x + Mathf.Abs(Part.Matrix.m01) * Extents.y + Mathf.Abs(Part.Matrix.m02) * Extents.z,
                    Mathf.Abs(Part.Matrix.m10) * Extents.x + Mathf.Abs(Part.Matrix.m11) * Extents.y + Mathf.Abs(Part.Matrix.m12) * Extents.z,
                    Mathf.Abs(Part.Matrix.m20) * Extents.x + Mathf.Abs(Part.Matrix.m21) * Extents.y + Mathf.Abs(Part.Matrix.m22) * Extents.z);
                Minimum = Vector3.Min(Minimum, Center - Transformed);
                Maximum = Vector3.Max(Maximum, Center + Transformed);
            }
            Vector3 Size = Maximum - Minimum;
            if (!math.all(math.isfinite((float3)Size)) || math.any((float3)Size <= 0))
            {
                throw new System.InvalidOperationException("The ECS presentation catalog has invalid building bounds: " + Name);
            }
            _buildingModels.Add(Kind, (ModelIndex, new Bounds((Minimum + Maximum) * 0.5f, Size), Presentation.BuildingHeightMeters(Kind)));
        }
        _catalog = Catalog;
        _presentation = Presentation;
        _gatheringShovelModel = System.Array.FindIndex(Catalog.Models, Model => Model.Name == "GatheringShovel");
        if (_gatheringShovelModel < 0)
        {
            throw new System.InvalidOperationException("The ECS presentation catalog is missing the gathering shovel model.");
        }
        if (Presentation.ObstructingBuildingMaterial == null)
        {
            throw new System.InvalidOperationException("The obstructing building material is required.");
        }
        var Materials = new List<Material>(Catalog.Materials);
        _obstructingBuildingMaterialIndex = MaterialMeshInfo.ArrayIndexToStaticIndex(Materials.Count);
        Materials.Add(Presentation.ObstructingBuildingMaterial);
        RiverWorldMaterials RiverMaterials = Resources.Load<RiverWorldMaterials>("RiverWorldMaterials");
        if (RiverMaterials != null)
        {
            foreach (RiverTreeOcclusionMaterial Pair in RiverMaterials.OcclusionMaterials)
            {
                int OpaqueIndex = System.Array.IndexOf(Catalog.Materials, Pair.Opaque);
                if (OpaqueIndex >= 0)
                {
                    _buildingFadeMaterials.Add(MaterialMeshInfo.ArrayIndexToStaticIndex(OpaqueIndex),
                        MaterialMeshInfo.ArrayIndexToStaticIndex(Materials.Count));
                    Materials.Add(Pair.Translucent);
                }
            }
        }
        _meshes = new RenderMeshArray(Materials.ToArray(), Catalog.Meshes);
        _meshes.Retain();
        foreach (CombatStaticDefinition Static in Catalog.StaticObjects)
        {
            if (!_riverMaps.IsEmptyIgnoreFilter)
            {
                break;
            }
            if (Static.ModelIndex >= 45)
            {
                AddModel(Entity.Null, Static.ModelIndex, Static.Matrix);
            }
        }
    }

    public RiverMapConfiguration Surface
    {
        get
        {
            if (_riverMaps.IsEmptyIgnoreFilter)
            {
                return null;
            }
            return EntityManager.GetComponentObject<VaticanDefendor.Maps.RiverMapState>(_riverMaps.GetSingletonEntity()).Configuration;
        }
    }

    public void ReadEnemyPositions(List<Vector3> Positions)
    {
        Positions.Clear();
        foreach (var (Health, Transform) in SystemAPI.Query<RefRO<CombatHealth>, RefRO<LocalTransform>>().WithAll<EnemyAgentTag>())
        {
            if (Health.ValueRO.Dead == 0 && Health.ValueRO.Current > 0)
            {
                Positions.Add(Transform.ValueRO.Position);
            }
        }
    }

    public void ReadDamageNumbers(List<ClientDamageNumber> Numbers)
    {
        Numbers.Clear();
        if (_damageNumbers.IsEmptyIgnoreFilter)
        {
            return;
        }
        using NativeArray<Entity> Effects = _damageNumbers.ToEntityArray(Allocator.Temp);
        foreach (Entity EffectEntity in Effects)
        {
            WorldDamageNumber Damage = EntityManager.GetComponentData<WorldDamageNumber>(EffectEntity);
            WorldCombatEffect Effect = EntityManager.GetComponentData<WorldCombatEffect>(EffectEntity);
            Vector3 Position = EntityManager.GetComponentData<LocalTransform>(EffectEntity).Position;
            Numbers.Add(new ClientDamageNumber(Position, Damage.Amount, 1 - Effect.Age / Effect.Duration, Damage.Hero != 0));
        }
    }

    public float BuildingTop(StructureKind Kind)
    {
        var Building = _buildingModels[Kind];
        return Building.HeightMeters;
    }

    protected override void OnUpdate()
    {
        if (_catalog == null)
        {
            return;
        }
        if (!_logical.IsEmptyIgnoreFilter || !_cleanup.IsEmptyIgnoreFilter)
        {
            Dependency.Complete();
        }
        using (NativeArray<Entity> Removed = _cleanup.ToEntityArray(Allocator.Temp))
        {
            foreach (Entity Owner in Removed)
            {
                using NativeArray<WorldVisualChild> Children = EntityManager.GetBuffer<WorldVisualChild>(Owner).ToNativeArray(Allocator.Temp);
                foreach (WorldVisualChild Child in Children)
                {
                    if (EntityManager.Exists(Child.Value))
                    {
                        EntityManager.DestroyEntity(Child.Value);
                    }
                }
                EntityManager.RemoveComponent<WorldVisualChild>(Owner);
            }
        }
        using (NativeArray<Entity> Logical = _logical.ToEntityArray(Allocator.Temp))
        {
            bool bHasRiverMap = !_riverMaps.IsEmptyIgnoreFilter;
            foreach (Entity Owner in Logical)
            {
                int Model = 4;
                Matrix4x4 ModelTransform = Matrix4x4.identity;
                ShadowCastingMode Shadows = ShadowCastingMode.Off;
                ResourceKind InfiniteDeposit = ResourceKind.None;
                if (EntityManager.HasComponent<HeroActionState>(Owner))
                {
                    Model = 0;
                }
                else if (EntityManager.HasComponent<EnemyCombatTuning>(Owner))
                {
                    EnemyCombatTuning Enemy = EntityManager.GetComponentData<EnemyCombatTuning>(Owner);
                    Model = 4 + Enemy.Kind * 4 + Enemy.ArmorTier;
                }
                else if (EntityManager.HasComponent<StructureInstance>(Owner))
                {
                    StructureInstance Structure = EntityManager.GetComponentData<StructureInstance>(Owner);
                    StructureKind Kind = Structure.Kind;
                    if (Kind == 0 || Kind == StructureKind.Tree || Kind == StructureKind.Rock)
                    {
                        continue;
                    }
                    if (_buildingModels.TryGetValue(Kind, out var Building))
                    {
                        Model = Building.Index;
                        Shadows = ShadowCastingMode.On;
                        float2 Extents = ConstructionGeometry.HalfExtents(Kind, Structure.HalfExtent);
                        Vector3 Size = Building.Bounds.size;
                        Vector3 Center = Building.Bounds.center;
                        Vector3 Scale = new Vector3(2 * Extents.x / Size.x, Building.HeightMeters / Size.y, 2 * Extents.y / Size.z);
                        ModelTransform = Matrix4x4.TRS(Vector3.zero, Quaternion.Euler(0, Structure.RotationRadians * Mathf.Rad2Deg, 0), Scale) *
                            Matrix4x4.Translate(new Vector3(-Center.x, -Building.Bounds.min.y, -Center.z));
                        EntityManager.AddComponentData(Owner, new BuildingOcclusion
                        {
                            Extents = new float3(Extents.x, Building.HeightMeters * 0.5f, Extents.y),
                            CenterHeight = Building.HeightMeters * 0.5f,
                            Rotation = Structure.RotationRadians,
                            Opacity = 1
                        });
                    }
                    else if (Kind == StructureKind.Artillery)
                    {
                        Model = 42;
                    }
                    else if (Kind == StructureKind.ResourceDeposit)
                    {
                        Model = 50;
                        ResourceNode Node = EntityManager.GetComponentData<ResourceNode>(Owner);
                        if (Node.Kind == ResourceKind.Wood)
                        {
                            Model = 45;
                        }
                        if (bHasRiverMap && (Node.Kind == ResourceKind.Wood ||
                            Node.Kind == ResourceKind.Stone || Node.Kind == ResourceKind.Iron))
                        {
                            Model = -1;
                        }
                        if (Node.Infinite != 0)
                        {
                            InfiniteDeposit = Node.Kind;
                        }
                    }
                    else
                    {
                        continue;
                    }
                }
                EntityManager.AddBuffer<WorldVisualChild>(Owner);
                if (EntityManager.HasComponent<HeroActionState>(Owner) || EntityManager.HasComponent<EnemyCombatTuning>(Owner))
                {
                    int Kind = 0;
                    if (EntityManager.HasComponent<EnemyCombatTuning>(Owner))
                    {
                        Kind = EntityManager.GetComponentData<EnemyCombatTuning>(Owner).Kind + 1;
                    }
                    AddCharacter(Owner, Kind);
                    AddModel(Owner, Model, Matrix4x4.identity, true);
                    if (Kind == 0)
                    {
                        AddModel(Owner, 32, Matrix4x4.Translate(new Vector3(0, 0.12f, 0)), Animation: 9);
                        AddModel(Owner, _gatheringShovelModel, Matrix4x4.identity, Shadows: ShadowCastingMode.On, bGatheringTool: true);
                    }
                    if (Kind == 3)
                    {
                        AddModel(Owner, 0, Matrix4x4.identity, true, 1);
                    }
                }
                else
                {
                    if (Model >= 0)
                    {
                        AddModel(Owner, Model, ModelTransform, Shadows: Shadows);
                    }
                    if (InfiniteDeposit != ResourceKind.None)
                    {
                        const float RingRadius = 1.9f;
                        Color Tint = _presentation.InfiniteDepositColor(InfiniteDeposit);
                        AddModel(Owner, 30, Matrix4x4.TRS(new Vector3(0, 0.1f, 0), Quaternion.identity,
                            new Vector3(RingRadius, 1, RingRadius)), TintOverride: Tint);
                    }
                }
                EntityManager.AddComponent<WorldVisualAttached>(Owner);
            }
        }
        Dependency.Complete();
        UpdateEffects();
        UpdateProjectiles();
        UpdateBuildingOcclusion();
    }

    private void UpdateProjectiles()
    {
        _activeProjectiles.Clear();
        using EntityQuery Containers = EntityManager.CreateEntityQuery(typeof(CombatProjectileState));
        using NativeArray<Entity> Entities = Containers.ToEntityArray(Allocator.Temp);
        foreach (Entity Container in Entities)
        {
            using NativeArray<CombatProjectileState> Projectiles = EntityManager.GetBuffer<CombatProjectileState>(Container).ToNativeArray(Allocator.Temp);
            foreach (CombatProjectileState Projectile in Projectiles)
            {
                var Key = (Projectile.SourceId, Projectile.Sequence, Projectile.Friendly);
                _activeProjectiles.Add(Key);
                if (!_projectileVisuals.TryGetValue(Key, out Entity Visual))
                {
                    Visual = EntityManager.CreateEntity(typeof(LocalTransform), typeof(WorldProjectileVisual));
                    EntityManager.AddBuffer<WorldVisualChild>(Visual);
                    AddModel(Visual, 29, Matrix4x4.identity);
                    _projectileVisuals.Add(Key, Visual);
                }
                EntityManager.SetComponentData(Visual, LocalTransform.FromPosition(new float3(Projectile.Position.x, 0.9f, Projectile.Position.y)));
                EntityManager.SetComponentData(Visual, new WorldProjectileVisual { Direction = Projectile.Direction, Friendly = Projectile.Friendly });
            }
        }
        _removedProjectiles.Clear();
        foreach (var Pair in _projectileVisuals)
        {
            if (!_activeProjectiles.Contains(Pair.Key))
            {
                Entity Visual = Pair.Value;
                using NativeArray<WorldVisualChild> Children = EntityManager.GetBuffer<WorldVisualChild>(Visual).ToNativeArray(Allocator.Temp);
                foreach (WorldVisualChild Child in Children)
                {
                    EntityManager.DestroyEntity(Child.Value);
                }
                EntityManager.RemoveComponent<WorldVisualChild>(Visual);
                EntityManager.DestroyEntity(Visual);
                _removedProjectiles.Add(Pair.Key);
            }
        }
        foreach (var Key in _removedProjectiles)
        {
            _projectileVisuals.Remove(Key);
        }
    }

    private void UpdateEffects()
    {
        float Delta = UnityEngine.Time.deltaTime;
        using EntityQuery ActivityQuery = EntityManager.CreateEntityQuery(typeof(VaticanDefendor.Session.RunActivityState));
        if (!ActivityQuery.IsEmptyIgnoreFilter)
        {
            var Activity = ActivityQuery.GetSingleton<VaticanDefendor.Session.RunActivityState>();
            if (Activity.Paused != 0 || Activity.Terminal != 0)
            {
                Delta = 0;
            }
        }
        using (NativeArray<Entity> Effects = _effects.ToEntityArray(Allocator.Temp))
        {
            foreach (Entity EffectEntity in Effects)
            {
                WorldCombatEffect Effect = EntityManager.GetComponentData<WorldCombatEffect>(EffectEntity);
                Effect.Age += Delta;
                if (Effect.Age >= Effect.Duration)
                {
                    using NativeArray<WorldVisualChild> Children = EntityManager.GetBuffer<WorldVisualChild>(EffectEntity).ToNativeArray(Allocator.Temp);
                    foreach (WorldVisualChild Child in Children)
                    {
                        EntityManager.DestroyEntity(Child.Value);
                    }
                    EntityManager.RemoveComponent<WorldVisualChild>(EffectEntity);
                    EntityManager.DestroyEntity(EffectEntity);
                    continue;
                }
                LocalTransform Position = EntityManager.GetComponentData<LocalTransform>(EffectEntity);
                Position.Position += Effect.Velocity * Delta;
                if (Effect.Kind == 1)
                {
                    Effect.Velocity.y -= 8 * Delta;
                }
                EntityManager.SetComponentData(EffectEntity, Position);
                EntityManager.SetComponentData(EffectEntity, Effect);
            }
        }
        using EntityQuery Actors = EntityManager.CreateEntityQuery(typeof(CombatHealth), typeof(LocalTransform));
        using NativeArray<Entity> Entities = Actors.ToEntityArray(Allocator.Temp);
        foreach (Entity Actor in Entities)
        {
            CombatHealth Health = EntityManager.GetComponentData<CombatHealth>(Actor);
            HeroActionState Action = default;
            bool bHero = EntityManager.HasComponent<HeroActionState>(Actor);
            if (bHero)
            {
                Action = EntityManager.GetComponentData<HeroActionState>(Actor);
            }
            if (!EntityManager.HasComponent<WorldVisualFeedback>(Actor))
            {
                EntityManager.AddComponentData(Actor, new WorldVisualFeedback
                {
                    HitSequence = Health.HitSequence, AttackSequence = Action.AttackSequence, SpecialSequence = Action.SpecialSequence
                });
                continue;
            }
            WorldVisualFeedback Previous = EntityManager.GetComponentData<WorldVisualFeedback>(Actor);
            float3 Position = EntityManager.GetComponentData<LocalTransform>(Actor).Position;
            if (Health.HitSequence > Previous.HitSequence && EntityManager.HasComponent<CombatImpactState>(Actor))
            {
                CombatImpactState Impact = EntityManager.GetComponentData<CombatImpactState>(Actor);
                float4 Color = new float4(1, 0.8f, 0.3f, 1);
                if (bHero)
                {
                    Color = new float4(1, 0.25f, 0.12f, 1);
                }
                if (ClientCombatDisplaySettings.DamageNumbers && _effects.CalculateEntityCount() < 128)
                {
                    Entity Number = EntityManager.CreateEntity(typeof(LocalTransform), typeof(WorldCombatEffect), typeof(WorldDamageNumber));
                    EntityManager.SetComponentData(Number, LocalTransform.FromPosition(Position + new float3(0, 1.8f, 0)));
                    byte HeroNumber = 0;
                    if (bHero)
                    {
                        HeroNumber = 1;
                    }
                    EntityManager.SetComponentData(Number, new WorldDamageNumber { Amount = Impact.LastDamage, Hero = HeroNumber });
                    EntityManager.SetComponentData(Number, new WorldCombatEffect { Kind = 2, Duration = 0.65f, Velocity = new float3(0, 1.4f, 0) });
                    EntityManager.AddBuffer<WorldVisualChild>(Number);
                }
                for (int Index = 0; Index < 4; Index++)
                {
                    float Angle = Index * math.PI * 0.5f;
                    SpawnEffect(41, Position + new float3(0, 0.8f, 0), new WorldCombatEffect
                    {
                        Kind = 1, Duration = 0.22f, Scale = new float3(0.45f), Color = Color,
                        Direction = Impact.Direction,
                        Velocity = new float3(math.sin(Angle) * 2, 2, math.cos(Angle) * 2)
                    });
                }
            }
            if (bHero && Action.AttackSequence > Previous.AttackSequence && Action.MotionKind != 2 &&
                Action.SpecialRecoveryRemaining <= 0)
            {
                DynamicBuffer<EquippedWeapon> Weapons = EntityManager.GetBuffer<EquippedWeapon>(Actor);
                EquippedWeapon Weapon = Weapons[Action.ActiveSlot];
                float Radius = Weapon.Range;
                if (Action.MotionKind == 1)
                {
                    Radius = Weapon.DashRange;
                }
                float Width = Radius;
                if (Weapon.ModelIndex == 1)
                {
                    Width = Weapon.HalfWidth;
                }
                SpawnEffect(31 + Weapon.ModelIndex, Position + new float3(0, 0.1f, 0), new WorldCombatEffect
                {
                    Duration = 0.16f, Scale = new float3(Width, 1, Radius),
                    Color = WeaponColor(Weapon.ModelIndex), Direction = Action.Facing
                });
            }
            if (bHero && Action.SpecialSequence > Previous.SpecialSequence)
            {
                SpawnEffect(30, Position + new float3(0, 0.1f, 0), new WorldCombatEffect
                {
                    Duration = 0.4f, Expansion = 0.5f, Scale = new float3(Action.SpecialVisualRadius, 1, Action.SpecialVisualRadius),
                    Color = WeaponColor(Action.SpecialWeaponIndex), Direction = Action.Facing
                });
                for (int Index = 0; Index < 12; Index++)
                {
                    float Angle = Index * math.PI / 6;
                    SpawnEffect(41, Position + new float3(0, 0.4f, 0), new WorldCombatEffect
                    {
                        Kind = 1, Duration = 0.5f, Scale = new float3(0.7f), Color = WeaponColor(Action.SpecialWeaponIndex),
                        Direction = Action.Facing,
                        Velocity = new float3(math.sin(Angle), 0.6f, math.cos(Angle)) * Action.SpecialVisualRadius * 2
                    });
                }
            }
            Previous.HitSequence = math.max(Previous.HitSequence, Health.HitSequence);
            Previous.AttackSequence = math.max(Previous.AttackSequence, Action.AttackSequence);
            Previous.SpecialSequence = math.max(Previous.SpecialSequence, Action.SpecialSequence);
            EntityManager.SetComponentData(Actor, Previous);
        }
    }

    private static float4 WeaponColor(int ModelIndex)
    {
        if (ModelIndex == 1)
        {
            return new float4(0.25f, 0.8f, 1, 0.65f);
        }
        if (ModelIndex == 2)
        {
            return new float4(1, 0.35f, 0.25f, 0.65f);
        }
        return new float4(1, 0.67f, 0.24f, 0.65f);
    }

    private void SpawnEffect(int ModelIndex, float3 Position, WorldCombatEffect Effect)
    {
        if (_effects.CalculateEntityCount() >= 128)
        {
            return;
        }
        Entity EffectEntity = EntityManager.CreateEntity(typeof(LocalTransform), typeof(WorldCombatEffect));
        EntityManager.SetComponentData(EffectEntity, LocalTransform.FromPosition(Position));
        EntityManager.SetComponentData(EffectEntity, Effect);
        EntityManager.AddBuffer<WorldVisualChild>(EffectEntity);
        AddModel(EffectEntity, ModelIndex, Matrix4x4.identity);
    }

    private void AddCharacter(Entity Owner, int Kind)
    {
        using EntityQuery Collection = EntityManager.CreateEntityQuery(typeof(CharacterVisualPrefab));
        using NativeArray<CharacterVisualPrefab> Entries = Collection.GetSingletonBuffer<CharacterVisualPrefab>().ToNativeArray(Allocator.Temp);
        CharacterVisualPrefab Entry = default;
        foreach (CharacterVisualPrefab Candidate in Entries)
        {
            if (Candidate.Kind == Kind)
            {
                Entry = Candidate;
                break;
            }
        }
        if (Entry.Value == Entity.Null)
        {
            throw new System.InvalidOperationException("Character visual prefab is missing for kind: " + Kind);
        }
        Entity Root = EntityManager.Instantiate(Entry.Value);
        CharacterVisualRoot State = EntityManager.GetComponentData<CharacterVisualRoot>(Root);
        State.Owner = Owner;
        State.Color = Entry.Color;
        State.Scale = Entry.Scale;
        EntityManager.SetComponentData(Root, State);
        EntityManager.AddComponentData(Owner, new CharacterVisualInstance { Root = Root });
        using NativeArray<LinkedEntityGroup> Linked = EntityManager.GetBuffer<LinkedEntityGroup>(Root).ToNativeArray(Allocator.Temp);
        EntitiesGraphicsSystem Graphics = World.GetExistingSystemManaged<EntitiesGraphicsSystem>();
        _characterGraphics = Graphics;
        foreach (LinkedEntityGroup Child in Linked)
        {
            if (EntityManager.HasComponent<LocalToWorld>(Child.Value))
            {
                EntityManager.AddComponentData(Child.Value, new CharacterRenderTransform
                {
                    Root = Root, LocalMatrix = EntityManager.GetComponentData<LocalToWorld>(Child.Value).Value
                });
            }
            if (EntityManager.HasComponent<MaterialMeshInfo>(Child.Value))
            {
                MaterialMeshInfo Information = EntityManager.GetComponentData<MaterialMeshInfo>(Child.Value);
                RenderMeshArray Meshes = EntityManager.GetSharedComponent<RenderMeshArray>(Child.Value);
                Mesh Mesh = Meshes.GetMesh(Information);
                Material Material = Meshes.GetMaterial(Information);
                if (!_characterMeshes.TryGetValue(Mesh, out BatchMeshID MeshId))
                {
                    MeshId = Graphics.RegisterMesh(Mesh);
                    _characterMeshes.Add(Mesh, MeshId);
                }
                if (!_characterMaterials.TryGetValue(Material, out BatchMaterialID MaterialId))
                {
                    MaterialId = Graphics.RegisterMaterial(Material);
                    _characterMaterials.Add(Material, MaterialId);
                }
                EntityManager.SetComponentData(Child.Value, new MaterialMeshInfo(MaterialId, MeshId, Information.SubMesh));
                RenderBounds Bounds = EntityManager.GetComponentData<RenderBounds>(Child.Value);
                Bounds.Value.Extents += new float3(1.5f);
                EntityManager.SetComponentData(Child.Value, Bounds);
                if (!EntityManager.HasComponent<URPMaterialPropertyBaseColor>(Child.Value))
                {
                    EntityManager.AddComponentData(Child.Value, new URPMaterialPropertyBaseColor { Value = new float4(1) });
                }
            }
        }
        EntityManager.GetBuffer<WorldVisualChild>(Owner).Add(new WorldVisualChild { Value = Root });
    }

    private void AddModel(Entity Owner, int ModelIndex, Matrix4x4 Matrix, bool bCharacterParts = false,
        int WeaponFilter = -1, int Animation = -1, Color? TintOverride = null, ShadowCastingMode Shadows = ShadowCastingMode.Off,
        bool bGatheringTool = false)
    {
        CombatRenderModelDefinition Model = _catalog.Models[ModelIndex];
        foreach (CombatRenderPartDefinition Part in Model.Parts)
        {
            if (bCharacterParts && Part.WeaponIndex < 0 && Part.Animation < 4)
            {
                continue;
            }
            if (WeaponFilter >= 0 && Part.WeaponIndex != WeaponFilter)
            {
                continue;
            }
            Entity Child = EntityManager.CreateEntity();
            RenderMeshUtility.AddComponents(Child, EntityManager,
                new RenderMeshDescription(Shadows, true), _meshes,
                MaterialMeshInfo.FromRenderMeshArrayIndices(Part.Materials[0], Part.Mesh, (ushort)Part.Submesh));
            int PartAnimation = Part.Animation;
            if (Animation >= 0)
            {
                PartAnimation = Animation;
            }
            Color ModelColor = TintOverride ?? Part.Color;
            float4 Tint = new float4(ModelColor.r, ModelColor.g, ModelColor.b, ModelColor.a);
            EntityManager.AddComponentData(Child, new WorldVisualPart
            {
                Owner = Owner,
                LocalMatrix = math.mul((float4x4)Matrix, (float4x4)Part.Matrix),
                Color = Tint,
                Pivot = Part.Pivot,
                WeaponIndex = Part.WeaponIndex,
                Animation = PartAnimation,
                PartIndex = Part.PartIndex,
                bGatheringTool = bGatheringTool
            });
            if (QualitySettings.activeColorSpace == ColorSpace.Linear)
            {
                Tint = CombatRenderColor.ToLinear(Tint);
            }
            EntityManager.AddComponentData(Child, new URPMaterialPropertyBaseColor { Value = Tint });
            EntityManager.SetComponentData(Child, new LocalToWorld { Value = math.mul((float4x4)Matrix, (float4x4)Part.Matrix) });
            if (Owner != Entity.Null)
            {
                EntityManager.GetBuffer<WorldVisualChild>(Owner).Add(new WorldVisualChild { Value = Child });
            }
        }
    }
}

[WorldSystemFilter(WorldSystemFilterFlags.ClientSimulation | WorldSystemFilterFlags.Presentation)]
[UpdateInGroup(typeof(PresentationSystemGroup))]
[UpdateAfter(typeof(CharacterAnimationSystem))]
[UpdateBefore(typeof(EntitiesGraphicsSystem))]
public partial class WorldVisualPartSystem : SystemBase
{
    protected override void OnCreate()
    {
        RequireForUpdate<CombatFeelSettings>();
        RequireForUpdate<HeroActionTuning>();
    }

    protected override void OnUpdate()
    {
        CombatFeelConfiguration Feel = SystemAPI.ManagedAPI.GetSingleton<CombatFeelSettings>().Configuration;
        Dependency = new WorldVisualAnimationJob
        {
            Instances = GetComponentLookup<CharacterVisualInstance>(true),
            Characters = GetComponentLookup<CharacterVisualRoot>(true),
            Hands = GetComponentLookup<CharacterHandPose>(true),
            Positions = GetComponentLookup<LocalTransform>(true),
            Health = GetComponentLookup<CombatHealth>(true),
            Actions = GetComponentLookup<HeroActionState>(true),
            Impacts = GetComponentLookup<CombatImpactState>(true),
            Effects = GetComponentLookup<WorldCombatEffect>(true),
            Projectiles = GetComponentLookup<WorldProjectileVisual>(true),
            FlashDuration = Feel.HitFlashDuration,
            CorpseDuration = Feel.CorpseDuration,
            SwingDuration = Feel.SwingDuration,
            FinishDuration = Feel.SpecialFinishDuration,
            ChargeDuration = SystemAPI.GetSingleton<HeroActionTuning>().ChargeSeconds,
            SpecialThrustHalfWidth = Feel.SpecialThrustHalfWidth,
            Weapons = GetBufferLookup<EquippedWeapon>(true),
            Nodes = GetComponentLookup<ResourceNode>(true),
            EnemyAttacks = GetComponentLookup<EnemyCombatAttackState>(true),
            EnemyTuning = GetComponentLookup<EnemyCombatTuning>(true),
            bLinear = QualitySettings.activeColorSpace == ColorSpace.Linear
        }.ScheduleParallel(Dependency);
    }

}

[BurstCompile]
public partial struct WorldVisualAnimationJob : IJobEntity
{
    [ReadOnly] public ComponentLookup<CharacterVisualInstance> Instances;
    [ReadOnly] public ComponentLookup<CharacterVisualRoot> Characters;
    [ReadOnly] public ComponentLookup<CharacterHandPose> Hands;
    [ReadOnly] public ComponentLookup<LocalTransform> Positions;
    [ReadOnly] public ComponentLookup<CombatHealth> Health;
    [ReadOnly] public ComponentLookup<HeroActionState> Actions;
    [ReadOnly] public BufferLookup<EquippedWeapon> Weapons;
    [ReadOnly] public ComponentLookup<ResourceNode> Nodes;
    [ReadOnly] public ComponentLookup<EnemyCombatAttackState> EnemyAttacks;
    [ReadOnly] public ComponentLookup<EnemyCombatTuning> EnemyTuning;
    [ReadOnly] public ComponentLookup<CombatImpactState> Impacts;
    [ReadOnly] public ComponentLookup<WorldCombatEffect> Effects;
    [ReadOnly] public ComponentLookup<WorldProjectileVisual> Projectiles;
    public float FlashDuration;
    public float CorpseDuration;
    public float SwingDuration;
    public float FinishDuration;
    public float ChargeDuration;
    public float SpecialThrustHalfWidth;
    public bool bLinear;

    private void Execute(ref LocalToWorld Transform, ref URPMaterialPropertyBaseColor Color, in WorldVisualPart Part)
    {
        if (Part.Owner == Entity.Null)
        {
            return;
        }
        bool bGathering = false;
        if ((Part.bGatheringTool || Part.WeaponIndex >= 0) &&
            Instances.TryGetComponent(Part.Owner, out CharacterVisualInstance Character))
        {
            bGathering = Characters[Character.Root].Mode == CharacterVisualRoot.GatheringMode;
            if (Part.bGatheringTool && bGathering)
            {
                Transform.Value = math.mul(Hands[Character.Root].Shovel, Part.LocalMatrix);
                return;
            }
        }
        if (Part.bGatheringTool)
        {
            Transform.Value = float4x4.Scale(float3.zero);
            return;
        }
        bool bVisible = Positions.HasComponent(Part.Owner);
        float4 Tint = Part.Color;
        float4x4 Local = Part.LocalMatrix;
        quaternion Rotation = quaternion.identity;
        float3 Position = float3.zero;
        float3 BodyScale = new float3(1);
        float DeathProgress = 0;
        if (bVisible)
        {
            Position = Positions[Part.Owner].Position;
            if (Health.HasComponent(Part.Owner))
            {
                if (Health[Part.Owner].Dead != 0)
                {
                    bVisible = false;
                    if (Impacts.HasComponent(Part.Owner) && EnemyAttacks.HasComponent(Part.Owner))
                    {
                        DeathProgress = math.saturate(Impacts[Part.Owner].DeathElapsed / CorpseDuration);
                        bVisible = DeathProgress < 1;
                        BodyScale *= 1 - DeathProgress * 0.8f;
                    }
                }
            }
            if (Projectiles.HasComponent(Part.Owner))
            {
                WorldProjectileVisual Projectile = Projectiles[Part.Owner];
                Rotation = quaternion.LookRotationSafe(new float3(Projectile.Direction.x, 0, Projectile.Direction.y), math.up());
                Tint = new float4(1, 0.35f, 0.2f, 1);
                if (Projectile.Friendly != 0)
                {
                    Tint = new float4(1, 0.9f, 0.5f, 1);
                }
            }
            else if (Effects.HasComponent(Part.Owner))
            {
                WorldCombatEffect Effect = Effects[Part.Owner];
                float Progress = math.saturate(Effect.Age / Effect.Duration);
                Tint = Effect.Color;
                Tint.w *= 1 - Progress;
                BodyScale = Effect.Scale * (1 + Progress * Effect.Expansion);
                Rotation = quaternion.LookRotationSafe(new float3(Effect.Direction.x, 0, Effect.Direction.y), math.up());
                if (Effect.Kind == 1)
                {
                    BodyScale *= 1 - Progress;
                }
            }
            else if (Actions.HasComponent(Part.Owner))
            {
                HeroActionState Action = Actions[Part.Owner];
                Rotation = quaternion.LookRotationSafe(new float3(Action.Facing.x, 0, Action.Facing.y), math.up());
                float MotionProgress = 0;
                EquippedWeapon Weapon = default;
                if (Weapons.HasBuffer(Part.Owner) && Action.ActiveSlot < Weapons[Part.Owner].Length)
                {
                    Weapon = Weapons[Part.Owner][Action.ActiveSlot];
                }
                if (Action.MotionKind == 2 && Weapons.HasBuffer(Part.Owner))
                {
                    MotionProgress = math.saturate(Action.MotionElapsed / Action.MotionDuration);
                    if (Part.Animation < 4)
                    {
                        Position.y += math.sin(MotionProgress * math.PI) * Weapon.JumpHeight;
                    }
                }
                if (Part.WeaponIndex >= 0 && Weapons.HasBuffer(Part.Owner))
                {
                    DynamicBuffer<EquippedWeapon> Equipped = Weapons[Part.Owner];
                    bVisible &= !bGathering && Action.ActiveSlot < Equipped.Length &&
                        Equipped[Action.ActiveSlot].ModelIndex == Part.WeaponIndex;
                }
                if (Part.Animation == 1 && !Instances.HasComponent(Part.Owner))
                {
                    quaternion Swing = quaternion.identity;
                    if (Action.SwingRemaining > 0)
                    {
                        float Progress = 1 - math.saturate(Action.SwingRemaining / SwingDuration);
                        Swing = quaternion.RotateY(math.lerp(-1.2f, 1.2f, math.sin(Progress * math.PI * 0.5f)));
                    }
                    if (Action.ChargeProgress > 0)
                    {
                        Swing = quaternion.RotateX(-math.saturate(Action.ChargeProgress / ChargeDuration) * 1.5f);
                    }
                    Local = math.mul(float4x4.Translate(Part.Pivot), math.mul(new float4x4(Swing, float3.zero), math.mul(float4x4.Translate(-Part.Pivot), Local)));
                }
                else if (Part.Animation == 4)
                {
                    bVisible &= Action.ChargeProgress > 0;
                    float Charge = math.saturate(Action.ChargeProgress / ChargeDuration);
                    Rotation = math.mul(Rotation, quaternion.RotateY(Action.ChargeProgress * 4));
                    Local = math.mul(float4x4.Scale(new float3(1.6f - 0.5f * Charge, 0.8f + Charge, 1.6f - 0.5f * Charge)), Local);
                    Tint.w *= 0.25f + 0.5f * Charge;
                }
                else if (Part.Animation == 9)
                {
                    bVisible &= Action.MotionKind == 2 && Weapon.SpecialAbility == SpecialAbilityKind.Thrust;
                    Local = math.mul(float4x4.Scale(new float3(SpecialThrustHalfWidth, 1, Weapon.SpecialRadius)), Local);
                    Tint = new float4(0.4f, 0.91f, 0.98f, 0.35f);
                }
                else if (Part.Animation >= 10)
                {
                    int Model = Part.Animation - 10;
                    bool bGuard = Part.Animation >= 20;
                    if (bGuard)
                    {
                        Model = Part.Animation - 20;
                        bVisible &= Action.GuardRemaining > 0;
                        if (Weapons.HasBuffer(Part.Owner) && Action.DefenseSlot < Weapons[Part.Owner].Length)
                        {
                            EquippedWeapon Defense = Weapons[Part.Owner][Action.DefenseSlot];
                            Rotation = quaternion.RotateY((Defense.DefenseDuration - Action.GuardRemaining) * 1.6f);
                        }
                        Tint.w *= math.saturate(Action.GuardRemaining / 0.3f);
                    }
                    else
                    {
                        bVisible &= Action.SpecialVisualRemaining > 0;
                        if (Action.MotionKind == 2)
                        {
                            if (Weapon.SpecialAbility == SpecialAbilityKind.SweepingStrike)
                            {
                                Rotation = math.mul(Rotation, quaternion.RotateY(MotionProgress * math.PI * 6));
                            }
                            else if (Weapon.SpecialAbility == SpecialAbilityKind.Thrust && Model == 1)
                            {
                                bVisible &= Part.PartIndex > 0;
                                Local.c3.xyz = new float3(math.lerp(-SpecialThrustHalfWidth, SpecialThrustHalfWidth, (Part.PartIndex - 1) / 7f),
                                    0.65f, Weapon.SpecialRadius * 0.65f);
                                Local = math.mul(float4x4.Translate(Local.c3.xyz),
                                    float4x4.RotateX(math.PI * 0.5f));
                            }
                            else if (Weapon.SpecialAbility == SpecialAbilityKind.Shockwave)
                            {
                                bVisible &= Part.PartIndex == 0;
                                Tint.w *= 0.25f + MotionProgress * 0.5f;
                            }
                        }
                        else
                        {
                            float Progress = 1 - math.saturate(Action.SpecialVisualRemaining / FinishDuration);
                            Local = math.mul(float4x4.Scale(new float3(1 + Progress * 0.5f)), Local);
                            Tint.w *= 1 - Progress;
                        }
                    }
                    bVisible &= Model == Action.SpecialWeaponIndex;
                    if (Action.MotionKind != 2 || Weapon.SpecialAbility != SpecialAbilityKind.Thrust)
                    {
                        Local = math.mul(float4x4.Scale(new float3(Action.SpecialVisualRadius, 1, Action.SpecialVisualRadius)), Local);
                    }
                }
            }
            else if (EnemyAttacks.HasComponent(Part.Owner))
            {
                EnemyCombatAttackState Attack = EnemyAttacks[Part.Owner];
                if (Attack.Phase == 1 || Attack.Phase == 3)
                {
                    Rotation = quaternion.LookRotationSafe(new float3(Attack.Direction.x, 0, Attack.Direction.y), math.up());
                }
                else if (Positions.HasComponent(Attack.Target))
                {
                    Rotation = quaternion.LookRotationSafe(Positions[Attack.Target].Position - Position, math.up());
                }
                if (Part.Animation == 7)
                {
                    bVisible &= Attack.Phase == 1;
                    EnemyCombatTuning Tuning = EnemyTuning[Part.Owner];
                    float Radius = Tuning.AttackRadiusMeters;
                    float Width = Tuning.HalfWidth;
                    if (Tuning.Kind == 1)
                    {
                        Width = Radius;
                    }
                    Position = new float3(Attack.Origin.x, 0.07f, Attack.Origin.y);
                    Local = math.mul(float4x4.Scale(new float3(Width, 1, Radius)), Local);
                    Tint = new float4(1, 0.22f, 0.08f, 0.15f + (1 - math.saturate(Attack.Remaining / Tuning.WindupSeconds)) * 0.6f);
                }
                if (Attack.Phase == 1 && Part.Animation != 7)
                {
                    Tint = math.lerp(Tint, new float4(1, 0.2f, 0.1f, 1), 0.6f);
                }
            }
            if (Impacts.HasComponent(Part.Owner))
            {
                CombatImpactState Impact = Impacts[Part.Owner];
                if (Impact.PushRemaining > 0 && Impact.PushDuration > 0)
                {
                    float Progress = 1 - math.saturate(Impact.PushRemaining / Impact.PushDuration);
                    Position.y += math.sin(Progress * math.PI) * Impact.LaunchHeight;
                    Rotation = math.mul(Rotation, quaternion.RotateX(-math.sin(Progress * math.PI) * 0.25f));
                }
                if (Impact.FlashRemaining > 0 && Part.Animation != 7)
                {
                    Tint.xyz = math.lerp(Tint.xyz, new float3(1), math.saturate(Impact.FlashRemaining / FlashDuration) * 0.85f);
                }
                if (DeathProgress > 0)
                {
                    Rotation = math.mul(Rotation, quaternion.RotateX(DeathProgress * math.radians(150)));
                }
            }
            if (Nodes.HasComponent(Part.Owner) && Nodes[Part.Owner].Kind != ResourceKind.None)
            {
                ResourceNode Node = Nodes[Part.Owner];
                if (Node.Infinite == 0 && Node.Remaining == 0)
                {
                    Tint.xyz *= 0.35f;
                }
            }
        }
        float3 Scale = BodyScale;
        if (!bVisible)
        {
            Scale = float3.zero;
        }
        Transform.Value = math.mul(float4x4.TRS(Position, Rotation, Scale), Local);
        if (bVisible && Part.WeaponIndex >= 0 && Instances.HasComponent(Part.Owner))
        {
            Entity Root = Instances[Part.Owner].Root;
            if (Hands.HasComponent(Root))
            {
                Transform.Value = math.mul(Hands[Root].Right, math.mul(float4x4.Translate(-Part.Pivot), Part.LocalMatrix));
            }
        }
        if (bLinear)
        {
            Tint = CombatRenderColor.ToLinear(Tint);
        }
        Color.Value = Tint;
    }
}
#endif
