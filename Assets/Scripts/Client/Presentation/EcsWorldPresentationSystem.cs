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
    public uint BlockSequence;
    public uint AttackSequence;
    public uint SpecialSequence;
    public byte Dead;
    public float NextDefensePulse;
    public byte EnemyPhase;
    public byte SkeletalFlight;
    public byte HeroMotion;
}

public struct WorldDamageNumber : IComponentData
{
    public float Amount;
    public byte Hero;
}

public struct WorldProjectileVisual : IComponentData
{
    public float3 Landing;
    public float BlastRadius;
    public float2 Direction;
    public byte Friendly;
}

public struct WorldCombatEffect : IComponentData
{
    public const byte Collapse = 3;
    public const byte Masonry = 4;
    public byte Kind;
    public float Age;
    public float Duration;
    public float3 Scale;
    public float Expansion;
    public float4 Color;
    public float2 Direction;
    public float3 Velocity;
}

[MaterialProperty("_WeaponSkin")]
public struct WeaponSkin : IComponentData
{
    public float4 Value;
}

public struct WorldVisualAttached : IComponentData { }

public struct WorldVisualPart : IComponentData
{
    public Entity Owner;
    public float4x4 LocalMatrix;
    public float4 Color;
    public float3 Pivot;
    public int WeaponIndex;
    public float WeaponLength;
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
    private int _archerBowModel;
    private int _fireArrowModel;
    private EntityQuery _logical;
    private EntityQuery _cleanup;
    private EntityQuery _effects;
    private Entity _enemySpawnMarkSource;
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
        DisposeAttackSurfaces();
        DisposeBloodEffects();
        DisposeBattleLighting();
        DisposeImportedCombatEffects();
        _meshes.Release();
        foreach (Material Fade in _translucentBuildings)
        {
            UnityEngine.Object.Destroy(Fade);
        }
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
        InitializeAttackZones(Catalog);
        InitializeSiegeModels(Catalog);
        _presentation = Presentation;
        _gatheringShovelModel = System.Array.FindIndex(Catalog.Models, Model => Model.Name == "GatheringShovel");
        _archerBowModel = System.Array.FindIndex(Catalog.Models, Model => Model.Name == "RecurveBow");
        _fireArrowModel = System.Array.FindIndex(Catalog.Models, Model => Model.Name == "FireArrow");
        if (_archerBowModel < 0 || _fireArrowModel < 0)
        {
            throw new System.InvalidOperationException("The ECS presentation catalog is missing the archer bow or arrow.");
        }
        if (_gatheringShovelModel < 0)
        {
            throw new System.InvalidOperationException("The ECS presentation catalog is missing the gathering shovel model.");
        }
        if (Presentation.ObstructingBuildingMaterial == null)
        {
            throw new System.InvalidOperationException("The obstructing building material is required.");
        }
        var Materials = new List<Material>(Catalog.Materials);
        PrepareBuildingTransparency(Materials);
        _meshes = new RenderMeshArray(Materials.ToArray(), Catalog.Meshes);
        _meshes.Retain();
        foreach (CombatStaticDefinition Static in Catalog.StaticObjects)
        {
            if (!_riverMaps.IsEmptyIgnoreFilter)
            {
                break;
            }
            if (Static.ModelIndex >= 38)
            {
                AddModel(Entity.Null, Static.ModelIndex, Static.Matrix);
            }
        }
    }

    internal ClientPresentationDefinition Presentation => _presentation;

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
                if (EntityManager.HasComponent<BuildingVisualState>(Owner))
                {
                    CollapseBuilding(Owner);
                    EntityManager.RemoveComponent<BuildingVisualState>(Owner);
                }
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
                ResourceKind InfiniteDeposit = ResourceKind.None;
                if (EntityManager.HasComponent<HeroActionState>(Owner))
                {
                    Model = 0;
                }
                else if (EntityManager.HasComponent<EnemyCombatTuning>(Owner))
                {
                    EnemyCombatTuning Enemy = EntityManager.GetComponentData<EnemyCombatTuning>(Owner);
                    if (Enemy.Kind == EnemyCombatConfiguration.Catapult)
                    {
                        EntityManager.AddBuffer<WorldVisualChild>(Owner);
                        AddModel(Owner, _siegeModels["Mangonel"], Matrix4x4.identity, Shadows: ShadowCastingMode.On);
                        AddModel(Owner, _siegeModels["ThrowingArm"], Matrix4x4.identity, Shadows: ShadowCastingMode.On);
                        AddModel(Owner, _siegeModels["SlingStone"], Matrix4x4.identity);
                        EntityManager.AddComponent<WorldVisualAttached>(Owner);
                        continue;
                    }
                    Model = 4 + math.select(Enemy.Kind, 0, Enemy.Kind == EnemyCombatConfiguration.ShieldBearer) * 4 + Enemy.ArmorTier;
                }
                else if (EntityManager.HasComponent<StructureInstance>(Owner))
                {
                    StructureInstance Structure = EntityManager.GetComponentData<StructureInstance>(Owner);
                    StructureKind Kind = Structure.Kind;
                    if (Kind == StructureKind.Church)
                    {
                        _enemySpawnMarkSource = Owner;
                    }
                    if (Kind == 0 || Kind == StructureKind.Tree || Kind == StructureKind.Rock)
                    {
                        continue;
                    }
                    if (_buildingModels.ContainsKey(Kind))
                    {
                        EntityManager.AddBuffer<WorldVisualChild>(Owner);
                        EntityManager.AddComponent<WorldVisualAttached>(Owner);
                        EntityManager.AddComponent<BuildingVisualState>(Owner);
                        EntityManager.AddComponent<BuildingOcclusion>(Owner);
                        BuildStructureVisual(Owner, Structure);
                        continue;
                    }
                    else if (Kind == StructureKind.Artillery)
                    {
                        Model = 35;
                    }
                    else if (Kind == StructureKind.ResourceDeposit)
                    {
                        Model = 43;
                        ResourceNode Node = EntityManager.GetComponentData<ResourceNode>(Owner);
                        if (Node.Kind == ResourceKind.Wood)
                        {
                            Model = 38;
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
                    if (Kind == EnemyCombatConfiguration.ShieldBearer + 1)
                    {
                        Kind = 1;
                        AddModel(Owner, _siegeModels["BastionShield"], Matrix4x4.identity, Shadows: ShadowCastingMode.On);
                    }
                    AddCharacter(Owner, Kind);
                    AddModel(Owner, Model, Matrix4x4.identity, true);
                    if (Kind == 0)
                    {
                        AddModel(Owner, _gatheringShovelModel, Matrix4x4.identity, Shadows: ShadowCastingMode.On, bGatheringTool: true);
                    }
                    if (Kind == 3)
                    {
                        AddModel(Owner, 0, Matrix4x4.identity, true, 1);
                    }
                    if (Kind == 4)
                    {
                        AddModel(Owner, _archerBowModel, Matrix4x4.identity);
                    }
                }
                else
                {
                    if (Model >= 0)
                    {
                        AddModel(Owner, Model, Matrix4x4.identity);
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
        UpdateBattleLighting();
    }

    private void UpdateProjectiles()
    {
        _activeProjectiles.Clear();
        RiverMapConfiguration Map = Surface;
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
                    int Model = 29;
                    if (Projectile.Friendly == 0)
                    {
                        Model = _fireArrowModel;
                    }
                    if (Projectile.BlastRadius > 0)
                    {
                        Model = _siegeModels["Cannonball"];
                    }
                    AddModel(Visual, Model, Matrix4x4.identity);
                    _projectileVisuals.Add(Key, Visual);
                }
                float Height = 0.9f;
                float2 Destination = Projectile.Position + Projectile.Direction * Projectile.Remaining;
                float3 Landing = VaticanDefendor.Maps.RiverMapAccess.Position(Map, Destination);
                if (Projectile.Friendly == 0)
                {
                    Height = 1.04f;
                }
                if (Projectile.BlastRadius > 0 || Projectile.Friendly != 0 && Projectile.FlightDistance > 0)
                {
                    float Progress = math.saturate(1 - Projectile.Remaining / math.max(0.001f, Projectile.FlightDistance));
                    float2 Origin = Destination - Projectile.Direction * Projectile.FlightDistance;
                    float Start = VaticanDefendor.Maps.RiverMapAccess.Position(Map, Origin).y;
                    float Arc = 0.45f;
                    if (Projectile.Friendly == 0)
                    {
                        Start += 2.45f;
                        Arc = Projectile.FlightDistance * 0.36f;
                        DrawLandingZone(Map, Destination, Projectile.BlastRadius, 1);
                    }
                    else
                    {
                        Start += _presentation.BuildingHeightMeters(StructureKind.Tower) * 0.89f;
                    }
                    Height = math.lerp(Start, Landing.y + 0.36f, Progress) + 4 * Arc * Progress * (1 - Progress);
                }
                else if (Map != null)
                {
                    Height += Map.Height(Projectile.Position.x, Projectile.Position.y);
                }
                EntityManager.SetComponentData(Visual, LocalTransform.FromPosition(new float3(Projectile.Position.x, Height, Projectile.Position.y)));
                EntityManager.SetComponentData(Visual, new WorldProjectileVisual
                {
                    Direction = Projectile.Direction, Friendly = Projectile.Friendly,
                    Landing = Landing, BlastRadius = Projectile.BlastRadius
                });
            }
        }
        _removedProjectiles.Clear();
        foreach (var Pair in _projectileVisuals)
        {
            if (!_activeProjectiles.Contains(Pair.Key))
            {
                Entity Visual = Pair.Value;
                WorldProjectileVisual Shot = EntityManager.GetComponentData<WorldProjectileVisual>(Visual);
                if (Shot.BlastRadius > 0 && _importedEffectInstances.Count < EnemyEffectLimit)
                {
                    PlayImportedEffect(CombatEffectAssets().GroundPound, Shot.Landing, Shot.Direction, Shot.BlastRadius / 2.9f, 0.83f);
                }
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
        _swingingHeroes.Clear();
        _activeAttackSurfaces = 0;
        RiverMapConfiguration Map = Surface;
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
                float Elapsed = Delta;
                if (Effect.Kind == WorldCombatEffect.Collapse && !ActivityQuery.IsEmptyIgnoreFilter &&
                    ActivityQuery.GetSingleton<VaticanDefendor.Session.RunActivityState>().Terminal != 0)
                {
                    Elapsed = UnityEngine.Time.deltaTime;
                }
                Effect.Age += Elapsed;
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
                if (Effect.Kind == 1 || Effect.Kind == WorldCombatEffect.Masonry)
                {
                    Effect.Velocity.y -= 8 * Delta;
                }
                EntityManager.SetComponentData(EffectEntity, Position);
                EntityManager.SetComponentData(EffectEntity, Effect);
            }
        }
        UpdateImportedCombatEffects(Delta);
        using EntityQuery Actors = EntityManager.CreateEntityQuery(typeof(CombatHealth), typeof(LocalTransform));
        using NativeArray<Entity> Entities = Actors.ToEntityArray(Allocator.Temp);
        foreach (Entity Actor in Entities)
        {
            CombatHealth Health = EntityManager.GetComponentData<CombatHealth>(Actor);
            bool bHasAttack = Health.Dead == 0 && EntityManager.HasComponent<EnemyCombatAttackState>(Actor);
            EnemyCombatAttackState Attack = default;
            if (bHasAttack)
            {
                Attack = EntityManager.GetComponentData<EnemyCombatAttackState>(Actor);
                if (Attack.Phase == 1)
                {
                    DrawEnemyZone(Actor, Attack, Map);
                }
            }
            HeroActionState Action = default;
            bool bHero = EntityManager.HasComponent<HeroActionState>(Actor);
            if (bHero)
            {
                Action = EntityManager.GetComponentData<HeroActionState>(Actor);
            }
            if (EntityManager.HasComponent<BuildingVisualState>(Actor))
            {
                UpdateStructureVisual(Actor, Health);
            }
            if (!EntityManager.HasComponent<WorldVisualFeedback>(Actor))
            {
                EntityManager.AddComponentData(Actor, new WorldVisualFeedback
                {
                    HitSequence = Health.HitSequence, BlockSequence = Health.BlockSequence, AttackSequence = Action.AttackSequence, SpecialSequence = Action.SpecialSequence,
                    Dead = Health.Dead, NextDefensePulse = Action.GuardRemaining - Action.DefensePulseRemaining
                });
                continue;
            }
            WorldVisualFeedback Previous = EntityManager.GetComponentData<WorldVisualFeedback>(Actor);
            float3 Position = EntityManager.GetComponentData<LocalTransform>(Actor).Position;
            bool bEnemy = EntityManager.HasComponent<CombatTargetRole>(Actor) &&
                EntityManager.GetComponentData<CombatTargetRole>(Actor).AgentControlled != 0;
            bool bHasImpact = EntityManager.HasComponent<CombatImpactState>(Actor);
            CombatImpactState Impact = default;
            if (bHasImpact)
            {
                Impact = EntityManager.GetComponentData<CombatImpactState>(Actor);
            }
            if (Health.BlockSequence > Previous.BlockSequence)
            {
                Previous.BlockSequence = Health.BlockSequence;
                float2 Facing = math.normalizesafe(Attack.Direction, new float2(0, 1));
                PlayImportedEffect(CombatEffectAssets().ContactSparks, Position + new float3(Facing.x, 1, Facing.y) * 0.84f, Facing, 1.2f, 0.32f);
            }
            if (Health.HitSequence > Previous.HitSequence && EntityManager.HasComponent<BuildingVisualState>(Actor))
            {
                ShedMasonry(EntityManager.GetComponentData<BuildingVisualState>(Actor), Health.HitSequence);
            }
            if (Health.HitSequence > Previous.HitSequence && bHasImpact)
            {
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
                if (bEnemy)
                {
                    EnemyHit(Actor, Position, Health, Impact, Map);
                }
                else if (!EntityManager.HasComponent<BuildingVisualState>(Actor))
                {
                    for (int Index = 0; Index < 4; Index++)
                    {
                        float Angle = Index * math.PI * 0.5f;
                        SpawnEffect(Position + new float3(0, 0.8f, 0), new WorldCombatEffect
                        {
                            Kind = 1, Duration = 0.22f, Scale = new float3(0.45f), Color = Color,
                            Direction = Impact.Direction,
                            Velocity = new float3(math.sin(Angle) * 2, 2, math.cos(Angle) * 2)
                        });
                    }
                }
            }
            if (bHero && Health.Dead == 0 && ClientCombatDisplaySettings.HeroAttackArea &&
                EntityManager.HasComponent<GhostOwnerIsLocal>(Actor) && EntityManager.IsComponentEnabled<GhostOwnerIsLocal>(Actor))
            {
                DrawHeroAttackArea(Actor, Position, Action, Map);
            }
            if (bHero && Health.Dead == 0 && Delta > 0)
            {
                UpdateHeroMotionEffects(Actor, Position, Action, ref Previous, Map);
                UpdateSpecialEffects(Actor, Position, Action, ref Previous, Map);
            }
            if (bEnemy && bHasAttack && Delta > 0)
            {
                UpdateEnemyEffects(Actor, Position, Attack, Impact, ref Previous, Map);
            }
            Previous.HitSequence = math.max(Previous.HitSequence, Health.HitSequence);
            Previous.AttackSequence = math.max(Previous.AttackSequence, Action.AttackSequence);
            Previous.SpecialSequence = math.max(Previous.SpecialSequence, Action.SpecialSequence);
            Previous.Dead = Health.Dead;
            EntityManager.SetComponentData(Actor, Previous);
        }
        ReleaseInactiveCombatEffects();
        _battleDelta = Delta;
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

    private void SpawnEffect(float3 Position, WorldCombatEffect Effect)
    {
        if (_effects.CalculateEntityCount() >= 128)
        {
            return;
        }
        Entity EffectEntity = EntityManager.CreateEntity(typeof(LocalTransform), typeof(WorldCombatEffect));
        EntityManager.SetComponentData(EffectEntity, LocalTransform.FromPosition(Position));
        EntityManager.SetComponentData(EffectEntity, Effect);
        EntityManager.AddBuffer<WorldVisualChild>(EffectEntity);
        int Model = 34;
        if (Effect.Kind == WorldCombatEffect.Masonry)
        {
            Model = _siegeModels["Masonry"];
        }
        AddModel(EffectEntity, Model, Matrix4x4.identity);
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
                EntityManager.AddComponent<CharacterWounds>(Child.Value);
                EntityManager.AddComponent<CharacterCorpseDissolve>(Child.Value);
                EntityManager.AddComponent<CharacterCombatLight>(Child.Value);
                EntityManager.AddComponent<CharacterUpgradeColor>(Child.Value);
            }
        }
        EntityManager.GetBuffer<WorldVisualChild>(Owner).Add(new WorldVisualChild { Value = Root });
    }

    private void AddModel(Entity Owner, int ModelIndex, Matrix4x4 Matrix, bool bCharacterParts = false,
        int WeaponFilter = -1, Color? TintOverride = null, ShadowCastingMode Shadows = ShadowCastingMode.Off,
        bool bGatheringTool = false)
    {
        CombatRenderModelDefinition Model = _catalog.Models[ModelIndex];
        foreach (CombatRenderPartDefinition Part in Model.Parts)
        {
            if (Part.Animation == 7 || bCharacterParts && Part.WeaponIndex < 0 && Part.Animation < 4)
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
            Color ModelColor = TintOverride ?? Part.Color;
            float4 Tint = new float4(ModelColor.r, ModelColor.g, ModelColor.b, ModelColor.a);
            EntityManager.AddComponentData(Child, new WorldVisualPart
            {
                Owner = Owner,
                LocalMatrix = math.mul((float4x4)Matrix, (float4x4)Part.Matrix),
                Color = Tint,
                Pivot = Part.Pivot,
                WeaponIndex = Part.WeaponIndex,
                WeaponLength = _catalog.Meshes[Part.Mesh].bounds.max.y,
                Animation = PartAnimation,
                PartIndex = Part.PartIndex,
                bGatheringTool = bGatheringTool
            });
            if (QualitySettings.activeColorSpace == ColorSpace.Linear)
            {
                Tint = CombatRenderColor.ToLinear(Tint);
            }
            EntityManager.AddComponentData(Child, new URPMaterialPropertyBaseColor { Value = Tint });
            if (Part.WeaponIndex >= 0)
            {
                EntityManager.AddComponent<WeaponSkin>(Child);
                EntityManager.AddComponent<URPMaterialPropertyEmissionColor>(Child);
            }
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
        var worldPresentation = World.GetExistingSystemManaged<EcsWorldPresentationSystem>();
        ClientPresentationDefinition settings = worldPresentation.Presentation;
        if (settings == null)
        {
            return;
        }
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
            CannonIntervalMultiplier = Feel.CannonIntervalMultiplier,
            FlashDuration = Feel.HitFlashDuration,
            SwingDuration = Feel.SwingDuration,
            ChargeDuration = SystemAPI.GetSingleton<HeroActionTuning>().ChargeSeconds,
            Weapons = GetBufferLookup<EquippedWeapon>(true),
            Nodes = GetComponentLookup<ResourceNode>(true),
            Structures = GetComponentLookup<StructureCombatState>(true),
            EnemyAttacks = GetComponentLookup<EnemyCombatAttackState>(true),
            EnemyTuning = GetComponentLookup<EnemyCombatTuning>(true),
            bLinear = QualitySettings.activeColorSpace == ColorSpace.Linear
        }.ScheduleParallel(Dependency);
        Dependency = new WeaponSkinJob
        {
            Actions = GetComponentLookup<HeroActionState>(true),
            Rare = settings.WeaponColor(WeaponRarity.Rare),
            Epic = settings.WeaponColor(WeaponRarity.Epic),
            Legendary = settings.WeaponColor(WeaponRarity.Legendary),
            Weapons = GetBufferLookup<EquippedWeapon>(true),
            Pulse = 0.7f + 0.3f * math.sin((float)SystemAPI.Time.ElapsedTime * 2.7f),
            bLinear = QualitySettings.activeColorSpace == ColorSpace.Linear
        }.ScheduleParallel(Dependency);
        worldPresentation.DrawBattleEffects(Dependency);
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
    [ReadOnly] public ComponentLookup<StructureCombatState> Structures;
    [ReadOnly] public ComponentLookup<EnemyCombatAttackState> EnemyAttacks;
    [ReadOnly] public ComponentLookup<EnemyCombatTuning> EnemyTuning;
    [ReadOnly] public ComponentLookup<CombatImpactState> Impacts;
    [ReadOnly] public ComponentLookup<WorldCombatEffect> Effects;
    [ReadOnly] public ComponentLookup<WorldProjectileVisual> Projectiles;
    public float CannonIntervalMultiplier;
    public float FlashDuration;
    public float SwingDuration;
    public float ChargeDuration;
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
        if (bVisible)
        {
            Position = Positions[Part.Owner].Position;
            if (Health.HasComponent(Part.Owner))
            {
                if (Health[Part.Owner].Dead != 0)
                {
                    bVisible = false;
                }
            }
            if (Projectiles.HasComponent(Part.Owner))
            {
                WorldProjectileVisual Projectile = Projectiles[Part.Owner];
                Rotation = quaternion.LookRotationSafe(new float3(Projectile.Direction.x, 0, Projectile.Direction.y), math.up());
                Tint = new float4(1);
                if (Projectile.Friendly != 0 && Projectile.BlastRadius == 0)
                {
                    Tint = new float4(1, 0.9f, 0.5f, 1);
                }
            }
            else if (Effects.HasComponent(Part.Owner))
            {
                WorldCombatEffect Effect = Effects[Part.Owner];
                float Progress = math.saturate(Effect.Age / Effect.Duration);
                if (Effect.Kind == WorldCombatEffect.Collapse)
                {
                    float Seed = Part.PartIndex * 2.39996f;
                    float Fall = math.saturate(Progress * 1.26f - 0.22f * math.frac(Seed));
                    float2 Outward = new float2(math.cos(Seed), math.sin(Seed));
                    float3 Offset = new float3(Outward.x, 0, Outward.y) * Fall * Effect.Scale.x;
                    Offset.y = 0.26f * math.sin(math.PI * Fall) - Effect.Scale.y * Fall * Fall;
                    quaternion Tumble = quaternion.AxisAngle(new float3(Outward.y, 0, -Outward.x), Fall * 0.55f);
                    Transform.Value = math.mul(float4x4.TRS(Position + Offset, Tumble, new float3(1)), Local);
                    Tint.xyz *= 0.69f - Fall * 0.29f;
                    Color.Value = math.select(Tint, CombatRenderColor.ToLinear(Tint), bLinear);
                    return;
                }
                Tint = Effect.Color;
                Tint.w *= 1 - Progress;
                BodyScale = Effect.Scale * (1 + Progress * Effect.Expansion);
                Rotation = quaternion.LookRotationSafe(new float3(Effect.Direction.x, 0, Effect.Direction.y), math.up());
                if (Effect.Kind == 1 || Effect.Kind == WorldCombatEffect.Masonry)
                {
                    BodyScale *= 1 - Progress;
                }
            }
            else if (Actions.HasComponent(Part.Owner))
            {
                HeroActionState Action = Actions[Part.Owner];
                Rotation = quaternion.LookRotationSafe(new float3(Action.Facing.x, 0, Action.Facing.y), math.up());
                EquippedWeapon Weapon = default;
                if (Weapons.HasBuffer(Part.Owner) && Action.ActiveSlot < Weapons[Part.Owner].Length)
                {
                    Weapon = Weapons[Part.Owner][Action.ActiveSlot];
                }
                if (Action.MotionKind == 2 && Weapons.HasBuffer(Part.Owner))
                {
                    float MotionProgress = math.saturate(Action.MotionElapsed / Action.MotionDuration);
                    Position.y += math.sin(MotionProgress * math.PI) * Weapon.JumpHeight;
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

            }
            else if (EnemyAttacks.HasComponent(Part.Owner))
            {
                EnemyCombatAttackState Attack = EnemyAttacks[Part.Owner];
                EnemyCombatTuning Enemy = EnemyTuning[Part.Owner];
                if (Enemy.Kind == EnemyCombatConfiguration.ShieldBearer || Enemy.Kind == EnemyCombatConfiguration.Catapult)
                {
                    float2 Facing = math.normalizesafe(Attack.Direction, new float2(0, 1));
                    Rotation = quaternion.LookRotationSafe(new float3(Facing.x, 0, Facing.y), math.up());
                    if (Enemy.Kind == EnemyCombatConfiguration.ShieldBearer && Instances.TryGetComponent(Part.Owner, out CharacterVisualInstance Bearer) &&
                        Hands.TryGetComponent(Bearer.Root, out CharacterHandPose Pose))
                    {
                        Position.y += math.clamp((Pose.Left.c3.y - Position.y - 0.6f) * 0.42f, -0.1f, 0.19f);
                        Position.xz += Facing * math.select(0, 0.1f, Attack.Phase == 1);
                    }
                    if (Part.Animation == 10 || Part.Animation == 11)
                    {
                        float Draw = 0;
                        if (Attack.Phase == 1)
                        {
                            Draw = math.saturate(1 - Attack.Remaining / Enemy.WindupSeconds);
                        }
                        float Angle = math.lerp(0.37f, -0.22f, Draw) + math.smoothstep(0.84f, 1, Draw) * 1.95f;
                        if (Attack.Phase == 2)
                        {
                            float Recovery = 1 - math.saturate(Attack.Remaining / Enemy.RecoverySeconds);
                            Angle = math.lerp(1.73f, 0.37f, math.smoothstep(0.08f, 0.68f, Recovery));
                            if (Part.Animation == 11 && Recovery < 0.68f)
                            {
                                bVisible = false;
                            }
                        }
                        Local = float4x4.TRS(new float3(0, 1.26f, 0.24f), quaternion.RotateX(Angle), new float3(1));
                    }
                }
                else if (Attack.Phase == 1 || Attack.Phase == 3)
                {
                    Rotation = quaternion.LookRotationSafe(new float3(Attack.Direction.x, 0, Attack.Direction.y), math.up());
                }
                else if (Positions.HasComponent(Attack.Target))
                {
                    Rotation = quaternion.LookRotationSafe(Positions[Attack.Target].Position - Position, math.up());
                }
                if (Attack.Phase == 1)
                {
                    Tint = math.lerp(Tint, new float4(1, 0.2f, 0.1f, 1), 0.6f);
                }
            }
            if (Structures.TryGetComponent(Part.Owner, out StructureCombatState Structure) && Health.HasComponent(Part.Owner))
            {
                CombatHealth Integrity = Health[Part.Owner];
                float Damage = 1 - math.saturate(Integrity.Current / math.max(1, Integrity.Maximum));
                Tint.xyz *= math.lerp(new float3(1), new float3(0.46f, 0.36f, 0.32f), Damage);
                if (Part.Animation == 12 && math.lengthsq(Structure.Aim) > 0)
                {
                    Rotation = quaternion.LookRotationSafe(new float3(Structure.Aim.x, 0, Structure.Aim.y), math.up());
                    float Recoil = math.saturate((Structure.Remaining - Structure.Interval * CannonIntervalMultiplier + 0.28f) / 0.28f);
                    Position.xz -= Structure.Aim * Recoil * 0.28f;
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
                if (Impact.FlashRemaining > 0)
                {
                    Tint.xyz = math.lerp(Tint.xyz, new float3(1), math.saturate(Impact.FlashRemaining / FlashDuration) * 0.85f);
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
                CharacterHandPose Grip = Hands[Root];
                if (EnemyTuning.TryGetComponent(Part.Owner, out EnemyCombatTuning Enemy))
                {
                    CharacterVisualRoot Rig = Characters[Root];
                    if (Enemy.Kind == 3)
                    {
                        Transform.Value = BowPose(Rig, Grip, EnemyAttacks[Part.Owner].Phase, out Tint.w);
                    }
                    else
                    {
                        float3 Axis = math.normalizesafe(Grip.Left.c3.xyz - Grip.Right.c3.xyz, Rig.WorldMatrix.c2.xyz);
                        quaternion Alignment = quaternion.LookRotationSafe(math.cross(Rig.WorldMatrix.c0.xyz, Axis), Axis);
                        Transform.Value = float4x4.TRS(Grip.Right.c3.xyz + Axis * 0.37f, Alignment, new float3(1));
                    }
                }
                else
                {
                    Transform.Value = math.mul(Grip.Right, math.mul(float4x4.Translate(-Part.Pivot), Part.LocalMatrix));
                }
            }
        }
        if (bLinear)
        {
            Tint = CombatRenderColor.ToLinear(Tint);
        }
        Color.Value = Tint;
    }

    private static float4x4 BowPose(in CharacterVisualRoot Rig, in CharacterHandPose Hands, byte Phase, out float Draw)
    {
        float Aim = 0;
        if (Rig.Mode == 1)
        {
            Aim = math.smoothstep(0.06f, 0.28f, Rig.Progress) * (1 - math.smoothstep(0.54f, 0.92f, Rig.Progress));
        }
        float3 Wrist = Hands.Left.c3.xyz;
        float3 Line = Wrist + math.up() * 0.05f - Hands.Right.c3.xyz;
        float3 Forward = Rig.WorldMatrix.c2.xyz;
        float3 Carry = math.normalizesafe(Forward - Rig.WorldMatrix.c0.xyz * 0.96f - math.up() * 0.24f);
        float3 Direction = math.lerp(Carry, Forward, Aim);
        Draw = 0;
        if (Phase == 1 && Rig.Progress >= 0.14f)
        {
            Draw = math.clamp(math.length(Line), 0.17f, 0.69f);
            Direction = math.lerp(Direction, math.normalizesafe(Line, Forward), 1 - math.smoothstep(0.31f, 0.49f, Rig.Progress));
        }
        quaternion Alignment = math.mul(quaternion.LookRotationSafe(Direction, math.up()), quaternion.RotateZ(math.lerp(-0.88f, -0.22f, Aim)));
        return float4x4.TRS(Wrist, Alignment, new float3(1));
    }
}
[BurstCompile]
public partial struct WeaponSkinJob : IJobEntity
{
    [ReadOnly] public ComponentLookup<HeroActionState> Actions;
    [ReadOnly] public BufferLookup<EquippedWeapon> Weapons;
    public float4 Rare;
    public float4 Epic;
    public float4 Legendary;
    public float Pulse;
    public bool bLinear;

    private void Execute(ref WeaponSkin skin, ref URPMaterialPropertyEmissionColor emission, in WorldVisualPart part)
    {
        skin.Value = float4.zero;
        emission.Value = float4.zero;
        if (!Actions.TryGetComponent(part.Owner, out HeroActionState action) ||
            !Weapons.TryGetBuffer(part.Owner, out DynamicBuffer<EquippedWeapon> weapons) ||
            action.ActiveSlot >= weapons.Length)
        {
            return;
        }

        // Two instances of the same model can have different rarity and forge levels.
        EquippedWeapon weapon = weapons[action.ActiveSlot];
        if (weapon.ModelIndex != part.WeaponIndex)
        {
            return;
        }
        float4 tint = weapon.Rarity switch
        {
            WeaponRarity.Rare => Rare,
            WeaponRarity.Epic => Epic,
            WeaponRarity.Legendary => Legendary,
            _ => float4.zero
        };
        float4 forge = CombatRenderColor.UpgradeColor(weapon.MatchUpgrades);
        skin.Value = bLinear ? CombatRenderColor.ToLinear(tint) : tint;
        skin.Value.w = (int)weapon.Rarity;
        emission.Value = (bLinear ? CombatRenderColor.ToLinear(forge) : forge) * Pulse;
    }
}
#endif
