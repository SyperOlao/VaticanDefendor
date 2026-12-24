#if !UNITY_SERVER || UNITY_EDITOR
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEngine;
using VaticanDefendor.Combat;
using VaticanDefendor.Construction;
using VaticanDefendor.RunEconomy;

public partial class EcsWorldPresentationSystem
{
    private const int LightResolution = 192;
    private const int SamplesPerMeter = 3;
    private static readonly int InfluenceMap = Shader.PropertyToID("_BattleInfluence");
    private static readonly int InfluenceArea = Shader.PropertyToID("_BattleArea");
    private static readonly int HeroPosition = Shader.PropertyToID("_HeroPosition");
    private readonly Dictionary<Entity, Light> _lanterns = new();
    private Light _heroLantern;
    private Texture2D _influence;
    private float _nextInfluenceUpdate;
    private int2 _influenceOrigin;
    private EntityQuery _invaders;

    private void UpdateBattleLighting()
    {
        if (_bloodCamera == null)
        {
            return;
        }
        if (_heroLantern == null)
        {
            _heroLantern = Object.Instantiate(_presentation.HeroLantern);
        }
        _heroLantern.enabled = _hasBuildingOcclusionTarget && _presentation.HeroLantern.enabled;
        _heroLantern.transform.position = (Vector3)_occlusionHero + _presentation.HeroLantern.transform.localPosition;
        Shader.SetGlobalVector(HeroPosition, new Vector4(_occlusionHero.x, _occlusionHero.y, _occlusionHero.z,
            math.select(0, 1, _hasBuildingOcclusionTarget)));
        if (_influence == null)
        {
            _influence = new Texture2D(LightResolution, LightResolution, TextureFormat.RG16, false, true)
            {
                name = "Battle influence", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear
            };
            _invaders = GetEntityQuery(typeof(EnemyCombatAttackState), typeof(CombatHealth), typeof(LocalTransform));
        }
        if (UnityEngine.Time.unscaledTime < _nextInfluenceUpdate && math.all(math.abs(_occlusionHero.xz * SamplesPerMeter -
            _influenceOrigin - LightResolution / 2) < 12))
        {
            return;
        }
        _nextInfluenceUpdate = UnityEngine.Time.unscaledTime + 1f / 12;
        _influenceOrigin = (int2)math.round(_occlusionHero.xz * SamplesPerMeter) - LightResolution / 2;
        using var Sources = new NativeList<GroundFootprint>(256, Allocator.TempJob);
        using (NativeArray<Entity> Buildings = _buildingOccluders.ToEntityArray(Allocator.Temp))
        {
            foreach (Entity Building in Buildings)
            {
                CombatHealth Health = EntityManager.GetComponentData<CombatHealth>(Building);
                if (Health.Dead != 0)
                {
                    continue;
                }
                BuildingVisualState State = EntityManager.GetComponentData<BuildingVisualState>(Building);
                BuildingOcclusion Shape = EntityManager.GetComponentData<BuildingOcclusion>(Building);
                Sources.Add(new GroundFootprint
                {
                    Kind = InfluenceKind.Building, Position = State.Position.xz, Radius = math.length(Shape.Extents.xz) + 1.4f,
                    HalfExtents = Shape.Extents.xz, Rotation = Shape.Rotation, Opacity = Shape.Opacity
                });
                if (State.Kind == StructureKind.Wall &&
                    EntityManager.GetComponentData<StructureInstance>(Building).StructureId % _presentation.WallTorchInterval != 0)
                {
                    if (_lanterns.Remove(Building, out Light RemovedLantern))
                    {
                        Object.Destroy(RemovedLantern.gameObject);
                    }
                    continue;
                }
                Light Template = _presentation.BuildingLantern;
                if (State.Kind == StructureKind.Church)
                {
                    Template = _presentation.ChurchLantern;
                }
                else if (State.Kind == StructureKind.Wall)
                {
                    Template = _presentation.WallTorch;
                }
                if (!_lanterns.TryGetValue(Building, out Light Lamp))
                {
                    quaternion Rotation = quaternion.RotateY(Shape.Rotation);
                    float3 Offset = Template.transform.localPosition;
                    if (State.Kind == StructureKind.Wall)
                    {
                        float3 Normal = math.rotate(Rotation, math.right());
                        if (math.dot(Normal, (float3)_presentation.BattleCameraOffset) < 0)
                        {
                            Rotation = quaternion.RotateY(Shape.Rotation + math.PI);
                        }
                        Offset.x += Shape.Extents.x;
                    }
                    else
                    {
                        Offset.z -= Shape.Extents.z;
                    }
                    Lamp = Object.Instantiate(Template, State.Position + math.rotate(Rotation, Offset), Rotation);
                    _lanterns.Add(Building, Lamp);
                }
                float Integrity = math.saturate(Health.Current / math.max(1, Health.Maximum));
                float Pulse = math.sin((float)SystemAPI.Time.ElapsedTime * 9 + State.Position.x);
                float Brightness = math.lerp(0.13f + Pulse * 0.08f, 1, Integrity);
                if (State.Kind == StructureKind.Wall)
                {
                    Brightness *= Shape.Opacity * (1 + 0.07f * math.sin((float)SystemAPI.Time.ElapsedTime * 7 +
                        State.Position.x * 2 + State.Position.z));
                    Lamp.gameObject.SetActive(Shape.Opacity > _presentation.ObstructingBuildingOpacity);
                }
                Lamp.intensity = Template.intensity * Brightness;
                Lamp.range = Template.range * (1 + 0.1f * (State.Level - 1));
            }
        }
        foreach (var (Structure, Transform, Health, Appearance) in SystemAPI.Query<RefRO<StructureInstance>,
            RefRO<LocalTransform>, RefRO<CombatHealth>, RefRO<RiverTreeAppearance>>())
        {
            if (Health.ValueRO.Dead != 0)
            {
                continue;
            }
            float Radius = Structure.ValueRO.HalfExtent * 1.65f + 0.4f;
            if (Structure.ValueRO.Kind == StructureKind.Tree)
            {
                Radius = 2.45f * Transform.ValueRO.Scale;
            }
            Sources.Add(new GroundFootprint
            {
                Kind = InfluenceKind.GroundContact, Position = Transform.ValueRO.Position.xz,
                Radius = Radius, Opacity = Appearance.ValueRO.Opacity
            });
        }
        foreach (var Chests in SystemAPI.Query<DynamicBuffer<IronChest>>())
        {
            foreach (IronChest Chest in Chests)
            {
                Sources.Add(new GroundFootprint
                {
                    Kind = InfluenceKind.GroundContact, Position = Chest.Position.xz, Radius = 1.05f, Opacity = 1
                });
            }
        }
        using (NativeArray<Entity> Invaders = _invaders.ToEntityArray(Allocator.Temp))
        {
            foreach (Entity Enemy in Invaders)
            {
                if (EntityManager.GetComponentData<CombatHealth>(Enemy).Dead == 0)
                {
                    Sources.Add(new GroundFootprint
                    {
                        Kind = InfluenceKind.GroundContact, Position = EntityManager.GetComponentData<LocalTransform>(Enemy).Position.xz,
                        Radius = 0.82f, Opacity = 1
                    });
                }
            }
        }
        new RenderInfluenceJob
        {
            Pixels = _influence.GetRawTextureData<GroundSample>(), Sources = Sources.AsArray(), Origin = _influenceOrigin
        }.Run();
        _influence.Apply(false, false);
        Shader.SetGlobalTexture(InfluenceMap, _influence);
        Shader.SetGlobalVector(InfluenceArea, new Vector4(_influenceOrigin.x, _influenceOrigin.y, SamplesPerMeter, 1f / LightResolution));
    }

    private enum InfluenceKind : byte
    {
        Building,
        GroundContact
    }

    private struct GroundSample
    {
        public byte Paving;
        public byte Contact;
    }

    private struct GroundFootprint
    {
        public InfluenceKind Kind;
        public float2 Position;
        public float Radius;
        public float2 HalfExtents;
        public float Rotation;
        public float Opacity;
    }

    [BurstCompile]
    private struct RenderInfluenceJob : IJob
    {
        public NativeArray<GroundSample> Pixels;
        [ReadOnly] public NativeArray<GroundFootprint> Sources;
        public int2 Origin;

        public void Execute()
        {
            for (int Index = 0; Index < Pixels.Length; Index++)
            {
                Pixels[Index] = default;
            }
            foreach (GroundFootprint Source in Sources)
            {
                PaintInfluence(Source);
            }
        }

        private void PaintInfluence(GroundFootprint Source)
        {
            float2 Center = Source.Position * SamplesPerMeter - Origin - 0.5f;
            float Range = Source.Radius * SamplesPerMeter;
            int2 Lower = math.max(0, (int2)math.floor(Center - Range));
            int2 Upper = math.min(LightResolution - 1, (int2)math.ceil(Center + Range));
            if (math.any(Upper < Lower))
            {
                return;
            }
            float2x2 Orientation = float2x2.identity;
            if (Source.Kind == InfluenceKind.Building)
            {
                Orientation = float2x2.Rotate(Source.Rotation);
            }
            float InverseArea = 1 / (Range * Range);
            for (int Row = Lower.y; Row <= Upper.y; Row++)
            {
                for (int Column = Lower.x; Column <= Upper.x; Column++)
                {
                    float2 Delta = new float2(Column, Row) - Center;
                    float Distance = math.lengthsq(Delta) * InverseArea;
                    if (Distance >= 1)
                    {
                        continue;
                    }
                    int Index = Row * LightResolution + Column;
                    GroundSample Value = Pixels[Index];
                    float Weight = (1 - Distance) * (1 - Distance);
                    float Contact;
                    if (Source.Kind == InfluenceKind.Building)
                    {
                        float2 Edge = math.abs(math.mul(Orientation, Delta / SamplesPerMeter)) - Source.HalfExtents;
                        float Outside = math.length(math.max(Edge, 0));
                        float EdgeDistance = math.length(math.max(Edge + 0.56f, 0)) - 0.56f;
                        Contact = Source.Opacity * 0.89f * (1 - math.smoothstep(-0.58f, 0.68f, EdgeDistance));
                        Value.Paving = (byte)math.max(Value.Paving, 255 * math.saturate(1.4f - Outside));
                    }
                    else
                    {
                        Contact = Source.Opacity * Weight * (0.58f + 0.42f * math.saturate(1.25f - Distance * 5));
                    }
                    Value.Contact = (byte)math.max(Value.Contact, 255 * Contact);
                    Pixels[Index] = Value;
                }
            }
        }
    }

    private void DisposeBattleLighting()
    {
        if (_heroLantern != null)
        {
            Object.Destroy(_heroLantern.gameObject);
        }
        foreach (Light Lamp in _lanterns.Values)
        {
            if (Lamp != null)
            {
                Object.Destroy(Lamp.gameObject);
            }
        }
        _lanterns.Clear();
        if (_influence == null)
        {
            return;
        }
        if (Shader.GetGlobalTexture(InfluenceMap) == _influence)
        {
            Shader.SetGlobalVector(InfluenceArea, Vector4.zero);
            Shader.SetGlobalVector(HeroPosition, Vector4.zero);
            Shader.SetGlobalTexture(InfluenceMap, null);
        }
        Object.Destroy(_influence);
    }
}
#endif
