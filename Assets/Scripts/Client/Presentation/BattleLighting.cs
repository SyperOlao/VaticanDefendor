#if !UNITY_SERVER || UNITY_EDITOR
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEngine;
using VaticanDefendor.Combat;
using VaticanDefendor.Construction;

public partial class EcsWorldPresentationSystem
{
    private const int LightResolution = 192;
    private const int SamplesPerMeter = 3;
    private static readonly int InfluenceMap = Shader.PropertyToID("_BattleInfluence");
    private static readonly int InfluenceArea = Shader.PropertyToID("_BattleArea");
    private static readonly int HeroLight = Shader.PropertyToID("_HeroLight");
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
        Shader.SetGlobalVector(HeroLight, new Vector4(_occlusionHero.x, _occlusionHero.y, _occlusionHero.z,
            math.select(0, 1, _hasBuildingOcclusionTarget)));
        if (_influence == null)
        {
            _influence = new Texture2D(LightResolution, LightResolution, TextureFormat.RGBA32, false, true)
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
        using var Sources = new NativeList<LightSource>(64, Allocator.TempJob);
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
                float Radius = 4.7f + 0.94f * State.Level;
                float Strength = 0.76f;
                if (State.Kind == StructureKind.Church)
                {
                    Radius = 8.3f + 0.95f * State.Level;
                    Strength = 1;
                }
                else if (State.Kind == StructureKind.Wall)
                {
                    Radius = 2.4f + 0.36f * State.Level;
                    Strength = 0.37f;
                }
                float Integrity = math.saturate(Health.Current / math.max(1, Health.Maximum));
                float Pulse = math.sin((float)SystemAPI.Time.ElapsedTime * 9 + State.Position.x);
                Strength *= math.lerp(0.13f + Pulse * 0.08f, 1, Integrity);
                float Foundation = EntityManager.GetComponentData<BuildingOcclusion>(Building).Extents.x;
                Sources.Add(new LightSource
                {
                    Position = State.Position.xz, Radius = Radius, Strength = Strength, Foundation = Foundation
                });
            }
        }
        using (NativeArray<Entity> Invaders = _invaders.ToEntityArray(Allocator.Temp))
        {
            foreach (Entity Enemy in Invaders)
            {
                if (EntityManager.GetComponentData<CombatHealth>(Enemy).Dead == 0)
                {
                    Sources.Add(new LightSource
                    {
                        Position = EntityManager.GetComponentData<LocalTransform>(Enemy).Position.xz,
                        Radius = 3.8f, Strength = 0.87f
                    });
                }
            }
        }
        new RenderInfluenceJob
        {
            Pixels = _influence.GetRawTextureData<Color32>(), Sources = Sources.AsArray(), Origin = _influenceOrigin
        }.Run();
        _influence.Apply(false, false);
        Shader.SetGlobalTexture(InfluenceMap, _influence);
        Shader.SetGlobalVector(InfluenceArea, new Vector4(_influenceOrigin.x, _influenceOrigin.y, SamplesPerMeter, 1f / LightResolution));
    }

    private struct LightSource
    {
        public float2 Position;
        public float Radius;
        public float Strength;
        public float Foundation;
    }

    [BurstCompile]
    private struct RenderInfluenceJob : IJob
    {
        public NativeArray<Color32> Pixels;
        [ReadOnly] public NativeArray<LightSource> Sources;
        public int2 Origin;

        public void Execute()
        {
            for (int Index = 0; Index < Pixels.Length; Index++)
            {
                Pixels[Index] = default;
            }
            foreach (LightSource Source in Sources)
            {
                PaintInfluence(Source.Position, Source.Radius, Source.Strength, Source.Foundation);
            }
        }

        private void PaintInfluence(float2 Position, float Radius, float Strength, float Foundation)
        {
            float2 Center = Position * SamplesPerMeter - Origin - 0.5f;
            float Range = Radius * SamplesPerMeter;
            int2 Lower = math.max(0, (int2)math.floor(Center - Range));
            int2 Upper = math.min(LightResolution - 1, (int2)math.ceil(Center + Range));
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
                    Color32 Value = Pixels[Index];
                    float Weight = Strength * (1 - Distance) * (1 - Distance);
                    if (Foundation > 0)
                    {
                        Value.r = (byte)math.max(Value.r, Weight * 255);
                        Value.b = (byte)math.max(Value.b, 255 * math.saturate(1.7f + Foundation - math.sqrt(Distance) * Radius));
                    }
                    else
                    {
                        Value.g = (byte)math.max(Value.g, Weight * 255);
                        Value.a = (byte)math.max(Value.a, 255 * math.saturate(1.25f - Distance * 39));
                    }
                    Pixels[Index] = Value;
                }
            }
        }
    }

    private void DisposeBattleLighting()
    {
        if (_influence == null)
        {
            return;
        }
        if (Shader.GetGlobalTexture(InfluenceMap) == _influence)
        {
            Shader.SetGlobalVector(InfluenceArea, Vector4.zero);
            Shader.SetGlobalVector(HeroLight, Vector4.zero);
            Shader.SetGlobalTexture(InfluenceMap, null);
        }
        Object.Destroy(_influence);
    }
}
#endif
