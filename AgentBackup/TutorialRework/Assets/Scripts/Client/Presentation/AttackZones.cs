#if !UNITY_SERVER || UNITY_EDITOR
using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEngine;
using VaticanDefendor;
using VaticanDefendor.Combat;

public partial class EcsWorldPresentationSystem
{
    private sealed class AttackSurface
    {
        public readonly Mesh Geometry = new Mesh { name = "Ground attack zone" };
        public RectInt Cells;
        public int Revision;
    }

    private static readonly int AttackColor = Shader.PropertyToID("_BaseColor");
    private static readonly int AttackSpace = Shader.PropertyToID("_AttackSpace");
    private static readonly int WeaponShape = Shader.PropertyToID("_WeaponShape");
    private readonly List<AttackSurface> _attackSurfaces = new();
    private readonly List<Vector3> _attackVertices = new();
    private readonly List<int> _attackIndices = new();
    private readonly CombatRenderPartDefinition[] _enemyZones = new CombatRenderPartDefinition[4];
    private MaterialPropertyBlock _attackProperties;
    private int _activeAttackSurfaces;

    private void InitializeAttackZones(CombatRenderCatalog Catalog)
    {
        _attackProperties = new MaterialPropertyBlock();
        for (int Kind = 0; Kind < _enemyZones.Length; Kind++)
        {
            _enemyZones[Kind] = System.Array.Find(Catalog.Models[4 + Kind * 4].Parts, Part => Part.Animation == 7);
        }
    }

    private void DrawEnemyZone(Entity Actor, EnemyCombatAttackState Attack, RiverMapConfiguration Map)
    {
        EnemyCombatTuning Tuning = EntityManager.GetComponentData<EnemyCombatTuning>(Actor);
        float Width = math.select(Tuning.HalfWidth, Tuning.AttackRadiusMeters, Tuning.Kind == 1);
        float Height = EntityManager.GetComponentData<LocalTransform>(Actor).Position.y;
        float Progress = 1 - math.saturate(Attack.Remaining / Tuning.WindupSeconds);
        if (Tuning.Kind == EnemyCombatConfiguration.Catapult)
        {
            DrawLandingZone(Map, Attack.Origin + Attack.Direction * Attack.AimDistance, Width, Progress);
            return;
        }
        int Zone = math.select(Tuning.Kind, 0, Tuning.Kind == EnemyCombatConfiguration.ShieldBearer);
        DrawAttackZone(Map, _enemyZones[Zone], new float3(Attack.Origin.x, Height, Attack.Origin.y),
            Attack.Direction, new float3(Width, 1, Tuning.AttackRadiusMeters), new float4(1, 0.16f, 0.06f, Progress), 0);
    }

    private void DrawLandingZone(RiverMapConfiguration Map, float2 Center, float Radius, float Progress)
    {
        DrawAttackZone(Map, _enemyZones[1], new float3(Center.x, 0, Center.y), new float2(0, 1),
            new float3(Radius, 1, Radius), new float4(1, 0.16f, 0.06f, Progress), 0);
    }

    private void DrawHeroAttackArea(Entity Hero, float3 Position, HeroActionState Action, RiverMapConfiguration Map)
    {
        DynamicBuffer<EquippedWeapon> Weapons = EntityManager.GetBuffer<EquippedWeapon>(Hero, true);
        if (Action.ActiveSlot >= Weapons.Length)
        {
            return;
        }

        EquippedWeapon Weapon = Weapons[Action.ActiveSlot];
        float Width = Weapon.Range;
        if (Weapon.ModelIndex == 1)
        {
            Width = Weapon.HalfWidth;
        }
        float4 Tint = WeaponColor(Weapon.ModelIndex);
        Tint.w = 0.17f;
        if (Action.SwingRemaining > 0 && Action.MotionKind == 0 && Action.SpecialRecoveryRemaining <= 0)
        {
            Tint.w = 0.29f;
        }
        DrawAttackZone(Map, _catalog.Models[31 + Weapon.ModelIndex].Parts[0], Position,
            math.normalizesafe(Action.Facing, new float2(0, 1)), new float3(Width, 1, Weapon.Range), Tint, Weapon.ModelIndex + 1);
    }

    private void DrawAttackZone(RiverMapConfiguration Map, CombatRenderPartDefinition Part, float3 Position,
        float2 Direction, float3 Scale, float4 Tint, int Shape)
    {
        Quaternion Rotation = quaternion.LookRotationSafe(new float3(Direction.x, 0, Direction.y), math.up());
        Matrix4x4 Placement = Matrix4x4.TRS(Position, Rotation, Scale) * Part.Matrix;
        Mesh Geometry = _catalog.Meshes[Part.Mesh];
        Material Material = _catalog.Materials[Part.Materials[0]];
        if (Map != null)
        {
            RiverWorldPresentationSystem Terrain = World.GetExistingSystemManaged<RiverWorldPresentationSystem>();
            if (Terrain.GroundMesh == null)
            {
                return;
            }
            Geometry = AttackPatch(Terrain, Map, Geometry.bounds, Placement);
            if (Geometry.vertexCount == 0)
            {
                return;
            }
            if (Shape != 0)
            {
                Material = _catalog.Materials[_enemyZones[0].Materials[0]];
            }
            _attackProperties.SetMatrix(AttackSpace, Placement.inverse);
            Placement = Matrix4x4.identity;
        }
        else
        {
            Placement.m13 += 0.035f;
            _attackProperties.SetMatrix(AttackSpace, Placement.inverse);
        }
        if (QualitySettings.activeColorSpace == ColorSpace.Linear)
        {
            Tint = CombatRenderColor.ToLinear(Tint);
        }
        _attackProperties.SetVector(AttackColor, Tint);
        _attackProperties.SetFloat(WeaponShape, Shape);
        Graphics.RenderMesh(new RenderParams(Material) { matProps = _attackProperties }, Geometry, 0, Placement);
    }

    private Mesh AttackPatch(RiverWorldPresentationSystem Terrain, RiverMapConfiguration Map, Bounds Bounds, Matrix4x4 Placement)
    {
        int Stride = Map.SampleCount - 1;
        Vector3 Center = Placement.MultiplyPoint3x4(Bounds.center);
        Vector3 Extent = Bounds.extents;
        float2 Radius = math.abs(new float2(Placement.m00, Placement.m20)) * Extent.x +
            math.abs(new float2(Placement.m02, Placement.m22)) * Extent.z;
        float2 Midpoint = new float2(Center.x, Center.z) + Map.WidthMeters * 0.5f;
        int2 Minimum = math.clamp((int2)math.floor((Midpoint - Radius) * (Stride / Map.WidthMeters)), 0, Stride);
        int2 Maximum = math.clamp((int2)math.ceil((Midpoint + Radius) * (Stride / Map.WidthMeters)), 0, Stride);
        var Cells = new RectInt(Minimum.x, Minimum.y, Maximum.x - Minimum.x, Maximum.y - Minimum.y);
        if (_activeAttackSurfaces == _attackSurfaces.Count)
        {
            _attackSurfaces.Add(new AttackSurface());
        }
        AttackSurface Patch = _attackSurfaces[_activeAttackSurfaces++];
        if (!Patch.Cells.Equals(Cells) || Patch.Revision != Terrain.TerrainRevision)
        {
            _attackVertices.Clear();
            _attackIndices.Clear();
            Terrain.CopyAttackSurface(Cells, Map, _attackVertices, _attackIndices);
            Patch.Geometry.Clear();
            Patch.Geometry.SetVertices(_attackVertices);
            Patch.Geometry.SetTriangles(_attackIndices, 0);
            Patch.Cells = Cells;
            Patch.Revision = Terrain.TerrainRevision;
        }
        return Patch.Geometry;
    }

    private void DisposeAttackSurfaces()
    {
        foreach (AttackSurface Patch in _attackSurfaces)
        {
            Object.Destroy(Patch.Geometry);
        }
    }
}
#endif
